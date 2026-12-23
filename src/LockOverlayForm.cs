using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace SleepEnforcer
{
    /// <summary>
    /// Full virtual-screen OLED black topmost overlay window with WS_EX_TOOLWINDOW
    /// so it spans all connected monitors (including negative coordinate offsets)
    /// and remains pinned across all Windows virtual desktops (defeating Win+Tab).
    /// Renders the midnight preview card style aligned with ig-card-1.png using
    /// GraphicsUnit.Pixel typography for crisp high-DPI scaling.
    /// </summary>
    public sealed class LockOverlayForm : Form
    {
        private static readonly Regex StartTimePattern = new Regex(@"\b([01]\d|2[0-3]):([0-5]\d)\b", RegexOptions.Compiled);

        private Rectangle _virtualBounds;
        private Rectangle _primaryBounds;
        private string _headlineText = "該去睡覺了";
        private string _subtitleText = "時間到自動解鎖 · Windows 電腦版";
        private string _startTimeLabel = "";
        private string _countdownText = "01:00:00";
        private bool _isTestMode;
        private bool _allowClose;
        private IntPtr _blankCursorIconHandle = IntPtr.Zero;
        private Cursor _blankCursor;

        public LockOverlayForm(string headlineText, string subtitleText, bool isTestMode)
        {
            _headlineText = string.IsNullOrWhiteSpace(headlineText) ? "該去睡覺了" : headlineText.Trim();
            _subtitleText = string.IsNullOrWhiteSpace(subtitleText)
                ? "時間到自動解鎖 · Windows 電腦版"
                : subtitleText.Trim();
            _isTestMode = isTestMode;
            _startTimeLabel = ExtractStartTimeLabel(_subtitleText);

            FormBorderStyle = FormBorderStyle.None;
            BackColor = ThemeTokens.BgLockPure;
            ForeColor = ThemeTokens.TextPrimary;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            DoubleBuffered = true;
            KeyPreview = false;

            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer,
                true);

            InitializeBlankCursor();
            RefreshMonitorGeometry();
        }

        private static string ExtractStartTimeLabel(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return "";
            }
            Match match = StartTimePattern.Match(text);
            return match.Success ? match.Value : "";
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                // WS_EX_TOOLWINDOW makes the overlay appear on ALL Windows 10/11 virtual desktops
                // and removes it from Alt+Tab / taskbar task lists.
                cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_TOPMOST;
                cp.ExStyle &= ~NativeMethods.WS_EX_APPWINDOW;
                return cp;
            }
        }

        private void InitializeBlankCursor()
        {
            try
            {
                using (Bitmap bmp = new Bitmap(1, 1))
                {
                    bmp.SetPixel(0, 0, Color.Transparent);
                    _blankCursorIconHandle = bmp.GetHicon();
                    _blankCursor = new Cursor(_blankCursorIconHandle);
                    Cursor = _blankCursor;
                }
            }
            catch
            {
                // Fallback safely if GDI handle creation fails
            }
        }

        public void RefreshMonitorGeometry()
        {
            _virtualBounds = NativeMethods.GetVirtualScreenBounds();
            _primaryBounds = NativeMethods.GetPrimaryMonitorBounds();
        }

        public void ApplyVirtualScreenBoundsAndTopmost()
        {
            Rectangle prevVirtual = _virtualBounds;
            Rectangle prevPrimary = _primaryBounds;
            RefreshMonitorGeometry();

            if (IsHandleCreated)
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
            else
            {
                Bounds = _virtualBounds;
            }

            if (prevVirtual != _virtualBounds || prevPrimary != _primaryBounds)
            {
                Invalidate();
            }
        }

        public void UpdateCountdown(TimeSpan remaining)
        {
            string formatted = SchedulePolicy.FormatCountdownHms(remaining);
            if (!string.Equals(_countdownText, formatted, StringComparison.Ordinal))
            {
                _countdownText = formatted;
                Invalidate();
            }
        }

        public void AllowCloseAndClose()
        {
            _allowClose = true;
            if (!IsDisposed)
            {
                Close();
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ApplyVirtualScreenBoundsAndTopmost();
            Activate();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_allowClose && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_GETMINMAXINFO)
            {
                // Prevent Windows from clamping the overlay size on ultra-wide / multi-monitor setups.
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
            g.Clear(ThemeTokens.BgLockPure);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Rectangle primaryRect = DisplayLayoutHelper.ComputePrimaryRectInOverlay(primaryBounds, virtualBounds);
            if (primaryRect.Width <= 0 || primaryRect.Height <= 0)
            {
                return;
            }

            float scale = ThemeTokens.Clamp(primaryRect.Height / 1080f, 0.65f, 1.5f);

            int maxCardW = Math.Max(260, primaryRect.Width - (int)Math.Round(80f * scale));
            int maxCardH = Math.Max(220, primaryRect.Height - (int)Math.Round(100f * scale));
            int cardW = Math.Min((int)Math.Round(760f * scale), maxCardW);
            int cardH = Math.Min((int)Math.Round(460f * scale), maxCardH);
            int cardX = primaryRect.Left + (primaryRect.Width - cardW) / 2;
            int cardY = primaryRect.Top + (primaryRect.Height - cardH) / 2;
            int cardRadius = Math.Max(10, (int)Math.Round(20f * scale));
            Rectangle cardRect = new Rectangle(cardX, cardY, cardW, cardH);

            ThemeTokens.FillAndStrokeRoundedRect(
                g,
                cardRect,
                cardRadius,
                ThemeTokens.BgLockCard,
                ThemeTokens.Divider,
                1f);

            int innerPadX = Math.Max(20, (int)Math.Round(36f * scale));
            int innerWidth = Math.Max(180, cardW - innerPadX * 2);
            int centerX = cardRect.Left + (cardW / 2);

            float badgePx = ThemeTokens.ToPixelSize(13f, scale);
            float headlinePx = ThemeTokens.ToPixelSize(42f, scale);
            float timerPx = ThemeTokens.ToPixelSize(64f, scale);
            float subtitlePx = ThemeTokens.ToPixelSize(14f, scale);

            string pillText;
            PillTone pillTone;
            if (_isTestMode)
            {
                pillTone = PillTone.Warn;
                pillText = "測試模式 · 倒數結束自動還原";
            }
            else
            {
                pillTone = PillTone.Lock;
                pillText = string.IsNullOrEmpty(_startTimeLabel)
                    ? "霸屏鎖定中"
                    : _startTimeLabel + " 霸屏鎖定中";
            }

            Color pillBg;
            Color pillBorder;
            Color pillTextColor;
            Color pillDotColor;
            ThemeTokens.GetPillColors(pillTone, out pillBg, out pillBorder, out pillTextColor, out pillDotColor);

            using (Font badgeFont = new Font(ThemeTokens.UiFontFamily, badgePx, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font subtitleFont = new Font(ThemeTokens.UiFontFamily, subtitlePx, FontStyle.Regular, GraphicsUnit.Pixel))
            using (SolidBrush headlineBrush = new SolidBrush(ThemeTokens.TextPrimary))
            using (SolidBrush timerBrush = new SolidBrush(ThemeTokens.IceBlueLight))
            using (SolidBrush subtitleBrush = new SolidBrush(ThemeTokens.TextMuted))
            using (StringFormat centerFormat = new StringFormat())
            {
                centerFormat.Alignment = StringAlignment.Center;
                centerFormat.LineAlignment = StringAlignment.Center;
                centerFormat.Trimming = StringTrimming.EllipsisCharacter;

                // 1. Top semantic status pill inside card
                int pillMinH = Math.Max(26, (int)Math.Round(34f * scale));
                int pillPadX = Math.Max(10, (int)Math.Round(15f * scale));
                int dotSize = Math.Max(6, (int)Math.Round(9f * scale));
                Size pillSize = ThemeTokens.MeasurePillSize(g, pillText, badgeFont, true, dotSize, pillPadX, pillMinH);
                int pillW = Math.Min(innerWidth, pillSize.Width);
                int pillY = cardRect.Top + (int)Math.Round(38f * scale);
                Rectangle pillRect = new Rectangle(centerX - (pillW / 2), pillY, pillW, pillSize.Height);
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

                // 2. Pure white headline (auto-fit down if user chose a long custom message)
                float fittedHeadlinePx = FitFontSizeToWidth(
                    g,
                    _headlineText,
                    ThemeTokens.UiFontFamily,
                    FontStyle.Bold,
                    headlinePx,
                    Math.Max(14f, ThemeTokens.ToPixelSize(22f, scale)),
                    innerWidth);
                int headlineTop = pillRect.Bottom + (int)Math.Round(34f * scale);
                int headlineH = (int)Math.Round(Math.Max(fittedHeadlinePx * 1.45f, 76f * scale));
                if (headlineTop + headlineH > cardRect.Bottom - (int)Math.Round(175f * scale))
                {
                    headlineH = Math.Max(42, (int)Math.Round(fittedHeadlinePx * 1.3f));
                }
                RectangleF headlineRect = new RectangleF(cardRect.Left + innerPadX, headlineTop, innerWidth, headlineH);
                using (Font headlineFont = new Font(ThemeTokens.UiFontFamily, fittedHeadlinePx, FontStyle.Bold, GraphicsUnit.Pixel))
                {
                    g.DrawString(_headlineText, headlineFont, headlineBrush, headlineRect, centerFormat);
                }

                // 3. Large monospace ice-blue HH:MM:SS countdown
                float fittedTimerPx = FitFontSizeToWidth(
                    g,
                    _countdownText,
                    ThemeTokens.MonoFontFamily,
                    FontStyle.Bold,
                    timerPx,
                    Math.Max(18f, ThemeTokens.ToPixelSize(28f, scale)),
                    innerWidth);
                int timerTop = headlineTop + headlineH + (int)Math.Round(18f * scale);
                int timerH = (int)Math.Round(Math.Max(fittedTimerPx * 1.28f, 102f * scale));
                RectangleF timerRect = new RectangleF(cardRect.Left + innerPadX, timerTop, innerWidth, timerH);
                using (Font timerFont = new Font(ThemeTokens.MonoFontFamily, fittedTimerPx, FontStyle.Bold, GraphicsUnit.Pixel))
                {
                    g.DrawString(_countdownText, timerFont, timerBrush, timerRect, centerFormat);
                }

                // 4. Restrained muted subtitle near bottom of card
                int subH = Math.Max(28, (int)Math.Round(46f * scale));
                int subTop = Math.Max(timerTop + timerH + (int)Math.Round(16f * scale), cardRect.Bottom - subH - (int)Math.Round(28f * scale));
                if (subTop + subH > cardRect.Bottom - 10)
                {
                    subTop = Math.Max(timerTop + timerH + 4, cardRect.Bottom - subH - 10);
                }
                RectangleF subRect = new RectangleF(cardRect.Left + innerPadX, subTop, innerWidth, subH);
                string footerCaption = _isTestMode
                    ? "測試鎖定進行中 · 倒數歸零後自動恢復滑鼠與鍵盤"
                    : _subtitleText;
                g.DrawString(footerCaption, subtitleFont, subtitleBrush, subRect, centerFormat);
            }
        }

        private static float FitFontSizeToWidth(
            Graphics g,
            string text,
            string familyName,
            FontStyle style,
            float preferredPx,
            float minPx,
            int maxWidth)
        {
            float candidate = preferredPx;
            while (candidate > minPx)
            {
                using (Font f = new Font(familyName, candidate, style, GraphicsUnit.Pixel))
                {
                    SizeF size = g.MeasureString(text ?? "", f);
                    if (size.Width <= maxWidth)
                    {
                        return candidate;
                    }
                }
                candidate -= 2f;
            }
            return minPx;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_blankCursor != null)
                {
                    _blankCursor.Dispose();
                    _blankCursor = null;
                }
                if (_blankCursorIconHandle != IntPtr.Zero)
                {
                    NativeMethods.DestroyIcon(_blankCursorIconHandle);
                    _blankCursorIconHandle = IntPtr.Zero;
                }
            }
            base.Dispose(disposing);
        }
    }
}
