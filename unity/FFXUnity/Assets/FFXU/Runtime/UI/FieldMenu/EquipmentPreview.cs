#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.UI.Battle;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>
    /// Lane B182 (owner report 2026-12-09 20:12): the Equipment page's 3D preview, lower right: the highlighted weapon or
    /// armour (the worn piece of the focused slot while the list is shut) turning slowly in a framed tile. It reuses the
    /// results screen's one-atlas model stage (<see cref="SpoilsModelStage"/>, lane B107) with one slot; the model is
    /// looked up once per piece (<c>ffxu_weapon_model</c>) and loaded off the main thread by the classic library.
    /// </summary>
    internal sealed class EquipmentPreview : IDisposable
    {
        private readonly SpoilsModelStage _stage = new();
        private readonly SpoilModelElement _view;
        private readonly Label _none;
        private readonly List<SpoilModelEntry> _entries = new(1);
        private readonly Dictionary<long, int> _models = new();
        /// <summary>The piece asked for (<c>name | character &lt;&lt; 16</c>, -1 none) and the one resolved to a model.</summary>
        private long _want = -1, _resolved = -2;
        private bool _armor;

        internal readonly VisualElement Root;

        internal EquipmentPreview(VisualElement parent)
        {
            Root = new VisualElement { name = "equip-preview", pickingMode = PickingMode.Ignore };
            Root.AddToClassList("equip-card");
            Root.AddToClassList("equip-preview");
            parent.Add(Root);
            _view = new SpoilModelElement(_stage);
            _view.style.width = Length.Percent(100);
            _view.style.height = Length.Percent(100);
            Root.Add(_view);
            _none = Ui.Label(Root, "equip-preview-none", "");
            _none.pickingMode = PickingMode.Ignore;
        }

        /// <summary>For the checks: the piece asked for (-1 none), and whether its model is drawn.</summary>
        internal long Want => _want;
        internal bool Ready => _entries.Count > 0 && _stage.Ready(0);
        internal string ModelName => _entries.Count > 0 ? _entries[0].ModelName : "";
        internal SpoilsModelStage Stage => _stage;

        /// <summary>The piece to show (called when the page's model changes): its 3D model loads in the background.</summary>
        internal void Show(in EquipmentGear gear)
        {
            long want = gear.Valid && !gear.IsUnequip && gear.GearNameRec != 0 && (gear.GearNameRec >> 16 & 0xff) < 7
                ? gear.GearNameRec & 0xffffff : -1;
            _armor = gear.IsArmor;
            if (want == _want) return;
            _want = want;
            _resolved = -2;
            Resolve();
        }

        /// <summary>Turns the model and advances its load (every frame while the page is open).</summary>
        internal void Tick(float dt)
        {
            if (_resolved != _want) Resolve();
            var library = StateView3D.Instance?.Library;
            bool on = _entries.Count > 0 && !SpoilsModelStage.SuppressRender;
            _stage.Tick(dt, library, on);
            bool ready = on && _view.Sync(0);
            if (!on) _view.Sync(-1);
            Ui.Show(_none, !ready && _want < 0);
        }

        /// <summary>Stops scheduling 3D draws while another menu or overlay covers the page.</summary>
        internal void Pause() => _stage.Tick(0f, null, open: false);

        /// <summary>Drops the model, its atlas and its stage (the page shut).</summary>
        internal void Release()
        {
            _want = -1;
            _resolved = -2;
            _entries.Clear();
            _stage.Release();
            _view.Sync(-1);
        }

        public void Dispose()
        {
            Release();
            _stage.Dispose();
        }

        private void Resolve()
        {
            var library = StateView3D.Instance?.Library;
            if (_want < 0)
            {
                _resolved = _want;
                _entries.Clear();
                Ui.Text(_none, "—");
                _stage.Sync(_entries, 0, library, false);
                return;
            }
            if (!_models.TryGetValue(_want, out int id))
            {
                // the model table is the classic archive's: wait for it to open rather than remember a miss
                if (library is not { Open: true } || GameHost.Instance?.Game is not { } game) return;
                id = game.WeaponModel(_want);
                _models[_want] = id;
            }
            _resolved = _want;
            _entries.Clear();
            if (SpoilsModelResolver.ModelName(id) is { } model)
                _entries.Add(new SpoilModelEntry(0, id, model, "", _armor || SpoilsModelResolver.IsArmorModel(id)));
            _stage.Sync(_entries, _entries.Count, library, _entries.Count > 0);
        }
    }
}
