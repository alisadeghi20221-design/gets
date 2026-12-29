# UAMS — سامانه مدیریت دسترسی کاربران

مرکز هویت، ورود، نشست، مجوز، ممیزی و یکپارچه‌سازی سازمانی؛ ASP.NET Core 10، PostgreSQL 18 (`ltree` + `jsonb`)، EF Core 10، SignalR، NATS و React 19 + Ant Design RTL.

## اجرا

```powershell
# پیش‌نیاز: Docker Desktop
docker compose -f infrastructure/docker/docker-compose.yml up -d --build
```

- UAMS: <http://localhost:15080> (ورود توسعه: `admin` / `Admin@12345`؛ در Production از `UAMS_ADMIN_PASSWORD` استفاده کنید)
- سلامت: `/health/live` و `/health/ready`
- NATS: `nats://localhost:14222`
- PostgreSQL: `localhost:5433` (پایگاه‌داده `uams`)

اجرای محلی بدون Docker:

```powershell
cd products/uams/frontend; npm ci; npm run build; cd ../../..
dotnet run --project products/uams/backend/src/Host/Uams.Host.csproj
```

تست‌ها:

```powershell
dotnet test products/uams/backend/tests/Uams.Tests/Uams.Tests.csproj
```

در محیط بدون Testcontainers می‌توان پایگاه‌داده آزمون را با متغیر `UAMS_TEST_CONNECTION` معرفی کرد.

## قابلیت‌ها

### ورود، نشست و امنیت
- صفحه ورود فارسی راست‌به‌چپ با برند شرکت، لوگو و نسخه؛ انتخاب نوع ورود «کاربر داخلی (رمز عبور)» یا «کاربر دامنه / LDAP».
- ورود داخلی با رمز (Policy پیچیدگی قابل تنظیم)؛ ورود سازمانی با bind/جست‌وجوی LDAP v3 روی LDAP/LDAPS.
- کپچای تصویری شرطی یا دائمی، قفل حساب و قفل موقت مبدأ/IP پس از تلاش ناموفق، محدودیت بازه‌های IP مجاز.
- کنترل فعال بودن، تاریخ انقضا و اعتبار اطلاعات حساب در ورود و در هر اعتبارسنجی نشست.
- ورود دومرحله‌ای پیامکی با کد شش‌رقمی، انقضا و شمارش معکوس؛ ارسال از طریق درگاه HTTP پیامک قابل پیکربندی.
- صدور JWT (HS256) مبتنی بر نشست فعال و اعتبارسنجی آنلاین توکن؛ یک نشست فعال برای هر کاربر در هر زیرسامانه.
- خروج عادی، خروج بی‌فعالیتی، انقضای نشست و ابطال دستی نشست؛ اعلان زنده پایان نشست در مرورگر با SignalR.
- ثبت ورود موفق، ورود ناموفق با علت و انواع خروج (عادی/غیرعادی/اجباری).

### پنل و دسترسی
- رابط فارسی RTL با تقویم شمسی؛ منوی مبتنی بر گره‌های دسترسی مجاز؛ صفحه و پیام عدم دسترسی.
- درخت فعالیت با بارگذاری تدریجی (`/api/v1/activities/tree?lazy=true&parentId=...`).
- ایجاد، ویرایش و حذف گره فقط توسط مدیر ارشد؛ ساخت خودکار زیرسامانه هنگام ساخت گره سطح سیستم.
- ورود و خروجی JSON درخت فعالیت؛ اعطا به کاربر/گروه با ارث به پایین‌دست؛ سلب دسترسی با منع صریح؛ اتصال نقش به گره.
- درخت دسترسی مؤثر با وضعیت‌های مجاز/منع/خارج از زیرسامانه/غیرفعال و به‌روزرسانی دستی سطح دسترسی.

### کاربران، گروه‌ها، نقش‌ها و مدیران
- CRUD و فهرست کاربران؛ مخفی بودن حساب‌های سیستمی/رزرو و ممنوعیت نام‌های رزروشده.
- تغییر رمز کاربر و تغییر رمز مدیر ارشد با تأیید هویت؛ عضویت کاربر در گروه‌ها و نقش‌ها.
- خروجی Excel کاربران، گروه‌ها، نقش‌ها و مدیران.
- CRUD گروه و نقش در محدوده زیرسامانه؛ تعریف مدیر زیرسامانه و محدود شدن عملیات به زیرسامانه‌های تحت مدیریت؛ حذف مدیر فقط توسط مدیر ارشد.

### تنظیمات، ممیزی و یکپارچه‌سازی
- تنظیم اعتبار نشست، اعتبار توکن JWT، رمز پیچیده، کپچا، قفل، بی‌فعالیتی، ۲FA و پیامک؛ مدیریت بازه‌های IP.
- گزارش ورود/خروج، فعالیت کاربر، تغییر ویژگی‌ها و خطاها؛ بررسی صحت زنجیره هش لاگ‌ها؛ پیامک هشدار حجم لاگ.
- فهرست نشست‌های فعال و خاتمه دستی؛ API یکپارچه‌سازی شامل ورود، کپچا، اعتبار توکن، خروج، دسترسی و اطلاعات کاربر.
- RPC گروه‌های کاربر (`uams.rpc.user-groups`) و رویداد `uams.session.revoked` روی گذرگاه پیام NATS.
- بسته کلاینت دات‌نت `Uams.Client` (HTTP + گذرگاه پیام) در `products/uams/client/Uams.Client` و بسته آماده در `artifacts/Uams.Client.1.0.0.nupkg`.
- راهنمای PDF فارسی، لوگوی شرکت و Health check.
- ماژول GIS: هنگام ایجاد کاربر ویرایشگر در زیرسامانه نیازمند ویرایشگر و فعال بودن ماژول، درخواست `WorkspaceRequested` در همان تراکنش ثبت و روی گذرگاه پیام منتشر می‌شود.

## API یکپارچه‌سازی

| متد | مسیر | توضیح |
|---|---|---|
| GET | `/api/v1/integration/captcha?subsystem=...` | دریافت کپچا |
| POST | `/api/v1/integration/login` | ورود داخلی/دامنه؛ خروجی JWT یا چالش OTP |
| POST | `/api/v1/integration/login/otp` | تأیید OTP و دریافت JWT |
| POST | `/api/v1/integration/token/validate` | اعتبارسنجی آنلاین JWT (هدر Bearer یا بدنه `token`) |
| POST | `/api/v1/integration/logout` | خروج و ابطال نشست با JWT |
| GET | `/api/v1/integration/user-info` | اطلاعات کاربر، گروه‌ها و نقش‌ها با JWT |
| POST | `/api/v1/integration/access` | بررسی دسترسی فعالیت‌ها با JWT |

نمونه‌های استفاده در [کلاینت](products/uams/client/Uams.Client/README.md) و [راهنمای کاربر](products/uams/docs/user-guide-fa.md) آمده است.

## پیکربندی

| کلید | کاربرد |
|---|---|
| `Security:OtpPepper` | کلید HMAC کد پیامکی (اجباری در Production) |
| `Security:JwtSigningKey` | کلید امضای JWT، حداقل ۳۲ نویسه (اجباری در Production) |
| `MessageBus:Enabled` / `Url` / `SubjectPrefix` | گذرگاه NATS؛ در Compose فعال است |
| `Sms:ProviderUrl` / `Sms:ApiKey` | درگاه HTTP ارسال پیامک؛ در نبود آن پیام‌ها در صف می‌مانند |
| `Sms__ProviderUrl` و ... | معادل متغیر محیطی تنظیمات بالا |
| `Ldap:Enabled`، `Host`، `Port`، `UseSsl`، `IgnoreCertificateErrors`، `BindDn`، `BindPassword`، `UserBaseDn`، `UserFilter`، `DisplayNameAttribute` | اتصال LDAP/Active Directory |
| `ConnectionStrings:Uams` | اتصال PostgreSQL |
| `Audit:CheckpointDirectory` / `DataProtection:KeysPath` | مسیر پایدار نقطه بازرسی و کلیدها |

## ساختار

- `products/uams/backend/src/Host` — میزبان ASP.NET Core و ماژول‌های Identity، Authorization، Activities، Delegation، Sessions، Security، Audit، Configuration، Integration.
- `products/uams/frontend` — رابط React؛ خروجی build در `wwwroot/app`.
- `products/uams/backend/tests/Uams.Tests` — آزمون‌های یکپارچه.
- `products/uams/client/Uams.Client` — کلاینت NuGet.
- `products/uams/docs` — راهنمای کاربر؛ PDF سرو‌شده در `wwwroot/help/uams-guide.pdf`.
- `docs/traceability/uams.md` — ماتریس دقیق قابلیت‌ها؛ [docs/STATUS.md](docs/STATUS.md) — نتیجه بررسی‌ها.
