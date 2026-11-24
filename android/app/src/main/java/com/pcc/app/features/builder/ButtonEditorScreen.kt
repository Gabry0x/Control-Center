package com.pcc.app.features.builder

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
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material3.Button
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import com.pcc.app.LocalContainer
import com.pcc.app.features.workspace.DashboardTile
import com.pcc.app.features.workspace.ResultDialog
import com.pcc.app.ui.components.ColorPicker
import com.pcc.app.ui.components.IconPicker
import com.pcc.app.ui.components.PccCard
import com.pcc.app.ui.theme.Tokens
import com.pcc.app.ui.theme.parseColor
import com.pcc.core.model.ActionDefinition
import com.pcc.core.model.ActionResult
import com.pcc.core.model.ButtonSize
import com.pcc.core.model.DashboardButton
import com.pcc.core.model.Feedback
import com.pcc.core.model.Ids
import kotlinx.coroutines.launch

/** Visual Dynamic Button Builder. Everything is saved as data in the workspace; no code per button. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun ButtonEditorScreen(sectionId: String, buttonId: String?, onDone: () -> Unit) {
    val c = LocalContainer.current
    val scope = rememberCoroutineScope()
    val section = c.workspace.current.section(sectionId) ?: return onDone()
    val original = buttonId?.let { id -> section.buttons.firstOrNull { it.id == id } }
    var name by remember { mutableStateOf(original?.name ?: "") }
    var description by remember { mutableStateOf(original?.description ?: "") }
    var icon by remember { mutableStateOf(original?.icon ?: "bolt") }
    var color by remember { mutableStateOf(original?.color ?: section.color) }
    var size by remember { mutableStateOf(original?.size ?: ButtonSize()) }
    var feedback by remember { mutableStateOf(original?.feedback ?: Feedback.RIPPLE) }
    var action by remember { mutableStateOf(original?.action) }
    var picking by remember { mutableStateOf(original == null) }
    var errors by remember { mutableStateOf<List<String>>(emptyList()) }
    var testResult by remember { mutableStateOf<ActionResult?>(null) }
    val descriptor = action?.let { c.engine.descriptor(it.type) }

    fun build() = DashboardButton(original?.id ?: "", name.trim(), action!!.copy(id = action!!.id.ifBlank { Ids.from(name) }, name = name.trim(), icon = icon),
        icon, color, description.ifBlank { null }, size, feedback)

    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(Tokens.pad), verticalArrangement = Arrangement.spacedBy(Tokens.gap)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            IconButton(onClick = onDone) { Icon(Icons.AutoMirrored.Filled.ArrowBack, "Back") }
            Text(if (original == null) "New button" else "Edit button", style = MaterialTheme.typography.titleLarge)
        }
        // Live preview
        Row(Modifier.fillMaxWidth()) {
            DashboardTile(DashboardButton("preview", name.ifBlank { "Button" }, action ?: ActionDefinition(type = "x.y"), icon, color, description.ifBlank { null }, size, feedback),
                running = false, editMode = false, modifier = Modifier.width((110 * size.width).dp), onClick = {})
        }
        PccCard {
            OutlinedTextField(name, { name = it.take(40) }, label = { Text("Name") }, singleLine = true, modifier = Modifier.fillMaxWidth())
            OutlinedTextField(description, { description = it.take(120) }, label = { Text("Description (optional)") }, modifier = Modifier.fillMaxWidth())
        }
        PccCard {
            Text("Action", style = MaterialTheme.typography.titleMedium)
            if (descriptor != null) {
                Text(descriptor.title + " · " + descriptor.category, color = MaterialTheme.colorScheme.primary)
                if (descriptor.risk.name != "SAFE") Text("Requires confirmation: ${descriptor.risk.name.lowercase()}", color = Tokens.warn, style = MaterialTheme.typography.labelSmall)
                Spacer(Modifier.height(6.dp))
                ParameterForm(descriptor, action!!.parameters) { p -> action = action!!.copy(parameters = p) }
            } else if (action != null) {
                Text("'${action!!.type}' is not available right now (PC offline or module disabled). It is kept unchanged.", color = Tokens.warn)
            }
            OutlinedButton(onClick = { picking = true }) { Text(if (action == null) "Choose action" else "Change action") }
        }
        PccCard {
            Text("Size", style = MaterialTheme.typography.titleMedium)
            FlowRow { listOf(ButtonSize(1, 1), ButtonSize(2, 1), ButtonSize(2, 2), ButtonSize(3, 1), ButtonSize(4, 1), ButtonSize(4, 2)).forEach { s ->
                FilterChip(size == s, { size = s }, { Text("${s.width}×${s.height}") }, Modifier.padding(end = 4.dp))
            } }
            Text("Feedback", style = MaterialTheme.typography.titleMedium)
            FlowRow { Feedback.entries.forEach { f -> FilterChip(feedback == f, { feedback = f }, { Text(f.name.lowercase()) }, Modifier.padding(end = 4.dp)) } }
        }
        PccCard { Text("Color", style = MaterialTheme.typography.titleMedium); ColorPicker(color) { color = it } }
        PccCard { Text("Icon", style = MaterialTheme.typography.titleMedium); IconPicker(icon, parseColor(color)) { icon = it } }
        errors.forEach { Text("• $it", color = Tokens.danger) }
        Row(horizontalArrangement = Arrangement.spacedBy(Tokens.gap)) {
            OutlinedButton(enabled = action != null, onClick = { scope.launch { testResult = c.engine.execute(build().action) } }) { Text("Test") }
            Button(enabled = name.isNotBlank() && action != null, onClick = {
                val b = build()
                errors = c.localHandlers.validateStoredAction(b.action)
                if (errors.isEmpty()) runCatching {
                    if (original == null) c.workspace.addButton(sectionId, b) else c.workspace.updateButton(sectionId, b)
                }.onSuccess { onDone() }.onFailure { errors = listOf(it.message ?: "Invalid button") }
            }) { Text("Save") }
        }
        Spacer(Modifier.height(40.dp))
    }
    if (picking) ActionTypePicker(onDismiss = { picking = false }) { d ->
        picking = false
        action = ActionDefinition(type = d.type, name = name.ifBlank { d.title })
        if (name.isBlank()) name = d.title
    }
    testResult?.let { ResultDialog(name, it) { testResult = null } }
}
