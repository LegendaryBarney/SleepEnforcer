package com.sleepenforcer.android.ui

import android.Manifest
import android.content.Intent
import android.graphics.Color as AndroidColor
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.activity.viewModels
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawing
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Snackbar
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.positionInParent
import androidx.compose.ui.unit.dp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LifecycleEventEffect
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.sleepenforcer.android.engine.SleepEngineCoordinator
import com.sleepenforcer.android.platform.NotificationHelper
import com.sleepenforcer.android.platform.PermissionId
import com.sleepenforcer.android.sync.SyncCoordinator
import com.sleepenforcer.android.ui.components.DeviceSyncTab
import com.sleepenforcer.android.ui.components.InstallPermissionGuideDialog
import com.sleepenforcer.android.ui.components.MissingPermissionsDialog
import com.sleepenforcer.android.ui.components.PermissionCenterCard
import com.sleepenforcer.android.ui.components.QrScannerDialog
import com.sleepenforcer.android.ui.components.SafeTestCard
import com.sleepenforcer.android.ui.components.ScheduleConfigCard
import com.sleepenforcer.android.ui.components.SegmentedTabBar
import com.sleepenforcer.android.ui.components.StatusHeroCard
import com.sleepenforcer.android.ui.components.TestCompletedDialog
import com.sleepenforcer.android.ui.components.TestConfirmDialog
import com.sleepenforcer.android.ui.components.UpdateAvailableBannerChip
import com.sleepenforcer.android.ui.components.UpdateCard
import com.sleepenforcer.android.ui.components.WorkGuardTab
import com.sleepenforcer.android.ui.theme.SleepColors
import com.sleepenforcer.android.ui.theme.SleepEnforcerTheme
import com.sleepenforcer.android.update.ApkInstaller
import com.sleepenforcer.android.update.UpdateCoordinator
import com.sleepenforcer.android.work.WorkGuardCoordinator
import com.sleepenforcer.domain.ReminderMode
import com.sleepenforcer.domain.work.SedentaryPreset
import kotlinx.coroutines.launch
import java.time.DayOfWeek

/**
 * SleepEnforcer Android 主設定與權限檢核畫面。
 * - 遵守 Android 16/17 強制 Edge-to-Edge（enableEdgeToEdge + WindowInsets.safeDrawing）。
 * - 遵守 Android 17 大螢幕／摺疊機自適應（寬度上限 600dp 置中、不鎖螢幕方向）。
 * - 對稱 3 分頁：`☾ 夜間守護` ｜ `☀ 久坐護眼` ｜ `⇄ 裝置同步`，底部共用 `UpdateCard`。
 * - 選配權限（CAMERA / ACTIVITY_RECOGNITION / ACCESS_COARSE_LOCATION）僅在使用者主動點擊開啟時申請，
 *   拒權立即優雅降級並提示友善訊息，絕不閃退。
 */
class MainActivity : ComponentActivity() {

    private val coordinator: SleepEngineCoordinator by lazy {
        SleepEngineCoordinator.getInstance(applicationContext)
    }

    private val updateCoordinator: UpdateCoordinator by lazy {
        UpdateCoordinator.getInstance(applicationContext)
    }

    private val workGuardCoordinator: WorkGuardCoordinator by lazy {
        WorkGuardCoordinator.getInstance(applicationContext)
    }

    private val syncCoordinator: SyncCoordinator by lazy {
        SyncCoordinator.getInstance(applicationContext)
    }

    private val viewModel: MainViewModel by viewModels {
        MainViewModel.factory(
            coordinator = coordinator,
            updateCoordinator = updateCoordinator,
            workGuardCoordinator = workGuardCoordinator,
            syncCoordinator = syncCoordinator
        )
    }

    private val notificationPermissionLauncher = registerForActivityResult(
        ActivityResultContracts.RequestPermission()
    ) { granted ->
        viewModel.refreshPermissionsAndState()
        if (!granted) {
            coordinator.permissionChecker.openPermissionSettings(
                hostContext = this,
                id = PermissionId.NOTIFICATION
            )
        }
    }

    private val activityRecognitionLauncher = registerForActivityResult(
        ActivityResultContracts.RequestPermission()
    ) { granted ->
        if (granted) {
            viewModel.onWorkStepDetectionChanged(true)
            viewModel.onRefreshWorkSensors()
        } else {
            viewModel.onWorkStepDetectionChanged(false)
            viewModel.onRefreshWorkSensors()
            viewModel.showSnackbar("未授權「身體活動」，已維持關閉計步偵測（不影響其他守護功能）")
        }
    }

    private val coarseLocationLauncher = registerForActivityResult(
        ActivityResultContracts.RequestPermission()
    ) { granted ->
        if (granted) {
            viewModel.onWorkLocationMoveChanged(true)
            viewModel.onRefreshWorkSensors()
        } else {
            viewModel.onWorkLocationMoveChanged(false)
            viewModel.onRefreshWorkSensors()
            viewModel.showSnackbar("未授權「約略位置」，已維持關閉定位移動偵測（可正常改用計步偵測）")
        }
    }

    private val cameraPermissionLauncher = registerForActivityResult(
        ActivityResultContracts.RequestPermission()
    ) { granted ->
        if (granted) {
            viewModel.onOpenQrScanner()
        } else {
            viewModel.showSnackbar("未授權相機權限，請改用下方「手動輸入 6 位數配對碼」完成配對")
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)

        enableEdgeToEdge(
            statusBarStyle = SystemBarStyle.dark(AndroidColor.TRANSPARENT),
            navigationBarStyle = SystemBarStyle.dark(AndroidColor.TRANSPARENT)
        )

        handleUpdateIntent(intent)

        setContent {
            SleepEnforcerTheme {
                val uiState by viewModel.uiState.collectAsStateWithLifecycle()

                LifecycleEventEffect(Lifecycle.Event.ON_RESUME) {
                    viewModel.refreshPermissionsAndState()
                    viewModel.onResumeRefreshUpdatePermission()
                    viewModel.onRefreshWorkSensors()
                    viewModel.onSyncForegroundChanged(true)
                }

                LifecycleEventEffect(Lifecycle.Event.ON_STOP) {
                    viewModel.onStopMelodyPreview()
                    viewModel.onSyncForegroundChanged(false)
                }

                MainScreen(
                    uiState = uiState,
                    onSelectTab = viewModel::onSelectTab,
                    onRequestPermission = ::handlePermissionRequest,
                    onScheduleEnabledChanged = viewModel::onScheduleEnabledChanged,
                    onStartTimeChanged = viewModel::onStartTimeChanged,
                    onDurationPresetSelected = viewModel::onDurationPresetSelected,
                    onDurationInputChanged = viewModel::onDurationInputChanged,
                    onDayToggled = viewModel::onDayToggled,
                    onSelectEveryDay = viewModel::onSelectEveryDay,
                    onSelectWeekdays = viewModel::onSelectWeekdays,
                    onPreWarningSelected = viewModel::onPreWarningSelected,
                    onReminderModeSelected = viewModel::onReminderModeSelected,
                    onMusicVolumeChanged = viewModel::onMusicVolumeChanged,
                    onAutoMuteOnLockChanged = viewModel::onAutoMuteOnLockChanged,
                    onToggleMelodyPreview = viewModel::onToggleMelodyPreview,
                    onReminderMessageChanged = viewModel::onReminderMessageChanged,
                    onSaveClick = viewModel::saveDraftSettings,
                    onSelectTestSeconds = viewModel::onSelectTestSeconds,
                    onRequestRunTest = viewModel::onRequestRunTest,
                    onDismissMissingPermissionDialog = viewModel::onDismissMissingPermissionDialog,
                    onDismissTestConfirmDialog = viewModel::onDismissTestConfirmDialog,
                    onConfirmStartTest = viewModel::onConfirmStartTest,
                    onDismissTestCompletedDialog = viewModel::onDismissTestCompletedDialog,
                    onWorkEnabledChanged = viewModel::onWorkEnabledChanged,
                    onWorkAllDayEyeCareChanged = viewModel::onWorkAllDayEyeCareChanged,
                    onWorkStartTimeChanged = viewModel::onWorkStartTimeChanged,
                    onWorkEndTimeChanged = viewModel::onWorkEndTimeChanged,
                    onWorkDayToggled = viewModel::onWorkDayToggled,
                    onWorkSelectWeekdays = viewModel::onWorkSelectWeekdays,
                    onWorkSelectEveryDay = viewModel::onWorkSelectEveryDay,
                    onWorkPresetSelected = viewModel::onWorkPresetSelected,
                    onWorkEyeIntervalChanged = viewModel::onWorkEyeIntervalChanged,
                    onWorkEyeDurationChanged = viewModel::onWorkEyeDurationChanged,
                    onWorkSedentaryMultiplierChanged = viewModel::onWorkSedentaryMultiplierChanged,
                    onWorkSedentaryBreakMinutesChanged = viewModel::onWorkSedentaryBreakMinutesChanged,
                    onWorkStepDetectionToggleRequested = ::handleStepDetectionToggle,
                    onWorkStepThresholdChanged = viewModel::onWorkStepThresholdChanged,
                    onWorkLocationMoveToggleRequested = ::handleLocationMoveToggle,
                    onWorkSaveClick = viewModel::saveWorkDraftSettings,
                    onPreviewEyeCareClick = viewModel::onPreviewEyeCareBanner,
                    onTestSedentaryBreakClick = viewModel::onStartSedentaryBreakTest,
                    onScanQrClick = ::handleScanQrClick,
                    onQrCodeScanned = viewModel::onQrCodeScanned,
                    onDismissQrScanner = viewModel::onDismissQrScanner,
                    onManualIpChanged = viewModel::onManualIpChanged,
                    onManualPortChanged = viewModel::onManualPortChanged,
                    onManualPinChanged = viewModel::onManualPinChanged,
                    onPairByPinClick = viewModel::onPairByPinClick,
                    onTriggerImmediateSync = viewModel::onTriggerImmediateSync,
                    onUnpairClick = viewModel::onUnpairClick,
                    onSyncNightFlagChanged = viewModel::onSyncNightFlagChanged,
                    onSyncAudioFlagChanged = viewModel::onSyncAudioFlagChanged,
                    onSyncWorkFlagChanged = viewModel::onSyncWorkFlagChanged,
                    onSyncActivityFlagChanged = viewModel::onSyncActivityFlagChanged,
                    onConsumeSnackbar = viewModel::consumeSnackbarMessage,
                    onAutoCheckUpdatesChanged = viewModel::onAutoCheckUpdatesChanged,
                    onCheckForUpdatesClick = viewModel::onCheckForUpdatesClick,
                    onStartOrInstallUpdateClick = viewModel::onStartOrInstallUpdateClick,
                    onCancelUpdateDownload = viewModel::onCancelUpdateDownload,
                    onSnoozeUpdate = viewModel::onSnoozeUpdate,
                    onSkipUpdate = viewModel::onSkipUpdate,
                    onOpenReleasesPageClick = { url -> ApkInstaller.openReleasesPage(this, url) },
                    onOpenInstallPermissionSettings = viewModel::onOpenInstallPermissionSettings,
                    onDismissInstallPermissionDialog = viewModel::onDismissInstallPermissionDialog,
                    onConsumeScrollToUpdateSection = viewModel::consumeScrollToUpdateSection
                )
            }
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        handleUpdateIntent(intent)
    }

    private fun handleUpdateIntent(intent: Intent?) {
        if (intent?.getBooleanExtra(NotificationHelper.EXTRA_OPEN_UPDATE_SECTION, false) == true) {
            intent.removeExtra(NotificationHelper.EXTRA_OPEN_UPDATE_SECTION)
            viewModel.onNotificationOpenUpdateSection()
        }
    }

    private fun handlePermissionRequest(id: PermissionId) {
        if (id == PermissionId.NOTIFICATION && !coordinator.permissionChecker.isNotificationPermissionGranted()) {
            notificationPermissionLauncher.launch(Manifest.permission.POST_NOTIFICATIONS)
            return
        }
        coordinator.permissionChecker.openPermissionSettings(
            hostContext = this,
            id = id
        )
    }

    private fun handleStepDetectionToggle(enabled: Boolean) {
        if (!enabled) {
            viewModel.onWorkStepDetectionChanged(false)
            return
        }
        if (coordinator.permissionChecker.isActivityRecognitionGranted()) {
            viewModel.onWorkStepDetectionChanged(true)
            viewModel.onRefreshWorkSensors()
        } else {
            activityRecognitionLauncher.launch(Manifest.permission.ACTIVITY_RECOGNITION)
        }
    }

    private fun handleLocationMoveToggle(enabled: Boolean) {
        if (!enabled) {
            viewModel.onWorkLocationMoveChanged(false)
            return
        }
        if (coordinator.permissionChecker.isCoarseLocationGranted()) {
            viewModel.onWorkLocationMoveChanged(true)
            viewModel.onRefreshWorkSensors()
        } else {
            coarseLocationLauncher.launch(Manifest.permission.ACCESS_COARSE_LOCATION)
        }
    }

    private fun handleScanQrClick() {
        if (coordinator.permissionChecker.isCameraPermissionGranted()) {
            viewModel.onOpenQrScanner()
        } else {
            cameraPermissionLauncher.launch(Manifest.permission.CAMERA)
        }
    }
}

@Composable
fun MainScreen(
    uiState: MainUiState,
    onRequestPermission: (PermissionId) -> Unit,
    onScheduleEnabledChanged: (Boolean) -> Unit,
    onStartTimeChanged: (hour: Int, minute: Int) -> Unit,
    onDurationPresetSelected: (Int) -> Unit,
    onDurationInputChanged: (String) -> Unit,
    onDayToggled: (DayOfWeek) -> Unit,
    onSelectEveryDay: () -> Unit,
    onSelectWeekdays: () -> Unit,
    onPreWarningSelected: (Int) -> Unit,
    onReminderModeSelected: (ReminderMode) -> Unit,
    onMusicVolumeChanged: (Int) -> Unit,
    onAutoMuteOnLockChanged: (Boolean) -> Unit,
    onToggleMelodyPreview: () -> Unit,
    onReminderMessageChanged: (String) -> Unit,
    onSaveClick: () -> Unit,
    onSelectTestSeconds: (Int) -> Unit,
    onRequestRunTest: () -> Unit,
    onDismissMissingPermissionDialog: () -> Unit,
    onDismissTestConfirmDialog: () -> Unit,
    onConfirmStartTest: () -> Unit,
    onDismissTestCompletedDialog: () -> Unit,
    onConsumeSnackbar: () -> Unit,
    onSelectTab: (MainTab) -> Unit = {},
    onWorkEnabledChanged: (Boolean) -> Unit = {},
    onWorkAllDayEyeCareChanged: (Boolean) -> Unit = {},
    onWorkStartTimeChanged: (hour: Int, minute: Int) -> Unit = { _, _ -> },
    onWorkEndTimeChanged: (hour: Int, minute: Int) -> Unit = { _, _ -> },
    onWorkDayToggled: (DayOfWeek) -> Unit = {},
    onWorkSelectWeekdays: () -> Unit = {},
    onWorkSelectEveryDay: () -> Unit = {},
    onWorkPresetSelected: (SedentaryPreset) -> Unit = {},
    onWorkEyeIntervalChanged: (Int) -> Unit = {},
    onWorkEyeDurationChanged: (Int) -> Unit = {},
    onWorkSedentaryMultiplierChanged: (Int) -> Unit = {},
    onWorkSedentaryBreakMinutesChanged: (Int) -> Unit = {},
    onWorkStepDetectionToggleRequested: (Boolean) -> Unit = {},
    onWorkStepThresholdChanged: (Int) -> Unit = {},
    onWorkLocationMoveToggleRequested: (Boolean) -> Unit = {},
    onWorkSaveClick: () -> Unit = {},
    onPreviewEyeCareClick: () -> Unit = {},
    onTestSedentaryBreakClick: () -> Unit = {},
    onScanQrClick: () -> Unit = {},
    onQrCodeScanned: (String) -> Unit = {},
    onDismissQrScanner: () -> Unit = {},
    onManualIpChanged: (String) -> Unit = {},
    onManualPortChanged: (String) -> Unit = {},
    onManualPinChanged: (String) -> Unit = {},
    onPairByPinClick: () -> Unit = {},
    onTriggerImmediateSync: () -> Unit = {},
    onUnpairClick: () -> Unit = {},
    onSyncNightFlagChanged: (Boolean) -> Unit = {},
    onSyncAudioFlagChanged: (Boolean) -> Unit = {},
    onSyncWorkFlagChanged: (Boolean) -> Unit = {},
    onSyncActivityFlagChanged: (Boolean) -> Unit = {},
    onAutoCheckUpdatesChanged: (Boolean) -> Unit = {},
    onCheckForUpdatesClick: () -> Unit = {},
    onStartOrInstallUpdateClick: () -> Unit = {},
    onCancelUpdateDownload: () -> Unit = {},
    onSnoozeUpdate: () -> Unit = {},
    onSkipUpdate: () -> Unit = {},
    onOpenReleasesPageClick: (String) -> Unit = {},
    onOpenInstallPermissionSettings: () -> Unit = {},
    onDismissInstallPermissionDialog: () -> Unit = {},
    onConsumeScrollToUpdateSection: () -> Unit = {}
) {
    val snackbarHostState = remember { SnackbarHostState() }
    val scrollState = rememberScrollState()
    val coroutineScope = rememberCoroutineScope()
    var updateCardTopPx by remember { mutableIntStateOf(0) }

    val scrollToUpdateCard: () -> Unit = {
        coroutineScope.launch {
            scrollState.animateScrollTo(updateCardTopPx)
        }
    }

    LaunchedEffect(uiState.snackbarMessage) {
        val message = uiState.snackbarMessage ?: return@LaunchedEffect
        snackbarHostState.showSnackbar(message)
        onConsumeSnackbar()
    }

    // 無論目前停留於哪一個分頁，點擊更新通知皆會捲動至底部共用 UpdateCard
    LaunchedEffect(uiState.scrollToUpdateSectionNonce) {
        if (uiState.scrollToUpdateSectionNonce > 0L) {
            withFrameNanos { }
            withFrameNanos { }
            scrollState.animateScrollTo(updateCardTopPx)
            onConsumeScrollToUpdateSection()
        }
    }

    Scaffold(
        containerColor = SleepColors.BgMidnight,
        contentWindowInsets = WindowInsets.safeDrawing,
        snackbarHost = {
            SnackbarHost(hostState = snackbarHostState) { data ->
                Snackbar(
                    snackbarData = data,
                    containerColor = SleepColors.CardElevated,
                    contentColor = SleepColors.TextPrimary,
                    actionColor = SleepColors.IceBlueLight
                )
            }
        }
    ) { innerPadding ->
        Box(
            modifier = Modifier
                .fillMaxSize()
                .padding(innerPadding),
            contentAlignment = Alignment.TopCenter
        ) {
            Column(
                modifier = Modifier
                    .widthIn(max = 600.dp)
                    .fillMaxWidth()
                    .verticalScroll(scrollState)
                    .padding(horizontal = 16.dp, vertical = 14.dp),
                verticalArrangement = Arrangement.spacedBy(14.dp)
            ) {
                StatusHeroCard(
                    runtimeSnapshot = uiState.runtimeSnapshot,
                    previewSettings = uiState.previewSettings,
                    hasUnsavedChanges = uiState.hasUnsavedChanges,
                    nowLocal = uiState.nowLocal
                )

                UpdateAvailableBannerChip(
                    snapshot = uiState.updateSnapshot,
                    onClick = scrollToUpdateCard
                )

                SegmentedTabBar(
                    selectedTab = uiState.selectedTab,
                    onSelectTab = onSelectTab
                )

                when (uiState.selectedTab) {
                    MainTab.Night -> {
                        PermissionCenterCard(
                            permissionSnapshot = uiState.permissionSnapshot,
                            onRequestPermission = onRequestPermission
                        )

                        ScheduleConfigCard(
                            draftSettings = uiState.draftSettings,
                            durationInputText = uiState.durationInputText,
                            isDurationOutOfRange = uiState.isDurationInputOutOfRange,
                            hasUnsavedChanges = uiState.hasUnsavedChanges,
                            isSaving = uiState.isSaving,
                            isMelodyPreviewPlaying = uiState.isMelodyPreviewPlaying,
                            onScheduleEnabledChanged = onScheduleEnabledChanged,
                            onStartTimeChanged = onStartTimeChanged,
                            onDurationPresetSelected = onDurationPresetSelected,
                            onDurationInputChanged = onDurationInputChanged,
                            onDayToggled = onDayToggled,
                            onSelectEveryDay = onSelectEveryDay,
                            onSelectWeekdays = onSelectWeekdays,
                            onPreWarningSelected = onPreWarningSelected,
                            onReminderModeSelected = onReminderModeSelected,
                            onMusicVolumeChanged = onMusicVolumeChanged,
                            onAutoMuteOnLockChanged = onAutoMuteOnLockChanged,
                            onToggleMelodyPreview = onToggleMelodyPreview,
                            onReminderMessageChanged = onReminderMessageChanged,
                            onSaveClick = onSaveClick
                        )

                        SafeTestCard(
                            selectedTestSeconds = uiState.selectedTestSeconds,
                            onSelectTestSeconds = onSelectTestSeconds,
                            onRequestRunTest = onRequestRunTest
                        )
                    }

                    MainTab.Work -> {
                        WorkGuardTab(
                            draftSettings = uiState.workDraftSettings,
                            hasUnsavedChanges = uiState.workHasUnsavedChanges,
                            isSaving = uiState.workIsSaving,
                            workSnapshot = uiState.workSnapshot,
                            sensorStatus = uiState.workSensorStatus,
                            onWorkEnabledChanged = onWorkEnabledChanged,
                            onAllDayEyeCareChanged = onWorkAllDayEyeCareChanged,
                            onWorkStartTimeChanged = onWorkStartTimeChanged,
                            onWorkEndTimeChanged = onWorkEndTimeChanged,
                            onWorkDayToggled = onWorkDayToggled,
                            onSelectWeekdays = onWorkSelectWeekdays,
                            onSelectEveryDay = onWorkSelectEveryDay,
                            onPresetSelected = onWorkPresetSelected,
                            onEyeIntervalChanged = onWorkEyeIntervalChanged,
                            onEyeDurationChanged = onWorkEyeDurationChanged,
                            onSedentaryMultiplierChanged = onWorkSedentaryMultiplierChanged,
                            onSedentaryBreakMinutesChanged = onWorkSedentaryBreakMinutesChanged,
                            onStepDetectionToggleRequested = onWorkStepDetectionToggleRequested,
                            onStepThresholdChanged = onWorkStepThresholdChanged,
                            onLocationMoveToggleRequested = onWorkLocationMoveToggleRequested,
                            onSaveClick = onWorkSaveClick,
                            onPreviewEyeCareClick = onPreviewEyeCareClick,
                            onTestSedentaryBreakClick = onTestSedentaryBreakClick
                        )
                    }

                    MainTab.Sync -> {
                        DeviceSyncTab(
                            syncSnapshot = uiState.syncSnapshot,
                            isPairing = uiState.syncIsPairing,
                            isSyncing = uiState.syncIsSyncing,
                            manualIpInput = uiState.syncManualIpInput,
                            manualPortInput = uiState.syncManualPortInput,
                            manualPinInput = uiState.syncManualPinInput,
                            pairErrorMessage = uiState.syncPairErrorMessage,
                            onScanQrClick = onScanQrClick,
                            onManualIpChanged = onManualIpChanged,
                            onManualPortChanged = onManualPortChanged,
                            onManualPinChanged = onManualPinChanged,
                            onPairByPinClick = onPairByPinClick,
                            onTriggerImmediateSync = onTriggerImmediateSync,
                            onUnpairClick = onUnpairClick,
                            onSyncNightFlagChanged = onSyncNightFlagChanged,
                            onSyncAudioFlagChanged = onSyncAudioFlagChanged,
                            onSyncWorkFlagChanged = onSyncWorkFlagChanged,
                            onSyncActivityFlagChanged = onSyncActivityFlagChanged
                        )
                    }
                }

                UpdateCard(
                    snapshot = uiState.updateSnapshot,
                    onAutoCheckChanged = onAutoCheckUpdatesChanged,
                    onCheckUpdatesClick = onCheckForUpdatesClick,
                    onStartOrInstallClick = onStartOrInstallUpdateClick,
                    onCancelDownloadClick = onCancelUpdateDownload,
                    onSnoozeClick = onSnoozeUpdate,
                    onSkipClick = onSkipUpdate,
                    onOpenReleasesPageClick = onOpenReleasesPageClick,
                    modifier = Modifier.onGloballyPositioned { coords ->
                        updateCardTopPx = coords.positionInParent().y.toInt()
                    }
                )

                Spacer(modifier = Modifier.height(12.dp))
            }
        }
    }

    if (uiState.showQrScannerDialog) {
        QrScannerDialog(
            onValidQrScanned = onQrCodeScanned,
            onDismiss = onDismissQrScanner,
            onSwitchToManualPin = onDismissQrScanner
        )
    }

    if (uiState.showMissingPermissionDialog) {
        MissingPermissionsDialog(
            missingPermissions = uiState.missingPermissions,
            onOpenPermission = onRequestPermission,
            onDismiss = onDismissMissingPermissionDialog
        )
    }

    if (uiState.showTestConfirmDialog) {
        TestConfirmDialog(
            selectedSeconds = uiState.selectedTestSeconds,
            onConfirm = onConfirmStartTest,
            onDismiss = onDismissTestConfirmDialog
        )
    }

    if (uiState.showTestCompletedDialog) {
        TestCompletedDialog(
            onDismiss = onDismissTestCompletedDialog
        )
    }

    if (uiState.showInstallPermissionDialog) {
        InstallPermissionGuideDialog(
            onGoToSettings = onOpenInstallPermissionSettings,
            onDismiss = onDismissInstallPermissionDialog
        )
    }
}
