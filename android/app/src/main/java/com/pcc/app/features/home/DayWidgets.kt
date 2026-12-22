package com.pcc.app.features.home

import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.CalendarMonth
import androidx.compose.material.icons.rounded.Cloud
import androidx.compose.material.icons.rounded.Kitchen
import androidx.compose.material.icons.rounded.Mail
import androidx.compose.runtime.Composable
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
import com.pcc.core.weather.Weather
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
internal fun MailWidget(rows: Int) {
    val data by LocalContainer.current.home.state.collectAsStateWithLifecycle()
    MailCard(data.google, data.oldAgent, rows)
}

@Composable
internal fun CalendarWidget(rows: Int) {
    val data by LocalContainer.current.home.state.collectAsStateWithLifecycle()
    CalendarCard(data.google, data.oldAgent, rememberNow().toLocalDate(), rows)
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
            add(Icons.Rounded.CalendarMonth to (next?.let { "${it.title}, ${eventWhen(it, today).lowercase()}" } ?: "Nessun impegno"))
        }
        data.google?.mails?.let { m ->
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
    val data by LocalContainer.current.home.state.collectAsStateWithLifecycle()
    NotesCard(data.graph, data.oldAgent, height, onOpen)
}

@Composable
internal fun PcWidget(temperatures: Boolean) {
    val c = LocalContainer.current
    val hw by c.events.hardware.collectAsStateWithLifecycle()
    val settings by c.settings.state.collectAsStateWithLifecycle()
    fun value(vararg path: String) = hw.at(*path).at("value").num()
    val used = value("ram", "used")
    val total = value("ram", "total")
    PcCard(
        settings.activePc?.name,
        listOf(
            PcPart("CPU", value("cpu", "usage"), shortHardwareName(hw.at("cpu", "name").str()), value("cpu", "temperature"), Tokens.cyan),
            PcPart("GPU", value("gpu", "usage"), shortHardwareName(hw.at("gpu", "name").str()), value("gpu", "temperature"), Tokens.violetLight),
            PcPart("RAM", value("ram", "usage"), if (used != null && total != null) "%.1f / %.0f GB".format(used, total) else null, color = Tokens.violet),
        ),
        temperatures,
    )
}
