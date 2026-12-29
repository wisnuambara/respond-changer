using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using RespondChanger.Core;

namespace RespondChanger.UI
{
    public enum CaptureState { Empty, Value, Capturing }

    public sealed class CapturedEventArgs : RoutedEventArgs
    {
        public CapturedEventArgs(RoutedEvent e, object source, IReadOnlyList<InputId> value) : base(e, source) => Value = value;
        public IReadOnlyList<InputId> Value { get; }
    }

    /// <summary>
    /// Kolom perekam tombol. Klik, lalu tekan tombol keyboard / mouse apa saja.
    /// </summary>
    public sealed class CaptureBox : Button
    {
        private static CaptureBox? _current;
        private readonly DispatcherTimer _timeout;

        static CaptureBox()
        {
            FocusableProperty.OverrideMetadata(typeof(CaptureBox), new FrameworkPropertyMetadata(false));
        }

        public CaptureBox()
        {
            _timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            _timeout.Tick += (_, _) => StopCapture();
            UpdateDisplay();
        }

        public static readonly RoutedEvent CapturedEvent = EventManager.RegisterRoutedEvent(
            nameof(Captured), RoutingStrategy.Bubble, typeof(EventHandler<CapturedEventArgs>), typeof(CaptureBox));

        public event EventHandler<CapturedEventArgs> Captured
        {
            add => AddHandler(CapturedEvent, value);
            remove => RemoveHandler(CapturedEvent, value);
        }

        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
            nameof(Value), typeof(IReadOnlyList<InputId>), typeof(CaptureBox),
            new PropertyMetadata(null, (d, _) => ((CaptureBox)d).UpdateDisplay()));

        public IReadOnlyList<InputId>? Value
        {
            get => (IReadOnlyList<InputId>?)GetValue(ValueProperty);
            set => SetValue(ValueProperty, value);
        }

        public static readonly DependencyProperty ComboModeProperty = DependencyProperty.Register(
            nameof(ComboMode), typeof(bool), typeof(CaptureBox),
            new PropertyMetadata(false, (d, _) => ((CaptureBox)d).UpdateDisplay()));

        /// <summary>true = merekam shortcut (Ctrl/Shift/Alt/Win + tombol).</summary>
        public bool ComboMode
        {
            get => (bool)GetValue(ComboModeProperty);
            set => SetValue(ComboModeProperty, value);
        }

        public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.Register(
            nameof(Placeholder), typeof(string), typeof(CaptureBox),
            new PropertyMetadata("Klik, lalu tekan tombol", (d, _) => ((CaptureBox)d).UpdateDisplay()));

        public string Placeholder
        {
            get => (string)GetValue(PlaceholderProperty);
            set => SetValue(PlaceholderProperty, value);
        }

        public static readonly DependencyProperty DisplayTextProperty = DependencyProperty.Register(
            nameof(DisplayText), typeof(string), typeof(CaptureBox), new PropertyMetadata("",
                (d, e) => System.Windows.Automation.AutomationProperties.SetName(d, (string)e.NewValue)));

        public string DisplayText
        {
            get => (string)GetValue(DisplayTextProperty);
            private set => SetValue(DisplayTextProperty, value);
        }

        public static readonly DependencyProperty StateProperty = DependencyProperty.Register(
            nameof(State), typeof(CaptureState), typeof(CaptureBox), new PropertyMetadata(CaptureState.Empty));

        public CaptureState State
        {
            get => (CaptureState)GetValue(StateProperty);
            private set => SetValue(StateProperty, value);
        }

        private bool IsCapturing => State == CaptureState.Capturing;

        protected override void OnClick()
        {
            base.OnClick();
            if (IsCapturing) return;

            _current?.StopCapture();
            _current = this;

            State = CaptureState.Capturing;
            DisplayText = ComboMode ? "Tekan shortcut… (mis. Ctrl + C)" : "Tekan tombol apa saja…";
            _timeout.Start();

            App.Engine.BeginCapture(ComboMode, OnProgress, OnDone);
        }

        private void OnProgress(IReadOnlyList<InputId> mods)
        {
            if (!IsCapturing) return;
            DisplayText = InputNames.ComboName(mods) + " + …";
            _timeout.Stop();
            _timeout.Start();
        }

        private void OnDone(IReadOnlyList<InputId> value)
        {
            if (!IsCapturing) return;
            _timeout.Stop();
            if (_current == this) _current = null;
            State = CaptureState.Value; // sementara; UpdateDisplay menyesuaikan
            UpdateDisplay();
            RaiseEvent(new CapturedEventArgs(CapturedEvent, this, value.ToList()));
        }

        public void StopCapture()
        {
            if (!IsCapturing) return;
            _timeout.Stop();
            App.Engine.CancelCapture();
            if (_current == this) _current = null;
            State = CaptureState.Value;
            UpdateDisplay();
        }

        private void UpdateDisplay()
        {
            if (IsCapturing) return;
            var v = Value;
            if (v == null || v.Count == 0)
            {
                State = CaptureState.Empty;
                DisplayText = Placeholder;
            }
            else
            {
                State = CaptureState.Value;
                DisplayText = ComboMode ? InputNames.ComboName(v) : v[0].Name;
            }
        }
    }
}
