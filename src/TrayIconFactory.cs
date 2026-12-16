using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace SleepEnforcer
{
    /// <summary>
    /// Programmatically generates crisp crescent-moon tray icons so SleepEnforcer remains
    /// a pure single-file executable with zero external icon resources.
    /// </summary>
    public static class TrayIconFactory
    {
        public static Icon CreateStatusIcon(bool isLocked)
        {
            const int size = 32;
            using (Bitmap bmp = new Bitmap(size, size))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                Color bgColor = isLocked
                    ? Color.FromArgb(200, 45, 45)    // Active lock: deep crimson
                    : Color.FromArgb(30, 58, 138);   // Standby: midnight indigo

                Color moonColor = isLocked
                    ? Color.FromArgb(255, 245, 220)
                    : Color.FromArgb(250, 204, 21);

                using (SolidBrush bgBrush = new SolidBrush(bgColor))
                {
                    g.FillEllipse(bgBrush, 1, 1, size - 2, size - 2);
                }

                // Draw crescent moon by subtracting an offset circle
                using (GraphicsPath moonPath = new GraphicsPath())
                {
                    moonPath.AddEllipse(7, 6, 18, 18);
                    using (Region moonRegion = new Region(moonPath))
                    using (GraphicsPath cutoutPath = new GraphicsPath())
                    {
                        cutoutPath.AddEllipse(13, 4, 16, 16);
                        moonRegion.Exclude(cutoutPath);
                        using (SolidBrush moonBrush = new SolidBrush(moonColor))
                        {
                            g.FillRegion(moonBrush, moonRegion);
                        }
                    }
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon tempIcon = Icon.FromHandle(hIcon))
                    {
                        return (Icon)tempIcon.Clone();
                    }
                }
                finally
                {
                    NativeMethods.DestroyIcon(hIcon);
                }
            }
        }
    }
}
