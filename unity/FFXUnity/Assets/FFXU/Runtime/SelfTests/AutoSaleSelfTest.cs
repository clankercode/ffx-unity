// FFXU (lane B449, auto-sale-marks): live check.
// Usage: --selftest-auto-sale --devsave=79 --battle=17,0,1 --assume-focus [--auto-sale-shots=DIR]
//        [--auto-sale-remember=NAME:OWNER:ARMOR:SLOTS:A0:A1:A2:A3]
// The first run marks the piece a battle won for sale the way a player does. Its log ends with the
// --auto-sale-remember argument for the second run, which fights the same battle with that kind remembered and
// checks the results glyph and the mark the piece gets by itself.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.EquipmentMarks;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// Lane B449's live check on a developer save (default 79), in two runs, each with one battle. The first fights
    /// an equipment-dropping battle (default <c>17,0,1</c>), whose results row shows no glyph while nothing is
    /// remembered, and marks the piece that was won for sale on the Equip page the way a player does; it passes when
    /// that mark made the kind remembered and logs the kind as a <c>--auto-sale-remember</c> argument. The second run
    /// takes that argument (the remembered list as the first run's marks file left it), fights the same battle (the
    /// first battle's drop is the same in every run), and checks that the results list shows the sale glyph on the
    /// piece won from its first frame, that the piece is marked for sale by itself as it arrives, and that the Equip
    /// page shows it marked. Saves pictures with <c>--auto-sale-shots=DIR</c>.
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class AutoSaleSelfTest : MonoBehaviour
    {
        private const int TriangleScan = 0x2f, ConfirmScan = 0x1c, CancelScan = 0x2d, UpScan = 0xc8, DownScan = 0xd0;
        private const int Rec = AutoSaleWatch.RecordBytes, Slots = AutoSaleWatch.Slots;
        private const double StallSeconds = 6.0;

        private (int field, int group, int formation) _battle = (17, 0, 1);
        private string? _shotsDir;
        private double _started, _limit;
        private bool _done;
        private int _serial;
        private int _row;
        private readonly SelfTestProgress _stall = new("AutoSale");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-auto-sale"))
                new GameObject("Auto-sale check").AddComponent<AutoSaleSelfTest>();
        }

        private void Awake()
        {
            _started = Time.realtimeSinceStartupAsDouble;
            _limit = GameSettings.Int("selftest-timeout", 420);
            string[] parts = (GameSettings.Arg("battle") ?? "17,0,1").Split(',');
            if (parts.Length == 3 && int.TryParse(parts[0], out int f) && int.TryParse(parts[1], out int g)
                && int.TryParse(parts[2], out int n))
                _battle = (f, g, n);
            string? shots = GameSettings.Arg("auto-sale-shots");
            if (!string.IsNullOrEmpty(shots))
                _shotsDir = Path.IsPathRooted(shots) ? shots : Path.Combine(Paths.Data, shots);
        }

        private void Start() => StartCoroutine(Run());

        private static double Now => Time.realtimeSinceStartupAsDouble;

        private static bool FieldReady(Snapshot s) =>
            s.Save.Valid && s.World.PlayerControl && !s.World.Battle && !s.Menus.BattleEnd.Open
            && !s.World.MapLoading && !s.World.MapChange && !s.World.Fading;

        private static string Describe(GearFingerprint f) =>
            $"name 0x{f.NameId:x4} owner {f.OwnerChr} armor {(f.IsArmor ? 1 : 0)} slots {f.Slots} "
            + $"abilities 0x{f.Ability0:x4} 0x{f.Ability1:x4} 0x{f.Ability2:x4} 0x{f.Ability3:x4}";

        /// <summary>The kind as the second run's <c>--auto-sale-remember</c> argument.</summary>
        private static string RememberArg(in GearFingerprint f) =>
            $"0x{f.NameId:x4}:{f.OwnerChr}:{(f.IsArmor ? 1 : 0)}:{f.Slots}"
            + $":0x{f.Ability0:x4}:0x{f.Ability1:x4}:0x{f.Ability2:x4}:0x{f.Ability3:x4}";

        private static GearFingerprint? ParseRemember(string? text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string[] p = text.Split(':');
            if (p.Length != 8) return null;
            var n = new int[8];
            for (int i = 0; i < 8; i++)
            {
                string t = p[i];
                NumberStyles style = NumberStyles.Integer;
                if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                {
                    t = t.Substring(2);
                    style = NumberStyles.HexNumber;
                }
                if (t.Length == 0 || !int.TryParse(t, style, CultureInfo.InvariantCulture, out n[i])) return null;
            }
            return new GearFingerprint((ushort)n[0], (byte)n[1], n[2] != 0, (byte)n[3],
                (ushort)n[4], (ushort)n[5], (ushort)n[6], (ushort)n[7]);
        }

        private static string Mark(EquipmentMarksStore store, int slot, in GearFingerprint fp) =>
            EquipmentMarkText.Glyph(store.GetMark(new GearIdentity((ushort)slot, fp)));

        /// <summary>
        /// Waits for <paramref name="predicate"/>; ends the check when it keeps failing for <paramref name="seconds"/>,
        /// or only gives up (the log says so) when <paramref name="fatal"/> is false.
        /// </summary>
        private IEnumerator WaitUntil(Func<bool> predicate, string step, double seconds = StallSeconds, bool fatal = true)
        {
            int serial = ++_serial;
            while (!predicate())
            {
                if (_stall.Check(Now, step, serial, seconds, step))
                {
                    if (fatal) Finish(false, _stall.Message);
                    else Debug.Log($"ffx selftest auto-sale: gave up waiting for {step}");
                    yield break;
                }
                yield return null;
            }
        }

        private IEnumerator WaitSeconds(double seconds)
        {
            double until = Now + seconds;
            while (Now < until) yield return null;
        }

        private bool TimedOut(string step)
        {
            if (Now - _started <= _limit) return false;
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
            var store = EquipmentMarksStore.Current;

            // 1. Field control on the developer save, then a clean marks file and the equipment table as it stands.
            double readySince = -1;
            while (true)
            {
                if (TimedOut("developer save field")) yield break;
                if (host.Error.Length != 0) { Finish(false, host.Error); yield break; }
                if (host.View.Current is { } s0 && FieldReady(s0) && game.LoadAvailability == 1)
                {
                    if (readySince < 0) readySince = Now;
                    if (Now - readySince > 0.6) break;
                }
                else readySince = -1;
                yield return null;
            }
            store.ClearAll();
            GearFingerprint? seed = ParseRemember(GameSettings.Arg("auto-sale-remember"));
            if (GameSettings.Arg("auto-sale-remember") != null && seed == null)
            {
                Finish(false, $"--auto-sale-remember must be NAME:OWNER:ARMOR:SLOTS:A0:A1:A2:A3, "
                    + $"not '{GameSettings.Arg("auto-sale-remember")}'");
                yield break;
            }
            if (seed != null) store.Remember(seed.Value);
            game.SetEquipmentWatch(true);
            yield return WaitUntil(() => game.EquipmentTableStamp() != 0, "equipment table kept");
            if (_done) yield break;
            // Lane B449 review: what the watch costs a frame while nothing changes (the one native call it makes), for
            // the log.
            {
                const int calls = 2000;
                ulong kept = 0;
                long began = System.Diagnostics.Stopwatch.GetTimestamp();
                for (int i = 0; i < calls; i++) kept |= game.EquipmentTableStamp();
                double ns = (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1e9 / System.Diagnostics.Stopwatch.Frequency / calls;
                Debug.Log($"ffx selftest auto-sale: EquipmentTableStamp {ns:F0} ns a call over {calls} calls"
                    + $"{(kept == 0 ? " (nothing kept)" : "")}; watch {(AutoSaleMarks.Armed ? "armed" : "not armed")}");
            }
            byte[]? before = ReadTable(game);
            if (before == null) { Finish(false, "no equipment table"); yield break; }
            Debug.Log($"ffx selftest auto-sale: field ready map={host.View.Current!.World.Map} "
                + $"inUse={CountInUse(before)} remembered={store.RememberedCount}"
                + $"{(seed == null ? "" : $" (from --auto-sale-remember: {Describe(seed.Value)})")} "
                + $"setting={(UserSettings.Current.AutoMarkGear ? "on" : "off")}");

            // 2. Battle 1: the piece that is won.
            if (!game.RequestBattle(_battle.field, _battle.group, _battle.formation))
            {
                Finish(false, $"RequestBattle({_battle.field},{_battle.group},{_battle.formation}) failed");
                yield break;
            }
            bool second = seed != null;
            var won1 = new List<(int slot, GearFingerprint fp)>();
            yield return Fight(host, ui, game, before, won1, second ? "03-results-glyph" : "01-results-first-win",
                expectGlyph: second);
            if (_done) yield break;
            if (won1.Count == 0) { Finish(false, "battle 1 won no equipment"); yield break; }
            int first = won1[0].slot;
            GearFingerprint remembered = won1[0].fp;
            Debug.Log($"ffx selftest auto-sale: battle 1 won {won1.Count} piece(s); slot {first} is {Describe(remembered)}; "
                + $"its mark now '{Mark(store, first, remembered)}', remembered={store.IsRemembered(remembered)}");

            // 3a. Second run: the piece is like the remembered kind, so it is marked as it arrives.
            if (second)
            {
                if (!remembered.Equals(seed!.Value))
                {
                    Finish(false, $"the battle dropped {Describe(remembered)}, not the remembered {Describe(seed.Value)}: "
                        + "the first battle's drop is not the same in every run");
                    yield break;
                }
                yield return WonPiece(host, ui, won1, -1, remembered, "04-equip-auto-marked");
                yield break;
            }

            // 3b. First run: the player marks it for sale on the Equip page (the page's own mark toggle).
            yield return OpenEquipmentPage(host, ui);
            if (_done) yield break;
            yield return FindRow(ui, first, remembered.OwnerChr);
            if (_done) yield break;
            if (_row < 0) { Finish(false, $"slot {first} is on no member's Equip list"); yield break; }
            ui.Field.Equipment.CycleMarkAt(_row);
            yield return WaitUntil(() => store.GetMark(new GearIdentity((ushort)first, remembered)) == EquipmentMark.ForSale,
                "the Equip page's mark");
            if (_done) yield break;
            yield return ScrollIntoView(host, ui, _row);
            if (_done) yield break;
            LogEquipRows(ui);
            yield return Capture("02-equip-first-marked");
            if (_done) yield break;
            yield return CloseMenusToField(host, ui);
            if (_done) yield break;
            Finish(true, $"slot {first} marked for sale by the player on the Equip page and its kind remembered "
                + $"({Describe(remembered)}); run again with --auto-sale-remember={RememberArg(remembered)}");
        }

        private static int LikeSlot(List<(int slot, GearFingerprint fp)> won, int notSlot, in GearFingerprint kind)
        {
            foreach (var (slot, fp) in won)
                if (slot != notSlot && fp.Equals(kind)) return slot;
            return -1;
        }

        private static string DescribeWon(List<(int slot, GearFingerprint fp)> won)
        {
            string all = "";
            foreach (var (slot, fp) in won) all += $" [slot {slot}: {Describe(fp)}]";
            return all;
        }

        /// <summary>
        /// The piece in <paramref name="won"/> that is the kind <paramref name="remembered"/> must be marked for sale
        /// by the watch (not by anybody); then the Equip page shows it marked. Ends the check.
        /// </summary>
        private IEnumerator WonPiece(GameHost host, Ui ui, List<(int slot, GearFingerprint fp)> won,
            int notSlot, GearFingerprint remembered, string picture)
        {
            var store = EquipmentMarksStore.Current;
            int like = LikeSlot(won, notSlot, remembered);
            if (like < 0)
            {
                Finish(false, $"the battle won no piece like the remembered one (wanted {Describe(remembered)}); "
                    + $"won:{DescribeWon(won)}");
                yield break;
            }
            yield return WaitUntil(() => store.GetMark(new GearIdentity((ushort)like, remembered)) == EquipmentMark.ForSale,
                $"the watch marking slot {like}");
            if (_done) yield break;
            string by = "by nobody's change record";
            for (int c = 0; c < store.ChangeCount; c++)
            {
                var change = store.GetChange(c);
                if (change.Slot == like) by = $"by {EquipmentMarkText.ReasonName(change.Reason)}";
            }
            Debug.Log($"ffx selftest auto-sale: the piece like the remembered kind is in slot {like} "
                + $"({Describe(remembered)}); its mark '{Mark(store, like, remembered)}' {by}");

            // The Equip page with it marked.
            yield return OpenEquipmentPage(host, ui);
            if (_done) yield break;
            yield return FindRow(ui, like, remembered.OwnerChr);
            if (_done) yield break;
            if (_row < 0) { Finish(false, $"slot {like} is on no member's Equip list"); yield break; }
            yield return ScrollIntoView(host, ui, _row);
            if (_done) yield break;
            LogEquipRows(ui);
            yield return Capture(picture);
            if (_done) yield break;
            yield return CloseMenusToField(host, ui);
            if (_done) yield break;
            string all = "";
            for (int c = 0; c < store.ChangeCount; c++)
                all += $" {store.GetChange(c).Slot}:{EquipmentMarkText.ReasonName(store.GetChange(c).Reason)}";
            Finish(true, $"slot {like} marked {by} as it arrived; {Describe(remembered)}; marks set in this run:{all}");
        }

        /// <summary>
        /// Fights the queued battle with Confirm taps. While the results list is up it logs each gear-won row's mark on
        /// the first frame the rows are there and saves a picture; with <paramref name="expectGlyph"/> it fails unless
        /// a row shows the sale glyph. Back on the field it lists the pieces that arrived (into <paramref name="won"/>).
        /// </summary>
        private IEnumerator Fight(GameHost host, Ui ui, FfxGame game, byte[] before,
            List<(int slot, GearFingerprint fp)> won, string picture, bool expectGlyph)
        {
            var view = ui.Battle.End;
            double nextTap = 0;
            bool shot = false, glyph = false, sawRows = false, fought = false;
            while (true)
            {
                if (TimedOut("battle")) yield break;
                if (host.Error.Length != 0) { Finish(false, host.Error); yield break; }
                if (host.View.Current is not { } s) { yield return null; continue; }
                if (s.World.Battle) fought = true;
                bool results = s.Menus.BattleEnd.Open;
                if (results && view.WonGearRowCount > 0 && !shot)
                {
                    if (!sawRows)
                    {
                        // The first frame the rows are there.
                        sawRows = true;
                        for (int row = 0; row < view.WonGearRowCount; row++)
                        {
                            EquipmentMark mark = view.WonGearMarkAt(row);
                            if (mark == EquipmentMark.ForSale) glyph = true;
                            Debug.Log($"ffx selftest auto-sale: results row {row} '{view.WonGearRowName(row)}' "
                                + $"id 0x{view.WonGearRowId(row):x4} mark '{EquipmentMarkText.Glyph(mark)}'");
                        }
                    }
                    yield return WaitSeconds(1.5);
                    if (_done) yield break;
                    yield return Capture(picture);
                    if (_done) yield break;
                    shot = true;
                    if (expectGlyph && !glyph) { Finish(false, "no results row shows the sale glyph"); yield break; }
                    nextTap = Now + 0.4;
                }
                else if ((s.World.Battle || results) && Now >= nextTap)
                {
                    SelfTestInput.TapIfIdle(host, ConfirmScan);
                    nextTap = Now + 0.25;
                }
                if (fought && !s.World.Battle && !results)
                {
                    yield return WaitSeconds(0.6);
                    if (_done) yield break;
                    if (host.View.Current is { } back && FieldReady(back)) break;
                }
                yield return null;
            }
            yield return WaitSeconds(0.5);
            byte[]? after = ReadTable(game);
            if (after == null) { Finish(false, "no equipment table after the battle"); yield break; }
            foreach (int slot in Arrived(before, after)) won.Add((slot, Fingerprint(after, slot)));
        }

        private static byte[]? ReadTable(FfxGame game)
        {
            var table = new byte[FfxGame.EquipmentTableBytes];
            return game.EquipmentTable(table) != 0 ? table : null;
        }

        private static GearFingerprint Fingerprint(byte[] table, int slot) =>
            GearFingerprint.FromTableRecord(new ReadOnlySpan<byte>(table, slot * Rec, Rec));

        private static int CountInUse(byte[] table)
        {
            int n = 0;
            for (int i = 0; i < Slots; i++) if (table[i * Rec + 2] != 0) n++;
            return n;
        }

        /// <summary>The owned slots that hold a piece now where there was none, or another kind of piece, before.</summary>
        private static List<int> Arrived(byte[] before, byte[] after)
        {
            var list = new List<int>();
            for (int i = 0; i < Slots; i++)
            {
                int o = i * Rec;
                if (after[o + 2] == 0 || (after[o + 3] & 2) != 0) continue;
                bool wasInUse = before[o + 2] != 0;
                bool sameKind = wasInUse && after[o] == before[o] && after[o + 1] == before[o + 1]
                    && after[o + 4] == before[o + 4] && after[o + 5] == before[o + 5];
                if (!sameKind) list.Add(i);
            }
            return list;
        }

        private IEnumerator OpenEquipmentPage(GameHost host, Ui ui)
        {
            host.TapUpdates(TriangleScan);
            yield return WaitUntil(
                () => host.View.Current is { } cs && (cs.Menus.MainMask & 2u) != 0 && cs.Menus.MainOptionList.Count > 0,
                "Triangle main menu open", 10.0);
            if (_done) yield break;
            yield return WaitSeconds(0.35);
            int equipIdx = -1;
            var opts = host.View.Current!.Menus.MainOptionList;
            for (int i = 0; i < opts.Count; i++)
            {
                var o = opts[i];
                if (!o.Enabled) continue;
                string label = o.Name.Length > 0 ? ui.GameText.Raw(o.Name) : ui.GameText.Kernel(o.Id);
                if (label.IndexOf("Equip", StringComparison.OrdinalIgnoreCase) >= 0) { equipIdx = i; break; }
                if (o.Id == 2 && equipIdx < 0) equipIdx = i;
            }
            if (equipIdx < 0) { Finish(false, "Equip option not found in the Triangle menu"); yield break; }
            while (host.View.Current is { } ws && ws.Menus.MainCursor != equipIdx)
            {
                host.TapUpdates(ws.Menus.MainCursor < equipIdx ? DownScan : UpScan);
                uint start = ws.Update;
                yield return WaitUntil(() => unchecked((host.View.Current?.Update ?? start) - start) >= 6, "menu cursor step");
                if (_done) yield break;
            }
            host.TapUpdates(ConfirmScan);
            double until = Now + 8.0;
            while (!ui.Field.Equipment.Open && Now < until)
            {
                yield return WaitSeconds(0.2);
                if (_done) yield break;
                if (!ui.Field.Equipment.Open) SelfTestInput.TapIfIdle(host, ConfirmScan);
            }
            yield return WaitUntil(() => ui.Field.Equipment.Open && ui.Field.Equipment.State.InputReady, "Equipment page open", 8.0);
            if (_done) yield break;
            yield return WaitSeconds(0.2);
        }

        /// <summary>
        /// Finds slot <paramref name="slot"/> on the Equip page: the member who owns the piece first (a list shows one
        /// member's gear), then the others. Leaves that member's weapon list open with the piece's row in <c>_row</c>
        /// (-1 when no list has it; the log says what each list showed).
        /// </summary>
        private IEnumerator FindRow(Ui ui, int slot, byte owner)
        {
            _row = -1;
            var page = ui.Field.Equipment;
            yield return WaitUntil(() => page.State.PlayerCount > 0, "the Equip page's members");
            if (_done) yield break;
            int count = page.State.PlayerCount;
            int first = Array.IndexOf(page.State.Players, owner);
            if (first < 0 || first >= count) first = page.State.PlayerPos;
            string members = "";
            for (int p = 0; p < count; p++) members += $" {p}:{page.State.Players[p]}";
            Debug.Log($"ffx selftest auto-sale: Equip page members (position:character) [{members} ]; "
                + $"slot {slot}'s owner is {owner}");
            for (int n = 0; n < count && _row < 0; n++)
            {
                int pos = (first + n) % count;
                yield return ShowMember(ui, pos);
                if (_done) yield break;
                if (page.State.PlayerPos != pos || !page.State.ListOpen) continue;
                yield return WaitSeconds(0.15);
                var entries = page.State.Entries;
                string ids = "";
                for (int row = 0; row < entries.Count; row++)
                {
                    if (!entries[row].Valid || entries[row].IsUnequip) continue;
                    int id = GearIdentity.NormalizeSlot(entries[row].SlotId);
                    ids += $" {id}";
                    if (id == slot) _row = row;
                }
                Debug.Log($"ffx selftest auto-sale: member {pos}'s weapon list (slots):[{ids} ]; "
                    + $"slot {slot} is row {_row}");
            }
        }

        /// <summary>Leaves the page on member position <paramref name="pos"/> with that member's weapon list open.</summary>
        private IEnumerator ShowMember(Ui ui, int pos)
        {
            var page = ui.Field.Equipment;
            if (page.State.ListOpen)
            {
                page.OnBackClick();
                yield return WaitUntil(() => !page.State.ListOpen && page.State.InputReady, "the weapon list closing",
                    4.0, fatal: false);
            }
            if (page.State.PlayerPos != pos)
            {
                page.OnMemberClick(pos);
                yield return WaitUntil(
                    () => page.State.PlayerPos == pos && !page.Driver.Busy && page.State.InputReady,
                    $"the Equip page on member {pos}", 8.0, fatal: false);
            }
            yield return WaitSeconds(0.25);
            page.OnSlotClick(0);
            yield return WaitUntil(() => page.State.ListOpen && page.State.AltMode == 0 && page.State.InputReady,
                "weapon list open", 5.0, fatal: false);
            yield return WaitSeconds(0.15);
        }

        /// <summary>Walks the list's cursor down until row <paramref name="row"/> is in the window.</summary>
        private IEnumerator ScrollIntoView(GameHost host, Ui ui, int row)
        {
            var page = ui.Field.Equipment;
            int taps = 0;
            while (taps < page.State.Entries.Count + 4)
            {
                var st = page.State;
                if (row >= st.ListFirst && row < st.ListFirst + st.ListVisible) break;
                yield return null;
                if (_done) yield break;
                if (!SelfTestInput.TapIfIdle(host, DownScan, 2)) continue;
                taps++;
                yield return WaitSeconds(0.08);
                if (_done) yield break;
            }
            yield return WaitSeconds(0.35);
        }

        /// <summary>Logs the Equip page's visible rows with their slots and marks.</summary>
        private static void LogEquipRows(Ui ui)
        {
            var page = ui.Field.Equipment;
            var store = EquipmentMarksStore.Current;
            var entries = page.State.Entries;
            int first = page.State.ListFirst, visible = page.State.ListVisible;
            for (int row = first; row < first + visible && row < entries.Count; row++)
            {
                if (!entries[row].Valid || entries[row].IsUnequip) continue;
                var id = GearIdentity.FromEquipment(entries[row]);
                int slot = GearIdentity.NormalizeSlot(entries[row].SlotId);
                string mark = EquipmentMarkText.Glyph(store.GetMark(in id));
                Debug.Log($"ffx selftest auto-sale: equip row {row} slot {slot} mark '{mark}'");
            }
        }

        private IEnumerator CloseMenusToField(GameHost host, Ui ui)
        {
            double deadline = Now + 12.0, nextTap = 0;
            while (host.View.Current is { } s && (s.Menus.MainMask != 0 || ui.Field.Equipment.Open))
            {
                if (Now > deadline)
                {
                    Finish(false, $"menus did not close to the field (mask=0x{s.Menus.MainMask:x})");
                    yield break;
                }
                if (Now >= nextTap && SelfTestInput.TapIfIdle(host, CancelScan, 2)) nextTap = Now + 0.35;
                yield return null;
            }
            yield return WaitSeconds(0.3);
        }

        private IEnumerator Capture(string name)
        {
            if (string.IsNullOrEmpty(_shotsDir)) yield break;
            string path = Path.Combine(_shotsDir!, name + ".png");
            yield return new WaitForEndOfFrame();
            Texture2D? tex = null, rgb = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                tex = ScreenCapture.CaptureScreenshotAsTexture();
                rgb = new Texture2D(tex.width, tex.height, TextureFormat.RGB24, false);
                rgb.SetPixels32(tex.GetPixels32());
                rgb.Apply();
                File.WriteAllBytes(path, rgb.EncodeToPNG());
                Debug.Log($"ffx selftest auto-sale: picture {path}");
            }
            finally
            {
                if (tex != null) Destroy(tex);
                if (rgb != null) Destroy(rgb);
            }
        }

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest auto-sale: {(pass ? "PASS" : "FAIL")} ({why})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
