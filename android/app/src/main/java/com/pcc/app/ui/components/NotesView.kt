package com.pcc.app.ui.components

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.Refresh
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.home.GraphNode
import com.pcc.core.home.NoteGraph

private val Faint = Color(0xFF9AA3B8)

private fun areaName(area: String) = com.pcc.core.commands.MemoryArea.of(area).label

/**
 * The "Note" tab: Aurora's notes as a graph, filtered by area; a tap on a note lights up its links and shows its text
 * ([text], null while it is read) with the notes it is connected to. With [list] the tab has a second view, "Elenco":
 * the same notes one under the other, to read, correct and delete them.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun NotesView(
    graph: NoteGraph?, message: String?, selected: String?, text: String?,
    onSelect: (String?) -> Unit, onRefresh: () -> Unit, modifier: Modifier = Modifier,
    list: (@Composable () -> Unit)? = null,
) {
    var listed by rememberSaveable { mutableStateOf(false) }
    // A note asked for from elsewhere (the Home widget) is shown on the graph.
    LaunchedEffect(selected) { if (selected != null) listed = false }
    var area by remember { mutableStateOf<String?>(null) }
    val shown = remember(graph, area) { graph?.only(area) }
    val node = graph?.nodes?.firstOrNull { it.id == selected }
    Column(modifier.fillMaxSize().padding(horizontal = Tokens.pad)) {
        Row(Modifier.padding(top = 12.dp), verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text("Note di Aurora", style = MaterialTheme.typography.headlineSmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text(if (listed) "Quello che ricorda: tocca una nota" else graph?.let { "${it.nodes.size} note · tocca un nodo" } ?: "Il grafo della memoria", style = MaterialTheme.typography.bodySmall, color = Faint)
            }
            if (!listed) IconButton(onClick = onRefresh) { Icon(Icons.Rounded.Refresh, "Aggiorna", tint = Faint) }
        }
        if (list != null) Row(Modifier.padding(top = 8.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Chip("Grafo", null, !listed) { if (listed) { listed = false; onRefresh() } }
            Chip("Elenco", null, listed) { listed = true; onSelect(null) }
        }
        if (listed && list != null) {
            Column(Modifier.fillMaxWidth().weight(1f).verticalScroll(rememberScrollState()).padding(vertical = Tokens.gap),
                verticalArrangement = Arrangement.spacedBy(Tokens.gap)) { list() }
            return@Column
        }
        if (graph != null && graph.nodes.isNotEmpty()) {
            val areas = remember(graph) { graph.nodes.map { it.area }.distinct().sorted() }
            Row(Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()).padding(vertical = 8.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Chip("Tutte", null, area == null) { area = null }
                areas.forEach { a -> Chip(areaName(a), areaColor(a), area == a) { area = if (area == a) null else a; onSelect(null) } }
            }
        }
        BoxWithConstraints(Modifier.fillMaxWidth().weight(1f).padding(bottom = 12.dp)) {
            val wide = maxWidth >= 700.dp
            val picture: @Composable (Modifier) -> Unit = { m ->
                Box(m.clip(RoundedCornerShape(CleanRadius)).auroraSky().border(1.dp, CleanBorder, RoundedCornerShape(CleanRadius)),
                    contentAlignment = Alignment.Center) {
                    when {
                        shown == null -> Text(message ?: "In attesa del PC…", style = MaterialTheme.typography.bodyMedium, color = Faint, modifier = Modifier.padding(24.dp))
                        shown.nodes.isEmpty() -> Text("Nessuna nota: di' ad Aurora «ricordati che…».", style = MaterialTheme.typography.bodyMedium, color = Faint, modifier = Modifier.padding(24.dp))
                        else -> NoteGraphView(shown, Modifier.fillMaxSize(), selected, onSelect)
                    }
                }
            }
            val panel: @Composable (GraphNode, Modifier) -> Unit = { n, m -> NotePanel(n, graph!!, text, onSelect, m) }
            if (wide) Row(Modifier.fillMaxSize()) {
                picture(Modifier.weight(1f).fillMaxHeight())
                if (node != null) { Spacer(Modifier.width(12.dp)); panel(node, Modifier.width(300.dp).fillMaxHeight()) }
            } else {
                val room = maxHeight
                Column(Modifier.fillMaxSize()) {
                    picture(Modifier.weight(1f).fillMaxWidth())
                    if (node != null) { Spacer(Modifier.height(10.dp)); panel(node, Modifier.fillMaxWidth().heightIn(max = room * 0.45f)) }
                }
            }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun NotePanel(node: GraphNode, graph: NoteGraph, text: String?, onSelect: (String?) -> Unit, modifier: Modifier) {
    Column(
        modifier.clip(RoundedCornerShape(CleanRadius)).background(CleanCard).border(1.dp, CleanBorder, RoundedCornerShape(CleanRadius))
            .verticalScroll(rememberScrollState()).padding(16.dp),
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text(node.title, style = MaterialTheme.typography.titleMedium)
                Text(areaName(node.area), style = MaterialTheme.typography.labelMedium, color = areaColor(node.area))
            }
            IconButton(onClick = { onSelect(null) }, modifier = Modifier.size(32.dp)) { Icon(Icons.Rounded.Close, "Chiudi", Modifier.size(18.dp), tint = Faint) }
        }
        Spacer(Modifier.height(8.dp))
        Text(text ?: "Leggo la nota…", style = MaterialTheme.typography.bodyMedium, color = Color(0xFFB8C0D0))
        val near = graph.neighbours(node.id).mapNotNull { id -> graph.nodes.firstOrNull { it.id == id } }.sortedBy { it.title }
        if (near.isNotEmpty()) {
            Spacer(Modifier.height(12.dp))
            Text("Collegata a", style = MaterialTheme.typography.labelMedium, color = Faint)
            Spacer(Modifier.height(6.dp))
            FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                near.forEach { Chip(it.title, areaColor(it.area), false) { onSelect(it.id) } }
            }
        }
    }
}

@Composable
private fun Chip(label: String, dot: Color?, selected: Boolean, onClick: () -> Unit) {
    Row(
        Modifier.clip(CircleShape).background(if (selected) Tokens.violet.copy(alpha = 0.28f) else CleanInner)
            .border(1.dp, if (selected) Tokens.violetLight else CleanBorder, CircleShape).clickable(onClick = onClick).padding(horizontal = 12.dp, vertical = 7.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        if (dot != null) { StatusDot(dot); Spacer(Modifier.width(6.dp)) }
        Text(label, style = MaterialTheme.typography.labelMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
    }
}
