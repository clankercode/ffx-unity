// FFXU (lane B600, mp-figures): the leader's walk-model state split out per figure (WalkFigurePose). The leader's picture
// must not change: a fixed run of moves, fades and a cut is posed by the split code and by the code as it was written for
// the leader alone (B514/B568, kept below as the reference), and every bone must come out the same on every frame. A
// second figure driven in between from other inputs must change nothing of the first.
#nullable enable
using System;
using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;

public sealed class WalkModelFigurePoseTests
{
    /// <summary>The leader's fade and keep loop exactly as StateView3D.WalkPose.cs had it before the split (805371eca).</summary>
    private sealed class Before
    {
        public int Source = -1;
        public string SourceModel = "";
        public Vector3[] LastPos = Array.Empty<Vector3>();
        public Quaternion[] LastRot = Array.Empty<Quaternion>();
        public Vector3[] LastScale = Array.Empty<Vector3>();
        public Vector3[] FromPos = Array.Empty<Vector3>();
        public Quaternion[] FromRot = Array.Empty<Quaternion>();
        public Vector3[] FromScale = Array.Empty<Vector3>();
        public bool HasLast, Fading;
        public double FadeStart;
        public float FadeSeconds;

        public void Size(int count)
        {
            if (LastPos.Length == count) return;
            LastPos = new Vector3[count]; LastRot = new Quaternion[count]; LastScale = new Vector3[count];
            FromPos = new Vector3[count]; FromRot = new Quaternion[count]; FromScale = new Vector3[count];
            HasLast = false;
            Fading = false;
        }

        public void Show(int source, string sourceModel, bool cut, double drawnTime, float fadeSeconds)
        {
            bool changed = source != Source || !string.Equals(sourceModel, SourceModel, StringComparison.Ordinal);
            if (changed)
            {
                if (HasLast && !cut && Source >= 0)
                {
                    Array.Copy(LastPos, FromPos, LastPos.Length);
                    Array.Copy(LastRot, FromRot, LastRot.Length);
                    Array.Copy(LastScale, FromScale, LastScale.Length);
                    Fading = true;
                    FadeStart = drawnTime;
                    FadeSeconds = fadeSeconds;
                }
                else Fading = false;
                Source = source;
                SourceModel = sourceModel;
            }
            else if (cut) Fading = false;
        }

        public void Finish(StateView3D.BoneDriver bones, double drawnTime)
        {
            int count = bones.BoneCount;
            float w = Fading ? WalkModel.FadeWeight(drawnTime - FadeStart, FadeSeconds) : 1f;
            if (w >= 1f) Fading = false;
            for (int i = 0; i < count; i++)
            {
                var t = bones.BoneTransform(i);
                if (t == null) continue;
                if (Fading)
                {
                    t.GetLocalPositionAndRotation(out var lp, out var lr);
                    lp = Vector3.LerpUnclamped(FromPos[i], lp, w);
                    lr = Quaternion.Slerp(FromRot[i], lr, w);
                    t.SetLocalPositionAndRotation(lp, lr);
                    t.localScale = Vector3.LerpUnclamped(FromScale[i], t.localScale, w);
                }
                t.GetLocalPositionAndRotation(out LastPos[i], out LastRot[i]);
                LastScale[i] = t.localScale;
            }
            HasLast = true;
        }
    }

    /// <summary>A two-second clip of the 5-bone walker whose bones all turn, at a pace of its own.</summary>
    private static ReserveIdle.Clip Moving(float degreesPerFrame)
    {
        const int frames = 60, bones = 5;
        var rest = new[] { new Vector3(0f, -8f, 0f), new Vector3(1.5f, -3f, 0f), new Vector3(2f, 0f, 0f), new Vector3(2f, 0f, 0f), new Vector3(0.5f, 0f, 0f) };
        var v = new float[frames * bones * ReserveIdle.Clip.Stride];
        for (int f = 0; f < frames; f++)
            for (int b = 0; b < bones; b++)
            {
                int o = (f * bones + b) * ReserveIdle.Clip.Stride;
                var r = Quaternion.AngleAxis(Mathf.Sin(f * 0.2f + b) * degreesPerFrame, b % 2 == 0 ? Vector3.forward : Vector3.up);
                v[o] = rest[b].x; v[o + 1] = rest[b].y; v[o + 2] = rest[b].z;
                v[o + 3] = r.x; v[o + 4] = r.y; v[o + 5] = r.z; v[o + 6] = r.w;
                v[o + 7] = v[o + 8] = v[o + 9] = 1f;
            }
        return new ReserveIdle.Clip(frames, bones, 30f, v);
    }

    /// <summary>The run's source on frame <paramref name="i"/> (60 frames a second): stand, walk, run, a scripted motion, a cut, walk.</summary>
    private static (int Source, string Model, bool Cut) At(int i) => i switch
    {
        < 20 => (0x100a, "c002", false),
        < 45 => (0x1045, "c002", false),
        < 50 => (0x1044, "c002", false), // changes again inside the last fade
        < 90 => (0, "", false),
        90 => (0x1045, "c002", true),
        _ => (0x1045, "c002", false),
    };

    [Test]
    public void TheLeadersPictureIsUnchangedByTheSplit([Values(false, true)] bool withAnotherFigure)
    {
        var a = new GameObject("b600-before");
        var b = new GameObject("b600-after");
        var c = new GameObject("b600-other");
        try
        {
            var poseA = ReserveIdleTests.OwnTrackRig(a, out var drvA, out _, out _, out _);
            var poseB = ReserveIdleTests.OwnTrackRig(b, out var drvB, out _, out _, out _);
            var poseC = ReserveIdleTests.OwnTrackRig(c, out var drvC, out _, out _, out _);
            var clips = new[] { Moving(5f), Moving(25f), Moving(40f), Moving(70f) };
            ReserveIdle.Clip ClipOf(int source) => source switch { 0x100a => clips[0], 0x1045 => clips[1], 0x1044 => clips[2], _ => clips[3] };
            var before = new Before();
            before.Size(drvA.BoneCount);
            var after = new WalkFigurePose();
            var other = new WalkFigurePose();
            var instB = new ClassicLibrary.Instance(b);
            var instC = new ClassicLibrary.Instance(c);
            int faded = 0;
            for (int i = 0; i < 130; i++)
            {
                double time = 10.0 + i / 60.0;
                var (source, model, cut) = At(i);
                before.Show(source, model, cut, time, WalkModel.FadeSeconds(8));
                poseA.Evaluate(ClipOf(source), (float)(time % 2.0), drvA);
                before.Finish(drvA, time);

                after.Bind(instB, drvB.BoneCount);
                after.Show(source, model, cut, time, WalkModel.FadeSeconds(8));
                poseB.Evaluate(ClipOf(source), (float)(time % 2.0), drvB);
                if (withAnotherFigure)
                {
                    other.Bind(instC, drvC.BoneCount);
                    other.Show(i / 7 % 3 + 1, "c005", i % 31 == 0, time, 0.1f);
                    poseC.Evaluate(clips[i / 7 % 3], (float)(i * 0.05 % 2.0), drvC);
                    other.Finish(drvC, time);
                }
                after.Finish(drvB, time);
                if (after.Fading) faded++;

                Assert.That(after.Fading, Is.EqualTo(before.Fading), "frame " + i);
                for (int k = 0; k < drvA.BoneCount; k++)
                {
                    var ta = drvA.BoneTransform(k);
                    var tb = drvB.BoneTransform(k);
                    Assert.That(tb.localPosition, Is.EqualTo(ta.localPosition), $"frame {i} bone {k} position");
                    Assert.That(tb.localRotation.Equals(ta.localRotation), Is.True, $"frame {i} bone {k} rotation");
                    Assert.That(tb.localScale, Is.EqualTo(ta.localScale), $"frame {i} bone {k} scale");
                }
            }
            Assert.That(faded, Is.GreaterThan(30), "the run fades");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(a);
            UnityEngine.Object.DestroyImmediate(b);
            UnityEngine.Object.DestroyImmediate(c);
        }
    }

    /// <summary>Yunalesca has one clip for the leader's walk and run. His run begins at a time of its own, so her pose jumps in the
    /// clip there: it is faded like a change of clip. A figure whose clip simply goes on (no move given) is not.</summary>
    [Test]
    public void AnotherMoveInTheSameClipFadesToo()
    {
        var a = new GameObject("walk-is-run");
        try
        {
            var pose = ReserveIdleTests.OwnTrackRig(a, out var drv, out _, out _, out _);
            var st = new WalkFigurePose();
            var inst = new ClassicLibrary.Instance(a);
            var clip = Moving(40f);
            void Frame(double t, WalkModel.Move move, bool cut = false)
            {
                st.Bind(inst, drv.BoneCount);
                st.Show(0x100d, "n248", cut, t, 0.2f, move);
                pose.Evaluate(clip, 0f, drv);
                st.Finish(drv, t);
            }
            Frame(0.0, WalkModel.Move.Walk);
            Frame(0.1, WalkModel.Move.Walk);
            Assert.That(st.Fading, Is.False, "the walk goes on");
            Frame(0.2, WalkModel.Move.Run);
            Assert.That(st.Fading, Is.True, "the run begins");
            Frame(0.3, WalkModel.Move.Run);
            Frame(0.5, WalkModel.Move.Run);
            Assert.That(st.Fading, Is.False, "and is there");
            Frame(0.6, WalkModel.Move.Walk, cut: true);
            Assert.That(st.Fading, Is.False, "a cut snaps");
        }
        finally { UnityEngine.Object.DestroyImmediate(a); }
    }

    [Test]
    public void AnotherInstanceOrADropStartsWithoutAFade()
    {
        var a = new GameObject("b600-bind");
        try
        {
            var pose = ReserveIdleTests.OwnTrackRig(a, out var drv, out _, out _, out _);
            var st = new WalkFigurePose();
            var one = new ClassicLibrary.Instance(a);
            var two = new ClassicLibrary.Instance(a);
            var clip = Moving(20f);
            void Frame(ClassicLibrary.Instance inst, int source, double t)
            {
                st.Bind(inst, drv.BoneCount);
                st.Show(source, "c002", false, t, 0.2f);
                pose.Evaluate(clip, 0f, drv);
                st.Finish(drv, t);
            }
            Frame(one, 1, 0.0);
            Frame(one, 2, 0.1);
            Assert.That(st.Fading, Is.True, "a change of source fades");
            Frame(two, 3, 0.15);
            Assert.That(st.Fading, Is.False, "another instance has no last pose to fade from");
            st.Drop();
            Frame(two, 1, 0.2);
            Assert.That(st.Fading, Is.False, "a figure that was not drawn comes back without a fade");
        }
        finally { UnityEngine.Object.DestroyImmediate(a); }
    }
}
