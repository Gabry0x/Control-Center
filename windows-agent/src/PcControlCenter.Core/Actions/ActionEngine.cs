using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PcControlCenter.Core.Security;

namespace PcControlCenter.Core.Actions;

/// <summary>
/// Central Action Engine. Every action, whatever its origin (button, macro, AI, plugin), goes through
/// <see cref="ExecuteAsync"/>: lookup → parameter validation → source policy → plugin permissions →
/// confirmation → execution → audit.
/// </summary>
public sealed class ActionEngine : IActionDispatcher
{
    public const int MaxDepth = 8;

    private readonly ConcurrentDictionary<string, IActionHandler> _handlers = new(StringComparer.Ordinal);
    private volatile IReadOnlyDictionary<string, IActionHandler> _remote = new Dictionary<string, IActionHandler>();
    private readonly ISourcePolicy _policy;
    private readonly ConfirmationService _confirmations;
    private readonly IAuditLog _audit;
    private readonly ILogger _log;
    private IActionGate _gate;

    public TimeSpan DefaultTimeout { get; set; } = TimeSpan.FromSeconds(60);

    public ActionEngine(ISourcePolicy policy, ConfirmationService confirmations, IAuditLog audit, IActionGate? gate = null, ILogger<ActionEngine>? log = null)
    {
        _policy = policy;
        _confirmations = confirmations;
        _audit = audit;
        _gate = gate ?? new AllowAllGate();
        _log = log ?? (ILogger)NullLogger.Instance;
    }

    public void SetGate(IActionGate gate) => _gate = gate;

    public void Register(IActionHandler handler)
    {
        var d = handler.Descriptor;
        if (string.IsNullOrWhiteSpace(d.Type) || !d.Type.Contains('.')) throw new ArgumentException($"Invalid action type '{d.Type}'");
        if (!_handlers.TryAdd(d.Type, handler)) throw new InvalidOperationException($"Action type '{d.Type}' is already registered");
    }

    /// <summary>
    /// Actions that run on another machine (the main PC, when this agent is the always-on server). They take the place of
    /// a local handler of the same type and are not gated by the local modules: the machine that runs them checks its own.
    /// </summary>
    public void SetRemote(IEnumerable<IActionHandler> handlers) =>
        _remote = handlers.ToDictionary(h => h.Descriptor.Type, StringComparer.Ordinal);

    private bool Find(string type, out IActionHandler handler)
    {
        if (_remote.TryGetValue(type, out handler!)) return true;
        return _handlers.TryGetValue(type, out handler!);
    }

    private string? Gate(ActionTypeDescriptor d, string? actingPluginId) =>
        _remote.ContainsKey(d.Type) ? null : _gate.Check(d.PluginId, d.RequiredPermissions, actingPluginId);

    public void UnregisterPlugin(string pluginId)
    {
        foreach (var kv in _handlers.Where(kv => kv.Value.Descriptor.PluginId == pluginId).ToList())
            _handlers.TryRemove(kv.Key, out _);
    }

    /// <summary>Descriptors of the action types currently usable (handlers of disabled plugins are hidden).</summary>
    public IReadOnlyList<ActionTypeDescriptor> GetDescriptors(bool includeDisabled = false) =>
        _handlers.Values.Select(h => h.Descriptor)
            .Where(d => !_remote.ContainsKey(d.Type) && (includeDisabled || _gate.IsEnabled(d.PluginId)))
            .Concat(_remote.Values.Select(h => h.Descriptor))
            .OrderBy(d => d.Category).ThenBy(d => d.Type).ToList();

    public ActionTypeDescriptor? FindDescriptor(string type) => Find(type, out var h) ? h.Descriptor : null;

    public RiskLevel EvaluateRisk(ActionDefinition action) =>
        Find(action.Type, out var h) ? h.EvaluateRisk(action, this) : RiskLevel.Safe;

    /// <summary>
    /// Dry run of the checks <see cref="ExecuteAsync"/> makes before running an action (type, parameters, source policy,
    /// module permissions, risk), without executing, auditing or issuing a confirmation. Used to show a plan before it
    /// runs; execution repeats every check.
    /// </summary>
    /// <summary>Why this kind of action may not run for this source (policy or module permissions), or null.</summary>
    public string? Denied(ActionTypeDescriptor d, ActionSource source) =>
        _policy.Check(d, source) ?? Gate(d, null);

    public ActionCheck Check(ActionDefinition action, ActionSource source)
    {
        if (!Find(action.Type, out var handler))
            return new ActionCheck(action, null, RiskLevel.Safe, new[] { $"Unknown action type '{action.Type}'" }, null, null);
        var d = handler.Descriptor;
        var (normalized, errors) = ParameterValidator.Validate(d, action.Parameters);
        var checkedAction = action with { Parameters = normalized };
        if (errors.Count == 0) errors.AddRange(handler.Validate(checkedAction));
        if (errors.Count > 0) return new ActionCheck(checkedAction, d, d.Risk, errors, null, null);
        var denied = Denied(d, source);
        var risk = handler.EvaluateRisk(checkedAction, this);
        var confirmation = _policy.RequiresConfirmation(risk, source)
            ? handler.DescribeConfirmation(checkedAction) ?? $"'{checkedAction.Name ?? d.Title}' requires confirmation ({risk.ToString().ToLowerInvariant()} action)"
            : null;
        return new ActionCheck(checkedAction, d, risk, Array.Empty<string>(), denied, confirmation);
    }

    public Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken ct = default) =>
        ExecuteCoreAsync(request.Action, request.Source, request.CorrelationId, depth: 0, parentConfirmed: false,
            actingPluginId: null, confirmationToken: request.ConfirmationToken, ct);

    public Task<ActionResult> DispatchNestedAsync(ActionDefinition action, ActionExecutionContext parent, CancellationToken ct) =>
        ExecuteCoreAsync(action, parent.Source, parent.CorrelationId, parent.Depth + 1, parent.Confirmed,
            parent.ActingPluginId, confirmationToken: null, ct);

    private async Task<ActionResult> ExecuteCoreAsync(ActionDefinition action, ActionSource source, string correlationId, int depth,
        bool parentConfirmed, string? actingPluginId, string? confirmationToken, CancellationToken ct)
    {
        ActionResult result;
        string? pluginId = null;
        try
        {
            if (depth > MaxDepth) return Audit(ActionResult.Denied($"Maximum nesting depth ({MaxDepth}) exceeded"));
            if (!Find(action.Type, out var handler))
                return Audit(ActionResult.Invalid(new[] { $"Unknown action type '{action.Type}'" }));

            var d = handler.Descriptor;
            pluginId = d.PluginId;

            var (normalized, errors) = ParameterValidator.Validate(d, action.Parameters);
            action = action with { Parameters = normalized };
            if (errors.Count == 0) errors.AddRange(handler.Validate(action));
            if (errors.Count > 0) return Audit(ActionResult.Invalid(errors));

            if (_policy.Check(d, source) is { } policyError) return Audit(ActionResult.Denied(policyError));
            if (Gate(d, actingPluginId) is { } gateError) return Audit(ActionResult.Denied(gateError));

            var risk = handler.EvaluateRisk(action, this);
            var confirmed = parentConfirmed;
            if (!confirmed && _policy.RequiresConfirmation(risk, source))
            {
                if (!_confirmations.TryConsume(confirmationToken, action))
                {
                    return Audit(new ActionResult
                    {
                        Status = ActionStatus.ConfirmationRequired,
                        Risk = risk,
                        Message = handler.DescribeConfirmation(action) ?? $"'{action.Name ?? d.Title}' requires confirmation ({risk.ToString().ToLowerInvariant()} action)",
                        ConfirmationToken = _confirmations.Issue(action),
                    });
                }
                confirmed = true;
            }

            var context = new ActionExecutionContext
            {
                Action = action,
                Source = source,
                Dispatcher = this,
                CorrelationId = correlationId,
                Depth = depth,
                Confirmed = confirmed,
                // Core composites (sequences) keep the calling plugin's identity so they cannot be used to escalate.
                ActingPluginId = d.PluginId == CorePlugin.Id && actingPluginId is not null ? actingPluginId : d.PluginId,
                PluginConfiguration = _gate.GetConfiguration(d.PluginId),
            };

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            if (depth == 0) timeout.CancelAfter(d.Timeout ?? DefaultTimeout);
            result = await handler.ExecuteAsync(context, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            result = ActionResult.Fail("Action cancelled or timed out");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException or PlatformNotSupportedException or System.ComponentModel.Win32Exception)
        {
            _log.LogWarning(ex, "Action {Type} failed", action.Type);
            result = ActionResult.Fail(ex.Message);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Unexpected error in action {Type}", action.Type);
            result = ActionResult.Fail("Unexpected error: " + ex.Message);
        }
        return Audit(result);

        ActionResult Audit(ActionResult r)
        {
            var logged = (System.Text.Json.Nodes.JsonObject)action.Parameters.DeepClone();
            if (Find(action.Type, out var h))
                foreach (var spec in h.Descriptor.Parameters.Where(p => p.Private))
                    if (logged[spec.Name] is { } v) logged[spec.Name] = $"[{v.ToString().Length} caratteri, non registrati]";
            // A confirmation text names exactly what is approved (a message, a task, a file): the user sees it, the log does not keep it.
            var message = r.Status == ActionStatus.ConfirmationRequired ? $"confirmation asked ({r.Risk?.ToString().ToLowerInvariant() ?? "sensitive"})" : r.Message;
            _audit.Record(new AuditEntry(DateTimeOffset.UtcNow, correlationId, source, action.Type, action.Name, r.Status, message, depth, pluginId, logged));
            return r;
        }
    }
}
