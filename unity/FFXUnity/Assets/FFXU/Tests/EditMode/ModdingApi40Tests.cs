// FFXU (lane B487, mod-authors): mod API 40 tests: author / authors in mod.toml (both parsers), "by …" on the Mods
// card, and ffxu.authors from Lua.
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
        private static ModManifest Api40Parse(string extra, out string error) =>
            ModManifest.Parse(Toml("a", 40, extra), "a", out error);

        private static ModManifest Api40FileMod(string extra, out string error) =>
            ModManifest.ParseFileMod("name = \"A\"\n" + extra, "a", out error);

        [Test]
        public void Api40AuthorAndAuthorsAreReadByTheLuaParser()
        {
            var m = Api40Parse("author = \"XertroV\"\n", out string error);
            Assert.That(error, Is.Null);
            Assert.That(m.Authors, Is.EqualTo(new[] { "XertroV" }));

            m = Api40Parse("authors = [\"A\", \" B \", \"\", \"  \"]\n", out error);
            Assert.That(error, Is.Null);
            Assert.That(m.Authors, Is.EqualTo(new[] { "A", "B" }), "trimmed, empty names dropped");

            m = Api40Parse("author = \"C\"\nauthors = [\"A\", \"B\"]\n", out error);
            Assert.That(m.Authors, Is.EqualTo(new[] { "A", "B", "C" }), "author is added to authors");
            m = Api40Parse("author = \"A\"\nauthors = [\"A\", \"B\"]\n", out error);
            Assert.That(m.Authors, Is.EqualTo(new[] { "A", "B" }), "not twice");

            Assert.That(Api40Parse("", out error).Authors, Is.Empty);
            Assert.That(ModManifest.ByLine(new[] { "A", "B" }), Is.EqualTo("by A, B"));
            Assert.That(ModManifest.ByLine(Array.Empty<string>()), Is.EqualTo(""));
        }

        [Test]
        public void Api40TheLuaParserRefusesWrongTypesAndAStringForAuthors()
        {
            Assert.That(Api40Parse("author = 5\n", out string error), Is.Null);
            StringAssert.Contains("'author'", error);
            Assert.That(Api40Parse("authors = [1, 2]\n", out error), Is.Null);
            StringAssert.Contains("'authors'", error);
            Assert.That(Api40Parse("authors = \"A, B\"\n", out error), Is.Null);
            StringAssert.Contains("authors = [", error);
            StringAssert.Contains("author = ", error, "names the right forms");
        }

        [Test]
        public void Api40TheFileModParserIsLenient()
        {
            var m = Api40FileMod("author = \"A\"\nauthors = [\"B\"]\n", out string error);
            Assert.That(error, Is.Null);
            Assert.That(m.Authors, Is.EqualTo(new[] { "B", "A" }));
            m = Api40FileMod("author = 5\nauthors = \"A, B\"\n", out error);
            Assert.That(error, Is.Null, "a bad value is ignored");
            Assert.That(m.Authors, Is.Empty);
            m = Api40FileMod("authors = [\"A\", 3, \"B\"]\n", out error);
            Assert.That(m.Authors, Is.EqualTo(new[] { "A", "B" }));
        }

        [Test]
        public void Api40NamesAndTheListAreCapped()
        {
            var m = Api40Parse("author = \"" + new string('x', 200) + "\"\n", out _);
            Assert.That(m.Authors[0].Length, Is.EqualTo(ModManifest.MaxAuthorLength));
            Assert.That(m.Authors[0], Does.EndWith("…"), "a cut name is marked, not silently clipped");
            m = Api40Parse("author = \"" + new string('y', ModManifest.MaxAuthorLength) + "\"\n", out _);
            Assert.That(m.Authors[0], Is.EqualTo(new string('y', ModManifest.MaxAuthorLength)), "exactly the cap is kept whole");
            var many = new System.Text.StringBuilder("authors = [");
            for (int i = 0; i < 30; i++) many.Append(i == 0 ? "" : ", ").Append('"').Append('n').Append(i).Append('"');
            m = Api40Parse(many.Append("]\n").ToString(), out _);
            Assert.That(m.Authors.Length, Is.EqualTo(ModManifest.MaxAuthors));
        }

        [Test]
        public void Api40LuaSeesAuthorsReadOnlyFromApi40Only()
        {
            Write("old39", "ffxu.on('update', function() ffxu.log(tostring(ffxu.authors)) end)",
                Toml("old39", 39, "author = \"A\"\n"));
            Write("new40", @"
                ffxu.on('update', function()
                    local ok = pcall(function() ffxu.authors[1] = 'Z' end)
                    ffxu.log(table.concat(ffxu.authors, '|') .. ' ' .. #ffxu.authors .. ' ' .. tostring(ok))
                end)
            ", Toml("new40", 40, "authors = [\"A\", \"B\"]\nauthor = \"C\"\n"));
            Write("none40", "ffxu.on('update', function() ffxu.log('n=' .. #ffxu.authors) end)", Toml("none40", 40));
            var host = Load();
            Assert.That(host.Find("new40").Running, Is.True, host.Find("new40").Error);
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "old39"), Is.EqualTo("nil"));
            Assert.That(LastLine(_services, "new40"), Is.EqualTo("A|B|C 3 false"));
            Assert.That(LastLine(_services, "none40"), Is.EqualTo("n=0"));
            host.UnloadAll();
        }

        [Test]
        public void Api40TheModsPageCardShowsByOnlyWithAnAuthor()
        {
            var go = new GameObject("authors ui test");
            try
            {
                var ui = go.AddComponent<Ui>();
                var view = new PauseView(new VisualElement(), ui);
                view.OpenForTest();
                view.Options.SuppressSaveForTest = true;
                ModsPage.SetCards(new[]
                {
                    new ModsPage.ModCard { Id = "with", Name = "With", Version = "1.0", By = "by A, B <b>x</b>" },
                    new ModsPage.ModCard { Id = "without", Name = "Without", Version = "1.0" },
                }, Array.Empty<ModsPage.Row>(), "");
                view.Options.Show(null, null);
                view.Options.SetCategory(OptionsPanel.ModsPageIndex);
                view.Options.Tick(true, 1.0);
                var with = view.Options.ModCardsForTest[0].CardBox.Q<Label>(className: "pc-mod-by");
                var without = view.Options.ModCardsForTest[1].CardBox.Q<Label>(className: "pc-mod-by");
                Assert.That(with.text, Is.EqualTo("by A, B <b>x</b>"));
                Assert.That(with.enableRichText, Is.False, "plain text: a name cannot inject tags");
                Assert.That(with.style.display.value, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(without.style.display.value, Is.EqualTo(DisplayStyle.None), "no 'by unknown'");
                Assert.That(without.text, Is.EqualTo(""));
                view.Dispose();
            }
            finally
            {
                ModsPage.SetCards(Array.Empty<ModsPage.ModCard>(), Array.Empty<ModsPage.Row>(), "");
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void Api40TheByLabelEllipsisesAndShrinksSoItNeverPushesTheSwitch()
        {
            string uss = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime/UI/Resources/pc-menu.uss"));
            int at = uss.IndexOf(".pc-mod-by {", StringComparison.Ordinal);
            Assert.That(at, Is.GreaterThan(0));
            string rule = uss.Substring(at, uss.IndexOf('}', at) - at);
            StringAssert.Contains("flex-shrink: 1", rule);
            StringAssert.Contains("min-width: 0", rule);
            StringAssert.Contains("text-overflow: ellipsis", rule);
            StringAssert.Contains("overflow: hidden", rule);
        }
    }
}
