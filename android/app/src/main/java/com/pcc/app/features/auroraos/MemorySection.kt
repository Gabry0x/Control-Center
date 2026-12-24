package com.pcc.app.features.auroraos

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.ArrowBack
import androidx.compose.material.icons.rounded.Add
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.Search
import androidx.compose.material.icons.rounded.Sync
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.AssistChip
import androidx.compose.material3.Button
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.text.withStyle
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.ui.components.OsActions
import com.pcc.app.LocalContainer
import com.pcc.app.ui.components.HudLabel
import com.pcc.app.ui.components.PccCard
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.commands.MemoryArea
import com.pcc.core.commands.MemoryController
import com.pcc.core.commands.MemoryNote
import com.pcc.core.commands.NoteStatus
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

/**
 * Memoria in the Aurora OS tab: Aurora's notes (files in her memory folder on the PC, maybe on Google Drive), searched,
 * opened, written, linked with [[Titolo]], and what she learned by herself reviewed. Aurora does the same from plain
 * words: «ricordati che…», «cosa sai del mio contratto?».
 */
@Composable
fun MemorySection(online: Boolean) {
    val mc = LocalContainer.current.memory
    val state by mc.state.collectAsStateWithLifecycle()
    var reviewing by rememberSaveable { mutableStateOf(false) }

    LaunchedEffect(state.query, state.area, online) { if (online) { delay(300); mc.load() } }
    BackHandler(enabled = state.open != null || state.draft != null || reviewing) {
        if (state.open != null || state.draft != null) mc.close() else reviewing = false
    }

    if (!online) {
        Text("Collega il PC: la memoria di Aurora sta nella sua cartella sul PC.", color = MaterialTheme.colorScheme.onSurfaceVariant)
        return
    }
    if (state.busy) LinearProgressIndicator(Modifier.fillMaxWidth())
    state.error?.let { Text(it, color = Tokens.warn, style = MaterialTheme.typography.bodyMedium) }
    state.notice?.let { n ->
        Row(Modifier.fillMaxWidth().background(Tokens.ok.copy(alpha = 0.12f), RoundedCornerShape(Tokens.radiusS)).padding(horizontal = 12.dp, vertical = 6.dp),
            verticalAlignment = Alignment.CenterVertically) {
            Text(n, modifier = Modifier.weight(1f), style = MaterialTheme.typography.bodyMedium)
            IconButton(onClick = mc::dismissNotice) { Icon(Icons.Rounded.Close, "Chiudi") }
        }
    }
    when {
        state.draft != null -> NoteEditor()
        state.open != null -> NoteView(state.open!!)
        reviewing -> ReviewView(onBack = { reviewing = false })
        else -> NotesList(onReview = { reviewing = true })
    }
}

private fun statusLook(status: String): Pair<Color, Color> = when (status) {
    NoteStatus.TEMPORARY.wire -> Tokens.warn.copy(alpha = 0.16f) to Tokens.warn
    NoteStatus.TO_VERIFY.wire -> Tokens.danger.copy(alpha = 0.14f) to Tokens.danger
    else -> Tokens.ok.copy(alpha = 0.14f) to Tokens.ok
}

@Composable
private fun StatusBadge(status: String) {
    val (bg, fg) = statusLook(status)
    Text(NoteStatus.of(status).label, color = fg, style = MaterialTheme.typography.labelSmall,
        modifier = Modifier.background(bg, RoundedCornerShape(999.dp)).padding(horizontal = 8.dp, vertical = 2.dp))
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun NotesList(onReview: () -> Unit) {
    val mc = LocalContainer.current.memory
    val state by mc.state.collectAsStateWithLifecycle()
    val scope = LocalContainer.current.scope // a request goes on if the screen is left
    OutlinedTextField(
        value = state.query, onValueChange = mc::setQuery, modifier = Modifier.fillMaxWidth(), singleLine = true,
        placeholder = { Text("Cerca nella memoria, es. «affitto»") },
        leadingIcon = { Icon(Icons.Rounded.Search, null, tint = Tokens.violetLight) },
        trailingIcon = { if (state.query.isNotEmpty()) IconButton(onClick = { mc.setQuery("") }) { Icon(Icons.Rounded.Close, "Svuota") } },
        shape = RoundedCornerShape(Tokens.radiusM),
    )
    FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
        MemoryArea.entries.forEach { a -> FilterChip(selected = state.area == a, onClick = { mc.setArea(a) }, label = { Text(a.label) }) }
    }
    val toReview = state.status?.toReview ?: 0
    if (toReview > 0) Row(
        Modifier.fillMaxWidth().background(Tokens.warn.copy(alpha = 0.12f), RoundedCornerShape(Tokens.radiusS)).clickable(onClick = onReview)
            .heightIn(min = 48.dp).padding(horizontal = 14.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Text(if (toReview == 1) "Aurora ha imparato una cosa da sola: controllala" else "Aurora ha imparato $toReview cose da sola: controllale",
            modifier = Modifier.weight(1f), style = MaterialTheme.typography.bodyMedium)
        Text("Rivedi", color = Tokens.warn, fontWeight = FontWeight.Medium)
    }
    if (state.loaded && state.notes.isEmpty()) Text(
        if (state.query.isBlank()) "Nessuna nota in quest'area. Aurora salva qui quello che le chiedi di ricordare." else "Nessuna nota trovata.",
        color = MaterialTheme.colorScheme.onSurfaceVariant)
    state.notes.forEach { n -> NoteCard(n) { scope.launch { mc.open(n.id) } } }
    Row(verticalAlignment = Alignment.CenterVertically) {
        Text(state.status?.let(MemoryController::syncLine) ?: "", style = MaterialTheme.typography.bodySmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.weight(1f))
        IconButton(onClick = { scope.launch { mc.sync() } }) { Icon(Icons.Rounded.Sync, "Rileggi la cartella") }
    }
    OsActions {
        Button(onClick = mc::newNote, modifier = Modifier.weight(1f).heightIn(min = 52.dp)) {
            Icon(Icons.Rounded.Add, null, modifier = Modifier.size(18.dp))
            Text("Nuova nota", modifier = Modifier.padding(start = 6.dp))
        }
    }
    Text("Puoi anche dirlo ad Aurora: «ricordati che la palestra ora è alle 19», «cosa sai del mio contratto d'affitto?».",
        style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
}

@Composable
private fun NoteCard(n: MemoryNote, onClick: () -> Unit) {
    PccCard(Modifier.fillMaxWidth().clickable(onClick = onClick)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(n.title, style = MaterialTheme.typography.bodyLarge, fontWeight = FontWeight.Medium, modifier = Modifier.weight(1f),
                maxLines = 2, overflow = TextOverflow.Ellipsis)
            StatusBadge(n.status)
        }
        Text(MemoryController.meta(n), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant,
            maxLines = 1, overflow = TextOverflow.Ellipsis)
        if (n.excerpt.isNotBlank()) Text(n.excerpt, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant,
            maxLines = 3, overflow = TextOverflow.Ellipsis)
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun NoteView(n: MemoryNote) {
    val mc = LocalContainer.current.memory
    val scope = LocalContainer.current.scope // a request goes on if the screen is left
    var deleting by remember { mutableStateOf(false) }
    TextButton(onClick = mc::close) {
        Icon(Icons.AutoMirrored.Rounded.ArrowBack, null, modifier = Modifier.size(18.dp))
        Text("Memoria", modifier = Modifier.padding(start = 6.dp))
    }
    PccCard(Modifier.fillMaxWidth()) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(n.title, style = MaterialTheme.typography.titleLarge, modifier = Modifier.weight(1f))
            StatusBadge(n.status)
        }
        Text(MemoryController.meta(n), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
    }
    PccCard(Modifier.fillMaxWidth()) {
        HudLabel("Testo")
        // [[links]] in cyan; tap the chips below to follow them.
        Text(buildAnnotatedString {
            MemoryController.linkParts(n.text).forEach { (t, link) ->
                if (link) withStyle(SpanStyle(color = Tokens.cyan)) { append("[[$t]]") } else append(t)
            }
        }, style = MaterialTheme.typography.bodyMedium)
    }
    if (n.links.isNotEmpty() || n.backlinks.isNotEmpty() || n.missingLinks.isNotEmpty() || n.source != null) PccCard(Modifier.fillMaxWidth()) {
        HudLabel("Collegamenti")
        FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            n.links.forEach { l -> AssistChip(onClick = { scope.launch { mc.open(l.id) } }, label = { Text("→ ${l.title}") }) }
            n.backlinks.forEach { l -> AssistChip(onClick = { scope.launch { mc.open(l.id) } }, label = { Text("← ${l.title}") }) }
            n.missingLinks.forEach { t -> AssistChip(onClick = { scope.launch { mc.follow(t) } }, label = { Text("+ $t") }) }
        }
        if (n.missingLinks.isNotEmpty()) Text("«+» = nota non ancora scritta: toccala per crearla.", style = MaterialTheme.typography.bodySmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant)
        n.source?.let { Text("Fonte: $it", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant) }
    }
    Text("È un file di testo nella cartella della memoria di Aurora: lo puoi aprire anche da lì. Aurora lo usa solo quando la richiesta c'entra.",
        style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        OutlinedButton(onClick = { deleting = true }, modifier = Modifier.heightIn(min = 48.dp)) { Text("Elimina", color = Tokens.danger) }
        if (n.learned || n.status == NoteStatus.TO_VERIFY.wire)
            OutlinedButton(onClick = { scope.launch { mc.confirm(n.id) } }, modifier = Modifier.heightIn(min = 48.dp)) { Text("Giusto") }
        Button(onClick = { mc.edit(n) }, modifier = Modifier.heightIn(min = 48.dp)) { Text("Modifica") }
    }
    if (deleting) AlertDialog(
        onDismissRequest = { deleting = false },
        title = { Text("Eliminare la nota?") },
        text = { Text("«${n.title}» viene cancellata dalla cartella della memoria (anche da Drive, se è lì). Aurora non la ricorderà più.") },
        confirmButton = { Button(onClick = { deleting = false; scope.launch { mc.delete(n.id) } }) { Text("Elimina") } },
        dismissButton = { TextButton(onClick = { deleting = false }) { Text("Annulla") } },
    )
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun NoteEditor() {
    val mc = LocalContainer.current.memory
    val state by mc.state.collectAsStateWithLifecycle()
    val scope = LocalContainer.current.scope // a request goes on if the screen is left
    val d = state.draft ?: return
    TextButton(onClick = mc::close) {
        Icon(Icons.AutoMirrored.Rounded.ArrowBack, null, modifier = Modifier.size(18.dp))
        Text(if (d.id == null) "Annulla" else "Annulla le modifiche", modifier = Modifier.padding(start = 6.dp))
    }
    PccCard(Modifier.fillMaxWidth()) {
        OutlinedTextField(d.title, { v -> mc.updateDraft { it.copy(title = v.take(100)) } }, label = { Text("Titolo") }, singleLine = true,
            modifier = Modifier.fillMaxWidth(), shape = RoundedCornerShape(Tokens.radiusM))
        HudLabel("Area")
        FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            MemoryArea.choosable.forEach { a -> FilterChip(selected = d.area == a, onClick = { mc.updateDraft { it.copy(area = a) } }, label = { Text(a.label) }) }
        }
        HudLabel("Stato")
        FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            NoteStatus.entries.forEach { s -> FilterChip(selected = d.status == s, onClick = { mc.updateDraft { it.copy(status = s) } }, label = { Text(s.label) }) }
        }
        if (d.status == NoteStatus.TEMPORARY) {
            OutlinedTextField(d.expires.orEmpty(), { v -> mc.updateDraft { it.copy(expires = v.filter { c -> c.isDigit() || c == '-' }.take(10).ifEmpty { null }) } },
                label = { Text("Vale fino al (AAAA-MM-GG, vuoto = 7 giorni)") }, singleLine = true, modifier = Modifier.fillMaxWidth(),
                shape = RoundedCornerShape(Tokens.radiusM))
            Text("Dopo quella data la nota va in archivio (non viene cancellata).", style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
        OutlinedTextField(d.text, { v -> mc.updateDraft { it.copy(text = v.take(4000)) } }, label = { Text("Testo") }, minLines = 6,
            modifier = Modifier.fillMaxWidth().padding(top = 6.dp), shape = RoundedCornerShape(Tokens.radiusM))
        Text("Per collegare un'altra nota scrivi il suo titolo tra doppie quadre, es. [[Casa]].", style = MaterialTheme.typography.bodySmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant)
    }
    Button(onClick = { scope.launch { mc.save() } }, enabled = !state.busy && d.title.isNotBlank() && d.text.isNotBlank(),
        modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp)) { Text("Salva") }
}

@Composable
private fun ReviewView(onBack: () -> Unit) {
    val mc = LocalContainer.current.memory
    val state by mc.state.collectAsStateWithLifecycle()
    val scope = LocalContainer.current.scope // a request goes on if the screen is left
    var deleting by remember { mutableStateOf<MemoryNote?>(null) }
    LaunchedEffect(Unit) { mc.loadReview() }
    TextButton(onClick = onBack) {
        Icon(Icons.AutoMirrored.Rounded.ArrowBack, null, modifier = Modifier.size(18.dp))
        Text("Memoria", modifier = Modifier.padding(start = 6.dp))
    }
    Text("Cosa ha imparato Aurora", style = MaterialTheme.typography.titleLarge)
    Text("Le cose che Aurora ha capito da sola parlando con te, o che ha segnato da verificare. Confermale, correggile o cancellale: " +
        "quelle non confermate contano meno col tempo.", style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
    if (state.review.isEmpty()) Text("Niente da rivedere.", color = MaterialTheme.colorScheme.onSurfaceVariant)
    state.review.forEach { n ->
        PccCard(Modifier.fillMaxWidth()) {
            Text(n.title, style = MaterialTheme.typography.bodyLarge, fontWeight = FontWeight.Medium)
            Text(n.excerpt, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
            Text(MemoryController.meta(n), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            Row(horizontalArrangement = Arrangement.spacedBy(6.dp), modifier = Modifier.padding(top = 6.dp)) {
                OutlinedButton(onClick = { scope.launch { mc.confirm(n.id) } }, modifier = Modifier.weight(1f).heightIn(min = 44.dp)) { Text("Giusto", color = Tokens.ok) }
                OutlinedButton(onClick = { scope.launch { mc.open(n.id); mc.state.value.open?.let(mc::edit) } },
                    modifier = Modifier.weight(1f).heightIn(min = 44.dp)) { Text("Correggi") }
                OutlinedButton(onClick = { deleting = n }, modifier = Modifier.weight(1f).heightIn(min = 44.dp)) { Text("Cancella", color = Tokens.danger) }
            }
        }
    }
    deleting?.let { n ->
        AlertDialog(
            onDismissRequest = { deleting = null },
            title = { Text("Cancellare?") },
            text = { Text("Aurora dimentica «${n.title}».") },
            confirmButton = { Button(onClick = { deleting = null; scope.launch { mc.delete(n.id) } }) { Text("Cancella") } },
            dismissButton = { TextButton(onClick = { deleting = null }) { Text("Annulla") } },
        )
    }
}
