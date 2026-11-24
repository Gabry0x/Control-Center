using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PcControlCenter.Core.Actions;

namespace PcControlCenter.Agent.Services;

public sealed record PairedDevice(string Id, string Name, string TokenHash, DateTimeOffset PairedAt, DateTimeOffset? LastSeen);

/// <summary>
/// Pairing with one-time 6-digit codes and per-device bearer tokens. Only SHA-256 hashes of tokens are stored.
/// </summary>
public sealed class DeviceRegistry
{
    private readonly string _path;
    private readonly object _lock = new();
    private readonly TimeProvider _time;
    private List<PairedDevice> _devices;
    private (string Code, DateTimeOffset Expires)? _code;
    private int _failedAttempts;
    private DateTimeOffset _lockedUntil = DateTimeOffset.MinValue;

    public const int MaxFailedAttempts = 5;
    public event Action<string>? PairingCodeChanged;

    public DeviceRegistry(string dataDirectory, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _path = Path.Combine(dataDirectory, "devices.json");
        _devices = File.Exists(_path) ? JsonSerializer.Deserialize<List<PairedDevice>>(File.ReadAllText(_path), JsonOptions.Default) ?? new() : new();
    }

    public string CurrentPairingCode()
    {
        lock (_lock)
        {
            if (_code is { } c && c.Expires > _time.GetUtcNow()) return c.Code;
            return NewCode();
        }
    }

    private string NewCode()
    {
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        _code = (code, _time.GetUtcNow().AddMinutes(10));
        _failedAttempts = 0;
        PairingCodeChanged?.Invoke(code);
        return code;
    }

    /// <summary>Returns a new token, or null if the code is wrong/expired. Too many failures rotate the code.</summary>
    public (PairedDevice Device, string Token)? Pair(string code, string deviceName)
    {
        lock (_lock)
        {
            if (_time.GetUtcNow() < _lockedUntil) return null;
            if (_code is not { } current || current.Expires < _time.GetUtcNow()) { NewCode(); return null; }
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(code.PadRight(6)), Encoding.ASCII.GetBytes(current.Code)))
            {
                if (++_failedAttempts >= MaxFailedAttempts)
                {
                    _lockedUntil = _time.GetUtcNow().AddMinutes(1); // slow down brute force, then rotate the code
                    NewCode();
                }
                return null;
            }
            var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            var device = new PairedDevice(Guid.NewGuid().ToString("N")[..12], Sanitize(deviceName), Hash(token), _time.GetUtcNow(), null);
            _devices.Add(device);
            Save();
            NewCode(); // codes are single use
            return (device, token);
        }
    }

    public PairedDevice? Authenticate(string? token)
    {
        if (string.IsNullOrEmpty(token)) return null;
        var hash = Hash(token);
        lock (_lock)
        {
            var idx = _devices.FindIndex(d => CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(d.TokenHash), Encoding.ASCII.GetBytes(hash)));
            if (idx < 0) return null;
            _devices[idx] = _devices[idx] with { LastSeen = _time.GetUtcNow() };
            return _devices[idx];
        }
    }

    public IReadOnlyList<PairedDevice> List() { lock (_lock) return _devices.ToList(); }

    public bool Revoke(string id)
    {
        lock (_lock)
        {
            var removed = _devices.RemoveAll(d => d.Id == id) > 0;
            if (removed) Save();
            return removed;
        }
    }

    private void Save() => File.WriteAllText(_path, JsonSerializer.Serialize(_devices, JsonOptions.Indented));
    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    private static string Sanitize(string name) => new string((name ?? "device").Where(c => !char.IsControl(c)).Take(60).ToArray()) is { Length: > 0 } s ? s : "device";
}
