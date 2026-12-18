// FFXU (lane B544, autobattle-editor-followups): Smarter Autobattle's rules walked through the index by character
// (lib/ruleindex.lua) against the scan it replaces. On random profiles of a fixed seed the decision is the scan's,
// field for field, through the edits a player makes in the editor; whose rules a turn walks; the chest guard's
// answer; the rule that decided, by its id; what the index saves on a long profile; and the bundled mod's own turns.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using FFXU.Modding;
using FFXU.Runtime.UI.Battle;
using MoonSharp.Interpreter;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        private const string RuleIndexMod = "z-ruleindex";

        /// <summary>The native side of an auto-battle turn for the bundled mod, as the game gives it, and what the
        /// mod submits for it (the B464 tests' services count the submits; these also keep what each one was).</summary>
        private sealed class B544TurnServices : Services, IModAutoBattle
        {
            public readonly AutoBattleState AbState = new AutoBattleState { InBattle = true, AutoBattle = true };
            public readonly List<int> Modes = new List<int>();

            public void Turn(uint seq, int actor)
            {
                AbState.Update++;
                AbState.TurnSeq = seq;
                AbState.Actor = actor;
                AbState.InBattle = true;
                AbState.AutoBattle = true;
                AbState.OverrideActive = true;
                AbState.TurnReady = true;
                AbState.InFlight = false;
            }

            public AutoBattleState ReadAutoBattleState() => AbState;
            public string ResolveCommandName(int id) => "";
            public bool SetAutoBattleOverride(bool on) => true;
            public bool SubmitAutoBattle(uint turnSeq, int actor, int mode, int parentId, int cmdId, int targetActor)
            {
                if (!AbState.TurnReady || AbState.TurnSeq != turnSeq) return false;
                AbState.TurnReady = false;
                Modes.Add(mode);
                return true;
            }
            public void AutoBattleOwnerChanged() { }
            public bool SetAutoBattleHold(bool on) => true;
        }

        /// <summary>A throwaway mod with the bundled rules engine, its index and the harness that drives them: every
        /// lib/*.lua as it ships, so one the rules come to require is there too.</summary>
        private ModHost RuleIndexHost()
        {
            string lib = Path.Combine(Application.streamingAssetsPath, "mods", "smart-autobattle", "lib");
            string folder = Path.Combine(_dir, RuleIndexMod, "lib");
            Directory.CreateDirectory(folder);
            foreach (string file in Directory.GetFiles(lib, "*.lua"))
                File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
            Write(RuleIndexMod, RuleIndexHarness, Toml(RuleIndexMod, 48));
            var host = Load();
            var mod = host.Find(RuleIndexMod);
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);
            return host;
        }

        /// <summary>Lets the harness's task run to its end, a resume a call, as the game's frames would; says how many
        /// resumes it took and the steps of all of them, and of the longest.</summary>
        private static (int resumes, long steps, long most) RuleIndexRun(ModHost host)
        {
            var mod = host.Find(RuleIndexMod);
            long steps = 0, most = 0;
            int resumes;
            for (resumes = 0; resumes < 400000 && host.TasksRunning > 0; resumes++)
            {
                host.ResumeTasks();
                Assert.That(mod.Running, Is.True, "the harness must not cost its mod its budget (resume " + resumes
                    + ", the longest so far " + most + " steps): " + mod.Error);
                steps += mod.BudgetSteps;
                most = Math.Max(most, mod.BudgetSteps);
            }
            Assert.That(host.TasksRunning, Is.EqualTo(0), "the harness ends");
            return (resumes, steps, most);
        }

        /// <summary>The value of <paramref name="name"/> in a line of the harness's <c>name=value</c> fields.</summary>
        private static string B544Field(string line, string name)
        {
            int at = line.IndexOf(" " + name + "=", StringComparison.Ordinal); // a field whole: never the tail of a longer name
            Assert.That(at, Is.GreaterThanOrEqualTo(0), line + " says " + name);
            at++;
            int end = line.IndexOf(' ', at);
            return line.Substring(at + name.Length + 1, (end < 0 ? line.Length : end) - at - name.Length - 1);
        }

        /// <summary>Gives the game's turn to the mod and lets its task run as the game's frames would, one resume a
        /// call: how many calls it took, the steps of all of them and of the longest.</summary>
        private static (int calls, long steps, long most) B544Turn(ModHost host, B544TurnServices services, uint seq, int actor)
        {
            int before = services.Modes.Count;
            services.Turn(seq, actor);
            host.FireAutoBattleTurn(seq, actor);
            var mod = host.Find(Sab);
            long steps = mod.BudgetSteps, most = 0;
            int calls;
            for (calls = 0; calls < 400 && host.TasksRunning > 0; calls++)
            {
                host.ResumeTasks();
                steps += mod.BudgetSteps;
                most = Math.Max(most, mod.BudgetSteps);
            }
            Assert.That(host.TasksRunning, Is.EqualTo(0), "the turn's task ends: a few frames of slices, never a loop");
            Assert.That(mod.Running, Is.True, "turn " + seq + " (actor " + actor + "): " + mod.Error);
            Assert.That(services.Modes.Count, Is.EqualTo(before + 1), "the turn " + seq + " is taken once (" + calls + " resumes)");
            return (calls, steps, most);
        }

        // ---- (d) of the brief: the rules indexed by character ----------------------------------------------------------------

        // The brief's test: on random profiles of a fixed seed the decision through the index is the scan's, field for
        // field. A throwaway mod holds the bundled rules engine with its index and a harness that drives both: 120
        // profiles of 0 to 130 rules, 12 turns each, each turn on a random battle state; between the turns the profile
        // is edited the way the editor and the quick list edit it (a rule turned off, given another character, moved,
        // deleted, one added), some of it without the announcement the app makes, and before half the turns a walk to
        // the end makes the index ready. The scan is the same decide on a copy of the profile that was never announced. A walk
        // in ten is told to stop at its walk's first ask (the asks before the walk, the gathering's since lane B523's
        // post-land fix, go on): the scan stops three positions in, the index three of the rules it looks at, so the
        // index may decide where the scan was stopped; the scan allowed to go on decides the same there.
        // The smallest event budget there is: any call that runs the free step count of its own work is stopped,
        // whatever the machine's speed, so a resume that grew with the profile would fail this test.
        [Test]
        public void B544TheIndexedTurnDecidesWhatTheScanDoes()
        {
            var host = RuleIndexHost();
            (int resumes, long steps, long most) run = default;
            WithTinyEventBudget(() =>
            {
                host.CallModForTest(host.Find(RuleIndexMod), "z544_run", null);
                run = RuleIndexRun(host);
            });
            var lines = _services.Logs(RuleIndexMod);
            foreach (string line in lines) TestContext.Out.WriteLine("rule index: " + line);
            string done = lines.FirstOrDefault(l => l.StartsWith("DONE ", StringComparison.Ordinal));
            Assert.That(done, Is.Not.Null, "the walk ran to its end: " + string.Join(" | ", lines));
            Assert.That(B544Field(done, "mismatches"), Is.EqualTo("0"),
                string.Join("\n", lines.Where(l => l.StartsWith("MISMATCH", StringComparison.Ordinal))));
            Assert.That(B544Field(done, "turns"), Is.EqualTo("1440"), "120 profiles of 12 turns, edited between them");
            int Kind(string name) => int.Parse(B544Field(done, name));
            Assert.That(Kind("unindexed"), Is.EqualTo(0), "the compared table was announced before every turn");
            Assert.That(Kind("serial"), Is.GreaterThanOrEqualTo(100), "the profile's text was compared, as the joins wrote it and as string.format writes it");
            Assert.That(Kind("serial_bad"), Is.EqualTo(0), string.Join("\n", lines.Where(l => l.Contains("SERIAL "))));
            Assert.That(Kind("indexed"), Is.GreaterThan(0), "turns with every rule of the profile written down");
            Assert.That(Kind("scanbuild"), Is.GreaterThan(0), "turns with some of them written down");
            Assert.That(Kind("stopped"), Is.GreaterThan(0), "some walks were stopped at their first ask");
            Assert.That(Kind("early"), Is.GreaterThan(0), "the index decided within its first slice where the scan was stopped at its "
                + "first ask, and what the scan allowed to go on decided");
            Assert.That(Kind("defends"), Is.GreaterThan(0));
            Assert.That(Kind("commands"), Is.GreaterThan(0));
            Assert.That(Kind("swaps"), Is.GreaterThan(0));
            Assert.That(Kind("fallbacks"), Is.GreaterThan(0));
            Assert.That(Kind("with_skips"), Is.GreaterThan(0), "the lines kept for why rules were passed over");
            Assert.That(Kind("chest"), Is.GreaterThan(0), "a chest guard's own decision");
            Assert.That(Kind("index_pauses"), Is.LessThan(Kind("scan_pauses")), "the indexed walk is the shorter");
            Assert.That(run.most, Is.LessThan(ModBudget.FreeSteps), "no resume of the harness runs near the free step count");
            TestContext.Out.WriteLine("the random walk: " + run.resumes + " resumes, " + run.steps + " steps, the longest " + run.most);
        }

        // What the index saves on a long profile. 119 rules as the editor writes them, one member's or "any"'s in turn,
        // the last one deciding every turn: the scan looks at all of them on every turn, the walk with the index at
        // the first (which writes the index) and after that at the actor's own and the "any" ones only: 31 of the 119
        // here, each with a when to parse. What a turn costs before and after its walk is the floor: the same 56 turns
        // on the last rule alone (the gathering is the same for both walks, and it grew in lane B523). Over the floor
        // the walk with the index takes under three quarters of the scan's steps and under a third of its resumes: a
        // rule that is passed over is cheap to look at since lane B523's review, so on a profile where a quarter of the
        // rules are every actor's the saving is mostly resumes. A member with no rule of their own is the next test's.
        [Test]
        public void B544ALongProfilesTurnWalksOnlyTheActorsOwnRules()
        {
            var host = RuleIndexHost();
            var mod = host.Find(RuleIndexMod);
            (int resumes, long steps, long most) scan = default, index = default, floor = default;
            WithTinyEventBudget(() =>
            {
                host.CallModForTest(mod, "z544_bench", DynValue.NewString("floor"));
                floor = RuleIndexRun(host);
                host.CallModForTest(mod, "z544_bench", DynValue.NewString("scan"));
                scan = RuleIndexRun(host);
                host.CallModForTest(mod, "z544_bench", DynValue.NewString("index"));
                index = RuleIndexRun(host);
            });
            var all = _services.Logs(RuleIndexMod);
            foreach (string line in all) TestContext.Out.WriteLine("rule index: " + line);
            var lines = all.Where(l => l.StartsWith("BENCH ", StringComparison.Ordinal)).ToList();
            Assert.That(lines, Has.Count.EqualTo(3), string.Join(" | ", all));
            Assert.That(B544Field(lines[1], "decided"), Is.EqualTo("56"), "the scan took every turn on the last rule");
            Assert.That(B544Field(lines[2], "decided"), Is.EqualTo("56"), "and so does the index");
            Assert.That(B544Field(lines[0], "decided"), Is.EqualTo("56"), "and the floor on its one rule");
            long scanWalk = scan.steps - floor.steps, indexWalk = index.steps - floor.steps;
            int scanStops = scan.resumes - floor.resumes, indexStops = index.resumes - floor.resumes;
            TestContext.Out.WriteLine("119 rules (104 one member's, 15 any), 56 turns, a slice of " + B544Field(lines[1], "slice")
                + ": the scan " + scan.steps + " steps in " + scan.resumes + " resumes (the longest " + scan.most + "), the index "
                + index.steps + " in " + index.resumes + " (the longest " + index.most + "), a turn's fixed work " + floor.steps
                + " steps in " + floor.resumes + " resumes");
            Assert.That(scanWalk, Is.GreaterThan(0), "the scan's walk costs steps over the floor (" + scan.steps + " against "
                + floor.steps + ")");
            Assert.That(scanStops, Is.GreaterThan(0), "and resumes (" + scan.resumes + " against " + floor.resumes + ")");
            Assert.That(indexWalk, Is.GreaterThan(0), "the indexed walk still looks at the actor's own rules and the any ones ("
                + indexWalk + " steps over the floor)");
            Assert.That(indexWalk * 4, Is.LessThan(scanWalk * 3), "after its first turn the walk looks at the actor's own rules and the any ones only: "
                + indexWalk + " steps against " + scanWalk + ", over the floor's " + floor.steps);
            Assert.That(indexStops * 3, Is.LessThan(scanStops), "and under a third of the walk's resumes: " + indexStops
                + " against " + scanStops);
            Assert.That(index.most, Is.LessThan(ModBudget.FreeSteps), "no resume of it runs near the free step count");
        }

        // The bundled mod's own turns go through the index: main.lua hands it to the rules and announces every change
        // of them. A profile of 119 rules, one member's. The first turn after the profile is picked is the scan it
        // always was (every rule looked at, a slice a resume; it writes the index as it passes); the turn after, on
        // the ready index, walks nothing of the profile when none of it is the actor's. The edits the editor and the
        // panel's quick list make are announced, so the turn after each is the scan's answer again, and writes the
        // index again. All under the smallest event budget there is.
        // Resumes are read against a turn's fixed ones (lane B523's post-land fix gave the gathering a resume of its
        // own, and asks between its scans): the scan adds a resume a rule it looks at; a turn that finds its rule on
        // the first, or walks a ready index, adds none. Wakka's turn, found on the first rule, is the measure.
        [Test]
        public void B544TheAppsTurnsWalkOnlyTheActorsOwnRules()
        {
            var services = new B544TurnServices();
            var host = SabHostOn(services, Path.Combine(_dir, "b544-app-data"));
            var text = new StringBuilder("on first | kimahri | always | defend | default\n");
            for (int i = 2; i <= 119; i++) text.Append("on r").Append(i).Append(" | rikku | always | defend | default\n");
            SabWriteProfile("b544", text.ToString());
            SabOpenStack(host); // its manager, opened after the file was written, lists the profile
            SabSelect(host, "profiles", "b544");

            (int calls, long steps, long most) first = default, second = default, third = default, wakka = default, again = default;
            WithTinyEventBudget(() =>
            {
                // Auron has no rule: the first turn scans all 119, and reaches their end
                first = B544Turn(host, services, 1, 2);
                Assert.That(services.Modes, Is.EqualTo(new[] { AutoBattleState.ModeFallback }), "the vanilla fallback: " + host.Find(Sab).Error);
                // the next turn walks the ready index: no rule at all is the actor's or any's
                second = B544Turn(host, services, 2, 2);
                Assert.That(services.Modes[1], Is.EqualTo(AutoBattleState.ModeFallback));
                // Kimahri decides on the first rule, Rikku on the second
                B544Turn(host, services, 3, 3);
                B544Turn(host, services, 4, 6);
                Assert.That(services.Modes[2], Is.EqualTo(AutoBattleState.ModeDefend));
                Assert.That(services.Modes[3], Is.EqualTo(AutoBattleState.ModeDefend));
            });
            Assert.That(host.Find(Sab).StoppedForBudget, Is.False, "nor the mod was stopped for its budget");
            Assert.That(first.most, Is.LessThan(ModBudget.FreeSteps), "no resume of the scan runs near the free step count");
            Assert.That(second.steps * 2, Is.LessThan(first.steps), "and under half the scan's work (" + second.steps
                + " steps against " + first.steps + ")");

            // the first rule is given to Wakka in the editor (its character cycles on: kimahri, wakka): announced
            var editor = B544Window(host, "editor");
            host.Click(editor, ItemIndex(editor, "rules"), 1);
            SabSettle(host); // the row's click draws the editor again, a slice a resume
            editor = B544Window(host, "editor");
            Assert.That(editor.Items[ItemIndex(editor, "f-character")].Text, Is.EqualTo("Character: kimahri"), "the first rule is selected");
            B544Click(host, editor, ItemIndex(editor, "f-character"), 0, "a rule's character is changed on 119 rules");
            SabSettle(host);
            var modNow = host.Find(Sab);
            string saved = B544RuleLines(host, "b544", l => l.Length > 0 && l[0].Contains("| wakka ")).FirstOrDefault() ?? "(no file)";
            Assert.That(saved, Does.Contain("| wakka "), "the first rule is Wakka's now (running " + modNow.Running + ", budget "
                + modNow.StoppedForBudget + ", error " + modNow.Error + "; title " + EditorText(null) + "; button "
                + EditorText("f-character") + "; toasts " + string.Join(" | ", SabToasts()) + "; errors " + SabErrors() + ")");
            WithTinyEventBudget(() =>
            {
                // Wakka's turn finds it at once (a scan that ends on the first rule): the turn's fixed resumes
                wakka = B544Turn(host, services, 5, 4);
                Assert.That(services.Modes[4], Is.EqualTo(AutoBattleState.ModeDefend), "Wakka's turn takes the rule");
                // Kimahri has no rule any more: the walk passes them all and writes the index as it passes
                third = B544Turn(host, services, 6, 3);
                Assert.That(services.Modes[5], Is.EqualTo(AutoBattleState.ModeFallback));
            });
            Assert.That(third.most, Is.LessThan(ModBudget.FreeSteps), "no resume of that scan runs near the free step count");
            WithTinyEventBudget(() =>
            {
                // and Auron's next turn is short again
                again = B544Turn(host, services, 7, 2);
                Assert.That(services.Modes[6], Is.EqualTo(AutoBattleState.ModeFallback));
            });

            // the turn's fixed resumes: Wakka's turn looks at one rule and decides on it, so its walk asks nothing
            int fixedResumes = wakka.calls;
            Assert.That(fixedResumes, Is.LessThan(16), "a turn's fixed resumes are a handful (the gathering, the tail, the panel): "
                + fixedResumes);
            Assert.That(first.calls, Is.GreaterThanOrEqualTo(fixedResumes + 100), "the first turn is the scan: a resume a rule looked at ("
                + first.calls + " resumes, the longest " + first.most + " steps)");
            Assert.That(second.calls, Is.LessThanOrEqualTo(fixedResumes), "the turn after is the turn's fixed resumes only, as nothing of the profile is looked at ("
                + second.calls + " against " + fixedResumes + ")");
            Assert.That(third.calls, Is.GreaterThanOrEqualTo(fixedResumes + 100), "the turn after the edit is the scan again, a resume a rule looked at ("
                + third.calls + " resumes)");
            Assert.That(again.calls, Is.LessThanOrEqualTo(fixedResumes), "the index is ready again: " + again.calls
                + " resumes against a turn's " + fixedResumes);
            Assert.That(again.steps * 2, Is.LessThan(third.steps), "and the turn is under half of that scan's work (" + again.steps
                + " steps against " + third.steps + ")");
            TestContext.Out.WriteLine("Auron's turns on 119 rules that are not his: the first (the scan) " + first.calls + " resumes, "
                + first.steps + " steps, the longest " + first.most + "; the second (the index) " + second.calls + " resumes, "
                + second.steps + " steps, the longest " + second.most + "; a turn's fixed resumes, as Wakka's found on the first rule: "
                + fixedResumes + "; the third (the scan after the edit) " + third.calls + " resumes, " + third.steps
                + " steps; the fourth (the index) " + again.calls + " resumes, " + again.steps + " steps");

            // the rule is turned off from the battle panel's quick list: announced, and asked live by the next walk
            var panel = B544Window(host, "panel");
            Assert.That(SabQuickList(), Is.GreaterThanOrEqualTo(0), "the panel lists its quick rules");
            B544Click(host, panel, SabQuickList(), 1, "a rule is turned off from the quick list on 119 rules");
            SabSettle(host);
            Assert.That(B544RuleLines(host, "b544", l => l.Length > 0 && l[0].StartsWith("off ", StringComparison.Ordinal)).FirstOrDefault(),
                Does.StartWith("off "), "the first rule is off");
            WithTinyEventBudget(() =>
            {
                B544Turn(host, services, 8, 4);
                Assert.That(services.Modes[7], Is.EqualTo(AutoBattleState.ModeFallback), "an off rule is passed over");
            });
            // turned on again, then moved down: wherever it stands, it is Wakka's, and nobody else's
            panel = B544Window(host, "panel");
            Assert.That(SabQuickList(), Is.GreaterThanOrEqualTo(0), "the panel lists its quick rules");
            B544Click(host, panel, SabQuickList(), 1, "a rule is turned on from the quick list on 119 rules");
            SabSettle(host);
            editor = B544Window(host, "editor");
            host.Click(editor, ItemIndex(editor, "rules"), 1);
            SabSettle(host);
            editor = B544Window(host, "editor");
            B544Click(host, editor, ItemIndex(editor, "r-down"), 0, "a rule is moved down on 119 rules");
            SabSettle(host);
            string[] on = B544RuleLines(host, "b544", l => l.Length == 119 && l[1].Contains("| wakka "))
                .Where(l => l.StartsWith("on ", StringComparison.Ordinal)).ToArray();
            Assert.That(on, Has.Length.EqualTo(119));
            Assert.That(on[1], Does.Contain("| wakka "), "the rule is the second now: " + on[1]);
            WithTinyEventBudget(() =>
            {
                B544Turn(host, services, 9, 4);
                B544Turn(host, services, 10, 2);
                Assert.That(services.Modes[8], Is.EqualTo(AutoBattleState.ModeDefend), "wherever it stands, it is Wakka's");
                Assert.That(services.Modes[9], Is.EqualTo(AutoBattleState.ModeFallback), "and still nobody else's but Rikku's");
            });
            Assert.That(host.Find(Sab).Running, Is.True);
            Assert.That(host.Find(Sab).StoppedForBudget, Is.False);
            Assert.That(SabErrors(), Is.Empty);
        }

        /// <summary>Clicks, and holds the click to less work than <see cref="ModBudget.FreeSteps"/>: a call under that is
        /// never stopped for its time, however loaded the machine is, and a call over it is held to its 4 ms. A click
        /// that changes one rule of a long profile saves the whole profile in the click (lane B544: on 119 rules the
        /// save was at that edge, and the host stopped the mod for it on a loaded machine).</summary>
        private long B544Click(ModHost host, ModWindow w, int index, int row, string what)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            host.Click(w, index, row);
            watch.Stop();
            var mod = host.Find(Sab);
            var budget = mod.GetType().GetField("Budget", System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)?.GetValue(mod) as ModBudget;
            Assert.That(budget, Is.Not.Null, "the mod's budget, for the click's work");
            Assert.That(mod.Running, Is.True, what + ": the mod runs on (the click did " + budget.Steps + " steps in "
                + watch.Elapsed.TotalMilliseconds.ToString("0.00") + " ms; error " + mod.Error + "; toasts "
                + string.Join(" | ", SabToasts()) + "; errors " + SabErrors() + ")");
            Assert.That(budget.Steps, Is.GreaterThan(0).And.LessThan(ModBudget.FreeSteps), what + ": the click did "
                + budget.Steps + " steps; a call of " + ModBudget.FreeSteps + " steps or more is held to its "
                + budget.BudgetMs.ToString("0.##") + " ms, and a loaded machine takes it over, which stops the mod");
            TestContext.Out.WriteLine(what + ": " + budget.Steps + " steps, " + watch.Elapsed.TotalMilliseconds.ToString("0.00")
                + " ms in the click (the free step count is " + ModBudget.FreeSteps + ")");
            return budget.Steps;
        }

        /// <summary>The profile <paramref name="profile"/>'s rule lines (those that start "on " or "off "; its file
        /// begins with a comment line) once <paramref name="ok"/> holds for them. The app saves a profile a moment
        /// after a change, not in the click's own slice, and later on a loaded machine: the mod's tasks are let run
        /// while this waits (a few seconds at most).</summary>
        private string[] B544RuleLines(ModHost host, string profile, Func<string[], bool> ok)
        {
            string[] lines = B544RuleLinesOf(profile);
            for (int i = 0; i < 300 && !ok(lines); i++)
            {
                for (int r = 0; r < 50 && host.TasksRunning > 0; r++) host.ResumeTasks();
                System.Threading.Thread.Sleep(10);
                lines = B544RuleLinesOf(profile);
            }
            return lines;
        }

        private string[] B544RuleLinesOf(string profile)
        {
            string file = ProfileFile(profile);
            return File.Exists(file) ? File.ReadAllLines(file).Where(B544IsRule).ToArray() : new string[0];
        }

        private static bool B544IsRule(string line)
            => line.StartsWith("on ", StringComparison.Ordinal) || line.StartsWith("off ", StringComparison.Ordinal);

        /// <summary>The mod's window <paramref name="id"/> once it is open. The app draws what a click asked for a
        /// slice a frame, slower on a loaded machine: this lets its tasks run and waits for the window (a few seconds
        /// at most), and says what is the matter when it does not come.</summary>
        private ModWindow B544Window(ModHost host, string id)
        {
            for (int i = 0; i < 300 && SabWindow(id) == null; i++)
            {
                for (int r = 0; r < 50 && host.TasksRunning > 0; r++) host.ResumeTasks();
                System.Threading.Thread.Sleep(10);
            }
            var w = SabWindow(id);
            var mod = host.Find(Sab);
            Assert.That(w, Is.Not.Null, "the " + id + " window is open (mod running " + mod.Running + ", stopped for budget "
                + mod.StoppedForBudget + ", error " + mod.Error + "; windows: " + string.Join(", ", mod.OpenWindows.Select(x => x.Id))
                + "; errors " + SabErrors() + ")");
            Assert.That(host.TasksRunning, Is.EqualTo(0), "the mod's tasks ended");
            return w;
        }

        private string EditorText(string id)
        {
            var w = SabWindow("editor");
            if (w == null) return "(no editor window)";
            if (id == null) return w.Title;
            int i = ItemIndex(w, id);
            return i < 0 ? "(no " + id + " button)" : w.Items[i].Text;
        }

        private const string RuleIndexHarness = @"-- Lane B544 (ModdingB544RuleIndexTests): the bundled rules engine with its index by character against the scan it
-- replaces, on random profiles of a fixed seed. z544_run walks them in a task (the host resumes it); z544_bench walks
-- one long profile the one way or the other, so the host can count the steps of each.
local Rules = require('lib.rules')
local Index = require('lib.ruleindex')
Rules.use_index(Index)

local SLICE = Rules.DECIDE_A_SLICE
local s = 544 -- the seed (Park-Miller: exact in doubles), so every run walks the same profiles
local function rnd(n)
  s = (s * 16807) % 2147483647
  return s % n
end
local function pick(list) return list[rnd(#list) + 1] end
local function unmark(v) if v == false then return nil end return v end
local function say(text) ffxu.log(text) end
local complained = 0
-- the first few mismatches (a mod may log 50 lines a second, and the tests' clock stands still)
local function complain(text)
  complained = complained + 1
  if complained <= 8 then ffxu.log(text) end
end

-- false stands for nil (a list cannot hold it)
local CHARS = { 'tidus', 'yuna', 'auron', 'kimahri', 'wakka', 'lulu', 'rikku', '0', '1', '2', '3', '4', '5', '6',
  'any', '*', '', 'ANY', 'Tidus', 'Rikku', 'zidane', '7', '17', '99', '-1', '3.0', ' kimahri', 'valefor', '8', false, true }
-- Every actor has an index (a party member's, or one the game does not have): a turn of the app's always does,
-- and lib/std.lua notes what a member can do under that index (lane B523).
local ACTORS = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 99, -1 }
local TERMS = { 'always', 'true', 'turn >= 2', 'turn == 3', 'turn < 5', 'turn > 1', 'turn <= 4', 'chest_stealable',
  'chest_needs_thief', 'chest_last_fiend', 'enemy_flying', 'enemy_armored', 'enemy_stealable', 'enemy_weak:fire',
  'enemy_weak:ice', 'enemy_hp_below:50', 'enemy_hp_below:90', 'ally_hp_below:40', 'ally_hp_below:100',
  'cmd_available:Attack', 'cmd_available:steal', 'CMD_AVAILABLE:Mug', 'nosuchterm', 'turn >= 9' }
local ACTIONS = { 'defend', 'fallback', 'cmd:Attack', 'cmd:Fire', 'cmd:Steal', 'cmd:Mug', 'cmd:Nope', 'steal_chest',
  'steal_prefer_mug', 'swap:thief', 'DEFEND', 'cmd:Cure', 'cmd:Dark Attack' }
local TARGETS = { 'default', 'first', 'flyer', 'armored', 'stealable', 'lowest_hp', 'ally_lowest_hp', 'weak:fire',
  'enemy:zau', 'chest', false }
local NAMES = { 'Zaurus', 'Dingo', 'Condor', 'Water Flan' }

local function gen_when()
  local parts = {}
  for k = 1, rnd(3) + 1 do parts[k] = TERMS[rnd(#TERMS) + 1] end
  return table.concat(parts, '+')
end

local function gen_rule(i, n)
  local action = ACTIONS[rnd(#ACTIONS) + 1]
  -- only a rule that never carries its id into a decision may have one the game could not join to ':'
  local simple = action == 'defend' or action == 'fallback' or action == 'DEFEND' or action == 'swap:thief'
  local id, k = 'r' .. i, rnd(24)
  if k == 0 and simple then id = nil
  elseif k == 1 and simple then id = i
  elseif k == 2 then id = ''
  elseif k < 5 and n > 1 then id = 'r' .. (rnd(n) + 1) -- may be another rule's id
  end
  return {
    id = id,
    enabled = rnd(5) > 0,
    character = unmark(pick(CHARS)),
    when = rnd(12) == 0 and '' or gen_when(),
    action = action,
    target = unmark(pick(TARGETS)),
  }
end

local function copy_rules(rules)
  local out = {}
  for i = 1, #rules do
    local r = rules[i]
    out[i] = { id = r.id, enabled = r.enabled, character = r.character, when = r.when, action = r.action, target = r.target }
  end
  return out
end

local function same(a, b)
  if a == b then return true end
  if type(a) ~= 'table' or type(b) ~= 'table' then return false, tostring(a) .. ' vs ' .. tostring(b) end
  for k, v in pairs(a) do
    local ok, why = same(v, b[k])
    if not ok then return false, tostring(k) .. '.' .. tostring(why) end
  end
  for k in pairs(b) do
    if a[k] == nil then return false, 'only the index has ' .. tostring(k) end
  end
  return true
end

local function gen_battle()
  local enemies, state_enemies, commands, reserve, battlers = {}, {}, {}, {}, {}
  local n = rnd(4) + 1
  local chest_at = rnd(3) == 0 and (rnd(n) + 1) or nil
  for e = 1, n do
    local idx, chest = 20 + e, e == chest_at
    enemies[e] = { index = idx, monster_id = chest and 0x10d3 or 0x1000 + e, flying = rnd(3) == 0,
      armored = rnd(3) == 0, stealable = rnd(3) == 0, steal_count = rnd(2), weak = pick({ 0, 1, 2, 4, 8, 16, 5 }) }
    state_enemies[e] = { index = idx, name = chest and 'Treasure Chest' or NAMES[rnd(#NAMES) + 1], dead = rnd(8) == 0,
      hp = rnd(400), max_hp = 400, raw_hp = rnd(8) == 0 and 0 or 300, raw_max_hp = 400, revealed = rnd(2) == 0 }
  end
  if rnd(10) > 0 then
    commands[#commands + 1] = { id = 0x3000, name = 'Attack', usable = rnd(8) > 0, is_damaging = true, power = 16, formula = 1, parent_id = 0 }
  end
  if rnd(3) == 0 then
    commands[#commands + 1] = { id = 0x3040, name = 'Fire', usable = true, is_damaging = true, is_multi = true, power = 16, formula = 3, parent_id = 0x30 }
  end
  if rnd(2) == 0 then
    commands[#commands + 1] = { id = 0x3060, name = 'Steal', usable = rnd(6) > 0, is_steal = true, parent_id = 0x30 }
  end
  if rnd(3) == 0 then
    commands[#commands + 1] = { id = 0x3061, name = 'Mug', usable = true, is_steal = true, is_damaging = true, power = 10, formula = 1, parent_id = 0x30 }
  end
  if rnd(3) == 0 then
    commands[#commands + 1] = { id = 0x3070, name = 'Cure', usable = true, is_heal = true, power = 16, formula = 3, parent_id = 0x30 }
  end
  if rnd(4) == 0 then
    commands[#commands + 1] = { id = 0x3080, name = 'Dark Attack', usable = true, is_damaging = true, power = 10, formula = 1, parent_id = 0x30 }
  end
  if rnd(2) == 0 then
    reserve[#reserve + 1] = { index = 6, can_act = rnd(4) > 0, dead = rnd(6) == 0, stone = false, can_steal = rnd(2) == 0, can_mug = rnd(2) == 0 }
  end
  if rnd(2) == 0 then
    reserve[#reserve + 1] = { index = 5, can_act = true, dead = rnd(5) == 0, stone = false, can_steal = rnd(3) == 0, can_mug = false }
  end
  for a = 0, 6 do
    battlers[#battlers + 1] = { index = a, enemy = false, dead = rnd(5) == 0, hp = rnd(600), max_hp = 600 }
  end
  return { enemies = enemies, state_enemies = state_enemies, commands = commands, reserve = reserve, battlers = battlers }
end

-- the same change on both tables; says what was done. <announce> is false for the ones the index reads by itself
-- (a rule turned off, or the profile longer or shorter): the turn after must still be the scan's.
local function mutate(a, b)
  local n = #a
  local kind = rnd(6)
  if kind <= 1 and n > 0 then
    local i = rnd(n) + 1
    a[i].enabled = not a[i].enabled
    b[i].enabled = a[i].enabled
    return 'toggle', rnd(2) == 0 -- off or on: the rules ask it live
  elseif kind == 2 and n > 0 then
    local i = rnd(n) + 1
    a[i].character = unmark(pick(CHARS))
    b[i].character = a[i].character
    return 'character', true
  elseif kind == 3 and n > 1 then
    local i, j = rnd(n) + 1, rnd(n) + 1
    a[i], a[j] = a[j], a[i]
    b[i], b[j] = b[j], b[i]
    return 'move', true
  elseif kind == 4 and n > 0 then
    local i = rnd(n) + 1
    table.remove(a, i)
    table.remove(b, i)
    return 'delete', rnd(2) == 0 -- not announced: the profile is shorter, and the walk sees it is
  end
  local r = gen_rule(n + 1, n + 1)
  local at = rnd(n + 1) + 1
  table.insert(a, at, r)
  table.insert(b, at, copy_rules({ r })[1])
  return 'add', rnd(2) == 0 -- not announced: the profile is longer, and the walk sees it is
end

-- Every position the walk of <actor> visits with the index.
local function visited(rules, actor)
  local seen = {}
  local step = Index.advancer(Rules, rules, actor)
  local i, guard = 1, 0
  while i <= #rules and guard <= #rules + 1 do
    seen[i] = true
    i = step(i)
    guard = guard + 1
  end
  return seen
end

-- As a turn that fell through every rule (the vanilla fallback) steps through <rules>: every position once, the
-- index written down as the turns pass them, a few rules a resume.
local function full_walk(rules)
  local step, i = Index.advancer(Rules, rules, nil), 1
  while i <= #rules do
    step(i)
    i = i + 1
    if i % 4 == 1 then ffxu.yield() end
  end
end

local function check_characters()
  local rules, bad = {}, 0
  for k = 1, #CHARS do
    rules[k] = { id = 'c' .. k, enabled = true, character = unmark(CHARS[k]), when = 'always', action = 'defend' }
  end
  local indexed = copy_rules(rules)
  Rules.reindex(indexed)
  full_walk(indexed)
  if not Index.status(indexed).complete then
    bad = bad + 1
    complain('MISMATCH character: a walk to the end did not make the index ready')
  end
  for a = 1, #ACTORS do
    ffxu.yield()
    local actor = unmark(ACTORS[a])
    local seen = visited(indexed, actor)
    for i = 1, #rules do
      local mine = Rules.matches_character(rules[i].character, actor)
      if mine and not seen[i] then
        bad = bad + 1
        complain('MISMATCH character: rule ' .. i .. ' (' .. tostring(rules[i].character) .. ') is for the actor ' .. tostring(actor) .. ' and is not walked')
      elseif seen[i] and not mine and i > 1 then
        bad = bad + 1
        complain('MISMATCH character: rule ' .. i .. ' (' .. tostring(rules[i].character) .. ') is not for the actor ' .. tostring(actor) .. ' and is walked')
      end
    end
    if Index.status(indexed) == nil then
      bad = bad + 1
      complain('MISMATCH character: the announced table is not indexed')
    end
  end
  return bad
end

local function check_chest()
  local cases = {
    {},
    { { enabled = true, when = 'chest_stealable', target = 'default' } },
    { { enabled = true, when = 'always', target = 'chest' } },
    { { enabled = false, when = 'chest_stealable', target = 'default' }, { enabled = true, when = 'always', target = 'first' } },
    { { enabled = false, when = 'enemy_weak:fire' }, { enabled = true, when = 'turn >= 9', target = 'chest' }, { enabled = true, when = 'CHEST_LAST_FIEND', target = 'default' } },
    { { enabled = true, when = '', target = 'default' } },
  }
  local bad = 0
  for c = 1, #cases do
    ffxu.yield()
    local indexed = copy_rules(cases[c])
    Rules.reindex(indexed)
    local a = Rules.chest_guard_enabled(cases[c])
    local b = Rules.chest_guard_enabled(indexed) -- the walk has not passed any rule yet
    full_walk(indexed)
    local d = Rules.chest_guard_enabled(indexed) -- the index is ready
    if a ~= b or a ~= d then
      bad = bad + 1
      complain('MISMATCH chest ' .. c .. ': the scan says ' .. tostring(a) .. ', the walk ' .. tostring(b)
        .. ', the index ' .. tostring(d))
    end
  end
  -- a rule turned off when the index was written down, turned on by hand after: asked again, live
  local hand = { { enabled = false, when = 'chest_stealable', target = 'default' }, { enabled = true, when = 'always', target = 'first' } }
  local indexed = copy_rules(hand)
  Rules.reindex(indexed)
  full_walk(indexed)
  hand[1].enabled, indexed[1].enabled = true, true
  if Rules.chest_guard_enabled(hand) ~= Rules.chest_guard_enabled(indexed) or not Rules.chest_guard_enabled(indexed) then
    bad = bad + 1
    complain('MISMATCH chest by hand: a chest rule turned on without an announcement is not asked')
  end
  return bad
end

local function check_positions()
  local rules = {
    { id = 'a' }, { id = 3 }, {}, { id = 'a' }, { id = '' }, {}, { id = 'b:c' }, { id = 'chest_guard' },
  }
  local indexed = copy_rules(rules)
  Rules.reindex(indexed)
  full_walk(indexed)
  local bases = { 'a', '3', 'b', 'b:c', '', 'zzz', 'chest_guard', '3.0', false }
  local bad = 0
  for k = 1, #bases + 1 do
    local base = unmark(bases[k])
    local want = nil
    for i = 1, #rules do
      if rules[i].id == base then want = i break end
    end
    local got = Index.rule_position(indexed, base)
    if want ~= got then
      bad = bad + 1
      complain('MISMATCH position ' .. tostring(base) .. ': the scan says ' .. tostring(want) .. ', the index ' .. tostring(got))
    end
  end
  return bad
end

local pauses, before = 0, 0
local function pause_go()
  pauses = pauses + 1
  ffxu.yield()
  return true
end
-- A walk told to stop at its first ask: the asks a decide makes before its walk go on (they are the turn's, not the
-- walk's: lane B523's post-land fix gave the gathering asks of its own); the walk's first ask stops it.
local function pause_stop()
  pauses = pauses + 1
  return pauses <= before
end

-- the asks a decide makes before its walk, on this battle: the same decide on a profile of no rules
local function asks_before_the_walk(ab, b, aturn, bturn)
  local n = 0
  Rules.decide({}, ab, b.battlers, b.state_enemies, aturn, bturn, nil, function() n = n + 1 return true end)
  return n
end

-- The profile's text as the joins wrote it before lane B544 gave a rule's line to string.format (a pad a column
-- was most of the work a click that changes a rule does before the host holds the call to its time): the same
-- text, compared here on every random profile of up to 40 rules and on cases a file or a hand-made rule can hold.
local OLD_SPACES = string.rep(' ', 40)
local function old_pad(v, n)
  v = tostring(v)
  if #v < n then return v .. OLD_SPACES:sub(1, n - #v) end
  return v
end

local function old_serialize(name, rules)
  local out = {
    '# Smarter Autobattle profile: ' .. tostring(name or 'custom'),
    '# Format: [on|off] <id> | <character> | <when> | <action> | <target>',
  }
  for i = 1, #rules do
    local r = rules[i]
    out[#out + 1] = (r.enabled and 'on ' or 'off ')
      .. old_pad(r.id or ('rule_' .. i), 15) .. ' | '
      .. old_pad(r.character or 'any', 5) .. ' | '
      .. old_pad(r.when or 'always', 35) .. ' | '
      .. old_pad(r.action or 'fallback', 11) .. ' | '
      .. tostring(r.target or 'default')
  end
  return table.concat(out, '\n') .. '\n'
end

local function run()
  local bad = check_characters() + check_chest() + check_positions()
  Rules.DECIDE_A_SLICE = 3 -- the scan of a 130-rule profile must stay in slices a resume can pay for
  local profiles, turns = 120, 12
  local total, stopped, early, unindexed, complete, scanbuild = 0, 0, 0, 0, 0, 0 -- complete: a turn on a ready index
  local defends, commands, swaps, fallbacks, with_skips, chests = 0, 0, 0, 0, 0, 0
  local scan_pauses, index_pauses = 0, 0
  local serial, serial_bad = 0, 0
  local function same_text(name, rules, where)
    serial = serial + 1
    local was, is = old_serialize(name, rules), Rules.serialize_profile(name, rules)
    if was == is then return end
    serial_bad = serial_bad + 1
    complain('SERIAL ' .. where .. ': the joins wrote [' .. was .. '] where string.format writes [' .. is .. ']')
  end
  local cases = {
    { id = 7, character = 1, when = 'always', action = 'defend', target = 3, enabled = true },
    { id = 2.5, character = 'any', when = '', action = 'cmd:Dark Attack', target = false, enabled = false },
    { id = string.rep('x', 40), character = string.rep('w', 6), when = string.rep('t', 36), enabled = true },
    { id = -1, character = 1e15, when = 'turn >= 2', action = 'fallback', target = 1e21 },
    {},
    { id = '', character = 'tidus', when = 'always', action = 'cmd:Attack', target = 'first' },
  }
  same_text(nil, cases, 'a hand-made profile with numbers, empty and long fields, and a rule with nothing')
  same_text('b544', cases, 'the same profile under a name')
  for p = 1, profiles do
    local size = rnd(10) < 6 and rnd(25) or (rnd(10) < 7 and 25 + rnd(36) or 100 + rnd(31))
    local scan = {}
    for i = 1, size do
      scan[i] = gen_rule(i, size)
      if i % 10 == 0 then ffxu.yield() end -- a profile is written ten rules a resume: no resume grows with it
    end
    if size <= 40 then
      same_text(p, scan, 'profile ' .. p .. ' (' .. size .. ' rules) as made')
      ffxu.yield() -- the old joins are most of a text: one text a resume, so the harness stays within its budget
      same_text(nil, scan, 'profile ' .. p .. ' without a name')
    end
    local indexed = copy_rules(scan)
    Rules.reindex(indexed)
    ffxu.yield() -- the profile is written; a turn is a resume of its own from here
    local last = 'nothing'
    for t = 1, turns do
      if t > 1 then
        local what, announce = mutate(scan, indexed)
        last = what
        if announce then Rules.reindex(indexed) end
        -- half the turns: a turn that fell through to the end ran after the change, so the index is ready
        if rnd(2) == 0 then full_walk(indexed) last = last .. '+end' end
      end
      -- one turn in six: every kind of change is seen many times over, and the old joins cost most of a resume
      if size <= 40 and t % 6 == 0 then same_text(p, scan, 'profile ' .. p .. ' after ' .. last) end
      ffxu.yield() -- the set-up and the first slice of a decide are a resume of their own
      local b = gen_battle()
      local ab = { actor = unmark(pick(ACTORS)), actor_str = 15 + rnd(30), actor_mag = 10 + rnd(25),
        commands = b.commands, reserve = b.reserve, swap_allowed = rnd(2) == 0, enemies = b.enemies }
      ffxu.yield() -- the battle is written; a decide's first slice is a resume of its own
      local aturn, bturn = 1 + rnd(12), 1 + rnd(30)
      local st = Index.status(indexed)
      -- every rule of the profile written down: the walk skips the rest; some: it skips among those, then scans
      if st == nil then unindexed = unindexed + 1
      elseif st.complete then complete = complete + 1
      else scanbuild = scanbuild + 1 end
      local memo1, memo2, memo0 = nil, nil, nil
      if rnd(2) == 0 then
        memo1 = { chest_wait = rnd(11) }
        if rnd(2) == 0 then memo1.chest_index = 20 + rnd(4) end
        memo2 = { chest_wait = memo1.chest_wait, chest_index = memo1.chest_index }
        memo0 = { chest_wait = memo1.chest_wait, chest_index = memo1.chest_index }
      end
      local pause = rnd(10) < 9 and pause_go or pause_stop
      pauses = 0
      before = 0
      if pause == pause_stop then
        before = asks_before_the_walk(ab, b, aturn, bturn)
        ffxu.yield() -- its gathering and the stopped walk's are a resume each
      end
      local d1 = Rules.decide(scan, ab, b.battlers, b.state_enemies, aturn, bturn, memo1, pause)
      scan_pauses = scan_pauses + pauses
      pauses = 0
      ffxu.yield() -- the second decide's first slice is a resume of its own too
      local d2 = Rules.decide(indexed, ab, b.battlers, b.state_enemies, aturn, bturn, memo2, pause)
      index_pauses = index_pauses + pauses
      total = total + 1
      -- A walk told to stop at its walk's first ask stops the scan three positions in and the index three of the rules it
      -- looks at: the index may decide among those where the scan was stopped. The scan allowed to go on (memo0, a
      -- copy of the same memo) must decide the same then: that is the app's walk in its first slice, unasked.
      local ref = d1
      if d1 == nil and d2 ~= nil then
        early = early + 1
        ffxu.yield() -- the third decide's first slice is a resume of its own
        ref = Rules.decide(scan, ab, b.battlers, b.state_enemies, aturn, bturn, memo0, pause_go)
      end
      local ok, why = same(ref, d2)
      -- the memo the scan's own decision used: memo1, or the copy of a scan let go
      if ok and memo1 then ok, why = same(ref == d1 and memo1 or memo0, memo2) end
      if not ok then
        bad = bad + 1
        if bad <= 5 then
          complain(string.format('MISMATCH profile %d (%d rules) turn %d after %s: %s', p, #scan, t, last, why))
        end
      end
      if d1 == nil then stopped = stopped + 1 end
      if ok and ref ~= nil then
        if ref.mode == 'defend' then
          defends = defends + 1
        elseif ref.mode == 'command' then
          commands = commands + 1
        elseif ref.mode == 'swap' then
          swaps = swaps + 1
        else
          fallbacks = fallbacks + 1
        end
        if #ref.skipped > 0 then with_skips = with_skips + 1 end
        if ref.chest_guard then chests = chests + 1 end
      end
      ffxu.yield()
    end
  end
  Rules.DECIDE_A_SLICE = SLICE
  local line = 'DONE profiles=%d turns=%d mismatches=%d stopped=%d early=%d unindexed=%d indexed=%d scanbuild=%d'
    .. ' defends=%d commands=%d swaps=%d fallbacks=%d with_skips=%d chest=%d scan_pauses=%d index_pauses=%d'
    .. ' serial=%d serial_bad=%d'
  say(string.format(line, profiles, total, bad, stopped, early, unindexed, complete, scanbuild,
    defends, commands, swaps, fallbacks, with_skips, chests, scan_pauses, index_pauses, serial, serial_bad))
end

-- 119 rules as the editor writes them: seven members and the any ones in turn; the last one always takes the turn.
-- 'floor': that last rule alone, the same turns on it: what a turn costs before and after its walk.
local function bench(which)
  local names = { 'tidus', 'yuna', 'auron', 'kimahri', 'wakka', 'lulu', 'rikku' }
  local rules = {}
  for i = 1, (which == 'floor' and 0 or 118) do
    rules[i] = { id = 'r' .. i, enabled = true, character = i % 8 == 0 and 'any' or names[(i % 7) + 1],
      when = 'turn >= 999', action = 'defend', target = 'default' }
    if i % 20 == 0 then ffxu.yield() end -- written twenty rules a resume
  end
  rules[#rules + 1] = { id = 'last', enabled = true, character = 'any', when = 'always', action = 'defend', target = 'default' }
  local walked = copy_rules(rules) -- its own table: the scan's is never announced
  if which == 'index' then Rules.reindex(walked) end
  ffxu.yield() -- the profile is written; a turn's first slice is a resume of its own
  local enemies = { { index = 20, monster_id = 1 }, { index = 21, monster_id = 2 } }
  local state_enemies = {
    { index = 20, name = 'Zaurus', dead = false, hp = 300, max_hp = 400, raw_hp = 300, raw_max_hp = 400 },
    { index = 21, name = 'Dingo', dead = false, hp = 200, max_hp = 300, raw_hp = 200, raw_max_hp = 300 },
  }
  local commands = { { id = 0x3000, name = 'Attack', usable = true, is_damaging = true, power = 16, formula = 1, parent_id = 0 } }
  local decided = 0
  for t = 1, 56 do
    local ab = { actor = (t - 1) % 7, actor_str = 30, actor_mag = 20, commands = commands, enemies = enemies }
    local d = Rules.decide(walked, ab, {}, state_enemies, t, t, nil, pause_go)
    if d and d.rule_index == #walked then decided = decided + 1 end
    ffxu.yield()
  end
  say(string.format('BENCH %s slice=%d decided=%d', which, Rules.DECIDE_A_SLICE, decided))
end

function z544_run()
  ffxu.task(run)
end

function z544_bench(which)
  ffxu.task(function() bench(which) end)
end";
    }
}
