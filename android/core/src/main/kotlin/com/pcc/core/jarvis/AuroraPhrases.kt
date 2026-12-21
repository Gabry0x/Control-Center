package com.pcc.core.jarvis

import kotlinx.serialization.Serializable

/**
 * One of the user's own phrases for Aurora ("buonanotte Aurora" → spegni il PC). They live on the PC, which recognises
 * them with no AI; the phone keeps the phrases only to wake Aurora when one is said with her name.
 */
@Serializable
data class AuroraPhrase(
    val id: String,
    val phrases: List<String> = emptyList(),
    val action: String = AuroraPhraseActions.SAY,
    val target: String? = null,
    val reply: String? = null,
    val delaySeconds: Int = AuroraPhraseActions.DEFAULT_DELAY,
)

@Serializable
data class AuroraPhraseList(
    val phrases: List<AuroraPhrase> = emptyList(),
    val updatedAt: String? = null,
    val actions: List<String> = emptyList(),
    val minDelay: Int = 10,
    val maxDelay: Int = 600,
)

@Serializable
data class AuroraPhraseUpdate(val phrases: List<AuroraPhrase>)

object AuroraPhraseActions {
    const val SAY = "say"; const val SHUTDOWN = "shutdown"; const val RESTART = "restart"; const val SLEEP = "sleep"
    const val LOCK = "lock"; const val MACRO = "macro"; const val OPEN_URL = "open_url"
    const val DEFAULT_DELAY = 30

    /** What the app offers, in this order, with the words the user reads. */
    val all: List<Pair<String, String>> = listOf(
        SHUTDOWN to "Spegni il PC", RESTART to "Riavvia il PC", SLEEP to "Sospendi il PC", LOCK to "Blocca il PC",
        MACRO to "Esegui una macro", OPEN_URL to "Apri un sito", SAY to "Rispondi soltanto",
    )

    fun label(action: String) = all.firstOrNull { it.first == action }?.second ?: action

    /** One line for the list: «buonanotte» → Spegni il PC (tra 30 s). */
    fun summary(p: AuroraPhrase): String = when (p.action) {
        SHUTDOWN, RESTART -> "${label(p.action)} tra ${p.delaySeconds} s"
        MACRO -> "Macro «${p.target.orEmpty()}»"
        OPEN_URL -> "Apre ${p.target.orEmpty().removePrefix("https://").removePrefix("http://").removePrefix("www.").substringBefore('/')}"
        else -> "Risponde «${p.reply.orEmpty()}»"
    }

    /** The problem with an entry before it is sent (the PC checks it again), or null. */
    fun problem(p: AuroraPhrase, others: List<AuroraPhrase>): String? {
        val keys = p.phrases.map(WakePhrase::key)
        return when {
            keys.isEmpty() || keys.any { it.isEmpty() } -> "Scrivi la frase (oltre al nome Aurora)"
            p.phrases.any { it.length > 80 } -> "Frase troppo lunga (al massimo 80 caratteri)"
            others.any { o -> o.id != p.id && o.phrases.any { WakePhrase.key(it) in keys } } -> "Questa frase c'è già"
            p.action == SAY && p.reply.isNullOrBlank() -> "Scrivi cosa deve rispondere"
            p.action == MACRO && p.target.isNullOrBlank() -> "Scegli la macro"
            p.action == OPEN_URL && !(p.target.orEmpty().startsWith("https://") || p.target.orEmpty().startsWith("http://")) -> "L'indirizzo deve iniziare con https://"
            (p.reply?.length ?: 0) > 300 -> "Risposta troppo lunga"
            else -> null
        }
    }
}
