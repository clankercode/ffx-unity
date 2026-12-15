#nullable enable
using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Saves;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// Lane B378 (tick-closures): <c>AutosaveKeeper.Tick</c> is called every frame while autosave copying is on
    /// (<c>Ui</c> asks for it, <see cref="AutosaveKeeper.Wants"/>). Its lambda for the worker took the call's book with
    /// it (<c>classic</c>, a parameter), and C# makes a method's closures on entering the method: every call allocated
    /// for work that starts when a new autosave has settled, a few times a minute at most. These hold the ways a call
    /// takes again and again to 0 B, read through the player's own allocation counter.
    /// </summary>
    public sealed class AutosaveKeeperTickTests
    {
        /// <summary>The calls one window holds: a small object a call is many for the counter to count at once.</summary>
        private const int Calls = 4096;
        /// <summary>Between two of the keeper's checks (<see cref="AutosaveKeeper.CheckSeconds"/>): no check is due.</summary>
        private const double BetweenChecks = AutosaveKeeper.CheckSeconds / 2;

        private string _root = "";
        private string Anywhere => Path.Combine(_root, "anywhere");

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "ffxu-keeper-tick-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Anywhere);
        }

        [TearDown]
        public void TearDown() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

        /// <summary>A keeper with copying on that has taken the autosave there as its book's baseline: nothing to copy
        /// until the game writes a new one.</summary>
        private AutosaveKeeper Settled()
        {
            File.WriteAllBytes(Path.Combine(Anywhere, "ffx_000"), TestSaves.Good(1));
            var keeper = new AutosaveKeeper(new SaveLibrary(_root), _root) { Enabled = true };
            keeper.Tick(false, 0); // the first check takes the autosave as the baseline
            return keeper;
        }

        /// <summary>
        /// The least bytes of the counter's windows, each of <see cref="Calls"/> calls of <see cref="AutosaveKeeper.Tick"/>
        /// at <see cref="BetweenChecks"/>. The first call is run outside the windows: a first use inside the method may
        /// allocate once.
        /// </summary>
        private static long BytesOf(AutosaveKeeper keeper)
        {
            keeper.Tick(false, BetweenChecks);
            return Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < Calls; i++) keeper.Tick(false, BetweenChecks);
                return AllocCounter.Since(before);
            });
        }

        [Test]
        public void TheWindowCountsASmallObjectACall()
        {
            if (!AllocCounter.Available) Assert.Ignore("this editor has no allocation counter");
            object? kept = null;
            long bytes = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < Calls; i++) kept = new object();
                return AllocCounter.Since(before);
            });
            GC.KeepAlive(kept);
            Assert.That(bytes, Is.GreaterThan(0), "one small object a call is seen, so the zeros below are the code's");
        }

        [TestCase(false)] // enabled, the book known, no check due: the call the keeper gets on all but two frames of every second
        [TestCase(true)] // a copy is on its way on the worker: the frames from its start to its end
        public void ACallWithNothingToCopyAllocatesNothing(bool copying)
        {
            if (!AllocCounter.Available) Assert.Ignore("this editor has no allocation counter");
            var keeper = Settled();
            if (copying)
            {
                // a copy that never answers: no worker runs, and the call takes the way it takes while one is in flight
                typeof(AutosaveKeeper).GetField("_copy", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(keeper,
                    new TaskCompletionSource<SaveEntry?>().Task);
            }
            Assert.That(BytesOf(keeper), Is.EqualTo(0L), "Tick " + (copying ? "while a copy is in flight" : "between checks"));
        }
    }
}
