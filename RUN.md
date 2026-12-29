# اجرای UAMS

راهنمای کامل در [README.md](README.md) است.

```powershell
docker compose -f infrastructure/docker/docker-compose.yml up -d --build
```

- UAMS: http://localhost:15080
- NATS: `nats://localhost:14222`
- PostgreSQL: `localhost:5433`
- ورود توسعه: `admin` / `Admin@12345`
- تست‌ها: `dotnet test products/uams/backend/tests/Uams.Tests/Uams.Tests.csproj`
- راهنمای PDF: داخل پنل از گزینه «راهنما» یا مسیر `/api/v1/help/uams`.
- کلاینت: `artifacts/Uams.Client.1.0.0.nupkg`

در محیط غیرتوسعه، `Security:OtpPepper`، `Security:JwtSigningKey` (حداقل ۳۲ نویسه) و `UAMS_ADMIN_PASSWORD` را از secret store تأمین کنید.
