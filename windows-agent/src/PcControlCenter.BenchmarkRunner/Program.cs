using System.Text.Json;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Ai;
using PcControlCenter.Core.Jarvis;
using PcControlCenter.Core.Plugins;
using PcControlCenter.Core.Security;
using PcControlCenter.Platform.Windows;
using PcControlCenter.Plugins;

// Compares LLMs on the requests JARVIS must handle, with JARVIS's real tool schema (no action is executed: only the
// model's tool choice and arguments are scored). Every number comes from a real request to the endpoint.
//
//   dotnet run --project src/PcControlCenter.BenchmarkRunner -- --models "qwen3.5:4b,qwen3:8b,auto" [--url http://localhost:3001/v1] [--key KEY] [--out report.json]
//
// The same suite is available inside the agent: POST /api/v1/jarvis/eval {"models":[...]}.

string Arg(string name, string fallback) => args.SkipWhile(a => a != name).Skip(1).FirstOrDefault() ?? fallback;
var url = Arg("--url", "http://localhost:3001/v1");
var key = Arg("--key", Environment.GetEnvironmentVariable("FREELLMAPI_KEY") ?? "");
var models = Arg("--models", "auto").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
var output = Arg("--out", $"jarvis-model-eval-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.json");

var dataDir = Directory.CreateTempSubdirectory("pcc-eval-").FullName;
var engine = new ActionEngine(new DefaultSourcePolicy(new SecurityOptions()), new ConfirmationService(), new InMemoryAuditLog());
var plugins = new PluginManager(engine, new InMemoryPluginStateStore(), platform: "windows");
foreach (var p in BuiltinPlugins.Create(PlatformFactory.Create(), dataDir)) plugins.AddBuiltIn(p);
plugins.Initialize();
var tools = ToolCatalog.Build(engine.GetDescriptors());
var client = new OpenAiCompatibleClient(() => new LlmSettings(url, string.IsNullOrEmpty(key) ? null : key, models[0], Array.Empty<string>(), TimeSpan.FromSeconds(90)));

int SchemaBytes(IEnumerable<AiToolDefinition> t) => t.Sum(x => x.Name.Length + x.Description.Length + x.InputSchema.ToJsonString().Length + 60);
var selectedSizes = ModelEvaluator.Cases.Select(c => ToolSelector.Select(tools, c.Request, Array.Empty<string>())).ToList();
Console.WriteLine($"Tool schema sent to the model: all {tools.Count} tools = {SchemaBytes(tools) / 1024.0:0.0} kB; " +
                  $"with smart selection avg {selectedSizes.Average(s => s.Count):0} tools = {selectedSizes.Average(s => SchemaBytes(s)) / 1024.0:0.0} kB");
var sw = System.Diagnostics.Stopwatch.StartNew();
var routed = 0;
for (var i = 0; i < 1000; i++) foreach (var c in ModelEvaluator.Cases) if (IntentRouter.Route(c.Request) is not null && i == 0) routed++;
var perRoute = sw.Elapsed.TotalMilliseconds / (1000.0 * ModelEvaluator.Cases.Count);
var composer = new ResponseComposer();
sw.Restart();
for (var i = 0; i < 10000; i++) composer.Say(Situation.AppOpened, Slots.Of(("app", "Chrome")));
Console.WriteLine($"Local understanding: {routed}/{ModelEvaluator.Cases.Count} eval requests resolved without the AI, {perRoute:0.000} ms per request; " +
                  $"varied local reply {sw.Elapsed.TotalMilliseconds / 10000:0.000} ms");
Console.WriteLine($"Endpoint {url} · {tools.Count} tools · {ModelEvaluator.Cases.Count} cases · models: {string.Join(", ", models)}\n");
var reports = new List<ModelReport>();
foreach (var model in models)
{
    Console.Write($"{model,-28} ");
    var report = await ModelEvaluator.RunAsync(client, model, tools);
    reports.Add(report);
    Console.WriteLine($"score {report.Score,5}%  tool {report.ToolCorrect}/{report.Cases}  args {report.ArgsCorrect}/{report.Cases}  json {report.ValidJson}/{report.Cases}  avg {report.AvgLatencyMs} ms  p90 {report.P90LatencyMs} ms");
    foreach (var r in report.Results.Where(r => !r.ArgsCorrect))
        Console.WriteLine($"    ✗ {r.Request} → {r.Tool ?? "(no tool)"} {r.Arguments} {r.Error}");
}
File.WriteAllText(output, JsonSerializer.Serialize(reports, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"\nReport: {Path.GetFullPath(output)}");
try { Directory.Delete(dataDir, true); } catch (IOException) { }
