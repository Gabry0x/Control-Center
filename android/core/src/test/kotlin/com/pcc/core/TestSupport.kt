package com.pcc.core

import com.pcc.core.engine.ActionEngine
import com.pcc.core.engine.ConfirmationRequest
import com.pcc.core.engine.Confirmer
import com.pcc.core.engine.InMemoryActionLog
import com.pcc.core.engine.LocalHandlers
import com.pcc.core.engine.RemoteExecutor
import com.pcc.core.model.ActionDefinition
import com.pcc.core.model.ActionResult
import com.pcc.core.model.ActionSource
import com.pcc.core.model.ActionStatus
import com.pcc.core.model.ActionTypeDescriptor
import com.pcc.core.model.ParameterKind
import com.pcc.core.model.ParameterSpec
import com.pcc.core.model.RiskLevel
import com.pcc.core.workspace.InMemoryWorkspaceStore
import com.pcc.core.workspace.WorkspaceRepository
import kotlinx.coroutines.CoroutineScope
import kotlinx.serialization.json.JsonPrimitive

/** Simulates the agent's descriptors and its confirmation protocol. */
class FakeAgent : RemoteExecutor {
    val executed = mutableListOf<Pair<ActionDefinition, ActionSource>>()
    var requireTokenFor = setOf("system.shutdown")
    private var issued: String? = null

    val types = listOf(
        ActionTypeDescriptor("application.launch", "Launch application", category = "applications", aiToolName = "launch_application",
            parameters = listOf(ParameterSpec("application", ParameterKind.STRING, true))),
        ActionTypeDescriptor("application.list", "List apps", category = "applications", readOnly = true, aiToolName = "list_applications"),
        ActionTypeDescriptor("audio.set_volume", "Set volume", category = "audio", aiToolName = "set_system_volume",
            parameters = listOf(ParameterSpec("level", ParameterKind.INTEGER, true, min = 0.0, max = 100.0))),
        ActionTypeDescriptor("hardware.status", "Hardware", category = "hardware", readOnly = true, aiToolName = "get_hardware_status"),
        ActionTypeDescriptor("system.shutdown", "Shut down", category = "system", risk = RiskLevel.CRITICAL, aiToolName = "shutdown_pc"),
        ActionTypeDescriptor("web.open", "Open website", category = "web", aiToolName = "open_website",
            parameters = listOf(ParameterSpec("url", ParameterKind.URL, true))),
    )

    override suspend fun descriptors() = types

    override suspend fun execute(action: ActionDefinition, source: ActionSource, confirmationToken: String?): ActionResult {
        if (action.type in requireTokenFor && (confirmationToken == null || confirmationToken != issued)) {
            issued = "tok-" + executed.size
            return ActionResult(ActionStatus.CONFIRMATION_REQUIRED, "confirm on agent", confirmationToken = issued, risk = RiskLevel.CRITICAL)
        }
        executed += action to source
        val app = (action.parameters["application"] as? JsonPrimitive)?.content
        return ActionResult.ok("done ${action.type}" + (app?.let { " $it" } ?: ""))
    }
}

class RecordingConfirmer(var answer: Boolean = true) : Confirmer {
    val requests = mutableListOf<ConfirmationRequest>()
    override suspend fun confirm(request: ConfirmationRequest): Boolean { requests += request; return answer }
}

class Harness(scope: CoroutineScope) {
    val agent = FakeAgent()
    val confirmer = RecordingConfirmer()
    val store = InMemoryWorkspaceStore()
    val repo = WorkspaceRepository(store, scope, autosaveDelayMs = 10)
    val log = InMemoryActionLog()
    val engine = ActionEngine(agent, confirmer, log = log)
    val local = LocalHandlers(repo, { engine })

    suspend fun init(): Harness { engine.registerAll(local.all()); engine.refreshRemote().getOrThrow(); repo.load { com.pcc.core.model.Workspace() }; return this }
}
