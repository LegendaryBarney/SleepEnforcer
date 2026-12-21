using System;

namespace SleepEnforcer
{
    /// <summary>
    /// Pure scheduling policy for configurable daily sleep enforcement windows.
    /// Supports custom start times, durations, active days of week, midnight crossing,
    /// and cross-reboot recovery.
    /// </summary>
    public sealed class SchedulePolicy
    {
        public bool IsEnabled { get; private set; }
        public TimeSpan LockStartTime { get; private set; }
        public TimeSpan LockDuration { get; private set; }
        private readonly bool[] _enabledDays;

        public TimeSpan LockEndTime
        {
            get { return LockStartTime.Add(LockDuration); }
        }

        public SchedulePolicy()
            : this(new TimeSpan(1, 30, 0), TimeSpan.FromSeconds(3600), null, true)
        {
        }

        public SchedulePolicy(TimeSpan lockStartTime, TimeSpan lockDuration)
            : this(lockStartTime, lockDuration, null, true)
        {
        }

        public SchedulePolicy(TimeSpan lockStartTime, TimeSpan lockDuration, bool[] enabledDays, bool isEnabled)
        {
            if (lockStartTime < TimeSpan.Zero || lockStartTime >= TimeSpan.FromHours(24))
            {
                throw new ArgumentOutOfRangeException("lockStartTime", "Lock start time must be within [00:00:00, 24:00:00).");
            }
            if (lockDuration <= TimeSpan.Zero || lockDuration >= TimeSpan.FromHours(24))
            {
                throw new ArgumentOutOfRangeException("lockDuration", "Lock duration must be between 1 second and 24 hours.");
            }

            IsEnabled = isEnabled;
            LockStartTime = lockStartTime;
            LockDuration = lockDuration;

            _enabledDays = new bool[7];
            if (enabledDays != null && enabledDays.Length == 7)
            {
                Array.Copy(enabledDays, _enabledDays, 7);
            }
            else
            {
                for (int i = 0; i < 7; i++) _enabledDays[i] = true;
            }
        }

        public bool IsDayEnabled(DayOfWeek dayOfWeek)
        {
            return _enabledDays[(int)dayOfWeek];
        }

        public bool HasAnyEnabledDay()
        {
            for (int i = 0; i < 7; i++)
            {
                if (_enabledDays[i]) return true;
            }
            return false;
        }

        /// <summary>
        /// Returns true if the specified local timestamp falls within an active lock window.
        /// </summary>
        public bool IsWithinLockWindow(DateTime localNow)
        {
            return GetRemainingLockDuration(localNow) > TimeSpan.Zero;
        }

        /// <summary>
        /// Returns the exact remaining time until the current lock window ends, or TimeSpan.Zero if not locked.
        /// Computing directly against wall-clock time guarantees resilience across reboots and sleep/wake cycles.
        /// </summary>
        public TimeSpan GetRemainingLockDuration(DateTime localNow)
        {
            if (!IsEnabled)
            {
                return TimeSpan.Zero;
            }

            DateTime todayStart = localNow.Date.Add(LockStartTime);
            DateTime todayEnd = todayStart.Add(LockDuration);

            if (IsDayEnabled(todayStart.DayOfWeek) && localNow >= todayStart && localNow < todayEnd)
            {
                return todayEnd - localNow;
            }

            // Handle windows that start before midnight and extend into the next day.
            DateTime yesterdayStart = todayStart.AddDays(-1);
            DateTime yesterdayEnd = yesterdayStart.Add(LockDuration);

            if (IsDayEnabled(yesterdayStart.DayOfWeek) && localNow >= yesterdayStart && localNow < yesterdayEnd)
            {
                return yesterdayEnd - localNow;
            }

            return TimeSpan.Zero;
        }

        /// <summary>
        /// Returns the start DateTime of the next scheduled lock window, or null if schedule is disabled / no days enabled.
        /// </summary>
        public DateTime? GetNextLockStart(DateTime localNow)
        {
            if (!IsEnabled || !HasAnyEnabledDay())
            {
                return null;
            }

            if (IsWithinLockWindow(localNow))
            {
                return localNow;
            }

            DateTime candidateBase = localNow.Date.Add(LockStartTime);
            for (int dayOffset = 0; dayOffset <= 7; dayOffset++)
            {
                DateTime candidate = candidateBase.AddDays(dayOffset);
                if (candidate > localNow && IsDayEnabled(candidate.DayOfWeek))
                {
                    return candidate;
                }
            }

            return null;
        }

        /// <summary>
        /// Returns the duration until the next lock window starts (TimeSpan.Zero if currently locked, null if disabled).
        /// </summary>
        public TimeSpan? GetTimeUntilNextLock(DateTime localNow)
        {
            if (!IsEnabled || !HasAnyEnabledDay())
            {
                return null;
            }

            if (IsWithinLockWindow(localNow))
            {
                return TimeSpan.Zero;
            }

            DateTime? nextStart = GetNextLockStart(localNow);
            if (!nextStart.HasValue)
            {
                return null;
            }

            return nextStart.Value - localNow;
        }

        /// <summary>
        /// Formats remaining lock time as MM:SS (or HH:MM:SS if >= 100 minutes).
        /// </summary>
        public static string FormatCountdown(TimeSpan remaining)
        {
            if (remaining <= TimeSpan.Zero)
            {
                return "00:00";
            }

            int totalSeconds = (int)Math.Ceiling(remaining.TotalSeconds);
            if (totalSeconds >= 6000)
            {
                int hours = totalSeconds / 3600;
                int minutes = (totalSeconds % 3600) / 60;
                int seconds = totalSeconds % 60;
                return string.Format("{0:D2}:{1:D2}:{2:D2}", hours, minutes, seconds);
            }

            int totalMinutes = totalSeconds / 60;
            int remSeconds = totalSeconds % 60;
            return string.Format("{0:D2}:{1:D2}", totalMinutes, remSeconds);
        }

        /// <summary>
        /// Formats remaining lock time strictly as HH:MM:SS (ceiling seconds, zero floor).
        /// </summary>
        public static string FormatCountdownHms(TimeSpan remaining)
        {
            if (remaining <= TimeSpan.Zero)
            {
                return "00:00:00";
            }

            long totalSeconds = (long)Math.Ceiling(remaining.TotalSeconds);
            long hours = totalSeconds / 3600L;
            long minutes = (totalSeconds % 3600L) / 60L;
            long seconds = totalSeconds % 60L;
            return string.Format("{0:D2}:{1:D2}:{2:D2}", hours, minutes, seconds);
        }
    }
}
