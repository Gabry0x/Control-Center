package com.pcc.core

import com.pcc.core.agent.AgentClient
import com.pcc.core.commands.CommandApi
import com.pcc.core.commands.CommandCenterController
import com.pcc.core.commands.CommandPlan
import com.pcc.core.commands.CommandRun
import com.pcc.core.commands.CommandRunStatus
import com.pcc.core.commands.CommandSuggestion
import com.pcc.core.commands.PlannedAction
import com.pcc.core.commands.StepOutcome
import com.pcc.core.model.ActionDefinition
import com.pcc.core.model.ActionStatus
import com.pcc.core.model.RiskLevel
import com.pcc.core.net.HttpException
import com.pcc.core.net.HttpRequest
import com.pcc.core.net.HttpResponse
import com.pcc.core.net.HttpTransport
import kotlinx.coroutines.test.runTest
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue

class CommandCenterTest {
    private class FakeApi : CommandApi {
        var plans = 0
        val runs = mutableListOf<Pair<String, String?>>()
        var askConfirmation = false
        var failWith: Throwable? = null
        override suspend fun plan(text: String): CommandPlan {
            failWith?.let { throw it }
            plans++
            if (text == "boh") return CommandPlan("p0", text, note = "Comando non riconosciuto")
            return CommandPlan("p1", text, steps = listOf(PlannedAction(ActionDefinition(type = "audio.set_volume"), "Set volume: 25")),
                needsConfirmation = askConfirmation, risk = if (askConfirmation) RiskLevel.SENSITIVE else RiskLevel.SAFE)
        }
        override suspend fun run(planId: String, confirmationToken: String?): CommandRun {
            runs += planId to confirmationToken
            if (askConfirmation && confirmationToken == null)
                return CommandRun(planId, status = CommandRunStatus.CONFIRMATION_REQUIRED, message = "Chiudere le app?", confirmationToken = "tok")
            return CommandRun(planId, status = CommandRunStatus.SUCCEEDED, message = "Volume set to 25%",
                steps = listOf(StepOutcome("Set volume: 25", "audio.set_volume", ActionStatus.SUCCEEDED, "Volume set to 25%")))
        }
        override suspend fun history(limit: Int) = emptyList<CommandRun>()
        override suspend fun suggest(text: String, max: Int) = listOf(CommandSuggestion("app", "Discord", "apri Discord"))
    }

    @Test
    fun plan_then_run_shows_the_pc_result() = runTest {
        val api = FakeApi()
        val c = CommandCenterController { api }
        c.setText("volume al 25%")
        c.plan()
        assertNotNull(c.state.value.plan)
        assertTrue(api.runs.isEmpty()) // showing the plan runs nothing
        c.run()
        assertEquals(CommandRunStatus.SUCCEEDED, c.state.value.run?.status)
        assertNull(c.state.value.plan)
        assertEquals(listOf<Pair<String, String?>>("p1" to null), api.runs)
    }

    @Test
    fun confirmation_is_asked_and_only_a_yes_runs() = runTest {
        val api = FakeApi().apply { askConfirmation = true }
        val c = CommandCenterController { api }
        c.plan("chiudi il gaming")
        c.run()
        assertEquals("Chiudere le app?", c.state.value.confirm)
        c.confirm(true)
        assertEquals(listOf<Pair<String, String?>>("p1" to null, "p1" to "tok"), api.runs)
        assertEquals(CommandRunStatus.SUCCEEDED, c.state.value.run?.status)

        val c2 = CommandCenterController { api }
        api.runs.clear()
        c2.plan("chiudi il gaming")
        c2.run()
        c2.confirm(false)
        assertEquals(listOf<Pair<String, String?>>("p1" to null), api.runs)
        assertNull(c2.state.value.run)
    }

    @Test
    fun not_understood_and_errors_are_explained() = runTest {
        val api = FakeApi()
        val c = CommandCenterController { api }
        c.plan("boh")
        assertEquals("Comando non riconosciuto", c.state.value.error)
        assertFalse(c.state.value.plan!!.canRun)
        c.run()
        assertTrue(api.runs.isEmpty())

        api.failWith = HttpException(404, "not found")
        c.plan("volume al 10%")
        assertTrue(c.state.value.error!!.contains("Aggiorna l'agent"))
        assertFalse(CommandCenterController { null }.also { it.plan("x") }.state.value.busy)
    }

    @Test
    fun agent_json_is_read() = runTest {
        val bodies = mapOf(
            "/commands/plan" to """{"id":"a1","text":"apri Discord e Spotify","origin":"local","steps":[{"action":{"id":"c_1","type":"application.launch","parameters":{"application":"Discord"}},"title":"Launch application: Discord","category":"applications","risk":"safe","readOnly":false,"fallbacks":[]}],"risk":"safe","needsConfirmation":false,"createdAt":"2026-12-19T18:00:00+00:00"}""",
            "/commands/run" to """{"planId":"a1","text":"apri Discord","origin":"local","status":"partial","message":"1 di 2 azioni completate","steps":[{"title":"Launch application: Discord","type":"application.launch","status":"succeeded","message":"Discord opened","usedFallback":false},{"title":"x","type":"application.launch","status":"failed","message":"not found","usedFallback":false}],"risk":"safe","startedAt":"2026-12-19T18:00:00+00:00","durationMs":812}""",
        )
        val http = object : HttpTransport {
            val sent = mutableListOf<HttpRequest>()
            override suspend fun send(request: HttpRequest): HttpResponse {
                sent += request
                val key = bodies.keys.first { request.url.contains(it) }
                return HttpResponse(200, bodies.getValue(key))
            }
        }
        val api = AgentClient(http, "https://pc:8443", { "t" }).commands
        val plan = api.plan("apri Discord e Spotify")
        assertEquals("Launch application: Discord", plan.steps.single().title)
        assertTrue(plan.canRun)
        val run = api.run("a1", null)
        assertEquals(CommandRunStatus.PARTIAL, run.status)
        assertEquals(ActionStatus.FAILED, run.steps[1].status)
        assertTrue(http.sent.first().body!!.contains("\"text\""))
    }
}
