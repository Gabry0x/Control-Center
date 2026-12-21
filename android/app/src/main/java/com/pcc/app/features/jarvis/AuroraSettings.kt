package com.pcc.app.features.jarvis

import android.Manifest
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.rememberScrollState
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.FilterChip
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.RadioButton
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.Stable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalUriHandler
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.LocalSnackbar
import com.pcc.app.features.settings.ButtonKind
import com.pcc.app.features.settings.RowDivider
import com.pcc.app.features.settings.SectionKind
import com.pcc.app.features.settings.SettingStatus
import com.pcc.app.features.settings.SettingsAccountRow
import com.pcc.app.features.settings.SettingsBlock
import com.pcc.app.features.settings.SettingsButton
import com.pcc.app.features.settings.SettingsChoiceRow
import com.pcc.app.features.settings.SettingsNote
import com.pcc.app.features.settings.SettingsPage
import com.pcc.app.features.settings.SettingsPageScaffold
import com.pcc.app.features.settings.SettingsSection
import com.pcc.app.features.settings.SettingsSwitchRow
import com.pcc.app.features.settings.Tone
import com.pcc.app.net.ConnectionState
import com.pcc.app.ui.components.NeonSlider
import com.pcc.app.ui.theme.Tokens
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.drop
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

/*
 * Aurora's settings inside Settings (2.11.2): Cervello, Voce e ascolto, Memoria and the accounts' sign-in. Stored on
 * the PC: AI services and their order, models, behaviour switches, memory folder; keys are write-only (encrypted on the
 * PC, never sent back) and saved with their own button. Everything else is saved by itself a moment after a change.
 * Stored on this phone: the voice and whether answers are read aloud.
 */

private fun JsonObject.s(k: String) = (this[k] as? JsonPrimitive)?.contentOrNull
private fun JsonObject.b(k: String) = (this[k] as? JsonPrimitive)?.booleanOrNull
private fun JsonObject.i(k: String) = (this[k] as? JsonPrimitive)?.intOrNull

/** Aurora's settings as read from the PC, edited by the pages and saved back by [rememberAuroraSettings]. */
@Stable
class AuroraSettingsState {
    enum class Save { IDLE, SAVING, SAVED, ERROR }

    var loaded by mutableStateOf(false)
    var loadError by mutableStateOf<String?>(null)
    var save by mutableStateOf(Save.IDLE)

    var enabled by mutableStateOf(true)
    var provider by mutableStateOf("gemini")
    var baseUrl by mutableStateOf("")
    var model by mutableStateOf("")
    var fallbacks by mutableStateOf("")
    var hasKey by mutableStateOf(false)
    var reasoning by mutableStateOf("")
    var timeout by mutableFloatStateOf(60f)
    var fastModel by mutableStateOf("")
    var localIntents by mutableStateOf(true)
    var smartTools by mutableStateOf(true)
    var noThink by mutableStateOf(true)
    var openAiBackup by mutableStateOf(true)
    var openAiModel by mutableStateOf("")
    var hasOpenAiKey by mutableStateOf(false)
    var backupProvider by mutableStateOf("freellmapi")
    var freeUrl by mutableStateOf("")
    var freeModel by mutableStateOf("")
    var hasFreeKey by mutableStateOf(false)
    var notesFolder by mutableStateOf("")
    var notesInUse by mutableStateOf("")
    var quickChat by mutableStateOf(true)
    var quickModel by mutableStateOf("")
    var deepModel by mutableStateOf("")
    var deepEffort by mutableStateOf("medium")
    var parallelBackup by mutableStateOf(true)
    var chatGptFirst by mutableStateOf(true)
    var chatGptModel by mutableStateOf("")
    var sensitiveGuard by mutableStateOf(true)
    var sensitiveLevel by mutableStateOf("strict")
    var sensitiveRemember by mutableStateOf(true)

    fun applyFrom(o: JsonObject) {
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
        loaded = true
    }

    /** Everything but the keys, as the agent expects it. Reading it in a snapshotFlow follows every field. */
    fun changes(): JsonObject = buildJsonObject {
        put("enabled", enabled); put("provider", provider); put("model", model.trim())
        if (provider != "gemini") put("baseUrl", baseUrl.trim())
        put("fallbackModels", JsonArray(fallbacks.split(',').map { it.trim() }.filter { it.isNotEmpty() }.map { JsonPrimitive(it) }))
        put("timeoutSeconds", timeout.roundToInt()); put("reasoningEffort", reasoning)
        put("fastModel", fastModel.trim()); put("localIntents", localIntents); put("smartToolSelection", smartTools); put("disableThinking", noThink)
        put("openAiBackup", openAiBackup); if (openAiModel.isNotBlank()) put("openAiModel", openAiModel.trim())
        put("backupProvider", backupProvider); put("parallelBackup", parallelBackup)
        if (freeUrl.isNotBlank()) put("freeLlmApiUrl", freeUrl.trim()); if (freeModel.isNotBlank()) put("freeLlmApiModel", freeModel.trim())
        put("notesFolder", notesFolder.trim())
        put("quickChat", quickChat); put("quickModel", quickModel.trim()); put("deepModel", deepModel.trim()); put("deepEffort", deepEffort)
        put("chatGptFirst", chatGptFirst); put("chatGptModel", chatGptModel.trim())
        put("sensitiveGuard", sensitiveGuard); put("sensitiveLevel", sensitiveLevel); put("sensitiveRemember", sensitiveRemember)
    }

    fun applyKeys(o: JsonObject) {
        o.b("hasApiKey")?.let { hasKey = it }; o.b("hasOpenAiKey")?.let { hasOpenAiKey = it }; o.b("hasFreeLlmApiKey")?.let { hasFreeKey = it }
        o.s("notesFolderInUse")?.let { notesInUse = it }
    }

    /** "Stile di risposta": a simple name for the two reasoning levels. 0 Rapida, 1 Equilibrata, 2 Accurata. */
    var style: Int
        get() = when {
            reasoning == "low" && deepEffort == "low" -> 0
            reasoning == "high" && deepEffort == "high" -> 2
            else -> 1
        }
        set(v) {
            when (v) {
                0 -> { reasoning = "low"; deepEffort = "low" }
                2 -> { reasoning = "high"; deepEffort = "high" }
                else -> { reasoning = ""; deepEffort = "medium" }
            }
        }

    val providerLabel: String get() = when (provider) { "gemini" -> "Gemini"; "freellmapi" -> "FreeLLMAPI"; else -> "il tuo server" }
    val backupLabel: String get() = if (backupProvider == "openai") "OpenAI" else "FreeLLMAPI"

    /** "ChatGPT, poi Gemini, poi FreeLLMAPI": the order Aurora tries, for the main list. */
    fun chain(chatGptConnected: Boolean): String = listOfNotNull(
        "ChatGPT".takeIf { chatGptFirst && chatGptConnected }, providerLabel, backupLabel.takeIf { provider == "gemini" && openAiBackup },
    ).joinToString(", poi ")
}

/**
 * Loads Aurora's settings from the PC while it's connected and saves every change by itself, a moment after the last
 * one (also when the page is closed right after the change).
 */
@Composable
fun rememberAuroraSettings(): AuroraSettingsState {
    val c = LocalContainer.current
    val snackbar = LocalSnackbar.current
    val st = remember { AuroraSettingsState() }
    val connection by c.events.state.collectAsStateWithLifecycle()
    LaunchedEffect(connection) {
        if (connection != ConnectionState.CONNECTED || st.loaded) return@LaunchedEffect
        c.jarvis.settings().onSuccess { st.applyFrom(it); st.loadError = null }.onFailure { st.loadError = it.message ?: "Impostazioni di Aurora non disponibili" }
    }
    var pending by remember { mutableStateOf<JsonObject?>(null) }
    suspend fun saveNow(changes: JsonObject) {
        st.save = AuroraSettingsState.Save.SAVING
        c.jarvis.updateSettings(changes)
            .onSuccess { st.applyKeys(it); st.save = AuroraSettingsState.Save.SAVED; if (pending == changes) pending = null }
            .onFailure { st.save = AuroraSettingsState.Save.ERROR; snackbar.showSnackbar("✗ " + (it.message ?: "Salvataggio non riuscito")) }
    }
    LaunchedEffect(st.loaded) {
        if (!st.loaded) return@LaunchedEffect
        snapshotFlow { st.changes() }.drop(1).collectLatest { ch ->
            pending = ch
            delay(900)
            saveNow(ch)
        }
    }
    // Closing Settings right after a change: save it anyway, outside the page's lifetime.
    DisposableEffect(Unit) { onDispose { pending?.let { ch -> c.scope.launch { c.jarvis.updateSettings(ch) } } } }
    return st
}

private const val FREE_LLM_API_URL = "http://127.0.0.1:31415/v1"
private const val FREE_LLM_API_PAGE = "https://github.com/tashfeenahmed/freellmapi"
private const val SPOTIFY_REDIRECT = "http://127.0.0.1:43821/callback"

/** Shown instead of a page when the PC (where Aurora's settings live) can't be reached. */
@Composable
private fun ColumnScope.NeedsPc(st: AuroraSettingsState): Boolean {
    if (st.loaded) return false
    SettingsSection("") {
        SettingsNote(st.loadError?.let { "Non riesco a leggere le impostazioni di Aurora dal PC: $it" }
            ?: "Le impostazioni di Aurora stanno sul PC: collega il PC per vederle e cambiarle.")
    }
    return true
}

@Composable
private fun SaveLine(st: AuroraSettingsState) {
    val (text, color) = when (st.save) {
        AuroraSettingsState.Save.SAVING -> "Salvo…" to MaterialTheme.colorScheme.onSurfaceVariant
        AuroraSettingsState.Save.SAVED -> "✓ Salvato" to Tokens.ok
        AuroraSettingsState.Save.ERROR -> "Non salvato" to Tokens.danger
        AuroraSettingsState.Save.IDLE -> return
    }
    Text(text, style = MaterialTheme.typography.labelMedium, color = color)
}

/** A key field with its own save button: keys are never shown again, only replaced or removed. */
@Composable
private fun KeyField(label: String, saved: Boolean, field: String, clearField: String, onSaved: (Boolean) -> Unit) {
    val c = LocalContainer.current
    val snackbar = LocalSnackbar.current
    val scope = rememberCoroutineScope()
    var key by remember { mutableStateOf("") }
    OutlinedTextField(key, { key = it }, label = { Text(if (saved) "$label (salvata: scrivi per sostituirla)" else label) }, singleLine = true,
        visualTransformation = PasswordVisualTransformation(), modifier = Modifier.fillMaxWidth())
    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        OutlinedButton(enabled = key.isNotBlank(), onClick = {
            scope.launch {
                c.jarvis.updateSettings(buildJsonObject { put(field, key.trim()) })
                    .onSuccess { key = ""; onSaved(true); snackbar.showSnackbar("✓ Chiave salvata sul PC") }
                    .onFailure { snackbar.showSnackbar("✗ " + (it.message ?: "Chiave non salvata")) }
            }
        }) { Text("Salva chiave") }
        if (saved) TextButton(onClick = {
            scope.launch { c.jarvis.updateSettings(buildJsonObject { put(clearField, true) }).onSuccess { onSaved(false); snackbar.showSnackbar("Chiave rimossa") } }
        }) { Text("Rimuovi chiave", color = Tokens.danger) }
    }
}

/** Settings → Aurora → Cervello: the order of the AI services, how Aurora answers, privacy; models and timeouts in "avanzate". */
@Composable
fun AuroraBrainPage(st: AuroraSettingsState, onBack: (() -> Unit)?, showAdvanced: Boolean, onToggleAdvanced: () -> Unit, appAi: @Composable ColumnScope.() -> Unit) {
    val c = LocalContainer.current
    val uri = LocalUriHandler.current
    val scope = rememberCoroutineScope()
    var chatGpt by remember { mutableStateOf<JsonObject?>(null) }
    var testResult by remember { mutableStateOf<String?>(null) }
    LaunchedEffect(st.loaded) { if (st.loaded) c.jarvis.chatGptStatus().onSuccess { chatGpt = it } }
    val chatGptConnected = chatGpt?.b("connected") == true
    fun test() {
        testResult = "Verifica in corso…"
        scope.launch {
            testResult = c.jarvis.test().fold({ r ->
                val o = r as? JsonObject
                if (o?.b("ok") == true) "✓ Connesso. Modelli: " + ((o["models"] as? JsonArray)?.take(10)?.joinToString { (it as? JsonPrimitive)?.contentOrNull.orEmpty() } ?: "—")
                else "✗ " + (o?.s("error") ?: "Nessuna risposta")
            }, { "✗ " + it.message })
        }
    }

    SettingsPageScaffold(SettingsPage.BRAIN, onBack, showAdvanced, onToggleAdvanced, advancedCount = if (st.loaded) 12 else 0,
        headerExtra = { SaveLine(st) },
        advanced = {
            SettingsSection("Modelli", SectionKind.ADVANCED) {
                SettingsBlock {
                    if (st.provider != "gemini") OutlinedTextField(st.baseUrl, { st.baseUrl = it.trim() },
                        label = { Text(if (st.provider == "freellmapi") "Indirizzo di FreeLLMAPI" else "Indirizzo (es. http://localhost:1234/v1)") },
                        singleLine = true, modifier = Modifier.fillMaxWidth())
                    ModelField(st.model, { st.model = it }, when (st.provider) { "gemini" -> "Modello (es. gemini-flash-latest)"; "freellmapi" -> "Modello (auto = sceglie FreeLLMAPI)"; else -> "Modello" },
                        load = { c.jarvis.models() }, extra = if (st.provider == "freellmapi") listOf("auto" to "auto (sceglie FreeLLMAPI)") else emptyList())
                    OutlinedTextField(st.fallbacks, { st.fallbacks = it }, label = { Text("Modelli di riserva, separati da virgola") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                    if (st.quickChat) {
                        ModelField(st.quickModel, { st.quickModel = it },
                            if (st.provider == "gemini") "Modello rapido (vuoto = gemini-flash-lite-latest)" else "Modello rapido (vuoto = il principale)",
                            load = { c.jarvis.models() }, extra = listOf("" to "Automatico"))
                        ModelField(st.deepModel, { st.deepModel = it }, "Modello per richieste difficili (vuoto = il principale)",
                            load = { c.jarvis.models() }, extra = listOf("" to "Il modello principale"))
                    }
                    OutlinedTextField(st.fastModel, { st.fastModel = it.trim() }, label = { Text("Modello veloce per richieste brevi (vuoto = no)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                    if (chatGptConnected) ModelField(st.chatGptModel, { st.chatGptModel = it }, "Modello ChatGPT (vuoto = il primo del tuo piano)",
                        load = { c.jarvis.chatGptModels() }, extra = listOf("" to "Automatico (segue il piano)"))
                }
            }
            SettingsSection("Ragionamento e tempi", SectionKind.ADVANCED) {
                SettingsChoiceRow("Ragionamento del modello", null, listOf("Predefinito", "Rapido", "Medio", "Profondo"),
                    listOf("", "low", "medium", "high").indexOf(st.reasoning).coerceAtLeast(0), { st.reasoning = listOf("", "low", "medium", "high")[it] })
                RowDivider()
                SettingsChoiceRow("Ragionamento per le richieste difficili", null, listOf("Basso", "Medio", "Alto"),
                    listOf("low", "medium", "high").indexOf(st.deepEffort).coerceAtLeast(0), { st.deepEffort = listOf("low", "medium", "high")[it] })
                RowDivider()
                SettingsBlock {
                    Text("Tempo massimo di risposta: ${st.timeout.roundToInt()} s", style = MaterialTheme.typography.bodyMedium)
                    NeonSlider((st.timeout - 10f) / 290f, { st.timeout = 10f + it * 290f }, {}, "Tempo massimo di risposta")
                }
                RowDivider()
                SettingsSwitchRow("Solo strumenti pertinenti", "Il modello riceve solo gli strumenti utili alla richiesta: meno token, risposte più rapide", st.smartTools, { st.smartTools = it })
                if (st.provider == "custom") { RowDivider(); SettingsSwitchRow("Niente ragionamento nascosto (Qwen3)", "Invia /no_think ai modelli locali Qwen3", st.noThink, { st.noThink = it }) }
                if (st.chatGptFirst) { RowDivider(); SettingsSwitchRow("Ricorda il sì per tutta la conversazione", "Dati sensibili: spento, Aurora chiede di nuovo per ogni messaggio", st.sensitiveRemember, { st.sensitiveRemember = it }) }
            }
            if (st.provider == "gemini" && st.openAiBackup) SettingsSection("Riserva", SectionKind.ADVANCED) {
                if (st.backupProvider == "freellmapi") {
                    SettingsSwitchRow("Riserva in parallelo",
                        "Se Gemini resta in silenzio qualche secondo (3,5 s per le chiacchiere, 6 s di solito, 14 s per \"pensa bene\"), Aurora chiede anche a FreeLLMAPI e usa la prima risposta.",
                        st.parallelBackup, { st.parallelBackup = it })
                    RowDivider()
                    SettingsBlock {
                        OutlinedTextField(st.freeUrl, { st.freeUrl = it.trim() }, label = { Text("Indirizzo (es. $FREE_LLM_API_URL)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                        ModelField(st.freeModel, { st.freeModel = it }, "Modello (auto = sceglie FreeLLMAPI)", load = { c.jarvis.models(backup = true) },
                            extra = listOf("auto" to "auto (sceglie FreeLLMAPI)"))
                    }
                } else SettingsBlock {
                    OutlinedTextField(st.openAiModel, { st.openAiModel = it.trim() }, label = { Text("Modello OpenAI (es. gpt-5-mini)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                }
            }
            SettingsSection("Verifica", SectionKind.ADVANCED) {
                SettingsButton("Prova connessione", { test() })
                testResult?.let { SettingsNote(it, if (it.startsWith("✓")) Tokens.ok else null) }
            }
            SettingsSection("Chat AI dell'app", SectionKind.ADVANCED, appAi)
        },
    ) {
        if (NeedsPc(st)) return@SettingsPageScaffold
        SettingsSection("Ordine dei motori") {
            SettingsNote("Aurora prova i motori in quest'ordine. Se uno è esaurito o lento passa da sola al successivo, e torna al primo appena è di nuovo disponibile.")
            var n = 0
            SettingsAccountRow((++n).toString(), "ChatGPT", "Il tuo piano",
                when {
                    !st.chatGptFirst -> SettingStatus("Spento", Tone.OFF)
                    chatGpt?.b("paused") == true -> SettingStatus("In pausa", Tone.WARN)
                    chatGptConnected -> SettingStatus("Pronto", Tone.OK)
                    else -> SettingStatus("Da collegare", Tone.WARN)
                }, step = true)
            RowDivider()
            SettingsAccountRow((++n).toString(), when (st.provider) { "gemini" -> "Gemini"; "freellmapi" -> "FreeLLMAPI"; else -> "Il tuo server" },
                when (st.provider) { "gemini" -> "Chiave gratuita di Google AI Studio"; "freellmapi" -> "Servizi AI gratuiti riuniti"; else -> "Compatibile OpenAI" },
                if (st.hasKey || st.provider == "custom") SettingStatus("Pronto", Tone.OK) else SettingStatus("Manca la chiave", Tone.WARN), step = true)
            if (st.provider == "gemini" && st.openAiBackup) {
                RowDivider()
                val ready = if (st.backupProvider == "freellmapi") st.hasFreeKey else st.hasOpenAiKey
                SettingsAccountRow((++n).toString(), st.backupLabel, if (st.backupProvider == "freellmapi") "Riserva gratuita" + if (st.parallelBackup) ", anche in parallelo" else "" else "Riserva a pagamento sul tuo account",
                    if (ready) SettingStatus("Pronto", Tone.OK) else SettingStatus("Manca la chiave", Tone.WARN), step = true)
            }
            RowDivider()
            SettingsSwitchRow("Usa ChatGPT per primo", if (chatGptConnected) "Spento: Aurora usa solo ${st.providerLabel} e la riserva" else "Collegalo in Account e collegamenti",
                st.chatGptFirst, { st.chatGptFirst = it })
        }
        SettingsSection("Motore principale") {
            SettingsChoiceRow("Servizio", null, listOf("Google Gemini", "FreeLLMAPI", "Altro (compatibile OpenAI)"),
                listOf("gemini", "freellmapi", "custom").indexOf(st.provider).coerceAtLeast(0), { i ->
                    when (i) {
                        0 -> { st.provider = "gemini"; if (st.model.isBlank() || !st.model.startsWith("gemini")) st.model = "gemini-flash-latest" }
                        1 -> { if (st.provider != "freellmapi") { st.baseUrl = FREE_LLM_API_URL; st.model = "auto"; st.fallbacks = ""; st.reasoning = "" }; st.provider = "freellmapi" }
                        else -> st.provider = "custom"
                    }
                })
            RowDivider()
            SettingsBlock {
                when (st.provider) {
                    "gemini" -> {
                        Text("API ufficiale Gemini con una chiave gratuita di Google AI Studio. Il piano gratuito ha limiti di richieste al minuto e al giorno; " +
                            "i dati del piano gratuito possono essere usati da Google per migliorare i modelli.",
                            style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        TextButton(onClick = { uri.openUri("https://aistudio.google.com/apikey") }) { Text("Crea la chiave su aistudio.google.com") }
                    }
                    "freellmapi" -> FreeLlmApiHelp { uri.openUri(FREE_LLM_API_PAGE) }
                    else -> OutlinedTextField(st.baseUrl, { st.baseUrl = it.trim() }, label = { Text("Indirizzo (es. http://localhost:1234/v1)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                }
                KeyField(when (st.provider) { "gemini" -> "Chiave API Gemini (AIza…)"; "freellmapi" -> "Chiave unificata FreeLLMAPI (freellmapi-…)"; else -> "Chiave API (se serve)" },
                    st.hasKey, "apiKey", "clearApiKey") { st.hasKey = it }
            }
        }
        SettingsSection("Come risponde") {
            SettingsChoiceRow("Stile di risposta", "Rapida usa modelli leggeri, Accurata ragiona di più (e consuma più richieste)",
                listOf("Rapida", "Equilibrata", "Accurata"), st.style, { st.style = it })
            RowDivider()
            SettingsSwitchRow("Sceglie il modello da sola",
                "Chiacchiere e \"rispondi veloce\" su un modello rapido; codice, calcoli, analisi e \"pensa bene\" con più ragionamento", st.quickChat, { st.quickChat = it })
            RowDivider()
            SettingsSwitchRow("Comandi comuni senza AI", "Apri app, ricerche, volume, messaggi, luci e prese, \"che canzone è\": subito, senza consumare richieste",
                st.localIntents, { st.localIntents = it })
        }
        if (st.provider == "gemini") SettingsSection("Riserva quando Gemini non risponde") {
            SettingsSwitchRow("Usa la riserva", "Limite gratuito finito, server sovraccarico o irraggiungibile: Aurora continua con la riserva finché Gemini torna",
                st.openAiBackup, { st.openAiBackup = it })
            if (st.openAiBackup) {
                RowDivider()
                SettingsChoiceRow("Riserva", if (st.backupProvider == "openai") "Le richieste a OpenAI sono a pagamento sul tuo account" else null,
                    listOf("FreeLLMAPI", "OpenAI"), if (st.backupProvider == "openai") 1 else 0, { st.backupProvider = if (it == 1) "openai" else "freellmapi" })
                RowDivider()
                SettingsBlock {
                    if (st.backupProvider == "freellmapi") KeyField("Chiave unificata FreeLLMAPI (freellmapi-…)", st.hasFreeKey, "freeLlmApiKey", "clearFreeLlmApiKey") { st.hasFreeKey = it }
                    else {
                        KeyField("Chiave OpenAI (sk-…)", st.hasOpenAiKey, "openAiKey", "clearOpenAiKey") { st.hasOpenAiKey = it }
                        TextButton(onClick = { uri.openUri("https://platform.openai.com/api-keys") }) { Text("Crea la chiave su platform.openai.com") }
                    }
                }
            }
        }
        SettingsSection("Privacy") {
            SettingsSwitchRow("Proteggi i dati sensibili",
                "Se ChatGPT non è disponibile e la richiesta contiene dati sensibili, Aurora non passa da sola a Gemini o FreeLLMAPI: ti chiede conferma sul telefono",
                st.sensitiveGuard, { st.sensitiveGuard = it })
            if (st.sensitiveGuard) {
                RowDivider()
                SettingsChoiceRow("Quanto essere prudente",
                    if (st.sensitiveLevel == "strict") "IBAN, carte, codice fiscale, password o PIN con il loro valore, chiavi API, documenti, referti. Pochi falsi allarmi."
                    else "Anche parole di salute (farmaci, sintomi…) e menzioni di PIN o CVV senza il valore. Più avvisi.",
                    listOf("Solo dati precisi", "Anche menzioni"), if (st.sensitiveLevel == "broad") 1 else 0, { st.sensitiveLevel = if (it == 1) "broad" else "strict" })
            }
            if (chatGptConnected) {
                RowDivider()
                SettingsBlock { TextButton(onClick = { uri.openUri("https://chatgpt.com/#settings/DataControls") }) { Text("Disattiva l'addestramento in ChatGPT (Controlli dati)") } }
            }
        }
    }
}

/** Settings → Aurora → Memoria. */
@Composable
fun AuroraMemoryPage(st: AuroraSettingsState, onBack: (() -> Unit)?) {
    val c = LocalContainer.current
    val snackbar = LocalSnackbar.current
    val scope = rememberCoroutineScope()
    SettingsPageScaffold(SettingsPage.MEMORY, onBack, false, {}, headerExtra = { SaveLine(st) },
        danger = {
            SettingsButton("Cancella le preferenze ricordate", {
                scope.launch { c.jarvis.clearMemory().onSuccess { snackbar.showSnackbar("Memoria di Aurora cancellata") } }
            }, ButtonKind.DANGER, enabled = st.loaded)
        },
    ) {
        if (NeedsPc(st)) return@SettingsPageScaffold
        SettingsSection("Appunti") {
            SettingsNote("Aurora salva le cose importanti come file di testo in una cartella del PC e, a ogni richiesta, usa solo quelli utili. " +
                "Per averli anche su Google Drive scegli una cartella di Google Drive per desktop (per esempio G:\\Il mio Drive\\Aurora) o di OneDrive: " +
                "la sincronizzazione la fa il loro programma.")
            RowDivider()
            SettingsBlock {
                OutlinedTextField(st.notesFolder, { st.notesFolder = it }, label = { Text("Cartella della memoria sul PC (vuoto = predefinita)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                if (st.notesInUse.isNotBlank()) Text("In uso: ${st.notesInUse}", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
        }
    }
}

/** Settings → Aurora → Voce e ascolto: the voice (this phone), answers aloud, "Aurora, svegliati". */
@Composable
fun AuroraVoicePage(onBack: (() -> Unit)?) {
    val c = LocalContainer.current
    val snackbar = LocalSnackbar.current
    val scope = rememberCoroutineScope()
    val speak by c.jarvis.voice.speakReplies.collectAsState()
    val wake by c.jarvis.wakeWord.collectAsStateWithLifecycle()
    val mic = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        if (granted) c.jarvis.setWakeWord(true)
        else scope.launch { snackbar.showSnackbar("Senza il permesso del microfono Aurora non può sentire \"Aurora, svegliati\"") }
    }
    SettingsPageScaffold(SettingsPage.VOICE, onBack, false, {}) {
        SettingsSection("Risposte") {
            SettingsSwitchRow("Leggi le risposte ad alta voce", "Su questo dispositivo, con la voce scelta qui sotto", speak, { c.jarvis.voice.setSpeakReplies(it) })
        }
        SettingsSection("Voce di Aurora") { SettingsBlock { VoiceSection(c.jarvis.voice) } }
        SettingsSection("Ascolto") {
            SettingsSwitchRow("«Aurora, svegliati»", "Riconosciuta solo su questo dispositivo, senza internet. Serve il permesso del microfono.", wake, { on ->
                when {
                    !on -> c.jarvis.setWakeWord(false)
                    c.jarvis.hasMicPermission() -> c.jarvis.setWakeWord(true)
                    else -> mic.launch(Manifest.permission.RECORD_AUDIO)
                }
            })
        }
        SettingsSection("Frasi tue") { AuroraPhrasesBlock() }
    }
}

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

/** Status of a service signed in on the PC, read through Aurora; null while unknown. */
fun auroraAccountStatus(o: JsonObject?): SettingStatus? = when {
    o == null -> null
    o.s("login") == "waiting" -> SettingStatus("In attesa", Tone.INFO)
    o.b("paused") == true -> SettingStatus("In pausa", Tone.WARN)
    o.b("connected") == true -> SettingStatus("Collegato", Tone.OK)
    o.s("login") == "error" -> SettingStatus("Errore", Tone.ERROR)
    else -> SettingStatus("Non collegato", Tone.OFF)
}

/**
 * ChatGPT sign-in (Account e collegamenti): the user's own plan (Free, Go, Plus…); the login opens in the PC's browser
 * and the tokens stay on the PC. [onStatus] reports every change to the row above.
 */
@Composable
fun ChatGptAccount(onStatus: (JsonObject) -> Unit) {
    val c = LocalContainer.current
    val snackbar = LocalSnackbar.current
    val scope = rememberCoroutineScope()
    var status by remember { mutableStateOf<JsonObject?>(null) }
    var watching by remember { mutableStateOf(false) }
    fun set(o: JsonObject) { status = o; onStatus(o) }
    val connected = status?.b("connected") == true
    val login = status?.s("login")
    LaunchedEffect(Unit) { c.jarvis.chatGptStatus().onSuccess { set(it) } }
    LaunchedEffect(watching) {
        if (!watching) return@LaunchedEffect
        var last: JsonObject? = null
        while (true) {
            delay(2000)
            last = c.jarvis.chatGptStatus().getOrNull() ?: break
            set(last)
            if (last.s("login") != "waiting") break
        }
        when (last?.s("login")) {
            "connected" -> snackbar.showSnackbar("✓ ChatGPT collegato ad Aurora" + (last?.s("planName")?.let { " (piano $it)" } ?: ""))
            "error" -> snackbar.showSnackbar("✗ ChatGPT: " + (last?.s("error") ?: "accesso non riuscito"))
        }
        watching = false
    }
    Text(when {
        connected -> "Collegato" + (status?.s("email")?.let { " come $it" } ?: "") + (status?.s("planName")?.let { ", piano $it" } ?: "") +
            ". Quando il limite del piano finisce Aurora passa da sola al motore successivo e torna a ChatGPT appena il limite si azzera."
        login == "waiting" -> "Accedi a ChatGPT nella pagina che si è aperta nel browser del PC…"
        else -> "Accedi con il tuo account ChatGPT (anche Free o Go): la pagina di accesso si apre nel browser del PC, la password la scrivi solo lì. " +
            "Usa lo stesso accesso di Codex: non è un'integrazione ufficiale e OpenAI potrebbe bloccarla."
    }, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
    if (status?.b("paused") == true) Text("In pausa: " + (status?.s("pauseReason") ?: ""), style = MaterialTheme.typography.bodySmall, color = Tokens.warn)
    if (login == "error") Text("Ultimo tentativo: " + (status?.s("error") ?: "errore"), style = MaterialTheme.typography.bodySmall, color = Tokens.danger)
    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        OutlinedButton(enabled = login != "waiting", onClick = {
            scope.launch {
                c.jarvis.chatGptLogin()
                    .onSuccess { set(it); watching = true; snackbar.showSnackbar("Pagina di accesso a ChatGPT aperta sul PC") }
                    .onFailure { snackbar.showSnackbar("✗ " + (it.message ?: "Accesso non riuscito")) }
            }
        }) { Text(if (connected) "Accedi di nuovo" else "Accedi a ChatGPT") }
        if (connected) TextButton(onClick = {
            scope.launch { c.jarvis.chatGptLogout().onSuccess { set(it); snackbar.showSnackbar("ChatGPT scollegato") } }
        }) { Text("Esci", color = Tokens.danger) }
    }
}

/**
 * Spotify for Aurora (Account e collegamenti): "Aurora, metti …" starts the music. Needs Premium and the user's own free
 * app on developer.spotify.com; the login opens in the PC's browser.
 */
@Composable
fun SpotifyAuroraAccount(onStatus: (JsonObject) -> Unit) {
    val c = LocalContainer.current
    val snackbar = LocalSnackbar.current
    val uri = LocalUriHandler.current
    val scope = rememberCoroutineScope()
    var status by remember { mutableStateOf<JsonObject?>(null) }
    var clientId by remember { mutableStateOf("") }
    var watching by remember { mutableStateOf(false) }
    fun set(o: JsonObject) { status = o; onStatus(o) }
    val connected = status?.b("connected") == true
    val login = status?.s("login")
    LaunchedEffect(Unit) { c.jarvis.spotifyStatus().onSuccess { set(it); clientId = it.s("clientId").orEmpty() } }
    LaunchedEffect(watching) {
        if (!watching) return@LaunchedEffect
        var last: JsonObject? = null
        while (true) {
            delay(2000)
            last = c.jarvis.spotifyStatus().getOrNull() ?: break
            set(last)
            if (last.s("login") != "waiting") break
        }
        when (last?.s("login")) {
            "connected" -> snackbar.showSnackbar("✓ Spotify collegato ad Aurora")
            "error" -> snackbar.showSnackbar("✗ Spotify: " + (last?.s("error") ?: "collegamento non riuscito"))
        }
        watching = false
    }
    Text(when {
        connected -> "Collegato. Chiedi ad Aurora \"metti Blinding Lights\" o \"qualcosa di rilassante\": la musica parte su Spotify (sul PC se è aperto)."
        login == "waiting" -> "Accedi a Spotify nella pagina che si è aperta nel browser del PC…"
        else -> "Per far partire la musica serve Spotify Premium e una tua app gratuita per sviluppatori (regola di Spotify). Una volta sola:\n" +
            "1. Apri developer.spotify.com/dashboard e crea un'app (nome a piacere, API: Web API).\n" +
            "2. In Redirect URI aggiungi esattamente $SPOTIFY_REDIRECT\n" +
            "3. Copia qui il Client ID e premi Collega: il login si apre nel browser del PC."
    }, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
    if (login == "error") Text("Ultimo tentativo: " + (status?.s("error") ?: "errore"), style = MaterialTheme.typography.bodySmall, color = Tokens.danger)
    if (!connected) {
        TextButton(onClick = { uri.openUri("https://developer.spotify.com/dashboard") }) { Text("Apri developer.spotify.com") }
        OutlinedTextField(clientId, { clientId = it.trim() }, label = { Text("Client ID della tua app Spotify") }, singleLine = true, modifier = Modifier.fillMaxWidth())
    }
    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        if (connected) OutlinedButton(onClick = {
            scope.launch { c.jarvis.spotifyDisconnect().onSuccess { set(it); snackbar.showSnackbar("Spotify scollegato") } }
        }) { Text("Scollega") }
        else OutlinedButton(enabled = clientId.isNotBlank() && login != "waiting", onClick = {
            scope.launch {
                c.jarvis.spotifySetClientId(clientId)
                    .mapCatching { c.jarvis.spotifyConnect().getOrThrow() }
                    .onSuccess { set(it); watching = true; snackbar.showSnackbar("Login di Spotify aperto sul PC") }
                    .onFailure { snackbar.showSnackbar("✗ " + (it.message ?: "Collegamento non riuscito")) }
            }
        }) { Text("Collega") }
    }
}

/**
 * Aurora's voice, stored on this phone: a Microsoft neural voice (read on the PC by edge-tts, free, no key) or one of
 * the phone's own voices (engine: Google, Samsung, SherpaTTS…), each with a sample. When the neural voice fails the
 * phone's voice takes over.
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
    Text("Voci Microsoft (gratis, preparate dal PC)", style = MaterialTheme.typography.labelLarge)
    CloudPreset.ALL.forEach { p -> VoiceRow(p.label, null, cloud?.id == p.id, { voice.setCloudPreset(p) }) { voice.previewCloud(p) } }
    if (cloudError != null) Text("Voce Microsoft non disponibile, uso quella del telefono: $cloudError", style = MaterialTheme.typography.bodySmall, color = Tokens.danger)
    Text("Sul PC serve il programma gratuito edge-tts (una volta sola, nel terminale: pip install edge-tts). Usa il servizio di lettura " +
        "di Edge, che non è ufficiale: se smette di funzionare, Aurora parla con la voce del telefono scelta qui sotto.",
        style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
    Text("Voci del telefono (anche offline)", style = MaterialTheme.typography.labelLarge)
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
