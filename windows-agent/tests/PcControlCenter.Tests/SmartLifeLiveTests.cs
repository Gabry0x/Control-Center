using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Jarvis;
using PcControlCenter.Plugins.SmartHome;
using static PcControlCenter.Tests.J;

namespace PcControlCenter.Tests;

/// <summary>
/// Aurora and the Smart Life account: live values of every device (thermostats, sensors, devices off the LAN), any
/// setting by code, scenes, and the account as a fallback when the LAN doesn't answer.
/// </summary>
public class SmartLifeLiveTests
{
    /// <summary>The Smart Life API as the sharing SDK sees it: encrypted query/body, signed headers, encrypted results.</summary>
    private sealed class FakeSmartLife : HttpMessageHandler
    {
        public readonly List<(string Path, JsonNode? Body)> Posts = new();   public int Refreshes;

        public const string Devices = """
            [{"id":"th1","name":"Termostato","category":"wk","online":true,"local_key":"0123456789abcdef",
              "status":[{"code":"switch","value":true},{"code":"temp_set","value":210},{"code":"temp_current","value":195},{"code":"mode","value":"manual"}]},
             {"id":"se1","name":"Sensore camera","category":"wsdcg","online":true,"local_key":"0123456789abcdee",
              "status":[{"code":"va_temperature","value":203},{"code":"va_humidity","value":55},{"code":"battery_percentage","value":80}]},
             {"id":"de1","name":"Deumidificatore","category":"cs","online":true,"local_key":"0123456789abcded",
              "status":[{"code":"switch","value":true},{"code":"colour_data","value":"0000000000000000000000000000000000000000000000"}]},
             {"id":"bf01","name":"Lampada salotto","category":"dj","online":true,"local_key":"0123456789abcdec","status":[{"code":"switch_led","value":false},
              {"code":"work_mode","value":"white"},{"code":"bright_value_v2","value":1000},{"code":"temp_value_v2","value":0},{"code":"colour_data_v2","value":"{\"h\":0,\"s\":1000,\"v\":1000}"}]},
             {"id":"off1","name":"Presa cantina","category":"cz","online":false,"local_key":"0123456789abcdeb","status":[{"code":"switch_1","value":false}]}]
            """;

        private static string Spec(string id) => id switch
        {
            "th1" => """
                {"category":"wk","functions":[
                  {"code":"switch","type":"Boolean","values":"{}"},
                  {"code":"temp_set","dp_id":2,"type":"Integer","values":"{\"unit\":\"℃\",\"min\":50,\"max\":350,\"scale\":1,\"step\":5}"},
                  {"code":"mode","type":"Enum","values":"{\"range\":[\"auto\",\"manual\",\"holiday\"]}"}],
                 "status":[{"code":"temp_current","type":"Integer","values":"{\"unit\":\"℃\",\"min\":0,\"max\":500,\"scale\":1}"},
                  {"code":"temp_set","type":"Integer","values":"{\"unit\":\"℃\",\"min\":50,\"max\":350,\"scale\":1,\"step\":5}"}]}
                """,
            "se1" => """
                {"category":"wsdcg","functions":[],"status":[
                  {"code":"va_temperature","type":"Integer","values":"{\"unit\":\"℃\",\"scale\":1}"},
                  {"code":"va_humidity","type":"Integer","values":"{\"unit\":\"%\",\"scale\":0}"},
                  {"code":"battery_percentage","type":"Integer","values":"{\"unit\":\"%\"}"}]}
                """,
            _ => """{"functions":[{"code":"switch","type":"Boolean","values":"{}"},{"code":"switch_led","type":"Boolean","values":"{}"}],"status":[]}""",
        };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var url = req.RequestUri!;
            Assert.Equal("apigw.tuyaeu.com", url.Host);
            var rid = req.Headers.GetValues("X-requestId").Single();
            var hashKey = SmartLifeCloud.HashKey(rid, "ref");
            var secret = SmartLifeCloud.RequestSecret(rid, hashKey);
            var query = url.Query.StartsWith("?encdata=") ? Uri.UnescapeDataString(url.Query["?encdata=".Length..]) : "";
            var bodyEnc = req.Content is null ? "" : JsonNode.Parse(await req.Content.ReadAsStringAsync(ct))!["encdata"]!.ToString();
            var headers = new[] { "X-appKey", "X-requestId", "X-sid", "X-time", "X-token" }
                .Select(n => (n, req.Headers.TryGetValues(n, out var v) ? v.Single() : "")).ToList();
            Assert.Equal(SmartLifeCloud.Sign(hashKey, headers, query, bodyEnc), req.Headers.GetValues("X-sign").Single());
            var path = url.AbsolutePath;
            if (req.Method == HttpMethod.Post)
            {
                lock (Posts) Posts.Add((path, JsonNode.Parse(SmartLifeCloud.Decrypt(bodyEnc, secret))));
                return Json(new JsonObject { ["success"] = true, ["result"] = SmartLifeCloud.Encrypt("true", secret) }.ToJsonString());
            }
            if (path.StartsWith("/v1.0/m/token/"))
            {
                Interlocked.Increment(ref Refreshes);
                await Task.Delay(50, ct); // long enough for the other reads to arrive
            }
            string result = path switch
            {
                _ when path.StartsWith("/v1.0/m/token/") => """{"accessToken":"acc2","refreshToken":"ref","expireTime":7200,"uid":"u1"}""",
                "/v1.0/m/life/users/homes" => """[{"ownerId":"42","name":"Casa"}]""",
                "/v1.0/m/life/ha/home/devices" => Devices,
                "/v1.0/m/scene/ha/home/scenes" => """[{"scene_id":"sc1","name":"Buonanotte","enabled":true},{"scene_id":"sc2","name":"Vecchio","enabled":false}]""",
                _ when path.EndsWith("/specifications") => Spec(path.Split('/')[^2]),
                _ => throw new InvalidOperationException("unexpected " + url),
            };
            return Json(new JsonObject { ["success"] = true, ["result"] = SmartLifeCloud.Encrypt(result, secret) }.ToJsonString());
        }

        private static HttpResponseMessage Json(string s) => new(HttpStatusCode.OK) { Content = new StringContent(s, Encoding.UTF8, "application/json") };
    }

    /// <summary>A Tuya LAN driver whose devices never answer (new IP, unplugged…).</summary>
    private sealed class DeadLan : ISmartDriver
    {
        public string Provider => Providers.Tuya;
        public Task<DeviceState> GetStateAsync(SmartDevice d, CancellationToken ct) => throw new IOException("timeout");
        public Task SetPowerAsync(SmartDevice d, bool on, CancellationToken ct) => throw new SmartHomeException("Il dispositivo Tuya non ha risposto");
        public Task SetBrightnessAsync(SmartDevice d, int percent, CancellationToken ct) => Task.Delay(Timeout.Infinite, ct); // hangs until the timeout
        public Task SetColorAsync(SmartDevice d, Rgb color, CancellationToken ct) => throw new IOException("unreachable");
        public Task SetColorTempAsync(SmartDevice d, int kelvin, CancellationToken ct) => throw new IOException("unreachable");
        public Task<IReadOnlyList<DiscoveredDevice>> DiscoverAsync(TimeSpan window, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<DiscoveredDevice>>(Array.Empty<DiscoveredDevice>());
    }

    private static (TestHost Host, SmartHomeService Service, FakeSmartLife Cloud) Setup(bool linked = true)
    {
        var cloud = new FakeSmartLife();
        var vault = new InMemorySecretVault();
        if (linked)
            vault.Set(SecretKeys.SmartLifeTokens, SmartLifeCloud.SerializeTokens(
                new SmartLifeCloud.Tokens("acc", "ref", DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeMilliseconds(), "u1", "https://apigw.tuyaeu.com", null, "gabry")));
        var svc = new SmartHomeService(new SmartDeviceStore(null), vault, new ISmartDriver[] { new DeadLan() }, () => new HttpClient(cloud, disposeHandler: false),
            (_, _) => Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>()));
        return (new TestHost(smartHome: svc), svc, cloud);
    }

    [Fact]
    public async Task Parallel_reads_with_an_expired_token_refresh_it_once()
    {
        var cloud = new FakeSmartLife();
        var vault = new InMemorySecretVault();
        vault.Set(SecretKeys.SmartLifeTokens, SmartLifeCloud.SerializeTokens(
            new SmartLifeCloud.Tokens("acc", "ref", 0, "u1", "https://apigw.tuyaeu.com", null, "gabry")));
        var svc = new SmartHomeService(new SmartDeviceStore(null), vault, new ISmartDriver[] { new DeadLan() }, () => new HttpClient(cloud, disposeHandler: false));

        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => svc.SmartLifeOverviewAsync(null, CancellationToken.None)));

        Assert.Equal(1, cloud.Refreshes);
        Assert.Equal("acc2", SmartLifeCloud.DeserializeTokens(vault.Get(SecretKeys.SmartLifeTokens))!.AccessToken);
    }

    [Fact]
    public async Task Aurora_reads_temperatures_and_states_of_every_smart_life_device()
    {
        var (h, _, _) = Setup();
        var r = await h.Run("smarthome.smartlife_status");
        Assert.True(r.IsSuccess, r.Message);
        var list = r.Data!.AsArray();
        Assert.Equal(5, list.Count);
        var th = list.Single(d => d!["name"]!.ToString() == "Termostato")!;
        Assert.Equal("termostato", th["kind"]!.ToString());
        Assert.Equal("19,5 °C", th["values"]!["temp_current"]!.ToString());
        Assert.Equal("21 °C", th["values"]!["temp_set"]!.ToString());
        Assert.Equal("acceso", th["values"]!["switch"]!.ToString());
        Assert.Equal("manual", th["values"]!["mode"]!.ToString());
        Assert.Null(th["settable"]); // only for a single device, to keep the list short
        var sensor = list.Single(d => d!["name"]!.ToString() == "Sensore camera")!;
        Assert.Equal(("20,3 °C", "55 %"), (sensor["values"]!["va_temperature"]!.ToString(), sensor["values"]!["va_humidity"]!.ToString()));
        Assert.Null(list.Single(d => d!["name"]!.ToString() == "Deumidificatore")!["values"]!["colour_data"]); // long blobs are left out

        var one = (await h.Run("smarthome.smartlife_status", O(("device", "termostato")))).Data!.AsArray().Single()!;
        var settable = one["settable"]!.AsArray().Select(n => n!.ToString()).ToList();
        Assert.Contains("temp_set: 5–35 °C", settable);
        Assert.Contains("mode: auto|manual|holiday", settable);

        // The quick answer to "che temperatura c'è in casa?" without the AI.
        Assert.Equal(IntentKind.HomeTemperature, IntentRouter.Route("che temperatura c'è in casa?")?.Kind);
        Assert.Equal(IntentKind.HomeTemperature, IntentRouter.Route("Quanti gradi ci sono in casa")?.Kind);
        Assert.NotEqual(IntentKind.HomeTemperature, IntentRouter.Route("che temperatura ha la CPU")?.Kind);
        Assert.Equal("In casa: Termostato 19,5 °C (impostato 21 °C), Sensore camera 20,3 °C e umidità 55 %.", JarvisAssistant.HomeTemperatures(r.Data));
    }

    [Fact]
    public async Task Aurora_sets_any_value_in_readable_units_and_checks_ranges()
    {
        var (h, _, cloud) = Setup();
        var r = await h.Run("smarthome.smartlife_set", O(("device", "Termostato"), ("code", "temp_set"), ("value", "21,5")));
        Assert.True(r.IsSuccess, r.Message);
        Assert.Equal("Termostato: temp_set a 21,5 °C", r.Message);
        var (path, body) = cloud.Posts.Single();
        Assert.Equal("/v1.1/m/thing/th1/commands", path);
        Assert.Equal("""{"commands":[{"code":"temp_set","value":215}]}""", body!.ToJsonString());

        Assert.True((await h.Run("smarthome.smartlife_set", O(("device", "termostato"), ("code", "MODE"), ("value", "Auto")))).IsSuccess);
        Assert.Equal("auto", cloud.Posts[^1].Body!["commands"]![0]!["value"]!.ToString());

        var tooHot = await h.Run("smarthome.smartlife_set", O(("device", "Termostato"), ("code", "temp_set"), ("value", "40")));
        Assert.False(tooHot.IsSuccess);
        Assert.Contains("5–35 °C", tooHot.Message);
        Assert.Contains("holiday", (await h.Run("smarthome.smartlife_set", O(("device", "Termostato"), ("code", "mode"), ("value", "turbo")))).Message);
        Assert.Contains("Impostabili", (await h.Run("smarthome.smartlife_set", O(("device", "Termostato"), ("code", "temp_current"), ("value", "20")))).Message);
        Assert.Contains("Dispositivi:", (await h.Run("smarthome.smartlife_set", O(("device", "Frigo"), ("code", "switch"), ("value", "true")))).Message);
        Assert.Equal(2, cloud.Posts.Count); // nothing sent for the refused ones
    }

    [Fact]
    public async Task Power_goes_through_smart_life_for_devices_off_the_lan_or_not_answering()
    {
        var (h, svc, cloud) = Setup();
        // Never synced locally: found in the account by name.
        var r = await h.Run("smarthome.power", O(("device", "deumidificatore"), ("on", false)));
        Assert.True(r.IsSuccess, r.Message);
        Assert.Contains("via Smart Life", r.Message);
        Assert.Equal(("/v1.1/m/thing/de1/commands", """{"commands":[{"code":"switch","value":false}]}"""), (cloud.Posts[^1].Path, cloud.Posts[^1].Body!.ToJsonString()));

        // Saved on the LAN but not answering: same command through the account, by Tuya id.
        svc.Save(new SmartDeviceInput { Name = "Lampada", Provider = Providers.Tuya, Host = "192.168.1.30", TuyaId = "bf01" });
        r = await h.Run("smarthome.power", O(("device", "Lampada"), ("on", true)));
        Assert.True(r.IsSuccess, r.Message);
        Assert.Equal(("/v1.1/m/thing/bf01/commands", """{"commands":[{"code":"switch_led","value":true}]}"""), (cloud.Posts[^1].Path, cloud.Posts[^1].Body!.ToJsonString()));
    }

    [Fact]
    public async Task Without_the_account_power_errors_stay_local_and_reads_ask_to_link_it()
    {
        var (h, svc, cloud) = Setup(linked: false);
        var r = await h.Run("smarthome.power", O(("device", "deumidificatore"), ("on", false)));
        Assert.False(r.IsSuccess);
        Assert.Contains("Nessun dispositivo", r.Message);
        Assert.Contains("collegalo", (await h.Run("smarthome.smartlife_status")).Message);
        Assert.Empty(cloud.Posts);
    }

    [Fact]
    public async Task Scenes_are_listed_and_started_by_name()
    {
        var (h, _, cloud) = Setup();
        Assert.Equal("Buonanotte", (await h.Run("smarthome.smartlife_scenes")).Message); // disabled ones are hidden
        var r = await h.Run("smarthome.smartlife_scene", O(("scene", "buonanotte")));
        Assert.True(r.IsSuccess, r.Message);
        Assert.Equal(("/v1.0/m/scene/ha/trigger", """{"homeId":"42","sceneId":"sc1"}"""), (cloud.Posts[^1].Path, cloud.Posts[^1].Body!.ToJsonString()));
        Assert.Contains("Scenari: Buonanotte", (await h.Run("smarthome.smartlife_scene", O(("scene", "festa")))).Message);
    }

    [Fact]
    public async Task Smart_life_lights_off_the_lan_show_their_real_state_and_take_every_command_through_the_account()
    {
        var (h, svc, cloud) = Setup();
        svc.Save(new SmartDeviceInput { Name = "Lampada", Provider = Providers.Tuya, Host = "192.168.1.30", TuyaId = "bf01" });
        svc.Save(new SmartDeviceInput { Name = "Cantina", Provider = Providers.Tuya, Host = "", TuyaId = "off1" }); // account only, no LAN address

        // The LAN doesn't answer, the account does: no more "non risponde" for a lamp Smart Life sees online.
        var list = (await h.Run("smarthome.devices")).Data!.AsArray();
        var lamp = list.Single(d => d!["name"]!.ToString() == "Lampada")!["state"]!;
        Assert.True(lamp["online"]!.GetValue<bool>());
        Assert.False(lamp["on"]!.GetValue<bool>());
        Assert.Equal(100, lamp["brightness"]!.GetValue<int>());
        Assert.Equal(2700, lamp["colorTemp"]!.GetValue<int>());
        Assert.Contains("color", lamp["capabilities"]!.AsArray().Select(n => n!.ToString()));
        var cellar = list.Single(d => d!["name"]!.ToString() == "Cantina")!["state"]!;
        Assert.False(cellar["online"]!.GetValue<bool>());
        Assert.Contains("offline in Smart Life", cellar["error"]!.ToString());

        // Toggle reads the state from the account, then switches on through it.
        var r = await h.Run("smarthome.power", O(("device", "Lampada")));
        Assert.True(r.IsSuccess, r.Message);
        Assert.Equal("""{"commands":[{"code":"switch_led","value":true}]}""", cloud.Posts[^1].Body!.ToJsonString());

        r = await h.Run("smarthome.brightness", O(("device", "Lampada"), ("level", 1)));
        Assert.True(r.IsSuccess, r.Message);
        Assert.Equal("""{"commands":[{"code":"switch_led","value":true},{"code":"bright_value_v2","value":10}]}""", cloud.Posts[^1].Body!.ToJsonString());

        r = await h.Run("smarthome.color", O(("device", "Lampada"), ("color", "#0000FF")));
        Assert.True(r.IsSuccess, r.Message);
        Assert.Contains("\"work_mode\",\"value\":\"colour\"", cloud.Posts[^1].Body!.ToJsonString());
        Assert.Contains("{\\u0022h\\u0022:240", cloud.Posts[^1].Body!.ToJsonString());

        r = await h.Run("smarthome.color_temp", O(("device", "Lampada"), ("kelvin", 6500)));
        Assert.True(r.IsSuccess, r.Message);
        Assert.Equal("""{"commands":[{"code":"switch_led","value":true},{"code":"work_mode","value":"white"},{"code":"temp_value_v2","value":1000}]}""", cloud.Posts[^1].Body!.ToJsonString());

        // A device Smart Life sees offline gets a clear reason, and nothing is sent.
        var posts = cloud.Posts.Count;
        r = await h.Run("smarthome.power", O(("device", "Cantina"), ("on", true)));
        Assert.False(r.IsSuccess);
        Assert.Contains("interruttore", r.Message);
        Assert.Equal(posts, cloud.Posts.Count);
    }

    [Fact]
    public void Thermostats_are_not_synced_as_local_plugs()
    {
        // "spegni tutto" switches off every local light and plug: the heating must not be one of them.
        Assert.True(SmartLifeThings.IsThermostat("wk"));
        Assert.True(SmartLifeThings.IsThermostat("wkf"));
        Assert.False(SmartLifeThings.IsThermostat("cz"));
    }
}
