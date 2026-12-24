package com.pcc.app.features.auroraos

import androidx.activity.compose.BackHandler
import android.graphics.BitmapFactory
import android.util.LruCache
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.ArrowUpward
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.ContentCopy
import androidx.compose.material.icons.rounded.Delete
import androidx.compose.material.icons.automirrored.rounded.DriveFileMove
import androidx.compose.material.icons.rounded.Edit
import androidx.compose.material.icons.rounded.Folder
import androidx.compose.material.icons.rounded.FolderOpen
import androidx.compose.material.icons.automirrored.rounded.InsertDriveFile
import androidx.compose.material.icons.rounded.AutoAwesome
import androidx.compose.material.icons.rounded.Collections
import androidx.compose.material.icons.rounded.Image
import androidx.compose.material.icons.rounded.Lock
import androidx.compose.material.icons.automirrored.rounded.OpenInNew
import androidx.compose.material.icons.rounded.Search
import androidx.compose.material.icons.rounded.Summarize
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.ui.components.OsActions
import com.pcc.app.LocalContainer
import com.pcc.app.ui.components.HudLabel
import com.pcc.app.ui.components.PccCard
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.commands.DocumentsController
import com.pcc.core.commands.FileChangeKind
import com.pcc.core.commands.FileKind
import com.pcc.core.commands.FileSearchController
import com.pcc.core.commands.FoundFile
import com.pcc.core.commands.SearchFolders
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.withContext
import kotlinx.coroutines.launch

/**
 * File in the Aurora OS tab: search the PC's authorised folders by name and content (the text is read on the PC and
 * shown only here), open a result, and change it when the user turned changes on (the PC asks confirmation each time).
 * Aurora does the same from plain words: «cercami la bolletta della luce».
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun FilesSection(online: Boolean, onAnalyze: (FoundFile) -> Unit = {}) {
    val c = LocalContainer.current
    val fc = c.files
    val state by fc.state.collectAsStateWithLifecycle()
    val scope = LocalContainer.current.scope // a request goes on if the screen is left
    var showFolders by remember { mutableStateOf(false) }

    LaunchedEffect(online) { if (online) fc.loadFolders() }
    LaunchedEffect(state.query, state.kind, state.lastMonth, online) { if (online) { delay(350); fc.search() } }
    BackHandler(enabled = showFolders) { showFolders = false }

    if (!online) {
        Text("Collega il PC per cercare i file: l'indice e i file restano sul PC.", color = MaterialTheme.colorScheme.onSurfaceVariant)
        return
    }
    if (showFolders) {
        FoldersView(onBack = { showFolders = false })
        return
    }

    OutlinedTextField(
        value = state.query, onValueChange = fc::setQuery, modifier = Modifier.fillMaxWidth(),
        placeholder = { Text("Es. «bolletta luce dicembre»") }, singleLine = true,
        leadingIcon = { Icon(Icons.Rounded.Search, null, tint = Tokens.violetLight) },
        trailingIcon = { if (state.query.isNotEmpty()) IconButton(onClick = { fc.setQuery("") }) { Icon(Icons.Rounded.Close, "Svuota") } },
        keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search),
        keyboardActions = KeyboardActions(onSearch = { scope.launch { fc.search() } }),
        shape = RoundedCornerShape(Tokens.radiusM),
    )
    FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
        FileKind.entries.forEach { k -> FilterChip(selected = state.kind == k, onClick = { fc.setKind(k) }, label = { Text(k.label) }) }
        FilterChip(selected = state.lastMonth, onClick = { fc.setLastMonth(!state.lastMonth) }, label = { Text("Ultimo mese") })
    }
    if (state.busy) LinearProgressIndicator(Modifier.fillMaxWidth())
    state.error?.let { Text(it, color = Tokens.warn, style = MaterialTheme.typography.bodyMedium) }
    state.notice?.let { n ->
        Row(Modifier.fillMaxWidth().background(Tokens.ok.copy(alpha = 0.12f), RoundedCornerShape(Tokens.radiusS)).padding(horizontal = 12.dp, vertical = 6.dp),
            verticalAlignment = Alignment.CenterVertically) {
            Text(n, modifier = Modifier.weight(1f), style = MaterialTheme.typography.bodyMedium)
            if (state.folders?.options?.allowChanges == true) TextButton(onClick = { scope.launch { fc.undo() } }) { Text("Annulla ultima") }
            IconButton(onClick = fc::dismissNotice) { Icon(Icons.Rounded.Close, "Chiudi") }
        }
    }

    val folders = state.folders
    if (folders != null && folders.folders.isEmpty()) {
        PccCard(Modifier.fillMaxWidth()) {
            Text("Scegli dove Aurora può cercare", style = MaterialTheme.typography.titleMedium)
            Text("Cerca solo nelle cartelle che autorizzi, mai nell'intero disco. L'indice resta sul PC.",
                style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
            Button(onClick = { showFolders = true }, modifier = Modifier.padding(top = 8.dp).heightIn(min = 48.dp)) { Text("Scegli le cartelle") }
        }
    } else {
        val pictures = state.results.isNotEmpty() && state.results.all { it.picture }
        val similarTo = state.similarTo
        if (similarTo != null) Row(verticalAlignment = Alignment.CenterVertically) {
            HudLabel("${state.results.size} " + (if (pictures) "foto simili" else "file simili") + " a ${similarTo.name}", modifier = Modifier.weight(1f))
            TextButton(onClick = { scope.launch { fc.backToSearch() } }) { Text("Torna alla ricerca") }
        } else if (state.searched) HudLabel(
            if (pictures) "${state.results.size} foto · " + (if (state.results.any { it.foundIn == "meaning" }) "per significato" else "per nome")
            else "${state.results.size} file · nome e contenuto · " + (folders?.folders?.joinToString(", ") { it.name } ?: "cartelle autorizzate"),
        )
        if (state.searched && state.results.isEmpty() && similarTo == null) Text("Nessun file trovato. Prova altre parole o un altro filtro.", color = MaterialTheme.colorScheme.onSurfaceVariant)
        if (pictures) {
            // Photos as a grid of previews made on the PC (never stored on the phone).
            state.results.chunked(3).forEach { row ->
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    row.forEach { f -> PhotoTile(f, Modifier.weight(1f)) { fc.select(f) } }
                    repeat(3 - row.size) { Spacer(Modifier.weight(1f)) }
                }
            }
            if (state.results.any { it.foundIn == "meaning" }) Row(
                Modifier.fillMaxWidth().background(Tokens.cyan.copy(alpha = 0.10f), RoundedCornerShape(Tokens.radiusS)).padding(horizontal = 12.dp, vertical = 8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Icon(Icons.Rounded.AutoAwesome, null, tint = Tokens.cyan, modifier = Modifier.size(18.dp))
                Text("Trovate guardando le foto, non i nomi. Tutto sul PC.", color = Tokens.cyan, style = MaterialTheme.typography.bodySmall, modifier = Modifier.padding(start = 8.dp))
            }
        } else state.results.forEach { f -> ResultCard(f) { fc.select(f) } }
        OsActions {
            OutlinedButton(onClick = { showFolders = true }, modifier = Modifier.weight(1f).heightIn(min = 52.dp)) {
                Icon(Icons.Rounded.Folder, null, modifier = Modifier.size(18.dp))
                Text("Cartelle autorizzate" + (folders?.let { " (${it.folders.size})" } ?: ""), modifier = Modifier.padding(start = 6.dp))
            }
        }
        Text("Puoi anche chiederlo ad Aurora: «cercami il contratto d'affitto», «trovami le foto del mare».",
            style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
    }

    state.selected?.let { f ->
        FileActions(f, folders, meaningOn = folders?.options?.searchByMeaning == true,
            onDismiss = { fc.select(null) }, onAnalyze = { fc.select(null); onAnalyze(f) })
    }

    state.confirm?.let { message ->
        AlertDialog(
            onDismissRequest = { scope.launch { fc.confirm(false) } },
            title = { Text("Confermi?") },
            text = { Text(message) },
            confirmButton = { Button(onClick = { scope.launch { fc.confirm(true) } }) { Text("Sì, procedi") } },
            dismissButton = { TextButton(onClick = { scope.launch { fc.confirm(false) } }) { Text("Annulla") } },
        )
    }
}

private fun kindLook(ext: String): Pair<ImageVector, Color> = when (ext.lowercase()) {
    ".pdf" -> Icons.AutoMirrored.Rounded.InsertDriveFile to Tokens.danger
    ".xls", ".xlsx", ".ods", ".csv" -> Icons.AutoMirrored.Rounded.InsertDriveFile to Tokens.ok
    ".jpg", ".jpeg", ".png", ".gif", ".webp", ".heic" -> Icons.AutoMirrored.Rounded.InsertDriveFile to Tokens.violetLight
    else -> Icons.AutoMirrored.Rounded.InsertDriveFile to Tokens.cyan
}

/** Previews of found pictures, kept only in memory while the app runs. */
private val thumbs = LruCache<Long, ImageBitmap>(90)

/** The PC's small preview of a found picture; null while loading or when there is none. */
@Composable
private fun rememberThumb(f: FoundFile): ImageBitmap? {
    val fc = LocalContainer.current.files
    val bitmap by produceState<ImageBitmap?>(thumbs.get(f.id), f.id) {
        if (value == null && f.picture) {
            value = fc.thumbnail(f)?.let { b ->
                withContext(Dispatchers.Default) { runCatching { BitmapFactory.decodeByteArray(b, 0, b.size)?.asImageBitmap() }.getOrNull() }
            }?.also { thumbs.put(f.id, it) }
        }
    }
    return bitmap
}

@Composable
private fun Thumb(f: FoundFile, modifier: Modifier) {
    val bmp = rememberThumb(f)
    Box(modifier.background(Tokens.violet.copy(alpha = 0.14f)), contentAlignment = Alignment.Center) {
        if (bmp != null) Image(bmp, contentDescription = null, contentScale = ContentScale.Crop, modifier = Modifier.fillMaxSize())
        else Icon(Icons.Rounded.Image, null, tint = Tokens.violetLight, modifier = Modifier.size(24.dp))
    }
}

@Composable
private fun PhotoTile(f: FoundFile, modifier: Modifier, onClick: () -> Unit) {
    Column(modifier.clip(RoundedCornerShape(Tokens.radiusS)).background(MaterialTheme.colorScheme.surfaceVariant).clickable(onClickLabel = f.name, onClick = onClick)) {
        Thumb(f, Modifier.fillMaxWidth().aspectRatio(1f))
        Text(f.name, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1,
            overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(horizontal = 6.dp, vertical = 5.dp))
    }
}

@Composable
private fun ResultCard(f: FoundFile, onClick: () -> Unit) {
    val (icon, tint) = kindLook(f.extension)
    PccCard(Modifier.fillMaxWidth().clickable(onClick = onClick)) {
        Row(verticalAlignment = Alignment.Top) {
            if (f.picture) Thumb(f, Modifier.size(40.dp).clip(RoundedCornerShape(Tokens.radiusS)))
            else Box(Modifier.size(40.dp).background(tint.copy(alpha = 0.16f), RoundedCornerShape(Tokens.radiusS)), contentAlignment = Alignment.Center) {
                Icon(icon, null, tint = tint, modifier = Modifier.size(20.dp))
            }
            Column(Modifier.weight(1f).padding(start = 12.dp)) {
                Text(f.name, style = MaterialTheme.typography.bodyLarge, fontWeight = FontWeight.Medium, maxLines = 2, overflow = TextOverflow.Ellipsis)
                Text(listOf(f.place, f.modified.take(10), FileSearchController.size(f.size)).filter { it.isNotBlank() }.joinToString(" · "),
                    style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                Text(f.snippet ?: if (f.foundIn == "meaning") "Per significato" else "Nel nome", style = MaterialTheme.typography.bodySmall, color = Tokens.cyan, maxLines = 2, overflow = TextOverflow.Ellipsis)
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun FileActions(f: FoundFile, folders: SearchFolders?, meaningOn: Boolean, onDismiss: () -> Unit, onAnalyze: () -> Unit) {
    val fc = LocalContainer.current.files
    val scope = LocalContainer.current.scope // a request goes on if the screen is left
    val changes = folders?.options?.allowChanges == true
    var ask by remember { mutableStateOf<FileChangeKind?>(null) }
    var locked by remember { mutableStateOf(false) }

    ModalBottomSheet(onDismissRequest = onDismiss, sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)) {
        Column(Modifier.padding(horizontal = 16.dp).padding(bottom = 24.dp)) {
            if (f.picture) Thumb(f, Modifier.fillMaxWidth().height(200.dp).clip(RoundedCornerShape(Tokens.radiusM)))
            if (f.picture) Spacer(Modifier.height(10.dp))
            Text(f.name, style = MaterialTheme.typography.titleMedium)
            Text(f.place, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.padding(bottom = 8.dp))
            ActionRow(Icons.AutoMirrored.Rounded.OpenInNew, "Apri sul PC", null) { scope.launch { fc.open(f) } }
            ActionRow(Icons.Rounded.FolderOpen, "Mostra nella cartella", null) { scope.launch { fc.showInFolder(f) } }
            if (meaningOn) ActionRow(Icons.Rounded.Collections, if (f.picture) "Trova foto simili" else "Trova file simili", null, accent = true) {
                scope.launch { fc.similar(f) }
            }
            if (DocumentsController.canRead(f)) ActionRow(Icons.Rounded.Summarize, if (f.picture) "Descrivi, leggi il testo, domande" else "Riassumi, dati e scadenze, domande", null, onClick = onAnalyze)
            HorizontalDivider(Modifier.padding(vertical = 4.dp))
            listOf(FileChangeKind.RENAME to Icons.Rounded.Edit, FileChangeKind.MOVE to Icons.AutoMirrored.Rounded.DriveFileMove,
                FileChangeKind.COPY to Icons.Rounded.ContentCopy, FileChangeKind.RECYCLE to Icons.Rounded.Delete).forEach { (k, icon) ->
                ActionRow(icon, k.label, if (changes) null else "spento", dim = !changes) {
                    if (!changes) locked = true
                    else if (k == FileChangeKind.RECYCLE) scope.launch { fc.change(k, f) } else ask = k
                }
            }
            if (locked) Text("Le modifiche ai file sono spente: le accendi in «Cartelle autorizzate». Anche accese, il PC chiede conferma ogni volta.",
                style = MaterialTheme.typography.bodySmall, color = Tokens.warn, modifier = Modifier.padding(top = 6.dp))
        }
    }

    ask?.let { k ->
        var value by remember(k) { mutableStateOf(if (k == FileChangeKind.RENAME) f.name else f.place.split(" › ").joinToString("/")) }
        AlertDialog(
            onDismissRequest = { ask = null },
            title = { Text(if (k == FileChangeKind.RENAME) "Nuovo nome" else if (k == FileChangeKind.MOVE) "Sposta in" else "Copia in") },
            text = {
                Column {
                    OutlinedTextField(value, { value = it.take(300) }, singleLine = true, modifier = Modifier.fillMaxWidth())
                    if (k != FileChangeKind.RENAME) Text("Cartella autorizzata e sottocartelle, es. «${folders?.folders?.firstOrNull()?.name ?: "Documenti"}/Casa/2026». Le cartelle mancanti vengono create.",
                        style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.padding(top = 6.dp))
                }
            },
            confirmButton = { Button(onClick = { ask = null; scope.launch { fc.change(k, f, value) } }, enabled = value.isNotBlank()) { Text("Avanti") } },
            dismissButton = { TextButton(onClick = { ask = null }) { Text("Annulla") } },
        )
    }
}

@Composable
private fun ActionRow(icon: ImageVector, label: String, note: String?, dim: Boolean = false, accent: Boolean = false, onClick: () -> Unit) {
    val color = if (dim) Tokens.muted else if (accent) Tokens.violetLight else MaterialTheme.colorScheme.onSurface
    Row(Modifier.fillMaxWidth().heightIn(min = 48.dp).clickable(onClick = onClick).padding(horizontal = 6.dp), verticalAlignment = Alignment.CenterVertically) {
        Icon(icon, null, tint = color, modifier = Modifier.size(20.dp))
        Text(label, color = color, style = MaterialTheme.typography.bodyLarge, modifier = Modifier.weight(1f).padding(start = 12.dp))
        if (note != null) Row(verticalAlignment = Alignment.CenterVertically) {
            Icon(Icons.Rounded.Lock, null, tint = Tokens.muted, modifier = Modifier.size(14.dp))
            Text(note, color = Tokens.muted, style = MaterialTheme.typography.labelSmall, modifier = Modifier.padding(start = 4.dp))
        }
    }
}

/** Authorised folders: add (picker on the PC's folders), remove, switches, refresh, delete the index. */
@Composable
private fun FoldersView(onBack: () -> Unit) {
    val fc = LocalContainer.current.files
    val state by fc.state.collectAsStateWithLifecycle()
    val scope = LocalContainer.current.scope // a request goes on if the screen is left
    var removing by remember { mutableStateOf<String?>(null) }
    var enableChanges by remember { mutableStateOf(false) }
    var clearing by remember { mutableStateOf(false) }
    val folders = state.folders

    LaunchedEffect(Unit) {
        while (true) {
            fc.loadFolders()
            fc.loadMeaning()
            val busy = fc.state.value.folders?.folders?.any { it.state == "indexing" || it.state == "waiting" } == true ||
                fc.state.value.meaning?.let { m ->
                    (m.pullPercent ?: 100) < 100 || (m.modelReady && m.enabled && m.withVector < m.files) ||
                        (m.images.pullPercent ?: 100) < 100 || (m.images.active && m.images.seen < m.images.pictures)
                } == true
            delay(if (busy) 3_000 else 15_000)
        }
    }

    Row(verticalAlignment = Alignment.CenterVertically) {
        Text("Cartelle autorizzate", style = MaterialTheme.typography.titleLarge, modifier = Modifier.weight(1f))
        TextButton(onClick = onBack) { Text("Fatto") }
    }
    Text("Aurora cerca solo qui. L'indice resta sul PC e puoi cancellarlo quando vuoi: nessun file va su internet.",
        style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
    state.error?.let { Text(it, color = Tokens.warn, style = MaterialTheme.typography.bodyMedium) }
    state.notice?.let { Text(it, color = Tokens.ok, style = MaterialTheme.typography.bodyMedium) }

    folders?.folders?.forEach { f ->
        PccCard(Modifier.fillMaxWidth()) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Icon(Icons.Rounded.Folder, null, tint = Tokens.cyan)
                Column(Modifier.weight(1f).padding(start = 12.dp)) {
                    Text(f.name, style = MaterialTheme.typography.bodyLarge, fontWeight = FontWeight.Medium)
                    Text(FileSearchController.folderState(f), style = MaterialTheme.typography.bodySmall,
                        color = when (f.state) { "ready" -> Tokens.ok; "indexing", "waiting" -> Tokens.cyan; else -> Tokens.warn })
                    Text(f.path, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
                IconButton(onClick = { removing = f.id }) { Icon(Icons.Rounded.Close, "Togli ${f.name}") }
            }
        }
    }
    OutlinedButton(onClick = { scope.launch { fc.browse(null) } }, modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp)) { Text("Aggiungi una cartella del PC") }

    val o = folders?.options
    if (o != null) {
        HudLabel("Cosa può fare")
        Toggle("Cerca anche dentro i file", "Testo di PDF, Word, Excel, PowerPoint, testi e codice, letto sul PC", o.readContents) {
            scope.launch { fc.setOptions(o.copy(readContents = it)) }
        }
        Toggle("Modifiche ai file", "Rinomina, sposta, copia, cestino. Chiede sempre conferma", o.allowChanges) {
            if (it) enableChanges = true else scope.launch { fc.setOptions(o.copy(allowChanges = false)) }
        }
        Toggle("Aggiorna da solo", "Quando un file cambia in queste cartelle", o.autoUpdate) { scope.launch { fc.setOptions(o.copy(autoUpdate = it)) } }
        val m = state.meaning
        Toggle("Cerca anche per significato", m?.let(FileSearchController::meaningLine) ?: "Con EmbeddingGemma 2 sul PC: «corrente» trova anche la bolletta Enel", o.searchByMeaning) {
            scope.launch { fc.setOptions(o.copy(searchByMeaning = it)) }
        }
        if (m != null && FileSearchController.canDownloadMeaning(m)) OutlinedButton(onClick = { scope.launch { fc.downloadMeaningModel() } },
            modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp)) { Text("Scarica ${m.model} (0,35 GB, resta sul PC)") }
        Toggle("Cerca anche nelle immagini", m?.let(FileSearchController::picturesLine)
            ?: "Trova le foto da cosa mostrano. Le foto non lasciano mai il PC", o.imagesByMeaning) {
            scope.launch { fc.setPictures(it) }
        }
        if (m != null && o.imagesByMeaning) PicturesCard(m) { scope.launch { fc.downloadPicturesModel() } }
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            OutlinedButton(onClick = { scope.launch { fc.reindex() } }, modifier = Modifier.weight(1f).heightIn(min = 48.dp)) { Text("Aggiorna adesso") }
            OutlinedButton(onClick = { clearing = true }, modifier = Modifier.weight(1f).heightIn(min = 48.dp)) { Text("Cancella l'indice", color = Tokens.danger) }
        }
        if (folders.indexBytes > 0) Text("Indice sul PC: ${FileSearchController.size(folders.indexBytes)}", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
    }

    state.browse?.let { b ->
        AlertDialog(
            onDismissRequest = fc::closeBrowse,
            title = { Text(b.path?.substringAfterLast('\\')?.substringAfterLast('/')?.ifBlank { b.path } ?: "Scegli una cartella") },
            text = {
                Column(Modifier.heightIn(max = 420.dp).verticalScroll(rememberScrollState())) {
                    b.refusal?.let { Text(it, color = Tokens.warn, style = MaterialTheme.typography.bodySmall, modifier = Modifier.padding(bottom = 6.dp)) }
                    if (b.path != null) Row(Modifier.fillMaxWidth().heightIn(min = 44.dp).clickable { scope.launch { fc.browse(b.parent) } }, verticalAlignment = Alignment.CenterVertically) {
                        Icon(Icons.Rounded.ArrowUpward, null, modifier = Modifier.size(18.dp))
                        Text("Indietro", modifier = Modifier.padding(start = 10.dp))
                    }
                    b.dirs.forEach { d ->
                        Row(Modifier.fillMaxWidth().heightIn(min = 44.dp).clickable { scope.launch { fc.browse(d.path) } }, verticalAlignment = Alignment.CenterVertically) {
                            Icon(Icons.Rounded.Folder, null, tint = Tokens.cyan, modifier = Modifier.size(18.dp))
                            Text(d.name, modifier = Modifier.padding(start = 10.dp), maxLines = 1, overflow = TextOverflow.Ellipsis)
                        }
                    }
                    if (b.dirs.isEmpty()) Text("Nessuna sottocartella", color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
            },
            confirmButton = {
                Button(onClick = { b.path?.let { p -> scope.launch { fc.addFolder(p) } } }, enabled = b.path != null && b.refusal == null) { Text("Autorizza questa") }
            },
            dismissButton = { TextButton(onClick = fc::closeBrowse) { Text("Annulla") } },
        )
    }

    removing?.let { id ->
        val name = folders?.folders?.firstOrNull { it.id == id }?.name ?: ""
        AlertDialog(
            onDismissRequest = { removing = null },
            title = { Text("Non cercare più in «$name»?") },
            text = { Text("Aurora smette di cercare lì e la sua parte di indice viene cancellata. I file non vengono toccati.") },
            confirmButton = { Button(onClick = { removing = null; scope.launch { fc.removeFolder(id) } }) { Text("Togli") } },
            dismissButton = { TextButton(onClick = { removing = null }) { Text("Annulla") } },
        )
    }

    if (enableChanges) AlertDialog(
        onDismissRequest = { enableChanges = false },
        title = { Text("Accendere le modifiche ai file?") },
        text = { Text("Aurora e questa schermata potranno rinominare, spostare, copiare e mettere nel Cestino i file delle cartelle autorizzate. Il PC chiede conferma ogni volta; il Cestino è quello di Windows, quindi recuperabile.") },
        confirmButton = { Button(onClick = { enableChanges = false; folders?.options?.let { scope.launch { fc.setOptions(it.copy(allowChanges = true)) } } }) { Text("Accendi") } },
        dismissButton = { TextButton(onClick = { enableChanges = false }) { Text("Annulla") } },
    )

    if (clearing) AlertDialog(
        onDismissRequest = { clearing = false },
        title = { Text("Cancellare l'indice dei file?") },
        text = { Text("Il PC cancella l'indice e lo ricrea dalle cartelle autorizzate. I tuoi file non vengono toccati.") },
        confirmButton = { Button(onClick = { clearing = false; scope.launch { fc.clearIndex() } }) { Text("Cancella") } },
        dismissButton = { TextButton(onClick = { clearing = false }) { Text("Annulla") } },
    )
}

@Composable
private fun Toggle(title: String, note: String, checked: Boolean, onChange: (Boolean) -> Unit) {
    Row(Modifier.fillMaxWidth().padding(vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
        Column(Modifier.weight(1f)) {
            Text(title, style = MaterialTheme.typography.bodyLarge)
            Text(note, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
        Switch(checked = checked, onCheckedChange = onChange)
    }
}

/** EmbeddingGemma 2 740M: what it is, how far the PC got with the photos, and the one-model-at-a-time rule. */
@Composable
private fun PicturesCard(m: com.pcc.core.commands.MeaningInfo, onDownload: () -> Unit) {
    val p = m.images
    PccCard(Modifier.fillMaxWidth().border(1.dp, Tokens.violet, RoundedCornerShape(Tokens.radiusM))) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.size(40.dp).background(Tokens.violet.copy(alpha = 0.2f), RoundedCornerShape(Tokens.radiusS)), contentAlignment = Alignment.Center) {
                Icon(Icons.Rounded.Image, null, tint = Tokens.violetLight, modifier = Modifier.size(22.dp))
            }
            Column(Modifier.weight(1f).padding(start = 12.dp)) {
                Text("EmbeddingGemma 2 · 740M", style = MaterialTheme.typography.bodyLarge, fontWeight = FontWeight.Medium)
                Text("Sul PC con Ollama · 1,3 GB · legge testi e foto", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
        }
        FileSearchController.picturesProgress(m)?.let { progress ->
            Row(Modifier.fillMaxWidth().padding(top = 10.dp)) {
                Text("Foto guardate", style = MaterialTheme.typography.bodyMedium, modifier = Modifier.weight(1f))
                Text("%,d di %,d".format(java.util.Locale.ITALIAN, p.seen, p.pictures), style = MaterialTheme.typography.bodyMedium, color = Tokens.cyan)
            }
            LinearProgressIndicator(progress = { progress }, modifier = Modifier.fillMaxWidth().padding(top = 6.dp))
        }
        p.pullPercent?.takeIf { it < 100 && p.pullError == null }?.let { pct ->
            LinearProgressIndicator(progress = { pct / 100f }, modifier = Modifier.fillMaxWidth().padding(top = 10.dp))
        }
        if (p.waitingForDocuments) Text("In pausa: Gemma 3 4B sta leggendo un documento. Riparte da sola 2 minuti dopo.",
            style = MaterialTheme.typography.bodySmall, color = Tokens.warn,
            modifier = Modifier.padding(top = 10.dp).fillMaxWidth().background(Tokens.warn.copy(alpha = 0.12f), RoundedCornerShape(Tokens.radiusS)).padding(10.dp))
        Text("Un modello alla volta: prima di caricarne uno, Aurora scarica l'altro dalla memoria del PC. Ognuno si scarica da solo dopo 2 minuti di riposo.",
            style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.padding(top = 10.dp))
        if (FileSearchController.canDownloadPictures(m)) {
            Text("Per cercare nelle foto serve EmbeddingGemma 2 da 740M. Sostituisce quello da 270M anche per i testi.",
                style = MaterialTheme.typography.bodyMedium, modifier = Modifier.padding(top = 10.dp))
            Button(onClick = onDownload, modifier = Modifier.fillMaxWidth().padding(top = 8.dp).heightIn(min = 48.dp)) { Text("Scarica sul PC (1,3 GB)") }
        }
    }
}
