// FFXU (lane grant-ap-spheres): mod API 16 tests — collapsible sections (ffxu.menu.section), inline button rows
// (ffxu.menu.row), sectioned ffxu.menu.action, inventory item grants (ffxu.cheats.grant_item), API 15 isolation,
// and the bundled grant-ap mod. Lane B415 (review): ffxu.data.item_name (mod API 29) and the bundled mod's labels
// and rows coming from that lookup; the section's cheats option (mod API 26, landed with B416) is tested here too.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using FFXU.Modding;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        private sealed class ItemCheatServices : Services, IModCheats, IModItemCheats
        {
            public bool Allowed;
            public string Refusal;
            public readonly List<(uint Mask, uint Amount)> ApGrants = new List<(uint, uint)>();
            public readonly List<(uint[] Items, uint[] Amounts)> ItemGrants = new List<(uint[], uint[])>();
            public readonly Dictionary<long, string> Answers = new Dictionary<long, string>();
            public readonly Dictionary<uint, string> Names = new Dictionary<uint, string>();
            private long _nextTicket = 1;

            public bool CheatsAllowed => Allowed;

            public long GrantAp(uint mask, uint amount, out string error)
            {
                error = Refusal ?? "";
                if (Refusal != null) return 0;
                ApGrants.Add((mask, amount));
                return _nextTicket++;
            }

            public int GrantApResult(long ticket, out string json) => PopAnswer(ticket, out json);

            public long GrantItems(uint[] itemIds, uint[] amounts, out string error)
            {
                error = Refusal ?? "";
                if (Refusal != null) return 0;
                ItemGrants.Add(((uint[])itemIds.Clone(), (uint[])amounts.Clone()));
                return _nextTicket++;
            }

            public int GrantItemsResult(long ticket, out string json) => PopAnswer(ticket, out json);

            public string ItemName(uint itemId) => Names.TryGetValue(itemId, out string name) ? name : "";

            public IReadOnlyList<ModMember> Members() => new[]
            {
                new ModMember { Index = 0, Name = "Tidus", Joined = true, SphereLevel = 2, Ap = 0, TotalAp = 100 },
                new ModMember { Index = 1, Name = "Yuna", Joined = true, SphereLevel = 1, Ap = 0, TotalAp = 50 },
            };

            private int PopAnswer(long ticket, out string json)
            {
                if (Answers.TryGetValue(ticket, out json)) { Answers.Remove(ticket); return json == null ? -1 : 1; }
                json = "";
                return 0;
            }
        }

        private static string Api16Toml(string id, bool cheats) => Toml(id, 16, cheats ? "cheats = true\n" : "");
        private static string Api26Toml(string id, bool cheats) => Toml(id, 26, cheats ? "cheats = true\n" : "");

        // ---- API 15 isolation --------------------------------------------------------------------------------------

        [Test]
        public void Api15ModsDoNotSeeApi16MenuOrItemCheats()
        {
            Write("api15",
                "ffxu.log('sec:' .. tostring(ffxu.menu.section) .. ':row:' .. tostring(ffxu.menu.row) .. ':item:' .. tostring(ffxu.cheats.grant_item))\n" +
                "local ok = pcall(function() ffxu.menu.action('a', 'A', function() end, { section = 's' }) end)\n" +
                "ffxu.log('tbl:' .. tostring(ok))",
                Toml("api15", 15, "cheats = true\n"));
            var host = Load();
            Assert.That(host.Find("api15").Running, Is.True, host.Find("api15").Error);
            var logs = _services.Logs("api15");
            Assert.That(logs, Does.Contain("sec:nil:row:nil:item:nil"));
            Assert.That(logs, Does.Contain("tbl:false"), "API 15 action still rejects a table as 4th argument");
        }

        // ---- ffxu.menu.section & ffxu.menu.row ---------------------------------------------------------------------

        [Test]
        public void Api16MenuSectionsAndButtonRowsRegisterReplaceRunAndRemove()
        {
            Write("org", @"
ffxu.menu.section('party', 'Party AP', { collapsed = false, description = 'Whole party AP' })
ffxu.menu.section('chars', 'Characters', { collapsed = true, description = 'Per character' })
ffxu.menu.section('party', 'Party AP Updated', { collapsed = false, description = 'Updated desc' })
ffxu.menu.row('party-row', 'Party', {
  { id = '100', label = '+100', fn = function() ffxu.log('p100') end, description = 'Add 100 AP' },
  { label = '+1000', fn = function() ffxu.log('p1000') end },
}, { section = 'party', description = 'Row fallback' })
ffxu.menu.action('plain', 'Plain Action', function() ffxu.log('plain') end, { section = 'chars', description = 'Single button' })
", Api16Toml("org", false));
            var host = Load();
            var m = host.Find("org");
            Assert.That(m.Running, Is.True, m.Error);
            Assert.That(m.Sections.Count, Is.EqualTo(2));
            Assert.That(m.Sections[0].Id, Is.EqualTo("party"));
            Assert.That(m.Sections[0].Label, Is.EqualTo("Party AP Updated"));
            Assert.That(m.Sections[0].Description, Is.EqualTo("Updated desc"));
            Assert.That(m.Sections[0].Collapsed, Is.False);
            Assert.That(m.Sections[1].Collapsed, Is.True);

            Assert.That(m.Actions.Count, Is.EqualTo(2));
            Assert.That(m.Actions[0].SectionId, Is.EqualTo("party"));
            Assert.That(m.Actions[0].Buttons.Count, Is.EqualTo(2));
            Assert.That(m.Actions[0].Buttons[0].Id, Is.EqualTo("100"));
            Assert.That(m.Actions[0].Buttons[1].Id, Is.EqualTo("2"), "missing button id defaults to 1-based index");
            Assert.That(m.Actions[1].SectionId, Is.EqualTo("chars"));
            Assert.That(m.Actions[1].Buttons, Is.Empty);

            Assert.That(host.RunActionButton("org", "party-row", "100"), Is.Null);
            Assert.That(host.RunActionButton("org", "party-row", "2"), Is.Null);
            Assert.That(host.RunAction("org", "plain"), Is.Null);
            Assert.That(host.RunActionButton("org", "party-row", "nope"), Does.Contain("no longer has that button"));
            Assert.That(_services.Logs("org"), Does.Contain("p100"));
            Assert.That(_services.Logs("org"), Does.Contain("p1000"));
            Assert.That(_services.Logs("org"), Does.Contain("plain"));
        }

        [Test]
        public void Api16MenuValidationAndRemoveHandleEdgeCases()
        {
            Write("empty-btns", "ffxu.menu.row('r', 'Row', {})", Api16Toml("empty-btns", false));
            Write("dup-btns", "ffxu.menu.row('r', 'Row', { { id = 'a', label = 'A', fn = function() end }, { id = 'a', label = 'B', fn = function() end } })", Api16Toml("dup-btns", false));
            Write("bad-sec", "ffxu.menu.section('s', 'Sec', { collapsed = 'yes' })", Api16Toml("bad-sec", false));
            Write("rm-sec", @"
ffxu.menu.section('s1', 'Sec 1')
ffxu.menu.row('r1', 'Row 1', { { label = 'Go', fn = function() end } }, { section = 's1' })
ffxu.log('rm:' .. tostring(ffxu.menu.remove('s1')) .. ':' .. tostring(ffxu.menu.remove('r1')) .. ':' .. tostring(ffxu.menu.remove('s1')))
", Api16Toml("rm-sec", false));
            var host = Load();
            Assert.That(host.Find("empty-btns").Error, Does.Contain("1 to " + ModHost.MaxButtonsPerRow));
            Assert.That(host.Find("dup-btns").Error, Does.Contain("duplicate button id"));
            Assert.That(host.Find("bad-sec").Error, Does.Contain("collapsed must be a boolean"));
            Assert.That(_services.Logs("rm-sec"), Does.Contain("rm:true:true:false"));
            Assert.That(host.Find("rm-sec").Sections, Is.Empty);
            Assert.That(host.Find("rm-sec").Actions, Is.Empty);
        }

        // lane B415 (review): cheats = true on a section asks the host to keep it collapsed and greyed on Esc › Mods
        // while "Allow cheat mods" is off. The option is mod API 26 (the lead's decision): below it the key is not
        // read at all, so a mod written before it keeps its sections as they were
        [Test]
        public void Api26SectionCheatsOptionMarksReplacesAndValidates()
        {
            Write("marks", @"
ffxu.menu.section('cheats', 'Cheats', { collapsed = true, cheats = true, description = 'grants things' })
ffxu.menu.section('plain', 'Plain', { collapsed = false })
ffxu.menu.section('off', 'Off', { cheats = false })
ffxu.menu.section('off', 'Off marked', { cheats = true })
ffxu.menu.section('cheats', 'Cheats replaced', { description = 'no key this time' })
ffxu.menu.section('text', 'Text', 'a description string')
", Api26Toml("marks", false));
            Write("bad-cheats", "ffxu.menu.section('s', 'Sec', { cheats = 'yes' })", Api26Toml("bad-cheats", true));
            Write("old16", "ffxu.menu.section('c', 'C', { cheats = true })\nffxu.menu.section('s', 'S', { cheats = 'yes' })", Api16Toml("old16", true));
            Write("old25", "ffxu.menu.section('c', 'C', { cheats = true })", Toml("old25", 25, "cheats = true\n"));
            var host = Load();
            var m = host.Find("marks");
            Assert.That(m.Running, Is.True, m.Error);
            Assert.That(m.Sections.Count, Is.EqualTo(4));
            Assert.That(m.Sections[0].RequiresCheats, Is.False, "a replace without the key drops the mark, as it drops a collapsed");
            Assert.That(m.Sections[0].Description, Is.EqualTo("no key this time"));
            Assert.That(m.Sections[1].RequiresCheats, Is.False, "a section is unmarked by default");
            Assert.That(m.Sections[2].RequiresCheats, Is.True, "a replace can add the mark");
            Assert.That(m.Sections[3].RequiresCheats, Is.False, "a description string carries no mark");
            Assert.That(host.Find("bad-cheats").Error, Does.Contain("opts.cheats must be a boolean"));
            Assert.That(host.Find("old16").Running, Is.True, host.Find("old16").Error);
            Assert.That(host.Find("old16").Sections[0].RequiresCheats, Is.False, "an API 16 mod's key is not read, nor refused");
            Assert.That(host.Find("old25").Running, Is.True, host.Find("old25").Error);
            Assert.That(host.Find("old25").Sections[0].RequiresCheats, Is.False, "the option is mod API 26");
        }

        // lane B415 (review; the lead's decision): ffxu.data.item_name gives a mod the game's name of an item in the
        // player's language, the lookup the toast of a grant uses. A read, so no cheat gate; nil with a reason when
        // the game gives no name, and nothing at all for a mod below API 29
        [Test]
        public void Api29DataItemNameGivesTheGamesNameOrNilWithAReason()
        {
            var cheats = new ItemCheatServices { Allowed = false };
            _services = cheats;
            cheats.Names[0x2046] = "Nom 8262";
            Write("names", @"
ffxu.log('n:' .. ffxu.data.item_name(0x2046) .. ':' .. ffxu.data.item_name('power_sphere') .. ':' .. ffxu.data.item_name(' Power Sphere '))
local n, why = ffxu.data.item_name(0x2047)
ffxu.log('missing:' .. tostring(n) .. ':' .. why)
local n2, why2 = ffxu.data.item_name(0x2070)
ffxu.log('range:' .. tostring(n2) .. ':' .. why2)
local n3, why3 = ffxu.data.item_name('nope')
ffxu.log('kind:' .. tostring(n3) .. ':' .. why3)
local n4, why4 = ffxu.data.item_name()
ffxu.log('none:' .. tostring(n4) .. ':' .. why4)
", Toml("names", 29)); // no cheats = true: the read needs none
            Write("names28", "ffxu.log('item_name:' .. tostring(ffxu.data.item_name))", Toml("names28", 28));
            var host = Load();
            Assert.That(host.Find("names").Running, Is.True, host.Find("names").Error);
            var logs = cheats.Logs("names"); // the host's "loaded" line, then one entry per ffxu.log line
            Assert.That(logs, Does.Contain("n:Nom 8262:Nom 8262:Nom 8262"), "by id and by the names grant_item takes");
            Assert.That(logs, Does.Contain("missing:nil:no name for item 0x2047: no game is loaded, or it has no such item"));
            string range = "item must be 0x2000..0x206f or a known sphere name";
            Assert.That(logs, Does.Contain("range:nil:" + range));
            Assert.That(logs, Does.Contain("kind:nil:" + range));
            Assert.That(logs, Does.Contain("none:nil:" + range));
            // beside its "loaded" line the host logged nothing of its own: one entry per ffxu.log line
            Assert.That(logs.Count(l => !l.StartsWith("loaded ", StringComparison.Ordinal)), Is.EqualTo(5),
                "one entry per ffxu.log line: no error, no refusal");
            Assert.That(_services.Logs("names28"), Does.Contain("item_name:nil"), "an API 28 mod does not see the read");
        }

        [Test]
        public void Api29DataItemNameIsNilWhenTheHostHasNoItemNames()
        {
            Write("bare", @"
local n, why = ffxu.data.item_name(0x2046)
ffxu.log('bare:' .. tostring(n) .. ':' .. why)
", Toml("bare", 29));
            var host = Load(); // the plain test services implement no item names
            Assert.That(host.Find("bare").Running, Is.True, host.Find("bare").Error);
            Assert.That(_services.Logs("bare"), Does.Contain("bare:nil:no name for item 0x2046: no game is loaded, or it has no such item"));
        }

        [Test]
        public void Api16FailingButtonStopsItsMod()
        {
            Write("boom-btn", "ffxu.menu.row('r', 'Row', { { id = 'b', label = 'Boom', fn = function() error('kaboom') end } })", Api16Toml("boom-btn", false));
            var host = Load();
            string why = host.RunActionButton("boom-btn", "r", "b");
            Assert.That(why, Does.Contain("kaboom"));
            Assert.That(host.Find("boom-btn").Running, Is.False);
        }

        // ---- ffxu.cheats.grant_item --------------------------------------------------------------------------------

        [Test]
        public void Api16GrantItemRespectsCheatGatesAndRefusesCleanly()
        {
            var cheats = new ItemCheatServices { Allowed = true };
            _services = cheats;
            Write("plain", "local ok, why = ffxu.cheats.grant_item('power_sphere', 99)\nffxu.log('r:' .. tostring(ok) .. ':' .. tostring(why))", Api16Toml("plain", false));
            Load();
            Assert.That(cheats.ItemGrants, Is.Empty);
            Assert.That(cheats.Logs("plain"), Does.Contain("r:false:" + ModHost.CheatsNotAsked));

            cheats.Allowed = false;
            Write("off", "local ok, why = ffxu.cheats.grant_item({'power_sphere', 'mana_sphere'}, 99)\nffxu.log('r:' .. tostring(ok) .. ':' .. tostring(why))", Api16Toml("off", true));
            Load();
            Assert.That(cheats.ItemGrants, Is.Empty);
            Assert.That(cheats.Logs("off"), Does.Contain("r:false:" + ModHost.CheatsOff));
            int offToasts = 0;
            foreach (var c in cheats.Calls) if (c.StartsWith("toast off:", StringComparison.Ordinal)) offToasts++;
            Assert.That(offToasts, Is.EqualTo(1), "batch refusal still emits exactly one toast");
        }

        [Test]
        public void Api16GrantItemSupportsSingleBatchPairsCallbacksAndSummaries()
        {
            var cheats = new ItemCheatServices { Allowed = true };
            _services = cheats;
            Write("items", @"
ffxu.log('q1:' .. tostring(ffxu.cheats.grant_item('power_sphere', 99, function(r)
  local it = r.items[1]
  ffxu.log('cb1:' .. tostring(r.ok) .. ':' .. it.item .. ':' .. it.name .. ':' .. it.added .. ':' .. it.count_after)
end)))
ffxu.log('q2:' .. tostring(ffxu.cheats.grant_item({'power_sphere', 'mana_sphere', 'speed_sphere', 'ability_sphere'}, 99)))
ffxu.log('q3:' .. tostring(ffxu.cheats.grant_item({ { 0x2046, 10 }, { item = 'Mana Sphere', amount = 25 } })))
", Api16Toml("items", true));
            var host = Load();
            Assert.That(host.Find("items").Running, Is.True, host.Find("items").Error);
            Assert.That(cheats.ItemGrants, Has.Count.EqualTo(3));
            Assert.That(cheats.ItemGrants[0].Items, Is.EqualTo(new uint[] { 0x2046 }));
            Assert.That(cheats.ItemGrants[0].Amounts, Is.EqualTo(new uint[] { 99 }));
            Assert.That(cheats.ItemGrants[1].Items, Is.EqualTo(new uint[] { 0x2046, 0x2047, 0x2048, 0x2049 }));
            Assert.That(cheats.ItemGrants[1].Amounts, Is.EqualTo(new uint[] { 99, 99, 99, 99 }));
            Assert.That(cheats.ItemGrants[2].Items, Is.EqualTo(new uint[] { 0x2046, 0x2047 }));
            Assert.That(cheats.ItemGrants[2].Amounts, Is.EqualTo(new uint[] { 10, 25 }));
            Assert.That(host.PendingGrants, Is.EqualTo(3));

            cheats.Answers[1] = "{\"ok\":true,\"items\":[{\"item\":8262,\"asked\":99,\"added\":84,\"dropped\":15,\"count_before\":15,\"count_after\":99}]}";
            cheats.Answers[2] = "{\"ok\":true,\"items\":[{\"item\":8262,\"asked\":99,\"added\":0,\"dropped\":99,\"count_before\":99,\"count_after\":99}]}";
            cheats.Answers[3] = "{\"ok\":false,\"error\":\"inventory is full\",\"items\":[{\"item\":8262,\"error\":\"inventory is full\"}]}";
            host.PollCheats();
            Assert.That(host.PendingGrants, Is.EqualTo(0));

            var logs = cheats.Logs("items");
            Assert.That(logs, Does.Contain("cb1:true:8262:Power Sphere:84:99"));
            Assert.That(logs, Does.Contain("cheat grant item: Power Sphere 15 → 99 (+84, 15 past 99 dropped)"));
            Assert.That(logs, Does.Contain("cheat grant item: Power Sphere already at 99"));
            Assert.That(logs, Does.Contain("cheat grant item: refused: inventory is full"));
        }

        [Test]
        public void Api16GrantItemValidatesIdsAndAmounts()
        {
            var cheats = new ItemCheatServices { Allowed = true };
            _services = cheats;
            Write("bad-id", "ffxu.cheats.grant_item(0x1fff, 1)", Api16Toml("bad-id", true));
            Write("bad-name", "ffxu.cheats.grant_item('mega_elixir_nope', 1)", Api16Toml("bad-name", true));
            Write("bad-amt", "ffxu.cheats.grant_item('power_sphere', 100)", Api16Toml("bad-amt", true));
            Write("empty", "ffxu.cheats.grant_item({}, 99)", Api16Toml("empty", true));
            var host = Load();
            Assert.That(host.Find("bad-id").Error, Does.Contain("item must be"));
            Assert.That(host.Find("bad-name").Error, Does.Contain("item must be"));
            Assert.That(host.Find("bad-amt").Error, Does.Contain("amount must be"));
            Assert.That(host.Find("empty").Error, Does.Contain("1 to " + ModHost.MaxGrantItems));
        }

        [Test]
        public void BundledGrantApModLoadsOrganizesSectionsAndGrantsApAndSpheres()
        {
            var cheats = new ItemCheatServices { Allowed = true };
            _services = cheats;
            string bundledDir = Path.Combine(Application.streamingAssetsPath, "mods");
            Assert.That(Directory.Exists(Path.Combine(bundledDir, "grant-ap")), Is.True, "bundled grant-ap folder must exist");

            var host = new ModHost(_services, _state, id => id == "grant-ap" ? true : (bool?)false);
            host.LoadAll(_dir, bundledDir);
            var m = host.Find("grant-ap");
            Assert.That(m, Is.Not.Null);
            Assert.That(m.Running, Is.True, m.Error);
            Assert.That(m.Manifest.Api, Is.EqualTo(35), "cheats = true on a section is mod API 26, ffxu.data.item_name is mod API 29 and the status window is mod API 35 (lane B422)");
            Assert.That(m.Manifest.Enabled, Is.False, "bundled grant-ap stays off by default");
            // Lane B415 layout: Party AP (open), Party Members (collapsed), and the five sphere groups
            Assert.That(m.Sections.Count, Is.EqualTo(7));
            for (int i = 0; i < m.Sections.Count; i++)
                Assert.That(m.Sections[i].RequiresCheats, Is.True, m.Sections[i].Id + " is declared cheats = true: every row of this mod is a cheat");
            Assert.That(m.Sections[0].Id, Is.EqualTo("party-ap"));
            Assert.That(m.Sections[0].Collapsed, Is.False);
            Assert.That(m.Sections[1].Id, Is.EqualTo("members"));
            Assert.That(m.Sections[1].Collapsed, Is.True, "individual characters start collapsed");
            string[] sphereGroups = { "sph-basic", "sph-magic", "sph-key", "sph-stat", "sph-travel" };
            for (int g = 0; g < sphereGroups.Length; g++)
            {
                Assert.That(m.Sections[2 + g].Id, Is.EqualTo(sphereGroups[g]));
                Assert.That(m.Sections[2 + g].Collapsed, Is.True, sphereGroups[g] + " starts collapsed");
            }
            // 1 party row + 7 character rows + basic row + all-4 row + magic row + 2 key rows
            // + 3 stat rows + 2 travel rows
            Assert.That(m.Actions.Count, Is.EqualTo(19)); // 18 rows and the status-window checkbox (lane B422)

            Assert.That(host.RunActionButton("grant-ap", "party-ap-row", "next"), Is.Null);
            Assert.That(cheats.ApGrants, Is.EqualTo(new[] { (0x7fu, 0u) }));

            // Sphere groups: ×1 and ×99 pairs (button ids carry the grant ID in decimal, 0x2000 + the kernel item
            // table index); the labels come from the item-name lookup (BundledGrantApLabelsComeFromTheItemNameLookup)
            Assert.That(host.RunActionButton("grant-ap", "sph-basic-row1", "x1-8262"), Is.Null);
            Assert.That(host.RunActionButton("grant-ap", "sph-basic-row1", "x99-8263"), Is.Null);
            Assert.That(host.RunActionButton("grant-ap", "sph-basic-row1", "x1-8264"), Is.Null);
            Assert.That(host.RunActionButton("grant-ap", "sph-basic-row1", "x99-8265"), Is.Null);
            Assert.That(host.RunActionButton("grant-ap", "sph-basic-all4", "all4"), Is.Null);
            Assert.That(host.RunActionButton("grant-ap", "sph-travel-row1", "x99-8289"), Is.Null); // Friend ×99
            Assert.That(host.RunActionButton("grant-ap", "sph-travel-row2", "x1-8291"), Is.Null);  // Warp ×1
            Assert.That(cheats.ItemGrants, Has.Count.EqualTo(7));
            Assert.That(cheats.ItemGrants[0].Items, Is.EqualTo(new uint[] { 0x2046 }));
            Assert.That(cheats.ItemGrants[0].Amounts, Is.EqualTo(new uint[] { 1 }));
            Assert.That(cheats.ItemGrants[1].Items, Is.EqualTo(new uint[] { 0x2047 }));
            Assert.That(cheats.ItemGrants[1].Amounts, Is.EqualTo(new uint[] { 99 }));
            Assert.That(cheats.ItemGrants[2].Items, Is.EqualTo(new uint[] { 0x2048 }));
            Assert.That(cheats.ItemGrants[3].Items, Is.EqualTo(new uint[] { 0x2049 }));
            Assert.That(cheats.ItemGrants[4].Items, Is.EqualTo(new uint[] { 0x2046, 0x2047, 0x2048, 0x2049 }));
            Assert.That(cheats.ItemGrants[4].Amounts, Is.EqualTo(new uint[] { 99, 99, 99, 99 }));
            Assert.That(cheats.ItemGrants[5].Items, Is.EqualTo(new uint[] { 0x2061 }));
            Assert.That(cheats.ItemGrants[5].Amounts, Is.EqualTo(new uint[] { 99 }));
            Assert.That(cheats.ItemGrants[6].Items, Is.EqualTo(new uint[] { 0x2063 }));
            Assert.That(cheats.ItemGrants[6].Amounts, Is.EqualTo(new uint[] { 1 }));
        }

        [Test]
        public void Api16ActionRowReplacementAndRunActionGuardAndPendingStopAreSafe()
        {
            var cheats = new ItemCheatServices { Allowed = true };
            _services = cheats;
            Write("edge", @"
ffxu.menu.section('same', 'Section Same')
ffxu.menu.action('same', 'Plain', function() ffxu.log('plain') end)
-- Replace plain action with a button row of the same id
ffxu.menu.row('same', 'Row', { { id = 'b1', label = 'Btn', fn = function() ffxu.log('btn') end } })
-- Queue an item grant with callback, then stop before it answers
ffxu.cheats.grant_item({'power_sphere', 'mana_sphere'}, 99, function() ffxu.log('cb-should-not-run') end)
", Api16Toml("edge", true));
            var host = Load();
            var m = host.Find("edge");
            Assert.That(m.Running, Is.True, m.Error);

            // Calling RunAction on a button row returns error cleanly and does NOT stop the mod
            Assert.That(host.RunAction("edge", "same"), Does.Contain("no longer"));
            Assert.That(m.Running, Is.True, "RunAction on a button row must not stop the mod");
            Assert.That(host.RunActionButton("edge", "same", "b1"), Is.Null);
            Assert.That(cheats.Logs("edge"), Does.Contain("btn"));

            // Stop mod while grant is pending: answer still logs/toasts (compact for multi-item), callback skipped
            host.SetEnabled("edge", false);
            Assert.That(m.Running, Is.False);
            cheats.Answers[1] = "{\"ok\":true,\"items\":[" +
                "{\"item\":8262,\"asked\":99,\"added\":97,\"dropped\":2,\"count_before\":2,\"count_after\":99}," +
                "{\"item\":8263,\"asked\":99,\"added\":99,\"dropped\":0,\"count_before\":0,\"count_after\":99}]}";
            host.PollCheats();
            Assert.That(cheats.Logs("edge"), Does.Not.Contain("cb-should-not-run"));
            Assert.That(cheats.Logs("edge"), Does.Contain("cheat grant item: Power Sphere 2 → 99 (+97, 2 past 99 dropped); Mana Sphere 0 → 99 (+99)"));
            // The toast is cut to the pickup feed's one row at a word's end (lane B379); the log line keeps the whole
            Assert.That(cheats.Calls, Has.Some.EqualTo("toast edge: Mod edge: Power Sphere →99 (+97),…"));
        }

        [Test]
        public void Api16RemoveClearsBothActionAndSectionSharingAnId()
        {
            Write("dup-id", @"
ffxu.menu.section('shared', 'Sec')
ffxu.menu.action('shared', 'Act', function() end)
ffxu.log('rm:' .. tostring(ffxu.menu.remove('shared')))
", Api16Toml("dup-id", false));
            var host = Load();
            var m = host.Find("dup-id");
            Assert.That(m.Running, Is.True, m.Error);
            Assert.That(_services.Logs("dup-id"), Does.Contain("rm:true"));
            Assert.That(m.Actions, Is.Empty);
            Assert.That(m.Sections, Is.Empty);
        }

        [Test]
        public void Api16RunActionAndButtonPushFreshStateBeforeInvoking()
        {
            var cheats = new ItemCheatServices { Allowed = true };
            _services = cheats;
            string bundledDir = Path.Combine(Application.streamingAssetsPath, "mods");
            Write("state-check", @"
ffxu.menu.action('plain', 'Plain', function() ffxu.log('plain:' .. tostring(ffxu.state.battle) .. ':' .. tostring(ffxu.state.map)) end)
ffxu.menu.row('row', 'Row', {
  { id = 'b1', label = 'Btn', fn = function() ffxu.log('btn:' .. tostring(ffxu.state.battle) .. ':' .. tostring(ffxu.state.map)) end },
})
ffxu.cheats.grant_item('power_sphere', 1, function() ffxu.log('cb:' .. tostring(ffxu.state.map)) end)
", Api16Toml("state-check", true));
            _state.Battle = false;
            _state.Map = 66;
            var host = new ModHost(_services, _state, id => id == "grant-ap" || id == "state-check" ? true : (bool?)false);
            host.LoadAll(_dir, bundledDir);
            Assert.That(host.Find("grant-ap").Running, Is.True);
            Assert.That(host.Find("state-check").Running, Is.True);
            int grantsAtLoad = cheats.ItemGrants.Count;

            // State changes while no update/battle_start handler exists on either mod
            _state.Battle = true;
            _state.Map = 131;

            Assert.That(host.RunAction("state-check", "plain"), Is.Null);
            Assert.That(host.RunActionButton("state-check", "row", "b1"), Is.Null);
            Assert.That(cheats.Logs("state-check"), Does.Contain("plain:true:131"));
            Assert.That(cheats.Logs("state-check"), Does.Contain("btn:true:131"));

            // Bundled grant-ap sees ffxu.state.battle == true and refuses synchronously without queuing native grants
            Assert.That(host.RunActionButton("grant-ap", "sph-basic-row1", "x1-8262"), Is.Null);
            Assert.That(host.RunActionButton("grant-ap", "party-ap-row", "100"), Is.Null);
            Assert.That(cheats.ItemGrants.Count, Is.EqualTo(grantsAtLoad), "grant-ap must refuse spheres synchronously in battle");
            Assert.That(cheats.ApGrants, Is.Empty, "grant-ap must refuse AP synchronously in battle");
            // Each text leads with the mod's name, so the host keeps the reason whole and cuts the name (lane B379).
            // Only the AP refusal carries AP's reason: a sphere grant is refused for the battle alone (review, B415)
            int battleToasts = 0, apReason = 0;
            foreach (string c in cheats.Calls)
                if (c.StartsWith("toast grant-ap:", StringComparison.Ordinal) && c.Contains("not in battle"))
                {
                    battleToasts++;
                    if (c.Contains("results pay AP")) apReason++;
                }
            Assert.That(battleToasts, Is.EqualTo(2), "one refusal toast for the sphere, one for the AP");
            Assert.That(apReason, Is.EqualTo(1));

            // Pending grant callback also sees fresh state
            _state.Map = 225;
            cheats.Answers[1] = "{\"ok\":true,\"items\":[{\"item\":8262,\"asked\":1,\"added\":1,\"dropped\":0,\"count_before\":0,\"count_after\":1}]}";
            host.PollCheats();
            Assert.That(cheats.Logs("state-check"), Does.Contain("cb:225"));
        }

        // lane B415 (review): the mod's sphere buttons cover the kernel item table's spheres exactly: each of the 30
        // (0x2046..0x2063, which the native test cheats::grant_ap_sphere_list_matches_the_kernel pins) has one ×1 and
        // one ×99 button, no duplicates and nothing outside that range, and every label fits the host's limit
        [Test]
        public void BundledGrantApGrantsEverySphereAtOneAndNinetyNine()
        {
            var cheats = new ItemCheatServices { Allowed = true };
            _services = cheats;
            string bundledDir = Path.Combine(Application.streamingAssetsPath, "mods");
            var host = new ModHost(_services, _state, id => id == "grant-ap" ? true : (bool?)false);
            host.LoadAll(_dir, bundledDir);
            var m = host.Find("grant-ap");
            Assert.That(m.Running, Is.True, m.Error);

            var expected = new HashSet<(uint Item, uint Amount)>();
            for (uint item = 0x2046; item <= 0x2063; item++) { expected.Add((item, 1)); expected.Add((item, 99)); }
            var seen = new HashSet<(uint Item, uint Amount)>();
            int grants = 0;
            foreach (var a in m.Actions)
            {
                Assert.That(a.Buttons.Count, Is.LessThanOrEqualTo(ModHost.MaxButtonsPerRow), a.Id);
                bool sphereSection = a.SectionId.StartsWith("sph-", StringComparison.Ordinal);
                foreach (var b in a.Buttons)
                {
                    Assert.That(b.Label.Length, Is.LessThanOrEqualTo(ModHost.ButtonLabelLength), b.Id + ": '" + b.Label + "'");
                    int amount = b.Id.StartsWith("x1-", StringComparison.Ordinal) ? 1 : b.Id.StartsWith("x99-", StringComparison.Ordinal) ? 99 : 0;
                    if (amount == 0) continue; // "all4" grants the four basic spheres again (the test above checks it)
                    Assert.That(sphereSection, Is.True, $"button {a.Id}/{b.Id} grants a sphere outside the sphere sections");
                    Assert.That(b.Label.EndsWith(amount == 1 ? " ×1" : " ×99", StringComparison.Ordinal), Is.True, b.Label);
                    uint item = uint.Parse(b.Id.Substring(b.Id.IndexOf('-') + 1), System.Globalization.CultureInfo.InvariantCulture);
                    Assert.That(seen.Add((item, (uint)amount)), Is.True, $"{a.Id}/{b.Id} grants sphere {item} at {amount} a second time");
                    // the host takes 8 pending grants at most: answer each ticket as it comes
                    cheats.Answers[grants + 1] = "{\"ok\":true,\"items\":[{\"item\":" + item + ",\"asked\":" + amount + ",\"added\":" + amount
                        + ",\"dropped\":0,\"count_before\":0,\"count_after\":" + amount + "}]}";
                    Assert.That(host.RunActionButton("grant-ap", a.Id, b.Id), Is.Null);
                    host.PollCheats();
                    Assert.That(host.PendingGrants, Is.EqualTo(0), "the grant was answered at once");
                    Assert.That(cheats.ItemGrants.Count, Is.EqualTo(grants + 1));
                    Assert.That(cheats.ItemGrants[grants].Items, Is.EqualTo(new[] { item }));
                    Assert.That(cheats.ItemGrants[grants].Amounts, Is.EqualTo(new[] { (uint)amount }));
                    grants++;
                }
            }
            Assert.That(grants, Is.EqualTo(60));
            Assert.That(seen.SetEquals(expected), Is.True, "every sphere of the item table at ×1 and ×99");
        }

        // lane B415 (review; the lead's decision): the mod carries IDs only. Its sphere names come from the game
        // through ffxu.data.item_name, the lookup the toast of a grant uses, in the player's language: with names from
        // the host they are on the buttons, the rows and the descriptions; with none (before a game is loaded) every
        // button says the item's ID and the section says so. The rows follow the game: registered again when a map
        // loads or a menu opens and a name differs, left alone while they are the same
        [Test]
        public void BundledGrantApLabelsComeFromTheItemNameLookup()
        {
            string bundledDir = Path.Combine(Application.streamingAssetsPath, "mods");
            var cheats = new ItemCheatServices { Allowed = true };
            _services = cheats;
            var host = new ModHost(_services, _state, id => id == "grant-ap" ? true : (bool?)false);
            host.LoadAll(_dir, bundledDir);
            var m = host.Find("grant-ap");
            Assert.That(m.Running, Is.True, m.Error);
            ModMenuAction Row(string id) => m.Actions.Single(a => a.Id == id);
            ModMenuButton Button(string row, string button) => Row(row).Buttons.Single(b => b.Id == button);
            ModMenuSection Section(string id) => m.Sections.Single(s => s.Id == id);

            // no game names yet: a neutral fallback says the item's ID, and the section says so
            Assert.That(Button("sph-basic-row1", "x1-8262").Label, Is.EqualTo("item 0x2046 ×1"));
            Assert.That(Button("sph-basic-row1", "x99-8263").Label, Is.EqualTo("item 0x2047 ×99"));
            Assert.That(Row("sph-basic-row1").Label, Is.EqualTo("item 0x2046 · item 0x2047 · item 0x2048 · item 0x2049"));
            Assert.That(Button("sph-travel-row2", "x99-8291").Label, Is.EqualTo("item 0x2063 ×99"));
            Assert.That(Button("sph-basic-all4", "all4").Description,
                Is.EqualTo("Add 99 item 0x2046, item 0x2047, item 0x2048 and item 0x2049 to the inventory."));
            Assert.That(Section("sph-basic").Description, Does.Contain("names are not available yet"));

            // the game's names arrive (a map loads): the buttons, the rows and the descriptions follow
            cheats.Names[0x2046] = "Nom 8262 Sphere";
            cheats.Names[0x2047] = "Sphere de mana";
            cheats.Names[0x2063] = "Sfera warp";
            host.Fire(ModEvent.MapLoaded, 5, "Besaid");
            Assert.That(Button("sph-basic-row1", "x1-8262").Label, Is.EqualTo("Nom 8262 ×1"), "an English name drops its suffix");
            Assert.That(Button("sph-basic-row1", "x99-8263").Label, Is.EqualTo("Sphere de mana ×99"), "any other language keeps the whole name");
            Assert.That(Button("sph-basic-row1", "x1-8262").Description, Is.EqualTo("Add 1 Nom 8262 Sphere to the inventory."));
            Assert.That(Row("sph-basic-row1").Label, Is.EqualTo("Nom 8262 · Sphere de mana · item 0x2048 · item 0x2049"));
            Assert.That(Row("sph-travel-row2").Label, Is.EqualTo("Sfera warp"));
            Assert.That(Button("sph-travel-row2", "x99-8291").Label, Is.EqualTo("Sfera warp ×99"));

            // a menu opens, or a map loads, and no name differs: nothing is registered again
            long version = host.ActionsVersion;
            host.Fire(ModEvent.MenuOpened, "esc");
            host.Fire(ModEvent.MapLoaded, 6, "Besaid Beach");
            Assert.That(host.ActionsVersion, Is.EqualTo(version), "the same names register nothing again");

            // the game's language changes: the next menu open registers the rows with the new names
            cheats.Names[0x2046] = "Sphère de force";
            host.Fire(ModEvent.MenuOpened, "pc");
            Assert.That(host.ActionsVersion, Is.GreaterThan(version));
            Assert.That(Button("sph-basic-row1", "x99-8262").Label, Is.EqualTo("Sphère de force ×99"));

            // whatever a label says, a button grants the item its id names
            cheats.Answers[1] = "{\"ok\":true,\"items\":[{\"item\":8262,\"asked\":1,\"added\":1,\"dropped\":0,\"count_before\":0,\"count_after\":1}]}";
            Assert.That(host.RunActionButton("grant-ap", "sph-basic-row1", "x1-8262"), Is.Null);
            Assert.That(cheats.ItemGrants.Single().Items, Is.EqualTo(new uint[] { 0x2046 }));
        }

        // lane B415 (review): a row's label joins its spheres' names, and the host cuts a label at 64 characters. The
        // native pin found French over it (four Stat Spheres read 66), so the mod splits a group's rows by label width
        // as well as by count. The real Lua, on names built to sit on the rule: two 30-character names share a row
        // (three would read 96); the width is counted as the host counts it, one unit a UTF-16 code unit, so a
        // 31-unit name whose last character takes two units has a row to itself while two 30-unit ones share; a name
        // of 64 has a row to itself uncut, a longer one is cut by the host, once, and still alone; and when the names
        // grow shorter again the rows there is no longer room for are removed, not left behind with stale labels
        [Test]
        public void BundledGrantApRowsSplitByLabelWidthSoNoRowLabelIsCut()
        {
            string bundledDir = Path.Combine(Application.streamingAssetsPath, "mods");
            var cheats = new ItemCheatServices { Allowed = true };
            _services = cheats;
            var host = new ModHost(_services, _state, id => id == "grant-ap" ? true : (bool?)false);
            host.LoadAll(_dir, bundledDir);
            var m = host.Find("grant-ap");
            Assert.That(m.Running, Is.True, m.Error);
            const string Star = "\U0001D400"; // one character outside the BMP: two UTF-16 code units
            // a name of exactly n units by the host's count (string.Length), accented so no ASCII case hides a miscount
            string Name(int units, bool starLast = false) =>
                "Sphère" + (starLast ? Star : "") + new string('é', units - 6 - (starLast ? 2 : 0));
            Assert.That(Name(30).Length, Is.EqualTo(30));
            Assert.That(Name(31, true).Length, Is.EqualTo(31), "the star is one character and two units");
            uint[] spheres = Enumerable.Range(0x2046, 0x2063 - 0x2046 + 1).Select(i => (uint)i).ToArray();

            // one section's sphere rows in the mod's order: the row's label and the spheres on it (a ×1 button's id
            // carries its sphere's grant ID in decimal)
            List<(string Label, uint[] Items)> Rows(string section)
            {
                var rows = new List<(string Label, int No, uint[] Items)>();
                foreach (var a in m.Actions)
                {
                    if (a.SectionId != section) continue;
                    int at = a.Id.LastIndexOf("-row", StringComparison.Ordinal);
                    if (at < 0) continue; // sph-basic-all4
                    rows.Add((a.Label, int.Parse(a.Id.Substring(at + 4), System.Globalization.CultureInfo.InvariantCulture),
                        a.Buttons.Where(b => b.Id.StartsWith("x1-", StringComparison.Ordinal))
                            .Select(b => uint.Parse(b.Id.Substring(3), System.Globalization.CultureInfo.InvariantCulture)).ToArray()));
                }
                return rows.OrderBy(r => r.No).Select(r => (r.Label, r.Items)).ToList();
            }
            // every row fits whole: no label reaches the host's cut, a row holds four spheres at most, its label is
            // its spheres' names, and no row stops early (when the next row begins with a sphere that would have
            // fit, the mod left room)
            void Fits(List<(string Label, uint[] Items)> rows, Func<uint, string> name)
            {
                Assert.That(rows, Is.Not.Empty);
                for (int i = 0; i < rows.Count; i++)
                {
                    Assert.That(rows[i].Label.Length, Is.LessThanOrEqualTo(ModHost.ActionLabelLength), rows[i].Label);
                    Assert.That(rows[i].Label, Is.EqualTo(string.Join(" · ", rows[i].Items.Select(id => name(id)))), "a row's label is its spheres' names");
                    Assert.That(rows[i].Items.Length, Is.LessThanOrEqualTo(4), "a row holds four spheres (eight buttons) at most");
                    if (i + 1 < rows.Count && rows[i].Items.Length < 4)
                        Assert.That(rows[i].Label.Length + 3 + name(rows[i + 1].Items[0]).Length,
                            Is.GreaterThan(ModHost.ActionLabelLength), $"row {i + 1} could have held the next row's first sphere");
                }
            }
            // after a re-registration: the mod is still running and inside the host's cap of 32 rows (over it
            // ffxu.menu.row refuses and the mod stops)
            void Healthy()
            {
                Assert.That(m.Running, Is.True, m.Error);
                Assert.That(m.Actions.Count, Is.LessThanOrEqualTo(ModHost.MaxActions), "the rows the host takes from a mod");
            }

            // 30 characters a name: two share a row (63), three would read 96
            foreach (uint id in spheres) cheats.Names[id] = Name(30);
            host.Fire(ModEvent.MenuOpened, "pc");
            Healthy();
            var stat = Rows("sph-stat");
            Assert.That(stat.Select(r => r.Items.Length), Is.EqualTo(new[] { 2, 2, 2, 2, 2, 1 }));
            Assert.That(stat[0].Label.Length, Is.EqualTo(63), "30 + \" · \" + 30");
            Assert.That(stat.SelectMany(r => r.Items), Is.EqualTo(new uint[] { 0x2055, 0x2056, 0x2057, 0x2058, 0x2059, 0x205a, 0x205b, 0x205c, 0x205d, 0x205e, 0x204a }),
                "the same spheres in the same order, whatever the split");
            // (the key group's rows stop at three by count, so they are held to the width rule only here, with names
            // long enough to split by it)
            foreach (string section in new[] { "sph-basic", "sph-magic", "sph-key", "sph-stat", "sph-travel" }) Fits(Rows(section), id => Name(30));

            // the width is counted in UTF-16 code units, as the host's cut counts it: 31 units is one too many to
            // share a row (30 code points would have fit), while a 30-unit name still fits beside a 31-unit one (64)
            cheats.Names[0x2055] = Name(31, starLast: true);
            cheats.Names[0x2056] = Name(31);
            host.Fire(ModEvent.MenuOpened, "pc");
            stat = Rows("sph-stat");
            Assert.That(stat.Select(r => r.Items.Length), Is.EqualTo(new[] { 1, 2, 2, 2, 2, 2 }));
            Assert.That(stat[0].Items, Is.EqualTo(new uint[] { 0x2055 }), "31 units alone");
            Assert.That(stat[0].Label, Is.EqualTo(Name(31, true)));
            Assert.That(stat[1].Items, Is.EqualTo(new uint[] { 0x2056, 0x2057 }), "31 + 3 + 30 is 64: the rule's edge, kept");
            Fits(stat, id => cheats.Names[id]);
            Healthy();

            // the rule's ends: a name of 64 fills a row of its own, uncut; a longer one is alone, so the host cuts
            // that one label and nothing beside it (the rows after them pair up again, the last one is alone by count)
            cheats.Names[0x2055] = Name(64);
            cheats.Names[0x2056] = Name(70);
            host.Fire(ModEvent.MenuOpened, "pc");
            stat = Rows("sph-stat");
            Assert.That(stat[0].Items, Is.EqualTo(new uint[] { 0x2055 }));
            Assert.That(stat[0].Label, Is.EqualTo(Name(64)));
            Assert.That(stat[1].Items, Is.EqualTo(new uint[] { 0x2056 }), "a 70-character name has no neighbour");
            Assert.That(stat[1].Label.Length, Is.EqualTo(ModHost.ActionLabelLength));
            Assert.That(stat[1].Label, Does.EndWith("…"), "the host's cut");
            Assert.That(stat.Select(r => r.Items.Length), Is.EqualTo(new[] { 1, 1, 2, 2, 2, 2, 1 }));
            Assert.That(stat.Skip(2).All(r => !r.Label.EndsWith("…", StringComparison.Ordinal)), Is.True, "no other row is cut");
            Healthy();
            Assert.That(m.Actions.Count, Is.EqualTo(27), "18 rows when names fit four to a row, plus the eight the width split adds here, plus the status-window checkbox (lane B422)");

            // short names again (the game's language changed back): four to a row, and the four rows there is no
            // longer room for are removed
            foreach (uint id in spheres) cheats.Names[id] = "Nom " + id;
            host.Fire(ModEvent.MapLoaded, 7, "Besaid");
            Healthy();
            stat = Rows("sph-stat");
            Assert.That(stat.Select(r => r.Items.Length), Is.EqualTo(new[] { 4, 4, 3 }));
            Fits(stat, id => cheats.Names[id]);
            Assert.That(m.Actions.Any(a => a.Id == "sph-stat-row4"), Is.False, "a row with stale labels stays behind otherwise");
            Assert.That(m.Actions.Count, Is.EqualTo(19), "the layout with names that fit four to a row, and the status-window checkbox (lane B422)");
        }

        // lane B415 (review): the cheats-off lock is per section. airship-helper and primer-helper ask for cheats and
        // still have rows that are none (show / hide their window, scan saves): with cheats off those stay usable, while
        // every section grant-ap marked cheats = true reaches the page locked. Through the loader itself
        // (ModRuntime.PublishActions), as play has it.
        [Test]
        public void TheModsPageLocksOnlyTheSectionsAModMarksAsCheats()
        {
            string bundledDir = Path.Combine(Application.streamingAssetsPath, "mods");
            var mods = new GameObject("mod runtime, section-lock test");
            var runtime = mods.AddComponent<ModRuntime>();
            var hostField = typeof(ModRuntime).GetField("_host", BindingFlags.Instance | BindingFlags.NonPublic);
            var publish = typeof(ModRuntime).GetMethod("PublishActions", BindingFlags.Instance | BindingFlags.NonPublic);
            bool savedAllow = UserSettings.Current.AllowCheatMods;
            Exception error = null;
            try
            {
                // the runtime as its Awake builds it, without its Start; its host is replaced by one that has the
                // three bundled mods on (same approach as ModdingToastFitTests' note test)
                string[] on = { "grant-ap", "airship-helper", "primer-helper" };
                var host = new ModHost(runtime, _state, id => Array.IndexOf(on, id) >= 0 ? true : (bool?)false);
                hostField.SetValue(runtime, host);
                host.LoadAll(_dir, bundledDir);
                foreach (string id in on)
                    Assert.That(host.Find(id)?.Running, Is.True, id + ": " + host.Find(id)?.Error);

                UserSettings.Current.AllowCheatMods = false;
                publish.Invoke(runtime, null);
                var grantAp = ModActions.Groups.FirstOrDefault(g => g.ModId == "grant-ap");
                Assert.That(grantAp, Is.Not.Null);
                Assert.That(grantAp.Sections.Count, Is.EqualTo(7));
                Assert.That(grantAp.Sections.All(s => s.Locked), Is.True, "cheats off: every section grant-ap marked is locked");
                foreach (string id in new[] { "airship-helper", "primer-helper" })
                {
                    var readout = ModActions.Groups.FirstOrDefault(g => g.ModId == id)?.Sections.FirstOrDefault(s => s.Id == id);
                    Assert.That(readout, Is.Not.Null, id + " still lists its readout rows");
                    Assert.That(readout.Locked, Is.False, id + "'s readout is no cheat: it stays usable with cheats off");
                }

                UserSettings.Current.AllowCheatMods = true;
                publish.Invoke(runtime, null);
                Assert.That(ModActions.Groups.Where(g => Array.IndexOf(on, g.ModId) >= 0).SelectMany(g => g.Sections).Any(s => s.Locked), Is.False,
                    "cheats on: nothing is locked");
            }
            catch (Exception e) { error = e; }
            // the cleanup must not hide a failure above
            UserSettings.Current.AllowCheatMods = savedAllow;
            hostField.SetValue(runtime, null);
            UnityEngine.Object.DestroyImmediate(mods);
            ModActions.ResetForTest();
            Assert.That(error, Is.Null, error?.ToString());
        }
    }
}
