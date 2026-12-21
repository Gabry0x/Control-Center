package com.pcc.core

import com.pcc.core.jarvis.WakePhrase
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class WakePhraseTest {
    @Test fun `the wake phrase is heard in its usual forms`() {
        for (s in listOf("Aurora svegliati", "aurora, svegliati!", "Aurora sveglia", "ehi Aurora svegliati", "svegliati Aurora", "L'Aurora svegliati", "Aurora, dai, svegliati"))
            assertEquals("", WakePhrase.match(s)?.request, s)
    }

    @Test fun `what follows the wake phrase is the request`() {
        assertEquals("accendi la luce", WakePhrase.match("Aurora svegliati, accendi la luce")!!.request)
        assertEquals("che ore sono?", WakePhrase.match("aurora sveglia che ore sono?")!!.request)
    }

    @Test fun `the briefing phrases wake Aurora with the name alone`() {
        assertEquals("buongiorno", WakePhrase.match("Aurora buongiorno")?.request)
        assertEquals("che abbiamo oggi?", WakePhrase.match("Aurora, che abbiamo oggi?")?.request)
        assertEquals("cosa ho oggi", WakePhrase.match("ehi aurora cosa ho oggi")?.request)
        assertEquals("buongiorno", WakePhrase.match("buongiorno Aurora")?.request)
        assertEquals("sono a casa", WakePhrase.match("sono a casa, Aurora")?.request)
        assertEquals("com'è la mia giornata", WakePhrase.match("Aurora com'è la mia giornata")?.request)
        assertNull(WakePhrase.match("buongiorno a tutti"))
        assertNull(WakePhrase.match("Aurora mi ha detto buongiorno stamattina"))
    }

    @Test fun `other speech does not wake Aurora`() {
        assertNull(WakePhrase.match("domani mi sveglio presto"))
        assertNull(WakePhrase.match("che bella aurora stamattina"))
        assertNull(WakePhrase.match(""))
        assertNull(WakePhrase.match("Aurora è il nome di una stella, domani poi mi svegli"))
    }

    @Test fun `any recognizer alternative can carry the phrase`() {
        assertEquals("", WakePhrase.matchAny(listOf("a ora svegliati", "aurora svegliati"))?.request)
        assertNull(WakePhrase.matchAny(listOf("ancora sveglia", "a ora sveglia")))
    }

    @Test fun `a question in the answer means Aurora waits for a reply`() {
        assertTrue(WakePhrase.asksQuestion("Vuoi che la spenga?"))
        assertTrue(WakePhrase.asksQuestion("Quale file intendi? "))
        assertTrue(WakePhrase.asksQuestion("Ho trovato due PDF. Quale apro?\""))
        assertFalse(WakePhrase.asksQuestion("Ho acceso la luce."))
        assertFalse(WakePhrase.asksQuestion("Ti chiedi perché? Perché è tardi."))
        assertFalse(WakePhrase.asksQuestion(""))
    }

    @Test fun `the user's own phrases wake Aurora with the name before or after`() {
        val custom = setOf(WakePhrase.key("buonanotte"), WakePhrase.key("serata film, Aurora"))
        assertEquals(setOf("buonanotte", "serata film"), custom)
        assertEquals("buonanotte", WakePhrase.match("buonanotte Aurora", custom)?.request)
        assertEquals("buonanotte", WakePhrase.match("Aurora, buonanotte", custom)?.request)
        assertEquals("serata film", WakePhrase.match("ehi Aurora serata film", custom)?.request)
        assertNull(WakePhrase.match("buonanotte a tutti Aurora", custom))
        assertNull(WakePhrase.match("Aurora buonanotte a tutti", custom))
        assertNull(WakePhrase.match("buonanotte", custom)) // without the name the phone keeps waiting
        assertNull(WakePhrase.match("Aurora buonanotte")) // not one of the user's phrases
    }
}
