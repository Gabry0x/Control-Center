package com.pcc.core.workspace

import com.pcc.core.model.ButtonSize
import com.pcc.core.model.Category
import com.pcc.core.model.DashboardButton
import com.pcc.core.model.Ids
import com.pcc.core.model.Macro
import com.pcc.core.model.Section
import com.pcc.core.model.Workspace
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock

interface WorkspaceStore {
    suspend fun load(): Workspace?
    suspend fun save(workspace: Workspace)
}

class InMemoryWorkspaceStore(var saved: Workspace? = null) : WorkspaceStore {
    var saveCount = 0
    override suspend fun load() = saved
    override suspend fun save(workspace: Workspace) { saved = workspace; saveCount++ }
}

/**
 * Single source of truth for the user's workspace. Every mutation is validated, published on [state]
 * and saved automatically (debounced) — the UI never writes files itself.
 */
class WorkspaceRepository(
    private val store: WorkspaceStore,
    private val scope: CoroutineScope,
    private val autosaveDelayMs: Long = 400,
) {
    private val _state = MutableStateFlow(Workspace())
    val state: StateFlow<Workspace> = _state.asStateFlow()
    private val saveMutex = Mutex()
    private var pendingSave: Job? = null

    val current: Workspace get() = _state.value

    suspend fun load(default: () -> Workspace = { DefaultWorkspace.create() }) {
        _state.value = store.load()?.let(WorkspaceValidator::migrate) ?: default().also { store.save(it) }
    }

    /** Writes pending changes immediately (call from onStop). */
    suspend fun flush() {
        pendingSave?.cancel()
        saveMutex.withLock { store.save(_state.value) }
    }

    private fun update(transform: (Workspace) -> Workspace): Workspace {
        val next = transform(_state.value)
        WorkspaceValidator.validate(next).takeIf { it.isNotEmpty() }?.let { throw IllegalArgumentException(it.joinToString("; ")) }
        _state.value = next
        pendingSave?.cancel()
        pendingSave = scope.launch {
            delay(autosaveDelayMs)
            saveMutex.withLock { store.save(_state.value) }
        }
        return next
    }

    fun replaceAll(workspace: Workspace) = update { WorkspaceValidator.migrate(workspace) }

    // ---- sections ---------------------------------------------------------------------------

    fun createSection(name: String, icon: String = "dashboard", color: String = "#5B8DEF", categoryId: String? = null, columns: Int = 4): Section {
        val section = Section(Ids.from(name, current.sections.map { it.id }), name.trim(), icon, color, categoryId, columns = columns)
        update { it.copy(sections = it.sections + section) }
        return section
    }

    fun updateSection(id: String, transform: (Section) -> Section) = update { ws ->
        requireSection(ws, id)
        ws.copy(sections = ws.sections.map { if (it.id == id) transform(it).copy(id = id) else it })
    }

    fun renameSection(id: String, name: String) = updateSection(id) { it.copy(name = name.trim()) }
    fun setSectionIcon(id: String, icon: String) = updateSection(id) { it.copy(icon = icon) }
    fun setSectionColor(id: String, color: String) = updateSection(id) { it.copy(color = color) }
    fun setSectionHidden(id: String, hidden: Boolean) = updateSection(id) { it.copy(hidden = hidden) }
    fun setSectionCategory(id: String, categoryId: String?) = updateSection(id) { it.copy(categoryId = categoryId) }
    fun setSectionColumns(id: String, columns: Int) = updateSection(id) { it.copy(columns = columns) }

    fun deleteSection(id: String) = update { ws -> requireSection(ws, id); ws.copy(sections = ws.sections.filterNot { it.id == id }) }

    fun moveSection(from: Int, to: Int) = update { it.copy(sections = it.sections.move(from, to)) }

    fun duplicateSection(id: String): Section {
        val source = requireSection(current, id)
        val ids = current.sections.map { it.id }
        val copy = source.copy(
            id = Ids.from(source.name + " copy", ids),
            name = source.name + " (copy)",
            buttons = source.buttons.map { it.copy(id = Ids.random("btn")) },
        )
        update { ws -> val i = ws.sections.indexOfFirst { it.id == id }; ws.copy(sections = ws.sections.toMutableList().apply { add(i + 1, copy) }) }
        return copy
    }

    // ---- categories -------------------------------------------------------------------------

    fun createCategory(name: String): Category {
        val c = Category(Ids.from(name, current.categories.map { it.id }), name.trim(), current.categories.size)
        update { it.copy(categories = it.categories + c) }
        return c
    }

    fun renameCategory(id: String, name: String) = update { ws -> ws.copy(categories = ws.categories.map { if (it.id == id) it.copy(name = name.trim()) else it }) }

    fun deleteCategory(id: String) = update { ws ->
        ws.copy(categories = ws.categories.filterNot { it.id == id }, sections = ws.sections.map { if (it.categoryId == id) it.copy(categoryId = null) else it })
    }

    fun moveCategory(from: Int, to: Int) = update { ws -> ws.copy(categories = ws.categories.move(from, to).mapIndexed { i, c -> c.copy(order = i) }) }

    // ---- buttons ----------------------------------------------------------------------------

    fun addButton(sectionId: String, button: DashboardButton, index: Int? = null): DashboardButton {
        val b = if (button.id.isBlank() || current.sections.any { s -> s.buttons.any { it.id == button.id } }) button.copy(id = Ids.random("btn")) else button
        updateButtons(sectionId) { list -> list.toMutableList().apply { add((index ?: size).coerceIn(0, size), b) } }
        return b
    }

    fun updateButton(sectionId: String, button: DashboardButton) = updateButtons(sectionId) { list ->
        require(list.any { it.id == button.id }) { "Button ${button.id} not found" }
        list.map { if (it.id == button.id) button else it }
    }

    fun deleteButton(sectionId: String, buttonId: String) = updateButtons(sectionId) { list ->
        require(list.any { it.id == buttonId }) { "Button $buttonId not found" }
        list.filterNot { it.id == buttonId }
    }

    fun moveButton(sectionId: String, from: Int, to: Int) = updateButtons(sectionId) { it.move(from, to) }

    fun resizeButton(sectionId: String, buttonId: String, size: ButtonSize) = updateButtons(sectionId) { list ->
        list.map { if (it.id == buttonId) it.copy(size = size) else it }
    }

    fun duplicateButton(sectionId: String, buttonId: String): DashboardButton {
        val src = requireSection(current, sectionId).buttons.firstOrNull { it.id == buttonId } ?: throw IllegalArgumentException("Button $buttonId not found")
        val i = requireSection(current, sectionId).buttons.indexOf(src)
        return addButton(sectionId, src.copy(id = Ids.random("btn"), name = src.name + " (copy)"), i + 1)
    }

    fun moveButtonToSection(fromSection: String, buttonId: String, toSection: String) = update { ws ->
        val button = requireSection(ws, fromSection).buttons.firstOrNull { it.id == buttonId } ?: throw IllegalArgumentException("Button $buttonId not found")
        requireSection(ws, toSection)
        ws.copy(sections = ws.sections.map {
            when (it.id) {
                fromSection -> it.copy(buttons = it.buttons.filterNot { b -> b.id == buttonId })
                toSection -> it.copy(buttons = it.buttons + button)
                else -> it
            }
        })
    }

    private fun updateButtons(sectionId: String, transform: (List<DashboardButton>) -> List<DashboardButton>) =
        updateSection(sectionId) { it.copy(buttons = transform(it.buttons)) }

    // ---- macros -----------------------------------------------------------------------------

    fun upsertMacro(macro: Macro): Macro {
        val m = if (macro.id.isBlank()) macro.copy(id = Ids.from(macro.name, current.macros.map { it.id })) else macro
        update { ws -> ws.copy(macros = if (ws.macros.any { it.id == m.id }) ws.macros.map { if (it.id == m.id) m else it } else ws.macros + m) }
        return m
    }

    fun deleteMacro(id: String) = update { ws -> ws.copy(macros = ws.macros.filterNot { it.id == id }) }

    fun findMacro(idOrName: String): Macro? =
        current.macros.firstOrNull { it.id == idOrName } ?: current.macros.firstOrNull { it.name.equals(idOrName, ignoreCase = true) }

    fun findSection(idOrName: String): Section? =
        current.section(idOrName) ?: current.sections.firstOrNull { it.name.equals(idOrName, ignoreCase = true) }

    private fun requireSection(ws: Workspace, id: String) = ws.section(id) ?: throw IllegalArgumentException("Section '$id' not found")
}

internal fun <T> List<T>.move(from: Int, to: Int): List<T> {
    require(from in indices) { "Invalid position $from" }
    val list = toMutableList()
    val item = list.removeAt(from)
    list.add(to.coerceIn(0, list.size), item)
    return list
}
