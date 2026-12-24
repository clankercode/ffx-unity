// FFXU (lane B595, mp-net): who may use the network at all (mod API 56): the mod.toml key, the player's switch, the
// relay's address, and the rule that an automated run reaches nothing but a relay on this machine.
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Modding;
using FFXU.Modding.Net;
using FFXU.Runtime;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>The services of a mod host without a network (the older fakes' shape).</summary>
    internal class ModNetPlainServices : IModServices
    {
        public readonly List<string> Logs = new List<string>();
        public void Log(string modId, string text, bool error) => Logs.Add(text);
        public void Toast(string modId, string text, bool error) { }
        public void SetPanel(string modId, string title, IReadOnlyList<string> lines) { }
        public string RequestSpeed(double speed) => null;
        public string RequestPause(object owner, bool on) => null;
        public string RequestQuickSave() => "no saving here";
        public string BindKey(string modId, string modName, string name, string key, string label) => null;
        public void ReleaseKeys(string modId) { }
        public string ReadMonsterJson(int id) => null;
        public string RegisterFileOverride(string modId, string archivePath, string hostPath) => null;
        public bool ClearFileOverride(string modId, string archivePath) => false;
        public void ClearFileOverrides(string modId) { }
        public string ReadKernelJson(string table, int id, out string error) { error = "no kernel"; return null; }
        public string ReadMessage(string document, string key, out string error) { error = "no message"; return null; }
        public ModFireState ReadFireState() => new ModFireState(true, true, 4, 1, 1.0f, 1.0f);
        public FFXU.Runtime.UI.Blitz.BlitzState ReadBlitzState() => null;
        public FFXU.Runtime.UI.FieldMenu.ExtraMenusState ReadExtraMenusState() => default;
        public string SetFireTuning(string modId, float? brightness, float? warmth, bool? weaponFire, bool? bladeFire = null,
            bool? gearFire = null, string bladeStyle = null) => null;
        public void ClearFireTuning(string modId) { }
        public int RegisterClipOverride(string modId, ModClipRequest request, out string error) { error = "none"; return 0; }
        public bool ClearClipOverride(string modId, int id) => false;
        public void ClearClipOverrides(string modId) { }
        public bool ReadRig(string model, out IReadOnlyList<string> bones, out IReadOnlyList<string> sockets, out string kind, out string error)
        { bones = null; sockets = null; kind = null; error = "none"; return false; }
        public bool ReadSocket(int slot, string name, out ModSocket frame, out string error)
        { frame = default; error = "none"; return false; }
    }

    /// <summary>The same with a network behind the player's switch and a run's facts.</summary>
    internal class ModNetServices : ModNetPlainServices, IModNet
    {
        public bool Allowed = true, Automated;
        public string Flag, Saved = "tcp://127.0.0.1:5";
        public bool NetworkModsAllowed => Allowed;
        public NetAddress NetRelay(out string why) => NetGate.Target(Flag, Saved, Automated, out why);
    }

    public sealed class ModNetGateTests
    {
        private string _dir;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-b595-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void RemoveFolder() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

        private static string Toml(string id, int api, string extra) =>
            $"id = \"{id}\"\nname = \"Mod {id}\"\nversion = \"1.0\"\napi = {api}\n{extra}";

        private ModHost Load(IModServices services, string lua, int api = 56, string extra = "net = true\n")
        {
            string folder = Path.Combine(_dir, "net-mod");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "mod.toml"), Toml("net-mod", api, extra));
            File.WriteAllText(Path.Combine(folder, "main.lua"), lua);
            var host = new ModHost(services, new ModState { Map = 7, Update = 1 }, null, () => 0);
            host.LoadAll(_dir);
            return host;
        }

        private const string Ask =
            "local a, w = ffxu.net.allowed() ffxu.log('allowed ' .. tostring(a) .. ' ' .. tostring(w))\n"
            + "local l, y = ffxu.net.connect{ name = 'Tidus' } ffxu.log('connect ' .. tostring(l) .. ' ' .. tostring(y))";

        private void Refused(ModNetPlainServices services, string why, string extra = "net = true\n")
        {
            var host = Load(services, Ask, 56, extra);
            Assert.That(host.Find("net-mod").Running, Is.True, host.Find("net-mod").Error);
            Assert.That(services.Logs, Does.Contain("allowed false " + why));
            Assert.That(services.Logs, Does.Contain("connect false " + why));
        }

        [Test]
        public void TheKeyParsesAndIsOffByDefault()
        {
            Assert.That(ModManifest.Parse(Toml("a", 56, ""), "a", out _).Net, Is.False);
            Assert.That(ModManifest.Parse(Toml("a", 56, "net = true\n"), "a", out _).Net, Is.True);
            Assert.That(ModManifest.Parse(Toml("a", 56, "net = false\n"), "a", out _).Net, Is.False);
            Assert.That(ModManifest.Parse(Toml("a", 56, "net = \"yes\"\n"), "a", out string error), Is.Null);
            Assert.That(error, Is.EqualTo("mod.toml: 'net' must be true or false"));
        }

        [Test]
        public void ApiIsAtLeast56AndOlderModsSeeNoNet()
        {
            Assert.That(ModManifest.CurrentApi, Is.GreaterThanOrEqualTo(56));
            var services = new ModNetServices();
            var host = Load(services, "ffxu.log('net ' .. tostring(ffxu.net))\nffxu.on('net_state', function() end)", 55);
            Assert.That(services.Logs, Does.Contain("net nil"));
            Assert.That(host.Find("net-mod").Running, Is.False);
            Assert.That(host.Find("net-mod").Error, Does.Contain("'net_state' is mod API 56"));
        }

        [Test]
        public void AModThatDoesNotAskIsRefused() => Refused(new ModNetServices(), ModHost.NetNotAsked, "");

        [Test]
        public void ThePlayersSwitchOffRefuses() => Refused(new ModNetServices { Allowed = false }, ModHost.NetOff);

        [Test]
        public void AHostWithoutANetworkRefuses() => Refused(new ModNetPlainServices(), ModHost.NetMissing);

        /// <summary>Asked of the rule alone: nothing here may connect to it.</summary>
        [TestCase("")]
        [TestCase("  ")]
        [TestCase(null)]
        public void WithoutAnAddressOfThePlayersTheRelayIsThePublicOne(string saved)
        {
            var a = NetGate.Target(null, saved, false, out string why);
            Assert.That(a, Is.Not.Null, why);
            Assert.That((a.Scheme, a.Host, a.Port, a.Path), Is.EqualTo((NetScheme.Wss, "ffx-relay.xk.io", 443, "/ffxmp")));
            Assert.That(NetGate.Target(null, "tcp://127.0.0.1:x", false, out why), Is.Null, "a bad address is an error, not the public relay");
            Assert.That(why, Is.Not.Empty);
        }

        [TestCase(null, NetGate.AutomatedNoRelay)]
        [TestCase("", NetGate.FlagEmpty)]
        [TestCase(NetAddress.PublicRelay, NetGate.AutomatedNoRelay)]
        public void AnAutomatedRunNeverGetsThePublicRelay(string flag, string expected)
        {
            foreach (string saved in new[] { "", NetAddress.PublicRelay })
            {
                Assert.That(NetGate.Target(flag, saved, true, out string why), Is.Null);
                Assert.That(why, Is.EqualTo(expected));
            }
        }

        /// <summary>With a relay built in, every run nobody plays has to count as one: batch runs and picture runs too.</summary>
        [TestCase(false, 0, false, "game")]
        [TestCase(false, 0, false, "game", "--mods", "--allow-network-mods", "--net-relay=tcp://127.0.0.1:1")]
        [TestCase(true, 0, true, "game")]
        [TestCase(false, 7, true, "game")]
        [TestCase(false, 0, true, "game", "-batchmode")]
        [TestCase(false, 0, true, "game", "--selftest-net")]
        [TestCase(false, 0, true, "game", "--bench-log=x")]
        [TestCase(false, 0, true, "game", "--map-shots=x")]
        [TestCase(false, 0, true, "game", "--look-shot=x")]
        [TestCase(false, 0, true, "game", "--lua-eval")]
        public void ARunNobodyPlaysIsAutomatedForTheNetwork(bool batch, int devsave, bool automated, params string[] args) =>
            Assert.That(ModRuntime.NetRunAutomated(batch, args, devsave), Is.EqualTo(automated));

        [Test]
        public void NoTestCanDialARelayElsewhere()
        {
            Assert.Throws<InvalidOperationException>(() => new NetDialer(NetAddress.Parse("wss://relay.example/ffxmp", out _)));
            Assert.DoesNotThrow(() => new NetDialer(NetAddress.Parse("ws://127.0.0.1:5/ffxmp", out _)));
        }

        [TestCase("wss://ffx-relay.xk.io/ffxmp", "ffx-relay.xk.io")]
        [TestCase("wss://relay.example:8443/secret-t0ken", "relay.example:8443")]
        [TestCase("ws://relay.example:80/ffxmp", "relay.example")]
        [TestCase("ws://relay.example:443/ffxmp", "relay.example:443")]
        [TestCase("tcp://10.0.0.4", "10.0.0.4")]
        [TestCase("tcp://10.0.0.4:33334", "10.0.0.4:33334")]
        [TestCase("tcp://[::1]:400", "[::1]:400")]
        [TestCase("tcp://[::1]", "[::1]")]
        public void ARelayIsShownAsItsHostAndAPortOfItsOwn(string text, string shown) =>
            Assert.That(NetAddress.Parse(text, out _).Display, Is.EqualTo(shown));

        [Test]
        public void ABadRelayAddressRefusesWithItsReason() =>
            Refused(new ModNetServices { Flag = "http://127.0.0.1:5" }, "the relay address must start with tcp://, ws:// or wss://");

        [Test]
        public void AnAutomatedRunIgnoresTheSavedAddress() =>
            Refused(new ModNetServices { Automated = true, Saved = "tcp://127.0.0.1:5" }, NetGate.AutomatedNoRelay);

        [Test]
        public void AnAutomatedRunRefusesARelayElsewhere() =>
            Refused(new ModNetServices { Automated = true, Flag = "wss://relay.example/ffxmp" }, NetGate.AutomatedNoRelay);

        [Test]
        public void TheAllowedAnswerIsTrueWithEverythingInPlace()
        {
            var services = new ModNetServices { Automated = true, Flag = "ws://127.0.0.1:4000/ffxmp" };
            Load(services, "local a, w = ffxu.net.allowed() ffxu.log('allowed ' .. tostring(a) .. ' ' .. tostring(w))");
            Assert.That(services.Logs, Does.Contain("allowed true nil"));
        }

        [TestCase("tcp://127.0.0.1", NetScheme.Tcp, "127.0.0.1", 33333, "", true)]
        [TestCase("tcp://127.8.9.1:400", NetScheme.Tcp, "127.8.9.1", 400, "", true)]
        [TestCase("tcp://[::1]:400", NetScheme.Tcp, "::1", 400, "", true)]
        [TestCase(" WS://LocalHost:8080/ffxmp ", NetScheme.Ws, "LocalHost", 8080, "/ffxmp", true)]
        [TestCase("ws://10.0.0.4/ffxmp", NetScheme.Ws, "10.0.0.4", 80, "/ffxmp", false)]
        [TestCase("wss://relay.example/ffxmp", NetScheme.Wss, "relay.example", 443, "/ffxmp", false)]
        [TestCase("tcp://localhost.example", NetScheme.Tcp, "localhost.example", 33333, "", false)]
        [TestCase("tcp://127.0.0.1.example", NetScheme.Tcp, "127.0.0.1.example", 33333, "", false)]
        [TestCase("tcp://0.0.0.0", NetScheme.Tcp, "0.0.0.0", 33333, "", false)]
        public void AddressesParse(string text, NetScheme scheme, string host, int port, string path, bool loopback)
        {
            var a = NetAddress.Parse(text, out string why);
            Assert.That(a, Is.Not.Null, why);
            Assert.That((a.Scheme, a.Host, a.Port, a.Path, a.Loopback), Is.EqualTo((scheme, host, port, path, loopback)));
        }

        [TestCase("")]
        [TestCase("127.0.0.1:5")]
        [TestCase("https://relay.example/ffxmp")]
        [TestCase("tcp://127.0.0.1:0")]
        [TestCase("tcp://127.0.0.1:65536")]
        [TestCase("tcp://127.0.0.1:x")]
        [TestCase("tcp://127.0.0.1/ffxmp")]
        [TestCase("tcp://")]
        [TestCase("tcp://[::1")]
        [TestCase("tcp://[127.0.0.1]")]
        [TestCase("ws://127.0.0.1:5")]
        [TestCase("ws://127.0.0.1:5/")]
        [TestCase("ws://user@127.0.0.1:5/ffxmp")]
        [TestCase("ws://127.0.0.1:5/ffxmp?a=1")]
        [TestCase("ws://127.0.0.1:5/ffxmp#a")]
        [TestCase("ws://127.0.0.1@relay/ffxmp")]
        [TestCase("ws://127.0.0.1\\relay.example/ffxmp")]
        [TestCase("tcp://127.0.0.1 .example")]
        public void BadAddressesAreRefusedWithAReason(string text)
        {
            Assert.That(NetAddress.Parse(text, out string why), Is.Null);
            Assert.That(why, Is.Not.Empty);
        }

        [Test]
        public void LocalhostNeedsNoNameLookup()
        {
            var a = NetAddress.Parse("ws://localhost:81/ffxmp", out _);
            Assert.That(a.WebSocketUri.ToString(), Is.EqualTo("ws://127.0.0.1:81/ffxmp"));
            Assert.That(NetAddress.Parse("ws://[::1]:81/ffxmp", out _).WebSocketUri.ToString(), Is.EqualTo("ws://[::1]:81/ffxmp"));
        }

        [Test]
        public void TheFlagWinsOverTheSavedAddress()
        {
            Assert.That(NetGate.Target("tcp://127.0.0.1:1", "tcp://127.0.0.1:2", false, out _).Port, Is.EqualTo(1));
            Assert.That(NetGate.Target(null, "tcp://127.0.0.1:2", false, out _).Port, Is.EqualTo(2));
            Assert.That(NetGate.Target("nonsense", "tcp://127.0.0.1:2", false, out string why), Is.Null, "a bad flag is an error, not a fallback");
            Assert.That(why, Is.Not.Empty);
        }

        /// <summary><c>--net-relay=$RELAY</c> with RELAY unset, and <c>--net-relay URL</c> with a space: the player named a
        /// relay, so the saved one must not stand in for it.</summary>
        [TestCase("--net-relay=")]
        [TestCase("--net-relay= ")]
        [TestCase("--net-relay")]
        [TestCase("--net-relay", "tcp://127.0.0.1:1")]
        public void AFlagWithoutAnAddressIsAnErrorAndNotAFallback(params string[] flags)
        {
            var args = new List<string> { "game" };
            args.AddRange(flags);
            string flag = NetGate.FlagValue(GameSettings.FindArg(args.ToArray(), "net-relay"), GameSettings.HasFlag(args.ToArray(), "net-relay"));
            foreach (bool automated in new[] { false, true })
            {
                Assert.That(NetGate.Target(flag, "tcp://10.1.2.3:5", automated, out string why), Is.Null);
                Assert.That(why, Is.EqualTo(NetGate.FlagEmpty));
            }
        }

        [Test]
        public void WithoutTheFlagTheSavedAddressStands()
        {
            string[] args = { "game", "--net-relays", "--mods" };
            string flag = NetGate.FlagValue(GameSettings.FindArg(args, "net-relay"), GameSettings.HasFlag(args, "net-relay"));
            Assert.That(NetGate.Target(flag, "tcp://10.1.2.3:5", false, out _).Host, Is.EqualTo("10.1.2.3"));
            Assert.That(NetGate.FlagValue("tcp://127.0.0.1:1", true), Is.EqualTo("tcp://127.0.0.1:1"));
        }

        [Test]
        public void TheSwitchIsOffByDefaultAndTheFlagTurnsItOnForARun()
        {
            var saved = new UserSettings();
            Assert.That(saved.AllowNetworkMods, Is.False);
            Assert.That(saved.NetworkRelay, Is.EqualTo(""));
            Assert.That(saved.WithOverrides(_ => null, _ => false).AllowNetworkMods, Is.False);
            Assert.That(saved.WithOverrides(_ => null, f => f == "allow-network-mods").AllowNetworkMods, Is.True);
            Assert.That(saved.AllowNetworkMods, Is.False, "a run's flag is not saved");
            saved.AllowNetworkMods = true;
            Assert.That(saved.WithOverrides(_ => null, _ => false).AllowNetworkMods, Is.True);
        }
    }
}
