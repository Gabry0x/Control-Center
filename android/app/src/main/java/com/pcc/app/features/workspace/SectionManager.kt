package com.pcc.app.features.workspace

import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.ArrowDownward
import androidx.compose.material.icons.filled.ArrowUpward
import androidx.compose.material.icons.filled.ContentCopy
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material.icons.filled.Visibility
import androidx.compose.material.icons.filled.VisibilityOff
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Slider
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.LocalSnackbar
import com.pcc.app.ui.components.ColorPicker
import com.pcc.app.ui.components.IconPicker
import com.pcc.app.ui.components.IconRegistry
import com.pcc.app.ui.theme.Tokens
import com.pcc.app.ui.theme.parseColor
import com.pcc.core.model.Section
import kotlinx.coroutines.launch
import androidx.compose.runtime.rememberCoroutineScope

/** Create, rename, recolor, re-icon, reorder, duplicate, hide, categorize and delete sections. */
@Composable
fun SectionManager(onDismiss: () -> Unit) {
    val c = LocalContainer.current
    val ws by c.workspace.state.collectAsStateWithLifecycle()
    var editing by remember { mutableStateOf<Section?>(null) }
    var creating by remember { mutableStateOf(false) }
    var deleting by remember { mutableStateOf<Section?>(null) }
    var newCategory by remember { mutableStateOf("") }

    AlertDialog(onDismissRequest = onDismiss, title = { Text("Sezioni") },
        text = {
            Column(Modifier.verticalScroll(rememberScrollState())) {
                ws.sections.forEachIndexed { i, s ->
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Icon(IconRegistry.get(s.icon), null, tint = parseColor(s.color), modifier = Modifier.size(20.dp))
                        Column(Modifier.weight(1f).padding(start = 8.dp)) {
                            Text(s.name)
                            Text(ws.categories.firstOrNull { it.id == s.categoryId }?.name ?: "Nessuna categoria", style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
                        }
                        IconButton(onClick = { c.workspace.setSectionHidden(s.id, !s.hidden) }) { Icon(if (s.hidden) Icons.Filled.VisibilityOff else Icons.Filled.Visibility, "Mostra o nascondi") }
                        IconButton(enabled = i > 0, onClick = { c.workspace.moveSection(i, i - 1) }) { Icon(Icons.Filled.ArrowUpward, "Su") }
                        IconButton(enabled = i < ws.sections.size - 1, onClick = { c.workspace.moveSection(i, i + 1) }) { Icon(Icons.Filled.ArrowDownward, "Giù") }
                    }
                    Row {
                        TextButton(onClick = { editing = s }) { Icon(Icons.Filled.Edit, null); Text(" Modifica") }
                        TextButton(onClick = { c.workspace.duplicateSection(s.id) }) { Icon(Icons.Filled.ContentCopy, null); Text(" Duplica") }
                        TextButton(onClick = { deleting = s }) { Icon(Icons.Filled.Delete, null, tint = Tokens.danger); Text(" Elimina", color = Tokens.danger) }
                    }
                    HorizontalDivider()
                }
                TextButton(onClick = { creating = true }) { Text("+ Nuova sezione") }
                Spacer(Modifier.height(12.dp))
                Text("Categorie", style = MaterialTheme.typography.titleMedium)
                ws.categories.forEach { cat ->
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Text(cat.name, Modifier.weight(1f))
                        IconButton(onClick = { c.workspace.deleteCategory(cat.id) }) { Icon(Icons.Filled.Delete, "Elimina categoria") }
                    }
                }
                Row(verticalAlignment = Alignment.CenterVertically) {
                    OutlinedTextField(newCategory, { newCategory = it }, label = { Text("Nuova categoria") }, singleLine = true, modifier = Modifier.weight(1f))
                    TextButton(enabled = newCategory.isNotBlank(), onClick = { c.workspace.createCategory(newCategory); newCategory = "" }) { Text("Aggiungi") }
                }
            }
        },
        confirmButton = { TextButton(onClick = onDismiss) { Text("Fatto") } })

    if (creating) SectionEditor(null) { creating = false }
    editing?.let { SectionEditor(it) { editing = null } }
    deleting?.let { s ->
        AlertDialog(onDismissRequest = { deleting = null }, title = { Text("Eliminare «${s.name}»?") },
            text = { Text("La sezione e i suoi ${s.buttons.size} pulsanti verranno rimossi. Una copia di riserva giornaliera resta in Impostazioni → Home e backup.") },
            confirmButton = { TextButton(onClick = { c.workspace.deleteSection(s.id); deleting = null }) { Text("Elimina", color = Tokens.danger) } },
            dismissButton = { TextButton(onClick = { deleting = null }) { Text("Annulla") } })
    }
}

@Composable
private fun SectionEditor(section: Section?, onDone: () -> Unit) {
    val c = LocalContainer.current
    val snackbar = LocalSnackbar.current
    val scope = rememberCoroutineScope()
    val ws by c.workspace.state.collectAsStateWithLifecycle()
    var name by remember { mutableStateOf(section?.name ?: "") }
    var icon by remember { mutableStateOf(section?.icon ?: "dashboard") }
    var color by remember { mutableStateOf(section?.color ?: "#5B8DEF") }
    var category by remember { mutableStateOf(section?.categoryId) }
    var columns by remember { mutableStateOf((section?.columns ?: 4).toFloat()) }
    AlertDialog(onDismissRequest = onDone, title = { Text(if (section == null) "Nuova sezione" else "Modifica sezione") },
        text = {
            Column(Modifier.verticalScroll(rememberScrollState())) {
                OutlinedTextField(name, { name = it.take(40) }, label = { Text("Nome") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                Text("Colonne: ${columns.toInt()}", style = MaterialTheme.typography.labelSmall)
                Slider(columns, { columns = it }, valueRange = 2f..6f, steps = 3)
                Text("Categoria", style = MaterialTheme.typography.labelSmall)
                Row { (listOf(null) + ws.categories).forEach { cat -> FilterChip(selected = category == cat?.id, onClick = { category = cat?.id }, label = { Text(cat?.name ?: "Nessuna") }, modifier = Modifier.padding(end = 4.dp)) } }
                Text("Colore", style = MaterialTheme.typography.labelSmall)
                ColorPicker(color) { color = it }
                Text("Icona", style = MaterialTheme.typography.labelSmall)
                IconPicker(icon, parseColor(color)) { icon = it }
            }
        },
        confirmButton = {
            TextButton(enabled = name.isNotBlank(), onClick = {
                runCatching {
                    if (section == null) c.workspace.createSection(name, icon, color, category, columns.toInt())
                    else c.workspace.updateSection(section.id) { it.copy(name = name.trim(), icon = icon, color = color, categoryId = category, columns = columns.toInt()) }
                }.onSuccess { onDone() }.onFailure { scope.launch { snackbar.showSnackbar(it.message ?: "Sezione non valida") } }
            }) { Text("Salva") }
        },
        dismissButton = { TextButton(onClick = onDone) { Text("Annulla") } })
}
