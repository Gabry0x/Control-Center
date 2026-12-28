package com.pcc.core.smarthome

import com.pcc.core.net.HttpRequest
import com.pcc.core.net.HttpTransport
import kotlinx.coroutines.delay
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonNull
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.doubleOrNull
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.longOrNull
import kotlinx.serialization.json.put
import java.net.URLEncoder
import java.security.MessageDigest
import java.security.SecureRandom
import java.util.Base64
import java.util.UUID
import javax.crypto.Cipher
import javax.crypto.Mac
import javax.crypto.spec.GCMParameterSpec
import javax.crypto.spec.SecretKeySpec
import kotlin.math.roundToInt

class SmartLifeException(message: String) : Exception(message)

/** Tokens of one Smart Life login. Each phone/tablet has its own (a refresh may invalidate the previous refresh token). */
@Serializable
data class SmartLifeTokens(
    val access: String, val refresh: String, val expires: Long, val uid: String = "", val endpoint: String,
    val terminal: String? = null, val username: String? = null,
)

/** Where the tokens are kept (encrypted on the phone). */
interface SmartLifeTokenStore {
    fun load(): SmartLifeTokens?
    fun save(tokens: SmartLifeTokens?)
}

/** A device of the account with its last reported values by code ("switch_led": true, "bright_value_v2": 500). */
data class SmartLifeThing(
    val id: String, val name: String, val category: String, val product: String?, val online: Boolean, val homeId: String, val status: JsonObject,
)

/**
 * The Smart Life account straight from the phone: no PC needed, at home or away. Same protocol as the agent's
 * SmartLifeCloud (Home Assistant's tuya-device-sharing-sdk): QR login approved in the Smart Life app, then signed
 * requests whose query and body are AES-GCM encrypted. Written from that SDK; verified only against simulated answers.
 */
class SmartLifeDirect(private val http: HttpTransport, private val store: SmartLifeTokenStore, private val now: () -> Long = System::currentTimeMillis) {
    private val lock = Mutex()
    private val specs = mutableMapOf<String, JsonObject>()

    val linked: Boolean get() = store.load() != null

    // ---- QR login (plain HTTPS)

    /** Starts the login; returns the QR text the Smart Life app scans (Io → icona scansione in alto). */
    suspend fun startLogin(userCode: String): String {
        val code = userCode.trim()
        if (code.length !in 4..64 || code.any { it.isWhitespace() })
            throw SmartLifeException("User Code non valido: lo trovi nell'app Smart Life → Io → Impostazioni → Account e sicurezza → User Code")
        val r = http.send(HttpRequest("POST", "$QR_BASE/v1.0/m/life/home-assistant/qrcode/tokens?clientid=$CLIENT_ID&usercode=${enc(code)}&schema=$SCHEMA", timeoutMs = 15_000))
        val json = parse(r.body)
        val qr = (json?.get("result") as? JsonObject)?.str("qrcode")
        if (json?.bool("success") != true || qr.isNullOrEmpty())
            throw SmartLifeException("Smart Life: ${json?.str("msg") ?: "richiesta rifiutata"}. Controlla lo User Code.")
        pending = code to qr
        return qrText(qr)
    }

    private var pending: Pair<String, String>? = null

    /** True once the user approved the login in the Smart Life app; the tokens are then saved. */
    suspend fun pollLogin(): Boolean {
        val (code, qr) = pending ?: throw SmartLifeException("Nessun collegamento in corso: genera di nuovo il QR")
        val r = http.send(HttpRequest("GET", "$QR_BASE/v1.0/m/life/home-assistant/qrcode/tokens/${enc(qr)}?clientid=$CLIENT_ID&usercode=${enc(code)}", timeoutMs = 15_000))
        val json = parse(r.body) ?: return false
        if (json.bool("success") != true) return false
        val t = (json["t"] as? JsonPrimitive)?.longOrNull ?: now()
        store.save(parseTokens(json["result"] as? JsonObject, t, null))
        pending = null
        return true
    }

    fun logout() { store.save(null); pending = null; synchronized(specs) { specs.clear() } }

    // ---- signed requests

    private suspend fun tokens(): SmartLifeTokens = lock.withLock {
        val t = store.load() ?: throw SmartLifeException("Smart Life non collegato su questo dispositivo")
        if (t.expires - 60_000 > now()) return@withLock t
        val r = rawRequest(t, "GET", "/v1.0/m/token/${enc(t.refresh)}", null, null)
        val fresh = parseTokens(r as? JsonObject, now(), t)
        store.save(fresh)
        fresh
    }

    private suspend fun request(method: String, path: String, query: JsonObject? = null, body: JsonObject? = null): JsonElement? =
        rawRequest(tokens(), method, path, query, body)

    private suspend fun rawRequest(t: SmartLifeTokens, method: String, path: String, query: JsonObject?, body: JsonObject?): JsonElement? {
        val rid = UUID.randomUUID().toString()
        val hashKey = hashKey(rid, t.refresh)
        val secret = requestSecret(rid, hashKey)
        val queryEnc = if (query != null && query.isNotEmpty()) encrypt(query.toString(), secret) else ""
        val bodyEnc = if (body != null && body.isNotEmpty()) encrypt(body.toString(), secret) else ""
        val headers = linkedMapOf(
            "X-appKey" to CLIENT_ID, "X-requestId" to rid, "X-sid" to "", "X-time" to now().toString(), "X-token" to t.access,
        )
        headers["X-sign"] = sign(hashKey, headers, queryEnc, bodyEnc)
        val url = t.endpoint + path + if (queryEnc.isNotEmpty()) "?encdata=${enc(queryEnc)}" else ""
        val req = HttpRequest(method, url, headers + ("Content-Type" to "application/json"),
            if (bodyEnc.isNotEmpty()) buildJsonObject { put("encdata", bodyEnc) }.toString() else null, timeoutMs = 12_000)
        // One more try when the network drops for a moment: reads and "set this value" commands can safely repeat.
        // Not the token refresh, whose token may be used once only.
        val res = try {
            try { http.send(req) }
            catch (e: java.io.IOException) {
                if (path.startsWith("/v1.0/m/token/")) throw e
                delay(600); http.send(req)
            }
        } catch (e: java.io.IOException) {
            throw SmartLifeException("Smart Life non raggiungibile: controlla la connessione a internet")
        }
        val json = parse(res.body)
        if (json?.bool("success") != true) {
            val code = json?.get("code")?.let { (it as? JsonPrimitive)?.contentOrNull }
            // 1010/1011: token expired or revoked; the login has to be done again.
            if (code in setOf("1010", "1011")) store.save(null)
            throw SmartLifeException("Smart Life: ${json?.str("msg") ?: "errore ${res.status}"}" + if (code in setOf("1010", "1011")) ". Collega di nuovo l'account." else "")
        }
        val result = json["result"]
        if (result is JsonPrimitive && result.isString) {
            val plain = try { decrypt(result.content, secret) } catch (e: Exception) { throw SmartLifeException("Smart Life: risposta cifrata non leggibile") }
            return runCatching { Json.parseToJsonElement(plain) }.getOrElse { JsonPrimitive(plain) }
        }
        return result
    }

    // ---- devices

    private suspend fun homeIds(): List<String> =
        (request("GET", "/v1.0/m/life/users/homes") as? JsonArray).orEmpty()
            .mapNotNull { (it as? JsonObject)?.let { h -> h.str("ownerId") ?: h.str("homeId") } }.distinct()

    /** Every device of every home with the values the cloud last received from it. */
    suspend fun things(): List<SmartLifeThing> {
        val list = mutableListOf<SmartLifeThing>()
        for (home in homeIds()) {
            val devices = request("GET", "/v1.0/m/life/ha/home/devices", buildJsonObject { put("homeId", home) }) as? JsonArray ?: continue
            for (d in devices) {
                val o = d as? JsonObject ?: continue
                val id = o.str("id") ?: continue
                if (list.any { it.id == id }) continue
                list += SmartLifeThing(id, o.str("name") ?: id, o.str("category") ?: "", o.str("product_name"), o.bool("online") ?: true, home, statusOf(o["status"]))
            }
        }
        return list
    }

    /** What a device accepts and reports (types, ranges); kept for the app's lifetime. Empty when the cloud gives none. */
    suspend fun spec(id: String): JsonObject {
        synchronized(specs) { specs[id] }?.let { return it }
        val s = runCatching { request("GET", "/v1.1/m/life/${enc(id)}/specifications") as? JsonObject }.getOrNull()
        // A failed read is not remembered: one network hiccup would otherwise hide the device's controls until restart.
        if (s != null) synchronized(specs) { specs[id] = s }
        return s ?: JsonObject(emptyMap())
    }

    suspend fun send(id: String, commands: JsonArray) {
        request("POST", "/v1.1/m/thing/${enc(id)}/commands", body = buildJsonObject { put("commands", commands) })
    }

    /** Devices as the Home widget shows them (lights and plugs that can be switched), with state. */
    suspend fun devices(): List<SmartDevice> = things().mapNotNull { t ->
        val spec = spec(t.id)
        SmartLifeLights.toDevice(t, spec)
    }

    private suspend fun thing(id: String): SmartLifeThing =
        things().firstOrNull { it.id == id } ?: throw SmartLifeException("Dispositivo non trovato nell'account Smart Life")

    private suspend fun command(id: String, build: (SmartLifeThing, JsonObject) -> JsonArray) {
        val t = thing(id)
        if (!t.online) throw SmartLifeException("${t.name} è offline in Smart Life: è spento dall'interruttore o ha perso il Wi-Fi")
        send(id, build(t, spec(id)))
    }

    suspend fun setPower(id: String, on: Boolean) = command(id) { t, s -> SmartLifeLights.power(t, s, on) }
    suspend fun setBrightness(id: String, level: Int) = command(id) { t, s -> SmartLifeLights.brightness(t, s, level) }
    suspend fun setColor(id: String, hex: String, level: Int? = null) = command(id) { t, s -> SmartLifeLights.color(t, s, hex, level) }
    suspend fun setColorTemp(id: String, kelvin: Int) = command(id) { t, s -> SmartLifeLights.colorTemp(t, s, kelvin) }

    companion object {
        const val CLIENT_ID = "HA_3y9q4ak7g4ephrvke"
        const val SCHEMA = "haauthorize"
        const val QR_BASE = "https://apigw.iotbing.com"
        /** Ids of devices shown from the phone's own login start with this, so they never clash with the PC's ids. */
        const val ID_PREFIX = "sl:"

        fun qrText(token: String) = "tuyaSmart--qrLogin?token=$token"

        private fun enc(s: String) = URLEncoder.encode(s, "UTF-8")
        private fun parse(s: String): JsonObject? = runCatching { Json.parseToJsonElement(s) as? JsonObject }.getOrNull()
        internal fun JsonObject.str(k: String): String? = (this[k] as? JsonPrimitive)?.takeIf { it !is JsonNull }?.contentOrNull
        internal fun JsonObject.bool(k: String): Boolean? = (this[k] as? JsonPrimitive)?.booleanOrNull

        fun parseTokens(result: JsonObject?, serverTimeMs: Long, previous: SmartLifeTokens?): SmartLifeTokens {
            val r = result ?: JsonObject(emptyMap())
            // The QR login answers in snake_case, the token refresh in camelCase (as in Tuya's own SDK).
            val access = r.str("access_token") ?: r.str("accessToken")
            val refresh = r.str("refresh_token") ?: r.str("refreshToken")
            if (access.isNullOrEmpty() || refresh.isNullOrEmpty()) throw SmartLifeException("Smart Life: risposta di accesso senza token")
            val expire = ((r["expire_time"] ?: r["expireTime"]) as? JsonPrimitive)?.longOrNull ?: 7200
            return SmartLifeTokens(access, refresh, serverTimeMs + expire * 1000, r.str("uid") ?: previous?.uid ?: "",
                (r.str("endpoint") ?: previous?.endpoint ?: "https://apigw.tuyaeu.com").trimEnd('/'),
                r.str("terminal_id") ?: previous?.terminal, r.str("username") ?: previous?.username)
        }

        fun statusOf(status: JsonElement?): JsonObject = when (status) {
            is JsonObject -> status
            is JsonArray -> JsonObject(status.mapNotNull { (it as? JsonObject)?.let { o -> o.str("code")?.let { c -> c to (o["value"] ?: JsonNull) } } }.toMap())
            else -> JsonObject(emptyMap())
        }

        private fun hex(b: ByteArray) = b.joinToString("") { "%02x".format(it) }
        private fun hmac(key: String, data: String): ByteArray =
            Mac.getInstance("HmacSHA256").apply { init(SecretKeySpec(key.toByteArray(), "HmacSHA256")) }.doFinal(data.toByteArray())

        /** md5(requestId + refreshToken), lowercase hex. */
        fun hashKey(requestId: String, refreshToken: String) = hex(MessageDigest.getInstance("MD5").digest((requestId + refreshToken).toByteArray()))

        /** First 16 hex chars of HMAC-SHA256(key = requestId, data = hashKey). */
        fun requestSecret(requestId: String, hashKey: String) = hex(hmac(requestId, hashKey)).substring(0, 16)

        fun sign(hashKey: String, headers: Map<String, String>, queryEnc: String, bodyEnc: String): String {
            val parts = listOf("X-appKey", "X-requestId", "X-sid", "X-time", "X-token")
                .mapNotNull { n -> headers[n]?.takeIf { it.isNotEmpty() }?.let { "$n=$it" } }
            return hex(hmac(hashKey, parts.joinToString("||") + queryEnc + bodyEnc))
        }

        private const val NONCE_CHARS = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789"
        private val random = SecureRandom()

        /** base64(nonce (12 ASCII chars) + ciphertext + tag), AES-GCM with the 16-char secret as key. */
        fun encrypt(plain: String, secret: String, nonce: String? = null): String {
            val iv = (nonce ?: String(CharArray(12) { NONCE_CHARS[random.nextInt(NONCE_CHARS.length)] })).toByteArray(Charsets.US_ASCII)
            val c = Cipher.getInstance("AES/GCM/NoPadding").apply { init(Cipher.ENCRYPT_MODE, SecretKeySpec(secret.toByteArray(), "AES"), GCMParameterSpec(128, iv)) }
            return Base64.getEncoder().encodeToString(iv + c.doFinal(plain.toByteArray()))
        }

        fun decrypt(base64: String, secret: String): String {
            val data = Base64.getDecoder().decode(base64)
            val c = Cipher.getInstance("AES/GCM/NoPadding").apply { init(Cipher.DECRYPT_MODE, SecretKeySpec(secret.toByteArray(), "AES"), GCMParameterSpec(128, data, 0, 12)) }
            return String(c.doFinal(data, 12, data.size - 12))
        }
    }
}

/**
 * Smart Life lights and plugs in the app's terms: state (on, 1–100 brightness, colour, Kelvin) read from the cloud
 * values, and the commands for each control. Standard Tuya codes; ranges from the device's spec when it has one.
 */
object SmartLifeLights {
    private val LIGHT_CATEGORIES = setOf("dj", "dd", "xdd", "fwd", "dc", "tgq", "tgkg", "fsd", "gyd", "mbd", "sxd", "tyndj")
    private val POWER_CODES = listOf("switch_led", "switch_1", "switch", "switch_on", "power")

    private data class Range(val min: Double, val max: Double)

    /** Settable codes with their numeric range (or an empty range for non-numbers). */
    private fun functions(spec: JsonObject): Map<String, Range?> {
        val map = mutableMapOf<String, Range?>()
        for (key in listOf("functions", "status")) for (e in (spec[key] as? JsonArray).orEmpty()) {
            val o = e as? JsonObject ?: continue
            val code = (o["code"] as? JsonPrimitive)?.contentOrNull ?: continue
            val values = when (val v = o["values"]) {
                is JsonObject -> v
                is JsonPrimitive -> runCatching { Json.parseToJsonElement(v.content).jsonObject }.getOrNull()
                else -> null
            }
            val min = (values?.get("min") as? JsonPrimitive)?.doubleOrNull
            val max = (values?.get("max") as? JsonPrimitive)?.doubleOrNull
            if (key == "functions" || code !in map) map[code] = if (min != null && max != null && max > min) Range(min, max) else map[code]
        }
        return map
    }

    private fun has(t: SmartLifeThing, spec: JsonObject, code: String) = code in t.status || code in functions(spec)

    private fun pick(t: SmartLifeThing, spec: JsonObject, vararg codes: String) = codes.firstOrNull { has(t, spec, it) }

    private fun powerCode(t: SmartLifeThing, spec: JsonObject): String? =
        POWER_CODES.firstOrNull { c -> (t.status[c] as? JsonPrimitive)?.booleanOrNull != null } ?: POWER_CODES.firstOrNull { it in functions(spec) }

    private fun range(spec: JsonObject, code: String, default: Range) = functions(spec)[code] ?: default

    private fun brightCode(t: SmartLifeThing, s: JsonObject) = pick(t, s, "bright_value_v2", "bright_value")
    private fun tempCode(t: SmartLifeThing, s: JsonObject) = pick(t, s, "temp_value_v2", "temp_value")
    private fun colourCode(t: SmartLifeThing, s: JsonObject) = pick(t, s, "colour_data_v2", "colour_data")
    private fun brightDefault(code: String) = if (code.endsWith("v2")) Range(10.0, 1000.0) else Range(25.0, 255.0)
    private fun tempDefault(code: String) = if (code.endsWith("v2")) Range(0.0, 1000.0) else Range(0.0, 255.0)
    private fun svMax(code: String) = if (code.endsWith("v2")) 1000.0 else 255.0

    private fun num(t: SmartLifeThing, code: String?) = code?.let { (t.status[it] as? JsonPrimitive)?.doubleOrNull }

    private fun toPercent(v: Double, r: Range) = (1 + (v - r.min) / (r.max - r.min) * 99).roundToInt().coerceIn(1, 100)
    private fun fromPercent(p: Int, r: Range) = (r.min + (p.coerceIn(1, 100) - 1) / 99.0 * (r.max - r.min)).roundToInt()

    private fun colour(t: SmartLifeThing, code: String?): Triple<Double, Double, Double>? {
        val raw = code?.let { t.status[it] } as? JsonPrimitive ?: return null
        val o = runCatching { Json.parseToJsonElement(raw.content) as? JsonObject }.getOrNull() ?: return null
        val h = (o["h"] as? JsonPrimitive)?.doubleOrNull ?: return null
        val s = (o["s"] as? JsonPrimitive)?.doubleOrNull ?: return null
        val v = (o["v"] as? JsonPrimitive)?.doubleOrNull ?: return null
        return Triple(h, s, v)
    }

    /** A Smart Life thing as a widget device; null for things without an on/off switch (sensors, thermostats…). */
    fun toDevice(t: SmartLifeThing, spec: JsonObject): SmartDevice? {
        val power = powerCode(t, spec) ?: return null
        val light = t.category in LIGHT_CATEGORIES || power == "switch_led"
        val caps = mutableListOf(SmartHome.POWER)
        val bright = brightCode(t, spec); val temp = tempCode(t, spec); val col = colourCode(t, spec)
        if (light && bright != null) caps += SmartHome.BRIGHTNESS
        if (light && col != null) caps += SmartHome.COLOR
        if (light && temp != null) caps += SmartHome.COLOR_TEMP
        val mode = (t.status["work_mode"] as? JsonPrimitive)?.contentOrNull
        val hsv = colour(t, col)
        val colourMode = mode == "colour" && hsv != null
        val brightness = when {
            colourMode -> toPercent(hsv!!.third, Range(if (col!!.endsWith("v2")) 10.0 else 25.0, svMax(col)))
            bright != null -> num(t, bright)?.let { toPercent(it, range(spec, bright, brightDefault(bright))) }
            else -> null
        }
        val state = SmartDeviceState(
            online = t.online,
            on = (t.status[power] as? JsonPrimitive)?.booleanOrNull,
            brightness = if (light) brightness else null,
            color = hsv?.let { (h, s, _) -> hsvHex(h, s / svMax(col!!)) },
            colorTemp = if (light) temp?.let { c -> num(t, c)?.let { v -> val r = range(spec, c, tempDefault(c)); (2700 + (v - r.min) / (r.max - r.min) * 3800).roundToInt() } } else null,
            mode = when (mode) { "colour" -> "color"; "white" -> "white"; else -> null },
            error = if (t.online) null else "Offline in Smart Life",
            capabilities = caps,
        )
        return SmartDevice(id = SmartLifeDirect.ID_PREFIX + t.id, name = t.name, provider = "tuya", kind = if (light) SmartHome.LIGHT else SmartHome.PLUG,
            model = t.product, tuyaId = t.id, hasLocalKey = true, state = state)
    }

    private fun cmd(code: String, value: Any) = buildJsonObject {
        put("code", code)
        when (value) { is Boolean -> put("value", value); is Int -> put("value", value); else -> put("value", value.toString()) }
    }

    fun power(t: SmartLifeThing, spec: JsonObject, on: Boolean): JsonArray {
        val code = powerCode(t, spec) ?: throw SmartLifeException("${t.name} non si accende e spegne")
        return buildJsonArray { add(cmd(code, on)) }
    }

    fun brightness(t: SmartLifeThing, spec: JsonObject, level: Int): JsonArray {
        val power = powerCode(t, spec)
        val col = colourCode(t, spec)
        val hsv = colour(t, col)
        return buildJsonArray {
            if (power != null) add(cmd(power, true))
            if ((t.status["work_mode"] as? JsonPrimitive)?.contentOrNull == "colour" && hsv != null) {
                val max = svMax(col!!)
                add(cmd(col, colourJson(hsv.first, hsv.second, fromPercent(level, Range(if (max > 255) 10.0 else 25.0, max)).toDouble())))
            } else {
                val code = brightCode(t, spec) ?: throw SmartLifeException("${t.name} non regola la luminosità")
                add(cmd(code, fromPercent(level, range(spec, code, brightDefault(code)))))
            }
        }
    }

    /** [level] (1–100) sets the brightness together with the colour; without it the current one is kept. */
    fun color(t: SmartLifeThing, spec: JsonObject, hex: String, level: Int? = null): JsonArray {
        val code = colourCode(t, spec) ?: throw SmartLifeException("${t.name} non cambia colore")
        val (r, g, b) = SmartHome.rgb(hex) ?: throw SmartLifeException("Colore non valido: usa #RRGGBB")
        val max = svMax(code)
        val (h, s) = rgbToHs(r, g, b)
        // Keep the current brightness: from the colour value if it was in colour mode, otherwise from the white brightness.
        val v = level?.let { fromPercent(it, Range(if (max > 255) 10.0 else 25.0, max)).toDouble() }
            ?: colour(t, code)?.third?.takeIf { (t.status["work_mode"] as? JsonPrimitive)?.contentOrNull == "colour" }
            ?: brightCode(t, spec)?.let { bc -> num(t, bc)?.let { fromPercent(toPercent(it, range(spec, bc, brightDefault(bc))), Range(if (max > 255) 10.0 else 25.0, max)).toDouble() } }
            ?: max
        return buildJsonArray {
            powerCode(t, spec)?.let { add(cmd(it, true)) }
            if (has(t, spec, "work_mode")) add(cmd("work_mode", "colour"))
            add(cmd(code, colourJson(h, s * max, v)))
        }
    }

    fun colorTemp(t: SmartLifeThing, spec: JsonObject, kelvin: Int): JsonArray {
        val code = tempCode(t, spec) ?: throw SmartLifeException("${t.name} non regola il bianco")
        val r = range(spec, code, tempDefault(code))
        val v = (r.min + (kelvin.coerceIn(2700, 6500) - 2700) / 3800.0 * (r.max - r.min)).roundToInt()
        return buildJsonArray {
            powerCode(t, spec)?.let { add(cmd(it, true)) }
            if (has(t, spec, "work_mode")) add(cmd("work_mode", "white"))
            add(cmd(code, v))
        }
    }

    private fun colourJson(h: Double, s: Double, v: Double) =
        """{"h":${h.roundToInt()},"s":${s.roundToInt()},"v":${v.roundToInt()}}"""

    private fun rgbToHs(r: Int, g: Int, b: Int): Pair<Double, Double> {
        val max = maxOf(r, g, b); val min = minOf(r, g, b)
        val hue = SmartHome.hueOf(SmartHome.hex(r, g, b))?.toDouble() ?: 0.0
        val sat = if (max == 0) 0.0 else (max - min).toDouble() / max
        return hue to sat
    }

    /** Hue + saturation (0–1) at full value → "#RRGGBB". */
    private fun hsvHex(h: Double, s: Double): String {
        val (r, g, b) = SmartHome.rgb(SmartHome.hueToHex(h.toFloat()))!!
        fun mix(c: Int) = (255 - (255 - c) * s.coerceIn(0.0, 1.0)).roundToInt()
        return SmartHome.hex(mix(r), mix(g), mix(b))
    }
}
