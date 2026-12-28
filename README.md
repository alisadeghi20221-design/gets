# UAMS و WebGIS — هویت سازمانی و عملیات مکانی شبکه انتقال برق

دو محصول مستقل بر پایه سند مرجع `D:\UAMS-WebGIS.md`: **UAMS** (سامانه مدیریت دسترسی کاربران سازمانی؛ ASP.NET Core/OpenIddict/PostgreSQL-ltree) و **WebGIS** (سامانه عملیات مکانی شبکه انتقال برق؛ ASP.NET Core/PostGIS/OpenLayers/PostgreSQL مستقل). این دو فقط از طریق OIDC، API اعتبارسنجی/مجوز آنلاین و Outbox/Inbox امضاشده به هم وصل‌اند؛ هیچ جدول/پایگاه‌داده‌ای مشترک ندارند. هسته Map/Edit/Versioning/Profiles/Reports/Dashboards/Devices و یکپارچگی UAMS تحویل شده اما پیاده‌سازی WebGIS هنوز پوشش کامل پیوست W نیست؛ جزئیات صادقانه در [docs/STATUS.md](docs/STATUS.md) و ماتریس [webgis-w.md](docs/traceability/webgis-w.md) آمده است.

## شروع سریع (Docker Compose)

پیش‌نیاز: Docker Desktop/Engine با پشتیبانی Compose.

```powershell
docker compose -f infrastructure/docker/docker-compose.yml up -d --build
```

- **UAMS:** <http://localhost:5080> — ورود توسعه `admin` / `Admin@12345` (فقط Development؛ با `UAMS_ADMIN_PASSWORD` قابل تغییر). سلامت `/health/live` و `/health/ready`؛ مستندات API در Development: `/scalar` و `/openapi/v1.json`.
- **WebGIS:** <http://localhost:5081> (و `/app/map`) — ورود فقط از طریق UAMS OIDC. حساب‌های نمونه Development (در صورت `Seed:DemoWebGisUsers=true`): `webgisuser` (مشاهده)، `webgiseditor` (ویرایش/نسخه خصوصی) و `webgismanager` (انتشار/مدیریت) با رمز `WebGis@12345`؛ مدیر ارشد `admin` نیز همه مجوزها را دارد. سلامت `/health/ready`، مستندات Development `/scalar`.
- **حداقل‌های WebGIS در UAMS:** زیرسامانه `WEBGIS` با ۴۴ گره فعالیت (شامل گروه `WebGIS.Areas` و سه امور نمونه)، نقش/گروه‌های «کاربر/ویرایشگر/مدیر WebGIS» با دسترسی پله‌ای امور (کاربر فقط `AM-01`، ویرایشگر `AM-01`+`AM-02`، مدیر هر سه) و کلاینت OIDC `webgis-bff`. این داده‌ها idempotent seed می‌شوند و از صفحه «فعالیت‌ها»، «نقش‌ها»، «گروه‌ها» و «کاربران» UAMS قابل مدیریت‌اند.
- داده‌ها در volumeهای مستقل `uams_pgdata18`، `uams_checkpoints`، `uams_keys`، `uams_dataprotection` و `webgis_pgdata18` نگه داشته می‌شوند (دو container و دو کاربر/DB جدا: `uams` روی 5433 و `webgis` روی 5434).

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

### اجرای محلی WebGIS

```powershell
# ۱. PostgreSQL 18/PostGIS مستقل WebGIS
docker run -d --name webgis-postgres -e POSTGRES_USER=webgis -e POSTGRES_PASSWORD=webgis_dev_password -e POSTGRES_DB=webgis -p 5434:5432 -v webgis_pgdata18:/var/lib/postgresql postgis/postgis:18-3.6
# ۲. ساخت رابط کاربری (خروجی در wwwroot/app بک‌اند)
cd products/webgis/frontend; npm ci --legacy-peer-deps; npm run build; cd ../../..
# ۳. اجرای بک‌اند (Development؛ migration/seed خودکار) - UAMS باید روی 5080 در دسترس باشد
$env:ASPNETCORE_ENVIRONMENT='Development'; $env:ASPNETCORE_URLS='http://127.0.0.1:5081'
dotnet run --project products/webgis/backend/src/Host/WebGis.Host.csproj
```

`Oidc:Authority` توسعه `http://localhost:5080` است؛ در Compose `Oidc:InternalAuthority`/`Uams:InternalBaseUrl` به `http://uams:8080` اشاره می‌کنند و UAMS با `Oidc__Issuer=http://localhost:5080` توکن صادر می‌کند. تغییر تنظیمات OIDC/اعتبارنامه‌ها را از متغیر محیطی یا secret store انجام دهید. در Production مقادیر `Oidc__Issuer`، `Oidc__ClientSecret`، `Integration__UamsOutboxHmacSecret` و `Dashboard__LinkSigningKey` باید تأمین شوند.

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
dotnet test products/webgis/backend/tests/WebGis.Tests/WebGis.Tests.csproj

# build رابط کاربری مستقل WebGIS
cd products/webgis/frontend; npm ci --legacy-peer-deps; npm run build; cd ../../..

# اعتبارسنجی ماتریس ردیابی
node scripts/check-traceability.mjs

# آزمون مرورگر (نیازمند سرور در حال اجرا روی ۵۰۸۰)
cd products/uams/frontend
$env:PLAYWRIGHT_CHANNEL='chrome'   # یا بعد از نصب chromium توسط playwright حذف شود
npm run test:e2e
```

وضعیت واقعی اجراشده و شکاف‌ها در [docs/STATUS.md](docs/STATUS.md) ثبت شده است. آخرین نتایج: **UAMS ۱۰/۱۰** و **WebGIS ۱۶/۱۶** آزمون یکپارچه روی PostgreSQL/PostGIS واقعی؛ E2E واقعی مرورگر برای ورود OIDC کاربر WebGIS، نقشه OpenLayers، ایجاد نسخه خصوصی، ابطال زنده نشست از UAMS via Outbox/SignalR، درج با قالب، درج گروهی اتمیک و Snap دقیق موفق؛ **Playwright UAMS ۳/۳ موفق**. build هر دو فرانت‌اند موفق؛ اعتبارسنجی ماتریس‌ها موفق.

## ساختار مخزن

```text
products/uams/frontend/                 React 19 + TypeScript + Vite + Ant Design RTL + TanStack Query + Zustand + Zod + i18next
products/uams/backend/src/Host/         ASP.NET Core 10 Host؛ Modules/{Identity,Applications,Activities,Authorization,Delegation,Sessions,Security,Audit,Configuration,Integration}
products/uams/backend/src/Host/Data/    DbContext + migrationها + seeder
products/uams/backend/src/Host/Pages/   Login Razor Page فارسی
products/uams/backend/tests/Uams.Tests/ xUnit + Testcontainers + آزمون‌های API
products/uams/docs/                     مستندات محصول/راهنما
products/webgis/frontend/               React 19 + TypeScript + Vite + Ant Design RTL + TanStack Query + Zustand + OpenLayers + i18next
products/webgis/backend/src/Host/       ASP.NET Core 10 Host؛ Gateway/OIDC BFF + Common + Modules (Catalog/Versioning/Profiles/Operations/Network) + Data/Migrations
products/webgis/backend/tests/WebGis.Tests/ xUnit + Testcontainers + ۹ آزمون یکپارچه WebGIS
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
- **WebGIS:** نقشه OpenLayers با کاتالوگ داینامیک چهار نوع موجودیت/چهار لایه و ۸۱ عارضه نمونه ۲۳۰kV (۲۵ دکل، ۴۲ خط انتقال، ۶ پست و ۸ ترانسفورماتور قدرت) با چیدمان شبکه انتقال سه‌اموری و منابع پست؛ **سیمبولوژی پیشرفته لایه‌ها:** نمادهای برداری نقطه (دایره/مثلث/مربع/لوزی/ستاره/صلیب) یا **تصویر PNG سفارشی** (آپلود PNG تا ۵۱۲KB و ۱۰۲۴×۱۰۲۴ با اعتبارسنجی سمت سرور و ذخیره به‌صورت data URL در استایل لایه)، رنگ/ضخامت/شفافیت، نوع خط (پیوسته/خط‌چین/نقطه‌چین) و **هاشور چندضلعی‌ها** (مورب، ضربدری، افقی، عمودی، نقطه‌ای با رنگ/شفافیت/فاصله قابل تنظیم)؛ راهنمای نماد واقعی در سایدبار لایه‌ها و ویرایشگر سیمبولوژی با پیش‌نمایش زنده (فقط مدیران دارای مجوز مدیریت لایه‌ها)؛ **لایه‌ها به‌صورت درختی/دسته‌بندی‌شده** هستند (نمونه: «تجهیزات خط» شامل دکل‌های انتقال و خطوط انتقال هوایی، «تجهیزات پست» شامل پست‌های انتقال؛ پشتیبانی از چند سطح زیرگروه، جمع‌کردن/بازکردن گروه و چک‌باکس گروهی با حالت نیمه‌انتخاب)؛ **درج با قالب ترکیبی (Composite Template):** کاربر در یک نسخه خصوصی یک مدل نمونه را می‌کشد (مثلاً یک پست به‌همراه دو ترانسفورماتور قدرت در موقعیت‌های دلخواه) و با دکمه «ثبت قالب ترکیبی از مدل ترسیم‌شده» والد و هر تعداد تجهیز فرزند (نقطه/خط/چندضلعی با هر نوع تجهیز) را انتخاب و به‌عنوان قالب ذخیره می‌کند؛ موقعیت و شکل فرزندان نسبت به والد (متر) و مقادیر مشخصاتشان ثبت می‌شود. بعد از آن در فرم درج همان نوع والد، با انتخاب قالب ترکیبی و رسم فقط هندسه والد، سرور در همان تراکنش والد و همه تجهیزات همراه را با کدهای مشتق‌شده (`PARENT-1`, `PARENT-2` …) درج می‌کند؛ فرم درج تعداد تجهیزات همراه را نمایش می‌دهد و درج گروهی نیز از قالب ترکیبی پشتیبانی می‌کند. قالب نمونه «پست ۲۳۰ کیلوولت با دو ترانسفورماتور قدرت» در Seeder ساخته می‌شود؛ ساخت قالب ترکیبی برای کاربران دارای مجوز درج/قالب (ویرایشگر و مدیر) و استفاده از آن برای دارنده `WebGIS.Templates.Execute` مجاز است.؛ **ورود و خروج داده‌های مکانی (صفحه «ورود و خروج داده»):** خروجی لایه‌های منتشرشده به Shapefile (ZIP)، KML، KMZ، File Geodatabase (GDB در ZIP) و GeoJSON با رعایت دسترسی امور؛ ورود همان فرمت‌ها و MDB (Personal Geodatabase با GDAL/PGeo و MDBTools) به‌صورت لایه جدید با طرح‌واره خودکار از فیلدهای فایل، تخصیص به امور انتخابی و ثبت در یک بازنگری جدید؛ تبدیل فرمت در همان کانتینر WebGIS با GDAL/OGR انجام می‌شود و ورود داده به مجوز `WebGIS.Field.Import` نیاز دارد؛ **نوار ابزار بالای نقشه کاملاً ایکونی** با Tooltip و Popoverهای کشویی برای انتخاب نقشه پایه/نوع اندازه‌گیری؛ **سایدبار منوی اصلی و سایدبار لایه‌ها/امور هر دو قابل بستن و بازکردن‌اند:** منوی اصلی (سمت راست) با دکمه متنی «بستن منو / باز کردن منو» در هدر، و پنل لایه‌ها/امور با دکمه «بستن» در بالای پنل یا آیکون نوار ابزار؛ پس از بستن پنل نقشه، دکمه شناور «پنل لایه‌ها و امور» روی گوشه نقشه برای بازکردن ظاهر می‌شود و وضعیت نمایش آن‌ها در مرورگر ذخیره می‌شود؛ **شروع ویرایش یک‌کلیکی** (ساخت نسخه خصوصی، فعال‌سازی لایه مقصد و ابزار درج)، ویرایش در نسخه خصوصی (Draw/Modify/فرم داینامیک/حذف) با اعتبارسنجی کامل سمت سرور؛ **Snapping رئوس/لبه‌ها** (قابل خاموش/روشن)؛ **قالب درج** با پیش‌پرکردن attrs (API مدیریت قالب + چهار قالب نمونه)؛ **درج گروهی** چند هندسه با یک قالب/مشخصات مشترک و ثبت اتمیک دسته‌ای؛ **ابزار اندازه‌گیری فاصله/مساحت**؛ **ابزار اطلاعات تجهیز (i) در نوار ابزار:** با فعال‌کردن آن و کلیک روی عارضه، اطلاعات کامل تجهیز در یک مودال (کد، امور، نوع، لایه، هندسه، منبع، بازنگری و همه فیلدهای طرح‌واره + دکمه بزرگ‌نمایی) نمایش داده می‌شود و کلیک عادی روی عارضه دیگر پنل اطلاعات باز نمی‌کند؛ **جدول کامل داده‌های هر لایه** تنها جدول برنامه است و در پنل پایین‌چسبیده به صفحه (Dock) با انتخاب لایه، جست‌وجو، مرتب‌سازی، صفحه‌بندی و ستون‌های داینامیک نمایش داده می‌شود؛ ارتفاع آن با کشیدن دستگیره بالا/پایین قابل تغییر است (دوبار کلیک = اندازه پیش‌فرض، ذخیره ارتفاع در مرورگر) و کلیک روی سطر آن همان مودال اطلاعات تجهیز را باز می‌کند؛ **صفحه تحلیل شبکه (Geometric Network):** ساخت شبکه و جانکشن‌ها از داده‌های GIS با تعیین نوع تجهیزات منبع (مثلاً «پست انتقال» به‌عنوان Source) و تلورانس اتصال؛ تجهیزات نقطه‌ای روی انتهای خطوط به جانکشن تبدیل می‌شوند، انتهای خطوط بدون تجهیز جانکشن مصنوعی می‌گیرد و تجهیز منبع (پلیگون پست) به جانکشن داخل خود متصل می‌شود؛ نمایش جانکشن‌ها در جدول (کد، نوع، درجه/تعداد یال، منبع متصل) و روی نقشه OpenLayers با تجهیز منبع خط‌چین نارنجی و جانکشن منبع ستاره‌دار؛ جهت جریان از جانکشن‌های متصل به تجهیزات منبع محاسبه و با رنگ یال‌ها (سبز هم‌جهت، آبی خلاف جهت، نارنجی خط‌چین نامعین، خاکستری خط‌چین بدون جهت) و پیکان‌های سفید نمایش داده می‌شود؛ ذخیره ساخت شبکه و نتیجه آخر همراه نسخه مرجع و نمایش خودکار نتیجه پس از بازگشت/رفرش بدون نیاز به اجرای مجدد؛ Trace اتصال/مسیر/بالادست/پایین‌دست؛ Reconcile سه‌طرفه/حل تعارض/انتشار اتمیک با تاریخچه، advisory lock و رد replay؛ پروفایل‌های نقشه؛ گزارش‌های overall/layer؛ کاتالوگ داشبورد با API مدیریت و پیوند نمایش موقت امضاشده/بدون کش؛ رجیستری دستگاه با اعتبارنامه هش‌شده و نمایش یک‌باره؛ UI فارسی RTL، ورود OIDC از UAMS، ابطال زنده SignalR؛ **امور/محدوده سازمانی** با حدود دسترسی از UAMS و پنهان‌سازی کامل تجهیزات امور غیرمجاز در نقشه/API/گزارش/شبکه؛ لیست امور قابل دسترسی در سایدبار لایه‌ها با چک‌باکس خاموش/روشن (اعمال هم‌زمان روی نقشه، شمارش لایه‌ها و جدول لایه). عملیات مکانی سرور (Buffer/Clip/Overlay)، بسته میدان و پنج گزارش رسمی همچنان پیاده نشده‌اند (جزئیات در STATUS و ماتریس W).

## استقرار Production (خلاصه)

1. محیط `Production`، اتصال DB از secret store، `Security__OtpPepper` و `Seed__AdminPassword` (فقط برای اولین seed) از محیط؛ هیچ رمز پیش‌فرض Production وجود ندارد.
2. گواهی‌های PFX امضا و رمزنگاری OIDC و رمز آن‌ها (`Oidc__SigningCertificatePath`, `Oidc__EncryptionCertificatePath`, `Oidc__CertificatePassword`) و نگهداری پایدار کلیدهای Data Protection (`DataProtection__KeysPath`) و کلید HMAC Outbox (`Integration__OutboxHmacSecret`).
3. TLS در Nginx داخلی (نمونه در [infrastructure/nginx/uams.conf](infrastructure/nginx/uams.conf))؛ ForwardedHeaders فقط با `ForwardedHeaders__KnownProxies`.
4. مقصد Outbox (`Integration__WebGISOutboxUrl`) و سرویس‌دهنده SMS/Federation واقعی؛ محل مستقل/WORM برای checkpointها؛ migration کنترل‌شده پیش از ترافیک؛ پشتیبان WAL/PITR.
5. مستندات API/Scalar در Production به‌صورت پیش‌فرض خاموش است (`Docs__Enabled=false`).
6. **WebGIS Production:** `Oidc__Authority` عمومی، `Oidc__InternalAuthority` اختیاری، `Oidc__ClientSecret` از secret store، `Integration__UamsOutboxHmacSecret` مشترک با UAMS، `Dashboard__LinkSigningKey`، `Dashboard__BiBaseUrl` در صورت وجود BI؛ `Database__MigrateOnStartup` را تحت کنترل migration قرار دهید؛ DataProtection/TicketStore در حافظه فعلاً تک‌نمونه است (مقیاس افقی نیاز به store پایدار دارد)؛ گواهی‌های OIDC UAMS در Production باید PFX پایدار باشند.

جزئیات بیشتر در [docs/architecture.md](docs/architecture.md)، [docs/plan.md](docs/plan.md)، [docs/requirements/ambiguities.md](docs/requirements/ambiguities.md) و [docs/STATUS.md](docs/STATUS.md).

## مستندات

| سند | محتوا |
|---|---|
| [docs/traceability/README.md](docs/traceability/README.md) | راهنمای ماتریس‌های ردیابی و شمارش‌ها |
| [docs/traceability/uams.md](docs/traceability/uams.md) | ۵۴۵ الزام پیوست U با وضعیت و شاهد |
| [docs/traceability/webgis-w.md](docs/traceability/webgis-w.md) | ۶۸۱ الزام پیوست W با وضعیت تحویل مرحله‌ای/شکاف‌ها |
| [docs/traceability/shared.md](docs/traceability/shared.md) | ۴۹۴ الزام فصل‌های ۱–۱۰، G01–G13، T01–T10 و M0–M6 |
| [docs/requirements/ambiguities.md](docs/requirements/ambiguities.md) | تعارض‌ها، ابهامات، تصمیم‌های باز و شکاف‌ها |
| [docs/architecture.md](docs/architecture.md) | معماری، وابستگی ماژول‌ها و امنیت |
| [docs/data-model.md](docs/data-model.md) | مدل داده، جدول‌ها، قیدها، ایندکس‌ها و triggerها |
| [docs/contracts/openapi.yaml](docs/contracts/openapi.yaml) | قرارداد API نسخه ۱ |
| [docs/contracts/events/README.md](docs/contracts/events/README.md) | قرارداد رویدادها و JSON Schemaها |
| [docs/adr/](docs/adr/) | ADRهای ۰۰۰۱ تا ۰۰۰۴ |
| [docs/plan.md](docs/plan.md) | برنامه اجرایی M0 تا M6 |
| [docs/STATUS.md](docs/STATUS.md) | وضعیت UAMS+WebGIS، فرمان‌های اجراشده، نتایج، شکاف‌ها و قدم بعد |
| [products/webgis/docs/BASEMAP_API.md](products/webgis/docs/BASEMAP_API.md) | قرارداد API ماژول مدیریت نقشه پایه، کاشی امن، چاپ و مدیریت |
| [products/webgis/docs/BASEMAP_DEPLOYMENT.md](products/webgis/docs/BASEMAP_DEPLOYMENT.md) | پیکربندی، افزودن XYZ/WMTS، استقرار آفلاین، migration/rollback و آزمون‌ها |
| [products/webgis/docs/openapi/basemap.yaml](products/webgis/docs/openapi/basemap.yaml) | OpenAPI ماژول Basemap |
| [products/uams/docs/user-guide-fa.md](products/uams/docs/user-guide-fa.md) | راهنمای کاربر (همان سند قابل دریافت از UI) |

## هشدار توسعه

رمزها، راز کلاینت‌های OIDC (`dev-webgis-secret-change-me`)، pepper، کلیدهای HMAC/امضای پیوند داشبورد، رمز حساب‌های نمونه و پایگاه‌های داده Development فقط برای اجرای محلی‌اند و نباید در Production استفاده شوند. حساب ارشد و کاربران نمونه WebGIS نیز باید غیرفعال/تغییر داده شوند. هیچ وابستگی زمان اجرا به CDN یا اینترنت عمومی وجود ندارد (فونت‌ها و OpenLayers بومی bundle شده‌اند).
