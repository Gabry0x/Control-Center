package com.pcc.core

import com.pcc.core.media.MetricHistory
import com.pcc.core.media.NowPlaying
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonNull
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull
import kotlin.test.assertTrue

class NowPlayingTest {
    private fun payload(title: String = "Blinding Lights", status: String = "playing", position: Double = 84.0, cover: String? = null) = Json.parseToJsonElement(
        """{"app":"Spotify.exe","title":"$title","artist":"The Weeknd","album":"After Hours","status":"$status",
           "positionSeconds":$position,"durationSeconds":200,"shuffle":true,"repeat":"none","volume":65,"canSeek":true${cover?.let { ",\"thumbnail\":\"data:image/jpeg;base64,$it\"" } ?: ""}}""")

    @Test fun `parses the agent payload`() {
        val np = NowPlaying.parse(payload(cover = "QUJD"), null, 1_000)!!
        assertEquals("Blinding Lights", np.title)
        assertEquals("The Weeknd", np.artist)
        assertEquals(true, np.shuffle)
        assertEquals("QUJD", np.cover)
        assertTrue(np.isPlaying)
        assertEquals(65, np.volume)
        assertTrue(np.canSeek)
    }

    @Test fun `null or missing data means no session`() {
        assertNull(NowPlaying.parse(JsonNull, null, 0))
        assertNull(NowPlaying.parse(null, null, 0))
    }

    @Test fun `heartbeat keeps the cover of the same track and a new track drops it`() {
        val first = NowPlaying.parse(payload(cover = "QUJD"), null, 0)
        assertEquals("QUJD", NowPlaying.parse(payload(position = 90.0), first, 5_000)!!.cover)
        assertNull(NowPlaying.parse(payload(title = "Save Your Tears", position = 0.0), first, 6_000)!!.cover)
    }

    @Test fun `progress advances locally only while playing and is clamped`() {
        val playing = NowPlaying.parse(payload(position = 100.0), null, 10_000)!!
        assertEquals(103.0, playing.positionAt(13_000))
        assertEquals(200.0, playing.positionAt(10_000 + 500_000))
        assertEquals(0.5f, playing.progressAt(10_000))
        val paused = NowPlaying.parse(payload(status = "paused", position = 100.0), null, 10_000)!!
        assertEquals(100.0, paused.positionAt(60_000))
    }

    @Test fun `repeat cycles off, list, track`() {
        assertEquals("list", NowPlaying.nextRepeat("none"))
        assertEquals("track", NowPlaying.nextRepeat("list"))
        assertEquals("none", NowPlaying.nextRepeat("track"))
        assertEquals("list", NowPlaying.nextRepeat(null))
    }

    @Test fun `time formatting`() {
        assertEquals("1:24", NowPlaying.formatTime(84.9))
        assertEquals("1:02:03", NowPlaying.formatTime(3723.0))
        assertEquals("--:--", NowPlaying.formatTime(null))
    }

    @Test fun `metric history keeps the last samples per series`() {
        var h = MetricHistory(capacity = 3)
        for (i in 1..5) h = h.push(mapOf("cpu" to i.toFloat(), "gpu" to null))
        assertEquals(listOf(3f, 4f, 5f), h["cpu"])
        assertEquals(emptyList(), h["gpu"])
    }
}
