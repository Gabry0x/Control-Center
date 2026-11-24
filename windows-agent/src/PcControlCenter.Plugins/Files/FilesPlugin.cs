namespace PcControlCenter.Plugins.Files;

public sealed class FilesPlugin(IShellOpener shell) : BuiltinPlugin
{
    /// <summary>Opening these "documents" would execute code, so they are refused (use application.launch instead).</summary>
    public static readonly HashSet<string> BlockedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".com", ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".msi", ".msp",
        ".scr", ".pif", ".hta", ".cpl", ".reg", ".lnk", ".url", ".jar", ".appref-ms", ".application", ".gadget", ".inf", ".sct",
    };

    protected override string Id => "com.pcc.files";
    protected override string Name => "Files & Folders";
    protected override string Description => "Open folders in Explorer and documents with their default application.";
    protected override string Icon => "folder";
    protected override string[] RequestedPermissions => new[] { P.FilesOpen };
    protected override string[] Platforms => new[] { "windows", "linux", "macos" };

    protected override IEnumerable<IActionHandler> Build()
    {
        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "files.open_folder", Title = "Open folder", Category = "files",
            Description = "Opens a folder in File Explorer. Supports environment variables such as %USERPROFILE%\\Documents.",
            RequiredPermissions = new[] { P.FilesOpen }, AiToolName = "open_folder",
            Parameters = new[] { new ParameterSpec { Name = "path", Kind = ParameterKind.Path, Required = true, MaxLength = 400 } },
        }, ctx =>
        {
            var path = Resolve(ctx.RequireString("path"));
            if (!Directory.Exists(path)) return ActionResult.Fail($"Folder not found: {path}");
            shell.Open(path);
            return ActionResult.Ok($"Opened {path}");
        });

        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "files.open_file", Title = "Open file", Category = "files", Risk = RiskLevel.Sensitive,
            Description = "Opens a document with its default application. Executables and scripts are refused.",
            RequiredPermissions = new[] { P.FilesOpen }, AiToolName = "open_file",
            Parameters = new[] { new ParameterSpec { Name = "path", Kind = ParameterKind.Path, Required = true, MaxLength = 400 } },
        }, ctx =>
        {
            var path = Resolve(ctx.RequireString("path"));
            if (BlockedExtensions.Contains(Path.GetExtension(path))) return ActionResult.Denied("Executable files cannot be opened as documents; use 'Launch application'.");
            if (!File.Exists(path)) return ActionResult.Fail($"File not found: {path}");
            shell.Open(path);
            return ActionResult.Ok($"Opened {Path.GetFileName(path)}");
        }, a => BlockedExtensions.Contains(Path.GetExtension(a.Parameters["path"]?.ToString() ?? "")) ? new[] { "Executable files cannot be opened as documents" } : Array.Empty<string>());
    }

    public static string Resolve(string path)
    {
        var expanded = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
        if (expanded.StartsWith("~")) expanded = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), expanded[1..].TrimStart('/', '\\'));
        if (!Path.IsPathFullyQualified(expanded)) throw new ArgumentException("Path must be absolute");
        return Path.GetFullPath(expanded);
    }
}
