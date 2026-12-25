using Microsoft.AspNetCore.Mvc;
using PcControlCenter.Core.Documents;
using PcControlCenter.Core.Plugins;
using PcControlCenter.Core.Security;
using PcControlCenter.Core.Platform;
using PcControlCenter.Plugins.Documents;

namespace PcControlCenter.Agent.Api;

/// <summary>
/// The local model for documents (Ollama or Strata on this PC): state, choice of model, download, and the page of the
/// program that is missing opened on the PC. Analysing and creating documents are the actions <c>documents.*</c>.
/// </summary>
public static class DocumentEndpoints
{
    public sealed record ModelRequest(string? OllamaUrl, string? LocalModel);
    public sealed record UploadRequest(string? Name, string? File, string? Place);

    /// <summary>Models that run on a PC with a 6 GB graphics card, offered in the app.</summary>
    public static readonly object[] Suggested =
    {
        new { name = "gemma3:4b", label = "Gemma 3 4B", size = "3,3 GB", note = "consigliato: buon italiano, sta in 6 GB di VRAM" },
        new { name = "qwen3:4b", label = "Qwen 3 4B", size = "2,6 GB", note = "veloce, buono per dati e scadenze" },
        new { name = "gemma3:1b", label = "Gemma 3 1B", size = "0,8 GB", note = "leggerissimo, riassunti più semplici" },
        new { name = StrataEngine.Model, label = StrataEngine.Label, size = "con Strata", note = "il più bravo, ma più lento: occupa scheda video e RAM solo mentre lavora" },
    };

    public static void Map(RouteGroupBuilder secured)
    {
        secured.MapGet("/documents/uploads", (DocumentsPlugin docs) => Results.Ok(docs.Service.RecentUploads()));

        // A file from the phone or tablet, saved on this PC in an authorised folder. Never sent anywhere else.
        secured.MapPost("/documents/upload", (UploadRequest body, DocumentsPlugin docs, PluginManager plugins) =>
        {
            var plugin = plugins.Get(DocumentsPlugin.PluginId);
            if (!plugin.Enabled || !plugin.GrantedPermissions.Contains(Permissions.DocumentsCreate))
                return Results.Json(new { error = "Sul PC il modulo Documenti è spento o non può creare file" }, statusCode: 403);
            var data = body.File ?? "";
            if (data.Length > DocumentService.MaxUploadBytes * 4L / 3 + 4) return Results.BadRequest(new { error = "Il file è troppo grande (massimo 20 MB)" });
            try { return Results.Ok(docs.Service.Upload(body.Name ?? "", Convert.FromBase64String(data), body.Place ?? "")); }
            catch (FormatException) { return Results.BadRequest(new { error = "File non valido" }); }
            catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return Results.Json(new { error = "Non riesco a salvare il file sul PC" }, statusCode: 503);
            }
        }).WithMetadata(new RequestSizeLimitAttribute(DocumentService.MaxUploadBytes * 4L / 3 + 64 * 1024));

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

        secured.MapPost("/documents/model/install", (IShellOpener shell, DocumentsPlugin docs) =>
        {
            shell.Open(docs.Local.UsesStrata ? "https://github.com/Niko1221/Strata" : "https://ollama.com/download");
            return Results.Ok(new { opened = true });
        });
    }

    /// <summary>Strata's own installer for its command line (no administrator rights), which Aurora needs to start it.</summary>
    public const string StrataInstall = "irm -TimeoutSec 120 https://github.com/Niko1221/Strata/releases/latest/download/install.ps1 | iex";

    private static async Task<object> State(DocumentsPlugin docs, CancellationToken ct)
    {
        var ollama = await docs.Local.StatusAsync(ct);
        // The app asks again while Strata is still being asked.
        var s = docs.Local.UsesStrata ? await docs.Local.DocumentsStatusAsync(TimeSpan.FromSeconds(4), ct) : ollama;
        return new
        {
            state = s.State switch { LocalModelState.Ready => "ready", LocalModelState.ModelMissing => "modelMissing", LocalModelState.Checking => "checking", _ => "notInstalled" },
            model = s.Model, installed = ollama.Installed, pulling = s.Pulling, pullPercent = s.PullPercent, pullError = s.PullError,
            ollamaUrl = docs.Settings?.Current.OllamaUrl ?? DocumentSettings.DefaultUrl, suggested = Suggested,
            engine = docs.Local.UsesStrata ? "strata" : "ollama", detail = s.Detail, installCommand = docs.Local.UsesStrata ? StrataInstall : null,
            embeddingModel = docs.Local.EmbeddingModel, embeddingReady = ollama.State != LocalModelState.NotInstalled && ollama.Installed.Any(n => OllamaTextModel.Same(n, docs.Local.EmbeddingModel)),
        };
    }
}
