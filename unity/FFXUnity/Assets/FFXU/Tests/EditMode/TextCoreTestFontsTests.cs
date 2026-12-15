// FFXU (lane textcore-queue): a destroyed test font can't break the next test's text, and every test destroys fonts safely.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using FontAsset = UnityEngine.TextCore.Text.FontAsset;

namespace FFXU.Tests
{
    /// <summary>
    /// Release 202 failed 24 BugReportDragTests: an earlier fixture laid out text with a temporary FontAsset, destroyed
    /// it, and left its atlas in TextCore's static update queue; the next text layout's first step
    /// (<c>FontAsset.UpdateFontAssetsInUpdateQueue</c>) called <c>Apply()</c> on the destroyed texture. These pin the
    /// fault, the guard (<see cref="TextCoreTestFonts"/>, also run before every test), and a source rule so no EditMode
    /// test destroys a FontAsset without it.
    /// </summary>
    public sealed class TextCoreTestFontsTests
    {
        private const string AtlasQueue = "k_FontAssets_AtlasTexturesUpdateQueue";

        private static readonly MethodInfo? Flush =
            typeof(FontAsset).GetMethod("UpdateFontAssetsInUpdateQueue", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);

        /// <summary>A dynamic font whose atlas TextCore has queued for Apply(), as any text layout with it does.</summary>
        private static FontAsset QueuedFont()
        {
            var ttf = Resources.Load<Font>("Lato-Regular");
            Assert.That(ttf, Is.Not.Null, "Lato-Regular resource must exist");
            var font = FontAsset.CreateFontAsset(ttf);
            Assert.That(font, Is.Not.Null);
            // the path text layout takes for a missing glyph (TryAddCharacterInternal), which queues the atlas for Apply()
            foreach (char c in "TextCore queue") font.HasCharacter(c, false, true);
            Assert.That(TextCoreTestFonts.Entries(AtlasQueue), Has.Some.SameAs(font.atlasTexture), "its atlas is queued");
            return font;
        }

        [Test]
        public void TheQueuesAreFoundByReflection()
        {
            Assert.That(Flush, Is.Not.Null, "FontAsset.UpdateFontAssetsInUpdateQueue (Unity renamed it? update TextCoreTestFonts)");
            Assert.That(TextCoreTestFonts.QueuesFound, Is.True,
                "TextCore's k_FontAssets_*UpdateQueue fields (Unity renamed them? update TextCoreTestFonts)");
        }

        [Test]
        public void AFontDestroyedWithItsAtlasQueuedBreaksTheNextLayoutUntilPurged()
        {
            TextCoreTestFonts.Flush();
            var font = QueuedFont();
            try
            {
                // the old way: destroy the font (and its atlas) with the atlas still queued
                UnityEngine.Object.DestroyImmediate(font);

                // the next text layout starts with this flush: it throws on the destroyed atlas
                var thrown = Assert.Throws<TargetInvocationException>(() => Flush!.Invoke(null, null));
                Assert.That(thrown!.InnerException, Is.InstanceOf<MissingReferenceException>(), "the release 202 failure");

                // the guard: the destroyed atlas leaves the queue, and the same flush passes
                Assert.That(TextCoreTestFonts.PurgeDestroyed(), Is.GreaterThanOrEqualTo(1), "the destroyed atlas is dropped");
                Assert.DoesNotThrow(() => Flush!.Invoke(null, null));
                Assert.That(TextCoreTestFonts.PurgeDestroyed(), Is.EqualTo(0), "nothing destroyed left");
            }
            finally
            {
                TextCoreTestFonts.PurgeDestroyed(); // never leave a destroyed atlas for the next test
            }
        }

        [Test]
        public void TheHelperDestroysAQueuedFontWithoutLeavingItsAtlas()
        {
            var font = QueuedFont();
            var atlas = font.atlasTexture;
            TextCoreTestFonts.Destroy(font);
            Assert.That(font == null, Is.True, "destroyed");
            Assert.That(TextCoreTestFonts.Entries(AtlasQueue), Has.None.SameAs(atlas), "its atlas left the queue");
            Assert.DoesNotThrow(() => Flush!.Invoke(null, null), "the next layout's flush passes");
        }

        [Test]
        public void TheHelperToleratesNullAndAlreadyDestroyedFonts()
        {
            Assert.DoesNotThrow(() => TextCoreTestFonts.Destroy((FontAsset?)null));
            Assert.DoesNotThrow(() => TextCoreTestFonts.Destroy((IList<FontAsset>?)null));
            var font = ScriptableObject.CreateInstance<FontAsset>();
            UnityEngine.Object.DestroyImmediate(font);
            Assert.DoesNotThrow(() => TextCoreTestFonts.Destroy(font));
        }

        // ---- the source rule ----

        // names declared as a FontAsset (or a list/array of them) in a file, and names assigned a created FontAsset
        private static readonly Regex FontDeclaration = new(
            @"(?:\bList\s*<\s*(?:[\w.]+\.)?FontAsset\s*>|\b(?:[\w.]+\.)?FontAsset\s*(?:\[\s*\])?\??)\s+(?<name>@?\w+)\s*(?:[=;,)]|$)",
            RegexOptions.Compiled | RegexOptions.Multiline);
        private static readonly Regex FontAlsoDeclared = new(@"\bFontAsset\s*\??\s+\w+\s*=\s*null\s*,\s*(?<name>\w+)", RegexOptions.Compiled);
        private static readonly Regex FontCreated = new(
            @"\b(?:var\s+)?(?<name>@?\w+)\s*=\s*(?:(?:[\w.]+\.)?FontAsset\s*\.\s*CreateFontAsset\s*\(|(?:[\w.]+\.)?ScriptableObject\s*\.\s*CreateInstance\s*<\s*(?:[\w.]+\.)?FontAsset\s*>)",
            RegexOptions.Compiled);
        private static readonly Regex Destroy = new(@"(?<!TextCoreTestFonts\s*\.\s*)\bDestroy(?:Immediate)?\s*\(\s*(?<name>@?\w+)", RegexOptions.Compiled);

        [Test]
        public void NoEditModeTestDestroysAFontAssetWithoutTheHelper()
        {
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU", "Tests", "EditMode"));
            Assert.That(Directory.Exists(root), Is.True, root);
            var offences = new List<string>();
            int fontFiles = 0;
            foreach (string file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string name = Path.GetFileName(file);
                if (name == "TextCoreTestFonts.cs" || name == "TextCoreTestFontsTests.cs") continue;
                string code = File.ReadAllText(file);
                var fonts = new HashSet<string>(StringComparer.Ordinal);
                foreach (Match m in FontDeclaration.Matches(code)) fonts.Add(m.Groups["name"].Value);
                foreach (Match m in FontAlsoDeclared.Matches(code)) fonts.Add(m.Groups["name"].Value);
                foreach (Match m in FontCreated.Matches(code)) fonts.Add(m.Groups["name"].Value);
                if (fonts.Count > 0) fontFiles++;
                foreach (Match m in Destroy.Matches(code))
                {
                    if (!fonts.Contains(m.Groups["name"].Value)) continue;
                    int line = 1;
                    for (int i = 0; i < m.Index; i++) if (code[i] == '\n') line++;
                    offences.Add($"{name}:{line}: {m.Value.Trim()} (use TextCoreTestFonts.Destroy)");
                }
            }
            Assert.That(fontFiles, Is.GreaterThanOrEqualTo(10), "the rule sees the tests that make fonts");
            Assert.That(offences, Is.Empty, string.Join("\n", offences));
        }

        [Test]
        public void TheSourceRuleCatchesTheOldWay()
        {
            const string old = @"
                private readonly FontAsset _font;
                UnityEngine.TextCore.Text.FontAsset semi = null, bold = null;
                var font = UnityEngine.TextCore.Text.FontAsset.CreateFontAsset(ttf);
                private readonly List<FontAsset> _fallbacks = new List<FontAsset>();
                if (_font != null) UnityEngine.Object.DestroyImmediate(_font);
                if (bold != null) UnityEngine.Object.DestroyImmediate(bold);
                UnityEngine.Object.DestroyImmediate(font);
                UnityEngine.Object.DestroyImmediate(_fallbacks[i]);
                UnityEngine.Object.DestroyImmediate(_owner);
                TextCoreTestFonts.Destroy(_font);";
            var fonts = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in FontDeclaration.Matches(old)) fonts.Add(m.Groups["name"].Value);
            foreach (Match m in FontAlsoDeclared.Matches(old)) fonts.Add(m.Groups["name"].Value);
            foreach (Match m in FontCreated.Matches(old)) fonts.Add(m.Groups["name"].Value);
            var hits = new List<string>();
            foreach (Match m in Destroy.Matches(old))
                if (fonts.Contains(m.Groups["name"].Value)) hits.Add(m.Groups["name"].Value);
            Assert.That(hits, Is.EqualTo(new[] { "_font", "bold", "font", "_fallbacks" }));
        }
    }
}
