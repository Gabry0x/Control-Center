using System.Text.Json;
using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Security;

namespace PcControlCenter.Agent.Services;

public sealed class SecuritySettingsStore(string dataDirectory)
{
    private readonly string _path = Path.Combine(dataDirectory, "security.json");

    public SecurityOptions Load() =>
        File.Exists(_path) ? JsonSerializer.Deserialize<SecurityOptions>(File.ReadAllText(_path), JsonOptions.Default) ?? new() : new();

    public void Save(SecurityOptions options) => File.WriteAllText(_path, JsonSerializer.Serialize(options, JsonOptions.Indented));
}
