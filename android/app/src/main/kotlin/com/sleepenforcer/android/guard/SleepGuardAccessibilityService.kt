package com.sleepenforcer.android.guard

import android.accessibilityservice.AccessibilityService
import android.app.KeyguardManager
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.os.PowerManager
import android.os.SystemClock
import android.view.KeyEvent
import android.view.WindowManager
import android.view.accessibility.AccessibilityEvent
import androidx.core.content.ContextCompat
import com.sleepenforcer.android.engine.LockRuntimeSnapshot
import com.sleepenforcer.android.engine.SleepEngineCoordinator
import com.sleepenforcer.android.engine.TriggerSource
import com.sleepenforcer.android.sync.SyncCoordinator
import com.sleepenforcer.android.work.WorkGuardCoordinator
import com.sleepenforcer.domain.ForegroundSnapshot
import com.sleepenforcer.domain.SafetyWhitelistPolicy
import com.sleepenforcer.domain.SleepGuardState
import com.sleepenforcer.domain.WhitelistReason
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import java.time.Instant
import java.time.LocalDateTime

/**
 * 強制睡眠守護主力防線（Android 16/17 系統自啟無障礙服務 ＋ 獨立到期看門狗 #1）。
 * - 100% 離線且 canRetrieveWindowContent="false"，僅讀取視窗套件名與類名。
 * - 重開機後由系統自動綁定啟動，無需 FGS 即可透過 TYPE_ACCESSIBILITY_OVERLAY 立即恢復鎖屏。
 * - 鎖定期間每 500ms 獨立檢查到期時間與通話／鎖屏狀態，1 秒內自動恢復或釋放。
 */
class SleepGuardAccessibilityService : AccessibilityService() {

    private val serviceScope = CoroutineScope(SupervisorJob() + Dispatchers.Default)

    private lateinit var coordinator: SleepEngineCoordinator
    private lateinit var shieldController: OverlayShieldController
    private lateinit var workGuardCoordinator: WorkGuardCoordinator
    private lateinit var syncCoordinator: SyncCoordinator

    private var watchdogJob: Job? = null
    private var screenReceiverRegistered: Boolean = false

    private val screenStateReceiver = object : BroadcastReceiver() {
        override fun onReceive(context: Context?, intent: Intent?) {
            if (!::workGuardCoordinator.isInitialized) return
            when (intent?.action) {
                Intent.ACTION_SCREEN_OFF -> {
                    workGuardCoordinator.onScreenStateChanged(
                        isInteractive = false,
                        isKeyguardLocked = true
                    )
                    if (::syncCoordinator.isInitialized) {
                        syncCoordinator.onScreenInteractiveChanged(false)
                    }
                }
                Intent.ACTION_SCREEN_ON -> {
                    val keyguardLocked = readKeyguardLocked()
                    workGuardCoordinator.onScreenStateChanged(
                        isInteractive = true,
                        isKeyguardLocked = keyguardLocked
                    )
                    if (::syncCoordinator.isInitialized) {
                        syncCoordinator.onScreenInteractiveChanged(true)
                    }
                }
                Intent.ACTION_USER_PRESENT -> {
                    val interactive = readInteractive()
                    workGuardCoordinator.onScreenStateChanged(
                        isInteractive = interactive,
                        isKeyguardLocked = false
                    )
                    if (::syncCoordinator.isInitialized) {
                        syncCoordinator.onScreenInteractiveChanged(interactive)
                    }
                }
            }
        }
    }

    @Volatile
    private var dynamicAllowedPackages: Set<String> = emptySet()

    @Volatile
    private var lastObservedPackage: String? = null

    @Volatile
    private var lastObservedClass: String? = null

    @Volatile
    private var currentlyAllowedBySafetyWhitelist: Boolean = false

    @Volatile
    private var lastLockActivityLaunchElapsedMs: Long = 0L

    override fun onServiceConnected() {
        super.onServiceConnected()
        coordinator = SleepEngineCoordinator.getInstance(applicationContext)
        shieldController = OverlayShieldController(
            windowContext = this,
            windowType = WindowManager.LayoutParams.TYPE_ACCESSIBILITY_OVERLAY
        )
        dynamicAllowedPackages = DynamicWhitelistResolver.resolveDynamicAllowedPackages(this)

        // 通知協調中樞無障礙已連線，會立即觸發排程評估（實現重開機零延遲恢復鎖定）
        coordinator.markAccessibilityConnected(true)

        // 掛載工作護眼／久坐協調器與動態亮屏廣播（關屏即停計時與感測器，絕不濫用 specialUse FGS）
        workGuardCoordinator = WorkGuardCoordinator.getInstance(applicationContext)
        syncCoordinator = SyncCoordinator.getInstance(applicationContext)
        workGuardCoordinator.attachAccessibilityOverlayContext(this)
        workGuardCoordinator.onScreenStateChanged(
            isInteractive = readInteractive(),
            isKeyguardLocked = readKeyguardLocked()
        )
        registerScreenStateReceiver()

        startStateObserver()
    }

    private fun startStateObserver() {
        serviceScope.launch {
            coordinator.runtimeSnapshot.collectLatest { snapshot ->
                applyEnforcement(snapshot)
                if (snapshot.isLocked) {
                    ensureWatchdogRunning()
                } else {
                    stopWatchdog()
                }
            }
        }
    }

    private fun ensureWatchdogRunning() {
        if (watchdogJob?.isActive == true) {
            return
        }
        watchdogJob = serviceScope.launch {
            while (isActive) {
                delay(WATCHDOG_INTERVAL_MS)
                val current = coordinator.runtimeSnapshot.value
                if (!current.isLocked) {
                    shieldController.detach()
                    currentlyAllowedBySafetyWhitelist = false
                    break
                }

                // 看門狗 #1：直接檢查結束時刻，避免任何計時偏差導致卡死
                if (isSnapshotExpiredNow(current)) {
                    shieldController.detach()
                    currentlyAllowedBySafetyWhitelist = false
                }

                val updated = coordinator.evaluateNow(TriggerSource.PERIODIC_TICK)
                applyEnforcement(updated)
                if (!updated.isLocked) {
                    break
                }
            }
        }
    }

    private fun stopWatchdog() {
        watchdogJob?.cancel()
        watchdogJob = null
    }

    override fun onAccessibilityEvent(event: AccessibilityEvent?) {
        if (event == null || !::coordinator.isInitialized) {
            return
        }
        val eventType = event.eventType
        if (eventType != AccessibilityEvent.TYPE_WINDOW_STATE_CHANGED &&
            eventType != AccessibilityEvent.TYPE_WINDOWS_CHANGED
        ) {
            return
        }

        val eventPackage = event.packageName?.toString()?.takeIf { it.isNotBlank() }
        val eventClass = event.className?.toString()?.takeIf { it.isNotBlank() }
        if (eventPackage != null) {
            lastObservedPackage = eventPackage
            if (eventType == AccessibilityEvent.TYPE_WINDOW_STATE_CHANGED || eventClass != null) {
                lastObservedClass = eventClass
            }
        }

        val snapshot = coordinator.runtimeSnapshot.value
        if (!snapshot.isLocked) {
            shieldController.detach()
            currentlyAllowedBySafetyWhitelist = false
            return
        }

        if (isSnapshotExpiredNow(snapshot)) {
            shieldController.detach()
            currentlyAllowedBySafetyWhitelist = false
            serviceScope.launch {
                coordinator.evaluateNow(TriggerSource.PERIODIC_TICK)
            }
            return
        }

        applyEnforcement(snapshot)
    }

    override fun onKeyEvent(event: KeyEvent?): Boolean {
        if (event == null || !::coordinator.isInitialized) {
            return super.onKeyEvent(event)
        }
        val snapshot = coordinator.runtimeSnapshot.value
        if (!snapshot.isLocked || isSnapshotExpiredNow(snapshot)) {
            return super.onKeyEvent(event)
        }
        if (currentlyAllowedBySafetyWhitelist) {
            return super.onKeyEvent(event)
        }

        if (event.keyCode == KeyEvent.KEYCODE_BACK ||
            event.keyCode == KeyEvent.KEYCODE_APP_SWITCH
        ) {
            return true
        }
        return super.onKeyEvent(event)
    }

    private fun applyEnforcement(snapshot: LockRuntimeSnapshot) {
        if (!::shieldController.isInitialized) {
            return
        }

        if (!snapshot.isLocked || isSnapshotExpiredNow(snapshot)) {
            currentlyAllowedBySafetyWhitelist = false
            shieldController.detach()
            return
        }

        val fgSnapshot = ForegroundSnapshot(
            packageName = lastObservedPackage,
            className = lastObservedClass,
            isAudioInCallOrRinging = DynamicWhitelistResolver.isAudioInCallOrRinging(this),
            isTelecomInCall = DynamicWhitelistResolver.isTelecomInCallSafely(this),
            isDeviceKeyguardLocked = DynamicWhitelistResolver.isDeviceKeyguardLocked(this),
            dynamicAllowedPackages = dynamicAllowedPackages
        )

        val decision = SafetyWhitelistPolicy.evaluate(fgSnapshot, packageName)

        if (decision.allowWithoutShield) {
            if (decision.reason == WhitelistReason.SELF_APP_LOCK_SCREEN) {
                // LockOverlayActivity 已承載前景鎖屏：仍攔截系統按鍵並收起重複覆蓋層
                currentlyAllowedBySafetyWhitelist = false
                shieldController.temporarilyHide()
            } else {
                // 來電、緊急撥號、系統鬧鐘或系統鎖屏：立即讓開所有覆蓋與按鍵攔截
                currentlyAllowedBySafetyWhitelist = true
                shieldController.temporarilyHide()
            }
            return
        }

        // 非白名單畫面（桌面、娛樂 App、通知欄下拉、Recents、主設定頁等）：立即黑屏攔截並拉回鎖屏
        currentlyAllowedBySafetyWhitelist = false
        shieldController.showOrUpdate(OverlayDisplayModel.fromSnapshot(snapshot))

        if (lastObservedPackage == SYSTEM_UI_PACKAGE) {
            runCatching { performGlobalAction(GLOBAL_ACTION_DISMISS_NOTIFICATION_SHADE) }
        }

        launchLockActivityThrottled()
    }

    private fun launchLockActivityThrottled() {
        val nowElapsed = SystemClock.elapsedRealtime()
        if (nowElapsed - lastLockActivityLaunchElapsedMs < LAUNCH_THROTTLE_MS) {
            return
        }
        lastLockActivityLaunchElapsedMs = nowElapsed
        LockOverlayActivity.launchSafely(this)
    }

    private fun isSnapshotExpiredNow(snapshot: LockRuntimeSnapshot): Boolean {
        return when (val state = snapshot.guardState) {
            is SleepGuardState.ScheduledLock -> !LocalDateTime.now().isBefore(state.windowEnd)
            is SleepGuardState.TestLock -> !Instant.now().isBefore(state.endInstant)
            else -> true
        }
    }

    override fun onInterrupt() {
        if (::shieldController.isInitialized) {
            shieldController.detach()
        }
    }

    override fun onUnbind(intent: android.content.Intent?): Boolean {
        cleanupResources()
        return super.onUnbind(intent)
    }

    override fun onDestroy() {
        cleanupResources()
        super.onDestroy()
    }

    private fun registerScreenStateReceiver() {
        if (screenReceiverRegistered) return
        val filter = IntentFilter().apply {
            addAction(Intent.ACTION_SCREEN_ON)
            addAction(Intent.ACTION_SCREEN_OFF)
            addAction(Intent.ACTION_USER_PRESENT)
        }
        val registered = runCatching {
            ContextCompat.registerReceiver(
                this,
                screenStateReceiver,
                filter,
                ContextCompat.RECEIVER_NOT_EXPORTED
            )
            true
        }.getOrDefault(false)
        screenReceiverRegistered = registered
    }

    private fun unregisterScreenStateReceiver() {
        if (!screenReceiverRegistered) return
        screenReceiverRegistered = false
        runCatching { unregisterReceiver(screenStateReceiver) }
    }

    private fun readInteractive(): Boolean {
        return runCatching {
            getSystemService(PowerManager::class.java)?.isInteractive ?: true
        }.getOrDefault(true)
    }

    private fun readKeyguardLocked(): Boolean {
        return runCatching {
            getSystemService(KeyguardManager::class.java)?.isKeyguardLocked ?: false
        }.getOrDefault(false)
    }

    private fun cleanupResources() {
        stopWatchdog()
        unregisterScreenStateReceiver()
        currentlyAllowedBySafetyWhitelist = false
        if (::workGuardCoordinator.isInitialized) {
            workGuardCoordinator.attachAccessibilityOverlayContext(null)
            workGuardCoordinator.onScreenStateChanged(isInteractive = false, isKeyguardLocked = true)
        }
        if (::shieldController.isInitialized) {
            shieldController.detach()
        }
        if (::coordinator.isInitialized) {
            coordinator.markAccessibilityConnected(false)
        }
        serviceScope.cancel()
    }

    companion object {
        private const val WATCHDOG_INTERVAL_MS = 500L
        private const val LAUNCH_THROTTLE_MS = 400L
        private const val SYSTEM_UI_PACKAGE = "com.android.systemui"
    }
}
