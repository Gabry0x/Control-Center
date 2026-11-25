package com.pcc.core.dashboard

import kotlinx.serialization.Serializable

/**
 * The saved dashboard: one layout per column count (a phone in portrait, a tablet and a large window are arranged
 * independently, as on a launcher) plus each widget's own options.
 *
 * Only layouts the user actually arranged are stored; others are derived with [DashboardGrid.reflow] from the
 * closest stored one. Adding or removing a widget updates every stored layout, so all of them always contain the
 * same widgets.
 */
@Serializable
data class DashboardState(
    val layouts: Map<Int, List<GridItem>> = emptyMap(),
    val options: Map<String, WidgetOptions> = emptyMap(),
) {
    /** Widgets on the dashboard, in reading order of the stored layout with the fewest columns. */
    val widgetIds: List<String>
        get() = layouts.minByOrNull { it.key }?.value?.let { DashboardGrid.readingOrder(it).map(GridItem::id) }.orEmpty()

    /** The layout to show on a grid of [columns]; always valid (no overlaps, inside the grid). */
    fun layoutFor(columns: Int): List<GridItem> {
        layouts[columns]?.let { return DashboardGrid.normalize(it, columns, WidgetCatalog::rulesOf) }
        val source = layouts.entries.minByOrNull { kotlin.math.abs(it.key - columns) } ?: return emptyList()
        val known = source.value.filter { WidgetCatalog[it.id] != null }
        return DashboardGrid.reflow(known, columns, WidgetCatalog::rulesOrDefault)
    }

    /** Stores [items] as the arrangement for [columns]. */
    fun withLayout(columns: Int, items: List<GridItem>): DashboardState = copy(layouts = layouts + (columns to items))

    /** Adds [id] in the first free place of every stored layout ([span] on the grid being edited). */
    fun add(id: String, span: Span, columns: Int): DashboardState {
        val rules = WidgetCatalog.rulesOrDefault(id)
        val current = DashboardGrid.add(layoutFor(columns), id, rules.clamp(span.w, span.h, columns), columns)
        val others = layouts.filterKeys { it != columns }.mapValues { (cols, items) ->
            DashboardGrid.add(items, id, rules.clamp(span.w, span.h, cols), cols)
        }
        return copy(layouts = others + (columns to current))
    }

    /** Removes [id] from every layout; its options are kept so adding it back restores them. */
    fun remove(id: String): DashboardState =
        copy(layouts = layouts.mapValues { (cols, items) -> DashboardGrid.remove(items, id, cols) })

    fun optionsOf(id: String): WidgetOptions = options[id] ?: WidgetOptions()

    fun withOptions(id: String, value: WidgetOptions): DashboardState = copy(options = options + (id to value))

    companion object {
        /** Column count the first layout is built for (a phone in portrait). */
        const val BASE_COLUMNS = 4

        /** A dashboard with [ids] in this order, each with [spanOf], packed from the top on the phone grid. */
        fun fromWidgets(ids: List<String>, spanOf: (String) -> Span = { WidgetCatalog.rulesOrDefault(it).default }): DashboardState {
            var items = emptyList<GridItem>()
            ids.filter { WidgetCatalog[it] != null }.distinct().forEach { id ->
                val span = spanOf(id).let { WidgetCatalog.rulesOrDefault(id).clamp(it.w, it.h, BASE_COLUMNS) }
                items = DashboardGrid.add(items, id, span, BASE_COLUMNS)
            }
            return DashboardState(layouts = mapOf(BASE_COLUMNS to DashboardGrid.compact(items, BASE_COLUMNS)))
        }
    }
}
