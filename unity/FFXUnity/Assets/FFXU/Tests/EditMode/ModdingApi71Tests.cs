// FFXU (lane B618, mp-avatars-and-model-override): mod API 71 tests. ffxu.field.override_leader_model draws the leader as
// another member for as long as a mod wants it, over the choice of set_leader_model, which is kept and comes back by itself;
// the people of the story that can be walked as beside the party; the bundled Walking model mod under an override.
using System.IO;
using System.Linq;
using FFXU.Modding;
using FFXU.Runtime;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        private const string Walker = "ffxu.field.set_leader_model('yuna', 'wedding')\n";

        /// <summary>Who the leader is drawn as now, and whose choice waits under it.</summary>
        private static string Leader() => $"{WalkModel.ActiveMember}/{WalkModel.ActiveOutfit} over {WalkModel.ChosenMember}/{WalkModel.ChosenOutfit}";

        [Test]
        public void Api71AnOlderModHasNoOverrideAndSeesOnesOfOthers()
        {
            Assert.That(ModManifest.CurrentApi, Is.GreaterThanOrEqualTo(71));
            Write("old", "ffxu.log(tostring(ffxu.field.override_leader_model))", Toml("old", 70));
            Write("new", @"
                assert(ffxu.field.override_leader_model('jecht'))
                ffxu.log(type(ffxu.field.override_leader_model))", Toml("new", 71));
            Write("reads", @"
                ffxu.on('leader_changed', function()
                    local m = ffxu.field.leader_model()
                    local o = m.override
                    ffxu.log(m.id .. ' ' .. tostring(m.owner) .. ' ' .. (o and o.id .. ' ' .. o.outfit .. ' ' .. o.owner .. ' ' .. o.owner_name or 'none'))
                end)", Toml("reads", 38));
            var host = Load();
            foreach (string id in new[] { "old", "new", "reads" }) Assert.That(host.Find(id).Running, Is.True, host.Find(id).Error);
            Assert.That((LastLine(_services, "old"), LastLine(_services, "new")), Is.EqualTo(("nil", "function")));
            WalkModel.Report("c001", "n238", WalkModel.StatusShown);
            host.PollLeader();
            Assert.That(LastLine(_services, "reads"), Is.EqualTo("tidus nil jecht  new Mod new"),
                "FFXU may draw another model than any walking-model mod chose, so each of them can see why");
            host.SetEnabled("new", false);
            host.PollLeader();
            Assert.That(LastLine(_services, "reads"), Is.EqualTo("tidus nil none"));
            host.UnloadAll();
        }

        [Test]
        public void Api71AnOverrideKeepsTheChoiceAndGivesItBack()
        {
            Write("walk", Walker + "ffxu.on('update', function() if AGAIN then AGAIN = nil ffxu.field.set_leader_model('lulu') end end)", Toml("walk", 38));
            Write("mp", @"
                ffxu.on('update', function()
                    if WANT == nil then return end
                    local a, why = ffxu.field.override_leader_model(WANT or nil, OUTFIT)
                    ffxu.log(tostring(a) .. ':' .. tostring(why))
                    WANT = nil
                end)", Toml("mp", 71));
            var host = Load();
            string Want(string lua)
            {
                host.Find("mp").Script.DoString("OUTFIT = nil " + lua);
                host.Fire(ModEvent.Update);
                return LastLine(_services, "mp");
            }
            Assert.That(Leader(), Is.EqualTo("yuna/wedding over yuna/wedding"));
            Assert.That(Want("WANT = 'Rikku'"), Is.EqualTo("true:nil"));
            Assert.That(Leader(), Is.EqualTo("rikku/ over yuna/wedding"));
            Assert.That(WalkModel.Visual("c001", false, false, false), Is.EqualTo("c007"));
            Assert.That(WalkModel.Owner, Is.EqualTo("walk"), "the choice is still its own");

            int revision = WalkModel.Revision;
            Assert.That(Want("WANT = 'rikku'"), Is.EqualTo("true:nil"));
            Assert.That(WalkModel.Revision, Is.EqualTo(revision), "the same again changes nothing");

            // the walking-model mod chooses anew meanwhile: kept for later, and it is not told off
            host.Find("walk").Script.DoString("AGAIN = true");
            host.Fire(ModEvent.Update);
            Assert.That(Leader(), Is.EqualTo("rikku/ over lulu/"));

            Assert.That(Want("WANT = 'nobody'"), Does.StartWith("false:").And.Contain("nobody"));
            Assert.That(Want("WANT = 'jecht' OUTFIT = 'wedding'"), Does.StartWith("false:").And.Contain("jecht"));
            Assert.That(Leader(), Is.EqualTo("rikku/ over lulu/"), "a refusal changes nothing");

            Assert.That(Want("WANT = 'tidus'"), Is.EqualTo("true:nil"));
            Assert.That(Leader(), Is.EqualTo("tidus/ over lulu/"), "the story's own leader, whoever was chosen");
            Assert.That(WalkModel.Chosen, Is.False);
            Assert.That(WalkModel.Visual("c001", false, false, false), Is.Null);

            Assert.That(Want("WANT = false"), Is.EqualTo("true:nil"));
            Assert.That(Leader(), Is.EqualTo("lulu/ over lulu/"), "nil gives it back");
            Assert.That(WalkModel.Overridden, Is.False);
            Assert.That(Want("WANT = false"), Is.EqualTo("true:nil"), "with nothing to give back");
            host.UnloadAll();
        }

        [TestCase("disabled")]
        [TestCase("failed")]
        [TestCase("reloaded without it")]
        [TestCase("all stopped")]
        public void Api71AStoppedModsOverrideGoesWithIt(string how)
        {
            Write("walk", Walker, Toml("walk", 38));
            Write("mp", "ffxu.field.override_leader_model('braska')\nffxu.on('update', function() if BROKEN then local x = nil x.y = 1 end end)", Toml("mp", 71));
            var host = Load();
            Assert.That(Leader(), Is.EqualTo("braska/ over yuna/wedding"));
            switch (how)
            {
                case "disabled": host.SetEnabled("mp", false); break;
                case "failed":
                    host.Find("mp").Script.DoString("BROKEN = true");
                    for (int i = 0; i < 8 && host.Find("mp").Running; i++) host.Fire(ModEvent.Update);
                    Assert.That(host.Find("mp").Running, Is.False);
                    break;
                case "reloaded without it":
                    Write("mp", "", Toml("mp", 71));
                    host.Reload("mp");
                    break;
                case "all stopped": host.UnloadAll(); break;
            }
            Assert.That(WalkModel.Overridden, Is.False);
            Assert.That(Leader(), Is.EqualTo(how == "all stopped" ? "tidus/ over tidus/" : "yuna/wedding over yuna/wedding"));
            host.UnloadAll();
        }

        [Test]
        public void Api71TheChoosingModMayStopUnderAnOverride()
        {
            Write("walk", Walker, Toml("walk", 38));
            Write("mp", "ffxu.field.override_leader_model('auron')", Toml("mp", 71));
            var host = Load();
            host.SetEnabled("walk", false);
            Assert.That(Leader(), Is.EqualTo("auron/ over tidus/"), "its choice is gone, the override stays");
            host.SetEnabled("mp", false);
            Assert.That(WalkModel.Chosen, Is.False);
            host.UnloadAll();
        }

        [Test]
        public void Api71TheLastOverrideIsOnTopAndTheOneUnderItComesBack()
        {
            Write("a", "ffxu.field.override_leader_model('auron')", Toml("a", 71));
            Write("b", "ffxu.field.override_leader_model('braska')", Toml("b", 71));
            var host = Load();
            Assert.That(WalkModel.ActiveMember, Is.EqualTo("braska"));
            Assert.That(WalkModel.TryOverride("lulu", null, "a", "A", out _), Is.True);
            Assert.That(WalkModel.ActiveMember, Is.EqualTo("braska"), "another model for the one below does not lift it");
            host.SetEnabled("b", false);
            Assert.That(WalkModel.ActiveMember, Is.EqualTo("lulu"));
            host.SetEnabled("a", false);
            Assert.That(WalkModel.Overridden, Is.False);
            host.UnloadAll();
        }

        [Test]
        public void Api71TheCostumesOfTheSettingsAreReadToo()
        {
            Write("reads", @"
                ffxu.on('update', function()
                    local c = ffxu.field.leader_model().costumes
                    ffxu.log('yuna=' .. c.yuna .. ' rikku=' .. c.rikku)
                end)", Toml("reads", 38));
            var host = Load();
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "reads"), Is.EqualTo("yuna= rikku="));
            FFXU.Runtime.Looks.ModelDetail.ModelDetailSettings.OverrideX2ForTest("wedding", "", false);
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "reads"), Is.EqualTo("yuna=wedding rikku="));
            // an override is the member in their own clothes, whatever costume the settings have
            WalkModel.TryOverride("yuna", null, "x", "X", out _);
            Assert.That(WalkModel.Visual("c001", false, false, true), Is.EqualTo("c002"));
            host.UnloadAll();
        }

        [Test]
        public void Api71ArgumentsOfTheWrongTypeAreErrors()
        {
            Write("bad", "ffxu.field.override_leader_model(3)", Toml("bad", 71));
            var host = Load();
            Assert.That(host.Find("bad").Error, Does.Contain("override_leader_model: 'id' must be a string or nil"));
            host.UnloadAll();
        }

        [Test]
        public void Api71MembersHasTheStorysPeopleAndTheirNumbers()
        {
            const string list = @"
                local out = {}
                for _, m in ipairs(ffxu.field.members()) do out[#out + 1] = m.id .. ':' .. tostring(m.model_id) end
                ffxu.log(table.concat(out, ' '))";
            Write("old", list, Toml("old", 70));
            Write("new", list, Toml("new", 71));
            var host = Load();
            Assert.That(LastLine(_services, "old"), Is.EqualTo("tidus:nil yuna:nil auron:nil wakka:nil lulu:nil kimahri:nil rikku:nil"));
            Assert.That(LastLine(_services, "new"), Is.EqualTo("tidus:1 yuna:2 auron:3 wakka:5 lulu:6 kimahri:4 rikku:7"
                + $" seymour:8 jecht:{0x20EE} braska:{0x20FA}"));
            host.UnloadAll();
        }

        [Test]
        public void Api71SetLeaderModelTakesTheStorysPeopleToo()
        {
            Write("walk", "ffxu.log(tostring(ffxu.field.set_leader_model('Jecht')))", Toml("walk", 71));
            var host = Load();
            Assert.That(LastLine(_services, "walk"), Is.EqualTo("true"));
            Assert.That(WalkModel.Visual("c001", true, false, false), Is.EqualTo("n238"));
            host.UnloadAll();
        }

        /// <summary>The example of an API version's section in docs/modding.md, as it stands there.</summary>
        private static string DocsExample(int api)
        {
            string docs = null;
            for (var up = new DirectoryInfo(UnityEngine.Application.dataPath); up != null && docs == null; up = up.Parent)
                if (File.Exists(Path.Combine(up.FullName, "docs", "modding.md"))) docs = Path.Combine(up.FullName, "docs", "modding.md");
            Assert.That(docs, Is.Not.Null, "docs/modding.md above the project");
            string text = File.ReadAllText(docs).Replace("\r\n", "\n");
            int from = text.IndexOf($"\n## API version {api}\n", System.StringComparison.Ordinal);
            Assert.That(from, Is.GreaterThan(0));
            from = text.IndexOf("```lua\n", from, System.StringComparison.Ordinal) + 7;
            return text.Substring(from, text.IndexOf("```", from, System.StringComparison.Ordinal) - from);
        }

        [Test]
        public void Api71TheExampleInTheDocsRuns()
        {
            Write("walk", Walker, Toml("walk", 38));
            Write("example", DocsExample(71), Toml("example", 71));
            var host = Load();
            Assert.That(host.Find("example").Running, Is.True, host.Find("example").Error);
            host.BoundKey("example", "jecht");
            Assert.That((Leader(), LastLine(_services, "example")), Is.EqualTo(("jecht/ over yuna/wedding", "Jecht instead of yuna")));
            host.BoundKey("example", "jecht");
            Assert.That((Leader(), LastLine(_services, "example")), Is.EqualTo(("yuna/wedding over yuna/wedding", "back to yuna")));
            host.UnloadAll();
        }

        /// <summary>The bundled Walking model mod under an override: its line says who has the leader, its row still works, and
        /// nothing of it is in the log.</summary>
        [Test]
        public void Api71TheBundledWalkingModelModWaitsUnderAnOverride()
        {
            string bundled = Path.Combine(UnityEngine.Application.streamingAssetsPath, "mods");
            Write("mp", "ffxu.on('update', function() if WANT ~= nil then ffxu.field.override_leader_model(WANT or nil) WANT = nil end end)", Toml("mp", 71));
            var host = new ModHost(_services, _state, id => id == "walk-model" || id == "mp", () => 0);
            host.LoadAll(_dir, bundled);
            var walk = host.Find("walk-model");
            Assert.That(walk.Running, Is.True, walk.Error);
            Assert.That(host.SetModSettingValue("walk-model", "walker", "yuna-wedding"), Is.True);
            void Want(string value)
            {
                host.Find("mp").Script.DoString("WANT = " + value);
                host.Fire(ModEvent.Update);
                host.PollLeader();
            }
            string Line() => walk.Actions.Single().Label;
            int said = _services.Logs("walk-model").Count;

            Want("'rikku'");
            Assert.That(Leader(), Is.EqualTo("rikku/ over yuna/wedding"));
            Assert.That(Line(), Is.EqualTo("Walking as: Yuna: wedding dress (Mod mp chooses for now)"));
            WalkModel.Report("c001", "c007", WalkModel.StatusShown);
            host.PollLeader();
            Assert.That(Leader(), Is.EqualTo("rikku/ over yuna/wedding"), "it does not take the leader back");
            Assert.That(host.SetModSettingValue("walk-model", "walker", "auron"), Is.True);
            Assert.That(Leader(), Is.EqualTo("rikku/ over auron/"));
            Assert.That(Line(), Is.EqualTo("Walking as: Auron (Mod mp chooses for now)"));

            Want("false");
            Assert.That(Leader(), Is.EqualTo("auron/ over auron/"));
            Assert.That(Line(), Is.EqualTo("Walking as: Auron"));
            Assert.That(_services.Logs("walk-model").Count, Is.EqualTo(said), "nothing went wrong in its eyes");
            host.UnloadAll();
        }
    }
}
