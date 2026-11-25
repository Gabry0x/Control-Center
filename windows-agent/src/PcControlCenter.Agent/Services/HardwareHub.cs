using System.Text.Json.Nodes;
using PcControlCenter.Core.Platform;
using PcControlCenter.Plugins.Hardware;

namespace PcControlCenter.Agent.Services;

/// <summary>
/// One sampling loop for all connected dashboards instead of one per WebSocket. Before, every connection ran its own
/// loop (WMI queries + an nvidia-smi process every few seconds, per client) and a single exception — e.g. nvidia-smi
/// printing "[N/A]" or a WMI error — ended that loop silently: the connection stayed open but no hardware/system event
/// was sent again, so every hardware widget froze. Here each sample is isolated, failures are logged (throttled) and
/// retried at the next tick, and the loop runs only while somebody listens, at the fastest interval requested.
/// </summary>
public sealed class HardwareHub(IHardwareMonitor hardware, ISystemInfoProvider system, ILogger<HardwareHub> log) : IDisposable
{
    private readonly object _lock = new();
    private readonly List<Subscriber> _subscribers = new();
    private CancellationTokenSource? _loop;
    private DateTimeOffset _lastErrorLog = DateTimeOffset.MinValue;

    public JsonObject? LastHardware { get; private set; }
    public JsonObject? LastSystem { get; private set; }
    public DateTimeOffset? LastSampleAt { get; private set; }
    public string? LastError { get; private set; }
    public int Subscribers { get { lock (_lock) return _subscribers.Count; } }

    private sealed record Subscriber(Action<string, JsonObject> Publish, TimeSpan HardwareInterval, TimeSpan SystemInterval);

    /// <summary>Starts receiving ("hardware"|"system", data). Dispose the result to stop. The latest samples are sent at once.</summary>
    public IDisposable Subscribe(TimeSpan hardwareInterval, TimeSpan systemInterval, Action<string, JsonObject> publish)
    {
        var s = new Subscriber(publish, hardwareInterval, systemInterval);
        lock (_lock)
        {
            _subscribers.Add(s);
            if (_loop is null)
            {
                _loop = new CancellationTokenSource();
                var token = _loop.Token;
                _ = Task.Run(() => RunAsync(token), CancellationToken.None);
            }
        }
        if (LastHardware is { } hw) Safe(s, "hardware", hw);
        if (LastSystem is { } sys) Safe(s, "system", sys);
        return new Unsubscribe(() =>
        {
            lock (_lock)
            {
                _subscribers.Remove(s);
                if (_subscribers.Count == 0) { _loop?.Cancel(); _loop?.Dispose(); _loop = null; }
            }
        });
    }

    private sealed class Unsubscribe(Action action) : IDisposable
    {
        private int _done;
        public void Dispose() { if (Interlocked.Exchange(ref _done, 1) == 0) action(); }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        var nextSystem = DateTimeOffset.MinValue;
        while (!ct.IsCancellationRequested)
        {
            Subscriber[] subs;
            lock (_lock) subs = _subscribers.ToArray();
            if (subs.Length == 0) return;
            var hwInterval = subs.Min(x => x.HardwareInterval);
            var sysInterval = subs.Min(x => x.SystemInterval);

            try
            {
                var snap = await hardware.GetSnapshotAsync(ct);
                var json = HardwarePlugin.ToJson(snap);
                LastHardware = json; LastSampleAt = DateTimeOffset.UtcNow; LastError = null;
                foreach (var s in subs) Safe(s, "hardware", json);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception e) { Failed("hardware", e); }

            if (DateTimeOffset.UtcNow >= nextSystem)
            {
                try
                {
                    var json = HardwarePlugin.ToJson(system.GetInfo());
                    LastSystem = json;
                    foreach (var s in subs) Safe(s, "system", json);
                }
                catch (Exception e) { Failed("system", e); }
                nextSystem = DateTimeOffset.UtcNow + sysInterval;
            }

            try { await Task.Delay(hwInterval, ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    private void Safe(Subscriber s, string type, JsonObject data)
    {
        try { s.Publish(type, data); }
        catch (Exception e) { log.LogDebug("Hardware subscriber failed: {Message}", e.Message); }
    }

    private void Failed(string what, Exception e)
    {
        LastError = $"{what}: {e.Message}";
        if (DateTimeOffset.UtcNow - _lastErrorLog < TimeSpan.FromMinutes(1)) return;
        _lastErrorLog = DateTimeOffset.UtcNow;
        log.LogWarning(e, "Sampling {What} failed; retrying at the next interval", what);
    }

    public void Dispose()
    {
        lock (_lock) { _loop?.Cancel(); _loop?.Dispose(); _loop = null; _subscribers.Clear(); }
    }
}
