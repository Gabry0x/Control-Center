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
    IPowerService Power, IHardwareMonitor Hardware, IGitRunner Git);

public static class BuiltinPlugins
{
    public static IReadOnlyList<IPlugin> Create(PlatformBundle p, LaunchTracker? tracker = null) => new IPlugin[]
    {
        new ApplicationsPlugin(p.Apps, tracker ?? new LaunchTracker()),
        new WebPlugin(p.Shell),
        new FilesPlugin(p.Shell),
        new AudioPlugin(p.Audio),
        new SpotifyPlugin(p.MediaKeys),
        new SystemPlugin(p.Power),
        new HardwarePlugin(p.Hardware, p.Apps, p.Audio),
        new GitPlugin(p.Git),
    };
}
