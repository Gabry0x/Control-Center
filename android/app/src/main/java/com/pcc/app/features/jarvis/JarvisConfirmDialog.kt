package com.pcc.app.features.jarvis

import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Warning
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.rememberCoroutineScope
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.LocalSnackbar
import com.pcc.app.ui.theme.Tokens
import kotlinx.coroutines.launch

/**
 * Risky actions JARVIS wants to run (shut down, restart, close an app…) are approved here, wherever the user is in
 * the app. Nothing happens on the PC until "Approva"; no answer within 2 minutes = refused.
 */
@Composable
fun JarvisConfirmDialog() {
    val c = LocalContainer.current
    val ui by c.jarvis.ui.collectAsStateWithLifecycle()
    val snackbar = LocalSnackbar.current
    val scope = rememberCoroutineScope()
    val request = ui.confirmations.firstOrNull() ?: return
    val critical = request.risk == "critical"
    // Asked by the PC when ChatGPT is not available and the request contains sensitive data.
    val sensitive = request.title == "Dati sensibili"
    fun answer(approve: Boolean) = scope.launch {
        c.jarvis.confirm(request.id, approve).onFailure { snackbar.showSnackbar("✗ " + (it.message ?: "Risposta non inviata")) }
    }
    AlertDialog(
        onDismissRequest = {},
        icon = { Icon(Icons.Rounded.Warning, null, tint = if (critical) Tokens.danger else Tokens.warn) },
        title = { Text(if (sensitive) "Dati sensibili" else "Aurora chiede conferma") },
        text = {
            Text(if (sensitive) request.message else "Vuole eseguire: ${request.title.replace('_', ' ')}\n\n${request.message}",
                style = MaterialTheme.typography.bodyMedium)
        },
        confirmButton = { TextButton(onClick = { answer(true) }) { Text(if (sensitive) "Manda comunque" else "Approva", color = if (critical) Tokens.danger else MaterialTheme.colorScheme.primary) } },
        dismissButton = { TextButton(onClick = { answer(false) }) { Text(if (sensitive) "Fermati" else "Rifiuta") } },
    )
}
