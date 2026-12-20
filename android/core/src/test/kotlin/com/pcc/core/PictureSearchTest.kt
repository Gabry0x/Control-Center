package com.pcc.core

import com.pcc.core.commands.BrowseResult
import com.pcc.core.commands.FileKind
import com.pcc.core.commands.FileSearchController
import com.pcc.core.commands.FileSearchOptions
import com.pcc.core.commands.FilesApi
import com.pcc.core.commands.FoundFile
import com.pcc.core.commands.MeaningInfo
import com.pcc.core.commands.PicturesInfo
import com.pcc.core.commands.SearchFolders
import com.pcc.core.model.ActionDefinition
import com.pcc.core.model.ActionResult
import com.pcc.core.model.ActionStatus
import kotlinx.coroutines.test.runTest
import kotlin.test.Test
import kotlin.test.assertContentEquals
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

/** Search in pictures (EmbeddingGemma 2 740M on the PC). Only invented files. */
class PictureSearchTest {
    private val sea = FoundFile(11, "IMG_2034.jpg", "Immagini › 2025", ".jpg", foundIn = "meaning", picture = true)
    private val sea2 = FoundFile(12, "IMG_2041.jpg", "Immagini › 2025", ".jpg", foundIn = "meaning", picture = true)

    private class FakeApi : FilesApi {
        var folders = SearchFolders()
        var info = MeaningInfo(enabled = true, ollama = true, modelReady = true, images = PicturesInfo(model = "embeddinggemma-2:740m"))
        val pulls = mutableListOf<Boolean>()
        val similarCalls = mutableListOf<Pair<Long, String?>>()
        val searches = mutableListOf<String?>()
        override suspend fun search(query: String, kind: String?, days: Int?): List<FoundFile> {
            searches += kind
            return listOf(FoundFile(11, "IMG_2034.jpg", "Immagini › 2025", ".jpg", foundIn = "meaning", picture = true))
        }
        override suspend fun folders() = folders
        override suspend fun addFolder(path: String) = folders
        override suspend fun removeFolder(id: String) = folders
        override suspend fun setOptions(options: FileSearchOptions) = folders.copy(options = options).also { folders = it }
        override suspend fun reindex() = folders
        override suspend fun browse(path: String?) = BrowseResult()
        override suspend fun clearIndex() {}
        override suspend fun execute(action: ActionDefinition, confirmationToken: String?) = ActionResult(ActionStatus.SUCCEEDED, "ok")
        override suspend fun meaning() = info.copy(images = info.images.copy(enabled = folders.options.imagesByMeaning))
        override suspend fun pullMeaningModel(images: Boolean): MeaningInfo {
            pulls += images
            if (images) info = info.copy(images = info.images.copy(pullPercent = 0))
            return meaning()
        }
        override suspend fun similar(id: Long, kind: String?): List<FoundFile> {
            similarCalls += id to kind
            return listOf(FoundFile(12, "IMG_2041.jpg", "Immagini › 2025", ".jpg", foundIn = "meaning", picture = true))
        }
        override suspend fun thumbnail(id: Long) = if (id == 11L) byteArrayOf(1, 2, 3) else null
    }

    @Test
    fun turning_pictures_on_downloads_the_740M_once_and_keeps_search_by_meaning_on() = runTest {
        val api = FakeApi()
        val c = FileSearchController { api }
        c.loadFolders()
        c.setOptions(FileSearchOptions(searchByMeaning = false))
        c.setPictures(true)
        assertTrue(api.folders.options.imagesByMeaning)
        assertTrue(api.folders.options.searchByMeaning)
        assertEquals(listOf(true), api.pulls)
        val m = c.state.value.meaning!!
        assertEquals("Scarico embeddinggemma-2:740m… 0%", FileSearchController.picturesLine(m))
        assertFalse(FileSearchController.canDownloadPictures(m))
        c.setPictures(false)
        assertFalse(api.folders.options.imagesByMeaning)
        assertEquals(listOf(true), api.pulls)
    }

    @Test
    fun the_pictures_card_says_what_the_pc_is_doing() {
        val base = MeaningInfo(enabled = true, ollama = true, modelReady = true)
        fun line(p: PicturesInfo) = FileSearchController.picturesLine(base.copy(images = p))
        assertEquals("Spenta: le foto si trovano per nome", line(PicturesInfo()))
        assertEquals("Manca embeddinggemma-2:740m (circa 1,3 GB): scaricalo per cercare nelle foto", line(PicturesInfo(enabled = true)))
        val waiting = PicturesInfo(enabled = true, modelReady = true, active = true, pictures = 2140, seen = 812, waitingForDocuments = true)
        assertTrue(line(waiting).startsWith("In pausa: Gemma 3 4B sta leggendo un documento"))
        assertEquals("Foto guardate: 812 di 2.140", line(waiting.copy(waitingForDocuments = false)))
        assertEquals("Attiva su 2.140 foto", line(waiting.copy(waitingForDocuments = false, seen = 2140)))
        assertEquals<Float?>(812f / 2140, FileSearchController.picturesProgress(base.copy(images = waiting)))
        assertNull(FileSearchController.picturesProgress(base.copy(images = PicturesInfo(enabled = true))))
    }

    @Test
    fun similar_photos_replace_the_results_and_back_returns_to_the_search() = runTest {
        val api = FakeApi()
        val c = FileSearchController { api }
        c.setQuery("il mare al tramonto")
        c.setKind(FileKind.IMAGES)
        c.search()
        assertEquals(listOf(sea), c.state.value.results)
        c.select(sea)
        c.similar(sea)
        assertEquals(listOf<Pair<Long, String?>>(11L to "immagini"), api.similarCalls)
        assertEquals(listOf(sea2), c.state.value.results)
        assertEquals(sea, c.state.value.similarTo)
        assertNull(c.state.value.selected)
        c.backToSearch()
        assertNull(c.state.value.similarTo)
        assertEquals(listOf(sea), c.state.value.results)
    }

    @Test
    fun previews_come_from_the_pc_only_for_pictures() = runTest {
        val api = FakeApi()
        val c = FileSearchController { api }
        assertContentEquals(byteArrayOf(1, 2, 3), c.thumbnail(sea))
        assertNull(c.thumbnail(sea.copy(picture = false)))
        assertNull(FileSearchController { null }.thumbnail(sea))
    }
}
