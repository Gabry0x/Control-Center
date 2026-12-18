package com.pcc.core

import com.pcc.core.agent.PairedPc
import com.pcc.core.agent.RemoteAccessStatus
import com.pcc.core.agent.rememberedRemoteHost
import com.pcc.core.model.ActionJson
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class RemoteAccessTest {
    private val pc = PairedPc("id", "PC", "192.168.1.20", 5287, "AB")

    @Test
    fun homeNetworkIsTriedFirstThenTailscale() {
        assertEquals(listOf("192.168.1.20"), pc.routes())
        val away = pc.copy(remoteHost = "100.99.1.2")
        assertEquals(listOf("192.168.1.20", "100.99.1.2"), away.routes())
        assertTrue(away.isAway("100.99.1.2"))
        assertFalse(away.isAway("192.168.1.20"))
        // Paired over Tailscale itself: one route, and it is not "away" from itself.
        assertEquals(listOf("100.99.1.2"), PairedPc("id", "PC", "100.99.1.2", remoteHost = "100.99.1.2").routes())
        assertEquals(listOf("192.168.1.20"), pc.copy(remoteHost = " ").routes())
    }

    @Test
    fun oldSavedPcsStillLoad() {
        val old = ActionJson.json.decodeFromString(PairedPc.serializer(), """{"agentId":"id","name":"PC","host":"192.168.1.20","port":5287}""")
        assertNull(old.remoteHost)
    }

    @Test
    fun awayAddressFollowsThePcSwitch() {
        val on = RemoteAccessStatus(enabled = true, tailscaleAddress = "100.99.1.2", tailscaleConnected = true)
        assertEquals("100.99.1.2", rememberedRemoteHost(pc, on))
        // Tailscale briefly down on the PC: keep the address we know.
        assertEquals("100.99.1.2", rememberedRemoteHost(pc.copy(remoteHost = "100.99.1.2"), RemoteAccessStatus(enabled = true)))
        // Switched off on the PC: forget it, the PC would refuse that route anyway.
        assertNull(rememberedRemoteHost(pc.copy(remoteHost = "100.99.1.2"), RemoteAccessStatus(enabled = false, tailscaleAddress = "100.99.1.2")))
        val parsed = ActionJson.json.decodeFromString(RemoteAccessStatus.serializer(), """{"enabled":true,"tailscaleAddress":"100.99.1.2","tailscaleConnected":true}""")
        assertEquals(on, parsed)
    }
}
