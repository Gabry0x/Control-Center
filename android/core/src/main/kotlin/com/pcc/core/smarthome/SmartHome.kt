package com.pcc.core.smarthome

import com.pcc.core.model.ActionJson
import kotlinx.serialization.Serializable
import kotlinx.serialization.builtins.ListSerializer
import kotlinx.serialization.json.JsonElement

/** Live state of a smart device as read by the agent. Null = not supported or not reported. */
@Serializable
data class SmartDeviceState(
    val online: Boolean = false, val on: Boolean? = null, val brightness: Int? = null, val color: String? = null,
    val colorTemp: Int? = null, val mode: String? = null, val error: String? = null, val capabilities: List<String> = emptyList(),
) {
    fun can(capability: String) = capability in capabilities
}

@Serializable
data class RemoteButtonInfo(val name: String, val signal: String = "ir")

/** A device saved on the PC (secrets are never sent to the phone: only [hasLocalKey]). */
@Serializable
data class SmartDevice(
    val id: String, val name: String, val provider: String, val kind: String = SmartHome.LIGHT, val host: String = "",
    val room: String? = null, val mac: String? = null, val model: String? = null,
    val tuyaId: String? = null, val tuyaVersion: String? = null, val hasLocalKey: Boolean = false,
    val devType: Int? = null, val protocol: String? = null,
    val buttons: List<RemoteButtonInfo> = emptyList(), val state: SmartDeviceState? = null,
)

/** Found on the LAN by the agent; [addedAs] is the saved device with the same address. */
@Serializable
data class DiscoveredSmartDevice(
    val provider: String, val host: String, val name: String? = null, val mac: String? = null, val model: String? = null,
    val kind: String = SmartHome.LIGHT, val tuyaId: String? = null, val tuyaVersion: String? = null, val devType: Int? = null,
    val addedAs: String? = null, val note: String? = null,
)

/** Add/edit request. [localKey] is write-only (stored encrypted on the PC). */
@Serializable
data class SmartDeviceInput(
    val id: String? = null, val name: String? = null, val provider: String? = null, val kind: String? = null, val host: String? = null,
    val room: String? = null, val mac: String? = null, val model: String? = null, val tuyaId: String? = null, val tuyaVersion: String? = null,
    val localKey: String? = null, val devType: Int? = null, val protocol: String? = null,
)

@Serializable data class TapoAccount(val configured: Boolean = false, val email: String? = null)
@Serializable data class TuyaCloudAccount(val configured: Boolean = false, val region: String? = null, val regions: List<String> = emptyList())
@Serializable data class SmartLifeAccount(val configured: Boolean = false, val username: String? = null, val pending: Boolean = false)
@Serializable data class SmartAccounts(
    val tapo: TapoAccount = TapoAccount(), val tuyaCloud: TuyaCloudAccount = TuyaCloudAccount(), val smartLife: SmartLifeAccount = SmartLifeAccount(),
)

/** QR the Smart Life app scans to link the account: [qr] is its text, [png] the image (base64), [shownOnPc] if the PC shows it too. */
@Serializable data class SmartLifeQr(val qr: String, val png: String? = null, val shownOnPc: Boolean = false)
@Serializable data class SmartLifePoll(val done: Boolean = false, val accounts: SmartAccounts? = null)

/** Result of "Sincronizza": accounts + LAN search → devices. */
@Serializable data class SmartSyncResult(
    val added: List<String> = emptyList(), val updated: List<String> = emptyList(), val notOnLan: List<String> = emptyList(),
    val needs: List<String> = emptyList(), val errors: List<String> = emptyList(), val devices: Int = 0,
) {
    /** One line for a snackbar, in Italian. */
    fun summary(): String = buildString {
        append(when {
            added.isEmpty() && updated.isEmpty() -> "Nessun dispositivo nuovo"
            else -> "Aggiunti ${added.size}, aggiornati ${updated.size}"
        })
        if (notOnLan.isNotEmpty()) append(". Non trovati in rete: ${notOnLan.joinToString()}")
        if (errors.isNotEmpty()) append(". ${errors.joinToString("; ")}")
    }
}

object SmartHome {
    const val LIGHT = "light"
    const val PLUG = "plug"
    const val REMOTE = "remote"

    const val POWER = "power"
    const val BRIGHTNESS = "brightness"
    const val COLOR = "color"
    const val COLOR_TEMP = "color_temp"

    val providers = listOf("magichome", "tapo", "broadlink", "tuya")

    fun providerLabel(p: String) = when (p) {
        "magichome" -> "Magic Home"
        "tapo" -> "TP-Link Tapo"
        "broadlink" -> "Broadlink"
        "tuya" -> "Smart Life / Tuya"
        "mergbw" -> "MeRGBW"
        else -> p
    }

    fun kindLabel(k: String) = when (k) {
        LIGHT -> "Luce"
        PLUG -> "Presa"
        REMOTE -> "Telecomando"
        else -> k
    }

    /** Devices from the data of the `smarthome.devices` action (same JSON as GET /smarthome/devices). */
    fun parseDevices(data: JsonElement?): List<SmartDevice> =
        if (data == null) emptyList()
        else runCatching { ActionJson.json.decodeFromJsonElement(ListSerializer(SmartDevice.serializer()), data) }.getOrDefault(emptyList())

    /**
     * The PC's devices together with the ones this phone reads from its own Smart Life login. A Smart Life device
     * known to both keeps the PC's name and room but takes the cloud state (the cloud answers even when the PC
     * cannot reach it on the LAN); devices only in the account are added. Null while neither list is loaded.
     */
    fun merge(pc: List<SmartDevice>?, cloud: List<SmartDevice>?): List<SmartDevice>? {
        if (pc == null && cloud == null) return null
        val byTuya = cloud.orEmpty().filter { it.tuyaId != null }.associateBy { it.tuyaId }
        val fromPc = pc.orEmpty().map { d ->
            val c = d.tuyaId?.let { byTuya[it] }
            if (d.provider == "tuya" && c != null) d.copy(state = c.state, hasLocalKey = true) else d
        }
        val pcTuya = pc.orEmpty().mapNotNull { it.tuyaId }.toSet()
        return sorted(fromPc + cloud.orEmpty().filter { it.tuyaId !in pcTuya })
    }

    /** The Smart Life id to command [d] through this phone's own login, or null when it goes through the PC. */
    fun cloudId(d: SmartDevice, cloud: List<SmartDevice>?): String? =
        d.tuyaId?.takeIf { d.provider == "tuya" && cloud.orEmpty().any { c -> c.tuyaId == it } }

    /** Lights first, then plugs, then remotes; by room and name inside each group. */
    fun sorted(devices: List<SmartDevice>): List<SmartDevice> =
        devices.sortedWith(compareBy({ listOf(LIGHT, PLUG, REMOTE).indexOf(it.kind) }, { it.room ?: "" }, { it.name.lowercase() }))

    /** "#RRGGBB" → (r, g, b), or null. */
    fun rgb(hex: String?): Triple<Int, Int, Int>? {
        val s = hex?.trim()?.removePrefix("#") ?: return null
        if (s.length != 6) return null
        val v = s.toIntOrNull(16) ?: return null
        return Triple(v shr 16 and 0xFF, v shr 8 and 0xFF, v and 0xFF)
    }

    fun hex(r: Int, g: Int, b: Int) = "#%02X%02X%02X".format(r.coerceIn(0, 255), g.coerceIn(0, 255), b.coerceIn(0, 255))

    /** Hue (0–360) at full saturation and value → "#RRGGBB". */
    fun hueToHex(hue: Float): String {
        val h = ((hue % 360f) + 360f) % 360f
        val x = 1f - kotlin.math.abs((h / 60f) % 2f - 1f)
        val (r, g, b) = when {
            h < 60 -> Triple(1f, x, 0f); h < 120 -> Triple(x, 1f, 0f); h < 180 -> Triple(0f, 1f, x)
            h < 240 -> Triple(0f, x, 1f); h < 300 -> Triple(x, 0f, 1f); else -> Triple(1f, 0f, x)
        }
        return hex((r * 255).toInt(), (g * 255).toInt(), (b * 255).toInt())
    }

    /** Hue (0–360) of a colour, or null for greys. */
    fun hueOf(hex: String?): Float? {
        val (r, g, b) = rgb(hex) ?: return null
        val max = maxOf(r, g, b); val min = minOf(r, g, b); val d = (max - min).toFloat()
        if (d == 0f) return null
        val h = when (max) {
            r -> 60f * (((g - b) / d) % 6f)
            g -> 60f * ((b - r) / d + 2f)
            else -> 60f * ((r - g) / d + 4f)
        }
        return if (h < 0) h + 360f else h
    }
}
