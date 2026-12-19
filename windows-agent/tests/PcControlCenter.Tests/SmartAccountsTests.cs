using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PcControlCenter.Plugins.SmartHome;

namespace PcControlCenter.Tests;

/// <summary>Account linking (Smart Life QR, TP-Link cloud list) and the sync that turns accounts + LAN search into devices.</summary>
public class SmartAccountsTests
{
    [Fact]
    public void Smart_life_request_signing_and_encryption_match_python_reference_values()
    {
        // Values computed with hashlib/hmac/cryptography in Python, following tuya-device-sharing-sdk.
        const string rid = "11111111-2222-3333-4444-555555555555";
        var hashKey = SmartLifeCloud.HashKey(rid, "refreshTOKEN");
        Assert.Equal("4f3bb5f1a1f89cb00669204f64084cd6", hashKey);
        var secret = SmartLifeCloud.RequestSecret(rid, hashKey);
        Assert.Equal("0888b0cf3d07d9c1", secret);
        var headers = new List<(string, string)>
        {
            ("X-appKey", SmartLifeCloud.ClientId), ("X-requestId", rid), ("X-sid", ""), ("X-time", "1700000000000"), ("X-token", "acc"),
        };
        Assert.Equal("c0f896b46c09497a41cf096eedc887cd8b579229f7bcd25ad22e2d3a1526fa69", SmartLifeCloud.Sign(hashKey, headers, "QENC", ""));
        var enc = SmartLifeCloud.Encrypt("{\"homeId\":42}", secret, "abcdefghijkl");
        Assert.Equal("YWJjZGVmZ2hpamtsOQdyAgNRWp6DbaoiOZqsyNwyYmz9LhdU+dO+BEA=", enc);
        Assert.Equal("{\"homeId\":42}", SmartLifeCloud.Decrypt(enc, secret));
        Assert.Equal("tuyaSmart--qrLogin?token=abc", SmartLifeCloud.QrText("abc"));
    }

    [Fact]
    public void Macs_aliases_and_arp_tables_are_parsed()
    {
        Assert.Equal("AA:BB:CC:DD:EE:0F", MacAddress.Normalize("aabbccddee0f"));
        Assert.Equal("AA:BB:CC:DD:EE:0F", MacAddress.Normalize("aa-bb-cc-dd-ee-0f"));
        Assert.Null(MacAddress.Normalize("not a mac"));
        Assert.Equal("Lampada studio", TapoCloud.DecodeAlias(Convert.ToBase64String(Encoding.UTF8.GetBytes("Lampada studio"))));
        Assert.Equal("Kasa", TapoCloud.DecodeAlias("Kasa"));

        var windows = "Interface: 192.168.1.10 --- 0x7\r\n  Internet Address      Physical Address      Type\r\n" +
                      "  192.168.1.1           00-11-22-33-44-55     dynamic\r\n  192.168.1.40          a0-b1-c2-d3-e4-f5     dynamic\r\n" +
                      "  192.168.1.255         ff-ff-ff-ff-ff-ff     static\r\n";
        var arp = LanScan.ParseArp(windows);
        Assert.Equal("192.168.1.40", arp["A0:B1:C2:D3:E4:F5"]);
        Assert.False(arp.ContainsKey("FF:FF:FF:FF:FF:FF"));
        var linux = "IP address       HW type     Flags       HW address            Mask     Device\n192.168.1.41     0x1         0x2         a0:b1:c2:d3:e4:f6     *        eth0\n";
        Assert.Equal("192.168.1.41", LanScan.ParseArp(linux)["A0:B1:C2:D3:E4:F6"]);

        var list = TapoCloud.Parse(JsonNode.Parse("""
            [{"deviceType":"SMART.TAPOPLUG","deviceMac":"A0B1C2D3E4F5","deviceModel":"P100","alias":"UHJlc2EgUEM="},
             {"deviceType":"SMART.TAPOBULB","deviceMac":"A0B1C2D3E4F7","deviceModel":"L530","alias":"TGFtcGFkYQ=="},
             {"deviceType":"SMART.IPCAMERA","deviceMac":"A0B1C2D3E4F8","deviceModel":"C200"}]
            """)!.AsArray());
        Assert.Equal(2, list.Count);
        Assert.Equal(("Presa PC", DeviceKinds.Plug, "A0:B1:C2:D3:E4:F5"), (list[0].Name, list[0].Kind, list[0].Mac));
        Assert.Equal(DeviceKinds.Light, list[1].Kind);
    }

    private sealed class LanDriver(string provider, params DiscoveredDevice[] found) : ISmartDriver
    {
        public string Provider => provider;
        public Task<DeviceState> GetStateAsync(SmartDevice d, CancellationToken ct) => Task.FromResult(new DeviceState { Online = true });
        public Task SetPowerAsync(SmartDevice d, bool on, CancellationToken ct) => Task.CompletedTask;
        public Task SetBrightnessAsync(SmartDevice d, int percent, CancellationToken ct) => Task.CompletedTask;
        public Task SetColorAsync(SmartDevice d, Rgb color, CancellationToken ct) => Task.CompletedTask;
        public Task SetColorTempAsync(SmartDevice d, int kelvin, CancellationToken ct) => Task.CompletedTask;
        public Task<IReadOnlyList<DiscoveredDevice>> DiscoverAsync(TimeSpan window, CancellationToken ct) => Task.FromResult<IReadOnlyList<DiscoveredDevice>>(found);
    }

    /// <summary>Fake Smart Life and TP-Link clouds. Smart Life replies are encrypted with the request's own secret.</summary>
    private sealed class FakeClouds : HttpMessageHandler
    {
        public bool Approved;
        public readonly List<string> Paths = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var url = req.RequestUri!;
            lock (Paths) Paths.Add(url.Host + url.AbsolutePath);
            if (url.Host == "apigw.iotbing.com")
            {
                Assert.Contains("clientid=" + SmartLifeCloud.ClientId, url.Query);
                Assert.Contains("usercode=ABC123", url.Query);
                if (req.Method == HttpMethod.Post) return Json("""{"success":true,"result":{"qrcode":"QRTOKEN"}}""");
                return Json(Approved
                    ? """{"success":true,"t":4102444800000,"result":{"access_token":"acc","refresh_token":"ref","expire_time":7200,"uid":"u1","endpoint":"https://apigw.tuyaeu.com","username":"gabry@example.com"}}"""
                    : """{"success":false,"msg":"waiting"}""");
            }
            if (url.Host == "apigw.tuyaeu.com")
            {
                var rid = req.Headers.GetValues("X-requestId").Single();
                Assert.Equal("acc", req.Headers.GetValues("X-token").Single());
                var hashKey = SmartLifeCloud.HashKey(rid, "ref");
                var secret = SmartLifeCloud.RequestSecret(rid, hashKey);
                var enc = url.Query.StartsWith("?encdata=") ? Uri.UnescapeDataString(url.Query["?encdata=".Length..]) : "";
                var headers = new[] { "X-appKey", "X-requestId", "X-sid", "X-time", "X-token" }
                    .Select(n => (n, req.Headers.TryGetValues(n, out var v) ? v.Single() : "")).ToList();
                Assert.Equal(SmartLifeCloud.Sign(hashKey, headers, enc, ""), req.Headers.GetValues("X-sign").Single());
                string result = url.AbsolutePath switch
                {
                    "/v1.0/m/life/users/homes" => """[{"ownerId":"42","name":"Casa"}]""",
                    "/v1.0/m/life/ha/home/devices" when SmartLifeCloud.Decrypt(enc, secret) == "{\"homeId\":\"42\"}" =>
                        """[{"id":"bf01","name":"Lampada salotto","local_key":"0123456789abcdef","category":"dj","product_name":"Smart bulb"}, {"id":"bf02","name":"Presa garage","local_key":"fedcba9876543210","category":"cz"}]""",
                    _ when url.AbsolutePath.EndsWith("/specifications") =>
                        """{"functions":[{"code":"switch_led","dp_id":20},{"code":"bright_value_v2","dp_id":22}],"status":[]}""",
                    _ => throw new InvalidOperationException("unexpected " + url),
                };
                return Json(new JsonObject { ["success"] = true, ["result"] = SmartLifeCloud.Encrypt(result, secret) }.ToJsonString());
            }
            if (url.Host.EndsWith("tplinkcloud.com"))
            {
                var body = JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!;
                return Json(body["method"]!.ToString() == "login"
                    ? """{"error_code":0,"result":{"token":"tok"}}"""
                    : """
                      {"error_code":0,"result":{"deviceList":[
                        {"deviceType":"SMART.TAPOPLUG","deviceMac":"A0B1C2D3E4F5","deviceModel":"P100","alias":"UHJlc2EgUEM="},
                        {"deviceType":"SMART.TAPOBULB","deviceMac":"A0B1C2D3E4F7","deviceModel":"L530","alias":"TGFtcGFkYQ=="},
                        {"deviceType":"SMART.TAPOPLUG","deviceMac":"A0B1C2D3E4F9","deviceModel":"P110","alias":"U3BlbnRh"}]}}
                      """);
            }
            throw new InvalidOperationException("unexpected host " + url);
        }

        private static HttpResponseMessage Json(string s) => new(HttpStatusCode.OK) { Content = new StringContent(s, Encoding.UTF8, "application/json") };
    }

    [Fact]
    public async Task Linking_smart_life_by_qr_then_sync_adds_every_reachable_device_and_keeps_names()
    {
        var clouds = new FakeClouds();
        var vault = new InMemorySecretVault();
        var drivers = new ISmartDriver[]
        {
            new LanDriver(Providers.Tuya,
                new DiscoveredDevice { Provider = Providers.Tuya, Host = "192.168.1.30", TuyaId = "bf01", TuyaVersion = "3.4" },
                new DiscoveredDevice { Provider = Providers.Tuya, Host = "192.168.1.31", TuyaId = "bf99" }),
            new LanDriver(Providers.Tapo,
                new DiscoveredDevice { Provider = Providers.Tapo, Host = "192.168.1.40", Mac = "A0:B1:C2:D3:E4:F5", Kind = DeviceKinds.Plug }),
            new LanDriver(Providers.MagicHome,
                new DiscoveredDevice { Provider = Providers.MagicHome, Host = "192.168.1.50", Mac = "AA:BB:CC:00:11:22", Name = "Magic Home 1122", Model = "AK001-ZJ2147" }),
            new LanDriver(Providers.Broadlink,
                new DiscoveredDevice { Provider = Providers.Broadlink, Host = "192.168.1.60", Mac = "11:22:33:44:55:66", Name = "RM4 mini", DevType = 0x520B, Kind = DeviceKinds.Remote }),
        };
        var resolved = new List<string>();
        var svc = new SmartHomeService(new SmartDeviceStore(null), vault, drivers, () => new HttpClient(clouds, disposeHandler: false),
            (macs, _) => { resolved.AddRange(macs); return Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string> { ["A0:B1:C2:D3:E4:F7"] = "192.168.1.41" }); });

        // A Magic Home already added by hand keeps its name and gets its new IP.
        svc.Save(new SmartDeviceInput { Name = "Striscia LED", Provider = Providers.MagicHome, Host = "192.168.1.99", Mac = "aa-bb-cc-00-11-22" });

        await Assert.ThrowsAsync<ArgumentException>(() => svc.StartSmartLifeLoginAsync("no", CancellationToken.None));
        Assert.Equal("tuyaSmart--qrLogin?token=QRTOKEN", await svc.StartSmartLifeLoginAsync(" ABC123 ", CancellationToken.None));
        Assert.True(svc.Accounts()["smartLife"]!["pending"]!.GetValue<bool>());
        Assert.False(await svc.PollSmartLifeLoginAsync(CancellationToken.None));
        clouds.Approved = true;
        Assert.True(await svc.PollSmartLifeLoginAsync(CancellationToken.None));
        Assert.True(svc.Accounts()["smartLife"]!["configured"]!.GetValue<bool>());
        Assert.DoesNotContain("acc", svc.Accounts().ToJsonString()); // tokens never leave the PC
        svc.SetTapoAccount(new TapoAccountInput("gabry@example.com", "pw"));

        var r = await svc.SyncAsync(CancellationToken.None);
        var added = r["added"]!.AsArray().Select(n => n!.ToString()).ToList();
        // "Presa garage" is not on the LAN: with the Smart Life account it is added anyway, reached through the cloud.
        Assert.Equal(new[] { "Lampada salotto", "Presa garage", "Presa PC", "Lampada", "RM4 mini" }, added);
        Assert.Equal(new[] { "Striscia LED" }, r["updated"]!.AsArray().Select(n => n!.ToString()));
        Assert.Equal(new[] { "Spenta" }, r["notOnLan"]!.AsArray().Select(n => n!.ToString()));
        Assert.Single(r["needs"]!.AsArray()); // the Tuya device of another account, without a key
        Assert.Empty(r["errors"]!.AsArray());
        Assert.Equal(new[] { "A0:B1:C2:D3:E4:F7", "A0:B1:C2:D3:E4:F9" }, resolved);

        var tuya = svc.Devices.Single(d => d.Name == "Lampada salotto");
        Assert.Equal(("192.168.1.30", "3.4", DeviceKinds.Light, "20", "1000"), (tuya.Host, tuya.TuyaVersion, tuya.Kind, tuya.Dps!["power"], tuya.Dps["scale"]));
        Assert.Equal("0123456789abcdef", vault.Get(SecretKeys.TuyaLocalKey("bf01")));
        Assert.Equal("fedcba9876543210", vault.Get(SecretKeys.TuyaLocalKey("bf02"))); // ready when it shows up on the LAN
        Assert.Equal("", svc.Devices.Single(d => d.Name == "Presa garage").Host);
        Assert.Equal(("192.168.1.41", DeviceKinds.Light), svc.Devices.Single(d => d.Name == "Lampada") is var l ? (l.Host, l.Kind) : default);
        Assert.Equal("192.168.1.50", svc.Devices.Single(d => d.Name == "Striscia LED").Host);
        Assert.Equal(0x520B, svc.Devices.Single(d => d.Name == "RM4 mini").DevType);

        // A second sync changes nothing and adds no duplicates.
        var again = await svc.SyncAsync(CancellationToken.None);
        Assert.Empty(again["added"]!.AsArray());
        Assert.Empty(again["updated"]!.AsArray());
        Assert.Equal(6, svc.Devices.Count);

        svc.ClearAccount("smartlife");
        Assert.False(svc.Accounts()["smartLife"]!["configured"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Sync_reports_cloud_errors_without_losing_the_lan_devices()
    {
        var vault = new InMemorySecretVault();
        var http = new FailingHandler();
        var svc = new SmartHomeService(new SmartDeviceStore(null), vault,
            new ISmartDriver[] { new LanDriver(Providers.MagicHome, new DiscoveredDevice { Provider = Providers.MagicHome, Host = "192.168.1.50", Mac = "AA:BB:CC:00:11:22", Name = "Magic Home 1122" }) },
            () => new HttpClient(http, disposeHandler: false), (_, _) => Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>()));
        svc.SetTapoAccount(new TapoAccountInput("gabry@example.com", "wrong"));
        var r = await svc.SyncAsync(CancellationToken.None);
        Assert.Equal(new[] { "Magic Home 1122" }, r["added"]!.AsArray().Select(n => n!.ToString()));
        Assert.Contains("password errate", r["errors"]![0]!.ToString());
    }

    private sealed class FailingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"error_code":-20601,"msg":"Incorrect email or password"}""") });
    }
}
