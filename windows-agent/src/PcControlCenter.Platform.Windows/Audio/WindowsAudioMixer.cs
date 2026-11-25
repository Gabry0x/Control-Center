using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using PcControlCenter.Core.Platform;

namespace PcControlCenter.Platform.Windows.Audio;

/// <summary>Endpoint (output/input, incl. SteelSeries Sonar virtual devices) and per-application volume via Core Audio.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsAudioMixer : IAudioMixer
{
    private const uint DEVICE_STATE_ACTIVE = 1, CLSCTX_ALL = 23;
    private static Guid _ctx = Guid.Empty;
    private static readonly PropertyKey FriendlyName = new() { FormatId = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), PropertyId = 14 };

    public bool IsSupported => true;

    private static IMMDeviceEnumerator Enumerator() => (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();

    private static IEnumerable<IMMDevice> Devices(EDataFlow flow)
    {
        if (Enumerator().EnumAudioEndpoints(flow, DEVICE_STATE_ACTIVE, out var col) != 0) yield break;
        col.GetCount(out var count);
        for (uint i = 0; i < count; i++) if (col.Item(i, out var d) == 0) yield return d;
    }

    private static T Activate<T>(IMMDevice device)
    {
        var iid = typeof(T).GUID;
        Check(device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out var o));
        return (T)o;
    }

    private static string Name(IMMDevice d)
    {
        if (d.OpenPropertyStore(0, out var store) != 0) return "?";
        var key = FriendlyName;
        return store.GetValue(ref key, out var v) == 0 && v.vt == 31 ? Marshal.PtrToStringUni(v.pointerValue) ?? "?" : "?";
    }

    public IReadOnlyList<AudioEndpoint> GetEndpoints(AudioFlow flow)
    {
        var f = flow == AudioFlow.Output ? EDataFlow.eRender : EDataFlow.eCapture;
        string? defaultId = null;
        if (Enumerator().GetDefaultAudioEndpoint(f, ERole.eMultimedia, out var def) == 0) def.GetId(out defaultId);
        var list = new List<AudioEndpoint>();
        foreach (var d in Devices(f))
        {
            d.GetId(out var id);
            var vol = Activate<IAudioEndpointVolume>(d);
            vol.GetMasterVolumeLevelScalar(out var level);
            vol.GetMute(out var muted);
            list.Add(new AudioEndpoint(id, Name(d), flow, id == defaultId, (int)Math.Round(level * 100), muted));
        }
        return list;
    }

    private static IAudioEndpointVolume EndpointVolume(string id)
    {
        Check(Enumerator().GetDevice(id, out var d));
        return Activate<IAudioEndpointVolume>(d);
    }

    public void SetEndpointVolume(string endpointId, int percent) => Check(EndpointVolume(endpointId).SetMasterVolumeLevelScalar(Math.Clamp(percent, 0, 100) / 100f, ref _ctx));
    public void SetEndpointMute(string endpointId, bool mute) => Check(EndpointVolume(endpointId).SetMute(mute, ref _ctx));
    public bool TrySetDefaultEndpoint(string endpointId) => new WindowsAudioService().TrySetDefaultOutputDevice(endpointId);

    // One meter per endpoint, kept between calls: the level stream reads them ~12 times a second.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, IAudioMeterInformation> _meters = new();

    public IReadOnlyDictionary<string, float> GetPeakLevels(IReadOnlyCollection<string> endpointIds)
    {
        var result = new Dictionary<string, float>();
        foreach (var id in endpointIds)
        {
            try
            {
                var meter = _meters.GetOrAdd(id, key => { Check(Enumerator().GetDevice(key, out var d)); return Activate<IAudioMeterInformation>(d); });
                if (meter.GetPeakValue(out var peak) == 0) result[id] = Math.Clamp(peak, 0f, 1f);
                else _meters.TryRemove(id, out _);
            }
            catch (Exception e) when (e is COMException or InvalidCastException) { _meters.TryRemove(id, out _); }
        }
        // Forget meters of endpoints that are no longer asked for (device removed, Sonar closed).
        foreach (var stale in _meters.Keys.Where(k => !endpointIds.Contains(k)).ToList()) _meters.TryRemove(stale, out _);
        return result;
    }

    private static IEnumerable<(IAudioSessionControl2 Control, int Pid)> Sessions()
    {
        foreach (var device in Devices(EDataFlow.eRender))
        {
            IAudioSessionManager2 manager;
            try { manager = Activate<IAudioSessionManager2>(device); } catch (COMException) { continue; }
            if (manager.GetSessionEnumerator(out var e) != 0) continue;
            e.GetCount(out var n);
            for (var i = 0; i < n; i++)
            {
                if (e.GetSession(i, out var s) != 0) continue;
                s.GetProcessId(out var pid);
                if (pid != 0) yield return (s, (int)pid);
            }
        }
    }

    private static string ProcessName(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return p.ProcessName; }
        catch (ArgumentException) { return "pid " + pid; }
    }

    public IReadOnlyList<AudioSession> GetSessions() => Sessions().Select(s =>
    {
        var v = (ISimpleAudioVolume)s.Control;
        v.GetMasterVolume(out var level);
        v.GetMute(out var muted);
        s.Control.GetDisplayName(out var display);
        var name = ProcessName(s.Pid);
        return new AudioSession(s.Pid, name, string.IsNullOrWhiteSpace(display) || display.StartsWith('@') ? name : display, (int)Math.Round(level * 100), muted);
    }).GroupBy(s => s.ProcessId).Select(g => g.First()).ToList();

    private int ForProcess(string processName, Action<ISimpleAudioVolume> apply)
    {
        var count = 0;
        foreach (var s in Sessions())
        {
            if (!string.Equals(ProcessName(s.Pid), Path.GetFileNameWithoutExtension(processName), StringComparison.OrdinalIgnoreCase)) continue;
            apply((ISimpleAudioVolume)s.Control);
            count++;
        }
        return count;
    }

    public int SetSessionVolume(string processName, int percent) => ForProcess(processName, v => Check(v.SetMasterVolume(Math.Clamp(percent, 0, 100) / 100f, ref _ctx)));
    public int SetSessionMute(string processName, bool mute) => ForProcess(processName, v => Check(v.SetMute(mute, ref _ctx)));

    private static void Check(int hr) { if (hr != 0) Marshal.ThrowExceptionForHR(hr); }
}
