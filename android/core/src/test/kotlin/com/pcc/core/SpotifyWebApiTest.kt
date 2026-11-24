package com.pcc.core

import com.pcc.core.net.HttpRequest
import com.pcc.core.net.HttpResponse
import com.pcc.core.net.HttpTransport
import com.pcc.core.spotify.SpotifyApiException
import com.pcc.core.spotify.SpotifyAuth
import com.pcc.core.spotify.SpotifyWebApi
import kotlinx.coroutines.test.runTest
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class SpotifyWebApiTest {
    private class Fake(vararg val responses: HttpResponse) : HttpTransport {
        val requests = mutableListOf<HttpRequest>()
        override suspend fun send(request: HttpRequest): HttpResponse { requests += request; return responses[requests.size - 1] }
    }

    @Test fun `PKCE challenge matches the RFC 7636 example`() {
        assertEquals("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", SpotifyAuth.challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"))
    }

    @Test fun `authorize url carries client, redirect, scopes, state and S256 challenge`() {
        val url = SpotifyAuth.authorizeUrl("abc123", "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk", "st")
        assertTrue(url.startsWith("https://accounts.spotify.com/authorize?response_type=code&client_id=abc123"))
        assertTrue("redirect_uri=pcc%3A%2F%2Fspotify-callback" in url)
        assertTrue("scope=user-read-playback-state+user-modify-playback-state" in url)
        assertTrue("state=st" in url && "code_challenge_method=S256" in url && "code_challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM" in url)
        assertFalse("secret" in url)
    }

    @Test fun `code exchange and refresh keep the refresh token when Spotify does not rotate it`() = runTest {
        val http = Fake(
            HttpResponse(200, """{"access_token":"A1","refresh_token":"R1","expires_in":3600}"""),
            HttpResponse(200, """{"access_token":"A2","expires_in":3600}"""),
        )
        val t1 = SpotifyAuth.exchangeCode(http, "cid", "code", "ver", 1_000)
        assertEquals("A1", t1.accessToken); assertEquals("R1", t1.refreshToken); assertEquals(3_601_000, t1.expiresAtMs)
        assertTrue(t1.isValid(1_000)); assertFalse(t1.isValid(3_550_000))
        val t2 = SpotifyAuth.refresh(http, "cid", t1.refreshToken, 2_000)
        assertEquals("A2", t2.accessToken); assertEquals("R1", t2.refreshToken)
        assertEquals("application/x-www-form-urlencoded", http.requests[0].headers["Content-Type"])
        assertTrue(http.requests[0].body!!.contains("code_verifier=ver"))
        assertTrue(http.requests[1].body!!.contains("grant_type=refresh_token"))
    }

    @Test fun `failed login reports Spotify's reason`() = runTest {
        val http = Fake(HttpResponse(400, """{"error":"invalid_grant","error_description":"Invalid authorization code"}"""))
        val e = assertFailsWith<SpotifyApiException> { SpotifyAuth.exchangeCode(http, "cid", "bad", "ver", 0) }
        assertEquals("Spotify login failed: Invalid authorization code", e.message)
    }

    @Test fun `playback reads Spotify's own volume`() = runTest {
        val http = Fake(HttpResponse(200, """{"is_playing":true,"progress_ms":84000,"device":{"name":"PC","volume_percent":37,"supports_volume":true},"item":{"duration_ms":200040}}"""))
        val p = SpotifyWebApi(http) { "tok" }.playback()!!
        assertEquals(37, p.volumePercent); assertTrue(p.isPlaying); assertEquals(84000L, p.progressMs); assertEquals(200040L, p.durationMs)
        assertEquals("Bearer tok", http.requests[0].headers["Authorization"])
    }

    @Test fun `nothing playing is null, not an error`() = runTest {
        assertNull(SpotifyWebApi(Fake(HttpResponse(204, ""))) { "tok" }.playback())
    }

    @Test fun `volume and seek use the player endpoints and explain Premium errors`() = runTest {
        val http = Fake(HttpResponse(204, ""), HttpResponse(204, ""),
            HttpResponse(403, """{"error":{"status":403,"message":"Player command failed: Premium required","reason":"PREMIUM_REQUIRED"}}"""))
        val api = SpotifyWebApi(http) { "tok" }
        api.setVolume(150)
        api.seek(61_500)
        assertEquals("https://api.spotify.com/v1/me/player/volume?volume_percent=100", http.requests[0].url)
        assertEquals("PUT", http.requests[0].method)
        assertEquals("https://api.spotify.com/v1/me/player/seek?position_ms=61500", http.requests[1].url)
        val e = assertFailsWith<SpotifyApiException> { api.setVolume(10) }
        assertEquals("This needs Spotify Premium", e.message)
    }
}
