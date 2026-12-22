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
    string? CpuName, string? GpuName,
    LhmResult? Sensors = null);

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

public sealed record DiskInfo(string Name, string Label, string Format, double TotalGb, double FreeGb, bool IsReady);
public sealed record NetworkInfo(string Name, string Description, string Type, IReadOnlyList<string> Addresses, double DownloadKBps, double UploadKBps, long BytesReceived, long BytesSent);

public sealed record SystemInfo(
    string MachineName, string OsDescription, string OsVersion, TimeSpan Uptime, int LogicalProcessors,
    IReadOnlyList<DiskInfo> Disks, IReadOnlyList<NetworkInfo> Networks);

/// <summary>OS, uptime, storage and network statistics (cross-platform .NET APIs).</summary>
public interface ISystemInfoProvider
{
    SystemInfo GetInfo();
}

public enum AudioFlow { Output, Input }

public sealed record AudioEndpoint(string Id, string Name, AudioFlow Flow, bool IsDefault, int Volume, bool Muted);
public sealed record AudioSession(int ProcessId, string ProcessName, string DisplayName, int Volume, bool Muted);

/// <summary>Per-endpoint and per-application volume (Windows Core Audio).</summary>
public interface IAudioMixer
{
    bool IsSupported { get; }
    IReadOnlyList<AudioEndpoint> GetEndpoints(AudioFlow flow);
    void SetEndpointVolume(string endpointId, int percent);
    void SetEndpointMute(string endpointId, bool mute);
    bool TrySetDefaultEndpoint(string endpointId);
    IReadOnlyList<AudioSession> GetSessions();
    /// <summary>Sets the volume of every audio session of the processes with this name. Returns the count changed.</summary>
    int SetSessionVolume(string processName, int percent);
    int SetSessionMute(string processName, bool mute);
    /// <summary>
    /// Current peak level (0–1) of each endpoint, as the Windows volume meters show it. Ids that cannot be read
    /// are left out. Cheap enough to call several times a second.
    /// </summary>
    IReadOnlyDictionary<string, float> GetPeakLevels(IReadOnlyCollection<string> endpointIds) => new Dictionary<string, float>();
}

public sealed record EqualizerStatus(bool Available, string Backend, string? ConfigDirectory, string? Reason, IReadOnlyList<double>? ActiveGains);

/// <summary>System-wide equalizer backend (Equalizer APO config files). Must change real audio or report unavailable.</summary>
public interface IEqualizerBackend
{
    EqualizerStatus GetStatus();
    void Apply(IReadOnlyList<double> gainsDb);
    void Disable();
}

/// <param name="CanSeek">The player accepts position changes from other apps (SMTC IsPlaybackPositionEnabled).</param>
/// <param name="Volume">The app's own volume in the Windows mixer (0–100), filled by callers that have the mixer.</param>
public sealed record NowPlaying(
    string SourceApp, string? Title, string? Artist, string? Album, string? ThumbnailBase64,
    double? PositionSeconds, double? DurationSeconds, string PlaybackStatus, bool? Shuffle, string? Repeat,
    bool CanSeek = false, int? Volume = null);

/// <summary>Windows System Media Transport Controls (the media sessions shown in the Windows volume flyout).</summary>
public interface INowPlayingService
{
    bool IsSupported { get; }
    /// <summary>
    /// Media session of the app whose id contains <paramref name="appFilter"/> (e.g. "Spotify"), or the current one.
    /// Reading the cover is the expensive part, so frequent callers pass <paramref name="includeThumbnail"/> = false.
    /// </summary>
    Task<NowPlaying?> GetAsync(string? appFilter, CancellationToken ct, bool includeThumbnail = true);
    Task<bool> CommandAsync(string? appFilter, string command, string? value, CancellationToken ct);
}

/// <summary>A visible top-level window (what Alt+Tab shows).</summary>
public sealed record WindowInfo(long Handle, int ProcessId, string ProcessName, string Title, bool Minimized, bool Maximized);

public enum WindowCommand { Focus, Minimize, Maximize, Restore, Close }

/// <summary>Top-level window management (user32 on Windows).</summary>
public interface IWindowService
{
    bool IsSupported { get; }
    /// <summary>Visible application windows, front-most first.</summary>
    IReadOnlyList<WindowInfo> List();
    bool Apply(long handle, WindowCommand command);
}

/// <summary>A rectangle in physical screen pixels (virtual-desktop coordinates).</summary>
public sealed record PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool Contains(int x, int y) => x >= X && x < Right && y >= Y && y < Bottom;
}

/// <summary>One monitor: its device name (\\.\DISPLAY1), whole area, area without the taskbar, scale.</summary>
public sealed record MonitorInfo(string DeviceName, PixelRect Bounds, PixelRect WorkArea, bool Primary, int Dpi = 96)
{
    public int ScalePercent => (int)Math.Round(Dpi * 100.0 / 96);
}

public enum WindowShowState { Normal, Maximized, Minimized }

/// <summary>Monitors and window positions (user32/dwmapi on Windows), for workspaces.</summary>
public interface IDisplayService
{
    bool IsSupported { get; }
    /// <summary>Monitors, primary first, then left to right.</summary>
    IReadOnlyList<MonitorInfo> Monitors();
    /// <summary>The visible frame of a window (without the invisible resize borders), or null when it is gone.</summary>
    PixelRect? WindowBounds(long handle);
    /// <summary>Moves a window to <paramref name="frame"/> (visible frame) with the given state. False when Windows refused (e.g. an elevated window).</summary>
    bool Place(long handle, PixelRect frame, WindowShowState state);
}

public sealed class UnsupportedDisplays : IDisplayService
{
    public bool IsSupported => false;
    public IReadOnlyList<MonitorInfo> Monitors() => Array.Empty<MonitorInfo>();
    public PixelRect? WindowBounds(long handle) => null;
    public bool Place(long handle, PixelRect frame, WindowShowState state) => false;
}

/// <summary>Synthetic keyboard input to the foreground window (user32 SendInput). Used only after a confirmed action.</summary>
public interface IInputService
{
    bool IsSupported { get; }
    /// <summary>Presses Enter in the foreground window.</summary>
    bool PressEnter();
    /// <summary>Handle of the foreground window (0 if unknown), to check that keys go where intended.</summary>
    long ForegroundWindow();
}

public sealed class UnsupportedInput : IInputService
{
    public bool IsSupported => false;
    public bool PressEnter() => false;
    public long ForegroundWindow() => 0;
}

public sealed class UnsupportedWindows : IWindowService
{
    public bool IsSupported => false;
    public IReadOnlyList<WindowInfo> List() => Array.Empty<WindowInfo>();
    public bool Apply(long handle, WindowCommand command) => false;
}

/// <summary>Icon of an executable or shortcut as PNG (what Explorer and Task Manager show). Desktop build only.</summary>
public interface IAppIconService
{
    bool IsSupported { get; }
    /// <summary>PNG of the icon of <paramref name="path"/> (exe, dll or .lnk), about <paramref name="size"/> px, or null.</summary>
    byte[]? GetPng(string path, int size);
}

public sealed class UnsupportedAppIcons : IAppIconService
{
    public bool IsSupported => false;
    public byte[]? GetPng(string path, int size) => null;
}

public sealed class UnsupportedNowPlaying : INowPlayingService
{
    public bool IsSupported => false;
    public Task<NowPlaying?> GetAsync(string? appFilter, CancellationToken ct, bool includeThumbnail = true) => Task.FromResult<NowPlaying?>(null);
    public Task<bool> CommandAsync(string? appFilter, string command, string? value, CancellationToken ct) => Task.FromResult(false);
}

/// <summary>The Windows Recycle Bin, for "cestina questo file" (recoverable, unlike a delete).</summary>
public interface IRecycleBin
{
    bool IsSupported { get; }
    /// <summary>Sends one file to the Recycle Bin, without any Windows dialog. Throws when it could not.</summary>
    void Recycle(string path);
}

public sealed class UnsupportedRecycleBin : IRecycleBin
{
    public bool IsSupported => false;
    public void Recycle(string path) => throw new PlatformNotSupportedException("The Recycle Bin exists only on Windows");
}

/// <summary>A picture of what is on the PC screen, for "cos'è questo errore?". Taken only when the user asks, kept in memory only.</summary>
public interface IScreenCapture
{
    bool IsSupported { get; }
    /// <summary>JPEG of the monitor in use (the one with the active window), at most <paramref name="maxSide"/> pixels; null when Windows does not allow it (locked PC).</summary>
    byte[]? CaptureActiveMonitor(int maxSide);
}

public sealed class UnsupportedScreen : IScreenCapture
{
    public bool IsSupported => false;
    public byte[]? CaptureActiveMonitor(int maxSide) => null;
}
