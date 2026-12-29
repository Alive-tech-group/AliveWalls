package com.alivewall.app.theming

import android.Manifest
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.ServiceConnection
import android.content.pm.ApplicationInfo
import android.content.pm.PackageManager
import android.graphics.Bitmap
import android.os.Build
import android.os.IBinder
import android.os.ParcelFileDescriptor
import android.provider.Settings
import android.util.Log
import com.alivewall.app.data.EngineSettings
import com.alivewall.app.data.SystemColorBackend
import com.alivewall.app.data.WallpaperItem
import com.alivewall.app.data.WallpaperRepository
import com.alivewall.app.data.WallpaperType
import com.topjohnwu.superuser.ipc.RootService
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import moe.shizuku.server.IShizukuService
import rikka.shizuku.Shizuku
import java.io.BufferedReader
import java.io.File
import java.io.InputStreamReader
import java.util.concurrent.TimeUnit
import kotlin.concurrent.thread
import kotlin.coroutines.resume

data class SystemColorStatus(
    val shizukuRunning: Boolean = false,
    val shizukuGranted: Boolean = false,
    val shizukuUid: Int = -1,
    val rootAvailable: Boolean = false,
    val hasWriteSecureSettings: Boolean = false,
    val isSamsungDevice: Boolean = false,
    val currentSystemPaletteHex: String? = null,
    val lastAppliedHex: String? = null,
    val lastBackend: String? = null,
    val lastMessage: String? = null
)

data class ThemeApplyResult(
    val success: Boolean,
    val appliedHex: String? = null,
    val backendUsed: String = "Stock",
    val message: String
)

/**
 * Dual-Engine Material You (Monet) system color applier for AliveWall:
 *
 * 1. **Root / Shizuku-Root (UID 0)**:
 *    - Commits an atomic 137-token Android 12–16 `FabricatedOverlay` (`com.alivewall.app:alivewall_monet`)
 *      via `AliveRootOverlayService` (libsu `RootService`) or `ShizukuShellService` (UID 0),
 *      promoting priority & invalidating caches across all user profiles (including Samsung Dual Messenger).
 * 2. **Shizuku (ADB UID 2000) & Fallback**:
 *    - Runs directly via `IShizukuService.newProcess` (zero UserService timeouts on Samsung One UI).
 *    - On Samsung One UI: refreshes `android:SemWT_G_MonetPalette` (`cmd overlay list | grep`, disable -> enable),
 *      writes exact Android 12–16 `theme_customization_overlay_packages` JSON, and runs a 3.2s full-JSON
 *      re-assertion guard to defeat Samsung's asynchronous overwrite.
 */
class SystemColorThemer(
    private val context: Context,
    private val wallpaperRepository: WallpaperRepository
) {
    companion object {
        private const val TAG = "SystemColorThemer"
        const val SHIZUKU_REQUEST_CODE = 4401
        private const val SECURE_KEY = "theme_customization_overlay_packages"
        private const val PERM_WRITE_SECURE = Manifest.permission.WRITE_SECURE_SETTINGS
        private const val SAMSUNG_MONET_OVERLAY = "android:SemWT_G_MonetPalette"
        private const val SAMSUNG_GUARD_WINDOW_MS = 3200L
        private const val SAMSUNG_POLL_INTERVAL_MS = 250L
    }

    private val isSamsung: Boolean =
        Build.MANUFACTURER.equals("samsung", ignoreCase = true) ||
            Build.BRAND.equals("samsung", ignoreCase = true)

    private val _status = MutableStateFlow(SystemColorStatus(isSamsungDevice = isSamsung))
    val status: StateFlow<SystemColorStatus> = _status.asStateFlow()

    private val execMutex = Mutex()
    @Volatile
    private var shizukuService: IShizukuShellService? = null
    private var shizukuConnection: ServiceConnection? = null

    @Volatile
    private var rootOverlayService: IShizukuShellService? = null
    private var rootConnection: ServiceConnection? = null

    private val binderReceivedListener = Shizuku.OnBinderReceivedListener {
        refreshStatusSync()
    }
    private val binderDeadListener = Shizuku.OnBinderDeadListener {
        shizukuService = null
        refreshStatusSync()
    }
    private val permissionResultListener = Shizuku.OnRequestPermissionResultListener { code, grantResult ->
        if (code == SHIZUKU_REQUEST_CODE) {
            val granted = grantResult == PackageManager.PERMISSION_GRANTED
            _status.value = _status.value.copy(
                shizukuRunning = isShizukuBinderAlive(),
                shizukuGranted = granted,
                shizukuUid = currentShizukuUid(),
                hasWriteSecureSettings = hasWriteSecureSettings(),
                currentSystemPaletteHex = readCurrentSystemPaletteHex(),
                lastMessage = if (granted) "Shizuku permission granted" else "Shizuku permission denied"
            )
        }
    }

    init {
        runCatching {
            Shizuku.addBinderReceivedListenerSticky(binderReceivedListener)
            Shizuku.addBinderDeadListener(binderDeadListener)
            Shizuku.addRequestPermissionResultListener(permissionResultListener)
        }
        refreshStatusSync()
    }

    fun hasWriteSecureSettings(): Boolean {
        return context.checkSelfPermission(PERM_WRITE_SECURE) == PackageManager.PERMISSION_GRANTED
    }

    fun readCurrentOverlayJson(): String? {
        return runCatching {
            Settings.Secure.getString(context.contentResolver, SECURE_KEY)
        }.getOrNull()?.takeUnless { it.isBlank() || it == "null" }
    }

    fun readCurrentSystemPaletteHex(): String? {
        return MonetColorEngine.readActiveSystemPaletteHex(readCurrentOverlayJson())
    }

    fun isShizukuBinderAlive(): Boolean {
        return runCatching { Shizuku.pingBinder() }.getOrDefault(false)
    }

    fun currentShizukuUid(): Int {
        if (!isShizukuBinderAlive()) return -1
        return runCatching { Shizuku.getUid() }.getOrDefault(-1)
    }

    fun isShizukuGranted(): Boolean {
        if (!isShizukuBinderAlive()) return false
        return runCatching {
            !Shizuku.isPreV11() && Shizuku.checkSelfPermission() == PackageManager.PERMISSION_GRANTED
        }.getOrDefault(false)
    }

    fun requestShizukuPermission(): Boolean {
        if (!isShizukuBinderAlive()) {
            _status.value = _status.value.copy(
                shizukuRunning = false,
                shizukuGranted = false,
                shizukuUid = -1,
                lastMessage = "Start Shizuku app first"
            )
            return false
        }
        return runCatching {
            if (Shizuku.isPreV11()) {
                _status.value = _status.value.copy(lastMessage = "Update Shizuku to v11+")
                false
            } else if (Shizuku.checkSelfPermission() == PackageManager.PERMISSION_GRANTED) {
                refreshStatusSync()
                true
            } else {
                Shizuku.requestPermission(SHIZUKU_REQUEST_CODE)
                true
            }
        }.getOrDefault(false)
    }

    private fun refreshStatusSync() {
        val alive = isShizukuBinderAlive()
        val granted = if (alive) isShizukuGranted() else false
        _status.value = _status.value.copy(
            shizukuRunning = alive,
            shizukuGranted = granted,
            shizukuUid = if (alive) currentShizukuUid() else -1,
            hasWriteSecureSettings = hasWriteSecureSettings(),
            isSamsungDevice = isSamsung,
            currentSystemPaletteHex = readCurrentSystemPaletteHex()
        )
    }

    suspend fun refreshStatus(probeRoot: Boolean = false) {
        val alive = isShizukuBinderAlive()
        val granted = if (alive) isShizukuGranted() else false
        val rootOk = if (probeRoot) checkRootAvailable() else _status.value.rootAvailable || hasSuBinary()
        _status.value = _status.value.copy(
            shizukuRunning = alive,
            shizukuGranted = granted,
            shizukuUid = if (alive) currentShizukuUid() else -1,
            rootAvailable = rootOk,
            hasWriteSecureSettings = hasWriteSecureSettings(),
            isSamsungDevice = isSamsung,
            currentSystemPaletteHex = readCurrentSystemPaletteHex()
        )
    }

    fun hasSuBinary(): Boolean {
        val paths = listOf(
            "/system/bin/su",
            "/system/xbin/su",
            "/sbin/su",
            "/su/bin/su",
            "/data/adb/ksu/bin/su",
            "/data/adb/ap/bin/su",
            "/data/adb/magisk/su"
        )
        return paths.any { File(it).exists() }
    }

    suspend fun checkRootAvailable(): Boolean = withContext(Dispatchers.IO) {
        val res = runRootCommand("id")
        val ok = res.startsWith("OK:") && res.contains("uid=0")
        _status.value = _status.value.copy(
            rootAvailable = ok,
            hasWriteSecureSettings = hasWriteSecureSettings(),
            currentSystemPaletteHex = readCurrentSystemPaletteHex(),
            lastMessage = if (ok) "Root access verified (UID 0)" else "Root not granted or unavailable"
        )
        ok
    }

    suspend fun extractPaletteFor(item: WallpaperItem?, fallbackBitmap: Bitmap? = null): List<String> =
        withContext(Dispatchers.IO) {
            if (fallbackBitmap != null && !fallbackBitmap.isRecycled) {
                val extracted = MonetColorEngine.extractSeedColors(fallbackBitmap)
                if (extracted.isNotEmpty()) return@withContext extracted
            }
            if (item != null) {
                val thumbPath = item.thumbnailPath
                if (!thumbPath.isNullOrBlank()) {
                    val colors = MonetColorEngine.extractSeedColorsFromFile(File(thumbPath))
                    if (colors.isNotEmpty()) return@withContext colors
                }
                if (item.type == WallpaperType.LOCAL_IMAGE) {
                    val imgFile = wallpaperRepository.resolveLocalImageFile(item)
                    if (imgFile != null) {
                        val colors = MonetColorEngine.extractSeedColorsFromFile(imgFile)
                        if (colors.isNotEmpty()) return@withContext colors
                    }
                }
                return@withContext listOf("#${MonetColorEngine.normalizeHex6(item.accentHex)}")
            }
            listOf("#8B9BFF")
        }

    suspend fun syncWallpaperColors(
        item: WallpaperItem?,
        settings: EngineSettings,
        fallbackBitmap: Bitmap? = null,
        forceApply: Boolean = false
    ): ThemeApplyResult {
        if (!forceApply && !settings.systemColorSyncEnabled) {
            return ThemeApplyResult(false, message = "System Monet sync is off")
        }

        val extracted = extractPaletteFor(item, fallbackBitmap)
        val rawSeedHex = if (settings.monetUseCustomSeed) {
            "#${MonetColorEngine.normalizeHex6(settings.monetCustomSeedHex)}"
        } else {
            extracted.firstOrNull() ?: "#8B9BFF"
        }
        val secondarySeedHex = if (settings.monetUseCustomSeed) {
            extracted.firstOrNull { !it.equals(rawSeedHex, ignoreCase = true) }
        } else {
            extracted.getOrNull(1)
        }

        val tunedHex = MonetColorEngine.tuneSeedColor(
            seedHex = rawSeedHex,
            chromaScale = settings.monetChromaScale,
            lightnessBias = settings.monetLightnessBias
        )

        return applySeedColor(tunedHex, settings, secondarySeedHex = secondarySeedHex)
    }

    suspend fun applySeedColor(
        seedHex: String,
        settings: EngineSettings,
        secondarySeedHex: String? = null
    ): ThemeApplyResult = execMutex.withLock {
        withContext(Dispatchers.IO) {
            val normalizedHex = "#${MonetColorEngine.normalizeHex6(seedHex)}"
            val backend = resolveBackend(settings.systemColorBackend)
            val canDirect = settings.systemColorBackend != SystemColorBackend.STOCK && hasWriteSecureSettings()

            if (backend == SystemColorBackend.STOCK && !canDirect) {
                val msg = when (settings.systemColorBackend) {
                    SystemColorBackend.SHIZUKU -> "Shizuku not ready — start Shizuku & tap Grant Shizuku"
                    SystemColorBackend.ROOT -> "Root access unavailable"
                    SystemColorBackend.STOCK -> "Using stock Android WallpaperColors"
                    SystemColorBackend.AUTO -> "Connect Shizuku or Root first to override system Monet colors"
                }
                _status.value = _status.value.copy(
                    shizukuRunning = isShizukuBinderAlive(),
                    shizukuGranted = isShizukuGranted(),
                    shizukuUid = currentShizukuUid(),
                    hasWriteSecureSettings = hasWriteSecureSettings(),
                    currentSystemPaletteHex = readCurrentSystemPaletteHex(),
                    lastMessage = msg
                )
                return@withContext ThemeApplyResult(
                    success = settings.systemColorBackend == SystemColorBackend.STOCK,
                    appliedHex = normalizedHex,
                    backendUsed = "Stock",
                    message = msg
                )
            }

            // ENGINE 1 (ColorBlendr Root Engine): Atomic 137-token FabricatedOverlay via UID 0!
            // Works on Samsung One UI 6/7/8 (Quick Settings + Samsung apps + Google widgets + M3 apps!)
            var fabricatedApplied = false
            var fabricatedNote = ""
            val canUseRootOverlay = backend == SystemColorBackend.ROOT ||
                (backend == SystemColorBackend.SHIZUKU && currentShizukuUid() == 0)

            if (canUseRootOverlay) {
                val tokens = MonetColorEngine.generateSystemColorTokens(
                    seedHex = normalizedHex,
                    style = settings.monetStyle,
                    spec = settings.monetColorSpec,
                    secondarySeedHex = secondarySeedHex,
                    chromaScale = settings.monetChromaScale,
                    lightnessBias = settings.monetLightnessBias
                )
                val fabRes = if (backend == SystemColorBackend.ROOT) {
                    applyFabricatedViaRootService(tokens)
                } else {
                    applyFabricatedViaShizuku(tokens)
                }
                if (fabRes.startsWith("OK:")) {
                    fabricatedApplied = true
                    fabricatedNote = fabRes.removePrefix("OK:")
                } else {
                    fabricatedNote = fabRes
                    Log.w(TAG, "FabricatedOverlay failed: $fabRes")
                }
            }

            // ENGINE 2 (ColorBlendr Shizuku Engine): Exact `SemWT_G_MonetPalette` refresh +
            // `settings put secure theme_customization_overlay_packages` + 3.2s full-JSON re-assert!
            val existingFromShell = if (backend != SystemColorBackend.STOCK) {
                val raw = executeElevated(backend, "settings get secure $SECURE_KEY")
                if (raw.startsWith("OK:")) raw.removePrefix("OK:").trim().takeUnless { it == "null" || it.isBlank() }
                else null
            } else null
            val existingJson = existingFromShell ?: readCurrentOverlayJson()

            val payload = MonetColorEngine.buildOverlayJson(
                seedHex = normalizedHex,
                style = settings.monetStyle,
                existingJson = existingJson,
                sdkInt = Build.VERSION.SDK_INT
            )
            val escaped = MonetColorEngine.escapeForSingleQuotedShell(payload)

            var wroteSecure = false
            var samsungRefreshed = false
            var samsungReasserted = false
            var lastShellErr = ""
            var methodUsed = backend.label

            if (backend != SystemColorBackend.STOCK) {
                if (isSamsung) {
                    val stateRes = executeElevated(backend, "settings get system wallpapertheme_state")
                    if (stateRes.startsWith("OK:") && stateRes.removePrefix("OK:").trim() == "0") {
                        executeElevated(backend, "settings put system wallpapertheme_state 1")
                    }
                    samsungRefreshed = refreshSamsungMonetOverlay(backend)
                }

                val putRes = executeElevated(backend, "settings put secure $SECURE_KEY $escaped")
                if (putRes.startsWith("OK:")) {
                    wroteSecure = true
                    methodUsed = when {
                        fabricatedApplied && backend == SystemColorBackend.ROOT -> "Root FabricatedOverlay"
                        fabricatedApplied -> "Shizuku-Root FabricatedOverlay"
                        backend == SystemColorBackend.SHIZUKU -> "Shizuku (UID ${currentShizukuUid()})"
                        else -> "Root"
                    }
                } else {
                    lastShellErr = putRes.removePrefix("ERR:")
                }

                if (wroteSecure && samsungRefreshed) {
                    samsungReasserted = guardSamsungPaletteAgainstOverwrite(
                        backend = backend,
                        expectedJson = payload,
                        escapedPayload = escaped
                    )
                }
            }

            if (!wroteSecure && hasWriteSecureSettings()) {
                if (writeSecureSettingDirect(payload)) {
                    wroteSecure = true
                    methodUsed = if (fabricatedApplied) "Root FabricatedOverlay" else "Secure Settings"
                }
            }

            if (wroteSecure || fabricatedApplied) {
                val readBack = readCurrentSystemPaletteHex()
                val tags = buildList {
                    if (fabricatedApplied) add(fabricatedNote)
                    if (samsungRefreshed) add(if (samsungReasserted) "SemWT refreshed & locked" else "SemWT refreshed")
                    else if (isSamsung && !fabricatedApplied) add("SemWT not found")
                    if (!fabricatedApplied && fabricatedNote.startsWith("ERR:")) add(fabricatedNote)
                }.joinToString(" • ")
                val tagSuffix = if (tags.isNotEmpty()) " [$tags]" else ""
                val specTag = if (settings.monetStyle == com.alivewall.app.data.MonetStyle.CMF) "2026" else settings.monetColorSpec.label
                val msg = "Applied $normalizedHex (${settings.monetStyle.label} • $specTag) via $methodUsed$tagSuffix ✓"
                _status.value = _status.value.copy(
                    shizukuRunning = isShizukuBinderAlive(),
                    shizukuGranted = isShizukuGranted(),
                    shizukuUid = currentShizukuUid(),
                    hasWriteSecureSettings = hasWriteSecureSettings(),
                    currentSystemPaletteHex = readBack,
                    lastAppliedHex = normalizedHex,
                    lastBackend = methodUsed,
                    lastMessage = msg
                )
                ThemeApplyResult(
                    success = true,
                    appliedHex = normalizedHex,
                    backendUsed = methodUsed,
                    message = msg
                )
            } else {
                val detail = lastShellErr.ifBlank { fabricatedNote.ifBlank { "No elevated shell response" } }
                val msg = "Failed ($detail) [Shizuku UID=${currentShizukuUid()}]"
                Log.w(TAG, msg)
                _status.value = _status.value.copy(
                    shizukuRunning = isShizukuBinderAlive(),
                    shizukuGranted = isShizukuGranted(),
                    shizukuUid = currentShizukuUid(),
                    hasWriteSecureSettings = hasWriteSecureSettings(),
                    currentSystemPaletteHex = readCurrentSystemPaletteHex(),
                    lastMessage = msg
                )
                ThemeApplyResult(
                    success = false,
                    appliedHex = normalizedHex,
                    backendUsed = backend.label,
                    message = msg
                )
            }
        }
    }

    suspend fun resetSystemColors(settings: EngineSettings): ThemeApplyResult = execMutex.withLock {
        withContext(Dispatchers.IO) {
            val backend = resolveBackend(settings.systemColorBackend)
            if (backend == SystemColorBackend.ROOT) {
                runCatching { getOrBindRootOverlayService()?.clearFabricatedOverlay() }
            } else if (backend == SystemColorBackend.SHIZUKU && currentShizukuUid() == 0) {
                runCatching { getOrBindShizukuService()?.clearFabricatedOverlay() }
            }

            val existing = readCurrentOverlayJson()
            val resetJson = MonetColorEngine.buildResetOverlayJson(existing)
            val escaped = MonetColorEngine.escapeForSingleQuotedShell(resetJson)

            var samsungRefreshed = false
            val ok = when {
                backend != SystemColorBackend.STOCK -> {
                    if (isSamsung) {
                        samsungRefreshed = refreshSamsungMonetOverlay(backend)
                    }
                    val wrote = executeElevated(backend, "settings put secure $SECURE_KEY $escaped").startsWith("OK:")
                    if (wrote && samsungRefreshed) {
                        guardSamsungPaletteAgainstOverwrite(backend, resetJson, escaped)
                    }
                    wrote
                }
                hasWriteSecureSettings() ->
                    writeSecureSettingDirect(resetJson)
                else -> false
            }

            if (ok) {
                val msg = "Reset system Monet colors to wallpaper default"
                _status.value = _status.value.copy(
                    currentSystemPaletteHex = readCurrentSystemPaletteHex(),
                    lastAppliedHex = null,
                    lastBackend = backend.label,
                    lastMessage = msg
                )
                ThemeApplyResult(true, backendUsed = backend.label, message = msg)
            } else {
                val msg = "Connect Shizuku or Root to reset system Monet colors"
                _status.value = _status.value.copy(lastMessage = msg)
                ThemeApplyResult(false, backendUsed = backend.label, message = msg)
            }
        }
    }

    /**
     * Exact Samsung One UI `SemWT_G_MonetPalette` refresh:
     * Queries full `cmd overlay list | grep "android:SemWT_G_MonetPalette"` (never narrowed to `android`),
     * disables if enabled, then re-enables so Samsung rebuilds the Monet overlay.
     */
    private suspend fun refreshSamsungMonetOverlay(backend: SystemColorBackend): Boolean {
        val listRes = executeElevated(backend, "cmd overlay list | grep \"$SAMSUNG_MONET_OVERLAY\"")
        val listing = if (listRes.startsWith("OK:")) listRes.removePrefix("OK:") else {
            // Fallback in case grep returns exit code 1 or isn't present
            val full = executeElevated(backend, "cmd overlay list")
            if (full.startsWith("OK:")) {
                full.removePrefix("OK:").lineSequence()
                    .firstOrNull { it.contains(SAMSUNG_MONET_OVERLAY) }
                    .orEmpty()
            } else ""
        }
        if (!listing.contains(SAMSUNG_MONET_OVERLAY)) return false
        val currentlyEnabled = listing.contains("[x]", ignoreCase = true)
        if (currentlyEnabled) {
            executeElevated(backend, "cmd overlay disable $SAMSUNG_MONET_OVERLAY")
        }
        executeElevated(backend, "cmd overlay enable $SAMSUNG_MONET_OVERLAY")
        return true
    }

    /**
     * Exact Samsung One UI overwrite guard:
     * Polls `settings get secure theme_customization_overlay_packages` every 250ms for 3.2s;
     * if Samsung's daemon wipes or changes the JSON string, immediately re-writes our exact payload!
     */
    private suspend fun guardSamsungPaletteAgainstOverwrite(
        backend: SystemColorBackend,
        expectedJson: String,
        escapedPayload: String
    ): Boolean {
        val target = expectedJson.trim()
        val deadline = System.currentTimeMillis() + SAMSUNG_GUARD_WINDOW_MS
        while (System.currentTimeMillis() < deadline) {
            delay(SAMSUNG_POLL_INTERVAL_MS)
            val currentRes = executeElevated(backend, "settings get secure $SECURE_KEY")
            val current = if (currentRes.startsWith("OK:")) {
                currentRes.removePrefix("OK:").trim()
            } else {
                readCurrentOverlayJson()?.trim().orEmpty()
            }
            if (current != target) {
                executeElevated(backend, "settings put secure $SECURE_KEY $escapedPayload")
                return true
            }
        }
        return false
    }

    private suspend fun executeElevated(backend: SystemColorBackend, command: String): String {
        return when (backend) {
            SystemColorBackend.SHIZUKU -> runShizukuCommand(command)
            SystemColorBackend.ROOT -> runRootCommand(command)
            else -> "ERR:NO_BACKEND"
        }
    }

    private suspend fun runShizukuCommand(command: String): String {
        val direct = runViaShizukuNewProcess(command)
        if (direct.startsWith("OK:")) return direct
        val service = getOrBindShizukuService() ?: return direct
        return runCatching {
            service.runShell(command) ?: direct
        }.getOrElse { err ->
            shizukuService = null
            "ERR:${err.message ?: "IPC_ERROR"}"
        }
    }

    private fun runViaShizukuNewProcess(command: String): String {
        return try {
            val binder = Shizuku.getBinder() ?: return "ERR:NO_SHIZUKU_BINDER"
            val remote = IShizukuService.Stub.asInterface(binder)
                .newProcess(arrayOf("sh", "-c", command), null, null)
                ?: return "ERR:SHIZUKU_NEWPROCESS_NULL"

            var errText = ""
            val errThread = thread(name = "AliveShizukuErr") {
                errText = runCatching {
                    ParcelFileDescriptor.AutoCloseInputStream(remote.errorStream)
                        .bufferedReader()
                        .use { it.readText() }
                }.getOrDefault("")
            }
            val outText = runCatching {
                ParcelFileDescriptor.AutoCloseInputStream(remote.inputStream)
                    .bufferedReader()
                    .use { it.readText() }
            }.getOrDefault("")
            val exitCode = remote.waitFor()
            errThread.join(2_000L)
            runCatching { remote.destroy() }

            if (exitCode == 0) {
                "OK:${outText.trim()}"
            } else {
                val err = errText.trim().ifBlank { outText.trim() }
                "ERR:EXIT_${exitCode}:$err"
            }
        } catch (t: Throwable) {
            "ERR:${t.javaClass.simpleName}:${t.message ?: "NEWPROCESS_FAILED"}"
        }
    }

    private suspend fun applyFabricatedViaRootService(tokens: LinkedHashMap<String, Int>): String {
        val service = getOrBindRootOverlayService() ?: return "ERR:ROOT_SERVICE_BIND_FAILED"
        val names = tokens.keys.toTypedArray()
        val colors = tokens.values.toIntArray()
        return runCatching {
            service.applyFabricatedOverlay(names, colors) ?: "ERR:NULL_RESULT"
        }.getOrElse { err ->
            rootOverlayService = null
            "ERR:${err.message ?: "ROOT_IPC_ERROR"}"
        }
    }

    private suspend fun applyFabricatedViaShizuku(tokens: LinkedHashMap<String, Int>): String {
        val service = getOrBindShizukuService() ?: return "ERR:SHIZUKU_BIND_FAILED"
        val names = tokens.keys.toTypedArray()
        val colors = tokens.values.toIntArray()
        return runCatching {
            service.applyFabricatedOverlay(names, colors) ?: "ERR:NULL_RESULT"
        }.getOrElse { err ->
            shizukuService = null
            "ERR:${err.message ?: "IPC_ERROR"}"
        }
    }

    private fun writeSecureSettingDirect(jsonPayload: String): Boolean {
        return runCatching {
            Settings.Secure.putString(context.contentResolver, SECURE_KEY, jsonPayload)
        }.onFailure { err ->
            Log.w(TAG, "Direct Settings.Secure.putString failed", err)
        }.getOrDefault(false)
    }

    private suspend fun resolveBackend(preferred: SystemColorBackend): SystemColorBackend {
        val shizukuOk = isShizukuGranted()
        return when (preferred) {
            SystemColorBackend.STOCK -> SystemColorBackend.STOCK
            SystemColorBackend.SHIZUKU -> if (shizukuOk) SystemColorBackend.SHIZUKU else SystemColorBackend.STOCK
            SystemColorBackend.ROOT -> if (_status.value.rootAvailable || checkRootAvailable()) {
                SystemColorBackend.ROOT
            } else {
                SystemColorBackend.STOCK
            }
            SystemColorBackend.AUTO -> when {
                // Prefer Root when genuinely available so 137-token FabricatedOverlay runs on Samsung One UI!
                _status.value.rootAvailable -> SystemColorBackend.ROOT
                shizukuOk -> SystemColorBackend.SHIZUKU
                hasSuBinary() && checkRootAvailable() -> SystemColorBackend.ROOT
                else -> SystemColorBackend.STOCK
            }
        }
    }

    private suspend fun getOrBindRootOverlayService(): IShizukuShellService? {
        val existing = rootOverlayService
        if (existing != null && runCatching { existing.asBinder().pingBinder() }.getOrDefault(false)) {
            return existing
        }
        return withContext(Dispatchers.Main) {
            withTimeoutOrNull(6_000L) {
                suspendCancellableCoroutine { cont ->
                    val conn = object : ServiceConnection {
                        override fun onServiceConnected(name: ComponentName?, binder: IBinder?) {
                            val svc = if (binder != null && binder.pingBinder()) {
                                IShizukuShellService.Stub.asInterface(binder)
                            } else null
                            rootOverlayService = svc
                            if (cont.isActive) cont.resume(svc)
                        }

                        override fun onServiceDisconnected(name: ComponentName?) {
                            rootOverlayService = null
                        }
                    }
                    rootConnection = conn
                    runCatching {
                        val intent = Intent(context, AliveRootOverlayService::class.java)
                        RootService.bind(intent, conn)
                    }.onFailure { err ->
                        Log.w(TAG, "RootService.bind failed", err)
                        if (cont.isActive) cont.resume(null)
                    }
                }
            }
        }
    }

    private suspend fun getOrBindShizukuService(): IShizukuShellService? {
        val existing = shizukuService
        if (existing != null && runCatching { existing.asBinder().pingBinder() }.getOrDefault(false)) {
            return existing
        }
        if (!isShizukuGranted()) return null

        val isDebuggable = (context.applicationInfo.flags and ApplicationInfo.FLAG_DEBUGGABLE) != 0
        val versionCode = runCatching {
            context.packageManager.getPackageInfo(context.packageName, 0).longVersionCode.toInt()
        }.getOrDefault(3)

        val userServiceArgs = Shizuku.UserServiceArgs(
            ComponentName(context.packageName, ShizukuShellService::class.java.name)
        )
            .daemon(false)
            .processNameSuffix("monet_shell")
            .debuggable(isDebuggable)
            .version(versionCode)

        return withTimeoutOrNull(5_000L) {
            suspendCancellableCoroutine { cont ->
                val connection = object : ServiceConnection {
                    override fun onServiceConnected(name: ComponentName?, binder: IBinder?) {
                        val svc = if (binder != null && binder.pingBinder()) {
                            IShizukuShellService.Stub.asInterface(binder)
                        } else null
                        shizukuService = svc
                        if (cont.isActive) cont.resume(svc)
                    }

                    override fun onServiceDisconnected(name: ComponentName?) {
                        shizukuService = null
                    }
                }
                shizukuConnection = connection
                runCatching {
                    Shizuku.bindUserService(userServiceArgs, connection)
                }.onFailure { err ->
                    Log.w(TAG, "Shizuku bindUserService failed", err)
                    if (cont.isActive) cont.resume(null)
                }
            }
        }
    }

    private fun runRootCommand(command: String): String {
        return try {
            val process = ProcessBuilder("su", "-c", command)
                .redirectErrorStream(true)
                .start()
            val out = StringBuilder()
            BufferedReader(InputStreamReader(process.inputStream)).use { reader ->
                var line: String?
                while (reader.readLine().also { line = it } != null) {
                    if (out.isNotEmpty()) out.append('\n')
                    out.append(line)
                }
            }
            val finished = process.waitFor(8, TimeUnit.SECONDS)
            if (!finished) {
                process.destroyForcibly()
                return "ERR:TIMEOUT"
            }
            if (process.exitValue() == 0) {
                "OK:$out"
            } else {
                "ERR:EXIT_${process.exitValue()}:$out"
            }
        } catch (t: Throwable) {
            "ERR:${t.message ?: "SU_FAILED"}"
        }
    }
}
