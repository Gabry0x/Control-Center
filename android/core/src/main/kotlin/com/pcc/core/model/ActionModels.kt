package com.pcc.core.model

import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject

/** UI-independent action definition (shared/Contracts/action-definition.schema.json). */
@Serializable
data class ActionDefinition(
    val id: String = "",
    val type: String,
    val name: String? = null,
    val icon: String? = null,
    val parameters: JsonObject = JsonObject(emptyMap()),
)

@Serializable
enum class RiskLevel {
    @SerialName("safe") SAFE,
    @SerialName("sensitive") SENSITIVE,
    @SerialName("critical") CRITICAL,
}

@Serializable
enum class ActionSource {
    @SerialName("user") USER,
    @SerialName("ai") AI,
    @SerialName("macro") MACRO,
    @SerialName("automation") AUTOMATION,
    @SerialName("plugin") PLUGIN,
}

@Serializable
enum class ParameterKind {
    @SerialName("string") STRING,
    @SerialName("integer") INTEGER,
    @SerialName("number") NUMBER,
    @SerialName("boolean") BOOLEAN,
    @SerialName("enum") ENUM,
    @SerialName("url") URL,
    @SerialName("path") PATH,
    @SerialName("actionList") ACTION_LIST,
    @SerialName("object") OBJECT,
    @SerialName("stringList") STRING_LIST,
}

@Serializable
data class ParameterSpec(
    val name: String,
    val kind: ParameterKind,
    val required: Boolean = false,
    val description: String? = null,
    val min: Double? = null,
    val max: Double? = null,
    val maxLength: Int? = null,
    val enumValues: List<String>? = null,
    @SerialName("default") val defaultValue: JsonElement? = null,
)

/** Where an action runs: on the Windows agent or locally in the app (dashboard edits, macros, AI prompts). */
@Serializable
enum class Executor {
    @SerialName("agent") AGENT,
    @SerialName("client") CLIENT,
}

@Serializable
data class ActionTypeDescriptor(
    val type: String,
    val title: String,
    val description: String = "",
    val category: String,
    val pluginId: String = "",
    val risk: RiskLevel = RiskLevel.SAFE,
    val readOnly: Boolean = false,
    val requiredPermissions: List<String> = emptyList(),
    val aiToolName: String? = null,
    val executor: Executor = Executor.AGENT,
    val parameters: List<ParameterSpec> = emptyList(),
)

@Serializable
enum class ActionStatus {
    @SerialName("succeeded") SUCCEEDED,
    @SerialName("failed") FAILED,
    @SerialName("confirmationRequired") CONFIRMATION_REQUIRED,
    @SerialName("denied") DENIED,
    @SerialName("invalid") INVALID,
}

@Serializable
data class ActionResult(
    val status: ActionStatus,
    val message: String = "",
    val data: JsonElement? = null,
    val confirmationToken: String? = null,
    val risk: RiskLevel? = null,
    val errors: List<String> = emptyList(),
    val steps: List<ActionResult>? = null,
) {
    val isSuccess: Boolean get() = status == ActionStatus.SUCCEEDED

    companion object {
        fun ok(message: String = "", data: JsonElement? = null) = ActionResult(ActionStatus.SUCCEEDED, message, data)
        fun fail(message: String) = ActionResult(ActionStatus.FAILED, message)
        fun denied(message: String) = ActionResult(ActionStatus.DENIED, message)
        fun invalid(errors: List<String>) = ActionResult(ActionStatus.INVALID, "Invalid action: " + errors.joinToString("; "), errors = errors)
    }
}
