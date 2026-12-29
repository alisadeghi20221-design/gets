using Microsoft.EntityFrameworkCore;
using Uams.Host.Common;
using Uams.Host.Data;

namespace Uams.Host.Modules.Configuration;

public sealed class SettingsService(UamsDbContext db)
{
    public async Task<OrganizationSettings> GetAsync(CancellationToken ct = default)
    {
        var settings = await db.OrganizationSettings.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1, ct);
        if (settings is not null) return settings;
        settings = new OrganizationSettings();
        db.OrganizationSettings.Add(settings);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            db.Entry(settings).State = EntityState.Detached;
            settings = await db.OrganizationSettings.AsNoTracking().FirstAsync(x => x.Id == 1, ct);
        }
        return settings;
    }

    public Task<OrganizationSettings?> GetTrackedAsync(CancellationToken ct = default) =>
        db.OrganizationSettings.FirstOrDefaultAsync(x => x.Id == 1, ct);

    public static Dictionary<string, string[]> Validate(OrganizationSettings s)
    {
        var errors = new Dictionary<string, string[]>();
        void Add(string field, string message) => errors[field] = [message];

        if (string.IsNullOrWhiteSpace(s.OrganizationName)) Add("organizationName", "نام سازمان اجباری است");
        if (s.SessionValidityHours is < 1 or > 168) Add("sessionValidityHours", "اعتبار نشست باید بین ۱ تا ۱۶۸ ساعت باشد");
        if (s.TokenValidityMinutes is < 1 or > 1440) Add("tokenValidityMinutes", "اعتبار توکن باید بین ۱ تا ۱۴۴۰ دقیقه باشد");
        if (s.IdleTimeoutMinutes is < 1 or > 1440) Add("idleTimeoutMinutes", "مهلت بی‌فعالیتی باید بین ۱ تا ۱۴۴۰ دقیقه باشد");
        if (s.OtpValidityMinutes is < 2 or > 5) Add("otpValidityMinutes", "اعتبار کد پیامکی باید بین ۲ تا ۵ دقیقه باشد");
        if (s.CaptchaThreshold is < 1 or > 10) Add("captchaThreshold", "آستانه نمایش کد تصویری باید بین ۱ تا ۱۰ باشد");
        if (s.LockoutThreshold is < 5 or > 15) Add("lockoutThreshold", "آستانه قفل حساب باید بین ۵ تا ۱۵ باشد");
        if (s.OriginWaitMinutes is < 5 or > 60) Add("originWaitMinutes", "مدت انتظار ورود مجدد باید بین ۵ تا ۶۰ دقیقه باشد");
        if (!string.IsNullOrWhiteSpace(s.AdminMobile) && !MobileNumber.TryNormalize(s.AdminMobile, out _))
            Add("adminMobile", "شماره همراه معتبر نیست");
        if (s.RequireTwoFactor && string.IsNullOrWhiteSpace(s.AdminMobile))
            Add("adminMobile", "برای فعال‌سازی ورود دومرحله‌ای، ثبت شماره همراه مدیر ارشد الزامی است");
        if (s.RequireTwoFactor && errors.ContainsKey("adminMobile"))
        {
            // keep the specific message above
        }
        if (string.IsNullOrWhiteSpace(s.SmsSenderNumber)) Add("smsSenderNumber", "شماره فرستنده پیامک اجباری است");
        if (string.IsNullOrWhiteSpace(s.LoginSmsTemplate)) Add("loginSmsTemplate", "متن پیامک ورود اجباری است");
        if (string.IsNullOrWhiteSpace(s.AlertSmsTemplate)) Add("alertSmsTemplate", "متن پیامک هشدار اجباری است");
        return errors;
    }
}
