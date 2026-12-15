// FFXU (lane B180, blitz-ui-3): the blitz self-test's team-menu tour and match checks (--blitz-menus). The half-time
// menus (room 347, bltz0200) are walked with the game's own cursor, as a player would: Set Techs opens the first
// player's technique grid (the cursor moves once, then Cancel), Set Mark shows the second player's card, then his
// "Mark:" list with its EN/AT comparison. In the match it pictures the technique card and the pass ring once each and
// measures how far each radar arrow trails the game's facing.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using FFXU.Api;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Blitz;
using UnityEngine;

namespace FFXU.Runtime.SelfTests
{
    internal sealed partial class BlitzSelfTest
    {
        // bltz0200's messages (the same numbers in every language)
        internal const int SetTechsList = 20, TechSlots = 22, TechGrid = 33, TechGridNext = 34, SetMarkList = 37, MarkList = 39;
        private const int CancelScan = 0x2d;
        /// <summary><see cref="MenuKey"/>: no key this time (a picture first), and not the generic answer either.</summary>
        internal const int Hold = -1;

        private bool _menus;
        private string? _menuShotText;
        private bool _techsOpened, _techMoved, _techMovedShot, _techsDone;
        private int _techCancels;
        private bool _markHover, _markHoverShot, _markOpened, _markMoved, _markMovedShot, _markDone;
        // lane B376: the Mark list's hover, logged once per row (the colour each of the hovered opponent's techniques is
        // drawn in), and the picture at the first opponent with a technique to learn and one not to
        private int _colourRow = -1;
        private bool _colourWait, _colourShot;
        private bool _techCardShot, _techEquippedShot, _passRingShot;
        private readonly HashSet<string> _menuSized = new HashSet<string>();
        // the arrows against the game's facing: the worst lag in the last second, and over the run
        private float _lagSecond, _lagRun;
        private int _lagFrames, _lagSlowFrames;

        /// <summary>Lane B389: navigates bltz0200 straight into the first eligible player's Set Techs grid (msg 33).</summary>
        private static int TechMenuNavKey(Snapshot s, Ui ui)
        {
            var state = ui.Blitz.State;
            if (!state.SetUp) return 0;
            // Already on the tech grid -> hold for TechMenuDrill
            if ((Showing(s, state, TechGrid) ?? Showing(s, state, TechGridNext)) != null) return Hold;
            // On a player's tech slots (msg 22..26) -> Confirm opens the grid
            for (int m = 22; m <= 26; m++)
                if (Showing(s, state, m) != null) return ConfirmScan;
            // On Set Techs player list (msg 20) -> pick player 0 (Tidus, who always has slots)
            var list = Showing(s, state, SetTechsList);
            if (list != null) return list.Choice > 0 ? UpScan : ConfirmScan;
            // On Assign Positions / Proceed? / Exhibition -> let KeyFor answer (Yes/Confirm)
            return 0;
        }

        /// <summary>
        /// Lane B389: verifies BlitzTechMenu on the live Set Techs grid (msg 33), checks keyboard cursor navigation,
        /// captures Remastered &amp; Classic pictures at 16:9 and 21:9 (or --blitz-sizes), checks non-overlap bounds,
        /// and optionally measures steady-state frame cost (--blitz-cost=S) in both looks.
        /// </summary>
        private IEnumerator TechMenuDrill(GameHost host, Ui ui)
        {
            var tm = ui.Blitz.TechMenu;
            var view = ui.BlitzTechMenu;
            Log($"tech-menu open: slot {tm.Slot} player {tm.Player} hp {tm.CurrentHp}/{tm.BaseHp} slots {tm.SlotCount} edit {tm.EditSlot} page {tm.Page} cursor {tm.Cursor} learned {tm.LearnedCount()}");
            Log($"tech-menu header: {view.HeaderText}");
            Log($"tech-menu footer: {view.FooterText}");

            // 1. Verify keyboard cursor moves cleanly Down then Up while Remastered menu is open
            double speed0 = host.Game != null ? host.Game.Speed : 1.0;
            if (host.Game != null && Math.Abs(speed0 - 1.0) > 0.01) host.Game.SetSpeed(1.0);
            try
            {
                int beforeCursor = view.GridCursor;
                var s0 = host.View.Current;
                uint u0 = s0 != null ? s0.Update : 0;
                host.TapUpdates(DownScan, 2);
                double waitSince = Time.realtimeSinceStartupAsDouble;
                while (Time.realtimeSinceStartupAsDouble - waitSince < 2.0)
                {
                    var cur = host.View.Current;
                    if (cur != null && unchecked(cur.Update - u0) >= 8 && view.GridCursor != beforeCursor) break;
                    yield return null;
                }
                int afterCursor = view.GridCursor;
                Log($"tech-menu cursor-move: before {beforeCursor} after {afterCursor}");
                if (afterCursor == beforeCursor)
                {
                    Finish(false, $"tech-menu keyboard Down did not move cursor (stayed at {beforeCursor})");
                    yield break;
                }

                // Move back Up onto the learned tech so Window 3 description is also visible above the card in pictures
                uint u1 = host.View.Current != null ? host.View.Current.Update : 0;
                host.TapUpdates(UpScan, 2);
                waitSince = Time.realtimeSinceStartupAsDouble;
                while (Time.realtimeSinceStartupAsDouble - waitSince < 2.0)
                {
                    var cur = host.View.Current;
                    if (cur != null && unchecked(cur.Update - u1) >= 8 && view.GridCursor == beforeCursor) break;
                    yield return null;
                }
                Log($"tech-menu cursor-return: {view.GridCursor}");
                for (int f = 0; f < 10; f++) yield return null;

                // 2. Capture pictures at 16:9 and 21:9 (or --blitz-sizes) in both Remastered and Classic looks
                var specs = _sizes.Count > 0
                    ? _sizes.ToArray()
                    : new[] { new Vector2Int(1280, 720), new Vector2Int(1680, 720) };
                int w0 = Screen.width, h0 = Screen.height;
                bool classic0 = FFXU.Runtime.Looks.LiveLook.Classic;
                host.HoldPause(this, true);
                try
                {
                    foreach (var sz in specs)
                    {
                        if (Screen.width != sz.x || Screen.height != sz.y)
                        {
                            Screen.SetResolution(sz.x, sz.y, FullScreenMode.Windowed);
                            double since = Time.realtimeSinceStartupAsDouble;
                            bool asked = false;
                            while (Screen.width != sz.x || Screen.height != sz.y)
                            {
                                double t = Time.realtimeSinceStartupAsDouble - since;
                                if (!asked && t > 0.8)
                                {
                                    asked = true;
                                    using var x = WindowX11.Open();
                                    x?.ManagerResize(sz.x, sz.y);
                                }
                                if (t > 3.0) break;
                                yield return null;
                            }
                        }
                        foreach (bool classic in new[] { false, true })
                        {
                            if (FFXU.Runtime.Looks.LiveLook.Switchable)
                                FFXU.Runtime.Looks.LiveLook.Set(classic, "blitz-tech-menu self-test");
                            for (int f = 0; f < 16; f++) yield return null;
                            string look = FFXU.Runtime.Looks.LiveLook.Classic ? "classic" : "remastered";
                            string tag = $"techmenu-{Screen.width}x{Screen.height}-{look}";
                            if (!classic)
                            {
                                var cb = view.CardBox;
                                bool hasW3 = ui.Messages.TryWindowRect(3, out var w3);
                                Log($"tech-menu bounds {tag}: remastered={view.RemasteredShown} classic={view.ClassicFooterShown} card=({cb.x:F0},{cb.y:F0},{cb.width:F0}x{cb.height:F0}) w3={(hasW3 ? $"({w3.x:F0},{w3.y:F0},{w3.width:F0}x{w3.height:F0})" : "none")}");
                                if (!view.RemasteredShown || view.ClassicFooterShown)
                                {
                                    Finish(false, $"expected Remastered menu shown at {tag} (rem={view.RemasteredShown}, cls={view.ClassicFooterShown})");
                                    yield break;
                                }
                            }
                            else
                            {
                                var fb = view.ClassicFooterBox;
                                bool hasW4 = ui.Messages.TryWindowRect(BlitzTechMenu.WindowTechGrid, out var w4);
                                Log($"tech-menu bounds {tag}: remastered={view.RemasteredShown} classic={view.ClassicFooterShown} footer=({fb.x:F0},{fb.y:F0},{fb.width:F0}x{fb.height:F0}) w4={(hasW4 ? $"({w4.x:F0},{w4.y:F0},{w4.width:F0}x{w4.height:F0})" : "none")}");
                                if (view.RemasteredShown || !view.ClassicFooterShown)
                                {
                                    Finish(false, $"expected Classic footer shown at {tag} (rem={view.RemasteredShown}, cls={view.ClassicFooterShown})");
                                    yield break;
                                }
                            }
                            yield return Capture(tag);
                        }
                    }
                }
                finally
                {
                    if (FFXU.Runtime.Looks.LiveLook.Switchable)
                        FFXU.Runtime.Looks.LiveLook.Set(classic0, "blitz-tech-menu self-test");
                    if (Screen.width != w0 || Screen.height != h0)
                    {
                        Screen.SetResolution(w0, h0, FullScreenMode.Windowed);
                        using var x = WindowX11.Open();
                        x?.ManagerResize(w0, h0);
                    }
                    host.HoldPause(this, false);
                }
                for (int f = 0; f < 8; f++) yield return null;

                // 3. Optional steady-state cost measurement at 1x speed in Remastered and Classic (--blitz-cost=S)
                if (_costSeconds > 0f)
                {
                    foreach (bool classic in new[] { false, true })
                    {
                        if (FFXU.Runtime.Looks.LiveLook.Switchable)
                            FFXU.Runtime.Looks.LiveLook.Set(classic, "blitz-tech-menu cost");
                        for (int f = 0; f < 16; f++) yield return null;
                        yield return MeasureCost(classic ? "techmenu-classic" : "techmenu-remastered", host, _costSeconds);
                    }
                    if (FFXU.Runtime.Looks.LiveLook.Switchable)
                        FFXU.Runtime.Looks.LiveLook.Set(classic0, "blitz-tech-menu cost");
                }

                Finish(true, $"tech-menu verified: cursor {beforeCursor}->{afterCursor}->{view.GridCursor}, hp {tm.CurrentHp}, footer={view.FooterText}");
            }
            finally
            {
                if (host.Game != null && Math.Abs(speed0 - 1.0) > 0.01) host.Game.SetSpeed(speed0);
            }
        }

        /// <summary>The window showing message <paramref name="msg"/> in the blitz record, else null.</summary>
        private static Message? Showing(Snapshot s, BlitzState state, int msg)
        {
            foreach (var m in s.Messages)
                if (m.State == 2 && state.MessageIn(m.Window) == msg) return m;
            return null;
        }

        /// <summary>
        /// The tour's key in room 347 (0: leave it to <see cref="KeyFor"/>; <see cref="Hold"/>: no key at all), and the
        /// picture it wants first (null none).
        /// </summary>
        private int MenuKey(Snapshot s, Ui ui, out string? shot, out string? sized)
        {
            shot = null; sized = null;
            var state = ui.Blitz.State;
            if (!state.SetUp) return 0;
            if (!_techsDone)
            {
                var grid = Showing(s, state, TechGrid) ?? Showing(s, state, TechGridNext);
                if (grid != null)
                {
                    _techsOpened = true;
                    if (!_techMoved) { _techMoved = true; sized = "-techs"; return DownScan; }
                    if (!_techMovedShot) { _techMovedShot = true; shot = $"menu-techs-moved-c{grid.Choice}"; return Hold; }
                }
                if (_techsOpened)
                {
                    // Cancel out of the grid and the player's technique slots (msg 22) back to the Set Techs list: the
                    // tour changes no technique (Confirm in the grid would toggle one, then the slot reopens it)
                    if (grid != null || Showing(s, state, TechSlots) != null)
                    {
                        if (_techCancels++ < 12) return CancelScan;
                        Log("tour: Cancel did not leave Set Techs; the tour leaves it to the game");
                    }
                    else Log($"tour: Set Techs left after {_techCancels} Cancel(s)");
                    _techsDone = true;
                    return 0;
                }
                var list = Showing(s, state, SetTechsList);
                if (list != null) return list.Choice > 0 ? UpScan : ConfirmScan;
            }
            if (!_markDone)
            {
                var marks = Showing(s, state, MarkList);
                if (marks != null)
                {
                    _markOpened = true;
                    if (!_markMoved) { _markMoved = true; sized = "-mark"; return DownScan; }
                    if (!_markMovedShot) { _markMovedShot = true; shot = $"menu-mark-moved-c{marks.Choice}"; return Hold; }
                    // "No Mark" (the last row): the tour leaves the marks as the save had them as far as it can
                    int last = (int)(marks.Flags >> 8) - 1;
                    if (marks.Choice < last)
                    {
                        // lane B376: a call after the cursor moved, the hovered opponent's card with the colour each of
                        // its lines is drawn in (the game's help: "Players can only learn Techs highlighted in blue"),
                        // and a picture at the first opponent with a technique to learn and one not to (his card is
                        // one of the game's messages 103-132: a mask of the techniques to learn, not none, not all)
                        if (_colourRow != marks.Choice)
                        {
                            if (!_colourWait) { _colourWait = true; return Hold; }
                            _colourWait = false;
                            _colourRow = marks.Choice;
                            string colours = ui.Messages.ColoursForTest(0, all: true);
                            int card = state.MessageIn(0);
                            Log($"mark colours: row {marks.Choice} card {card}{colours}");
                            if (!_colourShot && card > 102 && card < 133 && colours.Contains("#9cf6fb"))
                            {
                                _colourShot = true;
                                shot = $"menu-mark-colours-c{marks.Choice}";
                                return Hold;
                            }
                        }
                        return DownScan;
                    }
                    _markDone = true;
                    return ConfirmScan;
                }
                var setMark = Showing(s, state, SetMarkList);
                if (setMark != null && !_markOpened)
                {
                    // the second player's card first (the cursor's row, as hover would show it), then his marks
                    if (setMark.Choice < 1) return DownScan;
                    if (setMark.Choice > 1) return UpScan;
                    if (!_markHover) { _markHover = true; return Hold; }
                    if (!_markHoverShot) { _markHoverShot = true; shot = "menu-setmark-hover-c1"; return Hold; }
                    return ConfirmScan;
                }
            }
            return 0;
        }

        // lane B283: --blitz-mark-all marks, at the first half-time, opponent row p for each of our players p through the
        // game's Set Mark menu. A swimmer can only copy a technique from the opponent he marks (bltz0000's candidate list
        // checks v14[slot] == the user), so a run warped into a match with no marks never sees a Tech Copy window.
        private bool _markAll;
        private MarkAllWalk _markAllWalk = MarkAllWalk.Start;

        /// <summary>The mark-all walk's key in room 347 (0: leave it to <see cref="KeyFor"/>).</summary>
        private int MarkAllKey(Snapshot s, Ui ui)
        {
            var state = ui.Blitz.State;
            if (!state.SetUp || _markAllWalk.Done) return 0;
            var marks = Showing(s, state, MarkList);
            var setMark = marks == null ? Showing(s, state, SetMarkList) : null;
            int key = _markAllWalk.Step(marks == null ? -1 : (int)(marks.Flags >> 8), marks?.Choice ?? 0,
                setMark == null ? -1 : (int)(setMark.Flags >> 8), setMark?.Choice ?? 0, out int marked, out bool finished);
            if (marked >= 0) Log($"mark-all: player row {marked} marks opponent row {marked}");
            if (finished) Log($"mark-all: {marked + 1} players marked; marks now {MarksText(state)}");
            return key;
        }

        /// <summary>
        /// The mark-all walk over the half-time lists: in the Set Mark list (players + a last "leave" row) pick player row
        /// p, then in his Mark list (opponents + a last "no mark" row) pick opponent row p, for p = 0, 1, ... in turn.
        /// Returns the key to tap, 0 to leave the list to <see cref="KeyFor"/> (its Confirm or, at the end, its walk to the
        /// last row). Rows are the list's row count, -1 when that list is not showing.
        /// </summary>
        internal struct MarkAllWalk
        {
            internal int Next, Picked;
            internal static MarkAllWalk Start => new MarkAllWalk { Next = 0, Picked = -1 };
            internal bool Done => Next < 0;

            internal int Step(int markRows, int markChoice, int setMarkRows, int setMarkChoice, out int marked,
                out bool finished)
            {
                marked = -1;
                finished = false;
                if (Next < 0) return 0;
                if (markRows >= 0)
                {
                    int target = Picked;
                    if (target < 0 || target >= markRows - 1) return 0; // not ours to answer: KeyFor's Confirm
                    if (markChoice < target) return DownScan;
                    if (markChoice > target) return UpScan;
                    marked = target;
                    Next = target + 1;
                    Picked = -1;
                    return ConfirmScan;
                }
                if (setMarkRows < 0) return 0;
                int players = setMarkRows - 1;
                if (Next >= players)
                {
                    marked = players - 1;
                    finished = true;
                    Next = -1;
                    return 0; // KeyFor's team-list rule goes Down to the last row and Confirms it
                }
                if (setMarkChoice < Next) return DownScan;
                if (setMarkChoice > Next) return UpScan;
                Picked = Next;
                return ConfirmScan;
            }
        }

        private static string MarksText(BlitzState state)
        {
            var b = new System.Text.StringBuilder();
            for (int i = 0; i < 6; i++) b.Append(i == 0 ? "" : ",").Append(state.Mark[i]);
            return b.ToString();
        }

        /// <summary>Each new choice window in room 347 once (the game's text, its rows as FFXU draws them, the cards).</summary>
        private bool MenuShotWanted(Snapshot s, int openFor) =>
            _menus && s.World.Map == HalftimeRoom && openFor >= ChoiceHoldUpdates / 2 && _choiceText != null
            && _choiceText != _menuShotText;

        /// <summary>The message the open choice window shows (its number in the blitz record), -1 none.</summary>
        private static int MenuMessage(Snapshot s, Ui ui)
        {
            foreach (var m in s.Messages)
                if (m.State == 2 && m.Choice >= 0 && (m.Flags >> 8) > 0) return ui.Blitz.State.MessageIn(m.Window);
            return -1;
        }

        private string MenuLine(Snapshot s, Ui ui)
        {
            var b = new System.Text.StringBuilder();
            var state = ui.Blitz.State;
            foreach (var m in s.Messages)
            {
                if (m.State != 2) continue;
                b.Append(" | w").Append(m.Window).Append(" msg ").Append(state.MessageIn(m.Window))
                    .Append(" flags ").Append(m.Flags).Append(" choice ").Append(m.Choice)
                    .Append(' ').Append(ui.Messages.RowsForTest(m.Window))
                    // lane B376: the lines the window draws in a colour of their own, with their colour
                    .Append(" colours ").Append(ui.Messages.ColoursForTest(m.Window));
            }
            var cards = ui.BlitzCards;
            if (cards.SetupShown) b.Append(" | card ").Append(cards.SetupText.Replace('\n', '/'));
            if (cards.TechsShown) b.Append(" | techs ").Append(cards.TechText.Replace('\n', '/'));
            return b.ToString();
        }

        /// <summary>In a match: the technique card and the pass ring once each, and the arrows' lag behind the facing.</summary>
        private IEnumerator MatchChecks(GameHost host, Ui ui)
        {
            var radar = ui.Blitz;
            var state = radar.State;
            if (!state.Active) yield break;
            float worst = 0;
            for (int i = 0; i < BlitzState.Slots; i++)
            {
                if (!state.HasYaw(i) || !state.HasSlot(i)) continue;
                float lag = Mathf.Abs(Mathf.DeltaAngle(radar.Facings.Shown(i) * Mathf.Rad2Deg, state.Yaw[i] * Mathf.Rad2Deg));
                worst = Mathf.Max(worst, lag);
            }
            _lagFrames++;
            if (worst > 30f) _lagSlowFrames++;
            _lagSecond = Mathf.Max(_lagSecond, worst);
            _lagRun = Mathf.Max(_lagRun, worst);
            if (!_techCardShot && ui.BlitzCards.TechsShown)
            {
                _techCardShot = true;
                Log($"tech card: holder {state.Holder} hp {state.HolderHp} pass {state.PassBase} shoot {state.ShootBase}"
                    + $" techs {state.TechCount}: {ui.BlitzCards.TechText.Replace('\n', '/')}");
                yield return Capture("techcard");
                if (_sizes.Count > 0 && _menuSized.Add("techcard")) yield return Sizes(host, "-techcard");
                if (state.TechCount > 0) _techEquippedShot = true;
            }
            if (!_techEquippedShot && ui.BlitzCards.TechsShown && state.TechCount > 0)
            {
                _techEquippedShot = true;
                Log($"tech card (equipped): holder {state.Holder} hp {state.HolderHp} pass {state.PassBase} shoot {state.ShootBase}"
                    + $" techs {state.TechCount}: {ui.BlitzCards.TechText.Replace('\n', '/')}");
                yield return Capture("techcard-equipped");
                if (_sizes.Count > 0 && _menuSized.Add("techcard-equipped")) yield return Sizes(host, "-techcard-equipped");
            }
            if (!_passRingShot && radar.PassRingSlot >= 0)
            {
                _passRingShot = true;
                Log($"pass ring: slot {radar.PassRingSlot} (game's target {state.PassTarget}, cursor {state.PassCursor},"
                    + $" candidates {state.PassCandidates[0]},{state.PassCandidates[1]},{state.PassCandidates[2]},"
                    + $"{state.PassCandidates[3]}; holder {state.Holder})");
                yield return Capture("passring");
                if (_sizes.Count > 0 && _menuSized.Add("passring")) yield return Sizes(host, "-passring");
            }
        }

        /// <summary>The once-a-second facing line (the worst arrow lag this second and over the run).</summary>
        private string FacingLine(BlitzState state)
        {
            int known = 0;
            for (int i = 0; i < BlitzState.Slots; i++) if (state.HasYaw(i) && state.HasSlot(i)) known++;
            string line = string.Format(CultureInfo.InvariantCulture,
                "facing: {0} swimmers with a facing, arrow lag max {1:F1}° this second, {2:F1}° run, {3}/{4} frames over 30°",
                known, _lagSecond, _lagRun, _lagSlowFrames, _lagFrames);
            _lagSecond = 0;
            return line;
        }

        /// <summary>The first match frame: each swimmer's facing as the game holds it and as the arrow shows it.</summary>
        private static string KickoffLine(BlitzRadar radar)
        {
            var state = radar.State;
            var b = new System.Text.StringBuilder("kickoff facings (game/arrow °):");
            for (int i = 0; i < BlitzState.Slots; i++)
            {
                if (!state.HasSlot(i) || !state.HasYaw(i)) continue;
                b.Append(' ').Append(i).Append('=')
                    .Append((state.Yaw[i] * Mathf.Rad2Deg).ToString("F0", CultureInfo.InvariantCulture)).Append('/')
                    .Append((radar.Facings.Shown(i) * Mathf.Rad2Deg).ToString("F0", CultureInfo.InvariantCulture));
            }
            return b.ToString();
        }
    }
}
