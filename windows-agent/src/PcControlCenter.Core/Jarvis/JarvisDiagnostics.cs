using System.Collections.Concurrent;

namespace PcControlCenter.Core.Jarvis;

/// <summary>
/// Real measurements of the JARVIS pipeline (no estimates): per-stage timings, request outcomes and operations trace.
/// Read by /jarvis/diagnostics.
/// </summary>
public sealed class JarvisDiagnostics
{
    private readonly ConcurrentQueue<PipelineMetric> _metrics = new();
    private readonly ConcurrentQueue<OperationTrace> _trace = new();
    private readonly object _lock = new();
    private long _totalRequests, _successfulRequests, _failedRequests, _localRequests, _aiRequests;
    private double _avgLatencyMs;
    private double? _lastLatencyMs;
    private long _invalidToolCalls;

    public void RecordMetric(PipelineMetric metric)
    {
        _metrics.Enqueue(metric);
        while (_metrics.Count > 500) _metrics.TryDequeue(out _);
    }

    public void Stage(string stage, double ms, bool success = true) =>
        RecordMetric(new PipelineMetric(stage, ms, success, ms, DateTimeOffset.UtcNow));

    public void RecordRequestOutcome(bool success, double latencyMs, bool local = false)
    {
        lock (_lock)
        {
            _totalRequests++;
            if (success) _successfulRequests++; else _failedRequests++;
            if (local) _localRequests++; else _aiRequests++;
            _avgLatencyMs = (_avgLatencyMs * (_totalRequests - 1) + latencyMs) / _totalRequests;
            _lastLatencyMs = latencyMs;
        }
    }

    public void RecordOperation(OperationTrace op)
    {
        _trace.Enqueue(op);
        while (_trace.Count > 100) _trace.TryDequeue(out _);
        if (op.Status == "invalid") Interlocked.Increment(ref _invalidToolCalls);
    }

    public IReadOnlyList<OperationTrace> Trace => _trace.ToArray();

    public DiagnosticsSnapshot GetSnapshot()
    {
        lock (_lock)
        {
            var recent = _metrics.ToArray().TakeLast(100).ToArray();
            return new DiagnosticsSnapshot(
                TotalRequests: _totalRequests,
                SuccessfulRequests: _successfulRequests,
                FailedRequests: _failedRequests,
                LocalRequests: _localRequests,
                AiRequests: _aiRequests,
                AverageLatencyMs: _avgLatencyMs,
                LastLatencyMs: _lastLatencyMs,
                InvalidToolCalls: Interlocked.Read(ref _invalidToolCalls),
                RecentMetrics: recent,
                StateBreakdown: recent.GroupBy(m => m.Stage).ToDictionary(g => g.Key, g => new StageStats(
                    Count: g.Count(), AvgMs: g.Average(m => m.DurationMs), MinMs: g.Min(m => m.DurationMs), MaxMs: g.Max(m => m.DurationMs))));
        }
    }

    public sealed record PipelineMetric(string Stage, double DurationMs, bool Success, double TotalLatencyMs, DateTimeOffset Timestamp);

    public sealed record StageStats(int Count, double AvgMs, double MinMs, double MaxMs);

    public sealed record DiagnosticsSnapshot(
        long TotalRequests, long SuccessfulRequests, long FailedRequests, long LocalRequests, long AiRequests,
        double AverageLatencyMs, double? LastLatencyMs,
        long InvalidToolCalls,
        PipelineMetric[] RecentMetrics, IReadOnlyDictionary<string, StageStats> StateBreakdown);
}

/// <summary>One tool execution: what was called, how it ended and how long it took.</summary>
public sealed record OperationTrace(DateTimeOffset At, string Tool, string Args, string Status, string Message, double DurationMs, string Origin);
