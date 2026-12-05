// FFXU (lane B27, game-frames): the recorder's step measure (and, with the drawing work, the time and blend logic).
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Effects;
using NUnit.Framework;
using UnityEngine;

public sealed class GameFramesTests
{
    // ---- the recorder's step measure ----------------------------------------------------------------------------------

    [Test]
    public void TheStepMeasureCountsStillFramesWhileMoving()
    {
        // moving every frame: never still
        var smooth = new List<Vector3>();
        for (int i = 0; i < 20; i++) smooth.Add(new Vector3(i, 0, 0));
        Assert.AreEqual(0, GameFramesTest.StillShare(smooth, 1e-4f).Still);
        // moving every other frame (30 Hz drawn at 60): half the moving frames still
        var stepped = new List<Vector3>();
        for (int i = 0; i < 20; i++) stepped.Add(new Vector3(i / 2, 0, 0));
        var (still, moving) = GameFramesTest.StillShare(stepped, 1e-4f);
        Assert.Greater(moving, 0);
        Assert.AreEqual(.5, still / (double)moving, .1);
        // standing still: no moving frames at all
        var standing = new List<Vector3>();
        for (int i = 0; i < 20; i++) standing.Add(Vector3.one);
        Assert.AreEqual(0, GameFramesTest.StillShare(standing, 1e-4f).Moving);
    }
}
