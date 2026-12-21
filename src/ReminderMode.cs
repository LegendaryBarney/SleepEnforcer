using System;

namespace SleepEnforcer
{
    /// <summary>
    /// Pre-lock bedtime reminder delivery mode shared across Windows and Android.
    /// </summary>
    public enum ReminderMode
    {
        AudioOnly = 0,
        AudioAndNotification = 1,
        NotificationOnly = 2
    }

    /// <summary>
    /// Parsing, serialization name mapping, and dispatch rules for <see cref="ReminderMode"/>.
    /// </summary>
    public static class ReminderModePolicy
    {
        public const string AudioOnlyName = "AudioOnly";
        public const string AudioAndNotificationName = "AudioAndNotification";
        public const string NotificationOnlyName = "NotificationOnly";

        public static ReminderMode ParseOrDefault(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return ReminderMode.AudioOnly;
            }

            string trimmed = raw.Trim();
            if (string.Equals(trimmed, AudioOnlyName, StringComparison.OrdinalIgnoreCase))
            {
                return ReminderMode.AudioOnly;
            }

            if (string.Equals(trimmed, AudioAndNotificationName, StringComparison.OrdinalIgnoreCase))
            {
                return ReminderMode.AudioAndNotification;
            }

            if (string.Equals(trimmed, NotificationOnlyName, StringComparison.OrdinalIgnoreCase))
            {
                return ReminderMode.NotificationOnly;
            }

            return ReminderMode.AudioOnly;
        }

        public static string ToStorageName(ReminderMode mode)
        {
            switch (mode)
            {
                case ReminderMode.AudioAndNotification:
                    return AudioAndNotificationName;
                case ReminderMode.NotificationOnly:
                    return NotificationOnlyName;
                case ReminderMode.AudioOnly:
                default:
                    return AudioOnlyName;
            }
        }

        public static bool PlaysAudio(ReminderMode mode)
        {
            return mode == ReminderMode.AudioOnly || mode == ReminderMode.AudioAndNotification;
        }

        public static bool ShowsNotification(ReminderMode mode)
        {
            return mode == ReminderMode.AudioAndNotification || mode == ReminderMode.NotificationOnly;
        }

        public static bool ShouldPlayAudio(bool scheduleEnabled, int preWarningMinutes, ReminderMode mode)
        {
            if (!scheduleEnabled || preWarningMinutes <= 0)
            {
                return false;
            }

            return PlaysAudio(mode);
        }

        public static bool ShouldShowNotification(bool scheduleEnabled, int preWarningMinutes, ReminderMode mode)
        {
            if (!scheduleEnabled || preWarningMinutes <= 0)
            {
                return false;
            }

            return ShowsNotification(mode);
        }
    }
}
