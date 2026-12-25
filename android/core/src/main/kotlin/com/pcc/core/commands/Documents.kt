package com.pcc.core.commands

import com.pcc.core.model.ActionDefinition
import com.pcc.core.model.ActionResult
import com.pcc.core.model.ActionStatus
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.put

// ---- Wire models (shared/Protocol/api.md, "Documents") -----------------------------------------------------------

@Serializable
data class SuggestedModel(val name: String, val label: String = name, val size: String = "", val note: String = "")

@Serializable
data class LocalModelInfo(
    /** ready, modelMissing, notInstalled, checking (the PC is still asking Strata). */
    val state: String = "notInstalled",
    val model: String = "",
    val installed: List<String> = emptyList(),
    /** Name of the model being downloaded, if any. */
    val pulling: String? = null,
    val pullPercent: Int? = null,
    val pullError: String? = null,
    val ollamaUrl: String = "",
    val suggested: List<SuggestedModel> = emptyList(),
    /** The program that runs the chosen model: ollama or strata. */
    val engine: String = "ollama",
    /** What is wrong, in the PC's words. */
    val detail: String? = null,
    /** Command to paste in PowerShell when the program is missing (Strata). */
    val installCommand: String? = null,
) {
    val ready: Boolean get() = state == "ready"
    val checking: Boolean get() = state == "checking"
    val strata: Boolean get() = engine == "strata"
    val label: String get() = labelOf(model)
    fun labelOf(name: String): String = suggested.firstOrNull { it.name == name }?.label ?: name
}

/** The PC's documents (local model, actions documents.*) as the app reaches them. */
interface DocumentsApi {
    suspend fun model(): LocalModelInfo
    suspend fun setModel(name: String): LocalModelInfo
    /** Starts downloading the chosen model on the PC (Ollama). */
    suspend fun pull(): LocalModelInfo
    /** The latest files sent from the app that are still on the PC. */
    suspend fun uploads(): List<FoundFile>
    /** Saves a file on the PC in an authorised folder ([place] = "Folder/subfolder"); never overwrites. */
    suspend fun upload(name: String, base64: String, place: String): FoundFile
    /** Opens the page of the missing program (Ollama or Strata) on the PC. */
    suspend fun installOllama()
    suspend fun execute(action: ActionDefinition, confirmationToken: String? = null): ActionResult
}

enum class DocTab(val label: String) { SUMMARY("Riassunto"), DATA("Dati e scadenze"), ASK("Domanda"), TASKS("Attività") }

enum class DocFormat(val wire: String, val label: String, val extension: String) {
    WORD("word", "Word", ".docx"), PDF("pdf", "PDF", ".pdf"), MARKDOWN("markdown", "Markdown", ".md"),
}

data class DocField(val label: String, val value: String)
data class DocDate(val what: String, val date: String)
data class DocAnswer(val question: String, val answer: String)
/** A task the PC found in the document, proposed to the user: added only the ones chosen, after "Aggiungi". */
data class ProposedTaskUi(val title: String, val due: String?, val chosen: Boolean = true)

/** A file chosen on the phone, not read yet: [read] gives its bytes when its turn comes. */
class UploadItem(val name: String, val size: Long, val read: suspend () -> ByteArray) {
    val extension: String get() = name.substringAfterLast('.', "").let { if (it.isEmpty() || it == name) "" else ".$it" }
    val baseName: String get() = name.dropLast(extension.length)
}

data class UploadProgress(val number: Int, val total: Int, val name: String)

/** Which model did the work: the user sees whether the text left the PC. */
data class DocModelUsed(val name: String, val local: Boolean)

data class DocumentsUiState(
    val document: FoundFile? = null,
    val tab: DocTab = DocTab.SUMMARY,
    val summary: String? = null,
    val fields: List<DocField> = emptyList(),
    val dates: List<DocDate> = emptyList(),
    val extracted: Boolean = false,
    val answers: List<DocAnswer> = emptyList(),
    /** null = not asked yet. */
    val proposal: List<ProposedTaskUi>? = null,
    val projects: List<ProjectInfo> = emptyList(),
    /** Project the chosen tasks go to; null = a new one named [newProject]. */
    val targetProject: String? = null,
    val newProject: String = "",
    val question: String = "",
    val usedBy: DocModelUsed? = null,
    // choosing a document
    val pickQuery: String = "",
    val pickResults: List<FoundFile> = emptyList(),
    // uploading
    /** Chosen on the phone, waiting for "Carica": empty = no question open. */
    val toUpload: List<UploadItem> = emptyList(),
    val uploadName: String = "",
    val uploadFolder: String = "",
    val uploadSubfolder: String = DocumentsController.UPLOAD_SUBFOLDER,
    val uploading: UploadProgress? = null,
    val recent: List<FoundFile> = emptyList(),
    // creating
    val request: String = "",
    val basedOnDocument: Boolean = false,
    val draftTitle: String = "",
    val draftText: String = "",
    val format: DocFormat = DocFormat.WORD,
    val folder: String = "",
    val subfolder: String = "",
    val folders: List<SearchFolderInfo> = emptyList(),
    // model and outcomes
    val model: LocalModelInfo? = null,
    val busy: Boolean = false,
    val error: String? = null,
    val notice: String? = null,
    /** Set when the local model is missing: the app offers sending the text online for this request only. */
    val cloudOffer: Boolean = false,
    /** The PC's confirmation text (cloud consent naming the document and the service, or the file to create). */
    val confirm: String? = null,
)

/**
 * The Documenti section's logic. The PC reads the document and works on it with its local model (Ollama); the text goes
 * to the online AI only when the user asks for that request, and then the PC asks confirmation naming document and
 * service. Results come back only to this screen (the PC marks them private, Aurora's model never sees them).
 */
class DocumentsController(private val api: () -> DocumentsApi?, private val files: () -> FilesApi?, private val projects: () -> ProjectsApi? = { null }) {
    private val _state = MutableStateFlow(DocumentsUiState())
    val state: StateFlow<DocumentsUiState> = _state.asStateFlow()
    private inline fun <T> attempt(block: () -> T): Result<T> = request({ _state.update { it.copy(busy = false) } }, block)
    private var pending: Pair<ActionDefinition, String>? = null
    /** The last analysis asked, to repeat it online when the user agrees. */
    private var lastAsked: ActionDefinition? = null

    fun setTab(t: DocTab) = _state.update { it.copy(tab = t) }
    fun setQuestion(q: String) = _state.update { it.copy(question = q.take(500)) }
    fun setPickQuery(q: String) = _state.update { it.copy(pickQuery = q.take(200)) }
    fun setRequest(r: String) = _state.update { it.copy(request = r.take(1000)) }
    fun setBasedOnDocument(on: Boolean) = _state.update { it.copy(basedOnDocument = on && it.document != null) }
    fun setDraftTitle(t: String) = _state.update { it.copy(draftTitle = t.take(120)) }
    fun setDraftText(t: String) = _state.update { it.copy(draftText = t.take(40_000)) }
    fun setFormat(f: DocFormat) = _state.update { it.copy(format = f) }
    fun setFolder(name: String) = _state.update { it.copy(folder = name) }
    fun setSubfolder(s: String) = _state.update { it.copy(subfolder = s.take(250)) }
    fun dismissNotice() = _state.update { it.copy(notice = null, error = null) }
    fun discardDraft() = _state.update { it.copy(draftTitle = "", draftText = "") }

    /** A new document: earlier results belonged to the old one. */
    fun choose(f: FoundFile?) {
        lastAsked = null
        _state.update {
            it.copy(document = f, summary = null, fields = emptyList(), dates = emptyList(), extracted = false, answers = emptyList(), proposal = null,
                usedBy = null, cloudOffer = false, error = null, notice = null, pickResults = emptyList(), pickQuery = "",
                basedOnDocument = it.basedOnDocument && f != null)
        }
    }

    suspend fun findDocuments() {
        val q = _state.value.pickQuery.trim()
        if (q.isEmpty()) return _state.update { it.copy(pickResults = emptyList()) }
        val f = files() ?: return fail(NO_PC)
        attempt { f.search(q, null, null) }
            .onSuccess { r -> _state.update { it.copy(pickResults = r.filter { x -> canRead(x) }) } }
            .onFailure { e -> fail(CommandCenterController.explain(e)) }
    }

    // ---- uploading ----

    /** Files just chosen or a photo just taken: asks name and folder before sending them. */
    fun offerUpload(items: List<UploadItem>) {
        val fits = items.filter { it.size <= MAX_UPLOAD && it.extension.lowercase() in UPLOADABLE }
        val error = when {
            fits.size == items.size -> null
            items.any { it.size > MAX_UPLOAD } -> "Il file è troppo grande (massimo 20 MB)"
            else -> "Posso caricare foto, PDF, Word, PowerPoint, Excel e file di testo"
        }
        _state.update { it.copy(toUpload = fits, uploadName = fits.singleOrNull()?.baseName.orEmpty(), error = error, notice = null) }
    }

    fun setUploadName(name: String) = _state.update { it.copy(uploadName = name.take(80)) }
    fun setUploadFolder(name: String) = _state.update { it.copy(uploadFolder = name) }
    fun setUploadSubfolder(s: String) = _state.update { it.copy(uploadSubfolder = s.take(250)) }
    fun cancelUpload() = _state.update { it.copy(toUpload = emptyList()) }

    suspend fun loadRecent() {
        val a = api() ?: return
        // An older agent has no uploads: the list just stays empty.
        attempt { a.uploads() }.onSuccess { r -> _state.update { it.copy(recent = r) } }
    }

    /** Sends the chosen files one at a time; the last one saved is then selected, ready for a summary or a question. */
    suspend fun upload() {
        val s = _state.value
        val items = s.toUpload
        if (items.isEmpty() || s.uploading != null) return
        val a = api() ?: return fail(NO_PC)
        if (s.uploadFolder.isBlank()) return fail("Autorizza prima una cartella in File → Cartelle autorizzate")
        val to = place(s.uploadFolder, s.uploadSubfolder)
        _state.update { it.copy(toUpload = emptyList(), error = null, notice = null) }
        val saved = mutableListOf<FoundFile>()
        var problem: String? = null
        try {
            for ((i, item) in items.withIndex()) {
                val name = s.uploadName.trim().takeIf { items.size == 1 && it.isNotEmpty() }?.let { it + item.extension } ?: item.name
                _state.update { it.copy(uploading = UploadProgress(i + 1, items.size, name)) }
                val r = attempt { a.upload(name, java.util.Base64.getEncoder().encodeToString(item.read()), to) }
                r.onSuccess { saved += it }.onFailure { e -> problem = "«$name» non caricato: ${uploadProblem(e)}" }
                if (problem != null) break
            }
        } finally {
            _state.update { it.copy(uploading = null) }
        }
        saved.lastOrNull()?.let { last ->
            choose(last)
            val what = if (saved.size == 1) "Caricato" else "Caricati ${saved.size} file"
            _state.update { it.copy(notice = "$what in ${last.place}") }
        }
        problem?.let { p -> _state.update { it.copy(error = p) } }
        loadRecent()
    }

    private fun uploadProblem(e: Throwable): String = when {
        e is com.pcc.core.net.HttpException && (e.status == 404 || e.status == 405) -> "aggiorna l'agent sul PC"
        e is com.pcc.core.net.HttpException && e.status != 401 -> e.message ?: "il PC l'ha rifiutato"
        e is IllegalArgumentException -> e.message ?: "non riesco a leggerlo"
        else -> CommandCenterController.explain(e)
    }

    // ---- local model ----

    suspend fun loadModel() = modelCall { it.model() }
    suspend fun chooseModel(name: String) = modelCall { it.setModel(name) }
    suspend fun downloadModel() = modelCall { it.pull() }
    suspend fun installOllama() {
        val a = api() ?: return fail(NO_PC)
        attempt { a.installOllama() }
            .onSuccess { _state.update { it.copy(notice = if (it.model?.strata == true) "Ho aperto la pagina di Strata sul PC" else "Ho aperto la pagina di Ollama sul PC: installalo, poi torna qui e scarica il modello") } }
            .onFailure { e -> fail(CommandCenterController.explain(e)) }
    }

    /** Authorised folders, the only places a new document can go. */
    suspend fun loadFolders() {
        val f = files() ?: return
        attempt { f.folders() }.onSuccess { r ->
            _state.update { s ->
                val preferred = r.folders.firstOrNull { it.name.equals("Documenti", ignoreCase = true) } ?: r.folders.firstOrNull()
                s.copy(folders = r.folders, folder = s.folder.ifBlank { r.folders.firstOrNull()?.name.orEmpty() },
                    uploadFolder = s.uploadFolder.takeIf { n -> r.folders.any { it.name == n } } ?: preferred?.name.orEmpty())
            }
        }
    }

    // ---- analysis ----

    suspend fun summarize(cloud: Boolean = false) = analyze("documents.summarize", cloud)
    suspend fun extract(cloud: Boolean = false) = analyze("documents.extract", cloud)
    suspend fun ask(cloud: Boolean = false) {
        val q = _state.value.question.trim()
        if (q.isEmpty()) return fail("Scrivi la domanda")
        analyze("documents.ask", cloud, q)
    }

    /** Repeats the last request with the online AI: the PC asks confirmation first, naming the document and the service. */
    suspend fun useCloudOnce() {
        val last = lastAsked ?: return
        _state.update { it.copy(cloudOffer = false) }
        run(ActionDefinition(type = last.type, parameters = JsonObject(last.parameters + ("cloud" to JsonPrimitive(true)))))
    }

    private suspend fun analyze(type: String, cloud: Boolean, question: String? = null) {
        val doc = _state.value.document ?: return fail("Scegli prima un documento")
        val action = ActionDefinition(type = type, parameters = buildJsonObject {
            put("id", doc.id)
            question?.let { put("question", it) }
            if (cloud) put("cloud", true)
        })
        lastAsked = action
        run(action)
    }

    /** Saves the last summary (or key data) of the document as a note in Aurora's memory, the document as source. */
    suspend fun remember() {
        val doc = _state.value.document ?: return
        run(ActionDefinition(type = "documents.remember", parameters = buildJsonObject { put("id", doc.id) }))
    }

    // ---- tasks for a project ----

    /** The PC's local model lists what the document asks to do; nothing is added yet. */
    suspend fun proposeTasks(cloud: Boolean = false) {
        analyze("documents.propose_tasks", cloud)
        if (_state.value.proposal != null) loadProjects()
    }

    suspend fun loadProjects() {
        val p = projects() ?: return
        attempt { p.overview() }.onSuccess { o ->
            val active = o.projects.filter { it.status == ProjectStatus.ACTIVE.wire }
            _state.update { s ->
                s.copy(projects = active, targetProject = s.targetProject?.takeIf { id -> active.any { it.id == id } } ?: active.firstOrNull()?.id,
                    newProject = s.newProject.ifBlank { s.document?.name?.substringBeforeLast('.')?.take(80).orEmpty() })
            }
        }
    }

    fun toggleProposed(i: Int) = _state.update { s ->
        s.copy(proposal = s.proposal?.mapIndexed { j, t -> if (j == i) t.copy(chosen = !t.chosen) else t })
    }
    fun setTargetProject(id: String?) = _state.update { it.copy(targetProject = id) }
    fun setNewProject(name: String) = _state.update { it.copy(newProject = name.take(80)) }

    /** Adds the chosen tasks to the chosen project (or a new one), with the document as their source. */
    suspend fun addProposed() {
        val s = _state.value
        val doc = s.document ?: return
        val chosen = s.proposal.orEmpty().filter { it.chosen }
        if (chosen.isEmpty()) return fail("Scegli almeno un'attività")
        val p = projects() ?: return fail(NO_PC)
        if (s.targetProject == null && s.newProject.isBlank()) return fail("Scrivi il nome del nuovo progetto")
        _state.update { it.copy(busy = true, error = null, notice = null) }
        attempt {
            val id = s.targetProject ?: p.create(s.newProject.trim(), null, null).id
            p.addTasks(id, chosen.map { NewTask(it.title, it.due, source = "documento «${doc.name}»") })
        }.onSuccess { project ->
            _state.update { it.copy(busy = false, proposal = null, notice = "Aggiunte ${chosen.size} attività a «${project.name}»") }
        }.onFailure { e -> fail(MemoryController.explain(e)) }
    }

    // ---- creating ----

    suspend fun draft(cloud: Boolean = false) {
        val s = _state.value
        val request = s.request.trim()
        if (request.isEmpty()) return fail("Scrivi cosa ti serve, es. «lettera di disdetta del contratto»")
        val action = ActionDefinition(type = "documents.draft", parameters = buildJsonObject {
            put("request", request)
            if (s.basedOnDocument) s.document?.let { put("source_id", it.id) }
            if (cloud) put("cloud", true)
        })
        lastAsked = action
        run(action)
    }

    /** Writes the (edited) draft on the PC in an authorised folder; never overwrites. */
    suspend fun save() {
        val s = _state.value
        if (s.draftTitle.isBlank() || s.draftText.isBlank()) return fail("Serve un titolo e un testo")
        if (s.folder.isBlank()) return fail("Autorizza prima una cartella in File → Cartelle autorizzate")
        run(ActionDefinition(type = "documents.create", parameters = buildJsonObject {
            put("title", s.draftTitle.trim())
            put("text", s.draftText.trim())
            put("to", place(s.folder, s.subfolder))
            put("format", s.format.wire)
        }))
    }

    /** Adds each deadline found as an all-day event in the user's Google Calendar (through the PC, as the user). */
    suspend fun addDatesToCalendar() {
        val s = _state.value
        val doc = s.document ?: return
        if (s.dates.isEmpty()) return
        val a = api() ?: return fail(NO_PC)
        _state.update { it.copy(busy = true, error = null, notice = null) }
        var added = 0
        var problem: String? = null
        for (d in s.dates) {
            val r = attempt {
                a.execute(ActionDefinition(type = "calendar.create_event", parameters = buildJsonObject {
                    put("summary", eventTitle(d, doc))
                    put("start", d.date)
                    put("all_day", true)
                }))
            }.getOrElse { e -> return fail(CommandCenterController.explain(e)) }
            if (r.isSuccess) added++ else { problem = r.message.ifBlank { "non riuscito" }; break }
        }
        _state.update {
            it.copy(busy = false,
                notice = if (added > 0) "Aggiunte al calendario: $added di ${s.dates.size}" else null,
                error = problem?.let { p -> if (added == 0) "Calendario: $p" else "Mi sono fermata: $p" })
        }
    }

    suspend fun confirm(approve: Boolean) {
        val p = pending
        pending = null
        _state.update { it.copy(confirm = null) }
        if (!approve || p == null) return _state.update { it.copy(notice = "Va bene: il documento resta sul PC, non ho fatto niente") }
        run(p.first, p.second)
    }

    private suspend fun run(action: ActionDefinition, token: String? = null) {
        val a = api() ?: return fail(NO_PC)
        _state.update { it.copy(busy = true, error = null, notice = null, cloudOffer = false) }
        val r = attempt { a.execute(action, token) }.getOrElse { e -> return fail(CommandCenterController.explain(e)) }
        when {
            r.status == ActionStatus.CONFIRMATION_REQUIRED && r.confirmationToken != null -> {
                pending = action to r.confirmationToken
                _state.update { it.copy(busy = false, confirm = r.message.ifBlank { "Confermi?" }) }
            }
            r.isSuccess -> _state.update { apply(it, action, r) }
            else -> {
                val local = action.parameters["cloud"]?.jsonPrimitive?.booleanOrNull != true
                val model = attempt { a.model() }.getOrNull()
                val offer = local && action.type !in setOf("documents.create", "documents.remember") && model != null && !model.ready
                _state.update {
                    it.copy(busy = false, model = model ?: it.model, cloudOffer = offer,
                        error = if (offer) null else r.message.ifBlank { "Non riuscito" })
                }
            }
        }
    }

    private suspend fun modelCall(call: suspend (DocumentsApi) -> LocalModelInfo) {
        val a = api() ?: return fail(NO_PC)
        attempt { call(a) }
            .onSuccess { m -> _state.update { it.copy(model = m) } }
            .onFailure { e -> fail(if (e is com.pcc.core.net.HttpException && e.status == 400) e.message ?: "Modello non valido" else CommandCenterController.explain(e)) }
    }

    private fun fail(message: String) = _state.update { it.copy(busy = false, error = message) }

    companion object {
        const val NO_PC = "Collega il PC: i documenti si leggono e si elaborano lì"

        const val UPLOAD_SUBFOLDER = "Dal telefono"
        /** Same limit as the PC. */
        const val MAX_UPLOAD = 20L * 1024 * 1024

        /** A document with text, or a picture the local model looks at. */
        fun canRead(f: FoundFile): Boolean = f.picture || f.extension.lowercase() in READABLE

        /** Files the PC can read the text of. */
        val READABLE = setOf(".pdf", ".docx", ".odt", ".xlsx", ".ods", ".pptx", ".odp", ".txt", ".md", ".markdown", ".rtf", ".csv", ".tsv",
            ".html", ".htm", ".json", ".xml", ".log", ".tex", ".srt")

        /** What the PC accepts from the app. */
        val UPLOADABLE = READABLE + setOf(".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp")

        /** "Documenti/Casa" from the folder picked and the optional subfolders. */
        fun place(folder: String, sub: String): String =
            (listOf(folder) + sub.replace('\\', '/').replace("›", "/").split('/').map { it.trim() }.filter { it.isNotEmpty() && it != "." && it != ".." })
                .joinToString("/")

        fun eventTitle(d: DocDate, doc: FoundFile): String = "${d.what} · ${doc.name.substringBeforeLast('.')}".take(200)

        /** Puts the PC's private result into the screen's state. */
        internal fun apply(s: DocumentsUiState, action: ActionDefinition, r: ActionResult): DocumentsUiState {
            val data = r.data as? JsonObject
            val priv = data?.get("private") as? JsonObject
            val used = data?.get("model")?.jsonPrimitive?.contentOrNull?.let { DocModelUsed(it, data["local"]?.jsonPrimitive?.booleanOrNull ?: true) }
            val base = s.copy(busy = false, usedBy = used ?: s.usedBy)
            fun str(k: String) = priv?.get(k)?.jsonPrimitive?.contentOrNull.orEmpty()
            return when (action.type) {
                "documents.summarize" -> base.copy(summary = str("summary"), tab = DocTab.SUMMARY)
                "documents.extract" -> base.copy(
                    extracted = true, tab = DocTab.DATA,
                    fields = priv?.get("fields")?.jsonArray?.mapNotNull { e ->
                        val o = e.jsonObject
                        DocField(o["label"]?.jsonPrimitive?.contentOrNull ?: return@mapNotNull null, o["value"]?.jsonPrimitive?.contentOrNull.orEmpty())
                    }.orEmpty(),
                    dates = priv?.get("dates")?.jsonArray?.mapNotNull { e ->
                        val o = e.jsonObject
                        DocDate(o["what"]?.jsonPrimitive?.contentOrNull.orEmpty(), o["date"]?.jsonPrimitive?.contentOrNull ?: return@mapNotNull null)
                    }.orEmpty(),
                )
                "documents.ask" -> base.copy(
                    tab = DocTab.ASK, question = "",
                    answers = s.answers + DocAnswer(action.parameters["question"]?.jsonPrimitive?.contentOrNull.orEmpty(), str("answer")),
                )
                "documents.draft" -> base.copy(draftTitle = str("title"), draftText = str("text"))
                "documents.propose_tasks" -> base.copy(
                    tab = DocTab.TASKS,
                    proposal = priv?.get("tasks")?.jsonArray?.mapNotNull { e ->
                        val o = e.jsonObject
                        ProposedTaskUi(o["title"]?.jsonPrimitive?.contentOrNull ?: return@mapNotNull null, o["due"]?.jsonPrimitive?.contentOrNull)
                    }.orEmpty(),
                )
                "documents.create" -> base.copy(notice = r.message, draftTitle = "", draftText = "", request = "")
                else -> base.copy(notice = r.message)
            }
        }

        /** "15 marzo 2029" from "2029-03-15" (as the PC sends dates). */
        fun italianDate(iso: String): String {
            val p = iso.split('-')
            val months = listOf("gennaio", "febbraio", "marzo", "aprile", "maggio", "giugno", "luglio", "agosto", "settembre", "ottobre", "novembre", "dicembre")
            val m = p.getOrNull(1)?.toIntOrNull()
            val d = p.getOrNull(2)?.toIntOrNull()
            return if (p.size == 3 && m in 1..12 && d != null) "$d ${months[m!! - 1]} ${p[0]}" else iso
        }
    }
}
