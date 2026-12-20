using PcControlCenter.Core.Documents;
using PcControlCenter.Core.Platform;
using PcControlCenter.Plugins.Documents;

namespace PcControlCenter.Agent.Api;

/// <summary>
/// The local model for documents (Ollama on this PC): state, choice of model, download, and the download page of Ollama
/// opened on the PC. Analysing and creating documents are the actions <c>documents.*</c>.
/// </summary>
public static class DocumentEndpoints
{
    public sealed record ModelRequest(string? OllamaUrl, string? LocalModel);

    /// <summary>Small models that fit a 6 GB graphics card, offered in the app.</summary>
    public static readonly object[] Suggested =
    {
        new { name = "gemma3:4b", label = "Gemma 3 4B", size = "3,3 GB", note = "consigliato: buon italiano, sta in 6 GB di VRAM" },
        new { name = "qwen3:4b", label = "Qwen 3 4B", size = "2,6 GB", note = "veloce, buono per dati e scadenze" },
        new { name = "gemma3:1b", label = "Gemma 3 1B", size = "0,8 GB", note = "leggerissimo, riassunti più semplici" },
    };

    public static void Map(RouteGroupBuilder secured)
    {
        secured.MapGet("/documents/model", async (DocumentsPlugin docs, CancellationToken ct) => Results.Ok(await State(docs, ct)));

        secured.MapPut("/documents/model", async (ModelRequest body, DocumentsPlugin docs, CancellationToken ct) =>
        {
            if (docs.Settings is null) return Results.NotFound();
            try
            {
                var current = docs.Settings.Current;
                docs.Settings.Save(current with { OllamaUrl = body.OllamaUrl ?? current.OllamaUrl, LocalModel = body.LocalModel ?? current.LocalModel });
                return Results.Ok(await State(docs, ct));
            }
            catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
        });

        // model=embedding downloads the model for search by meaning (EmbeddingGemma) instead of the documents one.
        secured.MapPost("/documents/model/pull", async (string? model, DocumentsPlugin docs, CancellationToken ct) =>
        {
            docs.Local.StartPull(model == "embedding" ? docs.Local.EmbeddingModel : null);
            return Results.Ok(await State(docs, ct));
        });

        secured.MapPost("/documents/model/install", (IShellOpener shell) =>
        {
            shell.Open("https://ollama.com/download");
            return Results.Ok(new { opened = true });
        });
    }

    private static async Task<object> State(DocumentsPlugin docs, CancellationToken ct)
    {
        var s = await docs.Local.StatusAsync(ct);
        return new
        {
            state = s.State switch { LocalModelState.Ready => "ready", LocalModelState.ModelMissing => "modelMissing", _ => "notInstalled" },
            model = s.Model, installed = s.Installed, pulling = s.Pulling, pullPercent = s.PullPercent, pullError = s.PullError,
            ollamaUrl = docs.Settings?.Current.OllamaUrl ?? DocumentSettings.DefaultUrl, suggested = Suggested,
            embeddingModel = docs.Local.EmbeddingModel, embeddingReady = s.State != LocalModelState.NotInstalled && s.Installed.Any(n => OllamaTextModel.Same(n, docs.Local.EmbeddingModel)),
        };
    }
}
