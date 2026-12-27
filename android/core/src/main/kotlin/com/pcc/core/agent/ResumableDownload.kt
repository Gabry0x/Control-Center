package com.pcc.core.agent

import java.io.File
import java.io.FileOutputStream
import java.io.IOException
import java.io.InputStream

/**
 * One answer to "send me the file from byte N": [code] 206 = from N, 200 = from the start (range ignored).
 * [total] is the size of the whole file when the server says it.
 */
class DownloadResponse(val code: Int, val total: Long?, val body: InputStream) : AutoCloseable {
    override fun close() = body.close()
}

fun interface DownloadSource {
    @Throws(IOException::class)
    fun open(offset: Long): DownloadResponse
}

/**
 * Downloads a file into [target], surviving dropped connections: what already arrived stays in "<target>.part" and the
 * next attempt (or the next call) asks only for the rest. [sources] serve the same file and are tried in order: the next
 * one takes over after [triesPerSource] attempts in a row that brought nothing.
 */
fun downloadResumable(
    sources: List<DownloadSource>,
    target: File,
    expectedSize: Long?,
    onProgress: (Float) -> Unit = {},
    triesPerSource: Int = 2,
    pause: (Long) -> Unit = { Thread.sleep(it) },
): File {
    require(sources.isNotEmpty())
    if (expectedSize != null && target.length() == expectedSize) return target
    val part = File(target.path + ".part")
    var source = 0
    var empty = 0 // attempts in a row on this source that added nothing
    var failedSources = 0
    var attempts = 0
    while (true) {
        if (expectedSize != null && part.length() > expectedSize) part.delete()
        val before = part.length()
        try {
            if (expectedSize == null || before < expectedSize) fetch(sources[source], part, before, expectedSize, onProgress)
            target.delete()
            if (!part.renameTo(target)) throw IOException("Impossibile salvare il file scaricato")
            return target
        } catch (e: IOException) {
            val grown = part.length() > before
            if (grown) { empty = 0; failedSources = 0 } else empty++
            if (empty >= triesPerSource) {
                empty = 0
                source = (source + 1) % sources.size
                if (++failedSources >= sources.size) throw e
            }
            if (++attempts >= MAX_ATTEMPTS) throw e
            pause(if (grown) 500L else 1_500L)
        }
    }
}

private const val MAX_ATTEMPTS = 50

private fun fetch(source: DownloadSource, part: File, offset: Long, expectedSize: Long?, onProgress: (Float) -> Unit) {
    source.open(offset).use { res ->
        // 416: the piece on disk does not fit this file any more.
        if (res.code == 416) part.delete()
        if (res.code != 200 && res.code != 206) throw IOException("Download non riuscito (${res.code})")
        if (expectedSize != null && res.total != null && res.total != expectedSize) throw IOException("Il file sul server è diverso da quello atteso")
        val total = expectedSize ?: res.total
        var done = if (res.code == 206) offset else 0L
        FileOutputStream(part, res.code == 206).use { out ->
            val buf = ByteArray(64 * 1024)
            while (true) {
                val n = res.body.read(buf)
                if (n < 0) break
                out.write(buf, 0, n)
                done += n
                if (total != null && total > 0) onProgress((done.toFloat() / total).coerceIn(0f, 1f))
            }
        }
        if (total != null && done != total) throw IOException("Download incompleto")
    }
}
