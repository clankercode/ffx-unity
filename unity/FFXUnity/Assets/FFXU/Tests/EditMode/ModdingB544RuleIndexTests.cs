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
                Assert.That(mod.Running, Is.True, "the harness must not cost its mod its budget: " + mod.Error);
                steps += mod.BudgetSteps;
                most = Math.Max(most, mod.BudgetSteps);
            }
            Assert.That(host.TasksRunning, Is.EqualTo(0), "the harness ends");
            return (resumes, steps, most);
        }

        /// <summary>The value of <paramref name="name"/> in a line of the harness's <c>name=value</c> fields.</summary>
        private static string B544Field(string line, string name)
        {
            int at = line.IndexOf(name + "=", StringComparison.Ordinal);
            Assert.That(at, Is.GreaterThanOrEqualTo(0), line + " says " + name);
            int end = line.IndexOf(' ', at);
            return line.Substring(at + name.Length + 1, (end < 0 ? line.Length : end) - at - name.Length - 1);
        }

        private void B544Turn(ModHost host, B544TurnServices services, uint seq, int actor)
        {
            services.Turn(seq, actor);
            host.FireAutoBattleTurn(seq, actor);
            var run = SabRunTasks(host);
            Assert.That(host.Find(Sab).Running, Is.True, "turn " + seq + ": " + host.Find(Sab).Error);
            Assert.That(services.Modes.Count, Is.EqualTo((int)seq), "the turn is taken once: " + run.calls + " resumes");
        }

        // ---- (d) of the brief: the rules indexed by character ----------------------------------------------------------------

        [Test]
        public void B544TheIndexedTurnDecidesWhatTheScanDoes()
        {
            var host = RuleIndexHost();
            host.CallModForTest(host.Find(RuleIndexMod), "z544_run", null);
            var run = RuleIndexRun(host);
            var lines = _services.Logs(RuleIndexMod);
            foreach (string line in lines) TestContext.Out.WriteLine("rule index: " + line);
            string done = lines.FirstOrDefault(l => l.StartsWith("DONE ", StringComparison.Ordinal));
            Assert.That(done, Is.Not.Null, "the walk ran to its end: " + string.Join(" | ", lines));
            Assert.That(B544Field(done, "mismatches"), Is.EqualTo("0"),
                string.Join("\n", lines.Where(l => l.StartsWith("MISMATCH", StringComparison.Ordinal))));
            Assert.That(B544Field(done, "turns"), Is.EqualTo("1440"), "120 profiles of 12 turns, edited between them");
            Assert.That(B544Field(done, "unindexed"), Is.EqualTo("0"), "every indexed turn went through the index");
            int Kind(string name) => int.Parse(B544Field(done, name));
            Assert.That(Kind("stopped"), Is.GreaterThan(0), "some walks were ended by a pause");
            Assert.That(Kind("defends"), Is.GreaterThan(0));
            Assert.That(Kind("commands"), Is.GreaterThan(0));
            Assert.That(Kind("fallbacks"), Is.GreaterThan(0));
            Assert.That(Kind("with_skips"), Is.GreaterThan(0), "the lines kept for why rules were passed over");
            Assert.That(Kind("chest"), Is.GreaterThan(0), "a chest guard's own decision");
            Assert.That(Kind("index_pauses"), Is.LessThan(Kind("scan_pauses")), "the indexed walk is the shorter");
            TestContext.Out.WriteLine("the random walk: " + run.resumes + " resumes, " + run.steps + " steps, the longest " + run.most);
        }

        [Test]
        public void B544ALongProfilesTurnWalksOnlyTheActorsOwnRules()
        {
            var host = RuleIndexHost();
            var mod = host.Find(RuleIndexMod);
            host.CallModForTest(mod, "z544_bench", DynValue.NewString("scan"));
            var scan = RuleIndexRun(host);
            host.CallModForTest(mod, "z544_bench", DynValue.NewString("index"));
            var index = RuleIndexRun(host);
            var lines = _services.Logs(RuleIndexMod).Where(l => l.StartsWith("BENCH ", StringComparison.Ordinal)).ToList();
            Assert.That(lines, Has.Count.EqualTo(2), string.Join(" | ", _services.Logs(RuleIndexMod)));
            Assert.That(B544Field(lines[0], "decided"), Is.EqualTo("56"), "the scan took every turn on the last rule");
            Assert.That(B544Field(lines[1], "decided"), Is.EqualTo("56"), "and so does the index");
            TestContext.Out.WriteLine("119 rules (104 one member's, 15 any), 56 turns, a slice of " + B544Field(lines[0], "slice")
                + ": the scan " + scan.steps + " steps in " + scan.resumes + " resumes (the longest " + scan.most + "), the index "
                + index.steps + " in " + index.resumes + " (the longest " + index.most + ")");
            Assert.That(index.steps, Is.LessThan(scan.steps / 2), "a turn looks at its own rules and the any ones only");
            Assert.That(index.resumes, Is.LessThan(scan.resumes));
        }

        // The bundled mod's own turns go through the index: main.lua hands it to the rules and announces every change
        // of them. A profile of 119 rules, one member's: a turn of anyone else looked at all of them before (about
        // 600 steps a rule, ten resumes); it is one resume now. The edits the editor and the panel make are announced,
        // so the turn after each is still what the scan would decide.
        [Test]
        public void B544TheAppsTurnsWalkOnlyTheActorsOwnRules()
        {
            var services = new B544TurnServices();
            var host = SabHostOn(services, Path.Combine(_dir, "b544-app-data"));
            SabOpenStack(host);
            var text = new StringBuilder("on first | kimahri | always | defend | default\n");
            for (int i = 2; i <= 119; i++) text.Append("on r").Append(i).Append(" | rikku | always | defend | default\n");
            SabWriteProfile("b544", text.ToString());
            SabSelect(host, "profiles", "b544");

            // Auron: not one of the 119 is his
            services.Turn(1, 2);
            host.FireAutoBattleTurn(1, 2);
            var auron = SabRunTasks(host);
            Assert.That(services.Modes, Is.EqualTo(new[] { AutoBattleState.ModeFallback }), "the vanilla fallback: " + host.Find(Sab).Error);
            Assert.That(auron.mostSteps, Is.LessThan(ModBudget.FreeSteps / 4), "nothing of the profile is walked: "
                + auron.calls + " resumes, the longest " + auron.mostSteps + " steps");
            TestContext.Out.WriteLine("Auron's turn on 119 rules that are not his: " + auron.calls + " resumes, the longest " + auron.mostSteps + " steps");

            // Kimahri decides on the first rule, Rikku on the second
            B544Turn(host, services, 2, 3);
            B544Turn(host, services, 3, 6);
            Assert.That(services.Modes[1], Is.EqualTo(AutoBattleState.ModeDefend));
            Assert.That(services.Modes[2], Is.EqualTo(AutoBattleState.ModeDefend));

            // the first rule is given to Wakka in the editor (its character cycles on: kimahri, wakka)
            var editor = SabWindow("editor");
            host.Click(editor, ItemIndex(editor, "rules"), 1);
            host.Click(editor, ItemIndex(editor, "f-character"));
            SabSettle(host);
            Assert.That(File.ReadAllText(ProfileFile("b544")), Does.Contain("| wakka "), "the first rule is Wakka's now");
            B544Turn(host, services, 4, 4);
            B544Turn(host, services, 5, 3);
            Assert.That(services.Modes[3], Is.EqualTo(AutoBattleState.ModeDefend), "Wakka's turn takes the rule");
            Assert.That(services.Modes[4], Is.EqualTo(AutoBattleState.ModeFallback), "Kimahri has no rule of his any more");

            // the rule is turned off from the battle panel's quick list, then turned on and moved: each edit is
            // announced, and Wakka's turn follows
            host.Click(SabWindow("panel"), SabQuickList(), 1);
            SabSettle(host);
            Assert.That(File.ReadAllLines(ProfileFile("b544"))[0], Does.StartWith("off "), "the first rule is off");
            B544Turn(host, services, 6, 4);
            Assert.That(services.Modes[5], Is.EqualTo(AutoBattleState.ModeFallback), "an off rule is passed over");
            host.Click(SabWindow("panel"), SabQuickList(), 1);
            SabSettle(host);
            editor = SabWindow("editor");
            host.Click(editor, ItemIndex(editor, "rules"), 1);
            host.Click(editor, ItemIndex(editor, "r-down"));
            SabSettle(host);
            string[] lines = File.ReadAllLines(ProfileFile("b544")).Where(l => l.StartsWith("on ", StringComparison.Ordinal)).ToArray();
            Assert.That(lines.Length, Is.EqualTo(119));
            Assert.That(File.ReadAllLines(ProfileFile("b544"))[1], Does.Contain("| wakka "), "the rule is the second now");
            B544Turn(host, services, 7, 4);
            B544Turn(host, services, 8, 2);
            Assert.That(services.Modes[6], Is.EqualTo(AutoBattleState.ModeDefend), "wherever it stands, it is Wakka's");
            Assert.That(services.Modes[7], Is.EqualTo(AutoBattleState.ModeFallback), "and still nobody else's but Rikku's");
            Assert.That(host.Find(Sab).Running, Is.True);
            Assert.That(host.Find(Sab).StoppedForBudget, Is.False);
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
  'any', '*', '', 'ANY', 'Tidus', 'Rikku', 'zidane', '7', '17', '99', '-1', '3.0', ' kimahri', 'valefor', '8', false }
local ACTORS = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 99, -1, false }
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
    return 'toggle', rnd(2) == 0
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
    return 'delete', rnd(2) == 0
  end
  local r = gen_rule(n + 1, n + 1)
  local at = rnd(n + 1) + 1
  table.insert(a, at, r)
  table.insert(b, at, copy_rules({ r })[1])
  return 'add', rnd(2) == 0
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

local function check_characters()
  local rules, bad = {}, 0
  for k = 1, #CHARS do
    rules[k] = { id = 'c' .. k, enabled = true, character = unmark(CHARS[k]), when = 'always', action = 'defend' }
  end
  local indexed = copy_rules(rules)
  Rules.reindex(indexed)
  for a = 1, #ACTORS do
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
    local indexed = copy_rules(cases[c])
    Rules.reindex(indexed)
    local a, b = Rules.chest_guard_enabled(cases[c]), Rules.chest_guard_enabled(indexed)
    if a ~= b then
      bad = bad + 1
      complain('MISMATCH chest ' .. c .. ': the scan says ' .. tostring(a) .. ', the index ' .. tostring(b))
    end
  end
  return bad
end

local function check_positions()
  local rules = {
    { id = 'a' }, { id = 3 }, {}, { id = 'a' }, { id = '' }, {}, { id = 'b:c' }, { id = 'chest_guard' },
  }
  local indexed = copy_rules(rules)
  Rules.reindex(indexed)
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

local pauses = 0
local function pause_go()
  pauses = pauses + 1
  ffxu.yield()
  return true
end
local function pause_stop()
  pauses = pauses + 1
  return false
end

local function run()
  local bad = check_characters() + check_chest() + check_positions()
  Rules.DECIDE_A_SLICE = 4 -- the scan of a 130-rule profile must stay in slices a resume can pay for
  local profiles, turns = 120, 12
  local total, stopped, unindexed = 0, 0, 0
  local defends, commands, swaps, fallbacks, with_skips, chests = 0, 0, 0, 0, 0, 0
  local scan_pauses, index_pauses = 0, 0
  for p = 1, profiles do
    local size = rnd(10) < 6 and rnd(25) or (rnd(10) < 7 and 25 + rnd(36) or 100 + rnd(31))
    local scan = {}
    for i = 1, size do scan[i] = gen_rule(i, size) end
    local indexed = copy_rules(scan)
    Rules.reindex(indexed)
    local last = 'nothing'
    for t = 1, turns do
      if t > 1 then
        local what, announce = mutate(scan, indexed)
        last = what
        if announce then Rules.reindex(indexed) end
      end
      local b = gen_battle()
      local ab = { actor = unmark(pick(ACTORS)), actor_str = 15 + rnd(30), actor_mag = 10 + rnd(25),
        commands = b.commands, reserve = b.reserve, swap_allowed = rnd(2) == 0, enemies = b.enemies }
      local aturn, bturn = 1 + rnd(12), 1 + rnd(30)
      local memo1, memo2 = nil, nil
      if rnd(2) == 0 then
        memo1 = { chest_wait = rnd(11) }
        if rnd(2) == 0 then memo1.chest_index = 20 + rnd(4) end
        memo2 = { chest_wait = memo1.chest_wait, chest_index = memo1.chest_index }
      end
      local pause = rnd(10) < 9 and pause_go or pause_stop
      pauses = 0
      local d1 = Rules.decide(scan, ab, b.battlers, b.state_enemies, aturn, bturn, memo1, pause)
      scan_pauses = scan_pauses + pauses
      pauses = 0
      local d2 = Rules.decide(indexed, ab, b.battlers, b.state_enemies, aturn, bturn, memo2, pause)
      index_pauses = index_pauses + pauses
      if Index.status(indexed) == nil then unindexed = unindexed + 1 end
      total = total + 1
      local ok, why = same(d1, d2)
      if ok and memo1 then ok, why = same(memo1, memo2) end
      if not ok then
        bad = bad + 1
        if bad <= 5 then
          complain(string.format('MISMATCH profile %d (%d rules) turn %d after %s: %s', p, #scan, t, last, why))
        end
      elseif d1 == nil then
        stopped = stopped + 1
      elseif d1.mode == 'defend' then
        defends = defends + 1
      elseif d1.mode == 'command' then
        commands = commands + 1
      elseif d1.mode == 'swap' then
        swaps = swaps + 1
      else
        fallbacks = fallbacks + 1
      end
      if d1 ~= nil then
        if #d1.skipped > 0 then with_skips = with_skips + 1 end
        if d1.chest_guard then chests = chests + 1 end
      end
      ffxu.yield()
    end
  end
  Rules.DECIDE_A_SLICE = SLICE
  say(string.format('DONE profiles=%d turns=%d mismatches=%d stopped=%d unindexed=%d defends=%d commands=%d swaps=%d fallbacks=%d with_skips=%d chest=%d scan_pauses=%d index_pauses=%d',
    profiles, total, bad, stopped, unindexed, defends, commands, swaps, fallbacks, with_skips, chests, scan_pauses, index_pauses))
end

-- 119 rules as the editor writes them: seven members and the any ones in turn; the last one always takes the turn.
local function bench(which)
  local names = { 'tidus', 'yuna', 'auron', 'kimahri', 'wakka', 'lulu', 'rikku' }
  local rules = {}
  for i = 1, 118 do
    rules[i] = { id = 'r' .. i, enabled = true, character = i % 8 == 0 and 'any' or names[(i % 7) + 1],
      when = 'turn >= 999', action = 'defend', target = 'default' }
  end
  rules[119] = { id = 'last', enabled = true, character = 'any', when = 'always', action = 'defend', target = 'default' }
  local walked = copy_rules(rules) -- its own table: the scan's is never announced
  if which == 'index' then Rules.reindex(walked) end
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
    if d and d.rule_index == 119 then decided = decided + 1 end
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
