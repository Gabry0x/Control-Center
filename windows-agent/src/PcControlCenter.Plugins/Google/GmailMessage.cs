using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PcControlCenter.Plugins.Google;

public sealed record GmailAttachment(int Index, string Name, string MimeType, long Size, string AttachmentId);

/// <summary>A Gmail message (users.messages.get, format=full or metadata) turned into plain fields and text.</summary>
public sealed record GmailMessage(string Id, string ThreadId, string From, string To, string Cc, string Subject, DateTimeOffset? Date,
    string Snippet, IReadOnlyList<string> Labels, string Body, IReadOnlyList<GmailAttachment> Attachments, string? MessageIdHeader, string? References)
{
    /// <summary>Newsletter or mailing list (List-Unsubscribe / Precedence: bulk): never "waiting for a reply".</summary>
    public bool Bulk { get; init; }
    public bool Unread => Labels.Contains("UNREAD");
    public bool Important => Labels.Contains("IMPORTANT");
    public bool Starred => Labels.Contains("STARRED");

    public MailRef Ref(TimeZoneInfo tz) => new(Id, ThreadId, SenderName, Subject, Date is { } d ? TimeZoneInfo.ConvertTime(d, tz) : null);

    /// <summary>"Mario Rossi" from "Mario Rossi &lt;mario@x.it&gt;", or the address.</summary>
    public string SenderName => NameOf(From);

    public static string NameOf(string address)
    {
        var m = Regex.Match(address, "^\\s*\"?([^\"<]+?)\"?\\s*<[^>]+>");
        return m.Success ? m.Groups[1].Value.Trim() : address.Trim();
    }

    /// <summary>The bare address from "Name &lt;addr&gt;".</summary>
    public static string AddressOf(string address)
    {
        var m = Regex.Match(address, "<([^>]+)>");
        return (m.Success ? m.Groups[1].Value : address).Trim();
    }

    public static GmailMessage Parse(JsonNode json)
    {
        var payload = json["payload"];
        var headers = (payload?["headers"] as JsonArray ?? new JsonArray())
            .Select(h => (Name: h?["name"]?.ToString() ?? "", Value: h?["value"]?.ToString() ?? ""))
            .ToList();
        string H(string name) => headers.FirstOrDefault(h => h.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Value ?? "";
        DateTimeOffset? date = null;
        if (json["internalDate"]?.ToString() is { } ms && long.TryParse(ms, out var millis)) date = DateTimeOffset.FromUnixTimeMilliseconds(millis);
        var plain = new StringBuilder();
        var html = new StringBuilder();
        var attachments = new List<GmailAttachment>();
        if (payload is not null) Walk(payload, plain, html, attachments);
        var body = plain.Length > 0 ? plain.ToString() : HtmlToText(html.ToString());
        var labels = (json["labelIds"] as JsonArray ?? new JsonArray()).Select(l => l?.ToString() ?? "").Where(l => l.Length > 0).ToList();
        return new GmailMessage(json["id"]?.ToString() ?? "", json["threadId"]?.ToString() ?? "", H("From"), H("To"), H("Cc"), H("Subject"), date,
            WebUtility.HtmlDecode(json["snippet"]?.ToString() ?? ""), labels, Normalize(body), attachments,
            H("Message-ID") is { Length: > 0 } mid ? mid : H("Message-Id") is { Length: > 0 } mid2 ? mid2 : null, H("References") is { Length: > 0 } r ? r : null)
        {
            Bulk = H("List-Unsubscribe").Length > 0 || H("Precedence") is "bulk" or "list" or "junk",
        };
    }

    private static void Walk(JsonNode part, StringBuilder plain, StringBuilder html, List<GmailAttachment> attachments)
    {
        var mime = part["mimeType"]?.ToString() ?? "";
        var filename = part["filename"]?.ToString() ?? "";
        var body = part["body"];
        if (filename.Length > 0 && body?["attachmentId"]?.ToString() is { Length: > 0 } attId)
        {
            var size = body["size"] is { } s && long.TryParse(s.ToString(), out var n) ? n : 0;
            attachments.Add(new GmailAttachment(attachments.Count + 1, filename, mime, size, attId));
            return;
        }
        if (part["parts"] is JsonArray parts)
        {
            foreach (var p in parts) if (p is not null) Walk(p, plain, html, attachments);
            return;
        }
        var data = body?["data"]?.ToString();
        if (string.IsNullOrEmpty(data)) return;
        var text = DecodeText(data);
        if (mime == "text/plain" && filename.Length == 0) plain.AppendLine(text);
        else if (mime == "text/html" && filename.Length == 0) html.AppendLine(text);
    }

    public static byte[] DecodeBytes(string base64Url)
    {
        var s = base64Url.Replace('-', '+').Replace('_', '/');
        s = s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=');
        return Convert.FromBase64String(s);
    }

    private static string DecodeText(string base64Url)
    {
        try { return Encoding.UTF8.GetString(DecodeBytes(base64Url)); }
        catch (FormatException) { return ""; }
    }

    public static string HtmlToText(string html)
    {
        if (html.Length == 0) return "";
        var t = Regex.Replace(html, @"<(script|style|head)[^>]*>.*?</\1>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"<br\s*/?>|</p>|</div>|</tr>|</li>|</h\d>", "\n", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, "<[^>]+>", " ");
        return WebUtility.HtmlDecode(t);
    }

    private static string Normalize(string text)
    {
        var t = text.Replace("\r\n", "\n").Replace('\r', '\n');
        t = Regex.Replace(t, "[ \\t\\u00a0]+", " ");
        t = Regex.Replace(t, "\\n\\s*\\n\\s*\\n+", "\n\n");
        return t.Trim();
    }

    /// <summary>
    /// The new part of a reply: quoted lines ("&gt; …") and the quoted previous message ("Il giorno … ha scritto:",
    /// "On … wrote:", "-----Original Message-----", "Da: … Inviato:") are dropped, so a conversation is not read twice.
    /// </summary>
    public static string WithoutQuotes(string body)
    {
        var lines = body.Split('\n').Where(l => !l.TrimStart().StartsWith('>')).ToList();
        var t = string.Join("\n", lines);
        var cut = Regex.Match(t, @"(?m)^(?:Il giorno .{5,120}ha scritto:|On .{5,160}wrote:|-{2,}\s*(?:Original Message|Messaggio originale)\s*-{2,}|Da: .+\n(?:Inviato|Data|Sent): )");
        if (cut.Success && cut.Index > 0) t = t[..cut.Index];
        return t.Trim();
    }

    public static string Cut(string text, int max) => text.Length <= max ? text : text[..max].TrimEnd() + " …(continua)";
}
