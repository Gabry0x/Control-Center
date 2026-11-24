package com.pcc.core

import com.pcc.core.media.HeldValue
import com.pcc.core.media.MediaReconciler
import com.pcc.core.media.NowPlaying
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull

class MediaReconcilerTest {
    private fun np(status: String = "playing", pos: Double = 10.0, at: Long = 0, title: String = "Song", volume: Int? = 50, shuffle: Boolean? = false) =
        NowPlaying(title, "Artist", "Album", status, pos, 200.0, shuffle, "none", null, volume, true, at)

    @Test fun `pause stays paused while late samples still say playing`() {
        val r = MediaReconciler()
        r.sample(np(), 0)
        assertEquals("paused", r.command(1_000) { it.copy(status = "paused") }!!.status)
        assertEquals("paused", r.sample(np(status = "playing", pos = 11.0, at = 1_200), 1_200)!!.status) // taken before the pause landed
        assertEquals("paused", r.sample(np(status = "paused", pos = 11.0, at = 1_800), 1_800)!!.status) // confirmed
        // After confirmation the agent is trusted again (e.g. paused from the PC keyboard later).
        assertEquals("playing", r.sample(np(status = "playing", pos = 11.0, at = 9_000), 9_000)!!.status)
    }

    @Test fun `hold expires so a command that never landed does not stick`() {
        val r = MediaReconciler(holdMs = 4_000)
        r.sample(np(), 0)
        r.command(1_000) { it.copy(status = "paused") }
        assertEquals("playing", r.sample(np(at = 5_500), 5_500)!!.status)
    }

    @Test fun `seek position is kept until the player reports it`() {
        val r = MediaReconciler()
        r.sample(np(pos = 10.0), 0)
        r.command(1_000) { it.copy(positionSeconds = 120.0) }
        // Stale sample from Windows: still around 11 s.
        assertEquals(121.0, r.sample(np(pos = 11.0, at = 2_000), 2_000)!!.positionAt(2_000)!!, 0.01)
        // Confirmed (within tolerance): the sample wins again.
        assertEquals(122.5, r.sample(np(pos = 122.5, at = 3_000), 3_000)!!.positionAt(3_000)!!, 0.01)
    }

    @Test fun `with the Web API linked the agent position is ignored and the web progress is used`() {
        val r = MediaReconciler().apply { externalProgress = true }
        r.sample(np(pos = 10.0), 0)
        r.external(60.0, true, 1_000)
        assertEquals(61.0, r.sample(np(pos = 12.0, at = 2_000), 2_000)!!.positionAt(2_000)!!, 0.01)
    }

    @Test fun `a new track or Spotify closing clears held state`() {
        val r = MediaReconciler()
        r.sample(np(), 0)
        r.command(1_000) { it.copy(shuffle = true) }
        assertEquals(false, r.sample(np(title = "Next", shuffle = false, at = 1_500), 1_500)!!.shuffle)
        assertNull(r.sample(null, 1_600))
        assertNull(r.command(1_700) { it.copy(status = "paused") })
    }

    @Test fun `held volume ignores stale polls`() {
        val v = HeldValue<Int>(holdMs = 4_000)
        v.polled(30, 0)
        v.set(60, 1_000)
        assertEquals(60, v.polled(30, 2_000))   // Spotify has not applied it yet
        assertEquals(60, v.polled(60, 3_000))   // confirmed
        assertEquals(45, v.polled(45, 10_000))  // later change from the desktop app is followed
        v.set(80, 11_000)
        assertEquals(45, v.polled(45, 16_000))  // never confirmed: after the hold the real value wins
    }
}
