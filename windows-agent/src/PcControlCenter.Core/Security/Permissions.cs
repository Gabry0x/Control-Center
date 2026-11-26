namespace PcControlCenter.Core.Security;

/// <summary>Well-known permissions. Plugins may only perform operations covered by permissions the user granted.</summary>
public static class Permissions
{
    public const string AppLaunch = "app.launch";
    public const string AppClose = "app.close";
    public const string ProcessRead = "process.read";
    public const string WebOpen = "web.open";
    public const string FilesOpen = "files.open";
    public const string AudioControl = "audio.control";
    public const string AudioRead = "audio.read";
    public const string MediaControl = "media.control";
    public const string HardwareRead = "hardware.read";
    public const string SystemPower = "system.power";
    public const string MacroRun = "macro.run";
    public const string PluginInvoke = "plugin.invoke";
    public const string GitRead = "git.read";
    public const string GitWrite = "git.write";
    public const string WindowControl = "window.control";
    public const string WebSearch = "web.search";
    public const string MessageSend = "message.send";
    public const string SmartHomeRead = "smarthome.read";
    public const string SmartHomeControl = "smarthome.control";

    public static readonly IReadOnlyDictionary<string, string> Descriptions = new Dictionary<string, string>
    {
        [AppLaunch] = "Start applications from the application catalog",
        [AppClose] = "Close running applications",
        [ProcessRead] = "Read the list of running processes",
        [WebOpen] = "Open web pages in the default browser",
        [FilesOpen] = "Open folders and documents",
        [AudioControl] = "Change system volume and audio profiles",
        [AudioRead] = "Read audio state",
        [MediaControl] = "Send media commands (play/pause/next) to players such as Spotify",
        [HardwareRead] = "Read CPU/GPU/RAM usage and temperatures",
        [SystemPower] = "Shut down, restart, sleep or lock the PC",
        [MacroRun] = "Run sequences of other actions",
        [PluginInvoke] = "Invoke actions provided by other modules",
        [GitRead] = "Read Git repository status, history and branches",
        [GitWrite] = "Create commits, branches and push to remotes",
        [WindowControl] = "List, focus, minimize, maximize and close application windows",
        [WebSearch] = "Search the web (the query is sent to the search engine) and read the result titles and links",
        [MessageSend] = "Prepare and send messages (WhatsApp) — every send needs your explicit confirmation",
        [SmartHomeRead] = "Read the state of smart lights, plugs and remotes on the local network",
        [SmartHomeControl] = "Switch smart lights and plugs, change colour and brightness, send IR/RF remote buttons",
    };
}
