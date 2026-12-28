# طرح پیاده‌سازی ماژول Basemap (M2)

مرجع: `BASEMAP.md` نسخه ۱٫۰؛ مرجع تکمیلی: `UAMS-WebGIS.md` (G02، G03، W§۵، ۶، ۷، ۱۳ تا ۱۷، T08). این سند پیش از تغییر کد تنظیم شده و نقشه مسیر تحویل است.

## ۱. یافته‌های بررسی مخزن و نقاط یکپارچه

- محصول مستقل WebGIS در `products/webgis` قرار دارد: ASP.NET Core 10 Minimal API + EF Core/PostgreSQL/PostGIS (`WebGisDbContext`)، React/TypeScript/Ant Design/OpenLayers/Zustand/TanStack Query و migration مستقل.
- احراز هویت و نشست از OIDC/UAMS می‌آید: کوکی `webgis.auth`، `BffTokenStore`، `TokenRefreshMiddleware`، `WebGisAuthz` (پرسش آنلاین `check-batch` برای هر عملیات)، `SessionRevocationRegistry` و SignalR. هیچ سیستم احراز هویت یا اتصال مستقیم به DB هویت ساخته نمی‌شود.
- مجوزهای موجود مرتبط: `WebGIS.Map.View` (مشاهده نقشه)، `WebGIS.Map.Profiles` (پروفایل)، `WebGIS.Map.Print` (چاپ)، `WebGIS.Administration.Layers` (مدیریت کاتالوگ و نقشه پایه)، `WebGIS.Administration.SystemProfile` (تغییر پروفایل سیستم).
- کاتالوگ موجود `/api/v1/catalog` و جدول قدیمی `catalog.basemaps` تنها URL خارجی را به کلاینت می‌دادند؛ این با BM-01/BM-04 ناسازگار است. جدول قدیمی برای سازگاری/rollback حفظ می‌شود، ولی ماژول جدید از `basemap_source/revision/draft` استفاده می‌کند و پاسخ‌های قدیمی را با کاتالوگ امن جدید سازگار می‌کند.
- پروفایل موجود `operations.profiles` با `content` از نوع JSONB و مجوزهای مالکیت/سیستم پیاده شده است؛ توسعه آن با `basemapId` انجام می‌شود و مدل موازی ساخته نمی‌شود.
- نقشه فعلی در `MapPage.tsx` برای هر پس‌زمینه یک `TileLayer` سطح Map را حذف/اضافه می‌کند و URL خارجی را مستقیم در `XYZ` می‌گذارد. این باید به یک `LayerGroup` ثابت زیر لایه‌های عملیاتی با `TileImage`/`XYZ` سفارشی و URL نسبی درگاه تغییر کند.
- `ApiExceptionMiddleware` قالب Problem Details با `code`/`traceId` دارد؛ `correlationId` نیز افزوده می‌شود. cache/auth/audit/metrics در ماژول جدید پیاده می‌شوند.
- تست‌های یکپارچه موجود xUnit + Testcontainers PostgreSQL/PostGIS هستند و به fixture محلی نیاز دارند. fixture مصنوعی HTTP برای XYZ/WMTS/توکن عملیاتی در تست‌ها و fixture کاشی توسعه‌ای در Host (فقط Development) اضافه می‌شود.

## ۲. معماری هدف

```text
React/OpenLayers (same-origin relative URLs)
  -> Gateway: cookie/session -> CSRF برای تغییرات -> WebGisAuthz آنلاین UAMS
  -> BasemapCatalog / AuthorizedTileReader / PrintPlan
  -> TileCache (فقط پس از auth+policy+revision)
  -> single-flight -> upstream concurrency/queue gate
  -> provider adapter (XYZ | WMTS KVP/REST) -> registry destination -> approved internal service
```

### لایه داده (schema جدید `basemap`)

- `basemap_source`: وضعیت `draft|active|disabled|archived`، `published_revision`، `row_version` (Optimistic concurrency + If-Match/412)، ایجاد/تغییر و FK مرکب به revision منتشرشده؛ قید `active => published_revision IS NOT NULL`.
- `basemap_revision`: PK مرکب `(source_id, revision)`، snapshot تغییرناپذیر شامل title/sort/protocol/connection/serviceKind/crs/extent/grid_json/options_json/attribution/policy/allowCache/allowPrint/fingerprint/createdBy/createdAt. JSONB با schema نسخه‌دار و whitelist در سرور.
- `basemap_draft`: یک رکورد به ازای هر منبع، `proposed_revision`، شواهد آخرین آزمون و پیش‌نمایش همراه fingerprint/زمان/عامل/نتیجه.
- `basemap_audit`: ممیزی مشترک ماژول (عامل، زمان UTC، منبع، revision، عملیات، نتیجه، correlationId، جزئیات امن بدون secret).
- migration با EF Core؛ rollback فقط جداول/schema جدید این ماژول را برمی‌دارد و به `catalog.basemaps` یا داده محصول دست نمی‌زند. داده‌های legacy حفظ می‌شوند.

### دامنه، registry و آداپتور

- `BasemapConnectionRegistry` فقط از پیکربندی سمت سرور (`Basemap:Connections`) خوانده می‌شود: alias، label، protocol (xyz/wmts)، serviceKind (organization/operational)، baseUrl، مسیرها/الگوهای نام‌گذاری‌شده، grid/preset، policyهای مجاز، auth سمت سرور. هیچ URL/secret از فرم مدیریت پذیرفته یا در DB ذخیره نمی‌شود.
- `BasemapPolicyRegistry` از `Basemap:Policies`: هر policy مجموعه activity codeهای موجود UAMS را تعیین می‌کند؛ پیش‌فرض `standard = WebGIS.Map.View`. policy گمشده/ناشناخته = عدم تحویل (fail-closed).
- `BasemapSettingsBuilder` ورودی مدیریت را strict اعتبارسنجی می‌کند: عنوان فارسی، ترتیب، extent چهار عدد متناهی مرتب، protocol/connection سازگار، policy موجود، WMTS فقط انتخاب‌های کشف‌شده، XYZ فقط pattern/grid/zoom/tileSize مجاز. grid برای WMTS از capabilities و برای XYZ از preset سرور ساخته می‌شود؛ کلاینت grid یا URL ارسال نمی‌کند. CRS نسخه اول فقط CRS نمای مصوب (`EPSG:3857`) است؛ ناسازگاری CRS مانع انتشار است.
- `fingerprint` = SHA-256 canonical JSON همه تنظیمات مؤثر + fingerprint اتصال (شامل نسخه/آدرس/الگو/مسیرها، بدون مقادیر secret). هر تغییر تنظیمات/اتصال/test evidence را باطل می‌کند.
- `SecureUpstreamClient`: `SocketsHttpHandler` با `AllowAutoRedirect=false`، DNS resolve + validate در ConnectCallback، اتصال فقط به IP مجاز، TLS معتبر (بدون bypass)، عدم ارسال cookie/auth مرورگر، timeout بودجه‌ای، یک retry تصادفی فقط برای خطای گذرای GET، سقف ۵ MiB تصویر و ۲ MiB XML پس از decompress، MIME/magic/decode با SkiaSharp و ابعاد واقعی برابر grid.
- `WmtsCapabilitiesParser`: XmlReader با DTD ممنوع/XmlResolver null/سقف اندازه؛ استخراج Layer/Style/Format/TileMatrixSetLink/Limits/TileMatrix؛ حفظ شناسه رشته‌ای matrix؛ TopLeftCorner با ترتیب محور CRS؛ resolution = ScaleDenominator×0.00028/metersPerUnit؛ فیلتر matrix setهای سازگار با CRS نمای مصوب. URLهای XML هرگز مورد اعتماد نیستند؛ KVP یا REST فقط با الگوی ثبت‌شده سرور ساخته می‌شود.
- XYZ adapter: `nativeZoom` از grid preset، مبدأ بالا چپ، TMS فقط با preset تأییدشده `tms=true` => `row = matrixHeight - 1 - y`. الگوی نام‌گذاری‌شده سرور.
- `OperationalCredentialProvider`: فقط برای serviceKind=operational و OAuth2 client credentials سمت سرور؛ single-flight، عمر مؤثر `min(expires_in, سقف یک روز)`، تمدید مستقل از نشست کاربر. خطای 401/403 بالادست هرگز 401 کاربر نمی‌شود.

### درگاه کاشی، کش و پایش

- `/api/webgis/v1/basemaps`: فقط active و مجاز بر اساس policy، مرتب sortOrder سپس id؛ بدون URL/connectionKey/secret.
- `/api/webgis/v1/basemaps/{id}/r/{revision}/tiles/{level}/{x}/{y}`: هر بار نشست + `WebGIS.Map.View` + activityهای policy به‌صورت آنلاین (حتی cache hit)؛ source باید active و revision برابر published باشد (rev قدیمی 409)؛ اعتبارسنجی سخت‌گیرانه اعداد/محدوده/matrixSize/limits/تقاطع extent پیش از upstream؛ خروجی فقط image/png یا image/jpeg یا 204 قراردادی؛ `Cache-Control: private, no-store`.
- `BasemapTileCache`: LRU با TTL/سقف بایت قابل تنظیم؛ فقط داده مشترک مجاز (allowCache && policy.AllowSharedCache)؛ کلید شامل id/revision/fingerprint/level/x/y؛ خطا/غیرمجاز کش نمی‌شود؛ cache hit پس از auth/policy/revision؛ خرابی cache باعث عبور بدون مجوز نمی‌شود. single-flight کلیددار با scope مجوز؛ صف/هم‌زمانی upstream با سقف و 429.
- `BasemapMetrics`: تعداد، p95 سرد/گرم، hit ratio، timeout، خطای منبع، صف؛ endpoint مدیریتی امن. audit برای همه عملیات مدیریت.
- چرخه انتشار: ایجاد=Draft rev1؛ ویرایش active=Draft جدید و live دست‌نخورده؛ test نمونه واقعی داخل extent + بازبینی capabilities/grid + MIME/ابعاد؛ preview بدون cache با receipt HMAC مقید به admin/source/revision/fingerprint/expiry در هدر؛ confirm-preview؛ publish تراکنشی با ETag/If-Match، audit، outbox/اعلان SignalR؛ disable فوری (حتی cache)؛ archive منطقی؛ بازگشت از طریق Draft جدید. ETag روی row_version و 412 در تعارض.

### React/OpenLayers

- صفحه مدیریت فارسی RTL `BasemapAdminPage` در `/app/basemaps` (مجوز `WebGIS.Administration.Layers`): جدول، ایجاد/ویرایش Draft، کشف WMTS، آزمون، پیش‌نمایش در نقشه مجزا و دریافت receipt، تأیید، انتشار، غیرفعال‌سازی، بایگانی؛ فقط aliasها و گزینه‌های مجاز؛ بدون ورودی URL/رمز/هدر.
- `MapPage`: گروه ثابت `LayerGroup` زیر لایه‌های عملیاتی؛ فقط لایه/منبع داخل گروه عوض می‌شود. `TileImage`/`XYZ` سفارشی با TileGrid از origins/resolutions/tileSizes/sizes/extent و URL نسبی؛ loader با fetch/AbortController/ObjectURL و کنترل 200/204/401/403/409/خطا؛ محدودیت limits/extent/level در tileUrlFunction و minZoom/maxZoom لایه؛ نسل درخواست و لغو پاسخ دیررس؛ پنل انتخاب با «بدون پس‌زمینه»، کارت‌ها، Radio تک‌انتخابی، کیبورد/Esc، هشدار تجمیعی و «تلاش دوباره»؛ attribution متنی امن؛ عدم تغییر View/تعامل‌ها/ویرایش/انتخاب.
- پروفایل: `basemapId` در همان content؛ شروع با پیش‌فرض شخصی/سیستم؛ تفکیک کلید غایب از null؛ fallback فقط شناسه مجاز سیستم برای کلید غایب؛ شناسه غیرمجاز/غیرفعال => بدون پس‌زمینه و پیام عمومی؛ حفظ سایر کلیدها در ذخیره و کپی.
- چاپ: endpoint قرارداد `POST /api/webgis/v1/print/plan` با `basemapId/revision/extent/crs/confirmWithoutBasemap`؛ بررسی مجدد نشست/دسترسی/revision/allowPrint و استخراج attribution معتبر؛ هشدار و تأیید صریح برای بدون پس‌زمینه/غیرقابل چاپ/تغییرکرده؛ UI تأیید و نمایش خلاصه چاپ.

## ۳. ترتیب اجرا

1. مدل داده/EF config + migration (پس از اتمام کد دامنه برای تولید snapshot).
2. registry/options/fingerprint/grid/validation و آداپتورها/parser/upstream client/credential provider.
3. سرویس‌های دامنه: کاتالوگ مجاز، tile gateway/cache/metrics، چرخه انتشار/audit/receipt، print plan.
4. endpoints + fixture محلی Development + seed.
5. تغییرات Map/Profile/Print در React + صفحه مدیریت + پنل/پیش‌نمایش/OpenLayers.
6. تست‌های xUnit (BM-T01 تا BM-T14 تا حدی که سرویس‌های بیرونی لازم نیستند) + تست منطق frontend + build/test.
7. مستندات OpenAPI/استقرار/راهنمای افزودن منبع و گزارش واقعی نتایج.
