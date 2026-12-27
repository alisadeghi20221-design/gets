# قرارداد رویدادهای یکپارچه‌سازی UAMS

- پوشش: `envelope.schema.json` (نسخه ۱). فیلدهای پوشش: `eventId, type, schemaVersion, occurredAtUtc, correlationId, aggregateId, sequence, payload`.
- `SessionRevoked` و `WorkspaceRequested` در این نسخه واقعاً در `integration.outbox_events` تولید می‌شوند. `WorkspaceProvisioned` قرارداد مصرف‌کننده آینده WebGIS است و در UAMS پیاده‌سازی نشده است.
- تحویل: ابتدا در همان تراکنش فرمان محلی Outbox نوشته می‌شود؛ Worker با هویت سرویس (در استقرار دارای Webhook) به مقصد HTTPS احرازشده می‌فرستد. هدر اختیاری `X-Uams-Signature` = HMAC-SHA256 بدنه روی راز `Integration:OutboxHmacSecret`. بازتلاش با فاصله افزایشی (تقریباً ۱۰s، ۲۰s، … تا سقف ۱ ساعت) و حداکثر ۸ تلاش؛ سپس dead-letter. اگر مقصد پیکربندی نشده باشد رویدادها در صف می‌مانند و حذف نمی‌شوند.
- مصرف‌کننده باید `eventId` را در Inbox یکتا ذخیره کند و پردازش را idempotent انجام دهد. تحویل «حداقل یک‌بار» است.
- ابطال نشست هرگز منتظر تحویل رویداد نمی‌ماند؛ اعتبارسنجی آنلاین `/api/v1/sessions/validate` مرجع است.
- Outbox فعلی: `integration.outbox_events` با `payload_json` (jsonb)، `attempts`, `next_attempt_at_utc`, `processed_at_utc`, `dead_lettered_at_utc`. `OutboxSequence` شماره ترتیب را به ازای هر `type` می‌دهد. Inbox پایه `integration.inbox_messages` با `event_id` یکتا آماده است.
- بازپخش مدیریتی همان `eventId`: قرارداد مدیریتی آینده؛ در این برش endpoint بازپخش افزوده نشده است و نیازمند تصمیم/تکمیل عملیاتی است. (وضعیت در `docs/STATUS.md` ثبت شده است.)
