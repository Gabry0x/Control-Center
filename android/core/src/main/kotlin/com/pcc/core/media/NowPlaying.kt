package com.pcc.core.media

import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonNull
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.doubleOrNull

/**
 * Spotify session as reported by the agent (the "media" event and the spotify.now_playing action share the shape).
 * [cover] is the raw base64 of the album art, without the data: prefix.
 */
data class NowPlaying(
    val title: String,
    val artist: String,
    val album: String,
    val status: String,
    val positionSeconds: Double?,
    val durationSeconds: Double?,
    val shuffle: Boolean?,
    val repeat: String?,
    val cover: String?,
    /** Spotify volume in the PC mixer (0–100); null when unknown. */
    val volume: Int? = null,
    /** The player accepts position changes (seek). */
    val canSeek: Boolean = false,
    /** Client clock (ms) when this sample arrived; progress is extrapolated from here while playing. */
    val receivedAt: Long,
) {
    val isPlaying: Boolean get() = status == "playing"
    val trackKey: String get() = "$title\u001f$artist\u001f$album"

    /** Position now, advancing locally while playing so the progress bar moves between agent updates. */
    fun positionAt(nowMs: Long): Double? {
        val p = positionSeconds ?: return null
        val advanced = if (isPlaying) p + (nowMs - receivedAt).coerceAtLeast(0) / 1000.0 else p
        return durationSeconds?.let { advanced.coerceIn(0.0, it) } ?: advanced
    }

    fun progressAt(nowMs: Long): Float {
        val d = durationSeconds ?: return 0f
        if (d <= 0) return 0f
        return ((positionAt(nowMs) ?: 0.0) / d).toFloat().coerceIn(0f, 1f)
    }

    companion object {
        /** Repeat cycle used by the repeat button: off → whole list → single track → off. */
        fun nextRepeat(current: String?): String = when (current) { "list" -> "track"; "track" -> "none"; else -> "list" }

        /**
         * Parses an agent payload. A heartbeat for the same track carries no cover, so the previous cover is kept;
         * a different track without a cover clears it.
         */
        fun parse(data: JsonElement?, previous: NowPlaying?, nowMs: Long): NowPlaying? {
            val o = data as? JsonObject ?: return null
            fun s(k: String) = (o[k] as? JsonPrimitive)?.takeIf { it !is JsonNull }?.contentOrNull
            fun d(k: String) = (o[k] as? JsonPrimitive)?.takeIf { !it.isString }?.doubleOrNull
            val thumb = s("thumbnail")?.substringAfter("base64,", missingDelimiterValue = "")?.ifBlank { null }
            val np = NowPlaying(
                title = s("title").orEmpty(), artist = s("artist").orEmpty(), album = s("album").orEmpty(),
                status = s("status") ?: "unknown", positionSeconds = d("positionSeconds"), durationSeconds = d("durationSeconds"),
                shuffle = (o["shuffle"] as? JsonPrimitive)?.booleanOrNull, repeat = s("repeat"), cover = null,
                volume = d("volume")?.toInt(), canSeek = (o["canSeek"] as? JsonPrimitive)?.booleanOrNull == true, receivedAt = nowMs,
            )
            val cover = thumb ?: previous?.takeIf { it.trackKey == np.trackKey }?.cover
            return np.copy(cover = cover)
        }

        fun formatTime(seconds: Double?): String {
            if (seconds == null || seconds.isNaN()) return "--:--"
            val s = seconds.toLong().coerceAtLeast(0)
            return if (s >= 3600) "%d:%02d:%02d".format(s / 3600, s % 3600 / 60, s % 60) else "%d:%02d".format(s / 60, s % 60)
        }
    }
}

/** Fixed-size history of samples per metric, for the dashboard sparklines. Immutable: each push returns a new instance. */
class MetricHistory private constructor(private val capacity: Int, private val series: Map<String, List<Float>>) {
    constructor(capacity: Int = 40) : this(capacity, emptyMap())

    operator fun get(key: String): List<Float> = series[key].orEmpty()

    fun push(values: Map<String, Float?>): MetricHistory {
        if (values.values.all { it == null }) return this
        val next = series.toMutableMap()
        values.forEach { (k, v) -> if (v != null && !v.isNaN()) next[k] = (series[k].orEmpty() + v).takeLast(capacity) }
        return MetricHistory(capacity, next)
    }
}
