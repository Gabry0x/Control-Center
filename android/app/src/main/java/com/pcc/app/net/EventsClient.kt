package com.pcc.app.net

import com.pcc.core.agent.PairedPc
import com.pcc.core.media.MetricHistory
import com.pcc.core.media.MediaReconciler
import com.pcc.core.media.NowPlaying
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.doubleOrNull
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import okhttp3.Request
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener

enum class ConnectionState { DISCONNECTED, CONNECTING, CONNECTED, UNAUTHORIZED, ERROR }

/**
 * Real-time channel (/api/v1/events). Reconnects with exponential backoff; the hardware interval is
 * configurable so old phones and battery are spared.
 */
class EventsClient(private val scope: CoroutineScope) {
    private val _state = MutableStateFlow(ConnectionState.DISCONNECTED)
    val state: StateFlow<ConnectionState> = _state.asStateFlow()
    private val _hardware = MutableStateFlow<JsonObject?>(null)
    val hardware: StateFlow<JsonObject?> = _hardware.asStateFlow()
    private val _system = MutableStateFlow<JsonObject?>(null)
    val system: StateFlow<JsonObject?> = _system.asStateFlow()
    private val _lastUpdate = MutableStateFlow(0L)
    /** Time of the last hardware sample, so the UI can mark values as stale. */
    val lastUpdate: StateFlow<Long> = _lastUpdate.asStateFlow()
    private val _history = MutableStateFlow(MetricHistory())
    /** Recent samples for the dashboard sparklines (cpu, gpu, ram, cpuTemp, gpuTemp, netDown, netUp). */
    val history: StateFlow<MetricHistory> = _history.asStateFlow()
    private val _media = MutableStateFlow<MediaFeed>(MediaFeed.Unknown)
    /** Spotify session pushed by the agent ("media" events). */
    val media: StateFlow<MediaFeed> = _media.asStateFlow()
    private val _jarvis = MutableSharedFlow<Pair<String, JsonElement?>>(extraBufferCapacity = 64)
    /** JARVIS events from the PC: (type, data) — state, line, action, confirm, confirm_resolved, cleared, error. */
    val jarvisEvents: SharedFlow<Pair<String, JsonElement?>> = _jarvis.asSharedFlow()
    private val _actions = MutableSharedFlow<JsonObject>(extraBufferCapacity = 32)
    val actions: SharedFlow<JsonObject> = _actions.asSharedFlow()
    var lastError: String? = null; private set

    private var socket: WebSocket? = null
    private var loop: Job? = null

    /**
     * [resolve] picks the address before every attempt (home network or Tailscale, see AppContainer), so leaving or
     * coming home switches route at the next reconnection.
     */
    fun connect(pc: PairedPc, token: String, hardwareMs: Int, resolve: (suspend () -> PairedPc)? = null) {
        disconnect()
        loop = scope.launch {
            var backoff = 1000L
            while (true) {
                _state.value = ConnectionState.CONNECTING
                val target = resolve?.let { runCatching { it() }.getOrNull() } ?: pc
                val closed = kotlinx.coroutines.CompletableDeferred<Unit>()
                retry = closed
                val gen = ++generation
                val request = Request.Builder()
                    .url("wss://${target.host}:${target.port}/api/v1/events?hardwareMs=$hardwareMs")
                    .header("Authorization", "Bearer $token").build()
                socket = AgentHttp.client(pc.certificateSha256).newWebSocket(request, object : WebSocketListener() {
                    override fun onOpen(webSocket: WebSocket, response: Response) { _state.value = ConnectionState.CONNECTED; backoff = 1000L }
                    override fun onMessage(webSocket: WebSocket, text: String) {
                        val msg = runCatching { Json.parseToJsonElement(text).jsonObject }.getOrNull() ?: return
                        when (msg["event"]?.jsonPrimitive?.content) {
                            "hardware" -> {
                                val hw = msg["data"] as? JsonObject
                                _hardware.value = hw; _lastUpdate.value = System.currentTimeMillis()
                                _history.value = _history.value.push(mapOf(
                                    "cpu" to hw.metric("cpu", "usage"), "gpu" to hw.metric("gpu", "usage"), "ram" to hw.metric("ram", "usage"),
                                    "cpuTemp" to hw.metric("cpu", "temperature"), "gpuTemp" to hw.metric("gpu", "temperature"),
                                ))
                            }
                            "system" -> {
                                val sys = msg["data"] as? JsonObject
                                _system.value = sys
                                val nets = (sys?.get("network") as? JsonArray)?.mapNotNull { it as? JsonObject }.orEmpty()
                                if (nets.isNotEmpty()) _history.value = _history.value.push(mapOf(
                                    "netDown" to nets.sumOf { it.num("downloadKBps") ?: 0.0 }.toFloat(),
                                    "netUp" to nets.sumOf { it.num("uploadKBps") ?: 0.0 }.toFloat(),
                                ))
                            }
                            "media" -> applyMedia(msg["data"])
                            "jarvis" -> _jarvis.tryEmit(((msg["type"] as? JsonPrimitive)?.content ?: "") to msg["data"])
                            "action" -> _actions.tryEmit(msg)
                        }
                    }
                    override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
                        if (gen != generation) { closed.complete(Unit); return } // an old socket dropped by reconnectNow()
                        lastError = t.message
                        _state.value = if (response?.code == 401) ConnectionState.UNAUTHORIZED else ConnectionState.ERROR
                        closed.complete(Unit)
                    }
                    override fun onClosed(webSocket: WebSocket, code: Int, reason: String) { if (gen == generation) _state.value = ConnectionState.DISCONNECTED; closed.complete(Unit) }
                })
                closed.await()
                if (_state.value == ConnectionState.UNAUTHORIZED) return@launch
                // Waits before the next try; reconnectNow() cuts the wait short.
                val wake = kotlinx.coroutines.CompletableDeferred<Unit>()
                sleeping = wake
                if (!kicked) kotlinx.coroutines.withTimeoutOrNull(backoff) { wake.await() }
                if (kicked) { kicked = false; backoff = 1000L; continue }
                backoff = (backoff * 2).coerceAtMost(30_000)
            }
        }
    }

    @Volatile private var retry: kotlinx.coroutines.CompletableDeferred<Unit>? = null
    @Volatile private var kicked = false
    @Volatile private var sleeping: kotlinx.coroutines.CompletableDeferred<Unit>? = null
    @Volatile private var generation = 0

    /** The phone changed network (Wi-Fi ↔ mobile data): drop the socket and reconnect at once on the best route. */
    fun reconnectNow() {
        if (loop == null) return
        kicked = true
        generation++
        socket?.cancel()
        retry?.complete(Unit)
        sleeping?.complete(Unit)
    }

    /** The app is back on screen: a dropped connection is retried now, not at the end of the waiting time. */
    fun reconnectIfDown() {
        if (_state.value == ConnectionState.DISCONNECTED || _state.value == ConnectionState.ERROR) reconnectNow()
    }

    fun disconnect() {
        loop?.cancel(); loop = null
        socket?.close(1000, "bye"); socket = null
        _state.value = ConnectionState.DISCONNECTED
        _media.value = MediaFeed.Unknown
        reconciler.sample(null, System.currentTimeMillis())
    }

    /** Applies a now-playing payload (from a "media" event or a spotify.now_playing result). Null data = Spotify closed. */
    /** Merges agent samples, local commands and Web API progress so the UI never jumps back after a command. */
    private val reconciler = MediaReconciler()

    /** Spotify account linked: the Web API owns the position (Windows reports a stale one after a seek). */
    var externalProgress: Boolean
        get() = reconciler.externalProgress
        set(v) { reconciler.externalProgress = v }

    @Synchronized
    fun applyMedia(data: JsonElement?) {
        val now = System.currentTimeMillis()
        val parsed = NowPlaying.parse(data, reconciler.current, now)
        _media.value = reconciler.sample(parsed, now)?.let { MediaFeed.Active(it) } ?: MediaFeed.Idle
    }

    /** Optimistic local change after a command; the changed fields are held until the player confirms them. */
    @Synchronized
    fun patchMedia(transform: (NowPlaying) -> NowPlaying) {
        reconciler.command(System.currentTimeMillis(), transform)?.let { _media.value = MediaFeed.Active(it) }
    }

    /** Position / play state from the Spotify Web API. */
    @Synchronized
    fun applyExternalProgress(positionSeconds: Double?, playing: Boolean?) {
        if (_media.value !is MediaFeed.Active) return
        reconciler.external(positionSeconds, playing, System.currentTimeMillis())?.let { _media.value = MediaFeed.Active(it) }
    }
}

/** What the dashboard knows about the Spotify session. */
sealed interface MediaFeed {
    /** No "media" event yet (connecting, or an older agent). */
    data object Unknown : MediaFeed
    /** The agent reports no Spotify session. */
    data object Idle : MediaFeed
    data class Active(val np: NowPlaying) : MediaFeed
}

private fun JsonObject?.metric(vararg path: String): Float? {
    var e: JsonElement? = this
    for (k in path) e = (e as? JsonObject)?.get(k)
    return (e as? JsonObject).num("value")?.toFloat()
}

private fun JsonObject?.num(key: String): Double? = (this?.get(key) as? JsonPrimitive)?.takeIf { !it.isString }?.doubleOrNull
