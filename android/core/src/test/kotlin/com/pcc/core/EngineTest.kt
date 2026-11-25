package com.pcc.core

import com.pcc.core.model.ActionDefinition
import com.pcc.core.model.ActionSource
import com.pcc.core.model.ActionStatus
import com.pcc.core.model.Actions
import com.pcc.core.model.jsonObjectOf
import com.pcc.core.security.AiMode
import com.pcc.core.security.AiPolicy
import kotlinx.coroutines.async
import kotlinx.coroutines.test.runTest
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class EngineTest {
    @Test fun `a widget starting together with the reload waits for it instead of failing`() = runTest {
        val agent = FakeAgent()
        val gate = kotlinx.coroutines.CompletableDeferred<Unit>()
        val remote = object : com.pcc.core.engine.RemoteExecutor {
            override suspend fun descriptors(): List<com.pcc.core.model.ActionTypeDescriptor> { gate.await(); return agent.types }
            override suspend fun execute(action: ActionDefinition, source: ActionSource, confirmationToken: String?) = agent.execute(action, source, confirmationToken)
        }
        val engine = com.pcc.core.engine.ActionEngine(remote, RecordingConfirmer(), clock = { 1_000 })
        val reload = async { engine.refreshRemote() }           // reload on connection…
        val widget = async { engine.execute(Actions.of("hardware.status", "Hardware")) } // …and a widget at the same moment
        kotlinx.coroutines.yield()
        gate.complete(Unit)
        assertTrue(reload.await().isSuccess)
        val r = widget.await()
        assertTrue(r.isSuccess, r.message)
        assertEquals(1, agent.executed.size)
    }

    @Test fun `action types are reloaded when the first load failed while the PC was unreachable`() = runTest {
        val agent = FakeAgent()
        var reachable = false
        val remote = object : com.pcc.core.engine.RemoteExecutor {
            override suspend fun descriptors() = if (reachable) agent.types else error("PC unreachable")
            override suspend fun execute(action: ActionDefinition, source: ActionSource, confirmationToken: String?) = agent.execute(action, source, confirmationToken)
        }
        var now = 0L
        val engine = com.pcc.core.engine.ActionEngine(remote, RecordingConfirmer(), clock = { now })
        assertTrue(engine.refreshRemote().isFailure)                 // app start: PC not reachable yet
        reachable = true
        now = 10_000
        val r = engine.execute(Actions.of("hardware.status", "Hardware"))
        assertTrue(r.isSuccess, r.message)                            // reloaded on demand instead of "not available"
        assertEquals(ActionStatus.INVALID, engine.execute(Actions.of("sonar.unknown", null)).status) // unknown stays unknown
    }

    @Test fun `button action runs on agent`() = runTest {
        val h = Harness(backgroundScope).init()
        val r = h.engine.execute(Actions.launch("discord"))
        assertTrue(r.isSuccess, r.message)
        assertEquals("application.launch", h.agent.executed.single().first.type)
    }

    @Test fun `invalid parameters never reach the agent`() = runTest {
        val h = Harness(backgroundScope).init()
        val r = h.engine.execute(Actions.of("audio.set_volume", null, "level" to 300))
        assertEquals(ActionStatus.INVALID, r.status)
        assertTrue(h.agent.executed.isEmpty())
        assertEquals(ActionStatus.INVALID, h.engine.execute(Actions.web("javascript:alert(1)")).status)
    }

    @Test fun `unknown action type is rejected`() = runTest {
        val h = Harness(backgroundScope).init()
        assertEquals(ActionStatus.INVALID, h.engine.execute(ActionDefinition(type = "shell.run")).status)
    }

    @Test fun `critical action asks the user once and passes the agent token`() = runTest {
        val h = Harness(backgroundScope).init()
        val r = h.engine.execute(Actions.of("system.shutdown"))
        assertTrue(r.isSuccess, r.message)
        assertEquals(1, h.confirmer.requests.size)
        assertEquals(1, h.agent.executed.size)
    }

    @Test fun `declined confirmation cancels`() = runTest {
        val h = Harness(backgroundScope).init()
        h.confirmer.answer = false
        assertEquals(ActionStatus.DENIED, h.engine.execute(Actions.of("system.shutdown")).status)
        assertTrue(h.agent.executed.isEmpty())
    }

    @Test fun `gaming mode sequence runs steps in order and mixes local and remote steps`() = runTest {
        val h = Harness(backgroundScope).init()
        val seq = Actions.sequence("Gaming Mode", listOf(
            Actions.of("audio.set_volume", null, "level" to 40), Actions.launch("discord"), Actions.of("action.delay", null, "ms" to 1),
            Actions.launch("steam"), Actions.launch("spotify"),
        ))
        val r = h.engine.execute(seq)
        assertTrue(r.isSuccess, r.message)
        assertEquals(listOf("audio.set_volume", "application.launch", "application.launch", "application.launch"), h.agent.executed.map { it.first.type })
        assertEquals(5, r.steps!!.size)
    }

    @Test fun `sequence containing shutdown is confirmed once up front`() = runTest {
        val h = Harness(backgroundScope).init()
        val r = h.engine.execute(Actions.sequence("Bye", listOf(Actions.launch("discord"), Actions.of("system.shutdown"))))
        assertTrue(r.isSuccess, r.message)
        assertEquals(1, h.confirmer.requests.size)
    }

    @Test fun `ai policy modes`() = runTest {
        val h = Harness(backgroundScope).init()
        h.engine.policy = AiPolicy(AiMode.ANALYZE_ONLY)
        assertEquals(ActionStatus.DENIED, h.engine.execute(Actions.launch("discord"), ActionSource.AI).status)
        assertTrue(h.engine.execute(Actions.of("hardware.status"), ActionSource.AI).isSuccess)

        h.engine.policy = AiPolicy(AiMode.ASSISTED)
        h.engine.execute(Actions.launch("discord"), ActionSource.AI)
        assertEquals(1, h.confirmer.requests.size) // assisted: every change is confirmed

        h.engine.policy = AiPolicy(AiMode.AUTONOMOUS, allowedCategories = setOf("applications"))
        assertTrue(h.engine.execute(Actions.launch("discord"), ActionSource.AI).isSuccess)
        assertEquals(1, h.confirmer.requests.size) // safe action, no new confirmation
        assertEquals(ActionStatus.DENIED, h.engine.execute(Actions.of("audio.set_volume", null, "level" to 3), ActionSource.AI).status)
    }

    @Test fun `ai cannot use actions without a tool name`() = runTest {
        val h = Harness(backgroundScope).init()
        h.engine.policy = AiPolicy(AiMode.AUTONOMOUS)
        assertEquals(ActionStatus.DENIED, h.engine.execute(Actions.of("ai.prompt", null, "prompt" to "x"), ActionSource.AI).status)
    }

    @Test fun `macro run expands saved macro`() = runTest {
        val h = Harness(backgroundScope).init()
        h.engine.execute(Actions.of("macro.create", null, "name" to "University Mode", "steps" to listOf(Actions.launch("chrome"), Actions.launch("matlab"), Actions.of("audio.set_volume", null, "level" to 35))))
        val r = h.engine.execute(Actions.of("macro.run", null, "macro" to "university mode"))
        assertTrue(r.isSuccess, r.message)
        assertEquals(3, h.agent.executed.size)
    }

    @Test fun `actions are logged`() = runTest {
        val h = Harness(backgroundScope).init()
        h.engine.execute(Actions.launch("discord"), ActionSource.AI)
        assertEquals(ActionSource.AI, h.log.entries.value.first().source)
    }

    @Test fun `depth is limited`() = runTest {
        val h = Harness(backgroundScope).init()
        var a = Actions.launch("x")
        repeat(12) { a = Actions.sequence("s$it", listOf(a)) }
        assertTrue(!h.engine.execute(a).isSuccess)
        assertTrue(h.agent.executed.isEmpty())
    }

    @Test fun `parameters helper`() {
        assertEquals("{\"a\":1}", jsonObjectOf("a" to 1, "b" to null).toString())
    }
}
