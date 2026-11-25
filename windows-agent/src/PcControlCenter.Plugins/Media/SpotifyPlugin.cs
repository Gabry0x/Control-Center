namespace PcControlCenter.Plugins.Media;

/// <summary>
/// Spotify control without a developer account: Windows SMTC (now playing, cover, progress, shuffle, repeat,
/// play/pause/next/previous) targeted at the Spotify session, falling back to media keys when SMTC is not
/// available. Volume uses Spotify's own session in the Windows mixer. Playlists require the Spotify Web API
/// (not implemented; see documentation/MODULES.md).
/// </summary>
public sealed class SpotifyPlugin(IMediaKeyService keys, IAudioMixer mixer, INowPlayingService? media = null) : BuiltinPlugin
{
    protected override string Id => "com.pcc.spotify";
    protected override string Name => "Spotify & Media";
    protected override string Description => "Play/pause, next and previous track for Spotify via system media keys.";
    protected override string Icon => "music_note";
    protected override string[] RequestedPermissions => new[] { P.MediaControl, P.AudioControl };

    protected override IEnumerable<IActionHandler> Build()
    {
        yield return Key("spotify.play_pause", "Play / Pause", "spotify_play_pause", MediaKey.PlayPause);
        yield return Key("spotify.next", "Next track", "spotify_next_track", MediaKey.Next);
        yield return Key("spotify.previous", "Previous track", "spotify_previous_track", MediaKey.Previous);
        yield return Key("spotify.stop", "Stop", "spotify_stop", MediaKey.Stop);
        yield return Explicit("spotify.pause", "Pause", "spotify_pause", "pause");
        yield return Explicit("spotify.play", "Play", "spotify_play", "play");
        foreach (var h in SmtcHandlers()) yield return h;
        yield return DelegateActionHandler.Sync(new ActionTypeDescriptor
        {
            Type = "spotify.set_volume", Title = "Spotify volume", Category = "media",
            Description = "Sets Spotify's own volume in the Windows mixer (Spotify must be playing or paused).",
            RequiredPermissions = new[] { P.AudioControl }, AiToolName = "spotify_set_volume",
            Parameters = new[] { new ParameterSpec { Name = "level", Kind = ParameterKind.Integer, Required = true, Min = 0, Max = 100 } },
        }, ctx =>
        {
            if (!mixer.IsSupported) return ActionResult.Fail("Audio control is not available on this system");
            return mixer.SetSessionVolume("Spotify", ctx.GetInt("level")!.Value) > 0
                ? ActionResult.Ok($"Spotify volume {ctx.GetInt("level")}%")
                : ActionResult.Fail("Spotify has no active audio session (start playback first)");
        });
    }

    private IActionHandler Key(string type, string title, string tool, MediaKey key) => new DelegateActionHandler(new ActionTypeDescriptor
    {
        Type = type, Title = title, Category = "media",
        Description = $"{title} on Spotify.",
        RequiredPermissions = new[] { P.MediaControl }, AiToolName = tool,
    }, async (_, ct) =>
    {
        var command = key switch { MediaKey.PlayPause => "toggle", MediaKey.Next => "next", MediaKey.Previous => "previous", _ => "stop" };
        if (media is { IsSupported: true } && await media.CommandAsync("Spotify", command, null, ct)) return ActionResult.Ok(title);
        keys.Send(key); // fallback: the player with media focus receives the key
        return ActionResult.Ok(title + " (media key)");
    });

    /// <summary>
    /// Pause / play as explicit commands (not a toggle): "metti in pausa" must never restart the music. Needs the media
    /// session (SMTC); without it the request fails instead of pressing the play/pause key blindly.
    /// </summary>
    private IActionHandler Explicit(string type, string title, string tool, string command) => new DelegateActionHandler(new ActionTypeDescriptor
    {
        Type = type, Title = title, Category = "media",
        Description = $"{title} Spotify (explicit, not a toggle).",
        RequiredPermissions = new[] { P.MediaControl }, AiToolName = tool,
    }, async (_, ct) =>
    {
        if (media is not { IsSupported: true }) return ActionResult.Fail("The Spotify media session is not available on this agent");
        return await media.CommandAsync("Spotify", command, null, ct) ? ActionResult.Ok(title) : ActionResult.Fail("Spotify is not open or did not accept the command");
    });

    /// <summary>
    /// JSON shape shared by the spotify.now_playing action and the "media" event of the event stream.
    /// "thumbnail" (a data: URI) is present only when the cover was read.
    /// </summary>
    public static JsonObject ToJson(NowPlaying np)
    {
        var o = new JsonObject
        {
            ["app"] = np.SourceApp, ["title"] = np.Title, ["artist"] = np.Artist, ["album"] = np.Album, ["status"] = np.PlaybackStatus,
            ["positionSeconds"] = np.PositionSeconds, ["durationSeconds"] = np.DurationSeconds, ["shuffle"] = np.Shuffle, ["repeat"] = np.Repeat,
            ["canSeek"] = np.CanSeek, ["volume"] = np.Volume,
        };
        if (np.ThumbnailBase64 is not null) o["thumbnail"] = "data:image/jpeg;base64," + np.ThumbnailBase64;
        return o;
    }

    /// <summary>Spotify's own volume in the Windows mixer, or null when it has no audio session.</summary>
    public static int? SessionVolume(IAudioMixer mixer)
    {
        if (!mixer.IsSupported) return null;
        try { return mixer.GetSessions().FirstOrDefault(s => s.ProcessName.Equals("Spotify", StringComparison.OrdinalIgnoreCase))?.Volume; }
        catch (Exception) { return null; }
    }

    private IEnumerable<IActionHandler> SmtcHandlers()
    {
        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "spotify.now_playing", Title = "Now playing", Category = "media", ReadOnly = true,
            Description = "Title, artist, album, cover, progress, shuffle and repeat of the Spotify session (Windows media controls).",
            RequiredPermissions = new[] { P.MediaControl }, AiToolName = "spotify_now_playing",
        }, async (_, ct) =>
        {
            if (media is not { IsSupported: true }) return ActionResult.Fail("Now playing requires Windows 10 1809+ media controls");
            var np = await media.GetAsync("Spotify", ct);
            if (np is null) return ActionResult.Fail("Spotify is not running or has no active media session");
            return ActionResult.Ok($"{np.Title} — {np.Artist}", ToJson(np with { Volume = SessionVolume(mixer) }));
        });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "spotify.seek", Title = "Seek", Category = "media",
            Description = "Moves Spotify playback to a position in the current track, in seconds.",
            RequiredPermissions = new[] { P.MediaControl }, AiToolName = "spotify_seek",
            Parameters = new[] { new ParameterSpec { Name = "positionSeconds", Kind = ParameterKind.Number, Required = true, Min = 0, Max = 86400 } },
        }, async (ctx, ct) =>
        {
            if (media is not { IsSupported: true }) return ActionResult.Fail("Seeking requires Windows 10 1809+ media controls");
            var seconds = ctx.Parameters["positionSeconds"] is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number ? ParameterValidator.ToDouble(v) : -1;
            if (seconds < 0) return ActionResult.Invalid(new[] { "positionSeconds must be a number of seconds" });
            return await media.CommandAsync("Spotify", "seek", seconds.ToString(System.Globalization.CultureInfo.InvariantCulture), ct)
                ? ActionResult.Ok($"Moved to {TimeSpan.FromSeconds(seconds):m\\:ss}")
                : ActionResult.Fail("Spotify did not accept the new position (it may not allow seeking from other apps)");
        });

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "spotify.set_shuffle", Title = "Shuffle", Category = "media",
            Description = "Turns Spotify shuffle on or off.", RequiredPermissions = new[] { P.MediaControl }, AiToolName = "spotify_set_shuffle",
            Parameters = new[] { new ParameterSpec { Name = "enabled", Kind = ParameterKind.Boolean, Required = true } },
        }, async (ctx, ct) => media is { IsSupported: true } && await media.CommandAsync("Spotify", "shuffle", ctx.GetBool("enabled").ToString(), ct)
            ? ActionResult.Ok("Shuffle " + (ctx.GetBool("enabled") ? "on" : "off")) : ActionResult.Fail("Spotify session not available or shuffle not supported"));

        yield return new DelegateActionHandler(new ActionTypeDescriptor
        {
            Type = "spotify.set_repeat", Title = "Repeat", Category = "media",
            Description = "Sets Spotify repeat mode.", RequiredPermissions = new[] { P.MediaControl }, AiToolName = "spotify_set_repeat",
            Parameters = new[] { new ParameterSpec { Name = "mode", Kind = ParameterKind.Enum, Required = true, EnumValues = new[] { "none", "track", "list" } } },
        }, async (ctx, ct) => media is { IsSupported: true } && await media.CommandAsync("Spotify", "repeat", ctx.GetString("mode"), ct)
            ? ActionResult.Ok("Repeat " + ctx.GetString("mode")) : ActionResult.Fail("Spotify session not available or repeat not supported"));
    }
}
