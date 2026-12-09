#nullable enable
using System.Text;
using FFXU.Api;
using FFXU.Runtime.DebugTools;
using FFXU.Runtime.UI.FieldMenu;
using FFXU.Runtime.UI.PartyPicker;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B189 (the owner, 2026-12-10: "when summoning an aeon, we need to show a status preview for them (HP, MP,
    /// overdrive, etc)"): a card beside the battle's command window while a Summon (or Grand Summon) list is open,
    /// for the aeon under the game's cursor or under the mouse. It shows what the game's own aeon status window shows,
    /// read from the game (<see cref="AeonPreviewModel"/>): the name, a portrait (the live one when the aeon is on the
    /// field, else its model turning), HP and MP against their maxima, the Overdrive gauge, the eight stats under the
    /// game's labels, and the two command lists under the game's captions. Placed like the gear pane
    /// (<see cref="GearPlacement.Fit"/>: never over the window, the help box, the party panel or the turn order;
    /// shrunk or hidden rather than covering one). Its size never changes as the cursor moves; its texts change only
    /// when the aeon or its numbers do.
    /// </summary>
    internal sealed class AeonPreviewPane
    {
        internal const int FirstAeon = 8, LastAeon = 17;
        internal const float Width = 340, Gap = 12;
        private const int PortraitSize = 160;

        private readonly VisualElement _root, _avatar, _hpStat, _hpFill, _mpFill, _odFill;
        private readonly Label _initial, _name, _state, _hpVal, _mpVal, _odTag, _odVal, _commandsCaption, _commands,
            _overdrivesCaption, _overdrives;
        private readonly Label[] _statNames = new Label[8], _statValues = new Label[8];
        private readonly Image _model;
        private PortraitElement? _portrait;
        private BattlePortraits? _portraits;
        private EnemyModelPreview? _preview;
        private readonly StringBuilder _sb = new();
        private string? _language;
        private int _version = -1, _index = -1, _modelId = -1;
        private bool _classic, _shown, _released = true, _wantModel;
        private BattleHudView.HpState _hpState;

        internal VisualElement Root => _root;
        internal bool Shown => _shown;
        /// <summary>The battler index of the aeon shown (-1 none).</summary>
        internal int Index => _shown ? _index : -1;
        /// <summary>For the checks: the texts the card draws.</summary>
        internal string NameText => _name.text;
        internal string HpText => _hpVal.text;
        internal string MpText => _mpVal.text;
        internal string OverdriveText => _odVal.text;
        internal string StatText(int i) => _statNames[i].text + " " + _statValues[i].text;
        internal string CommandsText => _commands.text;
        internal string OverdrivesText => _overdrives.text;
        /// <summary>For the checks: "live", "model" or "initial", what the avatar shows.</summary>
        internal string PortraitKind { get; private set; } = "";
        /// <summary>How the card was last placed, for the checks: "beside", "raised", "above" (with " N%" when shrunk), or "none".</summary>
        internal string Placement { get; private set; } = "";
        /// <summary>For the cost check: times the texts were set (another aeon or new numbers), not frames drawn.</summary>
        internal static int Refreshes;
        /// <summary>For the cost check: <see cref="Off"/> keeps the card hidden; <see cref="Ticks"/> sums its own code.</summary>
        internal static bool Off, Measure;
        internal static long Ticks;

        internal AeonPreviewPane(VisualElement safe, VisualElement root)
        {
            var sheet = Resources.Load<StyleSheet>("ffxu-aeon-preview");
            if (sheet != null && !root.styleSheets.Contains(sheet)) root.styleSheets.Add(sheet);
            _root = new VisualElement { name = "aeon-preview", pickingMode = PickingMode.Ignore };
            _root.AddToClassList("aeon-preview");
            _root.style.position = Position.Absolute;
            _root.style.width = Width;
            safe.Add(_root);

            var head = Box(_root, "ap-head");
            _avatar = Box(head, "ap-avatar");
            _initial = Ui.Label(_avatar, "ap-initial");
            _model = new Image { scaleMode = ScaleMode.ScaleAndCrop, pickingMode = PickingMode.Ignore };
            _model.AddToClassList("ap-model");
            _avatar.Add(_model);
            var who = Box(head, "ap-who");
            _name = Ui.Label(who, "ap-name");
            _state = Ui.Label(who, "ap-state");

            (_hpStat, _hpVal, _hpFill) = Meter(_root, "HP", "ap-hp", out _);
            (_, _mpVal, _mpFill) = Meter(_root, "MP", "ap-mp", out _);
            (_, _odVal, _odFill) = Meter(_root, "Overdrive", "ap-od", out _odTag);

            var stats = Box(_root, "ap-stats");
            var left = Box(stats, "ap-stat-column");
            var right = Box(stats, "ap-stat-column");
            left.AddToClassList("ap-stat-left");
            right.AddToClassList("ap-stat-right");
            for (int i = 0; i < 8; i++)
            {
                var row = Box(i < 4 ? left : right, "ap-stat");
                _statNames[i] = Ui.Label(row, "ap-stat-name");
                _statValues[i] = Ui.Label(row, "ap-stat-value");
            }
            _commandsCaption = Ui.Label(_root, "ap-caption");
            _commands = Ui.Label(_root, "ap-list");
            _commands.AddToClassList("ap-list-commands");
            _overdrivesCaption = Ui.Label(_root, "ap-caption");
            _overdrives = Ui.Label(_root, "ap-list");
            _overdrives.AddToClassList("ap-list-overdrives");
            Ui.Show(_root, false);
        }

        private static VisualElement Box(VisualElement parent, string cls)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            e.AddToClassList(cls);
            parent.Add(e);
            return e;
        }

        private static (VisualElement Stat, Label Value, VisualElement Fill) Meter(VisualElement parent, string tag, string cls, out Label tagLabel)
        {
            var stat = Box(parent, "ap-meter-row");
            stat.AddToClassList(cls);
            var top = Box(stat, "ap-meter-head");
            tagLabel = Ui.Label(top, "ap-tag", tag);
            var value = Ui.Label(top, "ap-value");
            var meter = Box(stat, "ap-meter");
            var fill = Box(meter, "ap-fill");
            return (stat, value, fill);
        }

        /// <summary>
        /// The list cell the card follows: the one a pointer hover is walking the game's cursor to
        /// (<paramref name="pending"/>, so the card answers the mouse at once), else the game's cursor.
        /// </summary>
        internal static int CardCell(int pending, int cursor) => pending >= 0 ? pending : cursor;

        /// <summary>The aeon of the open list's cell <paramref name="cell"/>, or null (no summon list, a blank cell).</summary>
        internal static AeonInfo? AeonAt(CommandList list, AeonPreviewModel aeons, int cell)
        {
            if (!list.Open || aeons.Count == 0 || cell < 0 || cell >= list.Count) return null;
            int id = list.Cells[cell].Id;
            return id < FirstAeon || id > LastAeon ? null : aeons.Find(id);
        }

        /// <summary>
        /// Hides the card (no summon list, a target being picked, the window shut). <paramref name="release"/> frees the
        /// turning model's texture and instance: when the list closes, not on a blank cell inside it (so walking past
        /// one does not reload the model).
        /// </summary>
        internal void Hide(bool release = true)
        {
            _wantModel = false;
            if (release && !_released)
            {
                _released = true;
                _preview?.Release();
                _modelId = -1;
                _model.image = null;
            }
            if (!_shown && _root.resolvedStyle.display == DisplayStyle.None) return;
            _shown = false;
            Ui.Show(_root, false);
        }

        /// <summary>Shows <paramref name="aeon"/> beside the command window <paramref name="panel"/> (both in the battle's safe area).</summary>
        internal void Render(AeonInfo aeon, AeonPreviewModel aeons, Snapshot s, UiText text, VisualElement panel, VisualElement help, bool classic)
        {
            if (Off) { Hide(); return; }
            if (!Measure) { Draw(aeon, aeons, s, text, panel, help, classic); return; }
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            Draw(aeon, aeons, s, text, panel, help, classic);
            Ticks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        }

        private void Draw(AeonInfo aeon, AeonPreviewModel aeons, Snapshot s, UiText text, VisualElement panel, VisualElement help, bool classic)
        {
            if (classic != _classic) { _classic = classic; _root.EnableInClassList("ap-classic", classic); }
            if (aeon.Index != _index || aeons.Version != _version || !ReferenceEquals(_language, text.Language))
                Fill(aeon, aeons, s, text);
            _released = false;
            Avatar(aeon);
            // not shown until it has a place (the window laid out): never a frame at the corner
            if (!Place(panel, help))
            {
                if (_shown) { _shown = false; _root.style.visibility = Visibility.Hidden; }
                return;
            }
            if (!_shown) { _shown = true; Ui.Show(_root, true); }
        }

        private void Fill(AeonInfo a, AeonPreviewModel aeons, Snapshot s, UiText text)
        {
            Refreshes++;
            _index = a.Index; _version = aeons.Version; _language = text.Language;
            string name = BattleData.Shared.Name(s, text, a.Index);
            Ui.Text(_name, name);
            Ui.Text(_initial, name.Length > 0 ? name.Substring(0, 1) : "");
            Ui.Text(_state, a.Ko ? "KO" : a.InBattle ? "On the field" : " ");
            _root.EnableInClassList("ap-ko", a.Ko);

            Ui.Text(_hpVal, a.Hp + " / " + a.MaxHp);
            _hpFill.style.width = Length.Percent(Ratio(a.Hp, a.MaxHp) * 100);
            var hpState = BattleHudView.ClassifyHp(a.Hp, a.MaxHp, a.Ko);
            if (hpState != _hpState)
            {
                _hpState = hpState;
                _hpStat.EnableInClassList(BattleHudView.HpLowClass, hpState == BattleHudView.HpState.Low);
                _hpStat.EnableInClassList(BattleHudView.HpCriticalClass, hpState is BattleHudView.HpState.Critical or BattleHudView.HpState.Ko);
            }
            Ui.Text(_mpVal, a.Mp + " / " + a.MaxMp);
            _mpFill.style.width = Length.Percent(Ratio(a.Mp, a.MaxMp) * 100);
            Ui.Text(_odVal, a.GaugeMax > 0 ? a.Gauge + " / " + a.GaugeMax : "—");
            _odFill.style.width = Length.Percent(Ratio(a.Gauge, a.GaugeMax) * 100);
            _odFill.EnableInClassList("ap-fill-full", a.GaugeMax > 0 && a.Gauge >= a.GaugeMax);

            for (int i = 0; i < 8; i++)
            {
                Ui.Text(_statNames[i], Label(aeons, text, i, StatusOverdriveTheme.StatNames[i]));
                Ui.Text(_statValues[i], a.Stats[i].ToString());
            }
            Ui.Text(_commandsCaption, Label(aeons, text, AeonPreviewModel.CommandsCaption, "Commands"));
            Ui.Text(_commands, Names(text, a.Commands, a.CommandCount));
            Ui.Text(_overdrivesCaption, Label(aeons, text, AeonPreviewModel.OverdrivesCaption, "Overdrive"));
            Ui.Text(_overdrives, Names(text, a.Overdrives, a.OverdriveCount));
        }

        private static float Ratio(int value, int max) => max <= 0 ? 0 : Mathf.Clamp01((float)value / max);

        private static string Label(AeonPreviewModel aeons, UiText text, int slot, string fallback)
        {
            var bytes = aeons.Labels[slot];
            string shown = bytes == null || bytes.Length == 0 ? "" : text.Raw(bytes);
            return shown.Length > 0 ? shown : fallback;
        }

        private string Names(UiText text, ushort[] ids, int count)
        {
            _sb.Clear();
            for (int i = 0; i < count; i++)
            {
                string n = text.Kernel(ids[i]);
                if (n.Length == 0) continue;
                if (_sb.Length > 0) _sb.Append(",  ");
                _sb.Append(n);
            }
            return _sb.Length > 0 ? _sb.ToString() : "—";
        }

        /// <summary>The live battle portrait when the aeon is on the field, else its model turning, else its initial.</summary>
        private void Avatar(AeonInfo a)
        {
            var portraits = BattleHudView.Current?.Portraits;
            if (!ReferenceEquals(portraits, _portraits))
            {
                _portrait?.RemoveFromHierarchy();
                _portrait = null;
                _portraits = portraits;
                if (portraits != null)
                {
                    _portrait = new PortraitElement(portraits);
                    _portrait.AddToClassList("ap-portrait");
                    _avatar.Add(_portrait);
                }
            }
            int cell = portraits != null && a.Slot >= 0 ? portraits.CellOf(a.Index) : -1;
            bool live = _portrait != null && _portrait.Show(cell);
            if (_portrait != null) Ui.Show(_portrait, live);
            _wantModel = !live;
            if (!live)
            {
                _preview ??= new EnemyModelPreview(PortraitSize);
                // set only when the aeon changes: SetModel makes a new string each call
                if (a.Model != _modelId) { _modelId = a.Model; _preview.SetModel(PartyPickerState.ModelName(a.Model)); }
            }
            ShowAvatar(live);
        }

        /// <summary>
        /// Every frame (from <see cref="BattleMenuView.Place"/>), not once per game update: the model turns smoothly and
        /// at its own speed whatever the frame rate.
        /// </summary>
        internal void Tick()
        {
            if (!_wantModel || _released || _preview == null) return;
            long t0 = Measure ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            _preview.Tick(Time.unscaledDeltaTime, StateView3D.Instance?.Library, true);
            ShowAvatar(false);
            if (Measure) Ticks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        }

        private void ShowAvatar(bool live)
        {
            bool model = !live && _preview != null && _preview.Ready && _preview.Texture != null;
            if (model && !ReferenceEquals(_model.image, _preview!.Texture)) _model.image = _preview.Texture;
            Ui.Show(_model, model);
            Ui.Show(_initial, !live && !model);
            PortraitKind = live ? "live" : model ? "model" : "initial";
        }

        private VisualElement? _party, _ctb;

        /// <summary>The card's place in the safe area, as the gear pane finds its own (<see cref="GearPlacement.Fit"/>).</summary>
        private bool Place(VisualElement panel, VisualElement help)
        {
            var safe = _root.parent;
            if (safe == null) return false;
            float safeWidth = safe.resolvedStyle.width, safeHeight = safe.resolvedStyle.height, height = _root.resolvedStyle.height;
            var window = panel.layout;
            if (float.IsNaN(safeWidth) || safeWidth <= 0 || float.IsNaN(window.width) || window.width <= 0) return false;
            // before its first layout the card's own height is unknown: lay it out hidden first
            if (float.IsNaN(height) || height <= 0) { _root.style.visibility = Visibility.Hidden; Ui.Show(_root, true); return false; }
            _party ??= safe.Q("battle-party");
            _ctb ??= safe.Q(className: "ctb-bar");
            var fit = GearPlacement.Fit(new Vector2(safeWidth, safeHeight), new Vector2(Width, height), BattleLayout.Margin, Gap,
                window, BoxIfShown(help), BoxIfShown(_party), BoxIfShown(_ctb));
            // nowhere fits (a small or 4:3 window): hidden, never left at its last place over the turn order
            if (fit == null) { Placement = "none"; _root.style.visibility = Visibility.Hidden; return false; }
            _root.style.visibility = StyleKeyword.Null;
            var (pos, scale, where) = fit.Value;
            if (_root.style.left.value.value != pos.x) _root.style.left = pos.x;
            if (_root.style.top.value.value != pos.y) _root.style.top = pos.y;
            if (_root.style.bottom.keyword != StyleKeyword.Auto) _root.style.bottom = StyleKeyword.Auto;
            var want = new Scale(new Vector3(scale, scale, 1));
            if (_root.style.scale.value.value != want.value)
            {
                _root.style.transformOrigin = new TransformOrigin(0, 0);
                _root.style.scale = want;
            }
            Placement = where;
            return true;
        }

        private static Rect BoxIfShown(VisualElement? e) =>
            e == null || e.resolvedStyle.display == DisplayStyle.None || e.resolvedStyle.visibility == Visibility.Hidden
            || float.IsNaN(e.layout.width) ? Rect.zero : e.layout;
    }
}
