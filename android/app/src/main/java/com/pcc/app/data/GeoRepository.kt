package com.pcc.app.data

import android.Manifest
import android.annotation.SuppressLint
import android.content.Context
import android.content.pm.PackageManager
import android.location.Address
import android.location.Geocoder
import android.location.Location
import android.location.LocationListener
import android.location.LocationManager
import android.os.Build
import android.os.Bundle
import android.os.CancellationSignal
import android.os.Looper
import android.telephony.TelephonyManager
import androidx.core.content.ContextCompat
import com.pcc.core.geo.CountryOutlines
import com.pcc.core.geo.CountryShape
import com.pcc.core.geo.GeoPolicy
import com.pcc.core.geo.LocationSource
import com.pcc.core.geo.SavedLocation
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import java.util.Locale
import kotlin.coroutines.resume

/** What the locator is doing now (the place itself is in [AppSettings.location]). */
sealed interface LocatorState {
    data object Idle : LocatorState
    data object Locating : LocatorState
    data object NoPermission : LocatorState
    data class Failed(val message: String) : LocatorState
}

/**
 * The phone's position for the holographic map.
 *
 * - Approximate only (ACCESS_COARSE_LOCATION, network provider): a country and a city need no GPS.
 * - Asked at most every 30 minutes, and only when the map is on screen; otherwise the saved position is shown.
 * - Android's cached last location is used when it is recent, so most refreshes cost nothing.
 * - Place names come from Android's Geocoder; without it (or offline) the country is found from the bundled
 *   outlines, so the map never needs a network service of its own.
 */
class GeoRepository(private val context: Context, private val settings: SettingsStore) {
    private val _state = MutableStateFlow<LocatorState>(LocatorState.Idle)
    val state: StateFlow<LocatorState> = _state.asStateFlow()
    private val lock = Mutex()

    fun hasPermission(): Boolean =
        ContextCompat.checkSelfPermission(context, Manifest.permission.ACCESS_COARSE_LOCATION) == PackageManager.PERMISSION_GRANTED ||
            ContextCompat.checkSelfPermission(context, Manifest.permission.ACCESS_FINE_LOCATION) == PackageManager.PERMISSION_GRANTED

    /** Locates the phone if the saved position is old (or always when [force]); does nothing while the country is manual. */
    suspend fun refresh(force: Boolean = false) = lock.withLock {
        val s = settings.current
        if (s.manualCountry != null) { _state.value = LocatorState.Idle; return@withLock }
        if (!force && !GeoPolicy.shouldRefresh(s.location, null, System.currentTimeMillis())) return@withLock
        if (!hasPermission()) { saveEstimate(); _state.value = LocatorState.NoPermission; return@withLock }
        _state.value = LocatorState.Locating
        val fix = runCatching { withTimeoutOrNull(30_000) { locate() } }.getOrNull()
        val place = fix?.let { describe(it) }
        if (place == null) {
            saveEstimate()
            _state.value = LocatorState.Failed(when {
                !locationEnabled() -> "Localizzazione disattivata sul telefono: attivala nelle impostazioni rapide per vedere la città."
                fix == null -> "Il telefono non ha dato una posizione. Riprova più tardi o scegli il paese."
                else -> "Non riesco a capire in quale paese ti trovi. Scegli il paese a mano."
            })
            return@withLock
        }
        settings.update { it.copy(location = place) }
        _state.value = LocatorState.Idle
    }

    /**
     * Without a fix, the country is guessed from the mobile network, the SIM or the time zone, so the map is never
     * empty. A real position (even an old one) is never replaced by a guess.
     */
    private suspend fun saveEstimate() {
        val saved = settings.current.location
        if (saved != null && saved.source == LocationSource.DEVICE) return
        val tm = context.getSystemService(Context.TELEPHONY_SERVICE) as? TelephonyManager
        val zone = java.util.TimeZone.getDefault().id
        val zoneRegion = runCatching { android.icu.util.TimeZone.getRegion(zone) }.getOrNull()
        val known = withContext(Dispatchers.IO) {
            runCatching { context.assets.open(OUTLINES).bufferedReader().useLines { CountryOutlines.codes(it) }.toSet() }.getOrDefault(emptySet())
        }
        val iso = GeoPolicy.estimatedCountry(listOf(runCatching { tm?.networkCountryIso }.getOrNull(), runCatching { tm?.simCountryIso }.getOrNull(), zoneRegion), known)
            ?: return
        if (saved != null && saved.countryCode == iso && saved.source == LocationSource.ESTIMATED) return
        settings.update { it.copy(location = SavedLocation(iso, GeoPolicy.countryName(iso), timestamp = System.currentTimeMillis(), source = LocationSource.ESTIMATED)) }
    }

    suspend fun setManualCountry(iso: String?) {
        settings.update { it.copy(manualCountry = iso?.uppercase()) }
        if (iso == null) refresh(force = true) else _state.value = LocatorState.Idle
    }

    /** Called when the permission dialog closes. */
    suspend fun onPermissionResult(granted: Boolean) {
        if (granted) refresh(force = true) else _state.value = LocatorState.NoPermission
    }

    private fun locationEnabled(): Boolean {
        val lm = context.getSystemService(Context.LOCATION_SERVICE) as? LocationManager ?: return false
        return runCatching { androidx.core.location.LocationManagerCompat.isLocationEnabled(lm) }.getOrDefault(false)
    }

    /**
     * Providers worth asking, best first. With only the approximate permission, Android 12+ lets the app use every
     * provider (it blurs the result); older versions allow GPS only with the precise permission. The fused provider
     * (Android 12+) works on Wi-Fi-only tablets where the plain network provider is often missing or off.
     */
    private fun providers(lm: LocationManager): List<String> {
        val fine = ContextCompat.checkSelfPermission(context, Manifest.permission.ACCESS_FINE_LOCATION) == PackageManager.PERMISSION_GRANTED
        val all = buildList {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) add(LocationManager.FUSED_PROVIDER)
            add(LocationManager.NETWORK_PROVIDER)
            if (fine || Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) add(LocationManager.GPS_PROVIDER)
        }
        val present = runCatching { lm.allProviders }.getOrDefault(emptyList())
        return all.filter { it in present && runCatching { lm.isProviderEnabled(it) }.getOrDefault(false) }
    }

    @SuppressLint("MissingPermission") // checked by hasPermission() before every call
    private suspend fun locate(): Location? {
        val lm = context.getSystemService(Context.LOCATION_SERVICE) as? LocationManager ?: return null
        val candidates = providers(lm)
        val last = (candidates + LocationManager.PASSIVE_PROVIDER).distinct()
            .mapNotNull { p -> runCatching { lm.getLastKnownLocation(p) }.getOrNull() }
            .maxByOrNull { it.time }
        if (last != null && System.currentTimeMillis() - last.time < GeoPolicy.LAST_KNOWN_MAX_AGE_MS) return last
        // A provider that has nothing (e.g. GPS indoors) gives up after its share of time and the next one is tried.
        for (provider in candidates) {
            withTimeoutOrNull(12_000) { currentLocation(lm, provider) }?.let { return it }
        }
        return last
    }

    /** One fresh fix; the request is cancelled if the caller gives up (timeout). */
    @SuppressLint("MissingPermission")
    private suspend fun currentLocation(lm: LocationManager, provider: String): Location? = suspendCancellableCoroutine { cont ->
        try {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
                val signal = CancellationSignal()
                cont.invokeOnCancellation { signal.cancel() }
                lm.getCurrentLocation(provider, signal, context.mainExecutor) { loc -> if (cont.isActive) cont.resume(loc) }
            } else {
                // All methods are overridden: on Android < 11 they are not default methods of the interface.
                val listener = object : LocationListener {
                    override fun onLocationChanged(location: Location) { lm.removeUpdates(this); if (cont.isActive) cont.resume(location) }
                    @Deprecated("Deprecated in Java")
                    override fun onStatusChanged(provider: String?, status: Int, extras: Bundle?) {}
                    override fun onProviderEnabled(provider: String) {}
                    override fun onProviderDisabled(provider: String) { lm.removeUpdates(this); if (cont.isActive) cont.resume(null) }
                }
                cont.invokeOnCancellation { lm.removeUpdates(listener) }
                @Suppress("DEPRECATION")
                lm.requestSingleUpdate(provider, listener, Looper.getMainLooper())
            }
        } catch (e: Exception) { // SecurityException, IllegalArgumentException (unknown provider)
            if (cont.isActive) cont.resume(null)
        }
    }

    /** Country, region and city of [loc]: Geocoder first, then the bundled outlines (country only). */
    private suspend fun describe(loc: Location): SavedLocation? {
        val address = reverseGeocode(loc.latitude, loc.longitude)
        val iso = address?.countryCode?.uppercase()?.takeIf { it.length == 2 }
            ?: withContext(Dispatchers.Default) { CountryOutlines.locate(outlineLines(), loc.latitude, loc.longitude) }
            ?: return null
        return SavedLocation(
            countryCode = iso,
            countryName = address?.countryName ?: GeoPolicy.countryName(iso),
            region = address?.adminArea,
            city = address?.locality ?: address?.subAdminArea,
            latitude = loc.latitude, longitude = loc.longitude,
            accuracyMeters = if (loc.hasAccuracy()) loc.accuracy else null,
            timestamp = System.currentTimeMillis(),
            source = LocationSource.DEVICE,
        )
    }

    private suspend fun reverseGeocode(lat: Double, lon: Double): Address? {
        if (!Geocoder.isPresent()) return null
        val geocoder = Geocoder(context, Locale.ITALIAN)
        return withTimeoutOrNull(10_000) {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) suspendCancellableCoroutine { cont ->
                try {
                    geocoder.getFromLocation(lat, lon, 1, object : Geocoder.GeocodeListener {
                        override fun onGeocode(addresses: MutableList<Address>) { if (cont.isActive) cont.resume(addresses.firstOrNull()) }
                        override fun onError(errorMessage: String?) { if (cont.isActive) cont.resume(null) }
                    })
                } catch (e: Exception) { if (cont.isActive) cont.resume(null) }
            } else withContext(Dispatchers.IO) {
                @Suppress("DEPRECATION")
                runCatching { geocoder.getFromLocation(lat, lon, 1)?.firstOrNull() }.getOrNull()
            }
        }
    }

    // ------------------------------------------------------------------ outlines (bundled asset)

    private fun outlineLines(): Sequence<String> = context.assets.open(OUTLINES).bufferedReader().readLines().asSequence()

    private var cached: CountryShape? = null

    /** Outline of [iso], read from the asset on a background thread; only the last one is kept in memory. */
    suspend fun shape(iso: String): CountryShape? {
        cached?.takeIf { it.iso.equals(iso, true) }?.let { return it }
        return withContext(Dispatchers.IO) {
            runCatching { context.assets.open(OUTLINES).bufferedReader().useLines { CountryOutlines.find(it, iso) } }.getOrNull()
        }?.also { cached = it }
    }

    /** Every country of the bundled file with its Italian name, sorted, for the manual choice. */
    suspend fun countries(): List<Pair<String, String>> = withContext(Dispatchers.IO) {
        val collator = java.text.Collator.getInstance(Locale.ITALIAN)
        runCatching { context.assets.open(OUTLINES).bufferedReader().useLines { CountryOutlines.codes(it) } }.getOrDefault(emptyList())
            .map { it to GeoPolicy.countryName(it) }
            .sortedWith { a, b -> collator.compare(a.second, b.second) }
    }

    private companion object { const val OUTLINES = "geo/countries.txt" }
}
