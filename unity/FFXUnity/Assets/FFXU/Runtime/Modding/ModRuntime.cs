// FFXU (lane B62, lua-mods): runs the Lua mods in the game (state, events, UI, requests, live reload, Mods page).
// Lane B91 (lua-api-2): API 2's windows, key binds, battlers and events, ffxu.store, and the bundled mods.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using Media = FFXU.Runtime.Media;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.FieldMenu;
using UnityEngine;
using UnityEngine.InputSystem;
using Debug = UnityEngine.Debug;

namespace FFXU.Modding
{
    /// <summary>
    /// The Lua mods in the game (docs/modding.md): loads the mods of <c>&lt;data&gt;/mods</c> (<c>--mods-dir=</c> for
    /// another folder) once the game runs, fills <c>ffxu.state</c> from each new snapshot, raises the events
    /// (<c>update</c> per game update, <c>frame</c> per drawn frame, <c>map_loaded</c>, <c>battle_start</c>,
    /// <c>battle_end</c>, <c>menu_opened</c>), draws the panels and toasts, answers the requests, and reloads a mod whose
    /// files changed at the next frame (a file watcher with a poll every 2 s behind it). Off with <c>--no-mods</c> or the
    /// Mods page's switch; automated runs have it off unless they ask (<see cref="UserSettings.ModsForRun"/>).
    /// </summary>
    [DefaultExecutionOrder(150)] // after the game UI (100) has read the snapshot
    public sealed class ModRuntime : MonoBehaviour, IModServices, IModOverdrives, IModCheats, IModItemCheats, IModAirship, IModAirshipCheats,
        IModPrimers, IModPrimerCheats, IModMap, IModBlitzScorers, IModBlitzScorersCheats, IModPlaces, IModSaveEditor, IModGearNames, IModMix, IModAbilityCurator, IModAutoBattle, IModEquipGear, IModBlitzTechNames,
        IModPartyProgress, IModJechtSpheres, IModProgress, IModAutoLife, IModNet, IModBattleSync, IModEncounters,
        IModFieldActors, IModGameMenu, IModSceneActors
{
        public static ModRuntime Instance { get; private set; }
        /// <summary>Seconds a changed file waits for more changes before its mod reloads (editors save in steps).</summary>
        public const double Debounce = 0.25, PollEvery = 2.0;

        private readonly ModState _state = new ModState();
        private ModHost _host;
        private ModPanels _panels;
        private ModWindows _windows;
        private ModHudView _hudView;
        private FileSystemWatcher _watcher;
        private readonly object _changedLock = new object();
        private readonly HashSet<string> _changed = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, long> _stamps = new Dictionary<string, long>(StringComparer.Ordinal);
        private readonly List<string> _due = new List<string>();
        private readonly List<string> _order = new List<string>();
        private long _changedAt;
        private double _nextPoll;
        private bool _rescan, _loaded, _on;
        private long _lastUpdate = -1;
        private readonly ModGroundSpeed _leaderSpeed = new ModGroundSpeed(); // lane B599 (API 59)
        private int _lastMap = -1, _pageVersion = -1, _actionsVersion = -1, _actionsHostVersion = -1, _settingsVersion = -1;
        private bool _actionsCheatsAllowed;
        private readonly OverheadAnchorSmoother _anchorSmoother = new OverheadAnchorSmoother();
        /// <summary>
        /// Lane B412: a battler's drawn place this frame: its head as canvas fractions (x and y from the top left
        /// edge) and how far away it is, and its root (its feet) for the middle of its body: viewport x and y (y up
        /// from the bottom edge). Lane B452: kept a moment after the battler leaves the screen (<see cref="LastDrawnHeads"/>).
        /// </summary>
        public struct SmoothHeadCache
        {
            public bool Valid;
            public float X, Y, Depth;
            /// <summary>Where the battler's root (its feet) is drawn, for the middle of its body: viewport x and y (y up from the bottom edge).</summary>
            public bool HasBody;
            public float BodyX, BodyY;

            /// <summary>Where a float word over this battler goes on a canvas of <paramref name="canvasW"/> x <paramref name="canvasH"/> pixels.</summary>
            internal void Points(float canvasW, float canvasH, out HudBattlerPoints pt)
            {
                pt = default;
                pt.HeadX = X * canvasW;
                pt.HeadY = Y * canvasH;
                pt.Depth = Depth;
                bool hasBody = HasBody && BodyX >= -0.5f && BodyX <= 1.5f && BodyY >= -0.5f && BodyY <= 1.5f;
                BattlerCentre(pt.HeadX, pt.HeadY, hasBody, BodyX * canvasW, (1f - BodyY) * canvasH,
                    out pt.CentreX, out pt.CentreY, out pt.Reach);
            }
        }
        private readonly SmoothHeadCache[] _smoothHeads = new SmoothHeadCache[OverheadAnchorSmoother.MaxBattlers];
        /// <summary>Lane B452: where each battler was last drawn, for a word over one that has just left the screen.</summary>
        private readonly LastDrawnHeads _lastHeads = new LastDrawnHeads();
        private HitchFreeClock _placeClock = new HitchFreeClock(); // lane B478: the kept places are timed without hitches (its calls move it on: not readonly)
        private ModHudView.SmoothedHeadProvider _smoothHeadDelegate;
        private ModHudView.BattlerPointsProvider _smoothPointsDelegate;
        /// <summary>Lane B412: the HUD view exists only while a float word plays (no mod has a HUD group or a badge).</summary>
        private bool _hudViewForWords;
        private int _smoothMap = -1;
        private bool _smoothBattle;
        /// <summary>Self-test toggle: bypasses anchor smoothing to measure raw vs smoothed jitter in the same battle.</summary>
        internal static bool DisableAnchorSmootherForTest;
        private ModsPage.Row[] _footerRows;
        private bool _cardsPublished;
        private bool _wasBattle, _readFirst, _wasPasswordEntry;
        private long _battleStartUpdate, _traceLastCount = -1;
        private string _traceLast = "";
        private double _battleStarted;
        private string _mapNameLanguage = "";
        private readonly ModMenuTracker _menus = new ModMenuTracker();
        private int _mapNamePlace = int.MinValue;
        private readonly Dictionary<int, string> _placeNames = new Dictionary<int, string>();
        private readonly Dictionary<int, string> _memberNames = new Dictionary<int, string>();
        private readonly Dictionary<int, byte[]> _memberBytes = new Dictionary<int, byte[]>();
        private double _nextPlace;

        /// <summary>Lane B91: FFXU's own mods (shipped in StreamingAssets/mods); a player's mod of the same id wins.
        /// Off with <c>--no-bundled-mods</c>.</summary>
        public static string BundledFolder => GameSettings.Flag("no-bundled-mods") ? null : BundledOverride ?? Path.Combine(Application.streamingAssetsPath, "mods");
        /// <summary>The self-test's own bundled folder (a copy it may edit).</summary>
        internal static string BundledOverride;
        /// <summary>The self-test's own folder for kept stores (a fresh one each run).</summary>
        internal static string StoreOverride;
        /// <summary>The mods' folder for this run.</summary>
        public static string Folder => FolderOverride ?? (GameSettings.Arg("mods-dir") is { Length: > 0 } dir ? Path.GetFullPath(dir) : Path.Combine(Paths.Data, "mods"));
        /// <summary>The self-test's own mods folder (set before the game starts).</summary>
        internal static string FolderOverride;
        /// <summary>The cost run's switch: the loader off whatever the settings say (its mods unloaded).</summary>
        internal static bool ForceOff;
        public ModHost Host => _host;
        /// <summary>Lane B597: the mod windows' text fields, for the live check.</summary>
        internal ModTextFields TextFieldsForTest => _windows?.TextsForTest;
        public ModState State => _state;
        /// <summary>Mods were loaded in this run (the loader is on).</summary>
        public bool On => _on;
        /// <summary>Reloads done so far (each mod reloaded by a change counts once), for the self-test.</summary>
        public int Reloads { get; private set; }
        /// <summary>The text of a mod's panel, for the self-test.</summary>
        public string PanelText(string id) => _panels?.Text(id);
        /// <summary>A mod's open window by its id, or null (for the self-test).</summary>
        public ModWindow Window(string modId, string windowId)
        {
            if (_host?.Find(modId) is not { } m) return null;
            foreach (var w in m.OpenWindows) if (w.Id == windowId) return w;
            return null;
        }
        /// <summary>The title a mod's window shows on screen now ("" none), or null when it isn't drawn (for the
        /// self-test).</summary>
        public string DrawnTitle(string modId, string windowId) =>
            _windows != null && Window(modId, windowId) is { } w ? _windows.Drawn(w) : null;
        /// <summary>Lane B460: a drawn window's fold mark: true open (points down), false folded (points right), null when
        /// it has no mark or isn't drawn (for the self-tests).</summary>
        public bool? DrawnFold(string modId, string windowId) =>
            _windows != null && Window(modId, windowId) is { } w ? _windows.DrawnFold(w) : null;
        /// <summary>Live panel worldBound of a shown mod window, or null when hidden (for self-tests).</summary>
        internal Rect? DrawnWorldBound(string modId, string windowId) =>
            _windows != null && Window(modId, windowId) is { } w ? _windows.WorldBoundOf(w) : null;
        /// <summary>The visible area the window's UI panel draws into, in the same panel coordinates as
        /// DrawnWorldBound (the panel maps onto the screen with a scale factor — an off-screen check compares
        /// the drawn bound against this, never against Screen.width/height).</summary>
        internal Rect? DrawnVisibleBound(string modId, string windowId) =>
            _windows != null && Window(modId, windowId) is { } w ? _windows.VisibleBoundOf(w) : null;
        /// <summary>The row texts a mod's shown window draws now, or null when it isn't drawn (the self-test's
        /// drawn-window check: what the screen shows, not what the mod's log line claims).</summary>
        public List<string> DrawnRows(string modId, string windowId) =>
            _windows != null && Window(modId, windowId) is { } w ? _windows.DrawnRows(w) : null;
        /// <summary>Where an element of a window is drawn, in Input System screen pixels (for the self-test's clicks).</summary>
        public bool ScreenPoint(ModWindow w, int index, int row, out Vector2 at)
        {
            at = default;
            return _windows != null && _windows.ScreenPoint(w, index, row, out at);
        }
        /// <summary>How many card rows of an item sit fully inside a shown window (for the self-test's minimum check).</summary>
        public int VisibleCardRows(ModWindow w, int itemIndex) =>
            _windows != null ? _windows.VisibleCardRowsForTest(w, itemIndex) : 0;
        /// <summary>Lane B537 (the lead's review): the titles of a shown cards item's cards that are whole inside the
        /// list's own box; null when it is none.</summary>
        public List<string> VisibleCardTitles(ModWindow w, int itemIndex) =>
            _windows != null ? _windows.VisibleCardTitlesForTest(w, itemIndex) : null;
        /// <summary>Lane B537: how many panel units of a shown window's content bottom are left empty under a cards
        /// list (0 where the list ends there, negative where it passes it; NaN when the window is not drawn or the item
        /// is no cards list).</summary>
        public float CardsFillGap(ModWindow w, int itemIndex) =>
            _windows != null ? _windows.CardsFillGapForTest(w, itemIndex) : float.NaN;
        /// <summary>Lane B537: how far a shown window's scroll item has left to scroll down, in panel units (0 at its end).</summary>
        public float CardsScrollRemain(ModWindow w, int itemIndex) =>
            _windows != null ? _windows.CardsScrollRemainForTest(w, itemIndex) : float.NaN;
        /// <summary>Lane B537: scrolls a shown window's scroll item by panel units as the wheel does.</summary>
        public bool ScrollCards(ModWindow w, int itemIndex, float by) =>
            _windows != null && _windows.ScrollCardsForTest(w, itemIndex, by);
        /// <summary>How many drawn rows of an item sit fully inside a shown window (review B535: the unfolded fiends must be on screen, not below the fold).</summary>
        public int VisibleRows(ModWindow w, int itemIndex) =>
            _windows != null ? _windows.VisibleRowsForTest(w, itemIndex) : 0;
        /// <summary>What the game UI picks at a screen point (for the self-test's failure line).</summary>
        public string PickedAt(Vector2 screen) => _windows?.PickedAt(screen) ?? "(no windows)";
        /// <summary>The mods' log lines (ffxu.log), the last 128, for the self-test.</summary>
        public readonly List<string> Logs = new List<string>();
        /// <summary>The windows shown now (for the self-test).</summary>
        public int WindowsShown => _windows?.Shown ?? 0;
        /// <summary>Lane B320 (API 14): retained HUD groups / bars / plates shown now (for the self-test).</summary>
        internal ModHudView HudView => _hudView;
        /// <summary>For the self-tests: the mods' windows as drawn (null while no mod has one).</summary>
        internal ModWindows WindowsView => _windows;
        private readonly List<ModCardSlot> _cardSlots = new List<ModCardSlot>();
        public int HudBadgesShown => _hudView?.ShownBadges ?? 0;
        internal void CopyDrawnBadges(List<ModHudView.DrawnBadgeInfo> into) => _hudView?.CopyDrawnBadges(into);
        /// <summary>
        /// Lane B412: where <paramref name="battler"/> is drawn on a canvas of <paramref name="canvasW"/> x
        /// <paramref name="canvasH"/> pixels (its head, the middle of its body and half its drawn height), for a float
        /// word that plays over it. False when the battler is not on screen, unless it left the screen within the last
        /// second (lane B452): then where it was last drawn.
        /// </summary>
        internal bool TryGetBattlerPoints(int battler, float canvasW, float canvasH, out HudBattlerPoints pt) =>
            TryGetBattlerPoints(battler, canvasW, canvasH, Time.realtimeSinceStartupAsDouble, out pt);

        /// <summary>
        /// The same, asked at <paramref name="now"/> (real time since start-up). Lane B452: a battler that is not on
        /// screen now still answers with where it was last drawn while that was within <see cref="LastDrawnHeads.GraceSeconds"/>.
        /// A fiend that dies while one long frame runs (the hit's sound banks load) is gone from the battler list by
        /// the next frame, and the word a mod floats over it then (CAPTURED over a captured fiend) was dropped: there
        /// was nothing to float over. The kept place is the battler's own: a fiend of another kind listed under the
        /// same number since is not given it (review of lane B452).
        /// </summary>
        internal bool TryGetBattlerPoints(int battler, float canvasW, float canvasH, double now, out HudBattlerPoints pt)
        {
            pt = default;
            if (!DisableAnchorSmootherForTest && (uint)battler < (uint)_smoothHeads.Length && _smoothHeads[battler].Valid)
            {
                _smoothHeads[battler].Points(canvasW, canvasH, out pt);
                return true;
            }
            if (TryGetSmoothedHead(battler, canvasW, canvasH, out pt.HeadX, out pt.HeadY, out pt.Depth))
            {
                pt.CentreX = pt.HeadX;
                pt.CentreY = pt.HeadY;
                pt.Reach = 0f;
                return true;
            }
            if (!DisableAnchorSmootherForTest && _lastHeads.TryGet(battler, _placeClock.At(now), ListedMonsterId(battler), out var last))
            {
                last.Points(canvasW, canvasH, out pt);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Lane B452: the kind of the fiend listed under battler number <paramref name="battler"/> now
        /// (<see cref="ModBattler.MonsterId"/>): 0 when none is listed there, when it is a party member or an aeon, or
        /// when no kind was read. Asked only for a battler that is neither drawn nor on screen this frame. The list is
        /// a plain array of structs: nothing is allocated.
        /// </summary>
        private int ListedMonsterId(int battler)
        {
            var list = _state.Battlers;
            for (int i = 0; i < list.Count; i++)
                if (list[i].Index == battler) return list[i].MonsterId;
            return 0;
        }

        /// <summary>
        /// Lane B452, for the EditMode tests (they reach no internals of this assembly): the same lookup at
        /// <paramref name="now"/>, and a battler's last drawn place as <see cref="Screen2"/> keeps it: for the battler
        /// listed under that number, with its kind.
        /// </summary>
        public bool TryGetBattlerPointsForTest(int battler, float canvasW, float canvasH, double now, out HudBattlerPoints pt) =>
            TryGetBattlerPoints(battler, canvasW, canvasH, now, out pt);
        public void RememberDrawnHeadForTest(int battler, double now, in SmoothHeadCache head) =>
            _lastHeads.Remember(battler, _placeClock.At(now), head, ListedMonsterId(battler));

        /// <summary>
        /// Lane B452: the frame's battle flag and room, before any battler place is kept for the frame. When a
        /// battle begins, or the room changes after the first frame, every kept place and smoothed anchor is
        /// forgotten: battler numbers start over with a battle, and a room change leaves a battle (or loads a save
        /// in one). Lane B478: a battle that ends keeps them; its last captures are worded as it ends, over where its
        /// fiends were last drawn. The first frame only notes them.
        /// </summary>
        private void BattlePlaceFrame(bool inBattle, int map)
        {
            bool roomChanged = _smoothMap >= 0 && map != _smoothMap;
            if (roomChanged || (inBattle && !_smoothBattle)) ForgetBattlerPlaces();
            _smoothBattle = inBattle;
            if (_smoothMap < 0 || roomChanged) _smoothMap = map;
        }

        /// <summary>Every smoothed anchor and every kept last drawn place (a battle began, or the room changed).</summary>
        private void ForgetBattlerPlaces()
        {
            _anchorSmoother.Clear();
            Array.Clear(_smoothHeads, 0, _smoothHeads.Length);
            _lastHeads.Clear();
        }

        /// <summary>Lane B452 review, for the EditMode tests: <see cref="BattlePlaceFrame"/>, the rule the frames give it.</summary>
        public void BattlePlaceFrameForTest(bool inBattle, int map) => BattlePlaceFrame(inBattle, map);

        /// <summary>Lane B452, for the live check's log line: how long ago <paramref name="battler"/> was last drawn (NaN: never in this battle).</summary>
        internal double LastDrawnAgo(int battler) => _lastHeads.Age(battler, _placeClock.At(Time.realtimeSinceStartupAsDouble));

        /// <summary>
        /// The middle of a battler from its head and its root (feet) on screen: a little below half way down (a body's
        /// weight sits low) and half its height in pixels as the reach of an effect drawn around it. A battler whose
        /// root is not drawn, or is not below its head, is taken at its head (reach 0: the caller's default).
        /// </summary>
        public static void BattlerCentre(float headX, float headY, bool hasBody, float bodyX, float bodyY,
            out float x, out float y, out float reach)
        {
            if (!hasBody || bodyY <= headY + 4f)
            {
                x = headX;
                y = headY;
                reach = 0f;
                return;
            }
            x = (headX + bodyX) * 0.5f;
            y = headY + (bodyY - headY) * 0.56f;
            reach = (bodyY - headY) * 0.5f;
        }

        private ModHudView NewHudView()
        {
            _smoothHeadDelegate ??= TryGetSmoothedHead;
            _smoothPointsDelegate ??= TryGetBattlerPoints;
            _wordsSeen = _wordsDroppedSeen = 0;
            return new ModHudView(_host) { SmoothedHead = _smoothHeadDelegate, BattlerPoints = _smoothPointsDelegate };
        }

        /// <summary>
        /// Lane B412: whether the HUD view is needed: a mod has a HUD group or a badge, or a float word is waiting or
        /// playing.
        /// </summary>
        public static bool HudViewWanted(int groups, int badges, int words) => groups > 0 || badges > 0 || words > 0;

        /// <summary>
        /// Lane B412: the view made only for float words may go once nothing needs a view: no HUD group, no badge, no
        /// word waiting, and nothing of the view still on screen (<paramref name="transient"/>: a word playing, a float
        /// outliving its bar, a fading group).
        /// </summary>
        public static bool HudViewForWordsMayGo(int groups, int badges, int words, bool transient) =>
            groups == 0 && badges == 0 && words == 0 && !transient;

        /// <summary>Lane B412: a view made only for float words (no mod had a HUD group or a badge when it was made).</summary>
        public static bool HudViewOnlyForWords(int groups, int badges) => groups == 0 && badges == 0;

        /// <summary>
        /// Lane B412: whether the runtime's HUD view goes this frame. Only a view that is there (<paramref name="hasView"/>)
        /// and was made only for float words (<paramref name="forWords"/>) can go, and only once nothing needs a view
        /// (<see cref="HudViewForWordsMayGo"/>). Once a HUD group or a badge has used such a view it is a view like any
        /// other's and stays: <paramref name="forWords"/> is cleared, so the next of them does not make the view again.
        /// </summary>
        public static bool HudViewGoes(bool hasView, ref bool forWords, int groups, int badges, int words, bool transient)
        {
            if (!hasView || !forWords) return false;
            if (!HudViewOnlyForWords(groups, badges)) forWords = false;
            return forWords && HudViewForWordsMayGo(groups, badges, words, transient);
        }

        /// <summary>
        /// Lane B412, for the live check: float words started since the mods came on, and words dropped because their
        /// battler was not on screen when they arrived (over every HUD view there has been).
        /// </summary>
        internal int FloatWordsStarted { get; private set; }
        internal int FloatWordsDropped { get; private set; }
        private int _wordsSeen, _wordsDroppedSeen;

        /// <summary>After a view's tick: takes its word counts (they only go up while the view lives) into the run's.</summary>
        private void CountFloatWords()
        {
            if (_hudView == null) return;
            FloatWordsStarted += _hudView.FloatWordsStarted - _wordsSeen;
            _wordsSeen = _hudView.FloatWordsStarted;
            FloatWordsDropped += _hudView.FloatWordsDropped - _wordsDroppedSeen;
            _wordsDroppedSeen = _hudView.FloatWordsDropped;
        }

        // ---- lane B478: the float-word trace (--float-word-trace) -----------------------------------------------------

        /// <summary>
        /// Lane B478: <c>--float-word-trace</c> logs every frame in which a mod queued a float word or one plays, and
        /// every frame from the first of the events a capture rides (<c>battle_start</c>, <c>battle_end</c>,
        /// <c>enemies_changed</c>, <c>captures_changed</c>) until <see cref="TraceTailSeconds"/> after the last of them:
        /// the frame's own length, the game update and how many updates the frame folded, the battle flag and the
        /// screens that hide the HUD, the events fired, the enemies as the mods read them, the words waiting and live
        /// (age, alpha, whether drawn) and what the HUD view did with them (<see cref="ModHudView.TakeWordNote"/>).
        /// One line each, <c>ffx words: ...</c>. Nothing runs without the flag.
        /// </summary>
        internal static readonly bool WordTrace = GameSettings.Flag("float-word-trace");
        private const double TraceTailSeconds = 2.5;
        private const ulong TracedEvents = (1UL << (int)ModEvent.BattleStart) | (1UL << (int)ModEvent.BattleEnd)
            | (1UL << (int)ModEvent.EnemiesChanged) | (1UL << (int)ModEvent.CapturesChanged);
        private ulong _traceEvents; // a bit an event: 64, since scene_changed (lane B599) is the 33rd
        private bool _traceOn;
        private double _traceUntil;
        private readonly StringBuilder _traceSb = new StringBuilder(1024);

        private void OnEventFired(ModEvent e) => _traceEvents |= 1UL << (int)e;

        private void TraceWords(Snapshot s, long deltaUpdates, bool hidden, double now)
        {
            int queued = _host.HudWords.Count, live = _hudView?.LiveFloatWordCount ?? 0;
            ulong events = _traceEvents;
            _traceEvents = 0;
            if (queued > 0 || live > 0 || (events & TracedEvents) != 0) { _traceOn = true; _traceUntil = now + TraceTailSeconds; }
            if (!_traceOn) return;
            if (now > _traceUntil) { _traceOn = false; return; }

            var sb = _traceSb;
            sb.Clear();
            sb.Append("ffx words: t=").Append(now.ToString("F3")).Append(" dt=").Append(Time.unscaledDeltaTime.ToString("F4"))
                .Append(" upd=").Append(s.Update).Append('(').Append(deltaUpdates).Append(") x").Append(_state.Speed.ToString("F2"))
                .Append(" battle=").Append(_state.Battle ? 1 : 0).Append(" hidden=").Append(hidden ? 1 : 0)
                .Append(" paused=").Append(_state.Paused ? 1 : 0).Append(" ev=");
            if (events == 0) sb.Append('-');
            else
                for (int i = 0; i < TraceEventNames.Length; i++)
                {
                    if ((events & (1UL << i)) == 0) continue;
                    if (sb[sb.Length - 1] != '=') sb.Append(',');
                    sb.Append(TraceEventNames[i] ?? i.ToString());
                }
            sb.Append(" | enemies:");
            var list = _state.Battlers;
            bool any = false;
            for (int i = 0; i < list.Count; i++)
            {
                var b = list[i];
                if (!b.Enemy) continue;
                any = true;
                sb.Append(" #").Append(b.Index).Append(b.Dead ? " dead" : " alive").Append(" hp=").Append(b.Hp)
                    .Append(b.OnScreen ? " on" : " off").Append(" row=").Append(b.ArenaId).Append(" caps=").Append(b.Captures)
                    .Append(b.MonsterId != 0 ? " m" + b.MonsterId.ToString("X") : "");
                int slot = b.Index;
                sb.Append(" drawn=").Append(slot >= 0 && slot < _smoothHeads.Length && _smoothHeads[slot].Valid ? 1 : 0)
                    .Append(" last=").Append(LastDrawnAgo(b.Index).ToString("F3"));
            }
            if (!any) sb.Append(" none");
            sb.Append(" | words: queued=").Append(queued).Append(" live=").Append(live).Append(' ');
            if (_hudView != null)
            {
                _hudView.TraceWords(sb, _hudView.AnimNow);
                if (_hudView.TakeWordNote() is { } note) sb.Append(" | did: ").Append(note);
            }
            Debug.Log(sb.ToString());
        }

        private static readonly string[] TraceEventNames = BuildTraceEventNames();
        private static string[] BuildTraceEventNames()
        {
            var names = new string[ModHost.EventNames.Length]; // one per event (lane B595: a fixed 32 was full)
            foreach (ModEvent e in Enum.GetValues(typeof(ModEvent))) names[(int)e] = e.ToString();
            return names;
        }

        internal bool TryGetSmoothedHead(int battler, float canvasW, float canvasH, out float x, out float y, out float depth)
        {
            if (!DisableAnchorSmootherForTest && (uint)battler < (uint)_smoothHeads.Length && _smoothHeads[battler].Valid)
            {
                ref var sh = ref _smoothHeads[battler];
                x = sh.X * canvasW;
                y = sh.Y * canvasH;
                depth = sh.Depth;
                return true;
            }
            x = y = depth = 0f;
            var list = _state.Battlers;
            for (int i = 0; i < list.Count; i++)
            {
                var b = list[i];
                if (b.Index != battler) continue;
                if (!b.OnScreen) return false;
                x = b.X * canvasW;
                y = b.Y * canvasH;
                depth = b.Depth > 0f ? b.Depth : 10f;
                return true;
            }
            return false;
        }
        public int HudGroupsShown => _hudView?.ShownGroups ?? 0;
        public int HudBarsShown => _hudView?.ShownBars ?? 0;
        public int HudPlatesShown => _hudView?.ShownPlates ?? 0;
        public bool TryGetHudBarState(string modId, string barId, out float fill, out float chip, out bool hideFill)
        {
            fill = chip = 0f; hideFill = false;
            return _hudView != null && _hudView.TryGetBarState(modId, barId, out fill, out chip, out hideFill);
        }
        public bool TryGetHudGroupShown(string modId, string groupId, out Rect drawn, out float alpha)
        {
            drawn = default; alpha = 0f;
            return _hudView != null && _hudView.TryGetGroupShown(modId, groupId, out drawn, out alpha);
        }
        public bool IsWindowShown(string modId, string windowId) =>
            _windows != null && Window(modId, windowId) is { } w && _windows.IsShown(w);
        /// <summary>The pointer is over a mod's window that takes clicks (click-to-move leaves the click alone).</summary>
        public static bool PointerOverWindow => Instance != null && Instance._windows is { PointerOver: true };
        /// <summary>Toasts shown, in order, for the self-test.</summary>
        public readonly List<string> Toasts = new List<string>();
        /// <summary>The main-thread time of this component per frame, the last frame (stopwatch ticks), for the cost run.</summary>
        public long LastFrameTicks { get; private set; }
        /// <summary>Bytes allocated while this component ticked the last frame (-1 where the runtime can't say).
        /// In players the shared counter is the process-wide Boehm total; in the editor it is this thread's.
        /// </summary>
        public long LastFrameBytes { get; private set; } = -1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (Instance != null) return;
            var go = new GameObject("FFXU mods");
            DontDestroyOnLoad(go);
            go.AddComponent<ModRuntime>();
            go.AddComponent<ModWorldLabelsCover>();
        }

        private void Awake()
        {
            Instance = this;
            _host = new ModHost(this, _state, Choice, () => Time.realtimeSinceStartupAsDouble)
            {
                StoreFolder = StoreOverride ?? Path.Combine(Paths.Data, "mod-stores"),
                SettingsFolder = StoreOverride != null ? Path.Combine(StoreOverride, "settings") : Path.Combine(Paths.Data, "mod-settings"),
                DataFolder = StoreOverride != null ? Path.Combine(StoreOverride, "mod-data") : Path.Combine(Paths.Data, "mod-data"),
            };
            if (WordTrace) _host.EventFired = OnEventFired;
            FFXU.Runtime.UI.PauseView.SharedBattleRuns = () => _host.Battle.Shared; // lane B611: the Esc menu's way out
            FFXU.Runtime.UI.PauseView.LeaveSharedBattle = _host.LeaveBattle;
            BattleHudView.EnemyOverdriveCoveredByMod = HasVisibleEnemyOverdriveWindow;
            PublishPage();
        }

        private static bool? Choice(string id)
        {
            var s = UserSettings.Current;
            if (Array.IndexOf(s.DisabledMods, id) >= 0) return false;
            if (Array.IndexOf(s.EnabledMods, id) >= 0) return true;
            return null;
        }

        // This run's override, read once (the command line doesn't change; reading it allocates): on whatever the switch
        // says, or on only while the switch is on.
        private static bool? _forcedOn, _allowed;
        /// <summary>Whether the loader runs now: the saved switch with this run's override.</summary>
        private static bool Wanted()
        {
            if (ForceOff) return false;
            _forcedOn ??= UserSettings.ModsForRun(false, GameSettings.Arg, GameSettings.Flag, UserSettings.Automated);
            _allowed ??= UserSettings.ModsForRun(true, GameSettings.Arg, GameSettings.Flag, UserSettings.Automated);
            return _forcedOn.Value || _allowed.Value && UserSettings.Current.Mods;
        }

        private void LateUpdate()
        {
            long bytes = Bytes();
            long began = Stopwatch.GetTimestamp();
            try { Tick(); }
            catch (Exception e) { Debug.LogException(e); }
            // apart from the rest: whatever failed there, a question that holds the player's input is looked at each frame
            try { TickQuestion(); }
            catch (Exception e) { Debug.LogException(e); }
            LastFrameTicks = Stopwatch.GetTimestamp() - began;
            LastFrameBytes = AllocCounter.Since(bytes);
            if (TelemetryProbe.Active)
            {
                TelemetryProbe.AddTicks(TelemetryPart.Mods, LastFrameTicks);
                if (_host != null)
                {
                    var mods = _host.Mods;
                    for (int i = 0; i < mods.Count; i++)
                    {
                        var m = mods[i];
                        if (m.Running) TelemetryProbe.ReportMod(m.Id, m.Name, m.FrameTicks);
                    }
                }
            }
            if (AllocLog) LogAllocs();
        }

        // --mods-alloc-log (dev): every 600 frames with a window shown, the mods' own bytes over those frames.
        private static readonly bool AllocLog = GameSettings.Flag("mods-alloc-log");
        private int _allocFrames;
        private long _allocTotal, _allocMax;
        private void LogAllocs()
        {
            if (WindowsShown == 0 || LastFrameBytes < 0) return;
            _allocTotal += LastFrameBytes;
            if (LastFrameBytes > _allocMax) _allocMax = LastFrameBytes;
            if (++_allocFrames < 600) return;
            Debug.Log($"ffx mods: alloc {_allocFrames} frames with {WindowsShown} window(s) shown: {_allocTotal} B total, {_allocMax} B max a frame");
            _allocFrames = 0; _allocTotal = _allocMax = 0;
        }

        private OverdriveSyncGame _overdriveGame;
        /// <summary>API 64 (lane mp-overdrive): the running game behind a shared battle's Overdrives.</summary>
        public IOverdriveSyncGame OverdriveGame
        {
            get
            {
                if (GameHost.Instance is not { Started: true, Game: { } game }) return null;
                if (_overdriveGame?.Game != game) _overdriveGame = new OverdriveSyncGame(game);
                return _overdriveGame;
            }
        }

        private void Tick()
        {
            if (_pageVersion != _host.Version || _settingsVersion != _host.SettingsVersion) PublishPage();
            if (_actionsVersion != _host.ActionsVersion || _actionsHostVersion != _host.Version || _actionsCheatsAllowed != CheatsAllowed) PublishActions(); // lane B290/B416
            _host.PollOverdrives(); // lane mp-overdrive: says every frame that a shared battle's Overdrives are still wanted
            _host.PollCheats(); // lane B290: one count check while no grant waits; runs with the Esc menu holding the game
            _host.PollNet(); // lane B595: the mods' links, also while the game is paused
            _host.PollBattle(); // lane B611: the shared battle, likewise
            _host.PollEncounters(); // lane B614: what the mods want of random battles, said again every frame
            _host.PollSceneActors(); // lane mp-scene-actors: also while the game is paused
            bool wanted = Wanted();
            if (!wanted)
            {
                _saveLoaded = false;
                if (_on) TurnOff();
                TickBuiltInBadgesOnly();
                return;
            }
            if (GameHost.Instance is not { Started: true, Game: { } game } host || host.View.Current is not { } s)
            {
                _saveLoaded = false;
                _worldLabels?.Dispose(); // lane B602: no field to stand in
                _worldLabels = null;
                return;
            }
            _saveLoaded = SaveLoaded(s);
            if (!_on) TurnOn();
            double now = Time.realtimeSinceStartupAsDouble;
            _host.BeginFrame();
            Reload(now);
            bool newUpdate = s.Update != _lastUpdate;
            bool first = !_readFirst;
            long deltaUpdates = 0;
            if (newUpdate || first) Read(game, s, now);
            _readFirst = true;
            // Menu, pause and movie state can change while the game is paused (PC menu holds pause and stops s.Update).
            bool pcMenu = Ui.Instance is { Pause: { Blocking: true } };
            bool escMenu = s.Menus.EscMenu;
            // Lane B553: the battle results page is no menu to mods (it is a battle's tail, `ffxu.loop`); the
            // rule is SceneHold.ModMenu, the same one Read() uses below (review: two forms of it had drifted).
            bool results = SceneHold.BattleResultsOpen(s);
            bool mainScreen = s.Menus.MainMask != 0 || s.SphereGrid.Open;
            bool mainMenu = mainScreen && !escMenu && !results; // the windows' and HUD's read: no menu over the results page either
            bool nameEntryOpen = Ui.Instance is { NameEntry: { Open: true } };
            bool passwordOpen = nameEntryOpen && Ui.Instance.NameEntry.Session is { target: < 0 };
            // The compilation sphere's own screens (save machine 0x15..0x1b): API 18 windows for that screen show there
            _sphereOpen = SaveLoadView.CompilationSphereOpen(s.Menus.SaveState, Ui.Instance?.Flash);
            _state.CompilationSphere = _sphereOpen;
            bool passwordChanged = passwordOpen != _wasPasswordEntry;
            _wasPasswordEntry = passwordOpen;
            _state.Paused = game.IsPaused || s.World.Paused;
            ModLeader.Hold(_state);
            _state.Movie = Runtime.Media.MovieView.Instance is { IsActive: true };
            _state.Menu = SceneHold.ModMenu(pcMenu, escMenu, mainScreen, results);
            _state.Scripted = s.Messages.Count > 0; // lane B524 review: fresh every frame, like Menu/Movie above
            _state.Results = results;
            _state.PasswordEntry = passwordOpen;
            Scene(s); // lane B599
            Screen2(s);
            HidePanels(s);
            BoundKeys();
            bool battleStarted = false;
            if (newUpdate)
            {
                deltaUpdates = _lastUpdate >= 0 && s.Update > _lastUpdate ? s.Update - _lastUpdate : 1;
                _lastUpdate = s.Update;
                if (_state.Map != _lastMap && !s.World.MapLoading && !s.World.MapChange && s.World.Map != 0)
                {
                    _lastMap = _state.Map;
                    _nextPlace = 0;
                    MapName(game, s.World, now);
                    _host.Fire(ModEvent.MapLoaded, _state.Map, _state.MapName);
                    _host.Fire(ModEvent.RoomEnter, _state.Map, _state.Entrance, _state.MapName);
                }
                if (_state.Battle != _wasBattle)
                {
                    _wasBattle = _state.Battle;
                    if (_state.Battle)
                    {
                        battleStarted = true; _battleStarted = _state.GameTime; _battleStartUpdate = s.Update;
                        _damage.BattleStarted(); // lane B472: the last battle's numbers are no blows of this one
                        _host.Fire(ModEvent.BattleStart);
                    }
                    else
                    {
                        if (DamageTrace.On) DamageTrace.Log(_traceLast + " (the last in-battle numbers, before battle_end)");
                        _host.Fire(ModEvent.BattleEnd, Math.Max(0, _state.GameTime - _battleStarted), TakeOutcome());
                    }
                }
                Events2(s, deltaUpdates);
                MotionEvents(s);
                LightningEvent();
                MagicUrnEvent();
                RonsoEvents(battleStarted);
                CaptureEvents();
                RegionEvents();
                AirshipEvents(passwordChanged);
                PrimerEvents();
                ScanEvents();
                MixEvents(game);
                AutoBattleEvents();
                _host.Fire(ModEvent.Update);
            }
            else
            {
                if (passwordChanged) AirshipEvents(true);
                PrimerEvents();
                ScanEvents();
                MixEvents(game);
            }
            if (first) _menus.Seed(pcMenu, escMenu, mainMenu);
            else _menus.Update(pcMenu, escMenu, mainMenu, _host);
            Look();
            Pickups();
            EquipMarks();
            _host.PollParty(); // lane B422: the party_changed event, only while a mod handles it
            _host.PollLeader(); // lane B483: the leader_changed event, only while a mod handles it
            _host.PollScene(); // lane B599: the scene_changed event, only when the scene bits change
            _host.PollPlace(); // lane B609: the place_changed event, only when the place index changed
            _host.PollLoop(); // lane B524: a menu/cutscene/lost control ends a field loop; loop_changed fires here
            if (_host.Handles(ModEvent.Frame)) _host.Fire(ModEvent.Frame, Time.unscaledDeltaTime);
            _host.ResumeTasks(); // lane B396: each ffxu.task resumed once a frame, on its own budget
            _windows ??= _host.Windows.Count > 0 ? new ModWindows(_host) : null;
            bool baseHidden = BaseWindowsHidden(s);
            if (_windows != null)
            {
                _windows.SetNameEntry(nameEntryOpen, passwordOpen);
                _windows.SetSphere(_sphereOpen);
                // lane B422: "pc_menu" windows stay over FFXU's Esc menu alone (a movie, the map, a save screen or the game's
                // own Esc menu hides them with the rest)
                _windows.SetPcMenu(pcMenu, _state.Movie || Runtime.RoomMap.MapView.Active || StateOverlay.FullOpen || escMenu
                    || (GameHost.Instance?.Game?.SaveScreen > 0 && !_sphereOpen));
                _windows.TickAnchored(s, baseHidden, _state.Battle, mainMenu, now, _state.Paused);
            }
            _host.Badges.SyncBuiltIns(_state, _state.Classic);
            int groups = _host.HudGroups.Count, badges = _host.Badges.Badges.Count, words = _host.HudWords.Count;
            if (_hudView == null && HudViewWanted(groups, badges, words))
            {
                // Lane B412: a view made only for float words goes again once nothing needs it
                _hudViewForWords = HudViewOnlyForWords(groups, badges);
                _hudView = NewHudView();
            }
            _hudView?.Tick(s, baseHidden || nameEntryOpen || _sphereOpen, _state.Battle, mainMenu, now, _state.Paused, _windows, battleStarted);
            CountFloatWords();
            if (WordTrace) TraceWords(s, deltaUpdates, baseHidden || nameEntryOpen || _sphereOpen, now);
            if (HudViewGoes(_hudView != null, ref _hudViewForWords, _host.HudGroups.Count, _host.Badges.Badges.Count,
                _host.HudWords.Count, _hudView != null && _hudView.HasTransientContent(now)))
            {
                _hudView.Dispose();
                _hudView = null;
                _hudViewForWords = false;
            }
            _windows?.TickFollow(s, baseHidden, _state.Battle, mainMenu, _hudView);
            ToastsClearOfWindows();
            WorldLabels62(s, baseHidden || nameEntryOpen || _sphereOpen); // lane B602
        }

        /// <summary>API 66: the question a mod asks (<c>ffxu.ui.confirm</c>): on the game UI's root while a mod of that API runs,
        /// and gone without an answer as soon as the player cannot see it.</summary>
        private void TickQuestion()
        {
            var question = _host.Question;
            if (_host.RunsApi66 && Ui.Instance is { } ui && ui.GetComponent<UnityEngine.UIElements.UIDocument>() is { rootVisualElement: { panel: { } } root })
                question.Attach(root);
            if (!question.Open) return;
            var host = GameHost.Instance;
            question.Tick(host == null || QuestionHidden(host, host.View.Current, _sphereOpen));
        }

        /// <summary>Whether something covers a mod's question, so that it must go: what hides the mods' windows, less FFXU's own Esc
        /// menu (the player may have been asked from its Mods page), a loading screen, and the stopped game's screen.</summary>
        internal static bool QuestionHidden(GameHost host, Snapshot s, bool sphereOpen) =>
            !host.Started || host.GameStopped || s == null || WindowsCovered(host, s, sphereOpen)
            || Runtime.Setup.LoadingScreen.Instance is { Shown: true };

        /// <summary>A movie, the map, the developer panel, a save screen or the game's own Esc menu is up.</summary>
        private static bool WindowsCovered(GameHost host, Snapshot s, bool sphereOpen) =>
            s.Menus.EscMenu || Runtime.Media.MovieView.Instance is { IsActive: true } || Runtime.RoomMap.MapView.Active || StateOverlay.FullOpen
            || (host != null && host.Game?.SaveScreen > 0 && !sphereOpen);

        private readonly List<FFXU.Runtime.UI.HudKeepOut> _toastKeepOuts = new List<FFXU.Runtime.UI.HudKeepOut>(16);

        /// <summary>Lane B610: the pickup feed (toasts too) draws over the mods' windows, so while a row shows it stands clear
        /// of them. With none it is back at its own place, where the next one shows.</summary>
        private void ToastsClearOfWindows()
        {
            if (_feed == null) return;
            if (_feed.Count == 0) { _feed.BackToPlace(); return; }
            _toastKeepOuts.Clear();
            _windows?.CollectAnchoredKeepOuts(_feed.Layer, _toastKeepOuts);
            _feed.KeepClear(_toastKeepOuts);
        }

        /// <summary>Lane B602 (API 62): the labels mods stand in the field; the view is there only while a mod holds one.</summary>
        private void WorldLabels62(Snapshot s, bool covered)
        {
            if (_host.WorldLabels.Labels.Count == 0)
            {
                _worldLabels?.Dispose();
                _worldLabels = null;
                return;
            }
            var scene = new ModWorldLabelScene
            {
                Battle = _state.Battle || _state.Results,
                Covered = covered || _state.Menu || _state.Movie,
                Loading = ModWorldLabelRules.IsLoading(s.World, Runtime.Setup.LoadingScreen.Instance is { Shown: true }, _state.Map, StateView3D.Instance?.MapLevel),
                Control = _state.Control,
            };
            (_worldLabels ??= new ModWorldLabelsView(_host)).Tick(scene, _state.Map, Time.unscaledDeltaTime, _windows, _hudView);
        }
        private ModWorldLabelsView _worldLabels;
        internal ModWorldLabelsView WorldLabelsView => _worldLabels;

        /// <summary>
        /// Lane B375: even when Lua mods are disabled, built-in battle status badges (Doom counter and, in Remastered,
        /// finite turn-counted statuses) still show over affected battlers. Zero cost outside battle or when inactive.
        /// </summary>
        private void TickBuiltInBadgesOnly()
        {
            if (GameHost.Instance is not { Started: true, Game: { } game } host || host.View.Current is not { } s)
            {
                if (_host.Badges.Badges.Count > 0) _host.Badges.ClearMod(ModBadge.BuiltInModId);
                return;
            }
            bool battle = s.World.Battle;
            if (!battle)
            {
                _state.Battle = false;
                if (_state.Battlers.Count > 0) _state.Battlers.Clear();
                if (_smoothBattle) { _smoothBattle = false; ForgetBattlerPlaces(); }
                if (_host.Badges.Badges.Count > 0) _host.Badges.ClearMod(ModBadge.BuiltInModId);
                if (_hudView != null)
                {
                    double now0 = Time.realtimeSinceStartupAsDouble;
                    _hudView.Tick(s, hidden: true, battle: false, gameMenu: false, now0, paused: false, windows: null);
                }
                return;
            }
            _state.Battle = true;
            _state.Classic = FFXU.Runtime.Looks.LiveLook.Classic;
            _state.Map = s.World.Map;
            if (s.Update != _lastUpdate)
            {
                _lastUpdate = s.Update;
                Battlers(s);
            }
            _host.Badges.SyncBuiltIns(_state, _state.Classic);
            if (_host.Badges.Badges.Count == 0 && _hudView == null) return;
            Screen2(s);
            bool pcMenu = Ui.Instance is { Pause: { Blocking: true } };
            bool escMenu = s.Menus.EscMenu;
            bool mainMenu = (s.Menus.MainMask != 0 || s.SphereGrid.Open) && !escMenu;
            bool nameEntryOpen = Ui.Instance is { NameEntry: { Open: true } };
            bool baseHidden = BaseWindowsHidden(s);
            bool paused = game.IsPaused || s.World.Paused;
            if (_hudView == null && _host.Badges.Badges.Count > 0) _hudView = NewHudView();
            _hudView?.Tick(s, baseHidden || nameEntryOpen, battle: true, gameMenu: mainMenu,
                Time.realtimeSinceStartupAsDouble, paused: paused, windows: null);
        }

        private static long Bytes() => AllocCounter.TotalBytes();

        // API 9 (review B248): `lightning` fires when a counter or `known` changes, so a mod that shows them does no work
        // on the updates in between (reading ffxu.state from an `update` handler costs ~0.5 KB of GC an update).
        private bool _lightKnown;
        private int _lightStrikes = -1, _lightDodged = -1, _lightBest = -1, _lightStreak = -1;
        private void LightningEvent()
        {
            var l = _state;
            if (l.LightningKnown == _lightKnown && l.LightningStrikes == _lightStrikes && l.LightningDodged == _lightDodged
                && l.LightningBest == _lightBest && l.LightningStreak == _lightStreak) return;
            _lightKnown = l.LightningKnown; _lightStrikes = l.LightningStrikes; _lightDodged = l.LightningDodged;
            _lightBest = l.LightningBest; _lightStreak = l.LightningStreak;
            _host.Fire(ModEvent.Lightning);
        }

        // API 46 (lane B516): `magic_urn` fires when the urn battle's read (known/scene/pick/outcome) changes, so the
        // Magic Urn helper does no per-update Lua work (0 B of GC a frame while it waits).
        private bool _urnKnown;
        private uint _urnScene;
        private int _urnPick = -1, _urnOutcome = -1;
        private uint _urnHitMask;
        private void MagicUrnEvent()
        {
            var u = _state;
            if (u.MagicUrnKnown == _urnKnown && u.MagicUrnScene == _urnScene && u.MagicUrnPick == _urnPick
                && u.MagicUrnOutcome == _urnOutcome && u.MagicUrnHitMask == _urnHitMask) return;
            _urnKnown = u.MagicUrnKnown; _urnScene = u.MagicUrnScene; _urnPick = u.MagicUrnPick; _urnOutcome = u.MagicUrnOutcome;
            _urnHitMask = u.MagicUrnHitMask;
            _host.Fire(ModEvent.MagicUrn);
        }

        // API 10 (lane B270): `rage_learnt(command_id)` and `enemies_changed` via RonsoTracker (zero GC per update).
        private readonly ushort[] _ronsoRages = new ushort[FfxGame.MaxRonsoRages];
        private readonly ushort[] _ronsoEnemyRages = new ushort[FfxGame.MaxRonsoEnemies];
        private bool _ronsoValid;
        private readonly RonsoTracker _ronso = new RonsoTracker();
        private static readonly Action<int> LogRageLearnt = cmd => Debug.Log($"ffx mods: rage_learnt 0x{cmd:x4}");

        private void RonsoEvents(bool battleStarted)
        {
            if (!_ronsoValid) { _ronso.Reset(); return; }
            _ronso.Update(_state, battleStarted, _host, LogRageLearnt);
        }

        // API 13 (lane B291): `captures_changed` when the arena's counts, the first three or their Capture weapons change
        private readonly FfxGame.CaptureBuffers _capture = new FfxGame.CaptureBuffers();
        private bool _captureValid;
        private readonly CaptureTracker _captures = new CaptureTracker();

        /// <summary>Whether a running mod asks for mod API <paramref name="api"/> or later (no allocation).</summary>
        private bool RunningApi(int api)
        {
            var mods = _host.Mods;
            for (int i = 0; i < mods.Count; i++)
                if (mods[i].Running && mods[i].Manifest.Api >= api) return true;
            return false;
        }

        private void CaptureRead(FfxGame game)
        {
            FfxGame.CaptureRecord record = default;
            _captureValid = ApiWanted(13) && game.Capture(out record, _capture);
            if (_captureValid) _captures.Read(_state, record, _capture);
            else _captures.Clear(_state);
        }

        private void CaptureEvents()
        {
            if (_captures.Changed(_state)) _host.Fire(ModEvent.CapturesChanged);
        }

        // API 41 (lane B473): the arena fiends of the region the room lies in (ArenaRegion.cs)
        private readonly ArenaRegionTracker _region = new ArenaRegionTracker();
        private readonly ArenaRegionReader _regionReader = new ArenaRegionReader();
        // Review B506 (over lane B535): the room's encounter lookup (once a room, at control, so no per-frame native
        // call) is the shared tracker's since lane B547 (EncounterMapTracker): the enemy editor's field list asks the
        // same one, so a room is looked up once for both.
        private readonly FFXU.Runtime.UI.Arena.ArenaCapturesState _arenaList = new FFXU.Runtime.UI.Arena.ArenaCapturesState();
        private byte[] _arenaWire;

        /// <summary>
        /// Brings the room's region up to date: the arena list's own monster per row is read from the running game once
        /// a save is loaded, and the room's random encounters are asked for once a room (on a thread, the answer taken
        /// by a later call). Nothing is read while no running mod asks for API 41.
        /// </summary>
        private void RegionRead(FfxGame game)
        {
            if (!ApiWanted(41)) { _region.Reset(_state); _state.ArenaJumpMap = 0; return; }
            if (_state.ArenaKnown && !_state.ArenaMonstersKnown)
            {
                _arenaWire ??= new byte[FfxGame.ArenaCapturesBytes];
                if (game.ArenaCaptures(_arenaWire) > 0 && _arenaList.Decode(_arenaWire))
                    ArenaRegion.ReadArenaList(_state, _arenaList);
            }
            // The game's encounters roll by its later map number (g_SaveData+4, FfxGame.EncounterMaps), not by
            // the room's event map number, so the read is keyed by it: asked once a room, once the player
            // controls the field. Before control the tracker settles from the level name (lane B506's stand-in);
            // once the jump map lands it replaces that answer. A room the lookup finds no field for settles
            // known and empty in the tracker.
            // The lookup itself is the shared tracker's (EncounterMapTracker, lane B547): whichever reader looks first
            // asks, once a room at control, and the other takes the same answer.
            _state.ArenaJumpMap = EncounterMapTracker.Shared.Step(game, _state.Map, _state.Control);
            bool keyed = EncounterMapTracker.Shared.Asked;
            if (EditorReadContext(out string gameDir, out string lang))
                _region.Read(_state, _regionReader, gameDir, Folder, lang, _state.ArenaJumpMap, keyed);
            else _region.Reset(_state);
        }

        /// <summary>`arena_region_changed` when the room's region changed (another room, or its region became known).</summary>
        private void RegionEvents()
        {
            if (_region.TakePending()) _host.Fire(ModEvent.ArenaRegionChanged);
        }

        // B506 self-test diagnostic (one shot, the counter leg calls it once): dumps the arena list, the room read and
        // the btl.bin table's own map numbers for one map, so a region that fails to resolve can be told apart between
        // "no btl row for this map number" and "rows there but no monster overlap with the arena list".
        internal void RegionProbe(int map)
        {
            if (!EditorReadContext(out string gameDir, out string lang))
            {
                Debug.Log($"ffx arena probe: map {map}: no editor read context");
                return;
            }
            var st = _state;
            var read = _regionReader.Read(map, st.Level, gameDir, Folder, lang);
            var roomIds = new StringBuilder();
            for (int i = 0; i < read.Monsters.Length && i < 10; i++) { if (i > 0) roomIds.Append(','); roomIds.Append(read.Monsters[i]); }
            int fiendRows = 0, areaRows = 0;
            var arenaIds = new StringBuilder();
            int shown = 0;
            for (int i = 0; i < st.ArenaMonsters.Length && i < st.ArenaAreas.Length; i++)
            {
                if (st.ArenaMonsters[i] > 0)
                {
                    fiendRows++;
                    if (shown < 10) { arenaIds.Append(st.ArenaMonsters[i]).Append('/').Append(st.ArenaAreas[i]).Append(','); shown++; }
                }
                if (st.ArenaAreas[i] > 0) areaRows++;
            }
            string btl;
            try
            {
                var root = Newtonsoft.Json.Linq.JObject.Parse(FfxGame.EditorFieldsList(gameDir, Folder, lang, map));
                var rows = root["rows"] as Newtonsoft.Json.Linq.JArray;
                var cur = root["current_fields"] as Newtonsoft.Json.Linq.JArray;
                var curS = new StringBuilder();
                if (cur != null)
                    for (int i = 0; i < cur.Count && i < 12; i++) { if (i > 0) curS.Append(','); curS.Append(cur[i]); }
                int[] want = { 116, 95, 59, 115, 120, 223, 307 };
                var hit = new int[want.Length];
                var maps = new StringBuilder();
                int distinct = 0, last = -1;
                if (rows != null)
                    for (int i = 0; i < rows.Count && i < 500; i++)
                    {
                        if (!(rows[i] is Newtonsoft.Json.Linq.JObject row)) continue;
                        int fm = (int)row["map"];
                        for (int w = 0; w < want.Length; w++) if (fm == want[w]) hit[w]++;
                        if (fm != last) { last = fm; distinct++; if (maps.Length < 100) maps.Append(fm).Append(' '); }
                    }
                var counts = new StringBuilder();
                for (int w = 0; w < want.Length; w++) counts.Append(want[w]).Append(':').Append(hit[w]).Append(' ');
                btl = $"btl rows={(rows?.Count ?? 0)} current=[{curS}] distinctMap={distinct} first=[{maps}] {counts}";
            }
            catch (Exception e) { btl = "btl read threw " + e.GetType().Name; }
            Debug.Log($"ffx arena probe: map {map} level='{st.Level}' roomOk={read.Ok} roomMonsters={read.Monsters.Length} roomIds=[{roomIds}] " +
                      $"fiendRows={fiendRows} areaRows={areaRows} arenaIds=[{arenaIds}] known={st.ArenaRegionKnown} " +
                      $"area={st.ArenaRegionArea} monstersKnown={st.ArenaMonstersKnown} | {btl}");
        }

        private void TurnOn()
        {
            _on = true;
            _loaded = true;
            string folder = Folder;
            Debug.Log($"ffx mods: loading the mods of {folder}");
            _host.LoadAll(folder, BundledFolder);
            _state.Update = -1;
            if (BundledFolder is { } bundled && Directory.Exists(bundled)) Debug.Log($"ffx mods: bundled mods from {bundled}");
            Watch(folder);
            Stamp(folder);
            if (BundledFolder is { } b && Directory.Exists(b)) { WatchBundled(b); Stamp(b); }
            Debug.Log($"ffx mods: {Running()} of {_host.Mods.Count} running");
        }

        private void TurnOff()
        {
            _on = false;
            _host.UnloadAll();
            StopWatching();
            _panels?.Dispose();
            _panels = null;
            _windows?.Dispose();
            _windows = null;
            _feed?.BackToPlace(); // lane B610: the game's own pickups still show there
            _hudView?.Dispose();
            _hudView = null;
            _hudViewForWords = false;
            _worldLabels?.Dispose();
            _worldLabels = null;
            _lastMap = -1;
            _lastTurn = -1;
            _wasBattle = false;
            _readFirst = false;
            _wasClassic = null;
            _menus.Reset();
            _damage.Reset();
            _pickups.Clear();
            _outcome.Take(); // a battle cut off by mods going off starts the next one clean
            _ronsoValid = false;
            _ronso.Reset();
            _captureValid = false;
            _captures.Clear(_state);
            _captures.Reset();
            _region.Reset(_state);
            _state.ArenaJumpMap = 0;
            _wasPasswordEntry = false;
            _lastAirshipMask = int.MinValue;
            _lastAirshipCheatsAllowed = false;
            _state.PasswordEntry = false;
            _state.SceneBits = -1; // lane B599: the next mods to load start from what is read then
            _host.PollScene();
            ModPlace.Reset(_state, out _mapNamePlace); // lane B609: likewise; the place comes as place_changed(place, nil)
            _nextPlace = 0;
            _host.PollPlace();
            _state.Sensor = false;
            _state.NoOverkill = false;
            _state.MixMenu = false;
            _mixTable = null;
            _lastMixSeq = 0;
            _mixInvHash = 0;
            _mixInvVersion = 0;
            _lastMixInvVersion = 0;
            _mixInvValid = false;
            _mixInvCounts.Clear();
            _lastMixMenu = false;
            _lastMixCheats = false;
            Array.Clear(_scanned, 0, _scanned.Length);
            Debug.Log("ffx mods: off");
        }

        private int Running()
        {
            int n = 0;
            foreach (var m in _host.Mods) if (m.Running) n++;
            return n;
        }

        private void OnDestroy()
        {
            StopWatching();
            if (_feed != null) { _feed.Received -= OnPickup; _feed = null; }
            if (_host != null) { _host.UnloadAll(); _host.WaitNetEnd(500); } // lane B595: a link's Bye goes out before the process does
            _host?.Question.Dispose();
            FFXU.Runtime.UI.PauseView.SharedBattleRuns = FFXU.Runtime.UI.PauseView.LeaveSharedBattle = null; // lane B611
            _panels?.Dispose();
            _windows?.Dispose();
            _hudView?.Dispose();
            _worldLabels?.Dispose();
            if (Instance == this)
            {
                BattleHudView.EnemyOverdriveCoveredByMod = null;
                Instance = null;
            }
        }

        private static readonly string[] HpWindowIds = BuildHpWindowIds();
        private static string[] BuildHpWindowIds()
        {
            var ids = new string[BattleView.MaxBattlers + 1];
            for (int i = 0; i < ids.Length; i++) ids[i] = "hp" + i;
            return ids;
        }

        /// <summary>
        /// True when the bundled <c>encounters</c> mod currently displays a floating Overdrive bar for enemy
        /// <paramref name="battlerIndex"/>, so <see cref="BattleHudView"/> omits its fallback top-left gauge.
        /// Zero-allocation on every frame.
        /// </summary>
        private bool HasVisibleEnemyOverdriveWindow(int battlerIndex)
        {
            if (!_on || _host == null || (uint)battlerIndex >= (uint)HpWindowIds.Length) return false;
            if (_host.Claims.AnyClaim(battlerIndex, ModClaimKind.Od, out _, out _)) return true;
            if (_windows == null) return false;
            var mod = _host.Find("encounters");
            if (mod == null || !mod.Running) return false;
            string id = HpWindowIds[battlerIndex];
            var open = mod.OpenWindows;
            for (int i = 0; i < open.Count; i++)
            {
                var w = open[i];
                if (!string.Equals(w.Id, id, StringComparison.Ordinal)) continue;
                if (!_windows.IsShown(w)) return false;
                for (int k = 0; k < w.Count; k++)
                    if (string.Equals(w.Items[k].Id, "od", StringComparison.Ordinal)) return true;
                return false;
            }
            return false;
        }

        // ---- the state --------------------------------------------------------------------------------------------

        /// <summary>Lane B530: the eval server is installed, so the state reads an eval script may read run for it
        /// too (<see cref="ApiWanted"/>): an eval session runs with the mod loader off, so no running mod asks.
        /// Only the read path looks at this; the tick-time features stay with the running mods. False in every
        /// other run, so nothing extra is read there.</summary>
        internal bool EvalWanted { get; set; }

        /// <summary>Whether API <paramref name="api"/>'s state is read this frame: a running mod asks for it, or eval does.</summary>
        private bool ApiWanted(int api) => RunningApi(api) || EvalWanted;

        /// <summary>
        /// Lane B530 (lua-eval): refreshes <see cref="State"/> from the current snapshot even
        /// while the mod loader is off (<c>--no-mods</c> / automated runs), so an eval call
        /// reads the same state a mod would. Read-only cost only while eval is on.
        /// </summary>
        internal void ReadStateForEval()
        {
            if (GameHost.Instance is not { Started: true, Game: { } game } host || host.View.Current is not { } s) return;
            Read(game, s, Time.realtimeSinceStartupAsDouble);
        }

        /// <summary>Lane B530: a warp refusal for ffxu.dev.warp, or null when the jump was queued
        /// (the same pre-check the operations menu's Warp row uses).</summary>
        internal string RequestWarp(int map, int entrance)
        {
            if (GameHost.Instance?.Game is not { } game) return "the game is not running";
            string refusal = game.MapJumpRefusal(map, entrance);
            if (refusal != null) return refusal;
            return game.RequestMapJump(map, entrance) ? null : (game.LastError is { Length: > 0 } why ? why : "warp refused");
        }

        private void Read(FfxGame game, Snapshot s, double now)
        {
            var w = s.World;
            string level = w.Level ?? "";
            bool roomChanged = w.Map != _state.Map || !string.Equals(_state.Level, level, StringComparison.Ordinal);
            _state.Update = s.Update;
            _state.GameTime = s.GameTime;
            _state.Map = w.Map;
            _state.Level = level;
            _state.Speed = game.Speed;
            _state.Paused = game.IsPaused || w.Paused;
            _state.Battle = w.Battle;
            _state.AutoBattle = s.Boosters.AutoBattle;
            _state.Control = SceneHold.PlayerControl(w); // lane B444:
            _state.Scripted = s.Messages.Count > 0; // lane B524 review: messages up = a scripted scene (talk/chest/cutscene) a held scene (a recorded sphere) is the game's
            _state.Results = SceneHold.BattleResultsOpen(s); // lane B553: the battle results page (messages up, but a battle's tail)
            _state.Movie = Runtime.Media.MovieView.Instance is { IsActive: true };
            _state.Menu = SceneHold.ModMenu(Ui.Instance is { Pause: { Blocking: true } }, s.Menus.EscMenu,
                s.Menus.MainMask != 0 || s.SphereGrid.Open, _state.Results); // lane B553: the battle results page is not a menu
            if (roomChanged) _nextPlace = 0;
            MapName(game, w, now);
            Party(game, s);
            // API 2 (lane B91)
            _state.Entrance = w.Entrance;
            _state.RoomCode = w.Event ?? "";
            _state.Story = w.Story;
            _state.Gil = s.Save.Valid ? s.Save.Gil : 0;
            _state.PlayTime = s.Save.Valid ? s.Save.PlayTime : 0;
            // API 9 (lane B248): the Thunder Plains' dodge counters, read where its events run (the two plains and the
            // Agency's rooms); nowhere else does the game touch them
            if (w.Event != null && w.Event.StartsWith("ka/kami", StringComparison.Ordinal))
            {
                var lightning = game.Lightning();
                _state.LightningKnown = lightning.Known != 0;
                _state.LightningStrikes = lightning.Strikes;
                _state.LightningDodged = lightning.Dodged;
                _state.LightningBest = lightning.Best;
                _state.LightningStreak = lightning.Streak;
            }
            else if (_state.LightningKnown)
            {
                _state.LightningKnown = false;
                _state.LightningStrikes = _state.LightningDodged = _state.LightningBest = _state.LightningStreak = 0;
            }
            _state.Classic = Runtime.Looks.LiveLook.Classic;
            // API 10 (lane B270): Kimahri's party/battle status, learnt Ronso Rages and active enemies' Lancet commands
            _ronsoValid = game.Ronso(out var ronso, _ronsoRages, _ronsoEnemyRages);
            if (_ronsoValid)
            {
                _state.KimahriJoined = ronso.Joined != 0;
                _state.KimahriInBattle = ronso.InBattle != 0;
                int rn = Math.Min((int)ronso.RageCount, _ronsoRages.Length);
                var rl = _state.KimahriRages;
                for (int i = 0; i < rn; i++)
                {
                    int cmd = _ronsoRages[i];
                    if (i < rl.Count) rl[i] = cmd; else rl.Add(cmd);
                }
                if (rl.Count > rn) rl.RemoveRange(rn, rl.Count - rn);
            }
            else
            {
                _state.KimahriJoined = false;
                _state.KimahriInBattle = false;
                if (_state.KimahriRages.Count > 0) _state.KimahriRages.Clear();
            }
            // API 13 (lane B291): the arena's captures and list, the first three's Capture weapons, the enemies' fiends;
            // read only while a running mod asks for API 13
            CaptureRead(game);
            RegionRead(game);
            _state.BattleScene = w.Battle && ApiWanted(14) ? game.BattleScene() : 0u;
            // API 46 (lane B516): the Magic Urn battles' shared pick and outcome, read live only in the urn formations
            // while a running mod asks for API 46; nowhere else does an urn exist
            if (w.Battle && ApiWanted(46))
            {
                var urn = game.MagicUrn();
                _state.MagicUrnKnown = urn.Known != 0;
                _state.MagicUrnScene = urn.Scene;
                _state.MagicUrnPick = urn.Pick;
                _state.MagicUrnOutcome = urn.Outcome;
                _state.MagicUrnHitMask = urn.HitMask;
            }
            else if (_state.MagicUrnKnown || _state.MagicUrnScene != 0 || _state.MagicUrnPick != 0 || _state.MagicUrnOutcome != 0
                || _state.MagicUrnHitMask != 0)
            {
                _state.MagicUrnKnown = false;
                _state.MagicUrnScene = 0;
                _state.MagicUrnPick = 0;
                _state.MagicUrnOutcome = 0;
                _state.MagicUrnHitMask = 0;
            }
            Battlers(s);
            Motions(s);
            ModLeader.Read(_state, s, ApiWanted(59) ? game.PlayerGait() : -1, _leaderSpeed); // lane B599
            Scene(s);
        }

        ISceneActors IModSceneActors.SceneActors => GameHost.Instance is { Started: true, Game: { } game } ? game : null; // lane mp-scene-actors

        void IModFieldActors.FieldActors(List<ModActor> into) =>
            ModFieldActors.Read(GameHost.Instance is { Started: true } host ? host.View.Current : null, into);

        /// <summary>Lane B599 (API 59): what the player is in the middle of. Read with each update and again each frame:
        /// FFXU's own menu, a movie and the loading screen come and go while the game stands still.</summary>
        private void Scene(Snapshot s)
        {
            var w = s.World;
            bool menu = _state.Menu || SceneHold.GameMenu(s) || Ui.Instance is { NameEntry: { Open: true } };
            bool loading = ModScene.IsLoading(w, Runtime.Setup.LoadingScreen.Instance is { Shown: true });
            _state.SceneBits = ModScene.Bits(w.Battle, menu, _state.Movie, SceneHold.PlayerControl(w), _state.Scripted,
                _state.Results, loading, _state.HasLeader);
        }

        /// <summary>The place's name as the save screens and the map show it (asked four times a second at most).</summary>
        private void MapName(FfxGame game, World w, double now)
        {
            if (now < _nextPlace) return;
            _nextPlace = now + .25;
            string language = MessageView.LanguageCode(w.Language);
            if (language != _mapNameLanguage) { _placeNames.Clear(); _memberNames.Clear(); _mapNameLanguage = language; _mapNamePlace = int.MinValue; }
            ModPlace.Read(_state, ref _mapNamePlace, game.SavePlace, this); // lane B609: the index with its name
        }

        /// <summary>The front line: in battle the battlers' live HP and MP, else the save's.</summary>
        private void Party(FfxGame game, Snapshot s)
        {
            var save = s.Save;
            int n = 0;
            if (save.Valid)
                foreach (byte index in save.Frontline)
                {
                    if (index >= save.Members.Count) continue;
                    var member = save.Members[index];
                    var p = new ModPartyMember
                    {
                        Index = index, Name = MemberName(game, index, member.Name),
                        Hp = (int)member.Hp, MaxHp = (int)member.MaxHp, Mp = (int)member.Mp, MaxMp = (int)member.MaxMp,
                    };
                    if (s.World.Battle)
                        foreach (var b in s.Battlers)
                            if (b.Exists && b.Index == index) { p.Hp = b.Hp; p.MaxHp = b.MaxHp; p.Mp = b.Mp; p.MaxMp = b.MaxMp; break; }
                    if (n < _state.Party.Count) _state.Party[n] = p; else _state.Party.Add(p);
                    n++;
                }
            if (_state.Party.Count > n) _state.Party.RemoveRange(n, _state.Party.Count - n);
        }

        private string MemberName(FfxGame game, int index, byte[] bytes)
        {
            // The snapshot rebuilds the name array every update (same bytes, a new array). Matching the reference
            // re-decoded the name every update: DecodeText rents a 1024-byte buffer, 1120 B on the bench.
            if (_memberNames.TryGetValue(index, out var name) && _memberBytes.TryGetValue(index, out var was) && NameBytesSame(was, bytes))
                return name;
            name = bytes.Length == 0 ? "" : MessageView.Clean(game.DecodeText(bytes, _mapNameLanguage.Length == 0 ? "en" : _mapNameLanguage)).Trim();
            _memberNames[index] = name;
            var copy = new byte[bytes.Length];
            if (bytes.Length > 0) Buffer.BlockCopy(bytes, 0, copy, 0, bytes.Length);
            _memberBytes[index] = copy;
            return name;
        }

        /// <summary>Whether <paramref name="now"/> is the name bytes we kept (content, not the array's identity).</summary>
        public static bool NameBytesSame(byte[] kept, byte[] now)
        {
            if (kept == null || now == null || kept.Length != now.Length) return false;
            for (int i = 0; i < kept.Length; i++) if (kept[i] != now[i]) return false;
            return true;
        }

        // ---- API 2: battlers, events, windows, keys (lane B91) ------------------------------------------------------

        private readonly bool[] _scanned = new bool[BattleView.MaxBattlers + 1];
        private readonly ModDamageTracker _damage = new ModDamageTracker();
        private readonly List<(string Text, uint Count, byte Kind)> _pickups = new List<(string, uint, byte)>();
        private PickupFeed _feed;
        private bool? _wasClassic;
        private readonly BattleOutcome _outcome = new BattleOutcome();

        /// <summary>
        /// How the battle that is over went, for <c>battle_end</c>. A duel ends as the game's own win for both players:
        /// who won it, the duel says, as the player's team sees it (lane mp-duel-battle-ui).
        /// </summary>
        private string TakeOutcome()
        {
            string result = _outcome.Take(), duel = BattleSides.Outcome;
            Debug.Log("ffx mods: battle_end " + _outcome.Why + (duel == null ? "" : $"; a duel, {BattleSides.Result}: {duel}"));
            return duel ?? result;
        }
        private int _lastTurn = -1;

        /// <summary>The battlers taking part (lanes B91 and B92): the battle view's list (the active party, aeons
        /// included, and every foe, minions whose STAT_EXIST_FLAG +0xdd2 is clear among them, but never one the game
        /// won't let anyone aim at: lane B292, <see cref="BattlerInfo.NotTarget"/>), each with its name and
        /// letter, whether the open command can aim at it, its turn counter and statuses from the view, and its HP and MP
        /// from the snapshot; an enemy's HP only once Sensor or Scan has shown it. How the battle ends is read from the
        /// snapshot's existing battlers (<see cref="BattleOutcome"/>).</summary>
        private readonly SlotHolders _slots = new SlotHolders(); // lane B472

        private void Battlers(Snapshot s)
        {
            var list = _state.Battlers;
            if (!s.World.Battle)
            {
                if (list.Count > 0) list.Clear();
                _state.Turn = -1;
                _state.ActingActor = -1;
                _state.ActingCommand = -1;
                _state.BattleMenu = false;
                _state.BattleHelp = false;
                _state.Sensor = false;
                _state.NoOverkill = false;
                _slots.Reset(); // lane B472: a battle's slots are all new
                Array.Clear(_scanned, 0, _scanned.Length);
                return;
            }
            var data = BattleData.Shared;
            var text = data.Text ?? Ui.Instance?.GameText;
            var sensor = data.Sensor;
            _state.Sensor = sensor.PartySensor;
            _state.NoOverkill = sensor.NoOverkill;
            if (sensor.TargetScanned && (uint)sensor.TargetActor < (uint)_scanned.Length) _scanned[sensor.TargetActor] = true;
            if (sensor.ScanOpen && (uint)sensor.ScanActor < (uint)_scanned.Length) _scanned[sensor.ScanActor] = true;
            foreach (var b in s.Battlers)
                if (b.Exists) _outcome.Battler(b.Index, BattleSides.IsFoeOfViewer(b.Index), b.Dead || b.Hp <= 0);
            _outcome.EndUpdate(s.Menus.BattleEnd.Open);
            int n = 0;
            _slots.BeginUpdate(); // lane B472
            var v = data.View;
            _state.ActingActor = data.Available && v.InBattle && v.ActingActor != BattleView.NoActor ? v.ActingActor : -1;
            _state.ActingCommand = data.Available && v.InBattle && v.ActingCommand != 0xffff ? v.ActingCommand : -1;
            // (lane mp-duel-hud-and-autolife: the list and the pick stay as they were through a turn of another player's)
            bool chooses = BattleSides.PlayerChooses(s.Menus), picks = chooses && s.Menus.BattleTarget.Open;
            _state.BattleMenu = chooses;
            _state.BattleHelp = sensor.ShowHelp || (text != null && text.BattleStatus(s).Length != 0);
            int targetActor = picks && sensor.TargetActor != 0xff ? sensor.TargetActor : -1;
            uint targetMask = picks ? s.Menus.BattleTarget.Mask : 0u;
            if (data.Available && v.InBattle)
            {
                var target = s.Menus.BattleTarget;
                for (int i = 0; i < v.BattlerCount; i++)
                {
                    var info = v.Battlers[i];
                    if (!info.Listed) continue;
                    var mb = n < list.Count ? list[n] : default;
                    bool scanNow = ResolveScanned(info.HasStatusMask, info.Scanned, sensor.ScanOpen, sensor.ScanActor, info.Index, _scanned);
                    Fill(ref mb, s, text, sensor, info.Index, info.IsFoe, info.Dead, scanNow, info.Monster && info.SensorHidden);
                    mb.Ctb = info.Ctb; mb.Haste = info.Haste; mb.Slow = info.Slow;
                    mb.StatusMask = info.StatusMask; mb.HasStatusMask = info.HasStatusMask;
                    mb.DoomCounter = info.DoomCounter; mb.DoomStart = info.DoomCounterInit;
                    mb.HasStatusCounters = info.HasStatusCounters;
                    mb.StatusCountersLo = 0; mb.StatusCountersHi = 0;
                    if (info.HasStatusCounters)
                        for (int k = 0; k < BattlerInfo.StatusCounterCount; k++)
                            mb.SetStatusCounter(k, info.StatusCounters[k]);
                    mb.Limit = info.Limit; mb.LimitMax = info.LimitMax;
                    mb.LimitBar = EnemyLimitRules.ShouldShow(info, v.BattleActive, s.Effects.Magic);
                    mb.MonsterId = info.Monster ? info.Id : 0;
                    mb.Overkill = info.Monster && info.Overkill;
                    mb.OverkillThreshold = info.Monster && !sensor.NoOverkill ? info.OverkillThreshold : 0;
                    mb.OverkillLeft = info.Monster && !sensor.NoOverkill ? info.OverkillLeft : 0;
                    mb.Targeted = info.Index == targetActor || (picks && info.Index < 32 && (targetMask & (1u << info.Index)) != 0);
                    mb.Letter = data.Letter(info.Index);
                    mb.Targetable = v.BattleActive && (picks
                        ? TargetList.IsTargetable(v, target, s.Battlers, info.Index)
                        : !info.Dead);
                    if (info.Monster && data.AutoBattle.FindEnemy(info.Index, out var abEnemy))
                    {
                        mb.Flying = abEnemy.Flying;
                        mb.Armored = abEnemy.Armored;
                        mb.Stealable = abEnemy.Stealable;
                        mb.Chest = abEnemy.Chest;
                        mb.Evasion = (byte)abEnemy.Evasion;
                        mb.StealCount = (byte)abEnemy.StealCount;
                        mb.StealChance = (byte)abEnemy.StealChance;
                        mb.ElemWeak = abEnemy.ElemWeak;
                        mb.ElemAbsorb = abEnemy.ElemAbsorb;
                        mb.ElemImmune = abEnemy.ElemImmune;
                        mb.ElemHalf = abEnemy.ElemHalf;
                    }
                    else
                    {
                        mb.Flying = mb.Armored = mb.Stealable = mb.Chest = false;
                        mb.Evasion = mb.StealCount = mb.StealChance = 0;
                        mb.ElemWeak = mb.ElemAbsorb = mb.ElemImmune = mb.ElemHalf = 0;
                    }
                    if (n < list.Count) list[n] = mb; else list.Add(mb);
                    n++;
                }
            }
            else
            {
                // no battle view yet (or an older library): the snapshot's existing battlers
                foreach (var b in s.Battlers)
                {
                    if (!b.Exists) continue;
                    var mb = n < list.Count ? list[n] : default;
                    bool fallbackScanned = (uint)b.Index < (uint)_scanned.Length && _scanned[b.Index];
                    Fill(ref mb, s, text, sensor, b.Index, BattleSides.IsFoeOfViewer(b.Index), b.Dead, fallbackScanned, false);
                    mb.Ctb = b.Ctb; mb.Haste = mb.Slow = false; mb.Letter = ""; mb.Targetable = false;
                    mb.StatusMask = 0; mb.HasStatusMask = false; mb.Limit = 0; mb.LimitMax = 0; mb.LimitBar = false;
                    mb.DoomCounter = 0; mb.DoomStart = 0; mb.HasStatusCounters = false; mb.StatusCountersLo = 0; mb.StatusCountersHi = 0;
                    mb.MonsterId = 0; mb.Overkill = false; mb.OverkillThreshold = 0; mb.OverkillLeft = 0; mb.Targeted = false;
                    if (n < list.Count) list[n] = mb; else list.Add(mb);
                    n++;
                }
            }
            if (list.Count > n) list.RemoveRange(n, list.Count - n);
            // lane B472: another monster in an enemy slot (or a raised one) is a new target: the old one's floats go
            for (int i = 0; i < list.Count; i++)
                if (_slots.Note(list[i].Index, list[i].MonsterId, list[i].Dead)) _hudView?.BattlerReplaced(list[i].Index);
            _slots.EndUpdate();
            _state.Turn = v.ActingActor != BattleView.NoActor ? v.ActingActor : s.Menus.BattleWindow != 0 ? s.Menus.BattleCharacter : -1;
            for (int i = 0; i < list.Count; i++)
            {
                var mb = list[i];
                bool acting = mb.Index == _state.Turn;
                if (mb.Acting != acting) { mb.Acting = acting; list[i] = mb; }
            }
            if (DamageTrace.On && s.Update - _battleStartUpdate < DamageTrace.BattleStartUpdates)
            {
                var sb = new System.Text.StringBuilder(80 + list.Count * 56);
                sb.Append("rows u=").Append(s.Update).Append(" bu=").Append(s.Update - _battleStartUpdate)
                    .Append(" view=").Append(data.Available && v.InBattle ? "ready" : "fallback").Append(" active=").Append(v.BattleActive)
                    .Append(" n=").Append(list.Count);
                foreach (var mb in list)
                    sb.Append(" [i=").Append(mb.Index).Append(" hp=").Append(mb.Hp).Append('/').Append(mb.MaxHp).Append(" dead=").Append(mb.Dead ? 1 : 0)
                        .Append(" mid=").Append(mb.MonsterId).Append(" tgt=").Append(mb.Targetable ? 1 : 0).Append(']');
                DamageTrace.Log(sb.ToString());
            }
        }

        /// <summary>Resolves per-battler Scan status and keeps the fallback cache in sync, so a reinforcement in a
        /// reused monster slot resets <c>scanned</c> to <c>false</c> when live <c>StatusMask</c> clears <c>BitScan</c>.</summary>
        public static bool ResolveScanned(bool hasStatusMask, bool statusScanned, bool scanOpen, int scanActor, int index, bool[] scannedCache)
        {
            bool scanNow = hasStatusMask
                ? statusScanned || (scanOpen && scanActor == index)
                : (scannedCache != null && (uint)index < (uint)scannedCache.Length && scannedCache[index]);
            if (scannedCache != null && (uint)index < (uint)scannedCache.Length) scannedCache[index] = scanNow;
            return scanNow;
        }

        /// <summary>Whether <paramref name="enemy"/>'s Sensor-gated numbers (<c>hp</c>, <c>mp</c>, <c>overkill_threshold</c>,
        /// <c>overkill_left</c>) are visible: always for party, or for an enemy when Scan has shown it or party Sensor is
        /// active and the enemy is not hidden from Sensor (<c>+0x5b8</c> bit 3).</summary>
        public static bool IsRevealed(bool enemy, bool partySensor, bool sensorHidden, bool scanned) =>
            !enemy || (partySensor && !sensorHidden) || scanned;

        /// <summary>A battler's index, name, side, HP/MP (the snapshot's, by index) and whether its HP shows.</summary>
        private void Fill(ref ModBattler mb, Snapshot s, UiText text, SensorState sensor, int index, bool enemy, bool dead, bool scanned, bool sensorHidden)
        {
            mb.Index = index;
            mb.Name = text != null ? BattleData.Shared.Name(s, text, index) : "";
            mb.Enemy = enemy;
            mb.Dead = dead;
            mb.Hp = mb.MaxHp = mb.Mp = mb.MaxMp = 0;
            foreach (var b in s.Battlers)
                if (b.Index == index) { mb.Hp = b.Hp; mb.MaxHp = b.MaxHp; mb.Mp = b.Mp; mb.MaxMp = b.MaxMp; break; }
            mb.Scanned = scanned;
            // a duel's opponent is a party member: Sensor and Scan know nothing of it, and its gauges are on the screen
            mb.Revealed = IsRevealed(enemy && index >= BattlerInfo.FirstMonster, sensor.PartySensor, sensorHidden, scanned);
            int enemySlot = index - BattlerInfo.FirstMonster;
            mb.RonsoRage = _ronsoValid && enemy && (uint)enemySlot < (uint)_ronsoEnemyRages.Length ? _ronsoEnemyRages[enemySlot] : 0;
            int arena = _captureValid && enemy && (uint)enemySlot < (uint)_capture.EnemyArena.Length ? _capture.EnemyArena[enemySlot] : FfxGame.NoArenaFiend;
            if (arena < FfxGame.CaptureRows) { mb.ArenaId = arena; mb.Captures = _state.ArenaCaptures[arena]; }
            else { mb.ArenaId = -1; mb.Captures = 0; }
        }

        /// <summary>
        /// Lane B272: whether a battler's actor is actually drawn by the current camera (excluding actors hidden by
        /// FFX's battle camera, e.g. <c>Hidden: 0x12</c> or <c>Drawn: false</c>, while still allowing actors un-culled
        /// solely for FFXU's own camera or wider viewport frustum).
        /// </summary>
        public static bool IsBattlerActorVisible(Actor actor, int magic, bool ownCamera)
        {
            if (actor == null) return true;
            return GameStateView.Drawn(actor)
                || (ownCamera ? GameStateView.CulledByGameCamera(actor, magic)
                              : !GameStateView.LegacyGameFrustumCull && GameStateView.CulledByGameFrustum(actor, magic));
        }

        /// <summary>
        /// Lane B272: pure screen visibility test for a battler. Returns <paramref name="onScreen"/> and
        /// <paramref name="inFront"/> false whenever <paramref name="actorVisible"/> is false (hidden by the battle
        /// camera) or the head lies behind the camera. When drawn and in front, <paramref name="onScreen"/> is true iff
        /// the head, body, or the segment between them intersects the viewport <c>[0, 1] x [0, 1]</c>, so tall monsters
        /// standing on screen stay visible while off-screen enemies hide.
        /// </summary>
        public static void BattlerVisibility(
            bool actorVisible,
            bool hasHead, Vector3 headViewport,
            bool hasBody, Vector3 bodyViewport,
            out bool onScreen, out bool inFront, out float x, out float y)
        {
            onScreen = false;
            inFront = false;
            x = 0f;
            y = 0f;
            if (!actorVisible || !hasHead) return;
            if (headViewport.z <= 0f || !float.IsFinite(headViewport.x) || !float.IsFinite(headViewport.y)) return;
            inFront = true;
            x = headViewport.x;
            y = 1f - headViewport.y;
            if (InUnitBox(headViewport.x, headViewport.y)) { onScreen = true; return; }
            if (hasBody && bodyViewport.z > 0f && float.IsFinite(bodyViewport.x) && float.IsFinite(bodyViewport.y))
            {
                if (InUnitBox(bodyViewport.x, bodyViewport.y)
                    || SegmentHitsUnitBox(headViewport.x, headViewport.y, bodyViewport.x, bodyViewport.y))
                    onScreen = true;
            }
        }

        private static bool InUnitBox(float x, float y) => x >= 0f && x <= 1f && y >= 0f && y <= 1f;

        private static bool SegmentHitsUnitBox(float x0, float y0, float x1, float y1)
        {
            float dx = x1 - x0, dy = y1 - y0;
            float t0 = 0f, t1 = 1f;
            return Clip(-dx, x0, ref t0, ref t1)
                && Clip(dx, 1f - x0, ref t0, ref t1)
                && Clip(-dy, y0, ref t0, ref t1)
                && Clip(dy, 1f - y0, ref t0, ref t1);

            static bool Clip(float p, float q, ref float lo, ref float hi)
            {
                if (p == 0f) return q >= 0f;
                float r = q / p;
                if (p < 0f) { if (r > hi) return false; if (r > lo) lo = r; }
                else { if (r < lo) return false; if (r < hi) hi = r; }
                return true;
            }
        }

        /// <summary>Each frame in battle: where each battler's head is drawn on the screen (for windows that follow one;
        /// lane B146: the drawn point, <see cref="BattlerPoints.Head"/>, not the game's newest update's; lane B272:
        /// hidden battle-camera actors and off-screen enemies report <see cref="ModBattler.OnScreen"/> false).</summary>
        private void Screen2(Snapshot s)
        {
            // Lane B478: the kept places' clock, by real time (a long frame counts for a quarter second at most)
            if (_state.Paused) _placeClock.Hold(Time.realtimeSinceStartupAsDouble);
            else _placeClock.At(Time.realtimeSinceStartupAsDouble);
            BattlePlaceFrame(s.World.Battle, s.World.Map);
            var list = _state.Battlers;
            if (list.Count == 0) return;
            var cam = Ui.Camera;
            bool ownCamera = GameStateView.OwnCamera;
            int magic = s.Effects.Magic;
            var hostView = GameHost.Instance?.View;
            bool cut = hostView?.Cut ?? false;
            // Lane B402: the anchor runs on the drawn moment's game time, so ×4 is no jumpier than ×1 and a paused
            // game holds still (the head swing of a floating-part monster is a game-time motion).
            double drawnTime = hostView?.Previous is { } prevSnap && !cut
                ? prevSnap.GameTime + (s.GameTime - prevSnap.GameTime) * hostView.Alpha
                : s.GameTime;
            var battleView = BattleData.Shared.View;
            float pxW = cam != null ? Mathf.Max(1f, cam.pixelWidth) : 1920f;
            float pxH = cam != null ? Mathf.Max(1f, cam.pixelHeight) : 1080f;
            // Lane B452: the frame's time, kept with each place, for a word over a battler that has just left the screen
            double now = Time.realtimeSinceStartupAsDouble;
            Array.Clear(_smoothHeads, 0, _smoothHeads.Length);
            for (int i = 0; i < list.Count; i++)
            {
                var mb = list[i];
                bool on = false, front = false;
                float x = 0f, y = 0f, depth = 0f;
                if (cam != null)
                {
                    var actor = BattleHudView.ActorOf(s, mb.Index);
                    bool visible = IsBattlerActorVisible(actor, magic, ownCamera);
                    if (visible && BattlerPoints.Head(s, mb.Index, out var headAt))
                    {
                        var headVp = cam.WorldToViewportPoint(headAt);
                        depth = headVp.z;
                        bool hasBody = actor != null;
                        Vector3 bodyVp = default;
                        Vector3 bodyAt = default;
                        if (hasBody)
                        {
                            bodyAt = BattlerPoints.Legacy ? GameStateView.FieldPoint(actor.Position) : StateView3D.BodyPoint(actor);
                            if (BattlerPoints.Finite(bodyAt)) bodyVp = cam.WorldToViewportPoint(bodyAt);
                            else hasBody = false;
                        }
                        BattlerVisibility(true, true, headVp, hasBody, bodyVp, out on, out front, out x, out y);

                        // Lane B375: smoothed world+screen head anchor for overhead bars and badges (eliminates idle bone jitter)
                        if (on && (uint)mb.Index < (uint)_smoothHeads.Length)
                        {
                            var bInfo = battleView.Find(mb.Index);
                            float h = (bInfo != null && bInfo.HasHead) ? Mathf.Abs(bInfo.Feet - bInfo.HeadY) : 16f;
                            int idHash = (actor != null ? (actor.Slot << 16) ^ actor.Id : mb.Index) ^ (mb.MonsterId << 8);
                            // Lane B402: the body carries the anchor; the head's swing over it is held to a steady
                            // game-time envelope (floating parts, elements, bobbing fliers).
                            var smoothWorld = hasBody
                                ? _anchorSmoother.StepWorld(mb.Index, idHash, headAt, bodyAt, h, drawnTime, snap: false)
                                : _anchorSmoother.StepWorld(mb.Index, idHash, headAt, h, Time.unscaledDeltaTime, snap: false);
                            var smoothVp = cam.WorldToViewportPoint(smoothWorld);
                            if (smoothVp.z > 0f && float.IsFinite(smoothVp.x) && float.IsFinite(smoothVp.y))
                            {
                                var rawPx = new Vector2(smoothVp.x * pxW, (1f - smoothVp.y) * pxH);
                                var smPx = _anchorSmoother.StepScreen(mb.Index, rawPx, cut);
                                var head = new SmoothHeadCache
                                {
                                    Valid = true,
                                    X = smPx.x / pxW,
                                    Y = smPx.y / pxH,
                                    Depth = smoothVp.z > 0f ? smoothVp.z : 10f,
                                    HasBody = hasBody && bodyVp.z > 0f,
                                    BodyX = bodyVp.x,
                                    BodyY = bodyVp.y,
                                };
                                _smoothHeads[mb.Index] = head;
                                _lastHeads.Remember(mb.Index, _placeClock.At(now), head, mb.MonsterId);
                            }
                        }
                    }
                }
                if (!on && (uint)mb.Index < (uint)_smoothHeads.Length)
                    _anchorSmoother.ResetBattler(mb.Index);
                if (mb.OnScreen != on || mb.X != x || mb.Y != y || mb.InFront != front || mb.Depth != depth)
                {
                    mb.OnScreen = on; mb.X = x; mb.Y = y; mb.InFront = front; mb.Depth = depth; list[i] = mb;
                }
            }
        }

        /// <summary>Per game update: the API 2 events that come from the snapshot (turn, damage, room_enter).</summary>
        private void Events2(Snapshot s, long deltaUpdates)
        {
            if (_state.Turn != _lastTurn)
            {
                _lastTurn = _state.Turn;
                if (_state.Turn >= 0) _host.Fire(ModEvent.Turn, _state.Turn, NameOf(_state.Turn));
            }
            if (DamageTrace.On) TraceNumbers(s, deltaUpdates);
            _damage.BeginUpdate();
            if (_state.Battle)
                foreach (var num in s.Effects.Numbers)
                {
                    if (num.Age >= num.Life) continue;
                    int amount = num.Digits == 0 ? 0 : Math.Max(0, num.Value);
                    if (_damage.Observe(num.Battler, amount, num.Word, num.Colour, num.Age, deltaUpdates))
                    {
                        string kind = NumberKind(num.Word, num.Colour);
                        _host.Fire(ModEvent.Damage, num.Battler, amount, kind);
                        if (DamageTrace.On)
                            DamageTrace.Log($"damage who={num.Battler} amount={amount} kind={kind} age={num.Age} life={num.Life} du={deltaUpdates} bu={s.Update - _battleStartUpdate} u={s.Update}");
                    }
                }
            _damage.EndUpdate(_state.Battle, deltaUpdates); // lane B472: the start grace is counted in game updates
        }

        /// <summary>Lane B472 (<c>--trace-numbers</c>): the game's damage numbers of this update, as the mod events read them.</summary>
        private void TraceNumbers(Snapshot s, long deltaUpdates)
        {
            if (!_state.Battle) return;
            var numbers = s.Effects.Numbers;
            long bu = s.Update - _battleStartUpdate;
            if (bu >= DamageTrace.BattleStartUpdates && numbers.Count == _traceLastCount && (s.Update & 3) != 0) return;
            _traceLastCount = numbers.Count;
            var sb = new System.Text.StringBuilder(64 + numbers.Count * 48);
            sb.Append("numbers u=").Append(s.Update).Append(" bu=").Append(bu).Append(" du=").Append(deltaUpdates)
                .Append(" n=").Append(numbers.Count);
            foreach (var num in numbers)
                sb.Append(" [b=").Append(num.Battler).Append(" v=").Append(num.Value).Append(" dg=").Append(num.Digits)
                    .Append(" w=").Append(num.Word).Append(" c=").Append(num.Colour).Append(" age=").Append(num.Age)
                    .Append(" life=").Append(num.Life).Append(" dly=").Append(num.Delay).Append(']');
            _traceLast = sb.ToString();
            if (bu < DamageTrace.BattleStartUpdates || numbers.Count > 0) DamageTrace.Log(_traceLast);
        }

        private string NameOf(int index)
        {
            foreach (var b in _state.Battlers) if (b.Index == index) return b.Name ?? "";
            return "";
        }

        private static string NumberKind(byte word, byte colour) => word switch
        {
            0x3a => "mp", 0x3b => "miss", 0x3c => "immune", 0x3d => "overkill",
            _ => colour == 1 ? "heal" : "hp",
        };

        private void Look()
        {
            bool classic = Runtime.Looks.LiveLook.Classic;
            if (_wasClassic == classic) return;
            bool first = _wasClassic == null;
            _wasClassic = classic;
            _state.Classic = classic;
            if (!first) _host.Fire(ModEvent.LookChanged, classic ? "classic" : "remastered");
        }

        /// <summary>item_got: the pickups FFXU's feed claimed this frame (queued by its event, raised here).</summary>
        private void Pickups()
        {
            if (Ui.Instance?.Pickups is { } feed && !ReferenceEquals(feed, _feed))
            {
                if (_feed != null) _feed.Received -= OnPickup;
                _feed = feed;
                _feed.Received += OnPickup;
            }
            if (_pickups.Count == 0) return;
            foreach (var (text, count, kind) in _pickups)
                _host.Fire(ModEvent.ItemGot, text, count, kind switch { 0 => "gil", 2 => "item", 5 => "equipment", 10 => "key_item", _ => "other" });
            _pickups.Clear();
        }

        /// <summary>equip_mark_changed (lane B449): the marks set since the frame before, raised here from the store's queue.</summary>
        private void EquipMarks() => _host.FirePendingEquipMarks(FFXU.Runtime.EquipmentMarks.EquipmentMarksStore.Current);

        /// <summary>
        /// Whether a save is in play in <paramref name="snapshot"/>. A mod sets a mark only then: with no game, or
        /// on the title, the equipment table still holds the last game's gear.
        /// </summary>
        public static bool SaveLoaded(FFXU.Api.Snapshot? snapshot) =>
            snapshot != null && snapshot.Save.Valid
            && !FFXU.Runtime.EquipmentMarks.AutoSaleMarks.OnTitle(snapshot);

        /// <summary>Whether a save is in play this frame (<see cref="SaveLoaded"/>): <c>ffxu.equip_marks.set</c> needs one.</summary>
        private bool _saveLoaded;

        private byte[] _gearRecord;

        /// <summary>Lane B449: the piece in a g_Equipment slot for <c>ffxu.equip_marks.set</c>, read from the game now.</summary>
        public bool TryGetGear(int slot, out FFXU.Runtime.EquipmentMarks.GearIdentity gear)
        {
            gear = default;
            if (!_saveLoaded) return false;   // no save in play: the table holds the last game's gear
            if (slot < 0 || slot >= FFXU.Runtime.EquipmentMarks.GearIdentity.MaxSlots) return false;
            var game = GameHost.Instance?.Game;
            if (game == null) return false;
            _gearRecord ??= new byte[22];
            return game.EquipmentRecord(slot, _gearRecord)
                && (gear = new FFXU.Runtime.EquipmentMarks.GearIdentity((ushort)slot,
                    FFXU.Runtime.EquipmentMarks.GearFingerprint.FromTableRecord(_gearRecord))).Valid;
        }

        private void OnPickup(PickupClaim c, string text)
        {
            if (_on && _pickups.Count < 32) _pickups.Add((text ?? "", c.Count, c.Kind));
        }

        /// <summary>The mods' windows hide under the Esc and PC menus, in movies, on the map, the developer panel and a save
        /// screen (the game's own menus are the "menus" place; API 17 "password" windows stay up beside the airship password
        /// dialog while hiding on character/aeon rename; API 18 "sphere" windows stay up on the compilation sphere's own
        /// screen, where nothing else shows).</summary>
        private bool BaseWindowsHidden(Snapshot s) =>
            Ui.Instance is { Pause: { Blocking: true } } || _state.Movie || WindowsCovered(GameHost.Instance, s, _sphereOpen);

        /// <summary>The keys mods bound: a press raises that mod's <c>key</c> event (not while a menu or text field has
        /// the keys).</summary>
        private void BoundKeys()
        {
            var keys = ModKeys.Entries;
            if (keys.Count == 0 || Keyboard.current is not { } k || !k.anyKey.wasPressedThisFrame) return;
            if (!FfxuKeys.HotkeysFree(GameHost.Instance)) return;
            for (int i = 0; i < keys.Count; i++)
            {
                var e = keys[i];
                if ((int)e.Key < 1 || (int)e.Key > k.allKeys.Count) continue;
                if (!k[e.Key].wasPressedThisFrame || FfxuKeys.IsKeyBlocked(k, e.Key)) continue;
                // lane B610: over a window of the same mod with on_key the press goes there, once (Smarter Autobattle's panel
                // paused in both and so in neither)
                if (_windows != null && _windows.TakesKeysOf(e.ModId, e.Key)) continue;
                _host.BoundKey(e.ModId, e.Name);
                if (keys.Count <= i || keys[i] != e || ModKeys.QuestionHasKeys) break; // the handler reloaded or released keys, or asked
            }
        }

        private void HidePanels(Snapshot s)
        {
            if (_panels == null) return;
            bool hidden = _state.Menu || _state.Movie || Runtime.RoomMap.MapView.Active || StateOverlay.FullOpen
                || GameHost.Instance?.Game?.SaveScreen > 0 || Ui.Instance is { NameEntry: { Open: true } };
            _panels.Hide(hidden);
        }

        // ---- live reload ------------------------------------------------------------------------------------------

        private void Watch(string folder)
        {
            StopWatching();
            try
            {
                Directory.CreateDirectory(folder);
                _watcher = new FileSystemWatcher(folder) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size };
                _watcher.Changed += OnChanged;
                _watcher.Created += OnChanged;
                _watcher.Deleted += OnChanged;
                _watcher.Renamed += (o, e) => { OnChanged(o, e); Mark(e.OldFullPath); };
                _watcher.Error += (o, e) => { lock (_changedLock) _rescan = true; };
                _watcher.EnableRaisingEvents = true;
            }
            catch (Exception e) when (e is IOException || e is ArgumentException || e is UnauthorizedAccessException || e is PlatformNotSupportedException)
            {
                // inotify's watch limit, a folder we can't read: the poll still sees changes, every 2 s
                Debug.LogWarning($"ffx mods: no file watcher ({e.GetType().Name}: {e.Message}); polling every {PollEvery} s");
                _watcher = null;
            }
        }

        private void StopWatching()
        {
            if (_bundledWatcher != null) { _bundledWatcher.EnableRaisingEvents = false; _bundledWatcher.Dispose(); _bundledWatcher = null; }
            if (_watcher == null) return;
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
            _watcher = null;
        }

        private FileSystemWatcher _bundledWatcher;

        /// <summary>Lane B91: the bundled mods reload live too (a developer edits them in the player's StreamingAssets).</summary>
        private void WatchBundled(string folder)
        {
            try
            {
                _bundledWatcher = new FileSystemWatcher(folder) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size };
                _bundledWatcher.Changed += OnChanged;
                _bundledWatcher.Created += OnChanged;
                _bundledWatcher.Deleted += OnChanged;
                _bundledWatcher.Renamed += (o, e) => { OnChanged(o, e); Mark(e.OldFullPath); };
                _bundledWatcher.Error += (o, e) => { lock (_changedLock) _rescan = true; };
                _bundledWatcher.EnableRaisingEvents = true;
            }
            catch (Exception e) when (e is IOException || e is ArgumentException || e is UnauthorizedAccessException || e is PlatformNotSupportedException)
            {
                _bundledWatcher = null;
            }
        }

        // On the watcher's thread: only the mod's id is noted; the main thread reloads.
        private void OnChanged(object sender, FileSystemEventArgs e) => Mark(e.FullPath);

        private void Mark(string path)
        {
            string id = ModOf(path);
            if (id == null) return;
            lock (_changedLock) { _changed.Add(id); _changedAt = Stopwatch.GetTimestamp(); }
        }

        /// <summary>The mod folder a path is in (its first part under the mods folder), or null.</summary>
        private string ModOf(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            var roots = _host.Roots;
            for (int i = 0; i < roots.Count; i++)
                if (ModOf(path, roots[i]) is { } id) return id;
            return null;
        }

        private static string ModOf(string path, string folder)
        {
            if (string.IsNullOrEmpty(folder) || !path.StartsWith(folder, StringComparison.Ordinal)) return null;
            string rest = path.Substring(folder.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            int cut = rest.IndexOfAny(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar });
            string id = cut < 0 ? rest : rest.Substring(0, cut);
            return id.Length == 0 || id.StartsWith(".", StringComparison.Ordinal) ? null : id;
        }

        /// <summary>The poll: each mod folder's newest file time and file count (a change in either is a change).</summary>
        private void Stamp(string folder)
        {
            if (!Directory.Exists(folder)) return;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var dir in Directory.GetDirectories(folder))
            {
                string id = Path.GetFileName(dir);
                if (id.StartsWith(".", StringComparison.Ordinal)) continue;
                seen.Add(id);
                // an id in both roots belongs to the player's folder: the bundled copy's stamp would flap with it
                if (_host.RootOf(id) is { } owner && owner.TrimEnd(Path.DirectorySeparatorChar) != folder.TrimEnd(Path.DirectorySeparatorChar)) continue;
                long stamp = FolderStamp(dir);
                if (_stamps.TryGetValue(id, out long was) && was != stamp) lock (_changedLock) { _changed.Add(id); _changedAt = Stopwatch.GetTimestamp(); }
                if (!_stamps.ContainsKey(id) && _loaded && _host.Find(id) == null && _host.RootOf(id) != null) lock (_changedLock) { _changed.Add(id); _changedAt = Stopwatch.GetTimestamp(); }
                _stamps[id] = stamp;
            }
            foreach (var m in _host.Mods)
                if (!seen.Contains(m.Id) && Path.GetDirectoryName(m.Folder) == folder.TrimEnd(Path.DirectorySeparatorChar))
                    lock (_changedLock) { _changed.Add(m.Id); _changedAt = Stopwatch.GetTimestamp(); }
        }

        /// <summary>Order-independent hash of every file's relative path, size and write time under <paramref name="dir"/>,
        /// so the 2 s poll catches renames (e.g. mod.toml) and same-tick writes without following symlinked directories.</summary>
        public static long FolderStamp(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return 0;
            ulong mix = 0;
            long count = 0;
            try
            {
                var stack = new Stack<string>();
                stack.Push(dir);
                while (stack.Count > 0)
                {
                    string current = stack.Pop();
                    foreach (var f in Directory.EnumerateFiles(current))
                    {
                        count++;
                        var info = new FileInfo(f);
                        ulong h = 14695981039346656037UL;
                        int start = Math.Min(f.Length, dir.Length);
                        for (int i = start; i < f.Length; i++) h = (h ^ f[i]) * 1099511628211UL;
                        h = (h ^ (ulong)info.Length) * 1099511628211UL;
                        h = (h ^ (ulong)info.LastWriteTimeUtc.Ticks) * 1099511628211UL;
                        mix ^= h;
                    }
                    foreach (var sub in Directory.EnumerateDirectories(current))
                    {
                        if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue;
                        stack.Push(sub);
                    }
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            return (long)(mix ^ (ulong)count * 7919UL);
        }

        private void Reload(double now)
        {
            if (now >= _nextPoll)
            {
                _nextPoll = now + PollEvery;
                // The watcher sees edits as they happen. The walk (a FileInfo per file, about 25 KB) is only the
                // fallback for when inotify could not be started; walking anyway was the bench's leftover GC.
                if (_watcher == null) Stamp(_host.Folder);
                if (_host.Roots.Count > 1 && _bundledWatcher == null && Directory.Exists(_host.Roots[1])) Stamp(_host.Roots[1]);
            }
            _due.Clear();
            lock (_changedLock)
            {
                if (_rescan) { _rescan = false; foreach (var m in _host.Mods) _changed.Add(m.Id); }
                if (_changed.Count == 0) return;
                if ((Stopwatch.GetTimestamp() - _changedAt) / (double)Stopwatch.Frequency < Debounce) return;
                _due.AddRange(_changed);
                _changed.Clear();
            }
            _due.Sort(StringComparer.Ordinal);
            foreach (var id in _due)
            {
                string dir = Path.Combine(_host.RootOf(id) ?? _host.Folder, id);
                if (_host.Find(id) == null && !Directory.Exists(dir)) continue;
                if (!ModManifest.ValidId(id) && _host.Find(id) == null && !File.Exists(Path.Combine(dir, ModManifest.FileName))) continue;
                _stamps[id] = FolderStamp(dir);
                var m = _host.Reload(id);
                Reloads++;
                if (m == null) { _stamps.Remove(id); Debug.Log($"ffx mods: {id} removed"); }
                else Debug.Log($"ffx mods: {id} reloaded ({(m.Running ? "running" : m.Error.Length != 0 ? "error: " + m.Error : "off")})");
            }
        }

        /// <summary>The Mods page's Reload button: every mod, from disk.</summary>
        public void ReloadAll()
        {
            if (!_on) return;
            _host.LoadAll(_host.Folder, BundledFolder);
            _stamps.Clear();
            Stamp(_host.Folder);
            if (BundledFolder is { } b && Directory.Exists(b)) Stamp(b);
            Reloads++;
            Debug.Log($"ffx mods: reloaded all; {Running()} of {_host.Mods.Count} running");
        }

        // ---- IModServices ------------------------------------------------------------------------------------------

        public void Log(string modId, string text, bool error)
        {
            if (error) Debug.LogWarning($"[mod {modId}] {text}");
            else Debug.Log($"[mod {modId}] {text}");
            Logs.Add(modId + ": " + text);
            if (Logs.Count > 128) Logs.RemoveAt(0);
            // lane B396: Esc › Mods › Logs shows the last lines of every mod (its name, not its folder)
            ModLogBook.Add(modId, _host?.Find(modId)?.Name, text, error, DateTime.Now.Ticks);
        }

        public void Toast(string modId, string text, bool error)
        {
            Toasts.Add(text);
            if (Toasts.Count > 64) Toasts.RemoveAt(0);
            // lane B544: the host's toast for a mod it stopped is the one said after the stop (ModHost.Fail stops it
            // first), so the mod is not running now. It is said once, whole (ModStopToast.SayToast): in its own box
            // over the game while the Ui has one, since a battle covers the pickup feed and its row is one line, cut.
            bool stopped = error && _host?.Find(modId) is { Running: false };
            string overGame = stopped && _host?.ToastWhole(modId) is { Length: > 0 } wholeLine ? wholeLine : text;
            // lane B544 review: before the Ui exists (boot) a stop was said nowhere; hold it whole for its box
            // (Ui.SayHeldStop at build), never the feed's cut row. A running mod's toast is not held.
            if (Ui.Instance != null) Ui.Instance.SayModToast(error, stopped, text, overGame);
            else if (stopped) ModStopToast.Hold(overGame, Time.realtimeSinceStartupAsDouble);
            if (stopped) Debug.Log($"ffxu mods: {modId} is stopped; said over the game: {overGame}");
            // lane B290: the Esc menu covers the toasts; its Mods page shows the last one under its list, as it was said
            // before the pickup feed's one row cut it (lane B379: the note has the room)
            if (Ui.Instance is { Pause: { Blocking: true } })
            {
                string whole = _host != null ? _host.ToastWhole(modId) : "";
                ModActions.SetNote(whole.Length > 0 ? whole : text);
                // lane B422: the same, whole, in the mod's output box (ModOutputView)
                string said = _host != null ? _host.ToastOutput(modId) : "";
                ModActions.AddOutput(modId, said.Length > 0 ? said : text, error);
            }
        }

        public void SetPanel(string modId, string title, IReadOnlyList<string> lines)
        {
            if (title == null && _panels == null) return;
            _panels ??= new ModPanels();
            _order.Clear();
            foreach (var m in _host.Mods) _order.Add(m.Id);
            _panels.Set(modId, title, lines, _order);
        }

        public string BindKey(string modId, string modName, string name, string key, string label)
        {
            string refused = ModKeys.Bind(UserSettings.Current, modId, modName, name, key, label);
            // B464 review: a refused bind was silent, and a mod went on showing a key it did not have (the owner's
            // "[P] didn't work": the free camera had taken P). The line names who holds it.
            if (refused == null) Debug.Log($"ffx mods: {modId} bound {key} ({label})");
            else Debug.Log($"ffx mods: {modId}: key {key} for '{name}' not bound: {refused}");
            return refused;
        }

        public void ReleaseKeys(string modId) => ModKeys.Release(modId);

        public string ReadMonsterJson(int id)
        {
            if (!EditorReadContext(out string gameDir, out string lang)) return null;
            try { return FfxGame.EditorMonsterGet(gameDir, Folder, lang, id); }
            catch (Exception) { return null; }
        }

        public string ReadKernelJson(string table, int id, out string error)
        {
            error = null;
            if (!EditorReadContext(out string gameDir, out string lang)) { error = "the game folder is unknown"; return null; }
            try
            {
                var req = new Newtonsoft.Json.Linq.JObject { ["op"] = "kernel.values", ["table"] = table, ["id"] = id };
                return FfxGame.EditorCall(gameDir, Folder, lang, req);
            }
            catch (Exception e) { error = e.Message; return null; }
        }

        public string ReadMessage(string document, string key, out string error)
        {
            error = null;
            if (!EditorReadContext(out string gameDir, out string lang)) { error = "the game folder is unknown"; return null; }
            try
            {
                var req = new Newtonsoft.Json.Linq.JObject { ["op"] = "text.line", ["id"] = document, ["key"] = key };
                var answer = Newtonsoft.Json.Linq.JObject.Parse(FfxGame.EditorCall(gameDir, Folder, lang, req));
                string text = answer.Value<string>("text");
                if (text == null) error = $"{document} has no text at line {key}";
                return text;
            }
            catch (Exception e) { error = e.Message; return null; }
        }

        /// <summary>The game folder and the player's text language for the read-only editor ops (lane B138).</summary>
        private static bool EditorReadContext(out string gameDir, out string lang)
        {
            gameDir = GameHost.Instance?.GameDirectory ?? Paths.Game;
            lang = UserSettings.Effective().TextLanguage;
            if (string.IsNullOrWhiteSpace(lang))
                lang = GameHost.Instance?.View.Current is { } snap ? MessageView.LanguageCode(snap.World.Language) : "en";
            return !string.IsNullOrEmpty(gameDir);
        }

        public string RegisterFileOverride(string modId, string archivePath, string hostPath) =>
            FfxGame.ModOverrideFile(modId, archivePath, hostPath);

        public bool ClearFileOverride(string modId, string archivePath) =>
            FfxGame.ModClearOverride(modId, archivePath);

        public void ClearFileOverrides(string modId) =>
            FfxGame.ModClearOwnerOverrides(modId);

        // ---- API 6 (lane B172): motions, clip overrides, rig and sockets --------------------------------------------

        private readonly Dictionary<ushort, uint> _motions = new Dictionary<ushort, uint>();
        private readonly List<ushort> _motionGone = new List<ushort>();
        private int _motionStamp;
        private readonly Dictionary<ushort, int> _motionSeen = new Dictionary<ushort, int>();

        /// <summary>Each party member's and battler's motion, from the drawn character that stands for it.</summary>
        private void Motions(Snapshot s)
        {
            var pm = _state.PartyMotion;
            pm.Clear();
            foreach (var p in _state.Party) pm.Add(MotionOf(s.World.Battle ? BattleHudView.ActorOf(s, p.Index) : PartyActor(s, p.Index)));
            var bm = _state.BattlerMotion;
            bm.Clear();
            foreach (var b in _state.Battlers) bm.Add(MotionOf(BattleHudView.ActorOf(s, b.Index)));
        }

        private static Actor PartyActor(Snapshot s, int index)
        {
            foreach (var a in s.Actors)
                if (a.Kind == 0 && a.Id == index + 1 && a.Drawn) return a;
            return null;
        }

        private static ModMotion MotionOf(Actor a) => a == null ? default : new ModMotion
        {
            Has = true, Slot = a.Slot, Motion = a.Motion, Frame = a.MotionFrame, Speed = a.MotionSpeed,
            Done = (a.Flags & MotionBlendSelfTest.BlendDoneFlag) != 0,
        };

        /// <summary>API 6: <c>motion(slot, motion, frame)</c> once per drawn character whose motion changed this update
        /// (nothing is tracked while no mod handles it).</summary>
        private void MotionEvents(Snapshot s)
        {
            if (!_host.Handles(ModEvent.Motion)) { if (_motions.Count > 0) { _motions.Clear(); _motionSeen.Clear(); } return; }
            _motionStamp++;
            foreach (var a in s.Actors)
            {
                if (!a.Drawn) continue;
                _motionSeen[a.Slot] = _motionStamp;
                bool known = _motions.TryGetValue(a.Slot, out uint was);
                _motions[a.Slot] = a.Motion;
                if (known && was != a.Motion) _host.Fire(ModEvent.Motion, a.Slot, a.Motion, a.MotionFrame);
            }
            _motionGone.Clear();
            foreach (var kv in _motionSeen) if (kv.Value != _motionStamp) _motionGone.Add(kv.Key);
            foreach (var slot in _motionGone) { _motionSeen.Remove(slot); _motions.Remove(slot); }
        }

        public int RegisterClipOverride(string modId, ModClipRequest request, out string error)
        {
            string json;
            try { json = File.ReadAllText(request.Path); }
            catch (Exception e) { error = $"{Path.GetFileName(request.Path)}: {e.Message}"; return 0; }
            var clip = Runtime.Animation.AnimClip.Parse(json, Path.GetFileName(request.Path), out error);
            if (clip == null) { error = $"{Path.GetFileName(request.Path)}: {error}"; return 0; }
            int id = Runtime.Animation.ClipOverrides.Register(modId, request.Model, (ushort)request.Number, clip,
                request.Loop ?? clip.Loop, request.Blend, request.Mask, out error);
            if (id > 0) Debug.Log($"ffx mods: {modId} replaces {request.Model}:0x{request.Number:x4} with {clip.Name} "
                + $"({clip.Bones.Length} tracks, {clip.Frames} frames at {clip.Fps:0.#} fps)");
            return id;
        }

        public bool ClearClipOverride(string modId, int id) => Runtime.Animation.ClipOverrides.Clear(modId, id);

        public void ClearClipOverrides(string modId)
        {
            int n = Runtime.Animation.ClipOverrides.ClearOwner(modId);
            if (n > 0) Debug.Log($"ffx mods: {modId}'s {n} clip overrides cleared");
        }

        public bool ReadRig(string model, out IReadOnlyList<string> bones, out IReadOnlyList<string> sockets, out string kind, out string error)
        {
            bones = sockets = null; kind = null; error = null;
            var library = StateView3D.Instance?.Library;
            var map = Runtime.Animation.RigMaps.For(model, library?.Path("chr", model, quiet: true));
            if (map == null) { error = $"{model} has no rig map (is it imported?)"; return false; }
            var b = new List<string>(map.Bones.Length);
            foreach (var x in map.Bones) b.Add(x.Name);
            var so = new List<string>(map.Sockets.Length);
            foreach (var x in map.Sockets) so.Add(x.Name);
            bones = b; sockets = so; kind = map.Kind.ToString().ToLowerInvariant();
            return true;
        }

        public bool ReadSocket(int slot, string name, out ModSocket frame, out string error)
        {
            frame = default; error = null;
            var view = StateView3D.Instance?.RigView((ushort)slot);
            if (view == null) { error = $"no character in slot {slot}"; return false; }
            if (!view.SocketFrame(name, out var p, out var r)) { error = $"slot {slot} has no socket '{name}' (classic look, or not mapped)"; return false; }
            frame = new ModSocket { X = p.x, Y = p.y, Z = p.z, Qx = r.x, Qy = r.y, Qz = r.z, Qw = r.w };
            return true;
        }

        // ---- API 5 (lane B161): Remastered fire state and bounded tuning -------------------------------------------

        private struct FireTuningEntry
        {
            public string ModId;
            public float? Brightness;
            public float? Warmth;
            public bool? WeaponFire;
            public bool? BladeFire;
            public bool? GearFire;
            public Runtime.Looks.Fire.BladeFireStyle? BladeStyle; // lane B253
        }

        private readonly List<FireTuningEntry> _fireTunings = new List<FireTuningEntry>(4);

        // ---- API 7 (lane B180): the blitzball record behind the radar ----------------------------------------------

        public FFXU.Runtime.UI.Blitz.BlitzState ReadBlitzState() => Ui.Instance?.Blitz?.State;

        // ---- API 21 (lane B384): blitzball competition top scorers and half-time card sections ---------------------

        private string _blitzNameLang;
        private readonly string[] _blitzPlayerNames = new string[64];
        private readonly string[] _blitzTeamNames = new string[8];
        private readonly string[] _blitzTechNames = new string[64];
        private readonly byte[] _compScorersBuffer = new byte[FFXU.Runtime.UI.Blitz.BlitzScorers.WireBytes];
        private readonly FFXU.Runtime.UI.Blitz.BlitzScorers _compScorers = new FFXU.Runtime.UI.Blitz.BlitzScorers();

        public FFXU.Runtime.UI.Blitz.BlitzScorers ReadBlitzScorers()
        {
            var s = Ui.Instance?.Blitz?.Scorers;
            if (s != null && s.Active && Ui.Instance?.GameText is { } text)
                SyncBlitzNameCache(text.Language, s);
            return s;
        }

        public FFXU.Runtime.UI.Blitz.BlitzScorers ReadBlitzCompetitionScorers(byte competition)
        {
            if (GameHost.Instance is not { Started: true, Game: { } game }) return null;
            int n = game.BlitzCompetitionScorers(competition, _compScorersBuffer);
            if (n < FFXU.Runtime.UI.Blitz.BlitzScorers.WireBytes || !_compScorers.Decode(_compScorersBuffer, n) || !_compScorers.Active)
            {
                _compScorers.Clear();
                return null;
            }
            if (Ui.Instance?.GameText is { } text)
                SyncBlitzNameCache(text.Language, Ui.Instance?.Blitz?.Scorers);
            return _compScorers;
        }

        public string ResolveBlitzPlayerName(int playerId)
        {
            if (playerId < 0 || playerId >= _blitzPlayerNames.Length) return "#" + playerId;
            var text = Ui.Instance?.GameText;
            if (text?.Game == null) return "#" + playerId;
            SyncBlitzNameCache(text.Language, Ui.Instance?.Blitz?.Scorers);
            if (_blitzPlayerNames[playerId] is { Length: > 0 } cached) return cached;
            var bytes = text.Game.BlitzName(Interop.FfxGame.BlitzPlayers, playerId);
            string name = bytes != null ? MessageView.Clean(text.Raw(bytes)) : "";
            if (name.Length == 0)
            {
                string msg = ReadMessage("macro:macrodic", (Interop.FfxGame.BlitzPlayers - 19) + "." + playerId, out _);
                if (!string.IsNullOrEmpty(msg)) name = AirshipDestinationText.StripTags(msg).Trim();
            }
            if (name.Length > 0) _blitzPlayerNames[playerId] = name;
            return name.Length > 0 ? name : "#" + playerId;
        }

        public string ResolveBlitzTeamName(int teamId)
        {
            int slot = teamId == FFXU.Runtime.UI.Blitz.BlitzScorers.FreeAgentTeam ? 6 : teamId;
            if (slot < 0 || slot >= 7) return "";
            var text = Ui.Instance?.GameText;
            if (text?.Game == null) return "";
            SyncBlitzNameCache(text.Language, Ui.Instance?.Blitz?.Scorers);
            if (_blitzTeamNames[slot] is { Length: > 0 } cached) return cached;
            int entry = slot == 6 ? Interop.FfxGame.BlitzTeamFree : Interop.FfxGame.BlitzTeamBase + slot;
            var bytes = text.Game.BlitzName(Interop.FfxGame.BlitzTechs, entry);
            string name = bytes != null ? MessageView.Clean(text.Raw(bytes)) : "";
            if (name.Length == 0)
            {
                string msg = ReadMessage("macro:macrodic", (Interop.FfxGame.BlitzTechs - 19) + "." + entry, out _);
                if (!string.IsNullOrEmpty(msg)) name = AirshipDestinationText.StripTags(msg).Trim();
            }
            if (name.Length > 0) _blitzTeamNames[slot] = name;
            return name;
        }

        /// <summary>API 47 (lane B518): the game's name of blitzball tech <paramref name="techId"/> (1..60), or empty
        /// when no game is loaded or it has none. The same reader as the tech menu's and the tech copy's.</summary>
        public string ResolveBlitzTechName(int techId)
        {
            if (techId < 1 || techId > 60) return "";
            var text = Ui.Instance?.GameText;
            if (text?.Game == null) return "";
            SyncBlitzNameCache(text.Language, Ui.Instance?.Blitz?.Scorers);
            if (_blitzTechNames[techId] is { Length: > 0 } cached) return cached;
            var bytes = text.Game.BlitzName(Interop.FfxGame.BlitzTechs, techId);
            string name = bytes != null ? MessageView.Clean(text.Raw(bytes)) : "";
            if (name.Length == 0)
            {
                string msg = ReadMessage("macro:macrodic", (Interop.FfxGame.BlitzTechs - 19) + "." + techId, out _);
                if (!string.IsNullOrEmpty(msg)) name = AirshipDestinationText.StripTags(msg).Trim();
            }
            if (name.Length > 0) _blitzTechNames[techId] = name;
            return name;
        }

        private void SyncBlitzNameCache(string lang, FFXU.Runtime.UI.Blitz.BlitzScorers scorers)
        {
            if (string.Equals(_blitzNameLang, lang, StringComparison.Ordinal)) return;
            bool hadLang = _blitzNameLang != null;
            _blitzNameLang = lang;
            Array.Clear(_blitzPlayerNames, 0, _blitzPlayerNames.Length);
            Array.Clear(_blitzTeamNames, 0, _blitzTeamNames.Length);
            Array.Clear(_blitzTechNames, 0, _blitzTechNames.Length);
            if (hadLang) scorers?.BumpVersion();
        }

        public void SetBlitzCardSection(string modId, string sectionId, string title, string emptyText, bool standalone,
            IReadOnlyList<FFXU.Runtime.UI.Blitz.BlitzCardRow> rows)
        {
            Ui.Instance?.BlitzCards?.SetModSection(modId, sectionId, title, emptyText, standalone, rows);
        }

        public bool ClearBlitzCardSection(string modId, string sectionId)
        {
            return Ui.Instance?.BlitzCards?.ClearModSection(modId, sectionId) == true;
        }

        // ---- API 8 (lane B211): Triangle › Aeons, Customize and their tutorial ------------------------------------

        public FFXU.Runtime.UI.FieldMenu.ExtraMenusState ReadExtraMenusState() => Ui.Instance?.Field?.OpenExtraMenus;

        public ModFireState ReadFireState() => new ModFireState(
            Runtime.Looks.Fire.FireLook.On,
            Runtime.Looks.Fire.FireLook.WeaponFireOn,
            Runtime.Looks.Fire.FireLook.ActiveFires,
            Runtime.Looks.Fire.FireLook.ActiveWeaponFires,
            Runtime.Looks.Fire.FireLook.BrightnessScale,
            Runtime.Looks.Fire.FireLook.WarmthScale,
            Runtime.Looks.Fire.FireLook.BladeFireEnabled,
            Runtime.Looks.Fire.FireLook.GearFireEnabled,
            Runtime.Looks.Fire.FireLook.BladeStyle == Runtime.Looks.Fire.BladeFireStyle.Plumes ? "plumes" : "sheet");

        public string SetFireTuning(string modId, float? brightness, float? warmth, bool? weaponFire, bool? bladeFire = null, bool? gearFire = null,
            string bladeStyle = null)
        {
            for (int i = 0; i < _fireTunings.Count; i++)
            {
                if (string.Equals(_fireTunings[i].ModId, modId, StringComparison.Ordinal))
                {
                    _fireTunings.RemoveAt(i);
                    break;
                }
            }
            _fireTunings.Add(new FireTuningEntry
            {
                ModId = modId,
                Brightness = brightness,
                Warmth = warmth,
                WeaponFire = weaponFire,
                BladeFire = bladeFire,
                GearFire = gearFire,
                BladeStyle = Runtime.Looks.Fire.FireLook.ParseStyle(bladeStyle),
            });
            ApplyFireTunings();
            return null;
        }

        public void ClearFireTuning(string modId)
        {
            bool removed = false;
            for (int i = _fireTunings.Count - 1; i >= 0; i--)
            {
                if (string.Equals(_fireTunings[i].ModId, modId, StringComparison.Ordinal))
                {
                    _fireTunings.RemoveAt(i);
                    removed = true;
                }
            }
            if (removed) ApplyFireTunings();
        }

        private void ApplyFireTunings()
        {
            Runtime.Looks.Fire.FireLook.ResetTuning();
            for (int i = 0; i < _fireTunings.Count; i++)
            {
                var t = _fireTunings[i];
                if (t.Brightness.HasValue) Runtime.Looks.Fire.FireLook.BrightnessScale = t.Brightness.Value;
                if (t.Warmth.HasValue) Runtime.Looks.Fire.FireLook.WarmthScale = t.Warmth.Value;
                if (t.WeaponFire.HasValue) Runtime.Looks.Fire.FireLook.WeaponFireEnabled = t.WeaponFire.Value;
                if (t.BladeFire.HasValue) Runtime.Looks.Fire.FireLook.BladeFireEnabled = t.BladeFire.Value;
                if (t.GearFire.HasValue) Runtime.Looks.Fire.FireLook.GearFireEnabled = t.GearFire.Value;
                if (t.BladeStyle.HasValue) Runtime.Looks.Fire.FireLook.BladeStyle = t.BladeStyle.Value;
            }
        }

        public string RequestSpeed(double speed)
        {
            if (GameHost.Instance?.Game is not { } game) return "the game is not running";
            if (double.IsNaN(speed) || double.IsInfinity(speed) || speed < UserSettings.MinSpeed || speed > UserSettings.MaxSpeed)
                return UserSettings.SpeedRangeNotice;
            int index = UserSettings.SpeedIndex(speed);
            double chosen = UserSettings.Speeds[index];
            game.SetSpeed(chosen);
            // as the speed keys do: the Game page shows it and it is saved; a running cutscene skip leaves it (lane B215)
            if (Ui.Instance?.Pause?.Options is { } options) options.SetSpeed(chosen);
            Ui.Instance?.Pause?.NoteHandPickedSpeed();
            return null;
        }

        private readonly Dictionary<object, PauseHolds.Owner> _pauseOwners = new Dictionary<object, PauseHolds.Owner>();

        public string RequestPause(object owner, bool on)
        {
            if (GameHost.Instance is not { Started: true } host) return "the game is not running";
            if (!on)
            {
                if (!_pauseOwners.TryGetValue(owner, out var held)) return null;
                host.HoldPause(held, false, out bool releaseRefused);
                if (!releaseRefused) _pauseOwners.Remove(owner);
                return releaseRefused ? (host.Game?.LastError is { Length: > 0 } why ? why : "the game refused") : null;
            }
            if (!_pauseOwners.TryGetValue(owner, out var token))
                _pauseOwners[owner] = token = new PauseHolds.Owner(owner is ModHost.Mod mod ? "mod " + mod.Id : owner is LuaEvalServer ? "lua-eval" : "mod");
            host.HoldPause(token, true, out bool refused);
            if (refused)
            {
                _pauseOwners.Remove(owner);
                return host.Game?.LastError is { Length: > 0 } why ? why : "the game refused";
            }
            return null;
        }

        public string RequestQuickSave()
        {
            if (GameHost.Instance?.Game is not { } game || Ui.Instance is not { } ui) return "the game is not running";
            if (!UserSettings.Current.AnywhereSaves) return "Save anywhere is off";
            if (ui.SaveBusy) return "a save or load is already in progress";
            // lane B546 review: the same movie test as F6 (Ui.MovieOnScreen): a mod must not save under a movie's picture
            string reason = Runtime.Saves.SaveRules.SaveReason(game.SaveAvailability,
                Media.MovieView.Instance is { PictureVisible: true });

            if (reason.Length != 0) return reason;
            ui.SaveHere(game);
            return null;
        }

        // ---- API 12: Mods-page actions and cheats (lane B290) -------------------------------------------------------

        private readonly List<ModHost.Mod> _actionMods = new List<ModHost.Mod>();
        private readonly List<ModMember> _members = new List<ModMember>();

        /// <summary>Hands the running mods' actions to the Esc menu's Mods page (<see cref="ModActions"/>); only when
        /// they changed.</summary>
        private void PublishActions()
        {
            _actionsVersion = _host.ActionsVersion;
            _actionsHostVersion = _host.Version;
            bool cheatsAllowed = CheatsAllowed;
            _actionsCheatsAllowed = cheatsAllowed;
            _host.ActionMods(_actionMods);
            var groups = new List<ModActionGroup>(_actionMods.Count);
            foreach (var m in _actionMods)
            {
                var g = new ModActionGroup { ModId = m.Id, Name = m.Name };
                foreach (var s in m.Sections)
                    g.Sections.Add(new ModActionSection { Id = s.Id, Label = s.Label, Description = s.Description, Collapsed = s.Collapsed, Locked = s.RequiresCheats && !cheatsAllowed });
                foreach (var a in m.Actions)
                {
                    string modId = m.Id, actionId = a.Id;
                    var item = new ModAction
                    {
                        Id = a.Id,
                        Label = a.Label,
                        Description = a.Description,
                        SectionId = a.SectionId,
                        Toggle = a.Toggle,
                        Checked = a.Checked,
                        Run = a.Buttons.Count == 0 ? (Func<string>)(() => WhyNot(modId, () => _host.RunAction(modId, actionId))) : null,
                    };
                    foreach (var b in a.Buttons)
                    {
                        string buttonId = b.Id;
                        item.Buttons.Add(new ModActionButton
                        {
                            Id = b.Id,
                            Label = b.Label,
                            Description = b.Description,
                            Run = () => WhyNot(modId, () => _host.RunActionButton(modId, actionId, buttonId)),
                        });
                    }
                    g.Actions.Add(item);
                }
                groups.Add(g);
            }
            ModActions.Set(groups);
            PublishPageActions(cheatsAllowed);
        }

        private readonly List<ModHost.Mod> _pageActionMods = new List<ModHost.Mod>();

        /// <summary>Lane B431: hands the running mods' Triangle › Abilities actions to the page
        /// (<see cref="AbilityPageActions"/>), with the cheats switch as it is now.</summary>
        private void PublishPageActions(bool cheatsAllowed)
        {
            _host.PageActionMods(_pageActionMods);
            var actions = new List<AbilityPageAction>(_pageActionMods.Count);
            foreach (var m in _pageActionMods)
            {
                var a = m.AbilityPageAction;
                string modId = m.Id;
                actions.Add(new AbilityPageAction
                {
                    ModId = modId,
                    ModName = m.Name,
                    Label = a.Label,
                    Description = a.Description,
                    Cheats = a.Cheats,
                    Check = (chr, cmd) => _host.CheckAbility(chr, cmd),
                    Run = sel => _host.RunPageAction(modId, sel),
                });
            }
            AbilityPageActions.Set(actions, cheatsAllowed);
        }

        /// <summary>
        /// What a Mods-page action gives the page (<see cref="ModAction.Run"/>): why the host had nothing to run, else
        /// the whole reason of the cheat the action asked for and was refused. The note under the page's list wraps and
        /// has room for it, where the toast says the reason short (B370's review).
        /// </summary>
        private string WhyNot(string modId, Func<string> run) => run() ?? _host.RefusedCheat(modId);

        /// <summary>Settings › Mods › Allow cheat mods, or <c>--allow-cheat-mods</c> for this run.</summary>
        public bool CheatsAllowed => UserSettings.Current.AllowCheatMods || GameSettings.Flag("allow-cheat-mods");

        /// <summary>API 56 (lane B595): Settings › Mods › Allow network mods, or <c>--allow-network-mods</c> for this run.</summary>
        public bool NetworkModsAllowed => UserSettings.Current.AllowNetworkMods || GameSettings.Flag("allow-network-mods");

        /// <summary>Whether nobody plays this run, so that it may reach no relay but one of its own on this machine: a run
        /// that ends itself, a developer save, a batch run, a run that takes pictures or times something. Wider than
        /// <see cref="UserSettings.Automated"/>, because a relay is built in.</summary>
        internal static bool NetRunAutomated(bool batch, string[] args, int devsave) =>
            batch || Runtime.Setup.LoadingScreen.IsAutomated(args, devsave);
        private static bool NetAutomated => _netAutomated ??= NetRunAutomated(Application.isBatchMode, Environment.GetCommandLineArgs(), GameSettings.Int("devsave", 0));
        private static bool? _netAutomated;

        /// <summary>API 56 (lane B595): the relay this run may reach (<see cref="Net.NetGate"/>), or null with why.</summary>
        public Net.NetAddress NetRelay(out string why) =>
            Net.NetGate.Target(Net.NetGate.FlagValue(GameSettings.Arg("net-relay"), GameSettings.Flag("net-relay")), UserSettings.Current.NetworkRelay, NetAutomated, out why);

        /// <summary>API 63 (lane B614): the game's own switches for random battles, as they stand now.</summary>
        public ModEncounterSwitches Encounters()
        {
            if (GameHost.Instance is not { Started: true, Game: { } game } || !game.TryEncounters(out var s)) return default;
            return new ModEncounterSwitches
            {
                Valid = true, Game = s.GameOn != 0, Gear = s.GearOn != 0, Mode = (int)s.Mode,
                Held = s.Held, Label = s.Label, Left = s.LeftMs / 1000.0,
            };
        }

        /// <summary>API 63 (lane B614): a room's random battles, from the game's own tables.</summary>
        public FfxGame.EncounterZone EncounterZone(int room, out string why)
        {
            why = null;
            return GameHost.Instance is { Started: true, Game: { } game } ? game.EncounterZoneOf(room, out why) : null;
        }

        /// <summary>API 63 (lane B614): takes the player to a room, natively checked. Null when asked for, else why not.</summary>
        public string FieldWarp(int room, int entrance) =>
            GameHost.Instance is { Started: true, Game: { } game } ? game.FieldWarp(room, entrance) : "the game is not running";

        /// <summary>API 63 (lane B614): what the running mods want of random battles, for the next frames.</summary>
        public void WantEncounters(bool off, bool hold) =>
            GameHost.Instance?.Game?.WantEncounters((off ? FfxGame.EncountersOff : 0) | (hold ? FfxGame.EncountersHold : 0));

        /// <summary>API 61 (lane B611): what of FFXU itself changes battles now, or null.</summary>
        public string BattleChanger()
        {
            // the game's own auto-battle (F4) is none: it chooses in the menu, as the player does, and is told as they are
            if (GameHost.Instance?.View?.Current is { Boosters: { Powerup: true } }) return "Supercharge is on";
            return ModHost.FileModConflict(FfxGame.FileModsSummary());
        }

        /// <summary>API 61 (lane B611): the game as a shared battle needs it, or null while none runs.</summary>
        public IBattleSyncGame BattleGame
        {
            get
            {
                if (GameHost.Instance is not { Started: true, Game: { } game }) return null;
                return _battleGame = _battleGame is { } known && ReferenceEquals(known.Game, game) ? known : new BattleSyncGame(game);
            }
        }
        private BattleSyncGame _battleGame;

        /// <summary>API 54 (lane B580): queues clearing the party's eternal Auto-Life in battle.</summary>
        public bool ClearPartyEternalAutolife(out string error)
        {
            error = "";
            if (GameHost.Instance is not { Started: true, Game: { } game }) { error = "the game is not running"; return false; }
            if (game.ClearPartyEternalAutolife()) return true;
            error = game.LastError;
            return false;
        }

        public long GrantAp(uint mask, uint amount, out string error)
        {
            error = "";
            if (GameHost.Instance is not { Started: true, Game: { } game }) { error = "the game is not running"; return 0; }
            long ticket = game.GrantAp(mask, amount);
            if (ticket <= 0) error = game.LastError;
            return ticket;
        }

        public int GrantApResult(long ticket, out string json)
        {
            json = "";
            if (GameHost.Instance?.Game is not { } game) return -1;
            switch (game.GrantApResult(ticket, out json))
            {
                case FfxGame.GrantState.Pending: return 0;
                case FfxGame.GrantState.Done: return 1;
                default: return -1;
            }
        }

        public long GrantItems(uint[] itemIds, uint[] amounts, out string error)
        {
            error = "";
            if (GameHost.Instance is not { Started: true, Game: { } game }) { error = "the game is not running"; return 0; }
            long ticket = game.GrantItems(itemIds, amounts);
            if (ticket <= 0) error = game.LastError;
            return ticket;
        }

        // ---- API 26: save editor (lane B416) ------------------------------------------------------------------------

        public bool SaveEditorState(string section, out string json)
        {
            json = "";
            if (GameHost.Instance is not { Started: true, Game: { } game }) return false;
            return game.SaveEditorState(section, out json);
        }

        public long SaveEditorApply(string requestJson, out string error)
        {
            error = "";
            if (GameHost.Instance is not { Started: true, Game: { } game }) { error = "the game is not running"; return 0; }
            long ticket = game.SaveEditorApply(requestJson);
            if (ticket <= 0) error = game.LastError;
            return ticket;
        }

        public int SaveEditorResult(long ticket, out string json)
        {
            json = "";
            if (GameHost.Instance?.Game is not { } game) return -1;
            switch (game.SaveEditorResult(ticket, out json))
            {
                case FfxGame.GrantState.Pending: return 0;
                case FfxGame.GrantState.Done: return 1;
                default: return -1;
            }
        }

        // ---- API 30: ability curator (lane B431) ----------------------------------------------------------------------

        public bool AbilityCuratorState(string section, out string json)
        {
            json = "";
            if (GameHost.Instance is not { Started: true, Game: { } game }) return false;
            return game.AbilityCuratorState(section, out json);
        }

        public long AbilityCuratorApply(string requestJson, out string error)
        {
            error = "";
            if (GameHost.Instance is not { Started: true, Game: { } game }) { error = "the game is not running"; return 0; }
            long ticket = game.AbilityCuratorApply(requestJson);
            if (ticket <= 0) error = game.LastError;
            return ticket;
        }

        public int AbilityCuratorResult(long ticket, out string json)
        {
            json = "";
            if (GameHost.Instance?.Game is not { } game) return -1;
            switch (game.AbilityCuratorResult(ticket, out json))
            {
                case FfxGame.GrantState.Pending: return 0;
                case FfxGame.GrantState.Done: return 1;
                default: return -1;
            }
        }

        public int AbilityCuratorKeep(string keepJson, out string error)
        {
            error = "";
            if (GameHost.Instance is not { Started: true, Game: { } game }) { error = "the game is not running"; return -1; }
            int kept = game.AbilityCuratorKeep(keepJson);
            if (kept < 0) error = string.IsNullOrEmpty(game.LastError) ? "the game refused the list" : game.LastError;
            return kept;
        }

        public int GrantItemsResult(long ticket, out string json)
        {
            json = "";
            if (GameHost.Instance?.Game is not { } game) return -1;
            switch (game.GrantItemsResult(ticket, out json))
            {
                case FfxGame.GrantState.Pending: return 0;
                case FfxGame.GrantState.Done: return 1;
                default: return -1;
            }
        }

        // ---- API 27 (lane B399): the game's place names by index -------------------------------------------------------

        public string PlaceLanguage => _mapNameLanguage.Length > 0 ? _mapNameLanguage : "en";

        /// <summary>Shares <see cref="MapName"/>'s cache, which a language change clears.</summary>
        public string PlaceName(int index)
        {
            if (GameHost.Instance is not { Started: true, Game: { } game }) return null;
            if (index <= 0) return "";
            // before the first MapName pass the language is not known yet: answer in English, uncached
            if (_mapNameLanguage.Length == 0) return MessageView.Clean(game.PlaceName(index, "en") ?? "").Trim();
            if (!_placeNames.TryGetValue(index, out var name))
                _placeNames[index] = name = MessageView.Clean(game.PlaceName(index, _mapNameLanguage) ?? "").Trim();
            return name;
        }

        /// <summary>The game's name of item <paramref name="itemId"/> in the game's text and the player's language
        /// (the grant toasts, and <c>ffxu.data.item_name</c>); empty with no game running or no such item.</summary>
        public string ItemName(uint itemId)
        {
            if (GameHost.Instance is not { Started: true, Game: { } game }) return "";
            // the game's text language: the one the map read settled on, else the snapshot's (the read runs four
            // times a second at most, so a call before its first run still asks in the right one)
            string lang = _mapNameLanguage.Length > 0 ? _mapNameLanguage
                : GameHost.Instance.View.Current is { } snap ? MessageView.LanguageCode(snap.World.Language) : "en";
            string raw = game.KernelName((int)itemId, lang);
            return string.IsNullOrEmpty(raw) ? "" : MessageView.Clean(raw).Trim();
        }

        /// <summary>The game's name of gear <paramref name="record"/> (name | character &lt;&lt; 16 | kana &lt;&lt; 24)
        /// in the player's language (API 43, lane B499: the save editor's gear list and toasts); empty with no game
        /// running or no such record. The same lookup the equipment UI makes (<see cref="FfxGame.WeaponName"/>).</summary>
        public string GearName(long record)
        {
            if (record < 0 || GameHost.Instance is not { Started: true, Game: { } game }) return "";
            string lang = _mapNameLanguage.Length > 0 ? _mapNameLanguage
                : GameHost.Instance.View.Current is { } snap ? MessageView.LanguageCode(snap.World.Language) : "en";
            string raw = game.WeaponName(record, lang);
            return string.IsNullOrEmpty(raw) ? "" : MessageView.Clean(raw).Trim();
        }

        // ---- API 31 (lane B432): Smarter Autobattle runtime bridge --------------------------------------------------

        private bool? _lastAutoBattleOn;
        private uint _lastAutoBattleTurnSeq;
        private bool? _autoBattleWanted;
        private int _abFetchFrame = -1;

        private void AutoBattleEvents()
        {
            SyncAutoBattleWanted();
            if (!RunningApi(31)) return;
            bool on = _state.AutoBattle;
            if (_lastAutoBattleOn != on)
            {
                _lastAutoBattleOn = on;
                _host.FireAutoBattleChanged(on);
                if (!on) _lastAutoBattleTurnSeq = 0;
            }
            if (!_state.Battle)
            {
                _lastAutoBattleTurnSeq = 0;
                // Build 208: the flag was only ever set in a battle, so after one fought with F4 on it stayed true in the
                // field and every game update went on fetching the record (and failing with it, see FfxGame.Battle.cs).
                BattleData.AutoBattleWanted = false;
                return;
            }
            // BattleData fetches the record only in frames that need it: with F4 off and nobody holding the
            // takeover that is one static bool check (no native call, no bytes).
            BattleData.AutoBattleWanted = on || _host.AutoBattleOwner != null;
            var ab = BattleData.Shared.AutoBattle;
            // The owner's takeover was lost natively (a new game core after a Load): take it again.
            if (_host.AutoBattleOwner != null && ab.Fetched && !ab.OverrideActive
                && GameHost.Instance is { Started: true, Game: { } again } && again.SetAutoBattleOverride(true))
                _lastAutoBattleTurnSeq = 0;
            if (on && ab.InBattle && ab.TurnReady && ab.TurnSeq != 0 && ab.TurnSeq != _lastAutoBattleTurnSeq)
            {
                _lastAutoBattleTurnSeq = ab.TurnSeq;
                _host.FireAutoBattleTurn(ab.TurnSeq, ab.Actor);
            }
        }

        public AutoBattleState ReadAutoBattleState()
        {
            if (GameHost.Instance is not { Started: true }) return null;
            // F4 off and nobody took over: no frame fetches the record, so fetch it here (once a frame at most).
            if (!_state.AutoBattle && _host.AutoBattleOwner == null && _abFetchFrame != Time.frameCount)
            {
                _abFetchFrame = Time.frameCount;
                BattleData.Shared.RefreshAutoBattleState(GameHost.Instance.Game);
            }
            return BattleData.Shared.AutoBattle;
        }

        public string ResolveCommandName(int id)
        {
            if (GameHost.Instance is not { Started: true, Game: { } game }) return "";
            var text = BattleData.Shared.Text ?? Ui.Instance?.GameText;
            if (text != null)
            {
                string k = text.Kernel(id);
                if (!string.IsNullOrEmpty(k)) return k;
            }
            string lang = _mapNameLanguage.Length > 0 ? _mapNameLanguage : "en";
            string raw = game.KernelName(id, lang);
            return string.IsNullOrEmpty(raw) ? "" : MessageView.Clean(raw).Trim();
        }

        public bool SetAutoBattleOverride(bool on)
        {
            if (GameHost.Instance is not { Started: true, Game: { } game }) return !on;
            return game.SetAutoBattleOverride(on);
        }

        public bool SubmitAutoBattle(uint turnSeq, int actor, int mode, int parentId, int cmdId, int targetActor)
        {
            if (GameHost.Instance is not { Started: true, Game: { } game }) return false;
            return game.SubmitAutoBattle(turnSeq, actor, mode, parentId, cmdId, targetActor);
        }

        /// <summary>API 31: the takeover changed hands (taken, released, reloaded, stopped): a turn that is open
        /// now is announced again, so a new owner is never left with a battle waiting on nobody.</summary>
        public void AutoBattleOwnerChanged() => _lastAutoBattleTurnSeq = 0;

        public bool SetAutoBattleHold(bool on)
        {
            if (GameHost.Instance is not { Started: true, Game: { } game }) return false;
            return game.SetAutoBattleHold(on);
        }

        /// <summary>API 31: tells native whether any mod can read the record; only then is it refreshed.</summary>
        private void SyncAutoBattleWanted()
        {
            bool wanted = RunningApi(31);
            if (_autoBattleWanted == wanted) return;
            if (GameHost.Instance is { Started: true, Game: { } game })
            {
                game.SetAutoBattleWanted(wanted);
                _autoBattleWanted = wanted;
                _lastAutoBattleTurnSeq = 0;
            }
        }

        /// <summary>Live self-test helper: drags an open API 31 draggable window by <paramref name="dx"/>, <paramref name="dy"/>.</summary>
        internal bool DragWindowForTest(string modId, string windowId, float dx, float dy) =>
            _windows != null && Window(modId, windowId) is { } w && _windows.DragWindowForTest(w, dx, dy);

        /// <summary>Live self-test helper: resizes an open API 50 resizable window like a grip drop (lane B506).</summary>
        internal bool ResizeWindowForTest(string modId, string windowId, float tw, float th) =>
            _windows != null && Window(modId, windowId) is { } w && _windows.ResizeWindowForTest(w, tw, th);

        // ---- API 17 (lane B355): read-only airship destination state & localized text, plus cheat unlock -----------

        private int _lastAirshipMask = int.MinValue;
        private bool _lastAirshipCheatsAllowed;
        private string _airshipLangArg;
        private bool _airshipLangArgRead;
        private string _airshipTextLang = "";
        private readonly Dictionary<int, string> _airshipNames = new Dictionary<int, string>();
        private readonly Dictionary<int, string> _airshipPasswords = new Dictionary<int, string>();

        private void AirshipEvents(bool passwordChanged)
        {
            if (!RunningApi(17)) return;
            int mask = AirshipDestinationsMask();
            bool cheatsAllowed = CheatsAllowed;
            if (!passwordChanged && mask == _lastAirshipMask && cheatsAllowed == _lastAirshipCheatsAllowed) return;
            _lastAirshipMask = mask;
            _lastAirshipCheatsAllowed = cheatsAllowed;
            _host.Fire(ModEvent.AirshipChanged);
        }

        public int AirshipDestinationsMask()
        {
            if (GameHost.Instance is not { Started: true, Game: { } game }) return -1;
            return game.AirshipDestinations();
        }

        private string ResolveAirshipTextLanguage()
        {
            if (!_airshipLangArgRead)
            {
                _airshipLangArgRead = true;
                string cli = GameSettings.Arg("language");
                _airshipLangArg = string.IsNullOrWhiteSpace(cli) ? "" : cli.Trim().ToLowerInvariant();
            }
            string lang = _airshipLangArg.Length > 0 ? _airshipLangArg : UserSettings.Current.TextLanguage;
            if (string.IsNullOrWhiteSpace(lang))
                lang = GameHost.Instance?.View.Current is { } snap ? MessageView.LanguageCode(snap.World.Language) : "en";
            return lang;
        }

        private void EnsureAirshipTextCache()
        {
            string gameDir = GameHost.Instance?.GameDirectory ?? Paths.Game;
            if (string.IsNullOrEmpty(gameDir)) return;
            string lang = ResolveAirshipTextLanguage();
            if (string.Equals(_airshipTextLang, lang, StringComparison.Ordinal)) return;
            _airshipNames.Clear();
            _airshipPasswords.Clear();
            int resolved = 0;
            foreach (var d in ModAirshipDestinations.All)
            {
                if (d.IsPassword)
                {
                    string place = ReadMessage("macro:macrodic", d.MacroPlaceKey, out _);
                    string cleanPlace = string.IsNullOrEmpty(place) ? "" : AirshipDestinationText.StripTags(place).Trim();
                    string name = cleanPlace.Length > 0 ? cleanPlace + d.Suffix : "";
                    _airshipNames[d.Bit] = name;
                    if (name.Length > 0) resolved++;
                    string pw = ReadMessage("scene:hiku2100", d.HikuMessageIndex.ToString(System.Globalization.CultureInfo.InvariantCulture), out _);
                    _airshipPasswords[d.PasswordNum] = string.IsNullOrEmpty(pw) ? "" : AirshipDestinationText.StripTags(pw).Trim();
                }
                else
                {
                    string raw = ReadMessage("scene:hiku2100", d.HikuMessageIndex.ToString(System.Globalization.CultureInfo.InvariantCulture), out _);
                    string name = AirshipDestinationText.ExtractLocatedName(raw);
                    _airshipNames[d.Bit] = name;
                    if (name.Length > 0) resolved++;
                }
            }
            if (resolved > 0) _airshipTextLang = lang;
        }

        public string AirshipDestinationName(int bit)
        {
            EnsureAirshipTextCache();
            return _airshipNames.TryGetValue(bit, out string name) ? name : "";
        }

        public string AirshipPassword(int passwordNum)
        {
            EnsureAirshipTextCache();
            return _airshipPasswords.TryGetValue(passwordNum, out string pw) ? pw : "";
        }

        public long UnlockAirshipDestinations(uint mask, out string error)
        {
            error = "";
            if (GameHost.Instance is not { Started: true, Game: { } game }) { error = "the game is not running"; return 0; }
            long ticket = game.UnlockAirshipDestinations(mask);
            if (ticket <= 0) error = game.LastError;
            return ticket;
        }

        public int UnlockAirshipDestinationsResult(long ticket, out string json)
        {
            json = "";
            if (GameHost.Instance?.Game is not { } game) return -1;
            switch (game.UnlockAirshipDestinationsResult(ticket, out json))
            {
                case FfxGame.GrantState.Pending: return 0;
                case FfxGame.GrantState.Done: return 1;
                default: return -1;
            }
        }

        // ---- API 18 (lane B365): the Al Bhed primers -----------------------------------------------------------------

        private bool _sphereOpen;
        private int _lastPrimerMask = int.MinValue;
        private bool _lastPrimerCheats, _lastPrimerSphere = true;
        private System.Threading.Tasks.Task<FFXU.Runtime.Saves.PrimerScanResult> _primerScan;
        private FFXU.Runtime.Saves.PrimerScanResult _primerScanDone;
        private bool _primerScanFresh;
        private FFXU.Runtime.Saves.SaveLibrary _primerLibrary;

        /// <summary>Like <see cref="AirshipEvents"/>: fires when the known letters, the cheat setting or the compilation
        /// sphere's screen change, so a mod that shows them does no work on the updates in between.</summary>
        private void PrimerEvents()
        {
            if (!RunningApi(18)) return;
            int mask = PrimersKnown();
            bool cheatsAllowed = CheatsAllowed, sphere = _state.CompilationSphere;
            if (mask == _lastPrimerMask && cheatsAllowed == _lastPrimerCheats && sphere == _lastPrimerSphere) return;
            _lastPrimerMask = mask;
            _lastPrimerCheats = cheatsAllowed;
            _lastPrimerSphere = sphere;
            _host.Fire(ModEvent.PrimersChanged);
        }

        private void ScanEvents()
        {
            if (_primerScan == null || !_primerScan.IsCompleted) return;
            _host.FinishPrimerScan();   // takes the finished scan once and hands it to the mods waiting for it
            _host.Fire(ModEvent.PrimersScanned);
        }

        public int PrimersKnown()
        {
            if (GameHost.Instance is not { Started: true, Game: { } game }) return -1;
            return game.PrimersKnown();
        }

        // ---- API 37 (lane B436): the Jecht Spheres the rooms' event scripts place -----------------------------------

        /// <summary>Rows a <see cref="JechtSpheres"/> call reads: no room's script places many spheres.</summary>
        private const int JechtRows = 16;
        private readonly FfxGame.JechtSphere[] _jechtRows = new FfxGame.JechtSphere[JechtRows];

        public int JechtSpheres(int map, ModJechtSphere[] into)
        {
            if (into == null || into.Length == 0) return -1;
            if (GameHost.Instance is not { Started: true, Game: { } game }) return -1;
            int n = game.ReadJechtSpheres(map, _jechtRows);
            if (n < 0) return n;
            int rows = Math.Min(Math.Min(n, JechtRows), into.Length);
            for (int i = 0; i < rows; i++)
            {
                var s = _jechtRows[i];
                into[i] = new ModJechtSphere { X = s.X, Y = s.Y, Z = s.Z, Bit = (int)s.Bit, Taken = s.IsTaken, Shown = s.IsShown };
            }
            return n;
        }

        public int JechtSphereProgress(out int taken, out int total, out int mask, out int tenth)
        {
            if (GameHost.Instance is not { Started: true, Game: { } game })
            {
                taken = total = mask = tenth = 0;
                return 0;
            }
            return game.ReadJechtSphereProgress(out taken, out total, out mask, out tenth);
        }

        // ---- API 49 (lane B400, completionist): the save's completion bytes and the NavMap's selection --------------

        public bool ReadCompletion(byte[] record)
        {
            if (GameHost.Instance is not { Started: true, Game: { } game }) return false;
            return game.CompletionRead(record);
        }

        public bool ReadNavMap(byte[] nav)
        {
            if (GameHost.Instance is not { Started: true, Game: { } game }) return false;
            return game.CompletionNavMap(nav);
        }

        // ---- API 67 (lane menu-instant-select): the game's own menu that is up -----------------------------------------

        public bool ReadGameMenu(out FFXU.Interop.GameMenuState menu)
        {
            menu = default;
            if (GameHost.Instance is not { Started: true, Game: { } game } || !game.ReadGameMenu(out menu)) return false;
            if (FFXU.Runtime.AirshipMap.AirshipMapBoardHost.Instance is { } board)
                FFXU.Runtime.AirshipMap.AirshipMapBoardHost.OverlayMenu(board.Flow, ref menu);
            return true;
        }

        public string SelectGameMenu(FFXU.Interop.GameMenuKind kind, int row, bool trigger)
        {
            if (GameHost.Instance is not { Started: true, Game: { } game } host) return "the game is not running";
            if (game.SaveBorrowed) return "Not during a shared multiplayer battle.";
            var board = FFXU.Runtime.AirshipMap.AirshipMapBoardHost.Instance;
            string refused = RouteGameMenu(kind, board != null ? board.Flow.Phase : FFXU.Runtime.AirshipMap.BoardPhase.Off,
                game.IsPaused || host.PauseHolds.Held, host.Captured || host.PcCaptured,
                host.PcCaptured || board != null && host.CapturedBesides(board), out bool onBoard);
            if (refused != null) return refused;
            if (onBoard) return board.SelectMenuRow(row, trigger);
            return game.SelectGameMenu(kind, row, trigger, out string why) > 0 ? null : why;
        }

        /// <summary>
        /// Where a mod's selection in menu <paramref name="kind"/> goes: FFXU's airship screen
        /// (<paramref name="onBoard"/>) or the game; or the reason it goes nowhere. <paramref name="captured"/>: any screen
        /// holds the input; <paramref name="capturedByOther"/>: one other than the airship screen does.
        /// </summary>
        internal static string RouteGameMenu(FFXU.Interop.GameMenuKind kind, FFXU.Runtime.AirshipMap.BoardPhase phase,
            bool paused, bool captured, bool capturedByOther, out bool onBoard)
        {
            onBoard = false;
            if (paused) return "the game is paused";
            // the board stands for the game's list alone: as it closes, the game's first menu is up already, and a call
            // for that one is not the list's
            bool board = kind == FFXU.Interop.GameMenuKind.AirshipList
                && phase is FFXU.Runtime.AirshipMap.BoardPhase.Board or FFXU.Runtime.AirshipMap.BoardPhase.Driving;
            if (board ? capturedByOther : captured) return "another screen has the input";
            onBoard = board;
            return null;
        }

        // ---- API 19 (lane B371): map fog-of-war state ----------------------------------------------------------------

        public ModMapFogState ReadMapFog()
        {
            if (GameHost.Instance is not { Started: true, Game: { } game })
                return default;
            var view = FFXU.Runtime.RoomMap.MapView.Instance;
            if (view != null)
            {
                view.PollFog(game);
                return new ModMapFogState(
                    available: true,
                    active: view.FogRoomActive,
                    enabled: view.FogOfWarEnabled,
                    revealedCells: view.FogRevealedBits,
                    totalCells: FFXU.Runtime.RoomMap.MapFog.TotalCells,
                    walkableRevealed: view.FogWalkableRevealed,
                    walkableTotal: view.FogWalkableTotal,
                    revealedShare: view.FogRevealedShare,
                    generation: view.FogGeneration);
            }
            if (!game.ReadMapFog(0, out var info, null))
                return default;
            bool active = info.IsActive;
            int bits = active ? (int)info.RevealedBits : 0;
            bool enabled = FFXU.Runtime.RoomMap.MapSettings.ParseSwitch(GameSettings.Arg("minimap-fog"))
                ?? UserSettings.Current.Minimap.FogOfWar;
            float share = FFXU.Runtime.RoomMap.MapFog.RevealedShare(active, bits, 0, 0);
            return new ModMapFogState(
                available: true,
                active: active,
                enabled: enabled,
                revealedCells: bits,
                totalCells: FFXU.Runtime.RoomMap.MapFog.TotalCells,
                walkableRevealed: 0,
                walkableTotal: 0,
                revealedShare: share,
                generation: info.Generation);
        }

        public bool StartPrimerScan(out string error)
        {
            error = "";
            if (_primerScan != null && !_primerScan.IsCompleted)
            {
                error = "a scan is already running";
                return false;
            }
            if (_primerLibrary == null)
            {
                // the game's own library when it is up (the same folder either way)
                _primerLibrary = Ui.Instance is { SaveLibrary: { } library } ? library : new FFXU.Runtime.Saves.SaveLibrary(Paths.Data);
            }
            _primerScan = new FFXU.Runtime.Saves.PrimerScanner(_primerLibrary).ScanAsync();
            return true;
        }

        public FFXU.Runtime.Saves.PrimerScanResult TakeFinishedPrimerScan(bool last)
        {
            if (last)
            {
                // a look: the last finished scan, a finished one not handed on yet included; nothing is taken
                if (_primerScan != null && _primerScan.IsCompletedSuccessfully) return _primerScan.Result;
                return _primerScanDone;
            }
            if (_primerScan != null && _primerScan.IsCompleted)
            {
                var task = _primerScan;
                _primerScan = null;
                _primerScanDone = task.IsCompletedSuccessfully
                    ? task.Result
                    : new FFXU.Runtime.Saves.PrimerScanResult
                    {
                        Error = task.Exception?.InnerException?.Message ?? (task.IsCanceled ? "the scan was cancelled" : "the scan failed"),
                    };
                _primerScanFresh = true;
            }
            // handed on once for each finished scan, however often the host asks in between
            if (!_primerScanFresh) return null;
            _primerScanFresh = false;
            return _primerScanDone;
        }

        public long LearnPrimers(uint mask, out string error)
        {
            error = "";
            if (GameHost.Instance is not { Started: true, Game: { } game }) { error = "the game is not running"; return 0; }
            long ticket = game.LearnPrimers(mask);
            if (ticket <= 0) error = game.LastError;
            return ticket;
        }

        public int LearnPrimersResult(long ticket, out string json)
        {
            json = "";
            if (GameHost.Instance?.Game is not { } game) return -1;
            switch (game.LearnPrimersResult(ticket, out json))
            {
                case FfxGame.GrantState.Pending: return 0;
                case FfxGame.GrantState.Done: return 1;
                default: return -1;
            }
        }

        public long SetBlitzGoals(uint competition, uint player, uint goals, out string error)
        {
            error = "";
            if (GameHost.Instance is not { Started: true, Game: { } game }) { error = "the game is not running"; return 0; }
            long ticket = game.SetBlitzGoals(competition, player, goals);
            if (ticket <= 0) error = game.LastError;
            return ticket;
        }

        public int SetBlitzGoalsResult(long ticket, out string json)
        {
            json = "";
            if (GameHost.Instance?.Game is not { } game) return -1;
            switch (game.SetBlitzGoalsResult(ticket, out json))
            {
                case FfxGame.GrantState.Pending: return 0;
                case FfxGame.GrantState.Done:
                    // Refresh BlitzRadar's live Scorers snapshot immediately so HUD & cards reflect the write even while paused.
                    if (Ui.Instance?.Blitz?.Scorers is { } live)
                    {
                        int n = game.BlitzScorers(_compScorersBuffer);
                        if (n >= FFXU.Runtime.UI.Blitz.BlitzScorers.WireBytes)
                            live.Decode(_compScorersBuffer, n);
                    }
                    return 1;
                default: return -1;
            }
        }

        private PartyApEntry[] _partyAp;

        /// <summary>
        /// Lane B422 (mod API 35): the party's progress for <c>ffxu.party.progress()</c>, read from the game's own party data
        /// where it keeps it (the AP table of the party block), by index, into <paramref name="into"/> (the names as the save
        /// has them). False when there is nothing to read. Allocates nothing while the names stay.
        /// </summary>
        public bool ReadPartyProgress(ModPartyProgress[] into)
        {
            if (GameHost.Instance is not { Started: true, Game: { } game } host || host.View.Current is not { } s || !s.Save.Valid)
                return false;
            _partyAp ??= new PartyApEntry[FfxGame.PartyApCount];
            if (game.PartyApProgress(_partyAp) < 1) return false;
            int n = Math.Min(into.Length, Math.Min(ModPartyProgress.Members, s.Save.Members.Count));
            for (int i = 0; i < n; i++)
            {
                var p = s.Save.Members[i];
                var e = _partyAp[i];
                into[i] = new ModPartyProgress
                {
                    Index = i,
                    Name = MemberName(game, i, p.Name),
                    Joined = p.Joined,
                    Slv = e.SlvAvailable,
                    SlvSpent = e.SlvSpent,
                    Ap = (int)Math.Min(e.ApTowardNext, int.MaxValue),
                    ApNext = (int)Math.Min(e.NextSlvTotalAp, int.MaxValue),
                };
            }
            return true;
        }

        public IReadOnlyList<ModMember> Members()
        {
            _members.Clear();
            if (GameHost.Instance is not { Started: true, Game: { } game } host || host.View.Current is not { } s || !s.Save.Valid) return _members;
            int n = Math.Min(7, s.Save.Members.Count);
            for (int i = 0; i < n; i++)
            {
                var p = s.Save.Members[i];
                _members.Add(new ModMember
                {
                    Index = i, Name = MemberName(game, i, p.Name), Joined = p.Joined,
                    SphereLevel = p.SphereLevels, Ap = p.Ap, TotalAp = p.TotalAp,
                });
            }
            return _members;
        }

        // ---- the Mods page -----------------------------------------------------------------------------------------

        private sealed class ModCardSlot
        {
            public string Id = "";
            public ModHost.Mod Mod;
            public ModsPage.ModCard Card;
            public string SettingsSig = "";
            public string OnFiles = "";
            public string OffFiles = "";
        }

        private static readonly string[] BoolLabels = { "Off", "On" };
        private readonly Dictionary<string, string> _notes = new Dictionary<string, string>(StringComparer.Ordinal);

        private void EnsureFooterRows()
        {
            if (_footerRows != null) return;
            _footerRows = new[]
            {
                new ModsPage.Row { Name = "Reload all mods", Read = () => _on ? "Reload" : "Mods are off", Change = _ => ReloadAll() },
                new ModsPage.Row
                {
                    Name = "Mods folder",
                    Read = () => "Open",
                    Change = _ =>
                    {
                        try { Directory.CreateDirectory(Folder); }
                        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
                        Application.OpenURL("file://" + Folder);
                    },
                },
            };
        }

        private bool ModSetMatches()
        {
            if (!_cardsPublished || _cardSlots.Count != _host.Mods.Count || ModsPage.Cards.Count != _cardSlots.Count) return false;
            for (int i = 0; i < _cardSlots.Count; i++)
                if (!string.Equals(_cardSlots[i].Id, _host.Mods[i].Id, StringComparison.Ordinal)
                    || !ReferenceEquals(ModsPage.Cards[i], _cardSlots[i].Card)) return false;
            return true;
        }

        private static string SettingsSignature(ModHost.Mod m)
        {
            var defs = m.DeclaredSettings;
            if (defs.Count == 0) return "";
            var sb = new System.Text.StringBuilder(defs.Count * 24);
            for (int i = 0; i < defs.Count; i++)
            {
                var d = defs[i];
                sb.Append(d.Key).Append('\x1f').Append(d.Label).Append('\x1f').Append((int)d.Kind).Append('\x1f');
                for (int k = 0; k < d.ChoiceLabels.Count; k++) sb.Append(d.ChoiceLabels[k]).Append('\x1e');
                sb.Append('\n');
            }
            return sb.ToString();
        }

        private ModsPage.ModSetting[] BuildModSettings(ModHost.Mod m)
        {
            var defs = m.DeclaredSettings;
            if (defs.Count == 0) return Array.Empty<ModsPage.ModSetting>();
            string modId = m.Id;
            var list = new ModsPage.ModSetting[defs.Count];
            for (int k = 0; k < defs.Count; k++)
            {
                var def = defs[k];
                string key = def.Key;
                ModsPage.SettingKind kind = def.Kind switch
                {
                    ModSettingKind.Bool => ModsPage.SettingKind.Bool,
                    ModSettingKind.Choice => ModsPage.SettingKind.Choice,
                    ModSettingKind.List => ModsPage.SettingKind.List,
                    _ => ModsPage.SettingKind.Int,
                };
                string[] labels = def.Kind == ModSettingKind.Bool
                    ? (def.ChoiceLabels.Count >= 2 ? new[] { def.ChoiceLabels[0], def.ChoiceLabels[1] } : BoolLabels)
                    : def.Kind == ModSettingKind.Choice ? def.ChoiceLabels.ToArray() : Array.Empty<string>();
                list[k] = new ModsPage.ModSetting
                {
                    Key = key,
                    Label = def.Label,
                    Description = def.Description ?? "",
                    Kind = kind,
                    Labels = labels,
                    ReadIndex = () => _host.GetModSettingIndex(modId, key),
                    WriteIndex = idx => _host.SetModSettingIndex(modId, key, idx),
                    ReadText = () => _host.FormatModSetting(modId, key),
                    Step = dir => _host.StepModSetting(modId, key, dir),
                    ReadList = def.Kind == ModSettingKind.List ? () => _host.ReadModSettingList(modId, key) : null,
                };
            }
            return list;
        }

        private void UpdateSlot(ModCardSlot slot, ModHost.Mod m)
        {
            slot.Mod = m;
            bool mounted = Runtime.FileModDiscovery.MountedAtBoot(m.Id);
            slot.OnFiles = mounted ? $"{m.FileCount} files" : $"{m.FileCount} files next start";
            slot.OffFiles = mounted ? $"{m.FileCount} files until restart" : $"{m.FileCount} files";
            bool metaChanged = slot.Card.Name != m.Name || slot.Card.Version != m.Version || slot.Card.By != ModManifest.ByLine(m.Manifest?.Authors) || slot.Card.Description != m.Description;
            slot.Card.Name = m.Name;
            slot.Card.Version = m.Version;
            slot.Card.By = ModManifest.ByLine(m.Manifest?.Authors);
            slot.Card.Description = m.Description;
            string sig = SettingsSignature(m);
            if (sig != slot.SettingsSig)
            {
                slot.SettingsSig = sig;
                slot.Card.Settings = BuildModSettings(m);
                slot.Card.SettingsRevision++;
            }
            else if (metaChanged)
            {
                slot.Card.SettingsRevision++;
            }
        }

        private string PageStatusText()
        {
            int running = Running();
            return !_on ? $"Mods are off for this run{(GameSettings.Flag("no-mods") ? " (--no-mods)" : UserSettings.Automated && UserSettings.Current.Mods ? " (an automated run)" : "")}."
                : _host.Mods.Count == 0 ? $"No mods in {Folder}. A mod is a folder with mod.toml and Lua scripts (docs/modding.md)."
                : $"{running} of {_host.Mods.Count} mods running, from {Folder}. A changed file reloads its mod.";
        }

        private void PublishPage()
        {
            _pageVersion = _host.Version;
            _settingsVersion = _host.SettingsVersion;
            EnsureFooterRows();
            string status = PageStatusText();

            // Lane B357: when the set of mods hasn't changed (e.g. toggling a mod on/off, a mod starting and declaring
            // settings, or a runtime error), update the existing cards in place without bumping ModsPage.Version.
            if (ModSetMatches())
            {
                for (int i = 0; i < _cardSlots.Count; i++)
                    UpdateSlot(_cardSlots[i], _host.Mods[i]);
                ModsPage.SetStatus(status);
                ModsPage.NotifyCardStateChanged();
                return;
            }

            _cardSlots.Clear();
            var cards = new List<ModsPage.ModCard>(_host.Mods.Count);
            foreach (var m in _host.Mods)
            {
                string id = m.Id;
                var slot = new ModCardSlot { Id = id, Mod = m };
                var card = new ModsPage.ModCard
                {
                    Id = id,
                    Name = m.Name,
                    Version = m.Version,
                    By = ModManifest.ByLine(m.Manifest?.Authors),
                    Description = m.Description,
                    IsEnabled = () => slot.Mod != null && slot.Mod.Enabled,
                    IsRunning = () => slot.Mod != null && slot.Mod.Running,
                    StatusBadge = () =>
                    {
                        var mod = slot.Mod;
                        if (mod == null) return "";
                        if (mod.Error.Length != 0) return "Error";
                        if (!mod.Enabled) return mod.HasFiles ? slot.OffFiles : "";
                        if (mod.HasFiles && (!mod.HasScript || mod.Running)) return slot.OnFiles;
                        return mod.Running ? "" : "Next start";
                    },
                    Error = () =>
                    {
                        var mod = slot.Mod;
                        if (mod == null || mod.Error.Length == 0) return null;
                        if (!_notes.TryGetValue(id, out var note) || note.Length != 12 + mod.Error.Length || !note.EndsWith(mod.Error, StringComparison.Ordinal))
                            _notes[id] = note = "Last error: " + mod.Error;
                        return note;
                    },
                    Toggle = () => Toggle(id),
                };
                slot.Card = card;
                UpdateSlot(slot, m);
                _cardSlots.Add(slot);
                cards.Add(card);
            }
            _cardsPublished = true;
            ModsPage.SetCards(cards, _footerRows, status);
        }

        // ---- API 28 (lane B421): Rikku's Mix recipe table, live Mix event stream, and item inventory ----------------

        private MixTableData _mixTable;
        private uint _lastMixSeq;
        private ulong _mixInvHash, _mixInvVersion, _lastMixInvVersion;
        private bool _mixInvValid, _lastMixMenu, _lastMixCheats;
        private readonly List<MixEventRecord> _mixEventScratch = new List<MixEventRecord>(8);
        private readonly List<MixInventorySlot> _mixInvScratch = new List<MixInventorySlot>(112);
        private readonly Dictionary<int, int> _mixInvCounts = new Dictionary<int, int>(112);
        private readonly Dictionary<int, string> _mixItemNames = new Dictionary<int, string>(128);
        private readonly Dictionary<int, string> _mixCmdNames = new Dictionary<int, string>(128);
        private string _mixNameLang = "";
        private int _mixTextVersion;

        public static uint NormalizeMixSeq(uint currentSeq, uint lastSeq) => currentSeq < lastSeq ? 0u : lastSeq;

        public int MixTextVersion
        {
            get
            {
                EnsureMixNameLanguage();
                return _mixTextVersion;
            }
        }

        private void EnsureMixNameLanguage()
        {
            string lang = _mapNameLanguage.Length > 0 ? _mapNameLanguage : "en";
            if (!string.Equals(_mixNameLang, lang, StringComparison.Ordinal))
            {
                _mixNameLang = lang;
                _mixItemNames.Clear();
                _mixCmdNames.Clear();
                _mixTextVersion++;
                if (_mixInvValid) _mixInvVersion++;
            }
        }

        public MixTableData ReadMixTable()
        {
            if (_mixTable != null) return _mixTable;
            if (GameHost.Instance is not { Started: true, Game: { } game }) return null;
            _mixTable = game.ReadMixTable();
            return _mixTable;
        }

        public bool ReadMixInventory(out ulong version, out IReadOnlyDictionary<int, int> counts)
        {
            EnsureMixNameLanguage();
            if (!_mixInvValid && GameHost.Instance is { Started: true, Game: { } game })
                PollMixInventory(game);
            version = _mixInvVersion;
            counts = _mixInvCounts;
            return _mixInvValid;
        }

        public string ResolveMixItemName(int itemId)
        {
            EnsureMixNameLanguage();
            if (_mixItemNames.TryGetValue(itemId, out string cached)) return cached;
            if (GameHost.Instance is not { Started: true, Game: { } game }) return "";
            int fullId = (itemId & 0xf000) == 0 ? (0x2000 | itemId) : itemId;
            string raw = game.KernelName(fullId, _mixNameLang);
            string clean = string.IsNullOrEmpty(raw) ? "" : MessageView.Clean(raw).Trim();
            if (clean.Length > 0) _mixItemNames[itemId] = clean;
            return clean;
        }

        public string ResolveMixCommandName(int commandId)
        {
            EnsureMixNameLanguage();
            if (_mixCmdNames.TryGetValue(commandId, out string cached)) return cached;
            if (GameHost.Instance is not { Started: true, Game: { } game }) return "";
            string raw = game.KernelName(commandId, _mixNameLang);
            string clean = string.IsNullOrEmpty(raw) ? "" : MessageView.Clean(raw).Trim();
            if (clean.Length > 0) _mixCmdNames[commandId] = clean;
            return clean;
        }

        /// <summary>
        /// Lane B564: when the party's bag is re-read for <c>mix_changed</c>: in battle, before the first good
        /// read, and every frame (each mods tick) while some mod handles the event — the native check is one hash of
        /// the bag's slots, nothing allocated while it is unchanged. With no listener the bag is read in battle only,
        /// as before.
        /// </summary>
        internal static bool MixInventoryWanted(bool battle, bool readOnce, bool listened) =>
            battle || !readOnce || listened;

        private bool PollMixInventory(FfxGame game)
        {
            int rc = game.MixInventory(_mixInvHash, out ulong newHash, _mixInvScratch);
            if (rc == 1)
            {
                _mixInvHash = newHash;
                _mixInvVersion++;
                _mixInvValid = true;
                _mixInvCounts.Clear();
                for (int i = 0; i < _mixInvScratch.Count; i++)
                {
                    var slot = _mixInvScratch[i];
                    if (slot.Count == 0) continue;
                    int prev = _mixInvCounts.TryGetValue(slot.ItemId, out int c) ? c : 0;
                    _mixInvCounts[slot.ItemId] = prev + slot.Count;
                }
                return true;
            }
            return false;
        }

        private void MixEvents(FfxGame game)
        {
            if (!ApiWanted(28)) return;
            EnsureMixNameLanguage();
            var list = BattleData.Shared.View.List;
            bool mixMenu = _state.Battle && _state.BattleMenu && list.Open && list.Kind != 1 && list.Window == 0x14;
            _state.MixMenu = mixMenu;

            // Single atomic load in the common case (no Mix used this frame -> 0 allocations).
            uint seq = game.MixEventSeq();
            _lastMixSeq = NormalizeMixSeq(seq, _lastMixSeq);
            if (seq > _lastMixSeq)
            {
                _mixEventScratch.Clear();
                int got = game.MixEvents(_lastMixSeq, _mixEventScratch);
                for (int i = 0; i < got; i++)
                {
                    var ev = _mixEventScratch[i];
                    if (ev.Seq > _lastMixSeq) _lastMixSeq = ev.Seq;
                    // Refresh Mix table in case a modded prepare.bin was loaded into g_MixTable.
                    _mixTable = game.ReadMixTable() ?? _mixTable;
                    string whoName = "";
                    for (int b = 0; b < _state.Battlers.Count; b++)
                        if (_state.Battlers[b].Index == ev.Actor) { whoName = _state.Battlers[b].Name ?? ""; break; }
                    _host.FireMixUsed(ev.ItemA, ev.ItemB, ev.Result, ev.Actor, whoName, ev.Update, _state.GameTime);
                }
            }

            // Read inventory in battle (or before first valid read), and every frame while a mod handles
            // mix_changed (lane B564). Native hash check is O(112) with 0 allocs when unchanged. In battle only, a
            // drop that lands after the battle flag falls (on the results page, or as the field returns) was not
            // news until the next battle began: an auto-run that waits for a stock to fill fought one battle too many.
            if (MixInventoryWanted(_state.Battle, _mixInvValid, _host.Handles(ModEvent.MixChanged)))
                PollMixInventory(game);
            bool cheats = CheatsAllowed;
            if (mixMenu != _lastMixMenu || cheats != _lastMixCheats || _mixInvVersion != _lastMixInvVersion)
            {
                _lastMixMenu = mixMenu;
                _lastMixCheats = cheats;
                _lastMixInvVersion = _mixInvVersion;
                _host.Fire(ModEvent.MixChanged);
            }
        }

        private void Toggle(string id)
        {
            var m = _host.Find(id);
            if (m == null) return;
            bool on = !m.Enabled; // a mod stopped by an error is still "on": a step turns it off (Reload tries it again)
            var s = UserSettings.Current;
            s.EnabledMods = Without(s.EnabledMods, id);
            s.DisabledMods = Without(s.DisabledMods, id);
            bool manifestDefault = m.Manifest?.Enabled ?? true;
            if (on != manifestDefault)
            {
                if (on) s.EnabledMods = With(s.EnabledMods, id);
                else s.DisabledMods = With(s.DisabledMods, id);
            }
            try { s.Save(Paths.Data); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Debug.LogWarning($"ffx mods: could not save settings ({e.GetType().Name})"); }
            if (_on) _host.SetEnabled(id, on);
            else m.Enabled = on;
            Debug.Log($"ffx mods: {id} {(on ? "on" : "off")}");
            PublishPage();
        }

        private static string[] Without(string[] list, string id)
        {
            if (Array.IndexOf(list, id) < 0) return list;
            var l = new List<string>(list);
            l.RemoveAll(x => x == id);
            return l.ToArray();
        }

        private static string[] With(string[] list, string id)
        {
            var l = new List<string>(list) { id };
            l.Sort(StringComparer.Ordinal);
            return l.ToArray();
        }
    }
}
