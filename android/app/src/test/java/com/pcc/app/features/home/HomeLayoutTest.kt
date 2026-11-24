package com.pcc.app.features.home

import androidx.compose.ui.unit.dp
import com.pcc.app.data.AppSettings
import com.pcc.app.data.WidgetSize
import org.junit.Assert.assertEquals
import org.junit.Test

class HomeLayoutTest {
    private val settings = AppSettings()

    @Test fun `layout depends on the width`() {
        assertEquals(HomeLayout(1, 2), HomeLayout.forWidth(390.dp))   // phone, portrait
        assertEquals(HomeLayout(2, 4), HomeLayout.forWidth(820.dp))   // phone, landscape
        assertEquals(HomeLayout(3, 4), HomeLayout.forWidth(1280.dp))  // large tablet
    }

    @Test fun `portrait packs the four hardware cards 2 by 2`() {
        val blocks = homeBlocks(AppSettings.DEFAULT_WIDGETS, settings::sizeOf, HomeLayout(1, 2))
        assertEquals(HomeBlock.SmallRow(listOf("cpu", "ram"), 2), blocks[0])
        assertEquals(HomeBlock.SmallRow(listOf("gpu", "disk"), 2), blocks[1])
        assertEquals(HomeBlock.Card("spotify"), blocks[2])
    }

    @Test fun `landscape puts the four hardware cards on one row`() {
        val blocks = homeBlocks(AppSettings.DEFAULT_WIDGETS, settings::sizeOf, HomeLayout(2, 4))
        assertEquals(HomeBlock.SmallRow(listOf("cpu", "ram", "gpu", "disk"), 4), blocks[0])
        assertEquals(AppSettings.DEFAULT_WIDGETS.drop(4).map { HomeBlock.Card(it) }, blocks.drop(1))
    }

    @Test fun `an odd small card keeps its cell width and the order is preserved`() {
        val sizes = mapOf("spotify" to WidgetSize.SMALL)
        val blocks = homeBlocks(listOf("cpu", "ram", "gpu", "network", "spotify"), { sizes[it] ?: settings.sizeOf(it) }, HomeLayout(1, 2))
        assertEquals(listOf(
            HomeBlock.SmallRow(listOf("cpu", "ram"), 2), HomeBlock.SmallRow(listOf("gpu"), 2),
            HomeBlock.Card("network"), HomeBlock.SmallRow(listOf("spotify"), 2),
        ), blocks)
    }
}
