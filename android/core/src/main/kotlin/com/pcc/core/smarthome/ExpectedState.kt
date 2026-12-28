package com.pcc.core.smarthome

import kotlin.math.abs

/**
 * What a command asked for. Controls show it until the device reports the same, because the Smart Life cloud (and
 * the PC's LAN read) can answer with the old values for a few seconds: without this a switch jumps back to off
 * while the light is on.
 */
data class ExpectedState(
    val on: Boolean? = null, val brightness: Int? = null, val color: String? = null, val colorTemp: Int? = null, val mode: String? = null,
) {
    /** A newer command on the same device keeps what it does not change. */
    fun then(next: ExpectedState) = ExpectedState(
        next.on ?: on, next.brightness ?: brightness, next.color ?: color, next.colorTemp ?: colorTemp, next.mode ?: mode,
    )

    fun applyTo(s: SmartDeviceState?): SmartDeviceState? = s?.copy(
        online = true, error = null, on = on ?: s.on, brightness = brightness ?: s.brightness,
        color = color ?: s.color, colorTemp = colorTemp ?: s.colorTemp, mode = mode ?: s.mode,
    )

    /** True once the device reports what was asked (with the rounding the devices apply to colours and levels). */
    fun confirmedBy(s: SmartDeviceState?): Boolean {
        if (s?.online != true) return false
        if (on != null && s.on != on) return false
        if (mode != null && s.mode != mode) return false
        if (brightness != null && abs((s.brightness ?: -100) - brightness) > 3) return false
        if (colorTemp != null && abs((s.colorTemp ?: -10_000) - colorTemp) > 250) return false
        if (color != null) {
            val a = SmartHome.rgb(color) ?: return true
            val b = SmartHome.rgb(s.color) ?: return false
            if (abs(a.first - b.first) > 12 || abs(a.second - b.second) > 12 || abs(a.third - b.third) > 12) return false
        }
        return true
    }

    companion object {
        /** After this long the device's own answer wins, whatever it says. */
        const val HOLD_MS = 20_000L
    }
}
