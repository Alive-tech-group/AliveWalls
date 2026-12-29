package com.alivewall.app

import com.alivewall.app.data.ArchiveKind
import com.alivewall.app.data.BundleEntry
import com.alivewall.app.data.ImportUtils
import com.alivewall.app.data.WallpaperType
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import kotlin.io.path.createTempDirectory

class WallpaperImporterTest {

    @Test
    fun blocksZipSlipPaths() {
        val dir = createTempDirectory("alivewall_test").toFile()
        try {
            assertTrue(ImportUtils.isSafeZipPath(dir, "index.html"))
            assertTrue(ImportUtils.isSafeZipPath(dir, "assets/js/main.js"))
            assertFalse(ImportUtils.isSafeZipPath(dir, "../evil.sh"))
            assertFalse(ImportUtils.isSafeZipPath(dir, "sub/../../evil.html"))
            assertFalse(ImportUtils.isSafeZipPath(dir, ""))
        } finally {
            dir.deleteRecursively()
        }
    }

    @Test
    fun parsesLivelyInfoMetadata() {
        val meta = ImportUtils.parseLivelyInfo(
            """
            {
              "Title": "Aurora Borealis",
              "Author": "Studio X",
              "Desc": "Northern lights shader",
              "FileName": "scene.html",
              "Thumbnail": "preview.png"
            }
            """.trimIndent()
        )
        assertEquals("Aurora Borealis", meta.title)
        assertEquals("Studio X", meta.author)
        assertEquals("Northern lights shader", meta.description)
        assertEquals("scene.html", meta.fileName)
        assertEquals("preview.png", meta.thumbnail)
    }

    @Test
    fun resolvesEntryHtmlWithPreferenceAndFallback() {
        val dir = createTempDirectory("alivewall_entry").toFile()
        try {
            val nested = File(dir, "sub").apply { mkdirs() }
            File(nested, "index.html").writeText("<html></html>")
            val custom = File(dir, "custom.html").apply { writeText("<html></html>") }

            assertEquals(custom.canonicalPath, ImportUtils.findEntryHtml(dir, "custom.html")?.canonicalPath)
            assertEquals(
                custom.canonicalPath,
                ImportUtils.findEntryHtml(dir, "missing.html")?.canonicalPath
            )
            custom.delete()
            assertEquals(
                File(nested, "index.html").canonicalPath,
                ImportUtils.findEntryHtml(dir, "missing.html")?.canonicalPath
            )
        } finally {
            dir.deleteRecursively()
        }
    }

    @Test
    fun normalizesWebUrls() {
        assertEquals("https://example.com", ImportUtils.normalizeWebUrl("example.com"))
        assertEquals("http://test.local/page", ImportUtils.normalizeWebUrl("http://test.local/page"))
        assertEquals(
            "https://www.youtube.com/embed/dQw4w9WgXcQ?autoplay=1&mute=1&loop=1&playlist=dQw4w9WgXcQ&controls=0&rel=0",
            ImportUtils.normalizeWebUrl("https://www.youtube.com/watch?v=dQw4w9WgXcQ")
        )
        assertEquals(
            "https://www.youtube.com/embed/abc123XYZ?autoplay=1&mute=1&loop=1&playlist=abc123XYZ&controls=0&rel=0",
            ImportUtils.normalizeWebUrl("https://youtu.be/abc123XYZ")
        )
        assertEquals(
            "https://www.shadertoy.com/embed/Ms2SD1?gui=false&t=10&paused=false&muted=true",
            ImportUtils.normalizeWebUrl("https://www.shadertoy.com/view/Ms2SD1")
        )
        assertNull(ImportUtils.normalizeWebUrl("not a url"))
        assertNull(ImportUtils.normalizeWebUrl("   "))
    }

    @Test
    fun detectsImageAndVideoFileNames() {
        assertTrue(ImportUtils.isImageFileName("wall.jpg"))
        assertTrue(ImportUtils.isImageFileName("photo.PNG"))
        assertTrue(ImportUtils.isImageFileName("shot.webp"))
        assertTrue(ImportUtils.isImageFileName("pic.heic"))
        assertFalse(ImportUtils.isImageFileName("clip.mp4"))

        assertTrue(ImportUtils.isVideoFileName("loop.mp4"))
        assertTrue(ImportUtils.isVideoFileName("bg.WEBM"))
        assertFalse(ImportUtils.isVideoFileName("wall.jpg"))
    }

    @Test
    fun classifiesArchiveKindsCorrectly() {
        val root = createTempDirectory("alivewall_classify").toFile()
        try {
            // Empty
            assertEquals(ArchiveKind.EMPTY, ImportUtils.classifyStagedArchive(root))

            // AliveWall backup
            val backupDir = File(root, "backup").apply { mkdirs() }
            File(backupDir, ImportUtils.BUNDLE_MANIFEST_NAME).writeText("{}")
            assertEquals(ArchiveKind.ALIVEWALL_BACKUP, ImportUtils.classifyStagedArchive(backupDir))

            // Multi-ZIP bundle
            val multiZipDir = File(root, "multi_zip").apply { mkdirs() }
            File(multiZipDir, "a.zip").writeText("zip1")
            File(multiZipDir, "b.zip").writeText("zip2")
            assertEquals(ArchiveKind.MULTI_ZIP_BUNDLE, ImportUtils.classifyStagedArchive(multiZipDir))

            // Multi-folder web pack
            val multiFolderDir = File(root, "multi_folder").apply { mkdirs() }
            File(multiFolderDir, "wall1").apply { mkdirs() }.let { File(it, "index.html").writeText("<html>") }
            File(multiFolderDir, "wall2").apply { mkdirs() }.let { File(it, "index.html").writeText("<html>") }
            assertEquals(ArchiveKind.MULTI_FOLDER_WEB, ImportUtils.classifyStagedArchive(multiFolderDir))

            // Single web package (wrapped in 1 folder)
            val singleDir = File(root, "single").apply { mkdirs() }
            File(singleDir, "wrapped").apply { mkdirs() }.let { File(it, "index.html").writeText("<html>") }
            assertEquals(ArchiveKind.SINGLE_WEB, ImportUtils.classifyStagedArchive(singleDir))

            // Media pack (photos/videos)
            val mediaDir = File(root, "media").apply { mkdirs() }
            File(mediaDir, "sunset.jpg").writeText("jpg")
            File(mediaDir, "loop.mp4").writeText("mp4")
            assertEquals(ArchiveKind.MEDIA_PACK, ImportUtils.classifyStagedArchive(mediaDir))
        } finally {
            root.deleteRecursively()
        }
    }

    @Test
    fun roundTripsBackupManifestJson() {
        val entries = listOf(
            BundleEntry(
                title = "Fluid",
                author = "Me",
                description = "Shader",
                type = WallpaperType.LOCAL_WEB,
                sourcePath = "local_abc/index.html",
                thumbnailRelPath = "local_abc/thumb.jpg",
                hasLivelyProperties = true,
                propertiesPath = "local_abc/LivelyProperties.json",
                propsFileName = "local_abc.json",
                accentHex = "#3F5AA9"
            ),
            BundleEntry(
                title = "Mountain",
                author = "Camera",
                description = "Static photo",
                type = WallpaperType.LOCAL_IMAGE,
                sourcePath = "image_xyz/image.jpg",
                thumbnailRelPath = "image_xyz/thumb.jpg"
            )
        )
        val json = ImportUtils.buildBackupManifestJson(entries)
        val parsed = ImportUtils.parseBackupManifestJson(json)
        assertEquals(2, parsed.size)
        assertEquals("Fluid", parsed[0].title)
        assertEquals(WallpaperType.LOCAL_WEB, parsed[0].type)
        assertEquals("local_abc.json", parsed[0].propsFileName)
        assertEquals("Mountain", parsed[1].title)
        assertEquals(WallpaperType.LOCAL_IMAGE, parsed[1].type)
    }
}
