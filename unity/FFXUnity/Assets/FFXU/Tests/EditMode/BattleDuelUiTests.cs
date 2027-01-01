// FFXU (lane mp-duel-battle-ui): the battle's screens in a duel, three party members against three: aiming with the mouse,
// the two gauge panels, the turn order, the avatars, what the mods are told, and the results nobody has to read. Each
// beside the ordinary battle, which must stay as it was.
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Modding;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    public sealed class BattleDuelUiTests
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly int[] A = { 0, 4, 6 }, B = { 1, 2, 3 };
        private const uint MaskA = 0x51, MaskB = 0x0e;

        private static void Duel(int local, DuelResult result = DuelResult.None, string? nameA = null, string? nameB = null) =>
            BattleSides.StageForTest(new DuelSideSnapshot(MaskA, MaskB, local, nameA, nameB), result);

        /// <summary>A battle between the slots given, all of them well.</summary>
        private static Snapshot Battle(params int[] slots)
        {
            var s = new Snapshot { Update = 100, Save = new Save { Valid = true } };
            s.World.Battle = true;
            foreach (int slot in slots)
                s.Battlers.Add(new Battler { Index = (byte)slot, Exists = true, Hp = 4420, MaxHp = 9999, Mp = 320, MaxMp = 999 });
            return s;
        }

        // ---- the mouse ----

        /// <summary>The game's target window as the native duel fills it: side 0 the chooser's own team, side 1 the other.</summary>
        private sealed class Window
        {
            private readonly int[][] _sides;
            private int _side, _at;
            internal int Confirmed { get; private set; } = -1;
            internal Window(int[] own, int[] other, int side) { _sides = new[] { own, other }; _side = side; }
            internal int Cursor => _sides[_side][_at];

            internal int Tick(AimWalk walk, uint update, int acting)
            {
                int key = walk.Tick(true, Cursor, _sides[_side].Length, _side, 1u << Cursor, true, true, 2, update, 0.1, acting);
                var keys = AimWalk.Keys(2);
                if (key == keys.Swap) { _side ^= 1; _at = 0; }
                else if (key == keys.Forward) _at = Math.Min(_at + 1, _sides[_side].Length - 1);
                else if (key == keys.Back) _at = Math.Max(_at - 1, 0);
                else if (key == CommandList.Confirm) Confirmed = Cursor;
                return key;
            }
        }

        private static int Click(int target, int acting, int[] own, int[] other, int side)
        {
            var walk = new AimWalk();
            var window = new Window(own, other, side);
            walk.Aim(target, true, 0);
            for (uint update = 1; update < 200 && window.Confirmed < 0; update += AimWalk.Settle) window.Tick(walk, update, acting);
            return window.Confirmed;
        }

        [Test]
        public void AClickReachesFriendAndFoeForBothTeams([Values(0, 1, -1)] int local)
        {
            Duel(local);
            foreach (int acting in A.Concat(B))
            {
                bool inA = A.Contains(acting);
                int[] own = inA ? A : B, other = inA ? B : A;
                foreach (int target in A.Concat(B))
                    foreach (int side in new[] { 0, 1 })
                        Assert.That(Click(target, acting, own, other, side), Is.EqualTo(target),
                            $"{acting} clicks {target} with the cursor on side {side}, the player's team {local}");
            }
        }

        [Test]
        public void OutsideADuelAClickGoesByTheSlotAsItDid()
        {
            int[] party = { 0, 1, 2 }, fiends = { 20, 21, 22 };
            foreach (int acting in new[] { -1, 0, 2 })
                foreach (int target in party.Concat(fiends))
                    foreach (int side in new[] { 0, 1 })
                        Assert.That(Click(target, acting, party, fiends, side), Is.EqualTo(target), $"{acting} clicks {target} from side {side}");
            for (int slot = 0; slot < 28; slot++) Assert.That(AimWalk.SideOf(slot), Is.EqualTo(slot >= 0x14 ? 1 : 0), $"slot {slot}");
        }

        [Test]
        public void TheLiveAimCheckKnowsWhenAClickConfirms()
        {
            var foe = new BattleTarget { Open = true, Character = 1, Side = 1 };
            Assert.That(AimAxesCheck.OnCursor(20, 0, new BattleTarget { Character = 20, Side = 1 }), Is.True, "a fiend, as before");
            Assert.That(AimAxesCheck.OnCursor(1, 0, foe), Is.False, "no duel: slot 1 is the party's");
            Duel(BattleSides.TeamA);
            Assert.That(AimAxesCheck.OnCursor(1, 0, foe), Is.True, "team A's foe");
            Assert.That(AimAxesCheck.OnCursor(1, 2, foe), Is.False, "its own team mate picks");
            Assert.That(AimAxesCheck.OnCursor(0, 2, new BattleTarget { Character = 0, Side = 1 }), Is.True, "team B's foe");
            Assert.That(AimAxesCheck.OnCursor(4, 0, foe), Is.False, "the cursor is on another");
        }

        // ---- the gauges ----

        private static readonly string[] Characters = { "Tidus", "Yuna", "Auron", "Kimahri", "Wakka", "Lulu", "Rikku" };
        private static UiText Names()
        {
            return new UiText { DecodeOverrideForTest = (bytes, _) => Characters[bytes[0] - 1] };
        }

        private static Snapshot Named(Snapshot s)
        {
            for (byte c = 0; c < 7; c++) s.Save.Members.Add(new PartyMember { Index = c, Name = new[] { (byte)(c + 1) } });
            return s;
        }

        [Test]
        public void TheOpponentsGetAPanelOfTheirOwn()
        {
            var hud = new BattleHudView(new VisualElement());
            try
            {
                var s = Named(Battle(0, 1, 2, 3, 4, 6));
                foreach (var (local, own, foes) in new[] { (BattleSides.TeamA, A, B), (BattleSides.TeamB, B, A), (BattleSides.NoTeam, A, B) })
                {
                    Duel(local);
                    hud.Render(s, Names());
                    Assert.That(hud.PartyActors, Is.EqualTo(own), $"the player's own, team {local}");
                    Assert.That(hud.RivalActors, Is.EqualTo(foes), $"the opponents, team {local}");
                    Assert.That(Shown(hud.PartyPanel) && Shown(hud.RivalsPanel), Is.True);
                    Assert.That(Titles(hud), Is.EqualTo(local == BattleSides.NoTeam ? ("Team A", "Team B") : ("Your team", "Opponents")));
                }
                Duel(BattleSides.TeamB, nameA: "Sam", nameB: "Mira");
                hud.Render(s, Names());
                Assert.That(Titles(hud), Is.EqualTo(("Mira", "Sam")), "the players' names, each over their own team");

                // one of them falls and is still in the duel; the stage's monster never is
                s.Battlers.Single(b => b.Index == 4).Exists = false;
                s.Battlers.Add(new Battler { Index = 20, Exists = true, Hp = 1, MaxHp = 1 });
                hud.Render(s, Names());
                Assert.That((hud.PartyActors.Count, hud.RivalActors.Count), Is.EqualTo((3, 3)));

                s.Menus.EscMenu = true;
                hud.Render(s, Names());
                Assert.That(Shown(hud.PartyPanel) || Shown(hud.RivalsPanel), Is.False, "both give way to the game's menu");
            }
            finally { hud.Dispose(); }
        }

        [TestCase(new[] { 0 }, new[] { 6 })]
        [TestCase(new[] { 5, 2 }, new[] { 1, 0 })]
        public void SmallerTeamsHaveSmallerPanels(int[] a, int[] b)
        {
            var hud = new BattleHudView(new VisualElement());
            try
            {
                Duel(BattleSides.TeamA);
                hud.Render(Battle(0, 1, 2, 3, 4, 6), new UiText());
                BattleSides.StageForTest(new DuelSideSnapshot(DuelSideSnapshot.Mask(a.Select(x => (byte)x).ToArray()),
                    DuelSideSnapshot.Mask(b.Select(x => (byte)x).ToArray()), BattleSides.TeamA));
                hud.Render(Battle(a.Concat(b).ToArray()), new UiText());
                Assert.That(hud.PartyActors, Is.EqualTo(a));
                Assert.That(hud.RivalActors, Is.EqualTo(b));
                Assert.That(hud.PartyPanel.Query(className: "party-row").ToList().Count(Shown), Is.EqualTo(a.Length));
                Assert.That(hud.RivalsPanel.Query(className: "party-row").ToList().Count(Shown), Is.EqualTo(b.Length), "the three-row duel's left-over rows are hidden");
            }
            finally { hud.Dispose(); }
        }

        [Test]
        public void AnOrdinaryBattleHasThePartysPanelAloneBeforeAndAfterADuel()
        {
            using var host = new BattleMenuListFitTests.LayoutHost();
            var hud = new BattleHudView(host.Root);
            try
            {
                var s = Named(Battle(0, 1, 2, 20, 21));
                var before = Laid(host, hud, s, 1280, 720);
                Assert.That(hud.PartyActors, Is.EqualTo(new[] { 0, 1, 2 }), "fiends have no gauge");
                Assert.That((hud.RivalActors.Count, hud.RivalsPanel, host.Root.Q("battle-rivals")), Is.EqualTo((0, (VisualElement?)null, (VisualElement?)null)),
                    "nothing of a duel is made before the first one");
                Assert.That(host.Root.Q(className: "duel-title"), Is.Null);

                Duel(BattleSides.TeamA);
                var duel = Laid(host, hud, Named(Battle(0, 1, 2, 3, 4, 6)), 1280, 720);
                Assert.That(duel, Is.Not.EqualTo(before), "a duel's own team has a title");

                BattleSides.ResetForTest();
                var after = Laid(host, hud, s, 1280, 720);
                Assert.That(after, Is.EqualTo(before), "every box of the party's panel, to the pixel");
                Assert.That(hud.PartyPanel.ClassListContains(BattleHudView.DuelClass), Is.False);
                Assert.That(hud.PartyPanel.Q(className: "duel-title"), Is.Null);
                Assert.That(Shown(hud.RivalsPanel), Is.False);
                var keep = new List<HudKeepOut>();
                BattleHudView.CollectKeepOuts(host.Root, keep);
                Assert.That(keep.Count, Is.EqualTo(1), "the party's panel alone");
            }
            finally { hud.Dispose(); }
        }

        /// <summary>The party's panel laid out: its own box and every one in it.</summary>
        private static string Laid(BattleMenuListFitTests.LayoutHost host, BattleHudView hud, Snapshot s, int w, int h)
        {
            var text = Names();
            for (int i = 0; i < 2; i++) { hud.Render(s, text); host.LayoutAt(w, h, 1f); }
            return string.Join("\n", new[] { hud.PartyPanel }.Concat(hud.PartyPanel.Query().ToList()).Where(e => e.panel != null && Drawn(e)).Select(e => e.worldBound.ToString("F2")));
        }

        [TestCase(1280, 720, 1f)]
        [TestCase(1920, 1080, 1f)]
        [TestCase(1920, 1080, 0.75f)]
        [TestCase(1280, 720, 1.25f)]
        public void NothingOnADuelsScreenLiesOverAnother(int width, int height, float scale)
        {
            using var host = new BattleMenuListFitTests.LayoutHost();
            var go = new GameObject("duel layout test");
            go.SetActive(false);
            BattleMenuView? menu = null;
            var hud = new BattleHudView(host.Root);
            try
            {
                menu = new BattleMenuView(host.Root, go.AddComponent<Ui>());
                var s = Named(Battle(0, 1, 2, 3, 4, 6));
                // the widest a gauge gets
                foreach (var b in s.Battlers) { b.Hp = b.MaxHp = 99999; b.Mp = b.MaxMp = 9999; }
                var data = Data(s, limit: true);
                Duel(BattleSides.TeamA, nameA: "A player with quite a long name for a title", nameB: "Another player with quite a long name");
                Open(menu);
                for (int pass = 0; pass < 4; pass++)
                {
                    hud.Render(s, Names());
                    // the view of a game that runs, which the HUD's own refresh has none of here
                    for (int i = 0; i < hud.PartyActors.Count; i++) Gauge(hud, "_gauges", i, s, data, hud.PartyActors[i]);
                    for (int i = 0; i < hud.RivalActors.Count; i++) Gauge(hud, "_rivalGauges", i, s, data, hud.RivalActors[i]);
                    hud.Bar.Render(s, Names(), data, true, hud.BarRoom(true));
                    hud.Bar.Tick(1f);
                    host.LayoutAt(width, height, scale);
                    typeof(BattleMenuView).GetMethod("PlaceHelp", Any)!.Invoke(menu, null);
                }
                host.LayoutAt(width, height, scale);

                var safe = host.Root.Q(BattleLayout.Name);
                var boxes = new (string Name, Rect Box)[]
                {
                    ("the player's team", hud.PartyPanel.worldBound), ("the opponents", hud.RivalsPanel.worldBound),
                    ("the turn order", hud.Bar.RootElement.worldBound), ("the command window", menu.Panel.worldBound), ("the help box", menu.HelpBox.worldBound),
                };
                string all = string.Join("; ", boxes.Select(b => $"{b.Name} {b.Box}"));
                TestContext.WriteLine($"{width}x{height} at {scale}: {all}");
                Assert.That(hud.Bar.Rows, Is.GreaterThanOrEqualTo(4), "the turn order shows");
                foreach (var (name, box) in boxes)
                {
                    Assert.That(box.width > 20 && box.height > 20, Is.True, $"{name} is laid out: {all}");
                    Assert.That(box.xMin >= safe.worldBound.xMin && box.yMin >= safe.worldBound.yMin && box.xMax <= safe.worldBound.xMax && box.yMax <= safe.worldBound.yMax,
                        Is.True, $"{name} is on the screen: {all}");
                }
                for (int i = 0; i < boxes.Length; i++)
                    for (int k = i + 1; k < boxes.Length; k++)
                        Assert.That(boxes[i].Box.Overlaps(boxes[k].Box), Is.False, $"{boxes[i].Name} and {boxes[k].Name}: {all}");
                // the status line and the Overdrive screens are in the middle, from 30% of the width on. Only a large Interface
                // scale at 720p sends the panel there, beside the open command window, and under the status line then
                if (scale > 1f) Assert.That(hud.RivalsPanel.worldBound.yMin, Is.GreaterThan(safe.worldBound.yMin + 75f), "under the status line");
                else Assert.That(hud.RivalsPanel.worldBound.xMax, Is.LessThan(safe.worldBound.xMin + 0.3f * safe.worldBound.width), "the opponents leave the middle free");
                foreach (var panel in new[] { hud.PartyPanel, hud.RivalsPanel })
                    foreach (var e in panel.Query<Label>().ToList().Where(Drawn))
                        Assert.That(panel.worldBound.xMax >= e.worldBound.xMax - 0.5f, Is.True, $"'{e.text}' stays in its panel");

                var keep = new List<HudKeepOut>();
                BattleHudView.CollectKeepOuts(host.Root, keep);
                Assert.That(keep.Any(k => k.Bounds.Overlaps(hud.RivalsPanel.worldBound)), Is.True, "the mods' windows keep clear of the opponents too");
            }
            finally
            {
                menu?.Dispose();
                hud.Dispose();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        private static void Gauge(BattleHudView hud, string list, int at, Snapshot s, BattleData data, int actor) =>
            ((List<BattleHudView.Gauge>)typeof(BattleHudView).GetField(list, Any)!.GetValue(hud)!)[at]
                .Show(Names().Member(s, actor), s.Battlers.Single(b => b.Index == actor), false, data.View.Find(actor));

        /// <summary>The command window at its tallest: a page's tabs, the name, eight rows and both "more" lines.</summary>
        private static void Open(BattleMenuView menu)
        {
            foreach (var e in new[] { menu.Panel, menu.HelpBox, menu.TabsElement, menu.Panel.Q("battle-who-row") }) e.style.display = DisplayStyle.Flex;
            foreach (var more in menu.Panel.Query<Label>(className: "battle-more").ToList()) { more.style.display = DisplayStyle.Flex; more.text = "3 more"; }
            menu.Panel.Q<Label>(className: "battle-who").text = "Kimahri";
            menu.Commands.Present(new[] { "Attack", "Skill", "Special", "White Magic", "Black Magic", "Item", "Weapon", "Armor" }, cursor: 0);
            menu.Commands.Root.style.display = DisplayStyle.Flex;
        }

        private static bool Shown(VisualElement e) => e.style.display.value != DisplayStyle.None;

        private static bool Drawn(VisualElement? e)
        {
            for (; e != null; e = e.parent) if (e.resolvedStyle.display == DisplayStyle.None) return false;
            return true;
        }

        private static (string Own, string Foes) Titles(BattleHudView hud) =>
            (hud.PartyPanel.Q<Label>(className: "duel-title").text, hud.RivalsPanel.Q<Label>(className: "duel-title").text);

        // ---- whose turn it is ----

        /// <summary>The command window over a battle whose last pick the game still has in memory, as it leaves it.</summary>
        private sealed class Turn : IDisposable
        {
            private readonly GameObject _go = new GameObject("duel turn test");
            private readonly FfxGame _game = new FfxGame(false);
            internal readonly UiText Text = Names();
            internal readonly BattleMenuView Menu;
            internal readonly Snapshot S = Named(Battle(0, 1, 2, 3, 4, 6));

            internal Turn()
            {
                _go.SetActive(false);
                Text.Bind(_game, 1);
                Menu = new BattleMenuView(new VisualElement(), _go.AddComponent<Ui>());
                Fill(BattleData.Shared, S);
                var v = BattleData.Shared.View;
                v.ActingActor = BattleView.NoActor;
                v.List.Open = v.HasTargetLists = false;
                S.Menus.BattleIds = Array.Empty<byte>();
                foreach (var b in S.Battlers)
                {
                    var a = new Actor { Slot = (ushort)v.Find(b.Index)!.Slot, Id = (ushort)(b.Index + 1), Drawn = true, Alpha = 1 };
                    for (int m = 0; m < 16; m += 5) a.World[m] = 1;
                    S.Actors.Add(a);
                }
            }

            /// <summary>The window of <paramref name="chooser"/> is open (-1: nobody's), and the pick in memory is at <paramref name="aim"/>.</summary>
            internal void Show(int chooser, int aim = 1)
            {
                S.Update++;
                S.Menus.BattleWindow = chooser < 0 ? 0 : 1u << chooser;
                S.Menus.BattleCharacter = (short)(chooser < 0 ? 0xff : chooser);
                S.Menus.BattleDepth = 2;
                var t = S.Menus.BattleTarget;
                (t.Open, t.Kind, t.Side, t.Character, t.Mask, t.Count) = (true, 1, 0, (ushort)aim, 1u << aim, 3);
                Menu.Render(S, Text);
            }

            internal (bool Panel, bool Help, bool Marks, bool Aims) Seen =>
                (Shown(Menu.Panel), Shown(Menu.HelpBox), Menu.TargetOpen, (bool)typeof(BattleMenuView).GetField("_targeting", Any)!.GetValue(Menu)!);

            public void Dispose()
            {
                Menu.Dispose();
                _game.Dispose();
                UnityEngine.Object.DestroyImmediate(_go);
                BattleData.Shared.Refresh(null, new Snapshot(), new UiText()); // no view any more
            }
        }

        /// <summary>Owner reports of build 305: "? / Target", the outline and the mark over the last target stayed up while the opponent
        /// thought. No window is open then, and the game leaves the last pick in memory.</summary>
        [Test]
        public void AnOpponentsTurnShowsNoCommandsAndNoTarget([Values(BattleSides.TeamA, BattleSides.TeamB)] int local)
        {
            using var turn = new Turn();
            Duel(local);
            int[] own = local == BattleSides.TeamA ? A : B, foes = local == BattleSides.TeamA ? B : A;
            foreach (int chr in own)
            {
                turn.Show(chr);
                Assert.That(turn.Seen, Is.EqualTo((true, true, true, true)), $"{chr} is the player's: their window, the target and its mark");
                turn.Show(-1);
                Assert.That(turn.Seen, Is.EqualTo((false, false, false, false)), $"after {chr}, while the opponent thinks");
            }
            foreach (int chr in foes)
            {
                turn.Show(chr);
                Assert.That(turn.Seen, Is.EqualTo((false, false, false, false)), $"a window of {chr}, an opponent's, is not the player's to see");
            }
            turn.Show(own[0]);
            Assert.That(turn.Seen, Is.EqualTo((true, true, true, true)), "and the player's next turn has it again");
        }

        /// <summary>The same outside a duel: another player's turn of a shared battle, and the moments between two turns.</summary>
        [Test]
        public void OutsideADuelTheGamesWindowDecides()
        {
            using var turn = new Turn();
            foreach (int chr in new[] { 0, 1, 6 })
            {
                turn.Show(chr);
                Assert.That(turn.Seen, Is.EqualTo((true, true, true, true)), $"{chr}'s window");
                turn.Show(-1);
                Assert.That(turn.Seen, Is.EqualTo((false, false, false, false)), "nobody's window");
            }
            Duel(BattleSides.NoTeam);
            turn.Show(1);
            Assert.That(turn.Seen.Panel, Is.True, "nobody said whose side the player is on: every window the game opens counts");
        }

        /// <summary>The turn order marks nobody as aimed at, and a mod hears of no menu and no target.</summary>
        [Test]
        public void AnOpponentsTurnAimsAtNobodyInTheTurnOrderAndForTheMods()
        {
            using var turn = new Turn();
            using var mods = new Mods();
            var portraits = new BattlePortraits();
            var bar = new CtbBar(new VisualElement(), portraits, (_, _) => { });
            try
            {
                Duel(BattleSides.TeamA);
                (bool Menu, int[] Aimed, int Big) Told()
                {
                    mods.Read(turn.S);
                    bar.Render(turn.S, Names(), BattleData.Shared, true, 700);
                    return (mods.Runtime.State.BattleMenu, mods.Runtime.State.Battlers.Where(b => b.Targeted).Select(b => b.Index).ToArray(), (int)typeof(BattlePortraits).GetField("_target", Any)!.GetValue(portraits)!);
                }
                turn.Show(0, aim: 1);
                var own = Told();
                Assert.That((own.Menu, own.Big), Is.EqualTo((true, 1)));
                Assert.That(own.Aimed, Is.EqualTo(new[] { 1 }));
                turn.Show(-1, aim: 1);
                var theirs = Told();
                Assert.That((theirs.Menu, theirs.Big), Is.EqualTo((false, -1)));
                Assert.That(theirs.Aimed, Is.Empty);
            }
            finally { portraits.Dispose(); }
        }

        // ---- the turn order ----

        /// <summary>The battle's data as a running game gives it: every battler of <paramref name="s"/> in the order, one turn each.</summary>
        private static BattleData Data(Snapshot s, bool limit = false)
        {
            var data = new BattleData();
            Fill(data, s, limit);
            return data;
        }

        private static void Fill(BattleData data, Snapshot s, bool limit = false)
        {
            typeof(BattleData).GetProperty("Available", Any)!.GetSetMethod(true)!.Invoke(data, new object[] { true });
            var v = data.View;
            v.Clear();
            v.InBattle = v.BattleActive = true;
            v.BattlerCount = v.TurnCount = s.Battlers.Count;
            for (int i = 0; i < s.Battlers.Count; i++)
            {
                var b = v.Battlers[i];
                b.Index = s.Battlers[i].Index; b.Flags = 0x11; b.Slot = 100 + i; b.NameLength = 0;
                b.Limit = limit ? 60 : 0; b.LimitMax = limit ? 100 : 0;
                v.Order[i] = new TurnInfo { Actor = b.Index, Ticks = 3 * i };
            }
        }

        private static Dictionary<string, bool> Foes(CtbBar bar) =>
            bar.RootElement.Query(className: "ctb-row").ToList().Where(Shown)
                .ToDictionary(r => r.Q<Label>(className: "ctb-name").text, r => r.ClassListContains("ctb-foe"));

        [Test]
        public void TheTurnOrderHasTheOpponentsInTheFoesColours()
        {
            var portraits = new BattlePortraits();
            var bar = new CtbBar(new VisualElement(), portraits, (_, _) => { });
            try
            {
                var s = Named(Battle(0, 1, 2, 3, 4, 6));
                var data = Data(s);
                void Is(int[] foes, string because)
                {
                    bar.Render(s, Names(), data, true, 700);
                    var shown = Foes(bar);
                    Assert.That(shown.Count, NUnit.Framework.Is.EqualTo(6), because);
                    foreach (int c in A.Concat(B)) Assert.That(shown[Characters[c]], NUnit.Framework.Is.EqualTo(foes.Contains(c)), $"{c}, {because}");
                }
                Is(new int[0], "no duel: all six are the party's");
                Duel(BattleSides.TeamA);
                Is(B, "the player is team A");
                // the same rows, another player: they are styled again
                Duel(BattleSides.TeamB);
                Is(A, "the player is team B");
                Duel(BattleSides.NoTeam);
                Is(B, "a spectator");
                BattleSides.ResetForTest();
                Is(new int[0], "after the duel");
            }
            finally { portraits.Dispose(); }
        }

        [Test]
        public void TheTurnOrderOfAnOrdinaryBattleHasTheFiendsInThem()
        {
            var portraits = new BattlePortraits();
            var bar = new CtbBar(new VisualElement(), portraits, (_, _) => { });
            try
            {
                var s = Battle(0, 5, 8, 20, 27);
                bar.Render(s, new UiText(), Data(s), true, 700);
                var rows = bar.RootElement.Query(className: "ctb-row").ToList().Where(Shown).ToList();
                Assert.That(rows.Select(r => r.ClassListContains("ctb-foe")), Is.EqualTo(new[] { false, false, false, true, true }));
            }
            finally { portraits.Dispose(); }
        }

        // ---- the avatars ----

        [Test]
        public void AnOpponentsAvatarStandsBeforeTheirColourAndAFiendsBeforeItsOwn()
        {
            var portraits = new BattlePortraits();
            try
            {
                int own = portraits.Assign(0), foe = portraits.Assign(1), fiend = portraits.Assign(20);
                Color party = portraits.Backdrop(own), toned = portraits.Backdrop(fiend);
                Assert.That(portraits.Backdrop(foe), Is.EqualTo(party), "no duel: everybody in the party has the party's");
                Assert.That(toned, Is.Not.EqualTo(party));
                Duel(BattleSides.TeamA);
                Color rival = portraits.Backdrop(foe);
                Assert.That((portraits.Backdrop(own), portraits.Backdrop(fiend)), Is.EqualTo((party, toned)));
                Assert.That(rival, Is.Not.EqualTo(party));
                Assert.That(rival.r, Is.GreaterThan(rival.g).And.GreaterThan(party.r), "the turn order's foe colour, not the party's blue");
                Duel(BattleSides.TeamB);
                Assert.That((portraits.Backdrop(own), portraits.Backdrop(foe)), Is.EqualTo((rival, party)), "for the other player the other way round");
                Assert.That(BattlePortraits.BackOf(20, Color.green), Is.EqualTo(Color.green), "a fiend's is its own contrast");
            }
            finally { portraits.Dispose(); }
        }

        private static void Stand(Snapshot s, BattleView v, params (int Index, float X, float Z)[] who)
        {
            v.BattlerCount = who.Length;
            for (int i = 0; i < who.Length; i++)
            {
                var b = v.Battlers[i];
                b.Index = who[i].Index; b.Flags = 0x11; b.Slot = i;
                var a = new Actor { Slot = (ushort)i, Drawn = true, Alpha = 1, Position = new Vector3(who[i].X, 0, who[i].Z) };
                for (int m = 0; m < 16; m += 5) a.World[m] = 1;
                s.Actors.Add(a);
            }
        }

        private static void FacesEachOther(BattlePortraits portraits, BattleView v, string because)
        {
            Vector3 left = GameStateView.FieldPoint(new Vector3(0, 0, -50)), right = GameStateView.FieldPoint(new Vector3(0, 0, 50));
            for (int i = 0; i < v.BattlerCount; i++)
            {
                bool first = i < v.BattlerCount / 2;
                Vector3 root = first ? left : right, across = (first ? right - left : left - right).normalized;
                Assert.That(Vector3.Dot(portraits.Facing(v.Battlers[i], root), across), Is.GreaterThan(0.8f), $"{v.Battlers[i].Index}, {because}");
            }
        }

        [Test]
        public void EveryAvatarIsSeenFromItsOpponentsSide([Values(0, 1, -1)] int local)
        {
            var portraits = new BattlePortraits();
            try
            {
                Duel(local);
                var s = Battle(0, 4, 6, 1, 2, 3);
                var v = new BattleView();
                Stand(s, v, (0, -20, -50), (4, 0, -50), (6, 20, -50), (1, -20, 50), (2, 0, 50), (3, 20, 50));
                portraits.Sides(s, v);
                FacesEachOther(portraits, v, $"in a duel, the player's team {local}");

                BattleSides.ResetForTest();
                s = Battle(0, 1, 20, 21);
                Stand(s, v, (0, -20, -50), (1, 20, -50), (20, -20, 50), (21, 20, 50));
                portraits.Sides(s, v);
                FacesEachOther(portraits, v, "in an ordinary battle");
            }
            finally { portraits.Dispose(); }
        }

        // ---- the mods ----

        private sealed class Mods : IDisposable
        {
            internal readonly ModRuntime Runtime = new GameObject("duel mods test").AddComponent<ModRuntime>();
            private readonly FfxGame _game = new FfxGame(false);
            internal Mods()
            {
                // the mods read the battle's status line through the shared text, which asks its game: one that never started
                var text = new UiText();
                text.Bind(_game, 1);
                Text(text);
            }
            private static void Text(UiText? text) => typeof(BattleData).GetProperty("Text", Any)!.GetSetMethod(true)!.Invoke(BattleData.Shared, new object?[] { text });
            internal void Read(Snapshot s) => typeof(ModRuntime).GetMethod("Battlers", Any)!.Invoke(Runtime, new object[] { s });
            internal string Outcome() => (string)typeof(ModRuntime).GetMethod("TakeOutcome", Any)!.Invoke(Runtime, null)!;
            internal int[] Enemies => Runtime.State.Battlers.Where(b => b.Enemy).Select(b => b.Index).OrderBy(i => i).ToArray();
            public void Dispose()
            {
                typeof(ModRuntime).GetField("_host", Any)?.SetValue(Runtime, null);
                UnityEngine.Object.DestroyImmediate(Runtime.gameObject);
                ModActions.ResetForTest();
                Text(null);
                _game.Dispose();
            }
        }

        [Test]
        public void TheModsSeeTheOpponentsAsEnemies([Values(true, false)] bool view)
        {
            using var mods = new Mods();
            var shared = BattleData.Shared;
            try
            {
                var s = Battle(0, 1, 2, 3, 4, 6);
                if (view) Fill(shared, s);
                mods.Read(s);
                Assert.That(mods.Runtime.State.Battlers.Count, Is.EqualTo(6));
                Assert.That(mods.Enemies, Is.Empty, "no duel: six of the party");
                foreach (var (local, foes) in new[] { (BattleSides.TeamA, B), (BattleSides.TeamB, A), (BattleSides.NoTeam, B) })
                {
                    Duel(local);
                    mods.Read(s);
                    Assert.That(mods.Enemies, Is.EqualTo(foes), $"the player's team {local}");
                    foreach (var b in mods.Runtime.State.Battlers)
                        Assert.That((b.Revealed, b.MonsterId, b.Hp), Is.EqualTo((true, 0, 4420)), "a duelist's gauges are open, and it is no fiend");
                }

                BattleSides.ResetForTest();
                s = Battle(0, 1, 20, 21);
                if (view) Fill(shared, s);
                mods.Read(s);
                Assert.That(mods.Enemies, Is.EqualTo(new[] { 20, 21 }), "an ordinary battle");
                Assert.That(mods.Runtime.State.Battlers.Where(b => b.Enemy).Any(b => b.Revealed), Is.False, "without Sensor or Scan a fiend's HP is hidden");
            }
            finally { shared.Refresh(null, new Snapshot(), new UiText()); } // no view any more
        }

        [TestCase(DuelResult.AWins, 0, "won")]
        [TestCase(DuelResult.AWins, 1, "lost")]
        [TestCase(DuelResult.AWins, -1, "won")]
        [TestCase(DuelResult.BWins, 0, "lost")]
        [TestCase(DuelResult.BWins, 1, "won")]
        [TestCase(DuelResult.AForfeits, 1, "won")]
        [TestCase(DuelResult.BForfeits, 1, "lost")]
        [TestCase(DuelResult.Draw, 0, "fled")]
        public void TheModsHearHowTheDuelWentForTheirPlayer(DuelResult result, int local, string expected)
        {
            using var mods = new Mods();
            Duel(local, result);
            var s = Battle(0, 1, 2, 3, 4, 6);
            // the game calls it a win for both, and shows results
            s.Menus.BattleEnd.Open = true;
            mods.Read(s);
            Assert.That(mods.Outcome(), Is.EqualTo(expected));

            // and the next, ordinary battle as ever
            BattleSides.ResetForTest();
            mods.Read(s);
            Assert.That(mods.Outcome(), Is.EqualTo("won"), "results shown");
            s = Battle(0, 1, 20);
            foreach (var b in s.Battlers) if (b.Index < 20) { b.Dead = true; b.Hp = 0; }
            mods.Read(s);
            Assert.That(mods.Outcome(), Is.EqualTo("lost"));
            mods.Read(Battle(0, 1, 20));
            Assert.That(mods.Outcome(), Is.EqualTo("fled"));
        }

        [Test]
        public void ADuelNobodyDecidedIsJudgedByWhoStands()
        {
            using var mods = new Mods();
            Duel(BattleSides.TeamB);
            var s = Battle(0, 1, 2, 3, 4, 6);
            foreach (var b in s.Battlers) if (B.Contains(b.Index)) { b.Dead = true; b.Hp = 0; }
            mods.Read(s);
            Assert.That(mods.Outcome(), Is.EqualTo("lost"), "the player's own three are down, whatever the other three are");
        }

        // ---- the results ----

        /// <summary>The states a won battle's results go through when nobody got AP, and with it.</summary>
        private static readonly uint[] EmptyWin = { 0, 9, 0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18, 0x19, 0x1a, 0x1b },
            FullWin = { 0, 9, 0xa, 0xb, 0xc, 0xd, 0xe, 0xf, 0x14, 0x15, 0x16, 0x17, 0x18, 0x19, 0x1a, 0x1b };

        private static BattleEnd Results(uint state, bool spoils)
        {
            var e = new BattleEnd { Open = true, State = state, GilStep = 1, Ap = new byte[72] };
            foreach (short c in new short[] { 0, 4, 6 }) e.Rows.Add(new BattleEndRow { Character = c, Kind = 2, InParty = true });
            if (spoils) { e.GilWon = 500; e.GilLeft = 500; e.Ap[0] = 9; }
            return e;
        }

        /// <summary>The states a key was asked for in, and whether the screen ever showed.</summary>
        private static void Goes(uint[] path, bool spoils, bool page, bool shows, uint[] taps, string because)
        {
            var walked = Walk(path, spoils, page);
            Assert.That(walked.Showed, Is.EqualTo(shows), because);
            Assert.That(walked.Taps, Is.EqualTo(taps), because);
        }

        private static (List<uint> Taps, bool Showed) Walk(uint[] path, bool spoils, bool page = false)
        {
            using var host = new BattleMenuListFitTests.LayoutHost();
            var go = new GameObject("duel results test");
            go.SetActive(false);
            BattleEndView.SuppressBackdrop = SpoilsModelStage.SuppressRender = true;
            BattleEndView? view = null;
            try
            {
                view = new BattleEndView(host.Root, go.AddComponent<Ui>()) { SkipEmpty = new EmptyResultsSkip() };
                var taps = new List<uint>();
                uint state = 0, update = 10;
                bool showed = false;
                view.TapOverride = scan => { Assert.That(scan, Is.EqualTo(CommandList.Confirm)); taps.Add(state); return true; };
                foreach (uint s in path)
                {
                    state = s;
                    for (int frame = 0; frame < 3; frame++)
                    {
                        var snap = new Snapshot { Update = update++, Save = new Save { Valid = true } };
                        snap.Menus.BattleEnd = Results(s, spoils);
                        snap.Menus.MainMask = 0x20000;
                        if (page) snap.Messages.Add(new Message { State = 4 });
                        view.Render(snap, new UiText());
                        showed |= view.Open;
                    }
                }
                view.TapOverride = null;
                return (taps, showed);
            }
            finally
            {
                view?.Dispose();
                BattleEndView.SuppressBackdrop = SpoilsModelStage.SuppressRender = false;
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void ADuelsResultsAreNeverSeenAndNobodyHasToCloseThem()
        {
            Duel(BattleSides.TeamA, DuelResult.BWins);
            // (0x18, the gil count, passes by itself with no gil: the Confirm there changes nothing)
            Goes(EmptyWin, false, page: false, shows: false, new uint[] { 0x13, 0x18, 0x1a }, "one Confirm at each of the game's waits");
            Goes(FullWin, true, page: false, shows: false, new uint[] { 0xc, 0xe, 0x18, 0x1a }, "whatever is on them, through every wait a full screen has");
            Goes(EmptyWin, false, page: true, shows: false, new uint[0], "a page of the story's is not turned for the player");
        }

        [Test]
        public void AnOrdinaryBattlesResultsAreAsTheyWere()
        {
            Goes(FullWin, true, page: false, shows: true, new uint[0], "shown, and the player closes them");
            Goes(EmptyWin, false, page: false, shows: false, new uint[] { 0x13, 0x1a }, "an empty flee's: lane B402's skip");
            // a duel that was never decided has none, and the next battle's are its own
            Duel(BattleSides.TeamA);
            Goes(FullWin, true, page: false, shows: true, new uint[0], "undecided");
        }

        [Test]
        public void ADuelsResultsWaitNowhere()
        {
            var skip = new EmptyResultsSkip();
            var e = Results(0x20, true);
            e.GearFull = true;
            var keys = new List<int>();
            Func<int, bool> tap = scan => { keys.Add(scan); return true; };
            Assert.That(skip.Step(e, true, 1, 3, tap, false, null, false, null, 0, null, duel: true), Is.True, "even a gear exchange, with steals");
            Assert.That(keys, Is.EqualTo(new[] { AutoBattleResultsSkip.SelectScan }), "left by its own key");
            Assert.That(skip.Step(e, true, 1, 3, tap, false, null, false, null, 0, null, duel: true), Is.True);
            Assert.That(keys.Count, Is.EqualTo(1), "never twice in one update");
            skip.Step(e, true, 1 + EmptyResultsSkip.RetapUpdates, 3, tap, false, null, false, null, 0, null, duel: true);
            Assert.That(keys.Count, Is.EqualTo(2), "a wait that outlives a key gets another");
            for (uint state = 0; state < 0x2c; state++)
            {
                int scan = EmptyResultsSkip.DuelScan(state);
                if (EmptyResultsSkip.WaitsForConfirm(state)) Assert.That(scan, Is.EqualTo(EmptyResultsSkip.ConfirmScan), $"0x{state:x}");
                Assert.That(scan, Is.EqualTo(0).Or.EqualTo(EmptyResultsSkip.ConfirmScan).Or.EqualTo(AutoBattleResultsSkip.SelectScan));
            }
        }

        // ---- Switch ----

        /// <summary>
        /// The native duel takes Switch from all six before each menu (<c>MsSetCommandUse(c, 0x3002, 1)</c>), which the
        /// battle view tells as "forbidden": the button greys without a rule of its own for duels.
        /// </summary>
        [Test]
        public void TheSwitchButtonIsGreyedByTheGamesOwnRule()
        {
            var swap = BattleMenuView.SwapState(false, 0, 0, BattleView.SwapAvailability.Forbidden);
            Assert.That((swap.Show, swap.Enabled, swap.Key, swap.Text), Is.EqualTo((true, false, 0, "Party · locked")));
        }
    }
}
