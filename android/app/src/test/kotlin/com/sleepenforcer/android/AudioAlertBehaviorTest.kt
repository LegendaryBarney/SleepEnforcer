package com.sleepenforcer.android

import android.media.AudioManager
import com.sleepenforcer.android.audio.AudioAlertDispatcher
import com.sleepenforcer.android.audio.CallStateChecker
import com.sleepenforcer.android.audio.SleepMelodyPlayer
import com.sleepenforcer.android.engine.TriggerSource
import com.sleepenforcer.android.guard.DynamicWhitelistResolver
import com.sleepenforcer.domain.MelodyKind
import com.sleepenforcer.domain.ReminderMode
import com.sleepenforcer.domain.SleepSettings
import com.sleepenforcer.domain.WarningEvent
import com.sleepenforcer.domain.WarningKind
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.time.LocalDateTime

class AudioAlertBehaviorTest {

    private class FakeSleepMelodyPlayer(
        private val callStateChecker: CallStateChecker = CallStateChecker { false }
    ) : SleepMelodyPlayer {
        private val _isPlaying = MutableStateFlow(false)
        override val isPlaying: StateFlow<Boolean> = _isPlaying

        val playedRequests = mutableListOf<Pair<MelodyKind, Int>>()
        var stopCalls: Int = 0

        override fun play(
            kind: MelodyKind,
            volumePercent: Int,
            skipIfInCall: Boolean,
            onFinished: (() -> Unit)?
        ): Boolean {
            if (skipIfInCall && callStateChecker.isInCallOrRinging()) {
                return false
            }
            playedRequests += (kind to volumePercent)
            _isPlaying.value = true
            return true
        }

        override fun stop() {
            stopCalls++
            _isPlaying.value = false
        }
    }

    private val primaryWarning = WarningEvent(
        kind = WarningKind.PRIMARY,
        targetLockStart = LocalDateTime.of(2026, 12, 22, 1, 30),
        remainingMinutes = 5
    )

    private val finalOneMinuteWarning = WarningEvent(
        kind = WarningKind.FINAL_ONE_MINUTE,
        targetLockStart = LocalDateTime.of(2026, 12, 22, 1, 30),
        remainingMinutes = 1
    )

    @Test
    fun audioOnlyModePlaysMelodyAndNeverEmitsNotification() {
        val player = FakeSleepMelodyPlayer()
        val fgsStarts = mutableListOf<Pair<MelodyKind, Int>>()
        val notifications = mutableListOf<WarningEvent>()
        val dispatcher = AudioAlertDispatcher(
            melodyPlayer = player,
            startForegroundMelodyService = { kind, vol ->
                fgsStarts += (kind to vol)
                true
            },
            showPreWarningNotification = { event ->
                notifications += event
                true
            }
        )

        val settings = SleepSettings(
            scheduleEnabled = true,
            preWarningMinutes = 5,
            reminderMode = ReminderMode.AudioOnly,
            musicVolumePercent = 70
        )

        dispatcher.dispatchPreWarning(settings, primaryWarning, TriggerSource.MANUAL_REFRESH)
        dispatcher.dispatchPreWarning(settings, finalOneMinuteWarning, TriggerSource.MANUAL_REFRESH)

        assertEquals(
            listOf(MelodyKind.PRIMARY to 70, MelodyKind.FINAL_ONE_MINUTE to 70),
            player.playedRequests
        )
        assertTrue("AudioOnly must never emit system notification", notifications.isEmpty())
        assertTrue(fgsStarts.isEmpty())
    }

    @Test
    fun audioAndNotificationModeTriggersBothAudioAndNotification() {
        val player = FakeSleepMelodyPlayer()
        val notifications = mutableListOf<WarningEvent>()
        val dispatcher = AudioAlertDispatcher(
            melodyPlayer = player,
            startForegroundMelodyService = { _, _ -> false },
            showPreWarningNotification = { event ->
                notifications += event
                true
            }
        )

        val settings = SleepSettings(
            scheduleEnabled = true,
            preWarningMinutes = 10,
            reminderMode = ReminderMode.AudioAndNotification,
            musicVolumePercent = 55
        )

        dispatcher.dispatchPreWarning(settings, primaryWarning, TriggerSource.MANUAL_REFRESH)
        assertEquals(listOf(MelodyKind.PRIMARY to 55), player.playedRequests)
        assertEquals(listOf(primaryWarning), notifications)
    }

    @Test
    fun notificationOnlyModeEmitsNotificationWithoutPlayingAnyAudio() {
        val player = FakeSleepMelodyPlayer()
        val fgsStarts = mutableListOf<Pair<MelodyKind, Int>>()
        val notifications = mutableListOf<WarningEvent>()
        val dispatcher = AudioAlertDispatcher(
            melodyPlayer = player,
            startForegroundMelodyService = { kind, vol ->
                fgsStarts += (kind to vol)
                true
            },
            showPreWarningNotification = { event ->
                notifications += event
                true
            }
        )

        val settings = SleepSettings(
            scheduleEnabled = true,
            preWarningMinutes = 15,
            reminderMode = ReminderMode.NotificationOnly,
            musicVolumePercent = 80
        )

        dispatcher.dispatchPreWarning(settings, primaryWarning, TriggerSource.ALARM_TRIGGERED)
        assertTrue("NotificationOnly must not play audio", player.playedRequests.isEmpty())
        assertTrue("NotificationOnly must not start melody FGS", fgsStarts.isEmpty())
        assertEquals(listOf(primaryWarning), notifications)
    }

    @Test
    fun alarmTriggeredPrefersForegroundMelodyServiceAndFallsBackSafelyWhenRestricted() {
        val player = FakeSleepMelodyPlayer()
        val fgsStarts = mutableListOf<Pair<MelodyKind, Int>>()
        var allowFgs = true
        val dispatcher = AudioAlertDispatcher(
            melodyPlayer = player,
            startForegroundMelodyService = { kind, vol ->
                fgsStarts += (kind to vol)
                allowFgs
            },
            showPreWarningNotification = { true }
        )

        val settings = SleepSettings(
            scheduleEnabled = true,
            preWarningMinutes = 5,
            reminderMode = ReminderMode.AudioOnly,
            musicVolumePercent = 65
        )

        // 背景 FGS 允許時，委派 FGS 承載播放，不重複直接播
        dispatcher.dispatchPreWarning(settings, primaryWarning, TriggerSource.ALARM_TRIGGERED)
        assertEquals(listOf(MelodyKind.PRIMARY to 65), fgsStarts)
        assertTrue(player.playedRequests.isEmpty())

        // 背景 FGS 受限回傳 false 時，安全降級直接呼叫播放器
        allowFgs = false
        dispatcher.dispatchPreWarning(settings, finalOneMinuteWarning, TriggerSource.ALARM_TRIGGERED)
        assertEquals(listOf(MelodyKind.FINAL_ONE_MINUTE to 65), player.playedRequests)
    }

    @Test
    fun inCallOrRingingModeCoversCallScreeningAndSkipsMelodyPlayback() {
        assertTrue(DynamicWhitelistResolver.isCallOrRingingAudioMode(AudioManager.MODE_RINGTONE))
        assertTrue(DynamicWhitelistResolver.isCallOrRingingAudioMode(AudioManager.MODE_IN_CALL))
        assertTrue(DynamicWhitelistResolver.isCallOrRingingAudioMode(AudioManager.MODE_IN_COMMUNICATION))
        assertTrue(DynamicWhitelistResolver.isCallOrRingingAudioMode(AudioManager.MODE_CALL_SCREENING))
        assertFalse(DynamicWhitelistResolver.isCallOrRingingAudioMode(AudioManager.MODE_NORMAL))

        val inCallPlayer = FakeSleepMelodyPlayer(callStateChecker = CallStateChecker { true })
        val started = inCallPlayer.play(MelodyKind.PRIMARY, 60, skipIfInCall = true)
        assertFalse("Playback must be skipped while in call or ringing", started)
        assertFalse(inCallPlayer.isPlaying.value)
        assertTrue(inCallPlayer.playedRequests.isEmpty())
    }

    @Test
    fun enteringLockImmediatelyStopsAnyPlayingMelody() {
        val player = FakeSleepMelodyPlayer()
        val dispatcher = AudioAlertDispatcher(
            melodyPlayer = player,
            startForegroundMelodyService = { _, _ -> false },
            showPreWarningNotification = { true }
        )

        val settings = SleepSettings(
            scheduleEnabled = true,
            preWarningMinutes = 5,
            reminderMode = ReminderMode.AudioOnly,
            musicVolumePercent = 60
        )

        dispatcher.dispatchPreWarning(settings, primaryWarning, TriggerSource.MANUAL_REFRESH)
        assertTrue(player.isPlaying.value)

        dispatcher.onEnterLock()
        assertEquals(1, player.stopCalls)
        assertFalse(player.isPlaying.value)
    }

    @Test
    fun disabledScheduleOrZeroPreWarningSuppressesBothAudioAndNotification() {
        val player = FakeSleepMelodyPlayer()
        val notifications = mutableListOf<WarningEvent>()
        val dispatcher = AudioAlertDispatcher(
            melodyPlayer = player,
            startForegroundMelodyService = { _, _ -> true },
            showPreWarningNotification = { event ->
                notifications += event
                true
            }
        )

        dispatcher.dispatchPreWarning(
            SleepSettings(scheduleEnabled = false, preWarningMinutes = 5, reminderMode = ReminderMode.AudioAndNotification),
            primaryWarning,
            TriggerSource.MANUAL_REFRESH
        )
        dispatcher.dispatchPreWarning(
            SleepSettings(scheduleEnabled = true, preWarningMinutes = 0, reminderMode = ReminderMode.AudioAndNotification),
            primaryWarning,
            TriggerSource.MANUAL_REFRESH
        )

        assertTrue(player.playedRequests.isEmpty())
        assertTrue(notifications.isEmpty())
    }
}
