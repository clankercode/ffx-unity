// FFXU (review of lane B523, smart-autobattle-2): the default profile's turns against the host's budget, with the
// test that failed before its fix. The host never stops a call for time that has done under ModBudget.FreeSteps
// steps (lane B91), so the rule for a turn's decision is that no one resume passes that floor. The walk through
// the rules was already its own resumes; but a walk that ended in its first slice (a rule among the first three
// matched: the default profile's auto-revive on any turn with a member KO'd) ran the submit and the panel on top
// of itself, and that one resume passed the floor on a big battle. The bundled mod under test is the one in
// StreamingAssets, on the B464/B523 harness (Sab2Services, Sab2Seed, Sab2Status).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using FFXU.Modding;
using FFXU.Runtime.UI.Battle;
using FFXU.Tests.EditMode;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        // ---- The default profile's turns on a big battle: no resume near the free step floor -----------------

        [Test]
        public void SmartAutobattle2ReviewDefaultProfileNoResumePassesTheFreeStepFloor()
        {
            // The lane's big battle: eight enemies, the three named fiends among them.
            void Battle(Sab2Services s)
            {
                Sab2Seed(false,
                    (20, "Malboro", 5000), (21, "Demonolith", 4000), (22, "Qactuar", 300), (23, "Qactuar", 300),
                    (24, "Qactuar", 300), (25, "Dingo", 150), (26, "Condor", 120), (27, "Vouivre", 260));
                for (int i = 0; i < 8; i++) Sab2Enemy(s, 20 + i, "x");
                s.AbState.Enemies[6] = new AutoBattleEnemy { Index = 26, MonsterId = 0x1005, Traits = 1 }; // flying
                s.AbState.Enemies[7] = new AutoBattleEnemy { Index = 27, MonsterId = 0x1005, Traits = 2 }; // armored
            }

            // What a turn finds on the battlers, a turn at a time: nothing on the fiends yet (the first); the Malboro
            // provoked; the Demonolith silenced too; the party hasted too, so the walk runs to the profile's end. The
            // last has a party member KO'd, where the default profile's first rule (auto-revive) decides in the
            // walk's first slice.
            void State(uint turn)
            {
                if (turn == 2) Sab2Status(20, BattleStatuses.BitProvoke);
                if (turn == 3) Sab2Status(21, BattleStatuses.BitSilence);
                if (turn == 4)
                {
                    foreach (int i in new[] { 0, 1, 2, 6 }) Sab2Status(i, BattleStatuses.BitHaste);
                    Sab2Dead(6);
                }
            }

            // A 40-command catalog with every command the default profile names.
            var list = new List<(int, int, string, bool, byte, int)> { C(0x3000, 0, "Attack", damaging: true) };
            for (int i = 1; i < 36; i++) list.Add(C(0x3100 + i, 0, "Command" + i, damaging: true));
            list.Add(C(0x3050, 0x300f, "Provoke"));
            list.Add(C(0x3016, 0x300e, "Silence Buster", damaging: true));
            list.Add(C(0x3044, 0x300d, "Hastega", mp: 40));
            list.Add(C(0x3017, 0x300d, "Mug", steal: true, damaging: true));
            list.Add(C(0x2a01, 0x2a00, "Phoenix Down", item: true));
            var cmds = list.ToArray();

            // The cost of the worst turn against the machine's speed at the moment (LoadFreeTiming, lane B557). A
            // fixed 25 ms measured the box: one host in twelve read 58 ms while other lanes only used the box, and
            // two in twelve with a busy loop pinned to every logical CPU. 1.3-1.6 of the machine loop the worst
            // turn (the first) on an idle box (4-5 ms against 3.2 ms). 2.3x the idle figure is the limit, under the
            // 3x of a busy loop planted in the turn (4.5).
            const double TurnPerMachineMs = 3.5;
            const uint Turns = 4;
            const int Rounds = 5;
            // Four Tidus turns, a block a round. A turn cannot be run twice as it is (the mod keeps what the turns
            // before it taught it), so a block gets a host of its own, made ready outside the timed part (lane B557).
            // Each round takes the four turns in turn, so a turn's blocks are spread over the whole measurement and
            // never run one after another: under load a burst of 100-250 ms sat on all five blocks of the first turn
            // at once, and the least of them read 3.8 against 3.5 (review of B557, one run in ten). Now a burst has
            // to last the whole test to reach every block of a turn. What each block's turn came to is held for
            // that block.
            var report = new StringBuilder();
            var least = new double[Turns + 1];
            var kept = new (double Ms, double Loop)[Turns + 1];
            long worstSteps = 0;
            var data = Path.Combine(_dir, "b523-review-budget-data");
            for (int round = 0; round < Rounds; round++)
                for (uint turn = 1; turn <= Turns; turn++)
                {
                    if (Directory.Exists(data)) Directory.Delete(data, true);
                    var services = new Sab2Services();
                    var host = SabHostOn(services, data);
                    var mod = host.Find(Sab);
                    Battle(services);
                    for (uint t = 1; t < turn; t++)
                    {
                        State(t);
                        services.FullTurn(t, 0, cmds);
                        host.FireAutoBattleTurn(t, 0);
                        SabSettle(host);
                    }
                    State(turn);
                    // Every resume of the turn's task, one per frame in the game: the steps of each.
                    var resumes = new List<long>();
                    var block = LoadFreeTiming.Least(() =>
                    {
                        services.FullTurn(turn, 0, cmds);
                        host.FireAutoBattleTurn(turn, 0);
                        resumes.Add(mod.BudgetSteps);
                        for (int i = 0; i < 400 && host.TasksRunning > 0; i++)
                        {
                            host.ResumeTasks();
                            resumes.Add(mod.BudgetSteps);
                        }
                    }, blocks: 1);
                    bool running = mod.Running, stopped = mod.StoppedForBudget;
                    int tasks = host.TasksRunning, subs = services.Subs.Count;
                    (int Mode, int CmdId, int Target) pick = default;
                    if (subs > 0)
                    {
                        var last = services.Subs[subs - 1];
                        pick = (last.Mode, last.CmdId, last.Target);
                    }
                    string errors = SabErrors();
                    host.UnloadAll();
                    Assert.That(running, Is.True, "turn " + turn + ": " + errors);
                    Assert.That(stopped, Is.False, "turn " + turn + " is not stopped for its budget: " + errors);
                    Assert.That(tasks, Is.EqualTo(0), "the turn's tasks end");
                    Assert.That(subs, Is.EqualTo((int)turn), "turn " + turn + " is taken; " + errors);
                    foreach (long steps in resumes) worstSteps = Math.Max(worstSteps, steps);
                    if (round == 0)
                        report.Append(" t").Append(turn).Append(' ').Append(pick.Mode).Append('/').Append(pick.CmdId)
                            .Append('@').Append(pick.Target).Append(" [").Append(string.Join(",", resumes)).Append(']');
                    if (round == 0 || block.Ratio < least[turn])
                    {
                        least[turn] = block.Ratio;
                        kept[turn] = (block.WorkMs, block.MachineMs);
                    }
                }
            uint worst = 1;
            for (uint turn = 2; turn <= Turns; turn++)
                if (least[turn] > least[worst]) worst = turn;
            string cost = $"{kept[worst].Ms:0.0} ms with the machine loop at {kept[worst].Loop:0.00} ms "
                + $"({least[worst]:0.0} of it a turn; an idle box gives about 1.5, the limit {TurnPerMachineMs})";
            TestContext.Out.WriteLine(
                $"B523 review default profile, 8 enemies, 41 commands: worst resume {worstSteps} steps of "
                + $"{ModBudget.FreeSteps}, worst whole turn {cost}; per turn the pick, then the steps of each resume:"
                + report);
            Assert.That(worstSteps, Is.LessThan(ModBudget.FreeSteps),
                "no resume of a turn passes the free step floor, where a loaded machine can stop the mod for time"
                + " (per turn the pick, then the steps of each resume:" + report + ")");
            Assert.That(least[worst], Is.LessThan(TurnPerMachineMs),
                "the whole of the default profile's worst turn (turn " + worst + "): " + cost);
        }

        // ---- B523 post-land (FIX-POSTLAND): the worst profile's resumes, measured one by one -----------------
        // After the hand merge into ffxu-dev (ea4b40030) the lane's B523WorstProfile... test stopped the mod for
        // its 4 ms budget on a loaded box and took 138 ms alone. Measured per resume (red first): the first
        // resume of turn 1 was 20,501 steps / 4.09 ms -- the decide's gathering (enemy/command facts, the
        // chest scan, the auto-revive routine) sharing one resume with the walk's first slice of 3 -- while
        // every later slice was 3,496 steps. Better than 1 in 40 resumes over, and turn 2 was 17,573, so the
        // stop is a coin toss under load, not a new cost: nothing in the host diff since the merge base
        // (ModBudget, charges, BeginHost credits) touches a step count, and the Lua is the lane's own landed
        // code. The fix yields before the gathering in release_turn, slices the gathering itself at pause
        // checkpoints inside decide_inner, caches the chest-guard scan, and stops find_command rescanning
        // the whole catalog on a miss the turn's maps already answer. This test pins the worst resume,
        // over two turns, under the free step floor.

        [Test]
        public void B523PostlandWorstProfileResumesAreMeasured()
        {
            var services = new Sab2Services();
            var host = SabHostOn(services, Path.Combine(_dir, "b523-postland-data"));
            var mod = host.Find(Sab);
            var text = new StringBuilder();
            for (int i = 1; i <= 120; i++)
                text.Append("on never").Append(i).Append(" | any | turn == 999 + enemy_weak:fire + cmd_available:Imaginary | cmd:Imaginary | first\n");
            SabWriteProfile("worst", text.ToString());
            SabOpenManager(host);
            SabSelect(host, "profiles", "worst");
            Sab2Seed(false,
                (20, "Malboro", 5000), (21, "Demonolith", 4000), (22, "Qactuar", 300), (23, "Qactuar", 300),
                (24, "Qactuar", 300), (25, "Dingo", 150), (26, "Condor", 120), (27, "Vouivre", 260));
            for (int i = 0; i < 8; i++) Sab2Enemy(services, 20 + i, "x");
            var cmds = new List<(int, int, string, bool, byte, int)> { C(0x3000, 0, "Attack", damaging: true) };
            for (int i = 1; i < 40; i++) cmds.Add(C(0x3100 + i, 0, "Command" + i, damaging: true));
            var report = new StringBuilder();
            double worstMs = 0;
            long worstSteps = 0;
            for (uint turn = 1; turn <= 2; turn++)
            {
                services.FullTurn(turn, 0, cmds.ToArray());
                var clock = Stopwatch.StartNew();
                host.FireAutoBattleTurn(turn, 0);
                var steps = new List<long> { mod.BudgetSteps };
                var millis = new List<double> { 0 };
                long last = clock.ElapsedTicks;
                for (int i = 0; i < 400 && host.TasksRunning > 0; i++)
                {
                    host.ResumeTasks();
                    steps.Add(mod.BudgetSteps);
                    long now = clock.ElapsedTicks;
                    millis.Add((now - last) * 1000.0 / Stopwatch.Frequency);
                    last = now;
                }
                clock.Stop();
                for (int i = 0; i < steps.Count; i++)
                {
                    worstSteps = Math.Max(worstSteps, steps[i]);
                    worstMs = Math.Max(worstMs, millis[i]);
                }
                TestContext.Out.WriteLine(
                    $"B523 postland turn {turn}: {clock.Elapsed.TotalMilliseconds:0.0} ms, running={mod.Running} "
                    + $"budgetStop={mod.StoppedForBudget} error='{mod.Error}' subs={services.Subs.Count} resumes=["
                    + string.Join(", ", steps.ConvertAll(s => s.ToString())) + "] millis=["
                    + string.Join(", ", millis.ConvertAll(m => m.ToString("0.00"))) + "]");
                report.Append(clock.Elapsed.TotalMilliseconds.ToString("0.0")).Append(' ');
                if (!mod.Running) break;
            }
            TestContext.Out.WriteLine(
                $"B523 postland worst resume {worstSteps} steps of {ModBudget.FreeSteps}, worst resume ms {worstMs:0.00} (turn totals {report})");
            Assert.That(mod.Running, Is.True, "the mod survives the worst profile's turns: " + mod.Error);
            Assert.That(mod.StoppedForBudget, Is.False, "no resume of the worst profile's turn stops the mod for its budget");
            Assert.That(worstSteps, Is.LessThan(ModBudget.FreeSteps),
                "no resume passes the free step floor, where a loaded machine can stop the mod for its 4 ms (worst "
                + worstSteps + " steps, worst resume " + worstMs.ToString("0.00") + " ms)");
        }
    }
}
