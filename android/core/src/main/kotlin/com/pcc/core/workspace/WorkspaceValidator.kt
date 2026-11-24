package com.pcc.core.workspace

import com.pcc.core.model.Workspace

object WorkspaceValidator {
    private val color = Regex("^#[0-9A-Fa-f]{6}$")
    private val actionType = Regex("^[a-z0-9_]+(\\.[a-z0-9_]+)+$")

    fun validate(ws: Workspace): List<String> = buildList {
        val sectionIds = ws.sections.map { it.id }
        if (sectionIds.size != sectionIds.toSet().size) add("Duplicate section ids")
        val buttonIds = ws.sections.flatMap { s -> s.buttons.map { it.id } }
        if (buttonIds.size != buttonIds.toSet().size) add("Duplicate button ids")
        val categoryIds = ws.categories.map { it.id }.toSet()
        for (s in ws.sections) {
            if (s.name.isBlank() || s.name.length > 40) add("Section name must be 1-40 characters")
            if (!color.matches(s.color)) add("Invalid color '${s.color}' for section '${s.name}'")
            if (s.columns !in 2..6) add("Section '${s.name}': columns must be 2..6")
            if (s.categoryId != null && s.categoryId !in categoryIds) add("Section '${s.name}' references unknown category")
            for (b in s.buttons) {
                if (b.name.isBlank() || b.name.length > 40) add("Button name must be 1-40 characters")
                if (!color.matches(b.color)) add("Invalid color '${b.color}' for button '${b.name}'")
                if (!actionType.matches(b.action.type)) add("Button '${b.name}' has an invalid action type '${b.action.type}'")
            }
        }
        for (m in ws.macros) if (m.steps.isEmpty()) add("Macro '${m.name}' has no steps")
    }

    /** Upgrades older schema versions; rejects newer ones. */
    fun migrate(ws: Workspace): Workspace {
        require(ws.schemaVersion <= Workspace.SCHEMA_VERSION) { "Workspace was created by a newer app version (schema ${ws.schemaVersion})" }
        return ws.copy(schemaVersion = Workspace.SCHEMA_VERSION)
    }
}
