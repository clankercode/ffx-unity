// FFXU (lane mp-fiends-host): how a fiend stands on the ground (FiendSeat): its lowest point over the whole stance rests on
// the floor, whatever its model is made of, one that is over the ground stays there, and its tag hangs over all of it.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.Field;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class RemoteFigureFiendSeatTests
{
    /// <summary>A model as the stage has it while it is measured: turned over (the files' y points down), not shown yet, under
    /// a figure that stands somewhere in the room.</summary>
    private sealed class Made : IDisposable
    {
        public readonly GameObject Figure = new GameObject("figure");
        public readonly ClassicLibrary.Instance Model;
        private readonly List<Mesh> _meshes = new List<Mesh>();
        private int _bones;

        public Made()
        {
            Figure.transform.SetPositionAndRotation(new Vector3(30f, 100f, -7f), Quaternion.Euler(0f, 40f, 0f));
            var root = new GameObject("m001");
            root.SetActive(false);
            root.transform.SetParent(Figure.transform, false);
            root.transform.localRotation = Quaternion.Euler(0f, 0f, 180f);
            Model = new ClassicLibrary.Instance(root);
        }

        private Mesh Strip(float low, float high)
        {
            var mesh = new Mesh
            {
                vertices = new[] { new Vector3(0f, -low, 0f), new Vector3(1f, -high, 0f), new Vector3(-1f, -(low + high) / 2f, 1f) },
                triangles = new[] { 0, 1, 2 },
            };
            mesh.RecalculateBounds();
            _meshes.Add(mesh);
            return mesh;
        }

        /// <summary>A skinned part from <paramref name="low"/> to <paramref name="high"/> over a bone of its own.</summary>
        public SkinnedMeshRenderer Skin(float low, float high)
        {
            var bone = new GameObject("SkeletonNode_" + _bones++).transform;
            bone.SetParent(Model.Root.transform, false);
            var mesh = Strip(low, high);
            var w = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
            mesh.boneWeights = new[] { w, w, w };
            mesh.bindposes = new[] { Matrix4x4.identity };
            var skin = new GameObject("skin").AddComponent<SkinnedMeshRenderer>();
            skin.transform.SetParent(Model.Root.transform, false);
            skin.bones = new[] { bone };
            skin.sharedMesh = mesh;
            Model.Parts.Add(new ClassicLibrary.Part(skin, mesh, MeshExtras.OfModel(0), 0, 0));
            return skin;
        }

        /// <summary>A part without a skin.</summary>
        public MeshRenderer Solid(float low, float high)
        {
            var go = new GameObject("solid");
            go.transform.SetParent(Model.Root.transform, false);
            var mesh = Strip(low, high);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            Model.Parts.Add(new ClassicLibrary.Part(r, mesh, MeshExtras.OfModel(Model.Parts.Count), 0, 0));
            return r;
        }

        public FiendSeat Seat(ReserveIdle.Clip? stance, out StateView3D.BoneDriver bones)
        {
            bones = new StateView3D.BoneDriver(Model);
            var seat = new FiendSeat(stance);
            for (int steps = 1; !seat.Done; steps++)
            {
                Assert.That(steps, Is.LessThanOrEqualTo(FiendSeat.MostPoses), "it is never done");
                seat.Step(Model, bones);
            }
            return seat;
        }

        public void Dispose()
        {
            Object.DestroyImmediate(Figure);
            foreach (var m in _meshes) Object.DestroyImmediate(m);
        }
    }

    /// <summary>A stance that holds its one bone at <paramref name="up"/>(frame) over the root.</summary>
    private static ReserveIdle.Clip Stance(int frames, Func<int, float> up)
    {
        var v = new float[frames * ReserveIdle.Clip.Stride];
        for (int f = 0; f < frames; f++)
        {
            int o = f * ReserveIdle.Clip.Stride;
            v[o + 1] = -up(f);
            v[o + 6] = v[o + 7] = v[o + 8] = v[o + 9] = 1f;
        }
        return new ReserveIdle.Clip(frames, 1, 30f, v);
    }

    [Test]
    public void AStanceThatReachesIntoTheGroundIsRaisedByItsLowestPoint()
    {
        using var made = new Made();
        var skin = made.Skin(-4f, 10f);
        // lowest between a third and two thirds of the loop: a look at three frames would miss 1.5 units of it
        float Up(int f) => 3f - 6f * Mathf.Sin(2f * Mathf.PI * (f / 50f - 0.25f));
        var stance = Stance(50, Up);
        var seat = made.Seat(stance, out var bones);
        Assert.That(seat.Raise, Is.EqualTo(7f).Within(0.1f), "the bone comes down to 3 under the root, the body is 4 more");
        Assert.That(seat.Height, Is.EqualTo(7f + 9f + 10f).Within(0.1f), "the tag hangs over the highest it reaches");
        for (int f = 0; f < 50; f++)
        {
            RemoteFigureStage.PoseFiend(bones, stance, f / 30.0);
            float bone = skin.bones[0].position.y - made.Figure.transform.position.y;
            Assert.That(bone - 4f + seat.Raise, Is.GreaterThan(-0.5f), "frame " + f);
        }
    }

    [Test]
    public void OneThatIsOverTheGroundIsLeftThere()
    {
        using var made = new Made();
        made.Skin(-4f, 10f);
        var seat = made.Seat(Stance(30, f => 18f + f % 2), out _);
        Assert.That(seat.Raise, Is.Zero, "a flyer is not pulled down");
        Assert.That(seat.Height, Is.EqualTo(29f).Within(0.01f));
        seat = made.Seat(Stance(30, _ => 4f), out _);
        Assert.That(seat.Raise, Is.EqualTo(0f).Within(1e-3f), "feet at the root stay at the root");
        Assert.That(seat.Height, Is.EqualTo(14f).Within(0.01f));
    }

    [Test]
    public void ARestPoseStandsOnTheGroundToo()
    {
        using var made = new Made();
        made.Skin(-8f, 6f); // its origin is at its hips (m248, m249, m250)
        var seat = made.Seat(null, out _);
        Assert.That(seat.Raise, Is.EqualTo(8f).Within(1e-3f));
        Assert.That(seat.Height, Is.EqualTo(14f).Within(1e-3f));
        using var over = new Made();
        over.Skin(2f, 16f);
        seat = over.Seat(null, out _);
        Assert.That(seat.Raise, Is.Zero, "one that hangs in the air is left there");
        Assert.That(seat.Height, Is.EqualTo(16f).Within(1e-3f));
    }

    [Test]
    public void AModelWithoutASkinStandsOnTheGroundUnderItsTag()
    {
        using var tall = new Made();
        tall.Solid(0f, 27f);
        var seat = tall.Seat(null, out _);
        Assert.That(seat.Raise, Is.EqualTo(0f).Within(1e-3f));
        Assert.That(seat.Height, Is.EqualTo(27f).Within(1e-3f), "not 1");
        using var doll = new Made(); // m257, m260, m261: 24 loose parts round their middle
        doll.Solid(-2.2f, 0f);
        doll.Solid(-0.5f, 2.2f);
        seat = doll.Seat(null, out _);
        Assert.That(seat.Raise, Is.EqualTo(2.2f).Within(1e-3f));
        Assert.That(seat.Height, Is.EqualTo(4.4f).Within(1e-3f));
        using var mixed = new Made(); // m132: a body with a skin and a weapon without
        mixed.Skin(-3f, 12f);
        mixed.Solid(-5f, 15f);
        seat = mixed.Seat(Stance(10, _ => 1f), out _);
        Assert.That(seat.Raise, Is.EqualTo(5f).Within(1e-3f));
        Assert.That(seat.Height, Is.EqualTo(20f).Within(1e-3f));
    }

    [Test]
    public void ATiltedPartIsMeasuredByWhatIsDrawnAndNotByItsBox()
    {
        using var made = new Made();
        var part = made.Solid(-10f, 10f);
        part.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);
        float low = float.MaxValue, high = float.MinValue;
        foreach (var p in part.GetComponent<MeshFilter>().sharedMesh.vertices)
        {
            float y = part.transform.TransformPoint(p).y - made.Figure.transform.position.y;
            low = Mathf.Min(low, y);
            high = Mathf.Max(high, y);
        }
        var seat = made.Seat(null, out _);
        Assert.That(seat.Raise, Is.EqualTo(-low).Within(1e-3f));
        Assert.That(seat.Height, Is.EqualTo(high - low).Within(1e-3f));
    }

    [Test]
    public void WhatIsNotDrawnOrHasNoSizeCountsForNothing()
    {
        using var made = new Made();
        made.Solid(-1f, 6f);
        made.Solid(-90f, 90f).enabled = false;
        made.Skin(-80f, 80f).enabled = false;
        var broken = made.Solid(0f, 1f).GetComponent<MeshFilter>().sharedMesh;
        broken.vertices = new[] { new Vector3(0f, float.NaN, 0f), new Vector3(0f, float.PositiveInfinity, 0f), new Vector3(0f, float.NegativeInfinity, 0f) };
        var seat = made.Seat(null, out _);
        Assert.That(seat.Raise, Is.EqualTo(1f).Within(1e-3f));
        Assert.That(seat.Height, Is.EqualTo(7f).Within(1e-3f));
        using var none = new Made();
        seat = none.Seat(null, out _);
        Assert.That((seat.Raise, seat.Height), Is.EqualTo((0f, 1f)), "nothing to see: its tag is over the ground");
        using var dot = new Made();
        dot.Solid(0f, 0f); // the files' placeholders are one triangle without a size
        seat = dot.Seat(null, out _);
        Assert.That(seat.Height, Is.EqualTo(1f));
    }

    [Test]
    public void TheHeightOfAFigureCountsPartsWithoutASkin()
    {
        using var made = new Made();
        made.Solid(0f, 27f);
        var bones = new StateView3D.BoneDriver(made.Model);
        Assert.That(RemoteFigureStage.HeightOf(made.Figure.transform, made.Model, bones), Is.EqualTo(27f).Within(1e-3f));
        made.Skin(0f, 30f);
        bones = new StateView3D.BoneDriver(made.Model);
        Assert.That(RemoteFigureStage.HeightOf(made.Figure.transform, made.Model, bones), Is.EqualTo(30f).Within(1e-3f));
    }

    [Test]
    public void ALongStanceIsLookedAtAFewPosesAtATime()
    {
        using var made = new Made();
        made.Skin(0f, 10f);
        var bones = new StateView3D.BoneDriver(made.Model);
        foreach (var (frames, poses) in new[] { (120, FiendSeat.MostPoses), (10, 10), (1, 1) })
        {
            var seat = new FiendSeat(Stance(frames, _ => 0f));
            int steps = 0;
            while (!seat.Done && steps < 1000) { seat.Step(made.Model, bones); steps++; }
            Assert.That(steps, Is.EqualTo(poses), frames + " frames: one pose a step, so no frame of the game waits for all of them");
        }
    }
}
