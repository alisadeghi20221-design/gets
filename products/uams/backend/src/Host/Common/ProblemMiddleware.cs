using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Uams.Host.Data;

namespace Uams.Host.Common;

public sealed class ApiExceptionMiddleware(RequestDelegate next, ILogger<ApiExceptionMiddleware> logger)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (DomainException ex)
        {
            if (context.Response.HasStarted) throw;
            await WriteProblem(context, ex.StatusCode, ex.Code, ex.Message, ex.Errors);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // client disconnected; nothing to report
        }
        catch (Exception ex)
        {
            var traceId = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;
            logger.LogError(ex, "Unhandled error {TraceId} on {Path}", traceId, context.Request.Path);
            if (!context.Response.HasStarted)
            {
                await TryRecordSystemError(context, traceId, ex);
                await WriteProblem(context, StatusCodes.Status500InternalServerError, "server_error", "خطایی در سرور رخ داده است");
            }
        }
    }

    private async Task TryRecordSystemError(HttpContext context, string traceId, Exception ex)
    {
        try
        {
            var db = context.RequestServices.GetRequiredService<UamsDbContext>();
            var settingsService = context.RequestServices.GetRequiredService<Modules.Configuration.SettingsService>();
            var settings = await settingsService.GetAsync(context.RequestAborted);
            if (!settings.ShowErrorReports) return;
            var client = ClientInfoParser.From(context);
            Guid? userId = Guid.TryParse(context.User.FindFirst("sub")?.Value, out var parsed) ? parsed : null;
            db.SystemErrors.Add(new Modules.Audit.SystemError
            {
                OccurredAtUtc = DateTime.UtcNow,
                TraceId = traceId,
                ComputerName = client.ComputerName,
                ComputerUser = client.ComputerUser,
                UserId = userId,
                Username = context.User.Identity?.Name,
                Section = context.Request.Path.Value ?? "",
                ErrorDescription = ex.GetType().Name + ": " + ex.Message
            });
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception recordError)
        {
            logger.LogWarning(recordError, "Could not persist system error");
        }
    }

    public static async Task WriteProblem(HttpContext context, int status, string code, string detail, IDictionary<string, string[]>? errors = null)
    {
        if (context.Response.HasStarted) return;
        context.Response.Clear();
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/problem+json; charset=utf-8";
        var payload = new Dictionary<string, object?>
        {
            ["type"] = "about:blank",
            ["title"] = detail,
            ["status"] = status,
            ["detail"] = detail,
            ["code"] = code,
            ["traceId"] = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier
        };
        if (errors is not null) payload["errors"] = errors;
        await context.Response.WriteAsync(JsonSerializer.Serialize(payload, JsonOptions));
    }
}
