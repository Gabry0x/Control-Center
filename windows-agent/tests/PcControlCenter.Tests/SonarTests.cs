using System.Net;
using PcControlCenter.Plugins.Audio;
using static PcControlCenter.Tests.J;

namespace PcControlCenter.Tests;

/// <summary>Sonar's local API, with responses captured from a real SteelSeries GG install.</summary>
public class SonarHttpApiTests
{
    private const string Volumes = """
        {"masters":{"stream":{},"classic":{"volume":1.0,"muted":false}},"devices":{"game":{"stream":{},"classic":{"volume":0.8,"muted":false}},
        "chatRender":{"stream":{},"classic":{"volume":1.0,"muted":true}},"chatCapture":{"stream":{},"classic":{"volume":1.0,"muted":false}},
        "media":{"stream":{},"classic":{"volume":0.5,"muted":false}},"aux":{"stream":{},"classic":{"volume":1.0,"muted":false}}}}
        """;
    private const string Selected = """
        [{"id":"e6979db3-3e00-4399-b58c-6f026c9ef6ba","name":"Custom","virtualAudioDevice":"game","data":{}},
         {"id":"13a5973b-88ba-435a-970b-6eb70f04efaf","name":"Broadcast Low Pitch","virtualAudioDevice":"chatCapture","data":{}}]
        """;

    private sealed class FakeGg(string sonarAddress = "http://127.0.0.1:62547") : HttpMessageHandler
    {
        public List<string> Puts { get; } = new();
        public List<string> Hosts { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            Hosts.Add(uri.Authority);
            if (request.Method == HttpMethod.Put) { Puts.Add(uri.AbsolutePath); return Ok("{}"); }
            return uri.AbsolutePath switch
            {
                "/subApps" => Ok("""{"subApps":{"sonar":{"isRunning":true,"metadata":{"webServerAddress":""" + "\"" + sonarAddress + "\"}}}}"),
                "/mode" => Ok("\"classic\""),
                "/volumeSettings/classic" => Ok(Volumes),
                "/configs/selected" => Ok(Selected),
                _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)),
            };
        }
        private static Task<HttpResponseMessage> Ok(string body) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
    }

    private static string CoreProps(string gg = "127.0.0.1:6327")
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("pcc-sonar-").FullName, "coreProps.json");
        File.WriteAllText(path, $$"""{"ggEncryptedAddress":"{{gg}}","address":"127.0.0.1:62422"}""");
        return path;
    }

    [Fact]
    public async Task Reads_mode_volumes_and_selected_presets()
    {
        var api = new SonarHttpApi(CoreProps(), new FakeGg());
        var s = await api.GetStateAsync(default);
        Assert.NotNull(s);
        Assert.Equal("classic", s!.Mode);
        Assert.Equal(1.0, s.Channels["master"].Volume);
        Assert.Equal(0.8, s.Channels["game"].Volume);
        Assert.True(s.Channels["chatRender"].Muted);
        Assert.Equal("Broadcast Low Pitch", s.Selected["chatCapture"].Name);
    }

    [Fact]
    public async Task Writes_use_the_classic_mixer_paths()
    {
        var gg = new FakeGg();
        var api = new SonarHttpApi(CoreProps(), gg);
        Assert.True(await api.SetVolumeAsync("game", 0.42, default));
        Assert.True(await api.SetMuteAsync("chatCapture", true, default));
        Assert.True(await api.SelectPresetAsync("e6979db3-3e00-4399-b58c-6f026c9ef6ba", default));
        Assert.False(await api.SelectPresetAsync("../../evil", default));
        Assert.Equal(new[] { "/volumeSettings/classic/game/Volume/0.42", "/volumeSettings/classic/chatCapture/Mute/true", "/configs/e6979db3-3e00-4399-b58c-6f026c9ef6ba/select" }, gg.Puts);
    }

    [Fact]
    public async Task Only_loopback_addresses_are_contacted()
    {
        var gg = new FakeGg(sonarAddress: "http://192.168.1.50:62547");
        Assert.Null(await new SonarHttpApi(CoreProps(), gg).GetStateAsync(default));
        Assert.DoesNotContain("192.168.1.50:62547", gg.Hosts);

        var remote = new FakeGg();
        Assert.Null(await new SonarHttpApi(CoreProps(gg: "10.0.0.2:6327"), remote).GetStateAsync(default));
        Assert.Empty(remote.Hosts);
    }

    [Fact]
    public async Task Missing_gg_means_unavailable()
    {
        Assert.Null(await new SonarHttpApi(Path.Combine(Path.GetTempPath(), "no-such-dir", "coreProps.json"), new FakeGg()).GetStateAsync(default));
    }
}

public class SonarPluginTests
{
    private sealed class FakeSonar : ISonarApi
    {
        public Dictionary<string, SonarChannelState> Channels { get; } = new()
        {
            ["master"] = new(1, false), ["game"] = new(0.42, false), ["chatRender"] = new(1, true), ["media"] = new(0.5, false), ["aux"] = new(1, false), ["chatCapture"] = new(0.9, false),
        };
        public List<SonarPreset> Presets { get; } = new()
        {
            new("e6979db3-3e00-4399-b58c-6f026c9ef6ba", "Custom", "game"),
            new("6194fe14-6c40-4ed4-a751-4e4e9fedb999", "FPS Footsteps", "game"),
            new("1bbb3cd9-701f-4e6d-a548-4dd2c242d50a", "Balanced", "chatCapture"),
        };
        public string SelectedGame { get; set; } = "e6979db3-3e00-4399-b58c-6f026c9ef6ba";
        public List<string> Calls { get; } = new();

        public Task<SonarState?> GetStateAsync(CancellationToken ct) => Task.FromResult<SonarState?>(new SonarState("classic", Channels,
            new Dictionary<string, SonarPreset> { ["game"] = Presets.Single(p => p.Id == SelectedGame) }));
        public Task<IReadOnlyList<SonarPreset>?> GetPresetsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<SonarPreset>?>(Presets);
        public Task<bool> SetVolumeAsync(string device, double volume, CancellationToken ct) { Calls.Add(FormattableString.Invariant($"vol {device} {volume}")); Channels[device] = Channels[device] with { Volume = volume }; return Task.FromResult(true); }
        public Task<bool> SetMuteAsync(string device, bool muted, CancellationToken ct) { Calls.Add($"mute {device} {muted}"); return Task.FromResult(true); }
        public Task<bool> SelectPresetAsync(string presetId, CancellationToken ct) { Calls.Add($"select {presetId}"); SelectedGame = presetId; return Task.FromResult(true); }
    }

    [Fact]
    public async Task Status_comes_from_the_sonar_mixer_when_gg_runs()
    {
        var h = new TestHost(sonar: new FakeSonar());
        var r = await h.Run("sonar.status");
        Assert.True(r.IsSuccess, r.Message);
        Assert.Equal("sonar", r.Data!["source"]!.ToString());
        Assert.Equal(42, r.Data!["channels"]!["gaming"]!["volume"]!.GetValue<int>());
        Assert.True(r.Data!["channels"]!["chat"]!["muted"]!.GetValue<bool>());
        Assert.Equal(100, r.Data!["channels"]!["master"]!["volume"]!.GetValue<int>());
        Assert.Equal("Custom", r.Data!["presets"]!["gaming"]!.ToString());
    }

    [Fact]
    public async Task Volume_mute_and_presets_go_through_the_api()
    {
        var sonar = new FakeSonar();
        var h = new TestHost(sonar: sonar);
        Assert.True((await h.Run("sonar.set_volume", O(("channel", "master"), ("level", 30)))).IsSuccess);
        Assert.True((await h.Run("sonar.mute", O(("channel", "microphone"), ("mute", true)))).IsSuccess);
        Assert.True((await h.Run("sonar.select_preset", O(("channel", "gaming"), ("preset", "fps footsteps")))).IsSuccess);
        Assert.Equal(ActionStatus.Failed, (await h.Run("sonar.select_preset", O(("channel", "gaming"), ("preset", "Balanced")))).Status); // a mic preset
        Assert.Equal(new[] { "vol master 0.3", "mute chatCapture True", "select 6194fe14-6c40-4ed4-a751-4e4e9fedb999" }, sonar.Calls);

        var list = await h.Run("sonar.list_presets", O(("channel", "gaming")));
        Assert.True(list.IsSuccess, list.Message);
        var names = list.Data!.AsArray().Select(p => p!["name"]!.ToString()).ToList();
        Assert.Equal(new[] { "Custom", "FPS Footsteps" }, names);
        Assert.True(list.Data!.AsArray().Single(p => p!["name"]!.ToString() == "FPS Footsteps")!["selected"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Master_needs_gg_when_falling_back_to_windows_devices()
    {
        var h = new TestHost();
        Assert.Equal(ActionStatus.Failed, (await h.Run("sonar.set_volume", O(("channel", "master"), ("level", 30)))).Status);
    }
}
