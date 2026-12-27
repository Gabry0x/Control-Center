package com.pcc.app.features.settings

import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.foundation.layout.heightIn
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.SystemUpdate
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Icon
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.AppContainer
import com.pcc.app.LocalContainer
import com.pcc.app.LocalSnackbar
import com.pcc.app.ui.components.PccCard
import com.pcc.app.ui.components.SectionTitle
import com.pcc.app.ui.theme.Tokens
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.launch
import androidx.compose.material3.SnackbarHostState

/** Settings → Aggiornamenti: versions of the app and of the agent, manual check, install buttons. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun UpdatesCard(embedded: Boolean = false) {
    val c = LocalContainer.current
    val status by c.updater.status.collectAsStateWithLifecycle()
    val progress by c.updater.progress.collectAsStateWithLifecycle()
    val snackbar = LocalSnackbar.current
    val scope = rememberCoroutineScope()
    var checking by remember { mutableStateOf(false) }
    val s = status

    CardOrInline(embedded, header = { SectionTitle("Aggiornamenti") }) {
        Text("App: ${c.updater.installedVersion}" + (s?.let { " · Agent PC: ${it.currentVersion}" } ?: ""), style = MaterialTheme.typography.bodyMedium)
        when {
            s == null -> Text("Collega un PC: è l'agent a controllare gli aggiornamenti su GitHub.", style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
            s.lastError != null -> Text("Ultimo controllo non riuscito: ${s.lastError}", style = MaterialTheme.typography.labelSmall, color = Tokens.danger)
            s.latestVersion != null -> Text("Ultima release: ${s.latestVersion}" + (s.lastCheck?.let { " · controllata ${it.take(16).replace('T', ' ')}" } ?: ""),
                style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
        }
        progress?.let { LinearProgressIndicator(progress = { it }, modifier = Modifier.fillMaxWidth()) }
        FlowRow {
            TextButton(enabled = !checking && c.agent() != null, onClick = {
                checking = true
                scope.launch {
                    val r = c.agent()?.let { c.updater.check(it) }
                    checking = false
                    snackbar.showSnackbar(r?.fold({ st ->
                        st.lastError ?: when {
                            st.checking -> "Il download è ancora in corso: riprova tra qualche minuto"
                            c.updater.appUpdateAvailable(st) || st.agentUpdateReady -> "Aggiornamento ${st.latestVersion} disponibile"
                            else -> "Tutto aggiornato"
                        }
                    }, { it.message ?: "Controllo non riuscito" }) ?: "Nessun PC collegato")
                }
            }) { Text(if (!checking) "Controlla ora" else if (s?.checking == true) "Scarico l'aggiornamento…" else "Controllo…") }
            if (c.updater.appUpdateAvailable(s)) Button(enabled = progress == null, onClick = { installApp(c, scope, snackbar) }) { Text("Aggiorna app a ${s?.apkVersion}") }
            if (s?.agentUpdateReady == true) TextButton(onClick = {
                scope.launch {
                    c.agent()?.let { c.updater.installAgent(it) }?.fold(
                        { snackbar.showSnackbar("Conferma la richiesta di amministratore sul PC: l'agent si riavvia da solo.") },
                        { snackbar.showSnackbar(it.message ?: "Aggiornamento dell'agent non avviato") })
                }
            }) { Text("Aggiorna agent PC a ${s?.latestVersion}") }
        }
    }
}

private fun installApp(c: AppContainer, scope: CoroutineScope, snackbar: SnackbarHostState) {
    // App scope: the download must survive leaving the screen.
    c.scope.launch {
        val message = c.installAppUpdate().fold({ it }, { it.message ?: "Aggiornamento non riuscito" })
        scope.launch { snackbar.showSnackbar(message) }
    }
}

/** Shown once per app start when the agent has a newer APK than the installed app. */
@Composable
fun AppUpdateDialog() {
    val c = LocalContainer.current
    val status by c.updater.status.collectAsStateWithLifecycle()
    val dismissed by c.updater.dismissed.collectAsStateWithLifecycle()
    val progress by c.updater.progress.collectAsStateWithLifecycle()
    val snackbar = LocalSnackbar.current
    val scope = rememberCoroutineScope()
    val s = status ?: return
    if (!c.updater.appUpdateAvailable(s) || dismissed == s.apkVersion) return
    AlertDialog(
        onDismissRequest = { c.updater.dismissed.value = s.apkVersion },
        icon = { Icon(Icons.Rounded.SystemUpdate, null) },
        title = { Text("Aggiornamento ${s.apkVersion}") },
        text = {
            Column(Modifier.heightIn(max = 320.dp).verticalScroll(rememberScrollState())) {
                Text("È disponibile una nuova versione dell'app (installata: ${c.updater.installedVersion}). Il PC l'ha già scaricata.")
                s.releaseNotes?.takeIf { it.isNotBlank() }?.let { Text("\n" + it, style = MaterialTheme.typography.bodySmall, color = Tokens.muted) }
                progress?.let { LinearProgressIndicator(progress = { it }, modifier = Modifier.fillMaxWidth()) }
            }
        },
        confirmButton = {
            TextButton(enabled = progress == null, onClick = { installApp(c, scope, snackbar); c.updater.dismissed.value = s.apkVersion }) { Text("Aggiorna") }
        },
        dismissButton = { TextButton(onClick = { c.updater.dismissed.value = s.apkVersion }) { Text("Più tardi") } },
    )
}
