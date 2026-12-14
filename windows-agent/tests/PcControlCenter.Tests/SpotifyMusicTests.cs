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
