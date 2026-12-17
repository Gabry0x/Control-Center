package com.pcc.core.weather

import com.pcc.core.geo.SavedLocation
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.doubleOrNull
import kotlinx.serialization.json.intOrNull
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.put
import java.net.URLEncoder
import java.util.Locale
import kotlin.math.roundToInt

/** Current weather shown next to the clock, kept in the settings so it appears at once at start-up. */
@Serializable
data class WeatherNow(
    val temperatureC: Double,
    /** WMO weather code, as returned by Open-Meteo. */
    val code: Int,
    val isDay: Boolean = true,
    /** Place the weather is for ("Firenze", "Roma"). */
    val place: String? = null,
    /** When it was fetched (epoch ms). */
    val timestamp: Long = 0,
    /** Rounded coordinates or the searched name it was fetched for: a new place means a new request. */
    val key: String = "",
)

/** The sky, grouped for one icon each. */
enum class WeatherKind { CLEAR, PARTLY_CLOUDY, CLOUDY, FOG, DRIZZLE, RAIN, SNOW, STORM }

/** Where to ask the weather for: coordinates, or a place name to look up first. */
sealed interface WeatherQuery {
    val label: String?
    val key: String
    data class At(val latitude: Double, val longitude: Double, override val label: String?) : WeatherQuery {
        override val key get() = String.format(Locale.ROOT, "%.2f,%.2f", latitude, longitude)
    }
    data class Named(val name: String, val countryCode: String?, override val label: String?) : WeatherQuery {
        override val key get() = "$name/${countryCode ?: ""}"
    }
}

/**
 * Weather from Open-Meteo (free, no key). Only the place is sent: coordinates rounded to about 1 km, or a city
 * name. Pure logic here; the app does the HTTP calls.
 */
object Weather {
    const val REFRESH_AFTER_MS = 30 * 60_000L
    private val json = Json { ignoreUnknownKeys = true }

    /**
     * What to ask for: the map's position when it has coordinates; otherwise the city of the phone's time zone
     * when it is in the same country (or no country is known); otherwise the country's own name.
     */
    fun query(place: SavedLocation?, zoneId: String, zoneCountry: String?): WeatherQuery? {
        val countryLabel = place?.countryName
        if (place?.latitude != null && place.longitude != null)
            return WeatherQuery.At(place.latitude, place.longitude, place.city ?: countryLabel)
        val zoneCity = com.pcc.core.geo.GeoPolicy.timeZoneCity(zoneId)
        val country = place?.countryCode?.uppercase()
        return when {
            zoneCity != null && (country == null || country == zoneCountry?.uppercase()) ->
                WeatherQuery.Named(zoneCity, country ?: zoneCountry?.uppercase(), place?.city)
            country != null -> WeatherQuery.Named(Locale("", country).getDisplayCountry(Locale.ENGLISH).ifBlank { country }, country, place.city ?: countryLabel)
            else -> null
        }
    }

    /**
     * The place sent to Aurora with each request, for the weather of the day's briefing: the same place as the widget's
     * (coordinates rounded to about 1 km, or a city name with its country). Nothing else about the position.
     */
    fun auroraPlace(query: WeatherQuery): JsonObject = buildJsonObject {
        when (query) {
            is WeatherQuery.At -> {
                put("latitude", Math.round(query.latitude * 100) / 100.0)
                put("longitude", Math.round(query.longitude * 100) / 100.0)
            }
            is WeatherQuery.Named -> { put("name", query.name); query.countryCode?.let { put("country", it) } }
        }
        query.label?.let { put("label", it) }
    }

    fun shouldRefresh(saved: WeatherNow?, query: WeatherQuery, now: Long): Boolean =
        saved == null || saved.key != query.key || now - saved.timestamp >= REFRESH_AFTER_MS || now < saved.timestamp

    fun forecastUrl(latitude: Double, longitude: Double): String = String.format(Locale.ROOT,
        "https://api.open-meteo.com/v1/forecast?latitude=%.2f&longitude=%.2f&current=temperature_2m,weather_code,is_day&timezone=auto",
        latitude, longitude)

    fun geocodeUrl(name: String, countryCode: String?): String =
        "https://geocoding-api.open-meteo.com/v1/search?count=1&language=it&format=json&name=" + URLEncoder.encode(name, "UTF-8") +
            (countryCode?.let { "&countryCode=" + it.uppercase() } ?: "")

    /** Current weather from a forecast response, or null when it is missing or malformed. */
    fun parseForecast(body: String, place: String?, key: String, now: Long): WeatherNow? = runCatching {
        val current = json.parseToJsonElement(body).jsonObject["current"]?.jsonObject ?: return null
        val temp = current["temperature_2m"]?.jsonPrimitive?.doubleOrNull ?: return null
        val code = current["weather_code"]?.jsonPrimitive?.intOrNull ?: return null
        val day = current["is_day"]?.jsonPrimitive?.let { it.intOrNull?.let { v -> v != 0 } ?: it.booleanOrNull } ?: true
        WeatherNow(temp, code, day, place, now, key)
    }.getOrNull()

    /** First place of a geocoding response: Italian name and coordinates. */
    fun parseGeocode(body: String): Triple<String, Double, Double>? = runCatching {
        val first = json.parseToJsonElement(body).jsonObject["results"]?.jsonArray?.firstOrNull() as? JsonObject ?: return null
        val name = first["name"]?.jsonPrimitive?.content ?: return null
        Triple(name, first["latitude"]!!.jsonPrimitive.doubleOrNull!!, first["longitude"]!!.jsonPrimitive.doubleOrNull!!)
    }.getOrNull()

    fun kind(code: Int): WeatherKind = when (code) {
        0, 1 -> WeatherKind.CLEAR
        2 -> WeatherKind.PARTLY_CLOUDY
        3 -> WeatherKind.CLOUDY
        45, 48 -> WeatherKind.FOG
        51, 53, 55, 56, 57 -> WeatherKind.DRIZZLE
        61, 63, 65, 66, 67, 80, 81, 82 -> WeatherKind.RAIN
        71, 73, 75, 77, 85, 86 -> WeatherKind.SNOW
        95, 96, 99 -> WeatherKind.STORM
        else -> WeatherKind.CLOUDY
    }

    /** Italian description of a WMO code. */
    fun label(code: Int): String = when (code) {
        0 -> "Sereno"
        1 -> "Prevalentemente sereno"
        2 -> "Poco nuvoloso"
        3 -> "Coperto"
        45, 48 -> "Nebbia"
        51, 53, 55 -> "Pioviggine"
        56, 57 -> "Pioviggine gelata"
        61, 80 -> "Pioggia debole"
        63, 81 -> "Pioggia"
        65, 82 -> "Pioggia forte"
        66, 67 -> "Pioggia gelata"
        71, 85 -> "Neve debole"
        73 -> "Neve"
        75, 86 -> "Neve forte"
        77 -> "Nevischio"
        95 -> "Temporale"
        96, 99 -> "Temporale con grandine"
        else -> "Nuvoloso"
    }

    /** "18°", "-3°" (no "-0°"). */
    fun formatTemperature(c: Double): String { val r = c.roundToInt(); return "${if (r == 0) 0 else r}°" }
}
