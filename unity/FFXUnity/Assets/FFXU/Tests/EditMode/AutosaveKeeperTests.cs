using System;
using System.IO;
using System.Threading;
using FFXU.Runtime.Saves;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    public sealed class AutosaveKeeperTests
    {
        private string _root = "";
        private string Anywhere => Path.Combine(_root, "anywhere");
        private string Classic => Path.Combine(_root, "documents", "Square Enix", "FINAL FANTASY X&X-2 HD Remaster", "FINAL FANTASY X");

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "ffxu-keeper-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Anywhere);
            Directory.CreateDirectory(Classic);
        }

        [TearDown]
        public void TearDown() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

        private static byte[] Save(int seed) => TestSaves.Good(seed);

        private static void Write(string directory, byte[] bytes, int minute)
        {
            var path = Path.Combine(directory, "ffx_000");
            File.WriteAllBytes(path, bytes);
            File.SetLastWriteTimeUtc(path, new DateTime(2026, 12, 4, 4, minute, 0, DateTimeKind.Utc));
        }

        /// <summary>Ticks until the keeper's worker copy finishes (it reports through Copies).</summary>
        private static void Run(AutosaveKeeper keeper, bool classic, ref double now, double seconds)
        {
            for (double end = now + seconds; now < end; now += AutosaveKeeper.CheckSeconds)
            {
                keeper.Tick(classic, now);
                for (int i = 0; keeper.Copying && i < 200; i++) { Thread.Sleep(5); keeper.Tick(classic, now); }
            }
        }

        [Test]
        public void CopiesEachNewAutosaveOnceButNotTheOneAlreadyThere()
        {
            Write(Anywhere, Save(1), 0);
            var keeper = new AutosaveKeeper(new SaveLibrary(_root), _root) { Enabled = true };
            double now = 0;
            Run(keeper, false, ref now, 5);
            Assert.That(keeper.Copies, Is.Zero, "the autosave present when the option is turned on is the baseline");

            var second = Save(2);
            Write(Anywhere, second, 1);
            Run(keeper, false, ref now, 5);
            Assert.That(keeper.Copies, Is.EqualTo(1));
            Assert.That(File.ReadAllBytes(Path.Combine(Anywhere, "ffx_001")), Is.EqualTo(second));

            Run(keeper, false, ref now, 5);
            Assert.That(keeper.Copies, Is.EqualTo(1), "an unchanged autosave is not copied again");

            var third = Save(3);
            Write(Anywhere, third, 2);
            Run(keeper, false, ref now, 5);
            Assert.That(File.ReadAllBytes(Path.Combine(Anywhere, "ffx_002")), Is.EqualTo(third));
            Assert.That(Directory.GetFiles(Classic), Is.Empty, "books never mix");
        }

        [Test]
        public void OffCopiesNothingAndTheOptionIsRemembered()
        {
            var keeper = new AutosaveKeeper(new SaveLibrary(_root), _root);
            Assert.That(keeper.Enabled, Is.False, "off by default");
            double now = 0;
            Write(Classic, Save(4), 0);
            Run(keeper, true, ref now, 3);
            Write(Classic, Save(5), 1);
            Run(keeper, true, ref now, 3);
            Assert.That(keeper.Copies, Is.Zero);

            keeper.Enabled = true;
            Assert.That(new AutosaveKeeper(new SaveLibrary(_root), _root).Enabled, Is.True);
            keeper.Enabled = false;
            Assert.That(new AutosaveKeeper(new SaveLibrary(_root), _root).Enabled, Is.False);
        }

        [Test]
        public void ABookChangeTakesANewBaselineInsteadOfCopying()
        {
            Write(Anywhere, Save(6), 0);
            Write(Classic, Save(7), 0);
            var keeper = new AutosaveKeeper(new SaveLibrary(_root), _root) { Enabled = true };
            double now = 0;
            Run(keeper, false, ref now, 3);
            Run(keeper, true, ref now, 3);
            Assert.That(keeper.Copies, Is.Zero);
            var next = Save(8);
            Write(Classic, next, 1);
            Run(keeper, true, ref now, 3);
            Assert.That(File.ReadAllBytes(Path.Combine(Classic, "ffx_001")), Is.EqualTo(next));
            Assert.That(Directory.GetFiles(Anywhere), Has.Length.EqualTo(1));
        }

        [Test]
        public void AWriteStillChangingIsNotCopiedUntilItSettles()
        {
            Write(Anywhere, Save(9), 0);
            var keeper = new AutosaveKeeper(new SaveLibrary(_root), _root) { Enabled = true };
            double now = 0;
            Run(keeper, false, ref now, 2);
            // The file changes at every check: never settled, never copied.
            for (int minute = 1; minute < 8; minute++)
            {
                Write(Anywhere, Save(10 + minute), minute);
                keeper.Tick(false, now);
                now += AutosaveKeeper.CheckSeconds;
            }
            Assert.That(keeper.Copies, Is.Zero);
            Run(keeper, false, ref now, 3);
            Assert.That(keeper.Copies, Is.EqualTo(1));
        }

        /// <summary>The owner, 2026-12-06: two games on one save folder, both with the option on, copied every
        /// autosave twice. Two keepers (two libraries, as two processes have) copy one autosave write once.</summary>
        [Test]
        public void TwoKeepersOnOneFolderCopyEachAutosaveOnce()
        {
            Write(Anywhere, Save(20), 0);
            var first = new AutosaveKeeper(new SaveLibrary(_root), _root) { Enabled = true };
            var second = new AutosaveKeeper(new SaveLibrary(_root), _root);
            Assert.That(second.Enabled, Is.True, "the option is one file, shared by every game");
            double now = 0;
            RunBoth(first, second, ref now, 3);
            var next = Save(21);
            Write(Anywhere, next, 1);
            RunBoth(first, second, ref now, 5);
            Assert.That(first.Copies + second.Copies, Is.EqualTo(1), "one copy between the two games");
            Assert.That(first.Skipped + second.Skipped, Is.EqualTo(1), "the other game skipped it");
            Assert.That(Slots(), Is.EqualTo(new[] { "ffx_000", "ffx_001" }));
            Assert.That(File.ReadAllBytes(Path.Combine(Anywhere, "ffx_001")), Is.EqualTo(next));

            // the next write is copied once more, by whichever game gets there first
            Write(Anywhere, Save(22), 2);
            RunBoth(second, first, ref now, 5);
            Assert.That(first.Copies + second.Copies, Is.EqualTo(2));
            Assert.That(Slots(), Is.EqualTo(new[] { "ffx_000", "ffx_001", "ffx_002" }));
        }

        /// <summary>Both keepers copying at the same moment, on workers: still one copy, and no slot error.</summary>
        [Test]
        public void TwoKeepersCopyingAtOnceStillMakeOneCopy()
        {
            for (int round = 0; round < 10; round++)
            {
                Write(Anywhere, Save(30 + round), round);
                var a = new SaveLibrary(_root);
                var b = new SaveLibrary(_root);
                var both = new[]
                {
                    System.Threading.Tasks.Task.Run(() => a.CopyAutosaveOnce(false)),
                    System.Threading.Tasks.Task.Run(() => b.CopyAutosaveOnce(false)),
                };
                System.Threading.Tasks.Task.WaitAll(both);
                Assert.That(Array.FindAll(both, t => t.Result != null), Has.Length.EqualTo(1), $"round {round}: one copy");
            }
            Assert.That(Slots(), Has.Length.EqualTo(11), "the autosave and ten copies");
        }

        private void RunBoth(AutosaveKeeper one, AutosaveKeeper two, ref double now, double seconds)
        {
            for (double end = now + seconds; now < end; now += AutosaveKeeper.CheckSeconds)
            {
                one.Tick(false, now);
                two.Tick(false, now);
                for (int i = 0; (one.Copying || two.Copying) && i < 200; i++)
                {
                    Thread.Sleep(5);
                    one.Tick(false, now);
                    two.Tick(false, now);
                }
            }
        }

        private string[] Slots()
        {
            var names = Array.ConvertAll(Directory.GetFiles(Anywhere), Path.GetFileName);
            Array.Sort(names, StringComparer.Ordinal);
            return names;
        }

        /// <summary>A save written into the picked slot between the pick and the move (the slot 91 error, "The file
        /// '.../ffx_091' already exists"): the copy goes to the next free slot, and the other save is untouched.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void ASlotTakenBetweenThePickAndTheMoveSendsTheCopyToTheNextOne(bool withSidecars)
        {
            var auto = Save(40);
            Write(Anywhere, auto, 0);
            if (withSidecars)
            {
                File.WriteAllText(Path.Combine(Anywhere, "ffx_000.json"), "{\"version\":1,\"metadata\":\"auto\"}");
                File.WriteAllBytes(Path.Combine(Anywhere, "ffx_000.png"), new byte[] { 137, 80, 78, 71 });
            }
            File.WriteAllBytes(Path.Combine(Anywhere, "ffx_001"), Save(41));
            var other = Save(42);
            int picks = 0;
            try
            {
                SaveLibrary.StepForTest = step =>
                {
                    if (step != "slot picked" || picks++ != 0) return;
                    // another writer (the game's save menu, another game) takes slot 2 just now
                    File.WriteAllBytes(Path.Combine(Anywhere, "ffx_002"), other);
                    if (withSidecars) File.WriteAllText(Path.Combine(Anywhere, "ffx_002.json"), "{\"version\":1}");
                };
                var copy = new SaveLibrary(_root).CopyAutosave(false);
                Assert.That(copy.Id, Is.EqualTo("3"), "the next free slot");
            }
            finally { SaveLibrary.StepForTest = null; }
            Assert.That(picks, Is.EqualTo(2), "picked again after the clash");
            Assert.That(File.ReadAllBytes(Path.Combine(Anywhere, "ffx_002")), Is.EqualTo(other), "the other save stays");
            Assert.That(File.ReadAllBytes(Path.Combine(Anywhere, "ffx_003")), Is.EqualTo(auto));
            if (withSidecars)
            {
                Assert.That(File.ReadAllText(Path.Combine(Anywhere, "ffx_002.json")), Is.EqualTo("{\"version\":1}"));
                Assert.That(File.Exists(Path.Combine(Anywhere, "ffx_002.png")), Is.False, "nothing of ours left at 2");
                Assert.That(File.Exists(Path.Combine(Anywhere, "ffx_003.json")) && File.Exists(Path.Combine(Anywhere, "ffx_003.png")), Is.True);
            }
            Assert.That(Array.FindAll(Slots(), n => n.StartsWith(".", StringComparison.Ordinal)), Is.Empty, "no temporary file left");
        }

        [Test]
        public void TheSaveLockHoldsBetweenTwoOpensAndLetsGo()
        {
            using (var held = SaveLocks.TryTake(_root, "test"))
            {
                Assert.That(held, Is.Not.Null);
                Assert.That(SaveLocks.TryTake(_root, "test"), Is.Null, "a second open (as another process) is refused");
                Assert.That(SaveLocks.Take(_root, "test", TimeSpan.FromMilliseconds(50)), Is.Null, "and times out");
            }
            using var again = SaveLocks.TryTake(_root, "test");
            Assert.That(again, Is.Not.Null, "free once let go");
        }

        [Test]
        public void ASaveWaitingOnAnotherGamesLockGivesUpWithAMessage()
        {
            Write(Anywhere, Save(50), 0);
            var wait = SaveLibrary.LockWait;
            using var other = SaveLocks.TryTake(_root, SaveLibrary.LockName);
            try
            {
                SaveLibrary.LockWait = TimeSpan.FromMilliseconds(50);
                var e = Assert.Throws<IOException>(() => new SaveLibrary(_root).CopyAutosave(false));
                Assert.That(e!.Message, Does.Contain("Another FFXU game"));
            }
            finally { SaveLibrary.LockWait = wait; }
        }

        [Test]
        public void AMissingLocksFolderIsCreatedAndAReadOnlyLocksFolderDoesNotStallSaves()
        {
            string locks = Path.Combine(_root, SaveLocks.Folder);
            if (Directory.Exists(locks)) Directory.Delete(locks, true);
            using (var created = SaveLocks.Take(_root, "missing-test", TimeSpan.FromSeconds(1)))
            {
                Assert.That(created, Is.Not.Null);
                Assert.That(Directory.Exists(locks), Is.True, "missing locks folder is created on demand");
            }

            if (!System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Linux))
                return;
            // Make locks/ read-only (0555) so no new lock file or .kept record can be created there.
            Write(Anywhere, Save(51), 0);
            Chmod(locks, 0x16D /* 0555 */);
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                using var fallback = SaveLocks.Take(_root, "readonly-test", TimeSpan.FromSeconds(5));
                sw.Stop();
                Assert.That(fallback, Is.Not.Null, "read-only locks folder falls back instead of failing");
                Assert.That(sw.ElapsedMilliseconds, Is.LessThan(500), "must not spin for the 5 s lock timeout");

                var copy = new SaveLibrary(_root).CopyAutosaveOnce(false);
                Assert.That(copy, Is.Not.Null, "autosave copy still succeeds even when locks/ is read-only");
                Assert.That(File.Exists(Path.Combine(Anywhere, "ffx_001")), Is.True);
            }
            finally { Chmod(locks, 0x1ED /* 0755 */); }

            // Also verify when locks/ cannot be created at all (e.g. blocked by a regular file): no stall.
            string blockedRoot = Path.Combine(_root, "blocked");
            Directory.CreateDirectory(blockedRoot);
            File.WriteAllText(Path.Combine(blockedRoot, SaveLocks.Folder), "not a directory");
            var sw2 = System.Diagnostics.Stopwatch.StartNew();
            using var fallback2 = SaveLocks.Take(blockedRoot, "blocked-test", TimeSpan.FromSeconds(5));
            sw2.Stop();
            Assert.That(fallback2, Is.Not.Null);
            Assert.That(sw2.ElapsedMilliseconds, Is.LessThan(500), "uncreatable locks folder must not stall");
        }

        [System.Runtime.InteropServices.DllImport("libc.so.6", EntryPoint = "chmod")]
        private static extern int Chmod([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string path, uint mode);
    }
}
