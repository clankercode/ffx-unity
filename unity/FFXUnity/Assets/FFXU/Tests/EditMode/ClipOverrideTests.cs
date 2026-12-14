// FFXU (lane B172, anim-clip-overrides): the clip registry, sampler, cross-fade and the clip layer through the real
// PoseBatch on the stand-in (spec 2026-12-07 §4.3, §4.4). Clips made here; no game data.
#nullable enable
using System;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Animation;
using NUnit.Framework;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using Object = UnityEngine.Object;

namespace FFXU.Tests.EditMode
{
    public class ClipOverrideTests
    {
        [TearDown]
        public void TearDown()
        {
            ClipOverrides.ResetForTest();
            RigMaps.ResetForTest();
        }

        /// <summary>A clip of one track turning <paramref name="bone"/> about z by up to <paramref name="degrees"/>.</summary>
        private static AnimClip Swing(string bone = CanonicalRig.RightUpperArm, int frames = 8, float degrees = 60f, bool loop = true)
        {
            var rot = new quaternion[frames];
            for (int f = 0; f < frames; f++)
                rot[f] = quaternion.AxisAngle(new float3(0, 0, 1), math.radians(degrees) * math.sin(2 * math.PI * f / frames));
            var clip = AnimClip.Create("swing", 30f, frames, loop, new[] { bone }, rot, null, out var error);
            Assert.IsNotNull(clip, error);
            return clip!;
        }

        private static Actor Motion(uint motion, float frame, float start = 0, float length = 24, ushort hokan = 4, ushort left = 0,
            bool done = true, short loopsLeft = 0)
        {
            var a = new Actor
            {
                Slot = 1, Model = "c001", Drawn = true, Alpha = 1f, Motion = motion, MotionFrame = frame, MotionSpeed = 1f,
                MotionStart = start, MotionEnd = start + length - 1f / 256f, MotionLength = length, MotionHokan = hokan,
                MotionHokanLeft = left, Flags = done ? MotionBlendSelfTest.BlendDoneFlag : 0u, MotionLoopsLeft = loopsLeft,
            };
            a.World[0] = a.World[5] = a.World[10] = a.World[15] = 1f;
            return a;
        }

        // ---- the registry ----

        [Test]
        public void ModelNamesAndCharacterIdsRoundTripAsTheGameNamesThem()
        {
            Assert.That(ClipOverrides.CharacterOfModel("c001"), Is.EqualTo(0x0001u));
            Assert.That(ClipOverrides.CharacterOfModel("k004"), Is.EqualTo(0x6004u));
            Assert.That(ClipOverrides.CharacterOfModel("n172"), Is.EqualTo(0x20acu));
            foreach (var m in new[] { "c001", "m123", "n172", "s005", "w010", "f099", "k004" })
                Assert.That(ClipOverrides.ModelOfCharacter(ClipOverrides.CharacterOfModel(m)), Is.EqualTo(m));
            Assert.That(ClipOverrides.CharacterOfModel("x001"), Is.EqualTo(0u));
            Assert.That(ClipOverrides.ModelOfCharacter(0x7001), Is.EqualTo(""));
        }

        [Test]
        public void ARegistrationIsKeyedByTheWholeMotionAndOwnedByItsMod()
        {
            int id = ClipOverrides.Register("a", "c001", 0x1040, Swing(), true, 0, null, out var error);
            Assert.That(id, Is.GreaterThan(0), error);
            Assert.IsNotNull(ClipOverrides.For(0x00011040u));
            Assert.IsNull(ClipOverrides.For(0x00021040u), "Yuna's 0x1040 is hers");
            Assert.IsNull(ClipOverrides.For(0x00011093u));
            Assert.That(ClipOverrides.Register("b", "c001", 0x1040, Swing(), true, 0, null, out error), Is.EqualTo(0));
            Assert.That(error, Does.Contain("already replaced by mod a"));
            int again = ClipOverrides.Register("a", "c001", 0x1040, Swing(frames: 16), true, 0, null, out error);
            Assert.That(again, Is.EqualTo(id), "the same mod replaces its own under the same id: one handle to clear");
            Assert.That(ClipOverrides.Count, Is.EqualTo(1));
            Assert.That(ClipOverrides.Clear("b", again), Is.False, "another mod's id is not cleared");
            Assert.That(ClipOverrides.ClearOwner("a"), Is.EqualTo(1));
            Assert.That(ClipOverrides.Count, Is.EqualTo(0));
            Assert.IsNull(ClipOverrides.For(0x00011040u));
        }

        [Test]
        public void ClipsAreCheckedAndCopiedOnceIntoOneNativeArray()
        {
            Assert.IsNull(AnimClip.Create("x", 30, 2, true, new[] { "Tentacle" }, new quaternion[2], null, out var e1));
            Assert.That(e1, Does.Contain("canonical person bone"));
            Assert.IsNull(AnimClip.Create("x", 30, 2, true, new[] { "Hips", "Hips" }, new quaternion[4], null, out var e2));
            Assert.That(e2, Does.Contain("two tracks"));
            Assert.IsNull(AnimClip.Create("x", 30, 2, true, new[] { "Hips" }, new quaternion[2], null, out var e3), "zero quaternions");
            Assert.That(e3, Does.Contain("not a rotation"));
            Assert.IsNull(AnimClip.Parse("{\"format\":2}", "x", out var e4));
            Assert.That(e4, Does.Contain("format"));
            Assert.IsNull(AnimClip.Create("x", 0, 2, true, new[] { "Hips" }, new quaternion[2], null, out _));

            ClipOverrides.Register("a", "c001", 0x1040, Swing(frames: 8), true, 0, null, out _);
            ClipOverrides.Register("a", "c001", 0x1093, Swing(frames: 6), true, 0, null, out _);
            var native = ClipOverrides.Native;
            Assert.That(native.Length, Is.EqualTo(14));
            var r = ClipOverrides.For(0x00011093u)!;
            Assert.That(native[r.Start + 2].value, Is.EqualTo(r.Clip.Rotations[2].value));
            Assert.IsTrue(ReferenceEquals(native.GetType(), ClipOverrides.Native.GetType()));
        }

        [Test]
        public void MalformedClipFilesAreRefusedWithAReason()
        {
            string One(string rotations) => "{\"format\":1,\"rig\":\"person\",\"fps\":30,\"frames\":1,\"tracks\":[{\"bone\":\"Hips\",\"rotations\":" + rotations + "}]}";
            Assert.IsNotNull(AnimClip.Parse(One("[0,0,0,1]"), "ok", out var ok), ok);
            var bad = new (string Json, string Why)[]
            {
                (One("[NaN,0,0,1]"), "NaN"), (One("[Infinity,0,0,1]"), "infinity"),
                (One("[1e39,0,0,1]"), "a number too large for a float"), (One("[0,0,0,0]"), "a zero quaternion"),
                (One("[0,0,0,2.5]"), "not a unit turn"), (One("[[0,0,0,1]]"), "a nested array"),
                (One("[0,0,0]"), "a short track"), (One("[0,0,0,1,0,0,0,1]"), "a long track"),
                (One("[0,0,0,1e]"), "a broken number"), (One("[0,0,0,1,]"), "a trailing comma"),
                ("{\"format\":1,\"rig\":\"person\",\"fps\":30,\"frames\":99999999999,\"tracks\":[]}", "a frame count too large for an int"),
                ("{\"format\":1,\"rig\":\"person\",\"fps\":30,\"frames\":1,\"tracks\":[null]}", "an empty track"),
                ("{\"format\":1,\"rig\":\"person\",\"fps\":30,\"frames\":1,\"tracks\":[{\"bone\":\"Hips\",\"rotations\":null}]}", "no rotations"),
                ("{\"format\":1,\"rig\":\"person\",\"fps\":1e39,\"frames\":1,\"tracks\":[{\"bone\":\"Hips\",\"rotations\":[0,0,0,1]}]}", "fps too large"),
                ("{\"format\":1,\"rig\":\"person\",\"fps\":30,\"frames\":1,\"tracks\":[{\"bone\":\"Hips\",\"rotations\":[0,0,0,1]}],\"hips_position\":[1e39,0,0]}", "a place too large"),
                ("[]", "an array"), ("\"x\"", "a string"), ("5", "a number"), ("", "nothing"), ("{", "cut short"),
                ("{}{}", "two objects"), (One("[0,0,0,1]") + "x", "trailing text"),
            };
            foreach (var (json, why) in bad)
            {
                AnimClip? clip = null;
                string error = "";
                Assert.DoesNotThrow(() => clip = AnimClip.Parse(json, "bad", out error), why);
                Assert.IsNull(clip, why + ": refused");
                Assert.That(error, Is.Not.Empty, why + ": with a reason");
            }
        }

        [Test]
        public void ADeeplyNestedClipFileIsRefusedNotFatal()
        {
            // a clip nests four deep at most; this is a million (JsonUtility is native, and recursive)
            string json = "{\"format\":1,\"x\":" + new string('[', 1_000_000) + new string(']', 1_000_000) + "}";
            AnimClip? clip = null;
            string error = "";
            Assert.DoesNotThrow(() => clip = AnimClip.Parse(json, "deep", out error));
            Assert.IsNull(clip);
            Assert.That(error, Does.Contain("nested too deep"), "refused before the parser, which overflows the stack here");
        }

        // ---- the sampler ----

        [Test]
        public void TheClipIsStretchedToTheGamesMotionAndLoopsWithoutAStep()
        {
            // a 24-frame game motion played by a 48-frame clip: twice the clip's frames per game frame
            Assert.That(ClipSampling.ClipFrame(6f, 0f, 24f, 48, 30f, true), Is.EqualTo(12f).Within(1e-4));
            Assert.That(ClipSampling.ClipFrame(23.5f, 0f, 24f, 48, 30f, true), Is.EqualTo(47f).Within(1e-4));
            Assert.That(ClipSampling.ClipFrame(24f, 0f, 24f, 48, 30f, true), Is.EqualTo(0f).Within(1e-4), "wraps");
            // not looping: the last frame holds
            Assert.That(ClipSampling.ClipFrame(30f, 0f, 24f, 48, 30f, false), Is.EqualTo(47f).Within(1e-4));
            // a span that starts later
            Assert.That(ClipSampling.ClipFrame(14f, 10f, 8f, 16, 30f, true), Is.EqualTo(8f).Within(1e-4));
            // between the last and first key of a loop the sampler blends them, no jump
            ClipSampling.Index(7.5f, 8, true, out int i0, out int i1, out float t);
            Assert.That((i0, i1), Is.EqualTo((7, 0)));
            Assert.That(t, Is.EqualTo(0.5f).Within(1e-5));
        }

        [Test]
        public void ThePlannedClipFrameFollowsTheBlendedGameFrameAcrossALoop()
        {
            var st = new ClipLayerState();
            var reg = Reg(Swing(frames: 48));
            var task = new ClipLayerTask();
            float last = -1f;
            int wraps = 0;
            // ×1 updates: frame 20, 21, 22, 23, 0, 1 (the game's loop), eight drawn frames per update
            float[] frames = { 20, 21, 22, 23, 0, 1, 2 };
            for (int u = 1; u < frames.Length; u++)
            {
                var prev = Motion(0x00011093, frames[u - 1]);
                var cur = Motion(0x00011093, frames[u]);
                for (int k = 0; k < 8; k++)
                {
                    float alpha = k / 8f;
                    Assert.IsTrue(st.Plan(reg, cur, prev, u, alpha, false, 1f, ref task));
                    float f = task.Frame;
                    if (last >= 0 && f < last) { Assert.That(last - f, Is.GreaterThan(40f), $"only the wrap steps back ({last} → {f})"); wraps++; }
                    else if (last >= 0) Assert.That(f - last, Is.LessThan(0.5f), "no jumps");
                    last = f;
                }
            }
            Assert.That(wraps, Is.EqualTo(1));
        }

        [Test]
        public void AShortLoopStepsForwardAtEveryPhase()
        {
            // the game's step between two updates is its speed over the span: a 6-frame loop stepping 4 frames (5 → 3) is a
            // step forward past half its length, and a 4-frame loop stepping 4 shows no change in the frame number at all
            var reg = Reg(Swing(frames: 24));
            var task = new ClipLayerTask();
            float worst = 0f;
            foreach (var (length, step) in new[] { (24f, 0f), (24f, 1f), (24f, 4f), (8f, 4f), (6f, 4f), (4f, 4f), (2f, 4f), (3f, 2f) })
            {
                for (int f0 = 0; f0 < (int)length; f0++)
                {
                    float f1 = (f0 + step) % length;
                    var st = new ClipLayerState();
                    foreach (float alpha in new[] { 0f, 0.5f, 1f })
                    {
                        st.Plan(reg, Motion(0x1093, f1, length: length), Motion(0x1093, f0, length: length), 1, alpha, false, step, ref task);
                        worst = Math.Max(worst, Math.Abs(st.LastGameFrame - (f0 + step * alpha)));
                    }
                }
            }
            Assert.That(worst, Is.LessThan(1e-3f), $"a phase stepped back or stood still (worst {worst:F2} game frames)");
        }

        // ---- the cross-fade ----

        private static ClipOverrides.Registration Reg(AnimClip clip, int blend = 0)
        {
            int id = ClipOverrides.Register("t", "c001", 0x1093, clip, true, blend, null, out var error);
            Assert.That(id, Is.GreaterThan(0), error);
            return ClipOverrides.For(0x00011093u)!;
        }

        [Test]
        public void AMotionChangeFadesInWithTheGamesHokanWeightAndTheDoneBitEndsIt()
        {
            var reg = Reg(Swing());
            var st = new ClipLayerState();
            var task = new ClipLayerTask();
            var idle = Motion(0x00011040, 10, length: 40);
            Assert.IsFalse(st.Plan(null, idle, Motion(0x00011040, 9, length: 40), 1, 1f, false, 1f, ref task), "nothing covers idle");
            // the game starts walking with hokan 4: snapshots read left 3, 2, 1, then done
            var w1 = Motion(0x00011093, 1, hokan: 4, left: 3, done: false);
            Assert.IsTrue(st.Plan(reg, w1, idle, 2, 0f, false, 1f, ref task));
            Assert.That(task.StartFade, Is.EqualTo(1), "the fade starts from the last drawn pose");
            Assert.That(task.Weight, Is.EqualTo(0f).Within(1e-5), "at alpha 0 nothing of the clip yet");
            st.Plan(reg, w1, idle, 2, 1f, false, 1f, ref task);
            Assert.That(task.Weight, Is.EqualTo(0.25f).Within(1e-5), "1 - 3/4 at the update");
            var w2 = Motion(0x00011093, 2, hokan: 4, left: 2, done: false);
            st.Plan(reg, w2, w1, 3, 0.5f, false, 1f, ref task);
            Assert.That(task.Weight, Is.EqualTo(0.375f).Within(1e-5), "between 1/4 and 2/4 at the drawn moment");
            Assert.That(task.StartFade, Is.EqualTo(0));
            var w3 = Motion(0x00011093, 3, hokan: 4, left: 1, done: false);
            st.Plan(reg, w3, w2, 4, 1f, false, 1f, ref task);
            Assert.That(task.Weight, Is.EqualTo(0.75f).Within(1e-5), "left 1 is still a quarter short");
            var w4 = Motion(0x00011093, 4, hokan: 4, left: 1, done: true);
            st.Plan(reg, w4, w3, 5, 1f, false, 1f, ref task);
            Assert.That(task.Weight, Is.EqualTo(1f).Within(1e-5), "the done bit lands it");
            var w5 = Motion(0x00011093, 5, hokan: 4, left: 1, done: true);
            st.Plan(reg, w5, w4, 6, 0.3f, false, 1f, ref task);
            Assert.That(task.Fade, Is.EqualTo(0), "finished");
            // and back to idle with hokan 4: the layer fades out to the game pose from what it drew
            var i1 = Motion(0x00011040, 0, length: 40, hokan: 4, left: 3, done: false);
            Assert.IsTrue(st.Plan(null, i1, w5, 7, 1f, false, 1f, ref task), "fading out is still work");
            Assert.That(task.HasClip, Is.EqualTo(0));
            Assert.That(task.StartFade, Is.EqualTo(1));
            Assert.That(task.Weight, Is.EqualTo(0.25f).Within(1e-5));
        }

        [Test]
        public void ACutOrAnUnblendedChangeSnapsAndAParkedLastLoopIsFinished()
        {
            var reg = Reg(Swing());
            var task = new ClipLayerTask();
            var st = new ClipLayerState();
            var idle = Motion(0x00011040, 10, length: 40);
            Assert.IsTrue(st.Plan(reg, Motion(0x00011093, 1, hokan: 1, left: 1, done: false), idle, 1, 0.5f, false, 1f, ref task));
            Assert.That(task.Fade, Is.EqualTo(0), "hokan 1 is the game's snap");
            st = new ClipLayerState();
            Assert.IsTrue(st.Plan(reg, Motion(0x00011093, 1, hokan: 4, left: 3, done: false), idle, 1, 0.5f, true, 1f, ref task));
            Assert.That(task.Fade, Is.EqualTo(0), "a cut snaps");
            // parked: the last loop holds its last frame; the clip holds its last frame too
            var once = Swing(loop: false);
            ClipOverrides.ResetForTest();
            var r2 = Reg(once);
            st = new ClipLayerState();
            var a = Motion(0x00011093, 23.996f, loopsLeft: 1);
            var b = Motion(0x00011093, 23.996f, loopsLeft: 1);
            st.Plan(r2, b, a, 1, 0.5f, false, 1f, ref task);
            Assert.That(task.Frame, Is.EqualTo(once.Frames - 1).Within(1e-4));
            Assert.That(ClipLayerState.GameWeight(Motion(0x00011093, 23.996f, left: 2, done: false, loopsLeft: 1), a), Is.EqualTo(1f));
        }

        [Test]
        public void APacksFixedBlendFadesOverItsFramesAtEverySpeed()
        {
            var reg = Reg(Swing(), blend: 8);
            var st = new ClipLayerState();
            var task = new ClipLayerTask();
            var idle = Motion(0x00011040, 10, length: 40);
            var w = Motion(0x00011093, 1, hokan: 4, left: 3, done: false);
            // ×4: each update folds 4 game frames
            st.Plan(reg, w, idle, 1, 1f, false, 4f, ref task);
            Assert.That(task.Weight, Is.EqualTo(0.5f).Within(1e-5), "4 of 8 frames");
            st.Plan(reg, Motion(0x00011093, 5), w, 2, 0.5f, false, 4f, ref task);
            Assert.That(task.Weight, Is.EqualTo(0.75f).Within(1e-5));
            st.Plan(reg, Motion(0x00011093, 9), Motion(0x00011093, 5), 3, 0f, false, 4f, ref task);
            Assert.That(task.Weight, Is.EqualTo(1f).Within(1e-5));
        }

        // ---- the layer through the batch, on the stand-in ----

        private sealed class StandIn : IDisposable
        {
            public readonly GameObject Node = new GameObject("node");
            public readonly StateView3D.BoneDriver Driver;
            public readonly Transform[] Bones;
            public readonly RetargetRig Rig;

            public StandIn()
            {
                var inst = StandInHumanoid.Build(Node.transform);
                Driver = new StateView3D.BoneDriver(inst);
                Bones = new Transform[Driver.BoneCount];
                for (int i = 0; i < Bones.Length; i++) Bones[i] = Driver.BoneTransform(i);
                Rig = RetargetRig.Build(RetargetTests.GameMap(), StandInHumanoid.CanonicalNames(Bones), Driver.Descs,
                    StandInHumanoid.Alignment, StandInHumanoid.UnitsPerMetre, Vector3.zero);
                Driver.Retarget = new RetargetState(Rig);
            }

            public int B(string name) => Array.FindIndex(Bones, b => b.name == name);
            public void Dispose() => Object.DestroyImmediate(Node);
        }

        /// <summary>
        /// The stand-in said the way the game's own models come in (a glTF import, as <c>BuildFromMatch</c> rigs them):
        /// the bones hang y-down under an instance root turned half about z. The same character at the same place, with
        /// every bone's frame turned half about x from the stand-in's.
        /// </summary>
        private sealed class YDownStandIn : IDisposable
        {
            public readonly GameObject Node = new GameObject("node");
            public readonly StateView3D.BoneDriver Driver;
            public readonly Transform[] Bones;
            public readonly RetargetRig Rig;

            public YDownStandIn()
            {
                var inst = StandInHumanoid.Build(Node.transform);
                var root = inst.Root.transform;
                var turn = Quaternion.Inverse(Quaternion.Euler(0f, 0f, 180f)) * StandInHumanoid.Alignment;
                foreach (Transform t in root)
                {
                    t.localPosition = turn * t.localPosition;
                    t.localRotation = turn * t.localRotation;
                }
                root.localRotation = Quaternion.Euler(0f, 0f, 180f);
                Driver = new StateView3D.BoneDriver(inst);
                Bones = new Transform[Driver.BoneCount];
                for (int i = 0; i < Bones.Length; i++) Bones[i] = Driver.BoneTransform(i);
                Rig = RetargetRig.Build(RetargetTests.GameMap(), StandInHumanoid.CanonicalNames(Bones), Driver.Descs,
                    root.localRotation, StandInHumanoid.UnitsPerMetre, Vector3.zero);
                Driver.Retarget = new RetargetState(Rig);
            }

            public int B(string name) => Array.FindIndex(Bones, b => b.name == name);
            public void Dispose() => Object.DestroyImmediate(Node);
        }

        private static Actor Person(uint motion, float frame, ushort hokan = 1, ushort left = 1, bool done = true)
        {
            var a = RetargetTests.GamePerson(0f, Vector3.zero);
            a.Motion = motion; a.MotionFrame = frame; a.MotionSpeed = 1f; a.MotionStart = 0; a.MotionLength = 8;
            a.MotionEnd = 8 - 1f / 256f; a.MotionHokan = hokan; a.MotionHokanLeft = left;
            a.Flags = done ? MotionBlendSelfTest.BlendDoneFlag : 0u;
            return a;
        }

        [Test]
        public void TheLayerPosesTheTrackedBoneFromTheClipAndLeavesTheRestToTheGame()
        {
            var batch = new PoseBatch();
            using var s = new StandIn();
            try
            {
                var clip = Swing(frames: 8);
                ClipOverrides.Register("t", "c900", 0x1093, clip, true, 0, null, out var error);
                Assert.That(ClipOverrides.Count, Is.EqualTo(1), error);
                uint motion = ClipOverrides.CharacterOfModel("c900") << 16 | 0x1093;
                int arm = s.B(CanonicalRig.RightUpperArm), hips = s.B(CanonicalRig.Hips);

                // first the game's own pose (no registration covers motion 7): reference locals
                batch.BeginFrame();
                batch.Enqueue(s.Driver, Person(7, 0), null, 1, 1f, null, retarget: true, clips: true);
                batch.Execute();
                Assert.That(batch.LastClipLayered, Is.EqualTo(0), "nothing covers motion 7: no clip work");
                var gameArm = s.Bones[arm].localRotation;
                var gameHips = s.Bones[hips].localRotation;

                // the clip's motion, game frame 2 of 8 (an 8-frame clip: clip frame 2): the arm takes the clip
                batch.BeginFrame();
                batch.Enqueue(s.Driver, Person(motion, 2), null, 2, 1f, null, retarget: true, clips: true);
                batch.Execute();
                Assert.That(batch.LastClipLayered, Is.EqualTo(1));
                var rb = s.Rig.Bones[arm];
                var parentRest = s.Rig.Bones[rb.Parent].RestGlobal;
                quaternion want = math.normalize(math.mul(math.inverse(parentRest), math.mul(clip.Rotations[2], rb.RestGlobal)));
                Assert.That(Quaternion.Angle(s.Bones[arm].localRotation, want), Is.LessThan(0.05f), "the clip's local under its parent");
                Assert.That(Quaternion.Angle(s.Bones[arm].localRotation, gameArm), Is.GreaterThan(10f), "not the game's");
                Assert.That(Quaternion.Angle(s.Bones[hips].localRotation, gameHips), Is.LessThan(0.01f), "the Hips stay the game's");

                // the Classic look: the same snapshot, clips off, is the game's pose bit for bit
                batch.BeginFrame();
                batch.Enqueue(s.Driver, Person(motion, 2), null, 3, 1f, null, retarget: true, clips: false);
                batch.Execute();
                Assert.That(batch.LastClipLayered, Is.EqualTo(0));
                Assert.IsTrue(s.Bones[arm].localRotation.Equals(gameArm), "Classic never shows an override");
            }
            finally { batch.Dispose(); }
        }

        [Test]
        public void AClipTurnsTheSameWayOnAModelWhoseBonesHangYDown()
        {
            // The game's own models (c10x through BuildFromMatch) hang y-down under an instance root turned half about z,
            // so the canonical clip frame is their bones' frame turned half about x: a z turn that raises the stand-in's
            // right arm lowers it there, unless the clip is taken into the model's frame.
            using var plain = new StandIn();
            using var yDown = new YDownStandIn();
            var clip = Swing(frames: 8);
            ClipOverrides.Register("t", "c900", 0x1093, clip, true, 0, null, out var error);
            Assert.That(ClipOverrides.Count, Is.EqualTo(1), error);
            uint motion = ClipOverrides.CharacterOfModel("c900") << 16 | 0x1093;
            Assert.That(Quaternion.Angle(plain.Rig.ClipAlign, Quaternion.identity), Is.LessThan(1e-4f), "the stand-in hangs in the clip frame");
            Assert.That(Quaternion.Angle(yDown.Rig.ClipAlign, Quaternion.Euler(180f, 0f, 0f)), Is.LessThan(0.01f));
            Assert.That(Quaternion.Angle(yDown.Rig.Bones[yDown.B(CanonicalRig.RightUpperArm)].RestGlobal, Quaternion.Euler(180f, 0f, 0f)),
                Is.LessThan(0.01f), "the arm's rest global in the model's own space");
            int up = plain.B(CanonicalRig.RightUpperArm), low = plain.B(CanonicalRig.RightLowerArm);
            int yUp = yDown.B(CanonicalRig.RightUpperArm), yLow = yDown.B(CanonicalRig.RightLowerArm);

            var batch = new PoseBatch();
            try
            {
                // the game's own pose: the two are the same character at the same place
                batch.BeginFrame();
                batch.Enqueue(plain.Driver, Person(7, 0), null, 1, 1f, null, retarget: true, clips: true);
                batch.Enqueue(yDown.Driver, Person(7, 0), null, 1, 1f, null, retarget: true, clips: true);
                batch.Execute();
                Assert.That(batch.LastClipLayered, Is.EqualTo(0));
                Assert.That(yDown.Bones.Length, Is.EqualTo(plain.Bones.Length));
                for (int i = 0; i < plain.Bones.Length; i++)
                {
                    Assert.That(Vector3.Distance(plain.Bones[i].position, yDown.Bones[i].position), Is.LessThan(1e-3f), plain.Bones[i].name);
                    Assert.That(Quaternion.Angle(plain.Bones[i].rotation, yDown.Bones[i].rotation), Is.LessThan(0.05f), plain.Bones[i].name);
                }

                // the clip (game frame 2 of 8: the arm 60° up about z) on both
                batch.BeginFrame();
                batch.Enqueue(plain.Driver, Person(motion, 2), null, 2, 1f, null, retarget: true, clips: true);
                batch.Enqueue(yDown.Driver, Person(motion, 2), null, 2, 1f, null, retarget: true, clips: true);
                batch.Execute();
                Assert.That(batch.LastClipLayered, Is.EqualTo(2));
                var a = plain.Bones[low].position - plain.Bones[up].position;
                var b = yDown.Bones[yLow].position - yDown.Bones[yUp].position;
                Assert.That(a.y, Is.GreaterThan(0.5f * a.magnitude), $"the stand-in's right arm goes up: {a}");
                Assert.That(Vector3.Angle(a, b), Is.LessThan(0.05f), $"the same turn on the y-down model: {a} vs {b}");
                // the global the sockets read (the instance root's space) says the same
                Assert.IsTrue(batch.TryReadRetargetGlobal(yDown.Driver.BatchOffset + yUp, out _, out var g));
                var viaGlobal = yDown.Driver.InstanceRoot.rotation * (Vector3)math.rotate(g, yDown.Rig.Bones[yLow].RestPosition);
                Assert.That(Vector3.Angle(viaGlobal, b), Is.LessThan(0.05f), "the recomputed global");
            }
            finally { batch.Dispose(); }
        }

        [Test]
        public void FadingOutGoesFromTheLastDrawnPoseBackToTheGameWithoutAJump()
        {
            var batch = new PoseBatch();
            using var s = new StandIn();
            try
            {
                var clip = Swing(frames: 8, degrees: 80f);
                ClipOverrides.Register("t", "c900", 0x1093, clip, true, 0, null, out _);
                uint motion = ClipOverrides.CharacterOfModel("c900") << 16 | 0x1093;
                int arm = s.B(CanonicalRig.RightUpperArm);
                var walk = Person(motion, 2);
                batch.BeginFrame();
                batch.Enqueue(s.Driver, walk, null, 1, 1f, null, retarget: true, clips: true);
                batch.Execute();
                var drawn = s.Bones[arm].localRotation;
                // the game changes to motion 7 with hokan 4: alpha 0 must still show what was drawn
                var stand = Person(7, 0, hokan: 4, left: 3, done: false);
                batch.BeginFrame();
                batch.Enqueue(s.Driver, stand, walk, 2, 0f, null, retarget: true, clips: true);
                batch.Execute();
                Assert.That(Quaternion.Angle(s.Bones[arm].localRotation, drawn), Is.LessThan(0.05f), "no jump at the change");
                float prev = 0f;
                for (int k = 1; k <= 4; k++)
                {
                    batch.BeginFrame();
                    batch.Enqueue(s.Driver, stand, walk, 2, k / 4f, null, retarget: true, clips: true);
                    batch.Execute();
                    float away = Quaternion.Angle(s.Bones[arm].localRotation, drawn);
                    Assert.That(away, Is.GreaterThanOrEqualTo(prev - 0.01f), "the fade only moves on");
                    prev = away;
                }
                Assert.That(prev, Is.GreaterThan(1f), "a quarter of the way toward the game by the update");
                // the game's blend is done: the game pose alone
                batch.BeginFrame();
                var done = Person(7, 1, hokan: 4, left: 1, done: true);
                batch.Enqueue(s.Driver, done, done, 3, 1f, null, retarget: true, clips: true);
                batch.Execute();
                batch.BeginFrame();
                batch.Enqueue(s.Driver, Person(7, 2, hokan: 4, left: 1, done: true), done, 4, 1f, null, retarget: true, clips: true);
                batch.Execute();
                Assert.That(batch.LastClipLayered, Is.EqualTo(0), "no work once the fade is over");
            }
            finally { batch.Dispose(); }
        }
            // ---- c10x helper followers (lane B176) after the clip ----

        /// <summary>Root, a tracked arm, its forearm, and a detached helper under the root that follows the arm rigidly
        /// (as BuildFromMatch binds a c10x helper); the clip turns the arm 90° about z. With followers the helper rides the
        /// turned arm (no tear); without the pass it would stay where the retarget left it.</summary>
        private static (quaternion rot, float3 pos, NativePose local) RunFollowerCase(bool followers)
        {
            var q90 = quaternion.AxisAngle(new float3(0, 0, 1), math.PI / 2);
            RetargetBone Bone(int parent, float3 pos) => new RetargetBone
            {
                Parent = parent, Slot = -1, AimSlot = -1, Offset = quaternion.identity, RestPosition = pos,
                RestRotation = quaternion.identity, RestScale = new float3(1f), PositionScale = 1f, RestGlobal = quaternion.identity,
                FollowBone = -1, FollowRotOffset = quaternion.identity,
            };
            var rig = new[] { Bone(-1, float3.zero), Bone(0, new float3(1, 0, 0)), Bone(1, new float3(1, 0, 0)), Bone(0, new float3(2, 0.5f, 0)) };
            rig[3].FollowBone = 1; rig[3].FollowPosOffset = new float3(1, 0.5f, 0);
            var globalsPos = new[] { float3.zero, new float3(1, 0, 0), new float3(2, 0, 0), new float3(2, 0.5f, 0) };
            const int n = 4;
            var tasks = new Unity.Collections.NativeArray<ClipLayerTask>(1, Unity.Collections.Allocator.TempJob);
            var bones = new Unity.Collections.NativeArray<RetargetBone>(rig, Unity.Collections.Allocator.TempJob);
            var clips = new Unity.Collections.NativeArray<quaternion>(new[] { q90, q90 }, Unity.Collections.Allocator.TempJob);
            var track = new Unity.Collections.NativeArray<int>(new[] { -1, 0, -1, -1 }, Unity.Collections.Allocator.TempJob);
            var clipGlobal = new Unity.Collections.NativeArray<quaternion>(n, Unity.Collections.Allocator.TempJob);
            var last = new Unity.Collections.NativeArray<quaternion>(n, Unity.Collections.Allocator.TempJob);
            var from = new Unity.Collections.NativeArray<quaternion>(n, Unity.Collections.Allocator.TempJob);
            var flags = new Unity.Collections.NativeArray<byte>(n, Unity.Collections.Allocator.TempJob);
            var output = new Unity.Collections.NativeArray<NativePose>(n, Unity.Collections.Allocator.TempJob);
            var gr = new Unity.Collections.NativeArray<quaternion>(n, Unity.Collections.Allocator.TempJob);
            var gp = new Unity.Collections.NativeArray<float3>(globalsPos, Unity.Collections.Allocator.TempJob);
            var gs = new Unity.Collections.NativeArray<float3>(n, Unity.Collections.Allocator.TempJob);
            var over = new Unity.Collections.NativeArray<NativePose>(n, Unity.Collections.Allocator.TempJob);
            try
            {
                for (int i = 0; i < n; i++)
                {
                    output[i] = new NativePose(rig[i].RestPosition, new float3(1f), quaternion.identity);
                    gr[i] = quaternion.identity; gs[i] = new float3(1f);
                }
                tasks[0] = new ClipLayerTask
                {
                    BoneStart = 0, BoneCount = n, HasClip = 1, ClipStart = 0, ClipFrames = 2, Loop = 1, Frame = 0f, Weight = 1f,
                    ClipAlign = quaternion.identity, OverrideOffset = -1,
                    HasFollowers = followers ? (byte)1 : (byte)0,
                };
                new ClipLayerJob
                {
                    Tasks = tasks, Bones = bones, Clips = clips, Track = track, ClipGlobal = clipGlobal, Last = last, From = from,
                    Flags = flags, Output = output, OverridePoses = over, GlobalRotation = gr, GlobalPosition = gp, GlobalScale = gs,
                }.Run(1);
                return (gr[3], gp[3], output[3]);
            }
            finally
            {
                tasks.Dispose(); bones.Dispose(); clips.Dispose(); track.Dispose(); clipGlobal.Dispose(); last.Dispose();
                from.Dispose(); flags.Dispose(); output.Dispose(); over.Dispose(); gr.Dispose(); gp.Dispose(); gs.Dispose();
            }
        }

        [Test]
        public void AHelperFollowerRidesItsClipTurnedFollowBoneWithoutATear()
        {
            var q90 = quaternion.AxisAngle(new float3(0, 0, 1), math.PI / 2);
            // the arm at (1,0,0) turned 90° about z: the helper's rest offset (1,0.5,0) in the arm's frame turns to (-0.5,1,0), at (0.5,1,0)
            var want = new float3(0.5f, 1f, 0f);
            var (rot, pos, local) = RunFollowerCase(followers: true);
            Assert.That(math.distance(pos, want), Is.LessThan(1e-4f), $"helper global at {pos}");
            Assert.That(Quaternion.Angle(rot, q90), Is.LessThan(0.01f), "helper turns with its follow bone");
            Assert.That(math.distance(local.Position, want), Is.LessThan(1e-4f), "its local under the root says the same");
            Assert.That(Quaternion.Angle(local.Rotation, q90), Is.LessThan(0.01f));
            // without the pass the helper stays where the retarget put it: the tear the pass prevents
            var (_, stale, _) = RunFollowerCase(followers: false);
            Assert.That(math.distance(stale, want), Is.GreaterThan(1f), "the case is a real tear without followers");
        }

        /// <summary>One bone under the root, driven by a clip (90° about z), with a non-direct BodyOverride (a pose turned
        /// 90° about x, two units up) blended in at <paramref name="weight"/>: the job's globals for that bone.</summary>
        private static (quaternion rot, float3 pos) RunOverrideCase(float weight)
        {
            var q90 = quaternion.AxisAngle(new float3(0, 0, 1), math.PI / 2);
            var bones = new Unity.Collections.NativeArray<RetargetBone>(new[]
            {
                new RetargetBone
                {
                    Parent = -1, Slot = -1, AimSlot = -1, Offset = quaternion.identity, RestPosition = float3.zero,
                    RestRotation = quaternion.identity, RestScale = new float3(1f), PositionScale = 1f, RestGlobal = quaternion.identity,
                    FollowBone = -1, FollowRotOffset = quaternion.identity,
                },
            }, Unity.Collections.Allocator.TempJob);
            var tasks = new Unity.Collections.NativeArray<ClipLayerTask>(1, Unity.Collections.Allocator.TempJob);
            var clips = new Unity.Collections.NativeArray<quaternion>(new[] { q90, q90 }, Unity.Collections.Allocator.TempJob);
            var track = new Unity.Collections.NativeArray<int>(new[] { 0 }, Unity.Collections.Allocator.TempJob);
            var clipGlobal = new Unity.Collections.NativeArray<quaternion>(1, Unity.Collections.Allocator.TempJob);
            var last = new Unity.Collections.NativeArray<quaternion>(1, Unity.Collections.Allocator.TempJob);
            var from = new Unity.Collections.NativeArray<quaternion>(1, Unity.Collections.Allocator.TempJob);
            var flags = new Unity.Collections.NativeArray<byte>(1, Unity.Collections.Allocator.TempJob);
            var output = new Unity.Collections.NativeArray<NativePose>(1, Unity.Collections.Allocator.TempJob);
            var gr = new Unity.Collections.NativeArray<quaternion>(1, Unity.Collections.Allocator.TempJob);
            var gp = new Unity.Collections.NativeArray<float3>(1, Unity.Collections.Allocator.TempJob);
            var gs = new Unity.Collections.NativeArray<float3>(1, Unity.Collections.Allocator.TempJob);
            var over = new Unity.Collections.NativeArray<NativePose>(1, Unity.Collections.Allocator.TempJob);
            try
            {
                output[0] = new NativePose(float3.zero, new float3(1f), quaternion.identity);
                over[0] = new NativePose(new float3(0f, 2f, 0f), new float3(1f), quaternion.AxisAngle(new float3(1, 0, 0), math.PI / 2));
                tasks[0] = new ClipLayerTask
                {
                    BoneStart = 0, BoneCount = 1, HasClip = 1, ClipStart = 0, ClipFrames = 2, Loop = 1, Frame = 0f, Weight = 1f,
                    ClipAlign = quaternion.identity, OverrideOffset = weight > 0f ? 0 : -1, OverrideWeight = weight,
                };
                new ClipLayerJob
                {
                    Tasks = tasks, Bones = bones, Clips = clips, Track = track, ClipGlobal = clipGlobal, Last = last, From = from,
                    Flags = flags, Output = output, OverridePoses = over, GlobalRotation = gr, GlobalPosition = gp, GlobalScale = gs,
                }.Run(1);
                return (gr[0], gp[0]);
            }
            finally
            {
                tasks.Dispose(); bones.Dispose(); clips.Dispose(); track.Dispose(); clipGlobal.Dispose(); last.Dispose();
                from.Dispose(); flags.Dispose(); output.Dispose(); over.Dispose(); gr.Dispose(); gp.Dispose(); gs.Dispose();
            }
        }

        [Test]
        public void TheGlobalsSocketsReadCarryTheRagdollOverrideBlendOverTheClip()
        {
            var (plain, plainPos) = RunOverrideCase(0f);
            Assert.That(Quaternion.Angle(plain, quaternion.AxisAngle(new float3(0, 0, 1), math.PI / 2)), Is.LessThan(0.01f), "the clip alone");
            Assert.That(math.distance(plainPos, float3.zero), Is.LessThan(1e-5f));
            var (blended, pos) = RunOverrideCase(0.5f);
            // what ApplyBonesJob draws: the clip's pose and the override half way
            var want = NativePose.Interpolate(new NativePose(float3.zero, new float3(1f), plain),
                new NativePose(new float3(0f, 2f, 0f), new float3(1f), quaternion.AxisAngle(new float3(1, 0, 0), math.PI / 2)), 0.5f);
            Assert.That(Quaternion.Angle(blended, want.Rotation), Is.LessThan(0.01f), $"the blend, not the clip's {blended}");
            Assert.That(math.distance(pos, want.Position), Is.LessThan(1e-4f), $"the blend's place, not {pos}");
        }

        [Test]
        public void SplitPelvisRigInheritsHipsClipTrackWhenClipHasNoPelvisTrackAndHonorsExplicitPelvisTrack()
        {
            var (inst, node, bones, shownNames, gameMap) = RetargetTests.BuildSplitPelvisPair(includeGamePelvis: true);
            var batch = new PoseBatch();
            try
            {
                var driver = new StateView3D.BoneDriver(inst);
                var rig = RetargetRig.Build(gameMap, shownNames, driver.Descs,
                    inst.Root.transform.localRotation, 1f, Vector3.zero, HipsScaling.LegLength);
                driver.Retarget = new RetargetState(rig) { GameMap = gameMap };
                driver.RetargetAlways = true;

                // Game pose has a strong 45 deg lower-pelvis yaw and a low-HP COG drop.
                var crouch = RetargetTests.SplitPelvisActorPose(
                    new Vector3(0.2f, 2.5f, 1.5f),
                    Quaternion.Euler(20f, 0f, 0f),
                    Quaternion.Euler(0f, 45f, 0f));
                crouch.Motion = 0x000210a7u; // c002:0x10a7
                crouch.MotionFrame = 0f;
                crouch.MotionStart = 0f;
                crouch.MotionLength = 8f;
                crouch.MotionEnd = 7.9f;
                crouch.MotionSpeed = 1f;
                crouch.MotionHokan = 1;
                crouch.MotionHokanLeft = 0;
                crouch.Flags = MotionBlendSelfTest.BlendDoneFlag;

                // 1. Standard clip without a Pelvis track: Hips + legs turn by identity (facing forward), so Pelvis
                //    must inherit Hips's track rather than keeping the game's 45 deg yaw and twisting the legs.
                var qHips = quaternion.AxisAngle(new float3(0, 1, 0), math.radians(15f));
                var qLeg = quaternion.AxisAngle(new float3(1, 0, 0), math.radians(30f));
                var stdClip = AnimClip.Create("std", 30f, 2, true,
                    new[] { CanonicalRig.Hips, CanonicalRig.LeftUpperLeg, CanonicalRig.RightUpperLeg },
                    new[] { qHips, qHips, qLeg, qLeg, qLeg, qLeg },
                    null, out var err1);
                Assert.IsNotNull(stdClip, err1);
                Assert.That(ClipOverrides.Register("m", "c002", 0x10a7, stdClip!, true, 0, null, out err1), Is.GreaterThan(0), err1);

                batch.BeginFrame();
                batch.Enqueue(driver, crouch, null, 1, 1f, null, retarget: true, clips: true);
                batch.Execute();

                // Pelvis must stay co-located with Hips in position AND match Hips's rotation (not the game's 45 deg yaw).
                Assert.That(Vector3.Distance(bones[2].position, bones[14].position), Is.LessThan(1e-3f),
                    "Pelvis stays co-located with Hips during clip override");
                Assert.That(Quaternion.Angle(bones[2].rotation, bones[14].rotation), Is.LessThan(0.1f),
                    "Pelvis inherits Hips clip track when clip omits Pelvis");
                // LeftUpperLeg global rotation must match the clip's rotation directly without double-rotation from Pelvis.
                quaternion toClip = rig.ClipAlign;
                quaternion expectedLegSkel = math.normalize(math.mul(math.inverse(toClip), math.mul(qLeg, math.mul(toClip, rig.Bones[16].RestGlobal))));
                Quaternion expectedLegWorld = inst.Root.transform.rotation * (Quaternion)expectedLegSkel;
                Assert.That(Quaternion.Angle(bones[16].rotation, expectedLegWorld), Is.LessThan(0.1f),
                    "LeftUpperLeg must match the clip's exact global orientation without double-rotation");

                // 2. Explicit Pelvis track: Pelvis takes its own clip track independently of Hips.
                var qPelvis = quaternion.AxisAngle(new float3(0, 1, 0), math.radians(-35f));
                var explicitClip = AnimClip.Create("explicit", 30f, 2, true,
                    new[] { CanonicalRig.Hips, CanonicalRig.Pelvis, CanonicalRig.LeftUpperLeg, CanonicalRig.RightUpperLeg },
                    new[] { qHips, qHips, qPelvis, qPelvis, qLeg, qLeg, qLeg, qLeg },
                    null, out var err2);
                Assert.IsNotNull(explicitClip, err2);
                Assert.That(ClipOverrides.Register("m", "c002", 0x10a7, explicitClip!, true, 0, null, out err2), Is.GreaterThan(0), err2);

                // Reset fade state so the replacement clip applies at full weight immediately.
                driver.Retarget.Clip?.Reset();
                batch.BeginFrame();
                batch.Enqueue(driver, crouch, null, 2, 1f, null, retarget: true, clips: true);
                batch.Execute();

                Assert.That(Quaternion.Angle(bones[2].rotation, bones[14].rotation), Is.InRange(45f, 55f),
                    "Explicit Pelvis track must rotate Pelvis independently of Hips (15 deg vs -35 deg = 50 deg)");
                Assert.That(Quaternion.Angle(bones[16].rotation, expectedLegWorld), Is.LessThan(0.1f),
                    "LeftUpperLeg still matches the clip's exact global orientation under explicit Pelvis track");
            }
            finally { batch.Dispose(); Object.DestroyImmediate(node); }
        }
    }
}
