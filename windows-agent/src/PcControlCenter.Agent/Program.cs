using System.Text.Json.Serialization;
using PcControlCenter.Agent.Api;
using PcControlCenter.Agent.Services;
using PcControlCenter.Core.Actions;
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
var builtins = BuiltinPlugins.Create(platform);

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
builder.Services.AddHostedService<AutoCommitService>();

var app = builder.Build();
app.Services.GetRequiredService<PluginManager>(); // load plugins at startup
Endpoints.Map(app);

var devices = app.Services.GetRequiredService<DeviceRegistry>();
void ShowCode(string code) => app.Logger.LogWarning(
    "PAIRING CODE: {Code}  (port {Port}, certificate {Fp})", code, options.Port, fingerprint?[..16] ?? "http");
devices.PairingCodeChanged += ShowCode;
ShowCode(devices.CurrentPairingCode());

app.Run();

public partial class Program;
