package com.pcc.app.features.settings

import android.Manifest
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.provider.Settings
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.core.app.NotificationManagerCompat
import androidx.core.content.ContextCompat
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.FilterChip
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Slider
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import com.pcc.app.LocalContainer
import com.pcc.app.LocalSnackbar
import com.pcc.app.data.SecretStore
import com.pcc.app.data.ThemeMode
import com.pcc.app.features.jarvis.JarvisWakeService
import com.pcc.app.net.ConnectionState
import com.pcc.app.ui.components.ColorPicker
import com.pcc.app.ui.components.KeyValue
import com.pcc.app.ui.components.PccCard
import com.pcc.app.ui.components.SectionTitle
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.agent.PairedPc
import com.pcc.core.agent.SecurityOptions
import com.pcc.core.ai.AiSettings
import com.pcc.core.ai.ProviderType
import com.pcc.core.security.AiMode
import com.pcc.core.workspace.DefaultWorkspace
import com.pcc.core.workspace.PortablePc
import com.pcc.core.workspace.PortableSettings
import com.pcc.core.workspace.WorkspaceBundle
import com.pcc.core.workspace.WorkspaceTransfer
import kotlinx.coroutines.launch
import java.time.Instant

private val AI_CATEGORIES = listOf("applications", "audio", "media", "hardware", "system", "web", "files", "macro", "dashboard", "plugin", "git")

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun SettingsScreen(onPair: () -> Unit, onDiagnostics: () -> Unit, onGit: () -> Unit) {
    val c = LocalContainer.current
    val s by c.settings.state.collectAsStateWithLifecycle()
    val scope = rememberCoroutineScope()
    val snackbar = LocalSnackbar.current
    val context = LocalContext.current
    var forgetting by remember { mutableStateOf<PairedPc?>(null) }
    var importing by remember { mutableStateOf<WorkspaceBundle?>(null) }
    var resetting by remember { mutableStateOf(false) }
    var apiKey by remember(s.ai.provider) { mutableStateOf("") }
    var model by remember(s.ai.provider, s.ai.model) { mutableStateOf(s.ai.model) }
    var baseUrl by remember(s.ai.provider, s.ai.baseUrl) { mutableStateOf(s.ai.baseUrl) }

    fun update(block: (com.pcc.app.data.AppSettings) -> com.pcc.app.data.AppSettings) = scope.launch {
        c.settings.update(block); c.engine.policy = c.settings.current.aiPolicy
    }

    val exporter = rememberLauncherForActivityResult(ActivityResultContracts.CreateDocument("application/json")) { uri: Uri? ->
        uri ?: return@rememberLauncherForActivityResult
        scope.launch {
            runCatching {
                val text = WorkspaceTransfer.export(c.workspace.current, PortableSettings(s.ai.provider.name, s.ai.model, s.ai.baseUrl, s.aiPolicy.mode.name, s.theme.name,
                    s.pcs.map { PortablePc(it.name, it.host, it.port, it.certificateSha256) }), "0.1.0", Instant.now().toString())
                context.contentResolver.openOutputStream(uri)?.use { it.write(text.toByteArray()) }
            }.onSuccess { snackbar.showSnackbar("Workspace exported (API keys and tokens are never included)") }
                .onFailure { snackbar.showSnackbar(it.message ?: "Export failed") }
        }
    }
    val importer = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri: Uri? ->
        uri ?: return@rememberLauncherForActivityResult
        runCatching { WorkspaceTransfer.import(context.contentResolver.openInputStream(uri)!!.use { it.readBytes().decodeToString() }) }
            .onSuccess { importing = it }.onFailure { scope.launch { snackbar.showSnackbar(it.message ?: "Import failed") } }
    }

    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(Tokens.pad), verticalArrangement = Arrangement.spacedBy(Tokens.gap)) {
        Text("Settings", style = MaterialTheme.typography.headlineMedium)

        PccCard {
            SectionTitle("PCs") { TextButton(onClick = onPair) { Text("Pair new") } }
            if (s.pcs.isEmpty()) Text("No PC paired yet.", color = Tokens.muted)
            s.pcs.forEach { pc ->
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Column(Modifier.weight(1f)) {
                        Text(pc.name + if (pc.agentId == s.activePc?.agentId) "  (active)" else "")
                        Text("${pc.host}:${pc.port} · cert ${pc.certificateSha256?.take(12) ?: "?"}…", style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
                    }
                    if (pc.agentId != s.activePc?.agentId) TextButton(onClick = { scope.launch { c.setActive(pc) } }) { Text("Use") }
                    TextButton(onClick = { forgetting = pc }) { Text("Forget", color = Tokens.danger) }
                }
            }
            Text("Monitoring interval: ${s.hardwareIntervalMs / 1000.0} s", style = MaterialTheme.typography.labelSmall)
            Slider(s.hardwareIntervalMs.toFloat(), { v -> update { it.copy(hardwareIntervalMs = (v / 500).toInt() * 500) } }, valueRange = 1000f..30000f,
                onValueChangeFinished = { c.connect() })
        }

        SpotifySettingsCard()

        JarvisWakeSettings()

        PccCard {
            SectionTitle("AI assistant")
            FlowRow { ProviderType.entries.forEach { p ->
                FilterChip(s.ai.provider == p, { update { it.copy(ai = AiSettings(p)) } }, { Text(p.label) }, Modifier.padding(end = 4.dp))
            } }
            OutlinedTextField(model, { model = it }, label = { Text("Model") }, singleLine = true, modifier = Modifier.fillMaxWidth())
            ModelPicker(s.ai.copy(baseUrl = baseUrl.trim().ifBlank { s.ai.baseUrl }), apiKey.trim().ifBlank { null }) { picked ->
                model = picked
                update { it.copy(ai = it.ai.copy(model = picked)) }
                scope.launch { snackbar.showSnackbar("Model set to $picked") }
            }
            OutlinedTextField(baseUrl, { baseUrl = it }, label = { Text("Endpoint") }, singleLine = true, modifier = Modifier.fillMaxWidth())
            if (s.ai.provider.needsKey) {
                val hasKey = c.secrets.has(SecretStore.aiKey(s.ai.provider.name))
                OutlinedTextField(apiKey, { apiKey = it }, label = { Text(if (hasKey) "API key (saved — enter to replace)" else "API key") }, singleLine = true,
                    visualTransformation = PasswordVisualTransformation(), modifier = Modifier.fillMaxWidth())
            } else Text("Local model: requests stay on your network.", style = MaterialTheme.typography.labelSmall, color = Tokens.ok)
            Text("Max output tokens: ${s.ai.maxTokens}", style = MaterialTheme.typography.labelSmall)
            Slider(s.ai.maxTokens.toFloat(), { v -> update { it.copy(ai = it.ai.copy(maxTokens = (v / 500).toInt() * 500)) } }, valueRange = 1000f..32000f)
            Button(onClick = {
                if (apiKey.isNotBlank()) c.secrets.put(SecretStore.aiKey(s.ai.provider.name), apiKey.trim())
                apiKey = ""
                update { it.copy(ai = it.ai.copy(model = model.trim(), baseUrl = baseUrl.trim())) }
                scope.launch { snackbar.showSnackbar("AI settings saved") }
            }) { Text("Save AI settings") }

            Spacer(Modifier.height(8.dp))
            Text("What the assistant may do", style = MaterialTheme.typography.titleMedium)
            FlowRow { AiMode.entries.forEach { m ->
                FilterChip(s.aiPolicy.mode == m, { update { it.copy(aiPolicy = it.aiPolicy.copy(mode = m)) } }, {
                    Text(when (m) { AiMode.DISABLED -> "Disabled"; AiMode.ANALYZE_ONLY -> "Analyze only"; AiMode.ASSISTED -> "Ask before every change"; AiMode.AUTONOMOUS -> "Run safe actions" })
                }, Modifier.padding(end = 4.dp))
            } }
            Text("Allowed categories (none selected = all)", style = MaterialTheme.typography.labelSmall)
            FlowRow { AI_CATEGORIES.forEach { cat ->
                val on = cat in s.aiPolicy.allowedCategories
                FilterChip(on, { update { st -> st.copy(aiPolicy = st.aiPolicy.copy(allowedCategories = if (on) st.aiPolicy.allowedCategories - cat else st.aiPolicy.allowedCategories + cat)) } },
                    { Text(cat) }, Modifier.padding(end = 4.dp))
            } }
            TextButton(onClick = {
                update { it.copy(aiPolicy = it.aiPolicy.copy(mode = AiMode.DISABLED)) }
                scope.launch {
                    runCatching { c.agent()?.let { a -> a.updateSecurity(a.security().copy(aiEnabled = false)) } }
                    snackbar.showSnackbar("Assistant permissions revoked on this phone and on the PC")
                }
            }) { Text("Revoke all assistant permissions", color = Tokens.danger) }
            AgentAiSecurity()
        }

        PccCard {
            SectionTitle("Appearance")
            FlowRow { ThemeMode.entries.forEach { t -> FilterChip(s.theme == t, { update { it.copy(theme = t) } }, { Text(t.name.lowercase()) }, Modifier.padding(end = 4.dp)) } }
            Text("Accent color", style = MaterialTheme.typography.labelSmall)
            ColorPicker(s.accent) { hex -> update { it.copy(accent = hex) } }
        }

        PccCard {
            SectionTitle("Workspace")
            Text("Export moves your sections, buttons, macros and non-secret settings to another phone.", style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
            Row {
                TextButton(onClick = { exporter.launch("pc-control-center-workspace.json") }) { Text("Export") }
                TextButton(onClick = { importer.launch(arrayOf("application/json", "*/*")) }) { Text("Import") }
                TextButton(onClick = { resetting = true }) { Text("Reset", color = Tokens.danger) }
            }
            val backups = remember(s) { c.workspaceStore.listBackups() }
            if (backups.isNotEmpty()) Text("Backups", style = MaterialTheme.typography.labelSmall)
            backups.take(5).forEach { f ->
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text(f.name, Modifier.weight(1f), style = MaterialTheme.typography.bodyMedium)
                    TextButton(onClick = {
                        runCatching { c.workspace.replaceAll(com.pcc.core.model.ActionJson.json.decodeFromString(com.pcc.core.model.Workspace.serializer(), f.readText())) }
                            .onSuccess { scope.launch { snackbar.showSnackbar("Restored ${f.name}") } }
                    }) { Text("Restore") }
                }
            }
        }

        PccCard {
            SectionTitle("Tools")
            TextButton(onClick = onDiagnostics) { Text("Diagnostics & logs") }
            TextButton(onClick = onGit) { Text("Git & GitHub (project repository)") }
        }
        Spacer(Modifier.height(32.dp))
    }

    forgetting?.let { pc ->
        AlertDialog(onDismissRequest = { forgetting = null }, title = { Text("Forget ${pc.name}?") },
            text = { Text("The access token is deleted from this phone. You can also revoke it on the PC.") },
            confirmButton = { TextButton(onClick = { scope.launch { c.forget(pc) }; forgetting = null }) { Text("Forget", color = Tokens.danger) } },
            dismissButton = { TextButton(onClick = { forgetting = null }) { Text("Cancel") } })
    }
    importing?.let { b ->
        AlertDialog(onDismissRequest = { importing = null }, title = { Text("Replace workspace?") },
            text = { Text("Import ${b.workspace.sections.size} sections and ${b.workspace.macros.size} macros exported on ${b.exportedAt}. Your current workspace is backed up first. PCs must be paired again (tokens are not exported).") },
            confirmButton = { TextButton(onClick = {
                scope.launch {
                    c.workspaceStore.backup(c.workspace.current)
                    c.workspace.replaceAll(b.workspace)
                    c.settings.update { st ->
                        st.copy(ai = b.settings.aiProvider?.let { p -> runCatching { ProviderType.valueOf(p) }.getOrNull() }?.let { AiSettings(it, b.settings.aiModel ?: it.defaultModel, b.settings.aiBaseUrl ?: it.defaultBaseUrl) } ?: st.ai)
                    }
                    snackbar.showSnackbar("Workspace imported")
                }
                importing = null
            }) { Text("Import") } },
            dismissButton = { TextButton(onClick = { importing = null }) { Text("Cancel") } })
    }
    if (resetting) AlertDialog(onDismissRequest = { resetting = false }, title = { Text("Reset workspace?") },
        text = { Text("Restores the default sections. A backup of the current workspace is kept.") },
        confirmButton = { TextButton(onClick = { scope.launch { c.workspaceStore.backup(c.workspace.current); c.workspace.replaceAll(DefaultWorkspace.create()) }; resetting = false }) { Text("Reset", color = Tokens.danger) } },
        dismissButton = { TextButton(onClick = { resetting = false }) { Text("Cancel") } })
}

@Composable
private fun JarvisWakeSettings() {
    val context = LocalContext.current
    val container = LocalContainer.current
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    val scope = rememberCoroutineScope()
    val snackbar = LocalSnackbar.current
    val running by JarvisWakeService.running.collectAsStateWithLifecycle()
    val serviceError by JarvisWakeService.error.collectAsStateWithLifecycle()
    val connection by container.connectionState.collectAsStateWithLifecycle()
    var overlayAllowed by remember { mutableStateOf(Settings.canDrawOverlays(context)) }
    var notificationsAllowed by remember { mutableStateOf(NotificationManagerCompat.from(context).areNotificationsEnabled()) }
    val overlaySettings = rememberLauncherForActivityResult(ActivityResultContracts.StartActivityForResult()) {
        overlayAllowed = Settings.canDrawOverlays(context)
    }
    val notificationPermission = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) {
        notificationsAllowed = NotificationManagerCompat.from(context).areNotificationsEnabled()
    }
    DisposableEffect(lifecycle) {
        val observer = LifecycleEventObserver { _, event ->
            if (event == Lifecycle.Event.ON_RESUME) {
                overlayAllowed = Settings.canDrawOverlays(context)
                notificationsAllowed = NotificationManagerCompat.from(context).areNotificationsEnabled()
            }
        }
        lifecycle.addObserver(observer)
        onDispose { lifecycle.removeObserver(observer) }
    }
    PccCard {
        SectionTitle("Apertura automatica JARVIS")
        Text("Quando il PC riconosce la frase, prova ad aprire la chat anche in background. Richiede una notifica permanente e il permesso di apparire sopra le altre app.",
            style = MaterialTheme.typography.bodySmall, color = Tokens.muted)
        Text("Con il tablet bloccato potrebbe essere necessario sbloccarlo o toccare la notifica. La connessione può essere interrotta dal risparmio energetico.",
            style = MaterialTheme.typography.bodySmall, color = Tokens.muted)
        if (running) Text(if (connection == ConnectionState.CONNECTED) "PC connesso" else "PC non connesso: l'apertura automatica non è disponibile.",
            style = MaterialTheme.typography.bodySmall, color = if (connection == ConnectionState.CONNECTED) Tokens.ok else Tokens.danger)
        if (!overlayAllowed) TextButton(onClick = {
            overlaySettings.launch(Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION, Uri.parse("package:${context.packageName}")))
        }) { Text("Consenti apertura sopra le altre app") }
        if (!notificationsAllowed) TextButton(onClick = {
            if (Build.VERSION.SDK_INT >= 33 && ContextCompat.checkSelfPermission(context, Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED)
                notificationPermission.launch(Manifest.permission.POST_NOTIFICATIONS)
            else context.startActivity(Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS).putExtra(Settings.EXTRA_APP_PACKAGE, context.packageName))
        }) { Text("Consenti notifiche") }
        if (!notificationsAllowed && Build.VERSION.SDK_INT >= 33) TextButton(onClick = {
            context.startActivity(Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS).putExtra(Settings.EXTRA_APP_PACKAGE, context.packageName))
        }) { Text("Apri impostazioni notifiche") }
        serviceError?.let { Text(it, color = Tokens.danger, style = MaterialTheme.typography.bodySmall) }
        Button(onClick = {
            val intent = Intent(context, JarvisWakeService::class.java)
            if (running) context.stopService(intent)
            else try {
                ContextCompat.startForegroundService(context, intent)
            } catch (e: IllegalStateException) {
                scope.launch { snackbar.showSnackbar("Impossibile avviare JARVIS in background: ${e.message}") }
            } catch (e: SecurityException) {
                scope.launch { snackbar.showSnackbar("Permesso mancante: ${e.message}") }
            }
        }, enabled = running || (overlayAllowed && notificationsAllowed)) {
            Text(if (running) "Disattiva apertura automatica" else "Attiva apertura automatica")
        }
    }
}

/** AI rules enforced by the agent itself (second line of defense, independent of the phone). */
@Composable
private fun AgentAiSecurity() {
    val c = LocalContainer.current
    val scope = rememberCoroutineScope()
    var sec by remember { mutableStateOf<SecurityOptions?>(null) }
    androidx.compose.runtime.LaunchedEffect(Unit) { sec = runCatching { c.agent()?.security() }.getOrNull() }
    val current = sec ?: return
    Spacer(Modifier.height(8.dp))
    Text("Enforced on the PC", style = MaterialTheme.typography.titleMedium)
    KeyValue("AI allowed on this PC", if (current.aiEnabled) "yes" else "no")
    Row {
        TextButton(onClick = { scope.launch { sec = c.agent()?.updateSecurity(current.copy(aiEnabled = !current.aiEnabled)) } }) { Text(if (current.aiEnabled) "Block AI on PC" else "Allow AI on PC") }
        TextButton(onClick = { scope.launch { sec = c.agent()?.updateSecurity(current.copy(aiReadOnly = !current.aiReadOnly)) } }) { Text(if (current.aiReadOnly) "PC: allow AI changes" else "PC: AI read-only") }
    }
}
