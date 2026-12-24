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

        /// <summary>
        /// Clamps a dragged banner location so that the entire banner rectangle stays
        /// within the nearest monitor working area (supports negative multi-monitor coordinates).
        /// </summary>
        public static Point ClampBannerLocationToWorkingAreas(
            Point desired,
            Size bannerSize,
            Rectangle[] allWorkingAreas)
        {
            if (allWorkingAreas == null || allWorkingAreas.Length == 0)
            {
                return desired;
            }

            Rectangle bestArea = Rectangle.Empty;
            bool found = false;
            double bestEdgeDistSq = double.MaxValue;
            long bestOverlapArea = -1L;
            double bestCenterDistSq = double.MaxValue;

            Rectangle desiredRect = new Rectangle(desired, bannerSize);
            double desiredCx = desired.X + (bannerSize.Width / 2.0);
            double desiredCy = desired.Y + (bannerSize.Height / 2.0);

            for (int i = 0; i < allWorkingAreas.Length; i++)
            {
                Rectangle area = allWorkingAreas[i];
                if (area.Width <= 0 || area.Height <= 0)
                {
                    continue;
                }

                double nearestX = desiredCx < area.Left ? area.Left : (desiredCx > area.Right ? area.Right : desiredCx);
                double nearestY = desiredCy < area.Top ? area.Top : (desiredCy > area.Bottom ? area.Bottom : desiredCy);
                double dxEdge = desiredCx - nearestX;
                double dyEdge = desiredCy - nearestY;
                double edgeDistSq = (dxEdge * dxEdge) + (dyEdge * dyEdge);

                Rectangle overlap = Rectangle.Intersect(desiredRect, area);
                long overlapArea = (overlap.Width > 0 && overlap.Height > 0)
                    ? ((long)overlap.Width * (long)overlap.Height)
                    : 0L;

                double areaCx = area.Left + (area.Width / 2.0);
                double areaCy = area.Top + (area.Height / 2.0);
                double dxCenter = desiredCx - areaCx;
                double dyCenter = desiredCy - areaCy;
                double centerDistSq = (dxCenter * dxCenter) + (dyCenter * dyCenter);

                bool isBetter = !found
                    || edgeDistSq < bestEdgeDistSq
                    || (edgeDistSq == bestEdgeDistSq && overlapArea > bestOverlapArea)
                    || (edgeDistSq == bestEdgeDistSq && overlapArea == bestOverlapArea && centerDistSq < bestCenterDistSq);

                if (isBetter)
                {
                    found = true;
                    bestArea = area;
                    bestEdgeDistSq = edgeDistSq;
                    bestOverlapArea = overlapArea;
                    bestCenterDistSq = centerDistSq;
                }
            }

            if (!found)
            {
                return desired;
            }

            int maxX = bestArea.Right - bannerSize.Width;
            int maxY = bestArea.Bottom - bannerSize.Height;
            int x = maxX < bestArea.Left ? bestArea.Left : ClampInt(desired.X, bestArea.Left, maxX);
            int y = maxY < bestArea.Top ? bestArea.Top : ClampInt(desired.Y, bestArea.Top, maxY);
            return new Point(x, y);
        }

        /// <summary>
        /// Resolves the initial eye-care banner location: uses the persisted custom position
        /// when fully inside any current working area; otherwise falls back to the primary
        /// monitor bottom-center location above the taskbar.
        /// </summary>
        public static Point ResolveEyeCareBannerLocation(
            bool hasCustomPos,
            int savedX,
            int savedY,
            Size bannerSize,
            Rectangle primaryWorkingArea,
            Rectangle[] allWorkingAreas,
            int bottomMarginPx)
        {
            if (hasCustomPos && allWorkingAreas != null && allWorkingAreas.Length > 0)
            {
                Rectangle candidate = new Rectangle(savedX, savedY, bannerSize.Width, bannerSize.Height);
                for (int i = 0; i < allWorkingAreas.Length; i++)
                {
                    Rectangle area = allWorkingAreas[i];
                    if (area.Width > 0 && area.Height > 0 && area.Contains(candidate))
                    {
                        return new Point(savedX, savedY);
                    }
                }
            }

            return CalculateBottomCenterBannerLocation(primaryWorkingArea, bannerSize, bottomMarginPx);
        }

        private static int ClampInt(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
