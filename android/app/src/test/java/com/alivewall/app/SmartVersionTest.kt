package com.alivewall.app

import com.alivewall.app.data.SmartVersion
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class SmartVersionTest {

    @Test
    fun parsesCommonTagsAndComparesNumerically() {
        val v12 = SmartVersion.tryParse("v1.2.0")
        val v110 = SmartVersion.tryParse("1.10.0")
        assertNotNull(v12)
        assertNotNull(v110)
        assertTrue(v110!! > v12!!)
    }

    @Test
    fun ordersPreReleasesBeforeStable() {
        val alpha = SmartVersion.parseOrZero("2.0.0-alpha.1")
        val beta = SmartVersion.parseOrZero("2.0.0-beta.2")
        val rc = SmartVersion.parseOrZero("2.0.0-rc.1")
        val stable = SmartVersion.parseOrZero("2.0.0")

        assertTrue(alpha < beta)
        assertTrue(beta < rc)
        assertTrue(rc < stable)
    }

    @Test
    fun handlesInvalidAndEqualVersions() {
        assertNull(SmartVersion.tryParse("Stable"))
        assertEquals(SmartVersion.parseOrZero("1.1"), SmartVersion.parseOrZero("1.1.0"))
    }
}
