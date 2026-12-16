using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SleepEnforcer
{
    /// <summary>
    /// Manages a WH_KEYBOARD_LL low-level keyboard hook on the UI message-pump thread.
    /// Guarantees clean hook removal via UnhookWindowsHookEx when lock mode ends.
    /// </summary>
    public sealed class KeyboardHook : IDisposable
    {
        private readonly KeyboardFilterPolicy _policy = new KeyboardFilterPolicy();
        private readonly NativeMethods.LowLevelKeyboardProc _hookCallback;
        private IntPtr _hookHandle = IntPtr.Zero;
        private bool _disposed;

        public bool IsInstalled
        {
            get { return _hookHandle != IntPtr.Zero; }
        }

        public KeyboardHook()
        {
            // Keep a strong reference to the delegate so GC never collects it while the hook is active.
            _hookCallback = new NativeMethods.LowLevelKeyboardProc(HookCallback);
        }

        public bool Install()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException("KeyboardHook");
            }

            if (_hookHandle != IntPtr.Zero)
            {
                return true;
            }

            _policy.Reset();

            IntPtr moduleHandle = IntPtr.Zero;
            using (Process currentProcess = Process.GetCurrentProcess())
            using (ProcessModule currentModule = currentProcess.MainModule)
            {
                if (currentModule != null)
                {
                    moduleHandle = NativeMethods.GetModuleHandle(currentModule.ModuleName);
                }
            }

            _hookHandle = NativeMethods.SetWindowsHookEx(
                NativeMethods.WH_KEYBOARD_LL,
                _hookCallback,
                moduleHandle,
                0);

            return _hookHandle != IntPtr.Zero;
        }

        public void Uninstall()
        {
            if (_hookHandle != IntPtr.Zero)
            {
                NativeMethods.UnhookWindowsHookEx(_hookHandle);
                _hookHandle = IntPtr.Zero;
            }
            _policy.Reset();
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                int msg = wParam.ToInt32();
                bool isKeyDown = (msg == NativeMethods.WM_KEYDOWN || msg == NativeMethods.WM_SYSKEYDOWN);
                bool isKeyUp = (msg == NativeMethods.WM_KEYUP || msg == NativeMethods.WM_SYSKEYUP);

                if (isKeyDown || isKeyUp)
                {
                    NativeMethods.KBDLLHOOKSTRUCT hookData =
                        (NativeMethods.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(
                            lParam,
                            typeof(NativeMethods.KBDLLHOOKSTRUCT));

                    int vkCode = (int)hookData.vkCode;
                    bool asyncCtrl = (NativeMethods.GetAsyncKeyState(KeyboardFilterPolicy.VK_CONTROL) & 0x8000) != 0;
                    bool asyncAlt = (NativeMethods.GetAsyncKeyState(KeyboardFilterPolicy.VK_MENU) & 0x8000) != 0;

                    if (!_policy.ShouldAllowKey(vkCode, isKeyUp, asyncCtrl, asyncAlt))
                    {
                        return new IntPtr(1);
                    }
                }
            }

            return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                Uninstall();
                _disposed = true;
            }
        }
    }
}
