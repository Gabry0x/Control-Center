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
}
