using System.Text.Json;
using PcControlCenter.Plugins.SmartHome;

namespace PcControlCenter.Agent.Services;

/// <summary>
/// Smart-home secrets (TP-Link account, Tuya keys) in one file encrypted with DPAPI for the current Windows user
/// (<see cref="SecretProtector"/>). Read once, rewritten on each change.
/// </summary>
public sealed class ProtectedSecretVault : ISecretVault
{
    private readonly string _path;
    private readonly Dictionary<string, string> _values;
    private readonly object _lock = new();

    public ProtectedSecretVault(string path)
    {
        _path = path;
        _values = new Dictionary<string, string>();
        try
        {
            if (File.Exists(path))
                _values = JsonSerializer.Deserialize<Dictionary<string, string>>(SecretProtector.ReadProtected(path)) ?? new();
        }
        catch (Exception ex) when (ex is JsonException or System.Security.Cryptography.CryptographicException or IOException)
        {
            // Unreadable (e.g. copied from another Windows user): start empty; the user re-enters the accounts.
            _values = new Dictionary<string, string>();
        }
    }

    public string? Get(string key) { lock (_lock) return _values.GetValueOrDefault(key); }

    public void Set(string key, string? value)
    {
        lock (_lock)
        {
            if (value is null) { if (!_values.Remove(key)) return; }
            else if (_values.TryGetValue(key, out var old) && old == value) return;
            else _values[key] = value;
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            SecretProtector.WriteProtected(_path, JsonSerializer.SerializeToUtf8Bytes(_values));
        }
    }
}
