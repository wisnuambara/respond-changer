using System;
using System.Diagnostics;
using System.Security.Principal;
using Microsoft.Win32;

namespace RespondChanger.Core
{
    public static class SystemHelper
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunName = "RespondChanger";
        public const string MinimizedArg = "--minimized";
        public const string WaitArg = "--wait";

        public static string ExePath => Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule!.FileName;

        public static bool IsStartupEnabled()
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, false);
            return key?.GetValue(RunName) is string s && s.Contains(ExePath, StringComparison.OrdinalIgnoreCase);
        }

        public static void SetStartup(bool enable)
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, true);
            if (enable) key.SetValue(RunName, $"\"{ExePath}\" {MinimizedArg}");
            else key.DeleteValue(RunName, false);
        }

        public static bool IsAdmin()
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        /// <summary>Jalankan ulang sebagai Administrator. Mengembalikan false jika user membatalkan UAC.</summary>
        public static bool RestartAsAdmin()
        {
            try
            {
                Process.Start(new ProcessStartInfo(ExePath, WaitArg)
                {
                    UseShellExecute = true,
                    Verb = "runas",
                });
                return true;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return false;
            }
        }
    }
}
