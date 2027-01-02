using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI.SphereGrid;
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
        /// <summary>Lane B154: the whole-pool radar while a blitzball match runs.</summary>
        internal Blitz.BlitzRadar Blitz { get; private set; }
        /// <summary>Lane B180: the holder's techniques and the team menus' player cards.</summary>
        internal Blitz.BlitzCards BlitzCards { get; private set; }
        /// <summary>Lane B389: bltz0200 Set Techs redesigned menu (Remastered) and HP/key/set footer (both looks).</summary>
        internal Blitz.BlitzTechMenu BlitzTechMenu { get; private set; }
        /// <summary>
        /// The game's text as the views draw it (the bound language, cached), for tests and checks. Named apart from
        /// <see cref="Text(Label, string)"/>.
        /// </summary>
        internal UiText GameText => _text;
        internal BattleMenuView Battle { get; private set; }
        internal FlashScreens Flash { get; private set; }
        internal PauseView Pause { get; private set; }
        /// <summary>Lane B220 (farplane-stop): recovery screen shown whenever the native game thread stops.</summary>
        internal GameStoppedView Stopped { get; private set; }
        /// <summary>Test seam (lane B220): intercepts standalone player relaunches in self-tests and EditMode tests.</summary>
        internal GameStoppedRules.Relauncher? RelaunchOverride { get; set; }
        internal bool StoppedSavesOpen => _stoppedSaves;
        private bool _stoppedSaves;
        internal Cloister.CloisterView Cloister { get; private set; }
        /// <summary>Lane B332: auto Tech Copy's hold on the host's auto-input while the native core holds its Confirm.</summary>
        private readonly AutoInputHold _techCopyInput = new("auto Tech Copy");
        internal NameEntryView NameEntry { get; private set; }
        internal Shop.ShopView Shop { get; private set; }
        internal FieldMenuView Field => _field;
        /// <summary>Lane B11: the panel's safe area (<see cref="UI.SafeArea"/>), the parent of every placed window.</summary>
        internal VisualElement SafeArea { get; private set; }
        /// <summary>The safe area under a panel root (the root itself where there is none, as in a self-check's panel).</summary>
        internal static VisualElement Safe(VisualElement root) => root.Q(UI.SafeArea.Name) ?? root;
        /// <summary>For the checks: the field menu's backdrop is up.</summary>
        internal bool FieldBackdropOpen => _fieldBackdrop != null && _fieldBackdrop.Open;
        internal AnywhereLoadView OwnedSaves => _saves;
        private Func<bool>? _closeAllSaves;
        private Action? _closeAllRename;
        internal CharacterRenameView CharacterRename => _rename;
        internal int OwnedSaveKind => _saveScreen;
        internal int DamageNumbers => _hud.VisibleNumbers;
        private PanelSettings _settings;
        private FontAsset _textFont;
        internal FontAsset TextFontForTest => _textFont;
        private bool _cjkLoaded;
        private readonly List<FontAsset> _fontFallbacks = new();
        internal List<FontAsset> CjkFallbacks => _fontFallbacks;
        // lane B184 (subtitle-look): the semibold face with its own CJK fallbacks (bold faces first, then the regular
        // ones), so a Japanese line keeps its glyphs and its weight. Since lane B200 bare lines are drawn in Lato Bold
        // (in both looks, lane B216): this is what they fall back to when the bold face is missing.
        private FontAsset _subtitleFont;
        private readonly List<FontAsset> _subtitleFallbacks = new();
        /// <summary>
        /// Lane B184: the fallback of the subtitle face (Lato Semibold, for bare lines when Lato Bold is missing);
        /// Null (inherit Lato Regular) when missing.
        /// </summary>
        internal StyleFontDefinition SubtitleFont { get; private set; } = new StyleFontDefinition(StyleKeyword.Null);
        // lane B200 (subtitle-weight): the face of every bare line (Lato Bold), on the same CJK fallbacks
        private FontAsset _subtitleBoldFont;
        /// <summary>
        /// Lane B200: the subtitle face (Lato Bold) for bare lines, in both looks (lane B216); <see cref="SubtitleFont"/>
        /// when it is missing.
        /// </summary>
        internal StyleFontDefinition SubtitleBoldFont { get; private set; } = new StyleFontDefinition(StyleKeyword.Null);
        /// <summary>Tests (review of B200): pins subtitle font definitions without running Awake.</summary>
        internal void SetSubtitleFontsForTest(StyleFontDefinition semibold, StyleFontDefinition bold)
        {
            SubtitleFont = semibold;
            SubtitleBoldFont = bold;
        }
        private BattleHudView _hud;
        /// <summary>Lane B472: the battle's screen UI, for the checks (the numbers it draws).</summary>
        internal BattleHudView BattleHud => _hud;
        private FieldMenuBackdrop _fieldBackdrop;
        private FieldMenuView _field;
        private SaveLoadView _legacySaves;
        private AnywhereLoadView _saves;
        private CharacterRenameView _rename;
        private SaveController _saveController;
        private AutosaveKeeper _autosaves;
        private bool _secondGame;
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
        /// <summary>The save notice over the game (top right, about 5 s): what the F12 panel's status also shows. A
        /// quick save's notice carries its picture.</summary>
        private Label _saveNoticeLabel;
        private VisualElement _noticeLayer, _saveNoticeBox;
        private Image _saveNoticePicture;
        private LookToast _lookToast;
        private FreeCamToast _freeCamToast; // lane B497
        private ModStopToast _modStopToast; // lane B544
        private IntroSkipHintView _introSkipHint;
        private NavMapTopMenuHint _navMapTopHint; // lane B587
        internal NavMapTopMenuHint NavMapTopHint => _navMapTopHint;
        internal bool SaveNoticeHasPicture => _saveNoticeUntil > 0 && _saveNoticePicture.image != null;
        /// <summary>Lane B86: F7 look status toast (for checks).</summary>
        internal bool LookToastShown => _lookToast != null && _lookToast.Shown;
        internal string LookToastText => _lookToast != null ? _lookToast.Text : "";
        internal Rect LookToastBounds => _lookToast != null ? _lookToast.Bounds : default;
        /// <summary>Lane B497: the free camera's toast (game paused, battle controls), for the checks.</summary>
        internal FreeCamToast FreeCamToast => _freeCamToast;
        /// <summary>Lane B544: the host's toast for a mod it stopped (for the checks).</summary>
        internal ModStopToast ModStopToast => _modStopToast;

        /// <summary>Lane B544: a mod's toast, said once where it belongs (<see cref="ModStopToast.SayToast"/>): a running
        /// mod's own is the pickup feed's row; the host's toast for a mod it stopped is its own box over the game.
        /// Review: a stop said before this Ui's box exists (boot) is held whole for the box, never the feed's cut
        /// row (<see cref="ModStopToast.Hold"/>); the box says it when built (<see cref="SayHeldStop"/>).</summary>
        internal void SayModToast(bool error, bool stopped, string row, string whole)
        {
            if (stopped && _modStopToast == null) { ModStopToast.Hold(whole, Time.realtimeSinceStartupAsDouble); return; }
            ModStopToast.SayToast(error, stopped, Pickups, _modStopToast, FreeCamRowTaken(), row, whole,
                Time.realtimeSinceStartupAsDouble);
        }

        /// <summary>Says a stop held from before the box existed (lane B544 review): whole, for
        /// <see cref="ModStopToast.DurationSeconds"/> from now. The Awake calls it as the box is built.</summary>
        internal void SayHeldStop()
        {
            string held = ModStopToast.TakePending();
            if (held.Length == 0 || _modStopToast == null) return;
            _modStopToast.Show(held, FreeCamRowTaken(), Time.realtimeSinceStartupAsDouble);
        }

        private bool FreeCamRowTaken() =>
            _freeCamToast != null && _freeCamToast.Shown != FFXU.Runtime.Cameras.CameraModes.ToastNone;
        /// <summary>Lane B323: bottom-right intro / FMV skip hint (for self-tests and checks).</summary>
        internal IntroSkipHintView IntroSkipHint => _introSkipHint;

        // ---- lane B14, addendum 2: the Esc menu's Saves page, the quick save key, "Quick save and quit" ----
        private static readonly bool SelfEnding = Boot.IsSelfEnding(Environment.GetCommandLineArgs());
        private static readonly bool NoWarmGameGlyphs = GameSettings.Flag("no-warm-game-glyphs");
        private bool _menuSaves, _menuRename, _loadAfterSave, _quitAfterSave, _warmUpStarted;
        private uint _renameCatalogSeq;
        private CharRenameCatalog? _renameCatalog;
        private int _pendingStatusRenameTarget = -1;
        private string? _pendingRenameNotice;
        // the notice up is the Saves page's own Quick save toast (the only one shown over the page)
        private bool _pageToast;
        // when the game was last saved (or loaded): in play time for the "Last saved" line, and in game updates for
        // "is there progress to keep"
        private readonly SaveProgress _progress = new();
        private long _lastSavedMinutes = -2;
        private int _lastSavedChanges = -1;
        private string _lastSavedText = "";
        /// <summary>The Esc menu's Saves page is up.</summary>
        internal bool SavesPageOpen => _menuSaves;
        /// <summary>Whether the game was played since its last save (not the autosave) or load.</summary>
        internal bool UnsavedProgress => _progress.Unsaved;
        internal string LastSavedKind => _progress.Kind;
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
        /// <summary>For the checks: where the notice is on screen, and whether the battle's screen UI is on screen.</summary>
        internal Rect SaveNoticeBounds => _saveNoticeBox.worldBound;
        internal bool BattleHudShown => _hud.Shown;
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

        /// <summary>F12's developer save from anywhere (lane B148): a battle is left first, under the loading cover.
        /// False while another save or load runs.</summary>
        internal bool LoadDevSave(FfxGame game, int n) => _saveController.LoadDevSave(game, n);
        /// <summary>Lane B434 (self-checks): Quit to Start Screen as the Esc menu asks it.</summary>
        internal bool QuitToTitle(FfxGame game) => _saveController.QuitToTitle(game);
        /// <summary>A load waits for the game to allow it (a battle being left, a map change).</summary>
        internal bool LoadWaiting => _saveController.LoadWaiting;
        internal SaveThumbnail SaveCapture { get; } = new();
        private System.Threading.Tasks.Task<byte[]?> _sphereThumbnail, _pauseThumbnail, _lastFieldThumbnail;
        private string _thumbnailLevel;
        private int _placeAsked = -1; // lane B111: the place whose name was last asked for (-1: none)
        private bool _ownSaves, _closingSave, _saveThumbnailTracking;
        private int _saveScreen;
        private double _closeDeadline;
        private readonly Dictionary<int, string> _savePlaces = new();
        // lane B111: each place's name with the task that reads it off the main thread (PlaceNow)
        private readonly Dictionary<int, System.Threading.Tasks.Task<string>> _placeNames = new();
        private string _placeNamesLanguage = "";
        private OpeningView _opening;
        /// <summary>Lane B217: the bottom-right autosave indicator (for self-tests and checks).</summary>
        internal AutosaveChocobo Autosave => _opening?.Autosave;
        private BoosterView _boosters;
        internal BoosterView Boosters => _boosters;
        private PickupFeed _pickups;
        internal PickupFeed Pickups => _pickups;
        private bool? _pickupToasts;
        private bool? _messageSkipFast;
        private bool? _cutsceneSkipActive;
        private bool? _apShare;
        private bool? _alwaysSensor;
        private bool? _autoTechCopy;
        private readonly FFXU.Runtime.UI.Blitz.BlitzAutoTechCopy.Results _techCopyResults = new();
        private Func<int, string> _techCopyNameFn;
        private Func<int, string> _techCopyName => _techCopyNameFn ??= TechCopyName;

        /// <summary>A technique's name from the game's dictionary (27), null when not read.</summary>
        private string TechCopyName(int id)
        {
            var bytes = _text.Game?.BlitzName(FfxGame.BlitzTechs, id);
            if (bytes == null) return null;
            string name = MessageView.Clean(_text.Raw(bytes));
            return name.Length > 0 ? name : null;
        }
        private long _decoded = -1;
        private int _lookRevision = Looks.LiveLook.Revision;
        private bool _reportedFailure, _startup;
        private readonly List<MenuList> _menus = new();
        private readonly UiText _text = new();
        /// <summary>
        /// Lane B29 (--message-cost): each frame's time in the message view's own code (its render, its fades and the
        /// button labels' device check) in stopwatch ticks: the render (0 on frames without a game update), the per-frame
        /// tick, and the number of the game's message windows.
        /// </summary>
        internal static Action<long, long, int> MessageCost;

        /// <summary>
        /// Later siblings paint on top. Keeps the Esc menu, its Saves page and its toast over the game's message windows
        /// (and anything else added to the root after them) by moving the newcomers behind the menu's tier, never the menu:
        /// moving the menu's layer rebuilt the render data of every page in it, 9-11 ms of repaint at the first open after
        /// anything joined the root (lane B123). The windows keep their own order and stay as they were, so closing the
        /// menu shows them unchanged. Moves nothing when the order is already right.
        /// </summary>
        internal static void KeepMenuAbove(VisualElement parent, VisualElement layer, VisualElement saves, VisualElement toast)
        {
            if (parent == null) return;
            UiOrder.MarkFront(layer); UiOrder.MarkFront(saves); UiOrder.MarkFront(toast);
            if (layer != null && layer.parent == parent) UiOrder.Settle(layer);
        }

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
            layer.AddComponent<UiFollowers>();
            layer.AddComponent<UiSelfTest>();
        }

        private void Awake()
        {
            Instance = this;
            _settings = ScriptableObject.CreateInstance<PanelSettings>();
            _settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            _settings.referenceResolution = FFXU.Runtime.UI.SafeArea.Reference(Screen.width, Screen.height);
            _settings.screenMatchMode = PanelScreenMatchMode.Expand;
            // lane B273: --ui-scale=P sets the Interface scale for this run (checks and pictures); the panel starts at the
            // setting's size, never a frame at another before the menu applies it
            if (InterfaceScale.Parse(GameSettings.Arg("ui-scale")) is float runScale) UserSettings.Current.UiScale = runScale;
            _settings.scale = InterfaceScale.Current;
            if (GameSettings.Flag("selftest-save-input") && float.TryParse(GameSettings.Arg("selftest-save-scale"),
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float scale)
                && scale is >= 0.75f and <= 1.5f)
            {
                _settings.scaleMode = PanelScaleMode.ConstantPixelSize;
                _settings.scale = scale;
            }
            _settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("GameUiTheme");
            _settings.sortingOrder = PanelSortOrder.GameUi;
            var doc = gameObject.AddComponent<UIDocument>();
            doc.panelSettings = _settings;
            FfxuKeys.WatchTextFocus(doc);
            var root = doc.rootVisualElement;
            OverlayRoot = root;
            root.style.flexGrow = 1;
            root.pickingMode = PickingMode.Ignore;
            root.AddToClassList("ui-game");
            var theme = Resources.Load<StyleSheet>("ffxu");
            if (theme != null) root.styleSheets.Add(theme);
            InstallFonts(root);
            // lane B30: under the field menu's windows (and Ui.SafeArea), over the world
            _fieldBackdrop = new FieldMenuBackdrop(root);
            // lane B11 / B84: the safe area every screen places its windows in (landscape width follows Settings › Display › UI layout)
            UI.SafeArea.SetLayout((UI.UiLayout)UserSettings.Effective().UiLayout);
            SafeArea = UI.SafeArea.Create(root);
            Flash = new FlashScreens();
            _hud = new BattleHudView(root);
            _field = new FieldMenuView(root, this);
            Shop = new Shop.ShopView(root, this);
            Battle = new BattleMenuView(root, this);
            _legacySaves = new SaveLoadView(root, this);
            // lane B154: the blitzball radar sits under the game's windows, in its own safe-area layer
            var blitzLayer = UI.SafeArea.Attach(new VisualElement { name = "blitz-safe", pickingMode = PickingMode.Ignore }, root);
            Blitz = new Blitz.BlitzRadar(blitzLayer);
            BlitzCards = new Blitz.BlitzCards(blitzLayer);
            Messages = new MessageView(root, this);
            // lane B389: the Set Techs menu / footer sits above game messages (covers window 1's lower rows cleanly,
            // as the game's opaque box does), shares MessageView's full-viewport root coordinates so DesignFrame and
            // Window 4's PlacedBox match at every aspect, and sits below Esc/Saves/Rename/Stopped
            var blitzTechLayer = new VisualElement { name = "blitz-tech-menu-layer", pickingMode = PickingMode.Ignore };
            blitzTechLayer.style.position = Position.Absolute;
            blitzTechLayer.style.left = 0; blitzTechLayer.style.top = 0;
            blitzTechLayer.style.right = 0; blitzTechLayer.style.bottom = 0;
            root.Add(blitzTechLayer);
            BlitzTechMenu = new Blitz.BlitzTechMenu(blitzTechLayer, this);
            _boosters = new BoosterView(root);
            _pickups = new PickupFeed(root);
            Cloister = new Cloister.CloisterView(root, this);
            _pickups.Received += Cloister.OnPickup;
            _opening = new OpeningView(root);
            NameEntry = new NameEntryView(root);
            root.Add(UiOrder.MarkFront(Stopped = new GameStoppedView()));
            Stopped.LoadSaveRequested += OpenStoppedSaves;
            Stopped.ReturnToTitleRequested += RelaunchToTitle;
            Stopped.CopyReportRequested += CopyStoppedReport;
            Stopped.QuitRequested += QuitFromStopped;
            Pause = new PauseView(root, this);
            // lane B123 (menu-open): the front tier of the root starts at the menu's layer; nothing in it is moved for
            // order's sake again (see UiOrder): later additions are placed behind it
            UiOrder.MarkFront(Pause.Layer);
            // lane B111 (pause-info): the rail's lines and its room map still
            Pause.ReadInfo = ReadPauseInfo;
            Pause.ReadClosedInfo = () => ReadPauseInfo(false);
            Pause.DrawStill = DrawPauseStill;
            // the still a room's loading keeps for the menu has the rail's own size, so the first open finds its targets made
            RoomMap.MapView.StillSize = () => Pause.StillSize;
            RoomMap.MapView.StillScale = () => PanelScale;
            RoomMap.MapView.StillLayout = () => Pause.InfoLayout;
            root.Add(UiOrder.MarkFront(_saves = new AnywhereLoadView()));
            root.Add(UiOrder.MarkFront(_rename = new CharacterRenameView()));
            _saveController = new SaveController(Paths.Data);
            _autosaves = new AutosaveKeeper(_saveController.Library, Paths.Data);
            _autosaves.Notice += SetSaveNotice;
            // the owner, 2026-12-06: two games on one save folder both copied each autosave; say so when it happens
            if (!SaveLocks.ClaimGame(Paths.Data))
            {
                Debug.LogWarning("ffx: saves: another FFXU game is already running on this save folder");
                _secondGame = true;
            }
            _saveController.Notice += message =>
            {
                SetSaveNotice(message);
                _saves.Operation(false, message);
                if (GameSettings.Flag("selftest-saves") || GameSettings.Arg("selftest-saves") != null)
                    Debug.Log($"ffx selftest: save operation: {message}");
            };
            _bootCurtain = root.Q<VisualElement>("opening");
            // lane B11 / B86: save toast and F7 look toast sit in a safe-area-clamped layer above _saves (preserving draw order over menus)
            _noticeLayer = UiOrder.MarkFront(UI.SafeArea.Attach(new VisualElement { name = "save-notice-safe", pickingMode = PickingMode.Ignore }, root));
            _saveNoticeBox = new VisualElement { name = "save-notice", pickingMode = PickingMode.Ignore };
            _saveNoticeBox.AddToClassList("save-notice");
            _noticeLayer.Add(_saveNoticeBox);
            _saveNoticePicture = new Image { scaleMode = ScaleMode.ScaleAndCrop, pickingMode = PickingMode.Ignore };
            _saveNoticePicture.AddToClassList("save-notice-picture");
            _saveNoticeBox.Add(_saveNoticePicture);
            _saveNoticeLabel = Label(_saveNoticeBox, "save-notice-text");
            Show(_saveNoticeBox, false); Show(_saveNoticePicture, false);
            _lookToast = new LookToast(_noticeLayer);
            _freeCamToast = new FreeCamToast(_noticeLayer); // lane B497: under the look toast, while it holds
            _modStopToast = new ModStopToast(_noticeLayer); // lane B544: a stopped mod is news; nothing covers this
            SayHeldStop(); // lane B544 review: a stop from before this box existed is said now, whole
            _introSkipHint = new IntroSkipHintView(root);
            _navMapTopHint = new NavMapTopMenuHint(root); // lane B587
            if (_secondGame) SetSaveNotice("Another FFXU game is already running on this save folder.", RepairNoticeSeconds);
            _saveController.Repaired += OnRepaired;
            _saveController.GameSaved += e =>
            {
                GameSaves++; LastGameSave = e;
                // the game's own writers: the autosave on a map entry, and its save menu at a sphere
                if (e.kind == "saved") _progress.Saved(e.slot == 0 ? SaveRules.AutosaveKind : "sphere save", e.playSeconds);
            };
            InstallSavesMenu();
            InstallRenameMenu();
            _saves.Repaired += OnRepaired;
            // a slot left empty by a stop between the game's open and its write gets its last good copy back
            _saveController.Repair();
            _saveController.LoadQueued += CloseOwnedSave;
            _saveController.NumberedSaved += CloseOwnedSave;
            _saves.Closed += () =>
            {
                if (_stoppedSaves) CloseStoppedSaves();
                else if (_menuSaves) Pause.CloseSaves();
                else CloseOwnedSave();
            };
            _saves.Load += entry =>
            {
                if (_stoppedSaves || GameHost.Instance?.GameStopped == true) { RelaunchWithSave(entry); return; }
                if (_menuSaves) { LoadFromMenu(entry); return; }
                _saves.Operation(true, "Loading save…"); _saveController.Load(entry);
            };
            _saves.Save += entry => {
                if (GameHost.Instance?.Game is not { } game) return;
                _saves.Operation(true, "Saving game…");
                // lane B187: the book the screen shows, whatever the last load was (Classic saves drop the picture)
                _saveController.SaveNumbered(game, entry, _sphereThumbnail, _saves.ClassicBook);
            };
        }

        private void InstallFonts(VisualElement root)
        {
            var font = Resources.Load<Font>("Lato-Regular");
            if (font == null) return;
            _textFont = FontAsset.CreateFontAsset(font);
            if (_textFont == null) return;
            root.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromSDFFont(_textFont));
            var semibold = Resources.Load<Font>("Lato-Semibold");
            if (semibold != null) _subtitleFont = FontAsset.CreateFontAsset(semibold);
            if (_subtitleFont != null)
            {
                _subtitleFont.fallbackFontAssetTable = _subtitleFallbacks;
                SubtitleFont = new StyleFontDefinition(FontDefinition.FromSDFFont(_subtitleFont));
            }
            SubtitleBoldFont = SubtitleFont;
            var bold = Resources.Load<Font>("Lato-Bold");
            if (bold != null) _subtitleBoldFont = FontAsset.CreateFontAsset(bold);
            if (_subtitleBoldFont != null)
            {
                _subtitleBoldFont.fallbackFontAssetTable = _subtitleFallbacks;
                SubtitleBoldFont = new StyleFontDefinition(FontDefinition.FromSDFFont(_subtitleBoldFont));
            }
        }

        internal static bool NeedsSubtitleFallbacks(bool hasSemibold, bool hasBold) => hasSemibold || hasBold;

        private void LoadCjkFonts(string language)
        {
            if (_cjkLoaded || _textFont == null || language is not ("jp" or "kr" or "ch")) return;
            _cjkLoaded = true;
            string[] families = { "Noto Sans CJK JP", "Yu Gothic", "Meiryo", "Noto Sans CJK KR", "Malgun Gothic", "Noto Sans CJK SC", "Microsoft YaHei" };
            var installed = new HashSet<string>(Font.GetOSInstalledFontNames(), StringComparer.OrdinalIgnoreCase);
            bool haveSubtitle = NeedsSubtitleFallbacks(_subtitleFont != null, _subtitleBoldFont != null);
            foreach (string family in families)
            {
                if (!installed.Contains(family)) continue;
                var fallback = FontAsset.CreateFontAsset(family, "Regular", 60, 6, GlyphRenderMode.SDFAA);
                if (fallback != null) _fontFallbacks.Add(fallback);
                // lane B184 / review of B200: the family's bold face for the subtitle faces (Lato Semibold and Bold);
                // a family without it falls back to its regular face
                if (!haveSubtitle) continue;
                var boldFace = FontAsset.CreateFontAsset(family, "Bold", 60, 6, GlyphRenderMode.SDFAA);
                if (boldFace != null) _subtitleFallbacks.Add(boldFace);
            }
            _textFont.fallbackFontAssetTable = _fontFallbacks;
            ModFontRegistry.SyncFallbacks(_fontFallbacks);
            if (haveSubtitle)
            {
                _subtitleFallbacks.AddRange(_fontFallbacks);
                if (_subtitleFont != null) _subtitleFont.fallbackFontAssetTable = _subtitleFallbacks;
                if (_subtitleBoldFont != null) _subtitleBoldFont.fallbackFontAssetTable = _subtitleFallbacks;
            }
        }

        internal MenuList Menu(VisualElement parent, string name, bool horizontal = false)
        {
            var list = new MenuList(parent, name, horizontal);
            _menus.Add(list);
            return list;
        }

        private double _lastPointer;
        private bool _wasFocused;

        /// <summary>
        /// The mouse cursor, every frame and before anything below can return early (a save screen used to skip the
        /// Esc menu's tick, and with it the cursor: the owner's load screen took clicks with no cursor, 2026-12-04).
        /// Coming back to the window counts as using the mouse, so the cursor shows and the idle count restarts.
        /// </summary>
        private void TickCursor()
        {
            var mouse = Mouse.current;
            bool focused = GameHost.Instance?.Focused ?? Application.isFocused, regained = focused && !_wasFocused;
            _wasFocused = focused;
            bool used = regained || mouse != null && (mouse.delta.ReadValue().sqrMagnitude > 0 || mouse.scroll.ReadValue().sqrMagnitude > 0
                || mouse.leftButton.isPressed || mouse.rightButton.isPressed || mouse.middleButton.isPressed);
            bool visible = CursorPolicy.Visible(MenuUp(), UserSettings.Current.AutoHideCursor, used,
                Time.realtimeSinceStartupAsDouble, ref _lastPointer);
            if (UnityEngine.Cursor.visible != visible) UnityEngine.Cursor.visible = visible;
        }

        /// <summary>For the checks: whether a menu that takes clicks is up now (the cursor's rule).</summary>
        internal bool MenuUpForTest => MenuUp();
        /// <summary>For the checks: which of the cursor rule's menus are up (allocates; never per frame).</summary>
        internal string MenuUpReasonForTest()
        {
            var why = new System.Text.StringBuilder();
            if (Pause is { Blocking: true }) why.Append("Esc menu; ");
            if (NameEntry is { Open: true }) why.Append("name entry; ");
            if (Shop is { Open: true }) why.Append("shop; ");
            if (_field is { FormationOpen: true }) why.Append("formation; ");
            if (_field is { PickerOpen: true }) why.Append("party-picker; ");
            if (_field is { AnyPageOpen: true }) why.Append("field-page; ");
            if (_saveScreen != 0) why.Append($"save screen {_saveScreen}; ");
            if (_menuSaves) why.Append("Saves page; ");
            if (RoomMap.MapView.Active) why.Append("map; ");
            if (StateOverlay.FullOpen) why.Append("F12 tools; ");
            if (GameHost.Instance is not { Started: true } host) why.Append("no running game; ");
            else
            {
                if (host.Captured) why.Append("input captured; ");
                if (host.View.Current is { SphereGrid: { Open: true } }) why.Append("sphere-grid; ");
            }
            if (Battle?.End is { Open: true }) why.Append("spoils; ");
            if (Battle is { ReserveOpen: true }) why.Append("battle-party; ");
            for (int i = 0; i < _menus.Count; i++)
                if (_menus[i].Shown) why.Append($"list {_menus[i].Root.name}; ");
            return why.Length == 0 ? "none" : why.ToString();
        }
        /// <summary>A menu that takes clicks is up: the Esc menu, a save screen, a view holding the input (setup,
        /// dialogs, loading), the F12 tools, the open map, the battle's spoils, or any list of choices on screen
        /// (title, battle, shop, dialogue choices). With no running game yet (the setup flow) it counts as a menu.</summary>
        private bool MenuUp()
        {
            if ((Stopped is { Open: true }) || Pause is { Blocking: true } || NameEntry is { Open: true } || Shop is { Open: true }
                || _field is { FormationOpen: true } or { PickerOpen: true } or { AnyPageOpen: true }
                || _saveScreen != 0 || _menuSaves || _stoppedSaves || RoomMap.MapView.Active || StateOverlay.FullOpen) return true;
            if (GameHost.Instance is not { Started: true } host || host.Captured) return true;
            if (host.View.Current is { SphereGrid: { Open: true } }) return true;
            if (Battle?.End is { Open: true } || Battle is { ReserveOpen: true }) return true;
            for (int i = 0; i < _menus.Count; i++)
                if (_menus[i].Shown) return true;
            return false;
        }

        /// <summary>
        /// Lane B323: called from <see cref="GameHost.Update"/> right after <see cref="PauseView.ReadOpenInput"/> and
        /// before <see cref="GameInput.Poll"/> so non-skip presses during the intro / FMV show the skip hint and are
        /// withheld before reaching the native game.
        /// </summary>
        internal void ReadIntroSkipInput(GameHost host, FfxGame game)
        {
            if (_introSkipHint == null) return;
            bool blocked = host.StartupPackPending || (Stopped is { Open: true }) || (Pause is { Blocking: true })
                || (NameEntry is { Open: true }) || _saveScreen != 0 || _menuSaves || _stoppedSaves
                || RoomMap.MapView.Active || StateOverlay.FullOpen || BugReports.Active || host.Captured;
            _introSkipHint.ReadInput(host, game, _opening, blocked, Time.realtimeSinceStartupAsDouble);
        }

        private void LateUpdate()
        {
            long telemetryStart = TelemetryProbe.Begin();
            try { LateUpdateCore(); }
            finally { TelemetryProbe.End(TelemetryPart.Ui, telemetryStart); }
        }

        private void LateUpdateCore()
        {
            TickCursor();
            FFXU.Runtime.UI.SafeArea.SyncReference(_settings);
            ApplyScale(); // review of lane B273: a resized window may fit more or less
            double uiNow = Time.realtimeSinceStartupAsDouble;
            _lookToast?.Tick(uiNow);
            _freeCamToast?.Tick(FFXU.Runtime.Cameras.CameraModes.Instance is { } camModes ? camModes.Toast : FFXU.Runtime.Cameras.CameraModes.ToastNone);
            _modStopToast?.Tick(FreeCamRowTaken(), uiNow); // lane B544
            // the Saves page shows the toast of its own Quick save; any other notice (one from before the menu opened)
            // gives way to the page, as it does to the save screen, and the page's toast (placed on its panel) closes
            // with the page
            if (_saveNoticeUntil > 0 && (uiNow >= _saveNoticeUntil || _saveScreen != 0
                || _menuSaves != _pageToast))
            {
                _saveNoticeUntil = 0; _pageToast = false;
                Show(_saveNoticeBox, false);
                ClearNoticePicture();
            }
            if (GameHost.Instance is not { Started: true, Game: { } game } host)
            {
                _fieldBackdrop?.Tick(false);
                Battle?.End?.TickBackdrop(null, false, Looks.LiveLook.Classic, true);
                return;
            }
            if (host.GameStopped)
            {
                TickGameStopped(host, game);
                return;
            }
            if (host.Error.Length != 0)
            {
                _fieldBackdrop?.Tick(false);
                Battle?.End?.TickBackdrop(null, false, Looks.LiveLook.Classic, true);
                return;
            }
            // First and on its own: a claimed pickup window is hidden, so its close must never wait on the rest.
            TickPickups(host, game);
            ItemIcons.Tick();
            // lane B98 (msg-skip): push the Fast/Classic setting into the native core on startup and live changes.
            bool msgSkipFast = MessageSkip.Active;
            if (_messageSkipFast != msgSkipFast) { _messageSkipFast = msgSkipFast; game.SetMessageSkip(msgSkipFast); }
            // Review B294 + lane B344: the native message skip and pacer follow the cutscene skip.
            bool cutsceneSkip = Pause != null && Pause.Skipping;
            if (_cutsceneSkipActive != cutsceneSkip) { _cutsceneSkipActive = cutsceneSkip; game.SetCutsceneSkipActive(cutsceneSkip); }
            // Optional full-party AP share: push Off/On into the native core on startup and live changes.
            bool apShare = ApShare.Active;
            if (_apShare != apShare) { _apShare = apShare; game.SetApShare(apShare); }
            // lane B281 (always-sensor): push Off/Always on into the native core on startup and live changes.
            bool alwaysSensor = AlwaysSensor.Active;
            if (_alwaysSensor != alwaysSensor) { _alwaysSensor = alwaysSensor; game.SetAlwaysSensor(alwaysSensor); }
            // lane B283 (blitz-techcopy): push Off/On into the native core on startup and live changes.
            bool autoTechCopy = FFXU.Runtime.UI.Blitz.BlitzAutoTechCopy.Active;
            if (_autoTechCopy != autoTechCopy) { _autoTechCopy = autoTechCopy; game.SetBlitzAutoTechCopy(autoTechCopy); }
            try
            {
                // Lane B332 review: first thing, before any early return (a room load's frames are clean ticks). The host
                // counts the ticks: its switched-off input comes back after a run of clean ones (GameHost.UiTickBegan).
                GameHost.Instance?.UiTickBegan();
                if (!_startup)
                {
                    _startup = true;
                    // Keep explicit legacy Flash screenshot diagnostics operable.
                    _ownSaves = !GameSettings.Flag("selftest-legacy-save-screen") && game.OwnSaveScreen();
                }
                double now = Time.realtimeSinceStartupAsDouble;
                _saveController.TickGuard(game);
                // Lane B332 review: while the PC menu is up the opening's view does not tick, so nothing would send the
                // logo's Start or let its hold go: the tick the view does not get lets it go, and its next tick takes it
                // again if the logo is still being skipped
                if (!Pause.Blocking)
                {
                    Flash.Poll(game, now);
                    _opening.Tick(host, game, Flash, now);
                }
                else _opening.NotTicked();
                _introSkipHint?.TickVisual(now, Looks.LiveLook.Classic, !PictureUp ? _bootCurtain : null);
                _navMapTopHint?.Tick(AirshipMap.NavMapTopMenuMouseHost.OnTopMenu && !Pause.Blocking, Looks.LiveLook.Classic, now);
                if (!_warmUpStarted)
                {
                    // Pick the boot language once: the warm-up spans many frames, and UserSettings.Effective() allocates.
                    _warmUpStarted = true;
                    string startLang = NoWarmGameGlyphs ? ""
                        : host.View.Current != null ? MessageView.LanguageCode(host.View.Current.World.Language)
                        : UserSettings.Effective().TextLanguage;
                    Pause.WarmUp(_textFont, startLang); // once, the first frame the game runs (Ui built at scene load or deferred)
                }
                if (Pause.Warm) _field?.Picker?.WarmUpTick();
                if (host.StartupPackPending || host.View.Current is not { } s)
                {
                    _fieldBackdrop.Tick(false);
                    Battle?.End?.TickBackdrop(null, false, Looks.LiveLook.Classic, true);
                    return;
                }
                if (_heldNotice != null && PictureUp)
                {
                    ShowSaveNotice(_heldNotice, _heldSeconds);
                    _heldNotice = null;
                }
                // a load puts the save's state in place: once the player has control there, nothing is unsaved
                // until the game is played
                _progress.Tick(s.Update, s.Save.Valid ? s.Save.PlayTime : -1,
                    s.World.PlayerControl && !s.World.MapLoading && !s.World.MapChange);
                string langCode = MessageView.LanguageCode(s.World.Language);
                LoadCjkFonts(langCode);
                if (!NoWarmGameGlyphs) Pause.WarmLanguageGlyphs(_textFont, langCode);
                // Review of B269: a menu up before the sliced warm-up has finished takes the rest at once, before its layout.
                if (Pause.HasPendingGlyphWarm && (s.Menus.MainMask != 0 || s.Menus.EscMenu || Pause.Blocking
                    || game.SaveScreen != 0 || _saveScreen != 0 || NameEntry is { Open: true } || Shop.Open))
                    Pause.FlushGlyphWarm();
                _text.Bind(game, s.World.Language);
                long messageCost = 0;
                if (_decoded != host.View.Decoded)
                {
                    _decoded = host.View.Decoded;
                    _lookRevision = Looks.LiveLook.Revision;
                    _hud.Render(s, _text);
                    _field.Render(s, game, _text);
                    Shop.Render(s, game, _text);
                    Battle.Render(s, _text);
                    bool blitzBlocked = Pause.Blocking || _menuSaves || _menuRename;
                    Blitz.Render(s, game, blitzBlocked);
                    // Lane B332: while the native core holds Confirm for a Tech Copy the match record says so, read here once
                    // per game update: the hold is taken the update it starts and let go the update it ends (a match that ends
                    // clears the record, and a failed host drops every hold)
                    _techCopyInput.Sync(host, FFXU.Runtime.UI.Blitz.BlitzAutoTechCopy.SendsInput(Blitz.State));
                    // lane B283: a line for each auto Tech Copy result (the game's own message doesn't name the tech)
                    if (_techCopyResults.Step(Blitz.State, _techCopyName) is { } techCopyLine) Notice(techCopyLine);
                    if (MessageView.IsBlitzEvent(s.World.Event)) BlitzCards.Render(Blitz.State, Blitz.Scorers, s, _text, blitzBlocked);
                    else BlitzCards.Hide();
                    uint hiddenMask = (PickupToasts.Active ? game.PickupHidden(s.Update) : 0)
                        | FFXU.Runtime.UI.Blitz.BlitzTechMenu.HiddenMessageMask(Blitz.State, Blitz.TechMenu, s, Looks.LiveLook.Classic, blitzBlocked);
                    long renderBegan = MessageCost != null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                    Messages.Render(s, _text, hiddenMask);
                    if (MessageCost != null) messageCost = System.Diagnostics.Stopwatch.GetTimestamp() - renderBegan;
                    if (MessageView.IsBlitzEvent(s.World.Event)) BlitzTechMenu.Render(Blitz.State, Blitz.TechMenu, s, _text, Messages, blitzBlocked);
                    else BlitzTechMenu.Hide();
                }
                else if (_lookRevision != Looks.LiveLook.Revision)
                {
                    // lane B67: F7 while paused/held updates battle UI look classes on the press frame
                    _lookRevision = Looks.LiveLook.Revision;
                    _hud.Render(s, _text);
                    _field.SyncLook();
                    Shop.SyncLook();
                    Battle.Render(s, _text);
                    bool blitzBlocked = Pause.Blocking || _menuSaves || _menuRename;
                    if (MessageView.IsBlitzEvent(s.World.Event))
                    {
                        uint hiddenMask = (PickupToasts.Active ? game.PickupHidden(s.Update) : 0)
                            | FFXU.Runtime.UI.Blitz.BlitzTechMenu.HiddenMessageMask(Blitz.State, Blitz.TechMenu, s, Looks.LiveLook.Classic, blitzBlocked);
                        Messages.Render(s, _text, hiddenMask);
                        BlitzTechMenu.Render(Blitz.State, Blitz.TechMenu, s, _text, Messages, blitzBlocked);
                    }
                }
                long tickBegan = MessageCost != null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                Messages.Tick(Time.unscaledDeltaTime);
                // lane B29: the device a button prompt names (the one last used), and the bindings
                FFXU.Runtime.UI.Text.ButtonGlyphs.Observe(Keyboard.current, Gamepad.current, Time.frameCount);
                if (MessageCost != null) MessageCost(messageCost, System.Diagnostics.Stopwatch.GetTimestamp() - tickBegan, s.Messages.Count);
                if (!Pause.Blocking)
                {
                    _hud.Place();
                    Battle.Place();
                    _followersFrame = Time.frameCount;
                    _legacySaves.Render(s, Flash);
                }
                // A sphere's prompt/fade removes field control before the native save
                // screen reservation. Freeze the last playable frame at that first edge.
                bool field = s.World.PlayerControl && !s.World.Paused && !s.World.Battle &&
                    !s.World.MapLoading && s.Menus.MainMask == 0 && !s.Menus.EscMenu && !Pause.Blocking && game.SaveScreen == 0;
                // lane B111: a place's name is read on a worker as soon as the game names the place, a few frames into a room. Asked for
                // only at the Esc menu's first open, the read ran in that frame: its first call opens the game's macro dictionary under
                // the lock the text calls take, and the open's frame waited for it (8 ms on x-left)
                int place = game.SavePlace;
                if (_placeAsked != place) { _placeAsked = place; if (place > 0) PlaceNow(game, s); }
                if (_thumbnailLevel != s.World.Level || field) _lastFieldThumbnail = null;
                if (!field && _saveThumbnailTracking && _thumbnailLevel == s.World.Level)
                    _lastFieldThumbnail = SaveCapture.Freeze();
                _thumbnailLevel = s.World.Level;
                _saveThumbnailTracking = field;
                SaveCapture.Track(field);
                // lane B567: the trace names this tick, where a finished save shows its toast (the marks inside are the save's)
                using (new ReportTrace.Span("ui: save tick")) _saveController.Tick(game);
                // lane B449: after the save controller, whose load switches the save identity the auto-sale watch goes by
                EquipmentMarks.AutoSaleMarks.Tick(game, s);
                bool saveBlocking = _ownSaves && TickOwnedSave(host, game, now);
                TickCharRename(host, game);
                if (!saveBlocking) NameEntry.Tick(host, game, NameEntryBlocked(Pause.Blocking, NameEntry.ManualOpen), now);
                if (_menuSaves) UpdateSavesPage(game);
                else if (!_menuRename && !SelfEnding && !PcMenuRouting.Claimed && FfxuKeys.PressedFree(host, FfxuAction.QuickSave))
                    QuickSaveKey(game, s.Menus.MainMask != 0 || s.Menus.EscMenu);
                if (_autosaves.Wants) _autosaves.Tick(!game.AnywhereActive, now);
                bool wasPause = Pause.Blocking;
                if (!Pause.Blocking) _boosters.Render(s, Flash, now);
                if (saveBlocking || _saveController.LoadWaiting || Saves.LoadCover.Rule.Active) Pause.CancelSkip(game, CutsceneSkip.StopReason.Ui);
                else
                {
                    if (NameEntry.Open) Pause.CancelSkip(game, CutsceneSkip.StopReason.Ui);
                    Pause.Tick(host, game, s, _text);
                }
                // lane B154 review: the radar gives way to the Esc menu and its Saves page on the frame they open, while
                // the game is held too (Blitz.Render runs only on a new game update)
                bool blitzCoverBlocked = Pause.Blocking || _menuSaves || _menuRename || saveBlocking;
                Blitz.Cover(blitzCoverBlocked);
                BlitzCards.Cover(blitzCoverBlocked);
                BlitzTechMenu.Cover(blitzCoverBlocked);
                Cloister.Tick(host, game, s,
                    Pause.Blocking || saveBlocking || NameEntry.Open || _menuSaves || _menuRename || RoomMap.MapView.Active || host.Captured,
                    now);
                // lane B14: the battle's screen UI gives way to the Esc menu (see BattleHudView.Cover)
                _hud.Cover(Pause.Blocking);
                Battle.Sensor.Cover(Pause.Blocking);
                if (Pause.Blocking) Battle.Cover();
                // lane B30: the field menu's backdrop, under its windows. It waits for the Esc menu's warm-up (the
                // two share the one capture) and steps aside while the Esc menu, a save screen or name entry is up.
                bool fieldMenuOverlay = Pause.Blocking || _saveScreen != 0 || NameEntry.Open;
                bool vanillaGridBg = SphereGridBackgroundRules.Active();
                bool onSphereGrid = s.SphereGrid != null && s.SphereGrid.Open;
                _fieldBackdrop.Tick(Pause.Warm && FieldMenuBackdrop.Shows(s, Looks.LiveLook.Classic, fieldMenuOverlay, vanillaGridBg),
                    fieldMenuOverlay || Looks.LiveLook.Classic || (vanillaGridBg && onSphereGrid));
                // lane B50: the battle results' glass/blur/dim backdrop, over its pre-fade overworld/battle capture.
                Battle.End.TickBackdrop(s, Pause.Warm, Looks.LiveLook.Classic, fieldMenuOverlay);
                // Game message windows are added to the root as they appear, so they would paint over the menu.
                // Keep the menu, the Saves page and the save toast after them. The windows themselves are not moved:
                // closing the menu shows them again exactly as they were. (The HUD is translated off instead, because
                // the glass is too clear to hide it.)
                if ((Pause.Blocking || _menuSaves || _menuRename || _saveScreen != 0) && !NameEntry.ManualOpen)
                    KeepMenuAbove(Pause.Layer.parent, Pause.Layer, _saves, _noticeLayer);
                if (NameEntry.ManualOpen)
                {
                    UiOrder.PlaceAfter(NameEntry.Layer, _rename);
                    UiOrder.Settle(NameEntry.Layer);
                }
                else if (NameEntry.Open) { UiOrder.PlaceUnderFront(NameEntry.Layer); UiOrder.Settle(NameEntry.Layer); }
                if (!wasPause && Pause.Blocking) _pauseThumbnail = _lastFieldThumbnail;
                if (!Pause.Blocking) _pauseThumbnail = null;
                for (int i = 0; i < _menus.Count; i++)
                    if (!saveBlocking) _menus[i].Pump(host, now, Pause.Blocking);
                _field.Pump(host, s, Pause.Blocking || saveBlocking || NameEntry.Open || host.Captured || RoomMap.MapView.Active || StateOverlay.FullOpen, now);
                Shop.Pump(host, s, Pause.Blocking || saveBlocking || NameEntry.Open || RoomMap.MapView.Active || StateOverlay.FullOpen, now);
            }
            catch (Exception e)
            {
                // Lane B332 review: a failure that goes on keeps the views after its line from ever ticking, so a run of FFXU's
                // own input there could never let its hold go. The host switches that input off and drops every hold when this
                // tick and the one before it both failed (GameHost.UiTickFailed), and lets it come back after clean ticks. A
                // failure that stands alone switches nothing off: the views all tick again. The once-only flag below is not
                // asked here (the battle's followers share it: one of theirs, then this tick's first failure, is no pair), so
                // the tick that switches the input off is logged whatever was logged before it.
                if (GameHost.Instance is { } failed && failed.UiTickFailed() && !failed.AutoInputOff)
                {
                    Debug.LogException(e);
                    failed.DisableAutoInput();
                    return;
                }
                if (_reportedFailure) return;
                _reportedFailure = true;
                Debug.LogException(e);
            }
        }

        /// <summary>
        /// Lane B16: the setting into the core, the core's claims into the feed (which closes the window). Runs each
        /// frame before the rest of the UI, in its own try: the core gives an untaken claim's window back after 60
        /// updates, but nothing else should hold the close up. While a menu or the pause screen covers the field the
        /// feed is hidden.
        /// </summary>
        private void TickPickups(GameHost host, FfxGame game)
        {
            try
            {
                bool on = PickupToasts.Active;
                if (_pickupToasts != on) { _pickupToasts = on; game.SetPickupToasts(on); }
                // covered too in battle: the battle command panel takes the same bottom-left corner
                bool covered = host.View.Current is not { } s || s.World.Battle || s.Menus.MainMask != 0 || s.Menus.EscMenu ||
                    Pause.Blocking || NameEntry is { Open: true } || game.SaveScreen != 0;
                if (host.View.Current is { } v) _text.Bind(game, v.World.Language); // names in the game's language
                _pickupName ??= PickupName; // one delegate, not one a frame
                _pickups.Tick(game, _pickupName, Time.realtimeSinceStartupAsDouble, covered);
            }
            catch (Exception e)
            {
                if (_reportedPickupFailure) return;
                _reportedPickupFailure = true;
                Debug.LogException(e);
            }
        }

        private Func<PickupClaim, string> _pickupName;
        private bool _reportedPickupFailure;

        // The game's own name for what was given, in the game's language (gil has none: the row says the amount).
        private string PickupName(PickupClaim c) => c.Kind == 0 || _text.Game == null ? "" : _text.Raw(c.Name);

        private bool TickOwnedSave(GameHost host, FfxGame game, double now)
        {
            int kind = game.SaveScreen;
            if (kind != 0 && _saveScreen == 0)
            {
                // the player can switch the save screen to the Anywhere book in any session (lane B187)
                _sphereThumbnail = kind == 2 ? _lastFieldThumbnail : null;
                _saveScreen = kind;
                host.Capture(_saves, true);
                _savePlaces.Clear();
                _placeNames.Clear();
                _saves.Open(_saveController.Library, !game.AnywhereActive, kind == 2, PlaceName, MemberName, _text.Language == "jp");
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
            if (BugReports.Active || ModKeys.TextInputFocused) return true; // lanes B183, B597: the bug report box, a mod's text field
            if (!_closingSave && (Keyboard.current?.escapeKey.wasPressedThisFrame == true ||
                Keyboard.current?.xKey.wasPressedThisFrame == true || Gamepad.current?.buttonEast.wasPressedThisFrame == true
                || PcMenuRouting.MouseBack))
                _saves.GoBack();
            else if (!_closingSave && host.Focused) NavigateSaves();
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
        private MenuRepeatDirections _saveRepeat, _stoppedRepeat;

        private void NavigateSaves()
        {
            var k = Keyboard.current;
            var p = Gamepad.current;
            int heldMask = GameInput.HeldPadDirMask(p);
            int freshMask = GameInput.FreshPadDirMask(p);
            if (k != null)
            {
                if (k.upArrowKey.isPressed) heldMask |= 1;
                if (k.downArrowKey.isPressed) heldMask |= 2;
                if (k.leftArrowKey.isPressed) heldMask |= 4;
                if (k.rightArrowKey.isPressed) heldMask |= 8;
                if (k.upArrowKey.wasPressedThisFrame) freshMask |= 1;
                if (k.downArrowKey.wasPressedThisFrame) freshMask |= 2;
                if (k.leftArrowKey.wasPressedThisFrame) freshMask |= 4;
                if (k.rightArrowKey.wasPressedThisFrame) freshMask |= 8;
            }
            int stepped = _saveRepeat.StepMask(heldMask, freshMask, Time.realtimeSinceStartupAsDouble);
            bool up = (stepped & 1) != 0;
            bool down = (stepped & 2) != 0;
            bool left = (stepped & 4) != 0;
            bool right = (stepped & 8) != 0;
            bool confirm = k?.cKey.wasPressedThisFrame == true;
            bool toggle = k?.tabKey.wasPressedThisFrame == true || p?.buttonNorth.wasPressedThisFrame == true;
            if (toggle && _saves.Confirming && !_saves.Renaming) _saves.ToggleConfirm();
            else if (up || down || left || right || confirm) _saves.Navigate(up, down, left, right, confirm);
        }

        private void CloseOwnedSave()
        {
            if (_closingSave || GameHost.Instance?.Game is not { } game || game.SaveScreen == 0) return;
            if (!game.CloseSaveScreen()) { _saves.Operation(false, game.LastError); return; }
            _closingSave = true;
            _closeDeadline = Time.realtimeSinceStartupAsDouble + 5;
            _saves.Operation(true, "Closing…");
        }

        private string PlaceName(int place)
        {
            if (_savePlaces.TryGetValue(place, out var name)) return name;
            return _savePlaces[place] = GameHost.Instance?.Game is { } game ? MessageView.Clean(game.PlaceName(place, _text.Language)) : "";
        }

        private string MemberName(SavedPartyMember member)
        {
            if (GameHost.Instance?.Game is not { } game) return "";
            string language = MessageView.LanguageCode(member.Language);
            LoadCjkFonts(language);
            return MessageView.Clean(game.DecodeText(member.Name, language));
        }

        // B7 calls this from Save here; eligibility and toast remain with the menu integration.
        internal void SaveHere(FfxGame game) => StartQuickSave(game);

        // ---- lane B14, addendum 2: the Esc menu's Saves page ----

        /// <summary>The hooks B7's menu calls: its Saves row shows FFXU's save screen in menu mode while the menu
        /// stays open (the game held, the input captured, the backdrop up); its Quit page gets "Quick save and quit".</summary>
        private void InstallSavesMenu()
        {
            Pause.SavesPage = on =>
            {
                if (!on) { if (_menuSaves) { _menuSaves = false; _saves.CloseAll = null; _saves.Hide(); } return true; }
                if (GameHost.Instance?.Game is not { } game) return false;
                _menuSaves = true;
                // lane B453: the page's × (and the pad's Start) closes the whole Esc menu, as on its other pages
                _saves.CloseAll = _closeAllSaves ??= () =>
                {
                    if (!_menuSaves || _saveController.Busy) return false;
                    Pause.Resume();
                    return true;
                };
                _savePlaces.Clear();
                _placeNames.Clear();
                _saves.OpenMenu(_saveController.Library, !game.AnywhereActive, PlaceName, MemberName, _text.Language == "jp");
                UpdateSavesPage(game);
                return true;
            };
            Pause.SavesBusy = () => _saveController.Busy;
            Pause.LeftQuit = () => _quitAfterSave = false;
            // The same controls as the save screen's: arrows or d-pad move, C / Enter / pad South choose, X / Esc / pad
            // East go back. While a name is typed, letters are the box's: only Enter and Escape (or the pad) act.
            Pause.SavesInput = i =>
            {
                if (!_menuSaves) return;
                if (_saves.Renaming)
                {
                    var k = Keyboard.current;
                    if (i.Escape || i.Pad == 8192 || PcMenuRouting.MouseBack) _saves.Cancel();
                    else if (i.Pad == 4096 || k?.enterKey.wasPressedThisFrame == true || k?.numpadEnterKey.wasPressedThisFrame == true) _saves.Accept();
                    return;
                }
                if (i.Pad != 0) _saves.SetPad(true, Pause.UsingPlayStation); else if (i.AnyKey) _saves.SetPad(false);
                if (i.Back) _saves.GoBack();
                else if (i.Toggle && _saves.Confirming) _saves.ToggleConfirm();
                else if (i.Up || i.Down || i.Left || i.Right || i.Confirm) _saves.Navigate(i.Up, i.Down, i.Left, i.Right, i.Confirm);
            };
            // lane B546: a cutscene takes a quick save too (it loads at the room's entrance)
            Pause.CanQuickSave = () => UserSettings.Current.AnywhereSaves && GameHost.Instance?.Game is { IsRunning: true } game
                && SaveRules.CanSave(game.SaveAvailability, MovieOnScreen());
            // lane B418: "Quit to Start Screen", greyed with its reason where it cannot go
            Pause.TitleRefusal = () =>
            {
                if (GameHost.Instance?.Game is not { IsRunning: true } game) return PauseView.TitleBusy;
                var s = GameHost.Instance.View.Current;
                return PauseView.TitleRefusalFor(_saveController.Busy, game.LoadAvailability,
                    s != null && CutsceneSkip.IsTitleOrBootMap(s.World.Map), // the title or the logo it starts with
                    (s != null && s.World.Paused) || game.PauseFade() > 0, // the game's own pause, or its fade
                    _saveController.TitleWaiting); // a quit already on its way
            };
            Pause.QuitToTitle = () => GameHost.Instance?.Game is { IsRunning: true } game && _saveController.QuitToTitle(game);
            Pause.QuickSaveAndQuit = () =>
            {
                if (GameHost.Instance?.Game is not { } game)
                {
                    _quitAfterSave = false;
                    return false;
                }
                // A refused start must not leave a quit armed for the next, unrelated quick save (UI-3). A save
                // already writing keeps its arm: that write is the one the player asked to quit after.
                bool alreadyWriting = _saveController.Busy;
                return ArmQuitAfterSave(StartQuickSave(game), alreadyWriting, ref _quitAfterSave);
            };
            _saves.QuickSave += () =>
            {
                if (GameHost.Instance?.Game is not { } game || _saveController.Busy) return;
                _saves.Operation(true, "Saving…");
                StartQuickSave(game);
            };
            _saves.LoadPrompt = entry => SaveRules.LoadPrompt(SaveRules.PromptName(entry), KeepsProgress(), UnsavedProgress, LoadLeaves(),
                entry.MadeInScene);
            _saveController.NumberedSaved += () => _progress.Saved(_saveScreen == 2 ? "sphere save" : "save", -1);
            _saveController.LoadQueued += () =>
            {
                _progress.LoadQueued();
                if (_menuSaves) Pause.Resume();
            };
            // lane B148: a battle ends (a map change finishes) through the game's own updates, which the open menu holds
            _saveController.WaitingOnGame += () => { if (_menuSaves) Pause.Resume(); };
            _saveController.QuickSaveDone += entry =>
            {
                if (entry != null) _progress.Saved(entry.ShortName.Length != 0 ? $"quick save {entry.ShortName}" : "quick save", -1);
                if (_quitAfterSave)
                {
                    _quitAfterSave = false;
                    if (entry == null) { Pause.QuitNote(SaveNotice); return; }
                    Debug.Log($"ffx: saves: quick save {(entry.ShortName.Length != 0 ? entry.ShortName + " " : "")}made; quitting");
                    FFXU.Runtime.Media.MovieView.Quit(); // over a movie its decoder is stopped first (lane B226)
                    return;
                }
                if (_loadAfterSave)
                {
                    // the progress is kept: the load follows (SaveController.SaveThenLoad); without it, nothing loads
                    _loadAfterSave = false;
                    if (entry != null) _saves.Operation(true, "Loading save…");
                    return;
                }
                if (entry == null) return;
                if (_menuSaves)
                {
                    // the page highlights the new row; the toast with its picture shows over the page as well
                    string notice = SaveRules.QuickSavedNotice(entry);
                    _saves.ShowQuick(entry.Id, notice);
                    ShowSaveNotice(notice, SaveNoticeSeconds);
                    _pageToast = true;
                    PlaceNotice(_saves.PanelBounds);
                }
                // (the trace names the picture: it was 1.4-1.7 ms a toast before lane B140 kept the frozen pixels)
                using (new ReportTrace.Span("save: notice picture")) ShowNoticePicture(_saveController.LastPicture);
            };
        }

        // ---- Character & aeon rename (Esc › Rename characters and Triangle › Status › Rename) ----

        private void InstallRenameMenu()
        {
            Pause.RenamePage = on =>
            {
                if (!on)
                {
                    _pendingRenameNotice = null;
                    if (_menuRename) { _menuRename = false; _rename.Hide(); }
                    if (NameEntry.ManualOpen) NameEntry.CancelManual();
                    return true;
                }
                if (GameHost.Instance?.Game is not { } game) return false;
                if (!game.RefreshCharRenameCatalog()) return false;
                _menuRename = true;
                _rename.CloseAll = _closeAllRename ??= () => { if (_menuRename) Pause.Resume(); };
                _pendingStatusRenameTarget = -1;
                _pendingRenameNotice = null;
                _rename.Open(null, Pause.UsingPad, Pause.UsingPlayStation);
                return true;
            };
            Pause.RenameModalOpen = () => NameEntry != null && NameEntry.ManualBlocking;
            Pause.RenameInput = i =>
            {
                if (!_menuRename || NameEntry.ManualBlocking) return;
                if (i.Pad != 0) _rename.SetPad(true, Pause.UsingPlayStation);
                else if (i.AnyKey) _rename.SetPad(false, false);
                if (i.Back) _rename.GoBack();
                else if (i.Up || i.Down || i.Confirm || i.Toggle)
                    _rename.Navigate(i.Up, i.Down, i.Confirm, i.Toggle);
            };
            _rename.Closed += () => { if (_menuRename) Pause.CloseRename(); };
            _rename.RenameRequested += (catalog, entry) => OpenManualRename(catalog, entry, fromPause: true);
            _field.StatusPage.RenameRequested = StartStatusRename;
        }

        private void StartStatusRename(byte chrId)
        {
            if (NameEntry.Open || Pause.Blocking) return;
            if (GameHost.Instance?.Game is not { } game) return;
            if (!game.RefreshCharRenameCatalog()) return;
            _pendingStatusRenameTarget = chrId;
        }

        private void OpenManualRename(CharRenameCatalog catalog, CharRenameEntry entry, bool fromPause)
        {
            if (GameHost.Instance is not { Game: { } game } host) return;
            if (fromPause && _menuRename) Show(_rename, false);
            NameEntry.OpenManual(
                host,
                catalog.ToSession(entry),
                (uint _, string newName, out string err) =>
                {
                    if (!game.ApplyCharRename(entry.target, newName, out err)) return false;
                    _pendingRenameNotice = CharacterRenameModel.RenamedNotice(entry, newName);
                    return true;
                },
                onClosed: () =>
                {
                    UiOrder.PlaceUnderFront(NameEntry.Layer);
                    if (fromPause && _menuRename) Show(_rename, true);
                });
            UiOrder.PlaceAfter(NameEntry.Layer, _rename);
            UiOrder.Settle(NameEntry.Layer);
        }

        private void TickCharRename(GameHost host, FfxGame game)
        {
            if (game == null || !game.IsRunning)
            {
                _pendingStatusRenameTarget = -1;
                _renameCatalogSeq = 0;
                _renameCatalog = null;
                _pendingRenameNotice = null;
                if (NameEntry.ManualOpen) NameEntry.CancelManual();
                return;
            }
            if (_pendingStatusRenameTarget >= 0 && (!_field.StatusPage.Open || Pause.Blocking || NameEntry.Open))
                _pendingStatusRenameTarget = -1;

            uint seq = game.CharRenameSeq();
            if (seq == 0 || seq == _renameCatalogSeq) return;
            var catalog = game.CharRenameCatalog();
            _renameCatalogSeq = seq;
            if (catalog == null) return;
            _renameCatalog = catalog;

            if (_menuRename)
            {
                string? notice = _pendingRenameNotice;
                _pendingRenameNotice = null;
                _rename.UpdateCatalog(catalog, notice);
            }
            else if (_pendingRenameNotice != null)
            {
                _pendingRenameNotice = null;
            }

            if (_pendingStatusRenameTarget >= 0 && _field.StatusPage.Open && !Pause.Blocking && !NameEntry.Open)
            {
                int target = _pendingStatusRenameTarget;
                _pendingStatusRenameTarget = -1;
                if (catalog.entries != null && target < catalog.entries.Length && catalog.entries[target] != null)
                    OpenManualRename(catalog, catalog.entries[target], fromPause: false);
            }
        }

        /// <summary>Lane B148: a movie's picture is on screen: what a load leaves, and (lane B546) why no save can be made
        /// under it.</summary>
        private static bool MovieOnScreen() => Media.MovieView.Instance is { PictureVisible: true };

        /// <summary>Lane B148: what a load from here leaves ("this battle", "this cutscene"), for its prompt; empty in
        /// free control and on the title.</summary>
        private string LoadLeaves()
        {
            if (_stoppedSaves || GameHost.Instance is not { GameStopped: false, Game: { IsRunning: true } game } host) return "";
            var s = host.View.Current;
            bool menu = s != null && (s.Menus.MainMask != 0 || s.Menus.EscMenu);
            return LoadRoute.Leaves(game.LoadAvailability, MovieOnScreen(), menu);
        }

        /// <summary>"Undo a load": whether a load from the Saves page first keeps the current progress as a quick save.</summary>
        private bool KeepsProgress() => !_stoppedSaves && GameHost.Instance is { GameStopped: false, Game: { IsRunning: true } game }
            && SaveRules.KeepsProgress(UserSettings.Current.AnywhereSaves, game.SaveAvailability, UnsavedProgress, game.SaveBorrowed);

        private void LoadFromMenu(SaveEntry entry)
        {
            if (GameHost.Instance?.Game is not { } game || _saveController.Busy) return;
            if (!KeepsProgress()) { _saves.Operation(true, "Loading save…"); _saveController.Load(entry); return; }
            _saves.Operation(true, "Keeping your progress…");
            _saveController.Library.QuickSlots = UserSettings.Current.QuickSlots;
            _loadAfterSave = true;
            _saveController.SaveThenLoad(game, MenuPicture, SaveRules.BeforeLoadingLabel(entry), entry);
            if (!_saveController.Busy) _loadAfterSave = false; // refused: the notice says why, and nothing is loaded
        }

        /// <summary>The picture of the game from before the Esc menu covered it (frozen at the last playable frame).</summary>
        private System.Threading.Tasks.Task<byte[]?> MenuPicture => _pauseThumbnail ?? _lastFieldThumbnail;

        /// <summary>
        /// "Quick save and quit" quits only when that save starts. A refused start clears any armed quit so a later
        /// unrelated quick save cannot quit the game. A save already writing keeps its arm.
        /// </summary>
        internal static bool ArmQuitAfterSave(bool started, bool alreadyWriting, ref bool quitAfterSave)
        {
            if (!started)
            {
                if (!alreadyWriting) quitAfterSave = false;
                return false;
            }
            quitAfterSave = true;
            return true;
        }

        /// <summary>A quick save: a rotating save in the Anywhere book, written on a worker (never blocks a frame). Its
        /// outcome arrives through <see cref="SaveNotice"/>. False when it could not start.</summary>
        private bool StartQuickSave(FfxGame game)
        {
            if (_saveController.Busy) return false;
            _saveController.Library.QuickSlots = UserSettings.Current.QuickSlots;
            _saveController.Save(game, MenuPicture ?? SaveCapture.Freeze());
            return _saveController.Busy;
        }

        /// <summary>The quick save key (F6) during play: saves where the game allows it, with a notice that carries the
        /// save's picture; elsewhere the notice says why not. Off with Anywhere saves off (a pure run), while the PC
        /// menu or a save screen is up, and in self-ending runs (their keys are injected).</summary>
        internal void QuickSaveKey(FfxGame game, bool gameMenu = false)
        {
            if (!UserSettings.Current.AnywhereSaves || Pause.Blocking || _saveScreen != 0 || _saveController.Busy) return;
            if (game.SaveAvailability == 0) return; // before the game's first frame: nothing to say yet
            string reason = gameMenu ? "Not while a menu is open" : SaveRules.SaveReason(game.SaveAvailability, MovieOnScreen());
            if (reason.Length != 0) { SetSaveNotice(SaveRules.Refusal("Saving", reason)); return; }
            StartQuickSave(game);
        }

        /// <summary>Every frame the Saves page is up: what this place allows, and the "Last saved" line (rebuilt only
        /// when its minute changes).</summary>
        private void UpdateSavesPage(FfxGame game)
        {
            long minutes = _progress.SavedAtPlay < 0 || _progress.Play < 0 ? -1 : Math.Max(0, _progress.Play - _progress.SavedAtPlay) / 60;
            if (minutes != _lastSavedMinutes || _progress.Changes != _lastSavedChanges)
            {
                _lastSavedMinutes = minutes; _lastSavedChanges = _progress.Changes;
                _lastSavedText = SaveRules.LastSaved(_progress.Play, _progress.SavedAtPlay, _progress.Kind);
            }
            if (!game.IsRunning)
            {
                _saves.SetPlace("", GameStoppedRules.StoppedLabel, UserSettings.Current.AnywhereSaves, _lastSavedText);
                return;
            }
            _saves.SetPlace(SaveRules.LoadReason(game.LoadAvailability), SaveRules.SaveReason(game.SaveAvailability, MovieOnScreen()),
                UserSettings.Current.AnywhereSaves, _lastSavedText);
        }

        private void ShowNoticePicture(byte[] png)
        {
            if (_saveNoticeUntil <= 0 || SaveThumbnail.Decode(png) is not { } picture) return;
            ClearNoticePicture();
            _saveNoticePicture.image = picture;
            Show(_saveNoticePicture, true);
        }

        private void ClearNoticePicture()
        {
            if (_saveNoticePicture.image is Texture2D old) Destroy(old);
            _saveNoticePicture.image = null;
            Show(_saveNoticePicture, false);
        }

        /// <summary>The F12 panel's "Save now": a new numbered save in the active book, where the game allows saving
        /// (the native pack refuses elsewhere, with its reason, through <see cref="SaveNotice"/>). Returns what to show
        /// at once.</summary>
        internal string SaveNow(FfxGame game)
        {
            if (game == null || !game.IsRunning) return GameStoppedRules.SaveRefusalMessage;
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
            // FFXU's save screen (and the Esc menu's Saves page) shows the same message in its own status line
            if (_saveScreen != 0 || _menuSaves || string.IsNullOrEmpty(message)) return;
            if (PictureUp) ShowSaveNotice(message, seconds);
            else { _heldNotice = message; _heldSeconds = seconds; }
        }

        /// <summary>Lane B86: shows the F7 look status message (replaces any visible one, no stack).</summary>
        internal void ShowLookToast(bool classic, bool pinned) =>
            _lookToast?.Show(classic, pinned, Time.realtimeSinceStartupAsDouble);

        /// <summary>The menu-over check: the save toast up, so its place in the draw order can be pictured.</summary>
        internal void ShowNoticeForTest(string message) => ShowSaveNotice(message, 30);

        // ---- lane B220 (farplane-stop): recovery when the native game thread stops ----

        private void TickGameStopped(GameHost host, FfxGame game)
        {
            _fieldBackdrop?.Tick(false);
            Battle?.End?.TickBackdrop(null, false, Looks.LiveLook.Classic, true);
            if (!Stopped.Open)
            {
                if (_saveScreen != 0) { _saves.Hide(); host.Capture(_saves, false); _saveScreen = 0; _closingSave = false; }
                if (Pause.Blocking) Pause.Resume();
                Pause.CancelSkip(game, CutsceneSkip.StopReason.GameStopped);
                _lookRevision = Looks.LiveLook.Revision;
                Stopped.ShowStopped(host.StoppedReason, host.StoppedReport, Looks.LiveLook.Classic);
            }
            else if (_lookRevision != Looks.LiveLook.Revision)
            {
                _lookRevision = Looks.LiveLook.Revision;
                Stopped.SyncLook(Looks.LiveLook.Classic);
            }
            if (_stoppedSaves) UpdateSavesPage(game);
            if (Pause.Blocking)
            {
                if (_menuSaves) UpdateSavesPage(game);
                Pause.Tick(host, game, host.View.Current, _text);
            }
            if (Pause.Blocking || _stoppedSaves || _menuSaves)
                KeepMenuAbove(Pause.Layer.parent, Pause.Layer, _saves, _noticeLayer);
        }

        /// <summary>
        /// Name entry waits under the Esc menu (not the rename that was opened from it), and under a mod's question (API 66):
        /// the Enter that answers must not send the password off, and once it is over the field has the keys again.
        /// </summary>
        internal static bool NameEntryBlocked(bool pauseBlocking, bool manual) => pauseBlocking && !manual || ModKeys.QuestionHasKeys;

        internal void TickStoppedInput(GameHost host, FfxGame game)
        {
            if (!host.GameStopped) return;
            if (BugReports.Active || ModKeys.TextInputFocused) return; // lane B597: the line the player was typing goes on; a mod's question keeps its keys
            if (!host.Focused) return;
            if (_stoppedSaves)
            {
                var keys = ReadStoppedKeys(out bool ps);
                if (_saves.Renaming)
                {
                    var k = Keyboard.current;
                    if (keys.Escape || keys.Pad == 8192 || PcMenuRouting.MouseBack) _saves.Cancel();
                    else if (keys.Pad == 4096 || k?.enterKey.wasPressedThisFrame == true || k?.numpadEnterKey.wasPressedThisFrame == true) _saves.Accept();
                    return;
                }
                if (keys.Pad != 0) _saves.SetPad(true, ps); else if (keys.AnyKey) _saves.SetPad(false);
                if (keys.Back) _saves.GoBack();
                else if (keys.Toggle && _saves.Confirming) _saves.ToggleConfirm();
                else if (keys.Up || keys.Down || keys.Left || keys.Right || keys.Confirm)
                    _saves.Navigate(keys.Up, keys.Down, keys.Left, keys.Right, keys.Confirm);
                return;
            }
            // Esc / F10 / View continue to open and close PauseView cleanly so it never gets stuck.
            Pause.ReadOpenInput(host, game);
            if (Pause.Blocking || !Stopped.Open) return;
            var stoppedKeys = ReadStoppedKeys(out bool playStation);
            // Esc / View / Settings already went to Pause.ReadOpenInput; only directional/confirm act on Stopped.
            if (!stoppedKeys.Escape && !stoppedKeys.View && !stoppedKeys.Settings)
                Stopped.HandleInput(stoppedKeys, playStation);
            // lane B266: keyboard and pad scroll the report box (the mouse wheel already does)
            var kb = UnityEngine.InputSystem.Keyboard.current;
            var gp = UnityEngine.InputSystem.Gamepad.current;
            float pages = 0f;
            if (kb != null && kb.pageDownKey.wasPressedThisFrame) pages += 1f;
            if (kb != null && kb.pageUpKey.wasPressedThisFrame) pages -= 1f;
            if (gp != null)
            {
                float y = gp.rightStick.ReadValue().y;
                if (Mathf.Abs(y) > 0.3f) pages -= y * Time.unscaledDeltaTime * 2.5f;
            }
            Stopped.ScrollReport(pages);
        }

        private PauseView.MenuKeys ReadStoppedKeys(out bool playStation)
        {
            var k = Keyboard.current;
            var p = Gamepad.current;
            int pad = GameInput.PressedPad(p);
            int heldMask = GameInput.HeldPadDirMask(p);
            int freshMask = GameInput.FreshPadDirMask(p) | (pad & 0x0f);
            if (k != null)
            {
                if (k.upArrowKey.isPressed || k.wKey.isPressed) heldMask |= 1;
                if (k.downArrowKey.isPressed || k.sKey.isPressed) heldMask |= 2;
                if (k.leftArrowKey.isPressed) heldMask |= 4;
                if (k.rightArrowKey.isPressed) heldMask |= 8;
                if (k.upArrowKey.wasPressedThisFrame || k.wKey.wasPressedThisFrame) freshMask |= 1;
                if (k.downArrowKey.wasPressedThisFrame || k.sKey.wasPressedThisFrame) freshMask |= 2;
                if (k.leftArrowKey.wasPressedThisFrame) freshMask |= 4;
                if (k.rightArrowKey.wasPressedThisFrame) freshMask |= 8;
            }
            int stepped = _stoppedRepeat.StepMask(heldMask, freshMask, Time.realtimeSinceStartupAsDouble);
            playStation = p is UnityEngine.InputSystem.DualShock.DualShockGamepad;
            bool escape = k?.escapeKey.wasPressedThisFrame == true;
            bool view = p?.selectButton.wasPressedThisFrame == true;
            bool settings = FfxuKeys.Pressed(k, FfxuAction.Settings);
            return new PauseView.MenuKeys
            {
                Escape = escape,
                View = view,
                Settings = settings,
                Pad = pad,
                Back = escape || pad == 8192 || k?.xKey.wasPressedThisFrame == true || k?.backspaceKey.wasPressedThisFrame == true || PcMenuRouting.MouseBack,
                Up = (stepped & 1) != 0,
                Down = (stepped & 2) != 0,
                Left = (stepped & 4) != 0,
                Right = (stepped & 8) != 0,
                Confirm = pad == 4096 || k?.enterKey.wasPressedThisFrame == true || k?.spaceKey.wasPressedThisFrame == true || k?.cKey.wasPressedThisFrame == true,
                Toggle = pad == 32768 || k?.tabKey.wasPressedThisFrame == true,
                AnyKey = k?.anyKey.wasPressedThisFrame == true,
            };
        }

        internal void OpenStoppedSaves()
        {
            if (_stoppedSaves) return;
            if (Pause.Blocking) Pause.Resume();
            _stoppedSaves = true;
            _saves.CloseAll = null; // lane B453: × leaves the page for the game-stopped screen
            _savePlaces.Clear();
            _placeNames.Clear();
            bool classicBook = GameHost.Instance?.Game is { } g && !g.AnywhereActive;
            _saves.OpenMenu(_saveController.Library, classicBook, PlaceName, MemberName, _text.Language == "jp");
            _saves.SetPlace("", GameStoppedRules.StoppedLabel, UserSettings.Current.AnywhereSaves, _lastSavedText);
            UiOrder.Forward(_saves);
        }

        internal void CloseStoppedSaves()
        {
            if (!_stoppedSaves) return;
            _stoppedSaves = false;
            _saves.Hide();
        }

        /// <summary>
        /// The relaunch arguments of this run: its kept flags, the game folder when only the welcome named it, and
        /// the save or the title (lane B220).
        /// </summary>
        private static string[] RelaunchArgs(string? savePath, bool classicBook) =>
            GameStoppedRules.BuildRelaunchArgs(Environment.GetCommandLineArgs(), savePath, classicBook,
                GameHost.Instance?.GameDirectory, Environment.GetEnvironmentVariable("FFX_GAME_DIR"));

        internal void RelaunchWithSave(SaveEntry entry)
        {
            if (entry == null) return;
            if (entry.Damaged || string.IsNullOrEmpty(entry.File) || !System.IO.File.Exists(entry.File))
            {
                const string missing = "Cannot load this save: its file is missing or damaged.";
                _saves.Operation(false, missing);
                Stopped.SetStatus(missing);
                return;
            }
            var args = RelaunchArgs(entry.File, entry.Classic);
            var (ok, message) = GameStoppedRules.TryRelaunch(args, RelaunchOverride);
            _saves.Operation(false, message);
            Stopped.SetStatus(message);
            if (ok && _stoppedSaves) CloseStoppedSaves();
        }

        internal void RelaunchToTitle()
        {
            var args = RelaunchArgs(null, false);
            var (ok, message) = GameStoppedRules.TryRelaunch(args, RelaunchOverride);
            Stopped.SetStatus(message);
            if (!ok) Debug.LogWarning($"ffx: return to title: {message}");
        }

        internal void CopyStoppedReport()
        {
            string report = GameHost.Instance is { StoppedReport: { Length: > 0 } r } ? r : GameStoppedRules.FormatHeadline(GameHost.Instance?.StoppedReason ?? "");
            GUIUtility.systemCopyBuffer = report;
            Stopped.SetStatus("Report copied to clipboard.");
        }

        private static void QuitFromStopped()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            FFXU.Runtime.Media.MovieView.Quit(); // over a movie its decoder is stopped first (lane B226)
#endif
        }

        private void ShowSaveNotice(string message, double seconds)
        {
            _pageToast = false; // the Saves page's Quick save sets it again after this call
            PlaceNotice(null);
            ClearNoticePicture();
            Text(_saveNoticeLabel, message);
            Show(_saveNoticeBox, true);
            _saveNoticeUntil = Time.realtimeSinceStartupAsDouble + seconds;
        }

        /// <summary>
        /// Where the notice sits: its stylesheet place (top right of the screen), or for the Saves page's own toast the
        /// right end of the page's title row, inside the panel's content edge (its border and padding: 3 + 12 at the
        /// top, 1 + 20 at the right). There it is smaller (save-notice-page) so it ends above the page's action bar at
        /// any UI scale, and covers neither the panel's edge nor its text.
        /// </summary>
        private void PlaceNotice(Rect? panel)
        {
            var root = _saveNoticeBox.parent;
            bool onPage = panel != null && root != null;
            _saveNoticeBox.EnableInClassList("save-notice-page", onPage);
            if (!onPage)
            {
                _saveNoticeBox.style.top = StyleKeyword.Null; _saveNoticeBox.style.right = StyleKeyword.Null;
                return;
            }
            var at = panel!.Value;
            _saveNoticeBox.style.top = at.yMin - root!.worldBound.yMin + 12;
            // Clear of the top-right [X] close button (right: 16, width: 34) while staying inside PanelBounds.
            _saveNoticeBox.style.right = root.worldBound.xMax - at.xMax + 60;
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
            LivePicture.Clear(); // lane B471: every picture's slot goes with the panel
            SaveCapture.Dispose();
            if (_saveNoticePicture?.image is Texture2D picture) Destroy(picture);
            if (Instance == this)
            {
                Instance = null;
                RoomMap.MapView.StillSize = null;
                RoomMap.MapView.StillScale = null;
            }
            Messages?.Dispose(); // lane B492: each window's baked next-page mark
            _opening?.Dispose(); // lane B217: the autosave chocobo sprite sheet
            Cloister?.Dispose();
            _fieldBackdrop?.Dispose();
            Pause?.Dispose();
            Battle?.End?.Dispose();
            _field?.Dispose();
            _hud?.Dispose();
            Battle?.Dispose(); // lane B28: the target outline's render hook and material
            GameHost.Instance?.Capture(_saves, false);
            if (_settings != null) Destroy(_settings);
            // Release cached mod SDF font atlases (normal + watermark) before destroying the CJK fallback fonts they reference.
            ModFontRegistry.ClearCache();
            // review of lane B184: the subtitle face and its CJK bold faces too (its list also holds the regular
            // fallbacks, destroyed once above)
            foreach (var font in _subtitleFallbacks)
                if (font != null && !_fontFallbacks.Contains(font)) Destroy(font);
            foreach (var font in _fontFallbacks) Destroy(font);
            if (_subtitleFont != null) Destroy(_subtitleFont);
            if (_subtitleBoldFont != null) Destroy(_subtitleBoldFont);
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

        /// <summary>
        /// Sets a label's text (nothing when it already shows it). Lane B465: a game text that names keys (the plain
        /// text <see cref="MessageView.Clean"/> made, <c>[C]</c>) is drawn with each key as a badge, as a message draws
        /// it (<see cref="FFXU.Runtime.UI.Text.KeyRunLabel"/>); every label that shows game text goes through here.
        /// </summary>
        internal static void Text(Label label, string text)
        {
            if (FFXU.Runtime.UI.Text.KeyRunLabel.Show(label, text)) return;
            if (label.text != text) label.text = text;
        }

        /// <summary>
        /// Lane B509: the same for a text of FFXU's own whose keys are placed (<see cref="FFXU.Runtime.UI.Text.KeyedText"/>,
        /// a hint: <see cref="Hint"/>), drawn as badges; one with no key is a plain label.
        /// </summary>
        internal static void Text(Label label, string text, int[] keySpans)
        {
            if (FFXU.Runtime.UI.Text.KeyRunLabel.Show(label, text, keySpans)) return;
            if (label.text != text) label.text = text;
        }

        /// <summary>
        /// Lane B509: a hint line of FFXU's own, written as a template (<see cref="FFXU.Runtime.UI.Text.HintLine"/>: each
        /// key a bracketed token, <c>"[Enter] confirm  ·  [Esc] back"</c>). Its keys are named for the player's device and
        /// bindings and drawn as badges. A text with no token is shown as it is.
        /// </summary>
        internal static void Hint(Label label, string template)
        {
            var text = FFXU.Runtime.UI.Text.HintLine.Of(template);
            Text(label, text.Plain, text.Spans);
        }

        /// <summary>Lane B273: draws the game UI at the Interface scale <paramref name="setting"/> (1 = "100%"); the panel
        /// scale comes from <see cref="InterfaceScale.Panel"/> (the 0.8× base and the fit cap).</summary>
        internal void SetScale(float setting)
        {
            _scaleSetting = setting;
            ApplyScale();
        }

        /// <summary>Review of lane B273: the setting last given to <see cref="SetScale"/> (self-tests set one without saving
        /// it); re-applied each frame because what fits changes with the window's shape.</summary>
        private float _scaleSetting = float.NaN;

        /// <summary>Review of lane B280: the Interface scale the panel is drawn at: the one last given to
        /// <see cref="SetScale"/> (a self-test's, unsaved), else the saved setting. Boxes sized with the scale
        /// (<see cref="ScaledBox"/>) read this, so they match what is drawn.</summary>
        internal float ScaleSetting => float.IsNaN(_scaleSetting) ? UserSettings.Current.UiScale : _scaleSetting;

        /// <summary>Lane B282: the active panel scale (for <see cref="SubtitleScale"/>; works even before Awake in EditMode).</summary>
        internal float CurrentPanelScale =>
            _settings != null && _settings.scaleMode == PanelScaleMode.ScaleWithScreenSize && _settings.scale > 0f
                ? _settings.scale
                : InterfaceScale.Panel(float.IsNaN(_scaleSetting) ? UserSettings.Current.UiScale : _scaleSetting);

        private void ApplyScale()
        {
            if (_settings == null || _settings.scaleMode != PanelScaleMode.ScaleWithScreenSize) return;
            float panel = InterfaceScale.Panel(float.IsNaN(_scaleSetting) ? UserSettings.Current.UiScale : _scaleSetting);
            if (Mathf.Abs(_settings.scale - panel) > 1e-4f)
            {
                _settings.scale = panel;
                Messages?.SyncSubtitleScale();
            }
        }

        // ---- lane B111 (pause-info): the Esc menu's left rail, and what a bug report uses ----
        /// <summary>The panel's root: its size gives the panel's scale, and an overlay that belongs to no other view (the bug
        /// report's box) goes here, on top.</summary>
        internal VisualElement? OverlayRoot { get; private set; }
        /// <summary>Screen pixels per panel unit, the panel's own scale with the UI scale setting in it (as the room map's).</summary>
        internal float PanelScale
        {
            get
            {
                var root = OverlayRoot;
                return root != null && root.resolvedStyle.height > 0 ? Screen.height / root.resolvedStyle.height : 1f;
            }
        }
        /// <summary>The Saves page's "Last saved" line as it is now ("Last saved 3 min ago (quick save Q-12)").</summary>
        internal string LastSavedLine => SaveRules.LastSaved(_progress.Play, _progress.SavedAtPlay, _progress.Kind);

        /// <summary>
        /// The place the game's save screen names this spot, as clean text ("" when the game has no name for it, and while
        /// its name is still being read: <paramref name="pending"/> then says so). The name is read on a worker, once per
        /// place: the game's first read opens its macro dictionary, which is not a frame's work. It is asked for when the room
        /// changes, so the Esc menu's open finds it in; what came goes into the Saves page's cache too.
        /// </summary>
        internal string PlaceNow(FfxGame game, Snapshot s, out bool pending) =>
            PlaceName(game, game.SavePlace, MessageView.LanguageCode(s.World.Language), out pending);

        /// <summary>
        /// The name of the place number <paramref name="index"/> stands for (the game's save-place number of a frame, for
        /// a report: the game may be in another place by the time the name has come); "" while it is still being read.
        /// </summary>
        internal string PlaceName(FfxGame game, int index, string language, out bool pending)
        {
            pending = false;
            if (index <= 0) return "";
            if (_placeNamesLanguage != language) { _placeNamesLanguage = language; _savePlaces.Clear(); _placeNames.Clear(); }
            if (!_savePlaces.TryGetValue(index, out var name))
            {
                if (!_placeNames.TryGetValue(index, out var task))
                    _placeNames[index] = task = FrameWorkers.Run(() => game.PlaceName(index, language));
                if (!task.IsCompleted) { pending = true; return ""; }
                _placeNames.Remove(index);
                _savePlaces[index] = name = task.IsCompletedSuccessfully ? MessageView.Clean(task.Result).Trim() : "";
            }
            return name;
        }

        /// <summary>The same without asking whether the name has come: what is known now.</summary>
        internal string PlaceNow(FfxGame game, Snapshot s) => PlaceNow(game, s, out _);
        internal string PlaceName(FfxGame game, int index, string language) => PlaceName(game, index, language, out _);

        private PlaceText ReadPauseInfo() => ReadPauseInfo(true);

        /// <param name="wantRoom">false while the menu is shut: an automated run is not made to read the room for it.</param>
        private PlaceText ReadPauseInfo(bool wantRoom)
        {
            var host = GameHost.Instance;
            var s = host?.View.Current;
            bool pending = false;
            string place = s != null && host!.Game is { } game ? PlaceNow(game, s, out pending) : "";
            var map = RoomMap.MapView.Instance;
            if (wantRoom) map?.WantRoom(); // an automated run reads the room for the rail's still from the first open on
            if (place.Length == 0) place = map?.CatalogueName ?? "";
            return PauseInfo.Describe(place, s?.World.Map ?? -1, s?.World.Level, s != null && s.Camera.Scene3d,
                s?.World.Battle == true, _progress.Play, LastSavedLine, pending);
        }

        private Texture? DrawPauseStill(int width, int height) => RoomMap.MapView.Instance?.DrawStill(width, height, PanelScale);

        /// <summary>A notice over the game (top right), like a save's.</summary>
        internal void Notice(string message) => SetSaveNotice(message, 8);

        /// <summary>
        /// Lane B111: a quick save for a bug report, the one the quick save key makes (through the locked library), finishing with its
        /// entry or null. Null, with the reason, where it can't be made: Anywhere saves off, another save or load busy, or the game's
        /// own refusal for this spot.
        /// </summary>
        internal System.Threading.Tasks.Task<SaveEntry?>? QuickSaveForReport(FfxGame game, out string reason)
        {
            reason = "";
            if (!UserSettings.Current.AnywhereSaves) { reason = "Anywhere saves are off"; return null; }
            if (_saveController.Busy) { reason = "another save or load was in progress"; return null; }
            if (game.SaveAvailability == 0) { reason = "the game had saved nothing yet"; return null; }
            string refusal = SaveRules.SaveReason(game.SaveAvailability, MovieOnScreen());
            if (refusal.Length != 0) { reason = "the game allows no save here (" + refusal + ")"; return null; }
            var done = new System.Threading.Tasks.TaskCompletionSource<SaveEntry?>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
            void Finished(SaveEntry? entry) { _saveController.QuickSaveDone -= Finished; done.TrySetResult(entry); }
            _saveController.QuickSaveDone += Finished;
            // lane B567: the report's own toast says the save was made, so this quick save raises no "Quick saved" toast and
            // shows no picture: that toast's frame was the longest of every report (10-14 ms on x-boss, 16-21 on x-left)
            _saveController.QuietQuickSave = true;
            if (!StartQuickSave(game))
            {
                _saveController.QuietQuickSave = false;
                _saveController.QuickSaveDone -= Finished;
                reason = "the save could not start";
                return null;
            }
            return done.Task;
        }

        internal static UnityEngine.Camera Camera => StateView3D.ClassicCamera;

        /// <summary>Lane B146: the frame <see cref="LateUpdate"/> placed the battle UI in (the followers go after it).</summary>
        private int _followersFrame = -1;

        /// <summary>
        /// Lane B146: what the battle UI puts over a battler (damage numbers, target hands), placed after the camera
        /// and the models (<see cref="UiFollowers"/>), and only in a frame the battle UI was placed in.
        /// </summary>
        internal void PlaceFollowers()
        {
            if (_followersFrame != Time.frameCount || Pause.Blocking) return;
            try
            {
                _hud.PlaceFollowers();
                Battle.PlaceFollowers();
            }
            catch (Exception e)
            {
                if (_reportedFailure) return;
                _reportedFailure = true;
                Debug.LogException(e);
            }
        }
    }

    internal sealed class UiText
    {
        internal FfxGame Game { get; private set; }
        internal string Language { get; private set; }
        /// <summary>EditMode test hook: overrides <see cref="FfxGame.DecodeText"/> without a live native handle.</summary>
        internal Func<byte[], string, string> DecodeOverrideForTest { get; set; }
        private readonly Dictionary<string, string> _raw = new(), _decoded = new();
        private readonly Dictionary<(int, bool), string> _loc = new();
        private readonly Dictionary<int, string> _kernel = new(), _kernelHelp = new(), _grid = new();
        private readonly Dictionary<long, string> _gear = new();
        private int _glyphs;
        internal int CacheVersion { get; private set; }

        internal void Bind(FfxGame game, byte language)
        {
            var code = MessageView.LanguageCode(language);
            // lane B29: a button's label follows the device and the bindings, and every cleaned text below may hold
            // one (help lines, names), so a change of either reads them all again
            int glyphs = FFXU.Runtime.UI.Text.ButtonGlyphs.Version;
            if (ReferenceEquals(Game, game) && Language == code && _glyphs == glyphs) return;
            Game = game; Language = code; _glyphs = glyphs;
            CacheVersion++;
            _raw.Clear(); _decoded.Clear(); _kernel.Clear(); _kernelHelp.Clear(); _loc.Clear(); _grid.Clear(); _gear.Clear();
            _help = default; _status = default;
        }

        internal string Raw(byte[] bytes) => Cached(bytes, _raw, true);
        internal string Decoded(byte[] bytes) => Cached(bytes, _decoded, false);

        private string Cached(byte[] bytes, Dictionary<string, string> cache, bool plain)
        {
            if (bytes == null || bytes.Length == 0) return "";
            string key = Convert.ToBase64String(bytes);
            if (cache.TryGetValue(key, out var value)) return value;
            if (cache.Count >= 512) cache.Clear();
            value = DecodeOverrideForTest != null
                ? DecodeOverrideForTest(bytes, Language ?? "en")
                : Game.DecodeText(bytes, Language);
            return cache[key] = plain ? MessageView.Clean(value) : value;
        }

        /// <summary>
        /// The game's ids that name nothing: an empty cell of a list (<c>0x00ff</c>), and a slot without a command
        /// (<c>0xffff</c>, <c>0xfffe</c>). They read as blank, as the game draws them (lane B21).
        /// </summary>
        internal static bool Empty(int id) => id == 0xff || id == 0xffff || id == 0xfffe;

        /// <summary>
        /// A kernel id's name. One without a name reads as its id in hex in development builds (to find it) and as
        /// blank in a release build; the game's empty ids are always blank.
        /// </summary>
        internal string Kernel(int id) => Kernel(id, BuildFlavor.IsDev);

        internal string Kernel(int id, bool hex)
        {
            if (Empty(id)) return "";
            if (!_kernel.TryGetValue(id, out var value)) _kernel[id] = value = MessageView.Clean(Game.KernelName(id, Language));
            return value.Length == 0 && hex ? $"0x{id:x4}" : value;
        }

        internal string KernelHelp(int id)
        {
            if (Empty(id)) return "";
            if (!_kernelHelp.TryGetValue(id, out var value)) _kernelHelp[id] = value = MessageView.Clean(Game.KernelHelp(id, Language));
            return value;
        }

        internal string Message(Snapshot snapshot, Message message)
        {
            return Game.MessageText(snapshot.Update, message.Window, Language) ?? Decoded(message.Text);
        }

        internal string BattleHelp(Snapshot snapshot) => _help.Read(this, snapshot.Update, uint.MaxValue);

        /// <summary>The battle's status line ("Stole Grenade!"), "" while the game shows none (lane B21).</summary>
        internal string BattleStatus(Snapshot snapshot) => _status.Read(this, snapshot.Update, uint.MaxValue - 1);

        private PerUpdate _help, _status;

        /// <summary>
        /// One of the native library's battle lines, read again only when the game's update changes (a frame drawn
        /// between two updates reuses it): no native call, string or markup pass on those frames (lane B21).
        /// </summary>
        private struct PerUpdate
        {
            private bool _read;
            private uint _update;
            private int _glyphs;
            private string _language, _text;

            internal string Read(UiText owner, uint update, uint window)
            {
                if (_read && update == _update && ReferenceEquals(_language, owner.Language) && _glyphs == FFXU.Runtime.UI.Text.ButtonGlyphs.Version) return _text;
                _read = true; _update = update; _language = owner.Language; _glyphs = FFXU.Runtime.UI.Text.ButtonGlyphs.Version;
                return _text = MessageView.Clean(owner.Game.MessageText(update, window, owner.Language) ?? "");
            }
        }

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

        internal string Gear(GearSpoil item) => GearName(FfxGame.GearRecord(item));

        /// <summary>A piece of gear by its record key (<see cref="FfxGame.GearRecord"/>; a battle list cell's <c>Gear</c>).</summary>
        internal string GearName(long key)
        {
            if (!_gear.TryGetValue(key, out var value)) _gear[key] = value = MessageView.Clean(Game.WeaponName(key, Language));
            return value;
        }

        /// <summary>
        /// Decodes a party member's or aeon's live save name (<c>g_SaveChrNames</c>, <c>g_SaveData + 0x634c</c>)
        /// through the game's active <see cref="Language"/> charset, matching the game's own draw path
        /// (<c>TOGetSaveChrName</c> 0x008ac850 → <c>TOGetFontInfo</c> 0x008b7240 and <c>Text_ToUtf8</c> 0x00645f50,
        /// which only ever load one charset table for <c>TOGetFFXLang()</c>). Normal PC save loads end in
        /// <c>TkMenuCopyLoadedSave</c> 0x008b54a0 → <c>setDefaultPlayerName</c> 0x00787470: names still at their
        /// default become the active language's default, custom names are converted only between scripts 1 and
        /// 9/10, and every name's language byte is set (<c>isNeedRenamePlayer</c> 0x00787370 only flags the
        /// rename popup). Developer saves (<c>TkDebugLoadViewerSave</c> 0x008b55e0) are a bare memcpy over
        /// <c>g_SaveData</c> with none of that, so the game itself shows Western devsave names garbled under
        /// <c>--language=jp</c> as well (lane B171; checked in ffx-rust by the B171 review).
        /// </summary>
        internal string Member(Snapshot s, int index)
        {
            var members = s?.Save?.Members;
            var named = members != null && index >= 0 && index < members.Count ? Raw(members[index].Name) : "";
            return named.Length == 0 ? $"#{index}" : named;
        }
    }
}
