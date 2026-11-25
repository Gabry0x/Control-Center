package com.pcc.core.geo

import kotlinx.serialization.Serializable
import java.util.Locale
import kotlin.math.abs

/** Where a saved position comes from. */
@Serializable
enum class LocationSource { DEVICE, MANUAL }

/**
 * The last position found by the phone (or the country chosen by hand), kept in the settings so the map shows it
 * immediately at start-up and when the phone cannot locate itself.
 */
@Serializable
data class SavedLocation(
    val countryCode: String,
    val countryName: String? = null,
    val region: String? = null,
    val city: String? = null,
    val latitude: Double? = null,
    val longitude: Double? = null,
    val accuracyMeters: Float? = null,
    /** When the position was measured (epoch ms). */
    val timestamp: Long = 0,
    val source: LocationSource = LocationSource.DEVICE,
)

/** How the map's place is chosen and described. Pure logic, shared by the app and its tests. */
object GeoPolicy {
    /** A device position younger than this is reused instead of asking the phone again. */
    const val REFRESH_AFTER_MS = 30 * 60_000L
    /** A cached Android "last known location" younger than this is good enough (no new fix requested). */
    const val LAST_KNOWN_MAX_AGE_MS = 2 * 60 * 60_000L

    fun shouldRefresh(saved: SavedLocation?, manualCountry: String?, now: Long): Boolean =
        manualCountry == null && (saved == null || saved.source != LocationSource.DEVICE || now - saved.timestamp >= REFRESH_AFTER_MS || now < saved.timestamp)

    /**
     * What the map shows: the manual country when one is set (with the saved city only if it is in that country),
     * otherwise the last device position.
     */
    fun effective(saved: SavedLocation?, manualCountry: String?): SavedLocation? = when {
        manualCountry != null -> if (saved != null && saved.source == LocationSource.DEVICE && saved.countryCode.equals(manualCountry, true))
            saved.copy(source = LocationSource.MANUAL) else SavedLocation(manualCountry.uppercase(), source = LocationSource.MANUAL)
        else -> saved
    }

    /** "38,22° N · 15,24° E" */
    fun formatCoordinates(lat: Double, lon: Double): String =
        String.format(Locale.ITALY, "%.2f° %s · %.2f° %s", abs(lat), if (lat >= 0) "N" else "S", abs(lon), if (lon >= 0) "E" else "O")

    /** "adesso", "12 min fa", "3 h fa", "2 g fa" */
    fun formatAge(ms: Long): String = when {
        ms < 60_000 -> "adesso"
        ms < 3_600_000 -> "${ms / 60_000} min fa"
        ms < 86_400_000 -> "${ms / 3_600_000} h fa"
        else -> "${ms / 86_400_000} g fa"
    }

    /** Country name in Italian from its ISO code ("IT" → "Italia"), or the code itself when unknown. */
    fun countryName(iso: String): String =
        Locale("", iso.uppercase()).getDisplayCountry(Locale.ITALIAN).takeIf { it.isNotBlank() && !it.equals(iso, true) } ?: iso.uppercase()
}
