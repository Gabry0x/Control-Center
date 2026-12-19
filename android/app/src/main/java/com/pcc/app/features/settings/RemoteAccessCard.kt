package com.pcc.app.features.settings

import android.content.Intent
import android.net.Uri
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.ConnectionRoute
import com.pcc.app.LocalContainer
import com.pcc.app.LocalSnackbar
import com.pcc.app.net.ConnectionState
import com.pcc.app.ui.components.PccCard
import com.pcc.app.ui.components.SectionTitle
import com.pcc.app.ui.theme.Tokens
import kotlinx.coroutines.launch

/**
 * Settings → Accesso da fuori casa: the PC's switch (through the agent) and where the phone is connecting from.
 * The private network is Tailscale, installed by the user on the PC and on the phone (same account).
 */
@Composable
fun RemoteAccessCard(embedded: Boolean = false) {
    val c = LocalContainer.current
    val context = LocalContext.current
    val snackbar = LocalSnackbar.current
    val scope = rememberCoroutineScope()
    val status by c.remoteAccess.collectAsStateWithLifecycle()
    val route by c.route.collectAsStateWithLifecycle()
    val connection by c.events.state.collectAsStateWithLifecycle()
    val settings by c.settings.state.collectAsStateWithLifecycle()
    val pc = settings.activePc ?: return
    var busy by remember { mutableStateOf(false) }
    LaunchedEffect(connection) { if (connection == ConnectionState.CONNECTED) c.learnRemoteAccess() }

    CardOrInline(embedded, header = { SectionTitle("Accesso da fuori casa") }) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text("Parla con Aurora e guarda il PC anche fuori casa, tramite Tailscale (gratis, privato).", style = MaterialTheme.typography.bodyMedium)
            }
            Switch(
                checked = status?.enabled == true,
                enabled = !busy && status != null && connection == ConnectionState.CONNECTED,
                onCheckedChange = { on ->
                    busy = true
                    scope.launch {
                        c.setRemoteAccess(on).onFailure { snackbar.showSnackbar("Non riuscito: ${it.message}") }
                        busy = false
                    }
                },
            )
        }
        val s = status
        val (line, color) = when {
            connection != ConnectionState.CONNECTED -> (if (pc.remoteHost != null) "Indirizzo fuori casa salvato: ${pc.remoteHost}" else "Collega il PC per vedere lo stato.") to Tokens.muted
            s == null -> "L'agent del PC è troppo vecchio: aggiornalo alla 2.11.0." to Tokens.warn
            !s.enabled -> "Spento: il PC risponde solo sulla rete di casa." to Tokens.muted
            !s.tailscaleConnected -> "Acceso, ma Tailscale non è collegato sul PC: installalo e accedi." to Tokens.warn
            route == ConnectionRoute.AWAY -> "Connesso da remoto tramite Tailscale (${s.tailscaleAddress})." to Tokens.cyan
            else -> "Pronto: fuori casa l'app passa da sola a Tailscale (${s.tailscaleAddress})." to Tokens.ok
        }
        Text(line, style = MaterialTheme.typography.labelSmall, color = color)
        Text("Sul telefono: installa Tailscale, accedi con lo stesso account del PC e lascialo attivo.", style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
        TextButton(onClick = {
            runCatching { context.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse("market://details?id=com.tailscale.ipn")).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }
                .onFailure { context.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse("https://play.google.com/store/apps/details?id=com.tailscale.ipn")).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }
        }) { Text("Apri Tailscale nel Play Store") }
    }
}
