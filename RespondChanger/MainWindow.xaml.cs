using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using RespondChanger.Core;
using RespondChanger.UI;

namespace RespondChanger
{
    public partial class MainWindow : Window
    {
        private readonly ObservableCollection<MappingItem> _remaps = new();
        private readonly ObservableCollection<MappingItem> _shortcuts = new();
        private bool _loading;

        public MainWindow()
        {
            InitializeComponent();

            HotkeyText.Text = "Darurat ON/OFF: " + InputEngine.EmergencyHotkeyText;
            RemapList.ItemsSource = _remaps;
            ShortcutList.ItemsSource = _shortcuts;
            LoadItems();

            AddHandler(CaptureBox.CapturedEvent, new EventHandler<CapturedEventArgs>(OnCaptured));
            AddHandler(AppScopePicker.ScopeChangeRequestedEvent, new EventHandler<ScopeChangeEventArgs>(OnScopeChangeRequested));
            AppCatalog.Preload();
            App.EnabledChanged += RefreshStatus;
            App.Engine.InputSeen += id =>
            {
                if (IsVisible) LastInput.Text = id.Name;
            };

            _loading = true;
            try { StartupCheck.IsChecked = SystemHelper.IsStartupEnabled(); } catch { }
            _loading = false;

            bool admin = SystemHelper.IsAdmin();
            AdminButton.Visibility = admin ? Visibility.Collapsed : Visibility.Visible;
            if (admin) Title = "Respond Changer (Administrator)";

            RefreshStatus();
        }

        // ------------------------------------------------------------------ daftar aturan

        private void LoadItems()
        {
            _remaps.Clear();
            _shortcuts.Clear();
            foreach (var m in App.Config.Mappings) AddItemToList(m);
            UpdateCounts();
        }

        private void AddItemToList(Mapping m)
        {
            var item = new MappingItem(m);
            item.Changed += _ => App.SaveAndApply();
            (m.Type == MappingType.Remap ? _remaps : _shortcuts).Add(item);
        }

        private void UpdateCounts()
        {
            RemapCount.Text = $"Aturan ({_remaps.Count})";
            ShortcutCount.Text = $"Aturan ({_shortcuts.Count})";
            RemapEmpty.Visibility = _remaps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ShortcutEmpty.Visibility = _shortcuts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private IEnumerable<MappingItem> AllItems => _remaps.Concat(_shortcuts);

        private void RemoveItem(MappingItem item)
        {
            App.Config.Mappings.Remove(item.Model);
            _remaps.Remove(item);
            _shortcuts.Remove(item);
        }

        /// <summary>
        /// Cek apakah aturan kandidat bentrok dengan aturan lain (tombol sama, aplikasi tumpang tindih).
        /// Mengembalikan false jika user membatalkan.
        /// </summary>
        private bool ResolveConflict(Mapping candidate, MappingItem? except)
        {
            var others = AllItems.Where(i => i != except && Mapping.Conflicts(i.Model, candidate)).ToList();
            if (others.Count == 0) return true;
            var list = string.Join("\n", others.Select(o => "    " + o.Describe()));
            var r = MessageBox.Show(this,
                $"Tombol \"{candidate.Trigger.Name}\" sudah dipakai di aplikasi yang sama oleh aturan lain:\n\n{list}\n\n" +
                "Ganti aturan lama itu dengan yang baru?\n\n" +
                "Tip: satu tombol boleh punya fungsi berbeda di tiap aplikasi. Aturan untuk aplikasi tertentu " +
                "didahulukan daripada aturan \"Semua Aplikasi\".",
                "Tombol sudah dipakai", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) return false;
            foreach (var o in others) RemoveItem(o);
            return true;
        }

        private void OnScopeChangeRequested(object? sender, ScopeChangeEventArgs e)
        {
            if (e.OriginalSource is not AppScopePicker picker) return;

            // Pilihan di area "Tambah aturan baru": cukup simpan di tombolnya.
            if (picker == RemapScope || picker == ShortcutScope)
            {
                picker.Mode = e.Mode;
                picker.Apps = e.Apps.ToList();
                return;
            }

            if (picker.DataContext is not MappingItem item) return;
            var candidate = item.Model.Clone();
            candidate.Scope = e.Mode;
            candidate.Apps = e.Apps.ToList();
            if (!ResolveConflict(candidate, item)) return;
            item.SetScope(e.Mode, e.Apps);
            UpdateCounts();
        }

        private bool ConfirmRiskyTrigger(InputId trigger)
        {
            if (trigger != InputId.Mouse(MouseButton.Left) && trigger != InputId.Mouse(MouseButton.Right)) return true;
            var r = MessageBox.Show(this,
                $"Anda akan mengubah fungsi \"{trigger.Name}\". Mouse bisa jadi sulit dipakai.\n\n" +
                $"Jika terjadi masalah, tekan {InputEngine.EmergencyHotkeyText} untuk mematikan Respond Changer sementara.\n\nLanjutkan?",
                "Perhatian", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
            return r == MessageBoxResult.OK;
        }

        private void OnCaptured(object? sender, CapturedEventArgs e)
        {
            if (e.OriginalSource is not CaptureBox box || e.Value.Count == 0) return;

            // Kolom di area "Tambah aturan baru"
            if (box == RemapTrigger || box == RemapTarget || box == ShortcutTrigger || box == ShortcutTarget)
            {
                box.Value = e.Value;
                return;
            }

            // Kolom di baris aturan yang sudah ada
            if (box.DataContext is not MappingItem item) return;
            if ((box.Tag as string) == "trigger")
            {
                var id = e.Value[0];
                if (id == item.Model.Trigger) return;
                var candidate = item.Model.Clone();
                candidate.Trigger = id;
                if (!ConfirmRiskyTrigger(id) || !ResolveConflict(candidate, item)) return;
                item.SetTrigger(id);
            }
            else
            {
                item.SetTarget(item.IsShortcut ? e.Value : new[] { e.Value[0] });
            }
            UpdateCounts();
        }

        private void AddRemap_Click(object sender, RoutedEventArgs e) => AddRule(MappingType.Remap, RemapTrigger, RemapTarget, RemapScope);

        private void AddShortcut_Click(object sender, RoutedEventArgs e) => AddRule(MappingType.Shortcut, ShortcutTrigger, ShortcutTarget, ShortcutScope);

        private void AddRule(MappingType type, CaptureBox triggerBox, CaptureBox targetBox, AppScopePicker scopeBox)
        {
            var trig = triggerBox.Value;
            var target = targetBox.Value;
            if (trig == null || trig.Count == 0 || target == null || target.Count == 0)
            {
                MessageBox.Show(this, "Isi dulu kedua kolom: klik kolomnya, lalu tekan tombol yang diinginkan.",
                    "Belum lengkap", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var trigger = trig[0];
            if (type == MappingType.Remap && target[0] == trigger)
            {
                MessageBox.Show(this, "Tombol asli dan penggantinya sama, jadi tidak ada yang berubah.",
                    "Respond Changer", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var scope = scopeBox.Mode;
            var apps = scope == ScopeMode.Selected ? (scopeBox.Apps ?? Array.Empty<AppRef>()).ToList() : new List<AppRef>();
            var m = new Mapping
            {
                Type = type,
                Trigger = trigger,
                Target = type == MappingType.Remap ? new List<InputId> { target[0] } : target.ToList(),
                Scope = scope,
                Apps = apps,
            };
            if (!ConfirmRiskyTrigger(trigger) || !ResolveConflict(m, null)) return;
            App.Config.Mappings.Add(m);
            AddItemToList(m);
            App.SaveAndApply();

            triggerBox.Value = null;
            targetBox.Value = null;
            scopeBox.Mode = ScopeMode.All;
            scopeBox.Apps = null;
            UpdateCounts();
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not MappingItem item) return;
            RemoveItem(item);
            App.SaveAndApply();
            UpdateCounts();
        }

        // ------------------------------------------------------------------ status ON/OFF

        private void RefreshStatus()
        {
            _loading = true;
            bool on = App.Config.Enabled;
            MasterSwitch.IsChecked = on;
            StatusText.Text = on ? "Aktif" : "Nonaktif";
            StatusText.Foreground = (Brush)FindResource(on ? "Ok" : "Sub");
            StatusPill.Background = on ? (Brush)FindResource("OkSoft") : new SolidColorBrush(Color.FromRgb(0xE9, 0xEB, 0xF2));
            _loading = false;
        }

        private void MasterSwitch_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            App.SetEnabled(MasterSwitch.IsChecked == true);
        }

        // ------------------------------------------------------------------ footer

        private void Startup_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            try
            {
                SystemHelper.SetStartup(StartupCheck.IsChecked == true);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Gagal mengubah pengaturan startup:\n" + ex.Message, "Respond Changer",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void Admin_Click(object sender, RoutedEventArgs e)
        {
            if (SystemHelper.RestartAsAdmin()) App.ExitApp();
        }

        private void Export_Click(object sender, RoutedEventArgs e)
        {
            if (App.Config.Mappings.Count == 0)
            {
                MessageBox.Show(this, "Belum ada aturan untuk di-export.", "Export", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var dlg = new SaveFileDialog
            {
                Title = "Export aturan",
                FileName = "respond-changer-aturan.json",
                Filter = "Aturan Respond Changer (*.json)|*.json",
            };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                ConfigStore.Write(dlg.FileName, App.Config);
                MessageBox.Show(this, $"{App.Config.Mappings.Count} aturan disimpan ke:\n{dlg.FileName}\n\nFile ini bisa dikirim ke orang lain lalu di-Import.",
                    "Export berhasil", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Gagal export:\n" + ex.Message, "Export", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void Import_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "Import aturan",
                Filter = "Aturan Respond Changer (*.json)|*.json|Semua file (*.*)|*.*",
            };
            if (dlg.ShowDialog(this) != true) return;

            AppConfig imported;
            try
            {
                imported = ConfigStore.Read(dlg.FileName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "File tidak bisa dibaca sebagai aturan Respond Changer.\n\n" + ex.Message,
                    "Import gagal", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (imported.Mappings.Count == 0)
            {
                MessageBox.Show(this, "File ini tidak berisi aturan.", "Import", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var choice = MessageBoxResult.No;
            if (App.Config.Mappings.Count > 0)
            {
                choice = MessageBox.Show(this,
                    $"File berisi {imported.Mappings.Count} aturan.\n\n" +
                    "Yes  = ganti semua aturan sekarang\nNo   = gabungkan (tombol yang bentrok dilewati)\nCancel = batal",
                    "Import aturan", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (choice == MessageBoxResult.Cancel) return;
            }

            if (choice == MessageBoxResult.Yes) App.Config.Mappings.Clear();

            int added = 0, skipped = 0;
            foreach (var m in imported.Mappings)
            {
                if (App.Config.Mappings.Any(x => Mapping.Conflicts(x, m))) { skipped++; continue; }
                m.Id = Guid.NewGuid();
                App.Config.Mappings.Add(m);
                added++;
            }
            App.SaveAndApply();
            LoadItems();

            MessageBox.Show(this,
                $"{added} aturan ditambahkan." + (skipped > 0 ? $"\n{skipped} dilewati karena tombolnya sudah dipakai." : ""),
                "Import berhasil", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // ------------------------------------------------------------------ jendela

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!App.IsExiting)
            {
                e.Cancel = true;
                Hide();
                App.NotifyHiddenToTray();
            }
            base.OnClosing(e);
        }
    }
}
