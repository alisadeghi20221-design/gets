# ADR 0005 — محصول مستقل WebGIS و یکپارچگی آن با UAMS

- وضعیت: پذیرفته‌شده (تحویل مرحله‌ای)
- تاریخ: 2026-12-28

## زمینه

UAMS صاحب هویت، نشست، درخت فعالیت، نقش/گروه و مدل اعطا/منع است. WebGIS باید محصولی مستقل با پایگاه داده خودش باشد، اما ورود و مجوزهایش از UAMS بیاید و ابطال نشست به‌صورت زنده به آن برسد. موتور GIS/سرویس نقشه/سامانه دارایی/BI سازمانی در این استقرار موجود نیستند.

## تصمیم

1. **مرز محصول:** WebGIS در `products/webgis` با Host،_frontend_، DbContext و migration مستقل ساخته می‌شود. `webgis-postgres` با کاربر/DB/volume جدا در Compose اجرا می‌شود. هیچ جدول یا connection string مشترک وجود ندارد.
2. **احراز هویت:** WebGIS به‌عنوان کلاینت محرمانه OAuth2/OIDC (`webgis-bff`) با Authorization Code + PKCE، Refresh Token و scopeهای `openid profile email offline_access uams.api` عمل می‌کند. توکن‌ها سمت سرور در `BffTokenStore` و ticket مرورگر در `ITicketStore` حافظه‌ای نگه داشته می‌شوند؛ مرورگر فقط کوکی HttpOnly `webgis.auth` دارد. `Oidc:Issuer` UAMS ثابت است تا issuer توکن برای فراخوانی داخلی Docker (`uams:8080`) و مرورگر (`localhost:5080`) یکسان بماند.
3. **زیرسامانه مقصد:** در `/connect/authorize`، کلاینت به کد زیرسامانه مقصد (از `Oidc:ClientSubsystems`) نگاشت می‌شود و ورود به صفحه UAMS با پارامتر `subsystem` هدایت می‌شود. بنابراین کاربری که فقط مجوز ورود WebGIS دارد در صفحه ورود UAMS پذیرفته می‌شود.
4. **مجوزدهی:** WebGIS هیچ تصمیم دسترسی محلی/کش‌شده‌ای ندارد؛ هر عملیات با Bearer access token همان نشست، UAMS را روی `/api/v1/access/check-batch` سؤال می‌کند و `canExecute` را مبنا می‌گیرد. نبود/خطای UAMS => 503 fail-closed؛ توکن مرده => 401. کدهای `WebGIS.*` و نقش/گروه‌های متناظر در UAMS seed می‌شوند و مالکیت دسترسی‌ها در همان محصول می‌ماند.
5. **ابطال زنده:** WebGIS عمداً سیاست یک‌نشست‌به‌ازای‌کاربر را تعیین نمی‌کند. UAMS رویداد `SessionRevoked` را در Outbox اتمیک ثبت و با HMAC-SHA256 به endpoint داخلی WebGIS تحویل می‌دهد. WebGIS پس از اعتبارسنجی امضا، `sid` را در `SessionRevocationRegistry` باطل و از SignalR (گروه `session:{sid}`) به کلاینت اعلام می‌کند. Authorization middleware و hub نیز نشست را آنلاین نزد UAMS دوباره بررسی می‌کنند.
6. **مدل داده مکانی:** نوع موجودیت/طرح‌واره/فیلد/مقادیر دامنه/لایه در schema `catalog`؛ هندسه در `asset.feature_head` با PostGIS و SRID 4326، ویژگی‌ها در `attrs jsonb` با اعتبارسنجی نوع/بازه/دامنه در سرور؛ تاریخچه در `asset.feature_history`؛ نسخه‌ها در `versions.branch/delta/change_set`؛ عملیات در `operations`؛ شبکه در `network`؛ Outbox محلی در `integration`.
7. **نسخه‌بندی:** ویرایش فقط در branch خصوصی مالک انجام می‌شود. Reconcile سه‌طرفه بین base revision، local delta و remote head انجام و تعارض‌ها به انتخاب local/remote حل می‌شوند. Post با advisory lock، بررسی plan/target/یکتایی کد کسب‌وکار و به‌روزرسانی اتمیک feature_head/history/reference_revision انجام می‌شود.

## پیامدها

- UAMS و WebGIS می‌توانند جداگانه deploy/scale/backup شوند؛ از دست رفتن UAMS باعث توقف دسترسی WebGIS می‌شود (fail-closed).
- `BffTokenStore`/TicketStore فعلی در حافظه است؛ restart WebGIS کاربران را ناچار به ورود مجدد می‌کند و مقیاس افقی نیازمند store پایدار (DB/Redis) است.
- `Oidc:Issuer` باید در Production URL عمومی پایدار باشد و گواهی‌های UAMS پایدار (PFX) تنظیم شوند؛ گواهی‌های توسعه با restart عوض می‌شوند و ممکن است تا refresh/JWKS اولین ورود رد شود.
- WebGIS فعلی هسته عملیاتی است، نه پوشش کامل W؛ صف بسته میدان، هم‌پوشانی فایل مکانی، پنج گزارش رسمی، سرویس‌های بیرونی و حالت سخت‌گیری پیاده نشده‌اند و در [webgis-w.md](../traceability/webgis-w.md) و [STATUS.md](../STATUS.md) صریحاً ثبت شده‌اند.
