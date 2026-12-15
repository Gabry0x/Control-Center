namespace PcControlCenter.Core.Jarvis;

/// <summary>
/// Operational context a module keeps for Aurora between requests (e.g. the emails just listed, the event being
/// discussed), so follow-ups such as "questa email" or "quell'appuntamento" point at the right item even after the
/// tool results of earlier turns have been trimmed from the history.
/// </summary>
public interface IAssistantContext
{
    /// <summary>Text added to the system prompt for this request, or null. <paramref name="offeredTools"/> = tools offered now.</summary>
    string? Describe(ICollection<string> offeredTools);

    /// <summary>
    /// Tool categories that stay offered while the context is recent, so a follow-up without keywords ("leggimi quella più
    /// importante", "spostalo alle 16") still reaches the right tools.
    /// </summary>
    IReadOnlyCollection<string> ActiveCategories { get; }
}
