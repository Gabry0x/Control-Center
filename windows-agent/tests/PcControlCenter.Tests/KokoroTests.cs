#if WINDOWS_DESKTOP
using KokoroSharp.Processing;
using PcControlCenter.Agent.Desktop.Voice;

namespace PcControlCenter.Tests;

public class KokoroTests
{
    [Fact]
    public void Long_punctuation_is_split_without_losing_tokens()
    {
        var tokens = Enumerable.Repeat(Tokenizer.Vocab['.'], 1200).ToArray();
        var segments = KokoroTts.SplitTokens(tokens);
        Assert.All(segments, segment => Assert.InRange(segment.Length, 1, 510));
        Assert.Equal(tokens, segments.SelectMany(segment => segment));
    }

    [Fact]
    public async Task Missing_model_is_reported()
    {
        using var tts = new KokoroTts(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        var error = await Assert.ThrowsAsync<FileNotFoundException>(() => tts.SpeakStreamAsync(Sentence(), CancellationToken.None));
        Assert.Contains("Kokoro", error.Message);
    }

    private static async IAsyncEnumerable<string> Sentence()
    {
        yield return "Buonasera.";
        await Task.CompletedTask;
    }
}
#endif
