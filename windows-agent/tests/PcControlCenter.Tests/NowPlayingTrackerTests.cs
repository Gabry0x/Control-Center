using PcControlCenter.Core.Platform;
using PcControlCenter.Plugins.Media;

namespace PcControlCenter.Tests;

public class NowPlayingTrackerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private static NowPlaying Np(string title = "Song", string status = "playing", double position = 10, bool shuffle = false, string? cover = null) =>
        new("Spotify.exe", title, "Artist", "Album", cover, position, 200, status, shuffle, "none");

    [Fact]
    public void Sends_first_sample_then_only_changes()
    {
        var t = new NowPlayingTracker(TimeSpan.FromSeconds(5));
        var (first, data) = t.Update(Np(), T0);
        Assert.True(first);
        Assert.Equal("Song", data!["title"]!.GetValue<string>());

        Assert.False(t.Update(Np(position: 11), T0.AddSeconds(1)).Send);           // progress alone: client extrapolates
        Assert.True(t.Update(Np(status: "paused", position: 12), T0.AddSeconds(2)).Send);
        Assert.True(t.Update(Np(status: "paused", position: 12, shuffle: true), T0.AddSeconds(3)).Send);
        Assert.True(t.Update(Np(title: "Next", position: 0), T0.AddSeconds(4)).Send);
    }

    [Fact]
    public void Volume_change_is_sent_and_included()
    {
        var t = new NowPlayingTracker(TimeSpan.FromSeconds(5));
        t.Update(Np() with { Volume = 80, CanSeek = true }, T0);
        var (send, data) = t.Update(Np(position: 11) with { Volume = 40, CanSeek = true }, T0.AddSeconds(1));
        Assert.True(send);
        Assert.Equal(40, data!["volume"]!.GetValue<int>());
        Assert.True(data["canSeek"]!.GetValue<bool>());
    }

    [Fact]
    public void Heartbeat_and_seek_resend_position()
    {
        var t = new NowPlayingTracker(TimeSpan.FromSeconds(5));
        t.Update(Np(position: 10), T0);
        Assert.False(t.Update(Np(position: 13), T0.AddSeconds(3)).Send);
        Assert.True(t.Update(Np(position: 15), T0.AddSeconds(5)).Send);              // heartbeat
        Assert.True(t.Update(Np(position: 120), T0.AddSeconds(6)).Send);             // user seeked on the PC
    }

    [Fact]
    public void Closing_spotify_is_sent_once_as_null()
    {
        var t = new NowPlayingTracker(TimeSpan.FromSeconds(5));
        t.Update(Np(), T0);
        var (send, data) = t.Update(null, T0.AddSeconds(1));
        Assert.True(send);
        Assert.Null(data);
        Assert.False(t.Update(null, T0.AddSeconds(2)).Send);
        Assert.True(t.Update(Np(), T0.AddSeconds(3)).Send);
    }

    [Fact]
    public void Cover_is_read_until_sent_with_retries_spread_over_time()
    {
        var t = new NowPlayingTracker(TimeSpan.FromSeconds(5), maxCoverAttempts: 3);
        Assert.True(t.ShouldReadCover(Np(), T0));
        Assert.False(t.ShouldReadCover(Np(), T0.AddSeconds(0.5)));                 // next try only after 1 s
        Assert.True(t.ShouldReadCover(Np(), T0.AddSeconds(1)));
        Assert.True(t.ShouldReadCover(Np(), T0.AddSeconds(2)));
        Assert.False(t.ShouldReadCover(Np(), T0.AddSeconds(60)));                  // player never published a cover

        Assert.True(t.ShouldReadCover(Np(title: "Other"), T0.AddSeconds(61)));    // new track resets the budget
        var (send, data) = t.Update(Np(title: "Other", cover: "AAAA"), T0.AddSeconds(61));
        Assert.True(send);
        Assert.Equal("data:image/jpeg;base64,AAAA", data!["thumbnail"]!.GetValue<string>());
        Assert.False(t.ShouldReadCover(Np(title: "Other"), T0.AddSeconds(62)));    // already sent for this track
    }

    [Fact]
    public void A_stale_cover_is_replaced_after_the_recheck()
    {
        var t = new NowPlayingTracker(TimeSpan.FromSeconds(5));
        Assert.True(t.ShouldReadCover(Np(), T0));
        Assert.True(t.Update(Np(cover: "OLD"), T0).Send);
        Assert.False(t.ShouldReadCover(Np(), T0.AddSeconds(2)));
        Assert.True(t.ShouldReadCover(Np(), T0.AddSeconds(4)));                   // one recheck
        var (send, data) = t.Update(Np(cover: "NEW"), T0.AddSeconds(4));
        Assert.True(send);
        Assert.Equal("data:image/jpeg;base64,NEW", data!["thumbnail"]!.GetValue<string>());
        Assert.False(t.ShouldReadCover(Np(), T0.AddSeconds(30)));                 // only once
    }

    [Fact]
    public void The_same_cover_read_again_is_not_sent_again()
    {
        var t = new NowPlayingTracker(TimeSpan.FromSeconds(5));
        // Paused, so the unchanged position is not taken for a seek.
        t.ShouldReadCover(Np(status: "paused"), T0);
        t.Update(Np(status: "paused", cover: "SAME"), T0);
        Assert.True(t.ShouldReadCover(Np(status: "paused"), T0.AddSeconds(4)));
        Assert.False(t.Update(Np(status: "paused", cover: "SAME"), T0.AddSeconds(4)).Send);
    }
}
