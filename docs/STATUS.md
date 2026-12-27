# وضعیت تحویل UAMS

- تاریخ گزارش: 2026-12-27
- نسخه محصول: 1.0.0
- دامنه: فقط UAMS (تصمیم کاربر: «فعلاً فقط UAMS و برو پیاده کن»)؛ WebGIS پیاده‌سازی نشده است.
- پشته: ASP.NET Core 10 / C# 14، EF Core 10 + Npgsql، ASP.NET Core Identity، OpenIddict 7.10.1، PostgreSQL 18 + PostGIS 3.6 + ltree، React 19 + TypeScript 5.9 + Vite 8 + Ant Design 6 (RTL) + TanStack Query + Zustand + Zod + i18next + Vazirmatn + SignalR.

## ۱. وضعیت ماتریس ردیابی

`node scripts/check-traceability.mjs`:

```text
docs/traceability/shared.md: 494 requirement rows, 494 unique ids
docs/traceability/uams.md: 545 requirement rows, 545 unique ids, statuses={"پیاده‌شده":511,"پیاده‌شده — وابسته به سرویس بیرونی":12,"ناقص":17,"تصمیم باز مالک":3,"پیاده‌نشده":2}
docs/traceability/webgis-w.md: 681 requirement rows, 681 unique ids
```

- **shared.md**: ۲۷۷ ردیف D، ۲۰۰ ردیف G، ۱۰ ردیف T01–T10، ۷ ردیف M0–M6.
- **uams.md**: جزئیات کامل هر الزام، شاهد و شکاف در همان فایل.
- **webgis-w.md**: ۶۸۱ الزام کامل برای آینده؛ هیچ‌کدام در این تحویل «پیاده‌شده» علامت نخورده‌اند.

## ۲. فرمان‌های اجراشده و نتیجه واقعی

| فرمان/آزمون | نتیجه |
|---|---|
| `dotnet test products/uams/backend/tests/Uams.Tests/Uams.Tests.csproj` | **موفق: ۹/۹ آزمون یکپارچه** روی PostgreSQL 18/PostGIS 3.6 واقعی با Testcontainers؛ حدود ۶ ثانیه (پس از اصلاح isolate بودن تنظیمات تست با متغیرهای محیطی). شامل احراز هویت/ProblemDetails، درخت فعالیت و کنترل نقش مدیر ارشد، مدل منع/اعطا/نقش/گروه، حالت دستی، چرخه نشست/ورود مجدد/خاتمه مدیریتی و SignalR/گزارش، قفل و CAPTCHA، تنظیمات/بازه IP/گزارش فعالیت/Outbox، تشخیص دست‌کاری زنجیره audit و بازیابی، OIDC discovery/client credentials و validate آنلاین Bearer. |
| `npm run build` در `products/uams/frontend` | **موفق** (tsc + vite)؛ خروجی `wwwroot/app` با base `/app/`. هشدار Vite درباره اندازه chunk اصلی ≈۱٫۴۱۵MB (gzip ≈۴۳۵KB) — بهینه‌سازی code-splitting در M6 انجام می‌شود. |
| `PLAYWRIGHT_CHANNEL=chrome npm run test:e2e` | **موفق: ۳/۳ سفر**؛ یک‌بار روی سرور محلی (~۱۷ ثانیه) و بار نهایی روی تصویر ساخته‌شده Docker Compose (~۱۴ ثانیه): ۱) ورود مدیر، RTL/ناوبری/تنظیمات و پیام «تنظیمات ثبت شد»؛ ۲) ایجاد کاربر و اعطای دسترسی از UI، ورود در context دوم و ابطال زنده SignalR با پیام «پایان نشست کاربری»؛ ۳) گزارش‌ها پیش از «نمایش گزارش» خالی، پس از آن داده واقعی و مدال موفقیت «بررسی صحت سوابق». |
| `node scripts/check-traceability.mjs` | **موفق** (خروجی بالا). |
| `docker compose -f infrastructure/docker/docker-compose.yml up -d --build` | **موفق** پس از ریکاوری Docker Desktop (تلاش اول به‌دلیل خطای read-only فایل‌سیستم BuildKit خود Docker شکست خورد، نه کد)؛ تصویر `uams-uams:latest` ساخته شد، هر دو container سالم هستند (`uams-uams-1` healthy روی ۵۰۸۰ و `uams-postgres-1` healthy روی ۵۴۳۳). ورودی تصویر اکنون migration را با retry انجام می‌دهد تا خطای گذرای آماده‌نشدن DB باعث کرش نشود. |
| migration/seed محلی روی PostgreSQL 18 تازه | **موفق**: ساخت schemaها، افزونه‌ها، جداول، ایندکس‌ها، triggerها؛ seed تنظیمات، UAMS و ۱۰ فعالیت، مدیر ارشد و کلاینت OIDC نمونه. |

### پوشش آزمون خودکار در برابر ریزرفتارها

آزمون‌های یکپارچه رفتارهای اصلی سرور را پوشش می‌دهند اما جای آزمون دستی هر ردیف را نمی‌گیرند. به‌طور خاص این موارد در کد پیاده شده‌اند ولی آزمون خودکار اختصاصی برای همه حالت‌هایشان وجود ندارد: جریان کامل Authorization Code + PKCE در مرورگر (discovery/client credentials/bearer validate آزمون شده)، ورود دومرحله‌ای با کد صحیح (کد نادرست/انقضا/قفل مسیر کد پیاده است)، محدودیت واقعی مبدأ IP پشت proxy، پایان نشست با بازگشت به صفحه ورود، بی‌فعالیتی چندتبی، هشدار پیامکی پس از ۵۰۰۰ سابقه، همه اعتبارسنجی‌های فرم‌های UI خارج از سفرهای Playwright.

## ۳. آنچه implemented است (با شاهد کد)

- **Backend:** `products/uams/backend/src/Host/Modules/*`، `Pages/Login.cshtml`، `Data/UamsDbContext.cs`، migration اولیه و seeder.
- **Frontend:** `products/uams/frontend/src/pages/*`، `App.tsx`، `components.tsx`، `api.ts`، `utils.ts` و build بومی در `wwwroot/app`.
- **Ops:** `infrastructure/docker/uams.Dockerfile`، `docker-compose.yml`، `.env.example`، `infrastructure/nginx/uams.conf`، `.github/workflows/ci.yml`، `scripts/check-traceability.mjs`.
- **Docs:** `README.md` و همه فایل‌های `docs/`؛ راهنمای کاربر در `products/uams/docs/user-guide-fa.md`.

## ۴. شکاف‌ها و کارهای باقی‌مانده (به‌صراحت گزارش‌شده)

### الف) ناقص/پیاده‌نشده در ماتریس U

- ۱۷ ردیف «ناقص» و ۲ ردیف «پیاده‌نشده»: فیلتر ستونی/مرتب‌سازی کامل همه فهرست‌ها، کاتالوگ دسته‌های فعالیت، ویرایش مشخصات عضو از صفحه گروه، نمایش نخستین/آخرین ورود در UI، بازتاب کامل دسترسی گروه از طریق نقش در زبانه گروه‌ها، جست‌وجوی اختصاصی ویرایشگران، پاک‌سازی چالش‌های باز CAPTCHA پس از ورود موفق، کد خطای «اعتبار کد قبلی»، تشخیص تغییر غیرمجاز اطلاعات حساب (۲ ردیف)، قطع/خروج امن خودکار رابط در قطع کامل سرور.
- جزئیات و شناسه‌ها در [ابهامات و شکاف‌ها](requirements/ambiguities.md).

### ب) وابسته به سرویس بیرونی/تصمیم مالک

- ۱۲ ردیف وابسته: حساب سازمانی/Federation-LDAPS، ارسال واقعی SMS، هشدار پیامکی حجم، تحویل SessionRevoked به محصولات بیرونی.
- ۳ ردیف تصمیم باز: ترتیب فعالیت‌های هم‌سطح (تعارض عنوان/ترتیب واردشده) و تولید ساختار فعالیت‌های منطقه‌ای (دو ردیف).
- ۲۳ ابهام/تصمیم باز در `docs/requirements/ambiguities.md` ثبت شده و پاسخ داده نشده است؛ از جمله سیاست «منع فوری در حالت دستی» که فعلاً به‌صورت امن پیاده شده و نیازمند تأیید مالک است.

### ج) کارهای عملیاتی/تکمیلی

- **Outbox replay مدیریتی:** صف، retry، backoff و dead-letter در Worker هست؛ endpoint بازپخش مدیریتی همان `eventId` و تحویل به مصرف‌کننده واقعی WebGIS در این دامنه ساخته نشده است.
- **WebGIS و SDKهای مصرف‌کننده:** طبق محدوده مصوب ساخته نشدند؛ فقط قرارداد OIDC/API/رویداد و ماتریس‌ها آماده است.
- **M6:** آزمون بار ۱۰/۵۰/۱۰۰ نشست، PITR/بازیابی، تست نفوذ، سخت‌سازی Production، بسته آفلاین و راهنمای SDK انجام نشده است.
- **CI:** فایل workflow نوشته شده اما اجرای واقعی GitHub Actions در این workstation ممکن نبود؛ همان گام‌ها به‌صورت محلی (build، test، migration/seed، `dotnet ef migrations has-pending-model-changes` با نتیجه «No changes have been made to the model since the last migration») اجرا شدند.
- **ابزار package manager فرانت‌اند:** فایل `pnpm-workspace.yaml` و `packageManager` برای pnpm تنظیم شده‌اند، اما نصب واقعی و lockfile این تحویل به‌دلیل کندی/اختلال رجیستری در محیط محلی با npm انجام شد (`package-lock.json`) و Dockerfile/CI نیز از `npm ci --legacy-peer-deps` استفاده می‌کنند. مهاجرت به pnpm با `pnpm import` در M6/CI انجام می‌شود؛ این یک انحراف ابزار توسعه است، نه تغییر قرارداد محصول.
- **آزمون‌های خودکار Production:** گواهی‌های واقعی OIDC، اتصال SMS/Federation و استقرار پشت Nginx TLS در این workstation انجام نشده‌اند.

## ۵. قدم بعدی پیشنهادی

1. تأیید یا اصلاح تصمیم‌های باز (به‌ویژه AMB-U-01/02/03/05/12/15/21) توسط مالک محصول.
2. رفع ردیف‌های «ناقص» و «پیاده‌نشده» ماتریس U و افزودن آزمون‌های تکمیلی OTP/Authorization Code/UI.
3. تأمین Federation/LDAPS، سرویس‌دهنده SMS، گواهی‌های OIDC Production و محل مستقل checkpoint.
4. پس از تکمیل UAMS، ورود به M2 (WebGIS) فقط با تأیید مجدد دامنه.
