package com.pcc.app.features.home

import androidx.compose.foundation.layout.PaddingValues
import com.pcc.app.ui.components.LocalFillRowHeight
import com.pcc.app.ui.components.auroraSky
import androidx.compose.foundation.background
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.AutoAwesome
import androidx.compose.material.icons.rounded.Bolt
import androidx.compose.material.icons.rounded.CalendarMonth
import androidx.compose.material.icons.rounded.Computer
import androidx.compose.material.icons.rounded.DashboardCustomize
import androidx.compose.material.icons.rounded.Hub
import androidx.compose.material.icons.rounded.Mail
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.Settings
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.pcc.app.ui.components.CardHeader
import com.pcc.app.ui.components.CleanBorder
import com.pcc.app.ui.components.CleanCard
import com.pcc.app.ui.components.CleanInner
import com.pcc.app.ui.components.GlassCard
import com.pcc.app.ui.components.NeonBar
import com.pcc.app.ui.components.NoteGraphView
import com.pcc.app.ui.components.StatusDot
import com.pcc.app.ui.components.weatherIcon
import com.pcc.app.ui.components.weatherTint
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.home.GoogleOverview
import com.pcc.core.home.NoteGraph
import com.pcc.core.home.OverviewEvent
import com.pcc.core.home.OverviewMail
import com.pcc.core.weather.Weather
import com.pcc.core.weather.WeatherNow
import java.time.LocalDate
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter
import java.util.Locale

/*
 * The day's widgets and the header of the Home (4.5.0). Only drawing: the data comes from outside, so they are also
 * shown by the UI tests.
 */

private val Secondary = Color(0xFFB8C0D0)
private val Faint = Color(0xFF9AA3B8)
private val OnCyan = Color(0xFF06121A)

// ---------------------------------------------------------------- header

/** Greeting by the hour, PC status, then time, date and weather; Aurora's orb on the right opens her. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun HomeTop(
    greeting: String, status: String, statusColor: Color, now: LocalDateTime, weather: WeatherNow?,
    onEdit: () -> Unit, onSettings: () -> Unit, onOrb: () -> Unit,
    orb: @Composable (Modifier) -> Unit,
) {
    BoxWithConstraints(Modifier.fillMaxWidth().padding(top = 8.dp, bottom = 4.dp)) {
        val wide = maxWidth >= 600.dp
        val pills: @Composable () -> Unit = {
            FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Pill { Text(now.format(DateTimeFormatter.ofPattern("HH:mm")), style = MaterialTheme.typography.titleMedium, maxLines = 1) }
                Pill {
                    Text(now.format(DateTimeFormatter.ofPattern(if (wide) "EEEE d MMMM" else "EEE d MMM", Locale.ITALIAN))
                        .replaceFirstChar { it.titlecase(Locale.ITALIAN) }, style = MaterialTheme.typography.bodyMedium, color = Secondary, maxLines = 1)
                }
                if (weather != null) Pill {
                    val kind = Weather.kind(weather.code)
                    Icon(weatherIcon(kind, weather.isDay), Weather.label(weather.code), tint = weatherTint(kind, weather.isDay), modifier = Modifier.size(18.dp))
                    Spacer(Modifier.width(6.dp))
                    Text(Weather.formatTemperature(weather.temperatureC), style = MaterialTheme.typography.titleSmall, maxLines = 1)
                    if (wide) Text(" " + listOfNotNull(Weather.label(weather.code), weather.place).joinToString(" · "),
                        style = MaterialTheme.typography.bodySmall, color = Faint, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
            }
        }
        val words: @Composable ColumnScope.() -> Unit = {
            Text(greeting, style = if (wide) MaterialTheme.typography.headlineLarge else MaterialTheme.typography.headlineMedium,
                fontWeight = FontWeight.SemiBold, maxLines = 2)
            Row(verticalAlignment = Alignment.CenterVertically) {
                StatusDot(statusColor)
                Spacer(Modifier.width(6.dp))
                Text(status, style = MaterialTheme.typography.bodySmall, color = Secondary, maxLines = 2, overflow = TextOverflow.Ellipsis)
            }
            Row {
                IconButton(onClick = onEdit) { Icon(Icons.Rounded.DashboardCustomize, "Personalizza dashboard", tint = Faint) }
                IconButton(onClick = onSettings) { Icon(Icons.Rounded.Settings, "Impostazioni", tint = Faint) }
            }
        }
        val sphere: @Composable () -> Unit = {
            Box(Modifier.clip(CircleShape).clickable(role = Role.Button, onClickLabel = "Apri Aurora", onClick = onOrb)) {
                orb(Modifier.size(if (wide) 132.dp else 96.dp))
            }
        }
        if (wide) Row(verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) { words() }
            Spacer(Modifier.width(12.dp))
            Box(Modifier.weight(1.2f), contentAlignment = Alignment.CenterEnd) { pills() }
            Spacer(Modifier.width(12.dp))
            sphere()
        } else Column {
            // The orb keeps its own column: the words wrap beside it and never run under it.
            Row(verticalAlignment = Alignment.CenterVertically) {
                Column(Modifier.weight(1f)) { words() }
                Spacer(Modifier.width(8.dp))
                sphere()
            }
            pills()
        }
    }
}

@Composable
private fun Pill(content: @Composable () -> Unit) {
    Row(
        Modifier.height(36.dp).clip(CircleShape).background(CleanCard).border(1.dp, CleanBorder, CircleShape).padding(horizontal = 14.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) { content() }
}

// ---------------------------------------------------------------- shared pieces

@Composable
private fun Tag(text: String, color: Color = Faint) {
    Text(text, style = MaterialTheme.typography.labelSmall, color = color, maxLines = 1,
        modifier = Modifier.clip(CircleShape).background(color.copy(alpha = 0.12f)).padding(horizontal = 8.dp, vertical = 3.dp))
}

@Composable
private fun Inner(modifier: Modifier = Modifier, onClick: (() -> Unit)? = null, content: @Composable ColumnScope.() -> Unit) {
    Column(
        modifier.fillMaxWidth().clip(RoundedCornerShape(12.dp)).background(CleanInner)
            .then(if (onClick != null) Modifier.clickable(onClick = onClick) else Modifier).padding(horizontal = 12.dp, vertical = 8.dp),
        content = content,
    )
}

@Composable
private fun Line(text: String, color: Color = Secondary) =
    Text(text, style = MaterialTheme.typography.bodySmall, color = color, maxLines = 1, overflow = TextOverflow.Ellipsis)

@Composable
private fun Note(text: String) {
    Spacer(Modifier.height(10.dp))
    Text(text, style = MaterialTheme.typography.bodySmall, color = Faint, maxLines = 4, overflow = TextOverflow.Ellipsis)
}

/** Why there is nothing to show yet, for the widgets of the Google account; null when there is. */
private fun googleProblem(data: GoogleOverview?, oldAgent: Boolean, empty: Boolean): String? = when {
    data == null && oldAgent -> "Aggiorna l'agent sul PC."
    data == null -> "In attesa del PC…"
    !data.connected -> "Collega Google ad Aurora: Impostazioni → Aurora → Gmail e Calendario."
    empty -> data.error ?: "Permesso non concesso per questo account."
    else -> null
}

// ---------------------------------------------------------------- Posta, Calendario

/** All the emails read by the PC, in a list that scrolls inside [listHeight]. */
@Composable
fun MailCard(data: GoogleOverview?, oldAgent: Boolean, listHeight: Dp, onOpen: (OverviewMail) -> Unit = {}, onSummarize: () -> Unit = {}) {
    GlassCard {
        val mails = data?.mails
        val unread = mails?.count { it.unread } ?: 0
        Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
            Icon(Icons.Rounded.Mail, null, tint = Tokens.violetLight, modifier = Modifier.size(18.dp))
            Spacer(Modifier.width(9.dp))
            Column(Modifier.weight(1f)) {
                Text("Posta", style = MaterialTheme.typography.titleSmall, maxLines = 1)
                if (unread > 0) Text(if (unread == 1) "1 nuova" else "$unread nuove", style = MaterialTheme.typography.labelSmall, color = Faint, maxLines = 1)
            }
            // Round, with the star: nothing like the count of the new ones under the title.
            if (!mails.isNullOrEmpty()) Box(
                Modifier.size(44.dp).clip(CircleShape).background(Brush.horizontalGradient(listOf(Tokens.violetLight, Tokens.cyan)))
                    .clickable(role = Role.Button, onClickLabel = "Riassumi le email sul PC", onClick = onSummarize),
                contentAlignment = Alignment.Center,
            ) { Icon(Icons.Rounded.AutoAwesome, "Riassumi le email", tint = OnCyan, modifier = Modifier.size(21.dp)) }
        }
        val problem = googleProblem(data, oldAgent, mails == null)
        if (problem != null) Note(problem)
        else if (mails!!.isEmpty()) Note("Nessuna email in arrivo.")
        else Column(Modifier.fillMaxWidth().heightIn(max = listHeight).verticalScroll(rememberScrollState())) {
            mails.forEach { m ->
                Spacer(Modifier.height(8.dp))
                Inner(onClick = { onOpen(m) }) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Text(m.from, style = MaterialTheme.typography.labelLarge, color = if (m.unread) Color.Unspecified else Faint,
                            fontWeight = if (m.unread) FontWeight.Bold else FontWeight.Normal,
                            maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f))
                        if (m.date.isNotEmpty()) Text(m.date, style = MaterialTheme.typography.labelSmall, color = Faint, maxLines = 1,
                            modifier = Modifier.padding(start = 6.dp))
                    }
                    Line(m.subject, if (m.unread) Secondary else Faint)
                    // On its own line: beside the sender it left no room for the name in a narrow widget.
                    if (m.needsReply) Text("da rispondere", style = MaterialTheme.typography.labelSmall, color = Tokens.cyan, maxLines = 1)
                }
            }
        }
    }
}

private fun dayOf(date: String, today: LocalDate, pattern: String): String {
    val day = runCatching { LocalDate.parse(date) }.getOrNull()
    return when {
        day == null -> ""
        day <= today -> "Oggi"
        day == today.plusDays(1) -> "Domani"
        else -> day.format(DateTimeFormatter.ofPattern(pattern, Locale.ITALIAN)).replaceFirstChar { it.titlecase(Locale.ITALIAN) }
    }
}

/** "Oggi · 10:00", "Domani", "Gio 24 · 15:00". */
internal fun eventWhen(e: OverviewEvent, today: LocalDate): String =
    listOfNotNull(dayOf(e.date, today, "EEE d").ifEmpty { null }, e.time).joinToString(" · ")

/** The appointments by day, in a list that scrolls inside [listHeight]. */
@Composable
fun CalendarCard(data: GoogleOverview?, oldAgent: Boolean, today: LocalDate, listHeight: Dp, onOpen: (OverviewEvent) -> Unit = {}) {
    GlassCard {
        val events = data?.events
        val todayCount = events?.count { it.date <= today.toString() } ?: 0
        CardHeader("Calendario", Icons.Rounded.CalendarMonth, Tokens.violetLight) {
            if (todayCount > 0) Tag("$todayCount oggi", Tokens.violetLight)
        }
        val problem = googleProblem(data, oldAgent, events == null)
        if (problem != null) Note(problem)
        else if (events!!.isEmpty()) Note("Nessun impegno nei prossimi 30 giorni.")
        else Column(Modifier.fillMaxWidth().heightIn(max = listHeight).verticalScroll(rememberScrollState())) {
            if (todayCount == 0) {
                Spacer(Modifier.height(8.dp))
                Text("Oggi libero", style = MaterialTheme.typography.labelLarge, color = Tokens.cyan, maxLines = 1)
            }
            events.groupBy { dayOf(it.date, today, "EEEE d MMMM") }.forEach { (day, ofDay) ->
                Spacer(Modifier.height(10.dp))
                Text(day, style = MaterialTheme.typography.labelSmall, color = Faint, maxLines = 1)
                ofDay.forEach { e ->
                    Spacer(Modifier.height(6.dp))
                    Inner(onClick = { onOpen(e) }) {
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            Box(Modifier.size(width = 3.dp, height = 30.dp).clip(CircleShape).background(if (e.date <= today.toString()) Tokens.cyan else Tokens.violet))
                            Spacer(Modifier.width(10.dp))
                            Column(Modifier.weight(1f)) {
                                Text(e.title, style = MaterialTheme.typography.labelLarge, maxLines = 1, overflow = TextOverflow.Ellipsis)
                                Line(listOfNotNull(e.time ?: "Tutto il giorno", e.place).joinToString(" · "))
                            }
                        }
                    }
                }
            }
        }
    }
}

// ---------------------------------------------------------------- Brief, Automazioni, Note, PC

@Composable
fun BriefCard(lines: List<Pair<ImageVector, String>>, onListen: () -> Unit) {
    GlassCard {
        CardHeader("Brief del giorno", Icons.Rounded.AutoAwesome, Tokens.violetLight)
        lines.forEach { (icon, text) ->
            Spacer(Modifier.height(10.dp))
            Row(verticalAlignment = Alignment.CenterVertically) {
                Icon(icon, null, tint = Faint, modifier = Modifier.size(16.dp))
                Spacer(Modifier.width(8.dp))
                Line(text)
            }
        }
        Spacer(Modifier.height(12.dp))
        FilledTonalButton(onClick = onListen) {
            Icon(Icons.Rounded.PlayArrow, null, Modifier.size(18.dp)); Spacer(Modifier.width(6.dp)); Text("Ascolta il brief", maxLines = 1)
        }
    }
}

/** A phrase of the user ("buonanotte Aurora") or a reminder: what it is and what it does or when. */
data class Automation(val title: String, val detail: String, val reminder: Boolean = false)

@Composable
fun AutomationsCard(items: List<Automation>, rows: Int, onOpen: () -> Unit) {
    GlassCard(onClick = onOpen) {
        CardHeader("Automazioni", Icons.Rounded.Bolt, Tokens.violetLight) { if (items.isNotEmpty()) Tag("${items.size}", Tokens.violetLight) }
        if (items.isEmpty()) Note("Crea le tue frasi per Aurora («buonanotte» spegne il PC) o chiedile un promemoria.")
        else items.take(rows).forEach { a ->
            Spacer(Modifier.height(8.dp))
            Inner {
                Text(a.title, style = MaterialTheme.typography.labelLarge, maxLines = 1, overflow = TextOverflow.Ellipsis)
                Line(a.detail, if (a.reminder) Tokens.cyan else Secondary)
            }
        }
    }
}

/** The graph as in Obsidian, on its own sky: a tap on a note opens it, anywhere else opens the Note tab. */
@Composable
fun NotesCard(graph: NoteGraph?, oldAgent: Boolean, height: Int, onNote: (String) -> Unit = {}, onOpen: () -> Unit) {
    val fill = LocalFillRowHeight.current
    GlassCard(onClick = onOpen, contentPadding = PaddingValues(0.dp)) {
        // In its cell the card only has a minimum height (FitToCell): a weight here gives this column a real height,
        // so the graph below can take what is left (with fillMaxHeight the graph ended up with no height at all).
        Column(Modifier.fillMaxWidth().then(if (fill) Modifier.weight(1f) else Modifier).auroraSky()) {
            Box(Modifier.padding(start = Tokens.pad, end = Tokens.pad, top = Tokens.pad)) {
                CardHeader("Note", Icons.Rounded.Hub, Tokens.violetLight) { graph?.let { Tag("${it.nodes.size} note", Tokens.violetLight) } }
            }
            when {
                graph == null -> Box(Modifier.padding(Tokens.pad)) { Note(if (oldAgent) "Aggiorna l'agent sul PC." else "In attesa del PC…") }
                graph.nodes.isEmpty() -> Box(Modifier.padding(Tokens.pad)) { Note("Nessuna nota: di' ad Aurora «ricordati che…».") }
                else -> NoteGraphView(graph, Modifier.fillMaxWidth().then(if (fill) Modifier.weight(1f) else Modifier.height(height.dp + Tokens.pad)), onOpen = onNote)
            }
        }
    }
}

/** One part of the PC: how busy and, where there is a sensor, its temperature. */
data class PcPart(val name: String, val percent: Double?, val temperature: Double? = null, val color: Color = Tokens.cyan)

/** Load of the three parts side by side, and below the temperatures of those that have one, as in the approved design. */
@Composable
fun PcCard(pcName: String?, parts: List<PcPart>, temperatures: Boolean, online: Boolean = true) {
    GlassCard {
        CardHeader(pcName ?: "PC", Icons.Rounded.Computer, Tokens.violetLight) {
            Tag(if (online) "online" else "offline", if (online) Tokens.violetLight else Faint)
        }
        BoxWithConstraints(Modifier.fillMaxWidth()) {
            val narrow = maxWidth < 200.dp
            Column {
                Spacer(Modifier.height(12.dp))
                Row(horizontalArrangement = Arrangement.spacedBy(if (narrow) 6.dp else 14.dp)) {
                    parts.forEach { p ->
                        Column(Modifier.weight(1f)) {
                            Text(p.name, style = MaterialTheme.typography.bodySmall, color = Faint, maxLines = 1)
                            Text(p.percent?.let { "%.0f%%".format(it) } ?: "n/d", maxLines = 1,
                                style = if (narrow) MaterialTheme.typography.labelMedium else MaterialTheme.typography.titleLarge)
                            Spacer(Modifier.height(4.dp))
                            NeonBar(p.percent?.let { (it / 100).toFloat() }, p.color)
                        }
                    }
                }
                if (temperatures) {
                    Spacer(Modifier.height(12.dp))
                    Row(horizontalArrangement = Arrangement.spacedBy(if (narrow) 6.dp else 10.dp)) {
                        parts.filter { it.name != "RAM" }.forEach { TemperatureBox(it, narrow, Modifier.weight(1f)) }
                    }
                }
            }
        }
    }
}

/** "Temp. CPU", the degrees and a cold-to-hot scale with a mark where the sensor is. */
@Composable
private fun TemperatureBox(part: PcPart, narrow: Boolean, modifier: Modifier) {
    val t = part.temperature
    Column(
        modifier.clip(RoundedCornerShape(12.dp)).background(CleanInner).border(1.dp, CleanBorder, RoundedCornerShape(12.dp))
            .padding(horizontal = if (narrow) 6.dp else 12.dp, vertical = 9.dp),
    ) {
        Text(if (narrow) part.name else "Temp. ${part.name}", style = MaterialTheme.typography.bodySmall, color = Faint, maxLines = 1)
        Text(t?.let { "%.0f°C".format(it) } ?: "n/d", maxLines = 1, color = if (t != null && t >= 85) Tokens.danger else Color.White,
            style = if (narrow) MaterialTheme.typography.titleSmall else MaterialTheme.typography.headlineSmall)
        Spacer(Modifier.height(6.dp))
        Canvas(Modifier.fillMaxWidth().height(9.dp)) {
            val bar = 5.dp.toPx()
            drawRoundRect(Brush.horizontalGradient(listOf(Tokens.cyan, Tokens.violetLight, Tokens.warn, Tokens.danger)),
                Offset(0f, (size.height - bar) / 2), Size(size.width, bar), CornerRadius(bar / 2))
            if (t != null) {
                val mark = 3.dp.toPx()
                drawRect(Color.White, Offset((size.width - mark) * (t / 100).toFloat().coerceIn(0f, 1f), 0f), Size(mark, size.height))
            }
        }
    }
}
