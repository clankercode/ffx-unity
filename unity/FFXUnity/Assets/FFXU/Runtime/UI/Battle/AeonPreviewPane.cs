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
    /// field, else its model in its battle idle), HP and MP against their maxima, the Overdrive gauge, the eight stats under the
    /// game's labels, and the two command lists under the game's captions. Placed like the gear pane
    /// (<see cref="GearPlacement.Fit"/>: never over the window, the help box, the party panel or the turn order;
    /// shrunk or hidden rather than covering one). Its size never changes as the cursor moves; its texts change only
    /// when the aeon or its numbers do.
    /// </summary>
    internal sealed class AeonPreviewPane
    {
        internal const int FirstAeon = 8, LastAeon = 17, MagusSisters = 0x30ff, FirstSister = 15, LastSister = 17;
        internal const float Width = 340, Gap = 12;
        private const int PortraitSize = 160;
        private const int SisterCount = 3;

        private sealed class SisterRow
        {
            public readonly VisualElement Root, HpStat, HpFill, MpFill, OdFill;
            public readonly Label Name, State, HpVal, MpVal, OdVal, StatsA, StatsB;
            public BattleHudView.HpState HpState;

            public SisterRow(VisualElement parent)
            {
                Root = Box(parent, "ap-sister");
                var head = Box(Root, "ap-sister-head");
                Name = Ui.Label(head, "ap-sister-name");
                State = Ui.Label(head, "ap-sister-state");
                (HpStat, HpVal, HpFill) = Meter(Root, "HP", "ap-hp ap-sister-meter", out _);
                (_, MpVal, MpFill) = Meter(Root, "MP", "ap-mp ap-sister-meter", out _);
                (_, OdVal, OdFill) = Meter(Root, "OD", "ap-od ap-sister-meter", out _);
                StatsA = Ui.Label(Root, "ap-sister-stats");
                StatsB = Ui.Label(Root, "ap-sister-stats");
            }
        }

        private readonly VisualElement _root, _avatar, _singleBody, _sistersBody, _hpStat, _hpFill, _mpFill, _odFill;
        private readonly Label _initial, _name, _state, _hpVal, _mpVal, _odTag, _odVal, _commandsCaption, _commands,
            _overdrivesCaption, _overdrives;
        private readonly Label[] _statNames = new Label[8], _statValues = new Label[8];
        private readonly SisterRow[] _sisters = new SisterRow[SisterCount];
        private readonly Image _model;
        private PortraitElement? _portrait;
        private BattlePortraits? _portraits;
        private EnemyModelPreview? _preview;
        // lane B435: the Magus Sisters are three (Cindy, Sandy and Mindy), each with her own round picture
        private const int SisterPicture = 160;
        private readonly VisualElement _sisterPictures;
        private readonly VisualElement[] _sisterBoxes = new VisualElement[SisterCount];
        private readonly Label[] _sisterInitials = new Label[SisterCount];
        private readonly Image[] _sisterImages = new Image[SisterCount];
        private readonly PortraitElement?[] _sisterPortraits = new PortraitElement?[SisterCount];
        private readonly EnemyModelPreview?[] _sisterPreviews = new EnemyModelPreview?[SisterCount];
        /// <summary>Review of lane B435: the sister is on the field and her live portrait shows (every update sets it).</summary>
        private readonly bool[] _sisterLive = new bool[SisterCount];
        private readonly int[] _sisterModelIds = { -1, -1, -1 };
        private readonly string?[] _sisterModels = new string?[SisterCount];
        private readonly StringBuilder _sb = new();
        private string? _language;
        private int _version = -1, _index = -1, _modelId = -1;
        private bool _classic, _shown, _released = true, _wantModel, _magus;
        private BattleHudView.HpState _hpState;

        internal VisualElement Root => _root;
        internal bool Shown => _shown;
        /// <summary>The battler index of the aeon shown (-1 none; 15 Cindy when showing the Magus Sisters).</summary>
        internal int Index => _shown ? _index : -1;
        /// <summary>True while showing the combined Magus Sisters (0x30ff) three-sister view.</summary>
        internal bool ShowingMagusSisters => _shown && _magus;
        /// <summary>For the checks: the texts the card draws.</summary>
        internal string NameText => _name.text;
        internal string HpText => _hpVal.text;
        internal string MpText => _mpVal.text;
        internal string OverdriveText => _odVal.text;
        internal string StatText(int i) => _statNames[i].text + " " + _statValues[i].text;
        internal string CommandsText => _commands.text;
        internal string OverdrivesText => _overdrives.text;
        /// <summary>For the checks (lane B252): the idle the model portrait plays ("0x1001"), "rest" without one.</summary>
        internal string IdleText => _preview?.IdleClip is { } c ? "0x" + c.Motion.ToString("x4") : "rest";
        /// <summary>For the checks: "live", "model" or "initial", what the avatar shows.</summary>
        internal string PortraitKind { get; private set; } = "";
        /// <summary>Tests (lane B435): how many of the Magus Sisters' pictures are on show: 3 on their page, else 0.</summary>
        /// <summary>For tests: the pictures the Magus Sisters page draws in its head (0 on any other aeon's page).</summary>
        internal int SisterPicturesShown => _magus ? SisterPicturesOn : 0;
        private int SisterPicturesOn
        {
            get
            {
                int n = 0;
                foreach (var box in _sisterBoxes) if (box.style.display.value != DisplayStyle.None) n++;
                return n;
            }
        }
        /// <summary>Tests (lane B435): the model names the sisters' pictures asked for (Cindy, Sandy, Mindy).</summary>
        internal string SisterModelNames => string.Join(" ", _sisterModels);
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
            // lane B435: the Magus Sisters' three round pictures stand where one aeon has its one
            _sisterPictures = new VisualElement { pickingMode = PickingMode.Ignore };
            _sisterPictures.AddToClassList("ap-sisters");
            head.Add(_sisterPictures);
            for (int i = 0; i < SisterCount; i++)
            {
                _sisterBoxes[i] = Box(_sisterPictures, "ap-sister-avatar");
                _sisterInitials[i] = Ui.Label(_sisterBoxes[i], "ap-sister-initial");
                _sisterImages[i] = new Image { scaleMode = ScaleMode.ScaleAndCrop, pickingMode = PickingMode.Ignore };
                _sisterImages[i].AddToClassList("ap-model");
                _sisterBoxes[i].Add(_sisterImages[i]);
            }
            Ui.Show(_sisterPictures, false);
            var who = Box(head, "ap-who");
            _name = Ui.Label(who, "ap-name");
            _state = Ui.Label(who, "ap-state");

            _singleBody = Box(_root, "ap-single-body");
            (_hpStat, _hpVal, _hpFill) = Meter(_singleBody, "HP", "ap-hp", out _);
            (_, _mpVal, _mpFill) = Meter(_singleBody, "MP", "ap-mp", out _);
            (_, _odVal, _odFill) = Meter(_singleBody, "Overdrive", "ap-od", out _odTag);

            var stats = Box(_singleBody, "ap-stats");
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
            _commandsCaption = Ui.Label(_singleBody, "ap-caption");
            _commands = Ui.Label(_singleBody, "ap-list");
            _commands.AddToClassList("ap-list-commands");
            _overdrivesCaption = Ui.Label(_singleBody, "ap-caption");
            _overdrives = Ui.Label(_singleBody, "ap-list");
            _overdrives.AddToClassList("ap-list-overdrives");

            _sistersBody = Box(_root, "ap-sisters-body");
            for (int i = 0; i < SisterCount; i++) _sisters[i] = new SisterRow(_sistersBody);
            Ui.Show(_sistersBody, false);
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
            foreach (var c in cls.Split(' ')) if (c.Length > 0) stat.AddToClassList(c);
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

        /// <summary>True when cell <paramref name="cell"/> of <paramref name="list"/> is the Magus Sisters' combined entry (0x30ff).</summary>
        internal static bool IsMagusSistersCell(CommandList list, int cell) =>
            list.Open && cell >= 0 && cell < list.Count && list.Cells[cell].Id == MagusSisters;

        /// <summary>The aeon of the open list's cell <paramref name="cell"/> (Cindy for 0x30ff), or null (no summon list, a blank cell).</summary>
        internal static AeonInfo? AeonAt(CommandList list, AeonPreviewModel aeons, int cell)
        {
            if (!list.Open || aeons.Count == 0 || cell < 0 || cell >= list.Count) return null;
            int id = list.Cells[cell].Id;
            if (id == MagusSisters) return aeons.Find(FirstSister) ?? aeons.Find(FirstSister + 1) ?? aeons.Find(LastSister);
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
                LivePicture.Show(_model, null);
                ReleaseSisters();
            }
            if (!_shown && _root.style.display.value == DisplayStyle.None) return;
            _shown = false;
            Ui.Show(_root, false);
        }

        /// <summary>Frees the offscreen 3D preview's pipeline hook and GPU resources on UI teardown.</summary>
        internal void Dispose()
        {
            _wantModel = false;
            _released = true;
            _shown = false;
            _modelId = -1;
            LivePicture.Show(_model, null);
            _preview?.Dispose();
            _preview = null;
            for (int i = 0; i < SisterCount; i++)
            {
                _sisterPreviews[i]?.Dispose();
                _sisterPreviews[i] = null;
                _sisterModelIds[i] = -1;
                LivePicture.Show(_sisterImages[i], null);
            }
        }

        /// <summary>Shows <paramref name="aeon"/> beside the command window <paramref name="panel"/> (both in the battle's safe area).</summary>
        internal void Render(AeonInfo aeon, AeonPreviewModel aeons, Snapshot s, UiText text, VisualElement panel, VisualElement help, bool classic, bool magusSisters = false)
        {
            if (Off) { Hide(); return; }
            if (!Measure) { Draw(aeon, aeons, s, text, panel, help, classic, magusSisters); return; }
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            Draw(aeon, aeons, s, text, panel, help, classic, magusSisters);
            Ticks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        }

        private void Draw(AeonInfo aeon, AeonPreviewModel aeons, Snapshot s, UiText text, VisualElement panel, VisualElement help, bool classic, bool magusSisters)
        {
            if (classic != _classic) { _classic = classic; _root.EnableInClassList("ap-classic", classic); }
            if (aeon.Index != _index || magusSisters != _magus || aeons.Version != _version || !ReferenceEquals(_language, text.Language))
                Fill(aeon, aeons, s, text, magusSisters);
            _released = false;
            Avatar(aeon, aeons);
            // not shown until it has a place (the window laid out): never a frame at the corner
            if (!Place(panel, help))
            {
                if (_shown) { _shown = false; _root.style.visibility = Visibility.Hidden; }
                return;
            }
            if (!_shown) { _shown = true; Ui.Show(_root, true); }
        }

        private void Fill(AeonInfo a, AeonPreviewModel aeons, Snapshot s, UiText text, bool magusSisters)
        {
            Refreshes++;
            _index = a.Index; _magus = magusSisters; _version = aeons.Version; _language = text.Language;
            Ui.Show(_singleBody, !magusSisters);
            Ui.Show(_sistersBody, magusSisters);
            _root.EnableInClassList("ap-sisters-on", magusSisters);
            Ui.Show(_avatar, !magusSisters);
            Ui.Show(_sisterPictures, magusSisters);
            if (magusSisters)
            {
                FillMagusSisters(aeons, s, text);
                return;
            }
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
            string odCaption = Label(aeons, text, AeonPreviewModel.OverdrivesCaption, "Overdrive");
            Ui.Text(_odTag, odCaption);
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
            Ui.Text(_overdrivesCaption, odCaption);
            Ui.Text(_overdrives, Names(text, a.Overdrives, a.OverdriveCount));
        }

        private void FillMagusSisters(AeonPreviewModel aeons, Snapshot s, UiText text)
        {
            string title = text.Kernel(MagusSisters);
            if (title.Length == 0) title = "Magus Sisters";
            Ui.Text(_name, title);
            Ui.Text(_initial, title.Length > 0 ? title.Substring(0, 1) : "M");
            bool anyKo = false, anyInBattle = false;
            for (int i = 0; i < SisterCount; i++)
            {
                var row = _sisters[i];
                var sister = aeons.Find(FirstSister + i);
                Ui.Show(row.Root, sister != null);
                if (sister == null) continue;
                anyKo |= sister.Ko;
                anyInBattle |= sister.InBattle;
                string sisterName = BattleData.Shared.Name(s, text, sister.Index);
                Ui.Text(row.Name, sisterName);
                Ui.Text(_sisterInitials[i], sisterName.Length > 0 ? sisterName.Substring(0, 1) : "");
                Ui.Text(row.State, sister.Ko ? "KO" : sister.InBattle ? "On the field" : " ");
                row.Root.EnableInClassList("ap-ko", sister.Ko);
                Ui.Text(row.HpVal, sister.Hp + " / " + sister.MaxHp);
                row.HpFill.style.width = Length.Percent(Ratio(sister.Hp, sister.MaxHp) * 100);
                var hpState = BattleHudView.ClassifyHp(sister.Hp, sister.MaxHp, sister.Ko);
                if (hpState != row.HpState)
                {
                    row.HpState = hpState;
                    row.HpStat.EnableInClassList(BattleHudView.HpLowClass, hpState == BattleHudView.HpState.Low);
                    row.HpStat.EnableInClassList(BattleHudView.HpCriticalClass, hpState is BattleHudView.HpState.Critical or BattleHudView.HpState.Ko);
                }
                Ui.Text(row.MpVal, sister.Mp + " / " + sister.MaxMp);
                row.MpFill.style.width = Length.Percent(Ratio(sister.Mp, sister.MaxMp) * 100);
                Ui.Text(row.OdVal, sister.GaugeMax > 0 ? sister.Gauge + " / " + sister.GaugeMax : "—");
                row.OdFill.style.width = Length.Percent(Ratio(sister.Gauge, sister.GaugeMax) * 100);
                row.OdFill.EnableInClassList("ap-fill-full", sister.GaugeMax > 0 && sister.Gauge >= sister.GaugeMax);
                Ui.Text(row.StatsA, $"STR {sister.Stats[0]}  DEF {sister.Stats[1]}  MAG {sister.Stats[2]}  MDF {sister.Stats[3]}");
                Ui.Text(row.StatsB, $"AGI {sister.Stats[4]}  LCK {sister.Stats[5]}  EVA {sister.Stats[6]}  ACC {sister.Stats[7]}");
            }
            Ui.Text(_state, anyKo ? "KO" : anyInBattle ? "On the field" : " ");
            _root.EnableInClassList("ap-ko", anyKo);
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

        /// <summary>The live battle portrait when the aeon is on the field, else its model idling (lane B252), else its initial.</summary>
        private void Avatar(AeonInfo a, AeonPreviewModel aeons)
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
                for (int i = 0; i < SisterCount; i++)
                {
                    // lane B435: a live picture per sister
                    _sisterPortraits[i]?.RemoveFromHierarchy();
                    _sisterPortraits[i] = portraits == null ? null : new PortraitElement(portraits);
                    if (_sisterPortraits[i] == null) continue;
                    _sisterPortraits[i].AddToClassList("ap-portrait");
                    _sisterBoxes[i].Add(_sisterPortraits[i]);
                }
            }
            if (_magus) { SistersAvatar(aeons); return; }
            int cell = portraits != null && a.Slot >= 0 ? portraits.CellOf(a.Index) : -1;
            bool live = _portrait != null && _portrait.Show(cell);
            if (_portrait != null) Ui.Show(_portrait, live);
            _wantModel = !live;
            if (!live)
            {
                _preview ??= new EnemyModelPreview(PortraitSize, idle: true, round: true);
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
            if (!_wantModel || _released) return;
            if (_magus) { TickSisters(); return; }
            if (_preview == null) return;
            // once the model is ready, do not keep rendering offscreen while the card is hidden (nothing fits)
            if (!_shown && _preview.Ready) return;
            long t0 = Measure ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            _preview.Tick(Time.unscaledDeltaTime, StateView3D.Instance?.Library, true);
            ShowAvatar(false);
            if (Measure) Ticks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        }

        private void ShowAvatar(bool live)
        {
            bool model = !live && _preview != null && _preview.Ready && _preview.Texture != null;
            bool failed = !live && (_modelId <= 0 || (_preview != null && _preview.Failed));
            if (model) LivePicture.Show(_model, _preview!.Texture); // lane B471: through the one door
            Ui.Show(_model, model);
            Ui.Show(_initial, !live && !model && failed);
            PortraitKind = live ? "live" : model ? "model" : failed ? "initial" : "loading";
        }

        /// <summary>
        /// Lane B435 (the owner, 2026-12-16: "Magus Sisters aeon avatar shows only 1 sister, not all 3"): one picture per
        /// sister, each what one aeon's is (<see cref="Avatar"/>): her live battle portrait when she is on the field, else
        /// her model idling, else her initial. The three previews are made only once their page is first shown.
        /// </summary>
        private void SistersAvatar(AeonPreviewModel aeons)
        {
            bool anyModel = false, anyLive = false, allModels = true, anyFailed = false;
            for (int i = 0; i < SisterCount; i++)
            {
                var sister = aeons.Find(FirstSister + i);
                _sisterLive[i] = false;
                Ui.Show(_sisterBoxes[i], sister != null);
                if (sister == null) { allModels = false; continue; }
                int cell = _portraits != null && sister.Slot >= 0 ? _portraits.CellOf(sister.Index) : -1;
                bool live = _sisterPortraits[i] != null && _sisterPortraits[i].Show(cell);
                _sisterLive[i] = live;
                if (_sisterPortraits[i] != null) Ui.Show(_sisterPortraits[i], live);
                anyLive |= live;
                if (!live)
                {
                    anyModel = true;
                    _sisterPreviews[i] ??= new EnemyModelPreview(SisterPicture, idle: true, round: true);
                    // set only when the sister changes: SetModel makes a new string each call
                    // review of lane B435: read here; the int[3] SisterModelsOf made allocated on every update
                    int model = sister.Model;
                    if (model != _sisterModelIds[i])
                    {
                        _sisterModelIds[i] = model;
                        string modelName = PartyPickerState.ModelName((ushort)model);
                        _sisterModels[i] = modelName;
                        _sisterPreviews[i].SetModel(modelName);
                    }
                }
                // 0 not ready, 1 the model shows, 2 the initial shows (it failed or there is none)
                int shown = ShowSisterAvatar(i, live);
                allModels &= shown == 1;
                anyFailed |= shown == 2;
            }
            _wantModel = anyModel;
            PortraitKind = anyLive ? "sisters-live" : allModels ? "sisters" : anyFailed ? "sisters-initial" : "sisters-loading";
        }

        /// <summary>Lane B435: the model each sister asks for, in picture order (Cindy, Sandy, Mindy); -1 where the game
        /// lists no such sister. Tests only: it makes an array (the update reads <c>Model</c> itself).</summary>
        internal static int[] SisterModelsOf(AeonPreviewModel aeons)
        {
            var ids = new int[SisterCount];
            for (int i = 0; i < SisterCount; i++) ids[i] = aeons.Find(FirstSister + i)?.Model ?? -1;
            return ids;
        }

        /// <returns>0 when the sister's model is not ready yet, 1 when it shows, 2 when her initial shows.</returns>
        private int ShowSisterAvatar(int i, bool live)
        {
            var preview = _sisterPreviews[i];
            bool model = !live && preview != null && preview.Ready && preview.Texture != null;
            bool failed = !live && (_sisterModelIds[i] <= 0 || (preview != null && preview.Failed));
            if (model) LivePicture.Show(_sisterImages[i], preview!.Texture); // lane B471: through the one door
            Ui.Show(_sisterImages[i], model);
            Ui.Show(_sisterInitials[i], !live && !model && failed);
            return live || model ? 1 : failed ? 2 : 0;
        }

        /// <summary>Review of lane B435: whether the model of a sister (<paramref name="live"/>: she is on the field and
        /// her portrait shows) turns while the card is <paramref name="shown"/> and her model is <paramref name="ready"/>.</summary>
        internal static bool SistersModelTicks(bool live, bool shown, bool ready) => !live && (shown || !ready);

        /// <summary>Tests (review of lane B435): the pictures' update for <paramref name="aeons"/>, as every game update runs it.</summary>
        internal void DrawSistersForTest(AeonPreviewModel aeons) => SistersAvatar(aeons);

        /// <summary>Lane B435: the sisters' models turn, each as one aeon's does (see <see cref="Tick"/>).</summary>
        private void TickSisters()
        {
            for (int i = 0; i < SisterCount; i++)
            {
                var preview = _sisterPreviews[i];
                if (preview == null) continue;
                // once the model is ready, do not keep rendering offscreen while the card is hidden (nothing fits)
                if (!SistersModelTicks(_sisterLive[i], _shown, preview.Ready)) continue;
                long t0 = Measure ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                preview.Tick(Time.unscaledDeltaTime, StateView3D.Instance?.Library, true);
                ShowSisterAvatar(i, false);
                if (Measure) Ticks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            }
        }

        /// <summary>The sisters' previews let their models go (the page closed); the next shown page sets them again.</summary>
        private void ReleaseSisters()
        {
            for (int i = 0; i < SisterCount; i++)
            {
                _sisterPreviews[i]?.Release();
                _sisterLive[i] = false;
                _sisterModelIds[i] = -1;
                LivePicture.Show(_sisterImages[i], null);
            }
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
            if (fit == null)
            {
                Placement = "none";
                if (_root.style.visibility.keyword != StyleKeyword.Undefined || _root.style.visibility.value != Visibility.Hidden)
                    _root.style.visibility = Visibility.Hidden;
                return false;
            }
            if (_root.style.visibility.keyword != StyleKeyword.Null) _root.style.visibility = StyleKeyword.Null;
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
