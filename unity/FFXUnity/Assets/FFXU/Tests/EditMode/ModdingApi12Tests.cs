// FFXU (lane B290, mod-actions): mod API 12 (ffxu.menu, ffxu.cheats) and the Mods page's list, without the game.
using System.Collections.Generic;
using FFXU.Modding;
using FFXU.Runtime.UI;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        /// <summary>The cheat services: a switch for "Allow cheat mods", tickets the test answers, and a party.</summary>
        private sealed class CheatServices : Services, IModCheats
        {
            public bool Allowed;
            public string Refusal;
            public readonly List<(uint Mask, uint Amount)> Grants = new List<(uint, uint)>();
            public readonly Dictionary<long, string> Answers = new Dictionary<long, string>();
            public readonly List<ModMember> Party = new List<ModMember>
            {
                new ModMember { Index = 0, Name = "Tidus", Joined = true, SphereLevel = 3, Ap = 10, TotalAp = 500 },
                new ModMember { Index = 1, Name = "Yuna", Joined = true, SphereLevel = 1, Ap = 0, TotalAp = 100 },
            };

            public bool CheatsAllowed => Allowed;

            public long GrantAp(uint mask, uint amount, out string error)
            {
                error = Refusal ?? "";
                if (Refusal != null) return 0;
                Grants.Add((mask, amount));
                return Grants.Count;
            }

            public int GrantApResult(long ticket, out string json)
            {
                if (Answers.TryGetValue(ticket, out json)) { Answers.Remove(ticket); return json == null ? -1 : 1; }
                json = "";
                return 0;
            }

            public IReadOnlyList<ModMember> Members() => Party;
        }

        private static string Api12Toml(string id, bool cheats) => Toml(id, 12, cheats ? "cheats = true\n" : "");

        // ---- ffxu.menu ---------------------------------------------------------------------------------------------

        [Test]
        public void Api12MenuActionAddsReplacesAndRunsActions()
        {
            Write("acts",
                "ffxu.menu.action('a', 'First', function() ffxu.log('ran a') end, 'Does the first thing')\n" +
                "ffxu.menu.action('b', 'Second', function() ffxu.log('ran b') end)\n" +
                "ffxu.menu.action('a', 'First again', function() ffxu.log('ran a2') end)\n",
                Api12Toml("acts", false));
            var host = Load();
            var m = host.Find("acts");
            Assert.That(m.Running, Is.True, m.Error);
            Assert.That(m.Actions.Count, Is.EqualTo(2), "the same id replaces, a new one adds");
            Assert.That(m.Actions[0].Label, Is.EqualTo("First again"));
            Assert.That(m.Actions[0].Description, Is.EqualTo(""), "a replacement without a description clears it");
            Assert.That(m.Actions[1].Label, Is.EqualTo("Second"));
            Assert.That(host.RunAction("acts", "a"), Is.Null);
            Assert.That(host.RunAction("acts", "b"), Is.Null);
            Assert.That(_services.Logs("acts").FindAll(l => l.StartsWith("ran ")), Is.EqualTo(new[] { "ran a2", "ran b" }));
            Assert.That(host.RunAction("acts", "zzz"), Does.Contain("no longer"));
            Assert.That(host.RunAction("nobody", "a"), Does.Contain("not running"));
        }

        [Test]
        public void Api12MenuActionChecksItsArgumentsAndCap()
        {
            Write("bad-fn", "ffxu.menu.action('x', 'X', 42)", Api12Toml("bad-fn", false));
            Write("bad-id", "ffxu.menu.action('', 'X', function() end)", Api12Toml("bad-id", false));
            Write("too-many",
                "for i = 1, " + (ModHost.MaxActions + 1) + " do ffxu.menu.action('a' .. i, 'A' .. i, function() end) end",
                Api12Toml("too-many", false));
            Write("api11", "ffxu.log('menu:' .. tostring(ffxu.menu) .. ':' .. tostring(ffxu.cheats))", Toml("api11", 11));
            var host = Load();
            Assert.That(host.Find("bad-fn").Error, Does.Contain("handler must be a function"));
            Assert.That(host.Find("bad-id").Error, Does.Contain("id must be"));
            Assert.That(host.Find("too-many").Error, Does.Contain(ModHost.MaxActions + " actions at most"));
            Assert.That(_services.Logs("api11"), Does.Contain("menu:nil:nil"), "API 1-11 mods see no ffxu.menu or ffxu.cheats");
        }

        [Test]
        public void Api12MenuRemoveDropsAnActionAndStopClearsThemAll()
        {
            Write("rm",
                "ffxu.menu.action('a', 'A', function() end)\n" +
                "ffxu.menu.action('b', 'B', function() end)\n" +
                "ffxu.log('removed:' .. tostring(ffxu.menu.remove('a')) .. ':' .. tostring(ffxu.menu.remove('nope')))",
                Api12Toml("rm", false));
            var host = Load();
            var m = host.Find("rm");
            Assert.That(_services.Logs("rm"), Does.Contain("removed:true:false"));
            Assert.That(m.Actions.Count, Is.EqualTo(1));
            Assert.That(m.Actions[0].Id, Is.EqualTo("b"));
            var list = new List<ModHost.Mod>();
            host.ActionMods(list);
            Assert.That(list, Has.Count.EqualTo(1));
            int version = host.ActionsVersion;
            host.SetEnabled("rm", false);
            Assert.That(m.Actions.Count, Is.EqualTo(0), "a stopped mod's actions go");
            Assert.That(host.ActionsVersion, Is.Not.EqualTo(version), "and the Mods page hears of it");
            host.ActionMods(list);
            Assert.That(list, Is.Empty, "mods without actions are not listed");
        }

        [Test]
        public void Api12AFailingActionStopsItsModAndSaysWhy()
        {
            Write("boom", "ffxu.menu.action('x', 'X', function() error('kaput') end)", Api12Toml("boom", false));
            var host = Load();
            string why = host.RunAction("boom", "x");
            Assert.That(why, Does.Contain("kaput"));
            Assert.That(host.Find("boom").Running, Is.False);
        }

        // ---- ffxu.cheats -------------------------------------------------------------------------------------------

        [Test]
        public void Api12GrantApIsRefusedWithoutCheatsInTheToml()
        {
            var cheats = new CheatServices { Allowed = true };
            _services = cheats;
            Write("plain", "local ok, why = ffxu.cheats.grant_ap(0, 100)\nffxu.log('r:' .. tostring(ok) .. ':' .. tostring(why))",
                Api12Toml("plain", false));
            Load();
            Assert.That(cheats.Grants, Is.Empty);
            Assert.That(cheats.Logs("plain"), Has.Some.Contains("refused: " + ModHost.CheatsNotAsked));
            Assert.That(cheats.Logs("plain"), Does.Contain("r:false:" + ModHost.CheatsNotAsked));
            // The toast says the reason said short (lane B370); the log and the answer keep the whole of it
            Assert.That(cheats.Calls, Has.Some.EqualTo("toast plain: " + ModHost.CheatRefusalToast("Mod plain", ModHost.CheatsNotAsked)),
                "the toast is the reason, said short");
        }

        [Test]
        public void Api12GrantApIsRefusedWhileCheatModsAreOff()
        {
            var cheats = new CheatServices { Allowed = false };
            _services = cheats;
            Write("ch", "local ok, why = ffxu.cheats.grant_ap('all', 'next')\nffxu.log('r:' .. tostring(ok) .. ':' .. tostring(why))\n" +
                "ffxu.log('allowed:' .. tostring(ffxu.cheats.allowed()))", Api12Toml("ch", true));
            Load();
            Assert.That(cheats.Grants, Is.Empty, "nothing reaches the game");
            Assert.That(cheats.Logs("ch"), Does.Contain("r:false:" + ModHost.CheatsOff));
            Assert.That(cheats.Logs("ch"), Does.Contain("allowed:false"));
            Assert.That(cheats.Errors, Has.Some.Contains("grant AP for the next S.Lv to the party: refused: " + ModHost.CheatsOff),
                "one log line");
            int toasts = 0;
            foreach (var c in cheats.Calls) if (c.StartsWith("toast ch:", System.StringComparison.Ordinal)) toasts++;
            Assert.That(toasts, Is.EqualTo(1), "one toast");
        }

        [Test]
        public void Api12GrantApWithBothGatesQueuesAndAnswersWithOneLogAndToast()
        {
            var cheats = new CheatServices { Allowed = true };
            _services = cheats;
            Write("ok",
                "ffxu.log('allowed:' .. tostring(ffxu.cheats.allowed()))\n" +
                "ffxu.log('q:' .. tostring(ffxu.cheats.grant_ap(0, 1000, function(r)\n" +
                "  local m = r.members[1]\n" +
                "  ffxu.log('done:' .. tostring(r.ok) .. ':' .. m.index .. ':' .. m.added .. ':' .. m.level_before .. '>' .. m.level_after)\n" +
                "end)))\n" +
                "ffxu.log('q2:' .. tostring(ffxu.cheats.grant_ap('all', 'next')))",
                Api12Toml("ok", true));
            var host = Load();
            Assert.That(host.Find("ok").Running, Is.True, host.Find("ok").Error);
            Assert.That(cheats.Grants, Is.EqualTo(new[] { (1u, 1000u), (0x7fu, 0u) }), "member 0 = bit 0, 'all' = 7 bits, 'next' = 0");
            Assert.That(cheats.Logs("ok"), Does.Contain("allowed:true"));
            Assert.That(cheats.Logs("ok"), Does.Contain("q:true"));
            Assert.That(host.PendingGrants, Is.EqualTo(2));

            host.PollCheats();
            Assert.That(host.PendingGrants, Is.EqualTo(2), "nothing answered yet: both wait");
            cheats.Answers[1] = "{\"ok\":true,\"members\":[{\"chr\":0,\"added\":1000,\"dropped\":0,\"level_before\":3,\"level_after\":5," +
                "\"ap_before\":10,\"ap_after\":30}]}";
            cheats.Answers[2] = "{\"ok\":false,\"error\":\"not in battle (the results pay AP there)\",\"members\":[]}";
            host.PollCheats();
            Assert.That(host.PendingGrants, Is.EqualTo(0));
            var logs = cheats.Logs("ok");
            Assert.That(logs, Does.Contain("done:true:0:1000:3>5"), "the callback gets the result");
            Assert.That(logs, Does.Contain("cheat grant AP: Tidus S.Lv 3 → 5 (+1,000 AP)"));
            Assert.That(logs, Does.Contain("cheat grant AP: refused: not in battle (the results pay AP there)"));
            // The toast is cut to the pickup feed's one row at a word's end (lane B379)
            Assert.That(cheats.Calls, Does.Contain("toast ok: Mod ok: grant AP Tidus S.Lv 3 → 5…"));
        }

        [Test]
        public void Api12GrantApChecksWhoAndAmountAndTheWaitingCap()
        {
            var cheats = new CheatServices { Allowed = true };
            _services = cheats;
            Write("who", "ffxu.cheats.grant_ap(7, 100)", Api12Toml("who", true));
            Write("amt", "ffxu.cheats.grant_ap(0, 0)", Api12Toml("amt", true));
            Write("big", "ffxu.cheats.grant_ap(0, " + (ModHost.GrantApMax + 1) + ")", Api12Toml("big", true));
            Write("many",
                "local last\nfor i = 1, " + (ModHost.MaxPendingGrants + 1) + " do local ok, why = ffxu.cheats.grant_ap(1, 5) last = why end\n" +
                "ffxu.log('last:' .. tostring(last))", Api12Toml("many", true));
            var host = Load();
            Assert.That(host.Find("who").Error, Does.Contain("who must be"));
            Assert.That(host.Find("amt").Error, Does.Contain("the amount must be"));
            Assert.That(host.Find("big").Error, Does.Contain("the amount must be"));
            Assert.That(cheats.Logs("many"), Has.Some.Contains("grants are already waiting"));
            Assert.That(cheats.Grants, Has.Count.EqualTo(ModHost.MaxPendingGrants));
        }

        [Test]
        public void Api12GrantApPassesTheGamesRefusalOn()
        {
            var cheats = new CheatServices { Allowed = true, Refusal = "no save is loaded" };
            _services = cheats;
            Write("g", "local ok, why = ffxu.cheats.grant_ap(1, 100)\nffxu.log('r:' .. tostring(ok) .. ':' .. why)", Api12Toml("g", true));
            Load();
            Assert.That(cheats.Logs("g"), Does.Contain("r:false:no save is loaded"));
            Assert.That(cheats.Errors, Has.Some.Contains("grant 100 AP to Yuna: refused: no save is loaded"));
        }

        [Test]
        public void Api12CheatsMembersReadsTheParty()
        {
            var cheats = new CheatServices { Allowed = false };
            _services = cheats;
            Write("mem",
                "local ms = ffxu.cheats.members()\n" +
                "ffxu.log(#ms .. ':' .. ms[1].name .. ':' .. ms[1].s_lv .. ':' .. ms[1].ap .. ':' .. ms[1].total_ap .. ':' .. tostring(ms[2].joined))",
                Api12Toml("mem", false));
            Load();
            Assert.That(cheats.Logs("mem"), Does.Contain("2:Tidus:3:10:500:true"), "members() needs no cheat permission (it reads)");
        }

        [Test]
        public void Api12CheatsWithoutTheCheatServicesAreMissing()
        {
            Write("none", "local ok, why = ffxu.cheats.grant_ap(0, 1)\nffxu.log('r:' .. tostring(ok) .. ':' .. why)", Api12Toml("none", true));
            Load();
            Assert.That(_services.Logs("none"), Does.Contain("r:false:" + ModHost.CheatsMissing));
        }

        [Test]
        public void ManifestReadsCheatsAndRefusesANonBoolean()
        {
            var m = ModManifest.Parse(Api12Toml("c", true), "c", out string error);
            Assert.That(error, Is.Null.Or.Empty);
            Assert.That(m.Cheats, Is.True);
            Assert.That(ModManifest.Parse(Api12Toml("c", false), "c", out _).Cheats, Is.False, "off unless asked");
            Assert.That(ModManifest.Parse(Toml("c", 12, "cheats = \"yes\"\n"), "c", out error), Is.Null);
            Assert.That(error, Does.Contain("'cheats' must be true or false"));
        }

        // ---- the Mods page's list ------------------------------------------------------------------------------------

        [Test]
        public void ModActionsListsOnlyModsWithActionsByNameAndFiltersEveryWord()
        {
            try
            {
                var a = new ModActionGroup { ModId = "zz", Name = "Alpha" };
                a.Actions.Add(new ModAction { Id = "1", Label = "Grant 100 AP", Description = "Tidus gets AP" });
                a.Actions.Add(new ModAction { Id = "2", Label = "Heal", Description = "" });
                var b = new ModActionGroup { ModId = "aa", Name = "beta" };
                b.Actions.Add(new ModAction { Id = "3", Label = "Grant gil" });
                var empty = new ModActionGroup { ModId = "e", Name = "Empty" };
                int version = ModActions.Version;
                ModActions.Set(new[] { b, empty, a });
                Assert.That(ModActions.Version, Is.Not.EqualTo(version));
                Assert.That(ModActions.Groups, Has.Count.EqualTo(2), "a mod without actions is not listed");
                Assert.That(ModActions.Groups[0].Name, Is.EqualTo("Alpha"), "by name, any case");
                Assert.That(ModActions.Count, Is.EqualTo(3));
                var found = new List<(ModActionGroup, ModAction)>();
                ModActions.Filter(ModActions.Groups, "grant", found);
                Assert.That(found, Has.Count.EqualTo(2));
                ModActions.Filter(ModActions.Groups, "GRANT tidus", found);
                Assert.That(found, Has.Count.EqualTo(1), "every word must match (label, description or mod name)");
                Assert.That(found[0].Item2.Id, Is.EqualTo("1"));
                ModActions.Filter(ModActions.Groups, "beta", found);
                Assert.That(found, Has.Count.EqualTo(1), "the mod's name matches its actions");
                ModActions.Filter(ModActions.Groups, "  ", found);
                Assert.That(found, Is.Empty);
            }
            finally { ModActions.ResetForTest(); }
        }
    }
}
