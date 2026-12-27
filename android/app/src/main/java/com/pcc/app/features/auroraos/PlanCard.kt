package com.pcc.app.features.auroraos

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.rounded.ChevronRight
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.style.TextOverflow
import com.pcc.app.ui.components.AuroraHologram
import com.pcc.app.ui.components.AuroraMode
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.CheckCircle
import androidx.compose.material.icons.rounded.RadioButtonUnchecked
import androidx.compose.material3.Button
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.style.TextDecoration
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.delay
import com.pcc.core.commands.PlansController
import com.pcc.core.commands.PlanSummary
import com.pcc.core.commands.PlanRunning
import com.pcc.core.commands.PlanFocus
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.runtime.setValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Box
import com.pcc.app.ui.components.HudLabel
import com.pcc.app.ui.components.PccCard
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.commands.PlanAppInfo
import com.pcc.core.commands.PlanMaterialInfo
import com.pcc.core.commands.PlanProposal
import com.pcc.core.commands.PlanRow

/** Two columns on a wide screen (tablet), one on a phone. */
@Composable
fun PlansColumns(main: @Composable () -> Unit, list: @Composable () -> Unit) {
    BoxWithConstraints(Modifier.fillMaxWidth()) {
        if (maxWidth >= 600.dp) Row(horizontalArrangement = Arrangement.spacedBy(Tokens.gap), verticalAlignment = Alignment.Top) {
            Box(Modifier.weight(1f)) { main() }
            Box(Modifier.weight(1f)) { list() }
        } else Column(verticalArrangement = Arrangement.spacedBy(Tokens.gap)) {
            main()
            list()
        }
    }
}

@Composable
fun PlanSummaryCard(p: PlanSummary) {
    PccCard(Modifier.fillMaxWidth()) {
        Text(p.title, style = MaterialTheme.typography.titleMedium)
        Text("${p.deadline} · ${p.done} di ${p.total} fatti", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        LinearProgressIndicator(progress = { if (p.total == 0) 0f else p.done.toFloat() / p.total }, modifier = Modifier.fillMaxWidth().padding(vertical = 6.dp))
        p.resume?.let { Text("Eri rimasto qui: $it", style = MaterialTheme.typography.bodySmall, color = Tokens.cyan) }
        p.rows.forEach { PlanRowLine(it) }
        PlanMaterials(p.materials)
    }
}

/** One line of a plan. The time sits under the title, so nothing overlaps with long words or large text. */
@Composable
fun PlanRowLine(row: PlanRow) {
    Row(Modifier.fillMaxWidth().padding(vertical = 4.dp), verticalAlignment = Alignment.Top) {
        Icon(if (row.done) Icons.Rounded.CheckCircle else Icons.Rounded.RadioButtonUnchecked, if (row.done) "Fatto" else null,
            tint = if (row.done) Tokens.ok else Tokens.violetLight, modifier = Modifier.padding(top = 2.dp).size(18.dp))
        Column(Modifier.weight(1f).padding(start = 10.dp)) {
            Text(row.title, style = MaterialTheme.typography.bodyMedium, textDecoration = if (row.done) TextDecoration.LineThrough else null)
            Text("${row.day} · ${row.time}", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            row.was?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = Tokens.warn) }
        }
    }
}

@Composable
fun PlanMaterials(materials: List<PlanMaterialInfo>) {
    if (materials.isEmpty()) return
    HudLabel("Cosa serve", Modifier.padding(top = 8.dp))
    materials.forEach { m ->
        Text((if (m.found) "✓ " else "• ") + m.name + (m.where?.let { " — $it" } ?: if (m.found) "" else " (non lo trovo)"),
            style = MaterialTheme.typography.bodySmall, color = if (m.found) MaterialTheme.colorScheme.onSurface else Tokens.warn)
    }
}

@Composable
private fun AppList(label: String, apps: List<PlanAppInfo>) {
    if (apps.isEmpty()) return
    HudLabel(label, Modifier.padding(top = 8.dp))
    apps.forEach { a ->
        Text(a.name + if (a.why.isBlank() || a.why == "file") "" else " · ${a.why}", style = MaterialTheme.typography.bodyMedium)
    }
}

/**
 * What Aurora is about to do, with "Vai", "Cambia" and "Annulla". [answer] is what happened once a button was pressed;
 * [active] is false for old cards in the chat (the conversation went on).
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun PlanProposalCard(
    proposal: PlanProposal, busy: Boolean, answer: String?, active: Boolean,
    onConfirm: () -> Unit, onChange: () -> Unit, onCancel: () -> Unit, modifier: Modifier = Modifier,
) {
    PccCard(modifier.fillMaxWidth()) {
        Text(proposal.title, style = MaterialTheme.typography.titleMedium)
        if (proposal.subtitle.isNotBlank()) Text(proposal.subtitle, style = MaterialTheme.typography.bodySmall, color = Tokens.cyan)
        proposal.rows.forEach { PlanRowLine(it) }
        AppList("Apro", proposal.open)
        AppList("Chiudo", proposal.close)
        AppList("Lascio stare", proposal.keep)
        PlanMaterials(proposal.materials)
        if (proposal.leftOut.isNotEmpty()) Text("Non ci sta: ${proposal.leftOut.joinToString(", ")}", color = Tokens.warn,
            style = MaterialTheme.typography.bodySmall, modifier = Modifier.padding(top = 8.dp))
        if (answer != null) Text(answer, style = MaterialTheme.typography.bodyMedium, color = Tokens.ok, modifier = Modifier.padding(top = 8.dp))
        else if (active) FlowRow(Modifier.fillMaxWidth().padding(top = 10.dp), horizontalArrangement = Arrangement.spacedBy(8.dp),
            verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Button(onClick = onConfirm, enabled = !busy, modifier = Modifier.heightIn(min = 48.dp)) { Text(proposal.confirm) }
            OutlinedButton(onClick = onChange, enabled = !busy, modifier = Modifier.heightIn(min = 48.dp)) { Text("Cambia") }
            TextButton(onClick = onCancel, enabled = !busy, modifier = Modifier.heightIn(min = 48.dp)) { Text("Annulla") }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun NextCard(next: PlanFocus, busy: Boolean, onStart: () -> Unit, onDone: () -> Unit, onPostpone: () -> Unit) {
    PccCard(Modifier.fillMaxWidth()) {
        HudLabel(if (next.now) "Adesso tocca a" else "Il prossimo")
        Text(next.title, style = MaterialTheme.typography.titleLarge, modifier = Modifier.padding(top = 4.dp))
        Text("${next.plan} · ${next.`when`}", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        FlowRow(Modifier.padding(top = 10.dp), horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Button(onClick = onStart, enabled = !busy, modifier = Modifier.heightIn(min = 48.dp)) { Text("Inizia") }
            OutlinedButton(onClick = onDone, enabled = !busy, modifier = Modifier.heightIn(min = 48.dp)) { Text("Fatto") }
            TextButton(onClick = onPostpone, enabled = !busy, modifier = Modifier.heightIn(min = 48.dp)) { Text("A domani") }
        }
    }
}

/** The running session: a countdown and what can be said about it, also as buttons. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun SessionCard(
    session: PlanRunning, canRestore: Boolean, busy: Boolean,
    onDone: () -> Unit, onMoreTime: () -> Unit, onStuck: () -> Unit, onStop: () -> Unit, onRestore: () -> Unit,
    onPause: () -> Unit = {}, onResume: () -> Unit = {},
) {
    var left by remember(session) { mutableIntStateOf(session.secondsLeft) }
    var rest by remember(session) { mutableIntStateOf(session.breakSecondsLeft) }
    LaunchedEffect(session) { while (!session.paused && left > 0) { delay(1000); left--; if (rest > 0) rest-- } }
    PccCard(Modifier.fillMaxWidth()) {
        HudLabel("Sessione in corso")
        Text(session.title, style = MaterialTheme.typography.titleLarge, modifier = Modifier.padding(top = 4.dp))
        Box(Modifier.align(Alignment.CenterHorizontally).padding(vertical = 12.dp), contentAlignment = Alignment.Center) {
            CircularProgressIndicator(progress = { if (session.minutes <= 0) 0f else (left / (session.minutes * 60f)).coerceIn(0f, 1f) },
                modifier = Modifier.size(150.dp), strokeWidth = 8.dp, color = Tokens.violetLight)
            Text(if (left > 0) PlansController.clock(left) else "Tempo finito", style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.SemiBold)
        }
        val breakLine = when {
            session.paused -> "In pausa: il tempo è fermo"
            rest > 0 -> "Pausa: si riprende tra ${PlansController.clock(rest)}"
            session.nextBreak != null -> "Prossima pausa alle ${session.nextBreak}" + if (session.end.isNotBlank()) " · finisci alle ${session.end}" else ""
            session.end.isNotBlank() -> "Finisci alle ${session.end}"
            else -> null
        }
        breakLine?.let {
            Text(it, style = MaterialTheme.typography.bodyMedium, color = if (session.paused || rest > 0) Tokens.cyan else MaterialTheme.colorScheme.onSurfaceVariant,
                modifier = Modifier.align(Alignment.CenterHorizontally).padding(bottom = 10.dp))
        }
        FlowRow(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.CenterHorizontally), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Button(onClick = onDone, enabled = !busy, modifier = Modifier.heightIn(min = 48.dp)) { Text("Fatto, avanti") }
            OutlinedButton(onClick = onMoreTime, enabled = !busy, modifier = Modifier.heightIn(min = 48.dp)) { Text("Mi serve più tempo") }
            OutlinedButton(onClick = if (session.paused) onResume else onPause, enabled = !busy, modifier = Modifier.heightIn(min = 48.dp)) {
                Text(if (session.paused) "Riprendo" else "Pausa")
            }
            OutlinedButton(onClick = onStuck, modifier = Modifier.heightIn(min = 48.dp)) { Text("Sono bloccato") }
            TextButton(onClick = onStop, enabled = !busy, modifier = Modifier.heightIn(min = 48.dp)) { Text("Voglio smettere") }
            if (canRestore) TextButton(onClick = onRestore, enabled = !busy, modifier = Modifier.heightIn(min = 48.dp)) { Text("Rimetti il PC come prima") }
        }
    }
}

/** "Facciamo questo": the button that starts working on a project, with Aurora's own hologram. */
@Composable
fun WorkButton(what: String, busy: Boolean, onClick: () -> Unit, modifier: Modifier = Modifier) {
    val shape = RoundedCornerShape(24.dp)
    Row(
        modifier.fillMaxWidth().clip(shape)
            .background(Brush.horizontalGradient(listOf(Color(0xFF2A1B5C), Color(0xFF10131F))))
            .border(1.dp, Tokens.violet, shape)
            .clickable(enabled = !busy, role = Role.Button, onClick = onClick)
            .heightIn(min = 92.dp).padding(start = 8.dp, end = 16.dp, top = 4.dp, bottom = 4.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        AuroraHologram(AuroraMode.SPEAKING, { 0f }, Modifier.size(84.dp))
        Column(Modifier.weight(1f).padding(start = 10.dp)) {
            Text("Facciamo questo", style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold, color = Color.White)
            Text(what, style = MaterialTheme.typography.bodySmall, color = Color(0xFFD9CCFF), maxLines = 2, overflow = TextOverflow.Ellipsis)
            Text("Preparo il PC", style = MaterialTheme.typography.bodySmall, color = Tokens.cyan, maxLines = 1)
        }
        Icon(Icons.Rounded.ChevronRight, null, tint = Tokens.cyan)
    }
}
