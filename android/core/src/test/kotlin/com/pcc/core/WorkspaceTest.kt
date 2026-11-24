package com.pcc.core

import com.pcc.core.model.Actions
import com.pcc.core.model.ButtonSize
import com.pcc.core.model.DashboardButton
import com.pcc.core.model.Workspace
import com.pcc.core.workspace.DefaultWorkspace
import com.pcc.core.workspace.InMemoryWorkspaceStore
import com.pcc.core.workspace.PortablePc
import com.pcc.core.workspace.PortableSettings
import com.pcc.core.workspace.WorkspaceRepository
import com.pcc.core.workspace.WorkspaceTransfer
import com.pcc.core.workspace.WorkspaceValidator
import kotlinx.coroutines.delay
import kotlinx.coroutines.test.runTest
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertNotEquals
import kotlin.test.assertTrue

class WorkspaceTest {
    @Test fun `default workspace contains the gaming example and is valid`() {
        val ws = DefaultWorkspace.create()
        assertTrue(WorkspaceValidator.validate(ws).isEmpty(), WorkspaceValidator.validate(ws).toString())
        val gaming = ws.section("gaming")!!
        assertEquals(listOf("Steam", "Discord", "Spotify", "Valorant", "Gaming Setup", "Shutdown"), gaming.buttons.map { it.name })
        assertEquals("action.sequence", gaming.buttons[4].action.type)
    }

    @Test fun `section management`() = runTest {
        val repo = WorkspaceRepository(InMemoryWorkspaceStore(), backgroundScope, 10).apply { load { Workspace() } }
        val uni = repo.createSection("Università", "school", "#3366FF")
        repo.renameSection(uni.id, "University")
        repo.setSectionColor(uni.id, "#112233")
        repo.setSectionIcon(uni.id, "science")
        repo.setSectionHidden(uni.id, true)
        val cat = repo.createCategory("Study")
        repo.setSectionCategory(uni.id, cat.id)
        val copy = repo.duplicateSection(uni.id)
        assertNotEquals(uni.id, copy.id)
        repo.moveSection(1, 0)
        assertEquals(copy.id, repo.current.sections.first().id)
        repo.deleteCategory(cat.id)
        assertTrue(repo.current.sections.all { it.categoryId == null })
        repo.deleteSection(copy.id)
        assertEquals(listOf("University"), repo.current.sections.map { it.name })
        assertFailsWith<IllegalArgumentException> { repo.setSectionColor(uni.id, "red") }
    }

    @Test fun `button management and autosave`() = runTest {
        val store = InMemoryWorkspaceStore()
        val repo = WorkspaceRepository(store, backgroundScope, 10).apply { load { Workspace() } }
        val s = repo.createSection("Gaming")
        val a = repo.addButton(s.id, DashboardButton("", "Discord", Actions.launch("discord")))
        val b = repo.addButton(s.id, DashboardButton("", "Steam", Actions.launch("steam")))
        repo.moveButton(s.id, 1, 0)
        assertEquals(listOf("Steam", "Discord"), repo.current.section(s.id)!!.buttons.map { it.name })
        repo.resizeButton(s.id, a.id, ButtonSize(2, 2))
        val dup = repo.duplicateButton(s.id, b.id)
        repo.updateButton(s.id, dup.copy(name = "Steam Big Picture"))
        repo.deleteButton(s.id, a.id)
        delay(50)
        assertEquals(listOf("Steam", "Steam Big Picture"), store.saved!!.section(s.id)!!.buttons.map { it.name })
        assertTrue(store.saveCount >= 1)
    }

    @Test fun `export import roundtrip without secrets`() {
        val ws = DefaultWorkspace.create()
        val text = WorkspaceTransfer.export(ws, PortableSettings("anthropic", "claude-opus-5-5", pairedPcs = listOf(PortablePc("Desktop", "192.168.1.5", 5287, "AB"))), "0.1.0", "2026-11-24T10:00:00Z")
        val back = WorkspaceTransfer.import(text)
        assertEquals(ws, back.workspace)
        assertEquals("Desktop", back.settings.pairedPcs.single().name)
    }

    @Test fun `export refuses anything that looks like a key`() {
        val ws = Workspace(sections = listOf(com.pcc.core.model.Section("s", "S", buttons = listOf(
            DashboardButton("b", "B", Actions.web("https://x.io/?k=sk-ant-api03-abcdefghijklmnop"))))))
        assertFailsWith<IllegalStateException> { WorkspaceTransfer.export(ws, PortableSettings(), "0", "now") }
    }

    @Test fun `import rejects invalid files`() {
        assertFailsWith<IllegalArgumentException> { WorkspaceTransfer.import("{\"hello\":1}") }
        assertFailsWith<IllegalArgumentException> { WorkspaceTransfer.import("""{"format":"pcc-workspace/1","exportedAt":"x","appVersion":"1","workspace":{"schemaVersion":99,"sections":[]}}""") }
    }
}
