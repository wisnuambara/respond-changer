using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RespondChanger.Core
{
    public enum MappingType
    {
        /// <summary>Fitur 1: tombol diganti jadi tombol lain (tahan/lepas ikut).</summary>
        Remap,
        /// <summary>Fitur 2: tombol menjalankan shortcut (sekali tekan).</summary>
        Shortcut,
    }

    /// <summary>Di aplikasi mana aturan berlaku.</summary>
    public enum ScopeMode
    {
        /// <summary>Semua aplikasi.</summary>
        All,
        /// <summary>Tidak di aplikasi mana pun (aturan disimpan tapi tidak jalan).</summary>
        None,
        /// <summary>Hanya di aplikasi yang dipilih.</summary>
        Selected,
    }

    /// <summary>Satu aplikasi, dikenali dari nama file .exe-nya.</summary>
    public sealed class AppRef
    {
        /// <summary>Nama file exe, huruf kecil. Contoh: "excel.exe".</summary>
        public string Exe { get; set; } = "";
        /// <summary>Nama tampilan. Contoh: "Excel".</summary>
        public string Name { get; set; } = "";
        /// <summary>Lokasi exe (untuk ikon). Boleh kosong.</summary>
        public string? Path { get; set; }

        public static string NormalizeExe(string exeOrPath) =>
            System.IO.Path.GetFileName(exeOrPath).Trim().ToLowerInvariant();
    }

    public sealed class Mapping
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public bool Enabled { get; set; } = true;
        public MappingType Type { get; set; }
        public InputId Trigger { get; set; }
        public List<InputId> Target { get; set; } = new();
        public ScopeMode Scope { get; set; } = ScopeMode.All;
        public List<AppRef> Apps { get; set; } = new();

        [JsonIgnore]
        public bool IsValid => Target.Count > 0 && (Type == MappingType.Shortcut || Target.Count == 1);

        /// <summary>Cakupan efektif: "Selected" tanpa aplikasi dianggap "None".</summary>
        [JsonIgnore]
        public ScopeMode EffectiveScope => Scope == ScopeMode.Selected && Apps.Count == 0 ? ScopeMode.None : Scope;

        public Mapping Clone() => new()
        {
            Id = Id,
            Enabled = Enabled,
            Type = Type,
            Trigger = Trigger,
            Target = Target.ToList(),
            Scope = Scope,
            Apps = Apps.Select(a => new AppRef { Exe = a.Exe, Name = a.Name, Path = a.Path }).ToList(),
        };

        /// <summary>
        /// Dua aturan bentrok jika tombol pemicunya sama dan cakupannya tumpang tindih.
        /// "Semua Aplikasi" + aplikasi tertentu tidak bentrok: aturan aplikasi tertentu didahulukan.
        /// </summary>
        public static bool Conflicts(Mapping a, Mapping b)
        {
            if (a.Trigger != b.Trigger) return false;
            var sa = a.EffectiveScope;
            var sb = b.EffectiveScope;
            if (sa == ScopeMode.None || sb == ScopeMode.None) return false;
            if (sa == ScopeMode.All && sb == ScopeMode.All) return true;
            if (sa == ScopeMode.All || sb == ScopeMode.All) return false;
            return a.Apps.Any(x => b.Apps.Any(y => y.Exe == x.Exe));
        }

        public static string ScopeText(ScopeMode mode, IReadOnlyList<AppRef> apps)
        {
            if (mode == ScopeMode.All) return "Semua Aplikasi";
            if (mode == ScopeMode.None || apps.Count == 0) return "Tidak Ada";
            if (apps.Count == 1) return apps[0].Name;
            if (apps.Count == 2) return apps[0].Name + ", " + apps[1].Name;
            return $"{apps[0].Name} +{apps.Count - 1}";
        }
    }

    public sealed class AppConfig
    {
        public string App { get; set; } = "Respond Changer";
        public int Version { get; set; } = 1;
        public bool Enabled { get; set; } = true;
        public List<Mapping> Mappings { get; set; } = new();
    }

    public static class ConfigStore
    {
        public static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() },
        };

        public static string Folder => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RespondChanger");

        public static string FilePath => Path.Combine(Folder, "config.json");

        public static AppConfig Load()
        {
            try
            {
                if (File.Exists(FilePath)) return Read(FilePath);
            }
            catch
            {
                // File rusak: simpan cadangannya lalu mulai dari kosong.
                try { File.Copy(FilePath, FilePath + ".rusak", true); } catch { }
            }
            return new AppConfig();
        }

        public static void Save(AppConfig cfg)
        {
            Directory.CreateDirectory(Folder);
            Write(FilePath, cfg);
        }

        public static AppConfig Read(string path)
        {
            var json = File.ReadAllText(path);
            var cfg = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions) ?? new AppConfig();
            cfg.Mappings = cfg.Mappings.Where(m => m.IsValid).ToList();
            return cfg;
        }

        public static void Write(string path, AppConfig cfg)
        {
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(cfg, JsonOptions));
            File.Move(tmp, path, true);
        }
    }
}
