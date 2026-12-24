package com.pcc.app.features.auroraos

import android.Manifest
import android.content.pm.PackageManager
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.camera.core.CameraSelector
import androidx.camera.core.ExperimentalGetImage
import androidx.camera.core.ImageAnalysis
import androidx.camera.core.ImageProxy
import androidx.camera.core.Preview
import androidx.camera.lifecycle.ProcessCameraProvider
import androidx.camera.view.PreviewView
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Add
import androidx.compose.material.icons.rounded.Kitchen
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material3.AlertDialog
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
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.TextRange
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.TextFieldValue
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.content.ContextCompat
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.google.android.gms.tasks.Tasks
import com.google.mlkit.vision.barcode.BarcodeScannerOptions
import com.google.mlkit.vision.barcode.BarcodeScanning
import com.google.mlkit.vision.barcode.common.Barcode
import com.google.mlkit.vision.common.InputImage
import com.google.mlkit.vision.text.TextRecognition
import com.google.mlkit.vision.text.latin.TextRecognizerOptions
import com.pcc.app.ui.components.OsActions
import com.pcc.app.LocalContainer
import com.pcc.app.ui.components.HudLabel
import com.pcc.app.ui.components.PccCard
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.commands.FridgeController
import com.pcc.core.commands.FridgeItemInfo
import com.pcc.core.commands.FridgeKind
import com.pcc.core.commands.ScanStep
import kotlinx.coroutines.launch
import java.util.concurrent.Executors

/**
 * Frigo in the Aurora OS tab: the expiry dates of the food in the fridge. «Scansiona» opens the camera, which reads the
 * barcode (name of the product, asked to the PC) and the printed date, in any order and on any side of the package,
 * all on the phone with ML Kit (no AI, nothing sent but the barcode). The list lives on the PC, in Aurora's memory
 * folder: Aurora answers «cosa scade prima?» and removes what you tell her is finished.
 */
@Composable
fun FridgeSection(online: Boolean) {
    val fc = LocalContainer.current.fridge
    val state by fc.state.collectAsStateWithLifecycle()
    val context = LocalContext.current
    var denied by remember { mutableStateOf(false) }
    val askCamera = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { ok ->
        denied = !ok
        if (ok) fc.startScan()
    }

    LaunchedEffect(online) { if (online) fc.load() }
    CloseScanOnLeave()
    // Declared after the tab's own back, so it wins: «indietro» closes the camera and shows the list again.
    BackHandler(enabled = state.scan != null) { fc.cancelScan() }

    if (!online) {
        Text(FridgeController.NO_PC + ".", color = MaterialTheme.colorScheme.onSurfaceVariant)
        return
    }
    if (state.busy) LinearProgressIndicator(Modifier.fillMaxWidth())
    state.error?.let { Text(it, color = Tokens.warn, style = MaterialTheme.typography.bodyMedium) }
    state.notice?.let { n ->
        Row(Modifier.fillMaxWidth().background(Tokens.ok.copy(alpha = 0.12f), RoundedCornerShape(Tokens.radiusS)).padding(horizontal = 12.dp, vertical = 6.dp),
            verticalAlignment = Alignment.CenterVertically) {
            Text(n, modifier = Modifier.weight(1f), style = MaterialTheme.typography.bodyMedium)
            IconButton(onClick = fc::dismissNotice) { Icon(Icons.Rounded.Close, "Chiudi") }
        }
    }

    if (state.scan != null) ScanCard() else OsActions {
        Button(onClick = {
            if (ContextCompat.checkSelfPermission(context, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED) fc.startScan()
            else askCamera.launch(Manifest.permission.CAMERA)
        }, modifier = Modifier.weight(2f).heightIn(min = 52.dp)) {
            Icon(Icons.Rounded.Kitchen, null, modifier = Modifier.size(20.dp))
            Text("Scansiona confezione", modifier = Modifier.padding(start = 8.dp))
        }
        OutlinedButton(onClick = fc::newItem, modifier = Modifier.weight(1f).heightIn(min = 52.dp)) {
            Icon(Icons.Rounded.Add, null, modifier = Modifier.size(18.dp))
            Text("A mano", modifier = Modifier.padding(start = 6.dp))
        }
    }
    if (denied) Text("Senza fotocamera puoi aggiungere a mano, o dirlo ad Aurora: «ho messo in frigo la mozzarella, scade il 28».",
        color = Tokens.warn, style = MaterialTheme.typography.bodySmall)

    if (state.loaded && state.items.isEmpty() && state.scan == null)
        Text("Il frigo è vuoto. Scansiona una confezione, o dillo ad Aurora.", color = MaterialTheme.colorScheme.onSurfaceVariant)
    Group("Scaduti", state.expired, Tokens.danger)
    Group("In scadenza", state.soon, Tokens.warn)
    Group("Più avanti", state.later, Tokens.cyan)
    if (state.items.isNotEmpty()) Text("Chiedi ad Aurora «cosa scade prima?». Quando finisci qualcosa tocca «Finito» o dille «ho finito il latte».",
        style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)

    state.edit?.let { EditDialog() }
}

@Composable
private fun Group(title: String, items: List<FridgeItemInfo>, color: Color) {
    if (items.isEmpty()) return
    val fc = LocalContainer.current.fridge
    val scope = LocalContainer.current.scope // a request goes on if the screen is left
    PccCard(Modifier.fillMaxWidth()) {
        HudLabel("$title · ${items.size}", color = color)
        items.forEach { i ->
            Row(Modifier.fillMaxWidth().heightIn(min = 52.dp).clickable { fc.editItem(i) }.padding(vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
                Box(Modifier.size(10.dp).background(color, CircleShape))
                Column(Modifier.weight(1f).padding(start = 10.dp)) {
                    Text(i.name, style = MaterialTheme.typography.bodyLarge, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    Text(i.`when` + if (FridgeKind.of(i.kind) == FridgeKind.BEST_BEFORE) " · preferibilmente" else "",
                        style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
                TextButton(onClick = { scope.launch { fc.finished(i) } }) { Text("Finito") }
            }
        }
    }
}

/**
 * The fridge scanner over any screen (Aurora's fridge button, «Aurora, scansiona una confezione»): asks for the camera
 * the first time, closes by itself when the food is saved or the scan cancelled, then [onClosed] gets «Segnato …».
 */
@Composable
fun FridgeScanDialog(onClosed: (String?) -> Unit) {
    val fc = LocalContainer.current.fridge
    val state by fc.state.collectAsStateWithLifecycle()
    val context = LocalContext.current
    var started by remember { mutableStateOf(false) }
    val askCamera = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { ok ->
        if (ok) { fc.startScan(); started = true } else onClosed("Senza fotocamera puoi dirlo ad Aurora: «ho messo in frigo la mozzarella, scade il 28».")
    }
    CloseScanOnLeave()
    LaunchedEffect(Unit) {
        if (ContextCompat.checkSelfPermission(context, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED) { fc.startScan(); started = true }
        else askCamera.launch(Manifest.permission.CAMERA)
    }
    LaunchedEffect(started, state.scan == null) {
        if (started && state.scan == null) { onClosed(state.notice); fc.dismissNotice() }
    }
    if (state.scan == null) return
    androidx.compose.ui.window.Dialog(onDismissRequest = fc::cancelScan,
        properties = androidx.compose.ui.window.DialogProperties(usePlatformDefaultWidth = false)) {
        Column(Modifier.fillMaxWidth().padding(12.dp).background(MaterialTheme.colorScheme.surface, RoundedCornerShape(Tokens.radiusM))
            .verticalScroll(rememberScrollState()).padding(8.dp)) {
            state.error?.let { Text(it, color = Tokens.warn, style = MaterialTheme.typography.bodyMedium) }
            ScanCard()
        }
    }
}

/**
 * The scanner belongs to the screen that opened it: leaving that screen closes it, so coming back shows the list and
 * not the camera again. Turning the phone only rebuilds the screen, and the scan goes on.
 */
@Composable
private fun CloseScanOnLeave() {
    val fc = LocalContainer.current.fridge
    val activity = LocalContext.current as? android.app.Activity
    DisposableEffect(Unit) {
        onDispose { if (activity?.isChangingConfigurations != true) fc.cancelScan() }
    }
}

/** The expiry date written by hand on the number keyboard: the «/» go in by themselves, the cursor stays at the end. */
@Composable
private fun DateField(value: String, onChange: (String) -> Unit) {
    var field by remember { mutableStateOf(TextFieldValue(value, TextRange(value.length))) }
    if (field.text != value) field = TextFieldValue(value, TextRange(value.length))
    OutlinedTextField(
        field,
        { new ->
            val text = FridgeController.formatTyping(field.text, new.text)
            field = if (text == new.text) new else TextFieldValue(text, TextRange(text.length))
            if (text != value) onChange(text)
        },
        label = { Text("Scade il (gg/mm/aaaa)") }, singleLine = true,
        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number), modifier = Modifier.fillMaxWidth(),
    )
}

@Composable
private fun ScanCard() {
    val fc = LocalContainer.current.fridge
    val state by fc.state.collectAsStateWithLifecycle()
    val scope = LocalContainer.current.scope // a request goes on if the screen is left
    val d = state.scan ?: return
    var typed by remember { mutableStateOf("") }

    PccCard(Modifier.fillMaxWidth()) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            HudLabel("Scansione", Modifier.weight(1f))
            IconButton(onClick = fc::cancelScan) { Icon(Icons.Rounded.Close, "Annulla") }
        }
        if (d.step != ScanStep.REVIEW && !d.manualDate) {
            Box(Modifier.fillMaxWidth().aspectRatio(4f / 3f).clipToBounds().background(Color.Black, RoundedCornerShape(Tokens.radiusM))) {
                CameraReader(
                    onBarcode = { code -> scope.launch { fc.onBarcode(code) } },
                    onText = { text, lines -> fc.onText(text, lines) },
                )
                Text(d.hint, color = Color.White, fontWeight = FontWeight.SemiBold,
                    modifier = Modifier.align(Alignment.BottomCenter).fillMaxWidth().background(Color.Black.copy(alpha = 0.55f)).padding(10.dp))
            }
        }

        Text(d.hint, style = MaterialTheme.typography.titleSmall, color = Tokens.violetLight, modifier = Modifier.padding(top = 8.dp))
        if (d.lookingUp) Text("Cerco il nome del prodotto…", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        if (d.unknownProduct) Text("Prodotto non trovato nel database: scrivi tu il nome.", style = MaterialTheme.typography.bodySmall, color = Tokens.warn)
        OutlinedTextField(d.name, { v -> fc.updateScan { it.copy(name = v) } }, label = { Text("Cos'è") }, singleLine = true,
            placeholder = { Text("es. latte, mozzarella") }, modifier = Modifier.fillMaxWidth())

        if (d.manualDate) {
            DateField(typed) { typed = it }
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Button(onClick = { fc.setScanDate(typed) }, enabled = typed.isNotBlank()) { Text("Usa questa data") }
                TextButton(onClick = { fc.retryDate(manual = false) }) { Text("Torna alla fotocamera") }
            }
        } else if (d.date != null) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(FridgeController.spoken(d.date!!) + " (" + d.date!!.format(FridgeController.TYPED) + ")",
                    style = MaterialTheme.typography.bodyLarge, modifier = Modifier.weight(1f))
                TextButton(onClick = { fc.retryDate() }) { Text("Rileggi") }
                TextButton(onClick = { typed = d.date!!.format(FridgeController.TYPED); fc.retryDate(manual = true) }) { Text("Correggi") }
            }
        } else TextButton(onClick = { typed = ""; fc.retryDate(manual = true) }) { Text("Non la legge? Scrivila a mano") }

        Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            FridgeKind.entries.forEach { k -> FilterChip(selected = d.kind == k, onClick = { fc.updateScan { it.copy(kind = k) } }, label = { Text(k.label) }) }
        }
        if (d.barcode == null && !d.skipBarcode) TextButton(onClick = { fc.updateScan { it.copy(skipBarcode = true) } }) { Text("Non ha codice a barre") }
        Button(onClick = { scope.launch { fc.saveScan() } }, enabled = d.date != null && d.name.isNotBlank() && !state.busy,
            modifier = Modifier.fillMaxWidth().heightIn(min = 52.dp)) { Text("Salva nel frigo") }
    }
}

/**
 * The back camera with ML Kit on every frame (only the latest one is kept, so a slow phone skips frames instead of
 * queueing them): barcodes (EAN/UPC of food) and printed text. Everything stays on the phone.
 */
@Composable
private fun CameraReader(onBarcode: (String) -> Unit, onText: (String, List<Pair<String, Int>>) -> Unit) {
    val context = LocalContext.current
    val owner = LocalLifecycleOwner.current
    val barcodeCb by rememberUpdatedState(onBarcode)
    val textCb by rememberUpdatedState(onText)
    val executor = remember { Executors.newSingleThreadExecutor() }
    val barcodes = remember {
        BarcodeScanning.getClient(BarcodeScannerOptions.Builder()
            .setBarcodeFormats(Barcode.FORMAT_EAN_13, Barcode.FORMAT_EAN_8, Barcode.FORMAT_UPC_A, Barcode.FORMAT_UPC_E).build())
    }
    val texts = remember { TextRecognition.getClient(TextRecognizerOptions.DEFAULT_OPTIONS) }
    // COMPATIBLE (a TextureView) stays inside its box: the default SurfaceView, cropped to fill it, can draw over the
    // close button and the page's «indietro», leaving no way out of the camera.
    val previewView = remember {
        PreviewView(context).apply {
            implementationMode = PreviewView.ImplementationMode.COMPATIBLE
            scaleType = PreviewView.ScaleType.FILL_CENTER
        }
    }

    DisposableEffect(owner) {
        val future = ProcessCameraProvider.getInstance(context)
        future.addListener({
            val provider = future.get()
            val preview = Preview.Builder().build().also { it.setSurfaceProvider(previewView.surfaceProvider) }
            val analysis = ImageAnalysis.Builder().setBackpressureStrategy(ImageAnalysis.STRATEGY_KEEP_ONLY_LATEST).build()
            analysis.setAnalyzer(executor) { proxy -> analyze(proxy, barcodes, texts, { barcodeCb(it) }, { t, l -> textCb(t, l) }) }
            runCatching {
                provider.unbindAll()
                provider.bindToLifecycle(owner, CameraSelector.DEFAULT_BACK_CAMERA, preview, analysis)
            }
        }, ContextCompat.getMainExecutor(context))
        onDispose {
            runCatching { future.get().unbindAll() }
            barcodes.close()
            texts.close()
            executor.shutdown()
        }
    }
    AndroidView({ previewView }, Modifier.fillMaxSize())
}

@androidx.annotation.OptIn(ExperimentalGetImage::class)
private fun analyze(
    proxy: ImageProxy,
    barcodes: com.google.mlkit.vision.barcode.BarcodeScanner,
    texts: com.google.mlkit.vision.text.TextRecognizer,
    onBarcode: (String) -> Unit,
    onText: (String, List<Pair<String, Int>>) -> Unit,
) {
    val media = proxy.image ?: run { proxy.close(); return }
    val input = InputImage.fromMediaImage(media, proxy.imageInfo.rotationDegrees)
    val b = barcodes.process(input)
    val t = texts.process(input)
    Tasks.whenAllComplete(b, t).addOnCompleteListener {
        try {
            if (b.isSuccessful) b.result.firstNotNullOfOrNull { it.rawValue?.takeIf { v -> FridgeController.isBarcode(v) } }?.let(onBarcode)
            if (t.isSuccessful && t.result.text.isNotBlank()) {
                val lines = t.result.textBlocks.flatMap { it.lines }.map { it.text to (it.boundingBox?.height() ?: 0) }
                onText(t.result.text, lines)
            }
        } finally {
            proxy.close()
        }
    }
}

@Composable
private fun EditDialog() {
    val fc = LocalContainer.current.fridge
    val state by fc.state.collectAsStateWithLifecycle()
    val scope = LocalContainer.current.scope // a request goes on if the screen is left
    val e = state.edit ?: return
    val item = state.items.firstOrNull { it.id == e.id }
    AlertDialog(
        onDismissRequest = fc::closeEdit,
        title = { Text(if (e.id == null) "Aggiungi al frigo" else "Modifica") },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedTextField(e.name, { v -> fc.updateEdit { it.copy(name = v) } }, label = { Text("Cos'è") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                DateField(e.date) { v -> fc.updateEdit { it.copy(date = v) } }
                FridgeKind.entries.forEach { k ->
                    FilterChip(selected = e.kind == k, onClick = { fc.updateEdit { it.copy(kind = k) } }, label = { Text(k.label) })
                }
                state.error?.let { Text(it, color = Tokens.warn, style = MaterialTheme.typography.bodySmall) }
            }
        },
        confirmButton = { Button(onClick = { scope.launch { fc.saveEdit() } }, enabled = !state.busy) { Text("Salva") } },
        dismissButton = {
            Row {
                if (item != null) TextButton(onClick = { scope.launch { fc.finished(item) } }) { Text("Finito", color = Tokens.danger) }
                TextButton(onClick = fc::closeEdit) { Text("Annulla") }
            }
        },
    )
}
