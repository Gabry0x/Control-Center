using PcControlCenter.Plugins.Applications;
using PcControlCenter.Plugins.Audio;
using PcControlCenter.Plugins.Files;
using PcControlCenter.Plugins.Hardware;
using PcControlCenter.Plugins.Integrations.Git;
using PcControlCenter.Plugins.Media;
using PcControlCenter.Plugins.Power;
using PcControlCenter.Plugins.Web;

namespace PcControlCenter.Plugins;

public sealed record PlatformBundle(IApplicationService Apps, IShellOpener Shell, IAudioService Audio, IMediaKeyService MediaKeys,
    IPowerService Power, IHardwareMonitor Hardware, IGitRunner Git, ISystemInfoProvider SystemInfo, IAudioMixer Mixer, IEqualizerBackend Equalizer)
{
    public INowPlayingService NowPlaying { get; init; } = new UnsupportedNowPlaying();
    /// <summary>SteelSeries Sonar local API; null = only the Windows-device fallback.</summary>
    public ISonarApi? Sonar { get; init; }
    /// <summary>Executable icons for the phone (desktop build).</summary>
    public IAppIconService AppIcons { get; init; } = new UnsupportedAppIcons();
}

public static class BuiltinPlugins
{
    /// <param name="dataDirectory">Where plugins that keep their own data (equalizer presets) store it.</param>
    public static IReadOnlyList<IPlugin> Create(PlatformBundle p, string dataDirectory, LaunchTracker? tracker = null) => new IPlugin[]
    {
        new ApplicationsPlugin(p.Apps, tracker ?? new LaunchTracker(), p.AppIcons),
        new WebPlugin(p.Shell),
        new FilesPlugin(p.Shell),
        new AudioPlugin(p.Audio, p.Mixer),
        new SonarPlugin(p.Mixer, p.Sonar),
        new EqualizerPlugin(p.Equalizer, new EqualizerPresetStore(Path.Combine(dataDirectory, "equalizer-presets.json"))),
        new SpotifyPlugin(p.MediaKeys, p.Mixer, p.NowPlaying),
        new SystemPlugin(p.Power),
        new HardwarePlugin(p.Hardware, p.Apps, p.Audio, p.SystemInfo),
        new GitPlugin(p.Git),
    };
}
