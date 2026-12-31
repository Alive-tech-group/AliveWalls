package com.alivewall.app.ui

import android.app.Application
import android.app.WallpaperManager
import android.content.ComponentName
import android.graphics.Bitmap
import android.net.Uri
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import com.alivewall.app.AliveWallApp
import com.alivewall.app.data.DiscoverCatalogResult
import com.alivewall.app.data.DiscoverCreatorProfile
import com.alivewall.app.data.DiscoverGoogleAccount
import com.alivewall.app.data.DiscoverUploadProgress
import com.alivewall.app.data.DiscoverUploadRequest
import com.alivewall.app.data.DiscoverWallpaperEntry
import com.alivewall.app.data.EngineSettings
import com.alivewall.app.data.LivelyPropertiesParser
import com.alivewall.app.data.LivelyProperty
import com.alivewall.app.data.PerformanceProfile
import com.alivewall.app.data.UpdateCheckSummary
import com.alivewall.app.data.UpdateCheckWorker
import com.alivewall.app.data.UpdateChecker
import com.alivewall.app.data.WallpaperCommand
import com.alivewall.app.data.WallpaperItem
import com.alivewall.app.data.WallpaperPreset
import com.alivewall.app.data.WallpaperStateBus
import com.alivewall.app.data.WallpaperType
import com.alivewall.app.data.WallpaperVisualEffects
import com.alivewall.app.service.AliveWallpaperService
import com.alivewall.app.theming.SystemColorStatus
import com.alivewall.app.ui.components.AliveTab
import com.alivewall.app.ui.components.ThumbnailCache
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File
import java.io.FileOutputStream

class MainViewModel(application: Application) : AndroidViewModel(application) {

    private val app = application as AliveWallApp
    private val settingsRepo = app.settingsRepository
    private val wallpaperRepo = app.wallpaperRepository
    private val importer = app.wallpaperImporter
    private val discoverService = app.discoverService
    private val colorThemer = app.systemColorThemer

    val settings: StateFlow<EngineSettings> = settingsRepo.settingsFlow
        .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), EngineSettings())

    val wallpapers: StateFlow<List<WallpaperItem>> = wallpaperRepo.wallpapersFlow

    val systemColorStatus: StateFlow<SystemColorStatus> = colorThemer.status

    private val _extractedPalette = MutableStateFlow<List<String>>(listOf("#8B9BFF"))
    val extractedPalette: StateFlow<List<String>> = _extractedPalette.asStateFlow()

    private val _isApplyingColors = MutableStateFlow(false)
    val isApplyingColors: StateFlow<Boolean> = _isApplyingColors.asStateFlow()

    private val _selectedTab = MutableStateFlow(AliveTab.GALLERY)
    val selectedTab: StateFlow<AliveTab> = _selectedTab.asStateFlow()

    private val _selectedWallpaper = MutableStateFlow<WallpaperItem?>(null)
    val selectedWallpaper: StateFlow<WallpaperItem?> = _selectedWallpaper.asStateFlow()

    private val _selectedProperties = MutableStateFlow<List<LivelyProperty>>(emptyList())
    val selectedProperties: StateFlow<List<LivelyProperty>> = _selectedProperties.asStateFlow()

    private val _selectedEffects = MutableStateFlow(WallpaperVisualEffects())
    val selectedEffects: StateFlow<WallpaperVisualEffects> = _selectedEffects.asStateFlow()

    private val _selectedPresets = MutableStateFlow<List<WallpaperPreset>>(emptyList())
    val selectedPresets: StateFlow<List<WallpaperPreset>> = _selectedPresets.asStateFlow()

    private val _isSystemWallpaperActive = MutableStateFlow(false)
    val isSystemWallpaperActive: StateFlow<Boolean> = _isSystemWallpaperActive.asStateFlow()

    private val _isDiscoverLoading = MutableStateFlow(false)
    val isDiscoverLoading: StateFlow<Boolean> = _isDiscoverLoading.asStateFlow()

    private val _discoverCatalog = MutableStateFlow<DiscoverCatalogResult?>(null)
    val discoverCatalog: StateFlow<DiscoverCatalogResult?> = _discoverCatalog.asStateFlow()

    private val _downloadingDiscoverId = MutableStateFlow<String?>(null)
    val downloadingDiscoverId: StateFlow<String?> = _downloadingDiscoverId.asStateFlow()

    private val _discoverUploadProgress = MutableStateFlow<DiscoverUploadProgress?>(null)
    val discoverUploadProgress: StateFlow<DiscoverUploadProgress?> = _discoverUploadProgress.asStateFlow()

    val discoverGoogleAccount: StateFlow<DiscoverGoogleAccount> = discoverService.googleAccount

    private val _updateSummary = MutableStateFlow<UpdateCheckSummary?>(null)
    val updateSummary: StateFlow<UpdateCheckSummary?> = _updateSummary.asStateFlow()

    private val _isCheckingUpdates = MutableStateFlow(false)
    val isCheckingUpdates: StateFlow<Boolean> = _isCheckingUpdates.asStateFlow()

    private val _updateDownloadProgress = MutableStateFlow<Int?>(null)
    val updateDownloadProgress: StateFlow<Int?> = _updateDownloadProgress.asStateFlow()

    private val _showUpdateDialog = MutableStateFlow(false)
    val showUpdateDialog: StateFlow<Boolean> = _showUpdateDialog.asStateFlow()

    private val _toastEvents = MutableSharedFlow<String>(extraBufferCapacity = 8)
    val toastEvents: SharedFlow<String> = _toastEvents.asSharedFlow()

    init {
        viewModelScope.launch {
            val all = wallpaperRepo.loadLibrary()
            val cur = settingsRepo.getCurrent()
            val active = all.find { it.id == cur.activeWallpaperId } ?: all.firstOrNull()
            if (active != null) {
                loadSelectedState(active)
            }
            refreshSystemWallpaperStatus()
            checkForUpdatesIfDue()
        }

        // Keep checking every 4 hours if the app remains open
        viewModelScope.launch {
            while (true) {
                delay(UpdateCheckWorker.CHECK_INTERVAL_MS)
                checkForUpdatesIfDue()
            }
        }
    }

    private suspend fun loadSelectedState(item: WallpaperItem) {
        _selectedWallpaper.value = item
        _selectedProperties.value = wallpaperRepo.loadPropertiesFor(item)
        _selectedEffects.value = wallpaperRepo.loadEffectsFor(item.id)
        _selectedPresets.value = wallpaperRepo.loadPresetsFor(item.id)
        _extractedPalette.value = colorThemer.extractPaletteFor(item)
    }

    fun refreshColorBackendStatus(probeRoot: Boolean = false) {
        viewModelScope.launch {
            colorThemer.refreshStatus(probeRoot = probeRoot)
        }
    }

    fun requestShizukuPermission() {
        val ok = colorThemer.requestShizukuPermission()
        if (!ok) {
            _toastEvents.tryEmit(colorThemer.status.value.lastMessage ?: "Start Shizuku first")
        }
    }

    fun testRootAccess() {
        viewModelScope.launch {
            val granted = colorThemer.checkRootAvailable()
            _toastEvents.tryEmit(if (granted) "Root access ready" else "Root access not available")
        }
    }

    fun applySystemColorsNow() {
        if (_isApplyingColors.value) return
        viewModelScope.launch {
            _isApplyingColors.value = true
            val curSettings = settingsRepo.getCurrent()
            val targetItem = wallpaperRepo.getWallpaperById(curSettings.activeWallpaperId)
                ?: _selectedWallpaper.value
            val result = colorThemer.syncWallpaperColors(
                item = targetItem,
                settings = curSettings,
                forceApply = true
            )
            _extractedPalette.value = colorThemer.extractPaletteFor(targetItem)
            _isApplyingColors.value = false
            _toastEvents.tryEmit(result.message)
        }
    }

    fun updateMonetSettings(
        autoApplyIfEnabled: Boolean = true,
        transform: (EngineSettings) -> EngineSettings
    ) {
        viewModelScope.launch {
            settingsRepo.updateSettings(transform)
            val updated = settingsRepo.getCurrent()
            if (autoApplyIfEnabled && updated.systemColorSyncEnabled) {
                val targetItem = wallpaperRepo.getWallpaperById(updated.activeWallpaperId)
                    ?: _selectedWallpaper.value
                _isApplyingColors.value = true
                val result = colorThemer.syncWallpaperColors(
                    item = targetItem,
                    settings = updated,
                    forceApply = true
                )
                _extractedPalette.value = colorThemer.extractPaletteFor(targetItem)
                _isApplyingColors.value = false
                if (!result.success) {
                    _toastEvents.tryEmit(result.message)
                }
            }
        }
    }

    fun resetSystemColors() {
        if (_isApplyingColors.value) return
        viewModelScope.launch {
            _isApplyingColors.value = true
            val result = colorThemer.resetSystemColors(settingsRepo.getCurrent())
            _isApplyingColors.value = false
            _toastEvents.tryEmit(result.message)
        }
    }

    fun selectTab(tab: AliveTab) {
        _selectedTab.value = tab
    }

    fun openInStudio(item: WallpaperItem) {
        viewModelScope.launch {
            loadSelectedState(item)
            _selectedTab.value = AliveTab.STUDIO
        }
    }

    fun refreshSystemWallpaperStatus() {
        val wm = WallpaperManager.getInstance(app)
        val info = wm.wallpaperInfo
        val target = ComponentName(app, AliveWallpaperService::class.java)
        _isSystemWallpaperActive.value = info?.component == target
    }

    fun applyWallpaper(item: WallpaperItem, onNeedSystemChooser: () -> Unit) {
        viewModelScope.launch {
            settingsRepo.setActiveWallpaper(item.id)
            loadSelectedState(item)
            refreshSystemWallpaperStatus()
            val curSettings = settingsRepo.getCurrent()
            if (curSettings.systemColorSyncEnabled) {
                colorThemer.syncWallpaperColors(item, curSettings)
            }
            if (_isSystemWallpaperActive.value) {
                _toastEvents.tryEmit("Applied \"${item.title}\"")
            } else {
                onNeedSystemChooser()
            }
        }
    }

    fun shuffleWallpaper(onNeedSystemChooser: () -> Unit) {
        val list = wallpapers.value
        if (list.size < 2) {
            _toastEvents.tryEmit("Add at least 2 wallpapers to shuffle")
            return
        }
        val currentId = settings.value.activeWallpaperId
        val next = list.filterNot { it.id == currentId }.random()
        applyWallpaper(next, onNeedSystemChooser)
    }

    fun toggleFavorite(item: WallpaperItem) {
        viewModelScope.launch {
            val nowFav = settingsRepo.toggleFavorite(item.id)
            _toastEvents.tryEmit(if (nowFav) "Added to favorites" else "Removed from favorites")
        }
    }

    fun toggleFocusMode() {
        viewModelScope.launch {
            val next = !settingsRepo.getCurrent().focusModeEnabled
            settingsRepo.setFocusMode(next)
            _toastEvents.tryEmit(if (next) "Focus Mode enabled" else "Focus Mode off")
        }
    }

    fun applyPerformanceProfile(profile: PerformanceProfile) {
        viewModelScope.launch {
            settingsRepo.applyPerformanceProfile(profile)
            _toastEvents.tryEmit("${profile.label} profile applied")
        }
    }

    fun updateEffects(effects: WallpaperVisualEffects) {
        val currentItem = _selectedWallpaper.value ?: return
        val clamped = effects.copy(
            blurRadius = effects.blurRadius.coerceIn(0f, 24f),
            dimPercent = effects.dimPercent.coerceIn(0, 80)
        )
        _selectedEffects.value = clamped
        WallpaperStateBus.emit(WallpaperCommand.EffectsChanged(currentItem.id, clamped))
        viewModelScope.launch {
            wallpaperRepo.saveEffectsFor(currentItem.id, clamped)
        }
    }

    fun savePreset(rawName: String) {
        val currentItem = _selectedWallpaper.value ?: return
        val name = rawName.trim()
        if (name.isBlank()) {
            _toastEvents.tryEmit("Enter a preset name first")
            return
        }
        val propsJson = if (_selectedProperties.value.isNotEmpty()) {
            LivelyPropertiesParser.encodeOverrides(_selectedProperties.value)
        } else null
        val fx = _selectedEffects.value
        val preset = WallpaperPreset(
            name = name,
            propertiesJson = propsJson,
            blurRadius = fx.blurRadius,
            dimPercent = fx.dimPercent
        )
        viewModelScope.launch {
            _selectedPresets.value = wallpaperRepo.savePresetFor(currentItem.id, preset)
            _toastEvents.tryEmit("Saved preset \"$name\"")
        }
    }

    fun applyPreset(preset: WallpaperPreset) {
        val currentItem = _selectedWallpaper.value ?: return
        viewModelScope.launch {
            val fx = WallpaperVisualEffects(preset.blurRadius, preset.dimPercent)
            _selectedEffects.value = fx
            wallpaperRepo.saveEffectsFor(currentItem.id, fx)
            WallpaperStateBus.emit(WallpaperCommand.EffectsChanged(currentItem.id, fx))

            if (!preset.propertiesJson.isNullOrBlank()) {
                val baseProps = wallpaperRepo.loadPropertiesFor(currentItem)
                val merged = LivelyPropertiesParser.applyOverrides(baseProps, preset.propertiesJson)
                _selectedProperties.value = merged
                wallpaperRepo.savePropertyValues(currentItem.id, merged)
                WallpaperStateBus.emit(WallpaperCommand.ReloadActiveWallpaper)
            }
            _toastEvents.tryEmit("Applied \"${preset.name}\"")
        }
    }

    fun deletePreset(name: String) {
        val currentItem = _selectedWallpaper.value ?: return
        viewModelScope.launch {
            _selectedPresets.value = wallpaperRepo.deletePresetFor(currentItem.id, name)
            _toastEvents.tryEmit("Deleted preset \"$name\"")
        }
    }

    fun captureStudioThumbnail(
        wallpaperId: String,
        bitmap: Bitmap,
        forceSyncMonet: Boolean = false
    ) {
        viewModelScope.launch {
            // Extract real HCT seed palette directly from the customized live bitmap before recycling
            val freshPalette = colorThemer.extractPaletteFor(null, fallbackBitmap = bitmap)
            val curSettings = settingsRepo.getCurrent()
            val shouldSync = curSettings.systemColorSyncEnabled &&
                (forceSyncMonet || curSettings.activeWallpaperId == wallpaperId)

            val savedPath = withContext(Dispatchers.IO) {
                val dir = File(app.filesDir, "captured_thumbs").apply { mkdirs() }
                val file = File(dir, "${wallpaperRepo.safeId(wallpaperId)}.jpg")
                runCatching {
                    FileOutputStream(file).use { fos ->
                        bitmap.compress(Bitmap.CompressFormat.JPEG, 85, fos)
                    }
                    file.absolutePath
                }.getOrNull()
            }

            if (savedPath != null) {
                ThumbnailCache.evict(savedPath)
                wallpaperRepo.updateThumbnail(wallpaperId, savedPath)
                if (_selectedWallpaper.value?.id == wallpaperId) {
                    val updated = _selectedWallpaper.value?.copy(thumbnailPath = savedPath)
                    _selectedWallpaper.value = updated
                    _extractedPalette.value = freshPalette
                }
            } else if (_selectedWallpaper.value?.id == wallpaperId) {
                _extractedPalette.value = freshPalette
            }

            if (shouldSync) {
                val activeItem = wallpaperRepo.getWallpaperById(wallpaperId)
                val res = colorThemer.syncWallpaperColors(
                    item = activeItem,
                    settings = curSettings,
                    fallbackBitmap = bitmap,
                    forceApply = true
                )
                if (forceSyncMonet && res.success) {
                    _toastEvents.tryEmit("Synced customized colors (${res.appliedHex ?: ""})")
                }
            }

            if (!bitmap.isRecycled) {
                bitmap.recycle()
            }
        }
    }

    fun updateProperty(updated: LivelyProperty, jsLiteral: String) {
        val currentItem = _selectedWallpaper.value ?: return
        val newList = _selectedProperties.value.map {
            if (it.key == updated.key) updated else it
        }
        _selectedProperties.value = newList

        WallpaperStateBus.emit(
            WallpaperCommand.UpdateProperty(
                wallpaperId = currentItem.id,
                key = updated.key,
                jsValueLiteral = jsLiteral
            )
        )

        viewModelScope.launch {
            wallpaperRepo.savePropertyValues(currentItem.id, newList)
        }
    }

    fun resetProperties() {
        val currentItem = _selectedWallpaper.value ?: return
        viewModelScope.launch {
            wallpaperRepo.resetPropertyValues(currentItem.id)
            val defaults = wallpaperRepo.loadPropertiesFor(currentItem)
            _selectedProperties.value = defaults
            val resetFx = WallpaperVisualEffects()
            _selectedEffects.value = resetFx
            wallpaperRepo.saveEffectsFor(currentItem.id, resetFx)
            WallpaperStateBus.emit(WallpaperCommand.EffectsChanged(currentItem.id, resetFx))
            WallpaperStateBus.emit(WallpaperCommand.ReloadActiveWallpaper)
            _toastEvents.tryEmit("Reset properties & effects")
        }
    }

    fun updateSettings(transform: (EngineSettings) -> EngineSettings) {
        viewModelScope.launch {
            settingsRepo.updateSettings(transform)
        }
    }

    fun loadDiscoverCatalog() {
        viewModelScope.launch {
            _isDiscoverLoading.value = true
            _discoverCatalog.value = discoverService.fetchCatalog()
            _isDiscoverLoading.value = false
        }
    }

    suspend fun loadDiscoverPreviewFile(entry: DiscoverWallpaperEntry): File? {
        return discoverService.getOrDownloadPreviewFile(entry)
    }

    fun uploadToDiscover(request: DiscoverUploadRequest, onSuccess: () -> Unit) {
        if (_discoverUploadProgress.value != null) return
        viewModelScope.launch {
            _discoverUploadProgress.value = DiscoverUploadProgress(0, "Preparing upload...")
            val res = discoverService.uploadAndPublish(request, wallpaperRepo) { progress ->
                _discoverUploadProgress.value = progress
            }
            _discoverUploadProgress.value = null
            res.onSuccess { published ->
                _toastEvents.tryEmit("Published \"${published.title}\" to Discover!")
                onSuccess()
                loadDiscoverCatalog()
            }.onFailure { err ->
                _toastEvents.tryEmit("Upload failed: ${err.message ?: "Unknown error"}")
            }
        }
    }

    fun uploadBatchToDiscover(
        items: List<WallpaperItem>,
        author: String,
        category: String,
        onDone: () -> Unit
    ) {
        if (_discoverUploadProgress.value != null || items.isEmpty()) return
        viewModelScope.launch {
            val uploadable = items.filter { it.type != WallpaperType.WEB_URL }
            if (uploadable.isEmpty()) {
                _toastEvents.tryEmit("No uploadable wallpapers selected")
                return@launch
            }
            var succeeded = 0
            val total = uploadable.size
            for ((index, item) in uploadable.withIndex()) {
                val basePct = (index * 100) / total
                val spanPct = (100 / total).coerceAtLeast(1)
                _discoverUploadProgress.value = DiscoverUploadProgress(
                    basePct,
                    "[${index + 1}/$total] Preparing \"${item.title}\"..."
                )
                val req = DiscoverUploadRequest(
                    title = item.title,
                    author = author,
                    category = category,
                    description = item.description,
                    libraryWallpaper = item
                )
                val res = discoverService.uploadAndPublish(req, wallpaperRepo) { p ->
                    val overall = (basePct + (p.percent * spanPct) / 100).coerceIn(0, 99)
                    _discoverUploadProgress.value = DiscoverUploadProgress(
                        overall,
                        "[${index + 1}/$total] ${item.title}: ${p.status}"
                    )
                }
                if (res.isSuccess) succeeded++
            }
            _discoverUploadProgress.value = null
            _toastEvents.tryEmit("Published $succeeded of $total wallpaper${if (total == 1) "" else "s"} to Discover!")
            onDone()
            loadDiscoverCatalog()
        }
    }

    suspend fun fetchCreatorProfile(uid: String): DiscoverCreatorProfile? =
        discoverService.fetchCreatorProfile(uid)

    fun saveMyCreatorProfile(
        displayName: String,
        handle: String,
        bio: String,
        socialLabel: String,
        socialInput: String,
        onDone: () -> Unit
    ) {
        viewModelScope.launch {
            val res = discoverService.saveMyCreatorProfile(displayName, handle, bio, socialLabel, socialInput)
            res.onSuccess { p ->
                val socialSuffix = if (p.socialLabel.isNotBlank()) " • ${p.socialLabel} linked" else ""
                _toastEvents.tryEmit("Profile saved (${p.displayName})$socialSuffix")
                onDone()
            }.onFailure { err ->
                _toastEvents.tryEmit("Save failed: ${err.message ?: "Invalid profile"}")
            }
        }
    }

    fun getGoogleSignInUrl(): String = discoverService.beginGoogleSignInUrl()

    fun handleGoogleAuthCallback(uri: Uri) {
        viewModelScope.launch {
            val res = discoverService.completeGoogleSignInFromUri(uri)
            res.onSuccess { account ->
                val badge = if (account.isAdminModerator) " (Admin)" else ""
                _toastEvents.tryEmit("Signed in as ${account.displayName}$badge")
            }.onFailure { err ->
                _toastEvents.tryEmit("Google Sign-In failed: ${err.message ?: "Invalid callback"}")
            }
        }
    }

    fun signOutGoogle() {
        discoverService.signOutGoogle()
        _toastEvents.tryEmit("Signed out of Google account")
    }

    fun deleteDiscoverEntry(entry: DiscoverWallpaperEntry) {
        viewModelScope.launch {
            _toastEvents.tryEmit("Deleting \"${entry.title}\"...")
            val res = discoverService.deleteCommunityWallpaper(entry.id)
            res.onSuccess {
                _toastEvents.tryEmit("Removed \"${entry.title}\" from Discover")
                loadDiscoverCatalog()
            }.onFailure { err ->
                _toastEvents.tryEmit("Delete failed: ${err.message ?: "Permission denied"}")
            }
        }
    }

    fun downloadAndImportDiscover(entry: DiscoverWallpaperEntry) {
        viewModelScope.launch {
            _downloadingDiscoverId.value = entry.id
            _toastEvents.tryEmit("Downloading \"${entry.title}\"...")
            val dlResult = discoverService.downloadToCacheFile(entry)
            dlResult.onSuccess { file ->
                try {
                    val res = when (file.extension.lowercase()) {
                        "jpg", "jpeg", "png", "webp", "gif" -> importer.importImage(Uri.fromFile(file)).map { listOf(it) }
                        "mp4", "webm", "mkv", "mov" -> importer.importVideo(Uri.fromFile(file)).map { listOf(it) }
                        else -> importer.importZipFile(file, entry.title)
                    }
                    res.onSuccess { items ->
                        if (items.isNotEmpty()) {
                            if (settingsRepo.getCurrent().activeWallpaperId.isBlank()) {
                                settingsRepo.setActiveWallpaper(items.first().id)
                            }
                            _toastEvents.tryEmit("Installed \"${entry.title}\"")
                            openInStudio(items.first())
                        }
                    }.onFailure { err ->
                        _toastEvents.tryEmit("Install failed: ${err.message ?: "Invalid pack"}")
                    }
                } finally {
                    file.delete()
                }
            }.onFailure { err ->
                _toastEvents.tryEmit("Download failed: ${err.message ?: "Network error"}")
            }
            _downloadingDiscoverId.value = null
        }
    }

    fun setAutoCheckUpdates(enabled: Boolean) {
        viewModelScope.launch {
            settingsRepo.updateSettings { it.copy(autoCheckUpdates = enabled) }
            UpdateCheckWorker.schedule(app, enabled)
            if (enabled) {
                checkForUpdatesIfDue()
            }
        }
    }

    fun dismissUpdateDialog() {
        _showUpdateDialog.value = false
    }

    fun checkForUpdatesIfDue() {
        if (_isCheckingUpdates.value) return
        viewModelScope.launch {
            val cur = settingsRepo.getCurrent()
            if (!cur.autoCheckUpdates) return@launch
            val now = System.currentTimeMillis()
            if (now - cur.lastUpdateCheckMs < UpdateCheckWorker.CHECK_INTERVAL_MS) return@launch
            performUpdateCheck(silent = true)
        }
    }

    fun checkForUpdates() {
        if (_isCheckingUpdates.value) return
        viewModelScope.launch {
            performUpdateCheck(silent = false)
        }
    }

    private suspend fun performUpdateCheck(silent: Boolean) {
        _isCheckingUpdates.value = true
        val versionName = runCatching {
            app.packageManager.getPackageInfo(app.packageName, 0).versionName ?: "1.0.1"
        }.getOrDefault("1.0.1")
        val result = UpdateChecker.checkLatestRelease(app, versionName)
        settingsRepo.recordUpdateCheckTime(System.currentTimeMillis())
        _updateSummary.value = result
        _isCheckingUpdates.value = false

        if (result.isUpdateAvailable) {
            _showUpdateDialog.value = true
        }
        if (!silent) {
            _toastEvents.tryEmit(result.statusMessage)
        }
    }

    fun downloadAndInstallUpdate(onInstallApk: (File) -> Unit) {
        val summary = _updateSummary.value ?: return
        if (_updateDownloadProgress.value != null) return
        viewModelScope.launch {
            _updateDownloadProgress.value = 0
            val res = UpdateChecker.downloadAndVerifyApk(app, summary) { pct ->
                _updateDownloadProgress.value = pct
            }
            _updateDownloadProgress.value = null
            if (res.success && res.apkFile != null) {
                _showUpdateDialog.value = false
                onInstallApk(res.apkFile)
            } else {
                _toastEvents.tryEmit(res.message)
            }
        }
    }

    fun importZips(uris: List<Uri>) {
        if (uris.isEmpty()) return
        viewModelScope.launch {
            _toastEvents.tryEmit(
                if (uris.size == 1) "Importing archive..." else "Importing ${uris.size} archives..."
            )
            val allImported = mutableListOf<WallpaperItem>()
            var lastError: String? = null
            for (uri in uris) {
                importer.importZip(uri)
                    .onSuccess { items -> allImported.addAll(items) }
                    .onFailure { err -> lastError = err.message }
            }
            if (allImported.isEmpty()) {
                _toastEvents.tryEmit("Import failed: ${lastError ?: "No supported wallpapers found"}")
                return@launch
            }
            if (settingsRepo.getCurrent().activeWallpaperId.isBlank()) {
                settingsRepo.setActiveWallpaper(allImported.first().id)
            }
            if (allImported.size == 1) {
                _toastEvents.tryEmit("Imported \"${allImported.first().title}\"")
                openInStudio(allImported.first())
            } else {
                loadSelectedState(allImported.first())
                _selectedTab.value = AliveTab.GALLERY
                _toastEvents.tryEmit("Imported ${allImported.size} wallpapers")
            }
        }
    }

    fun importFolder(treeUri: Uri) {
        viewModelScope.launch {
            _toastEvents.tryEmit("Importing web folder...")
            importer.importFolder(treeUri)
                .onSuccess { item ->
                    if (settingsRepo.getCurrent().activeWallpaperId.isBlank()) {
                        settingsRepo.setActiveWallpaper(item.id)
                    }
                    _toastEvents.tryEmit("Imported \"${item.title}\"")
                    openInStudio(item)
                }
                .onFailure { err ->
                    _toastEvents.tryEmit("Folder import failed: ${err.message ?: "No HTML found"}")
                }
        }
    }

    fun importVideo(uri: Uri) {
        viewModelScope.launch {
            _toastEvents.tryEmit("Importing video wallpaper...")
            importer.importVideo(uri)
                .onSuccess { item ->
                    if (settingsRepo.getCurrent().activeWallpaperId.isBlank()) {
                        settingsRepo.setActiveWallpaper(item.id)
                    }
                    _toastEvents.tryEmit("Imported \"${item.title}\"")
                    openInStudio(item)
                }
                .onFailure { err ->
                    _toastEvents.tryEmit("Video import failed: ${err.message ?: "Unsupported file"}")
                }
        }
    }

    fun importImages(uris: List<Uri>) {
        if (uris.isEmpty()) return
        viewModelScope.launch {
            _toastEvents.tryEmit(
                if (uris.size == 1) "Importing photo..." else "Importing ${uris.size} photos..."
            )
            val imported = mutableListOf<WallpaperItem>()
            var lastError: String? = null
            for (uri in uris) {
                importer.importImage(uri)
                    .onSuccess { item -> imported.add(item) }
                    .onFailure { err -> lastError = err.message }
            }
            if (imported.isEmpty()) {
                _toastEvents.tryEmit("Photo import failed: ${lastError ?: "Unsupported image"}")
                return@launch
            }
            if (settingsRepo.getCurrent().activeWallpaperId.isBlank()) {
                settingsRepo.setActiveWallpaper(imported.first().id)
            }
            if (imported.size == 1) {
                _toastEvents.tryEmit("Imported \"${imported.first().title}\"")
                openInStudio(imported.first())
            } else {
                loadSelectedState(imported.first())
                _selectedTab.value = AliveTab.GALLERY
                _toastEvents.tryEmit("Imported ${imported.size} photos")
            }
        }
    }

    fun addWebUrl(title: String, url: String) {
        viewModelScope.launch {
            importer.addWebUrl(title, url)
                .onSuccess { item ->
                    if (settingsRepo.getCurrent().activeWallpaperId.isBlank()) {
                        settingsRepo.setActiveWallpaper(item.id)
                    }
                    _toastEvents.tryEmit("Added \"${item.title}\"")
                    openInStudio(item)
                }
                .onFailure { err ->
                    _toastEvents.tryEmit(err.message ?: "Invalid URL")
                }
        }
    }

    fun exportAllWallpapers(destUri: Uri) {
        viewModelScope.launch {
            _toastEvents.tryEmit("Exporting backup archive...")
            importer.exportAllToZip(destUri)
                .onSuccess { count ->
                    _toastEvents.tryEmit("Exported $count wallpaper${if (count == 1) "" else "s"}")
                }
                .onFailure { err ->
                    _toastEvents.tryEmit("Export failed: ${err.message ?: "Could not write ZIP"}")
                }
        }
    }

    fun deleteWallpapers(items: List<WallpaperItem>) {
        if (items.isEmpty()) return
        viewModelScope.launch {
            var removed = 0
            val activeId = settingsRepo.getCurrent().activeWallpaperId
            var removedActive = false
            for (item in items) {
                if (item.id == activeId) removedActive = true
                if (wallpaperRepo.deleteWallpaper(item.id)) removed++
            }
            if (removed > 0) {
                val remaining = wallpaperRepo.wallpapersFlow.value
                val next = remaining.firstOrNull()
                if (removedActive) {
                    settingsRepo.setActiveWallpaper(next?.id.orEmpty())
                }
                if (items.any { it.id == _selectedWallpaper.value?.id }) {
                    if (next != null) loadSelectedState(next)
                    else {
                        _selectedWallpaper.value = null
                        _selectedProperties.value = emptyList()
                        _selectedEffects.value = WallpaperVisualEffects()
                        _selectedPresets.value = emptyList()
                    }
                }
                _toastEvents.tryEmit("Removed $removed wallpaper${if (removed == 1) "" else "s"}")
            }
        }
    }

    fun deleteWallpaper(item: WallpaperItem) {
        viewModelScope.launch {
            val wasActive = settingsRepo.getCurrent().activeWallpaperId == item.id
            val deleted = wallpaperRepo.deleteWallpaper(item.id)
            if (deleted) {
                val remaining = wallpaperRepo.wallpapersFlow.value
                val next = remaining.firstOrNull()
                if (wasActive) {
                    settingsRepo.setActiveWallpaper(next?.id.orEmpty())
                }
                if (_selectedWallpaper.value?.id == item.id) {
                    if (next != null) loadSelectedState(next)
                    else {
                        _selectedWallpaper.value = null
                        _selectedProperties.value = emptyList()
                        _selectedEffects.value = WallpaperVisualEffects()
                        _selectedPresets.value = emptyList()
                    }
                }
                _toastEvents.tryEmit("Removed \"${item.title}\"")
            }
        }
    }

    fun resolveVideoFile(item: WallpaperItem): File? = wallpaperRepo.resolveLocalVideoFile(item)
    fun resolveImageFile(item: WallpaperItem): File? = wallpaperRepo.resolveLocalImageFile(item)

    fun prepareShareWallpaper(
        item: WallpaperItem,
        onReady: (file: File?, mimeType: String, shareText: String?) -> Unit
    ) {
        viewModelScope.launch {
            if (item.type == WallpaperType.WEB_URL) {
                onReady(null, "text/plain", "${item.title}\n${item.sourcePath}")
                return@launch
            }
            val result = kotlinx.coroutines.withContext(Dispatchers.IO) {
                runCatching {
                    val sharedDir = File(app.cacheDir, "shared").apply { mkdirs() }
                    sharedDir.listFiles()?.forEach { it.delete() }
                    val safeName = item.title.replace(Regex("[^A-Za-z0-9._-]"), "_")
                        .trim('_').ifBlank { "wallpaper" }

                    when (item.type) {
                        WallpaperType.LOCAL_IMAGE -> {
                            val src = wallpaperRepo.resolveLocalImageFile(item)
                                ?: error("Image file not found")
                            val out = File(sharedDir, "$safeName.${src.extension.ifBlank { "png" }}")
                            src.copyTo(out, overwrite = true)
                            out to "image/*"
                        }
                        WallpaperType.LOCAL_VIDEO -> {
                            val src = wallpaperRepo.resolveLocalVideoFile(item)
                                ?: error("Video file not found")
                            val out = File(sharedDir, "$safeName.${src.extension.ifBlank { "mp4" }}")
                            src.copyTo(out, overwrite = true)
                            out to "video/*"
                        }
                        WallpaperType.LOCAL_WEB -> {
                            val folderSeg = item.sourcePath.substringBefore('/')
                            val dir = File(wallpaperRepo.wallpapersRootDir, folderSeg)
                            if (!dir.exists() || !dir.isDirectory) error("Wallpaper folder not found")
                            val out = File(sharedDir, "$safeName.zip")
                            java.util.zip.ZipOutputStream(out.outputStream().buffered()).use { zos ->
                                dir.walkTopDown().filter { it.isFile }.forEach { f ->
                                    val rel = f.relativeTo(dir).invariantSeparatorsPath
                                    zos.putNextEntry(java.util.zip.ZipEntry(rel))
                                    f.inputStream().use { it.copyTo(zos) }
                                    zos.closeEntry()
                                }
                            }
                            out to "application/zip"
                        }
                        WallpaperType.WEB_URL -> error("Handled above")
                    }
                }
            }
            result.onSuccess { (file, mime) ->
                onReady(file, mime, null)
            }.onFailure { err ->
                _toastEvents.tryEmit("Share failed: ${err.message ?: "Could not prepare file"}")
            }
        }
    }
}
