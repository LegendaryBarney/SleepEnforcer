using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace SleepEnforcer
{
    public interface IUpdateSettingsStore
    {
        bool AutoCheckUpdates { get; }
        string LastUpdateCheckUtc { get; }
        string SkippedUpdateVersion { get; }
        string SnoozedUpdateVersion { get; }
        string SnoozedUntilUtc { get; }

        void SaveCheckTimestamp(string utcIso);
        void SaveSkippedVersion(string versionString);
        void SaveSnooze(string versionString, string untilUtcIso);
    }

    public sealed class AppSettingsUpdateStore : IUpdateSettingsStore
    {
        private readonly Func<AppSettings> _getSettings;
        private readonly Action<AppSettings> _saveSettings;

        public AppSettingsUpdateStore(Func<AppSettings> getSettings, Action<AppSettings> saveSettings)
        {
            if (getSettings == null) throw new ArgumentNullException("getSettings");
            if (saveSettings == null) throw new ArgumentNullException("saveSettings");
            _getSettings = getSettings;
            _saveSettings = saveSettings;
        }

        public bool AutoCheckUpdates
        {
            get { return _getSettings().AutoCheckUpdates; }
        }

        public string LastUpdateCheckUtc
        {
            get { return _getSettings().LastUpdateCheckUtc ?? ""; }
        }

        public string SkippedUpdateVersion
        {
            get { return _getSettings().SkippedUpdateVersion ?? ""; }
        }

        public string SnoozedUpdateVersion
        {
            get { return _getSettings().SnoozedUpdateVersion ?? ""; }
        }

        public string SnoozedUntilUtc
        {
            get { return _getSettings().SnoozedUntilUtc ?? ""; }
        }

        public void SaveCheckTimestamp(string utcIso)
        {
            AppSettings updated = _getSettings().Clone();
            updated.LastUpdateCheckUtc = utcIso ?? "";
            updated.Sanitize();
            _saveSettings(updated);
        }

        public void SaveSkippedVersion(string versionString)
        {
            AppSettings updated = _getSettings().Clone();
            updated.SkippedUpdateVersion = versionString ?? "";
            updated.Sanitize();
            _saveSettings(updated);
        }

        public void SaveSnooze(string versionString, string untilUtcIso)
        {
            AppSettings updated = _getSettings().Clone();
            updated.SnoozedUpdateVersion = versionString ?? "";
            updated.SnoozedUntilUtc = untilUtcIso ?? "";
            updated.Sanitize();
            _saveSettings(updated);
        }
    }

    public sealed class UpdateCoordinator : IDisposable
    {
        private static readonly TimeSpan PeriodicPollTick = TimeSpan.FromHours(1);

        private readonly object _sync = new object();
        private readonly SemanticVersion _currentVersion;
        private readonly IUpdateHttpClient _httpClient;
        private readonly IUpdateSettingsStore _settingsStore;
        private readonly IUpdateApplier _applier;
        private readonly Func<bool> _isGuardBusyProvider;
        private readonly Func<DateTime> _utcNowProvider;
        private readonly string _targetExePath;
        private readonly bool _enableBackgroundTimer;

        private UpdateState _state;
        private UpdateCandidate _candidate;
        private string _statusMessage;
        private UpdateErrorKind _errorKind;
        private string _errorMessage;
        private long _bytesReceived;
        private long _totalBytes;
        private int _progressPercent;
        private string _verifiedFilePath;
        private string _fallbackReleaseUrl;
        private bool _isBackgroundCheck;
        private string _pendingReminderForVersion;
        private bool _isBusy;
        private bool _disposed;
        private CancellationTokenSource _activeCts;
        private Timer _startupTimer;
        private Timer _periodicTimer;

        public event EventHandler<UpdateStatusSnapshot> StatusChanged;
        public event EventHandler<UpdateCandidate> ReminderRequested;

        public UpdateCoordinator(
            SemanticVersion currentVersion,
            IUpdateHttpClient httpClient,
            IUpdateSettingsStore settingsStore,
            IUpdateApplier applier,
            Func<bool> isGuardBusyProvider,
            Func<DateTime> utcNowProvider,
            string targetExePath,
            bool enableBackgroundTimer)
        {
            if (currentVersion == null) throw new ArgumentNullException("currentVersion");
            if (httpClient == null) throw new ArgumentNullException("httpClient");
            if (settingsStore == null) throw new ArgumentNullException("settingsStore");
            if (applier == null) throw new ArgumentNullException("applier");

            _currentVersion = currentVersion;
            _httpClient = httpClient;
            _settingsStore = settingsStore;
            _applier = applier;
            _isGuardBusyProvider = isGuardBusyProvider ?? DefaultNotBusy;
            _utcNowProvider = utcNowProvider ?? DefaultUtcNow;
            _targetExePath = targetExePath ?? "";
            _enableBackgroundTimer = enableBackgroundTimer;

            _state = UpdateState.Idle;
            _statusMessage = "目前版本：v" + _currentVersion.ToString();
            _errorKind = UpdateErrorKind.None;
            _errorMessage = "";
            _verifiedFilePath = "";
            _fallbackReleaseUrl = UpdatePolicy.ReleasesPageUrl;
            _pendingReminderForVersion = "";
        }

        private static bool DefaultNotBusy()
        {
            return false;
        }

        private static DateTime DefaultUtcNow()
        {
            return DateTime.UtcNow;
        }

        public UpdateStatusSnapshot GetSnapshot()
        {
            lock (_sync)
            {
                return BuildSnapshotLocked();
            }
        }

        private UpdateStatusSnapshot BuildSnapshotLocked()
        {
            bool shouldPromptBanner = false;
            if (_candidate != null &&
                (_state == UpdateState.UpdateAvailable || _state == UpdateState.ReadyToInstall))
            {
                DateTime nowUtc = _utcNowProvider();
                bool guardBusy = _isGuardBusyProvider();
                shouldPromptBanner = UpdatePolicy.ShouldAutoNotify(
                    _candidate,
                    _settingsStore.SkippedUpdateVersion,
                    _settingsStore.SnoozedUpdateVersion,
                    _settingsStore.SnoozedUntilUtc,
                    !_isBackgroundCheck,
                    guardBusy,
                    nowUtc);
            }

            return new UpdateStatusSnapshot(
                _state,
                _currentVersion.ToString(),
                _candidate,
                _statusMessage,
                _errorKind,
                _errorMessage,
                _bytesReceived,
                _totalBytes,
                _progressPercent,
                _verifiedFilePath,
                _fallbackReleaseUrl,
                _isBackgroundCheck,
                shouldPromptBanner,
                _settingsStore.LastUpdateCheckUtc);
        }

        public void StartBackgroundSchedule()
        {
            if (!_enableBackgroundTimer)
            {
                return;
            }

            lock (_sync)
            {
                if (_disposed)
                {
                    return;
                }

                if (_startupTimer == null)
                {
                    _startupTimer = new Timer(
                        OnScheduledTick,
                        null,
                        TimeSpan.FromSeconds(UpdatePolicy.StartupCheckDelaySeconds),
                        Timeout.InfiniteTimeSpan);
                }

                if (_periodicTimer == null)
                {
                    _periodicTimer = new Timer(
                        OnScheduledTick,
                        null,
                        PeriodicPollTick,
                        PeriodicPollTick);
                }
            }
        }

        private void OnScheduledTick(object state)
        {
            CheckForUpdates(false);
        }

        public bool CheckForUpdatesAsync(bool isManual)
        {
            lock (_sync)
            {
                if (_disposed || _isBusy)
                {
                    return false;
                }
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                CheckForUpdates(isManual);
            });
            return true;
        }

        public bool CheckForUpdates(bool isManual)
        {
            CancellationTokenSource cts;
            UpdateStatusSnapshot startSnapshot;

            lock (_sync)
            {
                if (_disposed || _isBusy)
                {
                    return false;
                }

                DateTime nowUtc = _utcNowProvider();
                if (!isManual && !UpdatePolicy.IsCheckDue(_settingsStore.AutoCheckUpdates, _settingsStore.LastUpdateCheckUtc, nowUtc))
                {
                    return false;
                }

                _isBusy = true;
                _isBackgroundCheck = !isManual;
                _state = UpdateState.Checking;
                _errorKind = UpdateErrorKind.None;
                _errorMessage = "";
                _bytesReceived = 0;
                _totalBytes = 0;
                _progressPercent = 0;
                _statusMessage = "正在檢查更新...";
                cts = new CancellationTokenSource();
                _activeCts = cts;
                startSnapshot = BuildSnapshotLocked();
            }

            RaiseStatusChanged(startSnapshot);

            UpdateCandidate reminderToRaise = null;
            UpdateStatusSnapshot endSnapshot = null;

            try
            {
                string json = _httpClient.FetchReleasesJson(cts.Token);
                GitHubReleaseDto[] releases = UpdatePolicy.ParseReleasesJson(json);
                UpdateCheckResult checkResult = UpdatePolicy.SelectUpdateCandidate(
                    releases,
                    UpdateChannel.Windows,
                    _currentVersion);

                string checkTimestamp = UpdatePolicy.FormatIsoUtc(_utcNowProvider());
                _settingsStore.SaveCheckTimestamp(checkTimestamp);

                if (!checkResult.HasUpdate)
                {
                    if (checkResult.ErrorKind != UpdateErrorKind.None)
                    {
                        string errFallback = string.IsNullOrEmpty(checkResult.FallbackReleaseUrl)
                            ? UpdatePolicy.ReleasesPageUrl
                            : checkResult.FallbackReleaseUrl;
                        endSnapshot = FinishCheckErrorLockedOrSilent(
                            isManual,
                            checkResult.ErrorKind,
                            checkResult.ErrorMessage,
                            errFallback);
                    }
                    else
                    {
                        lock (_sync)
                        {
                            _candidate = null;
                            _verifiedFilePath = "";
                            _pendingReminderForVersion = "";
                            _state = UpdateState.UpToDate;
                            _errorKind = UpdateErrorKind.None;
                            _errorMessage = "";
                            _fallbackReleaseUrl = UpdatePolicy.ReleasesPageUrl;
                            _statusMessage = "目前已是最新版本（v" + _currentVersion.ToString() + "）";
                            endSnapshot = BuildSnapshotLocked();
                        }
                    }
                }
                else
                {
                    UpdateCandidate candidate = ResolveChecksum(checkResult.Candidate, cts.Token);
                    if (string.IsNullOrEmpty(candidate.ExpectedSha256))
                    {
                        endSnapshot = FinishCheckErrorLockedOrSilent(
                            isManual,
                            UpdateErrorKind.MissingChecksum,
                            UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.MissingChecksum),
                            candidate.ReleasePageUrl);
                    }
                    else
                    {
                        DateTime nowAfter = _utcNowProvider();
                        bool guardBusy = _isGuardBusyProvider();

                        lock (_sync)
                        {
                            bool keepVerifiedPath = _candidate != null &&
                                _candidate.Version == candidate.Version &&
                                !string.IsNullOrEmpty(_verifiedFilePath) &&
                                File.Exists(_verifiedFilePath);

                            _candidate = candidate;
                            if (!keepVerifiedPath)
                            {
                                _verifiedFilePath = "";
                            }

                            _state = keepVerifiedPath ? UpdateState.ReadyToInstall : UpdateState.UpdateAvailable;
                            _errorKind = UpdateErrorKind.None;
                            _errorMessage = "";
                            _fallbackReleaseUrl = candidate.ReleasePageUrl;
                            _statusMessage = "發現新版本 v" + candidate.Version.ToString();

                            if (!isManual)
                            {
                                bool suppressedByUser =
                                    UpdatePolicy.IsVersionSkipped(candidate.Version, _settingsStore.SkippedUpdateVersion) ||
                                    UpdatePolicy.IsVersionSnoozed(
                                        candidate.Version,
                                        _settingsStore.SnoozedUpdateVersion,
                                        _settingsStore.SnoozedUntilUtc,
                                        nowAfter);

                                if (!suppressedByUser)
                                {
                                    if (guardBusy)
                                    {
                                        _pendingReminderForVersion = candidate.Version.ToString();
                                    }
                                    else
                                    {
                                        _pendingReminderForVersion = "";
                                        reminderToRaise = candidate;
                                    }
                                }
                            }
                            else
                            {
                                _pendingReminderForVersion = "";
                            }

                            endSnapshot = BuildSnapshotLocked();
                        }
                    }
                }
            }
            catch (UpdateException uex)
            {
                string fallback;
                lock (_sync)
                {
                    fallback = string.IsNullOrEmpty(_fallbackReleaseUrl)
                        ? UpdatePolicy.ReleasesPageUrl
                        : _fallbackReleaseUrl;
                }
                endSnapshot = FinishCheckErrorLockedOrSilent(isManual, uex.ErrorKind, uex.Message, fallback);
            }
            catch (OperationCanceledException)
            {
                endSnapshot = FinishCheckErrorLockedOrSilent(
                    isManual,
                    UpdateErrorKind.Cancelled,
                    UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.Cancelled),
                    UpdatePolicy.ReleasesPageUrl);
            }
            catch (Exception)
            {
                endSnapshot = FinishCheckErrorLockedOrSilent(
                    isManual,
                    UpdateErrorKind.InvalidResponse,
                    UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.InvalidResponse),
                    UpdatePolicy.ReleasesPageUrl);
            }
            finally
            {
                lock (_sync)
                {
                    _isBusy = false;
                    if (_activeCts == cts)
                    {
                        _activeCts = null;
                    }
                    cts.Dispose();
                    if (endSnapshot == null)
                    {
                        endSnapshot = BuildSnapshotLocked();
                    }
                }
            }

            RaiseStatusChanged(endSnapshot);
            if (reminderToRaise != null)
            {
                RaiseReminderRequested(reminderToRaise);
            }
            return true;
        }

        private UpdateCandidate ResolveChecksum(UpdateCandidate candidate, CancellationToken cancellationToken)
        {
            if (candidate == null)
            {
                return null;
            }

            if (UpdatePolicy.IsValidSha256Hex(candidate.ExpectedSha256))
            {
                return candidate;
            }

            if (!string.IsNullOrEmpty(candidate.ChecksumAssetUrl))
            {
                try
                {
                    string sumsText = _httpClient.FetchTextFile(
                        candidate.ChecksumAssetUrl,
                        UpdatePolicy.MaxSha256SumsBytes,
                        UpdatePolicy.ApiTimeoutMs,
                        UpdatePolicy.ApiTimeoutMs,
                        cancellationToken);

                    string sumsSha;
                    if (UpdatePolicy.TryParseSha256Sums(sumsText, candidate.AssetName, out sumsSha))
                    {
                        return candidate.WithChecksum(sumsSha, "sha256sums");
                    }
                }
                catch (UpdateException uex)
                {
                    if (uex.ErrorKind == UpdateErrorKind.RedirectBlocked ||
                        uex.ErrorKind == UpdateErrorKind.Cancelled)
                    {
                        throw;
                    }
                    // Fall through to layer 3 release notes parsing if SHA256SUMS.txt failed transiently.
                }
            }

            string bodySha;
            if (UpdatePolicy.TryParseSha256FromBody(candidate.ReleaseNotesRaw, candidate.AssetName, out bodySha))
            {
                return candidate.WithChecksum(bodySha, "body");
            }

            return candidate;
        }

        private UpdateStatusSnapshot FinishCheckErrorLockedOrSilent(
            bool isManual,
            UpdateErrorKind kind,
            string message,
            string fallbackUrl)
        {
            lock (_sync)
            {
                if (!isManual)
                {
                    // Silent background check: never disturb user or clobber a previously known candidate.
                    if (_candidate != null)
                    {
                        _state = !string.IsNullOrEmpty(_verifiedFilePath) && File.Exists(_verifiedFilePath)
                            ? UpdateState.ReadyToInstall
                            : UpdateState.UpdateAvailable;
                        _statusMessage = "發現新版本 v" + _candidate.Version.ToString();
                    }
                    else
                    {
                        _state = UpdateState.Idle;
                        _statusMessage = "目前版本：v" + _currentVersion.ToString();
                    }
                    _errorKind = UpdateErrorKind.None;
                    _errorMessage = "";
                    return BuildSnapshotLocked();
                }

                if (kind == UpdateErrorKind.Cancelled)
                {
                    _state = _candidate != null ? UpdateState.UpdateAvailable : UpdateState.Idle;
                    _errorKind = UpdateErrorKind.None;
                    _errorMessage = "";
                    _statusMessage = UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.Cancelled);
                    return BuildSnapshotLocked();
                }

                _state = UpdateState.Error;
                _errorKind = kind;
                _errorMessage = string.IsNullOrEmpty(message) ? UpdatePolicy.GetFriendlyErrorMessage(kind) : message;
                _statusMessage = _errorMessage;
                _fallbackReleaseUrl = string.IsNullOrEmpty(fallbackUrl) ? UpdatePolicy.ReleasesPageUrl : fallbackUrl;
                return BuildSnapshotLocked();
            }
        }

        public void OnGuardStateChanged()
        {
            UpdateCandidate reminderToRaise = null;
            UpdateStatusSnapshot snapshot = null;

            lock (_sync)
            {
                if (_disposed || _isGuardBusyProvider())
                {
                    return;
                }

                if (string.IsNullOrEmpty(_pendingReminderForVersion) || _candidate == null)
                {
                    return;
                }

                if (!string.Equals(_candidate.Version.ToString(), _pendingReminderForVersion, StringComparison.Ordinal))
                {
                    _pendingReminderForVersion = "";
                    return;
                }

                DateTime nowUtc = _utcNowProvider();
                bool suppressed =
                    UpdatePolicy.IsVersionSkipped(_candidate.Version, _settingsStore.SkippedUpdateVersion) ||
                    UpdatePolicy.IsVersionSnoozed(
                        _candidate.Version,
                        _settingsStore.SnoozedUpdateVersion,
                        _settingsStore.SnoozedUntilUtc,
                        nowUtc);

                _pendingReminderForVersion = "";
                if (!suppressed)
                {
                    reminderToRaise = _candidate;
                    snapshot = BuildSnapshotLocked();
                }
            }

            if (snapshot != null)
            {
                RaiseStatusChanged(snapshot);
            }
            if (reminderToRaise != null)
            {
                RaiseReminderRequested(reminderToRaise);
            }
        }

        public void SnoozeCurrentCandidate()
        {
            UpdateStatusSnapshot snapshot = null;
            lock (_sync)
            {
                if (_candidate == null)
                {
                    return;
                }

                DateTime untilUtc = _utcNowProvider().Add(UpdatePolicy.SnoozeDuration);
                _settingsStore.SaveSnooze(_candidate.Version.ToString(), UpdatePolicy.FormatIsoUtc(untilUtc));
                if (string.Equals(_pendingReminderForVersion, _candidate.Version.ToString(), StringComparison.Ordinal))
                {
                    _pendingReminderForVersion = "";
                }
                snapshot = BuildSnapshotLocked();
            }

            RaiseStatusChanged(snapshot);
        }

        public void SkipCurrentCandidate()
        {
            UpdateStatusSnapshot snapshot = null;
            lock (_sync)
            {
                if (_candidate == null)
                {
                    return;
                }

                _settingsStore.SaveSkippedVersion(_candidate.Version.ToString());
                if (string.Equals(_pendingReminderForVersion, _candidate.Version.ToString(), StringComparison.Ordinal))
                {
                    _pendingReminderForVersion = "";
                }
                snapshot = BuildSnapshotLocked();
            }

            RaiseStatusChanged(snapshot);
        }

        public bool StartDownloadAndVerifyAsync()
        {
            lock (_sync)
            {
                if (_disposed || _isBusy || _candidate == null)
                {
                    return false;
                }
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                DownloadAndVerifyCurrentCandidate();
            });
            return true;
        }

        public bool DownloadAndVerifyCurrentCandidate()
        {
            UpdateCandidate candidate;
            CancellationTokenSource cts;
            UpdateStatusSnapshot startSnapshot;

            lock (_sync)
            {
                if (_disposed || _isBusy || _candidate == null)
                {
                    return false;
                }

                if (!UpdatePolicy.IsValidSha256Hex(_candidate.ExpectedSha256))
                {
                    _state = UpdateState.Error;
                    _errorKind = UpdateErrorKind.MissingChecksum;
                    _errorMessage = UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.MissingChecksum);
                    _statusMessage = _errorMessage;
                    _fallbackReleaseUrl = _candidate.ReleasePageUrl;
                    startSnapshot = BuildSnapshotLocked();
                    cts = null;
                    candidate = null;
                }
                else
                {
                    candidate = _candidate;
                    _isBusy = true;
                    _isBackgroundCheck = false;
                    _state = UpdateState.Downloading;
                    _errorKind = UpdateErrorKind.None;
                    _errorMessage = "";
                    _bytesReceived = 0;
                    _totalBytes = candidate.ExpectedSize;
                    _progressPercent = 0;
                    _verifiedFilePath = "";
                    _statusMessage = "正在下載新版本 v" + candidate.Version.ToString() + "...";
                    cts = new CancellationTokenSource();
                    _activeCts = cts;
                    startSnapshot = BuildSnapshotLocked();
                }
            }

            RaiseStatusChanged(startSnapshot);
            if (candidate == null || cts == null)
            {
                return false;
            }

            string updatesDir = _applier.UpdatesDirectory;
            string finalPath = Path.Combine(updatesDir, UpdateApplier.SanitizeUpdatesFileName(candidate.Version));
            string partPath = finalPath + ".part";
            bool verifiedOk = false;
            UpdateStatusSnapshot endSnapshot = null;

            try
            {
                if (!Directory.Exists(updatesDir))
                {
                    Directory.CreateDirectory(updatesDir);
                }

                _httpClient.DownloadFile(
                    candidate.AssetDownloadUrl,
                    partPath,
                    UpdatePolicy.MaxWindowsAssetBytes,
                    UpdatePolicy.DownloadConnectTimeoutMs,
                    UpdatePolicy.DownloadReadTimeoutMs,
                    delegate(long received, long reportedTotal)
                    {
                        UpdateStatusSnapshot progressSnap;
                        lock (_sync)
                        {
                            long total = reportedTotal > 0 ? reportedTotal : candidate.ExpectedSize;
                            _bytesReceived = received;
                            _totalBytes = total;
                            _progressPercent = total > 0
                                ? (int)Math.Min(100L, Math.Max(0L, (received * 100L) / total))
                                : 0;
                            progressSnap = BuildSnapshotLocked();
                        }
                        RaiseStatusChanged(progressSnap);
                    },
                    cts.Token);

                UpdateStatusSnapshot verifySnapshot;
                lock (_sync)
                {
                    _state = UpdateState.Verifying;
                    _progressPercent = 100;
                    _statusMessage = "正在驗證檔案完整性（SHA-256）...";
                    verifySnapshot = BuildSnapshotLocked();
                }
                RaiseStatusChanged(verifySnapshot);

                UpdateErrorKind verifyError;
                string verifyMsg;
                if (!_applier.VerifyFile(partPath, candidate.ExpectedSize, candidate.ExpectedSha256, out verifyError, out verifyMsg))
                {
                    TryDeleteQuietly(partPath);
                    lock (_sync)
                    {
                        _state = UpdateState.Error;
                        _errorKind = verifyError;
                        _errorMessage = string.IsNullOrEmpty(verifyMsg) ? UpdatePolicy.GetFriendlyErrorMessage(verifyError) : verifyMsg;
                        _statusMessage = _errorMessage;
                        _fallbackReleaseUrl = candidate.ReleasePageUrl;
                        endSnapshot = BuildSnapshotLocked();
                    }
                }
                else
                {
                    if (File.Exists(finalPath))
                    {
                        File.Delete(finalPath);
                    }
                    File.Move(partPath, finalPath);

                    verifiedOk = true;
                    lock (_sync)
                    {
                        _state = UpdateState.ReadyToInstall;
                        _verifiedFilePath = finalPath;
                        _errorKind = UpdateErrorKind.None;
                        _errorMessage = "";
                        _bytesReceived = candidate.ExpectedSize;
                        _totalBytes = candidate.ExpectedSize;
                        _progressPercent = 100;
                        _statusMessage = "檔案已通過 SHA-256 校驗，準備套用更新。";
                        endSnapshot = BuildSnapshotLocked();
                    }
                }
            }
            catch (UpdateException uex)
            {
                TryDeleteQuietly(partPath);
                lock (_sync)
                {
                    if (uex.ErrorKind == UpdateErrorKind.Cancelled)
                    {
                        _state = UpdateState.UpdateAvailable;
                        _errorKind = UpdateErrorKind.None;
                        _errorMessage = "";
                        _bytesReceived = 0;
                        _progressPercent = 0;
                        _statusMessage = UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.Cancelled);
                    }
                    else
                    {
                        _state = UpdateState.Error;
                        _errorKind = uex.ErrorKind;
                        _errorMessage = string.IsNullOrEmpty(uex.Message) ? UpdatePolicy.GetFriendlyErrorMessage(uex.ErrorKind) : uex.Message;
                        _statusMessage = _errorMessage;
                        _fallbackReleaseUrl = candidate.ReleasePageUrl;
                    }
                    endSnapshot = BuildSnapshotLocked();
                }
            }
            catch (IOException)
            {
                TryDeleteQuietly(partPath);
                lock (_sync)
                {
                    _state = UpdateState.Error;
                    _errorKind = UpdateErrorKind.DiskError;
                    _errorMessage = UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.DiskError);
                    _statusMessage = _errorMessage;
                    _fallbackReleaseUrl = candidate.ReleasePageUrl;
                    endSnapshot = BuildSnapshotLocked();
                }
            }
            catch (UnauthorizedAccessException)
            {
                TryDeleteQuietly(partPath);
                lock (_sync)
                {
                    _state = UpdateState.Error;
                    _errorKind = UpdateErrorKind.DiskError;
                    _errorMessage = UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.DiskError);
                    _statusMessage = _errorMessage;
                    _fallbackReleaseUrl = candidate.ReleasePageUrl;
                    endSnapshot = BuildSnapshotLocked();
                }
            }
            finally
            {
                lock (_sync)
                {
                    _isBusy = false;
                    if (_activeCts == cts)
                    {
                        _activeCts = null;
                    }
                    cts.Dispose();
                    if (endSnapshot == null)
                    {
                        endSnapshot = BuildSnapshotLocked();
                    }
                }
            }

            RaiseStatusChanged(endSnapshot);
            return verifiedOk;
        }

        public void CancelActiveOperation()
        {
            lock (_sync)
            {
                if (_activeCts != null)
                {
                    try
                    {
                        _activeCts.Cancel();
                    }
                    catch
                    {
                        // Ignore cancellation races.
                    }
                }
            }
        }

        public bool TryLaunchVerifiedUpdate(out string errorMessage)
        {
            errorMessage = "";
            UpdateCandidate candidate;
            string verifiedPath;
            UpdateStatusSnapshot snapshot = null;

            lock (_sync)
            {
                if (_disposed || _isBusy || _state != UpdateState.ReadyToInstall || _candidate == null || string.IsNullOrEmpty(_verifiedFilePath))
                {
                    errorMessage = UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.ApplyFailed);
                    return false;
                }

                if (_isGuardBusyProvider())
                {
                    errorMessage = "目前正在鎖屏或休息霸屏中，將於結束後再套用更新。";
                    return false;
                }

                candidate = _candidate;
                verifiedPath = _verifiedFilePath;
                _isBusy = true;
                _state = UpdateState.Applying;
                _statusMessage = "正在啟動更新程序...";
                snapshot = BuildSnapshotLocked();
            }

            RaiseStatusChanged(snapshot);

            UpdateErrorKind recheckError;
            string recheckMessage;
            if (!_applier.VerifyFile(verifiedPath, candidate.ExpectedSize, candidate.ExpectedSha256, out recheckError, out recheckMessage))
            {
                TryDeleteQuietly(verifiedPath);
                UpdateStatusSnapshot errSnap;
                lock (_sync)
                {
                    _isBusy = false;
                    _verifiedFilePath = "";
                    _state = UpdateState.Error;
                    _errorKind = recheckError == UpdateErrorKind.None ? UpdateErrorKind.ChecksumMismatch : recheckError;
                    _errorMessage = UpdatePolicy.GetFriendlyErrorMessage(_errorKind);
                    _statusMessage = _errorMessage;
                    _fallbackReleaseUrl = candidate.ReleasePageUrl;
                    errSnap = BuildSnapshotLocked();
                }
                errorMessage = _errorMessage;
                RaiseStatusChanged(errSnap);
                return false;
            }

            UpdateApplyOptions applyOptions = new UpdateApplyOptions();
            applyOptions.TargetPath = _targetExePath;
            applyOptions.SourcePath = verifiedPath;
            applyOptions.AllowedSourceDirectory = _applier.UpdatesDirectory;
            applyOptions.WaitPid = Process.GetCurrentProcess().Id;
            applyOptions.ExpectedSha256 = candidate.ExpectedSha256;
            applyOptions.ExpectedSize = candidate.ExpectedSize;
            applyOptions.UpdatedFromVersion = _currentVersion.ToString();
            applyOptions.RelaunchAfterApply = true;

            string startErr;
            if (!_applier.StartApplyUpdate(applyOptions, out startErr))
            {
                UpdateStatusSnapshot failSnap;
                lock (_sync)
                {
                    _isBusy = false;
                    _state = UpdateState.Error;
                    _errorKind = UpdateErrorKind.ApplyFailed;
                    _errorMessage = UpdatePolicy.GetFriendlyErrorMessage(UpdateErrorKind.ApplyFailed);
                    _statusMessage = _errorMessage;
                    _fallbackReleaseUrl = candidate.ReleasePageUrl;
                    failSnap = BuildSnapshotLocked();
                }
                errorMessage = string.IsNullOrEmpty(startErr) ? _errorMessage : startErr;
                RaiseStatusChanged(failSnap);
                return false;
            }

            lock (_sync)
            {
                _isBusy = false;
            }
            return true;
        }

        private void RaiseStatusChanged(UpdateStatusSnapshot snapshot)
        {
            if (snapshot == null) return;
            EventHandler<UpdateStatusSnapshot> handler = StatusChanged;
            if (handler != null)
            {
                handler(this, snapshot);
            }
        }

        private void RaiseReminderRequested(UpdateCandidate candidate)
        {
            if (candidate == null) return;
            EventHandler<UpdateCandidate> handler = ReminderRequested;
            if (handler != null)
            {
                handler(this, candidate);
            }
        }

        private static void TryDeleteQuietly(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // Best-effort temp cleanup.
            }
        }

        public void Dispose()
        {
            Timer startup;
            Timer periodic;
            CancellationTokenSource cts;

            lock (_sync)
            {
                if (_disposed)
                {
                    return;
                }
                _disposed = true;
                startup = _startupTimer;
                periodic = _periodicTimer;
                cts = _activeCts;
                _startupTimer = null;
                _periodicTimer = null;
                _activeCts = null;
            }

            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
            }
            if (startup != null) startup.Dispose();
            if (periodic != null) periodic.Dispose();
        }
    }
}
