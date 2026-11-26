using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace PcControlCenter.Plugins.SmartHome;

/// <summary>
/// KLAP session crypto (TP-Link Tapo/Kasa firmware since 2023): derived from the two handshake seeds and the hash
/// of the TP-Link account. Public for tests.
/// </summary>
public sealed class KlapSession
{
    private readonly byte[] _key;
    private readonly byte[] _iv;
    private readonly byte[] _sig;
    public int Seq { get; private set; }

    public KlapSession(byte[] localSeed, byte[] remoteSeed, byte[] authHash)
    {
        byte[] Derive(string label) => SHA256.HashData(Concat(Encoding.ASCII.GetBytes(label), localSeed, remoteSeed, authHash));
        _key = Derive("lsk")[..16];
        var iv = Derive("iv");
        _iv = iv[..12];
        Seq = BinaryPrimitives.ReadInt32BigEndian(iv.AsSpan(28, 4));
        _sig = Derive("ldk")[..28];
    }

    private byte[] IvSeq(int seq)
    {
        var iv = new byte[16];
        _iv.CopyTo(iv, 0);
        BinaryPrimitives.WriteInt32BigEndian(iv.AsSpan(12), seq);
        return iv;
    }

    /// <summary>Returns signature(32) + AES-128-CBC ciphertext and the sequence number for the URL.</summary>
    public (byte[] Body, int Seq) Encrypt(string json)
    {
        Seq = unchecked(Seq + 1);
        using var aes = Aes.Create();
        aes.Key = _key;
        var cipher = aes.EncryptCbc(Encoding.UTF8.GetBytes(json), IvSeq(Seq), PaddingMode.PKCS7);
        var seqBytes = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(seqBytes, Seq);
        var signature = SHA256.HashData(Concat(_sig, seqBytes, cipher));
        return (Concat(signature, cipher), Seq);
    }

    public string Decrypt(byte[] body, int seq)
    {
        using var aes = Aes.Create();
        aes.Key = _key;
        return Encoding.UTF8.GetString(aes.DecryptCbc(body.AsSpan(32), IvSeq(seq), PaddingMode.PKCS7));
    }

    public static byte[] Concat(params byte[][] parts)
    {
        var r = new byte[parts.Sum(p => p.Length)];
        var o = 0;
        foreach (var p in parts) { p.CopyTo(r, o); o += p.Length; }
        return r;
    }
}

/// <summary>
/// TP-Link Tapo plugs and bulbs over the local KLAP protocol (HTTP on port 80). Needs the TP-Link account the devices
/// are registered to (stored in the vault). Devices on the old "securePassthrough" firmware are not supported.
/// </summary>
public sealed class TapoDriver(ISecretVault vault) : ISmartDriver
{
    public const int DiscoveryPort = 20002;

    // Created on first use: an agent without Tapo devices never allocates it.
    private static readonly Lazy<HttpClient> LazyHttp = new(() => new HttpClient(new SocketsHttpHandler
    {
        UseCookies = false, UseProxy = false, PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30), ConnectTimeout = TimeSpan.FromSeconds(4),
    }) { Timeout = TimeSpan.FromSeconds(8) });
    private static HttpClient Http => LazyHttp.Value;

    private sealed record Session(KlapSession Klap, string Cookie, DateTimeOffset Expires);
    private readonly Dictionary<string, Session> _sessions = new();
    private readonly SemaphoreSlim _lock = new(1, 1);
    private static readonly string TerminalUuid = Convert.ToBase64String(MD5.HashData(Guid.NewGuid().ToByteArray()));

    public string Provider => Providers.Tapo;

    public static byte[] AuthHashV2(string email, string password) =>
        SHA256.HashData(KlapSession.Concat(SHA1.HashData(Encoding.UTF8.GetBytes(email)), SHA1.HashData(Encoding.UTF8.GetBytes(password))));
    public static byte[] AuthHashV1(string email, string password) =>
        MD5.HashData(KlapSession.Concat(MD5.HashData(Encoding.UTF8.GetBytes(email)), MD5.HashData(Encoding.UTF8.GetBytes(password))));

    private (string Email, string Password) Credentials()
    {
        var email = vault.Get(SecretKeys.TapoEmail);
        var password = vault.Get(SecretKeys.TapoPassword);
        if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password))
            throw new SmartHomeException("Account TP-Link non impostato: aggiungilo in Casa smart → Account nell'app.");
        return (email, password);
    }

    /// <summary>Forgets cached sessions (after the account changes).</summary>
    public void Reset() { lock (_sessions) _sessions.Clear(); }

    private async Task<Session> HandshakeAsync(string host, CancellationToken ct)
    {
        var (email, password) = Credentials();
        var localSeed = RandomNumberGenerator.GetBytes(16);
        using var r1 = await PostAsync(host, "/app/handshake1", localSeed, null, ct).ConfigureAwait(false);
        if (!r1.IsSuccessStatusCode) throw new SmartHomeException($"Tapo {host}: handshake rifiutato ({(int)r1.StatusCode}). È un dispositivo Tapo con firmware KLAP?");
        var body = await r1.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        if (body.Length < 48) throw new SmartHomeException($"Tapo {host}: risposta di handshake non valida");
        var remoteSeed = body[..16];
        var serverHash = body[16..48];
        var cookie = r1.Headers.TryGetValues("Set-Cookie", out var cookies)
            ? cookies.Select(c => c.Split(';')[0]).FirstOrDefault(c => c.StartsWith("TP_SESSIONID", StringComparison.Ordinal)) ?? ""
            : "";

        // v2 (current firmware) first, then v1.
        byte[]? auth = null; byte[]? h2 = null;
        var v2 = AuthHashV2(email, password);
        if (SHA256.HashData(KlapSession.Concat(localSeed, remoteSeed, v2)).AsSpan().SequenceEqual(serverHash))
        { auth = v2; h2 = SHA256.HashData(KlapSession.Concat(remoteSeed, localSeed, v2)); }
        else
        {
            var v1 = AuthHashV1(email, password);
            if (SHA256.HashData(KlapSession.Concat(localSeed, v1)).AsSpan().SequenceEqual(serverHash))
            { auth = v1; h2 = SHA256.HashData(KlapSession.Concat(remoteSeed, v1)); }
        }
        if (auth is null) throw new SmartHomeException($"Tapo {host}: email o password TP-Link errate (usa l'account con cui hai registrato il dispositivo).");

        using var r2 = await PostAsync(host, "/app/handshake2", h2!, cookie, ct).ConfigureAwait(false);
        if (!r2.IsSuccessStatusCode) throw new SmartHomeException($"Tapo {host}: autenticazione rifiutata ({(int)r2.StatusCode})");
        return new Session(new KlapSession(localSeed, remoteSeed, auth), cookie, DateTimeOffset.UtcNow.AddHours(20));
    }

    private static async Task<HttpResponseMessage> PostAsync(string host, string path, byte[] body, string? cookie, CancellationToken ct)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, $"http://{host}{path}") { Content = new ByteArrayContent(body) };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        if (!string.IsNullOrEmpty(cookie)) req.Headers.Add("Cookie", cookie);
        try { return await Http.SendAsync(req, ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        { throw new SmartHomeException($"Tapo {host} non risponde (spento o indirizzo cambiato?)", ex); }
    }

    /// <summary>Sends one request, re-doing the handshake once if the session expired.</summary>
    public async Task<JsonNode?> RequestAsync(string host, string method, JsonObject? parameters, CancellationToken ct)
    {
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                Session? s;
                lock (_sessions) _sessions.TryGetValue(host, out s);
                if (s is null || s.Expires < DateTimeOffset.UtcNow)
                {
                    s = await HandshakeAsync(host, ct).ConfigureAwait(false);
                    lock (_sessions) _sessions[host] = s;
                }
                var request = new JsonObject
                {
                    ["method"] = method, ["request_time_milis"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), ["terminal_uuid"] = TerminalUuid,
                };
                if (parameters is not null) request["params"] = parameters;
                var (body, seq) = s.Klap.Encrypt(request.ToJsonString());
                using var res = await PostAsync(host, $"/app/request?seq={seq}", body, s.Cookie, ct).ConfigureAwait(false);
                if (res.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized && attempt == 0)
                {
                    lock (_sessions) _sessions.Remove(host);
                    continue;
                }
                if (!res.IsSuccessStatusCode) throw new SmartHomeException($"Tapo {host}: errore HTTP {(int)res.StatusCode}");
                var json = JsonNode.Parse(s.Klap.Decrypt(await res.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false), seq));
                var code = json?["error_code"]?.GetValue<int>() ?? 0;
                if (code == 9999 && attempt == 0) { lock (_sessions) _sessions.Remove(host); continue; } // session timeout
                if (code != 0) throw new SmartHomeException($"Tapo {host}: il dispositivo ha risposto con errore {code}");
                return json?["result"];
            }
        }
        finally { _lock.Release(); }
    }

    public async Task<DeviceState> GetStateAsync(SmartDevice d, CancellationToken ct)
    {
        var info = await RequestAsync(d.Host, "get_device_info", null, ct).ConfigureAwait(false) as JsonObject
                   ?? throw new SmartHomeException("Tapo: nessuna informazione dal dispositivo");
        return ParseInfo(info);
    }

    public static DeviceState ParseInfo(JsonObject info)
    {
        var caps = new List<string> { Capabilities.Power };
        int? Int(string k) => info[k] is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;
        var brightness = Int("brightness");
        var hue = Int("hue");
        var sat = Int("saturation");
        var temp = Int("color_temp");
        if (brightness is not null) caps.Add(Capabilities.Brightness);
        if (hue is not null) caps.Add(Capabilities.Color);
        if (temp is not null || info.ContainsKey("color_temp_range")) caps.Add(Capabilities.ColorTemp);
        string? color = hue is not null ? Rgb.FromHsv(hue.Value, (sat ?? 100) / 100.0, 1).Hex : null;
        return new DeviceState
        {
            Online = true,
            On = info["device_on"] is JsonValue on && on.TryGetValue<bool>(out var b) ? b : null,
            Brightness = brightness, Color = color,
            ColorTemp = temp is > 0 ? temp : null,
            Mode = hue is null ? null : temp is > 0 ? "white" : "color",
            Capabilities = caps,
        };
    }

    private Task Set(SmartDevice d, JsonObject p, CancellationToken ct) => RequestAsync(d.Host, "set_device_info", p, ct);

    public Task SetPowerAsync(SmartDevice d, bool on, CancellationToken ct) => Set(d, new JsonObject { ["device_on"] = on }, ct);
    public Task SetBrightnessAsync(SmartDevice d, int percent, CancellationToken ct) =>
        Set(d, new JsonObject { ["device_on"] = true, ["brightness"] = Math.Clamp(percent, 1, 100) }, ct);

    public Task SetColorAsync(SmartDevice d, Rgb color, CancellationToken ct)
    {
        var (h, s, _) = color.ToHsv();
        return Set(d, new JsonObject { ["device_on"] = true, ["hue"] = (int)Math.Round(h), ["saturation"] = (int)Math.Round(s * 100), ["color_temp"] = 0 }, ct);
    }

    public Task SetColorTempAsync(SmartDevice d, int kelvin, CancellationToken ct) =>
        Set(d, new JsonObject { ["device_on"] = true, ["color_temp"] = Math.Clamp(kelvin, 2500, 6500) }, ct);

    // ---- discovery: UDP 20002 with an RSA public key; devices answer with plain JSON after a 16-byte header.

    public static byte[] DiscoveryPacket(string rsaPublicPem, uint serial)
    {
        var body = Encoding.UTF8.GetBytes(new JsonObject { ["params"] = new JsonObject { ["rsa_key"] = rsaPublicPem } }.ToJsonString());
        var p = new byte[16 + body.Length];
        p[0] = 2; p[1] = 0;
        BinaryPrimitives.WriteUInt16BigEndian(p.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(p.AsSpan(4), (ushort)body.Length);
        p[6] = 17; p[7] = 0;
        BinaryPrimitives.WriteUInt32BigEndian(p.AsSpan(8), serial);
        BinaryPrimitives.WriteUInt32BigEndian(p.AsSpan(12), 0x5A6B7C8D);
        body.CopyTo(p, 16);
        BinaryPrimitives.WriteUInt32BigEndian(p.AsSpan(12), Crc32.Compute(p));
        return p;
    }

    public async Task<IReadOnlyList<DiscoveredDevice>> DiscoverAsync(TimeSpan window, CancellationToken ct)
    {
        using var rsa = RSA.Create(1024);
        var pem = rsa.ExportSubjectPublicKeyInfoPem();
        var packet = DiscoveryPacket(pem, (uint)RandomNumberGenerator.GetInt32(int.MaxValue));
        var replies = await Net.BroadcastAsync(DiscoveryPort, _ => packet, window, ct).ConfigureAwait(false);
        var found = new List<DiscoveredDevice>();
        foreach (var (from, data) in replies)
        {
            if (data.Length <= 16) continue;
            JsonNode? json;
            try { json = JsonNode.Parse(data.AsSpan(16)); } catch (System.Text.Json.JsonException) { continue; }
            if (json?["result"] is not JsonObject r) continue;
            var type = r["device_type"]?.ToString() ?? "";
            if (!type.StartsWith("SMART.", StringComparison.OrdinalIgnoreCase)) continue;
            var host = r["ip"]?.ToString() ?? from.Address.ToString();
            var model = r["device_model"]?.ToString();
            found.Add(new DiscoveredDevice
            {
                Provider = Providers.Tapo, Host = host, Mac = r["mac"]?.ToString()?.Replace('-', ':'), Model = model,
                Name = model is null ? "Tapo" : "Tapo " + model.Split('(')[0],
                Kind = type.Contains("PLUG", StringComparison.OrdinalIgnoreCase) || type.Contains("SWITCH", StringComparison.OrdinalIgnoreCase) ? DeviceKinds.Plug : DeviceKinds.Light,
                Note = vault.Get(SecretKeys.TapoEmail) is null ? "serve l'account TP-Link" : null,
            });
        }
        return found.DistinctBy(d => d.Host).ToList();
    }
}

/// <summary>CRC-32 (IEEE), used by Tapo discovery and the Tuya 3.3 frames.</summary>
public static class Crc32
{
    private static readonly uint[] Table = Enumerable.Range(0, 256).Select(i =>
    {
        var c = (uint)i;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    public static uint Compute(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFF;
        foreach (var b in data) crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFF;
    }
}
