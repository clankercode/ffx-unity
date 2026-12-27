// FFXU (lane B144, text-wrap): EditMode tests for multiline text field word wrapping, vertical scrolling,
// shared USS rules, BugReports / EditorUi wiring, and a census guard so no new runtime multiline TextField
// forgets to wrap.
#nullable enable
using System.Collections.Generic;
using System.IO;
using System.Reflection;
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
        public void TheReportNamesTheUpscalerAndAntiAliasingInUse()
        {
            FFXU.Runtime.Looks.Upscale.UpscalerRuntime.Apply(new() { Kind = FFXU.Runtime.Looks.Upscale.UpscalerKind.Nis });
            FFXU.Runtime.Looks.AntiAliasing.AntiAliasingRuntime.Apply(new() { AntiAliasing = 1 }, null);
            Assert.That(BugReports.DescribePicture(), Is.EqualTo("upscaler NVIDIA NIS, anti-aliasing FXAA"));
            FFXU.Runtime.Looks.LiveLook.ResetForTest(classic: true, pinned: false);
            Assert.That(BugReports.DescribePicture(), Is.EqualTo("upscaler NVIDIA NIS, anti-aliasing Off"), "Classic has none");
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
            Assert.That(ffxu, Does.Contain(".unity-scroller--vertical"));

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

        [Test]
        public void BugReportKeyAllowedWorksOverOverlaysUnlessUnfocusedBindingOrTextFocused()
        {
            Assert.That(FfxuKeys.BugReportKeyAllowed(focused: true, bindingKey: false, textFocused: false), Is.True,
                "Insert works over any overlay (enlarged map, room graph, menus) when focused and not typing or binding");
            Assert.That(FfxuKeys.BugReportKeyAllowed(focused: false, bindingKey: false, textFocused: false), Is.False, "unfocused window");
            Assert.That(FfxuKeys.BugReportKeyAllowed(focused: true, bindingKey: true, textFocused: false), Is.False, "Settings > Controls binding");
            Assert.That(FfxuKeys.BugReportKeyAllowed(focused: true, bindingKey: false, textFocused: true), Is.False, "visible text field focused");
        }

        [Test]
        public void BugReportLayerMovesAboveEveryFrontOverlay()
        {
            var root = new VisualElement();
            var pause = UiOrder.AddFront(root, new VisualElement { name = "pause-layer" });
            var report = UiOrder.AddFront(root, new VisualElement { name = "pc-report-layer" });
            var graph = UiOrder.AddFront(root, new VisualElement { name = "room-graph-layer" });
            var launcher = UiOrder.AddFront(root, new VisualElement { name = "launcher-layer" });
            var ops = UiOrder.AddFront(root, new VisualElement { name = "operations-layer" });

            Assert.That(root.IndexOf(report), Is.LessThan(root.IndexOf(graph)), "pre-built report layer starts behind later overlays");
            Assert.That(UiOrder.Forward(report), Is.True);
            Assert.That(root.IndexOf(report), Is.GreaterThan(root.IndexOf(pause)));
            Assert.That(root.IndexOf(report), Is.GreaterThan(root.IndexOf(graph)));
            Assert.That(root.IndexOf(report), Is.GreaterThan(root.IndexOf(launcher)));
            Assert.That(root.IndexOf(report), Is.GreaterThan(root.IndexOf(ops)));
            Assert.That(UiOrder.Forward(report), Is.False, "second Forward is a zero-cost no-op");
        }

        [Test]
        public void AllCapturingOverlaysYieldInputWhileBugReportsIsActive()
        {
            string runtimeDir = Path.Combine(Application.dataPath, "FFXU/Runtime");
            string[] overlays =
            {
                Path.Combine("Map", "MapView.cs"),
                Path.Combine("UI", "PauseView.cs"),
                Path.Combine("UI", "Ui.cs"),
                Path.Combine("Debug", "RoomGraph", "RoomGraphView.cs"),
                Path.Combine("Debug", "Launcher", "DebugLauncher.cs"),
                Path.Combine("Operations", "OperationsMenu.cs"),
                Path.Combine("Debug", "TestHelper", "TestHelper.cs"),
                Path.Combine("Debug", "AtelView", "AtelView.cs"),
                Path.Combine("Debug", "Editors", "GameEditorWindow.cs"),
                Path.Combine("Debug", "StateOverlay.cs"),
            };
            foreach (string rel in overlays)
            {
                string src = File.ReadAllText(Path.Combine(runtimeDir, rel));
                Assert.That(src, Does.Contain("BugReports.Active"), $"{rel} must yield input while BugReports.Active is true");
            }
        }

        /// <summary>
        /// Review of B183: Insert now opens the bug report over views that capture the input, so every runtime view that
        /// captures it and reads the keyboard must step aside while the box is up (its Ctrl+Enter or Esc otherwise also
        /// reaches the view underneath: name entry submitted the name). Found by a scan, not a list, so a new view is held
        /// to the rule too.
        /// </summary>
        [Test]
        public void EveryCapturingViewThatReadsTheKeyboardYieldsToTheBugReport()
        {
            string runtimeDir = Path.Combine(Application.dataPath, "FFXU/Runtime");
            var capture = new Regex(@"\.Capture\(\s*(this|_saves)\s*,\s*true\s*\)");
            var missing = new List<string>();
            int checkedFiles = 0;
            foreach (string file in Directory.GetFiles(runtimeDir, "*.cs", SearchOption.AllDirectories))
            {
                string rel = file.Substring(runtimeDir.Length + 1).Replace('\\', '/');
                if (rel.StartsWith("SelfTests/") || rel.EndsWith("SelfTest.cs") || rel.EndsWith("Test.cs")) continue;
                if (rel == "Debug/BugReports.cs") continue; // the box itself
                string src = File.ReadAllText(file);
                if (!capture.IsMatch(src) || !src.Contains("Keyboard.current")) continue;
                checkedFiles++;
                if (!src.Contains("BugReports.Active")) missing.Add(rel);
            }
            Assert.That(checkedFiles, Is.GreaterThanOrEqualTo(8), "the scan should find the capturing views (map, menus, editors, name entry)");
            Assert.That(missing, Is.Empty, "capturing views that read the keyboard without stepping aside for BugReports.Active");
        }

        // ---- lane B387: Save and Cancel buttons beside the help line ----

        /// <summary>Awake does not run in EditMode, so this is the box's own code on a plain host (no game behind it).</summary>
        private static BugReports NewReporter(out GameObject host)
        {
            host = new GameObject("bug report buttons test");
            return host.AddComponent<BugReports>();
        }

        /// <summary>A key down in the box's field, as its own <c>BoxKeys</c> callback receives it.</summary>
        private static void BoxKey(BugReports report, KeyCode key, bool ctrl)
        {
            var boxKeys = typeof(BugReports).GetMethod("BoxKeys", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(boxKeys, Is.Not.Null, "BugReports.BoxKeys");
            using (var e = KeyDownEvent.GetPooled((char)0, key, ctrl ? EventModifiers.Control : EventModifiers.None))
            {
                boxKeys.Invoke(report, new object[] { e });
            }
        }

        /// <summary>A left click as the button's Clickable delivers it (no panel in EditMode to dispatch one).</summary>
        private static void Click(Button button)
        {
            var invoke = typeof(Clickable).GetMethod("Invoke", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, new[] { typeof(EventBase) }, null);
            Assert.That(invoke, Is.Not.Null, "Clickable.Invoke(EventBase)");
            using (var click = ClickEvent.GetPooled())
            {
                click.target = button;
                invoke.Invoke(button.clickable, new object[] { click });
            }
        }

        [Test]
        public void TheBoxHasSaveAndCancelButtonsBesideTheHelpLineAndTheyTakeNoFocus()
        {
            var report = NewReporter(out var host);
            try
            {
                var box = report.BuildForTest(new VisualElement());
                Assert.That(box, Is.Not.Null, "the box was built");

                var row = box!.Q("pc-report-actions");
                Assert.That(row, Is.Not.Null, "the help line's row");
                var help = row!.Q<Label>(className: "pc-report-help");
                Assert.That(help, Is.Not.Null, "the help line stays");
                StringAssert.Contains("[Ctrl+Enter] Save report", help!.text);
                StringAssert.Contains("[Esc] Cancel", help.text);

                var save = row.Q<Button>("pc-report-save");
                var cancel = row.Q<Button>("pc-report-cancel");
                Assert.IsNotNull(save, "a Save button");
                Assert.IsNotNull(cancel, "a Cancel button");
                Assert.AreEqual("Save", save!.text);
                Assert.AreEqual("Cancel", cancel!.text);
                Assert.AreSame(row, save.parent, "beside the help line, in its row");
                Assert.AreSame(row, cancel.parent);
                Assert.Less(row.IndexOf(help), row.IndexOf(save), "the help line first, the buttons after it");
                Assert.Less(row.IndexOf(save), row.IndexOf(cancel), "Save then Cancel: the help line's own order");
                Assert.AreEqual(PickingMode.Position, save.pickingMode, "the buttons take their clicks themselves");
                Assert.AreEqual(PickingMode.Position, cancel.pickingMode);

                // B135's rule for the box: only the field takes the focus (a focused button would eat the field's keys)
                Assert.IsFalse(save.focusable, "Save takes no focus");
                Assert.IsFalse(cancel.focusable, "Cancel takes no focus");
                foreach (var b in box.Query<Button>().ToList())
                    Assert.IsFalse(b.focusable, "no button in the box takes the focus: " + b.name);

                // EditMode has no panel to resolve a stylesheet, so the rules are read from the source
                string uss = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime/UI/Resources/pc-menu.uss"));
                StringAssert.Contains(".pc-report-actions {", uss, "the row puts the buttons beside the help line");
                StringAssert.Contains(".pc-report-btn {", uss, "the buttons' look");
                StringAssert.Contains(".pc-report-btn:hover", uss);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void SaveButtonDoesWhatCtrlEnterDoesAndCancelButtonWhatEscDoes()
        {
            var report = NewReporter(out var host);
            try
            {
                var box = report.BuildForTest(new VisualElement());
                Assert.That(box, Is.Not.Null, "the box was built");
                var row = box!.Q("pc-report-actions");
                Assert.That(row, Is.Not.Null, "the help line's row");
                var save = row!.Q<Button>("pc-report-save");
                var cancel = row.Q<Button>("pc-report-cancel");
                Assert.IsNotNull(save, "a Save button");
                Assert.IsNotNull(cancel, "a Cancel button");

                // the keys, in the field: where the box's two actions start
                BoxKey(report, KeyCode.Return, ctrl: true);
                Assert.AreEqual(1, report.SaveAsked, "Ctrl+Enter asks to save");
                Assert.AreEqual(0, report.CancelAsked);
                BoxKey(report, KeyCode.Escape, ctrl: false);
                Assert.AreEqual(1, report.CancelAsked, "Esc asks to cancel");
                Assert.AreEqual(1, report.SaveAsked);

                // the buttons: the same two actions, counted at the same place
                Click(save!);
                Assert.AreEqual(2, report.SaveAsked, "Save asks what Ctrl+Enter asks");
                Assert.AreEqual(1, report.CancelAsked);
                Click(cancel!);
                Assert.AreEqual(2, report.CancelAsked, "Cancel asks what Esc asks");
                Assert.AreEqual(2, report.SaveAsked);

                // what was never a close still is not one
                BoxKey(report, KeyCode.Return, ctrl: false);
                Assert.AreEqual(2, report.SaveAsked, "Enter alone is a new line, not a save");
                BoxKey(report, KeyCode.A, ctrl: false);
                Assert.AreEqual(2, report.SaveAsked);
                Assert.AreEqual(2, report.CancelAsked);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }
    }
}
