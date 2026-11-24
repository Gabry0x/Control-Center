package com.pcc.app.features.workspace

import androidx.compose.animation.core.Animatable
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.gestures.detectDragGesturesAfterLongPress
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.GridItemSpan
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.lazy.grid.rememberLazyGridState
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.CheckCircle
import androidx.compose.material.icons.filled.Error
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material.icons.filled.MoreVert
import androidx.compose.material.icons.filled.VisibilityOff
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ScrollableTabRow
import androidx.compose.material3.Tab
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.scale
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.zIndex
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.LocalSnackbar
import com.pcc.app.ui.components.IconRegistry
import com.pcc.app.ui.theme.Tokens
import com.pcc.app.ui.theme.parseColor
import com.pcc.core.model.ActionJson
import com.pcc.core.model.ActionResult
import com.pcc.core.model.ButtonSize
import com.pcc.core.model.DashboardButton
import com.pcc.core.model.Feedback
import com.pcc.core.model.Section
import kotlinx.coroutines.launch

private val SIZES = listOf(ButtonSize(1, 1), ButtonSize(2, 1), ButtonSize(2, 2), ButtonSize(4, 1))

@Composable
fun WorkspaceScreen(onEditButton: (String, String?) -> Unit, onMacros: () -> Unit) {
    val c = LocalContainer.current
    val ws by c.workspace.state.collectAsStateWithLifecycle()
    var editMode by rememberSaveable { mutableStateOf(false) }
    var selectedId by rememberSaveable { mutableStateOf<String?>(null) }
    var menu by remember { mutableStateOf(false) }
    var manageSections by remember { mutableStateOf(false) }
    val visible = ws.sections.filter { editMode || !it.hidden }
        .sortedBy { s -> ws.categories.indexOfFirst { it.id == s.categoryId }.let { if (it < 0) Int.MAX_VALUE else it } }
    val requested by c.sectionRequest.collectAsStateWithLifecycle()
    LaunchedEffect(requested) { requested?.let { selectedId = it; c.sectionRequest.value = null } }
    val section = visible.firstOrNull { it.id == selectedId } ?: visible.firstOrNull()

    Column(Modifier.fillMaxSize()) {
        Row(Modifier.fillMaxWidth().padding(start = Tokens.pad, top = 16.dp, end = 4.dp), verticalAlignment = Alignment.CenterVertically) {
            Text("Sezioni", style = MaterialTheme.typography.headlineMedium, modifier = Modifier.weight(1f))
            IconButton(onClick = { editMode = !editMode }) { Icon(if (editMode) Icons.Filled.Check else Icons.Filled.Edit, if (editMode) "Done" else "Edit") }
            Box {
                IconButton(onClick = { menu = true }) { Icon(Icons.Filled.MoreVert, "More") }
                DropdownMenu(menu, { menu = false }) {
                    DropdownMenuItem(text = { Text("Manage sections") }, onClick = { menu = false; manageSections = true })
                    DropdownMenuItem(text = { Text("Macros") }, onClick = { menu = false; onMacros() })
                }
            }
        }
        if (visible.isEmpty()) {
            Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) { TextButton(onClick = { manageSections = true }) { Text("Create your first section") } }
        } else {
            ScrollableTabRow(selectedTabIndex = visible.indexOf(section).coerceAtLeast(0), edgePadding = Tokens.pad, containerColor = Color.Transparent, divider = {}) {
                visible.forEach { s ->
                    Tab(selected = s.id == section?.id, onClick = { selectedId = s.id }, text = {
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            Icon(IconRegistry.get(s.icon), null, Modifier.size(18.dp), tint = parseColor(s.color))
                            Text("  " + s.name)
                            if (s.hidden) Icon(Icons.Filled.VisibilityOff, "hidden", Modifier.size(14.dp).padding(start = 4.dp))
                        }
                    })
                }
            }
            section?.let { ButtonGrid(it, editMode, onEditButton) }
        }
    }
    if (manageSections) SectionManager { manageSections = false }
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun ButtonGrid(section: Section, editMode: Boolean, onEditButton: (String, String?) -> Unit) {
    val c = LocalContainer.current
    val scope = rememberCoroutineScope()
    val snackbar = LocalSnackbar.current
    val haptics = LocalHapticFeedback.current
    val gridState = rememberLazyGridState()
    val order = remember(section.id, section.buttons) { mutableStateListOf(*section.buttons.toTypedArray()) }
    var dragKey by remember { mutableStateOf<String?>(null) }
    var dragOffset by remember { mutableStateOf(Offset.Zero) }
    val running = remember { mutableStateListOf<String>() }
    var menuFor by remember { mutableStateOf<DashboardButton?>(null) }

    fun press(b: DashboardButton) {
        if (b.feedback == Feedback.VIBRATE) haptics.performHapticFeedback(HapticFeedbackType.LongPress)
        running += b.id
        scope.launch {
            val r = c.engine.execute(b.action.copy(name = b.action.name ?: b.name))
            running -= b.id
            // Always a short success/error popup; raw action data (JSON) is never shown to the user.
            snackbar.showSnackbar(r.summary(b.name))
        }
    }

    // In landscape / on tablets the section gets more columns (a multiple of its own), so buttons keep a
    // sensible width instead of stretching; spans keep their proportions.
    BoxWithConstraints(Modifier.fillMaxSize()) {
    val columns = section.columns * ((maxWidth - Tokens.pad * 2) / (180.dp * section.columns)).toInt().coerceIn(1, 3)
    LazyVerticalGrid(GridCells.Fixed(columns), state = gridState, modifier = Modifier.fillMaxSize().padding(Tokens.pad),
        horizontalArrangement = Arrangement.spacedBy(Tokens.gap), verticalArrangement = Arrangement.spacedBy(Tokens.gap)) {
        items(order, key = { it.id }, span = { GridItemSpan(it.size.width.coerceAtMost(columns)) }) { b ->
            val dragging = dragKey == b.id
            val dragModifier = if (!editMode) Modifier else Modifier.pointerInput(b.id) {
                detectDragGesturesAfterLongPress(
                    onDragStart = { dragKey = b.id; dragOffset = Offset.Zero; haptics.performHapticFeedback(HapticFeedbackType.LongPress) },
                    onDrag = { change, amount ->
                        change.consume()
                        dragOffset += amount
                        val items = gridState.layoutInfo.visibleItemsInfo
                        val cur = items.firstOrNull { it.key == dragKey } ?: return@detectDragGesturesAfterLongPress
                        val center = Offset(cur.offset.x + cur.size.width / 2f + dragOffset.x, cur.offset.y + cur.size.height / 2f + dragOffset.y)
                        val target = items.firstOrNull {
                            it.key != dragKey && center.x >= it.offset.x && center.x <= it.offset.x + it.size.width &&
                                center.y >= it.offset.y && center.y <= it.offset.y + it.size.height
                        }
                        if (target != null) {
                            val from = order.indexOfFirst { it.id == dragKey }
                            val to = order.indexOfFirst { it.id == target.key }
                            if (from >= 0 && to >= 0) {
                                order.add(to, order.removeAt(from))
                                dragOffset += Offset((cur.offset.x - target.offset.x).toFloat(), (cur.offset.y - target.offset.y).toFloat())
                            }
                        }
                    },
                    onDragEnd = {
                        dragKey = null; dragOffset = Offset.Zero
                        c.workspace.updateSection(section.id) { it.copy(buttons = order.toList()) } // auto-saved
                    },
                    onDragCancel = { dragKey = null; dragOffset = Offset.Zero },
                )
            }
            DashboardTile(b, running = b.id in running, editMode = editMode,
                modifier = dragModifier.zIndex(if (dragging) 1f else 0f).graphicsLayer {
                    if (dragging) { translationX = dragOffset.x; translationY = dragOffset.y; scaleX = 1.05f; scaleY = 1.05f }
                },
                onClick = { if (editMode) menuFor = b else press(b) },
                onLongClick = { if (!editMode) menuFor = b })
        }
        item(span = { GridItemSpan(columns) }) {
            TextButton(onClick = { onEditButton(section.id, null) }, modifier = Modifier.fillMaxWidth()) { Icon(Icons.Filled.Add, null); Text(" Aggiungi pulsante") }
        }
    }
    }

    menuFor?.let { b ->
        ButtonMenu(section, b, onDismiss = { menuFor = null }, onEdit = { menuFor = null; onEditButton(section.id, b.id) })
    }
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
fun DashboardTile(b: DashboardButton, running: Boolean, editMode: Boolean, modifier: Modifier = Modifier, onClick: () -> Unit, onLongClick: () -> Unit = {}) {
    val color = parseColor(b.color)
    val pulse = remember { Animatable(1f) }
    LaunchedEffect(running) {
        if (running && b.feedback == Feedback.PULSE) { pulse.animateTo(0.94f); pulse.animateTo(1f) }
    }
    Box(
        modifier
            .scale(pulse.value)
            .height((88 * b.size.height + Tokens.gap.value * (b.size.height - 1)).dp)
            .clip(RoundedCornerShape(Tokens.radiusM))
            .background(MaterialTheme.colorScheme.surfaceContainer)
            .background(color.copy(alpha = 0.14f))
            .border(1.dp, com.pcc.app.ui.theme.LocalPccColors.current.cardBorder, RoundedCornerShape(Tokens.radiusM))
            .combinedClickable(onClick = onClick, onLongClick = onLongClick)
            .padding(12.dp),
    ) {
        Column(Modifier.fillMaxSize(), verticalArrangement = Arrangement.SpaceBetween) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                // Buttons that open an app show that app's real icon (from the PC) instead of a generic glyph.
                val app = if (b.action.type == "application.launch") (b.action.parameters["application"] as? kotlinx.serialization.json.JsonPrimitive)?.content else null
                if (app != null && !running) Box(Modifier.size(34.dp), contentAlignment = Alignment.Center) { com.pcc.app.ui.components.AppIcon(app, 30.dp, color) }
                else Box(Modifier.size(34.dp).background(color, RoundedCornerShape(10.dp)), contentAlignment = Alignment.Center) {
                    if (running) CircularProgressIndicator(Modifier.size(18.dp), strokeWidth = 2.dp, color = com.pcc.app.ui.theme.readableOn(color))
                    else Icon(IconRegistry.get(b.icon), null, tint = com.pcc.app.ui.theme.readableOn(color), modifier = Modifier.size(20.dp))
                }
                if (editMode) { Spacer(Modifier.weight(1f)); Icon(Icons.Filled.Edit, null, Modifier.size(16.dp), tint = MaterialTheme.colorScheme.onSurfaceVariant) }
            }
            Column {
                Text(b.name, style = MaterialTheme.typography.titleMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                if (b.size.width > 1 || b.size.height > 1) b.description?.let { Text(it, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 2) }
            }
        }
    }
}

@Composable
private fun ButtonMenu(section: Section, b: DashboardButton, onDismiss: () -> Unit, onEdit: () -> Unit) {
    val c = LocalContainer.current
    val ws by c.workspace.state.collectAsStateWithLifecycle()
    var confirmDelete by remember { mutableStateOf(false) }
    var moveTo by remember { mutableStateOf(false) }
    AlertDialog(onDismissRequest = onDismiss, title = { Text(b.name) },
        text = {
            Column {
                TextButton(onClick = onEdit) { Text("Edit") }
                TextButton(onClick = { c.workspace.duplicateButton(section.id, b.id); onDismiss() }) { Text("Duplicate") }
                Row { SIZES.forEach { s -> TextButton(onClick = { c.workspace.resizeButton(section.id, b.id, s) }) { Text("${s.width}×${s.height}" + if (s == b.size) " ✓" else "") } } }
                TextButton(onClick = { moveTo = !moveTo }) { Text("Move to section…") }
                if (moveTo) ws.sections.filter { it.id != section.id }.forEach { s ->
                    TextButton(onClick = { c.workspace.moveButtonToSection(section.id, b.id, s.id); onDismiss() }) { Text("   → ${s.name}") }
                }
                TextButton(onClick = { confirmDelete = true }) { Text("Delete", color = Tokens.danger) }
            }
        },
        confirmButton = { TextButton(onClick = onDismiss) { Text("Close") } })
    if (confirmDelete) AlertDialog(onDismissRequest = { confirmDelete = false }, title = { Text("Delete \"${b.name}\"?") },
        confirmButton = { TextButton(onClick = { c.workspace.deleteButton(section.id, b.id); confirmDelete = false; onDismiss() }) { Text("Delete", color = Tokens.danger) } },
        dismissButton = { TextButton(onClick = { confirmDelete = false }) { Text("Cancel") } })
}

/** One-line outcome for a popup: "✓ Name: message" or "✗ Name: what failed" (first failing step of a sequence). */
fun ActionResult.summary(name: String): String {
    val detail = if (isSuccess) message.takeIf { it.isNotBlank() && !it.equals(name, ignoreCase = true) }
        else (steps?.firstOrNull { !it.isSuccess }?.message ?: message).ifBlank { "operazione non riuscita" }
    return (if (isSuccess) "✓ " else "✗ ") + name + (detail?.let { ": $it" } ?: "")
}

/** Outcome dialog (button test, macros): success or error with the step list — never raw JSON. */
@Composable
fun ResultDialog(title: String, r: ActionResult, onDismiss: () -> Unit) {
    AlertDialog(onDismissRequest = onDismiss,
        icon = { Icon(if (r.isSuccess) Icons.Filled.CheckCircle else Icons.Filled.Error, null, tint = if (r.isSuccess) Tokens.ok else Tokens.danger) },
        title = { Text(if (r.isSuccess) "Completato" else "Errore") },
        text = {
            Column(Modifier.verticalScroll(rememberScrollState())) {
                Text(title, style = MaterialTheme.typography.titleSmall)
                if (r.message.isNotBlank()) Text(r.message, color = if (r.isSuccess) MaterialTheme.colorScheme.onSurfaceVariant else Tokens.danger)
                r.steps?.takeIf { it.isNotEmpty() }?.let { steps ->
                    Spacer(Modifier.height(8.dp))
                    steps.forEachIndexed { i, s ->
                        Text("${i + 1}. ${if (s.isSuccess) "✓" else "✗"} ${s.message}", style = MaterialTheme.typography.bodyMedium,
                            color = if (s.isSuccess) MaterialTheme.colorScheme.onSurface else Tokens.danger)
                    }
                }
            }
        },
        confirmButton = { TextButton(onClick = onDismiss) { Text("OK") } })
}
