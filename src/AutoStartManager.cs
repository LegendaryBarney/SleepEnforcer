using System;
using System.Diagnostics;
using Microsoft.Win32;

namespace SleepEnforcer
{
    /// <summary>
    /// Manages HKCU\Software\Microsoft\Windows\CurrentVersion\Run so SleepEnforcer
    /// can automatically start silently (--autostart) on Windows login.
    /// </summary>
    public static class AutoStartManager
    {
        private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "SleepEnforcer";

        public static bool SetEnabled(bool enabled)
        {
            return enabled ? EnsureRegistered() : Unregister();
        }

        public static bool EnsureRegistered()
        {
            try
            {
                string exePath = Process.GetCurrentProcess().MainModule.FileName;
                if (string.IsNullOrEmpty(exePath))
                {
                    return false;
                }

                string desiredValue = "\"" + exePath + "\" --autostart";

                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, true))
                {
                    if (key == null)
                    {
                        using (RegistryKey created = Registry.CurrentUser.CreateSubKey(RunRegistryPath))
                        {
                            if (created == null)
                            {
                                return false;
                            }
                            created.SetValue(ValueName, desiredValue, RegistryValueKind.String);
                            return true;
                        }
                    }

                    object existing = key.GetValue(ValueName);
                    if (existing is string && string.Equals((string)existing, desiredValue, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    key.SetValue(ValueName, desiredValue, RegistryValueKind.String);
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool Unregister()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, true))
                {
                    if (key == null)
                    {
                        return true;
                    }

                    if (key.GetValue(ValueName) != null)
                    {
                        key.DeleteValue(ValueName, false);
                    }
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool IsRegistered()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, false))
                {
                    if (key == null)
                    {
                        return false;
                    }

                    object existing = key.GetValue(ValueName);
                    return existing is string && !string.IsNullOrEmpty((string)existing);
                }
            }
            catch
            {
                return false;
            }
        }
    }
}
