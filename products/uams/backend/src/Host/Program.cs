using System.Net;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using OpenIddict.Server.AspNetCore;
using Scalar.AspNetCore;
using Serilog;
using Uams.Host.Common;
using Uams.Host.Data;
using Uams.Host.Modules.Activities;
using Uams.Host.Modules.Audit;
using Uams.Host.Modules.Authorization;
using Uams.Host.Modules.Configuration;
using Uams.Host.Modules.Delegation;
using Uams.Host.Modules.Identity;
using Uams.Host.Modules.Integration;
using Uams.Host.Modules.Security;
using Uams.Host.Modules.Sessions;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);
builder.Host.UseSerilog((context, services, configuration) => configuration
    .ReadFrom.Configuration(context.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console());

var connectionString = builder.Configuration.GetConnectionString("Uams")
    ?? throw new InvalidOperationException("ConnectionStrings:Uams is not configured.");
if (!builder.Environment.IsDevelopment() && string.IsNullOrWhiteSpace(builder.Configuration["Security:OtpPepper"]))
    throw new InvalidOperationException("Security:OtpPepper must be supplied outside development.");
builder.Services.AddDbContext<UamsDbContext>(options => options.UseNpgsql(connectionString));

builder.Services.AddIdentityCore<User>(options =>
    {
        options.Password.RequiredLength = 1;
        options.Password.RequiredUniqueChars = 1;
        options.Password.RequireDigit = false;
        options.Password.RequireLowercase = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireNonAlphanumeric = false;
        options.User.RequireUniqueEmail = false;
        options.Lockout.AllowedForNewUsers = false;
        options.Lockout.MaxFailedAccessAttempts = int.MaxValue;
    })
    .AddEntityFrameworkStores<UamsDbContext>()
    .AddDefaultTokenProviders();

builder.Services.AddSignalR();
builder.Services.AddRazorPages();
builder.Services.AddOpenApi();
var dataProtectionPath = builder.Configuration["DataProtection:KeysPath"] is { Length: > 0 } keysPath
    ? keysPath
    : Path.Combine(builder.Environment.ContentRootPath, "App_Data", "keys");
Directory.CreateDirectory(dataProtectionPath);
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionPath))
    .SetApplicationName("UAMS");

builder.Services.AddSingleton<AuditCheckpointStore>();
builder.Services.AddScoped<SettingsService>();
builder.Services.AddScoped<CaptchaService>();
builder.Services.AddScoped<AuthorizationService>();
builder.Services.AddScoped<AuditLedgerService>();
builder.Services.AddScoped<OutboxService>();
builder.Services.AddScoped<ISmsSender, OutboxSmsSender>();
builder.Services.AddScoped<IOrganizationalDirectory, NotConfiguredOrganizationalDirectory>();
builder.Services.AddScoped<SessionService>();
builder.Services.AddScoped<AuthService>();
if (builder.Configuration.GetValue("BackgroundWorkers:Enabled", true))
{
    builder.Services.AddHostedService<OutboxPublisherService>();
    builder.Services.AddHostedService<SessionJanitorService>();
    builder.Services.AddHostedService<DailyAccessRefreshService>();
}
builder.Services.AddHttpClient("outbox", client => { client.Timeout = TimeSpan.FromSeconds(10); });

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options =>
{
    options.AddPolicy("uams", policy =>
    {
        if (allowedOrigins.Length == 0) return;
        policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod().AllowCredentials();
    });
});

builder.Services.AddOpenIddict()
    .AddCore(options => options.UseEntityFrameworkCore().UseDbContext<UamsDbContext>())
    .AddServer(options =>
    {
        options.SetAuthorizationEndpointUris("/connect/authorize")
            .SetTokenEndpointUris("/connect/token")
            .SetUserInfoEndpointUris("/connect/userinfo")
            .SetEndSessionEndpointUris("/connect/logout")
            .AllowAuthorizationCodeFlow()
            .AllowRefreshTokenFlow()
            .AllowClientCredentialsFlow()
            .RegisterScopes("openid", "profile", "email", "offline_access", "uams.api")
            .SetAccessTokenLifetime(TimeSpan.FromMinutes(10))
            .SetRefreshTokenLifetime(TimeSpan.FromHours(12));
        // A fixed public issuer keeps OIDC tokens valid when services call the internal Docker address.
        if (!string.IsNullOrWhiteSpace(builder.Configuration["Oidc:Issuer"]))
            options.SetIssuer(builder.Configuration["Oidc:Issuer"]!);
        if (builder.Environment.IsDevelopment())
        {
            options.AddDevelopmentEncryptionCertificate().AddDevelopmentSigningCertificate();
        }
        else
        {
            var signingPath = builder.Configuration["Oidc:SigningCertificatePath"];
            var encryptionPath = builder.Configuration["Oidc:EncryptionCertificatePath"];
            if (string.IsNullOrWhiteSpace(signingPath) || string.IsNullOrWhiteSpace(encryptionPath))
                throw new InvalidOperationException("OIDC signing and encryption certificates must be configured outside development.");
            var password = builder.Configuration["Oidc:CertificatePassword"];
            options.AddSigningCertificate(X509CertificateLoader.LoadPkcs12FromFile(signingPath, password, X509KeyStorageFlags.EphemeralKeySet));
            options.AddEncryptionCertificate(X509CertificateLoader.LoadPkcs12FromFile(encryptionPath, password, X509KeyStorageFlags.EphemeralKeySet));
        }
        options.UseAspNetCore()
            .EnableAuthorizationEndpointPassthrough()
            .EnableTokenEndpointPassthrough()
            .EnableUserInfoEndpointPassthrough()
            .EnableEndSessionEndpointPassthrough();
        if (builder.Environment.IsDevelopment()) options.UseAspNetCore().DisableTransportSecurityRequirement();
    })
    .AddValidation(options =>
    {
        options.UseLocalServer();
        options.UseAspNetCore();
    });

builder.Services.AddAuthentication(options =>
    {
        options.DefaultScheme = IdentityConstants.ApplicationScheme;
        options.DefaultAuthenticateScheme = IdentityConstants.ApplicationScheme;
        options.DefaultChallengeScheme = IdentityConstants.ApplicationScheme;
    })
    .AddCookie(IdentityConstants.ApplicationScheme, options =>
    {
        options.Cookie.Name = "uams.auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        options.LoginPath = "/login";
        options.AccessDeniedPath = "/app/access-denied";
        options.ExpireTimeSpan = TimeSpan.FromHours(24);
        options.SlidingExpiration = false;
        options.Events = new CookieAuthenticationEvents
        {
            OnValidatePrincipal = async context =>
            {
                var sidText = context.Principal?.FindFirst("sid")?.Value;
                if (!Guid.TryParse(sidText, out var sid))
                {
                    context.RejectPrincipal();
                    await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
                    return;
                }
                var sessions = context.HttpContext.RequestServices.GetRequiredService<SessionService>();
                var validation = await sessions.ValidateAsync(sid, touchActivity: false, context.HttpContext.RequestAborted);
                if (!validation.Valid)
                {
                    context.RejectPrincipal();
                    await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
                }
            },
            OnRedirectToLogin = async context =>
            {
                if (context.Request.Path.StartsWithSegments("/api") || context.Request.Path.StartsWithSegments("/hubs") ||
                    context.Request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase))
                {
                    await ApiExceptionMiddleware.WriteProblem(context.HttpContext, StatusCodes.Status401Unauthorized, "session_revoked",
                        context.Request.Path.StartsWithSegments("/hubs") ? "خطای احراز هویت" : "پایان نشست کاربری یا نیاز به ورود مجدد");
                }
                else
                {
                    var returnUrl = context.Request.PathBase + context.Request.Path + context.Request.QueryString;
                    var loginUrl = "/login?ReturnUrl=" + Uri.EscapeDataString(returnUrl);
                    if (context.Properties?.Items.TryGetValue("subsystem", out var subsystem) == true && !string.IsNullOrWhiteSpace(subsystem))
                        loginUrl += "&subsystem=" + Uri.EscapeDataString(subsystem);
                    context.Response.Redirect(loginUrl);
                }
            },
            OnRedirectToAccessDenied = async context =>
            {
                await ApiExceptionMiddleware.WriteProblem(context.HttpContext, StatusCodes.Status403Forbidden, "forbidden", "خطا در دسترسی");
            }
        };
    });
builder.Services.AddAuthorization();

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    var proxies = builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [];
    foreach (var proxy in proxies)
    {
        if (IPAddress.TryParse(proxy, out var address))
        {
            options.KnownProxies.Add(address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? address : address);
        }
    }
});

var app = builder.Build();

if (args.Contains("--migrate", StringComparer.OrdinalIgnoreCase))
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<UamsDbContext>();
    await db.Database.MigrateAsync();
    return;
}

if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<UamsDbContext>().Database.MigrateAsync();
}
if (app.Configuration.GetValue("Database:SeedOnStartup", true))
{
    await DbSeeder.SeedAsync(app.Services, app.Configuration, app.Environment);
    await WebGisSeed.SeedAsync(app.Services, app.Configuration, app.Environment);
    await OidcClientSeeder.SeedAsync(app.Services, app.Configuration);
}

app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.UseMiddleware<ApiExceptionMiddleware>();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx =>
    {
        if (ctx.File.Name.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
            ctx.Context.Response.Headers.CacheControl = "no-store";
    }
});
app.UseSerilogRequestLogging();
app.UseRouting();
app.UseCors("uams");
app.UseAuthentication();
app.UseMiddleware<PortalSubsystemMiddleware>();
app.UseMiddleware<CsrfMiddleware>();
app.UseMiddleware<SessionActivityMiddleware>();
app.UseMiddleware<ActivityAuditMiddleware>();
app.UseMiddleware<ApiExceptionMiddleware>();
app.UseAuthorization();

app.MapGet("/health/live", () => Results.Ok(new { status = "live" })).AllowAnonymous();
app.MapGet("/health/ready", async (UamsDbContext db, CancellationToken ct) =>
{
    try
    {
        var ok = await db.Database.CanConnectAsync(ct);
        return ok ? Results.Ok(new { status = "ready" }) : Results.Json(new { status = "not-ready" }, statusCode: 503);
    }
    catch (Exception)
    {
        return Results.Json(new { status = "not-ready" }, statusCode: 503);
    }
}).AllowAnonymous();

if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("Docs:Enabled"))
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.MapAuthEndpoints();
app.MapMeEndpoints();
app.MapOidcEndpoints();
app.MapActivityEndpoints();
app.MapActivityGrantEndpoints();
app.MapAccessEndpoints();
app.MapUsersEndpoints();
app.MapGroupsEndpoints();
app.MapRolesEndpoints();
app.MapManagersEndpoints();
app.MapSessionsEndpoints();
app.MapSettingsEndpoints();
app.MapReportsEndpoints();
app.MapHub<SessionHub>("/hubs/sessions");
app.MapRazorPages();

if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("Dev:EnableSmsInbox"))
{
    app.MapGet("/api/v1/dev/sms", async (UamsDbContext db, string? phone, CancellationToken ct) =>
    {
        var query = db.SmsMessages.AsNoTracking().OrderByDescending(x => x.CreatedAtUtc).Take(30).AsQueryable();
        var rows = await query.ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(phone)) rows = rows.Where(x => x.PhoneNumber.Contains(phone)).ToList();
        return Results.Ok(new { messages = rows.Select(x => new { x.PhoneNumber, x.Body, x.Status, x.CreatedAtUtc }) });
    }).AllowAnonymous();
}

app.MapGet("/", () => Results.Redirect("/app/activities"));
app.MapGet("/app/{**slug}", (string? slug, IWebHostEnvironment env) =>
{
    var index = Path.Combine(env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot"), "app", "index.html");
    if (!File.Exists(index)) return Results.Text("UAMS frontend is not built. Run pnpm build in products/uams/frontend.", "text/plain; charset=utf-8", statusCode: 503);
    return Results.File(index, "text/html; charset=utf-8");
});

app.Run();

public partial class Program;
