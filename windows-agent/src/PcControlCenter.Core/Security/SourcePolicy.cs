using PcControlCenter.Core.Actions;

namespace PcControlCenter.Core.Security;

public interface ISourcePolicy
{
    /// <summary>Returns null when allowed, otherwise the reason for refusal.</summary>
    string? Check(ActionTypeDescriptor descriptor, ActionSource source);
    bool RequiresConfirmation(RiskLevel risk, ActionSource source);
}

public sealed class SecurityOptions
{
    public bool AiEnabled { get; set; } = true;
    /// <summary>When true the AI may only run read-only actions (analyze &amp; suggest mode).</summary>
    public bool AiReadOnly { get; set; }
    /// <summary>Categories the AI may use. Empty = all categories.</summary>
    public List<string> AiAllowedCategories { get; set; } = new();
    /// <summary>Action types the AI may never run, even if the category is allowed.</summary>
    public List<string> AiBlockedActionTypes { get; set; } = new();
    /// <summary>Also require confirmation for Sensitive actions started by the user directly.</summary>
    public bool ConfirmSensitiveUserActions { get; set; }
}

public sealed class DefaultSourcePolicy(SecurityOptions options) : ISourcePolicy
{
    public string? Check(ActionTypeDescriptor d, ActionSource source)
    {
        if (source != ActionSource.Ai) return null;
        if (!options.AiEnabled) return "AI actions are disabled on this PC";
        if (d.AiToolName is null) return $"'{d.Type}' is not available to the AI";
        if (options.AiReadOnly && !d.ReadOnly) return "AI is in analyze-only mode: only read-only actions are allowed";
        if (options.AiAllowedCategories.Count > 0 && !options.AiAllowedCategories.Contains(d.Category)) return $"AI is not allowed to use category '{d.Category}'";
        if (options.AiBlockedActionTypes.Contains(d.Type)) return $"AI is not allowed to run '{d.Type}'";
        return null;
    }

    public bool RequiresConfirmation(RiskLevel risk, ActionSource source) => risk switch
    {
        RiskLevel.Critical => true,
        RiskLevel.Sensitive => source is ActionSource.Ai or ActionSource.Automation || options.ConfirmSensitiveUserActions,
        _ => false,
    };
}
