using System;
using System.Threading;
using System.Windows.Forms;

namespace SleepEnforcer
{
    internal static class Program
    {
        private const string GlobalMutexName = @"Global\SleepEnforcer_SingleInstance_Mutex_v1";
        private const string LocalMutexName = @"Local\SleepEnforcer_SingleInstance_Mutex_v1";
        private const string ShowSettingsEventName = @"Local\SleepEnforcer_ShowSettings_Event_v1";

        [STAThread]
        private static void Main(string[] args)
        {
            // Enable Per-Monitor V2 DPI Awareness BEFORE any WinForms / GDI calls so
            // GetSystemMetrics virtual screen coordinates match physical pixels across all monitors.
            NativeMethods.EnablePerMonitorDpiAwareness();

            bool isAutoStart = HasArg(args, "--autostart");

            Mutex instanceMutex = TryAcquireSingleInstanceMutex();
            if (instanceMutex == null)
            {
                // Another instance is already running. If launched manually by the user,
                // signal the running instance to bring up its GUI Settings window.
                if (!isAutoStart)
                {
                    SignalExistingInstanceToShowSettings();
                }
                return;
            }

            EventWaitHandle showSettingsSignal = null;
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                try
                {
                    showSettingsSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSettingsEventName);
                }
                catch
                {
                    showSettingsSignal = null;
                }

                string settingsPath = AppSettings.GetDefaultSettingsPath();
                AppSettings settings = AppSettings.LoadOrDefault(settingsPath);
                // Persist default settings on first run so the config file is immediately discoverable.
                AppSettings.Save(settings, settingsPath);

                // Open GUI settings window when double-clicked manually; stay silent in tray on Windows boot.
                bool openSettingsOnLaunch = !isAutoStart;

                using (SleepEnforcerAppContext context = new SleepEnforcerAppContext(
                    settings,
                    settingsPath,
                    openSettingsOnLaunch,
                    showSettingsSignal))
                {
                    Application.Run(context);
                }
            }
            finally
            {
                if (showSettingsSignal != null)
                {
                    showSettingsSignal.Dispose();
                }
                try
                {
                    instanceMutex.ReleaseMutex();
                }
                catch
                {
                }
                instanceMutex.Dispose();
            }
        }

        private static bool HasArg(string[] args, string flag)
        {
            if (args == null)
            {
                return false;
            }

            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static void SignalExistingInstanceToShowSettings()
        {
            try
            {
                using (EventWaitHandle existingEvent = EventWaitHandle.OpenExisting(ShowSettingsEventName))
                {
                    existingEvent.Set();
                }
            }
            catch
            {
                // Ignore if the existing instance hasn't created the signal yet.
            }
        }

        private static Mutex TryAcquireSingleInstanceMutex()
        {
            bool createdNew;
            Mutex mutex = null;

            try
            {
                mutex = new Mutex(true, GlobalMutexName, out createdNew);
                if (!createdNew)
                {
                    mutex.Dispose();
                    return null;
                }
                return mutex;
            }
            catch (UnauthorizedAccessException)
            {
                // Another session already owns the Global mutex.
                if (mutex != null)
                {
                    mutex.Dispose();
                }
                return null;
            }
            catch
            {
                if (mutex != null)
                {
                    mutex.Dispose();
                }
            }

            // Fallback to Local mutex if Global namespace creation is restricted.
            try
            {
                mutex = new Mutex(true, LocalMutexName, out createdNew);
                if (!createdNew)
                {
                    mutex.Dispose();
                    return null;
                }
                return mutex;
            }
            catch
            {
                if (mutex != null)
                {
                    mutex.Dispose();
                }
                return null;
            }
        }
    }
}
