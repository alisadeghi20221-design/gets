using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Uams.Host.Data;

namespace Uams.Host.Modules.Integration;

/// <summary>Delivers queued OTP/alert SMS messages through the configured HTTP SMS gateway. Without a gateway messages remain Queued.</summary>
public sealed class SmsDispatchService(
    IServiceScopeFactory scopeFactory,
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    ILogger<SmsDispatchService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await DispatchAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "SMS dispatch iteration failed"); }
            try { await timer.WaitForNextTickAsync(stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task DispatchAsync(CancellationToken ct)
    {
        var url = configuration["Sms:ProviderUrl"];
        if (string.IsNullOrWhiteSpace(url)) return;
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<UamsDbContext>();
        var queued = await db.SmsMessages.Where(x => x.Status == "Queued").OrderBy(x => x.CreatedAtUtc).Take(20).ToListAsync(ct);
        if (queued.Count == 0) return;
        var client = httpClientFactory.CreateClient("sms");
        foreach (var sms in queued)
        {
            try
            {
                var payload = JsonSerializer.Serialize(new { sender = sms.SenderNumber, phoneNumber = sms.PhoneNumber, body = sms.Body });
                using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(payload, Encoding.UTF8, "application/json") };
                var apiKey = configuration["Sms:ApiKey"];
                if (!string.IsNullOrWhiteSpace(apiKey)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                using var response = await client.SendAsync(request, ct);
                if (!response.IsSuccessStatusCode) throw new HttpRequestException($"SMS gateway returned HTTP {(int)response.StatusCode}");
                var body = await response.Content.ReadAsStringAsync(ct);
                sms.ProviderMessageId = ExtractMessageId(body);
                sms.Status = "Sent";
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                sms.Status = "Failed";
                logger.LogWarning(ex, "SMS delivery failed");
            }
            await db.SaveChangesAsync(ct);
        }
    }

    private static string? ExtractMessageId(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            foreach (var name in new[] { "id", "messageId", "message_id" })
                if (doc.RootElement.TryGetProperty(name, out var value)) return value.ToString();
        }
        catch (JsonException) { /* non-JSON gateway response is valid */ }
        return null;
    }
}
