package com.pcc.core

import com.pcc.core.agent.DownloadResponse
import com.pcc.core.agent.DownloadSource
import com.pcc.core.agent.downloadResumable
import java.io.File
import java.io.IOException
import java.io.InputStream
import kotlin.io.path.createTempDirectory
import kotlin.test.AfterTest
import kotlin.test.Test
import kotlin.test.assertContentEquals
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertFalse

class ResumableDownloadTest {
    private val dir = createTempDirectory("dl").toFile()
    private val target = File(dir, "app.apk")
    private val data = ByteArray(300_000) { (it % 251).toByte() }

    @AfterTest
    fun clean() { dir.deleteRecursively() }

    /** Serves [data] from the asked offset, dropping the connection after [chunk] bytes. */
    private fun server(chunk: Int = data.size, ranges: Boolean = true, offsets: MutableList<Long> = mutableListOf()) = DownloadSource { offset ->
        offsets += offset
        val from = if (ranges) offset.toInt() else 0
        val end = minOf(data.size, from + chunk)
        val body = object : InputStream() {
            var at = from
            override fun read(): Int = throw UnsupportedOperationException()
            override fun read(b: ByteArray, off: Int, len: Int): Int {
                if (at >= end) { if (end < data.size) throw IOException("network error"); return -1 }
                val n = minOf(len, end - at)
                data.copyInto(b, off, at, at + n); at += n
                return n
            }
        }
        DownloadResponse(if (ranges && offset > 0) 206 else 200, data.size.toLong(), body)
    }

    private val broken = DownloadSource { throw IOException("unreachable") }

    private fun download(vararg sources: DownloadSource, size: Long? = data.size.toLong()) =
        downloadResumable(sources.toList(), target, size, pause = {})

    @Test
    fun resumesAfterEveryDrop() {
        val offsets = mutableListOf<Long>()
        assertContentEquals(data, download(server(chunk = 100_000, offsets = offsets)).readBytes())
        assertEquals(listOf(0L, 100_000L, 200_000L), offsets)
        assertFalse(File(dir, "app.apk.part").exists())
    }

    @Test
    fun usesTheSecondSourceWhenTheFirstIsUnreachable() {
        assertContentEquals(data, download(broken, server()).readBytes())
    }

    @Test
    fun keepsThePieceForTheNextTap() {
        var up = true
        val once = DownloadSource { if (up) { up = false; server(chunk = 100_000).open(it) } else throw IOException("off") }
        assertFailsWith<IOException> { download(once) }
        val offsets = mutableListOf<Long>()
        assertContentEquals(data, download(server(offsets = offsets)).readBytes())
        assertEquals(listOf(100_000L), offsets)
    }

    @Test
    fun startsOverWhenTheServerIgnoresTheRange() {
        File(dir, "app.apk.part").writeBytes(data.copyOf(50_000))
        assertContentEquals(data, download(server(ranges = false)).readBytes())
    }

    @Test
    fun rejectsAFileOfAnotherSize() {
        assertFailsWith<IOException> { download(server(), size = 10L) }
        assertFalse(target.exists())
    }
}
