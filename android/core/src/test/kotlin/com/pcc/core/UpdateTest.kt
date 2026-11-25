package com.pcc.core

import com.pcc.core.agent.UpdateStatus
import com.pcc.core.agent.isNewerVersion
import com.pcc.core.model.ActionJson
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class UpdateTest {
    @Test
    fun comparesSemanticVersions() {
        assertTrue(isNewerVersion("2.5.0", "2.4.0"))
        assertTrue(isNewerVersion("v2.10.0", "2.9.9"))
        assertTrue(isNewerVersion("3.0.0", "2.99.99"))
        assertTrue(isNewerVersion("2.5.0", "2.5.0-beta"))
        assertFalse(isNewerVersion("2.5.0-beta", "2.5.0"))
        assertFalse(isNewerVersion("2.4.0", "2.4.0"))
        assertFalse(isNewerVersion("2.3.3", "2.4.0"))
        assertFalse(isNewerVersion(null, "2.4.0"))
        assertFalse(isNewerVersion("latest", "2.4.0"))
    }

    @Test
    fun readsAgentUpdateStatus() {
        // As serialized by the agent: camelCase, null fields omitted, extra fields ignored.
        val s = ActionJson.json.decodeFromString(UpdateStatus.serializer(),
            """{"currentVersion":"2.5.0","latestVersion":"2.5.1","agentUpdateReady":true,"apkVersion":"2.5.1","apkSize":123,"checking":false,"future":1}""")
        assertEquals("2.5.1", s.apkVersion)
        assertTrue(s.agentUpdateReady)
        assertNull(s.lastError)
    }
}
