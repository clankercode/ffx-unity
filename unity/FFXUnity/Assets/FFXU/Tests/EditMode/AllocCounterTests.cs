#nullable enable
using FFXU.Runtime.Allocation;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    /// <summary>Lane B133: the shared counter's build source and its honest "not measurable" path.</summary>
    public sealed class AllocCounterTests
    {
        [TearDown]
        public void TearDown() => AllocCounter.ResetSourceForTest();

        [Test]
        public void UnavailableSource_SaysSoAndNeverReturnsZero()
        {
            AllocCounter.ForceSourceForTest(AllocSource.Unavailable);

            Assert.That(AllocCounter.Available, Is.False);
            Assert.That(AllocCounter.SourceName, Is.EqualTo("none"));
            Assert.That(AllocCounter.TotalBytes(), Is.EqualTo(-1));
            Assert.That(AllocCounter.Since(0), Is.EqualTo(-1));
            Assert.That(AllocCounter.Since(1234), Is.EqualTo(-1));
            Assert.That(AllocCounter.Since(-1), Is.EqualTo(-1));
            Assert.That(AllocCounter.FormatBytes(-1), Is.EqualTo("n/a"));
            Assert.That(AllocCounter.NotMeasurable, Does.Contain("not measurable in this build"));
        }

        [Test]
        public void EditorSource_MeasuresAPlantedAllocation()
        {
            // The editor's detected source (Boehm on Linux; the managed call only where it really counts).
            AllocCounter.ResetSourceForTest();
            Assert.That(AllocCounter.Available, Is.True, "the editor has a working allocation source");
            long before = AllocCounter.TotalBytes();
            Assert.That(before, Is.GreaterThanOrEqualTo(0));

            var block = new byte[AllocCounterSelfTest.Planted];
            for (int i = 0; i < block.Length; i += 4096) block[i] = 1;
            long measured = AllocCounter.Since(before);
            System.GC.KeepAlive(block);

            Assert.That(measured, Is.GreaterThanOrEqualTo((long)(AllocCounterSelfTest.Planted * 0.95)));
            Assert.That(measured, Is.LessThanOrEqualTo((long)(AllocCounterSelfTest.Planted * 1.05)));
        }

        [Test]
        public void Since_RejectsABackwardsCounter()
        {
            AllocCounter.ForceSourceForTest(AllocSource.ManagedThread);
            long now = AllocCounter.TotalBytes();
            Assert.That(AllocCounter.Since(now + 1024 * 1024), Is.EqualTo(-1));
        }
    }
}