package com.pcc.core

import com.pcc.core.commands.MemoryApi
import com.pcc.core.commands.MemoryArea
import com.pcc.core.commands.MemoryController
import com.pcc.core.commands.MemoryList
import com.pcc.core.commands.MemoryNote
import com.pcc.core.commands.MemoryStatus
import com.pcc.core.commands.NoteEdit
import com.pcc.core.commands.NoteRef
import com.pcc.core.commands.NoteStatus
import com.pcc.core.model.ActionJson
import com.pcc.core.net.HttpException
import kotlinx.coroutines.test.runTest
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

/** Only invented notes. */
class MemoryTest {
    private class FakeMemory : MemoryApi {
        val notes = mutableMapOf(
            "routine/palestra.md" to MemoryNote("routine/palestra.md", "Palestra", "routine", text = "Alle 18, vedi [[Casa]]",
                links = listOf(NoteRef("casa.md", "Casa"))),
            "preferenze/brevi.md" to MemoryNote("preferenze/brevi.md", "Risposte brevi", "preferenze", learned = true, text = "La mattina"),
        )
        val queries = mutableListOf<Triple<String?, String?, Boolean>>()
        val saved = mutableListOf<NoteEdit>()
        override suspend fun list(query: String?, area: String?, review: Boolean): MemoryList {
            queries += Triple(query, area, review)
            val l = notes.values.filter { (!review || it.learned) && (area == null || it.area == area) }
            return MemoryList(l, MemoryStatus(count = notes.size, toReview = notes.values.count { it.learned }, synced = "Google Drive"))
        }
        override suspend fun note(id: String) = notes[id] ?: throw HttpException(404, "La nota non c'è più")
        override suspend fun save(edit: NoteEdit): MemoryNote {
            if (edit.id == null && notes.values.any { it.title.equals(edit.title, true) }) throw HttpException(400, "C'è già una nota «${edit.title}»")
            saved += edit
            val id = edit.id ?: (edit.area + "/" + edit.title.lowercase() + ".md")
            return MemoryNote(id, edit.title, edit.area ?: "generale", edit.status ?: "definitiva", edit.expires, text = edit.text).also { notes[id] = it }
        }
        override suspend fun delete(id: String) { notes.remove(id) ?: throw HttpException(404, "La nota non c'è più") }
        override suspend fun confirm(id: String) = notes.getValue(id).copy(learned = false).also { notes[id] = it }
        override suspend fun sync() = MemoryStatus(count = notes.size, pending = 0, synced = "Google Drive")
    }

    @Test
    fun a_project_finds_its_notes_without_touching_the_memoria_list() = runTest {
        val api = FakeMemory()
        val c = MemoryController { api }
        val related = c.related("Tesi di prova", linked = listOf("risposte brevi"))
        assertEquals(Triple("Tesi di prova", null, false), api.queries.last())
        assertEquals("Risposte brevi", related.first().title, "linked notes come first")
        assertTrue(c.state.value.notes.isEmpty())

        c.openTitle("Palestra")
        assertEquals("routine/palestra.md", c.state.value.open?.id)
        c.openTitle("Bibliografia")
        assertNull(c.state.value.open)
        assertEquals("Bibliografia", c.state.value.draft?.title, "a linked note that does not exist yet is started")
    }

    @Test
    fun list_by_area_and_words() = runTest {
        val api = FakeMemory()
        val c = MemoryController { api }
        c.setArea(MemoryArea.ROUTINE)
        c.setQuery("  palestra ")
        c.load()
        assertEquals(Triple("palestra", "routine", false), api.queries.last())
        assertEquals(listOf("Palestra"), c.state.value.notes.map { it.title })
        assertEquals(1, c.state.value.status!!.toReview)
    }

    @Test
    fun new_note_is_written_on_the_pc_and_a_clash_is_explained() = runTest {
        val api = FakeMemory()
        val c = MemoryController { api }
        c.setArea(MemoryArea.UNIVERSITY)
        c.newNote()
        assertEquals(MemoryArea.UNIVERSITY, c.state.value.draft!!.area)
        c.updateDraft { it.copy(title = "Esame", text = "Il 3 febbraio", status = NoteStatus.TEMPORARY, expires = "2027-02-04") }
        c.save()
        assertEquals(NoteEdit(null, "Esame", "Il 3 febbraio", "universita", "provvisoria", "2027-02-04"), api.saved.single())
        assertEquals("Esame", c.state.value.open!!.title)
        assertNull(c.state.value.draft)

        c.newNote()
        c.updateDraft { it.copy(title = "palestra", text = "x") }
        c.save()
        assertEquals("C'è già una nota «palestra»", c.state.value.error)
        assertTrue(c.state.value.draft != null, "the text typed is not lost")
    }

    @Test
    fun editing_keeps_the_id_and_drops_the_expiry_of_lasting_notes() = runTest {
        val api = FakeMemory()
        val c = MemoryController { api }
        c.open("routine/palestra.md")
        c.edit(c.state.value.open!!)
        c.updateDraft { it.copy(title = "Palestra serale", expires = "2027-01-01") }
        c.save()
        val e = api.saved.single()
        assertEquals("routine/palestra.md", e.id)
        assertNull(e.expires)
    }

    @Test
    fun review_confirm_and_delete() = runTest {
        val api = FakeMemory()
        val c = MemoryController { api }
        c.loadReview()
        assertEquals(listOf("Risposte brevi"), c.state.value.review.map { it.title })
        c.confirm("preferenze/brevi.md")
        assertTrue(c.state.value.review.isEmpty())
        assertFalse(api.notes.getValue("preferenze/brevi.md").learned)
        c.delete("routine/palestra.md")
        assertEquals("Nota cancellata", c.state.value.notice)
        c.delete("routine/palestra.md")
        assertEquals("La nota non c'è più", c.state.value.error)
    }

    @Test
    fun links_open_known_notes_or_start_a_new_one() = runTest {
        val api = FakeMemory()
        val c = MemoryController { api }
        c.open("routine/palestra.md")
        c.follow("Trasloco")
        assertEquals("Trasloco", c.state.value.draft!!.title)
        assertNull(c.state.value.open)
        assertEquals(listOf("Alle 18, vedi " to false, "Casa" to true), MemoryController.linkParts("Alle 18, vedi [[Casa]]"))
        assertEquals(listOf("a " to false, "B" to true, " c " to false, "D" to true), MemoryController.linkParts("a [[B]] c [[ D ]]"))
    }

    @Test
    fun lines_shown_for_status_and_notes() {
        assertEquals("Google Drive · sincronizzata · 48 note", MemoryController.syncLine(MemoryStatus(count = 48, synced = "Google Drive")))
        assertEquals("Cartella sul PC · non raggiungibile, 2 modifiche in attesa · 5 note", MemoryController.syncLine(MemoryStatus(online = false, pending = 2, count = 5)))
        assertEquals("Università · fino al 4 febbraio 2027 · imparata da Aurora",
            MemoryController.meta(MemoryNote("x", "x", "universita", "provvisoria", "2027-02-04", learned = true)))
        val wire = ActionJson.json.decodeFromString(MemoryList.serializer(),
            """{"notes":[{"id":"a.md","title":"A","area":"generale","status":"definitiva","expires":null,"learned":false,"source":null,"updated":"2026-12-20T01:00:00","excerpt":"…"}],"status":{"online":true,"count":1,"pending":0,"conflicts":0,"toReview":0,"synced":null,"areas":["generale"]}}""")
        assertEquals("A", wire.notes.single().title)
    }
}
