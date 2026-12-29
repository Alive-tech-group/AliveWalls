package com.alivewall.app.data

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class UpdateCheckerTest {

    @Test
    fun normalizeAndValidateSha256_handlesPrefixAndCase() {
        val raw = "sha256:35b5b15a63b2932f06850b296d8a18c70ac1de047944d412fc76bc76b74d446e"
        val norm = UpdateChecker.normalizeSha256(raw)
        assertEquals("35B5B15A63B2932F06850B296D8A18C70AC1DE047944D412FC76BC76B74D446E", norm)
        assertTrue(UpdateChecker.isValidSha256(norm))
        assertFalse(UpdateChecker.isValidSha256("not-a-hash"))
    }

    @Test
    fun parseReleasesManifest_parsesSortsAndDeduplicatesEntries() {
        val manifest = """
            # AliveWall Android Official Releases Registry
            1.0.0 | 35B5B15A63B2932F06850B296D8A18C70AC1DE047944D412FC76BC76B74D446E | AliveWall-Android.apk | https://github.com/Alive-tech-group/AliveWalls/releases/download/Stable/AliveWall-Android.apk | Initial Release
            1.0.2 | AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA | AliveWall-Android.apk | https://github.com/Alive-tech-group/AliveWalls/releases/download/Stable/AliveWall-Android.apk | Newest Build
            1.0.1 | BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB | AliveWall-Android.apk | https://github.com/Alive-tech-group/AliveWalls/releases/download/Stable/AliveWall-Android.apk | Patch
            invalid | short_hash | bad.apk
        """.trimIndent()

        val entries = UpdateChecker.parseReleasesManifest(manifest)
        assertEquals(3, entries.size)
        assertEquals("1.0.2", entries[0].rawVersion)
        assertEquals("1.0.1", entries[1].rawVersion)
        assertEquals("1.0.0", entries[2].rawVersion)
        assertEquals("Newest Build", entries[0].notes)
    }
}
