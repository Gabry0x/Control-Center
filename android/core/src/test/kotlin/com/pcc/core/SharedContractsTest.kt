package com.pcc.core

import com.pcc.core.model.ActionJson
import com.pcc.core.model.Workspace
import com.pcc.core.workspace.DefaultWorkspace
import com.pcc.core.workspace.WorkspaceValidator
import java.io.File
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

/** Keeps shared/Models/example-workspace.json in sync with the app's default workspace. */
class SharedContractsTest {
    private val file = File("../../shared/Models/example-workspace.json")

    @Test fun `shared example workspace matches the default workspace`() {
        val expected = DefaultWorkspace.create()
        if (System.getenv("REGENERATE_SHARED") == "1" || !file.exists()) {
            file.parentFile.mkdirs()
            file.writeText(ActionJson.pretty.encodeToString(Workspace.serializer(), expected) + "\n")
        }
        val parsed = ActionJson.json.decodeFromString(Workspace.serializer(), file.readText())
        assertEquals(expected, parsed, "Run REGENERATE_SHARED=1 ./gradlew :core:test to update the shared example")
        assertTrue(WorkspaceValidator.validate(parsed).isEmpty())
    }
}
