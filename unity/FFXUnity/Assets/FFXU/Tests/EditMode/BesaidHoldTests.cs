using FFXU.Runtime;
using NUnit.Framework;

public sealed class BesaidHoldTests
{
    [TestCase(321, 4, true)]
    [TestCase(-1, 4, false)]
    [TestCase(-1, 0, true)]
    public void ExplicitCheckpointCanArmWhileModelsArePending(int target, int pending, bool expected)
    {
        Assert.That(BesaidTest.CanStartHold(target, pending), Is.EqualTo(expected));
    }
}
