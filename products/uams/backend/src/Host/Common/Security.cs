using System.Security.Cryptography;
using System.Text;

namespace Uams.Host.Common;

public static class SecurityHashing
{
    public static string HashOtp(string code, string pepper) => Hmac(code, pepper);

    public static string Hmac(string value, string key)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(key));
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(value)));
    }

    public static string Sha256Hex(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    public static string RandomToken(int bytes = 32) =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes));

    public static bool FixedEquals(string a, string b)
    {
        var ba = Encoding.UTF8.GetBytes(a);
        var bb = Encoding.UTF8.GetBytes(b);
        return ba.Length == bb.Length && CryptographicOperations.FixedTimeEquals(ba, bb);
    }
}

public static class PersianText
{
    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        return value.Trim().Replace('ي', 'ی').Replace('ك', 'ک').Replace("\u200c", " ").Replace(' ', ' ');
    }

    public static string NormalizeName(string? value) =>
        Normalize(value).Replace(" ", "").ToLowerInvariant();
}

public static class MobileNumber
{
    public static bool TryNormalize(string? input, out string normalized)
    {
        normalized = "";
        if (string.IsNullOrWhiteSpace(input)) return false;
        var compact = new string(input.Where(c => !char.IsWhiteSpace(c) && c != '-' && c != '(' && c != ')').ToArray());
        var match = System.Text.RegularExpressions.Regex.Match(compact, @"^(?:\+98|0098|98|0)?(9\d{9})$");
        if (!match.Success) return false;
        normalized = "+98" + match.Groups[1].Value;
        return true;
    }
}
