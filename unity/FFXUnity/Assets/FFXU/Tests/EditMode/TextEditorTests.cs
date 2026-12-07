// FFXU (lane B138, kernel-text-editor): EditMode tests for the Text window's state (documents, lines
// with other languages, drafts, search hits) and the native text editor through ffxu_editor_call (a
// scene line saved into a temporary ffxu-editor beside its original, and reverted) with the game.
#nullable enable
using System;
using System.IO;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.DebugTools;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class TextEditorTests
    {
        private string _dir = "";

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-text-editor-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        private const string DocJson = "{\"id\":\"scene:bsil0000\",\"kind\":\"Scene\",\"label\":\"bsil0000\",\"path\":\"p\",\"language\":\"en\","
            + "\"languages\":[\"en\",\"fr\",\"de\"],\"applies\":\"next time the scene loads\",\"live\":true,\"read_only\":false,\"modified\":true,"
            + "\"lines\":["
            + "{\"key\":\"0\",\"text\":\"{c:01}Wakka{01}Hey!\",\"original\":\"{c:01}Wakka{01}Hey!\",\"modified\":false,\"others\":{\"fr\":\"Salut!\",\"de\":\"Hallo!\"}},"
            + "{\"key\":\"1\",\"text\":\"Edited\",\"original\":\"Before\",\"modified\":true,\"others\":{}},"
            + "{\"key\":\"2\",\"text\":null,\"original\":null,\"fallback\":true},"
            + "{\"key\":\"3\",\"text\":\"{raw:ff}x\",\"original\":\"{raw:ff}x\",\"lossy\":true}]}";

        [Test]
        public void DocumentLinesKeepOtherLanguagesFallbacksAndDrafts()
        {
            var state = new TextEditorState();
            var doc = state.LoadDocumentJson(DocJson);
            Assert.That(doc.Languages, Is.EqualTo(new[] { "en", "fr", "de" }));
            Assert.That(doc.Lines.Count, Is.EqualTo(4));
            Assert.That(doc.Line("0")!.Others["fr"], Is.EqualTo("Salut!"));
            Assert.That(doc.Line("2")!.Text, Is.Null);
            Assert.That(doc.Line("3")!.Lossy, Is.True);
            Assert.That(state.FilterLines().Count, Is.EqualTo(3), "fallback lines aren't listed");

            doc.SetDraft("0", "{c:01}Wakka{01}Hey!");
            Assert.That(doc.IsDirty, Is.False, "the saved text is no edit");
            doc.SetDraft("2", "anything");
            Assert.That(doc.IsDirty, Is.False, "a fallback line can't be edited");
            doc.SetDraft("0", "{c:01}Wakka{01}Yo!");
            doc.RevertLineToOriginal("1");
            Assert.That(doc.Draft.Count, Is.EqualTo(2));
            Assert.That(doc.BuildSaveRequestJson(), Does.Contain("\"key\":\"1\",\"text\":\"Before\""));
            Assert.That(doc.Current(doc.Line("1")!), Is.EqualTo("Before"));
            Assert.That(doc.IsChangedFromOriginal(doc.Line("0")!), Is.True);
        }

        [Test]
        public void LineFilterSearchesEveryShownLanguageAndKeys()
        {
            var state = new TextEditorState();
            state.LoadDocumentJson(DocJson);
            state.LineFilter = "hallo";
            Assert.That(state.FilterLines().ConvertAll(l => l.Key), Is.EqualTo(new[] { "0" }));
            state.LineFilter = "3";
            Assert.That(state.FilterLines().ConvertAll(l => l.Key), Is.EqualTo(new[] { "3" }));
        }

        [Test]
        public void DocumentListFiltersByKindNameAndEdited()
        {
            var state = new TextEditorState();
            state.LoadDocumentsJson("{\"mod_id\":\"ffxu-editor\",\"mod_files\":1,\"language\":\"en\",\"languages\":[\"en\",\"jp\"],\"documents\":["
                + "{\"id\":\"scene:bsil0000\",\"kind\":\"Scene\",\"label\":\"bsil0000\",\"lines\":40,\"preview\":\"Wakka\",\"modified\":true},"
                + "{\"id\":\"battle:bika00_10\",\"kind\":\"Battle\",\"label\":\"bika00_10\",\"lines\":3,\"preview\":\"Sahagin\"},"
                + "{\"id\":\"kernel:btl_txt\",\"kind\":\"Kernel text\",\"label\":\"btl_txt\",\"lines\":90,\"preview\":\"Attack\"}]}");
            Assert.That(state.Languages, Is.EqualTo(new[] { "en", "jp" }));
            state.KindFilter = "Battle";
            Assert.That(state.FilterDocuments().ConvertAll(d => d.Id), Is.EqualTo(new[] { "battle:bika00_10" }));
            state.KindFilter = "All";
            state.DocFilter = "attack";
            Assert.That(state.FilterDocuments().ConvertAll(d => d.Id), Is.EqualTo(new[] { "kernel:btl_txt" }));
            state.DocFilter = "";
            state.OnlyModified = true;
            Assert.That(state.FilterDocuments().ConvertAll(d => d.Id), Is.EqualTo(new[] { "scene:bsil0000" }));
            state.LoadSearchJson("{\"query\":\"wak\",\"more\":true,\"hits\":[{\"document\":\"scene:bsil0000\",\"key\":\"0\",\"text\":\"Wakka Hey!\"}]}");
            Assert.That(state.Hits.Count, Is.EqualTo(1));
            Assert.That(state.HitsMore, Is.True);
        }

        /// <summary>Through the C ABI on the real archive: a Besaid beach line saves into a temporary ffxu-editor, the
        /// other languages stay beside it, search finds the edit, the Lua read sees it, and Revert removes the file.</summary>
        [Test]
        public void NativeSceneLineSavesSearchesAndRevertsWhenTheGameIsPresent()
        {
            string? gameDir = Paths.Game;
            if (string.IsNullOrEmpty(gameDir) || !File.Exists(Path.Combine(gameDir, "data", "FFX_Data.vbf")))
                Assert.Ignore("the game is not available in this test environment");
            string mods = Path.Combine(_dir, "mods");
            string Call(string req) => FfxGame.EditorCallJson(gameDir!, mods, "en", req);
            string Doc() => Call(TextEditorState.Request("text.document", ("id", "scene:bsil0000")));

            var state = new TextEditorState();
            state.LoadDocumentsJson(Call(TextEditorState.Request("text.documents")));
            Assert.That(state.Documents.Count, Is.GreaterThan(400));
            Assert.That(state.Documents.Exists(d => d.Id == "kernel:btl_txt"), Is.True);

            var doc = state.LoadDocumentJson(Doc());
            var line = doc.Lines.Find(l => !l.Fallback && !string.IsNullOrEmpty(l.Text) && l.Others.Count > 0);
            Assert.That(line, Is.Not.Null, "a line with other languages beside it");
            string marker = "FFXU-TEST-" + Guid.NewGuid().ToString("N").Substring(0, 6);
            doc.SetDraft(line!.Key, line.Text + marker);
            Call(doc.BuildSaveRequestJson());

            var saved = state.LoadDocumentJson(Doc());
            var after = saved.Line(line.Key)!;
            Assert.That(after.Text, Is.EqualTo(line.Text + marker));
            Assert.That(after.Original, Is.EqualTo(line.Text));
            Assert.That(after.Modified, Is.True);
            Assert.That(after.Others, Is.EqualTo(line.Others), "the other languages stay as they were");
            state.LoadSearchJson(Call(TextEditorState.SearchRequest(marker.ToLowerInvariant(), 10)));
            Assert.That(state.Hits.Count, Is.EqualTo(1));
            Assert.That(state.Hits[0].Document, Is.EqualTo("scene:bsil0000"));
            string? lua = TextEditorState.LineText(Call(TextEditorState.Request("text.line", ("id", "scene:bsil0000"), ("key", line.Key))));
            Assert.That(lua, Is.EqualTo(line.Text + marker));

            Call(TextEditorState.Request("text.revert", ("id", "scene:bsil0000"), ("key", line.Key)));
            var reverted = state.LoadDocumentJson(Doc());
            Assert.That(reverted.Line(line.Key)!.Text, Is.EqualTo(line.Text));
            Assert.That(reverted.Modified, Is.False, "a reverted document leaves no file in the mod");
        }
    }
}
