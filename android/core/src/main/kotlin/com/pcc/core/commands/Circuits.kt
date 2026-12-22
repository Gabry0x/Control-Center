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
data class CircuitPage(val id: String, val name: String, val html: String)

/** The PC's saved circuits as the app reaches them. */
interface CircuitsApi {
    suspend fun list(): CircuitList
    suspend fun page(id: String): CircuitPage
}

data class CircuitsUiState(
    val items: List<CircuitEntry> = emptyList(),
    val open: CircuitPage? = null,
    val busy: Boolean = false,
    val loaded: Boolean = false,
    val error: String? = null,
)

class CircuitsController(private val api: () -> CircuitsApi?) {
    private val _state = MutableStateFlow(CircuitsUiState())
    val state: StateFlow<CircuitsUiState> = _state.asStateFlow()

    suspend fun load() = call({ it.list() }) { s, l -> s.copy(items = l.items, loaded = true) }

    suspend fun open(id: String) = call({ it.page(id) }) { s, p -> s.copy(open = p) }

    fun close() = _state.update { it.copy(open = null) }

    private suspend fun <T> call(ask: suspend (CircuitsApi) -> T, done: (CircuitsUiState, T) -> CircuitsUiState) {
        val a = api() ?: return _state.update { it.copy(busy = false, error = NO_PC) }
        _state.update { it.copy(busy = true, error = null) }
        runCatching { ask(a) }
            .onSuccess { r -> _state.update { done(it, r).copy(busy = false) } }
            .onFailure { e -> _state.update { it.copy(busy = false, error = MemoryController.explain(e)) } }
    }

    companion object { const val NO_PC = "Collega il PC: i circuiti sono lì" }
}
