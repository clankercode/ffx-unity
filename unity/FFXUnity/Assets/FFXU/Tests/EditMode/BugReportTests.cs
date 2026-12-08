// FFXU (lane B144, text-wrap): EditMode tests for multiline text field word wrapping, vertical scrolling,
// shared USS rules, BugReports / EditorUi wiring, and a census guard so no new runtime multiline TextField
// forgets to wrap.
#nullable enable
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using FFXU.Runtime;
using FFXU.Runtime.DebugTools;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class BugReportTests
    {
        private static void AssertMultilineWrapped(TextField tf, string context, bool expectZeroFieldMinWidth = true)
        {
            Assert.That(tf.multiline, Is.True, context + ": multiline");
            Assert.That(tf.verticalScrollerVisibility, Is.EqualTo(ScrollerVisibility.Auto), context + ": verticalScrollerVisibility");
            Assert.That(tf.style.whiteSpace.value, Is.EqualTo(WhiteSpace.Normal), context + ": field whiteSpace");
            if (expectZeroFieldMinWidth)
                Assert.That(tf.style.minWidth.value.value, Is.EqualTo(0f), context + ": field minWidth");

            var input = tf.Q(className: TextField.inputUssClassName);
            Assert.That(input, Is.Not.Null, context + ": inner input element");
            Assert.That(input!.style.whiteSpace.value, Is.EqualTo(WhiteSpace.Normal), context + ": input whiteSpace");
            Assert.That(input.style.minWidth.value.value, Is.EqualTo(0f), context + ": input minWidth");

            var scroll = tf.Q<ScrollView>();
            Assert.That(scroll, Is.Not.Null, context + ": internal ScrollView created for vertical scrollbar");
            Assert.That(scroll!.mode, Is.EqualTo(ScrollViewMode.Vertical), context + ": ScrollView vertical-only mode");
            Assert.That(scroll.horizontalScrollerVisibility, Is.EqualTo(ScrollerVisibility.Hidden), context + ": no horizontal scrollbar");
            Assert.That(scroll.verticalScrollerVisibility, Is.EqualTo(ScrollerVisibility.Auto), context + ": auto vertical scrollbar");

            var te = input.Q<TextElement>();
            Assert.That(te, Is.Not.Null, context + ": inner TextElement");
            Assert.That(te!.style.whiteSpace.value, Is.EqualTo(WhiteSpace.Normal), context + ": TextElement whiteSpace");
            Assert.That(te.style.minWidth.value.value, Is.EqualTo(0f), context + ": TextElement minWidth");
        }

        [Test]
        public void ConfigureMultilineEnablesWordWrapVerticalScrollAndPreservesTextFocus()
        {
            var tf = UiTextFields.ConfigureMultiline(new TextField { name = "pc-report-input", isDelayed = false });
            AssertMultilineWrapped(tf, "ConfigureMultiline");

            string sample = "Line one with several words.\n"
                + "0123456789abcdefghij0123456789abcdefghij0123456789abcdefghij0123456789abcdefghij\n"
                + "Line three after an 80-char word.";
            tf.value = sample;
            Assert.That(tf.value, Is.EqualTo(sample), "newlines and 80-char token round-trip untouched");

            Assert.That(FfxuKeys.IsTextInput(tf), Is.True, "TextField recognized as text input");
            Assert.That(FfxuKeys.IsTextInput(tf.Q(className: TextField.inputUssClassName)), Is.True, "inner input recognized");
            Assert.That(FfxuKeys.IsTextInput(tf.Q<ScrollView>()), Is.True, "internal ScrollView recognized");
            Assert.That(FfxuKeys.IsTextInput(tf.Q<TextElement>()), Is.True, "inner TextElement recognized");
        }

        [Test]
        public void ConfigureMultilineWrapsTheInputTextNotTheLabel()
        {
            var tf = UiTextFields.ConfigureMultiline(new TextField("Notes"));
            AssertMultilineWrapped(tf, "labelled field");
            Assert.That(tf.labelElement.style.whiteSpace.keyword, Is.EqualTo(StyleKeyword.Null), "label left alone");
            Assert.That(tf.labelElement.style.minWidth.keyword, Is.EqualTo(StyleKeyword.Null), "label min-width left alone");
        }

        [Test]
        public void SharedAndBugReportStyleSheetsWrapMultilineInputs()
        {
            Assert.That(Resources.Load<StyleSheet>("ffxu"), Is.Not.Null);
            Assert.That(Resources.Load<StyleSheet>("pc-menu"), Is.Not.Null);

            string ffxu = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime/UI/Resources/ffxu.uss"));
            Assert.That(ffxu, Does.Contain(".unity-base-text-field__input--multiline"));
            Assert.That(ffxu, Does.Contain(".unity-base-text-field__input--multiline--scroll-view"));
            Assert.That(ffxu, Does.Contain(".unity-text-element--inner-input-field-component--scroll-view"));
            Assert.That(ffxu, Does.Contain(".unity-base-text-field__input--multiline--scroll-view .unity-scroller--vertical"));

            string pcMenu = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime/UI/Resources/pc-menu.uss"));
            var reportInput = Regex.Match(pcMenu, @"\.pc-report-input \.unity-base-text-field__input \{([^}]*)\}");
            Assert.That(reportInput.Success, Is.True, ".pc-report-input input rule present");
            Assert.That(reportInput.Groups[1].Value, Does.Contain("white-space: normal;"), "bug report input wraps");
        }

        [Test]
        public void EditorUiConfiguresMultilineFieldsAndKeepsSingleLineFieldsUntouched()
        {
            var single = EditorUi.MakeTextField("search...", _ => { });
            Assert.That(single.multiline, Is.False);
            Assert.That(single.verticalScrollerVisibility, Is.EqualTo(ScrollerVisibility.Hidden));

            var multi = new TextField { multiline = true, name = "l-text" };
            EditorUi.StyleTextField(multi);
            AssertMultilineWrapped(multi, "EditorUi.StyleTextField(multiline)");

            const string json = "{\"id\":0,\"table\":\"item\",\"label\":\"Potion\",\"path\":\"p/item.bin\",\"requires_restart\":true,"
                + "\"modified\":false,\"values\":{\"name\":\"Potion\",\"desc\":\"Restores a small amount of HP.\"},"
                + "\"originals\":{\"name\":\"Potion\",\"desc\":\"Restores a small amount of HP.\"},"
                + "\"fields\":["
                + "{\"key\":\"name\",\"label\":\"Name\",\"group\":\"Text\",\"kind\":\"text\"},"
                + "{\"key\":\"desc\",\"label\":\"Description\",\"group\":\"Text\",\"kind\":\"textarea\"}]}";
            var rec = new KernelEditorState().LoadRecordJson(json);
            var host = new VisualElement();
            EditorUi.AddFields(host, rec, "All", false, () => { }, () => { });
            var fields = host.Query<TextField>().ToList();
            Assert.That(fields.Count, Is.EqualTo(2));
            Assert.That(fields[0].multiline, Is.False, "text field stays single-line");
            AssertMultilineWrapped(fields[1], "textarea field row", expectZeroFieldMinWidth: false);
            Assert.That(fields[1].style.maxHeight.value.value, Is.GreaterThan(0f), "textarea field row caps height for scrolling");
        }

        [Test]
        public void EveryRuntimeMultilineTextFieldUsesSharedHelper()
        {
            string runtimeDir = Path.Combine(Application.dataPath, "FFXU/Runtime");
            var missing = new List<string>();
            int checkedFiles = 0;
            foreach (string file in Directory.GetFiles(runtimeDir, "*.cs", SearchOption.AllDirectories))
            {
                if (Path.GetFileName(file) == "UiTextFields.cs") continue;
                string src = File.ReadAllText(file);
                if (!Regex.IsMatch(src, @"\bmultiline\s*[=:]")) continue;
                checkedFiles++;
                bool usesHelper = src.Contains("ConfigureMultiline(") || src.Contains("StyleTextField(");
                if (!usesHelper) missing.Add(Path.GetRelativePath(runtimeDir, file));
            }
            Assert.That(checkedFiles, Is.GreaterThanOrEqualTo(3), "expected BugReports, TextEditorView, and EditorUi");
            Assert.That(missing, Is.Empty, "every runtime file creating a multiline TextField must go through UiTextFields.ConfigureMultiline or EditorUi.StyleTextField");
        }
    }
}
