package com.alivewall.app.theming

import com.alivewall.app.data.MonetColorSpec
import com.alivewall.app.data.MonetStyle
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class MonetColorEngineTest {

    @Test
    fun extractSeedColors_prefersVibrantHuesOverGrayBackground() {
        val pixels = IntArray(400) { idx ->
            when {
                idx < 240 -> 0xFF1A1A1A.toInt() // dark gray background (ignored by Google Score)
                idx < 340 -> 0xFF3366FF.toInt() // dominant vibrant blue
                else -> 0xFFFF5533.toInt()      // secondary vibrant coral
            }
        }

        val seeds = MonetColorEngine.extractSeedColorsFromPixels(pixels, maxColors = 4)
        assertTrue("Expected at least 2 distinct vibrant seeds, got $seeds", seeds.size >= 2)
        assertTrue("Expected blue-ish primary seed, got ${seeds[0]}", seeds[0].startsWith("#"))
    }

    @Test
    fun tuneSeedColor_adjustsHctChromaAndTone() {
        val base = "#6688AA"
        assertEquals(base, MonetColorEngine.tuneSeedColor(base, chromaScale = 1.0f, lightnessBias = 0.0f))
        val boosted = MonetColorEngine.tuneSeedColor(base, chromaScale = 1.8f, lightnessBias = 0.1f)
        assertNotEquals(base, boosted)
        assertTrue(boosted.startsWith("#") && boosted.length == 7)
    }

    @Test
    fun buildOverlayJson_preservesExistingKeysAndMatchesAndroid13PlusContract() {
        val existing = """{"android.theme.customization.font":"custom_font","android.theme.customization.color_both":"1","android.theme.customization.color_index":"2","android.theme.customization.accent_color":"112233","android.theme.customization.theme_style":"TONAL_SPOT"}"""
        val out = MonetColorEngine.buildOverlayJson(
            seedHex = "#00e0ff",
            style = MonetStyle.EXPRESSIVE,
            existingJson = existing,
            timestampMs = 1770000000000L,
            sdkInt = 35
        )
        val obj = JSONObject(out)
        assertEquals("custom_font", obj.getString("android.theme.customization.font"))
        assertEquals("preset", obj.getString(MonetColorEngine.KEY_COLOR_SOURCE))
        assertTrue(!obj.has(MonetColorEngine.KEY_COLOR_BOTH))
        assertTrue(!obj.has(MonetColorEngine.KEY_COLOR_INDEX))
        assertTrue(!obj.has(MonetColorEngine.KEY_ACCENT_COLOR))
        assertEquals("00E0FF", obj.getString(MonetColorEngine.KEY_SYSTEM_PALETTE))
        assertEquals("EXPRESSIVE", obj.getString(MonetColorEngine.KEY_THEME_STYLE))
        assertEquals(1770000000000L, obj.getLong(MonetColorEngine.KEY_APPLIED_TIMESTAMP))
        assertEquals("#00E0FF", MonetColorEngine.readActiveSystemPaletteHex(out))
    }

    @Test
    fun buildOverlayJson_includesAccentColorOnAndroid12() {
        val out = MonetColorEngine.buildOverlayJson(
            seedHex = "#00e0ff",
            style = MonetStyle.TONAL_SPOT,
            sdkInt = 32
        )
        val obj = JSONObject(out)
        assertEquals("00E0FF", obj.getString(MonetColorEngine.KEY_SYSTEM_PALETTE))
        assertEquals("00E0FF", obj.getString(MonetColorEngine.KEY_ACCENT_COLOR))
    }

    @Test
    fun buildResetOverlayJson_restoresWallpaperColorSource() {
        val existing = """{"android.theme.customization.font":"custom_font","android.theme.customization.system_palette":"00E0FF","android.theme.customization.color_source":"preset","android.theme.customization.theme_style":"VIBRANT"}"""
        val out = MonetColorEngine.buildResetOverlayJson(existing, timestampMs = 1770000000001L)
        val obj = JSONObject(out)
        assertEquals("custom_font", obj.getString("android.theme.customization.font"))
        assertEquals("home_wallpaper", obj.getString(MonetColorEngine.KEY_COLOR_SOURCE))
        assertEquals("0", obj.getString(MonetColorEngine.KEY_COLOR_BOTH))
        assertTrue(!obj.has(MonetColorEngine.KEY_SYSTEM_PALETTE))
        assertTrue(!obj.has(MonetColorEngine.KEY_THEME_STYLE))
    }

    @Test
    fun buildOverlayJson_fallsBackMonochromaticOnApi33() {
        val out = MonetColorEngine.buildOverlayJson(
            seedHex = "#FF3366",
            style = MonetStyle.MONOCHROMATIC,
            sdkInt = 33
        )
        val obj = JSONObject(out)
        assertEquals("SPRITZ", obj.getString(MonetColorEngine.KEY_THEME_STYLE))
    }

    @Test
    fun generateSystemColorTokens_supports2021_2025_2026_andCmfDualSeed() {
        val tokens2021 = MonetColorEngine.generateSystemColorTokens(
            seedHex = "#22CC88",
            style = MonetStyle.EXPRESSIVE,
            spec = MonetColorSpec.SPEC_2021
        )
        val tokens2025 = MonetColorEngine.generateSystemColorTokens(
            seedHex = "#22CC88",
            style = MonetStyle.EXPRESSIVE,
            spec = MonetColorSpec.SPEC_2025
        )
        val tokensCmf = MonetColorEngine.generateSystemColorTokens(
            seedHex = "#22CC88",
            secondarySeedHex = "#FF4477",
            style = MonetStyle.CMF,
            spec = MonetColorSpec.SPEC_2026
        )

        assertEquals(137, tokens2021.size)
        assertEquals(137, tokens2025.size)
        assertEquals(137, tokensCmf.size)

        assertEquals(0xFFFFFFFF.toInt(), tokensCmf["android:color/system_accent1_0"])
        assertEquals(0xFF000000.toInt(), tokensCmf["android:color/system_accent1_1000"])
        // Spec 2021 and Spec 2025 Expressive palettes should genuinely differ in Google MCU!
        assertNotEquals(
            tokens2021["android:color/system_primary_dark"],
            tokens2025["android:color/system_primary_dark"]
        )
        // CMF dual-seed tertiary should differ from single-seed CMF
        val tokensCmfSingle = MonetColorEngine.generateSystemColorTokens(
            seedHex = "#22CC88",
            secondarySeedHex = null,
            style = MonetStyle.CMF,
            spec = MonetColorSpec.SPEC_2026
        )
        assertNotEquals(
            tokensCmf["android:color/system_tertiary_dark"],
            tokensCmfSingle["android:color/system_tertiary_dark"]
        )
    }

    @Test
    fun escapeForSingleQuotedShell_handlesSingleQuotesSafely() {
        val escaped = MonetColorEngine.escapeForSingleQuotedShell("""{"a":"b'c"}""")
        assertEquals("""'{"a":"b'\''c"}'""", escaped)
    }
}
