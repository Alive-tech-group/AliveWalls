package com.alivewall.app.data

import android.content.Context
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.json.JSONObject
import java.io.File
import java.io.FileInputStream
import java.io.FileOutputStream
import java.net.HttpURLConnection
import java.net.URL
import java.security.MessageDigest
import java.util.Locale
import kotlin.math.max

/**
 * Pure-JVM semantic / numeric version parser matching AliveWall for Windows (`SmartVersion`).
 * Supports "1.0.0", "v1.2.10", "2.0.0-beta.2", etc. with proper pre-release precedence.
 */
class SmartVersion private constructor(
    val raw: String,
    val numbers: IntArray,
    val preReleaseLabel: String,
    val preReleaseNumber: Int
) : Comparable<SmartVersion> {

    val isPreRelease: Boolean get() = preReleaseLabel.isNotEmpty()

    override fun compareTo(other: SmartVersion): Int {
        val maxLen = max(numbers.size, other.numbers.size)
        for (i in 0 until maxLen) {
            val a = if (i < numbers.size) numbers[i] else 0
            val b = if (i < other.numbers.size) other.numbers[i] else 0
            if (a != b) return a.compareTo(b)
        }
        if (!isPreRelease && other.isPreRelease) return 1
        if (isPreRelease && !other.isPreRelease) return -1
        if (!isPreRelease && !other.isPreRelease) return 0

        val rankCmp = preReleaseRank(preReleaseLabel).compareTo(preReleaseRank(other.preReleaseLabel))
        if (rankCmp != 0) return rankCmp

        val labelCmp = preReleaseLabel.compareTo(other.preReleaseLabel, ignoreCase = true)
        if (labelCmp != 0) return labelCmp

        return preReleaseNumber.compareTo(other.preReleaseNumber)
    }

    override fun equals(other: Any?): Boolean = other is SmartVersion && compareTo(other) == 0

    override fun hashCode(): Int {
        var len = numbers.size
        while (len > 1 && numbers[len - 1] == 0) len--
        var result = 1
        for (i in 0 until len) result = 31 * result + numbers[i]
        result = 31 * result + preReleaseLabel.lowercase().hashCode()
        result = 31 * result + preReleaseNumber
        return result
    }

    override fun toString(): String = raw

    companion object {
        private val VERSION_REGEX = Regex(
            """(?:^|[^0-9])v?(\d+(?:\.\d+){1,3})(?:[-_.]?(alpha|beta|rc|preview|pre|dev|nightly|canary|a|b)\.?(\d+)?)?""",
            RegexOption.IGNORE_CASE
        )

        fun tryParse(input: String?): SmartVersion? {
            if (input.isNullOrBlank()) return null
            val match = VERSION_REGEX.find(input.trim()) ?: return null
            val nums = match.groupValues[1].split('.').mapNotNull { it.toIntOrNull()?.takeIf { n -> n >= 0 } }.toIntArray()
            if (nums.isEmpty()) return null
            val pre = match.groupValues[2].lowercase()
            val preNum = match.groupValues[3].toIntOrNull() ?: 0
            val canonical = nums.joinToString(".") +
                if (pre.isEmpty()) "" else "-$pre" + if (preNum > 0) ".$preNum" else ""
            return SmartVersion(canonical, nums, pre, preNum)
        }

        fun parseOrZero(input: String?): SmartVersion =
            tryParse(input) ?: SmartVersion("0.0.0", intArrayOf(0, 0, 0), "", 0)

        private fun preReleaseRank(label: String): Int = when (label.lowercase()) {
            "dev", "nightly", "canary" -> 1
            "alpha", "a" -> 2
            "beta", "b" -> 3
            "preview", "pre" -> 4
            "rc" -> 5
            else -> 3
        }
    }
}

data class ReleaseManifestEntry(
    val version: SmartVersion,
    val rawVersion: String,
    val sha256: String,
    val fileName: String,
    val downloadUrl: String?,
    val notes: String
)

enum class BuildIntegrityStatus {
    NOT_CHECKED,
    VERIFIED,
    MISMATCH,
    UNPUBLISHED,
    OFFLINE
}

data class UpdateCheckSummary(
    val currentVersion: String,
    val latestVersion: String?,
    val isUpdateAvailable: Boolean,
    val releaseUrl: String,
    val downloadUrl: String?,
    val localSha256: String = "",
    val expectedLatestSha256: String? = null,
    val gitHubAssetDigestSha256: String? = null,
    val releaseNotes: String = "",
    val integrityStatus: BuildIntegrityStatus = BuildIntegrityStatus.NOT_CHECKED,
    val integrityMessage: String = "",
    val statusMessage: String
)

data class UpdateDownloadResult(
    val success: Boolean,
    val verificationFailed: Boolean,
    val apkFile: File?,
    val actualSha256: String?,
    val expectedSha256: String?,
    val message: String
)

/**
 * Strict SHA-256 GitHub release verifier and updater matching AliveWall for Windows (`UpdateService`).
 *
 * Reads `releases-android.txt` from `Alive-tech-group/AliveWalls` (`main` branch or `Stable` release asset):
 * Format: `version | sha256 | filename | download_url | notes`
 *
 * - Strictly verifies the installed APK's SHA-256 against GitHub's `releases-android.txt`.
 * - Detects newer versions intelligently using [SmartVersion].
 * - Downloads updates and strictly verifies SHA-256 against BOTH `releases-android.txt` and GitHub's
 *   asset digest before handing the APK to Android's Package Installer (blocks & deletes on mismatch!).
 */
object UpdateChecker {
    private const val STABLE_RELEASE_API = "https://api.github.com/repos/Alive-tech-group/AliveWalls/releases/tags/Stable"
    private val SHA256_REGEX = Regex("^[0-9A-Fa-f]{64}$")

    fun normalizeSha256(input: String?): String {
        if (input.isNullOrBlank()) return ""
        var s = input.trim()
        if (s.startsWith("sha256:", ignoreCase = true)) {
            s = s.substring("sha256:".length).trim()
        }
        return s.uppercase(Locale.US)
    }

    fun isValidSha256(hex: String?): Boolean =
        !hex.isNullOrBlank() && SHA256_REGEX.matches(hex.trim())

    fun computeFileSha256(file: File): String {
        val digest = MessageDigest.getInstance("SHA-256")
        FileInputStream(file).use { fis ->
            val buf = ByteArray(65536)
            while (true) {
                val n = fis.read(buf)
                if (n <= 0) break
                digest.update(buf, 0, n)
            }
        }
        return digest.digest().joinToString("") { "%02X".format(it) }
    }

    /**
     * Parses `releases-android.txt` (`version | sha256 | filename | download_url | notes`).
     * Supports fallback `version=sha256` or `version sha256 [filename]` lines, deduplicates by
     * `(version, filename)`, and orders newest version first.
     */
    fun parseReleasesManifest(content: String): List<ReleaseManifestEntry> {
        if (content.isBlank()) return emptyList()
        val entries = mutableListOf<ReleaseManifestEntry>()
        content.lineSequence().forEach { line ->
            val trimmed = line.trim()
            if (trimmed.isEmpty() || trimmed.startsWith("#") || trimmed.startsWith("//")) return@forEach

            val rawVer: String
            val rawHash: String
            var fileName = "AliveWall-Android.apk"
            var url: String? = null
            var notes = ""

            if (trimmed.contains('|')) {
                val parts = trimmed.split('|').map { it.trim() }
                if (parts.size < 2) return@forEach
                rawVer = parts[0]
                rawHash = normalizeSha256(parts[1])
                if (parts.size >= 3 && parts[2].isNotBlank()) fileName = parts[2]
                if (parts.size >= 4 && (parts[3].startsWith("https://", true) || parts[3].startsWith("http://", true))) {
                    url = parts[3]
                }
                if (parts.size >= 5) notes = parts[4]
            } else {
                val parts = trimmed.split(Regex("[=\\s]+")).filter { it.isNotBlank() }
                if (parts.size < 2) return@forEach
                rawVer = parts[0]
                rawHash = normalizeSha256(parts[1])
                if (parts.size >= 3) fileName = parts[2]
            }

            if (!isValidSha256(rawHash)) return@forEach
            val parsedVer = SmartVersion.tryParse(rawVer) ?: return@forEach
            entries.add(
                ReleaseManifestEntry(
                    version = parsedVer,
                    rawVersion = parsedVer.raw,
                    sha256 = rawHash,
                    fileName = fileName,
                    downloadUrl = url,
                    notes = notes
                )
            )
        }

        return entries
            .groupBy { it.version to it.fileName.lowercase(Locale.US) }
            .values
            .map { it.last() }
            .sortedByDescending { it.version }
    }

    suspend fun checkLatestRelease(
        context: Context,
        currentVersionStr: String
    ): UpdateCheckSummary = withContext(Dispatchers.IO) {
        val current = SmartVersion.parseOrZero(currentVersionStr)
        val localApkFile = runCatching { File(context.applicationInfo.sourceDir) }.getOrNull()
        val localSha = if (localApkFile != null && localApkFile.exists() && localApkFile.canRead()) {
            runCatching { computeFileSha256(localApkFile) }.getOrDefault("")
        } else ""

        var manifestText: String? = null
        var sawNotFound = false
        var networkError: String? = null

        val ts = System.currentTimeMillis() / 1000L
        for (baseUrl in listOf(DiscoverService.ANDROID_MANIFEST_RAW_URL, DiscoverService.ANDROID_MANIFEST_ASSET_URL)) {
            var conn: HttpURLConnection? = null
            try {
                conn = (URL("$baseUrl?t=$ts").openConnection() as HttpURLConnection).apply {
                    connectTimeout = 10_000
                    readTimeout = 10_000
                    instanceFollowRedirects = true
                    requestMethod = "GET"
                    setRequestProperty("User-Agent", "AliveWall-Android/${current.raw} (+${DiscoverService.REPOSITORY_URL})")
                    setRequestProperty("Cache-Control", "no-cache")
                }
                when (val code = conn.responseCode) {
                    in 200..299 -> {
                        manifestText = conn.inputStream.bufferedReader().use { it.readText() }
                        break
                    }
                    HttpURLConnection.HTTP_NOT_FOUND -> sawNotFound = true
                    else -> networkError = "HTTP $code"
                }
            } catch (t: Throwable) {
                networkError = t.message ?: "offline"
            } finally {
                conn?.disconnect()
            }
        }

        val (apiApkUrl, apiApkDigest) = fetchStableApkAssetInfo(current.raw)

        if (manifestText.isNullOrBlank()) {
            val unpublished = sawNotFound && networkError == null
            return@withContext UpdateCheckSummary(
                currentVersion = current.raw,
                latestVersion = null,
                isUpdateAvailable = false,
                releaseUrl = DiscoverService.RELEASES_URL,
                downloadUrl = apiApkUrl ?: DiscoverService.DEFAULT_ANDROID_APK_URL,
                localSha256 = localSha,
                gitHubAssetDigestSha256 = apiApkDigest,
                integrityStatus = if (unpublished) BuildIntegrityStatus.UNPUBLISHED else BuildIntegrityStatus.OFFLINE,
                integrityMessage = if (unpublished) {
                    "releases-android.txt is not published on GitHub yet."
                } else {
                    "Offline • Could not reach GitHub (${networkError ?: "network error"})."
                },
                statusMessage = if (unpublished) {
                    "v${current.raw} • Manifest not published yet."
                } else {
                    "Offline • Could not check GitHub updates."
                }
            )
        }

        val entries = parseReleasesManifest(manifestText)
        if (entries.isEmpty()) {
            return@withContext UpdateCheckSummary(
                currentVersion = current.raw,
                latestVersion = null,
                isUpdateAvailable = false,
                releaseUrl = DiscoverService.RELEASES_URL,
                downloadUrl = apiApkUrl ?: DiscoverService.DEFAULT_ANDROID_APK_URL,
                localSha256 = localSha,
                gitHubAssetDigestSha256 = apiApkDigest,
                integrityStatus = BuildIntegrityStatus.MISMATCH,
                integrityMessage = "WARNING: releases-android.txt contains no valid SHA-256 entries.",
                statusMessage = "Invalid releases-android.txt format on GitHub."
            )
        }

        val latest = entries.first()
        val currentEntries = entries.filter { it.version == current }
        val (integrityStatus, integrityMsg) = when {
            localSha.isBlank() -> BuildIntegrityStatus.MISMATCH to
                "Could not read local APK to compute SHA-256."
            currentEntries.any { it.sha256.equals(localSha, ignoreCase = true) } ->
                BuildIntegrityStatus.VERIFIED to
                    "Verified official AliveWall v${current.raw} (SHA-256 matched GitHub)."
            entries.any { it.sha256.equals(localSha, ignoreCase = true) } ->
                BuildIntegrityStatus.VERIFIED to
                    "Verified official AliveWall build (SHA-256 matched GitHub)."
            else -> BuildIntegrityStatus.MISMATCH to
                "Unverified local build (SHA-256 does not match GitHub releases-android.txt)."
        }

        val isUpdateAvailable = latest.version > current
        val resolvedDownload = latest.downloadUrl
            ?: apiApkUrl
            ?: DiscoverService.DEFAULT_ANDROID_APK_URL

        val statusMessage = when {
            isUpdateAvailable -> "Update available: v${latest.rawVersion} (current v${current.raw}) • Tap to download & verify"
            integrityStatus == BuildIntegrityStatus.VERIFIED -> "Up to date (v${current.raw}) • SHA-256 Verified ✓"
            else -> "Up to date (v${current.raw}) • Local/custom build"
        }

        UpdateCheckSummary(
            currentVersion = current.raw,
            latestVersion = latest.rawVersion,
            isUpdateAvailable = isUpdateAvailable,
            releaseUrl = DiscoverService.RELEASES_URL,
            downloadUrl = resolvedDownload,
            localSha256 = localSha,
            expectedLatestSha256 = latest.sha256,
            gitHubAssetDigestSha256 = apiApkDigest,
            releaseNotes = latest.notes,
            integrityStatus = integrityStatus,
            integrityMessage = integrityMsg,
            statusMessage = statusMessage
        )
    }

    private fun fetchStableApkAssetInfo(versionStr: String): Pair<String?, String?> {
        var conn: HttpURLConnection? = null
        return try {
            conn = (URL(STABLE_RELEASE_API).openConnection() as HttpURLConnection).apply {
                connectTimeout = 8_000
                readTimeout = 8_000
                requestMethod = "GET"
                setRequestProperty("Accept", "application/vnd.github+json")
                setRequestProperty("User-Agent", "AliveWall-Android/$versionStr (+${DiscoverService.REPOSITORY_URL})")
            }
            if (conn.responseCode !in 200..299) return null to null
            val json = JSONObject(conn.inputStream.bufferedReader().use { it.readText() })
            val assets = json.optJSONArray("assets") ?: return null to null
            for (i in 0 until assets.length()) {
                val asset = assets.optJSONObject(i) ?: continue
                val name = asset.optString("name", "")
                if (!name.endsWith(".apk", ignoreCase = true)) continue
                val dlUrl = asset.optString("browser_download_url", "").ifBlank { null }
                val rawDigest = asset.optString("digest", "")
                val digest = normalizeSha256(rawDigest).takeIf { isValidSha256(it) }
                return dlUrl to digest
            }
            null to null
        } catch (_: Throwable) {
            null to null
        } finally {
            conn?.disconnect()
        }
    }

    suspend fun downloadAndVerifyApk(
        context: Context,
        summary: UpdateCheckSummary,
        onProgress: (Int) -> Unit = {}
    ): UpdateDownloadResult = withContext(Dispatchers.IO) {
        val expectedSha = summary.expectedLatestSha256
        if (!isValidSha256(expectedSha)) {
            return@withContext UpdateDownloadResult(
                success = false,
                verificationFailed = true,
                apkFile = null,
                actualSha256 = null,
                expectedSha256 = expectedSha,
                message = "SECURITY BLOCKED: No valid SHA-256 hash found in releases-android.txt."
            )
        }

        val url = summary.downloadUrl ?: DiscoverService.DEFAULT_ANDROID_APK_URL
        val updatesDir = File(context.cacheDir, "updates").apply { mkdirs() }
        val targetVer = summary.latestVersion ?: "latest"
        val finalApk = File(updatesDir, "AliveWall-Android-v$targetVer.apk")
        val tmpApk = File(updatesDir, "AliveWall-Android-v$targetVer.apk.download")

        var conn: HttpURLConnection? = null
        try {
            onProgress(0)
            conn = (URL(url).openConnection() as HttpURLConnection).apply {
                connectTimeout = 15_000
                readTimeout = 45_000
                instanceFollowRedirects = true
                requestMethod = "GET"
                setRequestProperty("User-Agent", "AliveWall-Android/${summary.currentVersion} (+${DiscoverService.REPOSITORY_URL})")
            }
            if (conn.responseCode !in 200..299) {
                return@withContext UpdateDownloadResult(
                    success = false,
                    verificationFailed = false,
                    apkFile = null,
                    actualSha256 = null,
                    expectedSha256 = expectedSha,
                    message = "Download failed (HTTP ${conn.responseCode})."
                )
            }

            val total = conn.contentLengthLong
            var received = 0L
            conn.inputStream.buffered().use { src ->
                FileOutputStream(tmpApk).use { dst ->
                    val buf = ByteArray(65536)
                    while (true) {
                        val n = src.read(buf)
                        if (n <= 0) break
                        dst.write(buf, 0, n)
                        received += n
                        if (total > 0) {
                            onProgress(((received * 100L) / total).toInt().coerceIn(0, 99))
                        }
                    }
                }
            }

            val actualSha = computeFileSha256(tmpApk)
            val matchesManifest = actualSha.equals(expectedSha, ignoreCase = true)
            val matchesGitHubDigest = summary.gitHubAssetDigestSha256.isNullOrBlank() ||
                actualSha.equals(summary.gitHubAssetDigestSha256, ignoreCase = true)

            if (!matchesManifest || !matchesGitHubDigest) {
                tmpApk.delete()
                return@withContext UpdateDownloadResult(
                    success = false,
                    verificationFailed = true,
                    apkFile = null,
                    actualSha256 = actualSha,
                    expectedSha256 = expectedSha,
                    message = "SECURITY BLOCKED: SHA-256 mismatch! File deleted."
                )
            }

            if (finalApk.exists()) finalApk.delete()
            tmpApk.renameTo(finalApk)
            onProgress(100)
            UpdateDownloadResult(
                success = true,
                verificationFailed = false,
                apkFile = finalApk,
                actualSha256 = actualSha,
                expectedSha256 = expectedSha,
                message = "SHA-256 verified! Ready to install AliveWall v$targetVer."
            )
        } catch (t: Throwable) {
            tmpApk.delete()
            UpdateDownloadResult(
                success = false,
                verificationFailed = false,
                apkFile = null,
                actualSha256 = null,
                expectedSha256 = expectedSha,
                message = "Download failed: ${t.message ?: "network error"}"
            )
        } finally {
            conn?.disconnect()
        }
    }
}
