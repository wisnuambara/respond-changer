using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RespondChanger.Core
{
    public enum InputKind { Key, Mouse }

    public enum MouseButton
    {
        Left = 1,
        Right = 2,
        Middle = 3,
        X1 = 4,         // tombol samping belakang (Back)
        X2 = 5,         // tombol samping depan (Forward)
        WheelUp = 6,
        WheelDown = 7,
        WheelLeft = 8,
        WheelRight = 9,
    }

    /// <summary>
    /// Satu tombol keyboard (kode virtual-key) atau satu tombol/scroll mouse.
    /// </summary>
    [JsonConverter(typeof(InputIdJsonConverter))]
    public readonly record struct InputId(InputKind Kind, int Code)
    {
        public static InputId Key(int vk) => new(InputKind.Key, vk);
        public static InputId Mouse(MouseButton b) => new(InputKind.Mouse, (int)b);

        public bool IsWheel => Kind == InputKind.Mouse && Code >= (int)MouseButton.WheelUp;

        public bool IsModifier => Kind == InputKind.Key && Vk.IsModifier(Code);

        public string Name => InputNames.Get(this);

        public override string ToString() => Name;

        public string Serialize() => Kind == InputKind.Mouse
            ? "Mouse:" + (MouseButton)Code
            : "Key:0x" + Code.ToString("X2", CultureInfo.InvariantCulture);

        public static bool TryParse(string? text, out InputId id)
        {
            id = default;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var parts = text.Split(':', 2);
            if (parts.Length != 2) return false;
            if (parts[0].Equals("Mouse", StringComparison.OrdinalIgnoreCase)
                && Enum.TryParse<MouseButton>(parts[1], true, out var mb)
                && Enum.IsDefined(mb))
            {
                id = Mouse(mb);
                return true;
            }
            if (parts[0].Equals("Key", StringComparison.OrdinalIgnoreCase))
            {
                var s = parts[1].Trim();
                int vk;
                bool ok = s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                    ? int.TryParse(s.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out vk)
                    : int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out vk);
                if (ok && vk > 0 && vk < 256)
                {
                    id = Key(vk);
                    return true;
                }
            }
            return false;
        }
    }

    public sealed class InputIdJsonConverter : JsonConverter<InputId>
    {
        public override InputId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var s = reader.GetString();
            if (InputId.TryParse(s, out var id)) return id;
            throw new JsonException("Tombol tidak dikenali: " + s);
        }

        public override void Write(Utf8JsonWriter writer, InputId value, JsonSerializerOptions options)
            => writer.WriteStringValue(value.Serialize());
    }

    /// <summary>Kode virtual-key Windows yang sering dipakai.</summary>
    public static class Vk
    {
        public const int Shift = 0x10, Control = 0x11, Menu = 0x12;
        public const int LShift = 0xA0, RShift = 0xA1, LControl = 0xA2, RControl = 0xA3, LMenu = 0xA4, RMenu = 0xA5;
        public const int LWin = 0x5B, RWin = 0x5C;
        public const int F12 = 0x7B;

        public static bool IsModifier(int vk) => vk is Shift or Control or Menu
            or LShift or RShift or LControl or RControl or LMenu or RMenu or LWin or RWin;

        /// <summary>Ctrl/Shift/Alt/Win kiri-kanan disatukan menjadi versi kiri (untuk shortcut).</summary>
        public static int NormalizeModifier(int vk) => vk switch
        {
            Control or RControl => LControl,
            Shift or RShift => LShift,
            Menu or RMenu => LMenu,
            RWin => LWin,
            _ => vk,
        };

        /// <summary>Urutan tampil/kirim modifier: Ctrl, Shift, Alt, Win.</summary>
        public static int ModifierOrder(int vk) => NormalizeModifier(vk) switch
        {
            LControl => 0,
            LShift => 1,
            LMenu => 2,
            LWin => 3,
            _ => 9,
        };

        /// <summary>Tombol yang perlu flag "extended" saat dikirim lewat SendInput.</summary>
        public static bool IsExtended(int vk) => vk is
            0x21 or 0x22 or 0x23 or 0x24 or 0x25 or 0x26 or 0x27 or 0x28 // PgUp PgDn End Home panah
            or 0x2C or 0x2D or 0x2E                                     // PrtSc Insert Delete
            or 0x5B or 0x5C or 0x5D                                     // Win Win Menu
            or 0x6F or 0x90                                             // Num / , NumLock
            or RControl or RMenu
            or >= 0xA6 and <= 0xB7;                                     // browser & media
    }

    public static class InputNames
    {
        private static readonly Dictionary<int, string> KeyNames = BuildKeyNames();

        public static string Get(InputId id)
        {
            if (id.Kind == InputKind.Mouse)
            {
                return (MouseButton)id.Code switch
                {
                    MouseButton.Left => "Klik Kiri (LMB)",
                    MouseButton.Right => "Klik Kanan (RMB)",
                    MouseButton.Middle => "Klik Tengah (MMB)",
                    MouseButton.X1 => "Mouse Back (samping)",
                    MouseButton.X2 => "Mouse Forward (samping)",
                    MouseButton.WheelUp => "Scroll Atas",
                    MouseButton.WheelDown => "Scroll Bawah",
                    MouseButton.WheelLeft => "Scroll Kiri",
                    MouseButton.WheelRight => "Scroll Kanan",
                    _ => "Mouse " + id.Code,
                };
            }
            return KeyNames.TryGetValue(id.Code, out var n) ? n : "Key 0x" + id.Code.ToString("X2", CultureInfo.InvariantCulture);
        }

        /// <summary>Nama pendek untuk shortcut: "Ctrl + Shift + A".</summary>
        public static string ComboName(IReadOnlyList<InputId> keys)
        {
            if (keys.Count == 0) return "";
            return string.Join(" + ", keys.Select(ShortName));
        }

        private static string ShortModifier(int vk) => Vk.NormalizeModifier(vk) switch
        {
            Vk.LControl => "Ctrl",
            Vk.LShift => "Shift",
            Vk.LMenu => "Alt",
            Vk.LWin => "Win",
            _ => Get(InputId.Key(vk)),
        };

        public static string ShortName(InputId id) => id.IsModifier ? ShortModifier(id.Code) : id.Name;

        private static Dictionary<int, string> BuildKeyNames()
        {
            var d = new Dictionary<int, string>
            {
                [0x08] = "Backspace", [0x09] = "Tab", [0x0C] = "Clear", [0x0D] = "Enter",
                [0x10] = "Shift", [0x11] = "Ctrl", [0x12] = "Alt",
                [0x13] = "Pause", [0x14] = "Caps Lock", [0x1B] = "Esc", [0x20] = "Space",
                [0x21] = "Page Up", [0x22] = "Page Down", [0x23] = "End", [0x24] = "Home",
                [0x25] = "Panah Kiri", [0x26] = "Panah Atas", [0x27] = "Panah Kanan", [0x28] = "Panah Bawah",
                [0x2C] = "Print Screen", [0x2D] = "Insert", [0x2E] = "Delete",
                [0x5B] = "Win Kiri", [0x5C] = "Win Kanan", [0x5D] = "Menu",
                [0x5F] = "Sleep",
                [0x6A] = "Num *", [0x6B] = "Num +", [0x6C] = "Num Separator", [0x6D] = "Num -", [0x6E] = "Num .", [0x6F] = "Num /",
                [0x90] = "Num Lock", [0x91] = "Scroll Lock",
                [0xA0] = "Shift Kiri", [0xA1] = "Shift Kanan", [0xA2] = "Ctrl Kiri", [0xA3] = "Ctrl Kanan",
                [0xA4] = "Alt Kiri", [0xA5] = "Alt Kanan",
                [0xA6] = "Browser Back", [0xA7] = "Browser Forward", [0xA8] = "Browser Refresh", [0xA9] = "Browser Stop",
                [0xAA] = "Browser Search", [0xAB] = "Browser Favorites", [0xAC] = "Browser Home",
                [0xAD] = "Mute", [0xAE] = "Volume Turun", [0xAF] = "Volume Naik",
                [0xB0] = "Lagu Berikutnya", [0xB1] = "Lagu Sebelumnya", [0xB2] = "Stop Media", [0xB3] = "Play/Pause",
                [0xB4] = "Mail", [0xB5] = "Pilih Media", [0xB6] = "App 1", [0xB7] = "Kalkulator",
                [0xBA] = ";", [0xBB] = "=", [0xBC] = ",", [0xBD] = "-", [0xBE] = ".", [0xBF] = "/", [0xC0] = "`",
                [0xDB] = "[", [0xDC] = "\\", [0xDD] = "]", [0xDE] = "'", [0xE2] = "\\ (102)",
            };
            for (int i = 0; i <= 9; i++) d[0x30 + i] = i.ToString(CultureInfo.InvariantCulture);
            for (int i = 0; i < 26; i++) d[0x41 + i] = ((char)('A' + i)).ToString();
            for (int i = 0; i <= 9; i++) d[0x60 + i] = "Num " + i;
            for (int i = 1; i <= 24; i++) d[0x6F + i] = "F" + i;
            return d;
        }
    }
}
