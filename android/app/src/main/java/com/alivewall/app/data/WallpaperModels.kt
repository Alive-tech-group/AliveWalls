package com.alivewall.app.data

enum class WallpaperType(val label: String) {
    LOCAL_WEB("Web"),
    LOCAL_IMAGE("Photo"),
    LOCAL_VIDEO("Video"),
    WEB_URL("URL")
}

data class WallpaperItem(
    val id: String,
    val title: String,
    val author: String = "Imported",
    val description: String = "",
    val type: WallpaperType,
    val sourcePath: String,
    val thumbnailPath: String? = null,
    val hasLivelyProperties: Boolean = false,
    val propertiesPath: String? = null,
    val accentHex: String = "#8B9BFF",
    val createdAt: Long = System.currentTimeMillis()
)

sealed class LivelyProperty {
    abstract val key: String
    abstract val text: String

    data class SliderProp(
        override val key: String,
        override val text: String,
        val value: Double,
        val min: Double,
        val max: Double,
        val step: Double
    ) : LivelyProperty()

    data class ColorProp(
        override val key: String,
        override val text: String,
        val value: String
    ) : LivelyProperty()

    data class CheckboxProp(
        override val key: String,
        override val text: String,
        val value: Boolean
    ) : LivelyProperty()

    data class DropdownProp(
        override val key: String,
        override val text: String,
        val value: Int,
        val items: List<String>
    ) : LivelyProperty()

    data class TextboxProp(
        override val key: String,
        override val text: String,
        val value: String
    ) : LivelyProperty()

    data class ButtonProp(
        override val key: String,
        override val text: String
    ) : LivelyProperty()

    data class LabelProp(
        override val key: String,
        override val text: String
    ) : LivelyProperty()
}

enum class ThemeMode(val label: String) {
    SYSTEM("System"),
    DARK("Dark"),
    LIGHT("Light")
}

enum class PerformanceProfile(val label: String) {
    ECO("Eco"),
    BALANCED("Balanced"),
    ULTRA("Ultra")
}

enum class MonetColorSpec(val label: String, val subtitle: String) {
    SPEC_2021("2021", "Classic M3"),
    SPEC_2025("2025", "Expressive"),
    SPEC_2026("2026", "2026 + CMF")
}

enum class MonetStyle(val label: String, val aospKey: String) {
    TONAL_SPOT("Tonal Spot", "TONAL_SPOT"),
    VIBRANT("Vibrant", "VIBRANT"),
    EXPRESSIVE("Expressive", "EXPRESSIVE"),
    CMF("CMF", "VIBRANT"),
    SPRITZ("Neutral", "SPRITZ"),
    FIDELITY("Fidelity", "TONAL_SPOT"),
    CONTENT("Content", "TONAL_SPOT"),
    RAINBOW("Rainbow", "RAINBOW"),
    FRUIT_SALAD("Fruit Salad", "FRUIT_SALAD"),
    MONOCHROMATIC("Mono", "MONOCHROMATIC")
}

enum class SystemColorBackend(val label: String) {
    AUTO("Auto"),
    SHIZUKU("Shizuku"),
    ROOT("Root"),
    STOCK("Stock")
}

data class WallpaperVisualEffects(
    val blurRadius: Float = 0f, // 0..24 px
    val dimPercent: Int = 0     // 0..80 %
)

data class WallpaperPreset(
    val name: String,
    val propertiesJson: String? = null,
    val blurRadius: Float = 0f,
    val dimPercent: Int = 0
)

data class EngineSettings(
    val activeWallpaperId: String = "",
    val performanceProfile: PerformanceProfile = PerformanceProfile.BALANCED,
    val focusModeEnabled: Boolean = false,
    val favoriteIds: Set<String> = emptySet(),
    val targetFps: Int = 30,
    val renderScale: Float = 0.75f,
    val touchEnabled: Boolean = true,
    val parallaxEnabled: Boolean = true,
    val gyroEnabled: Boolean = false,
    val gyroSensitivity: Float = 1.0f,
    val muteAudio: Boolean = true,
    val pauseOnBatterySaver: Boolean = true,
    val pauseOnLowBattery: Boolean = true,
    val pauseOnLockScreen: Boolean = true,
    val hibernateWhenHidden: Boolean = true,
    val hapticsEnabled: Boolean = true,
    val dynamicColorEnabled: Boolean = true,
    val themeMode: ThemeMode = ThemeMode.SYSTEM,
    // System Monet Color Engine (Shizuku / Root)
    val systemColorSyncEnabled: Boolean = false,
    val systemColorBackend: SystemColorBackend = SystemColorBackend.AUTO,
    val monetColorSpec: MonetColorSpec = MonetColorSpec.SPEC_2026,
    val monetStyle: MonetStyle = MonetStyle.TONAL_SPOT,
    val monetChromaScale: Float = 1.0f,
    val monetLightnessBias: Float = 0.0f,
    val monetUseCustomSeed: Boolean = false,
    val monetCustomSeedHex: String = "#8B9BFF",
    val autoCheckUpdates: Boolean = true,
    val lastUpdateCheckMs: Long = 0L
)
