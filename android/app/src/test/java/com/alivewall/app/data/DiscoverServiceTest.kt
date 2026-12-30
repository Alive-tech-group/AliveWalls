package com.alivewall.app.data

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class DiscoverServiceTest {

    @Test
    fun isSafeDownloadUrl_allowsOnlyHttpsAndSafeExtensions() {
        assertTrue(DiscoverService.isSafeDownloadUrl("https://files.catbox.moe/abc123.zip"))
        assertTrue(DiscoverService.isSafeDownloadUrl("https://raw.githubusercontent.com/Alive-tech-group/AliveWalls/main/pack.zip"))
        assertFalse(DiscoverService.isSafeDownloadUrl("http://files.catbox.moe/abc123.zip"))
        assertFalse(DiscoverService.isSafeDownloadUrl("file:///sdcard/pack.zip"))
        assertFalse(DiscoverService.isSafeDownloadUrl("https://files.catbox.moe/malware.exe"))
        assertFalse(DiscoverService.isSafeDownloadUrl("https://user:pass@files.catbox.moe/pack.zip"))
        assertFalse(DiscoverService.isSafeDownloadUrl(""))
    }

    @Test
    fun inferTypeLabelFromFile_mapsExtensions() {
        assertEquals("VIDEO", DiscoverService.inferTypeLabelFromFile("https://files.catbox.moe/clip.mp4?v=1"))
        assertEquals("VIDEO", DiscoverService.inferTypeLabelFromFile("loop.WEBM"))
        assertEquals("PHOTO", DiscoverService.inferTypeLabelFromFile("bg.png"))
        assertEquals("GIF", DiscoverService.inferTypeLabelFromFile("photo.webp"))
        assertEquals("WEB", DiscoverService.inferTypeLabelFromFile("shader.zip"))
    }

    @Test
    fun parseFirestoreRunQueryJson_parsesValidAndSkipsHiddenOrUnsafe() {
        val json = """
            [
              {
                "document": {
                  "name": "projects/alivewall-discover/databases/(default)/documents/discover_wallpapers/doc1",
                  "fields": {
                    "title": {"stringValue": "Neon Wave"},
                    "author": {"stringValue": "Anas"},
                    "category": {"stringValue": "Abstract & Fluid"},
                    "type": {"stringValue": "WEB"},
                    "description": {"stringValue": "Uploaded from Windows"},
                    "downloadUrl": {"stringValue": "https://files.catbox.moe/neon.zip"},
                    "previewUrl": {"stringValue": "https://files.catbox.moe/neon.jpg"},
                    "sizeLabel": {"stringValue": "2.4 MB"},
                    "sizeBytes": {"integerValue": "2516582"},
                    "hidden": {"booleanValue": false}
                  }
                }
              },
              {
                "document": {
                  "name": "projects/alivewall-discover/databases/(default)/documents/discover_wallpapers/doc_hidden",
                  "fields": {
                    "title": {"stringValue": "Hidden Pack"},
                    "downloadUrl": {"stringValue": "https://files.catbox.moe/hidden.zip"},
                    "hidden": {"booleanValue": true}
                  }
                }
              },
              {
                "document": {
                  "name": "projects/alivewall-discover/databases/(default)/documents/discover_wallpapers/doc_unsafe",
                  "fields": {
                    "title": {"stringValue": "Unsafe Pack"},
                    "downloadUrl": {"stringValue": "http://files.catbox.moe/unsafe.zip"}
                  }
                }
              }
            ]
        """.trimIndent()

        val entries = DiscoverService.parseFirestoreRunQueryJson(json)
        assertEquals(1, entries.size)
        val item = entries.first()
        assertEquals("doc1", item.id)
        assertEquals("Neon Wave", item.title)
        assertEquals("Anas", item.author)
        assertEquals("Abstract & Fluid", item.category)
        assertEquals("WEB", item.typeLabel)
        assertEquals("https://files.catbox.moe/neon.zip", item.downloadUrl)
        assertEquals("https://files.catbox.moe/neon.jpg", item.previewUrl)
        assertEquals("2.4 MB", item.sizeLabel)
        assertEquals(2516582L, item.sizeBytes)
        assertTrue(item.isCommunity)
    }

    @Test
    fun parseCommunityIssuesJson_parsesMarkdownAndJsonFormIssues() {
        val json = """
            [
              {
                "number": 42,
                "title": "Cyber Rain",
                "html_url": "https://github.com/Alive-tech-group/AliveWalls/issues/42",
                "updated_at": "2026-12-29T10:00:00Z",
                "user": {"login": "tester"},
                "body": "### Title\nCyber Rain\n\n### Category\nCyberpunk & Sci-Fi\n\n### Download URL\nhttps://files.catbox.moe/cyber.zip\n\n### Preview Image\nhttps://files.catbox.moe/cyber.png"
              }
            ]
        """.trimIndent()

        val entries = DiscoverService.parseCommunityIssuesJson(json)
        assertEquals(1, entries.size)
        val item = entries.first()
        assertEquals("community-42", item.id)
        assertEquals("Cyber Rain", item.title)
        assertEquals("@tester", item.author)
        assertEquals("Cyberpunk & Sci-Fi", item.category)
        assertEquals("https://files.catbox.moe/cyber.zip", item.downloadUrl)
        assertEquals("https://files.catbox.moe/cyber.png", item.previewUrl)
        assertTrue(item.isCommunity)
    }
}
