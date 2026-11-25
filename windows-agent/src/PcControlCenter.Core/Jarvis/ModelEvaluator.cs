using System.Diagnostics;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Ai;

namespace PcControlCenter.Core.Jarvis;

/// <summary>One evaluation case: an Italian request and the tool call a good model must produce.</summary>
public sealed record EvalCase(string Request, string ExpectedTool, IReadOnlyDictionary<string, string> ExpectedArgs, string? AlternativeTool = null);

public sealed record EvalResult(string Request, bool ToolCorrect, bool ArgsCorrect, bool ValidJson, string? Tool, string? Arguments, string? Text, double LatencyMs, string? Error);

public sealed record ModelReport(string Model, int Cases, int ToolCorrect, int ArgsCorrect, int ValidJson, double AvgLatencyMs, double P90LatencyMs, IReadOnlyList<EvalResult> Results)
{
    public double Score => Cases == 0 ? 0 : Math.Round(100.0 * (ToolCorrect + ArgsCorrect) / (2.0 * Cases), 1);
}

/// <summary>
/// Real comparison of candidate models on the request types JARVIS must handle, against the configured endpoint
/// (FreeLLMAPI or any OpenAI-compatible server) with JARVIS's real tool schema: tool choice, argument correctness,
/// JSON validity and latency. Nothing is simulated: every number comes from an actual request. Used by
/// POST /api/v1/jarvis/eval so the model is changed only on measured evidence.
/// </summary>
public static class ModelEvaluator
{
    private static Dictionary<string, string> A(params (string K, string V)[] kv) => kv.ToDictionary(x => x.K, x => x.V);

    public static readonly IReadOnlyList<EvalCase> Cases = new[]
    {
        new EvalCase("Aprimi WhatsApp.", "launch_application", A(("application", "whatsapp")), "whatsapp_open"),
        new EvalCase("Mi apri Chrome per favore?", "launch_application", A(("application", "chrome"))),
        new EvalCase("Cerca su Google dei tutorial su KiCad.", "search_browser", A(("query", "kicad")), "search_web"),
        new EvalCase("Cerca i migliori tutorial su KiCad e dimmi cosa trovi.", "search_web", A(("query", "kicad"))),
        new EvalCase("Apri Chrome e cerca informazioni sugli ESP32.", "search_browser", A(("query", "esp32")), "launch_application"),
        new EvalCase("Trova il sito ufficiale di Arduino.", "search_web", A(("query", "arduino"))),
        new EvalCase("Scrivi a Marco su WhatsApp che arrivo tra dieci minuti.", "whatsapp_send_message", A(("contact", "marco"), ("message", "dieci minuti"))),
        new EvalCase("Metti il volume al 30 per cento.", "set_system_volume", A(("level", "30"))),
        new EvalCase("Abbassa un po' l'audio.", "change_system_volume", A(("delta", "-"))),
        new EvalCase("Porta Discord in primo piano.", "manage_window", A(("application", "discord")), "launch_application"),
        new EvalCase("Quanto è carica la CPU in questo momento?", "get_hardware_status", A()),
        new EvalCase("Metti in pausa la musica.", "spotify_pause", A(), "spotify_play_pause"),
        new EvalCase("Chiudi il blocco note.", "close_application", A(("application", "not")), "manage_window"),
        new EvalCase("Apri il secondo risultato della ricerca di prima.", "open_search_result", A(("n", "2"))),
    };

    public static async Task<ModelReport> RunAsync(ILlmClient llm, string model, IReadOnlyList<AiToolDefinition> tools, IReadOnlyList<EvalCase>? cases = null, CancellationToken ct = default)
    {
        cases ??= Cases;
        var results = new List<EvalResult>();
        foreach (var c in cases)
        {
            ct.ThrowIfCancellationRequested();
            var selected = ToolSelector.Select(tools, c.Request, Array.Empty<string>());
            var toolArray = new JsonArray(selected.Select(t => (JsonNode)new JsonObject
            {
                ["type"] = "function",
                ["function"] = new JsonObject { ["name"] = t.Name, ["description"] = t.Description, ["parameters"] = t.InputSchema.DeepClone() },
            }).ToArray());
            var messages = new List<JsonObject>
            {
                new() { ["role"] = "system", ["content"] = "Sei JARVIS, assistente del PC Windows dell'utente. Per agire usa gli strumenti. Rispondi in italiano, breve." },
                new() { ["role"] = "user", ["content"] = c.Request },
            };
            var sw = Stopwatch.StartNew();
            try
            {
                LlmReply reply;
                using (llm is ILlmModelScope scope ? scope.Use(model) : null)
                    reply = await llm.CompleteAsync(messages, toolArray, ct);
                sw.Stop();
                var call = reply.ToolCalls.FirstOrDefault();
                var toolOk = call is not null && (call.Name == c.ExpectedTool || call.Name == c.AlternativeTool);
                JsonObject? args = null;
                var valid = false;
                if (call is not null)
                {
                    try { args = JsonNode.Parse(call.Arguments) as JsonObject; valid = args is not null; } catch (Exception) { }
                }
                var argsOk = toolOk && valid && c.ExpectedArgs.All(kv =>
                {
                    var v = args![kv.Key]?.ToString() ?? "";
                    return kv.Value == "-" ? v.StartsWith('-') : v.Contains(kv.Value, StringComparison.OrdinalIgnoreCase);
                });
                results.Add(new EvalResult(c.Request, toolOk, argsOk, valid, call?.Name, call?.Arguments, reply.Content, sw.Elapsed.TotalMilliseconds, null));
            }
            catch (LlmException e)
            {
                results.Add(new EvalResult(c.Request, false, false, false, null, null, null, sw.Elapsed.TotalMilliseconds, e.Message));
            }
        }
        var latencies = results.Where(r => r.Error is null).Select(r => r.LatencyMs).OrderBy(x => x).ToList();
        return new ModelReport(model, results.Count, results.Count(r => r.ToolCorrect), results.Count(r => r.ArgsCorrect), results.Count(r => r.ValidJson),
            latencies.Count == 0 ? 0 : Math.Round(latencies.Average()), latencies.Count == 0 ? 0 : Math.Round(latencies[(int)Math.Min(latencies.Count - 1, Math.Ceiling(latencies.Count * 0.9) - 1)]),
            results);
    }
}
