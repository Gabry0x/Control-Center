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
}
