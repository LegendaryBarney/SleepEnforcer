using System;
using System.Drawing;

namespace SleepEnforcer
{
    /// <summary>
    /// Declarative UI/hook coordinator for the workday sedentary break and eye-care subsystem.
    /// Manages only FloatingCareBannerForm, SedentaryBreakOverlayForm, and KeyboardHook.
    /// Structurally isolated from cursor locking, background process termination, and system audio muting
    /// so background tasks and sound continue uninterrupted while the user rests.
    /// </summary>
    public sealed class SedentaryBreakController : IDisposable
    {
        private readonly KeyboardHook _keyboardHook = new KeyboardHook();
        private FloatingCareBannerForm _bannerForm;
        private SedentaryBreakOverlayForm _overlayForm;
        private bool _overlayIsTestMode;
        private bool _hasCustomBannerPos;
        private int _savedBannerX;
        private int _savedBannerY;
        private bool _disposed;

        public event Action BannerDismissRequested;
        public event Action<Point> BannerPositionChanged;
        public event Action EmergencyUnlockCompleted;

        public void SetSavedBannerPosition(bool hasCustomPos, int x, int y)
        {
            _hasCustomBannerPos = hasCustomPos;
            _savedBannerX = x;
            _savedBannerY = y;
            if (_bannerForm != null && !_bannerForm.IsDisposed)
            {
                _bannerForm.SetSavedCustomPosition(hasCustomPos, x, y);
            }
        }

        public bool IsOverlayActive
        {
            get { return _overlayForm != null && !_overlayForm.IsDisposed; }
        }

        public bool IsBannerActive
        {
            get { return _bannerForm != null && !_bannerForm.IsDisposed && _bannerForm.Visible; }
        }

        public void ApplySnapshot(SedentaryTickSnapshot snapshot)
        {
            if (_disposed || snapshot == null)
            {
                return;
            }

            if (snapshot.ShouldShowOverlay)
            {
                CloseBannerSafely();

                bool wantsTestMode = (snapshot.State == SedentaryGuardState.TestSedentaryBreak);
                if (_overlayForm != null && !_overlayForm.IsDisposed && _overlayIsTestMode != wantsTestMode)
                {
                    CloseOverlaySafely(false, false);
                }

                if (_overlayForm == null || _overlayForm.IsDisposed)
                {
                    IntPtr prevForegroundHwnd = CaptureNonOwnForegroundWindow();
                    _overlayIsTestMode = wantsTestMode;
                    _overlayForm = new SedentaryBreakOverlayForm(wantsTestMode);
                    _overlayForm.CaptureInitialForegroundWindow(prevForegroundHwnd);
                    _overlayForm.EmergencyUnlocked += OnOverlayEmergencyUnlocked;
                    _overlayForm.UpdateCountdown(snapshot.PhaseRemaining);
                    _overlayForm.Show();
                    _overlayForm.EnsureTopmostForegroundOverFullscreen(DateTime.UtcNow, true);
                }
                else
                {
                    _overlayForm.UpdateCountdown(snapshot.PhaseRemaining);
                    _overlayForm.EnsureTopmostForegroundOverFullscreen(DateTime.UtcNow, false);
                }

                if (!_keyboardHook.IsInstalled)
                {
                    _keyboardHook.Install();
                }
            }
            else
            {
                // Always restore keyboard control BEFORE closing the overlay.
                if (_keyboardHook.IsInstalled)
                {
                    _keyboardHook.Uninstall();
                }

                bool preemptedByNightLock = (snapshot.State == SedentaryGuardState.YieldedToNightLock);
                bool exitedNormally = !preemptedByNightLock;
                CloseOverlaySafely(exitedNormally, preemptedByNightLock);

                if (snapshot.ShouldShowBanner)
                {
                    FloatingBannerKind kind = MapBannerKind(snapshot.State);
                    if (_bannerForm == null || _bannerForm.IsDisposed)
                    {
                        _bannerForm = new FloatingCareBannerForm();
                        _bannerForm.SetSavedCustomPosition(_hasCustomBannerPos, _savedBannerX, _savedBannerY);
                        _bannerForm.DismissRequested += OnBannerDismissRequested;
                        _bannerForm.BannerPositionChanged += OnBannerPositionChanged;
                    }

                    _bannerForm.UpdateContent(kind, snapshot.PhaseRemaining, snapshot.SedentaryBreakMinutes);
                    _bannerForm.ShowNonActivating();
                }
                else
                {
                    CloseBannerSafely();
                }
            }
        }

        public void RefreshGeometry()
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                if (_overlayForm != null && !_overlayForm.IsDisposed)
                {
                    _overlayForm.ApplyVirtualScreenBoundsAndTopmost();
                }
            }
            catch
            {
            }

            try
            {
                if (_bannerForm != null && !_bannerForm.IsDisposed)
                {
                    _bannerForm.SetSavedCustomPosition(_hasCustomBannerPos, _savedBannerX, _savedBannerY);
                    _bannerForm.RepositionBottomCenter();
                }
            }
            catch
            {
            }
        }

        /// <summary>
        /// Immediately and idempotently releases the keyboard hook, sedentary break overlay,
        /// and floating banner (used for night-lock preemption, shutdown, and disposal).
        /// </summary>
        public void ForceReleaseAll()
        {
            ForceReleaseAll(false, true);
        }

        public void ForceReleaseAll(bool exitedNormally, bool preemptedByNightLock)
        {
            try
            {
                _keyboardHook.Uninstall();
            }
            catch
            {
            }

            CloseOverlaySafely(exitedNormally, preemptedByNightLock);
            CloseBannerSafely();
        }

        private static FloatingBannerKind MapBannerKind(SedentaryGuardState state)
        {
            switch (state)
            {
                case SedentaryGuardState.PreviewEyeCare:
                    return FloatingBannerKind.EyeCarePreview;
                case SedentaryGuardState.PreBreakWarning:
                    return FloatingBannerKind.PreBreakWarning;
                case SedentaryGuardState.EyeCareBanner:
                default:
                    return FloatingBannerKind.EyeCare;
            }
        }

        private static IntPtr CaptureNonOwnForegroundWindow()
        {
            try
            {
                IntPtr fg = NativeMethods.GetForegroundWindow();
                if (fg != IntPtr.Zero && !NativeMethods.IsShellOrDesktopWindow(fg))
                {
                    uint fgPid;
                    NativeMethods.GetWindowThreadProcessId(fg, out fgPid);
                    if (fgPid != 0 && fgPid != NativeMethods.GetCurrentProcessId())
                    {
                        return fg;
                    }
                }
            }
            catch
            {
            }
            return IntPtr.Zero;
        }

        private void OnBannerDismissRequested()
        {
            Action handler = BannerDismissRequested;
            if (handler != null)
            {
                handler();
            }
        }

        private void OnBannerPositionChanged(Point finalLocation)
        {
            _hasCustomBannerPos = true;
            _savedBannerX = finalLocation.X;
            _savedBannerY = finalLocation.Y;
            Action<Point> handler = BannerPositionChanged;
            if (handler != null)
            {
                handler(finalLocation);
            }
        }

        private void OnOverlayEmergencyUnlocked()
        {
            Action handler = EmergencyUnlockCompleted;
            if (handler != null)
            {
                handler();
            }
        }

        private void CloseBannerSafely()
        {
            if (_bannerForm == null)
            {
                return;
            }

            FloatingCareBannerForm form = _bannerForm;
            _bannerForm = null;

            try
            {
                form.DismissRequested -= OnBannerDismissRequested;
                form.BannerPositionChanged -= OnBannerPositionChanged;
                form.AllowCloseAndClose();
                form.Dispose();
            }
            catch
            {
            }
        }

        private void CloseOverlaySafely(bool exitedNormally, bool preemptedByNightLock)
        {
            if (_overlayForm == null)
            {
                return;
            }

            SedentaryBreakOverlayForm form = _overlayForm;
            _overlayForm = null;

            try
            {
                form.EmergencyUnlocked -= OnOverlayEmergencyUnlocked;
                form.AllowCloseAndClose();
                form.RestorePreviousWindowIfNeeded(exitedNormally, preemptedByNightLock);
                form.Dispose();
            }
            catch
            {
            }
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                _disposed = true;
                ForceReleaseAll();
                try
                {
                    _keyboardHook.Dispose();
                }
                catch
                {
                }
            }
        }
    }
}
