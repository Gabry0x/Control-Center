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
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalUriHandler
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
 * JARVIS settings. Stored on the PC: AI service (official Gemini API with a free Google AI Studio key, or any
 * OpenAI-compatible endpoint), model and fallbacks, API key (write-only: encrypted on the PC and never sent back),
 * behaviour switches. Stored on the phone: whether answers are read aloud.
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun JarvisSettingsSheet(onDismiss: () -> Unit) {
    val c = LocalContainer.current
    val snackbar = LocalSnackbar.current
    val uri = LocalUriHandler.current
    val scope = rememberCoroutineScope()
    val speak by c.jarvis.voice.speakReplies.collectAsState()
    var loaded by remember { mutableStateOf<JsonObject?>(null) }
    var provider by remember { mutableStateOf("gemini") }
    var baseUrl by remember { mutableStateOf("") }
    var model by remember { mutableStateOf("") }
    var fallbacks by remember { mutableStateOf("") }
    var apiKey by remember { mutableStateOf("") }
    var hasKey by remember { mutableStateOf(false) }
    var reasoning by remember { mutableStateOf("low") }
    var timeout by remember { mutableFloatStateOf(60f) }
    var enabled by remember { mutableStateOf(true) }
    var testResult by remember { mutableStateOf<String?>(null) }
    var fastModel by remember { mutableStateOf("") }
    var localIntents by remember { mutableStateOf(true) }
    var smartTools by remember { mutableStateOf(true) }
    var noThink by remember { mutableStateOf(true) }
    var openAiBackup by remember { mutableStateOf(true) }
    var openAiModel by remember { mutableStateOf("") }
    var openAiKey by remember { mutableStateOf("") }
    var hasOpenAiKey by remember { mutableStateOf(false) }

    fun JsonObject.s(k: String) = (this[k] as? JsonPrimitive)?.contentOrNull
    fun JsonObject.b(k: String) = (this[k] as? JsonPrimitive)?.booleanOrNull
    fun JsonObject.i(k: String) = (this[k] as? JsonPrimitive)?.intOrNull

    LaunchedEffect(Unit) {
        c.jarvis.settings().onSuccess { o ->
            loaded = o
            provider = o.s("provider") ?: "gemini"
            baseUrl = o.s("baseUrl").orEmpty(); model = o.s("model").orEmpty()
            fallbacks = (o["fallbackModels"] as? JsonArray)?.mapNotNull { (it as? JsonPrimitive)?.contentOrNull }?.joinToString(", ").orEmpty()
            hasKey = o.b("hasApiKey") == true; timeout = (o.i("timeoutSeconds") ?: 60).toFloat()
            reasoning = o.s("reasoningEffort").orEmpty(); enabled = o.b("enabled") != false
            fastModel = o.s("fastModel").orEmpty(); localIntents = o.b("localIntents") != false; smartTools = o.b("smartToolSelection") != false
            noThink = o.b("disableThinking") != false
            openAiBackup = o.b("openAiBackup") != false; openAiModel = o.s("openAiModel").orEmpty(); hasOpenAiKey = o.b("hasOpenAiKey") == true
        }.onFailure { snackbar.showSnackbar("✗ " + (it.message ?: "Impostazioni non disponibili")); onDismiss() }
    }

    ModalBottomSheet(onDismissRequest = onDismiss, sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)) {
        Column(Modifier.fillMaxWidth().verticalScroll(rememberScrollState()).navigationBarsPadding().padding(horizontal = Tokens.pad)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text("Impostazioni Aurora", style = MaterialTheme.typography.titleLarge, modifier = Modifier.weight(1f))
                TextButton(onClick = onDismiss) { Text("Chiudi") }
            }
            if (loaded == null) { Text("Caricamento…", color = MaterialTheme.colorScheme.onSurfaceVariant); Spacer(Modifier.height(24.dp)); return@Column }

            Toggle("Aurora attiva", "Se spento, il PC non risponde alle richieste", enabled) { enabled = it }
            Toggle("Leggi le risposte ad alta voce", "Con la sintesi vocale del telefono (impostazione di questo telefono)", speak) { c.jarvis.voice.setSpeakReplies(it) }
            HorizontalDivider(Modifier.padding(vertical = 8.dp))

            Text("Motore AI", style = MaterialTheme.typography.titleMedium)
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                FilterChip(provider == "gemini", { provider = "gemini"; if (model.isBlank() || !model.startsWith("gemini")) model = "gemini-flash-latest" }, { Text("Google Gemini") })
                FilterChip(provider == "custom", { provider = "custom" }, { Text("Altro (compatibile OpenAI)") })
            }
            if (provider == "gemini") {
                Text("API ufficiale Gemini con una chiave gratuita di Google AI Studio. Il piano gratuito ha limiti di richieste al minuto e al giorno; " +
                    "i dati del piano gratuito possono essere usati da Google per migliorare i modelli.",
                    style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                TextButton(onClick = { uri.openUri("https://aistudio.google.com/apikey") }) { Text("Crea la chiave su aistudio.google.com") }
            } else {
                OutlinedTextField(baseUrl, { baseUrl = it.trim() }, label = { Text("Indirizzo (es. http://localhost:1234/v1)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
            }
            OutlinedTextField(model, { model = it.trim() }, label = { Text(if (provider == "gemini") "Modello (es. gemini-flash-latest)" else "Modello") }, singleLine = true, modifier = Modifier.fillMaxWidth())
            OutlinedTextField(fallbacks, { fallbacks = it }, label = { Text("Modelli di riserva, separati da virgola") }, singleLine = true, modifier = Modifier.fillMaxWidth())
            OutlinedTextField(apiKey, { apiKey = it }, label = { Text(if (hasKey) "Chiave API (salvata: scrivi per sostituirla)" else if (provider == "gemini") "Chiave API Gemini (AIza…)" else "Chiave API (se richiesta)") },
                singleLine = true, visualTransformation = PasswordVisualTransformation(), modifier = Modifier.fillMaxWidth())
            if (hasKey) TextButton(onClick = {
                scope.launch { c.jarvis.updateSettings(buildJsonObject { put("clearApiKey", true) }).onSuccess { hasKey = false; snackbar.showSnackbar("Chiave rimossa") } }
            }) { Text("Rimuovi chiave", color = Tokens.danger) }
            Text("Ragionamento del modello", style = MaterialTheme.typography.labelMedium)
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                listOf("low" to "Rapido", "medium" to "Medio", "high" to "Profondo", "" to "Predefinito").forEach { (id, label) -> FilterChip(reasoning == id, { reasoning = id }, { Text(label) }) }
            }
            Text("Timeout risposta: ${timeout.roundToInt()} s", style = MaterialTheme.typography.labelMedium)
            NeonSlider((timeout - 10f) / 290f, { timeout = 10f + it * 290f }, {}, "Timeout risposta")
            OutlinedButton(onClick = {
                testResult = "Verifica in corso… (salva prima se hai cambiato chiave o indirizzo)"
                scope.launch {
                    testResult = c.jarvis.test().fold({ r ->
                        val o = r as? JsonObject
                        if (o?.b("ok") == true) "✓ Connesso. Modelli: " + ((o["models"] as? JsonArray)?.take(10)?.joinToString { (it as? JsonPrimitive)?.contentOrNull.orEmpty() } ?: "—")
                        else "✗ " + (o?.s("error") ?: "Nessuna risposta")
                    }, { "✗ " + it.message })
                }
            }) { Text("Prova connessione") }
            testResult?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = if (it.startsWith("✓")) Tokens.ok else MaterialTheme.colorScheme.onSurfaceVariant) }
            HorizontalDivider(Modifier.padding(vertical = 8.dp))

            if (provider == "gemini") {
                Text("Riserva OpenAI", style = MaterialTheme.typography.titleMedium)
                Text("Quando finisci il limite gratuito di Gemini (anche dei modelli di riserva), Aurora continua con OpenAI usando la tua chiave, " +
                    "finché Gemini torna disponibile. Le richieste a OpenAI sono a pagamento sul tuo account.",
                    style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                Toggle("Usa OpenAI quando Gemini è esaurito", if (hasOpenAiKey) "Chiave OpenAI salvata sul PC" else "Serve una chiave OpenAI tua", openAiBackup) { openAiBackup = it }
                OutlinedTextField(openAiModel, { openAiModel = it.trim() }, label = { Text("Modello OpenAI (es. gpt-5-mini)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                OutlinedTextField(openAiKey, { openAiKey = it }, label = { Text(if (hasOpenAiKey) "Chiave OpenAI (salvata: scrivi per sostituirla)" else "Chiave OpenAI (sk-…)") },
                    singleLine = true, visualTransformation = PasswordVisualTransformation(), modifier = Modifier.fillMaxWidth())
                Row {
                    TextButton(onClick = { uri.openUri("https://platform.openai.com/api-keys") }) { Text("Crea la chiave su platform.openai.com") }
                    if (hasOpenAiKey) TextButton(onClick = {
                        scope.launch { c.jarvis.updateSettings(buildJsonObject { put("clearOpenAiKey", true) }).onSuccess { hasOpenAiKey = false; snackbar.showSnackbar("Chiave OpenAI rimossa") } }
                    }) { Text("Rimuovi", color = Tokens.danger) }
                }
                HorizontalDivider(Modifier.padding(vertical = 8.dp))
            }

            Text("Comportamento", style = MaterialTheme.typography.titleMedium)
            OutlinedTextField(fastModel, { fastModel = it.trim() }, label = { Text("Modello veloce per richieste brevi (vuoto = no)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
            Toggle("Comandi comuni senza AI", "Apri app, ricerche, volume, messaggi: eseguiti subito, senza consumare richieste del piano gratuito", localIntents) { localIntents = it }
            Toggle("Solo strumenti pertinenti", "Il modello riceve solo gli strumenti utili alla richiesta: meno token, risposte più rapide", smartTools) { smartTools = it }
            if (provider == "custom") Toggle("Niente ragionamento nascosto (Qwen3)", "Invia /no_think ai modelli locali Qwen3", noThink) { noThink = it }
            Spacer(Modifier.height(12.dp))
            Button(onClick = {
                scope.launch {
                    val changes = buildJsonObject {
                        put("enabled", enabled); put("provider", provider); put("model", model)
                        if (provider == "custom") put("baseUrl", baseUrl)
                        put("fallbackModels", JsonArray(fallbacks.split(',').map { it.trim() }.filter { it.isNotEmpty() }.map { JsonPrimitive(it) }))
                        put("timeoutSeconds", timeout.roundToInt()); put("reasoningEffort", reasoning)
                        if (apiKey.isNotBlank()) put("apiKey", apiKey.trim())
                        put("fastModel", fastModel); put("localIntents", localIntents); put("smartToolSelection", smartTools); put("disableThinking", noThink)
                        put("openAiBackup", openAiBackup); if (openAiModel.isNotBlank()) put("openAiModel", openAiModel)
                        if (openAiKey.isNotBlank()) put("openAiKey", openAiKey.trim())
                    }
                    c.jarvis.updateSettings(changes)
                        .onSuccess { apiKey = ""; openAiKey = ""; hasKey = it.b("hasApiKey") == true; hasOpenAiKey = it.b("hasOpenAiKey") == true; snackbar.showSnackbar("✓ Impostazioni di Aurora salvate"); onDismiss() }
                        .onFailure { snackbar.showSnackbar("✗ " + (it.message ?: "Salvataggio non riuscito")) }
                }
            }, modifier = Modifier.fillMaxWidth()) { Text("Salva") }
            TextButton(onClick = {
                scope.launch { c.jarvis.clearMemory().onSuccess { snackbar.showSnackbar("Memoria di Aurora cancellata") } }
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
