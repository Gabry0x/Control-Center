package com.pcc.core

import com.pcc.core.jarvis.AuroraSpeech
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class AuroraSpeechTest {
    private val s = AuroraSpeech(1, "Ho acceso la luce della scrivania.")

    @Test fun `word progress reveals the text up to the current word`() {
        val a = s.at(3, 9)
        assertEquals("Ho acceso", a.text.take(a.revealed))
        assertEquals("acceso", a.text.substring(a.wordStart, a.wordEnd))
    }

    @Test fun `progress never goes backwards and stays inside the text`() {
        val a = s.at(12, 16).at(3, 9)
        assertEquals(16, a.revealed)
        assertEquals(s.text.length, s.at(10, 999).revealed)
    }

    @Test fun `end and interruption`() {
        val done = s.at(3, 9).complete()
        assertTrue(done.finished)
        assertEquals(s.text.length, done.revealed)
        val stopped = s.at(3, 9).stopped()
        assertEquals(9, stopped.revealed)
        assertTrue(stopped.finished)
    }
}
