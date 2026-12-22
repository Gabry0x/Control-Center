using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json;

namespace PcControlCenter.Core.Platform;

/// <summary>One sensor read from LibreHardwareMonitor. <see cref="Type"/> is LHM's SensorType ("Temperature", "Fan", "Load", "Voltage", "Power", "Clock", "SmallData", …).</summary>
public sealed record LhmSensor(string Name, string Type, double Value);

/// <summary>A hardware node (CPU, GPU, disk, motherboard chip…) with its sensors. <see cref="Kind"/> is cpu|gpu|storage|motherboard|memory|cooler|network|psu|battery|other.</summary>
public sealed record LhmHardware(string Name, string Kind, IReadOnlyList<LhmSensor> Sensors)
{
    public IEnumerable<LhmSensor> OfType(string type) => Sensors.Where(s => s.Type == type);

    /// <summary>The one temperature that stands for this part (GPU core, drive's composite value…); null when it has none.</summary>
    public LhmSensor? MainTemperature
    {
        get
        {
            var temps = OfType("Temperature").ToList();
            var preferred = Kind switch
            {
                "cpu" => new[] { "CPU Package", "Core (Tctl/Tdie)", "Tctl/Tdie", "Tdie", "Tctl", "Package", "Core Max", "Core Average", "CPU Cores" },
                "gpu" => new[] { "GPU Core", "GPU Temperature" },
                "storage" => new[] { "Composite Temperature", "Temperature", "Temperature #1", "Drive Temperature" },
                _ => Array.Empty<string>(),
            };
            foreach (var name in preferred)
                if (temps.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } hit) return hit;
            return temps.FirstOrDefault();
        }
    }
}

/// <summary>Everything LibreHardwareMonitor's web server reported, plus the few values the dashboard shows on its own.</summary>
public sealed record LhmReport(IReadOnlyList<LhmHardware> Hardware)
{
    public IEnumerable<LhmHardware> OfKind(string kind) => Hardware.Where(h => h.Kind == kind);

    public double? CpuTemperature => Pick(OfKind("cpu").SelectMany(h => h.OfType("Temperature")),
        "CPU Package", "Core (Tctl/Tdie)", "Tctl/Tdie", "Tdie", "Tctl", "Package", "Core Max", "Core Average", "CPU Cores");

    public double? CpuPower => Pick(OfKind("cpu").SelectMany(h => h.OfType("Power")), "CPU Package", "Package");

    /// <summary>The dedicated GPU when there is one (an iGPU next to it often reports no temperature).</summary>
    public LhmHardware? MainGpu => OfKind("gpu")
        .OrderByDescending(g => g.OfType("Temperature").Any())
        .ThenByDescending(g => !g.Name.Contains("Intel", StringComparison.OrdinalIgnoreCase) && !g.Name.Contains("Radeon(TM) Graphics", StringComparison.OrdinalIgnoreCase))
        .FirstOrDefault();

    public double? GpuTemperature => MainGpu is { } g ? Pick(g.OfType("Temperature"), "GPU Core", "GPU Temperature") : null;
    public double? GpuHotSpot => MainGpu is { } g ? Pick(g.OfType("Temperature").Where(s => s.Name.Contains("Hot", StringComparison.OrdinalIgnoreCase)), "GPU Hot Spot") : null;
    public double? GpuLoad => MainGpu is { } g ? Pick(g.OfType("Load"), "GPU Core", "D3D 3D") : null;
    public double? GpuMemoryUsedMb => MainGpu is { } g ? Pick(g.OfType("SmallData").Where(s => s.Name.Contains("Used", StringComparison.OrdinalIgnoreCase)), "GPU Memory Used", "D3D Dedicated Memory Used") : null;
    public double? GpuPower => MainGpu is { } g ? Pick(g.OfType("Power"), "GPU Package", "GPU Power", "GPU Core") : null;

    public bool HasAnyTemperature => Hardware.Any(h => h.OfType("Temperature").Any());

    /// <summary>The sensor named first in <paramref name="preferred"/>, else the first one; null when there is none.</summary>
    private static double? Pick(IEnumerable<LhmSensor> sensors, params string[] preferred)
    {
        var list = sensors.ToList();
        foreach (var name in preferred)
            if (list.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } hit) return hit.Value;
        return list.Count > 0 ? list[0].Value : null;
    }
}

/// <summary>
/// Parses LibreHardwareMonitor's <c>data.json</c> (Options → Remote Web Server). The tree is
/// computer → hardware (→ sub-hardware, e.g. the Super I/O chip under the motherboard) → sensor group ("Temperatures") → sensor.
/// Recent versions add Type/SensorId/HardwareId and RawValue (always °C and plain numbers); older ones only give a formatted
/// string in the PC's language ("45,0 °C"), so both are handled.
/// </summary>
public static class LhmParser
{
    public static LhmReport Parse(JsonElement root)
    {
        var hardware = new List<LhmHardware>();
        Walk(root, null, hardware);
        return new LhmReport(hardware);
    }

    public static LhmReport Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return Parse(doc.RootElement);
    }

    private static void Walk(JsonElement node, string? parentGroup, List<LhmHardware> output)
    {
        if (!node.TryGetProperty("Children", out var children) || children.ValueKind != JsonValueKind.Array) return;
        if (IsHardware(node))
        {
            var sensors = new List<LhmSensor>();
            foreach (var group in children.EnumerateArray())
            {
                if (IsHardware(group)) { Walk(group, null, output); continue; }
                var groupName = Str(group, "Text");
                if (!group.TryGetProperty("Children", out var leaves) || leaves.ValueKind != JsonValueKind.Array) continue;
                foreach (var leaf in leaves.EnumerateArray())
                    if (ReadSensor(leaf, groupName) is { } s) sensors.Add(s);
            }
            if (sensors.Count > 0) output.Add(new LhmHardware(Str(node, "Text") ?? "?", KindOf(node), sensors));
            return;
        }
        foreach (var child in children.EnumerateArray()) Walk(child, Str(node, "Text"), output);
    }

    private static readonly string[] HardwareImages =
        { "cpu.png", "nvidia.png", "ati.png", "amd.png", "intel.png", "hdd.png", "mainboard.png", "chip.png", "ram.png", "nic.png", "power-supply.png", "battery.png", "powermonitor.png", "bigng.png" };

    /// <summary>A hardware node carries HardwareId (new versions) or a hardware icon, and has sensor groups under it.</summary>
    private static bool IsHardware(JsonElement node)
    {
        if (node.TryGetProperty("HardwareId", out _)) return true;
        if (node.TryGetProperty("SensorId", out _)) return false;
        var image = Str(node, "ImageURL") ?? "";
        if (!HardwareImages.Any(i => image.EndsWith(i, StringComparison.OrdinalIgnoreCase))) return false;
        // Sensor groups hold leaves; the computer node holds hardware. A hardware node's children are groups of leaves.
        return node.TryGetProperty("Children", out var ch) && ch.ValueKind == JsonValueKind.Array && ch.EnumerateArray().Any(g =>
            g.TryGetProperty("Children", out var leaves) && leaves.ValueKind == JsonValueKind.Array &&
            leaves.EnumerateArray().Any(l => !string.IsNullOrWhiteSpace(Str(l, "Value"))));
    }

    private static string KindOf(JsonElement node)
    {
        var id = (Str(node, "HardwareId") ?? "").ToLowerInvariant();
        var image = (Str(node, "ImageURL") ?? "").ToLowerInvariant();
        if (id.Contains("cpu") || image.EndsWith("cpu.png")) return "cpu";
        if (id.StartsWith("/gpu") || image.EndsWith("nvidia.png") || image.EndsWith("ati.png") || image.EndsWith("amd.png") || image.EndsWith("intel.png")) return "gpu";
        if (id.StartsWith("/hdd") || id.StartsWith("/nvme") || id.StartsWith("/ssd") || id.StartsWith("/storage") || image.EndsWith("hdd.png")) return "storage";
        if (id.StartsWith("/motherboard") || id.StartsWith("/lpc") || image.EndsWith("mainboard.png") || image.EndsWith("chip.png")) return "motherboard";
        if (id.StartsWith("/ram") || id.StartsWith("/memory") || image.EndsWith("ram.png")) return "memory";
        if (id.StartsWith("/nic") || image.EndsWith("nic.png")) return "network";
        if (id.StartsWith("/psu") || image.EndsWith("power-supply.png")) return "psu";
        if (id.StartsWith("/battery") || image.EndsWith("battery.png")) return "battery";
        if (image.EndsWith("fan.png")) return "cooler";
        return "other";
    }

    private static readonly Dictionary<string, string> GroupTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Temperatures"] = "Temperature", ["Fans"] = "Fan", ["Load"] = "Load", ["Voltages"] = "Voltage", ["Powers"] = "Power",
        ["Clocks"] = "Clock", ["Controls"] = "Control", ["Data"] = "Data", ["SmallData"] = "SmallData", ["Currents"] = "Current",
        ["Levels"] = "Level", ["Factors"] = "Factor", ["Throughput"] = "Throughput", ["Flows"] = "Flow", ["Energy"] = "Energy",
    };

    // LHM lists fixed thresholds among the temperatures ("Warning Temperature", "Critical Composite Temperature",
    // "Thermal Sensor High Limit", "Core #1 Distance to TjMax"…): none of them is how hot the part is now.
    private static readonly System.Text.RegularExpressions.Regex NotAReading =
        new("Warning|Critical|Limit|Threshold|Resolution|Distance to", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private static LhmSensor? ReadSensor(JsonElement leaf, string? group)
    {
        var name = Str(leaf, "Text");
        var formatted = Str(leaf, "Value");
        if (string.IsNullOrWhiteSpace(name)) return null;
        var type = Str(leaf, "Type") ?? (group is not null && GroupTypes.TryGetValue(group, out var t) ? t : group ?? "Unknown");

        double? value = null;
        if (leaf.TryGetProperty("RawValue", out var raw) && raw.ValueKind == JsonValueKind.Number && raw.TryGetDouble(out var r)) value = r;
        else if (!string.IsNullOrWhiteSpace(formatted)) value = ParseFormatted(formatted);
        if (value is not double v || !double.IsFinite(v)) return null; // "-" / empty while a sensor warms up
        if (type == "Temperature" && NotAReading.IsMatch(name)) return null;
        return new LhmSensor(name, type, v);
    }

    /// <summary>"45,0 °C" / "1.250 V" / "1200 RPM" / "113.0 °F" → number (°F turned into °C).</summary>
    public static double? ParseFormatted(string s)
    {
        var text = s.Trim();
        var end = 0;
        while (end < text.Length && (char.IsDigit(text[end]) || text[end] is ',' or '.' or '-' or '+')) end++;
        if (end == 0) return null;
        var number = text[..end].Replace(',', '.');
        if (number.Count(c => c == '.') > 1) return null;
        if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return null;
        return text.EndsWith("°F", StringComparison.Ordinal) ? (v - 32) * 5 / 9 : v;
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
}

/// <summary>Result of one look at LibreHardwareMonitor: the data, or a status code with a hint in Italian for the user.</summary>
public sealed record LhmResult(LhmReport? Report, string Status, string? Hint)
{
    public bool Ok => Report is not null;
}

/// <summary>
/// Reads LibreHardwareMonitor's web server (default http://localhost:8085/data.json). Cheap on purpose: one short request,
/// parsed and dropped; a missing server is retried only every <see cref="RetryWhenMissing"/> instead of on every sample, and
/// the reason it is missing (not running, web server off, password set, not run as administrator) is turned into a clear hint.
/// </summary>
public sealed class LibreHardwareMonitorClient : IDisposable
{
    public const string DefaultUrl = "http://localhost:8085/data.json";
    public const string DownloadUrl = "https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases";
    public static readonly TimeSpan RetryWhenMissing = TimeSpan.FromSeconds(30);

    private readonly HttpClient _http;
    private readonly Uri _url;
    private readonly Func<bool> _isRunning;
    private readonly TimeProvider _time;
    private LhmResult _last;
    private DateTimeOffset _lastAt = DateTimeOffset.MinValue;

    public LibreHardwareMonitorClient(string? url = null, HttpMessageHandler? handler = null, Func<bool>? isRunning = null, TimeProvider? time = null)
    {
        _url = new Uri(string.IsNullOrWhiteSpace(url) ? DefaultUrl : url);
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(2);
        _isRunning = isRunning ?? IsProcessRunning;
        _time = time ?? TimeProvider.System;
        _last = new LhmResult(null, "unknown", null);
    }

    public Uri Url => _url;

    /// <summary>The latest reading; asks the server again when the last answer is older than <paramref name="maxAge"/> (or than the retry delay after a failure).</summary>
    public async Task<LhmResult> ReadAsync(TimeSpan maxAge, CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        var wait = _last.Ok ? maxAge : RetryWhenMissing;
        if (_lastAt != DateTimeOffset.MinValue && now - _lastAt < wait) return _last;
        _last = await FetchAsync(ct);
        _lastAt = _time.GetUtcNow();
        return _last;
    }

    private async Task<LhmResult> FetchAsync(CancellationToken ct)
    {
        try
        {
            using var response = await _http.GetAsync(_url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                return new(null, "auth_required", "Il server web di LibreHardwareMonitor chiede una password. In LibreHardwareMonitor apri Options → Remote Web Server → Authentication e toglila (il server resta raggiungibile solo dalla rete di casa).");
            if (!response.IsSuccessStatusCode)
                return new(null, "bad_response", $"LibreHardwareMonitor ha risposto {(int)response.StatusCode} su {_url}. Controlla in Options → Remote Web Server che la porta sia {_url.Port}.");
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var report = LhmParser.Parse(doc.RootElement);
            if (report.Hardware.Count == 0)
                return new(null, "no_data", "LibreHardwareMonitor risponde ma non elenca nessun componente. Riavvialo come amministratore.");
            return new(report, "ok", report.CpuTemperature is null
                ? "LibreHardwareMonitor non vede la temperatura della CPU: chiudilo e riaprilo con «Esegui come amministratore»."
                : null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (JsonException)
        {
            return new(null, "bad_response", $"Su {_url} non risponde LibreHardwareMonitor (dati non validi). Controlla la porta in Options → Remote Web Server.");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            bool running;
            try { running = _isRunning(); } catch { running = false; }
            return running
                ? new(null, "web_server_off", $"LibreHardwareMonitor è aperto ma il suo server web è spento. In LibreHardwareMonitor apri Options → Remote Web Server → Run (porta {_url.Port}).")
                : new(null, "not_running", $"LibreHardwareMonitor non è avviato. Aprilo come amministratore e attiva Options → Remote Web Server → Run (porta {_url.Port}); per averlo sempre spunta anche Run On Windows Startup e Start Minimized. Si scarica da {DownloadUrl}.");
        }
    }

    private static bool IsProcessRunning()
    {
        var found = Process.GetProcessesByName("LibreHardwareMonitor");
        try { return found.Length > 0; }
        finally { foreach (var p in found) p.Dispose(); }
    }

    public void Dispose() => _http.Dispose();
}
