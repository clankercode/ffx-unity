// FFXU (lane B386, gear-exchange): live verification self-test for the battle results Gear exchange screen.
// Usage: --selftest-gear-exchange --devsave=79 --battle=17,0,1 --assume-focus [--look=classic] [--gear-exchange-shots[=DIR]]
// Lane B536 review: with --gear-exchange-autosale --auto-battle-results=on, after the first battle reaches the
// exchange the check fights two more with auto battle and no taps in the results: unmarked won pieces must stop
// at the exchange (leaves by the game's own Select), then remembered pieces must skip it, held gear byte-identical.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.EquipmentMarks;
using FFXU.Runtime.Saves;
using UnityEngine;
using UnityEngine.UIElements;
using Debug = UnityEngine.Debug;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B386 live check: boots a developer save (default 79), packs it via <see cref="FfxGame.RequestSavePack"/>,
    /// fills all 200 equipment slots in the packed save by cloning that developer save's own real equipment entries
    /// (with <c>worn_by = 0xff</c> and a recomputed <see cref="SaveLibrary.Crc"/>), reloads it through
    /// <see cref="FfxGame.RequestSaveLoad"/>, fights an equipment-dropping battle (default <c>17,0,1</c>), and
    /// verifies the live Gear exchange screen (whole-row fit, no overlap, 200 held native records, row facts on both
    /// sides, simultaneous held &amp; won details, 1-step-per-notch wheel scroll with zero bounce, keyboard cursor
    /// tracking), then renders <c>Soft Armguard</c> (<c>w088</c>) and a skinned gear model (<c>w080</c>) in the 3D
    /// spoils tray.
    /// </summary>
    internal sealed class GearExchangeSelfTest : MonoBehaviour
    {
        private const int ConfirmKey = 0x1c, DownKey = 0xd0, AutoBattleKey = 0x3e, PowerupKey = 0x3c, SelectKey = 0x31;
        private const int SaveEquipOffset = 0x44dc; // SaveData (+0x40) + (g_Equipment 0x0113_0f2c - g_SaveData 0x0112_ca90)
        private const int EquipSlots = 200;
        private const int EquipStride = 22;
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        private (int field, int group, int formation) _battle = (17, 0, 1);
        private string? _shotDir;
        /// <summary>B536 review: the held records captured at the last auto-sale leg's exchange. Stage 08 reads
        /// them from here (trimmed) when the live read is 0 — after the legs, the results are closed and
        /// BattleEndHeldGear reads 0 by contract, and BattleView.GearCount is 0 too.</summary>
        private byte[]? _heldAtExchangeBytes;
        private int _heldAtExchangeCount = -1;
        private double _started, _limit;
        private bool _finished;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-gear-exchange")) return;
            new GameObject("Gear exchange check").AddComponent<GearExchangeSelfTest>();
        }

        private void Awake()
        {
            // lane B492: the view logs its frames only while a check reads them (the panel's motion, below)
            BattleEndView.LogFrames = true;
            _started = Time.realtimeSinceStartupAsDouble;
            _limit = GameSettings.Int("selftest-timeout", 260);
            string[] parts = (GameSettings.Arg("battle") ?? "17,0,1").Split(',');
            if (parts.Length == 3 && int.TryParse(parts[0], out int f) && int.TryParse(parts[1], out int g)
                && int.TryParse(parts[2], out int n))
                _battle = (f, g, n);
            _shotDir = GameSettings.Arg("gear-exchange-shots");
            // a relative folder is under the run's data folder (Unity would take it from the player's own)
            if (!string.IsNullOrEmpty(_shotDir) && !Path.IsPathRooted(_shotDir))
                _shotDir = Path.Combine(Paths.Data, _shotDir);
            if (string.IsNullOrEmpty(_shotDir))
                _shotDir = Path.Combine(Paths.Data, "gear-exchange-shots");
        }

        private void Start() => StartCoroutine(Run());

        private static double Now() => Time.realtimeSinceStartupAsDouble;

        private static string AspectTag()
        {
            float r = Screen.height > 0 ? (float)Screen.width / Screen.height : 1.777f;
            if (r > 2.1f) return "21x9";
            if (r < 1.5f) return "4x3";
            return "16x9";
        }

        private static string LookTag() => Looks.LiveLook.Classic ? "classic" : "remastered";

        private bool TimedOut(string step)
        {
            if (Now() - _started <= _limit) return false;
            Finish(false, $"timed out after {_limit:0}s during {step}");
            return true;
        }

        private IEnumerator Run()
        {
            yield return null;
            while (Ui.Instance == null || GameHost.Instance == null || GameHost.Instance.Game == null)
            {
                if (TimedOut("startup")) yield break;
                yield return null;
            }
            var host = GameHost.Instance;
            var ui = Ui.Instance;
            var game = host.Game;

            // 1. Wait for developer save field control.
            {
                double readySince = -1;
                while (true)
                {
                    if (TimedOut("initial devsave field")) yield break;
                    if (host.Error.Length != 0) { Finish(false, host.Error); yield break; }
                    if (IsFieldReady(host.View.Current) && game.LoadAvailability == 1)
                    {
                        if (readySince < 0) readySince = Now();
                        if (Now() - readySince > 0.6) break;
                    }
                    else readySince = -1;
                    yield return null;
                }
            }

            // 2. Pack developer save, fill all 200 equipment slots from its own real gear, recompute CRC, and reload.
            byte[] packed = new byte[SaveLibrary.SaveSize];
            byte[] text = new byte[2048];
            if (!game.RequestSavePack())
            {
                Finish(false, "RequestSavePack failed: " + game.LastError);
                yield break;
            }
            int code = 0;
            double until = Now() + 10.0;
            while (Now() < until && (code = game.TakeSavePack(packed, text)) == 0) yield return null;
            if (code != 1)
            {
                Finish(false, $"TakeSavePack failed (code {code}): {FfxGame.SaveResponseText(text)}");
                yield break;
            }

            int beforeUsed = FillEquipmentSlotsFromSelf(packed);
            if (beforeUsed <= 0 || !SaveLibrary.IsGood(packed))
            {
                Finish(false, $"FillEquipmentSlotsFromSelf produced invalid save (beforeUsed={beforeUsed}, good={SaveLibrary.IsGood(packed)})");
                yield break;
            }
            string packPath = Path.Combine(Paths.Data, "devsave-gear-full.pack");
            Directory.CreateDirectory(Paths.Data);
            File.WriteAllBytes(packPath, packed);
            Debug.Log($"ffx gear-exchange: built equipment-full devsave pack at {packPath} ({beforeUsed} -> {EquipSlots} slots)");

            if (!game.RequestSaveLoad(packed, false))
            {
                Finish(false, "RequestSaveLoad failed: " + game.LastError);
                yield break;
            }
            code = 0;
            until = Now() + 15.0;
            while (Now() < until && (code = game.TakeSaveLoad(text)) == 0) yield return null;
            if (code != 1)
            {
                Finish(false, $"TakeSaveLoad failed (code {code}): {FfxGame.SaveResponseText(text)}");
                yield break;
            }

            // Wait for field control after loading the equipment-full devsave.
            {
                double readySince = -1;
                while (true)
                {
                    if (TimedOut("reloaded devsave field")) yield break;
                    if (host.Error.Length != 0) { Finish(false, host.Error); yield break; }
                    if (IsFieldReady(host.View.Current))
                    {
                        if (readySince < 0) readySince = Now();
                        if (Now() - readySince > 0.6) break;
                    }
                    else readySince = -1;
                    yield return null;
                }
            }

            // 3. Request equipment-dropping battle and fight through results into live Gear exchange.
            if (!game.RequestBattle(_battle.field, _battle.group, _battle.formation))
            {
                Finish(false, $"RequestBattle({_battle.field},{_battle.group},{_battle.formation}) failed");
                yield break;
            }
            Debug.Log($"ffx gear-exchange: queued battle {_battle.field},{_battle.group},{_battle.formation}");

            var view = ui.Battle.End;
            double nextTap = 0;
            uint lastUpdate = 0;
            double lastProgress = Now();
            while (!view.ExchangeOpen)
            {
                if (TimedOut("battle to live gear exchange")) yield break;
                if (host.Error.Length != 0) { Finish(false, host.Error); yield break; }
                var s = host.View.Current;
                if (s != null)
                {
                    if (s.Update != lastUpdate) { lastUpdate = s.Update; lastProgress = Now(); }
                    else if (Now() - lastProgress > 10.0) { Finish(false, $"game stalled at update {s.Update}"); yield break; }
                    if ((s.World.Battle || s.Menus.BattleEnd.Open) && Now() >= nextTap)
                    {
                        // Stop tapping Confirm once exchange opens (state >= 0x1c).
                        if (!(s.Menus.BattleEnd.Open && s.Menus.BattleEnd.GearFull && s.Menus.BattleEnd.State >= 0x1c))
                        {
                            host.TapUpdates(ConfirmKey);
                            nextTap = Now() + 0.25;
                        }
                    }
                }
                yield return null;
            }

            // Let exchange transition animations settle completely. Lane B461: then wait for the view's own animators (up
            // to 8 s); a fixed second is not always enough, and the rules below are about the laid-out screen. While the
            // panel still grows, the spoils row's height animation leaves the held box a pixel shorter than its rows for
            // some frames (the box clips them): release 224's player fails the same rule when the check lands there.
            yield return new WaitForSecondsRealtime(1.0f);
            double still = Now() + 8.0;
            while (Now() < still && view.IsAnimatingForTest) yield return null;

            var panelProblems = new System.Collections.Generic.List<string>(); // for `problems`, which this method names later
            // Lane B461 review, B504: the panel's height frame by frame (the view logs its last frames). The results'
            // text fades in from the panel's first frame while the party rows may still join under it (the brief allows
            // that), so "whole on screen" counts from the last frame something still changed the panel's height; from
            // there, and from the frame the held column is whole on, the panel does not change.
            {
                int frames = view.LoggedFrames;
                int openWhole = -1, exchangeAt = -1, heldWhole = -1, lastMoving = -1;
                float openPanel = 0f, heldPanel = 0f, openWorst = 0f, heldWorst = 0f;
                float lastPanel = float.NaN, lastResults = float.NaN, lastHeld = float.NaN;
                var changes = new System.Text.StringBuilder();
                for (int i = 0; i < frames; i++)
                    if (view.LoggedFrame(i).phase > 0f) { exchangeAt = i; break; }
                if (exchangeAt < 0) exchangeAt = frames;
                for (int i = 0; i < exchangeAt; i++)
                    if (view.LoggedHeightMoving(i)) lastMoving = i;
                for (int i = 0; i < exchangeAt; i++)
                {
                    var fr = view.LoggedFrame(i);
                    if (openWhole < 0 && i >= lastMoving && fr.results >= 0.999f) { openWhole = i; openPanel = fr.panel; }
                    if (openWhole >= 0) openWorst = Mathf.Max(openWorst, Mathf.Abs(fr.panel - openPanel));
                    if (changes.Length < 7000 && (float.IsNaN(lastPanel) || Mathf.Abs(fr.panel - lastPanel) > 0.05f
                        || Mathf.Abs(fr.results - lastResults) > 0.02f || Mathf.Abs(fr.held - lastHeld) > 0.01f))
                    {
                        changes.Append($" [{i}: {fr.panel:0.0} px, results {fr.results:0.00}, held {fr.held:0.00}, phase {fr.phase:0}]");
                        lastPanel = fr.panel; lastResults = fr.results; lastHeld = fr.held;
                    }
                }
                for (int i = exchangeAt; i < frames; i++)
                {
                    var fr = view.LoggedFrame(i);
                    if (heldWhole < 0 && fr.held >= 0.999f) { heldWhole = i; heldPanel = fr.panel; }
                    if (heldWhole >= 0) heldWorst = Mathf.Max(heldWorst, Mathf.Abs(fr.panel - heldPanel));
                }
                if (openWhole < 0) panelProblems.Add("the results never came to be whole on screen after the panel's heights settled");
                else if (openWorst > 0.5f)
                    panelProblems.Add($"the panel changed {openWorst:0.0} px while the results were whole on screen, before the exchange ({openPanel:0.0} px)");
                if (exchangeAt >= frames) panelProblems.Add("the exchange never started in the logged frames");
                if (exchangeAt < frames && heldWhole < 0) panelProblems.Add("the held column never came to be whole on screen");
                else if (heldWhole >= 0 && heldWorst > 0.5f)
                    panelProblems.Add($"the panel changed {heldWorst:0.0} px after the held column was whole on screen ({heldPanel:0.0} px)");
                Debug.Log($"ffx gear-exchange: panel frames: {frames} logged; results whole on screen from frame {openWhole} ({openPanel:0.0} px),"
                    + $" worst change until the exchange (frame {exchangeAt}) {openWorst:0.0} px; held column whole from frame {heldWhole}"
                    + $" ({heldPanel:0.0} px), worst change after it {heldWorst:0.0} px. Frames where something moved"
                    + $" [frame: panel px, content's fade, held column's opacity, cross-fade phase]:{changes}");
            }

            // 4. Verify live Gear exchange invariants.
            var problems = new List<string>();
            int listedHeld = BattleData.Shared.View.GearCount;
            if (listedHeld < 100 || view.HeldRecordCount != listedHeld)
                problems.Add($"expected held native records to match GearCount ({listedHeld}, >=100), got {view.HeldRecordCount}");
            if (!view.SpoilsFit)
                problems.Add("SpoilsFit is false on live exchange");
            CheckHeldRowGeometry(ui, view, problems, "live-initial");
            if (!view.HeldDetailShown)
                problems.Add("HeldDetailShown is false on live exchange");
            if (!view.WonDetailShown)
                problems.Add("WonDetailShown is false on live exchange");
            int ownersShown = 0, valuesShown = 0, dotsShown = 0;
            for (int r = 0; r < view.HeldNames.Count; r++)
            {
                if (!string.IsNullOrEmpty(view.HeldOwnerText(r))) ownersShown++;
                if (!string.IsNullOrEmpty(view.HeldValueText(r))) valuesShown++;
                if (!string.IsNullOrEmpty(view.HeldDotsText(r))) dotsShown++;
            }
            if (ownersShown < view.HeldNames.Count)
                problems.Add($"only {ownersShown}/{view.HeldNames.Count} held rows showed owner/character");
            if (valuesShown == 0)
                problems.Add("no visible held row showed a sell value");
            if (dotsShown == 0)
                problems.Add("no visible held row showed slot dots");

            // Hover held row 2 and capture picture 1.
            int hoverIdx = Math.Min(2, Math.Max(0, view.HeldNames.Count - 1));
            view.HoverHeldRowForTest(hoverIdx);
            yield return new WaitForSecondsRealtime(0.25f);
            string hoveredHeldName = view.HeldNames[hoverIdx];
            if (!view.HeldDetailText.Contains(hoveredHeldName, StringComparison.Ordinal))
                problems.Add($"hovered held row {hoverIdx} ('{hoveredHeldName}') not in HeldDetailText ('{view.HeldDetailText}')");
            string look = LookTag(), aspect = AspectTag();
            yield return CaptureShot($"01-exchange-hover-{look}-{aspect}");

            // 5. Wheel scroll 14 notches down: must step +1 per notch and never bounce across 15 frames.
            int startTop = view.HeldViewTop;
            var heldCol = view.HeldColumnElement;
            // Lane B461: the panel and the held list's height at the top of the list (6b compares the middle and the bottom)
            var heldBox = ui.OverlayRoot.Q("spoils-held");
            float PanelH() => view.PanelElement.worldBound.height;
            float ListH() => heldCol.worldBound.height + (heldBox != null ? heldBox.worldBound.height : 0f);
            float topPanel = PanelH(), topListH = ListH();
            for (int step = 1; step <= 14; step++)
            {
                using (var wheel = WheelEvent.GetPooled(new Event { type = EventType.ScrollWheel, delta = new Vector2(0f, 3f) }))
                {
                    wheel.target = heldCol;
                    heldCol.SendEvent(wheel);
                }
                yield return null;
                if (view.HeldViewTop != startTop + step)
                    problems.Add($"wheel notch {step}: expected top {startTop + step}, got {view.HeldViewTop}");
            }
            int expectedScrolledTop = view.HeldViewTop;
            for (int f = 0; f < 15; f++)
            {
                yield return null;
                if (view.HeldViewTop != expectedScrolledTop)
                    problems.Add($"wheel scroll bounced on frame {f}: expected {expectedScrolledTop}, got {view.HeldViewTop}");
            }
            CheckHeldRowGeometry(ui, view, problems, "live-scrolled");
            view.HoverHeldRowForTest(Math.Min(3, Math.Max(0, view.HeldNames.Count - 1)));
            yield return new WaitForSecondsRealtime(0.25f);
            yield return CaptureShot($"02-exchange-scrolled-{look}-{aspect}");

            // Lane B461 review: the pointer on a held row never resizes the panel or its column (the lane's head, live:
            // 695 -> 715 -> 695 px, in a frame each)
            {
                float panelBefore = PanelH(), columnBefore = heldCol.worldBound.height, worst = 0f;
                for (int row = 0; row < view.HeldNames.Count; row++)
                {
                    view.HoverHeldRowForTest(row);
                    yield return null;
                    yield return null;
                    worst = Mathf.Max(worst, Mathf.Max(Mathf.Abs(PanelH() - panelBefore), Mathf.Abs(heldCol.worldBound.height - columnBefore)));
                }
                view.HoverHeldRowForTest(-1);
                yield return null;
                foreach (string problem in panelProblems) problems.Add(problem);
                if (worst > 0.5f) problems.Add($"the pointer on a held row resized the panel or its column by {worst:0.0} px (panel {panelBefore:0.0} px)");
                Debug.Log($"ffx gear-exchange: hover rule: {view.HeldNames.Count} rows hovered, panel {panelBefore:0.0} -> {PanelH():0.0} px,"
                    + $" worst {worst:0.0} px");
            }

            // 6. Keyboard cursor check: clear hover, tap Down twice, verify game cursor moved and detail tracks it.
            view.HoverHeldRowForTest(-1);
            var curSnap = host.View.Current;
            int cursorBefore = curSnap != null ? curSnap.Menus.BattleEnd.Top + curSnap.Menus.BattleEnd.Cursor : 0;
            host.TapUpdates(DownKey);
            yield return new WaitForSecondsRealtime(0.35f);
            host.TapUpdates(DownKey);
            yield return new WaitForSecondsRealtime(0.35f);
            curSnap = host.View.Current;
            int cursorAfter = curSnap != null ? curSnap.Menus.BattleEnd.Top + curSnap.Menus.BattleEnd.Cursor : 0;
            if (cursorAfter <= cursorBefore)
                problems.Add($"Down key did not advance live held cursor ({cursorBefore} -> {cursorAfter})");

            Debug.Log($"ffx gear-exchange: live check heldRecords={view.HeldRecordCount} visibleRows={view.HeldVisibleRows} "
                + $"row0='{view.HeldNames[0]}' dots='{view.HeldDotsText(0)}' val='{view.HeldValueText(0)}' owner='{view.HeldOwnerText(0)}' "
                + $"scroll={startTop}->{expectedScrolledTop} cursor={cursorBefore}->{cursorAfter} problems={problems.Count}");

            // 6b. Lane B461 (the owner, 2026-12-16: the page "can change size when scrolling"): the panel and the held list
            // keep one height from the top of the list to its bottom.
            float midPanel = PanelH(), midListH = ListH();
            void Wheel(float delta)
            {
                using var w = WheelEvent.GetPooled(new Event { type = EventType.ScrollWheel, delta = new Vector2(0f, delta) });
                w.target = heldCol;
                heldCol.SendEvent(w);
            }
            for (int step = 0; step < 240; step++) { Wheel(3f); yield return null; }
            yield return new WaitForSecondsRealtime(0.6f);
            int bottomTop = view.HeldViewTop;
            float bottomPanel = PanelH(), bottomListH = ListH();
            yield return CaptureShot($"04-exchange-bottom-{look}-{aspect}");
            float tallest = Mathf.Max(topListH, Mathf.Max(midListH, bottomListH));
            float shortest = Mathf.Min(topListH, Mathf.Min(midListH, bottomListH));
            if (tallest - shortest > 0.5f)
                problems.Add($"the held list changes height while it scrolls: {topListH:0.0} at the top, {midListH:0.0} at row {expectedScrolledTop}, {bottomListH:0.0} at row {bottomTop}");
            Debug.Log($"ffx gear-exchange: held height top={topListH:0.0} middle={midListH:0.0} (row {expectedScrolledTop}) bottom={bottomListH:0.0} (row {bottomTop}); "
                + $"panel {topPanel:0.0}/{midPanel:0.0}/{bottomPanel:0.0}; visible rows {view.HeldVisibleRows}, two-line {view.HeldRowsTwoLine}");

            // 7. Stage Soft Armguard (w088) + skinned weapon (w080) in the 3D tray while keeping real held gear from the save.
            var snapNow = host.View.Current;
            if (snapNow != null)
            {
                StageSoftArmguardExchange(game, ui, snapNow, view);
                double wait3d = Now() + 12.0;
                while (Now() < wait3d && view.ModelsStage.ReadyCount < 2)
                    yield return null;
                yield return new WaitForSecondsRealtime(0.6f);
                if (!view.SpoilsFit || !view.SpoilTilesClearText)
                    problems.Add($"w088 staged layout failed (fit={view.SpoilsFit}, clear={view.SpoilTilesClearText})");
                if (view.ModelsStage.ReadyCount < 1)
                    problems.Add($"w088 3D stage never drew (ready={view.ModelsStage.ReadyCount}, models={view.SpoilModelCount})");
                view.HoverHeldRowForTest(1);
                yield return new WaitForSecondsRealtime(0.25f);
                yield return CaptureShot($"03-exchange-w088-{look}-{aspect}");
                Debug.Log($"ffx gear-exchange: w088 tray ready={view.ModelsStage.ReadyCount} tiles={view.VisibleSpoilTiles} "
                    + $"fit={view.SpoilsFit} clear={view.SpoilTilesClearText} heldDetail='{view.HeldDetailText}' wonDetail='{view.WonDetailText}'");

                // 6c. Lane B461, staged like the game's own screens. A chest's gear exchange: the game's results carry no
                // party rows, gil or drops, and the native side still holds the last battle's steals: none of a battle's
                // results may show, and the title is the exchange's own. Then a battle's results with three thieves.
                var data = BattleData.Shared;
                var chestView = new BattleView { CharacterCount = BattleView.MaxCharacters, GearCount = data.View.GearCount, GearKana = data.View.GearKana };
                Array.Copy(data.View.Gear, chestView.Gear, Math.Min(data.View.Gear.Length, chestView.Gear.Length));
                chestView.Stolen[0] = new BattleView.StolenInfo { Actor = 2, Item = 0x8001, Count = 1 };
                chestView.StolenCount = 1;
                view.Staged = new BattleEnd { Open = true, State = 0x20, GearFull = true, GearList = data.View.GearCount, Ap = new byte[4 * BattleView.MaxCharacters] };
                view.StagedView = chestView;
                yield return new WaitForSecondsRealtime(1.5f);
                int chestRows = view.StolenRowsShown;
                string chestTitle = view.TitleText;
                if (chestRows != 0 || chestTitle != "Gear exchange")
                    problems.Add($"a chest's gear exchange shows a battle's results (stolen rows {chestRows}, title '{chestTitle}')");
                yield return CaptureShot($"04-exchange-chest-{look}-{aspect}");

                var fight = new BattleEnd { Open = true, State = 0x1c, GilWon = 500, GilLeft = 0, GilStep = 30, Ap = new byte[4 * BattleView.MaxCharacters] };
                foreach (var m in snapNow.Save.Members)
                {
                    if (!m.Joined || m.Index >= 7) continue;
                    fight.Rows.Add(new BattleEndRow { Character = m.Index, Kind = 2, InParty = fight.Rows.Count < 3 });
                }
                // One thief first (the commonest case, and one of the brief's two pictures), then three
                view.StagedGearRecords = null;
                var oneThiefView = new BattleView { CharacterCount = BattleView.MaxCharacters, StolenCount = 1 };
                oneThiefView.Stolen[0] = new BattleView.StolenInfo { Actor = 0, Item = 0x8001, Count = 1 };
                view.Staged = fight;
                view.StagedView = oneThiefView;
                yield return new WaitForSecondsRealtime(1.5f);
                int oneRows = view.StolenRowsShown;
                string oneTitle = view.TitleText;
                if (oneRows != 1) problems.Add($"one thief's steals list {oneRows} rows, not 1");
                yield return CaptureShot($"05-results-one-thief-{look}-{aspect}");
                var fightView = new BattleView { CharacterCount = BattleView.MaxCharacters, StolenCount = 3 };
                fightView.Stolen[0] = new BattleView.StolenInfo { Actor = 0, Item = 0x8001, Count = 1 };
                fightView.Stolen[1] = new BattleView.StolenInfo { Actor = 1, Item = 0x8002, Count = 2 };
                fightView.Stolen[2] = new BattleView.StolenInfo { Actor = 5, Gil = 120 };
                view.Staged = fight;
                view.StagedView = fightView;
                yield return new WaitForSecondsRealtime(1.5f);
                if (view.StolenRowsShown != 3) problems.Add($"three thieves' steals list {view.StolenRowsShown} rows, not 3");
                yield return CaptureShot($"06-results-three-thieves-{look}-{aspect}");

                // Lane B536 review (live Do 2): unstaged from here — prove the auto-skip both ways where the
                // game itself decides. The first battle's pieces are read at its exchange, then two more battles
                // run with auto battle and no results taps.
                view.Staged = null;
                view.StagedView = null;
                view.StagedGearRecords = null;
                view.StagedHeldGearRecords = null;
                // the game is still in the first exchange, unstaged: leave it as a player would. The Done
                // button's own route (SendTap, idle-gated) — a bare TapUpdates can be dropped while the view
                // is still unstaging, leaving the first results open forever.
                {
                    double leaveAt = Now();
                    while (Now() - leaveAt < 10.0)
                    {
                        var s0 = host.View.Current;
                        if (s0 == null || !s0.Menus.BattleEnd.Open) break;
                        host.TapUpdates(SelectKey);
                        yield return new WaitForSecondsRealtime(0.5f);
                    }
                    Debug.Log($"ffx gear-exchange: left the first exchange (open={host.View.Current?.Menus.BattleEnd.Open})");
                }
                yield return AutoSaleLeg(game, host, view, problems, remember: false);
                yield return AutoSaleLeg(game, host, view, problems, remember: true);

                // Lane B536: a battle's exchange (full gear, a steal in it) — the Stolen card hides like gil and
                // items; only Equipment held and Equipment won stand. B536 review: a real exchange — the badge
                // alone (state 0x20) with no held rows read never swaps the columns, so stage the live held list
                // and a won piece, and require the non-empty Stolen card hidden while its rows still read.
                // B536 review: after the auto-sale legs the results are closed, so the live held read and
                // data.View.GearCount are both 0 by contract (0 while closed/not full) — that left stage 08 with
                // the exchange badge but no held rows and no column swap (the badge+normal-layout page). Prefer
                // the held records the last leg captured at its exchange; fall back to the live read when the
                // legs did not run (or captured nothing).
                byte[]? capturedHeld = _heldAtExchangeCount > 0 ? _heldAtExchangeBytes : null;
                int stage08GearCount = capturedHeld != null ? _heldAtExchangeCount : data.View.GearCount;
                var fightFull = new BattleEnd { Open = true, State = 0x20, GearFull = true, GearList = stage08GearCount, Ap = new byte[4 * BattleView.MaxCharacters] };
                foreach (var row in fight.Rows) fightFull.Rows.Add(row);
                var fullView = new BattleView { CharacterCount = BattleView.MaxCharacters, StolenCount = 3, GearCount = stage08GearCount, GearKana = data.View.GearKana };
                Array.Copy(data.View.Gear, fullView.Gear, Math.Min(data.View.Gear.Length, fullView.Gear.Length));
                Array.Copy(fightView.Stolen, fullView.Stolen, fightView.Stolen.Length);
                var heldRecBuf = new byte[WonGearCard.RecordBytes * 200];
                int heldRecCount = game.BattleEndHeldGear(heldRecBuf);
                if (heldRecCount == 0 && capturedHeld != null)
                {
                    Array.Copy(capturedHeld, heldRecBuf, Math.Min(capturedHeld.Length, heldRecBuf.Length));
                    heldRecCount = _heldAtExchangeCount;
                }
                if (heldRecCount > 0)
                {
                    var trimmed = new byte[heldRecCount * WonGearCard.RecordBytes];
                    Array.Copy(heldRecBuf, trimmed, trimmed.Length);
                    view.StagedHeldGearRecords = trimmed;
                }
                else view.StagedHeldGearRecords = null;
                if (heldRecCount > 0)
                {
                    var r0 = WonGearCard.Read(heldRecBuf, 0);
                    var won = new byte[WonGearCard.RecordBytes];
                    WriteRec(won, 0, 0xb000, r0.Name, r0.Character, armor: r0.Armor, formula: r0.Formula, power: r0.Power,
                        crit: r0.Crit, slots: r0.Slots, sell: r0.Sell, (ushort)r0.Ability0, (ushort)r0.Ability1, (ushort)r0.Ability2, (ushort)r0.Ability3);
                    view.StagedGearRecords = won;
                    fightFull.GearSpoils.Add(new GearSpoil { Id = 0xb000, Used = true, NameId = r0.Name, Character = r0.Character });
                }
                view.Staged = fightFull;
                view.StagedView = fullView;
                yield return new WaitForSecondsRealtime(1.5f);
                var stolenEl = view.StolenElement;
                bool stolenHidden = stolenEl.resolvedStyle.display == DisplayStyle.None
                    && !ExchangeCards.ShownInExchange(stolenEl)
                    && ExchangeCards.ShownInExchange(view.HeldColumnElement)
                    && ExchangeCards.ShownInExchange(view.GearColumn);
                if (!stolenHidden)
                    problems.Add($"a battle's exchange still shows the Stolen card (display {stolenEl.resolvedStyle.display}, rect {stolenEl.worldBound})");
                if (view.TitleText != "Battle results")
                    problems.Add($"a battle's exchange loses its results title ('{view.TitleText}')");
                if (view.StolenRowsShown != 3)
                    problems.Add($"the Stolen card's rows do not read in the exchange ({view.StolenRowsShown}, not 3): the hide must come from its rule, not from an empty card");
                if (heldRecCount > 0)
                {
                    if (view.HeldNames.Count == 0 || view.HeldColumnElement.resolvedStyle.display == DisplayStyle.None)
                        problems.Add($"a battle's exchange shows no held list (names {view.HeldNames.Count}): the badge without the swap");
                    // B536 review: the gil card fades with its parent column (the cross-fade owns both), never on
                    // itself — read the column, or a settled exchange still reads the card's own untouched style
                    if (view.NormalColumnsElement.resolvedStyle.opacity >= 0.02f && view.NormalColumnsElement.resolvedStyle.display != DisplayStyle.None)
                        problems.Add($"the gil card stays up in the exchange (columns display {view.NormalColumnsElement.resolvedStyle.display}, opacity {view.NormalColumnsElement.resolvedStyle.opacity})");
                }
                if (!view.SpoilsFit)
                    problems.Add("the battle's exchange does not fit (SpoilsFit false)");
                Debug.Log($"ffx gear-exchange: a battle's exchange with steals: Stolen display={stolenEl.resolvedStyle.display} rows={view.StolenRowsShown} "
                    + $"rect={stolenEl.worldBound} heldNames={view.HeldNames.Count} held rect={view.HeldColumnElement.worldBound} won rect={view.GearColumn.worldBound} fit={view.SpoilsFit}");
                yield return CaptureShot($"08-exchange-with-steals-{look}-{aspect}");
                Debug.Log($"ffx gear-exchange: staged a chest's exchange after a steal: title='{chestTitle}' stolen rows={chestRows}; "
                    + $"one thief's results: title='{oneTitle}' stolen rows={oneRows}; "
                    + $"three thieves' results: title='{view.TitleText}' stolen rows={view.StolenRowsShown}; "
                    + $"the snapshot's battle flag with the results on screen: World.Battle={snapNow.World.Battle}");
                // Lane B461 review: a battle no party member took a turn in (an aeon's alone) has no rows. Its gil and
                // its drops are a battle's results all the same: the title and the steal are its own
                var aeonFight = new BattleEnd { Open = true, State = 0x1c, GilWon = 120, GilLeft = 0, GilStep = 30, Ap = new byte[4 * BattleView.MaxCharacters] };
                aeonFight.Items.Add(new ItemStack { Id = 0x2010, Count = 1 });
                view.Staged = aeonFight;
                view.StagedView = oneThiefView;
                yield return new WaitForSecondsRealtime(1.5f);
                int aeonRows = view.StolenRowsShown;
                string aeonTitle = view.TitleText;
                if (aeonRows != 1 || aeonTitle != "Battle results")
                    problems.Add($"a battle without party rows is not shown as a battle's results (stolen rows {aeonRows}, title '{aeonTitle}')");
                yield return CaptureShot($"07-results-no-party-rows-{look}-{aspect}");
                Debug.Log($"ffx gear-exchange: a battle without party rows, staged: title='{aeonTitle}' stolen rows={aeonRows}");
                view.Staged = null;
                view.StagedView = null;
                view.StagedGearRecords = null;
                view.StagedHeldGearRecords = null;
            }

            if (problems.Count > 0)
            {
                Finish(false, string.Join("; ", problems));
                yield break;
            }
            Finish(true, $"live exchange verified (heldRecords={view.HeldRecordCount}, visibleRows={view.HeldVisibleRows}, scroll={startTop}->{expectedScrolledTop}, cursor={cursorBefore}->{cursorAfter}, look={look}, aspect={aspect})");
        }

        /// <summary>
        /// Lane B536 review (live Do 2; only with <c>--gear-exchange-autosale --auto-battle-results=on</c>): one
        /// auto battle on the equipment-full save, no taps from the check once the results open. Unmarked won
        /// pieces must stop at the exchange and wait (the check then leaves by the game's Select); once every
        /// piece's fingerprint is remembered for sale, the skip must take the results through — the exchange
        /// never sits open, <see cref="EmptyResultsSkip.ExchangeSkipped"/> reads true, and the held gear is
        /// byte-identical before and after.
        /// </summary>
        private IEnumerator AutoSaleLeg(FfxGame game, GameHost host, BattleEndView view, List<string> problems, bool remember)
        {
            bool enabled = GameSettings.Flag("gear-exchange-autosale") && AutoBattleResultsSkip.Active;
            string tag = remember ? "remembered" : "unmarked";
            if (!enabled)
            {
                Debug.Log($"ffx gear-exchange: auto-sale {tag} leg skipped (needs --gear-exchange-autosale --auto-battle-results=on)");
                yield break;
            }
            var marks = EquipmentMarksStore.Current;
            // wait for field control after the previous battle
            {
                double readySince = -1;
                while (true)
                {
                    if (TimedOut($"auto-sale {tag} field")) yield break;
                    if (host.Error.Length != 0) { problems.Add(host.Error); yield break; }
                    if (IsFieldReady(host.View.Current))
                    {
                        if (readySince < 0) readySince = Now();
                        if (Now() - readySince > 0.6) break;
                    }
                    else readySince = -1;
                    yield return null;
                }
            }
            var heldBefore = new byte[WonGearCard.RecordBytes * 200];
            int heldBeforeCount = game.BattleEndHeldGear(heldBefore);
            Debug.Log($"ffx gear-exchange: auto-sale {tag}: heldBefore={heldBeforeCount}, fieldReady={IsFieldReady(host.View.Current)}, requesting battle");
            if (!game.RequestBattle(_battle.field, _battle.group, _battle.formation))
            {
                problems.Add($"auto-sale {tag}: RequestBattle failed");
                yield break;
            }
            int wonCountAtExchange = -1;
            var wonAtExchange = new byte[WonGearCard.RecordBytes * 6];
            // B536 review: the held list reads only while the exchange is up (BattleEndHeldGear's contract:
            // 0 while closed). Capture it at the exchange sighting, then compare field -> exchange -> after
            // (the after-read above, on the close pass, must come from this capture, not a fresh closed read).
            var heldAtExchangeBytes = new byte[WonGearCard.RecordBytes * 200];
            int heldAtExchangeCount = -1;
            uint lastUpdate = 0;
            double lastProgress = Now(), nextTap = 0;
            bool boosters = false, sawResults = false;
            double resultsAt = -1, legStart = Now(), nextProgressLog = Now() + 20.0;
            while (true)
            {
                if (TimedOut($"auto-sale {tag} battle")) yield break;
                if (host.Error.Length != 0) { problems.Add(host.Error); yield break; }
                var s = host.View.Current;
                if (s == null) { yield return null; continue; }
                if (Now() >= nextProgressLog)
                {
                    nextProgressLog = Now() + 20.0;
                    Debug.Log($"ffx gear-exchange: auto-sale {tag} progress: battle={s.World.Battle} resultsOpen={s.Menus.BattleEnd.Open} state=0x{s.Menus.BattleEnd.State:x} gearFull={s.Menus.BattleEnd.GearFull} update={s.Update}");
                }
                if (s.Update != lastUpdate) { lastUpdate = s.Update; lastProgress = Now(); }
                else if (Now() - lastProgress > 15.0) { problems.Add($"auto-sale {tag}: game stalled at update {s.Update}"); yield break; }
                var end = s.Menus.BattleEnd;
                bool battle = s.World.Battle;
                if (end.Open && resultsAt < 0) { resultsAt = Now(); sawResults = true; }
                if (battle && !end.Open && Now() >= nextTap && !boosters)
                {
                    if (!s.Boosters.Powerup) { host.Tap(PowerupKey); nextTap = Now() + 0.3; }
                    else if (!s.Boosters.AutoBattle) { host.Tap(AutoBattleKey); nextTap = Now() + 0.3; boosters = true; }
                    else boosters = true;
                }
                if (end.Open && end.GearFull && end.State >= 0x1c)
                {
                    if (wonCountAtExchange < 0)
                    {
                        heldAtExchangeCount = game.BattleEndHeldGear(heldAtExchangeBytes);
                        _heldAtExchangeCount = heldAtExchangeCount;
                        _heldAtExchangeBytes = heldAtExchangeBytes;
                        wonCountAtExchange = game.BattleEndGear(wonAtExchange);
                        for (int i = 0; i < wonCountAtExchange; i++)
                        {
                            var r = WonGearCard.Read(wonAtExchange, i);
                            if (remember) marks.Remember(GearIdentity.FingerprintOfWonGear(in r));
                        }
                        Debug.Log($"ffx gear-exchange: auto-sale {tag}: exchange reached, won={wonCountAtExchange}, skipped={BattleData.Shared.EmptySkip.ExchangeSkipped}, left='{BattleData.Shared.EmptySkip.LeftBehindText ?? ""}'");
                    }
                    if (!remember)
                    {
                        // the negative leg: nothing may take the results through on its own; wait, prove it waits (still open after the game's own waits), then leave as a player would
                        if (Now() - resultsAt < 4.0) { yield return null; continue; }
                        host.TapUpdates(SelectKey);
                        yield return new WaitForSecondsRealtime(0.5f);
                        if (host.View.Current?.Menus.BattleEnd.Open == true)
                        {
                            host.TapUpdates(SelectKey);
                            yield return new WaitForSecondsRealtime(0.5f);
                        }
                        if (BattleData.Shared.EmptySkip.ExchangeSkipped)
                            problems.Add("auto-sale unmarked: the exchange was skipped with nothing marked for sale");
                        break;
                    }
                    // the positive leg: the skip must leave on its own; if it sits open, the rule failed
                    if (Now() - resultsAt > 20.0)
                    {
                        problems.Add($"auto-sale remembered: the exchange sat open {Now() - resultsAt:0.0} s with every won piece remembered for sale");
                        host.TapUpdates(SelectKey);
                        break;
                    }
                }
                // B536 review: the closing wait (0x1a, gear full) opens the exchange on Confirm — the skip
                // itself decides there (AllWonForSale), and the unmarked leg must prove it waits there too,
                // not only once the exchange is up. Without auto battle's skip the 0x1a wait never ends.
                if (end.Open && end.GearFull && end.State == 0x1a && !remember && Now() - resultsAt > 4.0)
                {
                    Debug.Log($"ffx gear-exchange: auto-sale unmarked: still waiting at the closing wait after 4 s (state 0x{end.State:x}) — the skip correctly refused; leaving as a player would");
                    host.TapUpdates(ConfirmKey);
                    yield return new WaitForSecondsRealtime(0.5f);
                    // now the exchange itself is up (or the results closed): leave by Select / finish
                    if (host.View.Current?.Menus.BattleEnd.Open == true)
                    {
                        host.TapUpdates(SelectKey);
                        yield return new WaitForSecondsRealtime(0.5f);
                    }
                    break;
                }
                if (sawResults && !end.Open && !battle)
                {
                    if (remember)
                    {
                        if (!BattleData.Shared.EmptySkip.ExchangeSkipped)
                            problems.Add($"auto-sale remembered: results closed without the exchange skip (won={wonCountAtExchange})");
                        else Debug.Log($"ffx gear-exchange: auto-sale remembered: results taken through by the skip, left='{BattleData.Shared.EmptySkip.LeftBehindText ?? ""}' ({Now() - legStart:0.0} s)");
                        // B536 review: BattleEndHeldGear reads 0 once the results are closed (its contract), so
                        // the held compare is field read vs the capture taken at the exchange sighting above —
                        // the exchange left through the skip (ExchangeSkipped, nothing picked), so that capture
                        // is the held state when the exchange ended.
                        bool same = heldBeforeCount > 0 && heldAtExchangeCount == heldBeforeCount;
                        for (int i = 0; same && i < heldBeforeCount * WonGearCard.RecordBytes; i++)
                            if (heldAtExchangeBytes[i] != heldBefore[i]) same = false;
                        if (!same) problems.Add($"auto-sale remembered: held gear changed through the skipped exchange (field {heldBeforeCount}, at exchange {heldAtExchangeCount})");
                    }
                    break;
                }
                yield return null;
            }
        }

        private static bool IsFieldReady(Snapshot? s) =>
            s != null && s.Save.Valid && !s.World.Battle && !s.World.MapLoading && !s.World.MapChange
            && !s.World.SceneLoading && s.World.PlayerControl && StateView3D.Instance?.MapLevel == s.World.Level;

        /// <summary>
        /// Clones existing in-use equipment records in a packed save's <c>g_Equipment</c> array across every empty
        /// slot (clearing <c>worn_by = 0xff</c> on clones) and updates both FFX CRC words so the game loads it cleanly.
        /// </summary>
        private static int FillEquipmentSlotsFromSelf(byte[] packed)
        {
            var templates = new List<byte[]>();
            for (int i = 0; i < EquipSlots; i++)
            {
                int o = SaveEquipOffset + i * EquipStride;
                if (packed[o + 2] == 0) continue;
                var copy = new byte[EquipStride];
                Array.Copy(packed, o, copy, 0, EquipStride);
                copy[6] = 0xff; // unworn so clones can be exchanged freely
                templates.Add(copy);
            }
            if (templates.Count == 0) return 0;

            int t = 0;
            for (int i = 0; i < EquipSlots; i++)
            {
                int o = SaveEquipOffset + i * EquipStride;
                if (packed[o + 2] != 0) continue;
                Array.Copy(templates[t % templates.Count], 0, packed, o, EquipStride);
                t++;
            }

            // Recompute SaveDataCheckCrc: zero +0x64f4..+0x64f7, TkCRC over [0x40, 0x40 + 0x64b8), write +0x1a and +0x64f4.
            const int data = 0x40, length = 0x64b8, word = 0x64f4;
            packed[word] = packed[word + 1] = packed[word + 2] = packed[word + 3] = 0;
            ushort crc = SaveLibrary.Crc(packed, data, length);
            packed[0x1a] = (byte)(crc & 0xff);
            packed[0x1b] = (byte)(crc >> 8);
            packed[word] = (byte)(crc & 0xff);
            packed[word + 1] = (byte)(crc >> 8);
            packed[word + 2] = 0;
            packed[word + 3] = 0;
            return templates.Count;
        }

        private static void CheckHeldRowGeometry(Ui ui, BattleEndView view, List<string> problems, string tag)
        {
            var heldCol = view.HeldColumnElement;
            var heldList = ui.OverlayRoot.Q("spoils-held");
            var above = (Label)typeof(BattleEndView).GetField("_above", Any)!.GetValue(view)!;
            var below = (Label)typeof(BattleEndView).GetField("_below", Any)!.GetValue(view)!;
            var rows = heldList.Query(className: "ui-row").ToList();
            rows.RemoveAll(r => r.resolvedStyle.display == DisplayStyle.None);
            if (rows.Count == 0) { problems.Add($"{tag}: 0 visible held rows"); return; }
            // Lane B461: the list box clips its rows, and "↓ more" begins where the box ends. A row's rect can run past
            // that end for some frames while the panel grows (the box then takes what the spoils row's height animation
            // gives, a pixel less than its rows), so a row is judged by what is shown of it
            var box = (VisualElement)typeof(BattleEndView).GetField("_heldBox", Any)!.GetValue(view)!;
            for (int i = 0; i < rows.Count; i++)
            {
                Rect r = rows[i].worldBound;
                float end = Mathf.Min(r.yMax, box.worldBound.yMax);
                if (r.yMin < above.worldBound.yMax - 0.5f)
                    problems.Add($"{tag}: held row {i} ({r.yMin:0}) overlaps ↑ more ({above.worldBound.yMax:0})");
                if (end > below.worldBound.yMin + 0.5f)
                    problems.Add($"{tag}: held row {i} ({end:0}) overlaps ↓ more ({below.worldBound.yMin:0})");
                if (end > heldCol.worldBound.yMax + 0.5f)
                    problems.Add($"{tag}: held row {i} ({end:0}) clipped by held column ({heldCol.worldBound.yMax:0})");
            }
            if (below.worldBound.yMax > heldCol.worldBound.yMax + 0.5f)
                problems.Add($"{tag}: ↓ more ({below.worldBound.yMax:0}) leaves held column ({heldCol.worldBound.yMax:0})");
        }

        private static void StageSoftArmguardExchange(FfxGame game, Ui ui, Snapshot s, BattleEndView view)
        {
            var data = BattleData.Shared;
            var e = new BattleEnd
            {
                Open = true, State = 0x20, GearFull = true, GilWon = 2250, GilLeft = 0, GilStep = 30,
                Side = 0, Top = 24, Cursor = 0, CursorWon = 0, Picked = false,
                Ap = new byte[4 * BattleView.MaxCharacters],
            };
            foreach (var m in s.Save.Members)
            {
                if (!m.Joined || m.Index >= 7) continue;
                e.Rows.Add(new BattleEndRow { Character = m.Index, Kind = 2, InParty = e.Rows.Count < 3 });
            }

            // Copy real held gear from live BattleView so the left side shows real game equipment.
            var v = new BattleView { CharacterCount = BattleView.MaxCharacters, GearCount = data.View.GearCount, GearKana = data.View.GearKana };
            Array.Copy(data.View.Growth, v.Growth, v.Growth.Length);
            Array.Copy(data.View.Gear, v.Gear, Math.Min(data.View.Gear.Length, v.Gear.Length));
            var heldRecBuf = new byte[WonGearCard.RecordBytes * 200];
            int heldRecCount = game.BattleEndHeldGear(heldRecBuf);
            if (heldRecCount > 0)
            {
                var trimmed = new byte[heldRecCount * WonGearCard.RecordBytes];
                Array.Copy(heldRecBuf, trimmed, trimmed.Length);
                view.StagedHeldGearRecords = trimmed;
            }

            // Resolve real (NameId, Character) for Soft Armguard (w088 -> 0x4058) and skinned gear (w080 -> 0x4050).
            var text = ui.GameText;
            var w088 = FindGearForModel(game, text, 0x4000 | 88, preferName: "Soft Armguard", fallbackName: 0x5061, fallbackChr: 2);
            var w080 = FindGearForModel(game, text, 0x4000 | 80, preferName: null, fallbackName: 0x504d, fallbackChr: 3);
            e.GearSpoils.Add(new GearSpoil { Id = 0xb000, Used = true, NameId = w088.Name, Character = w088.Character });
            e.GearSpoils.Add(new GearSpoil { Id = 0xb001, Used = true, NameId = w080.Name, Character = w080.Character });

            var wonRecs = new byte[2 * WonGearCard.RecordBytes];
            WriteRec(wonRecs, 0, 0xb000, w088.Name, w088.Character, armor: true, formula: 0, power: 0, crit: 0, slots: 4, sell: 2718, 0x802a, 0x8003);
            WriteRec(wonRecs, 1, 0xb001, w080.Name, w080.Character, armor: true, formula: 0, power: 0, crit: 0, slots: 3, sell: 4250, 0x800b, 0x8010);
            view.StagedGearRecords = wonRecs;
            e.GearList = v.GearCount;
            view.Staged = e;
            view.StagedView = v;
        }

        internal static (ushort Name, byte Character) FindGearForModel(FfxGame game, UiText text, int targetModelId, string? preferName, ushort fallbackName, byte fallbackChr)
        {
            var probe = new GearSpoil { Used = true };
            (ushort Name, byte Character)? first = null;
            for (byte chr = 0; chr < 7; chr++)
            {
                probe.Character = chr;
                for (ushort name = 0x5000; name <= 0x5180; name++)
                {
                    probe.NameId = name;
                    if (game.WeaponModel(FfxGame.GearRecord(probe)) != targetModelId) continue;
                    first ??= (name, chr);
                    if (preferName != null && string.Equals(text.Gear(probe), preferName, StringComparison.OrdinalIgnoreCase))
                        return (name, chr);
                }
            }
            return first ?? (fallbackName, fallbackChr);
        }

        private static void WriteRec(byte[] buf, int idx, ushort id, ushort name, byte chr, bool armor,
            byte formula, byte power, byte crit, byte slots, uint sell, params ushort[] abilities)
        {
            int o = idx * WonGearCard.RecordBytes;
            buf[o] = (byte)id; buf[o + 1] = (byte)(id >> 8);
            buf[o + 2] = (byte)name; buf[o + 3] = (byte)(name >> 8);
            buf[o + 4] = chr; buf[o + 5] = armor ? (byte)1 : (byte)0;
            buf[o + 6] = formula; buf[o + 7] = power; buf[o + 8] = crit; buf[o + 9] = slots;
            for (int i = 0; i < 4; i++)
            {
                ushort a = i < abilities.Length ? abilities[i] : (ushort)0xff;
                buf[o + 10 + 2 * i] = (byte)a; buf[o + 11 + 2 * i] = (byte)(a >> 8);
            }
            buf[o + 20] = (byte)sell; buf[o + 21] = (byte)(sell >> 8);
            buf[o + 22] = (byte)(sell >> 16); buf[o + 23] = (byte)(sell >> 24);
        }

        private IEnumerator CaptureShot(string name)
        {
            if (string.IsNullOrEmpty(_shotDir)) yield break;
            Directory.CreateDirectory(_shotDir);
            string path = Path.Combine(_shotDir, name + ".png");
            ScreenCapture.CaptureScreenshot(path);
            double until = Now() + 3.0;
            while (Now() < until && (!File.Exists(path) || new FileInfo(path).Length == 0)) yield return null;
            yield return null;
            yield return null;
            Debug.Log($"ffx gear-exchange: shot {path} (exists={File.Exists(path)})");
        }

        private void Finish(bool ok, string detail)
        {
            if (_finished) return;
            _finished = true;
            BattleEndView.LogFrames = false; // lane B492: nothing reads the ring after this
            string line = $"ffx gear-exchange: {(ok ? "PASS" : "FAIL")} ({detail})";
            if (ok) Debug.Log(line); else Debug.LogError(line);
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
