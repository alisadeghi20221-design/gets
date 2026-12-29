using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Uams.Host.Modules.Integration;

public sealed record NatsMessage(string Subject, string? ReplyTo, byte[] Data);

/// <summary>Small NATS core client (text protocol) for publishing integration events and serving user-group RPC.</summary>
public sealed class NatsBus(IConfiguration configuration, ILogger<NatsBus> logger)
{
    public bool Enabled => configuration.GetValue("MessageBus:Enabled", false);
    public string Prefix => (configuration["MessageBus:SubjectPrefix"] ?? "uams").Trim('.');

    public string SubjectForEvent(string type) => type switch
    {
        "SessionRevoked" => $"{Prefix}.session.revoked",
        "WorkspaceRequested" => $"{Prefix}.workspace.requested",
        _ => $"{Prefix}.events.{type.ToLowerInvariant()}"
    };

    public async Task PublishAsync(string subject, string json, CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct);
        await SendAsync(connection.Stream, $"PUB {subject} {Encoding.UTF8.GetByteCount(json)}\r\n{json}\r\nPING\r\n", ct);
        await WaitForPongAsync(connection.Stream, ct);
    }

    public async Task<string?> RequestAsync(string subject, string json, TimeSpan timeout, CancellationToken ct = default)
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
            var size = int.Parse(parts[^1]);
            var bytes = await ReadExactAsync(connection.Stream, size, token);
            await ReadExactAsync(connection.Stream, 2, token);
            return Encoding.UTF8.GetString(bytes);
        }
        return null;
    }

    public async Task SubscribeAsync(string subject, Func<NatsMessage, CancellationToken, Task> handler, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct);
        await SendAsync(connection.Stream, $"SUB {subject} 1\r\nPING\r\n", ct);
        await WaitForPongAsync(connection.Stream, ct);
        while (!ct.IsCancellationRequested)
        {
            var line = await ReadLineAsync(connection.Stream, ct);
            if (line is null) return;
            if (line == "PING") { await SendAsync(connection.Stream, "PONG\r\n", ct); continue; }
            if (line.StartsWith("-ERR", StringComparison.Ordinal)) throw new IOException(line);
            if (!line.StartsWith("MSG ", StringComparison.Ordinal)) continue;
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 4) continue;
            var size = int.Parse(parts[^1]);
            var reply = parts.Length == 5 ? parts[3] : null;
            var bytes = await ReadExactAsync(connection.Stream, size, ct);
            await ReadExactAsync(connection.Stream, 2, ct);
            try { await handler(new NatsMessage(parts[1], reply, bytes), ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "NATS handler failed for {Subject}", parts[1]); }
        }
    }

    private sealed class Connection(TcpClient client, Stream stream) : IAsyncDisposable
    {
        public Stream Stream { get; } = stream;
        public ValueTask DisposeAsync()
        {
            stream.Dispose();
            client.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    private async Task<Connection> OpenAsync(CancellationToken ct)
    {
        var raw = configuration["MessageBus:Url"] ?? "nats://localhost:4222";
        var uri = new Uri(raw);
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
                ["verbose"] = false, ["pedantic"] = false, ["tls_required"] = useTls, ["name"] = "uams",
                ["lang"] = "csharp", ["version"] = "1.0", ["protocol"] = 1
            };
            var token = configuration["MessageBus:Token"];
            var user = configuration["MessageBus:User"] ?? (string.IsNullOrEmpty(uri.UserInfo) ? null : Uri.UnescapeDataString(uri.UserInfo.Split(':')[0]));
            var pass = configuration["MessageBus:Password"] ?? (uri.UserInfo.Contains(':') ? Uri.UnescapeDataString(uri.UserInfo.Split(':', 2)[1]) : null);
            if (!string.IsNullOrWhiteSpace(token)) connect["auth_token"] = token;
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
        var bytes = Encoding.UTF8.GetBytes(text);
        await stream.WriteAsync(bytes, ct);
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
            if (buffer.Count > 65536) throw new IOException("NATS protocol line too long");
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
            if (read == 0) throw new EndOfStreamException("NATS connection closed mid-frame");
            offset += read;
        }
        return result;
    }
}
