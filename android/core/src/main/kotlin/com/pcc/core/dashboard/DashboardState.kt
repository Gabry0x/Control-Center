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

    /**
     * Puts [id] at the top of every stored layout, horizontally centered, pushing every other widget down by its
     * height. Used to bring a new headline widget (the map) to the top of a layout the user already arranged.
     */
    fun insertAtTop(id: String, span: Span): DashboardState {
        if (layouts.isEmpty() || layouts.values.any { l -> l.any { it.id == id } }) return this
        val rules = WidgetCatalog.rulesOrDefault(id)
        return copy(layouts = layouts.mapValues { (cols, items) ->
            val s = rules.clamp(span.w, span.h, cols)
            val shifted = items.map { it.copy(y = it.y + s.h) }
            DashboardGrid.compact(listOf(GridItem(id, (cols - s.w) / 2, 0, s.w, s.h)) + shifted, cols)
        })
    }

    fun optionsOf(id: String): WidgetOptions = options[id] ?: WidgetOptions()

    fun withOptions(id: String, value: WidgetOptions): DashboardState = copy(options = options + (id to value))

    companion object {
        /** Column count the first layout is built for (a phone in portrait). */
        const val BASE_COLUMNS = 4

        /**
         * The default dashboard: the holographic map as the centerpiece with the clock and Spotify on its left,
         * the hardware cards on its right and the audio mixer below it (12 columns, a tablet in landscape), with
         * hand-made arrangements for 8 columns and the phone. Other widths are derived from the closest one.
         */
        fun defaults(): DashboardState {
            fun g(id: String, x: Int, y: Int, w: Int, h: Int) = GridItem(id, x, y, w, h)
            val wide = listOf(
                g("clock", 0, 0, 3, 3), g("map", 3, 0, 6, 4), g("cpu", 9, 0, 3, 2),
                g("gpu", 9, 2, 3, 2), g("spotify", 0, 3, 3, 5), g("sonar", 3, 4, 6, 4), g("ram", 9, 4, 3, 2),
                g("disk", 9, 6, 3, 2), g("network", 0, 8, 4, 3), g("quick", 4, 8, 4, 3), g("apps", 8, 8, 4, 4),
                g("shortcuts", 0, 11, 8, 2),
            )
            val medium = listOf(
                g("map", 0, 0, 5, 4), g("cpu", 5, 0, 3, 2), g("ram", 5, 2, 3, 2),
                g("spotify", 0, 4, 3, 4), g("clock", 3, 4, 2, 2), g("gpu", 5, 4, 3, 2), g("network", 3, 6, 2, 2), g("disk", 5, 6, 3, 2),
                g("sonar", 0, 8, 4, 4), g("quick", 4, 8, 4, 2), g("shortcuts", 4, 10, 4, 2), g("apps", 0, 12, 4, 4),
            )
            val phoneSpans = mapOf("map" to Span(4, 3), "clock" to Span(2, 2))
            val phone = fromWidgets(PHONE_ORDER) { phoneSpans[it] ?: WidgetCatalog.rulesOrDefault(it).default }.layouts.getValue(BASE_COLUMNS)
            return DashboardState(layouts = mapOf(BASE_COLUMNS to phone, 8 to medium, 12 to wide))
        }

        /** Widgets of [defaults], in phone reading order. */
        val PHONE_ORDER = listOf("map", "clock", "cpu", "ram", "gpu", "disk", "spotify", "sonar", "quick", "network", "shortcuts", "apps")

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
