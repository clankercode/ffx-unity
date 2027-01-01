// FFXU (lane B455, clip-end-of-frame): FrameClip takes a picture only once the frame is drawn, and refuses one asked
// for earlier (counted, one warning per clip). B451's airship radar clips were near black in every frame because
// Frame() was called from LateUpdate, before the frame was drawn. This file pins the refuse/count path of the class
// and keeps every caller of FrameClip.Frame on the end-of-frame path: a coroutine's `yield return new
// WaitForEndOfFrame()` with no other wait between it and the call (the scan reads comments and literals as prose,
// and tests itself on planted sources). BossBarsSelfTest's own recorder (a nested class of the same name, which takes
// the screen itself) is held to the same moment.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using FFXU.Runtime.UI.Battle.Overdrive;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace FFXU.Tests.EditMode
{
    public sealed class FrameClipTests
    {
        private int _warnings;

        [SetUp]
        public void NoFrameIsDrawn()
        {
            FrameClip.NoteFrameRendered(-1);
            _warnings = 0;
            Application.logMessageReceived += Count;
        }

        [TearDown]
        public void NoFrameIsDrawnAfter()
        {
            Application.logMessageReceived -= Count;
            FrameClip.NoteFrameRendered(-1);
        }

        private void Count(string message, string stack, LogType type)
        {
            if (type == LogType.Warning && message.StartsWith("ffx clip: Frame(", StringComparison.Ordinal)) _warnings++;
        }

        /// <summary>The warning FrameClip gives a refused frame (LogAssert takes a string or a regular expression).</summary>
        private static Regex Refusal(uint update, string why, string dir) =>
            new Regex(@"^ffx clip: Frame\(" + update + @"\) refused \(" + Regex.Escape(why) + @"\): the picture would not be the frame the self-test sees\. "
                + @"Call Frame from a coroutine after `yield return new WaitForEndOfFrame\(\)`; each refused frame is counted\. " + Regex.Escape(dir) + "$");

        [Test]
        public void AFrameAskedForBeforeTheFrameIsDrawnIsRefusedCountedAndWarnedOnce()
        {
            using var dir = new TempDir();
            string clipDir = System.IO.Path.Combine(dir.Root, "clip");
            var clip = new FrameClip(clipDir, 10);
            LogAssert.Expect(LogType.Warning, Refusal(7, "this frame is not drawn yet", clipDir));
            clip.Frame(7);
            clip.Frame(8);
            clip.Frame(9);
            clip.Close();

            Assert.That(_warnings, Is.EqualTo(1), "one warning per clip, not one per refused frame");
            Assert.That(clip.Refused, Is.EqualTo(3), "each refused frame is counted");
            Assert.That(clip.Frames, Is.EqualTo(0), "nothing was taken");
            Assert.That(Directory.GetFiles(clipDir, "*.jpg"), Is.Empty, "no picture of a screen that was not drawn");
            string[] rows = File.ReadAllLines(System.IO.Path.Combine(clipDir, "frames.csv"));
            Assert.That(rows.Length, Is.EqualTo(6), string.Join(" | ", rows));
            Assert.That(rows[0], Does.StartWith("# rows from the top:"), "the header is where it was");
            Assert.That(rows[1], Is.EqualTo("frame,update,real_time_s"));
            Assert.That(rows[2], Does.Match(@"^refused,7,\d+(\.\d+)?$"), "a refused frame is a CSV row with its update");
            Assert.That(rows[3], Does.Match(@"^refused,8,"));
            Assert.That(rows[4], Does.Match(@"^refused,9,"));
            Assert.That(rows[5], Is.EqualTo("# frames=0 skipped=0 refused=3"), "the trailer counts them");
        }

        [Test]
        public void AFrameAskedForOnceTheFrameIsDrawnIsTakenAndLogged()
        {
            using var dir = new TempDir();
            string clipDir = System.IO.Path.Combine(dir.Root, "clip");
            var taken = new List<uint>();
            var clip = new FrameClip(clipDir, 2) { CaptureForTests = taken.Add };
            FrameClip.NoteFrameRendered(Time.frameCount);
            clip.Frame(41);
            clip.Frame(42);
            clip.Frame(43);
            clip.Close();

            Assert.That(taken, Is.EqualTo(new uint[] { 41, 42 }), "each drawn frame is captured once; past the clip's maximum nothing is asked");
            Assert.That(clip.Frames, Is.EqualTo(2));
            Assert.That(clip.Refused, Is.Zero);
            Assert.That(_warnings, Is.Zero, "nothing was refused, nothing was warned");
            string[] rows = File.ReadAllLines(System.IO.Path.Combine(clipDir, "frames.csv"));
            Assert.That(rows.Length, Is.EqualTo(5), string.Join(" | ", rows));
            Assert.That(rows[2], Does.Match(@"^0,41,\d+(\.\d+)?$"));
            Assert.That(rows[3], Does.Match(@"^1,42,"));
            Assert.That(rows[4], Is.EqualTo("# frames=2 skipped=0 refused=0"));
        }

        [Test]
        public void OnlyADrawnFrameIsTaken()
        {
            // the frame before the cameras rendered, this one, and the frame after it has ended
            using var dir = new TempDir();
            var taken = new List<uint>();
            var clip = new FrameClip(System.IO.Path.Combine(dir.Root, "clip"), 10) { CaptureForTests = taken.Add };
            clip.Frame(1);
            FrameClip.NoteFrameRendered(Time.frameCount);
            clip.Frame(2);
            FrameClip.NoteFrameRendered(Time.frameCount - 1);
            clip.Frame(3);
            clip.Close();
            Assert.That(taken, Is.EqualTo(new uint[] { 2 }));
            Assert.That(clip.Refused, Is.EqualTo(2));
            Assert.That(_warnings, Is.EqualTo(1));
        }

        [Test]
        public void AFrameAskedForAfterCloseIsRefusedWithoutWriting()
        {
            using var dir = new TempDir();
            string csv = System.IO.Path.Combine(dir.Root, "clip", "frames.csv");
            var clip = new FrameClip(System.IO.Path.Combine(dir.Root, "clip"), 10);
            clip.Close();
            long size = new FileInfo(csv).Length;
            LogAssert.Expect(LogType.Warning, Refusal(1, "the clip is closed", System.IO.Path.Combine(dir.Root, "clip")));
            clip.Frame(1);
            clip.Frame(2);
            clip.Close();
            Assert.That(clip.Refused, Is.EqualTo(2));
            Assert.That(_warnings, Is.EqualTo(1));
            Assert.That(new FileInfo(csv).Length, Is.EqualTo(size), "a closed clip's CSV is not written to");
        }

        [Test]
        public void AFrameIsDrawnFromItsCamerasRenderingUntilTheNextFrame()
        {
            Assert.That(FrameClip.Drawn(-1, 5), Is.False, "no frame has rendered");
            Assert.That(FrameClip.Drawn(5, 5), Is.True, "this frame's cameras have rendered");
            Assert.That(FrameClip.Drawn(5, 6), Is.False, "the next frame has started");
            Assert.That(FrameClip.AtEndOfFrame, Is.False, "nothing noted");
            FrameClip.NoteFrameRendered(Time.frameCount);
            Assert.That(FrameClip.AtEndOfFrame, Is.True);
            FrameClip.NoteFrameRendered(Time.frameCount - 1);
            Assert.That(FrameClip.AtEndOfFrame, Is.False, "a render noted for an earlier frame");
        }

        // ---- the source rule: every FrameClip.Frame call is on the end-of-frame path ----

        private static readonly Regex TypedClip = new Regex(@"(?<![\w.])(?:(?:UI\s*\.\s*Battle\s*\.\s*)?Overdrive\s*\.\s*)?FrameClip(?:\?|\[\])?\s+([A-Za-z_]\w*)", RegexOptions.Compiled);
        private static readonly Regex NewClip = new Regex(@"\bvar\s+([A-Za-z_]\w*)\s*=\s*new\s+(?:(?:UI\s*\.\s*Battle\s*\.\s*)?Overdrive\s*\.\s*)?FrameClip\s*\(", RegexOptions.Compiled);
        private static readonly Regex PlainClip = new Regex(@"(?<![\w.])FrameClip\b", RegexOptions.Compiled);
        private static readonly Regex NestedCopy = new Regex(@"\bclass\s+FrameClip\b", RegexOptions.Compiled);
        private static readonly Regex OverdriveUsing = new Regex(@"\busing\s+FFXU\.Runtime\.UI\.Battle\.Overdrive\s*;", RegexOptions.Compiled);
        private static readonly Regex NextName = new Regex(@"\s*([A-Za-z_]\w*)", RegexOptions.Compiled);
        private static readonly Regex IntoRenderTexture = new Regex(@"\bScreenCapture\s*\.\s*CaptureScreenshotIntoRenderTexture\s*\(", RegexOptions.Compiled);

        [Test]
        public void EveryClipFrameIsAskedForAfterTheFrameIsDrawn()
        {
            // the whole of Assets/FFXU but its tests: Runtime holds the self-tests, Modding (a friend assembly) one
            string root = System.IO.Path.Combine(Application.dataPath, "FFXU");
            var violations = new List<string>();
            int files = 0, sites = 0;
            foreach (string file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string rel = System.IO.Path.GetRelativePath(root, file).Replace('\\', '/');
                if (Array.IndexOf(rel.Split('/'), "Tests") >= 0) continue;
                files++;
                string source = File.ReadAllText(file);
                if (source.IndexOf("FrameClip", StringComparison.Ordinal) < 0) continue;   // it declares none, so it calls none
                ClipCalls(source, out int inFile, out var off);
                sites += inFile;
                string[] lines = source.Split('\n');
                foreach (var call in off)
                    violations.Add(rel + ":" + call.Line + " (" + call.Why + "): " + lines[call.Line - 1].Trim());
            }
            Assert.That(files, Is.GreaterThan(800), "the scan read the assemblies' sources");
            Assert.That(sites, Is.GreaterThanOrEqualTo(20), "the scan found the FrameClip calls");
            Assert.That(violations, Is.Empty,
                "FrameClip.Frame(...) shows the frame only after `yield return new WaitForEndOfFrame()` and nowhere else (lane B455; "
                + "anywhere else FrameClip refuses the frame and the clip stays empty):\n  " + string.Join("\n  ", violations));
        }

        [Test]
        public void TheBossBarsRecorderTakesItsPictureAfterTheFrameIsDrawn()
        {
            // BossBarsSelfTest's nested FrameClip is a different class (a recorder with its own coroutine), kept as it is
            string file = System.IO.Path.Combine(Application.dataPath, "FFXU", "Runtime", "Modding", "BossBarsSelfTest.cs");
            string source = File.ReadAllText(file);
            Assert.That(EndOfFrameScan.Count(source, IntoRenderTexture), Is.EqualTo(1), "the recorder takes the screen once");
            Assert.That(EndOfFrameScan.Calls(source, IntoRenderTexture), Is.Empty, "after its own WaitForEndOfFrame");
        }

        [Test]
        public void TheRuleFlagsACallOutsideTheEndOfFramePath()
        {
            // B451's airship clip: asked for in LateUpdate, near black in every frame
            const string lateUpdate = @" // a comment
private void LateUpdate()
{
    if (_radarClip != null && ready) _radarClip?.Frame((uint)Time.frameCount);
}";
            var bad = Planted(lateUpdate, out int sites);
            Assert.That(sites, Is.EqualTo(1));
            Assert.That(bad, Has.Count.EqualTo(1));
            Assert.That(bad[0].Line, Is.EqualTo(5), "the first line declares the clips");
            Assert.That(bad[0].Why, Is.EqualTo("before any WaitForEndOfFrame in private void LateUpdate()"));

            const string afterAnotherWait = @"private IEnumerator Run()
{
    while (on)
    {
        yield return null;
        _clip!.Frame(u);
    }
}";
            bad = Planted(afterAnotherWait, out sites);
            Assert.That(sites, Is.EqualTo(1));
            Assert.That(bad, Has.Count.EqualTo(1), "a frame resumed after `yield return null` is in the next frame's Update, before it is drawn");
            Assert.That(bad[0].Line, Is.EqualTo(7));
            Assert.That(bad[0].Why, Is.EqualTo("after `yield return null`"));

            const string between = @"while (on)
{
    yield return new WaitForEndOfFrame();
    if (a) { yield return null; }
    _clip.Frame(u);
}";
            bad = Planted(between, out _);
            Assert.That(bad, Has.Count.EqualTo(1));
            Assert.That(bad[0].Why, Is.EqualTo("another wait (`yield return null`) can come between"));

            const string elseBranch = @"while (on)
{
    yield return null;
    if (a) { yield return new WaitForEndOfFrame(); _clip.Frame(u); }
    else _clip.Frame(v);
}";
            bad = Planted(elseBranch, out sites);
            Assert.That(sites, Is.EqualTo(2));
            Assert.That(bad, Has.Count.EqualTo(1), "the branch after `yield return null`, not the one after the end of frame");
            Assert.That(bad[0].Line, Is.EqualTo(6));
            Assert.That(bad[0].Why, Is.EqualTo("after `yield return null`"));

            const string beforeTheLoopsWait = @"while (on)
{
    _clip.Frame(u);
    yield return new WaitForEndOfFrame();
}";
            bad = Planted(beforeTheLoopsWait, out _);
            Assert.That(bad, Has.Count.EqualTo(1), "the loop's first pass asks before any end of frame");
            Assert.That(bad[0].Why, Is.EqualTo("before any WaitForEndOfFrame in the enclosing method"));

            const string unknownWait = @"while (on)
{
    yield return NextFrame();
    _clip.Frame(u);
}";
            bad = Planted(unknownWait, out _);
            Assert.That(bad, Has.Count.EqualTo(1), "a wait the scan does not know is not the end of frame");
            Assert.That(bad[0].Why, Is.EqualTo("after `yield return NextFrame()`"));
        }

        [Test]
        public void TheRulePassesTheCallsOnTheEndOfFramePath()
        {
            // the forms the self-tests write: the yield and the call, a kept WaitForEndOfFrame object, guards that
            // `continue` back to it, two clips in one frame, a one-line block, a nested loop after the yield
            const string loops = @"private IEnumerator RecordClip()
{
    var end = new WaitForEndOfFrame();
    while (_clipTail != 0)
    {
        yield return end;
        if (_clip == null || !_clipOn) continue;
        if (GameHost.Instance?.View.Current is not { } s) continue;
        if (_clipTail > 0) _clipTail--;
        _clip.Frame(s.Update);
    }
    for (int f = 0; f < 12; f++)
    {
        yield return new WaitForEndOfFrame();
        clip.Frame(host.View.Current?.Update ?? 0);
    }
    while (x)
    {
        if (c) { yield return new WaitForEndOfFrame(); _clip.Frame(u); }
        yield return end;
        _clip.Frame(u);
        if (d) _stagedClip.Frame(u);
    }
    while (x)
    {
        yield return end;
        for (int i = 0; i < 2; i++) clip.Frame(u);
        yield return null;
    }
}";
            var bad = Planted(loops, out int sites);
            Assert.That(sites, Is.EqualTo(6), "the scan found all six calls");
            Assert.That(bad, Is.Empty, bad.Count == 0 ? "" : bad[0].Line + " (" + bad[0].Why + ")");

            const string helpers = @"var endOfFrame = new WaitForEndOfFrame();
IEnumerator Shot(FrameClip clip) => Take(clip);
IEnumerator Take(FrameClip clip)
{
    yield return endOfFrame;
    clip.Frame(1);
    yield break;
}";
            bad = Planted(helpers, out sites);
            Assert.That(sites, Is.EqualTo(1));
            Assert.That(bad, Is.Empty, "a kept WaitForEndOfFrame declared outside the method is known too");
        }

        [Test]
        public void TheRuleReadsCommentsAndLiteralsAsProse()
        {
            const string prose = @"// _clip.Frame(u); and before it yield return new WaitForEndOfFrame(); in a comment
#pragma warning disable 649 // _clip.Frame(prose) after yield return null;
private void LateUpdate()
{
    var a = ""yield return new WaitForEndOfFrame(); _clip.Frame(u); { "";
    var b = $@""{(ready ? ""x"" : ""y"")} _clip.Frame(u); yield return null; {{ }}"";
    var c = '{';
    var d = '}';
    /* yield return null;
       _clip.Frame(u); */
    _clip.Frame(u); // yield return new WaitForEndOfFrame();
}";
            var bad = Planted(prose, out int sites);
            Assert.That(sites, Is.EqualTo(1), "only the call that is code counts");
            Assert.That(bad, Has.Count.EqualTo(1));
            Assert.That(bad[0].Line, Is.EqualTo(12), "the first line declares the clips");
            Assert.That(bad[0].Why, Is.EqualTo("before any WaitForEndOfFrame in private void LateUpdate()"),
                "a wait in prose paces nothing: the braces and quotes of literals do not open or close anything");
        }

        [Test]
        public void TheRuleSeesOnlyTheSharedFrameClip()
        {
            const string calls = @"var b = new UI.Battle.Overdrive.FrameClip(d, 9); b.Frame(1);
FrameClip? c = new FrameClip(d, 1, 2), e = null, g; c.Frame(2); e.Frame(3); g.Frame(4);
var f = new StreamWriter(d); f.Frame(5);
var h = new BossBarsSelfTest.FrameClip(); h.Frame(6);
var k = new FrameClip(d, 3); k.Frame(7);
";
            // b, c, e, g, k are the shared class; f and h (BossBarsSelfTest's own recorder) are not
            Assert.That(ClipNames(EndOfFrameScan.Blanked(calls)), Is.EquivalentTo(new[] { "b", "c", "e", "g", "k" }));
            Planted(calls, out int sites, out _);
            Assert.That(sites, Is.EqualTo(5), "b, c, e, g, k");

            // a file that declares its own nested FrameClip, and does not import the shared one's namespace, means
            // that class by the plain name: only the qualified shared class counts there
            const string nested = "internal sealed class BossBarsSelfTest { internal sealed class FrameClip { } }\n" + calls;
            Assert.That(ClipNames(EndOfFrameScan.Blanked(nested)), Is.EquivalentTo(new[] { "b" }));
            Planted(nested, out sites, out _);
            Assert.That(sites, Is.EqualTo(1), "only b");
            Planted("using FFXU.Runtime.UI.Battle.Overdrive;\n" + nested, out sites, out _);
            Assert.That(sites, Is.EqualTo(5), "with the import the plain name is the shared class again: b, c, e, g, k");
        }

        private const string Declarations = "FrameClip? _clip, _stagedClip, _radarClip; FrameClip clip;\n";

        /// <summary>A planted method body with its clips declared on the first line: the calls that are off the
        /// end-of-frame path, and how many calls there are.</summary>
        private static void Planted(string body, out int sites, out List<EndOfFrameScan.OffPath> off) =>
            ClipCalls(Declarations + body, out sites, out off);

        private static List<EndOfFrameScan.OffPath> Planted(string body, out int sites)
        {
            Planted(body, out sites, out var off);
            return off;
        }

        private static List<EndOfFrameScan.OffPath> Planted(string body) => Planted(body, out _);

        /// <summary>How many calls of the shared FrameClip's Frame a source has, and those off the end-of-frame
        /// path.</summary>
        private static void ClipCalls(string source, out int sites, out List<EndOfFrameScan.OffPath> off)
        {
            string code = EndOfFrameScan.Blanked(source);
            var names = ClipNames(code);
            sites = 0;
            if (names.Count == 0) { off = new List<EndOfFrameScan.OffPath>(); return; }
            var pattern = new StringBuilder(@"(?<![\w.])(?:");
            bool first = true;
            foreach (string name in names)
            {
                // no empty alternative: one would try the rest of the pattern at every character of the file
                if (!first) pattern.Append('|');
                first = false;
                pattern.Append(Regex.Escape(name));
            }
            // `clip?.Frame(` and `clip!.Frame(`; the gaps cannot be split two ways, so a long run of blanks is cheap
            pattern.Append(@")(?:\s*[?!])?\s*\.\s*Frame\s*\(");
            var call = new Regex(pattern.ToString());
            sites = call.Matches(code).Count;
            off = EndOfFrameScan.Calls(code, call);
        }

        /// <summary>The names a source declares as the shared FrameClip: typed fields, locals and parameters (each
        /// declarator), and <c>var x = new [Overdrive.]FrameClip(</c>.</summary>
        internal static HashSet<string> ClipNames(string code)
        {
            if (NestedCopy.IsMatch(code) && !OverdriveUsing.IsMatch(code))
                code = PlainClip.Replace(code, "OwnClip");   // the plain name is the nested class there
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in TypedClip.Matches(code))
            {
                names.Add(m.Groups[1].Value);
                // the declarators after the first: `FrameClip? a = f(x, y), b;`
                int i = m.Index + m.Length, depth = 0;
                for (; i < code.Length; i++)
                {
                    char c = code[i];
                    if (c == '(' || c == '[') depth++;
                    else if (c == ')' || c == ']') depth--;
                    else if (depth == 0 && (c == ';' || c == '{' || c == '}')) break;
                    else if (depth == 0 && c == ',')
                    {
                        Match next = NextName.Match(code, i + 1);
                        if (!next.Success) break;
                        int after = next.Index + next.Length;
                        // `Shot(FrameClip clip, Action done)`: a type and a name is the next parameter, not another clip
                        if (after < code.Length && (char.IsLetterOrDigit(code[after]) || code[after] == '_' || code[after] == '['
                            || code[after] == '<' || code[after] == '?')) break;
                        names.Add(next.Groups[1].Value);
                        i += next.Length;
                    }
                }
            }
            foreach (Match m in NewClip.Matches(code)) names.Add(m.Groups[1].Value);
            return names;
        }

        /// <summary>A throwaway folder for a clip.</summary>
        private sealed class TempDir : IDisposable
        {
            internal readonly string Root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ffxu-frameclip-" + Guid.NewGuid().ToString("N"));
            internal TempDir() => Directory.CreateDirectory(Root);
            public void Dispose()
            {
                if (Directory.Exists(Root)) Directory.Delete(Root, true);
            }
        }
    }
}
