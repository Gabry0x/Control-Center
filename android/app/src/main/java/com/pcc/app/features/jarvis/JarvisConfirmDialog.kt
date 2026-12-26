package com.pcc.app.features.jarvis

import android.graphics.BitmapFactory
import android.util.Base64
import androidx.compose.foundation.Image
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Warning
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.LocalSnackbar
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.jarvis.JarvisConfirmation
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
    if (request.site != null) {
        BrowserQuestionDialog(request, { answer(true) }, { answer(false) })
        return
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

/** A question from Aurora's browser: the site, a picture of the page, what was written. It can also be answered by voice. */
@Composable
private fun BrowserQuestionDialog(request: JarvisConfirmation, onYes: () -> Unit, onNo: () -> Unit) {
    val picture = remember(request.id) {
        request.image?.let { data ->
            runCatching { Base64.decode(data, Base64.DEFAULT).let { BitmapFactory.decodeByteArray(it, 0, it.size)?.asImageBitmap() } }.getOrNull()
        }
    }
    AlertDialog(
        onDismissRequest = {},
        title = { Text("Aurora chiede conferma") },
        text = {
            Column(Modifier.verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text("🔒 ${request.site}", style = MaterialTheme.typography.labelLarge, color = MaterialTheme.colorScheme.secondary)
                picture?.let { Image(it, "La pagina sul PC", Modifier.fillMaxWidth().heightIn(max = 220.dp), contentScale = ContentScale.Fit) }
                Text(request.message, style = MaterialTheme.typography.bodyMedium)
                request.fields.forEach { (label, value) ->
                    Column {
                        Text(label, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        Text(value, style = MaterialTheme.typography.bodyMedium)
                    }
                }
                Text("Puoi rispondere anche a voce. Senza risposta entro 2 minuti non faccio nulla.",
                    style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
        },
        confirmButton = { TextButton(onClick = onYes) { Text(request.yes ?: "Conferma") } },
        dismissButton = { TextButton(onClick = onNo) { Text(request.no ?: "Ferma") } },
    )
}
