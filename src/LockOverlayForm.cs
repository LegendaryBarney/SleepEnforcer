using System;
using System.Drawing;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SleepEnforcer
{
    /// <summary>
    /// Full virtual-screen black topmost overlay window with WS_EX_TOOLWINDOW
    /// so it spans all connected monitors (including negative coordinate offsets)
    /// and remains pinned across all Windows virtual desktops (defeating Win+Tab).
    /// Renders high-contrast reminder text and live countdown centered on the primary monitor.
    /// </summary>
    public sealed class LockOverlayForm : Form
    {
        private Rectangle _virtualBounds;
        private Rectangle _primaryBounds;
        private string _headlineText = "該去睡覺了";
        private string _subtitleText = "強制睡眠守護中  時間結束後將自動完整恢復系統控制權";
        private string _countdownText = "60:00";
        private bool _isTestMode;
        private bool _allowClose;
        private IntPtr _blankCursorIconHandle = IntPtr.Zero;
        private Cursor _blankCursor;

        public LockOverlayForm(string headlineText, string subtitleText, bool isTestMode)
        {
            _headlineText = string.IsNullOrWhiteSpace(headlineText) ? "該去睡覺了" : headlineText;
            _subtitleText = subtitleText ?? "";
            _isTestMode = isTestMode;

            FormBorderStyle = FormBorderStyle.None;
            BackColor = Color.Black;
            ForeColor = Color.White;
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
            string formatted = SchedulePolicy.FormatCountdown(remaining);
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
            Graphics g = e.Graphics;
            g.Clear(Color.Black);
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Rectangle primaryRect = DisplayLayoutHelper.ComputePrimaryRectInOverlay(_primaryBounds, _virtualBounds);
            float scale = Math.Max(0.65f, Math.Min(1.5f, primaryRect.Height / 1080f));

            float badgeFontSize = 16f * scale;
            float titleFontSize = 60f * scale;
            float timerFontSize = 84f * scale;
            float subtitleFontSize = 18f * scale;

            using (Font badgeFont = new Font("Microsoft JhengHei UI", badgeFontSize, FontStyle.Bold, GraphicsUnit.Point))
            using (Font titleFont = new Font("Microsoft JhengHei UI", titleFontSize, FontStyle.Bold, GraphicsUnit.Point))
            using (Font timerFont = new Font("Consolas", timerFontSize, FontStyle.Bold, GraphicsUnit.Point))
            using (Font subtitleFont = new Font("Microsoft JhengHei UI", subtitleFontSize, FontStyle.Regular, GraphicsUnit.Point))
            using (SolidBrush badgeBrush = new SolidBrush(Color.FromArgb(255, 196, 80)))
            using (SolidBrush titleBrush = new SolidBrush(Color.White))
            using (SolidBrush timerBrush = new SolidBrush(Color.FromArgb(255, 240, 200)))
            using (SolidBrush subtitleBrush = new SolidBrush(Color.FromArgb(165, 165, 165)))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;

                int centerY = primaryRect.Top + (primaryRect.Height / 2);
                int blockWidth = primaryRect.Width;

                if (_isTestMode)
                {
                    RectangleF badgeRect = new RectangleF(
                        primaryRect.Left,
                        centerY - (int)(250 * scale),
                        blockWidth,
                        (int)(45 * scale));
                    g.DrawString("【測試模式】驗證霸屏與輸入鎖定中 — 倒數結束將自動歸還所有控制權", badgeFont, badgeBrush, badgeRect, sf);
                }

                RectangleF titleRect = new RectangleF(
                    primaryRect.Left,
                    centerY - (int)(175 * scale),
                    blockWidth,
                    (int)(120 * scale));

                RectangleF timerRect = new RectangleF(
                    primaryRect.Left,
                    centerY - (int)(35 * scale),
                    blockWidth,
                    (int)(140 * scale));

                RectangleF subtitleRect = new RectangleF(
                    primaryRect.Left,
                    centerY + (int)(130 * scale),
                    blockWidth,
                    (int)(50 * scale));

                g.DrawString(_headlineText, titleFont, titleBrush, titleRect, sf);
                g.DrawString("剩餘時間  " + _countdownText, timerFont, timerBrush, timerRect, sf);
                g.DrawString(_subtitleText, subtitleFont, subtitleBrush, subtitleRect, sf);
            }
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
