using System.Text.RegularExpressions;
using PcControlCenter.Core.Versioning;

namespace PcControlCenter.Plugins.Integrations.Git;

/// <summary>
/// Git/GitHub repository management for the configured project folder. Uses the git executable with an argument
/// vector (no shell). Authentication is delegated to git's credential manager / GitHub CLI — no token is stored here.
/// Pushing is disabled until the user sets allowPush=true, and always asks for confirmation.
/// </summary>
public sealed partial class GitPlugin(IGitRunner git) : BuiltinPlugin
{
    public const string PluginId = "com.pcc.git";

    protected override string Id => PluginId;
    protected override string Name => "Git & GitHub";
    protected override string Description => "Status, history, branches, commits, tags and push for the project repository.";
    protected override string Icon => "commit";
    protected override string[] RequestedPermissions => new[] { P.GitRead, P.GitWrite };
    protected override string[] Platforms => new[] { "windows", "linux", "macos" };
    protected override ParameterSpec[] Configuration => new[]
    {
        new ParameterSpec { Name = "repositoryPath", Kind = ParameterKind.Path, Default = "", Description = "Local path of the repository" },
        new ParameterSpec { Name = "remote", Kind = ParameterKind.String, Default = "origin" },
        new ParameterSpec { Name = "allowPush", Kind = ParameterKind.Boolean, Default = false, Description = "Must be enabled explicitly before anything can be pushed" },
        new ParameterSpec { Name = "autoCommit", Kind = ParameterKind.Boolean, Default = false, Description = "Periodically commit local changes" },
        new ParameterSpec { Name = "autoCommitIntervalMinutes", Kind = ParameterKind.Integer, Min = 5, Max = 1440, Default = 60 },
        new ParameterSpec { Name = "autoPush", Kind = ParameterKind.Boolean, Default = false, Description = "Push after auto-commit (requires allowPush)" },
    };

    [GeneratedRegex(@"^(?!-)(?!.*\.\.)(?!.*//)(?!.*@\{)[A-Za-z0-9._/-]{1,100}(?<!\.lock)(?<![./])$")]
    private static partial Regex BranchPattern();

    public static bool IsValidRef(string name) => BranchPattern().IsMatch(name);

    protected override IEnumerable<IActionHandler> Build()
    {
        yield return Read("git.status", "Repository status", "git_status", "Branch, ahead/behind and changed files.", _ => new[] { "status", "--porcelain=v1", "--branch" });
        yield return Read("git.log", "Commit history", "git_log", "Recent commits.",
            ctx => new[] { "log", $"-n{ctx.GetInt("limit") ?? 20}", "--date=iso-strict", "--pretty=format:%h%x09%ad%x09%an%x09%s" },
            new ParameterSpec { Name = "limit", Kind = ParameterKind.Integer, Min = 1, Max = 200, Default = 20 });
        yield return Read("git.branches", "Branches", "git_branches", "Local and remote branches.", _ => new[] { "branch", "-a", "--format=%(HEAD)%09%(refname:short)%09%(upstream:short)" });
        yield return Read("git.diff_stat", "Changes summary", "git_diff_stat", "Summary of uncommitted changes.", _ => new[] { "diff", "--stat", "HEAD" });

        yield return Write("git.commit", "Commit changes", "git_commit", RiskLevel.Sensitive, "Stages all changes (optional) and creates a commit.",
            new[] { Builtin.Str("message", "Commit message", maxLength: 500), new ParameterSpec { Name = "stageAll", Kind = ParameterKind.Boolean, Default = true } },
            async (ctx, repo, ct) =>
            {
                if (ctx.GetBool("stageAll", true)) await RunChecked(repo, new[] { "add", "-A" }, ct);
                return await RunChecked(repo, new[] { "commit", "-m", ctx.RequireString("message") }, ct);
            });

        yield return Write("git.create_branch", "Create branch", "git_create_branch", RiskLevel.Sensitive, "Creates a branch and switches to it.",
            new[] { Builtin.Str("name", "Branch name", maxLength: 100) },
            (ctx, repo, ct) => RunChecked(repo, new[] { "switch", "-c", ctx.RequireString("name") }, ct),
            a => IsValidRef(a.Parameters["name"]?.ToString() ?? "") ? Array.Empty<string>() : new[] { "Invalid branch name" });

        yield return Write("git.checkout", "Switch branch", "git_switch_branch", RiskLevel.Sensitive, "Switches to an existing branch.",
            new[] { Builtin.Str("branch", "Branch name", maxLength: 100) },
            (ctx, repo, ct) => RunChecked(repo, new[] { "switch", ctx.RequireString("branch") }, ct),
            a => IsValidRef(a.Parameters["branch"]?.ToString() ?? "") ? Array.Empty<string>() : new[] { "Invalid branch name" });

        yield return Write("git.tag_release", "Tag release", "git_tag_release", RiskLevel.Sensitive, "Creates an annotated semantic-version tag (vMAJOR.MINOR.PATCH). Pushing the tag triggers the GitHub release workflow.",
            new[] { Builtin.Str("version", "Semantic version, e.g. 1.2.0", maxLength: 40), Builtin.Str("notes", "Release notes", required: false, maxLength: 2000) },
            (ctx, repo, ct) =>
            {
                var v = SemanticVersion.Parse(ctx.RequireString("version"));
                return RunChecked(repo, new[] { "tag", "-a", "v" + v, "-m", ctx.GetString("notes") is { Length: > 0 } n ? n : "Release v" + v }, ct);
            },
            a => SemanticVersion.TryParse(a.Parameters["version"]?.ToString(), out _) ? Array.Empty<string>() : new[] { "version must be MAJOR.MINOR.PATCH" });

        yield return Write("git.pull", "Pull (sync)", "git_pull", RiskLevel.Sensitive, "Fetches and fast-forwards the current branch.",
            Array.Empty<ParameterSpec>(),
            (ctx, repo, ct) => RunChecked(repo, new[] { "pull", "--ff-only", Remote(ctx) }, ct));

        yield return Write("git.push", "Push to GitHub", "git_push", RiskLevel.Critical, "Pushes the current branch (and tags) to the remote. Requires allowPush in the module settings.",
            new[] { new ParameterSpec { Name = "includeTags", Kind = ParameterKind.Boolean, Default = false } },
            async (ctx, repo, ct) =>
            {
                if (!ctx.PluginConfiguration["allowPush"]?.GetValue<bool>() ?? true) return ActionResult.Denied("Pushing is disabled. Enable 'allowPush' in the Git module settings first.");
                var result = await RunChecked(repo, new[] { "push", "-u", Remote(ctx), "HEAD" }, ct);
                if (result.IsSuccess && ctx.GetBool("includeTags")) result = await RunChecked(repo, new[] { "push", Remote(ctx), "--tags" }, ct);
                return result;
            });
    }

    private static string Remote(ActionExecutionContext ctx)
    {
        var remote = ctx.PluginConfiguration["remote"]?.ToString();
        return string.IsNullOrWhiteSpace(remote) || !IsValidRef(remote) ? "origin" : remote;
    }

    public static string RepositoryPath(JsonObject config)
    {
        var path = config["repositoryPath"]?.ToString();
        if (string.IsNullOrWhiteSpace(path)) throw new InvalidOperationException("Configure 'repositoryPath' in the Git module settings");
        if (!Directory.Exists(path)) throw new InvalidOperationException($"Repository folder not found: {path}");
        return path;
    }

    private IActionHandler Read(string type, string title, string tool, string description, Func<ActionExecutionContext, string[]> args, params ParameterSpec[] parameters) =>
        new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = type, Title = title, Category = "git", ReadOnly = true, Description = description,
            RequiredPermissions = new[] { P.GitRead }, AiToolName = tool, Parameters = parameters,
        }, (ctx, ct) => RunChecked(RepositoryPath(ctx.PluginConfiguration), args(ctx), ct));

    private IActionHandler Write(string type, string title, string tool, RiskLevel risk, string description, ParameterSpec[] parameters,
        Func<ActionExecutionContext, string, CancellationToken, Task<ActionResult>> run, Func<ActionDefinition, IEnumerable<string>>? validate = null) =>
        new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = type, Title = title, Category = "git", Risk = risk, Description = description,
            RequiredPermissions = new[] { P.GitRead, P.GitWrite }, AiToolName = tool, Parameters = parameters,
        }, (ctx, ct) => run(ctx, RepositoryPath(ctx.PluginConfiguration), ct), validate);

    public async Task<ActionResult> RunChecked(string repo, IReadOnlyList<string> args, CancellationToken ct)
    {
        var output = await git.RunAsync(repo, args, ct);
        var text = (output.StdOut + (output.StdErr.Length > 0 ? "\n" + output.StdErr : "")).Trim();
        return output.ExitCode == 0
            ? ActionResult.Ok(text.Length > 0 ? text : "Done", new JsonObject { ["output"] = output.StdOut })
            : ActionResult.Fail($"git {args[0]} failed: {text}");
    }
}
