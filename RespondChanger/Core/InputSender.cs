using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using static RespondChanger.Core.Native;

namespace RespondChanger.Core
{
    /// <summary>Mengirim input buatan ke Windows lewat SendInput.</summary>
    internal static class InputSender
    {
        /// <summary>Penanda input milik aplikasi ini, supaya hook tidak memprosesnya lagi.</summary>
        public static readonly IntPtr Marker = new(0x52434847); // "RCHG"

        private static readonly int InputSize = Marshal.SizeOf<INPUT>();

        public static void Down(InputId id) => Send(new List<INPUT> { Make(id, true) });

        public static void Up(InputId id)
        {
            if (id.IsWheel) return;
            Send(new List<INPUT> { Make(id, false) });
        }

        /// <summary>Tekan lalu lepas (atau satu langkah scroll).</summary>
        public static void Tap(InputId id)
        {
            var list = new List<INPUT> { Make(id, true) };
            if (!id.IsWheel) list.Add(Make(id, false));
            Send(list);
        }

        /// <summary>Kirim shortcut: tekan semua berurutan, lalu lepas dari belakang.</summary>
        public static void Combo(IReadOnlyList<InputId> keys)
        {
            var list = new List<INPUT>(keys.Count * 2);
            foreach (var k in keys) list.Add(Make(k, true));
            for (int i = keys.Count - 1; i >= 0; i--)
                if (!keys[i].IsWheel) list.Add(Make(keys[i], false));
            Send(list);
        }

        private static void Send(List<INPUT> list)
        {
            if (list.Count == 0) return;
            SendInput((uint)list.Count, list.ToArray(), InputSize);
        }

        private static INPUT Make(InputId id, bool down)
        {
            var input = new INPUT();
            if (id.Kind == InputKind.Key)
            {
                input.type = INPUT_KEYBOARD;
                uint flags = down ? 0 : KEYEVENTF_KEYUP;
                if (Vk.IsExtended(id.Code)) flags |= KEYEVENTF_EXTENDEDKEY;
                input.U.ki = new KEYBDINPUT
                {
                    wVk = (ushort)id.Code,
                    wScan = (ushort)MapVirtualKey((uint)id.Code, MAPVK_VK_TO_VSC),
                    dwFlags = flags,
                    dwExtraInfo = Marker,
                };
                return input;
            }

            input.type = INPUT_MOUSE;
            uint mFlags = 0, data = 0;
            switch ((MouseButton)id.Code)
            {
                case MouseButton.Left: mFlags = down ? MOUSEEVENTF_LEFTDOWN : MOUSEEVENTF_LEFTUP; break;
                case MouseButton.Right: mFlags = down ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_RIGHTUP; break;
                case MouseButton.Middle: mFlags = down ? MOUSEEVENTF_MIDDLEDOWN : MOUSEEVENTF_MIDDLEUP; break;
                case MouseButton.X1: mFlags = down ? MOUSEEVENTF_XDOWN : MOUSEEVENTF_XUP; data = XBUTTON1; break;
                case MouseButton.X2: mFlags = down ? MOUSEEVENTF_XDOWN : MOUSEEVENTF_XUP; data = XBUTTON2; break;
                case MouseButton.WheelUp: mFlags = MOUSEEVENTF_WHEEL; data = unchecked((uint)WHEEL_DELTA); break;
                case MouseButton.WheelDown: mFlags = MOUSEEVENTF_WHEEL; data = unchecked((uint)-WHEEL_DELTA); break;
                case MouseButton.WheelRight: mFlags = MOUSEEVENTF_HWHEEL; data = unchecked((uint)WHEEL_DELTA); break;
                case MouseButton.WheelLeft: mFlags = MOUSEEVENTF_HWHEEL; data = unchecked((uint)-WHEEL_DELTA); break;
            }
            input.U.mi = new MOUSEINPUT { dwFlags = mFlags, mouseData = data, dwExtraInfo = Marker };
            return input;
        }
    }
}
