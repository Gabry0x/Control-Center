package com.pcc.core.macros

import com.pcc.core.model.ActionJson
import com.pcc.core.model.Macro
import kotlinx.serialization.builtins.ListSerializer
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonElement

/** Sends the macro list to a PC. Returns false when the PC's agent is too old to keep macros. */
fun interface MacroUploader {
    suspend fun uploadMacros(macros: List<Macro>): Boolean
}

/**
 * Keeps the PC's copy of the macros up to date, so Aurora, the command center and workspaces on the PC can run them.
 * Macros are still made and edited only in the app; the full list is sent at each connection and a few seconds after
 * it changes, only when it differs from the last list this app sent to that PC. With more than one phone or tablet the
 * last one that sends wins. An older agent (no /macros endpoint) is remembered and not asked again until the next
 * connection.
 */
class MacroSync(private val log: (String) -> Unit = {}) {
    private val sent = mutableMapOf<String, String>()
    private val unsupported = mutableSetOf<String>()

    /** Called at each (re)connection: an updated agent may now support macros, and its copy may have been deleted. */
    fun onConnected(pcId: String) {
        unsupported.remove(pcId)
        sent.remove(pcId)
    }

    /** Sends [macros] to [pcId] when needed. Returns true when the PC now holds exactly this list. */
    suspend fun sync(pcId: String, macros: List<Macro>, uploader: MacroUploader): Boolean {
        if (pcId in unsupported) return false
        val print = fingerprint(macros)
        if (sent[pcId] == print) return true
        val ok = runCatching { uploader.uploadMacros(macros) }
            .onFailure { log("Cannot copy the macros to the PC: ${it.message}") }
            .getOrNull() ?: return false
        if (!ok) {
            unsupported += pcId
            log("The PC agent is too old to run macros: update it")
            return false
        }
        sent[pcId] = print
        log("${macros.size} macro(s) copied to the PC")
        return true
    }

    companion object {
        fun payload(macros: List<Macro>): JsonObject =
            JsonObject(mapOf("macros" to ActionJson.json.encodeToJsonElement(ListSerializer(Macro.serializer()), macros)))

        fun fingerprint(macros: List<Macro>): String = (payload(macros) as JsonElement).toString().hashCode().toString(16) + ":" + macros.size
    }
}
