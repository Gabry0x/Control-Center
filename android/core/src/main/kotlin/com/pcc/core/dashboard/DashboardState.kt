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
         * The default dashboard (4.5.0): Spotify and Sonar first, then the day (mail, calendar, brief, notes), the
         * house and the PC. Hand-made sizes for a tablet in landscape (12 columns), 8 columns and the phone, packed in
         * reading order; other widths are derived from the closest one. The map and the clock stay in the library:
         * time, date and weather are next to the greeting.
         */
        fun defaults(): DashboardState {
            fun s(w: Int, h: Int) = Span(w, h)
            val wide = listOf(
                "spotify" to s(6, 5), "sonar" to s(6, 5),
                "mail" to s(3, 4), "calendar" to s(3, 4), "brief" to s(3, 4), "notes" to s(3, 4),
                "automations" to s(6, 3), "pc" to s(3, 3), "smarthome" to s(3, 3),
                "pc_temps" to s(3, 3), "network" to s(3, 3), "disk" to s(3, 3), "quick" to s(3, 3),
                "equalizer" to s(4, 4), "processes" to s(8, 4),
                "apps" to s(8, 3), "shortcuts" to s(4, 3),
            )
            val medium = listOf(
                "spotify" to s(4, 5), "sonar" to s(4, 5), "calendar" to s(4, 4), "mail" to s(4, 4),
                "pc" to s(4, 3), "smarthome" to s(4, 3), "pc_temps" to s(4, 3), "network" to s(4, 3),
                "notes" to s(4, 4), "brief" to s(4, 4), "automations" to s(8, 3), "disk" to s(4, 3), "quick" to s(4, 3),
                "equalizer" to s(4, 4), "processes" to s(4, 4), "apps" to s(4, 4), "shortcuts" to s(4, 2),
            )
            val phoneSpans = mapOf("spotify" to s(4, 4), "sonar" to s(4, 4), "smarthome" to s(4, 3), "disk" to s(2, 2), "quick" to s(2, 2),
                "shortcuts" to s(4, 2), "network" to s(4, 3), "apps" to s(4, 3), "processes" to s(4, 3))
            fun packed(items: List<Pair<String, Span>>, columns: Int): List<GridItem> =
                DashboardGrid.compact(items.fold(emptyList<GridItem>()) { all, (id, span) ->
                    DashboardGrid.add(all, id, WidgetCatalog.rulesOrDefault(id).clamp(span.w, span.h, columns), columns)
                }, columns)
            val phone = PHONE_ORDER.map { it to (phoneSpans[it] ?: WidgetCatalog.rulesOrDefault(it).default) }
            return DashboardState(layouts = mapOf(BASE_COLUMNS to packed(phone, BASE_COLUMNS), 8 to packed(medium, 8), 12 to packed(wide, 12)))
        }

        /** Widgets of [defaults], in phone reading order. */
        val PHONE_ORDER = listOf("spotify", "sonar", "calendar", "mail", "pc", "smarthome", "pc_temps", "network", "disk", "quick",
            "equalizer", "processes", "apps", "notes", "brief", "automations", "shortcuts")

        /** Replaced by the 4.5.0 defaults: the map and clock are now the header, CPU/RAM/GPU the PC card. */
        private val REPLACED = setOf("map", "clock", "cpu", "ram", "gpu")

        /**
         * The 4.5.0 layout for someone who already had a dashboard: the new arrangement, followed by any other widget
         * they had added, with its options.
         */
        fun redesigned(had: List<String>, options: Map<String, WidgetOptions> = emptyMap()): DashboardState =
            had.filter { it !in REPLACED && it !in PHONE_ORDER && WidgetCatalog[it] != null }.distinct()
                .fold(defaults()) { d, id -> d.add(id, WidgetCatalog.rulesOrDefault(id).default, BASE_COLUMNS) }
                .copy(options = options)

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
