using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.Saves;
using UnityEngine.InputSystem;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.TextCore.Text;
using UnityEngine.TextCore.LowLevel;

namespace FFXU.Runtime.UI
{
    [DefaultExecutionOrder(100)]
    internal sealed class Ui : MonoBehaviour
    {
        internal static Ui Instance { get; private set; }
        internal MessageView Messages { get; private set; }
        internal BattleMenuView Battle { get; private set; }
        internal FlashScreens Flash { get; private set; }
        internal PauseView Pause { get; private set; }
        internal FieldMenuView Field => _field;
        internal AnywhereLoadView OwnedSaves => _saves;
        internal int OwnedSaveKind => _saveScreen;
        internal int DamageNumbers => _hud.VisibleNumbers;
        private PanelSettings _settings;
        private FontAsset _textFont;
        private bool _cjkLoaded;
        private readonly List<FontAsset> _fontFallbacks = new();
        private BattleHudView _hud;
        private FieldMenuView _field;
        private SaveLoadView _legacySaves;
        private AnywhereLoadView _saves;
        private SaveController _saveController;
        private AutosaveKeeper _autosaves;
        /// <summary>The latest save or autosave-copy message, and a count that changes with each (the F12 panel shows it).</summary>
        internal string SaveNotice { get; private set; } = "";
        internal int SaveNoticeSeq { get; private set; }
        internal AutosaveKeeper Autosaves => _autosaves;
        /// <summary>Slots found empty or short in this run: restored from their backups, or left damaged (each
        /// damaged slot once).</summary>
        internal IReadOnlyList<SaveRepair> Repairs => _repairs;
        private readonly List<SaveRepair> _repairs = new();
        private readonly HashSet<int> _damagedSeen = new();
        /// <summary>The game's own save writes in this run (autosaves, and the game's save menu when it is used): how
        /// many, and the latest.</summary>
        internal int GameSaves { get; private set; }
        internal GameSaveEvent LastGameSave { get; private set; }
        /// <summary>The save notice over the game (top right, about 5 s): what the F12 panel's status also shows.</summary>
        private Label _saveNoticeLabel;
        private double _saveNoticeUntil;
        private const double SaveNoticeSeconds = 5, RepairNoticeSeconds = 10;
        // a notice from before the game's first picture (the start-up repair) waits for the boot curtain to lift:
        // the curtain covers everything until then
        private string _heldNotice;
        private double _heldSeconds;
        private VisualElement _bootCurtain;
        /// <summary>The boot curtain (OpeningView's "opening" layer) is gone: the game's picture is on screen.</summary>
        private bool PictureUp => _bootCurtain == null || _bootCurtain.style.display.value == DisplayStyle.None;
        internal bool SaveNoticeShown => _saveNoticeUntil > 0;
        /// <summary>A save, a load or their file work is in progress.</summary>
        internal bool SaveBusy => _saveController.Busy;
        internal SaveLibrary SaveLibrary => _saveController.Library;

        /// <summary>Loads a save where the game allows it (the native load checks: free control in the field, or the
        /// title). The outcome arrives through <see cref="SaveNotice"/>. False while another save or load runs.</summary>
        internal bool LoadSave(SaveEntry entry)
        {
            if (_saveController.Busy) return false;
            _saveController.Load(entry);
            return true;
        }
        internal SaveThumbnail SaveCapture { get; } = new();
        private System.Threading.Tasks.Task<byte[]?> _sphereThumbnail, _pauseThumbnail, _lastFieldThumbnail;
        private string _thumbnailLevel;
        private bool _ownSaves, _closingSave, _saveThumbnailTracking;
        private int _saveScreen;
        private double _closeDeadline;
        private readonly Dictionary<int, string> _savePlaces = new();
        private OpeningView _opening;
        private BoosterView _boosters;
        private long _decoded = -1;
        private bool _reportedFailure, _startup;
        private readonly List<MenuList> _menus = new();
        private readonly UiText _text = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RegisterOpening() => GameHost.WantNativeOpening = () => !OptionsPanel.SkipIntro;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallAtSceneLoad()
        {
            if (!GameHost.UsesSetup && !GameSettings.Flag("boot-first-frame")) { Install(); Instance?.LoadCjkFonts("jp"); }
        }

        // Called after the first setup frame; safe to call again on the fast acceptance path.
        internal static void BuildDeferred(string language = null)
        {
            Install();
            Instance?.LoadCjkFonts(language);
        }

        internal static void Install()
        {
            if (GameHost.Instance == null || Instance != null) return;
            var layer = new GameObject("FFXU game UI");
            layer.transform.SetParent(GameHost.Instance.transform, false);
            layer.AddComponent<Ui>();
            layer.AddComponent<UiSelfTest>();
        }

        private void Awake()
        {
            Instance = this;
            _settings = ScriptableObject.CreateInstance<PanelSettings>();
            _settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            _settings.referenceResolution = new Vector2Int(1280, 720);
            _settings.screenMatchMode = PanelScreenMatchMode.Expand;
            if (GameSettings.Flag("selftest-save-input") && float.TryParse(GameSettings.Arg("selftest-save-scale"),
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float scale)
                && scale is >= 0.75f and <= 1.5f)
            {
                _settings.scaleMode = PanelScaleMode.ConstantPixelSize;
                _settings.scale = scale;
            }
            _settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("GameUiTheme");
            _settings.sortingOrder = 10;
            var doc = gameObject.AddComponent<UIDocument>();
            doc.panelSettings = _settings;
            var root = doc.rootVisualElement;
            root.style.flexGrow = 1;
            root.pickingMode = PickingMode.Ignore;
            root.AddToClassList("ui-game");
            var theme = Resources.Load<StyleSheet>("ffxu");
            if (theme != null) root.styleSheets.Add(theme);
            InstallFonts(root);
            Flash = new FlashScreens();
            _hud = new BattleHudView(root);
            _field = new FieldMenuView(root, this);
            Battle = new BattleMenuView(root, this);
            _legacySaves = new SaveLoadView(root, this);
            Messages = new MessageView(root, this);
            _boosters = new BoosterView(root);
            _opening = new OpeningView(root);
            Pause = new PauseView(root, this);
            root.Add(_saves = new AnywhereLoadView());
            _saveController = new SaveController(Paths.Data);
            _autosaves = new AutosaveKeeper(_saveController.Library, Paths.Data);
            _autosaves.Notice += SetSaveNotice;
            _saveController.Notice += message =>
            {
                SetSaveNotice(message);
                _saves.Operation(false, message);
                if (GameSettings.Flag("selftest-saves") || GameSettings.Arg("selftest-saves") != null)
                    Debug.Log($"ffx selftest: save operation: {message}");
            };
            _bootCurtain = root.Q<VisualElement>("opening");
            _saveNoticeLabel = Label(root, "save-notice");
            Show(_saveNoticeLabel, false);
            _saveController.Repaired += OnRepaired;
            _saveController.GameSaved += e => { GameSaves++; LastGameSave = e; };
            _saves.Repaired += OnRepaired;
            // a slot left empty by a stop between the game's open and its write gets its last good copy back
            _saveController.Repair();
            _saveController.LoadQueued += CloseOwnedSave;
            _saveController.NumberedSaved += CloseOwnedSave;
            _saves.Closed += CloseOwnedSave;
            _saves.Load += entry => { _saves.Operation(true, "Loading save…"); _saveController.Load(entry); };
            _saves.Save += entry => {
                if (GameHost.Instance?.Game is not { } game) return;
                _saves.Operation(true, "Saving game…");
                _saveController.SaveNumbered(game, entry, _sphereThumbnail);
            };
        }

        private void InstallFonts(VisualElement root)
        {
            var font = Resources.Load<Font>("Lato-Regular");
            if (font == null) return;
            _textFont = FontAsset.CreateFontAsset(font);
            if (_textFont == null) return;
            root.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromSDFFont(_textFont));
        }

        private void LoadCjkFonts(string language)
        {
            if (_cjkLoaded || _textFont == null || language is not ("jp" or "kr" or "ch")) return;
            _cjkLoaded = true;
            string[] families = { "Noto Sans CJK JP", "Yu Gothic", "Meiryo", "Noto Sans CJK KR", "Malgun Gothic", "Noto Sans CJK SC", "Microsoft YaHei" };
            var installed = new HashSet<string>(Font.GetOSInstalledFontNames(), StringComparer.OrdinalIgnoreCase);
            foreach (string family in families)
            {
                if (!installed.Contains(family)) continue;
                var fallback = FontAsset.CreateFontAsset(family, "Regular", 60, 6, GlyphRenderMode.SDFAA);
                if (fallback != null) _fontFallbacks.Add(fallback);
            }
            _textFont.fallbackFontAssetTable = _fontFallbacks;
        }

        internal MenuList Menu(VisualElement parent, string name, bool horizontal = false)
        {
            var list = new MenuList(parent, name, horizontal);
            _menus.Add(list);
            return list;
        }

        private void LateUpdate()
        {
            if (_saveNoticeUntil > 0 && (Time.realtimeSinceStartupAsDouble >= _saveNoticeUntil || _saveScreen != 0))
            {
                _saveNoticeUntil = 0;
                Show(_saveNoticeLabel, false);
            }
            if (GameHost.Instance is not { Started: true, Game: { } game } host || host.Error.Length != 0) return;
            try
            {
                if (!_startup)
                {
                    _startup = true;
                    // Keep explicit legacy Flash screenshot diagnostics operable.
                    _ownSaves = !GameSettings.Flag("selftest-legacy-save-screen") && game.OwnSaveScreen();
                }
                double now = Time.realtimeSinceStartupAsDouble;
                _saveController.TickGuard(game);
                if (!Pause.Blocking)
                {
                    Flash.Poll(game, now);
                    _opening.Tick(host, game, Flash, now);
                }
                Pause.WarmUp(_textFont); // once, the first frame the game runs (Ui built at scene load or deferred)
                if (host.StartupPackPending || host.View.Current is not { } s) return;
                if (_heldNotice != null && PictureUp)
                {
                    ShowSaveNotice(_heldNotice, _heldSeconds);
                    _heldNotice = null;
                }
                LoadCjkFonts(MessageView.LanguageCode(s.World.Language));
                _text.Bind(game, s.World.Language);
                if (_decoded != host.View.Decoded)
                {
                    _decoded = host.View.Decoded;
                    _hud.Render(s, _text);
                    _field.Render(s, _text);
                    Battle.Render(s, _text);
                    Messages.Render(s, _text);
                }
                if (!Pause.Blocking)
                {
                    _hud.Place();
                    Battle.Place();
                    _legacySaves.Render(s, Flash);
                }
                // A sphere's prompt/fade removes field control before the native save
                // screen reservation. Freeze the last playable frame at that first edge.
                bool field = s.World.PlayerControl && !s.World.Paused && !s.World.Battle &&
                    !s.World.MapLoading && s.Menus.MainMask == 0 && !s.Menus.EscMenu && !Pause.Blocking && game.SaveScreen == 0;
                if (_thumbnailLevel != s.World.Level || field) _lastFieldThumbnail = null;
                if (!field && _saveThumbnailTracking && _thumbnailLevel == s.World.Level)
                    _lastFieldThumbnail = SaveCapture.Freeze();
                _thumbnailLevel = s.World.Level;
                _saveThumbnailTracking = field;
                SaveCapture.Track(field);
                bool saveBlocking = _ownSaves && TickOwnedSave(host, game, now);
                if (_autosaves.Wants) _autosaves.Tick(!game.AnywhereActive, now);
                bool wasPause = Pause.Blocking;
                if (!Pause.Blocking) _boosters.Render(s, Flash, now);
                if (!saveBlocking) Pause.Tick(host, game, s, _text);
                if (!wasPause && Pause.Blocking) _pauseThumbnail = _lastFieldThumbnail;
                if (!Pause.Blocking) _pauseThumbnail = null;
                for (int i = 0; i < _menus.Count; i++)
                    if (!saveBlocking) _menus[i].Pump(host, now, Pause.Blocking);
            }
            catch (Exception e)
            {
                if (_reportedFailure) return;
                _reportedFailure = true;
                Debug.LogException(e);
            }
        }

        private bool TickOwnedSave(GameHost host, FfxGame game, double now)
        {
            _saveController.Tick(game);
            int kind = game.SaveScreen;
            if (kind != 0 && _saveScreen == 0)
            {
                _sphereThumbnail = kind == 2 && game.AnywhereActive ? _lastFieldThumbnail : null;
                _saveScreen = kind;
                host.Capture(_saves, true);
                _savePlaces.Clear();
                _saves.Open(_saveController.Library, !game.AnywhereActive, kind == 2,
                    place => _savePlaces.TryGetValue(place, out var name) ? name :
                        _savePlaces[place] = MessageView.Clean(game.PlaceName(place, _text.Language)),
                    member =>
                    {
                        string language = MessageView.LanguageCode(member.Language);
                        LoadCjkFonts(language);
                        return MessageView.Clean(game.DecodeText(member.Name, language));
                    }, _text.Language == "jp");
                return true;
            }
            if (_saveScreen == 0) return false;
            if (kind == 0)
            {
                // Consume the dismiss action until released, not just for one frame.
                if (Keyboard.current?.escapeKey.isPressed == true || Keyboard.current?.xKey.isPressed == true ||
                    Gamepad.current?.buttonEast.isPressed == true) return true;
                _saves.Hide();
                _sphereThumbnail = null;
                host.Capture(_saves, false);
                _saveScreen = 0;
                _closingSave = false;
                return true;
            }
            if (!_closingSave && (Keyboard.current?.escapeKey.wasPressedThisFrame == true ||
                Keyboard.current?.xKey.wasPressedThisFrame == true || Gamepad.current?.buttonEast.wasPressedThisFrame == true))
                _saves.GoBack();
            else if (!_closingSave && (Application.isFocused || GameSettings.Flag("assume-focus"))) NavigateSaves();
            if (_closingSave && now >= _closeDeadline)
            {
                _closingSave = false;
                _saves.Operation(false, "The game did not close the save screen. Try Back again.");
            }
            return true;
        }

        /// <summary>The game's menu controls on FFXU's save screen, as on the Esc menu: arrows or the pad's d-pad and
        /// left stick move; C confirms. Enter, Space and the pad's South button stay with UI Toolkit, which already
        /// turns them into a submit on the focused list or button: handling them here as well submitted twice (the
        /// second submit cancelled the confirmation the first one opened).</summary>
        private void NavigateSaves()
        {
            var k = Keyboard.current;
            var p = Gamepad.current;
            bool up = k?.upArrowKey.wasPressedThisFrame == true || p?.dpad.up.wasPressedThisFrame == true || p?.leftStick.up.wasPressedThisFrame == true;
            bool down = k?.downArrowKey.wasPressedThisFrame == true || p?.dpad.down.wasPressedThisFrame == true || p?.leftStick.down.wasPressedThisFrame == true;
            bool left = k?.leftArrowKey.wasPressedThisFrame == true || p?.dpad.left.wasPressedThisFrame == true || p?.leftStick.left.wasPressedThisFrame == true;
            bool right = k?.rightArrowKey.wasPressedThisFrame == true || p?.dpad.right.wasPressedThisFrame == true || p?.leftStick.right.wasPressedThisFrame == true;
            bool confirm = k?.cKey.wasPressedThisFrame == true;
            if (up || down || left || right || confirm) _saves.Navigate(up, down, left, right, confirm);
        }

        private void CloseOwnedSave()
        {
            if (_closingSave || GameHost.Instance?.Game is not { } game || game.SaveScreen == 0) return;
            if (!game.CloseSaveScreen()) { _saves.Operation(false, game.LastError); return; }
            _closingSave = true;
            _closeDeadline = Time.realtimeSinceStartupAsDouble + 5;
            _saves.Operation(true, "Closing…");
        }

        // B7 calls this from Save here; eligibility and toast remain with the menu integration.
        internal void SaveHere(FfxGame game) => _saveController.Save(game, _pauseThumbnail);

        /// <summary>The F12 panel's "Save now": a new numbered save in the active book, where the game allows saving
        /// (the native pack refuses elsewhere, with its reason, through <see cref="SaveNotice"/>). Returns what to show
        /// at once.</summary>
        internal string SaveNow(FfxGame game)
        {
            if (!_ownSaves) return "Saving needs FFXU's own save screen, which this run doesn't use.";
            if (_saveController.Busy) return "A save or load is already in progress.";
            _saveController.SaveNumbered(game, null, _lastFieldThumbnail ?? SaveCapture.Freeze());
            return _saveController.Busy ? "Saving…" : (game.LastError.Length != 0 ? game.LastError : "Could not start the save.");
        }

        private void SetSaveNotice(string message) => SetSaveNotice(message, SaveNoticeSeconds);
        private void SetSaveNotice(string message, double seconds)
        {
            SaveNotice = message;
            SaveNoticeSeq++;
            // FFXU's save screen shows the same message in its own status line
            if (_saveScreen != 0 || string.IsNullOrEmpty(message)) return;
            if (PictureUp) ShowSaveNotice(message, seconds);
            else { _heldNotice = message; _heldSeconds = seconds; }
        }

        private void ShowSaveNotice(string message, double seconds)
        {
            Text(_saveNoticeLabel, message);
            Show(_saveNoticeLabel, true);
            _saveNoticeUntil = Time.realtimeSinceStartupAsDouble + seconds;
        }

        private void OnRepaired(IReadOnlyList<SaveRepair> repairs)
        {
            // a damaged slot is found again each time the list is read: say it once
            var fresh = new List<SaveRepair>();
            foreach (var repair in repairs)
                if (repair.Restored || _damagedSeen.Add((repair.Classic ? 1 << 20 : 0) | repair.Slot)) fresh.Add(repair);
            if (fresh.Count == 0) return;
            _repairs.AddRange(fresh);
            string text = SaveRepair.Describe(fresh);
            Debug.Log($"ffx: saves: {text}");
            SetSaveNotice(text, RepairNoticeSeconds);
        }

        private void OnDestroy()
        {
            SaveCapture.Dispose();
            if (Instance == this) Instance = null;
            Pause?.Dispose();
            GameHost.Instance?.Capture(_saves, false);
            if (_settings != null) Destroy(_settings);
            foreach (var font in _fontFallbacks) Destroy(font);
            if (_textFont != null) Destroy(_textFont);
        }

        internal static VisualElement Panel(VisualElement parent, string name, float width = 0)
        {
            var e = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            e.AddToClassList("ui-panel");
            if (width > 0) e.style.width = width;
            parent.Add(e);
            return e;
        }

        internal static Label Label(VisualElement parent, string style = "ui-copy", string text = "")
        {
            var e = new Label(text) { enableRichText = false, pickingMode = PickingMode.Ignore };
            e.AddToClassList(style);
            parent.Add(e);
            return e;
        }

        internal static void Show(VisualElement e, bool show)
        {
            var display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (e.style.display.value != display) e.style.display = display;
        }

        internal static void Center(VisualElement box)
        {
            box.style.alignSelf = Align.Center;
            box.style.top = Length.Percent(12);
        }

        internal static void Text(Label label, string text)
        {
            if (label.text != text) label.text = text;
        }

        internal void SetScale(float scale) { if (_settings != null) _settings.scale = scale; }

        internal static UnityEngine.Camera Camera => StateView3D.ClassicCamera;
    }

    internal sealed class UiText
    {
        internal FfxGame Game { get; private set; }
        internal string Language { get; private set; }
        private readonly Dictionary<string, string> _raw = new(), _decoded = new();
        private readonly Dictionary<(int, bool), string> _loc = new();
        private readonly Dictionary<int, string> _kernel = new(), _grid = new();
        private readonly Dictionary<long, string> _gear = new();

        internal void Bind(FfxGame game, byte language)
        {
            var code = MessageView.LanguageCode(language);
            if (ReferenceEquals(Game, game) && Language == code) return;
            Game = game; Language = code;
            _raw.Clear(); _decoded.Clear(); _kernel.Clear(); _loc.Clear(); _grid.Clear(); _gear.Clear();
        }

        internal string Raw(byte[] bytes) => Cached(bytes, _raw, true);
        internal string Decoded(byte[] bytes) => Cached(bytes, _decoded, false);

        private string Cached(byte[] bytes, Dictionary<string, string> cache, bool plain)
        {
            if (bytes.Length == 0) return "";
            string key = Convert.ToBase64String(bytes);
            if (cache.TryGetValue(key, out var value)) return value;
            if (cache.Count >= 512) cache.Clear();
            value = Game.DecodeText(bytes, Language);
            return cache[key] = plain ? MessageView.Clean(value) : value;
        }

        internal string Kernel(int id)
        {
            if (!_kernel.TryGetValue(id, out var value)) _kernel[id] = value = MessageView.Clean(Game.KernelName(id, Language));
            return value.Length == 0 ? $"0x{id:x4}" : value;
        }

        internal string Message(Snapshot snapshot, Message message)
        {
            return Game.MessageText(snapshot.Update, message.Window, Language) ?? Decoded(message.Text);
        }

        internal string BattleHelp(Snapshot snapshot) =>
            MessageView.Clean(Game.MessageText(snapshot.Update, uint.MaxValue, Language) ?? "");

        // All current non-Tk kit calls belong to the old Flash Esc pages. Keep
        // their encoding explicit and do not interpret literal UTF-8 as TO markup.
        internal string Loc(int id, string fallback) => Loc(id, fallback, true);
        internal string TkLoc(int id, string fallback) => Loc(id, fallback, false);

        private string Loc(int id, string fallback, bool flash)
        {
            if (id < 0) return fallback;
            var key = (id, flash);
            if (!_loc.TryGetValue(key, out var value))
            {
                value = Game.LocalizedText((uint)id, Language, flash);
                _loc[key] = value = flash ? value.Replace("@el@", "\n").Trim() : MessageView.Clean(value);
            }
            return value.Length == 0 ? fallback : value;
        }

        internal string Grid(int id)
        {
            if (!_grid.TryGetValue(id, out var value)) _grid[id] = value = MessageView.Clean(Game.GridNodeName(id, Language));
            return value;
        }

        internal string Gear(GearSpoil item)
        {
            long key = FfxGame.GearRecord(item);
            if (!_gear.TryGetValue(key, out var value)) _gear[key] = value = MessageView.Clean(Game.WeaponName(key, Language));
            return value;
        }

        internal string Member(Snapshot s, int index)
        {
            var named = index >= 0 && index < s.Save.Members.Count ? Raw(s.Save.Members[index].Name) : "";
            return named.Length == 0 ? $"#{index}" : named;
        }
    }
}
