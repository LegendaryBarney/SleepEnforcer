using System;
using System.Drawing;
using System.Threading;

namespace SleepEnforcer
{
    /// <summary>
    /// Pins the system cursor to the center of the primary monitor at 100Hz (every 10ms)
    /// using SetCursorPos and ClipCursor, and cleanly releases all restrictions on Stop/Dispose.
    /// </summary>
    public sealed class MouseLocker : IDisposable
    {
        private const int PinIntervalMs = 10;
        private readonly object _sync = new object();
        private ManualResetEventSlim _stopEvent;
        private Thread _workerThread;
        private bool _disposed;

        public bool IsRunning
        {
            get
            {
                lock (_sync)
                {
                    return _workerThread != null && _workerThread.IsAlive;
                }
            }
        }

        public void Start()
        {
            lock (_sync)
            {
                if (_disposed)
                {
                    throw new ObjectDisposedException("MouseLocker");
                }

                if (_workerThread != null && _workerThread.IsAlive)
                {
                    return;
                }

                _stopEvent = new ManualResetEventSlim(false);
                _workerThread = new Thread(RunLoop);
                _workerThread.Name = "SleepEnforcer.MouseLocker";
                _workerThread.IsBackground = true;
                _workerThread.Priority = ThreadPriority.AboveNormal;
                _workerThread.Start(_stopEvent);
            }
        }

        public void Stop()
        {
            Thread threadToJoin = null;
            ManualResetEventSlim eventToDispose = null;

            lock (_sync)
            {
                if (_stopEvent != null)
                {
                    _stopEvent.Set();
                    eventToDispose = _stopEvent;
                    _stopEvent = null;
                }
                threadToJoin = _workerThread;
                _workerThread = null;
            }

            if (threadToJoin != null && threadToJoin.IsAlive)
            {
                try
                {
                    threadToJoin.Join(1000);
                }
                catch
                {
                }
            }

            if (eventToDispose != null)
            {
                try
                {
                    eventToDispose.Dispose();
                }
                catch
                {
                }
            }

            // Guarantee cursor clipping is released on the calling thread as well.
            NativeMethods.ClipCursor(IntPtr.Zero);
        }

        private static void RunLoop(object state)
        {
            ManualResetEventSlim stopEvent = (ManualResetEventSlim)state;
            bool timerPeriodSet = false;

            try
            {
                timerPeriodSet = (NativeMethods.timeBeginPeriod(1) == 0);
                Point center = DisplayLayoutHelper.ComputePrimaryScreenCenter(NativeMethods.GetPrimaryMonitorBounds());
                int tickCount = 0;

                while (!stopEvent.IsSet)
                {
                    // Refresh primary monitor center every ~500ms in case display resolution changes.
                    if (tickCount % 50 == 0)
                    {
                        center = DisplayLayoutHelper.ComputePrimaryScreenCenter(NativeMethods.GetPrimaryMonitorBounds());
                    }
                    tickCount++;

                    NativeMethods.SetCursorPos(center.X, center.Y);

                    NativeMethods.RECT clipRect = new NativeMethods.RECT(
                        center.X,
                        center.Y,
                        center.X + 1,
                        center.Y + 1);
                    NativeMethods.ClipCursor(ref clipRect);

                    stopEvent.Wait(PinIntervalMs);
                }
            }
            catch
            {
                // Never allow unhandled thread exceptions to crash the daemon.
            }
            finally
            {
                NativeMethods.ClipCursor(IntPtr.Zero);
                if (timerPeriodSet)
                {
                    NativeMethods.timeEndPeriod(1);
                }
            }
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                Stop();
                _disposed = true;
            }
        }
    }
}
