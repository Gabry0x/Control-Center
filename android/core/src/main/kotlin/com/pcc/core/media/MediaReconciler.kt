package com.pcc.core.media

import kotlin.math.abs

/**
 * Merges the three sources of Spotify state so the UI never jumps back after a command:
 *  - local commands (optimistic: pause, shuffle, repeat, volume, seek),
 *  - agent samples (Windows media session, ~1 s behind and with a stale position after a seek),
 *  - optionally the Spotify Web API progress, which then owns the position.
 *
 * After a command the changed fields are *held* until a sample confirms them, or [holdMs] passes, or the track
 * changes. A sample that still shows the old value is a sample taken before the command reached the player.
 */
class MediaReconciler(private val holdMs: Long = 4_000, private val seekToleranceSec: Double = 2.5) {
    enum class Field { STATUS, SHUFFLE, REPEAT, VOLUME, POSITION }

    private data class Hold(val track: String, val fields: Set<Field>, val target: NowPlaying, val until: Long)

    private var hold: Hold? = null

    /** When true (Spotify account linked) the position comes from [external]; agent positions are ignored. */
    var externalProgress = false

    var current: NowPlaying? = null
        private set

    /** A local command: apply it immediately and hold the fields it changed. */
    fun command(nowMs: Long, transform: (NowPlaying) -> NowPlaying): NowPlaying? {
        val cur = current ?: return null
        val anchored = cur.copy(positionSeconds = cur.positionAt(nowMs), receivedAt = nowMs)
        val next = transform(anchored)
        val changed = buildSet {
            if (next.status != anchored.status) add(Field.STATUS)
            if (next.shuffle != anchored.shuffle) add(Field.SHUFFLE)
            if (next.repeat != anchored.repeat) add(Field.REPEAT)
            if (next.volume != anchored.volume) add(Field.VOLUME)
            if (next.positionSeconds != anchored.positionSeconds) add(Field.POSITION)
        }
        val previous = hold?.takeIf { it.track == next.trackKey && nowMs < it.until }?.fields.orEmpty()
        if (changed.isNotEmpty() || previous.isNotEmpty()) hold = Hold(next.trackKey, previous + changed, next, nowMs + holdMs)
        current = next
        return next
    }

    /** A sample from the agent (null = Spotify closed). Returns what the UI should show. */
    fun sample(np: NowPlaying?, nowMs: Long): NowPlaying? {
        if (np == null) { hold = null; current = null; return null }
        val prev = current
        var merged = np
        if (externalProgress && prev != null && prev.trackKey == np.trackKey) {
            merged = merged.copy(positionSeconds = prev.positionAt(nowMs), receivedAt = nowMs)
        }
        current = applyHold(merged, nowMs)
        return current
    }

    /** Position and play state from the Spotify Web API (authoritative for the position when linked). */
    fun external(positionSeconds: Double?, playing: Boolean?, nowMs: Long): NowPlaying? {
        val cur = current ?: return null
        val sample = cur.copy(
            positionSeconds = positionSeconds ?: cur.positionAt(nowMs),
            status = playing?.let { if (it) "playing" else "paused" } ?: cur.status,
            receivedAt = nowMs,
        )
        current = applyHold(sample, nowMs)
        return current
    }

    private fun applyHold(sample: NowPlaying, nowMs: Long): NowPlaying {
        val h = hold ?: return sample
        if (nowMs >= h.until || h.track != sample.trackKey) { hold = null; return sample }
        val pending = h.fields.filterNot { confirmed(it, sample, h.target, nowMs) }.toSet()
        hold = if (pending.isEmpty()) null else h.copy(fields = pending)
        var out = sample
        for (f in pending) out = when (f) {
            Field.STATUS -> out.copy(status = h.target.status)
            Field.SHUFFLE -> out.copy(shuffle = h.target.shuffle)
            Field.REPEAT -> out.copy(repeat = h.target.repeat)
            Field.VOLUME -> out.copy(volume = h.target.volume)
            Field.POSITION -> out
        }
        // Position last: it depends on the (possibly held) play state.
        if (Field.POSITION in pending) out = out.copy(positionSeconds = h.target.positionAt(nowMs), receivedAt = nowMs)
        else if (Field.STATUS in pending) out = out.copy(positionSeconds = sample.positionAt(nowMs), receivedAt = nowMs)
        return out
    }

    private fun confirmed(f: Field, s: NowPlaying, t: NowPlaying, nowMs: Long) = when (f) {
        Field.STATUS -> s.status == t.status
        Field.SHUFFLE -> s.shuffle == t.shuffle
        Field.REPEAT -> s.repeat == t.repeat
        Field.VOLUME -> s.volume == t.volume
        Field.POSITION -> {
            val a = s.positionAt(nowMs); val b = t.positionAt(nowMs)
            a != null && b != null && abs(a - b) <= seekToleranceSec
        }
    }
}

/**
 * The same idea for a single number polled from a remote (the Spotify volume from the Web API): after the user sets
 * it, polls showing the old value are ignored until one confirms it or [holdMs] passes.
 */
class HeldValue<T>(private val holdMs: Long = 4_000) {
    var value: T? = null
        private set
    private var pending: T? = null
    private var until = 0L

    fun set(v: T, nowMs: Long) { value = v; pending = v; until = nowMs + holdMs }

    fun polled(v: T?, nowMs: Long): T? {
        val p = pending
        if (p != null && nowMs < until && v != p) return value
        pending = null
        value = v
        return value
    }
}
