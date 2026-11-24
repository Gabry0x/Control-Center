package com.pcc.core.engine

import com.pcc.core.model.ActionTypeDescriptor
import com.pcc.core.model.ParameterKind
import com.pcc.core.model.ParameterSpec
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.doubleOrNull
import java.net.URI

/** Same rules as the agent's ParameterValidator, so editors and the AI get immediate feedback. */
object ParameterValidator {
    fun validate(d: ActionTypeDescriptor, parameters: JsonObject): Pair<JsonObject, List<String>> {
        val errors = mutableListOf<String>()
        val known = d.parameters.associateBy { it.name }
        parameters.keys.filter { it !in known }.forEach { errors += "Unknown parameter '$it'" }
        val out = parameters.toMutableMap()
        for (spec in d.parameters) {
            val v = parameters[spec.name]
            if (v == null || v is kotlinx.serialization.json.JsonNull) {
                when {
                    spec.defaultValue != null -> out[spec.name] = spec.defaultValue
                    spec.required -> errors += "Missing required parameter '${spec.name}'"
                }
                continue
            }
            check(spec, v)?.let { errors += it }
        }
        return JsonObject(out) to errors
    }

    private fun check(s: ParameterSpec, v: JsonElement): String? {
        val n = s.name
        val str = (v as? JsonPrimitive)?.takeIf { it.isString }?.content
        return when (s.kind) {
            ParameterKind.STRING, ParameterKind.PATH -> when {
                str == null -> "'$n' must be a string"
                s.required && str.isBlank() -> "'$n' must not be empty"
                s.maxLength != null && str.length > s.maxLength -> "'$n' exceeds ${s.maxLength} characters"
                else -> null
            }
            ParameterKind.URL -> {
                val uri = str?.let { runCatching { URI(it) }.getOrNull() }
                if (uri == null || uri.scheme !in setOf("http", "https") || uri.host.isNullOrBlank()) "'$n' must be an absolute http(s) URL" else null
            }
            ParameterKind.ENUM -> when {
                str == null -> "'$n' must be a string"
                s.enumValues != null && str !in s.enumValues -> "'$n' must be one of: ${s.enumValues.joinToString()}"
                else -> null
            }
            ParameterKind.BOOLEAN -> if ((v as? JsonPrimitive)?.takeIf { !it.isString }?.booleanOrNull == null) "'$n' must be a boolean" else null
            ParameterKind.INTEGER, ParameterKind.NUMBER -> {
                val d = (v as? JsonPrimitive)?.takeIf { !it.isString }?.doubleOrNull
                when {
                    d == null -> "'$n' must be a number"
                    s.kind == ParameterKind.INTEGER && d % 1.0 != 0.0 -> "'$n' must be an integer"
                    s.min != null && d < s.min -> "'$n' must be >= ${fmt(s.min)}"
                    s.max != null && d > s.max -> "'$n' must be <= ${fmt(s.max)}"
                    else -> null
                }
            }
            ParameterKind.ACTION_LIST -> when {
                v !is JsonArray -> "'$n' must be a list of actions"
                s.required && v.isEmpty() -> "'$n' must contain at least one action"
                v.any { (it as? JsonObject)?.get("type") !is JsonPrimitive } -> "'$n' items must be action definitions"
                else -> null
            }
            ParameterKind.STRING_LIST -> if (v !is JsonArray || v.any { (it as? JsonPrimitive)?.isString != true }) "'$n' must be a list of strings" else null
            ParameterKind.OBJECT -> if (v !is JsonObject) "'$n' must be an object" else null
        }
    }

    private fun fmt(d: Double) = if (d % 1.0 == 0.0) d.toLong().toString() else d.toString()
}
