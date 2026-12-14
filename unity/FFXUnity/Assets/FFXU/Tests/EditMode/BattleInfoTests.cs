// FFXU (lane B272, battle-info): EditMode tests for targeting statuses, enemy Overdrive gauges, reserve switch
// portrait weapons, and battle-camera/off-screen battler visibility in the Lua API and encounters mod.
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Api;
using FFXU.Modding;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using FFXU.Interop;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.PartyPicker;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class BattleInfoTests
    {
        private string _dir;
        private FakeModServices _services;
        private ModState _state;

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-battle-info-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _services = new FakeModServices();
            _state = new ModState();
        }

        [TearDown]
        public void TearDown()
        {
            BattleHudView.EnemyOverdriveCoveredByMod = null;
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        // ---- helpers -----------------------------------------------------------------------------------------------

        private static byte[] BuildFxbv(
            int battlerSize,
            int index,
            byte flags,
            byte limit,
            byte limitMax,
            ulong statusMask,
            bool battleActive = true)
        {
            var b = new List<byte>();
            void U16(int v) { b.Add((byte)v); b.Add((byte)(v >> 8)); }
            void U32(uint v) { U16((int)(v & 0xffff)); U16((int)(v >> 16)); }
            void U64(ulong v) { U32((uint)(v & 0xffffffffu)); U32((uint)(v >> 32)); }

            // FXBV v6 header (76 bytes)
            U32(0x56425846); U16(6); U16(76); U32(42);
            b.Add(1); b.Add(0); b.Add(0xff); b.Add(3);
            U32(0); U16(0x3000); b.Add(0); b.Add(0);
            U32(0); U16(0xffff); b.Add(1); b.Add(0); // 1 battler, 0 turns
            U16(0); U16(0); U32(0);
            b.Add((byte)battlerSize); b.Add(0); b.Add(0); b.Add(8); U32(0);
            b.Add(0); b.Add(0); U16(0); // v2 window count
            for (int i = 0; i < 16; i++) b.Add(0); // v3 list
            b.Add(0); b.Add(44); b.Add(20); b.Add(0); // v4 compare
            b.Add(0); b.Add(0); b.Add(0); b.Add((byte)(battleActive ? 2 : 0)); // v5 target lists + battle_active

            int start = b.Count;
            b.Add((byte)index);
            b.Add(flags);
            b.Add(0x14);
            b.Add(0);
            U16(index >= 20 ? 0x1046 : index);
            U16(index >= 20 ? 10 : index);
            b.Add(0); b.Add(4); b.Add(10); b.Add(0);
            b.Add((byte)'T'); b.Add((byte)'e'); b.Add((byte)'s'); b.Add((byte)'t');
            while (b.Count < start + 52) b.Add(0);
            b.Add(limit); b.Add(limitMax); b.Add(0); b.Add(1); // has_head = 1
            for (int k = 0; k < 4; k++) b.AddRange(BitConverter.GetBytes(0f)); // head x,y,z,feet
            if (battlerSize >= 80) U64(statusMask);
            while (b.Count < start + battlerSize) b.Add(0);
            return b.ToArray();
        }

        private static byte[] EmptySensorRecord()
        {
            var hdr = new byte[SensorState.HeaderBytes];
            BitConverter.GetBytes(SensorState.Magic).CopyTo(hdr, 0);
            BitConverter.GetBytes((ushort)SensorState.SupportedVersion).CopyTo(hdr, 4);
            BitConverter.GetBytes((ushort)SensorState.HeaderBytes).CopyTo(hdr, 6);
            BitConverter.GetBytes(1u).CopyTo(hdr, 8);
            hdr[12] = SensorState.FlagInBattle | SensorState.FlagHelpEnabled;
            hdr[13] = 0xff;
            hdr[29] = 0xff;
            return hdr;
        }

        private static ulong Mask(params int[] bits)
        {
            ulong m = 0;
            foreach (int bit in bits) m |= 1UL << bit;
            return m;
        }

        // ---- Item 1: Statuses while aiming -------------------------------------------------------------------------

        [Test]
        public void BattleViewParses80ByteBattlerStatusMaskAndLimitBarFlag()
        {
            ulong rawMask = Mask(
                BattleStatuses.BitProtect,
                BattleStatuses.BitShell,
                BattleStatuses.BitNulBlaze,
                BattleStatuses.BitHaste,
                BattleStatuses.BitPowerBreak,
                BattleStatuses.BitAutoLife)
                | (1UL << BattleStatuses.BitScan) // internal Scan bit (must be filtered out)
                | (1UL << BattleStatuses.BitEject); // internal Eject bit (must be filtered out)

            var bytes80 = BuildFxbv(80, index: 20, flags: 0x11 | 0x40, limit: 15, limitMax: 20, statusMask: rawMask);
            var view = new BattleView();
            Assert.That(view.Parse(bytes80, bytes80.Length), Is.True);
            var b = view.Find(20);
            Assert.That(b, Is.Not.Null);
            Assert.That(b.HasStatusMask, Is.True);
            Assert.That(b.StatusMask, Is.EqualTo(rawMask));
            Assert.That(b.LimitBar, Is.True);
            Assert.That(b.Limit, Is.EqualTo(15));
            Assert.That(b.LimitMax, Is.EqualTo(20));

            var collected = new List<BattleStatusDef>();
            int count = BattleStatuses.Collect(b.StatusMask, collected);
            Assert.That(count, Is.EqualTo(6), "internal Scan and Eject bits are excluded from display");
            var ids = new List<string>();
            for (int i = 0; i < count; i++) ids.Add(collected[i].Id);
            Assert.That(ids, Is.EquivalentTo(new[] { "protect", "shell", "nul_blaze", "haste", "power_break", "auto_life" }));

            // Backward compatibility: older 72-byte records parse without status mask
            var bytes72 = BuildFxbv(72, index: 20, flags: 0x11, limit: 5, limitMax: 20, statusMask: 0);
            var oldView = new BattleView();
            Assert.That(oldView.Parse(bytes72, bytes72.Length), Is.True);
            var oldB = oldView.Find(20);
            Assert.That(oldB.HasStatusMask, Is.False);
            Assert.That(oldB.StatusMask, Is.EqualTo(0UL));
            Assert.That(oldB.LimitBar, Is.False);
        }

        [Test]
        public void SensorViewShowsStatusPillsForPartyAndUnscannedEnemyTargets()
        {
            var safe = new VisualElement();
            var helpBox = new VisualElement();
            var helpLabel = new Label();
            helpBox.Add(helpLabel);
            var view = new SensorView(safe, helpBox, helpLabel, false);
            var text = new UiText();
            var sensor = new SensorState();
            var rawSensor = EmptySensorRecord();
            Assert.That(sensor.Parse(rawSensor, rawSensor.Length), Is.True);

            var buffedParty = new BattlerInfo
            {
                Index = 0,
                HasStatusMask = true,
                StatusMask = Mask(BattleStatuses.BitProtect, BattleStatuses.BitShell, BattleStatuses.BitNulTide),
            };
            Assert.That(view.RenderTargetHelp(text, sensor, buffedParty, battleActive: true, magicId: 0), Is.True,
                "party target with lasting statuses shows pills even without Sensor");
            var pillRow = helpBox.Q<VisualElement>("sensor-status-pills");
            Assert.That(pillRow, Is.Not.Null);
            Assert.That(pillRow.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            int visiblePills = 0;
            for (int i = 0; i < pillRow.childCount; i++)
                if (pillRow[i].style.display.value != DisplayStyle.None) visiblePills++;
            Assert.That(visiblePills, Is.EqualTo(3));

            // Unscanned enemy with debuffs also shows status pills
            var debuffedEnemy = new BattlerInfo
            {
                Index = 20,
                HasStatusMask = true,
                StatusMask = Mask(BattleStatuses.BitPoison, BattleStatuses.BitArmorBreak),
            };
            Assert.That(view.RenderTargetHelp(text, sensor, debuffedEnemy, battleActive: true, magicId: 0), Is.True);
            visiblePills = 0;
            for (int i = 0; i < pillRow.childCount; i++)
                if (pillRow[i].style.display.value != DisplayStyle.None) visiblePills++;
            Assert.That(visiblePills, Is.EqualTo(2));

            // Unbuffed target without Sensor shows nothing and ClearTargetHelp restores command help label
            var cleanParty = new BattlerInfo { Index = 1, HasStatusMask = true, StatusMask = 0 };
            Assert.That(view.RenderTargetHelp(text, sensor, cleanParty, battleActive: true, magicId: 0), Is.False);
            Assert.That(pillRow.style.display.value, Is.EqualTo(DisplayStyle.None));
            view.ClearTargetHelp();
            Assert.That(helpLabel.style.display.value, Is.EqualTo(DisplayStyle.Flex));
        }

        // ---- Item 2: Enemy Overdrive bar ---------------------------------------------------------------------------

        [Test]
        public void EnemyLimitRulesShowsGaugeOnlyWhenGameFlagAndMagicAllow()
        {
            var boss = new BattlerInfo { Index = 20, Flags = 0x40, Limit = 15, LimitMax = 20 };
            Assert.That(EnemyLimitRules.ShouldShow(boss, battleActive: true, magicId: 0), Is.True);
            Assert.That(EnemyLimitRules.Fill(boss), Is.EqualTo(0.75f).Within(1e-4f));

            // Ordinary enemy without game's STAT_LIMIT_BAR_FLAG
            var dingo = new BattlerInfo { Index = 21, Flags = 0, Limit = 10, LimitMax = 20 };
            Assert.That(EnemyLimitRules.ShouldShow(dingo, battleActive: true, magicId: 0), Is.False);

            // Party member is not an enemy gauge
            var party = new BattlerInfo { Index = 0, Flags = 0x40, Limit = 10, LimitMax = 20 };
            Assert.That(EnemyLimitRules.ShouldShow(party, battleActive: true, magicId: 0), Is.False);

            // Dead enemy, ended battle, zero max, and suppressed magic ids 0x130 / 0x254
            var dead = new BattlerInfo { Index = 20, Flags = 0x42, Limit = 15, LimitMax = 20 };
            Assert.That(EnemyLimitRules.ShouldShow(dead, battleActive: true, magicId: 0), Is.False);
            Assert.That(EnemyLimitRules.ShouldShow(boss, battleActive: false, magicId: 0), Is.False);
            Assert.That(EnemyLimitRules.ShouldShow(boss, battleActive: true, magicId: EnemyLimitRules.NoBarMagic1), Is.False);
            Assert.That(EnemyLimitRules.ShouldShow(boss, battleActive: true, magicId: EnemyLimitRules.NoBarMagic2), Is.False);
            var zeroMax = new BattlerInfo { Index = 20, Flags = 0x40, Limit = 0, LimitMax = 0 };
            Assert.That(EnemyLimitRules.ShouldShow(zeroMax, battleActive: true, magicId: 0), Is.False);
        }

        // ---- Lane B292: labels, gauges and Lua lists only over real targets --------------------------------------

        [Test]
        public void ANonTargetSlotIsNotListed()
        {
            // the airship's Cid / Magic Urn, Oasis "???": a script clears STAT_CURSOR, the native view sets bit 0x80
            var urn = new BattlerInfo { Index = 22, Flags = 0x80 };
            Assert.That(urn.NotTarget, Is.True);
            Assert.That(urn.Listed, Is.False, "a monster the cursor skips gets no label or Lua row");
        }

        [Test]
        public void AStaleMonsterSlotIsNotListed()
        {
            // a slot the formation leaves empty, +0xdc8 left from an earlier battle: native bit 0x80 too
            var stale = new BattlerInfo { Index = 25, Flags = 0x80 | 0x10 | 0x01 };
            Assert.That(stale.Listed, Is.False, "an empty slot never shows, whatever else its flags say");
        }

        [Test]
        public void AHolderBoundPartGetsNoGaugeEvenWithTheBarFlag()
        {
            // a Fire Rifle: dies with its holder, cursor flag 0; even with a limit bar it gets no gauge
            var rifle = new BattlerInfo { Index = 23, Flags = 0x80 | 0x40, Limit = 5, LimitMax = 20 };
            Assert.That(rifle.Listed, Is.False);
            Assert.That(EnemyLimitRules.ShouldShow(rifle, battleActive: true, magicId: 0), Is.False);
        }

        [Test]
        public void AHiddenMultipartTargetStaysListed()
        {
            // a Sinscale: STAT_EXIST_FLAG (0x10) and the turn order (0x01) clear, cursor kept, STAT_EVENT_CHR clear
            var sinscale = new BattlerInfo { Index = 21, Flags = 0 };
            Assert.That(sinscale.NotTarget, Is.False);
            Assert.That(sinscale.Listed, Is.True, "B92: parts that clear +0xdd2 stay targets");
            var bossWithBar = new BattlerInfo { Index = 20, Flags = 0x40, Limit = 5, LimitMax = 20 };
            Assert.That(bossWithBar.Listed && EnemyLimitRules.ShouldShow(bossWithBar, true, 0), Is.True);
            // a party member is listed only when shown; an older library's 0x80 is always clear
            Assert.That(new BattlerInfo { Index = 0, Flags = 0 }.Listed, Is.False);
            Assert.That(new BattlerInfo { Index = 0, Flags = 0x10 }.Listed, Is.True);
        }

        [Test]
        public void SpectralKeeperGlyphCirclesAreExcludedFromListedAndGaugesWhileKeeperStays()
        {
            // Lane B334: Spectral Keeper (#20, m129) is a real target; glyph circles (#21..#27, m146) set
            // STAT_EVENT_CHR (+0xddd = 1, Move-only +0xdde = 0x3103), so native battle.rs sets bit 0x80 (NotTarget),
            // even while STAT_CURSOR (+0xdd9) is 1 and even when a Glyph Mine puts the circle in the CTB order (bit 0x01).
            var keeper = new BattlerInfo { Index = 20, Id = 0x1000 + 129, Flags = 0x11 }; // InOrder | Shown
            Assert.That(keeper.NotTarget, Is.False);
            Assert.That(keeper.Listed, Is.True, "Spectral Keeper stays listed for boss bars and encounters");

            for (int slot = 21; slot <= 27; slot++)
            {
                // Plain circle (not in CTB) and mined circle (bit 0x01 InOrder set) both carry bit 0x80
                var circle = new BattlerInfo { Index = slot, Id = 0x1000 + 146, Flags = slot == 22 ? 0x81 : 0x80, Limit = 10, LimitMax = 20 };
                Assert.That(circle.NotTarget, Is.True, $"circle #{slot} marked NotTarget via STAT_EVENT_CHR");
                Assert.That(circle.Listed, Is.False, $"circle #{slot} excluded from shared battler list (boss-bars, encounters, capture-helper)");
                Assert.That(EnemyLimitRules.ShouldShow(circle, battleActive: true, magicId: -1), Is.False, $"circle #{slot} gets no enemy OD gauge");
            }
        }

        [Test]
        public void EventObjectBattlerParsedFromBattleViewSetsNotTargetAndKeepsB292Targets()
        {
            // Lane B334: verify FXBV binary wire decoding preserves bit 0x80 on event objects (circles/crane/gate locks)
            // while keeping normal bosses and hidden combat parts (Sinscales) listed.
            const int header = 76, battlerBytes = 88, count = 3;
            byte[] buf = new byte[header + count * battlerBytes + 64 * 4 + 16 * 4];
            buf[0] = (byte)'F'; buf[1] = (byte)'X'; buf[2] = (byte)'B'; buf[3] = (byte)'V';
            buf[4] = 6; buf[5] = 0;       // version 6
            buf[6] = header; buf[7] = 0;  // header size
            buf[12] = 1;                  // in_battle
            buf[30] = count;              // battler count
            buf[31] = 32;                 // turns per list
            buf[40] = battlerBytes;       // battler record bytes
            buf[48] = 16;                 // window rows
            buf[75] = 2;                  // battle_active

            void PutBattler(int k, byte index, byte flags, ushort id)
            {
                int o = header + k * battlerBytes;
                buf[o + 0] = index;
                buf[o + 1] = flags;
                buf[o + 4] = (byte)(id & 0xff);
                buf[o + 5] = (byte)(id >> 8);
            }

            PutBattler(0, 20, 0x11, 0x1000 + 129); // Spectral Keeper
            PutBattler(1, 21, 0x80, 0x1000 + 146); // Circle A (STAT_EVENT_CHR -> bit 0x80)
            PutBattler(2, 22, 0x00, 0x1000 + 115); // Sinscale (B92/B292 hidden combat target)

            var view = new BattleView();
            Assert.That(view.Parse(buf, buf.Length), Is.True);
            Assert.That(view.BattlerCount, Is.EqualTo(3));
            Assert.That(view.Battlers[0].Listed, Is.True, "Spectral Keeper listed");
            Assert.That(view.Battlers[1].NotTarget, Is.True, "Circle A decoded as NotTarget");
            Assert.That(view.Battlers[1].Listed, Is.False, "Circle A excluded from Listed");
            Assert.That(view.Battlers[2].NotTarget, Is.False, "Sinscale stays target");
            Assert.That(view.Battlers[2].Listed, Is.True, "Sinscale stays Listed");
        }

        [Test]
        public void SensorViewShowsEnemyOverdriveGaugeOnlyWhenGameFlagIsOn()
        {
            var safe = new VisualElement();
            var helpBox = new VisualElement();
            var helpLabel = new Label();
            helpBox.Add(helpLabel);
            var view = new SensorView(safe, helpBox, helpLabel, false);
            var text = new UiText();
            var sensor = new SensorState();
            var rawSensor = EmptySensorRecord();
            Assert.That(sensor.Parse(rawSensor, rawSensor.Length), Is.True);

            var boss = new BattlerInfo { Index = 20, Flags = 0x40, Limit = 15, LimitMax = 20, HasStatusMask = true };
            Assert.That(view.RenderTargetHelp(text, sensor, boss, battleActive: true, magicId: 0), Is.True);
            Assert.That(view.EnemyOdShown, Is.True);
            Assert.That(view.EnemyOdFill, Is.EqualTo(0.75f).Within(1e-4f));

            // Suppressed magic hides it
            Assert.That(view.RenderTargetHelp(text, sensor, boss, battleActive: true, magicId: EnemyLimitRules.NoBarMagic1), Is.False);
            Assert.That(view.EnemyOdShown, Is.False);

            // Ordinary enemy never shows it
            var ordinary = new BattlerInfo { Index = 21, Flags = 0, Limit = 20, LimitMax = 20, HasStatusMask = true };
            Assert.That(view.RenderTargetHelp(text, sensor, ordinary, battleActive: true, magicId: 0), Is.False);
            Assert.That(view.EnemyOdShown, Is.False);
        }

        // ---- Item 3: Reserve switch portraits with weapons ---------------------------------------------------------

        [Test]
        public void ReservePartyActorGroupCollectsEquippedWeaponsAndArmour()
        {
            // Mirrors kami00_a/snapshot.txt: active members 0/1/2 + reserve members 3/4/5 with held weapons & armour
            var actors = new List<Actor>
            {
                new Actor { Slot = 0, Parent = -1, Kind = 0, Model = "c001", Drawn = true },
                new Actor { Slot = 3, Parent = -1, Kind = 0, Model = "c006", Drawn = false, Hidden = 0x12 }, // reserve c006
                new Actor { Slot = 15, Parent = 3, Kind = 4, Model = "w030", Drawn = false, Hidden = 0x12 }, // its weapon
                new Actor { Slot = 16, Parent = 3, Kind = 4, Model = "w031", Drawn = false, Hidden = 0x12 }, // its second held part
                new Actor { Slot = 4, Parent = -1, Kind = 0, Model = "c004", Drawn = false, Hidden = 0x12 }, // reserve c004
                new Actor { Slot = 17, Parent = 4, Kind = 4, Model = "w040", Drawn = false, Hidden = 0x12 }, // its weapon
            };
            var held = new List<ushort>();
            ActorGroup.CollectHeldSlots(actors, 3, held, null);
            Assert.That(held, Is.EquivalentTo(new ushort[] { 15, 16 }), "the reserve c006 collects both held parts");

            held.Clear();
            ActorGroup.CollectHeldSlots(actors, 4, held, null);
            Assert.That(held, Is.EquivalentTo(new ushort[] { 17 }), "the reserve c004 collects its weapon");

            // HiddenLayer portrait acceptance (fails without Item 3 changes)
            Assert.That(BattlePortraits.AllowHeldLayer(StateView3D.HiddenLayer, culled: false, isReserve: true), Is.True,
                "reserve portraits draw HiddenLayer weapons");
            Assert.That(BattlePortraits.AllowHeldLayer(StateView3D.HiddenLayer, culled: false, isReserve: false), Is.False,
                "active visible holder does not unhide intentionally hidden weapon on HiddenLayer");
        }

        // ---- Lane B284: reserve members' own gear on the switch portraits -------------------------------------------

        [Test]
        public void ReserveGearFromTheExportGoesToEachReserveMemberByCharacter()
        {
            var view = new BattleView();
            view.ReserveCount = 2;
            view.Reserve[0].Index = 4; // Wakka
            view.Reserve[1].Index = 6; // Rikku
            var gear = new ushort[FfxGame.ReserveGearLength];
            gear[8] = 0x401e; gear[9] = 0x40a1; // character 4 weapon / armour
            gear[12] = 0x4033;                  // character 6 weapon, no armour
            BattleData.ApplyReserveGear(view, gear);
            Assert.That(view.Reserve[0].WeaponModel, Is.EqualTo(0x401e));
            Assert.That(view.Reserve[0].ArmourModel, Is.EqualTo(0x40a1));
            Assert.That(view.Reserve[1].WeaponModel, Is.EqualTo(0x4033));
            Assert.That(view.Reserve[1].ArmourModel, Is.EqualTo(0));
            BattleData.ApplyReserveGear(view, null);
            Assert.That(view.Reserve[0].WeaponModel, Is.EqualTo(0), "no export: nothing worn, never last battle's gear");
        }

        [Test]
        public void ReserveGearStagePlacesWornGearOnTheHolderAndLeaksNothing()
        {
            var stage = new ReserveGearStage();
            var holderRoot = new GameObject("holder");
            var hand = new GameObject("hand").transform;
            hand.SetParent(holderRoot.transform, false);
            hand.position = new Vector3(1f, 2f, 3f);
            var weaponRoot = new GameObject("w030");
            long made = ReserveGearStage.Made, destroyed = ReserveGearStage.Destroyed;
            try
            {
                stage.SetWants(new[] { 3 }, new[] { 0x401eu | 0x40a1u << 16 });
                Assert.That(stage.WantOf(3, out var weapon, out var armour), Is.True);
                Assert.That(weapon, Is.EqualTo("w030"));
                Assert.That(armour, Is.EqualTo("w161"));
                Assert.That(stage.WantOf(4, out _, out _), Is.False, "only shown reserve holders want gear");

                var piece = stage.StageForTest(3, "w030", false, new ClassicLibrary.Instance(weaponRoot), StateView3D.HiddenLayer);
                Assert.That(weaponRoot.layer, Is.EqualTo(StateView3D.HiddenLayer), "only the portraits draw reserve gear");
                Assert.That(weaponRoot.activeSelf, Is.False, "staged hidden until placed");

                var points = new PartyPickerStage.MemberPoints(new PartyPickerStage.AttachSpec(0x0e, Vector3.zero),
                    new PartyPickerStage.AttachSpec(-1, Vector3.zero));
                var bones = new Dictionary<int, Transform> { [0x0e] = hand };
                var held = new List<ClassicLibrary.Instance>();
                Assert.That(stage.Place(3, null, null, bones, points, show: false), Is.False, "unposed holder: hidden");
                Assert.That(stage.PiecesOf(3, held), Is.EqualTo(0));
                Assert.That(stage.Place(3, null, null, bones, points, show: true), Is.True, "the weapon binds to point 0x0e");
                Assert.That(weaponRoot.activeSelf, Is.True);
                Assert.That(Vector3.Distance(weaponRoot.transform.position, hand.position), Is.LessThan(1e-4f));
                Assert.That(stage.PiecesOf(3, held), Is.EqualTo(1));
                Assert.That(held[0].Root, Is.SameAs(weaponRoot));
                held.Clear();
                Assert.That(stage.PiecesOf(5, held), Is.EqualTo(0), "another holder draws none of it");

                // a swap that puts the member back on the field: its gear hides, stays loaded for the battle
                stage.SetWants(new[] { 5 }, new[] { 0u });
                stage.Tick(null, holderRoot.transform, StateView3D.HiddenLayer, default);
                Assert.That(weaponRoot.activeSelf, Is.False);
                Assert.That(stage.PiecesOf(3, held), Is.EqualTo(0));
                Assert.That(stage.Count, Is.EqualTo(1), "kept, so swapping back loads nothing");

                // a weapon changed in battle: the new model is wanted, the old one is not drawn
                stage.SetWants(new[] { 3 }, new[] { 0x4031u });
                stage.Tick(null, holderRoot.transform, StateView3D.HiddenLayer, default);
                Assert.That(stage.Place(3, null, null, bones, points, show: true), Is.False, "w049 is still loading");
                Assert.That(weaponRoot.activeSelf, Is.False, "the old weapon is never drawn after a change");
                Assert.That(piece.Wanted, Is.False);

                stage.HideAll();
                Assert.That(stage.Holders.Count, Is.EqualTo(0));
                stage.Clear();
                Assert.That(stage.Count, Is.EqualTo(0));
                Assert.That(ReserveGearStage.Made - made, Is.EqualTo(ReserveGearStage.Destroyed - destroyed),
                    "every piece made is destroyed when the battle ends");
                Assert.That(weaponRoot == null, Is.True, "the model is destroyed");
            }
            finally
            {
                if (weaponRoot != null) UnityEngine.Object.DestroyImmediate(weaponRoot);
                UnityEngine.Object.DestroyImmediate(holderRoot);
            }
        }

        [Test]
        public void ReserveGearStageDropsUnwantedPiecesPastTheCap()
        {
            var stage = new ReserveGearStage();
            var parent = new GameObject("parent");
            long made = ReserveGearStage.Made, destroyed = ReserveGearStage.Destroyed;
            try
            {
                // many gear changes in one battle: each new weapon is a piece; the unwanted ones go past the cap
                for (int i = 0; i < ReserveGearStage.MaxPieces + 10; i++)
                {
                    stage.SetWants(new[] { 3 }, new[] { (uint)(0x4001 + i) });
                    stage.Tick(null, parent.transform, StateView3D.HiddenLayer, default);
                }
                Assert.That(stage.Count, Is.LessThanOrEqualTo(ReserveGearStage.MaxPieces));
                Assert.That(stage.WantOf(3, out var w, out _) && w == PartyPickerState.ModelName((ushort)(0x4001 + ReserveGearStage.MaxPieces + 9)),
                    Is.True, "the current weapon is kept");
                stage.Clear();
                Assert.That(ReserveGearStage.Made - made, Is.EqualTo(ReserveGearStage.Destroyed - destroyed));
            }
            finally { UnityEngine.Object.DestroyImmediate(parent); }
        }

        // ---- Item 4: Battler visibility API & encounters mod -------------------------------------------------------

        [Test]
        public void BattlerVisibilityHidesBattleCameraHiddenAndOffScreenEnemies()
        {
            // An owner report (2026-12-13 17:03): the main enemy Hidden=0x12 Drawn=false, its helpers Hidden=0 Drawn=false
            var identity = new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };
            var hiddenEnemy = new Actor { Slot = 10, Model = "m212", Drawn = false, Hidden = 0x12, Alpha = 1f, World = identity };
            var undrawnHelper = new Actor { Slot = 7, Model = "m213", Drawn = false, Hidden = 0, Alpha = 1f, World = identity };
            var visibleParty = new Actor { Slot = 0, Model = "c001", Drawn = true, Hidden = 0, Alpha = 1f, World = identity };

            Assert.That(ModRuntime.IsBattlerActorVisible(hiddenEnemy, magic: 0, ownCamera: false), Is.False,
                "an enemy the battle camera hides (0x12) is not visible");
            Assert.That(ModRuntime.IsBattlerActorVisible(undrawnHelper, magic: 0, ownCamera: false), Is.False,
                "an undrawn helper is not visible");
            Assert.That(ModRuntime.IsBattlerActorVisible(visibleParty, magic: 0, ownCamera: false), Is.True);

            // Hidden actor even if projecting dead-centre reports onScreen=false, inFront=false
            ModRuntime.BattlerVisibility(false, true, new Vector3(0.5f, 0.5f, 100f), true, new Vector3(0.5f, 0.4f, 100f),
                out bool on, out bool front, out float x, out float y);
            Assert.That((on, front, x, y), Is.EqualTo((false, false, 0f, 0f)));

            // Drawn enemy off to the side (camera focused on party) reports onScreen=false
            ModRuntime.BattlerVisibility(true, true, new Vector3(1.35f, 0.5f, 100f), true, new Vector3(1.30f, 0.3f, 100f),
                out on, out front, out _, out _);
            Assert.That(on, Is.False, "off-screen enemy must have x/y nil");
            Assert.That(front, Is.True);

            // Tall monster on screen whose head extends past the top edge (lane B248) stays onScreen=true
            ModRuntime.BattlerVisibility(true, true, new Vector3(0.5f, 1.15f, 100f), true, new Vector3(0.5f, 0.55f, 100f),
                out on, out front, out x, out y);
            Assert.That(on, Is.True, "tall on-screen monster stays visible so label clamps to top edge");
            Assert.That(front, Is.True);
            Assert.That(y, Is.EqualTo(-0.15f).Within(1e-4f));

            // Giant boss spanning above top and below bottom edge crosses viewport -> onScreen=true
            ModRuntime.BattlerVisibility(true, true, new Vector3(0.5f, 1.3f, 100f), true, new Vector3(0.5f, -0.2f, 100f),
                out on, out front, out _, out _);
            Assert.That(on, Is.True, "giant boss spanning viewport stays on screen");

            // Behind camera -> onScreen=false, inFront=false
            ModRuntime.BattlerVisibility(true, true, new Vector3(0.5f, 0.5f, -5f), true, new Vector3(0.5f, 0.4f, -5f),
                out on, out front, out _, out _);
            Assert.That((on, front), Is.EqualTo((false, false)));
        }

        [Test]
        public void LuaApiExposesBattlerStatusesAndEnemyOverdriveAndEncountersHidesOffScreen()
        {
            // an API 11 mod reads statuses + limit fields; an API 10 mod (the one before, lane B270) does not see them
            WriteMod("st11", 11, @"
ffxu.on('update', function()
  local b = ffxu.state.battlers[1]
  local e = ffxu.state.enemies[1]
  local o = ffxu.state.enemies[2]
  local ro = pcall(function() b.statuses[1] = 'x' end)
  ffxu.log(table.concat(b.statuses, ',') .. '|' .. tostring(ro) .. '|' .. tostring(b.limit) .. '/' .. tostring(b.limit_max))
  ffxu.log(tostring(e.limit_bar) .. ':' .. tostring(e.limit) .. '/' .. tostring(e.limit_max) .. '|' .. tostring(o.limit_bar) .. ':' .. tostring(o.limit))
end)");
            WriteMod("st10", 10, @"
ffxu.on('update', function()
  local b = ffxu.state.battlers[1]
  ffxu.log(tostring(b.statuses) .. '|' .. tostring(b.limit_bar) .. '|' .. tostring(b.limit))
end)");

            string bundledRoot = Path.Combine(Application.streamingAssetsPath, "mods");
            var host = new ModHost(_services, _state, id => id == "encounters" ? true : (bool?)null, () => 0);
            host.LoadAll(_dir, Directory.Exists(bundledRoot) ? bundledRoot : null);
            Assert.That(host.Find("st11").Running, Is.True, host.Find("st11").Error);
            Assert.That(host.Find("st10").Running, Is.True, host.Find("st10").Error);

            _state.Battle = true;
            _state.Update = 1;
            _state.Battlers.Add(new ModBattler
            {
                Index = 0, Name = "Hero", Hp = 500, MaxHp = 520,
                HasStatusMask = true, StatusMask = Mask(BattleStatuses.BitProtect, BattleStatuses.BitHaste),
                Limit = 60, LimitMax = 100, OnScreen = true, X = 0.2f, Y = 0.5f, InFront = true,
            });
            _state.Battlers.Add(new ModBattler
            {
                Index = 20, Name = "Boss", Enemy = true, Revealed = false, Hp = 18000, MaxHp = 18000,
                HasStatusMask = true, StatusMask = Mask(BattleStatuses.BitPoison),
                Limit = 15, LimitMax = 20, LimitBar = true, OnScreen = true, X = 0.6f, Y = 0.3f, InFront = true,
            });
            _state.Battlers.Add(new ModBattler
            {
                Index = 21, Name = "Beast", Enemy = true, Revealed = true, Hp = 12000, MaxHp = 18000,
                HasStatusMask = true, StatusMask = 0,
                Limit = 10, LimitMax = 20, LimitBar = false, OnScreen = true, X = 0.5f, Y = 0.4f, InFront = true,
            });
            host.Fire(ModEvent.Update);

            var logs11 = _services.Logs("st11");
            Assert.That(logs11, Does.Contain("protect,haste|false|60/100"));
            Assert.That(logs11, Does.Contain("true:15/20|false:nil"));
            var logs10 = _services.Logs("st10");
            Assert.That(logs10, Does.Contain("nil|nil|nil"), "API 1-10 mods do not see the API 11 battler fields");

            // the bundled encounters mod: the unscanned boss gets only its Overdrive bar; the scanned beast hides off screen
            var enc = host.Find("encounters");
            Assert.That(enc, Is.Not.Null, "the bundled encounters mod is found");
            Assert.That(enc.Running, Is.True, enc.Error);
            {
                ModWindow FindWin(string id)
                {
                    foreach (var w in enc.OpenWindows) if (w.Id == id) return w;
                    return null;
                }
                var bossWin = FindWin("hp20");
                Assert.That(bossWin, Is.Not.Null, "an unscanned enemy with limit_bar shows its Overdrive window");
                Assert.That(bossWin.Count, Is.EqualTo(1), "must not leak unrevealed HP bar");
                Assert.That(bossWin.Items[0].Id, Is.EqualTo("od"));

                var beastWin = FindWin("hp21");
                Assert.That(beastWin, Is.Not.Null, "an on-screen scanned enemy shows its HP window");
                Assert.That(beastWin.Count, Is.EqualTo(1));

                // the beast goes off screen (or the battle camera hides it)
                var hidden = _state.Battlers[2];
                hidden.OnScreen = false;
                hidden.InFront = false;
                _state.Battlers[2] = hidden;
                _state.Update = 2;
                host.Fire(ModEvent.Update);

                Assert.That(FindWin("hp21"), Is.Null, "an off-screen or camera-hidden enemy closes its HP bar");
                Assert.That(FindWin("hp20"), Is.Not.Null, "the on-screen boss keeps its Overdrive bar");
            }
        }

        [Test]
        public void BattleInfoFieldsAddNoAllocationsWhenOnlyTheHeadsMove()
        {
            // review B272: a battler's table is rewritten each update its head moves on the screen; the API 11 fields
            // (statuses, limit_bar, limit, limit_max) must be written only when they change, so an API 11 mod costs
            // no more blocks a frame than an API 10 one (bundled encounters mod: +5 KB a frame before)
            int Blocks(int api)
            {
                string root = Path.Combine(_dir, "api" + api);
                Directory.CreateDirectory(root);
                string folder = Path.Combine(root, "probe");
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "mod.toml"), $"id = \"probe\"\nname = \"probe\"\nversion = \"1.0\"\napi = {api}\n");
                File.WriteAllText(Path.Combine(folder, "main.lua"), "ffxu.on('update', function() end)");
                _state.Battlers.Clear();
                _state.Battle = true;
                for (int i = 0; i < 4; i++)
                    _state.Battlers.Add(new ModBattler
                    {
                        Index = i < 2 ? i : 18 + i, Name = "b" + i, Enemy = i >= 2, Revealed = true, Hp = 100, MaxHp = 100,
                        HasStatusMask = true, StatusMask = Mask(BattleStatuses.BitProtect), Limit = 5, LimitMax = 20,
                        LimitBar = i == 3, OnScreen = true, InFront = true, X = 0.5f, Y = 0.5f,
                    });
                var host = new ModHost(_services, _state, _ => true, () => 0);
                host.LoadAll(root, null);
                Assert.That(host.Find("probe").Running, Is.True, host.Find("probe").Error);
                int frame = 0;
                void Move()
                {
                    for (int k = 0; k < 20; k++)
                    {
                        frame++;
                        for (int i = 0; i < _state.Battlers.Count; i++)
                        {
                            var b = _state.Battlers[i];
                            b.X = 0.25f + (frame % 97) * 0.005f;
                            b.Y = 0.25f + (frame % 89) * 0.005f;
                            _state.Battlers[i] = b;
                        }
                        _state.Update = frame;
                        host.Fire(ModEvent.Update);
                    }
                }
                Move(); // warm
                int blocks = Allocations.Least(Move);
                host.UnloadAll();
                return blocks;
            }
            int before = Blocks(ModManifest.CurrentApi - 1), now = Blocks(ModManifest.CurrentApi);
            Assert.That(before, Is.GreaterThan(0), "the older fields (x, y and the rest) still allocate when the heads move");
            Assert.That(now, Is.EqualTo(before), $"API {ModManifest.CurrentApi} allocates {now} blocks over 20 updates vs API {ModManifest.CurrentApi - 1}'s {before}");
        }

        private void WriteMod(string id, int api, string lua)
        {
            string folder = Path.Combine(_dir, id);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "mod.toml"),
                $"id = \"{id}\"\nname = \"{id}\"\nversion = \"1.0\"\napi = {api}\n");
            File.WriteAllText(Path.Combine(folder, "main.lua"), lua);
        }

        private sealed class FakeModServices : IModServices
        {
            private readonly Dictionary<string, List<string>> _logs = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            public List<string> Logs(string id) => _logs.TryGetValue(id, out var l) ? l : new List<string>();
            public void Log(string modId, string text, bool error)
            {
                if (!_logs.TryGetValue(modId, out var l)) _logs[modId] = l = new List<string>();
                l.Add(text);
            }
            public void SetPanel(string modId, string title, IReadOnlyList<string> lines) { }
            public void Toast(string modId, string text, bool error) { }
            public string RequestSpeed(double speed) => null;
            public string RequestPause(object owner, bool on) => null;
            public string RequestQuickSave() => null;
            public string BindKey(string modId, string modName, string name, string key, string label) => null;
            public void ReleaseKeys(string modId) { }
            public string ReadMonsterJson(int id) => null;
            public string RegisterFileOverride(string modId, string archivePath, string hostPath) => null;
            public bool ClearFileOverride(string modId, string archivePath) => false;
            public void ClearFileOverrides(string modId) { }
            public string ReadKernelJson(string table, int id, out string error) { error = "none"; return null; }
            public string ReadMessage(string document, string key, out string error) { error = "none"; return null; }
            public ModFireState ReadFireState() => default;
            public FFXU.Runtime.UI.Blitz.BlitzState ReadBlitzState() => null;
            public FFXU.Runtime.UI.FieldMenu.ExtraMenusState ReadExtraMenusState() => null;
            public string SetFireTuning(string modId, float? brightness, float? warmth, bool? weaponFire, bool? bladeFire = null, bool? gearFire = null, string bladeStyle = null) => null;
            public void ClearFireTuning(string modId) { }
            public int RegisterClipOverride(string modId, ModClipRequest request, out string error) { error = "none"; return 0; }
            public bool ClearClipOverride(string modId, int id) => false;
            public void ClearClipOverrides(string modId) { }
            public bool ReadRig(string model, out IReadOnlyList<string> bones, out IReadOnlyList<string> sockets, out string kind, out string error)
            { bones = null; sockets = null; kind = null; error = "none"; return false; }
            public bool ReadSocket(int slot, string name, out ModSocket frame, out string error)
            { frame = default; error = "none"; return false; }
        }
    }
}
