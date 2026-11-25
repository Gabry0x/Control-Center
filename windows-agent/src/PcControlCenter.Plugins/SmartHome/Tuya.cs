using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using static PcControlCenter.Plugins.SmartHome.TuyaProtocol;

namespace PcControlCenter.Plugins.SmartHome;

/// <summary>
/// Smart Life / Tuya devices on the LAN (TCP 6668), with the per-device "local key" kept in the vault. The cloud is
/// only used, if the user wants, to import device ids and local keys once (<see cref="TuyaCloud"/>).
/// </summary>
public sealed class TuyaDriver(ISecretVault vault) : ISmartDriver
{
    public const int Port = 6668;

    public string Provider => Providers.Tuya;

    // ---- connection

    private sealed class Conn(TcpClient tcp, string version, byte[] key) : IDisposable
    {
        public readonly TcpClient Tcp = tcp;
        public readonly NetworkStream S = tcp.GetStream();
        public readonly string Version = version;
        public byte[] Key = key;
        public uint Seq = 1;
        public void Dispose() => Tcp.Dispose();
    }

    private byte[] LocalKey(SmartDevice d)
    {
        var id = d.TuyaId ?? throw new SmartHomeException($"{d.Name}: manca l'ID Tuya del dispositivo");
        var key = vault.Get(SecretKeys.TuyaLocalKey(id))
                  ?? throw new SmartHomeException($"{d.Name}: manca la local key Tuya. Importala dal cloud Tuya o inseriscila in Casa smart.");
        var bytes = Encoding.UTF8.GetBytes(key);
        if (bytes.Length != 16) throw new SmartHomeException($"{d.Name}: la local key Tuya deve essere di 16 caratteri");
        return bytes;
    }

    private async Task<Conn> OpenAsync(SmartDevice d, CancellationToken ct)
    {
        var localKey = LocalKey(d);
        var version = d.TuyaVersion is "3.4" or "3.5" ? d.TuyaVersion : "3.3";
        var tcp = await Net.ConnectAsync(d.Host, Port, ct).ConfigureAwait(false);
        var c = new Conn(tcp, version, localKey);
        try
        {
            if (version is "3.4" or "3.5")
            {
                var localNonce = RandomNumberGenerator.GetBytes(16);
                await WriteAsync(c, SessKeyNegStart, localNonce, ct).ConfigureAwait(false);
                var resp = await ReadAsync(c, ct, f => f.Cmd == SessKeyNegResp).ConfigureAwait(false);
                if (resp.Payload.Length < 48) throw new SmartHomeException($"{d.Name}: negoziazione Tuya non riuscita (versione {version} corretta?)");
                var remoteNonce = resp.Payload[..16];
                if (!HMACSHA256.HashData(localKey, localNonce).AsSpan().SequenceEqual(resp.Payload.AsSpan(16, 32)))
                    throw new SmartHomeException($"{d.Name}: local key Tuya errata");
                await WriteAsync(c, SessKeyNegFinish, HMACSHA256.HashData(localKey, remoteNonce), ct).ConfigureAwait(false);
                c.Key = SessionKey(version, localKey, localNonce, remoteNonce);
            }
            return c;
        }
        catch
        {
            c.Dispose();
            throw;
        }
    }

    private static async Task WriteAsync(Conn c, uint cmd, byte[] payload, CancellationToken ct)
    {
        var frame = Pack(c.Version, c.Key, c.Seq++, cmd, payload);
        await c.S.WriteAsync(frame, ct).ConfigureAwait(false);
    }

    private static async Task<Frame> ReadAsync(Conn c, CancellationToken ct, Func<Frame, bool> accept, TimeSpan? timeout = null)
    {
        var until = DateTime.UtcNow + (timeout ?? Net.CommandTimeout);
        while (true)
        {
            var left = until - DateTime.UtcNow;
            if (left <= TimeSpan.Zero) throw new SmartHomeException("Il dispositivo Tuya non ha risposto");
            var head = await Net.ReadExactAsync(c.S, 4, ct, left).ConfigureAwait(false);
            var prefix = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(head);
            var rest = await Net.ReadExactAsync(c.S, prefix == Prefix6699 ? 14 : 12, ct, left).ConfigureAwait(false);
            var header = KlapSession.Concat(head, rest);
            var total = FrameLength(header);
            if (total < header.Length || total > 64 * 1024) throw new SmartHomeException("Tuya: risposta non valida (protocollo o versione errati?)");
            var body = await Net.ReadExactAsync(c.S, total - header.Length, ct, left).ConfigureAwait(false);
            var frame = Unpack(c.Version, c.Key, KlapSession.Concat(header, body));
            if (accept(frame)) return frame;
        }
    }

    private static string Ts() => DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();

    /// <summary>Data points of the device ("1": true, "22": 500, …).</summary>
    public async Task<JsonObject> QueryAsync(SmartDevice d, CancellationToken ct)
    {
        using var c = await OpenAsync(d, ct).ConfigureAwait(false);
        var id = d.TuyaId!;
        uint cmd;
        JsonObject body;
        if (c.Version != "3.3") { cmd = DpQueryNew; body = new JsonObject(); }
        else if (id.Length == 22)
        {
            // "device22" firmware answers only CONTROL_NEW with the data points it should report.
            cmd = ControlNew;
            var dps = new JsonObject();
            foreach (var dp in (d.Dps ?? new()).Where(kv => kv.Key != "scale").Select(kv => kv.Value).DefaultIfEmpty("1").Distinct()) dps[dp] = null;
            body = new JsonObject { ["devId"] = id, ["uid"] = id, ["t"] = Ts(), ["dps"] = dps };
        }
        else { cmd = DpQuery; body = new JsonObject { ["gwId"] = id, ["devId"] = id, ["uid"] = id, ["t"] = Ts() }; }
        await WriteAsync(c, cmd, Encoding.UTF8.GetBytes(body.ToJsonString()), ct).ConfigureAwait(false);
        var frame = await ReadAsync(c, ct, f => f.Payload.Length > 0).ConfigureAwait(false);
        var text = Encoding.UTF8.GetString(frame.Payload);
        if (text.Contains("data unvalid", StringComparison.OrdinalIgnoreCase))
            throw new SmartHomeException($"{d.Name}: il dispositivo non accetta la richiesta di stato (prova un'altra versione di protocollo)");
        return ExtractDps(text) ?? throw new SmartHomeException($"{d.Name}: risposta Tuya senza stato");
    }

    public static JsonObject? ExtractDps(string json)
    {
        JsonNode? n;
        try { n = JsonNode.Parse(json); } catch (System.Text.Json.JsonException) { return null; }
        return n?["dps"] as JsonObject ?? n?["data"]?["dps"] as JsonObject;
    }

    public async Task SetDpsAsync(SmartDevice d, JsonObject dps, CancellationToken ct)
    {
        using var c = await OpenAsync(d, ct).ConfigureAwait(false);
        var id = d.TuyaId!;
        if (c.Version == "3.3")
        {
            var body = new JsonObject { ["devId"] = id, ["uid"] = id, ["t"] = Ts(), ["dps"] = dps };
            await WriteAsync(c, Control, Encoding.UTF8.GetBytes(body.ToJsonString()), ct).ConfigureAwait(false);
        }
        else
        {
            var body = new JsonObject { ["protocol"] = 5, ["t"] = long.Parse(Ts()), ["data"] = new JsonObject { ["dps"] = dps } };
            await WriteAsync(c, ControlNew, Encoding.UTF8.GetBytes(body.ToJsonString()), ct).ConfigureAwait(false);
        }
        // Wait briefly for the acknowledgement so the connection is not closed before the device acts.
        try { await ReadAsync(c, ct, _ => true, TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
        catch (SmartHomeException) { }
    }

    // ---- data point layout

    /// <summary>
    /// Role → data point. From the device's saved map, else guessed from the reported data points: 20–24 is the
    /// current light layout (scale 10–1000), 1–5 with a mode string the older one (25–255), otherwise a plug on "1".
    /// </summary>
    public static Dictionary<string, string> Layout(SmartDevice d, JsonObject? dps)
    {
        if (d.Dps is { Count: > 0 } saved) return saved;
        if (dps is not null && dps.ContainsKey("20") && dps["20"] is JsonValue v && v.TryGetValue<bool>(out _))
            return new() { ["power"] = "20", ["mode"] = "21", ["brightness"] = "22", ["temp"] = "23", ["color"] = "24", ["scale"] = "1000" };
        if (dps is not null && dps["2"] is JsonValue m && m.TryGetValue<string>(out var mode) && mode is "white" or "colour" or "scene" or "music")
            return new() { ["power"] = "1", ["mode"] = "2", ["brightness"] = "3", ["temp"] = "4", ["color"] = "5", ["scale"] = "255" };
        return new() { ["power"] = "1" };
    }

    public static bool IsLightLayout(Dictionary<string, string> layout) => layout.ContainsKey("brightness") || layout.ContainsKey("color");

    private static int Scale(Dictionary<string, string> l) => l.TryGetValue("scale", out var s) && s == "255" ? 255 : 1000;

    public static int BrightnessToDp(int percent, int scale) => scale == 255
        ? (int)Math.Round(25 + (Math.Clamp(percent, 1, 100) - 1) * (230 / 99.0))
        : (int)Math.Round(10 + (Math.Clamp(percent, 1, 100) - 1) * (990 / 99.0));

    public static int BrightnessFromDp(double value, int scale) => scale == 255
        ? (int)Math.Clamp(Math.Round((value - 25) * 99 / 230.0 + 1), 1, 100)
        : (int)Math.Clamp(Math.Round((value - 10) * 99 / 990.0 + 1), 1, 100);

    public static int KelvinToDp(int kelvin, int scale) => (int)Math.Round(Math.Clamp((kelvin - 2700) / 3800.0, 0, 1) * (scale == 255 ? 255 : 1000));
    public static int KelvinFromDp(double value, int scale) => (int)Math.Round(2700 + value / (scale == 255 ? 255.0 : 1000.0) * 3800);

    /// <summary>Colour data point: "HHHHSSSSVVVV" (h 0–360, s/v 0–1000) or, old layout, "rrggbb0hhhssvv".</summary>
    public static string EncodeColor(Rgb rgb, double value01, int scale)
    {
        var (h, s, _) = rgb.ToHsv();
        if (scale == 255)
        {
            var c = Rgb.FromHsv(h, s, value01);
            return $"{c.R:x2}{c.G:x2}{c.B:x2}{(int)Math.Round(h):x4}{(int)Math.Round(s * 255):x2}{(int)Math.Round(value01 * 255):x2}";
        }
        return $"{(int)Math.Round(h):x4}{(int)Math.Round(s * 1000):x4}{(int)Math.Round(value01 * 1000):x4}";
    }

    public static (Rgb Full, double Value)? DecodeColor(string? data, int scale)
    {
        if (data is null) return null;
        try
        {
            if (data.Length == 12)
            {
                var h = Convert.ToInt32(data[..4], 16); var s = Convert.ToInt32(data[4..8], 16); var v = Convert.ToInt32(data[8..12], 16);
                return (Rgb.FromHsv(h, s / 1000.0, 1), v / 1000.0);
            }
            if (data.Length == 14)
            {
                var h = Convert.ToInt32(data[6..10], 16); var s = Convert.ToInt32(data[10..12], 16); var v = Convert.ToInt32(data[12..14], 16);
                return (Rgb.FromHsv(h, s / 255.0, 1), v / 255.0);
            }
        }
        catch (FormatException) { }
        return null;
    }

    public async Task<DeviceState> GetStateAsync(SmartDevice d, CancellationToken ct)
    {
        var dps = await QueryAsync(d, ct).ConfigureAwait(false);
        return StateFrom(Layout(d, dps), dps);
    }

    public static DeviceState StateFrom(Dictionary<string, string> l, JsonObject dps)
    {
        JsonNode? Dp(string role) => l.TryGetValue(role, out var dp) ? dps[dp] : null;
        var scale = Scale(l);
        var caps = new List<string> { Capabilities.Power };
        bool? on = Dp("power") is JsonValue p && p.TryGetValue<bool>(out var b) ? b : null;
        if (!IsLightLayout(l)) return new DeviceState { Online = true, On = on, Capabilities = caps };

        var mode = Dp("mode")?.ToString();
        var color = DecodeColor(Dp("color")?.ToString(), scale);
        var bright = Num(Dp("brightness"));
        var temp = Num(Dp("temp"));
        if (l.ContainsKey("brightness")) caps.Add(Capabilities.Brightness);
        if (l.ContainsKey("color")) caps.Add(Capabilities.Color);
        if (l.ContainsKey("temp")) caps.Add(Capabilities.ColorTemp);
        var colour = mode == "colour";
        return new DeviceState
        {
            Online = true, On = on,
            Mode = mode is null ? null : colour ? "color" : "white",
            Color = color?.Full.Hex,
            Brightness = colour && color is not null ? Math.Max(1, (int)Math.Round(color.Value.Value * 100)) : bright is null ? null : BrightnessFromDp(bright.Value, scale),
            ColorTemp = temp is null ? null : KelvinFromDp(temp.Value, scale),
            Capabilities = caps,
        };
    }

    private static double? Num(JsonNode? n) =>
        n is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number
            ? double.Parse(v.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture) : null;

    private async Task<(Dictionary<string, string> Layout, JsonObject Dps)> CurrentAsync(SmartDevice d, CancellationToken ct)
    {
        var dps = await QueryAsync(d, ct).ConfigureAwait(false);
        return (Layout(d, dps), dps);
    }

    public async Task SetPowerAsync(SmartDevice d, bool on, CancellationToken ct)
    {
        var l = d.Dps is { Count: > 0 } ? d.Dps : (await CurrentAsync(d, ct).ConfigureAwait(false)).Layout;
        await SetDpsAsync(d, new JsonObject { [l["power"]] = on }, ct).ConfigureAwait(false);
    }

    private static SmartHomeException NotALight(SmartDevice d) => new($"{d.Name} non è una luce regolabile");

    public async Task SetBrightnessAsync(SmartDevice d, int percent, CancellationToken ct)
    {
        var (l, dps) = await CurrentAsync(d, ct).ConfigureAwait(false);
        if (!IsLightLayout(l)) throw NotALight(d);
        var scale = Scale(l);
        var set = new JsonObject { [l["power"]] = true };
        if (l.TryGetValue("mode", out var modeDp) && dps[modeDp]?.ToString() == "colour" && l.TryGetValue("color", out var colorDp)
            && DecodeColor(dps[colorDp]?.ToString(), scale) is { } c)
            set[colorDp] = EncodeColor(c.Full, percent / 100.0, scale);
        else if (l.TryGetValue("brightness", out var bDp)) set[bDp] = BrightnessToDp(percent, scale);
        await SetDpsAsync(d, set, ct).ConfigureAwait(false);
    }

    public async Task SetColorAsync(SmartDevice d, Rgb color, CancellationToken ct)
    {
        var (l, dps) = await CurrentAsync(d, ct).ConfigureAwait(false);
        if (!l.TryGetValue("color", out var colorDp)) throw new SmartHomeException($"{d.Name} non supporta i colori");
        var scale = Scale(l);
        var value = 1.0;
        if (DecodeColor(dps[colorDp]?.ToString(), scale) is { } cur && l.TryGetValue("mode", out var m0) && dps[m0]?.ToString() == "colour") value = Math.Max(0.1, cur.Value);
        else if (l.TryGetValue("brightness", out var bDp) && Num(dps[bDp]) is { } b) value = BrightnessFromDp(b, scale) / 100.0;
        var set = new JsonObject { [l["power"]] = true, [colorDp] = EncodeColor(color, value, scale) };
        if (l.TryGetValue("mode", out var modeDp)) set[modeDp] = "colour";
        await SetDpsAsync(d, set, ct).ConfigureAwait(false);
    }

    public async Task SetColorTempAsync(SmartDevice d, int kelvin, CancellationToken ct)
    {
        var (l, _) = await CurrentAsync(d, ct).ConfigureAwait(false);
        if (!l.TryGetValue("temp", out var tDp)) throw new SmartHomeException($"{d.Name} non regola la temperatura del bianco");
        var set = new JsonObject { [l["power"]] = true, [tDp] = KelvinToDp(kelvin, Scale(l)) };
        if (l.TryGetValue("mode", out var modeDp)) set[modeDp] = "white";
        await SetDpsAsync(d, set, ct).ConfigureAwait(false);
    }

    // ---- discovery: devices broadcast every few seconds on UDP 6666 (3.1), 6667 (3.2–3.4) and 7000 (3.5).

    public async Task<IReadOnlyList<DiscoveredDevice>> DiscoverAsync(TimeSpan window, CancellationToken ct)
    {
        var listen = TimeSpan.FromSeconds(Math.Max(6, window.TotalSeconds));
        var found = new Dictionary<string, DiscoveredDevice>();
        async Task Listen(int port)
        {
            using var udp = new UdpClient { ExclusiveAddressUse = false };
            try
            {
                udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udp.Client.Bind(new IPEndPoint(IPAddress.Any, port));
            }
            catch (SocketException) { return; }
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(listen);
            try
            {
                while (true)
                {
                    var r = await udp.ReceiveAsync(cts.Token).ConfigureAwait(false);
                    if (ParseBroadcast(r.Buffer, r.RemoteEndPoint.Address.ToString()) is { } dev)
                        lock (found) found[dev.TuyaId!] = dev;
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        }
        await Task.WhenAll(Listen(6666), Listen(6667), Listen(7000)).ConfigureAwait(false);
        return found.Values.ToList();
    }

    public DiscoveredDevice? ParseBroadcast(byte[] data, string from)
    {
        var text = DecodeBroadcast(data);
        if (text is null) return null;
        JsonNode? n;
        try { n = JsonNode.Parse(text); } catch (System.Text.Json.JsonException) { return null; }
        var id = n?["gwId"]?.ToString() ?? n?["devId"]?.ToString();
        if (string.IsNullOrEmpty(id)) return null;
        return new DiscoveredDevice
        {
            Provider = Providers.Tuya, Host = n?["ip"]?.ToString() ?? from, TuyaId = id, TuyaVersion = n?["version"]?.ToString(),
            Model = n?["productKey"]?.ToString(), Name = "Tuya " + id[^4..], Kind = DeviceKinds.Light,
            Note = vault.Get(SecretKeys.TuyaLocalKey(id)) is null ? "serve la local key (importa dal cloud Tuya)" : null,
        };
    }
}

/// <summary>
/// Tuya IoT Platform (cloud project linked to the Smart Life app account): used once to read the devices' ids,
/// names and local keys, which are then used only on the LAN.
/// </summary>
public sealed class TuyaCloud(HttpClient http, string accessId, string accessSecret, string region)
{
    public static readonly IReadOnlyDictionary<string, string> Regions = new Dictionary<string, string>
    {
        ["eu"] = "https://openapi.tuyaeu.com", ["eu-w"] = "https://openapi-weaz.tuyaeu.com",
        ["us"] = "https://openapi.tuyaus.com", ["us-e"] = "https://openapi-ueaz.tuyaus.com",
        ["cn"] = "https://openapi.tuyacn.com", ["in"] = "https://openapi.tuyain.com",
    };

    public sealed record CloudDevice(string Id, string Name, string LocalKey, string Category, string? Product, Dictionary<string, string>? Dps);

    private string? _token;

    /// <summary>HMAC-SHA256 signature of Tuya's OpenAPI ("new" signing, also used for the token request).</summary>
    public static string Sign(string secret, string clientId, string? token, string t, string nonce, string method, string body, string pathAndQuery)
    {
        var contentHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
        var stringToSign = $"{method}\n{contentHash}\n\n{pathAndQuery}";
        var str = clientId + (token ?? "") + t + nonce + stringToSign;
        return Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(str)));
    }

    private async Task<JsonNode?> GetAsync(string pathAndQuery, bool withToken, CancellationToken ct)
    {
        if (!Regions.TryGetValue(region, out var baseUrl)) throw new SmartHomeException($"Regione Tuya sconosciuta: {region}");
        var t = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString();
        var nonce = Guid.NewGuid().ToString("N");
        var req = new HttpRequestMessage(HttpMethod.Get, baseUrl + pathAndQuery);
        req.Headers.Add("client_id", accessId);
        req.Headers.Add("t", t);
        req.Headers.Add("nonce", nonce);
        req.Headers.Add("sign_method", "HMAC-SHA256");
        req.Headers.Add("sign", Sign(accessSecret, accessId, withToken ? _token : null, t, nonce, "GET", "", pathAndQuery));
        if (withToken) req.Headers.Add("access_token", _token);
        using var res = await http.SendAsync(req, ct).ConfigureAwait(false);
        var json = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        if (json?["success"]?.GetValue<bool>() != true)
            throw new SmartHomeException($"Cloud Tuya: {json?["msg"] ?? "errore"} (codice {json?["code"]}). Controlla Access ID/Secret, regione e che l'app Smart Life sia collegata al progetto.");
        return json["result"];
    }

    public async Task<IReadOnlyList<CloudDevice>> DevicesAsync(CancellationToken ct)
    {
        _token = (await GetAsync("/v1.0/token?grant_type=1", false, ct).ConfigureAwait(false))?["access_token"]?.ToString();
        var list = new List<CloudDevice>();
        string? lastRow = null;
        for (var page = 0; page < 20; page++)
        {
            var path = "/v1.0/iot-01/associated-users/devices?size=100" + (lastRow is null ? "" : "&last_row_key=" + Uri.EscapeDataString(lastRow));
            var result = await GetAsync(path, true, ct).ConfigureAwait(false);
            foreach (var dev in result?["devices"]?.AsArray() ?? new JsonArray())
            {
                var id = dev?["id"]?.ToString();
                var key = dev?["local_key"]?.ToString();
                if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(key)) continue;
                list.Add(new CloudDevice(id, dev?["name"]?.ToString() ?? id, key, dev?["category"]?.ToString() ?? "", dev?["product_name"]?.ToString(), null));
            }
            if (result?["has_more"]?.GetValue<bool>() != true) break;
            lastRow = result["last_row_key"]?.ToString();
        }
        // Data point ids for each code (best effort: older projects may lack this API).
        for (var i = 0; i < list.Count; i++)
        {
            try
            {
                var props = await GetAsync($"/v2.0/cloud/thing/{list[i].Id}/shadow/properties", true, ct).ConfigureAwait(false);
                list[i] = list[i] with { Dps = DpsFromCodes(props?["properties"]?.AsArray()) };
            }
            catch (SmartHomeException) { }
        }
        return list;
    }

    /// <summary>Maps Tuya standard codes (switch_led, bright_value_v2, …) to our roles.</summary>
    public static Dictionary<string, string>? DpsFromCodes(JsonArray? properties)
    {
        if (properties is null) return null;
        var byCode = properties.OfType<JsonObject>()
            .Where(p => p["code"] is not null && p["dp_id"] is not null)
            .GroupBy(p => p["code"]!.ToString()).ToDictionary(g => g.Key, g => g.First()["dp_id"]!.ToString());
        string? Pick(params string[] codes) => codes.Select(c => byCode.GetValueOrDefault(c)).FirstOrDefault(v => v is not null);
        var map = new Dictionary<string, string>();
        void Put(string role, string? dp) { if (dp is not null) map[role] = dp; }
        Put("power", Pick("switch_led", "switch_1", "switch", "led_switch"));
        Put("mode", Pick("work_mode"));
        Put("brightness", Pick("bright_value_v2", "bright_value"));
        Put("temp", Pick("temp_value_v2", "temp_value"));
        Put("color", Pick("colour_data_v2", "colour_data"));
        if (map.ContainsKey("brightness") || map.ContainsKey("color"))
            map["scale"] = byCode.ContainsKey("bright_value_v2") || byCode.ContainsKey("colour_data_v2") ? "1000" : "255";
        return map.ContainsKey("power") ? map : null;
    }

    public static string KindOf(string category) => category switch
    {
        "dj" or "dd" or "xdd" or "fwd" or "dc" or "tgq" or "tgkg" => DeviceKinds.Light,
        _ => DeviceKinds.Plug,
    };
}
