package com.pcc.core

import com.pcc.core.commands.CircuitEntry
import com.pcc.core.commands.CircuitList
import com.pcc.core.commands.CircuitName
import com.pcc.core.commands.CircuitStep
import com.pcc.core.commands.CircuitSteps
import com.pcc.core.commands.CircuitPage
import com.pcc.core.commands.CircuitsApi
import com.pcc.core.commands.CircuitsController
import kotlinx.coroutines.runBlocking
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull
import kotlin.test.assertTrue

class CircuitsTest {
    private val api = object : CircuitsApi {
        override suspend fun list(query: String) = CircuitList(listOf(CircuitEntry("a 1", "Semaforo", passed = 2, total = 3)).filter { it.name.contains(query, true) })
        override suspend fun rename(id: String, name: String) = CircuitName(id, name)
        override suspend fun steps(id: String) = CircuitSteps(listOf(CircuitStep("uno"), CircuitStep("due")))
        override suspend fun page(id: String) = CircuitPage(id, "Semaforo", "<p>ciao</p>")
    }

    @Test
    fun searchAndMountStepByStep() = runBlocking {
        val c = CircuitsController({ api })
        c.search("luce")
        assertTrue(c.state.value.items.isEmpty())
        c.search("sema")
        assertEquals("Semaforo", c.state.value.items.single().name)
        c.open("a 1")
        c.mount()
        assertEquals(2, c.state.value.steps?.size)
        c.step(-1)
        assertEquals(0, c.state.value.at)
        c.step(1)
        c.step(1)
        assertEquals(1, c.state.value.at)
        c.close()
        assertNull(c.state.value.steps)
    }

    @Test
    fun listThenPage() = runBlocking {
        val c = CircuitsController({ api })
        c.load()
        assertEquals("Simulazione: 2 risultati su 3", c.state.value.items.single().outcome)
        c.open("a 1")
        assertEquals("<p>ciao</p>", c.state.value.open?.html)
        c.close()
        assertNull(c.state.value.open)
    }

    @Test
    fun withoutPcItSaysSo() = runBlocking {
        val c = CircuitsController({ null })
        c.load()
        assertEquals(CircuitsController.NO_PC, c.state.value.error)
    }

    @Test
    fun `the drawing alone fits the screen`() {
        val page = CircuitPage("a", "A", "<html><h2>Schema</h2><svg viewBox=\"0 0 10 20\"><rect/></svg><ol></ol></html>")
        val schema = page.schema()!!
        assertTrue("<svg viewBox=\"0 0 10 20\"><rect/></svg></body>" in schema)
        assertTrue("<ol>" !in schema)
        assertNull(CircuitPage("a", "A", "<html></html>").schema())
    }
}
