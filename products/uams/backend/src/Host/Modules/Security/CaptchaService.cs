using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Uams.Host.Common;
using Uams.Host.Data;

namespace Uams.Host.Modules.Security;

public sealed record CaptchaView(Guid CaptchaId, string ImageDataUrl, DateTime ExpiresAtUtc);

public sealed class CaptchaService(UamsDbContext db, IConfiguration configuration)
{
    private static readonly Dictionary<char, string[]> Glyphs = new()
    {
        ['A'] = ["01110", "10001", "10001", "11111", "10001", "10001", "10001"],
        ['B'] = ["11110", "10001", "10001", "11110", "10001", "10001", "11110"],
        ['C'] = ["01111", "10000", "10000", "10000", "10000", "10000", "01111"],
        ['D'] = ["11110", "10001", "10001", "10001", "10001", "10001", "11110"],
        ['E'] = ["11111", "10000", "10000", "11110", "10000", "10000", "11111"],
        ['F'] = ["11111", "10000", "10000", "11110", "10000", "10000", "10000"],
        ['G'] = ["01111", "10000", "10000", "10011", "10001", "10001", "01111"],
        ['H'] = ["10001", "10001", "10001", "11111", "10001", "10001", "10001"],
        ['I'] = ["11111", "00100", "00100", "00100", "00100", "00100", "11111"],
        ['J'] = ["00111", "00010", "00010", "00010", "10010", "10010", "01100"],
        ['K'] = ["10001", "10010", "10100", "11000", "10100", "10010", "10001"],
        ['L'] = ["10000", "10000", "10000", "10000", "10000", "10000", "11111"],
        ['M'] = ["10001", "11011", "10101", "10101", "10001", "10001", "10001"],
        ['N'] = ["10001", "11001", "10101", "10011", "10001", "10001", "10001"],
        ['O'] = ["01110", "10001", "10001", "10001", "10001", "10001", "01110"],
        ['P'] = ["11110", "10001", "10001", "11110", "10000", "10000", "10000"],
        ['Q'] = ["01110", "10001", "10001", "10001", "10101", "10010", "01101"],
        ['R'] = ["11110", "10001", "10001", "11110", "10100", "10010", "10001"],
        ['S'] = ["01111", "10000", "10000", "01110", "00001", "00001", "11110"],
        ['T'] = ["11111", "00100", "00100", "00100", "00100", "00100", "00100"],
        ['U'] = ["10001", "10001", "10001", "10001", "10001", "10001", "01110"],
        ['V'] = ["10001", "10001", "10001", "10001", "10001", "01010", "00100"],
        ['W'] = ["10001", "10001", "10001", "10101", "10101", "11011", "10001"],
        ['X'] = ["10001", "10001", "01010", "00100", "01010", "10001", "10001"],
        ['Y'] = ["10001", "10001", "01010", "00100", "00100", "00100", "00100"],
        ['Z'] = ["11111", "00001", "00010", "00100", "01000", "10000", "11111"]
    };

    private string Pepper => configuration["Security:OtpPepper"] ?? "uams-development-pepper-change-me";

    public async Task<CaptchaView> IssueAsync(Guid subsystemId, CancellationToken ct = default)
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ";
        var code = new string(Enumerable.Range(0, 5).Select(_ => alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)]).ToArray());
        var now = DateTime.UtcNow;
        var entity = new CaptchaChallenge
        {
            Id = Guid.NewGuid(),
            SubsystemId = subsystemId,
            CodeHash = SecurityHashing.Hmac("captcha:" + code, Pepper),
            CreatedAtUtc = now,
            ExpiresAtUtc = now.AddMinutes(5)
        };
        db.CaptchaChallenges.Add(entity);
        await db.SaveChangesAsync(ct);
        return new CaptchaView(entity.Id, ToDataUrl(code), entity.ExpiresAtUtc);
    }

    public async Task<bool> VerifyAsync(Guid? captchaId, string? code, Guid subsystemId, CancellationToken ct = default)
    {
        if (captchaId is null || string.IsNullOrWhiteSpace(code)) return false;
        var entity = await db.CaptchaChallenges.FirstOrDefaultAsync(x => x.Id == captchaId.Value, ct);
        if (entity is null || entity.SubsystemId != subsystemId || entity.UsedAtUtc is not null || entity.ExpiresAtUtc <= DateTime.UtcNow)
            return false;
        entity.UsedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        var expected = SecurityHashing.Hmac("captcha:" + code.Trim().ToUpperInvariant(), Pepper);
        return SecurityHashing.FixedEquals(expected, entity.CodeHash);
    }

    private static string ToDataUrl(string code)
    {
        const int width = 240, height = 72;
        var sb = new StringBuilder();
        sb.Append($"<svg xmlns='http://www.w3.org/2000/svg' width='{width}' height='{height}' viewBox='0 0 {width} {height}'>");
        sb.Append("<rect width='100%' height='100%' rx='10' fill='#f5f1e8'/>");
        for (var i = 0; i < 6; i++)
        {
            var x1 = RandomNumberGenerator.GetInt32(0, width); var y1 = RandomNumberGenerator.GetInt32(0, height);
            var x2 = RandomNumberGenerator.GetInt32(0, width); var y2 = RandomNumberGenerator.GetInt32(0, height);
            sb.Append($"<path d='M{x1} {y1} Q {width / 2} {RandomNumberGenerator.GetInt32(0, height)} {x2} {y2}' stroke='#{RandomNumberGenerator.GetInt32(120, 190):x2}{RandomNumberGenerator.GetInt32(90, 150):x2}{RandomNumberGenerator.GetInt32(70, 130):x2}' stroke-width='2' fill='none' opacity='.55'/>");
        }
        for (var i = 0; i < 45; i++)
        {
            var x = RandomNumberGenerator.GetInt32(0, width); var y = RandomNumberGenerator.GetInt32(0, height);
            sb.Append($"<circle cx='{x}' cy='{y}' r='{RandomNumberGenerator.GetInt32(1, 3)}' fill='#{RandomNumberGenerator.GetInt32(80, 180):x2}{RandomNumberGenerator.GetInt32(80, 160):x2}{RandomNumberGenerator.GetInt32(60, 150):x2}' opacity='.45'/>");
        }
        for (var i = 0; i < code.Length; i++)
        {
            var glyph = Glyphs[code[i]];
            var scale = 6;
            var ox = 24 + i * 40 + RandomNumberGenerator.GetInt32(-3, 4);
            var oy = 14 + RandomNumberGenerator.GetInt32(-4, 5);
            var angle = RandomNumberGenerator.GetInt32(-14, 15);
            var color = $"#{RandomNumberGenerator.GetInt32(25, 80):x2}{RandomNumberGenerator.GetInt32(55, 110):x2}{RandomNumberGenerator.GetInt32(75, 140):x2}";
            sb.Append($"<g transform='rotate({angle} {ox + 15} {oy + 21})' fill='{color}'>");
            for (var row = 0; row < 7; row++)
                for (var col = 0; col < 5; col++)
                    if (glyph[row][col] == '1')
                        sb.Append($"<rect x='{ox + col * scale}' y='{oy + row * scale}' width='{scale}' height='{scale}' rx='1'/>");
            sb.Append("</g>");
        }
        sb.Append("</svg>");
        return "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(sb.ToString()));
    }
}
