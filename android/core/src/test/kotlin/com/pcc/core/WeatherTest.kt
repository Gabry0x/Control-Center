package com.pcc.core

import com.pcc.core.geo.GeoPolicy
import com.pcc.core.geo.LocationSource
import com.pcc.core.geo.SavedLocation
import com.pcc.core.weather.Weather
import com.pcc.core.weather.WeatherKind
import com.pcc.core.weather.WeatherQuery
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class WeatherTest {
    @Test fun `forecast response is parsed`() {
        val body = """{"latitude":38.22,"current":{"time":"2026-11-25T17:00","interval":900,"temperature_2m":14.6,"weather_code":61,"is_day":0}}"""
        val w = Weather.parseForecast(body, "Milazzo", "38.22,15.24", 1000)!!
        assertEquals(14.6, w.temperatureC)
        assertEquals(61, w.code)
        assertFalse(w.isDay)
        assertEquals("Milazzo", w.place)
        assertEquals(WeatherKind.RAIN, Weather.kind(w.code))
        assertEquals("Pioggia debole", Weather.label(w.code))
    }

    @Test fun `malformed or empty responses give null`() {
        assertNull(Weather.parseForecast("{}", null, "", 0))
        assertNull(Weather.parseForecast("not json", null, "", 0))
        assertNull(Weather.parseForecast("""{"current":{"temperature_2m":3}}""", null, "", 0))
        assertNull(Weather.parseGeocode("""{"generationtime_ms":0.5}"""))
    }

    @Test fun `geocoding gives the Italian name and coordinates`() {
        val g = Weather.parseGeocode("""{"results":[{"id":3169070,"name":"Roma","latitude":41.89193,"longitude":12.51133,"country_code":"IT"}]}""")!!
        assertEquals("Roma", g.first)
        assertEquals(41.89193, g.second)
        assertTrue(Weather.geocodeUrl("Buenos Aires", "ar").endsWith("name=Buenos+Aires&countryCode=AR"))
    }

    @Test fun `query uses coordinates, then the time zone city, then the country`() {
        val device = SavedLocation("IT", "Italia", city = "Milazzo", latitude = 38.2196, longitude = 15.2405)
        val at = Weather.query(device, "Europe/Rome", "IT") as WeatherQuery.At
        assertEquals("38.22,15.24", at.key)
        assertEquals("Milazzo", at.label)
        assertTrue(Weather.forecastUrl(at.latitude, at.longitude).contains("latitude=38.22&longitude=15.24"))

        val estimated = SavedLocation("IT", "Italia", source = LocationSource.ESTIMATED)
        assertEquals(WeatherQuery.Named("Rome", "IT", null), Weather.query(estimated, "Europe/Rome", "IT"))
        assertEquals(WeatherQuery.Named("Rome", "IT", null), Weather.query(null, "Europe/Rome", "IT"))

        val manualFrance = SavedLocation("FR", "Francia", source = LocationSource.MANUAL)
        assertEquals(WeatherQuery.Named("France", "FR", "Francia"), Weather.query(manualFrance, "Europe/Rome", "IT"))
        assertNull(Weather.query(null, "UTC", null))
    }

    @Test fun `refresh after 30 minutes or when the place changes`() {
        val q = WeatherQuery.Named("Rome", "IT", null)
        val w = Weather.parseForecast("""{"current":{"temperature_2m":9,"weather_code":0,"is_day":1}}""", null, q.key, 1_000_000)!!
        assertFalse(Weather.shouldRefresh(w, q, 1_000_000 + 60_000))
        assertTrue(Weather.shouldRefresh(w, q, 1_000_000 + Weather.REFRESH_AFTER_MS))
        assertTrue(Weather.shouldRefresh(w, WeatherQuery.Named("Milan", "IT", null), 1_000_000 + 60_000))
        assertTrue(Weather.shouldRefresh(null, q, 0))
    }

    @Test fun `temperatures are rounded without minus zero`() {
        assertEquals("18°", Weather.formatTemperature(17.6))
        assertEquals("0°", Weather.formatTemperature(-0.3))
        assertEquals("-3°", Weather.formatTemperature(-2.6))
    }

    @Test fun `estimated country takes the first known code`() {
        val known = setOf("IT", "FR")
        assertEquals("IT", GeoPolicy.estimatedCountry(listOf(null, "", "it", "FR"), known))
        assertEquals("FR", GeoPolicy.estimatedCountry(listOf("zz", "fr"), known))
        assertNull(GeoPolicy.estimatedCountry(listOf(null, "001"), known))
        assertEquals("Rome", GeoPolicy.timeZoneCity("Europe/Rome"))
        assertEquals("Buenos Aires", GeoPolicy.timeZoneCity("America/Argentina/Buenos_Aires"))
        assertNull(GeoPolicy.timeZoneCity("Etc/GMT+1"))
        assertNull(GeoPolicy.timeZoneCity("UTC"))
    }

    @Test fun `an estimated position is refreshed like a manual one`() {
        val est = SavedLocation("IT", timestamp = 1000, source = LocationSource.ESTIMATED)
        assertTrue(GeoPolicy.shouldRefresh(est, null, 2000))
    }
}
