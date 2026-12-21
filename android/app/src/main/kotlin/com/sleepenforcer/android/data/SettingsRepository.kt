package com.sleepenforcer.android.data

import android.content.Context
import androidx.datastore.core.DataStore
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
import com.sleepenforcer.domain.ReminderMode
import com.sleepenforcer.domain.SleepSettings
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.catch
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import java.io.IOException
import java.time.DayOfWeek

private val Context.sleepEnforcerDataStore: DataStore<Preferences> by preferencesDataStore(
    name = SettingsRepository.DATASTORE_NAME
)

/**
 * 基於 Jetpack DataStore Preferences 的原子設定儲存庫。
 * - 讀取一律經 SleepSettings.sanitized() 淨化，且遇 IOException 安全降級為預設設定。
 * - enabled_days_csv 區分「key 不存在（預設每天）」與「空字串 ""（明確未勾選任何星期）」。
 */
class SettingsRepository(
    private val dataStore: DataStore<Preferences>
) : MuteRecoveryStore {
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
