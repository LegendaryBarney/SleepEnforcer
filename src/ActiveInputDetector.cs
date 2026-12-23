using System;
using System.Drawing;

namespace SleepEnforcer
{
    public struct GamepadSlotReading
    {
        public readonly bool Connected;
        public readonly uint PacketNumber;
        public readonly ushort Buttons;

        public GamepadSlotReading(bool connected, uint packetNumber, ushort buttons)
        {
            Connected = connected;
            PacketNumber = packetNumber;
            Buttons = buttons;
        }
    }

    /// <summary>
    /// Tracks XInput dwPacketNumber baselines per controller slot (0..3) and detects real
    /// gamepad activity without triggering spuriously on initial idle connection or neutral drift.
    /// </summary>
    public sealed class XInputActivityTracker
    {
        public const int SlotCount = 4;

        private readonly bool[] _hasBaseline = new bool[SlotCount];
        private readonly uint[] _lastPacket = new uint[SlotCount];

        public bool Update(GamepadSlotReading[] slots)
        {
            if (slots == null)
            {
                return false;
            }

            bool active = false;
            int count = Math.Min(SlotCount, slots.Length);
            for (int i = 0; i < count; i++)
            {
                GamepadSlotReading slot = slots[i];
                if (!slot.Connected)
                {
                    _hasBaseline[i] = false;
                    _lastPacket[i] = 0;
                    continue;
                }

                if (slot.Buttons != 0)
                {
                    active = true;
                }

                if (!_hasBaseline[i])
                {
                    _hasBaseline[i] = true;
                    _lastPacket[i] = slot.PacketNumber;
                }
                else if (slot.PacketNumber != _lastPacket[i])
                {
                    _lastPacket[i] = slot.PacketNumber;
                    active = true;
                }
            }

            for (int i = count; i < SlotCount; i++)
            {
                _hasBaseline[i] = false;
                _lastPacket[i] = 0;
            }

            return active;
        }

        public void Reset()
        {
            for (int i = 0; i < SlotCount; i++)
            {
                _hasBaseline[i] = false;
                _lastPacket[i] = 0;
            }
        }
    }

    /// <summary>
    /// Detects XInput gamepad input and fullscreen D3D/Vulkan/borderless game windows so
    /// GetLastInputInfo() does not falsely reset sedentary/eye-care timers during gaming.
    /// Pure helper methods remain decoupled from Win32 calls for deterministic unit testing.
    /// </summary>
    public sealed class ActiveInputDetector
    {
        public const int DefaultFullscreenTolerancePx = 2;

        private readonly XInputActivityTracker _xinputTracker = new XInputActivityTracker();
        private readonly GamepadSlotReading[] _slotBuffer = new GamepadSlotReading[XInputActivityTracker.SlotCount];
        private DateTime _lastGamepadActivityUtc = DateTime.MinValue;

        public static TimeSpan ComputeEffectiveIdle(
            TimeSpan rawIdle,
            bool gamepadActive,
            bool fullscreenGameActive,
            bool workstationLocked)
        {
            if (gamepadActive || (fullscreenGameActive && !workstationLocked))
            {
                return TimeSpan.Zero;
            }
            return rawIdle;
        }

        public static TimeSpan ComputeEffectiveIdle(
            TimeSpan rawIdle,
            DateTime nowUtc,
            DateTime lastGamepadActivityUtc,
            bool fullscreenGameActive,
            bool workstationLocked)
        {
            if (fullscreenGameActive && !workstationLocked)
            {
                return TimeSpan.Zero;
            }

            if (lastGamepadActivityUtc != DateTime.MinValue && nowUtc >= lastGamepadActivityUtc)
            {
                TimeSpan gamepadIdle = nowUtc - lastGamepadActivityUtc;
                return (gamepadIdle < rawIdle) ? gamepadIdle : rawIdle;
            }

            return rawIdle;
        }

        public static bool IsWorkstationLockedFromQuns(int qunsState)
        {
            return qunsState == NativeMethods.QUNS_NOT_PRESENT;
        }

        public static bool IsD3DFullscreenFromQuns(int qunsState)
        {
            return qunsState == NativeMethods.QUNS_RUNNING_D3D_FULL_SCREEN;
        }

        public static bool IsShellOrDesktopClassName(string className)
        {
            if (string.IsNullOrEmpty(className))
            {
                return false;
            }

            return string.Equals(className, "Progman", StringComparison.OrdinalIgnoreCase)
                || string.Equals(className, "WorkerW", StringComparison.OrdinalIgnoreCase)
                || string.Equals(className, "Shell_TrayWnd", StringComparison.OrdinalIgnoreCase)
                || string.Equals(className, "Shell_SecondaryTrayWnd", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsRectCoveringMonitor(Rectangle windowRect, Rectangle monitorBounds, int tolerancePx)
        {
            if (monitorBounds.Width <= 0 || monitorBounds.Height <= 0 || windowRect.Width <= 0 || windowRect.Height <= 0)
            {
                return false;
            }

            int tol = Math.Max(0, tolerancePx);
            return windowRect.Left <= monitorBounds.Left + tol
                && windowRect.Top <= monitorBounds.Top + tol
                && windowRect.Right >= monitorBounds.Right - tol
                && windowRect.Bottom >= monitorBounds.Bottom - tol;
        }

        public static bool IsFullscreenCandidate(
            IntPtr hWnd,
            bool isShellOrDesktop,
            uint windowPid,
            uint ownPid,
            Rectangle windowRect,
            Rectangle monitorBounds,
            int tolerancePx)
        {
            if (hWnd == IntPtr.Zero || isShellOrDesktop || windowPid == 0 || windowPid == ownPid)
            {
                return false;
            }

            return IsRectCoveringMonitor(windowRect, monitorBounds, tolerancePx);
        }

        public TimeSpan GetEffectiveIdleDuration()
        {
            return GetEffectiveIdleDuration(DateTime.UtcNow);
        }

        internal TimeSpan GetEffectiveIdleDuration(DateTime nowUtc)
        {
            TimeSpan rawIdle = NativeMethods.GetIdleDuration();

            bool workstationLocked = false;
            bool fullscreenGameActive = false;
            try
            {
                int qunsState;
                int hr = NativeMethods.SHQueryUserNotificationState(out qunsState);
                if (hr == 0)
                {
                    workstationLocked = IsWorkstationLockedFromQuns(qunsState);
                    if (!workstationLocked)
                    {
                        fullscreenGameActive = IsD3DFullscreenFromQuns(qunsState);
                    }
                }
            }
            catch
            {
            }

            if (!workstationLocked && !fullscreenGameActive)
            {
                fullscreenGameActive = IsOtherProcessFullscreenForeground();
            }

            bool gamepadActive = false;
            if (!workstationLocked)
            {
                try
                {
                    for (uint i = 0; i < XInputActivityTracker.SlotCount; i++)
                    {
                        NativeMethods.XINPUT_STATE state;
                        bool connected = NativeMethods.TryGetXInputState(i, out state);
                        if (connected)
                        {
                            _slotBuffer[i] = new GamepadSlotReading(true, state.dwPacketNumber, state.Gamepad.wButtons);
                        }
                        else
                        {
                            _slotBuffer[i] = new GamepadSlotReading(false, 0, 0);
                        }
                    }
                    gamepadActive = _xinputTracker.Update(_slotBuffer);
                }
                catch
                {
                    gamepadActive = false;
                }
            }

            if (_lastGamepadActivityUtc != DateTime.MinValue && nowUtc < _lastGamepadActivityUtc)
            {
                _lastGamepadActivityUtc = DateTime.MinValue;
            }

            if (gamepadActive)
            {
                _lastGamepadActivityUtc = nowUtc;
            }

            return ComputeEffectiveIdle(rawIdle, nowUtc, _lastGamepadActivityUtc, fullscreenGameActive, workstationLocked);
        }

        public static bool IsOtherProcessFullscreenForeground()
        {
            try
            {
                IntPtr fgHwnd = NativeMethods.GetForegroundWindow();
                return IsFullscreenOtherProcessWindow(fgHwnd);
            }
            catch
            {
                return false;
            }
        }

        public static bool IsFullscreenOtherProcessWindow(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                bool isShellOrDesktop = NativeMethods.IsShellOrDesktopWindow(hWnd);
                if (isShellOrDesktop)
                {
                    return false;
                }

                uint windowPid;
                NativeMethods.GetWindowThreadProcessId(hWnd, out windowPid);
                uint ownPid = NativeMethods.GetCurrentProcessId();

                NativeMethods.RECT nativeRect;
                if (!NativeMethods.GetWindowRect(hWnd, out nativeRect))
                {
                    return false;
                }

                Rectangle monitorBounds;
                if (!NativeMethods.TryGetWindowMonitorBounds(hWnd, out monitorBounds))
                {
                    return false;
                }

                return IsFullscreenCandidate(
                    hWnd,
                    false,
                    windowPid,
                    ownPid,
                    nativeRect.ToRectangle(),
                    monitorBounds,
                    DefaultFullscreenTolerancePx);
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Pure policy gating foreground reclamation over fullscreen games and safe window
    /// restoration when a sedentary break ends.
    /// </summary>
    public static class OverlayTopmostPolicy
    {
        public const int DefaultReclaimCooldownMs = 500;

        public static bool ShouldReclaimForeground(
            bool isOverlayVisible,
            bool isOwnProcessForeground,
            IntPtr foregroundHwnd,
            DateTime nowUtc,
            DateTime lastAttemptUtc,
            int cooldownMs)
        {
            if (!isOverlayVisible)
            {
                return false;
            }

            if (isOwnProcessForeground)
            {
                return false;
            }

            if (cooldownMs > 0 && lastAttemptUtc != DateTime.MinValue)
            {
                double elapsedMs = (nowUtc - lastAttemptUtc).TotalMilliseconds;
                if (elapsedMs >= 0.0 && elapsedMs < cooldownMs)
                {
                    return false;
                }
            }

            return true;
        }

        public static bool ShouldRestorePreviousWindow(
            bool exitedNormally,
            bool preemptedByNightLock,
            IntPtr prevHwnd,
            bool isPrevValid)
        {
            return exitedNormally
                && !preemptedByNightLock
                && prevHwnd != IntPtr.Zero
                && isPrevValid;
        }
    }
}
