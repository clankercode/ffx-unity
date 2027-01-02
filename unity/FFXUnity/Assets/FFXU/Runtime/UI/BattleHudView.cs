using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.Battle.Overdrive;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// The battle's standing UI: the turn order bar (<see cref="CtbBar"/>) down the right edge with the battlers'
    /// live avatars (<see cref="BattlePortraits"/>), the party's gauges under it, and the damage numbers. It also
    /// refreshes what the battle views share (<see cref="BattleData"/>) before any of them renders.
    ///
    /// Everything anchored to the screen sits in <see cref="BattleLayout.Container"/>.
    /// </summary>
    internal sealed class BattleHudView
    {
        internal const int FirstMonster = 20;
        private readonly VisualElement _root, _safe, _party, _enemyOd;
        private readonly BattlePortraits _portraits = new();
        private readonly CtbBar _bar;
        /// <summary>Lane B28: the Overdrive mini-games' screens.</summary>
        private readonly OverdriveScreens _overdrive;
        internal OverdriveScreens Overdrive => _overdrive;
        /// <summary>Lane B52: the battle's idle cameras (read only while the toolbar's setting or the trace asks).</summary>
        private readonly BattleCameras _cameras = new();
        internal BattleCameras Cameras => _cameras;
        private readonly BattleCameraBar _cameraBar;
        internal BattleCameraBar CameraBar => _cameraBar;
        private readonly List<Gauge> _gauges = new();
        private readonly List<int> _gaugeActors = new();
        private readonly List<EnemyGauge> _enemyGauges = new();
        private readonly List<int> _enemyGaugeActors = new();
        private int _enemyOdLookRevision = -1;
        // ---- lane mp-duel-battle-ui: a duel's two teams. None of it exists before the first duel ------------------------
        /// <summary>The opponents' panel, at the top left: the corner across from the player's own.</summary>
        private VisualElement _rivals;
        private Label _rivalsTitle, _partyTitle;
        private readonly List<Gauge> _rivalGauges = new();
        private readonly List<int> _rivalActors = new();
        /// <summary>The command window and the help box over it, whichever is higher: the opponents' panel ends above them.</summary>
        private VisualElement _command, _help;
        private bool _duel;
        private int _sidesVersion = -1;
        private const float RivalsTop = 44f, RivalsGap = 8f, RivalsLeast = 0.75f, UnderStatusLine = 80f, RivalsFloor = 0.2f;
        /// <summary>The opponents' panel never grows past this (a long name ellipsizes; the turn order stays clear).</summary>
        internal const float RivalsWidthCap = 380f;
        internal const string DuelClass = "battle-duel", RivalsClass = "battle-rivals";
        /// <summary>
        /// Lane B272: set by <c>FFXU.Modding.ModRuntime</c>; returns true when the bundled <c>encounters</c> mod is
        /// already drawing a floating window (including Overdrive bar) for monster <c>actorIndex</c>, so
        /// <see cref="BattleHudView"/> does not draw a duplicate bar.
        /// </summary>
        internal static System.Func<int, bool> EnemyOverdriveCoveredByMod;

        /// <summary>
        /// The Overdrive gauges as drawn, for the checks: per shown party row its actor, the fill (0..1) and whether it
        /// glows (lane B21).
        /// </summary>
        internal IEnumerable<(int Actor, float Fill, bool Glows)> Overdrives()
        {
            for (int i = 0; i < _gaugeActors.Count && i < _gauges.Count; i++)
                yield return (_gaugeActors[i], _gauges[i].LimitShown, _gauges[i].LimitGlows);
        }

        /// <summary>For the checks (lane B272): enemy Overdrive gauges drawn by the native HUD fallback.</summary>
        internal IEnumerable<(int Actor, float Fill, bool Glows)> EnemyOverdrives()
        {
            for (int i = 0; i < _enemyGaugeActors.Count && i < _enemyGauges.Count; i++)
                yield return (_enemyGaugeActors[i], _enemyGauges[i].LimitShown, _enemyGauges[i].LimitGlows);
        }
        internal int EnemyOverdriveCount => _enemyGaugeActors.Count;
        /// <summary>For the checks: the battlers in the player's own panel and, in a duel, in the opponents'.</summary>
        internal IReadOnlyList<int> PartyActors => _gaugeActors;
        internal IReadOnlyList<int> RivalActors => _rivalActors;
        internal VisualElement PartyPanel => _party;
        internal VisualElement RivalsPanel => _rivals;
        private readonly List<Pop> _pops = new(64);
        private readonly List<Renderer> _popRenderers = new();
        private int _popCount;
        private bool _battle;
        internal int VisibleNumbers => _popCount;
        /// <summary>For the checks (lane B330): the speed the game is taken to run at, above 0 (else its own).</summary>
        internal float SpeedForTest;
        // ---- lane B330: the numbers as kept from one update to the next -------------------------------------------
        /// <summary>
        /// The numbers drawn, the oldest first: FFXU's copies of the ones the game dropped, then the game's in its list's
        /// order. A newer number over one battler stacks over the older ones (<see cref="Pop.Above"/>).
        /// </summary>
        private List<Pop> _tracked = new(64);
        private List<Pop> _popOrder = new(64);
        private Pop[] _popOf = new Pop[32];
        /// <summary>Real time (ticks) the game ran since the numbers were last read (<see cref="PopClock"/>).</summary>
        private PopClock _popClock;
        private bool _popFast;
        /// <summary>
        /// Lane B330: the numbers are timed, the battle's screen being shown. Under the game's own menu they are not
        /// read and hold, as under a pause: they come back as they were, not aged for a time nobody saw them.
        /// </summary>
        private bool _popTimed;
        private int _popMap = -1, _popLook = -1;
        private string _popLevel = null;
        // lane B472: a number alive when a battle's updates stopped may be listed again in the next battle's first
        // ones (a battle begun from the field empties the game's list; an event battle following one may not). That
        // battle's first read takes them as ghosts: each keeps a pop that is never drawn while the game lists it
        private bool _popInBattle, _popGhostRead;
        private readonly List<Pop> _ghosts = new(4);
        /// <summary>For the checks: a drawn damage number's battler, text, visibility and placed position/box.</summary>
        internal bool PopInfo(int index, out int battler, out string text, out bool shown, out Rect bound, out float left, out float top)
        {
            if ((uint)index >= (uint)_popCount)
            {
                battler = -1; text = ""; shown = false; bound = default; left = top = float.NaN;
                return false;
            }
            var p = _tracked[index];
            battler = p.Battler;
            text = p.Label.text ?? "";
            shown = p.Label.style.display.value != DisplayStyle.None;
            bound = p.Label.worldBound;
            left = p.Label.style.left.value.value;
            top = p.Label.style.top.value.value;
            return true;
        }
        /// <summary>For the checks: the bar's rows, the avatars with a picture, and the cells drawn so far.</summary>
        internal CtbBar Bar => _bar;
        internal BattlePortraits Portraits => _portraits;
        internal static BattleHudView Current { get; private set; }
        /// <summary>The HUD's root element (lane B425: its panel gives the screen the HUD's panels are measured in).</summary>
        internal VisualElement Root => _root;

        /// <summary>
        /// Lane B320: appends live screen bounds (in <paramref name="layer"/>'s local coordinates) of the active battle
        /// HUD panels (CTB bar, party HP/MP panel, command menu, battle camera bar, help banner) into
        /// <paramref name="into"/> without allocating.
        /// </summary>
        public static void CollectAvoidRects(VisualElement layer, List<Rect> into)
        {
            if (layer == null || into == null) return;
            var hud = Current;
            if (hud != null && hud.Shown)
            {
                AddElement(layer, hud._bar?.RootElement, into);
                AddElement(layer, hud._party, into);
                AddElement(layer, hud._enemyOd, into);
                if (hud._duel) AddElement(layer, hud._rivals, into);
            }
            var camBound = BattleCameraBar.DrawnBound;
            if (camBound.width > 0f && camBound.height > 0f) into.Add(layer.WorldToLocal(camBound));
            var menu = Ui.Instance?.Battle;
            if (menu != null)
            {
                AddElement(layer, menu.Panel, into);
                AddElement(layer, menu.TabsElement, into);
                AddElement(layer, menu.HelpBox, into);
            }
        }

        /// <summary>
        /// Lane B349: appends directional keep-out rectangles of all visible battle HUD panels (CTB bar pushes left,
        /// party HP / command menu / tabs / help box push up, camera bar and enemy OD fallback push down) into
        /// <paramref name="into"/> without allocating.
        /// </summary>
        public static void CollectKeepOuts(VisualElement layer, List<HudKeepOut> into)
        {
            if (layer == null || into == null) return;
            var hud = Current;
            if (hud != null && hud.Shown)
            {
                AddKeepOut(layer, hud._bar?.RootElement, HudAvoidDir.Left, into);
                AddKeepOut(layer, hud._party, HudAvoidDir.Up, into);
                AddKeepOut(layer, hud._enemyOd, HudAvoidDir.Down, into);
                if (hud._duel) AddKeepOut(layer, hud._rivals, HudAvoidDir.Down, into);
            }
            var camBound = BattleCameraBar.DrawnBound;
            if (camBound.width > 1f && camBound.height > 1f)
            {
                var r = layer.WorldToLocal(camBound);
                if (r.width > 1f && r.height > 1f) into.Add(new HudKeepOut(r, HudAvoidDir.Down, screenEdge: true));
            }
            var menu = Ui.Instance?.Battle;
            if (menu != null && menu.PanelOpen)
            {
                AddKeepOut(layer, menu.Panel, HudAvoidDir.Up, into);
                AddKeepOut(layer, menu.TabsElement, HudAvoidDir.Up, into);
                AddKeepOut(layer, menu.HelpBox, HudAvoidDir.Up, into);
            }
        }

        private static void AddKeepOut(VisualElement layer, VisualElement el, HudAvoidDir dir, List<HudKeepOut> into)
        {
            if (HudAvoidance.TryElementRect(el, layer, out Rect r))
                into.Add(new HudKeepOut(r, dir, screenEdge: true));
        }

        private static void AddElement(VisualElement layer, VisualElement el, List<Rect> into)
        {
            if (HudAvoidance.TryElementRect(el, layer, out Rect r)) into.Add(r);
        }
        /// <summary>For the cost check: the bar and its avatars off, and the time and allocations of their code.</summary>
        internal bool BarEnabled = true;
        internal static bool Measure;
        internal static long MeasuredTicks, MeasuredBytes;
        /// <summary>The same time by part: the bar's rows per update, its motion per frame (the avatars count their own).</summary>
        internal static long RenderTicks, TickTicks;

        internal BattleHudView(VisualElement root)
        {
            _root = root;
            Current = this;
            var sheet = Resources.Load<StyleSheet>("ffxu-battle");
            if (sheet != null) root.styleSheets.Add(sheet);
            _safe = BattleLayout.Container(root);
            _bar = new CtbBar(_safe, _portraits, (actor, confirm) => BattleData.Shared.PickTarget?.Invoke(actor, confirm),
                actor => BattleData.Shared.HoverTarget?.Invoke(actor));
            _party = Ui.Panel(_safe, "battle-party");
            _party.AddToClassList("battle-party");
            _party.style.right = BattleLayout.Margin; _party.style.bottom = BattleLayout.Margin;
            Ui.Show(_party, false);
            _enemyOd = Ui.Panel(_safe, "battle-enemy-od");
            _enemyOd.AddToClassList("battle-enemy-od");
            _enemyOd.EnableInClassList("enemy-od-classic", Looks.LiveLook.Classic);
            _enemyOd.style.left = BattleLayout.Margin; _enemyOd.style.top = 44f;
            Ui.Show(_enemyOd, false);
            _overdrive = new OverdriveScreens(_safe);
            _cameraBar = new BattleCameraBar(_safe, _cameras);
        }

        internal void Render(Snapshot s, UiText text)
        {
            var data = BattleData.Shared;
            data.Refresh(text.Game, s, text);
            bool battle = s.World.Battle && !s.Menus.BattleEnd.Open && !s.Menus.EscMenu;
            int count = 0, rivals = 0;
            _gaugeActors.Clear();
            _rivalActors.Clear();
            bool duel = battle && BattleSides.IsDuel;
            if (duel != _duel || duel && _sidesVersion != BattleSides.Version) SplitTeams(duel);
            if (battle)
            {
                int acting = data.View.ActingActor != BattleView.NoActor ? data.View.ActingActor
                    : s.Menus.BattleWindow != 0 ? s.Menus.BattleCharacter : -1;
                foreach (var b in s.Battlers)
                {
                    if (duel)
                    {
                        // everybody who fights is in the duel until its end; nobody else is on the screen
                        if (BattleSides.TeamOf(b.Index) == BattleSides.NoTeam) continue;
                        if (BattleSides.IsFoeOfViewer(b.Index))
                        {
                            if (rivals == _rivalGauges.Count) _rivalGauges.Add(new Gauge(_rivals));
                            _rivalActors.Add(b.Index);
                            _rivalGauges[rivals++].Show(data.Name(s, text, b.Index), b, b.Index == acting, data.View.Find(b.Index));
                            continue;
                        }
                    }
                    else if (!b.Exists || b.Index >= FirstMonster) continue;
                    if (count == _gauges.Count) _gauges.Add(new Gauge(_party));
                    _gaugeActors.Add(b.Index);
                    _gauges[count++].Show(data.Name(s, text, b.Index), b, b.Index == acting, data.View.Find(b.Index));
                }
            }
            for (int i = count; i < _gauges.Count; i++) Ui.Show(_gauges[i].Root, false);
            Ui.Show(_party, count > 0);
            if (duel)
            {
                for (int i = rivals; i < _rivalGauges.Count; i++) Ui.Show(_rivalGauges[i].Root, false);
                Ui.Show(_rivals, rivals > 0);
                PlaceRivals();
            }
            RenderEnemyOverdrives(s, text, data, battle);

            // the bar takes the edge above the gauges
            float top = BattleLayout.Margin, room = BarRoom(count > 0);
            long ticks = 0, bytes = 0;
            if (Measure) { ticks = System.Diagnostics.Stopwatch.GetTimestamp(); bytes = AllocCounter.TotalBytes(); }
            _bar.Place(top, BattleLayout.Margin);
            _bar.Render(s, text, data, battle && BarEnabled, room);
            if (Measure)
            {
                long took = System.Diagnostics.Stopwatch.GetTimestamp() - ticks;
                MeasuredTicks += took; RenderTicks += took;
                long allocated = AllocCounter.Since(bytes);
                if (allocated >= 0) { if (MeasuredBytes >= 0) MeasuredBytes += allocated; }
                else MeasuredBytes = -1;
            }
            _overdrive.Render(text.Game, s);
            // lane B425: the KO framing needs to know the idle shot is showing while a body lies
            _cameras.Render(text.Game, s, BattleCameras.Trace || BattleCameraBar.Enabled || FFXU.Runtime.Cameras.KoFraming.WantsCameras);
            // the status line ("Stole Grenade!") sits under the top middle too: the toolbar stands back while it shows
            // (read only while the toolbar is on, so with it off nothing more is asked of the game)
            _cameraBar.Render(s, text.Game, BattleCameraBar.Enabled && text.BattleStatus(s).Length != 0);
            if (_battle && !s.World.Battle) _portraits.Clear();
            _battle = s.World.Battle;

            // lane B330: the numbers, tracked from one update to the next; nothing is shown here, only hidden
            // (<see cref="PlaceFollowers"/> shows a number's label in the frame it places it)
            NumbersBefore();
            double speed = SpeedForTest > 0f ? SpeedForTest : Effects.RunningSpeedNow.Of(text.Game);
            bool fast = Effects.UpdateCursor.Steps(speed);
            ReadPops(s, fast, battle, GameHost.Instance?.View.Alpha ?? 1f, GameHost.Instance?.View.Cut ?? true);
            bool any = _popCount != 0;
            for (int i = 0; i < _pops.Count; i++) if (!any || !_pops[i].Drawn) HidePop(_pops[i]);
            NumbersAfter();
        }

        /// <summary>The height the turn order bar has over the party's gauges.</summary>
        internal float BarRoom(bool party) => _safe.layout.height - BattleLayout.Margin - BattleLayout.Margin - 12
            - (party ? float.IsNaN(_party.layout.height) ? 150 : _party.layout.height : 0);

        /// <summary>
        /// Lane mp-duel-battle-ui: the gauges for two teams, or for the one party again. The player's own team stays where
        /// the party is, under a title; the opponents get a panel of their own. After a duel the party's panel holds
        /// exactly what it did before it.
        /// </summary>
        private void SplitTeams(bool duel)
        {
            _duel = duel;
            _sidesVersion = BattleSides.Version;
            _party.EnableInClassList(DuelClass, duel);
            if (!duel)
            {
                _partyTitle?.RemoveFromHierarchy();
                if (_rivals != null) Ui.Show(_rivals, false);
                RestoreEnemyOd();
                return;
            }
            if (_rivals == null)
            {
                _rivals = Ui.Panel(_safe, "battle-rivals");
                _rivals.AddToClassList(RivalsClass);
                _rivals.style.left = BattleLayout.Margin;
                _rivals.style.maxWidth = RivalsWidthCap;
                _rivals.style.transformOrigin = new TransformOrigin(0, 0);
                _rivals.RegisterCallback<GeometryChangedEvent>(OnBattleGeometry);
                _safe.RegisterCallback<GeometryChangedEvent>(OnBattleGeometry);
                _rivalsTitle = Ui.Label(_rivals, "duel-title");
                _partyTitle = Ui.Label(_party, "duel-title");
            }
            _party.Insert(0, _partyTitle);
            int own = BattleSides.ViewerTeam;
            Ui.Text(_partyTitle, BattleSides.TitleOf(own));
            Ui.Text(_rivalsTitle, BattleSides.TitleOf(1 - own));
        }

        /// <summary>
        /// The opponents' panel under the booster badges and above the command window: at 16:9 the longest command list
        /// leaves it its room. Where there is less (a large Interface scale) it gets a little smaller, and where that is not
        /// enough it stands beside the window while that is open, under the status line — unless that would cross the turn
        /// order, in which case it scales down instead. The first frame has no layout yet; <see cref="OnBattleGeometry"/>
        /// places it again once the panels have a size. While it holds the top-left corner the enemy overdrive gauge moves
        /// under it.
        /// </summary>
        private void PlaceRivals()
        {
            if (_placing || _rivals == null) return;
            _placing = true;
            try { PlaceRivalsNow(); }
            finally { _placing = false; }
        }

        private bool _placing;

        private void OnBattleGeometry(GeometryChangedEvent _) => PlaceRivals();

        private void WatchLayout(ref VisualElement slot, string name)
        {
            if (slot != null) return;
            slot = _safe.Q(name);
            slot?.RegisterCallback<GeometryChangedEvent>(OnBattleGeometry);
        }

        private void PlaceRivalsNow()
        {
            WatchLayout(ref _command, "battle-command");
            WatchLayout(ref _help, "battle-help-box");
            float left = BattleLayout.Margin, top = RivalsTop, scale = 1f;
            if (Ui.Instance?.Boosters?.BadgeElement is { } badge && badge.style.display.value != DisplayStyle.None && badge.layout.height > 0)
                top = Mathf.Max(top, badge.layout.yMax + RivalsGap);
            float height = _rivals.layout.height, width = _rivals.layout.width;
            float room = Mathf.Min(TopOf(_command), TopOf(_help)) - RivalsGap - top;
            bool slid = false;
            if (height > 0 && width > 0 && height > room)
            {
                float fit = room > 1f ? room / height : RivalsFloor;
                if (fit < RivalsLeast)
                {
                    float slide = Mathf.Max(RightOf(_command), RightOf(_help)) + RivalsGap;
                    float ctb = CtbLeft();
                    // sliding beside a weapon grid can land on the turn order: stay above the window and shrink
                    if (ctb > 0 && slide + width + RivalsGap > ctb) scale = fit;
                    else
                    {
                        left = slide;
                        top = Mathf.Max(top, UnderStatusLine);
                        scale = 1f;
                        slid = true;
                    }
                }
                else scale = fit;
            }
            float ctbLeft = CtbLeft();
            if (!slid && ctbLeft > 0 && width > 0 && left + width + RivalsGap > ctbLeft)
                scale = Mathf.Min(scale, Mathf.Max((ctbLeft - RivalsGap - left) / width, RivalsFloor));
            if (_rivals.style.left.value.value != left) _rivals.style.left = left;
            if (_rivals.style.top.value.value != top) _rivals.style.top = top;
            if (_rivals.style.scale.value.value.x != scale) _rivals.style.scale = new Scale(new Vector3(scale, scale, 1));
            bool shown = _rivals.style.display.value != DisplayStyle.None;
            if (shown && !slid && height > 0) PlaceEnemyOd(top + height * scale + RivalsGap);
            else RestoreEnemyOd();
        }

        /// <summary>The turn order's left edge, in the safe area (0 until it has a width).</summary>
        private float CtbLeft()
        {
            float width = _safe.layout.width;
            return width > 0 ? width - BattleLayout.Margin - CtbBar.RowWidth : 0;
        }

        private void PlaceEnemyOd(float top)
        {
            if (_enemyOd.style.left.value.value != BattleLayout.Margin) _enemyOd.style.left = BattleLayout.Margin;
            if (_enemyOd.style.top.value.value != top) _enemyOd.style.top = top;
        }

        private void RestoreEnemyOd() => PlaceEnemyOd(RivalsTop);

        private static bool Stands(VisualElement e) => e != null && e.style.display.value != DisplayStyle.None && e.layout.height > 0;
        private static float TopOf(VisualElement e) => Stands(e) ? e.layout.yMin : float.MaxValue;
        private static float RightOf(VisualElement e) => Stands(e) ? e.layout.xMax : 0;

        /// <summary>Lane B330: FFXU's copies of dropped numbers at most this many; over it, the oldest go first.</summary>
        internal const int MaxLingering = 32;

        /// <summary>
        /// Lane B330, for the damage-number check (<c>--selftest-damage-numbers</c>): on, the numbers' own code (its
        /// clock in <see cref="TickPops"/>, its reading in <see cref="Render"/> and its placing in
        /// <see cref="PlaceFollowers"/>) adds what it allocated (<see cref="AllocCounter"/>: the collector's total
        /// over every thread) to <see cref="Tally"/>, one count per frame, closed by the next clock tick. A frame
        /// that changed a label, making it, setting its text or hiding it (a number born or gone), counts in
        /// <see cref="AllocChangedFrames"/>; every other, once built, in <see cref="AllocSteadyFrames"/>, and the
        /// first of those with bytes are kept in <see cref="BusyFrames"/>. The bytes read -1 in a build that cannot
        /// count. Off (the game), none of it runs.
        /// </summary>
        internal bool CountAllocations;
        internal int AllocFrames, AllocChangedFrames, AllocSteadyFrames, AllocBusy;
        internal long AllocChangedBytes, AllocSteadyBytes;
        /// <summary>
        /// The first steady frames with bytes (at most <see cref="BusyKept"/>), for a look at when: the frame in the
        /// count, its bytes, and the first number then (1000 while the game still listed it, plus its age in tenths
        /// of a clock tick).
        /// </summary>
        internal const int BusyKept = 8;
        internal readonly int[] BusyFrames = new int[BusyKept], BusyBytes = new int[BusyKept], BusyStates = new int[BusyKept];
        private long _allocMark, _allocFrame;
        private bool _allocChanged, _allocOpen;

        /// <summary>Lane B330: the numbers' allocation count so far (see <see cref="CountAllocations"/>).</summary>
        internal AllocTally Tally => new AllocTally(AllocFrames, AllocChangedFrames, AllocChangedBytes, AllocSteadyFrames, AllocSteadyBytes, AllocBusy);

        /// <summary>Lane B330: the numbers' allocation count at one moment; the difference of two is what passed between them.</summary>
        internal readonly struct AllocTally
        {
            /// <summary>The frames counted.</summary>
            public readonly int Frames;
            /// <summary>Of them, the frames that changed a label (made, set its text or hid it: a number born or gone), and their bytes.</summary>
            public readonly int ChangedFrames;
            public readonly long ChangedBytes;
            /// <summary>Of them, the other frames (no label changed), their bytes, and how many of them held any.</summary>
            public readonly int SteadyFrames;
            public readonly long SteadyBytes;
            public readonly int Busy;

            internal AllocTally(int frames, int changedFrames, long changedBytes, int steadyFrames, long steadyBytes, int busy)
            {
                Frames = frames; ChangedFrames = changedFrames; ChangedBytes = changedBytes;
                SteadyFrames = steadyFrames; SteadyBytes = steadyBytes; Busy = busy;
            }
        }

        private void NumbersBefore() { if (CountAllocations) _allocMark = AllocCounter.TotalBytes(); }

        private void NumbersAfter()
        {
            if (!CountAllocations) return;
            if (AllocCounter.Available) _allocFrame += AllocCounter.Since(_allocMark);
        }

        /// <summary>Lane B330: the frame's count goes into <see cref="Tally"/> (see <see cref="CountAllocations"/>).</summary>
        private void CloseAllocFrame()
        {
            long bytes = _allocFrame;
            bool changed = _allocChanged;
            _allocFrame = 0;
            _allocChanged = false;
            AllocFrames++;
            if (changed) { AllocChangedFrames++; AllocChangedBytes += bytes; return; }
            AllocSteadyFrames++;
            AllocSteadyBytes += bytes;
            if (bytes <= 0) return;
            AllocBusy++;
            if (AllocBusy > BusyKept) return;
            int k = AllocBusy - 1;
            var p = _tracked.Count != 0 ? _tracked[0] : null;
            BusyFrames[k] = AllocFrames;
            BusyBytes[k] = (int)System.Math.Min(bytes, int.MaxValue);
            BusyStates[k] = p == null ? -1 : (p.Live ? 1000 : 0) + (int)(p.Real * 10f);
        }

        /// <summary>
        /// Lane B330: reads the game's numbers for a new snapshot (<see cref="TrackNumbers"/>) after what ends them: a
        /// room change or the battle's end (its results or the field again) clears every number, the Classic/Remastered
        /// switch FFXU's copies. Under the game's own menu (<paramref name="battle"/> false) nothing is drawn, as
        /// before; what is tracked waits for the menu to close, its clock held (<see cref="_popTimed"/>).
        /// Lane B472: a battle's first read takes every number then listed as one of the last battle's, never drawn.
        /// </summary>
        internal void ReadPops(Snapshot s, bool fast, bool battle, float alpha, bool cut)
        {
            if (s.World.Map != _popMap || s.World.Level != _popLevel) { _popMap = s.World.Map; _popLevel = s.World.Level; ClearPops(); }
            if (Looks.LiveLook.Revision != _popLook) { _popLook = Looks.LiveLook.Revision; DropLingering(); }
            if (!s.World.Battle || s.Menus.BattleEnd.Open) ClearPops();
            // lane B472: a battle's first read: every number listed was alive when the last battle's updates stopped
            if (s.World.Battle && !_popInBattle) _popGhostRead = true;
            _popInBattle = s.World.Battle;
            _popCount = 0;
            _popTimed = battle;
            if (!battle) return;
            TrackNumbers(s, fast, _popClock.Take(), alpha, cut);
            _popCount = _tracked.Count;
        }

        /// <summary>
        /// Lane B330: the numbers of one new snapshot (<paramref name="s"/>), each continuing the drawn number it is:
        /// the same battler, value, word, colour and style, and an age that did not go back (so a new number with the
        /// same text is another one, never a lingering copy). Numbers the game no longer lists are dropped: at ×1 and
        /// below they go now, as before lane B330; above ×1 (<paramref name="fast"/>) every number is on FFXU's real
        /// clock (<see cref="PopClock"/>), 30 ticks a second from its first update whatever the speed, and a dropped
        /// one stays as FFXU's copy until the clock reaches its life (at most <see cref="MaxLingering"/> of them).
        /// <paramref name="clock"/> is the time since the last read, in ticks; <paramref name="alpha"/> and
        /// <paramref name="cut"/> blend the game's ages at ×1.
        /// </summary>
        internal void TrackNumbers(Snapshot s, bool fast, float clock, float alpha, bool cut)
        {
            var numbers = s.Effects.Numbers;
            int count = numbers.Count;
            if (_popOf.Length < count) System.Array.Resize(ref _popOf, System.Math.Max(count, _popOf.Length * 2));
            var drawn = _tracked;
            for (int i = 0; i < drawn.Count; i++) drawn[i].Seen = false;
            bool legacy = BattlerPoints.Legacy;
            // from ×1 to a faster speed: the game's numbers on screen take their age as it stands to the real clock (no
            // jump). The clock's ticks since the last read timed none of those, so they are not theirs; a number that
            // stayed on the clock through the slower speed gets them, as at every read.
            if (fast && !_popFast)
            {
                for (int i = 0; i < drawn.Count; i++)
                {
                    var p = drawn[i];
                    if (p.OnClock) p.Real += clock;
                    else if (p.Live) p.ToClock(BlendedPopAge(p.PrevAge, p.GameAge, alpha, cut, legacy));
                }
                clock = 0f;
            }
            _popFast = fast;
            if (clock != 0f)
                for (int i = 0; i < drawn.Count; i++) if (drawn[i].OnClock) drawn[i].Real += clock;
            for (int i = 0; i < _ghosts.Count; i++) _ghosts[i].Seen = false;
            // lane B472: this battle's first read: every number the game lists was alive when the last battle's
            // updates stopped, so each takes a pop that is never drawn
            if (_popGhostRead)
            {
                _popGhostRead = false;
                for (int i = 0; i < count; i++)
                {
                    if (numbers[i].Age >= numbers[i].Life) continue;
                    var g = TakePop();
                    g.Born(numbers[i], fast);
                    // Born leaves a reused pop's old key: a ghost takes its own number's, or it never matches
                    g.Value = numbers[i].Value; g.Word = numbers[i].Word; g.Digits = numbers[i].Digits;
                    g.Colour = numbers[i].Colour; g.Style = numbers[i].Style;
                    g.Seen = false; // the loop below lists it, as a carried number
                    _ghosts.Add(g);
                }
            }
            // The game's list is the oldest first, and the oldest is matched first: each number takes the oldest drawn
            // number of its text that can be it. A new one beside an older one of the same text never takes that one's
            // place (matched first, it took the older number's clock and left the older one a new one).
            for (int i = 0; i < count; i++)
            {
                var n = numbers[i];
                // lane B472: a ghost grown older is that number of the last battle again (at any age), never a new one
                Pop ghost = null;
                for (int k = 0; k < _ghosts.Count; k++)
                {
                    var g = _ghosts[k];
                    if (!g.Seen && g.Continues(n) && (ghost == null || g.GameAge > ghost.GameAge)) ghost = g;
                }
                if (ghost != null) { ghost.Listed(n); _popOf[i] = null; continue; }
                // as before lane B330: a number's first update (age 0) and one at or past its life are not drawn. The
                // game unlinks a record past its life, so it lists a number once more, at its life
                if (n.Age < 1 || n.Age >= n.Life) { _popOf[i] = null; continue; }
                Pop best = null;
                for (int t = 0; t < drawn.Count; t++)
                {
                    var p = drawn[t];
                    if (p.Live && !p.Seen && p.Continues(n) && (best == null || p.GameAge > best.GameAge)) best = p;
                }
                if (best == null)
                {
                    best = TakePop();
                    best.Born(n, fast);
                }
                else best.Listed(n);
                _popOf[i] = best;
            }
            for (int i = 0; i < drawn.Count; i++) { var p = drawn[i]; if (p.Live && !p.Seen) p.Live = false; }
            // lane B472: a ghost the game no longer lists is gone for good
            for (int k = _ghosts.Count - 1; k >= 0; k--) if (!_ghosts[k].Seen) { Retire(_ghosts[k]); _ghosts.RemoveAt(k); }
            // the draw order, the oldest first, so the newer stack over the older (Above counts the older ones over a
            // battler): FFXU's copies, then the game's numbers in its order. The game's own numbers go when it drops
            // them; a copy at its life.
            var order = _popOrder;
            order.Clear();
            for (int i = 0; i < drawn.Count; i++)
            {
                var p = drawn[i];
                if (p.Live) continue;
                if (!p.OnClock || p.Real >= p.Life) { Retire(p); continue; }
                // the oldest first: one the game just dropped is the youngest of them
                int k = order.Count;
                order.Add(p);
                while (k > 0 && order[k - 1].Real < p.Real) { order[k] = order[k - 1]; k--; }
                order[k] = p;
            }
            // at most MaxLingering copies: over it the oldest go first (they have been on screen the longest)
            if (order.Count > MaxLingering)
            {
                for (int i = 0; i < order.Count - MaxLingering; i++) Retire(order[i]);
                order.RemoveRange(0, order.Count - MaxLingering);
            }
            for (int i = 0; i < count; i++)
            {
                var p = _popOf[i];
                if (p == null) continue;
                order.Add(p);
            }
            for (int i = 0; i < count; i++)
                if (_popOf[i] is { } live && live.Update(ActorOf(s, live.Battler), numbers[i])) _allocChanged |= CountAllocations;
            for (int i = 0; i < order.Count; i++)
            {
                var p = order[i];
                // several over one battler (the damage and "Overkill") stack instead of covering each other
                int above = 0;
                for (int k = 0; k < i; k++) if (order[k].Battler == p.Battler) above++;
                p.Above = above;
            }
            for (int i = 0; i < order.Count; i++) order[i].Drawn = true;
            _popOrder = drawn;
            _tracked = order;
        }

        /// <summary>
        /// Hides a number's label. Lane B330: for the allocation count the frame that hides it changed a label, as
        /// one that made it did (a label's first style writes allocate, UI Toolkit's; see <see cref="TakePop"/>).
        /// </summary>
        private void HidePop(Pop p)
        {
            if (CountAllocations && p.Label.style.display.value != DisplayStyle.None) _allocChanged = true;
            Ui.Show(p.Label, false);
        }

        /// <summary>Lane B330: a pop shows no number any more (it stays made, for the next one).</summary>
        private static void Retire(Pop p)
        {
            p.Tracked = false;
            p.Drawn = false;
        }

        /// <summary>Lane B330: a pop not showing a number (made once, kept for the next one).</summary>
        private Pop TakePop()
        {
            for (int i = 0; i < _pops.Count; i++) if (!_pops[i].Tracked) { _pops[i].Tracked = true; return _pops[i]; }
            var label = Ui.Label(_root, "ui-pop");
            UiOrder.PlaceUnderBattleModal(label); // over battle HUD, under Scan / Esc menu / toasts / bug report
            // UI Toolkit builds a label's inline style at its first style write, and the first write of its place
            // costs another: both here, in the frame that made the label, so no later frame pays for them (review of
            // lane B330: 240 B landed in a steady frame right after a label was made at ×8)
            label.style.opacity = 0f;
            label.style.left = 0f;
            var pop = new Pop(label) { Tracked = true };
            _pops.Add(pop);
            if (CountAllocations) _allocChanged = true; // lane B330: a label was made in this frame
            return pop;
        }

        private void ClearPops()
        {
            for (int i = 0; i < _tracked.Count; i++) Retire(_tracked[i]);
            _tracked.Clear();
            for (int i = 0; i < _ghosts.Count; i++) Retire(_ghosts[i]);
            _ghosts.Clear();
            _popFast = false;
        }

        /// <summary>Lane B330: the Classic/Remastered switch ends FFXU's copies; the game's own numbers stay.</summary>
        private void DropLingering()
        {
            int kept = 0;
            for (int i = 0; i < _tracked.Count; i++)
            {
                var p = _tracked[i];
                if (!p.Live) { Retire(p); continue; }
                _tracked[kept++] = p;
            }
            if (kept != _tracked.Count) _tracked.RemoveRange(kept, _tracked.Count - kept);
        }

        /// <summary>
        /// Lane B330: one frame of <see cref="Place"/>: the real clock of the numbers FFXU times. It runs while the
        /// game's updates keep coming (<paramref name="update"/> is the snapshot's); with none for
        /// <see cref="PopClock.HoldFor"/> (paused, loading, held) the numbers hold, as the game's own do, and under the
        /// game's own menu too (<see cref="_popTimed"/>). The game's pace is watched every frame, numbers or none, so
        /// the first number of a battle finds it known.
        /// </summary>
        internal void TickPops(long update, float dt)
        {
            // lane B330: the allocation count of the frame just ended, then the next one's (while a number is tracked)
            if (CountAllocations && (_tracked.Count != 0 || _allocOpen))
            {
                if (_allocOpen) CloseAllocFrame();
                _allocOpen = _tracked.Count != 0;
            }
            NumbersBefore();
            // under the game's own menu the clock is not ticked: the numbers hold from its last read
            if (_tracked.Count != 0 && _popTimed) _popClock.Tick(update, dt);
            else _popClock.Watch(update, dt);
            NumbersAfter();
        }

        /// <summary>Lane B330: the age drawn this frame: the real clock's, or the game's blended between updates.</summary>
        private float DrawnAge(Pop p) =>
            p.OnClock ? p.Real + _popClock.Ticks
            : BlendedPopAge(p.PrevAge, p.GameAge, GameHost.Instance?.View.Alpha ?? 1f, GameHost.Instance?.View.Cut ?? true, BattlerPoints.Legacy);

        /// <summary>For the checks (lane B330): the age drawn this frame of number <paramref name="index"/>, -1 none.</summary>
        internal float PopAge(int index) => (uint)index < (uint)_popCount ? DrawnAge(_tracked[index]) : -1f;

        /// <summary>For the checks (lane B330): whether number <paramref name="index"/> is still the game's own.</summary>
        internal bool PopLive(int index) => (uint)index < (uint)_popCount && _tracked[index].Live;

        /// <summary>For the checks (lane B330 review): the label of number <paramref name="index"/>, null none.</summary>
        internal VisualElement PopLabel(int index) => (uint)index < (uint)_popCount ? _tracked[index].Label : null;

        /// <summary>For the checks (lane B330): how many older numbers number <paramref name="index"/> stacks over, -1 none.</summary>
        internal int PopAbove(int index) => (uint)index < (uint)_popCount ? _tracked[index].Above : -1;

        /// <summary>
        /// Lane B330: the real clock of the numbers FFXU times above ×1, in game ticks (30 a second, the pace of ×1).
        /// It runs while the game's updates keep coming: with none for <see cref="HoldFor"/> seconds (paused, a load, a
        /// hold) the numbers hold, as the game's own do. One frame adds at most <see cref="Step"/> seconds, so a hitch
        /// or a stall takes little time off a number.
        /// </summary>
        internal struct PopClock
        {
            /// <summary>The game's ticks a second at ×1.</summary>
            internal const float TicksPerSecond = 30f;
            /// <summary>Seconds without a new update after which the game counts as stopped, at least.</summary>
            internal const float Hold = 0.05f;
            /// <summary>How many of the game's usual gaps between two updates it may miss before it counts as stopped.</summary>
            internal const float GapFactor = 2f;
            /// <summary>A gap between two updates longer than this was a stall, a pause or a load, not the game's pace: it is not learned.</summary>
            internal const float LongGap = 0.25f;
            /// <summary>
            /// How fast the remembered gap wears down while the game's gaps are shorter, in seconds a second of them:
            /// a burst of updates in a row wears it for a few milliseconds, a game settled at a faster pace wears it
            /// down to that in about a second. A longer gap is taken at once.
            /// </summary>
            internal const float GapWear = 0.05f;
            /// <summary>The most one frame adds.</summary>
            internal const float Step = 0.1f;

            internal float Ticks;
            private long _update;
            private bool _watching;
            private float _since, _gap;

            /// <summary>
            /// Seconds without a new update after which the game counts as stopped: <see cref="Hold"/>, or the game's
            /// remembered gap between two updates (<see cref="Watch"/>) <see cref="GapFactor"/> times where that is
            /// longer. At ×8 the host hands a
            /// frame over only every 57 ms or so, each running several of the game's ticks: with the hold at 0.05 s alone
            /// the clock stopped at the end of every one of those gaps, and a number's 29 ticks took 1165 ms on x-left
            /// for 1014 at ×4 (review of lane B330).
            /// </summary>
            internal float HoldFor => System.Math.Max(Hold, GapFactor * _gap);

            /// <summary>
            /// One frame's look at the game (<paramref name="update"/> its newest, <paramref name="dt"/> the frame's
            /// seconds): the time since that update first came, and at each new update the gap before it, the game's
            /// pace: taken at once when it is the longest remembered, worn down by <see cref="GapWear"/> over the time
            /// the update took to come when it is shorter, and not at all when it was long (<see cref="LongGap"/>).
            /// </summary>
            internal void Watch(long update, float dt)
            {
                if (!(dt > 0f)) return;
                if (_watching && update == _update) { _since += dt; return; }
                float gap = _since;
                bool learned = _watching && gap <= LongGap;
                _update = update; _since = 0f; _watching = true;
                if (learned) _gap = System.Math.Max(gap, _gap - GapWear * gap);
            }

            /// <summary>
            /// One frame while numbers are timed: <see cref="Watch"/>, then the clock's ticks unless the game counts as
            /// stopped.
            /// </summary>
            internal void Tick(long update, float dt)
            {
                if (!(dt > 0f)) return;
                Watch(update, dt);
                if (_since < HoldFor) Ticks += System.Math.Min(dt, Step) * TicksPerSecond;
            }

            /// <summary>The ticks run since the last take, then starts again.</summary>
            internal float Take()
            {
                float ticks = Ticks;
                Ticks = 0f;
                return ticks;
            }
        }

        /// <summary>Thresholds above which a battler is treated as a large target (placed on its visible renderer box).</summary>
        internal const float LargeTargetHeight = 60f, LargeTargetSpan = 80f, PopStackStep = 36f;

        /// <summary>The 12 edges of an axis-aligned box, as pairs of corner indices (bit 0 = +x, bit 1 = +y, bit 2 = +z).</summary>
        private static readonly int[] BoxEdges =
        {
            0, 1, 2, 3, 4, 5, 6, 7, // X edges
            0, 2, 1, 3, 4, 6, 5, 7, // Y edges
            0, 4, 1, 5, 2, 6, 3, 7, // Z edges
        };

        /// <summary>
        /// Projects the in-front-of-camera portion of a world <see cref="Bounds"/> into camera viewport space
        /// (<c>[0..1]</c>, bottom-left origin), clipping edges that cross the near plane so huge bosses straddling the
        /// camera still produce a valid box. Returns false only when all 8 corners lie behind the near plane.
        /// </summary>
        internal static bool ViewportBox(UnityEngine.Camera camera, Bounds bounds, out Rect box)
        {
            float near = Mathf.Max(camera.nearClipPlane, 0.01f);
            var camPos = camera.transform.position;
            var camFwd = camera.transform.forward;
            var c = bounds.center;
            var e = bounds.extents;
            Vector3 c0 = c + new Vector3(-e.x, -e.y, -e.z), c1 = c + new Vector3(e.x, -e.y, -e.z);
            Vector3 c2 = c + new Vector3(-e.x, e.y, -e.z), c3 = c + new Vector3(e.x, e.y, -e.z);
            Vector3 c4 = c + new Vector3(-e.x, -e.y, e.z), c5 = c + new Vector3(e.x, -e.y, e.z);
            Vector3 c6 = c + new Vector3(-e.x, e.y, e.z), c7 = c + new Vector3(e.x, e.y, e.z);
            Vector3 Corner(int i) => i switch
            {
                0 => c0, 1 => c1, 2 => c2, 3 => c3,
                4 => c4, 5 => c5, 6 => c6, _ => c7,
            };
            float z0 = Vector3.Dot(c0 - camPos, camFwd), z1 = Vector3.Dot(c1 - camPos, camFwd);
            float z2 = Vector3.Dot(c2 - camPos, camFwd), z3 = Vector3.Dot(c3 - camPos, camFwd);
            float z4 = Vector3.Dot(c4 - camPos, camFwd), z5 = Vector3.Dot(c5 - camPos, camFwd);
            float z6 = Vector3.Dot(c6 - camPos, camFwd), z7 = Vector3.Dot(c7 - camPos, camFwd);
            float Depth(int i) => i switch
            {
                0 => z0, 1 => z1, 2 => z2, 3 => z3,
                4 => z4, 5 => z5, 6 => z6, _ => z7,
            };

            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            bool any = false;
            void Add(Vector3 world)
            {
                var v = camera.WorldToViewportPoint(world);
                if (!float.IsFinite(v.x) || !float.IsFinite(v.y)) return;
                any = true;
                if (v.x < x0) x0 = v.x;
                if (v.x > x1) x1 = v.x;
                if (v.y < y0) y0 = v.y;
                if (v.y > y1) y1 = v.y;
            }
            for (int i = 0; i < 8; i++)
                if (Depth(i) >= near) Add(Corner(i));
            for (int k = 0; k < BoxEdges.Length; k += 2)
            {
                int a = BoxEdges[k], b = BoxEdges[k + 1];
                float za = Depth(a), zb = Depth(b);
                if ((za >= near) == (zb >= near)) continue;
                float t = (near - za) / (zb - za);
                Add(Vector3.Lerp(Corner(a), Corner(b), t));
            }
            if (!any) { box = default; return false; }
            box = Rect.MinMaxRect(x0, y0, x1, y1);
            return true;
        }

        /// <summary>
        /// Computes the panel-space <c>(left, top)</c> position for a damage number so every number the game produces
        /// is visible inside <paramref name="safeRect"/> (with <see cref="BattleLayout.Margin"/> padding):
        /// <list type="bullet">
        /// <item>Normal-sized on-screen targets keep the classic <paramref name="defaultWorld"/> anchor unchanged.</item>
        /// <item>Very large targets (such as Sin's Fin) or targets whose ground point lands off screen / far outside
        /// their rendered body place the number on the visible portion of their renderer screen box.</item>
        /// <item>Targets off screen or behind the camera clamp to the directional edge inside the safe margins rather
        /// than disappearing.</item>
        /// </list>
        /// </summary>
        internal static Vector2 PlaceNumber(
            UnityEngine.Camera camera,
            Vector3 defaultWorld,
            bool hasBounds,
            Bounds worldBounds,
            Vector2 panelSize,
            Rect safeRect,
            float ageRise,
            int above,
            Vector2 labelSize)
        {
            sbyte latch = -1;
            return PlaceNumber(camera, defaultWorld, hasBounds, worldBounds, panelSize, safeRect, ageRise, above, labelSize, ref latch);
        }

        /// <summary>
        /// As above, with <paramref name="latch"/> holding the anchor chosen on a number's first frame (-1 not chosen
        /// yet, 0 its point over the body, 1 its body's screen box), so a number keeps one anchor for its life and never
        /// jumps between the two as the camera moves or the body animates (lane B84 review).
        /// </summary>
        internal static Vector2 PlaceNumber(
            UnityEngine.Camera camera,
            Vector3 defaultWorld,
            bool hasBounds,
            Bounds worldBounds,
            Vector2 panelSize,
            Rect safeRect,
            float ageRise,
            int above,
            Vector2 labelSize,
            ref sbyte latch)
        {
            if (panelSize.x <= 0 || panelSize.y <= 0) return Vector2.zero;
            if (safeRect.width <= 0 || safeRect.height <= 0) safeRect = new Rect(0, 0, panelSize.x, panelSize.y);
            float lw = labelSize.x > 0 && float.IsFinite(labelSize.x) ? labelSize.x : 60f;
            float lh = labelSize.y > 0 && float.IsFinite(labelSize.y) ? labelSize.y : 42f;

            var vpDefault = camera.WorldToViewportPoint(defaultWorld);
            bool defaultBehind = vpDefault.z <= 0 || !float.IsFinite(vpDefault.x) || !float.IsFinite(vpDefault.y);
            bool defaultOffScreen = defaultBehind || vpDefault.x < 0f || vpDefault.x > 1f || vpDefault.y < 0f || vpDefault.y > 1f;

            bool isLarge = hasBounds && (worldBounds.size.y > LargeTargetHeight || worldBounds.size.x > LargeTargetSpan || worldBounds.size.z > LargeTargetSpan);
            bool defaultFarFromBody = hasBounds && (defaultWorld.y < worldBounds.min.y - 10f || defaultWorld.y > worldBounds.max.y + 30f);

            float anchorX, anchorY;
            bool centerX = false;

            // (chosen only once the body's renderers are known, so a first frame before its model shows doesn't fix it)
            if (latch < 0 && hasBounds) latch = (sbyte)(isLarge || defaultOffScreen || defaultFarFromBody ? 1 : 0);
            if (hasBounds && latch == 1)
            {
                if (ViewportBox(camera, worldBounds, out var vpBox))
                {
                    float sx0 = Mathf.Clamp01(safeRect.xMin / panelSize.x);
                    float sx1 = Mathf.Clamp01(safeRect.xMax / panelSize.x);
                    float sy0 = Mathf.Clamp01(1f - safeRect.yMax / panelSize.y);
                    float sy1 = Mathf.Clamp01(1f - safeRect.yMin / panelSize.y);
                    float visX0 = Mathf.Max(vpBox.xMin, sx0), visX1 = Mathf.Min(vpBox.xMax, sx1);
                    float visY0 = Mathf.Max(vpBox.yMin, sy0), visY1 = Mathf.Min(vpBox.yMax, sy1);
                    float vx, vy;
                    if (visX0 <= visX1 && visY0 <= visY1)
                    {
                        vx = (visX0 + visX1) * 0.5f;
                        vy = Mathf.Lerp(visY0, visY1, 0.60f);
                    }
                    else
                    {
                        vx = Mathf.Clamp(vpBox.center.x, sx0, sx1);
                        vy = Mathf.Clamp(vpBox.center.y, sy0, sy1);
                    }
                    anchorX = vx * panelSize.x;
                    anchorY = (1f - vy) * panelSize.y;
                    centerX = true;
                }
                else
                {
                    var edge = BehindCameraViewportEdge(camera, worldBounds.center);
                    anchorX = edge.x * panelSize.x;
                    anchorY = (1f - edge.y) * panelSize.y;
                    centerX = true;
                }
            }
            else if (defaultBehind)
            {
                var edge = BehindCameraViewportEdge(camera, defaultWorld);
                anchorX = edge.x * panelSize.x;
                anchorY = (1f - edge.y) * panelSize.y;
                centerX = true;
            }
            else
            {
                anchorX = vpDefault.x * panelSize.x;
                anchorY = (1f - vpDefault.y) * panelSize.y;
            }

            float left = centerX ? anchorX - lw * 0.5f : anchorX - 20f;
            return ClampToSafe(left, anchorY - ageRise, above, safeRect, lw, lh);
        }

        /// <summary>Fallback placement when a damage number's battler has no 3D actor: maps PS2 512×416 coordinates into the safe area.</summary>
        internal static Vector2 PlaceFallback(int ps2X, int ps2Y, Rect safeRect, float ageRise, int above, Vector2 labelSize)
        {
            float lw = labelSize.x > 0 && float.IsFinite(labelSize.x) ? labelSize.x : 60f;
            float lh = labelSize.y > 0 && float.IsFinite(labelSize.y) ? labelSize.y : 42f;
            float vx = ps2X > 0 || ps2Y > 0 ? Mathf.Clamp01(ps2X / 512f) : 0.5f;
            float vy = ps2X > 0 || ps2Y > 0 ? Mathf.Clamp01(ps2Y / 416f) : 0.45f;
            float left = safeRect.xMin + vx * safeRect.width - lw * 0.5f;
            float top = safeRect.yMin + vy * safeRect.height - ageRise;
            return ClampToSafe(left, top, above, safeRect, lw, lh);
        }

        /// <summary>Maps a world point behind the camera onto the viewport boundary (<c>[0..1]</c>) in its true camera-space direction.</summary>
        private static Vector2 BehindCameraViewportEdge(UnityEngine.Camera camera, Vector3 worldPoint)
        {
            var local = camera.transform.InverseTransformPoint(worldPoint);
            float dx = local.x, dy = local.y;
            float max = Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy));
            if (max < 1e-4f) return new Vector2(0.5f, 0f);
            float scale = 0.5f / max;
            return new Vector2(0.5f + dx * scale, 0.5f + dy * scale);
        }

        /// <summary>Clamps a label's top-left corner inside <paramref name="safeRect"/> with <see cref="BattleLayout.Margin"/> padding, keeping stacked numbers separated.</summary>
        private static Vector2 ClampToSafe(float left, float baseTop, int above, Rect safeRect, float lw, float lh)
        {
            float pad = BattleLayout.Margin;
            float minX = safeRect.xMin + pad;
            float maxX = Mathf.Max(minX, safeRect.xMax - pad - lw);
            float minY = safeRect.yMin + pad;
            float maxY = Mathf.Max(minY, safeRect.yMax - pad - lh);
            float clampedLeft = Mathf.Clamp(left, minX, maxX);
            float clampedBase = Mathf.Clamp(baseTop, minY, maxY);
            float stackOffset = above * PopStackStep;
            float top = clampedBase - stackOffset >= minY
                ? clampedBase - stackOffset
                : Mathf.Min(maxY, minY + stackOffset);
            return new Vector2(clampedLeft, top);
        }

        /// <summary>Every frame: the bar's motion, the request for the avatars due, and the damage numbers over their battlers.</summary>
        internal void Place()
        {
            // lane B330: the real clock of the numbers FFXU times, and its watch of the game's pace (every frame)
            var current = GameHost.Instance?.View.Current;
            TickPops(current != null ? current.Update : -1L, Time.unscaledDeltaTime);
            long ticks = 0, bytes = 0;
            if (Measure) { ticks = System.Diagnostics.Stopwatch.GetTimestamp(); bytes = AllocCounter.TotalBytes(); }
            _bar.Tick(Time.unscaledDeltaTime);
            // a full Overdrive gauge breathes (the class swaps twice a second; USS transitions do the fade)
            PulseGauges((int)(Time.realtimeSinceStartup * 2) % 2 == 0);
            if (_duel) PlaceRivals();
            if ((_bar.Rows > 0 || BattleData.Shared.View.List.Window == BattleMenuView.ChangeWindow)
                && GameHost.Instance?.View.Current is { } s)
                _portraits.Request(s, BattleData.Shared.View, Time.realtimeSinceStartupAsDouble);
            else
                _portraits.StopOffscreen();
            if (Measure)
            {
                long took = System.Diagnostics.Stopwatch.GetTimestamp() - ticks;
                MeasuredTicks += took; TickTicks += took;
                long allocated = AllocCounter.Since(bytes);
                if (allocated >= 0) { if (MeasuredBytes >= 0) MeasuredBytes += allocated; }
                else MeasuredBytes = -1;
            }
            _overdrive.Place(GameHost.Instance?.View.Alpha ?? 1f);
            _cameraBar.Place(GameHost.Instance);
        }

        /// <summary>
        /// Lane B146: the damage numbers over their battlers, each frame after <see cref="StateView3D"/> (100) and
        /// <see cref="Cameras.CameraModes"/> (120) have placed the camera and posed the models (<see cref="UiFollowers"/>,
        /// 125): projected with this frame's camera at the body's drawn place, not last frame's camera or the game's update.
        /// </summary>
        internal void PlaceFollowers()
        {
            if (_popCount == 0 || Ui.Camera == null) return;
            NumbersBefore();
            var panelSize = new Vector2(_root.layout.width, _root.layout.height);
            if (!(panelSize.x > 0) || !(panelSize.y > 0)) return;
            var safeEl = _safe.parent; // BattleLayout.Container sits in the safe area (Ui.Safe), so no query a frame
            var safeRect = safeEl != null && safeEl.layout.width > 0 && safeEl.layout.height > 0
                ? safeEl.layout
                : SafeArea.Fit(panelSize.x, panelSize.y);
            var world = StateView3D.Instance;
            for (int i = 0; i < _popCount; i++)
            {
                var p = _tracked[i];
                // lane B146: blend rising age/fade and re-read the body's drawn place each frame
                p.Follow(GameHost.Instance?.View.Current, DrawnAge(p));
                var labelSize = new Vector2(p.Label.layout.width, p.Label.layout.height);
                Vector2 pos;
                if (p.HasActor)
                {
                    bool hasBounds = false;
                    Bounds bounds = default;
                    // lane B330: a copy whose battler is gone or has another's slot keeps its last place, without bounds
                    if (world != null && (p.Live || p.Follows))
                    {
                        _popRenderers.Clear();
                        if (world.Renderers(p.Slot, _popRenderers))
                        {
                            bounds = _popRenderers[0].bounds;
                            for (int r = 1; r < _popRenderers.Count; r++) bounds.Encapsulate(_popRenderers[r].bounds);
                            hasBounds = true;
                        }
                    }
                    pos = PlaceNumber(Ui.Camera, p.At, hasBounds, bounds, panelSize, safeRect, p.AgeRise, p.Above, labelSize, ref p.Anchor);
                }
                else
                {
                    pos = PlaceFallback(p.Ps2X, p.Ps2Y, safeRect, p.AgeRise, p.Above, labelSize);
                }
                Ui.Show(p.Label, true);
                p.Label.style.left = pos.x;
                p.Label.style.top = pos.y;
            }
            NumbersAfter();
        }

        /// <summary>
        /// Lane B14: the Esc menu's glass dims only a little, so while it is open the battle's screen UI (the turn
        /// order, gauges and command window in <see cref="BattleLayout"/>) and the damage numbers, which draw above
        /// the menu, are moved off screen and hidden. A translate, as the menu's own layers: no restyle or rebuild.
        /// </summary>
        internal void PulseGauges(bool bright)
        {
            if (!Shown) return;
            for (int i = 0; i < _gaugeActors.Count && i < _gauges.Count; i++) _gauges[i].Pulse(bright);
            for (int i = 0; i < _enemyGaugeActors.Count && i < _enemyGauges.Count; i++) _enemyGauges[i].Pulse(bright);
            for (int i = 0; i < _rivalActors.Count && i < _rivalGauges.Count; i++) _rivalGauges[i].Pulse(bright);
        }

        private void RenderEnemyOverdrives(Snapshot s, UiText text, BattleData data, bool battle)
        {
            if (_enemyOdLookRevision != Looks.LiveLook.Revision)
            {
                _enemyOdLookRevision = Looks.LiveLook.Revision;
                _enemyOd.EnableInClassList("enemy-od-classic", Looks.LiveLook.Classic);
            }
            int enemyCount = 0;
            _enemyGaugeActors.Clear();
            if (battle && data.Available && data.View.InBattle)
            {
                var view = data.View;
                int magic = s.Effects.Magic;
                var covered = EnemyOverdriveCoveredByMod;
                for (int i = 0; i < view.BattlerCount; i++)
                {
                    var info = view.Battlers[i];
                    if (!EnemyLimitRules.ShouldShow(info, view.BattleActive, magic)) continue;
                    if (covered != null && covered(info.Index)) continue;
                    if (enemyCount == _enemyGauges.Count) _enemyGauges.Add(new EnemyGauge(_enemyOd));
                    _enemyGaugeActors.Add(info.Index);
                    _enemyGauges[enemyCount++].Show(data.Name(s, text, info.Index), info);
                }
            }
            for (int i = enemyCount; i < _enemyGauges.Count; i++) Ui.Show(_enemyGauges[i].Root, false);
            Ui.Show(_enemyOd, enemyCount > 0);
        }

        /// <summary>Lane B272: test helper to show an enemy overdrive gauge in the native HUD fallback.</summary>
        internal void ShowEnemyGaugeForTest(string name, BattlerInfo info)
        {
            if (_enemyGauges.Count == 0) _enemyGauges.Add(new EnemyGauge(_enemyOd));
            _enemyGaugeActors.Clear();
            _enemyGaugeActors.Add(info.Index);
            _enemyGauges[0].Show(name, info);
            Ui.Show(_enemyOd, true);
        }

        internal bool GaugeBrightForTest(int index) =>
            (uint)index < (uint)_gauges.Count && _gauges[index].LimitBright;

        internal void ShowGaugeForTest(string name, Battler b, BattlerInfo info)
        {
            if (_gauges.Count == 0) _gauges.Add(new Gauge(_party));
            _gaugeActors.Clear();
            _gaugeActors.Add(b.Index);
            _gauges[0].Show(name, b, false, info);
        }

        internal bool Shown => _safe.style.translate.value.x.value == 0;
        internal void Cover(bool covered)
        {
            var at = covered ? new Translate(-100000, 0) : new Translate(0, 0);
            if (_safe.style.translate.value.x.value != at.x.value) _safe.style.translate = at;
            _cameraBar.Cover(covered);
            if (!covered) return;
            for (int i = 0; i < _pops.Count; i++) Ui.Show(_pops[i].Label, false);
        }

        internal void Dispose()
        {
            _rivals?.UnregisterCallback<GeometryChangedEvent>(OnBattleGeometry);
            _safe.UnregisterCallback<GeometryChangedEvent>(OnBattleGeometry);
            _command?.UnregisterCallback<GeometryChangedEvent>(OnBattleGeometry);
            _help?.UnregisterCallback<GeometryChangedEvent>(OnBattleGeometry);
            _portraits.Dispose();
            _cameraBar.Dispose();
            _overdrive.Dispose();
            if (Current == this) Current = null;
        }

        /// <summary>A battler's name as shown anywhere: in the player's language, lettered when fiends share it.</summary>
        internal static string Name(Snapshot s, UiText text, int index) => BattleData.Shared.Name(s, text, index);

        internal static Actor ActorOf(Snapshot s, int index)
        {
            // the battle view knows the battler's own character record; the snapshot's order is the fallback
            if (BattleData.Shared.View.Find(index) is { Slot: >= 0 } b)
                foreach (var a in s.Actors)
                    if (a.Slot == b.Slot) return a;
            int monster = index - FirstMonster;
            foreach (var a in s.Actors)
                if (index < FirstMonster ? a.Kind == 0 && a.Id == index + 1 : a.Kind == 1 && monster-- == 0) return a;
            return null;
        }

        private static VisualElement Box(VisualElement parent, string style)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            e.AddToClassList(style);
            parent.Add(e);
            return e;
        }

        /// <summary>
        /// Lane B94: HP warning tiers for the battle party panel. Thresholds and class names live here so a future
        /// Lua UI config/style API (lane B91+) can expose or override them without touching <see cref="Gauge"/>.
        /// </summary>
        internal enum HpState { Normal, Low, Critical, Ko }
        internal const float LowHpThreshold = 0.5f;
        internal const float CriticalHpThreshold = 0.25f;
        internal const string HpLowClass = "party-hp-low";
        internal const string HpCriticalClass = "party-hp-critical";

        /// <summary>
        /// Classifies a party member's HP for the battle panel: KO wins over everything, 25% or less is Critical
        /// (deeper red-orange), strictly below 50% is Low (orange), and 50% or above is Normal.
        /// </summary>
        internal static HpState ClassifyHp(int hp, int maxHp, bool dead)
        {
            if (dead) return HpState.Ko;
            if (maxHp <= 0 || hp <= 0) return HpState.Critical;
            double ratio = (double)hp / maxHp;
            if (ratio <= CriticalHpThreshold) return HpState.Critical;
            if (ratio < LowHpThreshold) return HpState.Low;
            return HpState.Normal;
        }

        /// <summary>For the checks: each shown party row's actor and its live HP classes.</summary>
        internal IEnumerable<(int Actor, HpState State, bool LowClass, bool CriticalClass, bool KoClass)> HpStates()
        {
            for (int i = 0; i < _gaugeActors.Count && i < _gauges.Count; i++)
            {
                var g = _gauges[i];
                yield return (_gaugeActors[i], g.HpStateShown, g.HasHpLowClass, g.HasHpCriticalClass, g.HasKoClass);
            }
        }

        /// <summary>
        /// A party member's row: the name, HP and MP as numbers over their meters, and the Overdrive gauge (lane B21:
        /// the battle actor's own gauge, <c>+0x5bc</c> of <c>+0x5bd</c>), which glows when it is full.
        /// </summary>
        internal sealed class Gauge
        {
            internal readonly VisualElement Root;
            private readonly Label _name, _hp, _mp;
            private readonly VisualElement _hpStat, _hpFill, _mpFill, _odStat, _odFill;
            private readonly Label _od;
            private int _shownHp = -1, _shownMaxHp = -1, _shownMp = -1, _shownMaxMp = -1, _shownLimit = -1, _shownLimitMax = -1;
            private HpState _hpState;
            private bool _ko, _now, _full;
            /// <summary>The gauge as drawn (for the checks): its fill in 0..1 and whether it glows.</summary>
            internal float LimitShown { get; private set; }
            internal bool LimitGlows => _full;
            internal bool LimitBright => _bright;
            internal HpState HpStateShown => _hpState;
            internal bool HasHpLowClass => _hpStat.ClassListContains(HpLowClass);
            internal bool HasHpCriticalClass => _hpStat.ClassListContains(HpCriticalClass);
            internal bool HasKoClass => Root.ClassListContains("party-ko");
            private bool _bright;

            internal void Pulse(bool bright)
            {
                bright &= _full;
                if (bright != _bright) { _bright = bright; _odStat.EnableInClassList("party-od-bright", bright); }
            }

            internal Gauge(VisualElement parent)
            {
                Root = Box(parent, "party-row");
                _name = Ui.Label(Root, "party-name");
                (_hp, _hpFill) = Stat(Root, "HP", "hp");
                _hpStat = _hp.parent.parent;
                (_mp, _mpFill) = Stat(Root, "MP", "mp");
                (_od, _odFill) = Stat(Root, "OD", "od");
                _odStat = _od.parent.parent;
            }

            private static (Label, VisualElement) Stat(VisualElement parent, string tag, string kind)
            {
                var stat = Box(parent, "party-stat");
                stat.AddToClassList("party-stat-" + kind);
                var head = Box(stat, "party-head");
                Ui.Label(head, "party-tag", tag);
                var value = Ui.Label(head, "party-value");
                value.AddToClassList("party-value-" + kind);
                var fill = Box(Box(stat, "party-meter"), "party-fill");
                fill.AddToClassList("party-fill-" + kind);
                return (value, fill);
            }

            internal void Show(string name, Battler b, bool now, BattlerInfo info)
            {
                Ui.Show(Root, true);
                Ui.Text(_name, name);
                bool hpChanged = b.Hp != _shownHp || b.MaxHp != _shownMaxHp;
                bool koChanged = b.Dead != _ko;
                if (hpChanged)
                {
                    _shownHp = b.Hp; _shownMaxHp = b.MaxHp;
                    float ratio = b.MaxHp <= 0 ? 0 : Mathf.Clamp01((float)b.Hp / b.MaxHp);
                    _hp.text = b.Hp + " / " + b.MaxHp;
                    _hpFill.style.width = Length.Percent(ratio * 100);
                }
                if (b.Mp != _shownMp || b.MaxMp != _shownMaxMp)
                {
                    _shownMp = b.Mp; _shownMaxMp = b.MaxMp;
                    _mp.text = b.Mp + " / " + b.MaxMp;
                    _mpFill.style.width = Length.Percent(b.MaxMp <= 0 ? 0 : Mathf.Clamp01((float)b.Mp / b.MaxMp) * 100);
                }
                int limit = info?.Limit ?? 0, limitMax = info?.LimitMax ?? 0;
                if (limit != _shownLimit || limitMax != _shownLimitMax)
                {
                    _shownLimit = limit; _shownLimitMax = limitMax;
                    Ui.Show(_odStat, limitMax > 0);
                    LimitShown = limitMax <= 0 ? 0 : Mathf.Clamp01((float)limit / limitMax);
                    _odFill.style.width = Length.Percent(LimitShown * 100);
                    bool full = limitMax > 0 && limit >= limitMax;
                    if (full != _full) { _full = full; _odStat.EnableInClassList("party-od-full", full); }
                }
                if (koChanged) { _ko = b.Dead; Root.EnableInClassList("party-ko", _ko); }
                if (hpChanged || koChanged)
                {
                    var hpState = ClassifyHp(b.Hp, b.MaxHp, b.Dead);
                    if (hpState != _hpState)
                    {
                        _hpState = hpState;
                        _hpStat.EnableInClassList(HpLowClass, hpState == HpState.Low);
                        _hpStat.EnableInClassList(HpCriticalClass, hpState == HpState.Critical);
                    }
                }
                if (now != _now) { _now = now; Root.EnableInClassList("party-now", now); }
            }
        }

        /// <summary>
        /// Lane B272: fallback enemy Overdrive gauge in <see cref="BattleHudView"/> when the game's
        /// <c>MsGetChrLimitBarFlag</c> is active and no mod window is already showing it.
        /// </summary>
        private sealed class EnemyGauge
        {
            internal readonly VisualElement Root;
            private readonly Label _name;
            private readonly VisualElement _odStat, _odFill;
            private int _shownLimit = -1, _shownLimitMax = -1;
            private bool _full, _bright;
            internal float LimitShown { get; private set; }
            internal bool LimitGlows => _full;

            internal EnemyGauge(VisualElement parent)
            {
                Root = Box(parent, "enemy-od-row");
                var head = Box(Root, "enemy-od-head");
                _name = Ui.Label(head, "enemy-od-name");
                Ui.Label(head, "party-tag", "OVERDRIVE");
                _odStat = Box(Root, "enemy-od-stat");
                var meter = Box(_odStat, "party-meter");
                _odFill = Box(meter, "party-fill");
                _odFill.AddToClassList("party-fill-od");
            }

            internal void Pulse(bool bright)
            {
                bright &= _full;
                if (bright != _bright) { _bright = bright; _odStat.EnableInClassList("party-od-bright", bright); }
            }

            internal void Show(string name, BattlerInfo info)
            {
                Ui.Show(Root, true);
                Ui.Text(_name, name);
                int limit = info.Limit, limitMax = info.LimitMax;
                if (limit != _shownLimit || limitMax != _shownLimitMax)
                {
                    _shownLimit = limit; _shownLimitMax = limitMax;
                    LimitShown = EnemyLimitRules.Fill(info);
                    _odFill.style.width = Length.Percent(LimitShown * 100f);
                    bool full = info.LimitFull;
                    if (full != _full)
                    {
                        _full = full;
                        Root.EnableInClassList("party-od-full", full);
                        _odStat.EnableInClassList("party-od-full", full);
                        if (!full && _bright) { _bright = false; _odStat.EnableInClassList("party-od-bright", false); }
                    }
                }
            }
        }

        /// <summary>Lane B146: blends a damage number's age between its last two updates so its rise and fade never step at 30 Hz.</summary>
        internal static float BlendedPopAge(int prevAge, int curAge, float alpha, bool cut, bool legacy) =>
            !legacy && !cut && prevAge >= 0 && curAge > prevAge ? Mathf.Lerp(prevAge, curAge, alpha) : curAge;

        /// <summary>
        /// One damage number as drawn: its label and the number it shows. Lane B330 keeps a number's identity from one
        /// update to the next (<see cref="Continues"/>) and, above ×1, times it on FFXU's real clock (<see cref="OnClock"/>):
        /// once the game drops it, the label stays as FFXU's copy (<see cref="Live"/> false) until the clock reaches
        /// its life. At ×1 and below it is the game's number alone, dropped when the game drops it.
        /// </summary>
        private sealed class Pop
        {
            internal readonly Label Label;
            internal Vector3 At;
            internal float AgeRise;
            internal int Battler, Above, Ps2X, Ps2Y;
            internal ushort Slot;
            internal bool HasActor;
            /// <summary>The battler's place was read this frame (lane B330: false for a copy whose battler is gone).</summary>
            internal bool Follows;
            /// <summary>The anchor kept for this number's life (<see cref="PlaceNumber(UnityEngine.Camera, Vector3, bool, Bounds, Vector2, Rect, float, int, Vector2, ref sbyte)"/>).</summary>
            internal sbyte Anchor = -1;
            // what it shows, also its key between updates: another value, word or count of digits is another text
            internal int Value = int.MinValue, Word = -1, Digits = -1;
            internal byte Colour, Style;
            // lane B330: the game's ages (for the blend at ×1) and the real clock's
            internal int GameAge, PrevAge = -1, Life;
            /// <summary>The game still lists it; false for FFXU's copy of a dropped number.</summary>
            internal bool Live;
            /// <summary>Listed in the snapshot being read.</summary>
            internal bool Seen;
            /// <summary>Shows a number now (it is in <see cref="_tracked"/>).</summary>
            internal bool Tracked, Drawn;
            /// <summary>Lane B330: timed by the real clock, <see cref="Real"/> its age in ticks at the last update.</summary>
            internal bool OnClock;
            internal float Real;
            internal Pop(Label label) => Label = label;

            /// <summary>Lane B330: the snapshot's number is this one grown older (never a younger one of the same text).</summary>
            internal bool Continues(BattleNumber n) =>
                n.Battler == Battler && n.Value == Value && n.Word == Word && n.Colour == Colour && n.Style == Style && n.Age >= GameAge;

            /// <summary>
            /// A new number. At ×1 and below the game times it, as before lane B330; above ×1 the real clock does, from
            /// age 1: the first age drawn at ×1, so every speed gives it the 29 ticks (0.97 s) it has there.
            /// </summary>
            internal void Born(BattleNumber n, bool fast)
            {
                Tracked = true; Live = true; Seen = true; Anchor = -1; Battler = n.Battler;
                GameAge = PrevAge = n.Age;
                Life = n.Life;
                OnClock = fast;
                Real = fast ? 1f : 0f;
            }

            /// <summary>The game lists this number again, older.</summary>
            internal void Listed(BattleNumber n)
            {
                Seen = true;
                if (n.Age > GameAge) PrevAge = GameAge;
                GameAge = n.Age;
            }

            /// <summary>The speed went above ×1: this number goes on from the age it is drawn at.</summary>
            internal void ToClock(float age)
            {
                OnClock = true;
                Real = age;
            }

            /// <summary>Lane B146: <see cref="At"/> and fade updated for the drawn frame; lane B330: at the drawn <paramref name="age"/>.</summary>
            internal void Follow(Snapshot s, float age)
            {
                // lane B330: a copy stays where its battler last was once that battler is gone or its slot is another character's
                Actor a = null;
                if (HasActor && s != null && ActorOf(s, Battler) is { } found && (Live || found.Slot == Slot)) a = found;
                if (a != null)
                {
                    At = (BattlerPoints.Legacy ? GameStateView.FieldPoint(a.Position) : StateView3D.BodyPoint(a)) + 14f * Vector3.up;
                    Follows = true;
                }
                else Follows = false;
                AgeRise = age * 1.2f;
                Label.style.opacity = Mathf.Clamp01((Life - age) / 5f);
            }

            /// <summary>The game's number as listed, so still <see cref="Live"/> (lane B330: at its age on the clock); true when its text was set.</summary>
            internal bool Update(Actor a, BattleNumber n)
            {
                bool setText = false;
                Battler = n.Battler;
                Ps2X = n.X;
                Ps2Y = n.Y;
                Colour = n.Colour;
                Style = n.Style;
                Life = n.Life;
                if (n.Value != Value || n.Word != Word || n.Digits != Digits)
                {
                    Value = n.Value; Word = n.Word; Digits = n.Digits;
                    string word = n.Word switch { 0x3a => "MP", 0x3b => "Miss", 0x3c => "Immune", 0x3d => "Overkill", _ => "" };
                    Label.text = n.Digits == 0 ? word : word.Length == 0 ? n.Value.ToString() : $"{n.Value} {word}";
                    setText = true;
                }
                HasActor = a != null;
                if (a != null)
                {
                    Slot = a.Slot;
                    At = (BattlerPoints.Legacy ? GameStateView.FieldPoint(a.Position) : StateView3D.BodyPoint(a)) + 14f * Vector3.up; // lane R5: where the body is drawn
                }
                // lane B330: on the real clock the age drawn is the clock's, not the game's
                float age = OnClock ? Real : n.Age;
                AgeRise = age * 1.2f;
                Label.style.opacity = Mathf.Clamp01((n.Life - age) / 5f);
                Label.style.color = n.Colour == 1 ? new Color(.64f, 1f, .69f) : new Color(1f, .93f, .80f);
                return setText;
            }
        }

    }
}
