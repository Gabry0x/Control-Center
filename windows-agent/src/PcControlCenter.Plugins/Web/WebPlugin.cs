namespace PcControlCenter.Plugins.Web;

public sealed class WebPlugin(IShellOpener shell) : BuiltinPlugin
{
    protected override string Id => "com.pcc.web";
    protected override string Name => "Web";
    protected override string Description => "Open web sites in the default browser.";
    protected override string Icon => "language";
    protected override string[] RequestedPermissions => new[] { P.WebOpen };
    protected override string[] Platforms => new[] { "windows", "linux", "macos" };

    protected override IEnumerable<IActionHandler> Build()
    {
        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "web.open", Title = "Open website", Category = "web",
            Description = "Opens an http(s) URL in the default browser.",
            RequiredPermissions = new[] { P.WebOpen }, AiToolName = "open_website",
            Parameters = new[] { new ParameterSpec { Name = "url", Kind = ParameterKind.Url, Required = true } },
        }, ctx =>
        {
            var url = new Uri(ctx.RequireString("url")).AbsoluteUri; // validated http/https by the engine
            shell.Open(url);
            return ActionResult.Ok($"Opened {url}");
        });
    }
}
