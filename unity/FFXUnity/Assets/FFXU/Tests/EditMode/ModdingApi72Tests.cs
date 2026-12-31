// FFXU (lane mp-full-avatar-roster): mod API 72 tests. Yunalesca, Cid, Maester Kinoc and Botta as members and figures, which a mod
// at API 71 does not see; a settings row of more than 16 choices; the bundled Walking model mod with everybody in its row.
using System.IO;
using System.Linq;
using FFXU.Modding;
using FFXU.Runtime;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        [Test]
        public void Api72MembersAreAllFourteenAndAnOlderModSeesTheOnesOfItsTime()
        {
            const string list = @"
                local out = {}
                for _, m in ipairs(ffxu.field.members()) do out[#out + 1] = m.id .. ':' .. tostring(m.model_id) .. ':' .. m.name end
                ffxu.log(table.concat(out, ' '))";
            Write("old", list, Toml("old", 71));
            Write("new", list, Toml("new", 72));
            var host = Load();
            string old = $"tidus:1:Tidus yuna:2:Yuna auron:3:Auron wakka:5:Wakka lulu:6:Lulu kimahri:4:Kimahri rikku:7:Rikku"
                + $" seymour:8:Seymour jecht:{0x20EE}:Jecht braska:{0x20FA}:Braska";
            Assert.That(LastLine(_services, "old"), Is.EqualTo(old));
            Assert.That(LastLine(_services, "new"), Is.EqualTo(old
                + $" yunalesca:{0x20F8}:Yunalesca cid:{0x2101}:Cid kinoc:{0x211B}:Maester Kinoc botta:{0x20AF}:Botta"));
            host.UnloadAll();
        }

        [TestCase("yunalesca", "n248")]
        [TestCase("cid", "n257")]
        [TestCase("kinoc", "n283")]
        [TestCase("botta", "n175")]
        public void Api72TheFourAreChosenAndWornFromItOn(string id, string model)
        {
            string lua = $@"
                local set, why = ffxu.field.set_leader_model('{id}')
                local worn, why_not = ffxu.field.override_leader_model('{id}')
                ffxu.log(tostring(set) .. ' ' .. tostring(why) .. ' ' .. tostring(worn) .. ' ' .. tostring(why_not))";
            Write("old", lua, Toml("old", 71));
            var host = Load();
            string known = $"no member '{id}' (tidus, yuna, auron, wakka, lulu, kimahri, rikku, seymour, jecht, braska)";
            Assert.That(LastLine(_services, "old"), Is.EqualTo(
                $"false ffxu.field.set_leader_model: {known} false ffxu.field.override_leader_model: {known}"));
            Assert.That(WalkModel.Chosen, Is.False);
            host.UnloadAll();
            Write("old", lua, Toml("old", 72));
            host = Load();
            Assert.That(LastLine(_services, "old"), Is.EqualTo("true nil true nil"));
            foreach (bool detailed in new[] { false, true })
                Assert.That(WalkModel.Visual("c001", detailed, false, false), Is.EqualTo(model), "the game has one model of them");
            host.UnloadAll();
        }

        [Test]
        public void Api72TheExampleInTheDocsRuns()
        {
            Write("example", DocsExample(72), Toml("example", 72));
            var host = Load();
            Assert.That(host.Find("example").Running, Is.True, host.Find("example").Error);
            for (int i = 1; i <= WalkModel.Members.Length; i++)
            {
                host.BoundKey("example", "next");
                var who = WalkModel.Members[i % WalkModel.Members.Length];
                Assert.That((WalkModel.ChosenMember, LastLine(_services, "example")), Is.EqualTo((who.Id, "Walking as " + who.Label)));
            }
            host.UnloadAll();
        }

        [TestCase(71, 16)]
        [TestCase(72, 32)]
        public void Api72ASettingsRowHoldsThirtyTwoChoicesAndSaysWhatItLeftOut(int api, int most)
        {
            Write("row", @"
                local all = {}
                for i = 1, 40 do all[i] = 'c' .. i end
                ffxu.ui.settings({ { key = 'pick', label = 'Pick', kind = 'choice', choices = all, default = 'c17' } })", Toml("row", api));
            var host = Load();
            var row = host.Find("row").DeclaredSettings.Single();
            Assert.That((row.Choices.Count, row.ChoiceLabels.Count, row.Choices.Last()), Is.EqualTo((most, most, "c" + most)));
            var said = _services.Logs("row").Where(l => l.Contains("not shown")).ToList();
            if (api < 72) Assert.That(said, Is.Empty, "as it was");
            else Assert.That(said.Single(), Does.EndWith("ffxu.ui.settings: choice 'pick': 8 more choices are not shown: a row keeps its first 32."));
            host.UnloadAll();
        }

        /// <summary>Everybody there is to walk as is in the Walking model mod's row, with each outfit, and each button does what it says.</summary>
        [Test]
        public void Api72TheWalkingModelModOffersEverybody()
        {
            string bundled = Path.Combine(UnityEngine.Application.streamingAssetsPath, "mods");
            var host = new ModHost(_services, _state, id => id == "walk-model", () => 0);
            host.LoadAll(_dir, bundled);
            var mod = host.Find("walk-model");
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(mod.Manifest.Api, Is.EqualTo(72));
            var row = mod.DeclaredSettings.Single();
            Assert.That(row.ChoiceLabels, Is.EqualTo(SettingsChoiceGroupsTests.WalkingModelLabels), "the layout test's row is this one");
            var seen = new System.Collections.Generic.List<string>();
            for (int i = 0; i < row.Choices.Count; i++)
            {
                Assert.That(host.SetModSettingValue("walk-model", "walker", row.Choices[i]), Is.True, row.Choices[i]);
                Assert.That(mod.Actions.Single().Label, Is.EqualTo("Walking as: " + row.ChoiceLabels[i]));
                if (WalkModel.ChosenOutfit.Length == 0 && WalkModel.Chosen)
                    Assert.That(row.ChoiceLabels[i], Is.EqualTo(WalkModel.Members[WalkModel.MemberIndex(WalkModel.ChosenMember)].Label));
                seen.Add(WalkModel.ChosenMember + ":" + WalkModel.ChosenOutfit);
            }
            Assert.That(seen, Is.EquivalentTo(WalkModel.Members.Select(m => m.Id + ":")
                .Concat(WalkModel.Outfits.Select(o => o.Member + ":" + o.Id))), "each of them once");
            Assert.That(_services.Logs("walk-model").Where(l => !l.Contains("loaded Walking model")), Is.Empty, "nothing of it is refused or left out");
            host.UnloadAll();
        }
    }
}
