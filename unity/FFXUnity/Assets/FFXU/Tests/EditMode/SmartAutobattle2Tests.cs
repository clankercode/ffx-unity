// FFXU (lane B523, smart-autobattle-2): the budget stop on a big battle, the Auto-revive checkbox and its
// Phoenix-Down-first routine (lib/std.lua), and the default profile's owner rules: Malboro Provoke (swapping in
// who has it), Demonolith Silence Buster before any physical attack, Qactuar Mug-first / Hastega at three.
// The bundled mod under test is the one in StreamingAssets (the B464 helpers drive it); these tests add a
// command catalog and a reserve to that harness (SabTurnServices carries neither by default).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using FFXU.Modding;
using FFXU.Runtime.UI.Battle;
using FFXU.Tests.EditMode;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        /// <summary>A turn with a full command catalog, a named-enemy state and a reserve, as the game gives it:
        /// the submission is recorded with its command and target. Command names resolve by id.</summary>
        private sealed class Sab2Services : SabTurnServices, IModAutoBattle
        {
            public readonly List<(uint Seq, int Mode, int Parent, int CmdId, int Target)> Subs =
                new List<(uint, int, int, int, int)>();
            private readonly Dictionary<int, string> _names = new Dictionary<int, string>();

            public void Name(int id, string name) => _names[id] = name;

            /// <summary>One actor turn: catalog entries (id, parent, name, usable, flags...) and the reserve.</summary>
            public void FullTurn(uint seq, int actor, (int id, int parent, string name, bool usable, byte flags, int mp)[] cmds,
                AutoBattleReserve[] reserve = null, bool swapAllowed = false)
            {
                Turn(seq, actor);
                AbState.SwapAllowed = swapAllowed;
                AbState.CommandCount = cmds.Length;
                for (int i = 0; i < cmds.Length; i++)
                {
                    var c = cmds[i];
                    AbState.Commands[i] = new AutoBattleCommand
                    {
                        Id = c.id, ParentId = c.parent, Flags = c.flags, MpCost = c.mp,
                    };
                    _names[c.id] = c.name;
                }
                AbState.ReserveCount = reserve?.Length ?? 0;
                if (reserve != null)
                    for (int i = 0; i < reserve.Length; i++) AbState.Reserve[i] = reserve[i];
            }

            public new string ResolveCommandName(int id) =>
                _names.TryGetValue(id, out var n) ? n : "";

            public new bool SubmitAutoBattle(uint seq, int actor, int mode, int parentId, int cmdId, int targetActor)
            {
                if (!AbState.TurnReady || AbState.TurnSeq != seq) return false;
                AbState.TurnReady = false;
                Subs.Add((seq, mode, parentId, cmdId, targetActor));
                return true;
            }
        }

        private static (int, int, string, bool, byte, int) C(int id, int parent, string name, int mp = 0,
            bool usable = true, bool steal = false, bool damaging = false, bool heal = false, bool multi = false, bool item = false)
        {
            byte f = (byte)((usable ? 1 : 0) | (item ? 2 : 0) | (steal ? 16 : 0) | (multi ? 32 : 0)
                | (damaging ? 64 : 0) | (heal ? 128 : 0));
            return (id, parent, name, usable, f, mp);
        }

        /// <summary>The party and enemies in the shared state, as the game reports them; Auron (2) KO'd when asked.</summary>
        private void Sab2Seed(bool auronDead, params (int idx, string name, int hp)[] enemies)
        {
            _state.Battlers.Clear();
            _state.Battlers.Add(new ModBattler { Index = 0, Name = "Tidus", Hp = 1000, MaxHp = 1000, Revealed = true });
            _state.Battlers.Add(new ModBattler { Index = 1, Name = "Yuna", Hp = 800, MaxHp = 800, Mp = 90, MaxMp = 90, Revealed = true });
            _state.Battlers.Add(new ModBattler { Index = 2, Name = "Auron", Hp = auronDead ? 0 : 1500, MaxHp = 1500, Dead = auronDead, Revealed = true });
            _state.Battlers.Add(new ModBattler { Index = 6, Name = "Rikku", Hp = 900, MaxHp = 900, Revealed = true });
            foreach (var e in enemies)
            {
                _state.Battlers.Add(new ModBattler
                {
                    Index = e.idx, Name = e.name, Enemy = true, Revealed = true, Hp = e.hp, MaxHp = e.hp,
                });
            }
        }

        private void Sab2Enemy(Sab2Services svc, int idx, string name)
        {
            // The autobattle side's enemy rows (position in AbState.Enemies), names coming from _state.Battlers.
            int i = svc.AbState.EnemyCount++;
            svc.AbState.Enemies[i] = new AutoBattleEnemy { Index = idx, MonsterId = 0x1005 };
            Sab2SeedParty(svc);
        }

        private void Sab2SeedParty(Sab2Services svc) { /* battlers are seeded by Sab2Seed */ }

        private void Sab2Turn(ModHost host, Sab2Services svc, uint seq, int actor)
        {
            svc.Turn(seq, actor);
            host.FireAutoBattleTurn(seq, actor);
            SabSettle(host);
            var m = host.Find(Sab);
            Assert.That(m.StoppedForBudget, Is.False, "the mod must never be stopped for its budget: " + m.Error);
            Assert.That(m.Running, Is.True, m.Error);
        }

        private static AutoBattleReserve Res(int idx, bool canAct = true, bool steal = false, bool mug = false, bool dead = false)
        {
            byte f = (byte)((dead ? 1 : 0) | (canAct && !dead ? 4 : 0) | (steal ? 8 : 0) | (mug ? 16 : 0));
            return new AutoBattleReserve { Index = idx, Flags = f, HpPct = dead ? 0 : 100 };
        }

        // ---- the worst profile on a big battle, timed -------------------------------------------------

        [Test]
        public void B523WorstProfileOnABigBattleStaysWithinBudgetAndIsFast()
        {
            // A 120-rule profile (the chart's most) where nothing matches: the walk is the ceiling.
            var text = new StringBuilder();
            for (int i = 1; i <= 120; i++)
                text.Append("on never").Append(i).Append(" | any | turn == 999 + enemy_weak:fire + cmd_available:Imaginary | cmd:Imaginary | first\n");
            // A big battle: 8 enemies (the game's most kinds at once), 40 commands on the actor.
            var cmds = new List<(int, int, string, bool, byte, int)>
            {
                C(0x3000, 0, "Attack", damaging: true),
            };
            for (int i = 1; i < 40; i++) cmds.Add(C(0x3100 + i, 0, "Command" + i, damaging: true));
            var commands = cmds.ToArray();

            // The whole turn against the machine's speed at the moment (LoadFreeTiming, lane B557). A fixed 50 ms
            // measured the box: a turn is 35-45 ms here, and one turn in six read 88-154 ms while other lanes only
            // used the box (the old test read 122); with a busy loop pinned to every logical CPU, 30 turns of 30
            // were over it (66-540 ms). 11-12 of the machine loop a turn on an idle box (35-38 ms against 3.2 ms),
            // and 16-18 under that load (63-72 ms against 4.0: the loop fits in a time slice and the turn does
            // not). 2.5x the idle figure is the limit, under the 3x of a busy loop planted in the turn (34).
            const double TurnPerMachineMs = 27.5;
            const int Blocks = 5;
            // A turn changes the host it ran on (the mod keeps what it has seen of the battle), so it is not run
            // twice as it is: a block gets a host of its own, the profile picked and the battle seeded, all outside
            // the timed part. What each block's turn came to is kept, and held for every block.
            var data = Path.Combine(_dir, "b523-budget-data");
            ModHost host = null;
            Sab2Services services = null;
            ModHost.Mod mod = null;
            long eventSteps = 0;
            var turns = new List<(bool Running, bool Stopped, int Subs, int Mode, long Steps, long Event,
                string Errors)>();
            Action note = () => turns.Add((mod.Running, mod.StoppedForBudget, services.Subs.Count,
                services.Subs.Count > 0 ? services.Subs[0].Mode : -1, mod.BudgetSteps, eventSteps, SabErrors()));
            var least = LoadFreeTiming.Least(
                () =>
                {
                    if (host != null) { note(); host.UnloadAll(); }
                    if (Directory.Exists(data)) Directory.Delete(data, true);
                    services = new Sab2Services();
                    host = SabHostOn(services, data);
                    mod = host.Find(Sab);
                    SabWriteProfile("worst", text.ToString());
                    SabOpenManager(host);
                    SabSelect(host, "profiles", "worst");
                    Sab2Seed(false,
                        (20, "Malboro", 5000), (21, "Demonolith", 4000), (22, "Qactuar", 300), (23, "Qactuar", 300),
                        (24, "Qactuar", 300), (25, "Dingo", 150), (26, "Condor", 120), (27, "Vouivre", 260));
                    for (int i = 0; i < 8; i++) Sab2Enemy(services, 20 + i, "x");
                },
                () =>
                {
                    services.FullTurn(1, 0, commands);
                    host.FireAutoBattleTurn(1, 0);
                    eventSteps = mod.BudgetSteps;
                    SabSettle(host);
                },
                Blocks);
            note();
            host.UnloadAll();
            Assert.That(turns.Count, Is.EqualTo(Blocks), "a turn a block");
            foreach (var t in turns)
            {
                Assert.That(t.Running, Is.True, t.Errors);
                Assert.That(t.Stopped, Is.False, "no call of the turn stops the mod for its budget: " + t.Errors);
                Assert.That(t.Subs, Is.EqualTo(1), "the turn is taken (fallback): " + t.Errors);
                Assert.That(t.Mode, Is.EqualTo(AutoBattleState.ModeFallback));
                // Each resume within the event budget's free steps.
                Assert.That(t.Steps, Is.LessThan(ModBudget.FreeSteps), "no one resume runs near the free step count");
            }
            // The whole turn (all resumes) quick.
            string cost = $"{least.WorkMs:0.0} ms with the machine loop at {least.MachineMs:0.00} ms "
                + $"({least.Ratio:0.0} of it a turn; an idle box gives about 11, the limit {TurnPerMachineMs})";
            TestContext.Out.WriteLine($"B523 worst turn: event {turns[turns.Count - 1].Event} steps, {cost}");
            Assert.That(least.Ratio, Is.LessThan(TurnPerMachineMs),
                "the whole decision for a 120-rule profile on 8 enemies and 40 commands: " + cost);
        }

        // ---- Auto-revive: Phoenix Down first, then Life; off means never --------------------------------

        [Test]
        public void B523AutoReviveUsesPhoenixDownFirstThenLifeAtOneMp()
        {
            var services = new Sab2Services();
            var host = SabHostOn(services, Path.Combine(_dir, "b523-revive-data"));
            Sab2Seed(true, (20, "Dingo", 150));
            Sab2Enemy(services, 20, "Dingo");
            var down = C(0x2a01, 0x2a00, "Phoenix Down", item: true);       // command ids are the catalog's own
            var life1 = C(0x3041, 0x300d, "Life", mp: 1, heal: true);        // Life at 1 MP (Doom counter etc.)
            var life8 = C(0x3042, 0x300d, "Life", mp: 8, heal: true);

            // Phoenix Down in the catalog: it (not Life) revives the KO'd Auron (2).
            services.FullTurn(1, 1, new[]
            {
                C(0x3000, 0, "Attack", damaging: true), down, life1,
            });
            Sab2Turn(host, services, 1, 1);
            Assert.That(services.Subs[0].CmdId, Is.EqualTo(0x2a01), "Phoenix Down first");
            Assert.That(services.Subs[0].Target, Is.EqualTo(2), "on the KO'd member");

            // No Phoenix Down, Life at 1 MP: Life revives.
            services.FullTurn(2, 1, new[]
            {
                C(0x3000, 0, "Attack", damaging: true), life1,
            });
            Sab2Turn(host, services, 2, 1);
            Assert.That(services.Subs[1].CmdId, Is.EqualTo(0x3041), "Life at 1 MP when Downs are out");
            Assert.That(services.Subs[1].Target, Is.EqualTo(2));

            // No Phoenix Down, Life at full cost: nobody revives this turn (the routine passes).
            services.FullTurn(3, 1, new[]
            {
                C(0x3000, 0, "Attack", damaging: true), life8,
            });
            Sab2Turn(host, services, 3, 1);
            Assert.That(services.Subs[2].CmdId, Is.Not.EqualTo(0x3042), "full-cost Life is not spent on a revive");
        }

        [Test]
        public void B523AutoReviveOffNeverRevives()
        {
            var services = new Sab2Services();
            var host = SabHostOn(services, Path.Combine(_dir, "b523-revive-off-data"));
            Sab2Seed(true, (20, "Dingo", 150));
            Sab2Enemy(services, 20, "Dingo");
            var panel = SabWindow("panel");
            Assert.That(panel, Is.Not.Null, "the battle panel");
            Assert.That(panel.Items.Count, Is.GreaterThan(0), "panel items: " + string.Join(",", panel.Items.Select(i => i.Id)));
            int box = ItemIndex(panel, "auto_revive");
            Assert.That(box, Is.GreaterThanOrEqualTo(0), "the panel has the Auto-revive checkbox: " +
                string.Join(",", panel.Items.Select(i => i.Id)));
            Assert.That(panel.Items[box].Text, Does.Contain("Auto-revive"));
            Assert.That(panel.Items[box].Text, Does.Contain("on"), "on by default: " + panel.Items[box].Text);
            host.Click(panel, box); // off
            SabSettle(host);
            var again = SabWindow("panel");
            Assert.That(again, Is.Not.Null, "panel after click; windows: " + string.Join(",", host.Find(Sab).OpenWindows.Select(w => w.Id)) + SabErrors());
            Assert.That(again.Items[ItemIndex(again, "auto_revive")].Text,
                Does.Contain("off"), "clicked off");

            services.FullTurn(1, 1, new[]
            {
                C(0x3000, 0, "Attack", damaging: true),
                C(0x2a01, 0x2a00, "Phoenix Down", item: true),
                C(0x3041, 0x300d, "Life", mp: 1, heal: true),
            });
            Sab2Turn(host, services, 1, 1);
            Assert.That(services.Subs[0].CmdId, Is.Not.EqualTo(0x2a01), "with it off, no Phoenix Down");
            Assert.That(services.Subs[0].CmdId, Is.Not.EqualTo(0x3041), "and no 1-MP Life");
        }

        // ---- the owner rules on the default profile ---------------------------------------------------

        [Test]
        public void B523MalboroProvokeSwapsInWhoHasIt()
        {
            var services = new Sab2Services();
            var host = SabHostOn(services, Path.Combine(_dir, "b523-malboro-data"));
            Sab2Seed(false, (20, "Malboro", 5000));
            Sab2Enemy(services, 20, "Malboro");

            // Tidus (the actor) has no Provoke; the reserve does (learned: his catalog shows it).
            // Teach the mod Auron knows Provoke by giving Auron a turn first.
            services.FullTurn(2, 2, new[]
            {
                C(0x3000, 0, "Attack", damaging: true),
                C(0x3050, 0x300f, "Provoke"),
            }, swapAllowed: true, reserve: new[] { Res(0) });
            Sab2Turn(host, services, 2, 2);
            Assert.That(services.Subs.Count, Is.EqualTo(1),
                "Auron's teaching turn decided: " + string.Join(";", services.Subs.Select(x => x.Mode + "/" + x.CmdId + "@" + x.Target)) + SabErrors());
            // Now Tidus's turn against the Malboro: swap Auron in.
            services.FullTurn(3, 0, new[]
            {
                C(0x3000, 0, "Attack", damaging: true),
            }, swapAllowed: true, reserve: new[] { Res(2) });
            Sab2Turn(host, services, 3, 0);
            Assert.That(services.Subs[1].Mode, Is.EqualTo(AutoBattleState.ModeSwap),
                "swap in who has Provoke; subs: " + string.Join(";", services.Subs.Select(x => x.Mode + "/" + x.CmdId + "@" + x.Target + "#" + x.Seq)) + SabErrors());
            Assert.That(services.Subs[1].Target, Is.EqualTo(2));
            // Auron's own earlier turn already provoked (Subs[0]): it taught the mod he has Provoke.

            // And with Provoke on the actor himself, he provokes (no swap).
            services.FullTurn(4, 0, new[]
            {
                C(0x3000, 0, "Attack", damaging: true),
                C(0x3050, 0x300f, "Provoke"),
            }, swapAllowed: true, reserve: new[] { Res(2) });
            Sab2Turn(host, services, 4, 0);
            Assert.That(services.Subs[2].CmdId, Is.EqualTo(0x3050), "Provoke on the Malboro");
            Assert.That(services.Subs[2].Target, Is.EqualTo(20));
        }

        [Test]
        public void B523DemonolithSilenceBusterBeforeAnyPhysicalAttack()
        {
            var services = new Sab2Services();
            var host = SabHostOn(services, Path.Combine(_dir, "b523-demonolith-data"));
            Sab2Seed(false, (20, "Demonolith", 4000));
            Sab2Enemy(services, 20, "Demonolith");
            services.FullTurn(1, 4, new[]
            {
                C(0x3000, 0, "Attack", damaging: true),
                C(0x3016, 0x300e, "Silence Buster", damaging: true),
                C(0x3040, 0x3010, "Fira", mp: 6, damaging: true),
            });
            Sab2Turn(host, services, 1, 4);
            Assert.That(services.Subs[0].CmdId, Is.EqualTo(0x3016), "Silence Buster before a physical Attack");
            Assert.That(services.Subs[0].Target, Is.EqualTo(20));

            // Without Silence Buster the turn is an ordinary one.
            services.FullTurn(2, 4, new[]
            {
                C(0x3000, 0, "Attack", damaging: true),
            });
            Sab2Turn(host, services, 2, 4);
            Assert.That(services.Subs[1].CmdId, Is.Not.EqualTo(0x3016));
        }

        [Test]
        public void B523QactuarMugFirstAndHastegaAtThree()
        {
            var services = new Sab2Services();
            var host = SabHostOn(services, Path.Combine(_dir, "b523-qactuar-data"));
            Sab2Seed(false, (20, "Qactuar", 300), (21, "Qactuar", 300), (22, "Qactuar", 300));
            Sab2Enemy(services, 20, "Qactuar");
            Sab2Enemy(services, 21, "Qactuar");
            Sab2Enemy(services, 22, "Qactuar");

            // One Qactuar: Mug before any ordinary attack, for whoever can.
            services.FullTurn(1, 6, new[]
            {
                C(0x3000, 0, "Attack", damaging: true),
                C(0x3017, 0x300d, "Mug", steal: true, damaging: true),
            });
            Sab2Turn(host, services, 1, 6);
            Assert.That(services.Subs[0].CmdId, Is.EqualTo(0x3017), "Mug before attacking a Qactuar");
            Assert.That(services.Subs[0].Target, Is.EqualTo(20));

            // Three Qactuars and Hastega known: cast it first.
            services.FullTurn(2, 1, new[]
            {
                C(0x3000, 0, "Attack", damaging: true),
                C(0x3044, 0x300d, "Hastega", mp: 40, heal: true),
            });
            Sab2Turn(host, services, 2, 1);
            Assert.That(services.Subs[1].CmdId, Is.EqualTo(0x3044), "Hastega with three Qactuars about to flee");
        }

        [Test]
        public void B523ProfileActionsParseTheNewRoutineVerbs()
        {
            var services = new Sab2Services();
            var host = SabHostOn(services, Path.Combine(_dir, "b523-verbs-data"));
            Sab2Seed(true, (20, "Dingo", 150));
            Sab2Enemy(services, 20, "Dingo");
            SabWriteProfile("verbs",
                "on rev | any | ally_ko | auto_revive | ko\n" +
                "on prv | any | enemy:malboro | swap_has:Provoke | default\n");
            SabOpenManager(host);
            SabSelect(host, "profiles", "verbs");
            Assert.That(host.Find(Sab).Running, Is.True, host.Find(Sab).Error);
            services.FullTurn(1, 1, new[]
            {
                C(0x3000, 0, "Attack", damaging: true),
                C(0x2a01, 0x2a00, "Phoenix Down", item: true),
            });
            Sab2Turn(host, services, 1, 1);
            Assert.That(services.Subs[0].CmdId, Is.EqualTo(0x2a01), "the profile verb revives");
            Assert.That(services.Subs[0].Target, Is.EqualTo(2));
            string logs = string.Join("\n", _services.Logs(Sab));
            Assert.That(logs.ToLowerInvariant(), Does.Not.Contain("unknown action"), logs);
        }
    }
}
