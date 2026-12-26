using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Actions;

namespace PcControlCenter.Agent.Services;

/// <summary>
/// One-time code for "copy my settings and accesses to the server". Made only from the PC's tray icon, so a paired
/// phone, which can never read the keys, cannot obtain them: it takes somebody in front of the PC.
/// </summary>
public sealed class TransferCodes(TimeProvider? time = null)
{
    private static readonly TimeSpan Life = TimeSpan.FromMinutes(10);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly object _lock = new();
    private (string Code, DateTimeOffset Until)? _code;
    private int _wrong;
    private (string Device, DateTimeOffset Until)? _taken;

    public string New()
    {
        lock (_lock)
        {
            var code = RandomNumberGenerator.GetInt32(0, 100_000_000).ToString("D8");
            _code = (code, _time.GetUtcNow() + Life);
            _wrong = 0;
            return code;
        }
    }

    /// <summary>Uses the code up; five wrong tries cancel it.</summary>
    public bool Take(string code, string deviceId)
    {
        lock (_lock)
        {
            if (_code is not { } current || current.Until < _time.GetUtcNow()) return false;
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(code), Encoding.UTF8.GetBytes(current.Code)))
            {
                if (++_wrong >= 5) _code = null;
                return false;
            }
            _code = null;
            _taken = (deviceId, _time.GetUtcNow() + Life);
            return true;
        }
    }

    /// <summary>True once, for the device that just received the copy.</summary>
    public bool Complete(string deviceId)
    {
        lock (_lock)
        {
            if (_taken is not { } t || t.Device != deviceId || t.Until < _time.GetUtcNow()) return false;
            _taken = null;
            return true;
        }
    }
}

public sealed record TransferFile(string Path, bool Secret, string Data);
public sealed record TransferBundle(List<TransferFile> Files);

/// <summary>What the server takes from the PC: AI keys and sign-ins, Aurora's settings, smart home, notifications.</summary>
public static class TransferData
{
    /// <summary>Encrypted on disk: sent decrypted inside the pinned TLS connection, re-encrypted on arrival.</summary>
    private static readonly string[] Secrets =
    {
        "jarvis-key.bin", "jarvis-openai-key.bin", "jarvis-freellmapi-key.bin", "chatgpt/secrets.bin", "google/secrets.bin",
        "push/secrets.bin", "smarthome/secrets.bin",
    };

    private static readonly string[] Plain =
    {
        "jarvis.json", "jarvis/phrases.json", "jarvis/memory.json", "push/settings.json", "push/reminders.json",
        "smarthome/devices.json", "security.json",
    };

    /// <summary>The phones registered on the PC stay there: on the server they register again when they pair.</summary>
    private const string PushDevices = "push.devices";

    public static TransferBundle Read(string dataDirectory)
    {
        var files = new List<TransferFile>();
        foreach (var (name, secret) in Secrets.Select(n => (n, true)).Concat(Plain.Select(n => (n, false))))
        {
            var path = Path.Combine(dataDirectory, name);
            if (!File.Exists(path)) continue;
            try
            {
                var data = secret ? SecretProtector.ReadProtected(path) : File.ReadAllBytes(path);
                if (name == "push/secrets.bin") data = Without(data, PushDevices);
                // The memory folder is a path of this PC (e.g. G:\…): the server has its own, synchronised by rclone.
                if (name == "jarvis.json") data = Without(data, "notesFolder", "NotesFolder");
                files.Add(new TransferFile(name, secret, Convert.ToBase64String(data)));
            }
            catch (Exception e) when (e is IOException or CryptographicException or System.Text.Json.JsonException) { }
        }
        return new TransferBundle(files);
    }

    private static byte[] Without(byte[] json, params string[] keys)
    {
        if (JsonNode.Parse(json) is not JsonObject o) return json;
        foreach (var key in keys) o.Remove(key);
        return Encoding.UTF8.GetBytes(o.ToJsonString(JsonOptions.Indented));
    }

    /// <summary>Writes the files of the list only (never a path chosen by the sender); returns their names.</summary>
    public static IReadOnlyList<string> Write(string dataDirectory, TransferBundle bundle)
    {
        var written = new List<string>();
        foreach (var file in bundle.Files)
        {
            var secret = Secrets.Contains(file.Path);
            if (!secret && !Plain.Contains(file.Path)) continue;
            var path = Path.Combine(dataDirectory, file.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var data = Convert.FromBase64String(file.Data);
            if (secret) SecretProtector.WriteProtected(path, data);
            else File.WriteAllBytes(path, data);
            written.Add(file.Path);
        }
        return written;
    }
}
