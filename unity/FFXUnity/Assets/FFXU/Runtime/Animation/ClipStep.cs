// FFXU (lane B172, anim-clip-overrides): the in-step check of a pack's clip (spec 2026-12-07 §4.3, §7). Pure C#.
#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using FFXU.Api;
using Unity.Mathematics;
using UnityEngine;

namespace FFXU.Runtime.Animation
{
    /// <summary>
    /// <c>--selftest-game-frames</c> with a clip override on screen: per drawn frame and clip-layered character, the game
    /// frame drawn (blended between its two updates), the clip frame and clip time the layer drew, and the fade weight;
    /// one CSV row each (<see cref="Csv"/>). The summary (<see cref="Summary"/>) gives
    /// <list type="bullet">
    /// <item>the worst gap between the clip's step and the game's step scaled to the clip (frames/length), so the clip
    /// runs exactly as fast as the game's motion at every speed and frame rate;</item>
    /// <item>backward clip steps (a loop's wrap is forward) and frames the clip stood still while the game moved;</item>
    /// <item>the largest angle between a drawn tracked bone and the clip's own pose at that clip frame (managed sampler),
    /// on frames without a fade.</item>
    /// </list>
    /// Off (no override, no flag): nothing is recorded.
    /// </summary>
    internal sealed class ClipStep
    {
        private sealed class Track
        {
            public string Model = "";
            public bool Valid;
            public uint Motion;
            public float Game, Clip;
            public ClipOverrides.Registration? Reg;
            public quaternion[] Globals = Array.Empty<quaternion>();
        }

        private readonly Dictionary<ushort, Track> _tracks = new Dictionary<ushort, Track>();
        public readonly StringBuilder Csv = new StringBuilder("frame,slot,model,update,alpha,motion,game_frame,clip_frame,clip_time,weight,step_gap,pose_err_deg\n");

        public int Frames { get; private set; }
        public int Steps { get; private set; }
        public int Backward { get; private set; }
        public int Still { get; private set; }
        public int Fading { get; private set; }
        public float WorstGap { get; private set; }
        public int WorstGapFrame { get; private set; } = -1;
        public float WorstPose { get; private set; }
        public int PoseFrames { get; private set; }
        public string WorstPoseBone { get; private set; } = "";

        /// <summary>A clip step this far (clip frames) off the game's scaled step is a miss (float noise is ~1e-4).</summary>
        public const float GapLimit = 0.01f;
        /// <summary>A drawn tracked bone this far (degrees) from the clip's own pose is a miss (nlerp vs slerp, float).</summary>
        public const float PoseLimit = 0.05f;

        public bool Pass => Frames > 0 && WorstGap <= GapLimit && Backward == 0 && WorstPose <= PoseLimit;

        public void Record(ushort slot, string model, StateView3D.BoneDriver driver, Actor a, uint update, int frameIndex)
        {
            if (driver.Retarget is not { Clip: { } cl } st || !driver.RetargetActive || cl.Reg is not { } reg || cl.LastMotion != a.Motion)
            {
                if (_tracks.TryGetValue(slot, out var gone)) gone.Valid = false;
                return;
            }
            if (!_tracks.TryGetValue(slot, out var tr) || tr.Model != model) _tracks[slot] = tr = new Track { Model = model };
            Frames++;
            float game = cl.LastGameFrame, clip = cl.LastClipFrame, weight = cl.LastWeight;
            var c = reg.Clip;
            float gap = 0f;
            bool loop = reg.Loop;
            if (tr.Valid && ReferenceEquals(tr.Reg, reg) && tr.Motion == a.Motion && a.MotionLength > 1e-3f)
            {
                Steps++;
                float span = loop ? c.Frames : c.Frames - 1;
                float dGame = game - tr.Game;
                float dClip = clip - tr.Clip;
                if (loop)
                {
                    // the game's own loop and the clip's: both count forward through the wrap
                    if (dGame < -a.MotionLength * 0.5f) dGame += a.MotionLength;
                    if (dClip < -span * 0.5f) dClip += span;
                }
                float want = dGame * span / a.MotionLength;
                bool clamped = !loop && (clip <= 0f || clip >= span);
                if (!clamped)
                {
                    gap = Math.Abs(dClip - want);
                    if (gap > WorstGap) { WorstGap = gap; WorstGapFrame = frameIndex; }
                    if (dClip < -1e-4f) Backward++;
                    if (Math.Abs(dClip) < 1e-6f && Math.Abs(want) > 1e-3f) Still++;
                }
            }
            if (weight < 0.9999f) Fading++;
            string bone = "";
            float pose = weight >= 0.9999f ? PoseError(driver, st.Rig, reg, clip, out bone) : -1f;
            if (pose >= 0f)
            {
                PoseFrames++;
                if (pose > WorstPose) { WorstPose = pose; WorstPoseBone = bone; }
            }
            Csv.Append(FormattableString.Invariant(
                $"{frameIndex},{slot},{model},{update},{st.LastAlpha:F4},0x{a.Motion:x8},{game:F4},{clip:F4},{clip / c.Fps:F4},{weight:F4},{gap:F5},{pose:F4}\n"));
            tr.Valid = true; tr.Reg = reg; tr.Motion = a.Motion; tr.Game = game; tr.Clip = clip;
        }

        /// <summary>The largest angle between a tracked bone's drawn local and the clip's local at <paramref name="frame"/>
        /// (the job's formula, through the managed sampler); -1 with no tracked bone.</summary>
        private float PoseError(StateView3D.BoneDriver driver, RetargetRig rig, ClipOverrides.Registration reg, float frame, out string worst)
        {
            worst = "";
            var tracks = ClipOverrides.TracksFor(reg, rig);
            int n = Math.Min(rig.Bones.Length, driver.BoneCount);
            if (!_globals.TryGetValue(rig, out var g) || g.Length < n) _globals[rig] = g = new quaternion[rig.Bones.Length];
            float max = -1f;
            // the job's frame change too: the clip's turn is made in the canonical frame
            quaternion toClip = rig.ClipAlign, fromClip = math.inverse(toClip);
            for (int i = 0; i < n; i++)
            {
                var b = rig.Bones[i];
                quaternion p = b.Parent >= 0 ? g[b.Parent] : quaternion.identity;
                int code = tracks[i];
                int shape = code >= 0 ? code : code <= -2 ? -2 - code : -1;
                g[i] = shape >= 0
                    ? math.normalize(math.mul(fromClip, math.mul(reg.Clip.Sample(shape, frame, reg.Loop), math.mul(toClip, b.RestGlobal))))
                    : math.normalize(math.mul(p, b.RestRotation));
                if (code < 0) continue;
                quaternion want = math.normalize(math.mul(math.inverse(p), g[i]));
                var t = driver.BoneTransform(i);
                if (t == null) continue;
                float deg = RetargetSmoothness.ExactAngle(t.localRotation, want);
                if (deg > max) { max = deg; worst = t.name; }
            }
            return max;
        }

        private readonly Dictionary<RetargetRig, quaternion[]> _globals = new Dictionary<RetargetRig, quaternion[]>();

        public string Summary()
        {
            if (Frames == 0) return "";
            return FormattableString.Invariant(
                $" clip: {(Pass ? "PASS" : "FAIL")} frames={Frames} steps={Steps} worstGap={WorstGap:F5} (limit {GapLimit}) at f={WorstGapFrame} backward={Backward} still={Still} fading={Fading} poseFrames={PoseFrames} worstPose={WorstPose:F4}deg (limit {PoseLimit}) {WorstPoseBone};");
        }
    }
}
