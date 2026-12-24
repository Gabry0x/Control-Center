package com.pcc.core.commands

import com.pcc.core.model.ActionDefinition
import com.pcc.core.model.ActionStatus
import com.pcc.core.model.RiskLevel
import com.pcc.core.net.HttpException
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.JsonElement

// ---- Wire models (shared/Protocol/api.md, "Command center") ----------------------------------------------------

@Serializable
data class PlannedAction(
    val action: ActionDefinition,
    val title: String,
    val category: String = "",
    val risk: RiskLevel = RiskLevel.SAFE,
    val readOnly: Boolean = false,
    /** Why this step cannot run (invalid parameters, module off, AI not allowed), or null. */
    val problem: String? = null,
)

@Serializable
data class CommandPlan(
    val id: String,
    val text: String = "",
    /** "local" (understood on the PC by fixed rules) or "ai" (interpreted by Aurora). */
    val origin: String = "local",
    val steps: List<PlannedAction> = emptyList(),
    val risk: RiskLevel = RiskLevel.SAFE,
    val needsConfirmation: Boolean = false,
    val note: String? = null,
) {
    val canRun: Boolean get() = steps.isNotEmpty() && steps.all { it.problem == null }
    val byAi: Boolean get() = origin == "ai"
}

@Serializable
enum class CommandRunStatus {
    @SerialName("succeeded") SUCCEEDED,
    @SerialName("partial") PARTIAL,
    @SerialName("failed") FAILED,
    @SerialName("confirmationRequired") CONFIRMATION_REQUIRED,
    @SerialName("denied") DENIED,
    @SerialName("invalid") INVALID,
}

@Serializable
data class StepOutcome(
    val title: String,
    val type: String = "",
    val status: ActionStatus,
    val message: String = "",
    val data: JsonElement? = null,
    val usedFallback: Boolean = false,
)

@Serializable
data class CommandRun(
    val planId: String,
    val text: String = "",
    val origin: String = "local",
    val status: CommandRunStatus,
    val message: String = "",
    val steps: List<StepOutcome> = emptyList(),
    val confirmationToken: String? = null,
    val risk: RiskLevel? = null,
    val startedAt: String? = null,
    val durationMs: Long = 0,
)

@Serializable
data class CommandSuggestion(val category: String, val title: String, val command: String, val detail: String? = null)

/** The PC's command center, as the app reaches it (AgentClient in the app, a fake in tests). */
interface CommandApi {
    suspend fun plan(text: String): CommandPlan
    suspend fun run(planId: String, confirmationToken: String? = null): CommandRun
    suspend fun history(limit: Int = 20): List<CommandRun>
    suspend fun suggest(text: String, max: Int = 8): List<CommandSuggestion>
}

// ---- Screen state ----------------------------------------------------------------------------------------------

data class CommandUiState(
    val text: String = "",
    val suggestions: List<CommandSuggestion> = emptyList(),
    val plan: CommandPlan? = null,
    val run: CommandRun? = null,
    /** Set while the PC waits for the user's yes: what will happen, shown in a dialog. */
    val confirm: String? = null,
    val busy: Boolean = false,
    val error: String? = null,
    val history: List<CommandRun> = emptyList(),
)

/**
 * The command center screen's logic: type → suggestions, Enter → the plan (nothing runs), Esegui → the real result
 * from the PC, with the PC's confirmation when it asks for one. Every decision (what a command means, whether it may
 * run, what happened) is the PC's; this class only shows it.
 */
class CommandCenterController(private val api: () -> CommandApi?) {
    private val _state = MutableStateFlow(CommandUiState())
    val state: StateFlow<CommandUiState> = _state.asStateFlow()
    private inline fun <T> attempt(block: () -> T): Result<T> = request({ _state.update { it.copy(busy = false) } }, block)
    private var pendingToken: String? = null

    fun setText(text: String) = _state.update { it.copy(text = text.take(MAX_LENGTH), plan = null, run = null, error = null) }

    suspend fun refreshSuggestions() {
        val a = api() ?: return
        val text = _state.value.text
        val list = attempt { a.suggest(text) }.getOrDefault(emptyList())
        if (_state.value.text == text) _state.update { it.copy(suggestions = list) }
    }

    suspend fun loadHistory() {
        val a = api() ?: return
        attempt { a.history(20) }.onSuccess { h -> _state.update { it.copy(history = h) } }
    }

    /** Shows what the command will do. Nothing runs on the PC. */
    suspend fun plan(text: String = _state.value.text) {
        val t = text.trim()
        if (t.isEmpty() || _state.value.busy) return
        val a = api() ?: return fail("Collega un PC per usare i comandi")
        _state.update { it.copy(text = t, busy = true, plan = null, run = null, error = null) }
        attempt { a.plan(t) }
            .onSuccess { p -> _state.update { it.copy(busy = false, plan = p, error = if (p.steps.isEmpty()) p.note ?: "Comando non capito" else null) } }
            .onFailure { e -> fail(explain(e)) }
    }

    /** Runs the plan on screen. When the PC asks for confirmation the dialog text goes in [CommandUiState.confirm]. */
    suspend fun run() {
        val p = _state.value.plan ?: return
        if (!p.canRun || _state.value.busy) return
        execute(p, null)
    }

    /** The user's answer to the PC's confirmation. */
    suspend fun confirm(approve: Boolean) {
        val p = _state.value.plan
        val token = pendingToken
        pendingToken = null
        _state.update { it.copy(confirm = null) }
        if (!approve || p == null || token == null) {
            _state.update { it.copy(plan = null, error = "Annullato: non ho fatto niente") }
            return
        }
        execute(p, token)
    }

    /** "Nuovo comando": back to an empty field. */
    fun reset() {
        pendingToken = null
        _state.update { it.copy(text = "", plan = null, run = null, confirm = null, error = null) }
    }

    private suspend fun execute(p: CommandPlan, token: String?) {
        val a = api() ?: return fail("Collega un PC per usare i comandi")
        _state.update { it.copy(busy = true, error = null) }
        attempt { a.run(p.id, token) }
            .onSuccess { r ->
                if (r.status == CommandRunStatus.CONFIRMATION_REQUIRED && r.confirmationToken != null) {
                    pendingToken = r.confirmationToken
                    _state.update { it.copy(busy = false, confirm = r.message.ifBlank { "Confermi il comando?" }) }
                } else {
                    _state.update { it.copy(busy = false, run = r, plan = null) }
                    loadHistory()
                }
            }
            .onFailure { e -> fail(explain(e)) }
    }

    private fun fail(message: String) = _state.update { it.copy(busy = false, error = message) }

    companion object {
        const val MAX_LENGTH = 500

        fun explain(e: Throwable): String = when {
            e is HttpException && (e.status == 404 || e.status == 405) -> "Aggiorna l'agent sul PC: questa versione non ha ancora i comandi"
            e is HttpException && e.status == 401 -> "Il PC non riconosce più questo telefono: associalo di nuovo"
            else -> "PC non raggiungibile: ${e.message ?: "errore di rete"}"
        }
    }
}
