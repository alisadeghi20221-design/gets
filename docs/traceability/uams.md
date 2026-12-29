# ماتریس قابلیت‌های UAMS

این ماتریس دقیقاً فهرست درخواستی مالک محصول را پوشش می‌دهد؛ هر ردیف یک قابلیت و شاهد پیاده‌سازی آن است. هیچ قابلیت خارج از این فهرست در UAMS نگه داشته نشده است.

| # | قابلیت | وضعیت | شاهد اصلی |
|---|---|---|---|
| 1 | صفحه ورود فارسی با برند شرکت و نسخه | پیاده‌شده | `Pages/Login.cshtml`؛ `/api/v1/meta`؛ `wwwroot/logo.svg` |
| 2 | ورود کاربر داخلی با رمز | پیاده‌شده | `AuthService.LoginAsync`؛ `PasswordPolicy` |
| 3 | ورود کاربر دامنه / LDAP | پیاده‌شده | `LdapOrganizationalDirectory.cs`؛ `AuthEndpoints` (login-context)؛ انتخاب نوع ورود در `Login.cshtml` |
| 4 | کپچای شرطی یا دائمی | پیاده‌شده | `CaptchaService`؛ `CaptchaThreshold=1` برای دائمی |
| 5 | قفل کاربر و قفل IP/نشست پس از تلاش ناموفق | پیاده‌شده | `AuthService.AppendFailureCoreAsync`؛ `LoginFailure`؛ `OriginFailure` |
| 6 | محدودیت بازه IP مجاز | پیاده‌شده | `AuthService.IsOriginAllowedAsync`؛ `SettingsEndpoints` ip-ranges |
| 7 | کنترل تاریخ انقضا، فعال بودن و صحت اطلاعات کاربر | پیاده‌شده | `AuthService`؛ `SessionService.ValidateAsync`؛ اعتبارسنجی LDAP و رمز |
| 8 | ورود دو مرحله‌ای پیامکی با شمارش معکوس | پیاده‌شده | `AuthService` OTP؛ `Login.cshtml` countdown؛ `SmsDispatchService` |
| 9 | صدور JWT و نگهداری نشست فعال | پیاده‌شده | `JwtTokenService`؛ `IntegrationAuthService`؛ `SessionService` |
| 10 | یک نشست همزمان برای هر کاربر در هر سیستم | پیاده‌شده | `SessionService.CreateAsync` + ایندکس یکتای `ux_sessions_one_active` |
| 11 | خروج عادی، خروج بیکاری و ابطال دستی نشست | پیاده‌شده | `AuthEndpoints` logout؛ `SessionJanitorService`/`SessionService`؛ `SessionsEndpoints.Terminate` |
| 12 | اعلان زنده پایان نشست در مرورگر | پیاده‌شده | `SessionService.NotifyAsync`؛ `SessionHub`؛ `App.tsx` |
| 13 | ثبت لاگ ورود موفق، ناموفق و انواع خروج | پیاده‌شده | `AuditLedgerService.AppendLoginAsync`؛ `SessionService`؛ `SessionReasons` |
| 14 | رابط فارسی راست‌به‌چپ با تقویم شمسی | پیاده‌شده | `main.tsx` faIR/RTL؛ `utils.ts` و `components.tsx` (jalaali) |
| 15 | منو بر اساس گره دسترسی | پیاده‌شده | `MeEndpoints.Menu`؛ `App.tsx` navItems |
| 16 | صفحه عدم دسترسی | پیاده‌شده | `App.tsx` AccessDeniedPage؛ پیام ۴۰۳ سرور و صفحه ورود |
| 17 | درخت فعالیت‌ها با بارگذاری تدریجی | پیاده‌شده | `ActivityEndpoints.GetTree(lazy,parentId)`؛ `ActivitiesPage.tsx` loadData |
| 18 | ایجاد، ویرایش و حذف گره فقط توسط ادمین ارشد | پیاده‌شده | `ActivityEndpoints` Create/Update/Delete؛ `canEditTree` در UI |
| 19 | ساخت خودکار زیرسامانه هنگام ساخت گره سطح سیستم | پیاده‌شده | `ActivityEndpoints.Create` با `ParentId == null` |
| 20 | ورود و خروجی JSON درخت فعالیت | پیاده‌شده | `ActivityEndpoints.Export/Import`؛ `ActivitiesPage.tsx` |
| 21 | اعطای دسترسی کاربر/گروه با ارث به پایین‌دست | پیاده‌شده | `ActivityGrantEndpoints`؛ `AuthorizationService` (ltree) |
| 22 | سلب دسترسی با ثبت منع صریح | پیاده‌شده | `ActivityGrantEndpoints.RevokeUsers/RevokeGroup`؛ `PermissionEffect.Deny` |
| 23 | اتصال نقش به گره | پیاده‌شده | `ActivityGrantEndpoints.GrantRole/RemoveRole`؛ `role_permissions` |
| 24 | درخت دسترسی مؤثر با رنگ دسترسی/منع/خارج از سیستم/غیرفعال | پیاده‌شده | `AuthorizationService.GetSubjectTreeAsync`؛ `AccessEndpoints.Tree`؛ `components.tsx` |
| 25 | بروزرسانی دستی سطح دسترسی | پیاده‌شده | `Settings.ManualAccessUpdate`؛ `AccessEndpoints.Refresh`؛ دکمه‌های UI |
| 26 | ایجاد، ویرایش، حذف و فهرست کاربران | پیاده‌شده | `UsersEndpoints`؛ `UsersPage.tsx` |
| 27 | مخفی بودن کاربران رزرو و ممنوعیت نام‌های رزرو | پیاده‌شده | `UsersEndpoints.ReservedUsernames`؛ `ScopedUsers` (حذف IsSystemAccount) |
| 28 | تغییر رمز کاربر و تغییر رمز ادمین ارشد | پیاده‌شده | `UsersEndpoints.ResetPassword`؛ `MeEndpoints.ChangePassword`؛ UI کاربران و حساب |
| 29 | عضویت کاربر در گروه و نقش | پیاده‌شده | `UsersEndpoints` groups/roles؛ `GroupsEndpoints`؛ `RolesEndpoints` |
| 30 | خروجی Excel کاربران، گروه‌ها، نقش‌ها و مدیران | پیاده‌شده | `Export` در `UsersEndpoints`، `GroupsEndpoints`، `RolesEndpoints`، `ManagersEndpoints` |
| 31 | ایجاد، ویرایش و حذف گروه و نقش در محدوده زیرسامانه | پیاده‌شده | `GroupsEndpoints`؛ `RolesEndpoints`؛ `CanManageSubsystemAsync` |
| 32 | تعریف مدیر زیرسامانه و محدود کردن عملیات به سیستم‌های تحت مدیریت | پیاده‌شده | `ManagersEndpoints`؛ `AuthorizationService.GetManagedSubsystemIdsAsync` |
| 33 | حذف مدیر فقط توسط ادمین ارشد | پیاده‌شده | `ManagersEndpoints.Remove`؛ UI غیرفعال برای غیرارشد |
| 34 | تنظیمات توکن، رمز پیچیده، کپچا، قفل، بیکاری، ۲FA و پیامک | پیاده‌شده | `Configuration/Entities.cs`؛ `SettingsEndpoints`؛ `SettingsPage.tsx` |
| 35 | مدیریت بازه IP | پیاده‌شده | `SettingsEndpoints.AddIpRange/RemoveIpRange`؛ `SettingsPage.tsx` |
| 36 | گزارش ورود/خروج، فعالیت کاربر، تغییر ویژگی‌ها و خطاها | پیاده‌شده | `ReportsEndpoints`؛ `RequestAuditMiddleware`؛ `UsersEndpoints.Update` (نام/تلفن/وضعیت/انقضا/زیرسامانه) |
| 37 | کنترل صحت زنجیره لاگ‌ها و پیامک هشدار حجم لاگ | پیاده‌شده | `AuditLedgerService.VerifyAsync`؛ آستانه ۵۰۰۰+ هر ۱۰۰ رکورد؛ `ReportsEndpoints.Integrity` |
| 38 | فهرست نشست‌های فعال | پیاده‌شده | `SessionsEndpoints.Active`؛ `SessionsPage.tsx` |
| 39 | API ورود، کپچا، اعتبار توکن، خروج، دسترسی و اطلاعات کاربر | پیاده‌شده | `IntegrationEndpoints` زیر `/api/v1/integration`؛ `IntegrationAuthService` |
| 40 | RPC گروه کاربر و رویداد ابطال نشست روی گذرگاه پیام | پیاده‌شده | `NatsBus`؛ `UserGroupsRpcService`؛ `OutboxPublisherService`؛ اشتراک/درخواست در `UamsMessageBusClient` |
| 41 | بسته کلاینت دات‌نت | پیاده‌شده | `products/uams/client/Uams.Client`؛ `artifacts/Uams.Client.1.0.0.nupkg` |
| 42 | راهنمای PDF، لوگوی شرکت و Health check | پیاده‌شده | `wwwroot/help/uams-guide.pdf`؛ `/api/v1/help/uams`؛ `wwwroot/logo.svg`؛ `/health/live` و `/health/ready` |
| 43 | ساخت نسخه GIS هنگام ایجاد کاربر، در صورت فعال بودن ماژول | پیاده‌شده | `UsersEndpoints.Create` (WorkspaceRequested در همان تراکنش)؛ `OutboxPublisherService` روی گذرگاه |

## حذف‌شده‌ها (خارج از فهرست)

- سرور OAuth2/OIDC (OpenIddict)، کشف، مجوزدهی، توکن و userinfo مبتنی بر OIDC، seed کلاینت‌ها و پیکربندی آن‌ها.
- seed زیرسامانه/نقش/گروه/کاربران نمونه WebGIS و یکپارچگی HTTP اختصاصی WebGIS/HMAC.
- گزینه‌های «حساب کاری رایانه/Windows» و «پیام عمومی خطا» و ستون‌های مربوط در تنظیمات.
- صندوق توسعه پیامک و مستندات OpenAPI/Scalar.

## آزمون‌های خودکار

`Uams.Tests` ده آزمون یکپارچه روی PostgreSQL واقعی دارد (به `docs/STATUS.md` مراجعه کنید). بررسی‌های دستی LDAP، NATS، SMS و مرورگر نیز در همان سند ثبت شده‌اند.
