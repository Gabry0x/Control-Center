package com.pcc.core.security

import com.pcc.core.model.ActionSource
import com.pcc.core.model.ActionTypeDescriptor
import com.pcc.core.model.RiskLevel
import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable

@Serializable
enum class AiMode {
    /** The assistant cannot run any tool. */
    @SerialName("disabled") DISABLED,
    /** Analyze & suggest: only read-only tools (status, processes, lists). */
    @SerialName("analyzeOnly") ANALYZE_ONLY,
    /** Every action that changes something asks the user first. */
    @SerialName("assisted") ASSISTED,
    /** Safe actions run directly; sensitive and critical ones still ask. */
    @SerialName("autonomous") AUTONOMOUS,
}

@Serializable
data class AiPolicy(
    val mode: AiMode = AiMode.ASSISTED,
    /** Categories the AI may use; empty = all. */
    val allowedCategories: Set<String> = emptySet(),
    val blockedActionTypes: Set<String> = emptySet(),
) {
    /** null = allowed, otherwise the reason. Only applies to [ActionSource.AI]. */
    fun check(d: ActionTypeDescriptor, source: ActionSource): String? {
        if (source != ActionSource.AI) return null
        return when {
            mode == AiMode.DISABLED -> "The assistant is not allowed to run actions"
            d.aiToolName == null -> "'${d.type}' is not available to the assistant"
            mode == AiMode.ANALYZE_ONLY && !d.readOnly -> "Analyze-only mode: the assistant can only read data and suggest actions"
            allowedCategories.isNotEmpty() && d.category !in allowedCategories -> "The assistant is not allowed to use '${d.category}' actions"
            d.type in blockedActionTypes -> "The assistant is not allowed to run '${d.type}'"
            else -> null
        }
    }

    fun requiresConfirmation(risk: RiskLevel, source: ActionSource, d: ActionTypeDescriptor?): Boolean = when {
        risk == RiskLevel.CRITICAL -> true
        source == ActionSource.AI && mode == AiMode.ASSISTED -> d?.readOnly != true
        source == ActionSource.AI || source == ActionSource.AUTOMATION -> risk >= RiskLevel.SENSITIVE
        else -> false
    }
}
