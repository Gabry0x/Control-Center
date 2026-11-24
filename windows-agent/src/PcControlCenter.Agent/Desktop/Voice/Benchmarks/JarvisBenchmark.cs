using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using PcControlCenter.Agent.Services;
using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Agent.Desktop.Voice.Benchmarks;

/// <summary>Reports only real Agent process samples and timings recorded by the live voice pipeline.</summary>
public sealed class JarvisBenchmark
{
    private const int MaxSamples = 4;
    private static readonly TimeSpan SampleInterval = TimeSpan.FromMilliseconds(250);
    private readonly ILogger<JarvisBenchmark> _log;
    private readonly JarvisAssistant _jarvis;
    private readonly JarvisSettingsStore _settings;
    private readonly JarvisVoiceServiceOptimized? _voice;
    private readonly JarvisDiagnostics? _diagnostics;

    public JarvisBenchmark(JarvisAssistant jarvis, JarvisSettingsStore settings, AgentOptions agent,
        ILogger<JarvisBenchmark> log, JarvisVoiceServiceOptimized? voice = null, JarvisDiagnostics? diagnostics = null)
    {
        _jarvis = jarvis;
        _settings = settings;
        _log = log;
        _voice = voice;
        _diagnostics = voice?.DiagnosticsService ?? diagnostics;
    }

    public Task<BenchmarkReport> RunFullBenchmarkAsync(CancellationToken ct = default) => RunReportAsync(ct);
    public Task<BenchmarkReport> RunQuickBenchmarkAsync(CancellationToken ct = default) => RunReportAsync(ct);

    private async Task<BenchmarkReport> RunReportAsync(CancellationToken ct)
    {
        EnsureAgentRunning();
        var report = new BenchmarkReport { Timestamp = DateTimeOffset.UtcNow, Environment = CaptureEnvironment() };
        report.Standby = await MeasureStateAsync(JarvisState.Standby, ct);
        report.Listening = await MeasureStateAsync(JarvisState.Listening, ct);

        var recorded = _diagnostics?.GetSnapshot().RecentMetrics ?? Array.Empty<JarvisDiagnostics.PipelineMetric>();
        report.Transcription = FromRecorded(recorded, "transcribe");
        report.LlmResponse = FromRecorded(recorded, "llm");
        report.ToolExecution = FromRecorded(recorded, "execute");
        report.TtsGeneration = FromRecorded(recorded, "tts");
        report.EndToEnd = FromRecorded(recorded, "total");
        report.WakeWordDetection = Unavailable("No wake-trigger event timestamp is recorded by the recognizer.");
        report.TtsFirstAudio = Unavailable("No true first-audio/playback-start event is instrumented.");
        report.Summary = GenerateSummary(report);
        return report;
    }

    private void EnsureAgentRunning()
    {
        if (_voice is null || !_voice.IsRunning || _diagnostics is null)
            throw new InvalidOperationException("Benchmark unavailable: invoke the endpoint in the running Agent process with its registered voice service.");
    }

    private async Task<MemoryMeasurement> MeasureStateAsync(JarvisState expected, CancellationToken ct)
    {
        var result = new MemoryMeasurement { State = expected.ToString(), Unit = "MB" };
        if (!_voice!.IsRunning || _jarvis.State != expected)
        {
            result.Available = false;
            result.Description = $"Unavailable: live state is {_jarvis.State}; expected {expected}. No state was forced.";
            return result;
        }

        using var process = Process.GetCurrentProcess();
        var previousCpu = process.TotalProcessorTime;
        var previousWall = Stopwatch.GetTimestamp();
        for (var i = 0; i < MaxSamples && _jarvis.State == expected; i++)
        {
            await Task.Delay(SampleInterval, ct);
            if (_jarvis.State != expected) break;
            process.Refresh();
            var nowWall = Stopwatch.GetTimestamp();
            var nowCpu = process.TotalProcessorTime;
            var elapsedSeconds = (nowWall - previousWall) / (double)Stopwatch.Frequency;
            var cpuSeconds = (nowCpu - previousCpu).TotalSeconds;
            result.WorkingSetSamplesMB.Add(process.WorkingSet64 / 1048576d);
            result.PrivateBytesSamplesMB.Add(process.PrivateMemorySize64 / 1048576d);
            result.CpuPercentSamples.Add(elapsedSeconds <= 0 ? 0 : cpuSeconds / elapsedSeconds / Environment.ProcessorCount * 100d);
            previousCpu = nowCpu;
            previousWall = nowWall;
        }

        result.Available = result.WorkingSetSamplesMB.Count > 0;
        result.Description = result.Available
            ? $"Actual Agent process measurements while observed in {expected}; {SampleInterval.TotalMilliseconds:0}ms interval, max {MaxSamples} samples."
            : $"Unavailable: Agent left {expected} before a sample was captured.";
        return result;
    }

    private static LatencyMeasurement FromRecorded(IEnumerable<JarvisDiagnostics.PipelineMetric> all, string stage)
    {
        var items = all.Where(m => m.Stage == stage).ToArray();
        if (items.Length == 0) return Unavailable($"No recorded '{stage}' stage samples in the live voice diagnostics.");
        var durations = items.Select(m => m.DurationMs).ToArray();
        return new LatencyMeasurement
        {
            Available = true,
            SamplesMs = durations,
            MinMs = durations.Min(), MaxMs = durations.Max(), AvgMs = durations.Average(),
            StdDevMs = CalculateStdDev(durations),
            Timestamps = items.Select(m => m.Timestamp).ToArray(),
            Description = $"Recorded live voice pipeline stage '{stage}' ({items.Length} samples)."
        };
    }

    private static LatencyMeasurement Unavailable(string reason) => new() { Available = false, Description = "Unavailable: " + reason };

    private BenchmarkEnvironment CaptureEnvironment() => new()
    {
        OsVersion = Environment.OSVersion.Version.ToString(),
        ProcessorCount = Environment.ProcessorCount,
        TotalPhysicalMemoryGB = Math.Round(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1073741824d, 1),
        DotNetVersion = RuntimeInformation.FrameworkDescription,
        Is64Bit = Environment.Is64BitProcess,
        WhisperModel = _settings.Options.WhisperModel,
        LlmModel = _settings.Options.Model,
        LlmBaseUrl = _settings.Options.BaseUrl
    };

    private static double CalculateStdDev(double[] values)
    {
        if (values.Length < 2) return 0;
        var avg = values.Average();
        return Math.Sqrt(values.Sum(v => Math.Pow(v - avg, 2)) / (values.Length - 1));
    }

    private static string GenerateSummary(BenchmarkReport report) => $"""
        JARVIS live benchmark (recorded metrics only):
        - Standby samples: {report.Standby.WorkingSetSamplesMB.Count} (private bytes and working set reported separately)
        - Listening samples: {report.Listening.WorkingSetSamplesMB.Count}
        - Transcription: {Format(report.Transcription)}
        - LLM: {Format(report.LlmResponse)}
        - Tools: {Format(report.ToolExecution)}
        - TTS completion: {Format(report.TtsGeneration)}
        - Total pipeline: {Format(report.EndToEnd)}
        - Wake-trigger latency: unavailable (no event timestamp)
        - TTS-to-first-audio: unavailable (no event instrumentation)
        """;

    private static string Format(LatencyMeasurement m) => m.Available ? $"{m.AvgMs:F0} ms avg, n={m.SamplesMs.Length}" : "unavailable";
}

public sealed class BenchmarkReport
{
    public DateTimeOffset Timestamp { get; set; }
    public BenchmarkEnvironment Environment { get; set; } = new();
    public WarmupResult? Warmup { get; set; }
    public MemoryMeasurement Standby { get; set; } = new();
    public MemoryMeasurement Listening { get; set; } = new();
    public LatencyMeasurement Transcription { get; set; } = new();
    public LatencyMeasurement LlmResponse { get; set; } = new();
    public LatencyMeasurement ToolExecution { get; set; } = new();
    public LatencyMeasurement TtsGeneration { get; set; } = new();
    public LatencyMeasurement EndToEnd { get; set; } = new();
    public LatencyMeasurement WakeWordDetection { get; set; } = new();
    public LatencyMeasurement TtsFirstAudio { get; set; } = new();
    public string Summary { get; set; } = "";
    public string ToJson() => JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
    public void SaveToFile(string path) => File.WriteAllText(path, ToJson());
}

public sealed class BenchmarkEnvironment
{
    public string OsVersion { get; set; } = "";
    public int ProcessorCount { get; set; }
    public double TotalPhysicalMemoryGB { get; set; }
    public string DotNetVersion { get; set; } = "";
    public bool Is64Bit { get; set; }
    public string WhisperModel { get; set; } = "";
    public string LlmModel { get; set; } = "";
    public string LlmBaseUrl { get; set; } = "";
}

public sealed class WarmupResult { public long DurationMs { get; set; } public double MemoryDeltaMB { get; set; } }

public sealed class MemoryMeasurement
{
    public bool Available { get; set; }
    public string State { get; set; } = "";
    public List<double> WorkingSetSamplesMB { get; set; } = new();
    public List<double> PrivateBytesSamplesMB { get; set; } = new();
    public List<double> CpuPercentSamples { get; set; } = new();
    public string Unit { get; set; } = "MB";
    public string Description { get; set; } = "";
}

public sealed class LatencyMeasurement
{
    public bool Available { get; set; }
    public double[] SamplesMs { get; set; } = Array.Empty<double>();
    public double? MinMs { get; set; }
    public double? MaxMs { get; set; }
    public double? AvgMs { get; set; }
    public double? StdDevMs { get; set; }
    public DateTimeOffset[] Timestamps { get; set; } = Array.Empty<DateTimeOffset>();
    public string Unit { get; set; } = "ms";
    public string Description { get; set; } = "";
}
