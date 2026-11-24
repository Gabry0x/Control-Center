package com.pcc.app.features.builder

import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.ArrowDownward
import androidx.compose.material.icons.filled.ArrowUpward
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Slider
import androidx.compose.material3.Switch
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
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.ui.unit.dp
import com.pcc.app.LocalContainer
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.model.ActionDefinition
import com.pcc.core.model.ActionJson
import com.pcc.core.model.ActionTypeDescriptor
import com.pcc.core.model.Actions
import com.pcc.core.model.ParameterKind
import com.pcc.core.model.ParameterSpec
import kotlinx.coroutines.launch
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.doubleOrNull
import kotlinx.serialization.json.jsonObject

/**
 * Form generated from an action descriptor's parameter specs — no screen is written for a specific
 * action, so actions added by new modules are editable immediately.
 */
@Composable
fun ParameterForm(descriptor: ActionTypeDescriptor, params: JsonObject, onChange: (JsonObject) -> Unit) {
    fun set(name: String, value: JsonElement?) = onChange(JsonObject(if (value == null) params - name else params + (name to value)))
    Column {
        if (descriptor.parameters.isEmpty()) Text("This action has no parameters.", color = Tokens.muted)
        descriptor.parameters.forEach { spec -> ParameterField(descriptor, spec, params[spec.name] ?: spec.defaultValue) { set(spec.name, it) } }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun ParameterField(descriptor: ActionTypeDescriptor, spec: ParameterSpec, value: JsonElement?, onValue: (JsonElement?) -> Unit) {
    val label = spec.name + if (spec.required) " *" else ""
    val prim = value as? JsonPrimitive
    Column(Modifier.padding(vertical = 4.dp)) {
        when (spec.kind) {
            ParameterKind.BOOLEAN -> Row(verticalAlignment = Alignment.CenterVertically) {
                Text(label, Modifier.weight(1f)); Switch(prim?.booleanOrNull ?: false, { onValue(JsonPrimitive(it)) })
            }
            ParameterKind.ENUM -> {
                Text(label, style = MaterialTheme.typography.labelSmall)
                FlowRow { spec.enumValues.orEmpty().forEach { v -> FilterChip(prim?.contentOrNull == v, { onValue(JsonPrimitive(v)) }, { Text(v) }, Modifier.padding(end = 4.dp)) } }
            }
            ParameterKind.INTEGER, ParameterKind.NUMBER -> {
                val min = spec.min; val max = spec.max
                if (min != null && max != null && max - min <= 200) {
                    val v = (prim?.doubleOrNull ?: min).toFloat()
                    Text("$label: ${if (spec.kind == ParameterKind.INTEGER) v.toInt().toString() else "%.1f".format(v)}", style = MaterialTheme.typography.labelSmall)
                    Slider(v, { onValue(if (spec.kind == ParameterKind.INTEGER) JsonPrimitive(it.toInt()) else JsonPrimitive((it * 2).toInt() / 2.0)) }, valueRange = min.toFloat()..max.toFloat())
                } else {
                    var text by remember(value) { mutableStateOf(prim?.contentOrNull ?: "") }
                    OutlinedTextField(text, { t -> text = t; onValue(t.toDoubleOrNull()?.let { d -> if (spec.kind == ParameterKind.INTEGER) JsonPrimitive(d.toLong()) else JsonPrimitive(d) }) },
                        label = { Text(label) }, singleLine = true, keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number), modifier = Modifier.fillMaxWidth())
                }
            }
            ParameterKind.ACTION_LIST -> {
                Text(label, style = MaterialTheme.typography.labelSmall)
                StepsEditor((value as? JsonArray)?.map { ActionJson.fromJson(it) }.orEmpty()) { steps -> onValue(JsonArray(steps.map(ActionJson::toJson))) }
            }
            ParameterKind.OBJECT -> {
                var text by remember { mutableStateOf(value?.toString() ?: "{}") }
                var error by remember { mutableStateOf<String?>(null) }
                OutlinedTextField(text, { t -> text = t; runCatching { Json.parseToJsonElement(t).jsonObject }.onSuccess { error = null; onValue(it) }.onFailure { error = "Invalid JSON object" } },
                    label = { Text("$label (JSON)") }, isError = error != null, supportingText = { error?.let { Text(it) } }, modifier = Modifier.fillMaxWidth())
            }
            ParameterKind.STRING_LIST -> {
                var text by remember { mutableStateOf((value as? JsonArray)?.joinToString(", ") { (it as JsonPrimitive).content } ?: "") }
                OutlinedTextField(text, { t -> text = t; onValue(JsonArray(t.split(',').map { it.trim() }.filter { it.isNotEmpty() }.map(::JsonPrimitive))) },
                    label = { Text("$label (comma separated)") }, modifier = Modifier.fillMaxWidth())
            }
            else -> {
                var text by remember(value) { mutableStateOf(prim?.contentOrNull ?: "") }
                var picking by remember { mutableStateOf(false) }
                OutlinedTextField(text, { t -> text = t; onValue(if (t.isEmpty()) null else JsonPrimitive(t)) },
                    label = { Text(label) }, singleLine = true, modifier = Modifier.fillMaxWidth(),
                    supportingText = if (spec.description != null) { { Text(spec.description!!) } } else null,
                    trailingIcon = if (spec.name == "application" && descriptor.type.startsWith("application.")) { { IconButton(onClick = { picking = true }) { Icon(Icons.Filled.Search, "Pick installed app") } } } else null)
                if (picking) AppPicker(onPick = { text = it; onValue(JsonPrimitive(it)); picking = false }, onDismiss = { picking = false })
            }
        }
    }
}

/** Lists applications actually detected on the PC (built-in catalog, custom aliases, Start menu). */
@Composable
private fun AppPicker(onPick: (String) -> Unit, onDismiss: () -> Unit) {
    val c = LocalContainer.current
    val scope = rememberCoroutineScope()
    var query by remember { mutableStateOf("") }
    var apps by remember { mutableStateOf<List<Pair<String, String>>>(emptyList()) }
    var error by remember { mutableStateOf<String?>(null) }
    fun search() = scope.launch {
        val r = c.engine.execute(Actions.of("application.list", null, "query" to query.ifBlank { null }, "limit" to 100))
        if (r.isSuccess) { apps = (r.data as? JsonArray).orEmpty().map { val o = it.jsonObject; (o["name"] as JsonPrimitive).content to (o["id"] as JsonPrimitive).content }; error = null }
        else error = r.message
    }
    androidx.compose.runtime.LaunchedEffect(Unit) { search() }
    AlertDialog(onDismissRequest = onDismiss, title = { Text("Applications on the PC") },
        text = {
            Column {
                OutlinedTextField(query, { query = it; search() }, label = { Text("Search") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                error?.let { Text(it, color = Tokens.danger) }
                LazyColumn(Modifier.heightIn(max = 360.dp)) { items(apps) { (name, id) -> TextButton(onClick = { onPick(id) }) { Text(name) } } }
            }
        },
        confirmButton = { TextButton(onClick = onDismiss) { Text("Close") } })
}

/** Visual editor for sequences: add, configure, reorder and remove steps (used by buttons and macros). */
@Composable
fun StepsEditor(steps: List<ActionDefinition>, onChange: (List<ActionDefinition>) -> Unit) {
    val c = LocalContainer.current
    var editingIndex by remember { mutableStateOf<Int?>(null) }
    var adding by remember { mutableStateOf(false) }
    Column {
        steps.forEachIndexed { i, s ->
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text("${i + 1}.", Modifier.padding(end = 6.dp))
                TextButton(onClick = { editingIndex = i }, modifier = Modifier.weight(1f)) { Text(c.localHandlers.describe(s), maxLines = 2) }
                IconButton(enabled = i > 0, onClick = { onChange(steps.toMutableList().apply { add(i - 1, removeAt(i)) }) }) { Icon(Icons.Filled.ArrowUpward, "Up") }
                IconButton(enabled = i < steps.size - 1, onClick = { onChange(steps.toMutableList().apply { add(i + 1, removeAt(i)) }) }) { Icon(Icons.Filled.ArrowDownward, "Down") }
                IconButton(onClick = { onChange(steps.filterIndexed { j, _ -> j != i }) }) { Icon(Icons.Filled.Delete, "Remove") }
            }
        }
        TextButton(onClick = { adding = true }) { Text("+ Add step") }
    }
    if (adding) ActionTypePicker(onDismiss = { adding = false }) { d -> adding = false; onChange(steps + ActionDefinition(type = d.type, name = d.title)); editingIndex = steps.size }
    editingIndex?.let { i ->
        val step = steps.getOrNull(i) ?: return@let
        val d = c.engine.descriptor(step.type)
        AlertDialog(onDismissRequest = { editingIndex = null }, title = { Text(d?.title ?: step.type) },
            text = { Column(Modifier.verticalScroll(rememberScrollState())) {
                if (d == null) Text("Action not available (module disabled or PC offline).", color = Tokens.danger)
                else ParameterForm(d, step.parameters) { p -> onChange(steps.toMutableList().also { it[i] = step.copy(parameters = p) }) }
            } },
            confirmButton = { TextButton(onClick = { editingIndex = null }) { Text("Done") } })
    }
}

/** All registered action types (local + every enabled agent module), grouped by category. */
@Composable
fun ActionTypePicker(onDismiss: () -> Unit, onPick: (ActionTypeDescriptor) -> Unit) {
    val c = LocalContainer.current
    var query by remember { mutableStateOf("") }
    val all = c.engine.descriptors().filter { query.isBlank() || it.title.contains(query, true) || it.type.contains(query, true) || it.category.contains(query, true) }
    AlertDialog(onDismissRequest = onDismiss, title = { Text("Choose an action") },
        text = {
            Column {
                OutlinedTextField(query, { query = it }, label = { Text("Search") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                if (c.engine.remoteDescriptors.value.isEmpty()) Text("PC not connected: only app actions are listed.", color = Tokens.warn, style = MaterialTheme.typography.labelSmall)
                LazyColumn(Modifier.heightIn(max = 420.dp)) {
                    all.groupBy { it.category }.forEach { (cat, list) ->
                        item { Text(cat.uppercase(), style = MaterialTheme.typography.labelSmall, color = Tokens.muted, modifier = Modifier.padding(top = 8.dp)) }
                        items(list, key = { it.type }) { d ->
                            TextButton(onClick = { onPick(d) }, modifier = Modifier.fillMaxWidth()) {
                                Column(Modifier.fillMaxWidth()) {
                                    Text(d.title)
                                    Text(d.description.ifBlank { d.type }, style = MaterialTheme.typography.labelSmall, color = Tokens.muted, maxLines = 2)
                                }
                            }
                        }
                    }
                }
            }
        },
        confirmButton = { TextButton(onClick = onDismiss) { Text("Cancel") } })
}
