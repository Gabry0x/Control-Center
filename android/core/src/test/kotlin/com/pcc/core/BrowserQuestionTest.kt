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
}
