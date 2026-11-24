using PcControlCenter.Core.Jarvis;
#if WINDOWS_DESKTOP
using PcControlCenter.Agent.Desktop.Voice;
using Windows.Media.SpeechRecognition;
#endif

namespace PcControlCenter.Tests;

public class VoiceLogicTests
{
#if WINDOWS_DESKTOP
    [Theory]
    [InlineData(SpeechRecognitionConfidence.Low, "Jarvis svegliati", VoiceCommand.Wake)]
    [InlineData(SpeechRecognitionConfidence.Low, "Jarvis stop", VoiceCommand.None)]
    [InlineData(SpeechRecognitionConfidence.High, "Jarvis stop", VoiceCommand.Stop)]
    [InlineData(SpeechRecognitionConfidence.Rejected, "Jarvis svegliati", VoiceCommand.None)]
    [InlineData(SpeechRecognitionConfidence.Low, "Apri Chrome", VoiceCommand.None)]
    public void Wake_grammar_accepts_low_confidence_only_for_wake_phrases(SpeechRecognitionConfidence confidence, string text, VoiceCommand expected)
    {
        Assert.Equal(expected, WakeWordListener.ClassifyResult(SpeechRecognitionResultStatus.Success, confidence, text));
    }

    [Fact]
    public void Failed_recognition_does_not_activate_wake_word()
    {
        Assert.Equal(VoiceCommand.None, WakeWordListener.ClassifyResult(SpeechRecognitionResultStatus.Unknown, SpeechRecognitionConfidence.High, "Jarvis svegliati"));
    }
#endif

    [Theory]
    [InlineData("Jarvis, wake up!", VoiceCommand.Wake)]
    [InlineData("Jarvis, sveglia!", VoiceCommand.Wake)]
    [InlineData("Jarvis stop.", VoiceCommand.Stop)]
    [InlineData("Jervis, fermati", VoiceCommand.Stop)]
    [InlineData("Stop", VoiceCommand.Stop)]
    [InlineData("Jarvis, torna in standby.", VoiceCommand.Standby)]
    [InlineData("Grazie, è tutto", VoiceCommand.Standby)]
    [InlineData("Stop alla musica di Spotify", VoiceCommand.None)]  // a real request: goes to the AI
    [InlineData("Apri Chrome e cerca Arduino", VoiceCommand.None)]
    public void Transcripts_are_classified(string text, VoiceCommand expected)
    {
        Assert.Equal(expected, VoiceCommands.Classify(text));
    }

    [Fact]
    public void Wake_grammar_includes_jarvis_sveglia()
    {
        Assert.True(VoiceCommands.Phrases.TryGetValue("jarvis sveglia", out var command));
        Assert.Equal(VoiceCommand.Wake, command);
    }

    private static byte[] Tone(int ms, short amplitude)
    {
        var n = 16 * ms;
        var b = new byte[n * 2];
        for (var i = 0; i < n; i++) { var s = (short)(amplitude * Math.Sin(2 * Math.PI * 440 * i / 16000.0)); b[2 * i] = (byte)s; b[2 * i + 1] = (byte)(s >> 8); }
        return b;
    }

    [Fact]
    public void Speech_start_and_end_are_detected_over_background_noise()
    {
        var vad = new VoiceActivityDetector { SilenceMs = 600 };
        var events = new List<VadEvent>();
        void Feed(byte[] chunk) { for (var i = 0; i < chunk.Length; i += 640) events.Add(vad.Feed(chunk.AsSpan(i, Math.Min(640, chunk.Length - i)))); }
        Feed(Tone(400, 80));      // quiet room
        Feed(Tone(1500, 6000));   // speaking
        Feed(Tone(800, 80));      // pause
        Assert.Equal(1, events.Count(e => e == VadEvent.SpeechStarted));
        Assert.Equal(1, events.Count(e => e == VadEvent.SpeechEnded));
        Assert.True(events.IndexOf(VadEvent.SpeechStarted) < events.IndexOf(VadEvent.SpeechEnded));
    }

    [Fact]
    public void Silence_only_times_out()
    {
        var vad = new VoiceActivityDetector { NoSpeechTimeoutMs = 1000 };
        var quiet = Tone(20, 60);
        VadEvent last = VadEvent.None;
        for (var i = 0; i < 60 && last == VadEvent.None; i++) last = vad.Feed(quiet);
        Assert.Equal(VadEvent.NoSpeech, last);
    }

    [Fact]
    public void Answers_are_split_into_sentences()
    {
        Assert.Equal(new[] { "Ho aperto Chrome.", "Ho avviato la ricerca!" }, Sentences.Split("Ho aperto Chrome. Ho avviato la ricerca!"));
        Assert.Equal(new[] { "Fatto" }, Sentences.Split("Fatto"));
    }
}
