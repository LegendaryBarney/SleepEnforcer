using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace SleepEnforcer
{
    /// <summary>
    /// Persistent user settings stored in %AppData%\SleepEnforcer\settings.json.
    /// Designed to stay concise, practical, and aligned with bedtime self-control.
    /// </summary>
    [DataContract]
    public sealed class AppSettings
    {
        public const int MinDurationMinutes = 5;
        public const int MaxDurationMinutes = 480;
        public const int MinMusicVolumePercent = 10;
        public const int MaxMusicVolumePercent = 100;
        public const int DefaultMusicVolumePercent = 60;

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
        }

        public SleepEnforcer.ReminderMode GetReminderMode()
        {
            return ReminderModePolicy.ParseOrDefault(ReminderMode);
        }

        public void SetReminderMode(SleepEnforcer.ReminderMode mode)
        {
            ReminderMode = ReminderModePolicy.ToStorageName(mode);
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
