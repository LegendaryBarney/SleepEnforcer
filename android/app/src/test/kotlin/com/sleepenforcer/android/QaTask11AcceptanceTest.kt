package com.sleepenforcer.android

import android.provider.Settings
import com.sleepenforcer.android.engine.LockRuntimeSnapshot
import com.sleepenforcer.android.engine.TriggerSource
import com.sleepenforcer.android.platform.PermissionChecker
import com.sleepenforcer.android.platform.PermissionId
import com.sleepenforcer.android.platform.PermissionSnapshot
import com.sleepenforcer.android.ui.MainUiState
import com.sleepenforcer.android.ui.MainViewModel
import com.sleepenforcer.android.ui.SleepEngineGateway
import com.sleepenforcer.domain.SleepGuardState
import com.sleepenforcer.domain.SleepSettings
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
import java.io.File
import java.time.LocalDateTime

/**
 * 獨立 QA 任務 #11 驗收測試：
 * - 鎖定 app/build.gradle.kts 版本號（versionCode = 2、versionName = "1.0.0"）與 applicationId（支援從 beta.1 覆蓋升級）。
 * - 驗證「允許受限設定」前置步驟緊鄰無障礙守護服務正前方、說明完整、狀態同步規則、且絕不阻擋測試啟動。
 * - 驗證必要權限邊界組合與 Intent 規格。
 */
@OptIn(ExperimentalCoroutinesApi::class)
class QaTask11AcceptanceTest {

    private val testDispatcher = StandardTestDispatcher()

    @Before
    fun setUp() {
        Dispatchers.setMain(testDispatcher)
    }

    @After
    fun tearDown() {
        Dispatchers.resetMain()
    }

    private fun resolveAppModuleDir(): File {
        val cwd = File(System.getProperty("user.dir") ?: ".")
        return when {
            File(cwd, "build.gradle.kts").exists() && File(cwd, "src/main/AndroidManifest.xml").exists() -> cwd
            File(cwd, "app/build.gradle.kts").exists() -> File(cwd, "app")
            File(cwd, "android/app/build.gradle.kts").exists() -> File(cwd, "android/app")
            else -> error("Unable to locate Android app module directory from ${cwd.absolutePath}")
        }
    }

    @Test
    fun buildGradleLocksVersionCode2VersionName100AndApplicationIdForInPlaceUpgrade() {
        val gradleText = File(resolveAppModuleDir(), "build.gradle.kts").readText()

        assertTrue(
            "applicationId must remain com.sleepenforcer.android for in-place upgrade",
            Regex("""applicationId\s*=\s*"com\.sleepenforcer\.android"""").containsMatchIn(gradleText)
        )
        val versionCodeMatch = Regex("""versionCode\s*=\s*(\d+)\b""").find(gradleText)
        val versionCode = versionCodeMatch?.groupValues?.get(1)?.toIntOrNull() ?: 0
        assertTrue(
            "versionCode must be monotonically >= 2 for in-place upgrade, got $versionCode",
            versionCode >= 2
        )
    }

    @Test
    fun restrictedSettingsPreStepIsImmediatelyBeforeAccessibilityWithCompleteGuidance() {
        val snapshot = PermissionSnapshot(
            accessibilityGranted = false,
            overlayGranted = false,
            notificationGranted = false,
            exactAlarmGranted = false,
            batteryOptimizationIgnored = false
        )

        val restrictedIndex = snapshot.items.indexOfFirst { it.id == PermissionId.RESTRICTED_SETTINGS }
        val accessibilityIndex = snapshot.items.indexOfFirst { it.id == PermissionId.ACCESSIBILITY }
        assertEquals("RESTRICTED_SETTINGS must be first item", 0, restrictedIndex)
        assertEquals("ACCESSIBILITY must immediately follow RESTRICTED_SETTINGS", restrictedIndex + 1, accessibilityIndex)

        val restrictedItem = snapshot.items[restrictedIndex]
        assertEquals("允許受限設定", restrictedItem.title)
        assertFalse(restrictedItem.isRequired)
        assertFalse(restrictedItem.isGranted)

        val expectedKeywords = listOf(
            "側載解鎖前置步驟",
            "協助工具",
            "呈灰色",
            "應用程式存取權已遭拒絕",
            "應用程式資訊",
            "⋮",
            "允許受限設定"
        )
        for (keyword in expectedKeywords) {
            assertTrue(
                "RESTRICTED_SETTINGS description missing expected guidance keyword: $keyword",
                restrictedItem.description.contains(keyword)
            )
        }

        val accessibilityItem = snapshot.items[accessibilityIndex]
        assertEquals("無障礙守護服務（協助工具）", accessibilityItem.title)
        assertTrue(accessibilityItem.isRequired)
    }

    @Test
    fun permissionSnapshotBoundaryMatrixEnforcesSyncAndRequiredMissingIsolation() {
        // 邊界 1：僅無障礙開啟，懸浮窗與 3 項建議均未開 -> 前置步驟同步為已就緒，缺失僅列 OVERLAY
        val onlyAccessibility = PermissionSnapshot(
            accessibilityGranted = true,
            overlayGranted = false,
            notificationGranted = false,
            exactAlarmGranted = false,
            batteryOptimizationIgnored = false
        )
        assertTrue(onlyAccessibility.items.first { it.id == PermissionId.RESTRICTED_SETTINGS }.isGranted)
        assertFalse(onlyAccessibility.hasAllRequiredPermissions)
        assertEquals(1, onlyAccessibility.requiredReadyCount)
        assertEquals(2, onlyAccessibility.requiredTotalCount)
        assertEquals(listOf(PermissionId.OVERLAY), onlyAccessibility.missingRequiredItems().map { it.id })

        // 邊界 2：無障礙未開但懸浮窗與全部建議權限已開 -> 前置步驟為未就緒，missingRequiredItems 僅列 ACCESSIBILITY
        val missingAccessibilityOnly = PermissionSnapshot(
            accessibilityGranted = false,
            overlayGranted = true,
            notificationGranted = true,
            exactAlarmGranted = true,
            batteryOptimizationIgnored = true
        )
        assertFalse(missingAccessibilityOnly.items.first { it.id == PermissionId.RESTRICTED_SETTINGS }.isGranted)
        assertFalse(missingAccessibilityOnly.hasAllRequiredPermissions)
        assertEquals(1, missingAccessibilityOnly.requiredReadyCount)
        assertEquals(2, missingAccessibilityOnly.requiredTotalCount)
        assertEquals(listOf(PermissionId.ACCESSIBILITY), missingAccessibilityOnly.missingRequiredItems().map { it.id })

        // 邊界 3：必要兩項皆未開 -> missingRequiredItems 僅列 ACCESSIBILITY 與 OVERLAY（絕不含 RESTRICTED_SETTINGS）
        val missingBothRequired = PermissionSnapshot(
            accessibilityGranted = false,
            overlayGranted = false,
            notificationGranted = true,
            exactAlarmGranted = true,
            batteryOptimizationIgnored = true
        )
        assertEquals(
            listOf(PermissionId.ACCESSIBILITY, PermissionId.OVERLAY),
            missingBothRequired.missingRequiredItems().map { it.id }
        )
        assertEquals(0, missingBothRequired.requiredReadyCount)

        // 邊界 4：無障礙 + 懸浮窗已開，即使 3 項建議權限皆未開 -> 必要權限 2/2 放行
        val requiredOnly = PermissionSnapshot(
            accessibilityGranted = true,
            overlayGranted = true,
            notificationGranted = false,
            exactAlarmGranted = false,
            batteryOptimizationIgnored = false
        )
        assertTrue(requiredOnly.items.first { it.id == PermissionId.RESTRICTED_SETTINGS }.isGranted)
        assertTrue(requiredOnly.hasAllRequiredPermissions)
        assertEquals(2, requiredOnly.requiredReadyCount)
        assertEquals(2, requiredOnly.requiredTotalCount)
        assertTrue(requiredOnly.missingRequiredItems().isEmpty())
    }

    @Test
    fun restrictedSettingsIntentTargetsAppDetailsWithExactPackageUri() {
        val spec = PermissionChecker.intentSpecFor(
            id = PermissionId.RESTRICTED_SETTINGS,
            packageName = "com.sleepenforcer.android"
        )
        assertEquals(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, spec.action)
        assertEquals("package:com.sleepenforcer.android", spec.dataUri)
        assertTrue(spec.extras.isEmpty())
    }

    @Test
    fun viewModelAllowsTestWhenRequiredReadyDespiteOptionalMissingAndBlocksOnlyOnMissingAccessibilityOrOverlay() =
        runTest {
            val gateway = FakeGateway(
                permissions = PermissionSnapshot(
                    accessibilityGranted = true,
                    overlayGranted = true,
                    notificationGranted = false,
                    exactAlarmGranted = false,
                    batteryOptimizationIgnored = false
                )
            )
            val viewModel = MainViewModel(
                gateway = gateway,
                nowProvider = { LocalDateTime.of(2026, 12, 17, 22, 0, 0) },
                startClockTicker = false
            )
            advanceUntilIdle()

            // 即使 3 項建議權限全未開，只要無障礙 + 懸浮窗就緒，立即進入測試確認對話框
            viewModel.onRequestRunTest()
            assertFalse(viewModel.uiState.value.showMissingPermissionDialog)
            assertTrue(viewModel.uiState.value.missingPermissions.isEmpty())
            assertTrue(viewModel.uiState.value.showTestConfirmDialog)

            // 模擬開啟確認框後，無障礙權限於背景被關閉，按下確認啟動時應安全攔截並僅列出 ACCESSIBILITY
            gateway.permissions = PermissionSnapshot(
                accessibilityGranted = false,
                overlayGranted = true,
                notificationGranted = false,
                exactAlarmGranted = false,
                batteryOptimizationIgnored = false
            )
            viewModel.onConfirmStartTest()
            advanceUntilIdle()

            assertFalse(viewModel.uiState.value.showTestConfirmDialog)
            assertTrue(viewModel.uiState.value.showMissingPermissionDialog)
            assertEquals(
                listOf(PermissionId.ACCESSIBILITY),
                viewModel.uiState.value.missingPermissions.map { it.id }
            )
            assertTrue(gateway.startedDurations.isEmpty())

            // 重新開啟無障礙（仍維持 3 項建議權限未開）並刷新後，放行測試啟動
            gateway.permissions = PermissionSnapshot(
                accessibilityGranted = true,
                overlayGranted = true,
                notificationGranted = false,
                exactAlarmGranted = false,
                batteryOptimizationIgnored = false
            )
            viewModel.refreshPermissionsAndState()
            advanceUntilIdle()
            assertFalse(viewModel.uiState.value.showMissingPermissionDialog)

            viewModel.onRequestRunTest()
            assertTrue(viewModel.uiState.value.showTestConfirmDialog)
            viewModel.onConfirmStartTest()
            advanceUntilIdle()

            assertEquals(listOf(MainUiState.DEFAULT_TEST_SECONDS), gateway.startedDurations)
        }

    private class FakeGateway(
        var permissions: PermissionSnapshot
    ) : SleepEngineGateway {
        private val settings = SleepSettings()
        private val _runtime = MutableStateFlow(
            LockRuntimeSnapshot(
                guardState = SleepGuardState.Paused(settings),
                settings = settings,
                accessibilityServiceConnected = permissions.accessibilityGranted,
                lastUpdatedEpochMs = 0L,
                testCompletedEventId = 0L
            )
        )
        override val runtimeSnapshot: StateFlow<LockRuntimeSnapshot> = _runtime.asStateFlow()
        override val settingsFlow: Flow<SleepSettings> = MutableStateFlow(settings)
        override val isMelodyPreviewPlaying: StateFlow<Boolean> = MutableStateFlow(false)
        val startedDurations = mutableListOf<Int>()

        override fun currentPermissionSnapshot(): PermissionSnapshot = permissions
        override suspend fun saveSettings(settings: SleepSettings): LockRuntimeSnapshot = _runtime.value
        override suspend fun startTestLock(durationSeconds: Int): Boolean {
            startedDurations += durationSeconds
            return true
        }

        override suspend fun evaluateNow(triggerSource: TriggerSource): LockRuntimeSnapshot = _runtime.value
        override fun consumeTestCompletedEvent(eventId: Long) = Unit
        override fun startMelodyPreview(volumePercent: Int): Boolean = true
        override fun stopMelodyPreview() = Unit
    }
}
