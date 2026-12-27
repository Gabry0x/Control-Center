package com.pcc.app.ui.components

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.rounded.Mic
import androidx.compose.material3.TextField
import androidx.compose.material3.TextFieldDefaults
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.ArrowBack
import androidx.compose.material.icons.rounded.CalendarMonth
import androidx.compose.material.icons.rounded.Checklist
import androidx.compose.material.icons.rounded.Description
import androidx.compose.material.icons.rounded.DesktopWindows
import androidx.compose.material.icons.rounded.Folder
import androidx.compose.material.icons.rounded.Home
import androidx.compose.material.icons.rounded.Kitchen
import androidx.compose.material.icons.rounded.Lightbulb
import androidx.compose.material.icons.rounded.Memory
import androidx.compose.material.icons.rounded.School
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.pcc.app.ui.theme.LocalPccColors
import com.pcc.app.ui.theme.Tokens

/*
 * The pieces of the Aurora OS tab: the hub (today's things and one tile per module), the header of a module page, the
 * side menu of wide screens and the fixed bar where a module puts its main actions. Compose only, so the screenshot
 * tests draw them as they are.
 */

/** A module of Aurora OS. [index] is the page number the screen keeps; 0 is the hub. */
enum class OsModule(val index: Int, val label: String, val icon: ImageVector, val color: Color) {
    AMBIENTI(1, "Ambienti", Icons.Rounded.DesktopWindows, Color(0xFF22D3EE)),
    FILE(2, "File", Icons.Rounded.Folder, Color(0xFF67E8F9)),
    DOCUMENTI(3, "Documenti", Icons.Rounded.Description, Color(0xFFA78BFA)),
    MEMORIA(4, "Memoria", Icons.Rounded.Lightbulb, Color(0xFFC084FC)),
    PROGETTI(5, "Progetti", Icons.Rounded.Checklist, Color(0xFF4ADE80)),
    FRIGO(6, "Frigo", Icons.Rounded.Kitchen, Color(0xFFFBBF24)),
    CIRCUITI(7, "Circuiti", Icons.Rounded.Memory, Color(0xFF38BDF8)),
    LEZIONI(8, "Lezioni", Icons.Rounded.School, Color(0xFFF472B6)),
    PIANI(9, "Piani", Icons.Rounded.CalendarMonth, Color(0xFFA5B4FC));

    companion object {
        /** The order of the tiles and of the side menu. */
        val shown = listOf(PIANI, AMBIENTI, FILE, DOCUMENTI, MEMORIA, PROGETTI, FRIGO, LEZIONI, CIRCUITI)
        fun of(index: Int): OsModule? = entries.firstOrNull { it.index == index }
    }
}

/** What a tile says under the module's name, and whether something there is waiting for the user. */
data class OsStatus(val line: String, val attention: Boolean = false)

/** One thing to look at today; a tap opens its module. */
data class OsToday(val text: String, val tag: String, val color: Color, val module: OsModule)

/** Where the main actions of the open module go: a bar that stays at the bottom while the page scrolls. */
class OsActionSlot {
    var content by mutableStateOf<(@Composable RowScope.() -> Unit)?>(null)
}

val LocalOsActions = staticCompositionLocalOf<OsActionSlot?> { null }

/** The main actions of a module page. Without a bar to go to (a test, a dialog) they are drawn where they are. */
@Composable
fun OsActions(content: @Composable RowScope.() -> Unit) {
    val slot = LocalOsActions.current
    if (slot == null) {
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp), content = content)
        return
    }
    val current by rememberUpdatedState(content)
    DisposableEffect(slot) {
        val mine: @Composable RowScope.() -> Unit = { current() }
        slot.content = mine
        onDispose { if (slot.content === mine) slot.content = null }
    }
}

/** The bar itself; draws nothing while the module has no actions. */
@Composable
fun OsActionBar(slot: OsActionSlot, modifier: Modifier = Modifier) {
    val content = slot.content ?: return
    Row(modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically, content = content)
}

@Composable
fun OsPill(online: Boolean) {
    val color = if (online) Tokens.ok else Tokens.muted
    Row(Modifier.background(color.copy(alpha = 0.16f), CircleShape).padding(horizontal = 10.dp, vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
        Box(Modifier.size(7.dp).background(color, CircleShape))
        Text(if (online) "PC online" else "PC non collegato", color = color, style = MaterialTheme.typography.labelMedium, maxLines = 1, modifier = Modifier.padding(start = 6.dp))
    }
}

/** "Da guardare oggi": nothing at all when there is nothing. */
@Composable
fun OsTodayCard(items: List<OsToday>, onOpen: (OsModule) -> Unit) {
    if (items.isEmpty()) return
    PccCard(Modifier.fillMaxWidth()) {
        HudLabel("Da guardare oggi")
        items.forEach { t ->
            Row(
                Modifier.fillMaxWidth().heightIn(min = 44.dp).clickable { onOpen(t.module) },
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Box(Modifier.size(8.dp).background(t.color, CircleShape))
                Text(t.text, style = MaterialTheme.typography.bodyMedium, maxLines = 1, overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.weight(1f).padding(horizontal = 10.dp))
                Text(t.tag, color = t.color, style = MaterialTheme.typography.labelMedium, maxLines = 1)
            }
        }
    }
}

/** The modules in [columns] columns, each with its colour and what is going on inside. */
@Composable
fun OsTiles(columns: Int, status: (OsModule) -> OsStatus, onOpen: (OsModule) -> Unit) {
    Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
        OsModule.shown.chunked(columns).forEach { row ->
            Row(Modifier.height(IntrinsicSize.Max), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                row.forEach { m -> Tile(m, status(m), Modifier.weight(1f).fillMaxHeight()) { onOpen(m) } }
                repeat(columns - row.size) { Spacer(Modifier.weight(1f)) }
            }
        }
    }
}

@Composable
private fun Tile(m: OsModule, status: OsStatus, modifier: Modifier, onClick: () -> Unit) {
    val dark = LocalPccColors.current.dark
    val shape = RoundedCornerShape(Tokens.radiusM)
    val color = if (dark) m.color else MaterialTheme.colorScheme.primary
    Column(
        modifier.clip(shape)
            .background(MaterialTheme.colorScheme.surfaceContainer)
            .background(Brush.linearGradient(listOf(color.copy(alpha = 0.18f), Color.Transparent)))
            .border(1.dp, color.copy(alpha = 0.28f), shape)
            .clickable(role = Role.Button, onClick = onClick)
            .heightIn(min = 96.dp).padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
            Icon(m.icon, null, tint = color, modifier = Modifier.size(24.dp))
            Spacer(Modifier.weight(1f))
            if (status.attention) Box(Modifier.size(9.dp).background(Tokens.warn, CircleShape))
        }
        Column {
            Text(m.label, style = MaterialTheme.typography.titleMedium, maxLines = 1)
            Text(status.line, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant,
                maxLines = 2, overflow = TextOverflow.Ellipsis)
        }
    }
}

/** Back arrow, module name in its colour, its status and whether the PC is there. [onBack] null = side menu in use. */
@Composable
fun OsModuleHeader(m: OsModule, status: OsStatus, online: Boolean, onBack: (() -> Unit)?) {
    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
        if (onBack != null) IconButton(
            onClick = onBack,
            modifier = Modifier.padding(end = 10.dp).size(44.dp).background(MaterialTheme.colorScheme.surfaceContainer, RoundedCornerShape(12.dp)),
        ) { Icon(Icons.AutoMirrored.Rounded.ArrowBack, "Torna ad Aurora OS") }
        Column(Modifier.weight(1f)) {
            Text(m.label, style = MaterialTheme.typography.headlineSmall, maxLines = 1,
                color = if (LocalPccColors.current.dark) m.color else MaterialTheme.colorScheme.primary)
            Text(status.line, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant,
                maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
        OsPill(online)
    }
}

/** Wide screens: the hub and the modules in a column that stays on the left. */
@Composable
fun OsSideMenu(selected: Int, online: Boolean, status: (OsModule) -> OsStatus, onSelect: (Int) -> Unit) {
    Column(Modifier.width(232.dp).fillMaxHeight().padding(vertical = Tokens.pad, horizontal = 12.dp)) {
        Text("Aurora OS", style = MaterialTheme.typography.headlineSmall, modifier = Modifier.padding(start = 10.dp, bottom = 10.dp))
        Column(Modifier.weight(1f).verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            SideItem("Oggi", null, Icons.Rounded.Home, Tokens.violetLight, selected == 0) { onSelect(0) }
            OsModule.shown.forEach { m ->
                SideItem(m.label, status(m).line, m.icon, m.color, selected == m.index) { onSelect(m.index) }
            }
        }
        Box(Modifier.padding(start = 10.dp, top = 8.dp)) { OsPill(online) }
    }
}

@Composable
private fun SideItem(label: String, note: String?, icon: ImageVector, color: Color, on: Boolean, onClick: () -> Unit) {
    val shape = RoundedCornerShape(12.dp)
    Row(
        Modifier.fillMaxWidth().clip(shape)
            .background(if (on) Tokens.violet.copy(alpha = 0.24f) else Color.Transparent)
            .selectable(selected = on, role = Role.Tab, onClick = onClick)
            .heightIn(min = 52.dp).padding(horizontal = 10.dp, vertical = 6.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(icon, null, tint = if (LocalPccColors.current.dark) color else MaterialTheme.colorScheme.primary, modifier = Modifier.size(22.dp))
        Column(Modifier.padding(start = 12.dp)) {
            Text(label, style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.SemiBold, maxLines = 1)
            if (note != null) Text(note, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant,
                maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
    }
}

/** Say or write it: the command goes to the PC, which shows the steps before running them. */
@Composable
fun OsCommandBar(text: String, busy: Boolean, onText: (String) -> Unit, onGo: () -> Unit, onDictate: (() -> Unit)?) {
    val shape = RoundedCornerShape(Tokens.radiusL)
    Row(
        Modifier.fillMaxWidth().clip(shape).background(MaterialTheme.colorScheme.surfaceContainer)
            .border(1.5.dp, Brush.linearGradient(listOf(Tokens.violet, Tokens.cyan, Tokens.violet.copy(alpha = 0.3f))), shape)
            .padding(horizontal = 10.dp, vertical = 8.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(Modifier.size(34.dp).background(Brush.sweepGradient(listOf(Tokens.violet, Tokens.cyan, Color(0xFFF472B6), Tokens.violet)), CircleShape), contentAlignment = Alignment.Center) {
            Box(Modifier.size(24.dp).background(Brush.radialGradient(listOf(Tokens.violetLight, Color(0xFF3B1D8F), Color(0xFF0A0C15))), CircleShape))
        }
        TextField(
            value = text, onValueChange = onText, modifier = Modifier.weight(1f),
            placeholder = { Text("Chiedi o comanda il PC", maxLines = 1, overflow = TextOverflow.Ellipsis) },
            singleLine = true, enabled = !busy,
            keyboardOptions = KeyboardOptions(imeAction = ImeAction.Go),
            keyboardActions = KeyboardActions(onGo = { onGo() }),
            colors = TextFieldDefaults.colors(
                focusedContainerColor = Color.Transparent, unfocusedContainerColor = Color.Transparent, disabledContainerColor = Color.Transparent,
                focusedIndicatorColor = Color.Transparent, unfocusedIndicatorColor = Color.Transparent, disabledIndicatorColor = Color.Transparent,
            ),
        )
        if (onDictate != null) IconButton(
            onClick = onDictate, enabled = !busy,
            modifier = Modifier.size(44.dp).background(Tokens.violet.copy(alpha = 0.28f), CircleShape),
        ) { Icon(Icons.Rounded.Mic, "Detta il comando", tint = MaterialTheme.colorScheme.onSurface) }
    }
}
