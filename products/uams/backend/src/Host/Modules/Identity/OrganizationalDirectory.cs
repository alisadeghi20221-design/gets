using System.Buffers.Binary;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;

namespace Uams.Host.Modules.Identity;

public enum OrganizationalAuthStatus
{
    NotConfigured,
    Authenticated,
    InvalidCredentials,
    NotFound,
    Disabled,
    Expired,
    Unavailable
}

public sealed record OrganizationalDirectoryUser(string Username, string DisplayName, bool IsActive, DateTime? ExpiresAtUtc);
public sealed record OrganizationalAuthResult(OrganizationalAuthStatus Status, OrganizationalDirectoryUser? User = null);

public interface IOrganizationalDirectory
{
    bool IsConfigured { get; }
    Task<OrganizationalAuthResult> AuthenticateAsync(string username, string password, CancellationToken ct = default);
    Task<OrganizationalAuthResult> LookupAsync(string username, CancellationToken ct = default);
}

public sealed class NotConfiguredOrganizationalDirectory : IOrganizationalDirectory
{
    public bool IsConfigured => false;
    public Task<OrganizationalAuthResult> AuthenticateAsync(string username, string password, CancellationToken ct = default) =>
        Task.FromResult(new OrganizationalAuthResult(OrganizationalAuthStatus.NotConfigured));
    public Task<OrganizationalAuthResult> LookupAsync(string username, CancellationToken ct = default) =>
        Task.FromResult(new OrganizationalAuthResult(OrganizationalAuthStatus.NotConfigured));
}

/// <summary>
/// LDAP v3 directory adapter using simple bind + subtree search over LDAP/LDAPS, implemented directly on BER/DER.
/// Config: Ldap:Enabled, Host, Port, UseSsl, IgnoreCertificateErrors, BindDn, BindPassword, UserBaseDn,
/// UserFilter (default "(uid={0})"), DisplayNameAttribute (default "displayName"), TimeoutSeconds.
/// </summary>
public sealed class LdapOrganizationalDirectory(IConfiguration configuration, ILogger<LdapOrganizationalDirectory> logger) : IOrganizationalDirectory
{
    private bool Enabled => configuration.GetValue("Ldap:Enabled", false);
    private string Host => configuration["Ldap:Host"] ?? "";
    private int Port => configuration.GetValue("Ldap:Port", configuration.GetValue("Ldap:UseSsl", false) ? 636 : 389);
    private string UserBaseDn => configuration["Ldap:UserBaseDn"] ?? "";
    private string UserFilter => string.IsNullOrWhiteSpace(configuration["Ldap:UserFilter"]) ? "(uid={0})" : configuration["Ldap:UserFilter"]!;
    public bool IsConfigured => Enabled && Host.Length > 0 && UserBaseDn.Length > 0;

    public async Task<OrganizationalAuthResult> LookupAsync(string username, CancellationToken ct = default)
    {
        if (!IsConfigured) return new OrganizationalAuthResult(OrganizationalAuthStatus.NotConfigured);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(configuration.GetValue("Ldap:TimeoutSeconds", 10)));
            var token = timeout.Token;
            await using var connection = await OpenAsync(token);
            var bindCode = await BindAsync(connection.Stream, configuration["Ldap:BindDn"] ?? "", configuration["Ldap:BindPassword"] ?? "", token);
            if (bindCode != 0) return new OrganizationalAuthResult(OrganizationalAuthStatus.NotConfigured);
            var entry = await SearchAsync(connection.Stream, username, token);
            if (entry is null) return new OrganizationalAuthResult(OrganizationalAuthStatus.NotFound);
            return new OrganizationalAuthResult(OrganizationalAuthStatus.Authenticated, ToUser(username, entry));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("LDAP lookup timed out for {Username}", username);
            return new OrganizationalAuthResult(OrganizationalAuthStatus.Unavailable);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "LDAP lookup failed for {Username}", username);
            return new OrganizationalAuthResult(OrganizationalAuthStatus.Unavailable);
        }
    }

    public async Task<OrganizationalAuthResult> AuthenticateAsync(string username, string password, CancellationToken ct = default)
    {
        if (!IsConfigured) return new OrganizationalAuthResult(OrganizationalAuthStatus.NotConfigured);
        if (string.IsNullOrEmpty(password)) return new OrganizationalAuthResult(OrganizationalAuthStatus.InvalidCredentials);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(configuration.GetValue("Ldap:TimeoutSeconds", 10)));
            var token = timeout.Token;
            await using var service = await OpenAsync(token);
            var serviceBind = await BindAsync(service.Stream, configuration["Ldap:BindDn"] ?? "", configuration["Ldap:BindPassword"] ?? "", token);
            if (serviceBind != 0) return new OrganizationalAuthResult(OrganizationalAuthStatus.Unavailable);
            var entry = await SearchAsync(service.Stream, username, token);
            if (entry is null) return new OrganizationalAuthResult(OrganizationalAuthStatus.NotFound);
            var user = ToUser(username, entry);
            if (!user.IsActive) return new OrganizationalAuthResult(OrganizationalAuthStatus.Disabled, user);
            if (user.ExpiresAtUtc is not null && user.ExpiresAtUtc <= DateTime.UtcNow) return new OrganizationalAuthResult(OrganizationalAuthStatus.Expired, user);
            await using var userConnection = await OpenAsync(token);
            var bindCode = await BindAsync(userConnection.Stream, entry.Dn, password, token);
            return bindCode == 0
                ? new OrganizationalAuthResult(OrganizationalAuthStatus.Authenticated, user)
                : new OrganizationalAuthResult(OrganizationalAuthStatus.InvalidCredentials);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("LDAP authentication timed out for {Username}", username);
            return new OrganizationalAuthResult(OrganizationalAuthStatus.Unavailable);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "LDAP authentication failed for {Username}", username);
            return new OrganizationalAuthResult(OrganizationalAuthStatus.Unavailable);
        }
    }

    private OrganizationalDirectoryUser ToUser(string username, LdapEntry entry)
    {
        var displayAttr = configuration["Ldap:DisplayNameAttribute"] ?? "displayName";
        var display = entry.Attributes.GetValueOrDefault(displayAttr) ?? entry.Attributes.GetValueOrDefault("cn") ?? username;
        var active = true;
        if (entry.Attributes.TryGetValue("userAccountControl", out var uac) && int.TryParse(uac, out var flags)) active = (flags & 2) == 0;
        DateTime? expires = null;
        if (entry.Attributes.TryGetValue("accountExpires", out var expiresText) && long.TryParse(expiresText, out var fileTime) && fileTime > 0 && fileTime < long.MaxValue)
        {
            try { expires = DateTime.FromFileTimeUtc(fileTime); } catch (ArgumentOutOfRangeException) { /* ignore malformed directory value */ }
        }
        return new OrganizationalDirectoryUser(username, display, active, expires);
    }

    private async Task<LdapEntry?> SearchAsync(Stream stream, string username, CancellationToken ct)
    {
        var filter = BuildFilter(username);
        var attributes = new[] { "uid", "sAMAccountName", "cn", "displayName", "userAccountControl", "accountExpires", "mail", "userPrincipalName" };
        var body = Concat(Octet(UserBaseDn), new byte[] { 0x0A, 0x01, 0x02, 0x0A, 0x01, 0x00, 0x02, 0x01, 0x00, 0x02, 0x01, 0x0A, 0x01, 0x01, 0x00 }, filter,
            Tlv(0x30, Concat(attributes.Select(Octet).ToArray())));
        var message = Tlv(0x30, Concat(Integer(1), Tlv(0x63, body)));
        await stream.WriteAsync(message, ct);
        await stream.FlushAsync(ct);
        while (true)
        {
            var (tag, content) = await ReadFrameAsync(stream, ct);
            if (tag != 0x30) throw new IOException("Unexpected LDAP response");
            var (_, _, afterId) = ReadTlv(content, 0);
            var (opTag, op, _) = ReadTlv(content, afterId);
            if (opTag == 0x65) return null;
            if (opTag == 0x64)
            {
                var entry = ParseSearchEntry(op);
                if (entry is not null) return entry;
            }
            if (opTag == 0x61) return null;
        }
    }

    private byte[] BuildFilter(string username)
    {
        var escaped = EscapeFilter(username);
        var pattern = UserFilter;
        var start = pattern.IndexOf('(');
        var end = pattern.LastIndexOf(')');
        if (start >= 0 && end > start) pattern = pattern[(start + 1)..end];
        var eq = pattern.IndexOf('=');
        if (eq <= 0 || eq == pattern.Length - 1) pattern = "uid={0}";
        eq = pattern.IndexOf('=');
        var attr = pattern[..eq].Trim();
        var value = pattern[(eq + 1)..].Replace("{0}", escaped, StringComparison.Ordinal);
        if (value.StartsWith('*') || value.EndsWith('*') || value.Contains('(') || value.Contains(')')) return Tlv(0xA3, Concat(Octet(attr), Octet(value.Trim('*'))));
        return Tlv(0xA3, Concat(Octet(attr), Octet(value)));
    }

    private static string EscapeFilter(string value)
    {
        var sb = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(value))
        {
            if (b is (byte)'\\' or (byte)'*' or (byte)'(' or (byte)')' or 0) sb.Append('\\').Append(b.ToString("x2"));
            else sb.Append((char)b);
        }
        return sb.ToString();
    }

    private sealed record LdapEntry(string Dn, Dictionary<string, string> Attributes);

    private static LdapEntry? ParseSearchEntry(byte[] content)
    {
        var (dnTag, dnBytes, pos) = ReadTlv(content, 0);
        if (dnTag != 0x04) return null;
        var dn = Encoding.UTF8.GetString(dnBytes);
        var (attrsTag, attrsBytes, _) = ReadTlv(content, pos);
        if (attrsTag != 0x30) return new LdapEntry(dn, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var p = 0;
        while (p < attrsBytes.Length)
        {
            var (tag, part, next) = ReadTlv(attrsBytes, p);
            p = next;
            if (tag != 0x30) continue;
            var (nameTag, nameBytes, nameNext) = ReadTlv(part, 0);
            if (nameTag != 0x04) continue;
            var (valuesTag, valuesBytes, _) = ReadTlv(part, nameNext);
            if (valuesTag != 0x31) continue;
            var (firstTag, firstValue, _) = ReadTlv(valuesBytes, 0);
            if (firstTag == 0x04) map[Encoding.UTF8.GetString(nameBytes)] = Encoding.UTF8.GetString(firstValue);
        }
        return new LdapEntry(dn, map);
    }

    private sealed class LdapConnection(TcpClient client, Stream stream) : IAsyncDisposable
    {
        public Stream Stream { get; } = stream;
        public ValueTask DisposeAsync() { stream.Dispose(); client.Dispose(); return ValueTask.CompletedTask; }
    }

    private async Task<LdapConnection> OpenAsync(CancellationToken ct)
    {
        var client = new TcpClient { NoDelay = true };
        try
        {
            await client.ConnectAsync(Host, Port, ct);
            Stream stream = client.GetStream();
            if (configuration.GetValue("Ldap:UseSsl", false))
            {
                var ssl = new SslStream(stream, false, (_, _, _, errors) =>
                    configuration.GetValue("Ldap:IgnoreCertificateErrors", false) || errors == SslPolicyErrors.None);
                await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = Host }, ct);
                stream = ssl;
            }
            return new LdapConnection(client, stream);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static async Task<int> BindAsync(Stream stream, string dn, string password, CancellationToken ct)
    {
        var bind = Tlv(0x60, Concat(Integer(3), Octet(dn), Tlv(0x80, Encoding.UTF8.GetBytes(password))));
        var message = Tlv(0x30, Concat(Integer(1), bind));
        await stream.WriteAsync(message, ct);
        await stream.FlushAsync(ct);
        var (tag, content) = await ReadFrameAsync(stream, ct);
        if (tag != 0x30) throw new IOException("Unexpected LDAP bind response");
        var (_, _, afterId) = ReadTlv(content, 0);
        var (opTag, op, _) = ReadTlv(content, afterId);
        if (opTag != 0x61) throw new IOException("Unexpected LDAP bind response tag");
        var (resultTag, resultBytes, _) = ReadTlv(op, 0);
        if (resultTag != 0x0A || resultBytes.Length == 0) return -1;
        return (sbyte)resultBytes[0];
    }

    private static byte[] Integer(int value)
    {
        if (value == 0) return new byte[] { 0x02, 0x01, 0x00 };
        var bytes = BitConverter.GetBytes(value);
        if (BitConverter.IsLittleEndian) Array.Reverse(bytes);
        var start = 0;
        while (start < bytes.Length - 1 && ((bytes[start] == 0x00 && (bytes[start + 1] & 0x80) == 0) || (bytes[start] == 0xFF && (bytes[start + 1] & 0x80) != 0))) start++;
        return Tlv(0x02, bytes[start..]);
    }

    private static byte[] Octet(string value) => Tlv(0x04, Encoding.UTF8.GetBytes(value));

    private static byte[] Tlv(byte tag, byte[] content)
    {
        var len = EncodeLength(content.Length);
        var result = new byte[1 + len.Length + content.Length];
        result[0] = tag;
        len.CopyTo(result, 1);
        content.CopyTo(result, 1 + len.Length);
        return result;
    }

    private static byte[] EncodeLength(int length)
    {
        if (length < 128) return new[] { (byte)length };
        var bytes = new List<byte>();
        var n = length;
        while (n > 0) { bytes.Insert(0, (byte)(n & 0xFF)); n >>= 8; }
        bytes.Insert(0, (byte)(0x80 | (byte)bytes.Count));
        return bytes.ToArray();
    }

    private static byte[] Concat(params byte[][] parts)
    {
        var total = parts.Sum(p => p.Length);
        var result = new byte[total];
        var offset = 0;
        foreach (var part in parts) { part.CopyTo(result, offset); offset += part.Length; }
        return result;
    }

    private static (byte Tag, byte[] Content, int NextOffset) ReadTlv(byte[] data, int offset)
    {
        if (offset >= data.Length) throw new IOException("Truncated BER value");
        var tag = data[offset++];
        int length = data[offset++];
        if ((length & 0x80) != 0)
        {
            var count = length & 0x7F;
            if (count == 0 || count > 4) throw new IOException("Unsupported BER length");
            var len = 0;
            for (var i = 0; i < count; i++) len = (len << 8) | data[offset++];
            length = len;
        }
        if (offset + length > data.Length) throw new IOException("Truncated BER content");
        return (tag, data[offset..(offset + length)], offset + length);
    }

    private static async Task<(byte Tag, byte[] Content)> ReadFrameAsync(Stream stream, CancellationToken ct)
    {
        var first = new byte[2];
        await ReadExactAsync(stream, first, ct);
        var tag = first[0];
        var length = (int)first[1];
        if ((length & 0x80) != 0)
        {
            var count = length & 0x7F;
            if (count == 0 || count > 4) throw new IOException("Unsupported BER length");
            var lenBytes = new byte[count];
            await ReadExactAsync(stream, lenBytes, ct);
            length = 0;
            foreach (var b in lenBytes) length = (length << 8) | b;
        }
        var content = new byte[length];
        await ReadExactAsync(stream, content, ct);
        return (tag, content);
    }

    private static async Task ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset), ct);
            if (read == 0) throw new EndOfStreamException("LDAP connection closed");
            offset += read;
        }
    }
}
