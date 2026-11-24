namespace PcControlCenter.Core.Platform;

// OS abstractions used by the built-in plugins. Windows implementations live in PcControlCenter.Platform.Windows;
// tests use fakes. Implementations must never run a shell with user/AI provided text.

public sealed record AppEntry(string Id, string Name, string Target, string? Arguments = null, string? ProcessName = null, string Source = "catalog");

public interface IApplicationService
{
    IReadOnlyList<AppEntry> GetInstalledApplications(bool refresh = false);
    /// <summary>Starts a catalog/installed entry (exe path, .lnk or URI such as steam://).</summary>
    void Launch(AppEntry app);
    /// <summary>Closes processes by name. Returns how many were closed.</summary>
    int Close(string processName, bool force);
    IReadOnlyList<ProcessSnapshot> GetProcesses();
}

public sealed record ProcessSnapshot(int Pid, string Name, long WorkingSetBytes, double CpuPercent, string? WindowTitle);

public interface IShellOpener
{
    /// <summary>Opens a URL/folder/document with its default handler (no command line is interpreted).</summary>
    void Open(string target);
}

public interface IAudioService
{
    bool IsSupported { get; }
    int GetMasterVolume();
    void SetMasterVolume(int percent);
    bool GetMute();
    void SetMute(bool mute);
    IReadOnlyList<AudioDevice> GetOutputDevices();
    /// <summary>Switching the default device uses an undocumented Windows API and may be unavailable.</summary>
    bool TrySetDefaultOutputDevice(string deviceId);
}

public sealed record AudioDevice(string Id, string Name, bool IsDefault);

public enum MediaKey { PlayPause, Next, Previous, Stop, VolumeUp, VolumeDown, Mute }

public interface IMediaKeyService
{
    void Send(MediaKey key);
}

public enum PowerOperation { Shutdown, Restart, Sleep, Lock, Logoff }

public interface IPowerService
{
    void Execute(PowerOperation operation, int delaySeconds);
    void CancelPending();
}

/// <summary>A sensor value or an explicit reason why it is not available.</summary>
public sealed record SensorReading(double? Value, string Unit, string? Unavailable = null, string? Source = null)
{
    public static SensorReading Missing(string unit, string reason) => new(null, unit, reason);
}

public sealed record HardwareSnapshot(
    DateTimeOffset Timestamp,
    SensorReading CpuUsage, SensorReading CpuTemperature,
    SensorReading GpuUsage, SensorReading GpuTemperature, SensorReading GpuMemoryUsed,
    SensorReading RamUsed, SensorReading RamTotal, SensorReading RamUsage,
    string? CpuName, string? GpuName);

public interface IHardwareMonitor
{
    Task<HardwareSnapshot> GetSnapshotAsync(CancellationToken ct);
}

public sealed record CommandOutput(int ExitCode, string StdOut, string StdErr);

/// <summary>Runs git with an argument vector (never through a shell).</summary>
public interface IGitRunner
{
    Task<CommandOutput> RunAsync(string repositoryPath, IReadOnlyList<string> arguments, CancellationToken ct);
}
