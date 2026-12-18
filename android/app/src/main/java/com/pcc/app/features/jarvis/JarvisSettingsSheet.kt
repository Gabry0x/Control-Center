package com.pcc.app.features.jarvis

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.RadioButton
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
    var backupProvider by remember { mutableStateOf("freellmapi") }
    var freeUrl by remember { mutableStateOf("") }
    var freeModel by remember { mutableStateOf("") }
    var freeKey by remember { mutableStateOf("") }
    var hasFreeKey by remember { mutableStateOf(false) }
    var notesFolder by remember { mutableStateOf("") }
    var quickChat by remember { mutableStateOf(true) }
    var quickModel by remember { mutableStateOf("") }
    var deepModel by remember { mutableStateOf("") }
    var deepEffort by remember { mutableStateOf("medium") }
    var parallelBackup by remember { mutableStateOf(true) }
    var notesInUse by remember { mutableStateOf("") }
    var chatGptFirst by remember { mutableStateOf(true) }
    var chatGptModel by remember { mutableStateOf("") }
    var sensitiveGuard by remember { mutableStateOf(true) }
    var sensitiveLevel by remember { mutableStateOf("strict") }
    var sensitiveRemember by remember { mutableStateOf(true) }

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
            backupProvider = o.s("backupProvider") ?: "freellmapi"; freeUrl = o.s("freeLlmApiUrl").orEmpty(); freeModel = o.s("freeLlmApiModel").orEmpty()
            hasFreeKey = o.b("hasFreeLlmApiKey") == true
            notesFolder = o.s("notesFolder").orEmpty(); notesInUse = o.s("notesFolderInUse").orEmpty()
            parallelBackup = o.b("parallelBackup") != false
            quickChat = o.b("quickChat") != false; deepEffort = o.s("deepEffort") ?: "medium"; deepModel = o.s("deepModel").orEmpty()
            // The Gemini default saved by 2.9.2 means "automatic".
            quickModel = o.s("quickModel").orEmpty().let { if (it == "gemini-flash-lite-latest") "" else it }
            chatGptFirst = o.b("chatGptFirst") != false; chatGptModel = o.s("chatGptModel").orEmpty()
            sensitiveGuard = o.b("sensitiveGuard") != false; sensitiveLevel = o.s("sensitiveLevel") ?: "strict"; sensitiveRemember = o.b("sensitiveRemember") != false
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
            Toggle("Leggi le risposte ad alta voce", "Con la voce scelta qui sotto (impostazione di questo telefono)", speak) { c.jarvis.voice.setSpeakReplies(it) }
            VoiceSection(c.jarvis.voice)
            HorizontalDivider(Modifier.padding(vertical = 8.dp))

            ChatGptSection(chatGptFirst, { chatGptFirst = it }, chatGptModel, { chatGptModel = it },
                sensitiveGuard, { sensitiveGuard = it }, sensitiveLevel, { sensitiveLevel = it }, sensitiveRemember, { sensitiveRemember = it })
            HorizontalDivider(Modifier.padding(vertical = 8.dp))

            Text(if (chatGptFirst) "Motore AI dopo ChatGPT" else "Motore AI", style = MaterialTheme.typography.titleMedium)
            Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                FilterChip(provider == "gemini", { provider = "gemini"; if (model.isBlank() || !model.startsWith("gemini")) model = "gemini-flash-latest" }, { Text("Google Gemini") })
                FilterChip(provider == "freellmapi", {
                    if (provider != "freellmapi") { baseUrl = FREE_LLM_API_URL; model = "auto"; fallbacks = ""; reasoning = "" }
                    provider = "freellmapi"
                }, { Text("FreeLLMAPI") })
                FilterChip(provider == "custom", { provider = "custom" }, { Text("Altro (compatibile OpenAI)") })
            }
            if (provider == "gemini") {
                Text("API ufficiale Gemini con una chiave gratuita di Google AI Studio. Il piano gratuito ha limiti di richieste al minuto e al giorno; " +
                    "i dati del piano gratuito possono essere usati da Google per migliorare i modelli.",
                    style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                TextButton(onClick = { uri.openUri("https://aistudio.google.com/apikey") }) { Text("Crea la chiave su aistudio.google.com") }
            } else if (provider == "freellmapi") {
                FreeLlmApiHelp { uri.openUri(FREE_LLM_API_PAGE) }
                OutlinedTextField(baseUrl, { baseUrl = it.trim() }, label = { Text("Indirizzo di FreeLLMAPI") }, singleLine = true, modifier = Modifier.fillMaxWidth())
            } else {
                OutlinedTextField(baseUrl, { baseUrl = it.trim() }, label = { Text("Indirizzo (es. http://localhost:1234/v1)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
            }
            ModelField(model, { model = it }, when (provider) { "gemini" -> "Modello (es. gemini-flash-latest)"; "freellmapi" -> "Modello (auto = sceglie FreeLLMAPI)"; else -> "Modello" },
                load = { c.jarvis.models() }, extra = if (provider == "freellmapi") listOf("auto" to "auto (sceglie FreeLLMAPI)") else emptyList())
            OutlinedTextField(fallbacks, { fallbacks = it }, label = { Text("Modelli di riserva, separati da virgola") }, singleLine = true, modifier = Modifier.fillMaxWidth())
            OutlinedTextField(apiKey, { apiKey = it }, label = { Text(if (hasKey) "Chiave API (salvata: scrivi per sostituirla)" else when (provider) { "gemini" -> "Chiave API Gemini (AIza…)"; "freellmapi" -> "Chiave unificata FreeLLMAPI (freellmapi-…)"; else -> "Chiave API (se richiesta)" }) },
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
                Text("Riserva quando Gemini non risponde", style = MaterialTheme.typography.titleMedium)
                Text("Quando Gemini non risponde (limite gratuito finito, server sovraccarico o irraggiungibile), Aurora continua con la riserva scelta finché Gemini torna disponibile.",
                    style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                val ready = if (backupProvider == "freellmapi") hasFreeKey else hasOpenAiKey
                Toggle("Usa la riserva", if (ready) "Chiave salvata sul PC" else "Inserisci la chiave qui sotto", openAiBackup) { openAiBackup = it }
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    FilterChip(backupProvider == "freellmapi", { backupProvider = "freellmapi" }, { Text("FreeLLMAPI") })
                    FilterChip(backupProvider == "openai", { backupProvider = "openai" }, { Text("OpenAI") })
                }
                if (backupProvider == "freellmapi") {
                    FreeLlmApiHelp { uri.openUri(FREE_LLM_API_PAGE) }
                    Toggle("Riserva in parallelo",
                        "Se Gemini resta in silenzio qualche secondo (3,5 s per le chiacchiere, 6 s di solito, 14 s per \"pensa bene\"), Aurora chiede anche a FreeLLMAPI e usa la prima risposta. Gratis, e risposte più rapide quando Gemini è lento.",
                        parallelBackup) { parallelBackup = it }
                    OutlinedTextField(freeUrl, { freeUrl = it.trim() }, label = { Text("Indirizzo (es. $FREE_LLM_API_URL)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                    ModelField(freeModel, { freeModel = it }, "Modello (auto = sceglie FreeLLMAPI)", load = { c.jarvis.models(backup = true) },
                        extra = listOf("auto" to "auto (sceglie FreeLLMAPI)"))
                    OutlinedTextField(freeKey, { freeKey = it }, label = { Text(if (hasFreeKey) "Chiave unificata (salvata: scrivi per sostituirla)" else "Chiave unificata FreeLLMAPI (freellmapi-…)") },
                        singleLine = true, visualTransformation = PasswordVisualTransformation(), modifier = Modifier.fillMaxWidth())
                    if (hasFreeKey) TextButton(onClick = {
                        scope.launch { c.jarvis.updateSettings(buildJsonObject { put("clearFreeLlmApiKey", true) }).onSuccess { hasFreeKey = false; snackbar.showSnackbar("Chiave FreeLLMAPI rimossa") } }
                    }) { Text("Rimuovi chiave", color = Tokens.danger) }
                } else {
                    Text("Le richieste a OpenAI sono a pagamento sul tuo account.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    OutlinedTextField(openAiModel, { openAiModel = it.trim() }, label = { Text("Modello OpenAI (es. gpt-5-mini)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                    OutlinedTextField(openAiKey, { openAiKey = it }, label = { Text(if (hasOpenAiKey) "Chiave OpenAI (salvata: scrivi per sostituirla)" else "Chiave OpenAI (sk-…)") },
                        singleLine = true, visualTransformation = PasswordVisualTransformation(), modifier = Modifier.fillMaxWidth())
                    Row {
                        TextButton(onClick = { uri.openUri("https://platform.openai.com/api-keys") }) { Text("Crea la chiave su platform.openai.com") }
                        if (hasOpenAiKey) TextButton(onClick = {
                            scope.launch { c.jarvis.updateSettings(buildJsonObject { put("clearOpenAiKey", true) }).onSuccess { hasOpenAiKey = false; snackbar.showSnackbar("Chiave OpenAI rimossa") } }
                        }) { Text("Rimuovi", color = Tokens.danger) }
                    }
                }
                HorizontalDivider(Modifier.padding(vertical = 8.dp))
            }

            SpotifySection()
            HorizontalDivider(Modifier.padding(vertical = 8.dp))

            Text("Memoria", style = MaterialTheme.typography.titleMedium)
            Text("Aurora salva gli appunti importanti come file di testo in una cartella del PC e, a ogni richiesta, manda al modello " +
                "solo quelli pertinenti. Per averli anche su Google Drive usa una cartella di Google Drive per desktop " +
                "(per esempio G:\\Il mio Drive\\Aurora) o di OneDrive: la sincronizzazione la fa il loro programma." +
                (if (notesInUse.isNotBlank()) "\nIn uso: $notesInUse" else ""),
                style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            OutlinedTextField(notesFolder, { notesFolder = it }, label = { Text("Cartella della memoria sul PC (vuoto = predefinita)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
            HorizontalDivider(Modifier.padding(vertical = 8.dp))

            Text("Modello in base alla richiesta", style = MaterialTheme.typography.titleMedium)
            Toggle("Sceglie il modello da sola",
                "Chiacchiere e \"rispondi veloce\" su un modello rapido; codice, calcoli, analisi e \"pensa bene\" con più ragionamento. Il resto sul modello principale.",
                quickChat) { quickChat = it }
            if (quickChat) {
                ModelField(quickModel, { quickModel = it },
                    if (provider == "gemini") "Modello rapido (vuoto = gemini-flash-lite-latest)" else "Modello rapido (vuoto = il principale)",
                    load = { c.jarvis.models() }, extra = listOf("" to "Automatico"))
                ModelField(deepModel, { deepModel = it }, "Modello per richieste difficili (vuoto = il principale)",
                    load = { c.jarvis.models() }, extra = listOf("" to "Il modello principale"))
                Text("Ragionamento per le richieste difficili", style = MaterialTheme.typography.labelMedium)
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    listOf("low" to "Basso", "medium" to "Medio", "high" to "Alto").forEach { (id, label) -> FilterChip(deepEffort == id, { deepEffort = id }, { Text(label) }) }
                }
            }
            HorizontalDivider(Modifier.padding(vertical = 8.dp))

            Text("Comportamento", style = MaterialTheme.typography.titleMedium)
            OutlinedTextField(fastModel, { fastModel = it.trim() }, label = { Text("Modello veloce per richieste brevi (vuoto = no)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
            Toggle("Comandi comuni senza AI", "Apri app, ricerche, volume, messaggi, luci e prese, \"che canzone è\": eseguiti subito, senza consumare richieste del piano gratuito", localIntents) { localIntents = it }
            Toggle("Solo strumenti pertinenti", "Il modello riceve solo gli strumenti utili alla richiesta: meno token, risposte più rapide", smartTools) { smartTools = it }
            if (provider == "custom") Toggle("Niente ragionamento nascosto (Qwen3)", "Invia /no_think ai modelli locali Qwen3", noThink) { noThink = it }
            Spacer(Modifier.height(12.dp))
            Button(onClick = {
                scope.launch {
                    val changes = buildJsonObject {
                        put("enabled", enabled); put("provider", provider); put("model", model)
                        if (provider != "gemini") put("baseUrl", baseUrl)
                        put("fallbackModels", JsonArray(fallbacks.split(',').map { it.trim() }.filter { it.isNotEmpty() }.map { JsonPrimitive(it) }))
                        put("timeoutSeconds", timeout.roundToInt()); put("reasoningEffort", reasoning)
                        if (apiKey.isNotBlank()) put("apiKey", apiKey.trim())
                        put("fastModel", fastModel); put("localIntents", localIntents); put("smartToolSelection", smartTools); put("disableThinking", noThink)
                        put("openAiBackup", openAiBackup); if (openAiModel.isNotBlank()) put("openAiModel", openAiModel)
                        if (openAiKey.isNotBlank()) put("openAiKey", openAiKey.trim())
                        put("backupProvider", backupProvider); put("parallelBackup", parallelBackup)
                        if (freeUrl.isNotBlank()) put("freeLlmApiUrl", freeUrl); if (freeModel.isNotBlank()) put("freeLlmApiModel", freeModel)
                        if (freeKey.isNotBlank()) put("freeLlmApiKey", freeKey.trim())
                        put("notesFolder", notesFolder.trim())
                        put("quickChat", quickChat); put("quickModel", quickModel.trim()); put("deepModel", deepModel.trim()); put("deepEffort", deepEffort)
                        put("chatGptFirst", chatGptFirst); put("chatGptModel", chatGptModel.trim())
                        put("sensitiveGuard", sensitiveGuard); put("sensitiveLevel", sensitiveLevel); put("sensitiveRemember", sensitiveRemember)
                    }
                    c.jarvis.updateSettings(changes)
                        .onSuccess { apiKey = ""; openAiKey = ""; freeKey = ""; hasFreeKey = it.b("hasFreeLlmApiKey") == true; hasKey = it.b("hasApiKey") == true; hasOpenAiKey = it.b("hasOpenAiKey") == true; snackbar.showSnackbar("✓ Impostazioni di Aurora salvate"); onDismiss() }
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

private const val FREE_LLM_API_URL = "http://127.0.0.1:31415/v1"
private const val FREE_LLM_API_PAGE = "https://github.com/tashfeenahmed/freellmapi"

/** What FreeLLMAPI is and how to get it running on the PC (it's a separate program, not part of the agent). */
@Composable
private fun FreeLlmApiHelp(onOpen: () -> Unit) {
    Text("FreeLLMAPI è un programma gratuito (open source, MIT) da installare sul PC: riunisce i livelli gratuiti di molti servizi AI " +
        "(Groq, Cerebras, Mistral, OpenRouter…) con le TUE chiavi e li offre come un unico indirizzo. Installalo (Microsoft Store o GitHub), " +
        "aggiungi le tue chiavi dalla sua dashboard (icona nella barra delle applicazioni → Open Dashboard) e copia qui la chiave unificata (Copy Key). " +
        "L'app desktop risponde su 127.0.0.1:31415 (con Docker invece sulla porta 3001).",
        style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
    TextButton(onClick = onOpen) { Text("Apri FreeLLMAPI su GitHub") }
}

/**
 * ChatGPT as Aurora's first model, with the user's own plan (Free, Go, Plus…): the login opens in the PC's browser and
 * the tokens stay on the PC. When the plan's limit is reached Aurora goes on with Gemini, then FreeLLMAPI; requests with
 * sensitive data wait for the user's ok before leaving ChatGPT.
 */
@Composable
private fun ChatGptSection(
    first: Boolean, onFirst: (Boolean) -> Unit, model: String, onModel: (String) -> Unit,
    guard: Boolean, onGuard: (Boolean) -> Unit, level: String, onLevel: (String) -> Unit, rememberChoice: Boolean, onRemember: (Boolean) -> Unit,
) {
    val c = LocalContainer.current
    val snackbar = LocalSnackbar.current
    val uri = LocalUriHandler.current
    val scope = rememberCoroutineScope()
    var status by remember { mutableStateOf<JsonObject?>(null) }
    var watching by remember { mutableStateOf(false) }
    fun JsonObject.s(k: String) = (this[k] as? JsonPrimitive)?.contentOrNull
    fun JsonObject.b(k: String) = (this[k] as? JsonPrimitive)?.booleanOrNull == true
    val connected = status?.b("connected") == true
    val login = status?.s("login")

    LaunchedEffect(Unit) { c.jarvis.chatGptStatus().onSuccess { status = it } }
    // While the login page is open on the PC, follow it until OpenAI answers.
    LaunchedEffect(watching) {
        if (!watching) return@LaunchedEffect
        var last: JsonObject? = null
        while (true) {
            kotlinx.coroutines.delay(2000)
            last = c.jarvis.chatGptStatus().getOrNull() ?: break
            status = last
            if (last.s("login") != "waiting") break
        }
        when (last?.s("login")) {
            "connected" -> snackbar.showSnackbar("✓ ChatGPT collegato ad Aurora" + (last?.s("planName")?.let { " (piano $it)" } ?: ""))
            "error" -> snackbar.showSnackbar("✗ ChatGPT: " + (last?.s("error") ?: "accesso non riuscito"))
        }
        watching = false
    }

    Text("ChatGPT (il tuo abbonamento)", style = MaterialTheme.typography.titleMedium)
    Text(when {
        connected -> "Collegato" + (status?.s("email")?.let { " come $it" } ?: "") + (status?.s("planName")?.let { ", piano $it" } ?: "") +
            ". Aurora chiede prima a ChatGPT; quando il limite del piano finisce passa da sola a Gemini e poi a FreeLLMAPI, e torna a ChatGPT appena il limite si azzera. " +
            "Se l'abbonamento scade l'account torna Free e Aurora continua con i limiti del piano Free."
        login == "waiting" -> "Accedi a ChatGPT nella pagina che si è aperta nel browser del PC…"
        else -> "Accedi con il tuo account ChatGPT (anche Free o Go): la pagina di accesso si apre nel browser del PC, la password la scrivi solo lì. " +
            "Usa lo stesso accesso di Codex: non è un'integrazione ufficiale e OpenAI potrebbe bloccarla."
    }, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
    if (status?.b("paused") == true) Text("In pausa: " + (status?.s("pauseReason") ?: ""), style = MaterialTheme.typography.bodySmall, color = Tokens.warn)
    if (login == "error") Text("Ultimo tentativo: " + (status?.s("error") ?: "errore"), style = MaterialTheme.typography.bodySmall, color = Tokens.danger)
    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        if (connected) OutlinedButton(onClick = {
            scope.launch { c.jarvis.chatGptLogout().onSuccess { status = it; snackbar.showSnackbar("ChatGPT scollegato") } }
        }) { Text("Esci da ChatGPT", color = Tokens.danger) }
        OutlinedButton(enabled = login != "waiting", onClick = {
            scope.launch {
                c.jarvis.chatGptLogin()
                    .onSuccess { status = it; watching = true; snackbar.showSnackbar("Pagina di accesso a ChatGPT aperta sul PC") }
                    .onFailure { snackbar.showSnackbar("✗ " + (it.message ?: "Accesso non riuscito")) }
            }
        }) { Text(if (connected) "Accedi di nuovo" else "Accedi a ChatGPT") }
    }
    if (connected) {
        Toggle("Usa ChatGPT per primo", "Spento: Aurora usa solo Gemini e la riserva, come prima", first, onFirst)
        ModelField(model, onModel, "Modello ChatGPT (vuoto = il primo del tuo piano)", load = { c.jarvis.chatGptModels() }, extra = listOf("" to "Automatico (segue il piano)"))
        Text("Dati sensibili", style = MaterialTheme.typography.labelMedium, modifier = Modifier.padding(top = 6.dp))
        Toggle("Chiedimi prima di mandarli ad altri servizi",
            "Se ChatGPT non è disponibile e la richiesta contiene dati sensibili, Aurora non passa da sola a Gemini o FreeLLMAPI (che possono usarli per addestrare l'AI): ti chiede conferma sul telefono.",
            guard, onGuard)
        if (guard) {
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                FilterChip(level == "strict", { onLevel("strict") }, { Text("Solo dati precisi") })
                FilterChip(level == "broad", { onLevel("broad") }, { Text("Anche menzioni") })
            }
            Text(if (level == "strict") "IBAN, carte, codice fiscale, password o PIN scritti con il loro valore, chiavi API, numeri di documenti, referti e diagnosi. Pochi falsi allarmi."
                else "Anche parole di salute (farmaci, sintomi…) e menzioni di PIN o CVV senza il valore. Più avvisi.",
                style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            Toggle("Ricorda il sì per tutta la conversazione", "Spento: Aurora chiede di nuovo per ogni messaggio con dati sensibili", rememberChoice, onRemember)
        }
        TextButton(onClick = { uri.openUri("https://chatgpt.com/#settings/DataControls") }) { Text("Disattiva l'addestramento in ChatGPT (Controlli dati)") }
    }
}

/**
 * Links the user's Spotify account so "Aurora, metti …" starts the music. Needs Premium and the user's own free app on
 * developer.spotify.com (Spotify's rule since February 2026). The login opens in the PC's browser.
 */
@Composable
private fun SpotifySection() {
    val c = LocalContainer.current
    val snackbar = LocalSnackbar.current
    val uri = LocalUriHandler.current
    val scope = rememberCoroutineScope()
    var status by remember { mutableStateOf<JsonObject?>(null) }
    var clientId by remember { mutableStateOf("") }
    fun JsonObject.s(k: String) = (this[k] as? JsonPrimitive)?.contentOrNull
    val connected = (status?.get("connected") as? JsonPrimitive)?.booleanOrNull == true
    val login = status?.s("login")

    LaunchedEffect(Unit) { c.jarvis.spotifyStatus().onSuccess { status = it; clientId = it.s("clientId").orEmpty() } }
    var watching by remember { mutableStateOf(false) }
    // While the login page is open on the PC, follow it until Spotify answers.
    LaunchedEffect(watching) {
        if (!watching) return@LaunchedEffect
        var last: JsonObject? = null
        while (true) {
            kotlinx.coroutines.delay(2000)
            last = c.jarvis.spotifyStatus().getOrNull() ?: break
            status = last
            if (last.s("login") != "waiting") break
        }
        when (last?.s("login")) {
            "connected" -> snackbar.showSnackbar("✓ Spotify collegato ad Aurora")
            "error" -> snackbar.showSnackbar("✗ Spotify: " + (last?.s("error") ?: "collegamento non riuscito"))
        }
        watching = false
    }

    Text("Spotify", style = MaterialTheme.typography.titleMedium)
    Text(when {
        connected -> "Collegato. Chiedi ad Aurora \"metti Blinding Lights\" o \"qualcosa di rilassante\": la musica parte su Spotify (sul PC se è aperto)."
        login == "waiting" -> "Accedi a Spotify nella pagina che si è aperta nel browser del PC…"
        else -> "Per far partire la musica serve Spotify Premium e una tua app gratuita per sviluppatori (regola di Spotify). Una volta sola:\n" +
            "1. Apri developer.spotify.com/dashboard e crea un'app (nome a piacere, API: Web API).\n" +
            "2. In Redirect URI aggiungi esattamente ${SPOTIFY_REDIRECT}\n" +
            "3. Copia qui il Client ID e premi Collega: il login si apre nel browser del PC.\n" +
            "Senza collegamento Aurora apre solo la ricerca nell'app Spotify."
    }, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
    if (status?.s("login") == "error") Text("Ultimo tentativo: " + (status?.s("error") ?: "errore"), style = MaterialTheme.typography.bodySmall, color = Tokens.danger)
    if (!connected) {
        TextButton(onClick = { uri.openUri("https://developer.spotify.com/dashboard") }) { Text("Apri developer.spotify.com") }
        OutlinedTextField(clientId, { clientId = it.trim() }, label = { Text("Client ID della tua app Spotify") }, singleLine = true, modifier = Modifier.fillMaxWidth())
    }
    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        if (connected) OutlinedButton(onClick = {
            scope.launch { c.jarvis.spotifyDisconnect().onSuccess { status = it; snackbar.showSnackbar("Spotify scollegato") } }
        }) { Text("Scollega") }
        else OutlinedButton(enabled = clientId.isNotBlank() && login != "waiting", onClick = {
            scope.launch {
                c.jarvis.spotifySetClientId(clientId)
                    .mapCatching { c.jarvis.spotifyConnect().getOrThrow() }
                    .onSuccess { status = it; watching = true; snackbar.showSnackbar("Login di Spotify aperto sul PC") }
                    .onFailure { snackbar.showSnackbar("✗ " + (it.message ?: "Collegamento non riuscito")) }
            }
        }) { Text("Collega") }
    }
}

/**
 * Aurora's voice, stored on this phone: a Microsoft neural voice (read on the PC by edge-tts, free, no key) or one of
 * the phone's own voices (engine: Google, Samsung, SherpaTTS…), each with a sample. Answers always use the chosen one,
 * also when they're read sentence by sentence; when the neural voice fails the phone's voice takes over.
 */
@Composable
private fun VoiceSection(voice: PhoneVoice) {
    val engines by voice.engines.collectAsState()
    val engine by voice.activeEngine.collectAsState()
    val voices by voice.voices.collectAsState()
    val chosen by voice.voiceName.collectAsState()
    val cloud by voice.cloudPreset.collectAsState()
    val cloudError by voice.cloudError.collectAsState()
    LaunchedEffect(Unit) { voice.loadVoices() }
    Text("Voce di Aurora", style = MaterialTheme.typography.labelMedium, modifier = Modifier.padding(top = 6.dp))
    Text("Voci Microsoft (gratis, lette dal PC)", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
    CloudPreset.ALL.forEach { p -> VoiceRow(p.label, null, cloud?.id == p.id, { voice.setCloudPreset(p) }) { voice.previewCloud(p) } }
    if (cloudError != null) Text("Voce Microsoft non disponibile, uso quella del telefono: $cloudError", style = MaterialTheme.typography.bodySmall, color = Tokens.danger)
    Text("Sul PC serve il programma gratuito edge-tts (una volta sola, nel terminale: pip install edge-tts). Usa il servizio di lettura " +
        "di Edge, che non è ufficiale: se smette di funzionare, Aurora parla con la voce del telefono scelta qui sotto.",
        style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
    Text("Voci del telefono (anche offline)", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.padding(top = 6.dp))
    if (engines.size > 1) {
        Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            engines.forEach { e -> FilterChip(engine == e.name, { voice.setEngine(e.name) }, { Text(e.label) }) }
        }
    }
    val list = voices
    when {
        list == null -> Text("Carico le voci del telefono…", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        list.isEmpty() -> Text("Nessuna voce italiana in questo motore: Aurora usa la voce predefinita.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        else -> {
            VoiceRow("Predefinita del telefono", null, cloud == null && chosen == null, { voice.setCloudPreset(null); voice.setVoice(null) }) { voice.preview(null) }
            list.forEach { v -> VoiceRow(v.label, v.name, cloud == null && chosen == v.name, { voice.setCloudPreset(null); voice.setVoice(v.name) }) { voice.preview(v.name) } }
        }
    }
}

@Composable
private fun VoiceRow(label: String, detail: String?, selected: Boolean, onSelect: () -> Unit, onPreview: () -> Unit) {
    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
        RadioButton(selected = selected, onClick = onSelect)
        Column(Modifier.weight(1f)) {
            Text(label, style = MaterialTheme.typography.bodyMedium)
            if (detail != null) Text(detail, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
        TextButton(onClick = onPreview) { Text("Ascolta") }
    }
}

private const val SPOTIFY_REDIRECT = "http://127.0.0.1:43821/callback"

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

/**
 * A model name: typed, or picked from the list the AI endpoint gives (FreeLLMAPI lists every model of its providers).
 * [extra] are choices shown first (e.g. "auto").
 */
@Composable
private fun ModelField(value: String, onChange: (String) -> Unit, label: String, load: suspend () -> Pair<List<String>, String?>, extra: List<Pair<String, String>> = emptyList()) {
    val scope = rememberCoroutineScope()
    var open by remember { mutableStateOf(false) }
    var models by remember { mutableStateOf<List<String>?>(null) }
    var error by remember { mutableStateOf<String?>(null) }
    Box {
        OutlinedTextField(value, { onChange(it.trim()) }, label = { Text(label) }, singleLine = true, modifier = Modifier.fillMaxWidth(),
            trailingIcon = {
                TextButton(onClick = {
                    open = true
                    if (models == null) scope.launch { val (names, e) = load(); models = names; error = e }
                }) { Text("Elenco") }
            })
        DropdownMenu(expanded = open, onDismissRequest = { open = false }) {
            extra.forEach { (id, text) -> DropdownMenuItem(text = { Text(text) }, onClick = { onChange(id); open = false }) }
            val list = models
            when {
                list == null -> DropdownMenuItem(text = { Text("Carico i modelli…") }, onClick = {}, enabled = false)
                list.isEmpty() -> DropdownMenuItem(text = { Text(error ?: "Nessun modello") }, onClick = {}, enabled = false)
                else -> list.forEach { m -> DropdownMenuItem(text = { Text(m) }, onClick = { onChange(m); open = false }) }
            }
        }
    }
}
