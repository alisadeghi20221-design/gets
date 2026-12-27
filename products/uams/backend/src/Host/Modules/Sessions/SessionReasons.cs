namespace Uams.Host.Modules.Sessions;

public static class SessionReasons
{
    public const string Logout = "Logout";
    public const string BackToLogin = "BackToLogin";
    public const string Expired = "Expired";
    public const string Inactivity = "Inactivity";
    public const string ConcurrentLogin = "ConcurrentLogin";
    public const string AdminTerminated = "AdminTerminated";
    public const string ProfileModified = "ProfileModified";
    public const string PasswordChanged = "PasswordChanged";
    public const string AccountDeleted = "AccountDeleted";
    public const string SecurityRevoked = "SecurityRevoked";
    public const string Abnormal = "Abnormal";

    public static string ExitType(string? reason) => reason switch
    {
        Logout or BackToLogin => "عادی",
        Abnormal => "غیرعادی",
        _ => "اجباری"
    };

    public static string Persian(string? reason) => reason switch
    {
        Logout => "خروج عادی",
        BackToLogin => "بازگشت به صفحه ورود",
        Expired => "پایان اعتبار نشست",
        Inactivity => "بی‌فعالیتی",
        ConcurrentLogin => "ورود هم‌زمان",
        AdminTerminated => "خاتمه نشست",
        ProfileModified => "ویرایش حساب",
        PasswordChanged => "تغییر رمز",
        AccountDeleted => "حذف حساب",
        SecurityRevoked => "ابطال امنیتی",
        Abnormal => "خروج غیرعادی",
        _ => "نامشخص"
    };

    public static bool IsForced(string? reason) => ExitType(reason) == "اجباری";
}
