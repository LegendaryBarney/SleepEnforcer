using System;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace SleepEnforcer
{
    /// <summary>
    /// Built-in workday sedentary and eye-care rhythm presets.
    /// </summary>
    public enum SedentaryPreset
    {
        FlowBalanced = 0,
        StrictHealth = 1,
        DeepFlow = 2
    }

    /// <summary>
    /// Persistent user settings stored in %AppData%\SleepEnforcer\settings.json.
    /// Designed to stay concise, practical, and aligned with bedtime self-control
    /// and workday sedentary/eye-care protection.
    /// </summary>
    [DataContract]
    public sealed class AppSettings
    {
        public const int MinDurationMinutes = 5;
        public const int MaxDurationMinutes = 480;
        public const int MinMusicVolumePercent = 10;
        public const int MaxMusicVolumePercent = 100;
        public const int DefaultMusicVolumePercent = 60;

        public const int DefaultWorkStartHour = 9;
        public const int DefaultWorkStartMinute = 0;
        public const int DefaultWorkEndHour = 18;
        public const int DefaultWorkEndMinute = 0;

        public const int MinEyeCareIntervalMinutes = 10;
        public const int MaxEyeCareIntervalMinutes = 120;
        public const int DefaultEyeCareIntervalMinutes = 25;

        public const int MinEyeCareDurationSeconds = 15;
        public const int MaxEyeCareDurationSeconds = 180;
        public const int DefaultEyeCareDurationSeconds = 40;

        public const int MinSedentaryMultiplier = 1;
        public const int MaxSedentaryMultiplier = 6;
        public const int DefaultSedentaryMultiplier = 2;

        public const int MinSedentaryBreakMinutes = 1;
        public const int MaxSedentaryBreakMinutes = 30;
        public const int DefaultSedentaryBreakMinutes = 5;

        public const int PreBreakWarningSeconds = 30;
        public const int EmergencyHoldUnlockSeconds = 3;
        public const int DefaultSyncListenPort = 47821;
        public const int MinSyncPort = 1024;
        public const int MaxSyncPort = 65535;
        public const int MaxDeviceNameLength = 24;
        public const int MaxDeferredNightJsonLength = 8192;

        public const int DefaultHealthHp = 60;
        public const int MinHealthHp = 0;
        public const int MaxHealthHp = 100;
        public const int EyeCareCompleteHpDelta = 10;
        public const int EyeCareSkipHpDelta = -15;
        public const int SedentaryCompleteHpDelta = 15;
        public const int SedentarySkipHpDelta = -20;

        [DataMember]
        public bool ScheduleEnabled { get; set; }

        [DataMember]
        public int StartHour { get; set; }

        [DataMember]
        public int StartMinute { get; set; }

        [DataMember]
        public int DurationMinutes { get; set; }

        /// <summary>
        /// Enabled days indexed by DayOfWeek: 0=Sunday, 1=Monday, ..., 6=Saturday.
        /// </summary>
        [DataMember]
        public bool[] EnabledDays { get; set; }

        /// <summary>
        /// Minutes before lock start to show a Windows toast/balloon warning to save work.
        /// 0 disables pre-lock reminders.
        /// </summary>
        [DataMember]
        public int PreWarningMinutes { get; set; }

        [DataMember]
        public string ReminderMessage { get; set; }

        [DataMember]
        public bool AutoStartEnabled { get; set; }

        [DataMember]
        public bool BlockControllerApps { get; set; }

        [DataMember]
        public string ReminderMode { get; set; }

        [DataMember]
        public int MusicVolumePercent { get; set; }

        [DataMember]
        public bool AutoMuteOnLock { get; set; }

        [DataMember]
        public bool SedentaryGuardEnabled { get; set; }

        [DataMember]
        public int WorkStartHour { get; set; }

        [DataMember]
        public int WorkStartMinute { get; set; }

        [DataMember]
        public int WorkEndHour { get; set; }

        [DataMember]
        public int WorkEndMinute { get; set; }

        /// <summary>
        /// Enabled workdays indexed by DayOfWeek: 0=Sunday, 1=Monday, ..., 6=Saturday.
        /// </summary>
        [DataMember]
        public bool[] WorkEnabledDays { get; set; }

        [DataMember]
        public int EyeCareIntervalMinutes { get; set; }

        [DataMember]
        public int EyeCareDurationSeconds { get; set; }

        [DataMember]
        public int SedentaryMultiplier { get; set; }

        [DataMember]
        public int SedentaryBreakMinutes { get; set; }

        [DataMember]
        public bool AutoCheckUpdates { get; set; }

        [DataMember]
        public string LastUpdateCheckUtc { get; set; }

        [DataMember]
        public string SkippedUpdateVersion { get; set; }

        [DataMember]
        public string SnoozedUpdateVersion { get; set; }

        [DataMember]
        public string SnoozedUntilUtc { get; set; }

        [DataMember]
        public string DeviceId { get; set; }

        [DataMember]
        public string DeviceName { get; set; }

        [DataMember]
        public bool SyncPaired { get; set; }

        [DataMember]
        public string SyncPeerDeviceId { get; set; }

        [DataMember]
        public string SyncPeerDeviceName { get; set; }

        [DataMember]
        public string SyncPeerLastIp { get; set; }

        [DataMember]
        public int SyncPeerLastPort { get; set; }

        [DataMember]
        public string SyncPairedKeyProtected { get; set; }

        [DataMember]
        public int SyncListenPort { get; set; }

        [DataMember]
        public bool SyncNightScheduleEnabled { get; set; }

        [DataMember]
        public bool SyncAudioPreferencesEnabled { get; set; }

        [DataMember]
        public bool SyncWorkGuardEnabled { get; set; }

        [DataMember]
        public bool SyncActivityResetEnabled { get; set; }

        [DataMember]
        public string NightScheduleUpdatedAtUtc { get; set; }

        [DataMember]
        public string NightScheduleSourceDeviceId { get; set; }

        [DataMember]
        public string AudioPrefsUpdatedAtUtc { get; set; }

        [DataMember]
        public string AudioPrefsSourceDeviceId { get; set; }

        [DataMember]
        public string WorkGuardUpdatedAtUtc { get; set; }

        [DataMember]
        public string WorkGuardSourceDeviceId { get; set; }

        [DataMember]
        public string LastSyncUtc { get; set; }

        [DataMember]
        public string AlignedNightLockEndUtc { get; set; }

        [DataMember]
        public string DeferredNightScheduleJson { get; set; }

        [DataMember]
        public string DeferredNightUpdatedAtUtc { get; set; }

        [DataMember]
        public string DeferredNightSourceDeviceId { get; set; }

        [DataMember]
        public string HealthStatsDate { get; set; }

        [DataMember]
        public int EyeRemindedCount { get; set; }

        [DataMember]
        public int EyeCompletedCount { get; set; }

        [DataMember]
        public int EyeHp { get; set; }

        [DataMember]
        public int SedentaryRemindedCount { get; set; }

        [DataMember]
        public int SedentaryCompletedCount { get; set; }

        [DataMember]
        public int SedentaryHp { get; set; }

        [DataMember]
        public bool HasCustomEyeCareBannerPos { get; set; }

        [DataMember]
        public int EyeCareBannerX { get; set; }

        [DataMember]
        public int EyeCareBannerY { get; set; }

        public AppSettings()
        {
            ApplyDefaults();
        }

        [OnDeserializing]
        private void OnDeserializing(StreamingContext context)
        {
            ApplyDefaults();
        }

        private void ApplyDefaults()
        {
            ScheduleEnabled = true;
            StartHour = 1;
            StartMinute = 30;
            DurationMinutes = 60;
            EnabledDays = new bool[] { true, true, true, true, true, true, true };
            PreWarningMinutes = 5;
            ReminderMessage = "該去睡覺了";
            AutoStartEnabled = true;
            BlockControllerApps = true;
            ReminderMode = ReminderModePolicy.AudioOnlyName;
            MusicVolumePercent = DefaultMusicVolumePercent;
            AutoMuteOnLock = true;

            SedentaryGuardEnabled = false;
            WorkStartHour = DefaultWorkStartHour;
            WorkStartMinute = DefaultWorkStartMinute;
            WorkEndHour = DefaultWorkEndHour;
            WorkEndMinute = DefaultWorkEndMinute;
            WorkEnabledDays = CreateDefaultWorkDays();
            EyeCareIntervalMinutes = DefaultEyeCareIntervalMinutes;
            EyeCareDurationSeconds = DefaultEyeCareDurationSeconds;
            SedentaryMultiplier = DefaultSedentaryMultiplier;
            SedentaryBreakMinutes = DefaultSedentaryBreakMinutes;

            AutoCheckUpdates = true;
            LastUpdateCheckUtc = "";
            SkippedUpdateVersion = "";
            SnoozedUpdateVersion = "";
            SnoozedUntilUtc = "";

            DeviceId = GenerateRandomDeviceId();
            DeviceName = SanitizeDeviceName(GetDefaultDeviceName());
            SyncPaired = false;
            SyncPeerDeviceId = "";
            SyncPeerDeviceName = "";
            SyncPeerLastIp = "";
            SyncPeerLastPort = DefaultSyncListenPort;
            SyncPairedKeyProtected = "";
            SyncListenPort = DefaultSyncListenPort;
            SyncNightScheduleEnabled = true;
            SyncAudioPreferencesEnabled = true;
            SyncWorkGuardEnabled = true;
            SyncActivityResetEnabled = true;
            NightScheduleUpdatedAtUtc = "";
            NightScheduleSourceDeviceId = "";
            AudioPrefsUpdatedAtUtc = "";
            AudioPrefsSourceDeviceId = "";
            WorkGuardUpdatedAtUtc = "";
            WorkGuardSourceDeviceId = "";
            LastSyncUtc = "";
            AlignedNightLockEndUtc = "";
            DeferredNightScheduleJson = "";
            DeferredNightUpdatedAtUtc = "";
            DeferredNightSourceDeviceId = "";

            HealthStatsDate = "";
            EyeRemindedCount = 0;
            EyeCompletedCount = 0;
            EyeHp = DefaultHealthHp;
            SedentaryRemindedCount = 0;
            SedentaryCompletedCount = 0;
            SedentaryHp = DefaultHealthHp;

            HasCustomEyeCareBannerPos = false;
            EyeCareBannerX = 0;
            EyeCareBannerY = 0;
        }

        private static string GetDefaultDeviceName()
        {
            try
            {
                string name = Environment.MachineName;
                if (!string.IsNullOrWhiteSpace(name))
                {
                    return name;
                }
            }
            catch
            {
            }
            return "Windows PC";
        }

        private static string SanitizeDeviceName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return "Windows PC";
            }

            StringBuilder sb = new StringBuilder();
            string trimmed = raw.Trim();
            for (int i = 0; i < trimmed.Length && sb.Length < MaxDeviceNameLength; i++)
            {
                char ch = trimmed[i];
                if (!char.IsControl(ch))
                {
                    sb.Append(ch);
                }
            }

            string result = sb.ToString().Trim();
            return string.IsNullOrEmpty(result) ? "Windows PC" : result;
        }

        private static string GenerateRandomDeviceId()
        {
            byte[] buf = new byte[8];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(buf);
            }
            StringBuilder sb = new StringBuilder(16);
            for (int i = 0; i < buf.Length; i++)
            {
                sb.Append(buf[i].ToString("x2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        private static bool IsValidHexId16(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length != 16)
            {
                return false;
            }
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                bool isHex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!isHex) return false;
            }
            return true;
        }

        public static int DaysArrayToMask(bool[] days)
        {
            if (days == null) return 0;
            int mask = 0;
            int count = days.Length < 7 ? days.Length : 7;
            for (int i = 0; i < count; i++)
            {
                if (days[i])
                {
                    mask |= (1 << i);
                }
            }
            return mask;
        }

        public static bool[] MaskToDaysArray(int mask)
        {
            bool[] days = new bool[7];
            for (int i = 0; i < 7; i++)
            {
                days[i] = ((mask & (1 << i)) != 0);
            }
            return days;
        }

        public static string FormatEpochMsToIsoUtcOrEmpty(long epochMs)
        {
            if (epochMs <= 0L)
            {
                return "";
            }
            try
            {
                DateTime epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                DateTime dt = epoch.AddMilliseconds(epochMs);
                return dt.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
            }
            catch
            {
                return "";
            }
        }

        public static long ParseIsoUtcToEpochMsOrZero(string isoUtc)
        {
            DateTime parsedUtc;
            if (!UpdatePolicy.TryParseIsoUtc(isoUtc, out parsedUtc))
            {
                return 0L;
            }
            DateTime epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            double ms = (parsedUtc.ToUniversalTime() - epoch).TotalMilliseconds;
            if (ms <= 0.0)
            {
                return 0L;
            }
            return (long)Math.Floor(ms);
        }

        private static bool[] CreateDefaultWorkDays()
        {
            return new bool[] { false, true, true, true, true, true, false };
        }

        private static int ClampInt(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        public SleepEnforcer.ReminderMode GetReminderMode()
        {
            return ReminderModePolicy.ParseOrDefault(ReminderMode);
        }

        public void SetReminderMode(SleepEnforcer.ReminderMode mode)
        {
            ReminderMode = ReminderModePolicy.ToStorageName(mode);
        }

        public void ApplySedentaryPreset(SedentaryPreset preset)
        {
            switch (preset)
            {
                case SedentaryPreset.StrictHealth:
                    EyeCareIntervalMinutes = 20;
                    EyeCareDurationSeconds = 40;
                    SedentaryMultiplier = 3;
                    SedentaryBreakMinutes = 5;
                    break;
                case SedentaryPreset.DeepFlow:
                    EyeCareIntervalMinutes = 50;
                    EyeCareDurationSeconds = 40;
                    SedentaryMultiplier = 1;
                    SedentaryBreakMinutes = 5;
                    break;
                case SedentaryPreset.FlowBalanced:
                default:
                    EyeCareIntervalMinutes = DefaultEyeCareIntervalMinutes;
                    EyeCareDurationSeconds = DefaultEyeCareDurationSeconds;
                    SedentaryMultiplier = DefaultSedentaryMultiplier;
                    SedentaryBreakMinutes = DefaultSedentaryBreakMinutes;
                    break;
            }
        }

        public int GetSedentaryIntervalMinutes()
        {
            int interval = ClampInt(EyeCareIntervalMinutes, MinEyeCareIntervalMinutes, MaxEyeCareIntervalMinutes);
            int multiplier = ClampInt(SedentaryMultiplier, MinSedentaryMultiplier, MaxSedentaryMultiplier);
            return interval * multiplier;
        }

        public string FormatWorkWindowRange()
        {
            int startH = (WorkStartHour >= 0 && WorkStartHour <= 23) ? WorkStartHour : DefaultWorkStartHour;
            int startM = (WorkStartMinute >= 0 && WorkStartMinute <= 59) ? WorkStartMinute : DefaultWorkStartMinute;
            int endH = (WorkEndHour >= 0 && WorkEndHour <= 23) ? WorkEndHour : DefaultWorkEndHour;
            int endM = (WorkEndMinute >= 0 && WorkEndMinute <= 59) ? WorkEndMinute : DefaultWorkEndMinute;
            return string.Format("{0:D2}:{1:D2} – {2:D2}:{3:D2}", startH, startM, endH, endM);
        }

        public string FormatSedentaryRhythmSummary()
        {
            int interval = ClampInt(EyeCareIntervalMinutes, MinEyeCareIntervalMinutes, MaxEyeCareIntervalMinutes);
            int duration = ClampInt(EyeCareDurationSeconds, MinEyeCareDurationSeconds, MaxEyeCareDurationSeconds);
            int multiplier = ClampInt(SedentaryMultiplier, MinSedentaryMultiplier, MaxSedentaryMultiplier);
            int breakMinutes = ClampInt(SedentaryBreakMinutes, MinSedentaryBreakMinutes, MaxSedentaryBreakMinutes);

            if (multiplier == 1)
            {
                return string.Format(
                    "不插播短護眼；每 {0} 分鐘直接強制久坐＋護眼大休息 {1} 分鐘",
                    interval,
                    breakMinutes);
            }

            return string.Format(
                "每 {0} 分鐘護眼提示 {1} 秒；每 {2} 分鐘（×{3}）強制久坐休息 {4} 分鐘",
                interval,
                duration,
                interval * multiplier,
                multiplier,
                breakMinutes);
        }

        public AppSettings Clone()
        {
            AppSettings copy = new AppSettings();
            copy.ScheduleEnabled = ScheduleEnabled;
            copy.StartHour = StartHour;
            copy.StartMinute = StartMinute;
            copy.DurationMinutes = DurationMinutes;
            copy.EnabledDays = new bool[7];
            if (EnabledDays != null && EnabledDays.Length == 7)
            {
                Array.Copy(EnabledDays, copy.EnabledDays, 7);
            }
            else
            {
                for (int i = 0; i < 7; i++) copy.EnabledDays[i] = true;
            }
            copy.PreWarningMinutes = PreWarningMinutes;
            copy.ReminderMessage = ReminderMessage;
            copy.AutoStartEnabled = AutoStartEnabled;
            copy.BlockControllerApps = BlockControllerApps;
            copy.ReminderMode = ReminderMode;
            copy.MusicVolumePercent = MusicVolumePercent;
            copy.AutoMuteOnLock = AutoMuteOnLock;

            copy.SedentaryGuardEnabled = SedentaryGuardEnabled;
            copy.WorkStartHour = WorkStartHour;
            copy.WorkStartMinute = WorkStartMinute;
            copy.WorkEndHour = WorkEndHour;
            copy.WorkEndMinute = WorkEndMinute;
            copy.WorkEnabledDays = new bool[7];
            if (WorkEnabledDays != null && WorkEnabledDays.Length == 7)
            {
                Array.Copy(WorkEnabledDays, copy.WorkEnabledDays, 7);
            }
            else
            {
                copy.WorkEnabledDays = CreateDefaultWorkDays();
            }
            copy.EyeCareIntervalMinutes = EyeCareIntervalMinutes;
            copy.EyeCareDurationSeconds = EyeCareDurationSeconds;
            copy.SedentaryMultiplier = SedentaryMultiplier;
            copy.SedentaryBreakMinutes = SedentaryBreakMinutes;

            copy.AutoCheckUpdates = AutoCheckUpdates;
            copy.LastUpdateCheckUtc = LastUpdateCheckUtc;
            copy.SkippedUpdateVersion = SkippedUpdateVersion;
            copy.SnoozedUpdateVersion = SnoozedUpdateVersion;
            copy.SnoozedUntilUtc = SnoozedUntilUtc;

            copy.DeviceId = DeviceId;
            copy.DeviceName = DeviceName;
            copy.SyncPaired = SyncPaired;
            copy.SyncPeerDeviceId = SyncPeerDeviceId;
            copy.SyncPeerDeviceName = SyncPeerDeviceName;
            copy.SyncPeerLastIp = SyncPeerLastIp;
            copy.SyncPeerLastPort = SyncPeerLastPort;
            copy.SyncPairedKeyProtected = SyncPairedKeyProtected;
            copy.SyncListenPort = SyncListenPort;
            copy.SyncNightScheduleEnabled = SyncNightScheduleEnabled;
            copy.SyncAudioPreferencesEnabled = SyncAudioPreferencesEnabled;
            copy.SyncWorkGuardEnabled = SyncWorkGuardEnabled;
            copy.SyncActivityResetEnabled = SyncActivityResetEnabled;
            copy.NightScheduleUpdatedAtUtc = NightScheduleUpdatedAtUtc;
            copy.NightScheduleSourceDeviceId = NightScheduleSourceDeviceId;
            copy.AudioPrefsUpdatedAtUtc = AudioPrefsUpdatedAtUtc;
            copy.AudioPrefsSourceDeviceId = AudioPrefsSourceDeviceId;
            copy.WorkGuardUpdatedAtUtc = WorkGuardUpdatedAtUtc;
            copy.WorkGuardSourceDeviceId = WorkGuardSourceDeviceId;
            copy.LastSyncUtc = LastSyncUtc;
            copy.AlignedNightLockEndUtc = AlignedNightLockEndUtc;
            copy.DeferredNightScheduleJson = DeferredNightScheduleJson;
            copy.DeferredNightUpdatedAtUtc = DeferredNightUpdatedAtUtc;
            copy.DeferredNightSourceDeviceId = DeferredNightSourceDeviceId;

            copy.HealthStatsDate = HealthStatsDate;
            copy.EyeRemindedCount = EyeRemindedCount;
            copy.EyeCompletedCount = EyeCompletedCount;
            copy.EyeHp = EyeHp;
            copy.SedentaryRemindedCount = SedentaryRemindedCount;
            copy.SedentaryCompletedCount = SedentaryCompletedCount;
            copy.SedentaryHp = SedentaryHp;

            copy.HasCustomEyeCareBannerPos = HasCustomEyeCareBannerPos;
            copy.EyeCareBannerX = EyeCareBannerX;
            copy.EyeCareBannerY = EyeCareBannerY;

            return copy.Sanitize();
        }

        public AppSettings Sanitize()
        {
            if (StartHour < 0 || StartHour > 23) StartHour = 1;
            if (StartMinute < 0 || StartMinute > 59) StartMinute = 30;
            if (DurationMinutes < MinDurationMinutes) DurationMinutes = MinDurationMinutes;
            if (DurationMinutes > MaxDurationMinutes) DurationMinutes = MaxDurationMinutes;

            if (EnabledDays == null || EnabledDays.Length != 7)
            {
                EnabledDays = new bool[] { true, true, true, true, true, true, true };
            }

            if (PreWarningMinutes < 0 || PreWarningMinutes > 60)
            {
                PreWarningMinutes = 5;
            }

            if (string.IsNullOrWhiteSpace(ReminderMessage))
            {
                ReminderMessage = "該去睡覺了";
            }
            else
            {
                ReminderMessage = ReminderMessage.Trim();
                if (ReminderMessage.Length > 40)
                {
                    ReminderMessage = ReminderMessage.Substring(0, 40);
                }
            }

            ReminderMode = ReminderModePolicy.ToStorageName(ReminderModePolicy.ParseOrDefault(ReminderMode));

            if (MusicVolumePercent < MinMusicVolumePercent || MusicVolumePercent > MaxMusicVolumePercent)
            {
                MusicVolumePercent = DefaultMusicVolumePercent;
            }

            if (WorkStartHour < 0 || WorkStartHour > 23) WorkStartHour = DefaultWorkStartHour;
            if (WorkStartMinute < 0 || WorkStartMinute > 59) WorkStartMinute = DefaultWorkStartMinute;
            if (WorkEndHour < 0 || WorkEndHour > 23) WorkEndHour = DefaultWorkEndHour;
            if (WorkEndMinute < 0 || WorkEndMinute > 59) WorkEndMinute = DefaultWorkEndMinute;

            if (WorkEnabledDays == null || WorkEnabledDays.Length != 7)
            {
                WorkEnabledDays = CreateDefaultWorkDays();
            }

            EyeCareIntervalMinutes = ClampInt(EyeCareIntervalMinutes, MinEyeCareIntervalMinutes, MaxEyeCareIntervalMinutes);
            EyeCareDurationSeconds = ClampInt(EyeCareDurationSeconds, MinEyeCareDurationSeconds, MaxEyeCareDurationSeconds);
            SedentaryMultiplier = ClampInt(SedentaryMultiplier, MinSedentaryMultiplier, MaxSedentaryMultiplier);
            SedentaryBreakMinutes = ClampInt(SedentaryBreakMinutes, MinSedentaryBreakMinutes, MaxSedentaryBreakMinutes);

            LastUpdateCheckUtc = UpdatePolicy.NormalizeIsoUtcOrEmpty(LastUpdateCheckUtc);

            SemanticVersion skippedVer;
            SkippedUpdateVersion = SemanticVersion.TryParse(SkippedUpdateVersion, out skippedVer)
                ? skippedVer.ToString()
                : "";

            SemanticVersion snoozedVer;
            bool validSnoozedVer = SemanticVersion.TryParse(SnoozedUpdateVersion, out snoozedVer);
            string normalizedSnoozedUntil = UpdatePolicy.NormalizeIsoUtcOrEmpty(SnoozedUntilUtc);
            if (validSnoozedVer && !string.IsNullOrEmpty(normalizedSnoozedUntil))
            {
                SnoozedUpdateVersion = snoozedVer.ToString();
                SnoozedUntilUtc = normalizedSnoozedUntil;
            }
            else
            {
                SnoozedUpdateVersion = "";
                SnoozedUntilUtc = "";
            }

            if (string.IsNullOrWhiteSpace(DeviceId) || !IsValidHexId16(DeviceId.Trim()))
            {
                DeviceId = GenerateRandomDeviceId();
            }
            else
            {
                DeviceId = DeviceId.Trim().ToLowerInvariant();
            }

            DeviceName = SanitizeDeviceName(DeviceName);

            SyncPeerDeviceId = string.IsNullOrWhiteSpace(SyncPeerDeviceId) ? "" : SyncPeerDeviceId.Trim().ToLowerInvariant();
            if (SyncPeerDeviceId.Length > 64) SyncPeerDeviceId = SyncPeerDeviceId.Substring(0, 64);

            SyncPeerDeviceName = string.IsNullOrWhiteSpace(SyncPeerDeviceName) ? "" : SanitizePeerName(SyncPeerDeviceName);
            SyncPeerLastIp = string.IsNullOrWhiteSpace(SyncPeerLastIp) ? "" : SyncPeerLastIp.Trim();
            if (SyncPeerLastIp.Length > 64) SyncPeerLastIp = "";

            if (SyncPeerLastPort < MinSyncPort || SyncPeerLastPort > MaxSyncPort)
            {
                SyncPeerLastPort = DefaultSyncListenPort;
            }
            if (SyncListenPort < MinSyncPort || SyncListenPort > MaxSyncPort)
            {
                SyncListenPort = DefaultSyncListenPort;
            }

            SyncPairedKeyProtected = string.IsNullOrWhiteSpace(SyncPairedKeyProtected) ? "" : SyncPairedKeyProtected.Trim();
            if (SyncPairedKeyProtected.Length > 4096) SyncPairedKeyProtected = "";

            if (!SyncPaired)
            {
                // Keep defaults clean when explicitly unpaired; key cleared on Unpair().
                if (string.IsNullOrEmpty(SyncPairedKeyProtected))
                {
                    SyncPeerDeviceId = "";
                    SyncPeerDeviceName = "";
                }
            }

            NightScheduleUpdatedAtUtc = UpdatePolicy.NormalizeIsoUtcOrEmpty(NightScheduleUpdatedAtUtc);
            NightScheduleSourceDeviceId = SanitizeSourceDeviceId(NightScheduleSourceDeviceId);
            AudioPrefsUpdatedAtUtc = UpdatePolicy.NormalizeIsoUtcOrEmpty(AudioPrefsUpdatedAtUtc);
            AudioPrefsSourceDeviceId = SanitizeSourceDeviceId(AudioPrefsSourceDeviceId);
            WorkGuardUpdatedAtUtc = UpdatePolicy.NormalizeIsoUtcOrEmpty(WorkGuardUpdatedAtUtc);
            WorkGuardSourceDeviceId = SanitizeSourceDeviceId(WorkGuardSourceDeviceId);
            LastSyncUtc = UpdatePolicy.NormalizeIsoUtcOrEmpty(LastSyncUtc);
            AlignedNightLockEndUtc = UpdatePolicy.NormalizeIsoUtcOrEmpty(AlignedNightLockEndUtc);

            if (string.IsNullOrWhiteSpace(DeferredNightScheduleJson) || DeferredNightScheduleJson.Length > MaxDeferredNightJsonLength)
            {
                DeferredNightScheduleJson = "";
                DeferredNightUpdatedAtUtc = "";
                DeferredNightSourceDeviceId = "";
            }
            else
            {
                DeferredNightUpdatedAtUtc = UpdatePolicy.NormalizeIsoUtcOrEmpty(DeferredNightUpdatedAtUtc);
                DeferredNightSourceDeviceId = SanitizeSourceDeviceId(DeferredNightSourceDeviceId);
                if (string.IsNullOrEmpty(DeferredNightUpdatedAtUtc))
                {
                    DeferredNightScheduleJson = "";
                    DeferredNightSourceDeviceId = "";
                }
            }

            if (string.IsNullOrWhiteSpace(HealthStatsDate))
            {
                HealthStatsDate = "";
            }
            else
            {
                string trimmedDate = HealthStatsDate.Trim();
                DateTime unusedDate;
                if (trimmedDate.Length == 10
                    && DateTime.TryParseExact(trimmedDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out unusedDate))
                {
                    HealthStatsDate = trimmedDate;
                }
                else
                {
                    HealthStatsDate = "";
                }
            }

            if (EyeRemindedCount < 0) EyeRemindedCount = 0;
            if (EyeCompletedCount < 0) EyeCompletedCount = 0;
            EyeHp = ClampInt(EyeHp, MinHealthHp, MaxHealthHp);
            if (SedentaryRemindedCount < 0) SedentaryRemindedCount = 0;
            if (SedentaryCompletedCount < 0) SedentaryCompletedCount = 0;
            SedentaryHp = ClampInt(SedentaryHp, MinHealthHp, MaxHealthHp);

            return this;
        }

        private static string SanitizePeerName(string raw)
        {
            StringBuilder sb = new StringBuilder();
            string trimmed = raw.Trim();
            for (int i = 0; i < trimmed.Length && sb.Length < MaxDeviceNameLength; i++)
            {
                char ch = trimmed[i];
                if (!char.IsControl(ch))
                {
                    sb.Append(ch);
                }
            }
            return sb.ToString().Trim();
        }

        private static string SanitizeSourceDeviceId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string trimmed = raw.Trim().ToLowerInvariant();
            if (trimmed.Length > 64) trimmed = trimmed.Substring(0, 64);
            return trimmed;
        }

        public void MarkNightScheduleModified(long utcEpochMs)
        {
            NightScheduleUpdatedAtUtc = FormatEpochMsToIsoUtcOrEmpty(utcEpochMs);
            NightScheduleSourceDeviceId = DeviceId;
        }

        public void MarkAudioPrefsModified(long utcEpochMs)
        {
            AudioPrefsUpdatedAtUtc = FormatEpochMsToIsoUtcOrEmpty(utcEpochMs);
            AudioPrefsSourceDeviceId = DeviceId;
        }

        public void MarkWorkGuardModified(long utcEpochMs)
        {
            WorkGuardUpdatedAtUtc = FormatEpochMsToIsoUtcOrEmpty(utcEpochMs);
            WorkGuardSourceDeviceId = DeviceId;
        }

        public SchedulePolicy ToSchedulePolicy()
        {
            Sanitize();
            return new SchedulePolicy(
                new TimeSpan(StartHour, StartMinute, 0),
                TimeSpan.FromMinutes(DurationMinutes),
                EnabledDays,
                ScheduleEnabled);
        }

        public WorkSchedulePolicy ToWorkSchedulePolicy()
        {
            Sanitize();
            return new WorkSchedulePolicy(
                new TimeSpan(WorkStartHour, WorkStartMinute, 0),
                new TimeSpan(WorkEndHour, WorkEndMinute, 0),
                WorkEnabledDays,
                SedentaryGuardEnabled);
        }

        public string FormatWindowRange()
        {
            TimeSpan start = new TimeSpan(StartHour, StartMinute, 0);
            TimeSpan end = start.Add(TimeSpan.FromMinutes(DurationMinutes));
            int endHour = end.Hours % 24;
            int endMinute = end.Minutes;
            return string.Format("{0:D2}:{1:D2} – {2:D2}:{3:D2}", StartHour, StartMinute, endHour, endMinute);
        }

        public static string GetDefaultSettingsPath()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(Path.Combine(appData, "SleepEnforcer"), "settings.json");
        }

        public static string SerializeToJson(AppSettings settings)
        {
            DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(AppSettings));
            using (MemoryStream ms = new MemoryStream())
            {
                serializer.WriteObject(ms, settings.Sanitize());
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public static AppSettings DeserializeFromJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return new AppSettings();
            }

            DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(AppSettings));
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            using (MemoryStream ms = new MemoryStream(bytes))
            {
                AppSettings loaded = serializer.ReadObject(ms) as AppSettings;
                return loaded != null ? loaded.Sanitize() : new AppSettings();
            }
        }

        public static AppSettings LoadOrDefault(string path)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return new AppSettings();
                }
                string json = File.ReadAllText(path, Encoding.UTF8);
                return DeserializeFromJson(json);
            }
            catch
            {
                return new AppSettings();
            }
        }

        public static bool Save(AppSettings settings, string path)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string json = SerializeToJson(settings);
                File.WriteAllText(path, json, Encoding.UTF8);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    public enum HealthRewardEvent
    {
        None = 0,
        EyeCareCompleted = 1,
        EyeCareSkipped = 2,
        SedentaryCompleted = 3,
        SedentarySkipped = 4
    }

    public enum HealthHpTier
    {
        Low = 0,
        Mid = 1,
        Good = 2,
        Great = 3,
        Perfect = 4
    }

    public sealed class HealthTierInfo
    {
        public HealthHpTier Tier { get; private set; }
        public string ColorHex { get; private set; }
        public string GradientEndHex { get; private set; }
        public string Message { get; private set; }

        public HealthTierInfo(HealthHpTier tier, string colorHex, string gradientEndHex, string message)
        {
            Tier = tier;
            ColorHex = colorHex ?? "";
            GradientEndHex = gradientEndHex ?? "";
            Message = message ?? "";
        }
    }

    public static class DailyHealthStats
    {
        public const string ColorLowHex = "#FB7185";
        public const string ColorMidHex = "#38BDF8";
        public const string ColorGoodHex = "#4ADE80";
        public const string ColorGreatHex = "#34D399";
        public const string ColorFullStartHex = "#22C55E";
        public const string ColorFullEndHex = "#7DD3FC";

        public static string FormatLocalDate(DateTime localNow)
        {
            return localNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        public static bool RolloverIfNewDay(AppSettings settings, DateTime localNow)
        {
            return RolloverIfNewDay(settings, FormatLocalDate(localNow));
        }

        public static bool RolloverIfNewDay(AppSettings settings, string localToday)
        {
            if (settings == null || string.IsNullOrWhiteSpace(localToday))
            {
                return false;
            }
            string dayKey = localToday.Trim();
            if (string.Equals(settings.HealthStatsDate, dayKey, StringComparison.Ordinal))
            {
                return false;
            }
            settings.HealthStatsDate = dayKey;
            settings.EyeRemindedCount = 0;
            settings.EyeCompletedCount = 0;
            settings.EyeHp = AppSettings.DefaultHealthHp;
            settings.SedentaryRemindedCount = 0;
            settings.SedentaryCompletedCount = 0;
            settings.SedentaryHp = AppSettings.DefaultHealthHp;
            return true;
        }

        public static bool ApplyRewardEvent(AppSettings settings, HealthRewardEvent rewardEvent, DateTime localNow)
        {
            return ApplyRewardEvent(settings, rewardEvent, FormatLocalDate(localNow));
        }

        public static bool ApplyRewardEvent(AppSettings settings, HealthRewardEvent rewardEvent, string localToday)
        {
            if (settings == null)
            {
                return false;
            }
            bool changed = RolloverIfNewDay(settings, localToday);
            switch (rewardEvent)
            {
                case HealthRewardEvent.EyeCareCompleted:
                    settings.EyeRemindedCount = Math.Max(0, settings.EyeRemindedCount) + 1;
                    settings.EyeCompletedCount = Math.Max(0, settings.EyeCompletedCount) + 1;
                    settings.EyeHp = ClampHp(settings.EyeHp + AppSettings.EyeCareCompleteHpDelta);
                    return true;

                case HealthRewardEvent.EyeCareSkipped:
                    settings.EyeRemindedCount = Math.Max(0, settings.EyeRemindedCount) + 1;
                    settings.EyeHp = ClampHp(settings.EyeHp + AppSettings.EyeCareSkipHpDelta);
                    return true;

                case HealthRewardEvent.SedentaryCompleted:
                    settings.SedentaryRemindedCount = Math.Max(0, settings.SedentaryRemindedCount) + 1;
                    settings.SedentaryCompletedCount = Math.Max(0, settings.SedentaryCompletedCount) + 1;
                    settings.SedentaryHp = ClampHp(settings.SedentaryHp + AppSettings.SedentaryCompleteHpDelta);
                    return true;

                case HealthRewardEvent.SedentarySkipped:
                    settings.SedentaryRemindedCount = Math.Max(0, settings.SedentaryRemindedCount) + 1;
                    settings.SedentaryHp = ClampHp(settings.SedentaryHp + AppSettings.SedentarySkipHpDelta);
                    return true;

                case HealthRewardEvent.None:
                default:
                    return changed;
            }
        }

        public static HealthTierInfo GetTierColorAndMessage(int hp, int remindedCount, bool isSedentary)
        {
            int clamped = ClampHp(hp);
            if (clamped <= 39)
            {
                string lowMsg = isSedentary
                    ? "不要太辛苦了，記得起來走一走"
                    : "不要太辛苦了，還是要顧一下眼睛";
                return new HealthTierInfo(HealthHpTier.Low, ColorLowHex, ColorLowHex, lowMsg);
            }
            if (clamped <= 69)
            {
                string midMsg = remindedCount <= 0
                    ? "今天剛起步，保持好節奏"
                    : "還不錯，再多休息一下會更穩";
                return new HealthTierInfo(HealthHpTier.Mid, ColorMidHex, ColorMidHex, midMsg);
            }
            if (clamped <= 84)
            {
                return new HealthTierInfo(HealthHpTier.Good, ColorGoodHex, ColorGoodHex, "很棒！");
            }
            if (clamped <= 94)
            {
                return new HealthTierInfo(HealthHpTier.Great, ColorGreatHex, ColorGreatHex, "超棒！");
            }
            return new HealthTierInfo(HealthHpTier.Perfect, ColorFullStartHex, ColorFullEndHex, "超完美！");
        }

        public static string FormatDailySummaryText(int remindedCount, int completedCount)
        {
            int r = remindedCount < 0 ? 0 : remindedCount;
            int c = completedCount < 0 ? 0 : completedCount;
            return string.Format(CultureInfo.InvariantCulture, "今日提醒 {0} 次 · 完成 {1} 次", r, c);
        }

        private static int ClampHp(int hp)
        {
            if (hp < AppSettings.MinHealthHp) return AppSettings.MinHealthHp;
            if (hp > AppSettings.MaxHealthHp) return AppSettings.MaxHealthHp;
            return hp;
        }
    }
}
