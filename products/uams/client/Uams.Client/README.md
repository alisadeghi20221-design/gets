# Uams.Client

بسته کلاینت دات‌نت برای یکپارچه‌سازی سامانه‌های دیگر با UAMS.

## نصب

```powershell
dotnet add package Uams.Client --source <path-to-feed>
```

بسته ساخته‌شده: `artifacts/Uams.Client.1.0.0.nupkg`

## API یکپارچه‌سازی HTTP

```csharp
using Uams.Client;

var http = new HttpClient { BaseAddress = new Uri("http://localhost:15080") };
var api = new UamsApiClient(http);

var captcha = await api.GetCaptchaAsync("MYAPP");
var login = await api.LoginAsync(new UamsLoginRequest("ali", "Password@123", "MYAPP", LoginType: "internal"));
if (login.RequiresTwoFactor)
    login = await api.VerifyOtpAsync(new UamsOtpRequest(login.ChallengeId!.Value, "123456"));

var token = login.AccessToken!;
var info = await api.GetUserInfoAsync(token);
var access = await api.CheckAccessAsync(new[] { "Orders.View", "Orders.Edit" }, token);
var active = await api.ValidateTokenAsync(token);
await api.LogoutAsync(token);
```

- `LoginType`: `internal` برای کاربر داخلی و `domain` برای کاربر LDAP/دامنه.
- توکن JWT با نشست فعال گره خورده است؛ ورود مجدد، خروج، ابطال مدیریتی، انقضای نشست یا غیرفعال‌شدن کاربر باعث نامعتبرشدن فوری آن می‌شود.
- پاسخ ورود ناموفق (از جمله نیاز به کپچا یا کد پیامکی) به‌صورت `UamsLoginResponse` برگردانده می‌شود و استثنا ندارد.

## گذرگاه پیام (NATS)

```csharp
using Uams.Client;

var bus = new UamsMessageBusClient(new UamsBusOptions("nats://localhost:14222"));
var groups = await bus.GetUserGroupsAsync(username: "ali");

await foreach (var revoked in bus.WatchSessionRevokedAsync(ct))
{
    // نشست revoked.SessionId در سامانه مقصد باطل شود.
}
```

موضوع‌ها: RPC گروه‌های کاربر `uams.rpc.user-groups` و رویداد ابطال نشست `uams.session.revoked`.

## تنظیمات سمت UAMS

- `Security:JwtSigningKey` (اجباری در محیط غیرتوسعه، حداقل ۳۲ نویسه)
- `MessageBus:Enabled`، `MessageBus:Url`، `MessageBus:SubjectPrefix`
- `Ldap:Enabled`، `Host`، `Port`، `UseSsl`، `BindDn`، `BindPassword`، `UserBaseDn`، `UserFilter`
- `Sms:ProviderUrl`، `Sms:ApiKey`
