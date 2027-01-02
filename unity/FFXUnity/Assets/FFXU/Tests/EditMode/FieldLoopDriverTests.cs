// FFXU (lane audit-fix-mp-lua): the field auto-run driver idles the moment a shared battle is armed,
// rather than steering one more frame until the Lua autobattle_suspended event clears the loop.
using FFXU.Modding;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    public sealed class FieldLoopDriverTests
    {
        [Test]
        public void ASharedBattleHoldsTheFeetBeforeTheLuaEvent()
        {
            Assert.That(FieldLoopDriver.SharedBattleHoldsTheFeet(true), Is.True, "armed: idle, do not write a stick");
            Assert.That(FieldLoopDriver.SharedBattleHoldsTheFeet(false), Is.False, "not armed: the loop may steer");
        }
    }
}
