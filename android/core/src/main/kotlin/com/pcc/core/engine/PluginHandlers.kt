package com.pcc.core.engine

import com.pcc.core.agent.AgentClient
import com.pcc.core.model.ActionResult
import com.pcc.core.model.ActionTypeDescriptor
import com.pcc.core.model.Executor
import com.pcc.core.model.ParameterKind
import com.pcc.core.model.ParameterSpec
import com.pcc.core.model.RiskLevel
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put

/** Plugin management exposed as actions (so the AI and buttons can use them under the same rules). */
class PluginHandlers(private val client: () -> AgentClient?) {
    fun all(): List<LocalActionHandler> = listOf(list(), setEnabled())

    private fun list() = object : LocalActionHandler {
        override val descriptor = ActionTypeDescriptor("plugins.list", "List modules", "Lists installed modules with status, version and permissions.", "plugin",
            "app.local", readOnly = true, aiToolName = "get_available_plugins", executor = Executor.CLIENT)
        override suspend fun execute(ctx: LocalContext): ActionResult {
            val c = client() ?: return ActionResult.fail("No PC paired")
            val plugins = c.plugins()
            return ActionResult.ok("${plugins.size} modules", JsonArray(plugins.map { p ->
                buildJsonObject {
                    put("id", p.manifest.id); put("name", p.manifest.name); put("version", p.manifest.version); put("status", p.status)
                    put("description", p.manifest.description); put("pendingPermissions", JsonArray(p.pendingPermissions.map { kotlinx.serialization.json.JsonPrimitive(it) }))
                }
            }))
        }
    }

    private fun setEnabled() = object : LocalActionHandler {
        override val descriptor = ActionTypeDescriptor("plugins.set_enabled", "Enable/disable module", "Enables or disables an installed module. Granting permissions is only possible from the Plugins screen.",
            "plugin", "app.local", RiskLevel.SENSITIVE, aiToolName = "set_plugin_enabled", executor = Executor.CLIENT,
            parameters = listOf(ParameterSpec("plugin", ParameterKind.STRING, true, "Plugin id"), ParameterSpec("enabled", ParameterKind.BOOLEAN, true)))
        override suspend fun execute(ctx: LocalContext): ActionResult {
            val c = client() ?: return ActionResult.fail("No PC paired")
            val p = c.setPluginEnabled(ctx.action.parameters.str("plugin")!!, ctx.action.parameters.bool("enabled")!!)
            return ActionResult.ok("${p.manifest.name}: ${p.status}")
        }
    }
}
