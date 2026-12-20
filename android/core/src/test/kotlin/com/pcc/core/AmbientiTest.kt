package com.pcc.core

import com.pcc.core.agent.AgentClient
import com.pcc.core.commands.Ambiente
import com.pcc.core.commands.AmbienteApp
import com.pcc.core.commands.AmbientiApi
import com.pcc.core.commands.AmbientiController
import com.pcc.core.commands.DisplayInfo
import com.pcc.core.commands.MonitorRef
import com.pcc.core.commands.PixelRect
import com.pcc.core.commands.SpotPreset
import com.pcc.core.commands.WindowShowState
import com.pcc.core.commands.WindowSpot
import com.pcc.core.commands.describeSpot
import com.pcc.core.model.ActionDefinition
import com.pcc.core.model.ActionResult
import com.pcc.core.model.ActionStatus
import com.pcc.core.net.HttpException
import com.pcc.core.net.HttpRequest
import com.pcc.core.net.HttpResponse
import com.pcc.core.net.HttpTransport
import kotlinx.coroutines.test.runTest
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.put
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue

class AmbientiTest {
    private val main = DisplayInfo(1, "\\\\.\\DISPLAY1", true, PixelRect(0, 0, 2560, 1440), PixelRect(0, 0, 2560, 1392), 125)
    private val side = DisplayInfo(2, "\\\\.\\DISPLAY2", false, PixelRect(2560, 0, 1920, 1080), PixelRect(2560, 0, 1920, 1040))

    private class FakeApi(val displays: List<DisplayInfo>) : AmbientiApi {
        val saved = mutableListOf<Ambiente>()
        val executed = mutableListOf<Pair<ActionDefinition, String?>>()
        var askConfirmation = false
        var rejectSave: String? = null
        override suspend fun list() = saved.toList()
        override suspend fun save(a: Ambiente): Ambiente {
            rejectSave?.let { throw HttpException(400, it) }
            val s = a.copy(id = a.id.ifEmpty { a.name.lowercase() })
            saved.removeAll { it.id == s.id }
            saved += s
            return s
        }
        override suspend fun delete(id: String) { saved.removeAll { it.id == id } }
        override suspend fun displays() = displays
        override suspend fun execute(action: ActionDefinition, confirmationToken: String?): ActionResult {
            executed += action to confirmationToken
            if (askConfirmation && confirmationToken == null)
                return ActionResult(ActionStatus.CONFIRMATION_REQUIRED, "Attivare Lavoro? Chiude: gaming", confirmationToken = "tok")
            if (action.type == "workspace.capture") saved += Ambiente("studio", "Studio", apps = listOf(AmbienteApp("Chrome")))
            return ActionResult(ActionStatus.SUCCEEDED, "Lavoro attivato", data = buildJsonObject {
                put("steps", JsonArray(listOf(
                    buildJsonObject { put("title", "Apri VS Code"); put("ok", true); put("message", "Avviato") },
                    buildJsonObject { put("title", "Posiziona Teams"); put("ok", false); put("message", "Aperto come amministratore") },
                )))
            })
        }
    }

    @Test
    fun loads_saves_and_deletes_on_the_pc() = runTest {
        val api = FakeApi(listOf(main, side))
        val c = AmbientiController { api }
        c.load()
        assertTrue(c.state.value.loaded)
        assertEquals(2, c.state.value.displays.size)

        c.edit(null)
        c.update(Ambiente(name = "  Lavoro ", apps = listOf(AmbienteApp(" VS Code ", path = "  ", window = SpotPreset.LEFT.on(side)))))
        c.save()
        assertNull(c.state.value.editing)
        val saved = c.state.value.list.single()
        assertEquals("Lavoro", saved.name)
        assertEquals("VS Code", saved.apps.single().application)
        assertNull(saved.apps.single().path, "a blank folder is not sent")
        assertEquals(side.deviceName, saved.apps.single().window!!.monitor.deviceName)

        c.delete(saved.id)
        assertTrue(c.state.value.list.isEmpty())
    }

    @Test
    fun save_checks_name_and_shows_the_pcs_reason() = runTest {
        val api = FakeApi(emptyList())
        val c = AmbientiController { api }
        c.edit(Ambiente(name = "", apps = listOf(AmbienteApp("Chrome"))))
        c.save()
        assertEquals("Dai un nome all'ambiente", c.state.value.error)
        c.update(Ambiente(name = "Vuoto"))
        c.save()
        assertEquals("Aggiungi almeno un'app", c.state.value.error)
        api.rejectSave = "An ambiente named 'Lavoro' already exists"
        c.update(Ambiente(name = "Lavoro", apps = listOf(AmbienteApp("Chrome"))))
        c.save()
        assertEquals("An ambiente named 'Lavoro' already exists", c.state.value.error)
        assertNotNull(c.state.value.editing, "the editor stays open to fix it")
        assertTrue(api.saved.isEmpty())
    }

    @Test
    fun activation_asks_confirmation_then_shows_each_real_step() = runTest {
        val api = FakeApi(emptyList()).apply { askConfirmation = true }
        val c = AmbientiController { api }
        val lavoro = Ambiente("lavoro", "Lavoro", apps = listOf(AmbienteApp("VS Code")), closeGroups = listOf("gaming"))
        c.activate(lavoro)
        assertEquals("Attivare Lavoro? Chiude: gaming", c.state.value.confirm)
        assertNull(c.state.value.result)
        assertEquals("lavoro", api.executed.single().first.parameters["workspace"]!!.jsonPrimitive.content)

        c.confirm(true)
        assertEquals("tok", api.executed.last().second)
        val r = assertNotNull(c.state.value.result)
        assertEquals("Lavoro", c.state.value.resultFor)
        val steps = AmbientiController.steps(r)
        assertEquals(2, steps.size)
        assertTrue(steps[0].ok)
        assertEquals("Aperto come amministratore", steps[1].message)
    }

    @Test
    fun cancelling_does_nothing_on_the_pc() = runTest {
        val api = FakeApi(emptyList()).apply { askConfirmation = true }
        val c = AmbientiController { api }
        c.activate(Ambiente("lavoro", "Lavoro", apps = listOf(AmbienteApp("VS Code"))))
        c.confirm(false)
        assertEquals(1, api.executed.size)
        assertEquals("Annullato: non ho fatto niente", c.state.value.error)
    }

    @Test
    fun capture_saves_the_open_windows_and_reloads() = runTest {
        val api = FakeApi(emptyList())
        val c = AmbientiController { api }
        c.capture("  Studio ")
        assertEquals("workspace.capture", api.executed.single().first.type)
        assertEquals("Studio", api.executed.single().first.parameters["name"]!!.jsonPrimitive.content)
        assertEquals("Studio", c.state.value.list.single().name)
    }

    @Test
    fun no_pc_means_a_clear_message() = runTest {
        val c = AmbientiController { null }
        c.load()
        assertEquals("Collega un PC per usare gli ambienti", c.state.value.error)
    }

    @Test
    fun volume_and_macro_extras_keep_other_actions() {
        val other = ActionDefinition(type = "smarthome.set_power", parameters = buildJsonObject { put("device", "luci") })
        var a = Ambiente(name = "Serata", actions = listOf(other))
        a = AmbientiController.withVolume(a, 130)
        a = AmbientiController.withMacro(a, "m1")
        assertEquals(100, AmbientiController.volumeOf(a))
        assertEquals("m1", AmbientiController.macroOf(a))
        a = AmbientiController.withVolume(a, null)
        a = AmbientiController.withMacro(a, null)
        assertEquals(listOf(other), a.actions)
    }

    @Test
    fun spots_are_named_like_on_the_pc() {
        val displays = listOf(main, side)
        assertEquals("Monitor 2, metà sinistra", describeSpot(SpotPreset.LEFT.on(side), displays))
        assertEquals("Monitor 1, schermo intero", describeSpot(SpotPreset.FULL.on(main), displays))
        val free = WindowSpot(main.ref, 0.1, 0.1, 0.6, 0.7)
        assertNull(SpotPreset.of(free))
        assertEquals("Monitor 1, posizione salvata", describeSpot(free, displays))
        assertEquals("Monitor principale, metà destra", describeSpot(SpotPreset.RIGHT.on(main), emptyList()))
        assertEquals(SpotPreset.MINIMIZED, SpotPreset.of(WindowSpot(side.ref, 0.3, 0.3, 0.2, 0.2, WindowShowState.MINIMIZED)))
    }

    @Test
    fun agent_json_is_read_and_written() = runTest {
        val bodies = mapOf(
            "/workspaces" to """[{"id":"lavoro","name":"Lavoro","icon":null,"apps":[{"application":"VS Code","path":"C:\\Progetti","window":{"monitor":{"deviceName":"\\\\.\\DISPLAY2","width":1920,"height":1080,"x":2560,"y":0,"primary":false},"x":0,"y":0,"width":0.5,"height":1,"state":"normal"}},{"application":"Spotify","path":null,"window":{"monitor":{"deviceName":"\\\\.\\DISPLAY1","width":2560,"height":1440,"x":0,"y":0,"primary":true},"x":0,"y":0,"width":1,"height":1,"state":"minimized"}}],"closeGroups":["gaming"],"actions":[{"id":"a1","type":"audio.set_volume","parameters":{"level":40}}],"updatedAt":"2026-12-19T22:00:00+00:00"}]""",
            "/displays" to """[{"number":1,"deviceName":"\\\\.\\DISPLAY1","primary":true,"bounds":{"x":0,"y":0,"width":2560,"height":1440},"workArea":{"x":0,"y":0,"width":2560,"height":1392},"scale":125}]""",
        )
        val http = object : HttpTransport {
            val sent = mutableListOf<HttpRequest>()
            override suspend fun send(request: HttpRequest): HttpResponse {
                sent += request
                if (request.method == "PUT") return HttpResponse(200, request.body!!)
                val key = bodies.keys.first { request.url.endsWith(it) }
                return HttpResponse(200, bodies.getValue(key))
            }
        }
        val api = AgentClient(http, "https://pc:8443", { "t" }).ambienti
        val lavoro = api.list().single()
        assertEquals(WindowShowState.MINIMIZED, lavoro.apps[1].window!!.state)
        assertEquals(SpotPreset.LEFT, SpotPreset.of(lavoro.apps[0].window!!))
        assertEquals(40, AmbientiController.volumeOf(lavoro))
        assertEquals(125, api.displays().single().scale)

        api.save(lavoro.copy(name = "Lavoro 2"))
        val put = http.sent.last()
        assertEquals("PUT", put.method)
        assertTrue(put.body!!.contains("\"state\":\"minimized\""))
        assertTrue(put.body!!.contains("\"closeGroups\":[\"gaming\"]"))
        assertEquals(JsonPrimitive(40), lavoro.actions.single().parameters["level"])
    }
}
