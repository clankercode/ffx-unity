using System;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    /// <summary>Lane B111 (pause-info): the Esc menu's place lines.</summary>
    public sealed class PauseInfoTests
    {
        // ---- the Esc menu's lines ----------------------------------------------------------------------------------------

        [Test]
        public void ARoomShowsItsAreaItsRoomTheMapAndTheCode()
        {
            var text = PauseInfo.Describe("Kilika - Pilgrimage Road", 65, "/map/klyt/klyt01/", true, false, 3723, "Last saved 3 min ago (quick save Q-12)");
            Assert.That(text.Place, Is.EqualTo("Kilika · Pilgrimage Road · map 65 `klyt01`"), "the first line: the place as the game names it, the map, the room's code");
            Assert.That(text.Info, Is.EqualTo("Play time 1:02:03 · Last saved 3 min ago (quick save Q-12)"), "the second: the play time, the last save");
            Assert.That(text.HasMap, Is.True, "a 3D room has a map");
            Assert.That(PauseInfo.Where("Kilika - Pilgrimage Road", 65, "/map/klyt/klyt01/"), Is.EqualTo("Kilika · Pilgrimage Road · map 65 `klyt01`"));
        }

        [Test]
        public void A2DRoomGetsTheTextOnly()
        {
            var text = PauseInfo.Describe("Besaid - Village", 3, "/2d/bsyd", false, false, 95, "Not saved yet in this session");
            Assert.That(text.Place, Is.EqualTo("Besaid · Village · map 3 `bsyd`"));
            Assert.That(text.Info, Is.EqualTo("Play time 01:35 · Not saved yet in this session"));
            Assert.That(text.HasMap, Is.False, "no map is drawn for a 2D room");
        }

        [Test]
        public void ABattleSaysSoAndKeepsTheRoomButDrawsNoMap()
        {
            var text = PauseInfo.Describe("Kilika - Pilgrimage Road", 65, "/map/klyt/klyt01/", true, true, -1, "");
            Assert.That(text.Place, Is.EqualTo("Battle · Kilika · Pilgrimage Road · map 65 `klyt01`"));
            Assert.That(text.Info, Is.Empty, "an unknown play time and no last save are left out");
            Assert.That(text.HasMap, Is.False);
            Assert.That(PauseInfo.Describe("", 65, "/map/klyt/klyt01/", true, true, 0, "").Place, Is.EqualTo("Battle · map 65 `klyt01`"));
            Assert.That(PauseInfo.Describe(null, -1, null, true, false, -1, "").Place, Is.Empty, "nothing before the game names a place");
            Assert.That(PauseInfo.Describe("", 7, null, true, false, -1, "").Place, Is.EqualTo("map 7"), "a map number stands alone without a name");
        }

        [Test]
        public void ThePlaceNameSplitsWhereTheImportToolSplitsIt()
        {
            Assert.That(PauseInfo.SplitPlace("Besaid - Valley"), Is.EqualTo(("Besaid", "Valley")));
            Assert.That(PauseInfo.SplitPlace("  キーリカ・参道 "), Is.EqualTo(("キーリカ", "参道")));
            Assert.That(PauseInfo.SplitPlace("Zanarkand: Ruins"), Is.EqualTo(("Zanarkand", "Ruins")));
            Assert.That(PauseInfo.SplitPlace("Besaid Island"), Is.EqualTo(("Besaid Island", "")));
            Assert.That(PauseInfo.SplitPlace(" - odd"), Is.EqualTo(("- odd", "")), "a separator at the start splits nothing");
            Assert.That(PauseInfo.PlaceName("Mi'ihen Highroad"), Is.EqualTo("Mi'ihen Highroad"));
            Assert.That(PauseInfo.RoomKey("/map/klyt/klyt01/"), Is.EqualTo("klyt01"));
            Assert.That(PauseInfo.RoomCode(4, null), Is.EqualTo("map 4"));
            Assert.That(PauseInfo.Clock(59), Is.EqualTo("00:59"));
            Assert.That(PauseInfo.Clock(3600), Is.EqualTo("1:00:00"));
        }
    }
}
