// FFXU (lane R1, fx-remaster): counting a test's own allocations.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Profiling;

namespace FFXU.Tests
{
    /// <summary>
    /// The GC allocations a piece of code makes on the thread that runs it, for "does not allocate" tests.
    /// <para>
    /// Unity's <c>Is.Not.AllocatingGCMemory()</c> is not that: it filters its recorder to the current thread and then
    /// calls <c>CollectFromAllThreads()</c> before it reads the count, so an allocation any other thread of the
    /// editor makes while the body runs is counted too. Measured here (2000 measurements each): an empty body, with
    /// a second thread allocating, was reported as allocating 13 and 51 times. A test that used the constraint
    /// failed now and then for that reason alone (2 runs in 4 on a busy machine).
    /// </para>
    /// <para>
    /// <see cref="OnThisThread"/> reads the count before that call. That removes nearly all of it, not all: beside
    /// a thread that does nothing but allocate, an empty body still read 1 in 3 of 4500 measurements (why is not
    /// known). So a test asks for <see cref="Least"/>: what the body allocates every time it runs. A stray count
    /// does not come back three times in a row; the body's own allocation does.
    /// </para>
    /// </summary>
    public static class Allocations
    {
        /// <summary>One measurement: the allocations (blocks of GC memory, as the profiler counts them) while <paramref name="body"/> ran once.</summary>
        public static int OnThisThread(Action body)
        {
            var recorder = Recorder.Get("GC.Alloc");
            // off first: that drops what it counted before
            recorder.enabled = false;
            recorder.FilterToCurrentThread();
            recorder.enabled = true;
            int count;
            try { body(); }
            finally
            {
                recorder.enabled = false;
                // read while it is still this thread's count, then leave the recorder as others expect it
                count = recorder.sampleBlockCount;
                recorder.CollectFromAllThreads();
            }
            return count;
        }

        /// <summary>
        /// The least of up to <paramref name="attempts"/> measurements of <paramref name="body"/> (it stops at the
        /// first that reads 0): what the body allocates each time. The body must do the same work each time it is
        /// run, and one that allocates only now and then (a list that grows) must loop often enough to do it
        /// every time.
        /// </summary>
        public static int Least(Action body, int attempts = 3)
        {
            int least = int.MaxValue;
            for (int i = 0; i < attempts && least > 0; i++) least = Math.Min(least, OnThisThread(body));
            return least;
        }

        /// <summary>
        /// The bytes a window of code allocates on this thread, for tests that read <c>AllocCounter</c>.
        /// <paramref name="measureOnce"/> opens the window (<c>AllocCounter.TotalBytes()</c>), runs the code and answers
        /// <c>AllocCounter.Since</c>. In the editor the counter is the whole process's (Boehm's running total, every
        /// thread), so a window also reads whatever another thread allocated meanwhile. Lane B367 found what that is:
        /// Mono's finalizer thread, when a collection ends (about 1.3 KB for the editor's own finalizers; 4048 B for each
        /// 4000-byte array a finalizer allocates, measured in its review), and now and then the timer scheduler or a
        /// thread-pool worker. <c>MessageViewBareTests.AMessageLineIsTheSameInBothLooksThroughF7</c> failed that way
        /// (1440 B).
        /// <para>
        /// Up to <paramref name="attempts"/> windows are read, by <see cref="Judge"/>: a window that read 0 ends the
        /// asking; a window in which the per-thread sampler (<see cref="OnThisThread"/>) saw this thread allocate is the
        /// answer, as one window always was, and is not dropped because a later window was clean (a lazy path first used
        /// inside the window allocates once); a window with bytes and nothing on this thread is another thread's and
        /// does not count. The sampler missed no allocation of the test's thread in 75,000 measurements of the B367
        /// review (one object to fifteen arrays, after 72 MB of garbage in the frame, beside a thread allocating
        /// non-stop). A negative answer (the counter cannot be read) is passed on as it is.
        /// </para>
        /// </summary>
        public static long LeastBytes(Func<long> measureOnce, int attempts = 3) => Judge(() => OneWindow(measureOnce), attempts);

        /// <summary>
        /// One window: the counter's bytes (<paramref name="measureOnce"/> opens it, runs the code and answers
        /// <c>AllocCounter.Since</c>), and how many blocks the per-thread sampler counted on this thread meanwhile.
        /// The sampler's count is readable only once the recorder is disabled (measured in the B367 review).
        /// </summary>
        private static (long bytes, int mine) OneWindow(Func<long> measureOnce)
        {
            var recorder = Recorder.Get("GC.Alloc");
            recorder.enabled = false;
            recorder.FilterToCurrentThread();
            recorder.enabled = true;
            long bytes;
            int mine;
            try { bytes = measureOnce(); }
            finally
            {
                recorder.enabled = false;
                mine = recorder.sampleBlockCount;
                recorder.CollectFromAllThreads();
            }
            return (bytes, mine);
        }

        /// <summary>
        /// The rule behind <see cref="LeastBytes"/>, over <paramref name="attempts"/> windows read from
        /// <paramref name="nextWindow"/> (each: the counter's bytes, and the sampler's blocks on this thread), and one
        /// window more when this thread allocated in the last of them.
        /// <list type="bullet">
        /// <item><description>A window that read 0 ends the asking: nothing was allocated at all.</description></item>
        /// <item><description>A window in which this thread allocated is the answer (the least of two in a row): one
        /// window always failed a test for it, and a later clean window must not hide a lazy path first used inside
        /// the window.</description></item>
        /// <item><description>A window with bytes and nothing on this thread is another thread's: it does not
        /// count.</description></item>
        /// <item><description>The sampler lets one count of another thread's allocation through now and then while that
        /// thread allocates (lane R1: 3 in 4500; the B367 review: 5 in 20,000 beside a thread allocating non-stop, 0 in
        /// 20,000 in a quiet editor). So a single count is taken back when the window after it shows another thread's
        /// allocation with nothing of this thread's; followed by a clean window, or by more of this thread's, it
        /// stands.</description></item>
        /// </list>
        /// </summary>
        internal static long Judge(Func<(long bytes, int mine)> nextWindow, int attempts)
        {
            long pending = -1, others = 0;
            int pendingMine = 0, otherWindows = 0, windows = 0;
            for (int i = 0; i <= attempts; i++)
            {
                bool extra = i == attempts; // the one window after this thread's allocation in the last ordinary window
                if (extra && pending < 0) break;
                var (bytes, mine) = nextWindow();
                windows++;
                if (bytes < 0) return bytes;
                if (bytes == 0) break;
                if (mine == 0)
                {
                    others += bytes;
                    otherWindows++;
                    if (pending >= 0 && pendingMine <= 1)
                    {
                        TestContext.WriteLine("allocation window: " + pending + " B with a single count on this thread, then " + bytes
                            + " B with none: the sampler's stray count while another thread allocates; not counted");
                        pending = -1;
                    }
                    continue;
                }
                if (pending >= 0) return Math.Min(pending, bytes);
                pending = bytes;
                pendingMine = mine;
            }
            if (pending >= 0) return pending;
            if (otherWindows > 0)
                TestContext.WriteLine("allocation window: " + others + " B were allocated by other threads of the editor in "
                    + otherWindows + " of " + windows + " windows while this thread allocated nothing; not counted");
            return 0;
        }

        /// <summary>Runs <paramref name="body"/> once (the first call of a method may allocate), then requires it to allocate nothing.</summary>
        public static void None(string what, Action body)
        {
            body();
            Assert.That(Least(body), Is.EqualTo(0), what + ": allocations on this thread, each time it runs");
        }
    }

    public sealed class AllocationsTests
    {
        [Test]
        public void ItCountsTheBodysOwnAllocations()
        {
            object sink = null;
            Action ten = () => { for (int i = 0; i < 10; i++) sink = new byte[64]; };
            ten();
            Assert.That(Allocations.OnThisThread(ten), Is.EqualTo(10));
            Assert.That(Allocations.Least(ten), Is.EqualTo(10), "what a body allocates every time is not hidden by asking again");
            Assert.That(Allocations.Least(() => { }), Is.EqualTo(0));
            Assert.That(sink, Is.Not.Null);
        }

        [Test]
        public void AnAllocationOnlyTheFirstTimeIsNotTheBodysOwn()
        {
            // what Least is for: one stray count among the attempts (here the body's own, once) does not fail a test
            object sink = null;
            int runs = 0;
            Action once = () => { if (runs++ == 0) sink = new byte[64]; };
            Assert.That(Allocations.Least(once), Is.EqualTo(0));
            Assert.That(runs, Is.EqualTo(2), "it stops at the first measurement that reads 0");
            Assert.That(sink, Is.Not.Null);
        }

        [Test]
        public void LeastBytesCountsTheBodysOwnAllocation()
        {
            byte[] sink = null;
            long bytes = Allocations.LeastBytes(() =>
            {
                long before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                sink = new byte[65536];
                return FFXU.Runtime.Allocation.AllocCounter.Since(before);
            });
            GC.KeepAlive(sink);
            Assert.That(bytes, Is.GreaterThanOrEqualTo(65536), "a window that allocates is not answered 0, however often it is asked");
        }

        [Test]
        public void LeastBytesIsNotMovedByAnotherThreadsAllocations()
        {
            bool stop = false;
            long made = 0;
            object sink = null;
            var other = new Thread(() =>
            {
                while (!Volatile.Read(ref stop)) { sink = new byte[64]; made++; }
                GC.KeepAlive(sink);
            }) { IsBackground = true };
            other.Start();
            try
            {
                long raw = 0, answered = 0;
                const int windows = 50;
                for (int i = 0; i < windows; i++)
                {
                    int window = i;
                    answered += Allocations.LeastBytes(() =>
                    {
                        long before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                        long target = Volatile.Read(ref made) + 500;
                        while (Volatile.Read(ref made) < target) { }
                        long bytes = FFXU.Runtime.Allocation.AllocCounter.Since(before);
                        if (window == 0) raw = bytes;
                        return bytes;
                    });
                }
                Assert.That(raw, Is.GreaterThan(0), "the editor's counter does read the other thread's allocations inside a window");
                Assert.That(answered, Is.EqualTo(0), windows + " windows beside a thread that allocates all the while");
            }
            finally { Volatile.Write(ref stop, true); other.Join(); }
            Assert.That(made, Is.GreaterThan(1000));
        }

        [Test]
        public void AnotherThreadsAllocationsAreNotTheBodys()
        {
            bool stop = false;
            long made = 0;
            var other = new Thread(() =>
            {
                object o = null;
                while (!Volatile.Read(ref stop)) { o = new byte[256]; made++; if ((made & 1023) == 0) Thread.Yield(); }
                GC.KeepAlive(o);
            }) { IsBackground = true };
            other.Start();
            try
            {
                // let it get going, then measure a body that allocates nothing, many times
                while (Volatile.Read(ref made) < 1000) Thread.Yield();
                int seen = 0;
                Action nothing = () => { };
                for (int i = 0; i < 500; i++) seen += Allocations.Least(nothing);
                Assert.That(seen, Is.EqualTo(0), "500 answers beside a thread that allocates all the while");
            }
            finally { Volatile.Write(ref stop, true); other.Join(); }
            Assert.That(made, Is.GreaterThan(1000));
        }

        [Test]
        public void ALazyPathFirstUsedInsideTheWindowIsNotHiddenByTheNextWindow()
        {
            // The body allocates once, the first time it runs: a lazy path the warm-up did not cover. One window fails
            // a test for it, so the next windows being clean must not turn that into 0.
            byte[] sink = null;
            int runs = 0;
            long bytes = Allocations.LeastBytes(() =>
            {
                long before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                if (runs++ == 0) sink = new byte[80];
                return FFXU.Runtime.Allocation.AllocCounter.Since(before);
            });
            GC.KeepAlive(sink);
            Assert.That(bytes, Is.GreaterThan(0), "an allocation in the first window only is this thread's");
        }

        [Test]
        public void AnAllocationInTwoWindowsOfThreeIsNotAnsweredByTheCleanOne()
        {
            byte[] sink = null;
            int runs = 0;
            long bytes = Allocations.LeastBytes(() =>
            {
                long before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                if (runs++ != 1) sink = new byte[80]; // the first and the third window, not the second
                return FFXU.Runtime.Allocation.AllocCounter.Since(before);
            });
            GC.KeepAlive(sink);
            Assert.That(bytes, Is.GreaterThan(0), "a clean window between two that allocated is not the answer");
        }

        private static long JudgeOf(params (long bytes, int mine)[] windows)
        {
            int i = 0;
            return Allocations.Judge(() => windows[Math.Min(i++, windows.Length - 1)], 3);
        }

        [Test]
        public void TheRuleOnPaper()
        {
            // bytes of the whole process, and the sampler's blocks on this thread, window by window
            Assert.That(JudgeOf((0, 0)), Is.EqualTo(0), "a clean window");
            Assert.That(JudgeOf((1344, 0), (218624, 0), (60032, 0)), Is.EqualTo(0),
                "another thread's bytes in every window");
            Assert.That(JudgeOf((1344, 0), (0, 0)), Is.EqualTo(0), "another thread's, then a clean one");
            Assert.That(JudgeOf((1440, 15)), Is.EqualTo(1440), "this thread allocated: once is enough");
            Assert.That(JudgeOf((1440, 15), (0, 0)), Is.EqualTo(1440),
                "once, then a clean window: a lazy path first used inside the window");
            Assert.That(JudgeOf((65584, 1), (65584, 1)), Is.EqualTo(65584), "twice in a row: the least, as before");
            Assert.That(JudgeOf((60000, 1), (218624, 0)), Is.EqualTo(0),
                "a stray count: one count, and the next window shows another thread's bytes and none of this thread's");
            Assert.That(JudgeOf((218624, 0), (218624, 1), (218624, 0)), Is.EqualTo(0),
                "a stray count after a noisy window");
            Assert.That(JudgeOf((218624, 1), (0, 0)), Is.EqualTo(218624),
                "a single count followed by a clean window stands");
            Assert.That(JudgeOf((1440, 15), (218624, 0)), Is.EqualTo(1440), "fifteen counts are not a stray");
            Assert.That(JudgeOf((1344, 0), (1344, 0), (4096, 5)), Is.EqualTo(4096),
                "this thread allocated in the last window");
            Assert.That(JudgeOf((1344, 0), (1344, 0), (4096, 5), (0, 0)), Is.EqualTo(4096),
                "in the last window, then a clean one");
            Assert.That(JudgeOf((1344, 0), (1344, 0), (218624, 1), (218624, 0)), Is.EqualTo(0),
                "a stray count in the last window, judged by one more");
            Assert.That(JudgeOf((-1, 0)), Is.EqualTo(-1), "not measurable");
        }
    }

    /// <summary>
    /// Lane B367 review: a window of an EditMode test that must allocate nothing reads the counter through
    /// <see cref="Allocations.LeastBytes"/>. Read raw, the window is the whole editor's: a finalizer burst (1.3 KB or
    /// more, each time a collection ends) fails it now and then. Every raw read that is allowed is listed here, with why.
    /// </summary>
    public sealed class AllocationWindowsRuleTests
    {
        // file name -> raw reads allowed outside a LeastBytes window, and why
        private static readonly Dictionary<string, (int reads, string why)> Allowed =
            new Dictionary<string, (int, string)>
            {
                ["AllocCounterTests.cs"] = (3, "the counter's own tests: forced sources and a planted allocation"),
                ["BlitzTests.cs"] = (2, "an availability probe and a planted allocation"),
                ["BattlePopLingerTests.cs"] = (1, "a planted allocation beside a zero-allocation check"),
                ["WarpWaitTests.cs"] = (3, "two availability probes and one planted allocation"),
                ["AutoInputRunTests.cs"] = (1, "an availability probe before the windows"),
                ["CharacterPoseTests.cs"] = (1, "an availability probe before the windows"),
                ["IntroSkipHintTests.cs"] = (1, "an availability probe before the windows"),
                ["SubtitleScaleTests.cs"] = (1, "an availability probe before the windows"),
                ["StatusTintTests.cs"] = (1, "an availability probe before the windows"),
            };

        [Test]
        public void EveryZeroAllocationWindowGoesThroughLeastBytes()
        {
            string root = Path.Combine(Application.dataPath, "FFXU", "Tests", "EditMode");
            string needle = "AllocCounter." + "TotalBytes()";
            var raw = new SortedDictionary<string, List<int>>();
            int files = 0, windows = 0, reads = 0;
            foreach (string file in Directory.GetFiles(root, "*.cs"))
            {
                files++;
                string code = Strip(File.ReadAllText(file));
                // blocks on the way to the current position, innermost last; true for a LeastBytes window's lambda
                var blocks = new List<bool>();
                int inside = 0;
                for (int i = 0; i < code.Length; i++)
                {
                    char c = code[i];
                    if (c == '{')
                    {
                        int j = i - 1;
                        while (j >= 0 && char.IsWhiteSpace(code[j])) j--;
                        bool window = j >= 1 && code[j] == '>' && code[j - 1] == '=';
                        if (window)
                        {
                            int at = code.LastIndexOf("LeastBytes(", j);
                            window = at >= 0 && j - at < 200 && code.IndexOf(';', at, j - at) < 0;
                        }
                        blocks.Add(window);
                        if (window) { inside++; windows++; }
                    }
                    else if (c == '}' && blocks.Count > 0)
                    {
                        if (blocks[blocks.Count - 1]) inside--;
                        blocks.RemoveAt(blocks.Count - 1);
                    }
                    else if (c == 'A' && inside == 0 && string.CompareOrdinal(code, i, needle, 0, needle.Length) == 0)
                    {
                        reads++;
                        string name = Path.GetFileName(file);
                        if (!raw.TryGetValue(name, out List<int> lines)) raw[name] = lines = new List<int>();
                        int line = 1;
                        for (int k = 0; k < i; k++) if (code[k] == '\n') line++;
                        lines.Add(line);
                    }
                }
            }

            Assert.That(files, Is.GreaterThan(150), "the EditMode test sources were read");
            Assert.That(windows, Is.GreaterThan(30), "the LeastBytes windows were recognised");
            var problems = new List<string>();
            foreach (var pair in raw)
            {
                if (Allowed.TryGetValue(pair.Key, out var allowed) && allowed.reads == pair.Value.Count) continue;
                string why = Allowed.TryGetValue(pair.Key, out var a) ? a.why : "none";
                problems.Add(pair.Key + " reads the process-wide counter raw at line" + (pair.Value.Count == 1 ? " " : "s ")
                    + string.Join(", ", pair.Value) + " (allowed: " + why + ")");
            }
            foreach (var pair in Allowed)
                if (!raw.TryGetValue(pair.Key, out var lines) || lines.Count != pair.Value.reads)
                    problems.Add(pair.Key + ": the allow-list says " + pair.Value.reads + " raw read(s), found "
                        + (lines == null ? 0 : lines.Count) + "; update it");
            Assert.That(problems, Is.Empty,
                "a window that must allocate nothing goes through Allocations.LeastBytes: read raw, it is the whole editor's\n"
                + string.Join("\n", problems));
        }

        /// <summary>Comments and the contents of strings and characters blanked; line breaks kept.</summary>
        private static string Strip(string source)
        {
            var text = new StringBuilder(source.Length);
            int i = 0;
            while (i < source.Length)
            {
                char c = source[i];
                char d = i + 1 < source.Length ? source[i + 1] : '\0';
                if (c == '/' && d == '/')
                {
                    while (i < source.Length && source[i] != '\n') { text.Append(' '); i++; }
                }
                else if (c == '/' && d == '*')
                {
                    int end = source.IndexOf("*/", i + 2);
                    end = end < 0 ? source.Length : end + 2;
                    for (; i < end; i++) text.Append(source[i] == '\n' ? '\n' : ' ');
                }
                else if (c == '"')
                {
                    // the two characters before the quote say what kind of string opens here: @"..." or $"..."
                    string kind = source.Substring(Math.Max(0, i - 2), Math.Min(2, i));
                    bool verbatim = kind.IndexOf('@') >= 0;
                    bool interpolated = kind.IndexOf('$') >= 0;
                    int depth = 0; // holes of an interpolated string, where a quote may appear
                    text.Append(c);
                    for (i++; i < source.Length; i++)
                    {
                        char e = source[i];
                        if (verbatim)
                        {
                            if (e == '"' && i + 1 < source.Length && source[i + 1] == '"') { text.Append("  "); i++; continue; }
                            if (e == '"') { text.Append('"'); i++; break; }
                        }
                        else
                        {
                            if (e == '\\' && i + 1 < source.Length) { text.Append("  "); i++; continue; }
                            bool doubled = i + 1 < source.Length && source[i + 1] == e; // {{ and }} outside a hole
                            bool escaped = interpolated && depth == 0 && doubled && (e == '{' || e == '}');
                            if (escaped) { text.Append("  "); i++; continue; }
                            if (interpolated && e == '{') depth++;
                            if (interpolated && e == '}' && depth > 0) depth--;
                            if (e == '"' && depth == 0) { text.Append('"'); i++; break; }
                        }
                        text.Append(e == '\n' ? '\n' : ' ');
                    }
                    continue;
                }
                else if (c == '\'')
                {
                    text.Append(c);
                    for (i++; i < source.Length; i++)
                    {
                        char e = source[i];
                        text.Append(e == '\n' ? '\n' : (e == '\'' ? '\'' : ' '));
                        if (e == '\\' && i + 1 < source.Length) { i++; text.Append(' '); continue; }
                        i++;
                        break;
                    }
                    continue;
                }
                else { text.Append(c); i++; }
            }
            return text.ToString();
        }
    }
}
