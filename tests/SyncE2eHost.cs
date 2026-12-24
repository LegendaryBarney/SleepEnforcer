using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using SleepEnforcer;

// Real Windows cross-process E2E host for R-20261224-sync-fix-and-ux-v2 (design.md §4.1).
// ZERO foreground windows: never calls Show / ShowDialog / Activate / MessageBox.Show / Application.Run.
// ZERO single-instance Mutex, ZERO DPAPI / AppData writes.
internal static class SyncE2eHostProgram
{
    private sealed class InMemoryKeyProtector : ISyncKeyProtector
    {
        public string Protect(byte[] masterKey)
        {
            return "E2E:" + Convert.ToBase64String(masterKey);
        }

        public bool TryUnprotect(string protectedBase64, out byte[] masterKey)
        {
            masterKey = null;
            if (string.IsNullOrEmpty(protectedBase64) || !protectedBase64.StartsWith("E2E:", StringComparison.Ordinal))
            {
                return false;
            }
            byte[] decoded = Convert.FromBase64String(protectedBase64.Substring(4));
            if (decoded.Length != 32)
            {
                return false;
            }
            masterKey = decoded;
            return true;
        }
    }

    private static readonly object StateLock = new object();
    private static readonly object ClockLock = new object();
    private static int _clockOffsetSeconds;
    private static long _activeLockEndMs;
    private static bool _lastRejectedNightLock;
    private static AppSettings _settings;
    private static SyncCoordinator _coordinator;
    private static SettingsForm _hiddenForm;
    private static readonly ConcurrentQueue<Action> MainThreadActions = new ConcurrentQueue<Action>();
    private static readonly List<string> StateHistory = new List<string>();
    private static int _offlineTransitionsAfterPair;
    private static bool _trackTransitions;

    [STAThread]
    private static int Main()
    {
        Console.InputEncoding = new UTF8Encoding(false);
        Console.OutputEncoding = new UTF8Encoding(false);

        _settings = new AppSettings();
        _settings.DeviceId = "a1b2c3d4e5f60708";
        _settings.ScheduleEnabled = true;
        _settings.StartHour = 2;
        _settings.StartMinute = 0;
        _settings.DurationMinutes = 60;
        _settings.MusicVolumePercent = 60;
        _settings.SedentaryGuardEnabled = true;
        _settings.EyeCareIntervalMinutes = 25;
        _settings.EyeCareDurationSeconds = 40;
        _settings.SedentaryMultiplier = 2;
        _settings.SedentaryBreakMinutes = 5;
        _settings.SyncNightScheduleEnabled = true;
        _settings.SyncAudioPreferencesEnabled = true;
        _settings.SyncWorkGuardEnabled = true;
        _settings.SyncActivityResetEnabled = true;

        _hiddenForm = new SettingsForm(
            _settings.Clone(),
            null,
            delegate { },
            delegate { },
            null,
            delegate { },
            delegate { },
            delegate { return ""; });
        // Ensure form stays strictly invisible (formVisible == false) for the entire host lifetime.

        Func<DateTime> clock = delegate
        {
            lock (ClockLock)
            {
                return DateTime.UtcNow.AddSeconds(_clockOffsetSeconds);
            }
        };

        _coordinator = new SyncCoordinator(
            _settings,
            new InMemoryKeyProtector(),
            clock,
            delegate { return Interlocked.Read(ref _activeLockEndMs); },
            TimeZoneInfo.Local,
            0,
            0,
            false,
            true,
            true);

        _coordinator.PairingCompleted += delegate(AppSettings updated)
        {
            lock (StateLock)
            {
                _settings = updated.Clone();
                _trackTransitions = true;
                RefreshHiddenForm(_settings.Clone());
            }
        };

        _coordinator.RemoteSettingsApplied += delegate(AppSettings updated, SyncMergeResult merge)
        {
            lock (StateLock)
            {
                _settings = updated.Clone();
                if (merge != null && merge.RejectedNightLockActive)
                {
                    _lastRejectedNightLock = true;
                }
                RefreshHiddenForm(_settings.Clone());
            }
        };

        _coordinator.LastSyncUtcUpdated += delegate(string lastSyncUtc, string peerLastIp)
        {
            lock (StateLock)
            {
                _settings.LastSyncUtc = lastSyncUtc ?? "";
                if (!string.IsNullOrEmpty(peerLastIp))
                {
                    _settings.SyncPeerLastIp = peerLastIp;
                }
                RefreshHiddenForm(_settings.Clone());
            }
        };

        _coordinator.RemoteLockAlignReceived += delegate(long endMs, string msg, string range)
        {
            lock (StateLock)
            {
                _settings.AlignedNightLockEndUtc = AppSettings.FormatEpochMsToIsoUtcOrEmpty(endMs);
                RefreshHiddenForm(_settings.Clone());
            }
        };

        _coordinator.RemoteUnpaired += delegate
        {
            lock (StateLock)
            {
                _settings.SyncPaired = false;
                _settings.SyncPairedKeyProtected = "";
                _settings.SyncPeerDeviceId = "";
                RefreshHiddenForm(_settings.Clone());
            }
        };

        _coordinator.StatusChanged += delegate(SyncStatusSnapshot snap)
        {
            lock (StateLock)
            {
                StateHistory.Add(snap.State.ToString());
                if (_trackTransitions && snap.State == SyncConnectionState.Offline)
                {
                    _offlineTransitionsAfterPair++;
                }
            }
        };

        _coordinator.Start();
        Console.WriteLine("READY port=" + _coordinator.TcpListenPort);
        Console.Out.Flush();

        try
        {
            string line;
            while ((line = Console.ReadLine()) != null)
            {
                line = line.Trim();
                if (line.Length == 0)
                {
                    continue;
                }

                string response = HandleCommand(line);
                Console.WriteLine(response);
                Console.Out.Flush();
                if (line == "QUIT")
                {
                    break;
                }
            }
        }
        finally
        {
            try { _coordinator.Dispose(); } catch { }
            try { _hiddenForm.Dispose(); } catch { }
        }

        return 0;
    }

    private static void EnqueueUiAction(Action action)
    {
        MainThreadActions.Enqueue(action);
    }

    private static void DrainUiActions()
    {
        Action act;
        while (MainThreadActions.TryDequeue(out act))
        {
            try { act(); } catch (Exception ex) { Console.Error.WriteLine("UI action err: " + ex.Message); }
        }
    }

    private static void RefreshHiddenForm(AppSettings snapshot)
    {
        EnqueueUiAction(delegate
        {
            if (_hiddenForm != null && !_hiddenForm.IsDisposed)
            {
                // Mirrors SleepEnforcerAppContext.RefreshSettingsFormAfterExternalChange for hidden tray form.
                _hiddenForm.RefreshFromSettings(snapshot);
            }
        });
    }

    private static string HandleCommand(string line)
    {
        DrainUiActions();
        string[] parts = line.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        string cmd = parts[0].ToUpperInvariant();

        switch (cmd)
        {
            case "START_PAIRING":
                PairingSessionInfo info = _coordinator.StartPairingSession();
                lock (StateLock)
                {
                    _trackTransitions = false;
                    _offlineTransitionsAfterPair = 0;
                    StateHistory.Clear();
                }
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "OK sessionId={0} qr={1} pin={2} ip={3} port={4}",
                    info.SessionIdHex,
                    info.QrUri,
                    info.Pin6,
                    info.HostIp,
                    info.ListenPort);

            case "GET_STATE":
                DrainUiActions();
                SyncStatusSnapshot snap = _coordinator.GetStatusSnapshot();
                lock (StateLock)
                {
                    long nightTs = AppSettings.ParseIsoUtcToEpochMsOrZero(_settings.NightScheduleUpdatedAtUtc);
                    long alignedEnd = AppSettings.ParseIsoUtcToEpochMsOrZero(_settings.AlignedNightLockEndUtc);
                    string formStart = _hiddenForm.NightStartTimeTextForTest;
                    int formEyeInt = _hiddenForm.EyeIntervalForTest;
                    int formDur = _hiddenForm.NightDurationForTest;
                    return string.Format(
                        CultureInfo.InvariantCulture,
                        "OK state={0} paired={1} start={2:D2}:{3:D2} dur={4} vol={5} mode={6} eyeInt={7} eyeDur={8} mult={9} breakMin={10} nightTs={11} lastSync={12} formVisible={13} formStart={14} formDur={15} formEyeInt={16} alignedEnd={17} rejected={18} deferred={19} offlineFlashes={20}",
                        snap.State,
                        _settings.SyncPaired ? "true" : "false",
                        _settings.StartHour,
                        _settings.StartMinute,
                        _settings.DurationMinutes,
                        _settings.MusicVolumePercent,
                        _settings.ReminderMode,
                        _settings.EyeCareIntervalMinutes,
                        _settings.EyeCareDurationSeconds,
                        _settings.SedentaryMultiplier,
                        _settings.SedentaryBreakMinutes,
                        nightTs,
                        string.IsNullOrEmpty(_settings.LastSyncUtc) ? "-" : _settings.LastSyncUtc,
                        _hiddenForm.Visible ? "true" : "false",
                        formStart,
                        formDur,
                        formEyeInt,
                        alignedEnd,
                        _lastRejectedNightLock ? "true" : "false",
                        !string.IsNullOrEmpty(_settings.DeferredNightScheduleJson) ? "true" : "false",
                        _offlineTransitionsAfterPair);
                }

            case "SET_NIGHT":
                // SET_NIGHT <h> <m> <dur> <tsMs>
                if (parts.Length < 5) return "ERR usage";
                lock (StateLock)
                {
                    _settings.StartHour = int.Parse(parts[1], CultureInfo.InvariantCulture);
                    _settings.StartMinute = int.Parse(parts[2], CultureInfo.InvariantCulture);
                    _settings.DurationMinutes = int.Parse(parts[3], CultureInfo.InvariantCulture);
                    long ts = long.Parse(parts[4], CultureInfo.InvariantCulture);
                    _settings.NightScheduleUpdatedAtUtc = ts > 0 ? AppSettings.FormatEpochMsToIsoUtcOrEmpty(ts) : "";
                    _settings.NightScheduleSourceDeviceId = ts > 0 ? _settings.DeviceId : "";
                    _settings.Sanitize();
                    _coordinator.NotifyLocalSettingsChanged(_settings.Clone());
                    RefreshHiddenForm(_settings.Clone());
                    DrainUiActions();
                }
                return "OK";

            case "SET_AUDIO":
                // SET_AUDIO <mode> <vol> <mute> <tsMs>
                if (parts.Length < 5) return "ERR usage";
                lock (StateLock)
                {
                    _settings.ReminderMode = parts[1];
                    _settings.MusicVolumePercent = int.Parse(parts[2], CultureInfo.InvariantCulture);
                    _settings.AutoMuteOnLock = bool.Parse(parts[3]);
                    long ts = long.Parse(parts[4], CultureInfo.InvariantCulture);
                    _settings.AudioPrefsUpdatedAtUtc = ts > 0 ? AppSettings.FormatEpochMsToIsoUtcOrEmpty(ts) : "";
                    _settings.AudioPrefsSourceDeviceId = ts > 0 ? _settings.DeviceId : "";
                    _settings.Sanitize();
                    _coordinator.NotifyLocalSettingsChanged(_settings.Clone());
                    RefreshHiddenForm(_settings.Clone());
                    DrainUiActions();
                }
                return "OK";

            case "SET_WORK":
                // SET_WORK <en> <eyeInt> <eyeDur> <mult> <breakMin> <tsMs>
                if (parts.Length < 7) return "ERR usage";
                lock (StateLock)
                {
                    _settings.SedentaryGuardEnabled = bool.Parse(parts[1]);
                    _settings.EyeCareIntervalMinutes = int.Parse(parts[2], CultureInfo.InvariantCulture);
                    _settings.EyeCareDurationSeconds = int.Parse(parts[3], CultureInfo.InvariantCulture);
                    _settings.SedentaryMultiplier = int.Parse(parts[4], CultureInfo.InvariantCulture);
                    _settings.SedentaryBreakMinutes = int.Parse(parts[5], CultureInfo.InvariantCulture);
                    long ts = long.Parse(parts[6], CultureInfo.InvariantCulture);
                    _settings.WorkGuardUpdatedAtUtc = ts > 0 ? AppSettings.FormatEpochMsToIsoUtcOrEmpty(ts) : "";
                    _settings.WorkGuardSourceDeviceId = ts > 0 ? _settings.DeviceId : "";
                    _settings.Sanitize();
                    _coordinator.NotifyLocalSettingsChanged(_settings.Clone());
                    RefreshHiddenForm(_settings.Clone());
                    DrainUiActions();
                }
                return "OK";

            case "SET_FLAGS":
                // SET_FLAGS <n> <a> <w> <act>
                if (parts.Length < 5) return "ERR usage";
                lock (StateLock)
                {
                    _settings.SyncNightScheduleEnabled = bool.Parse(parts[1]);
                    _settings.SyncAudioPreferencesEnabled = bool.Parse(parts[2]);
                    _settings.SyncWorkGuardEnabled = bool.Parse(parts[3]);
                    _settings.SyncActivityResetEnabled = bool.Parse(parts[4]);
                    _coordinator.UpdateSettingsSnapshot(_settings.Clone());
                }
                return "OK";

            case "SET_ACTIVE_LOCK":
                if (parts.Length < 2) return "ERR usage";
                long endMs = long.Parse(parts[1], CultureInfo.InvariantCulture);
                Interlocked.Exchange(ref _activeLockEndMs, endMs);
                lock (StateLock)
                {
                    _lastRejectedNightLock = false;
                }
                return "OK";

            case "ADVANCE_CLOCK":
                if (parts.Length < 2) return "ERR usage";
                int deltaSec = int.Parse(parts[1], CultureInfo.InvariantCulture);
                lock (ClockLock)
                {
                    _clockOffsetSeconds += deltaSec;
                }
                _coordinator.EvaluateLiveness();
                SyncStatusSnapshot after = _coordinator.GetStatusSnapshot();
                return "OK state=" + after.State;

            case "RESET_FLASHES":
                lock (StateLock)
                {
                    _offlineTransitionsAfterPair = 0;
                    _trackTransitions = true;
                }
                return "OK";

            case "STOP_LISTENER":
                _coordinator.Dispose();
                return "OK";

            case "QUIT":
                return "OK";

            default:
                return "ERR unknown_cmd=" + cmd;
        }
    }
}
