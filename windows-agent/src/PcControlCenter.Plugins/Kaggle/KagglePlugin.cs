using PcControlCenter.Core.Documents;
using PcControlCenter.Core.Kaggle;

namespace PcControlCenter.Plugins.Kaggle;

/// <summary>"Kaggle": heavy, non private jobs on the free GPU of the user's Kaggle account, asked every time.</summary>
public sealed class KagglePlugin(KaggleJobs jobs, DocumentService documents) : BuiltinPlugin
{
    public const string PluginId = "com.pcc.kaggle";
    /// <summary>Characters of a result Aurora reads back; the whole one is in the file.</summary>
    public const int ReadBack = 3000;
    public KaggleJobs Jobs => jobs;

    protected override string Id => PluginId;
    protected override string Name => "Kaggle";
    protected override string Description => "Runs heavy, non private jobs on the free GPU of your Kaggle account and saves the result on the PC.";
    protected override string Icon => "cloud";
    protected override string[] RequestedPermissions => new[] { P.KaggleRun };

    protected override IEnumerable<IActionHandler> Build()
    {
        // The text leaves the PC: asked every time.
        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "kaggle.run", Timeout = TimeSpan.FromMinutes(2), Title = "Send a job to Kaggle", Category = "kaggle", Risk = RiskLevel.Sensitive,
            Description = "Only when the user names Kaggle: sends a heavy, non private job to an open model on Kaggle's GPU. The result arrives minutes later. " +
                "file_id = a file found with the file search, whose text goes with the job.",
            RequiredPermissions = new[] { P.KaggleRun }, AiToolName = "run_on_kaggle",
            Parameters = new[]
            {
                Builtin.Str("task", "What to do, in the user's words with every detail", maxLength: 4000) with { Private = true },
                new ParameterSpec { Name = "file_id", Kind = ParameterKind.Integer, Min = 1, Description = "id of a file returned by search_files" },
            },
        }, async (ctx, ct) =>
        {
            try
            {
                string? text = null;
                if (ctx.GetInt("file_id") is int id)
                {
                    text = documents.Read(id)?.Text;
                    if (text is null) return ActionResult.Fail("Non riesco a leggere il testo di quel file");
                }
                var job = await jobs.StartAsync(ctx.RequireString("task"), text, ct);
                return ActionResult.Ok("Lavoro mandato a Kaggle. Ci vogliono diversi minuti: ti avviso quando il risultato è pronto.",
                    new JsonObject { ["job"] = job.Slug });
            }
            catch (InvalidOperationException e) { return ActionResult.Fail(e.Message); }
            catch (HttpRequestException) { return ActionResult.Fail("Kaggle non risponde: controlla la connessione e riprova"); }
        });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "kaggle.status", Title = "Kaggle jobs", Category = "kaggle", ReadOnly = true, Timeout = TimeSpan.FromMinutes(2),
            Description = "State of the jobs sent to Kaggle and the text of the latest result.",
            RequiredPermissions = new[] { P.KaggleRun }, AiToolName = "kaggle_jobs",
        }, async (_, ct) =>
        {
            await jobs.CheckAsync(ct);
            var all = jobs.All().Take(5).ToList();
            if (all.Count == 0) return ActionResult.Ok("Non ci sono lavori su Kaggle");
            var latest = all[0];
            var message = latest.Status switch
            {
                KaggleJob.Running => $"Il lavoro «{latest.Title}» è ancora in corso su Kaggle",
                KaggleJob.Failed => $"Il lavoro «{latest.Title}» non è riuscito: {latest.Error}",
                _ => $"Il lavoro «{latest.Title}» è pronto, nella cartella dei risultati di Kaggle",
            };
            var data = new JsonObject
            {
                ["jobs"] = new JsonArray(all.Select(j => (JsonNode)new JsonObject { ["title"] = j.Title, ["status"] = j.Status, ["file"] = j.ResultPath }).ToArray()),
            };
            if (latest is { Status: KaggleJob.Done, ResultPath: { } path } && File.Exists(path))
            {
                var result = await File.ReadAllTextAsync(path, ct);
                data["result"] = result.Length > ReadBack ? result[..ReadBack] + "…" : result;
            }
            return ActionResult.Ok(message, data);
        });
    }
}
