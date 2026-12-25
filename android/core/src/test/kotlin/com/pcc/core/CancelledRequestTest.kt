package com.pcc.core

import com.pcc.core.commands.DocumentsApi
import com.pcc.core.commands.DocumentsController
import com.pcc.core.commands.FoundFile
import com.pcc.core.commands.LocalModelInfo
import com.pcc.core.model.ActionDefinition
import com.pcc.core.model.ActionResult
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlin.test.Test
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

/** A request given up because its screen was left is not «PC non raggiungibile». Invented data only. */
class CancelledRequestTest {
    private val never = object : DocumentsApi {
        override suspend fun model(): LocalModelInfo = awaitCancellation()
        override suspend fun setModel(name: String): LocalModelInfo = awaitCancellation()
        override suspend fun pull(): LocalModelInfo = awaitCancellation()
        override suspend fun installOllama() = awaitCancellation()
        override suspend fun uploads(): List<FoundFile> = awaitCancellation()
        override suspend fun upload(name: String, base64: String, place: String): FoundFile = awaitCancellation()
        override suspend fun execute(action: ActionDefinition, confirmationToken: String?): ActionResult = awaitCancellation()
    }

    @Test
    fun leavingTheScreenShowsNoError() = runBlocking {
        val dc = DocumentsController({ never }, { null })
        dc.choose(FoundFile(id = 1, name = "esempio.pdf", place = "Documenti", extension = ".pdf"))
        for (work in listOf<suspend () -> Unit>({ dc.summarize() }, { dc.loadModel() })) {
            val job = launch(Dispatchers.Unconfined, CoroutineStart.UNDISPATCHED) { work() }
            job.cancel()
            job.join()
            assertTrue(job.isCancelled)
            assertNull(dc.state.value.error)
            assertFalse(dc.state.value.busy)
        }
    }
}
