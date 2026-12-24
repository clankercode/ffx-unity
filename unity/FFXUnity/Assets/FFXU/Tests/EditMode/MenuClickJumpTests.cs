// FFXU (lane menu-instant-select-lists): a click on a far entry of a game list puts the game's cursor there in one step
// (ClickJump), in every driver that walks one; the keys walk only when that cannot be had, and for the player's own keys.
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.FieldMenu;
using FFXU.Runtime.UI.Shop;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class MenuClickJumpTests
    {
        private const int Confirm = 0x1c, Up = 0xc8, Down = 0xd0, Left = 0xcb, Right = 0xcd;

        /// <summary>The game's end of a jump: it answers two polls after it was asked.</summary>
        private sealed class FakeGame : IMenuSelect
        {
            internal bool Can = true, Refuses, Lies;
            internal readonly List<string> Asked = new List<string>();
            internal Action<int> Move = _ => { };
            private int _polls, _row;

            public MenuJumpState Poll()
            {
                if (!Can) return MenuJumpState.Unavailable;
                if (_polls == 0) return MenuJumpState.Free;
                if (--_polls > 0) return MenuJumpState.Pending;
                if (Refuses) return MenuJumpState.Refused;
                if (!Lies) Move(_row);
                return MenuJumpState.Done;
            }

            public void Select(GameMenuKind kind, int row)
            {
                Assert.That(_polls, Is.EqualTo(0), "one at a time");
                Asked.Add(kind + " " + row);
                (_polls, _row) = (2, row);
            }
        }

        /// <summary>One driver on one of the game's menus, with a click on a far entry.</summary>
        private sealed class Rig
        {
            internal readonly string Name;
            internal readonly GameMenuKind Kind;
            internal readonly int To;
            /// <summary>The click confirms the entry once the cursor is there.</summary>
            internal readonly bool Confirms;
            internal readonly FakeGame Game = new FakeGame();
            internal ClickJump Jump = null!;
            internal Action<int> Click = null!;
            internal Func<bool> Busy = null!;
            internal Func<uint, double, bool, (int Scan, bool Quiet)> Next = null!;
            internal Func<int> Cursor = null!;
            internal Action<int> Set = null!;
            internal int Columns = 1;
            /// <summary>What the game does for a Confirm.</summary>
            internal Action OnConfirm = () => { };
            internal readonly List<int> Taps = new List<int>();
            internal int Sounding;
            /// <summary>Where the cursor was at each Confirm.</summary>
            internal readonly List<int> ConfirmedAt = new List<int>();
            private uint _update = 1000;
            private double _now = 10;

            internal Rig(string name, GameMenuKind kind, int to, bool confirms)
            {
                (Name, Kind, To, Confirms) = (name, kind, to, confirms);
            }

            internal Rig Ready()
            {
                Jump.Game = Game;
                Game.Move = Set;
                return this;
            }

            internal void Step(bool playerActed = false)
            {
                _update++;
                _now += 1.0 / 60.0;
                var (scan, quiet) = Next(_update, _now, playerActed);
                if (scan == 0) return;
                Taps.Add(scan);
                if (scan == Confirm) { ConfirmedAt.Add(Cursor()); OnConfirm(); return; }
                if (!quiet) Sounding++;
                Set(Cursor() + scan switch { Down => Columns, Up => -Columns, Right => 1, Left => -1, _ => throw new AssertionException(Name + ": key " + scan) });
            }

            internal void Run()
            {
                for (int i = 0; i < 400 && Busy(); i++) Step();
                Assert.That(Busy(), Is.False, Name + ": it ends");
            }

            internal int Directions => Taps.Count(t => t != Confirm);
            public override string ToString() => Name;
        }

        // ---- the drivers ------------------------------------------------------------------------------------------------

        private static Rig Equipment()
        {
            var s = new EquipmentState
            {
                Flags = (ushort)(EquipmentState.FlagOpen | EquipmentState.FlagListOpen | EquipmentState.FlagInputReady),
                CtrlState = 19, PlayerCount = 1, ListCursor = 0, ListVisible = 9, ListCount = 9,
            };
            for (int i = 0; i < 9; i++) s.Entries.Add(default);
            var d = new EquipmentDriver();
            return new Rig("equipment", GameMenuKind.Equipment, 6, true)
            {
                Jump = d.Jump, Busy = () => d.Busy, Cursor = () => s.ListCursor, Set = r => s.ListCursor = (short)r,
                Click = r => Assert.That(d.ClickGearRow(r, s, 10), Is.True),
                Next = (u, now, acted) => { s.Update = u; int k = d.NextScan(s, true, false, acted, now, out bool q); return (k, q); },
            }.Ready();
        }

        private static Rig ItemList(string name, GameMenuKind kind, ItemsFocus focus, bool confirms)
        {
            bool tabs = kind == GameMenuKind.MenuTabs, gear = kind == GameMenuKind.GearSort;
            var s = new ItemsState
            {
                Flags = ItemsState.FlagOpen | ItemsState.FlagInputReady | ItemsState.FlagKeyItemsEnabled,
                Focus = focus, CtrlState = 6, BarCount = 4, BarCursor = 0, ListTotal = 11, ListRows = 6, ListVisibleRows = 11, ListCursor = 0,
            };
            for (int i = 0; i < 11; i++) s.Items[i] = new ItemsListEntry { Id = (ushort)(0x2000 + i), Count = 1, Usable = 1 };
            var d = new ItemsDriver();
            return new Rig(name, kind, tabs ? 2 : 7, confirms)
            {
                Jump = d.Jump, Busy = () => d.Busy, Columns = tabs || gear ? 1 : 2,
                Cursor = () => tabs ? s.BarCursor : s.ListCursor,
                Set = r => { if (tabs) s.BarCursor = r; else s.ListCursor = r; },
                Click = r => Assert.That(tabs ? d.ClickBarTab(r, s, 10) : gear ? d.ClickGearRow(r, s, 10) : d.ClickGridCell(r, s, 10), Is.True),
                Next = (u, now, acted) => { s.Update = u; int k = d.NextScan(s, true, false, acted, now, out bool q); return (k, q); },
            }.Ready();
        }

        private static Rig Abilities()
        {
            var s = new AbilitiesState
            {
                Flags = AbilitiesState.FlagOpen | AbilitiesState.FlagListReady, Chr = 1, Members = 1,
                CtrlState = AbilitiesState.CtrlList, CursorRow = 0, VisibleLines = 8, Lines = 5, RowCount = 10,
            };
            for (int i = 0; i < 10; i++)
                s.Rows[i] = new AbilitiesRow { Id = (ushort)(0x3000 + i), Flags = AbilitiesRow.FlagUsable, CommandFlags = AbilitiesRow.CommandParty };
            var d = new AbilitiesDriver();
            return new Rig("abilities", GameMenuKind.Abilities, 7, true)
            {
                Jump = d.Jump, Busy = () => d.Busy, Columns = 2, Cursor = () => s.Cursor,
                Set = r => (s.CursorRow, s.Column) = (r / 2, (byte)(r % 2)),
                Click = r => Assert.That(d.ClickCell(r, s, 10), Is.True),
                Next = (u, now, acted) => { s.Update = u; int k = d.NextScan(s, true, false, acted, now, out bool q); return (k, q); },
            }.Ready();
        }

        private static OverdriveMenuState OverdriveAt(OverdriveFocus focus) => new OverdriveMenuState
        {
            Flags = OverdriveMenuState.FlagOpen | OverdriveMenuState.FlagInputReady, Focus = focus, ChrId = 0, BarCursor = 0,
            ListCursor = 0, ListVisibleRows = 7, ListTotal = 9, LearnedModeCount = 9, ModeCount = 9, TechCount = 9,
        };

        private static Rig Overdrive(string name, GameMenuKind kind, OverdriveFocus focus)
        {
            bool tabs = kind == GameMenuKind.MenuTabs, modes = kind == GameMenuKind.OverdriveModes;
            var s = OverdriveAt(focus);
            var d = new OverdriveDriver();
            return new Rig(name, kind, tabs ? 1 : 7, modes)
            {
                Jump = d.Jump, Busy = () => d.Busy, Columns = tabs ? 1 : 2,
                Cursor = () => tabs ? s.BarCursor : s.ListCursor,
                Set = r => { if (tabs) s.BarCursor = (sbyte)r; else s.ListCursor = (short)r; },
                Click = r => Assert.That(tabs ? d.ClickTab(r, s, 10) : modes ? d.ClickMode(r, 9, s, 10) : d.ClickTech(r, s, 10), Is.True),
                Next = (u, now, acted) => { s.Update = u; int k = d.NextScan(s, true, false, acted, now, out bool q); return (k, q); },
            }.Ready();
        }

        private static Rig Extra(string name, GameMenuKind kind, ExtraWhere where)
        {
            bool tabs = kind == GameMenuKind.MenuTabs;
            var s = new ExtraSituation { Where = where, Ready = true, TabCount = 3, AeonCount = 2, Aeon = 8, ListCount = 9 };
            var d = new ExtraMenusDriver();
            return new Rig(name, kind, tabs ? 2 : 6, true)
            {
                Jump = d.Jump, Busy = () => d.Busy, Cursor = () => tabs ? s.TabCursor : s.ListCursor,
                Set = r => { if (tabs) s.TabCursor = (r + 3) % 3; else s.ListCursor = r; },
                OnConfirm = () => { if (tabs) s.Where = ExtraWhere.Stats; },
                Click = r => Assert.That(tabs ? d.ClickTab(r, s, 10) : d.ClickRow(r, s, 10), Is.True),
                Next = (u, now, acted) => { s.Update = u; int k = d.NextScan(s, true, false, acted, now, out bool q); return (k, q); },
            }.Ready();
        }

        private static ShopState ShopAt(bool gear, ShopPage page)
        {
            var s = new ShopState
            {
                Flags = (ushort)(ShopState.FlagOpen | ShopState.FlagReady | ShopState.FlagInputReady | (gear ? ShopState.FlagWeaponShop : 0)),
                Page = page, CtrlState = 0xc, ActiveTab = (byte)(page == ShopPage.SellList ? 1 : 0), CmdCursor = 0, ListCursor = 0,
                ListColumns = (byte)(!gear && page == ShopPage.SellList ? 2 : 1), ListVisible = 9, ListCount = 9,
            };
            for (int i = 0; i < 9; i++)
            {
                s.Buy.Add(new ShopEntry { Id = (ushort)i, Flags = ShopEntry.FlagCanBuy });
                s.Sell.Add(new ShopEntry { Id = (ushort)i, Flags = ShopEntry.FlagSellable | ShopEntry.FlagIsGear });
            }
            return s;
        }

        private static Rig Shop(string name, GameMenuKind kind, bool gear, ShopPage page)
        {
            bool tabs = kind == GameMenuKind.MenuTabs;
            var s = ShopAt(gear, page);
            var d = new ShopDriver();
            return new Rig(name, kind, tabs ? 1 : 7, tabs)
            {
                Jump = d.Jump, Busy = () => d.Busy, Columns = s.ListColumns, Cursor = () => tabs ? s.CmdCursor : s.ListCursor,
                Set = r => { if (tabs) s.CmdCursor = (short)((r + 3) % 3); else s.ListCursor = (short)r; },
                Click = r => { if (tabs) d.SwitchTab(r, s, 10); else d.ClickRow(r, allowConfirm: true, s, 10, jump: true); },
                Next = (u, now, acted) => { s.Update = u; int k = d.NextScan(s, true, false, acted, now, out bool q); return (k, q); },
            }.Ready();
        }

        /// <summary>The Triangle menu's rows, or a dialog's.</summary>
        private static Rig Rows(string name, GameMenuKind kind, out MenuList made)
        {
            var list = made = new MenuList(new VisualElement(), "rows", false) { GameMenu = kind };
            var text = Enumerable.Range(0, 9).Select(i => "row " + i).ToArray();
            int cursor = 0;
            void Show(int r) => list.Present(text, cursor = r);
            Show(0);
            return new Rig(name, kind, 6, true)
            {
                Jump = list.Jump, Busy = () => list.Pending >= 0, Cursor = () => cursor, Set = Show,
                Click = r => list.Select(r, confirm: true),
                Next = (u, _, acted) => (list.NextPumpScan(u, UnityEngine.Time.realtimeSinceStartupAsDouble, acted, out bool q), q),
            }.Ready();
        }

        private static IEnumerable<Func<Rig>> Rigs()
        {
            yield return Equipment;
            yield return () => ItemList("items", GameMenuKind.Items, ItemsFocus.ItemListUse, true);
            yield return () => ItemList("item sort", GameMenuKind.ItemSort, ItemsFocus.ItemListSort, true);
            yield return () => ItemList("gear sort", GameMenuKind.GearSort, ItemsFocus.GearListSort, true);
            yield return () => ItemList("key items", GameMenuKind.KeyItems, ItemsFocus.KeyItems, false);
            yield return () => ItemList("items' tabs", GameMenuKind.MenuTabs, ItemsFocus.Bar, true);
            yield return Abilities;
            yield return () => Overdrive("overdrives", GameMenuKind.Overdrives, OverdriveFocus.OverdrivesList);
            yield return () => Overdrive("overdrive modes", GameMenuKind.OverdriveModes, OverdriveFocus.ModesList);
            yield return () => Overdrive("overdrive's tabs", GameMenuKind.MenuTabs, OverdriveFocus.Bar);
            yield return () => Extra("aeon growth", GameMenuKind.AeonGrowth, ExtraWhere.Growth);
            yield return () => Extra("aeon stats", GameMenuKind.AeonStats, ExtraWhere.Stats);
            yield return () => Extra("customize gear", GameMenuKind.CustomizeGear, ExtraWhere.Gear);
            yield return () => Extra("customize abilities", GameMenuKind.CustomizeAbilities, ExtraWhere.Abilities);
            yield return () => Extra("aeons' tabs", GameMenuKind.MenuTabs, ExtraWhere.Tabs);
            yield return () => Shop("gear shop buy", GameMenuKind.GearShopBuy, true, ShopPage.BuyList);
            yield return () => Shop("gear shop sell", GameMenuKind.GearShopSell, true, ShopPage.SellList);
            yield return () => Shop("item shop buy", GameMenuKind.ItemShopBuy, false, ShopPage.BuyList);
            yield return () => Shop("item shop sell", GameMenuKind.ItemShopSell, false, ShopPage.SellList);
            yield return () => Shop("shop's tabs", GameMenuKind.MenuTabs, true, ShopPage.Command);
            yield return () => Rows("main menu", GameMenuKind.MainMenu, out _);
            yield return () => Rows("dialog", GameMenuKind.DialogChoice, out _);
        }

        /// <summary>Checks every rig, and fails with all that went wrong rather than with the first.</summary>
        private static void Each(IEnumerable<Func<Rig>> rigs, Action<Rig> check)
        {
            var wrong = new List<string>();
            foreach (var make in rigs)
            {
                var rig = make();
                try { check(rig); }
                catch (AssertionException e) { wrong.Add(rig.Name + ": " + e.Message.Trim()); }
            }
            if (wrong.Count > 0) Assert.Fail(wrong.Count + " wrong:\n" + string.Join("\n", wrong));
        }

        // ---- a click ----------------------------------------------------------------------------------------------------

        [Test]
        public void AClickPutsTheCursorOnItsEntryInOneStep()
        {
            Each(Rigs(), rig =>
            {
                rig.Click(rig.To);
                rig.Run();
                Assert.That(rig.Game.Asked, Is.EqualTo(new[] { rig.Kind + " " + rig.To }), rig.Name + ": asked once");
                Assert.That(rig.Directions, Is.EqualTo(0), rig.Name + ": no key walks, so no cursor sound");
                Assert.That(rig.Cursor(), Is.EqualTo(rig.To), rig.Name);
                Assert.That(rig.ConfirmedAt, Is.EqualTo(rig.Confirms ? new[] { rig.To } : new int[0]), rig.Name + ": the Confirm, on the entry");
            });
        }

        [Test]
        public void TheKeysWalkWhenTheJumpCannotBeHad()
        {
            foreach (string how in new[] { "no native library", "refused", "done, but not seen" })
                Each(Rigs(), rig =>
                {
                    rig.Game.Can = how != "no native library";
                    rig.Game.Refuses = how == "refused";
                    rig.Game.Lies = how == "done, but not seen";
                    rig.Click(rig.To);
                    rig.Run();
                    string at = rig.Name + ", " + how;
                    Assert.That(rig.Game.Asked.Count, Is.EqualTo(rig.Game.Can ? 1 : 0), at + ": never asked twice");
                    Assert.That(rig.Directions, Is.GreaterThan(0), at);
                    Assert.That(rig.Sounding, Is.EqualTo(1), at + ": one move of the player's, one cursor sound");
                    Assert.That(rig.Cursor(), Is.EqualTo(rig.To), at);
                    Assert.That(rig.ConfirmedAt, Is.EqualTo(rig.Confirms ? new[] { rig.To } : new int[0]), at);
                });
        }

        [Test]
        public void NothingIsPressedWhileTheGameAnswers()
        {
            Each(Rigs(), rig =>
            {
                rig.Click(rig.To);
                for (int i = 0; i < 40 && rig.Game.Asked.Count == 0; i++) rig.Step();
                Assert.That(rig.Game.Asked.Count, Is.EqualTo(1), rig.Name);
                Assert.That(rig.Taps, Is.Empty, rig.Name);
                // the player presses a key of their own: the click is over
                rig.Step(playerActed: true);
                Assert.That(rig.Busy(), Is.False, rig.Name + ": the player's key goes first");
                for (int i = 0; i < 40; i++) rig.Step();
                Assert.That(rig.Taps, Is.Empty, rig.Name + ": nothing is sent for it any more");
            });
        }

        [Test]
        public void ASecondClickBeforeTheAnswerIsTheOneThatCounts()
        {
            Each(Rigs(), rig =>
            {
                if (rig.To < 3) return; // tabs
                rig.Click(rig.To);
                for (int i = 0; i < 40 && rig.Game.Asked.Count == 0; i++) rig.Step();
                rig.Click(3);
                rig.Run();
                Assert.That(rig.Cursor(), Is.EqualTo(3), rig.Name);
                Assert.That(rig.ConfirmedAt, Is.EqualTo(rig.Confirms ? new[] { 3 } : new int[0]), rig.Name + ": the first is not confirmed");
                Assert.That(rig.Directions, Is.EqualTo(0), rig.Name);
            });
        }

        [Test]
        public void AClickOnTheEntryUnderTheCursorAsksForNothing()
        {
            foreach (var make in new Func<Rig>[] { Equipment, Abilities, () => Rows("main menu", GameMenuKind.MainMenu, out _) })
            {
                var rig = make();
                rig.Click(0);
                rig.Run();
                Assert.That(rig.Game.Asked, Is.Empty, rig.Name);
                Assert.That(rig.ConfirmedAt, Is.EqualTo(new[] { 0 }), rig.Name);
            }
        }

        // ---- the player's own keys ------------------------------------------------------------------------------------------

        [Test]
        public void TheMovesThePlayerMakesWithTheKeysStayWalksAndKeepTheirSound()
        {
            // lane B476: a press moves the cursor and sounds once, in a list FFXU shows in another order too
            var shop = Shop("shop keys", GameMenuKind.GearShopSell, true, ShopPage.SellList);
            var s = ShopAt(true, ShopPage.SellList);
            var d = new ShopDriver();
            d.Jump.Game = shop.Game;
            d.ClickRow(5, allowConfirm: false, s, 10);
            s.Update = 1000;
            Assert.That(d.NextScan(s, true, false, false, 10), Is.EqualTo(Down), "the shop's reordered list");

            var od = OverdriveAt(OverdriveFocus.ModesList);
            var o = new OverdriveDriver();
            o.Jump.Game = shop.Game;
            Assert.That(o.FocusMode(6, od, 10), Is.True);
            od.Update = 1000;
            Assert.That(o.NextScan(od, true, false, false, 10), Is.EqualTo(Down), "the overdrive modes' own layout");

            var rows = Rows("hover", GameMenuKind.MainMenu, out var list);
            list.Select(5, confirm: false);
            rows.Step();
            Assert.That(rows.Taps, Is.EqualTo(new[] { Down }), "the pointer passing over the rows");
            Assert.That(rows.Game.Asked, Is.Empty);

            var plain = Rows("a list of no known menu", GameMenuKind.None, out _);
            plain.Click(5);
            plain.Step();
            Assert.That(plain.Taps, Is.EqualTo(new[] { Down }));
            Assert.That(plain.Game.Asked, Is.Empty);
            Assert.That(shop.Game.Asked, Is.Empty);
        }

        [Test]
        public void ABatchOfSalesGoesStraightToEachPieceAndSellsNoOther()
        {
            var s = ShopAt(true, ShopPage.SellList);
            var game = new FakeGame { Move = r => s.ListCursor = (short)r };
            var d = new ShopDriver();
            d.Jump.Game = game;
            var marked = new HashSet<ushort> { 2, 5, 8 };
            int Pick(ShopState st) => st.Sell.FindIndex(e => marked.Contains(e.Id));
            Assert.That(d.StartSellBatch(Pick, (st, i) => marked.Contains(st.Sell[i].Id), 3, s, 10), Is.True);
            var sold = new List<int>();
            double now = 10;
            for (int i = 0; i < 600 && d.Busy; i++)
            {
                s.Update++;
                now += 1.0 / 60.0;
                int scan = d.NextScan(s, true, false, false, now);
                if (scan == 0) continue;
                if (s.Page == ShopPage.SellList)
                {
                    Assert.That(scan, Is.EqualTo(Confirm), "no key walks to a piece");
                    s.Page = ShopPage.SellConfirm;
                    s.Flags |= ShopState.FlagDialogOpen | ShopState.FlagDialogYesNo;
                    s.DialogCursor = 1;
                }
                else if (scan == Up) s.DialogCursor = 0;
                else
                {
                    sold.Add(s.Sell[s.ListCursor].Id);
                    s.Sell.RemoveAt(s.ListCursor);
                    s.ListCount = (ushort)s.Sell.Count;
                    s.ListCursor = (short)Math.Min(s.ListCursor, s.Sell.Count - 1);
                    s.Page = ShopPage.SellList;
                    s.Flags = (ushort)(s.Flags & ~(ShopState.FlagDialogOpen | ShopState.FlagDialogYesNo));
                }
            }
            Assert.That(sold, Is.EqualTo(new[] { 2, 5, 8 }));
            Assert.That(game.Asked, Is.EqualTo(new[] { "GearShopSell 2", "GearShopSell 4", "GearShopSell 6" }), "each where it is by then");
        }

        // ---- the views' clicks -------------------------------------------------------------------------------------------

        [Test]
        public void TheViewsClicksAreJumpsAndTheirKeysAreNot()
        {
            var field = new FieldMenuView(new VisualElement(), null);
            try { Assert.That(field.Choices.GameMenu, Is.EqualTo(GameMenuKind.MainMenu)); }
            finally { field.Dispose(); }

            using var aeons = new AeonsPage(new VisualElement(), null);
            var st = new ExtraMenusState
            {
                Flags = ExtraMenusState.FlagOpen, Slot = ExtraMenusState.SlotAeons, Focus = ExtraMenusState.FocusAeonCommands,
                Aeon = 8, AeonCount = 1, CommandCount = 3, Ctrl = 6,
            };
            st.Roster[0] = 8;
            for (byte k = 0; k < 3; k++) st.CommandKinds[k] = k;
            st.Window[0] = new ExtraMenusWindow { Present = true, Rows = 3, Cursor = 0, State = 5 };
            aeons.RenderStaged(st, new Snapshot(), new AeonsPageTests.Text(), classic: false);
            var game = new FakeGame();
            aeons.Driver.Jump.Game = game;
            int Next() => aeons.Driver.NextScan(ExtraSituation.From(st), true, false, false, UnityEngine.Time.realtimeSinceStartupAsDouble);
            aeons.StepTabForTest(-1);
            Assert.That(Next(), Is.EqualTo(Left), "Left on the pad");
            Assert.That(game.Asked, Is.Empty);
            aeons.Driver.Reset();
            aeons.ClickTabForTest(2);
            Assert.That(Next(), Is.EqualTo(0));
            Assert.That(game.Asked, Is.EqualTo(new[] { "MenuTabs 2" }), "a click on the tab");

            var shop = new ShopView(new VisualElement(), null);
            shop.RenderStagedForTest(ShopAt(false, ShopPage.BuyList), new ShopTests.FakeText(), classic: false);
            var sold = new FakeGame();
            shop.Driver.Jump.Game = sold;
            shop.ClickRowForTest(4);
            Assert.That(shop.Driver.NextScan(shop.State, true, false, false, UnityEngine.Time.realtimeSinceStartupAsDouble), Is.EqualTo(0));
            Assert.That(sold.Asked, Is.EqualTo(new[] { "ItemShopBuy 4" }), "a click on a shop's row");
        }

        // ---- the native record ------------------------------------------------------------------------------------------------

        [Test]
        public void TheMenuRecordIsTheNativeOne()
        {
            Assert.That(Marshal.SizeOf<GameMenuState>(), Is.EqualTo(28));
            var m = MemoryMarshal.Cast<int, GameMenuState>(new[] { 22, 1, 4, 0, 4, -1, 1 }.AsSpan())[0];
            Assert.That((m.Kind, m.Row, m.Count, m.Top, m.Visible, m.Picked), Is.EqualTo((GameMenuKind.DialogChoice, 1, 4, 0, 4, -1)));
            Assert.That((m.Selectable, m.Triggerable), Is.EqualTo((true, false)), "selected, not confirmed");
            m.Triggerable = true;
            m.Selectable = false;
            Assert.That((m.Selectable, m.Triggerable), Is.EqualTo((false, true)), "each its own bit");
        }
    }
}
