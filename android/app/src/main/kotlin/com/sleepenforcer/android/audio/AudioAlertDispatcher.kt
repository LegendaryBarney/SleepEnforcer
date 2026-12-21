package com.sleepenforcer.android.audio

import com.sleepenforcer.android.engine.TriggerSource
import com.sleepenforcer.domain.MelodyKind
import com.sleepenforcer.domain.SleepSettings
import com.sleepenforcer.domain.WarningEvent

/**
 * 睡前預警音訊／通知路由分派器（純邏輯封裝，便於協調中樞共用與純 JVM 單元測試覆蓋）。
 */
internal class AudioAlertDispatcher(
    private val melodyPlayer: SleepMelodyPlayer,
    private val startForegroundMelodyService: (MelodyKind, Int) -> Boolean,
    private val showPreWarningNotification: (WarningEvent) -> Boolean
) {
    fun dispatchPreWarning(
        settings: SleepSettings,
        warning: WarningEvent,
        triggerSource: TriggerSource
    ) {
        val clean = settings.sanitized()
        val mode = clean.reminderMode
        val kind = warning.kind.toMelodyKind()

        if (mode.shouldPlayAudio(clean.scheduleEnabled, clean.preWarningMinutes)) {
            val startedViaFgs = if (triggerSource == TriggerSource.ALARM_TRIGGERED) {
                startForegroundMelodyService(kind, clean.musicVolumePercent)
            } else {
                false
            }
            if (!startedViaFgs) {
                melodyPlayer.play(
                    kind = kind,
                    volumePercent = clean.musicVolumePercent,
                    skipIfInCall = true
                )
            }
        }

        if (mode.shouldShowNotification(clean.scheduleEnabled, clean.preWarningMinutes)) {
            showPreWarningNotification(warning)
        }
    }

    fun onEnterLock() {
        melodyPlayer.stop()
    }
}
