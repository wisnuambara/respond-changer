using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using RespondChanger.Core;

namespace RespondChanger.UI
{
    /// <summary>Satu baris aturan di daftar.</summary>
    public sealed class MappingItem : INotifyPropertyChanged
    {
        public MappingItem(Mapping m) => Model = m;

        public Mapping Model { get; }

        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>Dipanggil saat aturan diubah (untuk disimpan).</summary>
        public event Action<MappingItem>? Changed;

        public bool IsShortcut => Model.Type == MappingType.Shortcut;

        public bool Enabled
        {
            get => Model.Enabled;
            set
            {
                if (Model.Enabled == value) return;
                Model.Enabled = value;
                Notify();
                Changed?.Invoke(this);
            }
        }

        public IReadOnlyList<InputId> TriggerValue => new[] { Model.Trigger };

        public IReadOnlyList<InputId> TargetValue => Model.Target;

        public void SetTrigger(InputId id)
        {
            Model.Trigger = id;
            Notify(nameof(TriggerValue));
            Changed?.Invoke(this);
        }

        public void SetTarget(IReadOnlyList<InputId> target)
        {
            Model.Target = target.ToList();
            Notify(nameof(TargetValue));
            Changed?.Invoke(this);
        }

        public ScopeMode Scope => Model.Scope;

        public IReadOnlyList<AppRef> Apps => Model.Apps;

        public void SetScope(ScopeMode mode, IReadOnlyList<AppRef> apps)
        {
            Model.Scope = mode;
            Model.Apps = mode == ScopeMode.Selected ? apps.ToList() : new List<AppRef>();
            Notify(nameof(Apps));
            Notify(nameof(Scope));
            Changed?.Invoke(this);
        }

        public string Describe() => Describe(Model);

        public static string Describe(Mapping m) =>
            m.Trigger.Name + " → "
            + (m.Type == MappingType.Shortcut ? InputNames.ComboName(m.Target) : m.Target[0].Name)
            + "   [" + Mapping.ScopeText(m.EffectiveScope, m.Apps) + "]";

        private void Notify([CallerMemberName] string? name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
