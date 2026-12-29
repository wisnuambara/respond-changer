using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RespondChanger.Core;

namespace RespondChanger.UI
{
    public sealed class AppEntry
    {
        public AppEntry(string name, string path)
        {
            Name = name;
            Path = path;
            Exe = AppRef.NormalizeExe(path);
            Icon = AppCatalog.GetIcon(path);
        }

        public string Name { get; }
        public string Exe { get; }
        public string Path { get; }
        public ImageSource? Icon { get; }

        public AppRef ToRef() => new() { Exe = Exe, Name = Name, Path = Path };
    }

    /// <summary>
    /// Daftar aplikasi yang terpasang: dari shortcut Start Menu + aplikasi yang sedang terbuka.
    /// Dimuat sekali di latar belakang.
    /// </summary>
    public static class AppCatalog
    {
        private static Task<IReadOnlyList<AppEntry>>? _task;
        private static readonly ConcurrentDictionary<string, ImageSource?> IconCache = new(StringComparer.OrdinalIgnoreCase);

        public static Task<IReadOnlyList<AppEntry>> LoadAsync() => _task ??= Task.Run(Build);

        /// <summary>Mulai memuat lebih awal supaya popup langsung terisi.</summary>
        public static void Preload() => _ = LoadAsync();

        // Exe yang bukan "aplikasi" sendiri (pembuka file, installer, konsol MMC, dsb.).
        private static readonly HashSet<string> SkipExe = new(StringComparer.OrdinalIgnoreCase)
        {
            "msiexec.exe", "rundll32.exe", "mmc.exe", "explorer.exe", "control.exe", "hh.exe",
            "dllhost.exe", "wscript.exe", "cscript.exe", "regedit.exe", "conhost.exe", "msconfig.exe",
            "update.exe", "respondchanger.exe",
        };

        private static readonly string[] SkipWords =
        {
            "uninstall", "unins", "readme", "help", "documentation", "docs", "manual", "release notes",
            "what is new", "website", "on the web", "homepage", "license", "setup", "installer",
            "check for updates", "update", "repair", "debug", "faq",
        };

        private static IReadOnlyList<AppEntry> Build()
        {
            // nama exe -> (nama tampilan, path, punya argumen?)
            var found = new Dictionary<string, (string Name, string Path, bool HasArgs)>(StringComparer.OrdinalIgnoreCase);

            void Add(string name, string path, bool hasArgs)
            {
                if (string.IsNullOrWhiteSpace(path) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return;
                var exe = AppRef.NormalizeExe(path);
                if (SkipExe.Contains(exe)) return;
                var lower = name.ToLowerInvariant();
                if (SkipWords.Any(w => lower.Contains(w)) || exe.StartsWith("unins")) return;
                if (!File.Exists(path)) return;
                // Shortcut tanpa argumen = shortcut utama aplikasi itu.
                if (found.TryGetValue(exe, out var old) && (!old.HasArgs || hasArgs)) return;
                found[exe] = (name, path, hasArgs);
            }

            // 1) Shortcut di Start Menu (semua user + user ini)
            var dirs = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            };
            dynamic? shell = null;
            try
            {
                var t = Type.GetTypeFromProgID("WScript.Shell");
                if (t != null) shell = Activator.CreateInstance(t);
            }
            catch { }

            if (shell != null)
            {
                foreach (var dir in dirs.Where(Directory.Exists))
                {
                    IEnumerable<string> links;
                    // IgnoreInaccessible: folder yang terkunci dilewati, bukan menghentikan seluruh pencarian.
                    var opt = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
                    try { links = Directory.EnumerateFiles(dir, "*.lnk", opt).ToList(); }
                    catch { continue; }
                    foreach (var lnk in links)
                    {
                        try
                        {
                            dynamic sc = shell.CreateShortcut(lnk);
                            string target = Environment.ExpandEnvironmentVariables((string)sc.TargetPath ?? "");
                            string args = sc.Arguments ?? "";
                            // Aplikasi seperti Discord dibuka lewat "Update.exe --processStart Discord.exe".
                            var real = ResolveLauncher(target, args);
                            if (real != null) { target = real; args = ""; }
                            Add(Path.GetFileNameWithoutExtension(lnk), target, !string.IsNullOrWhiteSpace(args));
                        }
                        catch { }
                    }
                }
            }

            // 2) Aplikasi yang sedang terbuka (punya jendela)
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.MainWindowHandle == IntPtr.Zero) continue;
                    var path = Native.GetProcessPath((uint)p.Id);
                    if (path == null || found.ContainsKey(AppRef.NormalizeExe(path))) continue;
                    if (path.Contains(@"\Windows\System32\", StringComparison.OrdinalIgnoreCase)
                        && !path.EndsWith("notepad.exe", StringComparison.OrdinalIgnoreCase)) continue;
                    Add(DisplayName(path, p.ProcessName), path, false);
                }
                catch { }
                finally { p.Dispose(); }
            }

            // 3) Aplikasi bawaan Windows yang sering dipakai
            var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            found.Remove("explorer.exe");
            var explorer = Path.Combine(win, "explorer.exe");
            var list = found.Values.Select(v => new AppEntry(v.Name, v.Path)).ToList();
            if (File.Exists(explorer)) list.Add(new AppEntry("File Explorer", explorer));
            var notepad = Path.Combine(win, "System32", "notepad.exe");
            if (File.Exists(notepad) && list.All(a => a.Exe != "notepad.exe")) list.Add(new AppEntry("Notepad", notepad));

            return list.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>"Update.exe --processStart X.exe" (Squirrel) → path X.exe yang sebenarnya.</summary>
        private static string? ResolveLauncher(string target, string args)
        {
            if (!AppRef.NormalizeExe(target).Equals("update.exe", StringComparison.OrdinalIgnoreCase)) return null;
            var m = System.Text.RegularExpressions.Regex.Match(args, "--processStart\\s+\"?([^\"\\s]+\\.exe)\"?",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!m.Success) return null;
            var dir = Path.GetDirectoryName(target);
            if (dir == null || !Directory.Exists(dir)) return null;
            try
            {
                return Directory.EnumerateFiles(dir, m.Groups[1].Value,
                        new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1, IgnoreInaccessible = true })
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
            }
            catch
            {
                return null;
            }
        }

        public static string DisplayName(string path, string? fallback = null)
        {
            try
            {
                var d = FileVersionInfo.GetVersionInfo(path).FileDescription;
                if (!string.IsNullOrWhiteSpace(d)) return d.Trim();
            }
            catch { }
            return fallback ?? Path.GetFileNameWithoutExtension(path);
        }

        public static ImageSource? GetIcon(string? path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            return IconCache.GetOrAdd(path, p =>
            {
                try
                {
                    if (!File.Exists(p)) return null;
                    using var ico = System.Drawing.Icon.ExtractAssociatedIcon(p);
                    if (ico == null) return null;
                    var src = Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    return src;
                }
                catch
                {
                    return null;
                }
            });
        }
    }
}
