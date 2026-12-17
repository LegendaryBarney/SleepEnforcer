package com.sleepenforcer.android.engine

import com.sleepenforcer.domain.SleepGuardState
import com.sleepenforcer.domain.SleepSettings

enum class TriggerSource {
    APP_START,
    SETTINGS_SAVED,
    ALARM_TRIGGERED,
    BOOT_RECOVERY,
    ACCESSIBILITY_CONNECTED,
    PERIODIC_TICK,
    TEST_STARTED,
    MANUAL_REFRESH
}

/**
 * 執行期守護狀態不可變快照，供 Compose UI、AccessibilityService、FGS 與 LockOverlayActivity 訂閱。
 */
data class LockRuntimeSnapshot(
    val guardState: SleepGuardState,
    val settings: SleepSettings,
    val accessibilityServiceConnected: Boolean,
    val lastUpdatedEpochMs: Long,
    val testCompletedEventId: Long = 0L
) {
    val isLocked: Boolean
        get() = guardState.isLocked

    val isTestMode: Boolean
        get() = guardState.isTestMode
}

/**
 * 由 T4 守護引擎（AccessibilityService / LockEnforcerService / LockOverlayActivity）註冊之副作用委派。
 * 保持協調層與覆蓋視窗／前景服務層單向解耦。
 */
interface LockEnforcementDelegate {
    fun onLockActive(snapshot: LockRuntimeSnapshot, triggerSource: TriggerSource)
    fun onLockReleased(snapshot: LockRuntimeSnapshot)
}
