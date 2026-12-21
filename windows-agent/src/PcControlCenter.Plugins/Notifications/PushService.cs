using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PcControlCenter.Plugins.SmartHome;

namespace PcControlCenter.Plugins.Notifications;

/// <summary>What a notification is about: each kind has its own switch in the app and its own Android channel.</summary>
public static class PushKind
{
    public const string Reminder = "reminder", Briefing = "briefing", Research = "research", Question = "question", Mail = "mail", Calendar = "calendar", Fridge = "fridge", Test = "test";
    /// <summary>Text the user asked Aurora to send to the phone ("mandamelo sul telefono"), with a Copy button.</summary>
    public const string Note = "note";

    /// <summary>Reminders, timers, Aurora's questions and what the user just asked to receive ring also in the quiet hours.</summary>
    public static bool IgnoresQuietHours(string kind) => kind is Reminder or Question or Test or Note;
}

/// <summary>Which notifications the user wants (Impostazioni → Notifiche), saved on the PC.</summary>
public sealed class PushOptions
{
    public bool Reminders { get; set; } = true;
    public bool Briefing { get; set; } = true;
    /// <summary>Time of the morning briefing, HH:mm (PC clock).</summary>
    public string BriefingTime { get; set; } = "07:30";
    public bool Research { get; set; } = true;
    public bool Questions { get; set; } = true;
    public bool Mail { get; set; } = true;
    public bool Calendar { get; set; } = true;
    /// <summary>Minutes before an appointment.</summary>
    public int CalendarLeadMinutes { get; set; } = 15;
    /// <summary>Food in the fridge about to expire: one notification a day at <see cref="FridgeTime"/>.</summary>
    public bool Fridge { get; set; } = true;
    public string FridgeTime { get; set; } = "09:00";
    /// <summary>How many days before the expiry date to warn (0 = only on the day).</summary>
    public int FridgeDays { get; set; } = 2;
    public bool Quiet { get; set; } = true;
    public string QuietFrom { get; set; } = "23:00";
    public string QuietTo { get; set; } = "07:00";

    public bool Allows(string kind) => kind switch
    {
        PushKind.Reminder => Reminders, PushKind.Briefing => Briefing, PushKind.Research => Research, PushKind.Question => Questions,
        PushKind.Mail => Mail, PushKind.Calendar => Calendar, PushKind.Fridge => Fridge, _ => true,
    };

    public static bool TryTime(string? text, out TimeSpan time) =>
        TimeSpan.TryParseExact((text ?? "").Trim(), new[] { @"h\:mm", @"hh\:mm" }, CultureInfo.InvariantCulture, out time) && time < TimeSpan.FromDays(1);

    /// <summary>True when <paramref name="now"/> (local time of day) falls in the quiet hours, also across midnight.</summary>
    public bool InQuietHours(TimeSpan now)
    {
        if (!Quiet || !TryTime(QuietFrom, out var from) || !TryTime(QuietTo, out var to) || from == to) return false;
        return from < to ? now >= from && now < to : now >= from || now < to;
    }

    /// <summary>A copy with the values checked: unknown times fall back to the defaults, lead time 1–120 minutes.</summary>
    public PushOptions Normalized()
    {
        var d = new PushOptions();
        var copy = (PushOptions)MemberwiseClone();
        if (!TryTime(copy.BriefingTime, out _)) copy.BriefingTime = d.BriefingTime;
        if (!TryTime(copy.QuietFrom, out _)) copy.QuietFrom = d.QuietFrom;
        if (!TryTime(copy.QuietTo, out _)) copy.QuietTo = d.QuietTo;
        copy.CalendarLeadMinutes = Math.Clamp(copy.CalendarLeadMinutes, 1, 120);
        if (!TryTime(copy.FridgeTime, out _)) copy.FridgeTime = d.FridgeTime;
        copy.FridgeDays = Math.Clamp(copy.FridgeDays, 0, 7);
        return copy;
    }
}

/// <summary>A phone or tablet that receives notifications: its Firebase token and the key that only it and the PC know.</summary>
public sealed record PushDevice(string DeviceId, string Name, string Token, string Key, DateTimeOffset Updated);

/// <summary>The Firebase settings the app needs to receive (from the user's google-services.json): nothing secret.</summary>
public sealed record FirebaseClientConfig(string ProjectId, string AppId, string ApiKey, string SenderId);

/// <summary>
/// Push notifications to the user's phones through Firebase Cloud Messaging (free), also with the app closed and away
/// from home. The Firebase project is the user's own: the PC signs in with its service account and sends data-only
/// messages whose content is encrypted with AES-256-GCM using a key that each phone generated and gave only to this PC
/// over the paired connection, so Google carries the message but cannot read it. Nothing runs here between sends.
/// </summary>
public sealed class PushService
{
    public const string AppPackage = "com.pcc.app";
    /// <summary>Longest text accepted with "mandamelo sul telefono".</summary>
    public const int MaxNoteChars = 2400;
    /// <summary>What of it is sent: encrypted and in base64 it stays inside Firebase's 4 kB per message.</summary>
    public const int MaxNoteBytes = 2600;
    public const string Scope = "https://www.googleapis.com/auth/firebase.messaging";
    private static readonly byte[] Aad = "pcc-push-v1"u8.ToArray();
    private const string AccountKey = "push.serviceAccount", ClientKey = "push.client", DevicesKey = "push.devices";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly ISecretVault _vault;
    private readonly string _optionsPath;
    private readonly HttpClient _http;
    private readonly object _lock = new();
    private PushOptions _options;
    private (string Token, DateTimeOffset Expires)? _access;

    public TimeProvider Time { get; init; } = TimeProvider.System;
    public string FcmBase { get; init; } = "https://fcm.googleapis.com";
    public string? LastError { get; private set; }
    public DateTimeOffset? LastSent { get; private set; }

    public PushService(ISecretVault vault, string optionsPath, HttpMessageHandler? handler = null)
    {
        _vault = vault;
        _optionsPath = optionsPath;
        _http = handler is null ? new HttpClient { Timeout = TimeSpan.FromSeconds(20) } : new HttpClient(handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(20) };
        try { _options = File.Exists(optionsPath) ? JsonSerializer.Deserialize<PushOptions>(File.ReadAllText(optionsPath), Json)?.Normalized() ?? new() : new(); }
        catch (Exception e) when (e is IOException or JsonException) { _options = new(); }
    }

    public PushOptions Options { get { lock (_lock) return _options; } }

    public PushOptions SetOptions(PushOptions options)
    {
        var o = options.Normalized();
        lock (_lock)
        {
            _options = o;
            Directory.CreateDirectory(Path.GetDirectoryName(_optionsPath)!);
            File.WriteAllText(_optionsPath, JsonSerializer.Serialize(o, Json));
        }
        return o;
    }

    // ---- Firebase project ------------------------------------------------------------------------------------------

    public bool Configured => Client is not null && _vault.Get(AccountKey) is { Length: > 0 };

    public FirebaseClientConfig? Client =>
        _vault.Get(ClientKey) is { Length: > 0 } c ? JsonSerializer.Deserialize<FirebaseClientConfig>(c, Json) : null;

    /// <summary>
    /// Saves the user's Firebase project: the service account key (secret, kept in the PC's encrypted vault) and the
    /// google-services.json of the Android app com.pcc.app (only its public ids are kept). Throws with an Italian
    /// message the app shows when a file is not the right one.
    /// </summary>
    public FirebaseClientConfig SetFirebase(string serviceAccountJson, string googleServicesJson)
    {
        JsonElement sa, gs;
        try { sa = JsonDocument.Parse(serviceAccountJson).RootElement.Clone(); }
        catch (JsonException) { throw new ArgumentException("La chiave dell'account di servizio non è un file JSON valido"); }
        try { gs = JsonDocument.Parse(googleServicesJson).RootElement.Clone(); }
        catch (JsonException) { throw new ArgumentException("google-services.json non è un file JSON valido"); }

        if (Str(sa, "type") != "service_account" || Str(sa, "client_email") is null || Str(sa, "private_key") is null || Str(sa, "project_id") is not { } saProject)
            throw new ArgumentException("Il primo file non è la chiave di un account di servizio (Firebase → Impostazioni progetto → Account di servizio → Genera nuova chiave privata)");
        try { using var rsa = RSA.Create(); rsa.ImportFromPem(Str(sa, "private_key")); }
        catch (Exception e) when (e is ArgumentException or CryptographicException) { throw new ArgumentException("La chiave privata dell'account di servizio non è leggibile"); }

        if (!gs.TryGetProperty("project_info", out var info) || Str(info, "project_id") is not { } project || Str(info, "project_number") is not { } sender)
            throw new ArgumentException("Il secondo file non è un google-services.json (Firebase → Impostazioni progetto → App Android)");
        if (project != saProject)
            throw new ArgumentException($"I due file sono di progetti diversi ({saProject} e {project})");
        var app = gs.TryGetProperty("client", out var clients) && clients.ValueKind == JsonValueKind.Array
            ? clients.EnumerateArray().FirstOrDefault(c => c.TryGetProperty("client_info", out var ci) && ci.TryGetProperty("android_client_info", out var ai) && Str(ai, "package_name") == AppPackage)
            : default;
        if (app.ValueKind != JsonValueKind.Object)
            throw new ArgumentException($"In google-services.json manca l'app Android «{AppPackage}»: aggiungila al progetto Firebase con questo nome pacchetto");
        var appId = app.GetProperty("client_info").TryGetProperty("mobilesdk_app_id", out var id) ? id.GetString() : null;
        var apiKey = app.TryGetProperty("api_key", out var keys) && keys.ValueKind == JsonValueKind.Array && keys.GetArrayLength() > 0 ? Str(keys[0], "current_key") : null;
        if (appId is null || apiKey is null) throw new ArgumentException("google-services.json è incompleto (manca l'id dell'app o la chiave API)");

        var config = new FirebaseClientConfig(project, appId, apiKey, sender);
        _vault.Set(AccountKey, sa.GetRawText());
        _vault.Set(ClientKey, JsonSerializer.Serialize(config, Json));
        lock (_lock) { _access = null; LastError = null; }
        return config;
    }

    public void ClearFirebase()
    {
        _vault.Set(AccountKey, null);
        _vault.Set(ClientKey, null);
        _vault.Set(DevicesKey, null);
        lock (_lock) _access = null;
    }

    // ---- Devices ---------------------------------------------------------------------------------------------------

    public IReadOnlyList<PushDevice> Devices()
    {
        try { return _vault.Get(DevicesKey) is { Length: > 0 } d ? JsonSerializer.Deserialize<List<PushDevice>>(d, Json) ?? new() : new List<PushDevice>(); }
        catch (JsonException) { return new List<PushDevice>(); }
    }

    /// <summary>Called by a paired phone with its Firebase token and its own 32-byte key (base64).</summary>
    public void Register(string deviceId, string name, string token, string key)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 4096) throw new ArgumentException("Token Firebase non valido");
        byte[] raw;
        try { raw = Convert.FromBase64String(key ?? ""); } catch (FormatException) { throw new ArgumentException("Chiave non valida"); }
        if (raw.Length != 32) throw new ArgumentException("La chiave deve essere di 32 byte");
        lock (_lock)
        {
            var list = Devices().Where(d => d.DeviceId != deviceId && d.Token != token).ToList();
            list.Add(new PushDevice(deviceId, name, token.Trim(), key!, Time.GetUtcNow()));
            _vault.Set(DevicesKey, JsonSerializer.Serialize(list, Json));
        }
    }

    public bool Unregister(string deviceId)
    {
        lock (_lock)
        {
            var list = Devices().ToList();
            if (list.RemoveAll(d => d.DeviceId == deviceId) == 0) return false;
            _vault.Set(DevicesKey, list.Count == 0 ? null : JsonSerializer.Serialize(list, Json));
            return true;
        }
    }

    public bool IsRegistered(string deviceId) => Devices().Any(d => d.DeviceId == deviceId);

    public JsonObject Status(string? deviceId = null) => new()
    {
        ["configured"] = Configured,
        ["projectId"] = Client?.ProjectId,
        ["devices"] = Devices().Count,
        ["thisDevice"] = deviceId is not null && IsRegistered(deviceId),
        ["lastError"] = LastError,
        ["lastSent"] = LastSent?.ToString("O"),
        ["options"] = JsonSerializer.SerializeToNode(Options, Json),
    };

    // ---- Sending ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// Sends a notification of <paramref name="kind"/> to every registered phone, when the user wants that kind and
    /// (except reminders and questions) it is not the quiet hours. Returns how many phones accepted it. Never throws:
    /// a failure is kept in <see cref="LastError"/>.
    /// </summary>
    public async Task<int> NotifyAsync(string kind, string title, string body, string? tag = null, TimeSpan? ttl = null, CancellationToken ct = default)
    {
        var o = Options;
        if (!o.Allows(kind)) return 0;
        if (!PushKind.IgnoresQuietHours(kind) && o.InQuietHours(Time.GetLocalNow().TimeOfDay)) return 0;
        if (!Configured) { LastError = "Firebase non configurato"; return 0; }
        var devices = Devices();
        if (devices.Count == 0) return 0;

        var sent = 0;
        try
        {
            var token = await AccessTokenAsync(ct);
            var project = Client!.ProjectId;
            foreach (var d in devices)
            {
                var payload = JsonSerializer.SerializeToUtf8Bytes(new
                {
                    kind, title = Cut(title, 120), body = kind == PushKind.Note ? CutBytes(body, MaxNoteBytes) : Cut(body, 1500), tag = tag ?? kind + ":" + Guid.NewGuid().ToString("N")[..8],
                    at = Time.GetUtcNow().ToUnixTimeMilliseconds(),
                });
                var message = new JsonObject
                {
                    ["message"] = new JsonObject
                    {
                        ["token"] = d.Token,
                        ["data"] = new JsonObject { ["v"] = "1", ["e"] = Encrypt(Convert.FromBase64String(d.Key), payload) },
                        ["android"] = new JsonObject { ["priority"] = "HIGH", ["ttl"] = ((int)(ttl ?? TimeSpan.FromHours(6)).TotalSeconds).ToString(CultureInfo.InvariantCulture) + "s" },
                    },
                };
                using var req = new HttpRequestMessage(HttpMethod.Post, $"{FcmBase}/v1/projects/{Uri.EscapeDataString(project)}/messages:send")
                {
                    Content = new StringContent(message.ToJsonString(), Encoding.UTF8, "application/json"),
                };
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var res = await _http.SendAsync(req, ct);
                if (res.IsSuccessStatusCode) { sent++; continue; }
                var text = await res.Content.ReadAsStringAsync(ct);
                if (res.StatusCode == HttpStatusCode.NotFound || text.Contains("UNREGISTERED", StringComparison.Ordinal) || text.Contains("registration-token-not-registered", StringComparison.Ordinal))
                    Unregister(d.DeviceId); // app uninstalled or token replaced: the phone registers again when it connects
                else
                {
                    if (res.StatusCode == HttpStatusCode.Unauthorized) lock (_lock) _access = null;
                    LastError = $"Firebase ha risposto {(int)res.StatusCode}: " + Cut(ErrorText(text), 200);
                }
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException or CryptographicException or JsonException)
        {
            if (ct.IsCancellationRequested) throw;
            LastError = e.Message;
        }
        if (sent > 0) { LastSent = Time.GetUtcNow(); LastError = null; }
        return sent;
    }

    /// <summary>nonce(12) | ciphertext | tag(16), base64: what javax.crypto "AES/GCM/NoPadding" reads on the phone.</summary>
    public static string Encrypt(byte[] key, byte[] plain)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var output = new byte[12 + plain.Length + 16];
        nonce.CopyTo(output, 0);
        using var gcm = new AesGcm(key, 16);
        gcm.Encrypt(nonce, plain, output.AsSpan(12, plain.Length), output.AsSpan(12 + plain.Length, 16), Aad);
        return Convert.ToBase64String(output);
    }

    public static byte[] Decrypt(byte[] key, string data)
    {
        var raw = Convert.FromBase64String(data);
        var plain = new byte[raw.Length - 28];
        using var gcm = new AesGcm(key, 16);
        gcm.Decrypt(raw.AsSpan(0, 12), raw.AsSpan(12, plain.Length), raw.AsSpan(12 + plain.Length, 16), plain, Aad);
        return plain;
    }

    /// <summary>OAuth access token of the service account (signed JWT, RS256), kept until a minute before it expires.</summary>
    private async Task<string> AccessTokenAsync(CancellationToken ct)
    {
        lock (_lock) if (_access is { } a && a.Expires > Time.GetUtcNow().AddMinutes(1)) return a.Token;
        var sa = JsonDocument.Parse(_vault.Get(AccountKey) ?? throw new InvalidOperationException("Firebase non configurato")).RootElement;
        var tokenUri = Str(sa, "token_uri") ?? "https://oauth2.googleapis.com/token";
        var now = Time.GetUtcNow();
        static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var header = B64(JsonSerializer.SerializeToUtf8Bytes(new { alg = "RS256", typ = "JWT" }));
        var claims = B64(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
        {
            ["iss"] = Str(sa, "client_email")!, ["scope"] = Scope, ["aud"] = tokenUri,
            ["iat"] = now.ToUnixTimeSeconds(), ["exp"] = now.AddHours(1).ToUnixTimeSeconds(),
        }));
        using var rsa = RSA.Create();
        rsa.ImportFromPem(Str(sa, "private_key"));
        var signature = B64(rsa.SignData(Encoding.ASCII.GetBytes(header + "." + claims), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        using var res = await _http.PostAsync(tokenUri, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer", ["assertion"] = header + "." + claims + "." + signature,
        }), ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) throw new InvalidOperationException("Accesso a Firebase negato: " + Cut(ErrorText(text), 200));
        var body = JsonDocument.Parse(text).RootElement;
        var token = Str(body, "access_token") ?? throw new InvalidOperationException("Risposta di Google senza token");
        var seconds = body.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s) ? s : 3600;
        lock (_lock) _access = (token, now.AddSeconds(seconds));
        return token;
    }

    private static string ErrorText(string body)
    {
        try
        {
            var root = JsonDocument.Parse(body).RootElement;
            if (root.TryGetProperty("error", out var err))
                return err.ValueKind == JsonValueKind.Object ? Str(err, "message") ?? err.GetRawText() : (Str(root, "error_description") ?? err.ToString());
        }
        catch (JsonException) { }
        return body;
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max].TrimEnd() + "…";

    /// <summary>At most <paramref name="maxBytes"/> in UTF-8 (accents take two bytes), cut between characters.</summary>
    public static string CutBytes(string s, int maxBytes)
    {
        if (Encoding.UTF8.GetByteCount(s) <= maxBytes) return s;
        var n = Math.Min(s.Length, maxBytes);
        while (n > 0 && Encoding.UTF8.GetByteCount(s.AsSpan(0, n)) > maxBytes - 3) n--;
        if (n > 0 && char.IsHighSurrogate(s[n - 1])) n--;
        return s[..n].TrimEnd() + "…";
    }
}
