package com.pcc.app.features.settings

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.MusicNote
import androidx.compose.material3.Button
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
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
import androidx.compose.ui.platform.LocalClipboardManager
import androidx.compose.ui.platform.LocalUriHandler
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.LocalSnackbar
import com.pcc.app.ui.components.CardHeader
import com.pcc.app.ui.components.GlassCard
import com.pcc.app.ui.components.StatusPill
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.spotify.SpotifyAuth
import kotlinx.coroutines.launch

/**
 * Spotify Web API login: needed to read and change Spotify's own volume slider (the PC only sees the Windows mixer).
 * The user creates a free app on developer.spotify.com, registers the redirect URI and pastes the Client ID here.
 */
@Composable
internal fun SpotifySettingsCard(embedded: Boolean = false) {
    val c = LocalContainer.current
    val settings by c.settings.state.collectAsStateWithLifecycle()
    val connected by c.spotify.connected.collectAsStateWithLifecycle()
    val snackbar = LocalSnackbar.current
    val uri = LocalUriHandler.current
    val clipboard = LocalClipboardManager.current
    val scope = rememberCoroutineScope()
    var clientId by remember(settings.spotifyClientId) { mutableStateOf(settings.spotifyClientId.orEmpty()) }

    CardOrInline(embedded, header = {
        CardHeader("Spotify", Icons.Rounded.MusicNote, Tokens.violet) {
            StatusPill(if (connected) "Collegato" else "Non collegato", if (connected) Tokens.ok else Tokens.muted)
        }
        Spacer(Modifier.height(8.dp))
    }) {
        Text("Collega il tuo account per sincronizzare il volume con l'app Spotify e spostarti nel brano. Richiede Spotify Premium.",
            style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        Spacer(Modifier.height(8.dp))
        Text("1. Crea un'app gratuita su developer.spotify.com (Dashboard → Create app, API: Web API).\n" +
            "2. Aggiungi questo Redirect URI:", style = MaterialTheme.typography.bodySmall)
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(SpotifyAuth.REDIRECT_URI, fontFamily = FontFamily.Monospace, style = MaterialTheme.typography.bodyMedium, modifier = Modifier.weight(1f))
            TextButton(onClick = { clipboard.setText(AnnotatedString(SpotifyAuth.REDIRECT_URI)); scope.launch { snackbar.showSnackbar("Redirect URI copiato") } }) { Text("Copia") }
        }
        Text("3. Incolla qui il Client ID dell'app e premi Collega.", style = MaterialTheme.typography.bodySmall)
        Spacer(Modifier.height(8.dp))
        OutlinedTextField(clientId, { clientId = it.trim() }, label = { Text("Client ID") }, singleLine = true, modifier = Modifier.fillMaxWidth())
        Spacer(Modifier.height(12.dp))
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Button(enabled = clientId.isNotBlank(), onClick = {
                scope.launch {
                    c.settings.update { it.copy(spotifyClientId = clientId.trim()) }
                    runCatching { uri.openUri(c.spotify.beginLogin()) }
                        .onFailure { snackbar.showSnackbar(it.message ?: "Impossibile aprire la pagina di Spotify") }
                }
            }) { Text(if (connected) "Ricollega" else "Collega Spotify") }
            if (connected) OutlinedButton(onClick = { c.spotify.logout(); scope.launch { snackbar.showSnackbar("Spotify scollegato") } }) { Text("Scollega") }
            else TextButton(onClick = { runCatching { uri.openUri("https://developer.spotify.com/dashboard") } }) { Text("Apri dashboard") }
        }
    }
}

