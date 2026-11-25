using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PcControlCenter.Core.Jarvis;

public enum VoiceCommand { None, Wake, Stop, Standby }

/// <summary>
/// The fixed phrases handled locally, without the AI: the wake word and the stop / standby commands. Matching is
/// tolerant to punctuation, accents, the usual mis-hearings of "Jarvis" ("Giarvis", "Jervis", "Charvis"…) and small
/// recognition errors (edit distance), in Italian and English.
/// </summary>
public static partial class VoiceCommands
{
    private static readonly string[] Names = { "jarvis", "giarvis", "iarvis", "jervis", "giervis", "charvis" };

    /// <summary>
    /// Phrases given to the local grammar recognizers. The Italian recognizer hears an Italian speaker say "Jarvis" as
    /// "Giarvis"/"Iarvis", so the spoken variants are listed too; they all normalize to "jarvis".
    /// </summary>
    public static readonly IReadOnlyDictionary<string, VoiceCommand> Phrases = BuildPhrases();

    /// <summary>English phrases for an en-US recognizer (if installed), which hears "Jarvis wake up" far better.</summary>
    public static readonly IReadOnlyList<string> EnglishPhrases = new[] { "jarvis wake up", "hey jarvis", "jarvis", "jarvis stop", "ok jarvis", "wake up jarvis" };

    private static Dictionary<string, VoiceCommand> BuildPhrases()
    {
        var d = new Dictionary<string, VoiceCommand>(StringComparer.Ordinal);
        foreach (var n in Names)
        {
            foreach (var w in new[] { "wake up", "svegliati", "sveglia", "svegliarti", "sei sveglio", "ci sei", "attivati", "sono qui" }) d[$"{n} {w}"] = VoiceCommand.Wake;
            foreach (var w in new[] { "ehi", "hey", "ei", "ok", "ciao" }) d[$"{w} {n}"] = VoiceCommand.Wake;
            d[$"svegliati {n}"] = VoiceCommand.Wake;
            foreach (var w in new[] { "stop", "fermati", "basta", "aspetta", "interrompi", "zitto", "silenzio", "smettila" }) d[$"{n} {w}"] = VoiceCommand.Stop;
            foreach (var w in new[] { "torna in standby", "standby", "vai in standby", "a dopo", "riposati" }) d[$"{n} {w}"] = VoiceCommand.Standby;
        }
        return d;
    }

    private static readonly string[] WakeTails = { "wake up", "svegliati", "sveglia", "svegliarti", "sei sveglio", "ci sei", "attivati" };
    private static readonly string[] WakeHeads = { "ehi", "hey", "ei", "ok", "ciao" };
    private static readonly string[] StopWords = { "stop", "fermati", "basta", "aspetta", "interrompi", "zitto", "silenzio", "smettila", "ferma", "fermo" };

    /// <summary>Classifies a transcript spoken while JARVIS is active (Whisper output): only short, explicit commands count.</summary>
    public static VoiceCommand Classify(string text)
    {
        var t = Normalize(text);
        if (t.Length == 0) return VoiceCommand.None;
        if (Phrases.TryGetValue(t, out var exact)) return exact;
        // Without the name: only when the whole utterance is the command (so "stop alla musica di Spotify" goes to the AI).
        if (t is "stop" or "basta" or "fermati" or "zitto" or "silenzio" or "aspetta" or "interrompi" or "smettila" or "basta cosi" or "ok basta" or "ferma" or "fermo") return VoiceCommand.Stop;
        if (t is "torna in standby" or "vai in standby" or "standby" or "a dopo" or "grazie e tutto" or "e tutto grazie" or "nient altro" or "niente altro grazie") return VoiceCommand.Standby;
        return MatchWake(t) ? VoiceCommand.Wake : VoiceCommand.None;
    }

    /// <summary>
    /// Free-text wake detection for a transcript (Whisper fallback): "Jarvis, svegliati", "ehi Jarvis", "Jarvis wake up",
    /// tolerating one wrong letter per word ("svegliatti", "jarvys"). The utterance must be short: a sentence that only
    /// mentions Jarvis is not a wake-up.
    /// </summary>
    public static bool MatchWake(string text)
    {
        var t = Normalize(text);
        var words = t.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length is 0 or > 5) return false;
        var nameAt = Array.FindIndex(words, w => IsName(w));
        if (nameAt < 0) return false;
        var rest = string.Join(' ', words.Where((_, i) => i != nameAt));
        if (rest.Length == 0) return false; // the bare name is not enough (too many false positives)
        if (nameAt > 0 && WakeHeads.Any(h => Close(string.Join(' ', words.Take(nameAt)), h))) return true;
        var tail = string.Join(' ', words.Skip(nameAt + 1));
        return WakeTails.Any(w => Close(tail, w)) || (nameAt > 0 && WakeTails.Any(w => Close(string.Join(' ', words.Take(nameAt)), w)));
    }

    /// <summary>Stop command during speech: "Jarvis basta", "fermati", "aspetta"… (short utterance only).</summary>
    public static bool MatchStop(string text)
    {
        var words = Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !IsName(w)).ToArray();
        return words.Length is > 0 and <= 2 && words.Any(w => StopWords.Any(s => Close(w, s)));
    }

    private static readonly Regex Yes = new(@"^(?:si|confermo|conferma|confermato|invia|invialo|inviala|mandalo|mandala|procedi|vai|ok|okay|certo|esatto|va bene|d accordo|fallo|yes)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex No = new(@"^(?:no|non|annulla|lascia|aspetta|stop|fermo|basta|niente|nessuno|cancella)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Spoken answer to "Confermi?": true = yes, false = no, null = unclear (ask again; never treated as yes).</summary>
    public static bool? ClassifyConfirmation(string text)
    {
        var n = IntentRouter.Norm(IntentRouter.Clean(text));
        if (No.IsMatch(n)) return false;
        if (Yes.IsMatch(n)) return true;
        return null;
    }

    private static bool IsName(string w) => w == "jarvis" || Distance(w, "jarvis") <= 1 || w is "giarvis" or "iarvis" or "jervis" or "charvis" or "jarbis" or "garvis";

    private static bool Close(string a, string b) => a == b || (b.Length >= 5 && Distance(a, b) <= Math.Max(1, b.Length / 6));

    public static int Distance(string a, string b)
    {
        if (a == b) return 0;
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (var j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }

    public static string Normalize(string text)
    {
        var d = text.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
        var s = Spaces().Replace(sb.ToString(), " ").Trim();
        // Whisper's and the recognizers' usual spellings of the name.
        return JarvisName().Replace(s, "jarvis");
    }

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"\b(jervis|jarvi|giarvis|iarvis|giervis|jarviss|charvis|jarbis|jarvys|garvis)\b")] private static partial Regex JarvisName();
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
    /// <summary>Consecutive loud frames needed to start (3 × 20 ms).</summary>
    public int StartFrames { get; init; } = 3;

    private double _noise = -1;
    private int _elapsedMs, _speechMs, _silenceMs, _loudFrames;
    public bool InSpeech { get; private set; }
    public double LastRms { get; private set; }
    public double NoiseFloor => Math.Max(_noise, 0);

    /// <summary>
    /// Starts already in speech (barge-in: the user is talking when listening begins). The noise floor must come from
    /// before the speech (otherwise the user's own voice would be taken as background and the request cut short).
    /// </summary>
    public void ForceSpeech(double noiseFloor = 300)
    {
        InSpeech = true; _speechMs = 0; _silenceMs = 0;
        _noise = Math.Clamp(noiseFloor, 50, 2000);
        _elapsedMs = Math.Max(_elapsedMs, 301); // skip the initial noise-learning window
    }

    /// <summary>Feeds one buffer of little-endian 16-bit samples and returns what happened.</summary>
    public VadEvent Feed(ReadOnlySpan<byte> pcm16)
    {
        var samples = pcm16.Length / 2;
        if (samples == 0) return VadEvent.None;
        var rms = AudioMath.Rms(pcm16);
        LastRms = rms;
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
            if (_loudFrames >= StartFrames) { InSpeech = true; _speechMs = 0; _silenceMs = 0; return VadEvent.SpeechStarted; }
            return _elapsedMs >= NoSpeechTimeoutMs ? VadEvent.NoSpeech : VadEvent.None;
        }

        _speechMs += ms;
        _silenceMs = loud ? 0 : _silenceMs + ms;
        if (_silenceMs >= SilenceMs) { InSpeech = false; return VadEvent.SpeechEnded; }
        return _speechMs >= MaxUtteranceMs ? VadEvent.TooLong : VadEvent.None;
    }
}

public static class AudioMath
{
    public static double Rms(ReadOnlySpan<byte> pcm16)
    {
        var samples = pcm16.Length / 2;
        if (samples == 0) return 0;
        double sum = 0;
        for (var i = 0; i < samples; i++) { var s = (short)(pcm16[2 * i] | (pcm16[2 * i + 1] << 8)); sum += (double)s * s; }
        return Math.Sqrt(sum / samples);
    }

    public static double Rms(ReadOnlySpan<float> samples)
    {
        if (samples.Length == 0) return 0;
        double sum = 0;
        foreach (var s in samples) sum += (double)s * s;
        return Math.Sqrt(sum / samples.Length) * 32768.0; // same scale as 16-bit PCM
    }
}

/// <summary>
/// Barge-in detection while JARVIS is speaking: decides whether the microphone hears the USER, not JARVIS's own voice
/// coming back from the speakers.
///
/// Without a hardware echo canceller the microphone signal during playback is echo + user. The detector keeps the
/// playback level (reference signal, fed by the player) and learns the acoustic coupling: how loud the echo is in the
/// microphone for a given playback level (minimum-tracking of mic/playback, so the user's voice does not inflate it).
/// Speech is reported only when the microphone is clearly above the predicted echo AND above the noise floor for
/// <see cref="TriggerMs"/>. With headphones the coupling is ~0, so the user is detected quickly; with speakers the
/// threshold rises with JARVIS's own volume, which avoids self-interruption.
/// If the OS already applies echo cancellation (communications endpoint), the coupling simply stays low.
/// </summary>
public sealed class BargeInDetector
{
    /// <summary>Microphone must exceed the predicted echo by this factor.</summary>
    public double EchoMargin { get; set; } = 2.5;
    /// <summary>…and the noise floor by this factor.</summary>
    public double NoiseMargin { get; set; } = 3.5;
    /// <summary>Absolute minimum RMS (16-bit scale) for user speech.</summary>
    public double MinRms { get; set; } = 700;
    /// <summary>Sustained time above threshold before reporting (avoids clicks, coughs and echo peaks).</summary>
    public int TriggerMs { get; set; } = 220;
    /// <summary>Ignore the first part of each playback while the coupling estimate settles.</summary>
    public int WarmupMs { get; set; } = 250;

    private double _noise = 300;
    private double _coupling = 0.6;          // echo RMS / playback RMS; starts pessimistic (speakers)
    private bool _couplingLearned;
    private double _playRms;
    private int _aboveMs, _playMs;
    private readonly object _lock = new();

    public double Coupling { get { lock (_lock) return _coupling; } }
    public double NoiseFloor { get { lock (_lock) return _noise; } }
    public bool CouplingLearned { get { lock (_lock) return _couplingLearned; } }

    /// <summary>Playback level of what is being played right now (reference). 0 when silent.</summary>
    public void FeedPlayback(double rms)
    {
        lock (_lock) { _playRms = _playRms * 0.5 + rms * 0.5; }
    }

    public void PlaybackStarted() { lock (_lock) { _playMs = 0; _aboveMs = 0; } }

    /// <summary>Feeds one microphone frame; returns true once the user is speaking over JARVIS.</summary>
    public bool FeedMic(double micRms, int frameMs)
    {
        lock (_lock)
        {
            _playMs += frameMs;
            var play = _playRms;
            if (play < 50)
            {
                // Playback silent (pause between sentences): mic level is noise or the user.
                if (micRms < _noise * 2) _noise = _noise * 0.97 + micRms * 0.03;
            }
            else if (_playMs > 60)
            {
                // Learn the coupling from frames where the mic is plausibly only echo: track the minimum ratio, rising slowly.
                var ratio = Math.Max(0, micRms - _noise) / play;
                if (!_couplingLearned) { _coupling = Math.Min(_coupling, Math.Max(ratio, 0.01)); if (_playMs > WarmupMs) _couplingLearned = true; }
                else if (ratio < _coupling) _coupling = _coupling * 0.7 + ratio * 0.3;
                else _coupling = Math.Min(2.0, _coupling * 1.002);
            }

            if (_playMs < WarmupMs && play >= 50) { _aboveMs = 0; return false; }
            var predictedEcho = _noise + _coupling * play;
            var threshold = Math.Max(MinRms, Math.Max(predictedEcho * EchoMargin, _noise * NoiseMargin));
            _aboveMs = micRms > threshold ? _aboveMs + frameMs : Math.Max(0, _aboveMs - frameMs / 2);
            if (_aboveMs < TriggerMs) return false;
            _aboveMs = 0;
            return true;
        }
    }
}

/// <summary>Splits an answer into sentences so speech can start after the first one is synthesized.</summary>
public static partial class Sentences
{
    public static IReadOnlyList<string> Split(string text)
    {
        var s = new SentenceStream();
        var parts = s.Push(text).ToList();
        parts.AddRange(s.Flush());
        return parts;
    }

    [GeneratedRegex(@"[^.!?…\n]+(?:[.!?…]+|\n|$)")] internal static partial Regex Sentence();
}

/// <summary>
/// Incremental sentence segmentation for streamed text: emits a sentence as soon as it is complete, so the first one can
/// be spoken while the AI is still writing the rest. Does not split decimals (3.5), abbreviations (es., ecc., Dott.),
/// versions or URLs; very long sentences are cut at a comma/semicolon so speech starts quickly.
/// </summary>
public sealed class SentenceStream
{
    private readonly StringBuilder _buffer = new();
    public int MaxChars { get; init; } = 220;

    private static readonly HashSet<string> Abbreviations = new(StringComparer.OrdinalIgnoreCase)
    {
        "es", "ecc", "etc", "dott", "dr", "sig", "sigg", "prof", "ing", "avv", "geom", "pag", "n", "nr", "art", "cap", "vs", "ca", "max", "min", "tel", "p", "s", "st", "mr", "mrs",
    };

    public IEnumerable<string> Push(string delta)
    {
        _buffer.Append(delta);
        while (TryCut(out var sentence)) if (sentence.Length > 0) yield return sentence;
    }

    public IEnumerable<string> Flush()
    {
        var rest = _buffer.ToString().Trim();
        _buffer.Clear();
        if (rest.Length > 0) yield return rest;
    }

    private bool TryCut(out string sentence)
    {
        sentence = "";
        var s = _buffer.ToString();
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c == '\n') return Cut(s, i + 1, out sentence);
            if (c is not ('.' or '!' or '?' or '…' or ';' or ':')) continue;
            // Consume runs like "?!" or "...".
            var end = i;
            while (end + 1 < s.Length && s[end + 1] is '.' or '!' or '?' or '…') end++;
            if (end + 1 >= s.Length) return false; // need the next char to decide
            var next = s[end + 1];
            if (c == '.' && end == i)
            {
                if (char.IsDigit(next)) continue;                                        // 3.5, v2.1
                if (!char.IsWhiteSpace(next)) continue;                                  // www.kicad.org, file.txt
                var word = PrecedingWord(s, i);
                if (Abbreviations.Contains(word) || (word.Length == 1 && char.IsUpper(word[0]))) continue; // es. / J. R. R.
            }
            if (c is ';' or ':' && end + 1 - Start(s) < MaxChars / 2) continue;           // only cut at ; and : in long sentences
            if (!char.IsWhiteSpace(next) && next is not ('"' or '»' or ')')) continue;
            return Cut(s, end + 1, out sentence);
        }
        if (s.Length > MaxChars)
        {
            var at = s.LastIndexOfAny(new[] { ',', ';', ':' }, Math.Min(s.Length - 1, MaxChars));
            if (at > MaxChars / 3) return Cut(s, at + 1, out sentence);
            var space = s.LastIndexOf(' ', Math.Min(s.Length - 1, MaxChars));
            if (space > MaxChars / 2) return Cut(s, space + 1, out sentence);
        }
        return false;
    }

    private static int Start(string s) { var i = 0; while (i < s.Length && char.IsWhiteSpace(s[i])) i++; return i; }

    private bool Cut(string s, int length, out string sentence)
    {
        sentence = s[..length].Trim();
        _buffer.Remove(0, length);
        return true;
    }

    private static string PrecedingWord(string s, int dot)
    {
        var start = dot;
        while (start > 0 && char.IsLetter(s[start - 1])) start--;
        return s[start..dot];
    }
}

/// <summary>
/// Prepares text for the speech engine: removes markdown, emoji and URLs (never read aloud), expands symbols and
/// rewrites English/technical words the Italian voices mispronounce ("WhatsApp" → "Uotsàp", "ESP32" → "E S P 32").
/// The lexicon is phonetic Italian spelling, so it works with every engine (Windows, Piper, Kokoro, Azure).
/// </summary>
public static partial class SpeechText
{
    private static readonly (Regex Pattern, string Say)[] Lexicon = new (string Word, string Say)[]
    {
        ("WhatsApp", "Uotsàp"), ("YouTube", "Iutùb"), ("Google", "Gùgol"), ("Chrome", "Cròum"), ("Spotify", "Spòtifai"),
        ("Windows", "Uìndous"), ("Microsoft", "Màicrosoft"), ("Discord", "Dìscord"), ("GitHub", "Ghìt-hab"), ("KiCad", "Chi-Càd"),
        ("ESP32", "E S P trentadue"), ("ESP8266", "E S P ottantadue sessantasei"), ("Raspberry Pi", "Ràsberri Pai"), ("Raspberry", "Ràsberri"),
        ("Wi-Fi", "uài fài"), ("WiFi", "uài fài"), ("Bluetooth", "Blùtut"), ("USB", "u esse bi"), ("HDMI", "acca di emme i"),
        ("Firefox", "Fàiarfox"), ("Edge", "Ègg"), ("Steam", "Stìm"), ("Twitch", "Tuìc"), ("Netflix", "Nètflix"), ("Amazon", "Àmazon"),
        ("Telegram", "Tèlegram"), ("Instagram", "Instagràm"), ("Facebook", "Fèisbuk"), ("LinkedIn", "Linkedìn"), ("Outlook", "Àutluk"),
        ("Visual Studio Code", "Vìsual Stùdio Còud"), ("VS Code", "Vi Es Còud"), ("OBS", "O bi esse"), ("JARVIS", "Giàrvis"), ("Jarvis", "Giàrvis"),
        ("download", "dàunlod"), ("upload", "àplod"), ("online", "onlàin"), ("offline", "offlàin"), ("email", "imèil"), ("e-mail", "imèil"),
        ("tutorial", "tutòrial"), ("software", "sòftuer"), ("hardware", "àrduer"), ("browser", "bràuser"), ("smartphone", "smàrtfon"),
        ("OK", "okèi"), ("ok", "okèi"), ("AI", "A I"), ("PC", "pi ci"), ("CPU", "ci pi u"), ("GPU", "gi pi u"), ("SSD", "esse esse di"),
        ("RAM", "ram"), ("API", "a pi i"), ("URL", "u erre elle"), ("PDF", "pi di effe"), ("LED", "led"), ("IDE", "i di e"),
        ("Arduino IDE", "Arduino i di e"), ("FreeLLMAPI", "Free elle elle emme a pi i"), ("Qwen", "Cuèn"), ("Kokoro", "Kokòro"), ("Piper", "Pàiper"),
    }.Select(e => (new Regex(@"(?<![\p{L}\p{N}.])" + Regex.Escape(e.Word) + @"(?![\p{L}\p{N}]|\.[\p{L}])", e.Word.Any(char.IsLower) && e.Word.Any(char.IsUpper) ? RegexOptions.IgnoreCase | RegexOptions.CultureInvariant : RegexOptions.CultureInvariant), e.Say))
     .ToArray();

    /// <summary>Text ready to be spoken. <paramref name="phonetic"/> = apply the pronunciation lexicon.</summary>
    public static string Prepare(string text, bool phonetic = true)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var t = text;
        t = CodeBlock().Replace(t, " ");
        t = MarkdownLink().Replace(t, "$1");
        t = Url().Replace(t, m => Host(m.Value));
        t = Regex.Replace(t, @"[*_`#>|~]+", " ");
        t = Regex.Replace(t, @"^\s*[-•]\s+", "", RegexOptions.Multiline);
        t = Regex.Replace(t, @"^\s*\d+[.)]\s+", "", RegexOptions.Multiline);
        t = Emoji().Replace(t, "");
        t = Regex.Replace(t, @"(\d)\s*%", "$1 per cento");
        t = Regex.Replace(t, @"(\d)\s*°C", "$1 gradi");
        t = Regex.Replace(t, @"(\d)\s*GB\b", "$1 giga");
        t = Regex.Replace(t, @"(\d)\s*MB\b", "$1 mega");
        t = Regex.Replace(t, @"(\d)\s*ms\b", "$1 millisecondi");
        t = Regex.Replace(t, @"(\d+):(\d{2})\b", m => m.Groups[2].Value == "00" ? m.Groups[1].Value : $"{m.Groups[1].Value} e {m.Groups[2].Value}");
        t = t.Replace("&", " e ").Replace(" / ", " o ").Replace("→", ",").Replace("=", " uguale ");
        if (phonetic) foreach (var (pattern, say) in Lexicon) t = pattern.Replace(t, say);
        t = Regex.Replace(t, @"\s+", " ").Trim();
        return t;
    }

    private static string Host(string url)
    {
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) url = "https://" + url;
        return Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host.Replace("www.", "") : "il link";
    }

    [GeneratedRegex(@"```.*?```", RegexOptions.Singleline)] private static partial Regex CodeBlock();
    [GeneratedRegex(@"\[([^\]]+)\]\([^)]+\)")] private static partial Regex MarkdownLink();
    [GeneratedRegex(@"\b(?:https?://|www\.)\S+", RegexOptions.IgnoreCase)] private static partial Regex Url();
    [GeneratedRegex(@"[☀-➿️]|[\uD83C-\uDBFF][\uDC00-\uDFFF]")] private static partial Regex Emoji();
}
