package com.pcc.core

import com.pcc.core.push.PushCrypto
import com.pcc.core.push.PushPayload
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertFalse
import kotlin.test.assertTrue

/** Notifications from the PC: the phone decrypts what the agent encrypts (same vector as the agent's NotificationTests). */
class PushTest {
    private val key = ByteArray(32) { it.toByte() }
    private val shared = "ZGVmZ2hpamtsbW5vMzm1DxeNdKQcEDqFswsOmDDgKij/BYcewvOWaqvRyiXxhC+yJXO5KN+RF1uEYPDtWDPxhk0rM03avM2kjO6Hpir4umn0cRl37gKELXXvQ9wFGi4Ghemvp6vTDPVMJXhivkGiTlt9iE7OmBjWjpiNNmwzi6ny2T4z1w=="

    @Test
    fun decryptsWhatThePcSends() {
        val p = PushCrypto.decrypt(key, shared)
        assertEquals("reminder", p.kind)
        assertEquals("Chiamare Marco", p.body)
        assertEquals("reminder:ab12", p.tag)
    }

    @Test
    fun anotherKeyCannotReadIt() {
        assertFailsWith<Exception> { PushCrypto.decrypt(PushCrypto.newKey(), shared) }
        val payload = PushPayload("mail", "Email da Luca", "Contratto", "mail:t1", 1)
        assertEquals(payload, PushCrypto.decrypt(key, PushCrypto.encrypt(key, payload)))
    }

    @Test
    fun timesAreChecked() {
        assertTrue(PushCrypto.isTime("07:30"))
        assertTrue(PushCrypto.isTime("7:30"))
        assertFalse(PushCrypto.isTime("24:00"))
        assertFalse(PushCrypto.isTime("7.30"))
    }
}
