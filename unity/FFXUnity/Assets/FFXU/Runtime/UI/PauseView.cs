using System;
using FFXU.Api;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// FFXU's PC menu (Esc, pad View/Back, F10) and the game's own cutscene pause, restyled. The menu holds the game at
    /// its frame boundary while it is open. Its trees are built at start-up and warmed (<see cref="WarmUp"/>) before
    /// the first Escape can open it, and its steady state allocates nothing per frame.
    /// </summary>
    internal sealed class PauseView : IDisposable
    {
        private enum Page { Home, Options, Features, Parameters, Confirm, Quit, Saves, Rename, Mods }
        /// <summary>The Home page's rows, in order. Add a row here and to <see cref="HomeLabels"/>; nothing else is
        /// indexed by number.</summary>
        internal enum HomeRow { Resume, Saves, Settings, Features, Parameters, Rename, Mods, Quit }
        // the last row opens the Quit page (Keep playing, Quit to Start Screen, Quit to desktop): "Quit…", not one of them
        internal static readonly string[] HomeLabels = { "Resume", "Saves", "Settings", "Special features", "Change parameters", "Rename characters", "Mods", "Quit…" };
        // ---- Character & aeon rename page (shown over this menu's backdrop while the game stays paused) ----
        /// <summary>Shows (true) or hides the Rename characters page; false when unavailable.</summary>
        internal Func<bool, bool> RenamePage;
        /// <summary>True while the manual name-entry modal is open over the Rename page.</summary>
        internal Func<bool> RenameModalOpen;
        /// <summary>One frame's presses while the Rename characters page is up (and its modal is closed).</summary>
        internal Action<MenuKeys> RenameInput;
        /// <summary>Back from the Rename characters page to Home (called by Ui).</summary>
        internal void CloseRename()
        {
            if (!_open || _page != Page.Rename) return;
            RenamePage?.Invoke(false);
            _page = Page.Home; _cursor = (int)HomeRow.Rename; _dirty = true;
            Shown(_box, true);
        }
        // ---- lane B14 (save-anywhere): the Saves page is Ui's save screen, shown in place of this menu's box while the
        // menu stays open (the game held, the input captured, the backdrop up). Ui sets these. ----
        /// <summary>Shows (true) or hides the Saves page; false when it could not open (the menu then stays on Home).</summary>
        internal Func<bool, bool> SavesPage;
        /// <summary>A save or load from the Saves page is on its way: the menu stays open until it ends.</summary>
        internal Func<bool> SavesBusy;
        /// <summary>The player left the Quit page (or the menu): a "Quick save and quit" still writing no longer quits.</summary>
        internal Action LeftQuit;
        /// <summary>One frame's presses while the Saves page is up.</summary>
        internal Action<MenuKeys> SavesInput;
        /// <summary>Whether a quick save can be made now: the Quit page then has its "Quick save and quit" row.</summary>
        internal Func<bool> CanQuickSave;
        /// <summary>Makes a quick save, then quits; false when the save could not start.</summary>
        internal Func<bool> QuickSaveAndQuit;
        /// <summary>Lane B418: "Quit to Start Screen" between "Keep playing" and "Quit to desktop" (the owner, 2026-12-15).
        /// </summary>
        internal const int QuitKeepRow = 0, QuitTitleRow = 1, QuitDesktopRow = 2, QuitAfterSaveRow = 3;
        internal static readonly string[] QuitRows = { "Keep playing", "Quit to Start Screen", "Quit to desktop" };
        internal static readonly string[] QuitRowsWithSave = { "Keep playing", "Quit to Start Screen", "Quit to desktop", "Quick save and quit" };
        /// <summary>Lane B611: in a shared multiplayer battle (nothing can be saved then) the last row leaves it, which works
        /// without the mod that shares it: the player plays the battle on alone.</summary>
        internal static readonly string[] QuitRowsShared = { "Keep playing", "Quit to Start Screen", "Quit to desktop", "Leave the shared battle" };
        /// <summary>Lane B611: whether a battle is shared, and leaving it. The mod loader sets them.</summary>
        internal static Func<bool> SharedBattleRuns, LeaveSharedBattle;
        /// <summary>Lane B418: why "Quit to Start Screen" cannot go now ("" when it can). Ui sets it.</summary>
        internal Func<string> TitleRefusal;
        /// <summary>Lane B418: back to the start screen the game's own way (its game-over jump to the title), through the
        /// same route a load takes (a battle left first, a movie skipped, a menu closed); false when it could not start.</summary>
        internal Func<bool> QuitToTitle;
        internal const string TitleBusy = "Not while a save or load is under way",
            TitleOnItsWay = "Already going to the start screen",
            TitleHere = "Already at the start screen",
            TitleGamePaused = "Resume the game first";
        /// <summary>
        /// Lane B418: whether "Quit to Start Screen" goes now, and why not: never during a save or load write (or one
        /// waiting for its moment), not at the title itself, and not where the game refuses a load (its save screen,
        /// name entry, blitzball, game over, booting: <see cref="Saves.LoadRoute.Refusal"/>). A battle, a cutscene or a
        /// map change is fine: the route leaves the battle or waits, as a load does. Not under the game's own pause (Start)
        /// either: its jump to the title keeps that pause and the timers and sounds it stopped. A quit already on its way
        /// says so rather than blaming a save or load. "" when it can go.
        /// </summary>
        internal static string TitleRefusalFor(bool saveBusy, int loadAvailability, bool atTitle, bool gamePaused = false,
            bool titleWaiting = false) =>
            titleWaiting ? TitleOnItsWay
            : saveBusy ? TitleBusy
            : atTitle ? TitleHere
            : gamePaused ? TitleGamePaused
            : FFXU.Runtime.Saves.LoadRoute.Refusal(loadAvailability);
        private readonly bool[] _quitEnabled = { true, true, true, true };
        private string _titleRefusal = "";
        internal bool QuitRowEnabledForTest(int row) => _quitEnabled[row];
        internal string NoteForTest => _noteLabel.text;
        /// <summary>The Quit page's note (lane B14: "Saving…", or why the save did not happen).</summary>
        internal void QuitNote(string note) { if (_open && _page == Page.Quit) { _note = note; _dirty = true; } }
        internal int RowCountForTest => _rows[(int)_page].Length;
        /// <summary>Back from the Saves page to Home (called by Ui).</summary>
        internal void CloseSaves()
        {
            if (!_open || _page != Page.Saves) return;
            SavesPage?.Invoke(false);
            _page = Page.Home; _cursor = (int)HomeRow.Saves; _dirty = true;
            Shown(_box, true);
        }
        private static readonly string[] Parameters = { "Get all items", "Unlock all skills", "Maximum gil" };
        private static readonly int[] ParamIds = { 0x2b6, 0x2bd, 0x2c4 };
        private static readonly string[] ResumeLabel = { "Resume" };
        private static readonly string[] SpeedRows = { "Speed    Normal", "Speed    ×2", "Speed    ×4" };
        private static readonly string[] PowerRows = { "Supercharge    Off", "Supercharge    On" };
        private static readonly string[] EncounterRows = { "Encounters    None", "Encounters    Normal", "Encounters    Frequent" };
        private static readonly string[] AutoRows = { "Auto battle    Off", "Auto battle    On" };
        /// <summary>
        /// Lane B453: the key help as key badges (<see cref="KeyBadgeRow"/>), one set per page kind (Home, a page, the
        /// Mods page) and device (keyboard, Xbox-style pad, PlayStation pad), built once with their clicks: Close resumes,
        /// Back goes back, Confirm picks the highlighted row. They replace B290's and B435's "[Esc] Back ..." text lines.
        /// </summary>
        private readonly KeyHint[][] _homeHints = new KeyHint[3][], _pageHints = new KeyHint[3][], _modsHints = new KeyHint[3][];
        private readonly KeyBadgeRow _keys;
        /// <summary>Lane B453: the breadcrumb (rail top) and Back / Close (the box's top right).</summary>
        private readonly ShellHeader _shell;
        /// <summary>Lane B453: "Go to" at the rail's foot: the top-level sections, a click away from any page (the
        /// owner, 2026-12-16: "list of top level submenus"). Shown where it clears what the rail holds above it.</summary>
        private readonly VisualElement _goto;
        private readonly Label[] _gotoItems = new Label[GotoRows.Length];
        private static readonly HomeRow[] GotoRows = { HomeRow.Saves, HomeRow.Settings, HomeRow.Features, HomeRow.Mods, HomeRow.Quit };
        private bool _gotoShown = true;
        private const string Applying = "Applying…", Applied = "Applied.", Failed = "Could not apply the change.", NotNow = "Not available now.";
        private readonly VisualElement _dim, _box, _rail, _pause;
        /// <summary>The Esc menu's layer (glass, pages, prompts). Later siblings paint on top of game messages.</summary>
        internal VisualElement Layer => _dim;
        internal string HelpTextForTest => _keys.Text;
        /// <summary>Lane B453: the shell's parts, for the checks.</summary>
        internal KeyBadgeRow KeysForTest => _keys;
        internal ShellHeader HeaderForTest => _shell;
        internal bool GotoShownForTest => _gotoShown;
        internal bool ClickGotoForTest(HomeRow row) { int i = Array.IndexOf(GotoRows, row); return i >= 0 && ClickGoto(i); }
        /// <summary>Lane B453: the shell's layout as the self-check logs it (a "FAULT" in it fails the check).</summary>
        internal string ShellReport() => ShellChecks.Report(_box, _rail, _title, _shell, _keys, _footer, _goto, _gotoShown, Screen);
        private readonly Label _title, _noteLabel, _pauseTitle;
        private readonly VisualElement _footer;
        // Review of B250: drawn only while warming, so the fallback font's atlas holds FallbackGlyphs before any menu.
        private readonly Label _warmGlyphs = new Label(FallbackGlyphs)
        {
            pickingMode = PickingMode.Ignore,
            style = { position = Position.Absolute, left = 0, top = 0 },
        };
        private readonly MenuList _menu, _categories;
        /// <summary>Lane B111 (pause-info): the left rail's room map and place.</summary>
        private readonly PauseInfoView _info;
        /// <summary>Lane B111: the rail's lines for where the player is now, and the room map's still as a picture of the
        /// given pixel size (null when the room has none yet). Ui sets both.</summary>
        internal Func<PlaceText> ReadInfo;
        /// <summary>Lane B129 review: the same lines read while the menu is shut (no room read is asked for).</summary>
        internal Func<PlaceText>? ReadClosedInfo;
        /// <summary>Lane B129 review: changes whenever the shut rail was laid out with new lines.</summary>
        internal int InfoLayout => _info.LayoutRevision;
        internal Func<int, int, Texture?>? DrawStill;
        /// <summary>Lane B111: the pixel size of the rail's map frame as laid out now ((0, 0) before the first layout).</summary>
        internal (int Width, int Height) StillSize => _info.StillSize();
        private readonly OptionsPanel _options;
        /// <summary>Lane B290: the Mods page (Esc › Mods, Settings › Mods › Mod actions).</summary>
        private readonly ModActionsView _mods;
        private bool _modsFromOptions;
        internal ModActionsView ModsViewForTest => _mods;
        internal void OpenModsForTest(bool fromOptions) => OpenMods(fromOptions);
        private readonly PcMenuBackdrop _background;
        private readonly string[][] _rows = { HomeLabels, null, new string[4], new string[3], new string[2], QuitRows, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>() };
        private readonly bool[] _homeEnabled = new bool[HomeLabels.Length];
        private readonly Action<int, bool> _select, _category;
        private readonly Action _resume;
        private Page _page;
        private int _cursor, _param, _warmStep = -1, _cameraWait, _restStep, _closedAt;
        private bool _presentHome;
        private readonly Label _speedNotice, _skipNotice;
        private readonly CutsceneSkip _skip = new();
        private readonly Action<double> _setSpeed;
        private readonly Action<int, int> _tapConfirm;
        private readonly Action<int> _clearTap;
        private readonly Func<bool> _skipMovie;
        private double _speedNoticeUntil;
        // lane B163: game speed ×1 while one of the game's timed mini-games runs
        private readonly MinigameSpeed _minigame = new MinigameSpeed();
        internal MinigameSpeed Minigame => _minigame;
        internal const string MinigameNotice = "Game speed ×1 for the mini-game";
        /// <summary>The cutscene skip's notice.</summary>
        internal const string SkipNoticeText = "Skipping…";
        private const double SpeedNoticeSeconds = 1.5;
        private static readonly bool SelfEnding = Boot.IsSelfEnding(Environment.GetCommandLineArgs());
        private GameHost _host;
        private FfxGame _game;
        private UiText _text;
        private bool _open, _dirty, _pad, _playStation, _warnedIggy, _direct, _wasLive, _warm;
        private int _openedAt;
        private long _pending;
        private string _note = "";
        private MenuRepeatDirections _navRepeat;
        internal bool Blocking => _open;
        internal bool UsingPad => _pad;
        internal bool UsingPlayStation => _playStation;
        /// <summary>The warm-up has run: the first open costs no more than a later one.</summary>
        internal bool Warm => _warm;
        internal string Screen => _open ? _page.ToString() : IsShown(_dim) && IsShown(_pause) ? "Pause" : "";
        internal int Cursor => _cursor;
        internal long AppliedGil { get; private set; }
        internal int SettingsCategory => _options.Category;
        /// <summary>For the checks: the row the category rail marks as selected.</summary>
        internal int RailCursorForTest => _categories.Cursor;
        internal int OpenedAt => _openedAt;
        internal PcMenuMeasurements Measurements { get; }
        internal OptionsPanel Options => _options;
        internal void SelectRow(int row) => Select(row, true);
        internal void SelectHome(HomeRow row) => Select((int)row, true);
        internal void BackForTest() => Back();
        internal void SetCategoryForTest(int index) => SetCategory(index, true);
        internal void ToggleCursorForTest() => _options.ToggleCursorForTest();
        /// <summary>The speed hotkeys' step (the keys themselves are off in self-ending runs).</summary>
        internal void StepSpeedForTest(FfxGame game, int step) => StepSpeed(game, step);
        internal bool SpeedNoticeShown => IsShown(_speedNotice);
        internal string SpeedNotice => _speedNotice.text;
        internal bool Skipping => _skip.Active;
        /// <summary>Lane B322: true while this view holds the host's auto-input for a running skip (its Confirm taps
        /// and its speed go on in an unfocused window; the player's own keys still wait for the focus).</summary>
        internal bool SkipInputHeld => _skipInput.Held;
        /// <summary>
        /// Lane B215: a speed chosen by hand while a cutscene skip runs (the operations menu's Speed row, a mod's
        /// speed request, the developer panel's field): the skip leaves it alone and it stays when the skip ends.
        /// </summary>
        internal void NoteHandPickedSpeed()
        {
            _skip.NoteHandSpeed();
            Ui.Instance?.Cloister?.NoteHandSpeed(); // review of B443: the cloister skip's ×8 hold, too
            // lane B443: a mini-game's or a menu's ×1 hold gives nothing back over a speed picked by hand
            if (_minigame.NoteHandSpeed())
                Debug.Log($"ffx minigame: speed picked by hand during {MinigameSpeed.ReasonName(_minigame.Reason)}, kept when it ends");
        }

        /// <summary>
        /// Lane B443: the speed a speed step starts from: the player's own, not the ×1 a mini-game's or a menu's hold
        /// runs the game at (<see cref="MinigameSpeed.PlayerSpeed"/>). The owner's bvyt11 report: steps taken from the
        /// conveyor's ×1 left the game at ×0.5 where they expected ×3.
        /// </summary>
        internal double PlayerSpeed(FfxGame game) => game == null ? 1 : _minigame.PlayerSpeed(game.Speed);
        internal bool SkipNoticeShown => IsShown(_skipNotice);
        internal string SkipNotice => _skipNotice.text;
        internal CutsceneSkip.StopReason LastSkipStop => _skip.LastStop;
        internal int SkipTaps => _skip.Taps;
        internal CutsceneSkip.TriggerResult TriggerCutsceneSkipForTest(GameHost host, FfxGame game) => TriggerCutsceneSkip(host, game);
        internal bool CancelCutsceneSkipForTest(FfxGame game) => CancelSkip(game, CutsceneSkip.StopReason.UserCancel);

        internal PauseView(VisualElement root, Ui ui)
        {
            if (GameSettings.Flag("selftest-ux") || GameSettings.Flag("pc-menu-metrics") || GameSettings.Flag("selftest-pc-menu-bench"))
                Measurements = new PcMenuMeasurements();
            for (int i = 0; i < _homeEnabled.Length; i++) _homeEnabled[i] = true;
            _homeEnabled[(int)HomeRow.Parameters] = false;
            _homeEnabled[(int)HomeRow.Rename] = false;
            _homeEnabled[(int)HomeRow.Mods] = false; // lane B290: on while a mod has an action
            _select = Select;
            _category = SetCategory;
            _resume = Resume;
            _setSpeed = speed => _game?.SetSpeed(speed);
            _tapConfirm = (scan, updates) => _host?.TapUpdates(scan, updates);
            _clearTap = scan => _host?.ClearTap(scan);
            _skipMovie = () => Media.MovieView.Instance?.Skip() == true;
            var style = Resources.Load<StyleSheet>("pc-menu");
            _dim = new VisualElement { name = "pause-layer", pickingMode = PickingMode.Ignore };
            if (style != null) _dim.styleSheets.Add(style);
            _dim.AddToClassList("ui-dimmer"); root.Add(_dim);
            _dim.RegisterCallback<PointerUpEvent>(e =>
            {
                if (_open && e.target == _dim && e.button == 0) { Resume(); e.StopPropagation(); }
            });
            // The menu owns keyboard and pad input: UI Toolkit's own navigation would act twice on one press.
            _dim.RegisterCallback<NavigationMoveEvent>(StopNavigation, TrickleDown.TrickleDown);
            _dim.RegisterCallback<NavigationSubmitEvent>(StopNavigation, TrickleDown.TrickleDown);
            _dim.RegisterCallback<NavigationCancelEvent>(StopNavigation, TrickleDown.TrickleDown);
            _background = new PcMenuBackdrop(_dim);
            var area = SafeArea.Create(_dim, SafeAreaRole.Menu); // lane B11 / B84: the menu keeps to its safe area; the dim and glass fill the window
            _box = Ui.Panel(area, "pc-menu"); _box.AddToClassList("pc-shell"); _box.pickingMode = PickingMode.Position;
            var body = new VisualElement(); body.AddToClassList("pc-body"); _box.Add(body);
            _rail = new VisualElement(); _rail.AddToClassList("pc-rail"); body.Add(_rail);
            // lane B453: the breadcrumb is the rail's head (where the wordmark was: "FFX|Unity" is its first crumb); Back and
            // Close sit in the box's top right corner, the same place on every page
            _shell = new ShellHeader(_rail, _box);
            _shell.CrumbRow.AddToClassList("pc-wordmark");
            _shell.Buttons.AddToClassList("pc-shell-buttons");
            _shell.Back = ShellBack; // what Esc does: one level at a time (a mod's actions → the mods list)
            _shell.Close = Resume;
            _shell.CrumbClicked = CrumbClicked;
            _info = new PauseInfoView(_rail, _shell.CrumbRow, (w, h) => DrawStill?.Invoke(w, h));
            _categories = ui.Menu(_rail, "pc-categories");
            _categories.Present(OptionsPanel.Categories, 0, local: _category);
            var content = new VisualElement(); content.AddToClassList("pc-content"); body.Add(content);
            _title = Ui.Label(content, "pc-heading", "Paused");
            // Home's rows and the settings pages share one area and swap by translate (see OptionsPanel.Move).
            var pages = new VisualElement { pickingMode = PickingMode.Ignore }; pages.AddToClassList("pc-page-host"); content.Add(pages);
            _menu = ui.Menu(pages, "pc-rows");
            _menu.Root.AddToClassList("pc-page-fill"); _menu.Root.usageHints = UsageHints.DynamicTransform;
            _categories.Root.usageHints = UsageHints.DynamicTransform;
            _menu.Present(HomeLabels, 0, local: _select);
            _options = new OptionsPanel(pages, ui);
            _mods = new ModActionsView(pages, ui); // lane B290
            _options.OpenModActions = () => OpenMods(true);
            _options.EscMusicChanged = RefreshAudioHold; // lane B356
            _options.HandPickedSpeed = NoteHandPickedSpeed; // lane B443
            // The selection recolours rows (background, border, label): with DynamicColor that is a colour update, not a
            // new mesh, so moving the cursor does not allocate in the repaint.
            foreach (var list in new[] { _menu.Root, _categories.Root })
                list.Query(className: "ui-row").ForEach(row =>
                {
                    row.usageHints |= UsageHints.DynamicColor;
                    foreach (var child in row.Children()) child.usageHints |= UsageHints.DynamicColor;
                });
            _noteLabel = Ui.Label(content, "ui-copy");
            _goto = Goto(_rail);
            // lane B453: the key help as badges in the box's foot (panel-foot: its corners follow the panel's)
            _footer = new VisualElement { name = "pc-help", pickingMode = PickingMode.Ignore };
            _footer.AddToClassList("pc-help"); _footer.AddToClassList("panel-foot");
            _box.Add(_footer);
            _keys = new KeyBadgeRow(_footer, "pc-keys", 6);
            BuildHints();
            _keys.Show(_homeHints[0]);
            _shell.Buttons.BringToFront(); // order: built once, last child of the box (over the footer and body for clicks), never moved again
            _pause = Ui.Panel(area, "pause", 320); Ui.Center(_pause); _pause.style.top = Length.Percent(38);
            _pauseTitle = Ui.Label(_pause, "pc-heading", PauseTitle(true, false));
            ui.Menu(_pause, "resume").Present(ResumeLabel, 0, local: (_, click) => { if (click) ResumeFromCard(); });
            // DynamicColor too: the warm-up's opacity 0.01 -> 1 is then a colour-table update, not a render-chain rebuild.
            _dim.usageHints = _box.usageHints = _pause.usageHints = UsageHints.DynamicTransform | UsageHints.DynamicColor;
            // The speed hotkeys' notice: one label, its text one of the prebuilt UserSettings.SpeedNotices, shown for
            // about 1.5 s by moving it on screen (no allocation outside a key press).
            _speedNotice = Ui.Label(Ui.Safe(root), "pc-speed-notice", UserSettings.SpeedNotices[2]);
            if (style != null) _speedNotice.styleSheets.Add(style);
            _speedNotice.usageHints = UsageHints.DynamicTransform;
            Shown(_speedNotice, false);
            _skipNotice = Ui.Label(Ui.Safe(root), "pc-speed-notice", SkipNoticeText);
            if (style != null) _skipNotice.styleSheets.Add(style);
            _skipNotice.usageHints = UsageHints.DynamicTransform;
            Shown(_skipNotice, false);
            Shown(_dim, false); Shown(_box, false); Shown(_pause, false);
        }

        /// <summary>
        /// Shows or hides one of the menu's layers by moving it on or off screen. Neither display (a display:none
        /// subtree loses its render data and is rebuilt, allocating, when shown) nor visibility (an inherited style:
        /// the whole subtree is restyled) is used: a translate on a DynamicTransform element changes one transform, so
        /// opening costs no style, layout or mesh work. Off screen, the layer is culled and takes no pointer events.
        /// </summary>
        private static void Shown(VisualElement e, bool show)
        {
            var at = show ? OnScreen : OffScreen;
            if (e.style.translate.value.x.value != at.x.value) e.style.translate = at;
        }
        private static readonly Translate OnScreen = new Translate(0, 0), OffScreen = new Translate(-100000, 0);
        private static bool IsShown(VisualElement e) => e.style.translate.value.x.value == 0;

        // ---- lane B418 (pause-menu-polish): the game's own pause, its card and its glass ----

        /// <summary>The pause card's title: "Paused" while the player has control or in a battle, "Cutscene paused" only
        /// in an event (a cutscene, a dialogue), from the game's own mode (the owner, 2026-12-15: it said "Cutscene
        /// paused" with no cutscene).</summary>
        internal static string PauseTitle(bool playerControl, bool battle) =>
            playerControl || battle ? "Paused" : "Cutscene paused";

        private readonly PauseCardFade _cardFade = new PauseCardFade();
        private FFXU.Runtime.RoomMap.MapBackdrop _pauseGlass;
        private float _layerOpacity = 1;
        private bool _cardSettled;
        /// <summary>The game's pause glass is wanted (Remastered glass, under the card); off for tests.</summary>
        internal static bool PauseGlassEnabled = true;
        /// <summary>The glass under the pause card at full depth: a subtle blur, lighter than the Esc menu's.</summary>
        internal const float PauseGlassStrength = 0.6f;
        internal float CardAlpha => _cardFade.Alpha;
        internal bool CardShown => IsShown(_dim) && IsShown(_pause);
        internal string CardTitle => _pauseTitle.text;
        internal float LayerOpacity => _layerOpacity;
        internal int CardResumes { get; private set; }

        private void SetLayerOpacity(float opacity)
        {
            if (opacity == _layerOpacity) return;
            _layerOpacity = opacity;
            _dim.style.opacity = opacity;
        }

        /// <summary>The closed menu's frame: the pause card and its glass follow the game's own pause transition.</summary>
        private void TickPauseCard(FfxGame game, Snapshot s, bool worldPaused, bool escMenu, double now)
        {
            double dt = _cardAt < 0 ? 0 : Math.Max(0, now - _cardAt);
            _cardAt = now;
            int depth = game != null && game.IsRunning ? game.PauseFade() : 0;
            double speed = game != null && game.IsRunning ? game.Speed : 1;
            ApplyPauseCard(worldPaused, escMenu, depth, speed, dt,
                s != null && s.World.PlayerControl, s != null && s.World.Battle);
        }
        private double _cardAt = -1;

        /// <summary>
        /// One closed frame of the pause card (no game access: testable). <paramref name="depth"/> is the game's pause
        /// depth (0..64, <see cref="FfxGame.PauseFade"/>), -1 when the library cannot say (the card then times the
        /// game's 16 updates itself). The card, its dim and its glass fade together over the game's transition.
        /// </summary>
        internal void ApplyPauseCard(bool worldPaused, bool escMenu, int depth, double speed, double dt, bool playerControl, bool battle)
        {
            if (escMenu)
            {
                // the game's own PC menu (closed by Tick as unexpected): the plain dim, at once
                _cardFade.Reset(); _cardSettled = false;
                SetLayerOpacity(1); Shown(_dim, true); Shown(_pause, false);
                _pauseGlass?.Off();
                return;
            }
            float alpha = _cardFade.Tick(depth, worldPaused, speed, dt);
            _cardSettled = worldPaused && _cardFade.Settled;
            bool show = alpha > 0;
            if (show) Ui.Text(_pauseTitle, PauseTitle(playerControl, battle));
            SetLayerOpacity(show ? alpha : 1);
            Shown(_dim, show); Shown(_pause, show);
            if (!PauseGlassEnabled || !show) { _pauseGlass?.Off(); return; }
            _pauseGlass ??= new FFXU.Runtime.RoomMap.MapBackdrop();
            _pauseGlass.Sync(alpha * PauseGlassStrength, false);
        }

        /// <summary>Confirm (C / Enter / pad South) on the shown card resumes, as a click on its Resume does, once the
        /// game is fully paused (its own Start press is only read then).</summary>
        internal bool CardTakesConfirm => !_open && _cardSettled && IsShown(_pause);

        /// <summary>Resumes the game's own pause with its Start key (the card's Resume, clicked or confirmed).</summary>
        private void ResumeFromCard()
        {
            if (!_cardSettled) return;
            CardResumes++;
            _host?.Tap(IntroSkipRules.StartScan, 0.22);
        }
        /// <summary>Tests: one frame's Confirm on the closed menu (true when the card took it).</summary>
        internal bool ConfirmOnCardForTest()
        {
            if (!CardTakesConfirm) return false;
            ResumeFromCard();
            return true;
        }

        /// <summary>Whether the row under the cursor can be chosen (Home's and the Quit page's greyed rows are skipped).</summary>
        private bool RowEnabled(int row) => _page switch
        {
            Page.Home => _homeEnabled[row],
            Page.Quit => _quitEnabled[row],
            _ => true,
        };

        /// <summary>Lane B418: greys "Quit to Start Screen" with its reason (shown as the page's note) or lets it go.</summary>
        internal void SyncTitleRow(string refusal)
        {
            bool enabled = refusal.Length == 0;
            if (_quitEnabled[QuitTitleRow] == enabled && _titleRefusal == refusal) return;
            _quitEnabled[QuitTitleRow] = enabled;
            _titleRefusal = refusal;
            _dirty = true;
        }

        private static void StopNavigation(EventBase e) => e.StopPropagation();

        // ---- Warm-up ----

        /// <summary>
        /// Printable ASCII and the menus' symbols, added to the text font's atlas at warm-up. A glyph first drawn later
        /// grows the dynamic atlas on that frame: the Triangle table's "—" cost its first open +45 ms and +7.4 MB
        /// (review of B250). UiWarmGlyphsTests fails on a UI symbol missing from here and from FallbackGlyphs.
        /// </summary>
        internal const string WarmGlyphs =
            " !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~‹›×…·↑↓←→○—±Δ–‘’“”•↕−□●°¼½";

        /// <summary>
        /// The menus' symbols Lato lacks: UI Toolkit draws them from its text settings' fallback font, which FFXU does
        /// not hold, so they are warmed by drawing them once in the hidden warm-up tree (<see cref="_warmGlyphs"/>).
        /// </summary>
        internal const string FallbackGlyphs = "▸▾␣▲△▶▼◀◂◆★✓✚";

        /// <summary>
        /// Lane B263: additional Lato glyphs used by runtime-decoded game text (kernel strings, item/ability/gear
        /// names) in each Western language. Warmed once at boot for the active language (&lt;1 ms) so first-open of
        /// Items/Abilities/Equipment does not grow the dynamic SDF atlas. CJK stays with the per-language fallback fonts.
        /// </summary>
        internal static string LanguageGlyphs(string language) => NormalizeLanguage(language) switch
        {
            "de" => "ÄÖÜßäöü",
            "fr" => "àâèéêîïñôû",
            "it" => "ºàèéìñòù",
            "sp" => "¡¿ÁÉÚáéíñóú",
            _ => "",
        };

        private static string NormalizeLanguage(string language) => language switch
        {
            "es" => "sp",
            "en" => "us",
            _ => language ?? "",
        };

        /// <summary>
        /// Lane B269: max new Lato glyphs rasterized per update during boot and language warm-up so no single update
        /// exceeds ~0.5 ms (whole boot batch was ~5-6 ms in one call, per-language ~0.7-1.1 ms).
        /// </summary>
        internal const int WarmGlyphSliceSize = 2;
        internal double WarmGlyphsMs { get; private set; }
        internal double WarmGlyphsMaxStepMs { get; private set; }
        internal int WarmGlyphsSteps { get; private set; }
        internal double WarmLanguageGlyphsMs { get; private set; }
        internal double WarmLanguageGlyphsMaxStepMs { get; private set; }
        internal string WarmedLanguage { get; private set; } = "";
        internal bool HasPendingGlyphWarm => _warmFont != null && _warmGlyphCursor < _warmGlyphQueue.Length;
        internal System.Collections.Generic.IReadOnlyList<double> WarmGlyphsStepMs => _warmGlyphStepMs;
        private FontAsset _warmFont;
        private string _warmGlyphQueue = "";
        private int _warmGlyphCursor;
        private readonly System.Collections.Generic.List<double> _warmGlyphStepMs = new System.Collections.Generic.List<double>(24);
        private readonly char[] _warmGlyphBuf = new char[WarmGlyphSliceSize];
        /// <summary>Self-test seam (--glyph-early-open): while set, no slice runs, so a menu can open with glyphs queued.</summary>
        internal static bool HoldGlyphSlicesForTest;
        /// <summary>The last synchronous fallback (a menu opened with glyphs still queued): glyphs added and its ms.</summary>
        internal int GlyphFlushAdded { get; private set; }
        internal double GlyphFlushMs { get; private set; }
        internal int GlyphFlushes { get; private set; }
        internal string GlyphFlushChars { get; private set; } = "";

        /// <summary>
        /// Review of B269: the slices finish about 20 updates after boot (or a language change), and the game's own menus
        /// (Triangle, shops, save screens, name entry) are not held back by the Esc menu's warm-up. When one opens with
        /// glyphs still queued, warm all of them now, in one call before its first layout, as the warm-up did before
        /// B269, so no menu adds a glyph while it lays out.
        /// </summary>
        internal void FlushGlyphWarm()
        {
            if (!HasPendingGlyphWarm) return;
            var sb = new System.Text.StringBuilder(_warmGlyphQueue.Length - _warmGlyphCursor);
            for (int i = _warmGlyphCursor; i < _warmGlyphQueue.Length; i++)
            {
                char c = _warmGlyphQueue[i];
                if (!_warmFont.HasCharacter(c, searchFallbacks: false, tryAddCharacter: false)) sb.Append(c);
            }
            _warmGlyphQueue = "";
            _warmGlyphCursor = 0;
            if (sb.Length == 0) return;
            int before = _warmFont.characterTable.Count;
            string batch = sb.ToString();
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            _warmFont.TryAddCharacters(batch, out _);
            GlyphFlushChars += batch;
            GlyphFlushMs = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            GlyphFlushAdded = _warmFont.characterTable.Count - before;
            GlyphFlushes++;
            Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "ffx pc-menu: a menu opened with {0} glyphs still queued; warmed them at once ({1:F2} ms)", GlyphFlushAdded, GlyphFlushMs));
        }

        private void EnqueueWarmGlyphs(string chars)
        {
            if (string.IsNullOrEmpty(chars)) return;
            if (_warmGlyphCursor >= _warmGlyphQueue.Length)
            {
                _warmGlyphQueue = chars;
                _warmGlyphCursor = 0;
                return;
            }
            System.Text.StringBuilder sb = null;
            for (int i = 0; i < chars.Length; i++)
            {
                char c = chars[i];
                if (_warmGlyphQueue.IndexOf(c, _warmGlyphCursor) >= 0) continue;
                if (sb == null) sb = new System.Text.StringBuilder(_warmGlyphQueue, _warmGlyphQueue.Length + chars.Length);
                sb.Append(c);
            }
            if (sb != null) _warmGlyphQueue = sb.ToString();
        }

        private bool WarmGlyphSlice(bool isBoot)
        {
            if (!HasPendingGlyphWarm || HoldGlyphSlicesForTest) return false;
            int count = 0;
            while (_warmGlyphCursor < _warmGlyphQueue.Length && count < WarmGlyphSliceSize)
            {
                char c = _warmGlyphQueue[_warmGlyphCursor++];
                if (_warmFont.HasCharacter(c, searchFallbacks: false, tryAddCharacter: false)) continue;
                _warmGlyphBuf[count++] = c;
            }
            if (_warmGlyphCursor >= _warmGlyphQueue.Length)
            {
                _warmGlyphQueue = "";
                _warmGlyphCursor = 0;
            }
            if (count == 0) return false;
            string slice = new string(_warmGlyphBuf, 0, count);
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            _warmFont.TryAddCharacters(slice, out _);
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            if (isBoot)
            {
                WarmGlyphsMs += ms;
                if (ms > WarmGlyphsMaxStepMs) WarmGlyphsMaxStepMs = ms;
                WarmGlyphsSteps++;
                _warmGlyphStepMs.Add(ms);
            }
            else
            {
                WarmLanguageGlyphsMs += ms;
                if (ms > WarmLanguageGlyphsMaxStepMs) WarmLanguageGlyphsMaxStepMs = ms;
            }
            return true;
        }

        internal void WarmLanguageGlyphs(FontAsset font, string language)
        {
            string norm = NormalizeLanguage(language);
            if (font == null || string.IsNullOrEmpty(norm) || WarmedLanguage == norm) return;
            WarmedLanguage = norm;
            _warmFont = font;
            string extra = LanguageGlyphs(norm);
            if (_warm) { WarmLanguageGlyphsMs = 0; WarmLanguageGlyphsMaxStepMs = 0; }
            if (extra.Length == 0) return;
            EnqueueWarmGlyphs(extra);
        }

        /// <summary>
        /// Builds and lays out every page once before the menu can open: each page is shown at opacity 0 for a frame
        /// (display:none gets no layout or text), the menu's glyphs are added to the font atlas, and one hidden capture
        /// builds the blur's pipeline state. Spread over frames; <see cref="ReadOpenInput"/> waits for it.
        /// Call once the gameplay panel exists (Ui builds at scene load or deferred after the setup flow).
        /// </summary>
        internal void WarmUp(FontAsset font, string language = "")
        {
            if (_warm || _warmStep >= 0) return;
            _warmStep = 0;
            _warmFont = font;
            _warmGlyphQueue = "";
            _warmGlyphCursor = 0;
            WarmGlyphsMs = 0;
            WarmGlyphsMaxStepMs = 0;
            WarmGlyphsSteps = 0;
            _warmGlyphStepMs.Clear();
            WarmLanguageGlyphsMs = 0;
            WarmLanguageGlyphsMaxStepMs = 0;
            if (font != null)
            {
                string norm = NormalizeLanguage(language);
                string extra = LanguageGlyphs(norm);
                if (norm.Length > 0) WarmedLanguage = norm;
                _warmGlyphQueue = extra.Length > 0 ? WarmGlyphs + extra : WarmGlyphs;
            }
            _background.Prepare(UnityEngine.Screen.width, UnityEngine.Screen.height);
            // Nearly transparent, not 0: an opacity-0 tree is skipped by the renderer, so its meshes and shaders would
            // first be built on the first real open.
            _dim.style.opacity = 0.01f;
            _dim.pickingMode = PickingMode.Ignore;
            _box.pickingMode = PickingMode.Ignore; // invisible while warming: it must not take clicks
            _box.Add(_warmGlyphs);
            Shown(_dim, true); Shown(_box, true); Shown(_pause, true);
        }

        /// <summary>Advances one warm-up tick for EditMode tests; returns true while glyph or page warming ran.</summary>
        internal bool WarmTickForTest()
        {
            if (!_warm) { WarmTick(); return true; }
            return WarmGlyphSlice(isBoot: false);
        }

        /// <summary>One warm-up step a frame: Home, the other menu pages, each Settings category, and sliced Lato glyphs.</summary>
        private void WarmTick()
        {
            if (_warm || _warmStep < 0) return;
            // Warm one small slice of not-yet-present Lato glyphs per update alongside the existing warm-up steps
            // (starting after step 0 so UI Toolkit's first layout initializes the dynamic atlas first).
            if (_warmStep > 0 && HasPendingGlyphWarm) WarmGlyphSlice(isBoot: true);
            int pages = 1 + 4 + _options.PageCount;
            int step = _warmStep++;
            if (step == 0)
            {
                _box.EnableInClassList("pc-shell-compact", true);
                ShowPage(Page.Home);
                // lane B111: the rail's lines with their sample text: their glyphs and sizes are made here, not at the first open
                _info.Show(PlaceText.Sample, false);
            }
            else if (step <= 4) ShowPage((Page)(step + 1));
            else if (step < pages)
            {
                _box.EnableInClassList("pc-shell-compact", false);
                OptionsPanel.Move(_menu.Root, false); OptionsPanel.Move(_categories.Root, true);
                _info.OnPage(true);
                _options.ShowPageForWarmUp(step - 5);
                Ui.Text(_title, OptionsPanel.Categories[step - 5]);
            }
            else if (step == pages)
            {
                // The blur needs the world camera; past about 10 s without one, finish without it.
                if (Ui.Camera != null) _background.WarmUp();
                else if (_cameraWait++ < 600) { _warmStep--; return; }
            }
            else if (_restStep == 0)
            {
                if (HasPendingGlyphWarm || (!_background.Warm && step <= pages + 40)) return;
                // The open menu's resting frame: the still shown, the world camera off, Home presented as it opens.
                _options.Hide();
                Shown(_pause, false);
                PresentClosedHome();
                _background.WarmResting(true);
                DryRun();
                _restStep = 1;
            }
            else
            {
                if (HasPendingGlyphWarm) return;
                // Layout has now run for the compact Home shell restored in the previous step: place the rail block so
                // MapView.KeepStill warms the still at the compact Home rail size rather than the wider Settings rail.
                _info.Place();
                _background.WarmResting(false);
                Shown(_box, false); Shown(_dim, false);
                _warmGlyphs.RemoveFromHierarchy();
                _dim.style.opacity = 1; _layerOpacity = 1;
                _box.pickingMode = PickingMode.Position;
                _warm = true;
                Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "ffx pc-menu: warm after {0} frames (glyphs: {1} steps, total {2:F2} ms, max {3:F2} ms)",
                    _warmStep, WarmGlyphsSteps, WarmGlyphsMs, WarmGlyphsMaxStepMs));
            }
        }

        /// <summary>
        /// The open, navigate and close code run once at boot, invisibly (the layers are at opacity 0.01 here): Mono
        /// compiles a method on its first call, and the first Escape should not be that call. Touches no game state.
        /// </summary>
        private void DryRun()
        {
            if (GameHost.Instance is not { } host) return;
            float opacity = _dim.style.opacity.value;
            // The Escape route and the open branch's reads (keys, pads, the parameters query): no side effects.
            var route = PcMenuRouting.Route(host.View.Current, host.Captured);
            _ = PcMenuRouting.PadOpens(route) && PcMenuRouting.Claimed;
            _ = OpenKeys(Keyboard.current, GameInput.PressedPad(Gamepad.current), 0, false, false, false);
            if (host.Game is { } game) _ = game.IsPaused && PcMenuCore.ParametersEnabled(game);
            PcMenuJit.Prepare();
            Open(host, host.Game, false, false, null, true);
            HandleOpenInput(new MenuKeys { Down = true });
            HandleOpenInput(new MenuKeys { Up = true });
            TickOpen(host.View.Current, false);
            // UI Toolkit turns Escape and the arrows into navigation events for the panel; the menu stops them at _dim.
            // Their first dispatch would otherwise be the first Escape's.
            using (var cancel = NavigationCancelEvent.GetPooled()) { cancel.target = _dim; _dim.SendEvent(cancel); }
            using (var move = NavigationMoveEvent.GetPooled(NavigationMoveEvent.Direction.Down)) { move.target = _dim; _dim.SendEvent(move); }
            using (var submit = NavigationSubmitEvent.GetPooled()) { submit.target = _dim; _dim.SendEvent(submit); }
            Resume(true);
            _presentHome = false;
            _dim.style.opacity = opacity;
            Shown(_dim, true); Shown(_box, true); // the resting frame stays on screen (still invisible) until the next step
        }

        /// <summary>Lane B597, EditMode tests: the open and close of the boot warm-up's dry run.</summary>
        internal void DryOpenForTest(GameHost host)
        {
            Open(host, host.Game, false, false, null, true);
            Resume(true);
        }

        /// <summary>Leaves the hidden tree presenting Home as an Escape open shows it (keyboard help, cursor on Resume).</summary>
        private void PresentClosedHome()
        {
            _page = Page.Home; _cursor = 0; _note = ""; _pad = false; _playStation = false;
            Present(null);
        }

        private void ShowPage(Page page)
        {
            _page = page;
            var rows = _rows[(int)page] ?? HomeLabels;
            if (page == Page.Features) { rows[0] = SpeedRows[0]; rows[1] = PowerRows[0]; rows[2] = EncounterRows[1]; rows[3] = AutoRows[0]; }
            else if (page == Page.Parameters) for (int i = 0; i < Parameters.Length; i++) rows[i] = Parameters[i];
            else if (page == Page.Confirm) { rows[0] = "Yes"; rows[1] = "No"; }
            OptionsPanel.Move(_menu.Root, true); OptionsPanel.Move(_categories.Root, false);
            _menu.Present(rows, 0, (int)page, page == Page.Home ? _homeEnabled : null, _select);
            Ui.Text(_title, page.ToString());
            PresentShell(); // lane B453: each page's crumbs are laid out once while warming
        }

        // ---- Input ----

        /// <summary>One frame's presses, as the open menu reads them.</summary>
        internal struct MenuKeys
        {
            internal bool Escape, View, Settings, Back, Up, Down, Left, Right, Confirm, Toggle, AnyKey;
            /// <summary>Lane B290: Enter alone (Confirm also takes Space and C, which a text box types).</summary>
            internal bool Enter;
            internal int Pad;
            /// <summary>Review of lane B435: the mouse's back button this frame, read once with the rest.</summary>
            internal bool MouseBack;
        }

        /// <summary>The EditMode tests' stand-in for the frame's Esc (true when pressed; null in a player).</summary>
        internal static Func<Keyboard, bool>? EscapePressedForTest;

        // GameHost calls before forwarding physical input. A native freeze never gates drawing the UI.
        internal void ReadOpenInput(GameHost host, FfxGame game)
        {
            _host = host; _game = game;
            TickCutsceneSkip(host, game);
            if (BugReports.Active) return; // lane B111: the bug report's box owns the keys while it is up
            if (ModKeys.TextInputFocused) return; // lane B597: so does a mod window's text field (Esc leaves the field), and a mod's question
            if (!host.Focused) return;
            var k = Keyboard.current;
            var p = Gamepad.current;
            bool escape = EscapePressedForTest?.Invoke(k) ?? (k?.escapeKey.wasPressedThisFrame == true);
            bool view = p?.selectButton.wasPressedThisFrame == true;
            bool settings = (_open || host.GameStopped)
                ? !FfxuKeys.TextFieldFocused() && FfxuKeys.Pressed(k, FfxuAction.Settings)
                : FfxuKeys.PressedFree(host, k, FfxuAction.Settings);
            if (!_open)
            {
                if (Ui.Instance?.Cloister is { } cloister && cloister.ReadInput(host, game)) return;
                bool screenBlocked = host.Captured || FfxuKeys.TextFieldFocused();
                // the mouse's back button backs out of the game's own menus (the field menu, shops, save screens, the
                // sphere grid) as X does; outside them it does nothing (it never opens this menu)
                if (PcMenuRouting.MouseBack && PcMenuRouting.Route(host.View.Current, screenBlocked) == EscapeRoute.GameBack)
                {
                    if (Ui.Instance?.Field?.Grid?.HandleEscape() == true) return;
                    host.TapUpdates(PcMenuRouting.CancelScan, 2);
                    return;
                }
                if (escape && !FfxuKeys.IsKeyBlocked(k, Key.Escape) && _skip.Active) { CancelSkip(game, CutsceneSkip.StopReason.UserCancel); return; }
                if (escape && !FfxuKeys.IsKeyBlocked(k, Key.Escape) && Ui.Instance?.Field?.Grid?.HandleEscape() == true) return;
                if (k != null && !SelfEnding && !host.GameStopped) SpeedHotkeys(host, game, k);
                if (escape && FfxuKeys.IsKeyBlocked(k, Key.Escape)) escape = false;
                // lane B418: Confirm (C / Enter / pad South) on the card's highlighted Resume resumes, as clicking it does
                if (!screenBlocked && CardTakesConfirm && GameInput.ConfirmPressedThisFrame())
                {
                    GameInput.WithholdConfirmPress(); // the press is the card's: the game never sees it after the pause
                    ResumeFromCard();
                    return;
                }
                if (!(escape || view || settings)) return;
                if (!_warm)
                {
                    if (!host.GameStopped) return;
                    _warm = true;
                }
                if (settings && PcMenuRouting.Claimed) return; // the claiming screen still reads its keys
                var route = host.GameStopped
                    ? (settings ? EscapeRoute.OpenSettings : EscapeRoute.OpenMenu)
                    : (settings ? EscapeRoute.OpenSettings : PcMenuRouting.Route(host.View.Current, screenBlocked));
                if (escape && route == EscapeRoute.GameBack) { host.TapUpdates(PcMenuRouting.CancelScan, 2); return; }
                if (route is not (EscapeRoute.OpenMenu or EscapeRoute.OpenSettings)) return;
                if (!settings && !escape && !PcMenuRouting.PadOpens(route)) return;
                Open(host, game, route == EscapeRoute.OpenSettings, view && !escape && !settings, p);
                return;
            }
            if (_openedAt == Time.frameCount) return;
            if (_page == Page.Rename && RenameModalOpen?.Invoke() == true) return;
            if (_options.Editing)
            {
                _navRepeat.Reset();
                // lane B54: any key but Esc (which stops) goes to the row; the Controls page refuses one another
                // column holds and says which
                var pressed = Key.None;
                if (k != null && !escape)
                    foreach (var key in k.allKeys)
                        if (key.wasPressedThisFrame && ScanCode.Of(key.keyCode) != null) { pressed = key.keyCode; break; }
                _options.CaptureBinding(escape || view, pressed, GameInput.PressedPad(p));
                return;
            }
            int pad = GameInput.PressedPad(p);
            int padHeld = GameInput.HeldPadDirMask(p);
            int heldMask = ReadHeldDirMask(k, padHeld);
            int freshMask = ReadFreshDirMask(k, p, pad);
            int steppedMask = _navRepeat.StepMask(heldMask, freshMask, Time.realtimeSinceStartupAsDouble);
            if (view || pad != 0 || padHeld != 0) _playStation = p is UnityEngine.InputSystem.DualShock.DualShockGamepad;
            HandleOpenInput(OpenKeys(k, pad, steppedMask, escape, view, settings));
        }

        private static int ReadHeldDirMask(Keyboard k, int padHeldMask)
        {
            int mask = padHeldMask;
            if (k != null)
            {
                if (k.upArrowKey.isPressed) mask |= 1;
                if (k.downArrowKey.isPressed) mask |= 2;
                if (k.leftArrowKey.isPressed) mask |= 4;
                if (k.rightArrowKey.isPressed) mask |= 8;
            }
            return mask;
        }

        private static int ReadFreshDirMask(Keyboard k, Gamepad p, int pad)
        {
            int mask = GameInput.FreshPadDirMask(p) | (pad & 0x0f);
            if (k != null)
            {
                if (k.upArrowKey.wasPressedThisFrame) mask |= 1;
                if (k.downArrowKey.wasPressedThisFrame) mask |= 2;
                if (k.leftArrowKey.wasPressedThisFrame) mask |= 4;
                if (k.rightArrowKey.wasPressedThisFrame) mask |= 8;
            }
            return mask;
        }

        /// <summary>Lane B359: drives PauseView directional hold-repeat in EditMode tests without hardware input.</summary>
        internal void StepHeldDirectionForTest(int heldDir, double now)
        {
            int steppedMask = _navRepeat.StepMask(heldDir, 0, now);
            HandleOpenInput(new MenuKeys
            {
                Up = (steppedMask & 1) != 0,
                Down = (steppedMask & 2) != 0,
                Left = (steppedMask & 4) != 0,
                Right = (steppedMask & 8) != 0,
            });
        }

        /// <summary>Lane B359 review: polls PauseView's live Keyboard/Gamepad open-keys path in EditMode tests.</summary>
        internal void PollOpenKeysForTest(Keyboard k, Gamepad p, double now)
        {
            int pad = GameInput.PressedPad(p);
            int padHeld = GameInput.HeldPadDirMask(p);
            int heldMask = ReadHeldDirMask(k, padHeld);
            int freshMask = ReadFreshDirMask(k, p, pad);
            int steppedMask = _navRepeat.StepMask(heldMask, freshMask, now);
            HandleOpenInput(OpenKeys(k, pad, steppedMask, false, false, false));
        }

        private static MenuKeys OpenKeys(Keyboard k, int pad, int steppedMask, bool escape, bool view, bool settings)
        {
            // review of lane B435: the mouse's back button is read once a frame, with the rest (the Mods page's filter
            // branch read it a second time)
            bool mouseBack = PcMenuRouting.MouseBack;
            return new MenuKeys
            {
            Escape = escape, View = view, Settings = settings, Pad = pad, MouseBack = mouseBack,
            Back = escape || pad == 8192 || k?.xKey.wasPressedThisFrame == true || k?.backspaceKey.wasPressedThisFrame == true
                || mouseBack,
            Up = (steppedMask & 1) != 0,
            Down = (steppedMask & 2) != 0,
            Left = (steppedMask & 4) != 0,
            Right = (steppedMask & 8) != 0,
            Confirm = pad == 4096 || k?.enterKey.wasPressedThisFrame == true || k?.spaceKey.wasPressedThisFrame == true || k?.cKey.wasPressedThisFrame == true,
            Toggle = pad == 32768 || k?.tabKey.wasPressedThisFrame == true,
            AnyKey = k?.anyKey.wasPressedThisFrame == true,
            Enter = k?.enterKey.wasPressedThisFrame == true || k?.numpadEnterKey.wasPressedThisFrame == true,
            };
        }

        /// <summary>
        /// [ / ] and Ctrl+Shift+Down / Up step the game speed through <see cref="UserSettings.Speeds"/>;
        /// Ctrl+Shift+Right skips a movie or fast-forwards an in-engine cutscene. Not while the
        /// PC menu is open (its Game page has the row), while another FFXU screen holds the input (the developer panel
        /// and its text fields, the setup flow), on the game's name entry, or in self-ending runs. A step ends a
        /// running skip first (Esc or the chord does too); the three places that change the speed under a running
        /// skip (the operations menu's Speed row, a mod's request, the developer panel) tell it by
        /// <see cref="NoteHandPickedSpeed"/>, so that speed stays.
        /// </summary>
        private void SpeedHotkeys(GameHost host, FfxGame game, Keyboard k)
        {
            if (!FfxuKeys.HotkeysFree(host) || game == null || PcMenuRouting.Claimed) return;
            bool chord = GameInput.SpeedChord(k);
            if (chord && k.rightArrowKey.wasPressedThisFrame && !FfxuKeys.IsKeyBlocked(k, Key.RightArrow)) { TriggerCutsceneSkip(host, game); return; }
            int step = FfxuKeys.PressedFree(host, k, FfxuAction.SpeedDown) || chord && k.downArrowKey.wasPressedThisFrame && !FfxuKeys.IsKeyBlocked(k, Key.DownArrow) ? -1
                : FfxuKeys.PressedFree(host, k, FfxuAction.SpeedUp) || chord && k.upArrowKey.wasPressedThisFrame && !FfxuKeys.IsKeyBlocked(k, Key.UpArrow) ? 1 : 0;
            if (step == 0) return;
            if (_skip.Active) CancelSkip(game, CutsceneSkip.StopReason.UserCancel);
            StepSpeed(game, step);
        }

        private CutsceneSkip.TriggerResult TriggerCutsceneSkip(GameHost host, FfxGame game, bool tutorialOnly = false, bool fromButton = false)
        {
            _host = host; _game = game;
            if (game == null) return CutsceneSkip.TriggerResult.Ignored;
            bool movieActive = Media.MovieView.Instance?.IsActive == true;
            bool uiBlocked = _open || host.Captured || PcMenuRouting.Claimed || game.SaveScreen != 0
                || Ui.Instance?.Cloister?.SkipActive == true;
            // lane B443: the skip gives back the player's speed, not a menu's or a mini-game's ×1 hold
            var result = _skip.OnChord(host.View.Current, movieActive, _skipMovie, uiBlocked, PlayerSpeed(game), _setSpeed, _clearTap,
                tutorialOnly: tutorialOnly, fromButton: fromButton, frame: Time.frameCount,
                minigame: SkipCutsceneButton.MinigameReason(game));
            // lane B344: the native pacer starts (or stops) with the skip itself, not a frame later through Ui's push,
            // so a cancel and a restart in one frame still start a new count
            if (result == CutsceneSkip.TriggerResult.Cancelled) game.SetCutsceneSkipActive(false);
            if (result == CutsceneSkip.TriggerResult.Started)
            {
                game.SetCutsceneSkipUiHold(false);
                game.SetCutsceneSkipActive(true);
            }
            if (result == CutsceneSkip.TriggerResult.Started)
            {
                _speedNoticeUntil = 0;
                Shown(_speedNotice, false);
                Shown(_skipNotice, true);
            }
            else if (result == CutsceneSkip.TriggerResult.Cancelled)
            {
                Shown(_skipNotice, false);
            }
            SyncSkipInput();
            return result;
        }

        /// <summary>
        /// Lane B322: FFXU's own taps (the skip's Confirm) reach the game while the window is unfocused. The host's
        /// auto-input hold is taken when a skip runs and given back the moment it ends, however it ends (a stop, the
        /// chord again, Esc, the PC menu, the game stopping, this view's end), so the game is never left told its
        /// window is active with nobody sending input. When the host itself fails nothing ticks any more, so the host
        /// drops every hold itself (<see cref="GameHost.DropAutoInput"/>).
        /// Lane B332 review: asked through <see cref="AutoInputHold"/>, as every other run is, not by an edge of its
        /// own: the host also drops every hold when the UI's tick fails twice running and lets FFXU's own input come
        /// back later, and a skip that goes on through that takes its hold again on its next tick. An edge of its own
        /// believed the hold was still taken, and the skip's Confirm taps stopped for good in an unfocused window.
        /// </summary>
        private void SyncSkipInput() => _skipInput.Sync(_host, _skip.Active && _host != null);
        /// <summary>Lane B332: the skip's auto-input hold, named for the host's log lines ("held by the cutscene skip").</summary>
        private readonly AutoInputHold _skipInput = new("the cutscene skip");

        /// <summary>
        /// Lane B196: "Skip tutorial" (its button, End, L3, or the auto-skip setting). Starts the cutscene skip's tutorial
        /// path while the game's tutorial controller (slot 0x16) runs; never cancels a running skip (the chord does).
        /// </summary>
        internal CutsceneSkip.TriggerResult SkipTutorial(GameHost host, FfxGame game)
        {
            if (_skip.Active || host == null || game == null) return CutsceneSkip.TriggerResult.Ignored;
            var s = host.View.Current;
            if (s == null || !(CutsceneSkip.TutorialActive(s) || CutsceneSkip.TutorialGridOpen(s))) return CutsceneSkip.TriggerResult.Ignored;
            return TriggerCutsceneSkip(host, game, tutorialOnly: true);
        }

        /// <summary>
        /// Lane B344: the "Skip cutscene" button's start: exactly the chord's (<see cref="TriggerCutsceneSkip"/>), but it
        /// never cancels a running skip (the button hides while one runs).
        /// </summary>
        internal CutsceneSkip.TriggerResult StartCutsceneSkipFromButton(GameHost host, FfxGame game)
        {
            if (_skip.Active || host == null || game == null) return CutsceneSkip.TriggerResult.Ignored;
            return TriggerCutsceneSkip(host, game, fromButton: true);
        }

        internal bool CancelSkip(FfxGame game, CutsceneSkip.StopReason reason)
        {
            if (game != null) _game = game;
            double? currentSpeed = game != null ? game.Speed : (double?)null;
            bool cancelled = _skip.Cancel(_setSpeed, reason, _clearTap, currentSpeed);
            if (cancelled) Shown(_skipNotice, false);
            // lane B344: the pacer stops now (also with the game stopped: the flag outlives a game otherwise)
            if (cancelled && game != null) game.SetCutsceneSkipActive(false);
            SyncSkipInput();
            return cancelled;
        }
        /// <summary>One step from the player's speed (<see cref="PlayerSpeed"/>): applied, saved like the Game page's
        /// row, and shown; a mini-game's or a menu's hold then leaves it (<see cref="NoteHandPickedSpeed"/>).</summary>
        private void StepSpeed(FfxGame game, int step)
        {
            int index = UserSettings.StepSpeed(PlayerSpeed(game), step);
            double speed = UserSettings.Speeds[index];
            game.SetSpeed(speed);
            _options.SetSpeed(speed);
            NoteHandPickedSpeed();
            Ui.Text(_speedNotice, UserSettings.SpeedNotices[index]);
            Shown(_speedNotice, true);
            _speedNoticeUntil = Time.realtimeSinceStartupAsDouble + SpeedNoticeSeconds;
        }
        /// <summary>Lane B163: the game's speed drops to ×1 while a timed mini-game runs and comes back afterwards
        /// (<see cref="MinigameSpeed"/>). A cutscene skip owns the speed while it runs; the saved setting is never written.</summary>
        /// <para>Lane B418: the game's menus where speed is useless (<see cref="MinigameSpeed.MenuReasonOf"/>) take the
        /// same hold, quietly; a mini-game's own reason wins when both apply.</para>
        private void TickMinigame(FfxGame game, Snapshot s, double now)
        {
            if (game == null || !game.IsRunning) { _minigame.Reset(); return; }
            // lane B443: nor while the cloister skip holds its ×8. Either skip took the player's speed from this hold
            // (PlayerSpeed) and gives it back itself, so the hold is over: kept, it would give back a stale speed later
            // or count the skip's speed as the player's.
            if (_skip.Active || Ui.Instance?.Cloister?.SpeedHeld == true) { _minigame.Reset(); return; }
            uint state = game.MinigameState();
            int reason = MinigameSpeed.Effective((int)(state & 0xff), MinigameSpeed.LightningAtOne);
            if (reason == 0 && s != null) reason = MinigameSpeed.MenuReasonOf(s.Menus.MainMask, s.World.Battle);
            int was = _minigame.Reason;
            var action = _minigame.Tick(reason, game.Speed, now, out double target);
            if (action == MinigameSpeed.Action.None) return;
            game.SetSpeed(target);
            Debug.Log(action == MinigameSpeed.Action.Drop
                ? $"ffx minigame: x1 for {MinigameSpeed.ReasonName(reason)} (state 0x{state:x8}), player speed x{_minigame.Saved:0.##} kept"
                : $"ffx minigame: {MinigameSpeed.ReasonName(was)} over, speed back to x{target:0.##}");
            if (!MinigameSpeed.Announced(action == MinigameSpeed.Action.Drop ? reason : was)) return;
            if (action == MinigameSpeed.Action.Drop) Ui.Text(_speedNotice, MinigameNotice);
            else Ui.Text(_speedNotice, UserSettings.SpeedNotices[UserSettings.SpeedIndex(target)]);
            Shown(_speedNotice, true);
            _speedNoticeUntil = now + SpeedNoticeSeconds * (action == MinigameSpeed.Action.Drop ? 2 : 1);
        }

        /// <summary>The open menu's response to one frame's presses (no device or game access: testable).</summary>
        internal void HandleOpenInput(in MenuKeys i)
        {
            bool wasPad = _pad;
            if (i.View || i.Pad != 0) _pad = true;
            else if (i.Escape || i.Settings || i.AnyKey) _pad = false;
            _dirty |= _pad != wasPad;
            // lane B453: the pad's Start (Xbox Menu, PlayStation Options) closes the menu from any page, as View does
            bool close = i.View || i.Pad == StartPad;
            if (_page == Page.Saves) // lane B14: View closes the menu, but never while a save or load is on its way
            { if (close) { if (SavesBusy?.Invoke() != true) Resume(); } else if (!i.Settings) SavesInput?.Invoke(i); return; }
            if (_page == Page.Rename)
            { if (close) Resume(); else if (!i.Settings) RenameInput?.Invoke(i); return; }
            if (_page == Page.Quit && (i.Back || i.Settings)) LeftQuit?.Invoke(); // lane B14 (closing: Resume says it)
            if (close || i.Settings && _page == Page.Options) { Resume(); return; }
            if (_page == Page.Mods) { ModsInput(i); return; } // lane B290
            // lane B505: a slider value field owns the keys while it is open (Enter or pad South applies, Esc or pad B
            // cancels; Backspace, Space and C are typed and must not go back or apply); the close and Settings keys
            // above still work.
            if (_page == Page.Options && _options.EntryEditing)
            {
                if (i.Enter || i.Pad == 4096) _options.CommitEntry();
                else if (i.Escape || i.Pad == 8192) _options.CancelEntry();
                return;
            }
            if (i.Settings) { ShowOptions(); return; }
            if (i.Back) { Back(); return; }
            if (_page == Page.Options)
            {
                // Up and down on the category rail change the page: the rail's mark and the title follow it (they
                // stayed on the old category, the owner, 2026-12-04).
                int category = _options.Category;
                _options.Navigate(i.Up, i.Down, i.Left, i.Right, i.Confirm, i.Toggle || i.Pad == 16384);
                if (_options.Category != category) _dirty = true;
                return;
            }
            if (i.Up || i.Down)
            {
                int n = _rows[(int)_page].Length;
                for (int step = 0; step < n; step++)
                {
                    _cursor = (_cursor + (i.Up ? n - 1 : 1)) % n;
                    if (RowEnabled(_cursor)) break;
                }
                _dirty = true;
            }
            if (i.Confirm) Select(_cursor, true);
        }

        /// <summary>Opens on Settings: the title's Settings choice.</summary>
        internal void OpenSettings()
        {
            if (GameHost.Instance is { Started: true, Game: { } game } host) Open(host, game, true);
        }

        /// <summary>The menu open on Home with no host or game, for the allocation tests.</summary>
        internal void OpenForTest()
        {
            _warm = true; _open = true; _page = Page.Home; _cursor = 0; _dirty = true;
            Shown(_dim, true); Shown(_box, true);
        }

        /// <summary>Lane B505: the open menu on its Options page (no game needed), for the slider-entry key tests.</summary>
        internal void OptionsPageForTest() => _page = Page.Options;

        /// <summary>Opens the menu (on Home, or on Settings for F10 and the title's Settings choice).</summary>
        internal void Open(GameHost host, FfxGame game, bool settings, bool pad = false, Gamepad device = null) =>
            Open(host, game, settings, pad, device, false);

        // dry: the warm-up's run of the real open and close code (so its first call is not the player's first Escape):
        // no pause, no input capture, no audio, no backdrop, and the focus stays where it is.
        private void Open(GameHost host, FfxGame game, bool settings, bool pad, Gamepad device, bool dry)
        {
            if (_open || !_warm && !dry) return;
            if (!dry) FlushGlyphWarm(); // review of B269: a language change's slices may not have finished yet
            long began = Measurements != null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            _host = host; _game = game; _open = true; _dirty = true; _direct = settings; _pad = pad;
            _playStation = device is UnityEngine.InputSystem.DualShock.DualShockGamepad;
            _openedAt = Time.frameCount; _cursor = 0; _note = ""; AppliedGil = 0; _navRepeat.Reset();
            if (!dry)
            {
                if (_skip.Active) CancelSkip(game, CutsceneSkip.StopReason.Ui);
                host.CapturePcMenu(true);
                // Shared per-bus sound hold (lanes B81, B356): pauses voice, effects and movie (or everything when
                // "Music in the Esc menu" is set to Pauses) without releasing another holder (e.g. Pause while minimized).
                AudioPause.Hold(_audioOwner, EscMenuAudioMask());
                _audioHeld = true;
                PcMenuCore.Pause(host, true);
                _background.Start();
            }
            if (settings) { _page = Page.Options; _options.Show(game, _resume); }
            else _page = Page.Home;
            if (!dry) { SetLayerOpacity(1); _pauseGlass?.Off(); } // lane B418: the pause card's fade is not the menu's
            _dim.pickingMode = PickingMode.Position;
            Shown(_dim, true); Shown(_box, true); Shown(_pause, false);
            // (lane B597: not in the warm-up: a mod's text field may have the keys by then)
            if (!dry && _dim.focusController?.focusedElement is Focusable focused) focused.Blur();
            _info.Show(ReadInfo?.Invoke() ?? PlaceText.Sample, _page == Page.Options); // lane B111
            if (Measurements != null) _openTicks = System.Diagnostics.Stopwatch.GetTimestamp() - began;
        }
        private long _openTicks, _firstTickTicks;
        /// <summary>The last open's own call and its first open tick, in ms (the bench logs them after the open frames).</summary>
        internal double OpenCallMs => _openTicks * 1000d / System.Diagnostics.Stopwatch.Frequency;
        internal double FirstTickMs => _firstTickTicks * 1000d / System.Diagnostics.Stopwatch.Frequency;
        /// <summary>Lane B111: the rail's room map still's own time at this open (frame +1's share of it), in ms.</summary>
        internal double InfoDrawMs => _info.DrawMs;
        /// <summary>Lane B140: the box's hold in that time (not the still's work).</summary>
        internal double InfoDrawHoldMs => _info.DrawHoldMs;
        internal string InfoTextForTest => _info.Text;
        internal bool InfoMapShown => _info.MapShown;
        internal UnityEngine.Texture? InfoMap => _info.Map;
        /// <summary>Lane B471: for the checks, the texture the rail's picture shows now (null: none, or one that is gone).</summary>
        internal UnityEngine.Texture? InfoPicture => _info.Picture;
        /// <summary>Lane B471: for the checks, the rail's picture was given a still and that is gone now.</summary>
        internal bool InfoPictureLost => _info.PictureLost;
        /// <summary>Lane B471: for the checks, the rail's map box where the panel has it (panel units).</summary>
        internal Rect InfoMapWorldBounds => _info.MapWorldBounds;
        /// <summary>For the checks: the page shown, by name (Home, Options, Saves, ...).</summary>
        internal string PageForTest => _page.ToString();

        private void TickCutsceneSkip(GameHost host, FfxGame game)
        {
            if (!_skip.Active) return;
            if (game == null || !game.IsRunning)
            {
                CancelSkip(game, CutsceneSkip.StopReason.GameStopped);
                return;
            }
            var s = host.View.Current;
            bool movieActive = Media.MovieView.Instance?.IsActive == true;
            bool uiBlocked = _open || host.Captured || PcMenuRouting.Claimed || game.SaveScreen != 0
                || Ui.Instance?.Cloister?.SkipActive == true;
            uint hiddenMessages = s != null && PickupToasts.Active ? game.PickupHidden(s.Update) : 0u;
            game.SetCutsceneSkipUiHold(movieActive || uiBlocked); // lane B344 review: no press under FFXU's screens
            // lane B344: the native pacer's presses for this skip and its choice check on the game's own update
            long nativePresses = game.CutsceneSkipPresses();
            bool nativeChoice = nativePresses >= 0 && game.CutsceneSkipChoiceSeen();
            _skip.Tick(s, movieActive, uiBlocked, hiddenMessages, _setSpeed, _tapConfirm, _clearTap, _skipMovie, game.Speed,
                nativePresses: nativePresses, nativeChoice: nativeChoice, minigame: SkipCutsceneButton.MinigameReason(game));
            if (!_skip.Active) game.SetCutsceneSkipActive(false);
            // the skip may have ended in that tick (control, a choice, a menu): its input hold goes with it
            SyncSkipInput();
            Shown(_skipNotice, _skip.Active && !_open);
        }

        internal void Tick(GameHost host, FfxGame game, Snapshot s, UiText text)
        {
            _host = host; _game = game; _text = text;
            double now = Time.realtimeSinceStartupAsDouble;
            if (_skip.Active && (game == null || !game.IsRunning))
                CancelSkip(game, CutsceneSkip.StopReason.GameStopped);
            bool showSkip = _skip.Active && !_open;
            Shown(_skipNotice, showSkip);
            if (showSkip && _speedNoticeUntil > 0) { _speedNoticeUntil = 0; Shown(_speedNotice, false); }
            if (s != null && s.Menus.EscMenu && !_warnedIggy)
            {
                _warnedIggy = true;
                Debug.LogWarning("ffx: the game's PC menu opened unexpectedly; closing it");
                PcMenuCore.CloseUnexpected(game);
            }
            else if (s == null || !s.Menus.EscMenu) _warnedIggy = false;
            _options.Tick(_open, now);
            TickMinigame(game, s, now);
            if (_speedNoticeUntil > 0 && (now >= _speedNoticeUntil || _open)) { _speedNoticeUntil = 0; Shown(_speedNotice, false); }
            if (!_warm) { WarmTick(); _background.Tick(false, false); return; }
            if (HasPendingGlyphWarm) WarmGlyphSlice(isBoot: false);
            if (!_open)
            {
                if (_audioHeld) ReleaseAudio(); // a close that never reached Resume's release
                if (_presentHome && Time.frameCount > _closedAt) { _presentHome = false; PresentClosedHome(); }
                _info.SyncClosedLayout(ReadClosedInfo); // lane B129: keep rail & still frame laid out on window/UI-scale changes while shut
                bool worldPaused = s != null && s.World.Paused;
                bool escMenu = s != null && s.Menus.EscMenu;
                TickPauseCard(game, s, worldPaused, escMenu, now);
                return;
            }
            long tickBegan = Measurements != null && Time.frameCount == _openedAt ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            if (_pending != 0)
            {
                // The native job runs at the next permitted update: wait for its answer, however long it takes.
                long result = game != null && game.IsRunning ? PcMenuCore.Result(game, _pending) : -1;
                if (result != 0)
                {
                    _pending = 0;
                    if (_param == 2 && result > 0) AppliedGil = result - 1;
                    _note = result > 0 ? Applied : Failed; _dirty = true;
                }
            }
            if (_info.Waiting) _info.Refresh(ReadInfo?.Invoke() ?? PlaceText.Sample); // lane B111: the place's name, once read
            if (_page != Page.Options && _page != Page.Saves && _page != Page.Rename)
                _info.Tick(Time.frameCount > _openedAt); // lane B111: the room's map, once the frame it goes into has its size
            TickOpen(s, game != null && game.IsRunning && game.IsPaused && PcMenuCore.ParametersEnabled(game));
            if (tickBegan != 0) _firstTickTicks = System.Diagnostics.Stopwatch.GetTimestamp() - tickBegan;
        }

        /// <summary>Lane B280: the Esc menu's box at 100% (shares of its safe area): Settings 84% × 76%
        /// (<c>.pc-shell</c>), the other pages 70% × 60% (<c>.pc-shell-compact</c>).</summary>
        internal static readonly Rect ShellAt100 = new Rect(0.08f, 0.12f, 0.84f, 0.76f),
            CompactAt100 = new Rect(0.15f, 0.20f, 0.70f, 0.60f);
        /// <summary>Lane B280: the most of its safe area the box takes above 100% (B273's large box, 2%/3%
        /// insets).</summary>
        internal static readonly Vector2 ShellMax = new Vector2(0.96f, 0.94f);
        internal Rect ShellForTest => Shell(_box.ClassListContains("pc-shell-compact"), ScaledBox.Grow());
        internal VisualElement BoxForTest => _box;
        /// <summary>Lane B400: the shell's × close button, for the completionist self-test's no-cover check (a mod
        /// window must never sit over it).</summary>
        internal VisualElement ShellCloseForTest => _shell?.CloseButton;

        /// <summary>Lane B280: the box for a page at <paramref name="grow"/> (<see cref="ScaledBox"/>): below 100% it
        /// keeps its size at 100% in panel units, so the menu shrinks as one; above, it grows with its rows up to
        /// <see cref="ShellMax"/>. Replaces B273's fixed switch to a near-full box above panel scale 0.85, which did
        /// not know the window's shape.</summary>
        internal static Rect Shell(bool compact, float grow) =>
            ScaledBox.Place(compact ? CompactAt100 : ShellAt100, grow, ShellMax);

        /// <summary>Lane B273, lane B280: the box follows the Interface scale (checked each open frame: the slider
        /// changes the scale while it is open; a still box costs a compare and no style change).</summary>
        internal void FitShell() => ScaledBox.SetInsets(_box, ShellForTest);

        /// <summary>The open menu's frame: the backdrop, and the page redrawn only when something changed.</summary>
        internal void TickOpen(Snapshot s, bool parametersAvailable)
        {
            bool live = _page == Page.Options && _options.Preview;
            FitShell();
            if (_wasLive && !live) _background.Recapture();
            _wasLive = live;
            _background.Tick(true, live);
            int parameters = (int)HomeRow.Parameters;
            if (_homeEnabled[parameters] != parametersAvailable) { _homeEnabled[parameters] = parametersAvailable; _dirty = true; }
            int features = (int)HomeRow.Features;
            bool running = _game == null || _game.IsRunning;
            if (_homeEnabled[features] != running) { _homeEnabled[features] = running; _dirty = true; }
            int rename = (int)HomeRow.Rename;
            bool renameAvailable = running && s != null && s.Save.Valid && s.World.Story != 0 && s.World.Map != PcMenuRouting.TitleMap;
            if (_homeEnabled[rename] != renameAvailable) { _homeEnabled[rename] = renameAvailable; _dirty = true; }
            int mods = (int)HomeRow.Mods; // lane B290
            bool modsAvailable = ModActions.Count > 0 || ModLogBook.Count > 0; // lane B396: or the mods' log has lines
            if (_homeEnabled[mods] != modsAvailable) { _homeEnabled[mods] = modsAvailable; _dirty = true; }
            if (_page == Page.Mods) { _mods.Tick(); if (_title.text != _mods.Title) _dirty = true; }
            FitGoto(); // lane B453: the layout of the frame before decides
            if (_page == Page.Quit)
            {
                // lane B14: "Quick save and quit" only where a quick save can be made
                var quit = SharedBattleRuns?.Invoke() == true ? QuitRowsShared : CanQuickSave != null && CanQuickSave() ? QuitRowsWithSave : QuitRows;
                if (_rows[(int)Page.Quit] != quit)
                {
                    _rows[(int)Page.Quit] = quit; _dirty = true;
                    if (_cursor >= quit.Length) _cursor = 0; // never left on "Quit to desktop" by a row that went away
                }
                SyncTitleRow(TitleRefusal?.Invoke() ?? "");
            }
            if (!_dirty) return;
            Present(s);
        }

        /// <summary>
        /// Writes the current page into the tree. Every write compares first (text, display, classes), so presenting
        /// the page the tree already shows changes nothing: the closed menu is left presenting Home, and opening on
        /// Home then only moves its layers on screen.
        /// </summary>
        private void Present(Snapshot s)
        {
            _dirty = false;
            if (_page == Page.Saves || _page == Page.Rename) return; // Ui draws it
            bool options = _page == Page.Options;
            _box.EnableInClassList("pc-shell-compact", !options && _page != Page.Mods); // lane B290: the Mods page gets the big box
            FitShell(); // lane B280: the page's box at this Interface scale, the same frame
            OptionsPanel.Move(_menu.Root, !options && _page != Page.Mods);
            OptionsPanel.Move(_categories.Root, options);
            _info.OnPage(options); // lane B111: the rail's map and place stand aside for the categories
            // lane B453: the key badges for the page and the device; the breadcrumb, Back, and the rail's "Go to"
            var hints = _page == Page.Home ? _homeHints : _page == Page.Mods ? _modsHints : _pageHints;
            _keys.Show(hints[_pad ? _playStation ? 2 : 1 : 0]);
            PresentShell();
            string note = _note.Length == 0 && _page == Page.Quit ? _titleRefusal : _note; // lane B418: why the row is grey
            Ui.Text(_noteLabel, note); Ui.Show(_noteLabel, note.Length != 0);
            if (options)
            {
                Ui.Text(_title, OptionsPanel.Categories[_options.Category]);
                _categories.Present(OptionsPanel.Categories, _options.Category, local: _category);
                return;
            }
            if (_page == Page.Mods) // lane B290: the view draws its own rows
            {
                Ui.Text(_title, _mods.Title);
                return;
            }
            var rows = _rows[(int)_page];
            string title = "Paused";
            switch (_page)
            {
                case Page.Features when s != null:
                    title = "Special features";
                    var b = s.Boosters;
                    rows[0] = SpeedRows[Mathf.Clamp(b.SpeedLevel, 0, 2)];
                    rows[1] = PowerRows[b.Powerup ? 1 : 0];
                    rows[2] = EncounterRows[b.Encounters == 0 ? 0 : b.Encounters == 2 ? 2 : 1];
                    rows[3] = AutoRows[b.AutoBattle ? 1 : 0];
                    break;
                case Page.Parameters:
                    title = "Change parameters";
                    for (int i = 0; i < Parameters.Length; i++) rows[i] = _text.Loc(ParamIds[i], Parameters[i]);
                    break;
                case Page.Confirm:
                    title = _text.Loc(0x2c9, "This can't be undone. Continue?");
                    rows[0] = _text.Loc(0x2ca, "Yes"); rows[1] = _text.Loc(0x2cb, "No"); break;
                case Page.Quit: title = "Unsaved progress will be lost."; break;
            }
            Ui.Text(_title, title);
            _menu.Present(rows, _cursor, (int)_page, _page == Page.Home ? _homeEnabled : _page == Page.Quit ? _quitEnabled : null, _select);
        }

        private void SetCategory(int row, bool confirm) { if (confirm) { _options.SetCategory(row); _dirty = true; } }
        private void ShowOptions() { _options.Show(_game, _resume); _page = Page.Options; _note = ""; _dirty = true; }
        private void Back()
        {
            _dirty = true;
            if (_pending == 0) _note = "";
            switch (_page)
            {
                case Page.Home: Resume(); break;
                case Page.Options:
                    if (_options.Back()) return;
                    _options.Hide();
                    if (_direct) { Resume(); break; }
                    _page = Page.Home; _cursor = (int)HomeRow.Settings; break;
                case Page.Confirm: _page = Page.Parameters; _cursor = _param; break;
                case Page.Saves: CloseSaves(); break;
                case Page.Rename: CloseRename(); break;
                case Page.Mods: LeaveMods(); break;
                default: _page = Page.Home; _cursor = 0; break;
            }
        }
        private void Select(int row, bool confirm)
        {
            _cursor = row; _dirty = true;
            if (!confirm || !_open || _pending != 0) return;
            _note = "";
            switch (_page)
            {
                case Page.Home:
                    switch ((HomeRow)row)
                    {
                        case HomeRow.Resume: Resume(); break;
                        case HomeRow.Saves:
                            if (SavesPage == null || !SavesPage(true)) break;
                            _page = Page.Saves; Shown(_box, false); break;
                        case HomeRow.Settings: ShowOptions(); break;
                        case HomeRow.Features: if (_homeEnabled[row]) { _page = Page.Features; _cursor = 0; } break;
                        case HomeRow.Parameters: if (_homeEnabled[row]) { _page = Page.Parameters; _cursor = 0; } break;
                        case HomeRow.Rename:
                            if (!_homeEnabled[row] || RenamePage == null || !RenamePage(true)) break;
                            _page = Page.Rename; Shown(_box, false); break;
                        case HomeRow.Mods: if (_homeEnabled[row]) OpenMods(false); break;
                        case HomeRow.Quit: _page = Page.Quit; _cursor = 0; break;
                    }
                    break;
                case Page.Features: Resume(); _host.TapUpdates(0x3b + row); break;
                case Page.Parameters: _param = row; _page = Page.Confirm; _cursor = 1; break;
                case Page.Confirm:
                    _page = Page.Parameters; _cursor = _param;
                    if (row == 0)
                    {
                        _pending = PcMenuCore.Request(_game, _param);
                        _note = _pending == 0 ? NotNow : Applying;
                    }
                    break;
                case Page.Quit:
                    // "Keep playing" is the highlighted row. Confirm resumes, as View does, instead of stepping back to Home (UI-3).
                    if (row == QuitKeepRow) Resume();
                    else if (row == QuitDesktopRow) FFXU.Runtime.Media.MovieView.Quit(); // over a movie its decoder is stopped first (lane B226)
                    else if (row == QuitTitleRow)
                    {
                        // lane B418: the same confirm rules as Quit to desktop (this page is the confirmation)
                        if (!_quitEnabled[row]) break; // greyed: Present already shows why
                        if (QuitToTitle == null || !QuitToTitle()) { _note = NotNow; break; }
                        Debug.Log("ffx pc-menu: quit to the start screen");
                        Resume(); // the game runs again: a battle is left, a scene waited out, under the load's cover
                    }
                    else if (row == QuitAfterSaveRow && ReferenceEquals(_rows[(int)Page.Quit], QuitRowsShared))
                    {
                        if (LeaveSharedBattle?.Invoke() == true) Resume();
                        else _note = NotNow; // it is over already
                    }
                    else if (row == QuitAfterSaveRow)
                    {
                        if (QuickSaveAndQuit == null || !QuickSaveAndQuit()) _note = NotNow;
                        else _note = "Saving…";
                    }
                    else { LeftQuit?.Invoke(); Back(); }
                    break;
            }
        }
        // ---- lane B453 (esc-menu-shell): the shell's breadcrumb, Back / Close, key badges and "Go to" ----

        /// <summary>The pad's Start button in <see cref="GameInput.PressedPad"/>'s bits.</summary>
        internal const int StartPad = 16;

        /// <summary>The key badges' sets, one per device (keyboard, Xbox-style pad, PlayStation pad), each built once.</summary>
        private void BuildHints()
        {
            Action close = Resume, back = ShellBack, confirm = ShellConfirm, filter = ShellFilter;
            for (int d = 0; d < 3; d++)
            {
                bool pad = d > 0, ps = d == 2;
                string backKey = pad ? KeyBadgeRow.PadEast(ps) : KeyBadgeRow.Esc;
                string okKey = pad ? KeyBadgeRow.PadSouth(ps) : KeyBadgeRow.Enter;
                string select = pad ? KeyBadgeRow.DPad : KeyBadgeRow.UpDown;
                var closeHint = new KeyHint(KeyBadgeRow.PadStart(ps), "Close", close);
                _homeHints[d] = new[]
                {
                    new KeyHint(backKey, "Close", close), new KeyHint(select, "Select"), new KeyHint(okKey, "Confirm", confirm),
                };
                _pageHints[d] = pad
                    ? new[] { new KeyHint(backKey, "Back", back), new KeyHint(select, "Select or change"),
                        new KeyHint(okKey, "Confirm", confirm), closeHint }
                    : new[] { new KeyHint(backKey, "Back", back), new KeyHint(select, "Select"),
                        new KeyHint(KeyBadgeRow.LeftRight, "Change"), new KeyHint(okKey, "Confirm", confirm) };
                _modsHints[d] = pad
                    ? new[] { new KeyHint(backKey, "Back", back), new KeyHint(select, "Select"), new KeyHint(okKey, "Run", confirm),
                        new KeyHint(KeyBadgeRow.PadNorth(ps), "Filter", filter), closeHint }
                    : new[] { new KeyHint(backKey, "Back", back), new KeyHint(select, "Select"),
                        new KeyHint(KeyBadgeRow.LeftRight, "Button / Fold"), new KeyHint(okKey, "Run", confirm),
                        new KeyHint(KeyBadgeRow.Tab, "Filter", filter) };
            }
        }

        /// <summary>The shell's Back (the top right ←, the Back badge): what Esc does on the page.</summary>
        private void ShellBack()
        {
            if (!_open) return;
            _dirty = true;
            // a Controls key capture: Back stops it, as Esc does, and the page stays
            if (_page == Page.Options && _options.CaptureBinding(true, Key.None, 0)) return;
            if (_page == Page.Mods) { if (!_mods.Back()) Back(); return; }
            if (_page == Page.Quit) LeftQuit?.Invoke();
            Back();
        }

        private void ShellConfirm() { if (_open) HandleOpenInput(new MenuKeys { Confirm = true }); }
        private void ShellFilter() { if (_open && _page == Page.Mods) HandleOpenInput(new MenuKeys { Toggle = true }); }

        /// <summary>The breadcrumb and Back for the page: the levels it is in, the last one where it is.</summary>
        private void PresentShell()
        {
            switch (_page)
            {
                case Page.Home: _shell.Crumbs(0); break;
                case Page.Options: _shell.Crumbs(2, "Settings", OptionsPanel.Categories[_options.Category]); break;
                case Page.Features: _shell.Crumbs(1, "Special features"); break;
                case Page.Parameters: _shell.Crumbs(1, "Change parameters"); break;
                case Page.Confirm: _shell.Crumbs(2, "Change parameters"); break;
                case Page.Quit: _shell.Crumbs(1, "Quit"); break;
                case Page.Mods:
                    // the level further in names itself: the mod's name, "Filter" or "Logs"
                    string? deeper = _mods.Current == ModActionsView.Level.Mods ? null : _mods.Crumb;
                    if (_modsFromOptions) _shell.Crumbs(deeper != null ? 3 : 2, "Settings", "Mods", deeper);
                    else _shell.Crumbs(deeper != null ? 2 : 1, "Mods", deeper);
                    break;
            }
            _shell.ShowBack(_page != Page.Home);
            PresentGoto();
        }

        /// <summary>A crumb was clicked: the menu goes to that level.</summary>
        private void CrumbClicked(int index)
        {
            if (!_open || _pending != 0) return;
            _dirty = true;
            if (index == 0) { LeaveToHome(); return; }
            switch (_page)
            {
                case Page.Options: // "Settings": the category list, any key capture stopped first
                    _options.CaptureBinding(true, Key.None, 0);
                    while (_options.Back()) { }
                    break;
                case Page.Confirm: _page = Page.Parameters; _cursor = _param; break;
                case Page.Mods:
                    if (_modsFromOptions && index == 1) { LeaveMods(); break; } // "Settings", at the Mod actions row
                    while (_mods.Back()) { } // "Mods": the mods list
                    break;
            }
        }

        /// <summary>Leaves the page for Home, as the pages' own Back would, the cursor on the section left.</summary>
        private void LeaveToHome()
        {
            var at = HomeRow.Resume;
            switch (_page)
            {
                case Page.Options: _options.Hide(); at = HomeRow.Settings; break;
                case Page.Mods: _mods.Hide(); at = HomeRow.Mods; break;
                case Page.Features: at = HomeRow.Features; break;
                case Page.Parameters: case Page.Confirm: at = HomeRow.Parameters; break;
                case Page.Quit: LeftQuit?.Invoke(); at = HomeRow.Quit; break;
                case Page.Saves: CloseSaves(); at = HomeRow.Saves; break;
                case Page.Rename: CloseRename(); at = HomeRow.Rename; break;
            }
            _page = Page.Home; _cursor = (int)at; _direct = false; _modsFromOptions = false; _dirty = true;
            if (_pending == 0) _note = "";
        }

        /// <summary>"Go to" at the rail's foot: the top-level sections (Home itself lists them, so it is not shown there).
        /// </summary>
        private VisualElement Goto(VisualElement rail)
        {
            var box = new VisualElement { name = "pc-goto", pickingMode = PickingMode.Ignore, usageHints = UsageHints.DynamicTransform };
            box.AddToClassList("pc-goto");
            Ui.Label(box, "pc-goto-head", "Go to");
            for (int i = 0; i < GotoRows.Length; i++)
            {
                int slot = i;
                var item = Ui.Label(box, "pc-goto-item", HomeLabels[(int)GotoRows[i]]);
                item.pickingMode = PickingMode.Position;
                item.usageHints = UsageHints.DynamicColor;
                item.RegisterCallback<ClickEvent>(e => { if (e.button == 0 && ClickGoto(slot)) e.StopPropagation(); });
                _gotoItems[i] = item;
            }
            rail.Add(box);
            return box;
        }

        private bool ClickGoto(int slot)
        {
            var row = GotoRows[slot];
            if (!_open || _pending != 0 || !_homeEnabled[(int)row]) return false;
            if (_page != Page.Home) LeaveToHome();
            Select((int)row, true);
            return true;
        }

        /// <summary>The section list's marks (here, greyed); whether it shows is <see cref="FitGoto"/>'s.</summary>
        private void PresentGoto()
        {
            var here = _page switch
            {
                Page.Options => HomeRow.Settings, Page.Features => HomeRow.Features, Page.Mods => HomeRow.Mods,
                Page.Quit => HomeRow.Quit, Page.Saves => HomeRow.Saves, _ => HomeRow.Resume,
            };
            if (_page == Page.Mods && _modsFromOptions) here = HomeRow.Settings;
            for (int i = 0; i < _gotoItems.Length; i++)
            {
                _gotoItems[i].EnableInClassList("pc-goto-here", GotoRows[i] == here);
                _gotoItems[i].EnableInClassList("pc-goto-off", !_homeEnabled[(int)GotoRows[i]]);
            }
            FitGoto();
        }

        /// <summary>The list shows on a page other than Home where it clears what the rail holds above it (the
        /// categories, or the map and the place lines); at a large UI scale in a short window it stands aside. Read from
        /// the last layout: a compare and, on a change, one translate.</summary>
        private void FitGoto()
        {
            bool show = false;
            if (_page != Page.Home)
            {
                float above = _page == Page.Options ? _categories.ShownBound.yMax : _info.ContentBottom;
                float top = _goto.worldBound.yMin;
                show = !float.IsNaN(above) && !float.IsNaN(top) && top >= above + 8;
            }
            if (show == _gotoShown) return;
            _gotoShown = show;
            OptionsPanel.Move(_goto, show);
        }

        // ---- lane B290 (mod-actions): the Mods page ----

        /// <summary>Opens the Mods page, from Home or from Settings › Mods › Mod actions (Back returns there).</summary>
        private void OpenMods(bool fromOptions)
        {
            if (!_open) return;
            _modsFromOptions = fromOptions;
            if (fromOptions) _options.Hide();
            _page = Page.Mods; _note = ""; _dirty = true;
            _mods.Open();
        }

        private void LeaveMods()
        {
            _mods.Hide();
            if (_modsFromOptions) { ShowOptions(); _options.FocusModActionsRow(); }
            else { _page = Page.Home; _cursor = (int)HomeRow.Mods; }
            _dirty = true;
        }

        /// <summary>One frame's presses on the Mods page. While its filter box has the keys, only Esc (or the pad's B),
        /// the mouse's back button (lane B435), Enter and Down act: the other keys are typed.</summary>
        private void ModsInput(in MenuKeys i)
        {
            _dirty = true;
            if (_mods.FilterHasKeys)
            {
                if (i.Escape || i.Pad == 8192 || i.MouseBack) _mods.Back();
                else if (i.Enter || i.Down || i.Pad == 4096) _mods.Navigate(false, true, false, false);
                return;
            }
            if (i.Settings) { _mods.Hide(); _modsFromOptions = false; ShowOptions(); return; }
            if (i.Back) { if (!_mods.Back()) Back(); return; }
            _mods.Navigate(i.Up, i.Down, i.Left, i.Right, i.Confirm, i.Toggle);
        }

        /// <summary>This menu's shared sound-hold owner (lane B81).</summary>
        private readonly PauseHolds.Owner _audioOwner = new PauseHolds.Owner("the Esc menu");
        /// <summary>The menu holds the game's sound (it took a hold and has not let it go).</summary>
        private bool _audioHeld;

        private static AudioBusMask EscMenuAudioMask() =>
            OptionsPanel.EscMusicPausedForRun() ? AudioBusMask.All : AudioBusMask.NonMusic;

        private void RefreshAudioHold()
        {
            if (_open && _audioHeld) AudioPause.Hold(_audioOwner, EscMenuAudioMask());
        }

        private void ReleaseAudio()
        {
            AudioPause.Hold(_audioOwner, AudioBusMask.None);
            _audioHeld = false;
        }

        internal void Resume() => Resume(false);
        private void Resume(bool dry)
        {
            if (!_open) return;
            // the game's sound first: nothing below may leave it held (Tick also lets it go on any closed frame)
            if (!dry) ReleaseAudio();
            if (_page == Page.Saves) { SavesPage?.Invoke(false); _page = Page.Home; }
            if (_page == Page.Rename) { RenamePage?.Invoke(false); _page = Page.Home; }
            if (_page == Page.Quit) LeftQuit?.Invoke(); // lane B14
            _open = false; _navRepeat.Reset(); _options.Hide(); _mods.Hide(); _dim.pickingMode = PickingMode.Ignore;
            if (!dry) _background.Stop();
            _wasLive = false;
            _presentHome = true; _closedAt = Time.frameCount;
            Shown(_box, false); Shown(_dim, false);
            if (dry) return;
            if (_host == null) return;
            _host.CapturePcMenu(false);
            PcMenuCore.Pause(_host, false);
        }
        public void Dispose()
        {
            if (_skip.Active) CancelSkip(_game, CutsceneSkip.StopReason.GameStopped);
            _skipInput.Release();
            if (_open) Resume();
            _background.Dispose();
            _pauseGlass?.Dispose(); _pauseGlass = null;
            Measurements?.Dispose();
        }
    }
}
