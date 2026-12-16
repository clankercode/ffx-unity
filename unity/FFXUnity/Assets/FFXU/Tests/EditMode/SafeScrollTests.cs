// FFXU: a ScrollView.ScrollTo on an element that a rebuild has removed throws ArgumentException (owner's build 208
// log, ModActionsView.Tick: the row kept for the next frame's re-scroll was gone by then). SafeScroll.ScrollToIfChild
// checks first; this file pins the behaviour and keeps bare ScrollTo calls out of FFXU's shipped code (every
// assembly under Assets/FFXU: the scan reads comments as prose, and tests itself on a planted folder tree).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    public sealed class SafeScrollTests
    {
        [Test]
        public void ABareScrollToARemovedRowThrows()
        {
            // the failure the helper exists for: if UI Toolkit ever stops throwing here, the guard can go
            var scroll = new ScrollView();
            var row = new VisualElement();
            scroll.Add(row);
            row.RemoveFromHierarchy();
            Assert.Throws<ArgumentException>(() => scroll.ScrollTo(row));
        }

        [Test]
        public void ARemovedRowIsSkipped()
        {
            var scroll = new ScrollView();
            var row = new VisualElement();
            scroll.Add(row);
            row.RemoveFromHierarchy();
            Assert.That(scroll.ScrollToIfChild(row), Is.False);
            Assert.That(scroll.ScrollToIfChild(null), Is.False);
            Assert.That(((ScrollView)null).ScrollToIfChild(row), Is.False);
        }

        [Test]
        public void ANestedRowCountsAsInside()
        {
            var scroll = new ScrollView();
            var box = new VisualElement();
            var row = new VisualElement();
            box.Add(row);
            scroll.Add(box);
            Assert.That(SafeScroll.HoldsRow(scroll, row), Is.True, "nested rows count as inside");
            row.RemoveFromHierarchy();
            Assert.That(SafeScroll.HoldsRow(scroll, row), Is.False);
        }

        [Test]
        public void AScrollOffPanelIsSkippedNotThrown()
        {
            // a bare ScrollTo on a scroll view with no panel throws inside UI Toolkit; the guard must not
            var scroll = new ScrollView();
            var row = new VisualElement();
            scroll.Add(row);
            Assert.That(scroll.panel, Is.Null);
            Assert.That(scroll.ScrollToIfChild(row), Is.False);
        }

        [Test]
        public void NoFfxuCodeCallsScrollToDirectly()
        {
            // the whole of Assets/FFXU, not only Runtime: Modding, Api, Gd, Interop, Game and Editor are assemblies too
            string root = Path.Combine(Application.dataPath, "FFXU");
            var bare = BareScrollToCalls(root, out int files);
            Assert.That(files, Is.GreaterThan(800), "the scan read the assemblies' sources");
            Assert.That(bare, Is.Empty, "use ScrollToIfChild (SafeScroll.cs): ");
        }

        [Test]
        public void TheScanFlagsABareCallOutsideRuntime()
        {
            // Modding, Api, Editor and the rest are assemblies the old scan (Runtime only) never read
            using var tree = new PlantedTree();
            tree.Write("Runtime/UI/View.cs", "void F() { _scroll.ScrollToIfChild(row); }\n");
            tree.Write("Modding/Window.cs", "void F() { scroll.ScrollTo(row); }\n");
            Assert.That(BareScrollToCalls(tree.Root), Is.EqualTo(new[] { "Modding/Window.cs:1" }));
        }

        [Test]
        public void TheScanIgnoresComments()
        {
            using var tree = new PlantedTree();
            tree.Write("Runtime/UI/View.cs",
                "// scroll.ScrollTo(row) throws on a row a rebuild removed\n" +
                "/* s.ScrollTo(a); */ void F() { scroll.ScrollTo (row); } // scroll.ScrollTo(again)\n");
            Assert.That(BareScrollToCalls(tree.Root), Is.EqualTo(new[] { "Runtime/UI/View.cs:2" }),
                "only the call counts: comments are prose, and a space before the bracket is still a call");
        }

        [Test]
        public void OnlyTheGuardItselfMayCallScrollTo()
        {
            using var tree = new PlantedTree();
            tree.Write("Runtime/UI/SafeScroll.cs", "void F() { scroll.ScrollTo(child); }\n");
            tree.Write("Runtime/Debug/SafeScroll.cs", "void F() { scroll.ScrollTo(child); }\n");
            tree.Write("Tests/EditMode/SafeScrollTests.cs", "void F() { scroll.ScrollTo(child); }\n");
            Assert.That(BareScrollToCalls(tree.Root), Is.EqualTo(new[] { "Runtime/Debug/SafeScroll.cs:1" }),
                "the guard by its path, not by its file name; tests may prove the bare call throws");
        }

        [Test]
        public void TheScanReadsCommentsAsProseAndStringsAsCode()
        {
            // a literal never opens a comment (its // is text), so the scan reads it as code: one holding the call's
            // shape is flagged too, loudly, with its line; a comment is prose even when it holds code-like text
            using var tree = new PlantedTree();
            tree.Write("Runtime/A.cs",
                "var u = \"http://x/?a=.ScrollTo(\"; var c = '/'; // .ScrollTo(prose)\n" +
                "/* a comment /* not nested, so it ends here */ scroll.ScrollTo(row);\n" +
                "var v = @\"a \"\" b // c\"; /* one line\n" +
                "   two lines */ scroll .ScrollTo /* mid-call */ (row);\n" +
                "scroll.ScrollTo\n            (row);\n");
            Assert.That(BareScrollToCalls(tree.Root), Is.EqualTo(new[] { "Runtime/A.cs:1", "Runtime/A.cs:2", "Runtime/A.cs:4" }),
                "line 1: the literal is flagged and the // after it is prose; line 3: the // inside the verbatim string\n" +
                "is text and the two-line block comment is prose; line 4: a comment mid-call; line 5: a name and its\n" +
                "bracket on two lines are not seen (the scan reads lines: nobody writes it)");
        }

        private static readonly Regex Call = new Regex(@"\.ScrollTo\s*\(");

        private static List<string> BareScrollToCalls(string root) => BareScrollToCalls(root, out _);

        /// <summary>The scan: every bare <c>.ScrollTo(</c> under <paramref name="root"/> (*.cs, any depth), as
        /// "relative path:line", reading comments as prose. <c>Tests</c> folders and the guard itself
        /// (<c>Runtime/UI/SafeScroll.cs</c>) are skipped. <paramref name="files"/> counts the files read.
        /// </summary>
        private static List<string> BareScrollToCalls(string root, out int files)
        {
            var bare = new List<string>();
            files = 0;
            foreach (string file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string rel = file.Substring(root.Length + 1).Replace('\\', '/');
                string[] parts = rel.Split('/');
                if (Array.IndexOf(parts, "Tests") >= 0 || rel == "Runtime/UI/SafeScroll.cs") continue;
                files++;
                string[] lines = WithoutComments(File.ReadAllText(file)).Split('\n');
                for (int i = 0; i < lines.Length; i++)
                    if (Call.IsMatch(lines[i])) bare.Add(rel + ":" + (i + 1));
            }
            return bare;
        }

        /// <summary><paramref name="src"/> with its comments blanked (line and block), line for line and character for
        /// character otherwise, so line numbers hold. String and char literals are kept and never open a comment: a
        /// <c>//</c> in a URL is text (so a literal holding the call's shape is flagged too, with its line).
        /// </summary>
        private static string WithoutComments(string src)
        {
            var sb = new StringBuilder(src.Length);
            int i = 0, n = src.Length;
            while (i < n)
            {
                char c = src[i];
                char next = i + 1 < n ? src[i + 1] : '\0';
                if (c == '/' && next == '/')
                {
                    while (i < n && src[i] != '\n') { sb.Append(' '); i++; }
                    continue;
                }
                if (c == '/' && next == '*')
                {
                    sb.Append("  ");
                    i += 2;
                    while (i < n && !(i + 1 < n && src[i] == '*' && src[i + 1] == '/'))
                    {
                        sb.Append(src[i] == '\n' ? '\n' : ' ');
                        i++;
                    }
                    if (i < n) { sb.Append("  "); i += 2; }
                    continue;
                }
                if (c == '"' || c == '\'')
                {
                    bool verbatim = i > 0 && src[i - 1] == '@';
                    char quote = c;
                    sb.Append(c);
                    i++;
                    while (i < n)
                    {
                        char d = src[i];
                        sb.Append(d);
                        i++;
                        if (d == quote)
                        {
                            if (verbatim && i < n && src[i] == quote) { sb.Append(quote); i++; continue; }
                            break;
                        }
                        // a backslash escapes the next character in an ordinary string or char ("\\" is a backslash)
                        if (!verbatim && d == '\\' && i < n) { sb.Append(src[i]); i++; }
                    }
                    continue;
                }
                sb.Append(c);
                i++;
            }
            return sb.ToString();
        }

        /// <summary>A throwaway folder tree for the scan's own tests.</summary>
        private sealed class PlantedTree : IDisposable
        {
            internal readonly string Root = Path.Combine(Path.GetTempPath(), "ffxu-safescroll-" + Guid.NewGuid().ToString("N"));

            internal PlantedTree() => Directory.CreateDirectory(Root);

            internal void Write(string rel, string text)
            {
                string file = Path.Combine(Root, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllText(file, text);
            }

            public void Dispose()
            {
                if (Directory.Exists(Root)) Directory.Delete(Root, true);
            }
        }
    }
}
