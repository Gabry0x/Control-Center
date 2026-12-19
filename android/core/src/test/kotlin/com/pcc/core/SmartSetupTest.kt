package com.pcc.core

import com.pcc.core.smarthome.DiscoveredSmartDevice
import com.pcc.core.smarthome.SmartDevice
import com.pcc.core.smarthome.SmartSetup
import com.pcc.core.smarthome.SmartSyncResult
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class SmartSetupTest {
    @Test
    fun candidatesGetUniqueNamesAndRequirements() {
        val found = listOf(
            DiscoveredSmartDevice("magichome", "192.168.1.31"),
            DiscoveredSmartDevice("magichome", "192.168.1.32"),
            DiscoveredSmartDevice("broadlink", "192.168.1.30", kind = "remote"),
            DiscoveredSmartDevice("tuya", "192.168.1.33", tuyaId = "abc", note = "serve la local key"),
            DiscoveredSmartDevice("tapo", "192.168.1.34", note = "serve l'account TP-Link"),
            DiscoveredSmartDevice("broadlink", "192.168.1.35", name = "Salotto", note = "bloccato"),
            DiscoveredSmartDevice("magichome", "192.168.1.20", name = "Luce divano", addedAs = "Luce divano"),
        )
        val list = SmartSetup.candidates(found, listOf("Luce Magic Home"))
        val names = list.associate { it.found.host to it.name }
        assertEquals("Luce Magic Home 2", names["192.168.1.31"])
        assertEquals("Luce Magic Home 3", names["192.168.1.32"])
        assertEquals("Telecomando Broadlink", names["192.168.1.30"])
        assertEquals("Luce divano", names["192.168.1.20"])
        assertEquals(SmartSetup.Missing.SMART_LIFE, list.first { it.found.provider == "tuya" }.missing)
        assertEquals(SmartSetup.Missing.TAPO, list.first { it.found.provider == "tapo" }.missing)
        assertEquals(SmartSetup.Missing.BROADLINK_UNLOCK, list.first { it.found.host == "192.168.1.35" }.missing)
        assertEquals(3, list.count { it.addable })
        assertTrue(list.take(3).all { it.addable }, "addable first")
        assertTrue(list.last().alreadyAdded, "already added last")
    }

    @Test
    fun inputForcesRemoteForBroadlinkAndTuyaVersion() {
        val c = SmartSetup.candidates(listOf(DiscoveredSmartDevice("broadlink", "10.0.0.2", kind = "light", devType = 0x5f36)), emptyList()).single()
        val i = SmartSetup.input(c)
        assertEquals("remote", i.kind); assertEquals(0x5f36, i.devType); assertNull(i.tuyaVersion)
        val t = SmartSetup.input(SmartSetup.candidates(listOf(DiscoveredSmartDevice("tuya", "10.0.0.3", tuyaId = "x", tuyaVersion = "3.1")), emptyList()).single())
        assertEquals("3.3", t.tuyaVersion)
    }

    @Test
    fun filterBySource() {
        val found = listOf(DiscoveredSmartDevice("magichome", "1.1.1.1"), DiscoveredSmartDevice("broadlink", "1.1.1.2"), DiscoveredSmartDevice("tuya", "1.1.1.3"))
        assertEquals(listOf("magichome"), SmartSetup.filter(found, SmartSetup.Source.SURPLIFE).map { it.provider })
        assertEquals(listOf("broadlink"), SmartSetup.filter(found, SmartSetup.Source.BROADLINK).map { it.provider })
        assertEquals(3, SmartSetup.filter(found, SmartSetup.Source.ALL).size)
    }

    @Test
    fun explainGivesCauseAndAction() {
        assertTrue("rete locale" in SmartSetup.explain("Il dispositivo non risponde"))
        assertFalse("stessa Wi-Fi" in SmartSetup.explain("Il dispositivo non risponde"))
        assertTrue("via internet" in SmartSetup.explain("Il dispositivo non risponde", "tuya"))
        assertTrue("interruttore" in SmartSetup.explain("Salotto è offline in Smart Life: spento?"))
        assertTrue("servizio online" in SmartSetup.explain("Smart Life: il cloud non risponde"))
        assertTrue("Aggiorna" in SmartSetup.explain("local key errata"))
        assertTrue("email e password" in SmartSetup.explain("TP-Link: password errata"))
        assertTrue("Blocca dispositivo" in SmartSetup.explain("bloccato: disattiva"))
        assertEquals("Qualcosa di specifico", SmartSetup.explain("Qualcosa di specifico"))
    }

    @Test
    fun roomsSortedWithNoRoomLast() {
        val d = listOf(SmartDevice("1", "A", "tapo"), SmartDevice("2", "B", "tapo", room = "Soggiorno"), SmartDevice("3", "C", "tapo", room = "Camera"))
        assertEquals(listOf("Camera", "Soggiorno", SmartSetup.NO_ROOM), SmartSetup.byRoom(d).map { it.first })
    }

    @Test
    fun stateLabels() {
        assertEquals("Manca la chiave" to true, SmartSetup.stateLabel(SmartDevice("1", "A", "tuya", state = com.pcc.core.smarthome.SmartDeviceState(online = false))))
        // Through the Smart Life cloud the local key is not needed.
        assertEquals("Pronto" to false, SmartSetup.stateLabel(SmartDevice("1", "A", "tuya", state = com.pcc.core.smarthome.SmartDeviceState(online = true))))
        assertNull(SmartSetup.stateLabel(SmartDevice("1", "A", "tapo")))
        assertFalse(SmartSetup.stateLabel(SmartDevice("1", "A", "tapo", state = com.pcc.core.smarthome.SmartDeviceState(online = true, on = false)))!!.second)
        assertEquals("Ho aggiunto 2 dispositivi", SmartSetup.resultTitle(SmartSyncResult(added = listOf("a", "b"))))
        assertEquals("Nessun dispositivo nuovo", SmartSetup.resultTitle(SmartSyncResult()))
    }
}
