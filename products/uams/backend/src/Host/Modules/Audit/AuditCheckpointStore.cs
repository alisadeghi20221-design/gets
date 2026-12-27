using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Uams.Host.Common;

namespace Uams.Host.Modules.Audit;

public sealed record AuditCheckpoint(string Ledger, long LastId, string LastHash, DateTime UpdatedAtUtc, string Hmac);

public sealed class AuditCheckpointStore
{
    private readonly string _directory;
    private readonly byte[] _key;

    public AuditCheckpointStore(IConfiguration configuration, IHostEnvironment environment)
    {
        _directory = configuration["Audit:CheckpointDirectory"] is { Length: > 0 } configured
            ? Path.GetFullPath(configured)
            : Path.Combine(environment.ContentRootPath, "App_Data", "checkpoints");
        Directory.CreateDirectory(_directory);
        var configuredKey = configuration["Audit:CheckpointHmacKey"];
        if (!string.IsNullOrWhiteSpace(configuredKey))
        {
            _key = Encoding.UTF8.GetBytes(configuredKey);
        }
        else
        {
            var keyPath = Path.Combine(_directory, ".hmac.key");
            if (!File.Exists(keyPath))
            {
                File.WriteAllText(keyPath, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(keyPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
            _key = Convert.FromBase64String(File.ReadAllText(keyPath).Trim());
        }
    }

    private string PathFor(string ledger) => Path.Combine(_directory, ledger + ".checkpoint.json");

    public void Write(string ledger, long lastId, string lastHash, DateTime updatedAtUtc)
    {
        var body = $"{ledger}|{lastId}|{lastHash}|{updatedAtUtc:O}";
        var checkpoint = new AuditCheckpoint(ledger, lastId, lastHash, updatedAtUtc, SecurityHashing.Hmac(body, Convert.ToBase64String(_key)));
        var target = PathFor(ledger);
        var temp = target + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(checkpoint));
        File.Move(temp, target, overwrite: true);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    public (AuditCheckpoint? Checkpoint, bool IntegrityOk) Read(string ledger)
    {
        var path = PathFor(ledger);
        if (!File.Exists(path)) return (null, false);
        try
        {
            var checkpoint = JsonSerializer.Deserialize<AuditCheckpoint>(File.ReadAllText(path));
            if (checkpoint is null) return (null, false);
            var body = $"{checkpoint.Ledger}|{checkpoint.LastId}|{checkpoint.LastHash}|{checkpoint.UpdatedAtUtc:O}";
            var expected = SecurityHashing.Hmac(body, Convert.ToBase64String(_key));
            return (checkpoint, checkpoint.Ledger == ledger && SecurityHashing.FixedEquals(expected, checkpoint.Hmac));
        }
        catch (Exception)
        {
            return (null, false);
        }
    }
}
