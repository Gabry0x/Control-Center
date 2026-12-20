using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using PcControlCenter.Core.Actions;
using PcControlCenter.Plugins.Notifications;
using PcControlCenter.Plugins.SmartHome;

namespace PcControlCenter.Tests;

/// <summary>Push notifications: the user's Firebase project, encryption per phone, quiet hours, reminders, Gmail and Calendar alerts. Invented data only.</summary>
public class NotificationTests
{
    private readonly string _dir = Directory.CreateTempSubdirectory("pcc-push-").FullName;
    private static readonly RSA Key = RSA.Create(2048);

    private static string ServiceAccount(string project = "casa-gabry") => new JsonObject
    {
        ["type"] = "service_account", ["project_id"] = project, ["client_email"] = $"firebase-adminsdk@{project}.iam.gserviceaccount.com",
        ["private_key"] = Key.ExportPkcs8PrivateKeyPem(), ["token_uri"] = "https://oauth.test/token",
    }.ToJsonString();

    private static string GoogleServices(string project = "casa-gabry", string package = "com.pcc.app") => new JsonObject
    {
        ["project_info"] = new JsonObject { ["project_number"] = "123456789", ["project_id"] = project },
        ["client"] = new JsonArray(new JsonObject
        {
            ["client_info"] = new JsonObject { ["mobilesdk_app_id"] = "1:123456789:android:abc", ["android_client_info"] = new JsonObject { ["package_name"] = package } },
            ["api_key"] = new JsonArray(new JsonObject { ["current_key"] = "AIza-test-key" }),
        }),
    }.ToJsonString();

    /// <summary>Google's token endpoint and FCM: checks the signed JWT and records each message.</summary>
    private sealed class FakeFcm : HttpMessageHandler
    {
        public List<JsonObject> Sent { get; } = new();
        public int TokenCalls;
        public HttpStatusCode SendStatus = HttpStatusCode.OK;
        public string SendBody = """{"name":"projects/casa-gabry/messages/1"}""";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var body = r.Content is null ? "" : await r.Content.ReadAsStringAsync(ct);
            if (r.RequestUri!.Host == "oauth.test")
            {
                TokenCalls++;
                var assertion = System.Web.HttpUtility.ParseQueryString(body)["assertion"]!;
                var parts = assertion.Split('.');
                var ok = Key.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), FromB64Url(parts[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                var claims = JsonNode.Parse(FromB64Url(parts[1]))!;
                Assert.True(ok);
                Assert.Equal(PushService.Scope, claims["scope"]!.ToString());
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"access_token":"ya29.fcm","expires_in":3599}""") };
            }
            Assert.Equal("Bearer ya29.fcm", r.Headers.Authorization!.ToString());
            Assert.Equal("/v1/projects/casa-gabry/messages:send", r.RequestUri.AbsolutePath);
            Sent.Add(JsonNode.Parse(body)!.AsObject());
            return new HttpResponseMessage(SendStatus) { Content = new StringContent(SendBody) };
        }

        private static byte[] FromB64Url(string s)
        {
            s = s.Replace('-', '+').Replace('_', '/');
            return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
        }
    }

    private static FakeTimeProvider Clock(int hour = 10)
    {
        var t = new FakeTimeProvider(new DateTimeOffset(2026, 12, 21, hour - 1, 0, 0, TimeSpan.Zero));
        t.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("Test/Rome", TimeSpan.FromHours(1), "Test Rome", "Test Rome"));
        return t;
    }

    private (PushService Push, FakeFcm Fcm, byte[] PhoneKey) Ready(FakeTimeProvider? time = null)
    {
        var fcm = new FakeFcm();
        var push = new PushService(new InMemorySecretVault(), Path.Combine(_dir, "settings.json"), fcm) { Time = time ?? Clock(), FcmBase = "https://fcm.test" };
        push.SetFirebase(ServiceAccount(), GoogleServices());
        var key = RandomNumberGenerator.GetBytes(32);
        push.Register("phone1", "Pixel", "fcm-token-1", Convert.ToBase64String(key));
        return (push, fcm, key);
    }

    [Fact]
    public void Firebase_files_are_checked_and_only_public_ids_go_to_the_app()
    {
        var push = new PushService(new InMemorySecretVault(), Path.Combine(_dir, "settings.json"));
        Assert.Contains("account di servizio", Assert.Throws<ArgumentException>(() => push.SetFirebase(GoogleServices(), GoogleServices())).Message);
        Assert.Contains("progetti diversi", Assert.Throws<ArgumentException>(() => push.SetFirebase(ServiceAccount(), GoogleServices("altro"))).Message);
        Assert.Contains("com.pcc.app", Assert.Throws<ArgumentException>(() => push.SetFirebase(ServiceAccount(), GoogleServices(package: "com.altro"))).Message);
        Assert.False(push.Configured);

        var client = push.SetFirebase(ServiceAccount(), GoogleServices());
        Assert.True(push.Configured);
        Assert.Equal(new FirebaseClientConfig("casa-gabry", "1:123456789:android:abc", "AIza-test-key", "123456789"), client);
        Assert.DoesNotContain("PRIVATE KEY", push.Status().ToJsonString());
    }

    [Fact]
    public async Task Messages_are_encrypted_with_the_phone_key_so_Google_cannot_read_them()
    {
        var (push, fcm, key) = Ready();
        Assert.Equal(1, await push.NotifyAsync(PushKind.Reminder, "Promemoria", "Chiamare Marco per la cena"));

        var message = fcm.Sent.Single()["message"]!;
        Assert.Equal("fcm-token-1", message["token"]!.ToString());
        Assert.Equal("HIGH", message["android"]!["priority"]!.ToString());
        Assert.Null(message["notification"]); // data only: nothing readable by Google
        Assert.DoesNotContain("Marco", message.ToJsonString());
        var payload = JsonNode.Parse(PushService.Decrypt(key, message["data"]!["e"]!.ToString()))!;
        Assert.Equal("reminder", payload["kind"]!.ToString());
        Assert.Equal("Chiamare Marco per la cena", payload["body"]!.ToString());
        Assert.Throws<AuthenticationTagMismatchException>(() => PushService.Decrypt(RandomNumberGenerator.GetBytes(32), message["data"]!["e"]!.ToString()));

        await push.NotifyAsync(PushKind.Mail, "Email", "x");
        Assert.Equal(1, fcm.TokenCalls); // the access token is reused until it expires
    }

    /// <summary>The same vector is decrypted by the phone's test (PushTest.kt): PC and app agree on the format.</summary>
    public const string SharedVector = "ZGVmZ2hpamtsbW5vMzm1DxeNdKQcEDqFswsOmDDgKij/BYcewvOWaqvRyiXxhC+yJXO5KN+RF1uEYPDtWDPxhk0rM03avM2kjO6Hpir4umn0cRl37gKELXXvQ9wFGi4Ghemvp6vTDPVMJXhivkGiTlt9iE7OmBjWjpiNNmwzi6ny2T4z1w==";

    [Fact]
    public void The_encryption_format_is_the_one_the_phone_reads()
    {
        var key = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
        var payload = JsonNode.Parse(PushService.Decrypt(key, SharedVector))!;
        Assert.Equal("Chiamare Marco", payload["body"]!.ToString());
        var again = PushService.Decrypt(key, PushService.Encrypt(key, Encoding.UTF8.GetBytes("ciao")));
        Assert.Equal("ciao", Encoding.UTF8.GetString(again));
    }

    [Fact]
    public async Task Quiet_hours_and_switches_hold_back_only_what_can_wait()
    {
        var night = Clock(hour: 23);
        night.Advance(TimeSpan.FromMinutes(30)); // 23:30 local
        var (push, fcm, _) = Ready(night);
        Assert.Equal(0, await push.NotifyAsync(PushKind.Mail, "Email da Luca", "Domani"));
        Assert.Equal(1, await push.NotifyAsync(PushKind.Reminder, "Promemoria", "Medicina"));
        push.SetOptions(new PushOptions { Quiet = false, Mail = false });
        Assert.Equal(0, await push.NotifyAsync(PushKind.Mail, "Email da Luca", "Domani"));
        Assert.Single(fcm.Sent);

        var o = new PushOptions { QuietFrom = "23:00", QuietTo = "07:00" };
        Assert.True(o.InQuietHours(new TimeSpan(2, 0, 0)));
        Assert.False(o.InQuietHours(new TimeSpan(7, 0, 0)));
        Assert.False(new PushOptions { QuietFrom = "13:00", QuietTo = "15:00" }.InQuietHours(new TimeSpan(16, 0, 0)));
        Assert.Equal("07:30", new PushOptions { BriefingTime = "25:99" }.Normalized().BriefingTime);
    }

    [Fact]
    public async Task A_phone_whose_token_is_gone_is_removed()
    {
        var (push, fcm, _) = Ready();
        fcm.SendStatus = HttpStatusCode.NotFound;
        fcm.SendBody = """{"error":{"code":404,"status":"NOT_FOUND","details":[{"errorCode":"UNREGISTERED"}]}}""";
        Assert.Equal(0, await push.NotifyAsync(PushKind.Test, "Prova", "x"));
        Assert.Empty(push.Devices());
        Assert.Throws<ArgumentException>(() => push.Register("p2", "Tablet", "tok", Convert.ToBase64String(new byte[16])));
    }

    [Fact]
    public void Reminders_understand_minutes_times_and_dates_and_ring_once()
    {
        var time = Clock(); // 10:00 local
        var now = time.GetLocalNow();
        Assert.Equal(now.AddMinutes(20), ReminderStore.Parse(20, "18:00", now));
        Assert.Equal(new DateTimeOffset(2026, 12, 21, 18, 0, 0, TimeSpan.FromHours(1)), ReminderStore.Parse(null, "18:00", now));
        Assert.Equal(new DateTimeOffset(2026, 12, 22, 9, 15, 0, TimeSpan.FromHours(1)), ReminderStore.Parse(null, "9:15", now)); // already past: tomorrow
        Assert.Null(ReminderStore.Parse(null, "domani", now));
        Assert.Equal("tra 20 minuti", ReminderStore.When(now.AddMinutes(20), now));
        Assert.Equal("domani alle 9:15", ReminderStore.When(new DateTimeOffset(2026, 12, 22, 9, 15, 0, now.Offset), now));

        var store = new ReminderStore(Path.Combine(_dir, "reminders.json"), time);
        store.Add("Pasta pronta", now.AddMinutes(10), timer: true);
        store.Add("Chiamare Marco", now.AddHours(8), timer: false);
        Assert.Empty(store.TakeDue());
        time.Advance(TimeSpan.FromMinutes(11));
        Assert.Equal("Pasta pronta", store.TakeDue().Single().Text);
        Assert.Empty(store.TakeDue());
        Assert.Equal("Chiamare Marco", new ReminderStore(Path.Combine(_dir, "reminders.json"), time).Find("marco")!.Text); // survives a restart
    }

    [Fact]
    public async Task Aurora_sets_lists_and_cancels_reminders_without_asking()
    {
        var time = Clock();
        var store = new ReminderStore(Path.Combine(_dir, "reminders.json"), time);
        var plugin = new RemindersPlugin(store, () => false);
        var handlers = plugin.CreateHandlers().ToDictionary(h => h.Descriptor.AiToolName!);
        Assert.All(handlers.Values, h => Assert.Equal(RiskLevel.Safe, h.Descriptor.Risk));

        async Task<ActionResult> Run(string tool, JsonObject args) => await handlers[tool].ExecuteAsync(
            new ActionExecutionContext { Action = new ActionDefinition { Type = handlers[tool].Descriptor.Type, Parameters = args }, Source = ActionSource.Ai, Dispatcher = null!, CorrelationId = "t" }, default);

        var set = await Run("set_reminder", new JsonObject { ["text"] = "Spegnere il forno", ["in_minutes"] = 25 });
        Assert.Equal(ActionStatus.Succeeded, set.Status);
        Assert.Contains("tra 25 minuti", set.Message);
        Assert.Contains("non sono ancora configurate", set.Message); // honest when no phone can receive it yet
        Assert.Equal(ActionStatus.Failed, (await Run("set_reminder", new JsonObject { ["text"] = "x" })).Status);
        Assert.Contains("Spegnere il forno", (await Run("list_reminders", new JsonObject())).Data!.ToJsonString());
        Assert.Equal(ActionStatus.Succeeded, (await Run("cancel_reminder", new JsonObject { ["reminder"] = "forno" })).Status);
        Assert.Empty(store.All());
    }

    [Fact]
    public async Task New_important_emails_are_notified_once_and_not_the_old_ones()
    {
        var api = new FakeGoogle();
        var time = FakeGoogle.Clock();
        var account = FakeGoogle.Account(api, new FakeShell());
        var alerts = new GoogleAlerts(new PcControlCenter.Plugins.Google.GoogleApi(account), time);
        var important = new[] { "INBOX", "UNREAD", "IMPORTANT" };
        api.AddMessage("m1", "t1", "Prof. Bianchi <bianchi@uni.test>", "Esame spostato", "Ciao", time.GetUtcNow().AddHours(-3), important);

        Assert.Empty(await alerts.NewImportantMailAsync(default)); // first check: what is already there is only noted
        api.AddMessage("m2", "t2", "Luca Verdi <luca@example.test>", "Contratto da firmare", "Ciao", time.GetUtcNow(), important);
        var fresh = await alerts.NewImportantMailAsync(default);
        Assert.Equal("Email da Luca Verdi", fresh.Single().Title);
        Assert.Equal("Contratto da firmare", fresh.Single().Body);
        Assert.Empty(await alerts.NewImportantMailAsync(default));
    }

    [Fact]
    public async Task Appointments_are_announced_once_before_they_start()
    {
        var api = new FakeGoogle();
        var time = FakeGoogle.Clock(); // 09:00 local
        var account = FakeGoogle.Account(api, new FakeShell());
        var alerts = new GoogleAlerts(new PcControlCenter.Plugins.Google.GoogleApi(account), time);
        api.AddEvent("e1", "Dentista", "2026-12-15T09:10:00+01:00", "2026-12-15T10:00:00+01:00");
        api.AddEvent("e2", "Cena con Sara", "2026-12-15T20:00:00+01:00", "2026-12-15T22:00:00+01:00");
        api.AddEvent("e3", "Ferie", "2026-12-15", "2026-12-16");

        var soon = await alerts.UpcomingEventsAsync(15, default);
        Assert.Equal("Dentista", soon.Single().Title);
        Assert.Equal("Tra 10 minuti, alle 9:10", soon.Single().Body);
        Assert.Empty(await alerts.UpcomingEventsAsync(15, default));
    }
}
