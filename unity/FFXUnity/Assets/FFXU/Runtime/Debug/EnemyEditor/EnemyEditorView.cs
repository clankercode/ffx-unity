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
    public sealed class EnemyEditorView : MonoBehaviour
    {
        public static EnemyEditorView? Instance { get; private set; }
        public static bool Open => Instance != null && (Instance._open || Instance._captured);

        private enum Mode { Enemies, Formations }

        // Palette harmonized with AtelView / RoomGraphView.
        private static readonly Color BgColor = new Color32(0x0b, 0x1b, 0x24, 248);
        private static readonly Color PanelBg = new Color32(0x0e, 0x23, 0x2e, 255);
        private static readonly Color BarBg = new Color32(0x10, 0x2c, 0x38, 255);
        private static readonly Color CardBg = new Color32(0x12, 0x2d, 0x3a, 255);
        private static readonly Color InputBg = new Color32(0x09, 0x18, 0x20, 255);
        private static readonly Color BorderColor = new Color32(0x3e, 0x6c, 0x73, 255);
        private static readonly Color SubtleBorder = new Color32(0x21, 0x43, 0x4d, 255);
        private static readonly Color ButtonBg = new Color32(0x1c, 0x41, 0x4b, 255);
        private static readonly Color ButtonActiveBg = new Color32(0x2d, 0x5c, 0x4a, 255);
        private static readonly Color ButtonDangerBg = new Color32(0x5b, 0x24, 0x24, 255);
        private static readonly Color ButtonFightBg = new Color32(0x61, 0x4a, 0x1c, 255);
        private static readonly Color RowSelectedBg = new Color32(0x19, 0x42, 0x50, 255);
        private static readonly Color RowModBg = new Color(0.85f, 0.65f, 0.20f, 0.14f);
        private static readonly Color TextCream = new Color32(0xf1, 0xe9, 0xcd, 255);
        private static readonly Color TextSub = new Color32(0x9c, 0xcb, 0xc0, 255);
        private static readonly Color TextDim = new Color32(0x63, 0x82, 0x8b, 255);
        private static readonly Color TextGold = new Color32(0xff, 0xd8, 0x6b, 255);
        private static readonly Color TextLit = new Color32(0x88, 0xf5, 0xc8, 255);

        private bool _open, _captured, _built;
        private Func<bool>? _previousClaim, _claim;
        private Mode _mode = Mode.Enemies;

        private readonly EnemyEditorState _state = new EnemyEditorState();
        private readonly List<EnemyListRow> _filteredMonsters = new List<EnemyListRow>();
        private readonly List<EncounterFieldRow> _filteredFields = new List<EncounterFieldRow>();
        private EnemyModelPreview? _preview;

        // UI Toolkit elements
        private VisualElement? _layer, _enemiesPane, _formationsPane;
        private VisualElement? _monsterDetailHost, _fieldsDetailHost;
        private Button? _tabEnemiesBtn, _tabFormationsBtn, _revertModBtn, _closeBtn;
        private Button? _onlyModBtn, _onlyCurMapBtn;
        private Label? _modBadgeLabel, _statusLabel, _previewCaption, _monsterStatusPill;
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
        internal bool IsOpen => _open;
        internal EnemyEditorState State => _state;
        internal string StatusText => _statusLabel?.text ?? "";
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

        private void Awake()
        {
            Instance = this;
            _previousClaim = PcMenuRouting.EscapeClaimed;
            _claim = () => Open || _previousClaim?.Invoke() == true;
            PcMenuRouting.EscapeClaimed = _claim;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            _preview?.Dispose();
            _preview = null;
            if (GameHost.Instance is { } host) host.Capture(this, false);
            _layer?.RemoveFromHierarchy();
            if (PcMenuRouting.EscapeClaimed == _claim) PcMenuRouting.EscapeClaimed = _previousClaim;
        }

        // ---- Open / Close ---------------------------------------------------------------------------------------

        internal void Show(GameHost host)
        {
            if (_open || Ui.Instance is not { } ui) return;
            if (!_built && !Build(ui.GetComponent<UIDocument>()?.rootVisualElement)) return;
            _open = true;
            if (!_captured) { _captured = true; host.Capture(this, true); }
            UiOrder.Forward(_layer!);
            Ui.Show(_layer, true);
            FfxuKeys.SetInputFocusable(_monsterSearchField, true);
            FfxuKeys.SetInputFocusable(_fieldSearchField, true);
            _preview ??= new EnemyModelPreview();

            ReloadMonsters(selectId: _state.CurrentMonster?.Id);
            ReloadFields(selectCurrentMap: _state.CurrentField == null);
            ApplyMode();
            Debug.Log($"ffx enemy-editor: opened (monsters={_state.Monsters.Count}, fields={_state.Fields.Count})");
        }

        internal void Close()
        {
            if (!_open) return;
            _open = false;
            _preview?.Dispose();
            _preview = null;
            if (_previewImage != null) _previewImage.image = null;
            if (_layer?.panel?.focusController?.focusedElement is VisualElement focused && (focused == _layer || _layer.Contains(focused)))
                focused.Blur();
            FfxuKeys.SetInputFocusable(_monsterSearchField, false);
            FfxuKeys.SetInputFocusable(_fieldSearchField, false);
            FfxuKeys.DisableFocusRecursive(_monsterDetailHost);
            FfxuKeys.DisableFocusRecursive(_fieldsDetailHost);
            if (_layer != null) Ui.Show(_layer, false);
            Debug.Log("ffx enemy-editor: closed");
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

        private void Update()
        {
            // Zero per-frame work while closed.
            if (!_open && !_captured) return;

            var host = GameHost.Instance;
            if (!_open)
            {
                var keys = Keyboard.current;
                var pad = Gamepad.current;
                var mouse = Mouse.current;
                bool held = keys != null && (keys.escapeKey.isPressed || FfxuKeys.Held(keys, FfxuAction.DebugLauncher))
                    || pad != null && pad.buttonEast.isPressed
                    || mouse != null && mouse.leftButton.isPressed;
                if (!held)
                {
                    _captured = false;
                    host?.Capture(this, false);
                    GameInput.BlockHeldInput();
                }
                return;
            }

            if (_mode == Mode.Enemies && _preview != null)
            {
                _preview.Tick(Time.unscaledDeltaTime, StateView3D.Instance?.Library, true);
                if (_previewImage != null)
                {
                    if (_preview.Ready && _preview.Texture != null)
                    {
                        if (!ReferenceEquals(_previewImage.image, _preview.Texture))
                            _previewImage.image = _preview.Texture;
                        if (_previewCaption != null) _previewCaption.text = _preview.ModelName + " (3D preview)";
                    }
                    else if (_preview.Failed)
                    {
                        _previewImage.image = null;
                        if (_previewCaption != null) _previewCaption.text = string.IsNullOrEmpty(_preview.ModelName) ? "No 3D model" : $"{_preview.ModelName} unavailable";
                    }
                    else
                    {
                        if (_previewCaption != null) _previewCaption.text = $"Loading {_preview.ModelName}...";
                    }
                }
            }

            var kb = Keyboard.current;
            var focused = _layer?.panel?.focusController?.focusedElement;
            bool typing = focused is TextField || (focused is VisualElement ve && ve.GetFirstAncestorOfType<TextField>() != null);
            if (!typing && kb != null && (kb.escapeKey.wasPressedThisFrame || FfxuKeys.Pressed(kb, FfxuAction.DebugLauncher)))
                Close();
            else if (typing && kb != null && kb.escapeKey.wasPressedThisFrame)
                focused?.Blur();
        }

        // ---- Paths & native data access -------------------------------------------------------------------------

        private static string GameDir => GameHost.Instance?.GameDirectory ?? Paths.Game ?? "";
        private static string ModsDir => FileModDiscovery.ResolveModsFolder(GameSettings.Arg);
        private static string LanguageCode
        {
            get
            {
                string lang = UserSettings.Effective().TextLanguage;
                return string.IsNullOrWhiteSpace(lang) ? "en" : lang;
            }
        }
        private static int LiveMapId => GameHost.Instance?.View.Current?.World.Map ?? -1;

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
            try
            {
                string json = FfxGame.EditorFieldsList(gameDir, ModsDir, LanguageCode, LiveMapId);
                _state.LoadFieldsListJson(json);
                RefreshFieldsList();
                int target = selectFieldId
                    ?? (selectCurrentMap && _state.CurrentMapFields.Count > 0 ? _state.CurrentMapFields[0]
                    : _filteredFields.Count > 0 ? _filteredFields[0].Id : -1);
                if (target >= 0) SelectFieldById(target);
            }
            catch (Exception e) { SetStatus("Load fields failed: " + e.Message); }
        }

        private void LoadFieldDetail(int fieldId)
        {
            try
            {
                string json = FfxGame.EditorFieldGet(GameDir, ModsDir, LanguageCode, fieldId);
                _state.LoadFieldDetailJson(json);
                SyncGroupDraft();
                _fieldsList?.RefreshItems();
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

        private bool Build(VisualElement? root)
        {
            if (root == null) return false;
            _layer = new VisualElement { name = "enemy-editor-layer", pickingMode = PickingMode.Position };
            _layer.style.position = Position.Absolute;
            _layer.style.left = 0; _layer.style.right = 0; _layer.style.top = 0; _layer.style.bottom = 0;
            _layer.style.backgroundColor = BgColor;
            _layer.style.flexDirection = FlexDirection.Column;
            _layer.style.paddingLeft = 14; _layer.style.paddingRight = 14;
            _layer.style.paddingTop = 10; _layer.style.paddingBottom = 10;
            UiOrder.AddFront(root, _layer);

            // Top bar
            var bar = MakeRow(BarBg, 40);
            bar.style.paddingLeft = 12; bar.style.paddingRight = 10;
            bar.style.borderBottomWidth = 1; bar.style.borderBottomColor = BorderColor;
            bar.style.marginBottom = 8;
            _layer.Add(bar);

            var title = MakeLabel("Enemies & Formations Editor", 17, TextGold, bold: true);
            title.style.marginRight = 16;
            bar.Add(title);

            _tabEnemiesBtn = MakeButton("Enemies", () => { _mode = Mode.Enemies; ApplyMode(); });
            _tabFormationsBtn = MakeButton("Formations & Encounters", () => { _mode = Mode.Formations; ApplyMode(); });
            bar.Add(_tabEnemiesBtn);
            bar.Add(_tabFormationsBtn);

            var spacer = new VisualElement { style = { flexGrow = 1 } };
            bar.Add(spacer);

            _modBadgeLabel = MakeLabel("Mod: ffxu-editor (0 files)", 13, TextSub);
            _modBadgeLabel.style.marginRight = 10;
            bar.Add(_modBadgeLabel);

            _revertModBtn = MakeButton("Revert Whole Mod", () => RevertWholeMod(), ButtonDangerBg);
            _revertModBtn.style.marginRight = 8;
            bar.Add(_revertModBtn);

            _closeBtn = MakeButton("× Close", Close);
            bar.Add(_closeBtn);

            // Body container
            var body = new VisualElement { style = { flexGrow = 1, flexDirection = FlexDirection.Row, minHeight = 0 } };
            _layer.Add(body);

            _enemiesPane = BuildEnemiesPane();
            _formationsPane = BuildFormationsPane();
            body.Add(_enemiesPane);
            body.Add(_formationsPane);

            // Status bar
            var footer = MakeRow(BarBg, 28);
            footer.style.marginTop = 8;
            footer.style.paddingLeft = 10; footer.style.paddingRight = 10;
            footer.style.borderTopWidth = 1; footer.style.borderTopColor = SubtleBorder;
            _statusLabel = MakeLabel("Edits save to <data>/mods/ffxu-editor/files/... — never the game folder.", 12, TextSub);
            footer.Add(_statusLabel);
            _layer.Add(footer);

            Ui.Show(_layer, false);
            _built = true;
            return true;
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
            if (_enemiesPane != null) Ui.Show(_enemiesPane, _mode == Mode.Enemies);
            if (_formationsPane != null) Ui.Show(_formationsPane, _mode == Mode.Formations);
            if (_tabEnemiesBtn != null) StyleToggleButton(_tabEnemiesBtn, _mode == Mode.Enemies);
            if (_tabFormationsBtn != null) StyleToggleButton(_tabFormationsBtn, _mode == Mode.Formations);
        }

        private void UpdateModBadge()
        {
            if (_modBadgeLabel != null)
                _modBadgeLabel.text = $"Mod: {_state.ModId} ({_state.ModFileCount} file{(_state.ModFileCount == 1 ? "" : "s")})";
        }

        private void SetStatus(string text)
        {
            if (_statusLabel != null) _statusLabel.text = text;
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
            if (_preview != null && _preview.Ready && _preview.Texture != null) _previewImage.image = _preview.Texture;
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
            _monsterStatusPill.text = rec.IsDirty ? "UNSAVED" : rec.Modified ? "MODIFIED" : "ORIGINAL";
            _monsterStatusPill.style.color = rec.IsDirty ? TextGold : rec.Modified ? TextLit : TextDim;
        }

        private VisualElement BuildFieldRow(EnemyMonsterRecord rec, EnemyFieldDef f)
        {
            bool changed = rec.IsChangedFromOriginal(f.Key);
            var row = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, paddingLeft = 8, paddingRight = 8, paddingTop = 5, paddingBottom = 5, borderBottomWidth = 1, borderBottomColor = SubtleBorder, backgroundColor = changed ? RowModBg : Color.clear } };

            var left = new VisualElement { style = { width = 270, flexShrink = 0, marginRight = 8, flexDirection = FlexDirection.Column } };
            string labelText = f.RequiresRestart ? f.Label + " (restart)" : f.Label;
            var nameLabel = MakeLabel(labelText, 13, changed ? TextGold : TextCream, bold: changed);
            left.Add(nameLabel);
            if (!string.IsNullOrEmpty(f.Doc))
            {
                var doc = MakeLabel(f.Doc, 11, TextDim);
                doc.style.whiteSpace = WhiteSpace.Normal;
                left.Add(doc);
            }
            row.Add(left);

            var origLabel = MakeLabel(changed ? "orig: " + rec.FormatValue(f, rec.GetOriginal(f.Key)) : "", 12, TextGold);
            origLabel.style.minWidth = 120;
            origLabel.style.marginLeft = 8;
            origLabel.style.unityTextAlign = TextAnchor.MiddleRight;

            var rf = MakeButton("↺", () =>
            {
                rec.RevertFieldToOriginal(f.Key);
                RebuildMonsterDetail();
            });
            rf.tooltip = "Revert this field to original";
            rf.style.marginLeft = 6;
            rf.style.marginRight = 0;
            rf.style.width = 28;
            rf.style.visibility = changed ? Visibility.Visible : Visibility.Hidden;

            void RefreshRowState()
            {
                bool ch = rec.IsChangedFromOriginal(f.Key);
                row.style.backgroundColor = ch ? RowModBg : Color.clear;
                nameLabel.style.color = ch ? TextGold : TextCream;
                nameLabel.style.unityFontStyleAndWeight = ch ? FontStyle.Bold : FontStyle.Normal;
                origLabel.text = ch ? "orig: " + rec.FormatValue(f, rec.GetOriginal(f.Key)) : "";
                rf.style.visibility = ch ? Visibility.Visible : Visibility.Hidden;
                UpdateMonsterStatusPill(rec);
            }

            var editorHost = new VisualElement { style = { flexGrow = 1, flexDirection = FlexDirection.Row, alignItems = Align.Center } };
            if (f.Kind == "elem_mask")
            {
                int mask = (int)rec.GetLong(f.Key);
                for (int b = 0; b < EnemyEditorState.ElementNames.Length; b++)
                {
                    int bit = EnemyEditorState.ElementBits[b];
                    bool on = (mask & bit) != 0;
                    Button? eb = null;
                    eb = MakeButton(EnemyEditorState.ElementNames[b], () =>
                    {
                        int cur = (int)rec.GetLong(f.Key);
                        int next = cur ^ bit;
                        rec.SetDraft(f.Key, (long)next);
                        StyleToggleButton(eb!, (next & bit) != 0);
                        RefreshRowState();
                    });
                    StyleToggleButton(eb, on);
                    eb.style.marginRight = 4;
                    editorHost.Add(eb);
                }
            }
            else if (f.Kind == "item")
            {
                int curVal = (int)rec.GetLong(f.Key);
                var choices = new List<string>(rec.Items.Count);
                int selIdx = 0;
                for (int k = 0; k < rec.Items.Count; k++)
                {
                    choices.Add(rec.Items[k].Label);
                    if (rec.Items[k].Value == curVal) selIdx = k;
                }
                if (choices.Count == 0) choices.Add("(none)");
                var dd = new DropdownField(choices, selIdx) { style = { width = 220 } };
                StyleDropdown(dd);
                dd.RegisterValueChangedCallback(_ =>
                {
                    int idx = dd.index;
                    if ((uint)idx < (uint)rec.Items.Count)
                    {
                        rec.SetDraft(f.Key, (long)rec.Items[idx].Value);
                        RefreshRowState();
                    }
                });
                editorHost.Add(dd);
            }
            else if (f.Kind == "text" || f.Kind == "textarea")
            {
                var tf = new TextField { value = rec.GetString(f.Key), multiline = f.Kind == "textarea" };
                StyleTextField(tf);
                tf.style.flexGrow = 1;
                tf.style.minWidth = 220;
                tf.RegisterValueChangedCallback(ev =>
                {
                    rec.SetDraft(f.Key, ev.newValue ?? "");
                    RefreshRowState();
                });
                editorHost.Add(tf);
            }
            else
            {
                var tf = new TextField { value = rec.GetLong(f.Key).ToString(CultureInfo.InvariantCulture) };
                StyleTextField(tf);
                tf.style.width = 130;
                tf.RegisterValueChangedCallback(ev =>
                {
                    if (long.TryParse(ev.newValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out long n))
                    {
                        if (n < f.Min) n = f.Min;
                        if (n > f.Max) n = f.Max;
                        rec.SetDraft(f.Key, n);
                        RefreshRowState();
                    }
                });
                tf.RegisterCallback<FocusOutEvent>(_ =>
                {
                    if (long.TryParse(tf.value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long n))
                    {
                        if (n < f.Min) n = f.Min;
                        if (n > f.Max) n = f.Max;
                        rec.SetDraft(f.Key, n);
                        tf.SetValueWithoutNotify(n.ToString(CultureInfo.InvariantCulture));
                        RefreshRowState();
                    }
                    else
                    {
                        tf.SetValueWithoutNotify(rec.GetLong(f.Key).ToString(CultureInfo.InvariantCulture));
                    }
                });
                editorHost.Add(tf);
            }
            row.Add(editorHost);
            row.Add(origLabel);
            row.Add(rf);

            return row;
        }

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
                        _draftSlots[s] = idx <= 0 ? (int?)null : field.MonsterOptions[idx - 1].Value;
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

        // ---- Small UI Helpers -----------------------------------------------------------------------------------

        private static VisualElement MakeRow(Color bg, float height)
        {
            var r = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, minHeight = height, flexShrink = 0 } };
            if (bg.a > 0f) r.style.backgroundColor = bg;
            return r;
        }

        private static Label MakeLabel(string text, int size, Color color, bool bold = false)
        {
            var l = new Label(text);
            l.style.fontSize = size;
            l.style.color = color;
            l.style.unityFontStyleAndWeight = bold ? FontStyle.Bold : FontStyle.Normal;
            l.style.paddingLeft = 0; l.style.paddingRight = 0;
            l.style.paddingTop = 0; l.style.paddingBottom = 0;
            return l;
        }

        private static Button MakeButton(string text, Action onClick, Color? bg = null)
        {
            var b = new Button(onClick) { text = text, focusable = false };
            b.style.backgroundColor = bg ?? ButtonBg;
            b.style.color = TextCream;
            b.style.fontSize = 12;
            b.style.height = 26;
            b.style.paddingLeft = 10; b.style.paddingRight = 10;
            b.style.marginLeft = 0; b.style.marginRight = 4;
            SetBorder(b, BorderColor);
            return b;
        }

        private static void StyleToggleButton(Button b, bool active)
        {
            b.style.backgroundColor = active ? ButtonActiveBg : ButtonBg;
            b.style.color = active ? TextLit : TextCream;
        }

        private static TextField MakeTextField(string placeholder, Action<string> onChange)
        {
            var tf = new TextField();
            StyleTextField(tf);
            tf.textEdition.placeholder = placeholder;
            tf.RegisterValueChangedCallback(ev => onChange(ev.newValue ?? ""));
            return tf;
        }

        private static void StyleTextField(TextField tf)
        {
            tf.style.color = TextCream;
            tf.style.fontSize = 13;
            tf.style.marginLeft = 0;
            tf.style.marginRight = 0;
            var input = tf.Q(className: TextField.inputUssClassName);
            if (input != null)
            {
                input.style.backgroundColor = InputBg;
                input.style.color = TextCream;
                input.style.fontSize = 13;
                input.style.paddingLeft = 6;
                input.style.paddingRight = 6;
                input.style.paddingTop = 2;
                input.style.paddingBottom = 2;
                SetBorder(input, BorderColor);
            }
            var te = tf.Q<TextElement>();
            if (te != null)
            {
                te.style.color = TextCream;
                te.style.fontSize = 13;
            }
        }

        private static void StyleDropdown(DropdownField dd)
        {
            dd.style.color = TextCream;
            dd.style.fontSize = 12;
            dd.style.marginLeft = 0;
            dd.style.marginRight = 0;
            var input = dd.Q(className: DropdownField.inputUssClassName);
            if (input != null)
            {
                input.style.backgroundColor = InputBg;
                input.style.color = TextCream;
                input.style.fontSize = 12;
                input.style.paddingLeft = 6;
                input.style.paddingRight = 6;
                SetBorder(input, BorderColor);
            }
            var te = dd.Q<TextElement>();
            if (te != null)
            {
                te.style.color = TextCream;
                te.style.fontSize = 12;
            }
        }

        private static void SetBorder(VisualElement ve, Color c)
        {
            ve.style.borderLeftWidth = 1; ve.style.borderRightWidth = 1;
            ve.style.borderTopWidth = 1; ve.style.borderBottomWidth = 1;
            ve.style.borderLeftColor = c; ve.style.borderRightColor = c;
            ve.style.borderTopColor = c; ve.style.borderBottomColor = c;
        }
    }
}
