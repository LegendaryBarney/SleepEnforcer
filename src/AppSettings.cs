using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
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

            return this;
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
}
