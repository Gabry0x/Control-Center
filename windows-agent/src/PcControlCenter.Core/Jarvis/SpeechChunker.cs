using System.Text;
using System.Text.RegularExpressions;

namespace PcControlCenter.Core.Jarvis;

/// <summary>
/// Cuts a streamed answer into sentences as they complete, so the phone can read the first one aloud while the rest is
/// still being generated. A sentence ends at . ! ? … followed by a space, or at a line break; numbers like "3.5" and
/// very short pieces ("es.") stay with what follows.
/// </summary>
public sealed class SpeechChunker
{
    private const int MinChars = 12;
    private static readonly Regex End = new(@"(?<=[.!?…])\s+|\n+", RegexOptions.Compiled);
    private readonly StringBuilder _buffer = new();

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
