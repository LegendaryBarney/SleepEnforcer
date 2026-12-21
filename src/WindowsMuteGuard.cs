using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace SleepEnforcer
{
    /// <summary>
    /// Persisted mute state written to %AppData%\SleepEnforcer\mute-state.json
    /// to guarantee cross-reboot recovery without ever unmuting a previously muted system.
    /// </summary>
    [DataContract]
    public sealed class MuteRecoveryState
    {
        [DataMember]
        public bool MutedByApp { get; set; }

        [DataMember]
        public bool PriorMuted { get; set; }

        [DataMember]
        public long LockEndUtcTicks { get; set; }

        [DataMember]
        public bool IsTestMode { get; set; }

        public MuteRecoveryState Clone()
        {
            MuteRecoveryState copy = new MuteRecoveryState();
            copy.MutedByApp = MutedByApp;
            copy.PriorMuted = PriorMuted;
            copy.LockEndUtcTicks = LockEndUtcTicks;
            copy.IsTestMode = IsTestMode;
            return copy;
        }
    }

    public interface IMuteStateStore
    {
        MuteRecoveryState Load();
        bool Save(MuteRecoveryState state);
        void Clear();
    }

    /// <summary>
    /// File-backed mute recovery store using temp-file atomic replacement.
    /// </summary>
    public sealed class FileMuteStateStore : IMuteStateStore
    {
        private readonly string _filePath;

        public FileMuteStateStore()
            : this(GetDefaultPath())
        {
        }

        public FileMuteStateStore(string filePath)
        {
            _filePath = filePath;
        }

        public static string GetDefaultPath()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(Path.Combine(appData, "SleepEnforcer"), "mute-state.json");
        }

        public MuteRecoveryState Load()
        {
            try
            {
                if (string.IsNullOrEmpty(_filePath) || !File.Exists(_filePath))
                {
                    return null;
                }

                string json = File.ReadAllText(_filePath, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(json))
                {
                    return null;
                }

                DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(MuteRecoveryState));
                byte[] bytes = Encoding.UTF8.GetBytes(json);
                using (MemoryStream ms = new MemoryStream(bytes))
                {
                    return serializer.ReadObject(ms) as MuteRecoveryState;
                }
            }
            catch
            {
                return null;
            }
        }

        public bool Save(MuteRecoveryState state)
        {
            if (state == null || string.IsNullOrEmpty(_filePath))
            {
                return false;
            }

            string tempPath = _filePath + ".tmp";
            try
            {
                string dir = Path.GetDirectoryName(_filePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(MuteRecoveryState));
                string json;
                using (MemoryStream ms = new MemoryStream())
                {
                    serializer.WriteObject(ms, state);
                    json = Encoding.UTF8.GetString(ms.ToArray());
                }

                File.WriteAllText(tempPath, json, Encoding.UTF8);

                if (File.Exists(_filePath))
                {
                    try
                    {
                        File.Replace(tempPath, _filePath, null, true);
                    }
                    catch
                    {
                        File.Copy(tempPath, _filePath, true);
                        SafeDelete(tempPath);
                    }
                }
                else
                {
                    File.Move(tempPath, _filePath);
                }

                return true;
            }
            catch
            {
                SafeDelete(tempPath);
                return false;
            }
        }

        public void Clear()
        {
            if (string.IsNullOrEmpty(_filePath))
            {
                return;
            }

            SafeDelete(_filePath);
            SafeDelete(_filePath + ".tmp");
        }

        private static void SafeDelete(string path)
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
            }
        }
    }

    /// <summary>
    /// Coordinates auto-mute during sleep locks and guaranteed restoration across normal exit,
    /// test completion, and hard reboots without ever overwriting original prior mute state.
    /// </summary>
    public sealed class WindowsMuteGuard
    {
        private readonly object _syncRoot = new object();
        private readonly ISystemAudioMuteBackend _backend;
        private readonly IMuteStateStore _store;
        private MuteRecoveryState _activeState;

        public WindowsMuteGuard()
            : this(new CoreAudioMuteBackend(), new FileMuteStateStore())
        {
        }

        public WindowsMuteGuard(ISystemAudioMuteBackend backend, IMuteStateStore store)
        {
            if (backend == null)
            {
                throw new ArgumentNullException("backend");
            }
            if (store == null)
            {
                throw new ArgumentNullException("store");
            }

            _backend = backend;
            _store = store;
        }

        public bool HasActiveMuteState
        {
            get
            {
                lock (_syncRoot)
                {
                    return _activeState != null && _activeState.MutedByApp;
                }
            }
        }

        public void RecoverOnStartup(DateTime utcNow, bool isCurrentlyInScheduledLock)
        {
            lock (_syncRoot)
            {
                MuteRecoveryState persisted = _store.Load();
                if (persisted == null || !persisted.MutedByApp)
                {
                    _activeState = null;
                    if (persisted != null)
                    {
                        _store.Clear();
                    }
                    return;
                }

                // If reboot happened mid-lock and we are still inside a real scheduled lock,
                // retain the original PriorMuted so unlock later restores accurately.
                if (isCurrentlyInScheduledLock && !persisted.IsTestMode)
                {
                    _activeState = persisted.Clone();
                    _backend.TrySetMasterMute(true);
                    return;
                }

                // Lock window has already expired (or previous run crashed in test mode):
                // immediately restore prior state and clear recovery marker.
                RestoreAndClearLocked(persisted);
            }
        }

        public void OnEnterLock(bool autoMuteEnabled, DateTime lockEndUtc, bool isTestMode)
        {
            if (!autoMuteEnabled)
            {
                return;
            }

            lock (_syncRoot)
            {
                MuteRecoveryState existing = _activeState;
                if (existing == null)
                {
                    MuteRecoveryState persisted = _store.Load();
                    if (persisted != null && persisted.MutedByApp)
                    {
                        existing = persisted;
                    }
                }

                if (existing != null && existing.MutedByApp)
                {
                    // Preserve original PriorMuted; never overwrite with current muted=true.
                    MuteRecoveryState updated = existing.Clone();
                    updated.LockEndUtcTicks = lockEndUtc.ToUniversalTime().Ticks;
                    updated.IsTestMode = isTestMode;
                    _activeState = updated;
                    _store.Save(updated);
                    _backend.TrySetMasterMute(true);
                    return;
                }

                bool priorMuted;
                if (!_backend.TryGetMasterMute(out priorMuted))
                {
                    // No audio endpoint available or COM failure: degrade gracefully without persisting bogus state.
                    return;
                }

                MuteRecoveryState next = new MuteRecoveryState();
                next.MutedByApp = true;
                next.PriorMuted = priorMuted;
                next.LockEndUtcTicks = lockEndUtc.ToUniversalTime().Ticks;
                next.IsTestMode = isTestMode;

                // Persist before muting so sudden power loss still knows the original state.
                _store.Save(next);
                _activeState = next;

                if (!priorMuted)
                {
                    if (!_backend.TrySetMasterMute(true))
                    {
                        _activeState = null;
                        _store.Clear();
                    }
                }
            }
        }

        public void OnExitLock()
        {
            lock (_syncRoot)
            {
                MuteRecoveryState state = _activeState;
                if (state == null)
                {
                    state = _store.Load();
                }

                if (state != null && state.MutedByApp)
                {
                    RestoreAndClearLocked(state);
                }
                else
                {
                    _activeState = null;
                    _store.Clear();
                }
            }
        }

        public void RestoreOnProcessExit(bool isStillInScheduledLock)
        {
            lock (_syncRoot)
            {
                MuteRecoveryState state = _activeState;
                if (state == null)
                {
                    state = _store.Load();
                }

                if (state == null || !state.MutedByApp)
                {
                    return;
                }

                // Keep mute-state.json intact if exiting during a real scheduled lock (e.g. OS reboot),
                // so the next boot decides whether to stay muted or restore.
                if (isStillInScheduledLock && !state.IsTestMode)
                {
                    return;
                }

                RestoreAndClearLocked(state);
            }
        }

        private void RestoreAndClearLocked(MuteRecoveryState state)
        {
            if (state != null && state.MutedByApp && !state.PriorMuted)
            {
                _backend.TrySetMasterMute(false);
            }

            _activeState = null;
            _store.Clear();
        }
    }
}
