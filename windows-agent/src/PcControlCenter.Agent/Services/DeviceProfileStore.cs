using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Actions;

namespace PcControlCenter.Agent.Services;

/// <summary>Who left a profile and when (no content: safe to list).</summary>
public sealed record DeviceProfileInfo(string DeviceId, string DeviceName, DateTimeOffset UpdatedAt);

/// <summary>
/// "Passa le impostazioni a un nuovo dispositivo": each paired phone/tablet leaves here a copy of its own settings
/// (dashboard, buttons, voice, app-side keys). A device paired later downloads the most recent copy of another device
/// and applies it. The copy may hold API keys, so it is stored encrypted (DPAPI, current Windows user), one file per
/// device, travels only on the pinned TLS channel of a paired device and is never written to logs.
/// Unpairing a device deletes its copy.
/// </summary>
public sealed class DeviceProfileStore
{
    /// <summary>Largest accepted profile (the request body limit is 1 MB).</summary>
    public const int MaxBytes = 900 * 1024;

    private readonly string _dir;
    private readonly string _indexPath;
    private readonly object _lock = new();
    private readonly TimeProvider _time;
    private List<DeviceProfileInfo> _index;

    public DeviceProfileStore(string dataDirectory, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _dir = Path.Combine(dataDirectory, "profiles");
        _indexPath = Path.Combine(_dir, "index.json");
        _index = File.Exists(_indexPath)
            ? (JsonSerializer.Deserialize<List<DeviceProfileInfo>>(File.ReadAllText(_indexPath), JsonOptions.Default) ?? new())
            : new();
    }

    /// <summary>Stores <paramref name="profile"/> as the current copy of <paramref name="device"/>.</summary>
    public DeviceProfileInfo Save(PairedDevice device, JsonObject profile)
    {
        var bytes = Encoding.UTF8.GetBytes(profile.ToJsonString());
        if (bytes.Length > MaxBytes) throw new ArgumentException("Profile too large");
        lock (_lock)
        {
            Directory.CreateDirectory(_dir);
            var info = new DeviceProfileInfo(device.Id, device.Name, _time.GetUtcNow());
            SecretProtector.WriteProtected(PathOf(device.Id), bytes);
            _index = _index.Where(p => p.DeviceId != device.Id).Append(info).ToList();
            SaveIndex();
            return info;
        }
    }

    /// <summary>The most recent copy left by a device other than <paramref name="exceptDeviceId"/>, or null.</summary>
    public (DeviceProfileInfo Info, JsonObject Profile)? Latest(string exceptDeviceId, Func<string, bool>? stillPaired = null)
    {
        lock (_lock)
        {
            foreach (var info in _index.Where(p => p.DeviceId != exceptDeviceId && (stillPaired?.Invoke(p.DeviceId) ?? true)).OrderByDescending(p => p.UpdatedAt))
            {
                var path = PathOf(info.DeviceId);
                if (!File.Exists(path)) continue;
                try
                {
                    if (JsonNode.Parse(SecretProtector.ReadProtected(path)) is JsonObject profile) return (info, profile);
                }
                catch (Exception ex) when (ex is JsonException or System.Security.Cryptography.CryptographicException or IOException)
                {
                    // unreadable copy (other Windows user, damaged file): try the next device
                }
            }
            return null;
        }
    }

    public IReadOnlyList<DeviceProfileInfo> List() { lock (_lock) return _index.OrderByDescending(p => p.UpdatedAt).ToList(); }

    /// <summary>Deletes the copy of an unpaired device.</summary>
    public void Remove(string deviceId)
    {
        lock (_lock)
        {
            var path = PathOf(deviceId);
            if (File.Exists(path)) File.Delete(path);
            if (_index.RemoveAll(p => p.DeviceId == deviceId) > 0) SaveIndex();
        }
    }

    private string PathOf(string deviceId) =>
        Path.Combine(_dir, new string(deviceId.Where(char.IsLetterOrDigit).Take(40).ToArray()) + ".bin");

    private void SaveIndex() => File.WriteAllText(_indexPath, JsonSerializer.Serialize(_index, JsonOptions.Indented));
}
