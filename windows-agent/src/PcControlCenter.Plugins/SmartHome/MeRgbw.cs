using System.Net;
using System.Text;
using System.Text.Json;

namespace PcControlCenter.Plugins.SmartHome;

/// <summary>
/// Bluetooth lights of the MeRGBW app, reached through the ESP32 bridge in <c>firmware/mergbw-bridge</c>: the
/// device's Host is the bridge, its Mac the light. Frames are <c>55 cmd FF len payload checksum</c> (protocol as
/// reverse engineered by the open-source homebridge-mergbw and ha-mergbw-ble projects). The lights report little
/// about themselves, so the state is what was last sent from here: unknown values stay null.
/// </summary>
public sealed class MeRgbwDriver(HttpClient? http = null, int port = 80) : ISmartDriver
{
    public const int DiscoveryPort = 48900;

    private readonly HttpClient _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, DeviceState> _last = new();

    public string Provider => Providers.MeRgbw;

    // ---- frames (public for tests)

    public static byte[] Frame(byte command, params byte[] payload)
    {
        var f = new byte[payload.Length + 5];
        f[0] = 0x55; f[1] = command; f[2] = 0xFF; f[3] = (byte)f.Length;
        payload.CopyTo(f, 4);
        f[^1] = (byte)~f.Take(f.Length - 1).Sum(b => b);
        return f;
    }

    private static byte[] BigEndian(int a) => new[] { (byte)(a >> 8), (byte)a };

    public static byte[] PowerFrame(bool on) => Frame(0x01, on ? (byte)1 : (byte)0);

    /// <summary>Device types (from the advertisement): 1 strip/hexagon, 2 RGB strip, 4 handle light, 7 ceiling.</summary>
    private static bool UsesHsv(int type) => type is 1 or 2 or 4 or 7;

    public static byte[] BrightnessFrame(int type, int percent)
    {
        percent = Math.Clamp(percent, 1, 100);
        return type is 1 or 2 or 4 ? Frame(0x05, BigEndian(percent * 10)) : Frame(0x05, (byte)percent);
    }

    /// <summary>Colour only: how bright is set by <see cref="BrightnessFrame"/>.</summary>
    public static byte[] ColorFrame(int type, Rgb color)
    {
        var (h, s, v) = color.ToHsv();
        if (UsesHsv(type))
            return Frame(0x03, BigEndian((int)Math.Round(h)).Concat(BigEndian((int)Math.Round(s * 1000))).ToArray());
        var full = Rgb.FromHsv(h, s, v == 0 ? 0 : 1);
        return Frame(0x03, full.R, full.G, full.B);
    }

    private static int TypeOf(SmartDevice d) => d.DevType ?? 1;

    // ---- commands

    private async Task SendAsync(SmartDevice d, CancellationToken ct, params byte[][] frames)
    {
        var data = string.Join(",", frames.Select(f => Convert.ToHexString(f)));
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"http://{d.Host}:{port}/write?mac={Uri.EscapeDataString(d.Mac ?? "")}&data={data}");
        request.Headers.Add("X-Mergbw", "1");
        using var response = await CallAsync(() => _http.SendAsync(request, ct), d, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new SmartHomeException(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
    }

    private static async Task<HttpResponseMessage> CallAsync(Func<Task<HttpResponseMessage>> call, SmartDevice d, CancellationToken ct)
    {
        try { return await call().ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new SmartHomeException($"Il ponte ESP32 ({d.Host}) non risponde: è acceso?", ex);
        }
    }

    private DeviceState Last(SmartDevice d) => _last.GetValueOrDefault(d.Id) ?? new DeviceState();

    public async Task<DeviceState> GetStateAsync(SmartDevice d, CancellationToken ct)
    {
        using var response = await CallAsync(() => _http.GetAsync($"http://{d.Host}:{port}/lights", ct), d, ct).ConfigureAwait(false);
        var lights = ParseLights(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        if (!lights.Any(l => SameMac(l.Mac, d.Mac)))
            return DeviceState.Offline("Il ponte ESP32 non vede la luce: è accesa e vicina?");
        return Last(d) with { Online = true, Capabilities = new[] { Capabilities.Power, Capabilities.Brightness, Capabilities.Color, Capabilities.ColorTemp } };
    }

    private static bool SameMac(string? a, string? b) => MacAddress.Normalize(a) is { } x && x == MacAddress.Normalize(b);

    public async Task SetPowerAsync(SmartDevice d, bool on, CancellationToken ct)
    {
        await SendAsync(d, ct, PowerFrame(on)).ConfigureAwait(false);
        _last[d.Id] = Last(d) with { On = on };
    }

    // Some lamps ignore brightness and colour while off, so they are switched on first.

    public async Task SetBrightnessAsync(SmartDevice d, int percent, CancellationToken ct)
    {
        await SendAsync(d, ct, PowerFrame(true), BrightnessFrame(TypeOf(d), percent)).ConfigureAwait(false);
        _last[d.Id] = Last(d) with { On = true, Brightness = Math.Clamp(percent, 1, 100) };
    }

    public async Task SetColorAsync(SmartDevice d, Rgb color, CancellationToken ct)
    {
        await SendAsync(d, ct, PowerFrame(true), ColorFrame(TypeOf(d), color)).ConfigureAwait(false);
        _last[d.Id] = Last(d) with { On = true, Color = color.Hex, ColorTemp = null, Mode = "color" };
    }

    public async Task SetColorTempAsync(SmartDevice d, int kelvin, CancellationToken ct)
    {
        // No white channel: the white is approximated with the colour.
        await SendAsync(d, ct, PowerFrame(true), ColorFrame(TypeOf(d), Rgb.FromKelvin(kelvin))).ConfigureAwait(false);
        _last[d.Id] = Last(d) with { On = true, Color = null, ColorTemp = kelvin, Mode = "white" };
    }

    // ---- discovery

    public sealed record Light(string Mac, string Name, string Adv);
    private sealed record Lights(List<Light>? lights);

    private static List<Light> ParseLights(string json)
    {
        try { return JsonSerializer.Deserialize<Lights>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))?.lights ?? new(); }
        catch (JsonException) { return new(); }
    }

    public async Task<IReadOnlyList<DiscoveredDevice>> DiscoverAsync(TimeSpan window, CancellationToken ct)
    {
        var replies = await Net.BroadcastAsync(DiscoveryPort, _ => "MERGBW?"u8.ToArray(), window, ct).ConfigureAwait(false);
        return replies.SelectMany(r => ParseDiscovery(r.From.Address, Encoding.UTF8.GetString(r.Data)))
            .DistinctBy(d => d.Mac).ToList();
    }

    public static IEnumerable<DiscoveredDevice> ParseDiscovery(IPAddress bridge, string reply) =>
        ParseLights(reply).Where(l => MacAddress.Normalize(l.Mac) is not null).Select(l => new DiscoveredDevice
        {
            Provider = Providers.MeRgbw, Host = bridge.ToString(), Mac = l.Mac, Model = l.Name, Kind = DeviceKinds.Light,
            Name = "MeRGBW " + l.Mac.Replace(":", "")[^4..], DevType = TypeFromAdvert(l.Adv),
        });

    /// <summary>Byte 8 of the manufacturer data (after the 2-byte company id) is the lamp type, 1–8; else a strip.</summary>
    public static int TypeFromAdvert(string? hex)
    {
        if (hex is null || hex.Length < 22 || hex.Length % 2 != 0 || !hex.All(Uri.IsHexDigit)) return 1;
        var type = Convert.FromHexString(hex)[10];
        return type is >= 1 and <= 8 ? type : 1;
    }
}
