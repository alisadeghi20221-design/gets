# ADR-0003: نشست مرجع، OIDC و ابطال آنلاین

- وضعیت: پذیرفته‌شده برای M0/M1
- تاریخ: 2026-12-27

## تصمیم

1. جدول `sessions.sessions` مرجع قطعی نشست است؛ برای هر `(user_id, subsystem_id)` حداکثر یک نشست فعال با partial unique index. ورود دوباره فقط نشست همان زیرسامانه را خاتمه می‌دهد.
2. پنل UAMS از کوکی HttpOnly/SameSite=Lax با اعتبارسنجی آنلاین DB استفاده می‌کند؛ OIDC برای محصولات مستقل با Authorization Code + PKCE، Refresh token و Client Credentials ارائه می‌شود.
3. توکن‌ها stateless نیستند از نظر تصمیم دسترسی: `/api/v1/sessions/validate` و `/api/v1/access/check-batch` توکن Bearer را می‌پذیرند، نشست را آنلاین بررسی می‌کنند و توکن client-credentials بدون نشست کاربری پاسخ دسترسی کاربر نمی‌دهد. عمر access token کوتاه (۱۰ دقیقه) است.
4. `SessionRevoked` در Outbox ثبت و برای گروه SignalR همان `sid` منتشر می‌شود؛ payload گروه SignalR نام کاربری ندارد. SignalR در reconnect و درخواست بعدی دوباره نشست را بررسی می‌کند.
5. کلیدهای Data Protection در فایل‌سیستم پایدار (خارج مخزن) نگهداری می‌شوند. در Production گواهی‌های OIDC از پیکربندی بارگذاری می‌شوند و نبود آن‌ها مانع شروع است.

## پیامدها

- Resource Serverها موظف‌اند برای ابطال آنی، validate آنلاین را صدا بزنند؛ اتکای صرف به امضای JWT تا ۱۰ دقیقه ممکن است ابطال را به تعویق بیندازد.
- gRPC/Redis لازم نیست؛ SignalR و PostgreSQL کافی‌اند.
