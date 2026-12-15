package com.pcc.app.features.jarvis

/**
 * Microsoft neural voices for Aurora, read on the PC by edge-tts (free online voices of the Edge browser, no key) and
 * played on the phone. [rate] and [pitch] give the voice its character.
 */
data class CloudPreset(val id: String, val label: String, val voice: String, val rate: String = "+0%", val pitch: String = "+0Hz") {
    companion object {
        /** "Elsa più decisa": the voice Gabry picked by ear (Elsa a bit faster and lower). */
        val ELSA_DECISA = CloudPreset("elsa-decisa", "Elsa più decisa", "it-IT-ElsaNeural", rate = "+8%", pitch = "-4Hz")
        val ALL = listOf(
            ELSA_DECISA,
            CloudPreset("elsa", "Elsa", "it-IT-ElsaNeural"),
            CloudPreset("isabella", "Isabella", "it-IT-IsabellaNeural"),
            CloudPreset("ava", "Ava (multilingue)", "en-US-AvaMultilingualNeural"),
        )

        fun byId(id: String?) = ALL.firstOrNull { it.id == id }
    }
}

/** Gemini's female prebuilt voices (Google AI Studio TTS), with Google's own one-word description. */
object GeminiVoices {
    const val DEFAULT = "Kore"
    val FEMALE = listOf(
        "Kore" to "decisa", "Zephyr" to "luminosa", "Leda" to "giovanile", "Aoede" to "leggera", "Callirrhoe" to "rilassata",
        "Autonoe" to "brillante", "Despina" to "morbida", "Erinome" to "chiara", "Laomedeia" to "vivace", "Achernar" to "delicata",
        "Gacrux" to "matura", "Pulcherrima" to "diretta", "Vindemiatrix" to "gentile", "Sulafat" to "calda",
    )
}

/** Audio of one sentence from the PC: [ext] mp3 or wav, [provider] gemini or edge. */
class CloudAudio(val bytes: ByteArray, val ext: String, val provider: String)
