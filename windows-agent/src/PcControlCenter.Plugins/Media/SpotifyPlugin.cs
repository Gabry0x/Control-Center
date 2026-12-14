using System.Net;
namespace PcControlCenter.Plugins.Media;

/// <summary>
/// Spotify control without a developer account: Windows SMTC (now playing, cover, progress, shuffle, repeat,
/// play/pause/next/previous) targeted at the Spotify session, falling back to media keys when SMTC is not
/// available. Volume uses Spotify's own session in the Windows mixer. Starting a chosen song, album, artist or playlist
/// (spotify_play_music) uses the user's own account through the Web API (<see cref="SpotifyAccount"/>, Premium);
/// without it the search is only opened in the Spotify app.
/// </summary>
public sealed class SpotifyPlugin(IMediaKeyService keys, IAudioMixer mixer, INowPlayingService? media = null, SpotifyAccount? account = null, IShellOpener? shell = null) : BuiltinPlugin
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
        yield return PlayMusic();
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
        Description = key == MediaKey.PlayPause
            ? "Play / Pause on Spotify: toggles whatever is already loaded. Never use it to start a specific song, artist, album, " +
              "playlist or mood: that is spotify_play_music."
            : $"{title} on Spotify.",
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
        Description = command == "play"
            ? "Resumes the song that was already loaded in Spotify (explicit, not a toggle). Never use it to start a specific song, " +
              "artist, album, playlist or mood: that is spotify_play_music."
            : $"{title} Spotify (explicit, not a toggle).",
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

    public static readonly string[] MusicTypes = { "track", "artist", "album", "playlist" };

    private IActionHandler PlayMusic() => new DelegateActionHandler(new ActionTypeDescriptor
    {
        Type = "spotify.play_music", Title = "Play music", Category = "media",
        Description = "Starts music on Spotify: a song, an artist, an album or a playlist, found with Spotify's own search. " +
                      "For a mood or activity ('qualcosa di rilassante', 'musica per allenarmi') use type=playlist and a short query that " +
                      "describes it (e.g. 'chill relax', 'workout motivation', 'lofi studio', 'cena jazz'). Say what is playing from the result.",
        RequiredPermissions = new[] { P.MediaControl }, AiToolName = "spotify_play_music",
        Parameters = new[]
        {
            new ParameterSpec { Name = "query", Kind = ParameterKind.String, Required = true, MaxLength = 200, Description = "What to search on Spotify: title and/or artist, album, or the mood words" },
            new ParameterSpec { Name = "type", Kind = ParameterKind.Enum, EnumValues = MusicTypes, Default = "track", Description = "track = a song, artist = that artist's music, album, playlist (also for moods)" },
        },
    }, async (ctx, ct) =>
    {
        var query = ctx.RequireString("query").Trim();
        var type = ctx.GetString("type") ?? "track";
        if (account is not { IsConnected: true })
        {
            if (shell is null) return ActionResult.Fail("Spotify is not connected to Aurora (connect it in Aurora's settings in the app)");
            shell.Open("spotify:search:" + Uri.EscapeDataString(query));
            return ActionResult.Ok($"Opened the Spotify search for \"{query}\". Spotify is not connected to Aurora, so playback could not start by itself: " +
                                   "the user must choose it and press play, or connect Spotify (Premium) in Aurora's settings. Do NOT call spotify_play or " +
                                   "spotify_play_pause now: they would resume the previous song, not this one", new JsonObject { ["query"] = query, ["played"] = false });
        }
        try
        {
            var found = await FindAsync(account, query, type, ct);
            if (found is null) return ActionResult.Fail($"Spotify found no {type} for \"{query}\"");
            var device = await DeviceAsync(account, ct);
            if (device is null) return ActionResult.Fail("Spotify is not open on any device: open Spotify on the PC (or the phone) and retry");
            var body = type == "track" ? new JsonObject { ["uris"] = new JsonArray(found.Uri) } : new JsonObject { ["context_uri"] = found.Uri };
            var playPath = "/me/player/play?device_id=" + Uri.EscapeDataString(device.Value.Id);
            using (var res = await account.SendAsync(HttpMethod.Put, playPath, body.ToJsonString(), ct))
                if (!res.IsSuccessStatusCode) return ActionResult.Fail(PlayError((int)res.StatusCode, await res.Content.ReadAsStringAsync(ct)));
            // Spotify sometimes accepts the command and keeps playing the old song (device just woken up, or a stale
            // session): check what is playing and send the command once more if it is not what was asked.
            var playing = await IsPlayingAsync(account, found.Uri, ct);
            if (playing == false)
            {
                using (await account.SendAsync(HttpMethod.Put, playPath, body.ToJsonString(), ct)) { }
                playing = await IsPlayingAsync(account, found.Uri, ct);
            }
            if (playing == false)
                return ActionResult.Fail($"Spotify accepted the command for {found.Kind} \"{found.Name}\" but is still playing something else on {device.Value.Name}");
            return ActionResult.Ok($"Playing {found.Kind} \"{found.Name}\"" + (found.By is null ? "" : $" by {found.By}") + $" on {device.Value.Name}", new JsonObject
            {
                ["played"] = true, ["type"] = found.Kind, ["name"] = found.Name, ["by"] = found.By, ["uri"] = found.Uri, ["device"] = device.Value.Name,
            });
        }
        catch (SpotifyNotConnectedException) { return ActionResult.Fail("Spotify is not connected to Aurora any more: connect it again in Aurora's settings"); }
        catch (InvalidOperationException e) { return ActionResult.Fail(e.Message); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested) { return ActionResult.Fail("Spotify did not answer: " + e.Message); }
    });

    public sealed record Found(string Kind, string Name, string? By, string Uri);

    /// <summary>First real result of <paramref name="type"/> (Spotify can return null entries in playlist results).</summary>
    public static async Task<Found?> FindAsync(SpotifyAccount account, string query, string type, CancellationToken ct)
    {
        using var res = await account.SendAsync(HttpMethod.Get, $"/search?type={type}&limit=5&q={Uri.EscapeDataString(query)}", null, ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) throw new InvalidOperationException($"Spotify search failed ({(int)res.StatusCode}): {ErrorMessage(text)}");
        var items = (JsonNode.Parse(text)?[type + "s"]?["items"] as JsonArray)?.OfType<JsonObject>().Where(i => i["uri"] is not null).ToList();
        if (items is not { Count: > 0 }) return null;
        var item = items[0];
        string? by = type switch
        {
            "track" or "album" => string.Join(", ", (item["artists"] as JsonArray)?.OfType<JsonObject>().Select(a => a["name"]?.ToString()).Where(n => n is not null) ?? Array.Empty<string?>()),
            "playlist" => item["owner"]?["display_name"]?.ToString(),
            _ => null,
        };
        return new Found(type, item["name"]?.ToString() ?? query, string.IsNullOrWhiteSpace(by) ? null : by, item["uri"]!.ToString());
    }

    /// <summary>
    /// Whether Spotify now plays <paramref name="uri"/> (as the song, or as its album/playlist/artist context); null when it
    /// cannot be told (no answer, nothing reported yet).
    /// </summary>
    public static async Task<bool?> IsPlayingAsync(SpotifyAccount account, string uri, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            await Task.Delay(SpotifyPlayCheckWait, ct);
            try
            {
                using var res = await account.SendAsync(HttpMethod.Get, "/me/player", null, ct);
                if (res.StatusCode == HttpStatusCode.NoContent || !res.IsSuccessStatusCode) continue;
                var state = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct));
                var item = state?["item"]?["uri"]?.ToString();
                var context = state?["context"]?["uri"]?.ToString();
                var album = state?["item"]?["album"]?["uri"]?.ToString();
                if (item == uri || context == uri || album == uri) return true;
                if (attempt == 2 && item is not null) return false;
            }
            catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException) { }
        }
        return null;
    }

    /// <summary>Pause before checking what Spotify plays after a command (tests shorten it).</summary>
    public static TimeSpan SpotifyPlayCheckWait { get; set; } = TimeSpan.FromMilliseconds(700);

    /// <summary>The active device, else this PC, else any; Spotify is started on the PC when no device is online.</summary>
    private async Task<(string Id, string Name)?> DeviceAsync(SpotifyAccount account, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 12; attempt++)
        {
            using (var res = await account.SendAsync(HttpMethod.Get, "/me/player/devices", null, ct))
            {
                var text = await res.Content.ReadAsStringAsync(ct);
                if (!res.IsSuccessStatusCode) throw new InvalidOperationException(PlayError((int)res.StatusCode, text));
                var devices = (JsonNode.Parse(text)?["devices"] as JsonArray)?.OfType<JsonObject>().Where(d => d["id"] is not null && d["is_restricted"]?.GetValue<bool>() != true).ToList() ?? new();
                var pick = devices.FirstOrDefault(d => d["is_active"]?.GetValue<bool>() == true)
                           ?? devices.FirstOrDefault(d => string.Equals(d["name"]?.ToString(), Environment.MachineName, StringComparison.OrdinalIgnoreCase))
                           ?? devices.FirstOrDefault(d => d["type"]?.ToString() == "Computer")
                           ?? devices.FirstOrDefault();
                if (pick is not null) return (pick["id"]!.ToString(), pick["name"]?.ToString() ?? "Spotify");
            }
            if (attempt == 0) shell?.Open("spotify:"); // start the desktop app, then wait for it to come online
            await Task.Delay(SpotifyDeviceWait, ct);
        }
        return null;
    }

    /// <summary>Pause between checks while the Spotify app starts (tests shorten it).</summary>
    public static TimeSpan SpotifyDeviceWait { get; set; } = TimeSpan.FromSeconds(1);

    private static string ErrorMessage(string body)
    {
        try { return JsonNode.Parse(body)?["error"]?["message"]?.ToString() ?? body; } catch (System.Text.Json.JsonException) { return body; }
    }

    public static string PlayError(int status, string body)
    {
        var reason = "";
        try { reason = JsonNode.Parse(body)?["error"]?["reason"]?.ToString() ?? ""; } catch (System.Text.Json.JsonException) { }
        return (status, reason) switch
        {
            (403, "PREMIUM_REQUIRED") or (403, _) when body.Contains("premium", StringComparison.OrdinalIgnoreCase) =>
                "Spotify allows starting music from other apps only with a Premium account",
            (404, _) => "Spotify has no active device: open Spotify on the PC and retry",
            (403, _) => "Spotify refused the command: " + ErrorMessage(body) + " (in development mode the account must be Premium and listed in the app's User Management)",
            (429, _) => "Too many requests to Spotify, retry in a moment",
            _ => $"Spotify error {status}: {ErrorMessage(body)}",
        };
    }
}
