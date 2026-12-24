package com.pcc.core.commands

import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.serialization.Serializable
import java.time.LocalDate

// ---- Wire models (shared/Protocol/api.md, "Progetti") ------------------------------------------------------------

@Serializable
data class ProjectTaskInfo(
    val id: String,
    val title: String,
    val done: Boolean = false,
    /** yyyy-MM-dd or null. */
    val due: String? = null,
    /** alta, media, bassa. */
    val priority: String = "media",
    val note: String? = null,
    val source: String? = null,
    val byAurora: Boolean = false,
    val created: String = "",
    val doneAt: String? = null,
)

@Serializable
data class ProjectInfo(
    val id: String,
    val name: String,
    val description: String? = null,
    /** attivo, in pausa, concluso. */
    val status: String = "attivo",
    val deadline: String? = null,
    val color: String = "#8555F2",
    val notes: List<String> = emptyList(),
    val tasks: List<ProjectTaskInfo> = emptyList(),
    val created: String = "",
    val updated: String = "",
)

@Serializable
data class AgendaEntry(
    val projectId: String,
    val project: String,
    val color: String = "#8555F2",
    val taskId: String,
    val title: String,
    val due: String? = null,
    val daysLeft: Int = 0,
    val priority: String = "media",
)

@Serializable
data class ProjectsOverview(val projects: List<ProjectInfo> = emptyList(), val agenda: List<AgendaEntry> = emptyList())

@Serializable
data class ProjectPatch(val name: String? = null, val description: String? = null, val status: String? = null, val deadline: String? = null,
    val color: String? = null, val notes: List<String>? = null)

@Serializable
data class NewTask(val title: String, val due: String? = null, val priority: String? = null, val note: String? = null, val source: String? = null)

@Serializable
data class TaskPatch(val title: String? = null, val due: String? = null, val priority: String? = null, val note: String? = null, val done: Boolean? = null)

/** The PC's projects as the app reaches them (the user's own changes: no confirmation, not in the audit log). */
interface ProjectsApi {
    suspend fun overview(): ProjectsOverview
    suspend fun create(name: String, description: String?, deadline: String?): ProjectInfo
    suspend fun update(id: String, patch: ProjectPatch): ProjectInfo
    suspend fun delete(id: String)
    suspend fun addTasks(id: String, tasks: List<NewTask>): ProjectInfo
    suspend fun updateTask(id: String, taskId: String, patch: TaskPatch): ProjectInfo
    suspend fun deleteTask(id: String, taskId: String): ProjectInfo
}

enum class ProjectStatus(val wire: String, val label: String) {
    ACTIVE("attivo", "Attivi"), PAUSED("in pausa", "In pausa"), FINISHED("concluso", "Conclusi");

    companion object { fun of(wire: String) = entries.firstOrNull { it.wire == wire } ?: ACTIVE }
}

enum class TaskPriority(val wire: String, val label: String) {
    HIGH("alta", "Alta"), MEDIUM("media", "Media"), LOW("bassa", "Bassa");

    companion object { fun of(wire: String) = entries.firstOrNull { it.wire == wire } ?: MEDIUM }
}

/** A project's tasks as the screen shows them. */
data class TaskGroups(val late: List<ProjectTaskInfo>, val todo: List<ProjectTaskInfo>, val recentlyDone: List<ProjectTaskInfo>)

/** The task being written or changed (null id = new). */
data class TaskDraft(val id: String? = null, val title: String = "", val due: String = "", val priority: TaskPriority = TaskPriority.MEDIUM, val note: String = "")

/** The project being created or changed (null id = new). */
data class ProjectDraft(val id: String? = null, val name: String = "", val description: String = "", val deadline: String = "", val status: ProjectStatus = ProjectStatus.ACTIVE)

data class ProjectsUiState(
    val filter: ProjectStatus = ProjectStatus.ACTIVE,
    val projects: List<ProjectInfo> = emptyList(),
    val agenda: List<AgendaEntry> = emptyList(),
    val openId: String? = null,
    val task: TaskDraft? = null,
    val project: ProjectDraft? = null,
    val loaded: Boolean = false,
    val busy: Boolean = false,
    val error: String? = null,
    val notice: String? = null,
) {
    val open: ProjectInfo? get() = projects.firstOrNull { it.id == openId }
    val shown: List<ProjectInfo> get() = projects.filter { it.status == filter.wire }
}

/**
 * The Progetti section's logic: projects and tasks kept in Aurora's memory folder on the PC. The user changes them here
 * directly; Aurora changes them only through actions that ask first.
 */
class ProjectsController(private val api: () -> ProjectsApi?, private val today: () -> LocalDate = { LocalDate.now() }) {
    private val _state = MutableStateFlow(ProjectsUiState())
    val state: StateFlow<ProjectsUiState> = _state.asStateFlow()
    private inline fun <T> attempt(block: () -> T): Result<T> = request({ _state.update { it.copy(busy = false) } }, block)

    fun setFilter(f: ProjectStatus) = _state.update { it.copy(filter = f) }
    fun open(id: String?) = _state.update { it.copy(openId = id, task = null, error = null) }
    fun dismissNotice() = _state.update { it.copy(notice = null, error = null) }

    fun newTask() = _state.update { it.copy(task = TaskDraft()) }
    fun editTask(t: ProjectTaskInfo) = _state.update { it.copy(task = TaskDraft(t.id, t.title, t.due.orEmpty(), TaskPriority.of(t.priority), t.note.orEmpty())) }
    fun updateTask(change: (TaskDraft) -> TaskDraft) = _state.update { s -> s.copy(task = s.task?.let(change)) }
    fun closeTask() = _state.update { it.copy(task = null) }

    fun newProject() = _state.update { it.copy(project = ProjectDraft()) }
    fun editProject(p: ProjectInfo) = _state.update {
        it.copy(project = ProjectDraft(p.id, p.name, p.description.orEmpty(), p.deadline.orEmpty(), ProjectStatus.of(p.status)))
    }
    fun updateProject(change: (ProjectDraft) -> ProjectDraft) = _state.update { s -> s.copy(project = s.project?.let(change)) }
    fun closeProject() = _state.update { it.copy(project = null) }

    suspend fun load() {
        val a = api() ?: return fail(NO_PC)
        _state.update { it.copy(busy = true, error = null) }
        attempt { a.overview() }
            .onSuccess { o -> _state.update { it.copy(projects = o.projects, agenda = o.agenda, busy = false, loaded = true) } }
            .onFailure { e -> fail(MemoryController.explain(e)) }
    }

    suspend fun saveProject() {
        val d = _state.value.project ?: return
        if (d.name.isBlank()) return fail("Scrivi il nome del progetto")
        if (!validDate(d.deadline)) return fail("Data non valida: usa AAAA-MM-GG")
        call { a ->
            val p = if (d.id == null) a.create(d.name.trim(), d.description.trim().ifEmpty { null }, d.deadline.trim().ifEmpty { null })
            else a.update(d.id, ProjectPatch(d.name.trim(), d.description.trim(), d.status.wire, d.deadline.trim()))
            _state.update { it.copy(project = null, openId = p.id, filter = ProjectStatus.of(p.status), notice = if (d.id == null) "Creato «${p.name}»" else "Salvato") }
        }
    }

    suspend fun deleteProject(id: String) = call { a ->
        a.delete(id)
        _state.update { it.copy(openId = null, project = null, notice = "Progetto cancellato") }
    }

    suspend fun saveTask() {
        val p = _state.value.open ?: return
        val d = _state.value.task ?: return
        if (d.title.isBlank()) return fail("Scrivi cosa c'è da fare")
        if (!validDate(d.due)) return fail("Data non valida: usa AAAA-MM-GG")
        call { a ->
            if (d.id == null) a.addTasks(p.id, listOf(NewTask(d.title.trim(), d.due.trim().ifEmpty { null }, d.priority.wire, d.note.trim().ifEmpty { null })))
            else a.updateTask(p.id, d.id, TaskPatch(d.title.trim(), d.due.trim(), d.priority.wire, d.note.trim()))
            _state.update { it.copy(task = null) }
        }
    }

    suspend fun toggleDone(t: ProjectTaskInfo) {
        val p = _state.value.open ?: return
        call { a -> a.updateTask(p.id, t.id, TaskPatch(done = !t.done)) }
    }

    suspend fun deleteTask(t: ProjectTaskInfo) {
        val p = _state.value.open ?: return
        call { a -> a.deleteTask(p.id, t.id); _state.update { it.copy(task = null) } }
    }

    /** Runs a change, then reloads (projects and agenda). */
    private suspend fun call(work: suspend (ProjectsApi) -> Unit) {
        val a = api() ?: return fail(NO_PC)
        _state.update { it.copy(busy = true, error = null) }
        attempt { work(a) }
            .onSuccess { load() }
            .onFailure { e -> fail(MemoryController.explain(e)) }
    }

    private fun fail(message: String) = _state.update { it.copy(busy = false, error = message) }

    fun groups(p: ProjectInfo): TaskGroups = group(p, today())

    companion object {
        const val NO_PC = "Collega il PC: i progetti stanno nella cartella della memoria sul PC"

        fun validDate(s: String): Boolean = s.isBlank() || runCatching { LocalDate.parse(s.trim()) }.isSuccess

        private fun priorityOrder(p: String) = when (p) { "alta" -> 0; "media" -> 1; else -> 2 }

        fun group(p: ProjectInfo, today: LocalDate): TaskGroups {
            val open = p.tasks.filter { !it.done }
            val late = open.filter { t -> t.due?.let { runCatching { LocalDate.parse(it) }.getOrNull() }?.isBefore(today) == true }
                .sortedBy { it.due }
            val todo = (open - late.toSet()).sortedWith(compareBy<ProjectTaskInfo>({ it.due ?: "9999" }, { priorityOrder(it.priority) }))
            val done = p.tasks.filter { it.done }.sortedByDescending { it.doneAt ?: "" }.take(5)
            return TaskGroups(late, todo, done)
        }

        /** "3 di 7 attività". */
        fun progress(p: ProjectInfo): String = "${p.tasks.count { it.done }} di ${p.tasks.size} attività"

        fun fraction(p: ProjectInfo): Float = if (p.tasks.isEmpty()) 0f else p.tasks.count { it.done }.toFloat() / p.tasks.size

        /** "prossima: domani" / "consegna 15 marzo 2027" / "nessuna scadenza". */
        fun nextLine(p: ProjectInfo, today: LocalDate): String {
            if (p.status == "concluso") return "concluso"
            val next = p.tasks.filter { !it.done && it.due != null }.minByOrNull { it.due!! }
            return when {
                next != null -> "prossima: " + whenText(next.due!!, today)
                p.deadline != null -> "consegna " + DocumentsController.italianDate(p.deadline)
                else -> "nessuna scadenza"
            }
        }

        /** "oggi", "domani", "ieri", "tra 3 giorni", "3 giorni fa", or the date when far. */
        fun whenText(due: String, today: LocalDate): String {
            val d = runCatching { LocalDate.parse(due) }.getOrNull() ?: return due
            val days = (d.toEpochDay() - today.toEpochDay()).toInt()
            return when {
                days == 0 -> "oggi"
                days == 1 -> "domani"
                days == -1 -> "ieri"
                days in 2..13 -> "tra $days giorni"
                days in -30..-2 -> "${-days} giorni fa"
                else -> DocumentsController.italianDate(due)
            }
        }

        fun taskMeta(t: ProjectTaskInfo, today: LocalDate): String = listOfNotNull(
            t.due?.let { if (t.done) null else "entro " + whenText(it, today) },
            if (t.done) t.doneAt?.take(10)?.let { "fatta il " + DocumentsController.italianDate(it) } else null,
            if (t.byAurora) "da Aurora" else null,
            t.source,
        ).joinToString(" · ").ifEmpty { "senza scadenza" }
    }
}
