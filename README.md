# UAMS — سامانه مدیریت دسترسی کاربران سازمانی

پیاده‌سازی محصول مستقل **UAMS** بر پایه سند مرجع `D:\UAMS-WebGIS.md` با معماری **Modular Monolith، Hybrid Metadata-Driven، پایگاه داده مستقل PostgreSQL 18/PostGIS و یکپارچه‌سازی OIDC/API/Outbox**. دامنه این تحویل فقط UAMS است؛ محصول WebGIS و موتور GIS پیاده‌سازی نشده و ماتریس الزامات آن برای M2–M6 حفظ شده است.

## شروع سریع (Docker Compose)

پیش‌نیاز: Docker Desktop/Engine با پشتیبانی Compose.

```powershell
docker compose -f infrastructure/docker/docker-compose.yml up -d --build
```

- آدرس محلی: <http://localhost:5080>
- ورود توسعه: نام کاربری `admin` و رمز `Admin@12345` (فقط Development؛ با `UAMS_ADMIN_PASSWORD` قابل تغییر است). این رمز را در استقرار واقعی استفاده نکنید.
- سلامت: `/health/live` و `/health/ready`؛ مستندات API در Development: `/scalar` و `/openapi/v1.json`.
- داده‌ها در volumeهای `uams_pgdata18`، `uams_checkpoints`، `uams_keys` و `uams_dataprotection` نگه داشته می‌شوند.

Compose فعلی برای توسعه/نمایش است (`ASPNETCORE_ENVIRONMENT=Development`) و از گواهی‌های توسعه OIDC استفاده می‌کند. استقرار Production باید طبق بخش «استقرار Production» تنظیم شود.

## اجرای محلی بدون Docker برای برنامه (توسعه)

پیش‌نیازها: .NET SDK 10.0.100 یا جدیدتر (این workstation آن را در `D:\tools\dotnet10` دارد)، Node.js 20.19+/22، Docker برای PostgreSQL (یا Testcontainers).

```powershell
# ۱. PostgreSQL 18 + PostGIS/ltree
docker run -d --name uams-postgres -e POSTGRES_USER=uams -e POSTGRES_PASSWORD=uams_dev_password -e POSTGRES_DB=uams -p 5433:5432 -v uams_pgdata18:/var/lib/postgresql postgis/postgis:18-3.6

# ۲. ساخت رابط کاربری (خروجی در wwwroot/app بک‌اند)
cd products/uams/frontend
npm ci --legacy-peer-deps
npm run build
cd ../../..

# ۳. اجرای بک‌اند با محیط Development (migration و seed خودکار)
$env:ASPNETCORE_ENVIRONMENT='Development'
$env:ASPNETCORE_URLS='http://127.0.0.1:5080'
dotnet run --project products/uams/backend/src/Host/Uams.Host.csproj
```

در این workstation اگر `dotnet` پیش‌فرض نسخه قدیمی‌تری بود، از `D:\tools\dotnet10\dotnet.exe` استفاده کنید (`global.json` نسخه ۱۰ را الزام می‌کند). اجرای دستی frontend با `npm run dev` روی پورت ۵۱۷۳ پشتیبانی می‌شود (پروکسی Vite به ۵۰۸۰)؛ مسیر اصلی `http://127.0.0.1:5173/app/activities` است.

### فقط اجرای migration/seed

```powershell
dotnet run --project products/uams/backend/src/Host/Uams.Host.csproj -- --migrate
```

یا با ابزار EF Core (نسخه ۱۰):

```powershell
dotnet tool install dotnet-ef --global --version 10.0.16
dotnet ef database update --project products/uams/backend/src/Host/Uams.Host.csproj --startup-project products/uams/backend/src/Host/Uams.Host.csproj
```

## آزمون‌ها

```powershell
# آزمون یکپارچه بک‌اند روی PostgreSQL/PostGIS واقعی (Docker لازم است؛ Testcontainers)
dotnet test products/uams/backend/tests/Uams.Tests/Uams.Tests.csproj

# اعتبارسنجی ماتریس ردیابی
node scripts/check-traceability.mjs

# آزمون مرورگر (نیازمند سرور در حال اجرا روی ۵۰۸۰)
cd products/uams/frontend
$env:PLAYWRIGHT_CHANNEL='chrome'   # یا بعد از نصب chromium توسط playwright حذف شود
npm run test:e2e
```

وضعیت واقعی اجراشده و شکاف‌ها در [docs/STATUS.md](docs/STATUS.md) ثبت شده است. خلاصه آخرین اجرا: **۹/۹ آزمون یکپارچه** و **۳/۳ سفر Playwright** موفق؛ build فرانت‌اند موفق همراه با هشدار اندازه chunk؛ اعتبارسنجی ماتریس‌ها موفق.

## ساختار مخزن

```text
products/uams/frontend/                 React 19 + TypeScript + Vite + Ant Design RTL + TanStack Query + Zustand + Zod + i18next
products/uams/backend/src/Host/         ASP.NET Core 10 Host؛ Modules/{Identity,Applications,Activities,Authorization,Delegation,Sessions,Security,Audit,Configuration,Integration}
products/uams/backend/src/Host/Data/    DbContext + migrationها + seeder
products/uams/backend/src/Host/Pages/   Login Razor Page فارسی
products/uams/backend/tests/Uams.Tests/ xUnit + Testcontainers + آزمون‌های API
products/uams/docs/                     مستندات محصول/راهنما
packages/dotnet و packages/typescript/  رزرو مسیر برای SDKهای محصولات مصرف‌کننده (در دامنه فعلی ساخته نشده‌اند)
infrastructure/docker/                  Dockerfile، docker-compose، env نمونه
infrastructure/nginx/                   نمونه reverse proxy TLS و WebSocket
docs/                                   ردیابی، معماری، ADR، ابهامات، قراردادها، برنامه و وضعیت
scripts/check-traceability.mjs          اعتبارسنجی خودکار ماتریس‌ها
```

## قابلیت‌های کلیدی پیاده‌شده

- ورود فارسی RTL با حساب داخلی، CAPTCHA پنج‌حرفی، OTP شش‌رقمی (صف پیامک)، قفل حساب/مبدأ، محدودیت بازه IP، سیاست رمز، صفحه ورود با نام/نشان سازمان، نسخه و پیام‌های دقیق.
- نشست مرجع در DB: یک نشست فعال برای هر کاربر/زیرسامانه، خاتمه فقط همان زیرسامانه در ورود مجدد، بی‌فعالیتی مشترک بین تب‌ها با Heartbeat جدا، SignalR برای ابطال زنده، ابطال آنلاین توکن‌های Bearer.
- مدیریت فعالیت‌ها به‌صورت درخت `ltree` با GiST، جلوگیری از چرخه در DB، انتقال JSON ساختار با حفظ جایگاه/ویژگی‌ها، فعالیت ورود محافظت‌شده.
- مجوز رابطه‌ای چهارمسیره با منع مقدم، اعطای مجدد همان تخصیص، خواندن از نمای مؤثر نسخه‌دار، حالت خودکار/دستی/روزانه، درخت رنگی و بررسی batch برای چند کاربر/فعالیت.
- چرخه عمر کاربران (داخلی/سازمانی با آداپتور)، گروه‌ها، نقش‌ها، مدیران زیرسامانه؛ خروجی اکسل کاربران/گروه‌ها/نقش‌ها/مدیران؛ Outbox `WorkspaceRequested` در ایجاد ویرایشگر.
- تنظیمات سازمان و سیاست‌های امنیتی، بازه‌های IP، پرچم‌های ویژگی، گزارش‌های ورود/خروج، فعالیت کاربران، تغییرات، خطاها و بررسی صحت زنجیره هش با checkpoint بیرونی.
- OIDC: discovery، Authorization Code + PKCE، Refresh، Client Credentials، userinfo و end-session؛ APIهای نسخه‌دار `/api/v1` با ProblemDetails.

## استقرار Production (خلاصه)

1. محیط `Production`، اتصال DB از secret store، `Security__OtpPepper` و `Seed__AdminPassword` (فقط برای اولین seed) از محیط؛ هیچ رمز پیش‌فرض Production وجود ندارد.
2. گواهی‌های PFX امضا و رمزنگاری OIDC و رمز آن‌ها (`Oidc__SigningCertificatePath`, `Oidc__EncryptionCertificatePath`, `Oidc__CertificatePassword`) و نگهداری پایدار کلیدهای Data Protection (`DataProtection__KeysPath`) و کلید HMAC Outbox (`Integration__OutboxHmacSecret`).
3. TLS در Nginx داخلی (نمونه در [infrastructure/nginx/uams.conf](infrastructure/nginx/uams.conf))؛ ForwardedHeaders فقط با `ForwardedHeaders__KnownProxies`.
4. مقصد Outbox (`Integration__WebGISOutboxUrl`) و سرویس‌دهنده SMS/Federation واقعی؛ محل مستقل/WORM برای checkpointها؛ migration کنترل‌شده پیش از ترافیک؛ پشتیبان WAL/PITR.
5. مستندات API/Scalar در Production به‌صورت پیش‌فرض خاموش است (`Docs__Enabled=false`).

جزئیات بیشتر در [docs/architecture.md](docs/architecture.md)، [docs/plan.md](docs/plan.md)، [docs/requirements/ambiguities.md](docs/requirements/ambiguities.md) و [docs/STATUS.md](docs/STATUS.md).

## مستندات

| سند | محتوا |
|---|---|
| [docs/traceability/README.md](docs/traceability/README.md) | راهنمای ماتریس‌های ردیابی و شمارش‌ها |
| [docs/traceability/uams.md](docs/traceability/uams.md) | ۵۴۵ الزام پیوست U با وضعیت و شاهد |
| [docs/traceability/webgis-w.md](docs/traceability/webgis-w.md) | ۶۸۱ الزام پیوست W (دامنه آینده) |
| [docs/traceability/shared.md](docs/traceability/shared.md) | ۴۹۴ الزام فصل‌های ۱–۱۰، G01–G13، T01–T10 و M0–M6 |
| [docs/requirements/ambiguities.md](docs/requirements/ambiguities.md) | تعارض‌ها، ابهامات، تصمیم‌های باز و شکاف‌ها |
| [docs/architecture.md](docs/architecture.md) | معماری، وابستگی ماژول‌ها و امنیت |
| [docs/data-model.md](docs/data-model.md) | مدل داده، جدول‌ها، قیدها، ایندکس‌ها و triggerها |
| [docs/contracts/openapi.yaml](docs/contracts/openapi.yaml) | قرارداد API نسخه ۱ |
| [docs/contracts/events/README.md](docs/contracts/events/README.md) | قرارداد رویدادها و JSON Schemaها |
| [docs/adr/](docs/adr/) | ADRهای ۰۰۰۱ تا ۰۰۰۴ |
| [docs/plan.md](docs/plan.md) | برنامه اجرایی M0 تا M6 |
| [docs/STATUS.md](docs/STATUS.md) | وضعیت، فرمان‌های اجراشده، نتایج، شکاف‌ها و قدم بعد |
| [products/uams/docs/user-guide-fa.md](products/uams/docs/user-guide-fa.md) | راهنمای کاربر (همان سند قابل دریافت از UI) |

## هشدار توسعه

رمزها، راز کلاینت OIDC، pepper، کلیدها و پایگاه داده Development فقط برای اجرای محلی‌اند و نباید در Production استفاده شوند. حساب ارشد پیش‌فرض نیز باید پس از اولین استقرار تغییر کند. هیچ وابستگی زمان اجرا به CDN یا اینترنت عمومی وجود ندارد.
