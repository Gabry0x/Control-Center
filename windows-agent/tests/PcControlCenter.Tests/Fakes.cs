global using System.Text.Json.Nodes;
global using Xunit;
global using PcControlCenter.Core.Actions;
global using PcControlCenter.Core.Plugins;
global using PcControlCenter.Core.Platform;
global using PcControlCenter.Core.Security;
using PcControlCenter.Plugins;

namespace PcControlCenter.Tests;

public sealed class FakeApps : IApplicationService
{
    public List<string> Launched { get; } = new();
    public List<string> Closed { get; } = new();
    public List<AppEntry> Installed { get; } = new() { new AppEntry("matlabr2024a", "MATLAB R2024a", @"C:\menu\MATLAB R2024a.lnk", Source: "startmenu") };
    public int Scans { get; private set; }
    /// <summary>Called on launch (e.g. to make a window appear in <see cref="FakeWindows"/>).</summary>
    public Action<AppEntry>? OnLaunch { get; set; }
    public List<AppEntry> LaunchedEntries { get; } = new();
    public IReadOnlyList<AppEntry> GetInstalledApplications(bool refresh = false) { Scans++; return Installed; }
    public void Launch(AppEntry app) { Launched.Add(app.Id); LaunchedEntries.Add(app); OnLaunch?.Invoke(app); }
    public int Close(string processName, bool force) { Closed.Add(processName); return 1; }
    public List<ProcessSnapshot> Processes { get; } = new()
    {
        new ProcessSnapshot(1, "chrome", 900L * 1024 * 1024, 5, "Chrome"),
        new ProcessSnapshot(2, "Discord", 400L * 1024 * 1024, 1, null),
        new ProcessSnapshot(3, "game", 3000L * 1024 * 1024, 60, "Game"),
    };
    public IReadOnlyList<ProcessSnapshot> GetProcesses() => Processes.ToList();
}

public sealed class FakeWindows : IWindowService
{
    public List<WindowInfo> Windows { get; } = new();
    public List<(long Handle, WindowCommand Command)> Applied { get; } = new();
    public bool IsSupported => true;
    public IReadOnlyList<WindowInfo> List() { lock (Windows) return Windows.ToList(); }
    public bool Apply(long handle, WindowCommand command) { Applied.Add((handle, command)); Foreground = handle; return true; }
    public long Foreground { get; set; }
    public void Add(string process, string title) { lock (Windows) Windows.Add(new WindowInfo(Windows.Count + 100, Windows.Count + 1000, process, title, false, false)); }
}

public sealed class FakeDisplays : IDisplayService
{
    public List<MonitorInfo> List { get; } = new()
    {
        new MonitorInfo(@"\\.\DISPLAY1", new PixelRect(0, 0, 2560, 1440), new PixelRect(0, 0, 2560, 1392), true, 120),
        new MonitorInfo(@"\\.\DISPLAY2", new PixelRect(2560, 0, 1920, 1080), new PixelRect(2560, 0, 1920, 1040), false, 96),
    };
    public Dictionary<long, PixelRect> Frames { get; } = new();
    public List<(long Handle, PixelRect Frame, WindowShowState State)> Placed { get; } = new();
    public HashSet<long> Elevated { get; } = new();
    public bool IsSupported => true;
    public IReadOnlyList<MonitorInfo> Monitors() => List.ToList();
    public PixelRect? WindowBounds(long handle) => Frames.TryGetValue(handle, out var f) ? f : null;
    public bool Place(long handle, PixelRect frame, WindowShowState state)
    {
        if (Elevated.Contains(handle)) return false;
        Placed.Add((handle, frame, state));
        Frames[handle] = frame;
        return true;
    }
}

public sealed class FakeInput(FakeWindows windows) : IInputService
{
    public int Enters { get; private set; }
    public bool IsSupported => true;
    public bool PressEnter() { Enters++; return true; }
    public long ForegroundWindow() => windows.Foreground;
}

/// <summary>No Ollama on the test machine: every request fails as "connection refused" would.</summary>
/// <summary>Tests never touch a real board.</summary>
public sealed class NoArduino : PcControlCenter.Core.Circuits.IArduinoCli
{
    public Task<(bool Ok, string Output)> RunAsync(IReadOnlyList<string> args, CancellationToken ct) => Task.FromResult((false, ""));
}

/// <summary>Tests never run the real docker.</summary>
public sealed class NoDocker : PcControlCenter.Core.Circuits.IDocker
{
    public Task<bool> RunAsync(IReadOnlyList<string> args, CancellationToken ct) => Task.FromResult(false);
}

public sealed class NoOllama : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
        throw new HttpRequestException("Connection refused (test: no Ollama)");
}

/// <summary>No Strata on the test machine.</summary>
public sealed class NoStrata : PcControlCenter.Core.Documents.IStrataTerminal
{
    public bool Installed => false;
    public Task<(int ExitCode, string Output)> RunAsync(IReadOnlyList<string> args, CancellationToken ct) => throw new InvalidOperationException("no Strata in this test");
}

/// <summary>Moves "recycled" files to a temp folder, like the Recycle Bin keeps them.</summary>
public sealed class FakeRecycleBin : IRecycleBin
{
    public List<string> Recycled { get; } = new();
    private readonly string _bin = Directory.CreateTempSubdirectory("pcc-bin-").FullName;
    public bool IsSupported => true;
    public void Recycle(string path)
    {
        Recycled.Add(path);
        File.Move(path, Path.Combine(_bin, Guid.NewGuid().ToString("N") + Path.GetExtension(path)));
    }
}

public sealed class FakeScreen : IScreenCapture
{
    public int Taken { get; private set; }
    public bool IsSupported => true;
    public byte[]? CaptureActiveMonitor(int maxSide) { Taken++; return new byte[] { 0xFF, 0xD8, 1, 2, 3 }; }
}

public sealed class FakeShell : IShellOpener { public List<string> Opened { get; } = new(); public void Open(string target) => Opened.Add(target); }

public sealed class FakeAudio : IAudioService
{
    public int Volume { get; set; } = 50;
    public bool Muted { get; set; }
    public string DefaultDevice { get; set; } = "spk";
    public bool IsSupported => true;
    public int GetMasterVolume() => Volume;
    public void SetMasterVolume(int percent) => Volume = percent;
    public bool GetMute() => Muted;
    public void SetMute(bool mute) => Muted = mute;
    public IReadOnlyList<AudioDevice> GetOutputDevices() => new[] { new AudioDevice("spk", "Speakers", DefaultDevice == "spk"), new AudioDevice("hs", "Headset HyperX", DefaultDevice == "hs") };
    public bool TrySetDefaultOutputDevice(string deviceId) { DefaultDevice = deviceId; return true; }
}

public sealed class FakeKeys : IMediaKeyService { public List<MediaKey> Sent { get; } = new(); public void Send(MediaKey key) => Sent.Add(key); }
public sealed class FakePower : IPowerService { public List<PowerOperation> Ops { get; } = new(); public void Execute(PowerOperation operation, int delaySeconds) => Ops.Add(operation); public void CancelPending() { } }

public sealed class FakeHardware : IHardwareMonitor
{
    public Task<HardwareSnapshot> GetSnapshotAsync(CancellationToken ct) => Task.FromResult(new HardwareSnapshot(DateTimeOffset.UtcNow,
        new(37, "%"), new(71, "°C", Source: "test"), new(90, "%"), new(83, "°C"), new(6000, "MB"),
        new(12, "GB"), new(32, "GB"), new(37, "%"), "Test CPU", "Test GPU"));
}

public sealed class FakeMixer : IAudioMixer
{
    public List<AudioEndpoint> Endpoints { get; } = new()
    {
        new("spk", "Speakers (Realtek)", AudioFlow.Output, true, 50, false),
        new("sg", "SteelSeries Sonar - Gaming", AudioFlow.Output, false, 100, false),
        new("sc", "SteelSeries Sonar - Chat", AudioFlow.Output, false, 100, false),
        new("mic", "Microphone (USB)", AudioFlow.Input, true, 70, false),
        new("smic", "SteelSeries Sonar - Microphone", AudioFlow.Input, false, 80, false),
    };
    public Dictionary<string, int> AppVolumes { get; } = new(StringComparer.OrdinalIgnoreCase) { ["Spotify"] = 100, ["Discord"] = 100 };
    public bool IsSupported => true;
    public IReadOnlyList<AudioEndpoint> GetEndpoints(AudioFlow flow) => Endpoints.Where(e => e.Flow == flow).ToList();
    private void Update(string id, Func<AudioEndpoint, AudioEndpoint> f) { var i = Endpoints.FindIndex(e => e.Id == id); Endpoints[i] = f(Endpoints[i]); }
    public void SetEndpointVolume(string endpointId, int percent) => Update(endpointId, e => e with { Volume = percent });
    public void SetEndpointMute(string endpointId, bool mute) => Update(endpointId, e => e with { Muted = mute });
    public bool TrySetDefaultEndpoint(string endpointId) => true;
    public IReadOnlyList<AudioSession> GetSessions() => AppVolumes.Select((kv, i) => new AudioSession(i + 10, kv.Key, kv.Key, kv.Value, false)).ToList();
    public int SetSessionVolume(string processName, int percent) { if (!AppVolumes.ContainsKey(processName)) return 0; AppVolumes[processName] = percent; return 1; }
    public int SetSessionMute(string processName, bool mute) => AppVolumes.ContainsKey(processName) ? 1 : 0;
    public Dictionary<string, float> Peaks { get; } = new();
    public IReadOnlyDictionary<string, float> GetPeakLevels(IReadOnlyCollection<string> endpointIds) =>
        Peaks.Where(kv => endpointIds.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
}

/// <summary>Builds a full engine + plugin manager with all built-in plugins on fake platform services.</summary>
public sealed class TestHost
{
    public FakeApps Apps { get; } = new();
    public FakeShell Shell { get; } = new();
    public FakeAudio Audio { get; } = new();
    public FakeKeys Keys { get; } = new();
    public FakePower Power { get; } = new();
    public FakeMixer Mixer { get; } = new();
    public string DataDir { get; } = Directory.CreateTempSubdirectory("pcc-host-").FullName;
    public string EqDir { get; }
    public SecurityOptions Security { get; } = new();
    public InMemoryAuditLog Audit { get; } = new();
    public InMemoryPluginStateStore Store { get; } = new();
    public ActionEngine Engine { get; }
    public PluginManager Plugins { get; }
    public PcControlCenter.Plugins.Google.GoogleContext? GoogleContext { get; private set; }

    public TestHost(bool builtins = true, PcControlCenter.Plugins.Audio.ISonarApi? sonar = null, IAppIconService? appIcons = null,
        PcControlCenter.Plugins.Web.IWebSearch? webSearch = null, IWindowService? windows = null, IInputService? input = null, PcControlCenter.Plugins.Web.IPageReader? pageReader = null,
        PcControlCenter.Plugins.SmartHome.SmartHomeService? smartHome = null, Func<IShellOpener, PcControlCenter.Plugins.Media.SpotifyAccount>? spotify = null,
        Func<IShellOpener, PcControlCenter.Plugins.Google.GoogleAccount>? google = null, PcControlCenter.Plugins.Google.GoogleContext? googleContext = null, TimeProvider? time = null,
        PcControlCenter.Core.Jarvis.PendingActions? pending = null, IDisplayService? displays = null, HttpMessageHandler? ollama = null, PcControlCenter.Core.Documents.IStrataTerminal? strata = null, HttpMessageHandler? strataHttp = null,
        Func<(PcControlCenter.Core.Jarvis.ILlmClient Client, string Name)?>? cloud = null, PcControlCenter.Core.Jarvis.AuroraNotes? memory = null, PcControlCenter.Core.Projects.ProjectStore? projects = null,
        IEnumerable<PcControlCenter.Plugins.BuiltinPlugin>? extra = null,
        IScreenCapture? screen = null, PcControlCenter.Core.Documents.GeminiVision? screenCloud = null, PcControlCenter.Core.Planning.PlanningService? planning = null)
    {
        EqDir = Directory.CreateDirectory(Path.Combine(DataDir, "eqapo")).FullName;
        Engine = new ActionEngine(new DefaultSourcePolicy(Security), new ConfirmationService(), Audit);
        Plugins = new PluginManager(Engine, Store, platform: "windows");
        if (builtins)
            foreach (var p in BuiltinPlugins.Create(new PlatformBundle(Apps, Shell, Audio, Keys, Power, new FakeHardware(), 
                         new PcControlCenter.Platform.Windows.Info.SystemInfoProvider(), Mixer, new PcControlCenter.Platform.Windows.Audio.EqualizerApoBackend(() => EqDir)) { Sonar = sonar, AppIcons = appIcons ?? new UnsupportedAppIcons(), WebSearch = webSearch, Windows = windows ?? new UnsupportedWindows(), Input = input ?? new UnsupportedInput(), PageReader = pageReader, SmartHome = smartHome, Spotify = spotify?.Invoke(Shell), Google = google?.Invoke(Shell), GoogleContext = GoogleContext = googleContext ?? new PcControlCenter.Plugins.Google.GoogleContext(time), Time = time ?? TimeProvider.System, Downloads = () => Path.Combine(DataDir, "downloads"), Pending = pending, Displays = displays ?? new UnsupportedDisplays(), RecycleBin = Recycle, OllamaHandler = ollama ?? new NoOllama(), StrataTerminal = strata ?? new NoStrata(), StrataHandler = strataHttp ?? new NoOllama(), Docker = new NoDocker(), Arduino = new NoArduino(), VelxioHandler = new NoOllama(), Circuits = () => Path.Combine(DataDir, "circuiti"), Screen = screen ?? new UnsupportedScreen(), ScreenCloud = () => screenCloud, CloudModel = cloud, Memory = memory is null ? null : () => memory, Projects = projects, Planning = planning }, DataDir))
            {
                if (p is PcControlCenter.Plugins.Workspaces.WorkspacesPlugin w) { Workspaces = w; w.PlaceTimeout = TimeSpan.FromMilliseconds(300); w.PollInterval = TimeSpan.FromMilliseconds(20); }
                if (p is PcControlCenter.Plugins.FileSearch.FileSearchPlugin f) FileSearch = f.Service;
                if (p is PcControlCenter.Plugins.Documents.DocumentsPlugin d) Documents = d;
                Plugins.AddBuiltIn(p);
            }
        foreach (var p in extra ?? Array.Empty<PcControlCenter.Plugins.BuiltinPlugin>()) Plugins.AddBuiltIn(p);
        Plugins.Initialize();
        Macros = new PcControlCenter.Core.Macros.PcMacroStore(Path.Combine(DataDir, "macros", "macros.json"), time);
        Engine.Register(new PcControlCenter.Core.Macros.MacroRunHandler(Macros));
        Engine.Register(new PcControlCenter.Core.Macros.MacroListHandler(Macros));
    }

    /// <summary>File search (null without built-ins).</summary>
    public PcControlCenter.Core.FileSearch.FileSearchService? FileSearch { get; private set; }
    public FakeRecycleBin Recycle { get; } = new();
    public PcControlCenter.Plugins.Documents.DocumentsPlugin? Documents { get; private set; }

    /// <summary>The ambienti module (null without built-ins).</summary>
    public PcControlCenter.Plugins.Workspaces.WorkspacesPlugin? Workspaces { get; private set; }

    /// <summary>The PC's copy of the app's macros.</summary>
    public PcControlCenter.Core.Macros.PcMacroStore Macros { get; }

    public Task<ActionResult> Run(string type, JsonObject? parameters = null, ActionSource source = ActionSource.User, string? token = null) =>
        Engine.ExecuteAsync(new ActionRequest { Action = new ActionDefinition { Type = type, Parameters = parameters ?? new() }, Source = source, ConfirmationToken = token });

    public Task<ActionResult> Run(ActionDefinition action, ActionSource source = ActionSource.User, string? token = null) =>
        Engine.ExecuteAsync(new ActionRequest { Action = action, Source = source, ConfirmationToken = token });
}

public static class J
{
    public static JsonObject O(params (string Key, JsonNode? Value)[] items)
    {
        var o = new JsonObject();
        foreach (var (k, v) in items) o[k] = v;
        return o;
    }
    public static JsonObject Step(string type, JsonObject? p = null) => new() { ["type"] = type, ["parameters"] = p ?? new JsonObject() };
    public static JsonArray Steps(params JsonObject[] steps) => new(steps.Select(s => (JsonNode)s).ToArray());
}
