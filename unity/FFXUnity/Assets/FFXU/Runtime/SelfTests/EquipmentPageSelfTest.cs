#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.FieldMenu;
using Unity.Profiling;
using UnityEngine;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// End-to-end Triangle › Equipment page self-check (lane B153):
    /// <c>--selftest-equipment-page --devsave=N [--party=HEX] [--equipment-shots=DIR] [--equipment-cost=S]</c>.
    /// <para>
    /// Opens Triangle › Equipment, checks panel bounds and both looks (Remastered & Classic), cycles every member via
    /// L1/R1 and member-strip click, inspects weapons (4-ability, empty slots, celestial if present) and armour
    /// (including unequip row), checks hover-only compare preview, equips via mouse click and keyboard confirm
    /// (answering HP/MP drop dialogs if prompted), closes via Back, verifies <c>Snapshot.Save.Members[chr]</c> matches
    /// what was drawn, and optionally measures shut vs open work. Enforces a 5 s stall guard on every step.
    /// </para>
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class EquipmentPageSelfTest : MonoBehaviour
    {
        private const int TriangleScan = 0x2f;
        private const int ConfirmScan = 0x1c;
        private const int CancelScan = 0x2d;
        private const int UpScan = 0xc8;
        private const int DownScan = 0xd0;
        private const int R1Scan = 0x20;
        private const double StallSeconds = 5.0;

        private string? _shotsDir;
        private string? _partyHex;
        private double _costSeconds;
        private bool _done;
        private int _waitSerial;
        private readonly SelfTestProgress _stall = new("EquipmentPage");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-equipment-page") || GameSettings.Arg("selftest-equipment-page") != null)
                new GameObject("EquipmentPage self-check").AddComponent<EquipmentPageSelfTest>();
        }

        private void Awake()
        {
            _shotsDir = ResolvePath(GameSettings.Arg("equipment-shots"));
            _partyHex = GameSettings.Arg("party");
            _costSeconds = Math.Min(30, Math.Max(0, GameSettings.Int("equipment-cost", 0)));
        }

        private static string? ResolvePath(string? raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            return Path.IsPathRooted(raw) ? raw : Path.Combine(Paths.Data, raw);
        }

        private IEnumerator Start()
        {
            // 1. Wait for field control (boot deadline 90 s).
            double bootDeadline = Time.realtimeSinceStartupAsDouble + 90.0;
            GameHost? host = null;
            Ui? ui = null;
            while (true)
            {
                host = GameHost.Instance;
                ui = Ui.Instance;
                if (host != null && host.Started && host.Game != null && ui != null
                    && host.View.Current is { } s && s.Save.Valid && s.World.PlayerControl
                    && !s.World.Battle && !s.World.MapLoading && !s.World.Fading
                    && s.Menus.MainMask == 0 && !s.Menus.EscMenu)
                {
                    break;
                }
                if (Time.realtimeSinceStartupAsDouble > bootDeadline)
                {
                    Finish(false, "timed out waiting for field control");
                    yield break;
                }
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, "equipment boot", 0, SelfTestProgress.BootStallSeconds, "field control"))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
            yield return WaitSeconds(0.5);

            if (!string.IsNullOrEmpty(_partyHex))
            {
                if (!TryParseHex8(_partyHex!, out byte[] bytes))
                {
                    Finish(false, $"invalid --party='{_partyHex}'");
                    yield break;
                }
                if (!host!.Game!.SetBattleParty(bytes))
                {
                    Finish(false, "--party write refused");
                    yield break;
                }
                yield return WaitUpdates(host, 6);
            }

            var initialSnap = host!.View.Current!;
            Debug.Log($"ffx selftest equipment: field ready map={initialSnap.World.Map} level={initialSnap.World.Level} "
                + $"screen={Screen.width}x{Screen.height}");

            if (_costSeconds > 0)
            {
                yield return MeasureCost("shut", ui!, _costSeconds);
                if (_done) yield break;
            }

            // 2. Open Triangle main menu.
            host.TapUpdates(TriangleScan);
            yield return WaitUntil(
                () => host.View.Current is { } cs && (cs.Menus.MainMask & 2u) != 0 && cs.Menus.MainOptionList.Count > 0,
                "Triangle main menu open");
            if (_done) yield break;
            yield return WaitSeconds(0.45);

            // 3. Locate Equipment option and open it (confirm option, then confirm character select).
            var menuSnap = host.View.Current!;
            int equipIdx = FindEquipOption(menuSnap, ui!);
            if (equipIdx < 0)
            {
                Finish(false, "Equipment option not found in Triangle main menu");
                yield break;
            }
            yield return WalkMainCursor(host, equipIdx);
            if (_done) yield break;

            host.TapUpdates(ConfirmScan);
            double openDeadline = Time.realtimeSinceStartupAsDouble + 8.0;
            while (!ui!.Field.Equipment.Open && Time.realtimeSinceStartupAsDouble < openDeadline)
            {
                yield return WaitUpdates(host, 10);
                if (!ui.Field.Equipment.Open)
                    host.TapUpdates(ConfirmScan);
            }
            yield return WaitUntil(() => ui.Field.Equipment.Open && ui.Field.Equipment.State.InputReady,
                "Equipment page open");
            if (_done) yield break;
            yield return WaitSeconds(0.25);

            var page = ui.Field.Equipment;
            CheckBounds(page);
            if (_done) yield break;
            if (!ui.MenuUpForTest)
            {
                Finish(false, "MenuUpForTest was false while Equipment page is open");
                yield break;
            }

            // Verify both Weapon and Armour are properly named (never "#N" fallback when worn).
            if (page.State.WornWeapon.Valid && page.Model.WeaponSlot.GearName.StartsWith("Gear #", StringComparison.Ordinal))
            {
                Finish(false, $"worn weapon fell back to raw id: {page.Model.WeaponSlot.GearName}");
                yield break;
            }
            if (page.State.WornArmour.Valid && page.Model.ArmourSlot.GearName.StartsWith("Gear #", StringComparison.Ordinal))
            {
                Finish(false, $"worn armour fell back to raw id: {page.Model.ArmourSlot.GearName}");
                yield break;
            }

            // 4. Capture slot-select stills in Remastered & Classic looks.
            bool savedClassic = LiveLook.Classic;
            LiveLook.Set(false, "equipment selftest");
            yield return WaitSeconds(0.2);
            if (page.ClassicClassActive) { Finish(false, "equip-classic active in Remastered look"); yield break; }
            yield return Capture("01-slots-remastered.png");

            LiveLook.Set(true, "equipment selftest");
            yield return WaitSeconds(0.2);
            if (!page.ClassicClassActive) { Finish(false, "equip-classic inactive in Classic look"); yield break; }
            yield return Capture("02-slots-classic.png");

            LiveLook.Set(false, "equipment selftest");
            yield return WaitSeconds(0.2);

            // 5. Cycle through EVERY party member via R1 and audit all their gear; then click back to member 0 via strip.
            int memberCount = page.State.PlayerCount;
            int bestWeaponMemberPos = page.State.PlayerPos;
            int bestWeaponChoices = page.State.WeaponCount;
            int celestialsFound = 0;
            int fourAbilityFound = 0;
            int emptySlotFound = 0;
            int singleChoiceMembers = 0;

            for (int step = 0; step < memberCount; step++)
            {
                var st = page.State;
                var mdl = page.Model;
                if (st.WeaponCount == 1) singleChoiceMembers++;
                if (st.WeaponCount > bestWeaponChoices)
                {
                    bestWeaponChoices = st.WeaponCount;
                    bestWeaponMemberPos = st.PlayerPos;
                }
                AuditGear(st.WornWeapon, ref celestialsFound, ref fourAbilityFound, ref emptySlotFound);
                AuditGear(st.WornArmour, ref celestialsFound, ref fourAbilityFound, ref emptySlotFound);
                foreach (var e in st.Entries)
                    AuditGear(e, ref celestialsFound, ref fourAbilityFound, ref emptySlotFound);

                Debug.Log($"ffx selftest equipment: member pos={st.PlayerPos} chr={st.CurrentPlayer} name={mdl.MemberName} "
                    + $"weapon='{mdl.WeaponSlot.GearName}'({st.WeaponCount}) armour='{mdl.ArmourSlot.GearName}'({st.ArmourCount})");
                // The raw flag byte (+3) and formula of every key or celestial weapon, so a log shows the game's own
                // marks: TkFindLegendWeapon tests +3 & 4; Brotherhood and other key weapons carry 0x1 or 0x8.
                foreach (var e in st.Entries)
                    if (e.Valid && !e.IsUnequip && !e.IsArmor && ((e.EquipFlags & 0x0d) != 0 || e.Formula >= 0x11))
                        Debug.Log($"ffx selftest equipment: special weapon slot=0x{e.SlotId:x4} chr={st.CurrentPlayer} "
                            + $"flags=0x{e.EquipFlags:x2} formula=0x{e.Formula:x2} celestial={e.IsCelestial}");

                if (memberCount > 1 && step + 1 < memberCount)
                {
                    byte prevPos = st.PlayerPos;
                    host.TapUpdates(R1Scan);
                    yield return WaitUntil(() => page.State.PlayerPos != prevPos && page.State.InputReady,
                        $"R1 switch from pos {prevPos}");
                    if (_done) yield break;
                    yield return WaitUpdates(host, 4);
                }
            }

            // Switch to the member with the richest weapon choices via mouse click on the member strip!
            if (memberCount > 1 && page.State.PlayerPos != bestWeaponMemberPos)
            {
                page.OnMemberClick(bestWeaponMemberPos);
                yield return WaitUntil(() => page.State.PlayerPos == bestWeaponMemberPos && !page.Driver.Busy && page.State.InputReady,
                    $"member-strip click pos={bestWeaponMemberPos}");
                if (_done) yield break;
                yield return WaitUpdates(host, 4);
            }

            byte testedChr = page.State.CurrentPlayer;
            ushort origWeaponSlot = page.State.WornWeapon.SlotId;
            ushort origArmourSlot = page.State.WornArmour.SlotId;

            // 6. Open Weapon list by clicking the Weapon slot card.
            page.OnSlotClick(0);
            yield return WaitUntil(() => page.State.ListOpen && page.State.AltMode == 0 && page.State.InputReady,
                "open weapon list by slot click");
            if (_done) yield break;
            yield return WaitSeconds(0.2);

            // Audit every weapon in the list too.
            foreach (var e in page.State.Entries)
                AuditGear(e, ref celestialsFound, ref fourAbilityFound, ref emptySlotFound);

            int altWeaponIdx = FindAlternateEntry(page.State, excludeUnequip: true);
            if (altWeaponIdx >= 0)
            {
                // Hover preview test: hover a row DIFFERENT from game cursor so compare updates WITHOUT moving cursor!
                short cursorBeforeHover = page.State.ListCursor;
                int hoverIdx = FindDifferentRow(page.State, cursorBeforeHover, preferAlternate: true);
                if (hoverIdx < 0) hoverIdx = altWeaponIdx;
                page.SetHover(hoverIdx);
                yield return WaitSeconds(0.15);
                if (page.State.ListCursor != cursorBeforeHover)
                {
                    Finish(false, $"hover moved game cursor ({cursorBeforeHover} -> {page.State.ListCursor})");
                    yield break;
                }
                if (page.Model.InspectIndex != hoverIdx || !page.Model.CompareVisible)
                {
                    Finish(false, $"hover did not update compare pane (inspect={page.Model.InspectIndex}, want={hoverIdx})");
                    yield break;
                }
                if (hoverIdx != cursorBeforeHover && !page.Model.InspectIsHover)
                {
                    Finish(false, $"hover on non-cursor row {hoverIdx} did not set InspectIsHover");
                    yield break;
                }
                yield return WaitPreview(page, "weapon hover");
                if (_done) yield break;
                yield return Capture("03-weapon-hover-compare-remastered.png");

                LiveLook.Set(true, "equipment selftest");
                yield return WaitSeconds(0.4);
                yield return WaitPreview(page, "weapon hover classic");
                if (_done) yield break;
                yield return Capture("04-weapon-compare-classic.png");
                LiveLook.Set(false, "equipment selftest");
                yield return WaitSeconds(0.2);
                page.ClearHover();

                // Test wheel scroll if list is long.
                if (page.State.Entries.Count > EquipmentModel.MaxVisibleRows)
                {
                    int beforeBase = page.Model.WindowBase;
                    page.ScrollList(2);
                    yield return null;
                    if (page.Model.WindowBase == beforeBase && page.Model.BelowCount > 0)
                    {
                        Finish(false, "wheel scroll did not move list window");
                        yield break;
                    }
                    page.ScrollList(-2);
                    yield return null;
                }

                // Equip alternate weapon via mouse click!
                ushort targetWeaponId = page.State.Entries[altWeaponIdx].SlotId;
                page.OnRowClick(altWeaponIdx);
                yield return WaitForEquipCommit(host, page, "mouse click equip weapon");
                if (_done) yield break;

                if (page.State.WornWeapon.SlotId != targetWeaponId)
                {
                    Finish(false, $"mouse click weapon equip did not apply (got 0x{page.State.WornWeapon.SlotId:x4}, want 0x{targetWeaponId:x4})");
                    yield break;
                }
                Debug.Log($"ffx selftest equipment: mouse-equipped weapon '{page.Model.WeaponSlot.GearName}' (0x{targetWeaponId:x4})");

                // Re-open Weapon list via keyboard Confirm and swap back via keyboard!
                if (page.State.AltMode != 0)
                {
                    host.TapUpdates(UpScan);
                    yield return WaitUntil(() => page.State.AltMode == 0 && page.State.InputReady, "keyboard select weapon slot");
                    if (_done) yield break;
                }
                host.TapUpdates(ConfirmScan);
                yield return WaitUntil(() => page.State.ListOpen && page.State.AltMode == 0 && page.State.InputReady,
                    "keyboard open weapon list");
                if (_done) yield break;

                int origIdx = FindEntryBySlotId(page.State, origWeaponSlot);
                if (origIdx >= 0)
                {
                    yield return WalkListKeyboard(host, page, origIdx);
                    if (_done) yield break;
                    host.TapUpdates(ConfirmScan);
                    yield return WaitForEquipCommit(host, page, "keyboard restore weapon");
                    if (_done) yield break;
                    if (page.State.WornWeapon.SlotId != origWeaponSlot)
                    {
                        Finish(false, $"keyboard restore weapon failed (got 0x{page.State.WornWeapon.SlotId:x4}, want 0x{origWeaponSlot:x4})");
                        yield break;
                    }
                    // Equip alternate weapon once more so final readback verifies a real change persisted!
                    page.OnSlotClick(0);
                    yield return WaitUntil(() => page.State.ListOpen && page.State.AltMode == 0 && page.State.InputReady,
                        "re-open weapon list");
                    if (_done) yield break;
                    page.OnRowClick(altWeaponIdx);
                    yield return WaitForEquipCommit(host, page, "final weapon equip");
                    if (_done) yield break;
                }
            }
            else
            {
                // Single-weapon member still captures list & compare still and closes via Back.
                yield return Capture("03-weapon-single-remastered.png");
                page.OnBackClick();
                yield return WaitUntil(() => !page.State.ListOpen && page.State.InputReady, "close single weapon list");
                if (_done) yield break;
            }

            // 7. Open Armour list by clicking the Armour slot card.
            page.OnSlotClick(1);
            yield return WaitUntil(() => page.State.ListOpen && page.State.AltMode == 1 && page.State.InputReady,
                "open armour list by slot click");
            if (_done) yield break;
            yield return WaitSeconds(0.2);

            bool hasUnequipRow = false;
            foreach (var e in page.State.Entries)
            {
                if (e.IsUnequip) hasUnequipRow = true;
                AuditGear(e, ref celestialsFound, ref fourAbilityFound, ref emptySlotFound);
            }
            if (!hasUnequipRow)
            {
                Finish(false, "Armour list missing Unequip row");
                yield break;
            }

            int altArmourIdx = FindAlternateEntry(page.State, excludeUnequip: false);
            if (altArmourIdx >= 0)
            {
                page.SetHover(altArmourIdx);
                yield return WaitSeconds(0.15);
            }
            yield return WaitPreview(page, "armour hover");
            if (_done) yield break;
            yield return Capture("05-armour-remastered.png");
            LiveLook.Set(true, "equipment selftest");
            yield return WaitSeconds(0.4);
            yield return WaitPreview(page, "armour hover classic");
            if (_done) yield break;
            yield return Capture("06-armour-classic.png");
            LiveLook.Set(false, "equipment selftest");
            yield return WaitSeconds(0.2);
            page.ClearHover();

            // Optional open-state cost measurement while Armour list + B80 compare pane are open.
            if (_costSeconds > 0)
            {
                yield return MeasureCost("open", ui, _costSeconds);
                if (_done) yield break;
            }

            if (altArmourIdx >= 0)
            {
                ushort targetArmourId = page.State.Entries[altArmourIdx].SlotId;
                page.OnRowClick(altArmourIdx);
                yield return WaitForEquipCommit(host, page, "mouse click equip armour");
                if (_done) yield break;
                if (page.State.WornArmour.SlotId != targetArmourId)
                {
                    Finish(false, $"armour equip did not apply (got 0x{page.State.WornArmour.SlotId:x4}, want 0x{targetArmourId:x4})");
                    yield break;
                }
                Debug.Log($"ffx selftest equipment: equipped armour '{page.Model.ArmourSlot.GearName}' (0x{targetArmourId:x4})");
            }
            else
            {
                page.OnBackClick();
                yield return WaitUntil(() => !page.State.ListOpen && page.State.InputReady, "close armour list");
                if (_done) yield break;
            }

            // Record drawn weapon & armour slots right before closing.
            byte expectedWeaponSlot = page.State.WornWeapon.Valid ? (byte)(page.State.WornWeapon.SlotId & 0xff) : (byte)0xff;
            byte expectedArmourSlot = page.State.WornArmour.Valid ? (byte)(page.State.WornArmour.SlotId & 0xff) : (byte)0xff;

            // 8. Close Equipment page via Back, then close Triangle menu via Back.
            page.OnBackClick();
            yield return WaitUntil(() => !page.Open, "close Equipment page via Back");
            if (_done) yield break;
            yield return WaitSeconds(0.3);

            // Back out of character select / main menu to field.
            double closeDeadline = Time.realtimeSinceStartupAsDouble + 8.0;
            while (host.View.Current is { } cs && cs.Menus.MainMask != 0 && Time.realtimeSinceStartupAsDouble < closeDeadline)
            {
                host.TapUpdates(CancelScan);
                yield return WaitUpdates(host, 10);
            }
            if (host.View.Current is { } endSnap && endSnap.Menus.MainMask != 0)
            {
                Finish(false, $"Triangle menu stayed open (mask=0x{endSnap.Menus.MainMask:x})");
                yield break;
            }

            // 9. Verify game's authoritative Snapshot.Save.Members[testedChr] matches what was drawn!
            var finalSnap = host.View.Current!;
            if (testedChr >= finalSnap.Save.Members.Count)
            {
                Finish(false, $"testedChr {testedChr} out of range ({finalSnap.Save.Members.Count})");
                yield break;
            }
            var m = finalSnap.Save.Members[testedChr];
            if (m.Weapon != expectedWeaponSlot || m.Armour != expectedArmourSlot)
            {
                Finish(false, $"readback mismatch for chr {testedChr}: game weapon={m.Weapon} armour={m.Armour}, "
                    + $"drawn weapon={expectedWeaponSlot} armour={expectedArmourSlot}");
                yield break;
            }

            LiveLook.Set(savedClassic, "equipment selftest restore");
            Finish(true, $"members={memberCount} testedChr={testedChr} weapon={origWeaponSlot:x4}->{m.Weapon:x2} "
                + $"armour={origArmourSlot:x4}->{m.Armour:x2} 4ab={fourAbilityFound} emptySlot={emptySlotFound} "
                + $"celestials={celestialsFound} singleChoice={singleChoiceMembers}");
        }

        private IEnumerator WaitForEquipCommit(GameHost host, EquipmentPage page, string step)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 8.0;
            bool capturedDialog = false;
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                if (page.State.DialogOpen && page.State.InputReady && !page.Driver.Busy)
                {
                    if (!capturedDialog)
                    {
                        capturedDialog = true;
                        yield return Capture("07-dialog-confirm-remastered.png");
                    }
                    // Game asked "Max HP/MP will drop — equip anyway?" -> answer Yes!
                    Debug.Log($"ffx selftest equipment: answering HP/MP drop confirmation dialog (Yes)");
                    page.OnDialogClick(true);
                }
                if (!page.State.ListOpen && !page.State.DialogOpen && page.State.InputReady && !page.Driver.Busy)
                    yield break;
                yield return null;
            }
            Finish(false, $"timed out waiting for {step} (listOpen={page.State.ListOpen}, dialog={page.State.DialogOpen}, ctrl={page.State.CtrlState})");
        }

        private IEnumerator WalkListKeyboard(GameHost host, EquipmentPage page, int targetIdx)
        {
            double since = Time.realtimeSinceStartupAsDouble;
            int lastCur = page.State.ListCursor;
            while (page.State.ListCursor != targetIdx)
            {
                if (page.State.ListCursor != lastCur)
                {
                    lastCur = page.State.ListCursor;
                    since = Time.realtimeSinceStartupAsDouble;
                }
                if (Time.realtimeSinceStartupAsDouble - since > StallSeconds)
                {
                    Finish(false, $"stalled walking list cursor {page.State.ListCursor}->{targetIdx}");
                    yield break;
                }
                if (!page.State.InputReady || page.State.ListScrolling) { yield return null; continue; }
                int scan = EquipmentDriver.ListStep(page.State.ListCursor, targetIdx, page.State.Entries.Count,
                    page.State.ListFirst, page.State.ListVisible);
                if (scan == 0) break;
                host.TapUpdates(scan);
                yield return WaitUpdates(host, 6);
            }
        }

        private IEnumerator WalkMainCursor(GameHost host, int targetIdx)
        {
            double since = Time.realtimeSinceStartupAsDouble;
            while (true)
            {
                var s = host.View.Current;
                if (s == null || (s.Menus.MainMask & 2u) == 0)
                {
                    Finish(false, "main menu closed during cursor walk");
                    yield break;
                }
                int cur = s.Menus.MainCursor;
                if (cur == targetIdx) yield break;
                if (Time.realtimeSinceStartupAsDouble - since > StallSeconds)
                {
                    Finish(false, $"stalled walking main cursor from {cur} to {targetIdx}");
                    yield break;
                }
                int count = s.Menus.MainOptionList.Count;
                if (count <= 0) { yield return null; continue; }
                int down = (targetIdx - cur + count) % count;
                int up = (cur - targetIdx + count) % count;
                host.TapUpdates(down <= up ? DownScan : UpScan);
                yield return WaitUpdates(host, 6);
            }
        }

        private void CheckBounds(EquipmentPage page)
        {
            Rect bounds = page.PanelBounds;
            Rect treeBounds = page.BackButton.panel != null
                ? page.BackButton.panel.visualTree.worldBound
                : new Rect(0, 0, Screen.width, Screen.height);
            if (bounds.width <= 0 || bounds.height <= 0
                || bounds.xMin < treeBounds.xMin - 1f || bounds.yMin < treeBounds.yMin - 1f
                || bounds.xMax > treeBounds.xMax + 1f || bounds.yMax > treeBounds.yMax + 1f)
            {
                Finish(false, $"Equipment panel out of bounds: panel={bounds} tree={treeBounds} screen={Screen.width}x{Screen.height}");
            }
        }

        private static int FindEquipOption(Snapshot s, Ui ui)
        {
            int fallback = -1;
            for (int i = 0; i < s.Menus.MainOptionList.Count; i++)
            {
                var o = s.Menus.MainOptionList[i];
                if (!o.Enabled) continue;
                string name = o.Name.Length > 0 ? ui.GameText.Raw(o.Name) : ui.GameText.Kernel(o.Id);
                if (name.IndexOf("Equip", StringComparison.OrdinalIgnoreCase) >= 0) return i;
                if (o.Id == 2) fallback = i;
            }
            return fallback;
        }

        private static int FindAlternateEntry(EquipmentState s, bool excludeUnequip)
        {
            for (int i = 0; i < s.Entries.Count; i++)
            {
                var e = s.Entries[i];
                if (excludeUnequip && e.IsUnequip) continue;
                if (!e.EquippedByCurrent) return i;
            }
            return -1;
        }

        private static int FindDifferentRow(EquipmentState s, int cursor, bool preferAlternate)
        {
            if (preferAlternate)
            {
                for (int i = 0; i < s.Entries.Count; i++)
                    if (i != cursor && !s.Entries[i].IsUnequip && !s.Entries[i].EquippedByCurrent) return i;
            }
            for (int i = 0; i < s.Entries.Count; i++)
                if (i != cursor) return i;
            return -1;
        }

        private static int FindEntryBySlotId(EquipmentState s, ushort slotId)
        {
            for (int i = 0; i < s.Entries.Count; i++)
                if (s.Entries[i].SlotId == slotId) return i;
            return -1;
        }

        private static void AuditGear(in EquipmentGear g, ref int celestials, ref int fourAb, ref int emptySlot)
        {
            if (!g.Valid || g.IsUnequip) return;
            if (g.IsCelestial) celestials++;
            int filled = g.FilledAbilities();
            int slots = g.EffectiveSlots();
            if (filled >= 4) fourAb++;
            if (slots > filled) emptySlot++;
        }

        /// <summary>
        /// Lane B182: waits (10 s at most) for the 3D preview to draw the inspected piece, then checks it sits inside
        /// the panel, lower right, and logs it. A piece without a model (none in the table) passes with a note.
        /// </summary>
        private IEnumerator WaitPreview(EquipmentPage page, string step)
        {
            var preview = page.Preview;
            double deadline = Time.realtimeSinceStartupAsDouble + 10.0;
            while (preview.Want >= 0 && !preview.Ready && Time.realtimeSinceStartupAsDouble < deadline)
                yield return null;
            var box = preview.Root.worldBound;
            var panel = page.PanelBounds;
            bool inside = box.width > 8f && box.xMin >= panel.xMin - 0.5f && box.xMax <= panel.xMax + 0.5f
                && box.yMin >= panel.yMin - 0.5f && box.yMax <= panel.yMax + 0.5f;
            bool lowerRight = box.center.x > panel.center.x && box.center.y > panel.center.y;
            Debug.Log($"ffx selftest equipment: preview {step} want=0x{preview.Want:x} model={preview.ModelName} "
                + $"ready={preview.Ready} box={box} panel={panel} inside={inside} lowerRight={lowerRight}");
            if (!inside || !lowerRight) { Finish(false, $"3D preview out of place ({step}): {box} in {panel}"); yield break; }
            if (preview.Want >= 0 && preview.ModelName.Length > 0 && !preview.Ready)
                Finish(false, $"3D preview of {preview.ModelName} not drawn within 10 s ({step})");
        }

        private IEnumerator MeasureCost(string label, Ui ui, double seconds)
        {
            int cap = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;
            yield return WaitSeconds(0.6);
            var main = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 4);
            var wait = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread", 4);
            var rt = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time", 4);
            var gp = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time", 4);
            long pageTicks = 0;
            EquipmentPage.RenderCost = t => pageTicks += t;
            EquipmentPage.PumpCost = t => pageTicks += t;
            var work = new List<double>(4096);
            var render = new List<double>(4096);
            var gpu = new List<double>(4096);
            var pageMs = new List<double>(4096);
            bool gcKnown = AllocCounter.Available;
            long gcLast = AllocCounter.TotalBytes(), gcBytes = 0;
            int frames = 0, gcFrames = 0;
            bool stateOk = true;
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            yield return null;
            while (Time.realtimeSinceStartupAsDouble < end && !_done)
            {
                yield return null;
                frames++;
                if (main.Valid && main.Count > 0) work.Add(Math.Max(0, main.LastValue - (wait.Valid ? wait.LastValue : 0)) * 1e-6);
                if (rt.Valid && rt.Count > 0 && rt.LastValue > 0) render.Add(rt.LastValue * 1e-6);
                if (gp.Valid && gp.Count > 0 && gp.LastValue > 0) gpu.Add(gp.LastValue * 1e-6);
                if (gcKnown)
                {
                    long gcNow = AllocCounter.TotalBytes();
                    if (gcNow >= gcLast) { gcBytes += gcNow - gcLast; if (gcNow > gcLast) gcFrames++; gcLast = gcNow; }
                    else gcKnown = false;
                }
                pageMs.Add(pageTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                pageTicks = 0;
                stateOk &= ui.Field.Equipment.Open == (label != "shut");
            }
            EquipmentPage.RenderCost = null;
            EquipmentPage.PumpCost = null;
            main.Dispose(); wait.Dispose(); rt.Dispose(); gp.Dispose();
            Application.targetFrameRate = cap; QualitySettings.vSyncCount = vsync;
            Debug.Log($"ffx selftest equipment: cost {label} frames={frames} openOk={stateOk} "
                + $"main-work {Dist(work)} render {Dist(render)} gpu {Dist(gpu)} equipment-page {Dist(pageMs)} "
                + (gcKnown
                    ? $"gc {(frames > 0 ? gcBytes / (double)frames : 0):F0} B/frame ({gcFrames} frames allocating)"
                    : AllocCounter.NotMeasurable));
        }

        private static string Dist(List<double> v)
        {
            if (v.Count == 0) return "n/a";
            v.Sort();
            double sum = 0;
            foreach (var x in v) sum += x;
            double At(double r) => v[Math.Max(0, (int)Math.Ceiling(r * v.Count) - 1)];
            return string.Format(CultureInfo.InvariantCulture, "mean {0:F4} p95 {1:F4} p99 {2:F4} ms (n={3})",
                sum / v.Count, At(.95), At(.99), v.Count);
        }

        private IEnumerator Capture(string name)
        {
            if (string.IsNullOrEmpty(_shotsDir)) yield break;
            string path = Path.Combine(_shotsDir!, name);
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
                Debug.Log($"ffx selftest equipment: picture {path}");
            }
            finally
            {
                if (tex != null) Destroy(tex);
                if (rgb != null) Destroy(rgb);
            }
        }

        private IEnumerator WaitUntil(Func<bool> predicate, string step)
        {
            int serial = ++_waitSerial;
            while (!predicate())
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (_stall.Check(now, step, serial, () =>
                {
                    var p = Ui.Instance?.Field?.Equipment;
                    return $"{step} (open={p?.Open}, listOpen={p?.State.ListOpen}, ctrl={p?.State.CtrlState}, cursor={p?.State.ListCursor})";
                }))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
        }

        private static IEnumerator WaitUpdates(GameHost host, uint delta)
        {
            uint start = host.View.Current?.Update ?? 0;
            double deadline = Time.realtimeSinceStartupAsDouble + StallSeconds;
            while (unchecked((host.View.Current?.Update ?? start) - start) < delta
                && Time.realtimeSinceStartupAsDouble < deadline)
                yield return null;
        }

        private static IEnumerator WaitSeconds(double seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < until) yield return null;
        }

        private static bool TryParseHex8(string hex, out byte[] bytes)
        {
            bytes = new byte[8];
            string clean = hex.Trim();
            if (clean.Length != 16) return false;
            for (int i = 0; i < 8; i++)
            {
                if (!byte.TryParse(clean.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out bytes[i]))
                    return false;
            }
            return true;
        }

        private void Finish(bool pass, string detail)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest equipment: {(pass ? "PASS" : "FAIL")} {detail}");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
