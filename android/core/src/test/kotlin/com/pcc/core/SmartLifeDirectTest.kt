package com.pcc.core

import com.pcc.core.net.HttpRequest
import com.pcc.core.net.HttpResponse
import com.pcc.core.net.HttpTransport
import com.pcc.core.smarthome.SmartHome
import com.pcc.core.smarthome.SmartLifeDirect
import com.pcc.core.smarthome.SmartLifeException
import com.pcc.core.smarthome.SmartLifeLights
import com.pcc.core.smarthome.SmartLifeThing
import com.pcc.core.smarthome.SmartLifeTokenStore
import com.pcc.core.smarthome.SmartLifeTokens
import kotlinx.coroutines.test.runTest
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import java.net.URLDecoder
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertFalse
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue

class SmartLifeDirectTest {
    private class MemStore(var t: SmartLifeTokens?) : SmartLifeTokenStore {
        override fun load() = t
        override fun save(tokens: SmartLifeTokens?) { t = tokens }
    }

    /** Simulated Smart Life cloud: decrypts queries/bodies with the request's key and answers encrypted, like the real one. */
    private class FakeCloud(val store: MemStore) : HttpTransport {
        val calls = mutableListOf<Pair<String, String?>>() // path, decrypted body
        var lightOnline = true
        override suspend fun send(request: HttpRequest): HttpResponse {
            val url = request.url
            if (url.startsWith(SmartLifeDirect.QR_BASE)) return when {
                request.method == "POST" -> HttpResponse(200, """{"success":true,"result":{"qrcode":"QRTOKEN"}}""")
                else -> HttpResponse(200, """{"success":true,"t":1000,"result":{"access_token":"A","refresh_token":"R","expire_time":7200,"uid":"u","endpoint":"https://apigw.tuyaeu.com"}}""")
            }
            val rid = request.headers.getValue("X-requestId")
            val refresh = store.t!!.refresh
            val secret = SmartLifeDirect.requestSecret(rid, SmartLifeDirect.hashKey(rid, refresh))
            val path = url.removePrefix(store.t!!.endpoint).substringBefore('?')
            val body = request.body?.let { SmartLifeDirect.decrypt(Json.parseToJsonElement(it).jsonObject["encdata"]!!.jsonPrimitive.content, secret) }
            val expectedSign = SmartLifeDirect.sign(SmartLifeDirect.hashKey(rid, refresh), request.headers,
                url.substringAfter("encdata=", "").let { if (it.isEmpty()) "" else URLDecoder.decode(it, "UTF-8") },
                request.body?.let { Json.parseToJsonElement(it).jsonObject["encdata"]!!.jsonPrimitive.content } ?: "")
            check(request.headers["X-sign"] == expectedSign) { "bad signature" }
            calls += path to body
            val result = when {
                path.startsWith("/v1.0/m/token/") -> """{"accessToken":"A2","refreshToken":"R2","expireTime":7200,"uid":"u"}"""
                path == "/v1.0/m/life/users/homes" -> """[{"ownerId":"h1","name":"Casa"}]"""
                path == "/v1.0/m/life/ha/home/devices" -> """[
                    {"id":"lamp1","name":"Salotto","category":"dj","online":$lightOnline,"status":[
                        {"code":"switch_led","value":true},{"code":"work_mode","value":"white"},
                        {"code":"bright_value_v2","value":1000},{"code":"temp_value_v2","value":0},
                        {"code":"colour_data_v2","value":"{\"h\":0,\"s\":1000,\"v\":1000}"}]},
                    {"id":"plug1","name":"Presa TV","category":"cz","status":[{"code":"switch_1","value":false}]},
                    {"id":"therm","name":"Termostato","category":"wk","status":[{"code":"temp_current","value":215}]}]"""
                path.endsWith("/specifications") -> """{"functions":[]}"""
                path.endsWith("/commands") -> "true"
                else -> error("unexpected $path")
            }
            return HttpResponse(200, """{"success":true,"result":"${SmartLifeDirect.encrypt(result, secret)}"}""")
        }
    }

    private fun linked(expires: Long = Long.MAX_VALUE) = MemStore(SmartLifeTokens("A", "R", expires, "u", "https://apigw.tuyaeu.com"))

    @Test fun `encryption round-trips and the key comes from the request id`() {
        val secret = SmartLifeDirect.requestSecret("rid", SmartLifeDirect.hashKey("rid", "refresh"))
        assertEquals(16, secret.length)
        val enc = SmartLifeDirect.encrypt("""{"homeId":"1"}""", secret, nonce = "ABCDEFGHIJKL")
        assertEquals("""{"homeId":"1"}""", SmartLifeDirect.decrypt(enc, secret))
    }

    @Test fun `QR login saves tokens on the phone`() = runTest {
        val store = MemStore(null)
        val sl = SmartLifeDirect(FakeCloud(store), store)
        assertFalse(sl.linked)
        assertEquals("tuyaSmart--qrLogin?token=QRTOKEN", sl.startLogin("abc123"))
        assertTrue(sl.pollLogin())
        assertTrue(sl.linked)
        assertEquals("A", store.t!!.access)
        assertFailsWith<SmartLifeException> { sl.startLogin("a b") }
    }

    @Test fun `devices come from the account with state, without the PC`() = runTest {
        val store = linked()
        val list = SmartLifeDirect(FakeCloud(store), store).devices()
        assertEquals(listOf("Salotto", "Presa TV"), list.map { it.name }) // the thermostat has no switch
        val lamp = list[0]
        assertEquals("sl:lamp1", lamp.id); assertEquals(SmartHome.LIGHT, lamp.kind)
        val s = lamp.state!!
        assertTrue(s.online); assertEquals(true, s.on); assertEquals(100, s.brightness); assertEquals(2700, s.colorTemp); assertEquals("white", s.mode)
        assertTrue(s.can(SmartHome.COLOR) && s.can(SmartHome.BRIGHTNESS) && s.can(SmartHome.COLOR_TEMP))
        assertEquals(SmartHome.PLUG, list[1].kind); assertEquals(false, list[1].state!!.on)
        assertFalse(list[1].state!!.can(SmartHome.BRIGHTNESS))
    }

    @Test fun `commands go through the cloud with Tuya codes`() = runTest {
        val store = linked()
        val cloud = FakeCloud(store)
        val sl = SmartLifeDirect(cloud, store)
        sl.setPower("plug1", true)
        assertEquals("""{"commands":[{"code":"switch_1","value":true}]}""", cloud.calls.last().second)
        sl.setBrightness("lamp1", 1)
        assertTrue(""""code":"bright_value_v2","value":10""" in cloud.calls.last().second!!)
        sl.setColor("lamp1", "#00FF00")
        val body = cloud.calls.last().second!!
        assertTrue(""""work_mode","value":"colour"""" in body)
        assertTrue("""\"h\":120,\"s\":1000,\"v\":1000""" in body, body)
        sl.setColor("lamp1", "#00FF00", level = 1) // colour and brightness in one command
        assertTrue("""\"h\":120,\"s\":1000,\"v\":10""" + "}" in cloud.calls.last().second!!, cloud.calls.last().second)
        sl.setColorTemp("lamp1", 6500)
        assertTrue(""""temp_value_v2","value":1000""" in cloud.calls.last().second!!)
    }

    @Test fun `offline devices say why instead of a generic no answer`() = runTest {
        val store = linked()
        val cloud = FakeCloud(store).apply { lightOnline = false }
        val sl = SmartLifeDirect(cloud, store)
        assertEquals("Offline in Smart Life", sl.devices()[0].state!!.error)
        val e = assertFailsWith<SmartLifeException> { sl.setPower("lamp1", true) }
        assertTrue("interruttore" in e.message!!)
    }

    @Test fun `expired access token is refreshed and saved`() = runTest {
        val store = linked(expires = 0)
        val cloud = FakeCloud(store)
        SmartLifeDirect(cloud, store, now = { 10_000 }).things()
        assertEquals("/v1.0/m/token/R", cloud.calls.first().first)
        assertEquals("R2", store.t!!.refresh)
        assertEquals("https://apigw.tuyaeu.com", store.t!!.endpoint)
    }

    @Test fun `colour mode brightness comes from the colour value`() {
        val t = SmartLifeThing("x", "Led", "dj", null, true, "h", Json.parseToJsonElement(
            """{"switch_led":true,"work_mode":"colour","colour_data_v2":"{\"h\":240,\"s\":1000,\"v\":500}"}""").jsonObject)
        val d = assertNotNull(SmartLifeLights.toDevice(t, JsonObject(emptyMap())))
        assertEquals("#0000FF", d.state!!.color); assertEquals("color", d.state!!.mode); assertEquals(50, d.state!!.brightness)
        assertNull(SmartLifeLights.toDevice(t.copy(status = JsonObject(emptyMap())), JsonObject(emptyMap())))
    }

    @Test fun `PC devices take the cloud state and cloud-only devices are added`() {
        val pc = listOf(
            com.pcc.core.smarthome.SmartDevice("salotto", "Luce salotto", "tuya", tuyaId = "lamp1", room = "Salotto",
                state = com.pcc.core.smarthome.SmartDeviceState(online = false, error = "Il dispositivo non risponde")),
            com.pcc.core.smarthome.SmartDevice("tv", "Telecomando", "broadlink", kind = SmartHome.REMOTE),
        )
        val cloud = listOf(
            com.pcc.core.smarthome.SmartDevice("sl:lamp1", "Salotto", "tuya", tuyaId = "lamp1", state = com.pcc.core.smarthome.SmartDeviceState(online = true, on = true)),
            com.pcc.core.smarthome.SmartDevice("sl:plug1", "Presa", "tuya", kind = SmartHome.PLUG, tuyaId = "plug1", state = com.pcc.core.smarthome.SmartDeviceState(online = true)),
        )
        val merged = SmartHome.merge(pc, cloud)!!
        assertEquals(listOf("Luce salotto", "Presa", "Telecomando"), merged.map { it.name })
        assertTrue(merged[0].state!!.online); assertEquals("Salotto", merged[0].room)
        assertEquals("lamp1", SmartHome.cloudId(merged[0], cloud))
        assertNull(SmartHome.cloudId(merged[2], cloud))
        assertNull(SmartHome.cloudId(merged[0], null))
        assertEquals(2, SmartHome.merge(null, cloud)!!.size)
        assertNull(SmartHome.merge(null, null))
    }
}
