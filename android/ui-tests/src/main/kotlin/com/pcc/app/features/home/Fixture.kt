package com.pcc.app.features.home

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.MutableState
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.text.style.TextOverflow
import com.pcc.app.data.ThemeMode
import com.pcc.app.ui.components.CardHeader
import com.pcc.app.ui.components.GlassCard
import com.pcc.app.ui.components.KeyValue
import com.pcc.app.ui.components.RingGauge
import com.pcc.app.ui.theme.PccTheme
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.dashboard.DashboardGrid
import com.pcc.core.dashboard.DashboardState
import com.pcc.core.dashboard.WidgetCatalog

/** Recompositions of each fake widget's content, to check that a drag does not recompose everything per pixel. */
val recompositions = HashMap<String, Int>()

/** The same wiring as HomeScreen, with stand-in widgets (no PC connection needed). */
@Composable
fun Fixture(state: MutableState<DashboardState>, editing: MutableState<Boolean>, commits: MutableList<Int>, library: MutableState<Boolean>? = null,
            settingsFor: MutableState<String?>? = null) {
    PccTheme(ThemeMode.DARK, "#8555F2") {
        val scroll = rememberScrollState()
        val viewport = remember { ViewportRef() }
        var focus by remember { mutableStateOf<String?>(null) }
        Box(Modifier.fillMaxSize()) {
            com.pcc.app.ui.components.AppBackdrop()
            BoxWithConstraints(Modifier.fillMaxSize().onGloballyPositioned { viewport.coords = it }) {
                val columns = DashboardGrid.columnsFor(maxWidth.value)
                val items = remember(state.value, columns) { state.value.layoutFor(columns) }
                Column(Modifier.fillMaxSize().verticalScroll(scroll).padding(Tokens.pad)) {
                    Text(if (editing.value) "Personalizza dashboard" else "PC Control Center", style = MaterialTheme.typography.titleLarge,
                        modifier = Modifier.padding(bottom = Tokens.gap))
                    DashboardGridView(
                        items = items, columns = columns, editing = editing.value, scroll = scroll, viewport = viewport,
                        focusId = focus, onFocusDone = { focus = null }, onEnterEdit = { editing.value = true },
                        onCommit = { l -> commits += 1; state.value = state.value.withLayout(columns, l) },
                        onRemove = { id -> state.value = state.value.remove(id) },
                        onSettings = { id -> settingsFor?.value = id },
                    ) { item ->
                        SideEffect { recompositions[item.id] = (recompositions[item.id] ?: 0) + 1 }
                        FakeWidget(item.id, item.w, item.h)
                    }
                }
                if (library?.value == true) WidgetLibrarySheet(items.mapTo(HashSet()) { it.id }, onAdd = { id, span ->
                    state.value = state.value.add(id, span, columns); library.value = false; focus = id
                }, onDismiss = { library.value = false })
                settingsFor?.value?.let { id ->
                    items.firstOrNull { it.id == id }?.let { item ->
                        WidgetSettingsSheet(item, columns, state.value.optionsOf(id), true, true,
                            onResize = { s -> state.value = state.value.withLayout(columns, DashboardGrid.resize(items, id, s.w, s.h, WidgetCatalog.rulesOrDefault(id), columns)) },
                            onOptions = { o -> state.value = state.value.withOptions(id, o) }, onRemove = { state.value = state.value.remove(id); settingsFor.value = null },
                            onDismiss = { settingsFor.value = null })
                    }
                }
            }
        }
    }
}

@Composable
private fun FakeWidget(id: String, w: Int, h: Int) {
    val (icon, color) = widgetIcon(id)
    GlassCard(Modifier.testTag("w-$id"), glow = color) {
        CardHeader(WidgetCatalog[id]?.name ?: id, icon, color)
        if (h >= 2) Text("$w×$h celle", style = MaterialTheme.typography.bodySmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
        if (id in setOf("cpu", "ram", "gpu", "disk")) RingGauge(0.42f, color, size = androidx.compose.ui.unit.Dp(40f))
        if (h >= 3) repeat(h * 2 - 3) { KeyValue("Voce ${it + 1}", "${(it * 37) % 100}%") }
    }
}
