using PcControlCenter.Core.Jarvis;

namespace PcControlCenter.Core.Planning;

/// <summary>Tells the online model about the open work session, and keeps the planning tools while a proposal waits.</summary>
public sealed class PlanningContext(PlanningService planning) : IAssistantContext
{
    public string? Describe(ICollection<string> offeredTools) => planning.SessionContext();

    public IReadOnlyCollection<string> ActiveCategories => planning.HasProposal ? new[] { "planning" } : Array.Empty<string>();
}
