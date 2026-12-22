package com.pcc.core

import com.pcc.core.dashboard.DashboardGrid
import com.pcc.core.dashboard.DashboardState
import com.pcc.core.dashboard.GridItem
import com.pcc.core.dashboard.Span
import com.pcc.core.dashboard.WidgetCatalog
import com.pcc.core.geo.CountryOutlines
import com.pcc.core.geo.GeoPolicy
import com.pcc.core.geo.LocationSource
import com.pcc.core.geo.MapProjection
import com.pcc.core.geo.SavedLocation
import java.io.File
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue

class GeoTest {
    /** The file bundled in the APK (app/src/main/assets). */
    private val file = File("../app/src/main/assets/geo/countries.txt")
    private fun lines() = file.readLines().asSequence()

    @Test fun `bundled outlines parse and cover the countries the map can show`() {
        val codes = CountryOutlines.codes(lines())
        assertTrue(codes.size > 200, "only ${codes.size} countries")
        assertEquals(codes.size, codes.toSet().size)
        listOf("IT", "FR", "DE", "ES", "US", "GB", "BR", "JP", "AU", "SM").forEach { assertTrue(it in codes, "$it missing") }
        lines().filter { CountryOutlines.isoOf(it) != null }.forEach { assertNotNull(CountryOutlines.parse(it), "bad line ${it.take(20)}") }
    }

    @Test fun `known places are located in the right country, offline`() {
        fun at(lat: Double, lon: Double) = CountryOutlines.locate(lines(), lat, lon)
        assertEquals("IT", at(43.77, 11.26))   // Firenze, Tuscany
        assertEquals("IT", at(45.46, 9.19))    // Milano
        assertEquals("IT", at(40.0, 9.0))      // Sardinia
        assertEquals("SM", at(43.94, 12.45))   // San Marino, an enclave of Italy
        assertEquals("FR", at(48.85, 2.35))    // Paris
        assertEquals("US", at(40.71, -74.0))   // New York
        assertEquals("JP", at(35.68, 139.69))  // Tokyo
        assertNull(at(37.0, 18.5))              // Ionian Sea
        assertEquals("IT", at(37.57, 14.28))   // Enna, inland
    }

    @Test fun `the map frames the main territory, not overseas parts`() {
        val fr = CountryOutlines.find(lines(), "fr")!!
        assertTrue(fr.focus.minLon > -10 && fr.focus.maxLon < 12, "France focus ${fr.focus}")
        assertTrue(fr.rings.size > 1)
        val us = CountryOutlines.find(lines(), "US")!!
        assertTrue(us.focus.minLon > -130, "USA focus includes Alaska: ${us.focus}")
        val it = CountryOutlines.find(lines(), "IT")!!
        assertTrue(it.focus.contains(37.5, 14.0) && it.focus.contains(40.0, 9.0), "Tuscany and Sardinia are in view")
    }

    @Test fun `projection keeps the country inside the area and its proportions`() {
        val it = CountryOutlines.find(lines(), "IT")!!
        val p = MapProjection(it.focus, 600f, 400f, 10f)
        it.rings.filter { r -> it.focus.contains(r[1].toDouble(), r[0].toDouble()) }.forEach { r ->
            for (i in r.indices step 2) {
                assertTrue(p.x(r[i]) in 9f..591f && p.y(r[i + 1]) in 9f..391f)
            }
        }
        // North is up.
        assertTrue(p.y(47f) < p.y(37f))
        assertTrue(p.x(7f) < p.x(18f))
    }

    @Test fun `refresh policy, manual country and formatting`() {
        val now = 10_000_000L
        val fresh = SavedLocation("IT", city = "Firenze", latitude = 43.77, longitude = 11.26, timestamp = now - 60_000)
        assertFalse(GeoPolicy.shouldRefresh(fresh, null, now))
        assertTrue(GeoPolicy.shouldRefresh(fresh.copy(timestamp = now - GeoPolicy.REFRESH_AFTER_MS), null, now))
        assertTrue(GeoPolicy.shouldRefresh(null, null, now))
        assertFalse(GeoPolicy.shouldRefresh(null, "FR", now), "never locate while the country is manual")

        val manualSame = GeoPolicy.effective(fresh, "it")!!
        assertEquals(LocationSource.MANUAL, manualSame.source)
        assertEquals("Firenze", manualSame.city)
        val manualOther = GeoPolicy.effective(fresh, "FR")!!
        assertEquals("FR", manualOther.countryCode)
        assertNull(manualOther.city)
        assertNull(manualOther.latitude)
        assertEquals(fresh, GeoPolicy.effective(fresh, null))

        assertEquals("43,77° N · 11,26° E", GeoPolicy.formatCoordinates(43.7713, 11.2601))
        assertEquals("33,87° S · 151,21° E", GeoPolicy.formatCoordinates(-33.87, 151.21))
        assertEquals("Italia", GeoPolicy.countryName("it"))
        assertEquals("5 min fa", GeoPolicy.formatAge(5 * 60_000L))
    }

    @Test fun `default dashboard is valid, starts with Spotify and Sonar and has no map`() {
        val d = DashboardState.defaults()
        DashboardGrid.COLUMN_STEPS.forEach { cols ->
            val l = d.layoutFor(cols)
            assertTrue(DashboardGrid.isValid(l, cols), "$cols: $l")
            assertEquals(DashboardState.PHONE_ORDER.toSet(), l.map { it.id }.toSet(), "$cols columns")
        }
        assertEquals(d.layouts.getValue(12), d.layoutFor(12), "the hand-made tablet layout is kept as is")
        assertTrue(DashboardState.PHONE_ORDER.none { it == "map" || it == "clock" })
        assertEquals(DashboardState.PHONE_ORDER, d.widgetIds, "saving the default keeps its order")
        val wide = d.layoutFor(12)
        assertEquals(GridItem("spotify", 0, 0, 6, 5), wide.first { it.id == "spotify" })
        assertEquals(GridItem("sonar", 6, 0, 6, 5), wide.first { it.id == "sonar" })
        assertEquals(GridItem("spotify", 0, 0, 4, 4), d.layoutFor(4).first { it.id == "spotify" })
    }

    @Test fun `the redesigned dashboard keeps the widgets the user had added`() {
        val d = DashboardState.redesigned(listOf("map", "clock", "cpu", "jarvis", "spotify", "remote", "sconosciuto"))
        d.layouts.forEach { (cols, l) ->
            assertTrue(DashboardGrid.isValid(l, cols), "$cols: $l")
            assertEquals(DashboardState.PHONE_ORDER.toSet() + "jarvis" + "remote", l.map { it.id }.toSet())
        }
        assertEquals("spotify", d.widgetIds.first())
    }

    @Test fun `insertAtTop pushes an arranged layout down without losing widgets`() {
        val arranged = DashboardState(layouts = mapOf(
            4 to listOf(GridItem("cpu", 2, 0, 2, 2), GridItem("ram", 0, 0, 2, 2), GridItem("spotify", 0, 2, 4, 4)),
            12 to listOf(GridItem("spotify", 0, 0, 4, 4), GridItem("cpu", 4, 0, 2, 2)),
        ))
        val out = arranged.insertAtTop("clock", Span(3, 3)).insertAtTop("map", Span(6, 4))
        out.layouts.forEach { (cols, l) ->
            assertTrue(DashboardGrid.isValid(l, cols), "$cols: $l")
            assertEquals(setOf("map", "clock", "cpu", "ram", "spotify").intersect(l.map { it.id }.toSet()), l.map { it.id }.toSet())
            assertEquals(0, l.first { it.id == "map" }.y)
        }
        val phone = out.layouts.getValue(4)
        // Relative order of the user's widgets is unchanged.
        assertTrue(phone.first { it.id == "ram" }.x == 0 && phone.first { it.id == "cpu" }.x == 2)
        assertEquals(phone.first { it.id == "ram" }.y, phone.first { it.id == "cpu" }.y)
        assertTrue(WidgetCatalog["map"] != null && WidgetCatalog["clock"] != null)
        assertEquals(out, out.insertAtTop("map", Span(6, 4)), "inserting twice does nothing")
    }
}
