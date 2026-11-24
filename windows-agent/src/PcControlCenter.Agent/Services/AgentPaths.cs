namespace PcControlCenter.Agent.Services;

public sealed class AgentOptions
{
    public int Port { get; set; } = 5287;
    public string DataDirectory { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PcControlCenter");
    public string AgentName { get; set; } = Environment.MachineName;
    public bool UseHttps { get; set; } = true;
    /// <summary>Remote (Internet) access is off by default; enable only behind a VPN or a reverse proxy you control.</summary>
    public bool AllowRemoteNetworks { get; set; }
}
