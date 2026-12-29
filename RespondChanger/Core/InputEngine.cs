using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using static RespondChanger.Core.Native;

namespace RespondChanger.Core
{
    /// <summary>
    /// Membaca semua input keyboard &amp; mouse (low-level hook di thread tersendiri),
    /// lalu menahan input asli dan mengirim penggantinya sesuai aturan.
    /// </summary>
    public sealed class InputEngine : IDisposable
    {
        /// <summary>Tombol darurat ON/OFF: Ctrl + Alt + F12.</summary>
        public const string EmergencyHotkeyText = "Ctrl + Alt + F12";

        private readonly LowLevelProc _kbProc;
        private readonly LowLevelProc _msProc;
        private IntPtr _kbHook, _msHook;
        private Thread? _thread;
        private uint _threadId;
        private SynchronizationContext? _ui;

        private volatile bool _enabled = true;
        private volatile Dictionary<InputId, Rule[]> _mappings = new();

        /// <summary>Aturan siap pakai: salinan Mapping + daftar exe untuk dicocokkan.</summary>
        private sealed class Rule
        {
            public Rule(Mapping m)
            {
                M = m;
                Exes = m.Scope == ScopeMode.Selected
                    ? new HashSet<string>(m.Apps.Select(a => a.Exe), StringComparer.OrdinalIgnoreCase)
                    : null;
            }
            public Mapping M { get; }
            /// <summary>null = semua aplikasi.</summary>
            public HashSet<string>? Exes { get; }
        }

        // Hanya diakses dari thread hook.
        private readonly Dictionary<InputId, Mapping> _active = new();
        private readonly HashSet<InputId> _swallowUps = new();

        private readonly object _captureLock = new();
        private CaptureSession? _capture;

        /// <summary>Dipanggil di thread UI setiap ada tombol yang ditekan.</summary>
        public event Action<InputId>? InputSeen;

        /// <summary>Dipanggil di thread UI saat status ON/OFF berubah lewat tombol darurat.</summary>
        public event Action<bool>? EnabledChangedByHotkey;

        public InputEngine()
        {
            _kbProc = KeyboardProc;
            _msProc = MouseProc;
        }

        public bool Enabled
        {
            get => _enabled;
            set => _enabled = value;
        }

        public void SetMappings(IEnumerable<Mapping> mappings)
        {
            var d = new Dictionary<InputId, Rule[]>();
            foreach (var g in mappings
                .Where(m => m.Enabled && m.IsValid && m.EffectiveScope != ScopeMode.None)
                .GroupBy(m => m.Trigger))
            {
                // Aturan untuk aplikasi tertentu didahulukan daripada "Semua Aplikasi".
                d[g.Key] = g.Select(m => new Rule(m.Clone()))
                            .OrderBy(r => r.Exes == null ? 1 : 0)
                            .ToArray();
            }
            _mappings = d;
        }

        /// <summary>Pilih aturan yang berlaku untuk tombol ini di aplikasi yang sedang aktif.</summary>
        private Mapping? Resolve(InputId id)
        {
            if (!_mappings.TryGetValue(id, out var rules)) return null;
            string? exe = null;
            foreach (var r in rules)
            {
                if (r.Exes == null) return r.M;
                exe ??= ForegroundApp.GetExe();
                if (r.Exes.Contains(exe)) return r.M;
            }
            return null;
        }

        // ------------------------------------------------------------------ hook thread

        public void Start()
        {
            if (_thread != null) return;
            _ui = SynchronizationContext.Current;
            using var started = new ManualResetEventSlim();
            _thread = new Thread(() => HookThread(started))
            {
                IsBackground = true,
                Name = "RespondChanger.Hook",
                Priority = ThreadPriority.Highest,
            };
            _thread.Start();
            started.Wait();
            if (_kbHook == IntPtr.Zero || _msHook == IntPtr.Zero)
                throw new InvalidOperationException("Gagal memasang pembaca input (hook) Windows.");
        }

        private void HookThread(ManualResetEventSlim started)
        {
            _threadId = GetCurrentThreadId();
            var hMod = GetModuleHandle(null);
            _kbHook = SetWindowsHookEx(WH_KEYBOARD_LL, _kbProc, hMod, 0);
            _msHook = SetWindowsHookEx(WH_MOUSE_LL, _msProc, hMod, 0);
            started.Set();

            while (GetMessage(out _, IntPtr.Zero, 0, 0) > 0) { }

            if (_kbHook != IntPtr.Zero) UnhookWindowsHookEx(_kbHook);
            if (_msHook != IntPtr.Zero) UnhookWindowsHookEx(_msHook);
            _kbHook = _msHook = IntPtr.Zero;
        }

        public void Dispose()
        {
            if (_thread == null) return;
            PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            _thread.Join(1500);
            _thread = null;
        }

        private IntPtr KeyboardProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                if (k.dwExtraInfo != InputSender.Marker && k.vkCode is > 0 and < 0xE7)
                {
                    int msg = (int)wParam;
                    bool down = msg is WM_KEYDOWN or WM_SYSKEYDOWN;
                    bool up = msg is WM_KEYUP or WM_SYSKEYUP;
                    if (down || up)
                    {
                        try
                        {
                            if (Handle(InputId.Key((int)k.vkCode), down, false)) return (IntPtr)1;
                        }
                        catch { /* jangan sampai input macet karena error */ }
                    }
                }
            }
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        private IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            int msg = (int)wParam;
            if (nCode >= 0 && msg != WM_MOUSEMOVE)
            {
                var m = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                if (m.dwExtraInfo != InputSender.Marker)
                {
                    MouseButton? btn = null;
                    bool down = false, tap = false;
                    switch (msg)
                    {
                        case WM_LBUTTONDOWN: btn = MouseButton.Left; down = true; break;
                        case WM_LBUTTONUP: btn = MouseButton.Left; break;
                        case WM_RBUTTONDOWN: btn = MouseButton.Right; down = true; break;
                        case WM_RBUTTONUP: btn = MouseButton.Right; break;
                        case WM_MBUTTONDOWN: btn = MouseButton.Middle; down = true; break;
                        case WM_MBUTTONUP: btn = MouseButton.Middle; break;
                        case WM_XBUTTONDOWN:
                        case WM_XBUTTONUP:
                            uint x = m.mouseData >> 16;
                            btn = x == XBUTTON1 ? MouseButton.X1 : x == XBUTTON2 ? MouseButton.X2 : null;
                            down = msg == WM_XBUTTONDOWN;
                            break;
                        case WM_MOUSEWHEEL:
                        case WM_MOUSEHWHEEL:
                            short delta = unchecked((short)(m.mouseData >> 16));
                            if (delta != 0)
                            {
                                btn = msg == WM_MOUSEWHEEL
                                    ? (delta > 0 ? MouseButton.WheelUp : MouseButton.WheelDown)
                                    : (delta > 0 ? MouseButton.WheelRight : MouseButton.WheelLeft);
                                down = true;
                                tap = true;
                            }
                            break;
                    }
                    if (btn != null)
                    {
                        try
                        {
                            if (Handle(InputId.Mouse(btn.Value), down, tap)) return (IntPtr)1;
                        }
                        catch { }
                    }
                }
            }
            return CallNextHookEx(_msHook, nCode, wParam, lParam);
        }

        // ------------------------------------------------------------------ logika utama

        /// <returns>true jika input asli harus ditahan (tidak diteruskan ke aplikasi).</returns>
        private bool Handle(InputId id, bool down, bool tap)
        {
            lock (_captureLock)
            {
                if (_capture != null) return HandleCapture(_capture, id, down, tap);
            }

            if (!down)
            {
                if (_swallowUps.Remove(id)) return true;
                if (_active.Remove(id, out var held))
                {
                    if (held.Type == MappingType.Remap && !held.Target[0].IsWheel)
                        InputSender.Up(held.Target[0]);
                    return true;
                }
                return false;
            }

            Post(() => InputSeen?.Invoke(id));

            // Tombol darurat ON/OFF selalu aktif.
            if (id == InputId.Key(Vk.F12) && IsDown(Vk.Control) && IsDown(Vk.Menu))
            {
                bool now = !_enabled;
                _enabled = now;
                _swallowUps.Add(id);
                Post(() => EnabledChangedByHotkey?.Invoke(now));
                return true;
            }

            if (!_enabled) return false;

            // Saat tombol ditahan (auto-repeat), tetap pakai aturan yang dipilih saat pertama ditekan.
            bool repeat = _active.TryGetValue(id, out var map);
            if (!repeat) map = Resolve(id);
            if (map == null) return false;

            if (map.Type == MappingType.Shortcut)
            {
                if (!repeat) InputSender.Combo(map.Target);
                if (!tap) _active[id] = map;
                return true;
            }

            // Remap
            var target = map.Target[0];
            if (tap)
            {
                InputSender.Tap(target);
                return true;
            }
            if (target.IsWheel || target.Kind == InputKind.Key || !repeat)
                InputSender.Down(target); // tombol keyboard boleh "auto-repeat" saat ditahan
            _active[id] = map;
            return true;
        }

        private void Post(Action a)
        {
            var ui = _ui;
            if (ui != null) ui.Post(_ => a(), null); else a();
        }

        // ------------------------------------------------------------------ mode rekam tombol

        private sealed class CaptureSession
        {
            public bool Combo;
            public Action<IReadOnlyList<InputId>>? OnProgress;
            public Action<IReadOnlyList<InputId>>? OnDone;
            public readonly List<InputId> Mods = new();
            public readonly HashSet<InputId> HeldMods = new();
        }

        /// <summary>
        /// Mulai merekam tombol berikutnya. Selama merekam, semua input ditahan.
        /// combo=false: satu tombol saja. combo=true: shortcut (Ctrl/Shift/Alt/Win + tombol).
        /// Callback dipanggil di thread UI.
        /// </summary>
        public void BeginCapture(bool combo, Action<IReadOnlyList<InputId>> onProgress, Action<IReadOnlyList<InputId>> onDone)
        {
            lock (_captureLock)
            {
                _capture = new CaptureSession { Combo = combo, OnProgress = onProgress, OnDone = onDone };
            }
        }

        public void CancelCapture()
        {
            lock (_captureLock) _capture = null;
        }

        public bool IsCapturing
        {
            get { lock (_captureLock) return _capture != null; }
        }

        private bool HandleCapture(CaptureSession c, InputId id, bool down, bool tap)
        {
            if (!down)
            {
                // Lepasnya tombol yang ditekan sebelum merekam: biarkan lewat agar tidak "nyangkut".
                if (!_swallowUps.Remove(id)) return false;
                if (c.Combo && c.HeldMods.Remove(id) && c.HeldMods.Count == 0 && c.Mods.Count > 0)
                    Finish(c, c.Mods.ToList()); // hanya modifier, mis. "Win"
                return true;
            }

            if (!c.Combo)
            {
                if (!tap) _swallowUps.Add(id);
                Finish(c, new List<InputId> { id });
                return true;
            }

            if (id.IsModifier)
            {
                var norm = InputId.Key(Vk.NormalizeModifier(id.Code));
                if (!c.Mods.Contains(norm))
                {
                    c.Mods.Add(norm);
                    c.Mods.Sort((a, b) => Vk.ModifierOrder(a.Code).CompareTo(Vk.ModifierOrder(b.Code)));
                    var snapshot = c.Mods.ToList();
                    var cb = c.OnProgress;
                    Post(() => cb?.Invoke(snapshot));
                }
                c.HeldMods.Add(id);
                _swallowUps.Add(id);
                return true;
            }

            if (!tap) _swallowUps.Add(id);
            var result = c.Mods.ToList();
            result.Add(id);
            Finish(c, result);
            return true;
        }

        private void Finish(CaptureSession c, List<InputId> result)
        {
            // Dipanggil di dalam lock _captureLock.
            if (_capture == c) _capture = null;
            var cb = c.OnDone;
            Post(() => cb?.Invoke(result));
        }
    }
}
