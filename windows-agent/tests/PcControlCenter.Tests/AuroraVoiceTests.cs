using PcControlCenter.Agent.Services;
using Xunit;

namespace PcControlCenter.Tests;

public class AuroraVoiceTests
{
    [Fact]
    public void Pcm_is_wrapped_in_a_playable_wav_header()
    {
        var pcm = new byte[480];
        var wav = GeminiVoiceService.Wav(pcm, 24000);
        Assert.Equal(44 + pcm.Length, wav.Length);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal("WAVE", System.Text.Encoding.ASCII.GetString(wav, 8, 4));
        Assert.Equal(24000, BitConverter.ToInt32(wav, 24));
        Assert.Equal(pcm.Length, BitConverter.ToInt32(wav, 40));
    }

    [Theory]
    [InlineData("audio/L16;codec=pcm;rate=24000", 24000)]
    [InlineData("audio/L16;rate=16000", 16000)]
    [InlineData(null, 24000)]
    public void Sample_rate_comes_from_the_mime_type(string? mime, int rate) => Assert.Equal(rate, GeminiVoiceService.SampleRate(mime));

    [Fact]
    public void Google_day_changes_at_midnight_pacific()
    {
        // 07:59 UTC in December = 23:59 in California (PST, UTC-8).
        Assert.Equal("2026-12-14", GeminiVoiceService.GoogleDay(new DateTimeOffset(2026, 12, 15, 7, 59, 0, TimeSpan.Zero)));
        Assert.Equal("2026-12-15", GeminiVoiceService.GoogleDay(new DateTimeOffset(2026, 12, 15, 8, 1, 0, TimeSpan.Zero)));
    }

    [Fact]
    public async Task Gemini_stops_before_the_daily_limit()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pcc-voice-" + Guid.NewGuid().ToString("N"));
        var day = GeminiVoiceService.GoogleDay(DateTimeOffset.UtcNow);
        Directory.CreateDirectory(Path.Combine(dir, "jarvis"));
        File.WriteAllText(Path.Combine(dir, "jarvis", "voice-usage.json"), $$"""{"day":"{{day}}","used":95,"blockedUntil":"0001-01-01T00:00:00+00:00"}""");
        var g = new GeminiVoiceService(dir);
        Assert.False(g.Usage(100).Available);
        var e = await Assert.ThrowsAsync<GeminiVoiceService.Unavailable>(() => g.SynthesizeAsync("key", "ciao", "Kore", null, 100, CancellationToken.None));
        Assert.Contains("95", e.Message);
    }
}
