using System.Text.RegularExpressions;

namespace Uams.Host.Modules.Identity;

public static partial class PasswordPolicy
{
    public static string? Validate(string? password, bool requireComplex)
    {
        if (string.IsNullOrEmpty(password)) return "رمز عبور نمی‌تواند خالی باشد";
        if (PersianLetterRegex().IsMatch(password)) return "رمز عبور نباید شامل حروف فارسی باشد";
        if (password.Length < 8) return "طول رمز عبور باید حداقل ۸ نویسه باشد";
        if (requireComplex)
        {
            if (password.Length > 256) return "طول رمز عبور نباید بیشتر از ۲۵۶ نویسه باشد";
            if (!password.Any(char.IsUpper) || !password.Any(char.IsLower) || !password.Any(char.IsDigit) || !password.Any(c => !char.IsLetterOrDigit(c)))
                return "رمز عبور باید شامل حروف بزرگ، حروف کوچک، رقم و نشانه ویژه باشد";
        }
        return null;
    }

    [GeneratedRegex(@"[\u0600-\u06FF\u0750-\u077F\uFB50-\uFDFF\uFE70-\uFEFF]")]
    private static partial Regex PersianLetterRegex();
}
