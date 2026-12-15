using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using PcControlCenter.Plugins.Google;
using PcControlCenter.Plugins.SmartHome;

namespace PcControlCenter.Tests;

/// <summary>
/// A simulated Google (OAuth token endpoint, Gmail API, Calendar API) for the tests: the real tools run against it with
/// the same URLs, methods and JSON shapes as the official APIs. It records every call and can be told to fail.
/// </summary>
internal sealed class FakeGoogle : HttpMessageHandler
{
    public const string ClientId = "123456789012-abcdefghijklmnop.apps.googleusercontent.com";
    public const string Secret = "GOCSPX-test-secret-123";
    public const string Refresh = "1//refresh-token-secret";
    public const string Access = "ya29.access-token-secret";

    public List<(string Method, string Url, string Body)> Calls { get; } = new();
    public Dictionary<string, JsonObject> Messages { get; } = new();
    public List<JsonObject> Events { get; } = new();
    public Dictionary<string, JsonObject> Drafts { get; } = new();
    public Dictionary<string, JsonObject> Labels { get; } = new() { ["Label_1"] = new JsonObject { ["id"] = "Label_1", ["name"] = "Università", ["type"] = "user" } };
    public Dictionary<string, byte[]> Attachments { get; } = new();
    public List<string> HistoryAdded { get; } = new();
    public string HistoryId { get; set; } = "5000";
    public string GrantedScopes { get; set; } = string.Join(' ', GoogleAccount.Scopes);
    /// <summary>Status codes to answer before the real answer, for URLs containing the key.</summary>
    public Dictionary<string, Queue<int>> FailNext { get; } = new();
    public bool RevokeRefresh { get; set; }
    private int _ids = 100;

    public static GoogleAccount Account(FakeGoogle api, IShellOpener shell, bool connected = true, string? scopes = null)
    {
        var vault = new InMemorySecretVault();
        vault.Set("google.client_id", ClientId);
        vault.Set("google.client_secret", Secret);
        if (connected)
        {
            vault.Set("google.refresh_token", Refresh);
            vault.Set("google.scopes", scopes ?? api.GrantedScopes);
            vault.Set("google.email", "gabry@example.com");
        }
        return new GoogleAccount(vault, shell, api) { ApiBase = "https://google.test", GmailBase = "https://gmail.test", TokenUrl = "https://oauth.test/token", RevokeUrl = "https://oauth.test/revoke" };
    }

    public static FakeTimeProvider Clock()
    {
        // Tuesday 15 December 2026, 09:00 in a fixed UTC+1 zone (no daylight saving: deterministic on every runner).
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 8, 0, 0, TimeSpan.Zero));
        time.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("Test/Rome", TimeSpan.FromHours(1), "Test Rome", "Test Rome"));
        return time;
    }

    public FakeGoogle AddMessage(string id, string thread, string from, string subject, string body, DateTimeOffset date, string[]? labels = null,
        (string Name, string Mime, byte[] Data)[]? attachments = null, string? html = null, string to = "Gabry <gabry@example.com>")
    {
        var parts = new JsonArray
        {
            new JsonObject { ["mimeType"] = "text/plain", ["filename"] = "", ["body"] = new JsonObject { ["data"] = B64(body) } },
        };
        if (html is not null) parts.Add(new JsonObject { ["mimeType"] = "text/html", ["filename"] = "", ["body"] = new JsonObject { ["data"] = B64(html) } });
        foreach (var (name, mime, data) in attachments ?? Array.Empty<(string, string, byte[])>())
        {
            var attId = "att-" + id + "-" + name;
            Attachments[attId] = data;
            parts.Add(new JsonObject { ["mimeType"] = mime, ["filename"] = name, ["body"] = new JsonObject { ["attachmentId"] = attId, ["size"] = data.Length } });
        }
        Messages[id] = new JsonObject
        {
            ["id"] = id, ["threadId"] = thread, ["labelIds"] = new JsonArray((labels ?? new[] { "INBOX", "UNREAD" }).Select(l => (JsonNode)l).ToArray()),
            ["snippet"] = body.Length > 80 ? body[..80] : body, ["internalDate"] = date.ToUnixTimeMilliseconds().ToString(),
            ["payload"] = new JsonObject
            {
                ["mimeType"] = "multipart/mixed",
                ["headers"] = new JsonArray(H("From", from), H("To", to), H("Subject", subject), H("Date", date.ToString("R")), H("Message-ID", $"<{id}@mail.test>")),
                ["parts"] = parts,
            },
        };
        return this;
    }

    public FakeGoogle AddEvent(string id, string summary, string start, string end, params (string Email, string Name)[] attendees)
    {
        var e = new JsonObject { ["id"] = id, ["summary"] = summary, ["status"] = "confirmed", ["start"] = Time(start), ["end"] = Time(end), ["reminders"] = new JsonObject { ["useDefault"] = true } };
        if (attendees.Length > 0)
        {
            var list = new JsonArray(new JsonObject { ["email"] = "gabry@example.com", ["self"] = true, ["responseStatus"] = "accepted", ["organizer"] = true });
            foreach (var (email, name) in attendees) list.Add(new JsonObject { ["email"] = email, ["displayName"] = name, ["responseStatus"] = "needsAction" });
            e["attendees"] = list;
            e["organizer"] = new JsonObject { ["email"] = "gabry@example.com", ["self"] = true };
        }
        Events.Add(e);
        return this;
    }

    private static JsonObject Time(string t) => t.Length == 10 ? new JsonObject { ["date"] = t } : new JsonObject { ["dateTime"] = t };
    private static JsonObject H(string n, string v) => new() { ["name"] = n, ["value"] = v };
    public static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    public static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public int CountCalls(string fragment) { lock (Calls) return Calls.Count(c => c.Url.Contains(fragment)); }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
    {
        var body = r.Content is null ? "" : await r.Content.ReadAsStringAsync(ct);
        var url = r.RequestUri!.ToString();
        lock (Calls) Calls.Add((r.Method.Method, url, body));
        foreach (var (key, queue) in FailNext)
            if (url.Contains(key) && queue.Count > 0)
            {
                var code = queue.Dequeue();
                var error = new JsonObject { ["error"] = new JsonObject { ["code"] = code, ["message"] = "simulated",
                    ["errors"] = new JsonArray(new JsonObject { ["reason"] = code == 403 ? "rateLimitExceeded" : "backendError" }) } };
                var res = Json((HttpStatusCode)code, error.ToJsonString());
                return res;
            }
        if (url.StartsWith("https://oauth.test/token"))
        {
            if (RevokeRefresh) return Json(HttpStatusCode.BadRequest, """{"error":"invalid_grant","error_description":"Token has been expired or revoked."}""");
            return Json(HttpStatusCode.OK, new JsonObject { ["access_token"] = Access, ["expires_in"] = 3599, ["scope"] = GrantedScopes, ["token_type"] = "Bearer" }.ToJsonString());
        }
        if (url.StartsWith("https://oauth.test/revoke")) return Json(HttpStatusCode.OK, "{}");
        if (r.Headers.Authorization?.Parameter != Access) return Json(HttpStatusCode.Unauthorized, """{"error":{"code":401,"message":"Invalid Credentials"}}""");

        var uri = r.RequestUri!;
        var path = uri.AbsolutePath;
        var q = System.Web.HttpUtility.ParseQueryString(uri.Query);
        return path switch
        {
            "/gmail/v1/users/me/profile" => Json(HttpStatusCode.OK, $$"""{"emailAddress":"gabry@example.com","historyId":"{{HistoryId}}"}"""),
            "/gmail/v1/users/me/messages" when r.Method == HttpMethod.Get => Json(HttpStatusCode.OK, new JsonObject
            {
                ["messages"] = new JsonArray(Search(q["q"] ?? "").Take(int.Parse(q["maxResults"] ?? "100")).Select(m => (JsonNode)new JsonObject { ["id"] = m["id"]!.ToString(), ["threadId"] = m["threadId"]!.ToString() }).ToArray()),
            }.ToJsonString()),
            "/gmail/v1/users/me/history" => q["startHistoryId"] is { } h && long.Parse(h) < 1000
                ? Json(HttpStatusCode.NotFound, """{"error":{"code":404,"message":"Requested entity was not found."}}""")
                : Json(HttpStatusCode.OK, new JsonObject
                {
                    ["historyId"] = HistoryId,
                    ["history"] = new JsonArray(HistoryAdded.Select(id => (JsonNode)new JsonObject { ["messagesAdded"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["id"] = id } }) }).ToArray()),
                }.ToJsonString()),
            _ when path.StartsWith("/gmail/v1/users/me/messages/") && path.Contains("/attachments/") =>
                Attachments.TryGetValue(Uri.UnescapeDataString(path.Split('/')[^1]), out var data)
                    ? Json(HttpStatusCode.OK, new JsonObject { ["data"] = B64(data), ["size"] = data.Length }.ToJsonString()) : NotFound(),
            _ when path.StartsWith("/gmail/v1/users/me/messages/") && r.Method == HttpMethod.Get =>
                Messages.TryGetValue(Uri.UnescapeDataString(path.Split('/')[^1]), out var m) ? Json(HttpStatusCode.OK, m.ToJsonString()) : NotFound(),
            _ when path.StartsWith("/gmail/v1/users/me/threads/") =>
                Messages.Values.Where(x => x["threadId"]!.ToString() == Uri.UnescapeDataString(path.Split('/')[^1])).ToList() is { Count: > 0 } t
                    ? Json(HttpStatusCode.OK, new JsonObject { ["id"] = path.Split('/')[^1], ["messages"] = new JsonArray(t.OrderBy(x => long.Parse(x["internalDate"]!.ToString())).Select(x => x.DeepClone()).ToArray()) }.ToJsonString())
                    : NotFound(),
            "/calendar/v3/calendars/primary/events" when r.Method == HttpMethod.Get => Json(HttpStatusCode.OK, new JsonObject
            {
                ["items"] = new JsonArray(Events.Where(e => InRange(e, q["timeMin"], q["timeMax"]) && Matches(e, q["q"]))
                    .OrderBy(e => Start(e)).Select(e => e.DeepClone()).ToArray()),
            }.ToJsonString()),
            _ => Route(r, path, q, body),
        };
    }

    /// <summary>Further routes (writes), overridden by the later phases' tests through <see cref="Extra"/>.</summary>
    public Func<HttpRequestMessage, string, System.Collections.Specialized.NameValueCollection, string, HttpResponseMessage?>? Extra { get; set; }

    private HttpResponseMessage Route(HttpRequestMessage r, string path, System.Collections.Specialized.NameValueCollection q, string body) =>
        Extra?.Invoke(r, path, q, body) ?? Write(r.Method, path, q, body) ?? NotFound();

    /// <summary>Sent messages (drafts.send), decoded MIME text.</summary>
    public List<(string Id, string ThreadId, string Mime)> Sent { get; } = new();
    public List<(string Method, string Path, string SendUpdates, JsonObject? Body)> EventWrites { get; } = new();

    private static string Mime(JsonNode? message) => Encoding.UTF8.GetString(PcControlCenter.Plugins.Google.GmailMessage.DecodeBytes(message?["raw"]?.ToString() ?? ""));

    private HttpResponseMessage? Write(HttpMethod method, string path, System.Collections.Specialized.NameValueCollection q, string body)
    {
        var json = body.Length > 0 ? JsonNode.Parse(body) as JsonObject : null;
        const string users = "/gmail/v1/users/me";
        if (path == users + "/drafts" && method == HttpMethod.Post)
        {
            var id = "r" + NextId();
            Drafts[id] = new JsonObject { ["id"] = id, ["message"] = json!["message"]!.DeepClone() };
            return Json(HttpStatusCode.OK, Drafts[id].ToJsonString());
        }
        if (path.StartsWith(users + "/drafts/") && path != users + "/drafts/send")
        {
            var id = Uri.UnescapeDataString(path.Split('/')[^1]);
            if (!Drafts.ContainsKey(id)) return NotFound();
            if (method == HttpMethod.Put) { Drafts[id] = new JsonObject { ["id"] = id, ["message"] = json!["message"]!.DeepClone() }; return Json(HttpStatusCode.OK, Drafts[id].ToJsonString()); }
            if (method == HttpMethod.Get)
            {
                var mime = Mime(Drafts[id]["message"]);
                string H(string n) => System.Text.RegularExpressions.Regex.Match(mime, $"^{n}: (.*)$", System.Text.RegularExpressions.RegexOptions.Multiline).Groups[1].Value.TrimEnd('\r');
                return Json(HttpStatusCode.OK, new JsonObject { ["id"] = id, ["message"] = new JsonObject { ["id"] = "dm" + id, ["threadId"] = "dt" + id,
                    ["payload"] = new JsonObject { ["headers"] = new JsonArray(new JsonObject { ["name"] = "To", ["value"] = H("To") }, new JsonObject { ["name"] = "Subject", ["value"] = H("Subject") }) } } }.ToJsonString());
            }
        }
        if (path == users + "/drafts/send" && method == HttpMethod.Post)
        {
            var id = json!["id"]!.ToString();
            if (!Drafts.Remove(id, out var draft)) return NotFound();
            var sentId = "s" + NextId();
            var thread = draft["message"]?["threadId"]?.ToString() ?? "t" + sentId;
            Sent.Add((sentId, thread, Mime(draft["message"])));
            return Json(HttpStatusCode.OK, new JsonObject { ["id"] = sentId, ["threadId"] = thread, ["labelIds"] = new JsonArray("SENT") }.ToJsonString());
        }
        if (path.StartsWith(users + "/messages/") && (path.EndsWith("/trash") || path.EndsWith("/untrash")) && method == HttpMethod.Post)
        {
            var id = path.Split('/')[^2];
            if (!Messages.TryGetValue(id, out var m)) return NotFound();
            var labels = (m["labelIds"] as JsonArray)!;
            if (path.EndsWith("/trash")) { labels.Add("TRASH"); RemoveLabel(labels, "INBOX"); } else RemoveLabel(labels, "TRASH");
            return Json(HttpStatusCode.OK, m.ToJsonString());
        }
        if (path == users + "/messages/batchModify" && method == HttpMethod.Post)
        {
            foreach (var id in json!["ids"]!.AsArray().Select(i => i!.ToString()))
            {
                if (!Messages.TryGetValue(id, out var m)) continue;
                var labels = (m["labelIds"] as JsonArray)!;
                foreach (var a in json["addLabelIds"]!.AsArray()) if (!labels.Any(l => l!.ToString() == a!.ToString())) labels.Add(a!.ToString());
                foreach (var a in json["removeLabelIds"]!.AsArray()) RemoveLabel(labels, a!.ToString());
            }
            return Json(HttpStatusCode.NoContent, "");
        }
        if (path == users + "/labels")
        {
            if (method == HttpMethod.Get) return Json(HttpStatusCode.OK, new JsonObject { ["labels"] = new JsonArray(Labels.Values.Select(l => l.DeepClone()).Append(new JsonObject { ["id"] = "INBOX", ["name"] = "INBOX", ["type"] = "system" }).ToArray()) }.ToJsonString());
            var id = "Label_" + NextId();
            Labels[id] = new JsonObject { ["id"] = id, ["name"] = json!["name"]!.ToString(), ["type"] = "user" };
            return Json(HttpStatusCode.OK, Labels[id].ToJsonString());
        }
        if (path.StartsWith(users + "/labels/"))
        {
            var id = path.Split('/')[^1];
            if (!Labels.ContainsKey(id)) return NotFound();
            if (method == HttpMethod.Delete) { Labels.Remove(id); return Json(HttpStatusCode.NoContent, ""); }
            Labels[id]["name"] = json!["name"]!.ToString();
            return Json(HttpStatusCode.OK, Labels[id].ToJsonString());
        }
        const string events = "/calendar/v3/calendars/primary/events";
        if (path == events && method == HttpMethod.Post)
        {
            var e = json!.DeepClone().AsObject();
            e["id"] = "ev" + NextId(); e["status"] = "confirmed";
            Events.Add(e);
            EventWrites.Add(("POST", path, q["sendUpdates"] ?? "", json));
            return Json(HttpStatusCode.OK, e.ToJsonString());
        }
        if (path.StartsWith(events + "/"))
        {
            var id = Uri.UnescapeDataString(path.Split('/')[^1]);
            var e = Events.FirstOrDefault(x => x["id"]!.ToString() == id);
            if (e is null) return NotFound();
            if (method == HttpMethod.Get) return Json(HttpStatusCode.OK, e.ToJsonString());
            EventWrites.Add((method.Method, path, q["sendUpdates"] ?? "", json));
            if (method == HttpMethod.Delete) { Events.Remove(e); return Json(HttpStatusCode.NoContent, ""); }
            foreach (var (k, v) in json!) e[k] = v?.DeepClone();
            return Json(HttpStatusCode.OK, e.ToJsonString());
        }
        return null;
    }

    private static void RemoveLabel(JsonArray labels, string label)
    {
        foreach (var l in labels.Where(l => l!.ToString() == label).ToList()) labels.Remove(l);
    }

    public string NextId() => "gen" + Interlocked.Increment(ref _ids);

    private IEnumerable<JsonObject> Search(string query)
    {
        IEnumerable<JsonObject> all = Messages.Values;
        // from:/to: anywhere (also in "(from:a OR to:a)" groups): any of them matches.
        var people = System.Text.RegularExpressions.Regex.Matches(query, @"\b(?:from|to):([^\s()]+)").Select(m => m.Groups[1].Value).ToList();
        if (people.Count > 0) all = all.Where(m => people.Any(p => Header(m, "From").Contains(p, StringComparison.OrdinalIgnoreCase) || Header(m, "To").Contains(p, StringComparison.OrdinalIgnoreCase)));
        var subject = System.Text.RegularExpressions.Regex.Match(query, @"subject:\(([^)]*)\)");
        if (subject.Success) all = all.Where(m => subject.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(w => Header(m, "Subject").Contains(w, StringComparison.OrdinalIgnoreCase)));
        var rest = System.Text.RegularExpressions.Regex.Replace(query, @"\([^)]*\)|subject:\([^)]*\)", " ");
        foreach (var t in rest.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (t == "OR" || t.StartsWith("from:") || t.StartsWith("to:")) continue;
            if (t == "is:unread") all = all.Where(m => (m["labelIds"] as JsonArray)!.Any(l => l!.ToString() == "UNREAD"));
            else if (t == "in:inbox") all = all.Where(m => (m["labelIds"] as JsonArray)!.Any(l => l!.ToString() == "INBOX"));
            else if (t.StartsWith("-category:")) { var cat = "CATEGORY_" + t[10..].ToUpperInvariant(); all = all.Where(m => (m["labelIds"] as JsonArray)!.All(l => l!.ToString() != cat)); }
            else if (t.StartsWith("subject:")) { var w = t[8..]; all = all.Where(m => Header(m, "Subject").Contains(w, StringComparison.OrdinalIgnoreCase)); }
            else if (!t.Contains(':')) all = all.Where(m => (Header(m, "Subject") + " " + Header(m, "From") + " " + m["snippet"]).Contains(t, StringComparison.OrdinalIgnoreCase));
        }
        return all.OrderByDescending(m => long.Parse(m["internalDate"]!.ToString())).ToList();
    }

    public static string Header(JsonObject m, string name) =>
        (m["payload"]!["headers"] as JsonArray)!.FirstOrDefault(h => h!["name"]!.ToString() == name)?["value"]?.ToString() ?? "";

    private static DateTimeOffset Start(JsonObject e) => e["start"]!["dateTime"] is { } dt ? DateTimeOffset.Parse(dt.ToString()) : DateTimeOffset.Parse(e["start"]!["date"]!.ToString() + "T00:00:00+01:00");
    private static DateTimeOffset End(JsonObject e) => e["end"]!["dateTime"] is { } dt ? DateTimeOffset.Parse(dt.ToString()) : DateTimeOffset.Parse(e["end"]!["date"]!.ToString() + "T00:00:00+01:00");

    private static bool InRange(JsonObject e, string? min, string? max) =>
        (min is null || End(e) > DateTimeOffset.Parse(min)) && (max is null || Start(e) < DateTimeOffset.Parse(max));

    private static bool Matches(JsonObject e, string? q) => string.IsNullOrEmpty(q) || e.ToJsonString().Contains(q, StringComparison.OrdinalIgnoreCase);

    public static HttpResponseMessage Json(HttpStatusCode code, string json) => new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    public static HttpResponseMessage NotFound() => Json(HttpStatusCode.NotFound, """{"error":{"code":404,"message":"Not Found","errors":[{"reason":"notFound"}]}}""");
}
