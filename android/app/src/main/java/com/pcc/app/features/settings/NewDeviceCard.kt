package com.pcc.app.features.settings

import androidx.compose.foundation.Image
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.size
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.net.ConnectionState
import com.pcc.app.ui.components.PccCard
import com.pcc.app.ui.components.SectionTitle
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.transfer.PairInvite
import kotlinx.coroutines.launch

/**
 * Settings → Nuovo telefono o tablet: a QR code to pair another device with this PC without going to the computer.
 * Once paired, the new device copies this device's settings by itself (see [com.pcc.app.data.ProfileSync]).
 */
@Composable
fun NewDeviceCard(embedded: Boolean = false) {
    val c = LocalContainer.current
    val scope = rememberCoroutineScope()
    val connection by c.events.state.collectAsStateWithLifecycle()
    var invite by remember { mutableStateOf<PairInvite?>(null) }
    var error by remember { mutableStateOf<String?>(null) }
    var busy by remember { mutableStateOf(false) }

    CardOrInline(embedded, header = { SectionTitle("Nuovo telefono o tablet") }) {
        Text("Installa l'app sull'altro dispositivo e inquadra questo QR con la sua fotocamera: si collega al PC e riceve da solo " +
            "Home, pulsanti, voce di Aurora e chiavi. Gli account di Aurora (Gemini, ChatGPT, Google, Spotify, Smart Life) sono già sul PC.",
            style = MaterialTheme.typography.bodyMedium)
        Button(enabled = !busy && connection == ConnectionState.CONNECTED, onClick = {
            busy = true; error = null
            scope.launch {
                c.pairInvite().onSuccess { invite = it }.onFailure { error = "Il PC non ha dato il codice: ${it.message}. Aggiorna l'agent alla 2.11.1." }
                busy = false
            }
        }) { Text(if (busy) "Preparo il QR…" else "Mostra il QR") }
        if (connection != ConnectionState.CONNECTED) Text("Serve il collegamento al PC.", style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
        error?.let { Text(it, color = Tokens.danger, style = MaterialTheme.typography.labelSmall) }
    }

    invite?.let { inv ->
        val image = remember(inv.png) { com.pcc.app.features.smarthome.qrImage(inv.png) }
        AlertDialog(
            onDismissRequest = { invite = null },
            title = { Text("Inquadra con il nuovo dispositivo") },
            text = {
                Column(horizontalAlignment = Alignment.CenterHorizontally, modifier = Modifier.fillMaxWidth()) {
                    image?.let { Image(it, "QR per collegare un nuovo dispositivo", Modifier.size(240.dp)) }
                    Text("Oppure nell'app: Impostazioni → Pair a PC, codice ${inv.code}.\nValido ${inv.expiresInMinutes} minuti, una sola volta.",
                        style = MaterialTheme.typography.bodyMedium)
                }
            },
            confirmButton = { TextButton(onClick = { invite = null }) { Text("Fatto") } },
        )
    }
}

/** Shown once on a new device right after it copied the settings of another one. */
@Composable
fun ProfileImportedDialog() {
    val c = LocalContainer.current
    val from by c.profileImported.collectAsStateWithLifecycle()
    val name = from ?: return
    AlertDialog(
        onDismissRequest = c::profileNoticeShown,
        title = { Text("Bentornato") },
        text = { Text("Ho copiato le impostazioni di $name: Home, pulsanti, voce di Aurora e chiavi. Gli account di Aurora sono quelli del PC.") },
        confirmButton = { TextButton(onClick = c::profileNoticeShown) { Text("Ok") } },
    )
}
