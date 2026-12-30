package com.alivewall.app.data

import android.content.Context
import androidx.datastore.core.DataStore
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.booleanPreferencesKey
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.floatPreferencesKey
import androidx.datastore.preferences.core.intPreferencesKey
import androidx.datastore.preferences.core.longPreferencesKey
import androidx.datastore.preferences.core.stringPreferencesKey
import androidx.datastore.preferences.core.stringSetPreferencesKey
import androidx.datastore.preferences.preferencesDataStore
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map

private val Context.aliveSettingsStore: DataStore<Preferences> by preferencesDataStore(name = "alivewall_settings")

class SettingsRepository(private val context: Context) {

    private object Keys {
        val ACTIVE_WALLPAPER_ID = stringPreferencesKey("active_wallpaper_id")
        val PERFORMANCE_PROFILE = stringPreferencesKey("performance_profile")
        val FOCUS_MODE_ENABLED = booleanPreferencesKey("focus_mode_enabled")
        val FAVORITE_IDS = stringSetPreferencesKey("favorite_ids")
        val TARGET_FPS = intPreferencesKey("target_fps")
        val RENDER_SCALE = floatPreferencesKey("render_scale")
        val TOUCH_ENABLED = booleanPreferencesKey("touch_enabled")
        val PARALLAX_ENABLED = booleanPreferencesKey("parallax_enabled")
        val GYRO_ENABLED = booleanPreferencesKey("gyro_enabled")
        val GYRO_SENSITIVITY = floatPreferencesKey("gyro_sensitivity")
        val MUTE_AUDIO = booleanPreferencesKey("mute_audio")
        val PAUSE_BATTERY_SAVER = booleanPreferencesKey("pause_battery_saver")
        val PAUSE_LOW_BATTERY = booleanPreferencesKey("pause_low_battery")
        val PAUSE_LOCK_SCREEN = booleanPreferencesKey("pause_lock_screen")
        val HIBERNATE_WHEN_HIDDEN = booleanPreferencesKey("hibernate_when_hidden")
        val HAPTICS_ENABLED = booleanPreferencesKey("haptics_enabled")
        val DYNAMIC_COLOR = booleanPreferencesKey("dynamic_color")
        val THEME_MODE = stringPreferencesKey("theme_mode")
        val SYSTEM_COLOR_SYNC = booleanPreferencesKey("system_color_sync")
        val SYSTEM_COLOR_BACKEND = stringPreferencesKey("system_color_backend")
        val MONET_COLOR_SPEC = stringPreferencesKey("monet_color_spec")
        val MONET_STYLE = stringPreferencesKey("monet_style")
        val MONET_CHROMA_SCALE = floatPreferencesKey("monet_chroma_scale")
        val MONET_LIGHTNESS_BIAS = floatPreferencesKey("monet_lightness_bias")
        val MONET_USE_CUSTOM_SEED = booleanPreferencesKey("monet_use_custom_seed")
        val MONET_CUSTOM_SEED_HEX = stringPreferencesKey("monet_custom_seed_hex")
        val AUTO_CHECK_UPDATES = booleanPreferencesKey("auto_check_updates")
        val LAST_UPDATE_CHECK_MS = longPreferencesKey("last_update_check_ms")
    }

    val settingsFlow: Flow<EngineSettings> = context.aliveSettingsStore.data.map { prefs ->
        val themeStr = prefs[Keys.THEME_MODE] ?: ThemeMode.SYSTEM.name
        val themeMode = runCatching { ThemeMode.valueOf(themeStr) }.getOrDefault(ThemeMode.SYSTEM)
        val profileStr = prefs[Keys.PERFORMANCE_PROFILE] ?: PerformanceProfile.BALANCED.name
        val profile = runCatching { PerformanceProfile.valueOf(profileStr) }.getOrDefault(PerformanceProfile.BALANCED)
        val backendStr = prefs[Keys.SYSTEM_COLOR_BACKEND] ?: SystemColorBackend.AUTO.name
        val backend = runCatching { SystemColorBackend.valueOf(backendStr) }.getOrDefault(SystemColorBackend.AUTO)
        val specStr = prefs[Keys.MONET_COLOR_SPEC] ?: MonetColorSpec.SPEC_2026.name
        val monetSpec = runCatching { MonetColorSpec.valueOf(specStr) }.getOrDefault(MonetColorSpec.SPEC_2026)
        val styleStr = prefs[Keys.MONET_STYLE] ?: MonetStyle.TONAL_SPOT.name
        val monetStyle = runCatching { MonetStyle.valueOf(styleStr) }.getOrDefault(MonetStyle.TONAL_SPOT)

        EngineSettings(
            activeWallpaperId = prefs[Keys.ACTIVE_WALLPAPER_ID] ?: "",
            performanceProfile = profile,
            focusModeEnabled = prefs[Keys.FOCUS_MODE_ENABLED] ?: false,
            favoriteIds = prefs[Keys.FAVORITE_IDS] ?: emptySet(),
            targetFps = prefs[Keys.TARGET_FPS] ?: 30,
            renderScale = (prefs[Keys.RENDER_SCALE] ?: 0.75f).coerceIn(0.5f, 1.0f),
            touchEnabled = prefs[Keys.TOUCH_ENABLED] ?: true,
            parallaxEnabled = prefs[Keys.PARALLAX_ENABLED] ?: true,
            gyroEnabled = prefs[Keys.GYRO_ENABLED] ?: false,
            gyroSensitivity = (prefs[Keys.GYRO_SENSITIVITY] ?: 1.0f).coerceIn(0.2f, 2.5f),
            muteAudio = prefs[Keys.MUTE_AUDIO] ?: true,
            pauseOnBatterySaver = prefs[Keys.PAUSE_BATTERY_SAVER] ?: true,
            pauseOnLowBattery = prefs[Keys.PAUSE_LOW_BATTERY] ?: true,
            pauseOnLockScreen = prefs[Keys.PAUSE_LOCK_SCREEN] ?: true,
            hibernateWhenHidden = prefs[Keys.HIBERNATE_WHEN_HIDDEN] ?: true,
            hapticsEnabled = prefs[Keys.HAPTICS_ENABLED] ?: true,
            dynamicColorEnabled = prefs[Keys.DYNAMIC_COLOR] ?: true,
            themeMode = themeMode,
            systemColorSyncEnabled = prefs[Keys.SYSTEM_COLOR_SYNC] ?: false,
            systemColorBackend = backend,
            monetColorSpec = monetSpec,
            monetStyle = monetStyle,
            monetChromaScale = (prefs[Keys.MONET_CHROMA_SCALE] ?: 1.0f).coerceIn(0.5f, 2.0f),
            monetLightnessBias = (prefs[Keys.MONET_LIGHTNESS_BIAS] ?: 0.0f).coerceIn(-0.25f, 0.25f),
            monetUseCustomSeed = prefs[Keys.MONET_USE_CUSTOM_SEED] ?: false,
            monetCustomSeedHex = prefs[Keys.MONET_CUSTOM_SEED_HEX] ?: "#8B9BFF",
            autoCheckUpdates = prefs[Keys.AUTO_CHECK_UPDATES] ?: true,
            lastUpdateCheckMs = prefs[Keys.LAST_UPDATE_CHECK_MS] ?: 0L
        )
    }

    suspend fun getCurrent(): EngineSettings = settingsFlow.first()

    suspend fun setActiveWallpaper(id: String) {
        update { it[Keys.ACTIVE_WALLPAPER_ID] = id }
    }

    suspend fun applyPerformanceProfile(profile: PerformanceProfile) {
        updateSettings { cur ->
            when (profile) {
                PerformanceProfile.ECO -> cur.copy(
                    performanceProfile = profile,
                    targetFps = 30,
                    renderScale = 0.5f,
                    gyroEnabled = false,
                    pauseOnLockScreen = true,
                    hibernateWhenHidden = true
                )
                PerformanceProfile.BALANCED -> cur.copy(
                    performanceProfile = profile,
                    targetFps = 30,
                    renderScale = 0.75f,
                    gyroEnabled = false,
                    pauseOnLockScreen = true,
                    hibernateWhenHidden = true
                )
                PerformanceProfile.ULTRA -> cur.copy(
                    performanceProfile = profile,
                    targetFps = 60,
                    renderScale = 1.0f,
                    pauseOnLockScreen = false,
                    hibernateWhenHidden = true
                )
            }
        }
    }

    suspend fun setFocusMode(enabled: Boolean) {
        updateSettings { it.copy(focusModeEnabled = enabled) }
    }

    suspend fun toggleFavorite(wallpaperId: String): Boolean {
        var isNowFav = false
        updateSettings { cur ->
            val next = cur.favoriteIds.toMutableSet()
            if (next.contains(wallpaperId)) {
                next.remove(wallpaperId)
                isNowFav = false
            } else {
                next.add(wallpaperId)
                isNowFav = true
            }
            cur.copy(favoriteIds = next)
        }
        return isNowFav
    }

    suspend fun updateSettings(transform: (EngineSettings) -> EngineSettings) {
        val current = getCurrent()
        val updated = transform(current)
        context.aliveSettingsStore.edit { prefs ->
            prefs[Keys.ACTIVE_WALLPAPER_ID] = updated.activeWallpaperId
            prefs[Keys.PERFORMANCE_PROFILE] = updated.performanceProfile.name
            prefs[Keys.FOCUS_MODE_ENABLED] = updated.focusModeEnabled
            prefs[Keys.FAVORITE_IDS] = updated.favoriteIds
            prefs[Keys.TARGET_FPS] = updated.targetFps
            prefs[Keys.RENDER_SCALE] = updated.renderScale
            prefs[Keys.TOUCH_ENABLED] = updated.touchEnabled
            prefs[Keys.PARALLAX_ENABLED] = updated.parallaxEnabled
            prefs[Keys.GYRO_ENABLED] = updated.gyroEnabled
            prefs[Keys.GYRO_SENSITIVITY] = updated.gyroSensitivity
            prefs[Keys.MUTE_AUDIO] = updated.muteAudio
            prefs[Keys.PAUSE_BATTERY_SAVER] = updated.pauseOnBatterySaver
            prefs[Keys.PAUSE_LOW_BATTERY] = updated.pauseOnLowBattery
            prefs[Keys.PAUSE_LOCK_SCREEN] = updated.pauseOnLockScreen
            prefs[Keys.HIBERNATE_WHEN_HIDDEN] = updated.hibernateWhenHidden
            prefs[Keys.HAPTICS_ENABLED] = updated.hapticsEnabled
            prefs[Keys.DYNAMIC_COLOR] = updated.dynamicColorEnabled
            prefs[Keys.THEME_MODE] = updated.themeMode.name
            prefs[Keys.SYSTEM_COLOR_SYNC] = updated.systemColorSyncEnabled
            prefs[Keys.SYSTEM_COLOR_BACKEND] = updated.systemColorBackend.name
            prefs[Keys.MONET_COLOR_SPEC] = updated.monetColorSpec.name
            prefs[Keys.MONET_STYLE] = updated.monetStyle.name
            prefs[Keys.MONET_CHROMA_SCALE] = updated.monetChromaScale.coerceIn(0.5f, 2.0f)
            prefs[Keys.MONET_LIGHTNESS_BIAS] = updated.monetLightnessBias.coerceIn(-0.25f, 0.25f)
            prefs[Keys.MONET_USE_CUSTOM_SEED] = updated.monetUseCustomSeed
            prefs[Keys.MONET_CUSTOM_SEED_HEX] = updated.monetCustomSeedHex
            prefs[Keys.AUTO_CHECK_UPDATES] = updated.autoCheckUpdates
            prefs[Keys.LAST_UPDATE_CHECK_MS] = updated.lastUpdateCheckMs
        }
        WallpaperStateBus.emit(WallpaperCommand.SettingsChanged(updated))
    }

    suspend fun recordUpdateCheckTime(timestampMs: Long = System.currentTimeMillis()) {
        context.aliveSettingsStore.edit { prefs ->
            prefs[Keys.LAST_UPDATE_CHECK_MS] = timestampMs
        }
    }

    private suspend fun update(block: (androidx.datastore.preferences.core.MutablePreferences) -> Unit) {
        context.aliveSettingsStore.edit(block)
        WallpaperStateBus.emit(WallpaperCommand.ReloadActiveWallpaper)
    }
}
