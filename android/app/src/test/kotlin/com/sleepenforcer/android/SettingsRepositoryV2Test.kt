package com.sleepenforcer.android

import androidx.datastore.core.DataStore
import androidx.datastore.preferences.core.PreferenceDataStoreFactory
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.edit
import com.sleepenforcer.android.data.SettingsRepository
import com.sleepenforcer.domain.ReminderMode
import com.sleepenforcer.domain.SleepSettings
import com.sleepenforcer.domain.sync.DayOfWeekMask
import com.sleepenforcer.domain.sync.NightSchedulePayload
import com.sleepenforcer.domain.sync.SyncFlags
import com.sleepenforcer.domain.sync.SyncLocalSettings
import com.sleepenforcer.domain.sync.SyncProtocol
import com.sleepenforcer.domain.update.UpdateSettings
import com.sleepenforcer.domain.work.DailyHealthStats
import com.sleepenforcer.domain.work.HealthRewardEvent
import com.sleepenforcer.domain.work.WorkGuardSettings
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File
import java.io.IOException
import java.time.DayOfWeek
import java.time.LocalDate

class SettingsRepositoryV2Test {

    @get:Rule
    val tempFolder = TemporaryFolder()

    @Test
    fun legacyV120PhysicalDataStoreUpgradesLosslesslyWithWorkAndSyncDefaults() = runTest {
        val dir = tempFolder.newFolder("legacy-v120")
        val dataStore = PreferenceDataStoreFactory.create(
            scope = backgroundScope,
            produceFile = { File(dir, "sleep_enforcer_settings.preferences_pb") }
        )
        val repo = SettingsRepository(dataStore)

        // 完整模擬 v1.2.0 既有 20 個偏好鍵（不含任何 work_* 或 sync_* 鍵）
        dataStore.edit { prefs ->
            prefs[SettingsRepository.KEY_SCHEDULE_ENABLED] = true
            prefs[SettingsRepository.KEY_START_HOUR] = 1
            prefs[SettingsRepository.KEY_START_MINUTE] = 15
            prefs[SettingsRepository.KEY_DURATION_MINUTES] = 75
            prefs[SettingsRepository.KEY_ENABLED_DAYS_CSV] = "MONDAY,WEDNESDAY,FRIDAY"
            prefs[SettingsRepository.KEY_PRE_WARNING_MINUTES] = 10
            prefs[SettingsRepository.KEY_REMINDER_MESSAGE] = "準備休息了"
            prefs[SettingsRepository.KEY_REMINDER_MODE] = ReminderMode.AudioAndNotification.name
            prefs[SettingsRepository.KEY_MUSIC_VOLUME_PERCENT] = 80
            prefs[SettingsRepository.KEY_AUTO_MUTE_ON_LOCK] = false

            prefs[SettingsRepository.KEY_MUTE_BY_APP] = true
            prefs[SettingsRepository.KEY_MUTE_PRIOR_MUSIC_VOLUME] = 7
            prefs[SettingsRepository.KEY_MUTE_PRIOR_MUSIC_MUTED] = false
            prefs[SettingsRepository.KEY_MUTE_LOCK_END_EPOCH_MS] = 1_766_323_200_000L
            prefs[SettingsRepository.KEY_MUTE_IS_TEST_MODE] = false

            prefs[SettingsRepository.KEY_UPDATE_AUTO_CHECK_ENABLED] = false
            prefs[SettingsRepository.KEY_UPDATE_LAST_CHECK_EPOCH_MS] = 1_766_320_000_000L
            prefs[SettingsRepository.KEY_UPDATE_SKIPPED_VERSION] = "1.2.5"
            prefs[SettingsRepository.KEY_UPDATE_SNOOZED_VERSION] = "1.2.6"
            prefs[SettingsRepository.KEY_UPDATE_SNOOZED_UNTIL_EPOCH_MS] = 1_766_400_000_000L
        }

        // 既有設定 100% 無損保留
        val sleep = repo.getCurrentSettings()
        assertEquals(1, sleep.startHour)
        assertEquals(15, sleep.startMinute)
        assertEquals(75, sleep.durationMinutes)
        assertEquals(setOf(DayOfWeek.MONDAY, DayOfWeek.WEDNESDAY, DayOfWeek.FRIDAY), sleep.enabledDays)
        assertEquals(10, sleep.preWarningMinutes)
        assertEquals("準備休息了", sleep.reminderMessage)
        assertEquals(ReminderMode.AudioAndNotification, sleep.reminderMode)
        assertEquals(80, sleep.musicVolumePercent)
        assertFalse(sleep.autoMuteOnLock)

        val mute = repo.load()
        assertEquals(7, mute?.priorMusicVolume)
        assertEquals(1_766_323_200_000L, mute?.lockEndEpochMs)

        val update = repo.getUpdateSettings()
        assertFalse(update.autoCheckUpdates)
        assertEquals("1.2.5", update.skippedUpdateVersion)
        assertEquals("1.2.6", update.snoozedUpdateVersion)

        // 新版 WorkGuard 與 Sync 套用安全預設值（定位預設關閉、4 個同步開關預設全開）
        val work = repo.getWorkGuardSettings()
        assertEquals(WorkGuardSettings(), work)
        assertFalse(work.enabled)
        assertFalse(work.locationMoveEnabled)
        assertTrue(work.stepDetectionEnabled)
        assertEquals(30, work.stepThreshold)
        assertEquals(SleepSettings.WEEKDAYS, work.workDays)

        val sync = repo.getSyncSettings()
        assertEquals(SyncLocalSettings(), sync)
        assertFalse(sync.paired)
        assertEquals(SyncFlags(true, true, true, true), sync.flags)
        assertEquals(SyncProtocol.DEFAULT_TCP_PORT, sync.peerLastPort)
        assertNull(sync.deferredNightSchedule)
    }

    @Test
    fun workDaysCsvDistinguishesMissingKeyFromExplicitEmptyString() = runTest {
        val dataStore = InMemoryPreferencesDataStore()
        val repo = SettingsRepository(dataStore)

        // 鍵不存在 -> 預設週一至週五
        assertEquals(SleepSettings.WEEKDAYS, repo.getWorkGuardSettings().workDays)

        // 明確存入空集合 -> 讀回必為空集合（不可被自動填滿）
        repo.saveWorkGuardSettings(WorkGuardSettings(enabled = true, workDays = emptySet()))
        assertTrue(repo.getWorkGuardSettings().workDays.isEmpty())

        // 損壞字串含無效星期仍能解析有效項目
        dataStore.edit { prefs ->
            prefs[SettingsRepository.KEY_WORK_ENABLED_DAYS_CSV] = "TUESDAY,NOT_A_DAY,SATURDAY"
        }
        assertEquals(setOf(DayOfWeek.TUESDAY, DayOfWeek.SATURDAY), repo.getWorkGuardSettings().workDays)
    }

    @Test
    fun workAndSyncSettingsRoundTripAndSanitizeCorruptedValues() = runTest {
        val dataStore = InMemoryPreferencesDataStore()
        val repo = SettingsRepository(dataStore)

        val customWork = WorkGuardSettings(
            enabled = true,
            allDayEyeCare = true,
            workStartHour = 8,
            workStartMinute = 30,
            workEndHour = 19,
            workEndMinute = 0,
            workDays = setOf(DayOfWeek.MONDAY, DayOfWeek.TUESDAY, DayOfWeek.THURSDAY),
            eyeIntervalMinutes = 20,
            eyeDurationSeconds = 60,
            sedentaryMultiplier = 3,
            sedentaryBreakMinutes = 10,
            stepDetectionEnabled = false,
            stepThreshold = 50,
            locationMoveEnabled = true
        )
        repo.saveWorkGuardSettings(customWork)
        assertEquals(customWork, repo.getWorkGuardSettings())

        // 越界值自動淨化
        dataStore.edit { prefs ->
            prefs[SettingsRepository.KEY_WORK_START_HOUR] = 99
            prefs[SettingsRepository.KEY_WORK_EYE_INTERVAL_MINUTES] = 1
            prefs[SettingsRepository.KEY_WORK_EYE_DURATION_SECONDS] = 999
            prefs[SettingsRepository.KEY_WORK_SEDENTARY_MULTIPLIER] = 20
            prefs[SettingsRepository.KEY_WORK_SEDENTARY_BREAK_MINUTES] = 0
            prefs[SettingsRepository.KEY_WORK_STEP_THRESHOLD] = 5
        }
        val sanitizedWork = repo.getWorkGuardSettings()
        assertEquals(WorkGuardSettings.DEFAULT_WORK_START_HOUR, sanitizedWork.workStartHour)
        assertEquals(WorkGuardSettings.MIN_EYE_INTERVAL_MINUTES, sanitizedWork.eyeIntervalMinutes)
        assertEquals(WorkGuardSettings.MAX_EYE_DURATION_SECONDS, sanitizedWork.eyeDurationSeconds)
        assertEquals(WorkGuardSettings.MAX_SEDENTARY_MULTIPLIER, sanitizedWork.sedentaryMultiplier)
        assertEquals(WorkGuardSettings.MIN_SEDENTARY_BREAK_MINUTES, sanitizedWork.sedentaryBreakMinutes)
        assertEquals(WorkGuardSettings.MIN_STEP_THRESHOLD, sanitizedWork.stepThreshold)

        // Sync 設定與 deferredNightSchedule 完整往返
        val deferred = NightSchedulePayload(
            updatedAtMs = 1_766_323_500_000L,
            sourceDeviceId = "win-host-01",
            scheduleEnabled = false,
            startHour = 2,
            startMinute = 0,
            durationMinutes = 30,
            enabledDaysMask = DayOfWeekMask.EVERY_DAY,
            preWarningMinutes = 5,
            reminderMessage = "延後套用排程"
        )
        val syncToSave = SyncLocalSettings(
            deviceId = "a1b2c3d4e5f60708",
            deviceName = "Galaxy S24",
            paired = true,
            peerDeviceId = "1a2b3c4d5e6f7890",
            peerDeviceName = "BARNEY-PC",
            peerLastIp = "192.168.1.10",
            peerLastPort = 47821,
            flags = SyncFlags(night = true, audio = false, work = true, activity = false),
            nightUpdatedAtMs = 100L,
            nightSourceDeviceId = "a1b2c3d4e5f60708",
            audioUpdatedAtMs = 200L,
            audioSourceDeviceId = "1a2b3c4d5e6f7890",
            workUpdatedAtMs = 300L,
            workSourceDeviceId = "a1b2c3d4e5f60708",
            lastSyncEpochMs = 400L,
            alignedLockEndEpochMs = 1_766_326_800_000L,
            deferredNightSchedule = deferred
        )
        repo.saveSyncSettings(syncToSave)
        repo.saveWrappedMasterKey("iv1234:cipher5678")

        assertEquals(syncToSave, repo.getSyncSettings())
        assertEquals("iv1234:cipher5678", repo.loadWrappedMasterKey())

        // 毀損的 deferred JSON 與非法埠號／過長名稱應安全降級
        dataStore.edit { prefs ->
            prefs[SettingsRepository.KEY_SYNC_DEFERRED_NIGHT_JSON] = "{not-valid-json"
            prefs[SettingsRepository.KEY_SYNC_PEER_LAST_PORT] = 80
            prefs[SettingsRepository.KEY_SYNC_DEVICE_NAME] = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789"
            prefs[SettingsRepository.KEY_SYNC_NIGHT_UPDATED_MS] = -10L
        }
        val repaired = repo.getSyncSettings()
        assertNull(repaired.deferredNightSchedule)
        assertEquals(SyncProtocol.DEFAULT_TCP_PORT, repaired.peerLastPort)
        assertEquals(SettingsRepository.MAX_DEVICE_NAME_LENGTH, repaired.deviceName.length)
        assertEquals(0L, repaired.nightUpdatedAtMs)
    }

    @Test
    fun ensureDeviceIdentityIsIdempotentAndClearPairingPreservesIdentityAndFlags() = runTest {
        val repo = SettingsRepository(InMemoryPreferencesDataStore())
        val (id1, name1) = repo.ensureLocalDeviceIdentity("Pixel 10 Pro")
        assertEquals(16, id1.length)
        assertTrue(id1.all { it in '0'..'9' || it in 'a'..'f' })
        assertEquals("Pixel 10 Pro", name1)

        // 重複呼叫不可改變已建立的裝置 ID 與名稱
        val (id2, name2) = repo.ensureLocalDeviceIdentity("Other Name")
        assertEquals(id1, id2)
        assertEquals(name1, name2)

        repo.saveSyncSettings(
            repo.getSyncSettings().copy(
                paired = true,
                peerDeviceId = "peer-1",
                peerDeviceName = "PC",
                peerLastIp = "192.168.1.50",
                peerLastPort = 47899,
                flags = SyncFlags(night = true, audio = false, work = true, activity = true),
                nightUpdatedAtMs = 999L,
                alignedLockEndEpochMs = 12345L
            )
        )
        repo.saveWrappedMasterKey("wrapped-secret")

        repo.clearPairingAndKey()
        val afterClear = repo.getSyncSettings()
        assertFalse(afterClear.paired)
        assertEquals("", afterClear.peerDeviceId)
        assertEquals("", afterClear.peerLastIp)
        assertEquals(SyncProtocol.DEFAULT_TCP_PORT, afterClear.peerLastPort)
        assertEquals(0L, afterClear.nightUpdatedAtMs)
        assertEquals(0L, afterClear.alignedLockEndEpochMs)
        assertEquals("", repo.loadWrappedMasterKey())
        // 保留本機裝置身分與使用者的 4 個同步類別偏好
        assertEquals(id1, afterClear.deviceId)
        assertEquals(name1, afterClear.deviceName)
        assertEquals(SyncFlags(night = true, audio = false, work = true, activity = true), afterClear.flags)
        assertNotEquals("", afterClear.deviceId)
    }

    @Test
    fun ioExceptionFallsBackSafelyForWorkAndSyncReads() = runTest {
        val failingDataStore = object : DataStore<Preferences> {
            override val data: Flow<Preferences> = flow {
                throw IOException("Simulated IO failure")
            }

            override suspend fun updateData(
                transform: suspend (t: Preferences) -> Preferences
            ): Preferences {
                throw IOException("Simulated IO failure")
            }
        }

        val repo = SettingsRepository(failingDataStore)
        val today = LocalDate.of(2026, 12, 24)
        assertEquals(WorkGuardSettings(), repo.getWorkGuardSettings())
        assertEquals(DailyHealthStats.initialFor(today), repo.getHealthStats(today))
        assertEquals(SyncLocalSettings(), repo.getSyncSettings())
        assertEquals(UpdateSettings(), repo.getUpdateSettings())
        assertEquals(SleepSettings(), repo.getCurrentSettings())
    }

    @Test
    fun legacyV130PhysicalDataStoreUpgradesLosslesslyWithHealthStatsDefaults() = runTest {
        val dir = tempFolder.newFolder("legacy-v130")
        val dataStore = PreferenceDataStoreFactory.create(
            scope = backgroundScope,
            produceFile = { File(dir, "sleep_enforcer_settings.preferences_pb") }
        )
        val repo = SettingsRepository(dataStore)
        val today = LocalDate.of(2026, 12, 24)

        dataStore.edit { prefs ->
            prefs[SettingsRepository.KEY_WORK_GUARD_ENABLED] = true
            prefs[SettingsRepository.KEY_WORK_ALL_DAY_EYE_CARE] = true
            prefs[SettingsRepository.KEY_WORK_START_HOUR] = 10
            prefs[SettingsRepository.KEY_WORK_START_MINUTE] = 15
            prefs[SettingsRepository.KEY_WORK_END_HOUR] = 19
            prefs[SettingsRepository.KEY_WORK_END_MINUTE] = 45
            prefs[SettingsRepository.KEY_WORK_ENABLED_DAYS_CSV] = "MONDAY,FRIDAY"
            prefs[SettingsRepository.KEY_WORK_EYE_INTERVAL_MINUTES] = 20
            prefs[SettingsRepository.KEY_WORK_EYE_DURATION_SECONDS] = 45
            prefs[SettingsRepository.KEY_WORK_SEDENTARY_MULTIPLIER] = 3
            prefs[SettingsRepository.KEY_WORK_SEDENTARY_BREAK_MINUTES] = 6
            prefs[SettingsRepository.KEY_WORK_STEP_DETECTION_ENABLED] = true
            prefs[SettingsRepository.KEY_WORK_STEP_THRESHOLD] = 35
            prefs[SettingsRepository.KEY_WORK_LOCATION_MOVE_ENABLED] = false
        }

        val work = repo.getWorkGuardSettings()
        assertTrue(work.enabled)
        assertTrue(work.allDayEyeCare)
        assertEquals(10, work.workStartHour)
        assertEquals(15, work.workStartMinute)
        assertEquals(19, work.workEndHour)
        assertEquals(45, work.workEndMinute)
        assertEquals(setOf(DayOfWeek.MONDAY, DayOfWeek.FRIDAY), work.workDays)
        assertEquals(20, work.eyeIntervalMinutes)
        assertEquals(45, work.eyeDurationSeconds)
        assertEquals(3, work.sedentaryMultiplier)
        assertEquals(6, work.sedentaryBreakMinutes)

        val stats = repo.getHealthStats(today)
        assertEquals(DailyHealthStats.initialFor(today), stats)
        assertEquals(60, stats.eyeHp)
        assertEquals(60, stats.sedentaryHp)
        assertEquals(0, stats.eyeRemindedCount)
        assertEquals(0, stats.sedentaryRemindedCount)
    }

    @Test
    fun healthStatsRoundTripMidnightRolloverAndBoundsSanitization() = runTest {
        val dataStore = InMemoryPreferencesDataStore()
        val repo = SettingsRepository(dataStore)
        val day1 = LocalDate.of(2026, 12, 24)
        val day2 = LocalDate.of(2026, 12, 25)

        // 預設值 60 / 60 / 0 / 0
        assertEquals(DailyHealthStats.initialFor(day1), repo.getHealthStats(day1))

        // 單邊緣套用所有 4 種事件與 None
        val afterEyeDone = repo.applyHealthRewardEvent(HealthRewardEvent.EyeCareCompleted, day1)
        assertEquals(DailyHealthStats("2026-12-24", 1, 1, 70, 0, 0, 60), afterEyeDone)

        val afterEyeSkip = repo.applyHealthRewardEvent(HealthRewardEvent.EyeCareSkipped, day1)
        assertEquals(DailyHealthStats("2026-12-24", 2, 1, 55, 0, 0, 60), afterEyeSkip)

        val afterSedDone = repo.applyHealthRewardEvent(HealthRewardEvent.SedentaryCompleted, day1)
        assertEquals(DailyHealthStats("2026-12-24", 2, 1, 55, 1, 1, 75), afterSedDone)

        val afterSedSkip = repo.applyHealthRewardEvent(HealthRewardEvent.SedentarySkipped, day1)
        assertEquals(DailyHealthStats("2026-12-24", 2, 1, 55, 2, 1, 55), afterSedSkip)

        assertEquals(afterSedSkip, repo.applyHealthRewardEvent(HealthRewardEvent.None, day1))

        // 越界值讀取時自動淨化鉗制於 0..100、次數 >= 0
        dataStore.edit { prefs ->
            prefs[SettingsRepository.KEY_EYE_HP] = 200
            prefs[SettingsRepository.KEY_SEDENTARY_HP] = -30
            prefs[SettingsRepository.KEY_EYE_REMINDED_COUNT] = -5
            prefs[SettingsRepository.KEY_SEDENTARY_COMPLETED_COUNT] = -1
        }
        val sanitized = repo.getHealthStats(day1)
        assertEquals(100, sanitized.eyeHp)
        assertEquals(0, sanitized.sedentaryHp)
        assertEquals(0, sanitized.eyeRemindedCount)
        assertEquals(0, sanitized.sedentaryCompletedCount)

        // 跨日 00:00 自動歸零至 60/60/0/0；新日套用事件從 60 起算
        assertEquals(DailyHealthStats.initialFor(day2), repo.getHealthStats(day2))
        val day2AfterEvent = repo.applyHealthRewardEvent(HealthRewardEvent.EyeCareCompleted, day2)
        assertEquals(DailyHealthStats("2026-12-25", 1, 1, 70, 0, 0, 60), day2AfterEvent)
    }
}
