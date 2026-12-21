package com.sleepenforcer.android

import com.sleepenforcer.android.engine.LockRuntimeSnapshot
import com.sleepenforcer.android.engine.TriggerSource
import com.sleepenforcer.android.platform.PermissionSnapshot
import com.sleepenforcer.android.ui.MainViewModel
import com.sleepenforcer.android.ui.SleepEngineGateway
import com.sleepenforcer.android.ui.UpdateGateway
import com.sleepenforcer.android.update.UpdateUiSnapshot
import com.sleepenforcer.domain.SleepGuardState
import com.sleepenforcer.domain.SleepSettings
import com.sleepenforcer.domain.update.ReleaseAssetInfo
import com.sleepenforcer.domain.update.SemanticVersion
import com.sleepenforcer.domain.update.UpdateCandidate
import com.sleepenforcer.domain.update.UpdateChannel
import com.sleepenforcer.domain.update.UpdateCheckResult
import com.sleepenforcer.domain.update.UpdatePolicy
import com.sleepenforcer.domain.update.UpdateState
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.advanceUntilIdle
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.test.setMain
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import java.time.LocalDateTime

@OptIn(ExperimentalCoroutinesApi::class)
class UpdateViewModelTest {

    private val testDispatcher = StandardTestDispatcher()

    @Before
    fun setUp() {
        Dispatchers.setMain(testDispatcher)
    }

    @After
    fun tearDown() {
        Dispatchers.resetMain()
    }

    @Test
    fun missingInstallPermissionShowsDialogAndResumeContinuesDownloadWhenUnlocked() = runTest {
        val updateGateway = FakeUpdateGateway(
            initialSnapshot = UpdateUiSnapshot(
                state = UpdateState.UpdateAvailable,
                currentVersionName = "1.2.0",
                candidate = sampleCandidate()
            ),
            canInstall = false,
            isLocked = false
        )
        val viewModel = createViewModel(updateGateway)
        advanceUntilIdle()

        // 點「立即更新」但尚未授權 -> 彈出 InstallPermissionGuideDialog 並標記待授權續接
        viewModel.onStartOrInstallUpdateClick()
        advanceUntilIdle()
        assertTrue(viewModel.uiState.value.showInstallPermissionDialog)
        assertTrue(updateGateway.snapshot.value.pendingInstallAfterPermissionGrant)
        assertEquals(0, updateGateway.successfulDownloads)

        // 點「前往授權」-> 關閉對話框並導向授權設定頁
        viewModel.onOpenInstallPermissionSettings()
        assertFalse(viewModel.uiState.value.showInstallPermissionDialog)
        assertEquals(1, updateGateway.openSettingsCalls)

        // 使用者未授權就返回 -> 不應繼續下載
        viewModel.onResumeRefreshUpdatePermission()
        advanceUntilIdle()
        assertEquals(0, updateGateway.successfulDownloads)

        // 使用者完成授權後返回 ON_RESUME -> 自動續接下載
        updateGateway.canInstall = true
        viewModel.onResumeRefreshUpdatePermission()
        advanceUntilIdle()
        assertFalse(viewModel.uiState.value.showInstallPermissionDialog)
        assertEquals(1, updateGateway.successfulDownloads)
        assertEquals(UpdateState.ReadyToInstall, viewModel.uiState.value.updateSnapshot.state)
    }

    @Test
    fun resumeWhileLockedDoesNotAutoLaunchInstallEvenAfterPermissionGranted() = runTest {
        val updateGateway = FakeUpdateGateway(
            initialSnapshot = UpdateUiSnapshot(
                state = UpdateState.ReadyToInstall,
                currentVersionName = "1.2.0",
                candidate = sampleCandidate(),
                needsInstallPermission = true,
                pendingInstallAfterPermissionGrant = true,
                isLocked = true
            ),
            canInstall = true,
            isLocked = true
        )
        val viewModel = createViewModel(updateGateway)
        advanceUntilIdle()

        viewModel.onResumeRefreshUpdatePermission()
        advanceUntilIdle()
        assertEquals(0, updateGateway.launchInstallCalls)
        assertTrue(updateGateway.snapshot.value.pendingInstallAfterPermissionGrant)

        // 解鎖後再次 ON_RESUME -> 正常拉起安裝畫面
        updateGateway.isLocked = false
        viewModel.onResumeRefreshUpdatePermission()
        advanceUntilIdle()
        assertEquals(1, updateGateway.launchInstallCalls)
        assertFalse(updateGateway.snapshot.value.pendingInstallAfterPermissionGrant)
    }

    @Test
    fun cancelSnoozeSkipToggleAndNotificationScrollExtraWireCorrectly() = runTest {
        val updateGateway = FakeUpdateGateway(
            initialSnapshot = UpdateUiSnapshot(
                state = UpdateState.UpdateAvailable,
                currentVersionName = "1.2.0",
                candidate = sampleCandidate()
            )
        )
        val viewModel = createViewModel(updateGateway)
        advanceUntilIdle()

        viewModel.onCheckForUpdatesClick()
        advanceUntilIdle()
        assertEquals(listOf(true), updateGateway.checkCalls)

        viewModel.onCancelUpdateDownload()
        assertEquals(1, updateGateway.cancelCalls)

        viewModel.onSnoozeUpdate()
        advanceUntilIdle()
        assertEquals(1, updateGateway.snoozeCalls)

        viewModel.onSkipUpdate()
        advanceUntilIdle()
        assertEquals(1, updateGateway.skipCalls)

        viewModel.onAutoCheckUpdatesChanged(false)
        advanceUntilIdle()
        assertEquals(listOf(false), updateGateway.autoCheckUpdatesChanges)
        assertFalse(viewModel.uiState.value.updateSnapshot.autoCheckUpdates)

        // 通知 Intent Extra 觸發捲動事件與消費
        assertEquals(0L, viewModel.uiState.value.scrollToUpdateSectionNonce)
        viewModel.onNotificationOpenUpdateSection()
        assertEquals(1L, viewModel.uiState.value.scrollToUpdateSectionNonce)
        viewModel.consumeScrollToUpdateSection()
        assertEquals(0L, viewModel.uiState.value.scrollToUpdateSectionNonce)
    }

    @Test
    fun dismissInstallPermissionDialogClosesDialogCleanly() = runTest {
        val updateGateway = FakeUpdateGateway(
            initialSnapshot = UpdateUiSnapshot(
                state = UpdateState.UpdateAvailable,
                currentVersionName = "1.2.0",
                candidate = sampleCandidate()
            ),
            canInstall = false
        )
        val viewModel = createViewModel(updateGateway)
        advanceUntilIdle()

        viewModel.onStartOrInstallUpdateClick()
        advanceUntilIdle()
        assertTrue(viewModel.uiState.value.showInstallPermissionDialog)

        viewModel.onDismissInstallPermissionDialog()
        assertFalse(viewModel.uiState.value.showInstallPermissionDialog)
    }

    private fun createViewModel(updateGateway: UpdateGateway): MainViewModel = MainViewModel(
        gateway = MinimalSleepEngineGateway(),
        nowProvider = { LocalDateTime.of(2026, 12, 21, 18, 0, 0) },
        startClockTicker = false,
        updateGateway = updateGateway
    )

    private fun sampleCandidate() = UpdateCandidate(
        channel = UpdateChannel.ANDROID,
        version = SemanticVersion(1, 3, 0),
        tagName = "android-v1.3.0",
        releaseTitle = "Android v1.3.0",
        releaseNotes = "更新重點",
        summary = "支援自動更新",
        htmlUrl = UpdatePolicy.RELEASES_PAGE_URL,
        asset = ReleaseAssetInfo(
            name = "SleepEnforcer-Android-v1.3.0.apk",
            browserDownloadUrl = "https://github.com/LegendaryBarney/SleepEnforcer/releases/download/android-v1.3.0/SleepEnforcer-Android-v1.3.0.apk",
            size = 29_000_000L,
            digest = "sha256:" + "a".repeat(64)
        ),
        expectedSha256 = "a".repeat(64)
    )

    private class FakeUpdateGateway(
        initialSnapshot: UpdateUiSnapshot,
        var canInstall: Boolean = true,
        var isLocked: Boolean = false
    ) : UpdateGateway {
        private val _snapshot = MutableStateFlow(initialSnapshot)
        override val snapshot: StateFlow<UpdateUiSnapshot> = _snapshot.asStateFlow()

        val checkCalls = mutableListOf<Boolean>()
        val autoCheckUpdatesChanges = mutableListOf<Boolean>()
        var openSettingsCalls = 0
        var cancelCalls = 0
        var snoozeCalls = 0
        var skipCalls = 0
        var launchInstallCalls = 0
        var successfulDownloads = 0

        override suspend fun checkForUpdates(isManual: Boolean): UpdateCheckResult? {
            checkCalls += isManual
            return UpdateCheckResult.UpToDate
        }

        override suspend fun startDownloadAndVerify(): Boolean {
            if (!canInstall) {
                _snapshot.value = _snapshot.value.copy(
                    needsInstallPermission = true,
                    pendingInstallAfterPermissionGrant = true
                )
                return false
            }
            if (isLocked) return false
            successfulDownloads++
            _snapshot.value = _snapshot.value.copy(
                state = UpdateState.ReadyToInstall,
                needsInstallPermission = false,
                pendingInstallAfterPermissionGrant = false,
                progressPercent = 100
            )
            return true
        }

        override fun cancelDownload() {
            cancelCalls++
        }

        override fun launchVerifiedInstall(): Boolean {
            if (isLocked) return false
            if (!canInstall) {
                _snapshot.value = _snapshot.value.copy(
                    needsInstallPermission = true,
                    pendingInstallAfterPermissionGrant = true
                )
                return false
            }
            launchInstallCalls++
            return true
        }

        override fun openUnknownAppSourcesSettings(): Boolean {
            openSettingsCalls++
            return true
        }

        override fun onPermissionResumeCheck(): Boolean {
            val shouldContinue = _snapshot.value.pendingInstallAfterPermissionGrant && canInstall && !isLocked
            _snapshot.value = _snapshot.value.copy(
                needsInstallPermission = !canInstall,
                pendingInstallAfterPermissionGrant = if (shouldContinue) false else _snapshot.value.pendingInstallAfterPermissionGrant,
                isLocked = isLocked
            )
            return shouldContinue
        }

        override suspend fun snoozeCurrentUpdate() {
            snoozeCalls++
        }

        override suspend fun skipCurrentUpdate() {
            skipCalls++
        }

        override suspend fun setAutoCheckUpdates(enabled: Boolean) {
            autoCheckUpdatesChanges += enabled
            _snapshot.value = _snapshot.value.copy(autoCheckUpdates = enabled)
        }
    }

    private class MinimalSleepEngineGateway : SleepEngineGateway {
        private val settings = SleepSettings()
        private val _runtime = MutableStateFlow(
            LockRuntimeSnapshot(
                guardState = SleepGuardState.Paused(settings),
                settings = settings,
                accessibilityServiceConnected = true,
                lastUpdatedEpochMs = 0L
            )
        )
        override val runtimeSnapshot: StateFlow<LockRuntimeSnapshot> = _runtime.asStateFlow()
        override val settingsFlow: Flow<SleepSettings> = MutableStateFlow(settings)
        override val isMelodyPreviewPlaying: StateFlow<Boolean> = MutableStateFlow(false)

        override fun currentPermissionSnapshot(): PermissionSnapshot = PermissionSnapshot(
            accessibilityGranted = true,
            overlayGranted = true,
            notificationGranted = true,
            exactAlarmGranted = true,
            batteryOptimizationIgnored = true
        )

        override suspend fun saveSettings(settings: SleepSettings): LockRuntimeSnapshot = _runtime.value
        override suspend fun startTestLock(durationSeconds: Int): Boolean = true
        override suspend fun evaluateNow(triggerSource: TriggerSource): LockRuntimeSnapshot = _runtime.value
        override fun consumeTestCompletedEvent(eventId: Long) = Unit
        override fun startMelodyPreview(volumePercent: Int): Boolean = true
        override fun stopMelodyPreview() = Unit
    }
}
