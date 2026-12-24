package com.pcc.core

import com.pcc.core.agent.AgentClient
import com.pcc.core.agent.OLD_AGENT_NO_LESSONS
import com.pcc.core.net.HttpException
import com.pcc.core.net.HttpResponse
import com.pcc.core.net.HttpTransport
import kotlinx.coroutines.runBlocking
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith

class LessonsClientTest {
    private fun client(status: Int, body: String) =
        AgentClient(object : HttpTransport { override suspend fun send(request: com.pcc.core.net.HttpRequest) = HttpResponse(status, body) }, "https://pc:1") { "t" }

    private fun failure(status: Int, body: String) =
        runBlocking { assertFailsWith<HttpException> { client(status, body).lessons("GET", "") } }

    @Test fun `an agent without lessons says to update it`() = assertEquals(OLD_AGENT_NO_LESSONS, failure(404, "").message)

    @Test fun `a lesson that is gone keeps the agent's words`() =
        assertEquals("Quella lezione non c'è più", failure(404, """{"error":"Quella lezione non c'è più"}""").message)
}
