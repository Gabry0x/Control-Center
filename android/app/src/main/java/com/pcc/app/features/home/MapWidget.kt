package com.pcc.app.features.home

import android.Manifest
import android.app.Activity
import android.content.Intent
import android.net.Uri
import android.provider.Settings
import androidx.compose.ui.platform.LocalContext
import androidx.core.app.ActivityCompat
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.repeatOnLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.data.LocatorState
import com.pcc.core.geo.CountryShape
import com.pcc.core.geo.GeoPolicy
import com.pcc.core.geo.LocationSource
import kotlinx.coroutines.launch

/**
 * The holographic map on the dashboard, wired to the phone's position. The position is refreshed when the map
 * comes on screen (and when the app comes back), at most every 30 minutes; the permission is asked once, then
 * only from the card's button.
 */
@Composable
internal fun MapWidget(large: Boolean) {
    val c = LocalContainer.current
    val settings by c.settings.state.collectAsStateWithLifecycle()
    val locator by c.geo.state.collectAsStateWithLifecycle()
    val scope = rememberCoroutineScope()
    val permission = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        scope.launch { c.geo.onPermissionResult(granted) }
    }
    val context = LocalContext.current
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    LaunchedEffect(Unit) {
        lifecycle.repeatOnLifecycle(Lifecycle.State.RESUMED) {
            val s = c.settings.current
            if (s.manualCountry == null && !c.geo.hasPermission() && !s.locationPermissionAsked) {
                c.settings.update { it.copy(locationPermissionAsked = true) }
                permission.launch(Manifest.permission.ACCESS_COARSE_LOCATION)
            } else c.geo.refresh()
        }
    }

    val manual = settings.manualCountry
    val place = GeoPolicy.effective(settings.location, manual)
    val iso = place?.countryCode
    val shape by produceState<CountryShape?>(null, iso) { value = iso?.let { c.geo.shape(it) } }
    var picking by remember { mutableStateOf(false) }
    val countries by produceState<List<Pair<String, String>>?>(null, picking) { if (picking && value == null) value = c.geo.countries() }

    val now = System.currentTimeMillis()
    val status = when {
        manual != null -> MapStatus.MANUAL
        locator is LocatorState.Locating -> MapStatus.LOCATING
        place == null -> MapStatus.NONE
        place.source == LocationSource.ESTIMATED -> MapStatus.ESTIMATED
        locator is LocatorState.Failed || locator is LocatorState.NoPermission || now - place.timestamp > 2 * GeoPolicy.REFRESH_AFTER_MS -> MapStatus.LAST_KNOWN
        else -> MapStatus.LIVE
    }
    val detail = when {
        manual != null -> "Posizione automatica disattivata."
        locator is LocatorState.Failed -> (locator as LocatorState.Failed).message +
            (if (place?.source == LocationSource.ESTIMATED) " Paese stimato dalla rete e dal fuso orario." else "")
        locator is LocatorState.NoPermission -> (if (place != null) "Paese stimato dalla rete e dal fuso orario. " else "") +
            "Consenti la posizione approssimativa per vedere la città."
        place != null && place.source == LocationSource.DEVICE -> "Aggiornata " + GeoPolicy.formatAge(now - place.timestamp) +
            (place.accuracyMeters?.let { a -> " · precisione ± " + if (a >= 1000) "%.0f km".format(a / 1000) else "%.0f m".format(a) } ?: "")
        else -> null
    }
    HoloMapCard(
        state = MapViewState(iso, place?.countryName ?: iso?.let(GeoPolicy::countryName), place?.region, place?.city,
            place?.latitude, place?.longitude, status, detail),
        shape = shape,
        large = large,
        onRefresh = { scope.launch { c.geo.refresh(force = true) }; Unit },
        onChooseCountry = { picking = true },
        onAutomatic = if (manual != null) ({ scope.launch { c.geo.setManualCountry(null) }; Unit }) else null,
        onGrant = if (manual == null && locator is LocatorState.NoPermission) ({
            // After a second "no" Android stops showing the request: the app's settings page is the only way left.
            val activity = context as? Activity
            if (settings.locationPermissionAsked && activity != null &&
                !ActivityCompat.shouldShowRequestPermissionRationale(activity, Manifest.permission.ACCESS_COARSE_LOCATION)) {
                runCatching { context.startActivity(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.fromParts("package", context.packageName, null))) }
            } else permission.launch(Manifest.permission.ACCESS_COARSE_LOCATION)
            Unit
        }) else null,
    )
    if (picking) CountryPickerDialog(countries, iso, onPick = { code -> picking = false; scope.launch { c.geo.setManualCountry(code) } }, onDismiss = { picking = false })
}

/** Clock with the place shown on the map (no location request of its own). */
@Composable
internal fun ClockWidget() {
    val c = LocalContainer.current
    val settings by c.settings.state.collectAsStateWithLifecycle()
    val place = GeoPolicy.effective(settings.location, settings.manualCountry)
    val label = place?.let { p -> listOfNotNull(p.city, p.countryName ?: GeoPolicy.countryName(p.countryCode)).distinct().joinToString(", ") }
    ClockCard(label)
}
