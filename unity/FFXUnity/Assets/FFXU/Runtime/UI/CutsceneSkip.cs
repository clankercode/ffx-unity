#nullable enable
using System;
using System.Diagnostics;
using FFXU.Api;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Ctrl+Shift+Right cutscene skip controller: skips movies through <see cref="Media.MovieView.Skip"/> and
    /// fast-forwards in-engine cutscenes at top game speed until control returns (or a choice, name entry, menu,
    /// battle, pause or cancel stops it), then restores the player's previous speed without modifying saved settings.
    /// <para>Lane B215: a speed picked by hand while the skip runs stays when it ends (<see cref="NoteHandSpeed"/>).
    /// Lane B322: the skip does not depend on the window's focus. While it runs <c>PauseView</c> holds the host's
    /// auto-input (<c>GameHost.HoldAutoInput</c>), so its speed and its Confirm taps go on in an unfocused window
    /// exactly as in a focused one, while the player's own keys still wait for the focus (B215 held the skip instead).
    /// The tutorial stall clock counts only the game's running time: while the game stands still it waits.</para>
    /// </summary>
    internal sealed class CutsceneSkip
    {
        internal enum StopReason
        {
            None,
            UserCancel,
            Control,
            Choice,
            NameEntry,
            Menu,
            Battle,
            Movie,
            Title,
            Blitzball,
            Paused,
            Ui,
            GameStopped,
            Stalled,
            TutorialEnd,
        /// <summary>Lane B385: a mini-game's own loop began while the skip ran (see <see cref="MinigameLoop"/>).</summary>
        Minigame,
        }

        internal enum TriggerResult
        {
            Ignored,
            SkippedMovie,
            Started,
            Cancelled,
        }

        /// <summary>
        /// The speed a cutscene skip runs at: ×16, the top of <see cref="UserSettings.Speeds"/> (lane B344; lane B318 kept it
        /// at ×8 because the skip's Confirm taps were queued from Unity's frame and ×16 had not been shown to work). Since
        /// lane B344 the native pacer (<c>native/ffx-unity-core/src/cutscene_skip.rs</c>) presses Confirm on the game's own
        /// updates, so the update rate no longer outruns the taps. The player's speed comes back exactly when it ends.
        /// </summary>
        internal const double SkipSpeed = 16;
        /// <summary>
        /// Lane B344: the speed the cloister skip and the test helpers that borrowed <see cref="SkipSpeed"/> keep: ×8, the
        /// speed they were tried at (their own Confirm pacing is per Unity frame, not the native pacer's).
        /// </summary>
        internal const double CloisterSkipSpeed = 8;
        /// <summary>
        /// Lane B344: <c>g_AtelMsgWindows +0x1d</c> mode bits that make a window a choice (<c>0x20</c>, <c>0x02</c>) or a
        /// number entry (<c>0x40</c>). The skip never answers either: it stops and hands them back.
        /// </summary>
        internal const byte ChoiceOrNumberModeBits = 0x62;
        /// <summary>DirectInput Enter scan code for advancing plain cutscene dialogue boxes.</summary>
        internal const int ConfirmScan = 0x1c;
        /// <summary>Menu slot 0xe (<c>g_TkMenuMainActiveMask</c>): the game's name entry screen.</summary>
        internal const uint NameEntryMask = 0x4000;
        /// <summary>Message mode bit indicating the window is waiting for Confirm (<c>GameStateApi.g.cs</c>).</summary>
        internal const byte WaitingModeBit = 0x10;
        /// <summary>
        /// Blitzball match pool room (HUD windows read as open messages; never auto-confirm). One of
        /// <see cref="NoCutsceneRooms"/>, which the skip reads; kept for the rules that name the pool alone.
        /// </summary>
        internal const ushort BlitzMatchMap = 62;

        /// <summary>
        /// Lane B385: every room that is never a story cutscene, in map order, each with the reason a running skip
        /// ends with when the game comes into it. The button, the chord and the stop reason all read this one set.
        /// A room belongs here only when none of its pages is a story scene.
        /// <list type="bullet">
        /// <item>Blitzball: a room is one when its event is <c>bltz*</c> (the map catalogue: the matches and the
        /// tutorial in level <c>lchb08</c>, the half-time screens in <c>bltz02</c>): the match pool (62), the half-time
        /// score card and the results (212), another match script (340), the team menus (347), the later matches (352),
        /// a third match script (354), the Luca tutorial (355), its drills (356) and a short screen with three windows
        /// (359). The player has no control on the half-time screens and nothing is asked there, which is all a
        /// cutscene is to the scene rule, so the owner saw the Skip cutscene button on the half-time card
        /// (2026-12-15). The story scenes around Luca's match are the stadium's own events (<c>lchb08</c>'s rooms
        /// 121 and 124-126, <c>lchb13</c>, <c>lchb06</c>, <c>lchb00</c>), which are not in the set. The rule is read
        /// as well as the list (<see cref="NotCutsceneReason(Snapshot)"/>): the lane's review found 354 missing from
        /// the list, though the team menus end into it (<c>bltz0200</c>: <c>v127 == 2</c> sends <c>MapChange(354)</c>).</item>
        /// <item>The airship's menu: room 382 (<c>hi/hiku2100</c>, the NavMap), the game's own Flash menu: its three
        /// options (List, Input, Search), the destination list, the password and search entry, and the airship
        /// helper's windows over it (B355). Its script holds control off from the menu's first update and reads the
        /// pad itself, with no choice, so each page looked like a cutscene (owner report 2026-12-15: "skip cutscene
        /// can show up in the airship menu too"). Cid's talk on the bridge (<c>hiku0800</c>, 194) and the rides
        /// (<c>hiku1900</c>, <c>hiku2000</c>) are scenes and stay ones.</item>
        /// </list>
        /// </summary>
        internal static readonly (ushort Map, StopReason Reason)[] NoCutsceneRooms =
        {
            (62, StopReason.Blitzball), (212, StopReason.Blitzball), (340, StopReason.Blitzball), (347, StopReason.Blitzball),
            (352, StopReason.Blitzball), (354, StopReason.Blitzball), (355, StopReason.Blitzball), (356, StopReason.Blitzball),
            (359, StopReason.Blitzball), (382, StopReason.Menu),
        };

        /// <summary>
        /// Lane B385: the set's reason for <paramref name="map"/> (<see cref="NoCutsceneRooms"/>), or
        /// <see cref="StopReason.None"/> when the room is not in it.
        /// </summary>
        internal static StopReason NotCutsceneReason(ushort map)
        {
            var rooms = NoCutsceneRooms;
            for (int i = 0; i < rooms.Length; i++)
                if (rooms[i].Map == map) return rooms[i].Reason;
            return StopReason.None;
        }

        /// <summary>
        /// Lane B385 review: the snapshot's reason, which the button, the chord and the stop reason read:
        /// <see cref="NotCutsceneReason(ushort)"/> for its room, and else <see cref="StopReason.Blitzball"/> when its
        /// running event is a blitzball script (<see cref="MessageView.IsBlitzEvent"/>, <c>bl/bltz*</c>). The room list
        /// was read from that rule by hand and one room was missed (354, a match the team menus end into), so the rule
        /// itself is read as well: a <c>bltz</c> event is never a cutscene in whatever room it runs.
        /// </summary>
        internal static StopReason NotCutsceneReason(Snapshot s)
        {
            StopReason room = NotCutsceneReason(s.World.Map);
            return room != StopReason.None ? room
                : MessageView.IsBlitzEvent(s.World.Event) ? StopReason.Blitzball
                : StopReason.None;
        }

        /// <summary>
        /// Lane B385: whether the native mini-game marker's reason says a worker is inside a game's own loop this
        /// update (<c>native/ffx-unity-core/src/minigame.rs</c>): 1 a raw-pad loop (the Jecht Shot), 5 a game clock (the
        /// chocobo races, the butterfly hunt, the cactuar hunt), 6 a blitzball event, 7 a challenge loop, 8 a patrol, 9
        /// the Bevelle conveyor. The booster's map and battle tables (3, 4) are not loops and stay out. Such a moment is
        /// not a cutscene even where the player has no control and nothing is asked: the Bevelle conveyor (room 306)
        /// holds control off and reads the pad itself, so the scene rule took it for a cutscene and the button came up
        /// there for half a minute (live log, 2026-12-15). A skip never starts in a loop and ends when one begins.
        /// Review of lane B385: the lightning dodge (10) is left out. Its reason is not a moment but a worker that
        /// reads the raw pad once a frame for the rest of the room (<c>ka/kami0000</c> worker 30; live on developer
        /// save 51 the marker read 10 for every logged second, with control and without), so counting it made every
        /// later scene of the Thunder Plains unskippable. The dodge itself is free roam, control on, where the skip
        /// never starts.
        /// </summary>
        internal static bool MinigameLoop(int reason) => reason == 1 || (reason >= 5 && reason <= 9);

        /// <summary>Game updates of sustained player control before ending fast-forward (~0.5 s game time, ~30 ms wall at ×16).</summary>
        internal const uint ControlHoldUpdates = 15;
        /// <summary>Minimum game updates between Confirm taps on plain waiting dialogue boxes.</summary>
        internal const uint TapGapUpdates = 8;
        /// <summary>Consecutive distinct snapshots the same waiting plain window must be seen before tapping.</summary>
        internal const int WaitingConfirmSnapshots = 2;
        /// <summary>
        /// Lane B344: with the native pacer, game updates a plain line may wait with no native press before C#'s own
        /// <see cref="PlainMessageConfirmer"/> taps it (a line the pacer's stricter rule refuses; ~0.5 s game time).
        /// </summary>
        internal const uint NativeFallbackUpdates = 32;
        /// <summary>Game updates to hold each Confirm tap (1 update so a press cannot bleed into a following choice).</summary>
        internal const int ConfirmTapHoldUpdates = 1;
        /// <summary>Menu slot 0x16: <c>TkMenuCtrlTuto</c>, the game's tutorial controller (sphere grid tutorial).</summary>
        internal const uint TutorialMenuMask = 1u << 0x16;
        /// <summary>
        /// Lane B196: the menu slots the tutorial controller runs beside slot 0x16 (its table at <c>0x00c5a868</c>:
        /// 7 Aeons, 9 Customize, 0x15 Overdrive; 0x13, the grid, keeps its own rule below). Under the controller they
        /// are the tutorial's own screens, not a menu the player opened, so a skip runs through them.
        /// </summary>
        internal const uint TutorialSectionMask = (1u << 7) | (1u << 9) | (1u << 0x15);
        /// <summary>Menu slot 0x13: the sphere grid screen.</summary>
        internal const uint GridMenuMask = 1u << 0x13;
        /// <summary>Game updates to hold each tutorial Confirm tap (2, the probe's hold; 1 can be missed at 8x).</summary>
        internal const int TutorialTapHoldUpdates = 2;
        /// <summary>Minimum game updates between tutorial Confirm taps (the probe's observed 24-update cadence).</summary>
        internal const uint TutorialTapGapUpdates = 24;
        /// <summary>Wall seconds without a tutorial state change, counted over the game's running time only (the
        /// snapshot's update counter moving), before the skip stops safely. The tutorial's own panel demonstrations can
        /// outlast a plain dialogue wait, so this is deliberately longer than a tap.</summary>
        internal const double StallSeconds = 10.0;
        /// <summary>Lane B322: seconds without a new game update after which the game counts as standing still (a
        /// running game gives an update every 16 ms at ×1; Unity's own frame can see the same update several times).
        /// The stall clock does not count the time after that until the game moves again.</summary>
        internal const double StillGrace = 0.25;

        /// <summary>
        /// Shared plain-dialogue confirm pacer (reused by <see cref="Cloister.CloisterView"/>):
        /// requires <see cref="WaitingConfirmSnapshots"/> distinct updates on the same waiting plain window
        /// and at least <see cref="TapGapUpdates"/> between taps.
        /// </summary>
        internal struct PlainMessageConfirmer
        {
            private int _waitingWindowPlusOne;
            private uint _waitingUpdate;
            private int _waitingCount;
            private uint _lastTapUpdate;
            private bool _hasTapped;

            internal void Reset()
            {
                _waitingWindowPlusOne = 0;
                _waitingUpdate = 0;
                _waitingCount = 0;
            }

            internal void ResetAll()
            {
                Reset();
                _lastTapUpdate = 0;
                _hasTapped = false;
            }

            internal bool Tick(Snapshot s, uint hiddenMessages, Action<int, int>? tapConfirm)
            {
                int waitingWindow = FindWaitingPlainWindow(s, hiddenMessages);
                if (waitingWindow < 0)
                {
                    Reset();
                    return false;
                }
                int key = waitingWindow + 1;
                if (key != _waitingWindowPlusOne)
                {
                    _waitingWindowPlusOne = key;
                    _waitingUpdate = s.Update;
                    _waitingCount = 1;
                    return false;
                }
                if (s.Update != _waitingUpdate)
                {
                    _waitingUpdate = s.Update;
                    _waitingCount++;
                }
                if (_waitingCount >= WaitingConfirmSnapshots
                    && (!_hasTapped || unchecked(s.Update - _lastTapUpdate) >= TapGapUpdates))
                {
                    _hasTapped = true;
                    _lastTapUpdate = s.Update;
                    Reset();
                    tapConfirm?.Invoke(ConfirmScan, ConfirmTapHoldUpdates);
                    return true;
                }
                return false;
            }
        }

        private bool _hasControlSince;
        private uint _controlSinceUpdate;
        private PlainMessageConfirmer _confirmer;
        private bool _skippedMidMovie;
        private bool _hasProgress;
        private ulong _progressKey;
        private double _progressAt;
        private Func<double>? _clock;
        private bool _tutorialHasTapped;
        private uint _tutorialLastTapUpdate;
        private int _tutorialWaitingWindow = -1;
        private uint _tutorialWaitingUpdate;
        private int _tutorialWaitingCount;
        private bool _tutorialOnly;
        private bool _handPicked;
        /// <summary>The stall clock's reading of the game (lane B322): the snapshot's update counter when it last moved,
        /// when that was, and how long the game has stood still since the tutorial state last changed.</summary>
        private uint? _lastUpdate;
        private double _updateAt;
        private double _still;

        private int _ownTaps;
        private long _nativePresses;
        private uint _nativeAt;
        private int _buttonStartFrame = -1;

        internal bool Active { get; private set; }
        internal double SavedSpeed { get; private set; } = 1.0;
        internal StopReason LastStop { get; private set; }
        /// <summary>Confirm presses of the running (or last) skip: C#'s own taps plus the native pacer's presses.</summary>
        internal int Taps => _ownTaps + (int)Math.Min(int.MaxValue, Math.Max(0, _nativePresses));

        /// <summary>True for an open/opening message window that presents a choice, a selection or a number entry
        /// (lane B344: mode bit <c>0x40</c>, the number entry, too).</summary>
        internal static bool IsChoice(Message m) =>
            m.State is 1 or 2 && ((m.Mode & ChoiceOrNumberModeBits) != 0 || m.Choice >= 0 || (m.Flags >> 8) > 0);

        internal static bool HasChoice(Snapshot s)
        {
            var list = s.Messages;
            for (int i = 0; i < list.Count; i++)
                if (IsChoice(list[i])) return true;
            return false;
        }

        internal static bool HasNameEntry(Snapshot s) => (s.Menus.MainMask & NameEntryMask) != 0;

        internal static bool HasBlockingMenu(Snapshot s)
        {
            var m = s.Menus;
            bool tutorial = TutorialActive(s);
            bool tutorialGrid = s.SphereGrid.Open && tutorial;
            // Only the tutorial's own grid (both slots) is allowed. A grid without the tutorial
            // controller, or the tutorial controller with a half-open grid, still stops as Menu.
            if ((m.MainMask & GridMenuMask) != 0 && !tutorialGrid) return true;
            uint allowed = TutorialMenuMask | (tutorialGrid ? GridMenuMask : 0u) | (tutorial ? TutorialSectionMask : 0u);
            // B301: BTL_WINDOW_OPEN (m.BattleWindow) is not cleared when a battle ends and persists on the field
            // (even across in-process save loads), so it only reflects an open battle menu while s.World.Battle is true.
            return (m.MainMask & ~allowed) != 0
                || m.EscMenu
                || SaveLoadView.MachineShowsScreen(m.SaveState)
                || (s.SphereGrid.Open && !tutorial)
                || (s.World.Battle && m.BattleWindow != 0);
        }

        internal static bool IsTitleOrBootMap(ushort map) =>
            map == PcMenuRouting.TitleMap || map == OpeningView.ProjectLogoMap;

        /// <summary>
        /// Returns the window index of an open plain dialogue box that is actively waiting for Confirm
        /// (<c>State == 2</c>, <c>(Mode &amp; 0x10) != 0</c>, not a choice, non-empty text, not hidden by a pickup toast),
        /// or <c>-1</c> if none is waiting.
        /// </summary>
        internal static int FindWaitingPlainWindow(Snapshot s, uint hiddenMessages)
        {
            var list = s.Messages;
            for (int i = 0; i < list.Count; i++)
            {
                var m = list[i];
                if (m.State != 2 || (m.Mode & WaitingModeBit) == 0 || IsChoice(m) || m.Text.Length == 0) continue;
                if (m.Window < 32 && (hiddenMessages & (1u << m.Window)) != 0) continue;
                return m.Window;
            }
            return -1;
        }

        internal static bool HasPlainOpenMessage(Snapshot s, uint hiddenMessages) =>
            FindWaitingPlainWindow(s, hiddenMessages) >= 0;

        /// <summary>True while the game's tutorial controller (slot 0x16) is active.</summary>
        internal static bool TutorialActive(Snapshot s) => (s.Menus.MainMask & TutorialMenuMask) != 0;

        /// <summary>True for the sphere grid opened by the tutorial controller (slots 0x16 + 0x13).</summary>
        internal static bool TutorialGridOpen(Snapshot s) =>
            s.SphereGrid.Open && (s.Menus.MainMask & (TutorialMenuMask | GridMenuMask)) == (TutorialMenuMask | GridMenuMask);

        /// <summary>
        /// Returns the window index of a tutorial message that is open and waiting for Confirm. The tutorial's
        /// messages are <c>State == 2</c> with or without the usual <c>0x10</c> waiting bit, so the tutorial
        /// controller slot (or its grid) must be active; ordinary cutscene windows keep the stricter
        /// <see cref="FindWaitingPlainWindow"/> rule. Choices are never returned.
        /// </summary>
        internal static int FindTutorialMessageWindow(Snapshot s, uint hiddenMessages)
        {
            if (!TutorialActive(s) && !TutorialGridOpen(s)) return -1;
            var list = s.Messages;
            for (int i = 0; i < list.Count; i++)
            {
                var m = list[i];
                if (m.State != 2 || IsChoice(m) || m.Text.Length == 0) continue;
                if (m.Window < 32 && (hiddenMessages & (1u << m.Window)) != 0) continue;
                return m.Window;
            }
            return -1;
        }

        internal static bool CanStartInEngine(Snapshot? s, bool movieActive, bool uiBlocked, int minigame = 0) =>
            s != null
            && !movieActive
            && !uiBlocked
            && !SceneHold.PlayerControl(s.World) // lane B444: a held scene (a recorded sphere) can be skipped
            && !s.World.Battle
            && !s.World.Paused
            && !IsTitleOrBootMap(s.World.Map)
            && NotCutsceneReason(s) == StopReason.None
            && !MinigameLoop(minigame)
            && !HasBlockingMenu(s)
            && !HasChoice(s);

        internal TriggerResult OnChord(
            Snapshot? s,
            bool movieActive,
            Func<bool>? skipMovie,
            bool uiBlocked,
            double currentSpeed,
            Action<double>? setSpeed,
            Action<int>? clearTap = null,
            Func<double>? clock = null,
            bool tutorialOnly = false,
            bool fromButton = false,
            int frame = -1,
            int minigame = 0)
        {
            if (Active)
            {
                // Review finding 7: a button click and Ctrl+Shift+Right in the same frame must not cancel each other.
                if (fromButton || (frame >= 0 && frame == _buttonStartFrame))
                    return TriggerResult.Ignored;
                Cancel(setSpeed, StopReason.UserCancel, clearTap, currentSpeed);
                return TriggerResult.Cancelled;
            }
            if (uiBlocked) return TriggerResult.Ignored;
            if (movieActive)
                return skipMovie != null && skipMovie() ? TriggerResult.SkippedMovie : TriggerResult.Ignored;
            if (!CanStartInEngine(s, false, false, minigame)) return TriggerResult.Ignored;
            Active = true;
            _buttonStartFrame = fromButton && frame >= 0 ? frame : -1;
            _tutorialOnly = tutorialOnly;
            SavedSpeed = currentSpeed > 0 ? currentSpeed : 1.0;
            LastStop = StopReason.None;
            _ownTaps = 0;
            _nativePresses = 0;
            _nativeAt = s != null ? s.Update : 0;
            _hasControlSince = false;
            _controlSinceUpdate = 0;
            _confirmer.ResetAll();
            _skippedMidMovie = false;
            _clock = clock;
            _hasProgress = false;
            _progressKey = 0;
            _progressAt = (_clock ?? Now)();
            _lastUpdate = null;
            _updateAt = _progressAt;
            _still = 0;
            _tutorialHasTapped = false;
            _tutorialLastTapUpdate = 0;
            _handPicked = false;
            ResetWaitingWindow();
            if (s != null)
            {
                _progressKey = ProgressKey(s);
                _hasProgress = true;
            }
            setSpeed?.Invoke(SkipSpeed);
            return TriggerResult.Started;
        }

        internal bool Cancel(
            Action<double>? setSpeed,
            StopReason reason = StopReason.UserCancel,
            Action<int>? clearTap = null,
            double? currentSpeed = null)
        {
            if (!Active) return false;
            Active = false;
            _buttonStartFrame = -1;
            _tutorialOnly = false;
            LastStop = reason;
            _hasControlSince = false;
            _skippedMidMovie = false;
            _hasProgress = false;
            _clock = null;
            ResetWaitingWindow();
            clearTap?.Invoke(ConfirmScan);
            clearTap?.Invoke(PcMenuRouting.CancelScan); // lane B196: a tutorial section's Cancel tap
            // The skip's own speed goes back to the player's. A speed picked by hand while it ran stays: told so by
            // NoteHandSpeed, or (paths that predate it) seen as a speed that is no longer the skip's.
            if (!_handPicked && (currentSpeed == null || Math.Abs(currentSpeed.Value - SkipSpeed) <= 1e-6))
                setSpeed?.Invoke(SavedSpeed);
            _handPicked = false;
            return true;
        }

        /// <summary>
        /// Lane B215: a speed chosen by hand while the skip runs (the operations menu's Speed row, a mod's speed
        /// request, the developer panel). The skip leaves it alone from here and it stays when the skip ends. Before
        /// this the skip knew a hand-picked speed only by its value, which cannot tell a hand-picked top speed from
        /// the skip's own.
        /// </summary>
        internal void NoteHandSpeed() => _handPicked = true;

        private void ResetWaitingWindow()
        {
            _confirmer.Reset();
            _tutorialWaitingWindow = -1;
            _tutorialWaitingUpdate = 0;
            _tutorialWaitingCount = 0;
        }

        private static double Now() => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;

        private static ulong Mix(ulong h, ulong v) => (h ^ v) * 1099511628211UL;

        /// <summary>
        /// The tutorial state whose change counts as progress (never the update counter): the map, the story, the
        /// running event's name, the menus, the grid, and every open window's state, text bytes, choice and pick.
        /// The running event's frame (<see cref="World.EventFrame"/>) counts only while no window is open: it goes
        /// up every update an event runs, so with a tutorial line that never advanced it still changed this key and
        /// the stall stop never fired (lane B215; lane B213 found the same in the self-test's key). With no window a
        /// demonstration may play on in silence, and the frame is the only sign that it does.
        /// </summary>
        internal static ulong ProgressKey(Snapshot s)
        {
            ulong h = 14695981039346656037UL;
            h = Mix(h, s.World.Map);
            h = Mix(h, s.World.Story);
            h = Mix(h, TextHash(s.World.Event));
            if (!HasOpenWindow(s)) h = Mix(h, s.World.EventFrame);
            h = Mix(h, s.World.PlayerControl ? 1UL : 0UL);
            h = Mix(h, s.World.MapChange ? 2UL : 0UL);
            h = Mix(h, s.World.SceneLoading ? 4UL : 0UL);
            h = Mix(h, s.Menus.MainMask);
            h = Mix(h, s.SphereGrid.Open ? 1UL : 0UL);
            h = Mix(h, s.SphereGrid.Cursor);
            h = Mix(h, s.SphereGrid.Current);
            h = Mix(h, (ulong)s.SphereGrid.Nodes.Count);
            var list = s.Messages;
            for (int i = 0; i < list.Count; i++)
            {
                var m = list[i];
                if (m.State == 0) continue; // a closed window is no state: its bytes may already be the next line's
                h = Mix(h, m.Window);
                h = Mix(h, m.State);
                h = Mix(h, m.Mode);
                h = Mix(h, m.Flags);
                h = Mix(h, unchecked((ulong)(m.Choice + 1)));
                h = Mix(h, unchecked((ulong)(m.Picked + 1)));
                var text = m.Text;
                for (int k = 0; k < text.Length; k++) h = Mix(h, text[k]);
            }
            return h;
        }

        /// <summary>FNV-1a over a string's characters (0 for null or empty), allocating nothing.</summary>
        internal static ulong TextHash(string? text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < text.Length; i++) h = (h ^ (ushort)text[i]) * 1099511628211UL;
            return h;
        }

        /// <summary>True while a message window is open or opening (its state nonzero).</summary>
        private static bool HasOpenWindow(Snapshot s)
        {
            var list = s.Messages;
            for (int i = 0; i < list.Count; i++) if (list[i].State != 0) return true;
            return false;
        }

        /// <summary>
        /// Lane B196: the key a tutorial tap sends. A message waiting gets Confirm. A tutorial section (Aeons, Customize,
        /// Overdrive: an interactive menu the controller runs) with nothing waiting gets Cancel, which backs out of it as
        /// the player would; the controller then ends and restores the player's save itself (<c>TkMenuCtrlTuto</c>
        /// state 10), so the state after a skip is the state after playing it through. Anything else (the grid's
        /// demonstrations, the final confirmation) gets Confirm as before.
        /// </summary>
        internal static int TutorialKey(Snapshot s, bool messageWaiting) =>
            !messageWaiting && TutorialActive(s) && (s.Menus.MainMask & TutorialSectionMask) != 0
                ? PcMenuRouting.CancelScan : ConfirmScan;

        /// <summary>
        /// Advances the tutorial with the game's own Confirm key. Tutorial messages are state 2 with or without
        /// the usual waiting bit; the tutorial's grid demonstrations and final confirmation have no message at
        /// all, so those states get the same plain Confirm a player would press. The hold is the tutorial's
        /// observed two updates so an 8x tap is not missed.
        /// </summary>
        private bool TutorialConfirm(Snapshot s, uint hiddenMessages, Action<int, int>? tapConfirm)
        {
            int waitingWindow = FindTutorialMessageWindow(s, hiddenMessages);
            if (waitingWindow >= 0)
            {
                if (waitingWindow != _tutorialWaitingWindow)
                {
                    _tutorialWaitingWindow = waitingWindow;
                    _tutorialWaitingUpdate = s.Update;
                    _tutorialWaitingCount = 1;
                    return false;
                }
                if (s.Update != _tutorialWaitingUpdate)
                {
                    _tutorialWaitingUpdate = s.Update;
                    _tutorialWaitingCount++;
                }
                if (_tutorialWaitingCount < WaitingConfirmSnapshots) return false;
            }
            else
            {
                _tutorialWaitingWindow = -1;
                _tutorialWaitingUpdate = 0;
                _tutorialWaitingCount = 0;
            }
            if (_tutorialHasTapped && unchecked(s.Update - _tutorialLastTapUpdate) < TutorialTapGapUpdates) return false;
            _tutorialHasTapped = true;
            _tutorialLastTapUpdate = s.Update;
            _tutorialWaitingWindow = -1;
            _tutorialWaitingUpdate = 0;
            _tutorialWaitingCount = 0;
            tapConfirm?.Invoke(TutorialKey(s, waitingWindow >= 0), TutorialTapHoldUpdates);
            return true;
        }

        /// <summary>
        /// Advances an active fast-forward. Runs in <c>GameHost.Update()</c> after <c>View.Refresh</c> and before
        /// <c>GameInput.Poll</c>, so any stop condition clears queued Confirm taps in the same frame before native
        /// input is dispatched. The window's focus is not an input (lane B322): the taps go in an unfocused window too,
        /// through the host's auto-input hold <c>PauseView</c> keeps while the skip runs.
        /// <para>Lane B344: <paramref name="nativePresses"/> is the native pacer's press count for this skip (<c>-1</c>: no
        /// pacer, C# taps every plain line as before). With the pacer, plain lines are its job: it presses Confirm on
        /// the game's own updates, one update down and one up, and never on an update a choice or number entry is open
        /// (<paramref name="nativeChoice"/>, which stops the skip as <see cref="StopReason.Choice"/>). C# taps a plain
        /// line only after it waited <see cref="NativeFallbackUpdates"/> with no native press. The tutorial keeps C#'s
        /// own taps (the pacer leaves the menu slots alone).</para>
        /// </summary>
        internal StopReason Tick(
            Snapshot? s,
            bool movieActive,
            bool uiBlocked,
            uint hiddenMessages,
            Action<double>? setSpeed,
            Action<int, int>? tapConfirm,
            Action<int>? clearTap = null,
            Func<bool>? skipMovie = null,
            double? currentSpeed = null,
            Func<double>? clock = null,
            long nativePresses = -1,
            bool nativeChoice = false,
            int minigame = 0)
        {
            if (!Active) return StopReason.None;
            if (nativePresses >= 0 && s != null && nativePresses != _nativePresses)
            {
                _nativePresses = nativePresses;
                _nativeAt = s.Update;
                _confirmer.Reset();
            }
            if (uiBlocked)
            {
                Cancel(setSpeed, StopReason.Ui, clearTap, currentSpeed);
                return StopReason.Ui;
            }
            if (s == null) return StopReason.None;

            if (movieActive)
            {
                clearTap?.Invoke(ConfirmScan);
                clearTap?.Invoke(PcMenuRouting.CancelScan);
                ResetWaitingWindow();
                if (skipMovie == null)
                {
                    Cancel(setSpeed, StopReason.Movie, clearTap, currentSpeed);
                    return StopReason.Movie;
                }
                if (!_skippedMidMovie && skipMovie())
                    _skippedMidMovie = true;
                return StopReason.None;
            }
            _skippedMidMovie = false;

            StopReason notScene = NotCutsceneReason(s);
            StopReason stop = IsTitleOrBootMap(s.World.Map) ? StopReason.Title
                : notScene != StopReason.None ? notScene
                : MinigameLoop(minigame) ? StopReason.Minigame
                : s.World.Battle ? StopReason.Battle
                : s.World.Paused ? StopReason.Paused
                : HasNameEntry(s) ? StopReason.NameEntry
                : HasBlockingMenu(s) ? StopReason.Menu
                : nativeChoice || HasChoice(s) ? StopReason.Choice
                : StopReason.None;

            if (stop != StopReason.None)
            {
                Cancel(setSpeed, stop, clearTap, currentSpeed);
                return stop;
            }

            bool tutorial = TutorialActive(s) || TutorialGridOpen(s);
            if (_tutorialOnly && !tutorial)
            {
                Cancel(setSpeed, StopReason.TutorialEnd, clearTap, currentSpeed);
                return StopReason.TutorialEnd;
            }
            if (tutorial && !s.World.PlayerControl)
            {
                ulong key = ProgressKey(s);
                double now = (clock ?? _clock ?? Now)();
                // Lane B322: the clock counts the game's running time only. While the game stands still (held while the
                // window is minimized with "Pause while minimized": the snapshot's update counter does not move)
                // nothing can progress, so that time is not counted and the clock waits for the game.
                if (_lastUpdate != s.Update)
                {
                    // the time since the last update (the chord's own snapshot, to start with) the game was not running
                    _still += Math.Max(0, now - StillGrace - _updateAt);
                    _lastUpdate = s.Update;
                    _updateAt = now;
                }
                double stalledFor = now - _progressAt - _still - Math.Max(0, now - StillGrace - _updateAt);
                if (!_hasProgress || key != _progressKey)
                {
                    _hasProgress = true;
                    _progressKey = key;
                    _progressAt = now;
                    _still = 0;
                }
                else if (stalledFor >= StallSeconds)
                {
                    Cancel(setSpeed, StopReason.Stalled, clearTap, currentSpeed);
                    return StopReason.Stalled;
                }
            }

            if (SceneHold.PlayerControl(s.World) && !s.World.MapChange && !s.World.SceneLoading)
            {
                clearTap?.Invoke(ConfirmScan);
                clearTap?.Invoke(PcMenuRouting.CancelScan);
                ResetWaitingWindow();
                if (!_hasControlSince)
                {
                    _hasControlSince = true;
                    _controlSinceUpdate = s.Update;
                }
                else if (unchecked(s.Update - _controlSinceUpdate) >= ControlHoldUpdates)
                {
                    Cancel(setSpeed, StopReason.Control, clearTap, currentSpeed);
                    return StopReason.Control;
                }
                return StopReason.None;
            }
            _hasControlSince = false;

            if (SceneHold.PlayerControl(s.World) || s.World.MapChange || s.World.SceneLoading)
            {
                ResetWaitingWindow();
                return StopReason.None;
            }

            bool tapped;
            if (tutorial) tapped = TutorialConfirm(s, hiddenMessages, tapConfirm);
            else if (nativePresses < 0) tapped = _confirmer.Tick(s, hiddenMessages, tapConfirm);
            else if (unchecked(s.Update - _nativeAt) < NativeFallbackUpdates)
            {
                _confirmer.Reset();
                tapped = false;
            }
            else
            {
                tapped = _confirmer.Tick(s, hiddenMessages, tapConfirm);
                if (tapped) _nativeAt = s.Update;
            }
            if (tapped) _ownTaps++;
            return StopReason.None;
        }
    }
}
