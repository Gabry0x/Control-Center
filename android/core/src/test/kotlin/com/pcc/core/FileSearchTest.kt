package com.pcc.core

import com.pcc.core.agent.AgentClient
import com.pcc.core.commands.BrowseResult
import com.pcc.core.commands.FileChangeKind
import com.pcc.core.commands.FileKind
import com.pcc.core.commands.FileSearchController
import com.pcc.core.commands.FileSearchOptions
import com.pcc.core.commands.FilesApi
import com.pcc.core.commands.FoundFile
import com.pcc.core.commands.MeaningInfo
import com.pcc.core.commands.SearchFolderInfo
import com.pcc.core.commands.SearchFolders
import com.pcc.core.model.ActionDefinition
import com.pcc.core.model.ActionResult
import com.pcc.core.model.ActionStatus
import com.pcc.core.net.HttpException
import com.pcc.core.net.HttpRequest
import com.pcc.core.net.HttpResponse
import com.pcc.core.net.HttpTransport
import kotlinx.coroutines.test.runTest
import kotlinx.serialization.json.jsonPrimitive
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull
import kotlin.test.assertTrue

/** Only invented files. */
class FileSearchTest {
    private val bill = FoundFile(7, "Bolletta_luce_dic.pdf", "Documenti › Casa", ".pdf", 186_000, "2026-12-16T10:00:00+00:00", "name+text", "…periodo di «dicembre»…")

    private class FakeApi : FilesApi {
        val queries = mutableListOf<Triple<String, String?, Int?>>()
        val executed = mutableListOf<Pair<ActionDefinition, String?>>()
        var folders = SearchFolders()
        override suspend fun search(query: String, kind: String?, days: Int?): List<FoundFile> {
            queries += Triple(query, kind, days)
            return listOf(FoundFile(7, "Bolletta_luce_dic.pdf", "Documenti › Casa"))
        }
        override suspend fun folders() = folders
        override suspend fun addFolder(path: String): SearchFolders {
            if (path.length <= 3) throw HttpException(400, "A whole drive cannot be authorised: choose a folder")
            folders = folders.copy(folders = folders.folders + SearchFolderInfo("f1", "Documenti", path))
            return folders
        }
        override suspend fun removeFolder(id: String) = folders.copy(folders = folders.folders.filter { it.id != id }).also { folders = it }
        override suspend fun setOptions(options: FileSearchOptions) = folders.copy(options = options).also { folders = it }
        override suspend fun reindex() = folders
        override suspend fun browse(path: String?) = BrowseResult(path, null, null, emptyList())
        override suspend fun clearIndex() {}
        var meaningInfo = MeaningInfo(enabled = true, ollama = true, modelReady = false)
        var pulls = 0
        override suspend fun meaning() = meaningInfo.copy(enabled = folders.options.searchByMeaning)
        override suspend fun pullMeaningModel(images: Boolean): MeaningInfo { pulls++; meaningInfo = meaningInfo.copy(pullPercent = 0); return meaning() }
        override suspend fun execute(action: ActionDefinition, confirmationToken: String?): ActionResult {
            executed += action to confirmationToken
            if (action.type != "files.open_found" && confirmationToken == null)
                return ActionResult(ActionStatus.CONFIRMATION_REQUIRED, "Spostare «Bolletta_luce_dic.pdf» da Documenti › Casa a Documenti › Casa › 2026?", confirmationToken = "tok")
            if (!folders.options.allowChanges && action.type != "files.open_found")
                return ActionResult(ActionStatus.DENIED, "Le modifiche ai file sono spente")
            return ActionResult(ActionStatus.SUCCEEDED, if (action.type == "files.open_found") "Aperto «Bolletta_luce_dic.pdf»" else "Spostato in Documenti › Casa › 2026")
        }
    }

    @Test
    fun search_by_meaning_card_follows_the_pc_state() = runTest {
        val api = FakeApi()
        val c = FileSearchController { api }
        c.loadMeaning()
        val m = c.state.value.meaning!!
        assertEquals("Manca embeddinggemma-2:270m (circa 0,35 GB): scaricalo per cercare anche per significato", FileSearchController.meaningLine(m))
        assertTrue(FileSearchController.canDownloadMeaning(m))
        c.downloadMeaningModel()
        assertEquals(1, api.pulls)
        val pulling = c.state.value.meaning!!
        assertEquals("Scarico embeddinggemma-2:270m… 0%", FileSearchController.meaningLine(pulling))
        assertTrue(!FileSearchController.canDownloadMeaning(pulling), "no second download while one runs")

        val ready = MeaningInfo(enabled = true, ollama = true, modelReady = true, withVector = 1200, files = 3400)
        assertEquals("Preparo i file: 1.200 di 3.400", FileSearchController.meaningLine(ready))
        assertEquals("Attiva su 3.400 file", FileSearchController.meaningLine(ready.copy(withVector = 3400)))
        assertEquals("Serve Ollama sul PC (lo installi da Documenti)", FileSearchController.meaningLine(MeaningInfo(enabled = true)))

        c.setOptions(FileSearchOptions(searchByMeaning = false))
        assertEquals("Spenta: cerco solo per parole", FileSearchController.meaningLine(c.state.value.meaning!!))
        assertEquals(false, api.folders.options.searchByMeaning)
    }

    @Test
    fun search_sends_words_kind_and_last_month() = runTest {
        val api = FakeApi()
        val c = FileSearchController { api }
        c.setQuery("  bolletta luce ")
        c.setKind(FileKind.PDF)
        c.setLastMonth(true)
        c.search()
        assertEquals(Triple("bolletta luce", "pdf", 31), api.queries.single())
        assertEquals(1, c.state.value.results.size)
        assertTrue(c.state.value.searched)
        c.setQuery("")
        c.search()
        assertTrue(c.state.value.results.isEmpty())
        assertEquals(1, api.queries.size, "an empty box does not ask the PC")
    }

    @Test
    fun open_runs_at_once_and_shows_the_pcs_answer() = runTest {
        val api = FakeApi()
        val c = FileSearchController { api }
        c.open(bill)
        assertEquals("files.open_found", api.executed.single().first.type)
        assertEquals(7, api.executed.single().first.parameters["id"]!!.jsonPrimitive.content.toInt())
        assertEquals("Aperto «Bolletta_luce_dic.pdf»", c.state.value.notice)
    }

    @Test
    fun move_asks_confirmation_and_reports_the_real_outcome() = runTest {
        val api = FakeApi().apply { folders = SearchFolders(options = FileSearchOptions(allowChanges = true)) }
        val c = FileSearchController { api }
        c.setQuery("bolletta")
        c.change(FileChangeKind.MOVE, bill, " Documenti/Casa/2026 ")
        assertTrue(c.state.value.confirm!!.startsWith("Spostare «Bolletta_luce_dic.pdf»"))
        assertEquals("Documenti/Casa/2026", api.executed.single().first.parameters["to"]!!.jsonPrimitive.content)
        c.confirm(true)
        assertEquals("tok", api.executed.last().second)
        assertEquals("Spostato in Documenti › Casa › 2026", c.state.value.notice)
        assertEquals(1, api.queries.size, "results are refreshed after a change")
    }

    @Test
    fun changes_off_and_cancel_are_reported_without_doing_anything() = runTest {
        val api = FakeApi()
        val c = FileSearchController { api }
        c.change(FileChangeKind.RECYCLE, bill)
        c.confirm(true)
        assertEquals("Le modifiche ai file sono spente", c.state.value.error)
        c.change(FileChangeKind.RENAME, bill, "")
        assertEquals("Scrivi il nuovo nome", c.state.value.error)
        c.change(FileChangeKind.RECYCLE, bill)
        c.confirm(false)
        assertEquals("Annullato: non ho toccato niente", c.state.value.notice)
    }

    @Test
    fun folders_are_added_with_the_pcs_reason_when_refused() = runTest {
        val api = FakeApi()
        val c = FileSearchController { api }
        c.addFolder("C:\\")
        assertEquals("A whole drive cannot be authorised: choose a folder", c.state.value.error)
        c.addFolder("C:\\Users\\utente\\Documents")
        assertNull(c.state.value.error)
        assertEquals("Documenti", c.state.value.folders!!.folders.single().name)
        c.setOptions(FileSearchOptions(allowChanges = true))
        assertTrue(c.state.value.folders!!.options.allowChanges)
        c.removeFolder("f1")
        assertTrue(c.state.value.folders!!.folders.isEmpty())
    }

    @Test
    fun no_pc_means_a_clear_message() = runTest {
        val c = FileSearchController { null }
        c.setQuery("x")
        c.search()
        assertEquals(FileSearchController.NO_PC, c.state.value.error)
    }

    @Test
    fun sizes_and_folder_states_read_well() {
        assertEquals("182 KB", FileSearchController.size(186_000))
        assertEquals("1,2 MB", FileSearchController.size(1_260_000))
        assertEquals("Indicizzazione… 412 file letti", FileSearchController.folderState(SearchFolderInfo("a", "Download", state = "indexing", processed = 412)))
        assertEquals("1.240 file", FileSearchController.folderState(SearchFolderInfo("a", "Documenti", state = "ready", files = 1240)))
    }

    @Test
    fun agent_json_is_read() = runTest {
        val bodies = mapOf(
            "/files/search" to """[{"id":7,"name":"Bolletta_luce_dic.pdf","place":"Documenti › Casa","extension":".pdf","size":186000,"modified":"2026-12-16T10:00:00+00:00","foundIn":"name+text","snippet":"…periodo di «dicembre»…"}]""",
            "/files/folders" to """{"folders":[{"id":"a1b2","name":"Documenti","path":"C:\\Users\\utente\\Documents","addedAt":"2026-12-19T23:00:00+00:00","state":"ready","files":1240,"processed":1240,"lastIndexed":"2026-12-19T23:01:00+00:00","problem":null}],"options":{"readContents":true,"autoUpdate":true,"allowChanges":false},"indexBytes":524288}""",
            "/files/browse" to """{"path":null,"parent":null,"refusal":null,"dirs":[{"name":"Documenti","path":"C:\\Users\\utente\\Documents"}]}""",
        )
        val http = object : HttpTransport {
            val sent = mutableListOf<HttpRequest>()
            override suspend fun send(request: HttpRequest): HttpResponse {
                sent += request
                return HttpResponse(200, bodies.getValue(bodies.keys.first { request.url.substringBefore('?').endsWith(it) }))
            }
        }
        val api = AgentClient(http, "https://pc:8443", { "t" }).files
        val hit = api.search("bolletta luce", "pdf", 31).single()
        assertEquals("name+text", hit.foundIn)
        assertTrue(http.sent.last().url.contains("q=bolletta+luce&kind=pdf&days=31"))
        val f = api.folders()
        assertEquals("ready", f.folders.single().state)
        assertEquals(false, f.options.allowChanges)
        assertEquals("Documenti", api.browse(null).dirs.single().name)
    }
}
