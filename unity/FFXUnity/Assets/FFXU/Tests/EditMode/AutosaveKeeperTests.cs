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

        private static byte[] Save(int seed)
        {
            var bytes = new byte[SaveLibrary.SaveSize];
            new Random(seed).NextBytes(bytes);
            return bytes;
        }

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
    }
}
