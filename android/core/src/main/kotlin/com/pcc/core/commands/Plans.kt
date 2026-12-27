package com.pcc.core.commands

import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.serialization.Serializable

// ---- Wire models (shared/Protocol/api.md, "Piani") ---------------------------------------------------------------

@Serializable
data class PlanRow(val blockId: String = "", val day: String = "", val time: String = "", val title: String = "", val done: Boolean = false, val was: String? = null, val taskId: String? = null)

@Serializable
data class PlanMaterialInfo(val name: String = "", val found: Boolean = false, val where: String? = null)

@Serializable
data class PlanAppInfo(val name: String = "", val why: String = "")

/** Something Aurora is about to do, waiting for "Vai". */
@Serializable
data class PlanProposal(
    val id: String = "",
    /** plan, change, drop, start, stop, restore. */
    val kind: String = "",
    val title: String = "",
    val subtitle: String = "",
    val say: String = "",
    val rows: List<PlanRow> = emptyList(),
    val materials: List<PlanMaterialInfo> = emptyList(),
    val leftOut: List<String> = emptyList(),
    val open: List<PlanAppInfo> = emptyList(),
    val close: List<PlanAppInfo> = emptyList(),
    val keep: List<PlanAppInfo> = emptyList(),
    val confirm: String = "Vai",
)

@Serializable
data class PlanFocus(val blockId: String = "", val title: String = "", val plan: String = "", val `when`: String = "", val minutes: Int = 0, val now: Boolean = false)

@Serializable
data class PlanRunning(
    val blockId: String = "", val title: String = "", val minutes: Int = 0, val secondsLeft: Int = 0,
    /** A break the user asked for: the countdown is stopped. */
    val paused: Boolean = false, val end: String = "",
    /** Above zero during one of the breaks inside the session. */
    val breakSecondsLeft: Int = 0, val nextBreak: String? = null,
)

@Serializable
data class PlanSummary(
    val id: String = "", val projectId: String? = null, val title: String = "", val deadline: String = "", val done: Int = 0, val total: Int = 0,
    val rows: List<PlanRow> = emptyList(), val materials: List<PlanMaterialInfo> = emptyList(), val resume: String? = null,
)

@Serializable
data class PlansOverview(
    val next: PlanFocus? = null, val session: PlanRunning? = null, val canRestore: Boolean = false, val warnings: List<String> = emptyList(),
    val proposal: PlanProposal? = null, val plans: List<PlanSummary> = emptyList(),
)

@Serializable
data class PlanOutcome(val say: String = "", val ok: Boolean = true, val proposal: PlanProposal? = null)

@Serializable
data class PlanChangeRequest(val action: String, val block: String? = null, val minutes: Int? = null, val date: String? = null)

/** The PC's plans as the app reaches them: its buttons are the user's own hand, so they need no AI. */
interface PlansApi {
    suspend fun overview(): PlansOverview
    suspend fun confirm(id: String?): PlanOutcome
    suspend fun cancel(): PlanOutcome
    suspend fun change(request: PlanChangeRequest): PlanOutcome
    suspend fun start(block: String?, project: String? = null): PlanOutcome
    suspend fun stop(): PlanOutcome
    suspend fun restore(): PlanOutcome
}

data class PlansUiState(
    val data: PlansOverview = PlansOverview(),
    val loaded: Boolean = false,
    val busy: Boolean = false,
    val error: String? = null,
    val notice: String? = null,
    /** Proposals already answered with a button (by id): the card says what happened instead of asking again. */
    val answered: Map<String, String> = emptyMap(),
)

/** The Piani page and the plan cards in the chat. */
class PlansController(private val api: () -> PlansApi?) {
    private val _state = MutableStateFlow(PlansUiState())
    val state: StateFlow<PlansUiState> = _state.asStateFlow()
    private inline fun <T> attempt(block: () -> T): Result<T> = request({ _state.update { it.copy(busy = false) } }, block)

    fun dismissNotice() = _state.update { it.copy(notice = null, error = null) }

    suspend fun load() {
        val a = api() ?: return fail(NO_PC)
        attempt { a.overview() }
            .onSuccess { o -> _state.update { it.copy(data = o, busy = false, loaded = true, error = null) } }
            .onFailure { e -> fail(MemoryController.explain(e)) }
    }

    suspend fun confirm(id: String) = call(id) { it.confirm(id) }
    suspend fun cancel(id: String) = call(id) { it.cancel() }
    suspend fun done(block: String) = call { it.change(PlanChangeRequest("done", block)) }
    suspend fun moreTime(block: String, minutes: Int = 30) = call { it.change(PlanChangeRequest("more_time", block, minutes)) }
    suspend fun postpone(block: String) = call { it.change(PlanChangeRequest("postpone", block)) }
    suspend fun start(block: String?) = call { it.start(block) }
    /** "Facciamo questo" on a project, also to switch from another. */
    suspend fun startProject(id: String) = call { it.start(null, id) }
    suspend fun pause() = call { it.change(PlanChangeRequest("pause")) }
    suspend fun resume() = call { it.change(PlanChangeRequest("resume")) }
    suspend fun stop() = call { it.stop() }
    suspend fun restore() = call { it.restore() }

    private suspend fun call(proposalId: String? = null, work: suspend (PlansApi) -> PlanOutcome) {
        val a = api() ?: return fail(NO_PC)
        _state.update { it.copy(busy = true, error = null, notice = null) }
        attempt { work(a) }
            .onSuccess { r ->
                _state.update {
                    it.copy(notice = if (r.proposal == null) r.say else null,
                        answered = if (proposalId == null) it.answered else it.answered + (proposalId to r.say))
                }
                load()
            }
            .onFailure { e -> fail(MemoryController.explain(e)) }
    }

    private fun fail(message: String) = _state.update { it.copy(busy = false, error = message) }

    companion object {
        const val NO_PC = "Collega il PC: i piani li tiene lui"

        /** "24:05" for the session countdown. */
        fun clock(seconds: Int): String {
            val s = seconds.coerceAtLeast(0)
            return if (s >= 3600) "%d:%02d:%02d".format(s / 3600, s / 60 % 60, s % 60) else "%d:%02d".format(s / 60, s % 60)
        }
    }
}
