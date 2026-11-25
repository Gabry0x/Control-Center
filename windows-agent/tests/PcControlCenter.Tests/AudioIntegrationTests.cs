using PcControlCenter.Platform.Windows.Audio;
using PcControlCenter.Plugins.Audio;
using static PcControlCenter.Tests.J;

namespace PcControlCenter.Tests;

public class AudioIntegrationTests
{
    [Fact]
    public async Task Sonar_channels_are_found_by_their_windows_devices()
    {
        var h = new TestHost();
        var status = await h.Run("sonar.status");
        Assert.True(status.IsSuccess, status.Message);
        Assert.Equal("windows", status.Data!["source"]!.ToString());
        var channels = status.Data!["channels"]!;
        Assert.Equal("SteelSeries Sonar - Gaming", channels["gaming"]!["device"]!.ToString());
        Assert.NotNull(channels["media"]!["unavailable"]);
        Assert.NotNull(channels["master"]!["unavailable"]);
        Assert.Equal("SteelSeries Sonar - Microphone", channels["microphone"]!["device"]!.ToString());

        Assert.True((await h.Run("sonar.set_volume", O(("channel", "chat"), ("level", 40)))).IsSuccess);
        Assert.Equal(40, h.Mixer.Endpoints.Single(e => e.Id == "sc").Volume);
        Assert.Equal(ActionStatus.Failed, (await h.Run("sonar.set_volume", O(("channel", "media"), ("level", 40)))).Status);
    }

    [Theory]
    [InlineData(0, 100, 100)]
    [InlineData(-100, 100, 0)]
    [InlineData(100, 0, 100)]
    [InlineData(30, 70, 100)]
    public void Chatmix_balance(int balance, int gaming, int chat) => Assert.Equal((gaming, chat), SonarPlugin.Balance(balance));

    [Fact]
    public async Task Per_app_and_microphone_volume()
    {
        var h = new TestHost();
        Assert.True((await h.Run("spotify.set_volume", O(("level", 25)))).IsSuccess);
        Assert.Equal(25, h.Mixer.AppVolumes["Spotify"]);
        Assert.True((await h.Run("audio.set_app_volume", O(("application", "discord"), ("level", 60)))).IsSuccess);
        Assert.Equal(ActionStatus.Failed, (await h.Run("audio.set_app_volume", O(("application", "notrunning"), ("level", 60)))).Status);
        Assert.True((await h.Run("audio.mute_device", O(("flow", "input"), ("mode", "mute")))).IsSuccess);
        Assert.True(h.Mixer.Endpoints.Single(e => e.Id == "mic").Muted);
        Assert.True((await h.Run("audio.set_device_volume", O(("device", "USB"), ("flow", "input"), ("level", 90)))).IsSuccess);
        Assert.Equal(90, h.Mixer.Endpoints.Single(e => e.Id == "mic").Volume);
    }

    [Fact]
    public async Task Equalizer_writes_real_equalizer_apo_configuration()
    {
        var h = new TestHost();
        File.WriteAllText(Path.Combine(h.EqDir, "config.txt"), "Device: all\n");
        var r = await h.Run("equalizer.apply_preset", O(("preset", "bass boost")));
        Assert.True(r.IsSuccess, r.Message);
        var eq = File.ReadAllText(Path.Combine(h.EqDir, EqualizerApoBackend.IncludeFile));
        Assert.Contains("Preamp: -6.0 dB", eq);
        Assert.Contains("GraphicEQ: 31 6.0; 62 5.0; 125 4.0; 250 2.0; 500 0.0; 1000 0.0; 2000 0.0; 4000 0.0; 8000 0.0; 16000 0.0", eq);
        Assert.Contains("Include: " + EqualizerApoBackend.IncludeFile, File.ReadAllText(Path.Combine(h.EqDir, "config.txt")));

        // Applying twice does not duplicate the include line.
        await h.Run("equalizer.set_bands", O(("g1k", 3), ("g16k", -12)));
        Assert.Single(File.ReadAllLines(Path.Combine(h.EqDir, "config.txt")), l => l.StartsWith("Include:"));
        var status = await h.Run("equalizer.status");
        Assert.Equal(3, status.Data!["active"]!["g1k"]!.GetValue<double>());

        Assert.Equal(ActionStatus.Invalid, (await h.Run("equalizer.set_bands", O(("g31", 20)))).Status);

        Assert.True((await h.Run("equalizer.save_preset", O(("name", "Mine"), ("g62", 4)))).IsSuccess);
        Assert.True((await h.Run("equalizer.apply_preset", O(("preset", "mine")))).IsSuccess);
        Assert.Equal(ActionStatus.Failed, (await h.Run("equalizer.save_preset", O(("name", "Flat")))).Status);
        var del = await h.Run("equalizer.delete_preset", O(("name", "Mine")));
        Assert.Equal(ActionStatus.Succeeded, del.Status);

        Assert.True((await h.Run("equalizer.disable")).IsSuccess);
        Assert.Null(EqualizerApoBackend.Parse(File.ReadAllText(Path.Combine(h.EqDir, EqualizerApoBackend.IncludeFile))));
    }

    [Fact]
    public async Task Equalizer_reports_unavailable_when_apo_missing()
    {
        var backend = new EqualizerApoBackend(() => null);
        Assert.False(backend.GetStatus().Available);
        Assert.Throws<PlatformNotSupportedException>(() => backend.Apply(new double[10]));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task System_info_reports_disks_network_and_uptime()
    {
        var h = new TestHost();
        var r = await h.Run("system.info");
        Assert.True(r.IsSuccess, r.Message);
        Assert.True(r.Data!["uptimeSeconds"]!.GetValue<long>() > 0);
        Assert.NotEmpty(r.Data!["disks"]!.AsArray());
        Assert.Equal(Environment.MachineName, r.Data!["machineName"]!.ToString());
    }

    [Fact]
    public async Task Restart_application_closes_then_launches()
    {
        var h = new TestHost();
        Assert.True((await h.Run("application.restart", O(("application", "discord")))).IsSuccess);
        Assert.Equal("Discord", h.Apps.Closed.Single());
        Assert.Equal("discord", h.Apps.Launched.Single());
    }

    [Fact]
    public void Sonar_levels_come_from_the_channel_meters_and_master_is_the_loudest_output()
    {
        var mixer = new FakeMixer();
        mixer.Peaks["sg"] = 0.6f; mixer.Peaks["sc"] = 0.2f; mixer.Peaks["smic"] = 0.9f; mixer.Peaks["spk"] = 1f;
        var levels = SonarPlugin.Levels(mixer, SonarPlugin.FindChannels(mixer));
        Assert.Equal(0.6f, levels["gaming"]);
        Assert.Equal(0.2f, levels["chat"]);
        Assert.Equal(0.9f, levels["microphone"]);
        Assert.Equal(0.6f, levels["master"]); // the microphone and non-Sonar speakers do not count
        Assert.False(levels.ContainsKey("media"));
    }

    [Fact]
    public void Sonar_levels_are_empty_without_meters()
    {
        var mixer = new FakeMixer();
        Assert.Empty(SonarPlugin.Levels(mixer, SonarPlugin.FindChannels(mixer)));
    }
}
