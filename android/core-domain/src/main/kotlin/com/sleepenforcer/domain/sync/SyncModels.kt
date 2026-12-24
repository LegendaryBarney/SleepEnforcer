package com.sleepenforcer.domain.sync

import com.sleepenforcer.domain.ReminderMode
import com.sleepenforcer.domain.SleepSettings
import com.sleepenforcer.domain.work.WorkGuardSettings
import java.time.DayOfWeek

/**
 * 跨平台星期位元遮罩工具（對齊 C# DayOfWeek 與 design.md §5.5）：
 * bit 0 = Sunday, bit 1 = Monday, ..., bit 6 = Saturday（127 = 每天，62 = 週一至週五）。
 */
object DayOfWeekMask {
    const val EVERY_DAY: Int = 127
    const val WEEKDAYS: Int = 62

    fun bitFor(day: DayOfWeek): Int = when (day) {
        DayOfWeek.SUNDAY -> 1 shl 0
        DayOfWeek.MONDAY -> 1 shl 1
        DayOfWeek.TUESDAY -> 1 shl 2
        DayOfWeek.WEDNESDAY -> 1 shl 3
        DayOfWeek.THURSDAY -> 1 shl 4
        DayOfWeek.FRIDAY -> 1 shl 5
        DayOfWeek.SATURDAY -> 1 shl 6
    }

    fun toMask(days: Set<DayOfWeek>): Int {
        var mask = 0
        for (day in days) {
            mask = mask or bitFor(day)
        }
        return mask and EVERY_DAY
    }

    fun fromMask(mask: Int): Set<DayOfWeek> {
        val clean = mask and EVERY_DAY
        val result = LinkedHashSet<DayOfWeek>()
        for (day in DayOfWeek.entries) {
            if ((clean and bitFor(day)) != 0) {
                result.add(day)
            }
        }
        return result
    }
}

/**
 * 四組可獨立勾選的跨裝置同步類別開關（預設全開）。
 */
data class SyncFlags(
    val night: Boolean = true,
    val audio: Boolean = true,
    val work: Boolean = true,
    val activity: Boolean = true
)

/**
 * TCP `SES1` 加密封包訊息類型（design.md §5.4）。
 */
enum class SyncMsgType(val code: Byte) {
    PairRequest(0x01),
    PairResponse(0x02),
    StateExchange(0x03),
    SyncDelta(0x04),
    SyncAck(0x05),
    ActivityReset(0x06),
    LockAlign(0x07),
    Unpair(0x08),
    Ping(0x09),
    Pong(0x0A),
    Error(0x0F);

    companion object {
        fun fromCode(code: Byte): SyncMsgType? = entries.firstOrNull { it.code == code }
    }
}

/**
 * TCP `SEI1` 配對前導訊息類型（design.md §5.3）。
 */
enum class PairInitType(val code: Byte) {
    PairInitReq(0x00),
    PairInitResp(0x01);

    companion object {
        fun fromCode(code: Byte): PairInitType? = entries.firstOrNull { it.code == code }
    }
}

/**
 * 即時活動狀態互認原因字串（design.md §5.5）。
 */
enum class ActivityResetReason(val wireName: String) {
    Steps("steps"),
    Location("location"),
    PcIdle("pc_idle");

    companion object {
        fun fromWireName(raw: String?): ActivityResetReason? {
            if (raw.isNullOrEmpty()) return null
            return entries.firstOrNull { it.wireName == raw }
        }
    }
}

data class PairInitReqPayload(
    val v: Int = 1,
    val mode: String,
    val sessionId: String,
    val clientPub: String,
    val clientNonce: String
)

data class PairInitRespPayload(
    val v: Int = 1,
    val sessionId: String,
    val expiresAtMs: Long,
    val hostPub: String,
    val hostNonce: String
)

data class PairRequestPayload(
    val deviceId: String,
    val deviceName: String,
    val platform: String,
    val flags: SyncFlags
)

data class PairResponsePayload(
    val accepted: Boolean,
    val deviceId: String,
    val deviceName: String,
    val platform: String,
    val tcpPort: Int,
    val flags: SyncFlags
)

data class NightSchedulePayload(
    val updatedAtMs: Long,
    val sourceDeviceId: String,
    val scheduleEnabled: Boolean,
    val startHour: Int,
    val startMinute: Int,
    val durationMinutes: Int,
    val enabledDaysMask: Int,
    val preWarningMinutes: Int,
    val reminderMessage: String
) {
    fun sanitized(): NightSchedulePayload {
        val cleanHour = if (startHour in 0..23) startHour else SleepSettings.DEFAULT_START_HOUR
        val cleanMinute = if (startMinute in 0..59) startMinute else SleepSettings.DEFAULT_START_MINUTE
        val cleanDuration = durationMinutes.coerceIn(
            SleepSettings.MIN_DURATION_MINUTES,
            SleepSettings.MAX_DURATION_MINUTES
        )
        val cleanMask = enabledDaysMask and DayOfWeekMask.EVERY_DAY
        val cleanPreWarning = if (preWarningMinutes in 0..SleepSettings.MAX_PRE_WARNING_MINUTES) {
            preWarningMinutes
        } else {
            SleepSettings.DEFAULT_PRE_WARNING_MINUTES
        }
        val cleanMessage = if (reminderMessage.isBlank()) {
            SleepSettings.DEFAULT_REMINDER_MESSAGE
        } else {
            reminderMessage.trim().take(SleepSettings.MAX_REMINDER_LENGTH)
        }
        return copy(
            updatedAtMs = updatedAtMs.coerceAtLeast(0L),
            startHour = cleanHour,
            startMinute = cleanMinute,
            durationMinutes = cleanDuration,
            enabledDaysMask = cleanMask,
            preWarningMinutes = cleanPreWarning,
            reminderMessage = cleanMessage
        )
    }

    fun applyTo(existing: SleepSettings): SleepSettings {
        val clean = sanitized()
        return existing.copy(
            scheduleEnabled = clean.scheduleEnabled,
            startHour = clean.startHour,
            startMinute = clean.startMinute,
            durationMinutes = clean.durationMinutes,
            enabledDays = DayOfWeekMask.fromMask(clean.enabledDaysMask),
            preWarningMinutes = clean.preWarningMinutes,
            reminderMessage = clean.reminderMessage
        ).sanitized()
    }

    companion object {
        fun fromSleepSettings(
            settings: SleepSettings,
            updatedAtMs: Long,
            sourceDeviceId: String
        ): NightSchedulePayload {
            val clean = settings.sanitized()
            return NightSchedulePayload(
                updatedAtMs = updatedAtMs.coerceAtLeast(0L),
                sourceDeviceId = sourceDeviceId,
                scheduleEnabled = clean.scheduleEnabled,
                startHour = clean.startHour,
                startMinute = clean.startMinute,
                durationMinutes = clean.durationMinutes,
                enabledDaysMask = DayOfWeekMask.toMask(clean.enabledDays),
                preWarningMinutes = clean.preWarningMinutes,
                reminderMessage = clean.reminderMessage
            )
        }
    }
}

data class AudioPrefsPayload(
    val updatedAtMs: Long,
    val sourceDeviceId: String,
    val reminderMode: String,
    val musicVolumePercent: Int,
    val autoMuteOnLock: Boolean
) {
    fun toReminderMode(): ReminderMode = ReminderMode.fromNameOrDefault(reminderMode)

    fun sanitized(): AudioPrefsPayload {
        val mode = toReminderMode()
        val cleanVolume = if (musicVolumePercent in SleepSettings.MIN_MUSIC_VOLUME_PERCENT..SleepSettings.MAX_MUSIC_VOLUME_PERCENT) {
            musicVolumePercent
        } else {
            SleepSettings.DEFAULT_MUSIC_VOLUME_PERCENT
        }
        return copy(
            updatedAtMs = updatedAtMs.coerceAtLeast(0L),
            reminderMode = mode.name,
            musicVolumePercent = cleanVolume
        )
    }

    fun applyTo(existing: SleepSettings): SleepSettings {
        val clean = sanitized()
        return existing.copy(
            reminderMode = clean.toReminderMode(),
            musicVolumePercent = clean.musicVolumePercent,
            autoMuteOnLock = clean.autoMuteOnLock
        ).sanitized()
    }

    companion object {
        fun fromSleepSettings(
            settings: SleepSettings,
            updatedAtMs: Long,
            sourceDeviceId: String
        ): AudioPrefsPayload {
            val clean = settings.sanitized()
            return AudioPrefsPayload(
                updatedAtMs = updatedAtMs.coerceAtLeast(0L),
                sourceDeviceId = sourceDeviceId,
                reminderMode = clean.reminderMode.name,
                musicVolumePercent = clean.musicVolumePercent,
                autoMuteOnLock = clean.autoMuteOnLock
            )
        }
    }
}

data class WorkGuardPayload(
    val updatedAtMs: Long,
    val sourceDeviceId: String,
    val enabled: Boolean,
    val workStartHour: Int = WorkGuardSettings.DEFAULT_WORK_START_HOUR,
    val workStartMinute: Int = WorkGuardSettings.DEFAULT_WORK_START_MINUTE,
    val workEndHour: Int = WorkGuardSettings.DEFAULT_WORK_END_HOUR,
    val workEndMinute: Int = WorkGuardSettings.DEFAULT_WORK_END_MINUTE,
    val workDaysMask: Int = DayOfWeekMask.WEEKDAYS,
    val eyeIntervalMinutes: Int,
    val eyeDurationSeconds: Int,
    val sedentaryMultiplier: Int,
    val sedentaryBreakMinutes: Int
) {
    fun sanitized(): WorkGuardPayload {
        return copy(
            updatedAtMs = updatedAtMs.coerceAtLeast(0L),
            workStartHour = WorkGuardSettings.DEFAULT_WORK_START_HOUR,
            workStartMinute = WorkGuardSettings.DEFAULT_WORK_START_MINUTE,
            workEndHour = WorkGuardSettings.DEFAULT_WORK_END_HOUR,
            workEndMinute = WorkGuardSettings.DEFAULT_WORK_END_MINUTE,
            workDaysMask = DayOfWeekMask.WEEKDAYS,
            eyeIntervalMinutes = eyeIntervalMinutes.coerceIn(
                WorkGuardSettings.MIN_EYE_INTERVAL_MINUTES,
                WorkGuardSettings.MAX_EYE_INTERVAL_MINUTES
            ),
            eyeDurationSeconds = eyeDurationSeconds.coerceIn(
                WorkGuardSettings.MIN_EYE_DURATION_SECONDS,
                WorkGuardSettings.MAX_EYE_DURATION_SECONDS
            ),
            sedentaryMultiplier = sedentaryMultiplier.coerceIn(
                WorkGuardSettings.MIN_SEDENTARY_MULTIPLIER,
                WorkGuardSettings.MAX_SEDENTARY_MULTIPLIER
            ),
            sedentaryBreakMinutes = sedentaryBreakMinutes.coerceIn(
                WorkGuardSettings.MIN_SEDENTARY_BREAK_MINUTES,
                WorkGuardSettings.MAX_SEDENTARY_BREAK_MINUTES
            )
        )
    }

    /**
     * 比較可跨裝置同步的有效久坐／護眼欄位是否一致（忽略 5 個已棄用的工作時段欄位）。
     */
    fun hasSameSyncSettings(other: WorkGuardPayload): Boolean {
        val a = sanitized()
        val b = other.sanitized()
        return a.enabled == b.enabled &&
            a.eyeIntervalMinutes == b.eyeIntervalMinutes &&
            a.eyeDurationSeconds == b.eyeDurationSeconds &&
            a.sedentaryMultiplier == b.sedentaryMultiplier &&
            a.sedentaryBreakMinutes == b.sedentaryBreakMinutes
    }

    override fun equals(other: Any?): Boolean {
        if (this === other) return true
        if (other !is WorkGuardPayload) return false
        return updatedAtMs == other.updatedAtMs &&
            sourceDeviceId == other.sourceDeviceId &&
            enabled == other.enabled &&
            eyeIntervalMinutes == other.eyeIntervalMinutes &&
            eyeDurationSeconds == other.eyeDurationSeconds &&
            sedentaryMultiplier == other.sedentaryMultiplier &&
            sedentaryBreakMinutes == other.sedentaryBreakMinutes
    }

    override fun hashCode(): Int {
        var result = updatedAtMs.hashCode()
        result = 31 * result + sourceDeviceId.hashCode()
        result = 31 * result + enabled.hashCode()
        result = 31 * result + eyeIntervalMinutes
        result = 31 * result + eyeDurationSeconds
        result = 31 * result + sedentaryMultiplier
        result = 31 * result + sedentaryBreakMinutes
        return result
    }

    /**
     * 套用可跨機同步的自動偵測總開關與久坐／護眼參數，忽略 5 個舊工作時段欄位並保留本機感測器設定。
     */
    fun applyTo(existing: WorkGuardSettings): WorkGuardSettings {
        val clean = sanitized()
        return existing.copy(
            enabled = clean.enabled,
            eyeIntervalMinutes = clean.eyeIntervalMinutes,
            eyeDurationSeconds = clean.eyeDurationSeconds,
            sedentaryMultiplier = clean.sedentaryMultiplier,
            sedentaryBreakMinutes = clean.sedentaryBreakMinutes
        ).sanitized()
    }

    companion object {
        fun fromWorkGuardSettings(
            settings: WorkGuardSettings,
            updatedAtMs: Long,
            sourceDeviceId: String
        ): WorkGuardPayload {
            val clean = settings.sanitized()
            return WorkGuardPayload(
                updatedAtMs = updatedAtMs.coerceAtLeast(0L),
                sourceDeviceId = sourceDeviceId,
                enabled = clean.enabled,
                workStartHour = WorkGuardSettings.DEFAULT_WORK_START_HOUR,
                workStartMinute = WorkGuardSettings.DEFAULT_WORK_START_MINUTE,
                workEndHour = WorkGuardSettings.DEFAULT_WORK_END_HOUR,
                workEndMinute = WorkGuardSettings.DEFAULT_WORK_END_MINUTE,
                workDaysMask = DayOfWeekMask.WEEKDAYS,
                eyeIntervalMinutes = clean.eyeIntervalMinutes,
                eyeDurationSeconds = clean.eyeDurationSeconds,
                sedentaryMultiplier = clean.sedentaryMultiplier,
                sedentaryBreakMinutes = clean.sedentaryBreakMinutes
            )
        }
    }
}

data class StatePayload(
    val deviceId: String,
    val deviceName: String,
    val sentAtMs: Long,
    val flags: SyncFlags,
    val activeScheduledLockEndMs: Long = 0L,
    val nightSchedule: NightSchedulePayload? = null,
    val audioPrefs: AudioPrefsPayload? = null,
    val workGuard: WorkGuardPayload? = null,
    val rejectedNightLockActive: Boolean = false
)

data class SyncAckPayload(
    val deviceId: String,
    val acceptedCategories: List<String>,
    val rejectedNightLockActive: Boolean,
    val activeScheduledLockEndMs: Long
)

data class ActivityResetPayload(
    val deviceId: String,
    val eventId: String,
    val reason: String,
    val occurredAtMs: Long,
    val flags: SyncFlags
)

data class LockAlignPayload(
    val deviceId: String,
    val activeScheduledLockEndMs: Long,
    val reminderMessage: String,
    val windowRange: String,
    val flags: SyncFlags
)

data class UnpairPayload(
    val deviceId: String,
    val reason: String
)

data class PingPongPayload(
    val deviceId: String,
    val sentAtMs: Long
)

data class ErrorPayload(
    val code: String,
    val message: String
)

/**
 * 本機同步狀態值模型（供 [SyncConflictResolver] 合併與持久化層轉換）。
 * 注意：永久 shared masterKey 絕不放在此純領域資料模型中，由平台 Keystore / DPAPI 獨立管理。
 */
data class SyncLocalSettings(
    val deviceId: String = "",
    val deviceName: String = "",
    val paired: Boolean = false,
    val peerDeviceId: String = "",
    val peerDeviceName: String = "",
    val peerLastIp: String = "",
    val peerLastPort: Int = SyncProtocol.DEFAULT_TCP_PORT,
    val flags: SyncFlags = SyncFlags(),
    val nightUpdatedAtMs: Long = 0L,
    val nightSourceDeviceId: String = "",
    val audioUpdatedAtMs: Long = 0L,
    val audioSourceDeviceId: String = "",
    val workUpdatedAtMs: Long = 0L,
    val workSourceDeviceId: String = "",
    val lastSyncEpochMs: Long = 0L,
    val alignedLockEndEpochMs: Long = 0L,
    val deferredNightSchedule: NightSchedulePayload? = null
)

/**
 * 解析自 Windows QR Code URI（`SE1|...`）的配對資料。
 */
data class QrPairPayload(
    val ipv4: String,
    val port: Int,
    val sessionIdHex: String,
    val tempPairKey: ByteArray,
    val expiresEpochSec: Long
) {
    override fun equals(other: Any?): Boolean {
        if (this === other) return true
        if (other !is QrPairPayload) return false
        return ipv4 == other.ipv4 &&
            port == other.port &&
            sessionIdHex == other.sessionIdHex &&
            tempPairKey.contentEquals(other.tempPairKey) &&
            expiresEpochSec == other.expiresEpochSec
    }

    override fun hashCode(): Int {
        var result = ipv4.hashCode()
        result = 31 * result + port
        result = 31 * result + sessionIdHex.hashCode()
        result = 31 * result + tempPairKey.contentHashCode()
        result = 31 * result + expiresEpochSec.hashCode()
        return result
    }

    override fun toString(): String {
        // 避免將一次性配對密鑰輸出至日誌或除錯訊息
        return "QrPairPayload(ipv4=$ipv4, port=$port, sessionIdHex=$sessionIdHex, tempPairKey=[REDACTED], expiresEpochSec=$expiresEpochSec)"
    }
}
