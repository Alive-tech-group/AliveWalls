package com.alivewall.app.data

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.net.Uri
import android.provider.OpenableColumns
import android.util.Base64
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONObject
import java.io.BufferedOutputStream
import java.io.File
import java.io.FileInputStream
import java.io.FileOutputStream
import java.net.HttpURLConnection
import java.net.URI
import java.net.URL
import java.net.URLDecoder
import java.text.SimpleDateFormat
import java.util.Locale
import java.util.TimeZone
import java.util.UUID
import java.util.zip.ZipEntry
import java.util.zip.ZipFile
import java.util.zip.ZipOutputStream

data class DiscoverWallpaperEntry(
    val id: String,
    val title: String,
    val author: String = "Alive Tech Group",
    val description: String = "",
    val category: String = "Abstract & Fluid",
    val typeLabel: String = "WEB",
    val previewUrl: String? = null,
    val downloadUrl: String = "",
    val sizeLabel: String? = null,
    val sizeBytes: Long = 0L,
    val tags: List<String> = emptyList(),
    val isCommunity: Boolean = false,
    val authorUid: String = "",
    val authorPhotoUrl: String = "",
    val authorSocialUrl: String = "",
    val authorSocialLabel: String = "",
    val isVerifiedCreator: Boolean = false,
    val sourcePageUrl: String? = null,
    val updatedAtMs: Long = System.currentTimeMillis()
)

data class DiscoverCreatorProfile(
    val uid: String = "",
    val displayName: String = "",
    val handle: String = "",
    val bio: String = "",
    val photoUrl: String = "",
    val socialLabel: String = "",
    val socialUrl: String = ""
)

data class DiscoverGoogleAccount(
    val isSignedIn: Boolean = false,
    val uid: String = "",
    val displayName: String = "",
    val email: String = "",
    val photoUrl: String = "",
    val isAdminModerator: Boolean = false,
    val profile: DiscoverCreatorProfile? = null
)

private data class GoogleCreatorSession(
    val uid: String,
    val idToken: String,
    val refreshToken: String,
    val expiresAtMs: Long,
    val displayName: String,
    val email: String,
    val photoUrl: String,
    val profile: DiscoverCreatorProfile? = null
)

data class DiscoverCatalogResult(
    val items: List<DiscoverWallpaperEntry>,
    val hasPublishedFeed: Boolean,
    val statusMessage: String,
    val fetchedAtMs: Long = System.currentTimeMillis()
)

data class DiscoverUploadRequest(
    val title: String,
    val author: String = "Anonymous",
    val category: String = "Abstract & Fluid",
    val typeLabel: String = "WEB",
    val description: String = "",
    val libraryWallpaper: WallpaperItem? = null,
    val localFileUri: Uri? = null,
    val previewImageUri: Uri? = null
)

data class DiscoverUploadProgress(
    val percent: Int,
    val status: String
)

private data class FirebaseSession(
    val uid: String,
    val idToken: String,
    val refreshToken: String,
    val expiresAtMs: Long
)

/**
 * Powers AliveWall Discover across both Windows and Android (`Alive-tech-group/AliveWalls`):
 * 1. Live Firebase Cloud Firestore community catalog (`alivewall-discover`) with zero-account Anonymous Auth
 * 2. Direct in-app anonymous wallpaper upload (from Library or file) so uploads appear on Windows & Android
 * 3. Official curated packs from GitHub `discover/wallpapers.json` + GitHub community issues fallback
 */
class DiscoverService(private val context: Context) {

    companion object {
        const val DEVELOPER_NAME = "Mas_7er"
        const val DEVELOPER_TELEGRAM_URL = "https://t.me/mas_7er"
        const val REPOSITORY_URL = "https://github.com/Alive-tech-group/AliveWalls"
        const val RELEASES_URL = "https://github.com/Alive-tech-group/AliveWalls/releases/tag/Stable"
        const val CATALOG_URL = "https://raw.githubusercontent.com/Alive-tech-group/AliveWalls/main/discover/wallpapers.json"
        const val COMMUNITY_ISSUES_API_URL = "https://api.github.com/repos/Alive-tech-group/AliveWalls/issues?labels=discover&state=open&per_page=50&sort=updated"
        const val ANDROID_MANIFEST_RAW_URL = "https://raw.githubusercontent.com/Alive-tech-group/AliveWalls/main/releases-android.txt"
        const val ANDROID_MANIFEST_ASSET_URL = "https://github.com/Alive-tech-group/AliveWalls/releases/download/Stable/releases-android.txt"
        const val DEFAULT_ANDROID_APK_URL = "https://github.com/Alive-tech-group/AliveWalls/releases/download/Stable/AliveWall-Android.apk"

        // Public Firebase Web client config for alivewall-discover (shared with Windows AliveWall)
        const val FIREBASE_PROJECT_ID = "alivewall-discover"
        const val FIREBASE_WEB_API_KEY = "AIzaSyAQSFrDz1RkrBRpv4tZLlGP_3Ew0Jg8Sg4"
        const val FIRESTORE_COLLECTION = "discover_wallpapers"
        const val CREATOR_PROFILES_COLLECTION = "creator_profiles"
        const val ANONYMOUS_UPLOAD_ENDPOINT = "https://catbox.moe/user/api.php"
        const val GOOGLE_AUTH_BRIDGE_URL = "https://alivewall-discover.web.app/auth.html"
        private const val ADMIN_EMAIL = "eng.anas.rabie@gmail.com"

        val SOCIAL_LABELS = listOf(
            "", "Telegram", "GitHub", "YouTube", "X / Twitter", "Instagram", "TikTok", "Discord", "Website"
        )

        fun normalizeSocialUrl(socialLabel: String?, rawInput: String?): String {
            val input = rawInput.orEmpty().trim()
            if (input.isEmpty()) return ""
            if (input.startsWith("https://", ignoreCase = true)) return input
            if (input.startsWith("http://", ignoreCase = true)) return "https://" + input.substring(7)
            val cleanHandle = input.trimStart('@').trim('/')
            if (input.contains('.') && !input.contains(' ')) return "https://" + input.trimStart('/')
            return when (socialLabel.orEmpty().trim()) {
                "Telegram" -> "https://t.me/$cleanHandle"
                "GitHub" -> "https://github.com/$cleanHandle"
                "YouTube" -> "https://youtube.com/@$cleanHandle"
                "X / Twitter" -> "https://x.com/$cleanHandle"
                "Instagram" -> "https://instagram.com/$cleanHandle"
                "TikTok" -> "https://tiktok.com/@$cleanHandle"
                "Discord" -> "https://discord.gg/$cleanHandle"
                else -> "https://$cleanHandle"
            }
        }

        const val MAX_UPLOAD_BYTES = 200L * 1024L * 1024L
        const val MAX_PREVIEW_BYTES = 15L * 1024L * 1024L

        val STANDARD_CATEGORIES = listOf(
            "Space & Sci-Fi",
            "Nature & Ambient",
            "Abstract & Fluid",
            "3D & Interactive",
            "Audio & HUD",
            "Cyber & Retro"
        )

        val ALLOWED_TYPE_LABELS = listOf("WEB", "VIDEO", "GIF", "PHOTO", "3D")

        private val ALLOWED_PACKAGE_EXTS = setOf(
            "zip", "mp4", "mkv", "webm", "mov", "m4v", "avi",
            "gif", "webp", "png", "jpg", "jpeg", "bmp", "html", "htm"
        )
        private val BLOCKED_DANGEROUS_EXTS = setOf(
            "exe", "msi", "msix", "bat", "cmd", "ps1", "vbs", "js",
            "jse", "wsf", "scr", "com", "pif", "lnk", "dll", "sys", "reg", "hta", "apk"
        )
        private val BLOCKED_ZIP_INNER_EXTS = setOf(
            "exe", "msi", "msix", "bat", "cmd", "ps1", "vbs",
            "jse", "wsf", "scr", "com", "pif", "lnk", "dll", "sys", "reg", "hta"
        )
        private val IMAGE_EXTS = setOf("png", "jpg", "jpeg", "webp", "gif", "bmp")

        private val FIREBASE_SIGNUP_URL =
            "https://identitytoolkit.googleapis.com/v1/accounts:signUp?key=$FIREBASE_WEB_API_KEY"
        private val FIREBASE_REFRESH_URL =
            "https://securetoken.googleapis.com/v1/token?key=$FIREBASE_WEB_API_KEY"
        private val FIRESTORE_RUN_QUERY_URL =
            "https://firestore.googleapis.com/v1/projects/$FIREBASE_PROJECT_ID/databases/(default)/documents:runQuery"
        private val FIRESTORE_COMMIT_URL =
            "https://firestore.googleapis.com/v1/projects/$FIREBASE_PROJECT_ID/databases/(default)/documents:commit"

        fun isSafeDownloadUrl(url: String?): Boolean {
            if (url.isNullOrBlank()) return false
            val uri = runCatching { URI(url.trim()) }.getOrNull() ?: return false
            if (!"https".equals(uri.scheme, ignoreCase = true)) return false
            if (!uri.userInfo.isNullOrEmpty()) return false
            val path = uri.path.orEmpty()
            val ext = path.substringAfterLast('/', "").substringAfterLast('.', "").lowercase(Locale.US)
            if (ext.isNotEmpty() && ext in BLOCKED_DANGEROUS_EXTS) return false
            if (ext.isNotEmpty() && ext in ALLOWED_PACKAGE_EXTS) return true
            val host = uri.host.orEmpty().lowercase(Locale.US)
            val isGitHub = host.endsWith("github.com") || host.endsWith("githubusercontent.com")
            return isGitHub && ext.isEmpty()
        }

        fun inferTypeLabelFromFile(pathOrUrl: String): String {
            val ext = pathOrUrl.substringBefore('?').substringAfterLast('.', "").lowercase(Locale.US)
            return when (ext) {
                "mp4", "mkv", "webm", "mov", "m4v", "avi" -> "VIDEO"
                "gif", "webp" -> "GIF"
                "png", "jpg", "jpeg", "bmp" -> "PHOTO"
                else -> "WEB"
            }
        }

        fun formatSize(bytes: Long): String {
            if (bytes <= 0L) return ""
            if (bytes < 1024L) return "$bytes B"
            if (bytes < 1024L * 1024L) return "${bytes / 1024L} KB"
            return String.format(Locale.US, "%.1f MB", bytes / (1024.0 * 1024.0))
        }

        fun parseFirestoreRunQueryJson(json: String): List<DiscoverWallpaperEntry> {
            if (json.isBlank()) return emptyList()
            val arr = runCatching { JSONArray(json) }.getOrNull() ?: return emptyList()
            val results = mutableListOf<DiscoverWallpaperEntry>()

            for (i in 0 until arr.length()) {
                val row = arr.optJSONObject(i) ?: continue
                val document = row.optJSONObject("document") ?: continue
                val fullName = document.optString("name", "")
                val id = fullName.substringAfterLast('/').ifBlank { UUID.randomUUID().toString().take(10) }
                val fields = document.optJSONObject("fields") ?: continue

                if (readFsBool(fields, "hidden")) continue

                val title = readFsString(fields, "title")
                val downloadUrl = readFsString(fields, "downloadUrl")
                if (title.isBlank() || !isSafeDownloadUrl(downloadUrl)) continue

                val author = readFsString(fields, "author").ifBlank { "Anonymous" }
                val category = readFsString(fields, "category").ifBlank { "Abstract & Fluid" }
                val description = readFsString(fields, "description")
                val typeLabel = readFsString(fields, "typeLabel").ifBlank { inferTypeLabelFromFile(downloadUrl) }
                val rawPreview = readFsString(fields, "previewUrl")
                val previewUrl = rawPreview.ifBlank {
                    if (isImageUrl(downloadUrl)) downloadUrl else null
                }
                val sizeBytes = readFsLong(fields, "sizeBytes")
                val createdAtMs = readFsTimestampMs(fields, "createdAt")
                val authorUid = readFsString(fields, "uid")
                val authorPhotoUrl = readFsString(fields, "authorPhotoUrl")
                val authorSocialUrl = readFsString(fields, "authorSocialUrl")
                val authorSocialLabel = readFsString(fields, "authorSocialLabel")
                val isVerifiedCreator = readFsBool(fields, "isVerifiedCreator")

                results.add(
                    DiscoverWallpaperEntry(
                        id = id,
                        title = title,
                        author = author,
                        description = description,
                        category = category,
                        typeLabel = typeLabel.uppercase(Locale.US),
                        previewUrl = previewUrl,
                        downloadUrl = downloadUrl,
                        sizeLabel = formatSize(sizeBytes).ifBlank { null },
                        sizeBytes = sizeBytes,
                        isCommunity = true,
                        authorUid = authorUid,
                        authorPhotoUrl = authorPhotoUrl,
                        authorSocialUrl = authorSocialUrl,
                        authorSocialLabel = authorSocialLabel,
                        isVerifiedCreator = isVerifiedCreator,
                        updatedAtMs = createdAtMs
                    )
                )
            }
            return results
        }

        fun parseCommunityIssuesJson(json: String): List<DiscoverWallpaperEntry> {
            if (json.isBlank()) return emptyList()
            val arr = runCatching { JSONArray(json) }.getOrNull() ?: return emptyList()
            val out = mutableListOf<DiscoverWallpaperEntry>()
            val urlRegex = Regex("""https://[^\s"'<>)\]]+""", RegexOption.IGNORE_CASE)
            val mdImgRegex = Regex("""!\[[^\]]*]\((https://[^)\s]+)\)""", RegexOption.IGNORE_CASE)

            for (i in 0 until arr.length()) {
                val issue = arr.optJSONObject(i) ?: continue
                if (issue.has("pull_request")) continue
                val num = issue.optInt("number", 0)
                val issueTitle = issue.optString("title", "")
                val body = issue.optString("body", "")
                val htmlUrl = issue.optString("html_url", REPOSITORY_URL)
                val login = issue.optJSONObject("user")?.optString("login", "Community") ?: "Community"
                val updatedAtMs = parseIsoTimestampMs(issue.optString("updated_at", ""))

                val sections = parseMarkdownSections(body)
                val title = (sections["Wallpaper Title"] ?: sections["Title"] ?: "")
                    .ifBlank { issueTitle.replace(Regex("""^\[(?:wallpaper|pack|discover)]\s*""", RegexOption.IGNORE_CASE), "").trim() }
                if (title.isBlank()) continue

                val dlSection = sections["Download URL or Attachment (.zip, .mp4, .gif, .png, .jpg)"]
                    ?: sections["Download URL"] ?: sections["Download"] ?: body
                val dlUrl = urlRegex.findAll(dlSection)
                    .map { it.value.trimEnd(')', ']', '>', ',', '.', ';', '"', '\'') }
                    .firstOrNull { isSafeDownloadUrl(it) } ?: continue

                val prevSection = sections["Preview Image (optional)"] ?: sections["Preview Image"] ?: sections["Preview"] ?: ""
                val prevUrl = mdImgRegex.find(prevSection)?.groupValues?.getOrNull(1)
                    ?: urlRegex.findAll(prevSection).map { it.value.trimEnd(')', ']', '>', ',', '.', ';', '"', '\'') }
                        .firstOrNull { isImageUrl(it) }
                    ?: if (isImageUrl(dlUrl)) dlUrl else null

                val author = (sections["Author"] ?: sections["Creator"] ?: "").ifBlank { "@$login" }
                val category = (sections["Category"] ?: sections["Collection"] ?: "").ifBlank { "Abstract & Fluid" }
                val format = (sections["Format"] ?: sections["Type"] ?: "").ifBlank { inferTypeLabelFromFile(dlUrl) }
                val desc = sections["Description"] ?: sections["Notes"] ?: ""

                out.add(
                    DiscoverWallpaperEntry(
                        id = "community-$num",
                        title = title,
                        author = author,
                        description = desc,
                        category = category,
                        typeLabel = format.uppercase(Locale.US),
                        previewUrl = prevUrl,
                        downloadUrl = dlUrl,
                        isCommunity = true,
                        sourcePageUrl = htmlUrl,
                        updatedAtMs = updatedAtMs
                    )
                )
            }
            return out
        }

        private fun parseMarkdownSections(body: String): Map<String, String> {
            val map = LinkedHashMap<String, String>()
            var heading: String? = null
            val sb = StringBuilder()
            body.lineSequence().forEach { line ->
                val t = line.trim()
                if (t.startsWith("### ")) {
                    if (heading != null) {
                        val v = sb.toString().trim()
                        if (!v.equals("_No response_", ignoreCase = true)) map[heading!!] = v
                    }
                    heading = t.substring(4).trim()
                    sb.clear()
                } else if (heading != null) {
                    sb.appendLine(line)
                }
            }
            if (heading != null) {
                val v = sb.toString().trim()
                if (!v.equals("_No response_", ignoreCase = true)) map[heading!!] = v
            }
            return map
        }

        private fun isImageUrl(url: String): Boolean {
            val ext = url.substringBefore('?').substringAfterLast('.', "").lowercase(Locale.US)
            return ext in IMAGE_EXTS
        }

        private fun readFsString(fields: JSONObject, key: String): String =
            fields.optJSONObject(key)?.optString("stringValue", "")?.trim().orEmpty()

        private fun readFsBool(fields: JSONObject, key: String): Boolean =
            fields.optJSONObject(key)?.optBoolean("booleanValue", false) ?: false

        private fun readFsLong(fields: JSONObject, key: String): Long {
            val obj = fields.optJSONObject(key) ?: return 0L
            val raw = obj.opt("integerValue") ?: return 0L
            return when (raw) {
                is Number -> raw.toLong()
                is String -> raw.toLongOrNull() ?: 0L
                else -> 0L
            }
        }

        private fun readFsTimestampMs(fields: JSONObject, key: String): Long {
            val str = fields.optJSONObject(key)?.optString("timestampValue", "") ?: return System.currentTimeMillis()
            return parseIsoTimestampMs(str)
        }

        private fun parseIsoTimestampMs(iso: String): Long {
            if (iso.isBlank()) return System.currentTimeMillis()
            val clean = iso.replace(Regex("""\.\d+Z$"""), "Z")
            return runCatching {
                SimpleDateFormat("yyyy-MM-dd'T'HH:mm:ss'Z'", Locale.US).apply {
                    timeZone = TimeZone.getTimeZone("UTC")
                }.parse(clean)?.time ?: System.currentTimeMillis()
            }.getOrDefault(System.currentTimeMillis())
        }
    }

    private val authMutex = Mutex()
    private val googleAuthMutex = Mutex()
    private val sessionFile = File(context.filesDir, "firebase-session.json")
    private val googleSessionFile = File(context.filesDir, "google-creator-session.json")
    private val googleAuthStateFile = File(context.filesDir, "google-auth-state.txt")
    private val previewCacheDir = File(context.cacheDir, "discover_previews").apply { mkdirs() }
    @Volatile
    private var cachedSession: FirebaseSession? = null
    @Volatile
    private var cachedGoogleSession: GoogleCreatorSession? = loadGoogleSessionFromDisk()
    private val _googleAccount = MutableStateFlow(toPublicGoogleAccount(cachedGoogleSession))
    val googleAccount: StateFlow<DiscoverGoogleAccount> = _googleAccount.asStateFlow()
    @Volatile
    var lastCatalogResult: DiscoverCatalogResult? = null
        private set

    fun beginGoogleSignInUrl(): String {
        val state = UUID.randomUUID().toString().replace("-", "")
        runCatching { googleAuthStateFile.writeText(state) }
        return "$GOOGLE_AUTH_BRIDGE_URL?platform=android&state=${Uri.encode(state)}"
    }

    suspend fun completeGoogleSignInFromUri(uri: Uri): Result<DiscoverGoogleAccount> = withContext(Dispatchers.IO) {
        runCatching {
            val rawParams = uri.encodedFragment?.takeIf { it.isNotBlank() } ?: uri.encodedQuery.orEmpty()
            val params = parseUrlEncodedParams(rawParams)
            val expectedState = runCatching { googleAuthStateFile.readText().trim() }.getOrDefault("")
            val state = params["state"].orEmpty().trim()
            if (expectedState.isBlank() || state != expectedState) {
                error("Sign-in state expired or invalid. Please try again.")
            }
            runCatching { googleAuthStateFile.delete() }

            val uid = params["uid"].orEmpty().trim()
            val idToken = params["idToken"].orEmpty().trim()
            val refreshToken = params["refreshToken"].orEmpty().trim()
            if (uid.isBlank() || idToken.isBlank() || refreshToken.isBlank()) {
                error("Incomplete Google Sign-In response.")
            }

            val displayName = params["displayName"].orEmpty().trim().ifBlank { "AliveWall Creator" }
            val photoUrl = params["photoURL"].orEmpty().trim()
            val jwtInfo = parseJwtEmailInfo(idToken)
            val email = jwtInfo.first.ifBlank { params["email"].orEmpty().trim() }

            val remoteProfile = runCatching { fetchCreatorProfileInternal(uid, idToken) }.getOrNull()
            val session = GoogleCreatorSession(
                uid = uid,
                idToken = idToken,
                refreshToken = refreshToken,
                expiresAtMs = System.currentTimeMillis() + 50L * 60_000L,
                displayName = displayName,
                email = email,
                photoUrl = photoUrl,
                profile = remoteProfile
            )
            googleAuthMutex.withLock {
                cachedGoogleSession = session
                saveGoogleSessionQuietly(session)
            }
            val account = toPublicGoogleAccount(session)
            _googleAccount.value = account
            account
        }
    }

    suspend fun fetchCreatorProfile(uid: String): DiscoverCreatorProfile? = withContext(Dispatchers.IO) {
        if (uid.isBlank()) return@withContext null
        val token = ensureValidGoogleSession()?.idToken
        fetchCreatorProfileInternal(uid.trim(), token)
    }

    private fun fetchCreatorProfileInternal(uid: String, bearerToken: String?): DiscoverCreatorProfile? {
        val docUrl =
            "https://firestore.googleapis.com/v1/projects/$FIREBASE_PROJECT_ID/databases/(default)/documents/$CREATOR_PROFILES_COLLECTION/${Uri.encode(uid)}"
        var conn: HttpURLConnection? = null
        return try {
            conn = (URL(docUrl).openConnection() as HttpURLConnection).apply {
                connectTimeout = 10_000
                readTimeout = 10_000
                requestMethod = "GET"
                if (!bearerToken.isNullOrBlank()) {
                    setRequestProperty("Authorization", "Bearer $bearerToken")
                }
            }
            if (conn.responseCode !in 200..299) return null
            val body = conn.inputStream.bufferedReader().use { it.readText() }
            val fields = JSONObject(body).optJSONObject("fields") ?: return null
            DiscoverCreatorProfile(
                uid = readFsString(fields, "uid").ifBlank { uid },
                displayName = readFsString(fields, "displayName"),
                handle = readFsString(fields, "handle"),
                bio = readFsString(fields, "bio"),
                photoUrl = readFsString(fields, "photoUrl"),
                socialLabel = readFsString(fields, "socialLabel"),
                socialUrl = readFsString(fields, "socialUrl")
            )
        } catch (_: Throwable) {
            null
        } finally {
            conn?.disconnect()
        }
    }

    suspend fun saveMyCreatorProfile(
        displayName: String,
        handle: String,
        bio: String,
        socialLabel: String,
        socialInput: String
    ): Result<DiscoverCreatorProfile> = withContext(Dispatchers.IO) {
        runCatching {
            val session = ensureValidGoogleSession()
                ?: error("Sign in with Google first to edit your Creator Profile.")
            val safeName = displayName.trim().take(50)
            require(safeName.length >= 2) { "Display name must be at least 2 characters." }
            var safeHandle = handle.trim().take(32)
            if (safeHandle.isNotBlank() && !safeHandle.startsWith("@")) safeHandle = "@$safeHandle"
            if (safeHandle.isNotBlank() && !Regex("^@?[a-zA-Z0-9._-]{2,31}$").matches(safeHandle)) {
                error("Handle can only contain letters, numbers, '.', '_', '-' (2-31 chars).")
            }
            val safeBio = bio.trim().take(180)
            val safeSocialLabel = socialLabel.trim().takeIf { it in SOCIAL_LABELS } ?: ""
            val safeSocialUrl = if (safeSocialLabel.isBlank()) "" else normalizeSocialUrl(safeSocialLabel, socialInput).take(300)
            if (safeSocialUrl.isNotBlank() && (!safeSocialUrl.startsWith("https://") || safeSocialUrl.length < 12)) {
                error("Enter a valid social handle or HTTPS URL.")
            }
            val safePhoto = session.photoUrl.trim().takeIf { it.startsWith("https://") && it.length in 12..500 } ?: ""

            val docPath = "projects/$FIREBASE_PROJECT_ID/databases/(default)/documents/$CREATOR_PROFILES_COLLECTION/${session.uid}"
            val fields = JSONObject().apply {
                put("uid", JSONObject().put("stringValue", session.uid))
                put("displayName", JSONObject().put("stringValue", safeName))
                put("handle", JSONObject().put("stringValue", safeHandle))
                put("bio", JSONObject().put("stringValue", safeBio))
                put("photoUrl", JSONObject().put("stringValue", safePhoto))
                put("socialLabel", JSONObject().put("stringValue", safeSocialLabel))
                put("socialUrl", JSONObject().put("stringValue", safeSocialUrl))
            }
            val writeObj = JSONObject().apply {
                put("update", JSONObject().apply {
                    put("name", docPath)
                    put("fields", fields)
                })
                put("updateTransforms", JSONArray().put(
                    JSONObject().put("fieldPath", "updatedAt").put("setToServerValue", "REQUEST_TIME")
                ))
            }
            val commitBody = JSONObject().put("writes", JSONArray().put(writeObj)).toString()
            val (code, errBody) = postJson(FIRESTORE_COMMIT_URL, commitBody, session.idToken)
            if (code !in 200..299) {
                error("Could not save profile (HTTP $code)${if (errBody.isNotBlank()) ": $errBody" else ""}")
            }

            val saved = DiscoverCreatorProfile(
                uid = session.uid,
                displayName = safeName,
                handle = safeHandle,
                bio = safeBio,
                photoUrl = safePhoto,
                socialLabel = safeSocialLabel,
                socialUrl = safeSocialUrl
            )
            googleAuthMutex.withLock {
                val updated = session.copy(displayName = safeName, profile = saved)
                cachedGoogleSession = updated
                saveGoogleSessionQuietly(updated)
                _googleAccount.value = toPublicGoogleAccount(updated)
            }
            saved
        }
    }

    fun signOutGoogle() {
        cachedGoogleSession = null
        runCatching { googleSessionFile.delete() }
        _googleAccount.value = DiscoverGoogleAccount()
    }

    suspend fun deleteCommunityWallpaper(wallpaperId: String): Result<Unit> = withContext(Dispatchers.IO) {
        runCatching {
            val id = wallpaperId.trim()
            require(id.isNotBlank()) { "Invalid wallpaper ID" }
            val googleSession = ensureValidGoogleSession()
                ?: error("Sign in with Google first to delete wallpapers.")

            val docUrl =
                "https://firestore.googleapis.com/v1/projects/$FIREBASE_PROJECT_ID/databases/(default)/documents/$FIRESTORE_COLLECTION/${Uri.encode(id)}"
            var conn: HttpURLConnection? = null
            try {
                conn = (URL(docUrl).openConnection() as HttpURLConnection).apply {
                    connectTimeout = 14_000
                    readTimeout = 16_000
                    requestMethod = "DELETE"
                    setRequestProperty("Authorization", "Bearer ${googleSession.idToken}")
                }
                val code = conn.responseCode
                if (code !in 200..299) {
                    val errText = runCatching { conn.errorStream?.bufferedReader()?.readText() }.getOrNull().orEmpty()
                    error("Delete rejected (HTTP $code)${if (errText.isNotBlank()) ": $errText" else ""}")
                }
            } finally {
                conn?.disconnect()
            }
        }
    }

    suspend fun fetchCatalog(): DiscoverCatalogResult = withContext(Dispatchers.IO) {
        coroutineScope {
            val firebaseJob = async { fetchFirebaseCommunity() }
            val officialJob = async { fetchOfficialManifest() }
            val issuesJob = async { fetchCommunityIssues() }

            val (firebaseItems, firebaseOk, firebaseErr) = firebaseJob.await()
            val (officialItems, officialFound, officialErr) = officialJob.await()
            val (issueItems, issuesFound, _) = issuesJob.await()

            val combined = ArrayList<DiscoverWallpaperEntry>(officialItems.size + firebaseItems.size + issueItems.size)
            val seenUrls = HashSet<String>()

            for (item in officialItems) {
                if (seenUrls.add(item.downloadUrl.lowercase(Locale.US))) {
                    combined.add(item)
                }
            }
            for (item in firebaseItems.sortedByDescending { it.updatedAtMs }) {
                if (seenUrls.add(item.downloadUrl.lowercase(Locale.US))) {
                    combined.add(item)
                }
            }
            for (item in issueItems) {
                if (seenUrls.add(item.downloadUrl.lowercase(Locale.US))) {
                    combined.add(item)
                }
            }

            val communityCount = combined.count { it.isCommunity }
            val hasFeed = firebaseOk || officialFound || issuesFound
            val msg = when {
                combined.isNotEmpty() ->
                    "${combined.size} pack${if (combined.size == 1) "" else "s"} (${officialItems.size} official, $communityCount community)"
                hasFeed ->
                    "No wallpapers published yet — tap Upload to share the first one!"
                else ->
                    "Could not reach Discover (${firebaseErr ?: officialErr ?: "offline"})."
            }

            DiscoverCatalogResult(
                items = combined,
                hasPublishedFeed = hasFeed,
                statusMessage = msg,
                fetchedAtMs = System.currentTimeMillis()
            ).also { lastCatalogResult = it }
        }
    }

    private suspend fun fetchFirebaseCommunity(): Triple<List<DiscoverWallpaperEntry>, Boolean, String?> {
        return try {
            val session = ensureAnonymousSession()
            val orderedQuery =
                """{"structuredQuery":{"from":[{"collectionId":"$FIRESTORE_COLLECTION"}],"where":{"fieldFilter":{"field":{"fieldPath":"hidden"},"op":"EQUAL","value":{"booleanValue":false}}},"orderBy":[{"field":{"fieldPath":"createdAt"},"direction":"DESCENDING"}],"limit":100}}"""
            val fallbackQuery =
                """{"structuredQuery":{"from":[{"collectionId":"$FIRESTORE_COLLECTION"}],"where":{"fieldFilter":{"field":{"fieldPath":"hidden"},"op":"EQUAL","value":{"booleanValue":false}}},"limit":100}}"""

            var (code, body) = postJson(FIRESTORE_RUN_QUERY_URL, orderedQuery, session.idToken)
            if (code == 400) {
                val fb = postJson(FIRESTORE_RUN_QUERY_URL, fallbackQuery, session.idToken)
                code = fb.first
                body = fb.second
            }
            if (code !in 200..299) {
                Triple(emptyList(), false, "HTTP $code")
            } else {
                Triple(parseFirestoreRunQueryJson(body), true, null)
            }
        } catch (t: Throwable) {
            Triple(emptyList(), false, t.message ?: "Firebase error")
        }
    }

    private fun fetchOfficialManifest(): Triple<List<DiscoverWallpaperEntry>, Boolean, String?> {
        var conn: HttpURLConnection? = null
        return try {
            val bust = "$CATALOG_URL?t=${System.currentTimeMillis() / 1000L}"
            conn = (URL(bust).openConnection() as HttpURLConnection).apply {
                connectTimeout = 12_000
                readTimeout = 12_000
                requestMethod = "GET"
                setRequestProperty("User-Agent", "AliveWall-Android/1.0 (+$REPOSITORY_URL)")
                setRequestProperty("Cache-Control", "no-cache")
            }
            if (conn.responseCode == HttpURLConnection.HTTP_NOT_FOUND) {
                return Triple(emptyList(), false, null)
            }
            if (conn.responseCode !in 200..299) {
                return Triple(emptyList(), false, "HTTP ${conn.responseCode}")
            }
            val arr = JSONArray(conn.inputStream.bufferedReader().use { it.readText() })
            val items = buildList {
                for (i in 0 until arr.length()) {
                    val o = arr.optJSONObject(i) ?: continue
                    val title = o.optString("title", "").ifBlank { continue }
                    val dl = o.optString("downloadUrl", "").ifBlank { continue }
                    if (!isSafeDownloadUrl(dl)) continue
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
                            category = o.optString("category", "Abstract & Fluid").ifBlank { "Abstract & Fluid" },
                            typeLabel = o.optString("typeLabel", "WEB").uppercase(Locale.US),
                            previewUrl = o.optString("previewUrl", "").ifBlank { null },
                            downloadUrl = dl,
                            sizeLabel = o.optString("sizeLabel", "").ifBlank { null },
                            sizeBytes = o.optLong("sizeBytes", 0L),
                            tags = tags,
                            isCommunity = false,
                            sourcePageUrl = REPOSITORY_URL
                        )
                    )
                }
            }
            Triple(items, true, null)
        } catch (t: Throwable) {
            Triple(emptyList(), false, t.message ?: "offline")
        } finally {
            conn?.disconnect()
        }
    }

    private fun fetchCommunityIssues(): Triple<List<DiscoverWallpaperEntry>, Boolean, String?> {
        var conn: HttpURLConnection? = null
        return try {
            val bust = "$COMMUNITY_ISSUES_API_URL&t=${System.currentTimeMillis() / 1000L}"
            conn = (URL(bust).openConnection() as HttpURLConnection).apply {
                connectTimeout = 10_000
                readTimeout = 10_000
                requestMethod = "GET"
                setRequestProperty("Accept", "application/vnd.github+json")
                setRequestProperty("User-Agent", "AliveWall-Android/1.0 (+$REPOSITORY_URL)")
            }
            if (conn.responseCode !in 200..299) {
                return Triple(emptyList(), false, "HTTP ${conn.responseCode}")
            }
            val body = conn.inputStream.bufferedReader().use { it.readText() }
            Triple(parseCommunityIssuesJson(body), true, null)
        } catch (t: Throwable) {
            Triple(emptyList(), false, t.message ?: "offline")
        } finally {
            conn?.disconnect()
        }
    }

    /**
     * Downloads and caches a preview image (or extracts preview.gif/thumbnail.jpg from a small .zip)
     * so every Discover card renders a crisp preview on Android just like on Windows.
     */
    suspend fun getOrDownloadPreviewFile(entry: DiscoverWallpaperEntry): File? = withContext(Dispatchers.IO) {
        val safeKey = entry.id.replace(Regex("[^a-zA-Z0-9_-]"), "_").ifBlank { "item" }
        previewCacheDir.listFiles { f -> f.name.startsWith("$safeKey.") && f.length() > 0 }
            ?.firstOrNull()
            ?.let { return@withContext it }

        val prevUrl = entry.previewUrl
        if (!prevUrl.isNullOrBlank() && prevUrl.startsWith("https://", ignoreCase = true)) {
            var conn: HttpURLConnection? = null
            try {
                conn = (URL(prevUrl).openConnection() as HttpURLConnection).apply {
                    connectTimeout = 12_000
                    readTimeout = 15_000
                    instanceFollowRedirects = true
                    setRequestProperty("User-Agent", "AliveWall-Android/1.0 (+$REPOSITORY_URL)")
                }
                if (conn.responseCode in 200..299) {
                    var ext = prevUrl.substringBefore('?').substringAfterLast('.', "").lowercase(Locale.US)
                    if (ext !in IMAGE_EXTS) {
                        val mt = conn.contentType?.lowercase(Locale.US).orEmpty()
                        ext = when {
                            mt.contains("gif") -> "gif"
                            mt.contains("png") -> "png"
                            mt.contains("webp") -> "webp"
                            else -> "jpg"
                        }
                    }
                    val dest = File(previewCacheDir, "$safeKey.$ext")
                    val tmp = File(previewCacheDir, "$safeKey.$ext.part")
                    conn.inputStream.buffered().use { src ->
                        FileOutputStream(tmp).use { dst -> src.copyTo(dst) }
                    }
                    tmp.renameTo(dest)
                    return@withContext dest
                }
            } catch (_: Throwable) {
            } finally {
                conn?.disconnect()
            }
        }

        // Fallback: extract embedded preview from small <= 10 MB .zip pack with empty previewUrl
        if (prevUrl.isNullOrBlank() &&
            isSafeDownloadUrl(entry.downloadUrl) &&
            entry.downloadUrl.substringBefore('?').endsWith(".zip", ignoreCase = true) &&
            (entry.sizeBytes <= 0L || entry.sizeBytes <= 10L * 1024L * 1024L)
        ) {
            var conn: HttpURLConnection? = null
            val tmpZip = File(previewCacheDir, "$safeKey-${UUID.randomUUID().toString().take(6)}.tmpzip")
            try {
                conn = (URL(entry.downloadUrl).openConnection() as HttpURLConnection).apply {
                    connectTimeout = 12_000
                    readTimeout = 20_000
                    instanceFollowRedirects = true
                    setRequestProperty("User-Agent", "AliveWall-Android/1.0 (+$REPOSITORY_URL)")
                }
                if (conn.responseCode in 200..299 && conn.contentLengthLong <= 10L * 1024L * 1024L) {
                    conn.inputStream.buffered().use { src ->
                        FileOutputStream(tmpZip).use { dst -> src.copyTo(dst) }
                    }
                    return@withContext extractBestPreviewFromZip(tmpZip, previewCacheDir, safeKey)
                }
            } catch (_: Throwable) {
            } finally {
                tmpZip.delete()
                conn?.disconnect()
            }
        }
        null
    }

    suspend fun downloadToCacheFile(entry: DiscoverWallpaperEntry): Result<File> = withContext(Dispatchers.IO) {
        val url = entry.downloadUrl.trim()
        if (!isSafeDownloadUrl(url)) {
            return@withContext Result.failure(IllegalArgumentException("Blocked unsafe download URL"))
        }

        val cacheDir = File(context.cacheDir, "discover").apply { mkdirs() }
        val safeBase = entry.title.replace(Regex("[^a-zA-Z0-9_-]"), "_").take(36).ifBlank { "pack" }
        val ext = url.substringBefore('?').substringAfterLast('.', "zip").lowercase(Locale.US).let {
            if (it in ALLOWED_PACKAGE_EXTS) it else "zip"
        }
        val destFile = File(cacheDir, "${safeBase}_${UUID.randomUUID().toString().take(6)}.$ext")

        var conn: HttpURLConnection? = null
        try {
            conn = (URL(url).openConnection() as HttpURLConnection).apply {
                connectTimeout = 15_000
                readTimeout = 45_000
                instanceFollowRedirects = true
                setRequestProperty("User-Agent", "AliveWall-Android/1.0 (+$REPOSITORY_URL)")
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

    /**
     * Uploads a wallpaper (either from the user's Library or a picked file) anonymously
     * and publishes it to Firebase Cloud Firestore (`discover_wallpapers`) so both Windows
     * and Android users see it immediately.
     */
    suspend fun uploadAndPublish(
        request: DiscoverUploadRequest,
        repository: WallpaperRepository,
        onProgress: (DiscoverUploadProgress) -> Unit = {}
    ): Result<DiscoverWallpaperEntry> = withContext(Dispatchers.IO) {
        val tempFiles = mutableListOf<File>()
        try {
            val title = request.title.trim()
            if (title.length < 2) {
                return@withContext Result.failure(IllegalArgumentException("Enter a title (at least 2 characters)"))
            }
            val safeTitle = title.take(80)
            val safeAuthor = request.author.trim().ifBlank { "Anonymous" }.take(50)
            val safeCategory = request.category.trim().ifBlank { "Abstract & Fluid" }.take(40)
            val safeDesc = request.description.trim().take(280)
            var typeLabel = request.typeLabel.trim().uppercase(Locale.US)
            if (typeLabel !in ALLOWED_TYPE_LABELS) typeLabel = "WEB"

            onProgress(DiscoverUploadProgress(5, "Preparing wallpaper package..."))

            val mainFile: File
            var autoPreviewFile: File? = null

            val libItem = request.libraryWallpaper
            if (libItem != null) {
                val (packed, prev) = packageLibraryItem(libItem, repository)
                mainFile = packed
                tempFiles.add(packed)
                autoPreviewFile = prev
                typeLabel = when (libItem.type) {
                    WallpaperType.LOCAL_VIDEO -> "VIDEO"
                    WallpaperType.LOCAL_IMAGE -> "PHOTO"
                    else -> "WEB"
                }
            } else if (request.localFileUri != null) {
                val copied = copyUriToTempFile(request.localFileUri, "upload")
                    ?: return@withContext Result.failure(IllegalArgumentException("Could not read selected file"))
                tempFiles.add(copied)
                validateUploadFile(copied, isPreview = false)
                mainFile = copied
                typeLabel = inferTypeLabelFromFile(copied.name)
                if (copied.extension.equals("zip", ignoreCase = true)) {
                    autoPreviewFile = extractBestPreviewFromZip(copied, context.cacheDir, "upprev_${UUID.randomUUID().toString().take(6)}")
                    autoPreviewFile?.let(tempFiles::add)
                }
            } else {
                return@withContext Result.failure(IllegalArgumentException("Select a wallpaper from your library or pick a file"))
            }

            validateUploadFile(mainFile, isPreview = false)
            val sizeBytes = mainFile.length()

            // Optional user-chosen preview overrides auto-extracted preview
            var previewFile: File? = autoPreviewFile
            if (request.previewImageUri != null) {
                val pickedPrev = copyUriToTempFile(request.previewImageUri, "preview")
                    ?: return@withContext Result.failure(IllegalArgumentException("Could not read preview image"))
                tempFiles.add(pickedPrev)
                validateUploadFile(pickedPrev, isPreview = true)
                previewFile = pickedPrev
            }

            onProgress(DiscoverUploadProgress(12, "Connecting to Discover..."))
            val googleSession = if (!safeAuthor.equals("Anonymous", ignoreCase = true)) {
                ensureValidGoogleSession()
            } else {
                null
            }
            val session = if (googleSession != null) {
                FirebaseSession(
                    uid = googleSession.uid,
                    idToken = googleSession.idToken,
                    refreshToken = googleSession.refreshToken,
                    expiresAtMs = googleSession.expiresAtMs
                )
            } else {
                ensureAnonymousSession()
            }

            var previewUrl = ""
            if (previewFile != null && previewFile.exists()) {
                val optimized = optimizePreviewImage(previewFile)
                if (optimized !== previewFile) tempFiles.add(optimized)
                onProgress(DiscoverUploadProgress(18, "Uploading preview..."))
                previewUrl = uploadFileAnonymously(optimized) { p ->
                    onProgress(DiscoverUploadProgress(18 + (p * 15) / 100, "Uploading preview ($p%)..."))
                }
            }

            onProgress(DiscoverUploadProgress(35, "Uploading wallpaper (${formatSize(sizeBytes)})..."))
            val downloadUrl = uploadFileAnonymously(mainFile) { p ->
                onProgress(DiscoverUploadProgress(35 + (p * 55) / 100, "Uploading wallpaper ($p%)..."))
            }

            if (previewUrl.isBlank() && isImageUrl(downloadUrl)) {
                previewUrl = downloadUrl
            }
            if (!isSafeDownloadUrl(downloadUrl)) {
                return@withContext Result.failure(IllegalStateException("Uploaded URL failed safety validation"))
            }

            onProgress(DiscoverUploadProgress(92, "Publishing to Discover catalog..."))
            val docId = "wp_${System.currentTimeMillis() / 1000L}_${UUID.randomUUID().toString().replace("-", "").take(10)}"
            val docPath = "projects/$FIREBASE_PROJECT_ID/databases/(default)/documents/$FIRESTORE_COLLECTION/$docId"

            val fields = JSONObject().apply {
                put("title", JSONObject().put("stringValue", safeTitle))
                put("author", JSONObject().put("stringValue", safeAuthor))
                put("category", JSONObject().put("stringValue", safeCategory))
                put("typeLabel", JSONObject().put("stringValue", typeLabel))
                put("description", JSONObject().put("stringValue", safeDesc))
                put("downloadUrl", JSONObject().put("stringValue", downloadUrl))
                put("previewUrl", JSONObject().put("stringValue", previewUrl))
                put("sizeBytes", JSONObject().put("integerValue", sizeBytes.toString()))
                put("uid", JSONObject().put("stringValue", session.uid))
                put("hidden", JSONObject().put("booleanValue", false))
                if (googleSession != null) {
                    put("isVerifiedCreator", JSONObject().put("booleanValue", true))
                    val p = googleSession.profile
                    val photo = (p?.photoUrl?.ifBlank { googleSession.photoUrl } ?: googleSession.photoUrl)
                        .takeIf { it.startsWith("https://") && it.length in 12..500 } ?: ""
                    val sLabel = p?.socialLabel?.takeIf { it in SOCIAL_LABELS } ?: ""
                    val sUrl = p?.socialUrl?.takeIf { it.startsWith("https://") && it.length in 12..300 } ?: ""
                    if (photo.isNotBlank()) put("authorPhotoUrl", JSONObject().put("stringValue", photo))
                    if (sLabel.isNotBlank()) put("authorSocialLabel", JSONObject().put("stringValue", sLabel))
                    if (sUrl.isNotBlank()) put("authorSocialUrl", JSONObject().put("stringValue", sUrl))
                }
            }

            val writeObj = JSONObject().apply {
                put("update", JSONObject().apply {
                    put("name", docPath)
                    put("fields", fields)
                })
                put("currentDocument", JSONObject().put("exists", false))
                put("updateTransforms", JSONArray().put(
                    JSONObject().put("fieldPath", "createdAt").put("setToServerValue", "REQUEST_TIME")
                ))
            }
            val commitBody = JSONObject().put("writes", JSONArray().put(writeObj)).toString()
            val (code, _) = postJson(FIRESTORE_COMMIT_URL, commitBody, session.idToken)
            if (code !in 200..299) {
                return@withContext Result.failure(IllegalStateException("Discover server rejected upload (HTTP $code)"))
            }

            onProgress(DiscoverUploadProgress(100, "Published live to Discover!"))
            val entry = DiscoverWallpaperEntry(
                id = docId,
                title = safeTitle,
                author = safeAuthor,
                description = safeDesc,
                category = safeCategory,
                typeLabel = typeLabel,
                previewUrl = previewUrl.ifBlank { null },
                downloadUrl = downloadUrl,
                sizeLabel = formatSize(sizeBytes),
                sizeBytes = sizeBytes,
                isCommunity = true,
                updatedAtMs = System.currentTimeMillis()
            )
            Result.success(entry)
        } catch (t: Throwable) {
            Result.failure(t)
        } finally {
            tempFiles.forEach { runCatching { it.delete() } }
        }
    }

    private fun packageLibraryItem(item: WallpaperItem, repository: WallpaperRepository): Pair<File, File?> {
        val uploadDir = File(context.cacheDir, "discover_uploads").apply { mkdirs() }
        val slug = item.title.replace(Regex("[^a-zA-Z0-9_-]"), "_").take(32).ifBlank { "wallpaper" }
        val thumbFile = item.thumbnailPath?.let { File(it) }?.takeIf { it.exists() && it.length() <= MAX_PREVIEW_BYTES }

        return when (item.type) {
            WallpaperType.LOCAL_WEB -> {
                val folderSegment = item.sourcePath.substringBefore('/', "")
                val dir = File(repository.wallpapersRootDir, folderSegment)
                if (!dir.exists() || !dir.isDirectory) {
                    throw IllegalStateException("Wallpaper files not found on device")
                }
                val zipFile = File(uploadDir, "$slug-${UUID.randomUUID().toString().take(6)}.zip")
                ZipOutputStream(BufferedOutputStream(FileOutputStream(zipFile))).use { zos ->
                    dir.walkTopDown().filter { it.isFile }.forEach { f ->
                        val ext = f.extension.lowercase(Locale.US)
                        if (ext in BLOCKED_ZIP_INNER_EXTS) return@forEach
                        val rel = f.relativeTo(dir).path.replace('\\', '/')
                        zos.putNextEntry(ZipEntry(rel))
                        FileInputStream(f).use { it.copyTo(zos) }
                        zos.closeEntry()
                    }
                }
                val preview = thumbFile ?: extractBestPreviewFromZip(zipFile, uploadDir, "prev_${UUID.randomUUID().toString().take(6)}")
                zipFile to preview
            }
            WallpaperType.LOCAL_IMAGE -> {
                val img = repository.resolveLocalImageFile(item)
                    ?: throw IllegalStateException("Image file not found")
                val copy = File(uploadDir, "$slug.${img.extension.ifBlank { "jpg" }}")
                img.copyTo(copy, overwrite = true)
                copy to (thumbFile ?: copy)
            }
            WallpaperType.LOCAL_VIDEO -> {
                val vid = repository.resolveLocalVideoFile(item)
                    ?: throw IllegalStateException("Video file not found")
                val copy = File(uploadDir, "$slug.${vid.extension.ifBlank { "mp4" }}")
                vid.copyTo(copy, overwrite = true)
                copy to thumbFile
            }
            WallpaperType.WEB_URL -> {
                throw IllegalArgumentException("Live web URLs cannot be uploaded as files")
            }
        }
    }

    private fun validateUploadFile(file: File, isPreview: Boolean) {
        if (!file.exists() || file.length() <= 0L) {
            throw IllegalArgumentException("Selected file is empty or missing")
        }
        val max = if (isPreview) MAX_PREVIEW_BYTES else MAX_UPLOAD_BYTES
        if (file.length() > max) {
            throw IllegalArgumentException("File too large (${formatSize(file.length())}). Max is ${formatSize(max)}")
        }
        val ext = file.extension.lowercase(Locale.US)
        if (ext.isEmpty() || ext in BLOCKED_DANGEROUS_EXTS) {
            throw IllegalArgumentException("Blocked unsafe file type '.$ext'")
        }
        if (isPreview) {
            if (ext !in IMAGE_EXTS) {
                throw IllegalArgumentException("Preview must be PNG, JPG, WebP, or GIF")
            }
            return
        }
        if (ext !in ALLOWED_PACKAGE_EXTS) {
            throw IllegalArgumentException("Unsupported format '.$ext'. Use .zip, .mp4, .webm, .gif, .png, .jpg, or .html")
        }
        if (ext == "zip") {
            ZipFile(file).use { zf ->
                val entries = zf.entries()
                var count = 0
                while (entries.hasMoreElements()) {
                    count++
                    val e = entries.nextElement()
                    val norm = e.name.replace('\\', '/')
                    if (norm.contains("../") || norm.startsWith("/")) {
                        throw IllegalArgumentException("Blocked unsafe path inside ZIP")
                    }
                    val innerExt = e.name.substringAfterLast('/', "").substringAfterLast('.', "").lowercase(Locale.US)
                    if (innerExt.isNotEmpty() && innerExt in BLOCKED_ZIP_INNER_EXTS) {
                        throw IllegalArgumentException("Blocked executable file inside ZIP: ${e.name}")
                    }
                }
                if (count == 0) throw IllegalArgumentException("ZIP archive is empty")
            }
        }
    }

    private fun extractBestPreviewFromZip(zipFile: File, outDir: File, baseName: String): File? {
        return runCatching {
            ZipFile(zipFile).use { zf ->
                var best: ZipEntry? = null
                var bestScore = -1
                val entries = zf.entries()
                while (entries.hasMoreElements()) {
                    val e = entries.nextElement()
                    if (e.isDirectory || e.size <= 0 || e.size > MAX_PREVIEW_BYTES) continue
                    val name = e.name.substringAfterLast('/')
                    val ext = name.substringAfterLast('.', "").lowercase(Locale.US)
                    if (ext !in IMAGE_EXTS) continue
                    val lower = name.lowercase(Locale.US)
                    val score = when {
                        lower == "preview.gif" && e.size <= 8L * 1024L * 1024L -> 100
                        lower in setOf("thumbnail.png", "thumbnail.jpg", "thumbnail.jpeg", "thumbnail.webp") -> 85
                        lower.contains("preview") && ext == "gif" && e.size <= 8L * 1024L * 1024L -> 75
                        lower.contains("thumb") || lower.contains("preview") -> 60
                        ext == "gif" && e.size <= 6L * 1024L * 1024L -> 40
                        else -> 10
                    }
                    if (score > bestScore) {
                        bestScore = score
                        best = e
                    }
                }
                val chosen = best ?: return@use null
                val ext = chosen.name.substringAfterLast('.', "jpg").lowercase(Locale.US)
                val outFile = File(outDir, "$baseName.$ext")
                zf.getInputStream(chosen).use { src ->
                    FileOutputStream(outFile).use { dst -> src.copyTo(dst) }
                }
                outFile
            }
        }.getOrNull()
    }

    private fun optimizePreviewImage(file: File): File {
        val ext = file.extension.lowercase(Locale.US)
        if (ext == "gif" || file.length() <= 900L * 1024L) return file
        return runCatching {
            val bmp = BitmapFactory.decodeFile(file.absolutePath) ?: return file
            val maxW = 960f
            val maxH = 540f
            val scale = minOf(maxW / bmp.width, maxH / bmp.height, 1f)
            val w = (bmp.width * scale).toInt().coerceAtLeast(1)
            val h = (bmp.height * scale).toInt().coerceAtLeast(1)
            val scaled = if (w != bmp.width || h != bmp.height) Bitmap.createScaledBitmap(bmp, w, h, true) else bmp
            val outDir = File(context.cacheDir, "discover_uploads").apply { mkdirs() }
            val outFile = File(outDir, "opt_${UUID.randomUUID().toString().take(6)}.jpg")
            FileOutputStream(outFile).use { fos ->
                scaled.compress(Bitmap.CompressFormat.JPEG, 86, fos)
            }
            if (scaled !== bmp) scaled.recycle()
            bmp.recycle()
            outFile
        }.getOrDefault(file)
    }

    private fun copyUriToTempFile(uri: Uri, prefix: String): File? {
        val cr = context.contentResolver
        var fileName = ""
        cr.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use { cursor ->
            if (cursor.moveToFirst()) {
                val idx = cursor.getColumnIndex(OpenableColumns.DISPLAY_NAME)
                if (idx >= 0) fileName = cursor.getString(idx).orEmpty()
            }
        }
        val ext = fileName.substringAfterLast('.', "zip").lowercase(Locale.US)
        val dir = File(context.cacheDir, "discover_uploads").apply { mkdirs() }
        val out = File(dir, "${prefix}_${UUID.randomUUID().toString().take(6)}.$ext")
        return runCatching {
            cr.openInputStream(uri)?.use { src ->
                FileOutputStream(out).use { dst -> src.copyTo(dst) }
            } ?: return null
            out
        }.getOrNull()
    }

    private fun uploadFileAnonymously(file: File, onProgress: (Int) -> Unit): String {
        val boundary = "----AliveWallBoundary${UUID.randomUUID().toString().replace("-", "")}"
        val total = file.length().coerceAtLeast(1L)
        val conn = (URL(ANONYMOUS_UPLOAD_ENDPOINT).openConnection() as HttpURLConnection).apply {
            connectTimeout = 20_000
            readTimeout = 180_000
            doOutput = true
            requestMethod = "POST"
            setChunkedStreamingMode(65536)
            setRequestProperty("User-Agent", "AliveWall-Android/1.0 (+$REPOSITORY_URL)")
            setRequestProperty("Content-Type", "multipart/form-data; boundary=$boundary")
        }
        try {
            BufferedOutputStream(conn.outputStream).use { out ->
                val part1 = "--$boundary\r\nContent-Disposition: form-data; name=\"reqtype\"\r\n\r\nfileupload\r\n"
                out.write(part1.toByteArray(Charsets.UTF_8))

                val safeName = file.name.replace("\"", "")
                val part2 = "--$boundary\r\nContent-Disposition: form-data; name=\"fileToUpload\"; filename=\"$safeName\"\r\nContent-Type: application/octet-stream\r\n\r\n"
                out.write(part2.toByteArray(Charsets.UTF_8))

                var sent = 0L
                var lastPct = -1
                FileInputStream(file).use { fis ->
                    val buf = ByteArray(65536)
                    while (true) {
                        val n = fis.read(buf)
                        if (n <= 0) break
                        out.write(buf, 0, n)
                        sent += n
                        val pct = ((sent * 100L) / total).toInt().coerceIn(0, 100)
                        if (pct != lastPct) {
                            lastPct = pct
                            onProgress(pct)
                        }
                    }
                }
                val end = "\r\n--$boundary--\r\n"
                out.write(end.toByteArray(Charsets.UTF_8))
                out.flush()
            }
            val code = conn.responseCode
            val body = (if (code in 200..299) conn.inputStream else conn.errorStream)
                ?.bufferedReader()?.use { it.readText() }?.trim().orEmpty()
            if (code !in 200..299 || !body.startsWith("https://", ignoreCase = true)) {
                throw IllegalStateException(body.ifBlank { "Upload host error (HTTP $code)" })
            }
            return body
        } finally {
            conn.disconnect()
        }
    }

    private suspend fun ensureAnonymousSession(): FirebaseSession = authMutex.withLock {
        if (cachedSession == null && sessionFile.exists()) {
            cachedSession = runCatching {
                val o = JSONObject(sessionFile.readText())
                FirebaseSession(
                    uid = o.optString("uid"),
                    idToken = o.optString("idToken"),
                    refreshToken = o.optString("refreshToken"),
                    expiresAtMs = o.optLong("expiresAtMs", 0L)
                )
            }.getOrNull()
        }

        val cur = cachedSession
        if (cur != null && cur.idToken.isNotBlank() && cur.uid.isNotBlank() &&
            cur.expiresAtMs > System.currentTimeMillis() + 120_000L
        ) {
            return@withLock cur
        }

        if (cur != null && cur.refreshToken.isNotBlank()) {
            val refreshed = refreshFirebaseToken(cur.refreshToken)
            if (refreshed != null) {
                cachedSession = refreshed
                saveSessionQuietly(refreshed)
                return@withLock refreshed
            }
        }

        val (code, body) = postJson(FIREBASE_SIGNUP_URL, """{"returnSecureToken":true}""", bearerToken = null)
        if (code !in 200..299) {
            throw IllegalStateException("Firebase anonymous sign-in failed (HTTP $code)")
        }
        val o = JSONObject(body)
        val expiresSec = o.optString("expiresIn", "3600").toLongOrNull()?.coerceAtLeast(60L) ?: 3600L
        val session = FirebaseSession(
            uid = o.getString("localId"),
            idToken = o.getString("idToken"),
            refreshToken = o.getString("refreshToken"),
            expiresAtMs = System.currentTimeMillis() + expiresSec * 1000L
        )
        cachedSession = session
        saveSessionQuietly(session)
        session
    }

    private fun refreshFirebaseToken(refreshToken: String): FirebaseSession? {
        var conn: HttpURLConnection? = null
        return try {
            val form = "grant_type=refresh_token&refresh_token=${Uri.encode(refreshToken)}"
            conn = (URL(FIREBASE_REFRESH_URL).openConnection() as HttpURLConnection).apply {
                connectTimeout = 10_000
                readTimeout = 10_000
                doOutput = true
                requestMethod = "POST"
                setRequestProperty("Content-Type", "application/x-www-form-urlencoded")
            }
            conn.outputStream.use { it.write(form.toByteArray(Charsets.UTF_8)) }
            if (conn.responseCode !in 200..299) return null
            val o = JSONObject(conn.inputStream.bufferedReader().use { it.readText() })
            val expiresSec = o.optString("expires_in", "3600").toLongOrNull()?.coerceAtLeast(60L) ?: 3600L
            FirebaseSession(
                uid = o.getString("user_id"),
                idToken = o.getString("id_token"),
                refreshToken = o.optString("refresh_token", refreshToken),
                expiresAtMs = System.currentTimeMillis() + expiresSec * 1000L
            )
        } catch (_: Throwable) {
            null
        } finally {
            conn?.disconnect()
        }
    }

    private suspend fun ensureValidGoogleSession(): GoogleCreatorSession? = googleAuthMutex.withLock {
        val cur = cachedGoogleSession ?: loadGoogleSessionFromDisk()?.also { cachedGoogleSession = it }
            ?: return@withLock null
        if (cur.idToken.isNotBlank() && cur.uid.isNotBlank() &&
            cur.expiresAtMs > System.currentTimeMillis() + 120_000L
        ) {
            return@withLock cur
        }
        val refreshed = refreshFirebaseToken(cur.refreshToken) ?: return@withLock null
        val updated = cur.copy(
            uid = refreshed.uid.ifBlank { cur.uid },
            idToken = refreshed.idToken,
            refreshToken = refreshed.refreshToken,
            expiresAtMs = refreshed.expiresAtMs
        )
        cachedGoogleSession = updated
        saveGoogleSessionQuietly(updated)
        _googleAccount.value = toPublicGoogleAccount(updated)
        updated
    }

    private fun loadGoogleSessionFromDisk(): GoogleCreatorSession? = runCatching {
        if (!googleSessionFile.exists()) return@runCatching null
        val o = JSONObject(googleSessionFile.readText())
        val uid = o.optString("uid")
        val refreshToken = o.optString("refreshToken")
        if (uid.isBlank() || refreshToken.isBlank()) return@runCatching null
        val pObj = o.optJSONObject("profile")
        val profile = pObj?.let {
            DiscoverCreatorProfile(
                uid = it.optString("uid", uid),
                displayName = it.optString("displayName"),
                handle = it.optString("handle"),
                bio = it.optString("bio"),
                photoUrl = it.optString("photoUrl"),
                socialLabel = it.optString("socialLabel"),
                socialUrl = it.optString("socialUrl")
            )
        }
        GoogleCreatorSession(
            uid = uid,
            idToken = o.optString("idToken"),
            refreshToken = refreshToken,
            expiresAtMs = o.optLong("expiresAtMs", 0L),
            displayName = o.optString("displayName", "AliveWall Creator"),
            email = o.optString("email"),
            photoUrl = o.optString("photoUrl"),
            profile = profile
        )
    }.getOrNull()

    private fun saveGoogleSessionQuietly(session: GoogleCreatorSession) {
        runCatching {
            val o = JSONObject().apply {
                put("uid", session.uid)
                put("idToken", session.idToken)
                put("refreshToken", session.refreshToken)
                put("expiresAtMs", session.expiresAtMs)
                put("displayName", session.displayName)
                put("email", session.email)
                put("photoUrl", session.photoUrl)
                session.profile?.let { p ->
                    put("profile", JSONObject().apply {
                        put("uid", p.uid)
                        put("displayName", p.displayName)
                        put("handle", p.handle)
                        put("bio", p.bio)
                        put("photoUrl", p.photoUrl)
                        put("socialLabel", p.socialLabel)
                        put("socialUrl", p.socialUrl)
                    })
                }
            }
            googleSessionFile.writeText(o.toString())
        }
    }

    private fun toPublicGoogleAccount(session: GoogleCreatorSession?): DiscoverGoogleAccount {
        if (session == null || session.uid.isBlank()) return DiscoverGoogleAccount()
        val (jwtEmail, emailVerified) = parseJwtEmailInfo(session.idToken)
        val effectiveEmail = jwtEmail.ifBlank { session.email }
        val isAdmin = emailVerified && effectiveEmail.equals(ADMIN_EMAIL, ignoreCase = true)
        val effectiveName = session.profile?.displayName?.ifBlank { null }
            ?: session.displayName.ifBlank { effectiveEmail.ifBlank { "Creator" } }
        return DiscoverGoogleAccount(
            isSignedIn = true,
            uid = session.uid,
            displayName = effectiveName,
            email = effectiveEmail,
            photoUrl = session.profile?.photoUrl?.ifBlank { null } ?: session.photoUrl,
            isAdminModerator = isAdmin,
            profile = session.profile
        )
    }

    private fun parseJwtEmailInfo(idToken: String): Pair<String, Boolean> {
        return runCatching {
            val parts = idToken.split('.')
            if (parts.size < 2) return "" to false
            val payloadBytes = Base64.decode(parts[1], Base64.URL_SAFE or Base64.NO_PADDING or Base64.NO_WRAP)
            val json = JSONObject(String(payloadBytes, Charsets.UTF_8))
            val email = json.optString("email", "")
            val verified = json.optBoolean("email_verified", false)
            email to verified
        }.getOrDefault("" to false)
    }

    private fun parseUrlEncodedParams(raw: String): Map<String, String> {
        if (raw.isBlank()) return emptyMap()
        val out = LinkedHashMap<String, String>()
        for (pair in raw.split('&')) {
            val idx = pair.indexOf('=')
            if (idx <= 0) continue
            val k = runCatching { URLDecoder.decode(pair.substring(0, idx), "UTF-8") }.getOrNull() ?: continue
            val v = runCatching { URLDecoder.decode(pair.substring(idx + 1), "UTF-8") }.getOrNull().orEmpty()
            out[k] = v
        }
        return out
    }

    private fun saveSessionQuietly(session: FirebaseSession) {
        runCatching {
            val o = JSONObject().apply {
                put("uid", session.uid)
                put("idToken", session.idToken)
                put("refreshToken", session.refreshToken)
                put("expiresAtMs", session.expiresAtMs)
            }
            sessionFile.writeText(o.toString())
        }
    }

    private fun postJson(url: String, jsonBody: String, bearerToken: String?): Pair<Int, String> {
        var conn: HttpURLConnection? = null
        return try {
            conn = (URL(url).openConnection() as HttpURLConnection).apply {
                connectTimeout = 14_000
                readTimeout = 16_000
                doOutput = true
                requestMethod = "POST"
                setRequestProperty("Content-Type", "application/json; charset=UTF-8")
                setRequestProperty("User-Agent", "AliveWall-Android/1.0 (+$REPOSITORY_URL)")
                if (!bearerToken.isNullOrBlank()) {
                    setRequestProperty("Authorization", "Bearer $bearerToken")
                }
            }
            conn.outputStream.use { it.write(jsonBody.toByteArray(Charsets.UTF_8)) }
            val code = conn.responseCode
            val stream = if (code in 200..299) conn.inputStream else conn.errorStream
            val body = stream?.bufferedReader()?.use { it.readText() }.orEmpty()
            code to body
        } finally {
            conn?.disconnect()
        }
    }
}
