using System.Net;
using System.Text.RegularExpressions;

namespace Uams.Host.Common;

public sealed record ClientInfo(
    string IpAddress,
    string OsType,
    string OsVersion,
    string Browser,
    string BrowserVersion,
    string ComputerName,
    string ComputerUser,
    string UserAgent);

public static partial class ClientInfoParser
{
    public static ClientInfo From(HttpContext context)
    {
        var ip = context.Connection.RemoteIpAddress;
        string ipText;
        if (ip is null)
        {
            ipText = "نامشخص";
        }
        else
        {
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            ipText = ip.ToString();
        }

        var userAgent = context.Request.Headers.UserAgent.ToString();
        var (osType, osVersion) = ParseOs(userAgent);
        var (browser, browserVersion) = ParseBrowser(userAgent);
        return new ClientInfo(ipText, osType, osVersion, browser, browserVersion, "نامشخص", "نامشخص", userAgent);
    }

    public static string NormalizeIp(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "نامشخص";
        if (!IPAddress.TryParse(value.Trim(), out var parsed)) return "نامشخص";
        if (parsed.IsIPv4MappedToIPv6) parsed = parsed.MapToIPv4();
        return parsed.ToString();
    }

    private static (string Type, string Version) ParseOs(string ua)
    {
        if (string.IsNullOrWhiteSpace(ua)) return ("نامشخص", "نامشخص");
        var m = Regex.Match(ua, @"Windows NT ([\d.]+)");
        if (m.Success)
        {
            var v = m.Groups[1].Value switch
            {
                "10.0" => "10/11",
                "6.3" => "8.1",
                "6.2" => "8",
                "6.1" => "7",
                var other => other
            };
            return ("Windows", v);
        }
        m = Regex.Match(ua, @"Android\s+([\d.]+)");
        if (m.Success) return ("Android", m.Groups[1].Value);
        m = Regex.Match(ua, @"(?:iPhone|CPU) OS ([\d_]+)");
        if (m.Success) return ("iOS", m.Groups[1].Value.Replace('_', '.'));
        m = Regex.Match(ua, @"Mac OS X ([\d_.]+)");
        if (m.Success) return ("macOS", m.Groups[1].Value.Replace('_', '.'));
        if (ua.Contains("Linux", StringComparison.OrdinalIgnoreCase)) return ("Linux", "نامشخص");
        return ("نامشخص", "نامشخص");
    }

    private static (string Name, string Version) ParseBrowser(string ua)
    {
        if (string.IsNullOrWhiteSpace(ua)) return ("نامشخص", "نامشخص");
        foreach (var (needle, name) in new[] { ("Edg/", "Edge"), ("OPR/", "Opera"), ("Chrome/", "Chrome"), ("Firefox/", "Firefox"), ("Version/", "Safari") })
        {
            var match = Regex.Match(ua, Regex.Escape(needle) + @"([\d.]+)");
            if (match.Success) return (name, match.Groups[1].Value);
        }
        return ("نامشخص", "نامشخص");
    }
}
