package com.sleepenforcer.domain.work

import java.time.Duration
import java.time.Instant
import java.time.LocalDateTime

/**
 * Android 亮屏護眼與工作久坐守護狀態（對齊 design.md §7.2 B）。
 */
enum class WorkGuardState {
    Disabled,
    @Deprecated("Auto-detect mode no longer uses work-hour windows; retained for backward compatibility.")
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
    val shouldEmitPreBreakWarningEvent: Boolean,
    val healthRewardEvent: HealthRewardEvent = HealthRewardEvent.None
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
 * 純 Kotlin 亮屏護眼與久坐守護狀態機（零 Android 依賴）。
 *
 * 核心規則（design.md §5.2 & §6.2）：
 * 1. 夜間睡眠鎖優先權永遠最高（isNightLockActive == true → 立即 YieldedToNightLock，零扣血）。
 * 2. 移除工作時段限制：只要 `settings.enabled == true && !isNightLockActive`，
 *    螢幕點亮且未鎖定（isInteractive && !isKeyguardLocked）即 24/7 全自動累積亮屏時間（含週末）。
 * 3. 關屏連續時間 >= eyeDurationSeconds 重置 `workElapsed`（保留 `completedEyeCycles`，零扣血）；
 *    >= sedentaryBreakMinutes 或步數／定位移動重置，一併歸零 `workElapsed` 與 `completedEyeCycles`。
 * 4. 單邊緣獎勵事件：僅真實 `EyeCareBanner` / `SedentaryBreakLock` 自然完成於 `tick()` 發出；
 *    `EyeCareSkipped` / `SedentarySkipped` 僅分別於 `dismissCurrentBanner()` / `completeEmergencyUnlock()` 回傳。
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
        _state = determineBaseState()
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
            return
        }

        if (_state == WorkGuardState.PreviewEyeCare || _state == WorkGuardState.TestSedentaryBreak) {
            if (keyParamsChanged) {
                resetWorkCycleState()
            }
            return
        }

        val nextBase = determineBaseState()
        if (nextBase == WorkGuardState.Disabled) {
            resetWorkCycleState()
            clearScreenOffTracking()
            _state = WorkGuardState.Disabled
            return
        }

        if (_state == WorkGuardState.Disabled ||
            @Suppress("DEPRECATION") (_state == WorkGuardState.OutsideWorkHours) ||
            keyParamsChanged
        ) {
            resetWorkCycleState()
            clearScreenOffTracking()
            _state = WorkGuardState.Working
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

    fun dismissCurrentBanner(nowInstant: Instant = lastTickInstant): HealthRewardEvent {
        return when (_state) {
            WorkGuardState.EyeCareBanner -> {
                completedEyeCycles++
                workElapsed = Duration.ZERO
                preBreakBannerDismissed = false
                eyeCareStartEmittedForCycle = false
                preBreakWarningEmittedForCycle = false
                _state = WorkGuardState.Working
                lastTickInstant = nowInstant
                HealthRewardEvent.EyeCareSkipped
            }

            WorkGuardState.PreviewEyeCare -> {
                _state = determineBaseState()
                lastTickInstant = nowInstant
                HealthRewardEvent.None
            }

            WorkGuardState.PreBreakWarning -> {
                // 收起 30 秒預告提示絕不跳過接下來的久坐大休息，亦不扣血
                preBreakBannerDismissed = true
                HealthRewardEvent.None
            }

            else -> HealthRewardEvent.None
        }
    }

    fun completeEmergencyUnlock(nowInstant: Instant): HealthRewardEvent {
        return when (_state) {
            WorkGuardState.SedentaryBreakLock -> {
                resetWorkCycleState()
                _state = determineBaseState()
                lastTickInstant = nowInstant
                HealthRewardEvent.SedentarySkipped
            }

            WorkGuardState.TestSedentaryBreak -> {
                _lastCompletedTestOutcome = WorkTestOutcome.EmergencyUnlocked
                _state = determineBaseState()
                lastTickInstant = nowInstant
                HealthRewardEvent.None
            }

            else -> HealthRewardEvent.None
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
        var rewardEvent = HealthRewardEvent.None

        // 優先權 1：夜間睡眠鎖永遠高於護眼與久坐（零扣血、不計次）
        if (isNightLockActive) {
            resetWorkCycleState()
            clearScreenOffTracking()
            _state = WorkGuardState.YieldedToNightLock
            return buildSnapshot(previousState, nowInstant, false, false, HealthRewardEvent.None)
        }

        // 離開夜間睡眠鎖：從零乾淨重算
        if (_state == WorkGuardState.YieldedToNightLock) {
            resetWorkCycleState()
            clearScreenOffTracking()
            _state = determineBaseState()
            return buildSnapshot(previousState, nowInstant, false, false, HealthRewardEvent.None)
        }

        // 預覽／測試模式獨立於總開關運作（仍受夜間鎖優先壓制，且絕不加減血）
        if (_state == WorkGuardState.PreviewEyeCare) {
            if (!nowInstant.isBefore(phaseEndInstant)) {
                _state = determineBaseState()
                if (_state != WorkGuardState.Working) {
                    resetWorkCycleState()
                }
            }
            return buildSnapshot(previousState, nowInstant, false, false, HealthRewardEvent.None)
        }

        if (_state == WorkGuardState.TestSedentaryBreak) {
            if (!nowInstant.isBefore(phaseEndInstant)) {
                _lastCompletedTestOutcome = WorkTestOutcome.NaturalTimeout
                _state = determineBaseState()
                if (_state != WorkGuardState.Working) {
                    resetWorkCycleState()
                }
            }
            return buildSnapshot(previousState, nowInstant, false, false, HealthRewardEvent.None)
        }

        val nextBase = determineBaseState()

        // 總開關關閉
        if (nextBase == WorkGuardState.Disabled) {
            resetWorkCycleState()
            clearScreenOffTracking()
            _state = WorkGuardState.Disabled
            return buildSnapshot(previousState, nowInstant, false, false, HealthRewardEvent.None)
        }

        // 由 Disabled（或舊列舉）進入全自動偵測狀態
        if (_state == WorkGuardState.Disabled ||
            @Suppress("DEPRECATION") (_state == WorkGuardState.OutsideWorkHours)
        ) {
            resetWorkCycleState()
            clearScreenOffTracking()
            _state = WorkGuardState.Working
            return buildSnapshot(previousState, nowInstant, false, false, HealthRewardEvent.None)
        }

        // 久坐大休息嚴格依真實 wall-clock 到期（關屏不凍結計時，防止繞過休息）
        if (_state == WorkGuardState.SedentaryBreakLock) {
            if (!nowInstant.isBefore(phaseEndInstant)) {
                resetWorkCycleState()
                clearScreenOffTracking()
                _state = WorkGuardState.Working
                rewardEvent = HealthRewardEvent.SedentaryCompleted
            }
            return buildSnapshot(previousState, nowInstant, false, false, rewardEvent)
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
                // 自然看離螢幕達護眼時長：平滑退回 Working、保留 completedEyeCycles、零扣血不計分
                if (_state == WorkGuardState.EyeCareBanner || _state == WorkGuardState.PreBreakWarning) {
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
            return buildSnapshot(previousState, nowInstant, false, false, HealthRewardEvent.None)
        }

        // 螢幕持續點亮且已解鎖
        if (_state == WorkGuardState.EyeCareBanner) {
            if (!nowInstant.isBefore(phaseEndInstant)) {
                completedEyeCycles++
                workElapsed = Duration.ZERO
                preBreakBannerDismissed = false
                eyeCareStartEmittedForCycle = false
                preBreakWarningEmittedForCycle = false
                _state = WorkGuardState.Working
                rewardEvent = HealthRewardEvent.EyeCareCompleted
            }
            return buildSnapshot(previousState, nowInstant, false, false, rewardEvent)
        }

        val cycleDuration = Duration.ofMinutes(settings.eyeIntervalMinutes.toLong())
        val isNextBigBreak = completedEyeCycles + 1 >= settings.sedentaryMultiplier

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

            return buildSnapshot(previousState, nowInstant, emittedEyeCareStart, emittedPreBreakWarning, HealthRewardEvent.None)
        }

        if (_state == WorkGuardState.PreBreakWarning) {
            workElapsed = workElapsed.plus(delta)
            if (workElapsed >= cycleDuration) {
                _state = WorkGuardState.SedentaryBreakLock
                phaseEndInstant = nowInstant.plus(Duration.ofMinutes(settings.sedentaryBreakMinutes.toLong()))
                preBreakBannerDismissed = false
                preBreakWarningEmittedForCycle = false
            }
            return buildSnapshot(previousState, nowInstant, emittedEyeCareStart, emittedPreBreakWarning, HealthRewardEvent.None)
        }

        return buildSnapshot(previousState, nowInstant, emittedEyeCareStart, emittedPreBreakWarning, HealthRewardEvent.None)
    }

    private fun canAcceptActivityReset(): Boolean {
        return _state == WorkGuardState.Working ||
            _state == WorkGuardState.EyeCareBanner ||
            _state == WorkGuardState.PreBreakWarning
    }

    private fun determineBaseState(): WorkGuardState {
        return if (settings.enabled) {
            WorkGuardState.Working
        } else {
            WorkGuardState.Disabled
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
        emittedPreBreakWarning: Boolean,
        healthRewardEvent: HealthRewardEvent
    ): WorkGuardSnapshot {
        val cycleDuration = Duration.ofMinutes(settings.eyeIntervalMinutes.toLong())
        val isNextBigBreak = completedEyeCycles + 1 >= settings.sedentaryMultiplier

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
                val remainingFullCycles = (settings.sedentaryMultiplier - 1 - completedEyeCycles).coerceAtLeast(0)
                timeUntilNextSedentary = rem.plus(cycleDuration.multipliedBy(remainingFullCycles.toLong()))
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
            isAllDayEyeCareOnlyMode = false,
            isRecentlyResetByRemote = remoteResetRecent,
            remoteResetStatusText = if (remoteResetRecent) "已由電腦活動重置" else null,
            shouldEmitEyeCareStartEvent = emittedEyeCareStart,
            shouldEmitPreBreakWarningEvent = emittedPreBreakWarning,
            healthRewardEvent = healthRewardEvent
        )
    }
}
