package com.pcc.core

import com.pcc.core.jarvis.HeardRequest
import com.pcc.core.jarvis.HeardRequest.Attempt
import com.pcc.core.jarvis.HeardRequest.Outcome
import kotlin.test.Test
import kotlin.test.assertEquals

class HeardRequestTest {
    @Test fun `final results are sent`() {
        assertEquals(Outcome.Send("accendi la luce"), HeardRequest.resolve(Attempt(listOf(" accendi la luce ", "accendi luce"), null), retried = false))
    }

    @Test fun `a one word request cut short is taken from the partial text`() {
        for (error in listOf(null, HeardRequest.ERROR_NO_MATCH, HeardRequest.ERROR_SPEECH_TIMEOUT))
            assertEquals(Outcome.Send("luce"), HeardRequest.resolve(Attempt(emptyList(), error, partial = "luce", spoke = true, elapsedMs = 1_200), retried = false), "error $error")
        // Also when it's already the retry.
        assertEquals(Outcome.Send("sì"), HeardRequest.resolve(Attempt(emptyList(), HeardRequest.ERROR_NO_MATCH, partial = "sì", spoke = true), retried = true))
    }

    @Test fun `a partial text is not sent when the connection broke`() {
        val outcome = HeardRequest.resolve(Attempt(emptyList(), HeardRequest.ERROR_NETWORK, partial = "accendi la", spoke = true), retried = false)
        assertEquals(Outcome.Retry(fresh = true, notice = null), outcome)
    }

    @Test fun `a voice that was not understood gets one more listen`() {
        val heard = Attempt(emptyList(), HeardRequest.ERROR_NO_MATCH, spoke = true, elapsedMs = 2_000)
        assertEquals(Outcome.Retry(fresh = false, notice = HeardRequest.NOT_UNDERSTOOD), HeardRequest.resolve(heard, retried = false))
        assertEquals(Outcome.Stop(HeardRequest.NOT_UNDERSTOOD), HeardRequest.resolve(heard, retried = true))
    }

    @Test fun `a recognizer that fails at the start is restarted once`() {
        for (error in listOf(HeardRequest.ERROR_CLIENT, HeardRequest.ERROR_RECOGNIZER_BUSY, HeardRequest.ERROR_AUDIO))
            assertEquals(Outcome.Retry(fresh = true, notice = null), HeardRequest.resolve(Attempt(emptyList(), error, elapsedMs = 50), retried = false), "error $error")
        // An instant "no match" with no voice is the recognizer, not the user.
        assertEquals(Outcome.Retry(fresh = true, notice = null), HeardRequest.resolve(Attempt(emptyList(), HeardRequest.ERROR_NO_MATCH, elapsedMs = 300), retried = false))
        assertEquals(Outcome.Stop(null), HeardRequest.resolve(Attempt(emptyList(), HeardRequest.ERROR_CLIENT, elapsedMs = 50), retried = true))
    }

    @Test fun `silence ends the listening`() {
        assertEquals(Outcome.Stop(null), HeardRequest.resolve(Attempt(emptyList(), HeardRequest.ERROR_SPEECH_TIMEOUT, elapsedMs = 5_000), retried = false))
        assertEquals(Outcome.Stop(null), HeardRequest.resolve(Attempt(emptyList(), HeardRequest.ERROR_NO_MATCH, elapsedMs = 4_000), retried = false))
        assertEquals(Outcome.Stop(null), HeardRequest.resolve(Attempt(listOf("  "), null, partial = " ", elapsedMs = 4_000), retried = false))
    }

    @Test fun `no microphone permission and no network are told`() {
        assertEquals(Outcome.Stop(HeardRequest.NO_MIC), HeardRequest.resolve(Attempt(emptyList(), HeardRequest.ERROR_INSUFFICIENT_PERMISSIONS), retried = false))
        assertEquals(Outcome.Stop(HeardRequest.NO_SERVICE), HeardRequest.resolve(Attempt(emptyList(), HeardRequest.ERROR_SERVER), retried = true))
    }
}
