using System.Drawing;

namespace SleepEnforcer
{
    /// <summary>
    /// Coordinate math for multi-monitor virtual desktop coverage and primary monitor centering.
    /// Handles negative X/Y offsets when secondary monitors sit to the left or above the primary display.
    /// </summary>
    public static class DisplayLayoutHelper
    {
        /// <summary>
        /// Computes the center point of the primary monitor in global screen coordinates (used by SetCursorPos).
        /// </summary>
        public static Point ComputePrimaryScreenCenter(Rectangle primaryMonitorBounds)
        {
            int centerX = primaryMonitorBounds.Left + (primaryMonitorBounds.Width / 2);
            int centerY = primaryMonitorBounds.Top + (primaryMonitorBounds.Height / 2);
            return new Point(centerX, centerY);
        }

        /// <summary>
        /// Computes the center point of the primary monitor in local coordinates relative to the virtual-screen overlay form.
        /// </summary>
        public static Point ComputePrimaryCenterInOverlay(Rectangle primaryMonitorBounds, Rectangle virtualScreenBounds)
        {
            Point globalCenter = ComputePrimaryScreenCenter(primaryMonitorBounds);
            return new Point(
                globalCenter.X - virtualScreenBounds.Left,
                globalCenter.Y - virtualScreenBounds.Top);
        }

        /// <summary>
        /// Converts the primary monitor rectangle into local overlay form coordinates for crisp centered text drawing.
        /// </summary>
        public static Rectangle ComputePrimaryRectInOverlay(Rectangle primaryMonitorBounds, Rectangle virtualScreenBounds)
        {
            return new Rectangle(
                primaryMonitorBounds.Left - virtualScreenBounds.Left,
                primaryMonitorBounds.Top - virtualScreenBounds.Top,
                primaryMonitorBounds.Width,
                primaryMonitorBounds.Height);
        }

        /// <summary>
        /// Computes the bottom-center screen location inside the primary monitor's working area
        /// (directly above the Windows taskbar, strictly away from the top-right window controls).
        /// Cross-platform UI rule: Windows MUST NOT place banners in the top-right corner;
        /// future macOS builds MUST NOT place banners in the top-left corner.
        /// </summary>
        public static Point CalculateBottomCenterBannerLocation(
            Rectangle primaryWorkingArea,
            Size bannerSize,
            int bottomMarginPx)
        {
            int safeMargin = bottomMarginPx < 0 ? 0 : bottomMarginPx;
            int x = primaryWorkingArea.Left + ((primaryWorkingArea.Width - bannerSize.Width) / 2);
            int y = primaryWorkingArea.Bottom - bannerSize.Height - safeMargin;

            if (x < primaryWorkingArea.Left)
            {
                x = primaryWorkingArea.Left;
            }

            if (y < primaryWorkingArea.Top)
            {
                y = primaryWorkingArea.Top;
            }

            return new Point(x, y);
        }
    }
}
