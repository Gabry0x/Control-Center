package com.pcc.app.features.jarvis

import com.pcc.app.net.ConnectionState
import com.pcc.app.net.EventsClient
import com.pcc.core.agent.AgentClient
import com.pcc.core.jarvis.JarvisReducer
import com.pcc.core.jarvis.JarvisUi
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.contentOrNull

/**
 * The phone side of JARVIS. JARVIS itself (AI through the Gemini API, tools) runs on the PC; here we mirror its state
 * from the live events, send requests (typed or dictated), speak the answers with [voice] and answer confirmations.
 * The AI key never comes back to the phone once saved.
 */
class JarvisController(private val agent: () -> AgentClient?, events: EventsClient, private val scope: CoroutineScope, val voice: PhoneVoice) {
    private val _ui = MutableStateFlow(JarvisUi())
    val ui: StateFlow<JarvisUi> = _ui.asStateFlow()

    init {
        scope.launch { events.jarvisEvents.collect { (type, data) -> _ui.update { JarvisReducer.apply(it, type, data) } } }
        scope.launch { events.state.collect { if (it == ConnectionState.CONNECTED) refresh() } }
    }

    private fun client() = agent() ?: throw IllegalStateException("Nessun PC collegato")

    suspend fun refresh() {
        val c = agent() ?: return
        runCatching { c.jarvisState() }
            .onSuccess { _ui.value = JarvisReducer.fromState(it) }
            .onFailure { e -> _ui.update { it.copy(loaded = true, error = if (e.message?.contains("404") == true || e.message?.contains("Agent error 404") == true) "Aggiorna l'agent sul PC per usare JARVIS" else e.message) } }
    }

    /** A typed or dictated request; the answer also arrives as a "line" event, and is read aloud when enabled. */
    suspend fun ask(text: String): Result<String> = runCatching {
        voice.stop()
        val r = client().jarvisAsk(text) as? JsonObject
        (r?.get("answer") as? JsonPrimitive)?.contentOrNull.orEmpty().also { voice.speak(it) }
    }

    suspend fun stop(): Result<Unit> = runCatching { voice.stop(); client().jarvisStop(); Unit }
    suspend fun clear(): Result<Unit> = runCatching { client().jarvisClear(); Unit }
    suspend fun clearMemory(): Result<Unit> = runCatching { client().jarvisClearMemory(); Unit }

    suspend fun confirm(id: String, approve: Boolean): Result<Unit> = runCatching {
        _ui.update { u -> u.copy(confirmations = u.confirmations.filterNot { it.id == id }) }
        client().jarvisConfirm(id, approve); Unit
    }

    suspend fun settings(): Result<JsonObject> = runCatching { client().jarvisSettings() as JsonObject }
    suspend fun updateSettings(changes: JsonObject): Result<JsonObject> = runCatching { client().jarvisUpdateSettings(changes) as JsonObject }.also { refreshLater() }
    suspend fun test(): Result<JsonElement> = runCatching { client().jarvisTest() }

    private fun refreshLater() { scope.launch { refresh() } }
}
