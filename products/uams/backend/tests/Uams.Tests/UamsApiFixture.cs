using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using Xunit;

namespace Uams.Tests;

public sealed class UamsApiFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _database = new PostgreSqlBuilder()
        .WithImage("postgis/postgis:18-3.6")
        .WithDatabase("uams_test")
        .WithUsername("uams")
        .WithPassword("uams_test_password")
        .Build();
    private string _tempRoot = "";

    public WebApplicationFactory<Program> Factory { get; private set; } = null!;
    public string ConnectionString => _database.GetConnectionString();
    public string AdminUsername => "admin";
    public string AdminPassword => "Admin@12345";
    public const string TestPepper = "integration-test-otp-pepper-32-bytes-long";

    public async Task InitializeAsync()
    {
        await _database.StartAsync();
        _tempRoot = Path.Combine(Path.GetTempPath(), "uams-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_tempRoot, "checkpoints"));
        Directory.CreateDirectory(Path.Combine(_tempRoot, "keys"));
        // WebApplicationBuilder reads configuration before WithWebHostBuilder callbacks run, so override via environment variables.
        var testConfig = new Dictionary<string, string?>
        {
            ["ConnectionStrings__Uams"] = _database.GetConnectionString(),
            ["Database__MigrateOnStartup"] = "true",
            ["Database__SeedOnStartup"] = "true",
            ["Seed__AdminUsername"] = AdminUsername,
            ["Seed__AdminPassword"] = AdminPassword,
            ["Security__OtpPepper"] = TestPepper,
            ["Audit__CheckpointDirectory"] = Path.Combine(_tempRoot, "checkpoints"),
            ["DataProtection__KeysPath"] = Path.Combine(_tempRoot, "keys"),
            ["BackgroundWorkers__Enabled"] = "false",
            ["Dev__EnableSmsInbox"] = "true",
            ["AllowedHosts"] = "*",
            ["Oidc__Clients__0__ClientId"] = "uams-test-client",
            ["Oidc__Clients__0__ClientSecret"] = "uams-test-secret",
            ["Oidc__Clients__0__DisplayName"] = "UAMS test client",
            ["Oidc__Clients__0__RedirectUris__0"] = "http://localhost/signin-oidc",
            ["Oidc__ClientSubsystems__uams-test-client"] = "UAMS"
        };
        foreach (var (key, value) in testConfig) Environment.SetEnvironmentVariable(key, value);
        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
        });
        // Force host creation, migration and seeding before tests run.
        using var _ = Factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        if (Factory is not null) await Factory.DisposeAsync();
        await _database.DisposeAsync();
        try { if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, true); } catch { /* best effort */ }
    }

    public TestSession NewSession(string? baseAddress = null) =>
        new(Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri(baseAddress ?? "http://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = true
        }));

    public async Task<TestSession> AdminSessionAsync()
    {
        var session = NewSession();
        var login = await session.LoginAsync(AdminUsername, AdminPassword, "UAMS");
        Xunit.Assert.Equal(200, login.StatusCodeInt);
        Xunit.Assert.Equal("ok", login.Json.GetProperty("code").GetString());
        return session;
    }

    public async Task SetSettingsAsync(TestSession admin, Action<JsonObject> mutate)
    {
        var current = await admin.GetJsonAsync("/api/v1/settings");
        var settings = JsonNode.Parse(current.Json.GetProperty("settings").GetRawText())!.AsObject();
        mutate(settings);
        var put = await admin.PutJsonAsync("/api/v1/settings", settings);
        Xunit.Assert.True(put.StatusCodeInt == 200, $"Settings update failed: {put.StatusCode} {put.Json}");
    }

    public static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..8];
}

public sealed record JsonResponse(HttpStatusCode StatusCode, JsonElement Json)
{
    public int StatusCodeInt => (int)StatusCode;
}

public sealed class TestSession(HttpClient client)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { PropertyNameCaseInsensitive = true };
    private string? _csrf;
    public HttpClient Client { get; } = client;

    private void CaptureCookies(HttpResponseMessage response)
    {
        if (response.Headers.TryGetValues("Set-Cookie", out var values))
        {
            foreach (var value in values)
            {
                var match = System.Text.RegularExpressions.Regex.Match(value, @"uams_csrf=([^;]+)");
                if (match.Success) _csrf = match.Groups[1].Value;
            }
        }
    }

    public async Task<HttpResponseMessage> SendRawAsync(HttpMethod method, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (!string.Equals(method.Method, "GET", StringComparison.OrdinalIgnoreCase) && !string.Equals(method.Method, "HEAD", StringComparison.OrdinalIgnoreCase))
            request.Headers.TryAddWithoutValidation("X-CSRF-Token", _csrf ?? "");
        if (body is not null)
        {
            request.Content = body is string text
                ? new StringContent(text, Encoding.UTF8, "application/json")
                : JsonContent.Create(body, options: JsonOptions);
        }
        var response = await Client.SendAsync(request);
        CaptureCookies(response);
        return response;
    }

    public async Task<JsonResponse> SendAsync(HttpMethod method, string path, object? body = null)
    {
        var response = await SendRawAsync(method, path, body);
        var text = await response.Content.ReadAsStringAsync();
        JsonElement json = default;
        if (!string.IsNullOrWhiteSpace(text))
        {
            try { json = JsonDocument.Parse(text).RootElement.Clone(); }
            catch { json = JsonSerializer.SerializeToElement(new { raw = text }); }
        }
        return new JsonResponse(response.StatusCode, json);
    }

    public Task<JsonResponse> GetJsonAsync(string path) => SendAsync(HttpMethod.Get, path);
    public Task<JsonResponse> PostJsonAsync(string path, object? body = null) => SendAsync(HttpMethod.Post, path, body);
    public Task<JsonResponse> PutJsonAsync(string path, object? body = null) => SendAsync(HttpMethod.Put, path, body);
    public Task<JsonResponse> DeleteJsonAsync(string path) => SendAsync(HttpMethod.Delete, path);

    public Task<JsonResponse> LoginAsync(string username, string password, string subsystem = "UAMS", string? captchaId = null, string? captchaCode = null) =>
        PostJsonAsync("/api/v1/auth/login", new { username, password, subsystem, captchaId, captchaCode });
}

public static class TestApiHelpers
{
    public static async Task<JsonElement> CreateSubsystemAsync(this TestSession admin, string? prefix = null)
    {
        var code = UamsApiFixture.Unique(prefix ?? "Demo");
        var created = await admin.PostJsonAsync("/api/v1/activities", new { parentId = (Guid?)null, code, title = "زیرسامانه " + code, category = "آزمون", isEnabled = true, requiresEditor = false });
        Xunit.Assert.True(created.StatusCode is HttpStatusCode.Created, $"Create subsystem failed: {created.Json}");
        var detail = await admin.GetJsonAsync($"/api/v1/activities/tree");
        var activity = detail.Json.GetProperty("activities").EnumerateArray().First(a => a.GetProperty("id").GetGuid() == created.Json.GetProperty("id").GetGuid());
        var login = detail.Json.GetProperty("activities").EnumerateArray().First(a => a.GetProperty("subsystemId").GetGuid() == activity.GetProperty("subsystemId").GetGuid() && a.GetProperty("isLoginActivity").GetBoolean());
        return JsonSerializer.SerializeToElement(new { id = activity.GetProperty("id").GetGuid(), subsystemId = activity.GetProperty("subsystemId").GetGuid(), code, loginId = login.GetProperty("id").GetGuid(), loginCode = login.GetProperty("code").GetString() });
    }

    public static async Task<Guid> CreateChildAsync(this TestSession admin, Guid parentId, string code, string title)
    {
        var created = await admin.PostJsonAsync("/api/v1/activities", new { parentId, code, title, category = "آزمون", isEnabled = true, requiresEditor = false });
        Xunit.Assert.True(created.StatusCode is HttpStatusCode.Created, $"Create activity failed: {created.StatusCode} {created.Json}");
        return created.Json.GetProperty("id").GetGuid();
    }

    public static async Task<JsonElement> CreateUserAsync(this TestSession admin, Guid subsystemId, string username, string password = "Passw0rd!", bool isEditor = false, string? phone = null)
    {
        var created = await admin.PostJsonAsync("/api/v1/users", new
        {
            username, displayName = "کاربر " + username, accountType = "Internal", subsystemId, password, confirmPassword = password,
            expiresAtUtc = (DateTime?)null, phoneNumber = phone, isEditor
        });
        Xunit.Assert.True(created.StatusCode is HttpStatusCode.Created, $"Create user failed: {created.StatusCode} {created.Json}");
        return created.Json;
    }

    public static async Task<Guid> CreateGroupAsync(this TestSession admin, Guid subsystemId, string nameFa, string nameEn)
    {
        var r = await admin.PostJsonAsync("/api/v1/groups", new { subsystemId, nameFa, nameEn });
        Xunit.Assert.True(r.StatusCode is HttpStatusCode.Created, $"Create group failed: {r.StatusCode} {r.Json}");
        return r.Json.GetProperty("id").GetGuid();
    }

    public static async Task<Guid> CreateRoleAsync(this TestSession admin, Guid subsystemId, string nameFa, string nameEn)
    {
        var r = await admin.PostJsonAsync("/api/v1/roles", new { subsystemId, nameFa, nameEn });
        Xunit.Assert.True(r.StatusCode is HttpStatusCode.Created, $"Create role failed: {r.StatusCode} {r.Json}");
        return r.Json.GetProperty("id").GetGuid();
    }

    public static async Task<JsonElement> CheckUsersAsync(this TestSession admin, Guid[] userIds, string[] activities, Guid subsystemId)
    {
        var r = await admin.PostJsonAsync("/api/v1/access/check-users", new { userIds, activities, subsystemId });
        Xunit.Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return r.Json.GetProperty("results");
    }

    public static bool PermissionFor(JsonElement results, Guid userId, string activity)
    {
        var rows = results.EnumerateArray().Where(r => r.GetProperty("userId").GetGuid() == userId && string.Equals(r.GetProperty("activity").GetString(), activity, StringComparison.OrdinalIgnoreCase)).ToList();
        Xunit.Assert.True(rows.Count == 1, $"Expected one decision row for {activity}, found {rows.Count}");
        return rows[0].GetProperty("hasPermission").GetBoolean();
    }
}
