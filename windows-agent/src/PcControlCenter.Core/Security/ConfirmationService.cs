using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using PcControlCenter.Core.Actions;

namespace PcControlCenter.Core.Security;

/// <summary>Issues one-time confirmation tokens bound to the exact action (type + parameters).</summary>
public sealed class ConfirmationService
{
    private readonly ConcurrentDictionary<string, (string Fingerprint, DateTimeOffset Expires)> _pending = new();
    private readonly TimeProvider _time;
    public TimeSpan Lifetime { get; init; } = TimeSpan.FromMinutes(2);

    public ConfirmationService(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    public static string Fingerprint(ActionDefinition action)
    {
        var canonical = action.Type + "\n" + action.Parameters.ToJsonString();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    public string Issue(ActionDefinition action)
    {
        Cleanup();
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        _pending[token] = (Fingerprint(action), _time.GetUtcNow() + Lifetime);
        return token;
    }

    /// <summary>Consumes the token. Returns true only if it exists, is unexpired and matches the same action.</summary>
    public bool TryConsume(string? token, ActionDefinition action)
    {
        if (string.IsNullOrEmpty(token) || !_pending.TryRemove(token, out var entry)) return false;
        return entry.Expires >= _time.GetUtcNow() && CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(entry.Fingerprint), Encoding.ASCII.GetBytes(Fingerprint(action)));
    }

    private void Cleanup()
    {
        var now = _time.GetUtcNow();
        foreach (var kv in _pending) if (kv.Value.Expires < now) _pending.TryRemove(kv.Key, out _);
    }
}
