using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PcControlCenter.Core.Jarvis;
using PcControlCenter.Plugins.Media;
using PcControlCenter.Plugins.SmartHome;
using static PcControlCenter.Tests.J;

namespace PcControlCenter.Tests;

/// <summary>"Aurora, metti …": spotify_play_music through the user's own Spotify account (Web API with PKCE).</summary>
public class SpotifyMusicTests
{
    private const string ClientId = "0123456789abcdef0123456789abcdef";

    public SpotifyMusicTests()
    {
        SpotifyPlugin.SpotifyPlayCheckWait = TimeSpan.Zero;
        SpotifyPlugin.SpotifyDeviceWait = TimeSpan.Zero;
    }

    private sealed class Api(Func<HttpRequestMessage, string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(string Method, string Url, string Body)> Calls { get; } = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var body = r.Content is null ? "" : await r.Content.ReadAsStringAsync(ct);
            lock (Calls) Calls.Add((r.Method.Method, r.RequestUri!.ToString(), body));
            return respond(r, body);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode code, string json) => new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static InMemorySecretVault Connected()
    {
        var vault = new InMemorySecretVault();
        vault.Set("spotify.client_id", ClientId);
        vault.Set("spotify.refresh_token", "refresh-1");
        return vault;
    }

    private const string Devices = """{"devices":[{"id":"phone1","name":"Pixel","type":"Smartphone","is_active":false},{"id":"pc1","name":"DESKTOP-PC01","type":"Computer","is_active":false}]}""";

    private static Api Spotify(string searchJson, HttpStatusCode play = HttpStatusCode.NoContent, string playBody = "") => new((r, _) =>
    {
        var url = r.RequestUri!.ToString();
        if (url.Contains("/api/token")) return Json(HttpStatusCode.OK, """{"access_token":"tok","expires_in":3600}""");
        if (url.Contains("/search")) return Json(HttpStatusCode.OK, searchJson);
        if (url.Contains("/me/player/devices")) return Json(HttpStatusCode.OK, Devices);
        if (url.Contains("/me/player/play")) return Json(play, playBody);
        if (url.EndsWith("/me/player") && r.Method == HttpMethod.Put) return new HttpResponseMessage(HttpStatusCode.NoContent);
        return Json(HttpStatusCode.NotFound, "{}");
    });

    [Fact]
    public async Task A_song_is_searched_and_played_on_the_pc()
    {
        var api = Spotify("""{"tracks":{"items":[{"name":"Blinding Lights","uri":"spotify:track:0VjI","artists":[{"name":"The Weeknd"}]}]}}""");
        var host = new TestHost(spotify: shell => new SpotifyAccount(Connected(), shell, api));
        var res = await host.Run("spotify.play_music", O(("query", "blinding lights the weeknd"), ("type", "track")));

        Assert.True(res.IsSuccess, res.Message);
        Assert.Contains("Blinding Lights", res.Message);
        Assert.Contains("The Weeknd", res.Message);
        var play = api.Calls.Single(c => c.Url.Contains("/me/player/play"));
        Assert.Contains("device_id=pc1", play.Url);                                    // the PC, not the idle phone
        Assert.Equal("spotify:track:0VjI", JsonNode.Parse(play.Body)!["uris"]![0]!.ToString());
        var token = api.Calls.First(c => c.Url.Contains("/api/token"));
        Assert.Contains("grant_type=refresh_token", token.Body);
        Assert.DoesNotContain("client_secret", token.Body);                          // PKCE: no secret anywhere
    }

    [Fact]
    public async Task A_mood_plays_a_playlist_context_skipping_null_results()
    {
        var api = Spotify("""{"playlists":{"items":[null,{"name":"Chill Vibes","uri":"spotify:playlist:37i9","owner":{"display_name":"Spotify"}}]}}""");
        var host = new TestHost(spotify: shell => new SpotifyAccount(Connected(), shell, api));
        var res = await host.Run("spotify.play_music", O(("query", "chill relax"), ("type", "playlist")));

        Assert.True(res.IsSuccess, res.Message);
        Assert.Contains("type=playlist", api.Calls.Single(c => c.Url.Contains("/search")).Url);
        Assert.Equal("spotify:playlist:37i9", JsonNode.Parse(api.Calls.Single(c => c.Url.Contains("/me/player/play")).Body)!["context_uri"]!.ToString());
    }

    [Fact]
    public async Task Without_premium_the_user_is_told_why()
    {
        var api = Spotify("""{"tracks":{"items":[{"name":"X","uri":"spotify:track:1","artists":[]}]}}""", HttpStatusCode.Forbidden,
            """{"error":{"status":403,"message":"Player command failed: Premium required","reason":"PREMIUM_REQUIRED"}}""");
        var host = new TestHost(spotify: shell => new SpotifyAccount(Connected(), shell, api));
        var res = await host.Run("spotify.play_music", O(("query", "x")));
        Assert.False(res.IsSuccess);
        Assert.Contains("Premium", res.Message);
    }

    [Fact]
    public async Task Not_connected_opens_the_search_in_the_spotify_app()
    {
        var host = new TestHost(spotify: shell => new SpotifyAccount(new InMemorySecretVault(), shell, new Api((_, _) => throw new InvalidOperationException("no network calls"))));
        var res = await host.Run("spotify.play_music", O(("query", "lofi study"), ("type", "playlist")));
        Assert.True(res.IsSuccess, res.Message);
        Assert.Equal("spotify:search:lofi%20study", host.Shell.Opened.Single());
        Assert.Contains("not connected", res.Message);
        Assert.Contains("Do NOT call spotify_play", res.Message);                      // pressing play would resume the old song
    }

    [Fact]
    public async Task When_spotify_keeps_the_old_song_the_command_is_sent_again()
    {
        var plays = 0;
        var api = new Api((r, _) =>
        {
            var url = r.RequestUri!.ToString();
            if (url.Contains("/api/token")) return Json(HttpStatusCode.OK, """{"access_token":"tok","expires_in":3600}""");
            if (url.Contains("/search")) return Json(HttpStatusCode.OK, """{"playlists":{"items":[null,{"name":"Lofi Girl","uri":"spotify:playlist:lofi","owner":{"display_name":"Lofi Girl"}}]}}""");
            if (url.Contains("/me/player/devices")) return Json(HttpStatusCode.OK, Devices);
            if (url.Contains("/me/player/play")) { plays++; return new HttpResponseMessage(HttpStatusCode.NoContent); }
            if (url.EndsWith("/me/player"))
                return Json(HttpStatusCode.OK, plays < 2
                    ? """{"is_playing":true,"item":{"uri":"spotify:track:old","album":{"uri":"spotify:album:old"}},"context":{"uri":"spotify:album:old"}}"""
                    : """{"is_playing":true,"item":{"uri":"spotify:track:t1","album":{"uri":"spotify:album:a1"}},"context":{"uri":"spotify:playlist:lofi"}}""");
            return Json(HttpStatusCode.NotFound, "{}");
        });
        var host = new TestHost(spotify: shell => new SpotifyAccount(Connected(), shell, api));
        var res = await host.Run("spotify.play_music", O(("query", "lofi"), ("type", "playlist")));

        Assert.True(res.IsSuccess, res.Message);
        Assert.Equal(2, plays);
        Assert.Contains("\"context_uri\":\"spotify:playlist:lofi\"", api.Calls.Last(c => c.Url.Contains("/me/player/play")).Body);
    }

    [Fact]
    public async Task A_command_spotify_never_carries_out_is_reported_as_failed()
    {
        var api = new Api((r, _) =>
        {
            var url = r.RequestUri!.ToString();
            if (url.Contains("/api/token")) return Json(HttpStatusCode.OK, """{"access_token":"tok","expires_in":3600}""");
            if (url.Contains("/search")) return Json(HttpStatusCode.OK, """{"tracks":{"items":[{"name":"Blinding Lights","uri":"spotify:track:0VjI","artists":[{"name":"The Weeknd"}]}]}}""");
            if (url.Contains("/me/player/devices")) return Json(HttpStatusCode.OK, Devices);
            if (url.Contains("/me/player/play")) return new HttpResponseMessage(HttpStatusCode.NoContent);
            if (url.EndsWith("/me/player")) return Json(HttpStatusCode.OK, """{"is_playing":true,"item":{"uri":"spotify:track:old"},"context":null}""");
            return Json(HttpStatusCode.NotFound, "{}");
        });
        var host = new TestHost(spotify: shell => new SpotifyAccount(Connected(), shell, api));
        var res = await host.Run("spotify.play_music", O(("query", "blinding lights"), ("type", "track")));
        Assert.False(res.IsSuccess);
        Assert.Contains("still playing something else", res.Message);
    }

    /// <summary>Spotify mock where the PC shows up in the device list only after <paramref name="pcAfter"/> reads (-1 = never).</summary>
    private static Api SlowPc(int pcAfter, Func<int>? transferStatus = null)
    {
        var reads = 0;
        return new Api((r, _) =>
        {
            var url = r.RequestUri!.ToString();
            if (url.Contains("/api/token")) return Json(HttpStatusCode.OK, """{"access_token":"tok","expires_in":3600}""");
            if (url.Contains("/search")) return Json(HttpStatusCode.OK, """{"playlists":{"items":[{"name":"Lofi Girl","uri":"spotify:playlist:lofi","owner":{"display_name":"Lofi Girl"}}]}}""");
            if (url.Contains("/me/player/devices"))
                return Json(HttpStatusCode.OK, pcAfter >= 0 && ++reads > pcAfter
                    ? """{"devices":[{"id":"phone1","name":"Pixel","type":"Smartphone","is_active":true},{"id":"pc1","name":"DESKTOP-PC01","type":"Computer","is_active":false}]}"""
                    : """{"devices":[{"id":"phone1","name":"Pixel","type":"Smartphone","is_active":true}]}""");
            if (url.Contains("/me/player/play")) return new HttpResponseMessage(HttpStatusCode.NoContent);
            if (url.EndsWith("/me/player") && r.Method == HttpMethod.Put) return new HttpResponseMessage((HttpStatusCode)(transferStatus?.Invoke() ?? 204));
            return Json(HttpStatusCode.NotFound, "{}");
        });
    }

    [Fact]
    public async Task A_closed_spotify_is_started_on_the_pc_then_playback_is_transferred_there()
    {
        var api = SlowPc(pcAfter: 3);                                                // phone playing, PC offline for 3 reads
        var host = new TestHost(spotify: shell => new SpotifyAccount(Connected(), shell, api));
        var res = await host.Run("spotify.play_music", O(("query", "lofi"), ("type", "playlist")));

        Assert.True(res.IsSuccess, res.Message);
        Assert.Equal("spotify:", host.Shell.Opened.Single());                       // started once, not on every check
        Assert.Equal(4, api.Calls.Count(c => c.Url.Contains("/me/player/devices")));
        var transfer = api.Calls.FindIndex(c => c.Method == "PUT" && c.Url.EndsWith("/me/player"));
        var play = api.Calls.FindIndex(c => c.Url.Contains("/me/player/play"));
        Assert.True(transfer >= 0 && transfer < play, "transfer must come before play");
        var body = JsonNode.Parse(api.Calls[transfer].Body)!;
        Assert.Equal("pc1", body["device_ids"]![0]!.ToString());
        Assert.False(body["play"]!.GetValue<bool>());
        Assert.Contains("device_id=pc1", api.Calls[play].Url);                      // the PC, not the active phone
        Assert.Contains("DESKTOP-PC01", res.Message);
    }

    [Fact]
    public async Task A_running_spotify_is_not_restarted()
    {
        var api = SlowPc(pcAfter: 0);
        var host = new TestHost(spotify: shell => new SpotifyAccount(Connected(), shell, api));
        host.Apps.Processes.Add(new PcControlCenter.Core.Platform.ProcessSnapshot(9, "Spotify", 300L * 1024 * 1024, 1, "Spotify Premium"));
        var res = await host.Run("spotify.play_music", O(("query", "lofi"), ("type", "playlist")));
        Assert.True(res.IsSuccess, res.Message);
        Assert.Empty(host.Shell.Opened);
    }

    [Fact]
    public async Task When_the_pc_never_comes_online_it_fails_instead_of_playing_on_the_phone()
    {
        SpotifyPlugin.SpotifyDeviceTimeout = TimeSpan.FromSeconds(5);
        try
        {
            var api = SlowPc(pcAfter: -1);
            var host = new TestHost(spotify: shell => new SpotifyAccount(Connected(), shell, api));
            var res = await host.Run("spotify.play_music", O(("query", "lofi"), ("type", "playlist")));
            Assert.False(res.IsSuccess);
            Assert.Contains("did not come online on this PC", res.Message);
            Assert.DoesNotContain(api.Calls, c => c.Url.Contains("/me/player/play"));
            Assert.Single(host.Shell.Opened);
        }
        finally { SpotifyPlugin.SpotifyDeviceTimeout = TimeSpan.FromSeconds(25); }
    }

    [Fact]
    public async Task Transfer_is_retried_while_the_new_device_is_still_unknown()
    {
        var transfers = 0;
        var api = SlowPc(pcAfter: 0, () => ++transfers < 3 ? 404 : 204);
        var host = new TestHost(spotify: shell => new SpotifyAccount(Connected(), shell, api));
        var res = await host.Run("spotify.play_music", O(("query", "lofi"), ("type", "playlist")));
        Assert.True(res.IsSuccess, res.Message);
        Assert.Equal(3, transfers);
    }

    [Fact]
    public async Task Moving_the_music_to_the_pc_keeps_it_playing()
    {
        var api = SlowPc(pcAfter: 1);
        var host = new TestHost(spotify: shell => new SpotifyAccount(Connected(), shell, api));
        var res = await host.Run("spotify.transfer_to_pc", new JsonObject());
        Assert.True(res.IsSuccess, res.Message);
        var transfer = api.Calls.Single(c => c.Method == "PUT" && c.Url.EndsWith("/me/player"));
        Assert.True(JsonNode.Parse(transfer.Body)!["play"]!.GetValue<bool>());
        Assert.DoesNotContain(api.Calls, c => c.Url.Contains("/me/player/play"));
        Assert.Equal("spotify:", host.Shell.Opened.Single());
    }

    [Fact]
    public async Task Moving_the_music_needs_the_account()
    {
        var host = new TestHost(spotify: shell => new SpotifyAccount(new InMemorySecretVault(), shell));
        var res = await host.Run("spotify.transfer_to_pc", new JsonObject());
        Assert.False(res.IsSuccess);
        Assert.Contains("Premium", res.Message);
    }

    [Fact]
    public void The_pc_is_found_by_its_name_and_phones_or_speakers_are_never_picked()
    {
        JsonObject D(string id, string name, string type, bool active = false) => new() { ["id"] = id, ["name"] = name, ["type"] = type, ["is_active"] = active };
        Assert.Equal("me", SpotifyPlugin.PickPc(new[] { D("lap", "LAPTOP", "Computer", true), D("me", "gaming-pc", "Computer") }, "GAMING-PC")!.Id);
        Assert.Equal("lap", SpotifyPlugin.PickPc(new[] { D("x", "Old PC", "Computer"), D("lap", "LAPTOP", "Computer", true) }, "GAMING-PC")!.Id);
        Assert.Null(SpotifyPlugin.PickPc(new[] { D("p", "Pixel", "Smartphone", true), D("s", "Echo", "Speaker") }, "GAMING-PC"));
    }

    [Theory]
    [InlineData("metti la playlist lofi", true)]
    [InlineData("Aurora, metti la playlist Chill Vibes su Spotify", true)]
    [InlineData("puoi mettere la canzone Shape of You?", true)]
    [InlineData("fammi sentire Vasco Rossi", true)]
    [InlineData("riprendi la musica", false)]
    [InlineData("metti in pausa la playlist", false)]
    [InlineData("passa alla prossima canzone", false)]
    public void Asking_for_specific_music_hides_the_resume_buttons(string request, bool hidden)
    {
        var host = new TestHost();
        var all = PcControlCenter.Core.Ai.ToolCatalog.Build(host.Engine.GetDescriptors());
        var names = PcControlCenter.Core.Jarvis.ToolSelector.Select(all, request, new[] { "spotify_play_pause" }).Select(t => t.Name).ToList();
        Assert.Contains("spotify_play_music", names);
        Assert.Equal(hidden, !names.Contains("spotify_play_pause"));
    }

    [Fact]
    public void Login_uses_pkce_and_the_loopback_redirect()
    {
        var vault = new InMemorySecretVault();
        var shell = new FakeShell();
        var account = new SpotifyAccount(vault, shell);
        Assert.Throws<InvalidOperationException>(() => account.StartLogin());       // a Client ID is needed first
        Assert.Throws<ArgumentException>(() => account.SetClientId("not a client id!"));
        account.SetClientId(ClientId);
        try
        {
            var url = account.StartLogin();
            Assert.Equal(url, shell.Opened.Single());
            Assert.Contains("code_challenge_method=S256", url);
            Assert.Contains("redirect_uri=" + Uri.EscapeDataString("http://127.0.0.1:43821/callback"), url);
            Assert.Contains("user-modify-playback-state", Uri.UnescapeDataString(url));
            Assert.Equal("waiting", account.LoginState);
        }
        finally { account.Disconnect(); }
    }

    [Theory]
    [InlineData("metti Blinding Lights su Spotify", true)]
    [InlineData("fammi sentire qualcosa di rilassante", true)]
    [InlineData("metti un po' di musica per allenarmi", true)]
    [InlineData("riproduci l'ultimo album dei Coldplay", true)]
    [InlineData("fai partire Spotify", false)]
    [InlineData("metti su Spotify", false)]
    public void Play_requests_go_to_the_ai(string text, bool music)
    {
        Assert.Equal(music, IntentRouter.IsPlayMusic(IntentRouter.Clean(text)));
        if (music) Assert.Null(IntentRouter.Route(text));
    }

    [Fact]
    public void Pause_and_next_stay_local()
    {
        Assert.Equal(IntentKind.MediaPause, IntentRouter.Route("metti in pausa la musica")!.Kind);
        Assert.Equal(IntentKind.MediaNext, IntentRouter.Route("passa alla prossima canzone")!.Kind);
        Assert.False(IntentRouter.IsPlayMusic("metti la prossima canzone"));
    }
}
