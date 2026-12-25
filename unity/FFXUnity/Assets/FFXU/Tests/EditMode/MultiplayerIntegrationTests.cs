// FFXU (lane mp-plugin-integrate): how the parts of the bundled multiplayer mod work together. Each part has tests of its own.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Modding;
using FFXU.Modding.Net;
using FFXU.Runtime.Field;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public class MultiplayerIntegrationTests
    {
        private const string Id = "multiplayer";
        private string _dir;

        [SetUp]
        public void MakeFolder() => _dir = Path.Combine(Path.GetTempPath(), "ffxu-mp-integration-" + Guid.NewGuid().ToString("N"));
        [TearDown]
        public void RemoveFolder() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

        private static string Bundled => Path.Combine(Application.streamingAssetsPath, "mods");

        /// <summary>The mod's libraries in its sandbox, with <paramref name="main"/> in place of its main.lua.</summary>
        private MoonSharp.Interpreter.Script Libraries(string main)
        {
            string folder = Path.Combine(_dir, "mods", Id);
            Directory.CreateDirectory(Path.Combine(folder, "lib"));
            foreach (string file in Directory.GetFiles(Path.Combine(Bundled, Id, "lib"), "*.lua"))
                File.Copy(file, Path.Combine(folder, "lib", Path.GetFileName(file)), true);
            File.Copy(Path.Combine(Bundled, Id, ModManifest.FileName), Path.Combine(folder, ModManifest.FileName), true);
            File.WriteAllText(Path.Combine(folder, "main.lua"), main);
            var host = new ModHost(new ModNetServices(), new ModState { Map = 7, Update = 1 }, id => id == Id, () => 0);
            host.LoadAll(Path.Combine(_dir, "mods"));
            Assert.That(host.Find(Id).Running, Is.True, host.Find(Id).Error);
            return host.Find(Id).Script;
        }

        // ---- one owner for "no random battles" (lib/quiet.lua) -----------------------------------------------------------

        private const string Quiet = @"
asked, no = {}, nil
encounters = { set = function(on) if no then return false, no end asked[#asked + 1] = tostring(on) return true end, enabled = function() return true end }
quiet = require('lib.quiet').new(encounters)
follow, fiends = quiet:share('follow'), quiet:share('fiends')
function said() local s = table.concat(asked, ' ') asked = {} return s end
";

        /// <summary>Whoever stops wanting none first must not give the battles back to the other.</summary>
        [TestCase("follow", "fiends")]
        [TestCase("fiends", "follow")]
        public void RandomBattlesComeBackOnlyOnceNobodyWantsThemGone(string first, string second)
        {
            var lua = Libraries(Quiet);
            string Do(string code) { lua.DoString(code); return lua.DoString("return said()").String; }
            Assert.That(Do(first + ".set(false)"), Is.EqualTo("false"));
            Assert.That(Do(second + ".set(false)"), Is.EqualTo("false"), "asked again: FFXU may have let go of it without a word");
            Assert.That(Do(first + ".set(true)"), Is.Empty, "the other still wants none");
            Assert.That(Do(second + ".set(true)"), Is.EqualTo("true"));
            Assert.That(Do(first + ".set(true)"), Is.EqualTo("true"), "and nothing keeps the game from having them");
        }

        [Test]
        public void AWishThatIsRefusedKeepsNobodysBattlesAway()
        {
            var lua = Libraries(Quiet);
            Assert.That(lua.DoString("no = 'off' local ok, why = follow.set(false) return tostring(ok) .. ' ' .. why").String, Is.EqualTo("false off"));
            Assert.That(lua.DoString("return tostring(quiet:wanted())").String, Is.EqualTo("false"));
            Assert.That(lua.DoString("no = nil fiends.set(false) fiends.set(true) return said()").String, Is.EqualTo("false true"));
            Assert.That(lua.DoString("return tostring(follow.enabled())").String, Is.EqualTo("true"), "the other calls are the game's own");
        }

        // ---- the bundled mod itself --------------------------------------------------------------------------------------

        /// <summary>What the game is asked for, on top of the network's services.</summary>
        private sealed class Game : ModNetServices, IModServices, IModEncounters
        {
            public readonly List<string> Warps = new List<string>();
            public bool Off;
            public ModEncounterSwitches Encounters() => new ModEncounterSwitches { Valid = true, Game = true, Gear = true, Mode = 1 };
            public void WantEncounters(bool off, bool hold) => Off = off;
            public FFXU.Interop.FfxGame.EncounterZone EncounterZone(int room, out string why) { why = null; return null; }
            public string FieldWarp(int room, int entrance) { Warps.Add(room + " " + entrance); return null; }
        }

        private sealed class Player : IDisposable
        {
            public readonly Game Game = new Game();
            public readonly ModNetFakeDialer Dialer = new ModNetFakeDialer();
            public readonly ModState State = new ModState { Map = 7, Update = 1 };
            public readonly ModHost Host;
            public NetLink Link;
            public double Now = 1000;
            public long MostSteps;

            public Player(string dir)
            {
                RemoteFigures.ClockForTest = () => Now;
                Host = new ModHost(Game, State, id => id == Id, () => Now / 1000) { StoreFolder = Path.Combine(dir, "stores"), MonotonicMs = () => Now };
                Host.NetOpen = (address, hello) => Link = new NetLink(Dialer, hello, () => 1000, () => 0.5, false);
                Host.LoadAll(Path.Combine(dir, "mods"), Bundled);
                Assert.That(Mod.Running, Is.True, Mod.Error);
                Assert.That(Host.RunAction(Id, "window"), Is.Null);
                Frames(2, 250);
                var window = Window("lobby");
                Host.Click(window, Enumerable.Range(0, window.Count).First(i => window.Items[i].Kind == ModItemKind.Button && window.Items[i].Text == "Connect"));
                Frames(1);
                Dialer.Welcome(Link, 9);
                Frames(2);
            }

            public ModHost.Mod Mod => Host.Find(Id);
            public ModWindow Window(string id) => Mod.OpenWindows.FirstOrDefault(w => w.Id == id);

            public void Join(byte mode, string settings = "{}")
            {
                Dialer.Say(Link, FakeRelay.RoomJoined("BCDF", "A room", mode, 8, 7, 9, settings, new FakeRelay.Member(7, "Yuna"), new FakeRelay.Member(9, "Tidus")),
                    FakeRelay.ReplayDone(0));
                Frames(4, 100);
            }

            public byte[] Pose(uint from, uint tick, ushort room) => FakeRelay.Relayed(from, 1, 1, tick, new byte[] { 1 }
                .Concat(BitConverter.GetBytes(tick)).Concat(BitConverter.GetBytes(room)).Concat(new byte[22]).ToArray());

            public void Frames(int times, double ms = 16)
            {
                for (int i = 0; i < times; i++)
                {
                    Now += ms;
                    State.HasLeader = true;
                    State.SceneBits = 0;
                    State.LeaderModel = "c001";
                    Link?.Pump();
                    Host.BeginFrame();
                    Host.PollNet();
                    Host.Fire(ModEvent.Frame, 0.016);
                    MostSteps = Math.Max(MostSteps, Mod.Budget.Steps);
                    Assert.That(Mod.Running, Is.True, Mod.Error);
                }
            }

            public void Dispose() { Host.UnloadAll(); Host.WaitNetEnd(ModNetTestRelay.LimitMs); RemoteFigures.ResetForTest(); }
        }

        /// <summary>
        /// The host is in another room of the game: a small window asks, and only its button takes us there, with one jump.
        /// </summary>
        [Test]
        public void TheOfferToFollowTheHostHasAWindowAndOnlyThePlayerTakesIt()
        {
            using var p = new Player(_dir);
            p.Join(4);
            p.Dialer.Say(p.Link, p.Pose(7, 1, 97));
            p.Frames(10, 100);
            Assert.That(p.Window("follow"), Is.Null, "not at once");
            p.Frames(20, 100);
            var offer = p.Window("follow");
            Assert.That(offer, Is.Not.Null);
            Assert.That(offer.Items[0].Text, Does.StartWith("Follow Yuna to"));
            Assert.That(p.Game.Warps, Is.Empty);
            p.Host.Click(offer, Enumerable.Range(0, offer.Count).First(i => offer.Items[i].Text == "Go there"));
            p.Frames(2);
            Assert.That(p.Game.Warps, Is.EqualTo(new[] { "97 0" }));
            Assert.That(p.Window("follow"), Is.Null, "and the question is gone");
        }

        /// <summary>A Wander room leaves everybody their own random battles, also one whose settings ask for visible fiends: none walk here.</summary>
        [Test]
        public void AWanderRoomTakesNobodysRandomBattlesAway([Values("{}", "{\"overworld_fiends\":true}")] string settings)
        {
            using var p = new Player(_dir);
            p.Join(4, settings);
            p.Frames(40, 100);
            Assert.That(p.Game.Off, Is.False);
        }

        /// <summary>What the mod loads in is one call too: 20,000 steps are free, and every library that is required counts.</summary>
        [Test]
        public void LoadingLeavesRoomUnderTheFreeSteps()
        {
            var host = new ModHost(new Game(), new ModState { Map = 7, Update = 1 }, id => id == Id, () => 0) { StoreFolder = Path.Combine(_dir, "stores") };
            host.LoadAll(Path.Combine(_dir, "mods"), Bundled);
            Assert.That(host.Find(Id).Running, Is.True, host.Find(Id).Error);
            long steps = host.Find(Id).Budget.Steps;
            host.UnloadAll();
            TestContext.Out.WriteLine($"the mod loads in {steps} steps");
            Assert.That(steps, Is.LessThan(ModBudget.FreeSteps * 9 / 10));
        }
    }
}
