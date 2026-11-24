using PcControlCenter.Core.Actions;
using PcControlCenter.Core.Plugins;
using PcControlCenter.Core.Security;
using PcControlCenter.Plugins.Integrations.Git;

namespace PcControlCenter.Agent.Services;

/// <summary>Runs auto-commit only when the user enabled it in the Git module configuration.</summary>
public sealed class AutoCommitService(PluginManager plugins, AutoCommitter committer, IAuditLog audit, ILogger<AutoCommitService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var last = DateTimeOffset.UtcNow;
        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            if (!plugins.IsEnabled(GitPlugin.PluginId)) continue;
            var config = plugins.GetConfiguration(GitPlugin.PluginId);
            if (config["autoCommit"]?.GetValue<bool>() != true) continue;
            var interval = config["autoCommitIntervalMinutes"] is System.Text.Json.Nodes.JsonValue iv ? (int)ParameterValidator.ToDouble(iv) : 60;
            if (DateTimeOffset.UtcNow - last < TimeSpan.FromMinutes(interval)) continue;
            last = DateTimeOffset.UtcNow;
            if (plugins.Check(GitPlugin.PluginId, new[] { Permissions.GitWrite }, null) is { } denied) { log.LogInformation("Auto-commit skipped: {Reason}", denied); continue; }
            try
            {
                var outcome = await committer.RunOnceAsync(config, stoppingToken);
                audit.Record(new AuditEntry(DateTimeOffset.UtcNow, Guid.NewGuid().ToString("N"), ActionSource.Automation, "git.auto_commit", "Auto-commit",
                    ActionStatus.Succeeded, outcome, 0, GitPlugin.PluginId, null));
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException)
            {
                audit.Record(new AuditEntry(DateTimeOffset.UtcNow, Guid.NewGuid().ToString("N"), ActionSource.Automation, "git.auto_commit", "Auto-commit",
                    ActionStatus.Failed, ex.Message, 0, GitPlugin.PluginId, null));
            }
        }
    }
}
