// FFXU (lane B580, endgame-battle-ui): mod API 54 tests — ffxu.cheats.clear_eternal_autolife (the final
// battle's Auto-Life option): the cheat gate, the queued clear, the API 53 isolation, and the bundled
// no-auto-life mod (off by default: the base game; on with Yu Yevon in battle: the clear each update;
// never outside that battle or with the option off). The native rule (actor byte +0x3b and statuses-2
// bit 0x200, allies only) is covered by the actor_hsv tests in ffx-unity-core.
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Modding;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class NoAutoLifeApi54Tests
    {
        /// <summary>Yu Yevon's monster id (0x1000 + 176), as ffxu.state.enemies[i].monster_id shows it.</summary>
        private const int YuYevon = 0x1000 + 176;

        /// <summary>The one refusal toast, as main.lua says it: short enough that one pickup-feed row shows it whole.</summary>
        private const string NoAutoLifeToast = "No eternal Auto-Life needs cheat mods on.";

        private sealed class AutoLifeServices : IModServices, IModCheats, IModAutoLife
        {
            public readonly List<string> Calls = new List<string>();
            public bool Allowed;
            public string Refusal;
            public readonly List<string> LogsList = new List<string>();
            public int Clears;
            private long _nextTicket = 1;

            public void Log(string modId, string text, bool error) { Calls.Add("log " + modId + ": " + text); LogsList.Add(text); }
            public void Toast(string modId, string text, bool error) => Calls.Add("toast " + modId + ": " + text);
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
            public ModFireState ReadFireState() => _fire;
            public FFXU.Runtime.UI.Blitz.BlitzState ReadBlitzState() => null;
            public FFXU.Runtime.UI.FieldMenu.ExtraMenusState ReadExtraMenusState() => default;
            public string SetFireTuning(string modId, float? brightness, float? warmth, bool? weaponFire, bool? bladeFire = null, bool? gearFire = null, string bladeStyle = null) => null;
            public void ClearFireTuning(string modId) { }
            public int RegisterClipOverride(string modId, ModClipRequest request, out string error) { error = "none"; return 0; }
            public bool ClearClipOverride(string modId, int id) => false;
            public void ClearClipOverrides(string modId) { }
            public bool ReadRig(string model, out IReadOnlyList<string> bones, out IReadOnlyList<string> sockets, out string kind, out string error)
            { bones = null; sockets = null; kind = null; error = "none"; return false; }
            public bool ReadSocket(int slot, string name, out ModSocket frame, out string error)
            { frame = default; error = "none"; return false; }

            private readonly ModFireState _fire = new ModFireState(true, true, 4, 1, 1.0f, 1.0f);

            public bool CheatsAllowed => Allowed;

            public long GrantAp(uint mask, uint amount, out string error) { error = "unused"; return 0; }
            public int GrantApResult(long ticket, out string json) { json = ""; return -1; }
            public IReadOnlyList<ModMember> Members() => Array.Empty<ModMember>();

            /// <summary>Every ask that reached the game side, refused or not (the latch test counts these).</summary>
            public int Asks;

            public bool ClearPartyEternalAutolife(out string error)
            {
                Asks++;
                error = Refusal ?? "";
                if (Refusal != null) return false;
                Clears++;
                return true;
            }
        }

        private string _dir;
        private ModState _state;
        private AutoLifeServices _services;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-b580-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _services = new AutoLifeServices();
            _state = new ModState { Map = 7, MapName = "Inner", Update = 1 };
        }

        [TearDown]
        public void RemoveFolder()
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        private static string TomlOf(string id, int api = 54, string extra = "") =>
            $"id = \"{id}\"\nname = \"Mod {id}\"\nversion = \"1.0\"\napi = {api}\n{extra}";

        private void Write(string id, string lua, string toml)
        {
            string folder = Path.Combine(_dir, id);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "mod.toml"), toml);
            if (lua != null) File.WriteAllText(Path.Combine(folder, "main.lua"), lua);
        }

        private ModHost Load()
        {
            var host = new ModHost(_services, _state, null, () => 0);
            host.LoadAll(_dir);
            return host;
        }

        private ModHost LoadBundled(Func<string, bool?> choice = null)
        {
            string bundledRoot = Path.Combine(Application.streamingAssetsPath, "mods");
            if (!Directory.Exists(Path.Combine(bundledRoot, "no-auto-life")))
                Assert.Ignore("StreamingAssets/mods/no-auto-life not present");
            var host = new ModHost(_services, _state, choice, () => 0);
            host.LoadAll(_dir, bundledRoot);
            return host;
        }

        private void YuYevonBattle(bool up = true)
        {
            _state.Battle = true;
            _state.Battlers.Clear();
            _state.Battlers.Add(new ModBattler { Index = 20, Name = "Yu Yevon", Enemy = true, MonsterId = YuYevon, Dead = !up, Hp = up ? 1000 : 0, MaxHp = 1000 });
        }

        [Test]
        public void Api53ModsDoNotSeeClearEternalAutolife()
        {
            Write("old53",
                "ffxu.log('clear:' .. tostring(ffxu.cheats.clear_eternal_autolife) .. ':api:' .. tostring(ffxu.api))",
                TomlOf("old53", 53, "cheats = true\n"));
            var host = Load();
            Assert.That(host.Find("old53").Running, Is.True, host.Find("old53").Error);
            Assert.That(_services.LogsList, Does.Contain("clear:nil:api:" + ModManifest.CurrentApi), "API 53 mods see no API 54 cheat");
            Assert.That(ModManifest.CurrentApi, Is.GreaterThanOrEqualTo(55), "55 B575 (audit-small-fixes); 54 B580 (endgame-battle-ui); 53 B564 (autorun-item-stop)");
        }

        [Test]
        public void ClearEternalAutolifeIsRefusedWithoutCheatsInTheToml()
        {
            _services.Allowed = true;
            Write("plain",
                "local ok, why = ffxu.cheats.clear_eternal_autolife()\nffxu.log('r:' .. tostring(ok) .. ':' .. tostring(why))",
                TomlOf("plain", 54));
            Load();
            Assert.That(_services.Clears, Is.EqualTo(0), "nothing reaches the game");
            Assert.That(_services.LogsList, Has.Some.Contains("refused: " + ModHost.CheatsNotAsked));
            Assert.That(_services.LogsList, Does.Contain("r:false:" + ModHost.CheatsNotAsked));
        }

        [Test]
        public void ClearEternalAutolifeIsRefusedWhileCheatModsAreOff()
        {
            _services.Allowed = false;
            Write("gated",
                "local ok, why = ffxu.cheats.clear_eternal_autolife()\nffxu.log('r:' .. tostring(ok) .. ':' .. tostring(why))",
                TomlOf("gated", 54, "cheats = true\n"));
            Load();
            Assert.That(_services.Clears, Is.EqualTo(0));
            Assert.That(_services.LogsList, Has.Some.Contains("refused: " + ModHost.CheatsOff));
            Assert.That(_services.LogsList, Does.Contain("r:false:" + ModHost.CheatsOff));
        }

        [Test]
        public void ClearEternalAutolifeQueuesWhenAllowedAndCallsDone()
        {
            _services.Allowed = true;
            Write("clearer",
                "local ok = ffxu.cheats.clear_eternal_autolife(function(r) ffxu.log('done:' .. tostring(r.ok) .. ':' .. tostring(r.error)) end)\n" +
                "ffxu.log('queued:' .. tostring(ok))",
                TomlOf("clearer", 54, "cheats = true\n"));
            Load();
            Assert.That(_services.Clears, Is.EqualTo(1), "the clear was queued once");
            Assert.That(_services.LogsList, Does.Contain("queued:true"));
            Assert.That(_services.LogsList, Does.Contain("done:true:nil"));
            Assert.That(_services.Calls.FindAll(c => c.StartsWith("toast ", StringComparison.Ordinal)), Is.Empty,
                "a queued clear is silent: the bundled mod asks every update");
        }

        [Test]
        public void ClearEternalAutolifeSaysTheGamesRefusalOnce()
        {
            _services.Allowed = true;
            _services.Refusal = "not in battle";
            Write("outside",
                "local ok, why = ffxu.cheats.clear_eternal_autolife()\nffxu.log('r:' .. tostring(ok) .. ':' .. tostring(why))",
                TomlOf("outside", 54, "cheats = true\n"));
            Load();
            Assert.That(_services.Clears, Is.EqualTo(0));
            Assert.That(_services.LogsList, Does.Contain("r:false:not in battle"));
            Assert.That(_services.Calls.FindAll(c => c.StartsWith("toast ", StringComparison.Ordinal)).Count, Is.EqualTo(1),
                "one toast for the refused clear");
        }

        [Test]
        public void BundledNoAutoLifeIsOffByDefaultAndCallsNothing()
        {
            _services.Allowed = true;
            var host = LoadBundled();
            var m = host.Find("no-auto-life");
            Assert.That(m, Is.Not.Null);
            Assert.That(m.Running, Is.True, m.Error);
            Assert.That(m.Manifest.Cheats, Is.True, "the mod asks for cheats in its mod.toml");
            Assert.That(m.Manifest.Api, Is.EqualTo(54));

            YuYevonBattle();
            _state.Update = 2;
            host.Fire(ModEvent.Update);
            _state.Update = 3;
            host.Fire(ModEvent.Update);
            Assert.That(_services.Clears, Is.EqualTo(0), "the base game: the option is off, nothing is cleared");

            // the row exists and turning the option on is what arms the calls
            Assert.That(host.SetModSettingValue("no-auto-life", "no_eternal_autolife", true), Is.True);
            _state.Update = 4;
            host.Fire(ModEvent.Update);
            Assert.That(_services.Clears, Is.EqualTo(1), "with the option on and Yu Yevon up, each update asks");
            _state.Update = 5;
            host.Fire(ModEvent.Update);
            Assert.That(_services.Clears, Is.EqualTo(2));
        }

        [Test]
        public void BundledNoAutoLifeNeverCallsOutsideTheYuYevonBattle()
        {
            _services.Allowed = true;
            var host = LoadBundled(id => id == "no-auto-life" ? true : (bool?)null);
            var m = host.Find("no-auto-life");
            Assert.That(m.Running, Is.True, m.Error);
            Assert.That(host.SetModSettingValue("no-auto-life", "no_eternal_autolife", true), Is.True);

            // in the field
            _state.Battle = false;
            _state.Battlers.Clear();
            _state.Update = 2;
            host.Fire(ModEvent.Update);
            Assert.That(_services.Clears, Is.EqualTo(0), "never outside a battle");

            // another battle, Yu Yevon not in it
            _state.Battle = true;
            _state.Battlers.Add(new ModBattler { Index = 20, Name = "Other", Enemy = true, MonsterId = 0x1000 + 42, Hp = 10, MaxHp = 10 });
            _state.Update = 3;
            host.Fire(ModEvent.Update);
            Assert.That(_services.Clears, Is.EqualTo(0), "never in another battle");

            // Yu Yevon down
            YuYevonBattle(up: false);
            _state.Update = 4;
            host.Fire(ModEvent.Update);
            Assert.That(_services.Clears, Is.EqualTo(0), "never once Yu Yevon is down");

            // Yu Yevon up: the clear goes out
            YuYevonBattle();
            _state.Update = 5;
            host.Fire(ModEvent.Update);
            Assert.That(_services.Clears, Is.EqualTo(1));
        }

        [Test]
        public void BundledNoAutoLifeWithCheatModsOffSaysOnceAndAsksNothing()
        {
            _services.Allowed = false;
            var host = LoadBundled();
            var m = host.Find("no-auto-life");
            Assert.That(m.Running, Is.True, m.Error);
            Assert.That(host.SetModSettingValue("no-auto-life", "no_eternal_autolife", true), Is.True);
            YuYevonBattle();
            for (int u = 2; u < 22; u++)
            {
                _state.Update = u;
                host.Fire(ModEvent.Update);
            }
            Assert.That(_services.Asks, Is.EqualTo(0), "the gate is checked before any ask reaches the game");
            Assert.That(_services.Clears, Is.EqualTo(0));
            var toasts = _services.Calls.FindAll(c => c.StartsWith("toast ", StringComparison.Ordinal));
            Assert.That(toasts.Count, Is.EqualTo(1), "one message in twenty updates, never a stream of refusals");
            Assert.That(toasts[0], Is.EqualTo("toast no-auto-life: " + NoAutoLifeToast), "the one message, whole");
            Assert.That(ModHost.ModToast("No eternal Auto-Life", NoAutoLifeToast), Is.EqualTo(NoAutoLifeToast),
                "the row's fitter leaves it whole: no cut, no ellipsis, the switch named");
            Assert.That(ModHost.ToastWidth(NoAutoLifeToast, false), Is.LessThanOrEqualTo(376f),
                "within the room one pickup-feed row shows, by the host's own measure");
            Assert.That(_services.LogsList.FindAll(l => l.Contains("cheat ") && l.Contains("refused:")), Is.Empty, "no host cheat-refusal lines either");
            Assert.That(_services.LogsList.FindAll(l => l.StartsWith("not asking:")), Has.Count.EqualTo(1), "one log line, once");
        }

        [Test]
        public void BundledNoAutoLifeLatchClearsAtTheBattlesEndAndAsksOnceMore()
        {
            _services.Allowed = false;
            _services.Refusal = "not in battle"; // the game's own refusal while in battle: the other latched path
            var host = LoadBundled();
            Assert.That(host.Find("no-auto-life").Running, Is.True);
            Assert.That(host.SetModSettingValue("no-auto-life", "no_eternal_autolife", true), Is.True);

            _services.Allowed = true; // gate on, but the game refuses: still exactly one ask per battle
            YuYevonBattle();
            for (int u = 2; u < 12; u++)
            {
                _state.Update = u;
                host.Fire(ModEvent.Update);
            }
            Assert.That(_services.Asks, Is.EqualTo(1), "a refused ask latches for the rest of the battle");
            var toasts = _services.Calls.FindAll(c => c.StartsWith("toast ", StringComparison.Ordinal));
            Assert.That(toasts, Is.EqualTo(new[] { "toast no-auto-life: " + ModHost.CheatRefusalToast("No eternal Auto-Life", "not in battle") }),
                "one toast, the host's own refusal naming the reason: the gate is on, so the mod's 'needs cheat mods on' would be wrong");

            host.Fire(ModEvent.BattleEnd);
            YuYevonBattle();
            _state.Update = 12;
            host.Fire(ModEvent.Update);
            Assert.That(_services.Asks, Is.EqualTo(2), "a new battle asks once more");
            _state.Update = 13;
            host.Fire(ModEvent.Update);
            Assert.That(_services.Asks, Is.EqualTo(2), "and latches again");
        }

        [Test]
        public void BundledNoAutoLifeLatchAlsoClearsWhenAnUpdateSeesNoBattle()
        {
            _services.Allowed = false;
            var host = LoadBundled();
            Assert.That(host.SetModSettingValue("no-auto-life", "no_eternal_autolife", true), Is.True);
            YuYevonBattle();
            _state.Update = 2;
            host.Fire(ModEvent.Update);
            Assert.That(_services.Calls.FindAll(c => c.StartsWith("toast ", StringComparison.Ordinal)).Count, Is.EqualTo(1));

            _state.Battle = false;
            _state.Update = 3;
            host.Fire(ModEvent.Update); // no battle: the latch clears here too
            YuYevonBattle();
            _state.Update = 4;
            host.Fire(ModEvent.Update);
            Assert.That(_services.Calls.FindAll(c => c.StartsWith("toast ", StringComparison.Ordinal)).Count, Is.EqualTo(2),
                "the next battle says it once more, once");
            Assert.That(_services.Asks, Is.EqualTo(0), "still nothing reached the game with the gate off");
        }

        [Test]
        public void BundledNoAutoLifeStopsAskingWhenTurnedOffMidBattle()
        {
            _services.Allowed = true;
            var host = LoadBundled();
            Assert.That(host.SetModSettingValue("no-auto-life", "no_eternal_autolife", true), Is.True);
            YuYevonBattle();
            _state.Update = 2;
            host.Fire(ModEvent.Update);
            Assert.That(_services.Clears, Is.EqualTo(1));

            // Off again in the same battle (the row is read on every update): no more asks.
            Assert.That(host.SetModSettingValue("no-auto-life", "no_eternal_autolife", false), Is.True);
            for (int u = 3; u < 8; u++)
            {
                _state.Update = u;
                host.Fire(ModEvent.Update);
            }
            Assert.That(_services.Clears, Is.EqualTo(1), "the option off mid-battle stops the clears");
            Assert.That(_services.Calls.FindAll(c => c.StartsWith("toast ", StringComparison.Ordinal)), Is.Empty);
        }

        // Review B580: the Yu Yevon battle is the only one the option is for, so "turn the switch on and it
        // applies from the next battle" was a dead end. Only the toast is latched; the gate is still looked at.
        [Test]
        public void BundledNoAutoLifeStartsAskingWhenCheatModsAreTurnedOnMidBattle()
        {
            _services.Allowed = false;
            var host = LoadBundled();
            Assert.That(host.SetModSettingValue("no-auto-life", "no_eternal_autolife", true), Is.True);
            YuYevonBattle();
            for (int u = 2; u < 6; u++)
            {
                _state.Update = u;
                host.Fire(ModEvent.Update);
            }
            Assert.That(_services.Asks, Is.EqualTo(0), "the gate is off: nothing reaches the game");
            Assert.That(_services.Calls.FindAll(c => c.StartsWith("toast ", StringComparison.Ordinal)).Count, Is.EqualTo(1), "one toast");

            _services.Allowed = true; // the player flips the switch the toast named, mid-battle
            _state.Update = 6;
            host.Fire(ModEvent.Update);
            Assert.That(_services.Clears, Is.EqualTo(1), "the option applies from the next update, not the next battle");
            _state.Update = 7;
            host.Fire(ModEvent.Update);
            Assert.That(_services.Clears, Is.EqualTo(2), "and keeps clearing each update");

            // Off again in the same battle: silent (the one toast was shown), and nothing reaches the game.
            _services.Allowed = false;
            _state.Update = 8;
            host.Fire(ModEvent.Update);
            Assert.That(_services.Asks, Is.EqualTo(2));
            Assert.That(_services.Calls.FindAll(c => c.StartsWith("toast ", StringComparison.Ordinal)).Count, Is.EqualTo(1), "no second toast in one battle");
            Assert.That(_services.LogsList.FindAll(l => l.StartsWith("not asking:")), Has.Count.EqualTo(1), "no second log line either");
        }

        [Test]
        public void BundledNoAutoLifeWithGateOnAsksEachUpdateAndNeverToasts()
        {
            _services.Allowed = true;
            var host = LoadBundled();
            Assert.That(host.SetModSettingValue("no-auto-life", "no_eternal_autolife", true), Is.True);
            YuYevonBattle();
            for (int u = 2; u < 10; u++)
            {
                _state.Update = u;
                host.Fire(ModEvent.Update);
            }
            Assert.That(_services.Asks, Is.EqualTo(8), "one ask per update while the gate is on");
            Assert.That(_services.Clears, Is.EqualTo(8));
            Assert.That(_services.Calls.FindAll(c => c.StartsWith("toast ", StringComparison.Ordinal)), Is.Empty);
        }
    }
}
