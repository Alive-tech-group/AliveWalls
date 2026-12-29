package com.alivewall.app.theming

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import com.alivewall.app.data.MonetColorSpec
import com.alivewall.app.data.MonetStyle
import com.alivewall.app.mcu.dynamiccolor.ColorSpec.SpecVersion
import com.alivewall.app.mcu.dynamiccolor.DynamicScheme
import com.alivewall.app.mcu.dynamiccolor.MaterialDynamicColors
import com.alivewall.app.mcu.hct.Hct
import com.alivewall.app.mcu.palettes.TonalPalette
import com.alivewall.app.mcu.quantize.QuantizerCelebi
import com.alivewall.app.mcu.scheme.SchemeCmf
import com.alivewall.app.mcu.scheme.SchemeContent
import com.alivewall.app.mcu.scheme.SchemeExpressive
import com.alivewall.app.mcu.scheme.SchemeFidelity
import com.alivewall.app.mcu.scheme.SchemeFruitSalad
import com.alivewall.app.mcu.scheme.SchemeMonochrome
import com.alivewall.app.mcu.scheme.SchemeNeutral
import com.alivewall.app.mcu.scheme.SchemeRainbow
import com.alivewall.app.mcu.scheme.SchemeTonalSpot
import com.alivewall.app.mcu.scheme.SchemeVibrant
import com.alivewall.app.mcu.score.Score
import org.json.JSONObject
import java.io.File
import java.util.Locale
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.roundToInt

/**
 * Material You / Monet color engine powered by Google's official Apache-2.0
 * Material Color Utilities (HCT / CAM16, QuantizerCelebi, Score, ColorSpec 2021 / 2025 / 2026,
 * and dual-seed SchemeCmf).
 */
object MonetColorEngine {

    const val KEY_COLOR_SOURCE = "android.theme.customization.color_source"
    const val KEY_SYSTEM_PALETTE = "android.theme.customization.system_palette"
    const val KEY_ACCENT_COLOR = "android.theme.customization.accent_color"
    const val KEY_THEME_STYLE = "android.theme.customization.theme_style"
    const val KEY_COLOR_BOTH = "android.theme.customization.color_both"
    const val KEY_COLOR_INDEX = "android.theme.customization.color_index"
    const val KEY_APPLIED_TIMESTAMP = "_applied_timestamp"

    private const val DEFAULT_SEED_HEX = "#8B9BFF"
    private const val DEFAULT_SEED_ARGB = 0xFF8B9BFF.toInt()
    private val TONAL_STEPS = intArrayOf(0, 10, 50, 100, 200, 300, 400, 500, 600, 700, 800, 900, 1000)
    private val mdc = MaterialDynamicColors()

    /**
     * Extracts up to [maxColors] perceptually clean, vibrant Material You seed colors (#RRGGBB)
     * from a bitmap using Google's official `QuantizerCelebi` + `Score` algorithm.
     */
    fun extractSeedColors(bitmap: Bitmap, maxColors: Int = 5): List<String> {
        val scaled = if (bitmap.width > 112 || bitmap.height > 112) {
            Bitmap.createScaledBitmap(bitmap, 112, 112, true)
        } else {
            bitmap
        }
        val pixels = IntArray(scaled.width * scaled.height)
        scaled.getPixels(pixels, 0, scaled.width, 0, 0, scaled.width, scaled.height)
        if (scaled !== bitmap) scaled.recycle()
        return extractSeedColorsFromPixels(pixels, maxColors)
    }

    fun extractSeedColorsFromFile(file: File, maxColors: Int = 5): List<String> {
        if (!file.exists() || !file.isFile) return emptyList()
        return runCatching {
            val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
            BitmapFactory.decodeFile(file.absolutePath, bounds)
            val maxDim = max(bounds.outWidth, bounds.outHeight).coerceAtLeast(1)
            var sample = 1
            while (maxDim / (sample * 2) >= 128) sample *= 2
            val opts = BitmapFactory.Options().apply {
                inSampleSize = sample
                inPreferredConfig = Bitmap.Config.ARGB_8888
            }
            val bmp = BitmapFactory.decodeFile(file.absolutePath, opts) ?: return@runCatching emptyList()
            try {
                extractSeedColors(bmp, maxColors)
            } finally {
                bmp.recycle()
            }
        }.getOrDefault(emptyList())
    }

    /**
     * Pure JVM-testable seed extractor powered by Google's `QuantizerCelebi` + `Score`.
     */
    fun extractSeedColorsFromPixels(argbPixels: IntArray, maxColors: Int = 5): List<String> {
        if (argbPixels.isEmpty()) return listOf(DEFAULT_SEED_HEX)
        return runCatching {
            val quantized = QuantizerCelebi.quantize(argbPixels, 128)
            val scored = Score.score(quantized, maxColors, DEFAULT_SEED_ARGB, true)
            if (scored.isEmpty()) {
                listOf(DEFAULT_SEED_HEX)
            } else {
                scored.map { argbToHex(it) }.distinct()
            }
        }.getOrElse {
            listOf(DEFAULT_SEED_HEX)
        }
    }

    /**
     * Applies perceptual HCT-space chroma scaling and tone bias to a seed color.
     * When [chromaScale] == 1.0f and [lightnessBias] == 0.0f, returns the exact unmodified seed.
     */
    fun tuneSeedColor(
        seedHex: String,
        chromaScale: Float = 1.0f,
        lightnessBias: Float = 0.0f
    ): String {
        val hex6 = normalizeHex6(seedHex)
        if (abs(chromaScale - 1.0f) < 0.01f && abs(lightnessBias) < 0.005f) {
            return "#$hex6"
        }
        val argb = (0xFF shl 24) or hex6.toInt(16)
        val hct = Hct.fromInt(argb)
        val tunedChroma = (hct.chroma * chromaScale.coerceIn(0.5f, 2.0f)).coerceIn(0.0, 120.0)
        val tunedTone = (hct.tone + (lightnessBias.coerceIn(-0.25f, 0.25f) * 45.0)).coerceIn(18.0, 88.0)
        val outArgb = Hct.from(hct.hue, tunedChroma, tunedTone).toInt()
        return argbToHex(outArgb)
    }

    /**
     * Builds the exact AOSP / Samsung One UI `Settings.Secure.THEME_CUSTOMIZATION_OVERLAY_PACKAGES`
     * JSON payload, preserving unrelated user keys if [existingJson] is provided.
     */
    fun buildOverlayJson(
        seedHex: String,
        style: MonetStyle,
        existingJson: String? = null,
        timestampMs: Long = System.currentTimeMillis(),
        sdkInt: Int = 34
    ): String {
        val json = runCatching {
            val trimmed = existingJson?.trim().orEmpty()
            if (trimmed.startsWith("{") && trimmed.endsWith("}")) JSONObject(trimmed) else JSONObject()
        }.getOrElse { JSONObject() }

        val hex6 = normalizeHex6(seedHex)
        val safeStyle = if (style == MonetStyle.MONOCHROMATIC && sdkInt < 34) {
            MonetStyle.SPRITZ.aospKey
        } else {
            style.aospKey
        }
        json.remove(KEY_COLOR_BOTH)
        json.remove(KEY_COLOR_INDEX)
        json.put(KEY_COLOR_SOURCE, "preset")
        json.put(KEY_THEME_STYLE, safeStyle)
        json.put(KEY_SYSTEM_PALETTE, hex6)
        if (sdkInt <= 32) {
            json.put(KEY_ACCENT_COLOR, hex6)
        } else {
            json.remove(KEY_ACCENT_COLOR)
        }
        json.put(KEY_APPLIED_TIMESTAMP, timestampMs)
        return json.toString()
    }

    fun buildResetOverlayJson(
        existingJson: String? = null,
        timestampMs: Long = System.currentTimeMillis()
    ): String {
        val json = runCatching {
            val trimmed = existingJson?.trim().orEmpty()
            if (trimmed.startsWith("{") && trimmed.endsWith("}")) JSONObject(trimmed) else JSONObject()
        }.getOrElse { JSONObject() }

        json.remove(KEY_THEME_STYLE)
        json.remove(KEY_SYSTEM_PALETTE)
        json.remove(KEY_ACCENT_COLOR)
        json.remove(KEY_COLOR_INDEX)
        json.put(KEY_COLOR_BOTH, "0")
        json.put(KEY_COLOR_SOURCE, "home_wallpaper")
        json.put(KEY_APPLIED_TIMESTAMP, timestampMs)
        return json.toString()
    }

    /**
     * Builds an official Google Material Color Utilities [DynamicScheme] for the requested
     * [MonetStyle] and [MonetColorSpec] (`2021`, `2025`, or `2026`).
     * Supports dual-seed wallpaper input for `SchemeCmf` (2026 CMF).
     */
    fun buildDynamicScheme(
        seedHex: String,
        secondarySeedHex: String? = null,
        style: MonetStyle,
        spec: MonetColorSpec,
        isDark: Boolean,
        chromaScale: Float = 1.0f,
        contrastLevel: Double = 0.0
    ): DynamicScheme {
        val primaryArgb = hexToArgb(seedHex)
        val primaryHct = applyChromaScale(Hct.fromInt(primaryArgb), chromaScale)
        val secondaryHct = secondarySeedHex?.let {
            applyChromaScale(Hct.fromInt(hexToArgb(it)), chromaScale)
        }
        val sourceList = if (secondaryHct != null && secondaryHct.toInt() != primaryHct.toInt()) {
            listOf(primaryHct, secondaryHct)
        } else {
            listOf(primaryHct)
        }

        val mcuSpec = when (spec) {
            MonetColorSpec.SPEC_2021 -> SpecVersion.SPEC_2021
            MonetColorSpec.SPEC_2025 -> SpecVersion.SPEC_2025
            MonetColorSpec.SPEC_2026 -> SpecVersion.SPEC_2026
        }
        val platform = DynamicScheme.Platform.PHONE

        val baseScheme: DynamicScheme = when (style) {
            // SchemeCmf requires SpecVersion.SPEC_2026 in Google MCU
            MonetStyle.CMF -> SchemeCmf(sourceList, isDark, contrastLevel, SpecVersion.SPEC_2026, platform)
            MonetStyle.TONAL_SPOT -> SchemeTonalSpot(sourceList, isDark, contrastLevel, mcuSpec, platform)
            MonetStyle.VIBRANT -> SchemeVibrant(sourceList, isDark, contrastLevel, mcuSpec, platform)
            MonetStyle.EXPRESSIVE -> SchemeExpressive(sourceList, isDark, contrastLevel, mcuSpec, platform)
            MonetStyle.SPRITZ -> SchemeNeutral(sourceList, isDark, contrastLevel, mcuSpec, platform)
            MonetStyle.FIDELITY -> SchemeFidelity(sourceList, isDark, contrastLevel, mcuSpec, platform)
            MonetStyle.CONTENT -> SchemeContent(sourceList, isDark, contrastLevel, mcuSpec, platform)
            MonetStyle.RAINBOW -> SchemeRainbow(sourceList, isDark, contrastLevel, mcuSpec, platform)
            MonetStyle.FRUIT_SALAD -> SchemeFruitSalad(sourceList, isDark, contrastLevel, mcuSpec, platform)
            MonetStyle.MONOCHROMATIC -> SchemeMonochrome(sourceList, isDark, contrastLevel, mcuSpec, platform)
        }

        // If user tuned chromaScale away from 1.0, scale accent palette chromas cleanly in HCT space
        // while keeping neutral surfaces clean & crisp (never muddy!).
        if (abs(chromaScale - 1.0f) < 0.01f || style == MonetStyle.MONOCHROMATIC) {
            return baseScheme
        }
        val scale = chromaScale.coerceIn(0.5f, 2.0f).toDouble()
        val neutralScale = (1.0 + (scale - 1.0) * 0.35).coerceIn(0.65, 1.35)
        return DynamicScheme(
            baseScheme.sourceColorHctList,
            baseScheme.variant,
            baseScheme.isDark,
            baseScheme.contrastLevel,
            baseScheme.platform,
            baseScheme.specVersion,
            scalePaletteChroma(baseScheme.primaryPalette, scale, maxChroma = 110.0),
            scalePaletteChroma(baseScheme.secondaryPalette, scale, maxChroma = 85.0),
            scalePaletteChroma(baseScheme.tertiaryPalette, scale, maxChroma = 95.0),
            scalePaletteChroma(baseScheme.neutralPalette, neutralScale, maxChroma = 18.0),
            scalePaletteChroma(baseScheme.neutralVariantPalette, neutralScale, maxChroma = 24.0),
            java.util.Optional.of(baseScheme.errorPalette)
        )
    }

    /**
     * Generates a 5-color live preview strip (`primary`, `primaryContainer`, `secondary`,
     * `tertiary`, `surfaceContainer`) for displaying the selected Spec + Style in the UI.
     */
    fun generatePreviewSwatches(
        seedHex: String,
        secondarySeedHex: String? = null,
        style: MonetStyle,
        spec: MonetColorSpec,
        isDark: Boolean,
        chromaScale: Float = 1.0f,
        lightnessBias: Float = 0.0f
    ): List<Int> {
        val scheme = buildDynamicScheme(
            seedHex = seedHex,
            secondarySeedHex = secondarySeedHex,
            style = style,
            spec = spec,
            isDark = isDark,
            chromaScale = chromaScale
        )
        val toneShift = lightnessBias.coerceIn(-0.25f, 0.25f) * 28.0
        return listOf(
            adjustTone(mdc.primary().getArgb(scheme), toneShift),
            adjustTone(mdc.primaryContainer().getArgb(scheme), toneShift),
            adjustTone(mdc.secondary().getArgb(scheme), toneShift),
            adjustTone(mdc.tertiary().getArgb(scheme), toneShift),
            adjustTone(mdc.surfaceContainerHigh().getArgb(scheme), toneShift * 0.4)
        )
    }

    /**
     * Generates all 137 clean Android 12–16 Material You system color tokens using Google's
     * real HCT `DynamicScheme` (`2021` / `2025` / `2026` + `SchemeCmf`):
     * - 65 core tonal tokens (`system_accent1..neutral2` at steps `0..1000`)
     * - 72 Android 14–16 Material 3 semantic tokens (light, dark, and fixed roles)
     */
    fun generateSystemColorTokens(
        seedHex: String,
        style: MonetStyle,
        spec: MonetColorSpec = MonetColorSpec.SPEC_2026,
        secondarySeedHex: String? = null,
        chromaScale: Float = 1.0f,
        lightnessBias: Float = 0.0f
    ): LinkedHashMap<String, Int> {
        val lightScheme = buildDynamicScheme(
            seedHex = seedHex,
            secondarySeedHex = secondarySeedHex,
            style = style,
            spec = spec,
            isDark = false,
            chromaScale = chromaScale
        )
        val darkScheme = buildDynamicScheme(
            seedHex = seedHex,
            secondarySeedHex = secondarySeedHex,
            style = style,
            spec = spec,
            isDark = true,
            chromaScale = chromaScale
        )

        val out = LinkedHashMap<String, Int>(140)
        val toneShift = lightnessBias.coerceIn(-0.25f, 0.25f) * 24.0

        val palettes = listOf(
            "system_accent1" to lightScheme.primaryPalette,
            "system_accent2" to lightScheme.secondaryPalette,
            "system_accent3" to lightScheme.tertiaryPalette,
            "system_neutral1" to lightScheme.neutralPalette,
            "system_neutral2" to lightScheme.neutralVariantPalette
        )

        // 1. 65 Core Tonal Tokens (true HCT tone steps: 0->T100 white, 10->T99 ... 900->T10, 1000->T0 black)
        for ((name, palette) in palettes) {
            val isNeutral = name.startsWith("system_neutral")
            val shiftFactor = if (isNeutral) 0.45 else 1.0
            for (step in TONAL_STEPS) {
                val argb = when (step) {
                    0 -> 0xFFFFFFFF.toInt()
                    1000 -> 0xFF000000.toInt()
                    else -> {
                        val baseTone = 100 - (step / 10)
                        val shifted = (baseTone + toneShift * shiftFactor).roundToInt().coerceIn(2, 99)
                        palette.tone(shifted)
                    }
                }
                out["android:color/${name}_$step"] = argb
            }
        }

        fun light(color: com.alivewall.app.mcu.dynamiccolor.DynamicColor, scaleShift: Double = 0.0): Int {
            val base = color.getArgb(lightScheme)
            return if (abs(toneShift * scaleShift) < 0.5) base else adjustTone(base, toneShift * scaleShift)
        }

        fun dark(color: com.alivewall.app.mcu.dynamiccolor.DynamicColor, scaleShift: Double = 0.0): Int {
            val base = color.getArgb(darkScheme)
            return if (abs(toneShift * scaleShift) < 0.5) base else adjustTone(base, toneShift * scaleShift)
        }

        // 2. Android 14–16 Light Semantic Tokens (computed directly from Google's ColorSpec!)
        out["android:color/system_primary_light"] = light(mdc.primary(), 0.7)
        out["android:color/system_on_primary_light"] = light(mdc.onPrimary())
        out["android:color/system_primary_container_light"] = light(mdc.primaryContainer(), 0.5)
        out["android:color/system_on_primary_container_light"] = light(mdc.onPrimaryContainer())
        out["android:color/system_secondary_light"] = light(mdc.secondary(), 0.6)
        out["android:color/system_on_secondary_light"] = light(mdc.onSecondary())
        out["android:color/system_secondary_container_light"] = light(mdc.secondaryContainer(), 0.4)
        out["android:color/system_on_secondary_container_light"] = light(mdc.onSecondaryContainer())
        out["android:color/system_tertiary_light"] = light(mdc.tertiary(), 0.6)
        out["android:color/system_on_tertiary_light"] = light(mdc.onTertiary())
        out["android:color/system_tertiary_container_light"] = light(mdc.tertiaryContainer(), 0.4)
        out["android:color/system_on_tertiary_container_light"] = light(mdc.onTertiaryContainer())
        out["android:color/system_background_light"] = light(mdc.background(), 0.25)
        out["android:color/system_on_background_light"] = light(mdc.onBackground())
        out["android:color/system_surface_light"] = light(mdc.surface(), 0.25)
        out["android:color/system_on_surface_light"] = light(mdc.onSurface())
        out["android:color/system_surface_variant_light"] = light(mdc.surfaceVariant(), 0.3)
        out["android:color/system_on_surface_variant_light"] = light(mdc.onSurfaceVariant())
        out["android:color/system_surface_bright_light"] = light(mdc.surfaceBright(), 0.2)
        out["android:color/system_surface_dim_light"] = light(mdc.surfaceDim(), 0.3)
        out["android:color/system_surface_container_lowest_light"] = light(mdc.surfaceContainerLowest())
        out["android:color/system_surface_container_low_light"] = light(mdc.surfaceContainerLow(), 0.25)
        out["android:color/system_surface_container_light"] = light(mdc.surfaceContainer(), 0.25)
        out["android:color/system_surface_container_high_light"] = light(mdc.surfaceContainerHigh(), 0.3)
        out["android:color/system_surface_container_highest_light"] = light(mdc.surfaceContainerHighest(), 0.3)
        out["android:color/system_outline_light"] = light(mdc.outline())
        out["android:color/system_outline_variant_light"] = light(mdc.outlineVariant())
        out["android:color/system_control_activated_light"] = light(mdc.primary(), 0.7)
        out["android:color/system_control_normal_light"] = light(mdc.onSurfaceVariant())
        out["android:color/system_control_highlight_light"] = light(mdc.primaryContainer(), 0.4)

        // 3. Android 14–16 Dark Semantic Tokens (computed directly from Google's ColorSpec!)
        out["android:color/system_primary_dark"] = dark(mdc.primary(), 0.7)
        out["android:color/system_on_primary_dark"] = dark(mdc.onPrimary())
        out["android:color/system_primary_container_dark"] = dark(mdc.primaryContainer(), 0.5)
        out["android:color/system_on_primary_container_dark"] = dark(mdc.onPrimaryContainer())
        out["android:color/system_secondary_dark"] = dark(mdc.secondary(), 0.6)
        out["android:color/system_on_secondary_dark"] = dark(mdc.onSecondary())
        out["android:color/system_secondary_container_dark"] = dark(mdc.secondaryContainer(), 0.4)
        out["android:color/system_on_secondary_container_dark"] = dark(mdc.onSecondaryContainer())
        out["android:color/system_tertiary_dark"] = dark(mdc.tertiary(), 0.6)
        out["android:color/system_on_tertiary_dark"] = dark(mdc.onTertiary())
        out["android:color/system_tertiary_container_dark"] = dark(mdc.tertiaryContainer(), 0.4)
        out["android:color/system_on_tertiary_container_dark"] = dark(mdc.onTertiaryContainer())
        out["android:color/system_background_dark"] = dark(mdc.background(), 0.3)
        out["android:color/system_on_background_dark"] = dark(mdc.onBackground())
        out["android:color/system_surface_dark"] = dark(mdc.surface(), 0.3)
        out["android:color/system_on_surface_dark"] = dark(mdc.onSurface())
        out["android:color/system_surface_variant_dark"] = dark(mdc.surfaceVariant(), 0.3)
        out["android:color/system_on_surface_variant_dark"] = dark(mdc.onSurfaceVariant())
        out["android:color/system_surface_bright_dark"] = dark(mdc.surfaceBright(), 0.3)
        out["android:color/system_surface_dim_dark"] = dark(mdc.surfaceDim(), 0.25)
        out["android:color/system_surface_container_lowest_dark"] = dark(mdc.surfaceContainerLowest(), 0.2)
        out["android:color/system_surface_container_low_dark"] = dark(mdc.surfaceContainerLow(), 0.25)
        out["android:color/system_surface_container_dark"] = dark(mdc.surfaceContainer(), 0.3)
        out["android:color/system_surface_container_high_dark"] = dark(mdc.surfaceContainerHigh(), 0.3)
        out["android:color/system_surface_container_highest_dark"] = dark(mdc.surfaceContainerHighest(), 0.35)
        out["android:color/system_outline_dark"] = dark(mdc.outline())
        out["android:color/system_outline_variant_dark"] = dark(mdc.outlineVariant())
        out["android:color/system_control_activated_dark"] = dark(mdc.primary(), 0.7)
        out["android:color/system_control_normal_dark"] = dark(mdc.onSurfaceVariant())
        out["android:color/system_control_highlight_dark"] = dark(mdc.primaryContainer(), 0.4)

        // 4. Android 14–16 Fixed Accent Tokens
        out["android:color/system_primary_fixed"] = light(mdc.primaryFixed(), 0.5)
        out["android:color/system_primary_fixed_dim"] = light(mdc.primaryFixedDim(), 0.5)
        out["android:color/system_on_primary_fixed"] = light(mdc.onPrimaryFixed())
        out["android:color/system_on_primary_fixed_variant"] = light(mdc.onPrimaryFixedVariant())
        out["android:color/system_secondary_fixed"] = light(mdc.secondaryFixed(), 0.4)
        out["android:color/system_secondary_fixed_dim"] = light(mdc.secondaryFixedDim(), 0.4)
        out["android:color/system_on_secondary_fixed"] = light(mdc.onSecondaryFixed())
        out["android:color/system_on_secondary_fixed_variant"] = light(mdc.onSecondaryFixedVariant())
        out["android:color/system_tertiary_fixed"] = light(mdc.tertiaryFixed(), 0.4)
        out["android:color/system_tertiary_fixed_dim"] = light(mdc.tertiaryFixedDim(), 0.4)
        out["android:color/system_on_tertiary_fixed"] = light(mdc.onTertiaryFixed())
        out["android:color/system_on_tertiary_fixed_variant"] = light(mdc.onTertiaryFixedVariant())

        return out
    }

    private fun applyChromaScale(hct: Hct, chromaScale: Float): Hct {
        if (abs(chromaScale - 1.0f) < 0.01f) return hct
        val scaled = (hct.chroma * chromaScale.coerceIn(0.5f, 2.0f)).coerceIn(0.0, 120.0)
        return Hct.from(hct.hue, scaled, hct.tone)
    }

    private fun scalePaletteChroma(palette: TonalPalette, scale: Double, maxChroma: Double): TonalPalette {
        val nextChroma = (palette.chroma * scale).coerceIn(0.0, maxChroma)
        return TonalPalette.fromHueAndChroma(palette.hue, nextChroma)
    }

    private fun adjustTone(argb: Int, deltaTone: Double): Int {
        val hct = Hct.fromInt(argb)
        val nextTone = (hct.tone + deltaTone).coerceIn(2.0, 99.0)
        return Hct.from(hct.hue, hct.chroma, nextTone).toInt()
    }

    fun readActiveSystemPaletteHex(overlayJson: String?): String? {
        if (overlayJson.isNullOrBlank()) return null
        return runCatching {
            val obj = JSONObject(overlayJson)
            val raw = obj.optString(KEY_SYSTEM_PALETTE).ifBlank { obj.optString(KEY_ACCENT_COLOR) }
            if (raw.isBlank()) null else "#${normalizeHex6(raw)}"
        }.getOrNull()
    }

    fun normalizeHex6(raw: String): String {
        val stripped = raw.trim().removePrefix("#").uppercase(Locale.US)
        return when {
            stripped.length == 6 && stripped.all { it in '0'..'9' || it in 'A'..'F' } -> stripped
            stripped.length == 8 && stripped.all { it in '0'..'9' || it in 'A'..'F' } -> stripped.substring(2)
            else -> DEFAULT_SEED_HEX.removePrefix("#")
        }
    }

    fun hexToArgb(hex: String): Int {
        return (0xFF shl 24) or normalizeHex6(hex).toInt(16)
    }

    fun argbToHex(argb: Int): String {
        return String.format(Locale.US, "#%06X", argb and 0xFFFFFF)
    }

    fun escapeForSingleQuotedShell(raw: String): String {
        return "'" + raw.replace("'", "'\\''") + "'"
    }
}
