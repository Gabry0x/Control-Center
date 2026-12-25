package com.pcc.core

import com.pcc.core.commands.BrowseResult
import com.pcc.core.commands.DocDate
import com.pcc.core.commands.DocFormat
import com.pcc.core.commands.DocTab
import com.pcc.core.commands.DocumentsApi
import com.pcc.core.commands.DocumentsController
import com.pcc.core.commands.FileSearchOptions
import com.pcc.core.commands.FilesApi
import com.pcc.core.commands.FoundFile
import com.pcc.core.commands.LocalModelInfo
import com.pcc.core.commands.SearchFolderInfo
import com.pcc.core.commands.SearchFolders
import com.pcc.core.model.ActionDefinition
import com.pcc.core.model.ActionJson
import com.pcc.core.model.ActionResult
import com.pcc.core.model.ActionStatus
import kotlinx.coroutines.test.runTest
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.jsonPrimitive
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

/** Only invented documents and data. */
class DocumentsTest {
    private val lease = FoundFile(12, "Contratto_esempio.docx", "Documenti › Casa", ".docx")

    private class FakeDocs(var model: LocalModelInfo = LocalModelInfo("ready", "gemma3:4b")) : DocumentsApi {
        val executed = mutableListOf<Pair<ActionDefinition, String?>>()
        var calendarFailsAt = -1
        override suspend fun model() = model
        override suspend fun setModel(name: String) = model.copy(model = name).also { model = it }
        override suspend fun pull() = model.copy(pulling = model.model, pullPercent = 0).also { model = it }
        override suspend fun installOllama() {}
        val uploaded = mutableListOf<Triple<String, String, String>>()
        var uploadFailsAt = -1
        var listed = emptyList<FoundFile>()
        override suspend fun uploads() = listed
        override suspend fun upload(name: String, base64: String, place: String): FoundFile {
            if (uploaded.size == uploadFailsAt) throw com.pcc.core.net.HttpException(400, "Scegli una cartella autorizzata")
            uploaded += Triple(name, base64, place)
            val file = FoundFile(50L + uploaded.size, name, place.replace("/", " › "), ".txt")
            listed = listOf(file) + listed
            return file
        }
        override suspend fun execute(action: ActionDefinition, confirmationToken: String?): ActionResult {
            executed += action to confirmationToken
            val cloud = action.parameters["cloud"]?.jsonPrimitive?.booleanOrNull == true
            if (cloud && confirmationToken == null)
                return ActionResult(ActionStatus.CONFIRMATION_REQUIRED, "Riassunto: mandare il testo di «Contratto_esempio.docx» a Google Gemini?", confirmationToken = "tok")
            if (!cloud && !model.ready && action.type.startsWith("documents.") && action.type != "documents.create")
                return ActionResult.fail("Sul PC non c'è il modello locale (gemma3:4b). Il documento resta sul PC.")
            val by = if (cloud) """"model":"Google Gemini","local":false""" else """"model":"gemma3:4b","local":true"""
            val json = when (action.type) {
                "documents.summarize" -> """{$by,"userOnly":"x","private":{"summary":"Affitto di prova per 4 anni."}}"""
                "documents.extract" -> """{$by,"private":{"fields":[{"label":"Canone","value":"100 €"}],"dates":[{"what":"Disdetta","date":"2028-07-31"},{"what":"Fine","date":"2029-01-31"}]}}"""
                "documents.ask" -> """{$by,"private":{"answer":"Entro il 31 luglio 2028."}}"""
                "documents.draft" -> """{$by,"private":{"title":"Lettera di prova","text":"Gentile signore,\n\ntesto."}}"""
                "documents.create" -> """{"id":40,"name":"Lettera di prova.docx","place":"Documenti › Casa"}"""
                "documents.propose_tasks" -> """{$by,"private":{"tasks":[{"title":"Compilare la domanda","due":"2027-01-31"},{"title":"Leggere il regolamento","due":null}]}}"""
                "calendar.create_event" -> {
                    if (executed.count { it.first.type == "calendar.create_event" } - 1 == calendarFailsAt) return ActionResult.fail("Google non è collegato")
                    "{}"
                }
                else -> "{}"
            }
            val msg = if (action.type == "documents.create") "Creato «Lettera di prova.docx» in Documenti › Casa" else "Pronto"
            return ActionResult.ok(msg, ActionJson.json.parseToJsonElement(json))
        }
    }

    private class FakeFiles : FilesApi {
        override suspend fun search(query: String, kind: String?, days: Int?) =
            listOf(FoundFile(12, "Contratto_esempio.docx", "Documenti › Casa", ".docx"), FoundFile(13, "Foto_esempio.jpg", "Immagini", ".jpg"))
        override suspend fun folders() = SearchFolders(listOf(SearchFolderInfo("f1", "Documenti", "C:/esempio")))
        override suspend fun addFolder(path: String) = folders()
        override suspend fun removeFolder(id: String) = folders()
        override suspend fun setOptions(options: FileSearchOptions) = folders()
        override suspend fun reindex() = folders()
        override suspend fun browse(path: String?) = BrowseResult()
        override suspend fun clearIndex() {}
        override suspend fun execute(action: ActionDefinition, confirmationToken: String?) = ActionResult.ok()
    }

    @Test
    fun picking_offers_only_documents_the_pc_can_read() = runTest {
        val c = DocumentsController({ FakeDocs() }, { FakeFiles() })
        c.setPickQuery("contratto")
        c.findDocuments()
        assertEquals(listOf("Contratto_esempio.docx"), c.state.value.pickResults.map { it.name })
    }

    @Test
    fun summary_runs_on_the_local_model_and_shows_it_was_local() = runTest {
        val api = FakeDocs()
        val c = DocumentsController({ api }, { FakeFiles() })
        c.choose(lease)
        c.summarize()
        val (action, token) = api.executed.single()
        assertEquals("documents.summarize", action.type)
        assertNull(action.parameters["cloud"], "never online unless asked")
        assertNull(token)
        assertEquals("Affitto di prova per 4 anni.", c.state.value.summary)
        assertTrue(c.state.value.usedBy!!.local)
    }

    @Test
    fun without_local_model_the_text_goes_online_only_after_offer_and_pc_confirmation() = runTest {
        val api = FakeDocs(LocalModelInfo("notInstalled", "gemma3:4b"))
        val c = DocumentsController({ api }, { FakeFiles() })
        c.choose(lease)
        c.summarize()
        assertTrue(c.state.value.cloudOffer)
        assertNull(c.state.value.error, "the PC's message for Aurora is not shown, the offer is")
        assertEquals(1, api.executed.size)

        c.useCloudOnce()
        assertNull(api.executed.last().second)
        assertEquals(true, api.executed.last().first.parameters["cloud"]!!.jsonPrimitive.booleanOrNull)
        assertTrue(c.state.value.confirm!!.contains("Google Gemini"))
        assertNull(c.state.value.summary, "nothing sent before the yes")

        c.confirm(true)
        assertEquals("tok", api.executed.last().second)
        assertEquals("Affitto di prova per 4 anni.", c.state.value.summary)
        assertFalse(c.state.value.usedBy!!.local)
    }

    @Test
    fun saying_no_keeps_the_document_on_the_pc() = runTest {
        val api = FakeDocs(LocalModelInfo("modelMissing", "gemma3:4b"))
        val c = DocumentsController({ api }, { FakeFiles() })
        c.choose(lease)
        c.extract()
        c.useCloudOnce()
        c.confirm(false)
        assertEquals(2, api.executed.size, "the confirmed request is never sent")
        assertTrue(c.state.value.notice!!.contains("resta sul PC"))
        assertFalse(c.state.value.extracted)
    }

    @Test
    fun extraction_and_questions_fill_their_tabs() = runTest {
        val c = DocumentsController({ FakeDocs() }, { FakeFiles() })
        c.choose(lease)
        c.extract()
        assertEquals(DocTab.DATA, c.state.value.tab)
        assertEquals("Canone", c.state.value.fields.single().label)
        assertEquals(listOf("2028-07-31", "2029-01-31"), c.state.value.dates.map { it.date })
        c.setQuestion("entro quando la disdetta?")
        c.ask()
        assertEquals("entro quando la disdetta?" to "Entro il 31 luglio 2028.", c.state.value.answers.single().let { it.question to it.answer })
        assertEquals("", c.state.value.question)
        c.choose(null)
        assertTrue(c.state.value.answers.isEmpty() && c.state.value.fields.isEmpty(), "results belong to their document")
    }

    @Test
    fun deadlines_go_to_the_calendar_as_all_day_events_and_stop_at_the_first_problem() = runTest {
        val api = FakeDocs()
        val c = DocumentsController({ api }, { FakeFiles() })
        c.choose(lease)
        c.extract()
        c.addDatesToCalendar()
        val events = api.executed.filter { it.first.type == "calendar.create_event" }.map { it.first.parameters }
        assertEquals(2, events.size)
        assertEquals("2028-07-31", events[0]["start"]!!.jsonPrimitive.content)
        assertEquals(true, events[0]["all_day"]!!.jsonPrimitive.booleanOrNull)
        assertEquals("Disdetta · Contratto_esempio", events[0]["summary"]!!.jsonPrimitive.content)
        assertEquals("Aggiunte al calendario: 2 di 2", c.state.value.notice)

        val failing = FakeDocs().apply { calendarFailsAt = 0 }
        val c2 = DocumentsController({ failing }, { FakeFiles() })
        c2.choose(lease)
        c2.extract()
        c2.addDatesToCalendar()
        assertEquals(1, failing.executed.count { it.first.type == "calendar.create_event" })
        assertTrue(c2.state.value.error!!.contains("Google non è collegato"))
    }

    @Test
    fun draft_is_editable_and_saved_in_an_authorised_folder() = runTest {
        val api = FakeDocs()
        val c = DocumentsController({ api }, { FakeFiles() })
        c.loadFolders()
        assertEquals("Documenti", c.state.value.folder)
        c.choose(lease)
        c.setBasedOnDocument(true)
        c.setRequest("lettera di disdetta")
        c.draft()
        val draft = api.executed.last().first
        assertEquals(12, draft.parameters["source_id"]!!.jsonPrimitive.content.toInt())
        assertEquals("Lettera di prova", c.state.value.draftTitle)

        c.setDraftText("Testo corretto a mano")
        c.setFormat(DocFormat.PDF)
        c.setSubfolder(" Casa / ../ 2028 ")
        c.save()
        val create = api.executed.last().first.parameters
        assertEquals("Testo corretto a mano", create["text"]!!.jsonPrimitive.content)
        assertEquals("Documenti/Casa/2028", create["to"]!!.jsonPrimitive.content)
        assertEquals("pdf", create["format"]!!.jsonPrimitive.content)
        assertTrue(c.state.value.notice!!.startsWith("Creato"))
        assertEquals("", c.state.value.draftText)
    }

    @Test
    fun summary_goes_to_memoria_on_request() = runTest {
        val api = FakeDocs()
        val c = DocumentsController({ api }, { FakeFiles() })
        c.choose(lease)
        c.summarize()
        c.remember()
        val a = api.executed.last().first
        assertEquals("documents.remember", a.type)
        assertEquals(12, a.parameters["id"]!!.jsonPrimitive.content.toInt())
        assertEquals("Pronto", c.state.value.notice)
    }

    @Test
    fun proposed_tasks_go_only_where_and_as_the_user_chose() = runTest {
        val projects = ProjectsTest.FakeProjects()
        val c = DocumentsController({ FakeDocs() }, { FakeFiles() }, { projects })
        c.choose(lease)
        c.proposeTasks()
        assertEquals(DocTab.TASKS, c.state.value.tab)
        assertEquals(2, c.state.value.proposal!!.size)
        assertTrue(projects.added.isEmpty(), "nothing is added by the proposal")
        assertEquals("p1", c.state.value.targetProject)
        c.toggleProposed(1)
        c.setTargetProject(null)
        c.setNewProject("Tirocinio")
        c.addProposed()
        val (id, tasks) = projects.added.single()
        assertEquals("Tirocinio", projects.projects.first { it.id == id }.name)
        assertEquals(listOf("Compilare la domanda"), tasks.map { it.title })
        assertEquals("documento «Contratto_esempio.docx»", tasks.single().source)
        assertEquals("Aggiunte 1 attività a «Tirocinio»", c.state.value.notice)
        assertNull(c.state.value.proposal)
    }

    @Test
    fun model_choice_and_download_reach_the_pc() = runTest {
        val api = FakeDocs(LocalModelInfo("modelMissing", "gemma3:4b"))
        val c = DocumentsController({ api }, { FakeFiles() })
        c.chooseModel("gemma3:1b")
        assertEquals("gemma3:1b", c.state.value.model!!.model)
        c.downloadModel()
        assertEquals("gemma3:1b", c.state.value.model!!.pulling)
    }

    @Test
    fun wire_model_and_helpers() {
        val m = ActionJson.json.decodeFromString(LocalModelInfo.serializer(),
            """{"state":"ready","model":"gemma3:4b","installed":["gemma3:4b"],"pulling":null,"pullPercent":null,"ollamaUrl":"http://127.0.0.1:11434","suggested":[{"name":"gemma3:1b","label":"Gemma 3 1B","size":"0,8 GB","note":"leggero"}],"extra":1}""")
        assertTrue(m.ready)
        assertEquals("Gemma 3 1B", m.suggested.single().label)
        assertFalse(m.strata, "a PC that does not say the engine uses Ollama")
        val q = ActionJson.json.decodeFromString(LocalModelInfo.serializer(),
            """{"state":"checking","model":"strata:qwen4-35b-compact","engine":"strata","detail":null,"installCommand":"irm x | iex","suggested":[{"name":"strata:qwen4-35b-compact","label":"Qwen4 35B Compact"}]}""")
        assertTrue(q.strata && q.checking && !q.ready)
        assertEquals("Qwen4 35B Compact", q.label)
        assertEquals("31 luglio 2028", DocumentsController.italianDate("2028-07-31"))
        assertEquals("boh", DocumentsController.italianDate("boh"))
        assertEquals("Documenti", DocumentsController.place("Documenti", " / "))
        assertEquals("Disdetta · Contratto_esempio", DocumentsController.eventTitle(DocDate("Disdetta", "2028-07-31"), FoundFile(1, "Contratto_esempio.docx", "")))
    }

    private fun item(name: String, size: Long = 3) = com.pcc.core.commands.UploadItem(name, size) { "abc".encodeToByteArray() }

    @Test
    fun uploadAsksNameAndFolderThenSelectsTheFile() = runTest {
        val api = FakeDocs()
        val c = DocumentsController({ api }, { null })
        c.offerUpload(listOf(item("Bolletta di prova.txt")))
        assertEquals("Bolletta di prova", c.state.value.uploadName)
        c.upload()
        assertTrue(api.uploaded.isEmpty(), "no folder yet: nothing is sent")
        c.setUploadFolder("Documenti")
        c.setUploadName("Luce")
        c.upload()
        assertEquals(Triple("Luce.txt", "YWJj", "Documenti/Dal telefono"), api.uploaded.single())
        assertEquals("Luce.txt", c.state.value.document?.name)
        assertEquals("Caricato in Documenti › Dal telefono", c.state.value.notice)
        assertEquals(1, c.state.value.recent.size)
        assertNull(c.state.value.uploading)
        assertTrue(c.state.value.toUpload.isEmpty())
    }

    @Test
    fun uploadRefusesWhatThePcWouldNotTakeAndKeepsWhatWasSaved() = runTest {
        val api = FakeDocs().apply { uploadFailsAt = 1 }
        val c = DocumentsController({ api }, { null })
        c.offerUpload(listOf(item("programma.exe"), item("grande.pdf", 30L * 1024 * 1024)))
        assertTrue(c.state.value.toUpload.isEmpty())
        assertEquals("Il file è troppo grande (massimo 20 MB)", c.state.value.error)
        c.offerUpload(listOf(item("uno.txt"), item("due.txt"), item("tre.txt")))
        c.setUploadFolder("Documenti")
        c.upload()
        assertEquals(1, api.uploaded.size)
        assertEquals("uno.txt", c.state.value.document?.name)
        assertEquals("«due.txt» non caricato: Scegli una cartella autorizzata", c.state.value.error)
    }
}
