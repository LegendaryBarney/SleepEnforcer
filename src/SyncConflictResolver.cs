using System;

namespace SleepEnforcer
{
    public static class SyncConflictResolver
    {
        public static StateExchangePayload BuildStateExchangePayload(
            AppSettings settings,
            long nowUtcMs,
            long activeScheduledLockEndMs)
        {
            return BuildStateExchangePayload(settings, nowUtcMs, activeScheduledLockEndMs, false);
        }

        public static StateExchangePayload BuildStateExchangePayload(
            AppSettings settings,
            long nowUtcMs,
            long activeScheduledLockEndMs,
            bool rejectedNightLockActive)
        {
            if (settings == null)
            {
                throw new ArgumentNullException("settings");
            }
            AppSettings s = settings.Clone();
            SyncCategoryFlags flags = SyncCategoryFlags.FromSettings(s);

            StateExchangePayload payload = new StateExchangePayload
            {
                DeviceId = s.DeviceId,
                DeviceName = s.DeviceName,
                SentAtMs = nowUtcMs,
                Flags = flags,
                ActiveScheduledLockEndMs = activeScheduledLockEndMs > nowUtcMs ? activeScheduledLockEndMs : 0L,
                RejectedNightLockActive = rejectedNightLockActive
            };

            if (flags.Night)
            {
                payload.NightSchedule = new NightScheduleSyncData
                {
                    UpdatedAtMs = AppSettings.ParseIsoUtcToEpochMsOrZero(s.NightScheduleUpdatedAtUtc),
                    SourceDeviceId = s.NightScheduleSourceDeviceId,
                    ScheduleEnabled = s.ScheduleEnabled,
                    StartHour = s.StartHour,
                    StartMinute = s.StartMinute,
                    DurationMinutes = s.DurationMinutes,
                    EnabledDaysMask = AppSettings.DaysArrayToMask(s.EnabledDays),
                    PreWarningMinutes = s.PreWarningMinutes,
                    ReminderMessage = s.ReminderMessage
                };
            }

            if (flags.Audio)
            {
                payload.AudioPrefs = new AudioPrefsSyncData
                {
                    UpdatedAtMs = AppSettings.ParseIsoUtcToEpochMsOrZero(s.AudioPrefsUpdatedAtUtc),
                    SourceDeviceId = s.AudioPrefsSourceDeviceId,
                    ReminderMode = ReminderModePolicy.ToStorageName(s.GetReminderMode()),
                    MusicVolumePercent = s.MusicVolumePercent,
                    AutoMuteOnLock = s.AutoMuteOnLock
                };
            }

            if (flags.Work)
            {
                payload.WorkGuard = new WorkGuardSyncData
                {
                    UpdatedAtMs = AppSettings.ParseIsoUtcToEpochMsOrZero(s.WorkGuardUpdatedAtUtc),
                    SourceDeviceId = s.WorkGuardSourceDeviceId,
                    Enabled = s.SedentaryGuardEnabled,
                    WorkStartHour = AppSettings.DefaultWorkStartHour,
                    WorkStartMinute = AppSettings.DefaultWorkStartMinute,
                    WorkEndHour = AppSettings.DefaultWorkEndHour,
                    WorkEndMinute = AppSettings.DefaultWorkEndMinute,
                    WorkDaysMask = 62,
                    EyeIntervalMinutes = s.EyeCareIntervalMinutes,
                    EyeDurationSeconds = s.EyeCareDurationSeconds,
                    SedentaryMultiplier = s.SedentaryMultiplier,
                    SedentaryBreakMinutes = s.SedentaryBreakMinutes
                };
            }

            return payload;
        }

        public static bool ShouldRemoteWinLww(
            long remoteUpdatedAtMs,
            string remoteSourceId,
            long localUpdatedAtMs,
            string localSourceId,
            bool localIsWindowsHost)
        {
            if (localUpdatedAtMs <= 0L && remoteUpdatedAtMs <= 0L)
            {
                return !localIsWindowsHost;
            }
            if (remoteUpdatedAtMs > localUpdatedAtMs)
            {
                return true;
            }
            if (remoteUpdatedAtMs < localUpdatedAtMs)
            {
                return false;
            }

            string rId = (remoteSourceId ?? "").Trim().ToLowerInvariant();
            string lId = (localSourceId ?? "").Trim().ToLowerInvariant();
            return string.Compare(rId, lId, StringComparison.Ordinal) > 0;
        }

        public static SyncMergeResult ApplyRemoteState(
            AppSettings local,
            StateExchangePayload remote,
            long nowUtcMs,
            long localActiveScheduledLockEndMs,
            bool localIsWindowsHost)
        {
            return ApplyRemoteState(
                local,
                remote,
                nowUtcMs,
                localActiveScheduledLockEndMs,
                localIsWindowsHost,
                TimeZoneInfo.Local);
        }

        public static SyncMergeResult ApplyRemoteState(
            AppSettings local,
            StateExchangePayload remote,
            long nowUtcMs,
            long localActiveScheduledLockEndMs,
            bool localIsWindowsHost,
            TimeZoneInfo timeZone)
        {
            SyncMergeResult result = new SyncMergeResult();
            if (local == null || remote == null || !local.SyncPaired)
            {
                return result;
            }

            TimeZoneInfo tz = timeZone ?? TimeZoneInfo.Local;
            SyncCategoryFlags effectiveFlags = SyncCategoryFlags.FromSettings(local).IntersectWith(remote.Flags);
            bool settingsChanged = false;
            bool rejectedNightLock = false;
            long alignToSend = 0L;
            long effectiveAlignedEnd = 0L;
            long existingAlignedEnd = AppSettings.ParseIsoUtcToEpochMsOrZero(local.AlignedNightLockEndUtc);
            long effectiveActiveLockEnd = Math.Max(localActiveScheduledLockEndMs, existingAlignedEnd);

            // 1. Night schedule category (intersection + LWW + anti-regret gate)
            if (effectiveFlags.Night && remote.NightSchedule != null)
            {
                long localNightMs = AppSettings.ParseIsoUtcToEpochMsOrZero(local.NightScheduleUpdatedAtUtc);
                bool remoteWins = ShouldRemoteWinLww(
                    remote.NightSchedule.UpdatedAtMs,
                    remote.NightSchedule.SourceDeviceId,
                    localNightMs,
                    local.NightScheduleSourceDeviceId,
                    localIsWindowsHost);

                if (remoteWins)
                {
                    if (effectiveActiveLockEnd > nowUtcMs && IsNightScheduleDowngradeDuringLock(remote.NightSchedule, nowUtcMs, effectiveActiveLockEnd, tz))
                    {
                        rejectedNightLock = true;
                        alignToSend = effectiveActiveLockEnd;
                        SaveDeferredNightIfNewer(local, remote.NightSchedule);
                        settingsChanged = true;
                    }
                    else
                    {
                        ApplyNightScheduleToSettings(local, remote.NightSchedule);
                        local.DeferredNightScheduleJson = "";
                        local.DeferredNightUpdatedAtUtc = "";
                        local.DeferredNightSourceDeviceId = "";
                        result.AcceptedCategories.Add("night");
                        settingsChanged = true;
                    }
                }
                else
                {
                    if (localIsWindowsHost && localNightMs <= 0L && remote.NightSchedule.UpdatedAtMs <= 0L && nowUtcMs > 0L)
                    {
                        local.MarkNightScheduleModified(nowUtcMs);
                        settingsChanged = true;
                    }
                    if (effectiveActiveLockEnd > nowUtcMs && IsNightScheduleDowngradeDuringLock(remote.NightSchedule, nowUtcMs, effectiveActiveLockEnd, tz))
                    {
                        alignToSend = effectiveActiveLockEnd;
                    }
                }
            }

            // LockAlign embedded in StateExchange (never shortens existing lock, capped at +8h)
            if (effectiveFlags.Night && remote.ActiveScheduledLockEndMs > nowUtcMs)
            {
                long maxAllowed = nowUtcMs + SyncConstants.MaxLockAlignMs;
                if (remote.ActiveScheduledLockEndMs <= maxAllowed)
                {
                    long candidateEnd = Math.Max(effectiveActiveLockEnd, remote.ActiveScheduledLockEndMs);
                    if (candidateEnd > effectiveActiveLockEnd)
                    {
                        effectiveActiveLockEnd = candidateEnd;
                    }
                    effectiveAlignedEnd = candidateEnd;
                    if (candidateEnd > existingAlignedEnd)
                    {
                        local.AlignedNightLockEndUtc = AppSettings.FormatEpochMsToIsoUtcOrEmpty(candidateEnd);
                        settingsChanged = true;
                    }
                }
            }

            // 2. Audio preferences category
            if (effectiveFlags.Audio && remote.AudioPrefs != null)
            {
                long localAudioMs = AppSettings.ParseIsoUtcToEpochMsOrZero(local.AudioPrefsUpdatedAtUtc);
                if (ShouldRemoteWinLww(
                    remote.AudioPrefs.UpdatedAtMs,
                    remote.AudioPrefs.SourceDeviceId,
                    localAudioMs,
                    local.AudioPrefsSourceDeviceId,
                    localIsWindowsHost))
                {
                    local.ReminderMode = ReminderModePolicy.ToStorageName(ReminderModePolicy.ParseOrDefault(remote.AudioPrefs.ReminderMode));
                    local.MusicVolumePercent = Clamp(remote.AudioPrefs.MusicVolumePercent, AppSettings.MinMusicVolumePercent, AppSettings.MaxMusicVolumePercent);
                    local.AutoMuteOnLock = remote.AudioPrefs.AutoMuteOnLock;
                    local.AudioPrefsUpdatedAtUtc = AppSettings.FormatEpochMsToIsoUtcOrEmpty(remote.AudioPrefs.UpdatedAtMs);
                    local.AudioPrefsSourceDeviceId = (remote.AudioPrefs.SourceDeviceId ?? "").Trim().ToLowerInvariant();
                    result.AcceptedCategories.Add("audio");
                    settingsChanged = true;
                }
                else if (localIsWindowsHost && localAudioMs <= 0L && remote.AudioPrefs.UpdatedAtMs <= 0L && nowUtcMs > 0L)
                {
                    local.MarkAudioPrefsModified(nowUtcMs);
                    settingsChanged = true;
                }
            }

            // 3. Work guard category (legacy work-window fields are no longer synchronized or applied)
            if (effectiveFlags.Work && remote.WorkGuard != null)
            {
                long localWorkMs = AppSettings.ParseIsoUtcToEpochMsOrZero(local.WorkGuardUpdatedAtUtc);
                if (ShouldRemoteWinLww(
                    remote.WorkGuard.UpdatedAtMs,
                    remote.WorkGuard.SourceDeviceId,
                    localWorkMs,
                    local.WorkGuardSourceDeviceId,
                    localIsWindowsHost))
                {
                    local.SedentaryGuardEnabled = remote.WorkGuard.Enabled;
                    local.EyeCareIntervalMinutes = Clamp(remote.WorkGuard.EyeIntervalMinutes, AppSettings.MinEyeCareIntervalMinutes, AppSettings.MaxEyeCareIntervalMinutes);
                    local.EyeCareDurationSeconds = Clamp(remote.WorkGuard.EyeDurationSeconds, AppSettings.MinEyeCareDurationSeconds, AppSettings.MaxEyeCareDurationSeconds);
                    local.SedentaryMultiplier = Clamp(remote.WorkGuard.SedentaryMultiplier, AppSettings.MinSedentaryMultiplier, AppSettings.MaxSedentaryMultiplier);
                    local.SedentaryBreakMinutes = Clamp(remote.WorkGuard.SedentaryBreakMinutes, AppSettings.MinSedentaryBreakMinutes, AppSettings.MaxSedentaryBreakMinutes);
                    local.WorkGuardUpdatedAtUtc = AppSettings.FormatEpochMsToIsoUtcOrEmpty(remote.WorkGuard.UpdatedAtMs);
                    local.WorkGuardSourceDeviceId = (remote.WorkGuard.SourceDeviceId ?? "").Trim().ToLowerInvariant();
                    result.AcceptedCategories.Add("work");
                    settingsChanged = true;
                }
                else if (localIsWindowsHost && localWorkMs <= 0L && remote.WorkGuard.UpdatedAtMs <= 0L && nowUtcMs > 0L)
                {
                    local.MarkWorkGuardModified(nowUtcMs);
                    settingsChanged = true;
                }
            }

            local.LastSyncUtc = AppSettings.FormatEpochMsToIsoUtcOrEmpty(nowUtcMs);
            local.Sanitize();

            result.SetOutcomes(settingsChanged, false, rejectedNightLock, effectiveAlignedEnd, alignToSend);
            return result;
        }

        public static bool ApplyDeferredNightScheduleIfReady(
            AppSettings local,
            long nowUtcMs,
            long localActiveScheduledLockEndMs)
        {
            if (local == null || string.IsNullOrEmpty(local.DeferredNightScheduleJson))
            {
                return false;
            }

            long alignedEnd = AppSettings.ParseIsoUtcToEpochMsOrZero(local.AlignedNightLockEndUtc);
            long activeEnd = Math.Max(localActiveScheduledLockEndMs, alignedEnd);
            if (activeEnd > nowUtcMs)
            {
                return false;
            }

            NightScheduleSyncData deferred;
            bool parsed = SyncProtocol.TryDeserializeNightSchedule(local.DeferredNightScheduleJson, out deferred);
            local.DeferredNightScheduleJson = "";
            local.DeferredNightUpdatedAtUtc = "";
            local.DeferredNightSourceDeviceId = "";
            if (alignedEnd > 0L && alignedEnd <= nowUtcMs)
            {
                local.AlignedNightLockEndUtc = "";
            }

            if (!parsed || deferred == null)
            {
                local.Sanitize();
                return false;
            }

            long localNightMs = AppSettings.ParseIsoUtcToEpochMsOrZero(local.NightScheduleUpdatedAtUtc);
            if (ShouldRemoteWinLww(deferred.UpdatedAtMs, deferred.SourceDeviceId, localNightMs, local.NightScheduleSourceDeviceId, true))
            {
                ApplyNightScheduleToSettings(local, deferred);
                local.Sanitize();
                return true;
            }

            local.Sanitize();
            return false;
        }

        public static long ApplyIncomingLockAlign(
            AppSettings local,
            LockAlignPayload align,
            long nowUtcMs,
            long localActiveScheduledLockEndMs)
        {
            if (local == null || align == null || !local.SyncPaired)
            {
                return 0L;
            }
            if (!local.SyncNightScheduleEnabled || align.Flags == null || !align.Flags.Night)
            {
                return 0L;
            }
            if (align.ActiveScheduledLockEndMs <= nowUtcMs)
            {
                return 0L;
            }
            if (align.ActiveScheduledLockEndMs > nowUtcMs + SyncConstants.MaxLockAlignMs)
            {
                return 0L;
            }

            long existingAligned = AppSettings.ParseIsoUtcToEpochMsOrZero(local.AlignedNightLockEndUtc);
            long currentEffective = Math.Max(localActiveScheduledLockEndMs, existingAligned);
            long effectiveEnd = Math.Max(currentEffective, align.ActiveScheduledLockEndMs);
            if (effectiveEnd > existingAligned)
            {
                local.AlignedNightLockEndUtc = AppSettings.FormatEpochMsToIsoUtcOrEmpty(effectiveEnd);
                local.Sanitize();
            }
            return effectiveEnd;
        }

        public static bool ShouldAcceptRemoteActivityReset(
            AppSettings local,
            ActivityResetPayload payload,
            long nowUtcMs)
        {
            if (local == null || payload == null || !local.SyncPaired)
            {
                return false;
            }
            if (!local.SyncActivityResetEnabled || payload.Flags == null || !payload.Flags.Activity)
            {
                return false;
            }
            if (!ActivityResetReason.IsValid(payload.Reason))
            {
                return false;
            }
            if (!string.IsNullOrEmpty(local.SyncPeerDeviceId)
                && !string.Equals(local.SyncPeerDeviceId, payload.DeviceId, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            long skew = nowUtcMs >= payload.OccurredAtMs
                ? nowUtcMs - payload.OccurredAtMs
                : payload.OccurredAtMs - nowUtcMs;
            if (skew > SyncConstants.ReplayWindowMs)
            {
                return false;
            }

            return true;
        }

        public static bool IsNightScheduleDowngradeDuringLock(
            NightScheduleSyncData incoming,
            long nowUtcMs,
            long localActiveScheduledLockEndMs,
            TimeZoneInfo timeZone)
        {
            if (localActiveScheduledLockEndMs <= nowUtcMs)
            {
                return false;
            }
            if (incoming == null || !incoming.ScheduleEnabled)
            {
                return true;
            }

            TimeZoneInfo tz = timeZone ?? TimeZoneInfo.Local;
            DateTime nowUtc = SyncPlatformHelper.FromEpochMs(nowUtcMs);
            DateTime localNow = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, tz);

            SchedulePolicy incomingPolicy = new SchedulePolicy(
                new TimeSpan(Clamp(incoming.StartHour, 0, 23), Clamp(incoming.StartMinute, 0, 59), 0),
                TimeSpan.FromMinutes(Clamp(incoming.DurationMinutes, AppSettings.MinDurationMinutes, AppSettings.MaxDurationMinutes)),
                AppSettings.MaskToDaysArray(incoming.EnabledDaysMask),
                true);

            TimeSpan remaining = incomingPolicy.GetRemainingLockDuration(localNow);
            if (remaining <= TimeSpan.Zero)
            {
                return true;
            }

            long incomingEndMs = nowUtcMs + (long)Math.Round(remaining.TotalMilliseconds);
            return incomingEndMs < localActiveScheduledLockEndMs;
        }

        private static void SaveDeferredNightIfNewer(AppSettings local, NightScheduleSyncData incoming)
        {
            long existingMs = AppSettings.ParseIsoUtcToEpochMsOrZero(local.DeferredNightUpdatedAtUtc);
            if (string.IsNullOrEmpty(local.DeferredNightScheduleJson)
                || ShouldRemoteWinLww(incoming.UpdatedAtMs, incoming.SourceDeviceId, existingMs, local.DeferredNightSourceDeviceId, false))
            {
                local.DeferredNightScheduleJson = SyncProtocol.SerializeNightSchedule(incoming);
                local.DeferredNightUpdatedAtUtc = AppSettings.FormatEpochMsToIsoUtcOrEmpty(incoming.UpdatedAtMs);
                local.DeferredNightSourceDeviceId = (incoming.SourceDeviceId ?? "").Trim().ToLowerInvariant();
            }
        }

        private static void ApplyNightScheduleToSettings(AppSettings local, NightScheduleSyncData night)
        {
            local.ScheduleEnabled = night.ScheduleEnabled;
            local.StartHour = Clamp(night.StartHour, 0, 23);
            local.StartMinute = Clamp(night.StartMinute, 0, 59);
            local.DurationMinutes = Clamp(night.DurationMinutes, AppSettings.MinDurationMinutes, AppSettings.MaxDurationMinutes);
            local.EnabledDays = AppSettings.MaskToDaysArray(night.EnabledDaysMask);
            local.PreWarningMinutes = (night.PreWarningMinutes < 0 || night.PreWarningMinutes > 60) ? 5 : night.PreWarningMinutes;
            local.ReminderMessage = string.IsNullOrWhiteSpace(night.ReminderMessage) ? "該去睡覺了" : night.ReminderMessage.Trim();
            local.NightScheduleUpdatedAtUtc = AppSettings.FormatEpochMsToIsoUtcOrEmpty(night.UpdatedAtMs);
            local.NightScheduleSourceDeviceId = (night.SourceDeviceId ?? "").Trim().ToLowerInvariant();
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
