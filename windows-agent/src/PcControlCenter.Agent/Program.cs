using System.Net;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using PcControlCenter.Agent.Api;
using PcControlCenter.Agent.Services;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Jarvis;
using PcControlCenter.Core.Plugins;
using PcControlCenter.Core.Security;
using PcControlCenter.Platform.Windows;
using PcControlCenter.Plugins;
using PcControlCenter.Plugins.Integrations.Git;

var builder = WebApplication.CreateBuilder(args);

var options = builder.Configuration.GetSection("Agent").Get<AgentOptions>() ?? new AgentOptions();
Directory.CreateDirectory(options.DataDirectory);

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
var platform = PlatformFactory.Create();
#if WINDOWS_DESKTOP
platform = platform with { NowPlaying = new PcControlCenter.Agent.Desktop.SmtcNowPlayingService(), AppIcons = new PcControlCenter.Agent.Desktop.AppIconService() };
#endif
if (OperatingSystem.IsWindows())
    platform = platform with { Sonar = new PcControlCenter.Plugins.Audio.SonarHttpApi(PcControlCenter.Plugins.Audio.SonarHttpApi.DefaultCorePropsPath) };
var builtins = BuiltinPlugins.Create(platform, options.DataDirectory);

builder.Services.AddSingleton(options);
builder.Services.AddSingleton(securityStore);
builder.Services.AddSingleton(security);
builder.Services.AddSingleton<ISourcePolicy>(new DefaultSourcePolicy(security));
builder.Services.AddSingleton(new ConfirmationService());
builder.Services.AddSingleton<IAuditLog>(new JsonlAuditLog(Path.Combine(options.DataDirectory, "logs", "audit.jsonl")));
builder.Services.AddSingleton<ActionEngine>();
builder.Services.AddSingleton<IPluginStateStore>(new FilePluginStateStore(Path.Combine(options.DataDirectory, "plugins")));
builder.Services.AddSingleton(sp =>
{
    var pm = new PluginManager(sp.GetRequiredService<ActionEngine>(), sp.GetRequiredService<IPluginStateStore>(), sp.GetRequiredService<ILogger<PluginManager>>());
    foreach (var plugin in builtins) pm.AddBuiltIn(plugin);
    pm.Initialize();
    return pm;
});
builder.Services.AddSingleton(new AutoCommitter(builtins.OfType<GitPlugin>().Single()));
builder.Services.AddSingleton(new DeviceRegistry(options.DataDirectory));
builder.Services.AddSingleton(sp => new AgentRuntime(options, AgentRuntime.LoadOrCreateAgentId(options.DataDirectory), fingerprint));
builder.Services.AddSingleton(platform.Hardware);
builder.Services.AddSingleton(platform.SystemInfo);
builder.Services.AddSingleton(platform.NowPlaying);
builder.Services.AddSingleton(platform.Mixer);

// JARVIS: LLM (FreeLLMAPI or any OpenAI-compatible endpoint) + the Action Engine as its tool runner.
var jarvisSettings = new PcControlCenter.Agent.Services.JarvisSettingsStore(options.DataDirectory);
builder.Services.AddSingleton(jarvisSettings);
builder.Services.AddSingleton(new PcControlCenter.Core.Jarvis.JarvisMemory(Path.Combine(options.DataDirectory, "jarvis", "memory.json")));
builder.Services.AddSingleton<PcControlCenter.Agent.Services.JarvisConfirmations>();
var llmClient = new PcControlCenter.Core.Jarvis.OpenAiCompatibleClient(jarvisSettings.Llm);
builder.Services.AddSingleton(llmClient);
builder.Services.AddSingleton<PcControlCenter.Core.Jarvis.ILlmClient>(llmClient);
// JARVIS diagnostics: real pipeline timings, trace of tool calls, voice status (shared by text and voice).
builder.Services.AddSingleton<PcControlCenter.Core.Jarvis.JarvisDiagnostics>();
builder.Services.AddSingleton(sp =>
{
    sp.GetRequiredService<PluginManager>(); // make sure every module's actions are registered before the tools are listed
    var o = jarvisSettings.Options;
    return new PcControlCenter.Core.Jarvis.JarvisAssistant(sp.GetRequiredService<ActionEngine>(), sp.GetRequiredService<PcControlCenter.Core.Jarvis.ILlmClient>(),
        sp.GetRequiredService<PcControlCenter.Core.Jarvis.JarvisMemory>(), sp.GetRequiredService<PcControlCenter.Agent.Services.JarvisConfirmations>(),
        () => options.AgentName, diagnostics: sp.GetRequiredService<PcControlCenter.Core.Jarvis.JarvisDiagnostics>())
    {
        UseLocalIntents = o.LocalIntents,
        SmartToolSelection = o.SmartToolSelection,
        FastModel = () => string.IsNullOrWhiteSpace(jarvisSettings.Options.FastModel) ? null : jarvisSettings.Options.FastModel.Trim(),
    };
});
builder.Services.AddSingleton<HardwareHub>();
builder.Services.AddSingleton<ProcessMetrics>();
#if WINDOWS_DESKTOP
builder.Services.AddSingleton<PcControlCenter.Agent.Desktop.Voice.Benchmarks.JarvisBenchmark>();
// Voice: wake word, local speech-to-text, progressive speech with barge-in, voice confirmations.
builder.Services.AddSingleton<PcControlCenter.Agent.Desktop.Voice.JarvisVoiceService>();
builder.Services.AddSingleton<PcControlCenter.Agent.Services.IJarvisVoice>(sp => sp.GetRequiredService<PcControlCenter.Agent.Desktop.Voice.JarvisVoiceService>());
builder.Services.AddHostedService(sp => sp.GetRequiredService<PcControlCenter.Agent.Desktop.Voice.JarvisVoiceService>());
#else
builder.Services.AddSingleton<PcControlCenter.Agent.Services.IJarvisVoice, PcControlCenter.Agent.Services.NoJarvisVoice>();
#endif
builder.Services.AddHostedService<AutoCommitService>();
builder.Services.AddHostedService<DiscoveryResponder>();
#if WINDOWS_DESKTOP
builder.Services.AddHostedService<PcControlCenter.Agent.Desktop.TrayIcon>();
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

// LAN only by default: requests from public addresses are refused unless explicitly allowed.
app.Use(async (ctx, next) =>
{
    var remote = ctx.Connection.RemoteIpAddress;
    if (!options.AllowRemoteNetworks && remote is not null && !DiscoveryResponder.IsPrivate(remote))
    {
        ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
        await ctx.Response.WriteAsJsonAsync(new { error = "Only local network clients are allowed (Agent:AllowRemoteNetworks=false)" });
        return;
    }
    await next();
});
app.UseRateLimiter();
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });
Endpoints.Map(app);
EventStream.Map(app);

var devices = app.Services.GetRequiredService<DeviceRegistry>();
void ShowCode(string code) => app.Logger.LogWarning(
    "PAIRING CODE: {Code}  (port {Port}, certificate {Fp})  QR/URI: {Uri}", code, options.Port, fingerprint?[..16] ?? "http",
    PairingUri.Build(PairingUri.LocalAddress(), options.Port, code, fingerprint));
devices.PairingCodeChanged += ShowCode;
ShowCode(devices.CurrentPairingCode());

app.Run();

public partial class Program;
