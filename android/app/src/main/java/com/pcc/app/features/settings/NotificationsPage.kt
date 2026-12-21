package com.pcc.app.features.settings

import android.Manifest
import android.net.Uri
import android.os.Build
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.LocalSnackbar
import com.pcc.app.features.push.PushNotices
import com.pcc.app.net.ConnectionState
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.push.PushCrypto
import com.pcc.core.push.PushOptions
import com.pcc.core.push.ReminderItem
import kotlinx.coroutines.launch

/**
 * Impostazioni → Notifiche: link the user's Firebase project once (two files from the Firebase console), choose which
 * notifications the PC sends and when to keep quiet, send a test, see the reminders still to ring.
 */
@Composable
fun NotificationsPage(onBack: (() -> Unit)?) {
    val c = LocalContainer.current
    val context = LocalContext.current
    val snackbar = LocalSnackbar.current
    val scope = rememberCoroutineScope()
    val connection by c.events.state.collectAsStateWithLifecycle()
    val status by c.pushStatus.collectAsStateWithLifecycle()
    val connected = connection == ConnectionState.CONNECTED
    var allowed by remember { mutableStateOf(PushNotices.canShow(context)) }
    var busy by remember { mutableStateOf(false) }
    var serviceAccount by remember { mutableStateOf<String?>(null) }
    var googleServices by remember { mutableStateOf<String?>(null) }
    val reminders = remember { mutableStateListOf<ReminderItem>() }

    LaunchedEffect(connected) {
        if (!connected) return@LaunchedEffect
        c.syncPush().join()
        c.agent()?.let { a -> runCatching { a.reminders() }.onSuccess { reminders.clear(); reminders.addAll(it) } }
    }

    fun send(done: String? = null, call: suspend (com.pcc.core.agent.AgentClient) -> com.pcc.core.push.PushStatus) {
        busy = true
        scope.launch {
            c.updatePush(call).onSuccess { s ->
                when {
                    s.sent == 0 -> snackbar.showSnackbar(s.lastError?.let { "Non inviata: $it" } ?: "Nessun telefono registrato: riapri questa pagina con il PC collegato")
                    done != null -> snackbar.showSnackbar(done)
                }
            }.onFailure { snackbar.showSnackbar("Non riuscito: ${it.message}") }
            busy = false
        }
    }

    // At most 256 kB: the Firebase files are a few kB, a photo or video picked by mistake is not read whole.
    fun readText(uri: Uri?): String? = uri?.let { u ->
        runCatching { context.contentResolver.openInputStream(u)!!.use { input ->
            val out = java.io.ByteArrayOutputStream()
            val buf = ByteArray(8192)
            while (out.size() < 256 * 1024) { val n = input.read(buf); if (n < 0) break; out.write(buf, 0, n) }
            out.toByteArray().decodeToString() } }.getOrNull()
    }
    fun uploadWhenReady() {
        val sa = serviceAccount ?: return
        val gs = googleServices ?: return
        send("Firebase collegato") { a -> a.setPushFirebase(sa, gs) }
        serviceAccount = null; googleServices = null
        scope.launch { c.syncPush().join() }
    }
    // Every file is offered ("*/*"): many file managers give .json no type or a different one and would hide it. Which
    // file is which is recognised from its content, so they can be picked together or one at a time, in any order.
    val pickFiles = rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { uris ->
        var unknown = 0
        uris.forEach { uri ->
            val text = readText(uri)
            when (text?.let(::firebaseFileKind)) {
                FirebaseFile.SERVICE_ACCOUNT -> serviceAccount = text
                FirebaseFile.GOOGLE_SERVICES -> googleServices = text
                else -> unknown++
            }
        }
        if (unknown > 0) scope.launch { snackbar.showSnackbar("Questo non è uno dei due file di Firebase: servono la chiave dell'account di servizio e google-services.json") }
        uploadWhenReady()
    }
    val askPermission = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { allowed = it }

    SettingsPageScaffold(SettingsPage.NOTIFICATIONS, onBack, false, {}) {
        val s = status
        SettingsSection("Su questo telefono") {
            if (!allowed && Build.VERSION.SDK_INT >= 33) {
                SettingsNote("Android non permette ancora all'app di mostrare notifiche.", Tokens.warn)
                SettingsButton("Consenti le notifiche", { askPermission.launch(Manifest.permission.POST_NOTIFICATIONS) }, ButtonKind.PRIMARY)
                RowDivider()
            }
            val (line, tone) = when {
                !connected -> "Collega il PC per vederle" to Tone.OFF
                s == null -> "Aggiorna l'agent del PC" to Tone.WARN
                !s.configured -> "Firebase da collegare" to Tone.WARN
                !s.thisDevice -> "Telefono non registrato" to Tone.WARN
                else -> "Attive" to Tone.OK
            }
            SettingsValueRow("Stato", line, s?.projectId?.let { "Progetto Firebase $it · ${s.devices} dispositivi" }, tone.color())
            s?.lastError?.let { SettingsNote("Ultimo problema: $it", Tokens.warn) }
            if (s?.configured == true) {
                RowDivider()
                SettingsButton("Invia una prova", { send("Inviata: dovrebbe arrivare tra pochi secondi") { it.testPush() } }, enabled = connected && !busy && s.thisDevice)
                if (s.thisDevice) SettingsButton("Non ricevere più su questo telefono", {
                    busy = true
                    scope.launch {
                        val pc = c.settings.current.activePc
                        runCatching { c.push.unregister(c.agent()!!, pc!!.agentId) }.onSuccess { c.updatePush { _ -> it } }
                            .onFailure { snackbar.showSnackbar("Non riuscito: ${it.message}") }
                        busy = false
                    }
                }, enabled = connected && !busy)
                else SettingsButton("Ricevi su questo telefono", { scope.launch { c.syncPush().join() } }, ButtonKind.PRIMARY, enabled = connected && !busy)
            }
        }

        SettingsSection("Firebase (si fa una volta)") {
            if (s?.configured == true) {
                SettingsNote("Collegato al tuo progetto «${s.projectId}». Google trasporta le notifiche ma non può leggerle: sono cifrate con una chiave che conoscono solo il PC e questo telefono.")
                SettingsButton("Scollega Firebase", { send("Firebase scollegato") { it.clearPushFirebase() } }, ButtonKind.DANGER, enabled = connected && !busy)
            } else {
                SettingsNote("Gratis, con il tuo account Google. Su console.firebase.google.com: crea un progetto, aggiungi un'app Android con nome pacchetto com.pcc.app e scarica google-services.json; poi in Impostazioni progetto → Account di servizio → «Genera nuova chiave privata». La guida passo passo è nel README (documentation/NOTIFICHE.md).")
                SettingsButton("Scegli i due file di Firebase", { pickFiles.launch(arrayOf("*/*")) }, ButtonKind.PRIMARY, enabled = connected && !busy)
                SettingsNote((if (serviceAccount == null) "○" else "✓") + " Chiave dell'account di servizio (.json)\n" +
                    (if (googleServices == null) "○" else "✓") + " google-services.json\n" +
                    "Nel selettore apri la cartella dove li hai salvati (di solito Download, dal menu ☰ in alto a sinistra). Puoi sceglierli insieme tenendo premuto il primo.")
                if (!connected) SettingsNote("Collega il PC: i file vengono salvati lì, cifrati.")
            }
        }

        if (s != null) {
            val o = s.options
            fun save(n: PushOptions) = send { it.setPushOptions(n) }
            SettingsSection("Aurora") {
                SettingsSwitchRow("Promemoria e timer", "«Ricordami alle 18 di…», «timer 10 minuti»", o.reminders, { save(o.copy(reminders = it)) }, enabled = connected)
                RowDivider()
                SettingsSwitchRow("Briefing del mattino", "Meteo, appuntamenti, email e attività in scadenza", o.briefing, { save(o.copy(briefing = it)) }, enabled = connected)
                if (o.briefing) TimeField("Ora del briefing", o.briefingTime, connected) { save(o.copy(briefingTime = it)) }
                RowDivider()
                SettingsSwitchRow("Ricerca pronta", "Quando una ricerca lunga è finita", o.research, { save(o.copy(research = it)) }, enabled = connected)
                RowDivider()
                SettingsSwitchRow("Domande di Aurora", "Quando aspetta il tuo sì e l'app è chiusa", o.questions, { save(o.copy(questions = it)) }, enabled = connected)
                RowDivider()
                SettingsSwitchRow("Scadenze del frigo", "Il cibo che sta per scadere, una volta al giorno", o.fridge, { save(o.copy(fridge = it)) }, enabled = connected)
                if (o.fridge) {
                    TimeField("Ora dell'avviso", o.fridgeTime, connected) { save(o.copy(fridgeTime = it)) }
                    val ahead = listOf(0, 1, 2, 3, 5)
                    SettingsChoiceRow("Quanto prima", null, ahead.map { if (it == 0) "il giorno stesso" else if (it == 1) "1 giorno" else "$it giorni" },
                        ahead.indexOf(o.fridgeDays).coerceAtLeast(0), { save(o.copy(fridgeDays = ahead[it])) }, enabled = connected)
                }
            }
            SettingsSection("Google") {
                SettingsSwitchRow("Email importanti", "Nuove email che Gmail segna come importanti (niente newsletter)", o.mail, { save(o.copy(mail = it)) }, enabled = connected)
                RowDivider()
                SettingsSwitchRow("Appuntamenti", "Poco prima che inizino", o.calendar, { save(o.copy(calendar = it)) }, enabled = connected)
                if (o.calendar) {
                    val leads = listOf(5, 10, 15, 30, 60)
                    SettingsChoiceRow("Quanto prima", null, leads.map { "$it min" }, leads.indexOf(o.calendarLeadMinutes).coerceAtLeast(0),
                        { save(o.copy(calendarLeadMinutes = leads[it])) }, enabled = connected)
                }
                SettingsNote("Servono Gmail e Calendario collegati in Account e collegamenti → Google.")
            }
            SettingsSection("Orario di silenzio") {
                SettingsSwitchRow("Silenzio di notte", "Email, appuntamenti, ricerche, briefing e frigo aspettano; promemoria e domande suonano comunque", o.quiet,
                    { save(o.copy(quiet = it)) }, enabled = connected)
                if (o.quiet) Row(Modifier.fillMaxWidth().padding(horizontal = 14.dp), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                    TimeField("Dalle", o.quietFrom, connected, Modifier.weight(1f), inline = true) { save(o.copy(quietFrom = it)) }
                    TimeField("Alle", o.quietTo, connected, Modifier.weight(1f), inline = true) { save(o.copy(quietTo = it)) }
                }
            }
        }

        if (reminders.isNotEmpty()) SettingsSection("Promemoria in arrivo") {
            reminders.toList().forEachIndexed { i, r ->
                if (i > 0) RowDivider()
                Row(Modifier.fillMaxWidth().padding(start = 14.dp, end = 6.dp, top = 6.dp, bottom = 6.dp), verticalAlignment = Alignment.CenterVertically) {
                    androidx.compose.foundation.layout.Column(Modifier.weight(1f)) {
                        Text(r.text, style = MaterialTheme.typography.bodyMedium)
                        Text((if (r.timer) "Timer, " else "") + r.`when`, style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
                    }
                    TextButton(onClick = {
                        scope.launch {
                            runCatching { c.agent()!!.cancelReminder(r.id) }.onSuccess { reminders.remove(r) }.onFailure { snackbar.showSnackbar("Non riuscito: ${it.message}") }
                        }
                    }, enabled = connected) { Text("Cancella", color = Tokens.danger) }
                }
            }
        }
    }
}

/** HH:mm, saved as soon as it is a valid time. */
@Composable
private fun TimeField(label: String, value: String, enabled: Boolean, modifier: Modifier = Modifier, inline: Boolean = false, onSave: (String) -> Unit) {
    var text by remember(value) { mutableStateOf(value) }
    val valid = PushCrypto.isTime(text)
    OutlinedTextField(
        text, { t -> text = t.take(5); if (PushCrypto.isTime(text) && text.trim() != value) onSave(text.trim().padStart(5, '0')) },
        (if (inline) modifier else modifier.fillMaxWidth().padding(horizontal = 14.dp, vertical = 6.dp)),
        enabled = enabled, singleLine = true, label = { Text(label) }, isError = !valid,
        supportingText = if (valid) null else ({ Text("Formato HH:MM, per esempio 07:30") }),
        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
    )
}

private enum class FirebaseFile { SERVICE_ACCOUNT, GOOGLE_SERVICES }

/** Which Firebase file this is, from its content (the PC checks it again in full). */
private fun firebaseFileKind(text: String): FirebaseFile? {
    val root = runCatching { kotlinx.serialization.json.Json.parseToJsonElement(text) as? kotlinx.serialization.json.JsonObject }.getOrNull() ?: return null
    return when {
        (root["type"] as? kotlinx.serialization.json.JsonPrimitive)?.content == "service_account" -> FirebaseFile.SERVICE_ACCOUNT
        root.containsKey("project_info") -> FirebaseFile.GOOGLE_SERVICES
        else -> null
    }
}
