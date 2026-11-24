package com.pcc.core.model

import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable

/** Persistent, user-built control environment (shared/Contracts/workspace.schema.json). */
@Serializable
data class Workspace(
    val schemaVersion: Int = SCHEMA_VERSION,
    val categories: List<Category> = emptyList(),
    val sections: List<Section> = emptyList(),
    val macros: List<Macro> = emptyList(),
) {
    fun section(id: String): Section? = sections.firstOrNull { it.id == id }

    companion object { const val SCHEMA_VERSION = 1 }
}

@Serializable
data class Category(val id: String, val name: String, val order: Int = 0)

@Serializable
data class Section(
    val id: String,
    val name: String,
    val icon: String = "dashboard",
    val color: String = "#5B8DEF",
    val categoryId: String? = null,
    val hidden: Boolean = false,
    val columns: Int = 4,
    val buttons: List<DashboardButton> = emptyList(),
)

@Serializable
data class ButtonSize(val width: Int = 1, val height: Int = 1) {
    init {
        require(width in 1..4) { "width must be 1..4" }
        require(height in 1..3) { "height must be 1..3" }
    }
}

@Serializable
enum class Feedback {
    @SerialName("ripple") RIPPLE,
    @SerialName("pulse") PULSE,
    @SerialName("vibrate") VIBRATE,
    @SerialName("toast") TOAST,
    @SerialName("none") NONE,
}

@Serializable
data class DashboardButton(
    val id: String,
    val name: String,
    val action: ActionDefinition,
    val icon: String = "bolt",
    val color: String = "#5B8DEF",
    val description: String? = null,
    val size: ButtonSize = ButtonSize(),
    val feedback: Feedback = Feedback.RIPPLE,
)

@Serializable
data class Macro(val id: String, val name: String, val steps: List<ActionDefinition>, val icon: String = "playlist_play")
