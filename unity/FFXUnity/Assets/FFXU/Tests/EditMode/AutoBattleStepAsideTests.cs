// FFXU (lane mp-autobattle-step-aside): the auto-battle takeover steps aside by itself while battles are shared with other
// players' games, and comes back by itself (mod API 70): the host's rules, the bundled Smarter Autobattle, and it together with
// the bundled multiplayer mod.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Interop;
using FFXU.Modding;
using FFXU.Modding.Net;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Field;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class AutoBattleStepAsideTests
    {
        private const string Sab = "smart-autobattle", Mp = "multiplayer";

        /// <summary>The game behind the mods: its auto-battle, its shared battles, its random battles.</summary>
        private sealed class Services : ModBattleSyncServices, IModServices, IModAutoBattle, IModEncounters
        {
            public readonly List<(string Mod, string Text)> Lines = new List<(string, string)>();
            void IModServices.Log(string modId, string text, bool error) { Lines.Add((modId, text)); Log(modId, text, error); }
            public string[] Of(string mod) => Lines.Where(l => l.Mod == mod).Select(l => l.Text).ToArray();
            /// <summary>What a mod heard of autobattle_suspended, in order.</summary>
            public string Told(string mod = "auto") => string.Join(" ", Of(mod).Where(l => l.StartsWith("told ", StringComparison.Ordinal)).Select(l => l.Substring(5)));

            public bool OverrideOn, HoldOn;
            public int OwnerChanged;
            public readonly List<(uint Seq, int Mode)> Submitted = new List<(uint, int)>();
            public readonly AutoBattleState Ab = new AutoBattleState { InBattle = true, AutoBattle = true };
            public AutoBattleState ReadAutoBattleState() => Ab;
            public string ResolveCommandName(int id) => id == 0x3000 ? "Attack" : "";
            /// <summary>As ModRuntime has it: without a game it can be let go of, and not taken.</summary>
            public bool SetAutoBattleOverride(bool on)
            {
                if (NoGame && on) return false;
                OverrideOn = Ab.OverrideActive = on;
                return true;
            }
            public bool SetAutoBattleHold(bool on) { HoldOn = on && OverrideOn; return true; }
            public void AutoBattleOwnerChanged() => OwnerChanged++;
            public bool SubmitAutoBattle(uint turnSeq, int actor, int mode, int parentId, int cmdId, int targetActor)
            {
                if (!OverrideOn || !Ab.TurnReady || Ab.TurnSeq != turnSeq) return false;
                Ab.TurnReady = false;
                Submitted.Add((turnSeq, mode));
                return true;
            }

            /// <summary>An actor of the party can choose.</summary>
            public void Turn(uint seq)
            {
                (Ab.TurnSeq, Ab.Actor, Ab.TurnReady, Ab.CommandCount) = (seq, 0, true, 1);
                Ab.Update++;
                Ab.Commands[0] = new AutoBattleCommand { Id = 0x3000, ParentId = 0, Flags = 1 | 64, Power = 16, Formula = 1 };
            }

            public ModEncounterSwitches Encounters() => new ModEncounterSwitches { Valid = true, Game = true, Gear = true, Mode = 1 };
            public void WantEncounters(bool off, bool hold) { }
            public string FieldWarp(int room, int entrance) => null;
            public FfxGame.EncounterZone EncounterZone(int room, out string why)
            {
                why = null;
                return new FfxGame.EncounterZone
                {
                    ready = true, map = 0x46,
                    groups = new[] { new FfxGame.EncounterZoneGroup { map = 0x46, rate = 10, level = "a", formations = new[] { new FfxGame.EncounterZoneFormation { id = 4, weight = 5 } } } },
                };
            }
        }

        private string _dir;
        private Services _services;
        private ModState _state;
        private ModHost _host;
        private ModNetFakeDialer _dialer;
        private NetLink _link;
        private double _ms;
        /// <summary>The player's switches; a mod that is in none is as its mod.toml has it.</summary>
        private readonly Dictionary<string, bool> _choice = new Dictionary<string, bool>();
        private BattleSyncFakeGame Game => _services.Game;

        private static string Bundled => Path.Combine(Application.streamingAssetsPath, "mods");

        [SetUp]
        public void Make()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-aside-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(_dir, "mods"));
            _choice.Clear();
            _services = new Services();
            _dialer = new ModNetFakeDialer();
            _ms = 100000;
            RemoteFigures.ClockForTest = () => _ms;
            _state = new ModState { Map = 7, Update = 1, AutoBattle = true, Control = true, HasLeader = true, LeaderModel = "c001", SceneBits = 0 };
            _host = new ModHost(_services, _state, id => _choice.TryGetValue(id, out bool on) ? on : (bool?)null, () => _ms / 1000)
            {
                MonotonicMs = () => _ms,
                NetOpen = (address, hello) => _link = new NetLink(_dialer, hello, () => 1000, () => 0.5, false),
                DataFolder = Path.Combine(_dir, "data"), StoreFolder = Path.Combine(_dir, "stores"), SettingsFolder = Path.Combine(_dir, "settings"),
            };
        }

        [TearDown]
        public void Clean()
        {
            _host.UnloadAll();
            _host.WaitNetEnd(ModNetTestRelay.LimitMs);
            RemoteFigures.ResetForTest();
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        private void Write(string id, string lua, string keys = "", int api = 31)
        {
            string folder = Path.Combine(_dir, "mods", id);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "mod.toml"), $"id = \"{id}\"\nname = \"Mod {id}\"\nversion = \"1.0\"\napi = {api}\n{keys}");
            File.WriteAllText(Path.Combine(folder, "main.lua"), lua);
        }

        /// <summary>A mod that plays the auto-battle, and says what it hears.</summary>
        private const string Auto = "assert(ffxu.autobattle.take_over(true))\n"
            + "ffxu.on('autobattle_suspended', function(on) ffxu.log('told ' .. tostring(on)) end)\nffxu.on('update', function() if BROKEN then local x = nil x.y = 1 end end)";
        /// <summary>A mod that holds the shared battle.</summary>
        private const string Sharing = "bs = ffxu.battle_sync\nlink = assert(ffxu.net.connect{ name = 'Tidus' })\nassert(bs.acquire())\n"
            + "ffxu.on('update', function() if BROKEN then local x = nil x.y = 1 end end)";
        private const string Keys = "net = true\nshared_battle = true\n";

        /// <summary>Loads "share" with its link up, beside "auto" or, with <paramref name="bundled"/>, Smarter Autobattle as it ships.</summary>
        private void Load(bool bundled = false)
        {
            Write("share", Sharing, Keys, 61);
            if (bundled)
                foreach (string other in Directory.GetDirectories(Bundled).Select(Path.GetFileName))
                    if (other != Sab) _choice[other] = false;
            if (!bundled) Write("auto", Auto);
            _host.LoadAll(Path.Combine(_dir, "mods"), bundled ? Bundled : null);
            _host.BundledRunning();
            Runs("share");
            Runs(bundled ? Sab : "auto");
            _dialer.Welcome(_link);
            Frame();
            Assert.That((_host.AutoBattleOwner, _services.OverrideOn), Is.EqualTo((bundled ? Sab : "auto", true)), "it plays the auto-battle to begin with");
        }

        private void Runs(string id) => Assert.That(_host.Find(id).Running, Is.True, id + ": " + _host.Find(id).Error);

        private void Frame(double ms = 16)
        {
            _ms += ms;
            _state.Update++;
            Game.Step();
            _link?.Pump();
            _host.BeginFrame();
            _host.PollNet();
            _host.PollBattle();
            _host.Fire(ModEvent.Frame, ms / 1000);
            _host.PollLoop();
            for (int i = 0; i < 200 && _host.TasksRunning > 0; i++) _host.ResumeTasks();
        }

        private void Frames(int n, double ms = 16) { for (; n > 0; n--) Frame(ms); }

        private string Ask(string mod, string call) =>
            _host.Find(mod).Script.DoString("local a, w = " + call + " return tostring(a) .. ' ' .. tostring(w)").String;

        private void Arm(string how = "'guest'") => Assert.That(Ask("share", "bs.arm(" + how + ")"), Is.EqualTo("true nil"));

        private void Aside(string owner = "auto")
        {
            Assert.That((_host.AutoBattleOwner, _services.OverrideOn, _services.HoldOn), Is.EqualTo(((string)null, false, false)), "the game's own auto-battle");
            Assert.That(_host.SuspendedAutoBattleOwner, Is.EqualTo(owner));
        }

        private void Back(string owner = "auto")
        {
            Assert.That((_host.AutoBattleOwner, _services.OverrideOn, _host.SuspendedAutoBattleOwner), Is.EqualTo((owner, true, (string)null)));
        }

        private void Nobodys()
        {
            Assert.That((_host.AutoBattleOwner, _services.OverrideOn, _host.SuspendedAutoBattleOwner), Is.EqualTo(((string)null, false, (string)null)));
        }

        // ---- the host ---------------------------------------------------------------------------------------------------------

        [Test]
        public void ArmingTakesTheAutoBattleBackAndDisarmingReturnsIt([Values("'host', 3", "'guest'")] string role)
        {
            Load();
            Assert.That(Ask("auto", "ffxu.autobattle.hold(true)"), Does.StartWith("true"));
            Ask("auto", "ffxu.autobattle.state()");
            Assert.That((_services.HoldOn, _host.Find("auto").AbCacheStamp != long.MinValue), Is.EqualTo((true, true)));
            Assert.That(Ask("share", "bs.status().conflict"), Is.EqualTo("nil nil"), "it is in nobody's way");
            int changed = _services.OwnerChanged;

            Arm(role);
            Aside();
            Assert.That((_services.OwnerChanged, _host.Find("auto").AbCacheStamp), Is.EqualTo((changed + 1, long.MinValue)), "an open turn is announced again, and read again");
            Assert.That(Ask("auto", "ffxu.autobattle.suspended()"), Is.EqualTo("true nil"), "true at once");
            Assert.That(_services.Told(), Is.Empty, "told in a frame, not inside the other mod's call");
            Frames(5);
            Assert.That(_services.Told(), Is.EqualTo("true"));
            Assert.That(Ask("auto", "ffxu.autobattle.take_over(true)"), Is.EqualTo("false " + ModHost.BattleSharing));
            Assert.That(Ask("auto", "ffxu.autobattle.hold(true)"), Does.StartWith("false"));
            Assert.That(Ask("auto", "ffxu.autobattle.choose(1, { mode = 'fallback' })"), Does.StartWith("false"));
            Aside();

            Arm("nil");
            Back();
            Assert.That((_services.HoldOn, _services.OwnerChanged, _host.Find("auto").AbCacheStamp), Is.EqualTo((false, changed + 2, long.MinValue)));
            Assert.That(Ask("auto", "ffxu.autobattle.suspended()"), Is.EqualTo("false nil"));
            Frames(5);
            Assert.That(_services.Told(), Is.EqualTo("true false"));
        }

        [Test]
        public void ArmingAgainWithAnotherRoleIsNoChange()
        {
            Load();
            Arm("'guest'");
            Frame();
            int changed = _services.OwnerChanged;
            foreach (string role in new[] { "'host', 1", "'host', 3", "'guest'" })
            {
                Arm(role);
                Frame();
                Aside();
            }
            Assert.That((_services.Told(), _services.OwnerChanged), Is.EqualTo(("true", changed)));
            Arm("nil");
            Back();
        }

        [Test]
        public void WhatRefusesTheSharingLeavesTheAutoBattleAlone(
            [Values("Supercharge is on", "the file mod Hard mode replaces game files", "the enemy editor's changes are in use (2 files)", "override", "game", "rules", "link")] string what)
        {
            if (what == "override")
            {
                Write("files", "assert(ffxu.data.override_file('ffx_ps2/x.bin', 'x.bin'))", api: 3);
                File.WriteAllText(Path.Combine(_dir, "mods", "files", "x.bin"), "x");
            }
            Load();
            string why = what, call = "bs.arm('host')";
            switch (what)
            {
                case "override": why = "the mod Mod files replaces game files"; break;
                case "game": Game.ArmRefused = true; why = "the game cannot share battles"; break;
                case "rules": call = "bs.arm('host', 64)"; why = "this game does not play by the rules 0x40"; break;
                case "link": _link.Close("gone", false); Frames(2); why = ModHost.BattleNoLink; break;
                default: _services.Changer = what; break;
            }
            if (what != "game" && what != "rules" && what != "link")
                Assert.That(Ask("share", "bs.status().conflict"), Is.EqualTo(why + " nil"), "still named");
            int changed = _services.OwnerChanged;
            Assert.That(Ask("share", call), Is.EqualTo("false " + why));
            Frames(3);
            Back();
            Assert.That((_services.OwnerChanged, _services.Told()), Is.EqualTo((changed, "")), "it never noticed");
        }

        /// <summary>However the sharing ends, whoever ends it.</summary>
        [Test]
        public void EveryEndOfTheSharingReturnsTheAutoBattle(
            [Values("disarm", "release", "off", "reload", "gone", "error", "switch", "link closed", "link lost", "new session", "too far behind", "abort", "esc menu")] string way)
        {
            Load();
            Arm("'host', 3");
            Frame();
            Aside();
            switch (way)
            {
                case "disarm": Arm("nil"); break;
                case "release": Assert.That(Ask("share", "bs.release()"), Is.EqualTo("true nil")); break;
                case "off": _host.SetEnabled("share", false); break;
                case "reload": Write("share", "", Keys, 61); _host.Reload("share"); break;
                case "gone": Directory.Delete(Path.Combine(_dir, "mods", "share"), true); _host.Reload("share"); break;
                case "error": _host.Find("share").Script.DoString("BROKEN = true"); _host.Fire(ModEvent.Update); Assert.That(_host.Find("share").Running, Is.False); break;
                case "switch": _services.Allowed = false; break;
                case "link closed": Ask("share", "link:close()"); break;
                case "link lost": _link.Close("gone", false); break;
                case "new session": _link.Info.Session++; break;
                case "too far behind": Game.Lost = 1; break;
                default: // the battle goes on alone, and the game does not arm for the next one
                    Game.OwnBattle();
                    Frame();
                    Assert.That(_host.Battle.Shared, Is.True);
                    Aside();
                    Game.ArmRefused = true;
                    if (way == "abort") Assert.That(Ask("share", "bs.abort('enough')"), Is.EqualTo("true nil"));
                    else Assert.That(_host.LeaveBattle(), Is.True);
                    break;
            }
            Frames(3);
            Assert.That(_host.BattleArmed, Is.False);
            Back();
            Assert.That(_services.Told(), Is.EqualTo("true false"));
        }

        /// <summary>A battle that ends or is left ends no sharing: the role stays for the next one.</summary>
        [Test]
        public void ItStaysAsideFromOneSharedBattleToTheNext()
        {
            Load();
            Arm("'host', 3");
            Game.OwnBattle();
            Frame();
            Assert.That(_host.LeaveBattle(), Is.True);
            Frames(3);
            Assert.That(_host.BattleArmed, Is.True);
            Aside();
            Assert.That(_services.Told(), Is.EqualTo("true"));
        }

        [Test]
        public void WhoLetsGoOfItMeanwhileDoesNotGetItBack([Values("take_over(false)", "off", "reload", "error")] string way)
        {
            Load();
            Arm();
            Frame();
            switch (way)
            {
                case "off": _host.SetEnabled("auto", false); break;
                case "reload": Write("auto", ""); _host.Reload("auto"); break;
                case "error": _host.Find("auto").Script.DoString("BROKEN = true"); _host.Fire(ModEvent.Update); Assert.That(_host.Find("auto").Running, Is.False); break;
                default: Assert.That(Ask("auto", "ffxu.autobattle.take_over(false)"), Is.EqualTo("true nil")); break;
            }
            Nobodys();
            Arm("nil");
            Frames(2);
            Nobodys();
        }

        [Test]
        public void UnloadingEverythingLeavesNothingBehind()
        {
            Load();
            Arm();
            _host.UnloadAll();
            Nobodys();
            Assert.That(_host.BattleArmed, Is.False);
        }

        [Test]
        public void AGameThatIsGoneTakesNothingBack()
        {
            Load();
            Arm();
            Frame();
            _services.NoGame = true;
            Frames(2);
            Assert.That(_host.BattleArmed, Is.False);
            Nobodys();
            Assert.That(_services.Told(), Is.EqualTo("true false"));
            _services.NoGame = false;
            Assert.That(Ask("auto", "ffxu.autobattle.take_over(true)"), Is.EqualTo("true nil"), "the next game: it may ask again");
        }

        [Test]
        public void ASharingBetweenTwoFramesIsToldOnceAsItStands()
        {
            Load();
            Ask("auto", "ffxu.autobattle.hold(true)");
            Arm();
            Arm("nil");
            Back();
            Assert.That(_services.HoldOn, Is.False);
            Frames(3);
            Assert.That(_services.Told(), Is.EqualTo("false"), "its hold went, so it has to hear of it");
        }

        [Test]
        public void OnlyModsThatCanTakeOverHearOfIt()
        {
            Assert.That(ModManifest.CurrentApi, Is.GreaterThanOrEqualTo(70));
            Write("old", "local ok, why = pcall(ffxu.on, 'autobattle_suspended', function() end) ffxu.log('on ' .. tostring(ok) .. ' ' .. tostring(why))", api: 30);
            Load();
            Assert.That(_services.Of("old")[0], Does.StartWith("on false").And.Contain("is mod API 31"));
        }

        [Test]
        public void NothingIsAllocatedWhileNothingChanges([Values] bool armed)
        {
            Load();
            if (armed) Arm();
            Frames(3);
            for (int i = 0; i < 60; i++) _host.PollBattle();
            long bytes = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < 60; i++) _host.PollBattle();
                return AllocCounter.Since(before);
            });
            Assert.That(bytes, Is.EqualTo(0));
        }

        /// <summary>The example of docs/modding.md, as it stands there: loaded into a sharing, it takes over afterwards.</summary>
        [Test]
        public void TheExampleInTheDocsRuns()
        {
            string docs = null;
            for (var up = new DirectoryInfo(Application.dataPath); up != null && docs == null; up = up.Parent)
                if (File.Exists(Path.Combine(up.FullName, "docs", "modding.md"))) docs = Path.Combine(up.FullName, "docs", "modding.md");
            Assert.That(docs, Is.Not.Null, "docs/modding.md above the project");
            string text = File.ReadAllText(docs).Replace("\r\n", "\n");
            int from = text.IndexOf("\n## API version 70\n", StringComparison.Ordinal);
            Assert.That(from, Is.GreaterThan(0));
            from = text.IndexOf("```lua\n", from, StringComparison.Ordinal) + 7;
            Load();
            _host.SetEnabled("auto", false);
            Arm();
            Frame();
            Write("example", text.Substring(from, text.IndexOf("```", from, StringComparison.Ordinal) - from));
            _host.Reload("example");
            Runs("example");
            Nobodys();
            Arm("nil");
            Frame();
            Back("example");
            _services.Turn(1);
            _host.FireAutoBattleTurn(1, 0);
            Assert.That(_services.Submitted, Is.EqualTo(new[] { (1u, AutoBattleState.ModeFallback) }));
            Arm();
            Frame();
            Aside("example");
            Assert.That(_services.Of("example"), Does.Contain("paused"));
            _services.Turn(2);
            _host.FireAutoBattleTurn(2, 0);
            Assert.That(_services.Submitted.Count, Is.EqualTo(1));
            Runs("example");
        }

        // ---- the bundled Smarter Autobattle, as it ships ----------------------------------------------------------------------

        private ModWindow Window(string id, string mod = Sab) => _host.Find(mod).OpenWindows.FirstOrDefault(w => w.Id == id);
        private string MenuHead => _host.Find(Sab).MenuSections.First(s => s.Id == "sab-controls").Label;
        private string MenuNote => _host.Find(Sab).MenuSections.First(s => s.Id == "sab-controls").Description;

        private void InBattle()
        {
            _state.Battle = true;
            _state.Battlers.Add(new ModBattler { Index = 0, Name = "Tidus", Hp = 1000, MaxHp = 1000, Revealed = true });
            _state.Battlers.Add(new ModBattler { Index = 20, Name = "Dingo", Enemy = true, Hp = 100, MaxHp = 100, MonsterId = 0x1005, Revealed = true });
        }

        [Test]
        public void SmarterAutobattlePutsItsBattleAwayAndGoesOnAfterwards()
        {
            InBattle();
            Load(bundled: true);
            Assert.That(Window("panel"), Is.Not.Null);
            Assert.That(MenuHead, Is.EqualTo("Controls"));
            _host.BoundKey(Sab, "pause");
            _services.Turn(1);
            _host.FireAutoBattleTurn(1, 0);
            Frame();
            Assert.That((_services.HoldOn, _services.Submitted.Count), Is.EqualTo((true, 0)), "paused: it holds the turn");

            Arm("'host', 3");
            _host.BoundKey(Sab, "step"); // before it has heard of it
            for (int i = 0; i < 20; i++) _host.ResumeTasks();
            Frame();
            Aside(Sab);
            Assert.That(Window("panel"), Is.Null);
            Assert.That(MenuHead, Does.Contain("paused during multiplayer"));

            _state.AutoBattle = false;
            _host.FireAutoBattleChanged(false);
            _state.AutoBattle = true;
            _host.FireAutoBattleChanged(true);
            _host.Fire(ModEvent.BattleStart);
            _host.Fire(ModEvent.LookChanged, "classic");
            _services.Turn(2);
            _host.FireAutoBattleTurn(2, 0);
            foreach (string key in new[] { "pause", "pause", "step" }) _host.BoundKey(Sab, key);
            Frames(3);
            Assert.That(Window("panel"), Is.Null, "neither F4 nor a new battle brings it back");
            Assert.That((_services.Submitted.Count, _services.HoldOn), Is.EqualTo((0, false)));

            Arm("nil");
            Frame();
            Back(Sab);
            Assert.That(Window("panel"), Is.Not.Null);
            Assert.That(MenuHead, Is.EqualTo("Controls"));
            _host.FireAutoBattleTurn(2, 0); // (the runtime announces the open turn again: the owner changed)
            Frames(2);
            Assert.That(_services.Submitted.Select(s => s.Seq), Is.EqualTo(new[] { 2u }));
            Runs(Sab);
            Assert.That(_services.Of(Sab), Has.None.Contains("refused").And.None.Contains("rejected"));
            Assert.That(_services.Toasts, Is.Empty, "it says so in its menu and in the log");
        }

        [Test]
        public void ADecisionOnItsWayIsDropped()
        {
            InBattle();
            Load(bundled: true);
            _services.Turn(1);
            _host.FireAutoBattleTurn(1, 0);
            _host.ResumeTasks();
            Assert.That((_host.TasksRunning, _services.Submitted.Count), Is.EqualTo((1, 0)), "in the middle of it");
            Arm();
            for (int i = 0; i < 50; i++) _host.ResumeTasks();
            Assert.That((_host.TasksRunning, _services.Submitted.Count), Is.EqualTo((0, 0)));
            Frames(2);
            Runs(Sab);
            Assert.That(_services.Of(Sab), Has.None.Contains("rejected"));
        }

        [Test]
        public void AFieldRunStopsAndItsWindowComesBack()
        {
            Load(bundled: true);
            var w = Window("autorun");
            Assert.That(w, Is.Not.Null);
            int At(string id) => Enumerable.Range(0, w.Count).First(i => w.Items[i].Id == id);
            _host.Click(w, At("ar-toggle"));
            Assert.That(_host.LoopOwner, Is.EqualTo(Sab));
            Arm();
            Frames(3);
            Assert.That((_host.LoopActive, Window("autorun")), Is.EqualTo((false, (ModWindow)null)));
            _host.Fire(ModEvent.RoomEnter, 7, 0, "Besaid");
            _host.FireAutoBattleChanged(true);
            Frame();
            Assert.That(Window("autorun"), Is.Null);
            Arm("nil");
            Frames(2);
            w = Window("autorun");
            Assert.That(w, Is.Not.Null);
            Assert.That(w.Items[At("ar-status")].Value, Is.EqualTo("Stopped: multiplayer"));
            Assert.That(_host.LoopActive, Is.False, "it does not run on by itself");
            Assert.That(_services.Toasts, Is.Empty);
        }

        [Test]
        public void TheReplaceSwitchCountsFromWhereItStandsAfterwards([Values] bool on)
        {
            Load(bundled: true);
            if (on)
            {
                Assert.That(_host.SetModSettingValue(Sab, "override_vanilla", false), Is.True);
                Nobodys();
            }
            Arm();
            Frame();
            Assert.That(_host.SetModSettingValue(Sab, "override_vanilla", on), Is.True);
            Nobodys();
            Arm("nil");
            Frame();
            if (on) Back(Sab); else Nobodys();
            Assert.That(_services.Of(Sab), Has.None.Contains("refused"));
        }

        /// <summary>With "Replace F4 auto-battle" off nothing of it is paused, and nothing goes on by itself afterwards.</summary>
        [Test]
        public void TheMenuSaysPausedOnlyWhileTheReplaceSwitchIsOn()
        {
            Load(bundled: true);
            Assert.That(_host.SetModSettingValue(Sab, "override_vanilla", false), Is.True);
            Arm();
            Frame();
            foreach (bool on in new[] { false, true, false })
            {
                Assert.That(_host.SetModSettingValue(Sab, "override_vanilla", on), Is.True);
                Frame();
                Assert.That(MenuHead, on ? Is.EqualTo("Controls - paused during multiplayer") : Is.EqualTo("Controls"));
                Assert.That(MenuNote.Contains("goes on by itself afterwards"), Is.EqualTo(on), MenuNote);
            }
            Runs(Sab);
        }

        [Test]
        public void SmarterAutobattleSwitchedOffMeanwhileStaysOffAndSwitchedOnTakesOver([Values] bool on)
        {
            Load(bundled: true);
            Arm();
            Frame();
            _host.SetEnabled(Sab, false);
            Nobodys();
            if (on)
            {
                _host.SetEnabled(Sab, true);
                Runs(Sab);
                Frame();
                Nobodys();
                Assert.That(MenuHead, Does.Contain("paused during multiplayer"), "loaded into it");
            }
            Arm("nil");
            Frame();
            if (on) Back(Sab); else Nobodys();
            Assert.That(_services.Of(Sab), Has.None.Contains("refused"));
        }

        [Test]
        public void SmarterAutobattleTakesTheNextGameOver()
        {
            Load(bundled: true);
            Arm();
            Frame();
            _services.NoGame = true;
            Frames(2);
            Nobodys();
            _services.NoGame = false;
            InBattle();
            _host.Fire(ModEvent.BattleStart);
            Back(Sab);
        }

        [Test]
        public void ASharedBattleIsNotLogged()
        {
            string[] Logs() => Directory.Exists(_host.DataFolder) ? Directory.GetFiles(_host.DataFolder, "*.jsonl", SearchOption.AllDirectories) : new string[0];
            Load(bundled: true);
            void Battle()
            {
                InBattle();
                _host.Fire(ModEvent.BattleStart);
                _host.Fire(ModEvent.Damage, 20, 50, "hp"); // (a battle in which nothing happened is never logged)
                _host.Fire(ModEvent.BattleEnd, 3, "victory");
                _state.Battle = false;
                _state.Battlers.Clear();
                Frame();
            }
            Arm();
            Frame();
            Battle();
            Assert.That(Logs(), Is.Empty);
            Arm("nil");
            Frame();
            Battle();
            Assert.That(Logs().Length, Is.EqualTo(1));
        }

        [Test]
        public void SmarterAutobattlePollsNothing()
        {
            Load(bundled: true);
            Assert.That((_host.Handles(Sab, ModEvent.Frame), _host.Handles(Sab, ModEvent.Update), _host.Handles(Sab, ModEvent.AutoBattleSuspended)),
                Is.EqualTo((false, false, true)));
        }

        // ---- both bundled mods ------------------------------------------------------------------------------------------------

        /// <summary>Smarter Autobattle as it ships and the multiplayer mod switched on, connected as player 9.</summary>
        private void Both()
        {
            foreach (string other in Directory.GetDirectories(Bundled).Select(Path.GetFileName))
                if (other != Sab) _choice[other] = other == Mp;
            _host.LoadAll(Path.Combine(_dir, "mods"), Bundled);
            _host.BundledRunning();
            Assert.That(_host.AutoBattleOwner, Is.EqualTo(Sab), "on by default");
            Assert.That(_host.RunAction(Mp, "window"), Is.Null);
            Frames(2, 250);
            var lobby = Window("lobby", Mp);
            _host.Click(lobby, Enumerable.Range(0, lobby.Count).First(i => lobby.Items[i].Kind == ModItemKind.Button && lobby.Items[i].Text == "Connect"));
            Frame();
            _dialer.Welcome(_link, 9);
            Frames(2);
        }

        private void Join(byte mode, uint host, string settings = "{}")
        {
            _dialer.Say(_link, FakeRelay.RoomJoined("BCDF", "A room", mode, 8, host, 9, settings, new FakeRelay.Member(7, "Yuna"), new FakeRelay.Member(9, "Tidus")),
                FakeRelay.ReplayDone(0));
            Frames(4, 100);
        }

        /// <summary>Player 7 has the FFXU we have: they say of themselves what we say of ourselves.</summary>
        private void TheOtherHasTheSame()
        {
            byte[] ours = _dialer.Last.Written.Last(b => b[0] == 0x06 && b[1] == 0xF0).Skip(11).ToArray();
            _dialer.Say(_link, FakeRelay.Relayed(7, 0xF0, 1, 1, ours));
        }

        private void BothRun() { Runs(Sab); Runs(Mp); }

        [Test]
        public void CoopAndFiendMasterShareBattlesWithSmarterAutobattleOn([Values((byte)1, (byte)2)] byte mode, [Values(7u, 9u)] uint host,
            [Values("leave", "switched off")] string end)
        {
            Both();
            Assert.That(Window("autorun"), Is.Not.Null);
            Join(mode, host);
            // (who hosts waits for the other's first word; a guest does not, since the host may play another game and begin at once)
            if (host == 9) Back(Sab); else Aside(Sab);
            TheOtherHasTheSame();
            Frames(15, 100);
            BothRun();
            Assert.That(_host.Battle.Role, Is.EqualTo(host == 9 ? SharedBattle.Roles.Host : SharedBattle.Roles.Guest), string.Join("\n", _services.Of(Mp)));
            Aside(Sab);
            Assert.That(Window("autorun"), Is.Null);
            Assert.That(_services.Toasts, Has.None.Contains("not shared"));
            if (end == "leave") _dialer.Say(_link, FakeRelay.RoomLeft(0));
            else _host.SetEnabled(Mp, false);
            Frames(15, 100);
            Runs(Sab);
            Assert.That(_host.BattleArmed, Is.False);
            Back(Sab);
            Assert.That(Window("autorun"), Is.Not.Null);
        }

        [Test]
        public void FiendsWalkWithSmarterAutobattleOn()
        {
            Both();
            Join(4, 7, "{\"overworld_fiends\":true}");
            Back(Sab);
            var pose = new MemoryStream(); // the host stands here, and can show fiends (caps2)
            using (var w = new BinaryWriter(pose))
            {
                w.Write((byte)1); w.Write(1u); w.Write((ushort)7); for (int i = 0; i < 5; i++) w.Write(i == 0 ? 400f : 0f);
                w.Write((ushort)0); w.Write((ushort)0); w.Write(-1f); w.Write((byte)0); w.Write((byte)0xFF); w.Write((ushort)0); w.Write((byte)0x30);
            }
            _dialer.Say(_link, FakeRelay.Relayed(7, 1, 1, 1, pose.ToArray()));
            Frames(30, 50);
            BothRun();
            Assert.That(_host.Battle.Role, Is.EqualTo(SharedBattle.Roles.Guest), string.Join("\n", _services.Of(Mp)));
            Aside(Sab);
            _dialer.Say(_link, FakeRelay.RoomLeft(0));
            Frames(30, 50);
            BothRun();
            Assert.That(_host.BattleArmed, Is.False);
            Back(Sab);
        }
    }
}
