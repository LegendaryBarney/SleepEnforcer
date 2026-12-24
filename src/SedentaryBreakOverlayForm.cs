using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SleepEnforcer
{
    /// <summary>
    /// Full virtual-screen midnight overlay for workday sedentary breaks.
    /// Keeps the mouse cursor visible so the user can operate the 3-second continuous hold
    /// emergency unlock button. Background applications and audio remain completely untouched.
    /// </summary>
    public sealed class SedentaryBreakOverlayForm : Form
    {
        private readonly HoldToUnlockTracker _holdTracker = new HoldToUnlockTracker();
        private readonly System.Windows.Forms.Timer _holdAnimTimer;
        private readonly bool _isTestMode;

        private Rectangle _virtualBounds;
        private Rectangle _primaryBounds;
        private Rectangle _unlockButtonRect = Rectangle.Empty;
        private string _countdownText = "05:00";
        private bool _allowClose;
        private bool _isUnlockHovered;
        private IntPtr _previousForegroundHwnd = IntPtr.Zero;
        private IntPtr _minimizedFullscreenHwnd = IntPtr.Zero;
        private DateTime _lastReclaimAttemptUtc = DateTime.MinValue;

        public event Action EmergencyUnlocked;

        public bool IsTestMode
        {
            get { return _isTestMode; }
        }

        public Rectangle UnlockButtonRect
        {
            get { return _unlockButtonRect; }
        }

        public SedentaryBreakOverlayForm(bool isTestMode)
        {
            _isTestMode = isTestMode;

            FormBorderStyle = FormBorderStyle.None;
            BackColor = ThemeTokens.BgMidnight;
            ForeColor = ThemeTokens.TextPrimary;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            DoubleBuffered = true;
            KeyPreview = false;
            Cursor = Cursors.Default;

            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer,
                true);

            _holdAnimTimer = new System.Windows.Forms.Timer();
            _holdAnimTimer.Interval = 30;
            _holdAnimTimer.Tick += OnHoldAnimTimerTick;

            RefreshMonitorGeometry();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_TOPMOST;
                cp.ExStyle &= ~NativeMethods.WS_EX_APPWINDOW;
                return cp;
            }
        }

        public void CaptureInitialForegroundWindow(IntPtr hwnd)
        {
            if (_previousForegroundHwnd == IntPtr.Zero
                && hwnd != IntPtr.Zero
                && !NativeMethods.IsShellOrDesktopWindow(hwnd))
            {
                _previousForegroundHwnd = hwnd;
            }
        }

        public void RefreshMonitorGeometry()
        {
            _virtualBounds = NativeMethods.GetVirtualScreenBounds();
            _primaryBounds = NativeMethods.GetPrimaryMonitorBounds();
        }

        public void ApplyVirtualScreenBoundsAndTopmost()
        {
            EnsureTopmostForegroundOverFullscreen(DateTime.UtcNow, false);
        }

        public void EnsureTopmostForegroundOverFullscreen(DateTime nowUtc, bool isInitialOpen)
        {
            Rectangle prevVirtual = _virtualBounds;
            Rectangle prevPrimary = _primaryBounds;
            RefreshMonitorGeometry();

            if (IsHandleCreated && !IsDisposed)
            {
                IntPtr fgHwnd = IntPtr.Zero;
                uint fgPid = 0;
                uint ownPid = NativeMethods.GetCurrentProcessId();
                try
                {
                    fgHwnd = NativeMethods.GetForegroundWindow();
                    if (fgHwnd != IntPtr.Zero)
                    {
                        NativeMethods.GetWindowThreadProcessId(fgHwnd, out fgPid);
                    }
                }
                catch
                {
                    fgHwnd = IntPtr.Zero;
                    fgPid = 0;
                }

                if (isInitialOpen && _previousForegroundHwnd == IntPtr.Zero
                    && fgHwnd != IntPtr.Zero && fgPid != ownPid
                    && !NativeMethods.IsShellOrDesktopWindow(fgHwnd))
                {
                    _previousForegroundHwnd = fgHwnd;
                }

                bool isOwnForeground = (fgHwnd != IntPtr.Zero && fgPid == ownPid);
                bool shouldReclaim = isInitialOpen || OverlayTopmostPolicy.ShouldReclaimForeground(
                    Visible,
                    isOwnForeground,
                    fgHwnd,
                    nowUtc,
                    _lastReclaimAttemptUtc,
                    OverlayTopmostPolicy.DefaultReclaimCooldownMs);

                if (shouldReclaim)
                {
                    _lastReclaimAttemptUtc = nowUtc;
                    BringOverlayToTopmostForeground(fgHwnd, ownPid);
                }
                else if (prevVirtual != _virtualBounds || prevPrimary != _primaryBounds)
                {
                    NativeMethods.SetWindowPos(
                        Handle,
                        NativeMethods.HWND_TOPMOST,
                        _virtualBounds.X,
                        _virtualBounds.Y,
                        _virtualBounds.Width,
                        _virtualBounds.Height,
                        NativeMethods.SWP_SHOWWINDOW |
                        NativeMethods.SWP_NOACTIVATE |
                        NativeMethods.SWP_NOSENDCHANGING);
                }
            }
            else
            {
                Bounds = _virtualBounds;
            }

            if (prevVirtual != _virtualBounds || prevPrimary != _primaryBounds)
            {
                Invalidate();
            }
        }

        private void BringOverlayToTopmostForeground(IntPtr fgHwnd, uint ownPid)
        {
            NativeMethods.SetWindowPos(
                Handle,
                NativeMethods.HWND_TOPMOST,
                _virtualBounds.X,
                _virtualBounds.Y,
                _virtualBounds.Width,
                _virtualBounds.Height,
                NativeMethods.SWP_SHOWWINDOW | NativeMethods.SWP_NOSENDCHANGING);

            if (NativeMethods.IsIconic(Handle))
            {
                NativeMethods.ShowWindow(Handle, NativeMethods.SW_RESTORE);
            }
            else
            {
                NativeMethods.ShowWindow(Handle, NativeMethods.SW_SHOW);
            }

            uint currentThreadId = NativeMethods.GetCurrentThreadId();
            uint fgThreadId = 0;
            if (fgHwnd != IntPtr.Zero)
            {
                uint unusedPid;
                fgThreadId = NativeMethods.GetWindowThreadProcessId(fgHwnd, out unusedPid);
            }

            bool attached = false;
            if (fgThreadId != 0 && fgThreadId != currentThreadId)
            {
                try
                {
                    attached = NativeMethods.AttachThreadInput(fgThreadId, currentThreadId, true);
                }
                catch
                {
                    attached = false;
                }
            }

            try
            {
                NativeMethods.BringWindowToTop(Handle);
                NativeMethods.SetForegroundWindow(Handle);
                Activate();
            }
            finally
            {
                if (attached)
                {
                    try
                    {
                        NativeMethods.AttachThreadInput(fgThreadId, currentThreadId, false);
                    }
                    catch
                    {
                    }
                }
            }

            // Exclusive D3D/Vulkan fallback: if another process's fullscreen window still owns foreground,
            // gently minimize ONLY that fullscreen window (never terminating or touching volume).
            try
            {
                IntPtr afterFg = NativeMethods.GetForegroundWindow();
                if (afterFg != IntPtr.Zero && afterFg != Handle && !NativeMethods.IsShellOrDesktopWindow(afterFg))
                {
                    uint afterPid;
                    NativeMethods.GetWindowThreadProcessId(afterFg, out afterPid);
                    if (afterPid != 0 && afterPid != ownPid && ActiveInputDetector.IsFullscreenOtherProcessWindow(afterFg))
                    {
                        NativeMethods.ShowWindow(afterFg, NativeMethods.SW_MINIMIZE);
                        _minimizedFullscreenHwnd = afterFg;
                        if (_previousForegroundHwnd == IntPtr.Zero)
                        {
                            _previousForegroundHwnd = afterFg;
                        }

                        NativeMethods.SetWindowPos(
                            Handle,
                            NativeMethods.HWND_TOPMOST,
                            _virtualBounds.X,
                            _virtualBounds.Y,
                            _virtualBounds.Width,
                            _virtualBounds.Height,
                            NativeMethods.SWP_SHOWWINDOW | NativeMethods.SWP_NOSENDCHANGING);
                        NativeMethods.BringWindowToTop(Handle);
                        NativeMethods.SetForegroundWindow(Handle);
                        Activate();
                    }
                }
            }
            catch
            {
            }
        }

        public void RestorePreviousWindowIfNeeded(bool exitedNormally, bool preemptedByNightLock)
        {
            IntPtr targetHwnd = (_minimizedFullscreenHwnd != IntPtr.Zero)
                ? _minimizedFullscreenHwnd
                : _previousForegroundHwnd;
            _minimizedFullscreenHwnd = IntPtr.Zero;
            _previousForegroundHwnd = IntPtr.Zero;

            bool isValid = false;
            try
            {
                isValid = targetHwnd != IntPtr.Zero
                    && NativeMethods.IsWindow(targetHwnd)
                    && !NativeMethods.IsShellOrDesktopWindow(targetHwnd);
            }
            catch
            {
                isValid = false;
            }

            if (!OverlayTopmostPolicy.ShouldRestorePreviousWindow(exitedNormally, preemptedByNightLock, targetHwnd, isValid))
            {
                return;
            }

            try
            {
                if (NativeMethods.IsIconic(targetHwnd))
                {
                    NativeMethods.ShowWindow(targetHwnd, NativeMethods.SW_RESTORE);
                }
                NativeMethods.SetForegroundWindow(targetHwnd);
            }
            catch
            {
            }
        }

        public void UpdateCountdown(TimeSpan remaining)
        {
            string formatted = SchedulePolicy.FormatCountdown(remaining);
            if (!string.Equals(_countdownText, formatted, StringComparison.Ordinal))
            {
                _countdownText = formatted;
                Invalidate();
            }
        }

        public void AllowCloseAndClose()
        {
            CancelHoldAndStopTimer();
            _allowClose = true;
            if (!IsDisposed)
            {
                Close();
            }
        }

        private void CancelHoldAndStopTimer()
        {
            if (_holdAnimTimer != null && _holdAnimTimer.Enabled)
            {
                _holdAnimTimer.Stop();
            }

            bool neededRedraw = _holdTracker.IsHolding || _holdTracker.Progress > 0.0;
            if (!_holdTracker.IsUnlocked)
            {
                _holdTracker.CancelHold();
            }

            if (Capture)
            {
                Capture = false;
            }

            if (neededRedraw && !IsDisposed)
            {
                Invalidate();
            }
        }

        private void OnHoldAnimTimerTick(object sender, EventArgs e)
        {
            if (IsDisposed || !_holdTracker.IsHolding)
            {
                _holdAnimTimer.Stop();
                return;
            }

            bool unlocked = _holdTracker.Update(DateTime.UtcNow);
            Invalidate();

            if (unlocked)
            {
                _holdAnimTimer.Stop();
                if (Capture)
                {
                    Capture = false;
                }

                Action handler = EmergencyUnlocked;
                if (handler != null)
                {
                    handler();
                }
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            EnsureTopmostForegroundOverFullscreen(DateTime.UtcNow, true);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_allowClose && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                return;
            }
            CancelHoldAndStopTimer();
            base.OnFormClosing(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && _unlockButtonRect.Contains(e.Location) && !_holdTracker.IsUnlocked)
            {
                _holdTracker.BeginHold(DateTime.UtcNow);
                Capture = true;
                _holdAnimTimer.Start();
                Invalidate();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool inside = _unlockButtonRect.Contains(e.Location);

            if (_holdTracker.IsHolding)
            {
                if (!inside)
                {
                    CancelHoldAndStopTimer();
                }
                return;
            }

            if (inside != _isUnlockHovered)
            {
                _isUnlockHovered = inside;
                Cursor = inside ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_holdTracker.IsHolding && !_holdTracker.IsUnlocked)
            {
                CancelHoldAndStopTimer();
            }
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture && _holdTracker.IsHolding && !_holdTracker.IsUnlocked)
            {
                CancelHoldAndStopTimer();
            }
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (_holdTracker.IsHolding && !_holdTracker.IsUnlocked)
            {
                CancelHoldAndStopTimer();
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_GETMINMAXINFO)
            {
                NativeMethods.MINMAXINFO mmi =
                    (NativeMethods.MINMAXINFO)Marshal.PtrToStructure(
                        m.LParam,
                        typeof(NativeMethods.MINMAXINFO));

                int maxW = Math.Max(_virtualBounds.Width + 256, 16384);
                int maxH = Math.Max(_virtualBounds.Height + 256, 16384);

                mmi.ptMaxSize.X = maxW;
                mmi.ptMaxSize.Y = maxH;
                mmi.ptMaxTrackSize.X = maxW;
                mmi.ptMaxTrackSize.Y = maxH;

                Marshal.StructureToPtr(mmi, m.LParam, true);
                m.Result = IntPtr.Zero;
                return;
            }

            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            RenderOverlay(e.Graphics, _primaryBounds, _virtualBounds);
        }

        internal void RenderOverlay(Graphics g, Rectangle primaryBounds, Rectangle virtualBounds)
        {
            g.Clear(ThemeTokens.BgMidnight);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Rectangle primaryRect = DisplayLayoutHelper.ComputePrimaryRectInOverlay(primaryBounds, virtualBounds);
            if (primaryRect.Width <= 0 || primaryRect.Height <= 0)
            {
                return;
            }

            float scale = ThemeTokens.Clamp(primaryRect.Height / 1080f, 0.65f, 1.5f);

            int centerX = primaryRect.Left + (primaryRect.Width / 2);
            int centerY = primaryRect.Top + (primaryRect.Height / 2);
            int contentWidth = Math.Min((int)Math.Round(1160f * scale), primaryRect.Width - (int)Math.Round(80f * scale));
            if (contentWidth < 520) contentWidth = Math.Max(300, primaryRect.Width - 24);
            int contentLeft = centerX - (contentWidth / 2);

            float badgePx = ThemeTokens.ToPixelSize(12.5f, scale);
            float titlePx = ThemeTokens.ToPixelSize(32f, scale);
            float countdownPx = ThemeTokens.ToPixelSize(52f, scale);
            float captionPx = ThemeTokens.ToPixelSize(13f, scale);
            float numBadgePx = ThemeTokens.ToPixelSize(12f, scale);
            float cardTitlePx = ThemeTokens.ToPixelSize(16f, scale);
            float cardBodyPx = ThemeTokens.ToPixelSize(12.2f, scale);
            float subPx = ThemeTokens.ToPixelSize(12.5f, scale);
            float btnPx = ThemeTokens.ToPixelSize(13f, scale);

            string pillText = _isTestMode
                ? "15 秒久坐霸屏測試 · 背景程式與音量不受影響"
                : "久坐大休息 · 人休息，機器不停工";
            PillTone pillTone = _isTestMode ? PillTone.Warn : PillTone.Info;
            Color pillBg;
            Color pillBorder;
            Color pillTextColor;
            Color pillDotColor;
            ThemeTokens.GetPillColors(pillTone, out pillBg, out pillBorder, out pillTextColor, out pillDotColor);

            using (Font badgeFont = new Font(ThemeTokens.UiFontFamily, badgePx, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font titleFont = new Font(ThemeTokens.UiFontFamily, titlePx, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font countdownFont = new Font(ThemeTokens.MonoFontFamily, countdownPx, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font captionFont = new Font(ThemeTokens.UiFontFamily, captionPx, FontStyle.Regular, GraphicsUnit.Pixel))
            using (Font numBadgeFont = new Font(ThemeTokens.MonoFontFamily, numBadgePx, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font cardTitleFont = new Font(ThemeTokens.UiFontFamily, cardTitlePx, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font cardBodyFont = new Font(ThemeTokens.UiFontFamily, cardBodyPx, FontStyle.Regular, GraphicsUnit.Pixel))
            using (Font subFont = new Font(ThemeTokens.UiFontFamily, subPx, FontStyle.Regular, GraphicsUnit.Pixel))
            using (Font btnFont = new Font(ThemeTokens.UiFontFamily, btnPx, FontStyle.Bold, GraphicsUnit.Pixel))
            using (SolidBrush titleBrush = new SolidBrush(ThemeTokens.TextPrimary))
            using (SolidBrush countdownBrush = new SolidBrush(ThemeTokens.IceBlueLight))
            using (SolidBrush numBrush = new SolidBrush(ThemeTokens.IceBlueLight))
            using (SolidBrush cardBodyBrush = new SolidBrush(ThemeTokens.TextSecondary))
            using (SolidBrush mutedBrush = new SolidBrush(ThemeTokens.TextSecondary))
            using (StringFormat centerFormat = new StringFormat())
            using (StringFormat leftFormat = new StringFormat())
            {
                centerFormat.Alignment = StringAlignment.Center;
                centerFormat.LineAlignment = StringAlignment.Center;
                centerFormat.Trimming = StringTrimming.EllipsisCharacter;

                leftFormat.Alignment = StringAlignment.Near;
                leftFormat.LineAlignment = StringAlignment.Center;
                leftFormat.Trimming = StringTrimming.EllipsisCharacter;

                // Vertical block centered cleanly across all aspect ratios
                int blockTop = centerY - (int)Math.Round(305f * scale);
                int minTop = primaryRect.Top + Math.Max(16, (int)Math.Round(24f * scale));
                if (blockTop < minTop)
                {
                    blockTop = minTop;
                }

                // 1. Top semantic status pill
                int pillMinH = Math.Max(26, (int)Math.Round(34f * scale));
                Size pillSize = ThemeTokens.MeasurePillSize(
                    g,
                    pillText,
                    badgeFont,
                    true,
                    Math.Max(6, (int)Math.Round(8f * scale)),
                    Math.Max(10, (int)Math.Round(15f * scale)),
                    pillMinH);
                int pillW = Math.Min(contentWidth, pillSize.Width);
                Rectangle pillRect = new Rectangle(centerX - (pillW / 2), blockTop, pillW, pillSize.Height);
                ThemeTokens.DrawPill(
                    g,
                    pillRect,
                    pillBg,
                    pillBorder,
                    pillTextColor,
                    pillText,
                    badgeFont,
                    true,
                    pillDotColor,
                    true);

                // 2. Headline
                RectangleF titleRect = new RectangleF(
                    contentLeft,
                    pillRect.Bottom + (int)Math.Round(20f * scale),
                    contentWidth,
                    (int)Math.Round(62f * scale));
                g.DrawString("起來動一動，讓眼睛與身體休息一下", titleFont, titleBrush, titleRect, centerFormat);

                // 3. Large monospace ice-blue countdown
                RectangleF countdownRect = new RectangleF(
                    contentLeft,
                    titleRect.Bottom + (int)Math.Round(10f * scale),
                    contentWidth,
                    (int)Math.Round(82f * scale));
                g.DrawString(_countdownText, countdownFont, countdownBrush, countdownRect, centerFormat);

                RectangleF captionRect = new RectangleF(
                    contentLeft,
                    countdownRect.Bottom + (int)Math.Round(2f * scale),
                    contentWidth,
                    (int)Math.Round(28f * scale));
                g.DrawString("倒數結束後回來繼續做事", captionFont, cardBodyBrush, captionRect, centerFormat);

                // 4. Four health guidance action cards (ig-card-3 numbered pill badge style)
                string[] cardNums = new string[] { "01", "02", "03", "04" };
                string[] cardTitles = new string[]
                {
                    "望向遠方",
                    "起身走動",
                    "喝一杯水",
                    "伸展肩頸"
                };
                string[] cardBodies = new string[]
                {
                    "看 6 公尺外目標並多眨眼",
                    "離開椅子活絡下肢循環",
                    "補充水分緩解身體疲勞",
                    "慢轉肩頸放鬆腰背肌群"
                };

                int cardGap = Math.Max(10, (int)Math.Round(18f * scale));
                int cardWidth = (contentWidth - (cardGap * 3)) / 4;
                int cardHeight = Math.Max(102, (int)Math.Round(126f * scale));
                int cardTop = (int)Math.Round(captionRect.Bottom + 28f * scale);
                int cardRadius = Math.Max(8, (int)Math.Round(14f * scale));
                int pad = Math.Max(10, (int)Math.Round(16f * scale));
                int numW = Math.Max(34, (int)Math.Round(42f * scale));
                int numH = Math.Max(26, (int)Math.Round(30f * scale));
                int numRadius = Math.Max(6, (int)Math.Round(8f * scale));

                for (int i = 0; i < 4; i++)
                {
                    Rectangle cardRect = new Rectangle(
                        contentLeft + i * (cardWidth + cardGap),
                        cardTop,
                        cardWidth,
                        cardHeight);

                    ThemeTokens.FillAndStrokeRoundedRect(
                        g,
                        cardRect,
                        cardRadius,
                        ThemeTokens.CardSurface,
                        ThemeTokens.CardBorder,
                        1f);

                    Rectangle numRect = new Rectangle(
                        cardRect.Left + pad,
                        cardRect.Top + pad + 2,
                        numW,
                        numH);
                    ThemeTokens.FillAndStrokeRoundedRect(
                        g,
                        numRect,
                        numRadius,
                        ThemeTokens.PillInfoBg,
                        ThemeTokens.PillInfoBorder,
                        1f);
                    g.DrawString(cardNums[i], numBadgeFont, numBrush, numRect, centerFormat);

                    RectangleF cTitleRect = new RectangleF(
                        numRect.Right + Math.Max(8, (int)Math.Round(10f * scale)),
                        cardRect.Top + pad,
                        Math.Max(30, cardRect.Right - numRect.Right - pad - 6),
                        numH + 4);
                    g.DrawString(cardTitles[i], cardTitleFont, titleBrush, cTitleRect, leftFormat);

                    RectangleF cBodyRect = new RectangleF(
                        cardRect.Left + pad,
                        numRect.Bottom + Math.Max(10, (int)Math.Round(14f * scale)),
                        Math.Max(40, cardRect.Width - pad * 2),
                        Math.Max(30, cardRect.Bottom - numRect.Bottom - pad - 8));
                    using (StringFormat bodyFormat = new StringFormat())
                    {
                        bodyFormat.Alignment = StringAlignment.Near;
                        bodyFormat.LineAlignment = StringAlignment.Near;
                        bodyFormat.Trimming = StringTrimming.EllipsisCharacter;
                        g.DrawString(cardBodies[i], cardBodyFont, cardBodyBrush, cBodyRect, bodyFormat);
                    }
                }

                // 5. Reassuring callout strip
                int stripW = Math.Min(contentWidth, (int)Math.Round(760f * scale));
                int stripH = Math.Max(34, (int)Math.Round(44f * scale));
                int stripTop = cardTop + cardHeight + (int)Math.Round(28f * scale);
                Rectangle stripRect = new Rectangle(centerX - (stripW / 2), stripTop, stripW, stripH);
                ThemeTokens.DrawLeftStripeCard(
                    g,
                    stripRect,
                    Math.Max(8, (int)Math.Round(10f * scale)),
                    ThemeTokens.CalloutBg,
                    ThemeTokens.CalloutBorder,
                    ThemeTokens.CalloutStripe,
                    Math.Max(3, (int)Math.Round(4f * scale)));
                g.DrawString(
                    "背景運行中的程式與音訊皆不受影響 — 人休息，機器繼續為您工作",
                    subFont,
                    cardBodyBrush,
                    new RectangleF(stripRect.Left + 14, stripRect.Top, stripRect.Width - 22, stripRect.Height),
                    centerFormat);

                // 6. Bottom 3-second continuous hold emergency unlock button
                int btnWidth = Math.Min(contentWidth, (int)Math.Round(360f * scale));
                int btnHeight = Math.Max(42, (int)Math.Round(52f * scale));
                int btnTop = stripRect.Bottom + (int)Math.Round(32f * scale);
                int maxBtnTop = primaryRect.Bottom - btnHeight - Math.Max(20, (int)Math.Round(32f * scale));
                if (btnTop > maxBtnTop)
                {
                    btnTop = maxBtnTop;
                }

                _unlockButtonRect = new Rectangle(
                    centerX - (btnWidth / 2),
                    btnTop,
                    btnWidth,
                    btnHeight);

                int btnRadius = Math.Max(8, (int)Math.Round(12f * scale));
                bool activeHold = _holdTracker.IsHolding || _holdTracker.Progress > 0.0;
                Color btnBg = activeHold
                    ? ThemeTokens.CardElevated
                    : (_isUnlockHovered ? ThemeTokens.SecondaryBtnHover : ThemeTokens.CardElevated);
                Color btnBorder = activeHold ? ThemeTokens.UnlockProgressBorder : ThemeTokens.CardBorderAccent;

                using (GraphicsPath btnPath = ThemeTokens.CreateRoundedRectPath(
                    new Rectangle(_unlockButtonRect.X, _unlockButtonRect.Y, _unlockButtonRect.Width - 1, _unlockButtonRect.Height - 1),
                    btnRadius))
                using (SolidBrush btnBgBrush = new SolidBrush(btnBg))
                using (SolidBrush fillBrush = new SolidBrush(ThemeTokens.UnlockProgressFill))
                using (Pen btnBorderPen = new Pen(btnBorder, activeHold ? 2.0f : 1.2f))
                {
                    g.FillPath(btnBgBrush, btnPath);

                    if (_holdTracker.Progress > 0.0)
                    {
                        int fillWidth = (int)Math.Round(_unlockButtonRect.Width * _holdTracker.Progress);
                        if (fillWidth > 0)
                        {
                            GraphicsState prevState = g.Save();
                            g.SetClip(btnPath, CombineMode.Intersect);
                            g.FillRectangle(
                                fillBrush,
                                _unlockButtonRect.Left,
                                _unlockButtonRect.Top,
                                fillWidth,
                                _unlockButtonRect.Height);
                            g.Restore(prevState);
                        }
                    }

                    g.DrawPath(btnBorderPen, btnPath);
                }

                string btnText;
                if (_holdTracker.IsHolding)
                {
                    btnText = string.Format("持續按住緊急解鎖... 剩 {0:F1} 秒", _holdTracker.RemainingSeconds);
                }
                else if (_holdTracker.IsUnlocked)
                {
                    btnText = "已解鎖，正在返回桌面...";
                }
                else
                {
                    btnText = "緊急解鎖（長按 3 秒）";
                }

                g.DrawString(btnText, btnFont, activeHold ? titleBrush : mutedBrush, _unlockButtonRect, centerFormat);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_holdAnimTimer != null)
                {
                    _holdAnimTimer.Stop();
                    _holdAnimTimer.Tick -= OnHoldAnimTimerTick;
                    _holdAnimTimer.Dispose();
                }
            }
            base.Dispose(disposing);
        }
    }
}
