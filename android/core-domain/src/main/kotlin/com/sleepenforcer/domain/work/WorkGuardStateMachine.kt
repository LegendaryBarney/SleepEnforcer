package com.sleepenforcer.domain.work

import java.time.Duration
import java.time.Instant
import java.time.LocalDateTime

/**
 * Android 亮屏護眼與工作久坐守護狀態（對齊 design.md §7.2 B）。
 */
enum class WorkGuardState {
    Disabled,
    OutsideWorkHours,
    Working,
    EyeCareBanner,
    PreBreakWarning,
    SedentaryBreakLock,
    PreviewEyeCare,
    TestSedentaryBreak,
    YieldedToNightLock
}

/**
 * 久坐 15 秒測試結束原因。
 */
enum class WorkTestOutcome {
    None,
    NaturalTimeout,
    EmergencyUnlocked
}

/**
 * [WorkGuardStateMachine.tick] 回傳的不可變快照，供協調器與 Compose UI 渲染。
 */
data class WorkGuardSnapshot(
    val state: WorkGuardState,
    val previousState: WorkGuardState,
    val phaseRemaining: Duration,
    val timeUntilNextCycle: Duration,
    val timeUntilNextSedentaryBreak: Duration,
    val isNextCycleSedentaryBreak: Boolean,
    val completedEyeCycles: Int,
    val sedentaryMultiplier: Int,
    val sedentaryBreakMinutes: Int,
    val isScreenOffResting: Boolean,
    val isPreBreakBannerDismissed: Boolean,
    val isAllDayEyeCareOnlyMode: Boolean,
    val isRecentlyResetByRemote: Boolean,
    val remoteResetStatusText: String?,
    val shouldEmitEyeCareStartEvent: Boolean,
    val shouldEmitPreBreakWarningEvent: Boolean
) {
    val shouldShowBanner: Boolean
        get() = state == WorkGuardState.EyeCareBanner ||
            state == WorkGuardState.PreviewEyeCare ||
            (state == WorkGuardState.PreBreakWarning && !isPreBreakBannerDismissed)

    val shouldShowOverlay: Boolean
        get() = state == WorkGuardState.SedentaryBreakLock ||
            state == WorkGuardState.TestSedentaryBreak

    val isTestOrPreview: Boolean
        get() = state == WorkGuardState.PreviewEyeCare ||
            state == WorkGuardState.TestSedentaryBreak
}

/**
 * 純 Kotlin 亮屏護眼與工作久坐狀態機（零 Android 依賴）。
 *
 * 核心規則：
 * 1. 夜間睡眠鎖優先權永遠最高（isNightLockActive == true → 立即 YieldedToNightLock）。
 * 2. 僅在螢幕點亮且未鎖定（isInteractive && !isKeyguardLocked）時累積亮屏時間。
 * 3. 工作時段內執行護眼＋久坐整數倍大休息；開啟 allDayEyeCare 時，非工作時段仍監測亮屏護眼但不霸屏久坐。
 * 4. 關屏連續時間 >= eyeCareDurationSeconds 重置護眼計時；>= sedentaryBreakMinutes 一併重置久坐週期。
 * 5. 支援遠端活動重置（取消 30 秒預告、60 秒內顯示「已由電腦活動重置」）、預覽/測試與緊急解鎖。
 */
class WorkGuardStateMachine(
    initialSettings: WorkGuardSettings,
    localNow: LocalDateTime,
    nowInstant: Instant
) {
    private var settings: WorkGuardSettings = initialSettings.sanitized()
    private var workPolicy: WorkSchedulePolicy = settings.toWorkSchedulePolicy()

    private var _state: WorkGuardState
    private var lastLocalNow: LocalDateTime = localNow
    private var lastTickInstant: Instant = nowInstant

    private var workElapsed: Duration = Duration.ZERO
    private var completedEyeCycles: Int = 0
    private var phaseEndInstant: Instant = Instant.EPOCH
    private var screenOffElapsed: Duration = Duration.ZERO
    private var wasScreenActive: Boolean = true
    private var eyeCareResetForCurrentOff: Boolean = false
    private var sedentaryResetForCurrentOff: Boolean = false
    private var preBreakBannerDismissed: Boolean = false
    private var isAllDayEyeCareOnlyMode: Boolean = false

    private var lastRemoteResetInstant: Instant? = null
    private var preBreakWarningEmittedForCycle: Boolean = false
    private var eyeCareStartEmittedForCycle: Boolean = false
    private var _lastCompletedTestOutcome: WorkTestOutcome = WorkTestOutcome.None

    val state: WorkGuardState
        get() = _state

    val lastCompletedTestOutcome: WorkTestOutcome
        get() = _lastCompletedTestOutcome

    val currentWorkPolicy: WorkSchedulePolicy
        get() = workPolicy

    init {
        _state = determineBaseState(localNow)
        isAllDayEyeCareOnlyMode = isAllDayEyeCareOnly(localNow)
    }

    fun updateSettings(newSettings: WorkGuardSettings, localNow: LocalDateTime, nowInstant: Instant) {
        val next = newSettings.sanitized()
        val keyParamsChanged =
            next.eyeIntervalMinutes != settings.eyeIntervalMinutes ||
                next.eyeDurationSeconds != settings.eyeDurationSeconds ||
                next.sedentaryMultiplier != settings.sedentaryMultiplier ||
                next.sedentaryBreakMinutes != settings.sedentaryBreakMinutes

        settings = next
        workPolicy = settings.toWorkSchedulePolicy()
        lastLocalNow = localNow
        lastTickInstant = nowInstant

        if (_state == WorkGuardState.YieldedToNightLock) {
            isAllDayEyeCareOnlyMode = isAllDayEyeCareOnly(localNow)
            return
        }

        val inWorkWindow = isInWorkWindow(localNow)
        val eyeCareOnly = isAllDayEyeCareOnly(localNow)

        if (_state == WorkGuardState.PreviewEyeCare || _state == WorkGuardState.TestSedentaryBreak) {
            if (keyParamsChanged || (!inWorkWindow && !eyeCareOnly)) {
                resetWorkCycleState()
            }
            isAllDayEyeCareOnlyMode = eyeCareOnly
            return
        }

        val nextBase = determineBaseState(localNow)
        if (nextBase == WorkGuardState.Disabled || nextBase == WorkGuardState.OutsideWorkHours) {
            resetWorkCycleState()
            _state = nextBase
            isAllDayEyeCareOnlyMode = false
            return
        }

        // 由全天護眼切回工作時段，或由工作時段切至全天護眼，或核心參數變更時重新整理週期
        val modeChanged = eyeCareOnly != isAllDayEyeCareOnlyMode
        isAllDayEyeCareOnlyMode = eyeCareOnly
        if (_state == WorkGuardState.Disabled ||
            _state == WorkGuardState.OutsideWorkHours ||
            keyParamsChanged
        ) {
            resetWorkCycleState()
            _state = WorkGuardState.Working
        } else if (modeChanged && eyeCareOnly) {
            // 離開工作時段但維持全天護眼：取消久坐霸屏與預告，歸零久坐累計次數
            completedEyeCycles = 0
            preBreakBannerDismissed = false
            preBreakWarningEmittedForCycle = false
            if (_state == WorkGuardState.PreBreakWarning || _state == WorkGuardState.SedentaryBreakLock) {
                workElapsed = Duration.ZERO
                _state = WorkGuardState.Working
            }
        }
    }

    fun startEyeCarePreview(
        nowInstant: Instant,
        durationSeconds: Int = WorkGuardSettings.DEFAULT_EYE_CARE_PREVIEW_SECONDS
    ): Boolean {
        if (_state == WorkGuardState.YieldedToNightLock ||
            _state == WorkGuardState.SedentaryBreakLock ||
            _state == WorkGuardState.TestSedentaryBreak
        ) {
            return false
        }
        val clamped = clampPreviewOrTestSeconds(durationSeconds)
        phaseEndInstant = nowInstant.plusSeconds(clamped.toLong())
        lastTickInstant = nowInstant
        _state = WorkGuardState.PreviewEyeCare
        return true
    }

    fun startSedentaryBreakTest(
        nowInstant: Instant,
        durationSeconds: Int = WorkGuardSettings.DEFAULT_SEDENTARY_TEST_SECONDS
    ): Boolean {
        if (_state == WorkGuardState.YieldedToNightLock ||
            _state == WorkGuardState.SedentaryBreakLock
        ) {
            return false
        }
        val clamped = clampPreviewOrTestSeconds(durationSeconds)
        _lastCompletedTestOutcome = WorkTestOutcome.None
        phaseEndInstant = nowInstant.plusSeconds(clamped.toLong())
        lastTickInstant = nowInstant
        _state = WorkGuardState.TestSedentaryBreak
        return true
    }

    fun dismissCurrentBanner(nowInstant: Instant = lastTickInstant) {
        when (_state) {
            WorkGuardState.EyeCareBanner -> {
                if (!isAllDayEyeCareOnlyMode) {
                    completedEyeCycles++
                }
                workElapsed = Duration.ZERO
                preBreakBannerDismissed = false
                eyeCareStartEmittedForCycle = false
                preBreakWarningEmittedForCycle = false
                _state = WorkGuardState.Working
                lastTickInstant = nowInstant
            }

            WorkGuardState.PreviewEyeCare -> {
                _state = determineBaseState(lastLocalNow)
                lastTickInstant = nowInstant
            }

            WorkGuardState.PreBreakWarning -> {
                // 收起 30 秒預告提示絕不跳過接下來的久坐大休息
                preBreakBannerDismissed = true
            }

            else -> Unit
        }
    }

    fun completeEmergencyUnlock(nowInstant: Instant) {
        when (_state) {
            WorkGuardState.SedentaryBreakLock -> {
                resetWorkCycleState()
                _state = determineBaseState(lastLocalNow)
                lastTickInstant = nowInstant
            }

            WorkGuardState.TestSedentaryBreak -> {
                _lastCompletedTestOutcome = WorkTestOutcome.EmergencyUnlocked
                _state = determineBaseState(lastLocalNow)
                lastTickInstant = nowInstant
            }

            else -> Unit
        }
    }

    /**
     * 套用來自同區網配對電腦的活動重置事件。
     * 不解除正在進行的久坐霸屏、測試鎖或夜間睡眠鎖。
     */
    fun applyRemoteActivityReset(nowInstant: Instant): Boolean {
        if (!canAcceptActivityReset()) {
            return false
        }
        resetWorkCycleState()
        _state = WorkGuardState.Working
        lastRemoteResetInstant = nowInstant
        lastTickInstant = nowInstant
        return true
    }

    /**
     * 套用本機低耗電步數／定位移動偵測的活動重置事件。
     * 不解除正在進行的久坐霸屏、測試鎖或夜間睡眠鎖。
     */
    fun applyLocalActivityReset(nowInstant: Instant): Boolean {
        if (!canAcceptActivityReset()) {
            return false
        }
        resetWorkCycleState()
        _state = WorkGuardState.Working
        lastTickInstant = nowInstant
        return true
    }

    fun tick(
        localNow: LocalDateTime,
        nowInstant: Instant,
        isInteractive: Boolean,
        isKeyguardLocked: Boolean,
        isNightLockActive: Boolean
    ): WorkGuardSnapshot {
        val previousState = _state
        var delta = Duration.between(lastTickInstant, nowInstant)
        if (delta.isNegative) {
            delta = Duration.ZERO
        }

        lastLocalNow = localNow
        lastTickInstant = nowInstant

        val screenActive = isInteractive && !isKeyguardLocked
        val previousWasScreenActive = wasScreenActive
        wasScreenActive = screenActive

        val eyeDuration = Duration.ofSeconds(settings.eyeDurationSeconds.toLong())
        val sedentaryBreakDuration = Duration.ofMinutes(settings.sedentaryBreakMinutes.toLong())

        var emittedEyeCareStart = false
        var emittedPreBreakWarning = false

        // 優先權 1：夜間睡眠鎖永遠高於白天護眼與久坐
        if (isNightLockActive) {
            resetWorkCycleState()
            clearScreenOffTracking()
            _state = WorkGuardState.YieldedToNightLock
            isAllDayEyeCareOnlyMode = false
            return buildSnapshot(previousState, nowInstant, false, false)
        }

        // 離開夜間睡眠鎖：從零乾淨重算
        if (_state == WorkGuardState.YieldedToNightLock) {
            resetWorkCycleState()
            clearScreenOffTracking()
            isAllDayEyeCareOnlyMode = isAllDayEyeCareOnly(localNow)
            _state = determineBaseState(localNow)
            return buildSnapshot(previousState, nowInstant, false, false)
        }

        // 預覽／測試模式獨立於開關與工作時段運作（仍受夜間鎖優先壓制）
        if (_state == WorkGuardState.PreviewEyeCare) {
            if (!nowInstant.isBefore(phaseEndInstant)) {
                isAllDayEyeCareOnlyMode = isAllDayEyeCareOnly(localNow)
                _state = determineBaseState(localNow)
                if (_state != WorkGuardState.Working) {
                    resetWorkCycleState()
                }
            }
            return buildSnapshot(previousState, nowInstant, false, false)
        }

        if (_state == WorkGuardState.TestSedentaryBreak) {
            if (!nowInstant.isBefore(phaseEndInstant)) {
                _lastCompletedTestOutcome = WorkTestOutcome.NaturalTimeout
                isAllDayEyeCareOnlyMode = isAllDayEyeCareOnly(localNow)
                _state = determineBaseState(localNow)
                if (_state != WorkGuardState.Working) {
                    resetWorkCycleState()
                }
            }
            return buildSnapshot(previousState, nowInstant, false, false)
        }

        val nextBase = determineBaseState(localNow)
        val eyeCareOnlyNow = isAllDayEyeCareOnly(localNow)

        // 非運作狀態（關閉或非工作時段且未開全天護眼）
        if (nextBase == WorkGuardState.Disabled || nextBase == WorkGuardState.OutsideWorkHours) {
            resetWorkCycleState()
            clearScreenOffTracking()
            _state = nextBase
            isAllDayEyeCareOnlyMode = false
            return buildSnapshot(previousState, nowInstant, false, false)
        }

        // 由 Disabled / OutsideWorkHours 進入有效狀態
        if (_state == WorkGuardState.Disabled || _state == WorkGuardState.OutsideWorkHours) {
            resetWorkCycleState()
            clearScreenOffTracking()
            _state = WorkGuardState.Working
            isAllDayEyeCareOnlyMode = eyeCareOnlyNow
            return buildSnapshot(previousState, nowInstant, false, false)
        }

        // 若剛從工作時段進入全天護眼模式，安全降級解除久坐霸屏與預告
        if (eyeCareOnlyNow && !isAllDayEyeCareOnlyMode) {
            completedEyeCycles = 0
            preBreakBannerDismissed = false
            preBreakWarningEmittedForCycle = false
            if (_state == WorkGuardState.PreBreakWarning || _state == WorkGuardState.SedentaryBreakLock) {
                workElapsed = Duration.ZERO
                _state = WorkGuardState.Working
            }
        }
        isAllDayEyeCareOnlyMode = eyeCareOnlyNow

        // 久坐大休息嚴格依真實 wall-clock 到期（關屏不凍結計時，防止繞過休息）
        if (_state == WorkGuardState.SedentaryBreakLock) {
            if (!nowInstant.isBefore(phaseEndInstant)) {
                resetWorkCycleState()
                clearScreenOffTracking()
                _state = WorkGuardState.Working
            }
            return buildSnapshot(previousState, nowInstant, false, false)
        }

        // 處理關屏／鎖定期間的連續休息時間
        // 注意：由亮屏轉為關屏的那一拍（previousWasScreenActive == true && !screenActive），
        // delta 屬於前一段亮屏時間，不可誤計為關屏休息時間。
        if (!screenActive || !previousWasScreenActive) {
            if (!previousWasScreenActive) {
                screenOffElapsed = screenOffElapsed.plus(delta)
            }

            if (!eyeCareResetForCurrentOff && screenOffElapsed >= eyeDuration) {
                eyeCareResetForCurrentOff = true
                workElapsed = Duration.ZERO
                preBreakBannerDismissed = false
                eyeCareStartEmittedForCycle = false
                preBreakWarningEmittedForCycle = false
                if (_state == WorkGuardState.EyeCareBanner) {
                    if (!isAllDayEyeCareOnlyMode) {
                        completedEyeCycles++
                    }
                    _state = WorkGuardState.Working
                } else if (_state == WorkGuardState.PreBreakWarning) {
                    _state = WorkGuardState.Working
                }
            }

            if (!sedentaryResetForCurrentOff && screenOffElapsed >= sedentaryBreakDuration) {
                sedentaryResetForCurrentOff = true
                completedEyeCycles = 0
                workElapsed = Duration.ZERO
                preBreakBannerDismissed = false
                eyeCareStartEmittedForCycle = false
                preBreakWarningEmittedForCycle = false
                _state = WorkGuardState.Working
            }

            if (screenActive) {
                // 剛從關屏回到亮屏解鎖狀態：清除關屏追蹤，本拍不額外累加亮屏時間
                clearScreenOffTracking()
            }
            return buildSnapshot(previousState, nowInstant, false, false)
        }

        // 螢幕持續點亮且已解鎖
        if (_state == WorkGuardState.EyeCareBanner) {
            if (!nowInstant.isBefore(phaseEndInstant)) {
                if (!isAllDayEyeCareOnlyMode) {
                    completedEyeCycles++
                }
                workElapsed = Duration.ZERO
                preBreakBannerDismissed = false
                eyeCareStartEmittedForCycle = false
                preBreakWarningEmittedForCycle = false
                _state = WorkGuardState.Working
            }
            return buildSnapshot(previousState, nowInstant, false, false)
        }

        val cycleDuration = Duration.ofMinutes(settings.eyeIntervalMinutes.toLong())
        val isNextBigBreak = !isAllDayEyeCareOnlyMode && (completedEyeCycles + 1 >= settings.sedentaryMultiplier)

        if (_state == WorkGuardState.Working) {
            workElapsed = workElapsed.plus(delta)
            val remainingInCycle = cycleDuration.minus(workElapsed)
            val warningThreshold = Duration.ofSeconds(WorkGuardSettings.PRE_BREAK_WARNING_SECONDS.toLong())

            if (remainingInCycle.isZero || remainingInCycle.isNegative) {
                if (isNextBigBreak) {
                    _state = WorkGuardState.SedentaryBreakLock
                    phaseEndInstant = nowInstant.plus(Duration.ofMinutes(settings.sedentaryBreakMinutes.toLong()))
                    preBreakBannerDismissed = false
                    preBreakWarningEmittedForCycle = false
                } else {
                    _state = WorkGuardState.EyeCareBanner
                    phaseEndInstant = nowInstant.plusSeconds(settings.eyeDurationSeconds.toLong())
                    preBreakBannerDismissed = false
                    if (!eyeCareStartEmittedForCycle) {
                        eyeCareStartEmittedForCycle = true
                        emittedEyeCareStart = true
                    }
                }
            } else if (isNextBigBreak && remainingInCycle <= warningThreshold) {
                _state = WorkGuardState.PreBreakWarning
                preBreakBannerDismissed = false
                if (!preBreakWarningEmittedForCycle) {
                    preBreakWarningEmittedForCycle = true
                    emittedPreBreakWarning = true
                }
            }

            return buildSnapshot(previousState, nowInstant, emittedEyeCareStart, emittedPreBreakWarning)
        }

        if (_state == WorkGuardState.PreBreakWarning) {
            workElapsed = workElapsed.plus(delta)
            if (workElapsed >= cycleDuration) {
                _state = WorkGuardState.SedentaryBreakLock
                phaseEndInstant = nowInstant.plus(Duration.ofMinutes(settings.sedentaryBreakMinutes.toLong()))
                preBreakBannerDismissed = false
                preBreakWarningEmittedForCycle = false
            }
            return buildSnapshot(previousState, nowInstant, emittedEyeCareStart, emittedPreBreakWarning)
        }

        return buildSnapshot(previousState, nowInstant, emittedEyeCareStart, emittedPreBreakWarning)
    }

    private fun canAcceptActivityReset(): Boolean {
        return _state == WorkGuardState.Working ||
            _state == WorkGuardState.EyeCareBanner ||
            _state == WorkGuardState.PreBreakWarning
    }

    private fun isInWorkWindow(localNow: LocalDateTime): Boolean {
        return settings.enabled && workPolicy.isWithinWorkWindow(localNow)
    }

    private fun isAllDayEyeCareOnly(localNow: LocalDateTime): Boolean {
        return settings.allDayEyeCare && !isInWorkWindow(localNow)
    }

    private fun determineBaseState(localNow: LocalDateTime): WorkGuardState {
        if (isInWorkWindow(localNow) || settings.allDayEyeCare) {
            return WorkGuardState.Working
        }
        return if (!settings.enabled) {
            WorkGuardState.Disabled
        } else {
            WorkGuardState.OutsideWorkHours
        }
    }

    private fun resetWorkCycleState() {
        workElapsed = Duration.ZERO
        completedEyeCycles = 0
        preBreakBannerDismissed = false
        preBreakWarningEmittedForCycle = false
        eyeCareStartEmittedForCycle = false
    }

    private fun clearScreenOffTracking() {
        screenOffElapsed = Duration.ZERO
        eyeCareResetForCurrentOff = false
        sedentaryResetForCurrentOff = false
    }

    private fun isRecentlyResetByRemote(nowInstant: Instant): Boolean {
        val last = lastRemoteResetInstant ?: return false
        if (nowInstant.isBefore(last)) {
            return false
        }
        return Duration.between(last, nowInstant) <=
            Duration.ofSeconds(WorkGuardSettings.REMOTE_RESET_BANNER_SECONDS.toLong())
    }

    private fun clampPreviewOrTestSeconds(seconds: Int): Int {
        return seconds.coerceIn(
            WorkGuardSettings.MIN_PREVIEW_OR_TEST_SECONDS,
            WorkGuardSettings.MAX_PREVIEW_OR_TEST_SECONDS
        )
    }

    private fun buildSnapshot(
        previousState: WorkGuardState,
        nowInstant: Instant,
        emittedEyeCareStart: Boolean,
        emittedPreBreakWarning: Boolean
    ): WorkGuardSnapshot {
        val cycleDuration = Duration.ofMinutes(settings.eyeIntervalMinutes.toLong())
        val isNextBigBreak = !isAllDayEyeCareOnlyMode && (completedEyeCycles + 1 >= settings.sedentaryMultiplier)

        var phaseRemaining = Duration.ZERO
        var timeUntilNextCycle = Duration.ZERO
        var timeUntilNextSedentary = Duration.ZERO

        when (_state) {
            WorkGuardState.EyeCareBanner,
            WorkGuardState.SedentaryBreakLock,
            WorkGuardState.PreviewEyeCare,
            WorkGuardState.TestSedentaryBreak -> {
                val rem = Duration.between(nowInstant, phaseEndInstant)
                phaseRemaining = if (rem.isNegative) Duration.ZERO else rem
            }

            WorkGuardState.PreBreakWarning -> {
                val raw = cycleDuration.minus(workElapsed)
                val rem = if (raw.isNegative) Duration.ZERO else raw
                phaseRemaining = rem
                timeUntilNextCycle = rem
                timeUntilNextSedentary = rem
            }

            WorkGuardState.Working -> {
                val raw = cycleDuration.minus(workElapsed)
                val rem = if (raw.isNegative) Duration.ZERO else raw
                timeUntilNextCycle = rem
                if (!isAllDayEyeCareOnlyMode) {
                    val remainingFullCycles = (settings.sedentaryMultiplier - 1 - completedEyeCycles).coerceAtLeast(0)
                    timeUntilNextSedentary = rem.plus(cycleDuration.multipliedBy(remainingFullCycles.toLong()))
                }
            }

            else -> Unit
        }

        val remoteResetRecent = isRecentlyResetByRemote(nowInstant)
        val screenOffResting = !wasScreenActive &&
            (_state == WorkGuardState.Working || _state == WorkGuardState.EyeCareBanner || _state == WorkGuardState.PreBreakWarning)

        return WorkGuardSnapshot(
            state = _state,
            previousState = previousState,
            phaseRemaining = phaseRemaining,
            timeUntilNextCycle = timeUntilNextCycle,
            timeUntilNextSedentaryBreak = timeUntilNextSedentary,
            isNextCycleSedentaryBreak = isNextBigBreak,
            completedEyeCycles = completedEyeCycles,
            sedentaryMultiplier = settings.sedentaryMultiplier,
            sedentaryBreakMinutes = settings.sedentaryBreakMinutes,
            isScreenOffResting = screenOffResting,
            isPreBreakBannerDismissed = preBreakBannerDismissed,
            isAllDayEyeCareOnlyMode = isAllDayEyeCareOnlyMode,
            isRecentlyResetByRemote = remoteResetRecent,
            remoteResetStatusText = if (remoteResetRecent) "已由電腦活動重置" else null,
            shouldEmitEyeCareStartEvent = emittedEyeCareStart,
            shouldEmitPreBreakWarningEvent = emittedPreBreakWarning
        )
    }
}
