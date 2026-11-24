using PcControlCenter.Core.Platform;
using Windows.Media;
using Windows.Media.Control;

namespace PcControlCenter.Agent.Desktop;

/// <summary>Windows System Media Transport Controls (documented WinRT API, Windows 10 1809+).</summary>
public sealed class SmtcNowPlayingService : INowPlayingService
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;

    public bool IsSupported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763);

    private async Task<GlobalSystemMediaTransportControlsSession?> SessionAsync(string? filter)
    {
        _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        if (string.IsNullOrEmpty(filter)) return _manager.GetCurrentSession();
        return _manager.GetSessions().FirstOrDefault(s => s.SourceAppUserModelId.Contains(filter, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<NowPlaying?> GetAsync(string? appFilter, CancellationToken ct)
    {
        var session = await SessionAsync(appFilter);
        if (session is null) return null;
        var props = await session.TryGetMediaPropertiesAsync();
        var timeline = session.GetTimelineProperties();
        var playback = session.GetPlaybackInfo();
        string? thumb = null;
        if (props.Thumbnail is not null)
        {
            using var stream = (await props.Thumbnail.OpenReadAsync()).AsStreamForRead();
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms, ct);
            if (ms.Length is > 0 and < 2_000_000) thumb = Convert.ToBase64String(ms.ToArray());
        }
        double? duration = timeline.EndTime > TimeSpan.Zero ? timeline.EndTime.TotalSeconds : null;
        return new NowPlaying(session.SourceAppUserModelId, props.Title, props.Artist, props.AlbumTitle, thumb,
            duration is null ? null : timeline.Position.TotalSeconds, duration, playback.PlaybackStatus.ToString().ToLowerInvariant(),
            playback.IsShuffleActive, playback.AutoRepeatMode?.ToString().ToLowerInvariant());
    }

    public async Task<bool> CommandAsync(string? appFilter, string command, string? value, CancellationToken ct)
    {
        var s = await SessionAsync(appFilter);
        if (s is null) return false;
        return command switch
        {
            "toggle" => await s.TryTogglePlayPauseAsync(),
            "play" => await s.TryPlayAsync(),
            "pause" => await s.TryPauseAsync(),
            "next" => await s.TrySkipNextAsync(),
            "previous" => await s.TrySkipPreviousAsync(),
            "stop" => await s.TryStopAsync(),
            "shuffle" => await s.TryChangeShuffleActiveAsync(bool.TryParse(value, out var on) && on),
            "repeat" => await s.TryChangeAutoRepeatModeAsync(value switch { "track" => MediaPlaybackAutoRepeatMode.Track, "list" => MediaPlaybackAutoRepeatMode.List, _ => MediaPlaybackAutoRepeatMode.None }),
            _ => false,
        };
    }
}
