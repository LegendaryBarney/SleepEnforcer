using System;

namespace SleepEnforcer
{
    /// <summary>
    /// Pure scheduling policy for workday sedentary and eye-care windows.
    /// Supports same-day schedules (e.g., 09:00-18:00), cross-midnight shifts (e.g., 22:00-06:00,
    /// attributed to the shift's starting DayOfWeek), day-of-week filtering, and safe empty-window
    /// handling when WorkStartTime == WorkEndTime.
    /// </summary>
    public sealed class WorkSchedulePolicy
    {
        public bool IsEnabled { get; private set; }
        public TimeSpan WorkStartTime { get; private set; }
        public TimeSpan WorkEndTime { get; private set; }
        private readonly bool[] _enabledDays;

        public bool IsCrossMidnight
        {
            get { return WorkEndTime < WorkStartTime; }
        }

        public bool IsValidWindow
        {
            get { return WorkStartTime != WorkEndTime && HasAnyEnabledDay(); }
        }

        public TimeSpan WindowDuration
        {
            get
            {
                if (WorkStartTime == WorkEndTime)
                {
                    return TimeSpan.Zero;
                }

                if (WorkEndTime > WorkStartTime)
                {
                    return WorkEndTime - WorkStartTime;
                }

                return TimeSpan.FromHours(24) - WorkStartTime + WorkEndTime;
            }
        }

        public WorkSchedulePolicy()
            : this(
                new TimeSpan(AppSettings.DefaultWorkStartHour, AppSettings.DefaultWorkStartMinute, 0),
                new TimeSpan(AppSettings.DefaultWorkEndHour, AppSettings.DefaultWorkEndMinute, 0),
                null,
                false)
        {
        }

        public WorkSchedulePolicy(TimeSpan workStartTime, TimeSpan workEndTime, bool[] enabledDays, bool isEnabled)
        {
            if (workStartTime < TimeSpan.Zero || workStartTime >= TimeSpan.FromHours(24))
            {
                throw new ArgumentOutOfRangeException("workStartTime", "Work start time must be within [00:00:00, 24:00:00).");
            }
            if (workEndTime < TimeSpan.Zero || workEndTime >= TimeSpan.FromHours(24))
            {
                throw new ArgumentOutOfRangeException("workEndTime", "Work end time must be within [00:00:00, 24:00:00).");
            }

            IsEnabled = isEnabled;
            WorkStartTime = workStartTime;
            WorkEndTime = workEndTime;

            _enabledDays = new bool[7];
            if (enabledDays != null && enabledDays.Length == 7)
            {
                Array.Copy(enabledDays, _enabledDays, 7);
            }
            else
            {
                _enabledDays[0] = false;
                _enabledDays[1] = true;
                _enabledDays[2] = true;
                _enabledDays[3] = true;
                _enabledDays[4] = true;
                _enabledDays[5] = true;
                _enabledDays[6] = false;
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
                if (_enabledDays[i])
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Returns the end timestamp of the active work window containing localNow,
        /// or null if disabled, invalid, or outside all enabled work shifts.
        /// </summary>
        public DateTime? GetCurrentWorkWindowEnd(DateTime localNow)
        {
            TimeSpan duration = WindowDuration;
            if (!IsEnabled || duration <= TimeSpan.Zero)
            {
                return null;
            }

            DateTime todayStart = localNow.Date.Add(WorkStartTime);
            DateTime todayEnd = todayStart.Add(duration);

            if (IsDayEnabled(todayStart.DayOfWeek) && localNow >= todayStart && localNow < todayEnd)
            {
                return todayEnd;
            }

            if (IsCrossMidnight)
            {
                DateTime yesterdayStart = todayStart.AddDays(-1);
                DateTime yesterdayEnd = yesterdayStart.Add(duration);

                if (IsDayEnabled(yesterdayStart.DayOfWeek) && localNow >= yesterdayStart && localNow < yesterdayEnd)
                {
                    return yesterdayEnd;
                }
            }

            return null;
        }

        public bool IsWithinWorkWindow(DateTime localNow)
        {
            return GetCurrentWorkWindowEnd(localNow).HasValue;
        }

        /// <summary>
        /// Returns the start DateTime of the next scheduled work shift, localNow if currently
        /// within a work shift, or null if disabled or invalid.
        /// </summary>
        public DateTime? GetNextWorkStart(DateTime localNow)
        {
            if (!IsEnabled || !IsValidWindow)
            {
                return null;
            }

            if (IsWithinWorkWindow(localNow))
            {
                return localNow;
            }

            DateTime candidateBase = localNow.Date.Add(WorkStartTime);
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
    }
}
