using System;
using System.Diagnostics;

namespace SleepEnforcer
{
    /// <summary>
    /// Terminates background applications that translate wireless controller / gamepad inputs
    /// into desktop mouse/keyboard events (e.g., steam.exe, DS4Windows, JoyToKey).
    /// </summary>
    public static class ProcessBlocker
    {
        private static readonly string[] ControllerMapperProcessNames = new string[]
        {
            "steam",
            "DS4Windows",
            "JoyToKey",
            "reWASD",
            "antimicrox",
            "ControllerCompanion",
            "Xpadder"
        };

        public static void TerminateControllerInputProcesses()
        {
            for (int i = 0; i < ControllerMapperProcessNames.Length; i++)
            {
                string name = ControllerMapperProcessNames[i];
                Process[] processes;
                try
                {
                    processes = Process.GetProcessesByName(name);
                }
                catch
                {
                    continue;
                }

                for (int j = 0; j < processes.Length; j++)
                {
                    Process proc = processes[j];
                    try
                    {
                        if (!proc.HasExited)
                        {
                            proc.Kill();
                            proc.WaitForExit(1500);
                        }
                    }
                    catch
                    {
                        // Process may have exited already or require elevated privileges; ignore safely.
                    }
                    finally
                    {
                        try
                        {
                            proc.Dispose();
                        }
                        catch
                        {
                        }
                    }
                }
            }
        }
    }
}
