#nullable enable
using System;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// Lane B501: every map self-test flag must be in the install list MapView.Awake consults
    /// (<see cref="FFXU.Runtime.RoomMap.MapSelfTest.CheckArgs"/>). Before this, <c>--map-fog-walls</c> ran no check
    /// at all: MapSelfTest never installed, and the player sat out its whole deadline with no FAIL line. The startup
    /// guard (<see cref="FFXU.Runtime.RoomMap.MapSelfTest.UnknownArgError"/>) keeps any new <c>--map-</c> flag from
    /// doing the same: an unregistered flag, or a modifier with no check to attach to, fails fast instead.
    /// </summary>
    public sealed class MapSelfTestArgsTests
    {
        [TestCase("map-shots"), TestCase("map-bench"), TestCase("map-chest-check"), TestCase("map-primer-check")]
        [TestCase("map-fog-check"), TestCase("map-fog-clip"), TestCase("map-fog-walls")]
        public void EveryCheckFlagInstallsTheSelfTest(string flag) => Assert.That(
            Array.IndexOf(FFXU.Runtime.RoomMap.MapSelfTest.CheckArgs, flag), Is.GreaterThanOrEqualTo(0),
            flag + " is missing from MapSelfTest.CheckArgs: Awake would never install MapSelfTest and the run would wait silently");

        [Test]
        public void RegisteredFlagsAndMinimapOverridesPassTheGuard() => Assert.That(
            FFXU.Runtime.RoomMap.MapSelfTest.UnknownArgError(
                new[] { "--map-fog-walls=x", "--map-jump=0xcb,1", "--map-settle=4", "--minimap=on", "--minimap-fog=off", "--shot=x", "-batchmode" }),
            Is.Null);

        [TestCase("--map-fog-walls2=x")]
        [TestCase("--map-fog-wal")]
        [TestCase("--map-jump=0xcb,1")]
        public void TheGuardRefusesUnknownOrUninstalledFlags(string arg)
        {
            // an unknown --map- flag is refused...
            if (Array.IndexOf(FFXU.Runtime.RoomMap.MapSelfTest.CheckArgs, arg.TrimStart('-').Split('=')[0]) < 0 &&
                Array.IndexOf(FFXU.Runtime.RoomMap.MapSelfTest.ModifierArgs, arg.TrimStart('-').Split('=')[0]) < 0)
                Assert.That(FFXU.Runtime.RoomMap.MapSelfTest.UnknownArgError(new[] { arg }), Does.StartWith("ffx map: FAIL").And.Contain(arg.TrimStart('-').Split('=')[0]));
            // ...and a modifier with no check flag fails the would-not-install rule
            else
                Assert.That(FFXU.Runtime.RoomMap.MapSelfTest.UnknownArgError(new[] { arg }), Does.StartWith("ffx map: FAIL").And.Contain("never install MapSelfTest"));
        }

        [Test]
        public void AModifierWithItsCheckPasses() => Assert.That(
            FFXU.Runtime.RoomMap.MapSelfTest.UnknownArgError(new[] { "--map-fog-walls=x", "--map-jump=0xcb,1" }), Is.Null);
    }
}
