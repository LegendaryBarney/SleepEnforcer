using System;

namespace SleepEnforcer
{
    /// <summary>
    /// Coordinates entering, maintaining, and cleanly exiting sleep lock mode:
    /// - Multi-monitor fullscreen topmost overlay (LockOverlayForm)
    /// - Low-level keyboard hook (KeyboardHook)
    /// - 100Hz cursor pinning & clipping (MouseLocker)
    /// - Wireless controller mapper process termination (ProcessBlocker)
    /// Supports both scheduled enforcement and safe short-duration test runs.
    /// </summary>
    public sealed class LockSessionController : IDisposable
    {
        private readonly KeyboardHook _keyboardHook = new KeyboardHook();
        private readonly MouseLocker _mouseLocker = new MouseLocker();
        private LockOverlayForm _overlayForm;
        private DateTime _lastProcessSweepUtc = DateTime.MinValue;
        private string _activeHeadline = "該去睡覺了";
        private string _activeSubtitle = "";
        private bool _isTestMode;
        private bool _blockControllerApps;
        private bool _isLocked;
        private bool _disposed;

        public bool IsLocked
        {
            get { return _isLocked; }
        }

        public bool IsTestMode
        {
            get { return _isLocked && _isTestMode; }
        }

        public void EnterLockMode(
            TimeSpan remaining,
            string headline,
            string subtitle,
            bool isTestMode,
            bool blockControllerApps)
        {
            if (_disposed || _isLocked)
            {
                return;
            }

            _isLocked = true;
            _activeHeadline = headline;
            _activeSubtitle = subtitle;
            _isTestMode = isTestMode;
            _blockControllerApps = blockControllerApps;

            // 1. Terminate controller-to-desktop mapping processes (e.g. steam.exe) when enabled.
            if (_blockControllerApps)
            {
                ProcessBlocker.TerminateControllerInputProcesses();
                _lastProcessSweepUtc = DateTime.UtcNow;
            }

            // 2. Show full virtual-screen black topmost overlay with WS_EX_TOOLWINDOW.
            _overlayForm = new LockOverlayForm(_activeHeadline, _activeSubtitle, _isTestMode);
            _overlayForm.UpdateCountdown(remaining);
            _overlayForm.Show();
            _overlayForm.ApplyVirtualScreenBoundsAndTopmost();

            // 3. Install low-level keyboard hook (swallowing all keys except Ctrl+Alt+Del base keys).
            _keyboardHook.Install();

            // 4. Start 100Hz global cursor pinning to primary screen center.
            _mouseLocker.Start();
        }

        public void TickWhileLocked(TimeSpan remaining)
        {
            if (_disposed || !_isLocked)
            {
                return;
            }

            if (_overlayForm == null || _overlayForm.IsDisposed)
            {
                _overlayForm = new LockOverlayForm(_activeHeadline, _activeSubtitle, _isTestMode);
                _overlayForm.Show();
            }

            _overlayForm.UpdateCountdown(remaining);
            _overlayForm.ApplyVirtualScreenBoundsAndTopmost();

            // Ensure hook & mouse locker remain active
            if (!_keyboardHook.IsInstalled)
            {
                _keyboardHook.Install();
            }
            if (!_mouseLocker.IsRunning)
            {
                _mouseLocker.Start();
            }

            // Periodically sweep controller-mapping processes every 5 seconds in case Steam auto-restarts.
            if (_blockControllerApps && (DateTime.UtcNow - _lastProcessSweepUtc).TotalSeconds >= 5.0)
            {
                ProcessBlocker.TerminateControllerInputProcesses();
                _lastProcessSweepUtc = DateTime.UtcNow;
            }
        }

        public void ExitLockMode()
        {
            if (!_isLocked && _overlayForm == null)
            {
                return;
            }

            _isLocked = false;
            _isTestMode = false;

            // Release input restrictions first so user immediately regains control.
            try
            {
                _keyboardHook.Uninstall();
            }
            catch
            {
            }

            try
            {
                _mouseLocker.Stop();
            }
            catch
            {
            }

            if (_overlayForm != null)
            {
                try
                {
                    _overlayForm.AllowCloseAndClose();
                    _overlayForm.Dispose();
                }
                catch
                {
                }
                finally
                {
                    _overlayForm = null;
                }
            }
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                ExitLockMode();
                _keyboardHook.Dispose();
                _mouseLocker.Dispose();
                _disposed = true;
            }
        }
    }
}
