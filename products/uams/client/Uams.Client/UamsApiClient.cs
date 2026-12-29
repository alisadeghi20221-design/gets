using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Uams.Client;

public sealed record UamsLoginRequest(
    string Username, string Password, string? Subsystem = null, string? CaptchaId = null, string? CaptchaCode = null,
    string? LoginType = null);
public sealed record UamsOtpRequest(Guid ChallengeId, string Code);
public sealed record UamsCaptchaResponse(Guid CaptchaId, string ImageDataUrl, DateTime ExpiresAtUtc);
public sealed record UamsLoginResponse(
    bool Succeeded, string? Code, string? Message, bool RequiresTwoFactor, Guid? ChallengeId, DateTime? ChallengeExpiresAtUtc,
    UamsCaptchaResponse? Captcha, string? AccessToken, string? TokenType, DateTime? ExpiresAtUtc, long? ExpiresIn,
    Guid? SessionId, UamsLoginUser? User);
public sealed record UamsLoginUser(Guid Id, string Username, string DisplayName, UamsSubsystemInfo Subsystem);
public sealed record UamsSubsystemInfo(Guid Id, string Code, string? Title);
public sealed record UamsTokenValidation(
    bool Active, Guid? UserId, string? Username, string? DisplayName, Guid? SubsystemId, string? Subsystem, Guid? Sid,
    DateTime? SessionExpiresAtUtc, DateTime? TokenExpiresAtUtc, DateTime? IssuedAtUtc, string? Error);
public sealed record UamsGroupInfo(Guid Id, string NameFa, string NameEn, Guid SubsystemId);
public sealed record UamsRoleInfo(Guid Id, string NameFa, string NameEn, Guid SubsystemId);
public sealed record UamsUserInfo(
    Guid Id, string? Username, string DisplayName, string AccountType, string? PhoneNumber, bool IsActive, DateTime? ExpiresAtUtc,
    bool IsSuperAdmin, UamsSubsystemInfo Subsystem, Guid SessionId, DateTime? SessionExpiresAtUtc, int IdleTimeoutMinutes,
    List<UamsGroupInfo> Groups, List<UamsRoleInfo> Roles);
public sealed record UamsAccessDecision(string Activity, string Title, bool HasPermission, bool IsActivityEnabled, bool IsMenuVisible, bool CanExecute, bool IsDenied);
public sealed record UamsAccessResult(long AccessVersion, List<UamsAccessDecision> Decisions);

public sealed class UamsApiException(HttpStatusCode statusCode, string? code, string message) : Exception(message)
{
    public HttpStatusCode StatusCode { get; } = statusCode;
    public string? Code { get; } = code;
}

public sealed class UamsApiClient(HttpClient httpClient)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<UamsCaptchaResponse> GetCaptchaAsync(string? subsystem = "UAMS", CancellationToken ct = default)
    {
        var suffix = string.IsNullOrWhiteSpace(subsystem) ? "" : "?subsystem=" + Uri.EscapeDataString(subsystem);
        using var response = await httpClient.GetAsync("/api/v1/integration/captcha" + suffix, ct);
        return await ReadSuccessAsync<UamsCaptchaResponse>(response, ct);
    }

    /// <summary>Returns the UAMS outcome for both successful and rejected logins; only network/protocol failures throw.</summary>
    public async Task<UamsLoginResponse> LoginAsync(UamsLoginRequest request, CancellationToken ct = default)
    {
        using var response = await httpClient.PostAsJsonAsync("/api/v1/integration/login", request, JsonOptions, ct);
        return await ReadBodyAsync<UamsLoginResponse>(response, ct);
    }

    public async Task<UamsLoginResponse> VerifyOtpAsync(UamsOtpRequest request, CancellationToken ct = default)
    {
        using var response = await httpClient.PostAsJsonAsync("/api/v1/integration/login/otp", request, JsonOptions, ct);
        return await ReadBodyAsync<UamsLoginResponse>(response, ct);
    }

    public async Task<UamsTokenValidation> ValidateTokenAsync(string? bearerToken = null, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/integration/token/validate");
        if (bearerToken is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        using var response = await httpClient.SendAsync(request, ct);
        return await ReadSuccessAsync<UamsTokenValidation>(response, ct);
    }

    public async Task LogoutAsync(string? bearerToken = null, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/integration/logout");
        if (bearerToken is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        using var response = await httpClient.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) await ThrowAsync(response, ct);
    }

    public async Task<UamsUserInfo> GetUserInfoAsync(string? bearerToken = null, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/integration/user-info");
        if (bearerToken is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        using var response = await httpClient.SendAsync(request, ct);
        return await ReadSuccessAsync<UamsUserInfo>(response, ct);
    }

    public async Task<UamsAccessResult> CheckAccessAsync(IEnumerable<string> activities, string? bearerToken = null, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/integration/access")
        {
            Content = JsonContent.Create(new { activities = activities.ToArray() }, options: JsonOptions)
        };
        if (bearerToken is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        using var response = await httpClient.SendAsync(request, ct);
        return await ReadSuccessAsync<UamsAccessResult>(response, ct);
    }

    private static async Task<T> ReadSuccessAsync<T>(HttpResponseMessage response, CancellationToken ct)
    {
        if (!response.IsSuccessStatusCode) await ThrowAsync(response, ct);
        var value = await response.Content.ReadFromJsonAsync<T>(JsonOptions, ct);
        return value ?? throw new UamsApiException(response.StatusCode, "empty_response", "UAMS returned an empty response.");
    }

    private static async Task<T> ReadBodyAsync<T>(HttpResponseMessage response, CancellationToken ct)
    {
        var value = await response.Content.ReadFromJsonAsync<T>(JsonOptions, ct);
        return value ?? throw new UamsApiException(response.StatusCode, "empty_response", "UAMS returned an empty response.");
    }

    private static async Task ThrowAsync(HttpResponseMessage response, CancellationToken ct)
    {
        string? code = null;
        var message = $"UAMS returned HTTP {(int)response.StatusCode}.";
        try
        {
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if (doc.RootElement.TryGetProperty("code", out var codeEl)) code = codeEl.GetString();
            if (doc.RootElement.TryGetProperty("message", out var msgEl) && msgEl.GetString() is { Length: > 0 } m) message = m;
            else if (doc.RootElement.TryGetProperty("detail", out var detailEl)) message = detailEl.GetString() ?? message;
        }
        catch (JsonException) { /* keep HTTP status message */ }
        throw new UamsApiException(response.StatusCode, code, message);
    }
}
