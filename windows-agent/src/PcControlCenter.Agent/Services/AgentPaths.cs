namespace PcControlCenter.Agent.Services;

public sealed class AgentOptions
{
    public int Port { get; set; } = 5287;
    public string DataDirectory { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PcControlCenter");
    public string AgentName { get; set; } = Environment.MachineName;
    public bool UseHttps { get; set; } = true;
}
