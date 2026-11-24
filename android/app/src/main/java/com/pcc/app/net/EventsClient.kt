package com.pcc.app.net

import com.pcc.core.agent.PairedPc
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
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
    private val _actions = MutableSharedFlow<JsonObject>(extraBufferCapacity = 32)
    val actions: SharedFlow<JsonObject> = _actions.asSharedFlow()
    var lastError: String? = null; private set

    private var socket: WebSocket? = null
    private var loop: Job? = null

    fun connect(pc: PairedPc, token: String, hardwareMs: Int) {
        disconnect()
        loop = scope.launch {
            var backoff = 1000L
            while (true) {
                _state.value = ConnectionState.CONNECTING
                val closed = kotlinx.coroutines.CompletableDeferred<Unit>()
                val request = Request.Builder()
                    .url("wss://${pc.host}:${pc.port}/api/v1/events?hardwareMs=$hardwareMs")
                    .header("Authorization", "Bearer $token").build()
                socket = AgentHttp.client(pc.certificateSha256).newWebSocket(request, object : WebSocketListener() {
                    override fun onOpen(webSocket: WebSocket, response: Response) { _state.value = ConnectionState.CONNECTED; backoff = 1000L }
                    override fun onMessage(webSocket: WebSocket, text: String) {
                        val msg = runCatching { Json.parseToJsonElement(text).jsonObject }.getOrNull() ?: return
                        when (msg["event"]?.jsonPrimitive?.content) {
                            "hardware" -> { _hardware.value = msg["data"]?.jsonObject; _lastUpdate.value = System.currentTimeMillis() }
                            "system" -> _system.value = msg["data"]?.jsonObject
                            "action" -> _actions.tryEmit(msg)
                        }
                    }
                    override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
                        lastError = t.message
                        _state.value = if (response?.code == 401) ConnectionState.UNAUTHORIZED else ConnectionState.ERROR
                        closed.complete(Unit)
                    }
                    override fun onClosed(webSocket: WebSocket, code: Int, reason: String) { _state.value = ConnectionState.DISCONNECTED; closed.complete(Unit) }
                })
                closed.await()
                if (_state.value == ConnectionState.UNAUTHORIZED) return@launch
                delay(backoff)
                backoff = (backoff * 2).coerceAtMost(30_000)
            }
        }
    }

    fun disconnect() {
        loop?.cancel(); loop = null
        socket?.close(1000, "bye"); socket = null
        _state.value = ConnectionState.DISCONNECTED
    }
}
