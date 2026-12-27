using PcControlCenter.Plugins.Applications;
using PcControlCenter.Plugins.Audio;
using PcControlCenter.Plugins.Files;
using PcControlCenter.Plugins.Hardware;
using PcControlCenter.Plugins.Media;
using PcControlCenter.Plugins.Messaging;
using PcControlCenter.Plugins.Power;
using PcControlCenter.Plugins.SmartHome;
using PcControlCenter.Plugins.Web;
using PcControlCenter.Plugins.WindowManagement;

namespace PcControlCenter.Plugins;

public sealed record PlatformBundle(IApplicationService Apps, IShellOpener Shell, IAudioService Audio, IMediaKeyService MediaKeys,
    IPowerService Power, IHardwareMonitor Hardware, ISystemInfoProvider SystemInfo, IAudioMixer Mixer, IEqualizerBackend Equalizer)
{
    public INowPlayingService NowPlaying { get; init; } = new UnsupportedNowPlaying();
    /// <summary>SteelSeries Sonar local API; null = only the Windows-device fallback.</summary>
    public ISonarApi? Sonar { get; init; }
    /// <summary>Executable icons for the phone (desktop build).</summary>
    public IAppIconService AppIcons { get; init; } = new UnsupportedAppIcons();
    public IWindowService Windows { get; init; } = new UnsupportedWindows();
    /// <summary>Monitors and window positions (workspaces).</summary>
    public IDisplayService Displays { get; init; } = new UnsupportedDisplays();
    /// <summary>A picture of the screen, when the user asks about it.</summary>
    public IScreenCapture Screen { get; init; } = new UnsupportedScreen();
    /// <summary>Gemini for pictures, only with the user's yes; null = not available.</summary>
    public Func<PcControlCenter.Core.Documents.GeminiVision?>? ScreenCloud { get; init; }
    /// <summary>Saved ambienti; null = created in the data directory.</summary>
    public PcControlCenter.Core.Workspaces.AmbienteStore? Ambienti { get; init; }
    /// <summary>Windows Recycle Bin for "cestina il file".</summary>
    public IRecycleBin RecycleBin { get; init; } = new UnsupportedRecycleBin();
    /// <summary>File search (authorised folders + local index); null = created in the data directory.</summary>
    public PcControlCenter.Core.FileSearch.FileSearchService? FileSearch { get; init; }
    /// <summary>Documents module settings (local model); null = in the data directory.</summary>
    public PcControlCenter.Core.Documents.DocumentSettingsStore? DocumentSettings { get; init; }
    /// <summary>HTTP handler for Ollama (tests); null = real network to the local Ollama.</summary>
    public HttpMessageHandler? OllamaHandler { get; init; }
    /// <summary>Strata's command line and server (tests: fakes).</summary>
    public PcControlCenter.Core.Documents.IStrataTerminal? StrataTerminal { get; init; }
    public HttpMessageHandler? StrataHandler { get; init; }
    /// <summary>Aurora's online model and its name, for documents the user agreed to send; null = none.</summary>
    public Func<(PcControlCenter.Core.Jarvis.ILlmClient Client, string Name)?>? CloudModel { get; init; }
    /// <summary>Aurora's memory notes (shared with Aurora), for saving document summaries in Memoria.</summary>
    public Func<PcControlCenter.Core.Jarvis.AuroraNotes?>? Memory { get; init; }
    /// <summary>Projects in the memory folder (shared with the REST API); null = one in the data folder (tests).</summary>
    public PcControlCenter.Core.Projects.ProjectStore? Projects { get; init; }
    /// <summary>Study and work plans, shared with Aurora and the REST API; null = one in the data folder (tests).</summary>
    public PcControlCenter.Core.Planning.PlanningService? Planning { get; init; }
    /// <summary>Lessons, shared with the REST API; null = one in the data folder (tests).</summary>
    public PcControlCenter.Core.Lessons.LessonStore? Lessons { get; init; }
    /// <summary>Fridge expiry dates in the memory folder (shared with the REST API); null = one in the data folder (tests).</summary>
    public PcControlCenter.Core.Fridge.FridgeStore? Fridge { get; init; }
    /// <summary>Keyboard input (WhatsApp send after confirmation).</summary>
    public IInputService Input { get; init; } = new UnsupportedInput();
    /// <summary>Docker command line and Velxio's local server, for circuits (tests: fakes).</summary>
    public PcControlCenter.Core.Circuits.IDocker? Docker { get; init; }
    public HttpMessageHandler? VelxioHandler { get; init; }
    public PcControlCenter.Core.Circuits.ICircuitProbe? CircuitProbe { get; init; }
    public PcControlCenter.Core.Circuits.ISpiceRunner? Spice { get; init; }
    public PcControlCenter.Core.Circuits.IArduinoCli? Arduino { get; init; }
    /// <summary>Where circuits are saved; null = Documents\Aurora\Circuiti.</summary>
    public Func<string>? Circuits { get; init; }
    /// <summary>Batch jobs on the user's Kaggle account; null = created in the data directory.</summary>
    public PcControlCenter.Core.Kaggle.KaggleJobs? Kaggle { get; init; }
    /// <summary>Reads web pages as text for get_page_content; null = not available.</summary>
    public IPageReader? PageReader { get; init; } = new HttpPageReader();
    /// <summary>The browser Aurora drives; null = the installed Edge or Chrome with a profile in the data directory.</summary>
    public PcControlCenter.Core.Browser.IBrowserLauncher? Browser { get; init; }
    /// <summary>The AI and the phone confirmation for browser tasks (created after the plugins, so asked when needed).</summary>
    public Func<PcControlCenter.Core.Jarvis.ILlmClient?>? BrowserModel { get; init; }
    public Func<PcControlCenter.Core.Browser.BrowserQuestion, CancellationToken, Task<bool>>? BrowserConfirm { get; init; }
    public Action<PcControlCenter.Core.Browser.BrowserProgress>? BrowserProgress { get; init; }
    /// <summary>The server's: shows the sign-in window on the main PC and says so.</summary>
    public Func<CancellationToken, Task<PcControlCenter.Core.Actions.ActionResult>>? BrowserSignInOpened { get; init; }
    /// <summary>The server's: opens a page on the main PC; false when the PC cannot be reached.</summary>
    public Func<Uri, CancellationToken, Task<bool>>? BrowserOpenOnPc { get; init; }
    /// <summary>Web result lists for search_web; null = only open the results page.</summary>
    public IWebSearch? WebSearch { get; init; } = new FallbackWebSearch(new DuckDuckGoSearch(), new BingSearch());
    /// <summary>Smart-home devices and their secrets; null = in-memory (tests), created from the data directory.</summary>
    public SmartHomeService? SmartHome { get; init; }
    /// <summary>The user's Spotify account (Web API, Premium) for spotify_play_music; null = only open the search in the app.</summary>
    public SpotifyAccount? Spotify { get; init; }
    /// <summary>The user's Google account (Gmail, Calendar); null = not linkable (tools answer "not connected").</summary>
    public Google.GoogleAccount? Google { get; init; }
    /// <summary>Recent Gmail/Calendar operations, shared with Aurora's prompt.</summary>
    public Google.GoogleContext? GoogleContext { get; init; }
    /// <summary>Clock and time zone for calendar dates (tests use a fixed one).</summary>
    public TimeProvider Time { get; init; } = TimeProvider.System;
    /// <summary>Folder for email attachments; null = Downloads\Aurora.</summary>
    public Func<string>? Downloads { get; init; }
    /// <summary>Operations waiting for the user's "sì" (shared with Aurora); null = a private one (tests).</summary>
    public PcControlCenter.Core.Jarvis.PendingActions? Pending { get; init; }
}

public static class BuiltinPlugins
{
    /// <param name="dataDirectory">Where plugins that keep their own data (equalizer presets) store it.</param>
    public static IReadOnlyList<IPlugin> Create(PlatformBundle p, string dataDirectory, LaunchTracker? tracker = null)
    {
        var fileSearch = p.FileSearch ?? new PcControlCenter.Core.FileSearch.FileSearchService(
            new PcControlCenter.Core.FileSearch.SearchFolderStore(Path.Combine(dataDirectory, "files", "folders.json"), p.Time),
            new PcControlCenter.Core.FileSearch.FileIndex(Path.Combine(dataDirectory, "files", "index.db")), p.RecycleBin, time: p.Time);
        var projects = p.Projects ?? new PcControlCenter.Core.Projects.ProjectStore(() => Path.Combine(dataDirectory, "memoria"), p.Time);
        var docSettings = p.DocumentSettings ?? new PcControlCenter.Core.Documents.DocumentSettingsStore(Path.Combine(dataDirectory, "documents", "settings.json"));
        // One client for Ollama and Strata: it never keeps the documents model and EmbeddingGemma in memory together.
        var ollama = new PcControlCenter.Core.Documents.OllamaTextModel(() => docSettings.Current, p.OllamaHandler)
        {
            Time = p.Time,
            Strata = new PcControlCenter.Core.Documents.StrataEngine(() => docSettings.Current, p.StrataTerminal, p.StrataHandler) { Time = p.Time },
        };
        // Search by meaning: EmbeddingGemma in the same local Ollama, used only once the user has downloaded it
        // (the multimodal 740M when search in pictures is on and installed).
        fileSearch.Embedder ??= new PcControlCenter.Core.FileSearch.OllamaEmbedder(ollama, p.Time, () => fileSearch.Folders.Options.ImagesByMeaning);
        var documents = new PcControlCenter.Core.Documents.DocumentService(fileSearch)
        {
            Uploads = new PcControlCenter.Core.Documents.UploadLog(Path.Combine(dataDirectory, "documents", "uploads.json")),
        };
        // Circuits: the simulator and the big local model never run together.
        var velxio = new PcControlCenter.Core.Circuits.VelxioSimulator(p.Docker, p.VelxioHandler,
            () => PcControlCenter.Core.Circuits.VelxioSimulator.ReadAddress(Path.Combine(dataDirectory, "velxio.txt")));
        ollama.BeforeChat = velxio.StopAsync;
        Func<string> circuitsFolder = p.Circuits ?? (() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Aurora", "Circuiti"));
        var uploader = new PcControlCenter.Core.Circuits.Uploader(p.Arduino ?? new PcControlCenter.Core.Circuits.ArduinoCli(), circuitsFolder);
        var circuits = new PcControlCenter.Core.Circuits.CircuitService(ollama, ollama.FreeAsync, velxio, p.CircuitProbe ?? new PcControlCenter.Core.Circuits.VelxioProbe { Address = () => velxio.Address },
            p.Spice ?? new PcControlCenter.Core.Circuits.NgSpiceCli(),
            circuitsFolder, p.Time);
        circuits.Hold = ollama.HoldAsync;
        var lessons = new PcControlCenter.Core.Lessons.LessonService(
            p.Lessons ?? new PcControlCenter.Core.Lessons.LessonStore(() => Path.Combine(dataDirectory, "memoria"), Path.Combine(dataDirectory, "lessons"), p.Time),
            ollama, () => (p.CloudModel ?? (() => null))() is { } c ? new PcControlCenter.Core.Documents.CloudTextModel(c.Client, c.Name) : null, p.Time)
        {
            SaveNote = (title, text) => p.Memory?.Invoke()?.Save(title, text),
        };
        if (p.WebSearch is { } webSearch && p.PageReader is { } pageReader) lessons.Research = new Lessons.LessonResearch(webSearch, pageReader).FindAsync;
        var googleContext = p.GoogleContext ?? new Google.GoogleContext(p.Time);
        var google = p.Google ?? new Google.GoogleAccount(new InMemorySecretVault(), p.Shell);
        var planning = p.Planning ?? new PcControlCenter.Core.Planning.PlanningService(
            new PcControlCenter.Core.Planning.PlanStore(() => Path.Combine(dataDirectory, "memoria"), p.Time), projects,
            p.Pending ?? new PcControlCenter.Core.Jarvis.PendingActions(p.Time), p.Time);
        planning.Windows ??= p.Windows;
        planning.Calendar ??= new Planning.GooglePlanCalendar(new Google.GoogleApi(google), p.Time);
        planning.FindFiles ??= (words, ct) => Planning.PlanMaterials.FilesAsync(fileSearch, words, ct);
        planning.FindMaterial ??= (name, ct) => Planning.PlanMaterials.FindAsync(fileSearch, p.Memory?.Invoke(), name, ct);
        return new IPlugin[]
    {
        new ApplicationsPlugin(p.Apps, tracker ?? new LaunchTracker(), p.AppIcons, p.Windows),
        new Messaging.WhatsAppPlugin(p.Apps, p.Windows, p.Input, p.Shell),
        new WebPlugin(p.Shell, p.Apps, p.WebSearch, p.PageReader, p.Time)
        {
            // Only Qwen on this PC, no online model: codes must not use up anybody's free quota. If it does not answer
            // within a minute (not installed, still loading, busy) the codes found by the patterns are enough.
            DealModel = async (system, user, ct) =>
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(TimeSpan.FromSeconds(60));
                return await ollama.QwenAsync(system, user, json: true, maxTokens: 800, TimeSpan.FromSeconds(60), limit.Token);
            },
        },
        new Browser.BrowserPlugin(
            p.Browser ?? new PcControlCenter.Core.Browser.CdpBrowserLauncher(Path.Combine(dataDirectory, "browser-profile")) { IsAllowed = Browser.BrowserPlugin.IsPublicAsync },
            p.BrowserModel ?? (() => null), p.BrowserConfirm, p.BrowserProgress, p.BrowserSignInOpened, p.BrowserOpenOnPc,
            p.BrowserOpenOnPc is null ? url => p.Shell.Open(url.AbsoluteUri) : null),
        new WindowsPlugin(p.Windows),
        new FilesPlugin(p.Shell),
        new WindowsSettings.SettingsPagesPlugin(p.Shell),
        new FileSearch.FileSearchPlugin(fileSearch, p.Shell),
        new Documents.DocumentsPlugin(documents,
            ollama, p.CloudModel ?? (() => null)) { Settings = docSettings, Memory = p.Memory ?? (() => null), Projects = projects },
        new Projects.ProjectsPlugin(projects),
        new Lessons.LessonsPlugin(lessons, documents),
        new Fridge.FridgePlugin(p.Fridge ?? new PcControlCenter.Core.Fridge.FridgeStore(() => Path.Combine(dataDirectory, "memoria"), p.Time)),
        new Workspaces.WorkspacesPlugin(p.Ambienti ?? new PcControlCenter.Core.Workspaces.AmbienteStore(Path.Combine(dataDirectory, "workspaces", "ambienti.json"), p.Time),
            p.Displays, p.Windows, p.Apps),
        new Circuits.CircuitsPlugin(circuits, velxio, uploader, p.Shell) { Library = new PcControlCenter.Core.Circuits.CircuitLibrary(circuitsFolder) },
        new Kaggle.KagglePlugin(p.Kaggle ?? new PcControlCenter.Core.Kaggle.KaggleJobs(new PcControlCenter.Core.Kaggle.KaggleClient(),
            Path.Combine(dataDirectory, "kaggle"), time: p.Time), documents),
        new Screen.ScreenPlugin(p.Screen, ollama, p.ScreenCloud ?? (() => null)),
        new AudioPlugin(p.Audio, p.Mixer),
        new SonarPlugin(p.Mixer, p.Sonar),
        new EqualizerPlugin(p.Equalizer, new EqualizerPresetStore(Path.Combine(dataDirectory, "equalizer-presets.json"))),
        new SpotifyPlugin(p.MediaKeys, p.Mixer, p.NowPlaying, p.Spotify, p.Shell, p.Apps),
        new SystemPlugin(p.Power),
        new HardwarePlugin(p.Hardware, p.Apps, p.Audio, p.SystemInfo),
        new SmartHomePlugin(p.SmartHome ?? SmartHomeService.CreateDefault(dataDirectory, new InMemorySecretVault())),
        new Planning.PlanningPlugin(planning),
        new Google.GooglePlugin(google, googleContext, p.Shell, p.Time, p.Downloads, p.Pending)
        {
            OnPc = (api, gmail) => new Google.GmailPrivate(api, googleContext, gmail, ollama, documents),
        },
    };
    }
}
