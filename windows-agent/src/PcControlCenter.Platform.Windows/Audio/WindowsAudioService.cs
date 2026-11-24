using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using PcControlCenter.Core.Platform;

namespace PcControlCenter.Platform.Windows.Audio;

[SupportedOSPlatform("windows")]
public sealed class WindowsAudioService : IAudioService
{
    private const uint DEVICE_STATE_ACTIVE = 1, CLSCTX_ALL = 23;
    private static Guid _context = Guid.Empty;
    private static readonly PropertyKey FriendlyName = new() { FormatId = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), PropertyId = 14 };

    public bool IsSupported => true;

    private static IMMDeviceEnumerator Enumerator() => (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();

    private static IAudioEndpointVolume DefaultVolume()
    {
        Check(Enumerator().GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out var device));
        var iid = typeof(IAudioEndpointVolume).GUID;
        Check(device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out var o));
        return (IAudioEndpointVolume)o;
    }

    public int GetMasterVolume() { Check(DefaultVolume().GetMasterVolumeLevelScalar(out var v)); return (int)Math.Round(v * 100); }
    public void SetMasterVolume(int percent) => Check(DefaultVolume().SetMasterVolumeLevelScalar(Math.Clamp(percent, 0, 100) / 100f, ref _context));
    public bool GetMute() { Check(DefaultVolume().GetMute(out var m)); return m; }
    public void SetMute(bool mute) => Check(DefaultVolume().SetMute(mute, ref _context));

    public IReadOnlyList<AudioDevice> GetOutputDevices()
    {
        var e = Enumerator();
        string? defaultId = null;
        if (e.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out var def) == 0) def.GetId(out defaultId);
        Check(e.EnumAudioEndpoints(EDataFlow.eRender, DEVICE_STATE_ACTIVE, out var collection));
        Check(collection.GetCount(out var count));
        var list = new List<AudioDevice>();
        for (uint i = 0; i < count; i++)
        {
            if (collection.Item(i, out var d) != 0) continue;
            d.GetId(out var id);
            list.Add(new AudioDevice(id, ReadName(d) ?? id, id == defaultId));
        }
        return list;
    }

    private static string? ReadName(IMMDevice device)
    {
        if (device.OpenPropertyStore(0 /* STGM_READ */, out var store) != 0) return null;
        var key = FriendlyName;
        if (store.GetValue(ref key, out var value) != 0) return null;
        return value.vt == 31 /* VT_LPWSTR */ ? Marshal.PtrToStringUni(value.pointerValue) : null;
    }

    public bool TrySetDefaultOutputDevice(string deviceId)
    {
        try
        {
            var policy = (IPolicyConfig)new PolicyConfigClient();
            foreach (var role in new[] { ERole.eConsole, ERole.eMultimedia, ERole.eCommunications })
                if (policy.SetDefaultEndpoint(deviceId, role) != 0) return false;
            return true;
        }
        catch (COMException) { return false; }
        catch (InvalidCastException) { return false; }
    }

    private static void Check(int hr)
    {
        if (hr != 0) Marshal.ThrowExceptionForHR(hr);
    }
}
