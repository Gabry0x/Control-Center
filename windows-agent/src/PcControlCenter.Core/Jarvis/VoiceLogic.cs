using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PcControlCenter.Core.Jarvis;

public enum VoiceCommand { None, Wake, Stop, Standby }

/// <summary>
/// The fixed phrases handled locally, without the AI: the wake word and the stop / standby commands. Matching is
/// tolerant to punctuation, accents and the usual mis-hearings of "Jarvis".
/// </summary>
public static partial class VoiceCommands
{
    /// <summary>Phrases given to the local recognizer (it-IT grammar). The English wake phrase is kept as requested.</summary>
    public static readonly IReadOnlyDictionary<string, VoiceCommand> Phrases = new Dictionary<string, VoiceCommand>
    {
        ["jarvis wake up"] = VoiceCommand.Wake, ["jarvis svegliati"] = VoiceCommand.Wake, ["jarvis sveglia"] = VoiceCommand.Wake, ["ehi jarvis"] = VoiceCommand.Wake, ["hey jarvis"] = VoiceCommand.Wake,
        ["jarvis stop"] = VoiceCommand.Stop, ["jarvis fermati"] = VoiceCommand.Stop, ["jarvis basta"] = VoiceCommand.Stop,
        ["jarvis torna in standby"] = VoiceCommand.Standby, ["jarvis standby"] = VoiceCommand.Standby, ["jarvis vai in standby"] = VoiceCommand.Standby,
    };

    /// <summary>Classifies a transcript spoken while JARVIS is active (Whisper output): only short, explicit commands count.</summary>
    public static VoiceCommand Classify(string text)
    {
        var t = Normalize(text);
        if (t.Length == 0) return VoiceCommand.None;
        foreach (var (phrase, cmd) in Phrases) if (t == phrase) return cmd;
        // Without the name: only when the whole utterance is the command (so "stop alla musica di Spotify" goes to the AI).
        if (t is "stop" or "basta" or "fermati" or "zitto" or "silenzio") return VoiceCommand.Stop;
        if (t is "torna in standby" or "vai in standby" or "standby" or "a dopo" or "grazie è tutto" or "grazie e tutto") return VoiceCommand.Standby;
        return VoiceCommand.None;
    }

    public static string Normalize(string text)
    {
        var d = text.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
        var s = Spaces().Replace(sb.ToString(), " ").Trim();
        // Whisper's usual spellings of the name.
        return JarvisName().Replace(s, "jarvis");
    }

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"\b(jervis|jarvi|giarvis|jarviss|charvis|jarbis)\b")] private static partial Regex JarvisName();
}

public enum VadEvent { None, SpeechStarted, SpeechEnded, NoSpeech, TooLong }

/// <summary>
/// Energy-based voice activity detection on 16-bit mono PCM: learns the background noise for the first frames,
/// then reports when speech starts and when it ends (a pause longer than <see cref="SilenceMs"/>). Cheap enough to run
/// on every 20 ms microphone buffer.
/// </summary>
public sealed class VoiceActivityDetector(int sampleRate = 16_000)
{
    public int SilenceMs { get; init; } = 1_000;
    public int NoSpeechTimeoutMs { get; init; } = 8_000;
    public int MaxUtteranceMs { get; init; } = 20_000;
    /// <summary>Minimum RMS considered speech, whatever the noise floor (16-bit scale).</summary>
    public double MinSpeechRms { get; init; } = 400;

    private double _noise = -1;
    private int _elapsedMs, _speechMs, _silenceMs, _loudFrames;
    public bool InSpeech { get; private set; }

    /// <summary>Feeds one buffer of little-endian 16-bit samples and returns what happened.</summary>
    public VadEvent Feed(ReadOnlySpan<byte> pcm16)
    {
        var samples = pcm16.Length / 2;
        if (samples == 0) return VadEvent.None;
        double sum = 0;
        for (var i = 0; i < samples; i++) { var s = (short)(pcm16[2 * i] | (pcm16[2 * i + 1] << 8)); sum += (double)s * s; }
        var rms = Math.Sqrt(sum / samples);
        var ms = samples * 1000 / sampleRate;
        _elapsedMs += ms;

        // Noise floor: average of the first 300 ms, then follows quiet frames slowly.
        if (_noise < 0) _noise = rms;
        else if (!InSpeech && _elapsedMs <= 300) _noise = (_noise + rms) / 2;
        var threshold = Math.Max(MinSpeechRms, _noise * 3);

        var loud = rms > threshold;
        if (!InSpeech)
        {
            if (!loud && _elapsedMs > 300) _noise = _noise * 0.95 + rms * 0.05;
            _loudFrames = loud ? _loudFrames + 1 : 0;
            if (_loudFrames >= 3) { InSpeech = true; _speechMs = 0; _silenceMs = 0; return VadEvent.SpeechStarted; }
            return _elapsedMs >= NoSpeechTimeoutMs ? VadEvent.NoSpeech : VadEvent.None;
        }

        _speechMs += ms;
        _silenceMs = loud ? 0 : _silenceMs + ms;
        if (_silenceMs >= SilenceMs) { InSpeech = false; return VadEvent.SpeechEnded; }
        return _speechMs >= MaxUtteranceMs ? VadEvent.TooLong : VadEvent.None;
    }
}

/// <summary>Splits an answer into sentences so speech can start after the first one is synthesized.</summary>
public static partial class Sentences
{
    public static IReadOnlyList<string> Split(string text)
    {
        var parts = new List<string>();
        foreach (Match m in Sentence().Matches(text))
        {
            var s = m.Value.Trim();
            if (s.Length > 0) parts.Add(s);
        }
        return parts.Count > 0 ? parts : new[] { text.Trim() }.Where(s => s.Length > 0).ToList();
    }

    [GeneratedRegex(@"[^.!?…\n]+(?:[.!?…]+|\n|$)")] private static partial Regex Sentence();
}
