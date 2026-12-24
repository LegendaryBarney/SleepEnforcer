package com.sleepenforcer.android.data

import android.content.Context
import android.os.Build
import androidx.datastore.core.DataStore
import androidx.datastore.preferences.core.MutablePreferences
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.booleanPreferencesKey
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.emptyPreferences
import androidx.datastore.preferences.core.intPreferencesKey
import androidx.datastore.preferences.core.longPreferencesKey
import androidx.datastore.preferences.core.stringPreferencesKey
import androidx.datastore.preferences.preferencesDataStore
import com.sleepenforcer.android.audio.MuteRecoverySnapshot
import com.sleepenforcer.android.audio.MuteRecoveryStore
import com.sleepenforcer.android.update.UpdateSettingsStore
import com.sleepenforcer.domain.ReminderMode
import com.sleepenforcer.domain.SleepSettings
import com.sleepenforcer.domain.sync.SyncCrypto
import com.sleepenforcer.domain.sync.SyncFlags
import com.sleepenforcer.domain.sync.SyncJsonCodec
import com.sleepenforcer.domain.sync.SyncJsonResult
import com.sleepenforcer.domain.sync.SyncLocalSettings
import com.sleepenforcer.domain.sync.SyncProtocol
import com.sleepenforcer.domain.update.SemanticVersion
import com.sleepenforcer.domain.update.UpdatePolicy
import com.sleepenforcer.domain.update.UpdateSettings
import com.sleepenforcer.domain.work.DailyHealthStats
import com.sleepenforcer.domain.work.HealthRewardEvent
import com.sleepenforcer.domain.work.WorkGuardSettings
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.catch
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import java.io.IOException
import java.time.DayOfWeek
import java.time.LocalDate

private val Context.sleepEnforcerDataStore: DataStore<Preferences> by preferencesDataStore(
    name = SettingsRepository.DATASTORE_NAME
)

interface WorkGuardSettingsStore {
    val workGuardSettingsFlow: Flow<WorkGuardSettings>
    suspend fun getWorkGuardSettings(): WorkGuardSettings
    suspend fun saveWorkGuardSettings(settings: WorkGuardSettings): WorkGuardSettings
}

interface HealthStatsStore {
    val healthStatsFlow: Flow<DailyHealthStats>
    suspend fun getHealthStats(today: LocalDate): DailyHealthStats
    suspend fun applyHealthRewardEvent(event: HealthRewardEvent, today: LocalDate): DailyHealthStats
    suspend fun saveHealthStats(stats: DailyHealthStats): DailyHealthStats
}

interface SyncSettingsStore {
    val syncSettingsFlow: Flow<SyncLocalSettings>
    suspend fun getSyncSettings(): SyncLocalSettings
    suspend fun saveSyncSettings(settings: SyncLocalSettings): SyncLocalSettings
    suspend fun updateSyncSettings(transform: (SyncLocalSettings) -> SyncLocalSettings): SyncLocalSettings
    suspend fun loadWrappedMasterKey(): String
    suspend fun saveWrappedMasterKey(wrapped: String)
    suspend fun clearPairingAndKey()
    suspend fun ensureLocalDeviceIdentity(defaultDeviceName: String = SettingsRepository.resolveDefaultDeviceName()): Pair<String, String>
}

/**
 * 基於 Jetpack DataStore Preferences 的原子設定儲存庫。
 * - 讀取一律經各領域模型 sanitized() 淨化，且遇 IOException 安全降級為預設設定。
 * - 保留既有 v1.0.0–v1.2.0 所有 Preferences Key 完全不變，確保無損升級。
 * - enabled_days_csv 區分「key 不存在（預設每天）」與「空字串 ""（明確未勾選任何星期）」。
 * - work_enabled_days_csv 區分「key 不存在（預設週一～五）」與「空字串 ""（明確未勾選任何星期）」。
 */
class SettingsRepository(
    private val dataStore: DataStore<Preferences>
) : MuteRecoveryStore, UpdateSettingsStore, WorkGuardSettingsStore, HealthStatsStore, SyncSettingsStore {
    constructor(context: Context) : this(context.applicationContext.sleepEnforcerDataStore)

    val settingsFlow: Flow<SleepSettings> = dataStore.data
        .catch { exception ->
            if (exception is IOException) {
                emit(emptyPreferences())
            } else {
                throw exception
            }
        }
        .map { prefs -> mapPreferencesToSettings(prefs) }

    suspend fun getCurrentSettings(): SleepSettings = settingsFlow.first()

    suspend fun saveSettings(settings: SleepSettings): SleepSettings {
        val clean = settings.sanitized()
        dataStore.edit { prefs ->
            prefs[KEY_SCHEDULE_ENABLED] = clean.scheduleEnabled
            prefs[KEY_START_HOUR] = clean.startHour
            prefs[KEY_START_MINUTE] = clean.startMinute
            prefs[KEY_DURATION_MINUTES] = clean.durationMinutes
            prefs[KEY_ENABLED_DAYS_CSV] = encodeEnabledDays(clean.enabledDays)
            prefs[KEY_PRE_WARNING_MINUTES] = clean.preWarningMinutes
            prefs[KEY_REMINDER_MESSAGE] = clean.reminderMessage
            prefs[KEY_REMINDER_MODE] = clean.reminderMode.name
            prefs[KEY_MUSIC_VOLUME_PERCENT] = clean.musicVolumePercent
            prefs[KEY_AUTO_MUTE_ON_LOCK] = clean.autoMuteOnLock
        }
        return clean
    }

    override suspend fun load(): MuteRecoverySnapshot? = loadMuteRecoverySnapshot()

    override suspend fun save(snapshot: MuteRecoverySnapshot) = saveMuteRecoverySnapshot(snapshot)

    override suspend fun clear() = clearMuteRecoverySnapshot()

    suspend fun loadMuteRecoverySnapshot(): MuteRecoverySnapshot? {
        val prefs = dataStore.data
            .catch { exception ->
                if (exception is IOException) {
                    emit(emptyPreferences())
                } else {
                    throw exception
                }
            }
            .first()

        val mutedByApp = prefs[KEY_MUTE_BY_APP] ?: false
        if (!mutedByApp) {
            return null
        }

        return MuteRecoverySnapshot(
            mutedByApp = true,
            priorMusicVolume = (prefs[KEY_MUTE_PRIOR_MUSIC_VOLUME] ?: 0).coerceAtLeast(0),
            priorMusicMuted = prefs[KEY_MUTE_PRIOR_MUSIC_MUTED] ?: true,
            lockEndEpochMs = prefs[KEY_MUTE_LOCK_END_EPOCH_MS] ?: 0L,
            isTestMode = prefs[KEY_MUTE_IS_TEST_MODE] ?: false
        )
    }

    suspend fun saveMuteRecoverySnapshot(snapshot: MuteRecoverySnapshot) {
        dataStore.edit { prefs ->
            prefs[KEY_MUTE_BY_APP] = snapshot.mutedByApp
            prefs[KEY_MUTE_PRIOR_MUSIC_VOLUME] = snapshot.priorMusicVolume.coerceAtLeast(0)
            prefs[KEY_MUTE_PRIOR_MUSIC_MUTED] = snapshot.priorMusicMuted
            prefs[KEY_MUTE_LOCK_END_EPOCH_MS] = snapshot.lockEndEpochMs
            prefs[KEY_MUTE_IS_TEST_MODE] = snapshot.isTestMode
        }
    }

    suspend fun clearMuteRecoverySnapshot() {
        dataStore.edit { prefs ->
            prefs.remove(KEY_MUTE_BY_APP)
            prefs.remove(KEY_MUTE_PRIOR_MUSIC_VOLUME)
            prefs.remove(KEY_MUTE_PRIOR_MUSIC_MUTED)
            prefs.remove(KEY_MUTE_LOCK_END_EPOCH_MS)
            prefs.remove(KEY_MUTE_IS_TEST_MODE)
        }
    }

    override val updateSettingsFlow: Flow<UpdateSettings> = dataStore.data
        .catch { exception ->
            if (exception is IOException) {
                emit(emptyPreferences())
            } else {
                throw exception
            }
        }
        .map { prefs -> mapPreferencesToUpdateSettings(prefs) }

    override suspend fun getUpdateSettings(): UpdateSettings = updateSettingsFlow.first()

    override suspend fun saveUpdateSettings(settings: UpdateSettings): UpdateSettings {
        val clean = settings.sanitized()
        dataStore.edit { prefs ->
            writeUpdateSettings(prefs, clean)
        }
        return clean
    }

    override suspend fun setAutoCheckUpdates(enabled: Boolean): UpdateSettings {
        var result = UpdateSettings(autoCheckUpdates = enabled)
        dataStore.edit { prefs ->
            val current = mapPreferencesToUpdateSettings(prefs)
            result = current.copy(autoCheckUpdates = enabled).sanitized()
            writeUpdateSettings(prefs, result)
        }
        return result
    }

    override suspend fun updateLastCheckTimestamp(epochMs: Long): UpdateSettings {
        var result = UpdateSettings(lastUpdateCheckEpochMs = epochMs.coerceAtLeast(0L))
        dataStore.edit { prefs ->
            val current = mapPreferencesToUpdateSettings(prefs)
            result = current.copy(lastUpdateCheckEpochMs = epochMs.coerceAtLeast(0L)).sanitized()
            writeUpdateSettings(prefs, result)
        }
        return result
    }

    override suspend fun skipUpdateVersion(version: SemanticVersion): UpdateSettings {
        var result = UpdateSettings(skippedUpdateVersion = version.toPlainString())
        dataStore.edit { prefs ->
            val current = mapPreferencesToUpdateSettings(prefs)
            result = UpdatePolicy.withSkip(current, version)
            writeUpdateSettings(prefs, result)
        }
        return result
    }

    override suspend fun snoozeUpdateVersion(
        version: SemanticVersion,
        nowEpochMs: Long
    ): UpdateSettings {
        var result = UpdatePolicy.withSnooze(UpdateSettings(), version, nowEpochMs)
        dataStore.edit { prefs ->
            val current = mapPreferencesToUpdateSettings(prefs)
            result = UpdatePolicy.withSnooze(current, version, nowEpochMs)
            writeUpdateSettings(prefs, result)
        }
        return result
    }

    override val workGuardSettingsFlow: Flow<WorkGuardSettings> = dataStore.data
        .catch { exception ->
            if (exception is IOException) {
                emit(emptyPreferences())
            } else {
                throw exception
            }
        }
        .map { prefs -> mapPreferencesToWorkGuardSettings(prefs) }

    override suspend fun getWorkGuardSettings(): WorkGuardSettings = workGuardSettingsFlow.first()

    override suspend fun saveWorkGuardSettings(settings: WorkGuardSettings): WorkGuardSettings {
        val clean = settings.sanitized()
        dataStore.edit { prefs ->
            writeWorkGuardSettings(prefs, clean)
        }
        return clean
    }

    override val healthStatsFlow: Flow<DailyHealthStats> = dataStore.data
        .catch { exception ->
            if (exception is IOException) {
                emit(emptyPreferences())
            } else {
                throw exception
            }
        }
        .map { prefs -> mapPreferencesToHealthStats(prefs, LocalDate.now()) }

    override suspend fun getHealthStats(today: LocalDate): DailyHealthStats {
        val prefs = dataStore.data
            .catch { exception ->
                if (exception is IOException) {
                    emit(emptyPreferences())
                } else {
                    throw exception
                }
            }
            .first()
        return mapPreferencesToHealthStats(prefs, today)
    }

    override suspend fun applyHealthRewardEvent(
        event: HealthRewardEvent,
        today: LocalDate
    ): DailyHealthStats {
        var result = DailyHealthStats.initialFor(today)
        dataStore.edit { prefs ->
            val current = mapPreferencesToHealthStats(prefs, today)
            val storedDate = prefs[KEY_HEALTH_STATS_DATE]
            result = current.applyEvent(event, today)
            if (event != HealthRewardEvent.None || storedDate != result.dateIso || result != current) {
                writeHealthStats(prefs, result)
            }
        }
        return result
    }

    override suspend fun saveHealthStats(stats: DailyHealthStats): DailyHealthStats {
        val clean = stats.sanitized().let {
            if (it.dateIso.isBlank()) it.copy(dateIso = LocalDate.now().toString()) else it
        }
        dataStore.edit { prefs ->
            writeHealthStats(prefs, clean)
        }
        return clean
    }

    override val syncSettingsFlow: Flow<SyncLocalSettings> = dataStore.data
        .catch { exception ->
            if (exception is IOException) {
                emit(emptyPreferences())
            } else {
                throw exception
            }
        }
        .map { prefs -> mapPreferencesToSyncSettings(prefs) }

    override suspend fun getSyncSettings(): SyncLocalSettings = syncSettingsFlow.first()

    override suspend fun saveSyncSettings(settings: SyncLocalSettings): SyncLocalSettings {
        val clean = sanitizeSyncSettings(settings)
        dataStore.edit { prefs ->
            writeSyncSettings(prefs, clean)
        }
        return clean
    }

    override suspend fun updateSyncSettings(
        transform: (SyncLocalSettings) -> SyncLocalSettings
    ): SyncLocalSettings {
        var result = SyncLocalSettings()
        dataStore.edit { prefs ->
            val current = mapPreferencesToSyncSettings(prefs)
            result = sanitizeSyncSettings(transform(current))
            writeSyncSettings(prefs, result)
        }
        return result
    }

    override suspend fun loadWrappedMasterKey(): String {
        val prefs = dataStore.data
            .catch { exception ->
                if (exception is IOException) {
                    emit(emptyPreferences())
                } else {
                    throw exception
                }
            }
            .first()
        return prefs[KEY_SYNC_PAIRED_KEY_WRAPPED] ?: ""
    }

    override suspend fun saveWrappedMasterKey(wrapped: String) {
        dataStore.edit { prefs ->
            prefs[KEY_SYNC_PAIRED_KEY_WRAPPED] = wrapped
        }
    }

    override suspend fun clearPairingAndKey() {
        dataStore.edit { prefs ->
            prefs[KEY_SYNC_PAIRED] = false
            prefs[KEY_SYNC_PEER_DEVICE_ID] = ""
            prefs[KEY_SYNC_PEER_DEVICE_NAME] = ""
            prefs[KEY_SYNC_PEER_LAST_IP] = ""
            prefs[KEY_SYNC_PEER_LAST_PORT] = SyncProtocol.DEFAULT_TCP_PORT
            prefs[KEY_SYNC_PAIRED_KEY_WRAPPED] = ""
            prefs[KEY_SYNC_NIGHT_UPDATED_MS] = 0L
            prefs[KEY_SYNC_NIGHT_SOURCE] = ""
            prefs[KEY_SYNC_AUDIO_UPDATED_MS] = 0L
            prefs[KEY_SYNC_AUDIO_SOURCE] = ""
            prefs[KEY_SYNC_WORK_UPDATED_MS] = 0L
            prefs[KEY_SYNC_WORK_SOURCE] = ""
            prefs[KEY_SYNC_LAST_SYNC_EPOCH_MS] = 0L
            prefs[KEY_SYNC_ALIGNED_LOCK_END_EPOCH_MS] = 0L
            prefs[KEY_SYNC_DEFERRED_NIGHT_JSON] = ""
            prefs[KEY_SYNC_DEFERRED_NIGHT_MS] = 0L
            prefs[KEY_SYNC_DEFERRED_NIGHT_SOURCE] = ""
        }
    }

    override suspend fun ensureLocalDeviceIdentity(defaultDeviceName: String): Pair<String, String> {
        var deviceId = ""
        var deviceName = sanitizeDeviceName(defaultDeviceName)
        dataStore.edit { prefs ->
            val storedId = prefs[KEY_SYNC_DEVICE_ID]
            deviceId = if (storedId.isNullOrBlank()) {
                SyncCrypto.bytesToHex(SyncCrypto.randomBytes(8)).also {
                    prefs[KEY_SYNC_DEVICE_ID] = it
                }
            } else {
                storedId
            }
            val storedName = prefs[KEY_SYNC_DEVICE_NAME]
            deviceName = if (storedName.isNullOrBlank()) {
                sanitizeDeviceName(defaultDeviceName).also {
                    prefs[KEY_SYNC_DEVICE_NAME] = it
                }
            } else {
                sanitizeDeviceName(storedName)
            }
        }
        return deviceId to deviceName
    }

    private fun mapPreferencesToUpdateSettings(prefs: Preferences): UpdateSettings {
        return UpdateSettings(
            autoCheckUpdates = prefs[KEY_UPDATE_AUTO_CHECK_ENABLED] ?: true,
            lastUpdateCheckEpochMs = prefs[KEY_UPDATE_LAST_CHECK_EPOCH_MS] ?: 0L,
            skippedUpdateVersion = prefs[KEY_UPDATE_SKIPPED_VERSION] ?: "",
            snoozedUpdateVersion = prefs[KEY_UPDATE_SNOOZED_VERSION] ?: "",
            snoozedUntilEpochMs = prefs[KEY_UPDATE_SNOOZED_UNTIL_EPOCH_MS] ?: 0L
        ).sanitized()
    }

    private fun writeUpdateSettings(
        prefs: MutablePreferences,
        clean: UpdateSettings
    ) {
        prefs[KEY_UPDATE_AUTO_CHECK_ENABLED] = clean.autoCheckUpdates
        prefs[KEY_UPDATE_LAST_CHECK_EPOCH_MS] = clean.lastUpdateCheckEpochMs
        prefs[KEY_UPDATE_SKIPPED_VERSION] = clean.skippedUpdateVersion
        prefs[KEY_UPDATE_SNOOZED_VERSION] = clean.snoozedUpdateVersion
        prefs[KEY_UPDATE_SNOOZED_UNTIL_EPOCH_MS] = clean.snoozedUntilEpochMs
    }

    private fun mapPreferencesToWorkGuardSettings(prefs: Preferences): WorkGuardSettings {
        return WorkGuardSettings(
            enabled = prefs[KEY_WORK_GUARD_ENABLED] ?: false,
            allDayEyeCare = prefs[KEY_WORK_ALL_DAY_EYE_CARE] ?: false,
            workStartHour = prefs[KEY_WORK_START_HOUR] ?: WorkGuardSettings.DEFAULT_WORK_START_HOUR,
            workStartMinute = prefs[KEY_WORK_START_MINUTE] ?: WorkGuardSettings.DEFAULT_WORK_START_MINUTE,
            workEndHour = prefs[KEY_WORK_END_HOUR] ?: WorkGuardSettings.DEFAULT_WORK_END_HOUR,
            workEndMinute = prefs[KEY_WORK_END_MINUTE] ?: WorkGuardSettings.DEFAULT_WORK_END_MINUTE,
            workDays = decodeWorkDays(prefs[KEY_WORK_ENABLED_DAYS_CSV]),
            eyeIntervalMinutes = prefs[KEY_WORK_EYE_INTERVAL_MINUTES] ?: WorkGuardSettings.DEFAULT_EYE_INTERVAL_MINUTES,
            eyeDurationSeconds = prefs[KEY_WORK_EYE_DURATION_SECONDS] ?: WorkGuardSettings.DEFAULT_EYE_DURATION_SECONDS,
            sedentaryMultiplier = prefs[KEY_WORK_SEDENTARY_MULTIPLIER] ?: WorkGuardSettings.DEFAULT_SEDENTARY_MULTIPLIER,
            sedentaryBreakMinutes = prefs[KEY_WORK_SEDENTARY_BREAK_MINUTES] ?: WorkGuardSettings.DEFAULT_SEDENTARY_BREAK_MINUTES,
            stepDetectionEnabled = prefs[KEY_WORK_STEP_DETECTION_ENABLED] ?: true,
            stepThreshold = prefs[KEY_WORK_STEP_THRESHOLD] ?: WorkGuardSettings.DEFAULT_STEP_THRESHOLD,
            locationMoveEnabled = prefs[KEY_WORK_LOCATION_MOVE_ENABLED] ?: false
        ).sanitized()
    }

    private fun writeWorkGuardSettings(
        prefs: MutablePreferences,
        clean: WorkGuardSettings
    ) {
        prefs[KEY_WORK_GUARD_ENABLED] = clean.enabled
        prefs[KEY_WORK_ALL_DAY_EYE_CARE] = clean.allDayEyeCare
        prefs[KEY_WORK_START_HOUR] = clean.workStartHour
        prefs[KEY_WORK_START_MINUTE] = clean.workStartMinute
        prefs[KEY_WORK_END_HOUR] = clean.workEndHour
        prefs[KEY_WORK_END_MINUTE] = clean.workEndMinute
        prefs[KEY_WORK_ENABLED_DAYS_CSV] = encodeEnabledDays(clean.workDays)
        prefs[KEY_WORK_EYE_INTERVAL_MINUTES] = clean.eyeIntervalMinutes
        prefs[KEY_WORK_EYE_DURATION_SECONDS] = clean.eyeDurationSeconds
        prefs[KEY_WORK_SEDENTARY_MULTIPLIER] = clean.sedentaryMultiplier
        prefs[KEY_WORK_SEDENTARY_BREAK_MINUTES] = clean.sedentaryBreakMinutes
        prefs[KEY_WORK_STEP_DETECTION_ENABLED] = clean.stepDetectionEnabled
        prefs[KEY_WORK_STEP_THRESHOLD] = clean.stepThreshold
        prefs[KEY_WORK_LOCATION_MOVE_ENABLED] = clean.locationMoveEnabled
    }

    private fun mapPreferencesToHealthStats(
        prefs: Preferences,
        today: LocalDate
    ): DailyHealthStats {
        val rawDate = prefs[KEY_HEALTH_STATS_DATE]
        if (rawDate.isNullOrBlank()) {
            return DailyHealthStats.initialFor(today)
        }
        val raw = DailyHealthStats(
            dateIso = rawDate.trim(),
            eyeRemindedCount = prefs[KEY_EYE_REMINDED_COUNT] ?: 0,
            eyeCompletedCount = prefs[KEY_EYE_COMPLETED_COUNT] ?: 0,
            eyeHp = prefs[KEY_EYE_HP] ?: DailyHealthStats.INITIAL_HP,
            sedentaryRemindedCount = prefs[KEY_SEDENTARY_REMINDED_COUNT] ?: 0,
            sedentaryCompletedCount = prefs[KEY_SEDENTARY_COMPLETED_COUNT] ?: 0,
            sedentaryHp = prefs[KEY_SEDENTARY_HP] ?: DailyHealthStats.INITIAL_HP
        )
        return raw.rolloverIfNewDay(today)
    }

    private fun writeHealthStats(
        prefs: MutablePreferences,
        clean: DailyHealthStats
    ) {
        prefs[KEY_HEALTH_STATS_DATE] = clean.dateIso
        prefs[KEY_EYE_REMINDED_COUNT] = clean.eyeRemindedCount
        prefs[KEY_EYE_COMPLETED_COUNT] = clean.eyeCompletedCount
        prefs[KEY_EYE_HP] = clean.eyeHp
        prefs[KEY_SEDENTARY_REMINDED_COUNT] = clean.sedentaryRemindedCount
        prefs[KEY_SEDENTARY_COMPLETED_COUNT] = clean.sedentaryCompletedCount
        prefs[KEY_SEDENTARY_HP] = clean.sedentaryHp
    }

    private fun mapPreferencesToSyncSettings(prefs: Preferences): SyncLocalSettings {
        val rawDeferredJson = prefs[KEY_SYNC_DEFERRED_NIGHT_JSON] ?: ""
        val deferred = if (rawDeferredJson.isNotBlank()) {
            when (val decoded = SyncJsonCodec.decodeNightSchedule(rawDeferredJson)) {
                is SyncJsonResult.Success -> decoded.value.sanitized()
                is SyncJsonResult.Failure -> null
            }
        } else {
            null
        }
        return sanitizeSyncSettings(
            SyncLocalSettings(
                deviceId = prefs[KEY_SYNC_DEVICE_ID] ?: "",
                deviceName = prefs[KEY_SYNC_DEVICE_NAME] ?: "",
                paired = prefs[KEY_SYNC_PAIRED] ?: false,
                peerDeviceId = prefs[KEY_SYNC_PEER_DEVICE_ID] ?: "",
                peerDeviceName = prefs[KEY_SYNC_PEER_DEVICE_NAME] ?: "",
                peerLastIp = prefs[KEY_SYNC_PEER_LAST_IP] ?: "",
                peerLastPort = prefs[KEY_SYNC_PEER_LAST_PORT] ?: SyncProtocol.DEFAULT_TCP_PORT,
                flags = SyncFlags(
                    night = prefs[KEY_SYNC_FLAG_NIGHT] ?: true,
                    audio = prefs[KEY_SYNC_FLAG_AUDIO] ?: true,
                    work = prefs[KEY_SYNC_FLAG_WORK] ?: true,
                    activity = prefs[KEY_SYNC_FLAG_ACTIVITY] ?: true
                ),
                nightUpdatedAtMs = prefs[KEY_SYNC_NIGHT_UPDATED_MS] ?: 0L,
                nightSourceDeviceId = prefs[KEY_SYNC_NIGHT_SOURCE] ?: "",
                audioUpdatedAtMs = prefs[KEY_SYNC_AUDIO_UPDATED_MS] ?: 0L,
                audioSourceDeviceId = prefs[KEY_SYNC_AUDIO_SOURCE] ?: "",
                workUpdatedAtMs = prefs[KEY_SYNC_WORK_UPDATED_MS] ?: 0L,
                workSourceDeviceId = prefs[KEY_SYNC_WORK_SOURCE] ?: "",
                lastSyncEpochMs = prefs[KEY_SYNC_LAST_SYNC_EPOCH_MS] ?: 0L,
                alignedLockEndEpochMs = prefs[KEY_SYNC_ALIGNED_LOCK_END_EPOCH_MS] ?: 0L,
                deferredNightSchedule = deferred
            )
        )
    }

    private fun writeSyncSettings(
        prefs: MutablePreferences,
        clean: SyncLocalSettings
    ) {
        prefs[KEY_SYNC_DEVICE_ID] = clean.deviceId
        prefs[KEY_SYNC_DEVICE_NAME] = clean.deviceName
        prefs[KEY_SYNC_PAIRED] = clean.paired
        prefs[KEY_SYNC_PEER_DEVICE_ID] = clean.peerDeviceId
        prefs[KEY_SYNC_PEER_DEVICE_NAME] = clean.peerDeviceName
        prefs[KEY_SYNC_PEER_LAST_IP] = clean.peerLastIp
        prefs[KEY_SYNC_PEER_LAST_PORT] = clean.peerLastPort
        prefs[KEY_SYNC_FLAG_NIGHT] = clean.flags.night
        prefs[KEY_SYNC_FLAG_AUDIO] = clean.flags.audio
        prefs[KEY_SYNC_FLAG_WORK] = clean.flags.work
        prefs[KEY_SYNC_FLAG_ACTIVITY] = clean.flags.activity
        prefs[KEY_SYNC_NIGHT_UPDATED_MS] = clean.nightUpdatedAtMs
        prefs[KEY_SYNC_NIGHT_SOURCE] = clean.nightSourceDeviceId
        prefs[KEY_SYNC_AUDIO_UPDATED_MS] = clean.audioUpdatedAtMs
        prefs[KEY_SYNC_AUDIO_SOURCE] = clean.audioSourceDeviceId
        prefs[KEY_SYNC_WORK_UPDATED_MS] = clean.workUpdatedAtMs
        prefs[KEY_SYNC_WORK_SOURCE] = clean.workSourceDeviceId
        prefs[KEY_SYNC_LAST_SYNC_EPOCH_MS] = clean.lastSyncEpochMs
        prefs[KEY_SYNC_ALIGNED_LOCK_END_EPOCH_MS] = clean.alignedLockEndEpochMs
        val deferred = clean.deferredNightSchedule?.sanitized()
        if (deferred != null) {
            prefs[KEY_SYNC_DEFERRED_NIGHT_JSON] = SyncJsonCodec.encodeNightSchedule(deferred)
            prefs[KEY_SYNC_DEFERRED_NIGHT_MS] = deferred.updatedAtMs
            prefs[KEY_SYNC_DEFERRED_NIGHT_SOURCE] = deferred.sourceDeviceId
        } else {
            prefs[KEY_SYNC_DEFERRED_NIGHT_JSON] = ""
            prefs[KEY_SYNC_DEFERRED_NIGHT_MS] = 0L
            prefs[KEY_SYNC_DEFERRED_NIGHT_SOURCE] = ""
        }
    }

    private fun sanitizeSyncSettings(settings: SyncLocalSettings): SyncLocalSettings {
        val cleanPort = if (settings.peerLastPort in SyncProtocol.MIN_TCP_PORT..SyncProtocol.MAX_TCP_PORT) {
            settings.peerLastPort
        } else {
            SyncProtocol.DEFAULT_TCP_PORT
        }
        return settings.copy(
            deviceId = settings.deviceId.trim(),
            deviceName = if (settings.deviceName.isBlank()) "" else sanitizeDeviceName(settings.deviceName),
            peerDeviceId = settings.peerDeviceId.trim(),
            peerDeviceName = settings.peerDeviceName.trim().take(MAX_DEVICE_NAME_LENGTH),
            peerLastIp = settings.peerLastIp.trim(),
            peerLastPort = cleanPort,
            nightUpdatedAtMs = settings.nightUpdatedAtMs.coerceAtLeast(0L),
            audioUpdatedAtMs = settings.audioUpdatedAtMs.coerceAtLeast(0L),
            workUpdatedAtMs = settings.workUpdatedAtMs.coerceAtLeast(0L),
            lastSyncEpochMs = settings.lastSyncEpochMs.coerceAtLeast(0L),
            alignedLockEndEpochMs = settings.alignedLockEndEpochMs.coerceAtLeast(0L),
            deferredNightSchedule = settings.deferredNightSchedule?.sanitized()
        )
    }

    private fun mapPreferencesToSettings(prefs: Preferences): SleepSettings {
        val scheduleEnabled = prefs[KEY_SCHEDULE_ENABLED] ?: true
        val startHour = prefs[KEY_START_HOUR] ?: SleepSettings.DEFAULT_START_HOUR
        val startMinute = prefs[KEY_START_MINUTE] ?: SleepSettings.DEFAULT_START_MINUTE
        val durationMinutes = prefs[KEY_DURATION_MINUTES] ?: SleepSettings.DEFAULT_DURATION_MINUTES
        val enabledDays = decodeEnabledDays(prefs[KEY_ENABLED_DAYS_CSV])
        val preWarningMinutes = prefs[KEY_PRE_WARNING_MINUTES] ?: SleepSettings.DEFAULT_PRE_WARNING_MINUTES
        val reminderMessage = prefs[KEY_REMINDER_MESSAGE] ?: SleepSettings.DEFAULT_REMINDER_MESSAGE
        val reminderMode = ReminderMode.fromNameOrDefault(prefs[KEY_REMINDER_MODE])
        val musicVolumePercent = prefs[KEY_MUSIC_VOLUME_PERCENT] ?: SleepSettings.DEFAULT_MUSIC_VOLUME_PERCENT
        val autoMuteOnLock = prefs[KEY_AUTO_MUTE_ON_LOCK] ?: true

        return SleepSettings(
            scheduleEnabled = scheduleEnabled,
            startHour = startHour,
            startMinute = startMinute,
            durationMinutes = durationMinutes,
            enabledDays = enabledDays,
            preWarningMinutes = preWarningMinutes,
            reminderMessage = reminderMessage,
            reminderMode = reminderMode,
            musicVolumePercent = musicVolumePercent,
            autoMuteOnLock = autoMuteOnLock
        ).sanitized()
    }

    companion object {
        const val DATASTORE_NAME = "sleep_enforcer_settings"

        internal val KEY_SCHEDULE_ENABLED = booleanPreferencesKey("schedule_enabled")
        internal val KEY_START_HOUR = intPreferencesKey("start_hour")
        internal val KEY_START_MINUTE = intPreferencesKey("start_minute")
        internal val KEY_DURATION_MINUTES = intPreferencesKey("duration_minutes")
        internal val KEY_ENABLED_DAYS_CSV = stringPreferencesKey("enabled_days_csv")
        internal val KEY_PRE_WARNING_MINUTES = intPreferencesKey("pre_warning_minutes")
        internal val KEY_REMINDER_MESSAGE = stringPreferencesKey("reminder_message")
        internal val KEY_REMINDER_MODE = stringPreferencesKey("reminder_mode")
        internal val KEY_MUSIC_VOLUME_PERCENT = intPreferencesKey("music_volume_percent")
        internal val KEY_AUTO_MUTE_ON_LOCK = booleanPreferencesKey("auto_mute_on_lock")

        internal val KEY_MUTE_BY_APP = booleanPreferencesKey("mute_by_app")
        internal val KEY_MUTE_PRIOR_MUSIC_VOLUME = intPreferencesKey("mute_prior_music_volume")
        internal val KEY_MUTE_PRIOR_MUSIC_MUTED = booleanPreferencesKey("mute_prior_music_muted")
        internal val KEY_MUTE_LOCK_END_EPOCH_MS = longPreferencesKey("mute_lock_end_epoch_ms")
        internal val KEY_MUTE_IS_TEST_MODE = booleanPreferencesKey("mute_is_test_mode")

        internal val KEY_UPDATE_AUTO_CHECK_ENABLED = booleanPreferencesKey("update_auto_check_enabled")
        internal val KEY_UPDATE_LAST_CHECK_EPOCH_MS = longPreferencesKey("update_last_check_epoch_ms")
        internal val KEY_UPDATE_SKIPPED_VERSION = stringPreferencesKey("update_skipped_version")
        internal val KEY_UPDATE_SNOOZED_VERSION = stringPreferencesKey("update_snoozed_version")
        internal val KEY_UPDATE_SNOOZED_UNTIL_EPOCH_MS = longPreferencesKey("update_snoozed_until_epoch_ms")

        internal val KEY_WORK_GUARD_ENABLED = booleanPreferencesKey("work_guard_enabled")
        internal val KEY_WORK_ALL_DAY_EYE_CARE = booleanPreferencesKey("work_all_day_eye_care")
        internal val KEY_WORK_START_HOUR = intPreferencesKey("work_start_hour")
        internal val KEY_WORK_START_MINUTE = intPreferencesKey("work_start_minute")
        internal val KEY_WORK_END_HOUR = intPreferencesKey("work_end_hour")
        internal val KEY_WORK_END_MINUTE = intPreferencesKey("work_end_minute")
        internal val KEY_WORK_ENABLED_DAYS_CSV = stringPreferencesKey("work_enabled_days_csv")
        internal val KEY_WORK_EYE_INTERVAL_MINUTES = intPreferencesKey("work_eye_interval_minutes")
        internal val KEY_WORK_EYE_DURATION_SECONDS = intPreferencesKey("work_eye_duration_seconds")
        internal val KEY_WORK_SEDENTARY_MULTIPLIER = intPreferencesKey("work_sedentary_multiplier")
        internal val KEY_WORK_SEDENTARY_BREAK_MINUTES = intPreferencesKey("work_sedentary_break_minutes")
        internal val KEY_WORK_STEP_DETECTION_ENABLED = booleanPreferencesKey("work_step_detection_enabled")
        internal val KEY_WORK_STEP_THRESHOLD = intPreferencesKey("work_step_threshold")
        internal val KEY_WORK_LOCATION_MOVE_ENABLED = booleanPreferencesKey("work_location_move_enabled")

        internal val KEY_HEALTH_STATS_DATE = stringPreferencesKey("health_stats_date")
        internal val KEY_EYE_REMINDED_COUNT = intPreferencesKey("eye_reminded_count")
        internal val KEY_EYE_COMPLETED_COUNT = intPreferencesKey("eye_completed_count")
        internal val KEY_EYE_HP = intPreferencesKey("eye_hp")
        internal val KEY_SEDENTARY_REMINDED_COUNT = intPreferencesKey("sedentary_reminded_count")
        internal val KEY_SEDENTARY_COMPLETED_COUNT = intPreferencesKey("sedentary_completed_count")
        internal val KEY_SEDENTARY_HP = intPreferencesKey("sedentary_hp")

        internal val KEY_SYNC_DEVICE_ID = stringPreferencesKey("sync_device_id")
        internal val KEY_SYNC_DEVICE_NAME = stringPreferencesKey("sync_device_name")
        internal val KEY_SYNC_PAIRED = booleanPreferencesKey("sync_paired")
        internal val KEY_SYNC_PEER_DEVICE_ID = stringPreferencesKey("sync_peer_device_id")
        internal val KEY_SYNC_PEER_DEVICE_NAME = stringPreferencesKey("sync_peer_device_name")
        internal val KEY_SYNC_PEER_LAST_IP = stringPreferencesKey("sync_peer_last_ip")
        internal val KEY_SYNC_PEER_LAST_PORT = intPreferencesKey("sync_peer_last_port")
        internal val KEY_SYNC_PAIRED_KEY_WRAPPED = stringPreferencesKey("sync_paired_key_wrapped")
        internal val KEY_SYNC_FLAG_NIGHT = booleanPreferencesKey("sync_flag_night")
        internal val KEY_SYNC_FLAG_AUDIO = booleanPreferencesKey("sync_flag_audio")
        internal val KEY_SYNC_FLAG_WORK = booleanPreferencesKey("sync_flag_work")
        internal val KEY_SYNC_FLAG_ACTIVITY = booleanPreferencesKey("sync_flag_activity")
        internal val KEY_SYNC_NIGHT_UPDATED_MS = longPreferencesKey("sync_night_updated_ms")
        internal val KEY_SYNC_NIGHT_SOURCE = stringPreferencesKey("sync_night_source")
        internal val KEY_SYNC_AUDIO_UPDATED_MS = longPreferencesKey("sync_audio_updated_ms")
        internal val KEY_SYNC_AUDIO_SOURCE = stringPreferencesKey("sync_audio_source")
        internal val KEY_SYNC_WORK_UPDATED_MS = longPreferencesKey("sync_work_updated_ms")
        internal val KEY_SYNC_WORK_SOURCE = stringPreferencesKey("sync_work_source")
        internal val KEY_SYNC_LAST_SYNC_EPOCH_MS = longPreferencesKey("sync_last_sync_epoch_ms")
        internal val KEY_SYNC_ALIGNED_LOCK_END_EPOCH_MS = longPreferencesKey("sync_aligned_lock_end_epoch_ms")
        internal val KEY_SYNC_DEFERRED_NIGHT_JSON = stringPreferencesKey("sync_deferred_night_json")
        internal val KEY_SYNC_DEFERRED_NIGHT_MS = longPreferencesKey("sync_deferred_night_ms")
        internal val KEY_SYNC_DEFERRED_NIGHT_SOURCE = stringPreferencesKey("sync_deferred_night_source")

        const val MAX_DEVICE_NAME_LENGTH = 24

        fun resolveDefaultDeviceName(): String {
            val rawModel = runCatching { Build.MODEL }.getOrNull()
            return sanitizeDeviceName(rawModel)
        }

        internal fun sanitizeDeviceName(raw: String?): String {
            val trimmed = raw?.trim().orEmpty()
            return if (trimmed.isEmpty()) "Android" else trimmed.take(MAX_DEVICE_NAME_LENGTH)
        }

        internal fun encodeEnabledDays(days: Set<DayOfWeek>): String {
            if (days.isEmpty()) {
                return ""
            }
            return days
                .sortedBy { it.value }
                .joinToString(separator = ",") { it.name }
        }

        internal fun decodeEnabledDays(rawCsv: String?): Set<DayOfWeek> {
            // 尚未寫入過偏好鍵 -> 首次使用預設為每天
            if (rawCsv == null) {
                return SleepSettings.EVERY_DAY
            }
            // 已明確存為空字串 -> 保留空集合，不可自動填滿
            if (rawCsv.isBlank()) {
                return emptySet()
            }
            return parseDaysCsv(rawCsv)
        }

        internal fun decodeWorkDays(rawCsv: String?): Set<DayOfWeek> {
            // 尚未寫入過偏好鍵 -> 工作日預設為週一～五（design.md §4.2 A）
            if (rawCsv == null) {
                return SleepSettings.WEEKDAYS
            }
            // 已明確存為空字串 -> 保留空集合，不可自動填滿
            if (rawCsv.isBlank()) {
                return emptySet()
            }
            return parseDaysCsv(rawCsv)
        }

        private fun parseDaysCsv(rawCsv: String): Set<DayOfWeek> {
            return rawCsv
                .split(",")
                .mapNotNull { token ->
                    val trimmed = token.trim()
                    if (trimmed.isEmpty()) null else runCatching { DayOfWeek.valueOf(trimmed) }.getOrNull()
                }
                .toSet()
        }
    }
}
