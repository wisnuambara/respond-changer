using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using RespondChanger.Core;

namespace RespondChanger.UI
{
    /// <summary>Satu baris aplikasi di popup.</summary>
    public sealed class AppOption : INotifyPropertyChanged
    {
        private bool _isChecked;

        public AppOption(string name, string exe, string? path, ImageSource? icon)
        {
            Name = name;
            Exe = exe;
            Path = path;
            Icon = icon;
        }

        public string Name { get; }
        public string Exe { get; }
        public string? Path { get; }
        public ImageSource? Icon { get; }
        public bool HasIcon => Icon != null;
        public string Initial => Name.Length > 0 ? Name.Substring(0, 1).ToUpperInvariant() : "?";

        public bool IsChecked
        {
            get => _isChecked;
            set { if (_isChecked != value) { _isChecked = value; Notify(); } }
        }

        public AppRef ToRef() => new() { Exe = Exe, Name = Name, Path = Path };

        public event PropertyChangedEventHandler? PropertyChanged;
        private void Notify([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    }

    public sealed class ScopeChangeEventArgs : RoutedEventArgs
    {
        public ScopeChangeEventArgs(RoutedEvent e, object source, ScopeMode mode, IReadOnlyList<AppRef> apps) : base(e, source)
        {
            Mode = mode;
            Apps = apps;
        }
        public ScopeMode Mode { get; }
        public IReadOnlyList<AppRef> Apps { get; }
    }

    /// <summary>
    /// Tombol "Semua Aplikasi" dengan popup untuk memilih di aplikasi mana aturan berlaku.
    /// Tombol ini tidak mengubah nilainya sendiri: ia mengirim ScopeChangeRequested,
    /// lalu jendela utama yang memutuskan (cek bentrok) dan menyimpan.
    /// </summary>
    public partial class AppScopePicker : UserControl
    {
        private List<AppOption>? _options;

        public AppScopePicker()
        {
            InitializeComponent();
            UpdateLabel();
        }

        public static readonly DependencyProperty ModeProperty = DependencyProperty.Register(
            nameof(Mode), typeof(ScopeMode), typeof(AppScopePicker),
            new PropertyMetadata(ScopeMode.All, (d, _) => ((AppScopePicker)d).OnValueChanged()));

        public ScopeMode Mode
        {
            get => (ScopeMode)GetValue(ModeProperty);
            set => SetValue(ModeProperty, value);
        }

        public static readonly DependencyProperty AppsProperty = DependencyProperty.Register(
            nameof(Apps), typeof(IReadOnlyList<AppRef>), typeof(AppScopePicker),
            new PropertyMetadata(null, (d, _) => ((AppScopePicker)d).OnValueChanged()));

        public IReadOnlyList<AppRef>? Apps
        {
            get => (IReadOnlyList<AppRef>?)GetValue(AppsProperty);
            set => SetValue(AppsProperty, value);
        }

        private IReadOnlyList<AppRef> CurrentApps => Mode == ScopeMode.Selected ? (Apps ?? Array.Empty<AppRef>()) : Array.Empty<AppRef>();

        public static readonly RoutedEvent ScopeChangeRequestedEvent = EventManager.RegisterRoutedEvent(
            "ScopeChangeRequested", RoutingStrategy.Bubble, typeof(EventHandler<ScopeChangeEventArgs>), typeof(AppScopePicker));

        public event EventHandler<ScopeChangeEventArgs> ScopeChangeRequested
        {
            add => AddHandler(ScopeChangeRequestedEvent, value);
            remove => RemoveHandler(ScopeChangeRequestedEvent, value);
        }

        private void Request(ScopeMode mode, IReadOnlyList<AppRef> apps)
            => RaiseEvent(new ScopeChangeEventArgs(ScopeChangeRequestedEvent, this, mode, apps));

        // ------------------------------------------------------------------ tampilan tombol

        private void OnValueChanged()
        {
            UpdateLabel();
            SyncChecks();
        }

        private void UpdateLabel()
        {
            var apps = CurrentApps;
            var mode = Mode == ScopeMode.Selected && apps.Count == 0 ? ScopeMode.None : Mode;
            Label.Text = Mapping.ScopeText(mode, apps);
            System.Windows.Automation.AutomationProperties.SetName(Toggle, "Berlaku di: " + Label.Text);
            Label.Foreground = (Brush)FindResource(mode == ScopeMode.None ? "Faint" : "Ink");

            AllIcon.Visibility = mode == ScopeMode.All ? Visibility.Visible : Visibility.Collapsed;
            NoneIcon.Visibility = mode == ScopeMode.None ? Visibility.Visible : Visibility.Collapsed;
            var icon = mode == ScopeMode.Selected ? AppCatalog.GetIcon(apps[0].Path) : null;
            AppIcon.Source = icon;
            AppIcon.Visibility = icon != null ? Visibility.Visible : Visibility.Collapsed;

            ToolTip = mode == ScopeMode.Selected
                ? "Hanya berlaku di: " + string.Join(", ", apps.Select(a => a.Name))
                : mode == ScopeMode.All ? "Berlaku di semua aplikasi" : "Tidak berlaku di aplikasi mana pun";
        }

        private void SyncChecks()
        {
            AllCheck.Visibility = Mode == ScopeMode.All ? Visibility.Visible : Visibility.Collapsed;
            NoneCheck.Visibility = Mode != ScopeMode.All && CurrentApps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_options == null) return;
            var set = new HashSet<string>(CurrentApps.Select(a => a.Exe), StringComparer.OrdinalIgnoreCase);
            foreach (var o in _options) o.IsChecked = set.Contains(o.Exe);
        }

        // ------------------------------------------------------------------ popup

        private async void Pop_Opened(object? sender, EventArgs e)
        {
            // Supaya klik di tombol saat popup terbuka hanya menutupnya, tidak membuka lagi.
            Toggle.IsHitTestVisible = false;
            Search.Text = "";
            Scroller.ScrollToTop();
            _ = Dispatcher.BeginInvoke(new Action(() => Keyboard.Focus(Search)), DispatcherPriority.Input);

            if (_options == null)
            {
                ListInfo.Text = "Memuat daftar aplikasi…";
                ListInfo.Visibility = Visibility.Visible;
                var entries = await AppCatalog.LoadAsync();
                _options = entries.Select(a => new AppOption(a.Name, a.Exe, a.Path, a.Icon)).ToList();
            }

            // Aplikasi yang sudah dipilih tapi tidak ada di daftar (mis. dari file Import).
            foreach (var r in CurrentApps)
            {
                if (_options.All(o => o.Exe != r.Exe))
                    _options.Add(new AppOption(r.Name, r.Exe, r.Path, AppCatalog.GetIcon(r.Path)));
            }
            SyncChecks();

            // Yang dicentang di atas, sisanya urut abjad.
            _options = _options
                .OrderByDescending(o => o.IsChecked)
                .ThenBy(o => o.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            ApplyFilter();
        }

        private void Pop_Closed(object? sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(() => Toggle.IsHitTestVisible = true), DispatcherPriority.Input);
        }

        private void Search_TextChanged(object sender, TextChangedEventArgs e)
        {
            SearchHint.Visibility = string.IsNullOrEmpty(Search.Text) ? Visibility.Visible : Visibility.Collapsed;
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            if (_options == null) return;
            var q = Search.Text.Trim();
            var shown = q.Length == 0
                ? _options
                : _options.Where(o => o.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                                   || o.Exe.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
            AppList.ItemsSource = shown;
            if (shown.Count == 0)
            {
                ListInfo.Text = q.Length == 0
                    ? "Tidak ada aplikasi yang ditemukan."
                    : $"\"{q}\" tidak ditemukan.\nGunakan \"Pilih file .exe lain…\" di bawah.";
                ListInfo.Visibility = Visibility.Visible;
            }
            else
            {
                ListInfo.Visibility = Visibility.Collapsed;
            }
        }

        private void All_Click(object sender, RoutedEventArgs e)
        {
            Pop.IsOpen = false;
            Request(ScopeMode.All, Array.Empty<AppRef>());
        }

        private void None_Click(object sender, RoutedEventArgs e)
        {
            Pop.IsOpen = false;
            Request(ScopeMode.None, Array.Empty<AppRef>());
        }

        private void App_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not AppOption opt) return;
            var list = CurrentApps.ToList();
            var existing = list.FirstOrDefault(a => a.Exe == opt.Exe);
            if (existing != null) list.Remove(existing);
            else list.Add(opt.ToRef());
            Request(list.Count > 0 ? ScopeMode.Selected : ScopeMode.None, list);
        }

        private void Browse_Click(object sender, RoutedEventArgs e)
        {
            Pop.IsOpen = false;
            var dlg = new OpenFileDialog
            {
                Title = "Pilih aplikasi (.exe)",
                Filter = "Aplikasi (*.exe)|*.exe",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;

            var path = dlg.FileName;
            var exe = AppRef.NormalizeExe(path);
            var name = AppCatalog.DisplayName(path);
            if (_options != null && _options.All(o => o.Exe != exe))
                _options.Insert(0, new AppOption(name, exe, path, AppCatalog.GetIcon(path)));

            var list = CurrentApps.Where(a => a.Exe != exe).ToList();
            list.Add(new AppRef { Exe = exe, Name = name, Path = path });
            Request(ScopeMode.Selected, list);
        }
    }
}
