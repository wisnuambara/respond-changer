using System;
using System.Collections.Generic;
using static RespondChanger.Core.Native;

namespace RespondChanger.Core
{
    /// <summary>
    /// Mencari nama exe aplikasi yang sedang aktif (jendela paling depan).
    /// Hanya dipanggil dari thread hook, jadi tidak perlu lock.
    /// </summary>
    internal static class ForegroundApp
    {
        private static readonly Dictionary<uint, string> Cache = new();
        private static long _lastClear = Environment.TickCount64;

        public static string GetExe()
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return "";
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0) return "";

            // Nomor proses bisa dipakai ulang oleh Windows: kosongkan cache sesekali.
            long now = Environment.TickCount64;
            if (now - _lastClear > 60_000 || Cache.Count > 256)
            {
                Cache.Clear();
                _lastClear = now;
            }

            if (Cache.TryGetValue(pid, out var exe)) return exe;
            var path = GetProcessPath(pid);
            exe = path == null ? "" : AppRef.NormalizeExe(path);
            Cache[pid] = exe;
            return exe;
        }
    }
}
