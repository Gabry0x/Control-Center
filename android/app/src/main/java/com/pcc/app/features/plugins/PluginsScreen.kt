package com.pcc.app.features.plugins

import android.net.Uri
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Checkbox
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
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
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.unit.dp
import com.pcc.app.LocalContainer
import com.pcc.app.LocalSnackbar
import com.pcc.app.ui.components.IconRegistry
import com.pcc.app.ui.components.PccCard
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.agent.PluginInfo
import com.pcc.core.model.ActionJson
import kotlinx.coroutines.launch
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.jsonObject

/** Plugin manager / local marketplace: modules installed on the active PC. Opened from Settings → Strumenti. */
@Composable
fun PluginsScreen(onBack: (() -> Unit)? = null) {
    val c = LocalContainer.current
    val scope = rememberCoroutineScope()
    val snackbar = LocalSnackbar.current
    val context = LocalContext.current
    var plugins by remember { mutableStateOf<List<PluginInfo>>(emptyList()) }
    var descriptions by remember { mutableStateOf<Map<String, String>>(emptyMap()) }
    var error by remember { mutableStateOf<String?>(null) }
    var permissionsFor by remember { mutableStateOf<PluginInfo?>(null) }
    var configFor by remember { mutableStateOf<PluginInfo?>(null) }
    var removing by remember { mutableStateOf<PluginInfo?>(null) }

    fun op(block: suspend () -> Unit) = scope.launch {
        runCatching { block() }.onFailure { snackbar.showSnackbar(it.message ?: "Error") }
        runCatching { plugins = c.agent()!!.plugins(); c.engine.refreshRemote(); error = null }.onFailure { error = it.message }
    }
    LaunchedEffect(Unit) { op { descriptions = c.agent()?.permissionDescriptions() ?: error("No PC paired") } }

    val importer = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri: Uri? ->
        uri ?: return@rememberLauncherForActivityResult
        val text = context.contentResolver.openInputStream(uri)?.use { it.readBytes().decodeToString() } ?: return@rememberLauncherForActivityResult
        op { val p = c.agent()!!.importPlugin(text); snackbar.showSnackbar("Installed ${p.manifest.name} ${p.manifest.version} (disabled until you enable it and grant permissions)") }
    }

    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(Tokens.pad)) {
        Row(Modifier.padding(top = 4.dp), verticalAlignment = Alignment.CenterVertically) {
            if (onBack != null) androidx.compose.material3.IconButton(onClick = onBack) {
                androidx.compose.material3.Icon(androidx.compose.material.icons.Icons.AutoMirrored.Filled.ArrowBack, "Indietro")
            }
            Text("Plugins", style = MaterialTheme.typography.headlineMedium, modifier = Modifier.weight(1f))
            TextButton(onClick = { importer.launch(arrayOf("application/json", "*/*")) }) { Text("Import / update") }
        }
        error?.let { Text(it, color = Tokens.danger) }
        plugins.forEach { p ->
            PccCard(Modifier.fillMaxWidth().padding(vertical = 6.dp)) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    androidx.compose.material3.Icon(IconRegistry.get(p.manifest.icon), null, tint = MaterialTheme.colorScheme.primary)
                    Column(Modifier.weight(1f).padding(horizontal = 10.dp)) {
                        Text(p.manifest.name, style = MaterialTheme.typography.titleMedium)
                        Text("v${p.manifest.version} · ${p.manifest.author}${if (p.builtIn) " · built-in" else ""}", style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
                    }
                    Switch(p.enabled, { on -> op { c.agent()!!.setPluginEnabled(p.manifest.id, on) } })
                }
                Text(p.manifest.description, style = MaterialTheme.typography.bodyMedium)
                Text("Status: ${p.status} — ${p.statusMessage}", style = MaterialTheme.typography.labelSmall,
                    color = if (p.status == "active") Tokens.ok else Tokens.warn)
                if (p.manifest.dependencies.isNotEmpty()) Text("Depends on: " + p.manifest.dependencies.joinToString { "${it.id} ${it.version ?: ""}" }, style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
                Text("Compatibility: API ${p.manifest.compatibility.agentApi} · ${p.manifest.compatibility.platforms.joinToString()}", style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
                Text("Actions: " + p.manifest.capabilities.joinToString(), style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
                Row {
                    TextButton(onClick = { permissionsFor = p }) { Text("Permissions (${p.grantedPermissions.size}/${p.manifest.permissions.size})") }
                    if (p.manifest.configuration.isNotEmpty()) TextButton(onClick = { configFor = p }) { Text("Configure") }
                    if (!p.builtIn) TextButton(onClick = { removing = p }) { Text("Remove", color = Tokens.danger) }
                }
            }
        }
    }

    permissionsFor?.let { p ->
        var granted by remember(p) { mutableStateOf(p.grantedPermissions.toSet()) }
        AlertDialog(onDismissRequest = { permissionsFor = null }, title = { Text("${p.manifest.name} permissions") },
            text = {
                Column {
                    Text("A module can only do what you allow here.", style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
                    p.manifest.permissions.forEach { perm ->
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            Checkbox(perm in granted, { on -> granted = if (on) granted + perm else granted - perm })
                            Column { Text(perm); Text(descriptions[perm] ?: "", style = MaterialTheme.typography.labelSmall, color = Tokens.muted) }
                        }
                    }
                }
            },
            confirmButton = { TextButton(onClick = {
                val grant = (granted - p.grantedPermissions.toSet()).toList(); val revoke = (p.grantedPermissions.toSet() - granted).toList()
                permissionsFor = null
                op { c.agent()!!.changePermissions(p.manifest.id, grant, revoke) }
            }) { Text("Apply") } },
            dismissButton = { TextButton(onClick = { permissionsFor = null }) { Text("Cancel") } })
    }

    configFor?.let { p ->
        var text by remember(p) { mutableStateOf(ActionJson.pretty.encodeToString(JsonObject.serializer(), p.configuration)) }
        var err by remember(p) { mutableStateOf<String?>(null) }
        AlertDialog(onDismissRequest = { configFor = null }, title = { Text("Configure ${p.manifest.name}") },
            text = {
                Column(Modifier.verticalScroll(rememberScrollState())) {
                    p.manifest.configuration.forEach { s -> Text("• ${s.name} (${s.kind.name.lowercase()}): ${s.description ?: ""}", style = MaterialTheme.typography.labelSmall, color = Tokens.muted) }
                    OutlinedTextField(text, { text = it }, textStyle = MaterialTheme.typography.bodyMedium.copy(fontFamily = FontFamily.Monospace), isError = err != null,
                        supportingText = { err?.let { Text(it) } }, modifier = Modifier.fillMaxWidth())
                }
            },
            confirmButton = { TextButton(onClick = {
                runCatching { Json.parseToJsonElement(text).jsonObject }.onSuccess { cfg -> configFor = null; op { c.agent()!!.configurePlugin(p.manifest.id, cfg) } }
                    .onFailure { err = "Invalid JSON" }
            }) { Text("Save") } },
            dismissButton = { TextButton(onClick = { configFor = null }) { Text("Cancel") } })
    }

    removing?.let { p ->
        AlertDialog(onDismissRequest = { removing = null }, title = { Text("Remove ${p.manifest.name}?") },
            text = { Text("Buttons using its actions will stop working until you reinstall it.") },
            confirmButton = { TextButton(onClick = { removing = null; op { c.agent()!!.removePlugin(p.manifest.id) } }) { Text("Remove", color = Tokens.danger) } },
            dismissButton = { TextButton(onClick = { removing = null }) { Text("Cancel") } })
    }
}
