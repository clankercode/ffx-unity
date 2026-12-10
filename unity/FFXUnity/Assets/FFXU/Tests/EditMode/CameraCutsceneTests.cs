using FFXU.Runtime.Cameras;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B221 (fp-cutscene-lag): a run may start in a camera mode (<c>--camera=</c>, <c>--camera-lock</c>), and
    /// while the game has the control (a cutscene, an event) the own cameras leave the game its own costs.
    /// </summary>
    public sealed class CameraCutsceneTests
    {
        [Test]
        public void AModesNameAsTheCommandLineGivesIt()
        {
            Assert.That(CameraMath.ParseMode("game"), Is.EqualTo(CameraMode.Game));
            Assert.That(CameraMath.ParseMode("free"), Is.EqualTo(CameraMode.Free));
            Assert.That(CameraMath.ParseMode("third"), Is.EqualTo(CameraMode.Third));
            Assert.That(CameraMath.ParseMode("3rd"), Is.EqualTo(CameraMode.Third));
            Assert.That(CameraMath.ParseMode("first"), Is.EqualTo(CameraMode.First));
            Assert.That(CameraMath.ParseMode(" FIRST "), Is.EqualTo(CameraMode.First));
            Assert.That(CameraMath.ParseMode("1st"), Is.EqualTo(CameraMode.First));
            Assert.That(CameraMath.ParseMode("3"), Is.EqualTo(CameraMode.First), "the operations menu's order");
        }

        [Test]
        public void AnythingElseIsNoMode()
        {
            foreach (string text in new string?[] { null, "", " ", "second", "4", "-1", "first person", "gamecamera" })
                Assert.That(CameraMath.ParseMode(text), Is.Null, $"'{text}'");
        }
    }
}
