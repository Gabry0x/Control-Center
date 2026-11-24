package com.pcc.core.ai

import com.pcc.core.model.ActionTypeDescriptor
import com.pcc.core.model.ParameterKind
import com.pcc.core.model.ParameterSpec
import com.pcc.core.model.RiskLevel
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put

/** Builds AI tool definitions (JSON Schema) from Action Engine descriptors. */
object ToolSchema {
    fun toolFor(d: ActionTypeDescriptor): ToolSpec {
        val base = d.description.ifBlank { d.title }
        val note = when {
            d.readOnly -> " [read-only]"
            d.risk == RiskLevel.CRITICAL -> " [critical: the user must confirm]"
            d.risk == RiskLevel.SENSITIVE -> " [the user may be asked to confirm]"
            else -> ""
        }
        return ToolSpec(d.aiToolName!!, base + note, schema(d.parameters))
    }

    fun schema(params: List<ParameterSpec>): JsonObject = buildJsonObject {
        put("type", "object")
        put("properties", JsonObject(params.associate { it.name to property(it) }))
        put("required", JsonArray(params.filter { it.required }.map { JsonPrimitive(it.name) }))
        put("additionalProperties", false)
    }

    private val actionItem = buildJsonObject {
        put("type", "object")
        put("properties", buildJsonObject {
            put("type", buildJsonObject { put("type", "string"); put("description", "Action type, e.g. application.launch") })
            put("name", buildJsonObject { put("type", "string") })
            put("icon", buildJsonObject { put("type", "string") })
            put("parameters", buildJsonObject { put("type", "object") })
        })
        put("required", JsonArray(listOf(JsonPrimitive("type"))))
    }

    private fun property(p: ParameterSpec): JsonObject = buildJsonObject {
        when (p.kind) {
            ParameterKind.INTEGER -> put("type", "integer")
            ParameterKind.NUMBER -> put("type", "number")
            ParameterKind.BOOLEAN -> put("type", "boolean")
            ParameterKind.ENUM -> { put("type", "string"); put("enum", JsonArray(p.enumValues.orEmpty().map { JsonPrimitive(it) })) }
            ParameterKind.STRING_LIST -> { put("type", "array"); put("items", buildJsonObject { put("type", "string") }) }
            ParameterKind.ACTION_LIST -> { put("type", "array"); put("items", actionItem) }
            ParameterKind.OBJECT -> put("type", "object")
            else -> put("type", "string")
        }
        p.description?.let { put("description", it) }
        p.min?.let { put("minimum", it) }
        p.max?.let { put("maximum", it) }
    }
}
