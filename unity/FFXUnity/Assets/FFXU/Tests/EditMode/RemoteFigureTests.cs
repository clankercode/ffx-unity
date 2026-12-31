// FFXU (lane B600, mp-figures): the rules of the figures mods show (RemoteFigures) and of their name tags: which are
// made and refused, which clip a pose plays, when the field shows them, where the feet and the tag go.
#nullable enable
using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.Field;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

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
    public void ThePartyAndSomeOfTheStorysPeopleHaveAModel()
    {
        foreach (int bad in new[] { 0, -1, 9, 100, 0x20F7, 0x2100, 0x120EE, int.MaxValue })
        {
            Assert.That(RemoteFigures.Add("a", bad, out string why), Is.Null, bad.ToString());
            Assert.That(why, Is.EqualTo("model not supported yet"));
        }
        // lane B618: the numbers the desktop multiplayer mod knows them by
        foreach (var (key, model, detailed) in new[]
                 {
                     (8, "c008", "c108"), (0x20EE, "n238", "n238"), (0x20FA, "n250", "n250"), (0x20F8, "n248", "n248"),
                     (0x2101, "n257", "n257"), (0x211B, "n283", "n283"), (0x20AF, "n175", "n175"),
                 })
        {
            Assert.That(RemoteFigures.Add("people", key, out string why), Is.Not.Null, why);
            Assert.That((RemoteFigures.StandardModel(key), RemoteFigures.DrawnModel(key, true)), Is.EqualTo((model, detailed)));
            Assert.That(FFXU.Modding.ModLeader.AvatarKey(model, key), Is.EqualTo(key), "as ffxu.state.leader.model_id has it");
            foreach (var move in new[] { WalkModel.Move.Stand, WalkModel.Move.Walk, WalkModel.Move.Run })
                Assert.That(RemoteFigureStage.Motion(key, move), Is.GreaterThan(0), model + " " + move);
        }
        for (int m = 1; m <= 7; m++)
        {
            Assert.That(WalkModel.PartyCharacter(RemoteFigures.StandardModel(m)), Is.EqualTo(m));
            Assert.That(WalkModel.PartyCharacter(RemoteFigures.DrawnModel(m, true)), Is.EqualTo(m));
            foreach (var move in new[] { WalkModel.Move.Stand, WalkModel.Move.Walk, WalkModel.Move.Run })
                Assert.That(RemoteFigureStage.Motion(m, move), Is.GreaterThan(0), m + " " + move);
        }
    }

    /// <summary>A clip of so many frames at 30 a second, one bone at rest.</summary>
    private static byte[] Clip(int frames)
    {
        var bytes = new byte[12 + frames * ReserveIdle.Clip.Stride * 4];
        System.BitConverter.GetBytes(frames).CopyTo(bytes, 0);
        System.BitConverter.GetBytes(1).CopyTo(bytes, 4);
        System.BitConverter.GetBytes(30f).CopyTo(bytes, 8);
        for (int f = 0; f < frames; f++)
            for (int k = 6; k < ReserveIdle.Clip.Stride; k++) System.BitConverter.GetBytes(1f).CopyTo(bytes, 12 + (f * ReserveIdle.Clip.Stride + k) * 4);
        return bytes;
    }

    /// <summary>Yunalesca has no run: she walks instead, whether she was standing before or is running when she is first seen. Without
    /// a clip for it she slid along standing, or was not to be seen at all.</summary>
    [Test]
    public void WhoHasNoRunWalksInsteadAlsoWhenFirstSeenRunning()
    {
        const int yunalesca = 0x20F8;
        try
        {
            ReserveIdle.WornReadOverride = (wearer, owner, motion) => wearer == "n248" && owner == "k502"
                ? motion switch { 0x100c => Clip(60), 0x100d => Clip(26), _ => System.Array.Empty<byte>() } : System.Array.Empty<byte>();
            var running = new RemoteFigureStage.Moves();
            Assert.That(running.Step(yunalesca, "n248", "k502", WalkModel.Move.Run, 0.1f), Is.True, "first seen running");
            Assert.That((running.Clip!.Motion, running.Elapsed), Is.EqualTo((0x100d, 0.0)));

            var m = new RemoteFigureStage.Moves();
            m.Step(yunalesca, "n248", "k502", WalkModel.Move.Stand, 0.1f);
            Assert.That(m.Clip!.Motion, Is.EqualTo(0x100c));
            m.Step(yunalesca, "n248", "k502", WalkModel.Move.Run, 0.1f);
            Assert.That((m.Move, m.Clip!.Motion, m.Elapsed), Is.EqualTo((WalkModel.Move.Run, 0x100d, 0.0)), "from standing into a run");
            m.Step(yunalesca, "n248", "k502", WalkModel.Move.Run, 0.25f);
            Assert.That(m.Elapsed, Is.EqualTo(0.25 * WalkModel.WalkAsRunRate).Within(1e-4), "faster than a walk");
            m.Step(yunalesca, "n248", "k502", WalkModel.Move.Walk, 0.1f);
            Assert.That(m.Elapsed, Is.EqualTo(0.25 * WalkModel.WalkAsRunRate).Within(1e-4), "and into a walk without a missed step");
            m.Step(yunalesca, "n248", "k502", WalkModel.Move.Walk, 0.1f);
            Assert.That(m.Elapsed, Is.EqualTo(0.25 * WalkModel.WalkAsRunRate + 0.1).Within(1e-4), "at its own speed");
        }
        finally { ReserveIdle.ResetForTests(); }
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
    public void NoTagShowsWhileTheScreenIsHeldBlack()
    {
        // a Remastered room is held black until its plants are ready. The black lies over the figures, which are ready under it
        // and come with the room; the tags lie over the black and are taken off until it lifts
        var tags = new UnityEngine.UIElements.VisualElement();
        float seen = 1f;
        RemoteFigureStage.CoverTags(tags, RemoteFigureTagCover.Cover(true, 0f, 0f, 0f), ref seen);
        Assert.That(tags.style.opacity.value, Is.Zero);
        Assert.That(RemoteFigures.FieldShows(Field()), Is.True, "else the figures would come a frame after the room");
        RemoteFigureStage.CoverTags(tags, RemoteFigureTagCover.Cover(false, 0f, 0f, 0f), ref seen);
        Assert.That(tags.style.opacity.value, Is.EqualTo(1f), "and come with the room");
    }

    /// <summary>A game update in which the game's fade from black covers the picture by <paramref name="alpha"/>.</summary>
    private static FFXU.Api.Snapshot FadeIn(float alpha)
    {
        var s = new FFXU.Api.Snapshot();
        if (alpha > 0f) s.Effects.Filters.Add(new FFXU.Api.ScreenFilter { Slot = 4, Active = true, Drawn = true, Mode = 2, Alpha = alpha });
        return s;
    }

    [Test]
    public void TagsComeUpWithTheRoomInTheGamesFadeFromBlack()
    {
        // 15 updates of fade, three drawn frames each: the tags are seen as far as the room is, and rise in every frame
        var tags = new UnityEngine.UIElements.VisualElement();
        float seen = 1f, last = -1f;
        for (int i = 0; i < 15; i++)
        {
            var was = FadeIn(1f - i / 15f);
            var now = FadeIn(1f - (i + 1) / 15f);
            for (int k = 0; k < 3; k++)
            {
                float black = 1f - (i + k / 3f) / 15f;
                RemoteFigureStage.CoverTags(tags,
                    RemoteFigureTagCover.Cover(false, RemoteFigureTagCover.Fade(was, now, k / 3f, false), 0f, 0f), ref seen);
                float opacity = tags.style.opacity.value;
                Assert.That(opacity, Is.EqualTo(1f - black).Within(1e-4f), "update " + i + " frame " + k);
                Assert.That(opacity, Is.GreaterThan(last), "update " + i + " frame " + k);
                last = opacity;
            }
        }
        RemoteFigureStage.CoverTags(tags, RemoteFigureTagCover.Cover(false, RemoteFigureTagCover.Fade(FadeIn(0f), FadeIn(0f), 0.5f, false), 0f, 0f), ref seen);
        Assert.That(tags.style.opacity.value, Is.EqualTo(1f), "the fade is over");
        Assert.That(RemoteFigureTagCover.Fade(FadeIn(0f), FadeIn(1f), 0.1f, true), Is.EqualTo(1f), "nothing is blended across a cut");
        Assert.That(RemoteFigureTagCover.Fade(null, FadeIn(0.4f), 0.1f, false), Is.EqualTo(0.4f).Within(1e-5f), "the first update");
        Assert.That(RemoteFigureTagCover.Cover(false, 0.2f, 0.7f, 0f), Is.EqualTo(0.7f), "the effects' own black");
    }

    [Test]
    public void TagsComeBackAsTheGlassOfAClosedMenuEasesOut()
    {
        var menu = new PcMenuBackdrop(new UnityEngine.UIElements.VisualElement());
        try
        {
            menu.EaseOutForTest(1f);
            PcMenuBackdrop? last = null;
            const float dt = 1f / 60f;
            Assert.That(RemoteFigureTagCover.Cover(false, 0f, 0f, RemoteFigureTagCover.Menu(ref last, menu, 0f)), Is.EqualTo(1f), "open");
            float cover = 1f;
            int frames = 0;
            for (; frames < 60 && last != null; frames++)
            {
                float now = RemoteFigureTagCover.Cover(false, 0f, 0f, RemoteFigureTagCover.Menu(ref last, null, dt));
                Assert.That(now, Is.LessThan(cover), "frame " + frames);
                cover = now;
                menu.EaseOutForTest(PcMenuBackdrop.Step(menu.GlassFade, menu.GlassTarget, dt)); // as the backdrop does before the frame is drawn
                Assert.That(now, Is.EqualTo(PcMenuBackdrop.Ease(menu.GlassFade)).Within(1e-5f), "the glass of this frame, not of the last");
            }
            Assert.That(cover, Is.Zero);
            Assert.That(frames, Is.EqualTo(Mathf.CeilToInt(PcMenuBackdrop.FadeSeconds / dt)).Within(1), "over when the glass is gone");
            Assert.That(RemoteFigureTagCover.Menu(ref last, null, dt), Is.Zero);
        }
        finally { menu.Dispose(); }
    }

    private static int OrderOf(System.Type type) =>
        ((DefaultExecutionOrder)System.Attribute.GetCustomAttribute(type, typeof(DefaultExecutionOrder))).order;

    [Test]
    public void APoseAModPassesOnIsDrawnInTheSameFrame()
    {
        // drawn before the mods, the first pose of a new room showed its figure a frame after the room
        int stage = OrderOf(typeof(RemoteFigureStage));
        Assert.That(stage, Is.GreaterThan(OrderOf(typeof(FFXU.Modding.ModRuntime))), "after the mods passed their poses on");
        Assert.That(stage, Is.GreaterThan(OrderOf(typeof(StateView3D))), "after the room and its camera");
        Assert.That(stage, Is.GreaterThan(OrderOf(typeof(FFXU.Runtime.Cameras.CameraModes))), "after the player's camera");
        Assert.That(stage, Is.LessThan(OrderOf(typeof(RemoteFigureTagCover))), "before the tags are dimmed");

        // the frame: the player stands in room 21, the old room's poses are held, then the mod passes on the first of 21
        double clock = 5000;
        RemoteFigures.ClockForTest = () => clock;
        var f = Make();
        Pose(f, 20, 4900);
        Assert.That(RemoteFigures.Shown(f, Field(21)), Is.False, "nothing of the old room is shown in the new one");
        var first = new RemotePose { T = 5000, Room = 21, X = 7f, Gait = 0f };
        Assert.That(f.Playout.Push(first, RemoteFigures.NowMs, out string why), Is.True, why);
        Assert.That(RemoteFigures.Shown(f, Field(21)), Is.True);
        Assert.That(f.Playout.Sample(RemoteFigures.NowMs, out var s), Is.True, "one pose is enough, at the time it came");
        Assert.That(s.Position.x, Is.EqualTo(7f));
        Assert.That(s.Snapped, Is.True, "not on the way from its place in the old room");
    }

    [Test]
    public void ATagHasItsSizeBeforeItIsFirstSeenAndKeepsItHidden()
    {
        using var host = new FFXU.Tests.BattleMenuListFitTests.LayoutHost();
        var tag = new RemoteFigureLabel(host.Root);
        tag.Look("Rikku", new Color32(255, 170, 51, 255));
        host.LayoutAt(1280, 720, 1f);
        Assert.That(tag.Seen, Is.False);
        var size = tag.Size;
        Assert.That(size.x, Is.GreaterThan(20f), "laid out before its figure comes: it can be placed in the figure's first frame");
        Assert.That(size.y, Is.GreaterThan(10f));
        Assert.That(host.Root.Q<Label>().resolvedStyle.visibility,
            Is.EqualTo(Visibility.Hidden), "and nothing of it is drawn");

        tag.See(true);
        host.LayoutAt(1280, 720, 1f);
        Assert.That(tag.Size, Is.EqualTo(size));
        Assert.That(host.Root.Q<Label>().resolvedStyle.visibility,
            Is.EqualTo(Visibility.Visible));

        tag.See(false); // a room load, a menu, a battle
        host.LayoutAt(1280, 720, 1f);
        Assert.That(tag.Size, Is.EqualTo(size), "hidden, it keeps its size for the frame it comes back in");
        tag.Remove();
        Assert.That(host.Root.Q<Label>(), Is.Null);
    }

    [Test]
    public void ALoadDoesNotCarryTheOldRoomsGateIntoTheLoadedOne()
    {
        const string old = "/map/bsil/bsil00/", loaded = "/map/bsil/bsil02/";
        var gate = new WalkModel.Gate();
        uint update = 100;
        bool Playing(string level, bool control) =>
            RemoteFigureStage.Playing(gate, new FFXU.Api.World { Level = level, PlayerControl = control }, false, false, update);
        try
        {
            Assert.That(Playing(old, true), Is.True);
            LoadCover.Begin();
            update++;
            Assert.That(Playing(old, false), Is.True, "only asked for: a load that is refused leaves the room as it is");
            LoadCover.Queued();
            update++;
            Assert.That(Playing(old, false), Is.False, "the game took the load");
            for (int i = 0; i < 40; i++, update++) Assert.That(Playing(loaded, false), Is.False, "under the cover, update " + i);
            LoadCover.Fail(); // the cover goes
            for (int i = 0; i < 40; i++, update++) Assert.That(Playing(loaded, false), Is.False, "a save made in a scene, update " + i);
            Assert.That(Playing(loaded, true), Is.True, "the scene gave the leader back");

            // a save made in play: the figures are ready under the cover and stay as it goes, within one update too
            LoadCover.Queued();
            update++;
            Assert.That(Playing(old, true), Is.True);
            Assert.That(Playing(old, true), Is.True, "the same update drawn again");
            LoadCover.Fail();
            Assert.That(Playing(old, true), Is.True, "the first frame without the cover");
            update++;
            Assert.That(Playing(old, false), Is.True, "a talk is no scene");
        }
        finally { LoadCover.Fail(); }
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

    /// <summary>Ground at 0 to x = 10, a bank rising 1 for 1 to x = 40, nothing beyond.</summary>
    private static Vector3[] Bank() => new[]
    {
        new Vector3(-50f, 0f, -50f), new Vector3(-50f, 0f, 50f), new Vector3(10f, 0f, 50f),
        new Vector3(-50f, 0f, -50f), new Vector3(10f, 0f, 50f), new Vector3(10f, 0f, -50f),
        new Vector3(10f, 0f, -50f), new Vector3(10f, 0f, 50f), new Vector3(40f, 30f, 50f),
        new Vector3(10f, 0f, -50f), new Vector3(40f, 30f, 50f), new Vector3(40f, 30f, -50f),
    };

    private static void WithFloor(Vector3[] tris, System.Action test)
    {
        FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
        try { FFXU.Runtime.Rooms3D.WalkFloor.Set(tris, tris, tris.Length); test(); }
        finally { FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest(); }
    }

    [TestCase(0f)]
    [TestCase(1f)]
    public void AFigureGoesUpABankThoughTheReceivedHeightStaysBehind(float received) => WithFloor(Bank(), () =>
    {
        // no news for a moment, or a height the mod does not know: the feet stay on the ground they walk on
        var floor = new RemoteFigureFloor();
        for (float x = 0f; x < 39.9f; x += 0.3f)
            Assert.That(floor.Stand(new Vector3(x, received, 1f), false), Is.EqualTo(Mathf.Max(0f, x - 10f)).Within(0.01f), "x " + x);
        for (float x = 40.1f; x < 60f; x += 0.3f)
            Assert.That(floor.Stand(new Vector3(x, received, 1f), false), Is.EqualTo(30f).Within(0.4f), "past the walk mesh, x " + x);
        for (float x = 39.9f; x > 0f; x -= 0.3f)
            Assert.That(floor.Stand(new Vector3(x, received, 1f), false), Is.EqualTo(Mathf.Max(0f, x - 10f)).Within(0.01f), "back, x " + x);
        Assert.That(floor.Searches, Is.LessThan(40), "400 frames");
    });

    [Test]
    public void OffTheWalkMeshTheFeetFollowItsEdge() => WithFloor(new[]
    {
        // a strip that rises along x and ends at z = 10: a player walks up on it, leaves it and comes back lower down
        new Vector3(0f, 0f, -10f), new Vector3(0f, 0f, 10f), new Vector3(40f, 40f, 10f),
        new Vector3(0f, 0f, -10f), new Vector3(40f, 40f, 10f), new Vector3(40f, 40f, -10f),
    }, () =>
    {
        var floor = new RemoteFigureFloor();
        float x = 1f, z = 5f;
        void Check(string where) =>
            Assert.That(floor.Stand(new Vector3(x, 0f, z), false), Is.EqualTo(x).Within(0.05f), where + " x " + x + " z " + z);
        for (; x < 30f; x += 0.3f) Check("up");
        for (; z < 22f; z += 0.3f) Check("out");
        for (; x > 8f; x -= 0.3f) Check("beside it");
        for (; z > 5f; z -= 0.3f) Check("back on it");
    });

    [Test]
    public void AReceivedHeightThatLeavesTheFloorIsKept() => WithFloor(Bank(), () =>
    {
        var floor = new RemoteFigureFloor();
        Assert.That(floor.Stand(new Vector3(0f, 0.5f, 1f), false), Is.Zero);
        for (float y = 0.5f; y < 30f; y += 0.25f) // a lift, a jump, a ladder
            Assert.That(floor.Stand(new Vector3(0f, y, 1f), false), Is.EqualTo(y > RemoteFigures.FloorReach ? y : 0f), "height " + y);
        Assert.That(floor.Stand(new Vector3(0f, 0.5f, 1f), false), Is.Zero);
        Assert.That(floor.Stand(new Vector3(30f, 0.5f, 1f), true), Is.EqualTo(0.5f), "after a teleport the ground it stood on says nothing");
        Assert.That(floor.Stand(new Vector3(24f, 8f, 1f), true), Is.EqualTo(8f), "6 under a slope it never stood on");
        Assert.That(new RemoteFigureFloor().Stand(new Vector3(60f, 3f, 1f), false), Is.EqualTo(3f), "no floor at all");
    });

    [Test]
    public void ASlopeIsFollowedWithoutLagAndAStairIsEased()
    {
        const float dt = 1f / 60f, step = 0.6f;
        float drawn = 0f, was = 0f;
        for (int i = 1; i < 60; i++)
        {
            float to = i * step; // 45 degrees up at 36 units a second
            drawn = RemoteFigures.FloorStep(drawn, was, to, step, dt);
            was = to;
            Assert.That(drawn, Is.EqualTo(to).Within(1e-3f), "frame " + i);
        }
        float over = RemoteFigures.FloorStep(0f, 0f, 3f, 0.3f, dt);
        Assert.That(over, Is.InRange(0.1f, 1.5f), "a stair of 3 on a step of 0.3 is climbed over frames");
        Assert.That(RemoteFigures.FloorStep(over, 3f, 3f, 0f, dt), Is.InRange(over + 0.1f, 2.9f));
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

    /// <summary>Lane B617, report 2026-12-31: a figure close to the camera had its name over 200 pixels above its hair, the
    /// world unit left free for the step's bob. It hangs a few panel units over the hair, however near the figure is.</summary>
    [TestCase(8f)]
    [TestCase(20f)]
    [TestCase(57f)]
    [TestCase(400f)]
    public void ATagHangsCloseOverTheHairHoweverNearTheFigureIs(float depth)
    {
        const float h = 1356f / (0.68f * 1356f / 720f); // the report's window in panel units
        float unit = h / 2f / Mathf.Tan(0.5418937f / 2f) / depth; // a world unit there
        var hair = new Vector2(500f, 300f);
        var lifted = hair + new Vector2(-0.1f, -1f) * unit;
        var over = RemoteFigureStage.TagOver(hair, lifted);
        Assert.That(hair.y - over.y, Is.InRange(0f, RemoteFigureStage.TagGapMost + 1e-3f));
        Assert.That(hair.y - over.y, Is.GreaterThan(Mathf.Min(unit, RemoteFigureStage.TagGapMost) * 0.99f), "and never on it");
        if (unit <= RemoteFigureStage.TagGapMost) Assert.That(over, Is.EqualTo(lifted), "far away as before");
        else Assert.That((over.x - hair.x) / (over.y - hair.y), Is.EqualTo(0.1f).Within(1e-3f), "on the line up from the head");
    }

    // ---- the tags of figures standing together -------------------------------------------------------------------------

    private static RemoteFigureTag Tag(float x, float y, float width, float depth) =>
        new RemoteFigureTag { Wanted = new Rect(x - width / 2f, y - 24f, width, 24f), Depth = depth };

    private static void Apart(IReadOnlyList<RemoteFigureTag> tags, string when)
    {
        for (int i = 0; i < tags.Count; i++)
            for (int k = i + 1; k < tags.Count; k++)
                Assert.That(tags[i].Box.Overlaps(tags[k].Box), Is.False, when + ": " + tags[i].Box + " " + tags[k].Box);
    }

    [Test]
    public void TagsOfFiguresStandingTogetherNeverOverlap()
    {
        // the review's picture: Rikku, Yuna, Wakka and a long name, 3 to 4 units apart
        var tags = new List<RemoteFigureTag> { Tag(860f, 254f, 46f, 30f), Tag(903f, 254f, 46f, 33f), Tag(890f, 220f, 58f, 37f), Tag(930f, 214f, 170f, 40f) };
        var nearest = tags[0];
        var wanted = nearest.Wanted;
        RemoteFigureTag.Arrange(tags, new List<Rect>(), 1280f, 720f);
        Apart(tags, "four together");
        Assert.That(nearest.Box, Is.EqualTo(wanted), "the nearest keeps its place");

        // all sixteen in one spot, at the top of the screen too
        foreach (float y in new[] { 500f, 60f, 5f })
        {
            tags.Clear();
            for (int i = 0; i < RemoteFigures.MaxTotal; i++) tags.Add(Tag(640f + i, y, 120f, 20f + i * 3f));
            RemoteFigureTag.Arrange(tags, new List<Rect>(), 1280f, 720f);
            var placed = tags.FindAll(t => t.Placed);
            Apart(placed, "sixteen at " + y);
            foreach (var t in placed)
            {
                Assert.That(t.Box.yMin >= 0f && t.Box.yMax <= 720f, Is.True, t.Box.ToString());
                Assert.That(Mathf.Abs(t.Box.y - t.Wanted.y), Is.LessThanOrEqualTo(4 * 26f), "no tag is more than four levels from its head");
            }
            for (int i = 0; i < 5; i++) Assert.That(tags[i].Placed, Is.True, "the nearest five have a place at " + y);
            if (y == 500f) Assert.That(placed.Count, Is.EqualTo(5), "its own place and four levels over it");
        }
    }

    [Test]
    public void ArrangingTagsAllocatesNothing()
    {
        var tags = new List<RemoteFigureTag>();
        for (int i = 0; i < RemoteFigures.MaxTotal; i++) tags.Add(Tag(640f + i, 300f, 120f, 60f - i * 3f));
        var taken = new List<Rect> { new Rect(600f, 250f, 40f, 50f) };
        RemoteFigureTag.Arrange(tags, taken, 1280f, 720f);
        RemoteFigureTag.Settle(tags, taken, 1280f, 720f);
        long before = System.GC.GetAllocatedBytesForCurrentThread();
        for (int k = 0; k < 200; k++)
        {
            for (int i = 0; i < tags.Count; i++) { tags[i].Depth = 20f + (i * 7 + k) % 16 * 3f; tags[i].Step(0.016f, false); }
            RemoteFigureTag.Arrange(tags, taken, 1280f, 720f);
            RemoteFigureTag.Settle(tags, taken, 1280f, 720f);
        }
        Assert.That(System.GC.GetAllocatedBytesForCurrentThread() - before, Is.EqualTo(0));
    }

    [Test]
    public void ATagStaysOnTheScreenAndOffTheLeadersHead()
    {
        var left = Tag(3f, 300f, 60f, 10f);
        var top = Tag(700f, 6f, 60f, 12f);
        var behind = Tag(840f, 262f, 46f, 40f);
        var head = new Rect(815f, 230f, 40f, 50f);
        var taken = new List<Rect> { head };
        RemoteFigureTag.Arrange(new List<RemoteFigureTag> { left, top, behind }, taken, 1280f, 720f);
        Assert.That(left.Box.xMin, Is.GreaterThanOrEqualTo(RemoteFigureTag.Pad));
        Assert.That(top.Box.yMin, Is.GreaterThanOrEqualTo(RemoteFigureTag.Pad));
        Assert.That(behind.Box.Overlaps(head), Is.False);
        Assert.That(behind.Box.yMax, Is.LessThanOrEqualTo(head.yMin));
    }

    [Test]
    public void TwoTagsAtTheSameDepthDoNotTradePlacesEveryFrame()
    {
        var a = Tag(640f, 300f, 60f, 30f);
        var b = Tag(645f, 300f, 60f, 30.2f);
        var tags = new List<RemoteFigureTag> { a, b };
        for (int i = 0; i < 10; i++)
        {
            a.Depth = 30f + (i % 2) * 0.4f;
            RemoteFigureTag.Arrange(tags, new List<Rect>(), 1280f, 720f);
            Assert.That(a.Box, Is.EqualTo(a.Wanted), "frame " + i);
        }
        a.Depth = 40f; // now it is really behind
        RemoteFigureTag.Arrange(tags, new List<Rect>(), 1280f, 720f);
        Assert.That(b.Box, Is.EqualTo(b.Wanted));
    }

    [Test]
    public void ATagMovesToItsPlaceSmoothlyAndStartsInIt()
    {
        var t = Tag(640f, 300f, 60f, 30f);
        var alone = new List<RemoteFigureTag> { t };
        var none = new List<Rect>();
        RemoteFigureTag.Arrange(alone, new List<Rect> { t.Wanted }, 1280f, 720f);
        t.Step(0.016f, true);
        Assert.That(t.Shift, Is.EqualTo(-26f).Within(0.01f), "a tag that appears is in its place at once");
        RemoteFigureTag.Arrange(alone, none, 1280f, 720f);
        t.Step(0.016f, false);
        Assert.That(t.Shift, Is.GreaterThan(-26f).And.LessThan(0f));
        for (int i = 0; i < 60; i++) t.Step(0.016f, false);
        Assert.That(t.Shift, Is.EqualTo(0f).Within(0.01f));
    }

    [Test]
    public void ATagWithoutAPlaceFadesWhereItIsAndComesBack()
    {
        var far = Tag(640f, 500f, 60f, 60f);
        var tags = new List<RemoteFigureTag> { far };
        var none = new List<Rect>();
        for (int i = 0; i < 60; i++) { RemoteFigureTag.Arrange(tags, none, 1280f, 720f); far.Step(0.016f, false); }
        Assert.That(far.Alpha, Is.GreaterThan(0.99f));

        for (int i = 0; i < 5; i++) tags.Add(Tag(640f, 500f, 60f, 20f + i * 3f));
        RemoteFigureTag.Arrange(tags, none, 1280f, 720f);
        float before = far.Shift;
        far.Step(0.016f, false);
        Assert.That(far.Placed, Is.False);
        Assert.That(far.Alpha, Is.GreaterThan(0.5f).And.LessThan(0.99f), "it fades, it does not vanish");
        Assert.That(far.Shift, Is.EqualTo(before), "and does not wander while it does");
        for (int i = 0; i < 60; i++) far.Step(0.016f, false);
        Assert.That(far.Gone, Is.True);

        tags.RemoveRange(0, 5);
        Assert.That(tags[0], Is.SameAs(far));
        RemoteFigureTag.Arrange(tags, none, 1280f, 720f);
        far.Step(0.016f, true);
        Assert.That(far.Gone, Is.False);
        for (int i = 0; i < 60; i++) far.Step(0.016f, false);
        Assert.That(far.Alpha, Is.GreaterThan(0.99f));
    }

    // ---- the tags of figures that cross ----------------------------------------------------------------------------------

    /// <summary>How far two rectangles lie on each other, the shorter way out; negative while they are apart.</summary>
    private static float Overlap(Rect a, Rect b) =>
        Mathf.Min(Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin), Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin));

    /// <summary>One frame of the stage's: arranged, moved on, settled. Every tag that is seen is clear of every other and of
    /// what is taken (the leader's head).</summary>
    private static void Frame(List<RemoteFigureTag> tags, List<Rect> taken, float dt, bool first, string when)
    {
        RemoteFigureTag.Arrange(tags, taken, 1280f, 720f);
        for (int i = 0; i < tags.Count; i++) tags[i].Step(dt, first);
        RemoteFigureTag.Settle(tags, taken, 1280f, 720f);
        for (int i = 0; i < tags.Count; i++)
        {
            if (!tags[i].Placed || tags[i].Alpha < 0.02f) continue;
            var a = tags[i].Drawn;
            for (int k = i + 1; k < tags.Count; k++)
            {
                if (!tags[k].Placed || tags[k].Alpha < 0.02f) continue;
                var b = tags[k].Drawn;
                Assert.That(Overlap(a, b), Is.LessThan(0.05f), when + ": " + a + " lies on " + b);
            }
            foreach (var r in taken) Assert.That(Overlap(a, r), Is.LessThan(0.05f), when + ": " + a + " lies on what is taken, " + r);
        }
    }

    private static void At(RemoteFigureTag t, float x, float y, float depth)
    {
        t.Wanted = new Rect(x - t.Wanted.width / 2f, y - 24f, t.Wanted.width, 24f);
        t.Depth = depth;
    }

    [Test]
    public void TagsOfFiguresThatCrossNeverLieOnEachOther([Values(240f, 600f, 1200f)] float speed, [Values(28f, 34f)] float depth,
        [Values(30, 60, 144)] int fps)
    {
        // one runs past one that stands, in front of it and behind it, at speeds (pixels a second) of the review's pictures
        var runner = Tag(300f, 200f, 60f, depth);
        var stands = Tag(660f, 204f, 50f, 31f);
        var tags = new List<RemoteFigureTag> { runner, stands };
        var none = new List<Rect>();
        float dt = 1f / fps, aside = 0f, faint = 0f;
        // sideways a tag is carried by the one it meets or eases back: no jump on top of that
        float most = Mathf.Max(speed * dt, RemoteFigureTag.MaxAside * (1f - Mathf.Exp(-dt / 0.06f))) + 0.5f;
        for (int i = 0; i * dt < 800f / speed + 0.5f; i++) // past it, then half a second at rest
        {
            At(runner, Mathf.Min(1100f, 300f + speed * i * dt), 200f, depth);
            Frame(tags, none, dt, i == 0, "frame " + i);
            float now = runner.Aside - stands.Aside;
            Assert.That(Mathf.Abs(now - aside), Is.LessThanOrEqualTo(most), "sideways in one frame, frame " + i);
            aside = now;
            float alpha = Mathf.Min(runner.Alpha, stands.Alpha);
            Assert.That(alpha, Is.GreaterThanOrEqualTo(faint), "no tag blinks, frame " + i);
            faint = alpha;
        }
        foreach (var t in tags)
        {
            Assert.That(t.Drawn.x, Is.EqualTo(t.Wanted.x).Within(0.1f), "over its head again");
            Assert.That(t.Drawn.y, Is.EqualTo(t.Wanted.y).Within(0.1f));
            Assert.That(t.Alpha, Is.GreaterThan(0.99f));
        }
    }

    [Test]
    public void ATagPassesTheLeadersHeadWithoutLyingOnItOrBlinking([Values(-1f, 0f, 60f)] float beside, [Values(150f, 300f, 600f)] float speed,
        [Values(30, 60, 144)] int fps)
    {
        // a figure runs past the leader, alone (-1) or past another that stands so many pixels from the leader
        var runner = Tag(340f, 304f, 60f, 54f);
        var tags = new List<RemoteFigureTag> { runner };
        if (beside >= 0f) tags.Add(Tag(640f + beside, 300f, 60f, 60f));
        var taken = new List<Rect> { new Rect(630f, 250f, 20f, 36f) };
        float dt = 1f / fps, faint = 0f, aside = 0f;
        float most = Mathf.Max(speed * dt, RemoteFigureTag.MaxAside * (1f - Mathf.Exp(-dt / 0.06f))) + 0.5f;
        for (int i = 0; i * dt < 600f / speed + 0.5f; i++)
        {
            At(runner, Mathf.Min(940f, 340f + speed * i * dt), 304f, 54f);
            Frame(tags, taken, dt, i == 0, "frame " + i);
            Assert.That(Mathf.Abs(runner.Aside - aside), Is.LessThanOrEqualTo(most), "sideways in one frame, frame " + i);
            aside = runner.Aside;
            Assert.That(runner.Alpha, Is.GreaterThanOrEqualTo(faint), "it does not blink, frame " + i);
            faint = runner.Alpha;
        }
        Assert.That(runner.Drawn.x, Is.EqualTo(runner.Wanted.x).Within(0.1f), "over its head again");
        Assert.That(runner.Drawn.y, Is.EqualTo(runner.Wanted.y).Within(0.1f));
    }

    [TestCase(3, 60)]
    [TestCase(7, 30)]
    [TestCase(7, 144)]
    public void TagsOfAGroupRunningInCirclesNeverLieOnEachOther(int count, int fps)
    {
        // the review's scene: figures standing, walking and running on circles 16 to 28 units wide, seen from 60 units
        var tags = new List<RemoteFigureTag>();
        for (int i = 0; i < count; i++) tags.Add(Tag(0f, 0f, 46f + 6f * i, 60f));
        var all = tags.ToArray(); // the list is sorted
        var none = new List<Rect>();
        for (int f = 0; f < 6 * fps; f++)
        {
            for (int i = 0; i < count; i++)
            {
                float r = 16f + 2f * i, a = i * 2f * Mathf.PI / count + f / (float)fps * (i % 3 == 0 ? 0f : i % 3 == 1 ? 12f : 40f) / r;
                float d = 60f + r * Mathf.Sin(a);
                At(all[i], 640f + 900f * r * Mathf.Cos(a) / d, 354f - 900f * (12f - 0.25f * (d - 60f)) / d, d);
            }
            Frame(tags, none, 1f / fps, f == 0, "frame " + f);
        }
    }

    [Test]
    public void StackedTagsKeepTheirOrderUntilTheFiguresAreClearlyTheOtherWayRound()
    {
        var a = Tag(640f, 300f, 60f, 30f);
        var b = Tag(645f, 300f, 50f, 33f);
        var tags = new List<RemoteFigureTag> { a, b };
        var none = new List<Rect>();
        const float dt = 1f / 60f;
        for (int i = 0; i < 240; i++)
        {
            b.Depth = 30f + 4.5f * Mathf.Cos(i * dt * 8f); // it goes round the other, from 4.5 behind to 4.5 in front
            Frame(tags, none, dt, i == 0, "frame " + i);
            Assert.That((a.Shift, b.Shift), Is.EqualTo((0f, -26f)), "frame " + i);
        }
        b.Depth = 23f; // now it is really in front
        for (int i = 0; i < 60; i++) Frame(tags, none, dt, false, "after the swap, frame " + i);
        Assert.That(b.Shift, Is.EqualTo(0f).Within(0.05f));
        Assert.That(a.Shift, Is.EqualTo(-26f).Within(0.05f));

        // side by side there is nothing to turn over: the nearer one comes first when they meet again
        At(b, 900f, 300f, 23f);
        Frame(tags, none, dt, false, "apart");
        At(b, 900f, 300f, 32f);
        Frame(tags, none, dt, false, "apart");
        Assert.That(tags[0], Is.SameAs(a));
        // and one that left and comes back is a new one
        b.Leave();
        At(b, 645f, 300f, 28f);
        RemoteFigureTag.Arrange(tags, none, 1280f, 720f);
        Assert.That(tags[0], Is.SameAs(b));
    }

    [Test]
    public void ATagHeldBesideAnotherStaysOnTheScreenAndOffTheLeadersHead()
    {
        // pushed to the right by a runner in front of it: once into the screen's edge, once into the leader's head
        foreach (var (x, head) in new[] { (1250f, new Rect(0f, 0f, 1f, 1f)), (660f, new Rect(690f, 190f, 40f, 60f)) })
        {
            var runner = Tag(x - 200f, 200f, 60f, 28f);
            var stands = Tag(x, 204f, 50f, 31f);
            var tags = new List<RemoteFigureTag> { runner, stands };
            var taken = new List<Rect> { head };
            const float dt = 1f / 60f;
            for (int i = 0; i < 40; i++)
            {
                At(runner, x - 200f + 10f * i, 200f, 28f);
                At(stands, x, 204f, 31f);
                Frame(tags, taken, dt, i == 0, "frame " + i);
                Assert.That(stands.Drawn.xMax, Is.LessThanOrEqualTo(1280f), "frame " + i);
                Assert.That(stands.Drawn.Overlaps(head), Is.False, "frame " + i);
            }
        }
    }

    // ---- cost ------------------------------------------------------------------------------------------------------------

    [Test]
    public void AFigureFarOutsideThePictureIsNotPosed()
    {
        var go = new GameObject("camera");
        try
        {
            var camera = go.AddComponent<Camera>();
            camera.fieldOfView = 45f; camera.aspect = 16f / 9f; camera.nearClipPlane = 0.5f; camera.farClipPlane = 1000f;
            var planes = new Plane[6];
            GeometryUtility.CalculateFrustumPlanes(camera, planes);
            Assert.That(RemoteFigureStage.InView(planes, new Vector3(0f, 0f, 100f)), Is.True, "in the picture");
            Assert.That(RemoteFigureStage.InView(planes, new Vector3(95f, 0f, 100f)), Is.True, "just beside it: its shadow may reach in");
            Assert.That(RemoteFigureStage.InView(planes, new Vector3(0f, 0f, -100f)), Is.False, "behind the camera");
            Assert.That(RemoteFigureStage.InView(planes, new Vector3(400f, 0f, 100f)), Is.False, "far to the side");
            Assert.That(RemoteFigureStage.InView(null, new Vector3(0f, 0f, -100f)), Is.True, "no camera known: drawn");
        }
        finally { Object.DestroyImmediate(go); }
    }

    [Test]
    public void TheKeptFloorAnswersAsTheWholeWalkMeshWithFewSearches()
    {
        FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
        try
        {
            var random = new System.Random(60);
            float N(float lo, float hi) => lo + (float)random.NextDouble() * (hi - lo);
            var tris = new Vector3[600 * 3];
            for (int i = 0; i < tris.Length; i += 3)
            {
                var c = new Vector3(N(-100f, 100f), N(-6f, 6f), N(-100f, 100f));
                for (int k = 0; k < 3; k++) tris[i + k] = c + new Vector3(N(-12f, 12f), N(-1f, 1f), N(-12f, 12f));
            }
            FFXU.Runtime.Rooms3D.WalkFloor.Set(tris, tris, tris.Length);
            var kept = new RemoteFigureFloor();
            var at = new Vector3(-60f, 0f, -60f);
            for (int i = 0; i < 800; i++)
            {
                if (i % 4 != 0) at += new Vector3(0.2f, Mathf.Sin(i * 0.05f) * 0.2f, 0.15f); // every fourth frame it stands
                bool has = RemoteFigureStage.FloorNear(at, out float y);
                Assert.That(kept.Near(at, out float k), Is.EqualTo(has), "frame " + i);
                Assert.That(k, Is.EqualTo(y), "frame " + i);
            }
            Assert.That(kept.Searches, Is.LessThan(40), "800 frames");
            FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
            Assert.That(kept.Near(at, out _), Is.False, "another floor is seen at once");
        }
        finally { FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest(); }
    }

    [Test]
    public void AHighDetailModelThatCannotBeMadeGivesWayToTheStandardOne()
    {
        Assert.That(RemoteFigures.WantedModel(2, true, false, ""), Is.EqualTo("c102"));
        Assert.That(RemoteFigures.WantedModel(2, true, false, "c102"), Is.EqualTo("c002"), "it could not be made");
        Assert.That(RemoteFigures.WantedModel(2, true, true, ""), Is.EqualTo("c002"), "it could not be read");
        Assert.That(RemoteFigures.WantedModel(3, true, false, "c102"), Is.EqualTo("c103"), "another member's is not the failed one");
        Assert.That(RemoteFigures.WantedModel(2, false, false, "c102"), Is.EqualTo("c002"));
    }

    [Test]
    public void AFiguresHeightIsTheTopOfItsSkinAsItsBonesPoseIt()
    {
        var root = new GameObject("figure");
        var mesh = new Mesh();
        try
        {
            root.transform.position = new Vector3(5f, 100f, -3f);
            var bone = new GameObject("head").transform;
            bone.SetParent(root.transform, false);
            bone.localPosition = new Vector3(0f, 14f, 0f);
            var body = new GameObject("skin");
            body.transform.SetParent(root.transform, false);
            body.transform.localRotation = Quaternion.Euler(90f, 0f, 0f); // the renderer's own turn does not count
            var skin = body.AddComponent<SkinnedMeshRenderer>();
            mesh.vertices = new[] { new Vector3(0f, 0f, 0f), new Vector3(1f, 3f, 0f), new Vector3(-1f, 1f, 0f) };
            mesh.triangles = new[] { 0, 1, 2 };
            var w = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
            mesh.boneWeights = new[] { w, w, w };
            mesh.bindposes = new[] { Matrix4x4.identity };
            skin.bones = new[] { bone };
            skin.sharedMesh = mesh;
            Assert.That(RemoteFigureStage.SkinTop(skin, 100f), Is.EqualTo(17f).Within(0.01f), "the hair is 3 over the head's bone");
            bone.localPosition = new Vector3(0f, 10f, 0f);
            Assert.That(RemoteFigureStage.SkinTop(skin, 100f), Is.EqualTo(13f).Within(0.01f), "posed lower");
            skin.enabled = false;
            Assert.That(RemoteFigureStage.SkinTop(skin, 100f), Is.Zero, "a part that is not drawn");
        }
        finally { Object.DestroyImmediate(root); Object.DestroyImmediate(mesh); }
    }
}
