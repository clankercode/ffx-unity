// FFXU (lane B191, battle-models): a multi-part monster's part pictured by the body it stands for.
#nullable enable
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class MultipartPortraitTests
    {
        [Test]
        public void AnAnchorPartIsPicturedByItsBody()
        {
            // Sinspawn Gui: the head (m160) is a 0.5-unit anchor box on a 186-unit body
            Assert.IsTrue(BattlePortraits.PicturedByBody(0.7f, 270f), "the head's anchor");
            Assert.IsTrue(BattlePortraits.PicturedByBody(0f, 270f), "a part with nothing drawn");
        }

        [Test]
        public void ARealPartKeepsItsOwnPicture()
        {
            // the arms (m161) are half the body's size: their own model is their picture
            Assert.IsFalse(BattlePortraits.PicturedByBody(130f, 270f));
            Assert.IsFalse(BattlePortraits.PicturedByBody(0.7f, 0f), "no body to picture it");
            Assert.IsFalse(BattlePortraits.PicturedByBody(0.7f, float.NaN), "an unreadable body");
        }

        [Test]
        public void APartIsFramedOnItsAnchorInsideTheBody()
        {
            var body = new Bounds(new Vector3(400, 346, 3098), new Vector3(186, 107, 167));
            var head = new Vector3(418, 352, 3165);
            Assert.IsTrue(BattlePortraits.PartFrame(head, body, out var centre, out float radius));
            Assert.AreEqual(head, centre, "on the anchor");
            Assert.AreEqual(BattlePortraits.PartShare * .5f * body.size.magnitude, radius, 1e-3f);
            Assert.Less(radius, .5f * body.size.magnitude, "a part of the body, not all of it");
        }

        [Test]
        public void AnAnchorFarOutsideTheBodyComesBackToIt()
        {
            var body = new Bounds(Vector3.zero, Vector3.one * 100f);
            Assert.IsTrue(BattlePortraits.PartFrame(new Vector3(0, 0, 900), body, out var centre, out _));
            Assert.LessOrEqual(body.SqrDistance(centre), 1e-3f, "the body's nearest point");
            Assert.IsFalse(BattlePortraits.PartFrame(new Vector3(float.NaN, 0, 0), body, out _, out _), "an unreadable anchor");
        }

        [Test]
        public void OnlyABattlerTheBarListsMustHaveAPicture()
        {
            // the Gui's arms and Tanker: a slot from an earlier row, unready, and no row now: not a missing picture
            Assert.IsFalse(PortraitSelfTest.NeedsPicture(ready: false, listed: false));
            Assert.IsTrue(PortraitSelfTest.NeedsPicture(ready: false, listed: true), "listed without a picture: missing");
            Assert.IsTrue(PortraitSelfTest.NeedsPicture(ready: true, listed: false), "a picture there is always saved");
        }
    }
}
