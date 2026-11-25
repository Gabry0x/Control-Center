namespace PcControlCenter.Core.Actions;

/// <summary>Implemented by every action type. Handlers are contributed by plugins, never hard-wired to buttons.</summary>
public interface IActionHandler
{
    ActionTypeDescriptor Descriptor { get; }

    /// <summary>Risk for a concrete invocation. Composite handlers (sequences) return the highest risk of their steps.</summary>
    RiskLevel EvaluateRisk(ActionDefinition action, IActionDispatcher dispatcher) => Descriptor.Risk;

    /// <summary>What exactly the user is asked to approve (e.g. the text of a message), or null for the generic wording.</summary>
    string? DescribeConfirmation(ActionDefinition action) => null;

    /// <summary>Extra semantic validation beyond the declarative parameter specs.</summary>
    IEnumerable<string> Validate(ActionDefinition action) => Array.Empty<string>();

    Task<ActionResult> ExecuteAsync(ActionExecutionContext context, CancellationToken cancellationToken);
}

/// <summary>Used by composite handlers to run nested actions through the engine (permissions are re-checked for each step).</summary>
public interface IActionDispatcher
{
    Task<ActionResult> DispatchNestedAsync(ActionDefinition action, ActionExecutionContext parent, CancellationToken cancellationToken);
    RiskLevel EvaluateRisk(ActionDefinition action);
    ActionTypeDescriptor? FindDescriptor(string type);
}
