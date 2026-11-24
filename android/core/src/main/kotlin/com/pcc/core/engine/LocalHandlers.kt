package com.pcc.core.engine

import com.pcc.core.model.ActionDefinition
import com.pcc.core.model.ActionJson
import com.pcc.core.model.ActionResult
import com.pcc.core.model.ActionStatus
import com.pcc.core.model.ActionTypeDescriptor
import com.pcc.core.model.ButtonSize
import com.pcc.core.model.DashboardButton
import com.pcc.core.model.Executor
import com.pcc.core.model.Ids
import com.pcc.core.model.Macro
import com.pcc.core.model.ParameterKind
import com.pcc.core.model.ParameterSpec
import com.pcc.core.model.RiskLevel
import com.pcc.core.workspace.WorkspaceRepository
import kotlinx.coroutines.async
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.intOrNull
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.put

/** Runs a natural-language prompt through the assistant (used by the "AI action" button type). */
fun interface AiPromptRunner {
    suspend fun run(prompt: String): ActionResult
}

internal fun JsonObject.str(name: String): String? = (this[name] as? JsonPrimitive)?.contentOrNull
internal fun JsonObject.int(name: String): Int? = (this[name] as? JsonPrimitive)?.intOrNull
internal fun JsonObject.bool(name: String): Boolean? = (this[name] as? JsonPrimitive)?.takeIf { !it.isString }?.booleanOrNull
internal fun JsonObject.actions(name: String): List<ActionDefinition> = (this[name] as? JsonArray)?.map { ActionJson.fromJson(it) }.orEmpty()

private fun descriptor(
    type: String, title: String, description: String, category: String, risk: RiskLevel = RiskLevel.SAFE,
    readOnly: Boolean = false, aiToolName: String? = null, vararg parameters: ParameterSpec,
) = ActionTypeDescriptor(type, title, description, category, "app.local", risk, readOnly, emptyList(), aiToolName, Executor.CLIENT, parameters.toList())

private fun p(name: String, kind: ParameterKind, required: Boolean = false, description: String? = null, min: Double? = null, max: Double? = null, maxLength: Int? = null, default: Any? = null, enumValues: List<String>? = null) =
    ParameterSpec(name, kind, required, description, min, max, maxLength, enumValues, default?.let { com.pcc.core.model.toJsonElement(it) })

private class Handler(
    override val descriptor: ActionTypeDescriptor,
    private val riskFn: ((ActionDefinition, ActionEngine) -> RiskLevel)? = null,
    private val validateFn: ((ActionDefinition) -> List<String>)? = null,
    private val previewFn: ((ActionDefinition) -> String?)? = null,
    private val run: suspend (LocalContext) -> ActionResult,
) : LocalActionHandler {
    override fun risk(action: ActionDefinition, engine: ActionEngine) = riskFn?.invoke(action, engine) ?: descriptor.risk
    override fun validate(action: ActionDefinition) = validateFn?.invoke(action).orEmpty()
    override fun preview(action: ActionDefinition) = previewFn?.invoke(action)
    override suspend fun execute(ctx: LocalContext) = run(ctx)
}

/**
 * Client-side action types. They follow the same descriptor model as agent modules, so they appear in the
 * button builder and the AI tool list automatically.
 */
class LocalHandlers(private val repo: WorkspaceRepository, private val engineRef: () -> ActionEngine, var aiRunner: AiPromptRunner? = null) {

    fun all(): List<LocalActionHandler> = listOf(sequence(), delay(), runMacro(), createMacro(), listDashboard(), createSection(), createButton(),
        createDashboard(), updateSection(), deleteSection(), deleteButton(), aiPrompt())

    private fun maxRisk(steps: List<ActionDefinition>, engine: ActionEngine, base: RiskLevel = RiskLevel.SAFE) =
        steps.map { engine.risk(it) }.plus(base).maxOrNull() ?: base

    /** Checks that every action an AI or user wants to save is a real, available action with valid parameters. */
    fun validateStoredAction(action: ActionDefinition, path: String = action.name ?: action.type): List<String> {
        val engine = engineRef()
        val d = engine.descriptor(action.type) ?: return listOf("$path: action type '${action.type}' is not available")
        val (_, errors) = ParameterValidator.validate(d, action.parameters)
        val nested = if (action.type in setOf("action.sequence")) action.parameters.actions("steps").flatMap { validateStoredAction(it, "$path > ${it.name ?: it.type}") } else emptyList()
        return errors.map { "$path: $it" } + nested
    }

    private fun sequence() = Handler(
        descriptor("action.sequence", "Sequence of actions", "Runs several actions in order, e.g. launch Discord, Steam and Spotify together.", "macro",
            aiToolName = "execute_macro",
            parameters = arrayOf(
                p("steps", ParameterKind.ACTION_LIST, true, "Actions to run"),
                p("delayMs", ParameterKind.INTEGER, min = 0.0, max = 30000.0, default = 0),
                p("stopOnError", ParameterKind.BOOLEAN, default = true),
                p("parallel", ParameterKind.BOOLEAN, default = false),
            )),
        riskFn = { a, e -> maxRisk(a.parameters.actions("steps"), e) },
        validateFn = { a -> if (a.parameters.actions("steps").size > 50) listOf("A sequence may contain at most 50 steps") else emptyList() },
    ) { ctx ->
        val steps = ctx.action.parameters.actions("steps")
        val delayMs = ctx.action.parameters.int("delayMs") ?: 0
        val stop = ctx.action.parameters.bool("stopOnError") ?: true
        val results = if (ctx.action.parameters.bool("parallel") == true) {
            coroutineScope { steps.map { async { ctx.nested(it) } }.map { it.await() } }
        } else buildList {
            for ((i, s) in steps.withIndex()) {
                if (i > 0 && delayMs > 0) delay(delayMs.toLong())
                val r = ctx.nested(s)
                add(r)
                if (!r.isSuccess && stop) break
            }
        }
        val ok = results.count { it.isSuccess }
        ActionResult(if (ok == steps.size) ActionStatus.SUCCEEDED else ActionStatus.FAILED,
            if (ok == steps.size) "$ok step(s) completed" else "$ok/${steps.size} step(s) completed", steps = results)
    }

    private fun delay() = Handler(descriptor("action.delay", "Wait", "Pauses a sequence.", "macro",
        parameters = arrayOf(p("ms", ParameterKind.INTEGER, true, min = 0.0, max = 60000.0)))) { ctx ->
        delay((ctx.action.parameters.int("ms") ?: 0).toLong()); ActionResult.ok("Waited")
    }

    private fun runMacro() = Handler(
        descriptor("macro.run", "Run macro", "Runs a saved macro by name or id.", "macro", aiToolName = "run_macro",
            parameters = arrayOf(p("macro", ParameterKind.STRING, true, "Macro name or id", maxLength = 80))),
        riskFn = { a, e -> repo.findMacro(a.parameters.str("macro") ?: "")?.let { maxRisk(it.steps, e) } ?: RiskLevel.SAFE },
    ) { ctx ->
        val macro = repo.findMacro(ctx.action.parameters.str("macro")!!) ?: return@Handler ActionResult.fail("Macro '${ctx.action.parameters.str("macro")}' not found")
        val seq = ActionDefinition(type = "action.sequence", name = macro.name, parameters = buildJsonObject { put("steps", JsonArray(macro.steps.map(ActionJson::toJson))) })
        ctx.nested(seq)
    }

    private fun createMacro() = Handler(
        descriptor("macro.create", "Create macro", "Saves a reusable macro made of existing actions, e.g. apply the Gaming audio profile and launch Valorant.", "dashboard",
            RiskLevel.SENSITIVE, aiToolName = "create_macro",
            parameters = arrayOf(p("name", ParameterKind.STRING, true, maxLength = 40), p("steps", ParameterKind.ACTION_LIST, true))),
        validateFn = { a -> a.parameters.actions("steps").flatMap { validateStoredAction(it) } },
        previewFn = { a -> "Macro \"${a.parameters.str("name")}\":\n" + a.parameters.actions("steps").joinToString("\n") { " • " + describe(it) } },
    ) { ctx ->
        val m = repo.upsertMacro(Macro("", ctx.action.parameters.str("name")!!, ctx.action.parameters.actions("steps")))
        ActionResult.ok("Macro '${m.name}' saved", buildJsonObject { put("id", m.id) })
    }

    private fun listDashboard() = Handler(descriptor("dashboard.list", "List dashboard", "Lists sections, their buttons and saved macros.", "dashboard",
        readOnly = true, aiToolName = "list_dashboard")) {
        val ws = repo.current
        ActionResult.ok("${ws.sections.size} sections", buildJsonObject {
            put("sections", buildJsonArray {
                ws.sections.forEach { s ->
                    add(buildJsonObject {
                        put("id", s.id); put("name", s.name); put("hidden", s.hidden)
                        put("buttons", buildJsonArray { s.buttons.forEach { b -> add(buildJsonObject { put("id", b.id); put("name", b.name); put("action", b.action.type) }) } })
                    })
                }
            })
            put("macros", buildJsonArray { ws.macros.forEach { add(JsonPrimitive(it.name)) } })
        })
    }

    private fun createSection() = Handler(
        descriptor("dashboard.create_section", "Create section", "Creates a new dashboard section.", "dashboard", RiskLevel.SENSITIVE, aiToolName = "create_dashboard_section",
            parameters = arrayOf(
                p("name", ParameterKind.STRING, true, maxLength = 40), p("icon", ParameterKind.STRING, default = "dashboard", maxLength = 40),
                p("color", ParameterKind.STRING, default = "#5B8DEF", description = "#RRGGBB"),
            )),
        previewFn = { a -> "New section \"${a.parameters.str("name")}\"" },
    ) { ctx ->
        val s = repo.createSection(ctx.action.parameters.str("name")!!, ctx.action.parameters.str("icon")!!, ctx.action.parameters.str("color")!!)
        ActionResult.ok("Section '${s.name}' created", buildJsonObject { put("id", s.id) })
    }

    private fun buttonFrom(action: ActionDefinition, color: String) = DashboardButton(
        id = Ids.random("btn"), name = action.name ?: action.type, action = action.copy(id = Ids.from(action.name ?: action.type)),
        icon = action.icon ?: "bolt", color = color,
    )

    private fun createButton() = Handler(
        descriptor("dashboard.create_button", "Create button", "Adds a button to a section. The action must be one of the available action types.", "dashboard",
            RiskLevel.SENSITIVE, aiToolName = "create_dashboard_button",
            parameters = arrayOf(
                p("section", ParameterKind.STRING, true, "Section id or name"),
                p("name", ParameterKind.STRING, true, maxLength = 40),
                p("icon", ParameterKind.STRING, default = "bolt", maxLength = 40),
                p("color", ParameterKind.STRING, description = "#RRGGBB; defaults to the section color"),
                p("description", ParameterKind.STRING, maxLength = 120),
                p("action", ParameterKind.OBJECT, true, "Action definition: {type, parameters}"),
                p("width", ParameterKind.INTEGER, min = 1.0, max = 4.0, default = 1),
                p("height", ParameterKind.INTEGER, min = 1.0, max = 3.0, default = 1),
            )),
        validateFn = { a ->
            val action = (a.parameters["action"] as? JsonObject)?.let { runCatching { ActionJson.fromJson(it) }.getOrNull() }
            if (action == null) listOf("'action' must be an action definition") else validateStoredAction(action, a.parameters.str("name") ?: "button")
        },
        previewFn = { a -> "Button \"${a.parameters.str("name")}\" in \"${a.parameters.str("section")}\" → " + describe(ActionJson.fromJson(a.parameters["action"]!!)) },
    ) { ctx ->
        val p = ctx.action.parameters
        val section = repo.findSection(p.str("section")!!) ?: return@Handler ActionResult.fail("Section '${p.str("section")}' not found")
        val b = repo.addButton(section.id, DashboardButton(
            "", p.str("name")!!, ActionJson.fromJson(p["action"]!!).let { it.copy(name = it.name ?: p.str("name")) }, p.str("icon")!!,
            p.str("color") ?: section.color, p.str("description"), ButtonSize(p.int("width")!!, p.int("height")!!),
        ))
        ActionResult.ok("Button '${b.name}' added to ${section.name}", buildJsonObject { put("id", b.id) })
    }

    private fun createDashboard() = Handler(
        descriptor("dashboard.create_dashboard", "Create dashboard", "Creates a whole section with its buttons in one step. Each button is an action with a name and icon. A preview is shown and the user must confirm.",
            "dashboard", RiskLevel.SENSITIVE, aiToolName = "create_dashboard",
            parameters = arrayOf(
                p("name", ParameterKind.STRING, true, maxLength = 40), p("icon", ParameterKind.STRING, default = "dashboard", maxLength = 40),
                p("color", ParameterKind.STRING, default = "#5B8DEF"),
                p("buttons", ParameterKind.ACTION_LIST, true, "Buttons: [{type, name, icon, parameters}]"),
            )),
        validateFn = { a ->
            val buttons = a.parameters.actions("buttons")
            buildList {
                if (buttons.size > 40) add("At most 40 buttons")
                if (repo.findSection(a.parameters.str("name") ?: "") != null) add("A section named '${a.parameters.str("name")}' already exists")
                buttons.forEach { addAll(validateStoredAction(it)) }
            }
        },
        previewFn = { a -> "Section \"${a.parameters.str("name")}\"\n" + a.parameters.actions("buttons").joinToString("\n") { " • ${it.name ?: it.type}: " + describe(it) } },
    ) { ctx ->
        val p = ctx.action.parameters
        val s = repo.createSection(p.str("name")!!, p.str("icon")!!, p.str("color")!!)
        p.actions("buttons").forEach { repo.addButton(s.id, buttonFrom(it, s.color)) }
        ActionResult.ok("Dashboard '${s.name}' created with ${p.actions("buttons").size} buttons", buildJsonObject { put("id", s.id) })
    }

    private fun updateSection() = Handler(
        descriptor("dashboard.update_section", "Edit section", "Renames, recolors, changes icon or hides/shows a section.", "dashboard", RiskLevel.SENSITIVE,
            aiToolName = "update_dashboard_section",
            parameters = arrayOf(p("section", ParameterKind.STRING, true), p("name", ParameterKind.STRING, maxLength = 40), p("icon", ParameterKind.STRING, maxLength = 40),
                p("color", ParameterKind.STRING), p("hidden", ParameterKind.BOOLEAN))),
    ) { ctx ->
        val p = ctx.action.parameters
        val s = repo.findSection(p.str("section")!!) ?: return@Handler ActionResult.fail("Section not found")
        repo.updateSection(s.id) { it.copy(name = p.str("name") ?: it.name, icon = p.str("icon") ?: it.icon, color = p.str("color") ?: it.color, hidden = p.bool("hidden") ?: it.hidden) }
        ActionResult.ok("Section updated")
    }

    private fun deleteSection() = Handler(
        descriptor("dashboard.delete_section", "Delete section", "Deletes a section and its buttons (asks for confirmation).", "dashboard", RiskLevel.SENSITIVE,
            aiToolName = "delete_dashboard_section", parameters = arrayOf(p("section", ParameterKind.STRING, true))),
        previewFn = { a -> repo.findSection(a.parameters.str("section") ?: "")?.let { "Delete \"${it.name}\" and its ${it.buttons.size} buttons" } },
    ) { ctx ->
        val s = repo.findSection(ctx.action.parameters.str("section")!!) ?: return@Handler ActionResult.fail("Section not found")
        repo.deleteSection(s.id)
        ActionResult.ok("Section '${s.name}' deleted")
    }

    private fun deleteButton() = Handler(
        descriptor("dashboard.delete_button", "Delete button", "Deletes a button (asks for confirmation).", "dashboard", RiskLevel.SENSITIVE,
            aiToolName = "delete_dashboard_button", parameters = arrayOf(p("section", ParameterKind.STRING, true), p("button", ParameterKind.STRING, true, "Button id or name"))),
    ) { ctx ->
        val s = repo.findSection(ctx.action.parameters.str("section")!!) ?: return@Handler ActionResult.fail("Section not found")
        val q = ctx.action.parameters.str("button")!!
        val b = s.buttons.firstOrNull { it.id == q } ?: s.buttons.firstOrNull { it.name.equals(q, true) } ?: return@Handler ActionResult.fail("Button not found")
        repo.deleteButton(s.id, b.id)
        ActionResult.ok("Button '${b.name}' deleted")
    }

    private fun aiPrompt() = Handler(descriptor("ai.prompt", "AI action", "Sends a fixed instruction to the AI assistant, e.g. 'Check if the PC is overheating'.", "ai",
        parameters = arrayOf(p("prompt", ParameterKind.STRING, true, maxLength = 2000)))) { ctx ->
        if (ctx.source == com.pcc.core.model.ActionSource.AI) return@Handler ActionResult.denied("The assistant cannot trigger itself")
        (aiRunner ?: return@Handler ActionResult.fail("AI assistant is not configured")).run(ctx.action.parameters.str("prompt")!!)
    }

    fun describe(a: ActionDefinition): String {
        val d = engineRef().descriptor(a.type)
        val params = a.parameters.entries.filter { it.key != "steps" }.joinToString { "${it.key}=${(it.value as? JsonPrimitive)?.content ?: it.value}" }
        val steps = a.parameters.actions("steps").takeIf { it.isNotEmpty() }?.joinToString(" → ") { it.name ?: it.type }
        return (d?.title ?: a.type) + (if (params.isNotEmpty()) " ($params)" else "") + (steps?.let { ": $it" } ?: "")
    }
}
