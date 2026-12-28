# راه‌اندازی سریع UAMS + WebGIS با Docker

## پیش‌نیازها

- **Docker Desktop** (ویندوز/مک) یا **Docker Engine + Compose v2** (لینوکس)
- **اینترنت** فقط برای اولین build (دانلود ایمیج‌های پایه، پکیج‌های npm و NuGet)
- پورت‌های **5080** و **5081** آزاد باشند
- نه .NET لازم است نه Node؛ همه‌چیز داخل ایمیج build می‌شود

## اجرا

۱) کل پوشه پروژه را روی ماشین مقصد کپی کنید (یا `git clone`). پوشه `infrastructure` تنها کافی نیست؛ ریشه پروژه لازم است.

۲) در ریشه پروژه این دستور را بزنید:

```powershell
docker compose -f infrastructure/docker/docker-compose.yml up -d --build
```

اولین بار چند دقیقه طول می‌کشد. در پایان باید ۴ کانتینر `healthy/running` باشند:

```powershell
docker compose -f infrastructure/docker/docker-compose.yml ps
```

۳) وارد شوید:

| سامانه | آدرس | ورود |
|---|---|---|
| UAMS | http://localhost:5080 | `admin` / `Admin@12345` |
| WebGIS | http://localhost:5081 | از طریق UAMS (OIDC)؛ کاربران نمونه: `webgisuser` / `webgiseditor` / `webgismanager` با رمز `WebGis@12345` (یا `admin`) |

بررسی سلامت: `http://localhost:5080/health/ready` و `http://localhost:5081/health/ready`

## کارهای رایج

```powershell
# دیدن لاگ‌ها
docker compose -f infrastructure/docker/docker-compose.yml logs -f uams webgis

# خاموش کردن (داده‌ها حفظ می‌شود)
docker compose -f infrastructure/docker/docker-compose.yml down

# روشن کردن مجدد
docker compose -f infrastructure/docker/docker-compose.yml up -d

# گرفتن نسخه جدید کد و rebuild
git pull
docker compose -f infrastructure/docker/docker-compose.yml up -d --build

# شروع کاملاً تمیز (همه دیتابیس‌ها و کلیدها پاک می‌شود!)
docker compose -f infrastructure/docker/docker-compose.yml down -v
```

## اختیاری: تغییر رمزهای پیش‌فرض

فایل `infrastructure/docker/.env.example` را کنار compose به `.env` کپی کنید و مقادیرش را عوض کنید:

```
UAMS_ADMIN_PASSWORD=یک-رمز-قوی
UAMS_OTP_PEPPER=یک-رشته-تصادفی-حداقل-۳۲-بایت
UAMS_OUTBOX_HMAC_SECRET=یک-راز-مشترک-تصادفی
```

`UAMS_ADMIN_PASSWORD` فقط در اولین seed اثر دارد؛ برای تغییر بعدی از خود پنل UAMS استفاده کنید.

## اجرای آفلاین (بدون اینترنت روی ماشین مقصد)

روی ماشینی که اینترنت و Docker دارد یک‌بار build کنید:

```powershell
docker compose -f infrastructure/docker/docker-compose.yml build
docker save uams-uams uams-webgis postgis/postgis:18-3.6 -o uams-images.tar
```

سپس پوشه پروژه + فایل `uams-images.tar` را به مقصد ببرید:

```powershell
docker load -i uams-images.tar
docker compose -f infrastructure/docker/docker-compose.yml up -d
```

## اگر از ماشین دیگری (نه خود سرور) باز می‌کنید

کانفیگ فعلی برای تست روی همان ماشین با `localhost` تنظیم شده. برای دسترسی از بیرون باید این‌ها را تغییر دهید (و کلاینت `webgis-bff` را با Redirect URI جدید seed کنید):

- در UAMS: `Oidc__Issuer=http://<آدرس-سرور>:5080`
- در WebGIS: `Oidc__Authority=http://<آدرس-سرور>:5080`
- در هر دو: `AllowedHosts` را شامل آدرس جدید کنید
- Redirect URI کلاینت `webgis-bff`: `http://<آدرس-سرور>:5081/signin-oidc`

## مشکل‌های رایج

| مشکل | راه‌حل |
|---|---|
| `port is already allocated` | پورت 5080/5081 اشغال است؛ سرویس اشغال‌کننده را ببندید (یا پورت را عوض کنید و آدرس‌های OIDC را هم هماهنگ کنید) |
| build با خطای شبکه قطع می‌شود | اینترنت/proxy را بررسی کنید یا از روش آفلاین بالا استفاده کنید |
| ورود WebGIS بلافاصله بعد از restart UAMS خطا می‌دهد | گواهی توسعه UAMS هر بار عوض می‌شود؛ یک‌بار دیگر تلاش کنید یا `docker compose -f infrastructure/docker/docker-compose.yml restart webgis` |
| WebGIS وارد نمی‌شود | حتماً با `http://localhost:5081` باز کنید نه IP، و UAMS روی همان `http://localhost:5080` در دسترس باشد |
| به داده دیتابیس مستقیم نیاز دارید | PostgreSQL ها روی `localhost:5433` (کاربر `uams`) و `localhost:5434` (کاربر `webgis`) هم باز هستند |

## هشدار

این compose فقط برای توسعه/دمو است: محیط `Development`، رمزها و کلیدهای تست داخل فایل‌ها، بدون TLS و بدون reverse proxy. برای استقرار واقعی Production باید طبق بخش «استقرار Production» در `README.md` عمل شود (TLS، گواهی‌های PFX برای OIDC، رازها از secret store، بکاپ دیتابیس).
