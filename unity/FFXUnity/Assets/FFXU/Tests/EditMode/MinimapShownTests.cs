using FFXU.Api;
using FFXU.Runtime.RoomMap;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// Lane B297: whether the map may show comes from the current frame alone. Leaving the Al Bhed compilation sphere
    /// (Home's primer room) leaves the game's save machine at 0x14, which has no screen; the map hid in every room
    /// after it until the next save or load.
    /// </summary>
    public sealed class MinimapShownTests
    {
        private static Snapshot Field(uint saveState = 0)
        {
            var s = new Snapshot();
            s.World.Level = "/map/azit/azit03/";
            s.World.Map = 280;
            s.World.PlayerControl = true;
            s.Menus.SaveState = saveState;
            return s;
        }

        [Test]
        public void TheMapShowsInTheFieldWithControl() => Assert.That(MapView.FieldAllows(Field(), false), Is.True);

        [Test]
        public void AfterTheCompilationSphereTheMapShowsAgain()
        {
            // 0x14: the sphere's merge into a save is over (save_done); no screen is up
            Assert.That(MapView.FieldAllows(Field(0x14), false), Is.True);
            // 0xa: the machine's other idle state
            Assert.That(MapView.FieldAllows(Field(0xa), false), Is.True);
        }

        [TestCase(1u), TestCase(6u), TestCase(0xbu), TestCase(0x11u), TestCase(0x15u), TestCase(0x1bu)]
        public void ASaveOrLoadScreenHidesTheMap(uint state) => Assert.That(MapView.FieldAllows(Field(state), false), Is.False);

        [Test]
        public void MenusBattlesAndLoadsHideTheMap()
        {
            Assert.That(MapView.FieldAllows(Field(), true), Is.False, "an FFXU menu or the Esc menu");
            var s = Field(); s.Menus.MainMask = 1;
            Assert.That(MapView.FieldAllows(s, false), Is.False, "a game menu");
            s = Field(); s.World.Battle = true;
            Assert.That(MapView.FieldAllows(s, false), Is.False, "a battle");
            s = Field(); s.World.MapChange = true;
            Assert.That(MapView.FieldAllows(s, false), Is.False, "a room change");
            s = Field(); s.World.SceneLoading = true;
            Assert.That(MapView.FieldAllows(s, false), Is.False, "a scene load");
            s = Field(); s.World.Paused = true;
            Assert.That(MapView.FieldAllows(s, false), Is.False, "paused");
            s = Field(); s.SphereGrid.Open = true;
            Assert.That(MapView.FieldAllows(s, false), Is.False, "the sphere grid");
            s = Field(); s.World.Level = "/btlmap/bika/bika00_a/";
            Assert.That(MapView.FieldAllows(s, false), Is.False, "a battle arena");
        }

        /// <summary>The transitions: each frame's answer is its own; a hidden frame before never carries over.</summary>
        [Test]
        public void NoHiddenStateCarriesIntoTheNextRoom()
        {
            var sequence = new[]
            {
                (In("/map/azit/azit07/", 0x1a), false, false), // the compilation sphere's screen in the small room
                (In("/map/azit/azit07/", 0x14), false, true),  // its merge done, the player walks out
                (In("/map/azit/azit03/", 0x14), false, true), // the corridor after it
                (In("/map/azit/azit03/", 0), true, false),  // the Esc menu over the corridor
                (In("/map/azit/azit03/", 0), false, true),  // menu shut
            };
            foreach (var (s, menu, want) in sequence)
                Assert.That(MapView.FieldAllows(s, menu), Is.EqualTo(want), $"{s.World.Level} save {s.Menus.SaveState:x} menu {menu}");
        }

        private static Snapshot In(string level, uint saveState)
        {
            var s = Field(saveState);
            s.World.Level = level;
            return s;
        }
    }
}
