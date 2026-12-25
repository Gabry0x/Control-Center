package com.pcc.app.features.auroraos

import android.Manifest
import android.content.Context
import android.content.pm.PackageManager
import android.net.Uri
import android.provider.OpenableColumns
import android.webkit.MimeTypeMap
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.InsertDriveFile
import androidx.compose.material.icons.rounded.PhotoCamera
import androidx.compose.material.icons.rounded.Upload
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import androidx.core.content.FileProvider
import com.pcc.app.LocalContainer
import com.pcc.app.ui.components.HudLabel
import com.pcc.app.ui.components.PccCard
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.commands.DocumentsController
import com.pcc.core.commands.DocumentsUiState
import com.pcc.core.commands.UploadItem
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.ByteArrayOutputStream
import java.io.File
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter

/** The two ways of bringing a file in: the phone's picker and the camera. */
internal class UploadLaunchers(val pickFiles: () -> Unit, val takePhoto: () -> Unit, val problem: String?)

@Composable
internal fun rememberUploadLaunchers(): UploadLaunchers {
    val dc = LocalContainer.current.documents
    val context = LocalContext.current.applicationContext
    var problem by rememberSaveable { mutableStateOf<String?>(null) }
    // Saved: the screen may be rebuilt while the camera is open.
    var shot by rememberSaveable { mutableStateOf<String?>(null) }

    val files = rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { uris ->
        problem = null
        if (uris.isNotEmpty()) dc.offerUpload(uris.map { itemOf(context, it) })
    }
    val camera = rememberLauncherForActivityResult(ActivityResultContracts.TakePicture()) { ok ->
        val file = shot?.let(::File)
        if (ok && file != null && file.length() > 0) {
            val name = "Foto " + LocalDateTime.now().format(DateTimeFormatter.ofPattern("yyyy-MM-dd HH.mm.ss")) + ".jpg"
            dc.offerUpload(listOf(UploadItem(name, file.length()) { withContext(Dispatchers.IO) { file.readBytes() } }))
        }
    }
    fun open() {
        runCatching {
            val folder = File(context.cacheDir, "uploads").apply { mkdirs() }
            // Only the last photo is kept on the phone.
            folder.listFiles()?.forEach { it.delete() }
            val file = File(folder, "foto-${System.currentTimeMillis()}.jpg")
            shot = file.absolutePath
            camera.launch(FileProvider.getUriForFile(context, context.packageName + ".updates", file))
        }.onFailure { problem = "Non riesco ad aprire la fotocamera" }
    }
    val permission = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        if (granted) open() else problem = "Senza il permesso della fotocamera non posso scattare"
    }
    return UploadLaunchers(
        pickFiles = { runCatching { files.launch(arrayOf("application/*", "text/*", "image/*")) }.onFailure { problem = "Non riesco ad aprire i file" } },
        takePhoto = {
            problem = null
            if (ContextCompat.checkSelfPermission(context, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED) open()
            else permission.launch(Manifest.permission.CAMERA)
        },
        problem = problem,
    )
}

/** Name and size as the provider gives them; the bytes are read only when the file is sent. */
private fun itemOf(context: Context, uri: Uri): UploadItem {
    var name: String? = null
    var size = 0L
    runCatching {
        context.contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE), null, null, null)?.use {
            if (it.moveToFirst()) { name = it.getString(0); size = it.getLong(1) }
        }
    }
    var shown = name ?: "documento"
    if (!shown.contains('.')) MimeTypeMap.getSingleton().getExtensionFromMimeType(context.contentResolver.getType(uri))?.let { shown = "$shown.$it" }
    return UploadItem(shown, size) { withContext(Dispatchers.IO) { readUpTo(context, uri) } }
}

/** Stops past the limit also when the provider did not say the size. */
private fun readUpTo(context: Context, uri: Uri): ByteArray {
    val out = ByteArrayOutputStream()
    val input = runCatching { context.contentResolver.openInputStream(uri) }.getOrNull() ?: throw IllegalArgumentException("non riesco a leggerlo")
    input.use {
        val buffer = ByteArray(64 * 1024)
        while (true) {
            val n = it.read(buffer)
            if (n < 0) break
            out.write(buffer, 0, n)
            require(out.size() <= DocumentsController.MAX_UPLOAD) { "è troppo grande (massimo 20 MB)" }
        }
    }
    return out.toByteArray()
}

@Composable
internal fun UploadCard(state: DocumentsUiState, upload: UploadLaunchers) {
    PccCard(Modifier.fillMaxWidth()) {
        HudLabel("Carica sul PC")
        val progress = state.uploading
        if (progress != null) {
            Text("Sto caricando ${progress.number} di ${progress.total}", style = MaterialTheme.typography.bodyMedium)
            if (progress.total > 1) LinearProgressIndicator(progress = { (progress.number - 1f) / progress.total }, modifier = Modifier.fillMaxWidth().padding(vertical = 6.dp))
            else LinearProgressIndicator(Modifier.fillMaxWidth().padding(vertical = 6.dp))
            Text(progress.name, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
            return@PccCard
        }
        Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            UploadButton("Scegli file", Icons.Rounded.Upload, Modifier.weight(1f), upload.pickFiles)
            UploadButton("Scatta foto", Icons.Rounded.PhotoCamera, Modifier.weight(1f), upload.takePhoto)
        }
        Text("PDF, Word, Excel, testo e foto, fino a 20 MB.", style = MaterialTheme.typography.bodySmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.padding(top = 8.dp))
        upload.problem?.let { Text(it, color = Tokens.warn, style = MaterialTheme.typography.bodySmall) }
    }
}

@Composable
private fun UploadButton(label: String, icon: ImageVector, modifier: Modifier, onClick: () -> Unit) {
    Surface(
        onClick = onClick, modifier = modifier.heightIn(min = 92.dp), shape = RoundedCornerShape(14.dp),
        color = Tokens.violet.copy(alpha = 0.12f), border = BorderStroke(1.5.dp, Tokens.violet),
    ) {
        Column(Modifier.padding(12.dp), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.Center) {
            Icon(icon, null, tint = Tokens.violetLight, modifier = Modifier.size(28.dp))
            Text(label, style = MaterialTheme.typography.titleSmall, modifier = Modifier.padding(top = 8.dp))
        }
    }
}

@Composable
internal fun RecentUploads(state: DocumentsUiState) {
    val dc = LocalContainer.current.documents
    if (state.recent.isEmpty()) return
    HudLabel("Caricati di recente")
    state.recent.forEach { f ->
        Row(Modifier.fillMaxWidth().heightIn(min = 48.dp).clickable(role = Role.Button) { dc.choose(f) }.padding(horizontal = 4.dp), verticalAlignment = Alignment.CenterVertically) {
            Icon(Icons.AutoMirrored.Rounded.InsertDriveFile, null, tint = Tokens.cyan, modifier = Modifier.size(20.dp))
            Column(Modifier.weight(1f).padding(start = 10.dp)) {
                Text(f.name, style = MaterialTheme.typography.bodyLarge, maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text(f.place, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
        }
    }
}

/** Name and folder on the PC, asked before anything is sent. */
@OptIn(ExperimentalMaterial3Api::class, ExperimentalLayoutApi::class)
@Composable
internal fun UploadSheet(state: DocumentsUiState) {
    val container = LocalContainer.current
    val dc = container.documents
    if (state.toUpload.isEmpty()) return
    val muted = MaterialTheme.colorScheme.onSurfaceVariant
    val sheet = rememberModalBottomSheetState(skipPartiallyExpanded = true)
    val shape = RoundedCornerShape(Tokens.radiusM)
    ModalBottomSheet(onDismissRequest = dc::cancelUpload, sheetState = sheet) {
        Column(Modifier.verticalScroll(rememberScrollState()).padding(horizontal = 18.dp).navigationBarsPadding().padding(bottom = 16.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp)) {
            Text("Carica sul PC", style = MaterialTheme.typography.titleLarge)
            remember(state.toUpload) { state.toUpload.map { "${it.name} · ${readableSize(it.size)}" } }.forEach {
                Text(it, style = MaterialTheme.typography.bodyMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
            if (state.toUpload.size == 1) OutlinedTextField(state.uploadName, dc::setUploadName, label = { Text("Nome") }, singleLine = true,
                modifier = Modifier.fillMaxWidth(), shape = shape)
            HudLabel("Cartella sul PC")
            if (state.folders.isEmpty()) Text("Nessuna cartella autorizzata: aggiungine una in File → Cartelle autorizzate.",
                style = MaterialTheme.typography.bodySmall, color = Tokens.warn)
            else FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                state.folders.forEach { f -> FilterChip(selected = state.uploadFolder == f.name, onClick = { dc.setUploadFolder(f.name) }, label = { Text(f.name) }) }
            }
            OutlinedTextField(state.uploadSubfolder, dc::setUploadSubfolder, label = { Text("Sottocartella (facoltativa)") }, singleLine = true,
                modifier = Modifier.fillMaxWidth(), shape = shape)
            Text("Il file resta sul tuo PC e non va online. Se il nome esiste già, ne creo una copia numerata.",
                style = MaterialTheme.typography.bodySmall, color = muted)
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedButton(onClick = dc::cancelUpload, modifier = Modifier.weight(1f).heightIn(min = 48.dp)) { Text("Annulla") }
                Button(onClick = { container.scope.launch { dc.upload() } }, enabled = state.uploadFolder.isNotBlank() && state.uploading == null,
                    modifier = Modifier.weight(2f).heightIn(min = 48.dp)) { Text("Carica") }
            }
        }
    }
}

private fun readableSize(bytes: Long): String = when {
    bytes >= 1024 * 1024 -> "%.1f MB".format(bytes / (1024f * 1024f))
    else -> "${maxOf(1, bytes / 1024)} KB"
}
