using PcControlCenter.Core.Platform;

namespace PcControlCenter.Platform.Windows;

// Fallbacks used when the agent runs on a non-Windows OS (development). They report "not supported"
// instead of pretending to work.

public sealed class UnsupportedAudioService : IAudioService
{
    public bool IsSupported => false;
    public int GetMasterVolume() => throw new PlatformNotSupportedException("Audio control requires Windows");
    public void SetMasterVolume(int percent) => throw new PlatformNotSupportedException("Audio control requires Windows");
    public bool GetMute() => throw new PlatformNotSupportedException("Audio control requires Windows");
    public void SetMute(bool mute) => throw new PlatformNotSupportedException("Audio control requires Windows");
    public IReadOnlyList<AudioDevice> GetOutputDevices() => Array.Empty<AudioDevice>();
    public bool TrySetDefaultOutputDevice(string deviceId) => false;
}

public sealed class UnsupportedMediaKeys : IMediaKeyService
{
    public void Send(MediaKey key) => throw new PlatformNotSupportedException("Media keys require Windows");
}

public sealed class UnsupportedPower : IPowerService
{
    public void Execute(PowerOperation operation, int delaySeconds) => throw new PlatformNotSupportedException("Power control requires Windows");
    public void CancelPending() => throw new PlatformNotSupportedException("Power control requires Windows");
}

public sealed class CrossPlatformApplicationService : IApplicationService
{
    public IReadOnlyList<AppEntry> GetInstalledApplications(bool refresh = false) => Array.Empty<AppEntry>();
    public void Launch(AppEntry app) => throw new PlatformNotSupportedException("Launching applications requires Windows");
    public int Close(string processName, bool force) => throw new PlatformNotSupportedException("Closing applications requires Windows");
    public IReadOnlyList<ProcessSnapshot> GetProcesses() => ProcessSampler.Sample();
}

public sealed class BasicHardwareMonitor : IHardwareMonitor
{
    public Task<HardwareSnapshot> GetSnapshotAsync(CancellationToken ct)
    {
        var na = (string unit) => SensorReading.Missing(unit, "Sensor not supported on this OS");
        var gcInfo = GC.GetGCMemoryInfo();
        var total = gcInfo.TotalAvailableMemoryBytes / 1024d / 1024 / 1024;
        return Task.FromResult(new HardwareSnapshot(DateTimeOffset.UtcNow, na("%"), na("°C"), na("%"), na("°C"), na("MB"),
            na("GB"), new SensorReading(total, "GB", Source: "runtime"), na("%"), null, null));
    }
}

public static class PlatformFactory
{
    public static PcControlCenter.Plugins.PlatformBundle Create(string? libreHardwareMonitorUrl = null) => OperatingSystem.IsWindows()
        ? new(new WindowsApplicationService(), new ShellOpener(), new Audio.WindowsAudioService(), new WindowsMediaKeyService(),
            new WindowsPowerService(), new Hardware.WindowsHardwareMonitor(new LibreHardwareMonitorClient(libreHardwareMonitorUrl)), new GitRunner(),
            new Info.SystemInfoProvider(), new Audio.WindowsAudioMixer(), new Audio.EqualizerApoBackend()) { Windows = new WindowsWindowService(), Input = new WindowsInputService(), Displays = new WindowsDisplayService(), Screen = new WindowsScreenCapture(), RecycleBin = new WindowsRecycleBin() }
        : new(new CrossPlatformApplicationService(), new ShellOpener(), new UnsupportedAudioService(), new UnsupportedMediaKeys(),
            new UnsupportedPower(), new BasicHardwareMonitor(), new GitRunner(),
            new Info.SystemInfoProvider(), new UnsupportedAudioMixer(), new Audio.EqualizerApoBackend());
}

public sealed class UnsupportedAudioMixer : IAudioMixer
{
    public bool IsSupported => false;
    public IReadOnlyList<AudioEndpoint> GetEndpoints(AudioFlow flow) => Array.Empty<AudioEndpoint>();
    public void SetEndpointVolume(string endpointId, int percent) => throw new PlatformNotSupportedException("Audio control requires Windows");
    public void SetEndpointMute(string endpointId, bool mute) => throw new PlatformNotSupportedException("Audio control requires Windows");
    public bool TrySetDefaultEndpoint(string endpointId) => false;
    public IReadOnlyList<AudioSession> GetSessions() => Array.Empty<AudioSession>();
    public int SetSessionVolume(string processName, int percent) => throw new PlatformNotSupportedException("Audio control requires Windows");
    public int SetSessionMute(string processName, bool mute) => throw new PlatformNotSupportedException("Audio control requires Windows");
}
