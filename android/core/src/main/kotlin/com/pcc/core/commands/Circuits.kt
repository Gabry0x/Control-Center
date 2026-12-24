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

/** One thing to do while mounting a circuit. [text] is the whole step, as Aurora says it. */
@Serializable
data class CircuitStep(val text: String, val title: String = "", val body: String = "", val why: String? = null)

@Serializable
data class CircuitSteps(val steps: List<CircuitStep> = emptyList())

@Serializable
data class CircuitName(val id: String = "", val name: String)

/** The PC's saved circuits as the app reaches them. */
interface CircuitsApi {
    suspend fun list(query: String = ""): CircuitList
    suspend fun rename(id: String, name: String): CircuitName
    suspend fun steps(id: String): CircuitSteps
    suspend fun page(id: String): CircuitPage
}

data class CircuitsUiState(
    val items: List<CircuitEntry> = emptyList(),
    val open: CircuitPage? = null,
    /** [open] was just made by Aurora: it is shown over any screen, to approve or change. */
    val preview: Boolean = false,
    /** What the list is filtered by: a name, or words of what was asked. */
    val query: String = "",
    /** The mounting steps of [open] while the trainer is on screen, and the one shown. */
    val steps: List<CircuitStep>? = null,
    val at: Int = 0,
    val busy: Boolean = false,
    val loaded: Boolean = false,
    val error: String? = null,
)

class CircuitsController(private val api: () -> CircuitsApi?) {
    private val _state = MutableStateFlow(CircuitsUiState())
    val state: StateFlow<CircuitsUiState> = _state.asStateFlow()
    private inline fun <T> attempt(block: () -> T): Result<T> = request({ _state.update { it.copy(busy = false) } }, block)

    suspend fun load() {
        val query = _state.value.query
        // An answer for words that were typed over in the meantime is dropped.
        call({ it.list(query) }) { s, l -> if (s.query == query) s.copy(items = l.items, loaded = true) else s }
    }

    suspend fun search(query: String) {
        _state.update { it.copy(query = query) }
        load()
    }

    suspend fun rename(id: String, name: String) {
        if (name.isBlank()) return
        var done = false
        call({ it.rename(id, name.trim()) }) { s, _ -> done = true; s }
        if (done) load()
    }

    suspend fun open(id: String) = call({ it.page(id) }) { s, p -> s.copy(open = p, preview = false, steps = null) }

    suspend fun preview(id: String) = call({ it.page(id) }) { s, p -> s.copy(open = p, preview = true, steps = null) }

    /** Starts the trainer on the circuit that is open. */
    suspend fun mount() {
        val id = _state.value.open?.id ?: return
        call({ it.steps(id) }) { s, r -> if (s.open?.id == id && r.steps.isNotEmpty()) s.copy(steps = r.steps, at = 0) else s }
    }

    /** Next (+1) or previous (-1) step. */
    fun step(by: Int) = _state.update { s -> s.copy(at = (s.at + by).coerceIn(0, maxOf(0, (s.steps?.size ?: 1) - 1))) }

    fun leaveMount() = _state.update { it.copy(steps = null) }

    fun close() = _state.update { it.copy(open = null, preview = false, steps = null, error = null) }

    private suspend fun <T> call(ask: suspend (CircuitsApi) -> T, done: (CircuitsUiState, T) -> CircuitsUiState) {
        val a = api() ?: return _state.update { it.copy(busy = false, error = NO_PC) }
        _state.update { it.copy(busy = true, error = null) }
        attempt { ask(a) }
            .onSuccess { r -> _state.update { done(it, r).copy(busy = false) } }
            .onFailure { e -> _state.update { it.copy(busy = false, error = MemoryController.explain(e)) } }
    }

    companion object { const val NO_PC = "Collega il PC: i circuiti sono lì" }
}
