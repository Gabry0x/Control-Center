using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PcControlCenter.Plugins.SmartHome;

/// <summary>
/// Smart Life / Tuya Smart account, linked by scanning a QR code with the Smart Life app (no Tuya developer project).
/// Same flow as the Home Assistant Tuya integration: the user copies their "User Code" from the app, the agent asks
/// for a QR token, the app approves, and the agent gets tokens used to list homes, devices and their local keys.
/// Written from memory of tuya-device-sharing-sdk: endpoints, client id and the request encryption are not verified
/// against a real account yet.
/// </summary>
public sealed class SmartLifeCloud(HttpClient http)
{
    public const string ClientId = "HA_3y9q4ak7g4ephrvke";
    public const string Schema = "haauthorize";
    public const string QrBase = "https://apigw.iotbing.com";

    public sealed record Tokens(string AccessToken, string RefreshToken, long ExpiresAtMs, string Uid, string Endpoint, string? TerminalId, string? Username);

    public static string QrText(string qrToken) => "tuyaSmart--qrLogin?token=" + qrToken;

    // ---- QR login (plain HTTPS, no signing)

    public async Task<string> StartQrAsync(string userCode, CancellationToken ct)
    {
        var url = $"{QrBase}/v1.0/m/life/home-assistant/qrcode/tokens?clientid={ClientId}&usercode={Uri.EscapeDataString(userCode)}&schema={Schema}";
        using var res = await http.PostAsync(url, null, ct).ConfigureAwait(false);
        var json = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        if (json?["success"]?.GetValue<bool>() != true || json["result"]?["qrcode"]?.ToString() is not { Length: > 0 } qr)
            throw new SmartHomeException($"Smart Life: {json?["msg"] ?? "richiesta rifiutata"}. Controlla lo User Code (app Smart Life → Io → Impostazioni → Account e sicurezza → User Code).");
        return qr;
    }

    /// <summary>Null while the user has not approved the login in the Smart Life app yet.</summary>
    public async Task<Tokens?> PollQrAsync(string qrToken, string userCode, CancellationToken ct)
    {
        var url = $"{QrBase}/v1.0/m/life/home-assistant/qrcode/tokens/{Uri.EscapeDataString(qrToken)}?clientid={ClientId}&usercode={Uri.EscapeDataString(userCode)}";
        using var res = await http.GetAsync(url, ct).ConfigureAwait(false);
        var json = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        if (json?["success"]?.GetValue<bool>() != true) return null;
        return ParseTokens(json["result"], json["t"]?.GetValue<long>() ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), null);
    }

    public static Tokens ParseTokens(JsonNode? r, long serverTimeMs, Tokens? previous)
    {
        // The QR login answers in snake_case, the token refresh in camelCase (as in Tuya's own SDK).
        var access = (r?["access_token"] ?? r?["accessToken"])?.ToString();
        var refresh = (r?["refresh_token"] ?? r?["refreshToken"])?.ToString();
        if (string.IsNullOrEmpty(access) || string.IsNullOrEmpty(refresh)) throw new SmartHomeException("Smart Life: risposta di accesso senza token");
        var expire = (r?["expire_time"] ?? r?["expireTime"]) is JsonValue v && v.TryGetValue<long>(out var s) ? s : 7200;
        return new Tokens(access, refresh, serverTimeMs + expire * 1000,
            r?["uid"]?.ToString() ?? previous?.Uid ?? "",
            (r?["endpoint"]?.ToString() ?? previous?.Endpoint ?? "https://apigw.tuyaeu.com").TrimEnd('/'),
            r?["terminal_id"]?.ToString() ?? previous?.TerminalId,
            r?["username"]?.ToString() ?? previous?.Username);
    }

    public static string SerializeTokens(Tokens t) => new JsonObject
    {
        ["access"] = t.AccessToken, ["refresh"] = t.RefreshToken, ["expires"] = t.ExpiresAtMs, ["uid"] = t.Uid,
        ["endpoint"] = t.Endpoint, ["terminal"] = t.TerminalId, ["username"] = t.Username,
    }.ToJsonString();

    public static Tokens? DeserializeTokens(string? s)
    {
        if (string.IsNullOrEmpty(s)) return null;
        try
        {
            var n = JsonNode.Parse(s);
            return new Tokens(n!["access"]!.ToString(), n["refresh"]!.ToString(), n["expires"]!.GetValue<long>(), n["uid"]?.ToString() ?? "",
                n["endpoint"]!.ToString(), n["terminal"]?.ToString(), n["username"]?.ToString());
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or NullReferenceException or InvalidOperationException or FormatException) { return null; }
    }

    // ---- signed and encrypted API requests

    /// <summary>md5(requestId + refreshToken) as lowercase hex: the HMAC key of the request signature.</summary>
    public static string HashKey(string requestId, string refreshToken) =>
        Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(requestId + refreshToken))).ToLowerInvariant();

    /// <summary>AES-GCM key of the request: first 16 hex chars of HMAC-SHA256(requestId, hashKey). The session id is always empty here.</summary>
    public static string RequestSecret(string requestId, string hashKey) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(requestId), Encoding.UTF8.GetBytes(hashKey))).ToLowerInvariant()[..16];

    public static string Sign(string hashKey, IReadOnlyList<(string Name, string Value)> headers, string queryEnc, string bodyEnc)
    {
        var parts = new[] { "X-appKey", "X-requestId", "X-sid", "X-time", "X-token" }
            .Select(n => (n, v: headers.FirstOrDefault(h => h.Name == n).Value ?? ""))
            .Where(x => x.v.Length > 0).Select(x => $"{x.n}={x.v}");
        var str = string.Join("||", parts) + queryEnc + bodyEnc;
        return Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(hashKey), Encoding.UTF8.GetBytes(str))).ToLowerInvariant();
    }

    private const string NonceChars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

    /// <summary>base64(nonce(12 ASCII chars) + ciphertext + tag), key = the 16-char secret as UTF-8.</summary>
    public static string Encrypt(string plaintext, string secret, string? nonce = null)
    {
        nonce ??= new string(Enumerable.Range(0, 12).Select(_ => NonceChars[RandomNumberGenerator.GetInt32(NonceChars.Length)]).ToArray());
        var iv = Encoding.ASCII.GetBytes(nonce);
        var plain = Encoding.UTF8.GetBytes(plaintext);
        using var gcm = new AesGcm(Encoding.UTF8.GetBytes(secret), 16);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        gcm.Encrypt(iv, plain, cipher, tag);
        return Convert.ToBase64String(KlapSession.Concat(iv, cipher, tag));
    }

    public static string Decrypt(string base64, string secret)
    {
        var data = Convert.FromBase64String(base64);
        using var gcm = new AesGcm(Encoding.UTF8.GetBytes(secret), 16);
        var plain = new byte[data.Length - 28];
        gcm.Decrypt(data.AsSpan(0, 12), data.AsSpan(12, data.Length - 28), data.AsSpan(data.Length - 16), plain);
        return Encoding.UTF8.GetString(plain);
    }

    public Tokens? Current { get; private set; }

    public SmartLifeCloud WithTokens(Tokens t) { Current = t; return this; }

    private Task<JsonNode?> RequestAsync(string path, JsonObject? query, CancellationToken ct) => RequestAsync(HttpMethod.Get, path, query, null, ct);

    /// <summary>A signed request; query and body are encrypted as "encdata" like the Smart Life app does.</summary>
    private async Task<JsonNode?> RequestAsync(HttpMethod method, string path, JsonObject? query, JsonObject? body, CancellationToken ct)
    {
        var t = Current ?? throw new SmartHomeException("Account Smart Life non collegato");
        var rid = Guid.NewGuid().ToString();
        var hashKey = HashKey(rid, t.RefreshToken);
        var secret = RequestSecret(rid, hashKey);
        var queryEnc = query is { Count: > 0 } ? Encrypt(query.ToJsonString(), secret) : "";
        var bodyEnc = body is { Count: > 0 } ? Encrypt(body.ToJsonString(), secret) : "";
        var headers = new List<(string, string)>
        {
            ("X-appKey", ClientId), ("X-requestId", rid), ("X-sid", ""),
            ("X-time", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString()), ("X-token", t.AccessToken),
        };
        var sign = Sign(hashKey, headers, queryEnc, bodyEnc);
        var url = t.Endpoint + path + (queryEnc.Length > 0 ? "?encdata=" + Uri.EscapeDataString(queryEnc) : "");
        using var req = new HttpRequestMessage(method, url);
        if (bodyEnc.Length > 0)
            req.Content = new StringContent(new JsonObject { ["encdata"] = bodyEnc }.ToJsonString(), Encoding.UTF8, "application/json");
        foreach (var (n, v) in headers) req.Headers.TryAddWithoutValidation(n, v);
        req.Headers.TryAddWithoutValidation("X-sign", sign);
        using var res = await http.SendAsync(req, ct).ConfigureAwait(false);
        var json = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        if (json?["success"]?.GetValue<bool>() != true)
            throw new SmartHomeException($"Smart Life: {json?["msg"] ?? "errore"} (codice {json?["code"]}). Se continua, ricollega l'account.");
        var result = json["result"];
        if (result is JsonValue rv && rv.TryGetValue<string>(out var enc))
        {
            string plain;
            try { plain = Decrypt(enc, secret); }
            catch (Exception ex) when (ex is CryptographicException or FormatException) { throw new SmartHomeException("Smart Life: risposta cifrata non leggibile", ex); }
            try { return JsonNode.Parse(plain); } catch (System.Text.Json.JsonException) { return JsonValue.Create(plain); }
        }
        return result;
    }

    /// <summary>Refreshes the access token when it expires within a minute. Returns true when the tokens changed.</summary>
    public async Task<bool> RefreshIfNeededAsync(CancellationToken ct)
    {
        var t = Current ?? throw new SmartHomeException("Account Smart Life non collegato");
        if (t.ExpiresAtMs - 60_000 > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) return false;
        var r = await RequestAsync($"/v1.0/m/token/{Uri.EscapeDataString(t.RefreshToken)}", null, ct).ConfigureAwait(false);
        Current = ParseTokens(r, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), t);
        return true;
    }

    public async Task<IReadOnlyList<TuyaCloud.CloudDevice>> DevicesAsync(CancellationToken ct)
    {
        var homes = await RequestAsync("/v1.0/m/life/users/homes", null, ct).ConfigureAwait(false);
        var list = new List<TuyaCloud.CloudDevice>();
        foreach (var home in homes?.AsArray() ?? new JsonArray())
        {
            var homeId = home?["ownerId"]?.DeepClone() ?? home?["homeId"]?.DeepClone();
            if (homeId is null) continue;
            var devices = await RequestAsync("/v1.0/m/life/ha/home/devices", new JsonObject { ["homeId"] = homeId }, ct).ConfigureAwait(false);
            foreach (var dev in devices?.AsArray() ?? new JsonArray())
            {
                var id = dev?["id"]?.ToString();
                var key = dev?["local_key"]?.ToString();
                if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(key) || list.Any(d => d.Id == id)) continue;
                list.Add(new TuyaCloud.CloudDevice(id, dev?["name"]?.ToString() ?? id, key, dev?["category"]?.ToString() ?? "", dev?["product_name"]?.ToString(), null));
            }
        }
        // Data point ids for each code (best effort).
        for (var i = 0; i < list.Count; i++)
        {
            try
            {
                var spec = await RequestAsync($"/v1.1/m/life/{list[i].Id}/specifications", null, ct).ConfigureAwait(false);
                var props = new JsonArray();
                foreach (var p in (spec?["functions"]?.AsArray() ?? new JsonArray()).Concat(spec?["status"]?.AsArray() ?? new JsonArray()))
                    if (p is not null) props.Add(p.DeepClone());
                list[i] = list[i] with { Dps = TuyaCloud.DpsFromCodes(props) };
            }
            catch (Exception ex) when (ex is SmartHomeException or InvalidOperationException) { }
        }
        return list;
    }

    // ---- live state, commands and scenes through the account (devices off the LAN, sensors, thermostats…)

    /// <summary>A device of the account with its current values by code ("switch_1": true, "temp_current": 215).</summary>
    public sealed record Thing(string Id, string Name, string Category, string? Product, bool Online, string HomeId, JsonObject Status);

    public sealed record Scene(string Id, string Name, string HomeId);

    private async Task<List<string>> HomeIdsAsync(CancellationToken ct)
    {
        var homes = await RequestAsync("/v1.0/m/life/users/homes", null, ct).ConfigureAwait(false);
        return (homes?.AsArray() ?? new JsonArray())
            .Select(h => h?["ownerId"]?.ToString() ?? h?["homeId"]?.ToString()).Where(id => !string.IsNullOrEmpty(id)).Select(id => id!).Distinct().ToList();
    }

    /// <summary>Every device of every home, with the values the cloud last received from it (one request per home).</summary>
    public async Task<IReadOnlyList<Thing>> ThingsAsync(CancellationToken ct)
    {
        var list = new List<Thing>();
        foreach (var homeId in await HomeIdsAsync(ct).ConfigureAwait(false))
        {
            var devices = await RequestAsync("/v1.0/m/life/ha/home/devices", new JsonObject { ["homeId"] = homeId }, ct).ConfigureAwait(false);
            foreach (var dev in devices?.AsArray() ?? new JsonArray())
            {
                var id = dev?["id"]?.ToString();
                if (string.IsNullOrEmpty(id) || list.Any(d => d.Id == id)) continue;
                list.Add(new Thing(id, dev?["name"]?.ToString() ?? id, dev?["category"]?.ToString() ?? "", dev?["product_name"]?.ToString(),
                    dev?["online"] is JsonValue o && o.TryGetValue<bool>(out var on) ? on : true, homeId, StatusOf(dev?["status"])));
            }
        }
        return list;
    }

    /// <summary>The status list [{code, value}] as an object; the cloud may also send it as an object already.</summary>
    public static JsonObject StatusOf(JsonNode? status)
    {
        var o = new JsonObject();
        if (status is JsonObject obj)
        {
            foreach (var (k, v) in obj) o[k] = v?.DeepClone();
            return o;
        }
        foreach (var item in status as JsonArray ?? new JsonArray())
            if (item?["code"]?.ToString() is { Length: > 0 } code) o[code] = item["value"]?.DeepClone();
        return o;
    }

    /// <summary>What a device reports and accepts: {"functions": [...], "status": [...]} with types, units, ranges.</summary>
    public async Task<JsonObject> SpecAsync(string deviceId, CancellationToken ct) =>
        await RequestAsync($"/v1.1/m/life/{Uri.EscapeDataString(deviceId)}/specifications", null, ct).ConfigureAwait(false) as JsonObject ?? new JsonObject();

    /// <summary>Sends values by code ([{code, value}]) through the cloud, which forwards them to the device.</summary>
    public async Task SendCommandsAsync(string deviceId, JsonArray commands, CancellationToken ct) =>
        await RequestAsync(HttpMethod.Post, $"/v1.1/m/thing/{Uri.EscapeDataString(deviceId)}/commands", null, new JsonObject { ["commands"] = commands }, ct).ConfigureAwait(false);

    /// <summary>"Tap-to-Run" scenes of every home.</summary>
    public async Task<IReadOnlyList<Scene>> ScenesAsync(CancellationToken ct)
    {
        var list = new List<Scene>();
        foreach (var homeId in await HomeIdsAsync(ct).ConfigureAwait(false))
        {
            var scenes = await RequestAsync("/v1.0/m/scene/ha/home/scenes", new JsonObject { ["homeId"] = homeId }, ct).ConfigureAwait(false);
            foreach (var sc in scenes?.AsArray() ?? new JsonArray())
            {
                var id = sc?["scene_id"]?.ToString() ?? sc?["id"]?.ToString();
                if (string.IsNullOrEmpty(id)) continue;
                if (sc?["enabled"] is JsonValue e && e.TryGetValue<bool>(out var enabled) && !enabled) continue;
                list.Add(new Scene(id, sc?["name"]?.ToString() ?? id, homeId));
            }
        }
        return list;
    }

    public async Task TriggerSceneAsync(Scene scene, CancellationToken ct) =>
        await RequestAsync(HttpMethod.Post, "/v1.0/m/scene/ha/trigger", null, new JsonObject { ["homeId"] = scene.HomeId, ["sceneId"] = scene.Id }, ct).ConfigureAwait(false);
}

/// <summary>
/// TP-Link cloud (the Tapo app account): only reads the list of devices (name, model, MAC). Control stays local.
/// Written from memory of the public "getDeviceList" API; accounts with two-step verification may be refused.
/// </summary>
public sealed class TapoCloud(HttpClient http)
{
    public static readonly string[] Hosts = { "https://eu-wap.tplinkcloud.com", "https://wap.tplinkcloud.com" };

    public sealed record CloudDevice(string Name, string Mac, string? Model, string Type, string Kind);

    private static async Task<JsonNode?> PostAsync(HttpClient http, string url, JsonObject body, CancellationToken ct)
    {
        using var res = await http.PostAsync(url, new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), ct).ConfigureAwait(false);
        var json = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        var code = json?["error_code"] is JsonValue v && v.TryGetValue<int>(out var c) ? c : -1;
        if (code != 0)
        {
            var msg = json?["msg"]?.ToString();
            throw new SmartHomeException(code switch
            {
                -20601 or -20600 or -20615 => "TP-Link: email o password errate",
                -20675 or -20677 => "TP-Link: serve la verifica in due passaggi, non ancora supportata. Disattivala o aggiungi i Tapo dalla ricerca in rete.",
                _ => $"TP-Link: {msg ?? "errore"} (codice {code})",
            });
        }
        return json?["result"];
    }

    public async Task<IReadOnlyList<CloudDevice>> DevicesAsync(string email, string password, CancellationToken ct)
    {
        SmartHomeException? last = null;
        foreach (var host in Hosts)
        {
            try
            {
                var login = await PostAsync(http, host + "/", new JsonObject
                {
                    ["method"] = "login",
                    ["params"] = new JsonObject
                    {
                        ["appType"] = "Tapo_Android", ["cloudUserName"] = email, ["cloudPassword"] = password,
                        ["terminalUUID"] = Guid.NewGuid().ToString().ToUpperInvariant(),
                    },
                }, ct).ConfigureAwait(false);
                var token = login?["token"]?.ToString() ?? throw new SmartHomeException("TP-Link: accesso senza token");
                var list = await PostAsync(http, $"{host}/?token={Uri.EscapeDataString(token)}", new JsonObject { ["method"] = "getDeviceList" }, ct).ConfigureAwait(false);
                return Parse(list?["deviceList"]?.AsArray());
            }
            catch (SmartHomeException ex) when (ex.Message.StartsWith("TP-Link: email", StringComparison.Ordinal) || ex.Message.Contains("due passaggi")) { throw; }
            catch (SmartHomeException ex) { last = ex; }
            catch (HttpRequestException ex) { last = new SmartHomeException("TP-Link: cloud non raggiungibile", ex); }
        }
        throw last ?? new SmartHomeException("TP-Link: cloud non raggiungibile");
    }

    public static IReadOnlyList<CloudDevice> Parse(JsonArray? devices)
    {
        var list = new List<CloudDevice>();
        foreach (var d in devices ?? new JsonArray())
        {
            var type = d?["deviceType"]?.ToString() ?? "";
            var mac = MacAddress.Normalize(d?["deviceMac"]?.ToString());
            if (mac is null || !type.StartsWith("SMART.TAPO", StringComparison.OrdinalIgnoreCase) || type.Contains("CAMERA", StringComparison.OrdinalIgnoreCase)
                || type.Contains("HUB", StringComparison.OrdinalIgnoreCase)) continue;
            var kind = type.Contains("PLUG", StringComparison.OrdinalIgnoreCase) || type.Contains("SWITCH", StringComparison.OrdinalIgnoreCase) ? DeviceKinds.Plug : DeviceKinds.Light;
            var model = d?["deviceModel"]?.ToString();
            list.Add(new CloudDevice(DecodeAlias(d?["alias"]?.ToString()) ?? d?["deviceName"]?.ToString() ?? "Tapo " + model, mac, model, type, kind));
        }
        return list;
    }

    /// <summary>Tapo names are base64 in the cloud list; older Kasa-style names are plain.</summary>
    public static string? DecodeAlias(string? alias)
    {
        if (string.IsNullOrWhiteSpace(alias)) return null;
        try
        {
            var text = new UTF8Encoding(false, true).GetString(Convert.FromBase64String(alias));
            return text.Length > 0 && !text.Any(char.IsControl) ? text : alias;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException) { return alias; }
    }
}

public static class MacAddress
{
    /// <summary>"aa-bb-cc-dd-ee-ff", "AABBCCDDEEFF" → "AA:BB:CC:DD:EE:FF"; null when not a MAC.</summary>
    public static string? Normalize(string? mac)
    {
        if (mac is null) return null;
        var hex = new string(mac.Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();
        if (hex.Length != 12 || mac.Any(c => !Uri.IsHexDigit(c) && c is not (':' or '-' or '.' or ' '))) return null;
        return string.Join(":", Enumerable.Range(0, 6).Select(i => hex.Substring(i * 2, 2)));
    }
}

/// <summary>
/// Finds the LAN address of devices known by MAC (from a cloud list) through the PC's ARP table. When some are
/// missing, pings the local /24 once so that the table fills in, then reads it again.
/// </summary>
public static class LanScan
{
    private static readonly Regex ArpLine = new(@"(?<ip>\d{1,3}(?:\.\d{1,3}){3})\s+.*?(?<mac>[0-9a-fA-F]{2}(?:[:-][0-9a-fA-F]{2}){5})", RegexOptions.Compiled);

    public static Dictionary<string, string> ParseArp(string text)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in text.Split('\n'))
        {
            var m = ArpLine.Match(line);
            if (!m.Success || MacAddress.Normalize(m.Groups["mac"].Value) is not { } mac || mac is "FF:FF:FF:FF:FF:FF" or "00:00:00:00:00:00") continue;
            map[mac] = m.Groups["ip"].Value;
        }
        return map;
    }

    private static async Task<Dictionary<string, string>> ReadArpAsync(CancellationToken ct)
    {
        try
        {
            if (File.Exists("/proc/net/arp")) return ParseArp(await File.ReadAllTextAsync("/proc/net/arp", ct).ConfigureAwait(false));
            using var p = Process.Start(new ProcessStartInfo("arp", "-a") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true });
            if (p is null) return new();
            var text = await p.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
            await p.WaitForExitAsync(ct).ConfigureAwait(false);
            return ParseArp(text);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { return new(); }
    }

    public static async Task<IReadOnlyDictionary<string, string>> ResolveAsync(IReadOnlyCollection<string> macs, CancellationToken ct)
    {
        var arp = await ReadArpAsync(ct).ConfigureAwait(false);
        if (macs.All(arp.ContainsKey)) return arp;
        var targets = Net.LanInterfaces().SelectMany(nic =>
        {
            var b = nic.Local.GetAddressBytes();
            return Enumerable.Range(1, 254).Where(i => i != b[3]).Select(i => new IPAddress(new[] { b[0], b[1], b[2], (byte)i }));
        }).Distinct().Take(1024).ToList();
        using var gate = new SemaphoreSlim(64);
        await Task.WhenAll(targets.Select(async ip =>
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try { using var ping = new Ping(); await ping.SendPingAsync(ip, 400).ConfigureAwait(false); }
            catch (Exception ex) when (ex is PingException or InvalidOperationException or NotSupportedException) { }
            finally { gate.Release(); }
        })).ConfigureAwait(false);
        return await ReadArpAsync(ct).ConfigureAwait(false);
    }
}
