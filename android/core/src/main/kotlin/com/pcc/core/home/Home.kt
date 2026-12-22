package com.pcc.core.home

import com.pcc.core.model.ActionDefinition
import com.pcc.core.model.ActionResult
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.put

/** The words over the Home, by the hour: no "Buongiorno" at eight in the evening. */
object Greeting {
    fun of(hour: Int): String = when (hour) {
        in 5..12 -> "Buongiorno"
        in 13..17 -> "Buon pomeriggio"
        else -> "Buonasera"
    }
}

// ---- Posta e Calendario (GET /google/overview) --------------------------------------------------------------------

@Serializable
data class OverviewEvent(
    val title: String = "",
    /** yyyy-MM-dd. */
    val date: String = "",
    /** HH:mm, null for a whole day. */
    val time: String? = null,
    val place: String? = null,
    /** HH:mm of the end, null for a whole day or with an older agent. */
    val end: String? = null,
    val details: String? = null,
)

@Serializable
data class OverviewMail(
    val from: String = "",
    val subject: String = "",
    val needsReply: Boolean = false,
    /** Empty with an agent older than the app: the email cannot be opened. */
    val id: String = "",
    /** HH:mm today, "14 dic" before. */
    val date: String = "",
    val unread: Boolean = true,
)

/** One email opened from the Posta widget (GET /google/mail/{id}). */
@Serializable
data class MailDetail(
    val from: String = "",
    val to: String = "",
    val subject: String = "",
    val date: String = "",
    val body: String = "",
    val attachments: List<String> = emptyList(),
    val error: String? = null,
)

/**
 * "Riassumi" of the Posta widget: always the action that reads the emails with the model on the PC
 * (gmail.summarize_private), never Aurora's online model.
 */
object MailSummary {
    const val ACTION = "gmail.summarize_private"
    private const val MAX = 15
    private const val FILTER = "in:inbox -category:promotions -category:social"

    /** The unread emails, or the latest ones when everything has been read. */
    fun action(mails: List<OverviewMail>): ActionDefinition {
        val unread = mails.count { it.unread }
        return ActionDefinition(type = ACTION, parameters = buildJsonObject {
            put("query", if (unread > 0) "$FILTER is:unread" else FILTER)
            put("max", if (unread > 0) minOf(unread, MAX) else 8)
        })
    }

    /** (text to show, true) or (why there is none, false). */
    fun read(result: ActionResult): Pair<String, Boolean> {
        val data = result.data as? JsonObject
        val text = (data?.get("userOnly") as? JsonPrimitive)?.contentOrNull
        return when {
            !result.isSuccess -> result.message to false
            text.isNullOrBlank() -> result.message to false
            else -> "$text\n\n${result.message}" to true
        }
    }
}

@Serializable
data class GoogleOverview(
    val connected: Boolean = false,
    val events: List<OverviewEvent>? = null,
    val mails: List<OverviewMail>? = null,
    val error: String? = null,
)

// ---- Schermata del briefing (event "briefing") ----------------------------------------------------------------------

@Serializable
data class BriefingWeatherCard(
    val place: String? = null,
    val now: Int = 0,
    val condition: String = "",
    val code: Int = 0,
    val min: Int? = null,
    val max: Int? = null,
    val rain: Int? = null,
)

@Serializable
data class BriefingEventCard(val `when`: String = "", val title: String = "", val place: String? = null)

@Serializable
data class BriefingMailCard(val from: String = "", val subject: String = "", val needsReply: Boolean = false)

/** What Aurora's briefing is about, sent by the PC just before she says it. */
@Serializable
data class BriefingCards(
    val mode: String = "today",
    val weather: BriefingWeatherCard? = null,
    val events: List<BriefingEventCard>? = null,
    val mails: List<BriefingMailCard>? = null,
    val tasks: List<String>? = null,
)

/** Which parts of the briefing Aurora has mentioned so far: they appear on the screen as she speaks. */
data class BriefingShown(
    val weather: Boolean = false,
    val eventsSection: Boolean = false,
    val events: Set<Int> = emptySet(),
    val mailsSection: Boolean = false,
    val mails: Set<Int> = emptySet(),
    val tasksSection: Boolean = false,
    val tasks: Set<Int> = emptySet(),
) {
    val nothing: Boolean get() = !weather && !eventsSection && !mailsSection && !tasksSection
}

object BriefingReveal {
    private val weatherWords = Regex("\\b(?:grad[io]|meteo|seren[oi]|nuvol\\w*|coperto|piogg\\w*|piov\\w*|neve|nevic\\w*|temporal\\w*|nebbia|ombrello|massima|minima|caldo|freddo)\\b|°")
    private val eventWords = Regex("\\b(?:appuntament\\w*|impegn\\w*|agenda|calendario|riunion\\w*)\\b")
    private val mailWords = Regex("\\b(?:e ?mail|mail|posta|messaggi\\w*)\\b")
    private val taskWords = Regex("\\b(?:progetti|scadenz\\w*|attivita|consegn\\w*)\\b")
    private val generic = setOf("della", "delle", "degli", "dello", "nella", "alla", "allo", "con", "per", "appuntamento", "riunione", "lezione", "visita", "email", "nuovo", "nuova")

    private fun norm(s: String): String = java.text.Normalizer.normalize(s.lowercase(java.util.Locale.ITALIAN), java.text.Normalizer.Form.NFD)
        .replace(Regex("\\p{Mn}+"), "").replace(Regex("[^a-z0-9°:]+"), " ").trim()

    /** The words that tell this item apart: its own long words, or the whole of it when it has none. */
    private fun mentioned(said: String, item: String): Boolean {
        val n = norm(item)
        if (n.isEmpty()) return false
        if (said.contains(" $n ")) return true
        val words = n.split(' ').filter { it.length >= 4 && it !in generic }
        return words.any { said.contains(" $it ") }
    }

    private fun timeMentioned(said: String, time: String): Boolean {
        val m = Regex("^(\\d{1,2}):(\\d{2})$").find(time) ?: return false
        val h = m.groupValues[1].toInt().toString()
        val min = m.groupValues[2]
        val written = if (min == "00") "(?:$h|0$h):00|alle $h(?! e | \\d|:)" else "(?:$h|0$h):$min|alle $h e $min"
        return Regex("(?<![0-9])(?:$written)(?![0-9])").containsMatchIn(said)
    }

    /** [spoken] is the part of the answer already said; with [finished] everything is on screen. */
    fun of(cards: BriefingCards, spoken: String, finished: Boolean): BriefingShown {
        val events = cards.events.orEmpty()
        val mails = cards.mails.orEmpty()
        val tasks = cards.tasks.orEmpty()
        if (finished) return BriefingShown(
            weather = cards.weather != null,
            eventsSection = cards.events != null, events = events.indices.toSet(),
            mailsSection = cards.mails != null, mails = mails.indices.toSet(),
            tasksSection = tasks.isNotEmpty(), tasks = tasks.indices.toSet(),
        )
        val said = " " + norm(spoken) + " "
        val shownEvents = events.indices.filter { mentioned(said, events[it].title) || timeMentioned(said, events[it].`when`) }.toSet()
        val shownMails = mails.indices.filter { mentioned(said, mails[it].from) || mentioned(said, mails[it].subject) }.toSet()
        // "Bozza capitolo 3 (Tesi), oggi": the task's own words, not the project or the day.
        val shownTasks = tasks.indices.filter { mentioned(said, tasks[it].substringBefore(" (")) }.toSet()
        return BriefingShown(
            weather = cards.weather != null && weatherWords.containsMatchIn(said),
            eventsSection = cards.events != null && (shownEvents.isNotEmpty() || eventWords.containsMatchIn(said)),
            events = shownEvents,
            mailsSection = cards.mails != null && (shownMails.isNotEmpty() || mailWords.containsMatchIn(said)),
            mails = shownMails,
            tasksSection = tasks.isNotEmpty() && (shownTasks.isNotEmpty() || taskWords.containsMatchIn(said)),
            tasks = shownTasks,
        )
    }
}
