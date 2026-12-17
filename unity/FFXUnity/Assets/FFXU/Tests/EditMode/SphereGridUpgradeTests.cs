#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.SphereGrid;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    /// <summary>
    /// Comprehensive EditMode tests for the upgraded Sphere Grid stack: FXSB board encoding/parsing &amp; zero-alloc
    /// seams, Move/Sweep/Stop-DP/Cursor planners, B29 input-tapping driver, Standard/Expert character regions,
    /// procedural icon atlas, and upgraded view zoom tiers.
    /// </summary>
    [TestFixture]
    public sealed class SphereGridUpgradeTests
    {
        // Shared panel.bin kind indices for synthetic test boards.
        private const ushort KindEmpty = 0;
        private const ushort KindStr4 = 1;
        private const ushort KindDef2 = 2;
        private const ushort KindMag3 = 3;
        private const ushort KindMDef1 = 4;
        private const ushort KindAgi2 = 5;
        private const ushort KindLuck1 = 6;
        private const ushort KindHp200 = 7;
        private const ushort KindMp40 = 8;
        private const ushort KindAbility = 9;
        private const ushort KindLock1 = 10;
        private const ushort KindLock2 = 11;
        private const ushort KindLock3 = 12;
        private const ushort KindLock4 = 13;

        // Shared FFX sphere item IDs.
        private const ushort ItemPower = 0x2046;
        private const ushort ItemMana = 0x2047;
        private const ushort ItemSpeed = 0x2048;
        private const ushort ItemAbility = 0x2049;
        private const ushort ItemFortune = 0x204a;
        private const ushort ItemLv1Key = 0x2053;
        private const ushort ItemLv2Key = 0x2054;
        private const ushort ItemLv3Key = 0x2055;
        private const ushort ItemLv4Key = 0x2056;
        private const ushort ItemMaster = 0x205d;

        private static void PopulateStandardKinds(SphereGridBoard board)
        {
            board.SetKind(KindEmpty, bits: 0x0000, amount: 0, command: 0, glyph: 0x01);
            board.SetKind(KindStr4, bits: 0x0001, amount: 4, command: 0, glyph: 0x02);
            board.SetKind(KindDef2, bits: 0x0002, amount: 2, command: 0, glyph: 0x04);
            board.SetKind(KindMag3, bits: 0x0004, amount: 3, command: 0, glyph: 0x03);
            board.SetKind(KindMDef1, bits: 0x0008, amount: 1, command: 0, glyph: 0x05);
            board.SetKind(KindAgi2, bits: 0x0010, amount: 2, command: 0, glyph: 0x09);
            board.SetKind(KindLuck1, bits: 0x0020, amount: 1, command: 0, glyph: 0x08);
            board.SetKind(KindHp200, bits: 0x0100, amount: 4, command: 0, glyph: 0x0a);
            board.SetKind(KindMp40, bits: 0x0200, amount: 8, command: 0, glyph: 0x0b);
            board.SetKind(KindAbility, bits: 0x0400, amount: 0, command: 0x3001, glyph: 0x0e);
            board.SetKind(KindLock1, bits: 0x8000, amount: 0, command: 0, glyph: 0x12);
            board.SetKind(KindLock2, bits: 0x8000, amount: 0, command: 0, glyph: 0x11);
            board.SetKind(KindLock3, bits: 0x8000, amount: 0, command: 0, glyph: 0x00);
            board.SetKind(KindLock4, bits: 0x8000, amount: 0, command: 0, glyph: 0x10);
        }

        private static void PopulateOrdinarySpheres(SphereGridBoard board, byte power, byte mana, byte speed,
            byte ability, byte fortune)
        {
            board.AddSphere(ItemPower, sphereId: 0, count: power, behaviour: 1, activates: 0x0103, range: 1, special: 0);
            board.AddSphere(ItemMana, sphereId: 1, count: mana, behaviour: 1, activates: 0x020c, range: 1, special: 0);
            board.AddSphere(ItemSpeed, sphereId: 2, count: speed, behaviour: 1, activates: 0x00d0, range: 1, special: 0);
            board.AddSphere(ItemAbility, sphereId: 3, count: ability, behaviour: 1, activates: 0x0400, range: 1, special: 0);
            board.AddSphere(ItemFortune, sphereId: 4, count: fortune, behaviour: 1, activates: 0x0020, range: 1, special: 0);
        }

        private static void PopulateKeyAndMasterSpheres(SphereGridBoard board, byte keyCount = 9, byte masterCount = 9)
        {
            board.AddSphere(ItemLv1Key, sphereId: 13, count: keyCount, behaviour: 1, activates: 0x8000, range: 1, special: 1);
            board.AddSphere(ItemLv2Key, sphereId: 14, count: keyCount, behaviour: 1, activates: 0x8000, range: 1, special: 2);
            board.AddSphere(ItemLv3Key, sphereId: 15, count: keyCount, behaviour: 1, activates: 0x8000, range: 1, special: 3);
            board.AddSphere(ItemLv4Key, sphereId: 16, count: keyCount, behaviour: 1, activates: 0x8000, range: 1, special: 4);
            board.AddSphere(ItemMaster, sphereId: 23, count: masterCount, behaviour: 1, activates: 0x07ff, range: 0x20, special: 0);
        }

        // =========================================================================
        // 1. Board binary round-trip & invariants
        // =========================================================================

        [Test]
        public void BoardBinaryRoundTripPreservesAllFieldsAdjacencyAndBounds()
        {
            var src = new SphereGridBoard();
            src.ResetSynthetic(gridKind: 1, joinedMask: 0x55);
            src.Update = 0x12345678u;
            src.Open = true;
            src.TexSet = 2;
            src.CurrentChr = 3;
            src.Zoom = 2;
            src.Tilt = 1;
            src.FadeFrame = 28;
            src.BusyFlags = SphereGridBoard.BusyTargetPulse | SphereGridBoard.BusyItemFrameTween;
            src.CmdPanelLocked = SphereGridBoard.CmdUseLocked;
            src.StateRva = SphereGridBoard.RvaChooseMove;
            src.SavedStateRva = SphereGridBoard.RvaHelp;
            src.CursorNode = 2;
            src.MoveStart = 0;
            src.MoveTarget = 3;
            src.SelectedSphereItem = ItemPower;
            src.PendingSlv = 7;
            src.CamX = -12.5f;
            src.CamY = 44.25f;

            PopulateStandardKinds(src);
            PopulateOrdinarySpheres(src, power: 11, mana: 7, speed: 5, ability: 3, fortune: 2);
            PopulateKeyAndMasterSpheres(src, keyCount: 4, masterCount: 1);

            src.AddCluster(-40, 25, mahoKind: 3);
            src.AddCluster(120, -60, mahoKind: 9);

            // Nodes: include negative coords and an unused (Kind=0xffff) outlier that must be excluded from bounds.
            src.AddNode(-50, -30, KindEmpty, cluster: 0, actMask: 0x01, flags: 0x01, moveCost: 0);
            src.AddNode(0, 10, KindStr4, cluster: 0, actMask: 0x05, flags: 0x02, moveCost: 4);
            src.AddNode(60, 20, KindHp200, cluster: 1, actMask: 0x00, flags: 0x03, moveCost: 5);
            src.AddNode(110, 80, KindLock2, cluster: 1, actMask: 0x00, flags: 0x00, moveCost: 0xffff);
            src.AddNode(9999, -9999, 0xffff, cluster: 0, actMask: 0x00, flags: 0x00, moveCost: 0xffff);

            // Links: mix of straight (Anchor=0xffff) and curved (Anchor=0,1), plus Travelled and Flags.
            src.AddLink(0, 1, anchor: 0xffff, travelled: 0x01, flags: BoardLink.FlagPendingMove);
            src.AddLink(1, 2, anchor: 0, travelled: 0x03, flags: 0x00);
            src.AddLink(2, 3, anchor: 1, travelled: 0x00, flags: BoardLink.FlagLockBlocked);
            src.AddLink(0, 2, anchor: 0xffff, travelled: 0x04, flags: 0x00);

            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
            {
                src.Characters[c] = new BoardCharacter
                {
                    Node = (ushort)(c % 4),
                    SlvAvail = (byte)(10 + c),
                    SlvSpent = (byte)(20 + c),
                    WorldX = -100f + c * 33.5f,
                    WorldY = 50f - c * 12.25f,
                    Radius = 8.5f + c,
                };
            }

            var buf = new byte[SphereGridBoard.Bytes];
            int written = src.Encode(buf);
            Assert.That(written, Is.EqualTo(SphereGridBoard.Bytes));

            var dst = new SphereGridBoard();
            Assert.That(dst.Parse(buf, buf.Length), Is.True);

            // Header fields
            Assert.That(dst.Update, Is.EqualTo(src.Update));
            Assert.That(dst.Open, Is.True);
            Assert.That(dst.GridKind, Is.EqualTo(1));
            Assert.That(dst.TexSet, Is.EqualTo(2));
            Assert.That(dst.CurrentChr, Is.EqualTo(3));
            Assert.That(dst.JoinedMask, Is.EqualTo(0x55));
            Assert.That(dst.IsJoined(0), Is.True);
            Assert.That(dst.IsJoined(1), Is.False);
            Assert.That(dst.IsJoined(2), Is.True);
            Assert.That(dst.Zoom, Is.EqualTo(2));
            Assert.That(dst.Tilt, Is.EqualTo(1));
            Assert.That(dst.FadeFrame, Is.EqualTo(28));
            Assert.That(dst.Fading, Is.False);
            Assert.That(dst.BusyFlags, Is.EqualTo(src.BusyFlags));
            Assert.That(dst.TargetPulse, Is.True);
            Assert.That(dst.ItemFrameTween, Is.True);
            Assert.That(dst.Busy, Is.False);
            Assert.That(dst.CmdPanelLocked, Is.EqualTo(SphereGridBoard.CmdUseLocked));
            Assert.That(dst.UseLocked, Is.True);
            Assert.That(dst.MoveLocked, Is.False);
            Assert.That(dst.StateRva, Is.EqualTo(SphereGridBoard.RvaChooseMove));
            Assert.That(dst.SavedStateRva, Is.EqualTo(SphereGridBoard.RvaHelp));
            Assert.That(dst.CursorNode, Is.EqualTo(2));
            Assert.That(dst.MoveStart, Is.EqualTo(0));
            Assert.That(dst.MoveTarget, Is.EqualTo(3));
            Assert.That(dst.SelectedSphereItem, Is.EqualTo(ItemPower));
            Assert.That(dst.PendingSlv, Is.EqualTo(7));
            Assert.That(dst.CamX, Is.EqualTo(-12.5f));
            Assert.That(dst.CamY, Is.EqualTo(44.25f));

            // Counts
            Assert.That(dst.ClusterCount, Is.EqualTo(2));
            Assert.That(dst.NodeCount, Is.EqualTo(5));
            Assert.That(dst.LinkCount, Is.EqualTo(4));
            Assert.That(dst.KindCount, Is.EqualTo(14));
            Assert.That(dst.SphereCount, Is.EqualTo(10));

            // Characters
            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
            {
                Assert.That(dst.Characters[c].Node, Is.EqualTo(src.Characters[c].Node));
                Assert.That(dst.Characters[c].SlvAvail, Is.EqualTo(src.Characters[c].SlvAvail));
                Assert.That(dst.Characters[c].SlvSpent, Is.EqualTo(src.Characters[c].SlvSpent));
                Assert.That(dst.Characters[c].WorldX, Is.EqualTo(src.Characters[c].WorldX));
                Assert.That(dst.Characters[c].WorldY, Is.EqualTo(src.Characters[c].WorldY));
                Assert.That(dst.Characters[c].Radius, Is.EqualTo(src.Characters[c].Radius));
            }

            // Clusters
            Assert.That((dst.Clusters[0].X, dst.Clusters[0].Y, dst.Clusters[0].MahoKind), Is.EqualTo(((short)-40, (short)25, (ushort)3)));
            Assert.That((dst.Clusters[1].X, dst.Clusters[1].Y, dst.Clusters[1].MahoKind), Is.EqualTo(((short)120, (short)-60, (ushort)9)));

            // Nodes & helpers
            Assert.That(dst.Nodes[1].Valid, Is.True);
            Assert.That(dst.Nodes[1].Selectable, Is.True);
            Assert.That(dst.Nodes[1].IsActivatedBy(0), Is.True);
            Assert.That(dst.Nodes[1].IsActivatedBy(2), Is.True);
            Assert.That(dst.Nodes[1].IsActivatedByOther(0), Is.True);
            Assert.That(dst.Nodes[0].IsActivatedByOther(0), Is.False);
            Assert.That(dst.Nodes[1].MoveCostSlv, Is.EqualTo(1));
            Assert.That(dst.Nodes[2].MoveCostSlv, Is.EqualTo(2));
            Assert.That(dst.Nodes[3].MoveCostSlv, Is.EqualTo(-1));
            Assert.That(dst.Nodes[4].Valid, Is.False);

            // Links (curved & straight)
            Assert.That(dst.Links[0].HasAnchor, Is.False);
            Assert.That(dst.Links[0].Anchor, Is.EqualTo(0xffff));
            Assert.That(dst.Links[0].IsTravelledBy(0), Is.True);
            Assert.That(dst.Links[0].Flags, Is.EqualTo(BoardLink.FlagPendingMove));

            Assert.That(dst.Links[1].HasAnchor, Is.True);
            Assert.That(dst.Links[1].Anchor, Is.EqualTo(0));
            Assert.That(dst.Links[1].IsTravelledBy(0), Is.True);
            Assert.That(dst.Links[1].IsTravelledBy(1), Is.True);

            Assert.That(dst.Links[2].HasAnchor, Is.True);
            Assert.That(dst.Links[2].Anchor, Is.EqualTo(1));
            Assert.That(dst.Links[2].Flags, Is.EqualTo(BoardLink.FlagLockBlocked));

            // CSR adjacency: strictly ascending link-index order per node
            Assert.That(dst.NeighborLinkCount(0), Is.EqualTo(2));
            Assert.That(dst.NeighborLinkAt(0, 0), Is.EqualTo(0));
            Assert.That(dst.NeighborLinkAt(0, 1), Is.EqualTo(3));
            Assert.That(dst.NeighborLinkCount(2), Is.EqualTo(3));
            Assert.That(dst.NeighborLinkAt(2, 0), Is.EqualTo(1));
            Assert.That(dst.NeighborLinkAt(2, 1), Is.EqualTo(2));
            Assert.That(dst.NeighborLinkAt(2, 2), Is.EqualTo(3));
            Assert.That(dst.OtherEnd(1, 2), Is.EqualTo(1));
            Assert.That(dst.AreLinked(0, 2), Is.True);
            Assert.That(dst.AreLinked(0, 3), Is.False);

            // Bounds exclude unused Kind=0xffff outlier at (9999, -9999)
            Assert.That(dst.BoundsMin, Is.EqualTo(new Vector2(-50f, -30f)));
            Assert.That(dst.BoundsMax, Is.EqualTo(new Vector2(110f, 80f)));

            // Sphere stock & classification
            Assert.That(dst.SphereHeldCount(ItemPower), Is.EqualTo(11));
            Assert.That(dst.SphereHeldCount(ItemLv1Key), Is.EqualTo(4));
            Assert.That(dst.SphereHeldCount(ItemMaster), Is.EqualTo(1));
            Assert.That(dst.TryFindSphere(ItemPower, out int pIdx), Is.True);
            Assert.That(dst.Spheres[pIdx].IsOrdinaryActivator, Is.True);
            Assert.That(dst.Spheres[pIdx].IsKeySphere, Is.False);
            Assert.That(dst.Spheres[pIdx].IsAnywhere, Is.False);
            Assert.That(dst.TryFindSphere(ItemLv2Key, out int kIdx), Is.True);
            Assert.That(dst.Spheres[kIdx].IsKeySphere, Is.True);
            Assert.That(dst.Spheres[kIdx].IsOrdinaryActivator, Is.False);
            Assert.That(dst.TryFindSphere(ItemMaster, out int mIdx), Is.True);
            Assert.That(dst.Spheres[mIdx].IsAnywhere, Is.True);
            Assert.That(dst.Spheres[mIdx].IsOrdinaryActivator, Is.False);

            // Kind lookup semantics (TryGetKind falls back to Kinds[0] on out-of-range valid id; TryGetExactKind does not)
            Assert.That(dst.TryGetKind(KindHp200, out BoardKind hpKind), Is.True);
            Assert.That(hpKind.DisplayAmount, Is.EqualTo(200));
            Assert.That(dst.TryGetKind(99, out BoardKind fallbackKind), Is.True);
            Assert.That(fallbackKind.Bits, Is.EqualTo(dst.Kinds[0].Bits));
            Assert.That(dst.TryGetExactKind(99, out _), Is.False);
            Assert.That(dst.TryGetKind(0xffff, out _), Is.False);
            Assert.That(dst.TryGetKind(0xff, out _), Is.False);
        }

        [Test]
        public void BoardKindLockLevelsHpMpScalingAndShortBadgesMatchGameRules()
        {
            var lock1 = new BoardKind { Bits = 0x8000, Glyph = 0x12 };
            var lock2 = new BoardKind { Bits = 0x8000, Glyph = 0x11 };
            var lock3 = new BoardKind { Bits = 0x8000, Glyph = 0x00 };
            var lock4 = new BoardKind { Bits = 0x8000, Glyph = 0x10 };
            var lockUnknown = new BoardKind { Bits = 0x8000, Glyph = 0x05 };

            Assert.That((lock1.IsLock, lock1.LockLevel, lock1.ShortStatBadge(), lock1.EffectLabel(), lock1.HasBasicGain),
                Is.EqualTo((true, 1, "Lv.1", "Lv.1 Lock", false)));
            Assert.That((lock2.IsLock, lock2.LockLevel, lock2.ShortStatBadge(), lock2.EffectLabel()),
                Is.EqualTo((true, 2, "Lv.2", "Lv.2 Lock")));
            Assert.That((lock3.IsLock, lock3.LockLevel, lock3.ShortStatBadge(), lock3.EffectLabel()),
                Is.EqualTo((true, 3, "Lv.3", "Lv.3 Lock")));
            Assert.That((lock4.IsLock, lock4.LockLevel, lock4.ShortStatBadge(), lock4.EffectLabel()),
                Is.EqualTo((true, 4, "Lv.4", "Lv.4 Lock")));
            Assert.That((lockUnknown.IsLock, lockUnknown.LockLevel, lockUnknown.ShortStatBadge(), lockUnknown.EffectLabel()),
                Is.EqualTo((true, 0, "Lock", "Lock")));

            // HP scales x50, MP scales x5, other stats scale x1.
            var hp200 = new BoardKind { Bits = 0x0100, Amount = 4, Glyph = 0x0a };
            var hp300 = new BoardKind { Bits = 0x0100, Amount = 6, Glyph = 0x0a };
            var hp250 = new BoardKind { Bits = 0x0100, Amount = 5, Glyph = 0x0a };
            var mp20 = new BoardKind { Bits = 0x0200, Amount = 4, Glyph = 0x0b };
            var mp40 = new BoardKind { Bits = 0x0200, Amount = 8, Glyph = 0x0b };
            var str4 = new BoardKind { Bits = 0x0001, Amount = 4, Glyph = 0x02 };
            var ability = new BoardKind { Bits = 0x0400, Amount = 0, Command = 0x3036, Glyph = 0x0c };
            var empty = new BoardKind { Bits = 0x0000, Amount = 0, Glyph = 0x01 };

            Assert.That((hp200.DisplayAmount, hp200.ShortStatBadge(), hp200.EffectLabel(), hp200.HasBasicGain),
                Is.EqualTo((200, "+200", "HP +200", true)));
            Assert.That((hp300.DisplayAmount, hp300.ShortStatBadge()), Is.EqualTo((300, "+300")));
            Assert.That((hp250.DisplayAmount, hp250.ShortStatBadge()), Is.EqualTo((250, "+250")));
            Assert.That((mp20.DisplayAmount, mp20.ShortStatBadge(), mp20.EffectLabel()),
                Is.EqualTo((20, "+20", "MP +20")));
            Assert.That((mp40.DisplayAmount, mp40.ShortStatBadge(), mp40.EffectLabel()),
                Is.EqualTo((40, "+40", "MP +40")));
            Assert.That((str4.DisplayAmount, str4.ShortStatBadge(), str4.EffectLabel()),
                Is.EqualTo((4, "+4", "Strength +4")));
            Assert.That((ability.IsAbility, ability.ShortStatBadge(), ability.EffectLabel(), ability.HasBasicGain),
                Is.EqualTo((true, "", "Ability", true)));
            Assert.That((empty.IsEmpty, empty.ShortStatBadge(), empty.EffectLabel(), empty.HasBasicGain),
                Is.EqualTo((true, "", "Empty", false)));
        }

        [Test]
        public void BoardClassifyModeResolvesAllInteractivePanelsAndEngineStateRvas()
        {
            var board = new SphereGridBoard();
            var panel = new SphereGridPanel();

            board.ResetSynthetic();
            board.Open = false;
            Assert.That(board.ClassifyMode(panel), Is.EqualTo(SphereGridMode.Closed));

            board.Open = true;
            panel.Open = false;

            // Engine state RVAs without open interactive panel
            board.StateRva = SphereGridBoard.RvaHelp;
            Assert.That(board.ClassifyMode(panel), Is.EqualTo(SphereGridMode.Browse));
            board.StateRva = SphereGridBoard.RvaSelectHoming;
            Assert.That(board.ClassifyMode(panel), Is.EqualTo(SphereGridMode.SelectHoming));
            board.StateRva = SphereGridBoard.RvaHomeOnNode;
            Assert.That(board.ClassifyMode(panel), Is.EqualTo(SphereGridMode.Homing));
            board.StateRva = SphereGridBoard.RvaChooseMove;
            Assert.That(board.ClassifyMode(panel), Is.EqualTo(SphereGridMode.ChooseMoveTarget));
            board.StateRva = SphereGridBoard.RvaMoving;
            Assert.That(board.ClassifyMode(panel), Is.EqualTo(SphereGridMode.Moving));
            board.StateRva = SphereGridBoard.RvaOpenActivate;
            Assert.That(board.ClassifyMode(panel), Is.EqualTo(SphereGridMode.ConfirmMove));
            board.StateRva = SphereGridBoard.RvaItemTarget;
            Assert.That(board.ClassifyMode(panel), Is.EqualTo(SphereGridMode.ItemTarget));
            board.StateRva = SphereGridBoard.RvaRestoreSaved;
            Assert.That(board.ClassifyMode(panel), Is.EqualTo(SphereGridMode.Activating));
            board.StateRva = SphereGridBoard.RvaChangingNode;
            Assert.That(board.ClassifyMode(panel), Is.EqualTo(SphereGridMode.ChangingNode));
            board.StateRva = SphereGridBoard.RvaWarping;
            Assert.That(board.ClassifyMode(panel), Is.EqualTo(SphereGridMode.Warping));

            // Fallback to SavedStateRva when StateRva is 0
            board.StateRva = 0;
            board.SavedStateRva = SphereGridBoard.RvaItemTarget;
            Assert.That(board.ClassifyMode(panel), Is.EqualTo(SphereGridMode.ItemTarget));

            // Interactive panels take priority
            board.StateRva = SphereGridBoard.RvaHelp;
            board.SavedStateRva = 0;
            panel.Open = true;
            panel.Shown = true;

            panel.Panel = SphereGridPanel.CommandPanel;
            panel.Handler = SphereGridBoard.HandlerCommand;
            Assert.That(board.ClassifyMode(panel), Is.EqualTo(SphereGridMode.CommandPanel));

            panel.Panel = SphereGridPanel.ItemsPanel;
            panel.Handler = SphereGridBoard.HandlerItems;
            Assert.That(board.ClassifyMode(panel), Is.EqualTo(SphereGridMode.ItemsPanel));

            panel.Panel = SphereGridPanel.ConfirmPanel;
            panel.Handler = SphereGridBoard.HandlerActivate;
            Assert.That(board.ClassifyMode(panel), Is.EqualTo(SphereGridMode.ConfirmMove));

            panel.Handler = SphereGridBoard.HandlerQuit;
            Assert.That(board.ClassifyMode(panel), Is.EqualTo(SphereGridMode.QuitConfirm));

            // Shown non-interactive help pages (6, 1..5) with handler == 0 stay Browse
            panel.Panel = 6;
            panel.Handler = 0;
            Assert.That(board.ClassifyMode(panel), Is.EqualTo(SphereGridMode.Browse));

            panel.Panel = 3;
            panel.Handler = 0;
            Assert.That(board.ClassifyMode(panel), Is.EqualTo(SphereGridMode.Browse));

            // Unknown interactive panel with non-zero handler classifies as OtherPanel
            panel.Panel = 9;
            panel.Handler = 0x00656999u;
            Assert.That(board.ClassifyMode(panel), Is.EqualTo(SphereGridMode.OtherPanel));
        }

        [Test]
        public void BoardParseRejectsInvalidMagicShortBufferAndBadVersionAndClearsOpen()
        {
            var src = new SphereGridBoard();
            src.ResetSynthetic();
            PopulateStandardKinds(src);
            src.AddNode(0, 0, KindEmpty);

            var valid = new byte[SphereGridBoard.Bytes];
            Assert.That(src.Encode(valid), Is.EqualTo(SphereGridBoard.Bytes));

            var dst = new SphereGridBoard();

            // Null & short buffers clear Open
            Assert.That(dst.Parse(valid, valid.Length), Is.True);
            Assert.That(dst.Open, Is.True);
            Assert.That(dst.Parse(null, SphereGridBoard.Bytes), Is.False);
            Assert.That(dst.Open, Is.False);

            Assert.That(dst.Parse(valid, valid.Length), Is.True);
            Assert.That(dst.Parse(valid, SphereGridBoard.Bytes - 1), Is.False);
            Assert.That(dst.Open, Is.False);

            Assert.That(dst.Parse(valid, valid.Length), Is.True);
            Assert.That(dst.Parse(new byte[64], SphereGridBoard.Bytes), Is.False);
            Assert.That(dst.Open, Is.False);

            // Bad magic
            var badMagic = (byte[])valid.Clone();
            badMagic[3] = (byte)'G';
            Assert.That(dst.Parse(valid, valid.Length), Is.True);
            Assert.That(dst.Parse(badMagic, badMagic.Length), Is.False);
            Assert.That(dst.Open, Is.False);

            // Bad version (offset 4..5)
            var badVersion = (byte[])valid.Clone();
            badVersion[4] = 2;
            badVersion[5] = 0;
            Assert.That(dst.Parse(valid, valid.Length), Is.True);
            Assert.That(dst.Parse(badVersion, badVersion.Length), Is.False);
            Assert.That(dst.Open, Is.False);

            // Declared record size smaller than SphereGridBoard.Bytes (offset 6..9)
            var badSize = (byte[])valid.Clone();
            badSize[6] = 0;
            badSize[7] = 1;
            badSize[8] = 0;
            badSize[9] = 0;
            Assert.That(dst.Parse(valid, valid.Length), Is.True);
            Assert.That(dst.Parse(badSize, badSize.Length), Is.False);
            Assert.That(dst.Open, Is.False);
        }

        [Test]
        public void RepeatedParseClassifyModeAndRegionsGetOrComputeAllocateZeroMemory()
        {
            var src = new SphereGridBoard();
            src.ResetSynthetic(gridKind: 0, joinedMask: 0x07);
            PopulateStandardKinds(src);
            PopulateOrdinarySpheres(src, power: 5, mana: 5, speed: 5, ability: 5, fortune: 5);
            src.AddCluster(0, 0);
            src.AddNode(0, 0, KindEmpty, cluster: 0);
            src.AddNode(30, 0, KindStr4, cluster: 0);
            src.AddNode(60, 0, KindHp200, cluster: 0);
            src.AddLink(0, 1);
            src.AddLink(1, 2);
            src.SetCharacter(0, node: 0, slvAvail: 5);

            var buf = new byte[SphereGridBoard.Bytes];
            Assert.That(src.Encode(buf), Is.EqualTo(SphereGridBoard.Bytes));

            var board = new SphereGridBoard();
            var panel = new SphereGridPanel { Open = false };
            SphereGridRegionMap? cachedRegions = null;
            SphereGridMode lastMode = SphereGridMode.Closed;
            SphereGridRegionMap? lastMap = null;

            Action step = () =>
            {
                if (!board.Parse(buf, buf.Length))
                    throw new InvalidOperationException("Parse failed");
                lastMode = board.ClassifyMode(panel);
                lastMap = SphereGridRegions.GetOrCompute(board, ref cachedRegions);
            };

            // Warm once so adjacency, region cache, and JIT settle.
            step();
            SphereGridRegionMap? warmedMap = cachedRegions;

            int allocs = Allocations.Least(step);
            Assert.That(allocs, Is.EqualTo(0), "Repeated Parse + ClassifyMode + GetOrCompute must not allocate");
            Assert.That(lastMode, Is.EqualTo(SphereGridMode.Browse));
            Assert.That(lastMap, Is.SameAs(warmedMap));
        }

        // =========================================================================
        // 2. Move planner
        // =========================================================================

        [Test]
        public void WalkCharges1PerTravelled4PerUnlitAndBlocksLocks()
        {
            var board = new SphereGridBoard();
            board.ResetSynthetic(gridKind: 0, joinedMask: 0x03);
            PopulateStandardKinds(board);

            // 0 --(trav chr0)--> 1 --(trav chr0)--> 2 --(unlit)--> 3
            // 1 --(unlit)--> 4 (Lv.1 Lock) --(unlit)--> 5 (Str +4)
            // 0 --(trav chr1 only)--> 6 (Def +2)
            board.AddNode(0, 0, KindEmpty);
            board.AddNode(30, 0, KindStr4);
            board.AddNode(60, 0, KindStr4);
            board.AddNode(90, 0, KindStr4);
            board.AddNode(30, 30, KindLock1);
            board.AddNode(30, 60, KindStr4);
            board.AddNode(0, -30, KindDef2);

            board.AddLink(0, 1, travelled: 0x01); // chr 0 travelled
            board.AddLink(1, 2, travelled: 0x01); // chr 0 travelled
            board.AddLink(2, 3, travelled: 0x00); // unlit
            board.AddLink(1, 4, travelled: 0x00); // touches lock
            board.AddLink(4, 5, travelled: 0x00); // behind lock
            board.AddLink(0, 6, travelled: 0x02); // chr 1 travelled only

            board.SetCharacter(0, node: 0, slvAvail: 10);
            board.SetCharacter(1, node: 0, slvAvail: 10);

            int[] costChr0 = SphereGridPlanner.Walk(board, chr: 0, limit: int.MaxValue);
            Assert.That(costChr0[0], Is.EqualTo(0));
            Assert.That(costChr0[1], Is.EqualTo(1));
            Assert.That(costChr0[2], Is.EqualTo(2));
            Assert.That(costChr0[3], Is.EqualTo(6));
            Assert.That(costChr0[4], Is.EqualTo(int.MaxValue), "Lock node must block passage");
            Assert.That(costChr0[5], Is.EqualTo(int.MaxValue), "Node behind lock must be unreachable");
            Assert.That(costChr0[6], Is.EqualTo(4), "Other character's travelled bit must not discount chr 0");

            // Pruned walk limit
            int[] pruned = SphereGridPlanner.Walk(board, chr: 0, limit: 2);
            Assert.That(pruned[2], Is.EqualTo(2));
            Assert.That(pruned[3], Is.EqualTo(int.MaxValue));

            // Character 1 gets travelled discount on link 5 (0 -> 6)
            int[] costChr1 = SphereGridPlanner.Walk(board, chr: 1, limit: int.MaxValue);
            Assert.That(costChr1[6], Is.EqualTo(1));
            Assert.That(costChr1[1], Is.EqualTo(4));
        }

        [Test]
        public void WalkedPathAndReconstructGameMovePathFollowAscendingLinkIndexTieBreak()
        {
            // Diamond where both paths 0->1->3 and 0->2->3 have identical cost (8),
            // but at node 3, link 2 (to node 2) has a LOWER link index than link 3 (to node 1).
            var board = new SphereGridBoard();
            board.ResetSynthetic(gridKind: 0, joinedMask: 0x01);
            PopulateStandardKinds(board);

            board.AddNode(0, 0, KindEmpty, moveCost: 0);
            board.AddNode(30, -20, KindStr4, moveCost: 4);
            board.AddNode(30, 20, KindStr4, moveCost: 4);
            board.AddNode(60, 0, KindStr4, moveCost: 8);
            board.AddNode(120, 0, KindStr4, moveCost: 0xffff); // disconnected

            board.AddLink(0, 1); // link 0
            board.AddLink(0, 2); // link 1
            board.AddLink(2, 3); // link 2 (lower link index touching node 3 -> must win tie!)
            board.AddLink(1, 3); // link 3

            board.SetCharacter(0, node: 0, slvAvail: 5);

            int[] cost = SphereGridPlanner.Walk(board, chr: 0, limit: int.MaxValue);
            Assert.That(cost[1], Is.EqualTo(4));
            Assert.That(cost[2], Is.EqualTo(4));
            Assert.That(cost[3], Is.EqualTo(8));

            var walked = SphereGridPlanner.WalkedPath(board, cost, home: 0, target: 3);
            Assert.That(walked.HasValue, Is.True);
            Assert.That(walked!.Value.Path, Is.EqualTo(new int[] { 0, 2, 3 }),
                "Tie-break must pick ascending link index (link 2 -> node 2), not lower node index");
            Assert.That(walked.Value.Links, Is.EqualTo(new int[] { 1, 2 }));

            // ReconstructGameMovePath directly from BoardNode.MoveCost marks
            int[] gamePath = SphereGridPlanner.ReconstructGameMovePath(board, home: 0, target: 3);
            Assert.That(gamePath, Is.EqualTo(new int[] { 0, 2, 3 }));

            Assert.That(SphereGridPlanner.TryReconstructGameMovePath(board, 0, 3, out int[] p2, out int[] l2), Is.True);
            Assert.That(p2, Is.EqualTo(new int[] { 0, 2, 3 }));
            Assert.That(l2, Is.EqualTo(new int[] { 1, 2 }));

            Assert.That(SphereGridPlanner.ReconstructGameMovePath(board, 0, 0), Is.EqualTo(new int[] { 0 }));
            Assert.That(SphereGridPlanner.ReconstructGameMovePath(board, 0, 4), Is.Empty);

            // Reverse link order at node 3: link 2 now connects (1, 3) and link 3 connects (2, 3).
            var board2 = new SphereGridBoard();
            board2.ResetSynthetic(gridKind: 0, joinedMask: 0x01);
            PopulateStandardKinds(board2);
            board2.AddNode(0, 0, KindEmpty);
            board2.AddNode(30, -20, KindStr4);
            board2.AddNode(30, 20, KindStr4);
            board2.AddNode(60, 0, KindStr4);
            board2.AddLink(0, 1); // link 0
            board2.AddLink(0, 2); // link 1
            board2.AddLink(1, 3); // link 2 -> now node 1 must win tie!
            board2.AddLink(2, 3); // link 3
            board2.SetCharacter(0, node: 0, slvAvail: 5);

            int[] cost2 = SphereGridPlanner.Walk(board2, chr: 0, limit: int.MaxValue);
            var walked2 = SphereGridPlanner.WalkedPath(board2, cost2, home: 0, target: 3);
            Assert.That(walked2.HasValue, Is.True);
            Assert.That(walked2!.Value.Path, Is.EqualTo(new int[] { 0, 1, 3 }));
            Assert.That(walked2.Value.Links, Is.EqualTo(new int[] { 0, 2 }));
        }

        [Test]
        public void PlanMoveHandlesAlreadyReachableShortSlvAndBoundaryLockRefusals()
        {
            var board = new SphereGridBoard();
            board.ResetSynthetic(gridKind: 0, joinedMask: 0x01);
            PopulateStandardKinds(board);

            // 0 --(trav)--> 1 --(trav)--> 2 --(unlit)--> 3 --(unlit)--> 4
            // 2 --(unlit)--> 5 (Lv.2 Lock, near node 6) --> 6
            // 0 --(unlit)--> 7 (Lv.3 Lock, near node 8) --> 8
            board.AddNode(0, 0, KindEmpty);
            board.AddNode(30, 0, KindStr4);
            board.AddNode(60, 0, KindStr4);
            board.AddNode(90, 0, KindStr4);
            board.AddNode(120, 0, KindStr4);
            board.AddNode(60, 40, KindLock2);
            board.AddNode(60, 80, KindStr4);
            board.AddNode(-40, 0, KindLock3);
            board.AddNode(-80, 0, KindEmpty);

            board.AddLink(0, 1, travelled: 0x01);
            board.AddLink(1, 2, travelled: 0x01);
            board.AddLink(2, 3, travelled: 0x00);
            board.AddLink(3, 4, travelled: 0x00);
            board.AddLink(2, 5, travelled: 0x00);
            board.AddLink(5, 6, travelled: 0x00);
            board.AddLink(0, 7, travelled: 0x00);
            board.AddLink(7, 8, travelled: 0x00);

            board.SetCharacter(0, node: 0, slvAvail: 2);

            // Already standing
            MovePlan already = SphereGridPlanner.PlanMove(board, chr: 0, target: 0);
            Assert.That(already.Reachable, Is.True);
            Assert.That(already.Already, Is.True);
            Assert.That(already.SlvCost, Is.EqualTo(0));
            Assert.That(already.Units, Is.EqualTo(0));
            Assert.That(already.Path, Is.EqualTo(new int[] { 0 }));
            Assert.That(already.PathLinks, Is.Empty);

            // Reachable: 2 travelled links = 2 units -> (2 + 3) >> 2 == 1 S.Lv
            MovePlan twoTrav = SphereGridPlanner.PlanMove(board, chr: 0, target: 2);
            Assert.That(twoTrav.Reachable, Is.True);
            Assert.That(twoTrav.Already, Is.False);
            Assert.That(twoTrav.Units, Is.EqualTo(2));
            Assert.That(twoTrav.SlvCost, Is.EqualTo(1));
            Assert.That(twoTrav.NewLinkCount, Is.EqualTo(0));
            Assert.That(twoTrav.Path, Is.EqualTo(new int[] { 0, 1, 2 }));

            // Reachable: 2 travelled + 1 unlit = 6 units -> (6 + 3) >> 2 == 2 S.Lv
            MovePlan mixed = SphereGridPlanner.PlanMove(board, chr: 0, target: 3);
            Assert.That(mixed.Reachable, Is.True);
            Assert.That(mixed.Units, Is.EqualTo(6));
            Assert.That(mixed.SlvCost, Is.EqualTo(2));
            Assert.That(mixed.NewLinkCount, Is.EqualTo(1));
            Assert.That(mixed.Path, Is.EqualTo(new int[] { 0, 1, 2, 3 }));

            // Short S.Lv refusal: 2 travelled + 2 unlit = 10 units -> requires 3 S.Lv, have 2
            MovePlan shortSlv = SphereGridPlanner.PlanMove(board, chr: 0, target: 4);
            Assert.That(shortSlv.Reachable, Is.False);
            Assert.That(shortSlv.RequiredSlv, Is.EqualTo(3));
            Assert.That(shortSlv.SlvHave, Is.EqualTo(2));
            Assert.That(shortSlv.Units, Is.EqualTo(10));
            Assert.That(shortSlv.BlockingLockNode, Is.EqualTo(-1));
            Assert.That(shortSlv.Refusal, Does.Contain("3 S.Lv"));

            // Boundary lock refusal picks nearest boundary lock (node 5, Lv.2) for target 6
            MovePlan lockRefusal1 = SphereGridPlanner.PlanMove(board, chr: 0, target: 6);
            Assert.That(lockRefusal1.Reachable, Is.False);
            Assert.That(lockRefusal1.BlockingLockNode, Is.EqualTo(5));
            Assert.That(lockRefusal1.BlockingLockLevel, Is.EqualTo(2));
            Assert.That(lockRefusal1.Refusal, Does.Contain("Lv.2 Lock"));

            // Boundary lock refusal picks nearest boundary lock (node 7, Lv.3) for target 8
            MovePlan lockRefusal2 = SphereGridPlanner.PlanMove(board, chr: 0, target: 8);
            Assert.That(lockRefusal2.Reachable, Is.False);
            Assert.That(lockRefusal2.BlockingLockNode, Is.EqualTo(7));
            Assert.That(lockRefusal2.BlockingLockLevel, Is.EqualTo(3));
            Assert.That(lockRefusal2.Refusal, Does.Contain("Lv.3 Lock"));
        }

        // =========================================================================
        // 3. Sweep planner (skips locks & redeems basic nodes)
        // =========================================================================

        private static SphereGridBoard AutoBoard(byte slv, byte power, byte keys, params ushort[] kinds)
        {
            var b = new SphereGridBoard();
            b.ResetSynthetic(joinedMask: 1);
            PopulateStandardKinds(b);
            PopulateOrdinarySpheres(b, power, 2, 2, 2, 2);
            PopulateKeyAndMasterSpheres(b, keys);
            for (int i = 0; i < kinds.Length; i++) b.AddNode((short)(40 * i), 0, kinds[i]);
            b.SetCharacter(0, 0, slv);
            return b;
        }

        private static AutoFillPlan Auto(SphereGridBoard b) => SphereGridPlanner.PlanAutoFill(b, 0);

        [Test]
        public void AutoFillExplainsWhatPreventsTheNextActivation()
        {
            var b = AutoBoard(0, 1, 0, KindEmpty, KindEmpty, KindStr4);
            b.AddLink(0, 1); b.AddLink(1, 2);
            Assert.That(Auto(b).Stop, Is.EqualTo(AutoFillStop.Levels));
            b.Characters[0].SlvAvail = 1;
            b.Spheres[0].Count = 0;
            var shortPlan = Auto(b);
            Assert.That(shortPlan.Stop, Is.EqualTo(AutoFillStop.Stock));
            Assert.That(shortPlan.MissingItem, Is.EqualTo(ItemPower));
            b.Nodes[2].ActMask = 1;
            Assert.That(Auto(b).Stop, Is.EqualTo(AutoFillStop.NothingReachable));
        }

        [Test]
        public void AutoFillChainsKeysAndChargesOneLevelForFourTravelledLinks()
        {
            var b = AutoBoard(3, 1, 1, KindEmpty, KindEmpty, KindEmpty, KindEmpty, KindEmpty,
                KindLock2, KindLock3, KindStr4);
            for (ushort i = 0; i < 7; i++) b.AddLink(i, (ushort)(i + 1), travelled: (byte)(i < 4 ? 1 : 0));
            var plan = Auto(b);
            Assert.That(plan.TotalSlv, Is.EqualTo(3));
            Assert.That(plan.AllLights.Count, Is.EqualTo(1));
            Assert.That(plan.KeysUsed, Is.EqualTo(new[] { 0, 0, 1, 1, 0 }));
            b.Characters[0].SlvAvail = 2;
            var shortPlan = Auto(b);
            Assert.That(shortPlan.Stops, Is.Empty, "no speculative movement or keys");
            Assert.That(shortPlan.Stop, Is.EqualTo(AutoFillStop.Levels), "the keys are eligible; only levels are short");
        }

        [Test]
        public void AutoFillDoesNotSplitATravelledLegBeforeItsBestStand()
        {
            var b = AutoBoard(1, 3, 0, KindEmpty, KindEmpty, KindStr4, KindStr4, KindStr4);
            for (ushort i = 0; i < 4; i++) b.AddLink(i, (ushort)(i + 1), travelled: 1);
            var plan = Auto(b);
            Assert.That(plan.AllLights.Count, Is.EqualTo(3));
            Assert.That(plan.Target, Is.EqualTo(3));
            Assert.That(plan.TotalSlv, Is.EqualTo(1));
        }


        [Test]
        public void AutoFillTakesEveryGainOnOrNextToItsLegs()
        {
            // B529: a long travelled leg (0..8, 8 links = 2 S.Lv) to the cluster at node 8.
            // The branch gain at 9 hangs off route node 1. The old planner moved in one go,
            // lit the cluster, and had 1 level left - not enough to walk back 8 links for 9.
            // Move & Sweep stops at node 1 on the way (segments 1 + 2 levels = the 3 held).
            var b = AutoBoard(3, 9, 0, KindEmpty, KindEmpty, KindEmpty, KindEmpty, KindEmpty, KindEmpty,
                KindEmpty, KindEmpty, KindStr4, KindAbility, KindDef2, KindAgi2);
            for (ushort n = 0; n < 8; n++) b.AddLink(n, (ushort)(n + 1), travelled: 1);
            b.AddLink(1, 9, travelled: 1); b.AddLink(8, 10, travelled: 1); b.AddLink(8, 11, travelled: 1);
            var plan = Auto(b);
            Assert.That(plan.Route, Does.Contain(1), "the route walks past node 1");
            Assert.That(SphereGridPlanner.AutoFillLeftOnRoute(b, 0, plan), Is.EqualTo(0),
                "no gain on or next to the route may stay dark while a fitting sphere remains: " +
                string.Join(",", plan.AllLights.ConvertAll(l => l.Node)));
            Assert.That(plan.AllLights.ConvertAll(l => l.Node), Does.Contain(9));
            Assert.That(plan.AllLights.ConvertAll(l => l.Node), Does.Contain(10));
        }

        [Test]
        public void AutoFillFallsBackToTheUnsplitWalkWhenTheSweepLegCostsMore()
        {
            // B529 review: the sweep splits the 0..8 walk at node 1 (1 + 2 levels) but the game's
            // unsplit walk costs 2. With 2 held the full sweep is refused as "Needs 3 S.Lv"; the
            // fill must still play the affordable walk and light the cluster, not stop at 0 lights.
            var b = AutoBoard(2, 9, 0, KindEmpty, KindEmpty, KindEmpty, KindEmpty, KindEmpty, KindEmpty,
                KindEmpty, KindEmpty, KindStr4, KindAbility, KindDef2, KindAgi2);
            for (ushort n = 0; n < 8; n++) b.AddLink(n, (ushort)(n + 1), travelled: 1);
            b.AddLink(1, 9, travelled: 1); b.AddLink(8, 10, travelled: 1); b.AddLink(8, 11, travelled: 1);
            var plan = Auto(b);
            Assert.That(plan.TotalSlv, Is.LessThanOrEqualTo(2), "never spends more than the levels held");
            Assert.That(plan.AllLights.ConvertAll(l => l.Node), Has.Member(10).And.Member(11),
                "the cluster is still reached: " + string.Join(",", plan.AllLights.ConvertAll(l => l.Node)));
        }

        [Test]
        public void AutoFillKeyedRouteTakesTheBranchBeforeTheLockAndKeepsCheckpointsInStep()
        {
            // B529 review: a Lv.2 lock on the route, one key held. The branch gain at 7 hangs off
            // node 1, before the lock at 3; the cluster 5/6 is behind it. The leg to the node
            // before the lock is swept, the key is used, the leg after it is swept.
            var b = AutoBoard(4, 9, 1, KindEmpty, KindEmpty, KindEmpty, KindLock2, KindEmpty,
                KindStr4, KindDef2, KindAgi2);
            for (ushort n = 0; n < 5; n++) b.AddLink(n, (ushort)(n + 1), travelled: 1);
            b.AddLink(1, 7);
            var plan = Auto(b);
            var lit = plan.AllLights.ConvertAll(l => l.Node);
            Assert.That(plan.KeysUsed[2], Is.EqualTo(1), "the held key opens the lock on the route");
            Assert.That(lit, Has.Member(7).And.Member(5), "branch before the lock and the cluster after it");
            Assert.That(SphereGridPlanner.AutoFillLeftOnRoute(b, 0, plan), Is.EqualTo(0));
            Assert.That(plan.TotalSlv, Is.LessThanOrEqualTo(4));
            // The driver refuses a plan whose checkpoints do not match its operations 1:1.
            int ops = 0;
            foreach (var stop in plan.Stops)
            {
                if (stop.MovePath != null && stop.MovePath.Length > 1) ops++;
                ops += stop.Lights.Count;
            }
            Assert.That(plan.Checkpoints.Count, Is.EqualTo(ops + 1));
            Assert.That(b.Nodes[3].Kind, Is.EqualTo(KindLock2), "planning never touches the live board");
        }

        [Test]
        public void AutoFillBranchGainBesideTheLegIsTaken()
        {
            // Same shape, two levels and the branch gain hanging off the first route node.
            var b = AutoBoard(1, 9, 0, KindEmpty, KindEmpty, KindEmpty, KindStr4, KindDef2, KindAgi2,
                KindAbility);
            b.AddLink(0, 1, travelled: 1); b.AddLink(1, 2, travelled: 1);
            b.AddLink(2, 3, travelled: 1); b.AddLink(2, 4, travelled: 1); b.AddLink(2, 5, travelled: 1);
            b.AddLink(1, 6, travelled: 1);
            var plan = Auto(b);
            Assert.That(SphereGridPlanner.AutoFillLeftOnRoute(b, 0, plan), Is.EqualTo(0),
                "branch gain at 6 is on/next to the leg and must be taken: " +
                string.Join(",", plan.AllLights.ConvertAll(l => l.Node)));
        }

        [Test]
        public void AutoFillMatchesPlanSweepOnEveryLegOfASyntheticBoard()
        {
            // Fresh-links version of the same shape (no travelled link discounts).
            var b = AutoBoard(1, 9, 0, KindEmpty, KindEmpty, KindEmpty, KindEmpty, KindStr4, KindDef2,
                KindAgi2, KindAbility);
            b.AddLink(0, 1); b.AddLink(1, 2); b.AddLink(2, 3);
            b.AddLink(3, 4); b.AddLink(3, 5); b.AddLink(3, 6); b.AddLink(2, 7);
            var plan = Auto(b);
            Assert.That(SphereGridPlanner.AutoFillLeftOnRoute(b, 0, plan), Is.EqualTo(0),
                "lights: " + string.Join(",", plan.AllLights.ConvertAll(l => l.Node)));
            Assert.That(plan.TotalSlv, Is.LessThanOrEqualTo(1));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AutoFillDeclinesAnUnexpectedPriceOrRouteBeforeYes(bool wrongPrice)
        {
            var m = new FakeSphereGridMachine();
            BuildLoadBoard(m);
            var b = m.Board;
            for (int i = 0; i < b.LinkCount; i++) b.Links[i].Travelled = 1;
            var driver = new SphereGridDriver();
            Assert.That(driver.StartSweep(Auto(b)), Is.True);
            for (int i = 0; i < 500 && b.ClassifyMode(m.Panel) != SphereGridMode.ConfirmMove; i++) m.TickOnce(driver);
            Assert.That(b.ClassifyMode(m.Panel), Is.EqualTo(SphereGridMode.ConfirmMove));
            if (wrongPrice) b.PendingSlv++;
            else b.Links[0].Travelled = 0;
            m.Run(driver);
            Assert.That(driver.Active, Is.False);
            Assert.That(driver.LastNotice, Does.Contain("Grid changed"));
            Assert.That(b.ClassifyMode(m.Panel), Is.EqualTo(SphereGridMode.Browse));
            Assert.That(b.Characters[0].Node, Is.Zero);
            Assert.That(b.Characters[0].SlvAvail, Is.EqualTo(30));
        }

        [Test]
        public void AutoFillStopWhilePausedBacksOutWithoutUsingTheSelectedSphere()
        {
            var m = new FakeSphereGridMachine();
            BuildLoadBoard(m);
            var driver = new SphereGridDriver();
            Assert.That(driver.StartSweep(Auto(m.Board)), Is.True);
            for (int i = 0; i < 500 && m.Board.ClassifyMode(m.Panel) != SphereGridMode.ItemTarget; i++) m.TickOnce(driver);
            Assert.That(m.Board.ClassifyMode(m.Panel), Is.EqualTo(SphereGridMode.ItemTarget));
            driver.TogglePause();
            driver.StopAutoFill(m.Now);
            m.Run(driver);
            Assert.That(driver.Active, Is.False);
            Assert.That(m.Board.ClassifyMode(m.Panel), Is.EqualTo(SphereGridMode.Browse));
            Assert.That(m.Board.Nodes[4].IsActivatedBy(0), Is.False);
        }

        [TestCase(1, 0)]
        [TestCase(2, 1)]
        [TestCase(3, 1)]
        public void AutoFillCountsEvenDisconnectedLocksBeforeSpending(int keys, int gains)
        {
            var b = AutoBoard(1, 1, (byte)keys, KindEmpty, KindLock1, KindStr4, KindLock1, KindLock2);
            b.AddLink(0, 1); b.AddLink(1, 2);
            var plan = Auto(b);
            Assert.That(plan.AllLights.Count, Is.EqualTo(gains));
            Assert.That(plan.TotalSlv, Is.EqualTo(gains));
            Assert.That(plan.SphereNeeds.Exists(n => n.ItemId == ItemLv1Key && n.Need == 1), Is.EqualTo(gains > 0));
            Assert.That(b.Nodes[1].Kind, Is.EqualTo(KindLock1));
            Assert.That(b.SphereHeldCount(ItemLv1Key), Is.EqualTo(keys));
            Assert.That(b.Characters[0].Node, Is.Zero);
        }

        [Test]
        public void AutoFillKeepsAnOptionalKeyUnlessItBuysAnotherGain()
        {
            var b = AutoBoard(2, 1, 1, KindEmpty, KindLock3, KindStr4, KindEmpty, KindEmpty);
            b.AddLink(0, 1); b.AddLink(1, 2); b.AddLink(0, 3); b.AddLink(3, 4); b.AddLink(4, 2);
            var plan = Auto(b);
            Assert.That(plan.Route, Is.EqualTo(new[] { 0, 3, 4 }));
            Assert.That(plan.SphereNeeds.Count, Is.EqualTo(1));
            b.Characters[0].SlvAvail = 1;
            plan = Auto(b);
            Assert.That(plan.Route, Is.EqualTo(new[] { 0, 1 }));
            Assert.That(plan.SphereNeeds.Exists(n => n.ItemId == ItemLv3Key), Is.True);
        }

        [Test]
        public void AutoFillCannotSubstituteSpecialSpheresOrSpendPastStockAtZeroSlv()
        {
            var b = AutoBoard(0, 1, 9, KindEmpty, KindStr4, KindDef2, KindAbility, KindHp200);
            for (ushort i = 1; i < 5; i++) b.AddLink(0, i);
            foreach (byte special in new byte[] { 5, 12, 13, 14, 15, 16, 23 })
                b.AddSphere((ushort)(0x2100 + special), special, 99, 2, 0x7ff, special: special);
            var plan = Auto(b);
            Assert.That(plan.TotalSlv, Is.Zero);
            Assert.That(plan.AllLights.ConvertAll(l => l.SphereItemId), Is.EquivalentTo(new int[] { ItemPower, ItemAbility }));
            Assert.That(plan.SphereNeeds.Count, Is.EqualTo(2));
        }

        [Test]
        public void AutoFillLooksPastTheNearestSingleGainToTheRichFork()
        {
            // 0-1-(2) offers one gain now, but no way back. 0-3-4 reaches three at once.
            var b = AutoBoard(2, 5, 0, KindEmpty, KindEmpty, KindStr4, KindEmpty, KindEmpty,
                KindStr4, KindAbility, KindAgi2);
            b.AddLink(0, 1); b.AddLink(1, 2); b.AddLink(0, 3); b.AddLink(3, 4);
            b.AddLink(4, 5); b.AddLink(4, 6); b.AddLink(4, 7);
            var plan = Auto(b);
            Assert.That(plan.AllLights.ConvertAll(l => l.Node), Is.EquivalentTo(new[] { 5, 6, 7 }));
            Assert.That(plan.TotalSlv, Is.EqualTo(2));
            Assert.That(plan.RouteLinks, Is.EqualTo(new[] { 2, 3 }));
        }

        [Test]
        public void AutoFillDriverRefusesDivergenceBeforeItsFirstTap()
        {
            var m = new FakeSphereGridMachine();
            BuildLoadBoard(m);
            var plan = Auto(m.Board);
            var driver = new SphereGridDriver();
            Assert.That(driver.StartSweep(plan), Is.True);
            m.Board.Spheres[0].Count--;
            m.Run(driver);
            Assert.That(driver.LastNoticeIsError, Is.True);
            Assert.That(m.TapLog, Is.Empty);
        }

        [Test]
        public void AutoFillPausesWithoutTappingAndRechecksStockOnResume()
        {
            var m = new FakeSphereGridMachine();
            BuildLoadBoard(m);
            var driver = new SphereGridDriver();
            var plan = Auto(m.Board);
            Assert.That(plan.AllLights.Count, Is.EqualTo(4));
            Assert.That(driver.StartSweep(plan), Is.True);
            driver.TogglePause();
            m.Run(driver, 20);
            Assert.That(m.TapLog, Is.Empty);
            Assert.That(driver.Active, Is.True);
            driver.TogglePause();
            // A stop lights its own node before its neighbours, not necessarily in node-number order.
            int first = plan.AllLights[0].Node;
            for (int i = 0; i < 500 && driver.Active && !m.Board.Nodes[first].IsActivatedBy(0); i++) m.TickOnce(driver);
            Assert.That(m.Board.Nodes[first].IsActivatedBy(0), Is.True, driver.LastNotice);
            driver.TogglePause();
            m.Board.Spheres[1].Count--;
            m.Run(driver, 20);
            driver.TogglePause();
            m.Run(driver);
            Assert.That(driver.LastNoticeIsError, Is.True);
            for (int node = 4; node <= 7; node++)
                Assert.That(m.Board.Nodes[node].IsActivatedBy(0), Is.EqualTo(node == first), $"node {node}");
        }

        [Test]
        public void AutoFillDriverOpensTheRightLockBeforeMovingAndLighting()
        {
            var m = new FakeSphereGridMachine();
            var b = AutoBoard(1, 1, 1, KindEmpty, KindLock4, KindStr4);
            b.AddLink(0, 1); b.AddLink(1, 2);
            var bytes = new byte[SphereGridBoard.Bytes];
            Assert.That(m.Board.Parse(bytes, b.Encode(bytes)), Is.True);
            var driver = new SphereGridDriver();
            Assert.That(driver.StartSweep(Auto(m.Board)), Is.True);
            m.Run(driver);
            Assert.That(driver.Active, Is.False);
            Assert.That(driver.LastNoticeIsError, Is.False, driver.LastNotice);
            Assert.That(m.Board.Nodes[1].Kind, Is.EqualTo(KindEmpty));
            Assert.That(m.Board.Nodes[2].ActMask, Is.EqualTo(1));
            Assert.That(m.Board.Characters[0].SlvAvail, Is.Zero);
            Assert.That(m.Board.SphereHeldCount(ItemLv4Key), Is.Zero);
            Assert.That(driver.LastNotice, Does.Contain("1 activated"));
        }

        [Test]
        public void AutoFillStopsAndRefusalsAreNoticesAboutAutoFillNotSweep()
        {
            // The player started an Auto-fill: its toast says how far that got, not "Sweep stopped (N lit)".
            var m = new FakeSphereGridMachine();
            BuildLoadBoard(m);
            var driver = new SphereGridDriver();
            var plan = Auto(m.Board);
            Assert.That(driver.StartSweep(plan), Is.True);
            int first = plan.AllLights[0].Node;
            for (int i = 0; i < 500 && driver.Active && !m.Board.Nodes[first].IsActivatedBy(0); i++) m.TickOnce(driver);
            Assert.That(m.Board.Nodes[first].IsActivatedBy(0), Is.True, driver.LastNotice);
            int step = driver.StepIndex;
            for (int i = 0; i < 60 && driver.Active && driver.StepIndex == step; i++) m.TickOnce(driver);
            Assert.That(driver.StepIndex, Is.GreaterThan(step), "the op that lit it is counted done: " + driver.LastNotice);
            driver.StopAutoFill(m.Now);
            m.Run(driver);
            Assert.That(driver.Active, Is.False);
            Assert.That(driver.LastNotice, Does.StartWith("Auto-fill stopped (1 activated): "), driver.LastNotice);

            // A refusal before anything was done is a failed Auto-fill.
            m = new FakeSphereGridMachine();
            BuildLoadBoard(m);
            driver = new SphereGridDriver();
            Assert.That(driver.StartSweep(Auto(m.Board)), Is.True);
            m.Board.Spheres[0].Count--;
            m.Run(driver);
            Assert.That(driver.LastNotice, Is.EqualTo("Auto-fill failed: Grid changed since Auto-fill preview"));
        }

        [Test]
        public void PlanSweepRedeemsBasicNodesOnAndAdjacentInForwardOrderAndStrictlySkipsLocks()
        {
            var board = new SphereGridBoard();
            board.ResetSynthetic(gridKind: 0, joinedMask: 0x01);
            PopulateStandardKinds(board);
            PopulateOrdinarySpheres(board, power: 5, mana: 5, speed: 5, ability: 5, fortune: 5);
            PopulateKeyAndMasterSpheres(board, keyCount: 9, masterCount: 9);

            // Main route: 0 (Empty) -> 1 (Str +4) -> 2 (Empty) -> 3 (Ability)
            board.AddNode(0, 0, KindEmpty);               // 0
            board.AddNode(40, 0, KindStr4);               // 1 (on-route basic)
            board.AddNode(80, 0, KindEmpty);              // 2
            board.AddNode(120, 0, KindAbility);           // 3 (on-route ability)

            // Adjacent basic nodes, adjacent Lv.1..4 Locks, already-lit node, and behind-lock node.
            board.AddNode(0, 40, KindHp200);              // 4 (adjacent to 0)
            board.AddNode(40, 40, KindMag3);              // 5 (adjacent to 1)
            board.AddNode(40, -40, KindLock1);            // 6 (Lv.1 Lock adjacent to 1)
            board.AddNode(80, -40, KindLock2);            // 7 (Lv.2 Lock adjacent to 2)
            board.AddNode(80, 40, KindAgi2);              // 8 (adjacent to 2)
            board.AddNode(120, 40, KindLuck1);            // 9 (adjacent to 3)
            board.AddNode(120, -40, KindLock3);           // 10 (Lv.3 Lock adjacent to 3)
            board.AddNode(150, -40, KindLock4);           // 11 (Lv.4 Lock adjacent to 3)
            board.AddNode(80, 80, KindDef2, actMask: 0x01); // 12 (already activated by chr 0)
            board.AddNode(40, -80, KindStr4);             // 13 (behind Lv.1 Lock node 6)

            board.AddLink(0, 1);
            board.AddLink(1, 2);
            board.AddLink(2, 3);
            board.AddLink(0, 4);
            board.AddLink(1, 5);
            board.AddLink(1, 6);
            board.AddLink(2, 7);
            board.AddLink(2, 8);
            board.AddLink(3, 9);
            board.AddLink(3, 10);
            board.AddLink(3, 11);
            board.AddLink(2, 12);
            board.AddLink(6, 13);

            board.SetCharacter(0, node: 0, slvAvail: 10);

            SweepPlan plan = SphereGridPlanner.PlanSweep(board, chr: 0, target: 3, standOnTarget: true, leaveDark: true);

            Assert.That(plan.Reachable, Is.True);
            Assert.That(plan.CanAfford, Is.True);
            Assert.That(plan.Refusal, Is.Empty);
            Assert.That(plan.Route, Is.EqualTo(new int[] { 0, 1, 2, 3 }));
            Assert.That(plan.SkippedDark, Is.Empty);

            // Exact 6 basic unactivated nodes redeemed, in forward route order.
            var litNodes = new List<int>();
            int prevRouteIdx = -1;
            for (int i = 0; i < plan.AllLights.Count; i++)
            {
                SweepLight light = plan.AllLights[i];
                litNodes.Add(light.Node);
                int standIdx = Array.IndexOf(plan.Route, light.StandNode);
                Assert.That(standIdx, Is.GreaterThanOrEqualTo(0), "StandNode must lie on Route");
                Assert.That(standIdx, Is.GreaterThanOrEqualTo(prevRouteIdx), "Lights must execute in forward route order");
                prevRouteIdx = standIdx;
                Assert.That(light.Node == light.StandNode || board.AreLinked(light.StandNode, light.Node), Is.True,
                    "Every light must be on or linked to its StandNode");

                // Only ordinary activators — NEVER Key Spheres or Master Sphere.
                Assert.That(light.SphereItemId, Is.GreaterThanOrEqualTo(ItemPower).And.LessThanOrEqualTo(ItemFortune));
            }

            Assert.That(litNodes, Is.EquivalentTo(new int[] { 1, 3, 4, 5, 8, 9 }));

            // Strict lock-skip & already-lit invariants
            Assert.That(litNodes, Has.No.Member(6));
            Assert.That(litNodes, Has.No.Member(7));
            Assert.That(litNodes, Has.No.Member(10));
            Assert.That(litNodes, Has.No.Member(11));
            Assert.That(litNodes, Has.No.Member(12));
            Assert.That(litNodes, Has.No.Member(13));

            for (int i = 0; i < plan.SphereNeeds.Count; i++)
            {
                int id = plan.SphereNeeds[i].ItemId;
                Assert.That(id, Is.Not.EqualTo(ItemLv1Key));
                Assert.That(id, Is.Not.EqualTo(ItemLv2Key));
                Assert.That(id, Is.Not.EqualTo(ItemLv3Key));
                Assert.That(id, Is.Not.EqualTo(ItemLv4Key));
                Assert.That(id, Is.Not.EqualTo(ItemMaster));
            }

            // Sweeping TO a node behind a lock must be strictly refused even with Key Spheres held.
            SweepPlan blocked = SphereGridPlanner.PlanSweep(board, chr: 0, target: 13);
            Assert.That(blocked.Reachable, Is.False);
            Assert.That(blocked.CanAfford, Is.False);
            Assert.That(blocked.Refusal, Does.Contain("Lock"));
        }

        [Test]
        public void PlanSweepRespectsLeaveDarkTrueVsFalseWhenShortOnSpheres()
        {
            var board = new SphereGridBoard();
            board.ResetSynthetic(gridKind: 0, joinedMask: 0x01);
            PopulateStandardKinds(board);
            // Only 1 Power Sphere for 2 Str nodes, plus 1 Mana Sphere for 1 Mag node.
            PopulateOrdinarySpheres(board, power: 1, mana: 1, speed: 0, ability: 0, fortune: 0);

            board.AddNode(0, 0, KindEmpty);  // 0 (home)
            board.AddNode(40, 0, KindStr4);  // 1 (first Power gain -> affordable)
            board.AddNode(80, 0, KindStr4);  // 2 (second Power gain -> short!)
            board.AddNode(120, 0, KindMag3); // 3 (Mana gain -> affordable)
            board.AddLink(0, 1);
            board.AddLink(1, 2);
            board.AddLink(2, 3);
            board.SetCharacter(0, node: 0, slvAvail: 10);

            // leaveDark: true sweeps affordable nodes and records node 2 in SkippedDark.
            SweepPlan partial = SphereGridPlanner.PlanSweep(board, chr: 0, target: 3, standOnTarget: true, leaveDark: true);
            Assert.That(partial.Reachable, Is.True);
            Assert.That(partial.CanAfford, Is.True);
            Assert.That(partial.Refusal, Is.Empty);
            Assert.That(partial.AllLights.Count, Is.EqualTo(2));
            Assert.That(partial.AllLights[0].Node, Is.EqualTo(1));
            Assert.That(partial.AllLights[1].Node, Is.EqualTo(3));
            Assert.That(partial.SkippedDark.Count, Is.EqualTo(1));
            Assert.That(partial.SkippedDark[0].Node, Is.EqualTo(2));
            Assert.That(partial.SkippedDark[0].SphereItemId, Is.EqualTo(ItemPower));

            // leaveDark: false refuses the sweep.
            SweepPlan refused = SphereGridPlanner.PlanSweep(board, chr: 0, target: 3, standOnTarget: true, leaveDark: false);
            Assert.That(refused.Reachable, Is.True);
            Assert.That(refused.CanAfford, Is.False);
            Assert.That(refused.Refusal, Does.Contain("Short of spheres"));
            Assert.That(refused.SkippedDark.Count, Is.EqualTo(1));
            Assert.That(refused.SkippedDark[0].Node, Is.EqualTo(2));
            Assert.That(refused.AllLights, Is.Empty);
        }

        [Test]
        public void PlanStopsPricedPicksMinimumSlvStopsForBacktrackingAndMultiRuns()
        {
            // Case A: All-travelled route 0..4 (1 unit per hop -> 1..4 hops costs 1 S.Lv).
            // Gain 0 usable at {1, 2}, Gain 1 usable at {2, 3}.
            // Stopping once at 2 (then 4) costs 2 S.Lv, strictly beating stopping at 1 and 3 (3 S.Lv).
            var usableA = new List<List<int>>
            {
                new List<int> { 1, 2 },
                new List<int> { 2, 3 },
            };
            var resA = SphereGridPlanner.PlanStopsPriced(4, (i, j) => j - i, usableA);
            Assert.That(resA.Slv, Is.EqualTo(2));
            Assert.That(resA.Stops, Is.EqualTo(new List<int> { 2, 4 }));
            Assert.That(resA.UsedAt, Is.EqualTo(new int[] { 2, 2 }));

            // Case B: Multi-run odometer on all-travelled route 0..5.
            // Gain 0 has disjoint runs {1} and {4}; Gain 1 has {4}.
            // Picking run {4} for Gain 0 merges with Gain 1: 0->4 (4 units = 1 S.Lv) + 4->5 (1 unit = 1 S.Lv) = 2 S.Lv
            // instead of 0->1 (1) + 1->4 (1) + 4->5 (1) = 3 S.Lv.
            var usableB = new List<List<int>>
            {
                new List<int> { 1, 4 },
                new List<int> { 4 },
            };
            var resB = SphereGridPlanner.PlanStopsPriced(5, (i, j) => j - i, usableB);
            Assert.That(resB.Slv, Is.EqualTo(2));
            Assert.That(resB.Stops, Is.EqualTo(new List<int> { 4, 5 }));
            Assert.That(resB.UsedAt, Is.EqualTo(new int[] { 4, 4 }));

            // Case C: Zero-length route (m == 0).
            var usableC = new List<List<int>>
            {
                new List<int> { 0 },
                new List<int>(),
            };
            var resC = SphereGridPlanner.PlanStopsPriced(0, (i, j) => 0, usableC);
            Assert.That(resC.Slv, Is.EqualTo(0));
            Assert.That(resC.Stops, Is.Empty);
            Assert.That(resC.UsedAt, Is.EqualTo(new int[] { 0, -1 }));
        }

        [Test]
        public void TryPlanActivateNowMatchesAdjacentBasicAndRejectsLocksEmptyLitAndFar()
        {
            var board = new SphereGridBoard();
            board.ResetSynthetic(gridKind: 0, joinedMask: 0x01);
            PopulateStandardKinds(board);
            PopulateOrdinarySpheres(board, power: 3, mana: 2, speed: 0, ability: 0, fortune: 0);
            PopulateKeyAndMasterSpheres(board, keyCount: 5, masterCount: 5);

            board.AddNode(0, 0, KindStr4);                 // 0: standing here, unlit Str
            board.AddNode(30, 0, KindMag3);                // 1: adjacent, unlit Mag
            board.AddNode(0, 30, KindLock1);               // 2: adjacent, Lv.1 Lock
            board.AddNode(-30, 0, KindEmpty);              // 3: adjacent, Empty
            board.AddNode(0, -30, KindDef2, actMask: 0x01);// 4: adjacent, already lit by chr 0
            board.AddNode(60, 0, KindStr4);                // 5: 2 hops away (linked to 1, not 0)
            board.AddNode(30, 30, KindLuck1);              // 6: adjacent, but 0 Fortune Spheres held

            board.AddLink(0, 1);
            board.AddLink(0, 2);
            board.AddLink(0, 3);
            board.AddLink(0, 4);
            board.AddLink(1, 5);
            board.AddLink(0, 6);
            board.SetCharacter(0, node: 0, slvAvail: 1);

            Assert.That(SphereGridPlanner.TryPlanActivateNow(board, 0, 0, out int item0), Is.True);
            Assert.That(item0, Is.EqualTo(ItemPower));

            Assert.That(SphereGridPlanner.TryPlanActivateNow(board, 0, 1, out int item1), Is.True);
            Assert.That(item1, Is.EqualTo(ItemMana));

            Assert.That(SphereGridPlanner.TryPlanActivateNow(board, 0, 2, out _), Is.False, "Lock must be rejected");
            Assert.That(SphereGridPlanner.TryPlanActivateNow(board, 0, 3, out _), Is.False, "Empty node must be rejected");
            Assert.That(SphereGridPlanner.TryPlanActivateNow(board, 0, 4, out _), Is.False, "Already-lit node must be rejected");
            Assert.That(SphereGridPlanner.TryPlanActivateNow(board, 0, 5, out _), Is.False, "Far node must be rejected");
            Assert.That(SphereGridPlanner.TryPlanActivateNow(board, 0, 6, out _), Is.False, "Missing ordinary sphere must be rejected");
            Assert.That(SphereGridPlanner.TryPlanActivateNow(board, 2, 0, out _), Is.False, "Unjoined character must be rejected");
        }

        [Test]
        public void FindNodeInDirectionAndTapGraphRouteSupportCardinalAndDiagonalFallback()
        {
            // Part A: FindNodeInDirection & 4-dir cardinal TapGraphRoute on a 2x2 grid.
            var grid = new SphereGridBoard();
            grid.ResetSynthetic();
            PopulateStandardKinds(grid);
            grid.AddNode(0, 0, KindEmpty);   // 0
            grid.AddNode(30, 0, KindStr4);   // 1
            grid.AddNode(0, 30, KindMag3);   // 2
            grid.AddNode(30, 30, KindAgi2);  // 3
            grid.AddNode(60, 0, KindDef2);   // 4 (farther right)

            Assert.That(SphereGridPlanner.FindNodeInDirection(grid, 0f, 0f, 1f, 0f), Is.EqualTo(1));
            Assert.That(SphereGridPlanner.FindNodeInDirection(grid, 0f, 0f, 0f, 1f), Is.EqualTo(2));
            // (30,30) scores 30/1800 == 1/60 and (60,0) scores 60/3600 == 1/60: exact tie goes to lower node index (3).
            Assert.That(SphereGridPlanner.FindNodeInDirection(grid, 0f, 0f, 1f, 0f, i => i != 1), Is.EqualTo(3));
            Assert.That(SphereGridPlanner.FindNodeInDirection(grid, 0f, 0f, 1f, 0f, i => i != 1 && i != 3), Is.EqualTo(4));
            Assert.That(SphereGridPlanner.FindNearestNode(grid, 29f, 31f), Is.EqualTo(3));

            List<CursorTapStep>? cardinal = SphereGridPlanner.TapGraphRoute(grid, from: 0, to: 3);
            Assert.That(cardinal, Is.Not.Null);
            Assert.That(cardinal!.Count, Is.EqualTo(2));
            Assert.That(cardinal[0].From, Is.EqualTo(0));
            Assert.That(cardinal[cardinal.Count - 1].To, Is.EqualTo(3));
            for (int i = 0; i < cardinal.Count; i++)
                Assert.That(cardinal[i].IsDiagonal, Is.False, "4-dir cardinal BFS must be preferred when reachable");

            // Part B: 8-dir diagonal fallback when 4-dir cardinal taps are trapped on an outer ring.
            // Symmetric octagon {(+-100, +-50), (+-50, +-100)} around center target (0, 0):
            // From any ring vertex, cardinal step to an adjacent ring vertex scores 0.0100 > center's max 0.0080,
            // so 4-dir BFS stays trapped on the ring, while 8-dir fallback hits (0, 0) diagonally in 1 tap (0.0120).
            var oct = new SphereGridBoard();
            oct.ResetSynthetic();
            PopulateStandardKinds(oct);
            oct.AddNode(100, 50, KindEmpty);   // 0 (start)
            oct.AddNode(50, 100, KindEmpty);   // 1
            oct.AddNode(-50, 100, KindEmpty);  // 2
            oct.AddNode(-100, 50, KindEmpty);  // 3
            oct.AddNode(-100, -50, KindEmpty); // 4
            oct.AddNode(-50, -100, KindEmpty); // 5
            oct.AddNode(50, -100, KindEmpty);  // 6
            oct.AddNode(100, -50, KindEmpty);  // 7
            oct.AddNode(0, 0, KindStr4);       // 8 (center target)

            // Confirm cardinal steps from 0 never enter node 8.
            Assert.That(SphereGridPlanner.FindNodeInDirection(oct, 100f, 50f, -1f, 0f), Is.EqualTo(1));
            Assert.That(SphereGridPlanner.FindNodeInDirection(oct, 100f, 50f, 0f, -1f), Is.EqualTo(7));
            Assert.That(SphereGridPlanner.FindNodeInDirection(oct, 100f, 50f, -1f, -1f), Is.EqualTo(8));

            List<CursorTapStep>? diag = SphereGridPlanner.TapGraphRoute(oct, from: 0, to: 8);
            Assert.That(diag, Is.Not.Null);
            Assert.That(diag!.Count, Is.EqualTo(1));
            Assert.That(diag[0].IsDiagonal, Is.True);
            Assert.That(diag[0].Scan1, Is.EqualTo(SphereGridDriver.ScanUp));
            Assert.That(diag[0].Scan2, Is.EqualTo(SphereGridDriver.ScanLeft));
            Assert.That(diag[0].From, Is.EqualTo(0));
            Assert.That(diag[0].To, Is.EqualTo(8));
        }

        // =========================================================================
        // 4. B29 Input-tapping driver (SphereGridDriver)
        // =========================================================================

        private readonly struct RecordedTap
        {
            internal readonly uint Update;
            internal readonly int Scan;
            internal readonly int HoldUpdates;
            /// <summary>Lane B476 review: an extra tap of a cursor walk, which the driver asked to be fed quiet.</summary>
            internal readonly bool Quiet;

            internal RecordedTap(uint update, int scan, int holdUpdates, bool quiet = false)
            {
                Update = update;
                Scan = scan;
                HoldUpdates = holdUpdates;
                Quiet = quiet;
            }
        }

        /// <summary>
        /// Deterministic in-memory fake Sphere Grid screen state machine for EditMode driver verification.
        /// Mirrors FFX's panel/mode transitions, cursor directional search, move/use animations, and ItemFrameTween.
        /// </summary>
        private sealed class FakeSphereGridMachine
        {
            internal readonly SphereGridBoard Board = new SphereGridBoard();
            internal readonly SphereGridPanel Panel = new SphereGridPanel();
            internal readonly List<RecordedTap> TapLog = new List<RecordedTap>();
            internal readonly List<SphereGridMode> ModeLog = new List<SphereGridMode>();

            internal double Now = 1.0;
            internal int ItemTweenDurationFrames;
            internal int TapsDuringItemTween;
            internal int FramesWaitedForItemTween;

            private readonly List<int> _frameTaps = new List<int>(4);
            private int _movingFrames;
            private int _activatingFrames;
            private int _itemTweenFrames;

            // ---- Lane B417: the load model (off by default) ----
            // With SimulateLoad the machine keeps three facts of the real game that the plain fake skips. A Unity frame may
            // run several game updates and a tapped key is down for all of them (it is polled one frame after the driver
            // sends it and let go at a later poll, like GameInput's update-paced taps). FFX moves the cursor once more when
            // a direction has been held RepeatHeldUpdates game updates, then every 3rd update (AbmapReadPad's repeat). The
            // camera glides to the node the cursor jumped to: the grid is Busy and the cursor is locked meanwhile.
            internal bool SimulateLoad;
            internal int UpdatesPerFrame = 1;
            /// <summary>Game updates in a long frame: a hitch that keeps the pressed key down.</summary>
            internal int LongFrameUpdates = 7;
            /// <summary>
            /// Direction taps are numbered from their press. The ones with <c>number % 2 == LongTapParity</c> are pressed in
            /// a long frame (-1: none); <see cref="AllTapsLong"/> makes every one long.
            /// </summary>
            internal int LongTapParity = -1;
            internal bool AllTapsLong;
            internal int HomingUpdates = 4;
            internal int RepeatHeldUpdates = 6;
            /// <summary>A slow game: the first <see cref="CursorDelayTaps"/> direction taps move the cursor <see cref="CursorDelayUpdates"/> game updates after the press.</summary>
            internal int CursorDelayUpdates;
            internal int CursorDelayTaps = int.MaxValue;
            /// <summary>Direction-tap numbers the game never answers (the step lands short); <see cref="DropAllDirectionTaps"/> for all of them.</summary>
            internal HashSet<int>? DroppedTaps;
            internal bool DropAllDirectionTaps;
            /// <summary>The game takes no notice of a Cancel press on any screen (a dialog that swallows it).</summary>
            internal bool SwallowCancel;
            /// <summary>Cancel presses the game took no notice of.</summary>
            internal int SwallowedCancels;
            internal double SecondsPerFrame = 1.0 / 60.0;
            /// <summary>The cursor node at every Confirm tapped while the game asked for a move target.</summary>
            internal readonly List<int> ConfirmNodes = new List<int>();
            internal readonly List<(uint Update, int Node)> CursorLog = new List<(uint, int)>();
            /// <summary>Direction taps pressed so far; a test resets it before a run.</summary>
            internal int DirectionTaps;

            private readonly struct PendingMove
            {
                internal readonly uint Due;
                internal readonly int Scan1;
                internal readonly int Scan2;

                internal PendingMove(uint due, int scan1, int scan2)
                {
                    Due = due;
                    Scan1 = scan1;
                    Scan2 = scan2;
                }
            }

            private readonly Queue<PendingMove> _moves = new Queue<PendingMove>();
            private readonly List<int> _queued = new List<int>(2);
            private readonly List<int> _heldScans = new List<int>(2);
            private bool _down;
            private bool _tapDropped;
            private bool _tapIsLong;
            private int _tapDelay;
            private uint _holdUntil;
            private uint _freeAt;
            private int _freeScan1;
            private int _freeScan2;
            private int _heldUpdates;
            private int _homingLeft;
            private float _camFromX;
            private float _camFromY;

            internal FakeSphereGridMachine()
            {
                Board.ResetSynthetic(gridKind: 0, joinedMask: 0x7f);
                Board.Update = 10;
                Panel.Open = false;
            }

            internal void EnterChooseMoveTarget()
            {
                Panel.Open = false;
                Board.StateRva = SphereGridBoard.RvaChooseMove;
                Board.BusyFlags &= unchecked((byte)~SphereGridBoard.BusyMoveConfirmHeader);
                int chr = Board.CurrentChr;
                int slv = Board.Characters[chr].SlvAvail;
                int[] cost = SphereGridPlanner.Walk(Board, chr, slv << 2);
                for (int i = 0; i < Board.NodeCount; i++)
                {
                    bool reach = cost[i] != int.MaxValue;
                    Board.Nodes[i].MoveCost = reach ? (ushort)cost[i] : (ushort)0xffff;
                    Board.Nodes[i].Flags = (byte)(reach ? 0x01 : 0x00);
                }
                int home = Board.Characters[chr].Node;
                Board.CursorNode = (ushort)home;
                Board.MoveStart = (ushort)home;
                Board.MoveTarget = (ushort)home;
                Board.PendingSlv = 0;
                SnapCameraToCursor();
            }

            internal void Run(SphereGridDriver driver, int maxFrames = 600, bool blocked = false, bool playerActed = false)
            {
                for (int f = 0; f < maxFrames && driver.Active; f++)
                    TickOnce(driver, blocked, playerActed);
            }

            internal void TickOnce(SphereGridDriver driver, bool blocked = false, bool playerActed = false)
            {
                if (SimulateLoad)
                {
                    TickLoaded(driver, blocked, playerActed);
                    return;
                }

                LogMode();

                bool inTween = Board.ItemFrameTween;
                _frameTaps.Clear();

                driver.Tick(Board, Panel, blocked, playerActed, Now,
                    (scan, hold) => RecordTap(scan, hold, false, inTween),
                    isScanBusy: null,
                    tapQuiet: (scan, hold, quiet) => RecordTap(scan, hold, quiet, inTween));

                if (inTween && _frameTaps.Count == 0)
                    FramesWaitedForItemTween++;

                StepFrame();
            }

            /// <summary>Lane B476 review: what the driver tapped this frame, with whether it asked for it quiet.</summary>
            private void RecordTap(int scan, int hold, bool quiet, bool inTween)
            {
                TapLog.Add(new RecordedTap(Board.Update, scan, hold, quiet));
                _frameTaps.Add(scan);
                if (inTween) TapsDuringItemTween++;
            }

            private void LogMode()
            {
                SphereGridMode mode = Board.ClassifyMode(Panel);
                if (ModeLog.Count == 0 || ModeLog[ModeLog.Count - 1] != mode)
                    ModeLog.Add(mode);
            }

            /// <summary>
            /// Lane B417: one Unity frame under load, in the order of GameHost.Update. The board is what the last game
            /// update left; the poll lets an expired tap go and presses a queued one; the driver ticks on that; then the
            /// frame's game updates run with the keys as polled. What the driver taps now is queued for the next poll.
            /// </summary>
            private void TickLoaded(SphereGridDriver driver, bool blocked, bool playerActed)
            {
                LogMode();

                bool inTween = Board.ItemFrameTween;
                _frameTaps.Clear();

                Poll();
                driver.Tick(Board, Panel, blocked, playerActed, Now,
                    (scan, hold) => RecordTap(scan, hold, false, inTween),
                    IsScanBusy,
                    tapQuiet: (scan, hold, quiet) => RecordTap(scan, hold, quiet, inTween));
                if (inTween && _frameTaps.Count == 0)
                    FramesWaitedForItemTween++;
                for (int i = 0; i < _frameTaps.Count; i++) _queued.Add(_frameTaps[i]);

                int updates = _down && _tapIsLong ? LongFrameUpdates : UpdatesPerFrame;
                for (int i = 0; i < updates; i++) GameUpdate();
                Now += SecondsPerFrame;
            }

            /// <summary>GameInput's rules for an update-paced tap: held until the update counter passes hold + 2, then a release gap of 2 updates.</summary>
            private void Poll()
            {
                if (_down && Board.Update >= _holdUntil)
                {
                    _down = false;
                    _freeAt = Board.Update + 2u;
                    _freeScan1 = _heldScans.Count > 0 ? _heldScans[0] : 0;
                    _freeScan2 = _heldScans.Count > 1 ? _heldScans[1] : 0;
                }
                if (_down || _queued.Count == 0 || Board.Update < _freeAt) return;

                _heldScans.Clear();
                for (int i = 0; i < _queued.Count; i++) _heldScans.Add(_queued[i]);
                _queued.Clear();
                _down = true;
                _heldUpdates = 0;
                _holdUntil = Board.Update + 2u;
                _tapDropped = false;
                _tapIsLong = false;
                _tapDelay = 0;

                SphereGridMode mode = Board.ClassifyMode(Panel);
                bool cursorStep = (mode == SphereGridMode.ChooseMoveTarget || mode == SphereGridMode.ItemTarget)
                    && IsDirection(_heldScans[0]);
                if (cursorStep)
                {
                    int number = DirectionTaps++;
                    _tapIsLong = AllTapsLong || (LongTapParity >= 0 && number % 2 == LongTapParity);
                    _tapDropped = DropAllDirectionTaps || (DroppedTaps != null && DroppedTaps.Contains(number));
                    _tapDelay = number < CursorDelayTaps ? CursorDelayUpdates : 0;
                }
                else if (_movingFrames == 0 && _activatingFrames == 0)
                {
                    // Any other button acts on its press, as in the plain fake (a move or an activation swallows it).
                    if (SwallowCancel && _heldScans[0] == SphereGridDriver.ScanCancel)
                    {
                        SwallowedCancels++;
                        return;
                    }
                    if (mode == SphereGridMode.ChooseMoveTarget && _heldScans[0] == SphereGridDriver.ScanConfirm)
                        ConfirmNodes.Add(Board.CursorNode);
                    Dispatch(_heldScans[0], _heldScans.Count > 1 ? _heldScans[1] : 0);
                }
            }

            private bool IsScanBusy(int scan)
            {
                if (_down && _heldScans.Contains(scan)) return true;
                for (int i = 0; i < _queued.Count; i++)
                    if (_queued[i] == scan) return true;
                return Board.Update < _freeAt && (scan == _freeScan1 || scan == _freeScan2);
            }

            private static bool IsDirection(int scan) =>
                scan == SphereGridDriver.ScanUp || scan == SphereGridDriver.ScanDown
                || scan == SphereGridDriver.ScanLeft || scan == SphereGridDriver.ScanRight;

            /// <summary>One game update: animations first, then the pad (a press moves the cursor, a long hold repeats), then the cursor and camera.</summary>
            private void GameUpdate()
            {
                Board.Update++;

                if (_itemTweenFrames > 0)
                {
                    _itemTweenFrames--;
                    if (_itemTweenFrames == 0)
                        Board.BusyFlags &= unchecked((byte)~SphereGridBoard.BusyItemFrameTween);
                }

                if (_movingFrames > 0)
                {
                    _movingFrames--;
                    if (_movingFrames == 0)
                        OpenConfirmMove();
                    return;
                }

                if (_activatingFrames > 0)
                {
                    _activatingFrames--;
                    if (_activatingFrames == 0)
                        CommitUseSphere();
                    return;
                }

                if (_down && !_tapDropped)
                {
                    _heldUpdates++;
                    if (_heldUpdates == 1
                        || (_heldUpdates >= RepeatHeldUpdates && (_heldUpdates - RepeatHeldUpdates) % 3 == 0))
                    {
                        _moves.Enqueue(new PendingMove(
                            Board.Update + (uint)Math.Max(0, _tapDelay),
                            _heldScans[0], _heldScans.Count > 1 ? _heldScans[1] : 0));
                    }
                }

                StepCursor();
            }

            private void StepCursor()
            {
                if (_homingLeft > 0)
                {
                    _homingLeft--;
                    BoardNode node = Board.Nodes[Board.CursorNode];
                    float t = 1f - _homingLeft / (float)HomingUpdates;
                    Board.CamX = _camFromX + (node.X - _camFromX) * t;
                    Board.CamY = _camFromY + (node.Y - _camFromY) * t;
                    if (_homingLeft == 0)
                    {
                        Board.CamX = node.X;
                        Board.CamY = node.Y;
                        Board.BusyFlags &= unchecked((byte)~SphereGridBoard.BusySavedStateActive);
                    }
                }

                while (_moves.Count > 0 && _moves.Peek().Due <= Board.Update)
                {
                    PendingMove move = _moves.Dequeue();
                    SphereGridMode mode = Board.ClassifyMode(Panel);
                    // Locked while the camera homes, and no free cursor on any other screen.
                    if (_homingLeft > 0 || (mode != SphereGridMode.ChooseMoveTarget && mode != SphereGridMode.ItemTarget)) continue;
                    if (!TryDirectionVector(move.Scan1, move.Scan2, out float dx, out float dy)) continue;
                    int next = SphereGridPlanner.FindNodeInDirection(Board, Board.CamX, Board.CamY, dx, dy,
                        i => Board.Nodes[i].Selectable);
                    if (next < 0) continue;
                    Board.CursorNode = (ushort)next;
                    CursorLog.Add((Board.Update, next));
                    if (mode == SphereGridMode.ChooseMoveTarget)
                        Board.PendingSlv = Board.Nodes[next].MoveCostSlv;
                    HomeCamera();
                }
            }

            /// <summary>The camera glides to the node the cursor is on (the grid is Busy meanwhile), or snaps when the load model is off.</summary>
            private void HomeCamera()
            {
                if (!SimulateLoad || HomingUpdates <= 0)
                {
                    SnapCameraNow();
                    return;
                }
                _camFromX = Board.CamX;
                _camFromY = Board.CamY;
                _homingLeft = HomingUpdates;
                Board.BusyFlags |= SphereGridBoard.BusySavedStateActive;
            }

            private void StepFrame()
            {
                Board.Update++;
                Now += 1.0 / 60.0;

                if (_itemTweenFrames > 0)
                {
                    _itemTweenFrames--;
                    if (_itemTweenFrames == 0)
                        Board.BusyFlags &= unchecked((byte)~SphereGridBoard.BusyItemFrameTween);
                }

                if (_movingFrames > 0)
                {
                    _movingFrames--;
                    if (_movingFrames == 0)
                        OpenConfirmMove();
                    return;
                }

                if (_activatingFrames > 0)
                {
                    _activatingFrames--;
                    if (_activatingFrames == 0)
                        CommitUseSphere();
                    return;
                }

                if (_frameTaps.Count == 0) return;

                SphereGridMode mode = Board.ClassifyMode(Panel);
                int primary = _frameTaps[0];
                int secondary = _frameTaps.Count > 1 ? _frameTaps[1] : 0;
                if (SwallowCancel && primary == SphereGridDriver.ScanCancel)
                {
                    SwallowedCancels++;
                    return;
                }

                Dispatch(primary, secondary);
            }

            private void Dispatch(int primary, int secondary)
            {
                SphereGridMode mode = Board.ClassifyMode(Panel);

                switch (mode)
                {
                    case SphereGridMode.Browse:
                        HandleBrowseTap(primary);
                        break;
                    case SphereGridMode.CommandPanel:
                        HandleCommandTap(primary);
                        break;
                    case SphereGridMode.ChooseMoveTarget:
                        HandleChooseMoveTap(primary, secondary);
                        break;
                    case SphereGridMode.ConfirmMove:
                        HandleConfirmMoveTap(primary);
                        break;
                    case SphereGridMode.ItemsPanel:
                        HandleItemsTap(primary);
                        break;
                    case SphereGridMode.ItemTarget:
                        HandleItemTargetTap(primary, secondary);
                        break;
                }
            }

            private void HandleBrowseTap(int scan)
            {
                if (scan == SphereGridDriver.ScanR1)
                {
                    CycleNextJoinedChr();
                }
                else if (scan == SphereGridDriver.ScanConfirm)
                {
                    OpenCommandPanel();
                }
            }

            private void HandleCommandTap(int scan)
            {
                if (scan == SphereGridDriver.ScanR1)
                {
                    CycleNextJoinedChr();
                }
                else if (scan == SphereGridDriver.ScanUp)
                {
                    if (Panel.Cursor > 0) Panel.Cursor--;
                }
                else if (scan == SphereGridDriver.ScanDown)
                {
                    if (Panel.Cursor + 1 < Panel.EntryCount) Panel.Cursor++;
                }
                else if (scan == SphereGridDriver.ScanCancel)
                {
                    Panel.Open = false;
                    Board.StateRva = SphereGridBoard.RvaHelp;
                }
                else if (scan == SphereGridDriver.ScanConfirm)
                {
                    if (Panel.Cursor == 0) EnterChooseMoveTarget();
                    else if (Panel.Cursor == 1) OpenItemsPanel();
                }
            }

            private void HandleChooseMoveTap(int scan1, int scan2)
            {
                if (scan1 == SphereGridDriver.ScanCancel)
                {
                    ClearNodeSelectionFlags();
                    Board.StateRva = SphereGridBoard.RvaHelp;
                    Board.PendingSlv = 0;
                    return;
                }
                if (scan1 == SphereGridDriver.ScanConfirm)
                {
                    Board.MoveTarget = Board.CursorNode;
                    Board.StateRva = SphereGridBoard.RvaMoving;
                    _movingFrames = 2;
                    return;
                }
                if (TryDirectionVector(scan1, scan2, out float dx, out float dy))
                {
                    int next = SphereGridPlanner.FindNodeInDirection(Board, Board.CamX, Board.CamY, dx, dy,
                        i => Board.Nodes[i].Selectable);
                    if (next >= 0)
                    {
                        Board.CursorNode = (ushort)next;
                        Board.PendingSlv = Board.Nodes[next].MoveCostSlv;
                        SnapCameraToCursor();
                    }
                }
            }

            private void HandleConfirmMoveTap(int scan)
            {
                if (scan == SphereGridDriver.ScanUp)
                {
                    if (Panel.Cursor > 0) Panel.Cursor--;
                }
                else if (scan == SphereGridDriver.ScanDown)
                {
                    if (Panel.Cursor + 1 < Panel.EntryCount) Panel.Cursor++;
                }
                else if (scan == SphereGridDriver.ScanConfirm)
                {
                    int chr = Board.CurrentChr;
                    if (Panel.Cursor == 1)
                    {
                        Board.Characters[chr].Node = _moveOrigin;
                        foreach (int link in _provisionalLinks) Board.Links[link].Travelled &= (byte)~(1 << chr);
                    }
                    else
                    {
                        int target = Board.CursorNode;
                        int slvCost = Board.Nodes[target].MoveCostSlv;
                        if (slvCost > 0)
                        {
                            Board.Characters[chr].SlvAvail = (byte)Math.Max(0, Board.Characters[chr].SlvAvail - slvCost);
                            Board.Characters[chr].SlvSpent = (byte)(Board.Characters[chr].SlvSpent + slvCost);
                        }
                        Board.Characters[chr].Node = (ushort)target;
                        Board.Characters[chr].WorldX = Board.Nodes[target].X;
                        Board.Characters[chr].WorldY = Board.Nodes[target].Y;
                    }
                    Panel.Open = false;
                    Board.BusyFlags &= unchecked((byte)~SphereGridBoard.BusyMoveConfirmHeader);
                    ClearNodeSelectionFlags();
                    Board.PendingSlv = 0;
                    Board.StateRva = SphereGridBoard.RvaHelp;
                    Board.CursorNode = Board.Characters[chr].Node;
                    SnapCameraToCursor();
                }
            }

            private void HandleItemsTap(int scan)
            {
                if (scan == SphereGridDriver.ScanUp)
                {
                    if (Panel.Cursor > 0) Panel.Cursor--;
                }
                else if (scan == SphereGridDriver.ScanDown)
                {
                    if (Panel.Cursor + 1 < Panel.EntryCount) Panel.Cursor++;
                }
                else if (scan == SphereGridDriver.ScanCancel)
                {
                    OpenCommandPanel();
                }
                else if (scan == SphereGridDriver.ScanConfirm)
                {
                    int row = Panel.Cursor;
                    if (row >= 0 && row < Panel.EntryCount && !Panel.Entries[row].Locked)
                        EnterItemTarget((ushort)Panel.Entries[row].B);
                }
            }

            private void HandleItemTargetTap(int scan1, int scan2)
            {
                if (scan1 == SphereGridDriver.ScanCancel)
                {
                    Board.SelectedSphereItem = 0;
                    ClearNodeSelectionFlags();
                    OpenItemsPanel();
                    return;
                }
                if (scan1 == SphereGridDriver.ScanConfirm)
                {
                    Board.StateRva = SphereGridBoard.RvaRestoreSaved;
                    Board.BusyFlags |= SphereGridBoard.BusyVfxActive;
                    _activatingFrames = 2;
                    return;
                }
                if (TryDirectionVector(scan1, scan2, out float dx, out float dy))
                {
                    int next = SphereGridPlanner.FindNodeInDirection(Board, Board.CamX, Board.CamY, dx, dy,
                        i => Board.Nodes[i].Selectable);
                    if (next >= 0)
                    {
                        Board.CursorNode = (ushort)next;
                        SnapCameraToCursor();
                    }
                }
            }

            private void OpenCommandPanel()
            {
                Panel.Open = true;
                Panel.Shown = true;
                Panel.Panel = SphereGridPanel.CommandPanel;
                Panel.Handler = SphereGridBoard.HandlerCommand;
                Panel.Columns = 1;
                Panel.Rows = 2;
                Panel.Count = 2;
                Panel.EntryCount = 2;
                Panel.Cursor = 0;
                Panel.Scroll = 0;
                Panel.Entries[0].B = 0x1e;
                Panel.Entries[0].Locked = Board.MoveLocked;
                Panel.Entries[1].B = 0x1f;
                Panel.Entries[1].Locked = Board.UseLocked;
                Board.StateRva = SphereGridBoard.RvaHelp;
            }

            private readonly List<int> _provisionalLinks = new List<int>();
            private ushort _moveOrigin;
            private void OpenConfirmMove()
            {
                // At Yes/No the game has moved the character and marked new links, but
                // hasn't charged levels. No undoes only this move's new travel marks.
                int chr = Board.CurrentChr;
                _moveOrigin = Board.Characters[chr].Node;
                _provisionalLinks.Clear();
                if (SphereGridPlanner.TryReconstructGameMovePath(Board, _moveOrigin, Board.CursorNode, out _, out int[] links))
                    foreach (int link in links)
                        if (!Board.Links[link].IsTravelledBy(chr))
                        {
                            _provisionalLinks.Add(link);
                            Board.Links[link].Travelled |= (byte)(1 << chr);
                        }
                Board.Characters[chr].Node = Board.CursorNode;
                Panel.Open = true;
                Panel.Shown = true;
                Panel.Panel = SphereGridPanel.ConfirmPanel;
                Panel.Handler = SphereGridBoard.HandlerActivate;
                Panel.Columns = 1;
                Panel.Rows = 2;
                Panel.Count = 2;
                Panel.EntryCount = 2;
                Panel.Cursor = 0;
                Panel.Scroll = 0;
                Panel.Entries[0].Locked = false;
                Panel.Entries[1].Locked = false;
                Board.StateRva = SphereGridBoard.RvaOpenActivate;
                Board.BusyFlags |= SphereGridBoard.BusyMoveConfirmHeader;
            }

            private void OpenItemsPanel()
            {
                Panel.Open = true;
                Panel.Shown = true;
                Panel.Panel = SphereGridPanel.ItemsPanel;
                Panel.Handler = SphereGridBoard.HandlerItems;
                Panel.Columns = 1;
                Panel.Scroll = 0;
                int count = 0;
                for (int i = 0; i < Board.SphereCount && count < SphereGridPanel.MaxEntries; i++)
                {
                    if (Board.Spheres[i].Count == 0) continue;
                    Panel.Entries[count].A = 0;
                    Panel.Entries[count].B = Board.Spheres[i].ItemId;
                    Panel.Entries[count].Locked = false;
                    count++;
                }
                Panel.Rows = (short)count;
                Panel.Count = (short)count;
                Panel.EntryCount = count;
                Panel.Cursor = 0;
            }

            private void EnterItemTarget(ushort itemId)
            {
                Panel.Open = false;
                Board.SelectedSphereItem = itemId;
                Board.StateRva = SphereGridBoard.RvaItemTarget;
                if (ItemTweenDurationFrames > 0)
                {
                    _itemTweenFrames = ItemTweenDurationFrames;
                    Board.BusyFlags |= SphereGridBoard.BusyItemFrameTween;
                }

                Board.RebuildAdjacencyIfNeeded();
                int chr = Board.CurrentChr;
                int home = Board.Characters[chr].Node;
                ushort activates = 0;
                if (Board.TryFindSphere(itemId, out int spIdx))
                    activates = Board.Spheres[spIdx].Activates;

                int firstSelectable = -1;
                for (int i = 0; i < Board.NodeCount; i++)
                {
                    bool inRange = i == home || Board.AreLinked(home, i);
                    bool canLit = inRange
                        && SphereGridPlanner.HasBasicGain(Board, chr, i, out BoardKind info)
                        && (activates & info.Bits) != 0;
                    if (inRange && Board.TryGetExactKind(Board.Nodes[i].Kind, out var kind) && kind.IsLock
                        && spIdx >= 0 && Board.Spheres[spIdx].IsKeySphere && Board.Spheres[spIdx].Special == kind.LockLevel)
                        canLit = true;
                    Board.Nodes[i].Flags = (byte)(canLit ? 0x01 : 0x00);
                    if (canLit && firstSelectable < 0) firstSelectable = i;
                }

                if (firstSelectable >= 0)
                    Board.CursorNode = (ushort)firstSelectable;
                SnapCameraToCursor();
            }

            private void CommitUseSphere()
            {
                int chr = Board.CurrentChr;
                int target = Board.CursorNode;
                if (Board.TryGetExactKind(Board.Nodes[target].Kind, out var kind) && kind.IsLock)
                    Board.Nodes[target].Kind = KindEmpty;
                else Board.Nodes[target].ActMask |= (byte)(1 << chr);
                if (Board.TryFindSphere(Board.SelectedSphereItem, out int spIdx) && Board.Spheres[spIdx].Count > 0)
                    Board.Spheres[spIdx].Count--;
                Board.SelectedSphereItem = 0;
                Board.BusyFlags &= unchecked((byte)~SphereGridBoard.BusyVfxActive);
                ClearNodeSelectionFlags();
                Board.StateRva = SphereGridBoard.RvaHelp;
                Board.CursorNode = Board.Characters[chr].Node;
                SnapCameraToCursor();
            }

            private void CycleNextJoinedChr()
            {
                for (int step = 1; step <= SphereGridBoard.MaxCharacters; step++)
                {
                    int next = (Board.CurrentChr + step) % SphereGridBoard.MaxCharacters;
                    if (Board.IsJoined(next))
                    {
                        Board.CurrentChr = (byte)next;
                        Board.CursorNode = Board.Characters[next].Node;
                        SnapCameraToCursor();
                        return;
                    }
                }
            }

            private void ClearNodeSelectionFlags()
            {
                for (int i = 0; i < Board.NodeCount; i++)
                {
                    Board.Nodes[i].Flags = 0;
                    Board.Nodes[i].MoveCost = 0xffff;
                }
            }

            private void SnapCameraToCursor() => HomeCamera();

            private void SnapCameraNow()
            {
                if (Board.CursorNode < Board.NodeCount)
                {
                    Board.CamX = Board.Nodes[Board.CursorNode].X;
                    Board.CamY = Board.Nodes[Board.CursorNode].Y;
                }
            }

            private static bool TryDirectionVector(int scan1, int scan2, out float dx, out float dy)
            {
                dx = 0f;
                dy = 0f;
                AccumulateDir(scan1, ref dx, ref dy);
                if (scan2 != 0) AccumulateDir(scan2, ref dx, ref dy);
                return dx != 0f || dy != 0f;
            }

            private static void AccumulateDir(int scan, ref float dx, ref float dy)
            {
                switch (scan)
                {
                    case SphereGridDriver.ScanUp: dy -= 1f; break;
                    case SphereGridDriver.ScanDown: dy += 1f; break;
                    case SphereGridDriver.ScanLeft: dx -= 1f; break;
                    case SphereGridDriver.ScanRight: dx += 1f; break;
                }
            }
        }

        [Test]
        public void DriverStartSwitchCharacterTapsR1UntilTargetChrReached()
        {
            var machine = new FakeSphereGridMachine();
            machine.Board.ResetSynthetic(gridKind: 0, joinedMask: 0x15); // chrs 0, 2, 4 joined
            machine.Board.Update = 10;
            PopulateStandardKinds(machine.Board);
            machine.Board.AddNode(0, 0, KindEmpty);
            machine.Board.AddNode(30, 0, KindEmpty);
            machine.Board.AddNode(60, 0, KindEmpty);
            machine.Board.SetCharacter(0, node: 0, slvAvail: 3);
            machine.Board.SetCharacter(2, node: 1, slvAvail: 3);
            machine.Board.SetCharacter(4, node: 2, slvAvail: 3);
            machine.Board.CurrentChr = 0;

            var driver = new SphereGridDriver();
            Assert.That(driver.StartSwitchCharacter(4), Is.True);
            machine.Run(driver, maxFrames: 100);

            Assert.That(driver.Active, Is.False);
            Assert.That(driver.LastNoticeIsError, Is.False);
            Assert.That(machine.Board.CurrentChr, Is.EqualTo(4));
            Assert.That(machine.TapLog.Count, Is.EqualTo(2));
            Assert.That(machine.TapLog[0].Scan, Is.EqualTo(SphereGridDriver.ScanR1));
            Assert.That(machine.TapLog[1].Scan, Is.EqualTo(SphereGridDriver.ScanR1));
        }

        [Test]
        public void DriverStartMoveFromBrowseOpensCommandWalksConfirmsAndFinishesAtTarget()
        {
            var machine = new FakeSphereGridMachine();
            machine.Board.ResetSynthetic(gridKind: 0, joinedMask: 0x01);
            machine.Board.Update = 10;
            PopulateStandardKinds(machine.Board);

            machine.Board.AddNode(0, 0, KindEmpty);
            machine.Board.AddNode(30, 0, KindStr4);
            machine.Board.AddNode(60, 0, KindStr4);
            machine.Board.AddNode(90, 0, KindStr4);
            machine.Board.AddLink(0, 1);
            machine.Board.AddLink(1, 2);
            machine.Board.AddLink(2, 3);
            machine.Board.SetCharacter(0, node: 0, slvAvail: 5);
            machine.Board.CursorNode = 0;

            var driver = new SphereGridDriver();
            Assert.That(driver.StartMove(chr: 0, targetNode: 3, confirm: true), Is.True);
            machine.Run(driver, maxFrames: 200);

            Assert.That(driver.Active, Is.False);
            Assert.That(driver.LastNoticeIsError, Is.False);
            Assert.That(machine.Board.Characters[0].Node, Is.EqualTo(3));
            Assert.That(machine.Board.Characters[0].SlvAvail, Is.EqualTo(2));
            Assert.That(machine.Board.Links[0].IsTravelledBy(0), Is.True);
            Assert.That(machine.Board.Links[1].IsTravelledBy(0), Is.True);
            Assert.That(machine.Board.Links[2].IsTravelledBy(0), Is.True);
            Assert.That(machine.ModeLog, Has.Member(SphereGridMode.Browse));
            Assert.That(machine.ModeLog, Has.Member(SphereGridMode.CommandPanel));
            Assert.That(machine.ModeLog, Has.Member(SphereGridMode.ChooseMoveTarget));
            Assert.That(machine.ModeLog, Has.Member(SphereGridMode.ConfirmMove));

            // Cancelling at ConfirmMove (confirm: false) chooses row 1 (No) and leaves character & S.Lv unchanged.
            Assert.That(driver.StartMove(chr: 0, targetNode: 0, confirm: false), Is.True);
            machine.Run(driver, maxFrames: 200);
            Assert.That(driver.Active, Is.False);
            Assert.That(driver.LastNoticeIsError, Is.False);
            Assert.That(machine.Board.Characters[0].Node, Is.EqualTo(3));
            Assert.That(machine.Board.Characters[0].SlvAvail, Is.EqualTo(2));
        }

        [Test]
        public void DriverStartMoveAlreadyInChooseMoveTargetWalksDirectlyWithoutCancel()
        {
            var machine = new FakeSphereGridMachine();
            machine.Board.ResetSynthetic(gridKind: 0, joinedMask: 0x01);
            machine.Board.Update = 10;
            PopulateStandardKinds(machine.Board);

            machine.Board.AddNode(0, 0, KindEmpty);
            machine.Board.AddNode(30, 0, KindStr4);
            machine.Board.AddNode(60, 0, KindStr4);
            machine.Board.AddLink(0, 1);
            machine.Board.AddLink(1, 2);
            machine.Board.SetCharacter(0, node: 0, slvAvail: 4);
            machine.EnterChooseMoveTarget();

            var driver = new SphereGridDriver();
            Assert.That(driver.StartMove(chr: 0, targetNode: 2, confirm: true), Is.True);
            machine.Run(driver, maxFrames: 200);

            Assert.That(driver.Active, Is.False);
            Assert.That(driver.LastNoticeIsError, Is.False);
            Assert.That(machine.Board.Characters[0].Node, Is.EqualTo(2));
            for (int i = 0; i < machine.TapLog.Count; i++)
            {
                Assert.That(machine.TapLog[i].Scan, Is.Not.EqualTo(SphereGridDriver.ScanCancel),
                    "Already in ChooseMoveTarget must walk directly without tapping Cancel");
            }
        }

        // =========================================================================
        // Lane B476 review: one request of the player's is one cursor walk, whatever it taps
        // =========================================================================

        private static string DescribeTaps(List<RecordedTap> taps)
        {
            var parts = new string[taps.Count];
            for (int i = 0; i < taps.Count; i++)
                parts[i] = "0x" + taps[i].Scan.ToString("x") + (taps[i].Quiet ? " quiet" : "");
            return string.Join(", ", parts);
        }

        private static List<RecordedTap> DirectionTapsOf(List<RecordedTap> taps)
        {
            var directions = new List<RecordedTap>();
            for (int i = 0; i < taps.Count; i++)
                if (CursorWalk.MovesCursor(taps[i].Scan)) directions.Add(taps[i]);
            return directions;
        }

        /// <summary>Lane B476 review: one sounding direction tap in all of <paramref name="taps"/>, and it is the first.</summary>
        private static void AssertOneCursorSound(List<RecordedTap> taps, string what)
        {
            List<RecordedTap> directions = DirectionTapsOf(taps);
            Assert.That(directions.Count, Is.GreaterThanOrEqualTo(2),
                what + ": the request must tap the cursor more than once; taps: " + DescribeTaps(taps));
            int sounding = 0;
            foreach (RecordedTap tap in directions) if (!tap.Quiet) sounding++;
            Assert.That(sounding, Is.EqualTo(1), what + ": one cursor sound for the request, but the taps were " + DescribeTaps(taps));
            Assert.That(directions[0].Quiet, Is.False, what + ": the first tap is the one that sounds; taps: " + DescribeTaps(taps));
        }

        /// <summary>An open item list of <paramref name="entries"/> rows in <paramref name="columns"/> columns.</summary>
        private static SphereGridPanel OpenRows(byte columns, int entries, short cursor)
        {
            return new SphereGridPanel
            {
                Open = true,
                Shown = true,
                Panel = SphereGridPanel.ItemsPanel,
                Handler = SphereGridBoard.HandlerItems,
                Columns = columns,
                Rows = (short)((entries + columns - 1) / columns),
                Count = (short)entries,
                EntryCount = entries,
                Cursor = cursor,
                Scroll = 0,
            };
        }

        /// <summary>
        /// Lane B476 review: steps a PanelRow goal as the game answers each direction tap one row or one column
        /// on, two updates after it was sent; the taps, with whether each was sent quiet.
        /// </summary>
        private static List<RecordedTap> WalkPanel(SphereGridBoard board, SphereGridPanel panel, SphereGridDriver driver)
        {
            var log = new List<RecordedTap>();
            int cols = panel.Columns > 1 ? panel.Columns : 1;
            int step = 0; // what the tap in flight does to the cursor
            double now = 1.0;
            for (int frame = 0; frame < 100 && driver.Active; frame++)
            {
                panel.Cursor = (short)(panel.Cursor + step);
                step = 0;
                board.Update += 2;
                now += 0.04;
                driver.Tick(board, panel, blocked: false, playerActed: false, now,
                    (scan, hold) => log.Add(new RecordedTap(board.Update, scan, hold)),
                    isScanBusy: null,
                    tapQuiet: (scan, hold, quiet) => log.Add(new RecordedTap(board.Update, scan, hold, quiet)));
                if (log.Count > 0 && log[log.Count - 1].Update == board.Update)
                {
                    int scan = log[log.Count - 1].Scan;
                    if (scan == SphereGridDriver.ScanDown) step = cols;
                    else if (scan == SphereGridDriver.ScanUp) step = -cols;
                    else if (scan == SphereGridDriver.ScanRight) step = 1;
                    else if (scan == SphereGridDriver.ScanLeft) step = -1;
                }
            }
            return log;
        }

        private static SphereGridBoard GridForPanelWalks()
        {
            var board = new SphereGridBoard();
            board.ResetSynthetic(gridKind: 0, joinedMask: 0x01);
            board.Update = 10;
            board.StateRva = SphereGridBoard.RvaHelp;
            PopulateStandardKinds(board);
            return board;
        }

        [Test]
        public void PanelRowWalkOfFiveRowsSoundsOnce()
        {
            var board = GridForPanelWalks();
            var panel = OpenRows(1, 8, 0);
            var driver = new SphereGridDriver();
            Assert.That(driver.StartPanelRow(SphereGridPanel.ItemsPanel, targetRow: 5, confirm: false), Is.True);
            List<RecordedTap> taps = WalkPanel(board, panel, driver);
            Assert.That(driver.Active, Is.False, "the row was reached: " + driver.LastNotice);
            Assert.That(panel.Cursor, Is.EqualTo(5));
            Assert.That(taps.Count, Is.EqualTo(5), "five rows down, a tap each: " + DescribeTaps(taps));
            AssertOneCursorSound(taps, "a clicked row five rows down");
        }

        [Test]
        public void PanelRowWalkOfATwoColumnListSoundsOnce()
        {
            var board = GridForPanelWalks();
            var panel = OpenRows(2, 8, 0);
            var driver = new SphereGridDriver();
            Assert.That(driver.StartPanelRow(SphereGridPanel.ItemsPanel, targetRow: 5, confirm: false), Is.True);
            List<RecordedTap> taps = WalkPanel(board, panel, driver);
            Assert.That(driver.Active, Is.False, "the row was reached: " + driver.LastNotice);
            Assert.That(panel.Cursor, Is.EqualTo(5));
            Assert.That(taps.Count, Is.EqualTo(3), "down, down, right: " + DescribeTaps(taps));
            Assert.That(taps[2].Scan, Is.EqualTo(SphereGridDriver.ScanRight));
            AssertOneCursorSound(taps, "a clicked row of a two-column list");
        }

        [Test]
        public void ARowAlreadyUnderTheCursorIsNoWalkAndSoNoTap()
        {
            var board = GridForPanelWalks();
            var panel = OpenRows(1, 8, 3);
            var driver = new SphereGridDriver();
            Assert.That(driver.StartPanelRow(SphereGridPanel.ItemsPanel, targetRow: 3, confirm: false), Is.True);
            List<RecordedTap> taps = WalkPanel(board, panel, driver);
            Assert.That(driver.Active, Is.False);
            Assert.That(taps, Is.Empty, "already on the row: nothing to tap, nothing to sound");
        }

        [Test]
        public void EveryWheelNotchIsOneMoveAndSoundsOnce()
        {
            var board = GridForPanelWalks();
            var panel = OpenRows(1, 8, 1);
            var driver = new SphereGridDriver();
            // three notches before the list has moved
            Assert.That(driver.StepPanelWheel(panel, +1), Is.True);
            Assert.That(driver.StepPanelWheel(panel, +1), Is.True);
            Assert.That(driver.StepPanelWheel(panel, +1), Is.True);
            Assert.That(driver.PanelTargetRow, Is.EqualTo(4));
            List<RecordedTap> taps = WalkPanel(board, panel, driver);
            Assert.That(driver.Active, Is.False, driver.LastNotice);
            Assert.That(panel.Cursor, Is.EqualTo(4));
            Assert.That(taps.Count, Is.EqualTo(3), "a row a notch: " + DescribeTaps(taps));
            foreach (RecordedTap tap in taps)
                Assert.That(tap.Quiet, Is.False, "a notch is a move of the player's own, and sounds: " + DescribeTaps(taps));

            // and once the list has stopped, one notch more
            Assert.That(driver.StepPanelWheel(panel, +1), Is.True);
            taps = WalkPanel(board, panel, driver);
            Assert.That(panel.Cursor, Is.EqualTo(5));
            Assert.That(taps.Count, Is.EqualTo(1));
            Assert.That(taps[0].Quiet, Is.False);
        }

        [Test]
        public void NodeRouteWalkSoundsOnce()
        {
            var machine = new FakeSphereGridMachine();
            machine.Board.ResetSynthetic(gridKind: 0, joinedMask: 0x01);
            machine.Board.Update = 10;
            PopulateStandardKinds(machine.Board);
            machine.Board.AddNode(0, 0, KindEmpty);
            machine.Board.AddNode(30, 0, KindEmpty);
            machine.Board.AddNode(60, 0, KindEmpty);
            machine.Board.AddNode(90, 0, KindEmpty);
            machine.Board.AddLink(0, 1);
            machine.Board.AddLink(1, 2);
            machine.Board.AddLink(2, 3);
            machine.Board.SetCharacter(0, node: 0, slvAvail: 5);
            machine.EnterChooseMoveTarget();

            var driver = new SphereGridDriver();
            Assert.That(driver.StartMove(chr: 0, targetNode: 3, confirm: true), Is.True);
            machine.Run(driver, maxFrames: 200);
            Assert.That(driver.Active, Is.False);
            Assert.That(machine.Board.Characters[0].Node, Is.EqualTo(3));
            List<RecordedTap> directions = DirectionTapsOf(machine.TapLog);
            Assert.That(directions.Count, Is.EqualTo(3), DescribeTaps(machine.TapLog));
            Assert.That(directions[0].Quiet, Is.False, "the first step sounds: " + DescribeTaps(machine.TapLog));
            Assert.That(directions[1].Quiet, Is.True, DescribeTaps(machine.TapLog));
            Assert.That(directions[2].Quiet, Is.True, DescribeTaps(machine.TapLog));
        }

        [Test]
        public void MoveRequestAnsweredNoOnTheGamesCardSoundsOnce()
        {
            // One request: back three nodes, then No on the game's own card (one row down).
            var machine = new FakeSphereGridMachine();
            machine.Board.ResetSynthetic(gridKind: 0, joinedMask: 0x01);
            machine.Board.Update = 10;
            PopulateStandardKinds(machine.Board);
            machine.Board.AddNode(0, 0, KindEmpty);
            machine.Board.AddNode(30, 0, KindEmpty);
            machine.Board.AddNode(60, 0, KindEmpty);
            machine.Board.AddNode(90, 0, KindEmpty);
            machine.Board.AddLink(0, 1);
            machine.Board.AddLink(1, 2);
            machine.Board.AddLink(2, 3);
            machine.Board.SetCharacter(0, node: 3, slvAvail: 5);
            machine.EnterChooseMoveTarget();

            var driver = new SphereGridDriver();
            Assert.That(driver.StartMove(chr: 0, targetNode: 0, confirm: false), Is.True);
            machine.Run(driver, maxFrames: 300);
            Assert.That(driver.Active, Is.False);
            Assert.That(driver.LastNoticeIsError, Is.False, driver.LastNotice);
            Assert.That(machine.Board.Characters[0].Node, Is.EqualTo(3), "no move was made");
            Assert.That(machine.ModeLog, Has.Member(SphereGridMode.ConfirmMove));
            List<RecordedTap> directions = DirectionTapsOf(machine.TapLog);
            Assert.That(directions.Count, Is.EqualTo(4), "three steps, then the card's row: " + DescribeTaps(machine.TapLog));
            AssertOneCursorSound(machine.TapLog, "a move answered No");
        }

        [Test]
        public void UseSphereRequestSoundsOnce()
        {
            // One request (use a Power sphere on node 2): the command panel's row, four rows of the item list and
            // one node step.
            var machine = new FakeSphereGridMachine();
            machine.Board.ResetSynthetic(gridKind: 0, joinedMask: 0x01);
            machine.Board.Update = 10;
            PopulateStandardKinds(machine.Board);
            machine.Board.AddSphere(ItemMana, sphereId: 1, count: 3, behaviour: 1, activates: 0x020c);
            machine.Board.AddSphere(ItemSpeed, sphereId: 2, count: 3, behaviour: 1, activates: 0x0301);
            machine.Board.AddSphere(ItemAbility, sphereId: 3, count: 3, behaviour: 1, activates: 0x0401);
            machine.Board.AddSphere(ItemFortune, sphereId: 4, count: 3, behaviour: 1, activates: 0x0501);
            machine.Board.AddSphere(ItemPower, sphereId: 0, count: 4, behaviour: 1, activates: 0x0103);
            machine.Board.AddNode(0, 0, KindEmpty);
            machine.Board.AddNode(30, 0, KindStr4);
            machine.Board.AddNode(0, 30, KindHp200);
            machine.Board.AddLink(0, 1);
            machine.Board.AddLink(0, 2);
            machine.Board.SetCharacter(0, node: 0, slvAvail: 2);
            machine.Board.CursorNode = 0;

            var driver = new SphereGridDriver();
            Assert.That(driver.StartUseSphere(chr: 0, itemId: ItemPower, targetNode: 2), Is.True);
            machine.Run(driver, maxFrames: 300);
            Assert.That(driver.Active, Is.False);
            Assert.That(driver.LastNoticeIsError, Is.False, driver.LastNotice);
            Assert.That(machine.Board.Nodes[2].IsActivatedBy(0), Is.True, "the sphere was used");
            Assert.That(machine.ModeLog, Has.Member(SphereGridMode.CommandPanel));
            Assert.That(machine.ModeLog, Has.Member(SphereGridMode.ItemsPanel));
            Assert.That(DirectionTapsOf(machine.TapLog).Count, Is.GreaterThanOrEqualTo(6),
                "the command panel's row, four item rows, a node step: " + DescribeTaps(machine.TapLog));
            AssertOneCursorSound(machine.TapLog, "a use-sphere request");
        }

        [Test]
        public void DriverStartUseSphereSelectsItemWaitsOutItemFrameTweenAndActivatesTarget()
        {
            var machine = new FakeSphereGridMachine { ItemTweenDurationFrames = 6 };
            machine.Board.ResetSynthetic(gridKind: 0, joinedMask: 0x01);
            machine.Board.Update = 10;
            PopulateStandardKinds(machine.Board);
            // Put Mana at row 0 and Power at row 1 so the driver must navigate panel 8.
            machine.Board.AddSphere(ItemMana, sphereId: 1, count: 3, behaviour: 1, activates: 0x020c);
            machine.Board.AddSphere(ItemPower, sphereId: 0, count: 4, behaviour: 1, activates: 0x0103);

            machine.Board.AddNode(0, 0, KindEmpty);  // 0 (home)
            machine.Board.AddNode(30, 0, KindStr4);  // 1 (first selectable target)
            machine.Board.AddNode(0, 30, KindHp200); // 2 (desired target -> requires cursor step from 1)
            machine.Board.AddLink(0, 1);
            machine.Board.AddLink(0, 2);
            machine.Board.SetCharacter(0, node: 0, slvAvail: 2);
            machine.Board.CursorNode = 0;

            var driver = new SphereGridDriver();
            Assert.That(driver.StartUseSphere(chr: 0, itemId: ItemPower, targetNode: 2), Is.True);
            machine.Run(driver, maxFrames: 200);

            Assert.That(driver.Active, Is.False);
            Assert.That(driver.LastNoticeIsError, Is.False);
            Assert.That(machine.Board.Nodes[2].IsActivatedBy(0), Is.True);
            Assert.That(machine.Board.Nodes[1].IsActivatedBy(0), Is.False);
            Assert.That(machine.Board.SphereHeldCount(ItemPower), Is.EqualTo(3));
            Assert.That(machine.TapsDuringItemTween, Is.EqualTo(0), "Driver must wait out ItemFrameTween before tapping");
            Assert.That(machine.FramesWaitedForItemTween, Is.GreaterThanOrEqualTo(4));
        }

        [Test]
        public void DriverStartSweepExecutesMultiStopSweepSkipsLocksAndActivatesEveryBasicNode()
        {
            var machine = new FakeSphereGridMachine { ItemTweenDurationFrames = 3 };
            machine.Board.ResetSynthetic(gridKind: 0, joinedMask: 0x01);
            machine.Board.Update = 10;
            PopulateStandardKinds(machine.Board);
            PopulateOrdinarySpheres(machine.Board, power: 5, mana: 5, speed: 5, ability: 5, fortune: 5);
            PopulateKeyAndMasterSpheres(machine.Board, keyCount: 5, masterCount: 5);

            // Multi-stop sweep route: 0 -> 1 -> 2 -> 3 with adjacent basic nodes AND Lv.1/Lv.2 locks.
            machine.Board.AddNode(0, 0, KindEmpty);     // 0 (home)
            machine.Board.AddNode(40, 0, KindStr4);     // 1 (on-route basic)
            machine.Board.AddNode(80, 0, KindEmpty);    // 2
            machine.Board.AddNode(120, 0, KindAbility); // 3 (on-route ability, target)
            machine.Board.AddNode(0, 40, KindHp200);    // 4 (adjacent to 0)
            machine.Board.AddNode(40, 40, KindMag3);    // 5 (adjacent to 1)
            machine.Board.AddNode(40, -40, KindLock1);  // 6 (Lv.1 Lock -> SKIP)
            machine.Board.AddNode(80, 40, KindAgi2);    // 7 (adjacent to 2)
            machine.Board.AddNode(80, -40, KindLock2);  // 8 (Lv.2 Lock -> SKIP)
            machine.Board.AddNode(120, 40, KindLuck1);  // 9 (adjacent to 3)

            machine.Board.AddLink(0, 1);
            machine.Board.AddLink(1, 2);
            machine.Board.AddLink(2, 3);
            machine.Board.AddLink(0, 4);
            machine.Board.AddLink(1, 5);
            machine.Board.AddLink(1, 6);
            machine.Board.AddLink(2, 7);
            machine.Board.AddLink(2, 8);
            machine.Board.AddLink(3, 9);
            machine.Board.SetCharacter(0, node: 0, slvAvail: 10);
            machine.Board.CursorNode = 0;

            SweepPlan plan = SphereGridPlanner.PlanSweep(machine.Board, chr: 0, target: 3);
            Assert.That(plan.Reachable, Is.True);
            Assert.That(plan.CanAfford, Is.True);
            Assert.That(plan.AllLights.Count, Is.EqualTo(6));

            var driver = new SphereGridDriver();
            Assert.That(driver.StartSweep(plan), Is.True);
            machine.Run(driver, maxFrames: 1200);

            Assert.That(driver.Active, Is.False);
            Assert.That(driver.LastNoticeIsError, Is.False, "Unexpected sweep error: " + driver.LastNotice);
            Assert.That(driver.LastNotice, Does.Contain("6 activated"));
            Assert.That(machine.Board.Characters[0].Node, Is.EqualTo(3));

            // Every basic node on or adjacent to the route was activated.
            int[] expectedLit = new int[] { 1, 3, 4, 5, 7, 9 };
            for (int i = 0; i < expectedLit.Length; i++)
                Assert.That(machine.Board.Nodes[expectedLit[i]].IsActivatedBy(0), Is.True, "Node #" + expectedLit[i] + " should be lit");

            // Locks were strictly skipped and Key Spheres were untouched.
            Assert.That(machine.Board.Nodes[6].Kind, Is.EqualTo(KindLock1));
            Assert.That(machine.Board.Nodes[6].ActMask, Is.EqualTo(0));
            Assert.That(machine.Board.Nodes[8].Kind, Is.EqualTo(KindLock2));
            Assert.That(machine.Board.Nodes[8].ActMask, Is.EqualTo(0));
            Assert.That(machine.Board.SphereHeldCount(ItemLv1Key), Is.EqualTo(5));
            Assert.That(machine.Board.SphereHeldCount(ItemLv2Key), Is.EqualTo(5));
            Assert.That(machine.Board.SphereHeldCount(ItemMaster), Is.EqualTo(5));

            // Ordinary sphere stock decreased by exact activations.
            Assert.That(machine.Board.SphereHeldCount(ItemPower), Is.EqualTo(3));
            Assert.That(machine.Board.SphereHeldCount(ItemMana), Is.EqualTo(4));
            Assert.That(machine.Board.SphereHeldCount(ItemSpeed), Is.EqualTo(4));
            Assert.That(machine.Board.SphereHeldCount(ItemAbility), Is.EqualTo(4));
            Assert.That(machine.Board.SphereHeldCount(ItemFortune), Is.EqualTo(4));
        }

        [Test]
        public void DriverRespectsSameButtonGapUpdatesBetweenConsecutiveSameScanTaps()
        {
            var machine = new FakeSphereGridMachine();
            machine.Board.ResetSynthetic(gridKind: 0, joinedMask: 0x01);
            machine.Board.Update = 10;
            PopulateStandardKinds(machine.Board);

            // 4 collinear nodes so moving 0 -> 3 emits 3 consecutive ScanRight taps.
            machine.Board.AddNode(0, 0, KindEmpty);
            machine.Board.AddNode(30, 0, KindEmpty);
            machine.Board.AddNode(60, 0, KindEmpty);
            machine.Board.AddNode(90, 0, KindEmpty);
            machine.Board.AddLink(0, 1);
            machine.Board.AddLink(1, 2);
            machine.Board.AddLink(2, 3);
            machine.Board.SetCharacter(0, node: 0, slvAvail: 5);
            machine.EnterChooseMoveTarget();

            var driver = new SphereGridDriver();
            Assert.That(driver.StartMove(chr: 0, targetNode: 3, confirm: true), Is.True);
            machine.Run(driver, maxFrames: 200);
            Assert.That(driver.Active, Is.False);
            Assert.That(machine.Board.Characters[0].Node, Is.EqualTo(3));

            int sameScanPairs = 0;
            int minSpacing = SphereGridDriver.HoldUpdates + SphereGridDriver.SameButtonGapUpdates;
            for (int i = 1; i < machine.TapLog.Count; i++)
            {
                RecordedTap prev = machine.TapLog[i - 1];
                RecordedTap curr = machine.TapLog[i];
                if (prev.Scan == curr.Scan)
                {
                    sameScanPairs++;
                    uint delta = unchecked(curr.Update - prev.Update);
                    Assert.That(delta, Is.GreaterThanOrEqualTo((uint)minSpacing),
                        "Consecutive taps of scan 0x" + curr.Scan.ToString("x") + " violated SameButtonGapUpdates");
                }
            }
            Assert.That(sameScanPairs, Is.GreaterThanOrEqualTo(2), "Expected multiple consecutive same-button taps to verify gap");
        }

        [Test]
        public void DriverAbortsCleanlyOnPlayerActedOrCancel()
        {
            var machine = new FakeSphereGridMachine();
            machine.Board.ResetSynthetic(gridKind: 0, joinedMask: 0x01);
            machine.Board.Update = 10;
            PopulateStandardKinds(machine.Board);
            PopulateOrdinarySpheres(machine.Board, power: 3, mana: 3, speed: 3, ability: 3, fortune: 3);

            machine.Board.AddNode(0, 0, KindEmpty);
            machine.Board.AddNode(40, 0, KindStr4);
            machine.Board.AddNode(80, 0, KindMag3);
            machine.Board.AddLink(0, 1);
            machine.Board.AddLink(1, 2);
            machine.Board.SetCharacter(0, node: 0, slvAvail: 5);

            SweepPlan plan = SphereGridPlanner.PlanSweep(machine.Board, chr: 0, target: 2);
            Assert.That(plan.CanAfford, Is.True);

            // Subcase A: playerActed == true immediately aborts mid-sweep without tapping.
            var driver = new SphereGridDriver();
            Assert.That(driver.StartSweep(plan), Is.True);
            machine.TickOnce(driver); // emits first tap
            Assert.That(driver.Active, Is.True);
            int tapsBefore = machine.TapLog.Count;

            machine.TickOnce(driver, playerActed: true);
            Assert.That(driver.Active, Is.False);
            Assert.That(driver.LastNoticeIsError, Is.False);
            Assert.That(driver.LastNotice, Does.Contain("player"));
            Assert.That(machine.TapLog.Count, Is.EqualTo(tapsBefore));

            // Subcase B: explicit Cancel() clears active sweep cleanly.
            Assert.That(driver.StartSweep(plan), Is.True);
            machine.TickOnce(driver);
            Assert.That(driver.Active, Is.True);
            int tapsBeforeCancel = machine.TapLog.Count;

            driver.Cancel();
            Assert.That(driver.Active, Is.False);
            Assert.That(driver.StatusTitle, Is.Empty);
            Assert.That(driver.StepIndex, Is.EqualTo(0));
            Assert.That(driver.StepCount, Is.EqualTo(0));

            machine.TickOnce(driver);
            Assert.That(machine.TapLog.Count, Is.EqualTo(tapsBeforeCancel));
        }

        [Test]
        public void DriverScrollGateIgnoresHighByteAndWaitsOnLowByteForInteractivePanels()
        {
            var board = new SphereGridBoard();
            board.ResetSynthetic(gridKind: 0, joinedMask: 0x03);
            board.Update = 10;
            board.StateRva = SphereGridBoard.RvaHelp;
            PopulateStandardKinds(board);
            board.AddNode(0, 0, KindEmpty);
            board.SetCharacter(0, node: 0, slvAvail: 2);
            board.SetCharacter(1, node: 0, slvAvail: 2);

            var panel = new SphereGridPanel
            {
                Open = true,
                Shown = true,
                Panel = SphereGridPanel.CommandPanel,
                Handler = SphereGridBoard.HandlerCommand,
                Columns = 1,
                Rows = 2,
                Count = 2,
                EntryCount = 2,
                Cursor = 0,
                Scroll = 0x0001,
            };

            var taps = new List<RecordedTap>();
            var driver = new SphereGridDriver();
            Assert.That(driver.StartPanelRow(SphereGridPanel.CommandPanel, targetRow: 1, confirm: false), Is.True);

            // Low byte non-zero on interactive panel (Handler != 0) must wait.
            driver.Tick(board, panel, blocked: false, playerActed: false, now: 1.0,
                (scan, hold) => taps.Add(new RecordedTap(board.Update, scan, hold)));
            Assert.That(taps.Count, Is.EqualTo(0), "Interactive panel with Scroll 0x0001 must wait");

            // High byte set with low byte 0 (0x9f00) must NOT stall the driver.
            panel.Scroll = 0x9f00;
            board.Update = 11;
            driver.Tick(board, panel, blocked: false, playerActed: false, now: 1.02,
                (scan, hold) => taps.Add(new RecordedTap(board.Update, scan, hold)));
            Assert.That(taps.Count, Is.EqualTo(1));
            Assert.That(taps[0].Scan, Is.EqualTo(SphereGridDriver.ScanDown));

            // Flipping only the high byte of Scroll (0x9f00 -> 0x0000) must NOT register as a fingerprint change.
            panel.Scroll = 0x0000;
            board.Update = 13;
            driver.Tick(board, panel, blocked: false, playerActed: false, now: 1.05,
                (scan, hold) => taps.Add(new RecordedTap(board.Update, scan, hold)));
            board.Update = 14;
            driver.Tick(board, panel, blocked: false, playerActed: false, now: 1.07,
                (scan, hold) => taps.Add(new RecordedTap(board.Update, scan, hold)));
            Assert.That(taps.Count, Is.EqualTo(1), "High-byte scroll change must not trigger early settle");

            // Real cursor change completes the PanelRow goal.
            panel.Cursor = 1;
            board.Update = 15;
            driver.Tick(board, panel, blocked: false, playerActed: false, now: 1.09,
                (scan, hold) => taps.Add(new RecordedTap(board.Update, scan, hold)));
            Assert.That(driver.Active, Is.False);

            // Non-interactive help page (Handler == 0) never blocks on Scroll even if low byte is non-zero.
            panel.Panel = 6;
            panel.Handler = 0;
            panel.Scroll = 0x0001;
            board.CurrentChr = 0;
            board.Update = 20;
            taps.Clear();

            Assert.That(driver.StartSwitchCharacter(1), Is.True);
            driver.Tick(board, panel, blocked: false, playerActed: false, now: 2.0,
                (scan, hold) => taps.Add(new RecordedTap(board.Update, scan, hold)));
            Assert.That(taps.Count, Is.EqualTo(1));
            Assert.That(taps[0].Scan, Is.EqualTo(SphereGridDriver.ScanR1));
        }

        [Test]
        public void DriverEnforcesPerScanCooldownAcrossInterleavedUpLeftUpSequence()
        {
            var machine = new FakeSphereGridMachine();
            machine.Board.ResetSynthetic(gridKind: 0, joinedMask: 0x01);
            // Start near uint wrap-around so wrap-safe signed diff is verified alongside interleaved cooldown.
            machine.Board.Update = 0xfffffffcu;
            PopulateStandardKinds(machine.Board);

            // Geometry whose shortest 4-dir tap route from 0 -> 3 is strictly Up -> Left -> Up (0 -> 1 -> 2 -> 3).
            machine.Board.AddNode(100, 100, KindEmpty); // 0 (start)
            machine.Board.AddNode(100, 50, KindEmpty);  // 1 (Up from 0)
            machine.Board.AddNode(0, 50, KindEmpty);    // 2 (Left from 1)
            machine.Board.AddNode(0, 0, KindStr4);      // 3 (Up from 2, target)
            machine.Board.AddNode(60, 100, KindEmpty);  // 4 (Left blocker from 0)
            machine.Board.AddNode(100, -20, KindEmpty); // 5 (Up blocker from 1)
            machine.Board.AddNode(60, -20, KindEmpty);  // 6 (Left blocker from 5)

            machine.Board.AddLink(0, 1);
            machine.Board.AddLink(1, 2);
            machine.Board.AddLink(2, 3);
            machine.Board.AddLink(0, 4);
            machine.Board.AddLink(1, 5);
            machine.Board.AddLink(5, 6);
            machine.Board.SetCharacter(0, node: 0, slvAvail: 10);
            machine.EnterChooseMoveTarget();

            List<CursorTapStep>? route = SphereGridPlanner.TapGraphRoute(
                machine.Board, 0, 3, i => machine.Board.Nodes[i].Selectable);
            Assert.That(route, Is.Not.Null);
            Assert.That(route!.Count, Is.EqualTo(3));
            Assert.That(route[0].Scan1, Is.EqualTo(SphereGridDriver.ScanUp));
            Assert.That(route[1].Scan1, Is.EqualTo(SphereGridDriver.ScanLeft));
            Assert.That(route[2].Scan1, Is.EqualTo(SphereGridDriver.ScanUp));

            var driver = new SphereGridDriver();
            Assert.That(driver.StartMove(chr: 0, targetNode: 3, confirm: true), Is.True);
            machine.Run(driver, maxFrames: 200);

            Assert.That(driver.Active, Is.False);
            Assert.That(driver.LastNoticeIsError, Is.False, driver.LastNotice);
            Assert.That(machine.Board.Characters[0].Node, Is.EqualTo(3));
            Assert.That(machine.TapLog.Count, Is.GreaterThanOrEqualTo(3));
            Assert.That(machine.TapLog[0].Scan, Is.EqualTo(SphereGridDriver.ScanUp));
            Assert.That(machine.TapLog[1].Scan, Is.EqualTo(SphereGridDriver.ScanLeft));
            Assert.That(machine.TapLog[2].Scan, Is.EqualTo(SphereGridDriver.ScanUp));

            uint minSameScanSpacing = (uint)(SphereGridDriver.HoldUpdates + SphereGridDriver.SameButtonGapUpdates);
            uint upToUpDelta = unchecked(machine.TapLog[2].Update - machine.TapLog[0].Update);
            Assert.That(upToUpDelta, Is.GreaterThanOrEqualTo(minSameScanSpacing),
                "Interleaved Left tap must not erase ScanUp's SameButtonGapUpdates cooldown");
        }

        [Test]
        public void DriverSynchronizesRetirementAndDiagonalChordsWithIsScanBusy()
        {
            // Part A: isScanBusy delays retirement beyond HoldUpdates and anchors SameButtonGapUpdates to actual unbusy update.
            var board = new SphereGridBoard();
            board.ResetSynthetic(gridKind: 0, joinedMask: 0x07);
            board.Update = 10;
            board.CurrentChr = 0;
            PopulateStandardKinds(board);
            board.AddNode(0, 0, KindEmpty);
            board.SetCharacter(0, node: 0, slvAvail: 1);
            board.SetCharacter(1, node: 0, slvAvail: 1);
            board.SetCharacter(2, node: 0, slvAvail: 1);

            var busyUntil = new uint[256];
            Func<int, bool> isScanBusy = s => (uint)s < 256u && busyUntil[s] > board.Update;
            var taps = new List<RecordedTap>();

            var driver = new SphereGridDriver();
            Assert.That(driver.StartSwitchCharacter(2), Is.True);

            double now = 1.0;
            driver.Tick(board, panel: null, blocked: false, playerActed: false, now,
                (scan, hold) =>
                {
                    taps.Add(new RecordedTap(board.Update, scan, hold));
                    busyUntil[scan] = board.Update + 6u; // stays busy until u=16 (well past HoldUpdates=2)
                }, isScanBusy);
            Assert.That(taps.Count, Is.EqualTo(1));
            Assert.That(taps[0].Update, Is.EqualTo(10u));
            Assert.That(taps[0].Scan, Is.EqualTo(SphereGridDriver.ScanR1));

            // Game reacts immediately on u=11, but GameInput keeps ScanR1 busy until u=16.
            board.CurrentChr = 1;
            for (uint u = 11; u < 16; u++)
            {
                board.Update = u;
                now += 0.02;
                driver.Tick(board, panel: null, blocked: false, playerActed: false, now,
                    (scan, hold) =>
                    {
                        taps.Add(new RecordedTap(board.Update, scan, hold));
                        busyUntil[scan] = board.Update + 6u;
                    }, isScanBusy);
                Assert.That(taps.Count, Is.EqualTo(1), "Must not retire or re-tap while isScanBusy is true");
            }

            // At u=16 ScanR1 clears and retires -> cooldown enforces SameButtonGapUpdates until u=19.
            for (uint u = 16; u < 19; u++)
            {
                board.Update = u;
                now += 0.02;
                driver.Tick(board, panel: null, blocked: false, playerActed: false, now,
                    (scan, hold) =>
                    {
                        taps.Add(new RecordedTap(board.Update, scan, hold));
                        busyUntil[scan] = board.Update + 6u;
                    }, isScanBusy);
                Assert.That(taps.Count, Is.EqualTo(1), "SameButtonGapUpdates must run from actual unbusy retirement");
            }

            board.Update = 19;
            now += 0.02;
            driver.Tick(board, panel: null, blocked: false, playerActed: false, now,
                (scan, hold) =>
                {
                    taps.Add(new RecordedTap(board.Update, scan, hold));
                    busyUntil[scan] = board.Update + 6u;
                }, isScanBusy);
            Assert.That(taps.Count, Is.EqualTo(2));
            Assert.That(taps[1].Update, Is.EqualTo(19u));
            Assert.That(taps[1].Scan, Is.EqualTo(SphereGridDriver.ScanR1));

            // Part B: Diagonal (ScanUp, ScanLeft) chord waits until BOTH scans are clear, fires together, and waits for both to clear.
            var oct = new SphereGridBoard();
            oct.ResetSynthetic(gridKind: 0, joinedMask: 0x01);
            oct.Update = 10;
            PopulateStandardKinds(oct);
            oct.AddNode(100, 50, KindEmpty, flags: 0x01, moveCost: 0);   // 0 (start)
            oct.AddNode(50, 100, KindEmpty, flags: 0x01, moveCost: 4);   // 1
            oct.AddNode(-50, 100, KindEmpty, flags: 0x01, moveCost: 8);  // 2
            oct.AddNode(-100, 50, KindEmpty, flags: 0x01, moveCost: 12); // 3
            oct.AddNode(-100, -50, KindEmpty, flags: 0x01, moveCost: 16);// 4
            oct.AddNode(-50, -100, KindEmpty, flags: 0x01, moveCost: 12);// 5
            oct.AddNode(50, -100, KindEmpty, flags: 0x01, moveCost: 8);  // 6
            oct.AddNode(100, -50, KindEmpty, flags: 0x01, moveCost: 4);  // 7
            oct.AddNode(0, 0, KindStr4, flags: 0x01, moveCost: 4);       // 8 (diagonal center target)
            oct.AddLink(0, 1);
            oct.AddLink(1, 2);
            oct.AddLink(2, 3);
            oct.AddLink(3, 4);
            oct.AddLink(4, 5);
            oct.AddLink(5, 6);
            oct.AddLink(6, 7);
            oct.AddLink(7, 0);
            oct.AddLink(0, 8);
            oct.SetCharacter(0, node: 0, slvAvail: 10);
            oct.StateRva = SphereGridBoard.RvaChooseMove;
            oct.CursorNode = 0;
            oct.CamX = 100f;
            oct.CamY = 50f;
            oct.PendingSlv = 0;

            Array.Clear(busyUntil, 0, busyUntil.Length);
            busyUntil[SphereGridDriver.ScanLeft] = 14u; // ScanUp is free, ScanLeft is busy until u=14
            Func<int, bool> octBusy = s => (uint)s < 256u && busyUntil[s] > oct.Update;
            var chordTaps = new List<RecordedTap>();

            var chordDriver = new SphereGridDriver();
            Assert.That(chordDriver.StartMove(chr: 0, targetNode: 8, confirm: true), Is.True);

            now = 1.0;
            for (uint u = 10; u < 14; u++)
            {
                oct.Update = u;
                now += 0.02;
                chordDriver.Tick(oct, panel: null, blocked: false, playerActed: false, now,
                    (scan, hold) => chordTaps.Add(new RecordedTap(oct.Update, scan, hold)), octBusy);
                Assert.That(chordTaps.Count, Is.EqualTo(0), "Diagonal chord must not emit partial tap while ScanLeft is busy");
            }

            // At u=14 both scans are clear -> diagonal chord emits ScanUp + ScanLeft together on u=14.
            oct.Update = 14;
            now += 0.02;
            chordDriver.Tick(oct, panel: null, blocked: false, playerActed: false, now,
                (scan, hold) =>
                {
                    chordTaps.Add(new RecordedTap(oct.Update, scan, hold));
                    busyUntil[scan] = scan == SphereGridDriver.ScanUp ? 16u : 18u;
                }, octBusy);
            Assert.That(chordTaps.Count, Is.EqualTo(2));
            Assert.That(chordTaps[0].Update, Is.EqualTo(14u));
            Assert.That(chordTaps[0].Scan, Is.EqualTo(SphereGridDriver.ScanUp));
            Assert.That(chordTaps[1].Update, Is.EqualTo(14u));
            Assert.That(chordTaps[1].Scan, Is.EqualTo(SphereGridDriver.ScanLeft));

            // Cursor arrives at target node 8, but ScanLeft stays busy until u=18 (after ScanUp clears at u=16).
            oct.CursorNode = 8;
            oct.CamX = 0f;
            oct.CamY = 0f;
            oct.PendingSlv = 1;
            for (uint u = 15; u < 18; u++)
            {
                oct.Update = u;
                now += 0.02;
                chordDriver.Tick(oct, panel: null, blocked: false, playerActed: false, now,
                    (scan, hold) => chordTaps.Add(new RecordedTap(oct.Update, scan, hold)), octBusy);
                Assert.That(chordTaps.Count, Is.EqualTo(2), "Diagonal tap must not retire while ScanLeft is still busy");
            }

            // At u=18 both scans are unbusy -> chord retires and ScanConfirm fires.
            oct.Update = 18;
            now += 0.02;
            chordDriver.Tick(oct, panel: null, blocked: false, playerActed: false, now,
                (scan, hold) => chordTaps.Add(new RecordedTap(oct.Update, scan, hold)), octBusy);
            Assert.That(chordTaps.Count, Is.EqualTo(3));
            Assert.That(chordTaps[2].Update, Is.EqualTo(18u));
            Assert.That(chordTaps[2].Scan, Is.EqualTo(SphereGridDriver.ScanConfirm));
        }

        [Test]
        public void DriverQuitConfirmWaitsOnNullOrClosedPanelAndPanelCloseClearsStaleFields()
        {
            var panel = new SphereGridPanel
            {
                Open = true,
                Shown = true,
                Panel = SphereGridPanel.ConfirmPanel,
                Handler = SphereGridBoard.HandlerQuit,
                Cursor = 1,
                EntryCount = 2,
            };
            panel.Close();
            Assert.That(panel.Open, Is.False);
            Assert.That(panel.Panel, Is.EqualTo(-1));
            Assert.That(panel.Handler, Is.EqualTo(0u));
            Assert.That(panel.Cursor, Is.EqualTo(0));
            Assert.That(panel.Shown, Is.False);
            Assert.That(panel.EntryCount, Is.EqualTo(0));

            var board = new SphereGridBoard();
            board.ResetSynthetic(gridKind: 0, joinedMask: 0x03);
            board.Update = 10;
            board.CurrentChr = 0;
            board.StateRva = 0;
            board.BusyFlags = SphereGridBoard.BusyQuitConfirmHeader;
            PopulateStandardKinds(board);
            board.AddNode(0, 0, KindEmpty);
            board.SetCharacter(0, node: 0, slvAvail: 1);
            board.SetCharacter(1, node: 0, slvAvail: 1);

            Assert.That(board.ClassifyMode(null), Is.EqualTo(SphereGridMode.QuitConfirm));
            Assert.That(board.ClassifyMode(panel), Is.EqualTo(SphereGridMode.QuitConfirm));

            var taps = new List<RecordedTap>();
            var driver = new SphereGridDriver();
            Assert.That(driver.StartSwitchCharacter(1), Is.True);

            double now = 1.0;
            // Null panel: must wait safely and NEVER tap ScanConfirm.
            for (uint u = 10; u <= 12; u++)
            {
                board.Update = u;
                now += 0.02;
                driver.Tick(board, panel: null, blocked: false, playerActed: false, now,
                    (scan, hold) => taps.Add(new RecordedTap(board.Update, scan, hold)));
            }
            Assert.That(taps.Count, Is.EqualTo(0), "QuitConfirm with null panel must never tap ScanConfirm");
            Assert.That(driver.Active, Is.True);

            // Stale/closed panel: must wait safely and NEVER tap ScanConfirm.
            for (uint u = 13; u <= 15; u++)
            {
                board.Update = u;
                now += 0.02;
                driver.Tick(board, panel, blocked: false, playerActed: false, now,
                    (scan, hold) => taps.Add(new RecordedTap(board.Update, scan, hold)));
            }
            Assert.That(taps.Count, Is.EqualTo(0), "QuitConfirm with closed panel must never tap ScanConfirm");
            Assert.That(driver.Active, Is.True);

            // Open ConfirmPanel with wrong/zero handler: still must wait safely.
            panel.Open = true;
            panel.Shown = true;
            panel.Panel = SphereGridPanel.ConfirmPanel;
            panel.Handler = 0;
            panel.Cursor = 1;
            board.Update = 16;
            now += 0.02;
            driver.Tick(board, panel, blocked: false, playerActed: false, now,
                (scan, hold) => taps.Add(new RecordedTap(board.Update, scan, hold)));
            Assert.That(taps.Count, Is.EqualTo(0), "QuitConfirm with non-HandlerQuit panel must wait");

            // Valid live QuitConfirm panel at row 0 ("Yes"): moves Down to row 1 ("No"), then confirms "No".
            panel.Handler = SphereGridBoard.HandlerQuit;
            panel.Cursor = 0;
            panel.EntryCount = 2;
            board.Update = 18;
            now += 0.02;
            driver.Tick(board, panel, blocked: false, playerActed: false, now,
                (scan, hold) => taps.Add(new RecordedTap(board.Update, scan, hold)));
            Assert.That(taps.Count, Is.EqualTo(1));
            Assert.That(taps[0].Scan, Is.EqualTo(SphereGridDriver.ScanDown));

            panel.Cursor = 1;
            board.Update = 20;
            now += 0.02;
            driver.Tick(board, panel, blocked: false, playerActed: false, now,
                (scan, hold) => taps.Add(new RecordedTap(board.Update, scan, hold)));
            Assert.That(taps.Count, Is.EqualTo(2));
            Assert.That(taps[1].Scan, Is.EqualTo(SphereGridDriver.ScanConfirm));
        }

        [Test]
        public void DriverRechecksCursorBeforeConfirmRetryAndCountsPreviewWaitByBoardUpdates()
        {
            var board = new SphereGridBoard();
            board.ResetSynthetic(gridKind: 0, joinedMask: 0x01);
            PopulateStandardKinds(board);
            board.AddNode(0, 0, KindEmpty, flags: 0x01, moveCost: 0);
            board.AddNode(30, 0, KindStr4, flags: 0x01, moveCost: 4);
            board.AddLink(0, 1);
            board.SetCharacter(0, node: 0, slvAvail: 3);
            board.StateRva = SphereGridBoard.RvaChooseMove;
            board.CursorNode = 1;
            board.CamX = 30f;
            board.CamY = 0f;
            board.PendingSlv = 0; // preview has not caught up to markSlv == 1 yet
            board.Update = 100;

            var taps = new List<RecordedTap>();
            var driver = new SphereGridDriver();
            Assert.That(driver.StartMove(chr: 0, targetNode: 1, confirm: true), Is.True);

            // 40 Unity ticks at the same board.Update must NOT expire PreviewWaitUpdates.
            double now = 1.0;
            for (int f = 0; f < 40; f++)
            {
                now += 0.005;
                driver.Tick(board, panel: null, blocked: false, playerActed: false, now,
                    (scan, hold) => taps.Add(new RecordedTap(board.Update, scan, hold)));
            }
            Assert.That(taps.Count, Is.EqualTo(0), "Preview wait must count board.Update increments, not Unity frames");

            board.Update = 100u + (uint)SphereGridDriver.PreviewWaitUpdates - 1u;
            now += 0.02;
            driver.Tick(board, panel: null, blocked: false, playerActed: false, now,
                (scan, hold) => taps.Add(new RecordedTap(board.Update, scan, hold)));
            Assert.That(taps.Count, Is.EqualTo(0));

            board.Update = 100u + (uint)SphereGridDriver.PreviewWaitUpdates;
            now += 0.02;
            driver.Tick(board, panel: null, blocked: false, playerActed: false, now,
                (scan, hold) => taps.Add(new RecordedTap(board.Update, scan, hold)));
            Assert.That(taps.Count, Is.EqualTo(1));
            Assert.That(taps[0].Scan, Is.EqualTo(SphereGridDriver.ScanConfirm));

            // If cursor drifts off target after confirm tap, driver must re-walk instead of blindly retrying ScanConfirm.
            board.CursorNode = 0;
            board.CamX = 0f;
            board.CamY = 0f;
            board.Update += (uint)SphereGridDriver.HoldUpdates;
            now += 0.02;
            driver.Tick(board, panel: null, blocked: false, playerActed: false, now,
                (scan, hold) => taps.Add(new RecordedTap(board.Update, scan, hold)));
            Assert.That(taps.Count, Is.EqualTo(2));
            Assert.That(taps[1].Scan, Is.EqualTo(SphereGridDriver.ScanRight));

            // Same cursor-recheck guard for UseSphere ItemTarget confirm retries.
            var useBoard = new SphereGridBoard();
            useBoard.ResetSynthetic(gridKind: 0, joinedMask: 0x01);
            PopulateStandardKinds(useBoard);
            PopulateOrdinarySpheres(useBoard, power: 2, mana: 0, speed: 0, ability: 0, fortune: 0);
            useBoard.AddNode(0, 0, KindStr4, flags: 0x01);
            useBoard.AddNode(30, 0, KindStr4, flags: 0x01);
            useBoard.AddLink(0, 1);
            useBoard.SetCharacter(0, node: 0, slvAvail: 1);
            useBoard.StateRva = SphereGridBoard.RvaItemTarget;
            useBoard.SelectedSphereItem = ItemPower;
            useBoard.CursorNode = 1;
            useBoard.CamX = 30f;
            useBoard.CamY = 0f;
            useBoard.Update = 200;

            var useTaps = new List<RecordedTap>();
            var useDriver = new SphereGridDriver();
            Assert.That(useDriver.StartUseSphere(chr: 0, itemId: ItemPower, targetNode: 1), Is.True);

            useDriver.Tick(useBoard, panel: null, blocked: false, playerActed: false, now: 5.0,
                (scan, hold) => useTaps.Add(new RecordedTap(useBoard.Update, scan, hold)));
            Assert.That(useTaps.Count, Is.EqualTo(1));
            Assert.That(useTaps[0].Scan, Is.EqualTo(SphereGridDriver.ScanConfirm));

            useBoard.CursorNode = 0;
            useBoard.CamX = 0f;
            useBoard.CamY = 0f;
            useBoard.Update = 200u + (uint)SphereGridDriver.HoldUpdates;
            useDriver.Tick(useBoard, panel: null, blocked: false, playerActed: false, now: 5.05,
                (scan, hold) => useTaps.Add(new RecordedTap(useBoard.Update, scan, hold)));
            Assert.That(useTaps.Count, Is.EqualTo(2));
            Assert.That(useTaps[1].Scan, Is.EqualTo(SphereGridDriver.ScanRight));
        }

        // =========================================================================
        // 4b. Lane B417: a sweep under load (long frames, a slow game, dropped taps)
        // =========================================================================

        /// <summary>
        /// Lane B417: a straight run of <paramref name="nodeCount"/> nodes 40 units apart, the character on node 0 with
        /// 30 S.Lv and nodes 1..3 lit already, for a sweep to <paramref name="target"/>. Every cursor step is one tap to
        /// the next node and no tap can skip one, so a walk is a plain row of taps: whatever else the cursor does is the
        /// game's doing (a repeat under load, a late or missing answer).
        /// </summary>
        private static SweepPlan BuildLoadBoard(FakeSphereGridMachine machine, int nodeCount = 8, int target = 6)
        {
            SphereGridBoard board = machine.Board;
            board.ResetSynthetic(gridKind: 0, joinedMask: 0x01);
            board.Update = 10;
            PopulateStandardKinds(board);
            PopulateOrdinarySpheres(board, power: 9, mana: 9, speed: 9, ability: 9, fortune: 9);

            ushort[] kinds = { KindStr4, KindDef2, KindMag3, KindAgi2, KindLuck1, KindHp200 };
            board.AddNode(0, 0, KindEmpty); // 0: home
            for (int i = 1; i < nodeCount; i++) board.AddNode((short)(40 * i), 0, kinds[(i - 1) % kinds.Length]);
            for (int i = 0; i + 1 < nodeCount; i++) board.AddLink((ushort)i, (ushort)(i + 1));
            for (int lit = 1; lit <= 3; lit++) board.Nodes[lit].ActMask |= 0x01;
            board.SetCharacter(0, node: 0, slvAvail: 30);
            board.CursorNode = 0;
            board.CamX = 0f;
            board.CamY = 0f;

            machine.SimulateLoad = true;
            SweepPlan plan = SphereGridPlanner.PlanSweep(board, chr: 0, target: target);
            Assert.That(plan.Reachable, Is.True, plan.Refusal);
            Assert.That(plan.CanAfford, Is.True, plan.Refusal);
            Assert.That(plan.AllLights.Count, Is.GreaterThanOrEqualTo(3), "the run must have work to do");
            return plan;
        }

        /// <summary>Move ops of a sweep plan, in order: every Confirm the driver may tap while the game asks for a move target.</summary>
        private static List<int> MoveStops(SweepPlan plan)
        {
            var stops = new List<int>();
            for (int i = 0; i < plan.Stops.Count; i++)
                if (plan.Stops[i].MovePath != null && plan.Stops[i].MovePath.Length > 1) stops.Add(plan.Stops[i].Node);
            return stops;
        }

        private static bool TraceHas(List<string> trace, string part)
        {
            for (int i = 0; i < trace.Count; i++) if (trace[i].Contains(part)) return true;
            return false;
        }

        /// <summary>How many trace lines hold both parts (a landing on an unexpected node names its kind).</summary>
        private static int TraceCount(List<string> trace, string partA, string partB)
        {
            int n = 0;
            for (int i = 0; i < trace.Count; i++) if (trace[i].Contains(partA) && trace[i].Contains(partB)) n++;
            return n;
        }

        private static void AssertFirstMoveIsALongWalk(SweepPlan plan)
        {
            int longest = 0;
            for (int i = 0; i < plan.Stops.Count; i++)
                if (plan.Stops[i].MovePath != null) longest = Math.Max(longest, plan.Stops[i].MovePath!.Length - 1);
            Assert.That(longest, Is.GreaterThanOrEqualTo(3), "the plan must contain a walk of 3+ cursor steps, or this test proves nothing");
        }

        /// <summary>
        /// The sweep ended by itself, without an error, with the character on its last stop, every node of the plan lit,
        /// and exactly one Confirm per move op, each on that op's own target: none for a node the walk only passed
        /// through or shot past.
        /// </summary>
        private static void AssertSweepCameOffCleanly(FakeSphereGridMachine machine, SphereGridDriver driver, SweepPlan plan)
        {
            string why = "notice: " + driver.LastNotice;
            Assert.That(driver.Active, Is.False, why);
            Assert.That(driver.LastNoticeIsError, Is.False, why);

            List<int> stops = MoveStops(plan);
            Assert.That(stops.Count, Is.GreaterThanOrEqualTo(2), "the plan must move more than once");
            Assert.That(machine.Board.Characters[0].Node, Is.EqualTo(stops[stops.Count - 1]), why);
            for (int i = 0; i < plan.AllLights.Count; i++)
                Assert.That(machine.Board.Nodes[plan.AllLights[i].Node].IsActivatedBy(0), Is.True,
                    "node #" + plan.AllLights[i].Node + " must be lit; " + why);

            Assert.That(machine.ConfirmNodes.Count, Is.EqualTo(stops.Count), why);
            for (int i = 0; i < stops.Count; i++)
                Assert.That(machine.ConfirmNodes[i], Is.EqualTo(stops[i]), "confirm " + i + " was tapped on an intermediate node; " + why);
            Assert.That(driver.LastNotice, Does.Contain(plan.AllLights.Count + " activated"), why);
            Assert.That(machine.ModeLog[machine.ModeLog.Count - 1], Is.EqualTo(SphereGridMode.Browse), why);
        }

        /// <summary>The sweep stopped on its own: no Confirm for a node it did not mean to move to, and the game in Browse.</summary>
        private static void AssertSweepStoppedInBrowse(FakeSphereGridMachine machine, SphereGridDriver driver, string noticePart)
        {
            string why = "notice: " + driver.LastNotice;
            Assert.That(driver.Active, Is.False, why);
            Assert.That(driver.LastNoticeIsError, Is.True, why);
            Assert.That(driver.LastNotice, Does.Contain(noticePart), why);
            Assert.That(machine.ConfirmNodes.Count, Is.EqualTo(0), "no confirm for an intermediate node; " + why);
            Assert.That(machine.Board.Characters[0].Node, Is.EqualTo(0), "nothing may move; " + why);
            Assert.That(machine.Board.Characters[0].SlvAvail, Is.EqualTo(30), "no S.Lv may be spent; " + why);
            Assert.That(machine.ModeLog[machine.ModeLog.Count - 1], Is.EqualTo(SphereGridMode.Browse),
                "the screen that asks for a move target shows its card for whatever node the cursor rests on, so the stop must leave the game in Browse; " + why);
        }

        [Test]
        public void DriverSweepSurvivesLongFramesThatMakeTheGameRepeatACursorStep()
        {
            // One Unity frame of 7 game updates (67 ms at x3) keeps the tapped key down for all of them, and FFX's own
            // repeat (a direction held 6 updates) moves the cursor a second time. Before B417 the second such landing in
            // one move op ended the sweep with "Cursor landed on #5 instead of #4" and left the game asking for a move
            // target, its card open on an intermediate node. Even taps land further along the route (the walk skips a
            // node); odd taps shoot past the stop or the target (a new route is planned from where the cursor is).
            for (int parity = 0; parity < 2; parity++)
            {
                var machine = new FakeSphereGridMachine { LongTapParity = parity };
                SweepPlan plan = BuildLoadBoard(machine);
                AssertFirstMoveIsALongWalk(plan);

                var driver = new SphereGridDriver();
                var trace = new List<string>();
                driver.Tracer = trace.Add;
                Assert.That(driver.StartSweep(plan), Is.True);
                machine.Run(driver, maxFrames: 4000);

                AssertSweepCameOffCleanly(machine, driver, plan);
                string why = "parity " + parity + ": " + string.Join(" | ", trace);
                // The game's repeat landed the cursor somewhere else at least twice before the first confirm (the old
                // driver gave up on the second such landing in one op), and the driver went on from where it is.
                int elsewhere = TraceCount(trace, "step #", "still on the route") + TraceCount(trace, "step #", "off the route");
                Assert.That(elsewhere, Is.GreaterThanOrEqualTo(2), why);
                Assert.That(TraceHas(trace, parity == 0 ? "still on the route" : "off the route"), Is.True,
                    "parity " + parity + ": the driver must have gone on from where the cursor really is; " + why);
            }
        }

        [Test]
        public void DriverMoveUnderLongFramesConfirmsOnceOnTheTarget()
        {
            // The plain Move under the same load: every second tap double-steps. One confirm, on the target.
            for (int parity = 0; parity < 2; parity++)
            {
                var machine = new FakeSphereGridMachine { LongTapParity = parity };
                BuildLoadBoard(machine);

                var driver = new SphereGridDriver();
                Assert.That(driver.StartMove(chr: 0, targetNode: 5), Is.True);
                machine.Run(driver, maxFrames: 4000);

                string why = "parity " + parity + ", notice: " + driver.LastNotice;
                Assert.That(driver.Active, Is.False, why);
                Assert.That(driver.LastNoticeIsError, Is.False, why);
                Assert.That(machine.Board.Characters[0].Node, Is.EqualTo(5), why);
                Assert.That(machine.ConfirmNodes, Is.EqualTo(new[] { 5 }), "one confirm, on the target; " + why);
                Assert.That(machine.ModeLog[machine.ModeLog.Count - 1], Is.EqualTo(SphereGridMode.Browse), why);
            }
        }

        [Test]
        public void DriverSweepFinishesWhenTheCursorAnswersLateAndOnceLandsShort()
        {
            // A slow machine: 0.6 s a frame, and every cursor step lands 12 game updates after its press (longer than
            // the fixed 6 updates the driver used to wait before tapping again), the fifth tap never at all. Before
            // B417 each late answer landed under a later tap, and the sweep's one budget for the whole run (120 s from
            // the start) ended it after the first stop with "Action timed out", the game left in the command menu.
            var machine = new FakeSphereGridMachine
            {
                SecondsPerFrame = 0.6,
                CursorDelayUpdates = 12,
                CursorDelayTaps = 9,
                DroppedTaps = new HashSet<int> { 4 },
            };
            SweepPlan plan = BuildLoadBoard(machine, nodeCount: 14, target: 9);
            AssertFirstMoveIsALongWalk(plan);

            var driver = new SphereGridDriver();
            var trace = new List<string>();
            driver.Tracer = trace.Add;
            Assert.That(driver.StartSweep(plan), Is.True);
            double startedAt = machine.Now;
            machine.Run(driver, maxFrames: 4000);

            Assert.That(machine.Now - startedAt, Is.GreaterThan(SphereGridDriver.SweepTimeoutSeconds),
                "the run must outlast the old total budget for this test to prove anything");
            Assert.That(TraceHas(trace, "did not move the cursor"), Is.True,
                "the dropped tap must have been tried again; " + string.Join(" | ", trace));
            AssertSweepCameOffCleanly(machine, driver, plan);
        }

        [Test]
        public void DriverSweepTimeoutCountsFromTheLastProgressNotFromTheStart()
        {
            // 2 s a frame: the sweep runs for several times the old 120 s total while the game keeps answering every
            // tap. The old total budget ended it part-way with "Action timed out".
            var machine = new FakeSphereGridMachine { SecondsPerFrame = 2.0 };
            SweepPlan plan = BuildLoadBoard(machine);

            var driver = new SphereGridDriver();
            Assert.That(driver.StartSweep(plan), Is.True);
            double startedAt = machine.Now;
            machine.Run(driver, maxFrames: 4000);

            Assert.That(machine.Now - startedAt, Is.GreaterThan(SphereGridDriver.SweepTimeoutSeconds),
                "the run must take longer than the old total budget for this test to prove anything");
            AssertSweepCameOffCleanly(machine, driver, plan);
        }

        [Test]
        public void DriverSweepStopsInBrowseWithOneNoticeWhenTheCursorNeverAnswers()
        {
            // The game ignores every cursor step. After the bounded retries the sweep must stop: out of the screen that
            // asks for a move target (its card reads as a fresh pick of whatever node the cursor rests on), back to
            // Browse, with one error notice. No Confirm may be tapped for the node the cursor happens to be on.
            var machine = new FakeSphereGridMachine { DropAllDirectionTaps = true };
            SweepPlan plan = BuildLoadBoard(machine);

            var driver = new SphereGridDriver();
            var trace = new List<string>();
            driver.Tracer = trace.Add;
            Assert.That(driver.StartSweep(plan), Is.True);
            machine.Run(driver, maxFrames: 2000);

            AssertSweepStoppedInBrowse(machine, driver, "Sweep failed");
            Assert.That(driver.LastNotice, Does.Contain("Game did not respond to input"));
            Assert.That(TraceHas(trace, "try 4 of 4"), Is.True, "the step must be tried a bounded number of times");
            Assert.That(machine.ModeLog, Has.Member(SphereGridMode.ChooseMoveTarget));

            // The fake's Cancel leaves ChooseMoveTarget for Browse at once; the game goes through its command menu.
            int pickIndex = machine.ModeLog.LastIndexOf(SphereGridMode.ChooseMoveTarget);
            var back = machine.ModeLog.GetRange(pickIndex, machine.ModeLog.Count - pickIndex);
            Assert.That(back.Count, Is.InRange(2, 3), "the stop must back out of the pick: " + string.Join(", ", back));
            for (int i = 1; i < back.Count - 1; i++)
                Assert.That(back[i], Is.EqualTo(SphereGridMode.CommandPanel), "the stop must back out through the command panel");
        }

        [Test]
        public void DriverSweepComesOffWhenEveryFrameRepeatsTheCursorStep()
        {
            // A machine so loaded that every tap double-steps: on the 8-node line the cursor lands on every other node,
            // and the stop (node 6) is one of them. The walk plans two nodes a tap after the first repeat and the sweep
            // comes off with its one Confirm on the stop. (The driver that planned one node a tap for every step spent
            // its whole budget going past the stop and back, and stopped with "Sweep failed: ... would not follow a
            // route".)
            var machine = new FakeSphereGridMachine { AllTapsLong = true, LongFrameUpdates = 8 };
            SweepPlan plan = BuildLoadBoard(machine);

            var driver = new SphereGridDriver();
            var trace = new List<string>();
            driver.Tracer = trace.Add;
            Assert.That(driver.StartSweep(plan), Is.True);
            machine.Run(driver, maxFrames: 4000);

            AssertSweepCameOffCleanly(machine, driver, plan);
            string why = string.Join(" | ", trace);
            Assert.That(TraceHas(trace, "planned for a repeated key"), Is.True,
                "the walk must have planned a tap two nodes long; " + why);
        }

        [Test]
        public void DriverMoveStopsWithOneNoticeWhenTheRepeatedKeysOnlyBounceTheCursor()
        {
            // Three nodes in a line and a target the repeated keys can only pass (node 1, next to home, with node 2
            // beyond it): every tap brings the cursor back on the node the last one left, and no two-node route
            // exists. Four bounces in a row end the move, out of the screen that asks for a move target (Browse),
            // with one notice that names the cause. No Confirm for a node the move did not mean.
            var machine = new FakeSphereGridMachine { AllTapsLong = true, LongFrameUpdates = 8 };
            BuildGridBoard(machine, cols: 3, rows: 1);
            var driver = new SphereGridDriver();
            var trace = new List<string>();
            driver.Tracer = trace.Add;
            Assert.That(driver.StartMove(chr: 0, targetNode: 1), Is.True);
            machine.Run(driver, maxFrames: 4000);
            string why = string.Join(" | ", trace);
            Assert.That(driver.Active, Is.False, why);
            Assert.That(driver.LastNoticeIsError, Is.True, why);
            Assert.That(driver.LastNotice, Does.Contain("repeats every cursor key"), why);
            Assert.That(machine.ConfirmNodes.Count, Is.EqualTo(0), why);
            Assert.That(machine.Board.Characters[0].Node, Is.EqualTo(0), why);
            Assert.That(machine.ModeLog[machine.ModeLog.Count - 1], Is.EqualTo(SphereGridMode.Browse), why);
            Assert.That(TraceCount(trace, "step #", "off the route"), Is.GreaterThanOrEqualTo(4),
                "the cursor must have been seen coming back off the route each time; " + why);
        }

        [Test]
        public void DriverMoveKeepsPlanningTwoNodesATapPastTheEndOfTheLine()
        {
            // Node 5 on the line can only be reached by a walk that goes on to the end (7) and comes back two nodes.
            // The step onto the end node moves one node because nothing lies beyond it; that is not the game going
            // back to one node a key, so the next tap is still planned two nodes long and the move ends on the target.
            var machine = new FakeSphereGridMachine { AllTapsLong = true, LongFrameUpdates = 8 };
            BuildLoadBoard(machine);
            var driver = new SphereGridDriver();
            var trace = new List<string>();
            driver.Tracer = trace.Add;
            Assert.That(driver.StartMove(chr: 0, targetNode: 5), Is.True);
            machine.Run(driver, maxFrames: 4000);
            string why = string.Join(" | ", trace);
            Assert.That(driver.Active, Is.False, why);
            Assert.That(driver.LastNoticeIsError, Is.False, why);
            Assert.That(machine.Board.Characters[0].Node, Is.EqualTo(5), why);
            Assert.That(machine.ConfirmNodes, Is.EqualTo(new[] { 5 }), "one confirm, on the target; " + why);
            Assert.That(machine.ModeLog[machine.ModeLog.Count - 1], Is.EqualTo(SphereGridMode.Browse), why);
            Assert.That(TraceHas(trace, "step #6 -> #7 ("), Is.True, "the end of the line is one node; " + why);
            Assert.That(TraceHas(trace, "step #7 -> #5 ("), Is.True,
                "the tap after it must still be planned two nodes long; " + why);
            Assert.That(TraceHas(trace, "via #6 (planned for a repeated key)"), Is.True, why);
        }

        [Test]
        public void RepeatedKeyRouteLandsTwoNodesATapAndEndsOnTheTarget()
        {
            // The route for a game that repeats every key: each step is the game's own rule applied twice (the same
            // direction looked up again from the node just reached), and the last step still ends on the target.
            var machine = new FakeSphereGridMachine();
            SphereGridBoard board = BuildGridBoard(machine, cols: 5, rows: 3);
            List<CursorTapStep> plain = SphereGridPlanner.TapGraphRoute(board, 0, 14, null)!;
            List<CursorTapStep> repeated = SphereGridPlanner.TapGraphRoute(board, 0, 14, null, repeated: true)!;
            int at = 0, two = 0;
            for (int i = 0; i < repeated.Count; i++)
            {
                CursorTapStep step = repeated[i];
                string why = "step " + i;
                Assert.That(step.From, Is.EqualTo(at), why);
                Assert.That(SphereGridPlanner.KeyLanding(board, at, step.Scan1, step.Scan2, repeated: true),
                    Is.EqualTo(step.To), why + " must land where the game's repeat puts the cursor");
                if (step.Mid >= 0)
                {
                    two++;
                    Assert.That(SphereGridPlanner.KeyLanding(board, at, step.Scan1, step.Scan2, repeated: false),
                        Is.EqualTo(step.Mid), why);
                }
                at = step.To;
            }
            Assert.That(at, Is.EqualTo(14));
            Assert.That(two, Is.GreaterThanOrEqualTo(1), "the repeated route must have a two-node step");
            Assert.That(repeated.Count, Is.LessThan(plain.Count), "two nodes a tap is fewer taps");
        }

        [Test]
        public void DriverMovePlansTwoNodesATapWhenEveryFrameRepeatsTheKey()
        {
            // 5 by 3 nodes and a machine so loaded that every tap moves the cursor two nodes. The first repeat is seen
            // for what it is, and from there the walk plans two nodes a tap: the move ends on the target with one
            // Confirm on it.
            var machine = new FakeSphereGridMachine { AllTapsLong = true, LongFrameUpdates = 8 };
            BuildGridBoard(machine, cols: 5, rows: 3);
            var driver = new SphereGridDriver();
            var trace = new List<string>();
            driver.Tracer = trace.Add;
            Assert.That(driver.StartMove(chr: 0, targetNode: 14), Is.True);
            machine.Run(driver, maxFrames: 4000);
            string why = string.Join(" | ", trace);
            Assert.That(driver.Active, Is.False, why);
            Assert.That(driver.LastNoticeIsError, Is.False, why);
            Assert.That(machine.Board.Characters[0].Node, Is.EqualTo(14), why);
            Assert.That(machine.ConfirmNodes, Is.EqualTo(new[] { 14 }), "one confirm, on the target; " + why);
            Assert.That(machine.ModeLog[machine.ModeLog.Count - 1], Is.EqualTo(SphereGridMode.Browse), why);
            Assert.That(TraceHas(trace, "planned for a repeated key"), Is.True,
                "at least one tap must have been planned for the repeat and landed as planned; " + why);
        }

        /// <summary>A grid of nodes 40 apart, linked to its right and lower neighbours, the character on node 0.</summary>
        private static SphereGridBoard BuildGridBoard(FakeSphereGridMachine machine, int cols, int rows)
        {
            SphereGridBoard board = machine.Board;
            board.ResetSynthetic(gridKind: 0, joinedMask: 0x01);
            board.Update = 10;
            PopulateStandardKinds(board);
            PopulateOrdinarySpheres(board, power: 9, mana: 9, speed: 9, ability: 9, fortune: 9);
            ushort[] kinds = { KindStr4, KindDef2, KindMag3, KindAgi2, KindLuck1, KindHp200 };
            int at = 0;
            for (int row = 0; row < rows; row++)
                for (int col = 0; col < cols; col++, at++)
                    board.AddNode((short)(40 * col), (short)(40 * row), kinds[at % kinds.Length]);
            for (int row = 0; row < rows; row++)
                for (int col = 0; col < cols; col++)
                {
                    if (col + 1 < cols) board.AddLink((ushort)(row * cols + col), (ushort)(row * cols + col + 1));
                    if (row + 1 < rows) board.AddLink((ushort)(row * cols + col), (ushort)((row + 1) * cols + col));
                }
            board.SetCharacter(0, node: 0, slvAvail: 90);
            board.CursorNode = 0;
            board.CamX = 0f;
            board.CamY = 0f;
            machine.SimulateLoad = true;
            return board;
        }

        [Test]
        public void SelfTestConfirmCardsCountOnePerMoveTargetAndFlagAnyOther()
        {
            // Lane B417 (review): the live check counts the confirm-move cards the game opens while a Move & Sweep runs.
            // One per move op, on that op's target, is right; a card on another node, or a second on one target, is a
            // confirm asked partway and must fail the check.
            var machine = new FakeSphereGridMachine();
            SweepPlan plan = BuildLoadBoard(machine);
            List<int> stops = MoveStops(plan);
            Assert.That(stops.Count, Is.GreaterThanOrEqualTo(2), "the plan must move more than once");

            var cards = default(FFXU.Runtime.SphereGridConfirmCards);
            cards.Begin(null);
            Assert.That(cards.Moves, Is.EqualTo(0), "no plan, no move ops");

            cards.Begin(plan);
            Assert.That(cards.Moves, Is.EqualTo(stops.Count));
            Assert.That(cards.Cards, Is.EqualTo(0));
            Assert.That(cards.Stray, Is.EqualTo(0));
            Assert.That(cards.FirstStray, Is.EqualTo(-1));

            Assert.That(cards.Observe(shown: false, cursorNode: 3, out _, out _), Is.False, "nothing is open");
            Assert.That(cards.Observe(shown: true, cursorNode: stops[0], out int index, out bool stray), Is.True, "a card opened");
            Assert.That(index, Is.EqualTo(1));
            Assert.That(stray, Is.False, "the first move's own target");
            Assert.That(cards.Observe(shown: true, cursorNode: stops[0], out _, out _), Is.False, "the same card still up is no new card");
            cards.Observe(shown: false, cursorNode: stops[0], out _, out _);
            cards.Observe(shown: true, cursorNode: stops[1], out index, out stray);
            Assert.That(index, Is.EqualTo(2), "the second move's own target");
            Assert.That(stray, Is.False);
            Assert.That(cards.Cards, Is.EqualTo(2));
            Assert.That(cards.Stray, Is.EqualTo(0), "one card per move op, each on its target");

            // The fault the lane fixed: a card on a node the walk only passed.
            cards.Observe(shown: false, cursorNode: 2, out _, out _);
            Assert.That(cards.Observe(shown: true, cursorNode: 2, out index, out stray), Is.True);
            Assert.That(stray, Is.True, "a card partway through a route");
            Assert.That(cards.FirstStray, Is.EqualTo(2));
            // And asked twice for a move it already confirmed.
            cards.Observe(shown: false, cursorNode: stops[1], out _, out _);
            cards.Observe(shown: true, cursorNode: stops[1], out _, out stray);
            Assert.That(stray, Is.True, "a second card for the same move");
            Assert.That(cards.Cards, Is.EqualTo(4));
            Assert.That(cards.Stray, Is.EqualTo(2));
        }

        [Test]
        public void SelfTestMidSweepStillIsTakenOnAWalkOrNamedForItsScreen()
        {
            // Lane B417 (review): the still titled "sweep running" is taken only while the game is on a cursor walk.
            // A still that falls on the game's yes/no card is named for that screen instead, after a wait.
            const FFXU.Runtime.UI.SphereGrid.SphereGridMode Pick = FFXU.Runtime.UI.SphereGrid.SphereGridMode.ChooseMoveTarget;
            const FFXU.Runtime.UI.SphereGrid.SphereGridMode Use = FFXU.Runtime.UI.SphereGrid.SphereGridMode.ItemTarget;
            const FFXU.Runtime.UI.SphereGrid.SphereGridMode Card = FFXU.Runtime.UI.SphereGrid.SphereGridMode.ConfirmMove;

            Assert.That(FFXU.Runtime.SphereGridSelfTest.MidSweepStillName(Pick, panelShown: false, sinceDue: 0.0), Is.EqualTo("04-sweep-running"));
            Assert.That(FFXU.Runtime.SphereGridSelfTest.MidSweepStillName(Use, panelShown: false, sinceDue: 0.0), Is.EqualTo("04-sweep-running"));
            Assert.That(FFXU.Runtime.SphereGridSelfTest.MidSweepStillName(Pick, panelShown: true, sinceDue: 0.0), Is.Null,
                "a panel up on the move screen is not the walk");
            Assert.That(FFXU.Runtime.SphereGridSelfTest.MidSweepStillName(Card, panelShown: true, sinceDue: 1.0), Is.Null,
                "the game's yes/no card: the still waits for the walk");
            Assert.That(FFXU.Runtime.SphereGridSelfTest.MidSweepStillName(Card, panelShown: true, sinceDue: 0.0), Is.Null);
            double wait = FFXU.Runtime.SphereGridSelfTest.WalkShotWaitSeconds;
            Assert.That(FFXU.Runtime.SphereGridSelfTest.MidSweepStillName(Card, panelShown: true, sinceDue: wait - 0.001), Is.Null);
            Assert.That(FFXU.Runtime.SphereGridSelfTest.MidSweepStillName(Card, panelShown: true, sinceDue: wait), Is.EqualTo("04-sweep-ConfirmMove"),
                "past the wait the still is named for the screen it shows, never a running sweep");
        }

        [Test]
        public void DriverSweepEndsWithOneNoticeWhenTheGameIgnoresTheBackOut()
        {
            // Lane B417 (review): a goal that gives up while the game asks for a move target backs the grid out with
            // Cancel taps before its one notice, so the screen's card for the node under the cursor is not left open.
            // When the game takes no notice of those taps either, the back-out must still end: bounded, then the goal
            // ends where it is with the one notice. Before this fix the Cancel taps went on for as long as the goal
            // was alive, which was for ever (a stop is never timed out), with the sweep's input hold never let go.
            var machine = new FakeSphereGridMachine { DropAllDirectionTaps = true, SwallowCancel = true };
            BuildLoadBoard(machine);
            // The same plan the load board's sweep uses (the target with work to do).
            SweepPlan plan = SphereGridPlanner.PlanSweep(machine.Board, chr: 0, target: 6);
            Assert.That(plan.Reachable, Is.True, plan.Refusal);

            var driver = new SphereGridDriver();
            var trace = new List<string>();
            driver.Tracer = trace.Add;
            Assert.That(driver.StartSweep(plan), Is.True);
            machine.Run(driver, maxFrames: 600);

            string why = "notice: " + driver.LastNotice + " | " + string.Join(" | ", trace);
            Assert.That(driver.Active, Is.False, "the goal must end when the game ignores the back-out; " + why);
            Assert.That(driver.LastNoticeIsError, Is.True, why);
            Assert.That(driver.LastNotice, Does.Contain("Game did not respond to input"), why);
            Assert.That(driver.LastNotice, Does.Contain("Sweep failed"), why);
            Assert.That(machine.ConfirmNodes, Is.Empty, "no confirm for an intermediate node; " + why);
            Assert.That(machine.Board.Characters[0].Node, Is.EqualTo(0), "nothing may move; " + why);
            Assert.That(machine.Board.Characters[0].SlvAvail, Is.EqualTo(30), "no S.Lv may be spent; " + why);
            Assert.That(machine.SwallowedCancels, Is.GreaterThan(0), "the grid was backed out first; " + why);
            Assert.That(machine.SwallowedCancels, Is.LessThanOrEqualTo(SphereGridDriver.MaxBackOutTaps),
                "the back-out is bounded; " + why);
            Assert.That(TraceHas(trace, "ending where it is"), Is.True, why);
        }

        [Test]
        public void DriverUseSphereStopBacksOutOfItemTargetAndTheItemPanelToBrowse()
        {
            // The same stop for an activation whose cursor walk is never answered: ItemTarget, the item panel and the
            // command panel are all cancelled, then one notice, in Browse. (The fake puts the cursor on node 1 when the
            // target screen opens; node 2 is the target.)
            var machine = new FakeSphereGridMachine { DropAllDirectionTaps = true };
            SphereGridBoard board = machine.Board;
            board.ResetSynthetic(gridKind: 0, joinedMask: 0x01);
            board.Update = 10;
            PopulateStandardKinds(board);
            PopulateOrdinarySpheres(board, power: 4, mana: 0, speed: 0, ability: 0, fortune: 0);
            board.AddNode(0, 0, KindEmpty);
            board.AddNode(30, 0, KindStr4);
            board.AddNode(0, 30, KindHp200);
            board.AddLink(0, 1);
            board.AddLink(0, 2);
            board.SetCharacter(0, node: 0, slvAvail: 4);
            board.CursorNode = 0;
            machine.SimulateLoad = true;

            var driver = new SphereGridDriver();
            Assert.That(driver.StartUseSphere(chr: 0, itemId: ItemPower, targetNode: 2), Is.True);
            machine.Run(driver, maxFrames: 2000);

            string why = "notice: " + driver.LastNotice;
            Assert.That(driver.Active, Is.False, why);
            Assert.That(driver.LastNoticeIsError, Is.True, why);
            Assert.That(board.SphereHeldCount(ItemPower), Is.EqualTo(4), "no sphere may be used; " + why);
            Assert.That(board.Nodes[1].IsActivatedBy(0) || board.Nodes[2].IsActivatedBy(0), Is.False, why);
            int pickIndex = machine.ModeLog.LastIndexOf(SphereGridMode.ItemTarget);
            Assert.That(pickIndex, Is.GreaterThanOrEqualTo(0), why);
            Assert.That(machine.ModeLog.GetRange(pickIndex, machine.ModeLog.Count - pickIndex),
                Is.EqualTo(new[] { SphereGridMode.ItemTarget, SphereGridMode.ItemsPanel, SphereGridMode.CommandPanel, SphereGridMode.Browse }),
                "the stop must back out through the item and command panels; " + why);
        }

        // =========================================================================
        // 5. Character regions (SphereGridRegions)
        // =========================================================================

        [Test]
        public void RegionsStandardGridSeparatesByLockWallsAssignsClusterMajorityAndValidCentroids()
        {
            var board = new SphereGridBoard();
            board.ResetSynthetic(gridKind: 0, joinedMask: 0x07);
            PopulateStandardKinds(board);

            // Add signature ability kinds for Yuna (Cure 0x302b) and Auron (Power Break 0x3010).
            const ushort kindCure = 20;
            const ushort kindPowerBreak = 21;
            board.SetKind(kindCure, bits: 0x0400, amount: 0, command: 0x302b, glyph: 0x0c);
            board.SetKind(kindPowerBreak, bits: 0x0400, amount: 0, command: 0x3010, glyph: 0x0e);

            board.AddCluster(0, 0);     // cluster 0: Tidus
            board.AddCluster(200, 0);   // cluster 1: Yuna
            board.AddCluster(400, 0);   // cluster 2: Auron

            // Tidus starts at canonical StandardStartNodes[0] == 0.
            board.AddNode(0, 0, KindEmpty, cluster: 0);      // 0: Tidus seed (dist 0)
            board.AddNode(20, 10, KindStr4, cluster: 0);     // 1: Tidus
            board.AddNode(20, -10, KindAgi2, cluster: 0);    // 2: Tidus

            // Lv.1 Lock node 3 placed in cluster 1 (owned by Tidus via distance 100 vs Yuna 103),
            // testing BOTH lock-wall separation and cluster majority vote in cluster 1!
            board.AddNode(80, 0, KindLock1, cluster: 1);     // 3: Lv.1 Lock wall

            // Yuna wing: node 4 is only 2 raw hops from Tidus (through lock 3 -> cost 200) vs 3 hops from Cure (cost 3).
            board.AddNode(140, 0, KindMp40, cluster: 1);     // 4: Yuna (protected by lock!)
            board.AddNode(180, 20, KindMag3, cluster: 1);    // 5: Yuna
            board.AddNode(220, -20, KindMDef1, cluster: 1);  // 6: Yuna
            board.AddNode(260, 0, kindCure, cluster: 1);     // 7: Yuna signature seed (Cure)

            // Lv.2 Lock wall separating Yuna from Auron.
            board.AddNode(320, 0, KindLock2, cluster: 2);    // 8: Lv.2 Lock wall

            // Auron wing:
            board.AddNode(380, 0, KindHp200, cluster: 2);    // 9: Auron
            board.AddNode(420, 20, KindStr4, cluster: 2);    // 10: Auron
            board.AddNode(440, -20, kindPowerBreak, cluster: 2); // 11: Auron signature seed (Power Break)

            board.AddLink(0, 1);
            board.AddLink(0, 2);
            board.AddLink(0, 3); // Tidus -> Lock1
            board.AddLink(3, 4); // Lock1 -> Yuna edge
            board.AddLink(4, 5);
            board.AddLink(5, 6);
            board.AddLink(6, 7);
            board.AddLink(7, 8); // Yuna -> Lock2
            board.AddLink(8, 9); // Lock2 -> Auron edge
            board.AddLink(9, 10);
            board.AddLink(10, 11);

            SphereGridRegionMap map = SphereGridRegions.Compute(board);

            // Tidus owns 0..2 (and lock 3), Yuna cleanly owns 4..7 despite lock-adjacent node 4 being closer in raw hops to Tidus.
            Assert.That(map.OwnerOfNode(0), Is.EqualTo(0));
            Assert.That(map.OwnerOfNode(1), Is.EqualTo(0));
            Assert.That(map.OwnerOfNode(2), Is.EqualTo(0));
            Assert.That(map.OwnerOfNode(4), Is.EqualTo(1));
            Assert.That(map.OwnerOfNode(5), Is.EqualTo(1));
            Assert.That(map.OwnerOfNode(6), Is.EqualTo(1));
            Assert.That(map.OwnerOfNode(7), Is.EqualTo(1));
            Assert.That(map.OwnerOfNode(9), Is.EqualTo(2));
            Assert.That(map.OwnerOfNode(10), Is.EqualTo(2));
            Assert.That(map.OwnerOfNode(11), Is.EqualTo(2));

            // Cluster majority vote: cluster 1 has 4 Yuna nodes vs 1 lock node -> Yuna (1).
            Assert.That(map.OwnerOfCluster(0), Is.EqualTo(0));
            Assert.That(map.OwnerOfCluster(1), Is.EqualTo(1));
            Assert.That(map.OwnerOfCluster(2), Is.EqualTo(2));

            // Centroids & summaries are valid and sit inside each territory.
            Assert.That(map.Summaries[0].Valid, Is.True);
            Assert.That(map.Summaries[0].Centroid.x, Is.InRange(0f, 30f));
            Assert.That(map.Summaries[1].Valid, Is.True);
            Assert.That(map.Summaries[1].Centroid.x, Is.InRange(140f, 260f));
            Assert.That(map.Summaries[2].Valid, Is.True);
            Assert.That(map.Summaries[2].Centroid.x, Is.InRange(380f, 440f));
            Assert.That(map.Summaries[3].Valid, Is.False);
            Assert.That(map.OwnerOfNode(-1), Is.EqualTo(-1));
            Assert.That(map.OwnerOfCluster(99), Is.EqualTo(-1));
        }

        [Test]
        public void RegionsExpertGridAssignsKimahriCenterHubAndOuterSignatureWings()
        {
            var board = new SphereGridBoard();
            board.ResetSynthetic(gridKind: 2, joinedMask: 0x7f);
            PopulateStandardKinds(board);

            // Signature abilities for the 6 outer Expert-grid characters.
            const ushort kindHaste = 20;      // 0 Tidus  (0x3036)
            const ushort kindCure = 21;       // 1 Yuna   (0x302b)
            const ushort kindPowerBrk = 22;   // 2 Auron  (0x3010)
            const ushort kindDarkAtk = 23;    // 4 Wakka  (0x3008)
            const ushort kindFire = 24;       // 5 Lulu   (0x3041)
            const ushort kindSteal = 25;      // 6 Rikku  (0x3016)

            board.SetKind(kindHaste, bits: 0x0400, amount: 0, command: 0x3036, glyph: 0x0c);
            board.SetKind(kindCure, bits: 0x0400, amount: 0, command: 0x302b, glyph: 0x0c);
            board.SetKind(kindPowerBrk, bits: 0x0400, amount: 0, command: 0x3010, glyph: 0x0e);
            board.SetKind(kindDarkAtk, bits: 0x0400, amount: 0, command: 0x3008, glyph: 0x0e);
            board.SetKind(kindFire, bits: 0x0400, amount: 0, command: 0x3041, glyph: 0x0d);
            board.SetKind(kindSteal, bits: 0x0400, amount: 0, command: 0x3016, glyph: 0x0f);

            // Nodes 0..13 form the central hub around canonical ExpertCenterHubNode (13) at (0, 0).
            for (int i = 0; i < 13; i++)
            {
                double ang = i * (2.0 * Math.PI / 13.0);
                short hx = (short)Math.Round(Math.Cos(ang) * 20.0);
                short hy = (short)Math.Round(Math.Sin(ang) * 20.0);
                board.AddNode(hx, hy, KindEmpty);
            }
            int hubCenter = board.AddNode(0, 0, KindEmpty);
            Assert.That(hubCenter, Is.EqualTo(SphereGridRegions.ExpertCenterHubNode));
            for (int i = 0; i < 13; i++)
                board.AddLink((ushort)hubCenter, (ushort)i);

            // Attach 6 outer wings to hub spokes 0..5: spoke -> mid -> entry -> sig -> outer.
            int[] wingChrs = new int[] { 0, 1, 2, 4, 5, 6 };
            ushort[] wingKinds = new ushort[] { kindHaste, kindCure, kindPowerBrk, kindDarkAtk, kindFire, kindSteal };
            var wingNodes = new int[6][];

            for (int w = 0; w < 6; w++)
            {
                double ang = w * (Math.PI / 3.0);
                double cx = Math.Cos(ang);
                double cy = Math.Sin(ang);

                int mid = board.AddNode((short)(cx * 70), (short)(cy * 70), KindStr4);
                int entry = board.AddNode((short)(cx * 110), (short)(cy * 110), KindHp200);
                int sig = board.AddNode((short)(cx * 150), (short)(cy * 150), wingKinds[w]);
                int outer = board.AddNode((short)(cx * 190), (short)(cy * 190), KindMag3);

                board.AddLink((ushort)w, (ushort)mid);
                board.AddLink((ushort)mid, (ushort)entry);
                board.AddLink((ushort)entry, (ushort)sig);
                board.AddLink((ushort)sig, (ushort)outer);

                wingNodes[w] = new int[] { mid, entry, sig, outer };
            }

            SphereGridRegionMap? cached = null;
            SphereGridRegionMap map = SphereGridRegions.GetOrCompute(board, ref cached);
            Assert.That(map.GridKind, Is.EqualTo(2));

            // Kimahri (character 3) owns the entire center hub around node 13.
            Assert.That(map.OwnerOfNode(SphereGridRegions.ExpertCenterHubNode), Is.EqualTo(SphereGridRegions.ExpertCenterHubCharacter));
            for (int i = 0; i <= 13; i++)
                Assert.That(map.OwnerOfNode(i), Is.EqualTo(3), "Hub node #" + i + " should belong to Kimahri");

            // Each outer signature-ability wing is owned by its respective character.
            for (int w = 0; w < 6; w++)
            {
                int expectedChr = wingChrs[w];
                for (int k = 0; k < wingNodes[w].Length; k++)
                {
                    int node = wingNodes[w][k];
                    Assert.That(map.OwnerOfNode(node), Is.EqualTo(expectedChr),
                        "Wing node #" + node + " should belong to chr " + expectedChr);
                }
            }

            // All 7 characters have valid summaries; Kimahri's centroid sits near (0, 0).
            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
            {
                Assert.That(map.Summaries[c].Valid, Is.True, "Character " + c + " summary must be valid");
                Assert.That(map.Summaries[c].NodeCount, Is.GreaterThanOrEqualTo(4));
            }
            Assert.That(map.Summaries[3].Centroid.magnitude, Is.LessThan(10f));

            // Cache hit when geometry unchanged; recompute when geometry changes.
            Assert.That(SphereGridRegions.GetOrCompute(board, ref cached), Is.SameAs(map));
            board.AddNode(220, 0, KindEmpty);
            SphereGridRegionMap rebuilt = SphereGridRegions.GetOrCompute(board, ref cached);
            Assert.That(rebuilt, Is.Not.SameAs(map));
        }

        // =========================================================================
        // 6. Node Icon Atlas & View zoom seams
        // =========================================================================

        [Test]
        public void IconAtlasBuilds512TextureWithValidUvsNonZeroAlphaAndDisposesCleanly()
        {
            var atlas = new SphereGridIconAtlas();
            try
            {
                Assert.That(atlas.IsBuilt, Is.False);
                Texture2D tex = atlas.Texture;
                Assert.That(atlas.IsBuilt, Is.True);
                Assert.That(tex, Is.Not.Null);
                Assert.That(tex.width, Is.EqualTo(512));
                Assert.That(tex.height, Is.EqualTo(512));
                Assert.That(tex.format, Is.EqualTo(TextureFormat.RGBA32));

                // Out-of-range cell index falls back to CellWhite.
                Rect whiteUv = atlas.CellUv(SphereGridIconAtlas.CellWhite);
                Assert.That(atlas.CellUv(-1), Is.EqualTo(whiteUv));
                Assert.That(atlas.CellUv(999), Is.EqualTo(whiteUv));

                // Read pixel data directly if readable, or rasterize through the atlas's own pixel builders when
                // Texture2D.Apply(true, true) has released CPU memory (standard in Unity -nographics EditMode).
                Color32[] pixels = ReadOrRasterizeAtlasPixels(tex);

                var requiredCells = new List<int>(27);
                for (int g = 0x00; g <= 0x12; g++) requiredCells.Add(g);
                for (int u = 24; u <= 31; u++) requiredCells.Add(u);

                for (int i = 0; i < requiredCells.Count; i++)
                {
                    int cell = requiredCells[i];
                    Rect uv = atlas.CellUv(cell);
                    Assert.That(uv.width, Is.GreaterThan(0f), "Cell " + cell + " UV width");
                    Assert.That(uv.height, Is.GreaterThan(0f), "Cell " + cell + " UV height");
                    Assert.That(uv.xMin, Is.GreaterThanOrEqualTo(0f), "Cell " + cell + " xMin");
                    Assert.That(uv.yMin, Is.GreaterThanOrEqualTo(0f), "Cell " + cell + " yMin");
                    Assert.That(uv.xMax, Is.LessThanOrEqualTo(1f), "Cell " + cell + " xMax");
                    Assert.That(uv.yMax, Is.LessThanOrEqualTo(1f), "Cell " + cell + " yMax");

                    int x0 = Mathf.FloorToInt(uv.xMin * SphereGridIconAtlas.AtlasSize);
                    int x1 = Mathf.CeilToInt(uv.xMax * SphereGridIconAtlas.AtlasSize);
                    int y0 = Mathf.FloorToInt(uv.yMin * SphereGridIconAtlas.AtlasSize);
                    int y1 = Mathf.CeilToInt(uv.yMax * SphereGridIconAtlas.AtlasSize);

                    int nonZeroAlpha = 0;
                    for (int y = y0; y < y1; y++)
                    {
                        int row = y * SphereGridIconAtlas.AtlasSize;
                        for (int x = x0; x < x1; x++)
                        {
                            if (pixels[row + x].a > 0) nonZeroAlpha++;
                        }
                    }

                    Assert.That(nonZeroAlpha, Is.GreaterThan(0), "Cell " + cell + " must contain non-zero alpha pixels");
                }

                // Lock glyph helpers & palette sanity for all 19 panel.bin glyph IDs.
                Assert.That(SphereGridIconAtlas.LockLevelOfGlyph(0x12), Is.EqualTo(1));
                Assert.That(SphereGridIconAtlas.LockLevelOfGlyph(0x11), Is.EqualTo(2));
                Assert.That(SphereGridIconAtlas.LockLevelOfGlyph(0x00), Is.EqualTo(3));
                Assert.That(SphereGridIconAtlas.LockLevelOfGlyph(0x10), Is.EqualTo(4));
                Assert.That(SphereGridIconAtlas.LockLevelOfGlyph(0x02), Is.EqualTo(0));
                Assert.That(SphereGridIconAtlas.IsLockGlyph(0x12), Is.True);
                Assert.That(SphereGridIconAtlas.IsLockGlyph(0x02), Is.False);
                for (byte g = 0x00; g <= 0x12; g++)
                    Assert.That(SphereGridIconAtlas.GlyphColor(g).a, Is.EqualTo(1f));
            }
            finally
            {
                atlas.Dispose();
            }

            Assert.That(atlas.IsBuilt, Is.False);
            Assert.DoesNotThrow(() => atlas.Dispose(), "Second Dispose must be a clean no-op");
        }

        [Test]
        public void ViewZoomTargetScaleIsCloserThanLegacyAndStrictlyDecreasesAcrossTiers()
        {
            float z0 = SphereGridView.ZoomTargetScale(0);
            float z1 = SphereGridView.ZoomTargetScale(1);
            float z2 = SphereGridView.ZoomTargetScale(2);
            float z3 = SphereGridView.ZoomTargetScale(3);

            Assert.That(z0, Is.GreaterThan(1.5f));
            Assert.That(z0, Is.EqualTo(2.4f).Within(1e-5f));
            Assert.That(z0, Is.GreaterThan(SphereGridPanel.ZoomScale(0)), "Upgraded zoom 0 must be closer than legacy 1.0x");
            Assert.That(z0, Is.GreaterThan(z1));
            Assert.That(z1, Is.GreaterThan(z2));
            Assert.That(z2, Is.GreaterThan(z3));
            Assert.That(z3, Is.GreaterThan(0f));

            // Out-of-range zoom levels fall back to BaseScale.
            Assert.That(SphereGridView.ZoomTargetScale(-1), Is.EqualTo(SphereGridView.BaseScale));
            Assert.That(SphereGridView.ZoomTargetScale(99), Is.EqualTo(SphereGridView.BaseScale));
        }

        // =========================================================================
        // 7. Lane B388: Lock eligibility, Empty-node fill spheres, Grouped sweep
        //    sums, Short-stock flag, Halt-before-skip rule, Mouse command & wheel
        // =========================================================================

        [Test]
        public void EvaluateLockActivationChecksAdjacencyMatchingKeyAndHeldStock()
        {
            var board = new SphereGridBoard();
            board.ResetSynthetic(gridKind: 1, joinedMask: 0x01);
            PopulateStandardKinds(board);
            board.AddNode(0, 0, KindEmpty);   // 0: standing
            board.AddNode(30, 0, KindLock1);  // 1: adjacent Lv.1
            board.AddNode(0, 30, KindLock3);  // 2: adjacent Lv.3
            board.AddNode(60, 0, KindLock2);  // 3: distant Lv.2
            board.AddNode(-30, 0, KindStr4);  // 4: adjacent non-lock
            board.AddLink(0, 1);
            board.AddLink(0, 2);
            board.AddLink(1, 3);
            board.AddLink(0, 4);
            board.SetCharacter(0, node: 0, slvAvail: 5);
            board.AddSphere(ItemLv1Key, sphereId: 13, count: 2, behaviour: 2, activates: 0x8000, range: 1, special: 1);
            board.AddSphere(ItemLv2Key, sphereId: 14, count: 1, behaviour: 2, activates: 0x8000, range: 1, special: 2);
            board.AddSphere(ItemLv3Key, sphereId: 15, count: 0, behaviour: 2, activates: 0x8000, range: 1, special: 3);
            board.RebuildAdjacencyIfNeeded();

            // Adjacent Lv.1 Lock with Lv.1 Key held -> eligible.
            var lv1 = SphereGridPlanner.EvaluateLockActivation(board, 0, 1);
            Assert.That((lv1.IsLock, lv1.CanActivate, lv1.Adjacent, lv1.LockLevel, lv1.KeyItemId, lv1.HeldCount, lv1.Reason),
                Is.EqualTo((true, true, true, 1, (int)ItemLv1Key, 2, "")));

            // Adjacent Lv.3 Lock with 0 Lv.3 Keys held -> refused with "Need Lv.3 Key".
            var lv3 = SphereGridPlanner.EvaluateLockActivation(board, 0, 2);
            Assert.That((lv3.IsLock, lv3.CanActivate, lv3.Adjacent, lv3.LockLevel, lv3.KeyItemId, lv3.HeldCount),
                Is.EqualTo((true, false, true, 3, (int)ItemLv3Key, 0)));
            Assert.That(lv3.Reason, Is.EqualTo("Need Lv.3 Key"));

            // Distant Lv.2 Lock even though Lv.2 Key is held -> refused with "Not adjacent".
            var lv2 = SphereGridPlanner.EvaluateLockActivation(board, 0, 3);
            Assert.That((lv2.IsLock, lv2.CanActivate, lv2.Adjacent, lv2.LockLevel),
                Is.EqualTo((true, false, false, 2)));
            Assert.That(lv2.Reason, Is.EqualTo("Not adjacent"));

            // Non-lock node -> IsLock == false.
            var str = SphereGridPlanner.EvaluateLockActivation(board, 0, 4);
            Assert.That(str.IsLock, Is.False);
            Assert.That(str.CanActivate, Is.False);
        }

        [Test]
        public void CollectEmptyNodeFillSpheresFiltersToHeldStatCreatorsInHudOrder()
        {
            var board = new SphereGridBoard();
            board.ResetSynthetic(gridKind: 1, joinedMask: 0x01);
            PopulateStandardKinds(board);
            board.AddNode(0, 0, KindEmpty);   // 0: current empty
            board.AddNode(30, 0, KindEmpty);  // 1: adjacent empty
            board.AddNode(60, 0, KindEmpty);  // 2: distant empty
            board.AddNode(0, 30, KindStr4);   // 3: adjacent stat node
            board.AddLink(0, 1);
            board.AddLink(1, 2);
            board.AddLink(0, 3);
            board.SetCharacter(0, node: 0, slvAvail: 5);
            PopulateOrdinarySpheres(board, 10, 10, 10, 10, 10);
            board.AddSphere(ItemLv1Key, sphereId: 13, count: 3, behaviour: 2, activates: 0x8000, range: 1, special: 1);
            board.AddSphere(0x2060, sphereId: 26, count: 5, behaviour: 2, activates: 0, range: 1, special: 23); // Clear
            board.AddSphere(0x205e, sphereId: 24, count: 4, behaviour: 1, activates: 0, range: 0x20, special: 24); // Attribute
            board.AddSphere(0x205f, sphereId: 25, count: 3, behaviour: 2, activates: 0, range: 1, special: 5);  // Luck (order 9)
            board.AddSphere(0x2059, sphereId: 19, count: 1, behaviour: 2, activates: 0, range: 1, special: 16); // Strength (order 2)
            board.AddSphere(0x2057, sphereId: 17, count: 4, behaviour: 2, activates: 0, range: 1, special: 6);  // HP (order 0)
            board.AddSphere(0x2058, sphereId: 18, count: 0, behaviour: 2, activates: 0, range: 1, special: 7);  // MP (0 held -> excluded)
            board.RebuildAdjacencyIfNeeded();

            var dst = new SphereStockEntry[12];
            int countAdj = SphereGridPlanner.CollectEmptyNodeFillSpheres(board, 0, 1, dst);
            Assert.That(countAdj, Is.EqualTo(3));
            Assert.That(dst[0].Sphere.ItemId, Is.EqualTo(0x2057)); // HP first
            Assert.That(dst[1].Sphere.ItemId, Is.EqualTo(0x2059)); // Strength second
            Assert.That(dst[2].Sphere.ItemId, Is.EqualTo(0x205f)); // Luck last

            // Current empty node also eligible; distant empty and non-empty nodes return 0.
            Assert.That(SphereGridPlanner.CollectEmptyNodeFillSpheres(board, 0, 0, dst), Is.EqualTo(3));
            Assert.That(SphereGridPlanner.CollectEmptyNodeFillSpheres(board, 0, 2, dst), Is.EqualTo(0));
            Assert.That(SphereGridPlanner.CollectEmptyNodeFillSpheres(board, 0, 3, dst), Is.EqualTo(0));
        }

        [Test]
        public void SummarizeSweepLightsGroupsStatsWithSummedIncrementsAndAbilities()
        {
            var board = new SphereGridBoard();
            board.ResetSynthetic(gridKind: 1, joinedMask: 0x01);
            PopulateStandardKinds(board);
            const ushort KindHp300 = 14;
            const ushort KindDef3 = 15;
            const ushort KindAbility2 = 16;
            board.SetKind(KindHp300, bits: 0x0100, amount: 6, command: 0, glyph: 0x0a);
            board.SetKind(KindDef3, bits: 0x0002, amount: 3, command: 0, glyph: 0x04);
            board.SetKind(KindAbility2, bits: 0x0400, amount: 0, command: 0x3002, glyph: 0x0f);

            // 3x HP+200 + 1x HP+300 = 4x HP (+900)
            // 3x Def+2 + 3x Def+3 = 6x Defense (+15)
            // 1x Ability (Cheer), 1x Ability2 (Sentinel)
            board.AddNode(0, 0, KindHp200);
            board.AddNode(10, 0, KindHp200);
            board.AddNode(20, 0, KindHp200);
            board.AddNode(30, 0, KindHp300);
            board.AddNode(40, 0, KindDef2);
            board.AddNode(50, 0, KindDef2);
            board.AddNode(60, 0, KindDef2);
            board.AddNode(70, 0, KindDef3);
            board.AddNode(80, 0, KindDef3);
            board.AddNode(90, 0, KindDef3);
            board.AddNode(100, 0, KindAbility);
            board.AddNode(110, 0, KindAbility2);

            var lights = new List<SweepLight>();
            for (int i = 0; i < 12; i++)
                lights.Add(new SweepLight(i, ItemPower, i, true, ""));

            string summary = SphereGridPlanner.FormatSweepSummary(board, lights, (k, bk) =>
                k == KindAbility ? "Cheer" : k == KindAbility2 ? "Sentinel" : bk.EffectLabel());
            Assert.That(summary, Is.EqualTo("4× HP (+900), 6× Defense (+15), Cheer, Sentinel"));
        }

        [Test]
        public void PlanSweepStopBeforeSkippedHaltsBeforeFirstSkippedNodeAndKeepsShortStockFlag()
        {
            var board = new SphereGridBoard();
            board.ResetSynthetic(gridKind: 1, joinedMask: 0x01);
            PopulateStandardKinds(board);
            // 0(Empty) -> 1(HP+200, Power) -> 2(Str+4, Power) -> 3(Def+2, Power: SHORT) -> 4(Mag+3, Mana) -> 5(Agi+2, Speed)
            board.AddNode(0, 0, KindEmpty);
            board.AddNode(30, 0, KindHp200);
            board.AddNode(60, 0, KindStr4);
            board.AddNode(90, 0, KindDef2);
            board.AddNode(120, 0, KindMag3);
            board.AddNode(150, 0, KindAgi2);
            for (int i = 0; i < 5; i++) board.AddLink((ushort)i, (ushort)(i + 1));
            board.SetCharacter(0, node: 0, slvAvail: 10);
            PopulateOrdinarySpheres(board, power: 2, mana: 5, speed: 5, ability: 5, fortune: 5);
            board.RebuildAdjacencyIfNeeded();

            // stopBeforeSkipped: false -> skips node 3, activates nodes 1, 2, 4, 5 (4 lights), Power marked IsShort.
            var continuePlan = SphereGridPlanner.PlanSweep(board, 0, 5, standOnTarget: true, leaveDark: true, stopBeforeSkipped: false);
            Assert.That(continuePlan.Reachable, Is.True);
            Assert.That(continuePlan.CanAfford, Is.True);
            Assert.That(continuePlan.HaltedBeforeSkip, Is.False);
            Assert.That(continuePlan.AllLights.Count, Is.EqualTo(4));
            Assert.That(continuePlan.HasShortSpheres, Is.True);
            var powerNeed = continuePlan.SphereNeeds.Find(n => n.ItemId == ItemPower);
            Assert.That(powerNeed, Is.Not.Null);
            Assert.That((powerNeed!.Need, powerNeed.Held, powerNeed.IsShort), Is.EqualTo((3, 2, true)));
            var manaNeed = continuePlan.SphereNeeds.Find(n => n.ItemId == ItemMana);
            Assert.That(manaNeed!.IsShort, Is.False);

            // stopBeforeSkipped: true -> halts at node 2 (before skipped node 3), activates only nodes 1 & 2, never reaches 4 or 5.
            var haltedPlan = SphereGridPlanner.PlanSweep(board, 0, 5, standOnTarget: true, leaveDark: true, stopBeforeSkipped: true);
            Assert.That(haltedPlan.Reachable, Is.True);
            Assert.That(haltedPlan.CanAfford, Is.True);
            Assert.That(haltedPlan.HaltedBeforeSkip, Is.True);
            Assert.That(haltedPlan.HaltNode, Is.EqualTo(2));
            Assert.That(haltedPlan.FirstSkippedNode, Is.EqualTo(3));
            Assert.That(haltedPlan.AllLights.Count, Is.EqualTo(2));
            Assert.That(haltedPlan.AllLights[0].Node, Is.EqualTo(1));
            Assert.That(haltedPlan.AllLights[1].Node, Is.EqualTo(2));
            Assert.That(haltedPlan.Route[haltedPlan.Route.Length - 1], Is.EqualTo(2));
            Assert.That(haltedPlan.TotalSlv, Is.EqualTo(2));
            Assert.That(haltedPlan.HasShortSpheres, Is.True, "Full-route short sphere stays flagged so player sees why sweep halts");

            // Immediate skip at first node (0 Power held) -> halts with 0 lights, CanAfford == false, Power still IsShort.
            board.Spheres[0].Count = 0;
            var immediateHalt = SphereGridPlanner.PlanSweep(board, 0, 5, standOnTarget: true, leaveDark: true, stopBeforeSkipped: true);
            Assert.That(immediateHalt.Reachable, Is.True);
            Assert.That(immediateHalt.CanAfford, Is.False);
            Assert.That(immediateHalt.HaltedBeforeSkip, Is.True);
            Assert.That(immediateHalt.AllLights.Count, Is.EqualTo(0));
            Assert.That(immediateHalt.HasShortSpheres, Is.True);
        }

        [Test]
        public void DriverOpensCommandMenuAndStepsPanelWheelByOne()
        {
            var board = new SphereGridBoard();
            board.ResetSynthetic(gridKind: 1, joinedMask: 0x01);
            board.Open = true;
            board.FadeFrame = 30;
            board.StateRva = SphereGridBoard.RvaHelp;
            board.AddNode(0, 0, KindEmpty);
            board.SetCharacter(0, node: 0, slvAvail: 5);

            var panel = new SphereGridPanel();
            var driver = new SphereGridDriver();
            var taps = new List<int>();
            double now = 1.0;

            Assert.That(driver.StartOpenCommandMenu(), Is.True);
            driver.Tick(board, panel, blocked: false, playerActed: false, now, (scan, _) => taps.Add(scan));
            Assert.That(taps, Is.EqualTo(new[] { SphereGridDriver.ScanConfirm }));

            // Simulate game opening CommandPanel -> driver completes cleanly.
            board.Update += 10;
            panel.Open = true;
            panel.Shown = true;
            panel.Panel = SphereGridPanel.CommandPanel;
            panel.Handler = SphereGridBoard.HandlerCommand;
            panel.Count = 2;
            panel.EntryCount = 2;
            panel.Rows = 2;
            panel.Columns = 1;
            now += 0.2;
            driver.Tick(board, panel, blocked: false, playerActed: false, now, (scan, _) => taps.Add(scan));
            Assert.That(driver.Active, Is.False);

            // Switch to ItemsPanel with 8 entries; wheel down steps cursor 1 -> 2, wheel up steps back to 1.
            panel.Panel = SphereGridPanel.ItemsPanel;
            panel.Handler = SphereGridBoard.HandlerItems;
            panel.Count = 8;
            panel.EntryCount = 8;
            panel.Rows = 5;
            panel.Cursor = 1;
            taps.Clear();

            Assert.That(driver.StepPanelWheel(panel, +1), Is.True);
            Assert.That(driver.PanelTargetRow, Is.EqualTo(2));
            board.Update += 10;
            now += 0.2;
            driver.Tick(board, panel, blocked: false, playerActed: false, now, (scan, _) => taps.Add(scan));
            Assert.That(taps, Is.EqualTo(new[] { SphereGridDriver.ScanDown }));

            panel.Cursor = 2;
            board.Update += 10;
            now += 0.2;
            driver.Tick(board, panel, blocked: false, playerActed: false, now, (scan, _) => taps.Add(scan));
            Assert.That(driver.Active, Is.False);

            taps.Clear();
            Assert.That(driver.StepPanelWheel(panel, -1), Is.True);
            Assert.That(driver.PanelTargetRow, Is.EqualTo(1));
            board.Update += 10;
            now += 0.2;
            driver.Tick(board, panel, blocked: false, playerActed: false, now, (scan, _) => taps.Add(scan));
            Assert.That(taps, Is.EqualTo(new[] { SphereGridDriver.ScanUp }));
        }

        [Test]
        public void UserSettingsStopBeforeSkipDefaultsOnSavesLoadsAndRespectsCliOverride()
        {
            var prefs = new FFXU.Runtime.UserSettings();
            Assert.That(prefs.SphereGridStopBeforeSkip, Is.True,
                "lane B398: Stop before a skipped node is on by default");
            Assert.That(prefs.SphereGridStopBeforeSkipVersion, Is.EqualTo(1));
            prefs.SphereGridStopBeforeSkip = false;
            prefs.Save(FFXU.Runtime.Paths.Data);

            var reloaded = FFXU.Runtime.UserSettings.Load(FFXU.Runtime.Paths.Data);
            Assert.That(reloaded.SphereGridStopBeforeSkip, Is.False,
                "an Off picked at the current version must stay");
            Assert.That(reloaded.SphereGridStopBeforeSkipVersion, Is.EqualTo(1));

            var forcedOff = reloaded.WithOverrides(k => k == "sphere-grid-stop-before-skip" ? "off" : null, _ => false);
            Assert.That(forcedOff.SphereGridStopBeforeSkip, Is.False);
            var forcedOn = new FFXU.Runtime.UserSettings().WithOverrides(
                k => k == "sphere-grid-stop-before-skip" ? "on" : null, _ => false);
            Assert.That(forcedOn.SphereGridStopBeforeSkip, Is.True);
        }

        [Test]
        public void OldSettingsFileStopBeforeSkipDefaultsOnOnceAndOffPicksStay()
        {
            string dir = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(), "ffxu-sgstop-test-" + System.Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                string path = System.IO.Path.Combine(dir, "settings.json");

                // An older settings.json written before SphereGridStopBeforeSkipVersion existed holds the old
                // default Off: JsonUtility writes every field. It gets the new default On once on load (lane B398).
                System.IO.File.WriteAllText(path, "{\"FrameLimit\":60,\"SphereGridStopBeforeSkip\":false}");
                var loaded = FFXU.Runtime.UserSettings.Load(dir);
                Assert.That(loaded.SphereGridStopBeforeSkip, Is.True, "old settings file gets the new default On");
                Assert.That(loaded.SphereGridStopBeforeSkipVersion, Is.EqualTo(1));

                // A file saved after the change (version 1) keeps Off: it was the player's own pick.
                System.IO.File.WriteAllText(path,
                    "{\"FrameLimit\":60,\"SphereGridStopBeforeSkip\":false,\"SphereGridStopBeforeSkipVersion\":1}");
                var pickedOff = FFXU.Runtime.UserSettings.Load(dir);
                Assert.That(pickedOff.SphereGridStopBeforeSkip, Is.False, "Off picked after the change stays");
                Assert.That(pickedOff.SphereGridStopBeforeSkipVersion, Is.EqualTo(1));
            }
            finally
            {
                System.IO.Directory.Delete(dir, true);
            }
        }

        [Test]
        public void OldSettingsFileStopBeforeSkipOnStaysOnSaveWritesTheVersionAndALegacyFileStartsOn()
        {
            // Lane B398 (review): the cases the two tests above leave out. An old file that holds On stays On, one
            // from before the checkbox existed (no field) starts On, Save writes the version (so an Off picked after
            // the move is the player's own from the next launch), and the legacy ui-settings.json move writes On and
            // version 1.
            string dir = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(), "ffxu-sgstop-on-test-" + System.Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                string path = System.IO.Path.Combine(dir, "settings.json");

                // An old file that holds On: the pick and the new default agree.
                System.IO.File.WriteAllText(path, "{\"FrameLimit\":60,\"SphereGridStopBeforeSkip\":true}");
                var wasOn = FFXU.Runtime.UserSettings.Load(dir);
                Assert.That(wasOn.SphereGridStopBeforeSkip, Is.True, "an old file that holds On stays On");
                Assert.That(wasOn.SphereGridStopBeforeSkipVersion, Is.EqualTo(1));

                // A file saved before the checkbox existed (lane B388) has no such field: it starts at the new default.
                System.IO.File.WriteAllText(path, "{\"FrameLimit\":60}");
                var beforeCheckbox = FFXU.Runtime.UserSettings.Load(dir);
                Assert.That(beforeCheckbox.SphereGridStopBeforeSkip, Is.True, "a file from before the checkbox starts On");
                Assert.That(beforeCheckbox.SphereGridStopBeforeSkipVersion, Is.EqualTo(1));

                // Save writes the version: the load does not save the move itself, and an Off picked after it is the
                // player's own from then on (the file says version 1).
                System.IO.File.WriteAllText(path, "{\"FrameLimit\":60,\"SphereGridStopBeforeSkip\":false}");
                var moved = FFXU.Runtime.UserSettings.Load(dir);
                Assert.That(moved.SphereGridStopBeforeSkip, Is.True, "an old file that holds Off gets On once");
                moved.SphereGridStopBeforeSkip = false;
                moved.Save(dir);
                string saved = System.IO.File.ReadAllText(path);
                Assert.That(saved, Does.Contain("\"SphereGridStopBeforeSkip\": false"),
                    "the Off picked after the move is in the file");
                Assert.That(saved, Does.Contain("\"SphereGridStopBeforeSkipVersion\": 1"), "Save writes the version");
                Assert.That(FFXU.Runtime.UserSettings.Load(dir).SphereGridStopBeforeSkip, Is.False,
                    "and the next load leaves it");

                // The legacy ui-settings.json (no settings.json yet): its move writes the new file with On and version 1.
                string legacyDir = System.IO.Path.Combine(dir, "legacy");
                System.IO.Directory.CreateDirectory(legacyDir);
                System.IO.File.WriteAllText(System.IO.Path.Combine(legacyDir, "ui-settings.json"),
                    "{\"Cap\":1,\"Speed\":1,\"Glow\":true,\"SkipIntro\":false}");
                var fromLegacy = FFXU.Runtime.UserSettings.Load(legacyDir);
                Assert.That(fromLegacy.SphereGridStopBeforeSkip, Is.True, "a legacy file starts at the new default On");
                Assert.That(fromLegacy.SphereGridStopBeforeSkipVersion, Is.EqualTo(1));
                string written = System.IO.File.ReadAllText(System.IO.Path.Combine(legacyDir, "settings.json"));
                Assert.That(written, Does.Contain("\"SphereGridStopBeforeSkip\": true")
                        .And.Contain("\"SphereGridStopBeforeSkipVersion\": 1"),
                    "the legacy move writes On and the version");
            }
            finally
            {
                System.IO.Directory.Delete(dir, true);
            }
        }

        private static Color32[] ReadOrRasterizeAtlasPixels(Texture2D tex)
        {
            if (tex.isReadable)
                return tex.GetPixels32();

            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
            Type t = typeof(SphereGridIconAtlas);
            MethodInfo renderGlyph = t.GetMethod("RenderGlyphCell", flags)!;
            MethodInfo renderOrb = t.GetMethod("RenderOrbCell", flags)!;
            MethodInfo renderGlow = t.GetMethod("RenderGlowCell", flags)!;
            MethodInfo renderRing = t.GetMethod("RenderRingCell", flags)!;
            MethodInfo renderEdge = t.GetMethod("RenderEdgeRibbonCell", flags)!;
            MethodInfo renderPip = t.GetMethod("RenderPipCell", flags)!;
            MethodInfo renderWhite = t.GetMethod("RenderWhiteCell", flags)!;

            var pixels = new Color32[SphereGridIconAtlas.AtlasSize * SphereGridIconAtlas.AtlasSize];
            for (int g = 0x00; g <= 0x12; g++)
                renderGlyph.Invoke(null, new object[] { pixels, g });

            renderOrb.Invoke(null, new object[] { pixels, SphereGridIconAtlas.CellOrb });
            renderGlow.Invoke(null, new object[] { pixels, SphereGridIconAtlas.CellGlow });
            renderRing.Invoke(null, new object[] { pixels, SphereGridIconAtlas.CellRingThin, 0.42f, 0.032f });
            renderRing.Invoke(null, new object[] { pixels, SphereGridIconAtlas.CellRingBold, 0.41f, 0.068f });
            renderEdge.Invoke(null, new object[] { pixels, SphereGridIconAtlas.CellEdgeRibbon, false });
            renderEdge.Invoke(null, new object[] { pixels, SphereGridIconAtlas.CellRouteDash, true });
            renderPip.Invoke(null, new object[] { pixels, SphereGridIconAtlas.CellPip });
            renderWhite.Invoke(null, new object[] { pixels, SphereGridIconAtlas.CellWhite });
            return pixels;
        }
    }
}
