package com.pcc.core.jarvis

import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.contentOrNull

/** The six visual states of the JARVIS screen. */
enum class JarvisPhase { STANDBY, LISTENING, THINKING, EXECUTING, SPEAKING, INTERRUPTED, ERROR;
    companion object { fun of(s: String?) = entries.firstOrNull { it.name.equals(s, ignoreCase = true) } ?: STANDBY }
}

data class JarvisLine(val role: String, val text: String, val at: String?, val deals: JarvisDeals? = null, val usage: JarvisUsage? = null,
    val plan: com.pcc.core.commands.PlanProposal? = null)

/** Who answered and at what cost: the exact model and the tokens of the whole request, or a command done on the PC. */
data class JarvisUsage(val model: String? = null, val tokens: Int? = null, val backup: Boolean = false, val local: Boolean = false) {
    /** "gemini-2.5-flash · 3.412 token"; null when there is nothing to say. */
    val label: String?
        get() {
            if (local) return "comando sul PC · 0 token"
            val who = model?.let { if (backup) "$it (riserva)" else it }
            val cost = tokens?.let { String.format(java.util.Locale.ITALY, "%,d token", it) }
            return listOfNotNull(who, cost).joinToString(" · ").ifEmpty { null }
        }
}
/** A discount code found by the PC, as written on a web page. */
data class JarvisDeal(val code: String, val discount: String?, val conditions: List<String>, val expires: String?, val source: String, val reliability: String)
data class JarvisOffer(val title: String, val expires: String?, val source: String)
data class JarvisDeals(val codes: List<JarvisDeal>, val offers: List<JarvisOffer>)
data class JarvisAction(val tool: String, val status: String, val message: String?)
data class JarvisConfirmation(
    val id: String, val title: String, val message: String, val risk: String,
    /** Read it out and take a spoken answer too (browser questions). */
    val voice: Boolean = false,
    /** For browser questions: the site, what was written, a JPEG of the page (base64) and the buttons' words. */
    val site: String? = null, val fields: List<Pair<String, String>> = emptyList(), val image: String? = null,
    val yes: String? = null, val no: String? = null,
    /** "Have you done it?": something the user does by hand in the window on the PC. */
    val done: Boolean = false,
)

/** Where a browser task is ("browse" event): running with its latest steps, then its answer. */
data class BrowserProgress(
    val site: String, val steps: List<String>, val now: String?, val step: Int, val max: Int,
    val running: Boolean, val done: Boolean, val open: Boolean, val answer: String?, val image: String?,
)

/** Everything the JARVIS screen shows, rebuilt from the agent's state and its live "jarvis" events. */
data class JarvisUi(
    val phase: JarvisPhase = JarvisPhase.STANDBY,
    val detail: String? = null,
    val lines: List<JarvisLine> = emptyList(),
    val action: JarvisAction? = null,
    val confirmations: List<JarvisConfirmation> = emptyList(),
    val enabled: Boolean = true,
    /** False until an API key is set for the Gemini preset (a custom endpoint may need none). */
    val configured: Boolean = true,
    val model: String? = null,
    val error: String? = null,
    val loaded: Boolean = false,
) {
    val lastUser: JarvisLine? get() = lines.lastOrNull { it.role == "user" }
    val lastAssistant: JarvisLine? get() = lines.lastOrNull { it.role == "assistant" }
}

/** Pure reducer: (state, event) → state. Kept free of Android so it is unit-tested. */
object JarvisReducer {
    private const val MAX_LINES = 200

    private fun JsonElement?.obj() = this as? JsonObject
    private fun JsonObject?.s(k: String) = (this?.get(k) as? JsonPrimitive)?.contentOrNull
    private fun JsonObject?.b(k: String) = (this?.get(k) as? JsonPrimitive)?.booleanOrNull

    private fun line(o: JsonObject?) = o.s("text")?.let { JarvisLine(o.s("role") ?: "assistant", it, o.s("at"), deals(o?.get("deals").obj()), usage(o?.get("usage").obj()), plan(o?.get("plan").obj())) }

    private val planJson = kotlinx.serialization.json.Json { ignoreUnknownKeys = true; coerceInputValues = true }

    private fun plan(o: JsonObject?) = o?.let {
        runCatching { planJson.decodeFromJsonElement(com.pcc.core.commands.PlanProposal.serializer(), it) }.getOrNull()?.takeIf { p -> p.id.isNotEmpty() }
    }

    private fun usage(o: JsonObject?) = o?.let {
        JarvisUsage(it.s("model"), it.s("tokens")?.toIntOrNull(), it.s("backup") == "true", it.s("local") == "true")
    }

    private fun deals(o: JsonObject?): JarvisDeals? {
        if (o == null) return null
        fun list(k: String) = (o[k] as? JsonArray)?.mapNotNull { it.obj() }.orEmpty()
        val codes = list("codes").mapNotNull { c ->
            val conditions = (c["conditions"] as? JsonArray)?.mapNotNull { (it as? JsonPrimitive)?.contentOrNull }.orEmpty()
            c.s("code")?.let { JarvisDeal(it, c.s("discount"), conditions, c.s("expires"), c.s("source") ?: "", c.s("reliability") ?: "") }
        }
        val offers = list("offers").mapNotNull { f -> f.s("title")?.let { JarvisOffer(it, f.s("expires"), f.s("source") ?: "") } }
        return if (codes.isEmpty() && offers.isEmpty()) null else JarvisDeals(codes, offers)
    }
    private fun confirmation(o: JsonObject?) = o.s("id")?.let { id ->
        val fields = (o?.get("fields") as? JsonArray)?.mapNotNull { f -> f.obj().s("label")?.let { it to (f.obj().s("value") ?: "") } }.orEmpty()
        JarvisConfirmation(id, o.s("title") ?: "Azione", o.s("message") ?: "", o.s("risk") ?: "sensitive",
            o.b("voice") == true, o.s("site"), fields, o.s("image"), o.s("yes"), o.s("no"), o.b("done") == true)
    }

    /** Null when there is nothing to show: the task was stopped or failed without an answer. */
    fun browse(data: JsonElement?): BrowserProgress? {
        val o = data.obj() ?: return null
        val running = o.b("running") == true
        val answer = o.s("answer")?.takeIf { it.isNotBlank() }
        if (!running && answer == null) return null
        fun int(k: String) = (o[k] as? JsonPrimitive)?.contentOrNull?.toIntOrNull() ?: 0
        val steps = (o["steps"] as? JsonArray)?.mapNotNull { (it as? JsonPrimitive)?.contentOrNull }.orEmpty()
        return BrowserProgress(o.s("site") ?: "", steps, o.s("now"), int("step"), int("max"), running, o.b("done") == true,
            o.b("open") == true, answer, o.s("image"))
    }

    /** Full snapshot from GET /jarvis/state. */
    fun fromState(json: JsonElement?): JarvisUi {
        val o = json.obj()
        return JarvisUi(
            phase = JarvisPhase.of(o.s("state")),
            lines = (o?.get("lines") as? JsonArray)?.mapNotNull { line(it.obj()) }.orEmpty().takeLast(MAX_LINES),
            confirmations = (o?.get("pendingConfirmations") as? JsonArray)?.mapNotNull { confirmation(it.obj()) }.orEmpty(),
            enabled = o.b("enabled") ?: true,
            configured = o.b("configured") ?: true,
            model = o.s("model"),
            loaded = true,
        )
    }

    /** One live event: type = state | line | action | confirm | confirm_resolved | cleared | error. */
    fun apply(ui: JarvisUi, type: String, data: JsonElement?): JarvisUi {
        val o = data.obj()
        return when (type) {
            "state" -> {
                val phase = JarvisPhase.of(o.s("state"))
                ui.copy(
                    phase = phase, detail = o.s("detail"),
                    action = if (phase == JarvisPhase.STANDBY) null else ui.action,
                    error = if (phase == JarvisPhase.ERROR) o.s("detail") ?: ui.error else if (phase == JarvisPhase.THINKING) null else ui.error,
                )
            }
            "line" -> line(o)?.let { ui.copy(lines = (ui.lines + it).takeLast(MAX_LINES)) } ?: ui
            "action" -> ui.copy(action = JarvisAction(o.s("tool") ?: "", o.s("status") ?: "running", o.s("message")))
            "confirm" -> confirmation(o)?.let { c -> ui.copy(confirmations = ui.confirmations.filterNot { it.id == c.id } + c) } ?: ui
            "confirm_resolved" -> ui.copy(confirmations = ui.confirmations.filterNot { it.id == o.s("id") })
            "cleared" -> ui.copy(lines = emptyList(), action = null)
            "error" -> ui.copy(error = o.s("message"))
            else -> ui
        }
    }

    /** Italian label for a tool, for the "action in progress" chip. */
    fun describe(tool: String): String = when (tool) {
        "use_browser" -> "Uso il browser"
        "spotify_play_music" -> "Metto la musica"
        "research_web" -> "Cerco e leggo le pagine"
        "find_discounts" -> "Cerco codici sconto"
        "search_web" -> "Cerco sul web"
        "search_browser" -> "Apro la ricerca nel browser"
        "open_website", "open_url" -> "Apro il sito"
        "open_search_result" -> "Apro il risultato"
        "get_page_content" -> "Leggo la pagina"
        "whatsapp_open", "whatsapp_status" -> "Apro WhatsApp"
        "whatsapp_send_message" -> "Invio il messaggio"
        "whatsapp_prepare_message" -> "Preparo il messaggio"
        "change_system_volume", "set_mute" -> "Regolo il volume"
        "launch_application" -> "Apro l'applicazione"
        "close_application" -> "Chiudo l'applicazione"
        "manage_window", "list_windows" -> "Gestisco le finestre"
        "set_system_volume" -> "Regolo il volume"
        "get_hardware_status" -> "Controllo il PC"
        "remember_preference", "forget_preference" -> "Aggiorno la memoria"
        "list_smart_devices" -> "Controllo la casa"
        "set_smart_device_power" -> "Accendo o spengo il dispositivo"
        "set_light_brightness", "set_light_color", "set_light_white_temperature" -> "Regolo la luce"
        "press_remote_button" -> "Uso il telecomando"
        else -> if (tool.startsWith("spotify")) "Controllo Spotify" else "Eseguo $tool"
    }
}
