// FFXU (lane B134, enemy-editor): dev-only Enemies & Formations editor window on the ~ launcher.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using FFXU.Interop;
using FFXU.Runtime.UI;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using Debug = UnityEngine.Debug;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>
    /// Full-screen dev-only Enemies &amp; Formations editor (<c>~</c> › Enemies editor): browse all monsters
    /// (with their battles and turning 3D model preview), edit stats/elements/statuses/rewards/text with original
    /// values beside edited ones, edit battle fields/groups/formations, save to <c>&lt;data&gt;/mods/ffxu-editor/files/...</c>,
    /// revert one field / one monster / one formation / whole mod, and launch a developer battle via "Fight it".
    /// Closed: zero per-frame work and zero allocated preview GPU resources.
    /// </summary>
    [DefaultExecutionOrder(-1082)]
    public sealed class EnemyEditorView : GameEditorWindow
    {
        public static EnemyEditorView? Instance { get; private set; }
        public static bool Open => Instance != null && Instance.Active;

        private enum Mode { Enemies, Formations }

        // The shared editor palette (EditorUi, lane B138).
        private static readonly Color BgColor = EditorUi.BgColor;
        private static readonly Color PanelBg = EditorUi.PanelBg;
        private static readonly Color BarBg = EditorUi.BarBg;
        private static readonly Color CardBg = EditorUi.CardBg;
        private static readonly Color InputBg = EditorUi.InputBg;
        private static readonly Color BorderColor = EditorUi.BorderColor;
        private static readonly Color SubtleBorder = EditorUi.SubtleBorder;
        private static readonly Color ButtonBg = EditorUi.ButtonBg;
        private static readonly Color ButtonActiveBg = EditorUi.ButtonActiveBg;
        private static readonly Color ButtonDangerBg = EditorUi.ButtonDangerBg;
        private static readonly Color ButtonFightBg = EditorUi.ButtonFightBg;
        private static readonly Color RowSelectedBg = EditorUi.RowSelectedBg;
        private static readonly Color RowModBg = EditorUi.RowModBg;
        private static readonly Color TextCream = EditorUi.TextCream;
        private static readonly Color TextSub = EditorUi.TextSub;
        private static readonly Color TextDim = EditorUi.TextDim;
        private static readonly Color TextGold = EditorUi.TextGold;
        private static readonly Color TextLit = EditorUi.TextLit;

        private Mode _mode = Mode.Enemies;
        private bool _monsterDetailDirty, _fieldDetailDirty;

        private readonly EnemyEditorState _state = new EnemyEditorState();
        private readonly List<EnemyListRow> _filteredMonsters = new List<EnemyListRow>();
        private readonly List<EncounterFieldRow> _filteredFields = new List<EncounterFieldRow>();
        private EnemyModelPreview? _preview;
        // Lane B547: the map the field list on screen was keyed by (LiveMapId when it was read; least value before one was)
        private int _fieldsKey = int.MinValue;
        // Lane B547 review: the key whose read failed last, and when it may be asked again (never every frame)
        private int _fieldsFailedKey = int.MinValue;
        private double _fieldsRetryAt = 0.0;

        // UI Toolkit elements
        private VisualElement? _enemiesPane, _formationsPane;
        private VisualElement? _monsterDetailHost, _fieldsDetailHost;
        private Button? _tabEnemiesBtn, _tabFormationsBtn, _revertModBtn, _closeBtn;
        private Button? _onlyModBtn, _onlyCurMapBtn;
        private Label? _modBadgeLabel, _previewCaption, _monsterStatusPill;
        private TextField? _monsterSearchField, _fieldSearchField;
        private ListView? _monstersList, _fieldsList;
        private Image? _previewImage;

        // Formation editing draft values for the currently open group/formation.
        private int _draftRate, _draftBattleMap;
        private readonly List<int> _draftWeights = new List<int>();
        private readonly List<int?> _draftSlots = new List<int?>();
        private bool _draftUnderwater;
        private int _draftFootsteps;

        // Inspection for tests / self-test
        internal EnemyEditorState State => _state;
        internal bool PreviewReady => _preview != null && _preview.Ready;
        internal string ActiveModeName => _mode.ToString();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!BuildFlavor.IsDev || GameHost.Instance is not { } host || GameSettings.Flag("no-game")) return;
            if (host.GetComponent<EnemyEditorView>() == null) host.gameObject.AddComponent<EnemyEditorView>();
        }

        internal static void OpenFromLauncher()
        {
            if (GameHost.Instance is not { } host) return;
            if (Instance == null) host.gameObject.AddComponent<EnemyEditorView>();
            Instance?.Show(host);
        }

        protected override string LayerName => "enemy-editor-layer";
        protected override string LogName => "enemy-editor";

        protected override void Awake()
        {
            Instance = this;
            base.Awake();
        }

        protected override void OnDestroy()
        {
            if (Instance == this) Instance = null;
            _preview?.Dispose();
            _preview = null;
            base.OnDestroy();
        }

        // ---- Open / Close (GameEditorWindow) ------------------------------------------------------------------------

        protected override void OnOpened()
        {
            FfxuKeys.SetInputFocusable(_monsterSearchField, true);
            FfxuKeys.SetInputFocusable(_fieldSearchField, true);
            _preview ??= new EnemyModelPreview();
            ApplyMode();
            string gameDir = GameDir, modsDir = ModsDir, lang = LanguageCode;
            if (string.IsNullOrEmpty(gameDir)) { SetStatus("Game directory unavailable."); return; }
            StepEncounterMap();
            int liveMap = LiveMapId;
            int? wantMonster = _state.CurrentMonster?.Id;
            int? wantField = _state.CurrentField?.Id;
            bool selectCurrentMap = _state.CurrentField == null;
            string mSearch = _state.MonsterSearch, fSearch = _state.FieldSearch;
            bool onlyMod = _state.OnlyModifiedMonsters, onlyCur = _state.OnlyCurrentMap;
            if (_monsterDetailHost != null && _state.CurrentMonster == null)
            {
                _monsterDetailHost.Clear();
                _monsterDetailHost.Add(MakeLabel("Loading…", 14, TextSub));
            }
            BeginAsyncLoad(() =>
            {
                var loaded = new EnemyEditorState
                {
                    MonsterSearch = mSearch,
                    OnlyModifiedMonsters = onlyMod,
                    FieldSearch = fSearch,
                    OnlyCurrentMap = onlyCur,
                };
                loaded.LoadMonstersListJson(FfxGame.EditorMonstersList(gameDir, modsDir, lang));
                var filteredM = loaded.FilterMonsters();
                int mTarget = wantMonster ?? (filteredM.Count > 0 ? filteredM[0].Id : -1);
                if (mTarget >= 0)
                    loaded.LoadMonsterRecordJson(FfxGame.EditorMonsterGet(gameDir, modsDir, lang, mTarget));

                loaded.LoadFieldsListJson(FfxGame.EditorFieldsList(gameDir, modsDir, lang, liveMap));
                var filteredF = loaded.FilterFields();
                int fTarget = wantField
                    ?? (selectCurrentMap && loaded.CurrentMapFields.Count > 0 ? loaded.CurrentMapFields[0]
                    : filteredF.Count > 0 ? filteredF[0].Id : -1);
                if (fTarget >= 0)
                    loaded.LoadFieldDetailJson(FfxGame.EditorFieldGet(gameDir, modsDir, lang, fTarget));

                return () =>
                {
                    _state.ModId = loaded.ModId;
                    _state.ModFileCount = loaded.ModFileCount;
                    _state.Monsters.Clear();
                    _state.Monsters.AddRange(loaded.Monsters);
                    _state.CurrentMonster = loaded.CurrentMonster;
                    _state.SelectedBattleIndex = 0;

                    _state.BtlModified = loaded.BtlModified;
                    _state.CurrentMap = loaded.CurrentMap;
                    _fieldsKey = liveMap; // lane B547: the list on screen is keyed as it was read
                    _state.CurrentMapFields.Clear();
                    _state.CurrentMapFields.AddRange(loaded.CurrentMapFields);
                    _state.Fields.Clear();
                    _state.Fields.AddRange(loaded.Fields);
                    _state.CurrentField = loaded.CurrentField;

                    UpdateModBadge();
                    RefreshMonstersList();
                    if (_state.CurrentMonster != null && _monstersList != null)
                        for (int i = 0; i < _filteredMonsters.Count; i++)
                            if (_filteredMonsters[i].Id == _state.CurrentMonster.Id)
                            { _monstersList.SetSelectionWithoutNotify(new[] { i }); _monstersList.ScrollToItem(i); break; }
                    _preview?.SetModel(_state.CurrentMonster?.Model ?? "");

                    RefreshFieldsList();
                    if (_state.CurrentField != null && _fieldsList != null)
                        for (int i = 0; i < _filteredFields.Count; i++)
                            if (_filteredFields[i].Id == _state.CurrentField.Id)
                            { _fieldsList.SetSelectionWithoutNotify(new[] { i }); _fieldsList.ScrollToItem(i); break; }
                    SyncGroupDraft();

                    if (_mode == Mode.Enemies)
                    {
                        _monsterDetailDirty = false;
                        _fieldDetailDirty = true;
                        RebuildMonsterDetail();
                    }
                    else
                    {
                        _fieldDetailDirty = false;
                        _monsterDetailDirty = true;
                        RebuildFieldDetail();
                    }
                    SetStatus(DefaultStatus);
                };
            });
        }

        protected override string OpenSummary() => $"(monsters={_state.Monsters.Count}, fields={_state.Fields.Count})";

        protected override void OnClosed()
        {
            _preview?.Dispose();
            _preview = null;
            if (_previewImage != null) LivePicture.Show(_previewImage, null);
            FfxuKeys.SetInputFocusable(_monsterSearchField, false);
            FfxuKeys.SetInputFocusable(_fieldSearchField, false);
            FfxuKeys.DisableFocusRecursive(_monsterDetailHost);
            FfxuKeys.DisableFocusRecursive(_fieldsDetailHost);
        }

        internal void SetModeForTest(bool formations)
        {
            _mode = formations ? Mode.Formations : Mode.Enemies;
            ApplyMode();
        }

        internal void SelectMonsterById(int id)
        {
            LoadMonsterRecord(id);
            if (_monstersList != null)
            {
                for (int i = 0; i < _filteredMonsters.Count; i++)
                    if (_filteredMonsters[i].Id == id) { _monstersList.SetSelectionWithoutNotify(new[] { i }); _monstersList.ScrollToItem(i); break; }
            }
        }

        internal void SelectFieldById(int fieldId)
        {
            LoadFieldDetail(fieldId);
            if (_fieldsList != null)
            {
                for (int i = 0; i < _filteredFields.Count; i++)
                    if (_filteredFields[i].Id == fieldId) { _fieldsList.SetSelectionWithoutNotify(new[] { i }); _fieldsList.ScrollToItem(i); break; }
            }
        }

        protected override void TickOpen()
        {
            // Lane B547: the list is keyed by the shared encounter lookup. It lands once the player has control (the
            // editor may open before), and the room can change under the open editor: then the list is read again with
            // the key the game keys it by, the field on screen kept.
            StepEncounterMap();
            if (!IsLoading && FieldsReadWanted(LiveMapId, _fieldsKey, _fieldsFailedKey,
                    Time.realtimeSinceStartupAsDouble, _fieldsRetryAt))
                ReloadFields(selectCurrentMap: false, selectFieldId: _state.CurrentField?.Id);
            if (_mode == Mode.Enemies && _preview != null)
            {
                _preview.Tick(Time.unscaledDeltaTime, StateView3D.Instance?.Library, true);
                if (_previewImage != null)
                {
                    if (_preview.Ready && _preview.Texture != null)
                    {
                        LivePicture.Show(_previewImage, _preview.Texture); // lane B471: through the one door
                        if (_previewCaption != null) _previewCaption.text = _preview.ModelName + " (3D preview)";
                    }
                    else if (_preview.Failed)
                    {
                        LivePicture.Show(_previewImage, null);
                        if (_previewCaption != null) _previewCaption.text = string.IsNullOrEmpty(_preview.ModelName) ? "No 3D model" : $"{_preview.ModelName} unavailable";
                    }
                    else
                    {
                        if (_previewCaption != null) _previewCaption.text = $"Loading {_preview.ModelName}...";
                    }
                }
            }
        }

        // ---- Paths & native data access -------------------------------------------------------------------------

        /// <summary>
        /// Lane B547 (B535): the map the field list is keyed by. The game's random encounters roll by the jump map (the
        /// shared <see cref="EncounterMapTracker"/>, asked once a room), not always by the room's event map number, so
        /// "this map's fields" are the rows the jump map marks. Before the lookup was made for the room (the editor
        /// opened before the player has control) the event map number stands in; made and empty (a town, an interior:
        /// the game has no encounter map here), no map is current.
        /// </summary>
        internal static int FieldListMap(int eventMap, int jumpMap, bool asked) => !asked ? eventMap : jumpMap > 0 ? jumpMap : -1;

        /// <summary>Seconds a key whose read failed waits before the field list is asked for it again.</summary>
        internal const double FieldsRetrySeconds = 2.0;

        /// <summary>
        /// Lane B547 review: whether the field list is read again this frame. It is read when the live key is not the
        /// one on screen, except while a read for that same key failed less than <see cref="FieldsRetrySeconds"/> ago:
        /// a failing native read is not asked again every frame the editor is open (it is asked again after the wait,
        /// or as soon as the room's key is another one).
        /// </summary>
        internal static bool FieldsReadWanted(int liveKey, int shownKey, int failedKey, double now, double retryAt) =>
            liveKey != shownKey && !(liveKey == failedKey && now < retryAt);
        private static int LiveMapId => FieldListMap(GameHost.Instance?.View.Current?.World.Map ?? -1,
            EncounterMapTracker.Shared.Map, EncounterMapTracker.Shared.Asked);

        /// <summary>Brings the shared lookup up to date for the room the game is in (once a room, at control): the editor
        /// is one of its readers.</summary>
        private static void StepEncounterMap()
        {
            var s = GameHost.Instance?.View.Current;
            EncounterMapTracker.Shared.Step(GameHost.Instance?.Game, s?.World.Map ?? -1, s != null && SceneHold.PlayerControl(s.World));
        }

        internal void ReloadMonsters(int? selectId = null)
        {
            string gameDir = GameDir;
            if (string.IsNullOrEmpty(gameDir)) { SetStatus("Game directory unavailable."); return; }
            try
            {
                string json = FfxGame.EditorMonstersList(gameDir, ModsDir, LanguageCode);
                _state.LoadMonstersListJson(json);
                UpdateModBadge();
                RefreshMonstersList();
                int target = selectId ?? (_filteredMonsters.Count > 0 ? _filteredMonsters[0].Id : -1);
                if (target >= 0) SelectMonsterById(target);
            }
            catch (Exception e) { SetStatus("Load monsters failed: " + e.Message); }
        }

        private void LoadMonsterRecord(int id)
        {
            string gameDir = GameDir;
            if (string.IsNullOrEmpty(gameDir)) return;
            try
            {
                string json = FfxGame.EditorMonsterGet(gameDir, ModsDir, LanguageCode, id);
                var rec = _state.LoadMonsterRecordJson(json);
                _preview?.SetModel(rec.Model);
                _monstersList?.RefreshItems();
                _monsterDetailDirty = false;
                RebuildMonsterDetail();
            }
            catch (Exception e) { SetStatus($"Load m{id:000} failed: {e.Message}"); }
        }

        internal bool SaveCurrentMonster()
        {
            var rec = _state.CurrentMonster;
            if (rec == null) return false;
            if (!rec.IsDirty) { SetStatus("No unsaved changes."); return true; }
            try
            {
                string json = FfxGame.EditorMonsterSave(GameDir, ModsDir, LanguageCode, rec.Id, rec.BuildSaveChangesJson());
                var res = JObject.Parse(json);
                bool restart = res.Value<bool?>("requires_restart") ?? false;
                bool immediate = res.Value<bool?>("applies_next_battle") ?? false;
                string note = restart
                    ? $"Saved {rec.Code} to {ModsDir}/ffxu-editor/files/... (kernel text takes effect on next start)"
                    : immediate
                        ? $"Saved {rec.Code} to ffxu-editor/files/... — applies immediately on next battle (Fight it!)"
                        : $"Saved {rec.Code} (matches original; mod file removed)";
                ReloadMonsters(selectId: rec.Id);
                SetStatus(note);
                Debug.Log("ffx enemy-editor: " + note);
                return true;
            }
            catch (Exception e) { SetStatus("Save failed: " + e.Message); return false; }
        }

        internal bool RevertCurrentMonster()
        {
            var rec = _state.CurrentMonster;
            if (rec == null) return false;
            try
            {
                FfxGame.EditorMonsterRevert(GameDir, ModsDir, LanguageCode, rec.Id);
                ReloadMonsters(selectId: rec.Id);
                SetStatus($"Reverted {rec.Code} to original archive values.");
                Debug.Log($"ffx enemy-editor: reverted {rec.Code}");
                return true;
            }
            catch (Exception e) { SetStatus("Revert failed: " + e.Message); return false; }
        }

        internal bool RevertWholeMod()
        {
            try
            {
                string json = FfxGame.EditorModRevertAll(GameDir, ModsDir, LanguageCode);
                var res = JObject.Parse(json);
                int n = res.Value<int?>("removed_files") ?? 0;
                ReloadMonsters(selectId: _state.CurrentMonster?.Id);
                ReloadFields(selectCurrentMap: false, selectFieldId: _state.CurrentField?.Id);
                SetStatus($"Deleted ffxu-editor mod ({n} file(s) removed); game back to original values.");
                Debug.Log($"ffx enemy-editor: reverted whole mod ({n} file(s))");
                return true;
            }
            catch (Exception e) { SetStatus("Revert mod failed: " + e.Message); return false; }
        }

        internal bool FightBattle(int field, int group, int formation, string label)
        {
            var host = GameHost.Instance;
            if (host?.Game is not { } game) { SetStatus("Game is not running."); return false; }
            if (host.View.Current is { World: { Battle: true } })
            {
                SetStatus("Already in a battle — finish or win it before starting another.");
                return false;
            }
            if (host.View.Current is { } cur && (cur.World.MapChange || !cur.World.PlayerControl || cur.Menus.MainMask != 0 || cur.Menus.EscMenu || cur.Menus.BattleEnd.Open))
            {
                SetStatus("Close menus/results and wait until the field is ready before starting a battle.");
                return false;
            }
            if (!game.RequestBattle(field, group, formation))
            {
                SetStatus($"Fight it ({field},{group},{formation}) failed: {game.LastError}");
                return false;
            }
            Debug.Log($"ffx enemy-editor: Fight it -> battle {field},{group},{formation} ({label})");
            Close();
            return true;
        }

        internal void ReloadFields(bool selectCurrentMap, int? selectFieldId = null)
        {
            string gameDir = GameDir;
            if (string.IsNullOrEmpty(gameDir)) return;
            int key = LiveMapId;
            try
            {
                string json = FfxGame.EditorFieldsList(gameDir, ModsDir, LanguageCode, key);
                _state.LoadFieldsListJson(json);
                _fieldsKey = key;
                _fieldsFailedKey = int.MinValue;
                RefreshFieldsList();
                int target = selectFieldId
                    ?? (selectCurrentMap && _state.CurrentMapFields.Count > 0 ? _state.CurrentMapFields[0]
                    : _filteredFields.Count > 0 ? _filteredFields[0].Id : -1);
                if (target >= 0) SelectFieldById(target);
            }
            catch (Exception e)
            {
                // review B547: the list on screen is still the old key's; this key waits before it is asked again
                _fieldsFailedKey = key;
                _fieldsRetryAt = Time.realtimeSinceStartupAsDouble + FieldsRetrySeconds;
                SetStatus("Load fields failed: " + e.Message);
            }
        }

        private void LoadFieldDetail(int fieldId)
        {
            try
            {
                string json = FfxGame.EditorFieldGet(GameDir, ModsDir, LanguageCode, fieldId);
                _state.LoadFieldDetailJson(json);
                SyncGroupDraft();
                _fieldsList?.RefreshItems();
                _fieldDetailDirty = false;
                RebuildFieldDetail();
            }
            catch (Exception e) { SetStatus($"Load field {fieldId} failed: {e.Message}"); }
        }

        private void SyncGroupDraft()
        {
            _draftWeights.Clear();
            var f = _state.CurrentField;
            if (f == null || f.Groups.Count == 0) { _draftSlots.Clear(); return; }
            if (_state.SelectedGroupIndex >= f.Groups.Count) _state.SelectedGroupIndex = 0;
            var grp = f.Groups[_state.SelectedGroupIndex];
            _draftRate = grp.Rate;
            _draftBattleMap = grp.BattleMap;
            for (int i = 0; i < grp.Formations.Count; i++) _draftWeights.Add(grp.Formations[i].Weight);
            SyncSelectedFormationDraft();
        }

        private void SyncSelectedFormationDraft()
        {
            _draftSlots.Clear();
            var f = _state.CurrentField;
            if (f == null || f.Groups.Count == 0 || _state.SelectedGroupIndex >= f.Groups.Count) return;
            var grp = f.Groups[_state.SelectedGroupIndex];
            if (_state.SelectedFormationIndex >= grp.Formations.Count) _state.SelectedFormationIndex = 0;
            if (grp.Formations.Count > 0)
            {
                var form = grp.Formations[_state.SelectedFormationIndex];
                _draftUnderwater = form.Underwater;
                _draftFootsteps = form.Footsteps;
                for (int i = 0; i < 8; i++)
                    _draftSlots.Add(i < form.Monsters.Count ? form.Monsters[i].Id : null);
            }
        }

        private void SaveCurrentGroup()
        {
            var f = _state.CurrentField;
            if (f == null || _state.SelectedGroupIndex >= f.Groups.Count) return;
            try
            {
                string args = EnemyEditorState.BuildGroupSaveJson(f.Id, _state.SelectedGroupIndex, _draftRate, _draftBattleMap, _draftWeights);
                FfxGame.EditorGroupSave(GameDir, ModsDir, LanguageCode, args);
                ReloadFields(false, f.Id);
                ReloadMonsters(_state.CurrentMonster?.Id);
                SetStatus($"Saved encounter group {f.Name} #{_state.SelectedGroupIndex} to btl.bin (takes effect on next start).");
            }
            catch (Exception e) { SetStatus("Save group failed: " + e.Message); }
        }

        private void SaveCurrentFormation()
        {
            var f = _state.CurrentField;
            if (f == null || _state.SelectedGroupIndex >= f.Groups.Count) return;
            var grp = f.Groups[_state.SelectedGroupIndex];
            if (_state.SelectedFormationIndex >= grp.Formations.Count) return;
            var form = grp.Formations[_state.SelectedFormationIndex];
            try
            {
                string args = EnemyEditorState.BuildFormationSaveJson(form.File, _draftSlots, _draftUnderwater, _draftFootsteps);
                FfxGame.EditorFormationSave(GameDir, ModsDir, LanguageCode, args);
                ReloadFields(false, f.Id);
                ReloadMonsters(_state.CurrentMonster?.Id);
                SetStatus($"Saved formation {form.File}.bin — applies immediately on next battle.");
            }
            catch (Exception e) { SetStatus("Save formation failed: " + e.Message); }
        }

        private void RevertFormationFile(string name)
        {
            var f = _state.CurrentField;
            if (f == null) return;
            try
            {
                FfxGame.EditorFormationRevert(GameDir, ModsDir, LanguageCode, name);
                ReloadFields(false, f.Id);
                ReloadMonsters(_state.CurrentMonster?.Id);
                SetStatus($"Reverted {name} to original archive copy.");
            }
            catch (Exception e) { SetStatus("Revert failed: " + e.Message); }
        }

        // ---- UI Construction ------------------------------------------------------------------------------------

        protected override void BuildContent(VisualElement layer)
        {
            var bar = MakeTopBar("Enemies & Formations Editor");
            layer.Add(bar);

            _tabEnemiesBtn = MakeButton("Enemies", () => { _mode = Mode.Enemies; ApplyMode(); });
            _tabFormationsBtn = MakeButton("Formations & Encounters", () => { _mode = Mode.Formations; ApplyMode(); });
            bar.Add(_tabEnemiesBtn);
            bar.Add(_tabFormationsBtn);
            bar.Add(new VisualElement { style = { flexGrow = 1 } });

            _modBadgeLabel = MakeLabel("Mod: ffxu-editor (0 files)", 13, TextSub);
            _modBadgeLabel.style.marginRight = 10;
            bar.Add(_modBadgeLabel);

            _revertModBtn = MakeButton("Revert Whole Mod", () => RevertWholeMod(), ButtonDangerBg);
            _revertModBtn.style.marginRight = 8;
            bar.Add(_revertModBtn);

            _closeBtn = MakeCloseButton();
            bar.Add(_closeBtn);

            var body = new VisualElement { style = { flexGrow = 1, flexDirection = FlexDirection.Row, minHeight = 0 } };
            layer.Add(body);
            _enemiesPane = BuildEnemiesPane();
            _formationsPane = BuildFormationsPane();
            body.Add(_enemiesPane);
            body.Add(_formationsPane);
        }

        private VisualElement BuildEnemiesPane()
        {
            var pane = new VisualElement { name = "enemies-pane", style = { flexGrow = 1, flexDirection = FlexDirection.Row, minHeight = 0 } };

            // Left list column
            var left = new VisualElement { style = { width = 330, minWidth = 280, flexShrink = 0, flexDirection = FlexDirection.Column, backgroundColor = PanelBg, marginRight = 10, paddingLeft = 8, paddingRight = 8, paddingTop = 8, paddingBottom = 8 } };
            SetBorder(left, SubtleBorder);
            pane.Add(left);

            var filterRow = MakeRow(Color.clear, 30);
            filterRow.style.marginBottom = 6;
            _monsterSearchField = MakeTextField("Search id, name, or battle...", v => { _state.MonsterSearch = v; RefreshMonstersList(); });
            _monsterSearchField.style.flexGrow = 1;
            _monsterSearchField.style.flexShrink = 1;
            _monsterSearchField.style.minWidth = 0;
            _monsterSearchField.style.marginRight = 6;
            filterRow.Add(_monsterSearchField);

            _onlyModBtn = MakeButton("Edited", () =>
            {
                _state.OnlyModifiedMonsters = !_state.OnlyModifiedMonsters;
                StyleToggleButton(_onlyModBtn!, _state.OnlyModifiedMonsters);
                RefreshMonstersList();
            });
            _onlyModBtn.style.flexShrink = 0;
            _onlyModBtn.style.marginRight = 0;
            filterRow.Add(_onlyModBtn);
            left.Add(filterRow);

            _monstersList = new ListView(_filteredMonsters, 46, MakeMonsterRow, BindMonsterRow)
            {
                selectionType = SelectionType.Single,
                showAlternatingRowBackgrounds = AlternatingRowBackground.None,
            };
            _monstersList.style.flexGrow = 1;
            _monstersList.selectionChanged += sel =>
            {
                foreach (var obj in sel)
                    if (obj is EnemyListRow row) { LoadMonsterRecord(row.Id); break; }
            };
            left.Add(_monstersList);

            // Right detail host
            _monsterDetailHost = new VisualElement { name = "monster-detail", style = { flexGrow = 1, flexDirection = FlexDirection.Column, backgroundColor = PanelBg, minWidth = 0, minHeight = 0, paddingLeft = 12, paddingRight = 12, paddingTop = 10, paddingBottom = 10 } };
            SetBorder(_monsterDetailHost, SubtleBorder);
            pane.Add(_monsterDetailHost);

            return pane;
        }

        private VisualElement BuildFormationsPane()
        {
            var pane = new VisualElement { name = "formations-pane", style = { flexGrow = 1, flexDirection = FlexDirection.Row, minHeight = 0 } };

            var left = new VisualElement { style = { width = 330, minWidth = 280, flexShrink = 0, flexDirection = FlexDirection.Column, backgroundColor = PanelBg, marginRight = 10, paddingLeft = 8, paddingRight = 8, paddingTop = 8, paddingBottom = 8 } };
            SetBorder(left, SubtleBorder);
            pane.Add(left);

            var filterRow = MakeRow(Color.clear, 30);
            filterRow.style.marginBottom = 6;
            _fieldSearchField = MakeTextField("Search field name or map...", v => { _state.FieldSearch = v; RefreshFieldsList(); });
            _fieldSearchField.style.flexGrow = 1;
            _fieldSearchField.style.flexShrink = 1;
            _fieldSearchField.style.minWidth = 0;
            _fieldSearchField.style.marginRight = 6;
            filterRow.Add(_fieldSearchField);

            _onlyCurMapBtn = MakeButton("Current map", () =>
            {
                _state.OnlyCurrentMap = !_state.OnlyCurrentMap;
                StyleToggleButton(_onlyCurMapBtn!, _state.OnlyCurrentMap);
                RefreshFieldsList();
            });
            _onlyCurMapBtn.style.flexShrink = 0;
            _onlyCurMapBtn.style.marginRight = 0;
            filterRow.Add(_onlyCurMapBtn);
            left.Add(filterRow);

            _fieldsList = new ListView(_filteredFields, 44, MakeFieldRow, BindFieldRow)
            {
                selectionType = SelectionType.Single,
                showAlternatingRowBackgrounds = AlternatingRowBackground.None,
            };
            _fieldsList.style.flexGrow = 1;
            _fieldsList.selectionChanged += sel =>
            {
                foreach (var obj in sel)
                    if (obj is EncounterFieldRow row) { LoadFieldDetail(row.Id); break; }
            };
            left.Add(_fieldsList);

            _fieldsDetailHost = new VisualElement { name = "field-detail", style = { flexGrow = 1, flexDirection = FlexDirection.Column, backgroundColor = PanelBg, minWidth = 0, minHeight = 0, paddingLeft = 12, paddingRight = 12, paddingTop = 10, paddingBottom = 10 } };
            SetBorder(_fieldsDetailHost, SubtleBorder);
            pane.Add(_fieldsDetailHost);

            return pane;
        }

        private void ApplyMode()
        {
            if (_enemiesPane != null)
            {
                if (_mode != Mode.Enemies) BlurDescendant(_enemiesPane);
                Ui.Show(_enemiesPane, _mode == Mode.Enemies);
            }
            if (_formationsPane != null)
            {
                if (_mode != Mode.Formations) BlurDescendant(_formationsPane);
                Ui.Show(_formationsPane, _mode == Mode.Formations);
            }
            if (_tabEnemiesBtn != null) StyleToggleButton(_tabEnemiesBtn, _mode == Mode.Enemies);
            if (_tabFormationsBtn != null) StyleToggleButton(_tabFormationsBtn, _mode == Mode.Formations);
            if (_mode == Mode.Formations && _fieldDetailDirty) { _fieldDetailDirty = false; RebuildFieldDetail(); }
            else if (_mode == Mode.Enemies && _monsterDetailDirty) { _monsterDetailDirty = false; RebuildMonsterDetail(); }
        }

        private void UpdateModBadge()
        {
            if (_modBadgeLabel != null)
                _modBadgeLabel.text = $"Mod: {_state.ModId} ({_state.ModFileCount} file{(_state.ModFileCount == 1 ? "" : "s")})";
        }

        private void RefreshMonstersList()
        {
            _filteredMonsters.Clear();
            _filteredMonsters.AddRange(_state.FilterMonsters());
            _monstersList?.Rebuild();
        }

        private void RefreshFieldsList()
        {
            _filteredFields.Clear();
            _filteredFields.AddRange(_state.FilterFields());
            _fieldsList?.Rebuild();
        }

        // ---- List Row Builders ----------------------------------------------------------------------------------

        private static VisualElement MakeMonsterRow()
        {
            var row = new VisualElement { style = { flexDirection = FlexDirection.Column, justifyContent = Justify.Center, paddingLeft = 8, paddingRight = 8, borderBottomWidth = 1, borderBottomColor = SubtleBorder } };
            var top = new VisualElement { style = { flexDirection = FlexDirection.Row, justifyContent = Justify.SpaceBetween } };
            var name = MakeLabel("", 14, TextCream, bold: true);
            name.name = "m-name";
            var hp = MakeLabel("", 13, TextGold);
            hp.name = "m-hp";
            top.Add(name);
            top.Add(hp);
            var sub = MakeLabel("", 11, TextSub);
            sub.name = "m-sub";
            row.Add(top);
            row.Add(sub);
            return row;
        }

        private void BindMonsterRow(VisualElement ve, int index)
        {
            if ((uint)index >= (uint)_filteredMonsters.Count) return;
            var r = _filteredMonsters[index];
            bool sel = _state.CurrentMonster != null && _state.CurrentMonster.Id == r.Id;
            ve.style.backgroundColor = sel ? RowSelectedBg : r.Modified ? RowModBg : Color.clear;
            ve.Q<Label>("m-name").text = $"{r.Code}  {r.Name}{(r.Modified ? " *" : "")}";
            ve.Q<Label>("m-hp").text = r.Hp != r.OriginalHp ? $"{r.Hp} HP (orig {r.OriginalHp})" : $"{r.Hp} HP";
            string battleNote = r.BattleCount == 0
                ? "no formations"
                : r.Battles.Count > 0 ? $"{r.BattleCount} battle{(r.BattleCount == 1 ? "" : "s")} · {r.Battles[0].FieldName}" : $"{r.BattleCount} battles";
            ve.Q<Label>("m-sub").text = battleNote;
        }

        private static VisualElement MakeFieldRow()
        {
            var row = new VisualElement { style = { flexDirection = FlexDirection.Column, justifyContent = Justify.Center, paddingLeft = 8, paddingRight = 8, borderBottomWidth = 1, borderBottomColor = SubtleBorder } };
            var top = new VisualElement { style = { flexDirection = FlexDirection.Row, justifyContent = Justify.SpaceBetween } };
            var name = MakeLabel("", 14, TextCream, bold: true);
            name.name = "f-name";
            var badge = MakeLabel("", 11, TextLit);
            badge.name = "f-badge";
            top.Add(name);
            top.Add(badge);
            var sub = MakeLabel("", 11, TextSub);
            sub.name = "f-sub";
            row.Add(top);
            row.Add(sub);
            return row;
        }

        private void BindFieldRow(VisualElement ve, int index)
        {
            if ((uint)index >= (uint)_filteredFields.Count) return;
            var r = _filteredFields[index];
            bool sel = _state.CurrentField != null && _state.CurrentField.Id == r.Id;
            ve.style.backgroundColor = sel ? RowSelectedBg : r.Modified ? RowModBg : Color.clear;
            ve.Q<Label>("f-name").text = $"#{r.Id}  {r.Name}{(r.Modified ? " *" : "")}";
            ve.Q<Label>("f-badge").text = r.IsCurrentMap ? "CURRENT MAP" : r.Random ? "random" : "";
            string shared = string.IsNullOrEmpty(r.SharedWith) ? "" : $" · shares {r.SharedWith}";
            ve.Q<Label>("f-sub").text = $"map {r.Map} · {r.Groups} grp · {r.Formations} form{shared}";
        }

        // ---- Monster Detail Builder -----------------------------------------------------------------------------

        private void RebuildMonsterDetail()
        {
            if (_monsterDetailHost == null) return;
            _monsterDetailHost.Clear();
            var rec = _state.CurrentMonster;
            if (rec == null)
            {
                _monsterDetailHost.Add(MakeLabel("Select a monster from the list.", 14, TextSub));
                return;
            }

            // Header bar with actions + Fight it
            var header = MakeRow(CardBg, 40);
            header.style.paddingLeft = 10; header.style.paddingRight = 10;
            header.style.marginBottom = 8;
            SetBorder(header, SubtleBorder);

            string titleText = $"{rec.Code} · {rec.GetString("name")}";
            var title = MakeLabel(titleText, 16, TextGold, bold: true);
            title.style.marginRight = 10;
            header.Add(title);

            _monsterStatusPill = MakeLabel("", 11, TextDim, bold: true);
            _monsterStatusPill.style.marginRight = 12;
            UpdateMonsterStatusPill(rec);
            header.Add(_monsterStatusPill);

            header.Add(new VisualElement { style = { flexGrow = 1 } });

            if (rec.Battles.Count > 0)
            {
                if (_state.SelectedBattleIndex >= rec.Battles.Count) _state.SelectedBattleIndex = 0;
                var b = rec.Battles[_state.SelectedBattleIndex];
                var fightBtn = MakeButton($"Fight it ({b.FieldName})", () => FightBattle(b.Field, b.Group, b.Formation, $"{rec.Code} in {b.File}"), ButtonFightBg);
                fightBtn.style.marginRight = 6;
                header.Add(fightBtn);
            }

            var saveBtn = MakeButton("Save", () => SaveCurrentMonster(), ButtonActiveBg);
            saveBtn.style.marginRight = 6;
            header.Add(saveBtn);

            var revBtn = MakeButton("Revert Monster", () => RevertCurrentMonster(), ButtonDangerBg);
            header.Add(revBtn);
            _monsterDetailHost.Add(header);

            // Top summary row: 3D model preview beside battles list
            var topSummary = new VisualElement { style = { flexDirection = FlexDirection.Row, height = 176, flexShrink = 0, marginBottom = 8 } };

            var previewBox = new VisualElement { style = { width = 176, height = 176, flexShrink = 0, backgroundColor = CardBg, marginRight = 10, alignItems = Align.Center, justifyContent = Justify.Center, flexDirection = FlexDirection.Column } };
            SetBorder(previewBox, BorderColor);
            _previewImage = new Image { scaleMode = ScaleMode.ScaleToFit, style = { width = 152, height = 152 } };
            if (_preview != null && _preview.Ready && _preview.Texture != null) LivePicture.Show(_previewImage, _preview.Texture);
            _previewCaption = MakeLabel(string.IsNullOrEmpty(rec.Model) ? "No 3D model" : rec.Model, 11, TextSub);
            previewBox.Add(_previewImage);
            previewBox.Add(_previewCaption);
            topSummary.Add(previewBox);

            var battlesBox = new VisualElement { style = { flexGrow = 1, backgroundColor = CardBg, paddingLeft = 10, paddingRight = 10, paddingTop = 6, paddingBottom = 6, flexDirection = FlexDirection.Column } };
            SetBorder(battlesBox, SubtleBorder);
            battlesBox.Add(MakeLabel($"Battles containing {rec.Code} ({rec.Battles.Count})  —  archive: {rec.ArchivePath}", 12, TextGold, bold: true));
            var battlesScroll = new ScrollView(ScrollViewMode.Vertical) { style = { flexGrow = 1, marginTop = 4 } };
            if (rec.Battles.Count == 0)
            {
                battlesScroll.Add(MakeLabel("Not placed in any encounter formation.", 12, TextDim));
            }
            else
            {
                for (int i = 0; i < rec.Battles.Count; i++)
                {
                    int idx = i;
                    var b = rec.Battles[i];
                    var brow = MakeRow(idx == _state.SelectedBattleIndex ? RowSelectedBg : Color.clear, 26);
                    brow.style.paddingLeft = 6; brow.style.paddingRight = 6;
                    var blbl = MakeLabel($"{b.FieldName}  (field {b.Field}, grp {b.Group}, form {b.Formation} · {b.File})", 12, TextCream);
                    blbl.style.flexGrow = 1;
                    brow.Add(blbl);
                    var pickBtn = MakeButton(idx == _state.SelectedBattleIndex ? "Selected" : "Pick", () => { _state.SelectedBattleIndex = idx; RebuildMonsterDetail(); });
                    pickBtn.style.height = 22;
                    pickBtn.style.marginRight = 4;
                    var goFormBtn = MakeButton("Open Field", () => { _mode = Mode.Formations; ApplyMode(); SelectFieldById(b.Field); });
                    goFormBtn.style.height = 22;
                    brow.Add(pickBtn);
                    brow.Add(goFormBtn);
                    battlesScroll.Add(brow);
                }
            }
            battlesBox.Add(battlesScroll);
            topSummary.Add(battlesBox);
            _monsterDetailHost.Add(topSummary);

            // Field group filter bar
            var groupBar = MakeRow(Color.clear, 28);
            groupBar.style.marginBottom = 6;
            foreach (var g in EnemyEditorState.FieldGroups)
            {
                string groupName = g;
                var gb = MakeButton(groupName, () => { _state.ActiveFieldGroup = groupName; RebuildMonsterDetail(); });
                StyleToggleButton(gb, _state.ActiveFieldGroup == groupName);
                gb.style.marginRight = 4;
                groupBar.Add(gb);
            }
            _monsterDetailHost.Add(groupBar);

            // Editable fields scroll view
            var scroll = new ScrollView(ScrollViewMode.Vertical) { style = { flexGrow = 1, minHeight = 0 } };
            string lastGroup = "";
            for (int i = 0; i < rec.Fields.Count; i++)
            {
                var f = rec.Fields[i];
                if (_state.ActiveFieldGroup != "All" && f.Group != _state.ActiveFieldGroup) continue;
                if (f.Group != lastGroup)
                {
                    lastGroup = f.Group;
                    var gh = MakeLabel(f.Group.ToUpperInvariant(), 12, TextGold, bold: true);
                    gh.style.marginTop = 8; gh.style.marginBottom = 4;
                    scroll.Add(gh);
                }
                scroll.Add(BuildFieldRow(rec, f));
            }
            _monsterDetailHost.Add(scroll);
        }

        private void UpdateMonsterStatusPill(EnemyMonsterRecord rec)
        {
            if (_monsterStatusPill == null) return;
            var (text, color) = EditorUi.StatusPill(rec);
            _monsterStatusPill.text = text;
            _monsterStatusPill.style.color = color;
        }

        private VisualElement BuildFieldRow(EnemyMonsterRecord rec, EditorField f) =>
            EditorUi.FieldRow(rec, f, () => UpdateMonsterStatusPill(rec), RebuildMonsterDetail);

        // ---- Field & Formations Detail Builder ------------------------------------------------------------------

        private void RebuildFieldDetail()
        {
            if (_fieldsDetailHost == null) return;
            _fieldsDetailHost.Clear();
            var field = _state.CurrentField;
            if (field == null)
            {
                _fieldsDetailHost.Add(MakeLabel("Select a battle field from the list.", 14, TextSub));
                return;
            }

            var header = MakeRow(CardBg, 38);
            header.style.paddingLeft = 10; header.style.paddingRight = 10;
            header.style.marginBottom = 8;
            SetBorder(header, SubtleBorder);

            header.Add(MakeLabel($"Field #{field.Id} · {field.Name} (map {field.Map})", 15, TextGold, bold: true));
            if (field.SharedWith.Count > 0)
            {
                var sh = MakeLabel("  shares block with: " + string.Join(", ", field.SharedWith), 12, TextSub);
                header.Add(sh);
            }
            header.Add(new VisualElement { style = { flexGrow = 1 } });
            if (field.BtlModified)
                header.Add(MakeButton("Revert btl.bin", () => RevertFormationFile("btl.bin"), ButtonDangerBg));
            _fieldsDetailHost.Add(header);

            if (field.Groups.Count == 0)
            {
                _fieldsDetailHost.Add(MakeLabel("This field has no encounter groups.", 13, TextSub));
                return;
            }

            // Group tabs
            var gbar = MakeRow(Color.clear, 28);
            gbar.style.marginBottom = 8;
            for (int gi = 0; gi < field.Groups.Count; gi++)
            {
                int idx = gi;
                var gb = MakeButton($"Group {gi} (rate {field.Groups[gi].Rate})", () =>
                {
                    _state.SelectedGroupIndex = idx;
                    _state.SelectedFormationIndex = 0;
                    SyncGroupDraft();
                    RebuildFieldDetail();
                });
                StyleToggleButton(gb, gi == _state.SelectedGroupIndex);
                gb.style.marginRight = 4;
                gbar.Add(gb);
            }
            _fieldsDetailHost.Add(gbar);

            var grp = field.Groups[_state.SelectedGroupIndex];
            var scroll = new ScrollView(ScrollViewMode.Vertical) { style = { flexGrow = 1, minHeight = 0 } };

            // Group settings card (btl.bin)
            var grpCard = new VisualElement { style = { backgroundColor = CardBg, paddingLeft = 10, paddingRight = 10, paddingTop = 8, paddingBottom = 8, marginBottom = 10 } };
            SetBorder(grpCard, SubtleBorder);
            var grpHead = MakeRow(Color.clear, 28);
            grpHead.Add(MakeLabel($"Group {grp.Index} encounter settings (btl.bin — takes effect on next start)", 13, TextGold, bold: true));
            grpHead.Add(new VisualElement { style = { flexGrow = 1 } });
            grpHead.Add(MakeButton("Save Group", SaveCurrentGroup, ButtonActiveBg));
            grpCard.Add(grpHead);

            var rateRow = MakeRow(Color.clear, 28);
            rateRow.style.marginTop = 6;
            rateRow.Add(MakeLabel("Encounter rate (0-255):", 12, TextCream));
            var rateField = new TextField { value = _draftRate.ToString(CultureInfo.InvariantCulture), style = { width = 80, marginLeft = 8, marginRight = 12 } };
            StyleTextField(rateField);
            rateField.RegisterValueChangedCallback(ev => { if (int.TryParse(ev.newValue, out int v)) _draftRate = Mathf.Clamp(v, 0, 255); });
            rateRow.Add(rateField);
            if (_draftRate != grp.OriginalRate) rateRow.Add(MakeLabel($"orig: {grp.OriginalRate}", 12, TextGold));

            var bmLbl = MakeLabel("Battle map:", 12, TextCream);
            bmLbl.style.marginLeft = 16;
            rateRow.Add(bmLbl);
            var bmField = new TextField { value = _draftBattleMap.ToString(CultureInfo.InvariantCulture), style = { width = 90, marginLeft = 8, marginRight = 10 } };
            StyleTextField(bmField);
            bmField.RegisterValueChangedCallback(ev => { if (int.TryParse(ev.newValue, out int v)) _draftBattleMap = Mathf.Clamp(v, 0, 65535); });
            rateRow.Add(bmField);
            if (_draftBattleMap != grp.OriginalBattleMap) rateRow.Add(MakeLabel($"orig: {grp.OriginalBattleMap}", 12, TextGold));
            grpCard.Add(rateRow);

            // Formations in this group + weights
            int totalWeight = 0;
            for (int k = 0; k < _draftWeights.Count; k++) totalWeight += _draftWeights[k];
            for (int k = 0; k < grp.Formations.Count; k++)
            {
                int pos = k;
                var fm = grp.Formations[k];
                int w = pos < _draftWeights.Count ? _draftWeights[pos] : fm.Weight;
                double pct = totalWeight > 0 ? (w * 100.0 / totalWeight) : 0.0;
                var frow = MakeRow(pos == _state.SelectedFormationIndex ? RowSelectedBg : Color.clear, 30);
                frow.style.marginTop = 4; frow.style.paddingLeft = 6; frow.style.paddingRight = 6;

                var selBtn = MakeButton($"{fm.File}{(fm.Modified ? " *" : "")}", () =>
                {
                    _state.SelectedFormationIndex = pos;
                    SyncSelectedFormationDraft();
                    RebuildFieldDetail();
                });
                StyleToggleButton(selBtn, pos == _state.SelectedFormationIndex);
                selBtn.style.width = 130; selBtn.style.marginRight = 8;
                frow.Add(selBtn);

                frow.Add(MakeLabel("Weight (0-15):", 12, TextSub));
                var wf = new TextField { value = w.ToString(CultureInfo.InvariantCulture), style = { width = 54, marginLeft = 6, marginRight = 8 } };
                StyleTextField(wf);
                wf.RegisterValueChangedCallback(ev =>
                {
                    if (int.TryParse(ev.newValue, out int val) && pos < _draftWeights.Count)
                        _draftWeights[pos] = Mathf.Clamp(val, 0, 15);
                });
                frow.Add(wf);
                frow.Add(MakeLabel($"{pct:F1}%{(w != fm.OriginalWeight ? $" (orig {fm.OriginalWeight})" : "")}", 12, w != fm.OriginalWeight ? TextGold : TextSub));
                frow.Add(new VisualElement { style = { flexGrow = 1 } });

                var fbtn = MakeButton("Fight it", () => FightBattle(field.Id, grp.Index, pos, fm.File), ButtonFightBg);
                fbtn.style.height = 24;
                frow.Add(fbtn);
                grpCard.Add(frow);
            }
            scroll.Add(grpCard);

            // Selected Formation editor card (applies immediately on next battle)
            if (_state.SelectedFormationIndex < grp.Formations.Count)
            {
                var form = grp.Formations[_state.SelectedFormationIndex];
                var formCard = new VisualElement { style = { backgroundColor = CardBg, paddingLeft = 10, paddingRight = 10, paddingTop = 8, paddingBottom = 8 } };
                SetBorder(formCard, BorderColor);

                var fhead = MakeRow(Color.clear, 30);
                fhead.Add(MakeLabel($"Formation {form.File}.bin (applies on next battle)", 13, TextGold, bold: true));
                fhead.Add(new VisualElement { style = { flexGrow = 1 } });
                var fFight = MakeButton("Fight it", () => FightBattle(field.Id, grp.Index, _state.SelectedFormationIndex, form.File), ButtonFightBg);
                fFight.style.marginRight = 6;
                fhead.Add(fFight);
                var fSave = MakeButton("Save Formation", SaveCurrentFormation, ButtonActiveBg);
                fSave.style.marginRight = 6;
                fhead.Add(fSave);
                if (form.Modified)
                    fhead.Add(MakeButton("Revert Formation", () => RevertFormationFile(form.File), ButtonDangerBg));
                formCard.Add(fhead);

                var flagsRow = MakeRow(Color.clear, 28);
                flagsRow.style.marginTop = 6;
                var uwBtn = MakeButton(_draftUnderwater ? "Underwater: YES" : "Underwater: NO", () =>
                {
                    _draftUnderwater = !_draftUnderwater;
                    RebuildFieldDetail();
                });
                StyleToggleButton(uwBtn, _draftUnderwater);
                flagsRow.Add(uwBtn);
                if (_draftUnderwater != form.OriginalUnderwater)
                {
                    var uo = MakeLabel($" orig: {(form.OriginalUnderwater ? "YES" : "NO")}", 12, TextGold);
                    flagsRow.Add(uo);
                }

                var fsLbl = MakeLabel("Footsteps (0-255):", 12, TextCream);
                fsLbl.style.marginLeft = 16;
                flagsRow.Add(fsLbl);
                var fsField = new TextField { value = _draftFootsteps.ToString(CultureInfo.InvariantCulture), style = { width = 70, marginLeft = 6, marginRight = 8 } };
                StyleTextField(fsField);
                fsField.RegisterValueChangedCallback(ev => { if (int.TryParse(ev.newValue, out int v)) _draftFootsteps = Mathf.Clamp(v, 0, 255); });
                flagsRow.Add(fsField);
                if (_draftFootsteps != form.OriginalFootsteps) flagsRow.Add(MakeLabel($"orig: {form.OriginalFootsteps}", 12, TextGold));
                formCard.Add(flagsRow);

                // Monster choices list: index 0 = (empty), 1.. = field.MonsterOptions
                var choiceLabels = new List<string>(field.MonsterOptions.Count + 1) { "(empty)" };
                for (int i = 0; i < field.MonsterOptions.Count; i++) choiceLabels.Add(field.MonsterOptions[i].Label);

                for (int slot = 0; slot < 8; slot++)
                {
                    int s = slot;
                    int? curId = s < _draftSlots.Count ? _draftSlots[s] : null;
                    int? origId = s < form.Monsters.Count ? form.Monsters[s].OriginalId : null;
                    string origName = s < form.Monsters.Count ? form.Monsters[s].OriginalName : "(empty)";
                    int selIdx = 0;
                    if (curId.HasValue)
                    {
                        for (int oi = 0; oi < field.MonsterOptions.Count; oi++)
                            if (field.MonsterOptions[oi].Value == curId.Value) { selIdx = oi + 1; break; }
                    }
                    bool changed = curId != origId;
                    var srow = MakeRow(changed ? RowModBg : Color.clear, 30);
                    srow.style.marginTop = 4; srow.style.paddingLeft = 6; srow.style.paddingRight = 6;
                    var slbl = MakeLabel($"Slot {s}", 12, changed ? TextGold : TextCream, bold: changed);
                    slbl.style.width = 64;
                    srow.Add(slbl);

                    var dd = new DropdownField(choiceLabels, selIdx) { style = { width = 260 } };
                    StyleDropdown(dd);
                    dd.RegisterValueChangedCallback(_ =>
                    {
                        int idx = dd.index;
                        while (_draftSlots.Count <= s) _draftSlots.Add(null);
                        _draftSlots[s] = idx <= 0 ? (int?)null : (int)field.MonsterOptions[idx - 1].Value;
                        RebuildFieldDetail();
                    });
                    srow.Add(dd);

                    if (changed)
                    {
                        var ol = MakeLabel("  orig: " + origName, 12, TextGold);
                        srow.Add(ol);
                    }
                    formCard.Add(srow);
                }
                scroll.Add(formCard);
            }

            _fieldsDetailHost.Add(scroll);
        }

        // ---- Small UI helpers: the shared ones (EditorUi, lane B138) ------------------------------------------

        private static VisualElement MakeRow(Color bg, float height) => EditorUi.MakeRow(bg, height);
        private static Label MakeLabel(string text, int size, Color color, bool bold = false) => EditorUi.MakeLabel(text, size, color, bold);
        private static Button MakeButton(string text, Action onClick, Color? bg = null) => EditorUi.MakeButton(text, onClick, bg);
        private static void StyleToggleButton(Button b, bool active) => EditorUi.StyleToggleButton(b, active);
        private static TextField MakeTextField(string placeholder, Action<string> onChange) => EditorUi.MakeTextField(placeholder, onChange);
        private static void StyleTextField(TextField tf) => EditorUi.StyleTextField(tf);
        private static void StyleDropdown(DropdownField dd) => EditorUi.StyleDropdown(dd);
        private static void SetBorder(VisualElement ve, Color c) => EditorUi.SetBorder(ve, c);
    }
}
