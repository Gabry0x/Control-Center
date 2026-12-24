package com.pcc.core.commands

import com.pcc.core.model.ActionDefinition
import com.pcc.core.model.ActionResult
import com.pcc.core.model.ActionStatus
import com.pcc.core.net.HttpException
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put

// ---- Wire models (shared/Protocol/api.md, "File search") ---------------------------------------------------------

@Serializable
data class FoundFile(
    val id: Long,
    val name: String,
    val place: String,
    val extension: String = "",
    val size: Long = 0,
    val modified: String = "",
    /** name, text, name+text, or meaning (found by the local embedding model, not by the words). */
    val foundIn: String = "name",
    /** Matching words of the text in «», read on the PC (shown only here, never sent to the AI). */
    val snippet: String? = null,
    /** A picture the PC can show a preview of (JPG, PNG, GIF, WebP, BMP). */
    val picture: Boolean = false,
)

@Serializable
data class SearchFolderInfo(
    val id: String,
    val name: String,
    val path: String = "",
    val addedAt: String? = null,
    /** waiting, indexing, ready, missing, error. */
    val state: String = "waiting",
    val files: Int = 0,
    val processed: Int = 0,
    val lastIndexed: String? = null,
    val problem: String? = null,
)

@Serializable
data class FileSearchOptions(
    val readContents: Boolean = true,
    val autoUpdate: Boolean = true,
    val allowChanges: Boolean = false,
    /** Also find files by meaning with EmbeddingGemma on the PC (works once the model is downloaded). */
    val searchByMeaning: Boolean = true,
    /** Also look at the pictures with EmbeddingGemma 2 740M (photos found by what they show). Off until turned on. */
    val imagesByMeaning: Boolean = false,
)

/** Search in pictures (part of GET /files/meaning). */
@Serializable
data class PicturesInfo(
    val enabled: Boolean = false,
    val model: String = "embeddinggemma-2:740m",
    val modelReady: Boolean = false,
    /** The multimodal model is in use (switch on and model installed). */
    val active: Boolean = false,
    val pictures: Int = 0,
    val seen: Int = 0,
    /** Paused while Gemma 3 4B reads a document (the two models never share the PC's memory). */
    val waitingForDocuments: Boolean = false,
    val pullPercent: Int? = null,
    val pullError: String? = null,
)

/** Search by meaning on the PC (GET /files/meaning). */
@Serializable
data class MeaningInfo(
    val enabled: Boolean = false,
    val modelReady: Boolean = false,
    val model: String = "embeddinggemma-2:270m",
    val withVector: Int = 0,
    val files: Int = 0,
    /** Ollama answers on the PC. */
    val ollama: Boolean = false,
    val pullPercent: Int? = null,
    val pullError: String? = null,
    val images: PicturesInfo = PicturesInfo(),
)

@Serializable
data class SearchFolders(val folders: List<SearchFolderInfo> = emptyList(), val options: FileSearchOptions = FileSearchOptions(), val indexBytes: Long = 0)

@Serializable
data class BrowseEntry(val name: String, val path: String)

@Serializable
data class BrowseResult(val path: String? = null, val parent: String? = null, val refusal: String? = null, val dirs: List<BrowseEntry> = emptyList())

/** The PC's file search as the app reaches it (AgentClient in the app, a fake in tests). */
interface FilesApi {
    suspend fun search(query: String, kind: String?, days: Int?): List<FoundFile>
    suspend fun folders(): SearchFolders
    suspend fun addFolder(path: String): SearchFolders
    suspend fun removeFolder(id: String): SearchFolders
    suspend fun setOptions(options: FileSearchOptions): SearchFolders
    suspend fun reindex(): SearchFolders
    suspend fun browse(path: String?): BrowseResult
    /** Deletes the PC's file index (it is rebuilt from the authorised folders). */
    suspend fun clearIndex()
    /** Runs one files.* action on the PC as the user (critical ones come back asking confirmation). */
    suspend fun execute(action: ActionDefinition, confirmationToken: String? = null): ActionResult
    /** Search by meaning: model present, files that can be found by meaning, download progress. */
    suspend fun meaning(): MeaningInfo = MeaningInfo()
    /** Starts downloading EmbeddingGemma into the PC's Ollama (images: the multimodal 740M). */
    suspend fun pullMeaningModel(images: Boolean = false): MeaningInfo = meaning()
    /** Files close to file [id] by the PC's stored vectors (no model is loaded). */
    suspend fun similar(id: Long, kind: String?): List<FoundFile> = emptyList()
    /** A small JPEG preview of a found picture, made on the PC in memory; null when there is none. */
    suspend fun thumbnail(id: Long): ByteArray? = null
}

/** Filters offered under the search box (the PC's kinds). */
enum class FileKind(val wire: String?, val label: String) {
    ALL(null, "Tutti"), DOCUMENTS("documenti", "Documenti"), PDF("pdf", "PDF"), SHEETS("fogli", "Fogli"),
    IMAGES("immagini", "Immagini"), VIDEO("video", "Video"), CODE("codice", "Codice"),
}

enum class FileChangeKind(val type: String, val label: String) {
    RENAME("files.rename", "Rinomina"), MOVE("files.move", "Sposta"), COPY("files.copy", "Copia"), RECYCLE("files.recycle", "Cestino"),
}

data class FilesUiState(
    val query: String = "",
    val kind: FileKind = FileKind.ALL,
    val lastMonth: Boolean = false,
    val results: List<FoundFile> = emptyList(),
    val searched: Boolean = false,
    val busy: Boolean = false,
    val error: String? = null,
    val folders: SearchFolders? = null,
    val selected: FoundFile? = null,
    val browse: BrowseResult? = null,
    val confirm: String? = null,
    /** Outcome of the last open/change, as the PC said it. */
    val notice: String? = null,
    val meaning: MeaningInfo? = null,
    /** Showing the files similar to this one instead of the search results. */
    val similarTo: FoundFile? = null,
)

/**
 * The File section's logic: the PC searches its index (only authorised folders) and makes every change after the
 * user's confirmation; the app shows results, the matching text, the folders and the PC's real outcomes.
 */
class FileSearchController(private val api: () -> FilesApi?) {
    private val _state = MutableStateFlow(FilesUiState())
    val state: StateFlow<FilesUiState> = _state.asStateFlow()
    private inline fun <T> attempt(block: () -> T): Result<T> = request({ _state.update { it.copy(busy = false) } }, block)
    private var pending: Pair<ActionDefinition, String>? = null

    fun setQuery(q: String) = _state.update { it.copy(query = q.take(200)) }
    fun setKind(k: FileKind) = _state.update { it.copy(kind = k) }
    fun setLastMonth(on: Boolean) = _state.update { it.copy(lastMonth = on) }
    fun select(f: FoundFile?) = _state.update { it.copy(selected = f) }
    fun dismissNotice() = _state.update { it.copy(notice = null, error = null) }

    suspend fun search() {
        _state.update { it.copy(similarTo = null) }
        val s = _state.value
        if (s.query.isBlank()) return _state.update { it.copy(results = emptyList(), searched = false) }
        val a = api() ?: return fail(NO_PC)
        _state.update { it.copy(busy = true, error = null) }
        attempt { a.search(s.query.trim(), s.kind.wire, if (s.lastMonth) 31 else null) }
            .onSuccess { r -> _state.update { it.copy(results = r, searched = true, busy = false) } }
            .onFailure { e -> fail(CommandCenterController.explain(e)) }
    }

    suspend fun loadFolders() = folderCall { it.folders() }
    suspend fun addFolder(path: String) { folderCall { it.addFolder(path) }; if (_state.value.error == null) closeBrowse() }
    suspend fun removeFolder(id: String) = folderCall { it.removeFolder(id) }
    suspend fun reindex() = folderCall { it.reindex() }
    suspend fun clearIndex() {
        val a = api() ?: return fail(NO_PC)
        attempt { a.clearIndex() }.onSuccess { loadFolders(); _state.update { it.copy(notice = "Indice cancellato: lo ricreo dalle cartelle autorizzate") } }
            .onFailure { e -> fail(CommandCenterController.explain(e)) }
    }
    suspend fun setOptions(o: FileSearchOptions) { folderCall { it.setOptions(o) }; loadMeaning() }

    suspend fun loadMeaning() {
        val a = api() ?: return
        attempt { a.meaning() }.onSuccess { m -> _state.update { it.copy(meaning = m) } }
    }

    /** "Trova foto simili": the PC compares stored vectors, so this is quick and loads no model. */
    suspend fun similar(f: FoundFile) {
        val a = api() ?: return fail(NO_PC)
        _state.update { it.copy(busy = true, error = null, selected = null) }
        attempt { a.similar(f.id, if (f.picture) FileKind.IMAGES.wire else null) }
            .onSuccess { r ->
                _state.update { it.copy(results = r, searched = true, busy = false, similarTo = f,
                    notice = if (r.isEmpty()) "Nessun file simile: forse il PC non l'ha ancora guardato" else null) }
            }
            .onFailure { e -> fail(CommandCenterController.explain(e)) }
    }

    /** Back from the similar files to the last search. */
    suspend fun backToSearch() = search()

    suspend fun thumbnail(f: FoundFile): ByteArray? {
        if (!f.picture) return null
        val a = api() ?: return null
        return attempt { a.thumbnail(f.id) }.getOrNull()
    }

    /** Turns search in pictures on (and starts the 740M download if missing) or off. */
    suspend fun setPictures(on: Boolean) {
        val o = _state.value.folders?.options ?: FileSearchOptions()
        setOptions(o.copy(imagesByMeaning = on, searchByMeaning = if (on) true else o.searchByMeaning))
        val m = _state.value.meaning
        if (on && m != null && canDownloadPictures(m)) downloadPicturesModel()
    }

    suspend fun downloadPicturesModel() {
        val a = api() ?: return fail(NO_PC)
        attempt { a.pullMeaningModel(images = true) }.onSuccess { m -> _state.update { it.copy(meaning = m, error = null) } }
            .onFailure { e -> fail(CommandCenterController.explain(e)) }
    }

    suspend fun downloadMeaningModel() {
        val a = api() ?: return fail(NO_PC)
        attempt { a.pullMeaningModel() }.onSuccess { m -> _state.update { it.copy(meaning = m, error = null) } }
            .onFailure { e -> fail(CommandCenterController.explain(e)) }
    }

    suspend fun browse(path: String?) {
        val a = api() ?: return fail(NO_PC)
        attempt { a.browse(path) }.onSuccess { b -> _state.update { it.copy(browse = b, error = null) } }.onFailure { e -> fail(CommandCenterController.explain(e)) }
    }

    fun closeBrowse() = _state.update { it.copy(browse = null) }

    suspend fun open(f: FoundFile) = run(action("files.open_found", f.id))
    suspend fun showInFolder(f: FoundFile) = run(action("files.show_found", f.id))

    /** Rename (name), move or copy (to: "Documenti/Casa/2026"), recycle: the PC asks confirmation for each. */
    suspend fun change(kind: FileChangeKind, f: FoundFile, value: String? = null) {
        val extra = when (kind) {
            FileChangeKind.RENAME -> "name"
            FileChangeKind.MOVE, FileChangeKind.COPY -> "to"
            FileChangeKind.RECYCLE -> null
        }
        if (extra != null && value.isNullOrBlank()) return fail(if (extra == "name") "Scrivi il nuovo nome" else "Scegli dove metterlo")
        run(action(kind.type, f.id, extra?.let { it to value!!.trim() }))
    }

    suspend fun undo() = run(ActionDefinition(type = "files.undo"))

    suspend fun confirm(approve: Boolean) {
        val p = pending
        pending = null
        _state.update { it.copy(confirm = null) }
        if (!approve || p == null) return _state.update { it.copy(notice = "Annullato: non ho toccato niente") }
        run(p.first, p.second)
    }

    private suspend fun run(action: ActionDefinition, token: String? = null) {
        val a = api() ?: return fail(NO_PC)
        _state.update { it.copy(busy = true, error = null, notice = null) }
        attempt { a.execute(action, token) }
            .onSuccess { r ->
                when {
                    r.status == ActionStatus.CONFIRMATION_REQUIRED && r.confirmationToken != null -> {
                        pending = action to r.confirmationToken
                        _state.update { it.copy(busy = false, confirm = r.message.ifBlank { "Confermi?" }) }
                    }
                    r.isSuccess -> {
                        _state.update { it.copy(busy = false, notice = r.message, selected = null) }
                        if (action.type != "files.open_found" && action.type != "files.show_found") search()
                    }
                    else -> fail(r.message.ifBlank { "Non riuscito" })
                }
            }
            .onFailure { e -> fail(CommandCenterController.explain(e)) }
    }

    private suspend fun folderCall(call: suspend (FilesApi) -> SearchFolders) {
        val a = api() ?: return fail(NO_PC)
        _state.update { it.copy(busy = true, error = null) }
        attempt { call(a) }
            .onSuccess { f -> _state.update { it.copy(folders = f, busy = false) } }
            .onFailure { e -> fail(if (e is HttpException && e.status == 400) e.message ?: "Cartella non valida" else CommandCenterController.explain(e)) }
    }

    private fun fail(message: String) = _state.update { it.copy(busy = false, error = message) }

    companion object {
        const val NO_PC = "Collega un PC per cercare i file"

        private fun action(type: String, id: Long, extra: Pair<String, String>? = null) = ActionDefinition(
            type = type,
            parameters = buildJsonObject { put("id", id); extra?.let { put(it.first, it.second) } },
        )

        /** "182 KB", "1,2 MB". */
        fun size(bytes: Long): String = when {
            bytes < 1024 -> "$bytes B"
            bytes < 1024 * 1024 -> "${(bytes + 1023) / 1024} KB"
            else -> String.format(java.util.Locale.ITALIAN, "%.1f MB", bytes / (1024.0 * 1024.0))
        }

        /** What the search-by-meaning card says, from the PC's real state. */
        fun meaningLine(m: MeaningInfo): String = when {
            !m.enabled -> "Spenta: cerco solo per parole"
            m.pullError != null -> "Download non riuscito: ${m.pullError}"
            m.pullPercent != null && m.pullPercent < 100 -> "Scarico ${m.model}… ${m.pullPercent}%"
            !m.ollama -> "Serve Ollama sul PC (lo installi da Documenti)"
            !m.modelReady -> "Manca ${m.model} (circa 0,35 GB): scaricalo per cercare anche per significato"
            m.files == 0 -> "Pronta: aggiungi una cartella"
            m.withVector < m.files -> "Preparo i file: %,d di %,d".format(java.util.Locale.ITALIAN, m.withVector, m.files)
            else -> "Attiva su %,d file".format(java.util.Locale.ITALIAN, m.files)
        }

        /** What the search-in-pictures card says, from the PC's real state. */
        fun picturesLine(m: MeaningInfo): String {
            val p = m.images
            return when {
                !p.enabled -> "Spenta: le foto si trovano per nome"
                p.pullError != null -> "Download non riuscito: ${p.pullError}"
                p.pullPercent != null && p.pullPercent < 100 -> "Scarico ${p.model}… ${p.pullPercent}%"
                !m.ollama -> "Serve Ollama sul PC (lo installi da Documenti)"
                !p.modelReady -> "Manca ${p.model} (circa 1,3 GB): scaricalo per cercare nelle foto"
                p.waitingForDocuments -> "In pausa: Gemma 3 4B sta leggendo un documento. Riparte da sola 2 minuti dopo"
                p.pictures == 0 -> "Pronta: nessuna foto nelle cartelle autorizzate"
                p.seen < p.pictures -> "Foto guardate: %,d di %,d".format(java.util.Locale.ITALIAN, p.seen, p.pictures)
                else -> "Attiva su %,d foto".format(java.util.Locale.ITALIAN, p.pictures)
            }
        }

        /** 0..1 progress of the pictures looked at (null when there is nothing to show). */
        fun picturesProgress(m: MeaningInfo): Float? = m.images.takeIf { it.active && it.pictures > 0 }?.let { (it.seen.toFloat() / it.pictures).coerceIn(0f, 1f) }

        fun canDownloadPictures(m: MeaningInfo): Boolean = m.images.let { p ->
            p.enabled && m.ollama && !p.modelReady && (p.pullPercent == null || p.pullPercent >= 100 || p.pullError != null)
        }

        /** The download button is offered only when it would do something. */
        fun canDownloadMeaning(m: MeaningInfo): Boolean = m.enabled && m.ollama && !m.modelReady && (m.pullPercent == null || m.pullPercent >= 100 || m.pullError != null)

        /** "Ready · 1.240 file" etc. for a folder row. */
        fun folderState(f: SearchFolderInfo): String = when (f.state) {
            "indexing" -> "Indicizzazione… ${f.processed} file letti"
            "ready" -> "%,d file".format(java.util.Locale.ITALIAN, f.files) + (f.problem?.let { " · $it" } ?: "")
            "missing" -> f.problem ?: "Cartella non trovata"
            "error" -> f.problem ?: "Errore di lettura"
            else -> "In attesa"
        }
    }
}
