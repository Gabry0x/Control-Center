using System.Text;

namespace PcControlCenter.Plugins.SmartHome;

/// <summary>
/// Magic Home / LEDnet WiFi controllers and bulbs (protocol "LEDENET", TCP 5577, no password). Brightness is not a
/// separate channel on these devices: it is the colour scaled down, so the last full colour is remembered.
/// </summary>
public sealed class MagicHomeDriver : ISmartDriver
{
    public const int Port = 5577;
    public const int DiscoveryPort = 48899;

    /// <summary>Models whose colour packet carries a separate cold-white channel (9 bytes). Others use 8 bytes.</summary>
    private static readonly HashSet<byte> NineByteModels = new() { 0x07, 0x0E, 0x1E, 0x25, 0x27, 0x35, 0x3B };

    public string Provider => Providers.MagicHome;

    // ---- packets (public for tests)

    public static byte[] WithChecksum(params byte[] body)
    {
        var p = new byte[body.Length + 1];
        body.CopyTo(p, 0);
        p[^1] = (byte)body.Sum(b => b);
        return p;
    }

    public static byte[] QueryPacket() => WithChecksum(0x81, 0x8A, 0x8B);
    public static byte[] PowerPacket(bool on) => WithChecksum(0x71, on ? (byte)0x23 : (byte)0x24, 0x0F);

    /// <summary>Colour (writeMode 0xF0), whites (0x0F) or both (0x00), persisted (0x0F).</summary>
    public static byte[] LevelsPacket(bool nineByte, Rgb rgb, byte warm, byte cold, byte writeMode) => nineByte
        ? WithChecksum(0x31, rgb.R, rgb.G, rgb.B, warm, cold, writeMode, 0x0F)
        : WithChecksum(0x31, rgb.R, rgb.G, rgb.B, warm, writeMode, 0x0F);

    public sealed record Status(byte Model, bool On, Rgb Rgb, byte Warm, byte Cold);

    /// <summary>14-byte reply to <see cref="QueryPacket"/>: 81 model power mode ? speed R G B WW version CW ? checksum.</summary>
    public static Status ParseStatus(byte[] r)
    {
        if (r.Length < 14 || r[0] != 0x81) throw new SmartHomeException("Risposta Magic Home non valida");
        return new Status(r[1], r[2] == 0x23, new Rgb(r[6], r[7], r[8]), r[9], r[11]);
    }

    private bool IsNineByte(SmartDevice d, byte model) => d.Protocol switch
    {
        "9byte" => true,
        "8byte" => false,
        _ => NineByteModels.Contains(model),
    };

    // ---- commands

    private static async Task<byte[]?> SendAsync(SmartDevice d, byte[] packet, int replyLength, CancellationToken ct)
    {
        using var tcp = await Net.ConnectAsync(d.Host, Port, ct).ConfigureAwait(false);
        var s = tcp.GetStream();
        await s.WriteAsync(packet, ct).ConfigureAwait(false);
        if (replyLength == 0) return null;
        return await Net.ReadExactAsync(s, replyLength, ct).ConfigureAwait(false);
    }

    private static async Task<Status> QueryAsync(SmartDevice d, CancellationToken ct) =>
        ParseStatus((await SendAsync(d, QueryPacket(), 14, ct).ConfigureAwait(false))!);

    /// <summary>Last colour at full brightness per device, so dimming and re-brightening keeps the hue.</summary>
    private readonly Dictionary<string, Rgb> _fullColor = new();

    public async Task<DeviceState> GetStateAsync(SmartDevice d, CancellationToken ct)
    {
        var s = await QueryAsync(d, ct).ConfigureAwait(false);
        var whites = s.Warm > 0 || s.Cold > 0;
        var max = Math.Max(s.Rgb.R, Math.Max(s.Rgb.G, s.Rgb.B));
        var level = whites ? Math.Max(s.Warm, s.Cold) : max;
        Rgb full;
        lock (_fullColor)
        {
            if (!_fullColor.TryGetValue(d.Id, out full) || max > 0 && Scale(full, max) != s.Rgb)
                full = max == 0 ? new Rgb(255, 255, 255) : Scale(s.Rgb, 255.0 / max);
            _fullColor[d.Id] = full;
        }
        var caps = new List<string> { Capabilities.Power, Capabilities.Brightness, Capabilities.Color, Capabilities.ColorTemp };
        return new DeviceState
        {
            Online = true, On = s.On, Brightness = Math.Max(1, (int)Math.Round(level / 2.55)),
            Color = full.Hex, Mode = whites ? "white" : "color", Capabilities = caps,
        };
    }

    private static Rgb Scale(Rgb c, double factor) => new(
        (byte)Math.Clamp(Math.Round(c.R * factor), 0, 255), (byte)Math.Clamp(Math.Round(c.G * factor), 0, 255), (byte)Math.Clamp(Math.Round(c.B * factor), 0, 255));

    public Task SetPowerAsync(SmartDevice d, bool on, CancellationToken ct) => SendAsync(d, PowerPacket(on), 0, ct);

    public async Task SetBrightnessAsync(SmartDevice d, int percent, CancellationToken ct)
    {
        var s = await QueryAsync(d, ct).ConfigureAwait(false);
        var value = (byte)Math.Clamp(Math.Round(percent * 255 / 100.0, MidpointRounding.AwayFromZero), 1, 255);
        var nine = IsNineByte(d, s.Model);
        if (s.Warm > 0 || s.Cold > 0)
        {
            var max = Math.Max(s.Warm, s.Cold);
            byte w = (byte)Math.Round(s.Warm * value / (double)max), c = (byte)Math.Round(s.Cold * value / (double)max);
            await SendAsync(d, LevelsPacket(nine, default, w, c, 0x0F), 0, ct).ConfigureAwait(false);
            return;
        }
        Rgb full;
        lock (_fullColor) full = _fullColor.TryGetValue(d.Id, out var f) ? f : new Rgb(255, 255, 255);
        var cur = Math.Max(s.Rgb.R, Math.Max(s.Rgb.G, s.Rgb.B));
        if (cur > 0 && Scale(full, cur / 255.0) != s.Rgb) full = Scale(s.Rgb, 255.0 / cur);
        await SendAsync(d, LevelsPacket(nine, Scale(full, value / 255.0), 0, 0, 0xF0), 0, ct).ConfigureAwait(false);
    }

    public async Task SetColorAsync(SmartDevice d, Rgb color, CancellationToken ct)
    {
        var s = await QueryAsync(d, ct).ConfigureAwait(false);
        // Keep the current brightness: the colour is given at full intensity.
        var max = Math.Max(color.R, Math.Max(color.G, color.B));
        var full = max == 0 ? color : Scale(color, 255.0 / max);
        lock (_fullColor) _fullColor[d.Id] = full;
        var curLevel = s.Warm > 0 || s.Cold > 0 ? Math.Max(s.Warm, s.Cold) : Math.Max(s.Rgb.R, Math.Max(s.Rgb.G, s.Rgb.B));
        var level = curLevel < 8 ? 255 : curLevel;
        await SendAsync(d, LevelsPacket(IsNineByte(d, s.Model), Scale(full, level / 255.0), 0, 0, 0xF0), 0, ct).ConfigureAwait(false);
        if (!s.On) await SetPowerAsync(d, true, ct).ConfigureAwait(false);
    }

    public async Task SetColorTempAsync(SmartDevice d, int kelvin, CancellationToken ct)
    {
        var s = await QueryAsync(d, ct).ConfigureAwait(false);
        var nine = IsNineByte(d, s.Model);
        var curLevel = s.Warm > 0 || s.Cold > 0 ? Math.Max(s.Warm, s.Cold) : Math.Max(s.Rgb.R, Math.Max(s.Rgb.G, s.Rgb.B));
        var level = curLevel < 8 ? 255 : curLevel;
        byte[] packet;
        if (nine)
        {
            // Mix the warm (2700 K) and cold (6500 K) channels.
            var cold = Math.Clamp((kelvin - 2700) / 3800.0, 0, 1);
            packet = LevelsPacket(true, default, (byte)Math.Round((1 - cold) * level), (byte)Math.Round(cold * level), 0x0F);
        }
        else
        {
            // No cold channel: approximate the white with RGB.
            var white = Rgb.FromKelvin(kelvin);
            lock (_fullColor) _fullColor[d.Id] = white;
            packet = LevelsPacket(false, Scale(white, level / 255.0), 0, 0, 0xF0);
        }
        await SendAsync(d, packet, 0, ct).ConfigureAwait(false);
    }

    /// <summary>"HF-A11ASSISTHREAD" on UDP 48899; each controller answers "ip,MAC,model".</summary>
    public async Task<IReadOnlyList<DiscoveredDevice>> DiscoverAsync(TimeSpan window, CancellationToken ct)
    {
        var replies = await Net.BroadcastAsync(DiscoveryPort, _ => "HF-A11ASSISTHREAD"u8.ToArray(), window, ct).ConfigureAwait(false);
        return replies.Select(r => ParseDiscovery(Encoding.ASCII.GetString(r.Data))).OfType<DiscoveredDevice>()
            .DistinctBy(d => d.Host).ToList();
    }

    public static DiscoveredDevice? ParseDiscovery(string reply)
    {
        var parts = reply.Trim().Split(',');
        if (parts.Length < 3 || !System.Net.IPAddress.TryParse(parts[0], out _)) return null;
        return new DiscoveredDevice
        {
            Provider = Providers.MagicHome, Host = parts[0], Mac = FormatMac(parts[1]), Model = parts[2],
            Name = "Magic Home " + parts[1][^4..], Kind = DeviceKinds.Light,
        };
    }

    internal static string FormatMac(string raw) =>
        raw.Length == 12 ? string.Join(":", Enumerable.Range(0, 6).Select(i => raw.Substring(i * 2, 2))).ToUpperInvariant() : raw;
}
