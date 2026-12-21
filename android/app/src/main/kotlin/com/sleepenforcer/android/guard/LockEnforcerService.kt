package com.sleepenforcer.android.guard

import android.app.ForegroundServiceStartNotAllowedException
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.os.IBinder
import android.provider.Settings
import android.view.WindowManager
import androidx.core.content.ContextCompat
import com.sleepenforcer.android.engine.LockRuntimeSnapshot
import com.sleepenforcer.android.engine.SleepEngineCoordinator
import com.sleepenforcer.android.engine.TriggerSource
import com.sleepenforcer.android.platform.NotificationHelper
import com.sleepenforcer.domain.MelodyKind
import com.sleepenforcer.domain.SleepGuardState
import com.sleepenforcer.domain.SleepMelodySynthesizer
import com.sleepenforcer.domain.SleepSettings
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import java.time.Instant
import java.time.LocalDateTime

/**
 * Android 16/17 合規之 specialUse 前景守護服務（常駐倒數通知 ＋ 備援覆蓋層 ＋ 獨立到期看門狗 #2）。
 * - 透過 startSafely() 捕獲 ForegroundServiceStartNotAllowedException，在背景受限時安全降級不閃退。
 * - 僅於無障礙服務尚未連線且具 SYSTEM_ALERT_WINDOW 權限時掛載 TYPE_APPLICATION_OVERLAY 備援層。
 */
class LockEnforcerService : Service() {

    private val serviceScope = CoroutineScope(SupervisorJob() + Dispatchers.Default)

    private lateinit var coordinator: SleepEngineCoordinator
    private lateinit var fallbackShield: OverlayShieldController

    private var watchdogJob: Job? = null
    private var melodyTimeoutJob: Job? = null
    private var lastNotificationKey: String? = null

    override fun onCreate() {
        super.onCreate()
        coordinator = SleepEngineCoordinator.getInstance(applicationContext)
        fallbackShield = OverlayShieldController(
            windowContext = this,
            windowType = WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY
        )
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        val snapshot = coordinator.runtimeSnapshot.value
        val isActivelyLocked = snapshot.isLocked && !isSnapshotExpiredNow(snapshot)

        if (intent?.action == ACTION_PLAY_BEDTIME_MELODY && !isActivelyLocked) {
            return handleBedtimeMelodyStart(intent)
        }

        melodyTimeoutJob?.cancel()
        melodyTimeoutJob = null

        val model = OverlayDisplayModel.fromSnapshot(snapshot)
        val notification = coordinator.notificationHelper.buildLockGuardNotification(
            countdownHms = model.countdownHms,
            isTestMode = model.isTestMode,
            windowRange = snapshot.settings.formatWindowRange()
        )

        try {
            startForeground(
                NotificationHelper.NOTIF_ID_LOCK_ACTIVE,
                notification,
                ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE
            )
            lastNotificationKey = "${model.isTestMode}:${model.countdownHms}"
        } catch (_: ForegroundServiceStartNotAllowedException) {
            stopSelf()
            return START_NOT_STICKY
        } catch (_: SecurityException) {
            stopSelf()
            return START_NOT_STICKY
        } catch (_: IllegalStateException) {
            stopSelf()
            return START_NOT_STICKY
        }

        if (!isActivelyLocked) {
            releaseAndStop()
            return START_NOT_STICKY
        }

        // Android 17 前景保底：前景服務確立後補確認媒體靜音已生效
        coordinator.ensureLockMuteAppliedIfNeeded()

        updateFallbackShield(snapshot, model)
        ensureWatchdogRunning()
        return START_NOT_STICKY
    }

    private fun handleBedtimeMelodyStart(intent: Intent): Int {
        val kindName = intent.getStringExtra(EXTRA_MELODY_KIND)
        val kind = runCatching { MelodyKind.valueOf(kindName.orEmpty()) }
            .getOrDefault(MelodyKind.PRIMARY)
        val volumePercent = intent.getIntExtra(
            EXTRA_VOLUME_PERCENT,
            SleepSettings.DEFAULT_MUSIC_VOLUME_PERCENT
        )

        val notification = coordinator.notificationHelper.buildBedtimeMelodyNotification(kind)
        try {
            startForeground(
                NotificationHelper.NOTIF_ID_LOCK_ACTIVE,
                notification,
                ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE
            )
        } catch (_: ForegroundServiceStartNotAllowedException) {
            stopSelf()
            return START_NOT_STICKY
        } catch (_: SecurityException) {
            stopSelf()
            return START_NOT_STICKY
        } catch (_: IllegalStateException) {
            stopSelf()
            return START_NOT_STICKY
        }

        val started = coordinator.playBedtimeMelodyFromForegroundService(
            kind = kind,
            volumePercent = volumePercent
        ) {
            serviceScope.launch {
                if (!coordinator.runtimeSnapshot.value.isLocked) {
                    releaseAndStop()
                }
            }
        }

        if (!started) {
            if (!coordinator.runtimeSnapshot.value.isLocked) {
                releaseAndStop()
            }
            return START_NOT_STICKY
        }

        melodyTimeoutJob?.cancel()
        val timeoutMs = ((SleepMelodySynthesizer.durationSeconds(kind) + 2.5) * 1_000.0).toLong()
        melodyTimeoutJob = serviceScope.launch {
            delay(timeoutMs)
            if (!coordinator.runtimeSnapshot.value.isLocked &&
                !coordinator.isMelodyPreviewPlaying.value
            ) {
                releaseAndStop()
            }
        }

        return START_NOT_STICKY
    }

    private fun ensureWatchdogRunning() {
        if (watchdogJob?.isActive == true) {
            return
        }
        watchdogJob = serviceScope.launch {
            while (isActive) {
                delay(WATCHDOG_INTERVAL_MS)
                val updated = coordinator.evaluateNow(TriggerSource.PERIODIC_TICK)
                if (!updated.isLocked || isSnapshotExpiredNow(updated)) {
                    releaseAndStop()
                    break
                }

                val model = OverlayDisplayModel.fromSnapshot(updated)
                val notifKey = "${model.isTestMode}:${model.countdownHms}"
                if (notifKey != lastNotificationKey) {
                    lastNotificationKey = notifKey
                    coordinator.notificationHelper.updateLockGuardNotification(
                        countdownHms = model.countdownHms,
                        isTestMode = model.isTestMode,
                        windowRange = updated.settings.formatWindowRange()
                    )
                }

                updateFallbackShield(updated, model)
            }
        }
    }

    private fun updateFallbackShield(
        snapshot: LockRuntimeSnapshot,
        model: OverlayDisplayModel
    ) {
        val inCallOrRinging = DynamicWhitelistResolver.isAudioInCallOrRinging(this) ||
            DynamicWhitelistResolver.isTelecomInCallSafely(this)
        val keyguardLocked = DynamicWhitelistResolver.isDeviceKeyguardLocked(this)

        val needFallback = !snapshot.accessibilityServiceConnected &&
            Settings.canDrawOverlays(this) &&
            !inCallOrRinging &&
            !keyguardLocked

        if (needFallback) {
            fallbackShield.showOrUpdate(model)
        } else {
            fallbackShield.temporarilyHide()
        }
    }

    private fun isSnapshotExpiredNow(snapshot: LockRuntimeSnapshot): Boolean {
        return when (val state = snapshot.guardState) {
            is SleepGuardState.ScheduledLock -> !LocalDateTime.now().isBefore(state.windowEnd)
            is SleepGuardState.TestLock -> !Instant.now().isBefore(state.endInstant)
            else -> true
        }
    }

    private fun releaseAndStop() {
        watchdogJob?.cancel()
        watchdogJob = null
        melodyTimeoutJob?.cancel()
        melodyTimeoutJob = null
        fallbackShield.detach()
        runCatching { stopForeground(STOP_FOREGROUND_REMOVE) }
        stopSelf()
    }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onDestroy() {
        watchdogJob?.cancel()
        watchdogJob = null
        melodyTimeoutJob?.cancel()
        melodyTimeoutJob = null
        if (::fallbackShield.isInitialized) {
            fallbackShield.detach()
        }
        serviceScope.cancel()
        super.onDestroy()
    }

    companion object {
        private const val WATCHDOG_INTERVAL_MS = 500L
        private const val ACTION_START_OR_UPDATE = "com.sleepenforcer.android.action.START_LOCK_FGS"
        const val ACTION_PLAY_BEDTIME_MELODY = "com.sleepenforcer.android.action.PLAY_BEDTIME_MELODY"
        const val EXTRA_MELODY_KIND = "extra_melody_kind"
        const val EXTRA_VOLUME_PERCENT = "extra_volume_percent"

        /**
         * 安全啟動 specialUse 前景服務；若 Android 16/17 於背景或 BOOT_COMPLETED 場景拒絕啟動，
         * 捕獲 ForegroundServiceStartNotAllowedException 並安全降級交由 AccessibilityService 守護。
         */
        fun startSafely(context: Context): Boolean {
            val appContext = context.applicationContext
            val intent = Intent(appContext, LockEnforcerService::class.java).apply {
                action = ACTION_START_OR_UPDATE
            }
            return try {
                ContextCompat.startForegroundService(appContext, intent)
                true
            } catch (_: ForegroundServiceStartNotAllowedException) {
                false
            } catch (_: IllegalStateException) {
                false
            } catch (_: SecurityException) {
                false
            }
        }

        /**
         * 以既有靜默低優先通道承載背景 11s / 5.5s 睡前舒眠旋律播放（合規 Android 17 Background Audio Hardening）。
         * 若受背景 FGS 啟動限制則安全回傳 false，交由呼叫端降級處理。
         */
        fun startForBedtimeMelodySafely(
            context: Context,
            kind: MelodyKind,
            volumePercent: Int
        ): Boolean {
            val appContext = context.applicationContext
            val intent = Intent(appContext, LockEnforcerService::class.java).apply {
                action = ACTION_PLAY_BEDTIME_MELODY
                putExtra(EXTRA_MELODY_KIND, kind.name)
                putExtra(EXTRA_VOLUME_PERCENT, volumePercent)
            }
            return try {
                ContextCompat.startForegroundService(appContext, intent)
                true
            } catch (_: ForegroundServiceStartNotAllowedException) {
                false
            } catch (_: IllegalStateException) {
                false
            } catch (_: SecurityException) {
                false
            }
        }

        fun stopSafely(context: Context) {
            val appContext = context.applicationContext
            runCatching {
                appContext.stopService(Intent(appContext, LockEnforcerService::class.java))
            }
        }
    }
}
