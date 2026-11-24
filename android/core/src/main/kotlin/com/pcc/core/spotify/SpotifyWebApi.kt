package com.pcc.core.spotify

import com.pcc.core.net.HttpRequest
import com.pcc.core.net.HttpResponse
import com.pcc.core.net.HttpTransport
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.intOrNull
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.longOrNull
import java.net.URLEncoder
import java.security.MessageDigest
import java.security.SecureRandom
import java.util.Base64

data class SpotifyTokens(val accessToken: String, val refreshToken: String, val expiresAtMs: Long) {
    /** Refresh one minute early so a request never starts with a token about to expire. */
    fun isValid(nowMs: Long) = nowMs < expiresAtMs - 60_000
}

/** The user's Spotify player as the Web API sees it (the volume is Spotify's own slider). */
data class SpotifyPlayback(
    val isPlaying: Boolean,
    val volumePercent: Int?,
    val supportsVolume: Boolean,
    val progressMs: Long?,
    val durationMs: Long?,
    val deviceName: String?,
)

class SpotifyApiException(val status: Int, message: String) : Exception(message)

private val json = Json { ignoreUnknownKeys = true }
private fun JsonObject.s(k: String) = (this[k] as? JsonPrimitive)?.contentOrNull
private fun JsonObject.o(k: String) = this[k] as? JsonObject
private fun enc(v: String) = URLEncoder.encode(v, "UTF-8")

/**
 * Spotify login with Authorization Code + PKCE: no client secret, so it is safe in an app. The user creates a free
 * app on developer.spotify.com, registers [REDIRECT_URI] and pastes its Client ID in Settings.
 */
object SpotifyAuth {
    const val AUTHORIZE_URL = "https://accounts.spotify.com/authorize"
    const val TOKEN_URL = "https://accounts.spotify.com/api/token"
    const val REDIRECT_URI = "pcc://spotify-callback"
    /** Read the player (volume, progress) and control it (volume, seek). */
    const val SCOPES = "user-read-playback-state user-modify-playback-state"

    private val b64 = Base64.getUrlEncoder().withoutPadding()

    fun randomToken(bytes: Int = 48, random: SecureRandom = SecureRandom()): String = b64.encodeToString(ByteArray(bytes).also(random::nextBytes))

    fun challenge(verifier: String): String = b64.encodeToString(MessageDigest.getInstance("SHA-256").digest(verifier.toByteArray(Charsets.US_ASCII)))

    fun authorizeUrl(clientId: String, verifier: String, state: String): String =
        "$AUTHORIZE_URL?response_type=code&client_id=${enc(clientId)}&redirect_uri=${enc(REDIRECT_URI)}" +
            "&scope=${enc(SCOPES)}&state=${enc(state)}&code_challenge_method=S256&code_challenge=${challenge(verifier)}"

    suspend fun exchangeCode(http: HttpTransport, clientId: String, code: String, verifier: String, nowMs: Long): SpotifyTokens =
        token(http, "grant_type=authorization_code&code=${enc(code)}&redirect_uri=${enc(REDIRECT_URI)}&client_id=${enc(clientId)}&code_verifier=${enc(verifier)}", null, nowMs)

    suspend fun refresh(http: HttpTransport, clientId: String, refreshToken: String, nowMs: Long): SpotifyTokens =
        token(http, "grant_type=refresh_token&refresh_token=${enc(refreshToken)}&client_id=${enc(clientId)}", refreshToken, nowMs)

    private suspend fun token(http: HttpTransport, form: String, previousRefresh: String?, nowMs: Long): SpotifyTokens {
        val res = http.send(HttpRequest("POST", TOKEN_URL, mapOf("Content-Type" to "application/x-www-form-urlencoded"), form, 20_000))
        val o = runCatching { json.parseToJsonElement(res.body).jsonObject }.getOrNull()
        if (!res.isSuccess || o == null) {
            val why = o?.s("error_description") ?: o?.s("error") ?: res.body.take(200)
            throw SpotifyApiException(res.status, "Spotify login failed: $why")
        }
        val access = o.s("access_token") ?: throw SpotifyApiException(res.status, "Spotify login failed: no access token")
        // Spotify may or may not rotate the refresh token; keep the old one when none is returned.
        val refresh = o.s("refresh_token") ?: previousRefresh ?: throw SpotifyApiException(res.status, "Spotify login failed: no refresh token")
        val expires = (o["expires_in"] as? JsonPrimitive)?.longOrNull ?: 3600
        return SpotifyTokens(access, refresh, nowMs + expires * 1000)
    }
}

/** The few Web API calls the dashboard needs. [token] returns a valid access token (refreshing it if needed). */
class SpotifyWebApi(private val http: HttpTransport, private val token: suspend () -> String) {
    private val base = "https://api.spotify.com/v1/me/player"

    private suspend fun call(method: String, url: String): HttpResponse {
        val res = http.send(HttpRequest(method, url, mapOf("Authorization" to "Bearer ${token()}"), if (method == "PUT") "" else null, 15_000))
        if (res.isSuccess) return res
        val err = runCatching { json.parseToJsonElement(res.body).jsonObject.o("error") }.getOrNull()
        val reason = err?.s("reason")
        val message = when {
            res.status == 401 -> "Spotify login expired: connect again in Settings"
            res.status == 403 && reason == "PREMIUM_REQUIRED" -> "This needs Spotify Premium"
            res.status == 404 && reason == "NO_ACTIVE_DEVICE" -> "No active Spotify device: start playback first"
            res.status == 429 -> "Spotify is rate limiting requests, try again in a moment"
            else -> "Spotify: " + (err?.s("message") ?: "HTTP ${res.status}")
        }
        throw SpotifyApiException(res.status, message)
    }

    /** Current playback, or null when nothing is playing on any device (HTTP 204). */
    suspend fun playback(): SpotifyPlayback? {
        val res = call("GET", base)
        if (res.status == 204 || res.body.isBlank()) return null
        val o = json.parseToJsonElement(res.body).jsonObject
        val device = o.o("device")
        return SpotifyPlayback(
            isPlaying = (o["is_playing"] as? JsonPrimitive)?.booleanOrNull == true,
            volumePercent = (device?.get("volume_percent") as? JsonPrimitive)?.intOrNull,
            supportsVolume = (device?.get("supports_volume") as? JsonPrimitive)?.booleanOrNull != false,
            progressMs = (o["progress_ms"] as? JsonPrimitive)?.longOrNull,
            durationMs = (o.o("item")?.get("duration_ms") as? JsonPrimitive)?.longOrNull,
            deviceName = device?.s("name"),
        )
    }

    suspend fun setVolume(percent: Int) { call("PUT", "$base/volume?volume_percent=${percent.coerceIn(0, 100)}") }

    suspend fun seek(positionMs: Long) { call("PUT", "$base/seek?position_ms=${positionMs.coerceAtLeast(0)}") }
}
