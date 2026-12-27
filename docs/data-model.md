# مدل پایگاه داده UAMS (PostgreSQL 18 + PostGIS + ltree)

پایگاه داده واحد محصول `uams_db` با schemaهای مالکیتی جدا. migration اولیه در `products/uams/backend/src/Host/Data/Migrations/20261227151323_InitialCreate.cs` است؛ نام واقعی جدول‌ها/ستون‌ها snake_case و مطابق این سند است. افزونه‌های `postgis` و `ltree` در migration ایجاد می‌شوند.

## ۱. نمای کلی رابطه‌ها

```text
applications.subsystems 1──* applications.activities (parent_id خودارجاع؛ مسیر ltree)
identity.users *──1 applications.subsystems (زیرسامانه خانه کاربر)
authorization.groups *──1 applications.subsystems
authorization.roles    *──1 applications.subsystems
identity.users *──* authorization.groups   (user_groups)
identity.users *──* authorization.roles    (user_roles)
authorization.groups *──* authorization.roles (group_roles)
identity.users 1──* user_permissions / group_permissions / role_permissions
authorization.effective_access 1──* effective_permissions (به ازای هر فعالیت)
sessions.sessions *──1 identity.users, applications.subsystems
delegation.subsystem_managers (subsystem_id, user_id) PK
audit.* و integration.* مستقل/append-only یا صف
oauth.* جدول‌های استاندارد OpenIddict
```

## ۲. schema `identity`

### `identity.users`
مبتنی بر `IdentityUser<Guid>`؛ ستون‌های استاندارد Identity (نام‌های snake_case) به‌علاوه:

| ستون | نوع | قید/معنی |
|---|---|---|
| `id` | uuid PK | شناسه پایدار کاربر (کلید قراردادی UAMS) |
| `user_name`, `normalized_user_name` | varchar(100) | نام کاربری؛ ایندکس یکتای `ux_users_normalized_username` |
| `display_name` | varchar(200) | نام نمایشی |
| `account_type` | varchar(24) | `Internal` یا `Organizational` (رشته؛ تغییرناپذیر پس از ایجاد) |
| `subsystem_id` | uuid FK → applications.subsystems | زیرسامانه خانه؛ `ON DELETE RESTRICT` |
| `is_editor` | boolean | فقط برای زیرسامانه‌های نیازمند ویرایشگر true می‌شود |
| `is_active` | boolean | فعال بودن حساب |
| `expires_at_utc` | timestamptz NULL | انقضای اختیاری |
| `is_super_admin` | boolean | مدیر ارشد (seed) |
| `is_system_account` | boolean | حساب ویژه؛ از فهرست‌های عادی کنار گذاشته می‌شود |
| `created_at_utc`, `updated_at_utc` | timestamptz | زمان UTC |
| `created_by_user_id`, `updated_by_user_id` | uuid NULL | انجام‌دهنده |
| ستون‌های Identity | — | `password_hash`, `security_stamp`, `phone_number`, `phone_number_confirmed`, `lockout_enabled`, ... |

### سایر جدول‌ها

- `identity.external_identities` (`login_provider`, `provider_key`, `user_id`, `provider_display_name`) — نگاشت استاندارد Identity برای هویت خارجی؛ PK مرکب `(login_provider, provider_key)`.
- `identity.user_claims`, `identity.user_tokens` — جدول‌های استاندارد Identity؛ tokens با PK `(user_id, login_provider, name)`.
- جدول‌های Identity roles استفاده نشده‌اند؛ نقش‌های سازمانی در `authorization.roles` هستند تا دوگانگی ایجاد نشود.

## ۳. schema `applications`

### `applications.subsystems`
`id uuid PK`, `code varchar(100)`, `normalized_code varchar(100) UNIQUE ux_subsystems_normalized_code`, `title varchar(250)`, `requires_editor boolean`, `root_activity_id uuid NULL`, `created_at_utc`, `updated_at_utc`.

### `applications.activities`
| ستون | نوع | توضیح |
|---|---|---|
| `id` | uuid PK | |
| `subsystem_id` | uuid FK RESTRICT | |
| `parent_id` | uuid NULL FK RESTRICT (خودارجاع) | NULL = شاخه سطح اول/ریشه |
| `code`, `normalized_code` | varchar(100) | نام انگلیسی تغییرناپذیر؛ یکتایی در هر والد با دو ایندکس فیلترشده: `ux_activities_child_code (parent_id, normalized_code) WHERE parent_id IS NOT NULL` و `ux_activities_root_code (subsystem_id, normalized_code) WHERE parent_id IS NULL` |
| `title` | varchar(250) | عنوان فارسی |
| `category` | varchar(150) NULL | دسته اختیاری (فعلاً متن آزاد) |
| `is_enabled` | boolean | وضعیت خود فعالیت |
| `is_login_activity` | boolean | فعالیت ویژه ورود به زیرسامانه (در هر زیرسامانه یکی) |
| `sort_order` | integer | ترتیب نمایش/انتقال |
| `path` | `ltree` | مسیر از برچسب‌های `n<uuid-N>`؛ GiST: `ix_activities_path_gist` |
| `is_regional`, `metadata_json` | boolean, jsonb NULL | فراداده منطقه‌ای برای انتقال؛ مدل کامل مناطق باز است |
| `created_at_utc`, `updated_at_utc` | timestamptz | |

قید `ck_activities_not_self_parent`. Trigger `trg_activities_tree` در insert مسیر را از شناسه/والد می‌سازد و هر تغییر `id`/`subsystem_id`/`parent_id` را رد می‌کند (جلوگیری از چرخه و جابه‌جایی خارج از قرارداد). حذف فعالیت ریشه فقط وقتی مجاز است که فرزند غیرورودی نداشته باشد و زیرسامانه داده وابسته نداشته باشد؛ فعالیت ورود قابل حذف نیست.

## ۴. schema `authorization`

| جدول | کلید/ستون‌های مهم | قیدها |
|---|---|---|
| `groups` | `id uuid PK`, `subsystem_id FK RESTRICT`, `name_fa varchar(50)`, `name_en varchar(50)`, `normalized_name_fa`, `normalized_name_en`, `created_at_utc`, `updated_at_utc` | `ux_groups_name_fa`, `ux_groups_name_en` یکتا؛ حداکثر ۵۰ نویسه در برنامه نیز بررسی می‌شود |
| `roles` | مانند `groups` با نام‌های `roles` و `ux_roles_name_fa`, `ux_roles_name_en` | حذف نقش، `user_roles`/`group_roles`/`role_permissions` را CASCADE می‌کند |
| `user_groups` | `(user_id, group_id)` PK، `created_at_utc`, `created_by_user_id` | FK هر دو CASCADE (حذف کاربر/گروه عضویت را پاک می‌کند) |
| `user_roles` | `(user_id, role_id)` PK، `created_at_utc`, `created_by_user_id` | FK CASCADE |
| `group_roles` | `(group_id, role_id)` PK، `created_at_utc`, `created_by_user_id` | FK CASCADE |
| `user_permissions` | `(user_id, activity_id)` PK، `effect varchar(16)` (`Grant`/`Deny`)، `include_descendants boolean`، `updated_at_utc`, `updated_by_user_id` | تخصیص مستقیم کاربر؛ منع همیشه با زیرمجموعه‌ها ذخیره می‌شود |
| `group_permissions` | `(group_id, activity_id)` PK، `effect`, `include_descendants`, `updated_at_utc`, `updated_by_user_id` | تخصیص گروه |
| `role_permissions` | `(role_id, activity_id)` PK، `granted_at_utc`, `granted_by_user_id` | بدون effect/deny؛ همیشه شامل زیرمجموعه‌ها در محاسبه |
| `effective_access` | `(user_id, subsystem_id)` PK، `access_version bigint` (concurrency token)، `computed_at_utc`, `computed_mode` | read model نسخه‌دار؛ FK کاربر CASCADE |
| `effective_permissions` | `(user_id, subsystem_id, activity_id)` PK، `version bigint`، `has_permission`, `is_activity_enabled`, `is_menu_visible`, `can_execute`, `is_denied` | FK به `effective_access` CASCADE |
| `access_dirty` | `(user_id, subsystem_id)` PK، `marked_at_utc`, `reason`, `security_critical` | علامت نیاز به بازمحاسبه |

**قاعده تصمیم:** `hasPermission = grant && !denied`؛ `isDenied` از منع مستقیم کاربر یا هر گروه عضو پوشش‌دهنده فعالیت (خود/اجداد) می‌آید. نقش فقط grant می‌دهد و همیشه همه نوادگان را پوشش می‌دهد. `isActivityEnabled` زنجیره `is_enabled` خود و اجداد است. `isMenuVisible = hasPermission && isActivityEnabled` و `canExecute` نیز مستقل ذخیره می‌شود.

## ۵. schema `delegation`

`delegation.subsystem_managers`: `(subsystem_id, user_id)` PK، `appointed_at_utc`, `appointed_by_user_id`؛ FK کاربر CASCADE. مدیر ارشد از `identity.users.is_super_admin` می‌آید و نیازی به ردیف ندارد.

## ۶. schema `sessions`

### `sessions.sessions`
`id uuid PK`, `user_id FK CASCADE`, `subsystem_id FK RESTRICT`, `created_at_utc`, `last_activity_at_utc`, `last_heartbeat_at_utc`, `expires_at_utc`, `terminated_at_utc NULL`, `termination_reason varchar(64) NULL`, `client_ip`, `user_agent`, `computer_name`, `computer_user`, `os_type`, `os_version`, `replaced_previous boolean`.

- ایندکس یکتای جزئی `ux_sessions_one_active (user_id, subsystem_id) WHERE terminated_at_utc IS NULL`.
- ایندکس‌های `last_heartbeat_at_utc` و `terminated_at_utc`.
- `last_activity_at_utc` فقط با تعامل (کلیک/تایپ/اسکرول/لمس/درخواست API) به‌روز می‌شود؛ `last_heartbeat_at_utc` با presence هر ۶۰ ثانیه و بدون تمدید idle. آنلاین بودن در نظارت = heartbeat در سه دقیقه اخیر.

## ۷. schema `security`

- `security.login_failures`: `(user_id, subsystem_id)` PK، `failed_count`, `is_locked`, `updated_at_utc`.
- `security.origin_failures`: `origin varchar PK`، `failed_count`, `blocked_until_utc NULL`, `updated_at_utc`.
- `security.captcha_challenges`: `id uuid PK`, `subsystem_id FK CASCADE`, `code_hash` (HMAC-SHA256 با pepper)، `expires_at_utc`, `used_at_utc NULL`, `created_at_utc`; ایندکس `expires_at_utc`.
- `security.otp_challenges`: `id uuid PK`, `user_id FK CASCADE`, `subsystem_id`, `code_hash`, `expires_at_utc`, `consumed_at_utc NULL`, `invalidated_at_utc NULL`, `created_at_utc`; ایندکس `(user_id, subsystem_id)`.
- `security.allowed_ip_ranges`: `id uuid PK`, `start_ip`, `end_ip`, `created_at_utc` (اعتبارسنجی و مقایسه در برنامه).

## ۸. schema `configuration`

`configuration.organization_settings` تک‌ردیفی:
`id int PK DEFAULT 1 CHECK (id = 1)`, `organization_name`, `admin_mobile NULL`, `session_validity_hours`, `idle_timeout_minutes`, `otp_validity_minutes`, `captcha_threshold`, `lockout_threshold`, `origin_wait_minutes`, `require_complex_password`, `require_two_factor`, `manual_access_update`, `sms_sender_number`, `login_sms_template`, `alert_sms_template`, `enable_organizational_accounts`, `enable_editor_workspace`, `enable_activity_structure_transfer`, `enable_user_activity_logging`, `show_error_reports`, `use_generic_login_errors`, `enable_windows_workstation_account_option`, `version_notes`, `updated_by_user_id`, `updated_at_utc`.

## ۹. schema `audit`

| جدول | ستون‌های کلیدی |
|---|---|
| `login_log` | `id bigint identity PK`, `occurred_at_utc`, `user_id NULL`, `username`, `subsystem_id NULL`, `subsystem_title`, `session_id NULL`, `entry_type` (`Login`/`Logout`), `result` (`Success`/`Relogin`/`Failed`), `failure_reason`, `exit_type` (عادی/غیرعادی/اجباری), `exit_reason`, `computer_name`, `computer_user`, `ip_address`, `os_type`, `os_version`, `user_agent`, `prev_hash`, `hash` |
| `activity_log` | `id bigint identity PK`, `occurred_at_utc`, `user_id`, `username`, `subsystem_id`, `subsystem_title`, `action_type`, `form`, `selected_option`, `description`, `computer_name`, `computer_user`, `ip_address`, `os_type`, `os_version`, `trace_id`, `prev_hash`, `hash` |
| `change_log` | `id bigint identity PK`, `occurred_at_utc`, `change_type`, `actor_user_id`, `actor_username`, `subject_type`, `subject_id`, `subject_title`, `description`, `details_json`, `trace_id`, `prev_hash`, `hash` |
| `system_errors` | `id bigint identity PK`, `occurred_at_utc`, `trace_id`, `computer_name`, `computer_user`, `user_id`, `username`, `subsystem_id`, `subsystem_title`, `section`, `error_description` |
| `activity_alerts` | `threshold_count bigint PK`, `sent_at_utc` (جلوگیری از هشدار تکراری) |

سه دفتر اول trigger `BEFORE UPDATE OR DELETE` با تابع `audit.prevent_mutation()` دارند (append-only). هش = SHA-256 از `prev_hash + "\n" + canonical JSON payload`؛ `prev_hash` ردیف اول `GENESIS`. checkpoint بیرونی: فایل `{ledger}.checkpoint.json` شامل `Ledger, LastId, LastHash, UpdatedAtUtc, Hmac`. `VerifyAsync` زنجیره را از ابتدا بازمحاسبه می‌کند و همخوانی با checkpoint را می‌سنجد.

## ۱۰. schema `integration`

- `outbox_events`: `id uuid PK`, `event_id uuid UNIQUE ux_outbox_event_id`, `type`, `schema_version`, `occurred_at_utc`, `correlation_id`, `aggregate_id`, `sequence bigint`, `payload_json jsonb`, `attempts`, `processed_at_utc NULL`, `next_attempt_at_utc`, `dead_lettered_at_utc NULL`, `last_error`; ایندکس `(processed_at_utc, dead_lettered_at_utc, next_attempt_at_utc)`.
- `outbox_sequences`: `aggregate_type varchar PK`, `last_sequence bigint` (شماره ترتیب هر نوع رویداد).
- `inbox_messages`: `id uuid PK`, `event_id uuid UNIQUE ux_inbox_event_id`, `type`, `received_at_utc`, `processed_at_utc NULL`, `payload_json jsonb` (آماده برای مصرف idempotent رویدادهای ورودی).
- `sms_messages`: `id uuid PK`, `phone_number`, `body`, `status` (`Queued`...), `created_at_utc`, `provider_message_id NULL`; ایندکس `created_at_utc`.

## ۱۱. schema `oauth` (OpenIddict استاندارد)

`oauth.applications`, `oauth.authorizations`, `oauth.scopes`, `oauth.tokens` با ستون‌های استاندارد OpenIddict (snake_case) و FKهای خود. جدول موازی برای application/token ساخته نشده است. کلاینت‌ها از `Oidc:Clients` seed می‌شوند و نگاشت `ClientId` به کد زیرسامانه در `Oidc:ClientSubsystems` قرار دارد.

## ۱۲. مهاجرت، داده نمونه و بازگشت

- migration با `dotnet ef database update` یا `dotnet run --project ... -- --migrate` اعمال می‌شود. در استقرار Production، اعمال migration باید کنترل‌شده و پیش از ترافیک باشد.
- seed تکرارپذیر: تنظیمات سازمان، زیرسامانه `UAMS`، ۱۰ فعالیت UAMS (Login, Activities, Users, Groups, Roles, Managers, ActiveSessions, AdvancedReports, Settings و ریشه)، حساب مدیر ارشد و کلاینت‌های OIDC پیکربندی‌شده. رمز مدیر ارشد فقط از پیکربندی/محیط می‌آید و در Production مقدار پیش‌فرض ندارد.
- بازگشت migration برای محیط توسعه با `dotnet ef database update <previous>` ممکن است؛ در Production بازگشت داده‌محور طبق خط‌مشی سازمان و با پشتیبان/PITR انجام می‌شود.

## ۱۳. سیاست نگهداشت و کارایی

- همه جدول‌های پرتکرار کلید خارجی/ایندکس دارند؛ ایندکس GiST مسیر فعالیت و ایندکس یکتای نشست فعال در DB تضمین می‌شوند.
- حجم هدف M0/M1 حدود ۵۰۰ حساب تعریف‌شده است؛ محاسبه مجوز در حافظه برای هر کاربر/زیرسامانه انجام می‌شود. بهینه‌سازی bulk و آزمون بار (۱۰/۵۰/۱۰۰ نشست) بخشی از M6 است.
- نگهداشت دفترهای audit، checkpoint و صف خطای Outbox باید طبق تصمیم سازمان (RPO/RTO/مدت نگهداری) تنظیم شود؛ حذف فیزیکی سوابق audit از مسیر برنامه ممکن نیست.
