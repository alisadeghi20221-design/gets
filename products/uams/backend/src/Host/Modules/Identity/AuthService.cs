using System.Net;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Uams.Host.Common;
using Uams.Host.Data;
using Uams.Host.Modules.Applications;
using Uams.Host.Modules.Audit;
using Uams.Host.Modules.Authorization;
using Uams.Host.Modules.Configuration;
using Uams.Host.Modules.Integration;
using Uams.Host.Modules.Security;
using Uams.Host.Modules.Sessions;

namespace Uams.Host.Modules.Identity;

public sealed record LoginRequest(string Username, string Password, string? Subsystem, string? CaptchaId, string? CaptchaCode, string? ReturnUrl, string? LoginType = null);
public sealed record VerifyOtpRequest(Guid ChallengeId, string Code, string? ReturnUrl);
public sealed record CompleteLogin(Guid SessionId, Guid UserId, string Username, string DisplayName, Guid SubsystemId, string SubsystemCode, string SubsystemTitle, DateTime ExpiresAtUtc, bool IsSuperAdmin);

public sealed record AuthOutcome(
    int StatusCode,
    string Code,
    string Message,
    bool Succeeded = false,
    bool RequiresTwoFactor = false,
    Guid? ChallengeId = null,
    DateTime? ChallengeExpiresAtUtc = null,
    CaptchaView? Captcha = null,
    CompleteLogin? Login = null,
    bool AccessDenied = false,
    string? ActivityTitle = null,
    bool CanReturn = false,
    int? WaitSeconds = null);

public sealed class AuthService(
    UamsDbContext db,
    UserManager<User> userManager,
    SettingsService settings,
    CaptchaService captcha,
    AuthorizationService authorization,
    SessionService sessions,
    AuditLedgerService audit,
    IOrganizationalDirectory directory,
    IConfiguration configuration,
    ILogger<AuthService> logger)
{
    public const string UamsSubsystemCode = "UAMS";
    private string Pepper => configuration["Security:OtpPepper"] ?? "uams-development-pepper-change-me";

    public async Task<AuthOutcome> LoginAsync(LoginRequest request, ClientInfo client, bool isLocal, CancellationToken ct = default)
    {
        var username = (request.Username ?? "").Trim();
        if (username.Length == 0 || string.IsNullOrEmpty(request.Password))
            return new AuthOutcome(400, "invalid_request", "نام کاربری و رمز عبور الزامی است");
        var requestedType = (request.LoginType ?? "").Trim().ToLowerInvariant();
        var requireDomain = requestedType is "domain" or "ldap" or "organizational";
        var requireInternal = requestedType is "internal" or "password" or "local";
        if (requestedType.Length > 0 && !requireDomain && !requireInternal)
            return new AuthOutcome(400, "invalid_request", "نوع ورود انتخابی نامعتبر است");

        var subsystemCode = string.IsNullOrWhiteSpace(request.Subsystem) ? UamsSubsystemCode : request.Subsystem.Trim();
        var subsystem = await db.Subsystems.AsNoTracking().FirstOrDefaultAsync(x => x.NormalizedCode == subsystemCode.ToLowerInvariant(), ct);
        if (subsystem is null)
            return new AuthOutcome(400, "invalid_subsystem", "زیرسامانه انتخابی نامعتبر است");
        var currentSettings = await settings.GetAsync(ct);
        var now = DateTime.UtcNow;
        var origin = NormalizeOrigin(client.IpAddress);

        if (origin is not null)
        {
            var originRow = await db.OriginFailures.AsNoTracking().FirstOrDefaultAsync(x => x.Origin == origin, ct);
            if (originRow?.BlockedUntilUtc is { } blocked && blocked > now)
            {
                await RecordFailureAsync(null, subsystem, username, client, "OriginBlocked", false, false, null, ct);
                var wait = Math.Max(1, (int)Math.Ceiling((blocked - now).TotalSeconds));
                return new AuthOutcome(422, "origin_blocked", $"ورود از این مبدأ موقتاً محدود شده است. لطفاً پس از {wait} ثانیه دوباره تلاش کنید.", WaitSeconds: wait);
            }
        }

        var user = await userManager.FindByNameAsync(username);
        LoginFailure? failure = null;
        if (user is not null)
            failure = await db.LoginFailures.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == user.Id && x.SubsystemId == subsystem.Id, ct);

        var captchaRequired = currentSettings.CaptchaThreshold == 1 || (failure is not null && failure.FailedCount >= currentSettings.CaptchaThreshold);
        if (captchaRequired)
        {
            if (string.IsNullOrWhiteSpace(request.CaptchaId) || string.IsNullOrWhiteSpace(request.CaptchaCode))
            {
                var issued = await captcha.IssueAsync(subsystem.Id, ct);
                return new AuthOutcome(422, "captcha_required", "کد امنیتی تصویری را وارد کنید.", Captcha: issued);
            }
            var captchaValid = Guid.TryParse(request.CaptchaId, out var captchaId) &&
                               await captcha.VerifyAsync(captchaId, request.CaptchaCode, subsystem.Id, ct);
            if (!captchaValid)
            {
                var lockState = await RecordFailureAsync(user, subsystem, username, client, "InvalidCaptcha", user is not null, true, null, ct);
                var issued = await captcha.IssueAsync(subsystem.Id, ct);
                return new AuthOutcome(422, "captcha_invalid", "کد امنیتی تصویری نامعتبر است. لطفاً کد جدید را وارد کنید.", Captcha: issued);
            }
        }

        if (user is null)
        {
            await RecordFailureAsync(null, subsystem, username, client, "InvalidCredentials", false, true, null, ct);
            return new AuthOutcome(422, "invalid_credentials", "نام کاربری یا رمز عبور نادرست است.");
        }

        if (user.AccountType == AccountType.Organizational)
        {
            if (requireInternal)
            {
                await RecordFailureAsync(user, subsystem, username, client, "InvalidLoginType", true, true, null, ct);
                return new AuthOutcome(422, "invalid_credentials", "نام کاربری یا رمز عبور نادرست است.");
            }
            var org = await directory.AuthenticateAsync(user.UserName!, request.Password, ct);
            if (org.Status != OrganizationalAuthStatus.Authenticated)
            {
                var reason = org.Status switch
                {
                    OrganizationalAuthStatus.Disabled => "OrgAccountDisabled",
                    OrganizationalAuthStatus.Expired => "OrgAccountExpired",
                    OrganizationalAuthStatus.NotFound => "OrgAccountNotFound",
                    OrganizationalAuthStatus.NotConfigured => "OrganizationalDirectoryUnavailable",
                    OrganizationalAuthStatus.Unavailable => "OrganizationalDirectoryUnavailable",
                    _ => "InvalidCredentials"
                };
                var count = org.Status == OrganizationalAuthStatus.InvalidCredentials;
                await RecordFailureAsync(user, subsystem, username, client, reason, count, count, null, ct);
                var msg = org.Status switch
                {
                    OrganizationalAuthStatus.NotConfigured => "ورود حساب‌های سازمانی در حال حاضر پیکربندی نشده است.",
                    OrganizationalAuthStatus.Unavailable => "ارتباط با سامانه حساب‌های سازمانی برقرار نشد.",
                    OrganizationalAuthStatus.Disabled => StageMessage(currentSettings, "حساب سازمانی غیرفعال است."),
                    OrganizationalAuthStatus.Expired => StageMessage(currentSettings, "مهلت حساب سازمانی پایان یافته است."),
                    OrganizationalAuthStatus.NotFound => StageMessage(currentSettings, "حساب در فهرست سازمان یافت نشد یا معتبر نیست."),
                    _ => "نام کاربری یا رمز عبور نادرست است."
                };
                return new AuthOutcome(422, "invalid_credentials", msg);
            }
        }
        else
        {
            if (requireDomain || user.PasswordHash is null || !await userManager.CheckPasswordAsync(user, request.Password))
            {
                await RecordFailureAsync(user, subsystem, username, client, requireDomain ? "InvalidLoginType" : "InvalidCredentials", true, true, null, ct);
                return new AuthOutcome(422, "invalid_credentials", "نام کاربری یا رمز عبور نادرست است.");
            }
        }

        // Credentials are valid. Re-read lock state in case it changed concurrently.
        failure = await db.LoginFailures.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == user.Id && x.SubsystemId == subsystem.Id, ct);
        if (failure?.IsLocked == true || (user.LockoutEnd is not null && user.LockoutEnd > now))
        {
            await RecordFailureAsync(user, subsystem, username, client, "AccountLocked", false, false, null, ct);
            return new AuthOutcome(422, "account_locked", StageMessage(currentSettings, "حساب کاربری به دلیل تلاش‌های ناموفق قفل شده است. لطفاً با مدیر ارشد تماس بگیرید."));
        }
        if (!user.IsSuperAdmin && !user.IsActive)
        {
            await RecordFailureAsync(user, subsystem, username, client, "AccountDisabled", false, false, null, ct);
            return new AuthOutcome(422, "account_disabled", StageMessage(currentSettings, "حساب کاربری غیرفعال است."));
        }
        if (!user.IsSuperAdmin && user.ExpiresAtUtc is not null && user.ExpiresAtUtc <= now)
        {
            await RecordFailureAsync(user, subsystem, username, client, "AccountExpired", false, false, null, ct);
            return new AuthOutcome(422, "account_expired", StageMessage(currentSettings, "مهلت حساب کاربری به پایان رسیده است."));
        }
        if (!await IsOriginAllowedAsync(client.IpAddress, isLocal, ct))
        {
            await RecordFailureAsync(user, subsystem, username, client, "OriginNotAllowed", false, false, null, ct);
            return new AuthOutcome(422, "origin_not_allowed", StageMessage(currentSettings, "ورود از مبدأ شبکه فعلی مجاز نیست."));
        }
        var loginActivity = await db.Activities.AsNoTracking().FirstOrDefaultAsync(a => a.SubsystemId == subsystem.Id && a.IsLoginActivity, ct);
        var canLogin = user.IsSuperAdmin || (loginActivity is not null && await authorization.CanAsync(user.Id, subsystem.Id, loginActivity.Code, ct));
        if (!canLogin)
        {
            await RecordFailureAsync(user, subsystem, username, client, "NoSubsystemPermission", false, false, null, ct);
            return new AuthOutcome(403, "no_panel_access", "شما دسترسی لازم را ندارید. لطفاً با مدیریت سایت تماس بگیرید.",
                AccessDenied: true, ActivityTitle: loginActivity?.Title ?? subsystem.Title, CanReturn: true);
        }

        if (currentSettings.RequireTwoFactor)
        {
            var phone = user.IsSuperAdmin ? currentSettings.AdminMobile : user.PhoneNumber;
            if (!MobileNumber.TryNormalize(phone, out var normalizedPhone))
            {
                await RecordFailureAsync(user, subsystem, username, client, "MissingMobile", false, false, null, ct);
                return new AuthOutcome(422, "missing_mobile", "شماره همراه برای ورود دومرحله‌ای ثبت نشده است.");
            }
            var pending = await db.OtpChallenges
                .Where(x => x.UserId == user.Id && x.SubsystemId == subsystem.Id && x.ConsumedAtUtc == null && x.InvalidatedAtUtc == null && x.ExpiresAtUtc > now)
                .OrderByDescending(x => x.CreatedAtUtc).FirstOrDefaultAsync(ct);
            if (pending is null)
            {
                foreach (var expired in await db.OtpChallenges.Where(x => x.UserId == user.Id && x.SubsystemId == subsystem.Id && x.ConsumedAtUtc == null && x.InvalidatedAtUtc == null).ToListAsync(ct))
                    expired.InvalidatedAtUtc = now;
                var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
                pending = new OtpChallenge
                {
                    Id = Guid.NewGuid(), UserId = user.Id, SubsystemId = subsystem.Id,
                    CodeHash = SecurityHashing.HashOtp("otp:" + code, Pepper),
                    CreatedAtUtc = now, ExpiresAtUtc = now.AddMinutes(currentSettings.OtpValidityMinutes)
                };
                db.OtpChallenges.Add(pending);
                var body = currentSettings.LoginSmsTemplate.Replace("{code}", code, StringComparison.Ordinal)
                    .Replace("{minutes}", currentSettings.OtpValidityMinutes.ToString(), StringComparison.Ordinal);
                db.SmsMessages.Add(new SmsMessage { SenderNumber = currentSettings.SmsSenderNumber, PhoneNumber = normalizedPhone, Body = body, Status = "Queued" });
                await db.SaveChangesAsync(ct);
            }
            return new AuthOutcome(200, "otp_required", "کد شش‌رقمی ارسال‌شده به شماره همراه خود را وارد کنید.", RequiresTwoFactor: true,
                ChallengeId: pending.Id, ChallengeExpiresAtUtc: pending.ExpiresAtUtc);
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var completed = await CompleteLoginCoreAsync(user, subsystem, client, ct);
        await tx.CommitAsync(ct);
        await SafeFlushAsync(ct);
        await sessions.NotifyAsync(completed.Notices);
        return new AuthOutcome(200, "ok", "ورود با موفقیت انجام شد", Succeeded: true, Login: completed.Login);
    }

    public async Task<AuthOutcome> VerifyOtpAsync(VerifyOtpRequest request, ClientInfo client, bool isLocal, CancellationToken ct = default)
    {
        var code = (request.Code ?? "").Trim();
        if (code.Length == 0)
            return new AuthOutcome(400, "invalid_request", "کد تأیید الزامی است");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({($"otp:{request.ChallengeId}")}))", ct);
        var challenge = await db.OtpChallenges.FirstOrDefaultAsync(x => x.Id == request.ChallengeId, ct);
        if (challenge is null || challenge.ConsumedAtUtc is not null || challenge.InvalidatedAtUtc is not null)
        {
            await tx.RollbackAsync(ct);
            return new AuthOutcome(422, "otp_invalid", "کد تأیید نامعتبر است. لطفاً دوباره وارد شوید.");
        }
        var now = DateTime.UtcNow;
        var user = await userManager.FindByIdAsync(challenge.UserId.ToString());
        var subsystem = await db.Subsystems.AsNoTracking().FirstOrDefaultAsync(x => x.Id == challenge.SubsystemId, ct);
        if (user is null || subsystem is null)
        {
            challenge.InvalidatedAtUtc = now;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new AuthOutcome(422, "otp_invalid", "کد تأیید نامعتبر است. لطفاً دوباره وارد شوید.");
        }
        var currentSettings = await settings.GetAsync(ct);
        var origin = NormalizeOrigin(client.IpAddress);
        if (challenge.ExpiresAtUtc <= now)
        {
            challenge.InvalidatedAtUtc = now;
            await AppendFailureCoreAsync(user, subsystem, user.UserName ?? "", client, "OtpExpired", false, false, null, now, currentSettings, ct);
            await tx.CommitAsync(ct);
            await SafeFlushAsync(ct);
            return new AuthOutcome(422, "otp_expired", "مهلت کد تأیید به پایان رسیده است. لطفاً دوباره وارد شوید.");
        }
        var failure = await db.LoginFailures.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == user.Id && x.SubsystemId == subsystem.Id, ct);
        if (failure?.IsLocked == true)
        {
            await AppendFailureCoreAsync(user, subsystem, user.UserName ?? "", client, "AccountLocked", false, false, null, now, currentSettings, ct);
            await tx.CommitAsync(ct);
            await SafeFlushAsync(ct);
            return new AuthOutcome(422, "account_locked", StageMessage(currentSettings, "حساب کاربری به دلیل تلاش‌های ناموفق قفل شده است. لطفاً با مدیر ارشد تماس بگیرید."));
        }
        var expected = SecurityHashing.HashOtp("otp:" + code, Pepper);
        if (!SecurityHashing.FixedEquals(expected, challenge.CodeHash))
        {
            var outcome = await AppendFailureCoreAsync(user, subsystem, user.UserName ?? "", client, "InvalidOtp", true, true, null, now, currentSettings, ct);
            var still = await db.OtpChallenges.AsNoTracking().FirstAsync(x => x.Id == challenge.Id, ct);
            if (still.ConsumedAtUtc is not null || still.InvalidatedAtUtc is not null)
            {
                await tx.CommitAsync(ct);
                await SafeFlushAsync(ct);
                return new AuthOutcome(422, "account_locked", outcome.LockedNow
                    ? StageMessage(currentSettings, "حساب کاربری به دلیل تلاش‌های ناموفق قفل شده است. لطفاً با مدیر ارشد تماس بگیرید.")
                    : "کد تأیید نامعتبر است. لطفاً دوباره وارد شوید.");
            }
            await tx.CommitAsync(ct);
            await SafeFlushAsync(ct);
            var remaining = Math.Max(1, (int)Math.Ceiling((challenge.ExpiresAtUtc - now).TotalSeconds));
            return new AuthOutcome(422, "otp_invalid", "کد تأیید واردشده نادرست است.", WaitSeconds: remaining);
        }

        if (!user.IsSuperAdmin && (!user.IsActive || (user.ExpiresAtUtc is not null && user.ExpiresAtUtc <= now)))
        {
            challenge.InvalidatedAtUtc = now;
            await AppendFailureCoreAsync(user, subsystem, user.UserName ?? "", client, "AccountDisabled", false, false, null, now, currentSettings, ct);
            await tx.CommitAsync(ct);
            await SafeFlushAsync(ct);
            return new AuthOutcome(422, "account_disabled", StageMessage(currentSettings, "حساب کاربری غیرفعال یا منقضی شده است."));
        }
        if (!await IsOriginAllowedAsync(client.IpAddress, isLocal, ct))
        {
            await AppendFailureCoreAsync(user, subsystem, user.UserName ?? "", client, "OriginNotAllowed", false, false, null, now, currentSettings, ct);
            await tx.CommitAsync(ct);
            await SafeFlushAsync(ct);
            return new AuthOutcome(422, "origin_not_allowed", StageMessage(currentSettings, "ورود از مبدأ شبکه فعلی مجاز نیست."));
        }
        var loginActivity = await db.Activities.AsNoTracking().FirstOrDefaultAsync(a => a.SubsystemId == subsystem.Id && a.IsLoginActivity, ct);
        if (!user.IsSuperAdmin && (loginActivity is null || !await authorization.CanAsync(user.Id, subsystem.Id, loginActivity.Code, ct)))
        {
            challenge.InvalidatedAtUtc = now;
            await AppendFailureCoreAsync(user, subsystem, user.UserName ?? "", client, "NoSubsystemPermission", false, false, null, now, currentSettings, ct);
            await tx.CommitAsync(ct);
            await SafeFlushAsync(ct);
            return new AuthOutcome(403, "no_panel_access", "شما دسترسی لازم را ندارید. لطفاً با مدیریت سایت تماس بگیرید.", AccessDenied: true, ActivityTitle: loginActivity?.Title ?? subsystem.Title, CanReturn: true);
        }
        if (origin is not null)
        {
            var originRow = await db.OriginFailures.AsNoTracking().FirstOrDefaultAsync(x => x.Origin == origin, ct);
            if (originRow?.BlockedUntilUtc is { } blocked && blocked > now)
            {
                await AppendFailureCoreAsync(user, subsystem, user.UserName ?? "", client, "OriginBlocked", false, false, null, now, currentSettings, ct);
                await tx.CommitAsync(ct);
                await SafeFlushAsync(ct);
                var wait = Math.Max(1, (int)Math.Ceiling((blocked - now).TotalSeconds));
                return new AuthOutcome(422, "origin_blocked", $"ورود از این مبدأ موقتاً محدود شده است. لطفاً پس از {wait} ثانیه دوباره تلاش کنید.", WaitSeconds: wait);
            }
        }

        challenge.ConsumedAtUtc = now;
        foreach (var other in await db.OtpChallenges.Where(x => x.UserId == user.Id && x.SubsystemId == subsystem.Id && x.Id != challenge.Id && x.ConsumedAtUtc == null && x.InvalidatedAtUtc == null).ToListAsync(ct))
            other.InvalidatedAtUtc = now;
        var completed = await CompleteLoginCoreAsync(user, subsystem, client, ct);
        await tx.CommitAsync(ct);
        await SafeFlushAsync(ct);
        await sessions.NotifyAsync(completed.Notices);
        return new AuthOutcome(200, "ok", "ورود با موفقیت انجام شد", Succeeded: true, Login: completed.Login);
    }

    private async Task<(CompleteLogin Login, List<RevokedNotice> Notices)> CompleteLoginCoreAsync(User user, Subsystem subsystem, ClientInfo client, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var failure = await db.LoginFailures.FirstOrDefaultAsync(x => x.UserId == user.Id && x.SubsystemId == subsystem.Id, ct);
        if (failure is not null) db.LoginFailures.Remove(failure);
        var origin = NormalizeOrigin(client.IpAddress);
        if (origin is not null)
        {
            var originRow = await db.OriginFailures.FirstOrDefaultAsync(x => x.Origin == origin, ct);
            if (originRow is not null) db.OriginFailures.Remove(originRow);
        }
        var (session, notices) = await sessions.CreateAsync(user, subsystem, client, ct);
        return (new CompleteLogin(session.Id, user.Id, user.UserName ?? "", user.DisplayName, subsystem.Id, subsystem.Code, subsystem.Title, session.ExpiresAtUtc, user.IsSuperAdmin), notices);
    }

    private sealed record FailureResult(bool LockedNow, bool OriginBlockedNow);

    private async Task<FailureResult> RecordFailureAsync(User? user, Subsystem subsystem, string username, ClientInfo client,
        string reason, bool countUser, bool countOrigin, string? details, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var now = DateTime.UtcNow;
        var currentSettings = await settings.GetAsync(ct);
        var origin = NormalizeOrigin(client.IpAddress);
        if (reason != "OriginBlocked")
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({($"loginfailure:{user?.Id}:{origin}:{subsystem.Id}")}))", ct);
        var result = await AppendFailureCoreAsync(user, subsystem, username, client, reason, countUser, countOrigin, details, now, currentSettings, ct);
        await tx.CommitAsync(ct);
        await SafeFlushAsync(ct);
        return result;
    }

    private async Task<FailureResult> AppendFailureCoreAsync(User? user, Subsystem subsystem, string username, ClientInfo client,
        string reason, bool countUser, bool countOrigin, string? details, DateTime now, OrganizationSettings currentSettings, CancellationToken ct)
    {
        var lockedNow = false;
        var originBlockedNow = false;
        if (countUser && user is not null)
        {
            var failure = await db.LoginFailures.FirstOrDefaultAsync(x => x.UserId == user.Id && x.SubsystemId == subsystem.Id, ct);
            if (failure is null)
            {
                failure = new LoginFailure { UserId = user.Id, SubsystemId = subsystem.Id };
                db.LoginFailures.Add(failure);
            }
            if (!failure.IsLocked)
            {
                failure.FailedCount++;
                failure.UpdatedAtUtc = now;
                if (failure.FailedCount >= currentSettings.LockoutThreshold)
                {
                    failure.IsLocked = true;
                    lockedNow = true;
                }
            }
        }
        var origin = NormalizeOrigin(client.IpAddress);
        if (countOrigin && origin is not null)
        {
            var originRow = await db.OriginFailures.FirstOrDefaultAsync(x => x.Origin == origin, ct);
            if (originRow is null)
            {
                originRow = new OriginFailure { Origin = origin };
                db.OriginFailures.Add(originRow);
            }
            if (originRow.BlockedUntilUtc is not null && originRow.BlockedUntilUtc <= now)
            {
                originRow.FailedCount = 0;
                originRow.BlockedUntilUtc = null;
            }
            if (originRow.BlockedUntilUtc is null)
            {
                originRow.FailedCount++;
                originRow.UpdatedAtUtc = now;
                if (originRow.FailedCount >= currentSettings.LockoutThreshold)
                {
                    originRow.BlockedUntilUtc = now.AddMinutes(currentSettings.OriginWaitMinutes);
                    originBlockedNow = true;
                }
            }
        }

        await audit.AppendLoginAsync(new LoginLog
        {
            UserId = user?.Id, Username = username, SubsystemId = subsystem.Id, SubsystemTitle = subsystem.Title,
            EntryType = "Login", Result = "Failed", FailureReason = reason,
            ComputerName = client.ComputerName, ComputerUser = client.ComputerUser, IpAddress = client.IpAddress,
            OsType = client.OsType, OsVersion = client.OsVersion, UserAgent = client.UserAgent
        }, ct);
        if (lockedNow && user is not null)
        {
            await audit.AppendChangeAsync(new ChangeLog
            {
                ChangeType = "AccountLocked", ActorUserId = null, ActorUsername = "سامانه",
                SubjectType = "user", SubjectId = user.Id.ToString(), SubjectTitle = user.UserName ?? "",
                Description = $"حساب کاربری «{user.UserName}» پس از رسیدن تلاش‌های ناموفق در زیرسامانه «{subsystem.Title}» به آستانه مجاز، قفل شد.",
                DetailsJson = details
            }, ct);
            foreach (var otp in await db.OtpChallenges.Where(x => x.UserId == user.Id && x.SubsystemId == subsystem.Id && x.ConsumedAtUtc == null && x.InvalidatedAtUtc == null).ToListAsync(ct))
                otp.InvalidatedAtUtc = now;
            await db.SaveChangesAsync(ct);
        }
        if (originBlockedNow)
        {
            await audit.AppendChangeAsync(new ChangeLog
            {
                ChangeType = "OriginRestricted", ActorUserId = null, ActorUsername = "سامانه",
                SubjectType = "origin", SubjectId = origin, SubjectTitle = origin ?? "",
                Description = $"مبدأ {origin} به دلیل تلاش‌های ناموفق مکرر برای {currentSettings.OriginWaitMinutes} دقیقه محدود شد."
            }, ct);
        }
        return new FailureResult(lockedNow, originBlockedNow);
    }

    private async Task<bool> IsOriginAllowedAsync(string ipText, bool isLocal, CancellationToken ct)
    {
        if (isLocal) return true;
        var ranges = await db.AllowedIpRanges.AsNoTracking().ToListAsync(ct);
        if (ranges.Count == 0) return true;
        if (!IPAddress.TryParse(ipText, out var ip)) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        foreach (var range in ranges)
        {
            if (!IPAddress.TryParse(range.StartIp, out var start) || !IPAddress.TryParse(range.EndIp, out var end)) continue;
            if (start.IsIPv4MappedToIPv6) start = start.MapToIPv4();
            if (end.IsIPv4MappedToIPv6) end = end.MapToIPv4();
            if (start.AddressFamily != ip.AddressFamily || end.AddressFamily != ip.AddressFamily) continue;
            var a = ip.GetAddressBytes(); var s = start.GetAddressBytes(); var e = end.GetAddressBytes();
            var geStart = true; var leEnd = true;
            for (var i = 0; i < a.Length; i++)
            {
                if (a[i] < s[i]) { geStart = false; break; }
                if (a[i] > s[i]) break;
            }
            for (var i = 0; i < a.Length; i++)
            {
                if (a[i] > e[i]) { leEnd = false; break; }
                if (a[i] < e[i]) break;
            }
            if (geStart && leEnd) return true;
        }
        return false;
    }

    public static bool IsLocalRequest(HttpContext context, ClientInfo client)
    {
        var remote = context.Connection.RemoteIpAddress;
        if (remote is not null && IPAddress.IsLoopback(remote)) return true;
        if (!IPAddress.TryParse(client.IpAddress, out var ip)) return false;
        if (IPAddress.IsLoopback(ip)) return true;
        try
        {
            foreach (var address in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                         .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(u => u.Address))
                if (address.Equals(ip)) return true;
        }
        catch (Exception) { /* local detection is best-effort; failure simply disables the local exception */ }
        return false;
    }

    private static string? NormalizeOrigin(string ip)
    {
        if (string.IsNullOrWhiteSpace(ip) || ip == "نامشخص") return null;
        return IPAddress.TryParse(ip, out var parsed) ? parsed.ToString() : null;
    }

    private static string StageMessage(OrganizationSettings currentSettings, string specific) => specific;

    private async Task SafeFlushAsync(CancellationToken ct)
    {
        try { await audit.FlushCheckpointsAsync(ct); }
        catch (Exception ex) { logger.LogWarning(ex, "Checkpoint flush failed after login transaction"); }
    }
}
