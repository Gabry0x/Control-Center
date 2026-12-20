package com.pcc.core

import com.pcc.core.commands.NewTask
import com.pcc.core.commands.ProjectInfo
import com.pcc.core.commands.ProjectPatch
import com.pcc.core.commands.ProjectStatus
import com.pcc.core.commands.ProjectTaskInfo
import com.pcc.core.commands.ProjectsApi
import com.pcc.core.commands.ProjectsController
import com.pcc.core.commands.ProjectsOverview
import com.pcc.core.commands.TaskPatch
import com.pcc.core.commands.TaskPriority
import com.pcc.core.model.ActionJson
import com.pcc.core.net.HttpException
import kotlinx.coroutines.test.runTest
import java.time.LocalDate
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull
import kotlin.test.assertTrue

/** Only invented projects. */
class ProjectsTest {
    private val today = LocalDate.of(2027, 1, 10)

    class FakeProjects : ProjectsApi {
        val projects = mutableListOf(
            ProjectInfo("p1", "Tesi", tasks = listOf(
                ProjectTaskInfo("t1", "Mandare bozza", due = "2027-01-09", priority = "alta"),
                ProjectTaskInfo("t2", "Rileggere cap. 3", due = "2027-01-15"),
                ProjectTaskInfo("t3", "Indice", done = true, doneAt = "2027-01-08T10:00:00"),
            )),
            ProjectInfo("p2", "Trasloco", status = "in pausa"),
        )
        val patches = mutableListOf<Pair<String, TaskPatch>>()
        val added = mutableListOf<Pair<String, List<NewTask>>>()
        override suspend fun overview() = ProjectsOverview(projects.toList())
        override suspend fun create(name: String, description: String?, deadline: String?): ProjectInfo {
            if (projects.any { it.name.equals(name, true) }) throw HttpException(400, "C'è già un progetto «$name»")
            return ProjectInfo("p${projects.size + 1}", name, description, deadline = deadline).also { projects += it }
        }
        override suspend fun update(id: String, patch: ProjectPatch): ProjectInfo {
            val i = projects.indexOfFirst { it.id == id }
            projects[i] = projects[i].copy(name = patch.name ?: projects[i].name, status = patch.status ?: projects[i].status)
            return projects[i]
        }
        override suspend fun delete(id: String) { projects.removeAll { it.id == id } }
        override suspend fun addTasks(id: String, tasks: List<NewTask>): ProjectInfo {
            added += id to tasks
            val i = projects.indexOfFirst { it.id == id }
            projects[i] = projects[i].copy(tasks = projects[i].tasks + tasks.mapIndexed { n, t -> ProjectTaskInfo("n$n", t.title, due = t.due, source = t.source) })
            return projects[i]
        }
        override suspend fun updateTask(id: String, taskId: String, patch: TaskPatch): ProjectInfo {
            patches += taskId to patch
            val i = projects.indexOfFirst { it.id == id }
            projects[i] = projects[i].copy(tasks = projects[i].tasks.map { if (it.id == taskId) it.copy(done = patch.done ?: it.done) else it })
            return projects[i]
        }
        override suspend fun deleteTask(id: String, taskId: String): ProjectInfo {
            val i = projects.indexOfFirst { it.id == id }
            projects[i] = projects[i].copy(tasks = projects[i].tasks.filter { it.id != taskId })
            return projects[i]
        }
    }

    @Test
    fun filter_and_groups() = runTest {
        val c = ProjectsController({ FakeProjects() }, { today })
        c.load()
        assertEquals(listOf("Tesi"), c.state.value.shown.map { it.name })
        c.setFilter(ProjectStatus.PAUSED)
        assertEquals(listOf("Trasloco"), c.state.value.shown.map { it.name })
        val g = c.groups(c.state.value.projects.first())
        assertEquals(listOf("Mandare bozza"), g.late.map { it.title })
        assertEquals(listOf("Rileggere cap. 3"), g.todo.map { it.title })
        assertEquals(listOf("Indice"), g.recentlyDone.map { it.title })
    }

    @Test
    fun tasks_are_added_checked_and_validated() = runTest {
        val api = FakeProjects()
        val c = ProjectsController({ api }, { today })
        c.load()
        c.open("p1")
        c.newTask()
        c.updateTask { it.copy(title = "Chiamare relatore", due = "15/01") }
        c.saveTask()
        assertEquals("Data non valida: usa AAAA-MM-GG", c.state.value.error)
        c.updateTask { it.copy(due = "2027-01-20", priority = TaskPriority.HIGH) }
        c.saveTask()
        assertEquals(NewTask("Chiamare relatore", "2027-01-20", "alta"), api.added.single().second.single())
        assertNull(c.state.value.task)
        c.toggleDone(c.state.value.open!!.tasks.first())
        assertEquals("t1" to TaskPatch(done = true), api.patches.single())
        assertTrue(c.state.value.open!!.tasks.first().done)
    }

    @Test
    fun new_project_opens_and_a_clash_is_explained() = runTest {
        val api = FakeProjects()
        val c = ProjectsController({ api }, { today })
        c.newProject()
        c.updateProject { it.copy(name = "tesi") }
        c.saveProject()
        assertEquals("C'è già un progetto «tesi»", c.state.value.error)
        c.updateProject { it.copy(name = "Serra", deadline = "2027-03-01") }
        c.saveProject()
        assertEquals("Serra", c.state.value.open!!.name)
        assertEquals("Creato «Serra»", c.state.value.notice)
    }

    @Test
    fun lines_shown() {
        val p = ProjectInfo("p", "Tesi", deadline = "2027-03-15", tasks = listOf(ProjectTaskInfo("a", "x", due = "2027-01-11"), ProjectTaskInfo("b", "y", done = true)))
        assertEquals("1 di 2 attività", ProjectsController.progress(p))
        assertEquals("prossima: domani", ProjectsController.nextLine(p, today))
        assertEquals("consegna 15 marzo 2027", ProjectsController.nextLine(p.copy(tasks = emptyList()), today))
        assertEquals("ieri", ProjectsController.whenText("2027-01-09", today))
        assertEquals("tra 5 giorni", ProjectsController.whenText("2027-01-15", today))
        assertEquals("entro oggi · da Aurora · documento «Bando.pdf»",
            ProjectsController.taskMeta(ProjectTaskInfo("t", "x", due = "2027-01-10", byAurora = true, source = "documento «Bando.pdf»"), today))
        val wire = ActionJson.json.decodeFromString(ProjectsOverview.serializer(),
            """{"projects":[{"id":"a","name":"A","description":null,"status":"attivo","deadline":null,"color":"#22D3EE","notes":[],"tasks":[{"id":"t","title":"T","done":false,"due":"2027-01-11","priority":"alta","note":null,"source":null,"byAurora":false,"created":"2027-01-01T00:00:00","doneAt":null}],"created":"x","updated":"y"}],"agenda":[{"projectId":"a","project":"A","color":"#22D3EE","taskId":"t","title":"T","due":"2027-01-11","daysLeft":1,"priority":"alta"}]}""")
        assertEquals(1, wire.agenda.single().daysLeft)
    }
}
