namespace PcControlCenter.Plugins.Media;

/// <summary>
/// Controls Spotify (and any player owning the system media session) with media keys.
/// This needs no Spotify account/OAuth; it acts on the player that currently has media focus.
/// </summary>
public sealed class SpotifyPlugin(IMediaKeyService keys) : BuiltinPlugin
{
    protected override string Id => "com.pcc.spotify";
    protected override string Name => "Spotify & Media";
    protected override string Description => "Play/pause, next and previous track for Spotify via system media keys.";
    protected override string Icon => "music_note";
    protected override string[] RequestedPermissions => new[] { P.MediaControl };

    protected override IEnumerable<IActionHandler> Build()
    {
        yield return Key("spotify.play_pause", "Play / Pause", "spotify_play_pause", MediaKey.PlayPause);
        yield return Key("spotify.next", "Next track", "spotify_next_track", MediaKey.Next);
        yield return Key("spotify.previous", "Previous track", "spotify_previous_track", MediaKey.Previous);
        yield return Key("spotify.stop", "Stop", "spotify_stop", MediaKey.Stop);
    }

    private IActionHandler Key(string type, string title, string tool, MediaKey key) => DelegateActionHandler.Sync(new ActionTypeDescriptor
    {
        Type = type, Title = title, Category = "media",
        Description = $"{title} on Spotify (sends the media key to the active player).",
        RequiredPermissions = new[] { P.MediaControl }, AiToolName = tool,
    }, _ => { keys.Send(key); return ActionResult.Ok(title); });
}
