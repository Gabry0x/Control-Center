package com.pcc.app.features.home

import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import com.pcc.app.data.WidgetSize

/**
 * How the dashboard is arranged for the available width:
 *  - [lanes]: columns of the masonry grid used by the larger cards (1 on phones in portrait, 2 in landscape/tablets).
 *  - [rowSlots]: small cards (CPU, RAM…) are packed into full-width rows of this many equal cells.
 */
data class HomeLayout(val lanes: Int, val rowSlots: Int) {
    companion object {
        fun forWidth(width: Dp): HomeLayout = when {
            width >= 1200.dp -> HomeLayout(lanes = 3, rowSlots = 4)
            width >= 600.dp -> HomeLayout(lanes = 2, rowSlots = 4)
            else -> HomeLayout(lanes = 1, rowSlots = 2)
        }
    }
}

/** A dashboard entry: a row of small cards sharing the same height, or a single larger card. */
sealed interface HomeBlock {
    val key: String

    /** [slots] cells; when there are fewer widgets the rest stays empty so cards keep the same width. */
    data class SmallRow(val widgets: List<String>, val slots: Int) : HomeBlock {
        override val key get() = "row:" + widgets.joinToString(",")
    }

    data class Card(val widget: String) : HomeBlock {
        override val key get() = widget
    }
}

/**
 * Groups consecutive SMALL widgets into rows of [HomeLayout.rowSlots]; every other widget is its own card.
 * The user's order is preserved.
 */
fun homeBlocks(widgets: List<String>, sizeOf: (String) -> WidgetSize, layout: HomeLayout): List<HomeBlock> {
    val out = mutableListOf<HomeBlock>()
    val run = mutableListOf<String>()
    fun flush() {
        run.chunked(layout.rowSlots).forEach { out += HomeBlock.SmallRow(it, layout.rowSlots) }
        run.clear()
    }
    widgets.forEach { w -> if (sizeOf(w) == WidgetSize.SMALL) run += w else { flush(); out += HomeBlock.Card(w) } }
    flush()
    return out
}

