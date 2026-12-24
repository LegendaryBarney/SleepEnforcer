using System;

namespace SleepEnforcer
{
    /// <summary>
    /// States for the workday dual-track sedentary break and eye-care state machine.
    /// </summary>
    public enum SedentaryGuardState
    {
        Disabled = 0,
        /// <summary>Deprecated in v2.5.0: auto-detect mode no longer enters this state.</summary>
        OutsideWorkHours = 1,
        Working = 2,
        EyeCareBanner = 3,
        PreBreakWarning = 4,
        SedentaryBreakLock = 5,
        PreviewEyeCare = 6,
        TestSedentaryBreak = 7,
        YieldedToNightLock = 8
    }

    /// <summary>
    /// Outcome recorded when a 15-second sedentary break test finishes.
    /// </summary>
    public enum SedentaryTestOutcome
    {
        None = 0,
        NaturalTimeout = 1,
        EmergencyUnlocked = 2
    }

    /// <summary>
    /// Immutable tick snapshot emitted by SedentaryBreakStateMachine for UI and controller rendering.
    /// </summary>
    public sealed class SedentaryTickSnapshot
    {
        public SedentaryGuardState State { get; private set; }
        public SedentaryGuardState PreviousState { get; private set; }
        public TimeSpan PhaseRemaining { get; private set; }
        public TimeSpan TimeUntilNextCycle { get; private set; }
        public TimeSpan TimeUntilNextSedentaryBreak { get; private set; }
        public bool IsNextCycleSedentaryBreak { get; private set; }
        public int CompletedEyeCycles { get; private set; }
        public int SedentaryMultiplier { get; private set; }
        public int SedentaryBreakMinutes { get; private set; }
        public bool IsIdleResting { get; private set; }
        public bool IsPreBreakBannerDismissed { get; private set; }
        public bool ShouldEmitEyeCarePreWarningBalloon { get; private set; }
        public bool ShouldEmitSedentaryPreBreakBalloon { get; private set; }
        public bool ShouldEmitLocalIdleResetEvent { get; private set; }
        public bool IsRecentlyResetByRemote { get; private set; }
        public HealthRewardEvent HealthRewardEvent { get; private set; }

        public bool ShouldShowBanner
        {
            get
            {
                return State == SedentaryGuardState.EyeCareBanner
                    || State == SedentaryGuardState.PreviewEyeCare
                    || (State == SedentaryGuardState.PreBreakWarning && !IsPreBreakBannerDismissed);
            }
        }

        public bool ShouldShowOverlay
        {
            get
            {
                return State == SedentaryGuardState.SedentaryBreakLock
                    || State == SedentaryGuardState.TestSedentaryBreak;
            }
        }

        public bool IsTestOrPreview
        {
            get
            {
                return State == SedentaryGuardState.PreviewEyeCare
                    || State == SedentaryGuardState.TestSedentaryBreak;
            }
        }

        public SedentaryTickSnapshot(
            SedentaryGuardState state,
            SedentaryGuardState previousState,
            TimeSpan phaseRemaining,
            TimeSpan timeUntilNextCycle,
            TimeSpan timeUntilNextSedentaryBreak,
            bool isNextCycleSedentaryBreak,
            int completedEyeCycles,
            int sedentaryMultiplier,
            int sedentaryBreakMinutes,
            bool isIdleResting,
            bool isPreBreakBannerDismissed)
            : this(
                state,
                previousState,
                phaseRemaining,
                timeUntilNextCycle,
                timeUntilNextSedentaryBreak,
                isNextCycleSedentaryBreak,
                completedEyeCycles,
                sedentaryMultiplier,
                sedentaryBreakMinutes,
                isIdleResting,
                isPreBreakBannerDismissed,
                false,
                false,
                false,
                false)
        {
        }

        public SedentaryTickSnapshot(
            SedentaryGuardState state,
            SedentaryGuardState previousState,
            TimeSpan phaseRemaining,
            TimeSpan timeUntilNextCycle,
            TimeSpan timeUntilNextSedentaryBreak,
            bool isNextCycleSedentaryBreak,
            int completedEyeCycles,
            int sedentaryMultiplier,
            int sedentaryBreakMinutes,
            bool isIdleResting,
            bool isPreBreakBannerDismissed,
            bool shouldEmitEyeCarePreWarningBalloon,
            bool shouldEmitSedentaryPreBreakBalloon,
            bool shouldEmitLocalIdleResetEvent,
            bool isRecentlyResetByRemote)
            : this(
                state,
                previousState,
                phaseRemaining,
                timeUntilNextCycle,
                timeUntilNextSedentaryBreak,
                isNextCycleSedentaryBreak,
                completedEyeCycles,
                sedentaryMultiplier,
                sedentaryBreakMinutes,
                isIdleResting,
                isPreBreakBannerDismissed,
                shouldEmitEyeCarePreWarningBalloon,
                shouldEmitSedentaryPreBreakBalloon,
                shouldEmitLocalIdleResetEvent,
                isRecentlyResetByRemote,
                HealthRewardEvent.None)
        {
        }

        public SedentaryTickSnapshot(
            SedentaryGuardState state,
            SedentaryGuardState previousState,
            TimeSpan phaseRemaining,
            TimeSpan timeUntilNextCycle,
            TimeSpan timeUntilNextSedentaryBreak,
            bool isNextCycleSedentaryBreak,
            int completedEyeCycles,
            int sedentaryMultiplier,
            int sedentaryBreakMinutes,
            bool isIdleResting,
            bool isPreBreakBannerDismissed,
            bool shouldEmitEyeCarePreWarningBalloon,
            bool shouldEmitSedentaryPreBreakBalloon,
            bool shouldEmitLocalIdleResetEvent,
            bool isRecentlyResetByRemote,
            HealthRewardEvent healthRewardEvent)
        {
            State = state;
            PreviousState = previousState;
            PhaseRemaining = phaseRemaining;
            TimeUntilNextCycle = timeUntilNextCycle;
            TimeUntilNextSedentaryBreak = timeUntilNextSedentaryBreak;
            IsNextCycleSedentaryBreak = isNextCycleSedentaryBreak;
            CompletedEyeCycles = completedEyeCycles;
            SedentaryMultiplier = sedentaryMultiplier;
            SedentaryBreakMinutes = sedentaryBreakMinutes;
            IsIdleResting = isIdleResting;
            IsPreBreakBannerDismissed = isPreBreakBannerDismissed;
            ShouldEmitEyeCarePreWarningBalloon = shouldEmitEyeCarePreWarningBalloon;
            ShouldEmitSedentaryPreBreakBalloon = shouldEmitSedentaryPreBreakBalloon;
            ShouldEmitLocalIdleResetEvent = shouldEmitLocalIdleResetEvent;
            IsRecentlyResetByRemote = isRecentlyResetByRemote;
            HealthRewardEvent = healthRewardEvent;
        }
    }

    /// <summary>
    /// Pure deterministic state machine governing workday eye-care banners, 30-second pre-break warnings,
    /// integer-multiple sedentary breaks, idle/session-lock auto-reset, preview/test modes,
    /// and strict yielding to night sleep lock.
    /// </summary>
    public sealed class SedentaryBreakStateMachine
    {
        public const int MinPreviewOrTestSeconds = 5;
        public const int MaxPreviewOrTestSeconds = 60;
        public const int DefaultEyeCarePreviewSeconds = 10;
        public const int DefaultSedentaryTestSeconds = 15;
        public const int EyeCarePreWarningSeconds = 15;
        public const int RemoteResetDisplaySeconds = 60;

        private AppSettings _settings;
        private WorkSchedulePolicy _workPolicy;
        private SedentaryGuardState _state;
        private DateTime _lastLocalNow;
        private DateTime _lastTickUtc;
        private TimeSpan _workElapsed;
        private int _completedEyeCycles;
        private DateTime _phaseEndUtc;
        private bool _isIdleResting;
        private bool _isEyeIdlePaused;
        private bool _preBreakBannerDismissed;
        private bool _eyeCarePreWarningEmittedForCycle;
        private bool _sedentaryPreBreakBalloonEmittedForCycle;
        private bool _localIdleResetEventPending;
        private DateTime _lastRemoteResetUtc;
        private SedentaryTestOutcome _lastCompletedTestOutcome;

        public SedentaryGuardState State
        {
            get { return _state; }
        }

        public SedentaryTestOutcome LastCompletedTestOutcome
        {
            get { return _lastCompletedTestOutcome; }
        }

        public WorkSchedulePolicy WorkPolicy
        {
            get { return _workPolicy; }
        }

        public SedentaryBreakStateMachine(AppSettings settings, DateTime localNow, DateTime utcNow)
        {
            _settings = settings != null ? settings.Clone() : new AppSettings();
            _workPolicy = _settings.ToWorkSchedulePolicy();
            _lastLocalNow = localNow;
            _lastTickUtc = utcNow;
            _workElapsed = TimeSpan.Zero;
            _completedEyeCycles = 0;
            _phaseEndUtc = DateTime.MinValue;
            _isIdleResting = false;
            _isEyeIdlePaused = false;
            _preBreakBannerDismissed = false;
            _eyeCarePreWarningEmittedForCycle = false;
            _sedentaryPreBreakBalloonEmittedForCycle = false;
            _localIdleResetEventPending = false;
            _lastRemoteResetUtc = DateTime.MinValue;
            _lastCompletedTestOutcome = SedentaryTestOutcome.None;
            _state = DetermineBaseState(localNow);
        }

        public void UpdateSettings(AppSettings settings, DateTime localNow, DateTime utcNow)
        {
            AppSettings next = settings != null ? settings.Clone() : new AppSettings();
            bool keyParamsChanged =
                next.EyeCareIntervalMinutes != _settings.EyeCareIntervalMinutes
                || next.EyeCareDurationSeconds != _settings.EyeCareDurationSeconds
                || next.SedentaryMultiplier != _settings.SedentaryMultiplier
                || next.SedentaryBreakMinutes != _settings.SedentaryBreakMinutes;

            _settings = next;
            _workPolicy = _settings.ToWorkSchedulePolicy();
            _lastLocalNow = localNow;
            _lastTickUtc = utcNow;

            if (_state == SedentaryGuardState.YieldedToNightLock)
            {
                return;
            }

            if (_state == SedentaryGuardState.PreviewEyeCare || _state == SedentaryGuardState.TestSedentaryBreak)
            {
                if (keyParamsChanged || !_settings.SedentaryGuardEnabled)
                {
                    ResetWorkCycleState();
                }
                return;
            }

            if (!_settings.SedentaryGuardEnabled)
            {
                ResetWorkCycleState();
                _state = SedentaryGuardState.Disabled;
                return;
            }

            if (_state == SedentaryGuardState.Disabled
                || _state == SedentaryGuardState.OutsideWorkHours
                || keyParamsChanged)
            {
                ResetWorkCycleState();
                _state = SedentaryGuardState.Working;
            }
        }

        public bool StartEyeCarePreview(DateTime utcNow, int durationSeconds)
        {
            if (_state == SedentaryGuardState.YieldedToNightLock
                || _state == SedentaryGuardState.SedentaryBreakLock
                || _state == SedentaryGuardState.TestSedentaryBreak)
            {
                return false;
            }

            int clamped = ClampPreviewOrTestSeconds(durationSeconds);
            _phaseEndUtc = utcNow.AddSeconds(clamped);
            _lastTickUtc = utcNow;
            _state = SedentaryGuardState.PreviewEyeCare;
            return true;
        }

        public bool StartEyeCarePreview(DateTime utcNow)
        {
            return StartEyeCarePreview(utcNow, DefaultEyeCarePreviewSeconds);
        }

        public bool StartSedentaryBreakTest(DateTime utcNow, int durationSeconds)
        {
            if (_state == SedentaryGuardState.YieldedToNightLock
                || _state == SedentaryGuardState.SedentaryBreakLock)
            {
                return false;
            }

            int clamped = ClampPreviewOrTestSeconds(durationSeconds);
            _lastCompletedTestOutcome = SedentaryTestOutcome.None;
            _phaseEndUtc = utcNow.AddSeconds(clamped);
            _lastTickUtc = utcNow;
            _state = SedentaryGuardState.TestSedentaryBreak;
            return true;
        }

        public bool StartSedentaryBreakTest(DateTime utcNow)
        {
            return StartSedentaryBreakTest(utcNow, DefaultSedentaryTestSeconds);
        }

        public HealthRewardEvent DismissCurrentBanner(DateTime utcNow)
        {
            if (_state == SedentaryGuardState.EyeCareBanner)
            {
                _completedEyeCycles++;
                _workElapsed = TimeSpan.Zero;
                _preBreakBannerDismissed = false;
                _eyeCarePreWarningEmittedForCycle = false;
                _sedentaryPreBreakBalloonEmittedForCycle = false;
                _state = SedentaryGuardState.Working;
                _lastTickUtc = utcNow;
                return HealthRewardEvent.EyeCareSkipped;
            }
            if (_state == SedentaryGuardState.PreviewEyeCare)
            {
                _state = DetermineBaseState(_lastLocalNow);
                _lastTickUtc = utcNow;
                return HealthRewardEvent.None;
            }
            if (_state == SedentaryGuardState.PreBreakWarning)
            {
                // Hiding the 30-second warning banner NEVER skips the upcoming sedentary break.
                _preBreakBannerDismissed = true;
                return HealthRewardEvent.None;
            }
            return HealthRewardEvent.None;
        }

        public HealthRewardEvent DismissCurrentBanner()
        {
            return DismissCurrentBanner(_lastTickUtc);
        }

        public HealthRewardEvent CompleteEmergencyUnlock(DateTime utcNow)
        {
            if (_state == SedentaryGuardState.SedentaryBreakLock)
            {
                ResetWorkCycleState();
                _state = DetermineBaseState(_lastLocalNow);
                _lastTickUtc = utcNow;
                return HealthRewardEvent.SedentarySkipped;
            }
            if (_state == SedentaryGuardState.TestSedentaryBreak)
            {
                _lastCompletedTestOutcome = SedentaryTestOutcome.EmergencyUnlocked;
                _state = DetermineBaseState(_lastLocalNow);
                _lastTickUtc = utcNow;
                return HealthRewardEvent.None;
            }
            return HealthRewardEvent.None;
        }

        public void OnSessionLockOrResume(DateTime utcNow)
        {
            if (_state == SedentaryGuardState.Working
                || _state == SedentaryGuardState.EyeCareBanner
                || _state == SedentaryGuardState.PreBreakWarning)
            {
                ResetWorkCycleState();
                _state = SedentaryGuardState.Working;
                _lastTickUtc = utcNow;
            }
            // Note: SedentaryBreakLock intentionally does NOT cancel on session lock/resume
            // to prevent bypassing a break via Ctrl+Alt+Del -> Lock.
        }

        /// <summary>
        /// Applies an activity-reset signal received from a paired mobile device.
        /// Only takes effect during Working, EyeCareBanner, or PreBreakWarning;
        /// never unlocks an active sedentary break, test break, or night sleep lock.
        /// </summary>
        public bool ApplyRemoteActivityReset(DateTime utcNow)
        {
            if (_state != SedentaryGuardState.Working
                && _state != SedentaryGuardState.EyeCareBanner
                && _state != SedentaryGuardState.PreBreakWarning)
            {
                return false;
            }

            ResetWorkCycleState();
            _state = SedentaryGuardState.Working;
            _lastTickUtc = utcNow;
            _lastRemoteResetUtc = utcNow;
            return true;
        }

        public SedentaryTickSnapshot Tick(DateTime localNow, DateTime utcNow, TimeSpan idleDuration, bool isNightLockActive)
        {
            SedentaryGuardState previousState = _state;
            TimeSpan delta = utcNow - _lastTickUtc;
            if (delta < TimeSpan.Zero)
            {
                delta = TimeSpan.Zero;
            }

            _lastLocalNow = localNow;
            _lastTickUtc = utcNow;

            TimeSpan eyeResetThreshold = TimeSpan.FromSeconds(_settings.EyeCareDurationSeconds);
            TimeSpan idleResetThreshold = TimeSpan.FromMinutes(_settings.SedentaryBreakMinutes);

            // Priority 1: Night sleep lock ALWAYS takes absolute precedence (zero HP penalty).
            if (isNightLockActive)
            {
                ResetWorkCycleState();
                _lastRemoteResetUtc = DateTime.MinValue;
                _state = SedentaryGuardState.YieldedToNightLock;
                return BuildSnapshot(previousState, utcNow);
            }

            // Leaving YieldedToNightLock: re-evaluate cleanly from zero.
            if (_state == SedentaryGuardState.YieldedToNightLock)
            {
                ResetWorkCycleState();
                _state = DetermineBaseState(localNow);
                if (_state == SedentaryGuardState.Working)
                {
                    if (idleDuration >= idleResetThreshold)
                    {
                        _isIdleResting = true;
                    }
                    else if (idleDuration >= eyeResetThreshold)
                    {
                        _isEyeIdlePaused = true;
                    }
                }
                return BuildSnapshot(previousState, utcNow);
            }

            // Preview and test modes operate independently of work toggle (under night-lock priority, zero HP impact).
            if (_state == SedentaryGuardState.PreviewEyeCare)
            {
                if (utcNow >= _phaseEndUtc)
                {
                    _state = DetermineBaseState(localNow);
                    if (_state != SedentaryGuardState.Working)
                    {
                        ResetWorkCycleState();
                    }
                }
                return BuildSnapshot(previousState, utcNow);
            }

            if (_state == SedentaryGuardState.TestSedentaryBreak)
            {
                if (utcNow >= _phaseEndUtc)
                {
                    _lastCompletedTestOutcome = SedentaryTestOutcome.NaturalTimeout;
                    _state = DetermineBaseState(localNow);
                    if (_state != SedentaryGuardState.Working)
                    {
                        ResetWorkCycleState();
                    }
                }
                return BuildSnapshot(previousState, utcNow);
            }

            // Master toggle disabled.
            if (!_settings.SedentaryGuardEnabled)
            {
                ResetWorkCycleState();
                _lastRemoteResetUtc = DateTime.MinValue;
                _state = SedentaryGuardState.Disabled;
                return BuildSnapshot(previousState, utcNow);
            }

            // Auto-detect mode: whenever enabled, enter Working immediately regardless of hour or day.
            if (_state == SedentaryGuardState.Disabled || _state == SedentaryGuardState.OutsideWorkHours)
            {
                ResetWorkCycleState();
                _state = SedentaryGuardState.Working;
                if (idleDuration >= idleResetThreshold)
                {
                    _isIdleResting = true;
                }
                else if (idleDuration >= eyeResetThreshold)
                {
                    _isEyeIdlePaused = true;
                }
                return BuildSnapshot(previousState, utcNow);
            }

            // Active sedentary break lock runs strictly against wall-clock _phaseEndUtc.
            if (_state == SedentaryGuardState.SedentaryBreakLock)
            {
                if (utcNow >= _phaseEndUtc)
                {
                    ResetWorkCycleState();
                    _state = SedentaryGuardState.Working;
                    if (idleDuration >= idleResetThreshold)
                    {
                        _isIdleResting = true;
                    }
                    else if (idleDuration >= eyeResetThreshold)
                    {
                        _isEyeIdlePaused = true;
                    }
                    return BuildSnapshot(previousState, utcNow, false, false, HealthRewardEvent.SedentaryCompleted);
                }
                return BuildSnapshot(previousState, utcNow);
            }

            // Remaining states: Working, EyeCareBanner, PreBreakWarning.
            bool isIdleTimeout = idleDuration >= idleResetThreshold;
            bool isLargeJump = delta >= idleResetThreshold;

            if (isIdleTimeout || isLargeJump)
            {
                bool wasIdleResting = _isIdleResting;
                ResetWorkCycleState();
                _state = SedentaryGuardState.Working;
                _isIdleResting = isIdleTimeout;
                if (isIdleTimeout && !wasIdleResting)
                {
                    _localIdleResetEventPending = true;
                }
                return BuildSnapshot(previousState, utcNow);
            }

            // EyeCareBanner natural completion MUST take precedence over eyeResetThreshold idle pause
            // so a user who looks away for the full 40s countdown still earns EyeCareCompleted (+10 HP).
            if (_state == SedentaryGuardState.EyeCareBanner)
            {
                if (utcNow >= _phaseEndUtc)
                {
                    _completedEyeCycles++;
                    _workElapsed = TimeSpan.Zero;
                    _preBreakBannerDismissed = false;
                    _eyeCarePreWarningEmittedForCycle = false;
                    _sedentaryPreBreakBalloonEmittedForCycle = false;
                    _state = SedentaryGuardState.Working;
                    if (idleDuration >= eyeResetThreshold)
                    {
                        _isEyeIdlePaused = true;
                    }
                    return BuildSnapshot(previousState, utcNow, false, false, HealthRewardEvent.EyeCareCompleted);
                }
                if (idleDuration >= eyeResetThreshold)
                {
                    // Short idle reached before countdown completed: pause/reset eye timer without penalty, keep _completedEyeCycles.
                    _workElapsed = TimeSpan.Zero;
                    _preBreakBannerDismissed = false;
                    _eyeCarePreWarningEmittedForCycle = false;
                    _sedentaryPreBreakBalloonEmittedForCycle = false;
                    _state = SedentaryGuardState.Working;
                    _isEyeIdlePaused = true;
                    return BuildSnapshot(previousState, utcNow);
                }
                return BuildSnapshot(previousState, utcNow);
            }

            // Short idle threshold (>= EyeCareDurationSeconds, < SedentaryBreakMinutes):
            // reset current eye cycle timer without HP penalty and keep _completedEyeCycles intact.
            if (idleDuration >= eyeResetThreshold)
            {
                _workElapsed = TimeSpan.Zero;
                _preBreakBannerDismissed = false;
                _eyeCarePreWarningEmittedForCycle = false;
                _sedentaryPreBreakBalloonEmittedForCycle = false;
                _state = SedentaryGuardState.Working;
                _isEyeIdlePaused = true;
                return BuildSnapshot(previousState, utcNow);
            }

            // User just returned from idle rest or eye pause: clear latches and begin fresh from 00:00.
            if (_isIdleResting || _isEyeIdlePaused)
            {
                _isIdleResting = false;
                _isEyeIdlePaused = false;
                _workElapsed = TimeSpan.Zero;
                return BuildSnapshot(previousState, utcNow);
            }

            TimeSpan cycleDuration = TimeSpan.FromMinutes(_settings.EyeCareIntervalMinutes);

            if (_state == SedentaryGuardState.Working)
            {
                _workElapsed = _workElapsed.Add(delta);
                bool isNextBigBreak = (_completedEyeCycles + 1 >= _settings.SedentaryMultiplier);
                TimeSpan remainingInCycle = cycleDuration - _workElapsed;

                bool emitEyeCareBalloon = false;
                bool emitSedentaryBalloon = false;

                if (remainingInCycle <= TimeSpan.Zero)
                {
                    if (isNextBigBreak)
                    {
                        _state = SedentaryGuardState.SedentaryBreakLock;
                        _phaseEndUtc = utcNow.AddMinutes(_settings.SedentaryBreakMinutes);
                        _preBreakBannerDismissed = false;
                    }
                    else
                    {
                        _state = SedentaryGuardState.EyeCareBanner;
                        _phaseEndUtc = utcNow.AddSeconds(_settings.EyeCareDurationSeconds);
                        _preBreakBannerDismissed = false;
                    }
                }
                else if (isNextBigBreak && remainingInCycle <= TimeSpan.FromSeconds(AppSettings.PreBreakWarningSeconds))
                {
                    _state = SedentaryGuardState.PreBreakWarning;
                    _preBreakBannerDismissed = false;
                    if (!_sedentaryPreBreakBalloonEmittedForCycle)
                    {
                        _sedentaryPreBreakBalloonEmittedForCycle = true;
                        emitSedentaryBalloon = true;
                    }
                }
                else if (!isNextBigBreak
                    && remainingInCycle <= TimeSpan.FromSeconds(EyeCarePreWarningSeconds)
                    && remainingInCycle > TimeSpan.Zero
                    && !_eyeCarePreWarningEmittedForCycle)
                {
                    _eyeCarePreWarningEmittedForCycle = true;
                    emitEyeCareBalloon = true;
                }

                return BuildSnapshot(previousState, utcNow, emitEyeCareBalloon, emitSedentaryBalloon);
            }

            if (_state == SedentaryGuardState.PreBreakWarning)
            {
                _workElapsed = _workElapsed.Add(delta);
                if (_workElapsed >= cycleDuration)
                {
                    _state = SedentaryGuardState.SedentaryBreakLock;
                    _phaseEndUtc = utcNow.AddMinutes(_settings.SedentaryBreakMinutes);
                    _preBreakBannerDismissed = false;
                }
                return BuildSnapshot(previousState, utcNow);
            }

            return BuildSnapshot(previousState, utcNow);
        }

        private SedentaryGuardState DetermineBaseState(DateTime localNow)
        {
            return _settings.SedentaryGuardEnabled
                ? SedentaryGuardState.Working
                : SedentaryGuardState.Disabled;
        }

        private void ResetWorkCycleState()
        {
            _workElapsed = TimeSpan.Zero;
            _completedEyeCycles = 0;
            _isIdleResting = false;
            _isEyeIdlePaused = false;
            _preBreakBannerDismissed = false;
            _eyeCarePreWarningEmittedForCycle = false;
            _sedentaryPreBreakBalloonEmittedForCycle = false;
            _localIdleResetEventPending = false;
        }

        private static int ClampPreviewOrTestSeconds(int seconds)
        {
            if (seconds < MinPreviewOrTestSeconds) return MinPreviewOrTestSeconds;
            if (seconds > MaxPreviewOrTestSeconds) return MaxPreviewOrTestSeconds;
            return seconds;
        }

        private SedentaryTickSnapshot BuildSnapshot(SedentaryGuardState previousState, DateTime utcNow)
        {
            return BuildSnapshot(previousState, utcNow, false, false, HealthRewardEvent.None);
        }

        private SedentaryTickSnapshot BuildSnapshot(
            SedentaryGuardState previousState,
            DateTime utcNow,
            bool emitEyeCareBalloon,
            bool emitSedentaryBalloon)
        {
            return BuildSnapshot(previousState, utcNow, emitEyeCareBalloon, emitSedentaryBalloon, HealthRewardEvent.None);
        }

        private SedentaryTickSnapshot BuildSnapshot(
            SedentaryGuardState previousState,
            DateTime utcNow,
            bool emitEyeCareBalloon,
            bool emitSedentaryBalloon,
            HealthRewardEvent healthRewardEvent)
        {
            bool emitLocalIdleReset = _localIdleResetEventPending;
            _localIdleResetEventPending = false;

            bool isRecentlyResetByRemote =
                _lastRemoteResetUtc != DateTime.MinValue
                && utcNow >= _lastRemoteResetUtc
                && (utcNow - _lastRemoteResetUtc) <= TimeSpan.FromSeconds(RemoteResetDisplaySeconds);

            TimeSpan cycleDuration = TimeSpan.FromMinutes(_settings.EyeCareIntervalMinutes);
            bool isNextBigBreak = (_completedEyeCycles + 1 >= _settings.SedentaryMultiplier);

            TimeSpan phaseRemaining = TimeSpan.Zero;
            TimeSpan timeUntilNextCycle = TimeSpan.Zero;
            TimeSpan timeUntilNextSedentary = TimeSpan.Zero;

            switch (_state)
            {
                case SedentaryGuardState.EyeCareBanner:
                case SedentaryGuardState.SedentaryBreakLock:
                case SedentaryGuardState.PreviewEyeCare:
                case SedentaryGuardState.TestSedentaryBreak:
                    phaseRemaining = _phaseEndUtc - utcNow;
                    if (phaseRemaining < TimeSpan.Zero)
                    {
                        phaseRemaining = TimeSpan.Zero;
                    }
                    break;

                case SedentaryGuardState.PreBreakWarning:
                    {
                        TimeSpan rem = cycleDuration - _workElapsed;
                        if (rem < TimeSpan.Zero)
                        {
                            rem = TimeSpan.Zero;
                        }
                        phaseRemaining = rem;
                        timeUntilNextCycle = rem;
                        timeUntilNextSedentary = rem;
                    }
                    break;

                case SedentaryGuardState.Working:
                    {
                        TimeSpan rem = cycleDuration - _workElapsed;
                        if (rem < TimeSpan.Zero)
                        {
                            rem = TimeSpan.Zero;
                        }
                        timeUntilNextCycle = rem;
                        int remainingFullCycles = _settings.SedentaryMultiplier - 1 - _completedEyeCycles;
                        if (remainingFullCycles < 0)
                        {
                            remainingFullCycles = 0;
                        }
                        timeUntilNextSedentary = rem + TimeSpan.FromTicks(cycleDuration.Ticks * remainingFullCycles);
                    }
                    break;

                default:
                    break;
            }

            return new SedentaryTickSnapshot(
                _state,
                previousState,
                phaseRemaining,
                timeUntilNextCycle,
                timeUntilNextSedentary,
                isNextBigBreak,
                _completedEyeCycles,
                _settings.SedentaryMultiplier,
                _settings.SedentaryBreakMinutes,
                _isIdleResting,
                _preBreakBannerDismissed,
                emitEyeCareBalloon,
                emitSedentaryBalloon,
                emitLocalIdleReset,
                isRecentlyResetByRemote,
                healthRewardEvent);
        }
    }
}
