package com.pcc.app.data

import com.pcc.core.geo.GeoPolicy
import com.pcc.core.weather.Weather
import com.pcc.core.weather.WeatherQuery
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import okhttp3.OkHttpClient
import okhttp3.Request
import java.util.TimeZone
import java.util.concurrent.TimeUnit

/**
 * Current weather for the place on the map, from Open-Meteo (free, no account). Only the place is sent: the
 * coordinates rounded to about 1 km, or a city name when the position is only a country. At most one request
 * every 30 minutes; the last result is saved in the settings and shown at start-up. Failures are silent: the top
 * bar keeps the last weather, or shows none.
 */
class WeatherRepository(private val settings: SettingsStore) {
    private val lock = Mutex()
    private val http by lazy { OkHttpClient.Builder().callTimeout(15, TimeUnit.SECONDS).build() }

    suspend fun refresh(force: Boolean = false) = lock.withLock {
        val s = settings.current
        val zone = TimeZone.getDefault().id
        val zoneCountry = runCatching { android.icu.util.TimeZone.getRegion(zone) }.getOrNull()?.takeIf { it.length == 2 }
        val query = Weather.query(GeoPolicy.effective(s.location, s.manualCountry), zone, zoneCountry) ?: return@withLock
        val now = System.currentTimeMillis()
        if (!force && !Weather.shouldRefresh(s.weather, query, now)) return@withLock
        val result = withContext(Dispatchers.IO) {
            runCatching {
                val (label, lat, lon) = when (query) {
                    is WeatherQuery.At -> Triple(query.label, query.latitude, query.longitude)
                    is WeatherQuery.Named -> Weather.parseGeocode(get(Weather.geocodeUrl(query.name, query.countryCode)) ?: return@runCatching null)
                        ?.let { (name, la, lo) -> Triple(query.label ?: name, la, lo) } ?: return@runCatching null
                }
                Weather.parseForecast(get(Weather.forecastUrl(lat, lon)) ?: return@runCatching null, label, query.key, now)
            }.getOrNull()
        } ?: return@withLock
        settings.update { it.copy(weather = result) }
    }

    private fun get(url: String): String? =
        http.newCall(Request.Builder().url(url).header("User-Agent", "PcControlCenter").build()).execute().use { r -> if (r.isSuccessful) r.body?.string() else null }
}
