// FFXU (lane B180, blitz-ui-3): the blitz self-test's team-menu tour and match checks (--blitz-menus). The half-time
// menus (room 347, bltz0200) are walked with the game's own cursor, as a player would: Set Techs opens the first
// player's technique grid (the cursor moves once, then Cancel), Set Mark shows the second player's card, then his
// "Mark:" list with its EN/AT comparison. In the match it pictures the technique card and the pass ring once each and
// measures how far each radar arrow trails the game's facing.
#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using FFXU.Api;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Blitz;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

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

        private static int Window4Choice(Snapshot? s)
        {
            if (s == null) return -1;
            for (int i = 0; i < s.Messages.Count; i++)
            {
                var m = s.Messages[i];
                if (m.Window == BlitzTechMenu.WindowTechGrid && m.State == 2) return m.Choice;
            }
            return -1;
        }

        private static IEnumerator WaitTechUpdates(GameHost host, int minUpdates, Func<bool>? until = null, double maxSeconds = 4.0)
        {
            uint u0 = host.View.Current != null ? host.View.Current.Update : 0;
            double since = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble - since < maxSeconds)
            {
                var cur = host.View.Current;
                bool enough = cur != null && unchecked(cur.Update - u0) >= (uint)Math.Max(0, minUpdates);
                if (enough && (until == null || until())) yield break;
                yield return null;
            }
        }

        private bool CheckTechCursorSynced(GameHost host, Ui ui, string step, out int cursor)
        {
            int w4 = Window4Choice(host.View.Current);
            int native = ui.Blitz.TechMenu.Cursor;
            int grid = ui.BlitzTechMenu.GridCursor;
            cursor = grid;
            if (w4 != native || native != grid)
            {
                Finish(false, $"tech-menu cursor desync at {step}: win4={w4} native={native} grid={grid}");
                return false;
            }
            return true;
        }

        private IEnumerator CaptureTechMenuSizes(GameHost host, Ui ui, Vector2Int[] specs, string prefix, bool assertClassicAligned)
        {
            var view = ui.BlitzTechMenu;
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
                        string tag = $"techmenu-{prefix}-{Screen.width}x{Screen.height}-{look}";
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
                            if (assertClassicAligned && hasW4)
                            {
                                if (Mathf.Abs(fb.x - w4.x) > 3f || Mathf.Abs(fb.width - w4.width) > 3f || fb.y < w4.yMax - 1f)
                                {
                                    Finish(false, $"Classic footer misaligned at {tag}: footer=({fb.x:F1},{fb.y:F1},{fb.width:F1}x{fb.height:F1}) vs w4=({w4.x:F1},{w4.y:F1},{w4.width:F1}x{w4.height:F1})");
                                    yield break;
                                }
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
        }

        private static void ApplyFiveSlotDrillRecord(byte[] b)
        {
            b[15] = 3; // edit_slot = 3 (Slot 4/5)
            b[17] = 5; // slot_count = 5
            BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(20), 934); // base_hp
            BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(22), 864); // current_hp (after Tackle Slip -70)
            b[24] = 29; b[25] = 32; b[26] = 41; // Key techs: Nap Tackle, Wither Tackle, Anti-Venom 2
            b[27] = 5; b[28] = 11; b[29] = 27; b[30] = 46; b[31] = 53; // 5 equipped techs
            uint lp1 = (1u << 1) | (1u << 3) | (1u << 5) | (1u << 11) | (1u << 19) | (1u << 27) | (1u << 29);
            uint lp2 = (1u << 2) | (1u << 11) | (1u << 16) | (1u << 23) | (1u << 26); // 32, 41, 46, 53, 56
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(32), lp1);
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(36), lp2);
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(40), lp1 | (1u << 6) | (1u << 14));
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(44), lp2 | (1u << 5) | (1u << 20));
        }

        private IEnumerator ReopenTechGridFromSlots(GameHost host, Ui ui, BlitzTechMenuState tm, BlitzTechMenu view, string why)
        {
            var retry = new SelfTestInput.ScanTapRetry();
            double deadline = Time.realtimeSinceStartupAsDouble + 6.0;
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                if (tm.GridOpen && view.RemasteredShown && Window4Choice(host.View.Current) >= 0)
                {
                    yield return WaitTechUpdates(host, 6);
                    yield break;
                }
                if (host.View.Current is { } s && MenuMessage(s, ui) == TechSlots)
                    retry.TryTap(host, 1, ConfirmScan, s.Update, Time.realtimeSinceStartupAsDouble, holdUpdates: 2);
                yield return null;
            }
            int lastMsg = host.View.Current != null ? MenuMessage(host.View.Current, ui) : -1;
            Finish(false, $"tech-menu did not re-open window 4 from slot list ({why}; menuMsg={lastMsg} open={tm.GridOpen})");
        }

        /// <summary>
        /// Lane B389: verifies BlitzTechMenu on the live Set Techs grid (msg 33/34): keyboard (1x, 4x, fast double-press),
        /// gamepad D-pad, mouse hover &amp; ring-wrap click (Next Page / Previous Page / Drop Tech / exact tech pick),
        /// Confirm on unlearned tech, Remastered &amp; Classic pictures (16:9 &amp; 21:9, Page 1 &amp; Page 2, 1-slot &amp; 5-slot),
        /// hidden-window cleanup on leaving, and optional 1x steady-state cost (--blitz-cost=S).
        /// </summary>
        private IEnumerator TechMenuDrill(GameHost host, Ui ui)
        {
            var tm = ui.Blitz.TechMenu;
            var view = ui.BlitzTechMenu;
            var specs = _sizes.Count > 0
                ? _sizes.ToArray()
                : new[] { new Vector2Int(1280, 720), new Vector2Int(1680, 720) };
            bool classic0 = FFXU.Runtime.Looks.LiveLook.Classic;

            Log($"tech-menu open: slot {tm.Slot} player {tm.Player} hp {tm.CurrentHp}/{tm.BaseHp} slots {tm.SlotCount} edit {tm.EditSlot} page {tm.Page} cursor {tm.Cursor} learned {tm.LearnedCount()}");
            Log($"tech-menu header: {view.HeaderText}");
            Log($"tech-menu footer: {view.FooterText}");

            double speed0 = host.Game != null ? host.Game.Speed : 1.0;
            if (host.Game != null && Math.Abs(speed0 - 1.0) > 0.01) host.Game.SetSpeed(1.0);
            try
            {
                if (!CheckTechCursorSynced(host, ui, "initial", out int beforeCursor)) yield break;

                // 1. 1x keyboard Down then Up + fast double-press Down then back Up
                SelfTestInput.TapIfIdle(host, DownScan, 2);
                yield return WaitTechUpdates(host, 6, () => view.GridCursor != beforeCursor, 2.5);
                if (!CheckTechCursorSynced(host, ui, "kbd-1x-down", out int afterDown)) yield break;
                if (afterDown == beforeCursor) { Finish(false, $"tech-menu 1x Down stayed at {beforeCursor}"); yield break; }

                SelfTestInput.TapIfIdle(host, UpScan, 2);
                yield return WaitTechUpdates(host, 6, () => view.GridCursor == beforeCursor, 2.5);
                if (!CheckTechCursorSynced(host, ui, "kbd-1x-up", out int afterUp)) yield break;
                if (afterUp != beforeCursor) { Finish(false, $"tech-menu 1x Up landed at {afterUp}, expected {beforeCursor}"); yield break; }

                // Fast double-press at 1x
                SelfTestInput.TapIfIdle(host, DownScan, 2);
                yield return WaitTechUpdates(host, 4);
                SelfTestInput.TapIfIdle(host, DownScan, 2);
                yield return WaitTechUpdates(host, 8, () => view.GridCursor == (beforeCursor + 2) % 32, 3.0);
                if (!CheckTechCursorSynced(host, ui, "kbd-1x-double", out int afterDouble1x)) yield break;
                Log($"tech-menu kbd-1x: {beforeCursor}->{afterDown}->{afterUp}, double->{afterDouble1x}");
                if (afterDouble1x != (beforeCursor + 2) % 32)
                {
                    Finish(false, $"tech-menu 1x double-press landed at {afterDouble1x}, expected {(beforeCursor + 2) % 32}");
                    yield break;
                }
                SelfTestInput.TapIfIdle(host, UpScan, 2);
                yield return WaitTechUpdates(host, 5);
                SelfTestInput.TapIfIdle(host, UpScan, 2);
                yield return WaitTechUpdates(host, 8, () => view.GridCursor == beforeCursor, 3.0);
                if (!CheckTechCursorSynced(host, ui, "kbd-1x-return", out _)) yield break;

                // 2. 4x speed keyboard fast double-press and return
                if (host.Game != null) host.Game.SetSpeed(4.0);
                yield return WaitTechUpdates(host, 4);
                SelfTestInput.TapIfIdle(host, DownScan, 2);
                yield return WaitTechUpdates(host, 4);
                SelfTestInput.TapIfIdle(host, DownScan, 2);
                yield return WaitTechUpdates(host, 8, () => view.GridCursor == (beforeCursor + 2) % 32, 3.0);
                if (!CheckTechCursorSynced(host, ui, "kbd-4x-double", out int afterDouble4x)) yield break;
                Log($"tech-menu kbd-4x-double: {afterDouble4x}");
                if (afterDouble4x != (beforeCursor + 2) % 32)
                {
                    Finish(false, $"tech-menu 4x double-press landed at {afterDouble4x}, expected {(beforeCursor + 2) % 32}");
                    yield break;
                }
                SelfTestInput.TapIfIdle(host, UpScan, 2);
                yield return WaitTechUpdates(host, 5);
                SelfTestInput.TapIfIdle(host, UpScan, 2);
                yield return WaitTechUpdates(host, 8, () => view.GridCursor == beforeCursor, 3.0);
                if (!CheckTechCursorSynced(host, ui, "kbd-4x-return", out _)) yield break;
                if (host.Game != null) host.Game.SetSpeed(1.0);
                yield return WaitTechUpdates(host, 4);

                // 3. Virtual Gamepad D-pad Down then Up
                using (var pad = new SelfTestInput())
                {
                    pad.SendPad(new GamepadState { buttons = 1u << (int)GamepadButton.DpadDown });
                    yield return WaitTechUpdates(host, 3);
                    pad.ReleasePad();
                    yield return WaitTechUpdates(host, 6, () => view.GridCursor == (beforeCursor + 1) % 32, 3.0);
                    if (!CheckTechCursorSynced(host, ui, "pad-down", out int padDown)) yield break;
                    if (padDown != (beforeCursor + 1) % 32)
                    {
                        Finish(false, $"tech-menu pad Down landed at {padDown}, expected {(beforeCursor + 1) % 32}");
                        yield break;
                    }
                    pad.SendPad(new GamepadState { buttons = 1u << (int)GamepadButton.DpadUp });
                    yield return WaitTechUpdates(host, 3);
                    pad.ReleasePad();
                    yield return WaitTechUpdates(host, 6, () => view.GridCursor == beforeCursor, 3.0);
                    if (!CheckTechCursorSynced(host, ui, "pad-up", out int padUp)) yield break;
                    Log($"tech-menu pad: down->{padDown} up->{padUp}");
                }

                // 4. Page 1 pictures (1-slot player, Remastered & Classic, 16:9 & 21:9) + Classic alignment assertion
                yield return CaptureTechMenuSizes(host, ui, specs, "p1-1slot", assertClassicAligned: true);
                if (_done) yield break;

                // 5. Mouse hover cell 2 (Sphere Shot), then ring-wrap mouse click Next Page (31) -> Page 2 pictures -> Previous Page (31)
                var cell2 = view.GridRowElement(2);
                if (cell2 == null) { Finish(false, "tech-menu grid row 2 missing"); yield break; }
                SelfTestInput.SendPointer(cell2, click: false, UnityEngine.UIElements.PointerType.mouse);
                yield return WaitTechUpdates(host, 6, () => view.GridCursor == 2, 4.0);
                if (!CheckTechCursorSynced(host, ui, "mouse-hover-2", out int hoverCur)) yield break;
                Log($"tech-menu mouse-hover-2: cursor {hoverCur}");
                if (hoverCur != 2) { Finish(false, $"tech-menu mouse hover row 2 landed at {hoverCur}"); yield break; }
                // Clear synthetic pointer hover from cell 2 so subsequent Page 2 / 5-slot screenshots have no stale :hover band
                using (var leave = UnityEngine.UIElements.PointerLeaveEvent.GetPooled())
                {
                    leave.target = cell2;
                    cell2.SendEvent(leave);
                }

                var cell31 = view.GridRowElement(BlitzTechMenuState.PageToggleRow);
                if (cell31 == null) { Finish(false, "tech-menu grid row 31 missing"); yield break; }
                SelfTestInput.SendPointer(cell31, click: true, UnityEngine.UIElements.PointerType.mouse);
                yield return WaitTechUpdates(host, 8, () => tm.IsPage2 && Window4Choice(host.View.Current) >= 0, 5.0);
                if (!tm.IsPage2) { Finish(false, "tech-menu mouse click Next Page (31) did not open Page 2"); yield break; }
                yield return WaitTechUpdates(host, 4);
                if (!CheckTechCursorSynced(host, ui, "mouse-page2", out int p2Cur)) yield break;
                Log($"tech-menu page2 opened: page={tm.Page} cursor={p2Cur} header={view.HeaderText}");

                yield return CaptureTechMenuSizes(host, ui, specs, "p2-1slot", assertClassicAligned: true);
                if (_done) yield break;

                // Click Previous Page (31) back to Page 1
                SelfTestInput.SendPointer(cell31, click: true, UnityEngine.UIElements.PointerType.mouse);
                yield return WaitTechUpdates(host, 8, () => !tm.IsPage2 && Window4Choice(host.View.Current) >= 0, 5.0);
                if (tm.IsPage2) { Finish(false, "tech-menu mouse click Previous Page (31) did not return to Page 1"); yield break; }
                yield return WaitTechUpdates(host, 4);
                if (!CheckTechCursorSynced(host, ui, "mouse-page1-return", out int p1Cur)) yield break;
                Log($"tech-menu page1 returned: page={tm.Page} cursor={p1Cur}");

                // 6. 5-slot player visual drill (read-only FFXU copy override, never touches guest memory)
                ui.Blitz.TechMenuOverrideForTest = ApplyFiveSlotDrillRecord;
                try
                {
                    yield return WaitTechUpdates(host, 6);
                    Log($"tech-menu 5slot header: {view.HeaderText} | footer: {view.FooterText}");
                    yield return CaptureTechMenuSizes(host, ui, specs, "p1-5slot", assertClassicAligned: true);
                    if (_done) yield break;
                }
                finally
                {
                    ui.Blitz.TechMenuOverrideForTest = null;
                }
                yield return WaitTechUpdates(host, 6);

                // 7. Optional steady-state cost measurement at 1x speed in Remastered and Classic (--blitz-cost=S)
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
                    for (int f = 0; f < 8; f++) yield return null;
                }

                // 8. Confirm on an unlearned tech (cell 4, Venom Shot): in bltz0200.ebp (0x1b110), confirming an
                //    unlearned cell clears v15[player*5 + edit_slot] = 0 and exits the grid back to Window 0.
                var cell4 = view.GridRowElement(4);
                if (cell4 == null) { Finish(false, "tech-menu grid row 4 missing"); yield break; }
                SelfTestInput.SendPointer(cell4, click: true, UnityEngine.UIElements.PointerType.mouse);
                yield return WaitTechUpdates(host, 8, () => !tm.GridOpen, 5.0);
                if (tm.GridOpen) { Finish(false, "confirm on unlearned cell 4 did not exit grid per bltz0200"); yield break; }
                yield return WaitTechUpdates(host, 8, () => MenuMessage(host.View.Current, ui) == TechSlots, 4.0);
                uint maskAfterUnlearned = BlitzTechMenu.HiddenMessageMask(ui.Blitz.State, tm, host.View.Current, false, false);
                string w0AfterUnlearned = ui.Messages.DrawnForTest(0);
                Log($"tech-menu unlearned-confirm: eq0={tm.Equipped[0]} gridOpen={tm.GridOpen} mask=0x{maskAfterUnlearned:x} w0={w0AfterUnlearned} menuMsg={MenuMessage(host.View.Current, ui)}");
                if (tm.Equipped[0] != 0 || maskAfterUnlearned != 0u || view.RemasteredShown || w0AfterUnlearned == "no")
                {
                    Finish(false, $"after unlearned cell 4 expected eq0=0 mask=0 rem=false w0!=no, got eq0={tm.Equipped[0]} mask=0x{maskAfterUnlearned:x} rem={view.RemasteredShown} w0={w0AfterUnlearned}");
                    yield break;
                }

                // 9. Re-open window 4 from slot list (msg 22) and click cell 0 (Jecht Shot) -> equips tech 1
                yield return ReopenTechGridFromSlots(host, ui, tm, view, "for cell 0 pick");
                if (_done) yield break;
                var pick0 = view.GridRowElement(0);
                if (pick0 == null) { Finish(false, "tech-menu grid row 0 missing on re-open"); yield break; }
                SelfTestInput.SendPointer(pick0, click: true, UnityEngine.UIElements.PointerType.mouse);
                yield return WaitTechUpdates(host, 8, () => !tm.GridOpen, 5.0);
                yield return WaitTechUpdates(host, 8, () => MenuMessage(host.View.Current, ui) == TechSlots, 4.0);
                uint maskAfterPick = BlitzTechMenu.HiddenMessageMask(ui.Blitz.State, tm, host.View.Current, false, false);
                Log($"tech-menu click-pick-0: eq0={tm.Equipped[0]} mask=0x{maskAfterPick:x} w0={ui.Messages.DrawnForTest(0)}");
                if (tm.Equipped[0] != 1 || maskAfterPick != 0u)
                {
                    Finish(false, $"mouse click cell 0 (Jecht Shot) expected eq0=1 mask=0, got eq0={tm.Equipped[0]} mask=0x{maskAfterPick:x}");
                    yield break;
                }

                // 10. Re-open window 4 and ring-wrap click Drop Tech (row 30) -> clears slot, clears mask, restores Window 0
                yield return ReopenTechGridFromSlots(host, ui, tm, view, "for Drop Tech");
                if (_done) yield break;
                var cell30 = view.GridRowElement(BlitzTechMenuState.DropTechRow);
                if (cell30 == null) { Finish(false, "tech-menu grid row 30 missing"); yield break; }
                SelfTestInput.SendPointer(cell30, click: true, UnityEngine.UIElements.PointerType.mouse);
                yield return WaitTechUpdates(host, 8, () => !tm.GridOpen, 5.0);
                if (tm.GridOpen) { Finish(false, "tech-menu mouse click Drop Tech (30) did not leave grid"); yield break; }
                yield return WaitTechUpdates(host, 8, () => MenuMessage(host.View.Current, ui) == TechSlots, 4.0);
                uint maskAfterLeave = BlitzTechMenu.HiddenMessageMask(ui.Blitz.State, tm, host.View.Current, false, false);
                string w0AfterLeave = ui.Messages.DrawnForTest(0);
                Log($"tech-menu drop-tech: eq0={tm.Equipped[0]} gridOpen={tm.GridOpen} remShown={view.RemasteredShown} mask=0x{maskAfterLeave:x} w0={w0AfterLeave}");
                if (maskAfterLeave != 0u || view.RemasteredShown || tm.Equipped[0] != 0 || w0AfterLeave == "no")
                {
                    Finish(false, $"after Drop Tech expected mask=0 remShown=false eq0=0 w0!=no, got mask=0x{maskAfterLeave:x} rem={view.RemasteredShown} eq0={tm.Equipped[0]} w0={w0AfterLeave}");
                    yield break;
                }

                Finish(true, $"tech-menu verified: kbd 1x/4x/double, pad, mouse hover/wrap/p2/unlearned/pick(Jecht Shot)/drop, 1-slot & 5-slot, Classic aligned, mask cleared");
            }
            finally
            {
                ui.Blitz.TechMenuOverrideForTest = null;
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
        private static int MenuMessage(Snapshot? s, Ui ui)
        {
            if (s == null) return -1;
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
