package com.pcc.core.commands

import com.pcc.core.net.HttpException
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.serialization.Serializable

// ---- Wire models (shared/Protocol/api.md, "Memoria") -------------------------------------------------------------

@Serializable
data class NoteRef(val id: String, val title: String)

@Serializable
data class MemoryNote(
    /** Path inside the memory folder, e.g. "routine/palestra.md". */
    val id: String,
    val title: String,
    val area: String = "generale",
    /** definitiva, provvisoria, da verificare. */
    val status: String = "definitiva",
    val expires: String? = null,
    val learned: Boolean = false,
    val source: String? = null,
    val updated: String = "",
    val excerpt: String = "",
    // only in a full note
    val text: String = "",
    val links: List<NoteRef> = emptyList(),
    val backlinks: List<NoteRef> = emptyList(),
    val missingLinks: List<String> = emptyList(),
)

@Serializable
data class MemoryStatus(
    val online: Boolean = true,
    val count: Int = 0,
    val pending: Int = 0,
    val conflicts: Int = 0,
    val toReview: Int = 0,
    /** "Google Drive", "OneDrive" or null (a folder on the PC). */
    val synced: String? = null,
    val areas: List<String> = emptyList(),
)

@Serializable
data class MemoryList(val notes: List<MemoryNote> = emptyList(), val status: MemoryStatus = MemoryStatus())

@Serializable
data class NoteEdit(val id: String? = null, val title: String, val text: String, val area: String? = null, val status: String? = null, val expires: String? = null)

/** Aurora's memory on the PC as the app reaches it. */
interface MemoryApi {
    suspend fun list(query: String?, area: String?, review: Boolean): MemoryList
    suspend fun note(id: String): MemoryNote
    suspend fun save(edit: NoteEdit): MemoryNote
    suspend fun delete(id: String)
    suspend fun confirm(id: String): MemoryNote
    suspend fun sync(): MemoryStatus
}

enum class MemoryArea(val wire: String?, val label: String) {
    ALL(null, "Tutte"), PERSONAL("personale", "Personale"), UNIVERSITY("universita", "Università"), PROJECTS("progetti", "Progetti"),
    PREFERENCES("preferenze", "Preferenze"), ROUTINE("routine", "Routine"), GENERAL("generale", "Generale"), CHATS("conversazioni", "Conversazioni");

    companion object {
        fun of(wire: String) = entries.firstOrNull { it.wire == wire } ?: GENERAL
        /** Areas a note can be put in by the user (conversation summaries are Aurora's). */
        val choosable = listOf(GENERAL, PERSONAL, UNIVERSITY, PROJECTS, PREFERENCES, ROUTINE)
    }
}

enum class NoteStatus(val wire: String, val label: String) {
    DEFINITIVE("definitiva", "Definitiva"), TEMPORARY("provvisoria", "Provvisoria"), TO_VERIFY("da verificare", "Da verificare");

    companion object { fun of(wire: String) = entries.firstOrNull { it.wire == wire } ?: DEFINITIVE }
}

/** The note being written or changed. */
data class NoteDraft(
    val id: String? = null,
    val title: String = "",
    val text: String = "",
    val area: MemoryArea = MemoryArea.GENERAL,
    val status: NoteStatus = NoteStatus.DEFINITIVE,
    val expires: String? = null,
)

data class MemoryUiState(
    val query: String = "",
    val area: MemoryArea = MemoryArea.ALL,
    val notes: List<MemoryNote> = emptyList(),
    val status: MemoryStatus? = null,
    val review: List<MemoryNote> = emptyList(),
    /** The note open (full), with its links. */
    val open: MemoryNote? = null,
    val draft: NoteDraft? = null,
    val busy: Boolean = false,
    val loaded: Boolean = false,
    val error: String? = null,
    val notice: String? = null,
)

/**
 * The Memoria section's logic: Aurora's notes (files in the memory folder on the PC, maybe synchronised by Drive),
 * searched, opened, written, linked with [[Titolo]] and reviewed. Nothing of them is kept on the phone.
 */
class MemoryController(private val api: () -> MemoryApi?) {
    private val _state = MutableStateFlow(MemoryUiState())
    val state: StateFlow<MemoryUiState> = _state.asStateFlow()
    private inline fun <T> attempt(block: () -> T): Result<T> = request({ _state.update { it.copy(busy = false) } }, block)

    fun setQuery(q: String) = _state.update { it.copy(query = q.take(200)) }
    fun setArea(a: MemoryArea) = _state.update { it.copy(area = a) }
    fun dismissNotice() = _state.update { it.copy(notice = null, error = null) }
    fun close() = _state.update { it.copy(open = null, draft = null, error = null) }

    fun newNote() = _state.update {
        it.copy(open = null, draft = NoteDraft(area = it.area.takeIf { a -> a in MemoryArea.choosable } ?: MemoryArea.GENERAL))
    }
    fun edit(n: MemoryNote) = _state.update {
        it.copy(draft = NoteDraft(n.id, n.title, n.text, MemoryArea.of(n.area), NoteStatus.of(n.status), n.expires))
    }
    fun updateDraft(change: (NoteDraft) -> NoteDraft) = _state.update { s -> s.copy(draft = s.draft?.let(change)) }

    suspend fun load() {
        val a = api() ?: return fail(NO_PC)
        val s = _state.value
        _state.update { it.copy(busy = true, error = null) }
        attempt { a.list(s.query.trim().ifEmpty { null }, s.area.wire, review = false) }
            .onSuccess { r -> _state.update { it.copy(notes = r.notes, status = r.status, busy = false, loaded = true) } }
            .onFailure { e -> fail(explain(e)) }
    }

    suspend fun loadReview() {
        val a = api() ?: return fail(NO_PC)
        attempt { a.list(null, null, review = true) }
            .onSuccess { r -> _state.update { it.copy(review = r.notes, status = r.status) } }
            .onFailure { e -> fail(explain(e)) }
    }

    suspend fun open(id: String) {
        val a = api() ?: return fail(NO_PC)
        _state.update { it.copy(busy = true, error = null) }
        attempt { a.note(id) }
            .onSuccess { n -> _state.update { it.copy(open = n, draft = null, busy = false) } }
            .onFailure { e -> fail(explain(e)) }
    }

    /**
     * Notes about a subject (a project's name), by words and, when the PC has the embedding model, by meaning. It does
     * not change what the Memoria section shows. Notes whose title is in [linked] come first.
     */
    suspend fun related(subject: String, linked: List<String> = emptyList(), max: Int = 5): List<MemoryNote> {
        val a = api() ?: return emptyList()
        val found = attempt { a.list(subject.trim(), null, review = false).notes }.getOrDefault(emptyList())
        return found.sortedByDescending { n -> linked.any { it.equals(n.title, ignoreCase = true) } }.take(max)
    }

    /** Opens a note named elsewhere (a project's [[link]]): the note when the PC finds it, otherwise a new one with that title. */
    suspend fun openTitle(title: String) {
        val hit = related(title, max = 20).firstOrNull { it.title.equals(title, ignoreCase = true) }
        if (hit != null) open(hit.id) else _state.update { it.copy(open = null, draft = NoteDraft(title = title.take(100))) }
    }

    /** Opens the note a [[link]] names, or starts it when it does not exist yet. */
    suspend fun follow(title: String) {
        val known = _state.value.open?.let { o -> (o.links + o.backlinks).firstOrNull { it.title.equals(title, ignoreCase = true) } }
        if (known != null) return open(known.id)
        _state.update { it.copy(open = null, draft = NoteDraft(title = title.take(100))) }
    }

    suspend fun save() {
        val d = _state.value.draft ?: return
        if (d.title.isBlank() || d.text.isBlank()) return fail("Servono un titolo e un testo")
        val a = api() ?: return fail(NO_PC)
        _state.update { it.copy(busy = true, error = null) }
        attempt {
            a.save(NoteEdit(d.id, d.title.trim(), d.text.trim(), d.area.wire, d.status.wire, if (d.status == NoteStatus.TEMPORARY) d.expires else null))
        }.onSuccess { n ->
            _state.update { it.copy(open = n, draft = null, busy = false, notice = "Salvata «${n.title}»") }
            reloadQuietly()
        }.onFailure { e -> fail(explain(e)) }
    }

    suspend fun delete(id: String) {
        val a = api() ?: return fail(NO_PC)
        _state.update { it.copy(busy = true, error = null) }
        attempt { a.delete(id) }
            .onSuccess {
                _state.update { s -> s.copy(open = null, draft = null, busy = false, notice = "Nota cancellata", review = s.review.filter { it.id != id }) }
                reloadQuietly()
            }
            .onFailure { e -> fail(explain(e)) }
    }

    /** "Giusto": what Aurora learned (or marked to verify) becomes a lasting note of the user. */
    suspend fun confirm(id: String) {
        val a = api() ?: return fail(NO_PC)
        attempt { a.confirm(id) }
            .onSuccess { n ->
                _state.update { s -> s.copy(review = s.review.filter { it.id != id }, notice = "Confermata «${n.title}»", open = if (s.open?.id == id) n else s.open) }
                reloadQuietly()
            }
            .onFailure { e -> fail(explain(e)) }
    }

    suspend fun sync() {
        val a = api() ?: return fail(NO_PC)
        attempt { a.sync() }.onSuccess { st -> _state.update { it.copy(status = st, notice = syncLine(st)) } }.onFailure { e -> fail(explain(e)) }
    }

    private suspend fun reloadQuietly() {
        val a = api() ?: return
        val s = _state.value
        attempt { a.list(s.query.trim().ifEmpty { null }, s.area.wire, review = false) }
            .onSuccess { r -> _state.update { it.copy(notes = r.notes, status = r.status) } }
    }

    private fun fail(message: String) = _state.update { it.copy(busy = false, error = message) }

    companion object {
        const val NO_PC = "Collega il PC: la memoria di Aurora sta nella sua cartella sul PC"

        fun explain(e: Throwable): String = when {
            e is HttpException && e.status == 400 -> e.message ?: "Dati non validi"
            e is HttpException && e.status == 404 && (e.message?.contains("nota", ignoreCase = true) == true || e.message?.contains("memoria", ignoreCase = true) == true) -> e.message!!
            else -> CommandCenterController.explain(e)
        }

        /** "Google Drive · sincronizzata · 48 note". */
        fun syncLine(s: MemoryStatus): String = listOfNotNull(
            s.synced ?: "Cartella sul PC",
            when {
                !s.online -> "non raggiungibile, ${s.pending} modifiche in attesa"
                s.pending > 0 -> "${s.pending} modifiche in attesa"
                s.synced != null -> "sincronizzata"
                else -> null
            },
            if (s.conflicts > 0) "${s.conflicts} conflitti" else null,
            "${s.count} note",
        ).joinToString(" · ")

        /** "Personale · fino al 15 febbraio · imparata da Aurora". */
        fun meta(n: MemoryNote): String = listOfNotNull(
            MemoryArea.of(n.area).label,
            n.expires?.takeIf { n.status == NoteStatus.TEMPORARY.wire }?.let { "fino al " + DocumentsController.italianDate(it) },
            if (n.learned) "imparata da Aurora" else null,
            n.source,
        ).joinToString(" · ")

        /** Pieces of a note's text, marking [[links]] so the screen can make them tappable. */
        fun linkParts(text: String): List<Pair<String, Boolean>> {
            val out = mutableListOf<Pair<String, Boolean>>()
            var last = 0
            Regex("""\[\[([^\[\]\n]{1,100})]]""").findAll(text).forEach { m ->
                if (m.range.first > last) out += text.substring(last, m.range.first) to false
                out += m.groupValues[1].trim() to true
                last = m.range.last + 1
            }
            if (last < text.length) out += text.substring(last) to false
            return out
        }
    }
}
