package com.pcc.app.features.settings

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Mail
import androidx.compose.material3.FilterChip
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalUriHandler
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.unit.dp
import com.pcc.app.LocalContainer
import com.pcc.app.LocalSnackbar
import com.pcc.app.ui.components.CardHeader
import com.pcc.app.ui.components.GlassCard
import com.pcc.app.ui.components.StatusPill
import com.pcc.app.ui.theme.Tokens
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.contentOrNull

/**
 * The only Google screen of the app: linking the account Aurora uses for Gmail and Calendar. There is no mail or
 * calendar UI: everything else happens by talking or writing to Aurora. The OAuth client is the user's own (Google Cloud
 * Console, type "Desktop app"); the consent page opens in the PC's browser and the tokens stay on the PC.
 */
@Composable
internal fun GoogleAccountCard(embedded: Boolean = false, onStatus: (JsonObject) -> Unit = {}) {
    val c = LocalContainer.current
    val snackbar = LocalSnackbar.current
    val uri = LocalUriHandler.current
    val scope = rememberCoroutineScope()
    var status by remember { mutableStateOf<JsonObject?>(null) }
    LaunchedEffect(status) { status?.let(onStatus) }
    var clientId by remember { mutableStateOf("") }
    var secret by remember { mutableStateOf("") }
    var watching by remember { mutableStateOf(false) }
    var access by remember { mutableStateOf("full") }
    fun JsonObject.s(k: String) = (this[k] as? JsonPrimitive)?.contentOrNull
    fun JsonObject.b(k: String) = (this[k] as? JsonPrimitive)?.booleanOrNull == true
    val connected = status?.b("connected") == true
    val hasSecret = status?.b("hasSecret") == true
    val login = status?.s("login")

    LaunchedEffect(Unit) { c.jarvis.googleStatus().onSuccess { status = it; clientId = it.s("clientId").orEmpty(); access = it.s("access") ?: "full" } }
    // While the consent page is open on the PC, follow it until Google answers.
    LaunchedEffect(watching) {
        if (!watching) return@LaunchedEffect
        var last: JsonObject? = null
        while (true) {
            delay(2000)
            last = c.jarvis.googleStatus().getOrNull() ?: break
            status = last
            if (last.s("login") != "waiting") break
        }
        when (last?.s("login")) {
            "connected" -> snackbar.showSnackbar("✓ Google collegato ad Aurora")
            "error" -> snackbar.showSnackbar("✗ Google: " + (last?.s("error") ?: "collegamento non riuscito"))
        }
        watching = false
    }

    CardOrInline(embedded, header = {
        CardHeader("Account Google", Icons.Rounded.Mail, Tokens.cyan) {
            StatusPill(if (connected) "Collegato" else "Non collegato", if (connected) Tokens.ok else Tokens.muted)
        }
        Spacer(Modifier.height(8.dp))
    }) {
        Text(when {
            connected -> "Collegato" + (status?.s("email")?.let { " come $it" } ?: "") + ". Chiedi ad Aurora \"cosa ho oggi?\", \"leggimi le email di oggi\", " +
                "\"rispondi che confermo\", \"aggiungi una riunione venerdì alle 15\". Prima di inviare, eliminare o invitare qualcuno ti chiede conferma. " +
                "Il collegamento resta sul PC e puoi toglierlo quando vuoi."
            login == "waiting" -> "Accedi a Google nella pagina che si è aperta nel browser del PC…"
            else -> "Collega il tuo account perché Aurora usi Gmail e Calendar quando glielo chiedi. Una volta sola, sulla Google Cloud Console:\n" +
                "1. Crea un progetto e attiva Gmail API e Google Calendar API.\n" +
                "2. Configura la schermata di consenso (tipo Esterno) e aggiungi il tuo indirizzo tra gli utenti di test.\n" +
                "3. Crea un client OAuth di tipo \"App desktop\" e copia qui Client ID e client secret.\n" +
                "La guida completa è nel file documentation/GOOGLE.md del progetto."
        }, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        if (connected) {
            Spacer(Modifier.height(4.dp))
            Text("Permessi: posta " + access(status?.s("gmail")) + " · calendario " + access(status?.s("calendar")),
                style = MaterialTheme.typography.bodySmall)
        }
        Spacer(Modifier.height(6.dp))
        Text("Cosa può fare Aurora (vale al prossimo collegamento)", style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            FilterChip(access == "read", { access = "read" }, { Text("Solo leggere") })
            FilterChip(access == "full", { access = "full" }, { Text("Leggere e scrivere") })
        }
        if (login == "error") Text("Ultimo tentativo: " + (status?.s("error") ?: "errore"), style = MaterialTheme.typography.bodySmall, color = Tokens.danger)
        if (!connected) {
            TextButton(onClick = { runCatching { uri.openUri("https://console.cloud.google.com/apis/credentials") } }) { Text("Apri Google Cloud Console") }
            OutlinedTextField(clientId, { clientId = it.trim() }, label = { Text("Client ID") }, singleLine = true, modifier = Modifier.fillMaxWidth())
            OutlinedTextField(secret, { secret = it.trim() }, label = { Text(if (hasSecret) "Client secret (salvato, scrivi per cambiarlo)" else "Client secret") },
                singleLine = true, visualTransformation = PasswordVisualTransformation(), modifier = Modifier.fillMaxWidth())
        }
        Spacer(Modifier.height(8.dp))
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            if (connected) {
                OutlinedButton(onClick = {
                    scope.launch { c.jarvis.googleSetClient(clientId, null, access).mapCatching { c.jarvis.googleConnect().getOrThrow() }.onSuccess { status = it; watching = true; snackbar.showSnackbar("Consenso Google aperto sul PC") }
                        .onFailure { snackbar.showSnackbar("✗ " + (it.message ?: "Collegamento non riuscito")) } }
                }) { Text("Ricollega") }
                OutlinedButton(onClick = {
                    scope.launch { c.jarvis.googleDisconnect().onSuccess { status = it; snackbar.showSnackbar("Account Google scollegato") } }
                }) { Text("Scollega", color = Tokens.danger) }
            } else OutlinedButton(enabled = clientId.isNotBlank() && (secret.isNotBlank() || hasSecret) && login != "waiting", onClick = {
                scope.launch {
                    c.jarvis.googleSetClient(clientId, secret.ifBlank { null }, access)
                        .mapCatching { c.jarvis.googleConnect().getOrThrow() }
                        .onSuccess { status = it; secret = ""; watching = true; snackbar.showSnackbar("Consenso Google aperto nel browser del PC") }
                        .onFailure { snackbar.showSnackbar("✗ " + (it.message ?: "Collegamento non riuscito")) }
                }
            }) { Text("Collega Google") }
        }
    }
}

private fun access(level: String?) = when (level) {
    "write" -> "lettura e scrittura"
    "read" -> "sola lettura"
    else -> "nessun accesso"
}
