package com.alivewall.app.data

import android.content.Context
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONObject
import java.io.File

class WallpaperRepository(private val context: Context) {

    private val libraryFile = File(context.filesDir, "library.json")
    val propsDir: File = File(context.filesDir, "wallpaper_props").apply { mkdirs() }
    val effectsDir: File = File(context.filesDir, "wallpaper_effects").apply { mkdirs() }
    val presetsDir: File = File(context.filesDir, "wallpaper_presets").apply { mkdirs() }
    val wallpapersRootDir: File = File(context.filesDir, "wallpapers").apply { mkdirs() }

    private val _wallpapers = MutableStateFlow<List<WallpaperItem>>(emptyList())
    val wallpapersFlow: StateFlow<List<WallpaperItem>> = _wallpapers.asStateFlow()

    suspend fun loadLibrary(): List<WallpaperItem> = withContext(Dispatchers.IO) {
        val all = readUserItems().sortedByDescending { it.createdAt }
        _wallpapers.value = all
        all
    }

    fun getAllWallpapersSnapshot(): List<WallpaperItem> {
        return _wallpapers.value.ifEmpty { readUserItems().sortedByDescending { it.createdAt } }
    }

    fun getWallpaperById(id: String): WallpaperItem? {
        if (id.isBlank()) return null
        val current = _wallpapers.value.ifEmpty { readUserItems() }
        return current.find { it.id == id }
    }

    suspend fun addUserWallpaper(item: WallpaperItem) = addUserWallpapers(listOf(item))

    suspend fun addUserWallpapers(items: List<WallpaperItem>) = withContext(Dispatchers.IO) {
        if (items.isEmpty()) return@withContext
        val currentUser = readUserItems().toMutableList()
        currentUser.addAll(0, items)
        writeUserItems(currentUser)
        _wallpapers.value = currentUser.sortedByDescending { it.createdAt }
    }

    suspend fun updateThumbnail(wallpaperId: String, thumbnailPath: String) = withContext(Dispatchers.IO) {
        val currentUser = readUserItems().toMutableList()
        val idx = currentUser.indexOfFirst { it.id == wallpaperId }
        if (idx < 0) return@withContext
        currentUser[idx] = currentUser[idx].copy(thumbnailPath = thumbnailPath)
        writeUserItems(currentUser)
        _wallpapers.value = currentUser.sortedByDescending { it.createdAt }
    }

    suspend fun deleteWallpaper(id: String): Boolean = withContext(Dispatchers.IO) {
        val currentUser = readUserItems().toMutableList()
        val target = currentUser.find { it.id == id } ?: return@withContext false
        currentUser.remove(target)
        writeUserItems(currentUser)

        if (target.type == WallpaperType.LOCAL_WEB ||
            target.type == WallpaperType.LOCAL_VIDEO ||
            target.type == WallpaperType.LOCAL_IMAGE
        ) {
            val folderSegment = target.sourcePath.substringBefore('/', "")
            if (folderSegment.isNotBlank() && !folderSegment.contains("..")) {
                val dir = File(wallpapersRootDir, folderSegment)
                if (dir.canonicalPath.startsWith(wallpapersRootDir.canonicalPath) && dir.exists()) {
                    dir.deleteRecursively()
                }
            }
        }
        getSavedPropsFile(id).takeIf { it.exists() }?.delete()
        getSavedEffectsFile(id).takeIf { it.exists() }?.delete()
        getSavedPresetsFile(id).takeIf { it.exists() }?.delete()

        _wallpapers.value = currentUser.sortedByDescending { it.createdAt }
        true
    }

    suspend fun loadPropertiesFor(item: WallpaperItem): List<LivelyProperty> = withContext(Dispatchers.IO) {
        if (!item.hasLivelyProperties || item.propertiesPath.isNullOrBlank()) {
            return@withContext emptyList()
        }
        val baseJson = runCatching {
            if (item.type == WallpaperType.LOCAL_WEB) {
                val f = File(wallpapersRootDir, item.propertiesPath)
                if (f.exists()) f.readText() else ""
            } else {
                ""
            }
        }.getOrDefault("")

        val defaults = LivelyPropertiesParser.parse(baseJson)
        if (defaults.isEmpty()) return@withContext emptyList()

        val savedFile = getSavedPropsFile(item.id)
        val overridesJson = if (savedFile.exists()) savedFile.readText() else null
        LivelyPropertiesParser.applyOverrides(defaults, overridesJson)
    }

    suspend fun savePropertyValues(wallpaperId: String, props: List<LivelyProperty>) = withContext(Dispatchers.IO) {
        getSavedPropsFile(wallpaperId).writeText(LivelyPropertiesParser.encodeOverrides(props))
    }

    suspend fun resetPropertyValues(wallpaperId: String) = withContext(Dispatchers.IO) {
        val savedFile = getSavedPropsFile(wallpaperId)
        if (savedFile.exists()) savedFile.delete()
    }

    suspend fun loadEffectsFor(wallpaperId: String): WallpaperVisualEffects = withContext(Dispatchers.IO) {
        val file = getSavedEffectsFile(wallpaperId)
        if (!file.exists()) return@withContext WallpaperVisualEffects()
        runCatching {
            val o = JSONObject(file.readText())
            WallpaperVisualEffects(
                blurRadius = o.optDouble("blurRadius", 0.0).toFloat().coerceIn(0f, 24f),
                dimPercent = o.optInt("dimPercent", 0).coerceIn(0, 80)
            )
        }.getOrDefault(WallpaperVisualEffects())
    }

    suspend fun saveEffectsFor(wallpaperId: String, effects: WallpaperVisualEffects) = withContext(Dispatchers.IO) {
        val o = JSONObject().apply {
            put("blurRadius", effects.blurRadius.coerceIn(0f, 24f).toDouble())
            put("dimPercent", effects.dimPercent.coerceIn(0, 80))
        }
        getSavedEffectsFile(wallpaperId).writeText(o.toString())
    }

    suspend fun loadPresetsFor(wallpaperId: String): List<WallpaperPreset> = withContext(Dispatchers.IO) {
        val file = getSavedPresetsFile(wallpaperId)
        if (!file.exists()) return@withContext emptyList()
        runCatching {
            val arr = JSONArray(file.readText())
            buildList {
                for (i in 0 until arr.length()) {
                    val o = arr.optJSONObject(i) ?: continue
                    val name = o.optString("name", "").ifBlank { continue }
                    add(
                        WallpaperPreset(
                            name = name,
                            propertiesJson = o.optString("propertiesJson", "").ifBlank { null },
                            blurRadius = o.optDouble("blurRadius", 0.0).toFloat().coerceIn(0f, 24f),
                            dimPercent = o.optInt("dimPercent", 0).coerceIn(0, 80)
                        )
                    )
                }
            }
        }.getOrDefault(emptyList())
    }

    suspend fun savePresetFor(wallpaperId: String, preset: WallpaperPreset): List<WallpaperPreset> = withContext(Dispatchers.IO) {
        val list = loadPresetsFor(wallpaperId).filterNot { it.name.equals(preset.name, ignoreCase = true) }.toMutableList()
        list.add(0, preset)
        writePresets(wallpaperId, list)
        list
    }

    suspend fun deletePresetFor(wallpaperId: String, presetName: String): List<WallpaperPreset> = withContext(Dispatchers.IO) {
        val list = loadPresetsFor(wallpaperId).filterNot { it.name.equals(presetName, ignoreCase = true) }
        writePresets(wallpaperId, list)
        list
    }

    private fun writePresets(wallpaperId: String, list: List<WallpaperPreset>) {
        val arr = JSONArray()
        for (p in list) {
            arr.put(
                JSONObject().apply {
                    put("name", p.name)
                    put("propertiesJson", p.propertiesJson ?: "")
                    put("blurRadius", p.blurRadius.toDouble())
                    put("dimPercent", p.dimPercent)
                }
            )
        }
        getSavedPresetsFile(wallpaperId).writeText(arr.toString())
    }

    fun getSavedPropsFile(wallpaperId: String): File = File(propsDir, "${safeId(wallpaperId)}.json")
    fun getSavedEffectsFile(wallpaperId: String): File = File(effectsDir, "${safeId(wallpaperId)}.json")
    fun getSavedPresetsFile(wallpaperId: String): File = File(presetsDir, "${safeId(wallpaperId)}.json")

    fun resolveLocalFile(item: WallpaperItem): File? {
        if (item.type != WallpaperType.LOCAL_VIDEO && item.type != WallpaperType.LOCAL_IMAGE) return null
        val f = File(wallpapersRootDir, item.sourcePath)
        return if (f.exists()) f else null
    }

    fun resolveLocalVideoFile(item: WallpaperItem): File? =
        if (item.type == WallpaperType.LOCAL_VIDEO) resolveLocalFile(item) else null

    fun resolveLocalImageFile(item: WallpaperItem): File? =
        if (item.type == WallpaperType.LOCAL_IMAGE) resolveLocalFile(item) else null

    private fun readUserItems(): List<WallpaperItem> {
        if (!libraryFile.exists()) return emptyList()
        return runCatching {
            val arr = JSONArray(libraryFile.readText())
            buildList {
                for (i in 0 until arr.length()) {
                    val o = arr.optJSONObject(i) ?: continue
                    val typeName = o.optString("type", WallpaperType.LOCAL_WEB.name)
                    if (typeName == "BUILTIN_WEB") continue
                    val type = runCatching {
                        WallpaperType.valueOf(typeName)
                    }.getOrDefault(WallpaperType.LOCAL_WEB)
                    add(
                        WallpaperItem(
                            id = o.getString("id"),
                            title = o.optString("title", "Untitled"),
                            author = o.optString("author", "Imported"),
                            description = o.optString("description", ""),
                            type = type,
                            sourcePath = o.getString("sourcePath"),
                            thumbnailPath = o.optString("thumbnailPath", "").ifBlank { null },
                            hasLivelyProperties = o.optBoolean("hasLivelyProperties", false),
                            propertiesPath = o.optString("propertiesPath", "").ifBlank { null },
                            accentHex = o.optString("accentHex", "#8B9BFF"),
                            createdAt = o.optLong("createdAt", System.currentTimeMillis())
                        )
                    )
                }
            }
        }.getOrDefault(emptyList())
    }

    private fun writeUserItems(items: List<WallpaperItem>) {
        val arr = JSONArray()
        for (item in items) {
            arr.put(
                JSONObject().apply {
                    put("id", item.id)
                    put("title", item.title)
                    put("author", item.author)
                    put("description", item.description)
                    put("type", item.type.name)
                    put("sourcePath", item.sourcePath)
                    put("thumbnailPath", item.thumbnailPath ?: "")
                    put("hasLivelyProperties", item.hasLivelyProperties)
                    put("propertiesPath", item.propertiesPath ?: "")
                    put("accentHex", item.accentHex)
                    put("createdAt", item.createdAt)
                }
            )
        }
        libraryFile.writeText(arr.toString())
    }

    fun safeId(id: String): String = id.replace(Regex("[^a-zA-Z0-9_-]"), "_")
}
