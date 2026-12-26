package com.pcc.core

import com.pcc.core.jarvis.JarvisReducer
import com.pcc.core.jarvis.JarvisUi
import kotlinx.serialization.json.Json
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class BrowserQuestionTest {
    @Test
    fun readsSiteFieldsAndVoice() {
        val data = Json.parseToJsonElement(
            """{"id":"1","title":"Invio dal browser","message":"Confermi?","risk":"sensitive","voice":true,"site":"esempio.it",
               "yes":"Invia","no":"Ferma","fields":[{"label":"Nome","value":"Mario Rossi"}]}""",
        )
        val c = JarvisReducer.apply(JarvisUi(), "confirm", data).confirmations.single()
        assertTrue(c.voice)
        assertEquals("esempio.it", c.site)
        assertEquals(listOf("Nome" to "Mario Rossi"), c.fields)
        assertEquals("Invia", c.yes)
    }

    @Test
    fun readsProgressAndTheEnd() {
        fun browse(json: String) = JarvisReducer.browse(Json.parseToJsonElement(json))
        val running = browse("""{"site":"esempio.it","steps":["Ha aperto esempio.it"],"now":"Sta leggendo la pagina","step":2,"max":15,"running":true}""")!!
        assertEquals(listOf("Ha aperto esempio.it"), running.steps)
        assertEquals(2, running.step)
        assertEquals("Ho finito.", browse("""{"running":false,"done":true,"answer":"Ho finito."}""")!!.answer)
        // Stopped with no answer: nothing to show.
        assertEquals(null, browse("""{"running":false,"answer":null}"""))
    }
}
