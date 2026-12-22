namespace PcControlCenter.Plugins.Power;

public sealed class SystemPlugin(IPowerService power) : BuiltinPlugin
{
    protected override string Id => "com.pcc.system";
    protected override string Name => "System power";
    protected override string Description => "Shutdown, restart, sleep and lock. Every power operation requires confirmation.";
    protected override string Icon => "power_settings_new";
    protected override string[] RequestedPermissions => new[] { P.SystemPower };

    protected override IEnumerable<IActionHandler> Build()
    {
        yield return Power("system.shutdown", "Shut down PC", "shutdown_pc", PowerOperation.Shutdown, RiskLevel.Critical);
        yield return Power("system.restart", "Restart PC", "restart_pc", PowerOperation.Restart, RiskLevel.Critical);
        yield return Power("system.sleep", "Sleep", "sleep_pc", PowerOperation.Sleep, RiskLevel.Critical);
        yield return Power("system.logoff", "Sign out", "logoff_pc", PowerOperation.Logoff, RiskLevel.Critical);
        yield return Power("system.lock", "Lock PC", "lock_pc", PowerOperation.Lock, RiskLevel.Sensitive);
        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "system.cancel_shutdown", Title = "Cancel shutdown", Category = "system",
            Description = "Cancels a pending delayed shutdown or restart.",
            RequiredPermissions = new[] { P.SystemPower }, AiToolName = "cancel_shutdown",
        }, _ => { power.CancelPending(); return ActionResult.Ok("Pending shutdown cancelled"); });
    }

    private IActionHandler Power(string type, string title, string tool, PowerOperation op, RiskLevel risk) => DelegateActionHandler.Sync(new ActionTypeDescriptor
    {
        Type = type, Title = title, Category = "system", Risk = risk,
        Description = $"{title}. Always asks for confirmation.",
        RequiredPermissions = new[] { P.SystemPower }, AiToolName = tool,
        Parameters = op is PowerOperation.Shutdown or PowerOperation.Restart
            ? new[] { new ParameterSpec { Name = "delaySeconds", Kind = ParameterKind.Integer, Min = 0, Max = 3600, Default = 10 } }
            : Array.Empty<ParameterSpec>(),
    }, ctx =>
    {
        var delay = ctx.GetInt("delaySeconds") ?? 0;
        power.Execute(op, delay);
        var done = ActionResult.Ok(delay > 0 ? $"{title} in {delay} s" : title);
        // A delayed shutdown or restart can still be stopped.
        return delay == 0 ? done : done.WithUndo(() =>
        {
            power.CancelPending();
            return ActionResult.Ok(op == PowerOperation.Restart ? "Il riavvio è annullato" : "Lo spegnimento è annullato");
        });
    });
}
