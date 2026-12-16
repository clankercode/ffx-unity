// FFXU (lane B483, walk-model-mod): mod API 38 tests — ffxu.field (leader_model / set_leader_model / members): the
// choice reaches WalkModel, refusals keep the last one, a stopped mod's choice goes with it; leader_changed fires only
// on a change; none of it for a mod at API 37 or lower.
using FFXU.Modding;
using FFXU.Runtime;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        [TearDown]
        public void ResetWalkModel() => WalkModel.ResetForTest();

        [Test]
        public void Api38AModAtApi37SeesNoFieldTableNorLeaderEvent()
        {
            Write("old37", @"
                local ok = pcall(function() ffxu.on('leader_changed', function() end) end)
                ffxu.log(tostring(ffxu.field) .. ' ' .. tostring(ok))
            ", Toml("old37", 37));
            Write("new38", @"
                local ro = pcall(function() ffxu.field.leader_model = 1 end)
                ffxu.log(string.format('%s %s %s %s', type(ffxu.field.leader_model), type(ffxu.field.set_leader_model),
                    type(ffxu.field.members), tostring(ro)))
            ", Toml("new38", 38));

            var host = Load();
            Assert.That(host.Find("old37").Running, Is.True, host.Find("old37").Error);
            Assert.That(host.Find("new38").Running, Is.True, host.Find("new38").Error);
            Assert.That(LastLine(_services, "old37"), Is.EqualTo("nil false"), "API 37 has neither the table nor the event");
            Assert.That(LastLine(_services, "new38"), Is.EqualTo("function function function false"), "API 38's table is read-only");
            host.UnloadAll();
        }

        [Test]
        public void Api38SetLeaderModelChoosesAMemberAndRefusesUnknownOnes()
        {
            Write("walk", @"
                local a = ffxu.field.set_leader_model('Yuna', 'wedding')
                local m = ffxu.field.leader_model()
                local same = m == ffxu.field.leader_model()
                local b, why = ffxu.field.set_leader_model('seymour')
                local c, why2 = ffxu.field.set_leader_model('auron', 'wedding')
                local m2 = ffxu.field.leader_model()
                ffxu.log(string.format('%s %s %s %s %s | %s %s | %s %s | %s %s', tostring(a), m.id, m.outfit, m.status,
                    tostring(same), tostring(b), tostring(why ~= nil and why:find('seymour') ~= nil),
                    tostring(c), tostring(why2 ~= nil and why2:find('auron') ~= nil), m2.id, m2.outfit))
            ", Toml("walk", 38));

            var host = Load();
            Assert.That(host.Find("walk").Running, Is.True, host.Find("walk").Error);
            Assert.That(LastLine(_services, "walk"), Is.EqualTo("true yuna wedding off true | false true | false true | yuna wedding"),
                "a choice reaches the leader; unknown members and outfits are refused with the reason and keep the choice");
            Assert.That(WalkModel.ChosenMember, Is.EqualTo("yuna"));
            Assert.That(WalkModel.Owner, Is.EqualTo("walk"));
            host.UnloadAll();
            Assert.That(WalkModel.Chosen, Is.False, "the story's leader comes back when the mod that chose stops");
        }

        [Test]
        public void Api38ArgumentsOfTheWrongTypeAreErrors()
        {
            Write("bad", "ffxu.field.set_leader_model(3)", Toml("bad", 38));
            var host = Load();
            Assert.That(host.Find("bad").Running, Is.False);
            Assert.That(host.Find("bad").Error, Does.Contain("'id' must be a string"));
            host.UnloadAll();
        }

        [Test]
        public void Api38MembersListsEveryMemberAndTheirOutfits()
        {
            Write("list", @"
                local out = {}
                for _, m in ipairs(ffxu.field.members()) do
                    local o = {}
                    for _, x in ipairs(m.outfits) do o[#o + 1] = x.id .. (x.needs_x2 and '*' or '') end
                    out[#out + 1] = m.id .. '(' .. table.concat(o, ',') .. ')'
                end
                ffxu.log(table.concat(out, ' '))
            ", Toml("list", 38));
            var host = Load();
            Assert.That(host.Find("list").Running, Is.True, host.Find("list").Error);
            Assert.That(LastLine(_services, "list"),
                Is.EqualTo("tidus() yuna(wedding,x2-gunner*) auron() wakka() lulu() kimahri() rikku(x2-thief*)"));
            host.UnloadAll();
        }

        [Test]
        public void Api38LeaderChangedFiresOnlyWhenTheDrawnLeaderChanges()
        {
            Write("ev", @"
                ffxu.on('leader_changed', function(shown, status) ffxu.log('changed ' .. shown .. ' ' .. status) end)
            ", Toml("ev", 38));
            var host = Load();
            Assert.That(host.Find("ev").Running, Is.True, host.Find("ev").Error);
            int before = _services.Logs("ev").Count;
            host.PollLeader();
            Assert.That(_services.Logs("ev").Count, Is.EqualTo(before), "nothing changed: no event");
            WalkModel.Report("c001", "c003", WalkModel.StatusShown);
            host.PollLeader();
            host.PollLeader();
            Assert.That(LastLine(_services, "ev"), Is.EqualTo("changed c003 shown"));
            Assert.That(_services.Logs("ev").Count, Is.EqualTo(before + 1), "one change, one event");
            WalkModel.Report("c001", "c001", WalkModel.StatusStory);
            host.PollLeader();
            Assert.That(LastLine(_services, "ev"), Is.EqualTo("changed c001 story"));
            host.UnloadAll();
        }

        [Test]
        public void Api38TheBundledWalkingModelModChoosesFromItsSettingsRow()
        {
            string bundledRoot = System.IO.Path.Combine(UnityEngine.Application.streamingAssetsPath, "mods");
            if (!System.IO.Directory.Exists(System.IO.Path.Combine(bundledRoot, "walk-model")))
                Assert.Ignore("StreamingAssets/mods/walk-model not present");
            var host = new ModHost(_services, _state, id => id == "walk-model" ? true : (bool?)false, () => 0);
            host.LoadAll(_dir, bundledRoot);
            var mod = host.Find("walk-model");
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(mod.Bundled, Is.True);
            Assert.That(mod.Manifest.Enabled, Is.False, "off by default: the owner turns it on");
            Assert.That(mod.DeclaredSettings.Count, Is.EqualTo(1));
            Assert.That(mod.DeclaredSettings[0].Key, Is.EqualTo("walker"));
            Assert.That(mod.DeclaredSettings[0].Choices, Does.Contain("rikku-x2-thief").And.Contain("story"));
            Assert.That(WalkModel.ChosenMember, Is.EqualTo("yuna"), "the row's default applies on load");
            Assert.That(WalkModel.Owner, Is.EqualTo("walk-model"));
            Assert.That(mod.Actions.Count, Is.EqualTo(1));
            Assert.That(mod.Actions[0].Label, Is.EqualTo("Walking as: Yuna"));

            Assert.That(host.SetModSettingValue("walk-model", "walker", "rikku-x2-thief"), Is.True);
            Assert.That(WalkModel.ChosenMember, Is.EqualTo("rikku"));
            Assert.That(WalkModel.ChosenOutfit, Is.EqualTo("x2-thief"));
            Assert.That(mod.Actions[0].Label, Is.EqualTo("Walking as: Rikku: FFX-2 Thief"));

            WalkModel.Report("c001", "c001", WalkModel.StatusBattle);
            host.PollLeader();
            Assert.That(mod.Actions[0].Label, Does.StartWith("Walking as: Rikku: FFX-2 Thief (battle"), "the line says why");

            Assert.That(host.SetModSettingValue("walk-model", "walker", "story"), Is.True);
            Assert.That(WalkModel.Chosen, Is.False, "Story puts the game's own leader back");
            Assert.That(host.SetModSettingValue("walk-model", "walker", "auron"), Is.True);
            host.SetEnabled("walk-model", false);
            Assert.That(WalkModel.Chosen, Is.False, "turning the mod off puts Tidus back");
            host.UnloadAll();
        }
    }
}
