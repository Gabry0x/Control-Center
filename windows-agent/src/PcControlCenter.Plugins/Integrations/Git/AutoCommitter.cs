namespace PcControlCenter.Plugins.Integrations.Git;

/// <summary>
/// Auto-commit driven only by explicit user configuration (autoCommit=true). Push happens only when both
/// allowPush and autoPush are true. Each run is recorded in the audit log by the caller.
/// </summary>
public sealed class AutoCommitter(GitPlugin plugin)
{
    public async Task<string> RunOnceAsync(JsonObject config, CancellationToken ct)
    {
        if (config["autoCommit"]?.GetValue<bool>() != true) return "auto-commit disabled";
        var repo = GitPlugin.RepositoryPath(config);
        var status = await plugin.RunChecked(repo, new[] { "status", "--porcelain=v1" }, ct);
        if (!status.IsSuccess) return status.Message;
        if (string.IsNullOrWhiteSpace(status.Data?["output"]?.ToString())) return "nothing to commit";
        await plugin.RunChecked(repo, new[] { "add", "-A" }, ct);
        var commit = await plugin.RunChecked(repo, new[] { "commit", "-m", $"chore: auto-commit {DateTimeOffset.Now:yyyy-MM-dd HH:mm}" }, ct);
        if (!commit.IsSuccess) return commit.Message;
        if (config["allowPush"]?.GetValue<bool>() == true && config["autoPush"]?.GetValue<bool>() == true)
        {
            var remote = config["remote"]?.ToString() is { Length: > 0 } r && GitPlugin.IsValidRef(r) ? r : "origin";
            var push = await plugin.RunChecked(repo, new[] { "push", remote, "HEAD" }, ct);
            return push.IsSuccess ? "committed and pushed" : "committed; push failed: " + push.Message;
        }
        return "committed";
    }
}
