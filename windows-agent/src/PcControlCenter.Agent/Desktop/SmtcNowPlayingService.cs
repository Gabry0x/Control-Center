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

    public async Task<NowPlaying?> GetAsync(string? appFilter, CancellationToken ct, bool includeThumbnail = true)
    {
        var session = await SessionAsync(appFilter);
        if (session is null) return null;
        var props = await session.TryGetMediaPropertiesAsync();
        var timeline = session.GetTimelineProperties();
        var playback = session.GetPlaybackInfo();
        string? thumb = null;
        if (includeThumbnail && props.Thumbnail is not null)
        {
            using var stream = (await props.Thumbnail.OpenReadAsync()).AsStreamForRead();
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms, ct);
            if (ms.Length is > 0 and < 2_000_000) thumb = Convert.ToBase64String(ms.ToArray());
        }
        var status = playback.PlaybackStatus.ToString().ToLowerInvariant();
        double? duration = timeline.EndTime > TimeSpan.Zero ? timeline.EndTime.TotalSeconds : null;
        double? position = null;
        if (duration is not null)
        {
            // Players (Spotify included) only refresh the timeline on state changes, so Position is the value at
            // LastUpdatedTime. While playing, advance it by the time elapsed since then.
            var p = timeline.Position;
            if (status == "playing" && timeline.LastUpdatedTime > DateTimeOffset.MinValue)
            {
                var elapsed = DateTimeOffset.Now - timeline.LastUpdatedTime;
                if (elapsed > TimeSpan.Zero) p += elapsed;
            }
            position = Math.Clamp(p.TotalSeconds, 0, duration.Value);
        }
        return new NowPlaying(session.SourceAppUserModelId, props.Title, props.Artist, props.AlbumTitle, thumb,
            position, duration, status, playback.IsShuffleActive, playback.AutoRepeatMode?.ToString().ToLowerInvariant(),
            CanSeek: duration is not null && playback.Controls.IsPlaybackPositionEnabled);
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
            "seek" => double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var seconds) && seconds >= 0
                && await s.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(seconds).Ticks),
            "repeat" => await s.TryChangeAutoRepeatModeAsync(value switch { "track" => MediaPlaybackAutoRepeatMode.Track, "list" => MediaPlaybackAutoRepeatMode.List, _ => MediaPlaybackAutoRepeatMode.None }),
            _ => false,
        };
    }
}
