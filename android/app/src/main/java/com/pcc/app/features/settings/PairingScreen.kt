package com.pcc.app.features.settings

import android.net.Uri
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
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
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import com.pcc.app.LocalContainer
import com.pcc.app.net.DiscoveredPc
import com.pcc.app.net.Discovery
import com.pcc.app.ui.components.PccCard
import com.pcc.app.ui.theme.Tokens
import kotlinx.coroutines.launch

/**
 * Pairing: scan the QR code shown by the agent with the phone camera (it opens a pcc://pair link),
 * pick a PC found on the LAN, or type IP + 6-digit code shown by the agent.
 */
@Composable
fun PairingScreen(link: String?, onDone: () -> Unit) {
    val c = LocalContainer.current
    val scope = rememberCoroutineScope()
    val uri = link?.let(Uri::parse)
    var host by remember { mutableStateOf(uri?.getQueryParameter("host") ?: "") }
    var port by remember { mutableStateOf(uri?.getQueryParameter("port") ?: "5287") }
    var code by remember { mutableStateOf(uri?.getQueryParameter("code") ?: "") }
    var fingerprint by remember { mutableStateOf(uri?.getQueryParameter("fp")) }
    // Tailscale address of the PC, in the QR code when "access from outside home" is on.
    val remoteHost = remember { uri?.getQueryParameter("remote") }
    var found by remember { mutableStateOf<List<DiscoveredPc>>(emptyList()) }
    var scanning by remember { mutableStateOf(false) }
    var busy by remember { mutableStateOf(false) }
    var message by remember { mutableStateOf<String?>(null) }

    fun scan() = scope.launch { scanning = true; found = runCatching { Discovery.scan() }.getOrDefault(emptyList()); scanning = false }
    LaunchedEffect(Unit) { if (uri == null) scan() }

    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(Tokens.pad), verticalArrangement = Arrangement.spacedBy(Tokens.gap)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            IconButton(onClick = onDone) { Icon(Icons.AutoMirrored.Filled.ArrowBack, "Back") }
            Text("Pair a PC", style = MaterialTheme.typography.titleLarge)
        }
        PccCard {
            Text("1. Start PC Control Center Agent on Windows.\n2. Scan its QR code with the camera, or choose the PC below, or type its IP.\n3. Enter the 6-digit code shown by the agent.", style = MaterialTheme.typography.bodyMedium)
        }
        PccCard {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text("PCs on this network", style = MaterialTheme.typography.titleMedium, modifier = Modifier.weight(1f))
                if (scanning) CircularProgressIndicator(Modifier.padding(4.dp)) else TextButton(onClick = { scan() }) { Text("Scan") }
            }
            if (!scanning && found.isEmpty()) Text("None found (Wi-Fi isolation or firewall may block discovery). Enter the IP manually.", color = Tokens.muted, style = MaterialTheme.typography.labelSmall)
            found.forEach { pc ->
                TextButton(onClick = { host = pc.host; port = pc.port.toString(); fingerprint = pc.certificateSha256 }) { Text("${pc.name} — ${pc.host}:${pc.port}") }
            }
        }
        PccCard {
            OutlinedTextField(host, { host = it.trim() }, label = { Text("PC address (IP)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
            OutlinedTextField(port, { port = it.filter(Char::isDigit).take(5) }, label = { Text("Port") }, singleLine = true, keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number), modifier = Modifier.fillMaxWidth())
            OutlinedTextField(code, { code = it.filter(Char::isDigit).take(6) }, label = { Text("Pairing code") }, singleLine = true, keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number), modifier = Modifier.fillMaxWidth())
            remoteHost?.let { Text("Outside home (Tailscale): $it", style = MaterialTheme.typography.labelSmall, color = Tokens.ok) }
            fingerprint?.let { Text("Expected certificate: ${it.take(16)}…", style = MaterialTheme.typography.labelSmall, color = Tokens.ok) }
                ?: Text("No fingerprint yet: the certificate will be trusted on first use. Compare it with the one shown by the agent.", style = MaterialTheme.typography.labelSmall, color = Tokens.warn)
            Button(enabled = !busy && host.isNotBlank() && code.length == 6, onClick = {
                busy = true
                scope.launch {
                    runCatching { c.pair(host, port.toIntOrNull() ?: 5287, code, fingerprint, remoteHost) }
                        .onSuccess { message = "Paired with ${it.name}. Certificate ${it.certificateSha256?.take(16)}…" }
                        .onFailure { message = "Pairing failed: ${it.message}" }
                    busy = false
                }
            }) { Text(if (busy) "Pairing…" else "Pair") }
            message?.let { Text(it, color = if (it.startsWith("Paired")) Tokens.ok else Tokens.danger) }
            if (message?.startsWith("Paired") == true) TextButton(onClick = onDone) { Text("Done") }
        }
    }
}
