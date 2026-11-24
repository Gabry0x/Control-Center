namespace PcControlCenter.Core.Actions;

/// <summary>Convenience handler built from a descriptor and a delegate.</summary>
public sealed class DelegateActionHandler(
    ActionTypeDescriptor descriptor,
    Func<ActionExecutionContext, CancellationToken, Task<ActionResult>> execute,
    Func<ActionDefinition, IEnumerable<string>>? validate = null) : IActionHandler
{
    public ActionTypeDescriptor Descriptor => descriptor;
    public IEnumerable<string> Validate(ActionDefinition action) => validate?.Invoke(action) ?? Array.Empty<string>();
    public Task<ActionResult> ExecuteAsync(ActionExecutionContext context, CancellationToken ct) => execute(context, ct);

    public static DelegateActionHandler Sync(ActionTypeDescriptor d, Func<ActionExecutionContext, ActionResult> run, Func<ActionDefinition, IEnumerable<string>>? validate = null) =>
        new(d, (ctx, _) => Task.FromResult(run(ctx)), validate);
}
