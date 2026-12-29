using System;
using System.Linq;
using System.Threading;
using System.Windows;
using RespondChanger.Core;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace RespondChanger
{
    public partial class App : Application
    {
        private const string MutexName = "RespondChanger.SingleInstance";
        private const string ShowEventName = "RespondChanger.ShowWindow";

        public static InputEngine Engine { get; private set; } = null!;
        public static AppConfig Config { get; private set; } = null!;

        /// <summary>Status ON/OFF berubah (dari mana pun).</summary>
        public static event Action? EnabledChanged;

        private static App Instance => (App)Current;

        private Mutex? _mutex;
        private bool _ownsMutex;
        private EventWaitHandle? _showEvent;
        private Forms.NotifyIcon? _tray;
        private Forms.ToolStripMenuItem? _trayToggle;
        private Drawing.Icon? _iconOn, _iconOff;
        private MainWindow? _main;
        private bool _hiddenTipShown;

        public static bool IsExiting { get; private set; }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            bool minimized = e.Args.Contains(SystemHelper.MinimizedArg);
            bool wait = e.Args.Contains(SystemHelper.WaitArg);

            if (!AcquireSingleInstance(wait))
            {
                try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch { }
                Shutdown();
                return;
            }

            DispatcherUnhandledException += (_, args) =>
            {
                MessageBox.Show("Terjadi kesalahan:\n\n" + args.Exception.Message, "Respond Changer",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                args.Handled = true;
            };

            Config = ConfigStore.Load();
            Engine = new InputEngine { Enabled = Config.Enabled };
            Engine.SetMappings(Config.Mappings);
            try
            {
                Engine.Start();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Respond Changer", MessageBoxButton.OK, MessageBoxImage.Error);
                ExitApp();
                return;
            }
            Engine.EnabledChangedByHotkey += on =>
            {
                ApplyEnabled(on);
                _tray?.ShowBalloonTip(1500, "Respond Changer",
                    on ? "Aktif kembali. Aturan berjalan." : "Dimatikan sementara. Semua tombol normal.",
                    Forms.ToolTipIcon.None);
            };

            ListenForShowRequests();
            CreateTray();

            _main = new MainWindow();
            if (!minimized) _main.Show();
        }

        private bool AcquireSingleInstance(bool wait)
        {
            try
            {
                _mutex = new Mutex(false, MutexName);
                try
                {
                    _ownsMutex = _mutex.WaitOne(wait ? 6000 : 0);
                }
                catch (AbandonedMutexException)
                {
                    _ownsMutex = true;
                }
                return _ownsMutex;
            }
            catch (UnauthorizedAccessException)
            {
                // Instance lain berjalan sebagai Administrator.
                return false;
            }
        }

        private void ListenForShowRequests()
        {
            try
            {
                _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            }
            catch
            {
                return;
            }
            var t = new Thread(() =>
            {
                while (_showEvent.WaitOne())
                {
                    if (IsExiting) return;
                    Dispatcher.BeginInvoke(new Action(ShowMainWindow));
                }
            })
            { IsBackground = true, Name = "RespondChanger.ShowListener" };
            t.Start();
        }

        // ------------------------------------------------------------------ tray

        private void CreateTray()
        {
            _iconOn = LoadIcon("Assets/app.ico");
            _iconOff = LoadIcon("Assets/app_off.ico");

            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Buka Respond Changer", null, (_, _) => ShowMainWindow());
            _trayToggle = new Forms.ToolStripMenuItem("Aktif", null, (_, _) => SetEnabled(!Config.Enabled));
            menu.Items.Add(_trayToggle);
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Keluar", null, (_, _) => ExitApp());

            _tray = new Forms.NotifyIcon
            {
                ContextMenuStrip = menu,
                Visible = true,
            };
            _tray.MouseClick += (_, a) =>
            {
                if (a.Button == Forms.MouseButtons.Left) ShowMainWindow();
            };
            UpdateTray();
        }

        private static Drawing.Icon LoadIcon(string path)
        {
            var res = GetResourceStream(new Uri("pack://application:,,,/" + path));
            using var s = res!.Stream;
            return new Drawing.Icon(s, Forms.SystemInformation.SmallIconSize);
        }

        private void UpdateTray()
        {
            if (_tray == null) return;
            bool on = Config.Enabled;
            _tray.Icon = on ? _iconOn : _iconOff;
            _tray.Text = on ? "Respond Changer — Aktif" : "Respond Changer — Nonaktif";
            if (_trayToggle != null) _trayToggle.Checked = on;
        }

        public static void ShowMainWindow()
        {
            var w = Instance._main;
            if (w == null) return;
            w.Show();
            if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
            w.Activate();
            w.Topmost = true;
            w.Topmost = false;
        }

        /// <summary>Dipanggil saat jendela ditutup (disembunyikan ke tray).</summary>
        public static void NotifyHiddenToTray()
        {
            var app = Instance;
            if (app._hiddenTipShown || app._tray == null) return;
            app._hiddenTipShown = true;
            app._tray.ShowBalloonTip(2500, "Respond Changer masih berjalan",
                "Aturan tetap aktif. Klik ikon di tray untuk membuka, klik kanan untuk keluar.", Forms.ToolTipIcon.Info);
        }

        // ------------------------------------------------------------------ status & simpan

        public static void SetEnabled(bool on)
        {
            Engine.Enabled = on;
            Instance.ApplyEnabled(on);
        }

        private void ApplyEnabled(bool on)
        {
            Config.Enabled = on;
            TrySave();
            UpdateTray();
            EnabledChanged?.Invoke();
        }

        /// <summary>Simpan konfigurasi dan terapkan aturan ke mesin input.</summary>
        public static void SaveAndApply()
        {
            Engine.SetMappings(Config.Mappings);
            TrySave();
        }

        private static void TrySave()
        {
            try
            {
                ConfigStore.Save(Config);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Gagal menyimpan pengaturan:\n" + ex.Message, "Respond Changer",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        public static void ExitApp()
        {
            var app = Instance;
            IsExiting = true;
            if (app._tray != null)
            {
                app._tray.Visible = false;
                app._tray.Dispose();
                app._tray = null;
            }
            Engine?.Dispose();
            if (app._ownsMutex)
            {
                try { app._mutex?.ReleaseMutex(); } catch { }
                app._ownsMutex = false;
            }
            app._mutex?.Dispose();
            app._showEvent?.Set(); // hentikan thread listener
            app.Shutdown();
        }
    }
}
