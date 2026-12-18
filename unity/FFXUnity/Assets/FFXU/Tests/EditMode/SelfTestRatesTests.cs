// FFXU (lane B467, selftest-rates): the rates line of a failing check, and when it is written.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using FFXU.Runtime;
using FFXU.Runtime.Media;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace FFXU.Tests.EditMode
{
    public sealed class SelfTestRatesTests
    {
        private const string Prefix = "ffx selftest rates: ";

        // The meter is the process's one shared static here: every test starts without readings and leaves none.
        [SetUp]
        public void Clean() => SelfTestRates.ResetForTests();

        [TearDown]
        public void Restore() => SelfTestRates.ResetForTests();

        // ---- the line for given readings ----

        [Test]
        public void TheLineNamesTheRecentRatesAndTheWholeRun()
        {
            var meter = new RateMeter();
            long frames = 3;
            long updates = 0;
            meter.Start(100.0, frames, updates); // the player's clock began before the check did
            for (int second = 1; second <= 20; second++)
            {
                frames += 60;
                updates += 30;
                meter.Sample(100.0 + second, frames, updates);
            }
            // Then the box gets busy: 13 frames and 14 updates in ten seconds (the B456 review's ~1.3 fps).
            int[] slowFrames = { 1, 1, 2, 1, 1, 2, 1, 1, 2, 1 };
            int[] slowUpdates = { 1, 2, 1, 1, 2, 1, 2, 1, 2, 1 };
            for (int second = 0; second < slowFrames.Length; second++)
            {
                frames += slowFrames[second];
                updates += slowUpdates[second];
                meter.Sample(120.0 + second + 1, frames, updates);
            }

            string line = meter.Line(130.0, frames, updates);

            Assert.That(line, Is.EqualTo(Prefix
                + "updates/s 1.4, fps 1.3, over the last 10.0 s (and since start: updates/s 20.5, fps 40.4 over 30.0 s)"));
        }

        [Test]
        public void AShortRunMeasuresWhatItHas()
        {
            var meter = new RateMeter();
            meter.Start(0, 0, 0);
            meter.Sample(1.0, 40, 20);
            meter.Sample(2.0, 80, 40);

            Assert.That(meter.Line(2.5, 95, 47), Is.EqualTo(Prefix
                + "updates/s 18.8, fps 38.0, over the last 2.5 s (and since start: updates/s 18.8, fps 38.0 over 2.5 s)"),
                "under ten seconds old, the recent window is the whole run, and the line says how long that is");
        }

        [Test]
        public void ARunThatEndsInItsFirstSecondNamesThatSecond()
        {
            var meter = new RateMeter();
            meter.Start(5.25, 10, 0);

            Assert.That(meter.Line(5.75, 28, 3), Is.EqualTo(Prefix
                + "updates/s 6.0, fps 36.0, over the last 0.5 s (and since start: updates/s 6.0, fps 36.0 over 0.5 s)"),
                "no reading but the first: the line still says over how long it measured");
        }

        [Test]
        public void WithoutReadingsTheLineSaysSo()
        {
            Assert.That(SelfTestRates.FailingLine(12.0, 300, 150),
                Is.EqualTo(Prefix + "not measured (this run kept no readings)"));
        }

        [Test]
        public void TheLineKeepsItsDecimalPointWhateverTheCulture()
        {
            CultureInfo culture = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");

                Assert.That(SelfTestRates.Text(new RateMeter.Rates(10.2, 1.466, 1.3), new RateMeter.Rates(30.0, 20.466, 40.433)),
                    Is.EqualTo("updates/s 1.5, fps 1.3, over the last 10.2 s (and since start: updates/s 20.5, fps 40.4 over 30.0 s)"));
            }
            finally { Thread.CurrentThread.CurrentCulture = culture; }
        }

        // ---- the readings ----

        [Test]
        public void ReadingsAreTakenOnceASecondAtMost()
        {
            var meter = new RateMeter();
            Assert.That(meter.Sample(0.5, 1, 0), Is.False, "nothing runs before the meter starts");

            meter.Start(10.0, 0, 0);
            Assert.That(meter.Count, Is.EqualTo(1), "the start is the first reading");
            Assert.That(meter.Sample(10.5, 30, 15), Is.False);
            Assert.That(meter.Sample(10.999, 59, 29), Is.False);
            Assert.That(meter.Count, Is.EqualTo(1));
            Assert.That(meter.Sample(11.0, 60, 30), Is.True);
            Assert.That(meter.Count, Is.EqualTo(2));
        }

        [Test]
        public void TenSecondsOfReadingsStayWithinReach()
        {
            var meter = new RateMeter();
            meter.Start(0, 0, 0);
            long frames = 0, updates = 0;
            double now = 0;
            for (int step = 0; step < 960; step++) // four minutes at 60 fps, a reading whenever the meter takes one
            {
                now += 0.25;
                frames += 15;
                updates += 7;
                meter.Sample(now, frames, updates);
                if (now < 10.0) continue;

                RateMeter.Rates recent = meter.Recent(now, frames, updates);

                Assert.That(recent.Seconds, Is.GreaterThanOrEqualTo(RateMeter.Window).And.LessThan(RateMeter.Window + 1.0), $"at {now}");
                Assert.That(recent.FramesPerSecond, Is.EqualTo(60.0).Within(1e-6), $"at {now}");
                Assert.That(recent.UpdatesPerSecond, Is.EqualTo(28.0).Within(1e-6), $"at {now}");
            }
        }

        [Test]
        public void AGameUpdateNumberThatBeginsAgainIsNoNegativeRate()
        {
            var meter = new RateMeter();
            meter.Start(0, 0, 900); // the check began when the game had run 900 updates
            meter.Sample(1.0, 60, 930);
            meter.Sample(2.0, 120, 5); // a load: the game's update number began again

            RateMeter.Rates whole = meter.SinceStart(3.0, 180, 20);

            Assert.That(whole.UpdatesPerSecond, Is.EqualTo(50.0 / 3.0).Within(1e-9), "30 before the load, 20 after it");
            Assert.That(meter.Recent(3.0, 180, 20).UpdatesPerSecond, Is.GreaterThanOrEqualTo(0));
        }

        [Test]
        public void ALoadBetweenTwoReadingsIsNoNegativeRateEither()
        {
            var meter = new RateMeter();
            meter.Start(0, 0, 900);
            meter.Sample(1.0, 60, 930);

            RateMeter.Rates whole = meter.SinceStart(2.0, 120, 25); // the number began again inside the last second

            Assert.That(whole.UpdatesPerSecond, Is.EqualTo(27.5).Within(1e-9), "what the counters did: 30, then 25");
        }

        // ---- when the line is written ----

        [Test]
        public void AFailingRunLogsOneLineThatIsNoVerdict()
        {
            SelfTestRates.Start(0, 0, 0);
            SelfTestRates.Sample(1.0, 40, 20);
            SelfTestRates.Sample(2.0, 80, 40);
            var lines = new List<string>();
            Application.LogCallback onLog = (message, stack, type) => lines.Add(message);
            Application.logMessageReceived += onLog;
            try
            {
                SelfTestRates.LogFailingRun(2.5, 95, 47);
                SelfTestRates.LogFailingRun(3.0, 110, 55); // a second failing quit (a fallback's) does not repeat it
            }
            finally { Application.logMessageReceived -= onLog; }

            string[] ours = lines.FindAll(line => line.StartsWith(Prefix, StringComparison.Ordinal)).ToArray();
            Assert.That(ours, Has.Length.EqualTo(1));
            Assert.That(ours[0], Is.EqualTo(Prefix
                + "updates/s 18.8, fps 38.0, over the last 2.5 s (and since start: updates/s 18.8, fps 38.0 over 2.5 s)"));
            Assert.That(ours[0].StartsWith("ffx selftest: ", StringComparison.Ordinal), Is.False,
                "the release and sweep tools grep `ffx selftest: ` for PASS and FAIL verdicts");
            Assert.That(MovieView.IsFailVerdict(ours[0]), Is.False, "the line is information, not a verdict");
        }

        [Test]
        public void OnlyACheckKeepsReadings()
        {
            Assert.That(SelfTestRates.IsCheckRun(new[] { "--selftest" }), Is.True);
            Assert.That(SelfTestRates.IsCheckRun(new[] { "--selftest-cutscene-skip", "--devsave=72" }), Is.True);
            Assert.That(SelfTestRates.IsCheckRun(new[] { "--selftest-firstrun" }), Is.True,
                "the one self-test that drives the real setup flow");
            Assert.That(SelfTestRates.IsCheckRun(new[] { "--bench-log=bench.log" }), Is.True);
            Assert.That(SelfTestRates.IsCheckRun(new[] { "--shot=shot.png" }), Is.True);
            Assert.That(SelfTestRates.IsCheckRun(Array.Empty<string>()), Is.False, "a player's own launch measures nothing");
            Assert.That(SelfTestRates.IsCheckRun(new[] { "--look=classic", "--language=en" }), Is.False);
        }

        // ---- the review (lane B467 review): checks that start with a flag of their own, and the meter's edges ----

        [Test]
        public void ChecksThatStartWithAFlagOfTheirOwnKeepReadingsToo()
        {
            // Checks that end the player themselves (through SelfTestExit.Quit) but are not in Boot.SelfEndingFlags: before the
            // review each of these kept no readings, and a failing run said "not measured".
            foreach (string check in new[]
            {
                "--look-test", "--fx-sandbox", "--screen-bench=5", "--setup-sea-stills=out", "--look-bench=out",
                "--farplane-probe=out", "--falling-water-probe=out", "--shadow", "--loading-check=out",
            })
                Assert.That(SelfTestRates.IsCheckRun(new[] { "--devsave=7", check }), Is.True, check);

            // Not a check: a player's launch with a tool flag, a probe that only watches, a value only a check reads.
            foreach (string arg in new[] { "--no-game", "--look=classic", "--underwater-probe", "--fps-cap=2", "--assume-focus" })
                Assert.That(SelfTestRates.IsCheckRun(new[] { arg }), Is.False, arg);
        }

        [Test]
        public void AFlagThatOnlyBeginsWithAProbeSNameIsNoCheck()
        {
            // The player reads a flag as itself alone (GameSettings.Flag) or with a value (GameSettings.Arg), and so a
            // check of its own is started that way. `--shadow` starts the shadow harness; a developer may give an ordinary
            // run `--shadows-keep-cards` to compare shadow settings, and the shadow self-test (`--selftest-shadows`)
            // reads `--shadow-cost`. The review's first rule matched by prefix and took all of those for the harness.
            foreach (string arg in new[]
            {
                "--shadows-keep-cards", "--shadows-sun=0,1,0", "--shadows-batch", "--shadows-hair-casts", "--shadow-cost=1",
                "--shadow-walk=2", "--shadow-strict", "--falling-water-probe-trace=1",
            })
                Assert.That(SelfTestRates.IsCheckRun(new[] { "--devsave=7", arg }), Is.False, arg);

            // The checks themselves: alone or with a value.
            foreach (string check in new[]
            {
                "--shadow", "--shadow=1", "--selftest-firstrun", "--selftest-firstrun=1", "--loading-check", "--loading-check=out",
                "--farplane-probe", "--farplane-probe=out", "--falling-water-probe", "--falling-water-probe=out",
            })
                Assert.That(SelfTestRates.IsCheckRun(new[] { "--devsave=7", check }), Is.True, check);
        }

        private static readonly Regex QuitCall = new(@"\bSelfTestExit\s*\.\s*Quit\s*\(", RegexOptions.Compiled);
        private static readonly Regex ClassDeclared = new(@"\bclass\s+([A-Za-z_]\w*)", RegexOptions.Compiled);
        private static readonly Regex ComponentAdded = new(@"\bAddComponent\s*<\s*([A-Za-z_]\w*)\s*>", RegexOptions.Compiled);
        private static readonly Regex SettingRead = new(
            @"\bGameSettings\s*\.\s*(?:Flag|Arg|Int|Float)\s*\(\s*(?:""([^""]+)""|([A-Za-z_]\w*))\s*\)", RegexOptions.Compiled);
        private static readonly Regex ConstString = new(@"\bconst\s+string\s+([A-Za-z_]\w*)\s*=\s*""([^""]*)""", RegexOptions.Compiled);

        // The command-line flags one file reads (a const name stands for its string).
        private static List<string> FlagsRead(string code)
        {
            var consts = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Match m in ConstString.Matches(code)) consts[m.Groups[1].Value] = m.Groups[2].Value;
            var flags = new List<string>();
            foreach (Match m in SettingRead.Matches(code))
                flags.Add(m.Groups[1].Success ? m.Groups[1].Value
                    : consts.TryGetValue(m.Groups[2].Value, out string? value) ? value : m.Groups[2].Value);
            return flags;
        }

        // The [RuntimeInitializeOnLoadMethod] methods of one file: their line and their body (to the semicolon, when expression-bodied).
        private static IEnumerable<(int Line, string Body)> StartUpHooks(string code)
        {
            int at = 0;
            while ((at = code.IndexOf("RuntimeInitializeOnLoadMethod", at, StringComparison.Ordinal)) >= 0)
            {
                int line = 1;
                for (int i = 0; i < at; i++) if (code[i] == '\n') line++;
                int open = code.IndexOf('{', at), semi = code.IndexOf(';', at);
                if (open < 0 && semi < 0) yield break;
                int end;
                // Expression-bodied (to the semicolon) when no brace follows at all, or the semicolon comes first: the last
                // hook in AirshipMapNames.cs has no '{' after it, and open = -1 used to index code[-1].
                if (semi >= 0 && (open < 0 || semi < open)) end = semi;
                else
                {
                    int depth = 0;
                    for (end = open; end < code.Length; end++)
                    {
                        if (code[end] == '{') depth++;
                        else if (code[end] == '}' && --depth == 0) break;
                    }
                }
                yield return (line, code.Substring(at, end - at + 1));
                at = end + 1;
            }
        }

        [Test]
        public void EveryCheckAStartUpHookStartsIsMeasured()
        {
            // A check is started by a start-up hook that adds its component, and ends through SelfTestExit.Quit, so its file (or the
            // file of the component added) says that call. Its failing run must have readings, so the meter must know the flag that
            // started it (SelfTestRates.IsCheckRun). On the lane's rule as delivered, five of these hooks read no flag the
            // meter knew: a failing run of each said "not measured".
            string runtimeRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU", "Runtime"));
            var codes = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string file in Directory.GetFiles(runtimeRoot, "*.cs", SearchOption.AllDirectories))
                codes[Path.GetRelativePath(runtimeRoot, file).Replace('\\', '/')] = File.ReadAllText(file);
            var quitting = new HashSet<string>(StringComparer.Ordinal); // the files that end through SelfTestExit.Quit
            var home = new Dictionary<string, string>(StringComparer.Ordinal); // a class declared in one of them -> that file
            foreach (var pair in codes)
            {
                if (!QuitCall.IsMatch(pair.Value)) continue;
                quitting.Add(pair.Key);
                foreach (Match m in ClassDeclared.Matches(pair.Value)) home[m.Groups[1].Value] = pair.Key;
            }

            var unmeasured = new List<string>();
            int hooks = 0;
            foreach (var pair in codes)
            {
                foreach (var hook in StartUpHooks(pair.Value))
                {
                    Match[] added = ComponentAdded.Matches(hook.Body).Cast<Match>().ToArray();
                    if (added.Length == 0) continue;
                    bool quits = quitting.Contains(pair.Key);
                    var files = new List<string> { pair.Key };
                    foreach (Match m in added)
                        if (home.TryGetValue(m.Groups[1].Value, out string? declared) && !files.Contains(declared)) { files.Add(declared); quits = true; }
                    if (!quits) continue;
                    hooks++;
                    var flags = FlagsRead(hook.Body);
                    foreach (string file in files) flags.AddRange(FlagsRead(codes[file]));
                    bool known = flags.Any(flag => SelfTestRates.IsCheckRun(new[] { "--" + flag }) || SelfTestRates.IsCheckRun(new[] { "--" + flag + "=1" }));
                    if (!known)
                        unmeasured.Add($"{pair.Key}:{hook.Line} adds {string.Join(", ", added.Select(m => m.Groups[1].Value))}; flags read: {string.Join(", ", flags)}");
                }
            }

            Assert.That(hooks, Is.GreaterThan(150), "start-up hooks that start something that can end through SelfTestExit.Quit (the scan saw them)");
            Assert.That(unmeasured, Is.Empty,
                "a check the meter does not know: its failing run says \"not measured\". Add its flag to SelfTestRates.IsCheckRun:\n  "
                + string.Join("\n  ", unmeasured));
        }

        [Test]
        public void AClockThatGoesBackwardsKeepsNothingAndNamesNoNegativeRate()
        {
            var meter = new RateMeter();
            meter.Start(100.0, 1000, 500);
            Assert.That(meter.Sample(99.0, 990, 495), Is.False, "a reading before the last one is not kept");
            Assert.That(meter.Sample(100.5, 1030, 515), Is.False, "nor one less than a second after it");
            Assert.That(meter.Count, Is.EqualTo(1));
            Assert.That(meter.Sample(101.0, 1060, 530), Is.True);

            // Asked at a time before its readings: nothing was measured over nothing, not a negative rate.
            Assert.That(meter.Line(98.0, 980, 490), Is.EqualTo(Prefix
                + "updates/s 0.0, fps 0.0, over the last 0.0 s (and since start: updates/s 0.0, fps 0.0 over 0.0 s)"));
        }

        [Test]
        public void APausedGameShowsItsFramesAndNoUpdates()
        {
            var meter = new RateMeter();
            meter.Start(0, 0, 900);
            meter.Sample(1.0, 60, 900); // paused: the game stands still while the player draws on
            meter.Sample(2.0, 120, 900);
            meter.Sample(3.0, 180, 900);

            Assert.That(meter.Line(3.5, 210, 900), Is.EqualTo(Prefix
                + "updates/s 0.0, fps 60.0, over the last 3.5 s (and since start: updates/s 0.0, fps 60.0 over 3.5 s)"),
                "real time keeps the readings coming under Time.timeScale 0, and the line tells a pause (frames, no updates) from a stall");
        }

        [Test]
        public void OddReadingsThrowNothing()
        {
            var meter = new RateMeter();
            meter.Start(double.NaN, 0, 0);
            Assert.That(meter.Sample(double.NaN, 1, 1), Is.False);
            Assert.That(meter.Line(double.NaN, 1, 1), Is.EqualTo(Prefix
                + "updates/s 0.0, fps 0.0, over the last 0.0 s (and since start: updates/s 0.0, fps 0.0 over 0.0 s)"));

            meter.Start(0, long.MinValue, long.MinValue);
            Assert.That(meter.Sample(1.0, long.MaxValue, long.MaxValue), Is.True);
            string? line = null;
            Assert.DoesNotThrow(() => line = meter.Line(2.0, long.MinValue, long.MinValue), "counts past their range");
            Assert.DoesNotThrow(() => line = meter.Line(double.PositiveInfinity, long.MaxValue, 0), "a time past all reading");
            Assert.That(line, Does.StartWith(Prefix), "the meter still answers after all that");
        }

        [Test]
        public void ASampleAndItsQueriesAllocateNothing()
        {
            var meter = new RateMeter();
            meter.Start(0, 0, 0);
            long updates = 0;
            Allocations.None("the rates meter: a sample and its two queries", () =>
            {
                for (int second = 1; second <= 40; second++) // three turns of the ring
                {
                    updates += 30;
                    meter.Sample(second, second * 60L, updates);
                }
                meter.Recent(40.5, 2500, updates);
                meter.SinceStart(40.5, 2500, updates);
            });
        }

        // The review's experiment (EditMode): an exception thrown by an Application.logMessageReceived handler does not come
        // out of Debug.Log, so a handler that cannot read the line cannot keep SelfTestExit.Quit from quitting. This holds it.
        [Test]
        public void AHostileLogHandlerDoesNotKeepTheFailingLineFromBeingWritten()
        {
            SelfTestRates.Start(0, 0, 0);
            Application.LogCallback bomb = (message, stack, type) =>
            {
                if (message.StartsWith("ffx selftest rates", StringComparison.Ordinal))
                    throw new InvalidOperationException("a log handler that cannot read the line");
            };
            Application.logMessageReceived += bomb;
#pragma warning disable CS0618
            LogAssert.ignoreFailingMessages = true;
#pragma warning restore CS0618
            try { Assert.DoesNotThrow(() => SelfTestRates.LogFailingRun()); }
            finally
            {
                Application.logMessageReceived -= bomb;
#pragma warning disable CS0618
                LogAssert.ignoreFailingMessages = false;
#pragma warning restore CS0618
            }
        }
    }
}
