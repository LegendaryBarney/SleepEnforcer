package com.sleepenforcer.android

import android.app.NotificationManager
import android.content.Context
import android.content.ContextWrapper
import android.content.pm.PackageManager
import android.content.res.Resources
import com.sleepenforcer.android.data.SettingsRepository
import com.sleepenforcer.android.platform.NotificationHelper
import com.sleepenforcer.android.platform.PermissionChecker
import com.sleepenforcer.android.work.CoarseLocationBackend
import com.sleepenforcer.android.work.StepSensorBackend
import com.sleepenforcer.android.work.WorkGuardCoordinator
import com.sleepenforcer.android.work.WorkGuardSensors
import com.sleepenforcer.domain.work.DailyHealthStats
import com.sleepenforcer.domain.work.WorkGuardSettings
import com.sleepenforcer.domain.work.WorkGuardState
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.cancel
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.time.LocalDate
import java.time.LocalDateTime
import java.time.ZoneOffset
import java.util.concurrent.atomic.AtomicReference

@OptIn(ExperimentalCoroutinesApi::class)
class WorkGuardCoordinatorHealthStatsTest {

    @Test(timeout = 15_000)
    fun autoDetectIgnoresAllDayFlagAndWorkWindowAndStopsSensorsOnScreenOff() = runTest {
        val schedulerScope = TestScope(StandardTestDispatcher())
        // 週六凌晨 02:00（傳統工作時段之外）
        val nowRef = AtomicReference(LocalDateTime.of(2026, 12, 26, 2, 0, 0))
        val fakeStep = CountingStepBackend()
        val harness = createCoordinator(schedulerScope, nowRef, fakeStep)
        try {
            harness.repo.saveWorkGuardSettings(
                WorkGuardSettings(
                    enabled = false,
                    allDayEyeCare = true,
                    workDays = emptySet()
                )
            )
            harness.coordinator.initialize()
            schedulerScope.testScheduler.runCurrent()
            assertEquals(WorkGuardState.Disabled, harness.coordinator.snapshot.value.state)
            assertEquals(0, fakeStep.startCalls)

            // 開啟總開關後，即使週六凌晨 02:00 且 workDays 為空，仍自動進入 Working 並啟動感測器
            harness.coordinator.saveSettings(
                WorkGuardSettings(
                    enabled = true,
                    allDayEyeCare = false,
                    workDays = emptySet(),
                    eyeIntervalMinutes = 10,
                    eyeDurationSeconds = 15,
                    sedentaryMultiplier = 2,
                    sedentaryBreakMinutes = 1,
                    stepDetectionEnabled = true,
                    locationMoveEnabled = false
                )
            )
            schedulerScope.testScheduler.runCurrent()
            assertEquals(WorkGuardState.Working, harness.coordinator.snapshot.value.state)
            assertEquals(1, fakeStep.startCalls)

            // 關屏立即停止感測器
            harness.coordinator.onScreenStateChanged(isInteractive = false, isKeyguardLocked = false)
            schedulerScope.testScheduler.runCurrent()
            assertEquals(1, fakeStep.stopCalls)
        } finally {
            harness.coordinator.onNightLockStateChanged(true)
            schedulerScope.cancel()
        }
    }

    @Test(timeout = 15_000)
    fun naturalCompletionAndSkipPersistSingleEdgeHealthEventsAndRollOverAtMidnight() = runTest {
        val schedulerScope = TestScope(StandardTestDispatcher())
        val nowRef = AtomicReference(LocalDateTime.of(2026, 12, 24, 14, 0, 0))
        val fakeStep = CountingStepBackend()
        val harness = createCoordinator(schedulerScope, nowRef, fakeStep)
        try {
            harness.repo.saveWorkGuardSettings(
                WorkGuardSettings(
                    enabled = true,
                    eyeIntervalMinutes = 10,
                    eyeDurationSeconds = 15,
                    sedentaryMultiplier = 3,
                    sedentaryBreakMinutes = 1
                )
            )
            harness.coordinator.initialize()
            schedulerScope.testScheduler.runCurrent()

            val day1 = LocalDate.of(2026, 12, 24)
            assertEquals(DailyHealthStats.initialFor(day1), harness.coordinator.healthStats.value)

            // 1. 護眼微休息自然倒數歸零 -> +1/+1/+10 (70%)，再過 5 秒不可重複加血
            advanceBy(schedulerScope, nowRef, 10 * 60L)
            assertEquals(WorkGuardState.EyeCareBanner, harness.coordinator.snapshot.value.state)
            assertEquals(60, harness.coordinator.healthStats.value.eyeHp)

            advanceBy(schedulerScope, nowRef, 15L)
            assertEquals(WorkGuardState.Working, harness.coordinator.snapshot.value.state)
            assertEquals(DailyHealthStats("2026-12-24", 1, 1, 70, 0, 0, 60), harness.coordinator.healthStats.value)
            assertEquals(DailyHealthStats("2026-12-24", 1, 1, 70, 0, 0, 60), harness.repo.getHealthStats(day1))

            advanceBy(schedulerScope, nowRef, 5L)
            assertEquals(70, harness.coordinator.healthStats.value.eyeHp)

            // 2. 第二輪護眼微休息按 × 略過 -> +1/+0/-15 (55%)
            advanceBy(schedulerScope, nowRef, 10 * 60L - 5L)
            assertEquals(WorkGuardState.EyeCareBanner, harness.coordinator.snapshot.value.state)
            harness.coordinator.dismissCurrentBanner()
            schedulerScope.testScheduler.runCurrent()
            assertEquals(DailyHealthStats("2026-12-24", 2, 1, 55, 0, 0, 60), harness.coordinator.healthStats.value)
            assertEquals(DailyHealthStats("2026-12-24", 2, 1, 55, 0, 0, 60), harness.repo.getHealthStats(day1))

            // 3. 預告 30 秒按 × 收起 -> 零扣血不計次，且不跳過久坐大休息
            advanceBy(schedulerScope, nowRef, 10 * 60L - 20L)
            assertEquals(WorkGuardState.PreBreakWarning, harness.coordinator.snapshot.value.state)
            harness.coordinator.dismissCurrentBanner()
            schedulerScope.testScheduler.runCurrent()
            assertEquals(DailyHealthStats("2026-12-24", 2, 1, 55, 0, 0, 60), harness.coordinator.healthStats.value)

            // 4. 久坐大休息自然完成 -> +1/+1/+15 (75%)
            advanceBy(schedulerScope, nowRef, 20L)
            assertEquals(WorkGuardState.SedentaryBreakLock, harness.coordinator.snapshot.value.state)
            advanceBy(schedulerScope, nowRef, 60L)
            assertEquals(WorkGuardState.Working, harness.coordinator.snapshot.value.state)
            assertEquals(DailyHealthStats("2026-12-24", 2, 1, 55, 1, 1, 75), harness.coordinator.healthStats.value)
            assertEquals(DailyHealthStats("2026-12-24", 2, 1, 55, 1, 1, 75), harness.repo.getHealthStats(day1))

            // 5. 第二大循環（含兩次 15 秒護眼自然完成 +10/+10 -> 75%）後進入久坐大休息並長按 3 秒緊急解鎖 (-20 -> 55%)
            advanceBy(schedulerScope, nowRef, 30 * 60L + 30L)
            assertEquals(WorkGuardState.SedentaryBreakLock, harness.coordinator.snapshot.value.state)
            harness.coordinator.completeEmergencyUnlock()
            schedulerScope.testScheduler.runCurrent()
            assertEquals(DailyHealthStats("2026-12-24", 4, 3, 75, 2, 1, 55), harness.coordinator.healthStats.value)
            assertEquals(DailyHealthStats("2026-12-24", 4, 3, 75, 2, 1, 55), harness.repo.getHealthStats(day1))

            // 6. 跨日 00:00 自動歸零
            val day2 = LocalDate.of(2026, 12, 25)
            nowRef.set(LocalDateTime.of(2026, 12, 25, 0, 0, 1))
            schedulerScope.advanceTimeBy(1_000L)
            schedulerScope.testScheduler.runCurrent()
            assertEquals(DailyHealthStats.initialFor(day2), harness.coordinator.healthStats.value)
            assertEquals(DailyHealthStats.initialFor(day2), harness.repo.getHealthStats(day2))
        } finally {
            harness.coordinator.onNightLockStateChanged(true)
            schedulerScope.cancel()
        }
    }

    @Test(timeout = 15_000)
    fun previewTestAndNightLockPreemptionNeverAffectHealthStats() = runTest {
        val schedulerScope = TestScope(StandardTestDispatcher())
        val nowRef = AtomicReference(LocalDateTime.of(2026, 12, 24, 15, 0, 0))
        val harness = createCoordinator(schedulerScope, nowRef, CountingStepBackend())
        val today = LocalDate.of(2026, 12, 24)
        val initial = DailyHealthStats.initialFor(today)
        try {
            harness.repo.saveWorkGuardSettings(
                WorkGuardSettings(
                    enabled = true,
                    eyeIntervalMinutes = 10,
                    eyeDurationSeconds = 15,
                    sedentaryMultiplier = 2,
                    sedentaryBreakMinutes = 1
                )
            )
            harness.coordinator.initialize()
            schedulerScope.testScheduler.runCurrent()

            // 預覽護眼條：按 × 與自然結束皆零影響
            assertTrue(harness.coordinator.startEyeCarePreview(10))
            harness.coordinator.dismissCurrentBanner()
            schedulerScope.testScheduler.runCurrent()
            assertTrue(harness.coordinator.startEyeCarePreview(5))
            advanceBy(schedulerScope, nowRef, 5L)
            assertEquals(initial, harness.coordinator.healthStats.value)

            // 測試久坐霸屏：緊急解鎖與自然結束皆零影響
            assertTrue(harness.coordinator.startSedentaryBreakTest(10))
            harness.coordinator.completeEmergencyUnlock()
            schedulerScope.testScheduler.runCurrent()
            assertTrue(harness.coordinator.startSedentaryBreakTest(5))
            advanceBy(schedulerScope, nowRef, 5L)
            assertEquals(initial, harness.coordinator.healthStats.value)

            // 進入真實護眼後被夜間睡眠鎖搶佔 -> 零扣血、不計次
            advanceBy(schedulerScope, nowRef, 10 * 60L)
            assertEquals(WorkGuardState.EyeCareBanner, harness.coordinator.snapshot.value.state)
            harness.coordinator.onNightLockStateChanged(true)
            schedulerScope.testScheduler.runCurrent()
            assertEquals(WorkGuardState.YieldedToNightLock, harness.coordinator.snapshot.value.state)
            assertFalse(harness.coordinator.startEyeCarePreview(10))
            assertEquals(initial, harness.coordinator.healthStats.value)
            assertEquals(initial, harness.repo.getHealthStats(today))
        } finally {
            harness.coordinator.onNightLockStateChanged(true)
            schedulerScope.cancel()
        }
    }

    private fun advanceBy(
        scope: TestScope,
        nowRef: AtomicReference<LocalDateTime>,
        seconds: Long
    ) {
        repeat(seconds.toInt()) {
            nowRef.updateAndGet { it.plusSeconds(1) }
            scope.advanceTimeBy(1_000L)
            scope.testScheduler.runCurrent()
        }
    }

    private data class Harness(
        val repo: SettingsRepository,
        val coordinator: WorkGuardCoordinator
    )

    private fun createCoordinator(
        scope: TestScope,
        nowRef: AtomicReference<LocalDateTime>,
        stepBackend: StepSensorBackend
    ): Harness {
        val resourcesStub = allocateStub(Resources::class.java)
        val stubContext = object : ContextWrapper(null) {
            override fun getApplicationContext(): Context = this
            override fun getResources(): Resources = resourcesStub
            override fun getPackageName(): String = "com.sleepenforcer.android"
            override fun checkPermission(permission: String, pid: Int, uid: Int): Int =
                PackageManager.PERMISSION_DENIED
        }
        val repo = SettingsRepository(InMemoryPreferencesDataStore())
        val sensors = WorkGuardSensors(
            stepBackend = stepBackend,
            locationBackend = object : CoarseLocationBackend {
                override fun start(onCoarseLocation: (Double, Double) -> Unit): Boolean = true
                override fun stop() = Unit
            },
            activityPermissionProvider = { true },
            coarseLocationPermissionProvider = { false },
            nowMsProvider = { nowRef.get().toInstant(ZoneOffset.UTC).toEpochMilli() },
            onActiveMoveDetected = {}
        )
        val notificationHelper = allocateStub(NotificationHelper::class.java).also { helper ->
            NotificationHelper::class.java.getDeclaredField("appContext").apply {
                isAccessible = true
                set(helper, stubContext)
            }
            NotificationHelper::class.java.getDeclaredField("notificationManager").apply {
                isAccessible = true
                set(helper, allocateStub(NotificationManager::class.java))
            }
        }
        val coordinator = WorkGuardCoordinator(
            context = stubContext,
            settingsStore = repo,
            notificationHelper = notificationHelper,
            permissionChecker = PermissionChecker(stubContext),
            sensorsOverride = sensors,
            scope = scope,
            localNowProvider = { nowRef.get() },
            nowInstantProvider = { nowRef.get().toInstant(ZoneOffset.UTC) },
            overlayLauncher = { true },
            healthStatsStore = repo
        )
        return Harness(repo, coordinator)
    }

    @Suppress("UNCHECKED_CAST")
    private fun <T> allocateStub(clazz: Class<T>): T {
        val unsafeClass = Class.forName("sun.misc.Unsafe")
        val field = unsafeClass.getDeclaredField("theUnsafe").apply { isAccessible = true }
        val unsafe = field.get(null)
        val allocate = unsafeClass.getMethod("allocateInstance", Class::class.java)
        return allocate.invoke(unsafe, clazz) as T
    }

    private class CountingStepBackend : StepSensorBackend {
        var startCalls = 0
        var stopCalls = 0
        override fun isHardwareAvailable(): Boolean = true
        override fun start(onCumulativeSteps: (Long) -> Unit): Boolean {
            startCalls++
            return true
        }
        override fun stop() {
            stopCalls++
        }
    }
}
