package com.pcc.core

import com.pcc.core.agent.AgentClient
import com.pcc.core.macros.MacroSync
import com.pcc.core.model.ActionDefinition
import com.pcc.core.model.Macro
import com.pcc.core.net.HttpRequest
import com.pcc.core.net.HttpResponse
import com.pcc.core.net.HttpTransport
import kotlinx.coroutines.test.runTest
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.put
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class MacroSyncTest {
    private val gaming = Macro("m1", "Gaming Setup", listOf(
        ActionDefinition(type = "application.launch", parameters = buildJsonObject { put("application", "discord") }),
        ActionDefinition(type = "audio.set_volume", parameters = buildJsonObject { put("level", 30) }),
    ))

    private class Recorder(val status: Int = 200) : HttpTransport {
        val requests = mutableListOf<HttpRequest>()
        override suspend fun send(request: HttpRequest): HttpResponse {
            requests += request
            return HttpResponse(status, if (status == 200) """{"macros":[]}""" else """{"error":"x"}""")
        }
    }

    @Test
    fun sendsTheFullListInTheAgentFormatOnlyWhenItChanged() = runTest {
        val http = Recorder()
        val client = AgentClient(http, "https://pc:5287") { "tok" }
        val sync = MacroSync()

        assertTrue(sync.sync("pc1", listOf(gaming), { client.uploadMacros(it) }))
        assertTrue(sync.sync("pc1", listOf(gaming), { client.uploadMacros(it) }))
        assertEquals(1, http.requests.size)

        val r = http.requests.single()
        assertEquals("PUT", r.method)
        assertTrue(r.url.endsWith("/api/v1/macros"))
        val body = Json.parseToJsonElement(r.body!!).jsonObject["macros"]!!.jsonArray.single().jsonObject
        assertEquals("Gaming Setup", body["name"]!!.jsonPrimitive.content)
        val steps = body["steps"]!!.jsonArray
        assertEquals("application.launch", steps[0].jsonObject["type"]!!.jsonPrimitive.content)
        assertEquals(30, steps[1].jsonObject["parameters"]!!.jsonObject["level"]!!.jsonPrimitive.int)

        assertTrue(sync.sync("pc1", listOf(gaming.copy(name = "Gaming")), { client.uploadMacros(it) }))
        assertEquals(2, http.requests.size)
        sync.onConnected("pc1") // a reconnection sends again: the PC copy may have been deleted
        sync.sync("pc1", listOf(gaming.copy(name = "Gaming")), { client.uploadMacros(it) })
        assertEquals(3, http.requests.size)
    }

    @Test
    fun anOlderAgentIsNotAskedAgainUntilTheNextConnection() = runTest {
        val http = Recorder(status = 404)
        val client = AgentClient(http, "https://pc:5287") { "tok" }
        val sync = MacroSync()

        assertFalse(sync.sync("pc1", listOf(gaming), { client.uploadMacros(it) }))
        assertFalse(sync.sync("pc1", emptyList(), { client.uploadMacros(it) }))
        assertEquals(1, http.requests.size)
        sync.onConnected("pc1")
        sync.sync("pc1", listOf(gaming), { client.uploadMacros(it) })
        assertEquals(2, http.requests.size)
    }

    @Test
    fun aNetworkErrorIsRetriedAtTheNextChange() = runTest {
        var fail = true
        val sync = MacroSync()
        val uploader = com.pcc.core.macros.MacroUploader { if (fail) throw java.io.IOException("offline") else true }
        assertFalse(sync.sync("pc1", listOf(gaming), uploader))
        fail = false
        assertTrue(sync.sync("pc1", listOf(gaming), uploader))
    }
}
