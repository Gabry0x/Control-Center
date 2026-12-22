package com.pcc.app.ui.components

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.animateContentSize
import androidx.compose.animation.core.tween
import androidx.compose.animation.expandVertically
import androidx.compose.animation.fadeIn
import androidx.compose.animation.slideInVertically
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.gestures.animateScrollBy
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.ArrowBack
import androidx.compose.material.icons.rounded.CalendarMonth
import androidx.compose.material.icons.rounded.Mail
import androidx.compose.material.icons.rounded.Stop
import androidx.compose.material.icons.rounded.TaskAlt
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.graphics.BlendMode
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.CompositingStrategy
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.home.BriefingCards
import com.pcc.core.home.BriefingShown
import com.pcc.core.weather.Weather
import kotlinx.coroutines.delay

private val Secondary = Color(0xFFB8C0D0)
private val Faint = Color(0xFF9AA3B8)

/** One block of the briefing screen. */
private enum class Part { WEATHER, EVENTS, MAILS, TASKS }

/**
 * The briefing screen: Aurora (the orb) and her words on top, and below the weather, the appointments, the emails and
 * the tasks, each appearing while she says it ([shown]).
 */
@Composable
fun BriefingView(
    cards: BriefingCards?, shown: BriefingShown, speaking: Boolean,
    onBack: () -> Unit, onStop: () -> Unit,
    orb: @Composable (Modifier) -> Unit,
    words: @Composable ColumnScope.() -> Unit,
) {
    val parts = buildList {
        if (shown.weather) add(Part.WEATHER)
        if (shown.eventsSection) add(Part.EVENTS)
        if (shown.mailsSection) add(Part.MAILS)
        if (shown.tasksSection) add(Part.TASKS)
    }
    Box(Modifier.fillMaxSize().background(Color(0xFF06050B))) {
        Column(Modifier.fillMaxSize()) {
            Row(Modifier.fillMaxWidth().padding(horizontal = 4.dp, vertical = 8.dp), verticalAlignment = Alignment.CenterVertically) {
                IconButton(onClick = onBack) { Icon(Icons.AutoMirrored.Rounded.ArrowBack, "Indietro", tint = Faint) }
                Text("Il tuo briefing", style = MaterialTheme.typography.titleLarge, modifier = Modifier.weight(1f), maxLines = 1)
                if (speaking) FilledTonalButton(onClick = onStop, modifier = Modifier.padding(end = 8.dp)) {
                    Icon(Icons.Rounded.Stop, null, Modifier.size(18.dp)); Spacer(Modifier.width(6.dp)); Text("Ferma")
                }
            }
            BoxWithConstraints(Modifier.weight(1f).fillMaxWidth()) {
                val wide = maxWidth >= 700.dp
                val height = maxHeight
                val list: @Composable (Modifier) -> Unit = { m -> Sections(cards, shown, parts, m) }
                if (wide) Row(Modifier.fillMaxSize().padding(horizontal = Tokens.pad)) {
                    Column(Modifier.weight(1f).fillMaxHeight(), horizontalAlignment = Alignment.CenterHorizontally) {
                        orb(Modifier.size(minOf(260.dp, height * 0.5f)))
                        words()
                    }
                    Spacer(Modifier.width(Tokens.pad))
                    list(Modifier.weight(1.1f).fillMaxHeight())
                } else Column(Modifier.fillMaxSize().padding(horizontal = Tokens.pad), horizontalAlignment = Alignment.CenterHorizontally) {
                    // The orb shrinks once there is something to read below.
                    orb(Modifier.size(if (parts.isEmpty()) minOf(240.dp, height * 0.4f) else minOf(120.dp, height * 0.18f)))
                    Column(Modifier.fillMaxWidth().height(minOf(130.dp, height * 0.2f)), horizontalAlignment = Alignment.CenterHorizontally) { words() }
                    Spacer(Modifier.height(Tokens.gap))
                    list(Modifier.weight(1f).fillMaxWidth())
                }
            }
        }
    }
}

@Composable
private fun Sections(cards: BriefingCards?, shown: BriefingShown, parts: List<Part>, modifier: Modifier) {
    val state = rememberLazyListState()
    // What Aurora is talking about comes into view: the block that has just gained something.
    val sizes = parts.associateWith { part ->
        when (part) { Part.WEATHER -> 0; Part.EVENTS -> shown.events.size; Part.MAILS -> shown.mails.size; Part.TASKS -> shown.tasks.size }
    }
    val before = remember { mutableMapOf<Part, Int>() }
    LaunchedEffect(sizes) {
        val changed = parts.indexOfLast { before[it] != sizes[it] }
        before.clear(); before.putAll(sizes)
        if (changed < 0) return@LaunchedEffect
        delay(450) // once it has grown to its full height
        val info = state.layoutInfo
        val item = info.visibleItemsInfo.firstOrNull { it.index == changed }
        if (item == null) state.animateScrollToItem(changed)
        else {
            val hidden = item.offset + item.size - info.viewportEndOffset
            if (hidden > 0) state.animateScrollBy(minOf(hidden, item.offset).toFloat())
        }
    }
    // Rows scrolled out at the top fade away instead of being cut under Aurora's words.
    val fade = Modifier.graphicsLayer { compositingStrategy = CompositingStrategy.Offscreen }.drawWithContent {
        drawContent()
        if (state.canScrollBackward) drawRect(Brush.verticalGradient(listOf(Color.Transparent, Color.Black), endY = 28.dp.toPx()), blendMode = BlendMode.DstIn)
    }
    LazyColumn(modifier.then(fade), state = state, verticalArrangement = Arrangement.spacedBy(Tokens.gap)) {
        if (cards != null) parts.forEach { part ->
            item(key = part.name) {
                Appear {
                    when (part) {
                        Part.WEATHER -> WeatherBlock(cards)
                        Part.EVENTS -> Block("Appuntamenti", Icons.Rounded.CalendarMonth, cards.events.orEmpty().size) {
                            if (cards.events.orEmpty().isEmpty()) Line("Nessun appuntamento.")
                            cards.events.orEmpty().forEachIndexed { i, e ->
                                if (i in shown.events) Appear { Entry(e.title, listOfNotNull(e.`when`.ifBlank { null }, e.place).joinToString(" · ")) }
                            }
                        }
                        Part.MAILS -> Block("Email da leggere", Icons.Rounded.Mail, cards.mails.orEmpty().size) {
                            if (cards.mails.orEmpty().isEmpty()) Line("Nessuna email nuova.")
                            cards.mails.orEmpty().forEachIndexed { i, m ->
                                if (i in shown.mails) Appear { Entry(m.from, m.subject + if (m.needsReply) " · aspetta risposta" else "") }
                            }
                        }
                        Part.TASKS -> Block("In scadenza", Icons.Rounded.TaskAlt, cards.tasks.orEmpty().size) {
                            cards.tasks.orEmpty().forEachIndexed { i, t -> if (i in shown.tasks) Appear { Entry(t, "") } }
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun Appear(content: @Composable () -> Unit) {
    // Starts hidden and comes in once: each block and row slides up when Aurora gets to it.
    val visible = androidx.compose.runtime.remember { androidx.compose.animation.core.MutableTransitionState(false) }
    visible.targetState = true
    AnimatedVisibility(visible, enter = fadeIn(tween(400)) + expandVertically(tween(300)) + slideInVertically(tween(400)) { it / 4 }) { content() }
}

@Composable
private fun Block(title: String, icon: ImageVector, count: Int, content: @Composable ColumnScope.() -> Unit) {
    Column(
        Modifier.fillMaxWidth().clip(RoundedCornerShape(CleanRadius)).background(CleanCard)
            .border(1.dp, CleanBorder, RoundedCornerShape(CleanRadius)).padding(16.dp).animateContentSize(),
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Icon(icon, null, tint = Tokens.violetLight, modifier = Modifier.size(18.dp))
            Spacer(Modifier.width(9.dp))
            Text(title, style = MaterialTheme.typography.titleSmall, modifier = Modifier.weight(1f))
            if (count > 0) Text("$count", style = MaterialTheme.typography.labelMedium, color = Faint)
        }
        content()
    }
}

@Composable
private fun WeatherBlock(cards: BriefingCards) {
    val w = cards.weather ?: return
    Column(
        Modifier.fillMaxWidth().clip(RoundedCornerShape(CleanRadius)).background(CleanCard)
            .border(1.dp, CleanBorder, RoundedCornerShape(CleanRadius)).padding(16.dp),
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            val kind = Weather.kind(w.code)
            Icon(weatherIcon(kind, true), null, tint = weatherTint(kind, true), modifier = Modifier.size(32.dp))
            Spacer(Modifier.width(12.dp))
            Text("${w.now}°", style = MaterialTheme.typography.headlineMedium)
            Spacer(Modifier.width(12.dp))
            Column(Modifier.weight(1f)) {
                Text(w.condition.replaceFirstChar { it.uppercase() }, style = MaterialTheme.typography.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text(listOfNotNull(
                    w.place,
                    if (w.min != null && w.max != null) "${w.min}° / ${w.max}°" else null,
                    w.rain?.let { "pioggia $it%" },
                ).joinToString(" · "), style = MaterialTheme.typography.bodySmall, color = Faint, maxLines = 2, overflow = TextOverflow.Ellipsis)
            }
        }
    }
}

@Composable
private fun Entry(title: String, detail: String) {
    Column(Modifier.fillMaxWidth().padding(top = 8.dp).clip(RoundedCornerShape(12.dp)).background(CleanInner).padding(horizontal = 12.dp, vertical = 9.dp)) {
        Text(title, style = MaterialTheme.typography.labelLarge, maxLines = 2, overflow = TextOverflow.Ellipsis)
        if (detail.isNotBlank()) Text(detail, style = MaterialTheme.typography.bodySmall, color = Secondary, maxLines = 2, overflow = TextOverflow.Ellipsis)
    }
}

@Composable
private fun Line(text: String) {
    Text(text, style = MaterialTheme.typography.bodySmall, color = Secondary, modifier = Modifier.padding(top = 8.dp))
}
