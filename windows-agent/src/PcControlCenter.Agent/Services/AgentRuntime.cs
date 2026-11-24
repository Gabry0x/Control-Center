using System.Reflection;
using PcControlCenter.Core.Plugins;

namespace PcControlCenter.Agent.Services;

public sealed class AgentRuntime(AgentOptions options, string agentId, string? certificateFingerprint)
{
    public string AgentId => agentId;
    public string? CertificateFingerprint => certificateFingerprint;

    public object Info() => new
    {
        name = options.AgentName,
        agentId,
        apiVersion = AgentInfo.ApiVersion,
        version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0",
        platform = AgentInfo.CurrentPlatform,
        certificateSha256 = certificateFingerprint,
    };

    public static string LoadOrCreateAgentId(string dataDirectory)
    {
        var path = Path.Combine(dataDirectory, "agent-id");
        if (File.Exists(path)) return File.ReadAllText(path).Trim();
        var id = Guid.NewGuid().ToString("N");
        File.WriteAllText(path, id);
        return id;
    }
}
