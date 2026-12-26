package com.pcc.core

import com.pcc.core.jarvis.JarvisPhase
import com.pcc.core.jarvis.JarvisReducer
import com.pcc.core.jarvis.JarvisUi
import kotlinx.serialization.json.Json
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull
import kotlin.test.assertTrue

class JarvisUiTest {
    private fun j(s: String) = Json.parseToJsonElement(s)

    @Test fun `state snapshot is read`() {
        val ui = JarvisReducer.fromState(j("""{"state":"standby","enabled":true,"configured":false,"model":"gemini-flash-latest",
            "lines":[{"role":"user","text":"apri chrome"},{"role":"assistant","text":"Ho aperto Chrome."}],
            "pendingConfirmations":[{"id":"A1","title":"shutdown_pc","message":"'Shut down PC' requires confirmation","risk":"critical"}]}"""))
        assertEquals(JarvisPhase.STANDBY, ui.phase)
        assertEquals("Ho aperto Chrome.", ui.lastAssistant!!.text)
        assertEquals("apri chrome", ui.lastUser!!.text)
        assertEquals("A1", ui.confirmations.single().id)
        assertTrue(ui.loaded && !ui.configured)
        assertEquals("gemini-flash-latest", ui.model)
    }

    @Test fun `an answer says which model wrote it and how many tokens it cost`() {
        var ui = JarvisReducer.fromState(j("""{"lines":[{"role":"assistant","text":"Sereno.","usage":{"model":"gemini-2.5-flash","tokens":3412}}]}"""))
        assertEquals("gemini-2.5-flash · 3.412 token", ui.lines.single().usage!!.label)
        ui = JarvisReducer.apply(ui, "line", j("""{"role":"assistant","text":"Ecco.","usage":{"model":"llama","backup":true}}"""))
        assertEquals("llama (riserva)", ui.lines.last().usage!!.label)
        ui = JarvisReducer.apply(ui, "line", j("""{"role":"assistant","text":"Fatto.","usage":{"local":true}}"""))
        assertEquals("comando sul PC · 0 token", ui.lines.last().usage!!.label)
        ui = JarvisReducer.apply(ui, "line", j("""{"role":"assistant","text":"Ho finito."}"""))
        assertNull(ui.lines.last().usage)
    }

    @Test fun `a request flows through the six states`() {
        var ui = JarvisUi(loaded = true)
        ui = JarvisReducer.apply(ui, "state", j("""{"state":"listening"}"""))
        assertEquals(JarvisPhase.LISTENING, ui.phase)
        ui = JarvisReducer.apply(ui, "line", j("""{"role":"user","text":"cerca oscilloscopi usb"}"""))
        ui = JarvisReducer.apply(ui, "state", j("""{"state":"thinking"}"""))
        ui = JarvisReducer.apply(ui, "state", j("""{"state":"executing","detail":"search_web"}"""))
        ui = JarvisReducer.apply(ui, "action", j("""{"tool":"search_web","status":"running"}"""))
        assertEquals("search_web", ui.action!!.tool)
        ui = JarvisReducer.apply(ui, "action", j("""{"tool":"search_web","status":"succeeded","message":"Opened"}"""))
        ui = JarvisReducer.apply(ui, "line", j("""{"role":"assistant","text":"Ho avviato la ricerca."}"""))
        ui = JarvisReducer.apply(ui, "state", j("""{"state":"speaking"}"""))
        assertEquals(JarvisPhase.SPEAKING, ui.phase)
        ui = JarvisReducer.apply(ui, "state", j("""{"state":"standby"}"""))
        assertNull(ui.action)
        assertEquals(2, ui.lines.size)
    }

    @Test fun `errors are kept until the next request and confirmations come and go`() {
        var ui = JarvisReducer.apply(JarvisUi(), "state", j("""{"state":"error","detail":"FreeLLMAPI unreachable"}"""))
        assertEquals("FreeLLMAPI unreachable", ui.error)
        ui = JarvisReducer.apply(ui, "state", j("""{"state":"thinking"}"""))
        assertNull(ui.error)

        ui = JarvisReducer.apply(ui, "confirm", j("""{"id":"X","title":"restart_pc","message":"Restart?","risk":"critical"}"""))
        assertEquals(1, ui.confirmations.size)
        ui = JarvisReducer.apply(ui, "confirm_resolved", j("""{"id":"X"}"""))
        assertTrue(ui.confirmations.isEmpty())
        ui = JarvisReducer.apply(ui, "cleared", null)
        assertTrue(ui.lines.isEmpty())
        assertEquals("Cerco sul web", JarvisReducer.describe("search_web"))
    }

    @Test
    fun `discount codes come with the answer as cards`() {
        val data = kotlinx.serialization.json.Json.parseToJsonElement(
            """{"role":"assistant","text":"Un codice.","deals":{"codes":[{"code":"FINTO30","discount":"30 €","conditions":["Spesa minima 90 €"],"expires":null,"source":"uno.example","reliability":"media"}],"offers":[]}}""",
        )
        val line = JarvisReducer.apply(JarvisUi(), "line", data).lines.single()
        val code = line.deals!!.codes.single()
        assertEquals("FINTO30", code.code)
        assertEquals(listOf("Spesa minima 90 €"), code.conditions)
        assertEquals(null, code.expires)
    }
}
