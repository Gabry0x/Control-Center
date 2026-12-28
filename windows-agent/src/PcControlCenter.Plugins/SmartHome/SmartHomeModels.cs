using System.Text.Json;
using System.Text.Json.Serialization;

namespace PcControlCenter.Plugins.SmartHome;

/// <summary>Brands the agent can control. Each has one <see cref="ISmartDriver"/>.</summary>
public static class Providers
{
    public const string MagicHome = "magichome";
    public const string Tapo = "tapo";
    public const string Broadlink = "broadlink";
    public const string Tuya = "tuya";
    /// <summary>Bluetooth lights of the MeRGBW app, behind the ESP32 bridge.</summary>
    public const string MeRgbw = "mergbw";
    public static readonly string[] All = { MagicHome, Tapo, Broadlink, Tuya, MeRgbw };
    public static string Label(string p) => p switch { MagicHome => "Magic Home", Tapo => "Tapo", Broadlink => "Broadlink", Tuya => "Smart Life", MeRgbw => "MeRGBW", _ => p };
}

/// <summary>What a device is, which decides the controls the app shows.</summary>
public static class DeviceKinds
{
    public const string Light = "light";
    public const string Plug = "plug";
    public const string Remote = "remote";
    public static readonly string[] All = { Light, Plug, Remote };
}

/// <summary>A learned or imported IR/RF code of a Broadlink remote.</summary>
public sealed record RemoteButton
{
    public string Name { get; init; } = "";
    /// <summary>Broadlink packet, base64.</summary>
    public string Code { get; init; } = "";
    /// <summary>"ir" or "rf".</summary>
    public string Signal { get; init; } = "ir";
}

/// <summary>
/// A device the agent controls on the local network. Saved in smarthome/devices.json. Secrets (Tuya local keys,
/// the TP-Link account) are never here: they live in the protected vault.
/// </summary>
public sealed record SmartDevice
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Provider { get; init; } = "";
    public string Kind { get; init; } = DeviceKinds.Light;
    public string Host { get; init; } = "";
    public string? Room { get; init; }
    public string? Mac { get; init; }
    public string? Model { get; init; }

    /// <summary>Tuya: the device id ("gwId"/"devId").</summary>
    public string? TuyaId { get; init; }
    /// <summary>Tuya: protocol version 3.3, 3.4 or 3.5.</summary>
    public string? TuyaVersion { get; init; }
    /// <summary>Tuya: role → data point (power, mode, brightness, temp, color) and "scale" (1000 or 255).</summary>
    public Dictionary<string, string>? Dps { get; init; }

    /// <summary>Broadlink and MeRGBW: device type code reported by discovery (decides the packet format).</summary>
    public int? DevType { get; init; }
    /// <summary>Broadlink: learned buttons.</summary>
    public List<RemoteButton> Buttons { get; init; } = new();

    /// <summary>Magic Home: "8byte" or "9byte" colour packets; null = chosen from the model byte.</summary>
    public string? Protocol { get; init; }
}

/// <summary>Live state read from a device. Null fields are "not supported or not reported", never guesses.</summary>
public sealed record DeviceState
{
    public bool Online { get; init; }
    public bool? On { get; init; }
    /// <summary>1–100.</summary>
    public int? Brightness { get; init; }
    /// <summary>"#RRGGBB" at full brightness.</summary>
    public string? Color { get; init; }
    /// <summary>Kelvin.</summary>
    public int? ColorTemp { get; init; }
    /// <summary>"color" or "white".</summary>
    public string? Mode { get; init; }
    public string? Error { get; init; }
    public IReadOnlyList<string> Capabilities { get; init; } = Array.Empty<string>();

    public static DeviceState Offline(string error) => new() { Online = false, Error = error };
}

public static class Capabilities
{
    public const string Power = "power";
    public const string Brightness = "brightness";
    public const string Color = "color";
    public const string ColorTemp = "color_temp";
    public const string Buttons = "buttons";
}

/// <summary>A device found on the LAN, not necessarily added yet.</summary>
public sealed record DiscoveredDevice
{
    public required string Provider { get; init; }
    public required string Host { get; init; }
    public string? Name { get; init; }
    public string? Mac { get; init; }
    public string? Model { get; init; }
    public string Kind { get; init; } = DeviceKinds.Light;
    public string? TuyaId { get; init; }
    public string? TuyaVersion { get; init; }
    public int? DevType { get; init; }
    /// <summary>Id of the saved device with the same address, if any.</summary>
    public string? AddedAs { get; init; }
    /// <summary>What is still missing before it can be added (e.g. "local key").</summary>
    public string? Note { get; init; }
}

public readonly record struct Rgb(byte R, byte G, byte B)
{
    public string Hex => $"#{R:X2}{G:X2}{B:X2}";

    public static bool TryParse(string? s, out Rgb rgb)
    {
        rgb = default;
        if (s is null) return false;
        s = s.Trim().TrimStart('#');
        if (s.Length == 3) s = string.Concat(s.Select(c => $"{c}{c}"));
        if (s.Length != 6 || !int.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out var v)) return false;
        rgb = new Rgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }

    /// <summary>Hue 0–360, saturation and value 0–1.</summary>
    public (double H, double S, double V) ToHsv()
    {
        double r = R / 255.0, g = G / 255.0, b = B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var d = max - min;
        double h = 0;
        if (d > 0)
        {
            if (max == r) h = 60 * (((g - b) / d) % 6);
            else if (max == g) h = 60 * ((b - r) / d + 2);
            else h = 60 * ((r - g) / d + 4);
        }
        if (h < 0) h += 360;
        return (h, max == 0 ? 0 : d / max, max);
    }

    public static Rgb FromHsv(double h, double s, double v)
    {
        h = ((h % 360) + 360) % 360;
        s = Math.Clamp(s, 0, 1); v = Math.Clamp(v, 0, 1);
        var c = v * s;
        var x = c * (1 - Math.Abs((h / 60) % 2 - 1));
        var m = v - c;
        var (r, g, b) = h switch
        {
            < 60 => (c, x, 0.0), < 120 => (x, c, 0.0), < 180 => (0.0, c, x),
            < 240 => (0.0, x, c), < 300 => (x, 0.0, c), _ => (c, 0.0, x),
        };
        return new Rgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }

    /// <summary>Approximate RGB of a white of the given colour temperature (for RGB-only lights).</summary>
    public static Rgb FromKelvin(int kelvin)
    {
        var t = Math.Clamp(kelvin, 1000, 12000) / 100.0;
        double r = t <= 66 ? 255 : 329.698727446 * Math.Pow(t - 60, -0.1332047592);
        double g = t <= 66 ? 99.4708025861 * Math.Log(t) - 161.1195681661 : 288.1221695283 * Math.Pow(t - 60, -0.0755148492);
        double b = t >= 66 ? 255 : t <= 19 ? 0 : 138.5177312231 * Math.Log(t - 10) - 305.0447927307;
        static byte C(double v) => (byte)Math.Clamp(Math.Round(v), 0, 255);
        return new Rgb(C(r), C(g), C(b));
    }
}

/// <summary>Secrets kept encrypted on the PC (DPAPI on Windows). Values are never returned to clients.</summary>
public interface ISecretVault
{
    string? Get(string key);
    void Set(string key, string? value);
}

public sealed class InMemorySecretVault : ISecretVault
{
    private readonly Dictionary<string, string> _values = new();
    public string? Get(string key) { lock (_values) return _values.GetValueOrDefault(key); }
    public void Set(string key, string? value) { lock (_values) { if (value is null) _values.Remove(key); else _values[key] = value; } }
}

public static class SecretKeys
{
    public const string TapoEmail = "tapo.email";
    public const string TapoPassword = "tapo.password";
    public const string TuyaAccessId = "tuya.cloud.accessId";
    public const string TuyaAccessSecret = "tuya.cloud.accessSecret";
    public const string TuyaRegion = "tuya.cloud.region";
    public const string SmartLifeUserCode = "smartlife.userCode";
    public const string SmartLifeTokens = "smartlife.tokens";
    public static string TuyaLocalKey(string tuyaId) => "tuya.localKey." + tuyaId;
}

/// <summary>devices.json, written atomically. Small, so it is loaded once and kept in memory.</summary>
public sealed class SmartDeviceStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly string? _path;
    private readonly object _lock = new();
    private List<SmartDevice> _devices;

    /// <param name="path">null = memory only (tests).</param>
    public SmartDeviceStore(string? path)
    {
        _path = path;
        _devices = path is not null && File.Exists(path)
            ? JsonSerializer.Deserialize<List<SmartDevice>>(File.ReadAllText(path), Json) ?? new()
            : new();
    }

    public IReadOnlyList<SmartDevice> All { get { lock (_lock) return _devices.ToList(); } }

    public SmartDevice? Find(string id) { lock (_lock) return _devices.FirstOrDefault(d => d.Id == id); }

    public SmartDevice Upsert(SmartDevice device)
    {
        lock (_lock)
        {
            var i = _devices.FindIndex(d => d.Id == device.Id);
            if (i >= 0) _devices[i] = device; else _devices.Add(device);
            Save();
            return device;
        }
    }

    public bool Remove(string id)
    {
        lock (_lock)
        {
            var removed = _devices.RemoveAll(d => d.Id == id) > 0;
            if (removed) Save();
            return removed;
        }
    }

    private void Save()
    {
        if (_path is null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_devices, Json));
        File.Move(tmp, _path, overwrite: true);
    }
}
