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

    @Test fun `a customized dashboard gets the new arrangement and keeps the added widgets`() {
        val m = AppSettings.migrate(decode("""{"uiVersion":2,"accent":"#EC407A","homeWidgets":["system","equalizer","cpu"]}"""))
        assertEquals("#EC407A", m.accent)
        assertEquals("spotify", m.homeWidgets.first())
        assertTrue(m.homeWidgets.containsAll(AppSettings.DEFAULT_WIDGETS + "system"))
        assertTrue("cpu" !in m.homeWidgets, "CPU is in the PC card now")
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

    @Test fun `2_5_0 untouched dashboard becomes the current default`() {
        val v3 = decode("""{"uiVersion":3,"homeWidgets":["cpu","ram","gpu","disk","spotify","shortcuts","quick","apps","network","sonar"]}""")
        val m = AppSettings.migrate(v3)
        assertEquals(AppSettings.DEFAULT_WIDGETS, m.homeWidgets)
        assertEquals(com.pcc.core.dashboard.DashboardState.defaults(), m.dashboardState())
        assertEquals(AppSettings.CURRENT_UI_VERSION, m.uiVersion)
    }

    @Test fun `4_5_0 replaces the map with the new Home and keeps the user's widgets and options`() {
        val arranged = com.pcc.core.dashboard.DashboardState(
            layouts = mapOf(4 to listOf(com.pcc.core.dashboard.GridItem("map", 0, 0, 4, 3), com.pcc.core.dashboard.GridItem("jarvis", 0, 3, 4, 1))),
            options = mapOf("network" to com.pcc.core.dashboard.WidgetOptions(sparkline = false)))
        val m = AppSettings.migrate(AppSettings(uiVersion = 5).withDashboard(arranged))
        assertEquals(AppSettings.CURRENT_UI_VERSION, m.uiVersion)
        assertTrue("jarvis" in m.homeWidgets && "map" !in m.homeWidgets)
        assertTrue(m.homeWidgets.containsAll(AppSettings.DEFAULT_WIDGETS))
        assertEquals(false, m.sparklineFor("network"))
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
