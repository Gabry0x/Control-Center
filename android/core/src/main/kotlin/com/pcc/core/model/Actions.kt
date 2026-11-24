package com.pcc.core.model

import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put

/** Small builders for common action definitions. They only produce data — execution is the engine's job. */
object Actions {
    fun of(type: String, name: String? = null, vararg params: Pair<String, Any?>) =
        ActionDefinition(id = Ids.from(name ?: type), type = type, name = name, parameters = jsonObjectOf(*params))

    fun launch(app: String, name: String = app) = of("application.launch", name, "application" to app)
    fun close(app: String) = of("application.close", "Close $app", "application" to app)
    fun web(url: String, name: String = url) = of("web.open", name, "url" to url)
    fun sequence(name: String, steps: List<ActionDefinition>, delayMs: Int = 0) =
        ActionDefinition(id = Ids.from(name), type = "action.sequence", name = name, parameters = buildJsonObject {
            put("steps", JsonArray(steps.map { ActionJson.toJson(it) }))
            if (delayMs > 0) put("delayMs", delayMs)
        })
}

fun jsonObjectOf(vararg params: Pair<String, Any?>): JsonObject = JsonObject(params.filter { it.second != null }.associate { (k, v) -> k to toJsonElement(v) })

fun toJsonElement(v: Any?): JsonElement = when (v) {
    null -> kotlinx.serialization.json.JsonNull
    is JsonElement -> v
    is String -> JsonPrimitive(v)
    is Number -> JsonPrimitive(v)
    is Boolean -> JsonPrimitive(v)
    is List<*> -> JsonArray(v.map { toJsonElement(it) })
    is Map<*, *> -> JsonObject(v.entries.associate { it.key.toString() to toJsonElement(it.value) })
    is ActionDefinition -> ActionJson.toJson(v)
    else -> JsonPrimitive(v.toString())
}

object ActionJson {
    val json = kotlinx.serialization.json.Json {
        ignoreUnknownKeys = true
        encodeDefaults = true
        explicitNulls = false
        prettyPrint = false
    }
    val pretty = kotlinx.serialization.json.Json(json) { prettyPrint = true }

    fun toJson(a: ActionDefinition): JsonObject = json.encodeToJsonElement(ActionDefinition.serializer(), a) as JsonObject
    fun fromJson(e: JsonElement): ActionDefinition = json.decodeFromJsonElement(ActionDefinition.serializer(), e)
}
