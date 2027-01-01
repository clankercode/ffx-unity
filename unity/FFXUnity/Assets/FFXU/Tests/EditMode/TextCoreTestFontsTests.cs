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
            // the lookup sets too: Unity 6000.3's flush gates the lists on them and walks a list Lookup.Count times
            Assert.That(TextCoreTestFonts.Missing(), Is.Null,
                "TextCore's queue, lookup and flush internals (Unity renamed one? update TextCoreTestFonts)");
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
        public void ThePurgeMovesAListEntryAndItsLookupEntryTogether()
        {
            var anyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            FieldInfo list = typeof(FontAsset).GetField(AtlasQueue, anyStatic)!;
            FieldInfo lookup = typeof(FontAsset).GetField(AtlasQueue + "Lookup", anyStatic)!;
            TextCoreTestFonts.Flush();
            var font = QueuedFont();
            var atlas = font.atlasTexture;
            int id = atlas.GetInstanceID();
            UnityEngine.Object.DestroyImmediate(font);
            try
            {
                var ids = (HashSet<int>)lookup.GetValue(null)!;
                int queued = TextCoreTestFonts.Entries(AtlasQueue).Count;
                Assert.That(queued, Is.EqualTo(1), "only the destroyed atlas is queued");
                Assert.That(ids.Contains(id), Is.True, "its id is in the lookup");

                // Unity 6000.3's UpdateAtlasTexturesInQueue reads list[i] for every id in the lookup, so the list may
                // never be shorter than the lookup. Without the lookup (a Unity rename) the entry stays in both.
                Assert.That(TextCoreTestFonts.Purge(list, null), Is.EqualTo(0), "nothing drops without the lookup");
                Assert.That(TextCoreTestFonts.Purge(null, lookup), Is.EqualTo(0), "or without the list");
                Assert.That(TextCoreTestFonts.Entries(AtlasQueue).Count, Is.EqualTo(queued), "the list is left alone");
                Assert.That(ids.Contains(id), Is.True, "and so is the lookup");

                // with both, the destroyed atlas leaves the list and the lookup together
                Assert.That(TextCoreTestFonts.Purge(list, lookup), Is.EqualTo(1), "the destroyed atlas is dropped");
                Assert.That(TextCoreTestFonts.Entries(AtlasQueue).Count, Is.EqualTo(queued - 1), "out of the list");
                Assert.That(ids.Contains(id), Is.False, "and out of the lookup");
                Assert.That(TextCoreTestFonts.Purge(list, lookup), Is.EqualTo(0), "nothing left to drop");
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
        public void ADestroyedFontIsNotKeptForTheRun()
        {
            // TextCore holds every font a text was laid out with, destroyed or not, and UI Toolkit's style cache the styles
            // that name one: each kept its kerning pairs, 0.8 MB a test panel
            var live = QueuedFont();
            var font = QueuedFont();
            try
            {
                Assert.That(TextCoreTestFonts.Remembered(), Has.Some.SameAs(font).And.Some.SameAs(live), "TextCore has both");
                UnityEngine.Object.DestroyImmediate(font);
                Assert.That(TextCoreTestFonts.Remembered(), Has.Some.SameAs(font),
                    "and keeps one that is destroyed (it lets go now? then ForgetDestroyed can go)");
                object? pairs = TextCoreTestFonts.Pairs(font), livePairs = TextCoreTestFonts.Pairs(live);
                Assert.That(pairs, Is.Not.Null);
                Assert.That(TextCoreTestFonts.ForgetDestroyed(), Is.GreaterThanOrEqualTo(1));
                Assert.That(TextCoreTestFonts.Pairs(font), Is.Not.Null.And.Not.SameAs(pairs), "its pairs are let go, whoever still has the font");
                Assert.That(TextCoreTestFonts.Pairs(live), Is.SameAs(livePairs), "a live font keeps its own");
                Assert.That(TextCoreTestFonts.Remembered(), Has.None.SameAs(font), "the purge around every test lets it go");
                Assert.That(TextCoreTestFonts.Remembered(), Has.Some.SameAs(live), "a live font of the same name stays");
                Assert.That(TextCoreTestFonts.ForgetDestroyed(), Is.Zero, "nothing destroyed left");
            }
            finally { TextCoreTestFonts.Destroy(live); }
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

        // ---- the source rule (one file's text at a time, so it reads names, not types) ----

        // the type and the first declarator of a statement ("FontAsset font", "List<FontAsset> fonts", "FontAsset[] all");
        // the statement's other declarators ("FontAsset regular, italic;") follow in AddDeclarators
        private static readonly Regex FontDeclaration = new(
            @"(?:\bList\s*<\s*(?:[\w.]+\.)?FontAsset\s*>|\b(?:[\w.]+\.)?FontAsset\s*(?:\[\s*\])?\??)\s+(?<name>@?\w+)",
            RegexOptions.Compiled);
        // a name given a FontAsset the file creates
        private static readonly Regex FontCreated = new(
            @"\b(?:var\s+)?(?<name>@?\w+)\s*=\s*(?:(?:[\w.]+\.)?FontAsset\s*\.\s*CreateFontAsset\s*\(|(?:[\w.]+\.)?ScriptableObject\s*\.\s*CreateInstance\s*<\s*(?:[\w.]+\.)?FontAsset\s*>)",
            RegexOptions.Compiled);
        // a name bound to each element of a collection: "foreach (... f in fonts)", "fonts.ForEach(f => ...)",
        // "fonts.Where(f => ...)". It is a font when a part of the collection's name is one.
        private static readonly Regex ElementOf = new(
            @"(?:\bforeach\s*\(\s*[^)\n]*?\s+(?<element>@?\w+)\s+in\s+(?<collection>@?\w+(?:\s*\.\s*@?\w+)*)[^)\n]*\)"
            + @"|\b(?<collection2>@?\w+(?:\s*\.\s*@?\w+)*)\s*\.\s*\w+\s*\(\s*(?<element2>@?\w+)\s*=>)",
            RegexOptions.Compiled);
        // a name given a font's atlas texture: "var atlas = font.atlasTexture;", "var first = font.atlasTextures[0];"
        private static readonly Regex AtlasOf = new(
            @"\b(?<name>@?\w+)\s*=\s*(?<font>@?\w+(?:\s*\.\s*@?\w+)*)\s*\.\s*atlasTextures?\b(?:\s*\[[^\]]*\])*\s*[;,)]",
            RegexOptions.Compiled);
        // a destroy and the name it is given (a cast to Object allowed); the helper's own Destroy isn't one
        private static readonly Regex Destroy = new(
            @"(?<!TextCoreTestFonts\s*\.\s*)\bDestroy(?:Immediate)?\s*\(\s*(?:\(\s*(?:[\w.]+\.)?Object\s*\)\s*)?(?<name>@?\w+)",
            RegexOptions.Compiled);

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
                // a file's first font name comes from a declaration or a creation, and both spell the type out: a file
                // without the word has none (20 s of regular expressions over the whole tree, for 25 files with one)
                if (code.IndexOf("FontAsset", StringComparison.Ordinal) < 0) continue;
                HashSet<string> fonts = FontNames(code);
                if (fonts.Count == 0) continue;
                fontFiles++;
                foreach (Match m in DestroyedFonts(code, fonts))
                {
                    int line = 1;
                    for (int i = 0; i < m.Index; i++) if (code[i] == '\n') line++;
                    offences.Add($"{name}:{line}: {m.Value.Trim()}) (use TextCoreTestFonts.Destroy)");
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
                FontAsset regular, italic;
                var font = UnityEngine.TextCore.Text.FontAsset.CreateFontAsset(ttf);
                private readonly List<FontAsset> _fallbacks = new List<FontAsset>();
                var atlas = _font.atlasTexture;
                var sheet = _font.atlasTextures[0];
                foreach (FontAsset f in _fallbacks) UnityEngine.Object.DestroyImmediate(f);
                foreach (var one in _fallbacks) UnityEngine.Object.DestroyImmediate(one);
                _fallbacks.ForEach(two => UnityEngine.Object.DestroyImmediate(two));
                foreach (var three in _fallbacks.Where(x => x != null)) UnityEngine.Object.DestroyImmediate(three);
                if (_font != null) UnityEngine.Object.DestroyImmediate(_font);
                if (bold != null) UnityEngine.Object.DestroyImmediate(bold);
                UnityEngine.Object.DestroyImmediate(italic);
                UnityEngine.Object.DestroyImmediate(font);
                UnityEngine.Object.DestroyImmediate((UnityEngine.Object)regular);
                UnityEngine.Object.DestroyImmediate(atlas);
                UnityEngine.Object.DestroyImmediate(sheet);
                UnityEngine.Object.DestroyImmediate(_owner);
                UnityEngine.Object.DestroyImmediate(_panel);
                TextCoreTestFonts.Destroy(_font);";
            Assert.That(DestroyedFonts(old).ConvertAll(m => m.Value.Trim() + ")"), Is.EqualTo(new[]
            {
                "DestroyImmediate(f)", "DestroyImmediate(one)", "DestroyImmediate(two)", "DestroyImmediate(three)",
                "DestroyImmediate(_font)", "DestroyImmediate(bold)", "DestroyImmediate(italic)", "DestroyImmediate(font)",
                "DestroyImmediate((UnityEngine.Object)regular)", "DestroyImmediate(atlas)", "DestroyImmediate(sheet)",
            }));
        }

        /// <summary>
        /// The names a file gives its FontAssets: the declarations (every declarator of the statement), the fonts it
        /// creates, each element bound to a collection of them, and the atlas textures taken from one.
        /// </summary>
        private static HashSet<string> FontNames(string code)
        {
            var fonts = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in Round(FontDeclaration, code, "FontAsset")) AddDeclarators(code, m, fonts);
            foreach (Match m in Round(FontCreated, code, "CreateFontAsset", "CreateInstance")) fonts.Add(m.Groups["name"].Value);
            if (fonts.Count == 0) return fonts; // the rules below only add names that come from one of these
            List<Match> elements = Round(ElementOf, code, "foreach", "=>"), atlases = Round(AtlasOf, code, "atlasTexture");
            // an element of an element (a group of fonts) is a font too, until no name is new
            for (bool more = true; more;)
            {
                more = false;
                foreach (Match m in elements)
                {
                    string collection = m.Groups["collection"].Success ? m.Groups["collection"].Value : m.Groups["collection2"].Value;
                    string element = m.Groups["element"].Success ? m.Groups["element"].Value : m.Groups["element2"].Value;
                    if (NamesAFont(collection, fonts) && fonts.Add(element)) more = true;
                }
                foreach (Match m in atlases)
                    if (NamesAFont(m.Groups["font"].Value, fonts)) fonts.Add(m.Groups["name"].Value);
            }
            return fonts;
        }

        /// <summary>
        /// The matches of a rule that has to hold one of <paramref name="words"/>, tried from the start of the statement
        /// each stands in. Tried at every character of every file, the rules took 20 s. (Nothing any of them allows
        /// before its word ends a statement or opens a block.)
        /// </summary>
        private static List<Match> Round(Regex rule, string code, params string[] words)
        {
            var found = new List<Match>();
            var seen = new HashSet<int>();
            foreach (string word in words)
                for (int at = code.IndexOf(word, StringComparison.Ordinal); at >= 0; at = code.IndexOf(word, at + word.Length, StringComparison.Ordinal))
                {
                    int from = at == 0 ? 0 : code.LastIndexOfAny(StatementEnds, at - 1) + 1;
                    for (Match m = rule.Match(code, from, Math.Min(code.Length - from, at - from + 400)); m.Success && m.Index <= at; m = m.NextMatch())
                        if (seen.Add(m.Index)) found.Add(m);
                }
            return found;
        }

        private static readonly char[] StatementEnds = { ';', '{', '}' };

        /// <summary>The destroys in <paramref name="code"/> that take one of <see cref="FontNames"/>, in order.</summary>
        private static List<Match> DestroyedFonts(string code) => DestroyedFonts(code, FontNames(code));

        private static List<Match> DestroyedFonts(string code, HashSet<string> fonts)
        {
            var hits = new List<Match>();
            foreach (Match m in Destroy.Matches(code))
                if (fonts.Contains(m.Groups["name"].Value)) hits.Add(m);
            return hits;
        }

        /// <summary>
        /// Adds the declarators after the one <paramref name="first"/> matched: <c>FontAsset a = null, b, c = Make();</c>
        /// declares b and c as well. A statement ends at its semicolon, or at the closing bracket it is nested in.
        /// </summary>
        private static void AddDeclarators(string code, Match first, HashSet<string> fonts)
        {
            fonts.Add(first.Groups["name"].Value);
            int i = first.Index + first.Length;
            for (; ; )
            {
                while (i < code.Length && char.IsWhiteSpace(code[i])) i++;
                if (i < code.Length && code[i] == '=') // an initializer runs to its top-level comma or semicolon
                {
                    int depth = 0;
                    for (i++; i < code.Length; i++)
                    {
                        char c = code[i];
                        if (c == '(' || c == '[' || c == '{') depth++;
                        else if (c == ')' || c == ']' || c == '}')
                        {
                            if (depth == 0) return;
                            depth--;
                        }
                        else if (depth == 0 && (c == ',' || c == ';')) break;
                    }
                }
                if (i >= code.Length || code[i] != ',') return;
                i++; // the comma before the next declarator
                while (i < code.Length && char.IsWhiteSpace(code[i])) i++;
                int start = i;
                if (i < code.Length && code[i] == '@') i++;
                if (i >= code.Length || !char.IsLetter(code[i])) return;
                while (i < code.Length && (char.IsLetterOrDigit(code[i]) || code[i] == '_')) i++;
                int end = i;
                while (i < code.Length && char.IsWhiteSpace(code[i])) i++;
                // "Foo(FontAsset a = null, FontAsset b)": the token after that comma is a type, not a declarator
                if (i < code.Length && (char.IsLetter(code[i]) || code[i] == '_' || code[i] == '@')) return;
                fonts.Add(code.Substring(start, end - start));
            }
        }

        private static bool NamesAFont(string dotted, HashSet<string> fonts)
        {
            foreach (string part in dotted.Split('.')) if (fonts.Contains(part.Trim())) return true;
            return false;
        }
    }
}
