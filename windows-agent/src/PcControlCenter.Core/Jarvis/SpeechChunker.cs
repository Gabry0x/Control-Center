using System.Text;
using System.Text.RegularExpressions;

namespace PcControlCenter.Core.Jarvis;

/// <summary>
/// Cuts a streamed answer into sentences as they complete, so the phone can read the first one aloud while the rest is
/// still being generated. A sentence ends at . ! ? … followed by a space, or at a line break; numbers like "3.5" and
/// very short pieces ("es.") stay with what follows. The first piece may end earlier, at a comma, colon or semicolon
/// after <see cref="FirstPauseChars"/> characters: a long first sentence would otherwise keep the voice silent until it
/// is complete.
/// </summary>
public sealed class SpeechChunker
{
    private const int MinChars = 12;
    private static readonly Regex End = new(@"(?<=[.!?…])\s+|\n+", RegexOptions.Compiled);
    /// <summary>Shortest first piece cut at a pause (, ; :) when its sentence is not complete yet.</summary>
    public const int FirstPauseChars = 45;
    private static readonly Regex Pause = new(@"[,;:](?=\s)", RegexOptions.Compiled);
    private readonly StringBuilder _buffer = new();
    private bool _said;

    /// <summary>Adds streamed text; returns the sentences it completed.</summary>
    public IReadOnlyList<string> Push(string chunk)
    {
        _buffer.Append(chunk);
        var text = _buffer.ToString();
        var done = new List<string>();
        var start = 0;
        foreach (Match m in End.Matches(text))
        {
            var sentence = text[start..m.Index].Trim();
            if (sentence.Length < MinChars) continue;     // too short to say alone: wait for the next one
            done.Add(sentence);
            start = m.Index + m.Length;
        }
        if (!_said && done.Count == 0)
        {
            // Nothing said yet and a long first sentence still coming: say the part up to its last pause now.
            var cut = Pause.Matches(text).Where(p => p.Index >= FirstPauseChars).Select(p => p.Index).DefaultIfEmpty(-1).Last();
            if (cut > 0)
            {
                done.Add(text[..(cut + 1)].Trim());
                start = cut + 1;
            }
        }
        if (done.Count > 0) _said = true;
        if (start > 0) { _buffer.Clear(); _buffer.Append(text[start..]); }
        return done;
    }

    /// <summary>What is left at the end of the answer.</summary>
    public IReadOnlyList<string> Flush()
    {
        var rest = _buffer.ToString().Trim();
        _buffer.Clear();
        return rest.Length > 0 ? new[] { rest } : Array.Empty<string>();
    }
}
