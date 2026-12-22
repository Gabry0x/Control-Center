using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Plugins.Google;

/// <summary>
/// Gmail Tools that change the mailbox: drafts, replies, forwards, sending, archiving, labels, trash.
/// Sending and deleting are never done by the AI directly: the tool prepares them in <see cref="PendingActions"/> and
/// they run only after the user's own "sì" (or when the user starts the action from the app, not the AI).
/// </summary>
public sealed class GmailWriteTools(GoogleApi api, GoogleContext context, GmailTools reader, PendingActions pending)
{
    private GoogleAccount Account => api.Account;
    private string Users => Account.GmailBase + "/gmail/v1/users/me";

    public IEnumerable<IActionHandler> Handlers()
    {
        yield return Compose();
        yield return SendDraft();
        yield return Modify();
        yield return Labels();
    }

    private static ActionTypeDescriptor Tool(string type, string title, string tool, string description, params ParameterSpec[] parameters) => new()
    {
        Type = type, Title = title, Category = GooglePlugin.GmailCategory, AiToolName = tool, Description = description,
        RequiredPermissions = new[] { P.GoogleMailWrite }, Parameters = parameters,
    };

    /// <summary>The AI prepares, the user confirms; actions started by the user from the app run at once.</summary>
    internal static bool NeedsConfirmation(ActionExecutionContext ctx) => ctx.Source == ActionSource.Ai && !ctx.Confirmed;

    internal static ActionResult Staged(PendingAction p, string ask, JsonObject preview)
    {
        preview["awaiting_confirmation"] = true;
        return ActionResult.Ok($"NOT DONE YET: prepared and waiting for the user's confirmation. Tell the user briefly what you prepared and ask: \"{ask}\". " +
                               "The system runs it only if the user answers yes; never say it is done.", preview);
    }

    // ------------------------------------------------------------------ compose / reply / forward

    private static readonly Regex Address = new(@"^[^@\s<>,;""]+@[^@\s<>,;""]+\.[^@\s<>,;""]+$", RegexOptions.CultureInvariant);

    private IActionHandler Compose() => new DelegateActionHandler(Tool("gmail.compose", "Write email", "gmail_compose",
        "Writes an email as a Gmail draft: a new email, a reply (to the selected email by default), reply to all, or a forward. " +
        "With send=true it is prepared for sending and the user is asked to confirm. To change a prepared draft call it again with draft_id. " +
        "Recipients must be email addresses: find them in the emails (gmail_search_emails from:name) if you only have a name. " +
        "Write the body in the user's language, as the user would, short and natural, signed with their name only if known.",
        new ParameterSpec { Name = "mode", Kind = ParameterKind.Enum, EnumValues = new[] { "new", "reply", "reply_all", "forward" }, Default = "new" },
        new ParameterSpec { Name = "to", Kind = ParameterKind.StringList, Description = "email addresses (reply: default the sender)" },
        new ParameterSpec { Name = "cc", Kind = ParameterKind.StringList },
        new ParameterSpec { Name = "subject", Kind = ParameterKind.String, MaxLength = 250, Description = "reply/forward: default Re:/Fwd: + original" },
        new ParameterSpec { Name = "body", Kind = ParameterKind.String, MaxLength = 20000, Description = "text of the email (plain text)", Private = true },
        GmailTools.IdParam("message to reply to or forward"), GmailTools.NParam(),
        new ParameterSpec { Name = "draft_id", Kind = ParameterKind.String, MaxLength = 200, Description = "draft to change instead of creating a new one" },
        new ParameterSpec { Name = "send", Kind = ParameterKind.Boolean, Description = "prepare it for sending (asks the user to confirm)" }),
        (ctx, ct) => GmailTools.Guard(ct, async () =>
        {
            var mode = ctx.GetString("mode") ?? "new";
            var to = ctx.GetStringList("to").Select(a => a.Trim()).ToList();
            var cc = ctx.GetStringList("cc").Select(a => a.Trim()).ToList();
            var body = ctx.GetString("body") ?? "";
            var subject = ctx.GetString("subject")?.Trim();
            string? threadId = null, inReplyTo = null, references = null;
            var forwarded = new List<(GmailAttachment Att, byte[] Data)>();

            if (mode != "new")
            {
                var id = context.ResolveMail(ctx.GetString("id"), ctx.GetInt("n"));
                if (id is null) return ActionResult.Fail("Which email? Read or search it first, then reply or forward");
                var original = await reader.FullAsync(id, ct);
                if (mode == "forward")
                {
                    subject ??= Prefixed("Fwd: ", original.Subject);
                    body = body.TrimEnd() + "\n\n---------- Messaggio inoltrato ----------\n" +
                           $"Da: {original.From}\nData: {reader.Local(original.Date)}\nOggetto: {original.Subject}\nA: {original.To}\n\n{original.Body}";
                    foreach (var a in original.Attachments.Take(10))
                    {
                        var raw = await api.GetAsync($"{Users}/messages/{Uri.EscapeDataString(original.Id)}/attachments/{Uri.EscapeDataString(a.AttachmentId)}", ct);
                        forwarded.Add((a, GmailMessage.DecodeBytes(raw["data"]?.ToString() ?? "")));
                    }
                }
                else
                {
                    threadId = original.ThreadId;
                    inReplyTo = original.MessageIdHeader;
                    references = string.Join(' ', new[] { original.References, original.MessageIdHeader }.Where(x => !string.IsNullOrEmpty(x)));
                    subject ??= Prefixed("Re: ", original.Subject);
                    if (to.Count == 0) to.Add(original.From);
                    if (mode == "reply_all")
                    {
                        var me = Account.Email ?? "";
                        foreach (var a in Split(original.To).Concat(Split(original.Cc)))
                            if (!GmailMessage.AddressOf(a).Equals(me, StringComparison.OrdinalIgnoreCase) && !to.Concat(cc).Any(x => GmailMessage.AddressOf(x).Equals(GmailMessage.AddressOf(a), StringComparison.OrdinalIgnoreCase)))
                                cc.Add(a);
                    }
                }
                context.SelectMail(reader.Ref(original));
            }
            var bad = to.Concat(cc).Where(a => !Address.IsMatch(GmailMessage.AddressOf(a))).ToList();
            if (bad.Count > 0) return ActionResult.Fail($"Not an email address: {string.Join(", ", bad)}. Find the address in the emails (gmail_search_emails from:{GmailMessage.NameOf(bad[0])}) or ask the user");
            if (to.Count == 0 && ctx.GetBool("send")) return ActionResult.Fail("No recipient: ask the user who to send it to");
            if (string.IsNullOrWhiteSpace(body) && mode != "forward") return ActionResult.Fail("The email has no text: ask the user what to write");
            subject ??= "";

            var mime = Mime(Account.Email, to, cc, subject, body, inReplyTo, references, forwarded);
            var message = new JsonObject { ["raw"] = OAuthLoopback.Base64Url(mime) };
            if (threadId is not null) message["threadId"] = threadId;
            var draftId = ctx.GetString("draft_id")?.Trim();
            var saved = string.IsNullOrEmpty(draftId)
                ? await api.PostAsync($"{Users}/drafts", new JsonObject { ["message"] = message }, ct)
                : await api.SendJsonAsync(HttpMethod.Put, $"{Users}/drafts/{Uri.EscapeDataString(draftId)}", new JsonObject { ["id"] = draftId, ["message"] = message }, ct);
            draftId = saved["id"]?.ToString() ?? draftId ?? "";
            context.SetDraft(draftId, subject, to.FirstOrDefault() ?? "");
            var who = to.Count == 0 ? "(nessun destinatario)" : string.Join(", ", to.Select(GmailMessage.NameOf));
            var preview = new JsonObject
            {
                ["draft_id"] = draftId, ["to"] = new JsonArray(to.Select(t => (JsonNode)t).ToArray()), ["cc"] = new JsonArray(cc.Select(t => (JsonNode)t).ToArray()),
                ["subject"] = subject, ["body"] = GmailMessage.Cut(body, 1500), ["attachments"] = new JsonArray(forwarded.Select(f => (JsonNode)f.Att.Name).ToArray()),
            };
            if (!ctx.GetBool("send"))
                return ActionResult.Ok($"Draft saved in Gmail (to {who}, subject «{subject}»). It is NOT sent.", preview);
            if (!NeedsConfirmation(ctx)) return await SendDraftNowAsync(draftId, who, subject, ct);
            var p = pending.Stage("gmail_send", $"Inviare l'email a {who} con oggetto «{GoogleContext.Clean(subject, 80)}».",
                c => SendDraftNowAsync(draftId, who, subject, c), "Va bene, non la invio: resta tra le bozze di Gmail.");
            return Staged(p, $"Vuoi che la invii a {who}?", preview);
        }));

    private static IEnumerable<string> Split(string addresses) =>
        Regex.Split(addresses, @",(?=(?:[^""]*""[^""]*"")*[^""]*$)").Select(a => a.Trim()).Where(a => a.Length > 0);

    private static string Prefixed(string prefix, string subject) =>
        subject.StartsWith(prefix.Trim(), StringComparison.OrdinalIgnoreCase) || subject.StartsWith(prefix.Trim().Replace("Fwd", "Fw"), StringComparison.OrdinalIgnoreCase)
            ? subject : prefix + subject;

    private async Task<ActionResult> SendDraftNowAsync(string draftId, string who, string subject, CancellationToken ct)
    {
        var sent = await api.PostAsync($"{Users}/drafts/send", new JsonObject { ["id"] = draftId }, ct);
        context.ClearDraft(draftId);
        context.Done($"email inviata a {who} («{GoogleContext.Clean(subject, 60)}»)");
        return ActionResult.Ok($"Email inviata a {who}.", new JsonObject { ["id"] = sent["id"]?.ToString(), ["threadId"] = sent["threadId"]?.ToString() });
    }

    /// <summary>RFC 2822 message, UTF-8 everywhere (headers encoded words, body base64), attachments as multipart/mixed.</summary>
    public static byte[] Mime(string? from, IReadOnlyList<string> to, IReadOnlyList<string> cc, string subject, string body, string? inReplyTo, string? references,
        IReadOnlyList<(GmailAttachment Att, byte[] Data)>? attachments = null)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrEmpty(from)) sb.Append("From: ").Append(from).Append("\r\n");
        if (to.Count > 0) sb.Append("To: ").Append(string.Join(", ", to.Select(EncodeAddress))).Append("\r\n");
        if (cc.Count > 0) sb.Append("Cc: ").Append(string.Join(", ", cc.Select(EncodeAddress))).Append("\r\n");
        sb.Append("Subject: ").Append(EncodeWord(subject)).Append("\r\n");
        if (!string.IsNullOrEmpty(inReplyTo)) sb.Append("In-Reply-To: ").Append(inReplyTo).Append("\r\n");
        if (!string.IsNullOrEmpty(references)) sb.Append("References: ").Append(references).Append("\r\n");
        sb.Append("MIME-Version: 1.0\r\n");
        var text = "Content-Type: text/plain; charset=\"UTF-8\"\r\nContent-Transfer-Encoding: base64\r\n\r\n" + Wrap(Convert.ToBase64String(Encoding.UTF8.GetBytes(body.Replace("\r\n", "\n").Replace("\n", "\r\n")))) + "\r\n";
        if (attachments is not { Count: > 0 }) return Encoding.UTF8.GetBytes(sb + text);
        var boundary = "aurora_" + Guid.NewGuid().ToString("N");
        sb.Append($"Content-Type: multipart/mixed; boundary=\"{boundary}\"\r\n\r\n--{boundary}\r\n").Append(text);
        foreach (var (att, data) in attachments)
        {
            var name = EncodeWord(att.Name);
            sb.Append($"--{boundary}\r\nContent-Type: {(string.IsNullOrEmpty(att.MimeType) ? "application/octet-stream" : att.MimeType)}; name=\"{name}\"\r\n")
              .Append($"Content-Disposition: attachment; filename=\"{name}\"\r\nContent-Transfer-Encoding: base64\r\n\r\n")
              .Append(Wrap(Convert.ToBase64String(data))).Append("\r\n");
        }
        sb.Append($"--{boundary}--\r\n");
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    private static string Wrap(string base64) => Regex.Replace(base64, ".{76}", "$0\r\n");

    private static string EncodeWord(string text) =>
        text.All(c => c >= 32 && c < 127) ? text : "=?UTF-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(text)) + "?=";

    private static string EncodeAddress(string address)
    {
        var addr = GmailMessage.AddressOf(address);
        var name = GmailMessage.NameOf(address);
        return name == addr || name.Length == 0 ? addr : $"{EncodeWord(name.Replace("\"", ""))} <{addr}>";
    }

    // ------------------------------------------------------------------ send an existing draft

    private IActionHandler SendDraft() => new DelegateActionHandler(Tool("gmail.send_draft", "Send draft", "gmail_send_draft",
        "Prepares an existing Gmail draft for sending (the user is asked to confirm). Without draft_id the draft just written.",
        new ParameterSpec { Name = "draft_id", Kind = ParameterKind.String, MaxLength = 200 }),
        (ctx, ct) => GmailTools.Guard(ct, async () =>
        {
            var draftId = ctx.GetString("draft_id")?.Trim() is { Length: > 0 } d ? d : context.CurrentDraft?.Id;
            if (draftId is null) return ActionResult.Fail("No draft to send: write it first with gmail_compose");
            var draft = await api.GetAsync($"{Users}/drafts/{Uri.EscapeDataString(draftId)}?format=metadata", ct);
            var m = GmailMessage.Parse(draft["message"] ?? new JsonObject());
            var who = m.To.Length == 0 ? "" : string.Join(", ", Split(m.To).Select(GmailMessage.NameOf));
            if (who.Length == 0) return ActionResult.Fail("The draft has no recipient: add one with gmail_compose (draft_id)");
            if (!NeedsConfirmation(ctx)) return await SendDraftNowAsync(draftId, who, m.Subject, ct);
            var p = pending.Stage("gmail_send", $"Inviare la bozza a {who} con oggetto «{GoogleContext.Clean(m.Subject, 80)}».",
                c => SendDraftNowAsync(draftId, who, m.Subject, c), "Va bene, non la invio: resta tra le bozze.");
            return Staged(p, $"Vuoi che la invii a {who}?", new JsonObject { ["draft_id"] = draftId, ["to"] = m.To, ["subject"] = m.Subject });
        }));

    // ------------------------------------------------------------------ archive, read state, labels, trash

    public static readonly string[] ModifyActions =
        { "archive", "move_to_inbox", "mark_read", "mark_unread", "star", "unstar", "important", "not_important", "add_label", "remove_label", "trash", "untrash", "spam" };

    private IActionHandler Modify() => new DelegateActionHandler(Tool("gmail.modify", "Organise emails", "gmail_modify_emails",
        "Archives, marks read/unread, stars, labels, moves to trash or spam one or more emails. ids = several email ids; " +
        "otherwise id/n or the selected email. trash and spam ask the user to confirm (trash can be undone for 30 days).",
        new ParameterSpec { Name = "action", Kind = ParameterKind.Enum, Required = true, EnumValues = ModifyActions },
        new ParameterSpec { Name = "ids", Kind = ParameterKind.StringList, Description = "email ids" },
        GmailTools.IdParam("message"), GmailTools.NParam(),
        new ParameterSpec { Name = "label", Kind = ParameterKind.String, MaxLength = 100, Description = "label name for add_label/remove_label" }),
        (ctx, ct) => GmailTools.Guard(ct, async () =>
        {
            var ids = ctx.GetStringList("ids").ToList();
            if (ids.Count == 0 && context.ResolveMail(ctx.GetString("id"), ctx.GetInt("n")) is { } one) ids.Add(one);
            if (ids.Count == 0) return ActionResult.Fail("Which emails? Search them first");
            if (ids.Count > 50) return ActionResult.Fail("At most 50 emails at a time");
            var action = ctx.RequireString("action");
            var described = Describe(ids);
            if (action is "trash" or "spam" && NeedsConfirmation(ctx))
            {
                var what = action == "trash" ? "Spostare nel cestino" : "Segnare come spam";
                var p = pending.Stage("gmail_" + action, $"{what} {described}.", c => ModifyNowAsync(ids, action, null, c), "Va bene, le lascio dove sono.");
                return Staged(p, action == "trash" ? $"Vuoi che sposti nel cestino {described}?" : $"Vuoi che segni come spam {described}?",
                    new JsonObject { ["ids"] = new JsonArray(ids.Select(i => (JsonNode)i).ToArray()), ["action"] = action });
            }
            return await ModifyNowAsync(ids, action, ctx.GetString("label"), ct);
        }));

    private string Describe(IReadOnlyList<string> ids)
    {
        if (ids.Count > 1) return $"{ids.Count} email";
        var m = context.FindMail(ids[0]);
        return m is null ? "l'email" : $"l'email di {GoogleContext.Clean(m.From, 40)} «{GoogleContext.Clean(m.Subject, 60)}»";
    }

    private async Task<ActionResult> ModifyNowAsync(IReadOnlyList<string> ids, string action, string? label, CancellationToken ct)
    {
        var described = Describe(ids);
        if (action is "trash" or "untrash")
        {
            foreach (var id in ids) await api.PostAsync($"{Users}/messages/{Uri.EscapeDataString(id)}/{action}", null, ct);
            if (action == "trash") foreach (var id in ids) context.ForgetMail(id);
            var done = action == "trash" ? $"{Cap(described)} spostata nel cestino" : $"{Cap(described)} ripristinata dal cestino";
            context.Done(done);
            return ActionResult.Ok(done + ".");
        }
        var (add, remove) = action switch
        {
            "archive" => (Array.Empty<string>(), new[] { "INBOX" }),
            "move_to_inbox" => (new[] { "INBOX" }, Array.Empty<string>()),
            "mark_read" => (Array.Empty<string>(), new[] { "UNREAD" }),
            "mark_unread" => (new[] { "UNREAD" }, Array.Empty<string>()),
            "star" => (new[] { "STARRED" }, Array.Empty<string>()),
            "unstar" => (Array.Empty<string>(), new[] { "STARRED" }),
            "important" => (new[] { "IMPORTANT" }, Array.Empty<string>()),
            "not_important" => (Array.Empty<string>(), new[] { "IMPORTANT" }),
            "spam" => (new[] { "SPAM" }, new[] { "INBOX" }),
            "add_label" or "remove_label" => await LabelIdAsync(label, create: action == "add_label", ct) is { } lid
                ? (action == "add_label" ? (new[] { lid }, Array.Empty<string>()) : (Array.Empty<string>(), new[] { lid }))
                : throw new InvalidOperationException($"No label called '{label}'"),
            _ => throw new InvalidOperationException("Unknown action " + action),
        };
        await api.PostAsync($"{Users}/messages/batchModify", new JsonObject
        {
            ["ids"] = new JsonArray(ids.Select(i => (JsonNode)i).ToArray()),
            ["addLabelIds"] = new JsonArray(add.Select(i => (JsonNode)i).ToArray()),
            ["removeLabelIds"] = new JsonArray(remove.Select(i => (JsonNode)i).ToArray()),
        }, ct);
        var verb = action switch
        {
            "archive" => "archiviata", "move_to_inbox" => "rimessa nella posta in arrivo", "mark_read" => "segnata come letta", "mark_unread" => "segnata come da leggere",
            "star" => "aggiunta ai Speciali", "unstar" => "tolta dagli Speciali", "important" => "segnata come importante", "not_important" => "non più importante",
            "spam" => "segnata come spam", "add_label" => $"etichettata «{label}»", _ => $"senza più l'etichetta «{label}»",
        };
        var text = $"{Cap(described)} {verb}";
        context.Done(text);
        return ActionResult.Ok(text + ".");
    }

    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private async Task<string?> LabelIdAsync(string? name, bool create, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException("Which label? Give its name");
        var labels = await api.GetAsync($"{Users}/labels", ct);
        var found = (labels["labels"] as JsonArray ?? new JsonArray()).FirstOrDefault(l => string.Equals(l?["name"]?.ToString(), name.Trim(), StringComparison.OrdinalIgnoreCase));
        if (found is not null) return found["id"]?.ToString();
        if (!create) return null;
        var made = await api.PostAsync($"{Users}/labels", new JsonObject { ["name"] = name.Trim(), ["labelListVisibility"] = "labelShow", ["messageListVisibility"] = "show" }, ct);
        return made["id"]?.ToString();
    }

    private IActionHandler Labels() => new DelegateActionHandler(Tool("gmail.labels", "Gmail labels", "gmail_manage_labels",
        "Lists, creates, renames or deletes Gmail labels (deleting asks the user to confirm; the emails stay).",
        new ParameterSpec { Name = "action", Kind = ParameterKind.Enum, Required = true, EnumValues = new[] { "list", "create", "rename", "delete" } },
        new ParameterSpec { Name = "name", Kind = ParameterKind.String, MaxLength = 100 },
        new ParameterSpec { Name = "new_name", Kind = ParameterKind.String, MaxLength = 100 }),
        (ctx, ct) => GmailTools.Guard(ct, async () =>
        {
            var action = ctx.RequireString("action");
            var name = ctx.GetString("name")?.Trim();
            if (action == "list")
            {
                var labels = await api.GetAsync($"{Users}/labels", ct);
                var user = (labels["labels"] as JsonArray ?? new JsonArray()).Where(l => l?["type"]?.ToString() == "user").Select(l => l!["name"]!.ToString()).OrderBy(n => n).ToList();
                return ActionResult.Ok(user.Count == 0 ? "No labels of the user" : $"{user.Count} label(s)", new JsonObject { ["labels"] = new JsonArray(user.Select(n => (JsonNode)n).ToArray()) });
            }
            if (string.IsNullOrEmpty(name)) return ActionResult.Fail("Which label? Give its name");
            if (action == "create")
            {
                await LabelIdAsync(name, create: true, ct);
                context.Done($"etichetta «{name}» creata");
                return ActionResult.Ok($"Etichetta «{name}» creata.");
            }
            var id = await LabelIdAsync(name, create: false, ct);
            if (id is null) return ActionResult.Fail($"No label called '{name}'");
            if (action == "rename")
            {
                var newName = ctx.GetString("new_name")?.Trim();
                if (string.IsNullOrEmpty(newName)) return ActionResult.Fail("What is the new name?");
                await api.SendJsonAsync(HttpMethod.Patch, $"{Users}/labels/{Uri.EscapeDataString(id)}", new JsonObject { ["name"] = newName }, ct);
                context.Done($"etichetta «{name}» rinominata «{newName}»");
                return ActionResult.Ok($"Etichetta «{name}» rinominata in «{newName}».");
            }
            async Task<ActionResult> Delete(CancellationToken c)
            {
                await api.SendJsonAsync(HttpMethod.Delete, $"{Users}/labels/{Uri.EscapeDataString(id)}", null, c);
                context.Done($"etichetta «{name}» eliminata");
                return ActionResult.Ok($"Etichetta «{name}» eliminata; le email restano.");
            }
            if (!NeedsConfirmation(ctx)) return await Delete(ct);
            var p = pending.Stage("gmail_delete_label", $"Eliminare l'etichetta «{name}» (le email restano).", Delete, "Va bene, l'etichetta resta.");
            return Staged(p, $"Vuoi che elimini l'etichetta «{name}»?", new JsonObject { ["label"] = name });
        }));
}
