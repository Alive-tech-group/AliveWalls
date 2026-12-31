package com.alivewall.app.data

import android.content.Context
import android.graphics.Bitmap
import android.graphics.ImageDecoder
import android.media.MediaMetadataRetriever
import android.net.Uri
import android.provider.OpenableColumns
import androidx.documentfile.provider.DocumentFile
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.io.FileInputStream
import java.io.FileOutputStream
import java.io.InputStream
import java.util.UUID
import java.util.zip.ZipEntry
import java.util.zip.ZipInputStream
import java.util.zip.ZipOutputStream
import kotlin.math.max
import kotlin.math.roundToInt

data class LivelyInfoMetadata(
    val title: String? = null,
    val author: String? = null,
    val description: String? = null,
    val fileName: String? = null,
    val thumbnail: String? = null
)

data class BundleEntry(
    val title: String,
    val author: String,
    val description: String,
    val type: WallpaperType,
    val sourcePath: String,
    val thumbnailRelPath: String? = null,
    val hasLivelyProperties: Boolean = false,
    val propertiesPath: String? = null,
    val propsFileName: String? = null,
    val accentHex: String = "#3F5AA9"
)

enum class ArchiveKind {
    ALIVEWALL_BACKUP,
    MULTI_ZIP_BUNDLE,
    MULTI_FOLDER_WEB,
    SINGLE_WEB,
    MEDIA_PACK,
    EMPTY
}

object ImportUtils {
    val IMAGE_EXTENSIONS = setOf("jpg", "jpeg", "png", "webp", "heic", "heif")
    val VIDEO_EXTENSIONS = setOf("mp4", "webm", "mkv", "mov")
    const val BUNDLE_MANIFEST_NAME = "alivewall_bundle.json"

    fun isImageFileName(name: String): Boolean =
        name.substringAfterLast('.', "").lowercase() in IMAGE_EXTENSIONS

    fun isVideoFileName(name: String): Boolean =
        name.substringAfterLast('.', "").lowercase() in VIDEO_EXTENSIONS

    fun isJunkEntry(entryName: String): Boolean {
        val norm = entryName.replace('\\', '/')
        return norm.startsWith("__MACOSX/") ||
            norm.contains("/__MACOSX/") ||
            norm.endsWith(".DS_Store") ||
            norm.endsWith("/Thumbs.db")
    }

    /**
     * Checks that extracting [entryName] into [destDir] cannot escape [destDir] (zip-slip protection).
     */
    fun isSafeZipPath(destDir: File, entryName: String): Boolean {
        if (entryName.isBlank()) return false
        val destCanonical = destDir.canonicalFile
        val targetCanonical = File(destCanonical, entryName).canonicalFile
        return targetCanonical.path == destCanonical.path ||
            targetCanonical.path.startsWith(destCanonical.path + File.separator)
    }

    fun unwrapSingleRootDir(rootDir: File): File {
        var current = rootDir
        while (true) {
            val entries = current.listFiles()?.filter { it.name != "__MACOSX" && it.name != ".DS_Store" }.orEmpty()
            if (entries.size == 1 && entries.first().isDirectory) {
                current = entries.first()
            } else {
                break
            }
        }
        return current
    }

    fun classifyStagedArchive(rootDir: File): ArchiveKind {
        val contentRoot = unwrapSingleRootDir(rootDir)
        if (File(contentRoot, BUNDLE_MANIFEST_NAME).isFile) {
            return ArchiveKind.ALIVEWALL_BACKUP
        }
        if (File(contentRoot, "LivelyInfo.json").isFile ||
            File(contentRoot, "index.html").isFile ||
            File(contentRoot, "index.htm").isFile
        ) {
            return ArchiveKind.SINGLE_WEB
        }
        val weProjectFile = File(contentRoot, "project.json")
        if (weProjectFile.isFile) {
            val weMeta = parseWallpaperEngineProject(runCatching { weProjectFile.readText() }.getOrDefault(""))
            if (findEntryHtml(contentRoot, weMeta.fileName) != null) {
                return ArchiveKind.SINGLE_WEB
            }
        }
        val hasNestedZip = contentRoot.walkTopDown()
            .any { it.isFile && it.extension.equals("zip", ignoreCase = true) }
        if (hasNestedZip) {
            return ArchiveKind.MULTI_ZIP_BUNDLE
        }
        val subDirs = contentRoot.listFiles()?.filter { it.isDirectory && it.name != "__MACOSX" }.orEmpty()
        val webFolderCount = subDirs.count { sub ->
            val weFile = File(sub, "project.json").takeIf { it.isFile }
                ?.let { parseWallpaperEngineProject(runCatching { it.readText() }.getOrDefault("")).fileName }
            findEntryHtml(sub, weFile) != null
        }
        if (webFolderCount >= 2) {
            return ArchiveKind.MULTI_FOLDER_WEB
        }
        if (findEntryHtml(contentRoot, null) != null) {
            return ArchiveKind.SINGLE_WEB
        }
        val hasMedia = contentRoot.walkTopDown()
            .any { it.isFile && (isImageFileName(it.name) || isVideoFileName(it.name)) }
        if (hasMedia) {
            return ArchiveKind.MEDIA_PACK
        }
        return ArchiveKind.EMPTY
    }

    fun parseLivelyInfo(jsonText: String): LivelyInfoMetadata {
        val obj = runCatching { JSONObject(jsonText) }.getOrNull() ?: return LivelyInfoMetadata()
        return LivelyInfoMetadata(
            title = obj.optString("Title").ifBlank { null },
            author = obj.optString("Author").ifBlank { null },
            description = obj.optString("Desc").ifBlank { null },
            fileName = obj.optString("FileName").ifBlank { null },
            thumbnail = obj.optString("Thumbnail").ifBlank { null }
        )
    }

    fun parseWallpaperEngineProject(jsonText: String): LivelyInfoMetadata {
        val obj = runCatching { JSONObject(jsonText) }.getOrNull() ?: return LivelyInfoMetadata()
        return LivelyInfoMetadata(
            title = obj.optString("title").ifBlank { null },
            author = obj.optString("author").ifBlank { "Wallpaper Engine" },
            description = obj.optString("description").ifBlank { null },
            fileName = obj.optString("file").ifBlank { null },
            thumbnail = obj.optString("preview").ifBlank { null }
        )
    }

    fun buildBackupManifestJson(entries: List<BundleEntry>): String {
        val root = JSONObject()
        root.put("format", "alivewall_bundle")
        root.put("version", 1)
        root.put("exportedAt", System.currentTimeMillis())
        val arr = JSONArray()
        for (e in entries) {
            arr.put(
                JSONObject().apply {
                    put("title", e.title)
                    put("author", e.author)
                    put("description", e.description)
                    put("type", e.type.name)
                    put("sourcePath", e.sourcePath)
                    put("thumbnailRelPath", e.thumbnailRelPath ?: "")
                    put("hasLivelyProperties", e.hasLivelyProperties)
                    put("propertiesPath", e.propertiesPath ?: "")
                    put("propsFileName", e.propsFileName ?: "")
                    put("accentHex", e.accentHex)
                }
            )
        }
        root.put("items", arr)
        return root.toString(2)
    }

    fun parseBackupManifestJson(jsonText: String): List<BundleEntry> {
        val root = runCatching { JSONObject(jsonText) }.getOrNull() ?: return emptyList()
        val arr = root.optJSONArray("items") ?: return emptyList()
        return buildList {
            for (i in 0 until arr.length()) {
                val o = arr.optJSONObject(i) ?: continue
                val typeName = o.optString("type", WallpaperType.LOCAL_WEB.name)
                val type = runCatching { WallpaperType.valueOf(typeName) }.getOrNull() ?: continue
                val source = o.optString("sourcePath", "").ifBlank { continue }
                add(
                    BundleEntry(
                        title = o.optString("title", "Untitled"),
                        author = o.optString("author", "Imported"),
                        description = o.optString("description", ""),
                        type = type,
                        sourcePath = source,
                        thumbnailRelPath = o.optString("thumbnailRelPath", "").ifBlank { null },
                        hasLivelyProperties = o.optBoolean("hasLivelyProperties", false),
                        propertiesPath = o.optString("propertiesPath", "").ifBlank { null },
                        propsFileName = o.optString("propsFileName", "").ifBlank { null },
                        accentHex = o.optString("accentHex", "#3F5AA9")
                    )
                )
            }
        }
    }

    fun findEntryHtml(rootDir: File, preferredFileName: String?): File? {
        if (!preferredFileName.isNullOrBlank()) {
            val clean = preferredFileName.trimStart('/', '\\')
            val candidate = File(rootDir, clean)
            if (candidate.exists() && candidate.isFile && candidate.extension.lowercase() in setOf("html", "htm")) {
                return candidate
            }
        }
        val rootIndex = File(rootDir, "index.html")
        if (rootIndex.exists() && rootIndex.isFile) return rootIndex

        val rootHtm = File(rootDir, "index.htm")
        if (rootHtm.exists() && rootHtm.isFile) return rootHtm

        val allHtml = rootDir.walkTopDown()
            .filter { it.isFile && it.extension.lowercase() in setOf("html", "htm") }
            .sortedWith(
                compareBy(
                    { it.relativeTo(rootDir).path.count { ch -> ch == File.separatorChar } },
                    { it.name != "index.html" },
                    { it.name }
                )
            )
            .toList()
        return allHtml.firstOrNull()
    }

    fun normalizeWebUrl(raw: String): String? {
        val trimmed = raw.trim()
        if (trimmed.isBlank()) return null
        val withScheme = if (trimmed.startsWith("http://", ignoreCase = true) || trimmed.startsWith("https://", ignoreCase = true)) {
            trimmed
        } else {
            "https://$trimmed"
        }
        if (!withScheme.contains('.')) return null

        // Auto-convert YouTube watch / short / youtu.be URLs into clean fullscreen looping embed
        val ytWatch = Regex("""(?:https?://)?(?:www\.|m\.)?youtube\.com/watch\?.*?v=([A-Za-z0-9_-]{6,})""", RegexOption.IGNORE_CASE)
        val ytShort = Regex("""(?:https?://)?(?:www\.|m\.)?youtube\.com/shorts/([A-Za-z0-9_-]{6,})""", RegexOption.IGNORE_CASE)
        val ytBe = Regex("""(?:https?://)?youtu\.be/([A-Za-z0-9_-]{6,})""", RegexOption.IGNORE_CASE)
        val ytId = ytWatch.find(withScheme)?.groupValues?.get(1)
            ?: ytShort.find(withScheme)?.groupValues?.get(1)
            ?: ytBe.find(withScheme)?.groupValues?.get(1)
        if (ytId != null) {
            return "https://www.youtube.com/embed/$ytId?autoplay=1&mute=1&loop=1&playlist=$ytId&controls=0&rel=0"
        }

        // Auto-convert Shadertoy view URLs into chromeless fullscreen embed
        val stMatch = Regex("""(?:https?://)?(?:www\.)?shadertoy\.com/view/([A-Za-z0-9]+)""", RegexOption.IGNORE_CASE)
            .find(withScheme)
        if (stMatch != null) {
            val id = stMatch.groupValues[1]
            return "https://www.shadertoy.com/embed/$id?gui=false&t=10&paused=false&muted=true"
        }

        return withScheme
    }
}

class WallpaperImporter(
    private val context: Context,
    private val repository: WallpaperRepository
) {
    private val accentPalette = listOf("#3F5AA9", "#5C6BC0", "#26A69A", "#7E57C2", "#42A5F5", "#78909C")

    suspend fun importZipFile(file: File, fallbackTitle: String): Result<List<WallpaperItem>> = withContext(Dispatchers.IO) {
        val stageDir = File(context.cacheDir, "alive_stage_${UUID.randomUUID()}").apply { mkdirs() }
        try {
            val extracted = FileInputStream(file).use { extractZipStreamToDir(it, stageDir) }
            if (extracted == 0) {
                return@withContext Result.failure(IllegalStateException("ZIP archive is empty"))
            }
            val imported = processStagedDirectory(stageDir, fallbackTitle, depth = 0)
            if (imported.isEmpty()) {
                return@withContext Result.failure(
                    IllegalStateException("No supported wallpapers found inside archive")
                )
            }
            repository.addUserWallpapers(imported)
            Result.success(imported)
        } catch (t: Throwable) {
            Result.failure(t)
        } finally {
            stageDir.deleteRecursively()
        }
    }

    /**
     * Smart importer: detects AliveWall backups, multi-ZIP packs, multi-folder web packs,
     * media packs (photos/videos), or a single Lively/web ZIP.
     */
    suspend fun importZip(uri: Uri): Result<List<WallpaperItem>> = withContext(Dispatchers.IO) {
        val stageDir = File(context.cacheDir, "alive_stage_${UUID.randomUUID()}").apply { mkdirs() }
        try {
            val input = context.contentResolver.openInputStream(uri)
                ?: return@withContext Result.failure(IllegalStateException("Could not open ZIP file"))

            val extracted = input.use { extractZipStreamToDir(it, stageDir) }
            if (extracted == 0) {
                return@withContext Result.failure(IllegalStateException("ZIP archive is empty"))
            }

            val fallbackTitle = queryDisplayName(uri)
                ?.removeSuffix(".zip")
                ?.removeSuffix(".ZIP")
                ?.ifBlank { "Imported Web" } ?: "Imported Web"

            val imported = processStagedDirectory(stageDir, fallbackTitle, depth = 0)
            if (imported.isEmpty()) {
                return@withContext Result.failure(
                    IllegalStateException("No supported wallpapers found inside archive")
                )
            }
            repository.addUserWallpapers(imported)
            Result.success(imported)
        } catch (t: Throwable) {
            Result.failure(t)
        } finally {
            stageDir.deleteRecursively()
        }
    }

    /**
     * Exports ALL installed wallpapers (files, thumbnails, URLs, metadata, and saved LivelyProperties)
     * into a single portable ZIP backup written to [destUri].
     */
    suspend fun exportAllToZip(destUri: Uri): Result<Int> = withContext(Dispatchers.IO) {
        val items = repository.loadLibrary()
        if (items.isEmpty()) {
            return@withContext Result.failure(IllegalStateException("No wallpapers installed to export"))
        }

        val outStream = context.contentResolver.openOutputStream(destUri)
            ?: return@withContext Result.failure(IllegalStateException("Could not create backup file"))

        val bundleEntries = mutableListOf<BundleEntry>()
        val exportedFolders = mutableSetOf<String>()

        outStream.buffered().use { raw ->
            ZipOutputStream(raw).use { zos ->
                for (item in items) {
                    var thumbRel: String? = null
                    if (!item.thumbnailPath.isNullOrBlank()) {
                        val thumbFile = File(item.thumbnailPath)
                        if (thumbFile.exists() && thumbFile.canonicalPath.startsWith(repository.wallpapersRootDir.canonicalPath)) {
                            thumbRel = thumbFile.relativeTo(repository.wallpapersRootDir).path.replace(File.separatorChar, '/')
                        }
                    }

                    if (item.type == WallpaperType.LOCAL_WEB ||
                        item.type == WallpaperType.LOCAL_VIDEO ||
                        item.type == WallpaperType.LOCAL_IMAGE
                    ) {
                        val folderSegment = item.sourcePath.substringBefore('/', "")
                        if (folderSegment.isNotBlank() && !folderSegment.contains("..") && exportedFolders.add(folderSegment)) {
                            val dir = File(repository.wallpapersRootDir, folderSegment)
                            if (dir.exists() && dir.isDirectory && dir.canonicalPath.startsWith(repository.wallpapersRootDir.canonicalPath)) {
                                addDirectoryToZip(dir, "wallpapers/$folderSegment", zos)
                            }
                        }
                    }

                    var propsFileName: String? = null
                    val savedProps = repository.getSavedPropsFile(item.id)
                    if (savedProps.exists() && savedProps.isFile) {
                        propsFileName = savedProps.name
                        addFileToZip(savedProps, "props/$propsFileName", zos)
                    }

                    bundleEntries.add(
                        BundleEntry(
                            title = item.title,
                            author = item.author,
                            description = item.description,
                            type = item.type,
                            sourcePath = item.sourcePath,
                            thumbnailRelPath = thumbRel,
                            hasLivelyProperties = item.hasLivelyProperties,
                            propertiesPath = item.propertiesPath,
                            propsFileName = propsFileName,
                            accentHex = item.accentHex
                        )
                    )
                }

                val manifestBytes = ImportUtils.buildBackupManifestJson(bundleEntries).toByteArray(Charsets.UTF_8)
                zos.putNextEntry(ZipEntry(ImportUtils.BUNDLE_MANIFEST_NAME))
                zos.write(manifestBytes)
                zos.closeEntry()
            }
        }

        Result.success(bundleEntries.size)
    }

    suspend fun importFolder(treeUri: Uri): Result<WallpaperItem> = withContext(Dispatchers.IO) {
        val id = "local_${UUID.randomUUID().toString().take(8)}"
        val destDir = File(repository.wallpapersRootDir, id).apply { mkdirs() }
        try {
            val rootDoc = DocumentFile.fromTreeUri(context, treeUri)
                ?: return@withContext Result.failure(IllegalStateException("Could not access selected folder"))

            copyDocumentTree(rootDoc, destDir)

            val fallbackTitle = rootDoc.name?.ifBlank { "Imported Folder" } ?: "Imported Folder"
            val item = finalizeWebPackage(id, destDir, fallbackTitle)
            repository.addUserWallpaper(item)
            Result.success(item)
        } catch (t: Throwable) {
            destDir.deleteRecursively()
            Result.failure(t)
        }
    }

    suspend fun importVideo(uri: Uri): Result<WallpaperItem> = withContext(Dispatchers.IO) {
        val rawName = queryDisplayName(uri) ?: "video.mp4"
        val input = context.contentResolver.openInputStream(uri)
            ?: return@withContext Result.failure(IllegalStateException("Could not open video file"))
        val tempFile = File(context.cacheDir, "vid_${UUID.randomUUID()}_${rawName.substringAfterLast('/')}")
        try {
            input.use { src ->
                FileOutputStream(tempFile).use { dst -> src.copyTo(dst) }
            }
            val item = importVideoFile(tempFile, rawName)
            repository.addUserWallpaper(item)
            Result.success(item)
        } catch (t: Throwable) {
            Result.failure(t)
        } finally {
            tempFile.delete()
        }
    }

    suspend fun importImage(uri: Uri): Result<WallpaperItem> = withContext(Dispatchers.IO) {
        val rawName = queryDisplayName(uri) ?: "photo.jpg"
        val input = context.contentResolver.openInputStream(uri)
            ?: return@withContext Result.failure(IllegalStateException("Could not open image file"))
        val tempFile = File(context.cacheDir, "img_${UUID.randomUUID()}_${rawName.substringAfterLast('/')}")
        try {
            input.use { src ->
                FileOutputStream(tempFile).use { dst -> src.copyTo(dst) }
            }
            val item = importImageFile(tempFile, rawName)
            repository.addUserWallpaper(item)
            Result.success(item)
        } catch (t: Throwable) {
            Result.failure(t)
        } finally {
            tempFile.delete()
        }
    }

    suspend fun addWebUrl(title: String, rawUrl: String): Result<WallpaperItem> = withContext(Dispatchers.IO) {
        val normalized = ImportUtils.normalizeWebUrl(rawUrl)
            ?: return@withContext Result.failure(IllegalArgumentException("Please enter a valid web URL"))
        val cleanTitle = title.trim().ifBlank {
            Uri.parse(normalized).host ?: "Web Wallpaper"
        }
        val item = WallpaperItem(
            id = "url_${UUID.randomUUID().toString().take(8)}",
            title = cleanTitle,
            author = Uri.parse(normalized).host ?: "Web",
            description = normalized,
            type = WallpaperType.WEB_URL,
            sourcePath = normalized,
            hasLivelyProperties = false,
            accentHex = accentPalette.random()
        )
        repository.addUserWallpaper(item)
        Result.success(item)
    }

    private fun processStagedDirectory(stageDir: File, fallbackTitle: String, depth: Int): List<WallpaperItem> {
        val contentRoot = ImportUtils.unwrapSingleRootDir(stageDir)
        return when (ImportUtils.classifyStagedArchive(stageDir)) {
            ArchiveKind.ALIVEWALL_BACKUP -> importBackupFromDir(contentRoot)

            ArchiveKind.SINGLE_WEB -> listOfNotNull(
                runCatching { importWebDirectory(contentRoot, fallbackTitle) }.getOrNull()
            )

            ArchiveKind.MULTI_FOLDER_WEB -> {
                val results = mutableListOf<WallpaperItem>()
                val subDirs = contentRoot.listFiles()?.filter { it.isDirectory && it.name != "__MACOSX" }.orEmpty()
                for (dir in subDirs) {
                    if (ImportUtils.findEntryHtml(dir, null) != null) {
                        runCatching { importWebDirectory(dir, dir.name) }.getOrNull()?.let(results::add)
                    }
                }
                results
            }

            ArchiveKind.MULTI_ZIP_BUNDLE -> {
                val results = mutableListOf<WallpaperItem>()
                if (depth < 2) {
                    val nestedZips = contentRoot.walkTopDown()
                        .filter { it.isFile && it.extension.equals("zip", ignoreCase = true) && !ImportUtils.isJunkEntry(it.path) }
                        .sortedBy { it.name.lowercase() }
                        .toList()
                    for (zipFile in nestedZips) {
                        val subStage = File(context.cacheDir, "alive_sub_${UUID.randomUUID()}").apply { mkdirs() }
                        try {
                            val count = FileInputStream(zipFile).use { extractZipStreamToDir(it, subStage) }
                            if (count > 0) {
                                val nestedTitle = zipFile.nameWithoutExtension.ifBlank { "Imported Web" }
                                results.addAll(processStagedDirectory(subStage, nestedTitle, depth + 1))
                            }
                        } catch (_: Throwable) {
                            // Skip invalid nested archive so the rest of the bundle still imports
                        } finally {
                            subStage.deleteRecursively()
                        }
                    }
                }

                // Also import any standalone images/videos sitting beside the nested ZIPs
                val siblingMedia = contentRoot.walkTopDown()
                    .filter {
                        it.isFile &&
                            !ImportUtils.isJunkEntry(it.relativeTo(contentRoot).path) &&
                            (ImportUtils.isImageFileName(it.name) || ImportUtils.isVideoFileName(it.name))
                    }
                    .sortedBy { it.name.lowercase() }
                    .toList()
                for (media in siblingMedia) {
                    runCatching {
                        if (ImportUtils.isImageFileName(media.name)) importImageFile(media, media.name)
                        else importVideoFile(media, media.name)
                    }.getOrNull()?.let(results::add)
                }

                // Also import any sibling web folders (top-level only)
                val siblingDirs = contentRoot.listFiles()?.filter { it.isDirectory && it.name != "__MACOSX" }.orEmpty()
                for (dir in siblingDirs) {
                    val containsZip = dir.walkTopDown().any { it.isFile && it.extension.equals("zip", ignoreCase = true) }
                    if (!containsZip && ImportUtils.findEntryHtml(dir, null) != null) {
                        runCatching { importWebDirectory(dir, dir.name) }.getOrNull()?.let(results::add)
                    }
                }
                results
            }

            ArchiveKind.MEDIA_PACK -> {
                val results = mutableListOf<WallpaperItem>()
                val mediaFiles = contentRoot.walkTopDown()
                    .filter {
                        it.isFile &&
                            !ImportUtils.isJunkEntry(it.relativeTo(contentRoot).path) &&
                            (ImportUtils.isImageFileName(it.name) || ImportUtils.isVideoFileName(it.name))
                    }
                    .sortedBy { it.name.lowercase() }
                    .toList()
                for (media in mediaFiles) {
                    runCatching {
                        if (ImportUtils.isImageFileName(media.name)) importImageFile(media, media.name)
                        else importVideoFile(media, media.name)
                    }.getOrNull()?.let(results::add)
                }
                results
            }

            ArchiveKind.EMPTY -> emptyList()
        }
    }

    private fun importBackupFromDir(contentRoot: File): List<WallpaperItem> {
        val manifestFile = File(contentRoot, ImportUtils.BUNDLE_MANIFEST_NAME)
        val entries = ImportUtils.parseBackupManifestJson(manifestFile.readText())
        if (entries.isEmpty()) return emptyList()

        val imported = mutableListOf<WallpaperItem>()
        val folderRemap = mutableMapOf<String, String>()
        val baseTime = System.currentTimeMillis()

        entries.forEachIndexed { idx, entry ->
            try {
                val newId = "${entry.type.name.lowercase().substringAfter("local_")}_${UUID.randomUUID().toString().take(8)}"
                var newSourcePath = entry.sourcePath
                var newThumbPath: String? = null
                var newPropsPath = entry.propertiesPath

                if (entry.type != WallpaperType.WEB_URL) {
                    val oldFolder = entry.sourcePath.substringBefore('/', "")
                    if (oldFolder.isBlank() || oldFolder.contains("..")) return@forEachIndexed
                    val mappedFolder = folderRemap.getOrPut(oldFolder) {
                        val srcFolder = File(contentRoot, "wallpapers/$oldFolder")
                        if (!srcFolder.exists() || !srcFolder.isDirectory) {
                            return@forEachIndexed
                        }
                        val dstFolder = File(repository.wallpapersRootDir, newId)
                        srcFolder.copyRecursively(dstFolder, overwrite = true)
                        newId
                    }

                    val relAfterOldFolder = entry.sourcePath.substringAfter('/', "")
                    newSourcePath = if (relAfterOldFolder.isNotBlank()) "$mappedFolder/$relAfterOldFolder" else mappedFolder

                    if (!entry.thumbnailRelPath.isNullOrBlank()) {
                        val thumbOldFolder = entry.thumbnailRelPath.substringBefore('/', "")
                        val thumbRest = entry.thumbnailRelPath.substringAfter('/', "")
                        if (thumbOldFolder == oldFolder && thumbRest.isNotBlank()) {
                            val candidate = File(repository.wallpapersRootDir, "$mappedFolder/$thumbRest")
                            if (candidate.exists()) newThumbPath = candidate.absolutePath
                        }
                    }

                    if (!entry.propertiesPath.isNullOrBlank()) {
                        val propOldFolder = entry.propertiesPath.substringBefore('/', "")
                        val propRest = entry.propertiesPath.substringAfter('/', "")
                        if (propOldFolder == oldFolder && propRest.isNotBlank()) {
                            newPropsPath = "$mappedFolder/$propRest"
                        }
                    }
                }

                if (!entry.propsFileName.isNullOrBlank() && !entry.propsFileName.contains('/') && !entry.propsFileName.contains("..")) {
                    val srcProp = File(contentRoot, "props/${entry.propsFileName}")
                    if (srcProp.exists() && srcProp.isFile) {
                        srcProp.copyTo(repository.getSavedPropsFile(newId), overwrite = true)
                    }
                }

                imported.add(
                    WallpaperItem(
                        id = newId,
                        title = entry.title,
                        author = entry.author,
                        description = entry.description,
                        type = entry.type,
                        sourcePath = newSourcePath,
                        thumbnailPath = newThumbPath,
                        hasLivelyProperties = entry.hasLivelyProperties && !newPropsPath.isNullOrBlank(),
                        propertiesPath = newPropsPath,
                        accentHex = entry.accentHex,
                        createdAt = baseTime - idx // Preserve backup ordering
                    )
                )
            } catch (_: Throwable) {
                // Skip individual corrupted entry while restoring the rest
            }
        }
        return imported
    }

    private fun importWebDirectory(srcDir: File, fallbackTitle: String): WallpaperItem {
        val id = "local_${UUID.randomUUID().toString().take(8)}"
        val destDir = File(repository.wallpapersRootDir, id).apply { mkdirs() }
        return try {
            srcDir.copyRecursively(destDir, overwrite = true)
            finalizeWebPackage(id, destDir, fallbackTitle)
        } catch (t: Throwable) {
            destDir.deleteRecursively()
            throw t
        }
    }

    private fun importVideoFile(srcFile: File, rawName: String): WallpaperItem {
        val id = "video_${UUID.randomUUID().toString().take(8)}"
        val destDir = File(repository.wallpapersRootDir, id).apply { mkdirs() }
        return try {
            val ext = rawName.substringAfterLast('.', "mp4").lowercase().let {
                if (it in ImportUtils.VIDEO_EXTENSIONS) it else "mp4"
            }
            val videoFile = File(destDir, "video.$ext")
            srcFile.copyTo(videoFile, overwrite = true)

            val thumbFile = File(destDir, "thumb.jpg")
            var thumbPath: String? = null
            val retriever = MediaMetadataRetriever()
            try {
                retriever.setDataSource(videoFile.absolutePath)
                val frame = retriever.getFrameAtTime(500_000L, MediaMetadataRetriever.OPTION_CLOSEST_SYNC)
                    ?: retriever.frameAtTime
                if (frame != null) {
                    FileOutputStream(thumbFile).use { fos ->
                        frame.compress(Bitmap.CompressFormat.JPEG, 82, fos)
                    }
                    frame.recycle()
                    thumbPath = thumbFile.absolutePath
                }
            } catch (_: Exception) {
                // Thumbnail is optional
            } finally {
                runCatching { retriever.release() }
            }

            val title = rawName.substringBeforeLast('.').ifBlank { "Video Wallpaper" }
            WallpaperItem(
                id = id,
                title = title,
                author = "Local Video",
                description = "Hardware-decoded looping video wallpaper (${ext.uppercase()}).",
                type = WallpaperType.LOCAL_VIDEO,
                sourcePath = "$id/video.$ext",
                thumbnailPath = thumbPath,
                hasLivelyProperties = false,
                accentHex = accentPalette.random()
            )
        } catch (t: Throwable) {
            destDir.deleteRecursively()
            throw t
        }
    }

    private fun importImageFile(srcFile: File, rawName: String): WallpaperItem {
        val id = "image_${UUID.randomUUID().toString().take(8)}"
        val destDir = File(repository.wallpapersRootDir, id).apply { mkdirs() }
        return try {
            val ext = rawName.substringAfterLast('.', "jpg").lowercase().let {
                if (it in ImportUtils.IMAGE_EXTENSIONS) it else "jpg"
            }
            val imageFile = File(destDir, "image.$ext")
            srcFile.copyTo(imageFile, overwrite = true)

            val thumbFile = File(destDir, "thumb.jpg")
            var thumbPath: String? = null
            runCatching {
                val source = ImageDecoder.createSource(imageFile)
                val bmp = ImageDecoder.decodeBitmap(source) { decoder, info, _ ->
                    decoder.allocator = ImageDecoder.ALLOCATOR_SOFTWARE
                    val w = info.size.width
                    val h = info.size.height
                    val longest = max(w, h)
                    if (longest > 512) {
                        val scale = 512f / longest
                        decoder.setTargetSize(max(1, (w * scale).roundToInt()), max(1, (h * scale).roundToInt()))
                    }
                }
                FileOutputStream(thumbFile).use { fos ->
                    bmp.compress(Bitmap.CompressFormat.JPEG, 82, fos)
                }
                bmp.recycle()
                thumbPath = thumbFile.absolutePath
            }

            val title = rawName.substringBeforeLast('.').ifBlank { "Photo Wallpaper" }
            WallpaperItem(
                id = id,
                title = title,
                author = "Local Photo",
                description = "Static photo wallpaper with optional parallax & zero idle drain.",
                type = WallpaperType.LOCAL_IMAGE,
                sourcePath = "$id/image.$ext",
                thumbnailPath = thumbPath ?: imageFile.absolutePath,
                hasLivelyProperties = false,
                accentHex = accentPalette.random()
            )
        } catch (t: Throwable) {
            destDir.deleteRecursively()
            throw t
        }
    }

    private fun finalizeWebPackage(id: String, rootDir: File, fallbackTitle: String): WallpaperItem {
        val contentRoot = ImportUtils.unwrapSingleRootDir(rootDir)

        val infoFile = File(contentRoot, "LivelyInfo.json").takeIf { it.exists() }
        val weProjectFile = File(contentRoot, "project.json").takeIf { it.exists() }
        val meta = when {
            infoFile != null -> ImportUtils.parseLivelyInfo(infoFile.readText())
            weProjectFile != null -> ImportUtils.parseWallpaperEngineProject(weProjectFile.readText())
            else -> LivelyInfoMetadata()
        }

        val entryHtml = ImportUtils.findEntryHtml(contentRoot, meta.fileName)
            ?: throw IllegalStateException("No HTML entry file found (expected index.html or LivelyInfo.json FileName)")

        val entryRelative = entryHtml.relativeTo(repository.wallpapersRootDir).path.replace(File.separatorChar, '/')

        val propsFile = File(entryHtml.parentFile ?: contentRoot, "LivelyProperties.json")
            .takeIf { it.exists() }
            ?: File(contentRoot, "LivelyProperties.json").takeIf { it.exists() }
        val propsRelative = propsFile?.relativeTo(repository.wallpapersRootDir)?.path?.replace(File.separatorChar, '/')

        val thumbFile = meta.thumbnail?.let { File(contentRoot, it) }?.takeIf { it.exists() && it.isFile }
            ?: File(contentRoot, "thumbnail.jpg").takeIf { it.exists() }
            ?: File(contentRoot, "thumbnail.png").takeIf { it.exists() }
            ?: File(contentRoot, "preview.jpg").takeIf { it.exists() }
            ?: File(contentRoot, "preview.png").takeIf { it.exists() }

        return WallpaperItem(
            id = id,
            title = meta.title ?: fallbackTitle,
            author = meta.author ?: "Lively Package",
            description = meta.description ?: "Imported interactive web wallpaper package.",
            type = WallpaperType.LOCAL_WEB,
            sourcePath = entryRelative,
            thumbnailPath = thumbFile?.absolutePath,
            hasLivelyProperties = propsRelative != null,
            propertiesPath = propsRelative,
            accentHex = accentPalette.random()
        )
    }

    private fun extractZipStreamToDir(rawStream: InputStream, destDir: File): Int {
        var extractedCount = 0
        ZipInputStream(rawStream.buffered()).use { zis ->
            var entry = zis.nextEntry
            while (entry != null) {
                val name = entry.name.replace('\\', '/')
                if (!ImportUtils.isJunkEntry(name)) {
                    if (!ImportUtils.isSafeZipPath(destDir, name)) {
                        throw SecurityException("Blocked unsafe path in ZIP archive: $name")
                    }
                    val outFile = File(destDir, name)
                    if (entry.isDirectory) {
                        outFile.mkdirs()
                    } else {
                        outFile.parentFile?.mkdirs()
                        FileOutputStream(outFile).use { fos ->
                            zis.copyTo(fos)
                        }
                        extractedCount++
                    }
                }
                zis.closeEntry()
                entry = zis.nextEntry
            }
        }
        return extractedCount
    }

    private fun addDirectoryToZip(dir: File, zipPrefix: String, zos: ZipOutputStream) {
        val baseCanonical = dir.canonicalFile
        dir.walkTopDown().filter { it.isFile }.forEach { file ->
            val rel = file.canonicalFile.relativeTo(baseCanonical).path.replace(File.separatorChar, '/')
            addFileToZip(file, "$zipPrefix/$rel", zos)
        }
    }

    private fun addFileToZip(file: File, entryName: String, zos: ZipOutputStream) {
        zos.putNextEntry(ZipEntry(entryName))
        FileInputStream(file).buffered().use { src -> src.copyTo(zos) }
        zos.closeEntry()
    }

    private fun copyDocumentTree(dir: DocumentFile, destDir: File) {
        destDir.mkdirs()
        for (child in dir.listFiles()) {
            val childName = child.name ?: continue
            if (childName == "." || childName == ".." || childName.contains('/') || childName.contains('\\')) continue
            if (child.isDirectory) {
                copyDocumentTree(child, File(destDir, childName))
            } else {
                val outFile = File(destDir, childName)
                context.contentResolver.openInputStream(child.uri)?.use { src ->
                    FileOutputStream(outFile).use { dst ->
                        src.copyTo(dst)
                    }
                }
            }
        }
    }

    private fun queryDisplayName(uri: Uri): String? {
        return runCatching {
            context.contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use { c ->
                if (c.moveToFirst()) c.getString(0) else null
            }
        }.getOrNull()
    }
}
