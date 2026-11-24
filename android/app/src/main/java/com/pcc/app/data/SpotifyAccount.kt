package com.pcc.app.data

import com.pcc.core.net.HttpTransport
import com.pcc.core.spotify.SpotifyApiException
import com.pcc.core.spotify.SpotifyAuth
import com.pcc.core.spotify.SpotifyTokens
import com.pcc.core.spotify.SpotifyWebApi
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock

/**
 * The user's Spotify login (Web API, PKCE). Tokens live only in [SecretStore] (encrypted); the Client ID is a
 * non-secret setting. Used for what the PC cannot provide: Spotify's own volume slider and seeking.
 */
class SpotifyAccount(private val secrets: SecretStore, private val settings: SettingsStore, private val http: HttpTransport) {
    private val _connected = MutableStateFlow(secrets.has(REFRESH))
    val connected: StateFlow<Boolean> = _connected.asStateFlow()
    private val lock = Mutex()
    private var cached: SpotifyTokens? = null

    val api = SpotifyWebApi(http) { accessToken() }

    private fun clientId(): String = settings.current.spotifyClientId?.trim()?.ifBlank { null }
        ?: throw IllegalStateException("Inserisci il Client ID di Spotify nelle Impostazioni")

    /** Starts the login: returns the Spotify page to open in the browser. */
    fun beginLogin(): String {
        val verifier = SpotifyAuth.randomToken()
        val state = SpotifyAuth.randomToken(16)
        secrets.put(VERIFIER, verifier)
        secrets.put(STATE, state)
        return SpotifyAuth.authorizeUrl(clientId(), verifier, state)
    }

    /** Handles pcc://spotify-callback?code=…&state=… (or ?error=…). The state must match the one we sent. */
    suspend fun completeLogin(code: String?, state: String?, error: String?) {
        val expected = secrets.get(STATE)
        val verifier = secrets.get(VERIFIER)
        secrets.put(STATE, null); secrets.put(VERIFIER, null)
        if (error != null) throw IllegalStateException(if (error == "access_denied") "Accesso a Spotify annullato" else "Spotify: $error")
        if (code.isNullOrBlank() || state == null || state != expected || verifier == null) throw IllegalStateException("Risposta di Spotify non valida: riprova il collegamento")
        save(SpotifyAuth.exchangeCode(http, clientId(), code, verifier, System.currentTimeMillis()))
    }

    private suspend fun accessToken(): String = lock.withLock {
        val now = System.currentTimeMillis()
        cached?.takeIf { it.isValid(now) }?.let { return@withLock it.accessToken }
        val refresh = secrets.get(REFRESH) ?: throw SpotifyApiException(401, "Collega Spotify nelle Impostazioni")
        val stored = secrets.get(ACCESS)?.let { a -> secrets.get(EXPIRES)?.toLongOrNull()?.let { SpotifyTokens(a, refresh, it) } }
        if (stored != null && stored.isValid(now)) { cached = stored; return@withLock stored.accessToken }
        val fresh = try {
            SpotifyAuth.refresh(http, clientId(), refresh, now)
        } catch (e: SpotifyApiException) {
            if (e.status == 400) logout() // refresh token revoked or expired: the user must log in again
            throw e
        }
        save(fresh)
        fresh.accessToken
    }

    private fun save(t: SpotifyTokens) {
        secrets.put(REFRESH, t.refreshToken); secrets.put(ACCESS, t.accessToken); secrets.put(EXPIRES, t.expiresAtMs.toString())
        cached = t
        _connected.value = true
    }

    fun logout() {
        listOf(REFRESH, ACCESS, EXPIRES, STATE, VERIFIER).forEach { secrets.put(it, null) }
        cached = null
        _connected.value = false
    }

    private companion object {
        const val REFRESH = "spotify_refresh_token"
        const val ACCESS = "spotify_access_token"
        const val EXPIRES = "spotify_access_expires"
        const val STATE = "spotify_login_state"
        const val VERIFIER = "spotify_login_verifier"
    }
}
