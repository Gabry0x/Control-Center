package com.pcc.app.features.auroraos

import android.Manifest
import android.annotation.SuppressLint
import android.app.Activity
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Matrix
import android.graphics.ImageDecoder
import android.media.ExifInterface
import android.net.Uri
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.provider.OpenableColumns
import android.speech.RecognizerIntent
import android.view.ViewGroup
import android.webkit.JavascriptInterface
import android.webkit.WebResourceRequest
import android.webkit.WebView
import android.webkit.WebViewClient
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Button
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import androidx.core.content.ContextCompat
import androidx.core.content.FileProvider
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import com.pcc.app.ui.components.OsActions
import com.pcc.app.LocalContainer
import com.pcc.app.ui.components.AuroraMode
import com.pcc.app.ui.components.HudLabel
import com.pcc.app.ui.components.LessonDock
import com.pcc.app.ui.components.PccCard
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put
import java.io.ByteArrayOutputStream
import java.io.File

/**
 * The page of Lezioni, seen only when the PC is not connected: with the PC there, the tile opens [LessonsScreen]
 * (university lessons written by the model on the PC, told by Aurora on the phone) directly.
 */
@Composable
fun LessonsSection(online: Boolean) {
    var open by rememberSaveable { mutableStateOf(false) }
    PccCard(Modifier.fillMaxWidth()) {
        Column {
            Text(if (online) "Chiedi una lezione, o dammi una foto o un documento da spiegare." else "Le lezioni stanno sul PC: collegalo per aprirle.",
                style = MaterialTheme.typography.bodyMedium)
        }
    }
    OsActions { Button(enabled = online, onClick = { open = true }, modifier = Modifier.weight(1f).heightIn(min = 52.dp)) { Text("Apri le lezioni") } }
    if (open && online) LessonsScreen { open = false }
}

/** What an upload from the page needs while the camera or the file picker is open. */
private class Upload(val id: String, val topic: String, val classmate: Boolean)

private const val MAX_PICTURE = 700_000
private const val MAX_FILE = 8 * 1024 * 1024
private const val PAGE = "file:///android_asset/lessons/index.html"

/**
 * The lessons page (assets/lessons) over the whole window, with Aurora's hologram and the sentence she is saying under
 * it. The page only draws: the PC, the voice, the microphone and the files are reached through [LessonBridge].
 */
@SuppressLint("SetJavaScriptEnabled")
@Composable
internal fun LessonsScreen(close: () -> Unit) {
    val container = LocalContainer.current
    val voice = container.jarvis.voice
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    var dock by remember { mutableStateOf(false) }
    var mode by remember { mutableStateOf(AuroraMode.STANDBY) }
    var sentence by remember { mutableStateOf("") }
    var script by remember { mutableStateOf("") }
    var web by remember { mutableStateOf<WebView?>(null) }
    var listening by remember { mutableStateOf<String?>(null) }
    var upload by remember { mutableStateOf<Upload?>(null) }

    fun done(id: String, ok: Boolean, value: String) {
        web?.evaluateJavascript("window.__done(${JsonPrimitive(id)},$ok,${JsonPrimitive(value)})", null)
    }

    suspend fun send(method: String, path: String, body: String?, timeoutMs: Long): String {
        val client = container.agent() ?: throw java.io.IOException("PC non collegato")
        return client.lessons(method, path, body, timeoutMs).toString()
    }

    fun answer(id: String, work: suspend () -> String) {
        scope.launch {
            try { done(id, true, work()) } catch (e: CancellationException) { throw e } catch (e: Exception) { done(id, false, e.message ?: "Non riuscito") }
        }
    }

    /** Sends the chosen photo or document to the PC, which makes a lesson that explains it. */
    fun explain(job: Upload, uri: Uri?, temp: File? = null) {
        upload = null
        if (uri == null) { temp?.delete(); done(job.id, true, ""); return }
        answer(job.id) {
            try {
                val body = withContext(Dispatchers.IO) {
                    val name = fileName(context, uri)
                    val type = context.contentResolver.getType(uri).orEmpty()
                    buildJsonObject {
                        put("topic", job.topic); put("classmate", job.classmate)
                        if (temp != null || type.startsWith("image/")) put("image", base64(smallJpeg(context, uri)))
                        else { put("file", base64(readLimited(context, uri))); put("name", name) }
                    }.toString()
                }
                send("POST", "", body, 180_000)
            } finally { temp?.delete() }
        }
    }

    val files = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri -> upload?.let { explain(it, uri) } }
    val shot = remember { File(context.cacheDir, "lessons/foto.jpg") }
    val camera = rememberLauncherForActivityResult(ActivityResultContracts.TakePicture()) { ok ->
        upload?.let { explain(it, if (ok) Uri.fromFile(shot) else null, shot) }
    }
    fun takePhoto() {
        shot.parentFile?.mkdirs()
        runCatching { camera.launch(FileProvider.getUriForFile(context, context.packageName + ".updates", shot)) }
            .onFailure { e -> upload?.let { done(it.id, false, "Non riesco ad aprire la fotocamera: ${e.message}") }; upload = null }
    }
    val permission = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        if (granted) takePhoto() else { upload?.let { done(it.id, false, "Senza il permesso della fotocamera non posso scattare") }; upload = null }
    }
    val dictation = rememberLauncherForActivityResult(ActivityResultContracts.StartActivityForResult()) { result ->
        val heard = if (result.resultCode == Activity.RESULT_OK) result.data?.getStringArrayListExtra(RecognizerIntent.EXTRA_RESULTS)?.firstOrNull() else null
        listening?.let { done(it, true, heard.orEmpty()) }
        listening = null
    }

    val bridge = remember {
        object : LessonBridge() {
            override fun onCall(id: String, method: String, path: String, body: String) = answer(id) {
                // A question is researched and written by the local model: on a slow PC it can take very long, and the PC
                // gives up only after three hours.
                send(method, path, body.ifEmpty { null }, if (path.endsWith("/ask")) 3 * 3_600_000L + 300_000 else 60_000)
            }
            override fun onSay(id: String, text: String, second: Boolean, upNext: String) =
                voice.speakLesson(text, second, upNext.ifEmpty { null }) { done(id, true, "") }
            override fun onStopSpeaking() = voice.stop()
            override fun onMode(showDock: Boolean, name: String, text: String, whole: String) {
                dock = showDock
                mode = when (name) { "speaking" -> AuroraMode.SPEAKING; "thinking" -> AuroraMode.THINKING; "listening" -> AuroraMode.LISTENING; else -> AuroraMode.STANDBY }
                sentence = text
                script = whole
                voice.holdSpeaking(name == "speaking")
            }
            override fun onClose() = close()
            override fun onKeepOn(on: Boolean) { web?.keepScreenOn = on }
            override fun onOpen(url: String) {
                if (url.startsWith("https://") || url.startsWith("http://"))
                    runCatching { context.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url))) }
            }
            override fun onListen(id: String) {
                listening = id
                val intent = Intent(RecognizerIntent.ACTION_RECOGNIZE_SPEECH)
                    .putExtra(RecognizerIntent.EXTRA_LANGUAGE_MODEL, RecognizerIntent.LANGUAGE_MODEL_FREE_FORM)
                    .putExtra(RecognizerIntent.EXTRA_LANGUAGE, "it-IT")
                    .putExtra(RecognizerIntent.EXTRA_PROMPT, "Fai la tua domanda")
                runCatching { dictation.launch(intent) }.onFailure { listening = null; done(id, false, "Questo dispositivo non ha il riconoscimento vocale: scrivi la domanda") }
            }
            override fun onUpload(id: String, kind: String, topic: String, classmate: Boolean) {
                upload = Upload(id, topic.take(500), classmate)
                if (kind == "camera") {
                    if (ContextCompat.checkSelfPermission(context, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED) takePhoto()
                    else permission.launch(Manifest.permission.CAMERA)
                } else {
                    runCatching {
                        files.launch(arrayOf("image/*", "application/pdf", "text/*", "application/msword", "application/rtf",
                            "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                            "application/vnd.openxmlformats-officedocument.presentationml.presentation",
                            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"))
                    }.onFailure { upload = null; done(id, false, "Non riesco ad aprire i file") }
                }
            }
        }
    }

    val owner = LocalLifecycleOwner.current
    DisposableEffect(owner) {
        val observer = LifecycleEventObserver { _, event ->
            // Out of sight: the lesson pauses. Opening the camera or the file picker is not leaving it.
            if (event == Lifecycle.Event.ON_STOP && upload == null && listening == null) web?.evaluateJavascript("window.__pause()", null)
        }
        owner.lifecycle.addObserver(observer)
        onDispose { owner.lifecycle.removeObserver(observer); voice.holdSpeaking(false); voice.stop() }
    }

    Dialog(onDismissRequest = {
        val page = web
        if (page == null) close() else page.evaluateJavascript("window.__back()") { if (it != "true") close() }
    }, properties = DialogProperties(usePlatformDefaultWidth = false, decorFitsSystemWindows = false)) {
        // The window reaches the edges of the screen: what is in it stays clear of the system bars, the cut-out and the
        // keyboard, so Aurora under the slide is never behind the navigation bar.
        Surface(Modifier.fillMaxSize()) {
            Column(Modifier.safeDrawingPadding()) {
                AndroidView(
                    modifier = Modifier.fillMaxWidth().weight(1f).clipToBounds(),
                    factory = { ctx ->
                        WebView(ctx).apply {
                            layoutParams = ViewGroup.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT)
                            setBackgroundColor(0xFF06050B.toInt())
                            settings.javaScriptEnabled = true // our own page from the app's assets only
                            settings.allowFileAccess = false
                            settings.allowContentAccess = false
                            settings.blockNetworkLoads = true
                            addJavascriptInterface(bridge, "Aurora")
                            // The page never goes anywhere else: the bridge stays with it.
                            webViewClient = object : WebViewClient() {
                                override fun shouldOverrideUrlLoading(view: WebView?, request: WebResourceRequest?) = true
                            }
                            loadUrl(PAGE)
                            web = this
                        }
                    },
                    onRelease = { web = null; it.destroy() },
                )
                if (dock) LessonDock(mode, sentence, script, { voice.level.value }, Modifier.fillMaxWidth().padding(bottom = 8.dp))
            }
        }
    }
}

/** What the page can ask the app. The calls arrive on a WebView thread and are run on the main one. */
private abstract class LessonBridge {
    private val main = Handler(Looper.getMainLooper())

    abstract fun onCall(id: String, method: String, path: String, body: String)
    abstract fun onSay(id: String, text: String, second: Boolean, upNext: String)
    abstract fun onStopSpeaking()
    abstract fun onMode(showDock: Boolean, name: String, text: String, whole: String)
    abstract fun onClose()
    abstract fun onKeepOn(on: Boolean)
    abstract fun onOpen(url: String)
    abstract fun onListen(id: String)
    abstract fun onUpload(id: String, kind: String, topic: String, classmate: Boolean)

    @JavascriptInterface fun call(id: String, method: String, path: String, body: String) { main.post { onCall(id, method, path, body) } }
    @JavascriptInterface fun say(id: String, text: String, second: Boolean, upNext: String) { main.post { onSay(id, text.take(2000), second, upNext.take(2000)) } }
    @JavascriptInterface fun stopSpeaking() { main.post { onStopSpeaking() } }
    @JavascriptInterface fun mode(showDock: Boolean, name: String, text: String, whole: String) { main.post { onMode(showDock, name, text, whole.take(8000)) } }
    @JavascriptInterface fun close() { main.post { onClose() } }
    @JavascriptInterface fun keepOn(on: Boolean) { main.post { onKeepOn(on) } }
    @JavascriptInterface fun open(url: String) { main.post { onOpen(url) } }
    @JavascriptInterface fun listen(id: String) { main.post { onListen(id) } }
    @JavascriptInterface fun upload(id: String, kind: String, topic: String, classmate: Boolean) { main.post { onUpload(id, kind, topic, classmate) } }
}

private fun base64(bytes: ByteArray) = android.util.Base64.encodeToString(bytes, android.util.Base64.NO_WRAP)

private fun fileName(context: Context, uri: Uri): String =
    runCatching {
        context.contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use { if (it.moveToFirst()) it.getString(0) else null }
    }.getOrNull() ?: uri.lastPathSegment ?: "documento.txt"

private fun readLimited(context: Context, uri: Uri): ByteArray {
    val out = ByteArrayOutputStream()
    context.contentResolver.openInputStream(uri)?.use { input ->
        val buffer = ByteArray(64 * 1024)
        while (true) {
            val n = input.read(buffer)
            if (n < 0) break
            out.write(buffer, 0, n)
            require(out.size() <= MAX_FILE) { "Il file è troppo grande (massimo 8 MB)" }
        }
    } ?: throw java.io.IOException("Non riesco a leggere quel file")
    return out.toByteArray()
}

/** A photo small enough for the PC: at most 1600 pixels a side, upright (ImageDecoder applies the camera's rotation). */
private fun smallJpeg(context: Context, uri: Uri): ByteArray {
    val source = if (Build.VERSION.SDK_INT >= 28) ImageDecoder.createSource(context.contentResolver, uri) else null
    var picture: Bitmap = if (source != null) ImageDecoder.decodeBitmap(source) { decoder, info, _ ->
        decoder.allocator = ImageDecoder.ALLOCATOR_SOFTWARE
        val side = maxOf(info.size.width, info.size.height)
        if (side > 1600) decoder.setTargetSize(info.size.width * 1600 / side, info.size.height * 1600 / side)
    } else oldDecode(context, uri)
    for (quality in intArrayOf(85, 70, 55)) {
        val out = ByteArrayOutputStream()
        picture.compress(Bitmap.CompressFormat.JPEG, quality, out)
        if (out.size() <= MAX_PICTURE) return out.toByteArray()
    }
    picture = Bitmap.createScaledBitmap(picture, picture.width / 2, picture.height / 2, true)
    return ByteArrayOutputStream().also { picture.compress(Bitmap.CompressFormat.JPEG, 70, it) }.toByteArray()
}

/** Android 8: decoded in a smaller size, then turned as the photo's EXIF says. */
private fun oldDecode(context: Context, uri: Uri): Bitmap {
    fun <T> read(block: (java.io.InputStream) -> T): T =
        context.contentResolver.openInputStream(uri)?.use(block) ?: throw java.io.IOException("Non riesco a leggere quella foto")
    val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
    read { BitmapFactory.decodeStream(it, null, bounds) }
    var sample = 1
    while (maxOf(bounds.outWidth, bounds.outHeight) / sample > 1600) sample *= 2
    val picture = read { BitmapFactory.decodeStream(it, null, BitmapFactory.Options().apply { inSampleSize = sample }) }
        ?: throw java.io.IOException("Non riesco a leggere quella foto")
    val turn = when (runCatching { read { ExifInterface(it).getAttributeInt(ExifInterface.TAG_ORIENTATION, ExifInterface.ORIENTATION_NORMAL) } }.getOrNull()) {
        ExifInterface.ORIENTATION_ROTATE_90 -> 90f
        ExifInterface.ORIENTATION_ROTATE_180 -> 180f
        ExifInterface.ORIENTATION_ROTATE_270 -> 270f
        else -> return picture
    }
    return Bitmap.createBitmap(picture, 0, 0, picture.width, picture.height, Matrix().apply { postRotate(turn) }, true)
}
