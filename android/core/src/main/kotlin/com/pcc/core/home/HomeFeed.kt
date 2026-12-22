package com.pcc.core.home

import com.pcc.core.agent.AgentClient
import com.pcc.core.push.ReminderItem
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock

/** What the Home's day widgets and the Note tab show, read from the PC. Null = not read yet (or an older agent). */
data class HomeData(
    val google: GoogleOverview? = null,
    val graph: NoteGraph? = null,
    val reminders: List<ReminderItem>? = null,
    /** The agent has no such data yet: it needs the update. */
    val oldAgent: Boolean = false,
)

/** One reading shared by all the widgets, at most once a minute. Keeps what it had when the PC does not answer. */
class HomeFeed(private val api: () -> AgentClient?, private val now: () -> Long = System::currentTimeMillis) {
    private val _state = MutableStateFlow(HomeData())
    val state: StateFlow<HomeData> = _state.asStateFlow()
    private val lock = Mutex()
    private var readAt = 0L
    private var readFrom: AgentClient? = null

    suspend fun refresh(force: Boolean = false) = lock.withLock {
        val client = api() ?: return@withLock
        // Another PC: nothing of the previous one stays on screen.
        if (client !== readFrom) { readFrom = client; readAt = 0; _state.value = HomeData() }
        val t = now()
        if (!force && readAt != 0L && t - readAt < EVERY_MS) return@withLock
        var answered = false
        runCatching { client.memoryGraph() }.onSuccess { g -> answered = true; _state.update { it.copy(graph = g, oldAgent = false) } }
            .onFailure { e -> if (e.message?.contains("404") == true && _state.value.graph == null) _state.update { it.copy(oldAgent = true) } }
        runCatching { client.reminders() }.onSuccess { r -> answered = true; _state.update { it.copy(reminders = r) } }
        runCatching { client.googleOverview() }.onSuccess { g -> answered = true; _state.update { it.copy(google = g) } }
        // Nothing answered: try again at the next chance instead of waiting a minute.
        if (answered) readAt = t
    }

    companion object { const val EVERY_MS = 60_000L }
}
