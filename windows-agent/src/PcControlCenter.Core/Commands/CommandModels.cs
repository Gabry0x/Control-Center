using System.Text.Json.Serialization;
using PcControlCenter.Core.Actions;

namespace PcControlCenter.Core.Commands;

[JsonConverter(typeof(JsonStringEnumConverter<PlanOrigin>))]
public enum PlanOrigin
{
    /// <summary>Understood on the PC by fixed rules: works without any AI.</summary>
    Local,
    /// <summary>Interpreted by Aurora's model: its actions run with the AI's limits (policy, confirmations).</summary>
    Ai,
}

/// <summary>One action of a plan, already checked by the engine (without running it).</summary>
public sealed record PlannedAction
{
    public required ActionDefinition Action { get; init; }
    /// <summary>What the step does, for the user ("Launch application: Discord").</summary>
    public required string Title { get; init; }
    public string Category { get; init; } = "";
    public RiskLevel Risk { get; init; }
    public bool ReadOnly { get; init; }
    /// <summary>Why the step cannot run (invalid parameters, module disabled, AI not allowed), or null.</summary>
    public string? Problem { get; init; }
    /// <summary>Tried in order when this step fails (e.g. the web site when the app is not installed).</summary>
    public IReadOnlyList<ActionDefinition> Fallbacks { get; init; } = Array.Empty<ActionDefinition>();
}

/// <summary>What a command will do, shown before it runs.</summary>
public sealed record CommandPlan
{
    public required string Id { get; init; }
    public required string Text { get; init; }
    public PlanOrigin Origin { get; init; }
    public IReadOnlyList<PlannedAction> Steps { get; init; } = Array.Empty<PlannedAction>();
    /// <summary>Highest risk of the steps.</summary>
    public RiskLevel Risk { get; init; }
    /// <summary>True when running it will ask the user to confirm first.</summary>
    public bool NeedsConfirmation { get; init; }
    /// <summary>Explanation when nothing can be done, e.g. "AI not available: only direct commands work".</summary>
    public string? Note { get; init; }
    public DateTimeOffset CreatedAt { get; init; }

    [JsonIgnore] public bool CanRun => Steps.Count > 0 && Steps.All(s => s.Problem is null);
}

[JsonConverter(typeof(JsonStringEnumConverter<CommandRunStatus>))]
public enum CommandRunStatus { Succeeded, Partial, Failed, ConfirmationRequired, Denied, Invalid }

public sealed record StepOutcome(string Title, string Type, ActionStatus Status, string Message, System.Text.Json.Nodes.JsonNode? Data = null, bool UsedFallback = false);

/// <summary>The real result of a command: every step's status and message as the engine returned them.</summary>
public sealed record CommandRun
{
    public required string PlanId { get; init; }
    public required string Text { get; init; }
    public PlanOrigin Origin { get; init; }
    public CommandRunStatus Status { get; init; }
    public string Message { get; init; } = "";
    public IReadOnlyList<StepOutcome> Steps { get; init; } = Array.Empty<StepOutcome>();
    /// <summary>Set when <see cref="Status"/> is ConfirmationRequired: send it back with the user's approval.</summary>
    public string? ConfirmationToken { get; init; }
    public RiskLevel? Risk { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public long DurationMs { get; init; }
}

/// <summary>A suggestion shown while typing.</summary>
public sealed record CommandSuggestion(string Category, string Title, string Command, string? Detail = null);
