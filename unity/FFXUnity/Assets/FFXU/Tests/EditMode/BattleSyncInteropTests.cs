using System.Runtime.InteropServices;
using FFXU.Interop;
using NUnit.Framework;

namespace FFXU.Tests
{
    // Lane B603 (mp-battle-tap): the battle tap's structs are the native ones (battle_sync.rs asserts the same sizes).
    public sealed class BattleSyncInteropTests
    {
        [Test]
        public void TheStructsHaveTheNativeSizes()
        {
            Assert.That(Marshal.SizeOf<FfxGame.BattleSyncStart>(), Is.EqualTo(324));
            Assert.That(Marshal.SizeOf<FfxGame.BattleSyncState>(), Is.EqualTo(28));
            Assert.That(Marshal.SizeOf<FfxGame.BattleSyncEvent>(), Is.EqualTo(40));
            Assert.That(Marshal.SizeOf<FfxGame.BattleSyncCommand>(), Is.EqualTo(104)); // lane B606
        }
    }
}
