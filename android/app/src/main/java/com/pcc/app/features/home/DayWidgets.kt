package com.pcc.app.features.home

import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.CalendarMonth
import androidx.compose.material.icons.rounded.Cloud
import androidx.compose.material.icons.rounded.Kitchen
import androidx.compose.material.icons.rounded.Mail
import android.content.Intent
import android.net.Uri
import androidx.compose.runtime.Composable
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.Dp
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.produceState
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.repeatOnLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.net.ConnectionState
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.jarvis.AuroraPhraseActions
import com.pcc.core.home.MailDetail
import com.pcc.core.home.MailSummary
import com.pcc.core.home.OverviewEvent
import com.pcc.core.home.OverviewMail
import com.pcc.core.model.ActionSource
import com.pcc.core.net.HttpException
import com.pcc.core.weather.Weather
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.delay
import java.time.LocalDate
import java.time.LocalDateTime

/** Reads the day's data while the Home is on screen (at most once a minute, see HomeFeed). */
@Composable
internal fun HomeRefresh() {
    val c = LocalContainer.current
    val connection by c.events.state.collectAsStateWithLifecycle()
    val settings by c.settings.state.collectAsStateWithLifecycle()
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    val place = settings.location
    // Weather next to the greeting: at most every 30 minutes, or when the place changes.
    LaunchedEffect(place?.countryCode, place?.latitude, place?.longitude, settings.manualCountry) {
        lifecycle.repeatOnLifecycle(Lifecycle.State.RESUMED) {
            while (true) { c.weather.refresh(); delay(10 * 60_000L) }
        }
    }
    LaunchedEffect(connection) {
        if (connection != ConnectionState.CONNECTED) return@LaunchedEffect
        lifecycle.repeatOnLifecycle(Lifecycle.State.RESUMED) {
            c.jarvis.refresh()
            c.fridge.load()
            while (true) { c.home.refresh(); delay(60_000L) }
        }
    }
}

/** The clock of the header: changes with the minute. */
@Composable
internal fun rememberNow(): LocalDateTime {
    val now by produceState(LocalDateTime.now()) {
        while (true) { value = LocalDateTime.now(); delay((60 - value.second) * 1000L) }
    }
    return now
}

@Composable
internal fun MailWidget(listHeight: Dp) {
    val c = LocalContainer.current
    val data by c.home.state.collectAsStateWithLifecycle()
    val context = LocalContext.current
    var opened by remember { mutableStateOf<OverviewMail?>(null) }
    var summarize by remember { mutableStateOf<List<OverviewMail>?>(null) }
    MailCard(data.google, data.oldAgent, listHeight, onOpen = { opened = it }, onSummarize = { summarize = data.google?.mails })

    opened?.let { mail ->
        val detail by produceState<MailDetail?>(null, mail) {
            value = null
            value = if (mail.id.isEmpty()) MailDetail(error = "Aggiorna l'agent sul PC per aprire le email.") else try {
                c.agent()?.googleMail(mail.id) ?: MailDetail(error = "Nessun PC collegato.")
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                MailDetail(error = if ((e as? HttpException)?.status == 404) "Aggiorna l'agent sul PC per aprire le email." else "Il PC non risponde.")
            }
        }
        MailDetailDialog(mail, detail, onOpenGmail = {
            val app = context.packageManager.getLaunchIntentForPackage("com.google.android.gm")
                ?: Intent(Intent.ACTION_VIEW, Uri.parse("https://mail.google.com/"))
            runCatching { context.startActivity(app) }
        }) { opened = null }
    }

    summarize?.let { mails ->
        // Closing the dialog drops the request; only the action that runs on the PC's model is ever asked.
        val result by produceState<Pair<String, Boolean>?>(null, mails) {
            value = null
            value = try {
                c.agent()?.execute(MailSummary.action(mails), ActionSource.USER, null)?.let(MailSummary::read)
                    ?: ("Nessun PC collegato." to false)
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                "Il riassunto non è riuscito: il PC non risponde." to false
            }
        }
        MailSummaryDialog(result) { summarize = null }
    }
}

@Composable
internal fun CalendarWidget(listHeight: Dp) {
    val data by LocalContainer.current.home.state.collectAsStateWithLifecycle()
    val context = LocalContext.current
    var opened by remember { mutableStateOf<OverviewEvent?>(null) }
    CalendarCard(data.google, data.oldAgent, rememberNow().toLocalDate(), listHeight) { opened = it }
    opened?.let { event ->
        EventDialog(event, onOpenCalendar = {
            val app = context.packageManager.getLaunchIntentForPackage("com.google.android.calendar")
                ?: Intent(Intent.ACTION_VIEW, Uri.parse("https://calendar.google.com/"))
            runCatching { context.startActivity(app) }
        }) { opened = null }
    }
}

@Composable
internal fun BriefWidget(onListen: () -> Unit) {
    val c = LocalContainer.current
    val data by c.home.state.collectAsStateWithLifecycle()
    val settings by c.settings.state.collectAsStateWithLifecycle()
    val fridge by c.fridge.state.collectAsStateWithLifecycle()
    val today: LocalDate = rememberNow().toLocalDate()
    val lines = buildList<Pair<ImageVector, String>> {
        settings.weather?.let { add(Icons.Rounded.Cloud to "${Weather.formatTemperature(it.temperatureC)} ${Weather.label(it.code).lowercase()}") }
        data.google?.events?.let { events ->
            val next = events.firstOrNull()
            add(Icons.Rounded.CalendarMonth to (next?.let { "${it.title}, ${eventWhen(it, today).lowercase()}" } ?: "Nessun impegno nei prossimi giorni"))
        }
        data.google?.mails?.let { all ->
            val m = all.filter { it.unread }
            val waiting = m.count { it.needsReply }
            add(Icons.Rounded.Mail to when {
                m.isEmpty() -> "Nessuna email nuova"
                waiting == 0 -> "${m.size} email da leggere"
                else -> "${m.size} email, $waiting da rispondere"
            })
        }
        val expiring = fridge.items.filter { it.daysLeft <= 2 }
        if (expiring.isNotEmpty()) add(Icons.Rounded.Kitchen to if (expiring.size == 1) "${expiring[0].name} ${expiring[0].`when`}" else "${expiring.size} cose in scadenza in frigo")
    }
    BriefCard(lines, onListen)
}

@Composable
internal fun AutomationsWidget(rows: Int, onOpen: () -> Unit) {
    val c = LocalContainer.current
    val phrases by c.jarvis.phrases.collectAsStateWithLifecycle()
    val data by c.home.state.collectAsStateWithLifecycle()
    val items = data.reminders.orEmpty().map { Automation(it.text, it.`when`.ifBlank { if (it.timer) "Timer" else "Promemoria" }, reminder = true) } +
        phrases.map { Automation("«${it.phrases.firstOrNull().orEmpty()}»", AuroraPhraseActions.summary(it)) }
    AutomationsCard(items, rows, onOpen)
}

@Composable
internal fun NotesWidget(height: Int, onOpen: () -> Unit) {
    val c = LocalContainer.current
    val data by c.home.state.collectAsStateWithLifecycle()
    NotesCard(data.graph, data.oldAgent, height, onNote = { c.noteRequest.value = it; onOpen() }, onOpen = onOpen)
}

@Composable
internal fun PcWidget(temperatures: Boolean) {
    val c = LocalContainer.current
    val hw by c.events.hardware.collectAsStateWithLifecycle()
    val settings by c.settings.state.collectAsStateWithLifecycle()
    fun value(vararg path: String) = hw.at(*path).at("value").num()
    val connection by c.events.state.collectAsStateWithLifecycle()
    val pcOff by c.pcOff.collectAsStateWithLifecycle()
    PcCard(
        settings.activePc?.name,
        listOf(
            PcPart("CPU", value("cpu", "usage"), value("cpu", "temperature"), Tokens.cyan),
            PcPart("RAM", value("ram", "usage"), color = Tokens.violet),
            PcPart("GPU", value("gpu", "usage"), value("gpu", "temperature"), Tokens.violetLight),
        ),
        temperatures,
        online = connection == ConnectionState.CONNECTED && pcOff == null,
    )
}
