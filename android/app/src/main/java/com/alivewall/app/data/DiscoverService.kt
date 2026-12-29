package com.alivewall.app.data

import android.content.Context
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.json.JSONArray
import java.io.File
import java.io.FileOutputStream
import java.net.HttpURLConnection
import java.net.URL
import java.util.UUID

data class DiscoverWallpaperEntry(
    val id: String,
    val title: String,
    val author: String = "Alive Tech Group",
    val description: String = "",
    val typeLabel: String = "WEB",
    val previewUrl: String? = null,
    val downloadUrl: String = "",
    val sizeLabel: String? = null,
    val tags: List<String> = emptyList()
)

data class DiscoverCatalogResult(
    val items: List<DiscoverWallpaperEntry>,
    val hasPublishedFeed: Boolean,
    val statusMessage: String
)

/**
 * Shared ecosystem constants and GitHub Discover catalog client
 * matching AliveWall for Windows (Alive-tech-group/AliveWalls).
 */
class DiscoverService(private val context: Context) {

    companion object {
        const val DEVELOPER_NAME = "Mas_7er"
        const val DEVELOPER_TELEGRAM_URL = "https://t.me/mas_7er"
        const val REPOSITORY_URL = "https://github.com/Alive-tech-group/AliveWalls"
        const val RELEASES_URL = "https://github.com/Alive-tech-group/AliveWalls/releases/tag/Stable"
        const val CATALOG_URL = "https://raw.githubusercontent.com/Alive-tech-group/AliveWalls/main/discover/wallpapers.json"
        const val ANDROID_MANIFEST_RAW_URL = "https://raw.githubusercontent.com/Alive-tech-group/AliveWalls/main/releases-android.txt"
        const val ANDROID_MANIFEST_ASSET_URL = "https://github.com/Alive-tech-group/AliveWalls/releases/download/Stable/releases-android.txt"
        const val DEFAULT_ANDROID_APK_URL = "https://github.com/Alive-tech-group/AliveWalls/releases/download/Stable/AliveWall-Android.apk"
    }

    suspend fun fetchCatalog(): DiscoverCatalogResult = withContext(Dispatchers.IO) {
        var conn: HttpURLConnection? = null
        try {
            conn = (URL(CATALOG_URL).openConnection() as HttpURLConnection).apply {
                connectTimeout = 12_000
                readTimeout = 12_000
                requestMethod = "GET"
                setRequestProperty("User-Agent", "AliveWall-Android/1.1.0 (+$REPOSITORY_URL)")
                setRequestProperty("Cache-Control", "no-cache")
            }

            val code = conn.responseCode
            if (code == HttpURLConnection.HTTP_NOT_FOUND) {
                return@withContext DiscoverCatalogResult(
                    items = emptyList(),
                    hasPublishedFeed = false,
                    statusMessage = "No packs published yet on Alive-tech-group/AliveWalls. Once discover/wallpapers.json is live, packs will appear here."
                )
            }
            if (code !in 200..299) {
                return@withContext DiscoverCatalogResult(
                    items = emptyList(),
                    hasPublishedFeed = false,
                    statusMessage = "Could not load catalog (HTTP $code)."
                )
            }

            val body = conn.inputStream.bufferedReader().use { it.readText() }
            val arr = JSONArray(body)
            val items = buildList {
                for (i in 0 until arr.length()) {
                    val o = arr.optJSONObject(i) ?: continue
                    val title = o.optString("title", "").ifBlank { continue }
                    val dl = o.optString("downloadUrl", "").ifBlank { continue }
                    val tagsArr = o.optJSONArray("tags")
                    val tags = if (tagsArr != null) {
                        List(tagsArr.length()) { idx -> tagsArr.optString(idx) }.filter { it.isNotBlank() }
                    } else emptyList()
                    add(
                        DiscoverWallpaperEntry(
                            id = o.optString("id", title),
                            title = title,
                            author = o.optString("author", "Alive Tech Group"),
                            description = o.optString("description", ""),
                            typeLabel = o.optString("typeLabel", "WEB"),
                            previewUrl = o.optString("previewUrl", "").ifBlank { null },
                            downloadUrl = dl,
                            sizeLabel = o.optString("sizeLabel", "").ifBlank { null },
                            tags = tags
                        )
                    )
                }
            }

            DiscoverCatalogResult(
                items = items,
                hasPublishedFeed = true,
                statusMessage = if (items.isNotEmpty()) "Loaded ${items.size} pack(s) from AliveWalls." else "Catalog is empty."
            )
        } catch (t: Throwable) {
            DiscoverCatalogResult(
                items = emptyList(),
                hasPublishedFeed = false,
                statusMessage = "Could not reach GitHub (${t.message ?: "offline"})."
            )
        } finally {
            conn?.disconnect()
        }
    }

    suspend fun downloadToCacheFile(entry: DiscoverWallpaperEntry): Result<File> = withContext(Dispatchers.IO) {
        val url = entry.downloadUrl.trim()
        if (!url.startsWith("https://", ignoreCase = true) && !url.startsWith("http://", ignoreCase = true)) {
            return@withContext Result.failure(IllegalArgumentException("Unsupported download URL"))
        }

        val cacheDir = File(context.cacheDir, "discover").apply { mkdirs() }
        val safeBase = entry.title.replace(Regex("[^a-zA-Z0-9_-]"), "_").take(36).ifBlank { "pack" }
        val ext = url.substringBefore('?').substringAfterLast('.', "zip").lowercase().let {
            if (it in setOf("zip", "mp4", "webm", "jpg", "jpeg", "png", "webp")) it else "zip"
        }
        val destFile = File(cacheDir, "${safeBase}_${UUID.randomUUID().toString().take(6)}.$ext")

        var conn: HttpURLConnection? = null
        try {
            conn = (URL(url).openConnection() as HttpURLConnection).apply {
                connectTimeout = 15_000
                readTimeout = 30_000
                instanceFollowRedirects = true
                setRequestProperty("User-Agent", "AliveWall-Android/1.1.0 (+$REPOSITORY_URL)")
            }
            if (conn.responseCode !in 200..299) {
                return@withContext Result.failure(IllegalStateException("Download failed (HTTP ${conn.responseCode})"))
            }
            conn.inputStream.buffered().use { src ->
                FileOutputStream(destFile).use { dst -> src.copyTo(dst) }
            }
            Result.success(destFile)
        } catch (t: Throwable) {
            destFile.delete()
            Result.failure(t)
        } finally {
            conn?.disconnect()
        }
    }
}
