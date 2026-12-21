package com.sleepenforcer.android

import androidx.datastore.core.DataStore
import androidx.datastore.preferences.core.PreferenceDataStoreFactory
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.edit
import com.sleepenforcer.android.audio.MuteRecoverySnapshot
import com.sleepenforcer.android.data.SettingsRepository
import com.sleepenforcer.domain.ReminderMode
import com.sleepenforcer.domain.SleepSettings
import com.sleepenforcer.domain.update.SemanticVersion
import com.sleepenforcer.domain.update.UpdatePolicy
import com.sleepenforcer.domain.update.UpdateSettings
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File
import java.io.IOException
import java.time.DayOfWeek

class SettingsRepositoryTest {

    @get:Rule
    val tempFolder = TemporaryFolder()

    private fun createTempDataStore(scope: kotlinx.coroutines.CoroutineScope): DataStore<Preferences> {
        val dir = tempFolder.newFolder()
        return PreferenceDataStoreFactory.create(
            scope = scope,
            produceFile = { File(dir, "sleep_enforcer_test.preferences_pb") }
        )
    }

    @Test
    fun emptyDataStoreReturnsDefaultSettingsWithEveryDay() = runTest {
        val repo = SettingsRepository(createTempDataStore(backgroundScope))
        val loaded = repo.getCurrentSettings()

        assertEquals(SleepSettings(), loaded)
        assertEquals(SleepSettings.EVERY_DAY, loaded.enabledDays)
    }

    @Test
    fun saveAndReadRoundTripPreservesCustomValues() = runTest {
        val repo = SettingsRepository(createTempDataStore(backgroundScope))
        val custom = SleepSettings(
            scheduleEnabled = false,
            startHour = 23,
            startMinute = 45,
            durationMinutes = 90,
            enabledDays = setOf(DayOfWeek.MONDAY, DayOfWeek.WEDNESDAY, DayOfWeek.FRIDAY),
            preWarningMinutes = 15,
            reminderMessage = "放下手機，明天早起精神好！"
        )

        repo.saveSettings(custom)
        val loaded = repo.getCurrentSettings()

        assertEquals(custom, loaded)
        assertFalse(loaded.scheduleEnabled)
        assertEquals("23:45 – 01:15", loaded.formatWindowRange())
    }

    @Test
    fun emptyEnabledDaysIsExplicitlyPreservedAndNeverRefilledToEveryDay() = runTest {
        val repo = SettingsRepository(createTempDataStore(backgroundScope))
        val withNoDays = SleepSettings(
            scheduleEnabled = true,
            enabledDays = emptySet(),
            preWarningMinutes = 0
        )

        repo.saveSettings(withNoDays)
        val loaded = repo.getCurrentSettings()

        assertTrue(loaded.enabledDays.isEmpty())
        assertEquals(0, loaded.preWarningMinutes)
    }

    @Test
    fun corruptedAndOutOfRangePreferenceValuesAreSanitizedOnRead() = runTest {
        val dataStore = createTempDataStore(backgroundScope)
        val repo = SettingsRepository(dataStore)

        // Simulate corrupted/out-of-bounds raw preference values directly in DataStore
        dataStore.edit { prefs ->
            prefs[SettingsRepository.KEY_SCHEDULE_ENABLED] = true
            prefs[SettingsRepository.KEY_START_HOUR] = 99
            prefs[SettingsRepository.KEY_START_MINUTE] = -10
            prefs[SettingsRepository.KEY_DURATION_MINUTES] = 1
            prefs[SettingsRepository.KEY_ENABLED_DAYS_CSV] = "MONDAY,INVALID_DAY,SUNDAY"
            prefs[SettingsRepository.KEY_PRE_WARNING_MINUTES] = 120
            prefs[SettingsRepository.KEY_REMINDER_MESSAGE] = "   "
        }

        val loaded = repo.getCurrentSettings()
        assertEquals(1, loaded.startHour)
        assertEquals(30, loaded.startMinute)
        assertEquals(5, loaded.durationMinutes)
        assertEquals(setOf(DayOfWeek.MONDAY, DayOfWeek.SUNDAY), loaded.enabledDays)
        assertEquals(5, loaded.preWarningMinutes)
        assertEquals("該去睡覺了", loaded.reminderMessage)
    }

    @Test
    fun savingOversizedAndOutOfRangeSettingsSanitizesBeforePersisting() = runTest {
        val repo = SettingsRepository(createTempDataStore(backgroundScope))

        val saved = repo.saveSettings(
            SleepSettings(
                startHour = 25,
                startMinute = -5,
                durationMinutes = 999,
                preWarningMinutes = -1,
                reminderMessage = "  " + "晚".repeat(55) + "  "
            )
        )
        assertEquals(1, saved.startHour)
        assertEquals(30, saved.startMinute)
        assertEquals(480, saved.durationMinutes)
        assertEquals(5, saved.preWarningMinutes)
        assertEquals(40, saved.reminderMessage.length)
        assertEquals(saved, repo.getCurrentSettings())
    }

    @Test
    fun ioExceptionDuringReadSafelyFallsBackToDefaults() = runTest {
        val failingDataStore = object : DataStore<Preferences> {
            override val data: Flow<Preferences> = flow {
                throw IOException("Simulated disk read failure")
            }

            override suspend fun updateData(
                transform: suspend (t: Preferences) -> Preferences
            ): Preferences {
                throw IOException("Simulated disk write failure")
            }
        }

        val repo = SettingsRepository(failingDataStore)
        val recovered = repo.getCurrentSettings()
        assertEquals(SleepSettings(), recovered)
    }

    @Test
    fun legacyV100DataStoreUpgradesLosslesslyWithAudioDefaults() = runTest {
        val dataStore = createTempDataStore(backgroundScope)
        val repo = SettingsRepository(dataStore)

        // 僅寫入 v1.0.0 舊版 7 個鍵，不含 3 個新音訊鍵
        dataStore.edit { prefs ->
            prefs[SettingsRepository.KEY_SCHEDULE_ENABLED] = true
            prefs[SettingsRepository.KEY_START_HOUR] = 23
            prefs[SettingsRepository.KEY_START_MINUTE] = 45
            prefs[SettingsRepository.KEY_DURATION_MINUTES] = 90
            prefs[SettingsRepository.KEY_ENABLED_DAYS_CSV] = "MONDAY,TUESDAY,FRIDAY"
            prefs[SettingsRepository.KEY_PRE_WARNING_MINUTES] = 10
            prefs[SettingsRepository.KEY_REMINDER_MESSAGE] = "早睡早起身體好"
        }

        val upgraded = repo.getCurrentSettings()
        assertTrue(upgraded.scheduleEnabled)
        assertEquals(23, upgraded.startHour)
        assertEquals(45, upgraded.startMinute)
        assertEquals(90, upgraded.durationMinutes)
        assertEquals(
            setOf(DayOfWeek.MONDAY, DayOfWeek.TUESDAY, DayOfWeek.FRIDAY),
            upgraded.enabledDays
        )
        assertEquals(10, upgraded.preWarningMinutes)
        assertEquals("早睡早起身體好", upgraded.reminderMessage)

        // 新欄位自動套用安全預設值
        assertEquals(ReminderMode.AudioOnly, upgraded.reminderMode)
        assertEquals(60, upgraded.musicVolumePercent)
        assertTrue(upgraded.autoMuteOnLock)
    }

    @Test
    fun audioSettingsRoundTripAndSanitizeInvalidRawValues() = runTest {
        val dataStore = InMemoryPreferencesDataStore()
        val repo = SettingsRepository(dataStore)

        val custom = SleepSettings(
            reminderMode = ReminderMode.AudioAndNotification,
            musicVolumePercent = 85,
            autoMuteOnLock = false
        )
        repo.saveSettings(custom)
        val loaded = repo.getCurrentSettings()
        assertEquals(ReminderMode.AudioAndNotification, loaded.reminderMode)
        assertEquals(85, loaded.musicVolumePercent)
        assertFalse(loaded.autoMuteOnLock)

        // 直接寫入損壞的提醒方式與越界音量
        dataStore.edit { prefs ->
            prefs[SettingsRepository.KEY_REMINDER_MODE] = "NonExistentMode"
            prefs[SettingsRepository.KEY_MUSIC_VOLUME_PERCENT] = 5
        }
        val sanitizedLow = repo.getCurrentSettings()
        assertEquals(ReminderMode.AudioOnly, sanitizedLow.reminderMode)
        assertEquals(60, sanitizedLow.musicVolumePercent)

        dataStore.edit { prefs ->
            prefs[SettingsRepository.KEY_MUSIC_VOLUME_PERCENT] = 150
        }
        val sanitizedHigh = repo.getCurrentSettings()
        assertEquals(60, sanitizedHigh.musicVolumePercent)
    }

    @Test
    fun muteRecoveryStoreRoundTripsAndClearsAtomically() = runTest {
        val dataStore = InMemoryPreferencesDataStore()
        val repo = SettingsRepository(dataStore)

        assertNull(repo.load())

        val snapshot = MuteRecoverySnapshot(
            mutedByApp = true,
            priorMusicVolume = 11,
            priorMusicMuted = false,
            lockEndEpochMs = 1_760_000_000_000L,
            isTestMode = false
        )
        repo.save(snapshot)
        assertEquals(snapshot, repo.load())

        repo.clear()
        assertNull(repo.load())
    }

    @Test
    fun legacyV110DataStoreUpgradesLosslesslyWithUpdateDefaults() = runTest {
        val dataStore = createTempDataStore(backgroundScope)
        val repo = SettingsRepository(dataStore)

        // 模擬 v1.1.0 既有 10 個 SleepSettings 鍵 + 5 個 MuteRecovery 鍵（完全不含 update_* 鍵）
        dataStore.edit { prefs ->
            prefs[SettingsRepository.KEY_SCHEDULE_ENABLED] = true
            prefs[SettingsRepository.KEY_START_HOUR] = 0
            prefs[SettingsRepository.KEY_START_MINUTE] = 45
            prefs[SettingsRepository.KEY_DURATION_MINUTES] = 75
            prefs[SettingsRepository.KEY_ENABLED_DAYS_CSV] = "MONDAY,THURSDAY"
            prefs[SettingsRepository.KEY_PRE_WARNING_MINUTES] = 10
            prefs[SettingsRepository.KEY_REMINDER_MESSAGE] = "準備就寢"
            prefs[SettingsRepository.KEY_REMINDER_MODE] = ReminderMode.AudioAndNotification.name
            prefs[SettingsRepository.KEY_MUSIC_VOLUME_PERCENT] = 70
            prefs[SettingsRepository.KEY_AUTO_MUTE_ON_LOCK] = false

            prefs[SettingsRepository.KEY_MUTE_BY_APP] = true
            prefs[SettingsRepository.KEY_MUTE_PRIOR_MUSIC_VOLUME] = 9
            prefs[SettingsRepository.KEY_MUTE_PRIOR_MUSIC_MUTED] = false
            prefs[SettingsRepository.KEY_MUTE_LOCK_END_EPOCH_MS] = 1_760_000_123_000L
            prefs[SettingsRepository.KEY_MUTE_IS_TEST_MODE] = true
        }

        val sleepSettings = repo.getCurrentSettings()
        assertEquals(0, sleepSettings.startHour)
        assertEquals(45, sleepSettings.startMinute)
        assertEquals(75, sleepSettings.durationMinutes)
        assertEquals(setOf(DayOfWeek.MONDAY, DayOfWeek.THURSDAY), sleepSettings.enabledDays)
        assertEquals(ReminderMode.AudioAndNotification, sleepSettings.reminderMode)
        assertEquals(70, sleepSettings.musicVolumePercent)
        assertFalse(sleepSettings.autoMuteOnLock)

        val muteSnapshot = repo.load()
        assertEquals(9, muteSnapshot?.priorMusicVolume)
        assertTrue(muteSnapshot?.isTestMode == true)

        // 更新偏好預設 autoCheckUpdates = true，其餘為空／0
        val updateSettings = repo.getUpdateSettings()
        assertEquals(UpdateSettings(), updateSettings)
        assertTrue(updateSettings.autoCheckUpdates)
        assertEquals(0L, updateSettings.lastUpdateCheckEpochMs)
        assertEquals("", updateSettings.skippedUpdateVersion)
        assertEquals("", updateSettings.snoozedUpdateVersion)
        assertEquals(0L, updateSettings.snoozedUntilEpochMs)
    }

    @Test
    fun updateSettingsRoundTripAtomicMutationsAndSanitization() = runTest {
        val dataStore = InMemoryPreferencesDataStore()
        val repo = SettingsRepository(dataStore)
        val t0 = 1_760_000_000_000L

        repo.setAutoCheckUpdates(false)
        assertFalse(repo.getUpdateSettings().autoCheckUpdates)

        repo.updateLastCheckTimestamp(t0)
        assertEquals(t0, repo.getUpdateSettings().lastUpdateCheckEpochMs)

        val v130 = SemanticVersion(1, 3, 0)
        repo.skipUpdateVersion(v130)
        assertEquals("1.3.0", repo.getUpdateSettings().skippedUpdateVersion)

        repo.snoozeUpdateVersion(SemanticVersion(1, 4, 0), t0)
        val snoozed = repo.getUpdateSettings()
        assertEquals("1.4.0", snoozed.snoozedUpdateVersion)
        assertEquals(t0 + UpdatePolicy.SNOOZE_DURATION_MS, snoozed.snoozedUntilEpochMs)
        // 先前欄位不可互相覆蓋遺失
        assertFalse(snoozed.autoCheckUpdates)
        assertEquals(t0, snoozed.lastUpdateCheckEpochMs)
        assertEquals("1.3.0", snoozed.skippedUpdateVersion)

        // 寫入損壞值驗證讀取淨化
        dataStore.edit { prefs ->
            prefs[SettingsRepository.KEY_UPDATE_LAST_CHECK_EPOCH_MS] = -99L
            prefs[SettingsRepository.KEY_UPDATE_SKIPPED_VERSION] = "android-v1.5.0"
            prefs[SettingsRepository.KEY_UPDATE_SNOOZED_VERSION] = "1.5.0"
            prefs[SettingsRepository.KEY_UPDATE_SNOOZED_UNTIL_EPOCH_MS] = 0L
        }
        val clean = repo.getUpdateSettings()
        assertEquals(0L, clean.lastUpdateCheckEpochMs)
        assertEquals("", clean.skippedUpdateVersion)
        assertEquals("", clean.snoozedUpdateVersion)
        assertEquals(0L, clean.snoozedUntilEpochMs)
    }

    @Test
    fun ioExceptionDuringUpdateSettingsReadSafelyFallsBackToDefaults() = runTest {
        val failingDataStore = object : DataStore<Preferences> {
            override val data: Flow<Preferences> = flow {
                throw IOException("Simulated update settings read failure")
            }

            override suspend fun updateData(
                transform: suspend (t: Preferences) -> Preferences
            ): Preferences {
                throw IOException("Simulated update settings write failure")
            }
        }

        val repo = SettingsRepository(failingDataStore)
        assertEquals(UpdateSettings(), repo.getUpdateSettings())
    }
}
