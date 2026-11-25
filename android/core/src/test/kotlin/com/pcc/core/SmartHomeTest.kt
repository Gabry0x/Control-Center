package com.pcc.core

import com.pcc.core.model.ActionJson
import com.pcc.core.smarthome.SmartHome
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull
import kotlin.test.assertTrue

class SmartHomeTest {
    // Same shape as the agent's smarthome.devices data.
    private val json = """
        [{"id":"tv","name":"TV","provider":"broadlink","kind":"remote","host":"192.168.1.23","mac":"11:22:33:44:55:66","devType":21003,
          "buttons":[{"name":"Accensione","signal":"ir"}],"state":{"online":true,"capabilities":["buttons"]}},
         {"id":"lampada","name":"Lampada","provider":"tuya","kind":"light","host":"192.168.1.21","room":"Salotto","tuyaId":"bf1","tuyaVersion":"3.3",
          "hasLocalKey":true,"state":{"online":true,"on":true,"brightness":40,"color":"#FF0000","mode":"color","capabilities":["power","brightness","color","color_temp"]}},
         {"id":"presa","name":"Presa PC","provider":"tapo","kind":"plug","host":"192.168.1.22","state":{"online":false,"error":"Il dispositivo non risponde"}}]
    """.trimIndent()

    @Test
    fun devices_parse_and_sort_lights_first() {
        val devices = SmartHome.sorted(SmartHome.parseDevices(ActionJson.json.parseToJsonElement(json)))
        assertEquals(listOf("lampada", "presa", "tv"), devices.map { it.id })
        val lamp = devices[0]
        assertTrue(lamp.hasLocalKey)
        assertTrue(lamp.state!!.can(SmartHome.COLOR))
        assertEquals(40, lamp.state!!.brightness)
        assertEquals("Il dispositivo non risponde", devices[1].state!!.error)
        assertEquals("Accensione", devices[2].buttons.single().name)
        assertEquals(emptyList(), SmartHome.parseDevices(null))
    }

    @Test
    fun colour_helpers_round_trip() {
        assertEquals("#FF0000", SmartHome.hueToHex(0f))
        assertEquals("#00FF00", SmartHome.hueToHex(120f))
        assertEquals(240f, SmartHome.hueOf("#0000FF"))
        assertNull(SmartHome.hueOf("#808080"))
        assertEquals(Triple(255, 128, 0), SmartHome.rgb("#ff8000"))
        assertNull(SmartHome.rgb("rosso"))
    }
}
