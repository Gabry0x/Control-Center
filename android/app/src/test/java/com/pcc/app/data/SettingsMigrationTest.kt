package com.pcc.app.data

import com.pcc.core.ai.ProviderType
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

    @Test fun `the untouched 1_1 layout moves to the new one with Sonar`() {
        val v2 = decode("""{"uiVersion":2,"homeWidgets":["spotify","cpu","ram","gpu","disk","quick","network","apps","equalizer","ai"]}""")
        val m = AppSettings.migrate(v2)
        assertEquals(AppSettings.DEFAULT_WIDGETS, m.homeWidgets)
        assertTrue("sonar" in m.homeWidgets)
    }

    @Test fun `a customized layout is kept, equalizer becomes Sonar and new widgets are appended`() {
        val m = AppSettings.migrate(decode("""{"uiVersion":2,"accent":"#EC407A","homeWidgets":["system","equalizer","cpu"]}"""))
        assertEquals("#EC407A", m.accent)
        assertEquals(listOf("system", "sonar", "cpu"), m.homeWidgets.take(3))
        assertTrue(m.homeWidgets.containsAll(AppSettings.DEFAULT_WIDGETS))
        assertTrue("equalizer" !in m.homeWidgets)
        assertEquals(m.homeWidgets.distinct(), m.homeWidgets)
    }

    @Test fun `the retired Gemini model is replaced, other models are kept`() {
        val gemini = AppSettings.migrate(decode("""{"uiVersion":2,"ai":{"provider":"gemini","model":"gemini-2.5-flash"}}"""))
        assertEquals("gemini-3.8-flash", gemini.ai.model)
        val custom = AppSettings.migrate(decode("""{"uiVersion":2,"ai":{"provider":"gemini","model":"hydrogen-4"}}"""))
        assertEquals("hydrogen-4", custom.ai.model)
        assertEquals(ProviderType.GEMINI, custom.ai.provider)
    }

    @Test fun `current settings are not touched`() {
        val s = AppSettings(homeWidgets = listOf("cpu"), uiVersion = AppSettings.CURRENT_UI_VERSION)
        assertSame(s, AppSettings.migrate(s))
    }

    @Test fun `unknown widget ids from newer versions are dropped on migration`() {
        val m = AppSettings.migrate(decode("""{"homeWidgets":["cpu","from_the_future"]}"""))
        assertTrue("from_the_future" !in m.homeWidgets)
    }

    @Test fun `2_5_0 untouched dashboard becomes the holographic default with the map`() {
        val v3 = decode("""{"uiVersion":3,"homeWidgets":["cpu","ram","gpu","disk","spotify","shortcuts","quick","apps","network","sonar"]}""")
        val m = AppSettings.migrate(v3)
        assertEquals(AppSettings.DEFAULT_WIDGETS, m.homeWidgets)
        assertEquals(com.pcc.core.dashboard.DashboardState.defaults(), m.dashboardState())
        assertEquals(AppSettings.CURRENT_UI_VERSION, m.uiVersion)
    }

    @Test fun `2_5_0 arranged dashboard keeps every widget and gets the map on top`() {
        val arranged = com.pcc.core.dashboard.DashboardState(layouts = mapOf(4 to listOf(
            com.pcc.core.dashboard.GridItem("spotify", 0, 0, 4, 4), com.pcc.core.dashboard.GridItem("cpu", 0, 4, 2, 2))))
        val m = AppSettings.migrate(AppSettings(uiVersion = 3).withDashboard(arranged))
        val layout = m.dashboardState().layoutFor(4)
        assertEquals(setOf("map", "clock", "spotify", "cpu"), layout.map { it.id }.toSet())
        assertEquals(0, layout.first { it.id == "map" }.y)
        assertTrue(layout.first { it.id == "spotify" }.y < layout.first { it.id == "cpu" }.y)
        assertTrue("map" in m.homeWidgets)
    }

    @Test fun `sizes default per widget and can be overridden`() {
        val s = AppSettings(widgetSizes = mapOf("cpu" to WidgetSize.LARGE))
        assertEquals(WidgetSize.LARGE, s.sizeOf("spotify"))
        assertEquals(WidgetSize.LARGE, s.sizeOf("cpu"))
        assertEquals(WidgetSize.SMALL, s.sizeOf("ram"))
    }

    @Test fun `a device already paired before 2_11_1 shares its settings and a fresh install waits to receive them`() {
        val paired = AppSettings.migrate(decode("""{"uiVersion":4,"theme":"LIGHT","pcs":[{"agentId":"pc1","name":"PC","host":"192.168.1.20"}]}"""))
        assertTrue(paired.profileShared)
        assertEquals(ThemeMode.LIGHT, paired.theme)
        assertEquals(AppSettings.CURRENT_UI_VERSION, paired.uiVersion)
        val unpaired = AppSettings.migrate(decode("""{"uiVersion":4}"""))
        assertEquals(false, unpaired.profileShared)
        assertEquals(false, AppSettings(uiVersion = AppSettings.CURRENT_UI_VERSION).profileShared)
    }
}
