package com.alivewall.app

import android.app.WallpaperManager
import android.content.ComponentName
import android.content.Intent
import android.net.Uri
import android.os.Bundle
import android.provider.Settings
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.compose.PredictiveBackHandler
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.activity.viewModels
import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.animateDpAsState
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.spring
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.pager.HorizontalPager
import androidx.compose.foundation.pager.PagerDefaults
import androidx.compose.foundation.pager.rememberPagerState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.SystemUpdate
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Icon
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.unit.dp
import androidx.core.content.FileProvider
import androidx.core.content.IntentCompat
import com.alivewall.app.data.DiscoverService
import com.alivewall.app.service.AliveWallpaperService
import java.io.File
import com.alivewall.app.ui.MainViewModel
import com.alivewall.app.ui.components.AliveTab
import com.alivewall.app.ui.components.DiscoverBottomSheet
import com.alivewall.app.ui.components.FloatingIslandDock
import com.alivewall.app.ui.components.ImportBottomSheet
import com.alivewall.app.ui.components.underlayBlur
import com.alivewall.app.ui.haptics.LocalAliveHaptics
import com.alivewall.app.ui.haptics.rememberAliveHaptics
import com.alivewall.app.ui.screens.EngineScreen
import com.alivewall.app.ui.screens.GalleryScreen
import com.alivewall.app.ui.screens.StudioScreen
import com.alivewall.app.ui.theme.AliveWallTheme
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.flow.distinctUntilChanged
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import kotlin.math.abs

class MainActivity : ComponentActivity() {

    private val viewModel: MainViewModel by viewModels()

    private val zipPicker = registerForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { uris ->
        if (uris.isNotEmpty()) viewModel.importZips(uris)
    }

    private val folderPicker = registerForActivityResult(ActivityResultContracts.OpenDocumentTree()) { uri ->
        if (uri != null) viewModel.importFolder(uri)
    }

    private val imagePicker = registerForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { uris ->
        if (uris.isNotEmpty()) viewModel.importImages(uris)
    }

    private val videoPicker = registerForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri != null) viewModel.importVideo(uri)
    }

    private val exportLauncher = registerForActivityResult(ActivityResultContracts.CreateDocument("application/zip")) { uri ->
        if (uri != null) viewModel.exportAllWallpapers(uri)
    }

    private val liveWallpaperLauncher = registerForActivityResult(ActivityResultContracts.StartActivityForResult()) {
        viewModel.refreshSystemWallpaperStatus()
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        if (savedInstanceState == null) {
            handleIncomingIntent(intent)
        }

        setContent {
            val settings by viewModel.settings.collectAsState()
            val wallpapers by viewModel.wallpapers.collectAsState()
            val selectedTab by viewModel.selectedTab.collectAsState()
            val selectedWallpaper by viewModel.selectedWallpaper.collectAsState()
            val selectedProperties by viewModel.selectedProperties.collectAsState()
            val selectedEffects by viewModel.selectedEffects.collectAsState()
            val selectedPresets by viewModel.selectedPresets.collectAsState()
            val isSystemActive by viewModel.isSystemWallpaperActive.collectAsState()
            val isDiscoverLoading by viewModel.isDiscoverLoading.collectAsState()
            val discoverCatalog by viewModel.discoverCatalog.collectAsState()
            val downloadingDiscoverId by viewModel.downloadingDiscoverId.collectAsState()
            val discoverUploadProgress by viewModel.discoverUploadProgress.collectAsState()
            val discoverGoogleAccount by viewModel.discoverGoogleAccount.collectAsState()
            val updateSummary by viewModel.updateSummary.collectAsState()
            val isCheckingUpdates by viewModel.isCheckingUpdates.collectAsState()
            val updateDownloadProgress by viewModel.updateDownloadProgress.collectAsState()
            val showUpdateDialog by viewModel.showUpdateDialog.collectAsState()
            val systemColorStatus by viewModel.systemColorStatus.collectAsState()
            val extractedPalette by viewModel.extractedPalette.collectAsState()
            val isApplyingColors by viewModel.isApplyingColors.collectAsState()

            val haptics = rememberAliveHaptics(enabled = settings.hapticsEnabled)
            val snackbarHostState = remember { SnackbarHostState() }
            var showImportSheet by remember { mutableStateOf(false) }
            var showDiscoverSheet by remember { mutableStateOf(false) }
            var discoverUploadTarget by remember { mutableStateOf<com.alivewall.app.data.WallpaperItem?>(null) }
            var discoverBatchUploadTargets by remember { mutableStateOf<List<com.alivewall.app.data.WallpaperItem>>(emptyList()) }

            val pagerState = rememberPagerState(
                initialPage = selectedTab.ordinal,
                pageCount = { AliveTab.entries.size }
            )

            // Single source of truth for smooth critically-damped programmatic tab transitions (zero double-scroll race)
            LaunchedEffect(selectedTab) {
                val target = selectedTab.ordinal
                if (pagerState.currentPage != target && pagerState.targetPage != target) {
                    pagerState.animateScrollToPage(
                        page = target,
                        animationSpec = spring(
                            dampingRatio = Spring.DampingRatioNoBouncy,
                            stiffness = 310f
                        )
                    )
                }
            }

            // Sync swipe gestures back into ViewModel + tactile snap haptic
            LaunchedEffect(pagerState) {
                snapshotFlow { pagerState.settledPage }
                    .distinctUntilChanged()
                    .collect { settled ->
                        val tab = AliveTab.entries[settled]
                        if (tab != viewModel.selectedTab.value) {
                            haptics.lowTick()
                            viewModel.selectTab(tab)
                        }
                    }
            }

            // Mount Studio's heavy WebView/SurfaceView ONLY when settled on Studio (eliminates swipe jank!)
            val isStudioSettled by remember(pagerState) {
                derivedStateOf {
                    pagerState.settledPage == AliveTab.STUDIO.ordinal && !pagerState.isScrollInProgress
                }
            }

            // Effortless, fluid swipe fling physics (light flick switches pages smoothly)
            val silkyFling = PagerDefaults.flingBehavior(
                state = pagerState,
                snapPositionalThreshold = 0.28f,
                snapAnimationSpec = spring(
                    dampingRatio = 0.94f,
                    stiffness = 340f
                )
            )

            // Predictive Back gesture state (scales down, rounds corners, nudges toward edge)
            var backProgress by remember { mutableFloatStateOf(0f) }
            var backEdge by remember { mutableIntStateOf(0) } // 0 = left, 1 = right

            PredictiveBackHandler(
                enabled = !showImportSheet && !showDiscoverSheet && pagerState.currentPage != AliveTab.GALLERY.ordinal
            ) { events ->
                try {
                    events.collect { event ->
                        backProgress = event.progress
                        backEdge = event.swipeEdge
                    }
                    backProgress = 0f
                    haptics.lowTick()
                    viewModel.selectTab(AliveTab.GALLERY)
                } catch (_: CancellationException) {
                    backProgress = 0f
                }
            }

            val smoothBackProgress by animateFloatAsState(
                targetValue = backProgress,
                animationSpec = spring(dampingRatio = 0.92f, stiffness = 540f),
                label = "predictiveBackProgress"
            )
            val backCorner by animateDpAsState(
                targetValue = (smoothBackProgress * 32f).dp,
                animationSpec = spring(dampingRatio = 0.92f, stiffness = 540f),
                label = "predictiveBackCorner"
            )

            LaunchedEffect(Unit) {
                viewModel.toastEvents.collect { message ->
                    snackbarHostState.showSnackbar(message)
                }
            }

            fun openZipPicker() = zipPicker.launch(arrayOf("application/zip", "application/x-zip-compressed"))
            fun openFolderPicker() = folderPicker.launch(null)
            fun openImagePicker() = imagePicker.launch(arrayOf("image/*"))
            fun openVideoPicker() = videoPicker.launch(arrayOf("video/*"))
            fun openExportPicker() {
                val stamp = SimpleDateFormat("yyyyMMdd-HHmm", Locale.US).format(Date())
                exportLauncher.launch("AliveWall-Backup-$stamp.zip")
            }
            fun openExternalUrl(url: String) {
                runCatching {
                    startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url)))
                }
            }
            fun openDiscover() {
                showDiscoverSheet = true
                if (discoverCatalog == null && !isDiscoverLoading) {
                    viewModel.loadDiscoverCatalog()
                }
            }

            val isPredictiveBackActive = smoothBackProgress > 0.001f

            CompositionLocalProvider(LocalAliveHaptics provides haptics) {
                AliveWallTheme(
                    themeMode = settings.themeMode,
                    dynamicColor = settings.dynamicColorEnabled
                ) {
                    Box(
                        modifier = Modifier
                            .fillMaxSize()
                            .background(MaterialTheme.colorScheme.surfaceContainerLowest)
                    ) {
                        // Main content layer: zero offscreen clip overhead unless predictive-back is active
                        val contentModifier = Modifier
                            .fillMaxSize()
                            .underlayBlur(
                                active = showImportSheet || showDiscoverSheet,
                                maxRadius = 18.dp,
                                recedeScale = 0.955f
                            )
                            .let { base ->
                                if (isPredictiveBackActive) {
                                    base
                                        .graphicsLayer {
                                            val s = 1f - (smoothBackProgress * 0.08f)
                                            scaleX = s
                                            scaleY = s
                                            val dir = if (backEdge == 0) 1f else -1f
                                            translationX = dir * smoothBackProgress * 36.dp.toPx()
                                            alpha = 1f - (smoothBackProgress * 0.08f)
                                        }
                                        .clip(RoundedCornerShape(backCorner))
                                } else {
                                    base
                                }
                            }
                            .background(MaterialTheme.colorScheme.surfaceContainer)

                        Box(modifier = contentModifier) {
                            HorizontalPager(
                                state = pagerState,
                                flingBehavior = silkyFling,
                                beyondViewportPageCount = 1,
                                key = { AliveTab.entries[it].name },
                                modifier = Modifier.fillMaxSize()
                            ) { page ->
                                // GPU-only subtle spatial depth curve during swipe (zero recomposition!)
                                Box(
                                    modifier = Modifier
                                        .fillMaxSize()
                                        .graphicsLayer {
                                            val pageOffset = abs(
                                                (pagerState.currentPage - page) + pagerState.currentPageOffsetFraction
                                            ).coerceIn(0f, 1f)
                                            val scale = 1f - (pageOffset * 0.032f)
                                            scaleX = scale
                                            scaleY = scale
                                            alpha = 1f - (pageOffset * 0.14f)
                                        }
                                ) {
                                    when (AliveTab.entries[page]) {
                                        AliveTab.GALLERY -> GalleryScreen(
                                            wallpapers = wallpapers,
                                            activeWallpaperId = settings.activeWallpaperId,
                                            favoriteIds = settings.favoriteIds,
                                            focusModeEnabled = settings.focusModeEnabled,
                                            isSystemWallpaperActive = isSystemActive,
                                            onSelectWallpaper = viewModel::openInStudio,
                                            onApplyWallpaper = { item ->
                                                viewModel.applyWallpaper(item, ::launchLiveWallpaperChooser)
                                            },
                                            onToggleFavorite = viewModel::toggleFavorite,
                                            onToggleFocusMode = viewModel::toggleFocusMode,
                                            onShuffleWallpaper = {
                                                viewModel.shuffleWallpaper(::launchLiveWallpaperChooser)
                                            },
                                            onOpenDiscover = {
                                                discoverUploadTarget = null
                                                discoverBatchUploadTargets = emptyList()
                                                openDiscover()
                                            },
                                            onActivateSystemChooser = ::launchLiveWallpaperChooser,
                                            onDeleteWallpaper = viewModel::deleteWallpaper,
                                            onBatchDeleteWallpapers = viewModel::deleteWallpapers,
                                            onShareWallpaper = ::shareWallpaper,
                                            onPublishToDiscover = { item ->
                                                discoverBatchUploadTargets = emptyList()
                                                discoverUploadTarget = item
                                                viewModel.loadDiscoverCatalog()
                                                showDiscoverSheet = true
                                            },
                                            onBatchPublishToDiscover = { items ->
                                                if (items.size == 1) {
                                                    discoverBatchUploadTargets = emptyList()
                                                    discoverUploadTarget = items.first()
                                                } else {
                                                    discoverUploadTarget = null
                                                    discoverBatchUploadTargets = items
                                                }
                                                viewModel.loadDiscoverCatalog()
                                                showDiscoverSheet = true
                                            },
                                            onImportZip = ::openZipPicker,
                                            onImportFolder = ::openFolderPicker,
                                            onImportImage = ::openImagePicker,
                                            onImportVideo = ::openVideoPicker,
                                            onOpenImportSheet = { showImportSheet = true }
                                        )

                                        AliveTab.STUDIO -> StudioScreen(
                                            selectedWallpaper = selectedWallpaper,
                                            properties = selectedProperties,
                                            effects = selectedEffects,
                                            presets = selectedPresets,
                                            settings = settings,
                                            isActive = selectedWallpaper?.id == settings.activeWallpaperId,
                                            isSystemWallpaperActive = isSystemActive,
                                            isPageSettled = isStudioSettled,
                                            videoFileResolver = viewModel::resolveVideoFile,
                                            imageFileResolver = viewModel::resolveImageFile,
                                            onApplyWallpaper = { item ->
                                                viewModel.applyWallpaper(item, ::launchLiveWallpaperChooser)
                                            },
                                            onUpdateProperty = viewModel::updateProperty,
                                            onUpdateEffects = viewModel::updateEffects,
                                            onSavePreset = viewModel::savePreset,
                                            onApplyPreset = viewModel::applyPreset,
                                            onDeletePreset = viewModel::deletePreset,
                                            onThumbnailCaptured = viewModel::captureStudioThumbnail,
                                            onResetProperties = viewModel::resetProperties,
                                            onOpenImportSheet = { showImportSheet = true }
                                        )

                                        AliveTab.ENGINE -> EngineScreen(
                                            settings = settings,
                                            systemColorStatus = systemColorStatus,
                                            extractedPalette = extractedPalette,
                                            isApplyingColors = isApplyingColors,
                                            updateSummary = updateSummary,
                                            isCheckingUpdates = isCheckingUpdates,
                                            updateDownloadProgress = updateDownloadProgress,
                                            onUpdateSettings = viewModel::updateSettings,
                                            onUpdateMonetSettings = viewModel::updateMonetSettings,
                                            onApplyPerformanceProfile = viewModel::applyPerformanceProfile,
                                            onToggleFocusMode = viewModel::toggleFocusMode,
                                            onRequestShizukuPermission = viewModel::requestShizukuPermission,
                                            onTestRootAccess = viewModel::testRootAccess,
                                            onRefreshColorStatus = { viewModel.refreshColorBackendStatus(probeRoot = false) },
                                            onApplySystemColorsNow = viewModel::applySystemColorsNow,
                                            onResetSystemColors = viewModel::resetSystemColors,
                                            onExportAll = ::openExportPicker,
                                            onImportZip = ::openZipPicker,
                                            onToggleAutoUpdates = viewModel::setAutoCheckUpdates,
                                            onCheckUpdates = viewModel::checkForUpdates,
                                            onDownloadUpdate = { viewModel.downloadAndInstallUpdate(::installVerifiedApk) },
                                            onOpenUrl = ::openExternalUrl
                                        )
                                    }
                                }
                            }

                            SnackbarHost(
                                hostState = snackbarHostState,
                                modifier = Modifier
                                    .align(Alignment.BottomCenter)
                                    .padding(bottom = 104.dp, start = 16.dp, end = 16.dp)
                            )

                            FloatingIslandDock(
                                selectedTab = selectedTab,
                                pagePositionProvider = {
                                    pagerState.currentPage + pagerState.currentPageOffsetFraction
                                },
                                onSelectTab = { tab ->
                                    viewModel.selectTab(tab)
                                },
                                onAddClick = { showImportSheet = true },
                                modifier = Modifier.align(Alignment.BottomCenter)
                            )
                        }

                        if (showImportSheet) {
                            ImportBottomSheet(
                                onDismiss = { showImportSheet = false },
                                onImportZip = ::openZipPicker,
                                onImportFolder = ::openFolderPicker,
                                onImportImage = ::openImagePicker,
                                onImportVideo = ::openVideoPicker,
                                onAddUrl = viewModel::addWebUrl
                            )
                        }

                        if (showDiscoverSheet) {
                            DiscoverBottomSheet(
                                isLoading = isDiscoverLoading,
                                catalog = discoverCatalog,
                                downloadingId = downloadingDiscoverId,
                                uploadProgress = discoverUploadProgress,
                                localLibrary = wallpapers,
                                initialUploadWallpaper = discoverUploadTarget,
                                initialBatchUploadWallpapers = discoverBatchUploadTargets,
                                googleAccount = discoverGoogleAccount,
                                onSignInWithGoogle = { openExternalUrl(viewModel.getGoogleSignInUrl()) },
                                onSignOutGoogle = viewModel::signOutGoogle,
                                onDeleteEntry = viewModel::deleteDiscoverEntry,
                                onFetchCreatorProfile = viewModel::fetchCreatorProfile,
                                onSaveCreatorProfile = viewModel::saveMyCreatorProfile,
                                onBatchUpload = viewModel::uploadBatchToDiscover,
                                onOpenUrl = ::openExternalUrl,
                                onRefresh = viewModel::loadDiscoverCatalog,
                                onOpenGitHub = { openExternalUrl(DiscoverService.REPOSITORY_URL) },
                                onDownloadEntry = { entry ->
                                    viewModel.downloadAndImportDiscover(entry)
                                    showDiscoverSheet = false
                                    discoverUploadTarget = null
                                    discoverBatchUploadTargets = emptyList()
                                },
                                onLoadPreviewFile = viewModel::loadDiscoverPreviewFile,
                                onUpload = viewModel::uploadToDiscover,
                                onDismiss = {
                                    showDiscoverSheet = false
                                    discoverUploadTarget = null
                                    discoverBatchUploadTargets = emptyList()
                                }
                            )
                        }

                        val availableUpdate = updateSummary
                        if (showUpdateDialog && availableUpdate != null && availableUpdate.isUpdateAvailable) {
                            AlertDialog(
                                onDismissRequest = {
                                    if (updateDownloadProgress == null) viewModel.dismissUpdateDialog()
                                },
                                icon = { Icon(Icons.Rounded.SystemUpdate, contentDescription = null) },
                                title = {
                                    Text("Update available • v${availableUpdate.latestVersion}")
                                },
                                text = {
                                    Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                                        Text(
                                            text = availableUpdate.releaseNotes.ifBlank {
                                                "A new version of AliveWall is ready to install."
                                            },
                                            style = MaterialTheme.typography.bodyMedium
                                        )
                                        updateDownloadProgress?.let { pct ->
                                            LinearProgressIndicator(
                                                progress = { (pct / 100f).coerceIn(0f, 1f) },
                                                modifier = Modifier.fillMaxWidth()
                                            )
                                            Text(
                                                text = "Downloading update ($pct%)...",
                                                style = MaterialTheme.typography.labelMedium,
                                                color = MaterialTheme.colorScheme.primary
                                            )
                                        }
                                    }
                                },
                                confirmButton = {
                                    Button(
                                        enabled = updateDownloadProgress == null,
                                        onClick = {
                                            haptics.confirm()
                                            viewModel.downloadAndInstallUpdate(::installVerifiedApk)
                                        }
                                    ) {
                                        Text(if (updateDownloadProgress != null) "Downloading..." else "Update Now")
                                    }
                                },
                                dismissButton = {
                                    TextButton(
                                        enabled = updateDownloadProgress == null,
                                        onClick = {
                                            haptics.lowTick()
                                            viewModel.dismissUpdateDialog()
                                        }
                                    ) {
                                        Text("Later")
                                    }
                                }
                            )
                        }
                    }
                }
            }
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        handleIncomingIntent(intent)
    }

    override fun onResume() {
        super.onResume()
        viewModel.refreshSystemWallpaperStatus()
        viewModel.refreshColorBackendStatus(probeRoot = false)
        viewModel.checkForUpdatesIfDue()
    }

    private fun handleIncomingIntent(intent: Intent?) {
        if (intent == null) return
        if ((intent.flags and Intent.FLAG_ACTIVITY_LAUNCHED_FROM_HISTORY) != 0) return

        val uris = LinkedHashSet<Uri>()
        when (intent.action) {
            Intent.ACTION_VIEW -> {
                val data = intent.data
                if (data != null && data.scheme == "alivewall" && data.host == "auth") {
                    intent.action = null
                    intent.data = null
                    viewModel.handleGoogleAuthCallback(data)
                    return
                }
                data?.let(uris::add)
            }
            Intent.ACTION_SEND -> {
                IntentCompat.getParcelableExtra(intent, Intent.EXTRA_STREAM, Uri::class.java)?.let(uris::add)
            }
            Intent.ACTION_SEND_MULTIPLE -> {
                IntentCompat.getParcelableArrayListExtra(intent, Intent.EXTRA_STREAM, Uri::class.java)
                    ?.let(uris::addAll)
            }
            else -> return
        }

        val clip = intent.clipData
        if (clip != null) {
            for (i in 0 until clip.itemCount) {
                clip.getItemAt(i)?.uri?.let(uris::add)
            }
        }

        if (uris.isNotEmpty()) {
            intent.action = null
            intent.data = null
            viewModel.importZips(uris.toList())
        }
    }

    private fun shareWallpaper(item: com.alivewall.app.data.WallpaperItem) {
        viewModel.prepareShareWallpaper(item) { file, mimeType, shareText ->
            if (file != null) {
                val uri = FileProvider.getUriForFile(this, "$packageName.fileprovider", file)
                val sendIntent = Intent(Intent.ACTION_SEND).apply {
                    type = mimeType
                    putExtra(Intent.EXTRA_STREAM, uri)
                    putExtra(Intent.EXTRA_SUBJECT, item.title)
                    addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
                }
                startActivity(Intent.createChooser(sendIntent, "Share ${item.title}"))
            } else if (!shareText.isNullOrBlank()) {
                val sendIntent = Intent(Intent.ACTION_SEND).apply {
                    type = "text/plain"
                    putExtra(Intent.EXTRA_SUBJECT, item.title)
                    putExtra(Intent.EXTRA_TEXT, shareText)
                }
                startActivity(Intent.createChooser(sendIntent, "Share ${item.title}"))
            }
        }
    }

    private fun installVerifiedApk(apkFile: File) {
        if (!packageManager.canRequestPackageInstalls()) {
            Toast.makeText(
                this,
                "Allow AliveWall to install updates, then tap Update again",
                Toast.LENGTH_LONG
            ).show()
            runCatching {
                startActivity(
                    Intent(
                        Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,
                        Uri.parse("package:$packageName")
                    )
                )
            }
            return
        }
        runCatching {
            val uri = FileProvider.getUriForFile(this, "$packageName.fileprovider", apkFile)
            val intent = Intent(Intent.ACTION_VIEW).apply {
                setDataAndType(uri, "application/vnd.android.package-archive")
                addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
            }
            startActivity(intent)
        }
    }

    private fun launchLiveWallpaperChooser() {
        val component = ComponentName(this, AliveWallpaperService::class.java)
        val directIntent = Intent(WallpaperManager.ACTION_CHANGE_LIVE_WALLPAPER).apply {
            putExtra(WallpaperManager.EXTRA_LIVE_WALLPAPER_COMPONENT, component)
        }
        runCatching {
            liveWallpaperLauncher.launch(directIntent)
        }.onFailure {
            runCatching {
                liveWallpaperLauncher.launch(Intent(WallpaperManager.ACTION_LIVE_WALLPAPER_CHOOSER))
            }
        }
    }
}
