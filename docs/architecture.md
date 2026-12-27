# معماری UAMS — Modular Monolith مستقل

## ۱. مرزها و محصولات

UAMS یک محصول مستقل با انتشار، مالکیت داده، حساب پایگاه داده، migration و Solution مستقل است. WebGIS در این دامنه ساخته نمی‌شود. هیچ جدول یا DbContext مشترکی بین دو محصول وجود ندارد و ارتباط آینده فقط از طریق OIDC، APIهای نسخه‌دار `/api/v1`، Outbox رویدادها و SDKها خواهد بود.

```text
                          ┌──────────────────────── UAMS (this repository) ───────────────────────┐
Browser (RTL React SPA) ──┼─► Nginx/HTTPS ─► ASP.NET Core 10 Host ─► UAMS Modular Monolith      │
  + Razor Login page      │                     │  Identity / Applications / Activities           │
                          │                     │  Authorization / Delegation / Sessions          │
                          │                     │  Security / Audit / Configuration / Integration│
                          │                     └──► PostgreSQL 18 + PostGIS + ltree (uams_db)     │
WebGIS BFF (M2+, not now)─┼─► OIDC Authorization Code + PKCE ────────────────────────────────► UAMS
  + future SDK clients    │    Bearer token / online session validation / Event outbox            │
                          └───────────────────────────────────────────────────────────────────────┘
```

- **Hybrid Metadata-Driven:** هسته هویت و دسترسی رابطه‌ای و type-safe است؛ استفاده از JSONB فقط برای `metadataJson` فعالیت/رویدادها و payload Outbox است. هیچ معماری EAV خالصی برای کاربر، نقش، مجوز یا گروه وجود ندارد.
- **Modular Monolith:** یک فرآیند قابل استقرار ASP.NET Core 10 با ماژول‌های هم‌مرز در `products/uams/backend/src/Host/Modules/<Module>` و schema مستقل پایگاه داده برای هر ماژول. برای کاهش پیچیدگی عملیاتی M0/M1، ماژول‌ها فعلاً در یک پروژه Host با namespace و پوشه مجزا هستند؛ مرز منطقی آن‌ها با DbSet/schema/سرویس/endpoint مشخص است و در صورت نیاز بدون تغییر قرارداد بیرونی به اسمبلی‌های جدا قابل تفکیک‌اند.

## ۲. ماژول‌ها و وابستگی‌ها

| ماژول | مسئولیت | جدول‌های اصلی (schema) | وابستگی به ماژول‌های دیگر |
|---|---|---|---|
| `Identity` | حساب داخلی/سازمانی، احراز هویت، سیاست رمز، چرخه عمر کاربر، OIDC endpoints و کلاینت‌ها | `identity.users`, `identity.external_identities`, `identity.user_claims`, `identity.user_tokens`, `oauth.*` | Applications (زیرسامانه)، Security (قفل/CAPTCHA/OTP/محدودیت مبدأ)، Sessions، Authorization (بررسی ورود/مجوز) |
| `Applications` | زیرسامانه‌ها، درخت فعالیت‌ها، پرچم ویرایشگر، فیلدهای ساختاری فعالیت | `applications.subsystems`, `applications.activities` | — (پایین‌ترین لایه دامنه) |
| `Authorization` | گرانت/منع مستقیم کاربر، گروه و نقش؛ محاسبه دسترسی مؤثر نسخه‌دار؛ درخت رنگی؛ بررسی batch | `authorization.groups`, `roles`, `user_groups`, `user_roles`, `group_roles`, `user_permissions`, `group_permissions`, `role_permissions`, `effective_access`, `effective_permissions`, `access_dirty` | Applications، Identity، Configuration (حالت به‌روزرسانی) |
| `Delegation` | انتصاب مدیران زیرسامانه و لغو سمت مدیریتی | `delegation.subsystem_managers` | Identity، Authorization (بررسی مدیر/مدیر ارشد) |
| `Sessions` | نشست به ازای کاربر/زیرسامانه، انقضا و بی‌فعالیتی، Heartbeat/Activity، SignalR revocation، Janitor | `sessions.sessions` | Identity، Applications، Audit، Integration (Outbox)، Configuration |
| `Security` | CAPTCHA تصویری پنج‌حرفی یک‌بارمصرف، OTP پیامکی، شمارنده قفل کاربر/مبدأ، بازه‌های IP | `security.login_failures`, `origin_failures`, `captcha_challenges`, `otp_challenges`, `allowed_ip_ranges` | Applications، Integration (صف SMS) |
| `Audit` | سه دفتر append-only با زنجیره هش و checkpoint بیرونی؛ گزارش‌ها؛ خطاهای سامانه؛ هشدار فعالیت | `audit.login_log`, `activity_log`, `change_log`, `system_errors`, `activity_alerts` | بدون وابستگی به دامنه برای append؛ خواندن با مدل‌های Identity/Sessions برای گزارش‌ها |
| `Configuration` | تنظیمات سازمانی تک‌ردیفی، سیاست‌ها، پرچم‌های ویژگی، بازه‌های IP | `configuration.organization_settings`, `security.allowed_ip_ranges` | — |
| `Integration` | Outbox تراکنشی، Inbox (آینده)، صف SMS، انتشار Outbox به Webhook با امضای HMAC | `integration.outbox_events`, `outbox_sequences`, `inbox_messages`, `sms_messages` | — (فقط با payloadهای حداقلی از ماژول‌ها تغذیه می‌شود) |
| `Host` | ترکیب ماژول‌ها، DI، pipeline امنیتی، Razor Login، SignalR Hub، health/docs، static SPA | — | همه ماژول‌ها |

### قواعد وابستگی

1. `Applications` و `Configuration` و `Integration` زیرساخت دامنه‌اند و به ماژول‌های بالادستی وابسته نیستند.
2. `Authorization` تنها نقطه تصمیم مجوز است؛ هیچ endpointی مستقیماً به `user_permissions` برای تصمیم نهایی تکیه نمی‌کند.
3. `Sessions` وضعیت مرجع نشست را نگه می‌دارد؛ همه مسیرها (کوکی، Bearer، SignalR، OIDC refresh) اعتبار نشست را آنلاین از همین ماژول می‌پرسند.
4. ارسال هر رویداد بیرونی فقط از `Integration.OutboxService` داخل همان تراکنش فرمان محلی انجام می‌شود؛ هیچ تراکنش توزیع‌شده‌ای وجود ندارد.
5. ماژول‌ها جدول ماژول دیگر را تغییر نمی‌دهند؛ خواندن برای گزارش/ترکیب read-model مجاز است و در آینده با view/قرارداد داخلی تثبیت می‌شود.
6. WebGIS فقط مجاز است OIDC/API عمومی UAMS و SDK را مصرف کند؛ ارجاع مستقیم به DbContext/جدول‌های UAMS ممنوع است.

## ۳. جریان درخواست و امنیت

```text
ForwardedHeaders(trusted proxies) → Serilog → StaticFiles → Routing/CORS → Authentication(cookie)
 → PortalSubsystem guard → CSRF double-submit → SessionActivity touch → ActivityAudit
 → ApiException(ProblemDetails) → Authorization → Endpoint → DB transaction
```

- **کوکی نشست:** `uams.auth` با `HttpOnly`, `SameSite=Lax`, در Production فقط `Secure`؛ عمر ثابت حداکثر ۲۴ ساعت، بدون تمدید sliding. در `OnValidatePrincipal` نشست در DB آنلاین بررسی می‌شود؛ انقضا/بی‌فعالیتی/ابطال، principal را رد و کوکی را پاک می‌کند. APIها به‌جای redirect، `401 application/problem+json` می‌گیرند.
- **CSRF:** برای همه فراخوانی‌های تغییردهنده `/api/v1` یک هدر `X-CSRF-Token` باید با کوکی `uams_csrf` برابر باشد؛ SPA هدر را از کوکی می‌خواند. OIDC endpoints و WebHookها از این قاعده مستثنا هستند چون مبتنی بر توکن/امضای جدا هستند.
- **OIDC/OAuth:** OpenIddict با Authorization Code + PKCE (الزام PKCE برای کلاینت seedشده)، Refresh، Client Credentials، کشف discovery، userinfo و end-session. توکن دسترسی ۱۰ دقیقه‌ای، refresh ۱۲ ساعته. رکوردهای استاندارد OpenIddict در schema `oauth` هستند و جدول موازی ساخته نشده است.
- **ابطال:** خروج، انقضای بی‌فعالیتی، جایگزینی نشست، تغییر مشخصات/رمز/حذف حساب و خاتمه مدیریتی: `sessions.sessions` مرجع را به‌روز می‌کند، `SessionRevoked` را در Outbox ثبت و برای گروه SignalR همان `sid` می‌فرستد و `Logout` را در دفتر ورود ثبت می‌کند. UI پیام «پایان نشست کاربری» را نشان می‌دهد و خارج می‌شود. BFF/Resource Serverها باید `/api/v1/sessions/validate` را آنلاین صدا بزنند؛ کلاینت‌های توکن Bearer نیز در `/access/check-batch` نشست را آنلاین بررسی می‌کنند. refresh پس از ابطال `invalid_grant` می‌گیرد.
- **عدم دسترسی مستقیم:** مرورگر فقط به Host و `/hubs/sessions` دسترسی دارد؛ به PostgreSQL/سرویس‌های داخلی دسترسی ندارد. `Server` header خاموش است، Hostهای مجاز و CORS از پیکربندی می‌آیند، ForwardedHeaders فقط از پروکسی‌های اعتمادشده پذیرفته می‌شود.
- **خطاها:** همه خطاهای API با `ProblemDetails` شامل `code`, `title/detail فارسی`, `traceId`, `status` و در خطای اعتبارسنجی `errors` برمی‌گردند. خطاهای پیش‌بینی‌نشده در Production جزئیات داخلی را افشا نمی‌کنند و در صورت فعال بودن گزارش خطا در `audit.system_errors` ثبت می‌شوند.

## ۴. مدل مجوز — Hybrid Metadata-Driven، بدون EAV

- فعالیت‌ها درخت رابطه‌ای با `parent_id` و مسیر `ltree` از شناسه پایدار UUID هستند؛ GiST روی مسیر و trigger پایگاه داده از تغییر والد/چرخه و مسیر نامعتبر جلوگیری می‌کند.
- مالکیت: `applications.subsystems` / `activities`؛ هویت: `identity.users`؛ روابط: جدول‌های صریح `authorization.*`.
- چهار مسیر اعطا: مستقیم کاربر، گروه، نقش مستقیم، نقش از طریق گروه. نقش همیشه شامل همه زیرمجموعه‌هاست. منع فقط از کاربر/گروه معنا دارد، همیشه شامل زیرمجموعه‌هاست و بر هر چهار مسیر و شاخه‌های بالاتر مقدم است. اعطای مجدد در همان فعالیت، منع همان تخصیص را برمی‌دارد؛ منع مستقل دیگران/شاخه بالاتر باقی می‌ماند.
- `effective_access` + `effective_permissions` یک read model نسخه‌دار به ازای کاربر/زیرسامانه است. `accessVersion` با هر بازمحاسبه افزایش می‌یابد. تغییرات با `access_dirty` علامت می‌خورند. در حالت خودکار، خواندن/بررسی، dirty را بازمحاسبه می‌کند؛ در حالت دستی، اعطاها تا دکمه «به‌روزرسانی دسترسی کاربران»/اجرای روزانه معوق‌اند، ولی منع/لغو/حذف/غیرفعال‌سازی امنیتی فوراً rebuild می‌شوند (سیاست پیشنهادی فصل ۳، در انتظار تأیید مالک).
- `IsActivityEnabled` زنجیره فعال بودن خود و اجداد را جدا نگه می‌دارد؛ `IsMenuVisible` و `CanExecute` فیلدهای مستقل‌اند. UI فقط مصرف‌کننده تصمیم سرور است.

## ۵. ذخیره‌سازی، زمان و داده

- PostgreSQL 18 + PostGIS (افزونه در migration فعال می‌شود) + `ltree`. جزئیات جدول‌ها و ایندکس‌ها در [data-model.md](data-model.md).
- همه زمان‌ها UTC (`timestamptz`) ذخیره می‌شوند؛ مرز روز گزارش‌ها و نمایش شمسی بر اساس منطقه زمانی سازمان (`Organization:TimeZone`, پیش‌فرض `Asia/Tehran`) محاسبه می‌شود.
- سه دفتر ممیزی `login_log`, `activity_log`, `change_log` زنجیره هش SHA-256 با `prev_hash` دارند، در پایگاه داده با trigger فقط append مجاز است و پس از commit، checkpoint امضاشده HMAC در فایل‌سیستم بیرون DB نوشته می‌شود. هش‌ها روی زمان UTC با دقت میکروثانیه (قابل ذخیره در PostgreSQL) محاسبه می‌شوند.
- Outbox با قفل advisory تراکنشی و شمارنده `(type)` ترتیب رویداد را حفظ می‌کند. Worker با backoff نمایی حداکثر ۸ تلاش، سپس dead-letter و امکان بازپخش مدیریتی (قرارداد) تلاش می‌کند؛ اگر مقصد پیکربندی نشده باشد رویدادها در صف می‌مانند و حذف نمی‌شوند.
- صف SMS پایدار است؛ آداپتور واقعی سرویس‌دهنده پیامک باید توسط سازمان تأمین شود.

## ۶. استقرار

- محلی: `docker compose -f infrastructure/docker/docker-compose.yml up --build` شامل PostgreSQL/PostGIS 18 و UAMS روی `http://localhost:5080`. داده‌ها در volume‌های جدا برای DB، checkpoint، کلید و Data Protection نگهداری می‌شوند.
- Production: TLS در Nginx داخلی، `ASPNETCORE_ENVIRONMENT=Production`، رمز/کلیدها و connection string از secret store سازمان، گواهی‌های امضا/رمزنگاری OIDC به‌صورت PFX، کلید پایدار HMAC برای Outbox، مسیر WORM/مستقل برای checkpoint، migration کنترل‌شده پیش از ترافیک، پشتیبان WAL/PITR و آزمون بازیابی (M6).
- هیچ وابستگی زمان اجرا به CDN/اینترنت عمومی وجود ندارد؛ فونت Vazirmatn و همه دارایی‌های UI بومی ساخته می‌شوند.

## ۷. ADRها

- [ADR-0001](adr/0001-modular-monolith-boundaries.md): مرز محصول، Modular Monolith و پایگاه داده واحد با schemaهای ماژولی.
- [ADR-0002](adr/0002-authorization-and-versioned-access.md): مدل مجوز رابطه‌ای، منع مقدم، read model نسخه‌دار و سیاست حالت دستی.
- [ADR-0003](adr/0003-session-and-oidc.md): نشست مرجع در DB، کوکی/Bearer، SignalR و ابطال آنلاین.
- [ADR-0004](adr/0004-audit-outbox-and-checkpoints.md): دفترهای append-only، زنجیره هش، checkpoint بیرونی و Outbox.
