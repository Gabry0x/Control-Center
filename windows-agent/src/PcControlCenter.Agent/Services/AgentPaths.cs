namespace PcControlCenter.Agent.Services;

public sealed class AgentOptions
{
    public int Port { get; set; } = 5287;
    public string DataDirectory { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PcControlCenter");
    public string AgentName { get; set; } = Environment.MachineName;
    public bool UseHttps { get; set; } = true;
    /// <summary>Remote (Internet) access is off by default; enable only behind a VPN or a reverse proxy you control.</summary>
    public bool AllowRemoteNetworks { get; set; }
    /// <summary>Checks the GitHub releases and downloads updates for the agent and the Android app.</summary>
    public bool AutoUpdate { get; set; } = true;
    public string UpdateRepository { get; set; } = "Gabry0x/Control-Center";
    public double UpdateCheckHours { get; set; } = 6;
    /// <summary>LibreHardwareMonitor's web server (Options → Remote Web Server → Run): temperatures, fans, voltages.</summary>
    public string LibreHardwareMonitorUrl { get; set; } = "http://localhost:8085/data.json";
    /// <summary>The always-on agent on a Linux server: Aurora lives here, the main PC does what only it can do.</summary>
    public bool Server { get; set; }
    /// <summary>Address of this machine in the pairing QR code; empty = the first home-network address.</summary>
    public string? PublicHost { get; set; }
    /// <summary>Extra switches for the browser Aurora drives (space separated).</summary>
    public string? BrowserArguments { get; set; }
    /// <summary>On the server: the browser closes after this many minutes without use (0 = never).</summary>
    public int BrowserIdleMinutes { get; set; } = 10;
    /// <summary>The noVNC web page and the local VNC server that show that browser on the server.</summary>
    public string NoVncDirectory { get; set; } = "/usr/share/novnc";
    public int VncPort { get; set; } = 5900;
    /// <summary>Where Velxio answers, for the button on the server's chooser page.</summary>
    public string? VelxioUrl { get; set; }
}
