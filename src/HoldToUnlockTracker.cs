using System;

namespace SleepEnforcer
{
    /// <summary>
    /// Pure domain tracker for the 3-second continuous mouse hold emergency unlock interaction
    /// on the workday sedentary break overlay.
    /// </summary>
    public sealed class HoldToUnlockTracker
    {
        public const double RequiredHoldSeconds = 3.0;

        private DateTime _holdStartUtc;

        public bool IsHolding { get; private set; }
        public bool IsUnlocked { get; private set; }
        public double HoldElapsedSeconds { get; private set; }
        public double Progress { get; private set; }

        public double RemainingSeconds
        {
            get
            {
                double remaining = RequiredHoldSeconds - HoldElapsedSeconds;
                return remaining > 0.0 ? remaining : 0.0;
            }
        }

        public void BeginHold(DateTime utcNow)
        {
            _holdStartUtc = utcNow;
            IsHolding = true;
            IsUnlocked = false;
            HoldElapsedSeconds = 0.0;
            Progress = 0.0;
        }

        public bool Update(DateTime utcNow)
        {
            if (!IsHolding)
            {
                return false;
            }

            double elapsed = (utcNow - _holdStartUtc).TotalSeconds;
            if (elapsed < 0.0)
            {
                elapsed = 0.0;
            }

            if (elapsed >= RequiredHoldSeconds)
            {
                HoldElapsedSeconds = RequiredHoldSeconds;
                Progress = 1.0;
                IsHolding = false;
                IsUnlocked = true;
                return true;
            }

            HoldElapsedSeconds = elapsed;
            Progress = elapsed / RequiredHoldSeconds;
            if (Progress < 0.0)
            {
                Progress = 0.0;
            }
            if (Progress > 1.0)
            {
                Progress = 1.0;
            }
            return false;
        }

        public void CancelHold()
        {
            IsHolding = false;
            HoldElapsedSeconds = 0.0;
            Progress = 0.0;
            IsUnlocked = false;
        }

        public void Reset()
        {
            _holdStartUtc = DateTime.MinValue;
            IsHolding = false;
            IsUnlocked = false;
            HoldElapsedSeconds = 0.0;
            Progress = 0.0;
        }
    }
}
