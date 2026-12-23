// FFXU (lane B600, mp-figures): the rules of the figures mods show (RemoteFigures) and of their name tags: which are
// made and refused, which clip a pose plays, when the field shows them, where the feet and the tag go.
#nullable enable
using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.Field;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;

public sealed class RemoteFigureTests
{
    [SetUp, TearDown]
    public void Reset() => RemoteFigures.ResetForTest();

    private static RemoteFigure Make(string owner = "a", int model = 2)
    {
        var f = RemoteFigures.Add(owner, model, out string why);
        Assert.That(f, Is.Not.Null, why);
        return f!;
    }

    private static RemoteFigures.Scene Field(int room = 20) => new RemoteFigures.Scene { FieldRoom = true, Playing = true, Room = room };

    private static void Pose(RemoteFigure f, int room, double t = 1000)
    {
        Assert.That(f.Playout.Push(new RemotePose { T = t, Room = room, Gait = 0f }, t, out string why), Is.True, why);
    }

    [Test]
    public void EightFiguresAModAndTheNinthIsRefused()
    {
        for (int i = 0; i < 8; i++) Make("a", i % 7 + 1);
        Assert.That(RemoteFigures.Add("a", 1, out string why), Is.Null);
        Assert.That(why, Is.EqualTo("too many figures"));
        for (int i = 0; i < 8; i++) Make("b");
        Assert.That(RemoteFigures.Add("c", 1, out why), Is.Null, "the total over all mods");
        Assert.That(why, Is.EqualTo("too many figures"));
        RemoteFigures.Remove(RemoteFigures.All[0]);
        Make("a");
    }

    [Test]
    public void OnlyTheSevenMembersHaveAModel()
    {
        foreach (int bad in new[] { 0, -1, 8, 100, int.MaxValue })
        {
            Assert.That(RemoteFigures.Add("a", bad, out string why), Is.Null, bad.ToString());
            Assert.That(why, Is.EqualTo("model not supported yet"));
        }
        for (int m = 1; m <= 7; m++)
        {
            Assert.That(WalkModel.PartyCharacter(RemoteFigures.StandardModel(m)), Is.EqualTo(m));
            Assert.That(WalkModel.PartyCharacter(RemoteFigures.DrawnModel(m, true)), Is.EqualTo(m));
            foreach (var move in new[] { WalkModel.Move.Stand, WalkModel.Move.Walk, WalkModel.Move.Run })
                Assert.That(RemoteFigureStage.Motion(m, move), Is.GreaterThan(0), m + " " + move);
        }
    }

    [Test]
    public void AStoppedOwnerTakesItsFiguresOnly()
    {
        var a = Make("a"); var b = Make("b"); var a2 = Make("a");
        RemoteFigures.RemoveOwner("a");
        Assert.That(a.Removed && a2.Removed, Is.True);
        Assert.That(b.Removed, Is.False);
        Assert.That(RemoteFigures.All, Is.EqualTo(new[] { b }));
    }

    [TestCase(0f, 0f, WalkModel.Move.Stand)]
    [TestCase(0f, 30f, WalkModel.Move.Stand)]
    [TestCase(0.5f, 0f, WalkModel.Move.Walk)]
    [TestCase(18f, 27f, WalkModel.Move.Walk)]
    [TestCase(18.1f, 27f, WalkModel.Move.Run)]
    [TestCase(37.7f, 56f, WalkModel.Move.Run)]
    [TestCase(-1f, 0f, WalkModel.Move.Stand)]
    [TestCase(-1f, 20f, WalkModel.Move.Walk)]
    [TestCase(-1f, 56f, WalkModel.Move.Run)]
    public void TheClipFollowsTheGamesOwnRule(float gait, float speed, WalkModel.Move move) =>
        Assert.That(RemoteFigures.MoveFor(new RemoteFigureState { Gait = gait, Speed = speed }), Is.EqualTo(move));

    [Test]
    public void AFigureShowsOnlyInItsRoomAndWhileTheFieldIsPlayed()
    {
        var f = Make();
        Assert.That(RemoteFigures.Shown(f, Field()), Is.False, "no pose yet");
        Pose(f, 20);
        Assert.That(RemoteFigures.Shown(f, Field()), Is.True);
        Assert.That(RemoteFigures.Shown(f, Field(21)), Is.False, "the player is elsewhere");
        Pose(f, 21, 1100);
        Assert.That(RemoteFigures.Shown(f, Field()), Is.False, "the other player left");
        Pose(f, 20, 1200);
        Assert.That(RemoteFigures.Shown(f, Field()), Is.True, "and came back");

        var s = Field(); s.Battle = true;
        Assert.That(RemoteFigures.Shown(f, s), Is.False, "battle");
        s = Field(); s.Loading = true;
        Assert.That(RemoteFigures.Shown(f, s), Is.False, "loading");
        s = Field(); s.Playing = false;
        Assert.That(RemoteFigures.Shown(f, s), Is.False, "cutscene");
        s = Field(); s.Covered = true;
        Assert.That(RemoteFigures.Shown(f, s), Is.False, "a menu over the field");
        s = Field(); s.FieldRoom = false;
        Assert.That(RemoteFigures.Shown(f, s), Is.False, "no field room");
        f.Visible = false;
        Assert.That(RemoteFigures.Shown(f, Field()), Is.False, "hidden by the mod");
        f.Visible = true;
        RemoteFigures.Remove(f);
        Assert.That(RemoteFigures.Shown(f, Field()), Is.False, "removed");
    }

    [Test]
    public void ATagNeedsANameAndNoMenuOverTheField()
    {
        var f = Make();
        Pose(f, 20);
        Assert.That(RemoteFigures.TagShown(f, Field()), Is.False, "no name");
        f.Name = "Rikku";
        Assert.That(RemoteFigures.TagShown(f, Field()), Is.True);
        var s = Field(); s.Overlaid = true;
        Assert.That(RemoteFigures.TagShown(f, s), Is.False);
        Assert.That(RemoteFigures.Shown(f, s), Is.True, "the figure itself stays behind the Esc menu");
    }

    [Test]
    public void TheModelLooksAlongItsFacing()
    {
        // the models look along -z of their root; a facing is (cos, sin) in the game's X, Z, which Unity keeps
        for (int i = -8; i <= 8; i++)
        {
            float a = i * Mathf.PI / 4f;
            var look = RemoteFigures.Turn(a) * Vector3.back;
            Assert.That(Vector3.Distance(look, new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a))), Is.LessThan(1e-4f), a.ToString());
        }
    }

    [Test]
    public void FeetTakeTheFloorOnlyWhenItIsTheirs()
    {
        Assert.That(RemoteFigures.FloorOffset(true, 11f, 10f), Is.EqualTo(1f));
        Assert.That(RemoteFigures.FloorOffset(true, 9.5f, 10f), Is.EqualTo(-0.5f));
        Assert.That(RemoteFigures.FloorOffset(true, -30f, 10f), Is.Zero, "a floor of another storey");
        Assert.That(RemoteFigures.FloorOffset(false, 10.5f, 10f), Is.Zero);
    }

    [Test]
    public void FeetStandOnTheNearestFloorUpAndDown()
    {
        FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
        try
        {
            var owner = new object();
            // a slope rising with x (y = x), and a level bridge at y = 3 over x = -10..0, z = 0..20, whose ground is at 0
            var tris = new[]
            {
                new Vector3(0f, 0f, 0f), new Vector3(20f, 20f, 0f), new Vector3(0f, 0f, 20f),
                new Vector3(-10f, 0f, 0f), new Vector3(0f, 0f, 0f), new Vector3(-10f, 0f, 20f),
                new Vector3(-10f, 3f, 0f), new Vector3(0f, 3f, 0f), new Vector3(-10f, 3f, 20f),
            };
            Assert.That(RemoteFigureStage.FloorNear(new Vector3(3f, 0f, 1f), out _), Is.False, "no floor published");
            FFXU.Runtime.Rooms3D.WalkFloor.Set(owner, tris, tris.Length);
            Assert.That(RemoteFigureStage.FloorNear(new Vector3(3f, 0f, 1f), out float y), Is.True, "3 over the received height");
            Assert.That(y, Is.EqualTo(3f).Within(1e-3f));
            Assert.That(RemoteFigureStage.FloorNear(new Vector3(3f, 6.5f, 1f), out y), Is.True, "3.5 under it");
            Assert.That(y, Is.EqualTo(3f).Within(1e-3f));
            Assert.That(RemoteFigureStage.FloorNear(new Vector3(6f, 1f, 1f), out _), Is.False, "5 over it: not its floor");
            Assert.That(RemoteFigureStage.FloorNear(new Vector3(-8f, 0.4f, 1f), out y), Is.True);
            Assert.That(y, Is.EqualTo(0f).Within(1e-3f), "under a low bridge: the ground");
            Assert.That(RemoteFigureStage.FloorNear(new Vector3(-8f, 2.6f, 1f), out y), Is.True);
            Assert.That(y, Is.EqualTo(3f).Within(1e-3f), "on the bridge");
        }
        finally { FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest(); }
    }

    [Test]
    public void TheFloorEasesTheSameAtAnyFrameRate()
    {
        float a = 0f, b = 0f;
        for (int i = 0; i < 6; i++) a = RemoteFigures.Ease(a, 1f, 1f / 60f);
        for (int i = 0; i < 24; i++) b = RemoteFigures.Ease(b, 1f, 1f / 240f);
        Assert.That(a, Is.EqualTo(b).Within(1e-4f));
        Assert.That(a, Is.GreaterThan(0.5f).And.LessThan(1f));
    }

    [Test]
    public void AClipLoops()
    {
        Assert.That(RemoteFigures.ClipSeconds(2.5, 2.0), Is.EqualTo(0.5f).Within(1e-5f));
        Assert.That(RemoteFigures.ClipSeconds(-0.5, 2.0), Is.EqualTo(1.5f).Within(1e-5f));
        Assert.That(RemoteFigures.ClipSeconds(3.0, 0.0), Is.Zero);
        Assert.That(RemoteFigures.ClipSeconds(double.NaN, 2.0), Is.Zero);
    }

    [Test]
    public void ATagHangsOverTheHeadAndHidesUnderTheHud()
    {
        Assert.That(RemoteFigureStage.TagPlace(new Vector3(0.5f, 0.75f, 10f), 1280f, 720f, out var p), Is.True);
        Assert.That(p, Is.EqualTo(new Vector2(640f, 180f)));
        Assert.That(RemoteFigureStage.TagPlace(new Vector3(0.5f, 0.5f, -1f), 1280f, 720f, out _), Is.False, "behind the camera");
        Assert.That(RemoteFigureStage.TagPlace(new Vector3(1.2f, 0.5f, 5f), 1280f, 720f, out _), Is.False, "off the screen");
        var box = RemoteFigureStage.TagBox(p, 60f, 20f);
        Assert.That(box, Is.EqualTo(new Rect(610f, 160f, 60f, 20f)));
        var hud = new List<HudKeepOut> { new HudKeepOut(new Rect(1000f, 0f, 280f, 200f), default) };
        Assert.That(RemoteFigureStage.Covered(box, hud), Is.False);
        Assert.That(RemoteFigureStage.Covered(new Rect(980f, 100f, 60f, 20f), hud), Is.True);
    }
}
