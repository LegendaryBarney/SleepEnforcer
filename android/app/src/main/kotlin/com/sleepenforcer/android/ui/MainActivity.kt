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
import com.sleepenforcer.android.ui.components.InstallPermissionGuideDialog
import com.sleepenforcer.android.ui.components.MissingPermissionsDialog
import com.sleepenforcer.android.ui.components.PermissionCenterCard
import com.sleepenforcer.android.ui.components.SafeTestCard
import com.sleepenforcer.android.ui.components.ScheduleConfigCard
import com.sleepenforcer.android.ui.components.StatusHeroCard
import com.sleepenforcer.android.ui.components.TestCompletedDialog
import com.sleepenforcer.android.ui.components.TestConfirmDialog
import com.sleepenforcer.android.ui.components.UpdateAvailableBannerChip
import com.sleepenforcer.android.ui.components.UpdateCard
import com.sleepenforcer.android.ui.theme.SleepColors
import com.sleepenforcer.android.ui.theme.SleepEnforcerTheme
import com.sleepenforcer.android.update.ApkInstaller
import com.sleepenforcer.android.update.UpdateCoordinator
import com.sleepenforcer.domain.ReminderMode
import kotlinx.coroutines.launch

/**
 * SleepEnforcer Android 主設定與權限檢核畫面。
 * - 遵守 Android 16/17 強制 Edge-to-Edge（enableEdgeToEdge + WindowInsets.safeDrawing）。
 * - 遵守 Android 17 大螢幕／摺疊機自適應（寬度上限 600dp 置中、不鎖螢幕方向）。
 * - 每次 ON_RESUME 自動刷新系統權限狀態與排程狀態。
 */
class MainActivity : ComponentActivity() {

    private val coordinator: SleepEngineCoordinator by lazy {
        SleepEngineCoordinator.getInstance(applicationContext)
    }

    private val updateCoordinator: UpdateCoordinator by lazy {
        UpdateCoordinator.getInstance(applicationContext)
    }

    private val viewModel: MainViewModel by viewModels {
        MainViewModel.factory(coordinator, updateCoordinator)
    }

    private val notificationPermissionLauncher = registerForActivityResult(
        ActivityResultContracts.RequestPermission()
    ) { granted ->
        viewModel.refreshPermissionsAndState()
        if (!granted) {
            // 若遭使用者拒絕或系統不再彈窗，安全降級導向系統通知設定頁
            coordinator.permissionChecker.openPermissionSettings(
                hostContext = this,
                id = PermissionId.NOTIFICATION
            )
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
                }

                LifecycleEventEffect(Lifecycle.Event.ON_STOP) {
                    viewModel.onStopMelodyPreview()
                }

                MainScreen(
                    uiState = uiState,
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
}

@Composable
fun MainScreen(
    uiState: MainUiState,
    onRequestPermission: (PermissionId) -> Unit,
    onScheduleEnabledChanged: (Boolean) -> Unit,
    onStartTimeChanged: (hour: Int, minute: Int) -> Unit,
    onDurationPresetSelected: (Int) -> Unit,
    onDurationInputChanged: (String) -> Unit,
    onDayToggled: (java.time.DayOfWeek) -> Unit,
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

    LaunchedEffect(uiState.scrollToUpdateSectionNonce) {
        if (uiState.scrollToUpdateSectionNonce > 0L) {
            withFrameNanos { }
            withFrameNanos { }
            scrollState.animateScrollTo(updateCardTopPx)
            onConsumeScrollToUpdateSection()
        }
    }

    Scaffold(
        containerColor = SleepColors.Background,
        contentWindowInsets = WindowInsets.safeDrawing,
        snackbarHost = {
            SnackbarHost(hostState = snackbarHostState) { data ->
                Snackbar(
                    snackbarData = data,
                    containerColor = SleepColors.CardSurface,
                    contentColor = SleepColors.TextPrimary,
                    actionColor = SleepColors.Emerald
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
                    .padding(horizontal = 16.dp, vertical = 16.dp),
                verticalArrangement = Arrangement.spacedBy(16.dp)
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
