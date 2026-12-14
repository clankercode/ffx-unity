#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B350 (menu-chrome): one shared scrollbar style for every UI Toolkit ScrollView / Scroller / ListView,
    /// defined once in <c>UI/Resources/ffxu.uss</c> (thin, rounded, menu colours, no default Unity arrows) and loaded
    /// by every host UIDocument that creates a ScrollView.
    /// </summary>
    public sealed class ScrollBarStyleTests
    {
        [Test]
        public void SharedScrollBarStyleIsDefinedOnceInFfxuUss()
        {
            string ffxuRoot = Path.Combine(Application.dataPath, "FFXU");
            string ffxuUssPath = Path.Combine(ffxuRoot, "Runtime", "UI", "Resources", "ffxu.uss");
            Assert.That(File.Exists(ffxuUssPath), Is.True, "ffxu.uss must exist");

            string ffxu = File.ReadAllText(ffxuUssPath);
            Assert.That(ffxu, Does.Contain("\n.unity-scroller--vertical {"),
                "ffxu.uss should define a top-level .unity-scroller--vertical rule");
            Assert.That(ffxu, Does.Contain("\n.unity-scroller--horizontal {"),
                "ffxu.uss should define a top-level .unity-scroller--horizontal rule");
            Assert.That(ffxu, Does.Contain(".unity-scroller__low-button"),
                "ffxu.uss should hide default Unity scroller low arrow button");
            Assert.That(ffxu, Does.Contain(".unity-scroller__high-button"),
                "ffxu.uss should hide default Unity scroller high arrow button");
            Assert.That(ffxu, Does.Contain(".unity-scroller--vertical .unity-base-slider__dragger"),
                "ffxu.uss should style the vertical scrollbar thumb");
            Assert.That(ffxu, Does.Contain(".unity-scroller--horizontal .unity-base-slider__dragger"),
                "ffxu.uss should style the horizontal scrollbar thumb");
            Assert.That(ffxu, Does.Not.Contain("#save-screen .unity-scroller--vertical"),
                "save-screen should use the shared scrollbar rule instead of duplicating it");
            Assert.That(ffxu, Does.Not.Contain(".unity-base-text-field__input--multiline--scroll-view .unity-scroller--vertical"),
                "multiline text fields should use the shared scrollbar rule instead of duplicating it");

            string[] files = Directory.GetFiles(ffxuRoot, "*.uss", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.Ordinal);
            var duplicates = new List<string>();
            foreach (string path in files)
            {
                if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(ffxuUssPath), StringComparison.Ordinal))
                    continue;
                string content = File.ReadAllText(path);
                if (content.Contains(".unity-scroller", StringComparison.Ordinal))
                    duplicates.Add(Path.GetRelativePath(ffxuRoot, path));
            }
            Assert.That(duplicates, Is.Empty,
                "Other .uss files must not duplicate .unity-scroller rules: " + string.Join(", ", duplicates));
        }

        [Test]
        public void EveryScrollViewHostDocumentLoadsFfxuStyleSheet()
        {
            string runtimeRoot = Path.Combine(Application.dataPath, "FFXU", "Runtime");
            string[] hosts =
            {
                Path.Combine(runtimeRoot, "UI", "Ui.cs"),
                Path.Combine(runtimeRoot, "Setup", "SetupFlow.cs"),
                Path.Combine(runtimeRoot, "Debug", "StateOverlay.cs"),
            };
            foreach (string path in hosts)
            {
                Assert.That(File.Exists(path), Is.True, path);
                string src = File.ReadAllText(path);
                Assert.That(src, Does.Contain("Resources.Load<StyleSheet>(\"ffxu\")"),
                    $"{Path.GetFileName(path)} hosts ScrollView controls and must load the shared ffxu stylesheet");
            }
        }
    }
}
