package com.pcc.app.features.jarvis

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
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
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.unit.dp
import com.pcc.app.LocalContainer
import com.pcc.app.LocalSnackbar
import com.pcc.app.ui.components.NeonSlider
import com.pcc.app.ui.theme.Tokens
import kotlinx.coroutines.launch
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.intOrNull
import kotlinx.serialization.json.put
import kotlin.math.roundToInt

/**
 * JARVIS settings, stored on the PC: AI endpoint (FreeLLMAPI by default), model and fallbacks, API key (write-only:
 * it is encrypted on the PC and never sent back), and the voice options.
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun JarvisSettingsSheet(onDismiss: () -> Unit) {
    val c = LocalContainer.current
    val snackbar = LocalSnackbar.current
    val scope = rememberCoroutineScope()
    var loaded by remember { mutableStateOf<JsonObject?>(null) }
    var baseUrl by remember { mutableStateOf("") }
    var model by remember { mutableStateOf("") }
    var fallbacks by remember { mutableStateOf("") }
    var apiKey by remember { mutableStateOf("") }
    var hasKey by remember { mutableStateOf(false) }
    var azureKey by remember { mutableStateOf("") }
    var hasAzureKey by remember { mutableStateOf(false) }
    var ttsProvider by remember { mutableStateOf("windows") }
    var azureRegion by remember { mutableStateOf("") }
    var azureVoice by remember { mutableStateOf("it-IT-DiegoNeural") }
    var speechRate by remember { mutableFloatStateOf(100f) }
    var lowResource by remember { mutableStateOf(true) }
    var idleUnload by remember { mutableFloatStateOf(180f) }
    var irony by remember { mutableFloatStateOf(15f) }
    var dynamicSpeech by remember { mutableStateOf(true) }
    var timeout by remember { mutableFloatStateOf(60f) }
    var enabled by remember { mutableStateOf(true) }
    var voice by remember { mutableStateOf(true) }
    var wake by remember { mutableStateOf(true) }
    var voiceName by remember { mutableStateOf("") }
    var volume by remember { mutableFloatStateOf(85f) }
    var whisper by remember { mutableStateOf("base") }
    var silence by remember { mutableFloatStateOf(1000f) }
    var listen by remember { mutableFloatStateOf(8f) }
    var testResult by remember { mutableStateOf<String?>(null) }
    var fastModel by remember { mutableStateOf("") }
    var localIntents by remember { mutableStateOf(true) }
    var smartTools by remember { mutableStateOf(true) }
    var noThink by remember { mutableStateOf(true) }
    var wakeEngine by remember { mutableStateOf("auto") }
    var bargeIn by remember { mutableStateOf(true) }
    var bargeSensitivity by remember { mutableFloatStateOf(5f) }
    var phonetic by remember { mutableStateOf(true) }
    var evalResult by remember { mutableStateOf<String?>(null) }

    fun JsonObject.s(k: String) = (this[k] as? JsonPrimitive)?.contentOrNull
    fun JsonObject.b(k: String) = (this[k] as? JsonPrimitive)?.booleanOrNull
    fun JsonObject.i(k: String) = (this[k] as? JsonPrimitive)?.intOrNull

    LaunchedEffect(Unit) {
        c.jarvis.settings().onSuccess { o ->
            loaded = o
            baseUrl = o.s("baseUrl").orEmpty(); model = o.s("model").orEmpty()
            fallbacks = (o["fallbackModels"] as? JsonArray)?.mapNotNull { (it as? JsonPrimitive)?.contentOrNull }?.joinToString(", ").orEmpty()
            hasKey = o.b("hasApiKey") == true; timeout = (o.i("timeoutSeconds") ?: 60).toFloat()
            enabled = o.b("enabled") != false; voice = o.b("voiceEnabled") != false; wake = o.b("wakeWordEnabled") != false
            voiceName = o.s("voiceName").orEmpty(); volume = (o.i("speechVolume") ?: 85).toFloat(); whisper = o.s("whisperModel") ?: "base"
            silence = (o.i("silenceMs") ?: 1000).toFloat(); listen = (o.i("listenTimeoutSeconds") ?: 8).toFloat()
            hasAzureKey = o.b("hasAzureSpeechKey") == true; ttsProvider = o.s("ttsProvider") ?: "windows"
            azureRegion = o.s("azureRegion").orEmpty(); azureVoice = o.s("azureVoice") ?: "it-IT-DiegoNeural"
            speechRate = (o.i("speechRatePercent") ?: 100).toFloat(); lowResource = o.b("lowResourceMode") != false
            idleUnload = (o.i("idleUnloadDelaySeconds") ?: 180).toFloat(); irony = (o.i("personalityIrony") ?: 15).toFloat()
            dynamicSpeech = o.b("dynamicSpokenResponses") != false
            fastModel = o.s("fastModel").orEmpty(); localIntents = o.b("localIntents") != false; smartTools = o.b("smartToolSelection") != false
            noThink = o.b("disableThinking") != false; wakeEngine = o.s("wakeEngine") ?: "auto"; bargeIn = o.b("bargeInEnabled") != false
            bargeSensitivity = (o.i("bargeInSensitivity") ?: 5).toFloat(); phonetic = o.b("phoneticLexicon") != false
        }.onFailure { snackbar.showSnackbar("✗ " + (it.message ?: "Impostazioni non disponibili")); onDismiss() }
    }

    ModalBottomSheet(onDismissRequest = onDismiss, sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)) {
        Column(Modifier.fillMaxWidth().verticalScroll(rememberScrollState()).navigationBarsPadding().padding(horizontal = Tokens.pad)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text("Impostazioni JARVIS", style = MaterialTheme.typography.titleLarge, modifier = Modifier.weight(1f))
                TextButton(onClick = onDismiss) { Text("Chiudi") }
            }
            if (loaded == null) { Text("Caricamento…", color = MaterialTheme.colorScheme.onSurfaceVariant); Spacer(Modifier.height(24.dp)); return@Column }

            Toggle("JARVIS attivo", "Se spento, il PC non risponde né a voce né in testo", enabled) { enabled = it }
            HorizontalDivider(Modifier.padding(vertical = 8.dp))

            Text("Motore AI", style = MaterialTheme.typography.titleMedium)
            Text("FreeLLMAPI o qualsiasi endpoint compatibile OpenAI, sul PC.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            Spacer(Modifier.height(8.dp))
            OutlinedTextField(baseUrl, { baseUrl = it.trim() }, label = { Text("Indirizzo (es. http://localhost:3001/v1)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
            OutlinedTextField(model, { model = it.trim() }, label = { Text("Modello (auto, auto:fast, auto:smart…)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
            OutlinedTextField(fallbacks, { fallbacks = it }, label = { Text("Modelli di riserva, separati da virgola") }, singleLine = true, modifier = Modifier.fillMaxWidth())
            OutlinedTextField(apiKey, { apiKey = it }, label = { Text(if (hasKey) "Chiave API (salvata: scrivi per sostituirla)" else "Chiave API (freellmapi-…)") },
                singleLine = true, visualTransformation = PasswordVisualTransformation(), modifier = Modifier.fillMaxWidth())
            if (hasKey) TextButton(onClick = {
                scope.launch { c.jarvis.updateSettings(buildJsonObject { put("clearApiKey", true) }).onSuccess { hasKey = false; snackbar.showSnackbar("Chiave rimossa") } }
            }) { Text("Rimuovi chiave", color = Tokens.danger) }
            Text("Timeout risposta: ${timeout.roundToInt()} s", style = MaterialTheme.typography.labelMedium)
            NeonSlider((timeout - 10f) / 290f, { timeout = 10f + it * 290f }, {}, "Timeout risposta")
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedButton(onClick = {
                    testResult = "Verifica in corso…"
                    scope.launch {
                        testResult = c.jarvis.test().fold({ r ->
                            val o = r as? JsonObject
                            if (o?.b("ok") == true) "✓ Connesso. Modelli: " + ((o["models"] as? JsonArray)?.take(8)?.joinToString { (it as? JsonPrimitive)?.contentOrNull.orEmpty() } ?: "—")
                            else "✗ " + (o?.s("error") ?: "Nessuna risposta")
                        }, { "✗ " + it.message })
                    }
                }) { Text("Prova connessione") }
            }
            testResult?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = if (it.startsWith("✓")) Tokens.ok else MaterialTheme.colorScheme.onSurfaceVariant) }
            OutlinedTextField(fastModel, { fastModel = it.trim() }, label = { Text("Modello veloce per richieste brevi (es. auto:fast, vuoto = no)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
            Toggle("Comandi comuni senza AI", "Apri app, ricerche, volume, messaggi: eseguiti subito, senza attendere il modello", localIntents) { localIntents = it }
            Toggle("Solo strumenti pertinenti", "Il modello riceve ~25 strumenti invece di tutti: più preciso e veloce con modelli piccoli", smartTools) { smartTools = it }
            Toggle("Niente ragionamento nascosto (Qwen3)", "Invia /no_think: risposte 2–3 volte più rapide", noThink) { noThink = it }
            OutlinedButton(onClick = {
                evalResult = "Test dei modelli in corso (14 richieste per modello)…"
                scope.launch {
                    val models = (listOf(model) + fallbacks.split(',') + listOf(fastModel)).map { it.trim() }.filter { it.isNotEmpty() }.distinct()
                    evalResult = c.jarvis.evaluate(models).fold({ r ->
                        (r as? JsonArray)?.joinToString("\n") { e ->
                            val o = e as? JsonObject
                            "${o?.s("model")}: ${o?.s("score")}% · strumenti ${o?.s("toolCorrect")}/${o?.s("cases")} · parametri ${o?.s("argsCorrect")}/${o?.s("cases")} · ${o?.s("avgLatencyMs")} ms"
                        } ?: "Nessun risultato"
                    }, { "✗ " + it.message })
                }
            }) { Text("Confronta i modelli configurati") }
            evalResult?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant) }
            HorizontalDivider(Modifier.padding(vertical = 8.dp))

            Text("Voce (sul PC)", style = MaterialTheme.typography.titleMedium)
            Toggle("Voce attiva", "Microfono, riconoscimento e risposta parlata", voice) { voice = it }
            Toggle("\"Jarvis, svegliati\" / \"Jarvis, wake up\"", "Ascolto della parola di attivazione in background (locale, nessun audio inviato)", wake) { wake = it }
            Text("Riconoscimento parola di attivazione", style = MaterialTheme.typography.labelMedium)
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                listOf("auto" to "Automatico", "windows" to "Windows", "whisper" to "Whisper locale").forEach { (id, label) -> FilterChip(wakeEngine == id, { wakeEngine = id }, { Text(label) }) }
            }
            Toggle("Interrompi quando parlo", "Se parli mentre JARVIS risponde, si ferma subito e ti ascolta", bargeIn) { bargeIn = it }
            if (bargeIn) {
                Text("Sensibilità interruzione: ${bargeSensitivity.roundToInt()} / 10 (bassa con altoparlanti, alta con cuffie)", style = MaterialTheme.typography.labelMedium)
                NeonSlider((bargeSensitivity - 1f) / 9f, { bargeSensitivity = 1f + it * 9f }, {}, "Sensibilità interruzione")
            }
            OutlinedTextField(voiceName, { voiceName = it }, label = { Text("Voce (es. Elsa, Cosimo; vuoto = automatica)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
            Text("Volume voce: ${volume.roundToInt()}%", style = MaterialTheme.typography.labelMedium)
            NeonSlider(volume / 100f, { volume = it * 100f }, {}, "Volume voce")
            Text("Trascrizione (Whisper locale)", style = MaterialTheme.typography.labelMedium)
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                listOf("tiny" to "Veloce", "base" to "Bilanciato", "small" to "Preciso").forEach { (id, label) ->
                    FilterChip(whisper == id, { whisper = id }, { Text(label) })
                }
            }
            Text("Pausa di fine frase: ${(silence / 1000f).let { "%.1f".format(it) }} s", style = MaterialTheme.typography.labelMedium)
            NeonSlider((silence - 400f) / 2600f, { silence = 400f + it * 2600f }, {}, "Pausa di fine frase")
            Text("Attesa prima di tornare in standby: ${listen.roundToInt()} s", style = MaterialTheme.typography.labelMedium)
            NeonSlider((listen - 3f) / 27f, { listen = 3f + it * 27f }, {}, "Attesa ascolto")

            HorizontalDivider(Modifier.padding(vertical = 8.dp))
            Text("Sintesi vocale e risorse", style = MaterialTheme.typography.titleMedium)
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                listOf("windows" to "Windows", "piper" to "Piper").forEach { (id, label) -> FilterChip(ttsProvider == id, { ttsProvider = id }, { Text(label) }) }
            }
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                listOf("kokoro" to "Kokoro", "azure" to "Azure", "auto" to "Migliore disponibile").forEach { (id, label) -> FilterChip(ttsProvider == id, { ttsProvider = id }, { Text(label) }) }
            }
            if (ttsProvider == "auto") {
                Text("Usa Azure se configurato, altrimenti Kokoro, Piper o la voce di Windows, in quest'ordine.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            Toggle("Pronuncia termini tecnici", "Legge correttamente WhatsApp, ESP32, KiCad, YouTube…", phonetic) { phonetic = it }
            if (ttsProvider == "piper") {
                Text("Voce italiana Riccardo: sintesi offline. Richiede Piper e il modello installati sul PC.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            if (ttsProvider == "kokoro") {
                Text("Voce italiana Nicola: sintesi offline. Richiede il modello Kokoro installato sul PC.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            if (ttsProvider == "azure") {
                Text("Azure invia il testo della risposta al cloud Microsoft; possono applicarsi costi basati sui caratteri.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                OutlinedTextField(azureRegion, { azureRegion = it }, label = { Text("Azure region") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                OutlinedTextField(azureVoice, { azureVoice = it }, label = { Text("Voce Azure") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                OutlinedTextField(azureKey, { azureKey = it }, label = { Text(if (hasAzureKey) "Chiave Azure (salvata — scrivi per sostituire)" else "Chiave Azure") }, singleLine = true, visualTransformation = PasswordVisualTransformation(), modifier = Modifier.fillMaxWidth())
                if (hasAzureKey) TextButton(onClick = { scope.launch { c.jarvis.updateSettings(buildJsonObject { put("clearAzureSpeechKey", true) }).onSuccess { hasAzureKey = false } } }) { Text("Rimuovi chiave Azure", color = Tokens.danger) }
            }
            Text("Velocità parlato: ${speechRate.roundToInt()}%", style = MaterialTheme.typography.labelMedium)
            NeonSlider((speechRate - 50f) / 150f, { speechRate = 50f + it * 150f }, {}, "Velocità parlato")
            Toggle("Modalità risorse ridotte", "Riduce l'uso delle risorse quando possibile", lowResource) { lowResource = it }
            Text("Scarica dopo inattività: ${idleUnload.roundToInt()} s", style = MaterialTheme.typography.labelMedium)
            NeonSlider(idleUnload / 900f, { idleUnload = it * 900f }, {}, "Scarica dopo inattività")
            Text("Ironia: ${irony.roundToInt()} / 50", style = MaterialTheme.typography.labelMedium)
            NeonSlider(irony / 50f, { irony = it * 50f }, {}, "Ironia")
            Toggle("Risposte vocali dinamiche", "Adatta la risposta parlata al contesto", dynamicSpeech) { dynamicSpeech = it }
            Spacer(Modifier.height(12.dp))
            Button(onClick = {
                scope.launch {
                    val changes = buildJsonObject {
                        put("enabled", enabled); put("baseUrl", baseUrl); put("model", model)
                        put("fallbackModels", JsonArray(fallbacks.split(',').map { it.trim() }.filter { it.isNotEmpty() }.map { JsonPrimitive(it) }))
                        put("timeoutSeconds", timeout.roundToInt())
                        if (apiKey.isNotBlank()) put("apiKey", apiKey.trim())
                        put("voiceEnabled", voice); put("wakeWordEnabled", wake); put("voiceName", voiceName.trim()); put("speechVolume", volume.roundToInt())
                        put("whisperModel", whisper); put("silenceMs", silence.roundToInt()); put("listenTimeoutSeconds", listen.roundToInt())
                        put("ttsProvider", ttsProvider); put("azureRegion", azureRegion.trim()); put("azureVoice", azureVoice.trim())
                        if (azureKey.isNotBlank()) put("azureSpeechKey", azureKey.trim())
                        put("speechRatePercent", speechRate.roundToInt()); put("lowResourceMode", lowResource)
                        put("idleUnloadDelaySeconds", idleUnload.roundToInt()); put("personalityIrony", irony.roundToInt()); put("dynamicSpokenResponses", dynamicSpeech)
                        put("fastModel", fastModel); put("localIntents", localIntents); put("smartToolSelection", smartTools); put("disableThinking", noThink)
                        put("wakeEngine", wakeEngine); put("bargeInEnabled", bargeIn); put("bargeInSensitivity", bargeSensitivity.roundToInt()); put("phoneticLexicon", phonetic)
                    }
                    c.jarvis.updateSettings(changes)
                        .onSuccess { apiKey = ""; azureKey = ""; hasKey = it.b("hasApiKey") == true; hasAzureKey = it.b("hasAzureSpeechKey") == true; snackbar.showSnackbar("✓ Impostazioni JARVIS salvate"); onDismiss() }
                        .onFailure { snackbar.showSnackbar("✗ " + (it.message ?: "Salvataggio non riuscito")) }
                }
            }, modifier = Modifier.fillMaxWidth()) { Text("Salva") }
            TextButton(onClick = {
                scope.launch { c.jarvis.clearMemory().onSuccess { snackbar.showSnackbar("Memoria di JARVIS cancellata") } }
            }) { Text("Cancella le preferenze ricordate", color = Tokens.danger) }
            Spacer(Modifier.height(16.dp))
        }
    }
}

@Composable
private fun Toggle(title: String, detail: String, checked: Boolean, onChange: (Boolean) -> Unit) {
    Row(Modifier.fillMaxWidth().padding(vertical = 6.dp), verticalAlignment = Alignment.CenterVertically) {
        Column(Modifier.weight(1f)) {
            Text(title, style = MaterialTheme.typography.bodyLarge)
            Text(detail, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
        Switch(checked = checked, onCheckedChange = onChange)
    }
}
