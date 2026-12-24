using System;
using System.ComponentModel;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SleepEnforcer
{
    /// <summary>
    /// Headless Windows Forms ApplicationContext:
    /// - Resides silently in the Windows System Tray (no console window, no exit menu item).
    /// - Provides a clean WinForms Settings GUI (double-click tray icon or right-click -> 開啟設定視窗).
    /// - Checks lock schedule immediately on launch (for reboot persistence during active window).
    /// - Supports pre-lock save-work notifications and safe short-duration test locks.
    /// </summary>
    public sealed class SleepEnforcerAppContext : ApplicationContext
    {
        private enum BalloonKind
        {
            None = 0,
            Update = 1,
            PreLock = 2,
            EyeCarePreWarning = 3,
            SedentaryPreWarning = 4
        }

        private readonly string _settingsPath;
        private readonly object _settingsSync = new object();
        private AppSettings _settings;
        private SchedulePolicy _schedulePolicy;
        private readonly LockSessionController _lockController;
        private readonly SedentaryBreakStateMachine _sedentaryStateMachine;
        private readonly SedentaryBreakController _sedentaryController;
        private readonly ActiveInputDetector _activeInputDetector;
        private readonly ISleepMelodyPlayer _melodyPlayer;
        private readonly WindowsMuteGuard _muteGuard;
        private readonly SemanticVersion _currentVersion;
        private readonly UpdateCoordinator _updateCoordinator;
        private readonly SyncCoordinator _syncCoordinator;
        private readonly string _updatedFromVersion;
        private readonly NotifyIcon _notifyIcon;
        private readonly ContextMenuStrip _trayMenu;
        private readonly ToolStripMenuItem _openSettingsMenuItem;
        private readonly ToolStripMenuItem _checkUpdateMenuItem;
        private readonly ToolStripMenuItem _scheduleMenuItem;
        private readonly ToolStripMenuItem _statusMenuItem;
        private readonly ToolStripMenuItem _workGuardStatusMenuItem;
        private readonly ToolStripMenuItem _autoStartMenuItem;
        private readonly Icon _standbyIcon;
        private readonly Icon _lockedIcon;
        private readonly System.Windows.Forms.Timer _pollTimer;
        private readonly SynchronizationContext _uiContext;
        private readonly EventWaitHandle _showSettingsSignal;
        private readonly RegisteredWaitHandle _signalRegistration;
        private System.Threading.Timer _residualCleanupTimer;

        private SettingsForm _settingsForm;
        private SedentaryTickSnapshot _lastSedentarySnapshot;
        private DateTime? _testLockEndUtc;
        private DateTime _lastPrimaryWarningForStart = DateTime.MinValue;
        private DateTime _lastOneMinuteWarningForStart = DateTime.MinValue;
        private BalloonKind _lastBalloonKind = BalloonKind.None;
        private bool _wasGuardBusy;
        private bool _autoApplyAfterDownload;
        private bool _pendingUpdatedNotice;
        private bool _exitingForUpdate;
        private bool _disposed;

        public SleepEnforcerAppContext(
            AppSettings initialSettings,
            string settingsPath,
            bool openSettingsOnLaunch,
            EventWaitHandle showSettingsSignal)
            : this(initialSettings, settingsPath, openSettingsOnLaunch, showSettingsSignal, "")
        {
        }

        public SleepEnforcerAppContext(
            AppSettings initialSettings,
            string settingsPath,
            bool openSettingsOnLaunch,
            EventWaitHandle showSettingsSignal,
            string updatedFromVersion)
        {
            _settingsPath = settingsPath;
            _settings = initialSettings.Clone();
            _schedulePolicy = _settings.ToSchedulePolicy();
            _lockController = new LockSessionController();
            _sedentaryStateMachine = new SedentaryBreakStateMachine(_settings, DateTime.Now, DateTime.UtcNow);
            _sedentaryController = new SedentaryBreakController();
            _sedentaryController.SetSavedBannerPosition(_settings.HasCustomEyeCareBannerPos, _settings.EyeCareBannerX, _settings.EyeCareBannerY);
            _sedentaryController.BannerDismissRequested += OnSedentaryBannerDismissed;
            _sedentaryController.BannerPositionChanged += OnSedentaryBannerPositionChanged;
            _sedentaryController.EmergencyUnlockCompleted += HandleSedentaryEmergencyUnlock;
            _activeInputDetector = new ActiveInputDetector();
            _melodyPlayer = new WindowsSleepMelodyPlayer();
            _muteGuard = new WindowsMuteGuard();
            _uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
            _showSettingsSignal = showSettingsSignal;
            _currentVersion = ResolveCurrentSemanticVersion();
            _updatedFromVersion = updatedFromVersion ?? "";
            _pendingUpdatedNotice = !string.IsNullOrEmpty(_updatedFromVersion);

            IUpdateHttpClient updateHttp = new UpdateHttpClient(_currentVersion.ToString());
            IUpdateSettingsStore updateStore = new AppSettingsUpdateStore(
                GetCurrentSettingsSnapshot,
                SaveUpdateMetadataFields);
            IUpdateApplier updateApplier = new WindowsUpdateApplier();
            _updateCoordinator = new UpdateCoordinator(
                _currentVersion,
                updateHttp,
                updateStore,
                updateApplier,
                IsGuardBusy,
                null,
                Application.ExecutablePath,
                true);
            _updateCoordinator.StatusChanged += OnUpdateStatusChanged;
            _updateCoordinator.ReminderRequested += OnUpdateReminderRequested;

            _syncCoordinator = new SyncCoordinator(
                GetCurrentSettingsSnapshot(),
                new DpapiSyncKeyProtector(),
                delegate { return DateTime.UtcNow; },
                GetActiveScheduledLockEndMs,
                TimeZoneInfo.Local,
                _settings.SyncListenPort,
                SyncConstants.DiscoveryUdpPort,
                true,
                false,
                false);
            _syncCoordinator.PairingCompleted += OnSyncPairingCompleted;
            _syncCoordinator.RemoteSettingsApplied += OnSyncRemoteSettingsApplied;
            _syncCoordinator.LastSyncUtcUpdated += OnSyncLastSyncUtcUpdated;
            _syncCoordinator.RemoteActivityResetReceived += OnSyncRemoteActivityResetReceived;
            _syncCoordinator.RemoteLockAlignReceived += OnSyncRemoteLockAlignReceived;
            _syncCoordinator.RemoteUnpaired += OnSyncRemoteUnpaired;
            _syncCoordinator.StatusChanged += OnSyncStatusChanged;

            _standbyIcon = TrayIconFactory.CreateStatusIcon(false);
            _lockedIcon = TrayIconFactory.CreateStatusIcon(true);

            // Sync auto-start registry entry with saved setting.
            bool autoStartOk = AutoStartManager.SetEnabled(_settings.AutoStartEnabled);

            // Tray menu: provides GUI Settings access, strictly NO Exit/Unlock backdoor per SRS.
            _trayMenu = new ContextMenuStrip();

            ToolStripMenuItem headerItem = new ToolStripMenuItem("SleepEnforcer 強制睡眠守護");
            headerItem.Enabled = false;

            _openSettingsMenuItem = new ToolStripMenuItem("開啟設定與測試視窗...");
            _openSettingsMenuItem.Font = new Font(_openSettingsMenuItem.Font, FontStyle.Bold);
            _openSettingsMenuItem.Click += delegate { ShowSettingsWindow(); };

            _checkUpdateMenuItem = new ToolStripMenuItem("檢查更新...");
            _checkUpdateMenuItem.Click += delegate { OnCheckUpdateMenuClick(); };

            _scheduleMenuItem = new ToolStripMenuItem();
            _scheduleMenuItem.Enabled = false;

            _statusMenuItem = new ToolStripMenuItem("狀態：初始化中...");
            _statusMenuItem.Enabled = false;

            _workGuardStatusMenuItem = new ToolStripMenuItem("工作護眼：初始化中...");
            _workGuardStatusMenuItem.Enabled = false;

            _autoStartMenuItem = new ToolStripMenuItem();
            _autoStartMenuItem.Enabled = false;
            UpdateAutoStartMenuLabel(autoStartOk);

            _trayMenu.Items.Add(headerItem);
            _trayMenu.Items.Add(_openSettingsMenuItem);
            _trayMenu.Items.Add(_checkUpdateMenuItem);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add(_scheduleMenuItem);
            _trayMenu.Items.Add(_statusMenuItem);
            _trayMenu.Items.Add(_workGuardStatusMenuItem);
            _trayMenu.Items.Add(_autoStartMenuItem);
            _trayMenu.Opening += OnTrayMenuOpening;

            _notifyIcon = new NotifyIcon();
            _notifyIcon.Icon = _standbyIcon;
            _notifyIcon.ContextMenuStrip = _trayMenu;
            _notifyIcon.DoubleClick += delegate { ShowSettingsWindow(); };
            _notifyIcon.BalloonTipClicked += OnNotifyBalloonClicked;
            _notifyIcon.Visible = true;

            UpdateTrayVisuals(false);

            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            AppDomain.CurrentDomain.ProcessExit += OnProcessExit;

            if (_showSettingsSignal != null)
            {
                _signalRegistration = ThreadPool.RegisterWaitForSingleObject(
                    _showSettingsSignal,
                    OnExternalShowSettingsSignal,
                    null,
                    -1,
                    false);
            }

            // Recover persisted auto-mute state before evaluating schedule.
            bool inActiveWindow = _schedulePolicy.GetRemainingLockDuration(DateTime.Now) > TimeSpan.Zero;
            _muteGuard.RecoverOnStartup(DateTime.UtcNow, inActiveWindow);

            // Immediately check schedule on startup (cross-reboot protection during active window).
            EvaluateState();

            if (openSettingsOnLaunch && !IsGuardBusy())
            {
                ShowSettingsWindow();
            }

            _pollTimer = new System.Windows.Forms.Timer();
            _pollTimer.Interval = 250;
            _pollTimer.Tick += delegate { EvaluateState(); };
            _pollTimer.Start();

            // Clean up .bak/.new/temp update residuals shortly after startup.
            _residualCleanupTimer = new System.Threading.Timer(
                OnResidualCleanupTick,
                null,
                2000,
                Timeout.Infinite);

            TryShowPendingUpdatedNotice();
            _updateCoordinator.StartBackgroundSchedule();
            try
            {
                _syncCoordinator.Start();
            }
            catch
            {
            }
        }

        private void OnExternalShowSettingsSignal(object state, bool timedOut)
        {
            if (_disposed || timedOut)
            {
                return;
            }

            _uiContext.Post(delegate
            {
                if (!_disposed)
                {
                    ShowSettingsWindow();
                }
            }, null);
        }

        private void ShowSettingsWindow()
        {
            ShowSettingsWindow(false);
        }

        private static SemanticVersion ResolveCurrentSemanticVersion()
        {
            try
            {
                Version v = Assembly.GetExecutingAssembly().GetName().Version;
                if (v != null)
                {
                    return new SemanticVersion(
                        Math.Max(0, v.Major),
                        Math.Max(0, v.Minor),
                        Math.Max(0, v.Build));
                }
            }
            catch
            {
            }
            return new SemanticVersion(2, 5, 0);
        }

        private bool IsGuardBusy()
        {
            return _lockController.IsLocked || _testLockEndUtc.HasValue || _sedentaryController.IsOverlayActive;
        }

        private AppSettings GetCurrentSettingsSnapshot()
        {
            lock (_settingsSync)
            {
                return _settings.Clone();
            }
        }

        private void SaveUpdateMetadataFields(AppSettings updated)
        {
            if (updated == null)
            {
                return;
            }

            lock (_settingsSync)
            {
                AppSettings merged = _settings.Clone();
                merged.LastUpdateCheckUtc = updated.LastUpdateCheckUtc;
                merged.SkippedUpdateVersion = updated.SkippedUpdateVersion;
                merged.SnoozedUpdateVersion = updated.SnoozedUpdateVersion;
                merged.SnoozedUntilUtc = updated.SnoozedUntilUtc;
                _settings = merged.Sanitize();
                AppSettings.Save(_settings, _settingsPath);
            }
        }

        private void OnResidualCleanupTick(object state)
        {
            if (_disposed || _exitingForUpdate)
            {
                return;
            }

            try
            {
                UpdateApplier.CleanupResidualFiles(
                    Application.ExecutablePath,
                    UpdateApplier.GetDefaultUpdatesDirectory());
            }
            catch
            {
            }
        }

        private void ShowTypedBalloonTip(BalloonKind kind, int timeoutMs, string title, string text, ToolTipIcon icon)
        {
            _lastBalloonKind = kind;
            _notifyIcon.ShowBalloonTip(timeoutMs, title, text, icon);
        }

        private void OnNotifyBalloonClicked(object sender, EventArgs e)
        {
            BalloonKind kind = _lastBalloonKind;
            _lastBalloonKind = BalloonKind.None;

            // Only Update and PreLock balloons open the settings window;
            // clicking EyeCare / Sedentary pre-warning balloons must never steal focus from games.
            if (kind != BalloonKind.Update && kind != BalloonKind.PreLock)
            {
                return;
            }

            if (_disposed || IsGuardBusy())
            {
                return;
            }
            ShowSettingsWindow();
        }

        private void OnCheckUpdateMenuClick()
        {
            if (_disposed || IsGuardBusy())
            {
                return;
            }

            ShowSettingsWindow();
            UpdateStatusSnapshot snapshot = _updateCoordinator.GetSnapshot();
            if (snapshot.Candidate == null &&
                snapshot.State != UpdateState.Checking &&
                snapshot.State != UpdateState.Downloading &&
                snapshot.State != UpdateState.Verifying &&
                snapshot.State != UpdateState.Applying)
            {
                _updateCoordinator.CheckForUpdatesAsync(true);
            }
        }

        private void OnUpdateStatusChanged(object sender, UpdateStatusSnapshot snapshot)
        {
            if (_disposed || snapshot == null)
            {
                return;
            }

            _uiContext.Post(delegate
            {
                if (_disposed)
                {
                    return;
                }

                UpdateCheckUpdateMenuLabel(snapshot);

                if (_settingsForm != null && !_settingsForm.IsDisposed)
                {
                    _settingsForm.ApplyUpdateSnapshot(snapshot);
                }

                if (_autoApplyAfterDownload)
                {
                    if (snapshot.State == UpdateState.ReadyToInstall)
                    {
                        _autoApplyAfterDownload = false;
                        if (!IsGuardBusy())
                        {
                            TryPerformApplyUpdate();
                        }
                    }
                    else if (snapshot.State == UpdateState.Error || snapshot.State == UpdateState.UpdateAvailable)
                    {
                        _autoApplyAfterDownload = false;
                    }
                }
            }, null);
        }

        private void OnUpdateReminderRequested(object sender, UpdateCandidate candidate)
        {
            if (_disposed || candidate == null)
            {
                return;
            }

            _uiContext.Post(delegate
            {
                if (_disposed || _exitingForUpdate || IsGuardBusy())
                {
                    return;
                }

                ShowTypedBalloonTip(
                    BalloonKind.Update,
                    7000,
                    "SleepEnforcer 發現新版本 v" + candidate.Version.ToString(),
                    "點擊此通知開啟設定視窗檢視更新說明並一鍵升級（不會自動重啟）。",
                    ToolTipIcon.Info);
            }, null);
        }

        private void TryShowPendingUpdatedNotice()
        {
            if (!_pendingUpdatedNotice || _disposed || _exitingForUpdate || IsGuardBusy())
            {
                return;
            }

            _pendingUpdatedNotice = false;
            ShowTypedBalloonTip(
                BalloonKind.Update,
                7000,
                "SleepEnforcer 已更新至 v" + _currentVersion.ToString(),
                "既有設定與開機自啟已完整保留。",
                ToolTipIcon.Info);
        }

        private void UpdateCheckUpdateMenuLabel(UpdateStatusSnapshot snapshot)
        {
            if (_checkUpdateMenuItem == null)
            {
                return;
            }

            bool hasNewVersion = snapshot != null &&
                snapshot.Candidate != null &&
                (snapshot.State == UpdateState.UpdateAvailable || snapshot.State == UpdateState.ReadyToInstall);

            _checkUpdateMenuItem.Text = hasNewVersion
                ? "有新版本 v" + snapshot.Candidate.Version.ToString() + " 可更新..."
                : "檢查更新...";
        }

        private void OnRequestStartOrApplyUpdate()
        {
            if (_disposed || _exitingForUpdate)
            {
                return;
            }

            UpdateStatusSnapshot snapshot = _updateCoordinator.GetSnapshot();
            if (snapshot.State == UpdateState.ReadyToInstall)
            {
                TryPerformApplyUpdate();
                return;
            }

            if (snapshot.State == UpdateState.UpdateAvailable || snapshot.State == UpdateState.Error)
            {
                if (snapshot.Candidate != null)
                {
                    _autoApplyAfterDownload = true;
                    if (!_updateCoordinator.StartDownloadAndVerifyAsync())
                    {
                        _autoApplyAfterDownload = false;
                    }
                }
            }
        }

        private void TryPerformApplyUpdate()
        {
            if (_disposed || _exitingForUpdate)
            {
                return;
            }

            if (IsGuardBusy())
            {
                if (_settingsForm != null && !_settingsForm.IsDisposed)
                {
                    _settingsForm.ApplyUpdateSnapshot(_updateCoordinator.GetSnapshot());
                }
                return;
            }

            string errorMessage;
            if (_updateCoordinator.TryLaunchVerifiedUpdate(out errorMessage))
            {
                ExitForUpdate();
            }
        }

        private void ExitForUpdate()
        {
            if (_exitingForUpdate)
            {
                return;
            }
            _exitingForUpdate = true;

            try
            {
                if (_pollTimer != null)
                {
                    _pollTimer.Stop();
                }
            }
            catch
            {
            }

            try
            {
                if (_residualCleanupTimer != null)
                {
                    _residualCleanupTimer.Dispose();
                    _residualCleanupTimer = null;
                }
            }
            catch
            {
            }

            try
            {
                _melodyPlayer.Stop();
            }
            catch
            {
            }

            try
            {
                if (_syncCoordinator != null)
                {
                    _syncCoordinator.Dispose();
                }
            }
            catch
            {
            }

            try
            {
                _sedentaryController.ForceReleaseAll();
            }
            catch
            {
            }

            try
            {
                _muteGuard.RestoreOnProcessExit(false);
            }
            catch
            {
            }

            try
            {
                if (_settingsForm != null && !_settingsForm.IsDisposed)
                {
                    _settingsForm.ForceClose();
                }
            }
            catch
            {
            }

            try
            {
                _notifyIcon.Visible = false;
            }
            catch
            {
            }

            ExitThread();
        }

        private void ShowSettingsWindow(bool selectWorkTab)
        {
            if (IsGuardBusy())
            {
                return;
            }

            if (_settingsForm == null || _settingsForm.IsDisposed)
            {
                SettingsSyncHooks syncHooks = new SettingsSyncHooks
                {
                    GetStatusSnapshot = delegate { return _syncCoordinator.GetStatusSnapshot(); },
                    StartPairingSession = delegate { return _syncCoordinator.StartPairingSession(); },
                    CancelPairingSession = delegate { _syncCoordinator.CancelPairingSession(); },
                    TriggerImmediateSync = delegate { return _syncCoordinator.TriggerImmediateSync(); },
                    Unpair = OnUserRequestedUnpair,
                    IsRecentlyResetByRemote = delegate
                    {
                        return _lastSedentarySnapshot != null && _lastSedentarySnapshot.IsRecentlyResetByRemote;
                    }
                };

                _settingsForm = new SettingsForm(
                    GetCurrentSettingsSnapshot(),
                    _standbyIcon,
                    OnSettingsSaved,
                    OnRequestTestLock,
                    _melodyPlayer,
                    delegate { RequestEyeCarePreview(SedentaryBreakStateMachine.DefaultEyeCarePreviewSeconds); },
                    RequestSedentaryBreakTest,
                    GetCurrentWorkGuardStatusSummary,
                    delegate { return _updateCoordinator.GetSnapshot(); },
                    delegate { _updateCoordinator.CheckForUpdatesAsync(true); },
                    OnRequestStartOrApplyUpdate,
                    delegate { _autoApplyAfterDownload = false; _updateCoordinator.CancelActiveOperation(); },
                    delegate { _updateCoordinator.SnoozeCurrentCandidate(); },
                    delegate { _updateCoordinator.SkipCurrentCandidate(); },
                    syncHooks);
            }
            else
            {
                _settingsForm.RefreshFromSettings(GetCurrentSettingsSnapshot());
                _settingsForm.ApplyUpdateSnapshot(_updateCoordinator.GetSnapshot());
                _settingsForm.ApplySyncStatus(_syncCoordinator.GetStatusSnapshot());
            }

            if (selectWorkTab)
            {
                _settingsForm.SelectTab(true);
            }

            if (!_settingsForm.Visible)
            {
                _settingsForm.Show();
            }

            if (_settingsForm.WindowState == FormWindowState.Minimized)
            {
                _settingsForm.WindowState = FormWindowState.Normal;
            }

            _settingsForm.BringToFront();
            _settingsForm.Activate();
        }

        private string GetCurrentWorkGuardStatusSummary()
        {
            return FormatWorkGuardStatusLabel(_lastSedentarySnapshot);
        }

        private void OnSettingsSaved(AppSettings updated)
        {
            long nowMs = SyncPlatformHelper.UtcNowEpochMs();
            bool syncCategoriesChanged = false;
            bool syncFlagsChanged = false;
            AppSettings savedSnapshot;

            lock (_settingsSync)
            {
                AppSettings prev = _settings.Clone();
                AppSettings merged = updated.Clone();

                // Preserve background-managed update metadata while keeping user's AutoCheckUpdates toggle.
                merged.LastUpdateCheckUtc = prev.LastUpdateCheckUtc;
                merged.SkippedUpdateVersion = prev.SkippedUpdateVersion;
                merged.SnoozedUpdateVersion = prev.SnoozedUpdateVersion;
                merged.SnoozedUntilUtc = prev.SnoozedUntilUtc;

                // Preserve device identity, pairing state, protected master key, and sync metadata.
                merged.DeviceId = prev.DeviceId;
                merged.DeviceName = prev.DeviceName;
                merged.SyncPaired = prev.SyncPaired;
                merged.SyncPeerDeviceId = prev.SyncPeerDeviceId;
                merged.SyncPeerDeviceName = prev.SyncPeerDeviceName;
                merged.SyncPeerLastIp = prev.SyncPeerLastIp;
                merged.SyncPeerLastPort = prev.SyncPeerLastPort;
                merged.SyncPairedKeyProtected = prev.SyncPairedKeyProtected;
                merged.SyncListenPort = prev.SyncListenPort;
                merged.NightScheduleUpdatedAtUtc = prev.NightScheduleUpdatedAtUtc;
                merged.NightScheduleSourceDeviceId = prev.NightScheduleSourceDeviceId;
                merged.AudioPrefsUpdatedAtUtc = prev.AudioPrefsUpdatedAtUtc;
                merged.AudioPrefsSourceDeviceId = prev.AudioPrefsSourceDeviceId;
                merged.WorkGuardUpdatedAtUtc = prev.WorkGuardUpdatedAtUtc;
                merged.WorkGuardSourceDeviceId = prev.WorkGuardSourceDeviceId;
                merged.LastSyncUtc = prev.LastSyncUtc;
                merged.AlignedNightLockEndUtc = prev.AlignedNightLockEndUtc;
                merged.DeferredNightScheduleJson = prev.DeferredNightScheduleJson;
                merged.DeferredNightUpdatedAtUtc = prev.DeferredNightUpdatedAtUtc;
                merged.DeferredNightSourceDeviceId = prev.DeferredNightSourceDeviceId;

                // Preserve local-only daily health stats and dragged eye-care banner coordinates.
                merged.HealthStatsDate = prev.HealthStatsDate;
                merged.EyeRemindedCount = prev.EyeRemindedCount;
                merged.EyeCompletedCount = prev.EyeCompletedCount;
                merged.EyeHp = prev.EyeHp;
                merged.SedentaryRemindedCount = prev.SedentaryRemindedCount;
                merged.SedentaryCompletedCount = prev.SedentaryCompletedCount;
                merged.SedentaryHp = prev.SedentaryHp;
                merged.HasCustomEyeCareBannerPos = prev.HasCustomEyeCareBannerPos;
                merged.EyeCareBannerX = prev.EyeCareBannerX;
                merged.EyeCareBannerY = prev.EyeCareBannerY;

                merged.Sanitize();

                if (DidNightCategoryChange(prev, merged))
                {
                    merged.MarkNightScheduleModified(nowMs);
                    syncCategoriesChanged = true;
                }
                if (DidAudioCategoryChange(prev, merged))
                {
                    merged.MarkAudioPrefsModified(nowMs);
                    syncCategoriesChanged = true;
                }
                if (DidWorkCategoryChange(prev, merged))
                {
                    merged.MarkWorkGuardModified(nowMs);
                    syncCategoriesChanged = true;
                }

                syncFlagsChanged =
                    prev.SyncNightScheduleEnabled != merged.SyncNightScheduleEnabled
                    || prev.SyncAudioPreferencesEnabled != merged.SyncAudioPreferencesEnabled
                    || prev.SyncWorkGuardEnabled != merged.SyncWorkGuardEnabled
                    || prev.SyncActivityResetEnabled != merged.SyncActivityResetEnabled;

                _settings = merged.Sanitize();
                savedSnapshot = _settings.Clone();
                AppSettings.Save(_settings, _settingsPath);
            }

            _schedulePolicy = savedSnapshot.ToSchedulePolicy();
            _sedentaryStateMachine.UpdateSettings(savedSnapshot, DateTime.Now, DateTime.UtcNow);

            bool autoStartOk = AutoStartManager.SetEnabled(savedSnapshot.AutoStartEnabled);
            UpdateAutoStartMenuLabel(autoStartOk);
            UpdateTrayVisuals(_lockController.IsLocked);

            if (_settingsForm != null && !_settingsForm.IsDisposed)
            {
                _settingsForm.UpdateBaseSettings(savedSnapshot);
            }

            if (syncCategoriesChanged || syncFlagsChanged)
            {
                _syncCoordinator.NotifyLocalSettingsChanged(savedSnapshot);
            }
            else
            {
                _syncCoordinator.UpdateSettingsSnapshot(savedSnapshot);
            }

            // Reset warning memory when schedule changes
            _lastPrimaryWarningForStart = DateTime.MinValue;
            _lastOneMinuteWarningForStart = DateTime.MinValue;

            EvaluateState();
        }

        private static bool DidBoolArraysDiffer(bool[] a, bool[] b)
        {
            if (a == null && b == null) return false;
            if (a == null || b == null || a.Length != b.Length) return true;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i]) return true;
            }
            return false;
        }

        private static bool DidNightCategoryChange(AppSettings a, AppSettings b)
        {
            return a.ScheduleEnabled != b.ScheduleEnabled
                || a.StartHour != b.StartHour
                || a.StartMinute != b.StartMinute
                || a.DurationMinutes != b.DurationMinutes
                || DidBoolArraysDiffer(a.EnabledDays, b.EnabledDays)
                || a.PreWarningMinutes != b.PreWarningMinutes
                || !string.Equals(a.ReminderMessage, b.ReminderMessage, StringComparison.Ordinal);
        }

        private static bool DidAudioCategoryChange(AppSettings a, AppSettings b)
        {
            return !string.Equals(a.ReminderMode, b.ReminderMode, StringComparison.Ordinal)
                || a.MusicVolumePercent != b.MusicVolumePercent
                || a.AutoMuteOnLock != b.AutoMuteOnLock;
        }

        private static bool DidWorkCategoryChange(AppSettings a, AppSettings b)
        {
            return a.SedentaryGuardEnabled != b.SedentaryGuardEnabled
                || a.EyeCareIntervalMinutes != b.EyeCareIntervalMinutes
                || a.EyeCareDurationSeconds != b.EyeCareDurationSeconds
                || a.SedentaryMultiplier != b.SedentaryMultiplier
                || a.SedentaryBreakMinutes != b.SedentaryBreakMinutes;
        }

        private long GetAlignedNightLockEndMsLocked(long nowUtcMs)
        {
            long endMs = AppSettings.ParseIsoUtcToEpochMsOrZero(_settings.AlignedNightLockEndUtc);
            if (endMs <= nowUtcMs)
            {
                return 0L;
            }
            long capMs = nowUtcMs + SyncConstants.MaxLockAlignMs;
            return endMs > capMs ? capMs : endMs;
        }

        private long GetActiveScheduledLockEndMs()
        {
            DateTime now = DateTime.Now;
            DateTime utcNow = DateTime.UtcNow;
            long nowMs = SyncPlatformHelper.ToEpochMs(utcNow);
            TimeSpan schedRem = _schedulePolicy != null ? _schedulePolicy.GetRemainingLockDuration(now) : TimeSpan.Zero;
            long schedEndMs = schedRem > TimeSpan.Zero ? SyncPlatformHelper.ToEpochMs(utcNow.Add(schedRem)) : 0L;
            long alignedEndMs;
            lock (_settingsSync)
            {
                alignedEndMs = GetAlignedNightLockEndMsLocked(nowMs);
            }
            return schedEndMs >= alignedEndMs ? schedEndMs : alignedEndMs;
        }

        private TimeSpan GetRemainingAlignedNightLockDuration(DateTime utcNow)
        {
            long nowMs = SyncPlatformHelper.ToEpochMs(utcNow);
            long alignedEndMs;
            bool clearedExpired = false;
            lock (_settingsSync)
            {
                if (!string.IsNullOrEmpty(_settings.AlignedNightLockEndUtc))
                {
                    long rawEndMs = AppSettings.ParseIsoUtcToEpochMsOrZero(_settings.AlignedNightLockEndUtc);
                    if (rawEndMs <= nowMs)
                    {
                        _settings.AlignedNightLockEndUtc = "";
                        AppSettings.Save(_settings, _settingsPath);
                        clearedExpired = true;
                        alignedEndMs = 0L;
                    }
                    else
                    {
                        long capMs = nowMs + SyncConstants.MaxLockAlignMs;
                        alignedEndMs = rawEndMs > capMs ? capMs : rawEndMs;
                    }
                }
                else
                {
                    alignedEndMs = 0L;
                }
            }

            if (clearedExpired)
            {
                _syncCoordinator.UpdateSettingsSnapshot(GetCurrentSettingsSnapshot());
            }

            if (alignedEndMs <= nowMs)
            {
                return TimeSpan.Zero;
            }
            return TimeSpan.FromMilliseconds(alignedEndMs - nowMs);
        }

        private void OnUserRequestedUnpair()
        {
            _syncCoordinator.Unpair();
            AppSettings snapshot;
            lock (_settingsSync)
            {
                _settings.SyncPaired = false;
                _settings.SyncPeerDeviceId = "";
                _settings.SyncPeerDeviceName = "";
                _settings.SyncPeerLastIp = "";
                _settings.SyncPairedKeyProtected = "";
                _settings.LastSyncUtc = "";
                _settings.AlignedNightLockEndUtc = "";
                _settings.Sanitize();
                snapshot = _settings.Clone();
                AppSettings.Save(_settings, _settingsPath);
            }
            if (_settingsForm != null && !_settingsForm.IsDisposed)
            {
                _settingsForm.UpdateBaseSettings(snapshot);
                _settingsForm.ApplySyncStatus(_syncCoordinator.GetStatusSnapshot());
            }
        }

        private void UpdateTrayScheduleAndVisuals(AppSettings savedSnapshot)
        {
            if (_scheduleMenuItem != null && savedSnapshot != null)
            {
                _scheduleMenuItem.Text = savedSnapshot.ScheduleEnabled
                    ? "排程：" + savedSnapshot.FormatWindowRange() + "（" + savedSnapshot.DurationMinutes + " 分鐘）"
                    : "排程：已暫停";
            }
            UpdateTrayVisuals(_lockController.IsLocked);
        }

        private void RefreshSettingsFormAfterExternalChange(AppSettings savedSnapshot, bool notifyIfDirty)
        {
            if (savedSnapshot == null)
            {
                return;
            }

            if (_settingsForm != null && !_settingsForm.IsDisposed)
            {
                if (!_settingsForm.Visible || !_settingsForm.HasUnsavedChanges)
                {
                    _settingsForm.RefreshFromSettings(savedSnapshot);
                }
                else
                {
                    _settingsForm.UpdateBaseSettings(savedSnapshot);
                    if (notifyIfDirty)
                    {
                        _settingsForm.NotifyRemoteUpdateWhileDirty();
                    }
                }
                _settingsForm.ApplySyncStatus(_syncCoordinator.GetStatusSnapshot());
            }

            UpdateTrayScheduleAndVisuals(savedSnapshot);
        }

        private void ApplyAndPersistHealthReward(HealthRewardEvent rewardEvent, DateTime localNow)
        {
            bool changed;
            AppSettings snapshot;
            lock (_settingsSync)
            {
                changed = DailyHealthStats.ApplyRewardEvent(_settings, rewardEvent, localNow);
                if (changed)
                {
                    AppSettings.Save(_settings, _settingsPath);
                }
                snapshot = _settings.Clone();
            }

            if (changed && _settingsForm != null && !_settingsForm.IsDisposed)
            {
                _settingsForm.RefreshHealthStatsUi(snapshot);
            }
        }

        private void OnSyncLastSyncUtcUpdated(string lastSyncUtc, string peerLastIp)
        {
            if (_disposed)
            {
                return;
            }

            _uiContext.Post(delegate
            {
                if (_disposed)
                {
                    return;
                }

                AppSettings savedSnapshot;
                lock (_settingsSync)
                {
                    _settings.LastSyncUtc = lastSyncUtc ?? "";
                    if (!string.IsNullOrWhiteSpace(peerLastIp))
                    {
                        _settings.SyncPeerLastIp = peerLastIp.Trim();
                    }
                    _settings.Sanitize();
                    savedSnapshot = _settings.Clone();
                    AppSettings.Save(_settings, _settingsPath);
                }

                // Heartbeat timestamp only: update base settings & status pill without triggering dirty banner.
                if (_settingsForm != null && !_settingsForm.IsDisposed)
                {
                    if (!_settingsForm.Visible)
                    {
                        _settingsForm.RefreshFromSettings(savedSnapshot);
                    }
                    else
                    {
                        _settingsForm.UpdateBaseSettings(savedSnapshot);
                    }
                    _settingsForm.ApplySyncStatus(_syncCoordinator.GetStatusSnapshot());
                }
                UpdateTrayScheduleAndVisuals(savedSnapshot);
            }, null);
        }

        private void OnSyncPairingCompleted(AppSettings updatedSettings)
        {
            if (_disposed || updatedSettings == null)
            {
                return;
            }

            _uiContext.Post(delegate
            {
                if (_disposed)
                {
                    return;
                }

                AppSettings savedSnapshot;
                lock (_settingsSync)
                {
                    _settings.SyncPaired = updatedSettings.SyncPaired;
                    _settings.SyncPeerDeviceId = updatedSettings.SyncPeerDeviceId;
                    _settings.SyncPeerDeviceName = updatedSettings.SyncPeerDeviceName;
                    _settings.SyncPeerLastIp = updatedSettings.SyncPeerLastIp;
                    _settings.SyncPeerLastPort = updatedSettings.SyncPeerLastPort;
                    _settings.SyncPairedKeyProtected = updatedSettings.SyncPairedKeyProtected;
                    _settings.Sanitize();
                    savedSnapshot = _settings.Clone();
                    AppSettings.Save(_settings, _settingsPath);
                }

                RefreshSettingsFormAfterExternalChange(savedSnapshot, false);
            }, null);
        }

        private void OnSyncRemoteSettingsApplied(AppSettings mergedSettings, SyncMergeResult mergeResult)
        {
            if (_disposed || mergedSettings == null)
            {
                return;
            }

            _uiContext.Post(delegate
            {
                if (_disposed)
                {
                    return;
                }

                AppSettings savedSnapshot;
                lock (_settingsSync)
                {
                    AppSettings next = _settings.Clone();

                    // Apply synced night schedule fields & metadata
                    next.ScheduleEnabled = mergedSettings.ScheduleEnabled;
                    next.StartHour = mergedSettings.StartHour;
                    next.StartMinute = mergedSettings.StartMinute;
                    next.DurationMinutes = mergedSettings.DurationMinutes;
                    next.EnabledDays = (bool[])mergedSettings.EnabledDays.Clone();
                    next.PreWarningMinutes = mergedSettings.PreWarningMinutes;
                    next.ReminderMessage = mergedSettings.ReminderMessage;
                    next.NightScheduleUpdatedAtUtc = mergedSettings.NightScheduleUpdatedAtUtc;
                    next.NightScheduleSourceDeviceId = mergedSettings.NightScheduleSourceDeviceId;

                    // Apply synced audio prefs & metadata
                    next.ReminderMode = mergedSettings.ReminderMode;
                    next.MusicVolumePercent = mergedSettings.MusicVolumePercent;
                    next.AutoMuteOnLock = mergedSettings.AutoMuteOnLock;
                    next.AudioPrefsUpdatedAtUtc = mergedSettings.AudioPrefsUpdatedAtUtc;
                    next.AudioPrefsSourceDeviceId = mergedSettings.AudioPrefsSourceDeviceId;

                    // Apply synced work guard params & metadata
                    next.SedentaryGuardEnabled = mergedSettings.SedentaryGuardEnabled;
                    next.WorkStartHour = mergedSettings.WorkStartHour;
                    next.WorkStartMinute = mergedSettings.WorkStartMinute;
                    next.WorkEndHour = mergedSettings.WorkEndHour;
                    next.WorkEndMinute = mergedSettings.WorkEndMinute;
                    next.WorkEnabledDays = (bool[])mergedSettings.WorkEnabledDays.Clone();
                    next.EyeCareIntervalMinutes = mergedSettings.EyeCareIntervalMinutes;
                    next.EyeCareDurationSeconds = mergedSettings.EyeCareDurationSeconds;
                    next.SedentaryMultiplier = mergedSettings.SedentaryMultiplier;
                    next.SedentaryBreakMinutes = mergedSettings.SedentaryBreakMinutes;
                    next.WorkGuardUpdatedAtUtc = mergedSettings.WorkGuardUpdatedAtUtc;
                    next.WorkGuardSourceDeviceId = mergedSettings.WorkGuardSourceDeviceId;

                    // Sync runtime state metadata (never overwriting local-only AutoStart/BlockController/Updates)
                    next.LastSyncUtc = mergedSettings.LastSyncUtc;
                    next.SyncPeerLastIp = mergedSettings.SyncPeerLastIp;
                    next.AlignedNightLockEndUtc = mergedSettings.AlignedNightLockEndUtc;
                    next.DeferredNightScheduleJson = mergedSettings.DeferredNightScheduleJson;
                    next.DeferredNightUpdatedAtUtc = mergedSettings.DeferredNightUpdatedAtUtc;
                    next.DeferredNightSourceDeviceId = mergedSettings.DeferredNightSourceDeviceId;

                    _settings = next.Sanitize();
                    savedSnapshot = _settings.Clone();
                    AppSettings.Save(_settings, _settingsPath);
                }

                _schedulePolicy = savedSnapshot.ToSchedulePolicy();
                _sedentaryStateMachine.UpdateSettings(savedSnapshot, DateTime.Now, DateTime.UtcNow);
                _lastPrimaryWarningForStart = DateTime.MinValue;
                _lastOneMinuteWarningForStart = DateTime.MinValue;

                RefreshSettingsFormAfterExternalChange(savedSnapshot, true);

                // Do NOT echo back to peer and do NOT auto-show SettingsForm.
                EvaluateState();
            }, null);
        }

        private void OnSyncRemoteActivityResetReceived(string reason, long occurredAtMs)
        {
            if (_disposed)
            {
                return;
            }

            _uiContext.Post(delegate
            {
                if (_disposed)
                {
                    return;
                }

                if (_sedentaryStateMachine.ApplyRemoteActivityReset(DateTime.UtcNow))
                {
                    EvaluateState();
                }
            }, null);
        }

        private void OnSyncRemoteLockAlignReceived(long activeScheduledLockEndMs, string reminderMessage, string windowRange)
        {
            if (_disposed)
            {
                return;
            }

            _uiContext.Post(delegate
            {
                if (_disposed)
                {
                    return;
                }

                long nowMs = SyncPlatformHelper.UtcNowEpochMs();
                if (activeScheduledLockEndMs <= nowMs)
                {
                    return;
                }

                long clampedEndMs = Math.Min(activeScheduledLockEndMs, nowMs + SyncConstants.MaxLockAlignMs);
                AppSettings savedSnapshot = null;
                lock (_settingsSync)
                {
                    if (!_settings.SyncPaired || !_settings.SyncNightScheduleEnabled)
                    {
                        return;
                    }
                    long existingEndMs = GetAlignedNightLockEndMsLocked(nowMs);
                    long effectiveEndMs = clampedEndMs > existingEndMs ? clampedEndMs : existingEndMs;
                    _settings.AlignedNightLockEndUtc = AppSettings.FormatEpochMsToIsoUtcOrEmpty(effectiveEndMs);
                    _settings.Sanitize();
                    savedSnapshot = _settings.Clone();
                    AppSettings.Save(_settings, _settingsPath);
                }

                if (savedSnapshot != null)
                {
                    _syncCoordinator.UpdateSettingsSnapshot(savedSnapshot);
                    RefreshSettingsFormAfterExternalChange(savedSnapshot, false);
                    EvaluateState();
                }
            }, null);
        }

        private void OnSyncRemoteUnpaired()
        {
            if (_disposed)
            {
                return;
            }

            _uiContext.Post(delegate
            {
                if (_disposed)
                {
                    return;
                }

                AppSettings savedSnapshot;
                lock (_settingsSync)
                {
                    _settings.SyncPaired = false;
                    _settings.SyncPeerDeviceId = "";
                    _settings.SyncPeerDeviceName = "";
                    _settings.SyncPeerLastIp = "";
                    _settings.SyncPairedKeyProtected = "";
                    _settings.LastSyncUtc = "";
                    _settings.AlignedNightLockEndUtc = "";
                    _settings.Sanitize();
                    savedSnapshot = _settings.Clone();
                    AppSettings.Save(_settings, _settingsPath);
                }

                RefreshSettingsFormAfterExternalChange(savedSnapshot, false);
            }, null);
        }

        private void OnSyncStatusChanged(SyncStatusSnapshot snapshot)
        {
            if (_disposed || snapshot == null)
            {
                return;
            }

            _uiContext.Post(delegate
            {
                if (_disposed)
                {
                    return;
                }

                if (_settingsForm != null && !_settingsForm.IsDisposed)
                {
                    _settingsForm.ApplySyncStatus(snapshot);
                }
            }, null);
        }

        internal void RequestEyeCarePreview(int durationSeconds)
        {
            if (_disposed || _lockController.IsLocked || _sedentaryController.IsOverlayActive)
            {
                return;
            }

            if (_sedentaryStateMachine.StartEyeCarePreview(DateTime.UtcNow, durationSeconds))
            {
                EvaluateState();
            }
        }

        internal void RequestSedentaryBreakTest(int durationSeconds)
        {
            if (_disposed || _lockController.IsLocked || _sedentaryController.IsOverlayActive)
            {
                return;
            }

            if (_sedentaryStateMachine.StartSedentaryBreakTest(DateTime.UtcNow, durationSeconds))
            {
                if (_settingsForm != null && !_settingsForm.IsDisposed && _settingsForm.Visible)
                {
                    _settingsForm.Hide();
                }

                _melodyPlayer.Stop();
                EvaluateState();
            }
        }

        private void OnSedentaryBannerPositionChanged(Point finalLocation)
        {
            if (_disposed)
            {
                return;
            }

            AppSettings savedSnapshot;
            lock (_settingsSync)
            {
                _settings.HasCustomEyeCareBannerPos = true;
                _settings.EyeCareBannerX = finalLocation.X;
                _settings.EyeCareBannerY = finalLocation.Y;
                _settings.Sanitize();
                savedSnapshot = _settings.Clone();
                AppSettings.Save(_settings, _settingsPath);
            }

            if (_settingsForm != null && !_settingsForm.IsDisposed)
            {
                _settingsForm.UpdateBaseSettings(savedSnapshot);
            }
        }

        private void OnSedentaryBannerDismissed()
        {
            if (_disposed)
            {
                return;
            }

            HealthRewardEvent rewardEvent = _sedentaryStateMachine.DismissCurrentBanner(DateTime.UtcNow);
            ApplyAndPersistHealthReward(rewardEvent, DateTime.Now);
            EvaluateState();
        }

        private void HandleSedentaryEmergencyUnlock()
        {
            if (_disposed)
            {
                return;
            }

            bool wasTest = (_sedentaryStateMachine.State == SedentaryGuardState.TestSedentaryBreak);
            HealthRewardEvent rewardEvent = _sedentaryStateMachine.CompleteEmergencyUnlock(DateTime.UtcNow);
            ApplyAndPersistHealthReward(rewardEvent, DateTime.Now);
            _sedentaryController.ForceReleaseAll(true, false);
            EvaluateState();

            if (wasTest && !_lockController.IsLocked)
            {
                ShowSedentaryTestCompletedFeedback(SedentaryTestOutcome.EmergencyUnlocked);
            }
        }

        private void ShowSedentaryTestCompletedFeedback(SedentaryTestOutcome outcome)
        {
            ShowSettingsWindow(true);
            string message = (outcome == SedentaryTestOutcome.EmergencyUnlocked)
                ? "已透過長按 3 秒緊急解鎖結束久坐霸屏測試！\n\n背景運行中的程式與系統音量皆未被更動，鍵盤與桌面控制權已完整歸還。"
                : "15 秒久坐霸屏測試已自然倒數結束！\n\n背景運行中的程式與系統音量皆未被更動，鍵盤與桌面控制權已自動完整歸還。";

            MessageBox.Show(
                _settingsForm,
                message,
                "SleepEnforcer 久坐霸屏測試完成",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }

        private void OnRequestTestLock(int durationSeconds, AppSettings previewSettings)
        {
            if (_lockController.IsLocked)
            {
                return;
            }

            // Night sleep lock ALWAYS preempts any active workday banner/overlay/hook first.
            _lastSedentarySnapshot = _sedentaryStateMachine.Tick(DateTime.Now, DateTime.UtcNow, TimeSpan.Zero, true);
            _sedentaryController.ForceReleaseAll();

            if (_settingsForm != null && !_settingsForm.IsDisposed && _settingsForm.Visible)
            {
                _settingsForm.Hide();
            }

            _melodyPlayer.Stop();

            TimeSpan duration = TimeSpan.FromSeconds(Math.Max(5, Math.Min(60, durationSeconds)));
            DateTime testEndUtc = DateTime.UtcNow.Add(duration);
            _testLockEndUtc = testEndUtc;

            string headline = (previewSettings == null || string.IsNullOrWhiteSpace(previewSettings.ReminderMessage))
                ? "該去睡覺了"
                : previewSettings.ReminderMessage;

            bool autoMute = previewSettings != null ? previewSettings.AutoMuteOnLock : _settings.AutoMuteOnLock;

            _lockController.EnterLockMode(
                duration,
                headline,
                "測試霸屏中 — 倒數結束後將自動完整恢復滑鼠、鍵盤與桌面控制權",
                true,
                false); // Do not kill Steam during a short test run

            _muteGuard.OnEnterLock(autoMute, testEndUtc, true);

            UpdateTrayVisuals(true);
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionLock || e.Reason == SessionSwitchReason.SessionUnlock)
            {
                _sedentaryStateMachine.OnSessionLockOrResume(DateTime.UtcNow);
            }
            EvaluateState();
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Suspend || e.Mode == PowerModes.Resume)
            {
                _sedentaryStateMachine.OnSessionLockOrResume(DateTime.UtcNow);
                EvaluateState();
            }
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            _sedentaryController.RefreshGeometry();
            EvaluateState();
        }

        private void OnTrayMenuOpening(object sender, CancelEventArgs e)
        {
            bool busy = IsGuardBusy();
            _openSettingsMenuItem.Enabled = !busy;
            _checkUpdateMenuItem.Enabled = !busy;
            UpdateCheckUpdateMenuLabel(_updateCoordinator.GetSnapshot());
            _scheduleMenuItem.Text = _settings.ScheduleEnabled
                ? "排程：" + _settings.FormatWindowRange() + "（" + _settings.DurationMinutes + " 分鐘）"
                : "排程：已暫停";
            _workGuardStatusMenuItem.Text = FormatWorkGuardStatusLabel(_lastSedentarySnapshot);

            if (_testLockEndUtc.HasValue)
            {
                TimeSpan testRem = _testLockEndUtc.Value - DateTime.UtcNow;
                _statusMenuItem.Text = "狀態：霸屏測試中（剩餘 " + SchedulePolicy.FormatCountdown(testRem) + "）";
                return;
            }

            DateTime now = DateTime.Now;
            TimeSpan remaining = _schedulePolicy.GetRemainingLockDuration(now);
            if (remaining > TimeSpan.Zero)
            {
                _statusMenuItem.Text = "狀態：鎖定中（剩餘 " + SchedulePolicy.FormatCountdown(remaining) + "）";
            }
            else if (!_settings.ScheduleEnabled)
            {
                _statusMenuItem.Text = "狀態：排程已停用";
            }
            else
            {
                TimeSpan? untilNext = _schedulePolicy.GetTimeUntilNextLock(now);
                if (untilNext.HasValue)
                {
                    _statusMenuItem.Text = string.Format(
                        "狀態：待命中（距離下次鎖定 {0} 小時 {1} 分）",
                        (int)untilNext.Value.TotalHours,
                        untilNext.Value.Minutes);
                }
                else
                {
                    _statusMenuItem.Text = "狀態：尚未勾選啟用星期";
                }
            }
        }

        private string FormatWorkGuardStatusLabel(SedentaryTickSnapshot snapshot)
        {
            if (snapshot == null)
            {
                return _settings.SedentaryGuardEnabled ? "工作護眼：待命中" : "工作護眼：已停用";
            }

            switch (snapshot.State)
            {
                case SedentaryGuardState.Disabled:
                    return "工作護眼：已停用";
                case SedentaryGuardState.OutsideWorkHours:
                    return "工作護眼：待機中 · 偵測到使用自動起算";
                case SedentaryGuardState.YieldedToNightLock:
                    return "工作護眼：夜間睡眠鎖優先中";
                case SedentaryGuardState.Working:
                    if (snapshot.IsRecentlyResetByRemote)
                    {
                        return "工作護眼：已由手機活動重置";
                    }
                    if (snapshot.IsIdleResting)
                    {
                        return "工作護眼：待機中 · 偵測到使用自動起算";
                    }
                    if (snapshot.SedentaryMultiplier <= 1)
                    {
                        return "工作護眼：距久坐大休息 " + SchedulePolicy.FormatCountdown(snapshot.TimeUntilNextSedentaryBreak);
                    }
                    return string.Format(
                        "工作護眼：距護眼 {0} ／ 久坐 {1}",
                        SchedulePolicy.FormatCountdown(snapshot.TimeUntilNextCycle),
                        SchedulePolicy.FormatCountdown(snapshot.TimeUntilNextSedentaryBreak));
                case SedentaryGuardState.EyeCareBanner:
                case SedentaryGuardState.PreviewEyeCare:
                    return "工作護眼：護眼懸浮提示中（剩 " + SchedulePolicy.FormatCountdown(snapshot.PhaseRemaining) + "）";
                case SedentaryGuardState.PreBreakWarning:
                    return "工作護眼：久坐休息 30 秒預告中（剩 " + SchedulePolicy.FormatCountdown(snapshot.PhaseRemaining) + "）";
                case SedentaryGuardState.SedentaryBreakLock:
                case SedentaryGuardState.TestSedentaryBreak:
                    return "工作護眼：久坐大休息中（剩 " + SchedulePolicy.FormatCountdown(snapshot.PhaseRemaining) + "）";
                default:
                    return "工作護眼：待命中";
            }
        }

        private void EvaluateState()
        {
            DateTime now = DateTime.Now;
            DateTime utcNow = DateTime.UtcNow;

            bool isNightTestActive = _testLockEndUtc.HasValue && (_testLockEndUtc.Value - utcNow) > TimeSpan.Zero;
            TimeSpan scheduledRemaining = _schedulePolicy.GetRemainingLockDuration(now);
            TimeSpan alignedRemaining = GetRemainingAlignedNightLockDuration(utcNow);
            TimeSpan nightRemaining = scheduledRemaining >= alignedRemaining ? scheduledRemaining : alignedRemaining;
            bool isNightLockActive = isNightTestActive || nightRemaining > TimeSpan.Zero;

            // 1. Night sleep lock ALWAYS takes highest priority over workday sedentary/eye-care.
            if (isNightLockActive)
            {
                _wasGuardBusy = true;
                _lastSedentarySnapshot = _sedentaryStateMachine.Tick(now, utcNow, TimeSpan.Zero, true);
                _sedentaryController.ForceReleaseAll();

                if (isNightTestActive)
                {
                    _lockController.TickWhileLocked(_testLockEndUtc.Value - utcNow);
                    return;
                }

                if (!_lockController.IsLocked)
                {
                    if (_settingsForm != null && !_settingsForm.IsDisposed && _settingsForm.Visible)
                    {
                        _settingsForm.Hide();
                    }

                    _melodyPlayer.Stop();

                    string windowRange = _settings.FormatWindowRange();
                    string subtitle = string.Format(
                        "{0} · 時間到自動解鎖 · Windows 電腦版",
                        windowRange);

                    _lockController.EnterLockMode(
                        nightRemaining,
                        _settings.ReminderMessage,
                        subtitle,
                        false,
                        _settings.BlockControllerApps);

                    _muteGuard.OnEnterLock(_settings.AutoMuteOnLock, utcNow.Add(nightRemaining), false);

                    // Broadcast LockAlign ONLY for real scheduled night locks (never for TestLock).
                    _syncCoordinator.NotifyNightLockStateChanged(
                        SyncPlatformHelper.ToEpochMs(utcNow.Add(nightRemaining)),
                        _settings.ReminderMessage,
                        windowRange);

                    UpdateTrayVisuals(true);
                }
                else
                {
                    _lockController.TickWhileLocked(nightRemaining);
                }
                return;
            }

            // 2. Night test lock just finished -> release completely and notify user.
            if (_testLockEndUtc.HasValue)
            {
                _testLockEndUtc = null;
                _lockController.ExitLockMode();
                _muteGuard.OnExitLock();

                _lastSedentarySnapshot = _sedentaryStateMachine.Tick(now, utcNow, TimeSpan.Zero, false);
                _sedentaryController.ApplySnapshot(_lastSedentarySnapshot);
                UpdateTrayVisuals(false);

                ShowSettingsWindow();
                MessageBox.Show(
                    _settingsForm,
                    "霸屏測試已結束！\n\n滑鼠游標、低階鍵盤與多螢幕控制權皆已完整歸還；若已開啟鎖屏自動靜音，系統音量亦已自動恢復原狀態，請確認操作是否一切正常。",
                    "SleepEnforcer 測試完成",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            // 3. Scheduled night lock just finished -> exit lock & restore audio.
            if (_lockController.IsLocked)
            {
                _lockController.ExitLockMode();
                _muteGuard.OnExitLock();
            }

            // 3b. Apply any deferred night schedule once scheduled/aligned night lock finishes.
            AppSettings deferredSettings;
            if (_syncCoordinator.TickDeferredSchedule(SyncPlatformHelper.ToEpochMs(utcNow), GetActiveScheduledLockEndMs(), out deferredSettings))
            {
                AppSettings savedDeferred;
                lock (_settingsSync)
                {
                    _settings.ScheduleEnabled = deferredSettings.ScheduleEnabled;
                    _settings.StartHour = deferredSettings.StartHour;
                    _settings.StartMinute = deferredSettings.StartMinute;
                    _settings.DurationMinutes = deferredSettings.DurationMinutes;
                    _settings.EnabledDays = (bool[])deferredSettings.EnabledDays.Clone();
                    _settings.PreWarningMinutes = deferredSettings.PreWarningMinutes;
                    _settings.ReminderMessage = deferredSettings.ReminderMessage;
                    _settings.NightScheduleUpdatedAtUtc = deferredSettings.NightScheduleUpdatedAtUtc;
                    _settings.NightScheduleSourceDeviceId = deferredSettings.NightScheduleSourceDeviceId;
                    _settings.DeferredNightScheduleJson = "";
                    _settings.DeferredNightUpdatedAtUtc = "";
                    _settings.DeferredNightSourceDeviceId = "";
                    _settings.Sanitize();
                    savedDeferred = _settings.Clone();
                    AppSettings.Save(_settings, _settingsPath);
                }
                _schedulePolicy = savedDeferred.ToSchedulePolicy();
                _sedentaryStateMachine.UpdateSettings(savedDeferred, now, utcNow);
                _lastPrimaryWarningForStart = DateTime.MinValue;
                _lastOneMinuteWarningForStart = DateTime.MinValue;
                RefreshSettingsFormAfterExternalChange(savedDeferred, true);
            }

            // 4. Bedtime pre-lock reminders (audio/notification).
            CheckPreLockNotifications(now);

            // 5. Evaluate workday sedentary break & eye-care state machine (gamepad + fullscreen aware).
            TimeSpan idleDuration = _activeInputDetector.GetEffectiveIdleDuration();
            SedentaryTickSnapshot snap = _sedentaryStateMachine.Tick(now, utcNow, idleDuration, false);
            _lastSedentarySnapshot = snap;
            ApplyAndPersistHealthReward(snap.HealthRewardEvent, now);

            if (snap.ShouldEmitEyeCarePreWarningBalloon)
            {
                ShowTypedBalloonTip(
                    BalloonKind.EyeCarePreWarning,
                    5000,
                    "SleepEnforcer 護眼微休息預告",
                    "15 秒後護眼微休息，準備讓眼睛看遠方（不搶焦點）。",
                    ToolTipIcon.Info);
            }

            if (snap.ShouldEmitSedentaryPreBreakBalloon)
            {
                ShowTypedBalloonTip(
                    BalloonKind.SedentaryPreWarning,
                    6000,
                    "SleepEnforcer 久坐大休息預告",
                    string.Format("30 秒後進入 {0} 分鐘久坐大休息，請先暫停遊戲或存檔。", snap.SedentaryBreakMinutes),
                    ToolTipIcon.Warning);
            }

            if (snap.ShouldEmitLocalIdleResetEvent)
            {
                _syncCoordinator.NotifyLocalActivityReset(ActivityResetReason.PcIdle);
            }

            bool testJustEnded = (snap.PreviousState == SedentaryGuardState.TestSedentaryBreak
                && snap.State != SedentaryGuardState.TestSedentaryBreak);

            _sedentaryController.ApplySnapshot(snap);
            UpdateTrayVisuals(false);

            bool nowGuardBusy = IsGuardBusy();
            if (_wasGuardBusy && !nowGuardBusy)
            {
                _wasGuardBusy = false;
                _updateCoordinator.OnGuardStateChanged();
                TryShowPendingUpdatedNotice();
            }
            else
            {
                _wasGuardBusy = nowGuardBusy;
            }

            if (testJustEnded)
            {
                ShowSedentaryTestCompletedFeedback(_sedentaryStateMachine.LastCompletedTestOutcome);
            }
        }

        private void CheckPreLockNotifications(DateTime now)
        {
            ReminderMode mode = _settings.GetReminderMode();
            bool shouldPlayAudio = ReminderModePolicy.ShouldPlayAudio(
                _settings.ScheduleEnabled,
                _settings.PreWarningMinutes,
                mode);
            bool shouldShowNotification = ReminderModePolicy.ShouldShowNotification(
                _settings.ScheduleEnabled,
                _settings.PreWarningMinutes,
                mode);

            if (!shouldPlayAudio && !shouldShowNotification)
            {
                return;
            }

            DateTime? nextStart = _schedulePolicy.GetNextLockStart(now);
            if (!nextStart.HasValue)
            {
                return;
            }

            TimeSpan until = nextStart.Value - now;

            // Primary warning (e.g. 5 / 10 / 15 minutes before)
            if (until.TotalMinutes <= _settings.PreWarningMinutes &&
                until.TotalMinutes > 1.0 &&
                _lastPrimaryWarningForStart != nextStart.Value)
            {
                _lastPrimaryWarningForStart = nextStart.Value;

                if (shouldPlayAudio)
                {
                    _melodyPlayer.Play(MelodyKind.Primary, _settings.MusicVolumePercent);
                }

                if (shouldShowNotification)
                {
                    int mins = Math.Max(1, (int)Math.Ceiling(until.TotalMinutes));
                    ShowTypedBalloonTip(
                        BalloonKind.PreLock,
                        6000,
                        "SleepEnforcer 睡前提醒",
                        string.Format("距離強制睡眠鎖定還有約 {0} 分鐘，請記得儲存手邊資料並準備就寢。", mins),
                        ToolTipIcon.Info);
                }
            }
            // Final 1-minute warning
            else if (until.TotalSeconds <= 60 &&
                     until.TotalSeconds > 5 &&
                     _lastOneMinuteWarningForStart != nextStart.Value)
            {
                _lastOneMinuteWarningForStart = nextStart.Value;

                if (shouldPlayAudio)
                {
                    _melodyPlayer.Play(MelodyKind.FinalOneMinute, _settings.MusicVolumePercent);
                }

                if (shouldShowNotification)
                {
                    ShowTypedBalloonTip(
                        BalloonKind.PreLock,
                        6000,
                        "SleepEnforcer 最後 1 分鐘提醒",
                        "即將在 1 分鐘內鎖定螢幕與鍵鼠，請立即存檔！",
                        ToolTipIcon.Warning);
                }
            }
        }

        private void UpdateAutoStartMenuLabel(bool succeeded)
        {
            if (!_settings.AutoStartEnabled)
            {
                _autoStartMenuItem.Text = "開機自動啟動：已關閉";
            }
            else
            {
                _autoStartMenuItem.Text = succeeded ? "開機自動啟動：已啟用" : "開機自動啟動：註冊失敗";
            }
        }

        private string FormatShortWorkGuardTooltip(SedentaryTickSnapshot snapshot)
        {
            if (snapshot == null)
            {
                return "工作護眼待命";
            }

            switch (snapshot.State)
            {
                case SedentaryGuardState.OutsideWorkHours:
                    return "待機中自動起算";
                case SedentaryGuardState.YieldedToNightLock:
                    return "夜間睡眠鎖優先";
                case SedentaryGuardState.Working:
                    if (snapshot.IsRecentlyResetByRemote)
                    {
                        return "已由手機活動重置";
                    }
                    if (snapshot.IsIdleResting)
                    {
                        return "待機中自動起算";
                    }
                    if (snapshot.SedentaryMultiplier <= 1)
                    {
                        return "久坐 " + SchedulePolicy.FormatCountdown(snapshot.TimeUntilNextSedentaryBreak);
                    }
                    return "護眼 " + SchedulePolicy.FormatCountdown(snapshot.TimeUntilNextCycle)
                        + " / 久坐 " + SchedulePolicy.FormatCountdown(snapshot.TimeUntilNextSedentaryBreak);
                case SedentaryGuardState.EyeCareBanner:
                case SedentaryGuardState.PreviewEyeCare:
                    return "護眼提示 " + SchedulePolicy.FormatCountdown(snapshot.PhaseRemaining);
                case SedentaryGuardState.PreBreakWarning:
                    return "久坐預告 " + SchedulePolicy.FormatCountdown(snapshot.PhaseRemaining);
                case SedentaryGuardState.SedentaryBreakLock:
                case SedentaryGuardState.TestSedentaryBreak:
                    return "久坐休息 " + SchedulePolicy.FormatCountdown(snapshot.PhaseRemaining);
                case SedentaryGuardState.Disabled:
                default:
                    return "工作護眼待命";
            }
        }

        private void UpdateTrayVisuals(bool isLocked)
        {
            bool isSedentaryOverlay = !isLocked && _sedentaryController.IsOverlayActive;
            Icon targetIcon = (isLocked || isSedentaryOverlay) ? _lockedIcon : _standbyIcon;
            if (_notifyIcon.Icon != targetIcon)
            {
                _notifyIcon.Icon = targetIcon;
            }

            string tooltip;
            if (isLocked)
            {
                tooltip = _testLockEndUtc.HasValue
                    ? "SleepEnforcer — 霸屏測試中"
                    : "SleepEnforcer — 鎖定中 (" + _settings.FormatWindowRange() + ")";
            }
            else if (isSedentaryOverlay)
            {
                tooltip = "SleepEnforcer — 久坐大休息中（長按 3 秒可緊急解鎖）";
            }
            else if (!_settings.ScheduleEnabled && !_settings.SedentaryGuardEnabled)
            {
                tooltip = "SleepEnforcer — 排程已暫停（雙擊開啟設定）";
            }
            else if (_settings.SedentaryGuardEnabled && _settings.ScheduleEnabled)
            {
                tooltip = "SleepEnforcer｜夜間＋" + FormatShortWorkGuardTooltip(_lastSedentarySnapshot);
            }
            else if (_settings.SedentaryGuardEnabled)
            {
                tooltip = "SleepEnforcer｜" + FormatShortWorkGuardTooltip(_lastSedentarySnapshot);
            }
            else
            {
                tooltip = "SleepEnforcer — 待命中 (" + _settings.FormatWindowRange() + ")";
            }

            // NotifyIcon.Text must be <= 63 chars on Windows
            if (tooltip.Length > 63)
            {
                tooltip = tooltip.Substring(0, 63);
            }
            if (!string.Equals(_notifyIcon.Text, tooltip, StringComparison.Ordinal))
            {
                _notifyIcon.Text = tooltip;
            }
        }

        private bool IsCurrentlyInScheduledLock()
        {
            try
            {
                return _schedulePolicy != null && _schedulePolicy.GetRemainingLockDuration(DateTime.Now) > TimeSpan.Zero;
            }
            catch
            {
                return false;
            }
        }

        private void OnProcessExit(object sender, EventArgs e)
        {
            if (_exitingForUpdate)
            {
                return;
            }

            try
            {
                _sedentaryController.ForceReleaseAll();
            }
            catch
            {
            }

            try
            {
                _melodyPlayer.Stop();
            }
            catch
            {
            }

            try
            {
                _muteGuard.RestoreOnProcessExit(IsCurrentlyInScheduledLock());
            }
            catch
            {
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                _disposed = true;
                if (disposing)
                {
                    if (_signalRegistration != null)
                    {
                        _signalRegistration.Unregister(null);
                    }

                    SystemEvents.SessionSwitch -= OnSessionSwitch;
                    SystemEvents.PowerModeChanged -= OnPowerModeChanged;
                    SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
                    AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;

                    if (_pollTimer != null)
                    {
                        _pollTimer.Stop();
                        _pollTimer.Dispose();
                    }

                    if (_residualCleanupTimer != null)
                    {
                        _residualCleanupTimer.Dispose();
                        _residualCleanupTimer = null;
                    }

                    if (_updateCoordinator != null)
                    {
                        _updateCoordinator.StatusChanged -= OnUpdateStatusChanged;
                        _updateCoordinator.ReminderRequested -= OnUpdateReminderRequested;
                        _updateCoordinator.Dispose();
                    }

                    if (_syncCoordinator != null)
                    {
                        _syncCoordinator.PairingCompleted -= OnSyncPairingCompleted;
                        _syncCoordinator.RemoteSettingsApplied -= OnSyncRemoteSettingsApplied;
                        _syncCoordinator.LastSyncUtcUpdated -= OnSyncLastSyncUtcUpdated;
                        _syncCoordinator.RemoteActivityResetReceived -= OnSyncRemoteActivityResetReceived;
                        _syncCoordinator.RemoteLockAlignReceived -= OnSyncRemoteLockAlignReceived;
                        _syncCoordinator.RemoteUnpaired -= OnSyncRemoteUnpaired;
                        _syncCoordinator.StatusChanged -= OnSyncStatusChanged;
                        _syncCoordinator.Dispose();
                    }

                    _sedentaryController.BannerDismissRequested -= OnSedentaryBannerDismissed;
                    _sedentaryController.BannerPositionChanged -= OnSedentaryBannerPositionChanged;
                    _sedentaryController.EmergencyUnlockCompleted -= HandleSedentaryEmergencyUnlock;
                    _sedentaryController.ForceReleaseAll();
                    _sedentaryController.Dispose();

                    _melodyPlayer.Stop();
                    _melodyPlayer.Dispose();

                    _lockController.Dispose();
                    if (!_exitingForUpdate)
                    {
                        _muteGuard.RestoreOnProcessExit(IsCurrentlyInScheduledLock());
                    }

                    if (_settingsForm != null && !_settingsForm.IsDisposed)
                    {
                        _settingsForm.ForceClose();
                        _settingsForm.Dispose();
                    }

                    if (_notifyIcon != null)
                    {
                        _notifyIcon.Visible = false;
                        _notifyIcon.Dispose();
                    }

                    if (_trayMenu != null)
                    {
                        _trayMenu.Dispose();
                    }

                    if (_standbyIcon != null)
                    {
                        _standbyIcon.Dispose();
                    }

                    if (_lockedIcon != null)
                    {
                        _lockedIcon.Dispose();
                    }
                }
            }
            base.Dispose(disposing);
        }
    }
}
