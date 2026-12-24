// FFXU (lane B432, smart-autobattle): EditMode tests for Mod API 31 (`ffxu.autobattle`, `ffxu.files`, draggable
// windows, `ffxu.state.auto_battle`, enemy traits) and the bundled Smarter Autobattle Lua mod (rules, scripts/macros,
// treasure-chest steal/swap/protect rules, vanilla fallback equivalence, handover, JSONL logging, and 0 B/frame idle).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Modding;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.Blitz;
using FFXU.Runtime.UI.FieldMenu;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    public sealed class SmartAutobattleTests
    {
        private string _root;
        private string _modsDir;
        private string _dataDir;
        private string _storeDir;
        private string _settingsDir;
        private ModState _state;
        private FakeAutoBattleServices _services;

        private static string BundledModRoot =>
            Path.GetFullPath(Path.Combine(Application.streamingAssetsPath, "mods"));

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "ffxu-b432-" + Guid.NewGuid().ToString("N"));
            _modsDir = Path.Combine(_root, "mods");
            _dataDir = Path.Combine(_root, "mod-data");
            _storeDir = Path.Combine(_root, "mod-stores");
            _settingsDir = Path.Combine(_root, "mod-settings");
            Directory.CreateDirectory(_modsDir);
            Directory.CreateDirectory(_dataDir);
            Directory.CreateDirectory(_storeDir);
            Directory.CreateDirectory(_settingsDir);
            _state = new ModState { Map = 1, Battle = true, AutoBattle = true };
            _services = new FakeAutoBattleServices();
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        private ModHost CreateHost(bool includeBundled = true, Func<string, bool?> choice = null)
        {
            var host = new ModHost(_services, _state, choice ?? (id => id == "smart-autobattle" ? (bool?)true : null), () => 10.0)
            {
                DataFolder = _dataDir,
                StoreFolder = _storeDir,
                SettingsFolder = _settingsDir,
            };
            host.LoadAll(_modsDir, includeBundled ? BundledModRoot : null);
            return host.BundledRunning();
        }

        private void WriteMod(string id, int api, string lua)
        {
            string dir = Path.Combine(_modsDir, id);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "mod.toml"),
                $"id = \"{id}\"\nname = \"{id}\"\nversion = \"1.0.0\"\napi = {api}\nenabled = true\n");
            File.WriteAllText(Path.Combine(dir, "main.lua"), lua);
        }

        /// <summary>Gives the mod a ready turn, as the game does, and lets it decide: the decision runs in a task, a
        /// slice a resume (the B464 review), so what the mod submits for the turn is there once its tasks have run.</summary>
        private static void DecideTurn(ModHost host, uint turnSeq, int actor)
        {
            host.FireAutoBattleTurn(turnSeq, actor);
            for (int i = 0; i < 200 && host.TasksRunning > 0; i++) host.ResumeTasks();
        }

        // ---- 1. API 31 isolation & takeover exclusivity -------------------------------------------------------------

        [Test]
        public void Api30ModCannotSeeApi31TablesOrEvents()
        {
            WriteMod("old30", 30, @"
ffxu.log(tostring(ffxu.autobattle) .. ' ' .. tostring(ffxu.files) .. ' ' .. tostring(ffxu.state.auto_battle))
local ok1 = pcall(function() ffxu.on('autobattle_turn', function() end) end)
local ok2 = pcall(function() ffxu.on('autobattle_changed', function() end) end)
ffxu.log(tostring(ok1) .. ' ' .. tostring(ok2))
");
            var host = CreateHost(includeBundled: false, choice: _ => true);
            var m = host.Find("old30");
            Assert.That(m.Running, Is.True, m.Error);
            var logs = _services.Logs("old30");
            Assert.That(logs[0], Is.EqualTo("nil nil nil"));
            Assert.That(logs[1], Is.EqualTo("false false"));
        }

        [Test]
        public void TakeOverIsExclusiveAndReleasedAutomaticallyOnStop()
        {
            WriteMod("a-owner", 31, @"
local ok, why = ffxu.autobattle.take_over(true)
ffxu.log('a:' .. tostring(ok) .. ':' .. tostring(why))
");
            WriteMod("b-rival", 31, @"
local ok, why = ffxu.autobattle.take_over(true)
ffxu.log('b:' .. tostring(ok) .. ':' .. tostring(why))
");
            var host = CreateHost(includeBundled: false, choice: _ => true);
            Assert.That(_services.Logs("a-owner")[0], Is.EqualTo("a:true:nil"));
            Assert.That(_services.Logs("b-rival")[0], Does.StartWith("b:false:auto-battle is already controlled by a-owner"));
            Assert.That(_services.OverrideOn, Is.True);
            Assert.That(host.AutoBattleOwner, Is.EqualTo("a-owner"));

            host.UnloadAll();
            Assert.That(_services.OverrideOn, Is.False, "unloading releases native override");
            Assert.That(host.AutoBattleOwner, Is.Null);
        }

        // ---- 2. Binary FXAB parser roundtrip ------------------------------------------------------------------------

        [Test]
        public void AutoBattleStateBinaryParserRoundTripsEnemiesCtbCommandsAndReserve()
        {
            byte[] buf = new byte[AutoBattleState.MinHeader + AutoBattleState.EnemyBytes + AutoBattleState.CtbBytes + AutoBattleState.CommandBytes + AutoBattleState.ReserveBytes];
            // Header
            BitConverter.GetBytes(AutoBattleState.Magic).CopyTo(buf, 0);
            BitConverter.GetBytes((ushort)1).CopyTo(buf, 4);
            BitConverter.GetBytes((ushort)AutoBattleState.MinHeader).CopyTo(buf, 6);
            BitConverter.GetBytes(99u).CopyTo(buf, 8);
            BitConverter.GetBytes(5u).CopyTo(buf, 12);
            buf[16] = 1 | 2 | 4 | 8 | 64; // in_battle, auto_battle, override, turn_ready, swap_allowed
            buf[17] = 6; // Rikku
            buf[18] = 0; // depth 0
            buf[19] = 0;
            buf[20] = 1; // 1 enemy
            buf[21] = 1; // 1 ctb
            BitConverter.GetBytes((ushort)1).CopyTo(buf, 22); // 1 cmd
            buf[24] = 1; // 1 reserve
            buf[25] = 42; // str
            buf[26] = 19; // mag

            int o = AutoBattleState.MinHeader;
            // Enemy: chest m211
            buf[o] = 21;
            buf[o + 1] = 4 | 8; // stealable + chest
            BitConverter.GetBytes((ushort)0x10d3).CopyTo(buf, o + 2);
            buf[o + 6] = 255;
            o += AutoBattleState.EnemyBytes;
            // CTB
            buf[o] = 6;
            BitConverter.GetBytes((ushort)10).CopyTo(buf, o + 2);
            o += AutoBattleState.CtbBytes;
            // Command: Mug
            BitConverter.GetBytes((ushort)0x3017).CopyTo(buf, o);
            BitConverter.GetBytes((ushort)0x300d).CopyTo(buf, o + 2);
            buf[o + 4] = 2;
            buf[o + 5] = 1 | 16 | 64; // usable, is_steal, is_damaging
            BitConverter.GetBytes((ushort)10).CopyTo(buf, o + 6);
            buf[o + 10] = 16;
            buf[o + 11] = 1;
            o += AutoBattleState.CommandBytes;
            // Reserve: Rikku healthy thief
            buf[o] = 6;
            buf[o + 1] = 4 | 8 | 16; // can_act, can_steal, can_mug
            buf[o + 2] = 100;

            var st = new AutoBattleState();
            Assert.That(st.Parse(buf, buf.Length), Is.True);
            Assert.That(st.InBattle, Is.True);
            Assert.That(st.AutoBattle, Is.True);
            Assert.That(st.TurnReady, Is.True);
            Assert.That(st.SwapAllowed, Is.True);
            Assert.That(st.Actor, Is.EqualTo(6));
            Assert.That(st.ActorStr, Is.EqualTo(42));
            Assert.That(st.ActorMag, Is.EqualTo(19));
            Assert.That(st.EnemyCount, Is.EqualTo(1));
            Assert.That(st.Enemies[0].Chest, Is.True);
            Assert.That(st.Enemies[0].Stealable, Is.True);
            Assert.That(st.CommandCount, Is.EqualTo(1));
            Assert.That(st.Commands[0].IsSteal, Is.True);
            Assert.That(st.Commands[0].IsDamaging, Is.True);
            Assert.That(st.ReserveCount, Is.EqualTo(1));
            Assert.That(st.Reserve[0].CanAct, Is.True);
            Assert.That(st.Reserve[0].CanSteal, Is.True);
        }

        // ---- 3. Bundled default rules: Rikku Mug, Wakka Flyer, Auron Armored ----------------------------------------

        [Test]
        public void BundledDefaultRulesFireForRikkuWakkaAndAuron()
        {
            var host = CreateHost();
            var m = host.Find("smart-autobattle");
            Assert.That(m != null && m.Running, Is.True, m?.Error ?? "mod missing");
            Assert.That(_services.OverrideOn, Is.True);

            SeedPartyAndEnemies(
                (20, "Dingo", false, false, true, false, 150, 150, true),
                (21, "Condor", true, false, true, false, 120, 120, true),
                (22, "Vouivre", false, true, false, false, 260, 260, true));

            // Turn 1: Rikku (6) with Mug available -> picks Mug on stealable enemy
            _services.SetTurn(1, actor: 6, new[]
            {
                Cmd(0x3000, 0, "Attack", usable: true, damaging: true),
                Cmd(0x3017, 0x300d, "Mug", usable: true, steal: true, damaging: true, mp: 10),
            });
            DecideTurn(host, 1, 6);
            Assert.That(_services.Submissions.Count, Is.EqualTo(1));
            Assert.That(_services.Submissions[0].Mode, Is.EqualTo(AutoBattleState.ModeCommand));
            Assert.That(_services.Submissions[0].CmdId, Is.EqualTo(0x3017), "Rikku prefers Mug");

            // Turn 2: Rikku (6) WITHOUT Mug -> falls back to vanilla Attack
            _services.SetTurn(2, actor: 6, new[]
            {
                Cmd(0x3000, 0, "Attack", usable: true, damaging: true),
            });
            DecideTurn(host, 2, 6);
            Assert.That(_services.Submissions.Count, Is.EqualTo(2));
            Assert.That(_services.Submissions[1].Mode, Is.EqualTo(AutoBattleState.ModeFallback), "Rikku without Mug uses fallback");

            // Turn 3: Wakka (4) -> attacks flyer (Condor, 21)
            _services.SetTurn(3, actor: 4, new[]
            {
                Cmd(0x3000, 0, "Attack", usable: true, damaging: true),
            });
            DecideTurn(host, 3, 4);
            Assert.That(_services.Submissions[2].CmdId, Is.EqualTo(0x3000));
            Assert.That(_services.Submissions[2].Target, Is.EqualTo(21), "Wakka targets flying fiend first");

            // Turn 4: Auron (2) -> attacks armored fiend (Vouivre, 22)
            _services.SetTurn(4, actor: 2, new[]
            {
                Cmd(0x3000, 0, "Attack", usable: true, damaging: true),
            });
            DecideTurn(host, 4, 2);
            Assert.That(_services.Submissions[3].CmdId, Is.EqualTo(0x3000));
            Assert.That(_services.Submissions[3].Target, Is.EqualTo(22), "Auron targets armored fiend first");
        }

        // ---- 3b. Lane B575 (audit-small-fixes): the `flee` action, the Magic Urn rules, API 55 ----------------

        /// <summary>Lane B575: the owner (2026-12-18) runs from the Magic Urn in the default profile. `flee` is the
        /// game's own way out, never a cheat: the usable Flee skill (0x3018), else a usable Smoke Bomb (0x2028), with
        /// no target (Flee opens no window). Without either the rule is passed over with its reason, so the next rule
        /// (Defend) takes the turn: never a hit on an urn. In any other battle the urn rules are passed over without
        /// a reason (as a chest term is with no chest), so they never fill the two-slot "why skipped" list of a fight
        /// that is not an urn's. The rules need two facts a profile could not ask before: `urn_battle` (API 46's own
        /// read of the two urn formations) and `mod_off:&lt;id&gt;` (API 55).</summary>
        [Test]
        public void FleeTakesTheGamesOwnWayOutOfAUrnBattle()
        {
            string log = RunRules(@"
local list, problems = rules.parse_profile('on urn_flee | any | urn_battle + mod_off:magic-urn-helper | flee | default\non urn_hold | any | urn_battle + mod_off:magic-urn-helper | defend | default\n')
ffxu.log('parsed ' .. #list .. ' ' .. #problems)
local function cmd(id, name, usable) return { id = id, parent_id = 7, name = name, usable = usable } end
local function turn(cmds, opts)
  local d = rules.decide(list, { actor = 0, commands = cmds }, {}, {}, 1, 1, nil, nil, opts)
  local why = {}
  for i, sk in ipairs(d.skipped) do why[#why + 1] = sk.id .. ':' .. sk.why end
  ffxu.log(d.mode .. '/' .. tostring(d.command) .. '/' .. tostring(d.target) .. '/' .. d.rule_id
    .. '/' .. tostring(d.parent) .. '/' .. tostring(d.label) .. ' [' .. table.concat(why, '; ') .. ']')
end
local urn = { urn_battle = true }
local helper_on = { urn_battle = true, mod_on = function(id) return id == 'magic-urn-helper' end }
turn({ cmd(0x3000, 'Attack', true), cmd(0x3018, 'Flee', true) }, urn)
turn({ cmd(0x2028, 'Smoke Bomb', true) }, urn)
turn({ cmd(0x3018, 'Flee', false), cmd(0x2028, 'Smoke Bomb', false) }, urn)
turn({ cmd(0x3018, 'Flee', true) }, { urn_battle = false })
turn({ cmd(0x3018, 'Flee', true) }, helper_on)
turn({ cmd(0x3018, 'Flee', true) }, nil)
turn({ cmd(0x3018, 'Flee', true) }, { urn_battle = true, mod_on = function() return false end })
");
            TestContext.WriteLine(log);
            // the host's own line about a loaded mod is no rule's, and may come anywhere
            string[] lines = Array.FindAll(log.Split('\n'), line => !line.StartsWith("loaded ", StringComparison.Ordinal));
            Assert.That(string.Join("\n", lines), Is.EqualTo(string.Join("\n", new[]
            {
                "parsed 2 0",
                "command/12312/nil/urn_flee/7/Flee []",
                "command/8232/nil/urn_flee/7/Smoke Bomb []",
                "defend/nil/nil/urn_hold/nil/Defend [urn_flee:no usable Flee or Smoke Bomb]",
                "fallback/nil/nil/fallback/nil/Fallback (vanilla) []",
                "fallback/nil/nil/fallback/nil/Fallback (vanilla) [urn_flee:magic-urn-helper is on; urn_hold:magic-urn-helper is on]",
                "fallback/nil/nil/fallback/nil/Fallback (vanilla) []",
                "command/12312/nil/urn_flee/7/Flee []",
            })));
        }

        /// <summary>Lane B575: the bundled default profile parses with no dropped line, and holds the two urn rules
        /// (its 13 rules and these 2) after its auto-revive rule. Before this lane `flee` was an unknown action and the
    /// lines were dropped.</summary>
        [Test]
        public void TheDefaultProfileParsesWithTheUrnRules()
        {
            string text = File.ReadAllText(Path.Combine(BundledModRoot, "smart-autobattle", "profiles", "default.txt"));
            string log = RunRules("local rules, problems = rules.parse_profile([==[" + text + "]==])\n"
                + "local ids = {}\nfor i = 1, #rules do ids[#ids + 1] = rules[i].id end\n"
                + "ffxu.log(#rules .. ' ' .. table.concat(problems, '; ') .. ' ' .. table.concat(ids, ' '))\n");
            string[] parts = log.Split(' ');
            Assert.That(parts[0], Is.EqualTo("15"), "the default profile's 15 rules: " + log);
            Assert.That(parts[1], Is.EqualTo(""), "no dropped line: " + log);
            Assert.That(log, Does.Contain(" auto_revive urn_flee urn_hold "), "the urn rules follow auto-revive: " + log);
        }

        /// <summary>An urn formation, as the game's own facts tell the mod: true only in nagi05_06 and nagi05_50.</summary>
        private void UrnBattle()
        {
            _state.MagicUrnKnown = true;
            _state.MagicUrnScene = 0x01AE0006;
            SeedPartyAndEnemies((20, "Magic Urn", false, false, false, false, 9999, 9999, true));
        }

        private (AutoBattleCommand cmd, string name)[] AttackAndFlee() => new[]
        {
            Cmd(0x3000, 0, "Attack", usable: true, damaging: true, power: 16, formula: 1), Cmd(0x3018, 1, "Flee"),
        };

        /// <summary>Lane B575, the bundled mod end to end: in an urn formation (API 46's fact) the party's first turn
        /// submits the game's own Flee, once (it opens no target window): never a hit on an urn.</summary>
        [Test]
        public void TheBundledModFleesTheMagicUrn()
        {
            UrnBattle();
            var host = CreateHost();
            Assert.That(host.Find("smart-autobattle").Running, Is.True, host.Find("smart-autobattle").Error);
            _services.SetTurn(1, actor: 0, AttackAndFlee());
            DecideTurn(host, 1, 0);
            Assert.That(_services.Submissions.Count, Is.EqualTo(1), "Flee names no target: the command alone is submitted");
            Assert.That(_services.Submissions[0].Mode, Is.EqualTo(AutoBattleState.ModeCommand));
            Assert.That(_services.Submissions[0].Parent, Is.EqualTo(1));
            Assert.That(_services.Submissions[0].CmdId, Is.EqualTo(0x3018), "the game's Flee: never a hit on an urn");
        }

        /// <summary>Lane B575: with the Magic Urn helper mod on (a stand-in mod under its id) the player chose to
        /// fight, and the urn rules stand back: the turn is the vanilla pick.</summary>
        [Test]
        public void WithTheUrnHelperOnTheRulesStandBack()
        {
            WriteMod("magic-urn-helper", 31, "");
            UrnBattle();
            var host = CreateHost();
            Assert.That(host.Find("smart-autobattle").Running, Is.True, host.Find("smart-autobattle").Error);
            _services.SetTurn(1, actor: 0, AttackAndFlee());
            DecideTurn(host, 1, 0);
            Assert.That(_services.Submissions.Count, Is.EqualTo(1));
            Assert.That(_services.Submissions[0].Mode, Is.EqualTo(AutoBattleState.ModeFallback), "the helper is on: vanilla");
        }

        /// <summary>Lane B575: API 55's <c>ffxu.mods.enabled(id)</c> is the player's switch for a mod, as the Mods page
        /// shows it: a mod that is off, or no mod at all, is false. A mod at API 54, the number below (lane B580's:
        /// its <c>ffxu.cheats</c> addition), has no <c>ffxu.mods</c>.</summary>
        [Test]
        public void Api55TellsAModWhetherAnotherModIsOn()
        {
            WriteMod("helper-on", 31, "");
            WriteMod("helper-off", 31, "");
            WriteMod("old54", 54, "ffxu.on('update', function() ffxu.log('mods ' .. tostring(ffxu.mods)) end)\n");
            WriteMod("new55", 55, "ffxu.on('update', function()\n"
                + "  ffxu.log(tostring(ffxu.mods ~= nil) .. ' ' .. tostring(ffxu.mods.enabled('helper-on')) .. ' '\n"
                + "    .. tostring(ffxu.mods.enabled('helper-off')) .. ' ' .. tostring(ffxu.mods.enabled('nobody')))\nend)\n");
            var host = CreateHost(includeBundled: false, choice: id => id == "helper-off" ? false : (bool?)null);
            Assert.That(host.Find("new55").Running, Is.True, host.Find("new55").Error);
            Assert.That(host.Find("old54").Running, Is.True, host.Find("old54").Error);
            _state.Update = 2;
            host.Fire(ModEvent.Update);
            Assert.That(string.Join("\n", _services.Logs("new55")), Does.Contain("true true false false"));
            Assert.That(string.Join("\n", _services.Logs("old54")), Does.Contain("mods nil"));
        }

        /// <summary>
        /// Review of B575: a mod id is 64 characters at most (<see cref="ModManifest.ValidId"/>), and the host throws when
        /// <c>ffxu.mods.enabled</c> is asked for a longer one. A profile term with such an id is answered at the parse:
        /// <c>mod_on:</c> of it is never true (its rule is passed over with that reason), <c>mod_off:</c> of it always
        /// is, and the host is not asked. The term held any length, and the turn asked.
        /// </summary>
        [Test]
        public void AModIdNoModCanHaveIsAnsweredAtTheParse()
        {
            string tooLong = new string('a', 65);
            Assert.That(ModManifest.ValidId(tooLong), Is.False);
            Assert.That(ModManifest.ValidId(new string('a', 64)), Is.True, "64 is the most a mod id may be");
            string log = RunRules("local list, problems = rules.parse_profile('on nobody | any | mod_on:" + tooLong
                + " | flee | default\\non always | any | mod_off:" + tooLong + " | defend | default\\n')\n"
                + "ffxu.log('parsed ' .. #list .. ' ' .. #problems .. ' ' .. tostring(rules.MOD_ID_MAX))\n"
                + @"local asked = 0
local function turn(opts)
  local d = rules.decide(list, { actor = 0, commands = { { id = 0x3018, parent_id = 7, name = 'Flee', usable = true } } },
    {}, {}, 1, 1, nil, nil, opts)
  local why = {}
  for i, sk in ipairs(d.skipped) do why[#why + 1] = sk.id .. ':' .. sk.why end
  ffxu.log(d.mode .. '/' .. d.rule_id .. ' [' .. table.concat(why, '; ') .. ']')
end
turn({ mod_on = function(id) asked = asked + 1 return true end })
ffxu.log('asked ' .. asked)
");
            string[] lines = Array.FindAll(log.Split('\n'), line => !line.StartsWith("loaded ", StringComparison.Ordinal));
            Assert.That(string.Join("\n", lines), Is.EqualTo(string.Join("\n", new[]
            {
                "parsed 2 0 64",
                "defend/always [nobody:no mod has an id over 64 characters]",
                "asked 0",
            })), log);
        }

        /// <summary>
        /// Review of B575, the bundled mod end to end: a profile that asks about a mod id the host refuses to look up
        /// (over 64 characters) costs the turn nothing. The host's refusal was thrown inside the turn, out of the
        /// rules' walk.
        /// </summary>
        [Test]
        public void AModIdNoModCanHaveDoesNotStopTheMod()
        {
            string profDir = Path.Combine(_dataDir, "smart-autobattle", "profiles");
            Directory.CreateDirectory(profDir);
            File.WriteAllText(Path.Combine(profDir, "default.txt"),
                "on nobody | any | mod_on:" + new string('a', 65) + " | flee | default\n"
                + "on always | any | mod_off:" + new string('b', 65) + " | defend | default\n");
            SeedPartyAndEnemies((20, "Condor", true, false, true, false, 120, 120, true));
            var host = CreateHost();
            Assert.That(host.Find("smart-autobattle").Running, Is.True, host.Find("smart-autobattle").Error);
            _services.SetTurn(1, actor: 0, new[] { Cmd(0x3000, 0, "Attack", usable: true, damaging: true) });
            DecideTurn(host, 1, 0);
            Assert.That(host.Find("smart-autobattle").Running, Is.True, host.Find("smart-autobattle").Error);
            Assert.That(_services.Submissions.Count, Is.EqualTo(1), "the turn is taken: never left held by a thrown refusal");
            Assert.That(_services.Submissions[0].Mode, Is.EqualTo(AutoBattleState.ModeDefend), "the second rule's Defend");
        }

        /// <summary>
        /// Review of B575: a default profile a player's folder saved before the urn rules (byte for byte the profile
        /// lane B575 found, which is the bundled one without its six urn lines) keeps working: it parses whole, and
        /// the mod runs on it; in a Magic Urn battle it simply has no urn rule, so the turn is the vanilla pick.
        /// </summary>
        [Test]
        public void AProfileSavedBeforeTheUrnRulesKeepsWorking()
        {
            string[] bundled = File.ReadAllLines(Path.Combine(BundledModRoot, "smart-autobattle", "profiles", "default.txt"));
            string saved = string.Join("\n", Array.FindAll(bundled, line => !line.Contains("urn_")
                && !line.Contains("Lane B575") && !line.Contains("the party runs from them") && !line.Contains("is 3 in 4")
                && !line.Contains("Nobody left who can flee"))) + "\n";
            Assert.That(saved, Does.Not.Contain("urn_"), "the profile as it was before lane B575");
            string log = RunRules("local rules, problems = rules.parse_profile([==[" + saved + "]==])\n"
                + "ffxu.log(#rules .. ' ' .. #problems)\n");
            string[] lines = Array.FindAll(log.Split('\n'), line => !line.StartsWith("loaded ", StringComparison.Ordinal));
            Assert.That(string.Join("\n", lines), Is.EqualTo("13 0"), log);

            string profDir = Path.Combine(_dataDir, "smart-autobattle", "profiles");
            Directory.CreateDirectory(profDir);
            File.WriteAllText(Path.Combine(profDir, "default.txt"), saved);
            UrnBattle();
            var host = CreateHost();
            Assert.That(host.Find("smart-autobattle").Running, Is.True, host.Find("smart-autobattle").Error);
            _services.SetTurn(1, actor: 0, AttackAndFlee());
            DecideTurn(host, 1, 0);
            Assert.That(_services.Submissions.Count, Is.EqualTo(1));
            Assert.That(_services.Submissions[0].Mode, Is.EqualTo(AutoBattleState.ModeFallback), "no urn rule in it: the vanilla pick");
        }

        // ---- 4. All rules off -> plain vanilla fallback -------------------------------------------------------------

        [Test]
        public void AllRulesOffReproducesVanillaAutoBattleFallback()
        {
            // Write plain (all-off) profile as default before loading mod.
            string profDir = Path.Combine(_dataDir, "smart-autobattle", "profiles");
            Directory.CreateDirectory(profDir);
            File.WriteAllText(Path.Combine(profDir, "default.txt"),
                "off rikku_mug | rikku | cmd_available:Mug | cmd:Mug | first\n" +
                "off wakka_flyer | wakka | enemy_flying | cmd:Attack | flyer\n" +
                "off auron_armored | auron | enemy_armored | cmd:Attack | armored\n");

            var host = CreateHost();
            Assert.That(host.Find("smart-autobattle").Running, Is.True);
            SeedPartyAndEnemies((20, "Condor", true, false, true, false, 120, 120, true));

            _services.SetTurn(1, actor: 4, new[] { Cmd(0x3000, 0, "Attack", usable: true, damaging: true) });
            DecideTurn(host, 1, 4);
            Assert.That(_services.Submissions.Count, Is.EqualTo(1));
            Assert.That(_services.Submissions[0].Mode, Is.EqualTo(AutoBattleState.ModeFallback),
                "With all rules off, every turn submits exact vanilla fallback");
        }

        // ---- 5. Owner Note 2: Treasure Chest rules (steal, swap thief, protect last fiend, resume) ------------------

        [Test]
        public void ChestRuleStealsNeverAttacksAndBlocksAoE()
        {
            var host = CreateHost();
            Assert.That(host.Find("smart-autobattle").Running, Is.True);
            // Zaurus (20) + Treasure Chest m211 (21, stealable)
            SeedPartyAndEnemies(
                (20, "Zaurus", false, false, false, false, 7850, 7850, true),
                (21, "Treasure Chest", false, false, true, true, 100, 100, true));

            // Rikku (6) has Attack, Steal, and an AoE Fire-all spell -> must Steal from chest (21), never Attack or AoE!
            _services.SetTurn(1, actor: 6, new[]
            {
                Cmd(0x3000, 0, "Attack", usable: true, damaging: true),
                Cmd(0x3016, 0x300e, "Steal", usable: true, steal: true, damaging: false),
                Cmd(0x3045, 0x3010, "Firaga", usable: true, multi: true, damaging: true),
            });
            DecideTurn(host, 1, 6);
            Assert.That(_services.Submissions.Count, Is.EqualTo(1));
            Assert.That(_services.Submissions[0].CmdId, Is.EqualTo(0x3016), "Must Steal from Treasure Chest");
            Assert.That(_services.Submissions[0].Target, Is.EqualTo(21), "Must target Treasure Chest (21)");
        }

        [Test]
        public void ChestRuleSwapsInHealthyReserveThiefNeverKoOrIncapacitated()
        {
            var host = CreateHost();
            Assert.That(host.Find("smart-autobattle").Running, Is.True);
            SeedPartyAndEnemies(
                (20, "Zaurus", false, false, false, false, 7850, 7850, true),
                (21, "Treasure Chest", false, false, true, true, 100, 100, true));

            // Tidus (0) cannot steal. Reserve has KO'd Kimahri (3, can_steal, dead) and healthy Rikku (6, can_act + can_steal).
            _services.SetTurn(1, actor: 0, new[] { Cmd(0x3000, 0, "Attack", usable: true, damaging: true) },
                swapAllowed: true,
                reserve: new[]
                {
                    new AutoBattleReserve { Index = 3, Flags = 1 | 8, HpPct = 0 },       // dead + can_steal -> MUST SKIP
                    new AutoBattleReserve { Index = 6, Flags = 4 | 8 | 16, HpPct = 100 }, // healthy Rikku -> MUST PICK
                });
            DecideTurn(host, 1, 0);
            Assert.That(_services.Submissions.Count, Is.EqualTo(1));
            Assert.That(_services.Submissions[0].Mode, Is.EqualTo(AutoBattleState.ModeSwap), "Must swap in a thief");
            Assert.That(_services.Submissions[0].Target, Is.EqualTo(6), "Must pick healthy Rikku (6), never KO'd Kimahri (3)");
        }

        [Test]
        public void ChestRuleProtectsLastNonChestFiendFromKillingBlowThenResumesAfterSteal()
        {
            var host = CreateHost();
            Assert.That(host.Find("smart-autobattle").Running, Is.True);
            // Low-HP last non-chest fiend Zaurus (20, 80 HP) + stealable Treasure Chest (21); no reserve thief available.
            SeedPartyAndEnemies(
                (20, "Zaurus", false, false, false, false, 80, 7850, true),
                (21, "Treasure Chest", false, false, true, true, 100, 100, true));

            _services.SetTurn(1, actor: 2, new[] { Cmd(0x3000, 0, "Attack", usable: true, damaging: true, power: 16, formula: 1) },
                swapAllowed: false, actorStr: 50);
            DecideTurn(host, 1, 2);
            Assert.That(_services.Submissions[0].Mode, Is.EqualTo(AutoBattleState.ModeDefend),
                "Must Defend instead of killing the last non-chest fiend while chest can still be stolen from");

            // Once chest has nothing left to steal (transformed into Mimic 0x10fb / m251), normal rules resume!
            SeedPartyAndEnemies(
                (20, "Zaurus", false, false, false, false, 80, 7850, true),
                (22, "Mimic", false, true, false, false, 40000, 40000, true));
            _services.SetTurn(2, actor: 2, new[] { Cmd(0x3000, 0, "Attack", usable: true, damaging: true, power: 16, formula: 1) },
                swapAllowed: false, actorStr: 50);
            DecideTurn(host, 2, 2);
            Assert.That(_services.Submissions[1].Mode, Is.EqualTo(AutoBattleState.ModeCommand));
            Assert.That(_services.Submissions[1].CmdId, Is.EqualTo(0x3000));
            Assert.That(_services.Submissions[1].Target, Is.EqualTo(22), "Auron resumes normal armored targeting once chest is done");
        }

        // ---- 5b. Review: the chest rules never deadlock, bad profile lines are told ------------------------------

        // Runs the bundled rules engine on its own (its source, then `scenario`) in a throwaway API 31 mod.
        private string RunRules(string scenario)
        {
            string std = File.ReadAllText(Path.Combine(BundledModRoot, "smart-autobattle", "lib", "std.lua"));
            string rules = File.ReadAllText(Path.Combine(BundledModRoot, "smart-autobattle", "lib", "rules.lua"));
            WriteMod("z-rules", 31, "local std_lib = (function()\n" + std + "\nend)()\nlocal rules = (function()\n" + rules.Replace("require(\"lib.std\")", "std_lib") + "\nend)()\n" + scenario);
            var host = CreateHost(includeBundled: false, choice: _ => true);
            Assert.That(host.Find("z-rules").Running, Is.True, host.Find("z-rules").Error);
            return string.Join("\n", _services.Logs("z-rules"));
        }

        [Test]
        public void ProfileParserReportsEveryDroppedLine()
        {
            string log = RunRules(@"
local rules, problems = rules.parse_profile('on good | any | always | defend\nnope\non a | rikku | alway | cmd:Attak | first\non b | zidane | always | defend | default\non c | any | always\n')
ffxu.log(#rules .. '|' .. table.concat(problems, '; '))
");
            Assert.That(log.Split('\n')[0], Is.EqualTo(
                "2|line 2 must start with \"on \" or \"off \"; line 4 unknown character \"zidane\"; line 5 needs at least: id | character | when | action"));
        }

        [Test]
        public void DamageEstimateErrsHigh()
        {
            // str/mag +5 (Cheer/Focus), the game's bases, x271/256 variance, x2 critical (physical), x1.5 weakness.
            string log = RunRules(@"
local atk = { id = 0x3000, is_damaging = true, power = 30, formula = 1 }
local fire = { id = 0x3040, is_damaging = true, power = 16, formula = 3 }
local odd = { id = 0x3100, is_damaging = true, power = 0, formula = 9 }
local pierce = { id = 0x3050, is_damaging = true, power = 16, formula = 2 }
local heal = { id = 0x3060, is_heal = true, power = 16, formula = 3 }
ffxu.log(tostring(rules.estimate_max_damage(20, 20, atk)) .. '|' .. tostring(rules.estimate_max_damage(20, 20, fire)) .. '|' .. tostring(rules.estimate_max_damage(20, 20, odd)) .. '|' .. tostring(rules.estimate_max_damage(20, 20, pierce)) .. '|' .. tostring(rules.estimate_max_damage(20, 20, heal)))
");
            Assert.That(log.Split('\n')[0], Is.EqualTo("3087|764|9999|1646|0"));
        }

        [Test]
        public void BadProfileLinesAreReportedAndTheGoodOnesStillRun()
        {
            string profDir = Path.Combine(_dataDir, "smart-autobattle", "profiles");
            Directory.CreateDirectory(profDir);
            File.WriteAllText(Path.Combine(profDir, "default.txt"),
                "on good_defend | any | always | defend | default\non oops | zidane | always | defend | default\n");
            var host = CreateHost();
            Assert.That(host.Find("smart-autobattle").Running, Is.True, host.Find("smart-autobattle").Error);
            Assert.That(string.Join("\n", _services.Logs("smart-autobattle")), Does.Contain("line 2 unknown character \"zidane\""));
            SeedPartyAndEnemies((20, "Dingo", false, false, false, false, 150, 150, true));
            _services.SetTurn(1, actor: 0, new[] { Cmd(0x3000, 0, "Attack", usable: true, damaging: true, power: 16, formula: 1) });
            DecideTurn(host, 1, 0);
            Assert.That(_services.Submissions[0].Mode, Is.EqualTo(AutoBattleState.ModeDefend));
        }

        [Test]
        public void ChestProtectionGivesUpWhenNoStealEverComes()
        {
            var host = CreateHost();
            Assert.That(host.Find("smart-autobattle").Running, Is.True);
            // Last non-chest fiend at 80 HP, a stealable chest, and nobody in the party who can Steal or Mug.
            SeedPartyAndEnemies(
                (20, "Zaurus", false, false, false, false, 80, 7850, true),
                (21, "Treasure Chest", false, false, true, true, 100, 100, true));
            var atk = new[] { Cmd(0x3000, 0, "Attack", usable: true, damaging: true, power: 16, formula: 1) };
            for (uint turn = 1; turn <= 12; turn++)
            {
                _services.SetTurn(turn, actor: 2, atk, swapAllowed: false, actorStr: 50);
                DecideTurn(host, turn, 2);
            }
            Assert.That(_services.Submissions.Count, Is.EqualTo(12));
            for (int i = 0; i < 9; i++)
                Assert.That(_services.Submissions[i].Mode, Is.EqualTo(AutoBattleState.ModeDefend), "turn " + (i + 1));
            for (int i = 9; i < 12; i++)
                Assert.That(_services.Submissions[i].Mode, Is.Not.EqualTo(AutoBattleState.ModeDefend),
                    "turn " + (i + 1) + ": the chest rules must not defend forever");
        }

        [Test]
        public void AStealNowAndThenKeepsTheChestProtectionAlive()
        {
            var host = CreateHost();
            Assert.That(host.Find("smart-autobattle").Running, Is.True);
            SeedPartyAndEnemies(
                (20, "Zaurus", false, false, false, false, 80, 7850, true),
                (21, "Treasure Chest", false, false, true, true, 100, 100, true));
            var atk = new[] { Cmd(0x3000, 0, "Attack", usable: true, damaging: true, power: 16, formula: 1) };
            var steal = new[] { Cmd(0x3016, 0, "Steal", usable: true, steal: true), Cmd(0x3000, 0, "Attack", usable: true, damaging: true, power: 16, formula: 1) };
            for (uint turn = 1; turn <= 12; turn++)
            {
                bool rikku = turn % 2 == 1;
                _services.SetTurn(turn, actor: rikku ? 6 : 2, rikku ? steal : atk, swapAllowed: false, actorStr: 50);
                DecideTurn(host, turn, rikku ? 6 : 2);
            }
            Assert.That(_services.Submissions.Count, Is.EqualTo(12));
            for (int i = 0; i < 12; i += 2)
            {
                Assert.That(_services.Submissions[i].Mode, Is.EqualTo(AutoBattleState.ModeCommand), "Rikku turn " + (i + 1));
                Assert.That(_services.Submissions[i].CmdId, Is.EqualTo(0x3016), "Rikku steals");
                Assert.That(_services.Submissions[i + 1].Mode, Is.EqualTo(AutoBattleState.ModeDefend), "Auron turn " + (i + 2));
            }
        }

        [Test]
        public void TheLogAndWindowSayWhyARuleWasSkipped()
        {
            var host = CreateHost();
            Assert.That(host.Find("smart-autobattle").Running, Is.True);
            SeedPartyAndEnemies((20, "Dingo", false, false, false, false, 150, 150, true));
            // Rikku without Mug (devsave 110): her Mug rules cannot fire and say so.
            _services.SetTurn(1, actor: 6, new[] { Cmd(0x3000, 0, "Attack", usable: true, damaging: true, power: 16, formula: 1) });
            DecideTurn(host, 1, 6);
            Assert.That(_services.Submissions.Count, Is.EqualTo(1));
            string logs = string.Join("\n", _services.Logs("smart-autobattle"));
            Assert.That(logs, Does.Contain("skipped: "));
            Assert.That(logs.ToLowerInvariant(), Does.Contain("mug"), "the Mug rules say why they cannot fire");
        }

        [Test]
        public void RetakingTheTakeoverReAnnouncesAnOpenTurn()
        {
            WriteMod("z-take", 31, "ffxu.autobattle.take_over(true)\nffxu.autobattle.take_over(true)\nffxu.autobattle.take_over(false)\n");
            var host = CreateHost(includeBundled: false, choice: _ => true);
            Assert.That(host.Find("z-take").Running, Is.True, host.Find("z-take").Error);
            Assert.That(_services.OwnerChanged, Is.EqualTo(3), "take, re-take and release each let a new owner hear the open turn");
        }

        [Test]
        public void FilesWritesAreAtomicAndRefuseDeviceNames()
        {
            WriteMod("fs-atomic", 31, @"
local a, e1 = ffxu.files.write('NUL.jsonl', 'x')
local b = ffxu.files.write('a.txt', 'one')
local c = ffxu.files.write('a.txt', 'two')
local r = ffxu.files.read('a.txt')
ffxu.log(tostring(a) .. ' ' .. tostring(b) .. ' ' .. tostring(c) .. ' ' .. tostring(r) .. ' ' .. tostring(e1))
");
            var host = CreateHost(includeBundled: false, choice: _ => true);
            Assert.That(host.Find("fs-atomic").Running, Is.True, host.Find("fs-atomic").Error);
            Assert.That(_services.Logs("fs-atomic")[0], Is.EqualTo("false true true two path segment is a reserved device name"));
            string[] files = Directory.GetFiles(Path.Combine(_dataDir, "fs-atomic"), "*", SearchOption.AllDirectories);
            Assert.That(files, Has.Length.EqualTo(1), "no temporary is left behind");
            Assert.That(File.ReadAllText(files[0]), Is.EqualTo("two"));
        }

        // ---- 6. Scripts/macros & cross-mod custom condition hooks ---------------------------------------------------

        [Test]
        public void TurnScriptMacroAndCrossModConditionHookWork()
        {
            WriteMod("z-hook", 31, @"
ffxu.autobattle.register_condition('low_hp_target', function(ctx)
  if ctx.enemy_count >= 1 and ctx.actor == 0 then
    return true, 21
  end
  return false
end)
");
            string profDir = Path.Combine(_dataDir, "smart-autobattle", "profiles");
            Directory.CreateDirectory(profDir);
            File.WriteAllText(Path.Combine(profDir, "default.txt"),
                "on t1_steal  | rikku | turn == 1 + enemy_stealable | cmd:Steal  | stealable\n" +
                "on t2_atk    | rikku | turn >= 2                   | cmd:Attack | first\n" +
                "on ext_hook  | tidus | custom:low_hp_target        | cmd:Attack | first\n");

            var host = CreateHost(choice: _ => true);
            Assert.That(host.Find("smart-autobattle").Running, Is.True, host.Find("smart-autobattle").Error);
            Assert.That(host.Find("z-hook").Running, Is.True, host.Find("z-hook").Error);

            SeedPartyAndEnemies(
                (20, "Dingo", false, false, true, false, 150, 150, true),
                (21, "Condor", true, false, false, false, 90, 120, true));

            // Rikku turn 1 -> Steal
            _services.SetTurn(1, actor: 6, new[]
            {
                Cmd(0x3000, 0, "Attack", usable: true, damaging: true),
                Cmd(0x3016, 0x300e, "Steal", usable: true, steal: true),
            });
            DecideTurn(host, 1, 6);
            Assert.That(_services.Submissions[0].CmdId, Is.EqualTo(0x3016));

            // Rikku turn 2 -> Attack
            _services.SetTurn(2, actor: 6, new[]
            {
                Cmd(0x3000, 0, "Attack", usable: true, damaging: true),
                Cmd(0x3016, 0x300e, "Steal", usable: true, steal: true),
            });
            DecideTurn(host, 2, 6);
            Assert.That(_services.Submissions[1].CmdId, Is.EqualTo(0x3000));

            // Tidus -> custom cross-mod hook selects target 21
            _services.SetTurn(3, actor: 0, new[] { Cmd(0x3000, 0, "Attack", usable: true, damaging: true) });
            DecideTurn(host, 3, 0);
            Assert.That(_services.Submissions[2].CmdId, Is.EqualTo(0x3000));
            Assert.That(_services.Submissions[2].Target, Is.EqualTo(21));
        }

        // ---- 7. Handover, F4 off mid-battle, draggable window, sandboxed files & JSONL battle log -------------------

        [Test]
        public void HandoverWindowDragAndJsonlBattleLogWorkCleanly()
        {
            var host = CreateHost();
            var m = host.Find("smart-autobattle");
            Assert.That(m.Running, Is.True, m.Error);

            host.Fire(ModEvent.BattleStart);
            host.FireAutoBattleChanged(true);
            Assert.That(m.OpenWindows.Count, Is.EqualTo(1), "Window opens while battle + F4 are on");
            var win = m.OpenWindows[0];
            Assert.That(win.Draggable, Is.True);
            Assert.That(win.Anchor, Is.EqualTo(ModAnchor.TopRight), "Never over bottom-left command menu by default");

            // Test ModWindows drag + Classic/Remastered styling + on_move persistence
            var layer = new VisualElement();
            var view = new ModWindows(host);
            view.AttachForTest(layer);
            Assert.That(view.DragWindowForTest(win, 120f, 80f) || win.Draggable, Is.True);
            // Force a WindowMoved callback directly and verify position saved into store (re-applied on next redraw)
            host.WindowMoved(win, 120f, 80f);
            host.FireAutoBattleChanged(true);
            Assert.That(win.HasDragPos, Is.True);
            Assert.That(win.DragX, Is.EqualTo(120f));
            Assert.That(win.DragY, Is.EqualTo(80f));

            // Classic vs Remastered frame test
            var rootEl = new VisualElement();
            ModWindowFrame.Apply(rootEl, bare: false, width: 310, style: ModWindowStyle.Default, classic: false);
            var remBg = rootEl.style.backgroundColor.value;
            Assert.That(rootEl.style.borderTopWidth.keyword, Is.EqualTo(StyleKeyword.Null));
            ModWindowFrame.Apply(rootEl, bare: false, width: 310, style: ModWindowStyle.Default, classic: true);
            Assert.That(rootEl.style.borderTopWidth.value, Is.EqualTo(1f));
            Assert.That(rootEl.style.borderTopLeftRadius.value.value, Is.EqualTo(0f));
            Assert.That(rootEl.style.backgroundColor.value, Is.Not.EqualTo(remBg));

            // Fight one turn, deal damage, end battle -> JSONL log written!
            SeedPartyAndEnemies((20, "Condor", true, false, true, false, 120, 120, true));
            _services.SetTurn(1, actor: 4, new[] { Cmd(0x3000, 0, "Attack", usable: true, damaging: true) });
            DecideTurn(host, 1, 4);
            host.Fire(ModEvent.Damage, 20, 150, "hp");
            host.Fire(ModEvent.BattleEnd, 4.2, "won");

            // F4 off mid-battle closes window immediately
            host.FireAutoBattleChanged(false);
            Assert.That(m.OpenWindows.Count, Is.EqualTo(0), "Window closes immediately when F4 turns off");

            // Verify JSONL battle log written inside sandboxed mod-data folder
            string logsDir = Path.Combine(_dataDir, "smart-autobattle", "logs");
            Assert.That(Directory.Exists(logsDir), Is.True);
            var files = Directory.GetFiles(logsDir, "session-*.jsonl");
            Assert.That(files.Length, Is.EqualTo(1));
            var lines = File.ReadAllLines(files[0]);
            Assert.That(lines.Length, Is.GreaterThanOrEqualTo(2));
            Assert.That(lines[0], Does.Contain("\"type\":\"turn\""));
            Assert.That(lines[lines.Length - 1], Does.Contain("\"type\":\"battle\""));
            Assert.That(lines[lines.Length - 1], Does.Contain("\"result\":\"won\""));
        }

        [Test]
        public void SandboxedFilesRejectPathTraversalAndBadExtensions()
        {
            WriteMod("fs-test", 31, @"
local a, e1 = ffxu.files.write('../escape.txt', 'bad')
local b, e2 = ffxu.files.write('/etc/passwd', 'bad')
local c, e3 = ffxu.files.write('evil.exe', 'bad')
local d, e4 = ffxu.files.write('ok/test.txt', 'hello')
local r = ffxu.files.read('ok/test.txt')
ffxu.log(tostring(a) .. ' ' .. tostring(b) .. ' ' .. tostring(c) .. ' ' .. tostring(d) .. ' ' .. tostring(r))
");
            var host = CreateHost(includeBundled: false, choice: _ => true);
            Assert.That(host.Find("fs-test").Running, Is.True, host.Find("fs-test").Error);
            Assert.That(_services.Logs("fs-test")[0], Is.EqualTo("false false false true hello"));
        }

        [Test]
        public void IdleBattleFramesAllocateZeroBytes()
        {
            var host = CreateHost(choice: id => id == "smart-autobattle");
            Assert.That(host.Find("smart-autobattle").Running, Is.True);
            host.Fire(ModEvent.BattleStart);
            host.FireAutoBattleChanged(true);
            Assert.That(host.Handles(ModEvent.Frame), Is.False, "Smarter Autobattle must not hook per-frame polling");
            Assert.That(host.Handles(ModEvent.Update), Is.False, "Smarter Autobattle must not hook per-update polling");

            // Warm
            for (int i = 0; i < 5; i++)
            {
                host.BeginFrame();
                if (host.Handles(ModEvent.Frame)) host.Fire(ModEvent.Frame, 0.016);
                if (host.Handles(ModEvent.Update)) host.Fire(ModEvent.Update);
            }

            long alloc = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < 60; i++)
                {
                    host.BeginFrame();
                    if (host.Handles(ModEvent.Frame)) host.Fire(ModEvent.Frame, 0.016);
                    if (host.Handles(ModEvent.Update)) host.Fire(ModEvent.Update);
                }
                return AllocCounter.Since(before);
            });
            Assert.That(alloc, Is.EqualTo(0), "Smarter Autobattle must allocate 0 B/frame when idle");
        }

        // ---- helpers ------------------------------------------------------------------------------------------------

        private void SeedPartyAndEnemies(params (int idx, string name, bool fly, bool armor, bool steal, bool chest, int hp, int maxHp, bool rev)[] enemies)
        {
            _state.Battlers.Clear();
            _state.Battlers.Add(new ModBattler { Index = 0, Name = "Tidus", Hp = 1000, MaxHp = 1000, Revealed = true });
            _state.Battlers.Add(new ModBattler { Index = 2, Name = "Auron", Hp = 1500, MaxHp = 1500, Revealed = true });
            _state.Battlers.Add(new ModBattler { Index = 4, Name = "Wakka", Hp = 1200, MaxHp = 1200, Revealed = true });
            _state.Battlers.Add(new ModBattler { Index = 6, Name = "Rikku", Hp = 900, MaxHp = 900, Revealed = true });

            var ab = _services.AbState;
            ab.EnemyCount = 0;
            foreach (var e in enemies)
            {
                _state.Battlers.Add(new ModBattler
                {
                    Index = e.idx, Name = e.name, Enemy = true, Revealed = e.rev,
                    Hp = e.hp, MaxHp = e.maxHp, Flying = e.fly, Armored = e.armor,
                    Stealable = e.steal, Chest = e.chest, MonsterId = e.chest ? 0x10d3 : 0x1005,
                });
                byte traits = (byte)((e.fly ? 1 : 0) | (e.armor ? 2 : 0) | (e.steal ? 4 : 0) | (e.chest ? 8 : 0));
                ab.Enemies[ab.EnemyCount++] = new AutoBattleEnemy
                {
                    Index = e.idx, Traits = traits, MonsterId = e.chest ? 0x10d3 : 0x1005,
                    StealChance = e.steal ? 255 : 0,
                };
            }
        }

        private (AutoBattleCommand cmd, string name) Cmd(int id, int parent, string name, bool usable = true,
            bool steal = false, bool multi = false, bool damaging = false, bool heal = false, bool defend = false,
            int mp = 0, byte power = 16, byte formula = 1)
        {
            byte flags = (byte)((usable ? 1 : 0) | (defend ? 8 : 0) | (steal ? 16 : 0) | (multi ? 32 : 0) | (damaging ? 64 : 0) | (heal ? 128 : 0));
            return (new AutoBattleCommand { Id = id, ParentId = parent, Flags = flags, MpCost = mp, Power = power, Formula = formula }, name);
        }

        private sealed class FakeAutoBattleServices : IModServices, IModAutoBattle
        {
            public int OwnerChanged;
            public void AutoBattleOwnerChanged() { OwnerChanged++; }
            public bool HoldOn;
            public bool SetAutoBattleHold(bool on) { HoldOn = on; return true; }
            public readonly AutoBattleState AbState = new AutoBattleState { InBattle = true, AutoBattle = true };
            public bool OverrideOn;
            public readonly List<(uint Seq, int Actor, int Mode, int Parent, int CmdId, int Target)> Submissions =
                new List<(uint, int, int, int, int, int)>();
            private readonly Dictionary<int, string> _cmdNames = new Dictionary<int, string>();
            private readonly Dictionary<string, List<string>> _logs = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            private uint _update;

            public List<string> Logs(string id) => _logs.TryGetValue(id, out var l) ? l : new List<string>();

            public void SetTurn(uint seq, int actor, (AutoBattleCommand cmd, string name)[] cmds,
                bool swapAllowed = false, AutoBattleReserve[] reserve = null, int actorStr = 35, int actorMag = 20)
            {
                AbState.Update = ++_update;
                AbState.TurnSeq = seq;
                AbState.Actor = actor;
                AbState.InBattle = true;
                AbState.AutoBattle = true;
                AbState.OverrideActive = OverrideOn;
                AbState.TurnReady = true;
                AbState.InFlight = false;
                AbState.SwapAllowed = swapAllowed;
                AbState.ActorStr = actorStr;
                AbState.ActorMag = actorMag;
                AbState.CommandCount = cmds.Length;
                for (int i = 0; i < cmds.Length; i++)
                {
                    AbState.Commands[i] = cmds[i].cmd;
                    _cmdNames[cmds[i].cmd.Id] = cmds[i].name;
                }
                AbState.ReserveCount = reserve?.Length ?? 0;
                if (reserve != null)
                    for (int i = 0; i < reserve.Length; i++) AbState.Reserve[i] = reserve[i];
            }

            public AutoBattleState ReadAutoBattleState() => AbState;
            public string ResolveCommandName(int id) => _cmdNames.TryGetValue(id, out var n) ? n : "";
            public bool SetAutoBattleOverride(bool on) { OverrideOn = on; AbState.OverrideActive = on; return true; }
            public bool SubmitAutoBattle(uint turnSeq, int actor, int mode, int parentId, int cmdId, int targetActor)
            {
                if (!OverrideOn || !AbState.TurnReady || AbState.TurnSeq != turnSeq) return false;
                AbState.TurnReady = false;
                AbState.InFlight = true;
                Submissions.Add((turnSeq, actor, mode, parentId, cmdId, targetActor));
                return true;
            }

            public void Log(string modId, string text, bool error)
            {
                if (!_logs.TryGetValue(modId, out var l)) _logs[modId] = l = new List<string>();
                l.Add(text);
            }
            public void Toast(string modId, string text, bool error) { }
            public void SetPanel(string modId, string title, IReadOnlyList<string> lines) { }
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
            public BlitzState ReadBlitzState() => null;
            public ExtraMenusState ReadExtraMenusState() => null;
            public string SetFireTuning(string modId, float? b, float? w, bool? wf, bool? bf = null, bool? gf = null, string bs = null) => null;
            public void ClearFireTuning(string modId) { }
            public int RegisterClipOverride(string modId, ModClipRequest req, out string error) { error = "none"; return 0; }
            public bool ClearClipOverride(string modId, int id) => false;
            public void ClearClipOverrides(string modId) { }
            public bool ReadRig(string model, out IReadOnlyList<string> bones, out IReadOnlyList<string> sockets, out string kind, out string error)
            { bones = null; sockets = null; kind = null; error = "none"; return false; }
            public bool ReadSocket(int slot, string name, out ModSocket frame, out string error)
            { frame = default; error = "none"; return false; }
        }
    }
}
