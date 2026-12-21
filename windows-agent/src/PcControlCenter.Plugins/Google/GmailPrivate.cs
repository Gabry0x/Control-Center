using System.Globalization;
using System.Text;
using PcControlCenter.Core.Documents;

namespace PcControlCenter.Plugins.Google;

/// <summary>
/// Emails read by the model on this PC (Gemma or Qwen4): their text goes from Gmail to the PC and to the user, never to
/// Aurora's online model, which only learns how many were read. Nothing is put in the shared context of recent emails,
/// because that is described to the online model.
/// </summary>
public sealed class GmailPrivate(GoogleApi api, GoogleContext context, GmailTools gmail, OllamaTextModel local, DocumentService docs)
{
    private const int MaxEmails = 15;
    private const int MaxEmailChars = 8000;

    public IActionHandler Handler() => new DelegateActionHandler(new ActionTypeDescriptor
    {
        Type = "gmail.summarize_private", Title = "Summarize emails on the PC", Category = GooglePlugin.GmailCategory, AiToolName = "summarize_emails_privately",
        ReadOnly = true, Timeout = TimeSpan.FromMinutes(15), RequiredPermissions = new[] { P.GoogleMailRead },
        Description = "Reads emails with the model on the user's PC and shows the user a summary, or the answer to a question; you never see the emails. " +
                      "Use it when the user wants it private, local, offline or not sent online. Give query (Gmail syntax: is:unread, from:nome, newer_than:1d…) for a group, " +
                      "or id/n for one conversation; with nothing: the selected email, else the unread ones.",
        Parameters = new[]
        {
            new ParameterSpec { Name = "query", Kind = ParameterKind.String, MaxLength = 300, Description = "Gmail search query" },
            new ParameterSpec { Name = "max", Kind = ParameterKind.Integer, Min = 1, Max = MaxEmails, Default = 8, Description = "how many (default 8)" },
            GmailTools.IdParam("message"), GmailTools.NParam(),
            new ParameterSpec { Name = "question", Kind = ParameterKind.String, MaxLength = 500, Private = true, Description = "a question to answer from the emails, instead of a summary" },
        },
    }, (ctx, ct) => GmailTools.Guard(ct, async () =>
    {
        if (!await local.IsReadyAsync(ct))
            return ActionResult.Fail($"Il modello locale non è pronto ({local.Name}): si sceglie in Aurora OS → Documenti. Nessuna email è stata letta");
        var mails = await ReadAsync(ctx.GetString("query")?.Trim(), ctx.GetInt("max") ?? 8, ctx.GetString("id")?.Trim(), ctx.GetInt("n"), ct);
        if (mails.Count == 0) return ActionResult.Ok("Nessuna email trovata", new JsonObject { ["emails"] = 0 });
        var text = new StringBuilder();
        foreach (var m in mails)
            text.Append(CultureInfo.InvariantCulture, $"--- Email del {gmail.Local(m.Date)}\nDa: {GmailMessage.NameOf(m.From)}\nOggetto: {m.Subject}\n")
                .Append(m.Attachments.Count == 0 ? "" : $"Allegati: {string.Join(", ", m.Attachments.Select(a => a.Name))}\n")
                .Append('\n').Append(GmailMessage.Cut(GmailMessage.WithoutQuotes(m.Body), MaxEmailChars)).Append("\n\n");
        var doc = new DocumentText(0, mails.Count == 1 ? "Email" : $"{mails.Count} email", "Gmail", text.ToString(), 1);
        try
        {
            var answer = ctx.GetString("question") is { Length: > 0 } q ? await docs.AskAsync(doc, q, local, ct) : await docs.SummarizeEmailsAsync(doc, local, ct);
            return ActionResult.Ok($"{mails.Count} email lette sul PC ({local.Name})", new JsonObject { ["emails"] = mails.Count, ["model"] = local.Name, ["local"] = true, ["userOnly"] = answer });
        }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException or TaskCanceledException) { return ActionResult.Fail(local.Explain(e)); }
    }));

    private async Task<List<GmailMessage>> ReadAsync(string? query, int max, string? id, int? n, CancellationToken ct)
    {
        max = Math.Clamp(max, 1, MaxEmails);
        if (string.IsNullOrEmpty(query))
        {
            var one = string.IsNullOrEmpty(id) && n is null ? context.CurrentMail?.Id : context.ResolveMail(id, n);
            if (one is not null)
            {
                var mail = await gmail.FullAsync(one, ct);
                var thread = await api.GetAsync($"{api.Account.GmailBase}/gmail/v1/users/me/threads/{Uri.EscapeDataString(mail.ThreadId)}?format=full", ct);
                var all = (thread["messages"] as JsonArray ?? new JsonArray()).Where(m => m is not null).Select(m => GmailMessage.Parse(m!)).ToList();
                return all.Count == 0 ? new List<GmailMessage> { mail } : all.TakeLast(MaxEmails).ToList();
            }
            query = "in:inbox is:unread";
        }
        var found = await gmail.SearchAsync(query, max, ct);
        return (await Task.WhenAll(found.Select(m => gmail.FullAsync(m.Id, ct)))).ToList();
    }
}
