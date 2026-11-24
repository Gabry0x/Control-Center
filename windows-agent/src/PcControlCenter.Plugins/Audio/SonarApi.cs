using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace PcControlCenter.Plugins.Audio;

/// <summary>Volume and mute of one Sonar channel; volume 0–1 as Sonar reports it.</summary>
public sealed record SonarChannelState(double Volume, bool Muted);

/// <summary>An EQ preset ("config") of a Sonar virtual device.</summary>
public sealed record SonarPreset(string Id, string Name, string Device);

public sealed record SonarState(string Mode, IReadOnlyDictionary<string, SonarChannelState> Channels, IReadOnlyDictionary<string, SonarPreset> Selected);

/// <summary>
/// SteelSeries Sonar's local web API. Device names are Sonar's: master, game, chatRender, media, aux, chatCapture.
/// Methods return null/false when Sonar is not running, so callers can fall back to the Windows audio devices.
/// </summary>
public interface ISonarApi
{
    Task<SonarState?> GetStateAsync(CancellationToken ct);
    Task<IReadOnlyList<SonarPreset>?> GetPresetsAsync(CancellationToken ct);
    Task<bool> SetVolumeAsync(string device, double volume, CancellationToken ct);
    Task<bool> SetMuteAsync(string device, bool muted, CancellationToken ct);
    Task<bool> SelectPresetAsync(string presetId, CancellationToken ct);
}

/// <summary>
/// Client for the HTTP API that SteelSeries GG runs on localhost. It is not officially documented: the address is
/// discovered from GG's coreProps.json → GG's /subApps → Sonar's webServerAddress, and the endpoints are the ones the
/// Sonar UI uses (volumeSettings, configs). Only loopback addresses are ever contacted.
/// </summary>
public sealed class SonarHttpApi : ISonarApi, IDisposable
{
    public static string DefaultCorePropsPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SteelSeries", "GG", "coreProps.json");

    private readonly string _corePropsPath;
    private readonly HttpClient _http;
    private string? _base;
    private readonly SemaphoreSlim _discover = new(1, 1);

    public SonarHttpApi(string corePropsPath, HttpMessageHandler? handler = null)
    {
        _corePropsPath = corePropsPath;
        // GG serves /subApps over HTTPS with a self-signed certificate. Accepting it is safe because only loopback
        // hosts are contacted (checked in IsLoopback before every request).
        _http = new HttpClient(handler ?? new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, _, _, _) => true })
        { Timeout = TimeSpan.FromSeconds(4) };
    }

    public void Dispose() => _http.Dispose();

    private static bool IsLoopback(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.IsLoopback || u.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase));

    private async Task<string?> BaseAsync(CancellationToken ct)
    {
        if (_base is not null) return _base;
        await _discover.WaitAsync(ct);
        try
        {
            if (_base is not null) return _base;
            if (!File.Exists(_corePropsPath)) return null;
            using var props = JsonDocument.Parse(await File.ReadAllTextAsync(_corePropsPath, ct));
            if (!props.RootElement.TryGetProperty("ggEncryptedAddress", out var gg) || gg.GetString() is not { Length: > 0 } ggAddress) return null;
            var subAppsUrl = $"https://{ggAddress}/subApps";
            if (!IsLoopback(subAppsUrl)) return null;
            using var subApps = JsonDocument.Parse(await _http.GetStringAsync(subAppsUrl, ct));
            if (!subApps.RootElement.TryGetProperty("subApps", out var apps) || !apps.TryGetProperty("sonar", out var sonar)) return null;
            if (sonar.TryGetProperty("isRunning", out var running) && running.ValueKind == JsonValueKind.False) return null;
            if (!sonar.TryGetProperty("metadata", out var meta) || meta.ValueKind != JsonValueKind.Object) return null;
            var address = meta.TryGetProperty("webServerAddress", out var w) ? w.GetString() : null;
            if (string.IsNullOrEmpty(address) || !IsLoopback(address)) return null;
            return _base = address.TrimEnd('/');
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or IOException or TaskCanceledException) { return null; }
        finally { _discover.Release(); }
    }

    /// <summary>Runs a request against Sonar; if Sonar restarted (new port), rediscovers once and retries.</summary>
    private async Task<T?> Call<T>(Func<string, Task<T>> request, CancellationToken ct) where T : class
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var b = await BaseAsync(ct);
            if (b is null) return null;
            try { return await request(b); }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested) { _base = null; }
        }
        return null;
    }

    private Task<JsonDocument?> GetJson(string path, CancellationToken ct) =>
        Call(async b => JsonDocument.Parse(await _http.GetStringAsync(b + path, ct)), ct);

    private async Task<bool> Put(string path, CancellationToken ct) =>
        await Call(async b => { using var r = await _http.PutAsync(b + path, null, ct); return r.IsSuccessStatusCode ? "ok" : "rejected"; }, ct) == "ok";

    public async Task<SonarState?> GetStateAsync(CancellationToken ct)
    {
        using var modeDoc = await GetJson("/mode", ct);
        if (modeDoc is null) return null;
        var mode = modeDoc.RootElement.ValueKind == JsonValueKind.String ? modeDoc.RootElement.GetString() ?? "classic" : "classic";
        var streamer = mode == "stream";
        using var vol = await GetJson(streamer ? "/volumeSettings/streamer" : "/volumeSettings/classic", ct);
        if (vol is null) return null;

        var channels = new Dictionary<string, SonarChannelState>();
        SonarChannelState? Read(JsonElement e)
        {
            // classic: { "classic": {volume, muted} }; streamer: { "stream": { "monitoring": {volume, muted} } }
            var node = streamer
                ? (e.TryGetProperty("stream", out var s) && s.TryGetProperty("monitoring", out var m) ? m : default)
                : (e.TryGetProperty("classic", out var c) ? c : default);
            if (node.ValueKind != JsonValueKind.Object) return null;
            var v = node.TryGetProperty("volume", out var vv) && vv.TryGetDouble(out var d) ? d : 0;
            var muted = node.TryGetProperty("muted", out var mm) && mm.ValueKind == JsonValueKind.True;
            return new SonarChannelState(v, muted);
        }
        if (vol.RootElement.TryGetProperty("masters", out var masters) && Read(masters) is { } master) channels["master"] = master;
        if (vol.RootElement.TryGetProperty("devices", out var devices))
            foreach (var dev in devices.EnumerateObject())
                if (Read(dev.Value) is { } st) channels[dev.Name] = st;

        var selected = new Dictionary<string, SonarPreset>();
        using var sel = await GetJson("/configs/selected", ct);
        if (sel?.RootElement.ValueKind == JsonValueKind.Array)
            foreach (var p in ParsePresets(sel.RootElement)) selected[p.Device] = p;
        return new SonarState(mode, channels, selected);
    }

    public async Task<IReadOnlyList<SonarPreset>?> GetPresetsAsync(CancellationToken ct)
    {
        using var doc = await GetJson("/configs", ct);
        return doc?.RootElement.ValueKind == JsonValueKind.Array ? ParsePresets(doc.RootElement) : null;
    }

    private static List<SonarPreset> ParsePresets(JsonElement array) => array.EnumerateArray()
        .Where(p => p.TryGetProperty("id", out _) && p.TryGetProperty("name", out _) && p.TryGetProperty("virtualAudioDevice", out _))
        .Select(p => new SonarPreset(p.GetProperty("id").GetString() ?? "", p.GetProperty("name").GetString() ?? "", p.GetProperty("virtualAudioDevice").GetString() ?? ""))
        .Where(p => p.Id.Length > 0)
        .ToList();

    public async Task<bool> SetVolumeAsync(string device, double volume, CancellationToken ct)
    {
        var v = Math.Clamp(volume, 0, 1).ToString("0.###", CultureInfo.InvariantCulture);
        var mode = await ModeAsync(ct);
        if (mode is null) return false;
        return await Put(mode == "stream" ? $"/volumeSettings/streamer/monitoring/{device}/volume/{v}" : $"/volumeSettings/classic/{device}/Volume/{v}", ct);
    }

    public async Task<bool> SetMuteAsync(string device, bool muted, CancellationToken ct)
    {
        var m = muted ? "true" : "false";
        var mode = await ModeAsync(ct);
        if (mode is null) return false;
        return await Put(mode == "stream" ? $"/volumeSettings/streamer/monitoring/{device}/isMuted/{m}" : $"/volumeSettings/classic/{device}/Mute/{m}", ct);
    }

    public Task<bool> SelectPresetAsync(string presetId, CancellationToken ct) =>
        Guid.TryParse(presetId, out var id) ? Put($"/configs/{id}/select", ct) : Task.FromResult(false);

    private async Task<string?> ModeAsync(CancellationToken ct)
    {
        using var doc = await GetJson("/mode", ct);
        return doc is null ? null : doc.RootElement.ValueKind == JsonValueKind.String ? doc.RootElement.GetString() : "classic";
    }
}
