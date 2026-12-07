// FFXU (lane B138, kernel-text-editor): EditMode tests for the shared record model (EditorRecord),
// the Kernel tables window's state, and the native kernel editor through ffxu_editor_call (a Potion
// edit saved into a temporary ffxu-editor and reverted) when the game is present.
#nullable enable
using System;
using System.IO;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.DebugTools;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class KernelEditorTests
    {
        private string _dir = "";

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-kernel-editor-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        private const string TablesJson = "{\"mod_id\":\"ffxu-editor\",\"mod_files\":2,\"restart_note\":\"restart\",\"groups\":["
            + "{\"group\":\"Items and abilities\",\"tables\":[{\"table\":\"item\",\"title\":\"Items\",\"about\":\"x\",\"path\":\"p/item.bin\",\"records\":112,\"shared\":false,\"modified\":true}]},"
            + "{\"group\":\"Equipment and treasure\",\"tables\":[{\"table\":\"takara\",\"title\":\"Treasure\",\"records\":400,\"shared\":true}]}]}";

        private const string RecordJson = "{\"id\":0,\"table\":\"item\",\"label\":\"Potion\",\"path\":\"p/item.bin\",\"requires_restart\":true,"
            + "\"modified\":true,\"values\":{\"name\":\"Potion\",\"power\":11,\"item\":8194},\"originals\":{\"name\":\"Potion\",\"power\":4,\"item\":8194},"
            + "\"fields\":["
            + "{\"key\":\"name\",\"label\":\"Name\",\"group\":\"Text\",\"kind\":\"text\",\"requires_restart\":true},"
            + "{\"key\":\"power\",\"label\":\"Power\",\"doc\":\"Potion 4 = 200 HP\",\"group\":\"Fields\",\"kind\":\"int\",\"max\":255,\"requires_restart\":true},"
            + "{\"key\":\"item\",\"label\":\"Item\",\"group\":\"Fields\",\"kind\":\"ref\",\"ref\":\"item\",\"max\":65535},"
            + "{\"key\":\"bytes_30\",\"label\":\"bytes 30\",\"group\":\"Bytes\",\"kind\":\"hex\",\"advanced\":true}],"
            + "\"options\":{\"item\":[{\"value\":0,\"label\":\"(none)\"},{\"value\":8192,\"label\":\"Potion\"},{\"value\":8194,\"label\":\"X-Potion\"}]}}";

        [Test]
        public void TablesKeepTheirGroupsAndRecordsReadTheSharedShape()
        {
            var state = new KernelEditorState();
            state.LoadTablesJson(TablesJson);
            Assert.That(state.Tables.Count, Is.EqualTo(2));
            Assert.That(state.Tables[0].Group, Is.EqualTo("Items and abilities"));
            Assert.That(state.Tables[1].Shared, Is.True);
            Assert.That(state.ModFileCount, Is.EqualTo(2));
            Assert.That(state.Table("takara")!.Records, Is.EqualTo(400));

            var rec = state.LoadRecordJson(RecordJson);
            Assert.That(rec.Label, Is.EqualTo("Potion"));
            Assert.That(rec.RequiresRestart, Is.True);
            Assert.That(rec.GetLong("power"), Is.EqualTo(11));
            Assert.That(rec.GetOriginalLong("power"), Is.EqualTo(4));
            Assert.That(rec.IsChangedFromOriginal("power"), Is.True);
            Assert.That(rec.IsChangedFromOriginal("name"), Is.False);
            Assert.That(state.FieldGroups(), Is.EqualTo(new[] { "All", "Text", "Fields", "Bytes" }));
        }

        [Test]
        public void ReferencesShowByNameAndDraftsSaveOnlyWhatChanged()
        {
            var rec = new KernelEditorState().LoadRecordJson(RecordJson);
            var item = rec.Fields.Find(f => f.Key == "item")!;
            Assert.That(rec.FormatValue(item, rec.GetCurrent("item")), Is.EqualTo("X-Potion"));
            Assert.That(rec.FormatValue(item, 0x3000L), Is.EqualTo("0x3000"), "a value with no name shows as hex");
            Assert.That(rec.OptionsFor(item).Count, Is.EqualTo(3));

            rec.SetDraft("power", 11L);
            Assert.That(rec.IsDirty, Is.False, "the saved value is no edit");
            rec.SetDraft("power", 20L);
            rec.SetDraft("item", 8192L);
            Assert.That(rec.BuildSaveChangesJson(), Is.EqualTo("{\"power\":20,\"item\":8192}"));
            rec.RevertFieldToOriginal("power");
            Assert.That(rec.GetLong("power"), Is.EqualTo(4));
            Assert.That(rec.BuildSaveChangesJson(), Is.EqualTo("{\"power\":4,\"item\":8192}"));
        }

        [Test]
        public void RowSearchMatchesIdLabelAndAnyStringOfTheRecord()
        {
            var state = new KernelEditorState();
            state.LoadRowsJson("{\"table\":\"item\",\"rows\":["
                + "{\"id\":0,\"label\":\"Potion\",\"detail\":\"Restores HP\",\"search\":\"Potion Restores 200 HP\",\"modified\":true},"
                + "{\"id\":1,\"label\":\"Hi-Potion\",\"detail\":\"\",\"search\":\"Hi-Potion\"},"
                + "{\"id\":2,\"label\":\"Ether\",\"detail\":\"\",\"search\":\"Ether Restores MP\"}]}");
            state.Search = "restores";
            Assert.That(state.FilterRows().ConvertAll(r => r.Id), Is.EqualTo(new long[] { 0, 2 }));
            state.Search = "1";
            Assert.That(state.FilterRows().ConvertAll(r => r.Id), Is.EqualTo(new long[] { 1 }));
            state.Search = "";
            state.OnlyModified = true;
            Assert.That(state.FilterRows().ConvertAll(r => r.Id), Is.EqualTo(new long[] { 0 }));
        }

        [Test]
        public void HiddenEditorLayerDisablesFocusOnTextFields()
        {
            var layer = new VisualElement();
            var search = EditorUi.MakeTextField("search", _ => { });
            layer.Add(search);
            var rec = new KernelEditorState().LoadRecordJson(RecordJson);
            EditorUi.AddFields(layer, rec, "All", false, () => { }, () => { });

            GameEditorWindow.SetLayerVisible(layer, false);
            Assert.That(layer.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(search.enabledInHierarchy, Is.False);
            Assert.That(search.canGrabFocus, Is.False);
            foreach (var tf in layer.Query<TextField>().ToList())
            {
                Assert.That(tf.enabledInHierarchy, Is.False);
                Assert.That(tf.canGrabFocus, Is.False);
            }

            GameEditorWindow.SetLayerVisible(layer, true);
            Assert.That(layer.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(search.enabledInHierarchy, Is.True);
        }

        /// <summary>The whole loop through the C ABI on the real archive: a Potion power edit saves into a temporary
        /// ffxu-editor, shows beside its original, the Lua read sees it, and Revert removes the file.</summary>
        [Test]
        public void NativePotionEditSavesShowsAndRevertsWhenTheGameIsPresent()
        {
            string? gameDir = Paths.Game;
            if (string.IsNullOrEmpty(gameDir) || !File.Exists(Path.Combine(gameDir, "data", "FFX_Data.vbf")))
                Assert.Ignore("the game is not available in this test environment");
            string mods = Path.Combine(_dir, "mods");
            string Call(string req) => FfxGame.EditorCallJson(gameDir!, mods, "en", req);
            var state = new KernelEditorState();
            state.LoadTablesJson(Call("{\"op\":\"kernel.tables\"}"));
            Assert.That(state.Table("item"), Is.Not.Null);
            Assert.That(state.Tables.Count, Is.GreaterThanOrEqualTo(26));

            var rec = state.LoadRecordJson(Call(KernelEditorState.Request("kernel.record", "item", 0)));
            Assert.That(rec.Label, Is.EqualTo("Potion"));
            long power = rec.GetLong("power");
            rec.SetDraft("power", power + 7);
            Call(KernelEditorState.Request("kernel.save", "item", 0, rec.BuildSaveChangesJson()));
            var saved = state.LoadRecordJson(Call(KernelEditorState.Request("kernel.record", "item", 0)));
            Assert.That(saved.GetLong("power"), Is.EqualTo(power + 7));
            Assert.That(saved.GetOriginalLong("power"), Is.EqualTo(power));
            Assert.That(saved.Modified, Is.True);
            Assert.That(KernelEditorState.ValueOf(Call(KernelEditorState.Request("kernel.values", "item", 0)), "power"), Is.EqualTo(power + 7),
                "the Lua read sees the editor mod");

            Call(KernelEditorState.Request("kernel.revert", "item", 0));
            var reverted = state.LoadRecordJson(Call(KernelEditorState.Request("kernel.record", "item", 0)));
            Assert.That(reverted.GetLong("power"), Is.EqualTo(power));
            Assert.That(reverted.Modified, Is.False);
            Assert.That(Directory.GetFiles(Path.Combine(mods, "ffxu-editor", "files"), "*", SearchOption.AllDirectories), Is.Empty,
                "a reverted table leaves no file in the mod");
        }
    }
}
