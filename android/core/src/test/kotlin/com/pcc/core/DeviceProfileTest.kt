package com.pcc.core

import com.pcc.core.agent.AgentClient
import com.pcc.core.net.HttpRequest
import com.pcc.core.net.HttpResponse
import com.pcc.core.net.HttpTransport
import com.pcc.core.transfer.DeviceProfile
import kotlinx.coroutines.test.runTest
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNotEquals
import kotlin.test.assertNull
import kotlin.test.assertTrue

class DeviceProfileTest {
    private val tablet = JsonObject(mapOf(
        "theme" to JsonPrimitive("DARK"),
        "accent" to JsonPrimitive("#8555F2"),
        "pcs" to kotlinx.serialization.json.JsonArray(listOf(JsonObject(mapOf("agentId" to JsonPrimitive("pc1"))))),
        "activePcId" to JsonPrimitive("pc1"),
        "location" to JsonObject(mapOf("lat" to JsonPrimitive(45.1))),
        "spotifyClientId" to JsonPrimitive("abc"),
    ))

    @Test
    fun deviceOnlySettingsNeverTravelAndAreKeptOnTheNewDevice() {
        val sent = DeviceProfile.portable(tablet)
        assertFalse("pcs" in sent || "activePcId" in sent || "location" in sent)
        assertEquals("abc", sent["spotifyClientId"]!!.jsonPrimitive.content)

        val phone = JsonObject(mapOf("theme" to JsonPrimitive("LIGHT"), "activePcId" to JsonPrimitive("pc1"),
            "pcs" to kotlinx.serialization.json.JsonArray(listOf(JsonObject(mapOf("agentId" to JsonPrimitive("pc1"), "name" to JsonPrimitive("Casa")))))))
        // Even a profile that (wrongly) carries pcs cannot replace the new device's own pairing.
        val merged = DeviceProfile.mergeSettings(phone, tablet)
        assertEquals("DARK", merged["theme"]!!.jsonPrimitive.content)
        assertEquals("Casa", merged["pcs"]!!.jsonArray[0].jsonObject["name"]!!.jsonPrimitive.content)
        assertNull(merged["location"])
    }

    @Test
    fun onlyAppAiKeysAreShared_neverPairingTokensOrSpotifyLogins() {
        val p = DeviceProfile.clean(DeviceProfile(
            settings = tablet,
            secrets = mapOf("ai_key_GEMINI" to "k1", "agent_token_pc1" to "t", "spotify_refresh" to "r", "ai_key_OPENAI" to ""),
            prefs = mapOf("cloud_voice" to "elsa", "speak_replies" to "true", "asked_mic" to "true"),
        ))
        assertEquals(mapOf("ai_key_GEMINI" to "k1"), p.secrets)
        assertEquals(setOf("cloud_voice", "speak_replies"), p.prefs.keys)
        assertFalse("pcs" in p.settings)
    }

    @Test
    fun fingerprintChangesOnlyWhenWhatTravelsChanges() {
        val a = DeviceProfile(settings = tablet, secrets = mapOf("ai_key_GEMINI" to "k1"))
        assertEquals(DeviceProfile.fingerprint(a), DeviceProfile.fingerprint(a.copy(settings = JsonObject(tablet + ("location" to JsonPrimitive("x"))))))
        assertNotEquals(DeviceProfile.fingerprint(a), DeviceProfile.fingerprint(a.copy(secrets = mapOf("ai_key_GEMINI" to "k2"))))
        assertFalse(DeviceProfile.fingerprint(a).contains("k1"))
    }

    private class Recorder(val respond: (HttpRequest) -> HttpResponse) : HttpTransport {
        val requests = mutableListOf<HttpRequest>()
        override suspend fun send(request: HttpRequest) = respond(request).also { requests += request }
    }

    @Test
    fun clientTalksToTheAgentWithItsTokenAndTreatsMissingProfilesAsNone() = runTest {
        val http = Recorder { r ->
            when {
                r.url.endsWith("/pair/invite") -> HttpResponse(200, """{"uri":"pcc://pair?host=1&port=5287&code=123456","code":"123456","expiresInMinutes":10}""")
                r.url.endsWith("/profile/latest") -> HttpResponse(200, """{"deviceName":"Tablet","updatedAt":"2026-12-18T10:00:00Z","profile":{"format":1,"settings":{"theme":"DARK"},"secrets":{"ai_key_GEMINI":"k"}}}""")
                else -> HttpResponse(200, """{"deviceId":"x"}""")
            }
        }
        val client = AgentClient(http, "https://pc:5287") { "tok" }
        assertEquals("123456", client.pairInvite().code)
        val shared = client.latestProfile()!!
        assertEquals("Tablet", shared.deviceName)
        assertEquals("k", shared.profile.secrets["ai_key_GEMINI"])
        client.uploadProfile(DeviceProfile(settings = DeviceProfile.portable(tablet)))
        assertTrue(http.requests.all { it.headers["Authorization"] == "Bearer tok" })
        val put = http.requests.last()
        assertEquals("PUT", put.method)
        assertFalse(put.body!!.contains("activePcId"))

        val none = AgentClient(Recorder { HttpResponse(404, """{"error":"none"}""") }, "https://pc:5287") { "tok" }
        assertNull(none.latestProfile())
    }
}
