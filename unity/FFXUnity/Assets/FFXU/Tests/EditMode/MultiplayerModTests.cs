// FFXU (lane B604, mp-plugin): the bundled multiplayer mod. First of all it is off: its manifest says so, a fresh
// profile does not run it, and even switched on it opens no link without the player's "Allow network mods".
using System;
using System.IO;
using FFXU.Modding;
using FFXU.Modding.Net;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed partial class MultiplayerModTests
    {
        private const string Id = "multiplayer";
        private string _dir;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-b604-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void RemoveFolder() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

        private static string Bundled => Path.Combine(Application.streamingAssetsPath, "mods");

        /// <summary>A network that counts every question about it: a link is never opened without asking for the relay.</summary>
        private sealed class CountingNet : ModNetPlainServices, IModNet
        {
            public bool Allowed;
            public int AllowedAsked, RelayAsked;
            public bool NetworkModsAllowed { get { AllowedAsked++; return Allowed; } }
            public NetAddress NetRelay(out string why)
            {
                RelayAsked++;
                return NetGate.Target("tcp://127.0.0.1:9", "", true, out why);
            }
        }

        /// <summary>The mods as a player's build has them, with nothing but <paramref name="choice"/> decided by the player.</summary>
        private ModHost LoadBundled(IModServices services, bool? choice)
        {
            // only this mod's own default is under test; the other bundled mods stay out of the way
            var host = new ModHost(services, new ModState { Map = 7, Update = 1 }, id => id == Id ? choice : false, () => 0);
            host.LoadAll(Path.Combine(_dir, "mods"), Bundled);
            return host;
        }

        [Test]
        public void TheManifestIsOffByDefaultAndAsksForTheNetwork()
        {
            string text = File.ReadAllText(Path.Combine(Bundled, Id, ModManifest.FileName));
            var manifest = ModManifest.Parse(text, Id, out string error);
            Assert.That(manifest, Is.Not.Null, error);
            Assert.That(manifest.Enabled, Is.False, "off by default, in every build");
            Assert.That(manifest.Net, Is.True);
            Assert.That(manifest.Cheats, Is.False);
            Assert.That(manifest.Api, Is.InRange(56, ModManifest.CurrentApi));
        }

        [Test]
        public void AFreshProfileDoesNotRunItAndOpensNoLink()
        {
            // the network would be allowed: only the mod's own default keeps it quiet
            var services = new CountingNet { Allowed = true };
            var host = LoadBundled(services, null);
            for (int i = 0; i < 10; i++) { host.Fire(ModEvent.Frame, 0.016); host.Fire(ModEvent.Update); }
            var mod = host.Find(Id);
            Assert.That(mod, Is.Not.Null);
            Assert.That((mod.Enabled, mod.Running, mod.Error), Is.EqualTo((false, false, "")));
            Assert.That(mod.HandlerCount, Is.Zero);
            Assert.That((services.AllowedAsked, services.RelayAsked), Is.EqualTo((0, 0)), "nothing asked for the network");
            Assert.That(services.Logs, Is.Empty);
        }

        [Test]
        public void SwitchedOnItRunsWithoutAskingForARelayWhileNetworkModsAreOff()
        {
            var services = new CountingNet { Allowed = false };
            var host = LoadBundled(services, true);
            for (int i = 0; i < 10; i++) host.Fire(ModEvent.Frame, 0.016);
            Assert.That(host.Find(Id).Running, Is.True, host.Find(Id).Error);
            Assert.That(services.RelayAsked, Is.Zero, "the switch is asked before any address");
        }

        [Test]
        public void ItsManifestAloneDoesNotOpenALink()
        {
            // the real manifest with a script that tries: the player's switch still decides
            string folder = Path.Combine(_dir, "mods", Id);
            Directory.CreateDirectory(folder);
            File.Copy(Path.Combine(Bundled, Id, ModManifest.FileName), Path.Combine(folder, ModManifest.FileName));
            File.WriteAllText(Path.Combine(folder, "main.lua"),
                "local link, why = ffxu.net.connect{ name = 'Tidus' } ffxu.log(tostring(link) .. ' ' .. tostring(why))");
            var services = new CountingNet { Allowed = false };
            LoadBundled(services, true);
            Assert.That(services.Logs, Does.Contain("false " + ModHost.NetOff));
            Assert.That(services.RelayAsked, Is.Zero);
        }
    }
}
