// FFXU (lane B485, jecht-sphere-ten): mod API 42 tests. The list row of ffxu.ui.settings (its rows, summary and empty
// line; a bad answer stops the mod as its other handlers' do; asked again only after the mod's own code ran, review
// B485; none of it below API 42), ffxu.jecht_spheres.progress's fourth answer with what a mod of API 37 still gets, the
// settings file keeping only what the player set, and the Settings › Mods card drawing a list row.
using System;
using System.IO;
using FFXU.Modding;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        [Test]
        public void Api42AListRowGivesItsRowsItsSummaryAndItsEmptyLine()
        {
            Write("m42", @"
                local left = 2
                ffxu.ui.settings({
                    { key = 'things', label = 'Things', kind = 'list', empty = 'no game',
                      summary = function() return left .. ' / 3' end,
                      rows = function()
                        if left < 0 then return nil end
                        return { { text = 'One', found = true }, { text = 'Two' }, { text = 'Three', found = false } }
                      end },
                    { key = 'pick', label = 'Pick', kind = 'bool', default = false },
                })
                ffxu.on('update', function() left = left - 3 end)
            ", Toml("m42", 42));
            var host = Load();
            var mod = host.Find("m42");
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(mod.DeclaredSettings.Count, Is.EqualTo(2));
            Assert.That(mod.DeclaredSettings[0].Kind, Is.EqualTo(ModSettingKind.List));
            Assert.That(mod.DeclaredSettings[0].EmptyText, Is.EqualTo("no game"));
            Assert.That(host.FormatModSetting("m42", "things"), Is.EqualTo(""), "a list holds no value to format");
            Assert.That(host.GetModSettingIndex("m42", "things"), Is.EqualTo(0));

            var list = host.ReadModSettingList("m42", "things");
            Assert.That(Texts(list), Is.EqualTo(new[] { "One", "Two", "Three" }));
            Assert.That(Found(list), Is.EqualTo(new[] { true, false, false }), "a row without found is not found");
            Assert.That(list.Summary, Is.EqualTo("2 / 3"));
            Assert.That(list.Note, Is.EqualTo(""));
            Assert.That(host.SetModSettingValue("m42", "things", true), Is.False, "nothing to set on a list");
            Assert.That(host.StepModSetting("m42", "things", 1), Is.False);
            Assert.That(host.SetModSettingIndex("m42", "things", 1), Is.False);

            // the mod gives none: the row's own line, not an empty list
            host.Fire(ModEvent.Update);
            list = host.ReadModSettingList("m42", "things");
            Assert.That(list.Rows, Is.Empty);
            Assert.That(list.Note, Is.EqualTo("no game"));
            Assert.That(host.ReadModSettingList("m42", "pick").Note, Is.EqualTo("no such list"), "only a list row has rows");
            host.UnloadAll();
            Assert.That(host.ReadModSettingList("m42", "things").Rows, Is.Empty, "a stopped mod gives none");

            // an answer that is not a list stops the mod, as its other handlers' wrong answers do; the card gets the reason
            Write("m42", "ffxu.ui.settings({ { key = 'things', label = 'Things', kind = 'list', rows = function() return 'nope' end } })",
                Toml("m42", 42));
            host = Load();
            var bad = host.ReadModSettingList("m42", "things");
            Assert.That(host.Find("m42").Running, Is.False);
            Assert.That(bad.Note, Does.Contain("settings list 'things': rows must be a table"));

            // a row that is not { text, found }
            Write("m42", "ffxu.ui.settings({ { key = 'things', label = 'Things', kind = 'list', rows = function() return { { text = 'One', found = 1 } } end } })",
                Toml("m42", 42));
            host = Load();
            Assert.That(host.ReadModSettingList("m42", "things").Rows, Is.Empty);
            Assert.That(host.Find("m42").Running, Is.False, "found must be true or false");
            host.UnloadAll();

            // below API 42 there is no list row
            Write("m41", "ffxu.ui.settings({ { key = 'things', label = 'Things', kind = 'list', rows = function() end } })", Toml("m41", 41));
            host = Load();
            Assert.That(host.Find("m41").Running, Is.False, "kind 'list' is mod API 42");
            Assert.That(host.Find("m41").Error, Does.Contain("mod API 42"));
            host.UnloadAll();
        }

        [Test]
        public void Api42AListRowIsAskedAgainOnlyAfterTheModRan()
        {
            // Review B485: Settings › Mods reads a card's list row again each time it syncs the card (the page opened,
            // a mod's state changed on it). A mod at rest is not asked again for it: the host gives what it last gave,
            // the same rows (so the card builds nothing: ModsPageUiTests). It is asked once the mod's own code ran
            // since: a handler, a task's slice, another mod's eval of its condition.
            Write("lister", @"
                local n, asks = 0, 0
                local AREAS = { 'Besaid', 'S.S. Liki', 'Luca' }
                ffxu.ui.settings({
                    { key = 'things', label = 'Things', kind = 'list', empty = 'none',
                      summary = function() return n .. ' / 3' end,
                      rows = function()
                        asks = asks + 1
                        local rows = {}
                        for i = 1, 3 do rows[i] = { text = AREAS[i], found = i <= n } end
                        return rows
                      end },
                })
                ffxu.on('battle_start', function() n = math.min(n + 1, 3) end)
                ffxu.on('map_loaded', function() ffxu.log('asked ' .. asks) end)
                ffxu.task(function() n = 3 end)
                ffxu.autobattle.register_condition('forget', function(ctx) n = 0 return true end)
            ", Toml("lister", 42));
            Write("asker", "ffxu.on('update', function() ffxu.log('cond '\n"
                + ".. tostring(ffxu.autobattle.eval_condition('forget', {}))) end)", Toml("asker", 42));
            var host = Load();
            Assert.That(host.Find("lister").Running, Is.True, host.Find("lister").Error);
            Assert.That(host.Find("asker").Running, Is.True, host.Find("asker").Error);
            // the mod says itself how often its rows() ran (a map_loaded handler runs Lua, so it counts as the mod
            // running)
            void Asked(int times)
            {
                host.Fire(ModEvent.MapLoaded);
                Assert.That(_services.Logs("lister"), Does.Contain("asked " + times), "how often rows() ran");
            }

            var first = host.ReadModSettingList("lister", "things");
            Assert.That(Texts(first), Is.EqualTo(new[] { "Besaid", "S.S. Liki", "Luca" }));
            Assert.That(Found(first), Is.EqualTo(new[] { false, false, false }));
            Assert.That(first.Summary, Is.EqualTo("0 / 3"));

            // at rest: read after read gives what the first read gave, and Lua is not asked again
            for (int i = 0; i < 5; i++)
            {
                var again = host.ReadModSettingList("lister", "things");
                Assert.That(again.Rows, Is.SameAs(first.Rows), "the same rows: a card showing them builds nothing");
                Assert.That(again.Summary, Is.SameAs(first.Summary));
            }
            Allocations.None("a list row read again while its mod is at rest",
                () => host.ReadModSettingList("lister", "things"));
            Asked(1);

            // the mod ran and its list is the same: asked once more, and the card still gets the rows it has
            var same = host.ReadModSettingList("lister", "things");
            Assert.That(same.Rows, Is.SameAs(first.Rows), "the same lines are the same rows");
            Asked(2);

            // a handler found one: asked, and the rows are new ones
            host.Fire(ModEvent.BattleStart);
            var second = host.ReadModSettingList("lister", "things");
            Assert.That(Found(second), Is.EqualTo(new[] { true, false, false }));
            Assert.That(second.Summary, Is.EqualTo("1 / 3"));
            Assert.That(second.Rows, Is.Not.SameAs(first.Rows));
            Assert.That(host.ReadModSettingList("lister", "things").Rows, Is.SameAs(second.Rows), "at rest again");
            Asked(3);

            // a task's slice ran
            host.ResumeTasks();
            var third = host.ReadModSettingList("lister", "things");
            Assert.That(Found(third), Is.EqualTo(new[] { true, true, true }));
            Assert.That(third.Summary, Is.EqualTo("3 / 3"));

            // another mod evaluated this mod's condition: its function ran too
            host.Fire(ModEvent.Update);
            Assert.That(_services.Logs("asker"), Does.Contain("cond true"));
            var fourth = host.ReadModSettingList("lister", "things");
            Assert.That(Found(fourth), Is.EqualTo(new[] { false, false, false }), "the condition forgot them all");
            Assert.That(fourth.Summary, Is.EqualTo("0 / 3"));
            Asked(5);
            host.UnloadAll();
        }

        [Test]
        public void Api42ProgressCountsTenAndKeepsWhatApi37Promised()
        {
            const string lua = @"
                local taken, total, mask, tenth = ffxu.jecht_spheres.progress()
                ffxu.log(string.format('%d %d %d %s %d', taken, total, mask, tostring(tenth), select('#', ffxu.jecht_spheres.progress())))
            ";
            Write("m42", lua, Toml("m42", 42));
            Write("m37", lua, Toml("m37", 37));
            var services = new Api37Services { TakenCount = 2, TotalCount = 10, Mask = 0x105 };
            _services = services;
            var host = Load();
            Assert.That(host.Find("m42").Running, Is.True, host.Find("m42").Error);
            Assert.That(LastLine(services, "m42"), Is.EqualTo("2 10 261 false 4"), "of ten; the fourth answer says whether the story's sphere is held");
            Assert.That(LastLine(services, "m37"), Is.EqualTo("2 9 261 nil 3"), "a mod of API 37 keeps its three answers");
            host.UnloadAll();

            // the story's sphere is held: the ten count it, the nine do not
            services.Tenth = 1;
            services.TakenCount = 3;
            host = Load();
            Assert.That(LastLine(services, "m42"), Is.EqualTo("3 10 261 true 4"));
            Assert.That(LastLine(services, "m37"), Is.EqualTo("2 9 261 nil 3"));
            host.UnloadAll();
        }

        [Test]
        public void Api42TheSettingsFileKeepsOnlyWhatThePlayerSet()
        {
            Write("m42", "ffxu.ui.settings({ { key = 'a', label = 'A', kind = 'bool', default = false }, " +
                "{ key = 'b', label = 'B', kind = 'choice', choices = { 'x', 'y' }, default = 'x' } })", Toml("m42", 42));
            string settings = Path.Combine(Path.GetTempPath(), "ffxu-b485-" + Guid.NewGuid().ToString("N"));
            try
            {
                var host = new ModHost(_services, _state) { SettingsFolder = settings };
                host.LoadAll(_dir, null);
                Assert.That(host.SetModSettingValue("m42", "b", "y"), Is.True);
                string saved = File.ReadAllText(Path.Combine(settings, "m42.toml"));
                Assert.That(saved, Does.Contain("b = \"y\""));
                Assert.That(saved, Does.Not.Contain("a ="), "a row the player left alone is not written: it keeps the mod's default");
                host.UnloadAll();

                // a file from before this held every row: what it says is read as the player's choice, as it always was
                File.WriteAllText(Path.Combine(settings, "m42.toml"), "a = true\nb = \"x\"\n");
                host = new ModHost(_services, _state) { SettingsFolder = settings };
                host.LoadAll(_dir, null);
                Assert.That(host.GetModSettingIndex("m42", "a"), Is.EqualTo(1));
                Assert.That(host.GetModSettingIndex("m42", "b"), Is.EqualTo(0), "x");
                host.UnloadAll();
            }
            finally
            {
                if (Directory.Exists(settings)) Directory.Delete(settings, true);
            }
        }

        [Test]
        public void Api42TheCardDrawsAListRowAndReadsItAgain()
        {
            int reads = 0;
            bool second = false, none = false;
            var setting = new ModsPage.ModSetting
            {
                Key = "things",
                Label = "Things",
                Kind = ModsPage.SettingKind.List,
                ReadList = () =>
                {
                    reads++;
                    if (none) return new ModsPage.ModSettingList { Note = "no game", Summary = "" };
                    var rows = new ModsPage.ModSettingRow[2];
                    rows[0] = new ModsPage.ModSettingRow { Text = "One", Found = true };
                    rows[1] = new ModsPage.ModSettingRow { Text = second ? "Two" : "Two, later", Found = second };
                    return new ModsPage.ModSettingList { Rows = rows, Note = "", Summary = second ? "2 / 2" : "1 / 2" };
                },
            };
            var card = new ModsPage.ModCard
            {
                Id = "m42",
                Name = "List mod",
                Settings = new[] { setting, new ModsPage.ModSetting { Key = "on", Label = "On", Kind = ModsPage.SettingKind.Bool } },
                SettingsRevision = 1,
            };
            var ui = new PcMenuModCard(card, _ => { }, _ => { }, (c, e, d) => { }, (c, e, i) => { },
                startExpanded: true, animateAppear: false, now: 0);
            int made = reads;
            Assert.That(made, Is.GreaterThanOrEqualTo(1), "read when the row was made");
            var entry = ui.ActiveSettings[0];
            Assert.That(entry.List, Is.Not.Null);
            Assert.That(entry.List!.childCount, Is.EqualTo(2), "a line a row");
            Assert.That(entry.ListSummary!.text, Is.EqualTo("1 / 2"), "the summary at the right of the label");
            Assert.That(entry.ListTexts[0].text, Is.EqualTo("One"));
            Assert.That(entry.ListBoxes[0].ClassListContains("pc-mod-list-box-on"), Is.True, "found: the box is filled");
            Assert.That(entry.ListBoxes[1].ClassListContains("pc-mod-list-box-on"), Is.False);
            Assert.That(entry.ListTexts[1].text, Is.EqualTo("Two, later"));
            Assert.That(entry.ListTexts[1].style.opacity.value, Is.EqualTo(0.55f).Within(0.001f), "not found: dimmed");
            Assert.That(entry.FocusElement.focusable, Is.False, "nothing on a list row takes the focus");

            // Review B485: every sync reads the rows again, however soon after the last one. The times are seconds, as
            // the page's are (Time.realtimeSinceStartup): the lane's card held reads back for "500 ms" counted against
            // them, so for 500 s after the first read a list row was never read again. Its test passed 400, 600 and
            // 1200 here, and could not see it.
            ui.SyncFromModel(card, 0.4, false);
            Assert.That(reads, Is.EqualTo(made + 1), "read again at the next sync, soon after the first");
            second = true;
            ui.SyncFromModel(card, 0.6, false);
            Assert.That(reads, Is.EqualTo(made + 2));
            Assert.That(entry.ListTexts[1].text, Is.EqualTo("Two"));
            Assert.That(entry.ListBoxes[1].ClassListContains("pc-mod-list-box-on"), Is.True);
            Assert.That(entry.ListSummary!.text, Is.EqualTo("2 / 2"));
            Assert.That(entry.List!.childCount, Is.EqualTo(2), "the same lines");

            // no rows: the note is the first line, the others are hidden
            none = true;
            ui.SyncFromModel(card, 0.7, false);
            Assert.That(reads, Is.EqualTo(made + 3));
            Assert.That(entry.ListTexts[0].text, Is.EqualTo("no game"));
            Assert.That(entry.ListTexts[0].style.opacity.value, Is.EqualTo(0.55f).Within(0.001f));
            Assert.That(entry.ListBoxes[1].parent!.style.display.value, Is.EqualTo(DisplayStyle.None), "no line for a row that is not there");
            Assert.That(entry.ListBoxes[0].ClassListContains("pc-mod-list-box-on"), Is.False, "no row, nothing found");
        }
    }
}
