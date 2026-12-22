using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace PcControlCenter.Core.Actions;

/// <summary>UI-independent definition of an action (see shared/Contracts/action-definition.schema.json).</summary>
public sealed record ActionDefinition
{
    public string Id { get; init; } = "";
    public string Type { get; init; } = "";
    public string? Name { get; init; }
    public string? Icon { get; init; }
    public JsonObject Parameters { get; init; } = new();

    public ActionDefinition WithParameters(JsonObject parameters) => this with { Parameters = parameters };
}

[JsonConverter(typeof(JsonStringEnumConverter<RiskLevel>))]
public enum RiskLevel { Safe, Sensitive, Critical }

[JsonConverter(typeof(JsonStringEnumConverter<ActionSource>))]
public enum ActionSource { User, Ai, Macro, Automation, Plugin }

[JsonConverter(typeof(JsonStringEnumConverter<ParameterKind>))]
public enum ParameterKind { String, Integer, Number, Boolean, Enum, Url, Path, ActionList, Object, StringList }

public sealed record ParameterSpec
{
    public required string Name { get; init; }
    public required ParameterKind Kind { get; init; }
    public bool Required { get; init; }
    public string? Description { get; init; }
    public double? Min { get; init; }
    public double? Max { get; init; }
    public int? MaxLength { get; init; }
    public IReadOnlyList<string>? EnumValues { get; init; }
    public JsonNode? Default { get; init; }
    /// <summary>Personal content (a document's text): the audit log records only its length.</summary>
    public bool Private { get; init; }
}

public sealed record ActionTypeDescriptor
{
    public required string Type { get; init; }
    public required string Title { get; init; }
    public string Description { get; init; } = "";
    public required string Category { get; init; }
    public string PluginId { get; init; } = "";
    public RiskLevel Risk { get; init; } = RiskLevel.Safe;
    public bool ReadOnly { get; init; }
    public IReadOnlyList<string> RequiredPermissions { get; init; } = Array.Empty<string>();
    /// <summary>Name of the AI tool; null means the action is not exposed to the AI.</summary>
    public string? AiToolName { get; init; }
    public string Executor { get; init; } = "agent";
    /// <summary>For slow actions (a local model reading a long document): replaces the engine's usual limit.</summary>
    [JsonIgnore] public TimeSpan? Timeout { get; init; }
    public IReadOnlyList<ParameterSpec> Parameters { get; init; } = Array.Empty<ParameterSpec>();
}

public sealed record ActionRequest
{
    public required ActionDefinition Action { get; init; }
    public ActionSource Source { get; init; } = ActionSource.User;
    /// <summary>One-time token returned by a previous ConfirmationRequired result, after the user approved.</summary>
    public string? ConfirmationToken { get; init; }
    public string CorrelationId { get; init; } = Guid.NewGuid().ToString("N");
}

[JsonConverter(typeof(JsonStringEnumConverter<ActionStatus>))]
public enum ActionStatus { Succeeded, Failed, ConfirmationRequired, Denied, Invalid }

public sealed record ActionResult
{
    public required ActionStatus Status { get; init; }
    public string Message { get; init; } = "";
    public JsonNode? Data { get; init; }
    public string? ConfirmationToken { get; init; }
    public RiskLevel? Risk { get; init; }
    public IReadOnlyList<string> Errors { get; init; } = Array.Empty<string>();
    public IReadOnlyList<ActionResult>? Steps { get; init; }

    /// <summary>
    /// How to put things back as they were before this action, for Aurora's "annulla"; null = it cannot be undone.
    /// Kept in memory only, never serialized or logged.
    /// </summary>
    [JsonIgnore] public Func<CancellationToken, Task<ActionResult>>? Undo { get; init; }

    public ActionResult WithUndo(Func<ActionResult> undo) => IsSuccess ? this with { Undo = _ => Task.FromResult(undo()) } : this;
    public ActionResult WithUndo(Func<CancellationToken, Task<ActionResult>> undo) => IsSuccess ? this with { Undo = undo } : this;

    [JsonIgnore] public bool IsSuccess => Status == ActionStatus.Succeeded;

    public static ActionResult Ok(string message = "", JsonNode? data = null) => new() { Status = ActionStatus.Succeeded, Message = message, Data = data };
    public static ActionResult Fail(string message) => new() { Status = ActionStatus.Failed, Message = message };
    public static ActionResult Denied(string message) => new() { Status = ActionStatus.Denied, Message = message };
    public static ActionResult Invalid(IReadOnlyList<string> errors) => new() { Status = ActionStatus.Invalid, Message = "Invalid action: " + string.Join("; ", errors), Errors = errors };
}

/// <summary>Result of <see cref="ActionEngine.Check"/>: the normalised action and whether it would run.</summary>
public sealed record ActionCheck(ActionDefinition Action, ActionTypeDescriptor? Descriptor, RiskLevel Risk, IReadOnlyList<string> Errors, string? Denied, string? Confirmation)
{
    public bool CanRun => Errors.Count == 0 && Denied is null;
    public bool NeedsConfirmation => Confirmation is not null;
}
