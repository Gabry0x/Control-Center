package com.pcc.core

import com.pcc.core.jarvis.Conversation
import com.pcc.core.jarvis.WakePhrase
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class ConversationTest {
    @Test fun `the name is enough when an order or a question follows`() {
        assertEquals("accendi la luce", WakePhrase.match("Aurora, accendi la luce")?.request)
        assertEquals("che ore sono?", WakePhrase.match("ehi Aurora che ore sono?")?.request)
        assertEquals("domani che impegni ho", WakePhrase.match("Aurora domani che impegni ho")?.request)
        assertEquals("", WakePhrase.match("Aurora")?.request)
        assertNull(WakePhrase.match("Aurora boreale in Norvegia"))
        assertNull(WakePhrase.match("ieri Aurora ha chiamato"))
        assertNull(WakePhrase.match("l'aurora che spettacolo"))
    }

    @Test fun `basta and thanks close the conversation`() {
        for (s in listOf("basta", "Aurora basta", "grazie", "ok grazie", "stop", "no grazie")) assertTrue(Conversation.closes(s), s)
        assertFalse(Conversation.closes("basta una luce in cucina"))
        assertFalse(Conversation.closes("no grazie", answeringQuestion = true))
        assertTrue(Conversation.closes("basta", answeringQuestion = true))
    }

    @Test fun `talk between people is not for Aurora`() {
        for (s in listOf("e domani?", "accendi la luce del bagno per favore", "che tempo fa domani a Roma", "mi dici che ore sono adesso", "in cucina"))
            assertTrue(Conversation.directedAtAurora(s), s)
        assertFalse(Conversation.directedAtAurora("secondo me Marco non viene stasera alla cena"))
        assertFalse(Conversation.directedAtAurora("ho detto a tua sorella di passare più tardi"))
    }

    @Test fun `her own voice is thrown away`() {
        val said = "Domani hai lezione alle nove e il dentista alle quindici."
        assertTrue(Conversation.isEcho("e il dentista alle quindici", said))
        assertTrue(Conversation.isEcho("hai lezione alle 9", said))
        assertTrue(Conversation.isEcho("quindici", said))
        assertFalse(Conversation.isEcho("sposta il dentista a venerdì", said))
        assertFalse(Conversation.isEcho("e nel pomeriggio?", said))
    }

    @Test fun `only an echo at the start of the listen is thrown away`() {
        val asked = "Accendo la luce in cucina o in salotto?"
        assertNull(Conversation.withoutEcho("in salotto", asked, 200))
        assertEquals("in salotto", Conversation.withoutEcho("in salotto", asked, 2_500))
        assertNull(Conversation.withoutEcho("alle quindici", "Il dentista è alle 15:00.", -1))
        assertEquals("e domani", Conversation.withoutEcho("in salotto e domani", "La luce è accesa in salotto.", 100))
        assertEquals("spegni tutto", Conversation.withoutEcho("spegni tutto", asked, 100))
    }

    @Test fun `basta or the name stop her, unless she is saying them`() {
        assertEquals(Conversation.Interrupt.STOP, Conversation.interrupt("il dentista basta", "il dentista alle quindici"))
        assertEquals(Conversation.Interrupt.NAME, Conversation.interrupt("aurora", "il dentista alle quindici"))
        assertEquals(Conversation.Interrupt.NONE, Conversation.interrupt("sono aurora", "Ciao, sono Aurora."))
        assertEquals(Conversation.Interrupt.NONE, Conversation.interrupt("basta", "Stasera c'è la pasta."))
        assertEquals(Conversation.Interrupt.STOP, Conversation.interrupt("basta", "Domani piove."))
        assertEquals(Conversation.Interrupt.NONE, Conversation.interrupt("il dentista", "il dentista alle quindici"))
    }
}
