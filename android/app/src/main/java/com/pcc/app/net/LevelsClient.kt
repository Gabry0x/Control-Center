package com.pcc.app.net

import com.pcc.core.agent.PairedPc
import kotlinx.coroutines.channels.awaitClose
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.callbackFlow
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.floatOrNull
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import okhttp3.Request
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener

/**
 * Live Sonar channel levels from the agent (/api/v1/levels, about 12 frames a second). The socket is open only
 * while the flow is collected, i.e. while a mixer is on screen; the flow ends when the socket closes or fails
 * (agents before 2.6.1 do not have it).
 */
object LevelsClient {
    fun stream(pc: PairedPc, token: String): Flow<Map<String, Float>> = callbackFlow {
        val request = Request.Builder().url("wss://${pc.host}:${pc.port}/api/v1/levels").header("Authorization", "Bearer $token").build()
        val socket = AgentHttp.client(pc.certificateSha256).newWebSocket(request, object : WebSocketListener() {
            override fun onMessage(webSocket: WebSocket, text: String) {
                val levels = runCatching { Json.parseToJsonElement(text).jsonObject["levels"] as? JsonObject }.getOrNull() ?: return
                trySend(levels.mapNotNull { (k, v) -> runCatching { v.jsonPrimitive.floatOrNull }.getOrNull()?.let { k to it.coerceIn(0f, 1f) } }.toMap())
            }
            override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) { close() }
            override fun onClosed(webSocket: WebSocket, code: Int, reason: String) { close() }
        })
        awaitClose { socket.close(1000, "bye") }
    }
}
