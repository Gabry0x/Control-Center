package com.pcc.core.model

import java.util.UUID

object Ids {
    /** "Gaming Setup" -> "gaming_setup_3f2a" (readable and unique). */
    fun from(name: String, existing: Collection<String> = emptyList()): String {
        val base = name.lowercase().map { if (it.isLetterOrDigit()) it else '_' }.joinToString("")
            .trim('_').replace(Regex("_+"), "_").take(40).ifEmpty { "item" }
        if (base !in existing) return base
        while (true) {
            val candidate = base + "_" + UUID.randomUUID().toString().take(4)
            if (candidate !in existing) return candidate
        }
    }

    fun random(prefix: String) = prefix + "_" + UUID.randomUUID().toString().replace("-", "").take(10)
}
