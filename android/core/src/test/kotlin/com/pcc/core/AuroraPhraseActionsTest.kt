package com.pcc.core

import com.pcc.core.jarvis.AuroraPhrase
import com.pcc.core.jarvis.AuroraPhraseActions
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull

class AuroraPhraseActionsTest {
    private val night = AuroraPhrase("n", listOf("buonanotte"), AuroraPhraseActions.SHUTDOWN, delaySeconds = 30)

    @Test fun `a valid phrase has no problem and a short summary`() {
        assertNull(AuroraPhraseActions.problem(night, emptyList()))
        assertEquals("Spegni il PC tra 30 s", AuroraPhraseActions.summary(night))
    }

    @Test fun `what the PC would refuse is said before sending`() {
        assertEquals("Scrivi la frase (oltre al nome Aurora)", AuroraPhraseActions.problem(night.copy(phrases = listOf("Aurora")), emptyList()))
        assertEquals("Questa frase c'è già", AuroraPhraseActions.problem(night.copy(id = "altra", phrases = listOf("Buonanotte Aurora")), listOf(night)))
        assertEquals("Scegli la macro", AuroraPhraseActions.problem(night.copy(action = AuroraPhraseActions.MACRO), emptyList()))
        assertEquals("Scrivi cosa deve rispondere", AuroraPhraseActions.problem(night.copy(action = AuroraPhraseActions.SAY), emptyList()))
    }
}
