using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PcControlCenter.Agent.Services;

/// <summary>
/// Aurora's main voice: Gemini text-to-speech with the same free Google AI Studio key as the AI (generateContent with
/// responseModalities AUDIO and a prebuilt voice). The free tier allows few requests a day per TTS model (about 100),
/// so the requests are counted per Google day (midnight Pacific time) and Gemini stops being used
/// <see cref="Margin"/> requests before the limit, or at once when Google answers 429; the caller then uses Elsa.
/// </summary>
public sealed class GeminiVoiceService(string dataDirectory)
{
    public const string DefaultModel = "gemini-3.8-flash-tts";
    public const int DefaultDailyLimit = 100;
    /// <summary>Requests kept unused below the limit, so a sentence never hits the wall mid-answer.</summary>
    public const int Margin = 5;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly string _path = Path.Combine(dataDirectory, "jarvis", "voice-usage.json");
    private readonly object _lock = new();
    private string _day = "";
    private int _used;
    private DateTimeOffset _blockedUntil = DateTimeOffset.MinValue;
    private bool _loaded;

    public sealed class Unavailable(string message) : Exception(message);

    /// <summary>Google's quota day (Pacific time), the day the counter belongs to.</summary>
    public static string GoogleDay(DateTimeOffset now)
    {
        TimeZoneInfo tz;
        try { tz = TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time"); }
        catch (TimeZoneNotFoundException) { tz = TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles"); }
        return TimeZoneInfo.ConvertTime(now, tz).ToString("yyyy-MM-dd");
    }

    /// <summary>Requests used today and whether Gemini can be asked now.</summary>
    public (int Used, bool Available) Usage(int dailyLimit)
    {
        lock (_lock)
        {
            Refresh();
            return (_used, _used < Math.Max(1, dailyLimit - Margin) && DateTimeOffset.UtcNow >= _blockedUntil);
        }
    }

    /// <summary>The spoken audio of <paramref name="text"/> as WAV. Throws <see cref="Unavailable"/> when Gemini shouldn't or can't be used.</summary>
    public async Task<byte[]> SynthesizeAsync(string apiKey, string text, string voice, string? model, int dailyLimit, CancellationToken ct)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(voice, "^[A-Za-z]{2,20}$")) throw new ArgumentException("Voce Gemini non valida");
        model = string.IsNullOrWhiteSpace(model) ? DefaultModel : model.Trim();
        lock (_lock)
        {
            Refresh();
            if (DateTimeOffset.UtcNow < _blockedUntil) throw new Unavailable("limite di Gemini raggiunto");
            if (_used >= Math.Max(1, dailyLimit - Margin)) throw new Unavailable($"usate {_used} richieste vocali Gemini oggi (limite {dailyLimit})");
            _used++;
            Save();
        }
        var body = new JsonObject
        {
            ["contents"] = new JsonArray(new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = text }) }),
            ["generationConfig"] = new JsonObject
            {
                ["responseModalities"] = new JsonArray("AUDIO"),
                ["speechConfig"] = new JsonObject
                {
                    ["voiceConfig"] = new JsonObject { ["prebuiltVoiceConfig"] = new JsonObject { ["voiceName"] = voice } },
                    ["languageCode"] = "it-IT",
                },
            },
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("x-goog-api-key", apiKey);
        HttpResponseMessage res;
        try { res = await Http.SendAsync(req, ct); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new Unavailable("Gemini non raggiungibile: " + e.Message);
        }
        using (res)
        {
            var json = await res.Content.ReadAsStringAsync(ct);
            if (res.StatusCode == HttpStatusCode.TooManyRequests)
            {
                // Per-day quota: no more Gemini until Google's next day. Per-minute: one minute off.
                var perDay = json.Contains("PerDay", StringComparison.OrdinalIgnoreCase);
                lock (_lock) { _blockedUntil = perDay ? NextGoogleDay() : DateTimeOffset.UtcNow.AddMinutes(1); if (perDay) _used = Math.Max(_used, dailyLimit); Save(); }
                throw new Unavailable(perDay ? "limite giornaliero di Gemini raggiunto" : "troppe richieste vocali a Gemini in un minuto");
            }
            if (!res.IsSuccessStatusCode) throw new Unavailable($"Gemini ha risposto {(int)res.StatusCode}: {Short(json)}");
            JsonNode? part;
            try { part = (JsonNode.Parse(json)?["candidates"]?[0]?["content"]?["parts"] as JsonArray)?.FirstOrDefault(p => p?["inlineData"] is not null)?["inlineData"]; }
            catch (JsonException) { part = null; }
            var data = part?["data"]?.GetValue<string>();
            if (string.IsNullOrEmpty(data)) throw new Unavailable("Gemini non ha mandato audio");
            var bytes = Convert.FromBase64String(data);
            return IsWav(bytes) ? bytes : Wav(bytes, SampleRate(part?["mimeType"]?.GetValue<string>()));
        }
    }

    private static string Short(string s) => s.Length > 200 ? s[..200] : s;

    private static bool IsWav(byte[] b) => b.Length > 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F';

    /// <summary>"audio/L16;codec=pcm;rate=24000" → 24000.</summary>
    public static int SampleRate(string? mime)
    {
        var m = mime is null ? null : System.Text.RegularExpressions.Regex.Match(mime, @"rate=(\d+)");
        return m is { Success: true } ? int.Parse(m.Groups[1].Value) : 24000;
    }

    /// <summary>16-bit mono little-endian PCM wrapped in a RIFF header, so the phone's player can read it.</summary>
    public static byte[] Wav(byte[] pcm, int rate)
    {
        using var ms = new MemoryStream(44 + pcm.Length);
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8.ToArray()); w.Write(36 + pcm.Length); w.Write("WAVE"u8.ToArray());
        w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8.ToArray()); w.Write(pcm.Length); w.Write(pcm);
        w.Flush();
        return ms.ToArray();
    }

    private static DateTimeOffset NextGoogleDay()
    {
        var now = DateTimeOffset.UtcNow;
        var today = GoogleDay(now);
        var t = now;
        while (GoogleDay(t) == today) t = t.AddMinutes(15);
        return t;
    }

    private void Refresh()
    {
        if (!_loaded)
        {
            _loaded = true;
            try
            {
                if (File.Exists(_path) && JsonNode.Parse(File.ReadAllText(_path)) is JsonObject o)
                {
                    _day = o["day"]?.GetValue<string>() ?? "";
                    _used = o["used"]?.GetValue<int>() ?? 0;
                    if (DateTimeOffset.TryParse(o["blockedUntil"]?.GetValue<string>(), out var b)) _blockedUntil = b;
                }
            }
            catch (Exception e) when (e is IOException or JsonException or InvalidOperationException or FormatException) { }
        }
        var day = GoogleDay(DateTimeOffset.UtcNow);
        if (day != _day) { _day = day; _used = 0; }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, new JsonObject { ["day"] = _day, ["used"] = _used, ["blockedUntil"] = _blockedUntil.ToString("O") }.ToJsonString());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
