using System.ComponentModel.DataAnnotations.Schema;

namespace Uams.Host.Modules.Configuration;

[Table("organization_settings", Schema = "configuration")]
public sealed class OrganizationSettings
{
    public int Id { get; set; } = 1;
    public string OrganizationName { get; set; } = "سازمان نمونه";
    public string? AdminMobile { get; set; }
    public int SessionValidityHours { get; set; } = 8;
    public int IdleTimeoutMinutes { get; set; } = 30;
    public int OtpValidityMinutes { get; set; } = 3;
    public int CaptchaThreshold { get; set; } = 3;
    public int LockoutThreshold { get; set; } = 5;
    public int OriginWaitMinutes { get; set; } = 15;
    public bool RequireComplexPassword { get; set; }
    public bool RequireTwoFactor { get; set; }
    public bool ManualAccessUpdate { get; set; }
    public string SmsSenderNumber { get; set; } = "10000000000";
    public string LoginSmsTemplate { get; set; } = "کد ورود شما به سامانه: {code}";
    public string AlertSmsTemplate { get; set; } = "هشدار حجم سوابق فعالیت: {count}";
    public bool EnableOrganizationalAccounts { get; set; }
    public bool EnableEditorWorkspace { get; set; }
    public bool EnableActivityStructureTransfer { get; set; } = true;
    public bool EnableUserActivityLogging { get; set; }
    public bool ShowErrorReports { get; set; }
    public bool UseGenericLoginErrors { get; set; }
    public bool EnableWindowsWorkstationAccountOption { get; set; }
    public string VersionNotes { get; set; } = "نسخه ۱٫۰ — سامانه مدیریت دسترسی سازمانی (UAMS)";
    public Guid? UpdatedByUserId { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
