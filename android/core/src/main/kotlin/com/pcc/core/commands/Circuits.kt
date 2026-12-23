package com.pcc.core.commands

import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.serialization.Serializable

// ---- Wire models (shared/Protocol/api.md, "Circuiti") -------------------------------------------------------------

@Serializable
data class CircuitEntry(
    val id: String,
    val name: String,
    /** ISO 8601. */
    val created: String = "",
    /** Expected results seen in the simulation, out of [total]; total 0 = not simulated. */
    val passed: Int = 0,
    val total: Int = 0,
) {
    val outcome: String get() = when {
        total == 0 -> "Simulazione non controllata"
        passed == total -> "Simulazione: tutto come richiesto ($passed/$total)"
        else -> "Simulazione: $passed risultati su $total"
    }
}

@Serializable
data class CircuitList(val items: List<CircuitEntry> = emptyList())

/** The page of one circuit: drawing, outcome, shopping list and steps (plain HTML, no scripts). */
@Serializable
data class CircuitPage(val id: String, val name: String, val html: String) {
    /**
     * The drawing alone, as a page that shows the whole circuit on the screen (then pinch and drag); null when the
     * page has none. The SVG keeps its proportions inside whatever size the screen has.
     */
    fun schema(): String? {
        val from = html.indexOf("<svg")
        val to = html.indexOf("</svg>", from.coerceAtLeast(0))
        if (from < 0 || to < 0) return null
        return "<!doctype html><html><head><meta charset=\"utf-8\">" +
            "<meta name=\"viewport\" content=\"width=device-width,initial-scale=1,minimum-scale=1,maximum-scale=12\">" +
            "<style>html,body{margin:0;padding:0;background:#fff}svg{display:block;width:100vw;height:100vh}</style></head><body>" +
            html.substring(from, to + 6) + "</body></html>"
    }
}

/** The PC's saved circuits as the app reaches them. */
interface CircuitsApi {
    suspend fun list(): CircuitList
    suspend fun page(id: String): CircuitPage
}

data class CircuitsUiState(
    val items: List<CircuitEntry> = emptyList(),
    val open: CircuitPage? = null,
    /** [open] was just made by Aurora: it is shown over any screen, to approve or change. */
    val preview: Boolean = false,
    val busy: Boolean = false,
    val loaded: Boolean = false,
    val error: String? = null,
)

class CircuitsController(private val api: () -> CircuitsApi?) {
    private val _state = MutableStateFlow(CircuitsUiState())
    val state: StateFlow<CircuitsUiState> = _state.asStateFlow()

    suspend fun load() = call({ it.list() }) { s, l -> s.copy(items = l.items, loaded = true) }

    suspend fun open(id: String) = call({ it.page(id) }) { s, p -> s.copy(open = p, preview = false) }

    suspend fun preview(id: String) = call({ it.page(id) }) { s, p -> s.copy(open = p, preview = true) }

    fun close() = _state.update { it.copy(open = null, preview = false) }

    private suspend fun <T> call(ask: suspend (CircuitsApi) -> T, done: (CircuitsUiState, T) -> CircuitsUiState) {
        val a = api() ?: return _state.update { it.copy(busy = false, error = NO_PC) }
        _state.update { it.copy(busy = true, error = null) }
        runCatching { ask(a) }
            .onSuccess { r -> _state.update { done(it, r).copy(busy = false) } }
            .onFailure { e -> _state.update { it.copy(busy = false, error = MemoryController.explain(e)) } }
    }

    companion object { const val NO_PC = "Collega il PC: i circuiti sono lì" }
}
