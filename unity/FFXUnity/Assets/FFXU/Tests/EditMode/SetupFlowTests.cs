#nullable enable
using FFXU.Runtime.Setup;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class SetupFlowTests
    {
        [Test]
        public void ChangeFolderCanCancelEvenWhenTheHostHasAnError()
        {
            Assert.That(SetupFlow.ChangeFolderCanCancel(true, "the game did not start"), Is.True,
                "an error must not hide Cancel or leave Esc unbound");
            Assert.That(SetupFlow.ChangeFolderCanCancel(true, ""), Is.True);
            Assert.That(SetupFlow.ChangeFolderCanCancel(false, ""), Is.False, "first-run has no running game to return to");
            Assert.That(SetupFlow.ChangeFolderCanCancel(false, "the game did not start"), Is.False);
        }
    }
}
