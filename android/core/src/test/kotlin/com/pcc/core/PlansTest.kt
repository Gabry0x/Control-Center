package com.pcc.core

import com.pcc.core.commands.PlanChangeRequest
import com.pcc.core.commands.PlanOutcome
import com.pcc.core.commands.PlanProposal
import com.pcc.core.commands.PlansApi
import com.pcc.core.commands.PlansController
import com.pcc.core.commands.PlansOverview
import com.pcc.core.jarvis.JarvisReducer
import kotlinx.coroutines.test.runTest
import kotlinx.serialization.json.Json
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull

/** Only invented plans. */
class PlansTest {
    private class FakePlans : PlansApi {
        val calls = mutableListOf<String>()
        override suspend fun overview() = PlansOverview(canRestore = true)
        override suspend fun confirm(id: String?): PlanOutcome { calls += "confirm $id"; return PlanOutcome("Piano nel calendario") }
        override suspend fun cancel(): PlanOutcome { calls += "cancel"; return PlanOutcome("Annullato") }
        override suspend fun change(request: PlanChangeRequest): PlanOutcome { calls += request.action + " " + request.block; return PlanOutcome("Fatto") }
        override suspend fun start(block: String?, project: String?): PlanOutcome { calls += if (project == null) "start" else "start $project"; return PlanOutcome("Vado?", proposal = PlanProposal("p2", "start")) }
        override suspend fun stop() = PlanOutcome("Vado?")
        override suspend fun restore() = PlanOutcome("Vado?")
    }

    @Test
    fun aCardInTheChatCarriesTheProposal() {
        val state = Json.parseToJsonElement(
            """{"lines":[{"role":"assistant","text":"Vado?","plan":{"id":"p1","kind":"plan","title":"Relazione","confirm":"Vai","leftOut":[],
               "rows":[{"blockId":"b","day":"Lun 11","time":"15:00 – 16:00","title":"Indice","done":false}],"materials":[{"name":"Appunti.pdf","found":true,"where":null}]}}]}""")
        val plan = JarvisReducer.fromState(state).lines.single().plan!!
        assertEquals("Indice", plan.rows.single().title)
        assertNull(JarvisReducer.fromState(Json.parseToJsonElement("""{"lines":[{"role":"assistant","text":"Ciao"}]}""")).lines.single().plan)
    }

    @Test
    fun vaiAnswersTheCardOnceAndButtonsNeedNoAi() = runTest {
        val api = FakePlans()
        val plans = PlansController { api }
        plans.confirm("p1")
        assertEquals("Piano nel calendario", plans.state.value.answered["p1"])
        plans.done("b")
        assertEquals("Fatto", plans.state.value.notice)
        plans.start(null)
        assertNull(plans.state.value.notice) // a proposal is shown as a card, not as a notice
        assertEquals(listOf("confirm p1", "done b", "start"), api.calls)
        plans.startProject("fisica")
        plans.pause()
        plans.resume()
        assertEquals(listOf("start fisica", "pause null", "resume null"), api.calls.drop(3))
        assertEquals("24:05", PlansController.clock(24 * 60 + 5))
    }
}
