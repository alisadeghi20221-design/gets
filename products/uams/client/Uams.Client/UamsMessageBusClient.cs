using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace Uams.Client;

public sealed record UamsBusOptions(string Url, string? User = null, string? Password = null, string? Token = null, string SubjectPrefix = "uams");
public sealed record UamsUserGroupsRpcResponse(bool Success, Guid? UserId, string? Username, List<UamsGroupInfo>? Groups, string? Error);
public sealed record UamsSessionRevokedEvent(Guid EventId, Guid SessionId, Guid UserId, Guid SubsystemId, string Reason, DateTime OccurredAtUtc);

/// <summary>NATS core client for UAMS user-groups RPC and session-revoked events. No external client library is required.</summary>
public sealed class UamsMessageBusClient(UamsBusOptions options)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private string Prefix => options.SubjectPrefix.Trim('.');

    public async Task<UamsUserGroupsRpcResponse> GetUserGroupsAsync(Guid? userId = null, string? username = null, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        if (userId is null && string.IsNullOrWhiteSpace(username)) throw new ArgumentException("userId or username is required.");
        var subject = Prefix + ".rpc.user-groups";
        var payload = JsonSerializer.Serialize(new { userId = userId?.ToString(), username }, JsonOptions);
        var reply = await RequestAsync(subject, payload, timeout ?? TimeSpan.FromSeconds(10), ct);
        if (reply is null) return new UamsUserGroupsRpcResponse(false, userId, username, null, "timeout");
        return JsonSerializer.Deserialize<UamsUserGroupsRpcResponse>(reply, JsonOptions)
               ?? new UamsUserGroupsRpcResponse(false, userId, username, null, "invalid_response");
    }

    public async IAsyncEnumerable<UamsSessionRevokedEvent> WatchSessionRevokedAsync([EnumeratorCancellation] CancellationToken ct = default)
    {
        var subject = Prefix + ".session.revoked";
        await using var connection = await OpenAsync(ct);
        await SendAsync(connection.Stream, $"SUB {subject} 1\r\nPING\r\n", ct);
        await WaitForPongAsync(connection.Stream, ct);
        while (!ct.IsCancellationRequested)
        {
            var line = await ReadLineAsync(connection.Stream, ct);
            if (line is null) yield break;
            if (line == "PING") { await SendAsync(connection.Stream, "PONG\r\n", ct); continue; }
            if (line.StartsWith("-ERR", StringComparison.Ordinal)) throw new IOException(line);
            if (!line.StartsWith("MSG ", StringComparison.Ordinal)) continue;
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 4) continue;
            var bytes = await ReadExactAsync(connection.Stream, int.Parse(parts[^1]), ct);
            await ReadExactAsync(connection.Stream, 2, ct);
            UamsSessionRevokedEvent? evt = null;
            try
            {
                using var doc = JsonDocument.Parse(bytes);
                var root = doc.RootElement;
                if (root.TryGetProperty("type", out var typeEl) && !string.Equals(typeEl.GetString(), "SessionRevoked", StringComparison.OrdinalIgnoreCase)) continue;
                var payload = root.TryGetProperty("payload", out var p) ? p : root;
                if (!Guid.TryParse(payload.GetProperty("sessionId").GetString(), out var sessionId)) continue;
                if (!Guid.TryParse(payload.GetProperty("userId").GetString(), out var userId)) continue;
                if (!Guid.TryParse(payload.GetProperty("subsystemId").GetString(), out var subsystemId)) continue;
                var reason = payload.TryGetProperty("reason", out var r) ? r.GetString() ?? "" : "";
                var occurred = payload.TryGetProperty("occurredAtUtc", out var o) && o.TryGetDateTime(out var dt) ? dt : DateTime.UtcNow;
                var eventId = root.TryGetProperty("eventId", out var e) && Guid.TryParse(e.GetString(), out var eid) ? eid : Guid.Empty;
                evt = new UamsSessionRevokedEvent(eventId, sessionId, userId, subsystemId, reason, occurred);
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { /* ignore malformed event */ }
            if (evt is not null) yield return evt;
        }
    }

    private async Task<string?> RequestAsync(string subject, string json, TimeSpan timeout, CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        var token = timeoutCts.Token;
        var inbox = "_INBOX." + Guid.NewGuid().ToString("N");
        await using var connection = await OpenAsync(token);
        await SendAsync(connection.Stream, $"SUB {inbox} 1\r\nPING\r\n", token);
        await WaitForPongAsync(connection.Stream, token);
        await SendAsync(connection.Stream, $"PUB {subject} {inbox} {Encoding.UTF8.GetByteCount(json)}\r\n{json}\r\n", token);
        while (!token.IsCancellationRequested)
        {
            var line = await ReadLineAsync(connection.Stream, token);
            if (line is null) return null;
            if (line == "PING") { await SendAsync(connection.Stream, "PONG\r\n", token); continue; }
            if (line.StartsWith("-ERR", StringComparison.Ordinal)) throw new IOException(line);
            if (!line.StartsWith("MSG ", StringComparison.Ordinal)) continue;
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 4) continue;
            var bytes = await ReadExactAsync(connection.Stream, int.Parse(parts[^1]), token);
            await ReadExactAsync(connection.Stream, 2, token);
            return Encoding.UTF8.GetString(bytes);
        }
        return null;
    }

    private sealed class Connection(TcpClient client, Stream stream) : IAsyncDisposable
    {
        public TcpClient Client { get; } = client;
        public Stream Stream { get; } = stream;
        public ValueTask DisposeAsync() { Stream.Dispose(); Client.Dispose(); return ValueTask.CompletedTask; }
    }

    private async Task<Connection> OpenAsync(CancellationToken ct)
    {
        var uri = new Uri(options.Url);
        var useTls = uri.Scheme is "tls" or "nats+tls";
        var client = new TcpClient { NoDelay = true };
        try
        {
            await client.ConnectAsync(uri.Host, uri.Port <= 0 ? 4222 : uri.Port, ct);
            Stream stream = client.GetStream();
            if (useTls)
            {
                var ssl = new SslStream(stream, false);
                await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = uri.Host }, ct);
                stream = ssl;
            }
            var info = await ReadLineAsync(stream, ct);
            if (info is null || !info.StartsWith("INFO ", StringComparison.Ordinal)) throw new IOException("NATS server did not send INFO");
            var connect = new Dictionary<string, object?>
            {
                ["verbose"] = false, ["pedantic"] = false, ["tls_required"] = useTls, ["name"] = "uams-client",
                ["lang"] = "csharp", ["version"] = "1.0", ["protocol"] = 1
            };
            var user = options.User ?? (string.IsNullOrEmpty(uri.UserInfo) ? null : Uri.UnescapeDataString(uri.UserInfo.Split(':')[0]));
            var pass = options.Password ?? (uri.UserInfo.Contains(':') ? Uri.UnescapeDataString(uri.UserInfo.Split(':', 2)[1]) : null);
            if (!string.IsNullOrWhiteSpace(options.Token)) connect["auth_token"] = options.Token;
            else if (!string.IsNullOrWhiteSpace(user)) { connect["user"] = user; connect["pass"] = pass ?? ""; }
            await SendAsync(stream, "CONNECT " + JsonSerializer.Serialize(connect) + "\r\nPING\r\n", ct);
            await WaitForPongAsync(stream, ct);
            return new Connection(client, stream);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static async Task WaitForPongAsync(Stream stream, CancellationToken ct)
    {
        while (true)
        {
            var line = await ReadLineAsync(stream, ct) ?? throw new IOException("NATS connection closed");
            if (line == "PONG") return;
            if (line == "PING") await SendAsync(stream, "PONG\r\n", ct);
            else if (line.StartsWith("-ERR", StringComparison.Ordinal)) throw new IOException(line);
        }
    }

    private static async Task SendAsync(Stream stream, string text, CancellationToken ct)
    {
        await stream.WriteAsync(Encoding.UTF8.GetBytes(text), ct);
        await stream.FlushAsync(ct);
    }

    private static async Task<string?> ReadLineAsync(Stream stream, CancellationToken ct)
    {
        var buffer = new List<byte>(128);
        var one = new byte[1];
        while (true)
        {
            var read = await stream.ReadAsync(one.AsMemory(0, 1), ct);
            if (read == 0) return null;
            if (one[0] == (byte)'\n') break;
            if (one[0] != (byte)'\r') buffer.Add(one[0]);
            if (buffer.Count > 65536) throw new IOException("NATS line too long");
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static async Task<byte[]> ReadExactAsync(Stream stream, int count, CancellationToken ct)
    {
        var result = new byte[count];
        var offset = 0;
        while (offset < count)
        {
            var read = await stream.ReadAsync(result.AsMemory(offset, count - offset), ct);
            if (read == 0) throw new EndOfStreamException("NATS connection closed");
            offset += read;
        }
        return result;
    }
}
