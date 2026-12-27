package com.pcc.app.features.jarvis

import android.annotation.SuppressLint
import android.media.AudioFormat
import android.media.AudioRecord
import android.media.MediaRecorder
import android.media.audiofx.AcousticEchoCanceler
import android.os.ParcelFileDescriptor
import java.io.IOException

/**
 * The microphone read by the app and handed to the speech recognizer through a pipe (Android 13+). With its own audio
 * source the recognizer keeps one long session and plays no start/stop sound, instead of being restarted ("ta-tan,
 * tu-tun") after every silence. The phone's echo canceller, where there is one, takes Aurora's voice out of it.
 */
class SilentMic private constructor(private val record: AudioRecord, private val pipe: Array<ParcelFileDescriptor>) {
    /** The end of the pipe the recognizer reads. */
    val source: ParcelFileDescriptor get() = pipe[0]
    @Volatile private var open = true

    private fun start() {
        val canceller = runCatching { if (AcousticEchoCanceler.isAvailable()) AcousticEchoCanceler.create(record.audioSessionId)?.also { it.enabled = true } else null }.getOrNull()
        Thread({
            val buffer = ByteArray(CHUNK)
            try {
                ParcelFileDescriptor.AutoCloseOutputStream(pipe[1]).use { out ->
                    while (open) {
                        val read = record.read(buffer, 0, buffer.size)
                        if (read < 0) break
                        out.write(buffer, 0, read)
                    }
                }
            } catch (_: IOException) { // the reading end was closed: the session is over
            } finally {
                runCatching { canceller?.release() }
                runCatching { record.stop() }
                record.release()
            }
        }, "aurora-mic").start()
    }

    fun close() {
        open = false
        runCatching { pipe[0].close() }
    }

    companion object {
        const val RATE = 16_000
        private const val CHUNK = 3_200 // 100 ms

        /** Null when the microphone can't be opened (no permission, taken by a call…). */
        @SuppressLint("MissingPermission") // checked by the caller (VoiceInput.hasPermission)
        fun open(): SilentMic? {
            var record: AudioRecord? = null
            return try {
                val min = AudioRecord.getMinBufferSize(RATE, AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT)
                record = AudioRecord(MediaRecorder.AudioSource.VOICE_RECOGNITION, RATE, AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT, maxOf(min, CHUNK * 4))
                check(record.state == AudioRecord.STATE_INITIALIZED)
                record.startRecording()
                check(record.recordingState == AudioRecord.RECORDSTATE_RECORDING)
                SilentMic(record, ParcelFileDescriptor.createPipe()).also { it.start() }
            } catch (e: Exception) {
                record?.release()
                null
            }
        }
    }
}
