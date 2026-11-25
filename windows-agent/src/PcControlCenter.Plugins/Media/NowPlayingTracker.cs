using System.Text.Json.Nodes;

namespace PcControlCenter.Plugins.Media;

/// <summary>
/// Decides which now-playing samples are worth pushing on the event stream. The stream samples the media session
/// every second but only sends when something visible changed (track, play state, shuffle, repeat, a seek), plus a
/// periodic heartbeat so the client can correct its locally extrapolated progress. The cover is read and sent once
/// per track (with a few retries, because players often publish it a moment after the title).
/// </summary>
public sealed class NowPlayingTracker(TimeSpan heartbeat, int maxCoverAttempts = 8)
{
    /// <summary>
    /// When to try reading the cover after a track starts (seconds): players often publish it a few seconds late, so
    /// the attempts are spread over half a minute instead of five in a row.
    /// </summary>
    private static readonly double[] CoverSchedule = { 0, 1, 2, 4, 7, 12, 20, 30 };
    /// <summary>
    /// Spotify sometimes still shows the previous track's cover right after a change: the cover is read once more
    /// this long after it was first sent, and sent again if it changed.
    /// </summary>
    private static readonly TimeSpan CoverRecheck = TimeSpan.FromSeconds(4);

    private static readonly TimeSpan SeekTolerance = TimeSpan.FromSeconds(2.5);

    private string? _state;
    private string? _track;
    private string? _coverSentFor;
    private int _coverHash;
    private DateTimeOffset _coverSentAt;
    private bool _coverRechecked;
    private DateTimeOffset _trackSeen;
    private int _coverAttempts;
    private bool _sentEmpty;
    private DateTimeOffset _lastSent = DateTimeOffset.MinValue;
    private double? _lastPosition;
    private bool _lastPlaying;

    public static string TrackKey(NowPlaying np) => $"{np.Title}\u001f{np.Artist}\u001f{np.Album}";

    /// <summary>True when the caller should read the (expensive) cover for this sample. Counts as one attempt.</summary>
    public bool ShouldReadCover(NowPlaying np, DateTimeOffset? at = null)
    {
        var now = at ?? DateTimeOffset.UtcNow;
        var track = TrackKey(np);
        if (track != _track) NewTrack(track, now);
        if (track == _coverSentFor)
        {
            if (_coverRechecked || now - _coverSentAt < CoverRecheck) return false;
            _coverRechecked = true;
            return true;
        }
        var limit = Math.Min(maxCoverAttempts, CoverSchedule.Length);
        if (_coverAttempts >= limit || now < _trackSeen + TimeSpan.FromSeconds(CoverSchedule[_coverAttempts])) return false;
        _coverAttempts++;
        return true;
    }

    private void NewTrack(string track, DateTimeOffset now) { _track = track; _trackSeen = now; _coverAttempts = 0; }

    /// <summary>
    /// Returns whether to send, and the payload (null payload = no media session: Spotify closed).
    /// </summary>
    public (bool Send, JsonObject? Data) Update(NowPlaying? np, DateTimeOffset now)
    {
        if (np is null)
        {
            if (_sentEmpty) return (false, null);
            _sentEmpty = true;
            _state = null; _track = null; _coverSentFor = null; _coverAttempts = 0; _coverRechecked = false; _lastPosition = null;
            _lastSent = now;
            return (true, null);
        }

        _sentEmpty = false;
        var track = TrackKey(np);
        if (track != _track) NewTrack(track, now);
        var playing = np.PlaybackStatus == "playing";
        var state = $"{track}\u001f{np.PlaybackStatus}\u001f{np.Shuffle}\u001f{np.Repeat}\u001f{np.Volume}\u001f{np.CanSeek}";
        var hash = np.ThumbnailBase64 is { } b ? StringComparer.Ordinal.GetHashCode(b) : 0;
        // A cover counts only if it is new for this track (the recheck may read the same image again).
        var hasCover = np.ThumbnailBase64 is not null && (track != _coverSentFor || hash != _coverHash);
        if (np.ThumbnailBase64 is not null && !hasCover) np = np with { ThumbnailBase64 = null };

        var send = state != _state || hasCover || now - _lastSent >= heartbeat || Seeked(np, now);
        if (!send) return (false, null);

        if (hasCover)
        {
            if (track != _coverSentFor) { _coverSentAt = now; _coverRechecked = false; }
            _coverSentFor = track; _coverHash = hash;
        }
        _state = state;
        _lastSent = now;
        _lastPosition = np.PositionSeconds;
        _lastPlaying = playing;
        return (true, SpotifyPlugin.ToJson(np));
    }

    /// <summary>The reported position differs from where the last sent position would be by now.</summary>
    private bool Seeked(NowPlaying np, DateTimeOffset now)
    {
        if (np.PositionSeconds is not { } actual || _lastPosition is not { } last) return false;
        var expected = last + (_lastPlaying ? (now - _lastSent).TotalSeconds : 0);
        return Math.Abs(actual - expected) > SeekTolerance.TotalSeconds;
    }
}
