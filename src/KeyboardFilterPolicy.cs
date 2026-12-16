using System.Collections.Generic;

namespace SleepEnforcer
{
    /// <summary>
    /// Stateful keyboard filter policy for WH_KEYBOARD_LL.
    /// - Blocks all regular keys and system shortcut keys (Win, Alt+Tab, Alt+F4, Esc, Ctrl+W, etc.).
    /// - NEVER fabricates or holds down synthetic modifier keys.
    /// - Allows only the base keys required for the OS Secure Attention Sequence (Ctrl + Alt + Del):
    ///   Ctrl and Alt pass through (harmless alone since all companion keys are swallowed),
    ///   and Delete passes through ONLY while both Ctrl and Alt are held (or on key-up).
    /// - Allows key-up for keys that were already held BEFORE the hook started, preventing stuck keys.
    /// </summary>
    public sealed class KeyboardFilterPolicy
    {
        public const int VK_CONTROL = 0x11;
        public const int VK_MENU = 0x12;
        public const int VK_DELETE = 0x2E;
        public const int VK_LCONTROL = 0xA2;
        public const int VK_RCONTROL = 0xA3;
        public const int VK_LMENU = 0xA4;
        public const int VK_RMENU = 0xA5;

        private bool _leftCtrlDown;
        private bool _rightCtrlDown;
        private bool _leftAltDown;
        private bool _rightAltDown;
        private readonly HashSet<int> _blockedDownKeys = new HashSet<int>();

        public void Reset()
        {
            _leftCtrlDown = false;
            _rightCtrlDown = false;
            _leftAltDown = false;
            _rightAltDown = false;
            _blockedDownKeys.Clear();
        }

        /// <summary>
        /// Decides whether a low-level keyboard event should be passed through to Windows.
        /// Returns true to allow, false to swallow.
        /// </summary>
        public bool ShouldAllowKey(int vkCode, bool isKeyUp, bool asyncCtrlDown, bool asyncAltDown)
        {
            // 1. Track and allow Ctrl modifier keys (required for Ctrl+Alt+Del SAS).
            if (vkCode == VK_LCONTROL || vkCode == VK_RCONTROL || vkCode == VK_CONTROL)
            {
                if (vkCode == VK_LCONTROL || vkCode == VK_CONTROL)
                {
                    _leftCtrlDown = !isKeyUp;
                }
                if (vkCode == VK_RCONTROL)
                {
                    _rightCtrlDown = !isKeyUp;
                }
                return true;
            }

            // 2. Track and allow Alt modifier keys (required for Ctrl+Alt+Del SAS).
            if (vkCode == VK_LMENU || vkCode == VK_RMENU || vkCode == VK_MENU)
            {
                if (vkCode == VK_LMENU || vkCode == VK_MENU)
                {
                    _leftAltDown = !isKeyUp;
                }
                if (vkCode == VK_RMENU)
                {
                    _rightAltDown = !isKeyUp;
                }
                return true;
            }

            // 3. Delete key: allow only as part of Ctrl+Alt+Del (or clean key-up if not blocked).
            if (vkCode == VK_DELETE)
            {
                bool ctrlDown = _leftCtrlDown || _rightCtrlDown || asyncCtrlDown;
                bool altDown = _leftAltDown || _rightAltDown || asyncAltDown;

                if (isKeyUp)
                {
                    if (_blockedDownKeys.Remove(vkCode))
                    {
                        return false;
                    }
                    return true;
                }

                if (ctrlDown && altDown)
                {
                    return true;
                }

                _blockedDownKeys.Add(vkCode);
                return false;
            }

            // 4. All other keys (letters, Win, Tab, Esc, F1-F24, Shift, Space, media keys, etc.):
            if (isKeyUp)
            {
                // Swallow key-up if we swallowed its matching key-down;
                // allow key-up if the key was already pressed BEFORE lock mode began so it never gets stuck.
                if (_blockedDownKeys.Remove(vkCode))
                {
                    return false;
                }
                return true;
            }

            _blockedDownKeys.Add(vkCode);
            return false;
        }
    }
}
