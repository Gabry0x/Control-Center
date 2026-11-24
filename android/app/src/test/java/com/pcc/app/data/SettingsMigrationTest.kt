package com.pcc.app.data

import com.pcc.core.model.ActionJson
import org.junit.Assert.assertEquals
import org.junit.Assert.assertSame
import org.junit.Assert.assertTrue
import org.junit.Test

class SettingsMigrationTest {
    private fun decode(json: String) = ActionJson.json.decodeFromString(AppSettings.serializer(), json)

    @Test fun `settings from 1_0 with the old default layout get the new dashboard and accent`() {
        val old = decode("""{"theme":"DARK","accent":"#5B8DEF","homeWidgets":["cpu","ram","gpu","cpu_temp","gpu_temp","network","storage","system"]}""")
        assertEquals(0, old.uiVersion)
        val m = AppSettings.migrate(old)
        assertEquals(AppSettings.DEFAULT_WIDGETS, m.homeWidgets)
        assertEquals(AppSettings.DEFAULT_ACCENT, m.accent)
        assertEquals(AppSettings.CURRENT_UI_VERSION, m.uiVersion)
    }

    @Test fun `a customized layout and accent are kept, with Spotify added first`() {
        val m = AppSettings.migrate(decode("""{"accent":"#EC407A","homeWidgets":["system","cpu"]}"""))
        assertEquals("#EC407A", m.accent)
        assertEquals(listOf("spotify", "system", "cpu"), m.homeWidgets.take(3))
        assertTrue(m.homeWidgets.containsAll(AppSettings.DEFAULT_WIDGETS))
        assertEquals(m.homeWidgets.distinct(), m.homeWidgets)
    }

    @Test fun `current settings are not touched`() {
        val s = AppSettings(homeWidgets = listOf("cpu"), uiVersion = AppSettings.CURRENT_UI_VERSION)
        assertSame(s, AppSettings.migrate(s))
    }

    @Test fun `unknown widget ids from newer versions are dropped on migration`() {
        val m = AppSettings.migrate(decode("""{"homeWidgets":["cpu","from_the_future"]}"""))
        assertTrue("from_the_future" !in m.homeWidgets)
    }

    @Test fun `sizes default per widget and can be overridden`() {
        val s = AppSettings(widgetSizes = mapOf("cpu" to WidgetSize.LARGE))
        assertEquals(WidgetSize.LARGE, s.sizeOf("spotify"))
        assertEquals(WidgetSize.LARGE, s.sizeOf("cpu"))
        assertEquals(WidgetSize.SMALL, s.sizeOf("ram"))
    }
}
