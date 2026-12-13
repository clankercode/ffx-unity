using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using T = FFXU.Runtime.UI.BattleMenuView;

namespace FFXU.Tests
{
    public sealed class BattleUiTests
    {
        // A battle view as the native library encodes it (native/include/ffx_unity_battle.h), with made-up names.
        private sealed class Recorded
        {
            public readonly List<(int Index, int Flags, int IconNumber, int Id, int Slot, int Tick, string Name)> Battlers = new();
            public readonly List<(int Actor, int Ticks)> Order = new(), Preview = new();
            public readonly List<(int Next, uint Ap, int Levels)> Growth = new();
            public bool InBattle = true, HasPreview;
            public int PreviewActor = 0xff, Rank = 3, Acting = 0xff, Overkills;
            public uint Targets, OverkillAp;
            public readonly List<(int Id, int Name, int InUse, int Character, int WornBy)> Gear = new();
            public readonly List<(int Actor, int Ticks)> Window = new();
            public readonly List<(int Id, int Usable, int Value)> Cells = new();
            public readonly HashSet<int> OverdriveCells = new();
            /// <summary>Lane B28: gear name records by cell (bit 31 set); with any, the cells are 12 bytes.</summary>
            public readonly Dictionary<int, uint> GearCells = new();
            public readonly Dictionary<int, (int Limit, int Max, int Left)> Limits = new();
            /// <summary>Lane B28: heads by battler index; with any, the records are 72 bytes (with the head fields).</summary>
            public readonly Dictionary<int, (float X, float Y, float Z, float Feet)> Heads = new();
            public bool ListOpen;
            public int Columns = 2, ListCursor, ListDepth = 1, ListWindow = 6, ListPage;
            public int Version = 3;
            /// <summary>
            /// Lane B80 (version 4): the gear comparison block: kind, flags (1 selected, 2 worn, 4 on the worn one) and
            /// the two pieces (id, kind, formula, name record, power, crit, slots, four abilities).
            /// </summary>
            public (int Kind, int Flags, int[] Selected, int[] Worn)? Compare;
            /// <summary>Lane B92 (version 5): game target lists and active-battle status bit.</summary>
            public bool HasTargetLists, BattleActive = true;
            public int TargetMode;
            public readonly List<uint> PartyTargets = new(), MonsterTargets = new();

            public byte[] Bytes()
            {
                var b = new List<byte>();
                void U16(int v) { b.Add((byte)v); b.Add((byte)(v >> 8)); }
                void U32(uint v) { U16((int)(v & 0xffff)); U16((int)(v >> 16)); }
                U32(0x56425846); U16(Version); U16(Version >= 5 ? 76 : Version >= 4 ? 72 : Version >= 3 ? 68 : Version >= 2 ? 52 : 48); U32(77);
                b.Add((byte)(InBattle ? 1 : 0)); b.Add((byte)(HasPreview ? 1 : 0)); b.Add((byte)PreviewActor); b.Add((byte)Rank);
                U32(Targets); U16(0x3000); b.Add((byte)Acting); b.Add(0);
                U32(0); U16(0xffff); b.Add((byte)Battlers.Count); b.Add(32);
                bool gear = Version >= 2;
                U16(Overkills); U16(gear ? Gear.Count : 0); U32(OverkillAp); b.Add((byte)(Heads.Count > 0 ? 72 : 56)); b.Add((byte)Growth.Count);
                b.Add(0); b.Add((byte)(gear ? 8 : 0)); U32(0);
                if (gear) { b.Add((byte)Window.Count); b.Add(0); U16(0); }
                bool hasList = Version >= 3;
                if (hasList)
                {
                    b.Add((byte)(ListOpen ? 1 : 0)); b.Add((byte)ListDepth); b.Add(0); b.Add((byte)ListWindow); b.Add(0); b.Add((byte)Columns); b.Add(4); b.Add(2);
                    U16(0); U16(ListCursor); U16(ListOpen ? Cells.Count : 0); b.Add((byte)(GearCells.Count > 0 ? 12 : 8)); b.Add((byte)ListPage);
                }
                if (Version >= 4) { b.Add((byte)(Compare != null ? 1 : 0)); b.Add(44); b.Add(20); b.Add(0); }
                if (Version >= 5)
                {
                    b.Add((byte)(HasTargetLists ? PartyTargets.Count : 0));
                    b.Add((byte)(HasTargetLists ? MonsterTargets.Count : 0));
                    b.Add((byte)TargetMode);
                    b.Add((byte)((HasTargetLists ? 1 : 0) | (BattleActive ? 2 : 0)));
                }
                foreach (var x in Battlers)
                {
                    int start = b.Count;
                    b.Add((byte)x.Index); b.Add((byte)x.Flags); b.Add(0x14); b.Add((byte)x.IconNumber);
                    U16(x.Id); U16(x.Slot); b.Add(0); b.Add((byte)x.Name.Length); b.Add((byte)x.Tick); b.Add(0);
                    foreach (char c in x.Name) b.Add((byte)c);
                    while (b.Count < start + 52) b.Add(0);
                    var lim = Limits.TryGetValue(x.Index, out var l) ? l : (0, 0, 0);
                    b.Add((byte)lim.Item1); b.Add((byte)lim.Item2); b.Add((byte)lim.Item3);
                    if (Heads.Count > 0)
                    {
                        bool has = Heads.TryGetValue(x.Index, out var h);
                        b.Add((byte)(has ? 1 : 0));
                        foreach (float f in new[] { h.X, h.Y, h.Z, h.Feet }) b.AddRange(BitConverter.GetBytes(f));
                    }
                    while (b.Count < start + (Heads.Count > 0 ? 72 : 56)) b.Add(0);
                }
                foreach (var list in new[] { Order, HasPreview ? Preview : Order })
                    for (int k = 0; k < 32; k++)
                    {
                        var t = k < list.Count ? list[k] : (0xff, 0);
                        b.Add((byte)t.Item1); b.Add(0); U16(t.Item2);
                    }
                foreach (var g in Growth) { U32((uint)g.Next); U32(g.Ap); b.Add((byte)g.Levels); b.Add(0); U16(0); }
                if (gear) foreach (var t in Window) { b.Add((byte)t.Actor); b.Add(0); U16(t.Ticks); }
                if (gear)
                    foreach (var g in Gear)
                    {
                        U16(g.Id); U16(g.Name); b.Add((byte)g.InUse); b.Add(0); b.Add((byte)g.Character); b.Add((byte)g.WornBy);
                    }
                if (hasList && ListOpen)
                    for (int k = 0; k < Cells.Count; k++)
                    {
                        var c = Cells[k];
                        U16(c.Id); b.Add((byte)(sbyte)c.Usable);
                        b.Add((byte)((c.Value >= 0 ? 1 : 0) | (OverdriveCells.Contains(k) ? 2 : 0))); U32((uint)Math.Max(0, c.Value));
                        if (GearCells.Count > 0) U32(GearCells.TryGetValue(k, out var g) ? g : 0);
                    }
                if (Version >= 4 && Compare is { } cmp)
                {
                    b.Add((byte)cmp.Kind); b.Add((byte)cmp.Flags); U16(0);
                    foreach (var p in new[] { cmp.Selected, cmp.Worn })
                    {
                        // id, kind, formula, name record, power, crit, slots, abilities x4
                        U16(p[0]); b.Add((byte)p[1]); b.Add((byte)p[2]); U32((uint)p[3]);
                        b.Add((byte)p[4]); b.Add((byte)p[5]); b.Add((byte)p[6]); b.Add(0);
                        for (int i = 0; i < 4; i++) U16(p[7 + i]);
                    }
                }
                if (Version >= 5 && HasTargetLists)
                {
                    foreach (uint m in PartyTargets) U32(m);
                    foreach (uint m in MonsterTargets) U32(m);
                }
                return b.ToArray();
            }
        }

        // Two party members against two fiends of one kind, as --battle=3,0,0 starts.
        private static Recorded Battle()
        {
            var r = new Recorded();
            r.Battlers.Add((0, 0x11, 0, 0, 0, 14, "Hero"));
            r.Battlers.Add((4, 0x11, 0, 4, 1, 15, "Mage"));
            r.Battlers.Add((20, 0x11, 0, 0x1046, 5, 13, "Fish"));
            r.Battlers.Add((21, 0x11, 1, 0x1046, 6, 15, "Fish"));
            r.Order.AddRange(new[] { (0, 0), (4, 2), (21, 4), (20, 38), (0, 42), (4, 47), (21, 49), (20, 77), (0, 84) });
            r.Growth.Add((340, 84u, 2));
            return r;
        }

        private static BattleView Parse(Recorded r)
        {
            var bytes = r.Bytes();
            var view = new BattleView();
            Assert.That(view.Parse(bytes, bytes.Length), Is.True);
            return view;
        }

        [Test]
        public void AFiendsHeadPointIsReadAndAnOlderRecordHasNone()
        {
            var old = Parse(Battle());
            for (int i = 0; i < old.BattlerCount; i++) Assert.That(old.Battlers[i].HasHead, Is.False, "a 56-byte record has no head");
            var r = Battle();
            r.Heads[20] = (1.5f, -80f, 40f, -30f);
            var v = Parse(r);
            var fish = v.Find(20)!;
            Assert.That(fish.HasHead, Is.True);
            Assert.That((fish.HeadX, fish.HeadY, fish.HeadZ), Is.EqualTo((1.5f, -80f, 40f)));
            Assert.That(fish.Feet, Is.EqualTo(-30f));
            Assert.That(v.Find(21)!.HasHead, Is.False, "the other fish's model gave none");
            // the fields after it are where they were
            Assert.That(v.TurnCount, Is.EqualTo(32));
            Assert.That(v.Order[2].Actor, Is.EqualTo(21));
            Assert.That(v.Growth[0].NextAp, Is.EqualTo(340));
        }

        [Test]
        public void AFiendIsFramedOnItsHeadNotAllOfIt()
        {
            // a long fiend: 14 high, 30 long, its head at one end, 13 up
            var box = new UnityEngine.Bounds(new UnityEngine.Vector3(0, 7, 0), new UnityEngine.Vector3(30, 14, 12));
            var head = new UnityEngine.Vector3(13, 13, 0);
            var feet = new UnityEngine.Vector3(13, 0, 0);
            Assert.That(BattlePortraits.HeadFrame(head, feet, box, out var centre, out float radius), Is.True);
            float whole = .30f * box.size.magnitude;
            Assert.That(radius, Is.LessThan(.6f * whole), "much closer than all of it");
            Assert.That(radius, Is.GreaterThan(BattlePortraits.HeadMinShare * whole), "the height decides, not the floor");
            Assert.That(radius, Is.EqualTo(BattlePortraits.HeadRadius * 13).Within(1e-4f));
            Assert.That(UnityEngine.Vector3.Distance(centre, head), Is.LessThan(radius), "the head is in the picture");
            Assert.That(centre.y, Is.LessThan(head.y), "centred a little below the head");
            // a tall thin one: never wider than all of it
            var tall = new UnityEngine.Bounds(new UnityEngine.Vector3(0, 20, 0), new UnityEngine.Vector3(2, 40, 2));
            Assert.That(BattlePortraits.HeadFrame(new UnityEngine.Vector3(0, 40, 0), UnityEngine.Vector3.zero, tall, out _, out radius), Is.True);
            Assert.That(radius, Is.LessThanOrEqualTo(.30f * tall.size.magnitude + 1e-4f));
            // a tall one was framed on its head and shoulders (radius .30 of its height): never wider than that
            var standing = new UnityEngine.Bounds(new UnityEngine.Vector3(0, 10, 0), new UnityEngine.Vector3(12, 20, 12));
            Assert.That(BattlePortraits.HeadFrame(new UnityEngine.Vector3(0, 19, 0), UnityEngine.Vector3.zero, standing, out centre, out radius), Is.True);
            Assert.That(radius, Is.EqualTo(UnityEngine.Mathf.Max(.30f * 20, .50f * 12)).Within(1e-4f), "no wider than its head and shoulders");
            Assert.That(UnityEngine.Vector3.Distance(centre, new UnityEngine.Vector3(0, 19, 0)), Is.LessThan(radius), "the head is in the picture");
            // a flat one whose head is near its feet (a shell): never tighter than its share of all of it
            Assert.That(BattlePortraits.HeadFrame(new UnityEngine.Vector3(13, .5f, 0), feet, box, out _, out radius), Is.True);
            Assert.That(radius, Is.EqualTo(BattlePortraits.HeadMinShare * whole).Within(1e-4f));
            // a point far from the meshes, or no height: framed as before
            Assert.That(BattlePortraits.HeadFrame(new UnityEngine.Vector3(200, 9, 0), feet, box, out _, out _), Is.False);
            Assert.That(BattlePortraits.HeadFrame(head, head, box, out _, out _), Is.False);
            Assert.That(BattlePortraits.HeadFrame(new UnityEngine.Vector3(float.NaN, 0, 0), feet, box, out _, out _), Is.False);
        }

        private static UnityEngine.Vector3[] Corners(UnityEngine.Vector3 min, UnityEngine.Vector3 max)
        {
            var c = new UnityEngine.Vector3[8];
            for (int k = 0; k < 8; k++) c[k] = new UnityEngine.Vector3((k & 1) == 0 ? min.x : max.x, (k & 2) == 0 ? min.y : max.y, (k & 4) == 0 ? min.z : max.z);
            return c;
        }

        [Test]
        public void AFiendsBackdropIsDarkAndTurnedAwayFromItsColours()
        {
            // Klikk's mean colour as read on test-box (display values), a pale fiend, a grey one, and a saturated green one
            var fiends = new[] { new UnityEngine.Color(.27f, .20f, .20f), new UnityEngine.Color(.80f, .75f, .60f), new UnityEngine.Color(.40f, .40f, .40f), new UnityEngine.Color(.15f, .50f, .10f) };
            foreach (var fiend in fiends)
            {
                var back = BattlePortraits.Contrast(fiend.linear).gamma;
                UnityEngine.Color.RGBToHSV(fiend, out float fh, out float fs, out float fv);
                UnityEngine.Color.RGBToHSV(back, out float bh, out float bs, out float bv);
                Assert.That(back.a, Is.EqualTo(1).Within(1e-5f));
                Assert.That(bv, Is.LessThanOrEqualTo(.31f), $"{fiend}: the backdrop is dark ({back})");
                if (fs >= .12f)
                {
                    float apart = UnityEngine.Mathf.Abs(UnityEngine.Mathf.DeltaAngle(fh * 360, bh * 360));
                    Assert.That(apart, Is.GreaterThan(150), $"{fiend}: the backdrop's hue is turned away ({back})");
                }
                // a pale fiend has the darkest ground; a dark one a lighter one, still darker than the fiend's middle tones
                if (fv > .7f) Assert.That(bv, Is.LessThanOrEqualTo(.13f));
            }
        }

        [Test]
        public void AFiendIsFramedOnThePartItsHeadPointsBoneMoves()
        {
            // a wolf (Dingo's sizes, its bind pose): 7.5 wide, 11.4 high, 20.8 long; its head 3.1 by 4.3 by 3.0 at the front
            var body = new UnityEngine.Bounds(new UnityEngine.Vector3(0, 1.3f, -1.1f), new UnityEngine.Vector3(7.5f, 11.4f, 20.8f));
            var head = Corners(new UnityEngine.Vector3(-1.57f, -3.52f, -11.49f), new UnityEngine.Vector3(1.57f, .81f, -8.52f));
            Assert.That(BattlePortraits.FaceFrame(head, head[7], body, out var centre, out float radius), Is.True);
            foreach (var corner in head)
                Assert.That(UnityEngine.Vector3.Distance(corner, centre), Is.LessThanOrEqualTo(radius + 1e-4f), "all of the head is in the picture");
            Assert.That(centre.z, Is.LessThan(-9.5f), "centred on the head, not on the back of the skull");
            float whole = .30f * body.size.magnitude;
            Assert.That(radius, Is.LessThan(.6f * whole), "closer than all of it");
            // a small head on a big body (a bird's, an aeon's): seen with its neck, at least its share of all of it
            var aeon = new UnityEngine.Bounds(UnityEngine.Vector3.zero, new UnityEngine.Vector3(15, 12.8f, 7.3f));
            var small = Corners(new UnityEngine.Vector3(-.5f, -3.7f, -.7f), new UnityEngine.Vector3(.5f, -2.6f, .3f));
            Assert.That(BattlePortraits.FaceFrame(small, small[0], aeon, out centre, out radius), Is.True);
            Assert.That(radius, Is.EqualTo(BattlePortraits.FaceMinShare * .30f * aeon.size.magnitude).Within(1e-4f));
            Assert.That(centre, Is.EqualTo(new UnityEngine.Vector3(0, -3.15f, -.2f)).Using(UnityEngine.TestTools.Utils.Vector3EqualityComparer.Instance));
            // a part as big as all of it (a plant whose bulb is most of it): never wider than all of it
            var plant = new UnityEngine.Bounds(new UnityEngine.Vector3(0, -37, -2), new UnityEngine.Vector3(220, 112, 59));
            var bulb = Corners(new UnityEngine.Vector3(-110, -93, -31), new UnityEngine.Vector3(110, 13, 21));
            Assert.That(BattlePortraits.FaceFrame(bulb, bulb[0], plant, out _, out radius), Is.True);
            Assert.That(radius, Is.LessThanOrEqualTo(.30f * plant.size.magnitude + 1e-4f));
            // a head point off its part (Ixion's, at the tip of its mane): the picture holds both
            var mane = Corners(new UnityEngine.Vector3(-2, 0, 0), new UnityEngine.Vector3(2, 2, 2));
            var tip = new UnityEngine.Vector3(0, 1, 9);
            Assert.That(BattlePortraits.FaceFrame(mane, tip, body, out centre, out radius), Is.True);
            Assert.That(UnityEngine.Vector3.Distance(tip, centre), Is.LessThanOrEqualTo(radius + 1e-4f), "the head point is in the picture");
            foreach (var corner in mane)
                Assert.That(UnityEngine.Vector3.Distance(corner, centre), Is.LessThanOrEqualTo(radius + 1e-4f), "and all of the part");
            // a part away from the body (a bad read) or of no size: not used
            var far = Corners(new UnityEngine.Vector3(200, 0, 0), new UnityEngine.Vector3(201, 1, 1));
            Assert.That(BattlePortraits.FaceFrame(far, far[0], body, out _, out _), Is.False);
            var dot = Corners(UnityEngine.Vector3.one, UnityEngine.Vector3.one);
            Assert.That(BattlePortraits.FaceFrame(dot, dot[0], body, out _, out _), Is.False);
        }

        [Test]
        public void ASummonListsRowsAreBattlersNotKernelIds()
        {
            // Yuna's Summon and Grand Summon lists hold battler indices: 8 Valefor, 9 Ifrit, 10 Ixion
            Assert.That(FFXU.Runtime.UI.BattleMenuView.IsBattler(8), Is.True);
            Assert.That(FFXU.Runtime.UI.BattleMenuView.IsBattler(0x0a), Is.True);
            // items (0x2xxx), commands (0x3xxx), monster abilities, the empty cell: kernel ids
            Assert.That(FFXU.Runtime.UI.BattleMenuView.IsBattler(0x2000), Is.False);
            Assert.That(FFXU.Runtime.UI.BattleMenuView.IsBattler(0x3118), Is.False);
            Assert.That(FFXU.Runtime.UI.BattleMenuView.IsBattler(0xff), Is.False);
            Assert.That(FFXU.Runtime.UI.BattleMenuView.IsBattler(20), Is.False, "a monster is never in a list");
        }

        [Test]
        public void TheViewDecodesBattlersNamesAndTurns()
        {
            var v = Parse(Battle());
            Assert.That(v.InBattle && !v.HasPreview);
            Assert.That(v.Update, Is.EqualTo(77u));
            Assert.That(v.BattlerCount, Is.EqualTo(4));
            var fish = v.Find(21);
            Assert.That(fish, Is.Not.Null);
            Assert.That(System.Text.Encoding.ASCII.GetString(fish.Name, 0, fish.NameLength), Is.EqualTo("Fish"));
            Assert.That((fish.Slot, fish.IconNumber, fish.Tick, fish.Monster, fish.InOrder, fish.Dead), Is.EqualTo((6, 1, 15, true, true, false)));
            Assert.That((v.Order[2].Actor, v.Order[2].Ticks), Is.EqualTo((21, 4)));
            Assert.That(v.Order[9].Actor, Is.EqualTo(BattleView.NoActor));
            Assert.That((v.Growth[0].NextAp, v.Growth[0].Ap, v.Growth[0].Levels), Is.EqualTo((340, 84u, 2)));
        }

        [Test]
        public void TheExchangesGearRowsAreDecodedAndAnOlderViewHasNone()
        {
            var r = Battle();
            r.Gear.Add((0x5002, 0x1234, 1, 1, 1));
            r.Gear.Add((0x5000, 0x0040, 1, 3, 0xff));
            r.Gear.Add((0x5005, 0, 0, 0, 0xff));
            r.Window.AddRange(new[] { (0, 0), (20, 38), (4, 47) });
            var v = Parse(r);
            Assert.That(v.WindowCount, Is.EqualTo(3), "the game's own window rows come before the gear");
            Assert.That((v.Window[1].Actor, v.Window[1].Ticks), Is.EqualTo((20, 38)));
            Assert.That(v.GearCount, Is.EqualTo(3));
            Assert.That((v.Gear[0].Id, v.Gear[0].NameRecord, v.Gear[0].Character, v.Gear[0].Worn), Is.EqualTo((0x5002, 0x1234, 1, true)));
            Assert.That((v.Gear[1].InUse, v.Gear[1].Worn), Is.EqualTo((true, false)), "held, nobody wears it");
            Assert.That((v.Gear[2].InUse, v.Gear[2].Worn), Is.EqualTo((false, false)), "a free slot");
            // a row cut off is refused, not read past the end
            var bytes = r.Bytes();
            Assert.That(new BattleView().Parse(bytes, bytes.Length - 1), Is.False);
            r.Version = 1;
            var old = Parse(r);
            Assert.That((old.GearCount, old.WindowCount), Is.EqualTo((0, 0)), "the first version of the view");
            // a view that had rows forgets them
            var again = new BattleView();
            r.Version = 2; bytes = r.Bytes();
            Assert.That(again.Parse(bytes, bytes.Length) && again.GearCount == 3);
            r.Gear.Clear(); bytes = r.Bytes();
            Assert.That(again.Parse(bytes, bytes.Length) && again.GearCount == 0);
        }

        [Test]
        public void ATruncatedOrForeignViewIsRefused()
        {
            var bytes = Battle().Bytes();
            var view = new BattleView();
            Assert.That(view.Parse(bytes, bytes.Length - 1), Is.False);
            Assert.That(view.InBattle, Is.False);
            bytes[0] ^= 1;
            Assert.That(view.Parse(bytes, bytes.Length), Is.False);
            Assert.That(view.Parse(Array.Empty<byte>(), 0), Is.False);
        }

        [Test]
        public void TheBarListsTheNextTurnsWithTheirTicks()
        {
            var model = new CtbModel();
            model.Build(Parse(Battle()), 0, 6);
            Assert.That(model.Count, Is.EqualTo(6));
            Assert.That(model.Previewing, Is.False);
            var rows = model.Rows;
            Assert.That((rows[0].Actor, rows[0].Ticks, rows[0].Current), Is.EqualTo((0, 0, true)));
            Assert.That((rows[3].Actor, rows[3].Ticks, rows[3].Current, rows[3].Occurrence), Is.EqualTo((20, 38, false, 0)));
            Assert.That((rows[4].Actor, rows[4].Occurrence), Is.EqualTo((0, 1)), "a second turn of one actor is its own row");
            Assert.That(rows[4].Key, Is.Not.EqualTo(rows[0].Key));
            Assert.That(rows[4].Landing || rows[4].Target || rows[4].Moved != 0, Is.False);
        }

        [Test]
        public void TheBarsBandsAreTheGamesTwentyTicks()
        {
            Assert.That(CtbModel.Shift(0), Is.EqualTo(0f));
            Assert.That(CtbModel.Shift(10), Is.EqualTo(.5f));
            Assert.That(CtbModel.Shift(38), Is.EqualTo(1f), "the icon stops after the first band");
            Assert.That(CtbModel.BandFill(38, 1), Is.EqualTo(.9f).Within(1e-6));
            Assert.That(CtbModel.BandFill(38, 2), Is.EqualTo(0f));
            Assert.That(CtbModel.BandFill(77, 2), Is.EqualTo(1f));
        }

        [Test]
        public void ChoosingACommandShowsWhereTheActorLandsAndWhoIsDelayed()
        {
            var r = Battle();
            // a slow, delaying action on fiend 21: the chooser's next turn comes later, the target's too
            r.HasPreview = true; r.PreviewActor = 0; r.Rank = 5; r.Targets = 1u << 21;
            r.Preview.AddRange(new[] { (0, 0), (4, 2), (20, 38), (21, 40), (4, 47), (0, 70), (20, 77), (21, 85) });
            var model = new CtbModel();
            model.Build(Parse(r), r.Targets, 8);
            Assert.That(model.Previewing && model.Chooser == 0);
            var rows = model.Rows;
            Assert.That(rows[0].Current && !rows[0].Landing);
            Assert.That((rows[5].Actor, rows[5].Landing, rows[5].Moved, rows[5].TicksChanged), Is.EqualTo((0, true, -1, 28)),
                "the chooser's next turn: one place later, 28 ticks more");
            Assert.That((rows[3].Actor, rows[3].Target, rows[3].Moved, rows[3].TicksChanged), Is.EqualTo((21, true, -1, 36)));
            Assert.That((rows[2].Actor, rows[2].Target, rows[2].Moved), Is.EqualTo((20, false, 1)), "the other fiend moves up");
            Assert.That(rows[7].Target, Is.True, "every turn of a target is marked");
            Assert.That((rows[1].Moved, rows[1].TicksChanged), Is.EqualTo((0, 0)));
        }

        [Test]
        public void TheActorOfARunningCommandStaysOnTop()
        {
            // actor 0 attacks: the game's list has moved on to the turns after this one
            var r = Battle();
            r.Acting = 0;
            r.Order.Clear();
            r.Order.AddRange(new[] { (4, 2), (21, 4), (20, 38), (0, 42), (4, 47) });
            var model = new CtbModel();
            model.Build(Parse(r), 1u << 20, 5);
            var rows = model.Rows;
            Assert.That(model.Count, Is.EqualTo(5), "the turn being taken counts as a row");
            Assert.That((rows[0].Actor, rows[0].Acting, rows[0].Current, rows[0].Ticks, rows[0].Occurrence), Is.EqualTo((0, true, true, 0, 0)));
            Assert.That((rows[1].Actor, rows[1].Current, rows[1].Acting), Is.EqualTo((4, false, false)));
            Assert.That((rows[4].Actor, rows[4].Occurrence, rows[4].Ticks), Is.EqualTo((0, 1, 42)),
                "its next turn keeps the row it had while the command was chosen");
            Assert.That(rows[3].Target, Is.True);

            // the game keeps the command set while it runs: its list is shown, but nothing is marked as changing
            r.HasPreview = true; r.PreviewActor = 0;
            r.Preview.AddRange(new[] { (4, 0), (21, 2), (0, 40), (4, 45) });
            model.Build(Parse(r), 0, 5);
            Assert.That(model.Previewing, Is.False);
            Assert.That((rows[0].Actor, rows[0].Acting, rows[1].Actor, rows[1].Ticks), Is.EqualTo((0, true, 4, 0)));
            Assert.That((rows[3].Actor, rows[3].Ticks, rows[3].Landing, rows[3].TicksChanged, rows[3].Moved), Is.EqualTo((0, 40, false, 0, 0)));
            r.HasPreview = false; r.Preview.Clear();

            // its turn again at once (the list starts with it at no ticks): no second row for it
            r.Order.Insert(0, (0, 0));
            model.Build(Parse(r), 0, 5);
            Assert.That((model.Rows[0].Actor, model.Rows[0].Acting, model.Rows[0].Current, model.Rows[1].Actor), Is.EqualTo((0, false, true, 4)));
            r.InBattle = false;
            model.Build(Parse(r), 0, 5);
            Assert.That(model.Count, Is.Zero);
        }

        [Test]
        public void FiendsOfOneNameGetLettersInTheGamesOrderAndKeepThem()
        {
            var letters = new FiendLetters();
            Assert.That(letters.See(0, "Hero", 0), Is.False);
            Assert.That(letters.Of(0), Is.EqualTo(-1), "party members get none");
            Assert.That(letters.See(21, "Fish", 1), Is.False);
            Assert.That(letters.Of(21), Is.EqualTo(-1), "a single fiend gets none");
            Assert.That(letters.See(20, "Fish", 0), Is.True);
            Assert.That((letters.Of(20), letters.Of(21)), Is.EqualTo((0, 1)), "the game's number orders them, not the slot seen first");
            Assert.That(letters.See(22, "Bird", 2), Is.False);
            Assert.That(letters.Of(22), Is.EqualTo(-1));
            Assert.That(letters.See(23, "Fish", 3), Is.True);
            Assert.That((letters.Of(20), letters.Of(21), letters.Of(23)), Is.EqualTo((0, 1, 2)), "a late arrival takes the next letter");
            Assert.That(letters.See(20, "Fish", 0), Is.False, "nothing changes while it stays");
            Assert.That((FiendLetters.Suffix(-1), FiendLetters.Suffix(0), FiendLetters.Suffix(2)), Is.EqualTo(("", " A", " C")));
            letters.Reset();
            Assert.That(letters.Of(20), Is.EqualTo(-1));
        }

        private static BattleEnd Results(uint gilWon, uint gilLeft, params (int Character, uint Ap, int Flash)[] rows)
        {
            var e = new BattleEnd { Open = true, GilWon = gilWon, GilLeft = gilLeft, GilStep = 7, Ap = new byte[4 * 18] };
            foreach (var (character, ap, flash) in rows)
            {
                BitConverter.GetBytes(ap).CopyTo(e.Ap, 4 * character);
                e.Rows.Add(new BattleEndRow { Character = (short)character, Kind = 2, InParty = true, Flash = (short)flash });
            }
            e.Rows.Add(new BattleEndRow { Character = 5, Kind = 0 });
            return e;
        }

        [Test]
        public void TheResultsKeepWhatWasEarnedWhileTheGameCountsItDown()
        {
            var r = Battle();
            r.Overkills = 1; r.OverkillAp = 3;
            var model = new ResultsModel();
            model.Battle(Parse(r));
            r.InBattle = false; r.Overkills = 0; r.OverkillAp = 0;
            var v = Parse(r);
            model.Battle(v);
            model.Update(Results(50, 50, (0, 120, 0), (4, 60, 0)), v);
            Assert.That(model.Open && model.Count == 2 && !model.ApDone && !model.Done);
            Assert.That((model.Overkills, model.OverkillAp), Is.EqualTo((1, 3u)), "overkills outlive the battle's own state");
            Assert.That((model.Members[0].Earned, model.Members[0].Counted, model.Members[0].Progress), Is.EqualTo((120u, 0u, 0f)));
            Assert.That(model.Members[0].Fill, Is.EqualTo(84f / 340).Within(1e-6));
            Assert.That(model.Members[0].ToNext, Is.EqualTo(256));

            // half counted: the level bar has moved on, a level was gained
            r.Growth[0] = (410, 30u, 3);
            v = Parse(r);
            model.Update(Results(50, 50, (0, 60, 12), (4, 0, 0)), v);
            var hero = model.Members[0];
            Assert.That((hero.Earned, hero.Left, hero.Counted, hero.Progress), Is.EqualTo((120u, 60u, 60u, .5f)));
            Assert.That((hero.LevelsGained, hero.LevelUp, hero.Levels), Is.EqualTo((1, true, 3)));
            Assert.That((model.Members[1].Earned, model.Members[1].Progress), Is.EqualTo((60u, 1f)));

            // the count over (or skipped): the amounts stay
            model.Update(Results(50, 20, (0, 0, 0), (4, 0, 0)), v);
            Assert.That(model.ApDone && !model.Done);
            Assert.That((model.GilCounted, model.GilProgress), Is.EqualTo((30u, .6f)));
            model.Update(Results(50, 0, (0, 0, 0), (4, 0, 0)), v);
            Assert.That(model.Done);
            Assert.That((model.Members[0].Earned, model.Members[1].Earned, model.GilWon, model.GilCounted), Is.EqualTo((120u, 60u, 50u, 50u)));

            // the game takes its rows away for the spoils: what each character earned stays on screen
            var spoils = Results(50, 0, (0, 0, 0), (4, 0, 0));
            foreach (var row in spoils.Rows) row.Kind = 0;
            model.Update(spoils, v);
            Assert.That(model.Count, Is.EqualTo(2));
            Assert.That((model.Members[0].Character, model.Members[0].Earned, model.Members[1].Character, model.Members[1].Earned),
                Is.EqualTo((0, 120u, 4, 60u)));

            // closed and opened again: a new battle's results start clean
            model.Update(new BattleEnd(), v);
            Assert.That(model.Open, Is.False);
            model.Battle(v);
            model.Update(Results(5, 5, (0, 3, 0)), v);
            Assert.That((model.Members[0].Earned, model.Members[0].LevelsGained, model.Overkills), Is.EqualTo((3u, 0, 0)));
        }

        [Test]
        public void ALongListShowsAWindowThatScrollsOnlyWhenTheCursorLeavesIt()
        {
            Assert.That(ListWindow.Top(0, 2, 3, 8), Is.EqualTo(0), "a short list is shown whole");
            Assert.That(ListWindow.Top(0, 7, 20, 8), Is.EqualTo(0), "the last row of the window is still inside it");
            Assert.That(ListWindow.Top(0, 8, 20, 8), Is.EqualTo(1), "one past the end scrolls one row");
            Assert.That(ListWindow.Top(5, 9, 20, 8), Is.EqualTo(5), "moving inside the window scrolls nothing");
            Assert.That(ListWindow.Top(5, 3, 20, 8), Is.EqualTo(3), "above the window: the cursor's row comes first");
            Assert.That(ListWindow.Top(12, 19, 20, 8), Is.EqualTo(12), "the list's end");
            Assert.That(ListWindow.Top(12, -1, 14, 8), Is.EqualTo(6), "a list that got shorter, with no cursor: the window moves up to its end");
            Assert.That(ListWindow.Top(4, 0, 0, 8), Is.EqualTo(0), "an empty list");
        }

        [Test]
        public void ACharacterWithNothingToGainReadsAsFull()
        {
            var v = Parse(Battle());
            var model = new ResultsModel();
            model.Update(Results(0, 0, (4, 0, 0)), v);
            var m = model.Members[0];
            Assert.That((m.Progress, m.Fill, m.ToNext), Is.EqualTo((1f, 1f, 0L)), "no growth record: the bar is full, nothing to count");
            Assert.That(model.GilProgress, Is.EqualTo(1f));
            Assert.That(model.Done);
        }

        [Test]
        public void TheOpenListIsDecodedWithItsColumnsCellsAndCounts()
        {
            var r = Battle();
            r.ListOpen = true; r.ListCursor = 3;
            r.Cells.Add((0x2000, 6, 12)); r.Cells.Add((0x2001, 6, 3)); r.Cells.Add((0xff, -4, -1)); r.Cells.Add((0x3005, -1, -1));
            r.Gear.Add((0x5002, 0x1234, 1, 1, 1));
            var v = Parse(r);
            var l = v.List;
            Assert.That((l.Open, l.Depth, l.Columns, l.Cursor, l.Count, l.ValuePart, l.Window), Is.EqualTo((true, 1, 2, 3, 4, 2, 6)));
            Assert.That((l.Cells[0].Id, l.Cells[0].HasValue, l.Cells[0].Value, l.Cells[0].Blank, l.Cells[0].Locked), Is.EqualTo((0x2000, true, 12u, false, false)));
            Assert.That((l.Cells[2].Blank, l.Cells[2].HasValue), Is.EqualTo((true, false)), "the game's empty cell");
            Assert.That((l.Cells[3].Locked, l.Cells[3].Blank), Is.EqualTo((true, false)), "a command the game greys");
            Assert.That(v.GearCount, Is.EqualTo(1), "the cells come after the gear");
            // cut off inside the cells: refused
            var bytes = r.Bytes();
            Assert.That(new BattleView().Parse(bytes, bytes.Length - 1), Is.False);
            // closed, and an older view: no list
            r.ListOpen = false;
            Assert.That(Parse(r).List.Open, Is.False);
            r.ListOpen = true; r.Version = 2;
            Assert.That(Parse(r).List.Open, Is.False);
        }

        [Test]
        public void AGearListsCellsCarryTheirEquipmentRecordsName()
        {
            // the Weapon list (window 7) holds 0x5000 + the equipment slot, not a kernel id: the view carries each
            // piece's name record (name | character << 16 | kana << 24, bit 31 = gear), which names the row
            var r = Battle();
            r.ListOpen = true; r.ListDepth = 2; r.ListWindow = 7;
            r.Cells.Add((0x5002, 6, -1)); r.Cells.Add((0x5000, 6, -1)); r.Cells.Add((0xff, -4, -1));
            r.GearCells[0] = 0x1234u | 1u << 16 | 1u << 24 | 1u << 31;
            r.GearCells[1] = 0x0040u | 3u << 16 | 1u << 31;
            var l = Parse(r).List;
            Assert.That((l.Window, l.Count), Is.EqualTo((7, 3)));
            Assert.That(l.Cells[0].Gear, Is.EqualTo(0x1234L | 1L << 16 | 1L << 24));
            Assert.That(l.Cells[1].Gear, Is.EqualTo(0x0040L | 3L << 16));
            Assert.That(l.Cells[2].Gear, Is.EqualTo(-1L), "the empty cell is no gear");
            // an older view (8-byte cells): no records, every cell named by its id as before
            r.GearCells.Clear();
            Assert.That(Parse(r).List.Cells[0].Gear, Is.EqualTo(-1L));
        }

        [Test]
        public void TheGearComparisonIsDecodedFromAVersionFourView()
        {
            // lane B80: a Weapon list open with its cursor on a piece; the block after the cells carries it and the
            // piece the character wears
            var r = Battle();
            r.Version = 4;
            r.ListOpen = true; r.ListDepth = 2; r.ListWindow = 7; r.ListCursor = 1;
            r.Cells.Add((0x5003, 6, -1)); r.Cells.Add((0x5005, 6, -1));
            r.GearCells[0] = 0x0011u | 1u << 31; r.GearCells[1] = 0x0022u | 1u << 31;
            r.Compare = (0, 3,
                new[] { 0x5005, 0, 0x0b, unchecked((int)(0x0022u | 1u << 31)), 20, 6, 4, 0x8002, 0x8007, 0x8009, 0xff },
                new[] { 0x5003, 0, 1, unchecked((int)(0x0011u | 1u << 31)), 16, 3, 2, 0x8001, 0x8002, 0xff, 0xff });
            var v = Parse(r);
            var c = v.Compare;
            Assert.That((c.Open, c.Kind, c.HasSelected, c.HasWorn, c.OnWorn), Is.EqualTo((true, 0, true, true, false)));
            Assert.That((c.Selected.Id, c.Selected.Formula, c.Selected.Power, c.Selected.Crit, c.Selected.Slots), Is.EqualTo((0x5005, 0x0b, 20, 6, 4)));
            Assert.That(c.Selected.Name, Is.EqualTo(0x0022L));
            Assert.That(c.Selected.Abilities, Is.EqualTo(new[] { 0x8002, 0x8007, 0x8009, 0xff }));
            Assert.That((c.Worn.Id, c.Worn.Power, c.Worn.Abilities[0]), Is.EqualTo((0x5003, 16, 0x8001)));
            Assert.That(v.List.Count, Is.EqualTo(2), "the cells come before the block");
            // cut off inside the block: refused
            var bytes = r.Bytes();
            Assert.That(new BattleView().Parse(bytes, bytes.Length - 1), Is.False);
            // the armour list with the cursor on the piece worn
            r.Compare = (1, 7, new[] { 0x5009, 1, 0, 0, 0, 1, 1, 0x8010, 0xff, 0xff, 0xff }, new[] { 0x5009, 1, 0, 0, 0, 1, 1, 0x8010, 0xff, 0xff, 0xff });
            c = Parse(r).Compare;
            Assert.That((c.Kind, c.OnWorn, c.Selected.Name), Is.EqualTo((1, true, -1L)), "no name record (bit 31 clear): none");
            // no block (another list), and a version 3 view: no comparison
            r.Compare = null;
            Assert.That(Parse(r).Compare.Open, Is.False);
            r.Version = 3;
            Assert.That(Parse(r).Compare.Open, Is.False);
        }

        [Test]
        public void ThePageTabLitIsTheGamesOwnPage()
        {
            // the page byte is level 1's window kind: the left page 0xc, the right page 0xd, else a main page list
            Assert.That(T.TabFor(0, 0), Is.EqualTo(T.PageTab.Main), "level 0 is the main page");
            Assert.That(T.TabFor(0, 0xc), Is.EqualTo(T.PageTab.Main), "a stale byte at level 0 is still the main page");
            Assert.That(T.TabFor(1, 0xc), Is.EqualTo(T.PageTab.Left));
            Assert.That(T.TabFor(1, 0xd), Is.EqualTo(T.PageTab.Right));
            Assert.That(T.TabFor(2, 0xd), Is.EqualTo(T.PageTab.Right), "the Weapon list under the right page");
            Assert.That(T.TabFor(2, 0xc), Is.EqualTo(T.PageTab.Left), "a list under the left page (Mix, Grand Summon)");
            Assert.That(T.TabFor(1, 6), Is.EqualTo(T.PageTab.Main), "Item, Magic... are the main page's own lists");
            Assert.That(T.TabFor(-1, 0), Is.EqualTo(T.PageTab.None), "no window");
        }

        [Test]
        public void ATabClickIsOneOfTheGamesOwnPageKeysOrNothing()
        {
            int L = CommandList.Left, R = CommandList.Right;
            // the main page (level 0): Left opens the left page when the game would, Right the right page when it lists one
            Assert.That(T.TabKey(T.PageTab.Main, 0, T.PageTab.Left, true, true), Is.EqualTo(L));
            Assert.That(T.TabKey(T.PageTab.Main, 0, T.PageTab.Right, true, true), Is.EqualTo(R));
            Assert.That(T.TabKey(T.PageTab.Main, 0, T.PageTab.Left, false, true), Is.EqualTo(0), "MsCheckLeftWindow 0: Left clicks 3");
            Assert.That(T.TabKey(T.PageTab.Main, 0, T.PageTab.Right, true, false), Is.EqualTo(0), "an empty right page");
            Assert.That(T.TabKey(T.PageTab.Main, 0, T.PageTab.Main, true, true), Is.EqualTo(0), "the page shown");
            // a page at its own level: the other way goes back to the main page; the far page is two keys away
            Assert.That(T.TabKey(T.PageTab.Left, 1, T.PageTab.Main, true, true), Is.EqualTo(R));
            Assert.That(T.TabKey(T.PageTab.Right, 1, T.PageTab.Main, true, true), Is.EqualTo(L));
            Assert.That(T.TabKey(T.PageTab.Left, 1, T.PageTab.Right, true, true), Is.EqualTo(0));
            Assert.That(T.TabKey(T.PageTab.Right, 1, T.PageTab.Left, true, true), Is.EqualTo(0));
            // a list under a page, or a main page command's list: the game's Left and Right move in the list there
            Assert.That(T.TabKey(T.PageTab.Right, 2, T.PageTab.Main, true, true), Is.EqualTo(0));
            Assert.That(T.TabKey(T.PageTab.Main, 1, T.PageTab.Right, true, true), Is.EqualTo(0));
            Assert.That(T.TabKey(T.PageTab.Main, 1, T.PageTab.Left, true, true), Is.EqualTo(0));
        }

        [Test]
        public void TheListsPageAndTheRightPageBitAreDecoded()
        {
            var r = Battle();
            r.ListOpen = true; r.ListDepth = 2; r.ListWindow = 7; r.ListPage = 0xd;
            r.Cells.Add((0x5000, 6, -1));
            r.Limits[0] = (40, 100, 4 | 1);
            var v = Parse(r);
            Assert.That((v.List.Window, v.List.Page), Is.EqualTo((7, 0xd)));
            var hero = v.Find(0)!;
            Assert.That((hero.RightPage, hero.TriggerReady, hero.OverdriveReady), Is.EqualTo((true, true, false)));
            r.ListOpen = false;
            Assert.That(Parse(r).List.Page, Is.EqualTo(0), "a closed list has no page");
        }

        [Test]
        public void TheBodyUnderThePointerIsTheSmallestBoxHoldingIt()
        {
            // a large fiend's box behind a small one's: the small one is what the pointer is on
            var bodies = new List<(int, UnityEngine.Rect)>
            {
                (20, new UnityEngine.Rect(100, 100, 400, 300)),
                (21, new UnityEngine.Rect(200, 150, 60, 80)),
                (22, new UnityEngine.Rect(700, 100, 100, 100)),
            };
            Assert.That(T.BodyAt(bodies, new UnityEngine.Vector2(220, 170)), Is.EqualTo(21));
            Assert.That(T.BodyAt(bodies, new UnityEngine.Vector2(120, 120)), Is.EqualTo(20));
            Assert.That(T.BodyAt(bodies, new UnityEngine.Vector2(750, 150)), Is.EqualTo(22));
            Assert.That(T.BodyAt(bodies, new UnityEngine.Vector2(600, 50)), Is.EqualTo(-1), "between bodies: none");
        }

        /// <summary>A tick on the monsters' side, one battler aimed at, the side swappable, the layout not known (B28's).</summary>
        private static int Walk(AimWalk w, bool picking, int character, int count, bool listed, uint update, double now) =>
            w.Tick(picking, character, count, AimWalk.SideOf(character), character >= 0 && character < 32 ? 1u << character : 0,
                true, listed, -1, update, now);

        /// <summary>A tick with the game's layout <paramref name="type"/> and the cursor on <paramref name="character"/>.</summary>
        private static int Walk(AimWalk w, int type, int character, int count, uint update, uint mask = 0, bool switchable = true) =>
            w.Tick(true, character, count, AimWalk.SideOf(character), mask != 0 ? mask : 1u << character, switchable, true,
                type, update, 0);

        [Test]
        public void EachLayoutWalksWithItsOwnPairAndSwapsWithTheOther()
        {
            // the game's TOBtlGetTargetPad frame table (back, forward, swap, swap) by g_BtlPadOrientation
            Assert.That(AimWalk.Keys(0), Is.EqualTo((CommandList.Down, CommandList.Up, CommandList.Right)));
            Assert.That(AimWalk.Keys(1), Is.EqualTo((CommandList.Up, CommandList.Down, CommandList.Right)));
            Assert.That(AimWalk.Keys(2), Is.EqualTo((CommandList.Left, CommandList.Right, CommandList.Down)));
            Assert.That(AimWalk.Keys(3), Is.EqualTo((CommandList.Right, CommandList.Left, CommandList.Down)));
            foreach (int type in new[] { 0, 1, 2, 3 })
            {
                var keys = AimWalk.Keys(type);
                bool upDown = AimWalk.WalksUpDown(type);
                bool walkIsVertical = keys.Forward == CommandList.Up || keys.Forward == CommandList.Down;
                Assert.That(walkIsVertical, Is.EqualTo(upDown), $"type {type}");
                bool swapIsVertical = keys.Swap == CommandList.Up || keys.Swap == CommandList.Down;
                Assert.That(swapIsVertical, Is.Not.EqualTo(upDown), $"type {type}: the swap is the other pair");
            }
        }

        [Test]
        public void AnUpDownBattleWalksAFiendWithUpDownNeverLeftRight()
        {
            // layout 0 (the party at the bottom): Left/Right would swap to the party; the walk taps Down, then Up back
            var w = new AimWalk();
            w.Aim(20, true, 0);
            Assert.That(Walk(w, 0, 21, 3, 100), Is.EqualTo(CommandList.Down));
            Assert.That(Walk(w, 0, 22, 3, 105), Is.EqualTo(CommandList.Down));
            Assert.That(Walk(w, 0, 22, 3, 110), Is.EqualTo(CommandList.Up), "the side's end: back with Up");
            Assert.That(Walk(w, 0, 21, 3, 115), Is.EqualTo(CommandList.Up));
            Assert.That(Walk(w, 0, 20, 3, 120), Is.EqualTo(CommandList.Confirm));
        }

        [Test]
        public void ALeftRightBattleWalksWithLeftRight()
        {
            var w = new AimWalk();
            w.Aim(22, false, 0);
            Assert.That(Walk(w, 2, 20, 3, 100), Is.EqualTo(CommandList.Left), "layout 2: Left is forward");
            Assert.That(Walk(w, 2, 21, 3, 105), Is.EqualTo(CommandList.Left));
            Assert.That(Walk(w, 2, 22, 3, 110), Is.EqualTo(0), "arrived, no Confirm asked");
            w = new AimWalk();
            w.Aim(22, false, 0);
            Assert.That(Walk(w, 3, 20, 3, 100), Is.EqualTo(CommandList.Right), "layout 3: Right is forward");
        }

        [Test]
        public void ABattlerOnTheOtherSideIsReachedBySwappingOnceThenWalking()
        {
            foreach (int type in new[] { 0, 2 })
            {
                var keys = AimWalk.Keys(type);
                var w = new AimWalk();
                w.Aim(1, true, 0);
                // the cursor on a fiend; the click was on party member 1
                Assert.That(Walk(w, type, 20, 3, 100), Is.EqualTo(keys.Swap), $"type {type}: the swap key first");
                Assert.That(Walk(w, type, 20, 3, 102), Is.EqualTo(0), "it settles first");
                // the game put the cursor on the nearest party member (0); the walk goes on along the party
                Assert.That(Walk(w, type, 0, 2, 105), Is.EqualTo(keys.Forward));
                Assert.That(Walk(w, type, 1, 2, 110), Is.EqualTo(CommandList.Confirm), "the one clicked is confirmed");
            }
        }

        [Test]
        public void AWholeSideOnTheOtherSideConfirmsOnceSwapped()
        {
            var w = new AimWalk();
            w.Aim(21, true, 0);
            Assert.That(Walk(w, 0, 0, 2, 100, mask: 0b11), Is.EqualTo(CommandList.Right), "swap to the fiends");
            uint fiends = 0b111u << 20;
            Assert.That(Walk(w, 0, 22, 3, 105, mask: fiends), Is.EqualTo(CommandList.Confirm), "the whole side holds 21");
        }

        [Test]
        public void NoSwapWhereTheWindowKeepsItsSide()
        {
            var w = new AimWalk();
            w.Aim(1, true, 0);
            Assert.That(Walk(w, 0, 20, 3, 100, switchable: false), Is.EqualTo(0));
            Assert.That(w.Want, Is.EqualTo(-1), "a battler the window can't reach: no key, the walk stops");
        }

        [Test]
        public void ASwapThatDidNotTakeStops()
        {
            var w = new AimWalk();
            w.Aim(1, true, 0);
            Assert.That(Walk(w, 2, 20, 3, 100), Is.EqualTo(CommandList.Down));
            // still on the fiends after the swap settled (the other list was empty): no second try
            Assert.That(Walk(w, 2, 20, 3, 105), Is.EqualTo(0));
            Assert.That(w.Want, Is.EqualTo(-1));
        }

        [Test]
        public void AnUnexpectedSwapStopsTheWalkAndItPlansAgain()
        {
            // the layout not known (an older plug-in): the walk taps Right as B28's, which in this battle swaps the side
            var w = new AimWalk();
            w.Aim(21, true, 0);
            Assert.That(w.Tick(true, 20, 3, 1, 1u << 20, true, true, -1, 100, 0), Is.EqualTo(CommandList.Right));
            // the cursor is now on the party: the walk doesn't walk on there, it swaps back with the other pair
            Assert.That(w.Tick(true, 0, 2, 0, 1u, true, true, -1, 105, 0), Is.EqualTo(CommandList.Right),
                "back to the fiends with the pair that swaps (Left/Right, learnt)");
            Assert.That(w.Tick(true, 20, 3, 1, 1u << 20, true, true, -1, 110, 0), Is.EqualTo(CommandList.Down),
                "then the walk takes Up/Down");
            Assert.That(w.Tick(true, 21, 3, 1, 1u << 21, true, true, -1, 115, 0), Is.EqualTo(CommandList.Confirm));
        }

        [Test]
        public void APointerPassingOverAnotherBattlerDoesNotTakeOverAClick()
        {
            // a click on party member 1 from the fiends: the swap and walk take a few taps, and the pointer passes over
            // fiend 22 on its way back; the click's battler is the one confirmed, never the one passed over
            var w = new AimWalk();
            w.Aim(1, true, 0);
            Assert.That(Walk(w, 2, 20, 3, 100), Is.EqualTo(CommandList.Down), "the swap to the party");
            w.Aim(22, false, 0.05);
            Assert.That(w.Want, Is.EqualTo(1), "a hover doesn't take over a click's walk");
            Assert.That(Walk(w, 2, 0, 2, 105), Is.EqualTo(CommandList.Left));
            Assert.That(Walk(w, 2, 1, 2, 110), Is.EqualTo(CommandList.Confirm));
            // a hover's walk that a click moves elsewhere confirms the clicked one; one a hover moves doesn't confirm
            w = new AimWalk();
            w.Aim(21, false, 0);
            w.Aim(22, false, 0.01);
            Assert.That(Walk(w, 2, 22, 3, 100), Is.EqualTo(0), "a hover arrives without Confirm");
            // lane B85 (part 1 confirm lock): a confirming click locks the target until the pick closes, so a second
            // click on another battler before Confirm finishes does not redirect the action
            w.Aim(20, true, 1);
            w.Aim(21, true, 1.01);
            Assert.That(w.Want, Is.EqualTo(20), "the first confirming click locks the target");
            Assert.That(w.ConfirmLocked, Is.True);
            Assert.That(Walk(w, 2, 20, 3, 200), Is.EqualTo(CommandList.Confirm), "the locked confirming click wins");
        }

        [Test]
        public void ATapInFlightWhenThePickClosesIsNotASideChangeInTheNext()
        {
            // a walk tap along the fiends, then the pick closed before it was read back; the next turn's pick opens on
            // the party (the game's own choice), which is no side change of the walk's to learn a layout from
            var w = new AimWalk();
            w.Aim(21, false, 0);
            Assert.That(w.Tick(true, 20, 3, 1, 1u << 20, true, true, -1, 100, 0), Is.EqualTo(CommandList.Right));
            Assert.That(w.Tick(false, -1, 0, 0, 0, false, false, -1, 101, 0), Is.EqualTo(0));
            w.Aim(1, false, 10);
            Assert.That(w.Tick(true, 0, 2, 0, 1u, true, true, -1, 300, 10), Is.EqualTo(CommandList.Right),
                "it walks with B28's Right: nothing learnt from the old pick");
        }

        [Test]
        public void SidesSwappingBackAndForthStop()
        {
            // a known layout whose walk keeps swapping (not the game's rule): two unexpected swaps at most
            var w = new AimWalk();
            w.Aim(21, false, 0);
            int taps = 0, side = 1;
            for (uint u = 100; u < 400 && w.Want >= 0; u += 5)
            {
                int key = w.Tick(true, side == 1 ? 20 : 0, 3, side, 1u, true, true, 2, u, 0);
                if (key != 0) { taps++; side ^= 1; }
            }
            Assert.That(w.Want, Is.EqualTo(-1));
            Assert.That(taps, Is.LessThanOrEqualTo(2 * AimWalk.Swaps + 1));
        }

        [Test]
        public void AnAimWalksRightTurnsBackAtTheEndAndConfirmsOnArrival()
        {
            // the side's order: 20, 21, 22; the cursor on 21, the aim at 20 (to its left)
            var w = new AimWalk();
            w.Aim(20, true, 0);
            Assert.That(Walk(w, true, 21, 3, true, 100, 0), Is.EqualTo(CommandList.Right), "the walk tries Right first");
            Assert.That(Walk(w, true, 21, 3, true, 102, 0), Is.EqualTo(0), "no tap before the game has taken the last one");
            Assert.That(Walk(w, true, 22, 3, true, 105, 0), Is.EqualTo(CommandList.Right));
            // Right moved nothing: the side's end, so the walk turns back
            Assert.That(Walk(w, true, 22, 3, true, 110, 0), Is.EqualTo(CommandList.Left));
            Assert.That(Walk(w, true, 21, 3, true, 115, 0), Is.EqualTo(CommandList.Left));
            Assert.That(Walk(w, true, 20, 3, true, 120, 0), Is.EqualTo(CommandList.Confirm), "Confirm once there");
            Assert.That(w.Want, Is.EqualTo(-1));
            Assert.That(Walk(w, true, 20, 3, true, 125, 0), Is.EqualTo(0), "nothing after the Confirm");
        }

        [Test]
        public void ANewAimWaitsForTheTapInFlight()
        {
            // a hover moves on while a tap is still being taken: no second tap is planned from the old cursor
            var w = new AimWalk();
            w.Aim(22, false, 0);
            Assert.That(Walk(w, true, 20, 3, true, 100, 0), Is.EqualTo(CommandList.Right));
            w.Aim(21, false, 0.01);
            Assert.That(Walk(w, true, 20, 3, true, 101, 0.02), Is.EqualTo(0), "the tap in flight settles first");
            Assert.That(Walk(w, true, 21, 3, true, 105, 0.1), Is.EqualTo(0), "that tap reached the new aim: no Confirm, no tap");
            Assert.That(w.Want, Is.EqualTo(-1));
        }

        [Test]
        public void AnAimStopsWhenThePickClosesTheBattlerLeavesOrTimeRunsOut()
        {
            var w = new AimWalk();
            w.Aim(21, true, 0);
            Assert.That(Walk(w, false, 20, 3, true, 100, 0), Is.EqualTo(0));
            Assert.That(w.Want, Is.EqualTo(-1), "the pick closed: no tap, no Confirm later");
            w.Aim(21, true, 1);
            Assert.That(Walk(w, true, 20, 3, false, 100, 1), Is.EqualTo(0));
            Assert.That(w.Want, Is.EqualTo(-1), "the battler left the side's list (it died)");
            w.Aim(21, false, 2);
            Assert.That(Walk(w, true, 20, 3, true, 100, 2 + AimWalk.GiveUp + .1), Is.EqualTo(0));
            Assert.That(w.Want, Is.EqualTo(-1), "it gives up in time");
            // a battler the cursor never reaches: two passes along the side at most
            w.Aim(25, false, 10);
            int taps = 0;
            for (uint u = 0; u < 200 && w.Want >= 0; u += 5)
                if (Walk(w, true, 20, 3, true, 1000 + u, 10) != 0) taps++;
            Assert.That(taps, Is.LessThanOrEqualTo(2 * 3 + 2));
            Assert.That(w.Want, Is.EqualTo(-1));
        }

        [Test]
        public void ADoubleClickConfirmsOnce()
        {
            var w = new AimWalk();
            w.Aim(20, true, 0);
            Assert.That(Walk(w, true, 20, 3, true, 100, 0), Is.EqualTo(CommandList.Confirm));
            w.Aim(20, true, 0.2);
            Assert.That(w.Want, Is.EqualTo(-1), "the second click of a double click is held back");
            Assert.That(Walk(w, true, 20, 3, true, 105, 0.25), Is.EqualTo(0));
            // lane B85 (part 1 confirm lock): while the target pick is still open, even past ConfirmGap, no aim is sent
            w.Aim(20, true, AimWalk.ConfirmGap + .1);
            Assert.That(w.Want, Is.EqualTo(-1), "still locked until the target pick closes");
            w.PickClosed();
            w.Aim(20, true, AimWalk.ConfirmGap + .2);
            Assert.That(w.Want, Is.EqualTo(20), "a later pick takes aims again once closed");
        }

        [Test]
        public void TheOutlineHasNothingToDrawOnceCleared()
        {
            var o = new BattleTargetOutline();
            try
            {
                o.Clear();
                Assert.That(o.Outlined, Is.EqualTo(0));
            }
            finally { o.Dispose(); o.Dispose(); }
        }

        [Test]
        public void AFoesOutlineIsWarmAndThePartysCool()
        {
            var foe = BattleTargetOutline.ColourFor(1);
            var ally = BattleTargetOutline.ColourFor(0);
            Assert.That(foe.r, Is.GreaterThan(foe.b), "a foe's side: warm (an attack)");
            Assert.That(ally.b, Is.GreaterThan(ally.r), "the party's side: cool (a cure, a buff)");
            Assert.That(foe, Is.Not.EqualTo(ally));
        }

        [Test]
        public void EveryBattleCharacterShaderHasTargetMaskAndIdPasses()
        {
            foreach (string name in new[] { "ClassicCharacter", "ClassicCloth", "ClassicMap", "ClassicWater" })
            {
                var shader = UnityEngine.Resources.Load<UnityEngine.Shader>(name);
                Assert.That(shader, Is.Not.Null, $"shader {name} missing from Resources");
                var mat = new UnityEngine.Material(shader!);
                try
                {
                    int maskPass = mat.FindPass(BattleTargetOutline.MaskPassName);
                    int idPass = mat.FindPass(BattleTargetOutline.IdPassName);
                    Assert.That(maskPass, Is.GreaterThanOrEqualTo(0),
                        $"{name} is missing the {BattleTargetOutline.MaskPassName} pass");
                    Assert.That(idPass, Is.GreaterThanOrEqualTo(0),
                        $"{name} is missing the {BattleTargetOutline.IdPassName} pass");
                    // Custom LightMode tags stop URP's SRPDefaultUnlit pass from drawing TargetMask/TargetId into the scene buffer.
                    var lightMode = new UnityEngine.Rendering.ShaderTagId("LightMode");
                    Assert.That(shader!.FindPassTagValue(maskPass, lightMode),
                        Is.EqualTo(new UnityEngine.Rendering.ShaderTagId("FFXU_TargetMask")),
                        $"{name} TargetMask must tag LightMode=FFXU_TargetMask");
                    Assert.That(shader.FindPassTagValue(idPass, lightMode),
                        Is.EqualTo(new UnityEngine.Rendering.ShaderTagId("FFXU_TargetId")),
                        $"{name} TargetId must tag LightMode=FFXU_TargetId");
                }
                finally { UnityEngine.Object.DestroyImmediate(mat); }
            }
            var outline = UnityEngine.Resources.Load<UnityEngine.Shader>("TargetOutline");
            Assert.That(outline, Is.Not.Null, "TargetOutline shader missing");
            var outlineMat = new UnityEngine.Material(outline!);
            try
            {
                Assert.That(outlineMat.FindPass("Mask"), Is.EqualTo(0));
                Assert.That(outlineMat.FindPass("Ring"), Is.EqualTo(1));
                Assert.That(outlineMat.FindPass("DualRing"), Is.EqualTo(2));
                Assert.That(outlineMat.FindPass("MaskDepth"), Is.EqualTo(3));
            }
            finally { UnityEngine.Object.DestroyImmediate(outlineMat); }
        }

        [Test]
        public void TheOverdriveGaugeAndTheLeftPageAreDecoded()
        {
            var r = Battle();
            r.Limits[0] = (100, 100, 3); r.Limits[4] = (37, 100, 0);
            r.ListOpen = true; r.ListDepth = 1;
            r.Cells.Add((0x3119, 0, -1)); r.Cells.Add((0x3101, 0, -1));
            r.OverdriveCells.Add(0);
            var v = Parse(r);
            var hero = v.Find(0)!;
            Assert.That((hero.Limit, hero.LimitMax, hero.LimitFull, hero.OverdriveReady, hero.TriggerReady), Is.EqualTo((100, 100, true, true, true)));
            var mage = v.Find(4)!;
            Assert.That((mage.LimitFull, mage.OverdriveReady, mage.TriggerReady), Is.EqualTo((false, false, false)));
            Assert.That((v.List.Cells[0].Overdrive, v.List.Cells[0].HasValue, v.List.Cells[1].Overdrive), Is.EqualTo((true, false, false)));
            // a fiend has no gauge
            Assert.That(v.Find(20)!.LimitMax, Is.EqualTo(0));
        }

        [TestCase(0, 1, 2, CommandList.Right)]
        [TestCase(1, 0, 2, CommandList.Left)]
        [TestCase(0, 2, 2, CommandList.Down)]
        [TestCase(0, 3, 2, CommandList.Right)]
        [TestCase(1, 2, 2, CommandList.Left)]
        [TestCase(5, 0, 2, CommandList.Left)]
        [TestCase(4, 0, 2, CommandList.Up)]
        [TestCase(0, 3, 1, CommandList.Down)]
        [TestCase(3, 3, 2, 0)]
        public void AStepTowardACellTakesTheColumnThenTheRow(int from, int to, int columns, int scan)
        {
            Assert.That(CommandList.Step(from, to, columns), Is.EqualTo(scan));
        }

        [Test]
        public void TheGamesEmptyIdsReadAsBlankWithoutAskingTheGame()
        {
            Assert.That(FFXU.Runtime.UI.UiText.Empty(0x00ff) && FFXU.Runtime.UI.UiText.Empty(0xffff) && FFXU.Runtime.UI.UiText.Empty(0xfffe), Is.True);
            Assert.That(FFXU.Runtime.UI.UiText.Empty(0x3119) || FFXU.Runtime.UI.UiText.Empty(0), Is.False, "real ids are looked up");
            // no game bound: an empty id never reaches it, in a development build (hex) or a release one
            var text = new FFXU.Runtime.UI.UiText();
            foreach (int id in new[] { 0x00ff, 0xffff, 0xfffe })
            {
                Assert.That(text.Kernel(id, true), Is.Empty, $"0x{id:x4}, hex on");
                Assert.That(text.Kernel(id, false), Is.Empty, $"0x{id:x4}, hex off");
            }
        }

        [Test]
        public void AClickOnAGreyedRowMovesTheCursorButDoesNotConfirm()
        {
            var root = new UnityEngine.UIElements.VisualElement();
            var list = new FFXU.Runtime.UI.MenuList(root, "test", false);
            var picks = new List<(int Row, bool Confirm)>();
            list.Present(new[] { "Attack", "Steal", "Item" }, 0, 0, null, (row, confirm) => picks.Add((row, confirm)),
                null, new[] { false, true, false });
            list.Select(1, true);
            list.Select(2, true);
            list.Select(1, false);
            Assert.That(picks, Is.EqualTo(new List<(int, bool)> { (1, false), (2, true), (1, false) }));
        }

        [Test]
        public void AGreyedRowUnderTheCursorIsDrawnGreyNotSelected()
        {
            // the owner (2026-12-05): a locked row with the cursor or the pointer on it showed the gold edge, the warm
            // text and the arrow. The row carries both classes; the theme greys that pair.
            var root = new UnityEngine.UIElements.VisualElement();
            var list = new FFXU.Runtime.UI.MenuList(root, "test", false);
            list.Present(new[] { "Attack", "Steal", "Item" }, 1, 0, null, (_, _) => { }, null, new[] { false, true, false });
            var row = UnityEngine.UIElements.UQueryExtensions.Q(root, "row-1");
            Assert.That(row.ClassListContains("ui-row-selected") && row.ClassListContains("ui-row-disabled"), Is.True);
            string theme = System.IO.File.ReadAllText("Assets/FFXU/Runtime/UI/Resources/ffxu.uss");
            foreach (string rule in new[] { ".ui-row-disabled:hover", ".ui-row-disabled.ui-row-selected {", ".ui-row-disabled.ui-row-selected > Label" })
                Assert.That(theme, Does.Contain(rule.TrimEnd('{', ' ')), rule);
        }

        [Test]
        public void InAShortLastLineTheRowGoesFirst()
        {
            // 11 entries in two columns: entry 10 is alone on its line, so Right there would be clamped
            Assert.That(CommandList.Step(10, 1, 2, 11), Is.EqualTo(CommandList.Up));
            Assert.That(CommandList.Step(8, 1, 2, 11), Is.EqualTo(CommandList.Right));
        }

        [Test]
        public void AWalkInTheGamesGridReachesEveryCellInTheFewestTaps()
        {
            // the game's d-pad in a list of 11 in two columns (ffx-rust tolib's dpad_move, without wrapping)
            for (int from = 0; from < 11; from++)
                for (int to = 0; to < 11; to++)
                {
                    int at = from, taps = 0;
                    var intent = new FFXU.Runtime.UI.CursorIntent();
                    intent.Set(to, true);
                    int scan;
                    while ((scan = intent.Next(at, 2, 11)) != 0x1c)
                    {
                        Assert.That(scan, Is.Not.Zero);
                        at = scan == CommandList.Down ? at + 2 : scan == CommandList.Up ? at - 2 : scan == CommandList.Right ? at + 1 : at - 1;
                        Assert.That(at, Is.InRange(0, 10), $"{from} to {to} left the list");
                        Assert.That(++taps, Is.LessThanOrEqualTo(12));
                    }
                    Assert.That(at, Is.EqualTo(to));
                    Assert.That(taps, Is.EqualTo(CommandList.Distance(from, to, 2)), $"{from} to {to}");
                }
        }

        [Test]
        public void TargetClickAimsNonCurrentConfirmsCurrentAndHandlesWholeSide()
        {
            // Single-target: click non-current target aims (never confirms); click current confirms
            Assert.That(T.ClickAction(21, currentTarget: 20, walkingTo: -1, wholeSide: false,
                onAimedSide: true, onOtherSide: false, inSideMask: false), Is.EqualTo(T.TargetClickAction.Aim));
            Assert.That(T.ClickAction(20, currentTarget: 20, walkingTo: -1, wholeSide: false,
                onAimedSide: true, onOtherSide: false, inSideMask: false), Is.EqualTo(T.TargetClickAction.Confirm));
            // Second click while already walking to 21 confirms on arrival
            Assert.That(T.ClickAction(21, currentTarget: 20, walkingTo: 21, wholeSide: false,
                onAimedSide: true, onOtherSide: false, inSideMask: false), Is.EqualTo(T.TargetClickAction.Confirm));
            // Clicking another target while walking redirects aim without confirming
            Assert.That(T.ClickAction(22, currentTarget: 20, walkingTo: 21, wholeSide: false,
                onAimedSide: true, onOtherSide: false, inSideMask: false), Is.EqualTo(T.TargetClickAction.Aim));
            // First click on the other side swaps + aims without confirming
            Assert.That(T.ClickAction(0, currentTarget: 20, walkingTo: -1, wholeSide: false,
                onAimedSide: false, onOtherSide: true, inSideMask: false), Is.EqualTo(T.TargetClickAction.Aim));
            // Second click on the other side while already walking there confirms on arrival
            Assert.That(T.ClickAction(0, currentTarget: 20, walkingTo: 0, wholeSide: false,
                onAimedSide: false, onOtherSide: true, inSideMask: false), Is.EqualTo(T.TargetClickAction.Confirm));
            // Whole-side: click any member of the aimed side confirms immediately; other side or another group on the same side aims (second click while walking confirms)
            Assert.That(T.ClickAction(21, currentTarget: 20, walkingTo: -1, wholeSide: true,
                onAimedSide: true, onOtherSide: false, inSideMask: true), Is.EqualTo(T.TargetClickAction.ConfirmSide));
            Assert.That(T.ClickAction(0, currentTarget: 20, walkingTo: -1, wholeSide: true,
                onAimedSide: false, onOtherSide: true, inSideMask: false), Is.EqualTo(T.TargetClickAction.Aim));
            Assert.That(T.ClickAction(0, currentTarget: 20, walkingTo: 0, wholeSide: true,
                onAimedSide: false, onOtherSide: true, inSideMask: false), Is.EqualTo(T.TargetClickAction.Confirm));
            Assert.That(T.ClickAction(22, currentTarget: 20, walkingTo: -1, wholeSide: true,
                onAimedSide: true, onOtherSide: false, inSideMask: false), Is.EqualTo(T.TargetClickAction.Aim));
            Assert.That(T.ClickAction(22, currentTarget: 20, walkingTo: 22, wholeSide: true,
                onAimedSide: true, onOtherSide: false, inSideMask: false), Is.EqualTo(T.TargetClickAction.Confirm));
            // Dead or untargetable battler: None
            Assert.That(T.ClickAction(22, currentTarget: 20, walkingTo: -1, wholeSide: false,
                onAimedSide: false, onOtherSide: false, inSideMask: false), Is.EqualTo(T.TargetClickAction.None));
            Assert.That(T.ClickAction(-1, currentTarget: 20, walkingTo: -1, wholeSide: false,
                onAimedSide: true, onOtherSide: false, inSideMask: false), Is.EqualTo(T.TargetClickAction.None));
        }

        [Test]
        public void ExactIdBufferLookupMatchesDrawnPixelsAndWobble()
        {
            // 16x10 ID buffer representing a 160x100 screen; actor 23 (Sin's fin = byte 24) at top-left,
            // actor 20 (Sinscale = byte 21) in front at (4, 3) top-down.
            const int idW = 16, idH = 10, scrW = 160, scrH = 100;
            var pixels = new byte[idW * idH];
            for (int y = 0; y < 5; y++)
                for (int x = 0; x < 6; x++)
                    pixels[y * idW + x] = 24; // actor 23
            pixels[3 * idW + 4] = 21; // actor 20 in front
            // Top-down buffer (Vulkan/D3D): pointer (45, 65) from bottom-left -> top-down y=35 -> idY=3, idX=4 -> actor 20
            Assert.That(BattleTargetOutline.SampleIdBuffer(pixels, idW, idH, new UnityEngine.Vector2(45, 65),
                scrW, scrH, topDownBuffer: true, UnityEngine.Vector4.zero, 0f), Is.EqualTo(20));
            // Adjacent pixel on Sin's fin -> actor 23
            Assert.That(BattleTargetOutline.SampleIdBuffer(pixels, idW, idH, new UnityEngine.Vector2(25, 85),
                scrW, scrH, topDownBuffer: true, UnityEngine.Vector4.zero, 0f), Is.EqualTo(23));
            // Empty sky outside drawn pixels -> -1
            Assert.That(BattleTargetOutline.SampleIdBuffer(pixels, idW, idH, new UnityEngine.Vector2(120, 20),
                scrW, scrH, topDownBuffer: true, UnityEngine.Vector4.zero, 0f), Is.EqualTo(-1));
            // Bottom-up buffer (OpenGL): pointer (45, 35) from bottom-left -> idY=3, idX=4 -> actor 20
            Assert.That(BattleTargetOutline.SampleIdBuffer(pixels, idW, idH, new UnityEngine.Vector2(45, 35),
                scrW, scrH, topDownBuffer: false, UnityEngine.Vector4.zero, 0f), Is.EqualTo(20));
            // Zero-amplitude wobble (B93 Clear/Atmospheric battles) leaves coordinates unbent even when strength is 1
            Assert.That(BattleTargetOutline.SampleIdBuffer(pixels, idW, idH, new UnityEngine.Vector2(45, 65),
                scrW, scrH, topDownBuffer: true, new UnityEngine.Vector4(0f, 2.2f, 1.1f, 1f), 12.3f), Is.EqualTo(20));
            // Fallback ID pass exists on TargetOutline shader
            var outline = UnityEngine.Resources.Load<UnityEngine.Shader>("TargetOutline");
            Assert.That(outline, Is.Not.Null);
            var mat = new UnityEngine.Material(outline);
            try { Assert.That(mat.FindPass("IdFallback"), Is.GreaterThanOrEqualTo(0)); }
            finally { UnityEngine.Object.DestroyImmediate(mat); }
        }

        // ---- lane B92: multi-part & spawning battles (target lists, CTB avatars, win shortcut) --------------------

        [Test]
        public void FxbvV5ParsesTargetListsAndBattleActiveFlag()
        {
            var r = Battle();
            r.Version = 5;
            r.HasTargetLists = true;
            r.BattleActive = true;
            r.TargetMode = 0;
            r.PartyTargets.AddRange(new[] { 1u << 0, 1u << 4 });
            r.MonsterTargets.AddRange(new[] { 1u << 21, 1u << 20, 1u << 22 });
            var v = Parse(r);
            Assert.That(v.HasTargetLists, Is.True);
            Assert.That(v.BattleActive, Is.True);
            Assert.That(v.TargetMode, Is.EqualTo(0));
            Assert.That(v.PartyTargetCount, Is.EqualTo(2));
            Assert.That(v.MonsterTargetCount, Is.EqualTo(3));
            Assert.That(v.SideTargetMask(0), Is.EqualTo((1u << 0) | (1u << 4)));
            Assert.That(v.SideTargetMask(1), Is.EqualTo((1u << 20) | (1u << 21) | (1u << 22)));
            // Truncated trailing target masks and truncated v5 header (48 <= len < 76) are both refused safely.
            var bytes = r.Bytes();
            Assert.That(new BattleView().Parse(bytes, bytes.Length - 1), Is.False);
            var shortHeader = new byte[60];
            Array.Copy(bytes, shortHeader, shortHeader.Length);
            Assert.That(new BattleView().Parse(shortHeader, shortHeader.Length), Is.False);
            // Battle ending (STATUS != 1) clears BattleActive while keeping InBattle.
            r.BattleActive = false;
            r.HasTargetLists = false;
            var ending = Parse(r);
            Assert.That(ending.InBattle, Is.True);
            Assert.That(ending.BattleActive, Is.False);
            Assert.That(ending.HasTargetLists, Is.False);
            // Older FXBV v3 and v4 (gear-compare) keep BattleActive == InBattle and HasTargetLists == false.
            var oldV3 = Parse(Battle());
            Assert.That(oldV3.BattleActive, Is.True);
            Assert.That(oldV3.HasTargetLists, Is.False);
            var r4 = Battle();
            r4.Version = 4;
            r4.Compare = (0, 3, new[] { 0x5005, 0, 0x0b, 0x0022, 20, 6, 4, 0x8002, 0xff, 0xff, 0xff },
                new[] { 0x5003, 0, 1, 0x0011, 16, 3, 2, 0x8001, 0xff, 0xff, 0xff });
            var oldV4 = Parse(r4);
            Assert.That(oldV4.BattleActive, Is.True);
            Assert.That(oldV4.HasTargetLists, Is.False);
            Assert.That(oldV4.Compare.Open, Is.True);
            Assert.That(oldV4.Compare.Selected.Id, Is.EqualTo(0x5005));
            // FXBV v5 carrying both gear comparison (v4 payload) and target masks (v5 payload) chains offsets cleanly.
            r4.Version = 5;
            r4.HasTargetLists = true;
            r4.BattleActive = true;
            r4.PartyTargets.Add(1u << 0);
            r4.MonsterTargets.AddRange(new[] { 1u << 21, 1u << 20 });
            var both = Parse(r4);
            Assert.That(both.Compare.Open, Is.True);
            Assert.That(both.Compare.Selected.Id, Is.EqualTo(0x5005));
            Assert.That(both.Compare.Worn.Id, Is.EqualTo(0x5003));
            Assert.That(both.HasTargetLists, Is.True);
            Assert.That(both.PartyTargetCount, Is.EqualTo(1));
            Assert.That(both.MonsterTargetCount, Is.EqualTo(2));
            Assert.That(both.MonsterTargets[0], Is.EqualTo(1u << 21));
            Assert.That(both.MonsterTargets[1], Is.EqualTo(1u << 20));
        }

        [Test]
        public void TargetListFollowsGameCursorOrderAndIncludesMinionsWithExistFlagCleared()
        {
            // Sinspawn Echuilles (20, Exists=true) + 4 Sinscales A..D (21..24, Exists=false because m115 clears +0xdd2).
            var r = new Recorded { Version = 5, HasTargetLists = true, BattleActive = true, TargetMode = 0 };
            r.Battlers.Add((0, 0x11, 0, 0, 0, 14, "Tidus"));
            r.Battlers.Add((20, 0x11, 0, 0x1072, 5, 13, "Sinspawn Echuilles"));
            r.Battlers.Add((21, 0x01, 0, 0x1073, 6, 15, "Sinscale"));
            r.Battlers.Add((22, 0x01, 1, 0x1073, 7, 15, "Sinscale"));
            r.Battlers.Add((23, 0x01, 2, 0x1073, 8, 15, "Sinscale"));
            r.Battlers.Add((24, 0x01, 3, 0x1073, 9, 15, "Sinscale"));
            r.PartyTargets.Add(1u << 0);
            // Game's cursor order (0x0133f0f0): Sinscales A, B, Echuilles, C, D.
            r.MonsterTargets.AddRange(new[] { 1u << 21, 1u << 22, 1u << 20, 1u << 23, 1u << 24 });
            var view = Parse(r);

            var battlers = new List<Battler>
            {
                new Battler { Index = 0, Exists = true },
                new Battler { Index = 20, Exists = true },
                new Battler { Index = 21, Exists = false },
                new Battler { Index = 22, Exists = false },
                new Battler { Index = 23, Exists = false },
                new Battler { Index = 24, Exists = false },
            };
            var target = new BattleTarget { Open = true, Side = 1, Character = 20, Mask = 1u << 20, Count = 5, Switchable = true };
            var ids = new List<int>();
            var otherIds = new List<int>();
            int active = TargetList.Build(view, target, battlers, ids, otherIds);
            Assert.That(ids, Is.EqualTo(new[] { 21, 22, 20, 23, 24 }), "exact game cursor order including Exists=false Sinscales");
            Assert.That(otherIds, Is.EqualTo(new[] { 0 }));
            Assert.That(active, Is.EqualTo(2), "Echuilles is row 2 in the game's cursor order");
            for (int a = 20; a <= 24; a++)
                Assert.That(TargetList.IsTargetable(view, target, battlers, a), Is.True, $"actor {a} is targetable");

            // Mid-battle spawn (Sinscale E at index 25) appears as soon as the game's list adds it.
            r.MonsterTargets.Add(1u << 25);
            view = Parse(r);
            target.Character = 25; target.Mask = 1u << 25; target.Count = 6;
            active = TargetList.Build(view, target, battlers, ids, otherIds);
            Assert.That(ids, Is.EqualTo(new[] { 21, 22, 20, 23, 24, 25 }));
            Assert.That(active, Is.EqualTo(5));
        }

        [Test]
        public void TargetListExcludesOutOfRangeFoesHandlesDeadAlliesWholeSideAndV3Fallback()
        {
            // Sin's Fin (23) out of melee range: only Sinscales 20..22 are in the game's monster target list.
            var r = Battle();
            r.Version = 5; r.HasTargetLists = true;
            r.PartyTargets.AddRange(new[] { 1u << 0, 1u << 4 });
            r.MonsterTargets.AddRange(new[] { 1u << 20, 1u << 21, 1u << 22 });
            var view = Parse(r);
            var battlers = new List<Battler>
            {
                new Battler { Index = 0, Exists = true },
                new Battler { Index = 1, Exists = true, Dead = true },
                new Battler { Index = 2, Exists = false }, // reserve party member
                new Battler { Index = 20, Exists = true },
                new Battler { Index = 21, Exists = false }, // minion with +0xdd2 == 0
                new Battler { Index = 22, Exists = false },
                new Battler { Index = 23, Exists = true }, // Sin's Fin out of range
            };
            var ids = new List<int>();
            var otherIds = new List<int>();

            var melee = new BattleTarget { Open = true, Side = 1, Character = 20, Mask = 1u << 20, Count = 3, Switchable = false };
            TargetList.Build(view, melee, battlers, ids, otherIds);
            Assert.That(ids, Is.EqualTo(new[] { 20, 21, 22 }));
            Assert.That(otherIds, Is.Empty, "not switchable: other side stays empty");
            Assert.That(TargetList.IsTargetable(view, melee, battlers, 23), Is.False, "out-of-range foe is not targetable");

            // Phoenix Down / Life targeting a KO'd party member (1).
            r.PartyTargets.Clear(); r.PartyTargets.Add(1u << 1);
            r.MonsterTargets.Clear();
            view = Parse(r);
            var revive = new BattleTarget { Open = true, Side = 0, Character = 1, Mask = 1u << 1, Count = 1, Switchable = false };
            int active = TargetList.Build(view, revive, battlers, ids, otherIds);
            Assert.That(ids, Is.EqualTo(new[] { 1 }));
            Assert.That(active, Is.EqualTo(0));
            Assert.That(TargetList.IsTargetable(view, revive, battlers, 1), Is.True);

            // Whole-side command (mode 2): single mask entry expands all targets, active = -1.
            r.TargetMode = 2;
            r.MonsterTargets.Add((1u << 20) | (1u << 21) | (1u << 22));
            view = Parse(r);
            var allFoes = new BattleTarget { Open = true, Side = 1, Character = 0xff, Mask = (1u << 20) | (1u << 21) | (1u << 22), Count = 1 };
            active = TargetList.Build(view, allFoes, battlers, ids, otherIds);
            Assert.That(ids, Is.EqualTo(new[] { 20, 21, 22 }));
            Assert.That(active, Is.EqualTo(-1));

            // Older FXBV v3 fallback: still includes living monsters with Exists=false, skips reserve party & dead.
            var v3 = Parse(Battle());
            var fb = new BattleTarget { Open = true, Side = 1, Character = 21, Mask = 1u << 21, Switchable = true };
            active = TargetList.Build(v3, fb, battlers, ids, otherIds);
            Assert.That(ids, Is.EqualTo(new[] { 20, 21, 22, 23 }));
            Assert.That(otherIds, Is.EqualTo(new[] { 0 }), "dead ally (1) and reserve ally (2) excluded on fallback");
            Assert.That(active, Is.EqualTo(1));
        }

        [Test]
        public void TargetListListsEveryKoAllyForReviveAndNoneForCure()
        {
            // Owner bug (2026-12-06): Phoenix Down didn't list KO'd allies. Party: Tidus (0) alive, Yuna (1) and
            // Wakka (4) KO'd. A revive item's pick (command flag 0x40: the game's dead mask is all ones) starts on the
            // first KO'd member; Cure's (no 0x40) can't reach the KO'd at all.
            var battlers = new List<Battler>
            {
                new Battler { Index = 0, Exists = true },
                new Battler { Index = 1, Exists = true, Dead = true },
                new Battler { Index = 4, Exists = true, Dead = true },
                new Battler { Index = 20, Exists = true },
            };
            var revive = new BattleTarget { Open = true, Side = 0, Character = 1, Mask = 1u << 1, Count = 3 };
            var cure = new BattleTarget { Open = true, Side = 0, Character = 0, Mask = 1u << 0, Count = 1 };
            var ids = new List<int>();
            var otherIds = new List<int>();

            // FXBV v5: the game's own lists decide
            var r = Battle();
            r.Version = 5; r.HasTargetLists = true;
            r.PartyTargets.AddRange(new[] { 1u << 0, 1u << 1, 1u << 4 });
            var reviveView = Parse(r);
            Assert.That(TargetList.Build(reviveView, revive, battlers, ids, otherIds), Is.EqualTo(1));
            Assert.That(ids, Is.EqualTo(new[] { 0, 1, 4 }), "revive (v5): every KO'd ally listed");
            foreach (int a in new[] { 0, 1, 4 })
                Assert.That(TargetList.IsTargetable(reviveView, revive, battlers, a), Is.True, $"revive (v5): {a} targetable");

            r.PartyTargets.Clear(); r.PartyTargets.Add(1u << 0);
            var cureView = Parse(r);
            TargetList.Build(cureView, cure, battlers, ids, otherIds);
            Assert.That(ids, Is.EqualTo(new[] { 0 }), "cure (v5): no KO'd ally");
            Assert.That(TargetList.IsTargetable(cureView, cure, battlers, 1), Is.False);
            Assert.That(TargetList.IsTargetable(cureView, cure, battlers, 4), Is.False);

            // an older native library (no lists): a KO'd ally under the cursor, or the game's list for the side
            // (target.Count) longer than the living, means the pick takes the KO'd
            var old = Parse(Battle());
            Assert.That(TargetList.Build(old, revive, battlers, ids, otherIds), Is.EqualTo(1));
            Assert.That(ids, Is.EqualTo(new[] { 0, 1, 4 }), "revive (fallback): every KO'd ally listed");
            Assert.That(TargetList.IsTargetable(old, revive, battlers, 4), Is.True, "revive (fallback): Wakka targetable");
            TargetList.Build(old, cure, battlers, ids, otherIds);
            Assert.That(ids, Is.EqualTo(new[] { 0 }), "cure (fallback): no KO'd ally");
            Assert.That(TargetList.IsTargetable(old, cure, battlers, 4), Is.False);

            // the cursor moved onto Tidus (a revive item takes the living too): the KO'd rows stay
            var moved = new BattleTarget { Open = true, Side = 0, Character = 0, Mask = 1u << 0, Count = 3 };
            Assert.That(TargetList.Build(old, moved, battlers, ids, otherIds), Is.EqualTo(0));
            Assert.That(ids, Is.EqualTo(new[] { 0, 1, 4 }), "revive (fallback), cursor on Tidus: every KO'd ally listed");
            Assert.That(TargetList.IsTargetable(old, moved, battlers, 1), Is.True);
            Assert.That(TargetList.IsTargetable(old, moved, battlers, 4), Is.True);
            // the v5 rows keep the game's list order wherever the cursor is: Tidus's row is his place in it
            Assert.That(TargetList.Build(reviveView, moved, battlers, ids, otherIds), Is.EqualTo(0), "revive (v5): Tidus's row");
            Assert.That(ids, Is.EqualTo(new[] { 0, 1, 4 }), "revive (v5), cursor on Tidus: every KO'd ally listed");
            Assert.That(TargetList.IsTargetable(reviveView, moved, battlers, 4), Is.True);

            // a library too old to carry the list's length: only a KO'd ally under the cursor tells a revive pick,
            // and with the cursor on Tidus it can't be told from Cure's
            var noLength = new BattleTarget { Open = true, Side = 0, Character = 1, Mask = 1u << 1 };
            Assert.That(TargetList.Build(old, noLength, battlers, ids, otherIds), Is.EqualTo(1));
            Assert.That(ids, Is.EqualTo(new[] { 0, 1, 4 }), "revive (fallback, no length): every KO'd ally listed");
            noLength.Character = 0; noLength.Mask = 1u << 0;
            TargetList.Build(old, noLength, battlers, ids, otherIds);
            Assert.That(ids, Is.EqualTo(new[] { 0 }), "no length, cursor on Tidus: as Cure");
        }

        [Test]
        public void CtbAvatarAllowsMinionsWithExistFlagClearedAndFallsBackOnlyWhileLoading()
        {
            // Sinscale A in Echuilles: Flags = 0x01 (InOrder=true, Shown=false because +0xdd2 == 0).
            var sinscale = new BattlerInfo { Index = 21, Flags = 0x01, Slot = 6 };
            Assert.That(sinscale.Shown, Is.False);
            // Ready once its model is posed, drawn and past the 0.25 s skinning warm-up.
            Assert.That(BattlePortraits.BlockReason(sinscale, hasModel: true, modelActive: true, hasActor: true, actorDrawn: true, hasDraws: true, modelAge: 0.30),
                Is.Null, "Shown=false (+0xdd2==0) must never block the live avatar");
            // Initial stays only as a brief fallback while loading / warming up or when hidden by the game.
            Assert.That(BattlePortraits.BlockReason(sinscale, false, false, true, true, true, 1.0), Is.EqualTo("no model"));
            Assert.That(BattlePortraits.BlockReason(sinscale, true, false, true, true, true, 1.0), Is.EqualTo("model not drawn"));
            Assert.That(BattlePortraits.BlockReason(sinscale, true, true, false, false, true, 1.0), Is.EqualTo("no actor"));
            Assert.That(BattlePortraits.BlockReason(sinscale, true, true, true, false, true, 1.0), Is.EqualTo("hidden"));
            Assert.That(BattlePortraits.BlockReason(sinscale, true, true, true, true, false, 1.0), Is.EqualTo("nothing to draw"));
            Assert.That(BattlePortraits.BlockReason(sinscale, true, true, true, true, true, 0.10), Is.EqualTo("new"));
            Assert.That(BattlePortraits.BlockReason(new BattlerInfo { Index = 21, Slot = -1 }, true, true, true, true, true, 1.0), Is.EqualTo("no battler"));
        }

        [TestCase(false, null, 0)]
        [TestCase(true, null, 1)]
        [TestCase(false, "1", 1)]
        [TestCase(false, "3", 3)]
        [TestCase(true, "2", 2)]
        [TestCase(false, "0", 0)]
        [TestCase(false, "-1", 0)]
        [TestCase(false, "bad", 0)]
        public void BattleWinShortcutParsesFlagAndCount(bool flag, string arg, int expected)
        {
            Assert.That(FFXU.Runtime.BattleWinShortcut.ParseCount(flag, arg), Is.EqualTo(expected));
        }

        [Test]
        public void BattleWinGateRefusesReleaseAndPassesDevCalls()
        {
            // Release-flavoured call is refused without invoking native code.
            int calls = 0;
            bool releaseResult = FFXU.Interop.FfxGame.TryRequestBattleWin(false, () => { calls++; return true; });
            Assert.That(releaseResult, Is.False, "release build must refuse forced battle win");
            Assert.That(calls, Is.EqualTo(0), "release refusal must not invoke native");

            // Dev-flavoured call is passed through and forwards native's return value.
            bool devTrue = FFXU.Interop.FfxGame.TryRequestBattleWin(true, () => { calls++; return true; });
            Assert.That(devTrue, Is.True, "dev build must forward true from native");
            Assert.That(calls, Is.EqualTo(1));

            bool devFalse = FFXU.Interop.FfxGame.TryRequestBattleWin(true, () => { calls++; return false; });
            Assert.That(devFalse, Is.False, "dev build must forward false from native");
            Assert.That(calls, Is.EqualTo(2));

            // Null callback is safely refused.
            Assert.That(FFXU.Interop.FfxGame.TryRequestBattleWin(true, null!), Is.False);

            // Interop's compile-time flavour matches Runtime's BuildFlavor.
            Assert.That(FFXU.Interop.FfxGame.IsDevBuild, Is.EqualTo(FFXU.Runtime.BuildFlavor.IsDev));
            Assert.That(FFXU.Interop.FfxGame.IsDevBuild, Is.True, "EditMode runs as dev");

            // Instance-level gate: a release-configured FfxGame refuses even in the editor.
            using var releaseGame = new FFXU.Interop.FfxGame(allowDevBattleWin: false);
            Assert.That(releaseGame.AllowDevBattleWin, Is.False);
            Assert.That(releaseGame.RequestBattleWin(), Is.False);

            using var devGame = new FFXU.Interop.FfxGame(allowDevBattleWin: true);
            Assert.That(devGame.AllowDevBattleWin, Is.EqualTo(FFXU.Interop.FfxGame.IsDevBuild));
        }

        [Test]
        public void BattleWinShortcutLogsARefusalInReleaseBuildsOnly()
        {
            // Review B310: a release player asked for --battle-win says it refused instead of doing nothing silently.
            Assert.That(FFXU.Runtime.BattleWinShortcut.RefusalLine(isDev: false, count: 1),
                Does.StartWith("ffx battle-win: refused"));
            Assert.That(FFXU.Runtime.BattleWinShortcut.RefusalLine(isDev: true, count: 1), Is.Null, "dev builds run it");
            Assert.That(FFXU.Runtime.BattleWinShortcut.RefusalLine(isDev: false, count: 0), Is.Null, "not asked for");
        }

        [Test]
        public void BattleWinGateHasNoDirectImportOutsideInteropAndNoCallerInModding()
        {
            // Only FFXU.Interop.NativeMethods may P/Invoke ffxu_request_battle_win or ffxu_enable_dev_battle_win.
            var checkedAssemblies = new[]
            {
                typeof(FFXU.Interop.FfxGame).Assembly,
                typeof(FFXU.Runtime.BuildFlavor).Assembly,
                typeof(FFXU.Modding.ModHost).Assembly,
            };
            const System.Reflection.BindingFlags all =
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.DeclaredOnly;
            foreach (var asm in checkedAssemblies)
            {
                foreach (var type in asm.GetTypes())
                {
                    foreach (var m in type.GetMethods(all))
                    {
                        var attr = (System.Runtime.InteropServices.DllImportAttribute)Attribute.GetCustomAttribute(
                            m, typeof(System.Runtime.InteropServices.DllImportAttribute));
                        if (attr == null) continue;
                        string entry = string.IsNullOrEmpty(attr.EntryPoint) ? m.Name : attr.EntryPoint;
                        if (entry == "ffxu_request_battle_win" || entry == "ffxu_enable_dev_battle_win")
                        {
                            Assert.That(type.FullName, Is.EqualTo("FFXU.Interop.NativeMethods"),
                                $"unexpected direct P/Invoke of {entry} in {type.FullName}");
                        }
                    }
                }
            }

            // Lua modding assembly must not reference FfxGame.RequestBattleWin.
            var target = typeof(FFXU.Interop.FfxGame).GetMethod(nameof(FFXU.Interop.FfxGame.RequestBattleWin));
            Assert.That(target, Is.Not.Null);
            foreach (var type in typeof(FFXU.Modding.ModHost).Assembly.GetTypes())
            {
                foreach (var m in type.GetMethods(all))
                {
                    var body = m.GetMethodBody();
                    if (body == null) continue;
                    var il = body.GetILAsByteArray();
                    if (il == null) continue;
                    // Check every 4-byte metadata token following call (0x28) or callvirt (0x6f).
                    for (int i = 0; i + 4 < il.Length; i++)
                    {
                        if (il[i] != 0x28 && il[i] != 0x6f) continue;
                        int token = BitConverter.ToInt32(il, i + 1);
                        try
                        {
                            if (m.Module.ResolveMethod(token) == target)
                                Assert.Fail($"FFXU.Modding must not call FfxGame.RequestBattleWin (found in {type.FullName}.{m.Name})");
                        }
                        catch (ArgumentException) { }
                        catch (TypeLoadException) { }
                    }
                }
            }
        }

        [TestCase(100, 100, false, "Normal")]
        [TestCase(50, 100, false, "Normal")]
        [TestCase(49, 100, false, "Low")]
        [TestCase(26, 100, false, "Low")]
        [TestCase(25, 100, false, "Critical")]
        [TestCase(1, 100, false, "Critical")]
        [TestCase(0, 100, false, "Critical")]
        [TestCase(0, 100, true, "Ko")]
        [TestCase(40, 100, true, "Ko")]
        [TestCase(500, 999, false, "Normal")]
        [TestCase(499, 999, false, "Low")]
        [TestCase(250, 999, false, "Low")]
        [TestCase(249, 999, false, "Critical")]
        [TestCase(0, 0, false, "Critical")]
        [TestCase(0, 0, true, "Ko")]
        public void PartyHpThresholdsClassifyOrangeBelowHalfCriticalAtQuarterAndKoOverBoth(
            int hp, int maxHp, bool dead, string expected)
        {
            var want = (FFXU.Runtime.UI.BattleHudView.HpState)Enum.Parse(typeof(FFXU.Runtime.UI.BattleHudView.HpState), expected);
            Assert.That(FFXU.Runtime.UI.BattleHudView.ClassifyHp(hp, maxHp, dead), Is.EqualTo(want));
        }

        [Test]
        public void PartyGaugeTogglesHpClassesOnCrossingAndKoClearsOrange()
        {
            var parent = new UnityEngine.UIElements.VisualElement();
            var gauge = new FFXU.Runtime.UI.BattleHudView.Gauge(parent);
            var battler = new Battler { Index = 0, Exists = true, MaxHp = 100, Mp = 10, MaxMp = 10 };

            void Step(int hp, bool dead, FFXU.Runtime.UI.BattleHudView.HpState state, bool low, bool critical, bool ko)
            {
                battler.Hp = hp;
                battler.Dead = dead;
                gauge.Show("Tidus", battler, false, null);
                Assert.That(gauge.HpStateShown, Is.EqualTo(state), $"hp={hp}, dead={dead}");
                Assert.That(gauge.HasHpLowClass, Is.EqualTo(low), $"low class at hp={hp}, dead={dead}");
                Assert.That(gauge.HasHpCriticalClass, Is.EqualTo(critical), $"critical class at hp={hp}, dead={dead}");
                Assert.That(gauge.HasKoClass, Is.EqualTo(ko), $"ko class at hp={hp}, dead={dead}");
                Assert.That(gauge.HasHpLowClass && gauge.HasHpCriticalClass, Is.False, "low and critical are mutually exclusive");
            }

            Step(100, false, FFXU.Runtime.UI.BattleHudView.HpState.Normal, false, false, false);
            Step(50, false, FFXU.Runtime.UI.BattleHudView.HpState.Normal, false, false, false);
            Step(49, false, FFXU.Runtime.UI.BattleHudView.HpState.Low, true, false, false);
            Step(25, false, FFXU.Runtime.UI.BattleHudView.HpState.Critical, false, true, false);
            Step(0, false, FFXU.Runtime.UI.BattleHudView.HpState.Critical, false, true, false);
            Step(0, true, FFXU.Runtime.UI.BattleHudView.HpState.Ko, false, false, true);
            // revived below half: KO clears and orange returns; healed to 50%: normal returns
            Step(49, false, FFXU.Runtime.UI.BattleHudView.HpState.Low, true, false, false);
            Step(50, false, FFXU.Runtime.UI.BattleHudView.HpState.Normal, false, false, false);
            Step(100, false, FFXU.Runtime.UI.BattleHudView.HpState.Normal, false, false, false);
            // KO from low HP without an HP change still clears orange
            Step(40, false, FFXU.Runtime.UI.BattleHudView.HpState.Low, true, false, false);
            Step(40, true, FFXU.Runtime.UI.BattleHudView.HpState.Ko, false, false, true);

            // Both number and bar share the same colour per tier, and KO rules follow them in ffxu-battle.uss.
            string uss = System.IO.File.ReadAllText("Assets/FFXU/Runtime/UI/Resources/ffxu-battle.uss");
            int lowVal = uss.IndexOf(".party-hp-low .party-value-hp { color: #ffb044; }", StringComparison.Ordinal);
            int lowFill = uss.IndexOf(".party-hp-low .party-fill-hp { background-color: #ffb044; }", StringComparison.Ordinal);
            int critVal = uss.IndexOf(".party-hp-critical .party-value-hp { color: #ff9052; }", StringComparison.Ordinal);
            int critFill = uss.IndexOf(".party-hp-critical .party-fill-hp { background-color: #ff9052; }", StringComparison.Ordinal);
            int koVal = uss.IndexOf(".party-row.party-ko .party-value-hp { color: #ff9d8a; }", StringComparison.Ordinal);
            int koFill = uss.IndexOf(".party-row.party-ko .party-fill-hp { background-color: #ff9d8a; }", StringComparison.Ordinal);
            Assert.That(lowVal, Is.GreaterThanOrEqualTo(0));
            Assert.That(lowFill, Is.GreaterThanOrEqualTo(0));
            Assert.That(critVal, Is.GreaterThanOrEqualTo(0));
            Assert.That(critFill, Is.GreaterThanOrEqualTo(0));
            Assert.That(koVal, Is.GreaterThan(critVal), "KO number rule comes after low/critical");
            Assert.That(koFill, Is.GreaterThan(critFill), "KO bar rule comes after low/critical");
        }

        [Test]
        public void PartySwapButtonShowsGreysAndHidesByDepthWindowAndStatus()
        {
            // Depth 0 main page: allowed opens via A (0x1e); disallowed states show greyed with reason and send no key
            var ok = T.SwapState(targeting: false, depth: 0, window: 0, BattleView.SwapAvailability.Allowed);
            Assert.That((ok.Show, ok.Enabled, ok.Active, ok.Text, ok.Key), Is.EqualTo((true, true, false, "Party", T.SwapMainKey)));

            var noRes = T.SwapState(false, 0, 0, BattleView.SwapAvailability.NoReserve);
            Assert.That((noRes.Show, noRes.Enabled, noRes.Active, noRes.Reason, noRes.Key), Is.EqualTo((true, false, false, "no reserve", 0)));
            Assert.That(noRes.Text, Does.Contain("no reserve"));

            var locked = T.SwapState(false, 0, 0, BattleView.SwapAvailability.Forbidden);
            Assert.That((locked.Show, locked.Enabled, locked.Active, locked.Reason, locked.Key), Is.EqualTo((true, false, false, "forbidden", 0)));

            var aeon = T.SwapState(false, 0, 0, BattleView.SwapAvailability.AeonActive);
            Assert.That((aeon.Show, aeon.Enabled, aeon.Active, aeon.Reason, aeon.Key), Is.EqualTo((true, false, false, "aeon active", 0)));

            // Depth-1 side pages (0xc Left, 0xd Right): allowed opens via S/L1 (0x1f)
            var left = T.SwapState(false, 1, T.SpecialsWindow, BattleView.SwapAvailability.Allowed);
            Assert.That((left.Show, left.Enabled, left.Key), Is.EqualTo((true, true, T.SwapSideKey)));
            var right = T.SwapState(false, 1, T.RightWindow, BattleView.SwapAvailability.Allowed);
            Assert.That((right.Show, right.Enabled, right.Key), Is.EqualTo((true, true, T.SwapSideKey)));

            // Open Change window (0xa): lit active, does not send another key
            var open = T.SwapState(false, 1, T.ChangeWindow, BattleView.SwapAvailability.Allowed);
            Assert.That((open.Show, open.Enabled, open.Active, open.Key), Is.EqualTo((true, false, true, 0)));

            // Deeper submenus (Items, Black Magic, Weapon under 0xd), target window, and unknown/unavailable hide the button
            Assert.That(T.SwapState(false, 1, 4, BattleView.SwapAvailability.Allowed).Show, Is.False);
            Assert.That(T.SwapState(false, 2, 8, BattleView.SwapAvailability.Allowed).Show, Is.False);
            Assert.That(T.SwapState(true, 0, 0, BattleView.SwapAvailability.Allowed).Show, Is.False);
            Assert.That(T.SwapState(false, 0, 0, BattleView.SwapAvailability.Unknown).Show, Is.False);
            Assert.That(T.SwapState(false, 0, 0, BattleView.SwapAvailability.Unavailable).Show, Is.False);
        }

        [Test]
        public void BattleViewParsesV6SwapStatusGearCompareTargetListsAndReserveMembers()
        {
            // Minimal FXBV v6 packet: 76-byte header + 44-byte B80 gear compare + B92 target lists (1 party, 2 monster)
            // + B85 reserve members (2 members with raw statuses) cleanly chained in tail order.
            byte[] st0 = { 0x61, 0x62, 0x63 };
            byte[] st1 = { 0x70, 0x71 };
            int compareBytes = 44;
            int targetBytes = 4 * (1 + 2);
            int reserve0Bytes = 24 + (1 + st0.Length) + (1 + st1.Length);
            int reserve1Bytes = 24;
            var buf = new byte[76 + compareBytes + targetBytes + reserve0Bytes + reserve1Bytes];
            buf[0] = (byte)'F'; buf[1] = (byte)'X'; buf[2] = (byte)'B'; buf[3] = (byte)'V';
            buf[4] = 6; buf[6] = 76; // version 6, header 76
            buf[12] = 1; // in battle
            buf[40] = 72; // battler record size
            buf[51] = 0x80 | (byte)BattleView.SwapAvailability.Allowed;
            buf[68] = 1; buf[69] = 44; buf[70] = 20; // B80 gear comparison present
            buf[71] = 2; // B85 (v6): 2 reserve members after B92 target masks
            buf[72] = 1; buf[73] = 2; buf[74] = 0; buf[75] = 3; // B92 (v5+): 1 party, 2 monster, mode 0, hasLists|battleActive
            // Gear compare block at offset 76
            buf[76] = 0; buf[77] = 3; // weapon, has selected + worn
            buf[76 + 4] = 0x05; buf[76 + 5] = 0x50; // selected id 0x5005
            // B92 target lists immediately after compare
            int tAt = 76 + compareBytes;
            BitConverter.GetBytes(1u << 0).CopyTo(buf, tAt);
            BitConverter.GetBytes(1u << 21).CopyTo(buf, tAt + 4);
            BitConverter.GetBytes(1u << 20).CopyTo(buf, tAt + 8);
            // B85 reserve members immediately after B92 target lists
            int o = tAt + targetBytes;
            // Reserve 0 (Kimahri, index 3, Haste flag=4, OD 50/100, slot 2, HP 644/844, MP 78/118, 2 statuses)
            buf[o] = 3; buf[o + 1] = 4; buf[o + 2] = 50; buf[o + 3] = 100;
            buf[o + 4] = 2; buf[o + 5] = 0; buf[o + 6] = 2; buf[o + 7] = 0;
            BitConverter.GetBytes(644).CopyTo(buf, o + 8);
            BitConverter.GetBytes(844).CopyTo(buf, o + 12);
            BitConverter.GetBytes(78).CopyTo(buf, o + 16);
            BitConverter.GetBytes(118).CopyTo(buf, o + 20);
            int sAt = o + 24;
            buf[sAt++] = (byte)st0.Length; Array.Copy(st0, 0, buf, sAt, st0.Length); sAt += st0.Length;
            buf[sAt++] = (byte)st1.Length; Array.Copy(st1, 0, buf, sAt, st1.Length); sAt += st1.Length;
            // Reserve 1 (Yuna, index 1, KO flag=1, slot 1, HP 0/475, MP 84/84, 0 statuses)
            buf[sAt] = 1; buf[sAt + 1] = 1; buf[sAt + 4] = 1;
            BitConverter.GetBytes(0).CopyTo(buf, sAt + 8);
            BitConverter.GetBytes(475).CopyTo(buf, sAt + 12);
            BitConverter.GetBytes(84).CopyTo(buf, sAt + 16);
            BitConverter.GetBytes(84).CopyTo(buf, sAt + 20);

            var view = new BattleView();
            Assert.That(view.Parse(buf, buf.Length), Is.True);
            Assert.That(view.Compare.Open, Is.True);
            Assert.That(view.Compare.Selected.Id, Is.EqualTo(0x5005));
            Assert.That(view.BattleActive, Is.True);
            Assert.That(view.HasTargetLists, Is.True);
            Assert.That((view.PartyTargetCount, view.MonsterTargetCount), Is.EqualTo((1, 2)));
            Assert.That(view.PartyTargets[0], Is.EqualTo(1u << 0));
            Assert.That(view.MonsterTargets[0], Is.EqualTo(1u << 21));
            Assert.That(view.MonsterTargets[1], Is.EqualTo(1u << 20));
            Assert.That(view.SwapStatus, Is.EqualTo(BattleView.SwapAvailability.Allowed));
            Assert.That(view.ReserveCount, Is.EqualTo(2));
            var r0 = view.FindReserve(3);
            Assert.That(r0, Is.Not.Null);
            Assert.That((r0!.Index, r0.Haste, r0.Dead, r0.Limit, r0.LimitMax, r0.Slot), Is.EqualTo((3, true, false, 50, 100, 2)));
            Assert.That((r0.Hp, r0.MaxHp, r0.Mp, r0.MaxMp), Is.EqualTo((644, 844, 78, 118)));
            Assert.That(r0.Statuses.Count, Is.EqualTo(2));
            Assert.That(r0.Statuses[0], Is.EqualTo(st0));
            Assert.That(r0.Statuses[1], Is.EqualTo(st1));
            var r1 = view.FindReserve(1);
            Assert.That(r1, Is.Not.Null);
            Assert.That((r1!.Dead, r1.Hp, r1.MaxHp, r1.Statuses.Count), Is.EqualTo((true, 0, 475, 0)));

            // Truncated reserve tail is refused cleanly
            Assert.That(new BattleView().Parse(buf, buf.Length - 1), Is.False);

            // Older v3 (68B), v4 (72B), and v5 (76B without reserve) libraries all parse cleanly with 0 reserve members
            var v3 = new byte[68];
            v3[0] = (byte)'F'; v3[1] = (byte)'X'; v3[2] = (byte)'B'; v3[3] = (byte)'V';
            v3[4] = 3; v3[6] = 68; v3[12] = 1; v3[40] = 72;
            Assert.That(view.Parse(v3, v3.Length), Is.True);
            Assert.That(view.SwapStatus, Is.EqualTo(BattleView.SwapAvailability.Unknown));
            Assert.That(view.ReserveCount, Is.EqualTo(0));

            var v5 = new byte[76 + 4];
            v5[0] = (byte)'F'; v5[1] = (byte)'X'; v5[2] = (byte)'B'; v5[3] = (byte)'V';
            v5[4] = 5; v5[6] = 76; v5[12] = 1; v5[40] = 72;
            v5[71] = 2; // ignored on v5 so an older library never misreads tail bytes
            v5[72] = 1; v5[75] = 3;
            BitConverter.GetBytes(1u << 0).CopyTo(v5, 76);
            Assert.That(view.Parse(v5, v5.Length), Is.True);
            Assert.That(view.HasTargetLists, Is.True);
            Assert.That(view.PartyTargets[0], Is.EqualTo(1u << 0));
            Assert.That(view.ReserveCount, Is.EqualTo(0));
        }

        [Test]
        public void ConfirmClickLocksTargetUntilPickClosesAndPressReleaseDriftKeepsPressedBody()
        {
            // Confirming Cure on party member 0 locks AimWalk immediately (both while walking and after Confirm fires):
            // sweeping hover/click/list/CTB aims across enemy 20 sends nothing until the target window closes.
            var w = new AimWalk();
            w.Aim(0, true, 1.0);
            Assert.That(w.ConfirmLocked, Is.True);
            Assert.That(Walk(w, 2, 0, 2, 100), Is.EqualTo(CommandList.Confirm));
            Assert.That(w.ConfirmLocked, Is.True, "stays locked after Confirm until the game closes the pick");
            Assert.That(w.Want, Is.EqualTo(-1));

            // Even past ConfirmGap, hover and click aims on enemies (body, target list, CTB) are all blocked.
            w.Aim(20, false, 1.0 + AimWalk.ConfirmGap + 0.5);
            Assert.That(w.Want, Is.EqualTo(-1));
            Assert.That(Walk(w, 2, 0, 2, 110), Is.EqualTo(0));
            w.Aim(20, true, 1.0 + AimWalk.ConfirmGap + 1.0);
            Assert.That(w.Want, Is.EqualTo(-1));
            Assert.That(Walk(w, 2, 0, 2, 115), Is.EqualTo(0));

            // Closing the target pick (or starting the action) unlocks the next turn's pick.
            Assert.That(w.Tick(false, -1, 0, 0, 0, false, false, 2, 120, 3.0), Is.EqualTo(0));
            Assert.That(w.ConfirmLocked, Is.False);
            w.Aim(20, false, 3.1);
            Assert.That(w.Want, Is.EqualTo(20));

            // Whole-side ConfirmSide lock likewise blocks aims until PickClosed.
            w.LockConfirm(4.0, 200);
            Assert.That(w.ConfirmLocked, Is.True);
            w.Aim(0, true, 6.0);
            Assert.That(w.Want, Is.EqualTo(-1));
            // Stays locked if the game is paused (updates did not advance) or before ConfirmLockGiveUp.
            Assert.That(w.Tick(true, 0, 2, 0, 1u, true, true, 2, 200, 10.0), Is.EqualTo(0));
            Assert.That(w.ConfirmLocked, Is.True, "paused game does not prematurely release confirm lock");
            Assert.That(w.Tick(true, 0, 2, 0, 1u, true, true, 2, 200 + AimWalk.ConfirmLockUpdates, 4.5), Is.EqualTo(0));
            Assert.That(w.ConfirmLocked, Is.True, "stays locked before ConfirmLockGiveUp elapses");
            // If the game refuses/drops Confirm and the pick stays open past both time and update bounds, the lock releases.
            Assert.That(w.Tick(true, 0, 2, 0, 1u, true, true, 2, 200 + AimWalk.ConfirmLockUpdates, 4.0 + AimWalk.ConfirmLockGiveUp + 0.1), Is.EqualTo(0));
            Assert.That(w.ConfirmLocked, Is.False, "refused/dropped confirm releases lock instead of sticking forever");
            w.PickClosed();
            Assert.That(w.ConfirmLocked, Is.False);

            // Press on party member 0, drift onto enemy 20 while held, release on enemy 20 -> click is on 0 only.
            var press = new T.BodyPressTracker();
            Assert.That(press.Step(hovered: 0, overUi: false, pressed: true, isPressed: true, released: false), Is.EqualTo(0));
            Assert.That(press.Holding, Is.True);
            Assert.That(press.Step(hovered: 20, overUi: false, pressed: false, isPressed: true, released: false), Is.EqualTo(-1));
            Assert.That(press.Step(hovered: 20, overUi: false, pressed: false, isPressed: false, released: true), Is.EqualTo(-1));
            Assert.That(press.Holding, Is.False);

            // Press on empty space or UI then drag onto enemy 20 and release -> no click on 20.
            Assert.That(press.Step(hovered: -1, overUi: false, pressed: true, isPressed: true, released: false), Is.EqualTo(-1));
            Assert.That(press.Step(hovered: 20, overUi: false, pressed: false, isPressed: false, released: true), Is.EqualTo(-1));
            Assert.That(press.Step(hovered: 20, overUi: true, pressed: true, isPressed: true, released: false), Is.EqualTo(-1));
            Assert.That(press.Step(hovered: 20, overUi: false, pressed: false, isPressed: false, released: true), Is.EqualTo(-1));
        }

        [Test]
        public void BackTabShowsOnlyWhereCancelBacksOutOneLevel()
        {
            // Depth 0 main command window: Cancel does nothing -> hidden.
            Assert.That(T.ShowsBackTab(targeting: false, depth: 0, window: 0), Is.False);
            Assert.That(T.ShowsBackTab(targeting: false, depth: -1, window: 0), Is.False);
            // Depth 1 side pages (0xc Overdrive/Trigger, 0xd Equip/Escape): TOBtlGetSidePad ignores Cancel -> hidden.
            Assert.That(T.ShowsBackTab(targeting: false, depth: 1, window: T.SpecialsWindow), Is.False);
            Assert.That(T.ShowsBackTab(targeting: false, depth: 1, window: T.RightWindow), Is.False);
            // Depth 1 submenus where Cancel returns to main: Party (0xa), Items, Skill, Special, Magic, Summon -> shown.
            foreach (int win in new[] { T.ChangeWindow, 0x4, 0x5, 0x6, 0x7, 0x8, 0x9 })
                Assert.That(T.ShowsBackTab(targeting: false, depth: 1, window: win), Is.True, $"depth 1 win 0x{win:x}");
            // Depth 2+ sub-lists under side pages (Weapon, Armor, Overdrive, Trigger): Cancel returns to depth 1 -> shown.
            Assert.That(T.ShowsBackTab(targeting: false, depth: 2, window: T.RightWindow), Is.True);
            Assert.That(T.ShowsBackTab(targeting: false, depth: 2, window: T.SpecialsWindow), Is.True);
            Assert.That(T.ShowsBackTab(targeting: false, depth: 2, window: 0x10), Is.True);
            // Target window at any depth: Cancel backs out -> shown.
            Assert.That(T.ShowsBackTab(targeting: true, depth: 0, window: 0), Is.True);
            Assert.That(T.ShowsBackTab(targeting: true, depth: 1, window: 0x6), Is.True);
            Assert.That(T.ShowsBackTab(targeting: true, depth: 2, window: T.SpecialsWindow), Is.True);
        }
    }
}
