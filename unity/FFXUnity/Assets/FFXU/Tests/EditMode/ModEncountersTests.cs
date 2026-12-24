// FFXU (lane B614, mp-encounters): mod API 63: shared_battle in mod.toml, who may steer random battles, and every way out
// (stop, error, reload, switched off, mods off, the player's switch off), so that no mod can leave the player without them.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using FFXU.Interop;
using FFXU.Modding;
using FFXU.Runtime;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class ModEncountersTests
    {
        /// <summary>The runtime's side: the switches a test sets, and what the host wants of the game.</summary>
        private class Services : ModNetServices, IModEncounters
        {
            public ModEncounterSwitches Now = new ModEncounterSwitches { Valid = true, Game = true, Gear = true, Mode = 1 };
            public bool Off, WasOff, Hold;
            public int Said;
            /// <summary>The native side: a call without a hold lets the held battle start.</summary>
            public int Started;
            public ModEncounterSwitches Encounters() => Now;
            public void WantEncounters(bool off, bool hold)
            {
                Off = off; WasOff |= off; Hold = hold; Said++;
                if (!hold) Release();
            }
            /// <summary>A step's roll hits: held when that is wanted, else it starts.</summary>
            public void Roll(uint label = 70 << 16 | 9)
            {
                if (!Hold) { Started++; return; }
                Now.Held++; Now.Label = label; Now.Left = 8;
            }
            public string WarpRefusal;
            public readonly List<(int, int)> Warps = new List<(int, int)>();
            public virtual string FieldWarp(int room, int entrance) { Warps.Add((room, entrance)); return WarpRefusal; }
            public FfxGame.EncounterZone Zone;
            public int Asked = -1;
            public virtual FfxGame.EncounterZone EncounterZone(int room, out string why) { Asked = room; why = null; return Zone; }
            public void Release()
            {
                if (Now.Left > 0) Started++;
                Now.Left = 0; Now.Label = 0;
            }
        }

        private const string Shared = "net = true\nshared_battle = true\n";
        private const string Say = "local function say(...) local t = {...} for i = 1, select('#', ...) do t[i] = tostring(t[i]) end "
            + "ffxu.log(table.concat(t, ' ')) end\n";

        private string _dir;
        private Services _services;
        private ModHost _host;
        private readonly Dictionary<string, bool> _choice = new Dictionary<string, bool>();

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-b614-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _choice.Clear();
            Use(new Services());
        }

        [TearDown]
        public void RemoveFolder()
        {
            _host.UnloadAll();
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        private void Use(IModServices services)
        {
            _services = services as Services;
            _host = new ModHost(services, new ModState { Map = 7, Update = 1 }, id => _choice.TryGetValue(id, out bool on) ? on : (bool?)null, () => 0);
        }

        private static string Toml(string id, int api, string extra) =>
            $"id = \"{id}\"\nname = \"Mod {id}\"\nversion = \"1.0\"\napi = {api}\n{extra}";

        private void Write(string lua, string id = "enc-mod", int api = 63, string extra = Shared)
        {
            string folder = Path.Combine(_dir, id);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "mod.toml"), Toml(id, api, extra));
            File.WriteAllText(Path.Combine(folder, "main.lua"), Say + lua);
        }

        private void Load(string lua, int api = 63, string extra = Shared)
        {
            Write(lua, "enc-mod", api, extra);
            _host.LoadAll(_dir);
            Assert.That(_host.Find("enc-mod").Running, Is.True, _host.Find("enc-mod").Error);
        }

        /// <summary>A frame of the runtime: what the host wants is said.</summary>
        private bool Off() { _services.Off = false; _host.PollEncounters(); return _services.Off; }

        private const string SetOff = "say('off', ffxu.encounters.set(false))\n";

        // ---- mod.toml -------------------------------------------------------------------------------------------------

        [Test]
        public void SharedBattleParsesAndIsOffByDefault()
        {
            Assert.That(ModManifest.Parse(Toml("a", 63, "net = true\n"), "a", out _).SharedBattle, Is.False);
            Assert.That(ModManifest.Parse(Toml("a", 63, Shared), "a", out _).SharedBattle, Is.True);
            Assert.That(ModManifest.Parse(Toml("a", 63, "shared_battle = false\n"), "a", out _).SharedBattle, Is.False);
            Assert.That(ModManifest.Parse(Toml("a", 63, "net = true\nshared_battle = \"yes\"\n"), "a", out string error), Is.Null);
            Assert.That(error, Is.EqualTo("mod.toml: 'shared_battle' must be true or false"));
        }

        [TestCase("shared_battle = true\n")]
        [TestCase("net = false\nshared_battle = true\n")]
        [TestCase("shared_battle = true\nnet = false\n")]
        public void SharedBattleWithoutNetIsRefused(string extra)
        {
            Assert.That(ModManifest.Parse(Toml("a", 63, extra), "a", out string error), Is.Null);
            Assert.That(error, Is.EqualTo("mod.toml: 'shared_battle' needs net = true"));
        }

        [Test]
        public void ApiIsAtLeast63AndOlderModsSeeNoEncounters()
        {
            Assert.That(ModManifest.CurrentApi, Is.GreaterThanOrEqualTo(63));
            Load("say('encounters', ffxu.encounters)", 62);
            Assert.That(_services.Logs, Does.Contain("encounters nil"));
        }

        // ---- enabled ----------------------------------------------------------------------------------------------------

        [Test]
        public void EnabledNeedsNoPermissionAndSaysWhoSaysNo()
        {
            _services.Allowed = false;
            Load("ffxu.on('update', function() say('enabled', ffxu.encounters.enabled()) end)", 63, "");
            void Is_(string want)
            {
                _services.Logs.Clear();
                _host.Fire(ModEvent.Update);
                Assert.That(_services.Logs, Is.EqualTo(new[] { "enabled " + want }));
            }
            Is_("true");
            _services.Now.Game = false; Is_("false game");
            _services.Now.Game = true; _services.Now.Mode = 0; Is_("false player");
            _services.Now.Mode = 1; _services.Now.Gear = false; Is_("false gear");
            _services.Now.Mode = 2; Is_("true"); // ten times as many: the game does not ask the gear
            _services.Now = default; Is_("nil the game is not running");
        }

        [Test]
        public void EnabledNamesTheModThatSwitchedThemOff()
        {
            Load(SetOff + "say('enabled', ffxu.encounters.enabled())\nffxu.encounters.set(true)\nsay('again', ffxu.encounters.enabled())");
            Assert.That(_services.Logs, Does.Contain("off true").And.Contain("enabled false enc-mod").And.Contain("again true"));
        }

        [Test]
        public void AHostWithoutAGameSaysSo()
        {
            var plain = new ModNetServices();
            Use(plain);
            Load("say('enabled', ffxu.encounters.enabled())\nsay('set', ffxu.encounters.set(false))");
            Assert.That(plain.Logs, Does.Contain("enabled nil " + ModHost.EncountersMissing).And.Contain("set false " + ModHost.EncountersMissing));
        }

        // ---- set: who may ----------------------------------------------------------------------------------------------

        [Test]
        public void SetNeedsTheKeyInModToml()
        {
            Load(SetOff, 63, "net = true\n");
            Assert.That(_services.Logs, Does.Contain("off false " + ModHost.SharedNotAsked));
            Assert.That(Off(), Is.False);
        }

        [Test]
        public void SetNeedsThePlayersSwitch()
        {
            _services.Allowed = false;
            Load(SetOff);
            Assert.That(_services.Logs, Does.Contain("off false " + ModHost.NetOff));
            Assert.That(Off(), Is.False);
        }

        [Test]
        public void SetTakesABooleanOnly()
        {
            Load("say(pcall(ffxu.encounters.set)) say(pcall(ffxu.encounters.set, 0))");
            Assert.That(_services.Logs.FindAll(l => l.StartsWith("false ")), Has.Count.EqualTo(2), string.Join("\n", _services.Logs));
            Assert.That(Off(), Is.False);
        }

        [Test]
        public void OffIsSaidEveryFrameWhileItIsWanted()
        {
            Load(SetOff);
            _services.Said = 0;
            Assert.That(Off(), Is.True);
            Assert.That(Off(), Is.True);
            Assert.That(_services.Said, Is.EqualTo(2), "the native side lets go of a wish nobody repeats");
        }

        [Test]
        public void TwoModsEachHaveTheirOwnWish()
        {
            Write(SetOff, "one");
            Write(SetOff, "two");
            _host.LoadAll(_dir);
            Assert.That(Off(), Is.True);
            _host.StopModForTest("one");
            Assert.That(Off(), Is.True, "the other still wants none");
            _host.StopModForTest("two");
            Assert.That(Off(), Is.False);
        }

        // ---- set: every way out ----------------------------------------------------------------------------------------

        private void OutBy(Action way, string lua = SetOff)
        {
            Load(lua);
            Assert.That(Off(), Is.True);
            _services.Off = true;
            way();
            Assert.That(_services.Off, Is.False, "told at once, not at the next frame");
            Assert.That(Off(), Is.False);
        }

        [Test] public void OutByTheMod() => OutBy(() => _host.Fire(ModEvent.Update), SetOff + "ffxu.on('update', function() ffxu.encounters.set(true) end)");
        [Test] public void OutByAStop() => OutBy(() => _host.StopModForTest("enc-mod"));
        [Test] public void OutByAnError() => OutBy(() => _host.Fire(ModEvent.Update), SetOff + "ffxu.on('update', function() error('x') end)");
        [Test] public void OutByModsOff() => OutBy(() => _host.UnloadAll());
        [Test] public void OutByAFolderThatIsGone() => OutBy(() => { Directory.Delete(Path.Combine(_dir, "enc-mod"), true); _host.Reload("enc-mod"); });
        [Test] public void OutByAReload() => OutBy(() => { Write("say('new')"); _host.Reload("enc-mod"); });
        [Test] public void OutByTheModsSwitch() => OutBy(() => { _choice["enc-mod"] = false; _host.SetEnabled("enc-mod", false); });

        [Test]
        public void OutByAnErrorWhileLoading()
        {
            Write(SetOff + "error('x')");
            _host.LoadAll(_dir);
            Assert.That(_host.Find("enc-mod").Running, Is.False);
            Assert.That(_services.WasOff, Is.True, "the game was told before the error");
            Assert.That(_services.Off, Is.False);
            Assert.That(Off(), Is.False);
        }

        [Test]
        public void OutByThePlayersSwitchAndNotBackByItself()
        {
            Load(SetOff);
            _services.Allowed = false;
            Assert.That(Off(), Is.False, "Allow network mods is off");
            _services.Allowed = true;
            Assert.That(Off(), Is.False, "the mod has to ask again");
        }

        // ---- hold ------------------------------------------------------------------------------------------------------

        private const string Hold = "ffxu.on('encounter_roll', function(...) say('roll', ...) end)\nsay('hold', ffxu.encounters.hold(true))\n";

        private int Rolls => _services.Logs.FindAll(l => l.StartsWith("roll ")).Count;

        [Test]
        public void AHeldBattleIsToldOnceAndStartsWhenLetGo()
        {
            Load(Hold + "ffxu.on('update', function() say('go', ffxu.encounters.hold(false)) end)");
            Assert.That(_services.Logs, Does.Contain("hold true"));
            _host.PollEncounters();
            Assert.That(Rolls, Is.Zero);
            _services.Roll();
            _services.Now.Left = 7.5;
            _host.PollEncounters();
            _host.PollEncounters();
            Assert.That(_services.Logs.FindAll(l => l.StartsWith("roll ")), Is.EqualTo(new[] { "roll " + (70 << 16 | 9) + " 7.5" }));
            Assert.That(_services.Started, Is.Zero);
            _host.Fire(ModEvent.Update);
            Assert.That(_services.Logs, Does.Contain("go true"));
            Assert.That(_services.Started, Is.EqualTo(1), "at once, not at the next frame");
        }

        [Test]
        public void LetGoAndHoldAgainStartsThisOneAndHoldsTheNext()
        {
            Load("ffxu.on('encounter_roll', function(label) say('roll', label) ffxu.encounters.hold(false) ffxu.encounters.hold(true) end)\nffxu.encounters.hold(true)");
            for (int n = 1; n <= 2; n++)
            {
                _services.Roll();
                Assert.That(_services.Now.Left, Is.GreaterThan(0));
                _host.PollEncounters();
                Assert.That((Rolls, _services.Started, _services.Hold), Is.EqualTo((n, n, true)));
            }
        }

        [Test]
        public void ABattleThatIsOnItsWayAlreadyIsNotTold()
        {
            Load(Hold);
            _services.Roll();
            _services.Release(); // the limit, or a room change, before the mods were asked
            _host.PollEncounters();
            Assert.That(Rolls, Is.Zero);
            _services.Roll(0);
            _host.PollEncounters();
            Assert.That(_services.Logs, Does.Contain("roll nil 8"), "a battle whose label cannot be read");
        }

        [Test]
        public void ABattleHeldBeforeThisModIsNotItsNews()
        {
            _services.Now.Held = 5;
            Load(Hold);
            _host.PollEncounters();
            Assert.That(Rolls, Is.Zero);
        }

        [Test]
        public void OneModAtATimeHoldsAndOnlyItIsTold()
        {
            Write(Hold, "one");
            Write(Hold + "ffxu.on('update', function() say('two', ffxu.encounters.hold(true)) say('two', ffxu.encounters.hold(false)) end)", "two");
            _host.LoadAll(_dir);
            Assert.That(_services.Logs, Does.Contain("hold true").And.Contain("hold false one holds them"));
            _services.Roll();
            _host.PollEncounters();
            Assert.That(Rolls, Is.EqualTo(1));
            _host.Fire(ModEvent.Update);
            Assert.That(_services.Started, Is.Zero, "nobody lets go of another's hold");
            _host.StopModForTest("one");
            Assert.That(_services.Started, Is.EqualTo(1));
            _host.Fire(ModEvent.Update);
            Assert.That(_services.Logs, Does.Contain("two true"));
        }

        [Test]
        public void HoldNeedsWhatSetNeeds()
        {
            Load(Hold + "say(pcall(ffxu.encounters.hold))", 63, "net = true\n");
            Assert.That(_services.Logs, Does.Contain("hold false " + ModHost.SharedNotAsked));
            Assert.That(_services.Logs.FindAll(l => l.StartsWith("false ")), Has.Count.EqualTo(1));
            _services.Allowed = false;
            Load(Hold);
            Assert.That(_services.Logs, Does.Contain("hold false " + ModHost.NetOff));
            Assert.That(_services.Hold, Is.False);
        }

        [Test]
        public void TheEventIsApi63()
        {
            Write("ffxu.on('encounter_roll', function() end)", "enc-mod", 62);
            _host.LoadAll(_dir);
            Assert.That(_host.Find("enc-mod").Error, Does.Contain("'encounter_roll' is mod API 63"));
            Load("ffxu.on('scene_changed', function() end)", 62);
        }

        /// <summary>With a battle held: <paramref name="way"/> starts it at once, and nothing holds the next.</summary>
        private void HeldOutBy(Action way, string lua = Hold)
        {
            Load(lua);
            _services.Roll();
            Assert.That((_services.Started, _services.Now.Left), Is.EqualTo((0, 8.0)));
            way();
            Assert.That(_services.Started, Is.EqualTo(1));
            _host.PollEncounters();
            Assert.That(_services.Hold, Is.False);
            _services.Roll();
            Assert.That(_services.Started, Is.EqualTo(2));
        }

        [Test] public void HeldOutByAStop() => HeldOutBy(() => _host.StopModForTest("enc-mod"));
        [Test] public void HeldOutByAnError() => HeldOutBy(() => _host.Fire(ModEvent.Update), Hold + "ffxu.on('update', function() error('x') end)");
        [Test] public void HeldOutByAnErrorInItsHandler() =>
            HeldOutBy(() => _host.PollEncounters(), "ffxu.on('encounter_roll', function() error('x') end)\nffxu.encounters.hold(true)");
        [Test] public void HeldOutByModsOff() => HeldOutBy(() => _host.UnloadAll());
        [Test] public void HeldOutByAReload() => HeldOutBy(() => { Write("say('new')"); _host.Reload("enc-mod"); });
        [Test] public void HeldOutByAFolderThatIsGone() => HeldOutBy(() => { Directory.Delete(Path.Combine(_dir, "enc-mod"), true); _host.Reload("enc-mod"); });
        [Test] public void HeldOutByTheModsSwitch() => HeldOutBy(() => { _choice["enc-mod"] = false; _host.SetEnabled("enc-mod", false); });
        [Test] public void HeldOutByThePlayersSwitch() => HeldOutBy(() => { _services.Allowed = false; _host.PollEncounters(); });

        [Test]
        public void AStopOfAModThatDoesNotHoldLetsNothingGo()
        {
            Write(Hold, "one");
            Write(SetOff, "two");
            _host.LoadAll(_dir);
            _services.Roll();
            _host.StopModForTest("two");
            Assert.That(_services.Started, Is.Zero);
            _host.PollEncounters();
            Assert.That((_services.Off, _services.Hold, _services.Started), Is.EqualTo((false, true, 0)));
        }

        // ---- zone ------------------------------------------------------------------------------------------------------

        private const string Zone = "local z, why = ffxu.encounters.zone(ROOM)\n"
            + "say('zone', z and z.room, z and z.map, z and #z.groups, why)\n"
            + "for _, g in ipairs(z and z.groups or {}) do say('group', g.rate, g.level, #g.formations)\n"
            + "  for _, f in ipairs(g.formations) do say('formation', f.id, f.weight, f.label) end end\n";

        [Test]
        public void AZoneGivesItsGroupsFormationsAndWeightsWithoutAPermission()
        {
            _services.Allowed = false;
            _services.Zone = UnityEngine.JsonUtility.FromJson<FfxGame.EncounterZone>("{\"ready\":true,\"map\":261,\"groups\":["
                + "{\"map\":1025,\"rate\":5,\"level\":\"/btlmap/genk/genk16_a/\",\"formations\":[{\"id\":4,\"weight\":3},{\"id\":9,\"weight\":7}]},"
                + "{\"map\":1026,\"rate\":0,\"level\":\"\",\"formations\":[{\"id\":77,\"weight\":0}]}]}");
            Load(Zone.Replace("ROOM", "97") + "say(pcall(function() z.map = 1 end))\nsay(pcall(function() z.groups[1].formations[1].id = 1 end))", 63, "");
            Assert.That(_services.Asked, Is.EqualTo(97));
            Assert.That(_services.Logs.GetRange(0, 6), Is.EqualTo(new[]
            {
                "zone 97 261 2 nil",
                "group 5 /btlmap/genk/genk16_a/ 2", "formation 4 3 " + (261 << 16 | 4), "formation 9 7 " + (261 << 16 | 9),
                "group 0  1", "formation 77 0 " + (261 << 16 | 77),
            }));
            Assert.That(_services.Logs.FindAll(l => l.StartsWith("false ")), Has.Count.EqualTo(2), "read-only");
        }

        [Test]
        public void ARoomWithoutRandomBattlesHasNoMapAndNoGroups()
        {
            _services.Zone = new FfxGame.EncounterZone { ready = true };
            Load(Zone.Replace("ROOM", ""));
            Assert.That(_services.Asked, Is.EqualTo(7), "the room the player is in");
            Assert.That(_services.Logs, Does.Contain("zone 7 nil 0 nil"));
        }

        [TestCase("97", "the game's tables cannot be read now")]
        [TestCase("-1", ModHost.NoSuchRoom)]
        [TestCase("1.5", ModHost.NoSuchRoom)]
        [TestCase("402", ModHost.NoSuchRoom)]
        [TestCase("0/0", ModHost.NoSuchRoom)]
        [TestCase("1/0", ModHost.NoSuchRoom)]
        public void AZoneThatCannotBeToldSaysWhy(string room, string why)
        {
            Load(Zone.Replace("ROOM", room));
            Assert.That(_services.Logs, Does.Contain("zone nil nil nil " + why));
        }

        [Test]
        public void AZoneTakesANumberOnly()
        {
            Load("say(pcall(ffxu.encounters.zone, '97')) say(pcall(ffxu.encounters.zone, {}))");
            Assert.That(_services.Logs.FindAll(l => l.StartsWith("false ")), Has.Count.EqualTo(2));
            Assert.That(_services.Asked, Is.EqualTo(-1));
        }

        // ---- warp ------------------------------------------------------------------------------------------------------

        private void Warp(string args, string answer, string extra = Shared, int scene = 0)
        {
            _host.State.SceneBits = scene;
            Load("say('warp', ffxu.field.warp(" + args + "))", 63, extra);
            Assert.That(_services.Logs, Does.Contain("warp " + answer));
        }

        [Test]
        public void AWarpGoesToTheRoomAndEntrance()
        {
            Warp("97, 2", "true");
            Warp("98", "true");
            Assert.That(_services.Warps, Is.EqualTo(new[] { (97, 2), (98, 0) }));
        }

        [Test]
        public void TheGamesOwnRefusalIsTheAnswer()
        {
            _services.WarpRefusal = "room 97 has no entrance 9 (it has 3)";
            Warp("97, 9", "false room 97 has no entrance 9 (it has 3)");
        }

        [Test]
        public void AWarpNeedsThePermission()
        {
            Warp("97", "false " + ModHost.SharedNotAsked, "net = true\n");
            _services.Allowed = false;
            Warp("97", "false " + ModHost.NetOff);
            Assert.That(_services.Warps, Is.Empty);
        }

        [TestCase(ModScene.Battle, "in a battle")]
        [TestCase(ModScene.Menu, "a menu is open")]
        [TestCase(ModScene.Cutscene, "in a cutscene")]
        [TestCase(ModScene.Dialog, "somebody is talking")]
        [TestCase(ModScene.Loading, "a room is loading")]
        [TestCase(ModScene.NoPlayer, "there is no player character")]
        [TestCase(ModScene.Cutscene | ModScene.Loading, "a room is loading")]
        [TestCase(ModScene.Battle | ModScene.NoPlayer, "in a battle")] // the field's leader is not there in a battle
        [TestCase(ModScene.Loading | ModScene.NoPlayer, "a room is loading")]
        [TestCase(ModScene.Menu | ModScene.NoPlayer, "a menu is open")]
        [TestCase(-1, "there is no player character")]
        public void NoWarpWhileThePlayerIsInTheMiddleOfSomething(int scene, string why)
        {
            Warp("97", "false " + why, Shared, scene);
            Assert.That(_services.Warps, Is.Empty, "the game is not even asked");
        }

        [Test]
        public void NoWarpWhileTheGameIsPaused()
        {
            _host.State.Paused = true;
            Warp("97", "false the game is paused");
            Assert.That(_services.Warps, Is.Empty);
        }

        [TestCase("-1")]
        [TestCase("1.5")]
        [TestCase("1/0")]
        [TestCase("0/0")]
        [TestCase("4294967393")]
        public void ARoomThatIsNoRoomNeverReachesTheGame(string room)
        {
            Warp(room, "false " + ModHost.NoSuchRoom);
            Warp("97, " + room, "false there is no such entrance");
            Assert.That(_services.Warps, Is.Empty);
        }

        [Test]
        public void AWarpTakesNumbersOnly()
        {
            Load("say(pcall(ffxu.field.warp)) say(pcall(ffxu.field.warp, '97')) say(pcall(ffxu.field.warp, 97, '1'))");
            Assert.That(_services.Logs.FindAll(l => l.StartsWith("false ")), Has.Count.EqualTo(3));
            Assert.That(_services.Warps, Is.Empty);
        }

        [Test]
        public void OlderModsSeeNoWarp()
        {
            Load("say('warp', ffxu.field.warp)", 62);
            Assert.That(_services.Logs, Does.Contain("warp nil"));
        }

        // ---- the player's switch ----------------------------------------------------------------------------------------

        [Test]
        public void ThePlayersSwitchSaysWhatItLetsAModDo()
        {
            LiveLook.ResetForTest(classic: false, pinned: false);
            var go = new GameObject("network mods switch test");
            PauseView view = null;
            try
            {
                view = new PauseView(new VisualElement(), go.AddComponent<Ui>());
                view.OpenForTest();
                view.Options.SuppressSaveForTest = true;
                view.Options.Show(null, null);
                string says = null;
                foreach (var row in view.Options.RowsForTest(OptionsPanel.ModsPageIndex))
                    if (row.Name == "Allow network mods") says = row.Description;
                Assert.That(says, Does.Contain("multiplayer relay").And.Contain("start, stop or hold random battles").And.Contain("move you to another room"));
            }
            finally
            {
                view?.Dispose();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        // ---- docs/modding.md ---------------------------------------------------------------------------------------------

        [Test]
        public void TheDocsExampleRuns()
        {
            // up from the project: a mirror of it (tools/unity.sh) lies deeper in the checkout than the project does
            string docs = null;
            for (var up = new DirectoryInfo(UnityEngine.Application.dataPath); up != null && docs == null; up = up.Parent)
            {
                string at = Path.Combine(up.FullName, "docs", "modding.md");
                if (File.Exists(at)) docs = at;
            }
            Assert.That(docs, Is.Not.Null, "docs/modding.md above the project");
            string text = File.ReadAllText(docs).Replace("\r\n", "\n");
            const string open = "<!-- ModEncounters tests run this block: keep it whole. -->\n```lua\n";
            int from = text.IndexOf(open, StringComparison.Ordinal);
            Assert.That(from, Is.GreaterThan(text.IndexOf("\n## API version 63\n", StringComparison.Ordinal)).And.GreaterThan(0));
            Assert.That(from, Is.LessThan(text.IndexOf("\n## API version 65\n", StringComparison.Ordinal)));
            from += open.Length;
            string lua = text.Substring(from, text.IndexOf("```", from, StringComparison.Ordinal) - from);

            _host.State.SceneBits = 0;
            Load(lua);
            Assert.That(_services.Hold, Is.True);
            string Key(string name)
            {
                _host.BoundKey("enc-mod", name);
                Assert.That(_host.Find("enc-mod").Running, Is.True, _host.Find("enc-mod").Error);
                return _services.Logs[_services.Logs.Count - 1];
            }
            Assert.That(Key("follow"), Is.EqualTo("following"));
            Assert.That(Off(), Is.True);
            Assert.That(Key("follow"), Is.EqualTo("on my own"));
            Assert.That(Off(), Is.False);
            Assert.That(Key("join"), Is.EqualTo("on the way"));
            Assert.That(_services.Warps, Is.EqualTo(new[] { (97, 0) }));
            _host.State.SceneBits = ModScene.Battle;
            Assert.That(Key("join"), Is.EqualTo("cannot go: in a battle"));
            _services.Roll();
            _host.PollEncounters();
            Assert.That(_services.Logs, Does.Contain("battle " + (70 << 16 | 9) + " waits 8 s at most"));
            Assert.That((_services.Started, _services.Hold), Is.EqualTo((1, true)));
            _services.Allowed = false;
            _host.PollEncounters();
            Assert.That(Key("follow"), Is.EqualTo("no: " + ModHost.NetOff));
        }

        // ---- the native side ---------------------------------------------------------------------------------------------

        /// <summary>The runtime's side with a native library that answers what a test says, read as <see cref="FfxGame"/>
        /// reads it.</summary>
        private sealed class NativeServices : Services
        {
            public int Answer;
            public string Text = "";
            private int Ask(byte[] buffer, uint capacity)
            {
                byte[] text = System.Text.Encoding.UTF8.GetBytes(Text + "\0");
                Assert.That(text.Length, Is.LessThanOrEqualTo(capacity));
                text.CopyTo(buffer, 0);
                return Answer;
            }
            public override FfxGame.EncounterZone EncounterZone(int room, out string why) => FfxGame.ReadZone(Ask, out why);
            public override string FieldWarp(int room, int entrance) => FfxGame.ReadWarp(Ask);
        }

        private void AskNative(string call, int answer, string text, string said)
        {
            Use(new NativeServices { Answer = answer, Text = text });
            _host.State.SceneBits = 0;
            Load("say('loaded') ffxu.on('update', function() say('answer', " + call + ") end)");
            for (int i = 1; i <= 2; i++) // a stopped mod would not answer again
            {
                _host.Fire(ModEvent.Update);
                Assert.That(_host.Find("enc-mod").Running, Is.True, _host.Find("enc-mod").Error);
                Assert.That(_services.Logs.FindAll(l => l == "answer " + said), Has.Count.EqualTo(i), string.Join(" | ", _services.Logs));
            }
        }

        [TestCase(-1, "panic in native plugin", "nil panic in native plugin")]
        [TestCase(-1, "", "nil native text call failed")]
        [TestCase(15, "{\"ready\":false}", "nil the game's tables cannot be read now")]
        public void AFaultInANativeZoneIsAReasonAndDoesNotStopTheMod(int answer, string text, string said) =>
            AskNative("ffxu.encounters.zone(97)", answer, text, said);

        [TestCase(-1, "panic in native plugin", "false panic in native plugin")]
        [TestCase(-1, "", "false native text call failed")]
        [TestCase(2, "no", "false no")]
        [TestCase(0, "", "true")]
        public void AFaultInANativeWarpIsAReasonAndDoesNotStopTheMod(int answer, string text, string said) =>
            AskNative("ffxu.field.warp(97, 0)", answer, text, said);

        [Test]
        public void TheStateIsTheHeadersSize() => Assert.That(Marshal.SizeOf<FfxGame.EncountersState>(), Is.EqualTo(32));
    }
}
