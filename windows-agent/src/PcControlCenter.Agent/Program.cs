using System.Net;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using PcControlCenter.Agent.Api;
using PcControlCenter.Agent.Services;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Plugins;
using PcControlCenter.Core.Security;
using PcControlCenter.Platform.Windows;
using PcControlCenter.Plugins;

var builder = WebApplication.CreateBuilder(args);

var options = builder.Configuration.GetSection("Agent").Get<AgentOptions>() ?? new AgentOptions();
Directory.CreateDirectory(options.DataDirectory);
// Console commands of the server (link the PC, show the pairing QR…): they end without starting a second agent.
if (ServerSetup.IsCommand(args)) { Environment.ExitCode = await ServerSetup.RunCommandAsync(args, options, Console.Out); return; }
var mainPc = options.Server ? new MainPc(options.DataDirectory) : null;

var certificate = options.UseHttps ? CertificateProvider.LoadOrCreate(options.DataDirectory, options.AgentName) : null;
var fingerprint = certificate is null ? null : CertificateProvider.Fingerprint(certificate);

builder.WebHost.ConfigureKestrel(k =>
{
    k.ListenAnyIP(options.Port, listen => { if (certificate is not null) listen.UseHttps(certificate); });
    k.Limits.MaxRequestBodySize = 1024 * 1024;
});

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase));
    o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});

var securityStore = new SecuritySettingsStore(options.DataDirectory);
var security = securityStore.Load();
var platform = PlatformFactory.Create(options.LibreHardwareMonitorUrl);
#if WINDOWS_DESKTOP
platform = platform with { NowPlaying = new PcControlCenter.Agent.Desktop.SmtcNowPlayingService(), AppIcons = new PcControlCenter.Agent.Desktop.AppIconService() };
#endif
if (OperatingSystem.IsWindows())
    platform = platform with { Sonar = new PcControlCenter.Plugins.Audio.SonarHttpApi(PcControlCenter.Plugins.Audio.SonarHttpApi.DefaultCorePropsPath) };
if (mainPc is not null) platform = platform with { Shell = new ServerShellOpener(mainPc) };
// On the server the browser is closed when nobody uses it any more, to free its memory.
LiveView? liveView = mainPc is null ? null : new LiveView(options.NoVncDirectory, options.VncPort);
PcControlCenter.Core.Browser.CdpBrowserLauncher? serverBrowser = null;
if (mainPc is not null || !string.IsNullOrWhiteSpace(options.BrowserArguments))
    platform = platform with
    {
        Browser = serverBrowser = new PcControlCenter.Core.Browser.CdpBrowserLauncher(Path.Combine(options.DataDirectory, "browser-profile"))
        {
            IsAllowed = PcControlCenter.Plugins.Browser.BrowserPlugin.IsPublicAsync,
            ExtraArguments = (options.BrowserArguments ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries),
            CloseAfterIdle = mainPc is not null && options.BrowserIdleMinutes > 0 ? TimeSpan.FromMinutes(options.BrowserIdleMinutes) : null,
            InUse = () => liveView?.Watching > 0,
        },
    };
if (mainPc is not null)
    platform = platform with
    {
        BrowserOpenOnPc = async (url, ct) => (await mainPc.ExecuteAsync(new ActionDefinition
            { Type = "web.open", Parameters = new System.Text.Json.Nodes.JsonObject { ["url"] = url.AbsoluteUri } }, ActionSource.User, confirmed: true, ct)).IsSuccess,
        BrowserSignInOpened = ct => ServerSetup.ShowOnPcAsync(mainPc, liveView!,
            () => $"{(options.UseHttps ? "https" : "http")}://{(string.IsNullOrWhiteSpace(options.PublicHost) ? PairingUri.LocalAddress() : options.PublicHost.Trim())}:{options.Port}", ct),
    };
var smartHome = PcControlCenter.Plugins.SmartHome.SmartHomeService.CreateDefault(options.DataDirectory,
    new ProtectedSecretVault(Path.Combine(options.DataDirectory, "smarthome", "secrets.bin")));
var spotify = new PcControlCenter.Plugins.Media.SpotifyAccount(new ProtectedSecretVault(Path.Combine(options.DataDirectory, "spotify", "secrets.bin")), platform.Shell);
// Google (Gmail, Calendar) for Aurora: refresh token and client secret in their own DPAPI vault, never sent to the AI.
var google = new PcControlCenter.Plugins.Google.GoogleAccount(new ProtectedSecretVault(Path.Combine(options.DataDirectory, "google", "secrets.bin")), platform.Shell);
var googleContext = new PcControlCenter.Plugins.Google.GoogleContext();
// Sensitive operations prepared by Aurora (send, delete, invite) wait here for the user's own "sì".
var pendingActions = new PcControlCenter.Core.Jarvis.PendingActions();
// Documents: Aurora's online model is used for a document only after the user's yes for that request (set once it exists below).
Func<(PcControlCenter.Core.Jarvis.ILlmClient Client, string Name)?>? documentsCloud = null;
// Gemini for a picture of the screen, only after the user's yes (set once the AI settings are read).
PcControlCenter.Core.Documents.GeminiVision? screenCloud = null;
PcControlCenter.Core.Jarvis.ILlmClient? browserModel = null;
JarvisConfirmations? browserConfirmations = null;
// Aurora's memory notes, shared by Aurora, the Memoria screen and "save the summary in Memoria" (set once settings are read).
PcControlCenter.Core.Jarvis.AuroraNotes? auroraNotes = null;
// Projects live in the same memory folder (progetti/progetti.json); the folder is known once the settings are read.
Func<string>? memoryFolder = null;
var projectStore = new PcControlCenter.Core.Projects.ProjectStore(() => memoryFolder?.Invoke() ?? Path.Combine(options.DataDirectory, "jarvis", "notes"));
// Fridge expiry dates, in the same memory folder (frigo/frigo.json) so phone and tablet see the same list.
var fridgeStore = new PcControlCenter.Core.Fridge.FridgeStore(() => memoryFolder?.Invoke() ?? Path.Combine(options.DataDirectory, "jarvis", "notes"));
// Lessons in the same memory folder (lezioni/lezioni.json); the ones made from documents stay on this PC.
var lessonStore = new PcControlCenter.Core.Lessons.LessonStore(() => memoryFolder?.Invoke() ?? Path.Combine(options.DataDirectory, "jarvis", "notes"),
    Path.Combine(options.DataDirectory, "lessons"));
var productLookup = new PcControlCenter.Plugins.Fridge.OpenFoodFactsLookup(cachePath: Path.Combine(options.DataDirectory, "fridge", "products.json"));
platform = platform with { SmartHome = smartHome, Spotify = spotify, Google = google, GoogleContext = googleContext, Pending = pendingActions,
    CloudModel = () => documentsCloud?.Invoke(), ScreenCloud = () => screenCloud, BrowserModel = () => browserModel,
    BrowserConfirm = (q, ct) => browserConfirmations?.AskAsync(q, ct) ?? Task.FromResult(false),
    BrowserProgress = p => browserConfirmations?.Progress(p), Memory = () => auroraNotes, Projects = projectStore, Fridge = fridgeStore, Lessons = lessonStore };
// Notifications on the phone (Firebase Cloud Messaging of the user's own project, content encrypted per phone) and
// the reminders and timers Aurora sets, which arrive as notifications.
var push = new PcControlCenter.Plugins.Notifications.PushService(new ProtectedSecretVault(Path.Combine(options.DataDirectory, "push", "secrets.bin")),
    Path.Combine(options.DataDirectory, "push", "settings.json"));
var reminders = new PcControlCenter.Plugins.Notifications.ReminderStore(Path.Combine(options.DataDirectory, "push", "reminders.json"));
// Heavy, non private jobs on the free GPU of the user's Kaggle account; results in Documents\Aurora\Kaggle.
var kaggle = new PcControlCenter.Core.Kaggle.KaggleJobs(new PcControlCenter.Core.Kaggle.KaggleClient(), Path.Combine(options.DataDirectory, "kaggle"),
    () => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Aurora", "Kaggle"));
kaggle.Start();
platform = platform with { Kaggle = kaggle };
// Study and work plans (memory folder, progetti/piani.json), their reminders, and "vai" shared with Aurora.
var planning = new PcControlCenter.Core.Planning.PlanningService(
    new PcControlCenter.Core.Planning.PlanStore(() => memoryFolder?.Invoke() ?? Path.Combine(options.DataDirectory, "jarvis", "notes")),
    projectStore, pendingActions) { Timers = new PcControlCenter.Plugins.Planning.PlanReminders(reminders, TimeProvider.System) };
platform = platform with { Planning = planning };
var builtins = BuiltinPlugins.Create(platform, options.DataDirectory)
    .Append(new PcControlCenter.Plugins.Notifications.RemindersPlugin(reminders, () => push.Configured && push.Devices().Count > 0,
        // "mandamelo sul telefono": the text arrives now, with a Copy button, also in the quiet hours (the user asked).
        (title, text, ct) => push.NotifyAsync(PcControlCenter.Plugins.Notifications.PushKind.Note, title, text, ttl: TimeSpan.FromDays(1), ct: ct),
        () => push.LastError)).ToList();

builder.Services.AddSingleton(options);
builder.Services.AddSingleton(securityStore);
builder.Services.AddSingleton(security);
builder.Services.AddSingleton<ISourcePolicy>(new DefaultSourcePolicy(security));
builder.Services.AddSingleton(new ConfirmationService());
builder.Services.AddSingleton<IAuditLog>(new JsonlAuditLog(Path.Combine(options.DataDirectory, "logs", "audit.jsonl")));
builder.Services.AddSingleton<ActionEngine>();
var macros = new PcControlCenter.Core.Macros.PcMacroStore(Path.Combine(options.DataDirectory, "macros", "macros.json"));
var localData = new PcControlCenter.Core.Storage.LocalDataRegistry();
localData.Register(macros);
// The user's own phrases ("buonanotte Aurora" → spegni il PC): matched on the PC, no AI.
var auroraPhrases = new PcControlCenter.Core.Jarvis.AuroraPhrases(Path.Combine(options.DataDirectory, "jarvis", "phrases.json"));
localData.Register(auroraPhrases);
builder.Services.AddSingleton(auroraPhrases);
var workspaces = builtins.OfType<PcControlCenter.Plugins.Workspaces.WorkspacesPlugin>().Single();
localData.Register(workspaces.Store);
builder.Services.AddSingleton(workspaces.Store);
builder.Services.AddSingleton(platform.Displays);
builder.Services.AddSingleton<PcControlCenter.Core.Platform.IShellOpener>(platform.Shell);
// File search: only the folders the user authorises, indexed on this PC (deletable from the app like every local data).
var fileSearch = builtins.OfType<PcControlCenter.Plugins.FileSearch.FileSearchPlugin>().Single().Service;
localData.Register(fileSearch);
builder.Services.AddSingleton(fileSearch);
builder.Services.AddHostedService(_ => new PcControlCenter.Agent.Services.FileSearchIndexer(fileSearch));
builder.Services.AddSingleton(macros);
builder.Services.AddSingleton(localData);
builder.Services.AddSingleton<IPluginStateStore>(new FilePluginStateStore(Path.Combine(options.DataDirectory, "plugins")));
builder.Services.AddSingleton(sp =>
{
    var pm = new PluginManager(sp.GetRequiredService<ActionEngine>(), sp.GetRequiredService<IPluginStateStore>(), sp.GetRequiredService<ILogger<PluginManager>>());
    foreach (var plugin in builtins) pm.AddBuiltIn(plugin);
    pm.Initialize();
    // Macros made in the app, copied here so Aurora and the command center can run them on the PC.
    var engine = sp.GetRequiredService<ActionEngine>();
    engine.Register(new PcControlCenter.Core.Macros.MacroRunHandler(macros)
    {
        Unavailable = mainPc is null ? null : async ct => await mainPc.IsOnlineAsync(ct) ? null : MainPc.OffMessage,
    });
    engine.Register(new PcControlCenter.Core.Macros.MacroListHandler(macros));
    // The apps and files of a plan are opened by the Action Engine after the user's "vai"; on the server, by the PC.
    PcControlCenter.Agent.Services.PlanningLink.Connect(planning, engine, onServer: mainPc is not null);
    workspaces.AppsConfig = () => pm.GetConfiguration(PcControlCenter.Plugins.Applications.ApplicationsPlugin.PluginId);
    return pm;
});
builder.Services.AddSingleton(new DeviceRegistry(options.DataDirectory));
builder.Services.AddSingleton(new DeviceProfileStore(options.DataDirectory));
var remoteAccess = new RemoteAccess(options.DataDirectory);
builder.Services.AddSingleton(remoteAccess);
builder.Services.AddSingleton(new TransferCodes());
builder.Services.AddSingleton(sp => new AgentRuntime(options, AgentRuntime.LoadOrCreateAgentId(options.DataDirectory), fingerprint));
builder.Services.AddSingleton(platform.Hardware);
builder.Services.AddSingleton(platform.SystemInfo);
builder.Services.AddSingleton(platform.NowPlaying);
builder.Services.AddSingleton(platform.Mixer);
builder.Services.AddSingleton(smartHome);
builder.Services.AddSingleton(spotify);
builder.Services.AddSingleton(google);
builder.Services.AddSingleton(googleContext);
builder.Services.AddSingleton(new PcControlCenter.Plugins.Google.GoogleOverview(google, platform.Shell));
builder.Services.AddSingleton<PcControlCenter.Agent.Services.DesktopPrompts>();

// JARVIS: text assistant. The LLM runs remotely (Gemini API by default, or any OpenAI-compatible endpoint) and the
// Action Engine is its tool runner; no speech or AI model is loaded in the agent (voice is handled by the phone).
var jarvisSettings = new JarvisSettingsStore(options.DataDirectory);
memoryFolder = () => jarvisSettings.NotesFolder;
builder.Services.AddSingleton(projectStore);
builder.Services.AddSingleton(planning);
auroraNotes = new PcControlCenter.Core.Jarvis.AuroraNotes(() => jarvisSettings.NotesFolder, localDir: jarvisSettings.MemoryCacheFolder);
// The Aurora look of the Obsidian graph: also here, because Aurora may not read her memory while Obsidian is closed.
_ = Task.Run(() => PcControlCenter.Core.Jarvis.ObsidianStyle.Apply(jarvisSettings.NotesFolder));
// Writes sistema/personalita.md at once, so the user finds it without asking Aurora something first.
_ = Task.Run(() => PcControlCenter.Core.Jarvis.AuroraPersonality.Read(jarvisSettings.NotesFolder));
// Search by meaning in Memoria: vectors only on this PC (agent data folder), deletable like the file index.
var noteMeaning = fileSearch.Embedder is { } embedder
    ? new PcControlCenter.Core.Jarvis.NoteMeaning(auroraNotes, embedder, Path.Combine(options.DataDirectory, "memory", "vectors.db"))
    {
        Enabled = () => fileSearch.Folders.Options.SearchByMeaning,
    }
    : null;
if (noteMeaning is not null) localData.Register(noteMeaning);
builder.Services.AddSingleton(jarvisSettings);
builder.Services.AddSingleton(new PcControlCenter.Core.Jarvis.JarvisMemory(Path.Combine(options.DataDirectory, "jarvis", "memory.json")));
var jarvisConfirmations = new JarvisConfirmations();
builder.Services.AddSingleton(jarvisConfirmations);
builder.Services.AddSingleton(new EdgeVoiceService(Path.Combine(options.DataDirectory, "voice-cache")));
// ChatGPT (the user's own plan) answers first when signed in; then Gemini, then the FreeLLMAPI backup.
var chatGptAccount = new PcControlCenter.Plugins.ChatGpt.ChatGptAccount(new ProtectedSecretVault(Path.Combine(options.DataDirectory, "chatgpt", "secrets.bin")), platform.Shell);
var chatGpt = new PcControlCenter.Core.Jarvis.ChatGptClient(chatGptAccount, jarvisSettings.ChatGpt);
chatGptAccount.SignedInChanged += chatGpt.Reset;
builder.Services.AddSingleton(chatGptAccount);
builder.Services.AddSingleton(chatGpt);
var llmClient = new PcControlCenter.Core.Jarvis.OpenAiCompatibleClient(jarvisSettings.Llm)
{
    ChatGpt = chatGpt,
    // Sensitive data (passwords, IBAN, documents, health…) never moves from ChatGPT to the free services without a yes on the phone.
    ApproveSensitiveFallback = (question, ct) => jarvisSettings.Options.SensitiveGuard
        ? jarvisConfirmations.ConfirmAsync("Dati sensibili", question, PcControlCenter.Core.Actions.RiskLevel.Sensitive, ct)
        : Task.FromResult(true),
    SensitiveOptions = () => (jarvisSettings.Options.SensitiveGuard ? jarvisSettings.Options.SensitiveLevel : PcControlCenter.Core.Jarvis.SensitiveData.Off, jarvisSettings.Options.SensitiveRemember),
};
builder.Services.AddSingleton(llmClient);
browserModel = llmClient;
browserConfirmations = jarvisConfirmations;
screenCloud = new PcControlCenter.Core.Documents.GeminiVision(jarvisSettings.Llm);
documentsCloud = () => (llmClient, chatGptAccount.SignedIn ? "ChatGPT" : jarvisSettings.Llm().IsGemini ? "Google Gemini"
    : Uri.TryCreate(jarvisSettings.Llm().BaseUrl, UriKind.Absolute, out var aiUri) ? aiUri.Host : "il servizio AI online");
var documentsPlugin = builtins.OfType<PcControlCenter.Plugins.Documents.DocumentsPlugin>().Single();
builder.Services.AddSingleton(documentsPlugin);
builder.Services.AddSingleton(builtins.OfType<PcControlCenter.Plugins.Circuits.CircuitsPlugin>().Single());
builder.Services.AddSingleton(builtins.OfType<PcControlCenter.Plugins.Lessons.LessonsPlugin>().Single());
builder.Services.AddSingleton<PcControlCenter.Core.Jarvis.ILlmClient>(llmClient);
builder.Services.AddSingleton<PcControlCenter.Core.Jarvis.JarvisDiagnostics>();
// Universal command center: typed or spoken commands → a plan of real actions, shown, then run by the Action Engine.
var commandHistory = new PcControlCenter.Core.Commands.CommandHistory(Path.Combine(options.DataDirectory, "commands", "history.jsonl"));
localData.Register(commandHistory);
builder.Services.AddSingleton(sp =>
{
    var pm = sp.GetRequiredService<PluginManager>(); // every module's actions registered before plans are checked
    var center = new PcControlCenter.Core.Commands.CommandCenter(sp.GetRequiredService<ActionEngine>(),
        () => llmClient, commandHistory); // without a working AI only direct commands are understood
    PcControlCenter.Plugins.Commands.CommandSuggestionSources.AddAll(center, platform.Apps,
        () => pm.GetConfiguration(PcControlCenter.Plugins.Applications.ApplicationsPlugin.PluginId), macros, workspaces.Store);
    return center;
});
builder.Services.AddSingleton(sp =>
{
    sp.GetRequiredService<PluginManager>(); // make sure every module's actions are registered before the tools are listed
    var o = jarvisSettings.Options;
    var assistant = new PcControlCenter.Core.Jarvis.JarvisAssistant(sp.GetRequiredService<ActionEngine>(), sp.GetRequiredService<PcControlCenter.Core.Jarvis.ILlmClient>(),
        sp.GetRequiredService<PcControlCenter.Core.Jarvis.JarvisMemory>(), sp.GetRequiredService<JarvisConfirmations>(),
        () => mainPc?.Settings?.Name ?? options.AgentName, diagnostics: sp.GetRequiredService<PcControlCenter.Core.Jarvis.JarvisDiagnostics>())
    {
        UseLocalIntents = o.LocalIntents,
        SmartToolSelection = o.SmartToolSelection,
        FastModel = () => string.IsNullOrWhiteSpace(jarvisSettings.Options.FastModel) ? null : jarvisSettings.Options.FastModel.Trim(),
        Notes = auroraNotes,
        NotesByMeaning = noteMeaning,
        LearnFromChats = () => jarvisSettings.Options.LearnFromChats,
        Contexts = new PcControlCenter.Core.Jarvis.IAssistantContext[] { googleContext, new PcControlCenter.Core.Planning.PlanningContext(planning) },
        Planning = planning,
        Pending = pendingActions,
        Phrases = auroraPhrases,
        // The model by request: light and without hidden reasoning for small talk, more reasoning for hard ones.
        TierModel = tier => PcControlCenter.Agent.Services.JarvisSettingsStore.TierModel(jarvisSettings.Options, jarvisSettings.Llm().IsGemini, tier),
        // Today's weather for the briefing ("Aurora buongiorno"), from Open-Meteo: free, no key.
        Weather = (place, ct) => PcControlCenter.Core.Jarvis.BriefingWeather.LookupAsync(place, ct),
    };
    // Long jobs (deep research with a report) run in the background and resume after a restart. Reports go to the
    // memory folder (Drive) in "ricerche", or to the PC when that folder is not set or not reachable.
    assistant.Tasks = new PcControlCenter.Core.Jarvis.BackgroundTaskManager(jarvisSettings.MemoryCacheFolder, sp.GetRequiredService<PcControlCenter.Core.Jarvis.ILlmClient>(),
        (query, ct) => assistant.ExecuteInBackgroundAsync("research_web", new System.Text.Json.Nodes.JsonObject { ["query"] = query, ["pages"] = 3 }, ct),
        () => jarvisSettings.NotesFolder);
    assistant.Tasks.Start();
    return assistant;
});
builder.Services.AddSingleton(push);
builder.Services.AddSingleton(reminders);
builder.Services.AddSingleton(fridgeStore);
builder.Services.AddSingleton<PcControlCenter.Plugins.Fridge.IProductLookup>(productLookup);
builder.Services.AddHostedService(sp => new NotificationLoop(push, reminders, fridgeStore, google, sp.GetRequiredService<PcControlCenter.Core.Jarvis.JarvisAssistant>(),
    jarvisConfirmations, options.DataDirectory, sp.GetRequiredService<ILogger<NotificationLoop>>(), kaggle,
    sp.GetRequiredService<PcControlCenter.Plugins.Lessons.LessonsPlugin>().Service, planning));
builder.Services.AddSingleton<HardwareHub>();
if (mainPc is not null)
{
    builder.Services.AddSingleton(mainPc);
    builder.Services.AddHostedService(sp => new MainPcMonitor(mainPc, sp.GetRequiredService<ActionEngine>(), sp.GetRequiredService<ILogger<MainPcMonitor>>()));
}
builder.Services.AddSingleton<ProcessMetrics>();
builder.Services.AddSingleton<UpdateService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<UpdateService>());
builder.Services.AddHostedService<DiscoveryResponder>();
#if WINDOWS_DESKTOP
builder.Services.AddHostedService<PcControlCenter.Agent.Desktop.TrayIcon>();
builder.Services.AddHostedService<PcControlCenter.Agent.Desktop.CommandBar>();
#endif

// Rate limiting per client address: general API and a much stricter budget for pairing attempts.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
    {
        var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return ctx.Request.Path.StartsWithSegments("/api/v1/pair")
            ? RateLimitPartition.GetFixedWindowLimiter("pair:" + ip, _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) })
            : RateLimitPartition.GetFixedWindowLimiter(ip, _ => new FixedWindowRateLimiterOptions { PermitLimit = 300, Window = TimeSpan.FromSeconds(10) });
    });
});

var app = builder.Build();
app.Services.GetRequiredService<PluginManager>(); // load plugins at startup
string PublicHost() => string.IsNullOrWhiteSpace(options.PublicHost) ? PairingUri.LocalAddress() : options.PublicHost.Trim();
if (mainPc is not null)
{
    mainPc.Confirm = (question, ct) => jarvisConfirmations.ConfirmAsync("Conferma per il PC", question, PcControlCenter.Core.Actions.RiskLevel.Sensitive, ct);
    var serverUpdate = new ServerUpdate(options.DataDirectory, UpdateService.CurrentVersionText,
        ct => ServerUpdate.LatestTagAsync(options.UpdateRepository, ct));
    app.Lifetime.ApplicationStarted.Register(() => _ = Task.Run(async () =>
    {
        if (serverUpdate.Finished() is { } done)
            await push.NotifyAsync(PcControlCenter.Plugins.Notifications.PushKind.Note, "Aurora", done, ttl: TimeSpan.FromDays(1));
    }));
    ServerSetup.RegisterActions(app.Services.GetRequiredService<ActionEngine>(), mainPc, liveView!,
        () => $"{(options.UseHttps ? "https" : "http")}://{PublicHost()}:{options.Port}", serverBrowser!.ShowAsync, serverUpdate);
    // The page's browser button is for signing in: an ordinary window, unless Aurora is working in hers.
    Chooser.Map(app, new WebDoor(options.DataDirectory), liveView!, options.VelxioUrl, async ct =>
    {
        try { await serverBrowser!.SignInAsync(null, ct); }
        catch (InvalidOperationException) { await serverBrowser!.ShowAsync(ct); }
    });
    app.Lifetime.ApplicationStopping.Register(() => serverBrowser!.ShutdownAsync().Wait(TimeSpan.FromSeconds(8)));
}

// LAN only by default: requests from public addresses are refused unless explicitly allowed. With "access from outside
// home" on, Tailscale addresses (the user's own private VPN) are accepted too; the rest of the Internet still is not.
app.Use(async (ctx, next) =>
{
    var remote = ctx.Connection.RemoteIpAddress;
    if (!options.AllowRemoteNetworks && remote is not null && !remoteAccess.Allows(remote))
    {
        ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
        await ctx.Response.WriteAsJsonAsync(new { error = RemoteAccess.IsTailscale(remote)
            ? "Access from outside home is off on the PC (tray icon → Access from outside home)"
            : "Only local network clients are allowed (Agent:AllowRemoteNetworks=false)" });
        return;
    }
    await next();
});
app.UseRateLimiter();
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });
if (mainPc is not null)
{
    app.UseRouting();
    app.UseMainPc(mainPc);
    liveView!.Map(app);
}
Endpoints.Map(app);
EventStream.Map(app);
LevelStream.Map(app);

var devices = app.Services.GetRequiredService<DeviceRegistry>();
void ShowCode(string code) => app.Logger.LogWarning(
    "PAIRING CODE: {Code}  (port {Port}, certificate {Fp})  QR/URI: {Uri}", code, options.Port, fingerprint?[..16] ?? "http",
    PairingUri.Build(PublicHost(), options.Port, code, fingerprint, remoteAccess.Enabled ? remoteAccess.TailscaleAddress() : null));
if (mainPc is not null)
    ServerMode.MapLocal(app, options, () => PairingUri.Build(PublicHost(), options.Port, devices.CurrentPairingCode(), fingerprint,
        remoteAccess.Enabled ? remoteAccess.TailscaleAddress() : null));
devices.PairingCodeChanged += ShowCode;
ShowCode(devices.CurrentPairingCode());

// Reach the memory folder at start: the area subfolders appear at once, so the user can see it is the right folder.
app.Lifetime.ApplicationStarted.Register(() => _ = Task.Run(() =>
{
    try { app.Services.GetRequiredService<PcControlCenter.Core.Jarvis.JarvisAssistant>().Notes?.All(); }
    catch (Exception) { /* the folder may not be reachable yet: it is tried again at the first request */ }
}));

app.Run();

public partial class Program;
