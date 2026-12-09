// FFXU (lane B172, anim-clip-overrides): the clip layer over the retarget (spec 2026-12-07 §4.3, §4.4): where a pack's
// clip is at the drawn moment, how far the cross-fade has come, and the Burst job that poses the bones from both.
// Pure C# (MIT OR Apache-2.0).
#nullable enable
using System;
using FFXU.Api;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace FFXU.Runtime.Animation
{
    /// <summary>One character the clip layer poses this frame (its bones' slice of the batch, the clip, the fade).</summary>
    internal struct ClipLayerTask
    {
        public int BoneStart;
        public int BoneCount;
        /// <summary>1: a clip drives the tracked bones; 0: fading out to the game pose.</summary>
        public byte HasClip;
        public int ClipStart;
        public int ClipFrames;
        public byte Loop;
        /// <summary>The clip frame at the drawn moment (fractional).</summary>
        public float Frame;
        /// <summary>1: cross-fading at <see cref="Weight"/> (toward the target); 0: the target as it is.</summary>
        public byte Fade;
        public float Weight;
        /// <summary>1: the fade starts this frame: the from-pose is taken from the layer's last drawn pose.</summary>
        public byte StartFade;
        /// <summary>1: the layer posed this character on the previous frame (its last drawn pose is valid).</summary>
        public byte LastValid;
        /// <summary>Lane B176's helper followers (c10x): re-posed from their follow bone after the clip turned it.</summary>
        public byte HasFollowers;
        /// <summary>The rig's skel → the canonical clip frame (<see cref="RetargetRig.ClipAlign"/>): a clip's turn is made
        /// in the canonical frame, whatever frame the model's bones hang in (identity: they hang in it).</summary>
        public quaternion ClipAlign;
        /// <summary>Lane B173: a non-direct BodyOverride's slice into <see cref="ClipLayerJob.OverridePoses"/> (-1: none) and
        /// its blend weight, as <see cref="RetargetJob"/> gets them: the globals are the drawn pose, the override blended in.</summary>
        public int OverrideOffset;
        public float OverrideWeight;
    }

    /// <summary>
    /// Per character, parents first, after <see cref="RetargetJob"/>: a tracked bone takes the clip's rotation as a local
    /// under its parent (its local in the clip's own chain of <c>Q · rest global</c>, so a masked clip keeps the game's
    /// pose above it and the clip's shape below);
    /// every other bone keeps the retarget's local. While fading, each bone turns from where the layer last drew it (bones
    /// the clip drove) or from the game pose (the rest) toward that target by the fade weight. Rotations only: positions
    /// stay the retarget's (the game owns root and Hips translation, owner question 3). Writes the locals back into the
    /// batch's present buffer for <c>ApplyBonesJob</c>.
    /// The clip's <c>Q</c> is a turn in the canonical frame; a model whose bones hang in another frame gets the same
    /// turn in its own (<c>F⁻¹ · Q · F · rest global</c>, <c>F</c> the task's <see cref="ClipLayerTask.ClipAlign"/>): the
    /// clip reads the same on every model.
    /// </summary>
    [BurstCompile(FloatMode = FloatMode.Default, FloatPrecision = FloatPrecision.Standard)]
    internal struct ClipLayerJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<ClipLayerTask> Tasks;
        [ReadOnly] public NativeArray<RetargetBone> Bones;
        [ReadOnly] public NativeArray<quaternion> Clips;
        [ReadOnly] public NativeArray<int> Track;
        [NativeDisableParallelForRestriction] public NativeArray<quaternion> ClipGlobal;
        [NativeDisableParallelForRestriction] public NativeArray<quaternion> Last;
        [NativeDisableParallelForRestriction] public NativeArray<quaternion> From;
        /// <summary>Per bone: bit 0, the clip drove it last frame; bit 1, its from-pose is held (taken at the fade's start).</summary>
        [NativeDisableParallelForRestriction] public NativeArray<byte> Flags;
        [NativeDisableParallelForRestriction] public NativeArray<NativePose> Output;
        /// <summary>Lane B173: the non-direct BodyOverride poses (read only for a task with an offset).</summary>
        [ReadOnly] public NativeArray<NativePose> OverridePoses;
        /// <summary>The retarget's globals, made true again for the bones the layer turned (sockets and checks read them).</summary>
        [NativeDisableParallelForRestriction] public NativeArray<quaternion> GlobalRotation;
        [NativeDisableParallelForRestriction] public NativeArray<float3> GlobalPosition;
        [NativeDisableParallelForRestriction] public NativeArray<float3> GlobalScale;

        public void Execute(int index)
        {
            var task = Tasks[index];
            bool hasClip = task.HasClip != 0, fade = task.Fade != 0, start = task.StartFade != 0, lastValid = task.LastValid != 0;
            int i0 = 0, i1 = 0;
            float t = 0f;
            quaternion toClip = quaternion.identity, fromClip = quaternion.identity;
            if (hasClip)
            {
                ClipSampling.Index(task.Frame, task.ClipFrames, task.Loop != 0, out i0, out i1, out t);
                toClip = task.ClipAlign;
                fromClip = math.inverse(toClip);
            }
            for (int i = 0; i < task.BoneCount; i++)
            {
                int bi = task.BoneStart + i;
                var b = Bones[bi];
                quaternion pClip = b.Parent >= 0 ? ClipGlobal[task.BoneStart + b.Parent] : quaternion.identity;
                int code = hasClip ? Track[bi] : -1;
                int tr = code >= 0 ? code : -1;
                int shape = code >= 0 ? code : code <= -2 ? -2 - code : -1;
                quaternion clipG;
                if (shape >= 0)
                {
                    int s = task.ClipStart + shape * task.ClipFrames;
                    quaternion q = ClipSampling.Mix(Clips[s + i0], Clips[s + i1], t);
                    clipG = math.normalize(math.mul(fromClip, math.mul(q, math.mul(toClip, b.RestGlobal))));
                }
                else clipG = math.normalize(math.mul(pClip, b.RestRotation));
                ClipGlobal[bi] = clipG;

                var o = Output[bi];
                quaternion target = tr >= 0 ? math.normalize(math.mul(math.inverse(pClip), clipG)) : o.Rotation;
                byte flags = Flags[bi];
                if (start)
                {
                    // from where the layer last drew the bone, or (a bone the clip takes over) from the game pose now;
                    // a bone neither drove nor takes keeps following the game, unheld
                    if (lastValid && (flags & 1) != 0) { From[bi] = Last[bi]; flags = (byte)(flags | 2); }
                    else if (tr >= 0) { From[bi] = o.Rotation; flags = (byte)(flags | 2); }
                    else flags = (byte)(flags & ~2);
                }
                bool fromHeld = fade && (flags & 2) != 0;
                quaternion drawn = target;
                if (fade)
                {
                    quaternion src = fromHeld ? From[bi] : o.Rotation;
                    drawn = ClipSampling.Mix(src, target, math.saturate(task.Weight));
                }
                bool clipDriven = tr >= 0 || fromHeld;
                Last[bi] = drawn;
                Flags[bi] = (byte)((flags & ~1) | (clipDriven ? 1 : 0));
                if (clipDriven)
                {
                    o.Rotation = drawn;
                    Output[bi] = o;
                }
                // the globals again, parents first (a turned parent moves every bone below it)
                quaternion pr = quaternion.identity;
                float3 pp = float3.zero, ps = new float3(1f);
                if (b.Parent >= 0)
                {
                    int p = task.BoneStart + b.Parent;
                    pr = GlobalRotation[p]; pp = GlobalPosition[p]; ps = GlobalScale[p];
                }
                GlobalRotation[bi] = math.normalize(math.mul(pr, o.Rotation));
                GlobalPosition[bi] = pp + math.rotate(pr, o.Position * ps);
                GlobalScale[bi] = ps * o.Scale;
            }
            if (task.HasFollowers != 0) Followers(task);
            // Lane B173's pass again: ApplyBonesJob draws the override blended over this layer's pose, so the globals (what
            // the sockets read) are that blend; Output keeps the clip's pose itself
            if (task.OverrideOffset >= 0 && task.OverrideWeight > 0f)
            {
                for (int i = 0; i < task.BoneCount; i++)
                {
                    int bi = task.BoneStart + i;
                    var b = Bones[bi];
                    NativePose blended = NativePose.Interpolate(Output[bi], OverridePoses[task.OverrideOffset + i], task.OverrideWeight);
                    quaternion pr = quaternion.identity;
                    float3 pp = float3.zero, ps = new float3(1f);
                    if (b.Parent >= 0)
                    {
                        int p = task.BoneStart + b.Parent;
                        pr = GlobalRotation[p]; pp = GlobalPosition[p]; ps = GlobalScale[p];
                    }
                    GlobalRotation[bi] = math.normalize(math.mul(pr, blended.Rotation));
                    GlobalPosition[bi] = pp + math.rotate(pr, blended.Position * ps);
                    GlobalScale[bi] = ps * blended.Scale;
                }
            }
        }

        /// <summary>
        /// Lane B176's follower pass again, after the clip (spec §4.4): a detached helper follows its follow bone rigidly,
        /// and that bone may now be turned by the clip, so the helper's local under its own parent is made again from the
        /// follow bone's new global; every other bone's global is its parent's times its drawn local (parents first), so
        /// a helper's children ride it and a clip-driven bone keeps the clip.
        /// </summary>
        private void Followers(in ClipLayerTask task)
        {
            for (int i = 0; i < task.BoneCount; i++)
            {
                int bi = task.BoneStart + i;
                var b = Bones[bi];
                quaternion pr = quaternion.identity;
                float3 pp = float3.zero, ps = new float3(1f);
                if (b.Parent >= 0)
                {
                    int p = task.BoneStart + b.Parent;
                    pr = GlobalRotation[p]; pp = GlobalPosition[p]; ps = GlobalScale[p];
                }
                var o = Output[bi];
                if (b.FollowBone >= 0 && (Flags[bi] & 1) == 0)
                {
                    int fi = task.BoneStart + b.FollowBone;
                    quaternion fr = GlobalRotation[fi];
                    float3 fs = GlobalScale[fi];
                    quaternion rot = math.normalize(math.mul(fr, b.FollowRotOffset));
                    float3 pos = GlobalPosition[fi] + math.rotate(fr, b.FollowPosOffset * fs);
                    float3 scale = fs * b.RestScale;
                    GlobalRotation[bi] = rot; GlobalPosition[bi] = pos; GlobalScale[bi] = scale;
                    quaternion prInv = math.inverse(pr);
                    o.Rotation = math.normalize(math.mul(prInv, rot));
                    o.Position = math.rotate(prInv, pos - pp) / ps;
                    o.Scale = scale / ps;
                    Output[bi] = o;
                    continue;
                }
                GlobalRotation[bi] = math.normalize(math.mul(pr, o.Rotation));
                GlobalPosition[bi] = pp + math.rotate(pr, o.Position * ps);
                GlobalScale[bi] = ps * o.Scale;
            }
        }
    }

    /// <summary>
    /// A retargeted character's clip layer between frames (spec §4.3): the registration it plays, the cross-fade, and
    /// what it drew. Lives on <see cref="RetargetState.Clip"/>, made only once a registration first covers the
    /// character's motion.
    /// </summary>
    internal sealed class ClipLayerState
    {
        /// <summary>The fade length when a registration comes or goes while the game's motion stays (a reload, a
        /// <c>clear</c>): the spec's fixed 4 updates without the game's hokan.</summary>
        public const int DefaultFadeFrames = 4;

        /// <summary>What the layer plays now (null: fading back to the game pose).</summary>
        public ClipOverrides.Registration? Reg;
        public bool Fading;
        public bool StartPending;
        /// <summary>Updates since the fade started (0 on the starting update), its game frames, and its fixed length in
        /// game frames (0: the game's own hokan weights).</summary>
        public int FadeUpdates;
        public float FadeTicks;
        public int FadeFixed;
        public long Decoded = -1;
        /// <summary>Which registration's tracks the batch's per-bone track slice holds, and in which batch layout.</summary>
        public ClipOverrides.Registration? TracksOf;
        public int TracksEpoch = -1;
        /// <summary>The batch layout (epoch) the layer last posed the character in: its last drawn pose is valid only
        /// in that one.</summary>
        public int Epoch = -1;
        /// <summary>The layer's per-bone state kept while the batch is rebuilt (<see cref="Save"/>, <see cref="Restore"/>).</summary>
        public bool Saved;
        private quaternion[] _last = Array.Empty<quaternion>(), _from = Array.Empty<quaternion>();
        private byte[] _flags = Array.Empty<byte>();
        /// <summary>For the checks: the game frame, clip frame and fade weight drawn last.</summary>
        public float LastGameFrame, LastClipFrame, LastWeight = 1f;
        public uint LastMotion;

        public bool Active => Reg != null || Fading;

        public void Reset()
        {
            Reg = null; Fading = false; StartPending = false; FadeUpdates = 0; FadeTicks = 0f; FadeFixed = 0;
            Decoded = -1; TracksOf = null; TracksEpoch = -1; Epoch = -1; Saved = false; LastWeight = 1f;
        }

        /// <summary>Keeps the character's slice of the layer's arrays while the batch is rebuilt.</summary>
        public void Save(NativeArray<quaternion> last, NativeArray<quaternion> from, NativeArray<byte> flags, int offset, int count)
        {
            if (_last.Length != count) { _last = new quaternion[count]; _from = new quaternion[count]; _flags = new byte[count]; }
            NativeArray<quaternion>.Copy(last, offset, _last, 0, count);
            NativeArray<quaternion>.Copy(from, offset, _from, 0, count);
            NativeArray<byte>.Copy(flags, offset, _flags, 0, count);
            Saved = true;
        }

        public void Restore(NativeArray<quaternion> last, NativeArray<quaternion> from, NativeArray<byte> flags, int offset, int count)
        {
            Saved = false;
            if (_last.Length != count) return;
            NativeArray<quaternion>.Copy(_last, 0, last, offset, count);
            NativeArray<quaternion>.Copy(_from, 0, from, offset, count);
            NativeArray<byte>.Copy(_flags, 0, flags, offset, count);
        }

        /// <summary>
        /// One drawn frame: <paramref name="reg"/> covers what <paramref name="current"/> plays (null: nothing does).
        /// Updates the fade on a new update (<paramref name="decoded"/>) and fills the task's clip frame, fade and weight.
        /// False when the layer has nothing to do (no clip and no fade).
        /// </summary>
        public bool Plan(ClipOverrides.Registration? reg, Actor current, Actor? previous, long decoded, float alpha, bool cut,
            float span, ref ClipLayerTask task)
        {
            alpha = math.saturate(alpha);
            if (span < 1f) span = 1f;
            bool samePrev = previous != null && !cut && previous.Motion == current.Motion;
            bool spanChanged = samePrev && current.MotionLength > 0f && previous!.MotionLength > 0f
                && (Math.Abs(current.MotionStart - previous.MotionStart) > 1e-3f
                    || Math.Abs(current.MotionLength - previous.MotionLength) > 1e-3f);
            bool newUpdate = decoded != Decoded;
            Decoded = decoded;
            // a registration change shows at once (a clear or reload between updates); a motion change comes with an update
            bool regChanged = !ReferenceEquals(reg, Reg);
            bool restart = newUpdate && reg != null && !regChanged && spanChanged;
            if (regChanged || restart)
            {
                var old = Reg;
                bool wasActive = Active;
                Reg = reg;
                bool motionChanged = newUpdate && previous != null && previous.Motion != current.Motion;
                int fixedFrames = Math.Max(reg?.Blend ?? 0, old?.Blend ?? 0);
                if (cut || previous == null || !wasActive && reg == null)
                    Fading = false;
                else if (motionChanged || restart)
                {
                    // the game's own change: the pack's fixed blend, else blend as the game does (hokan > 1) or snap
                    if (fixedFrames > 0) StartFade(fixedFrames, span);
                    else if (RetargetState.Blends(current, previous)) StartFade(0, span);
                    else Fading = false;
                }
                // a registration came or went while the game's motion stays: a short fixed fade
                else StartFade(fixedFrames > 0 ? fixedFrames : DefaultFadeFrames, span);
            }
            else if (newUpdate && Fading)
            {
                if (cut || previous == null) Fading = false;
                else { FadeUpdates++; FadeTicks += span; }
            }
            else if (cut) Fading = false;

            float weight = 1f;
            if (Fading)
            {
                float w0, w1;
                if (FadeFixed > 0)
                {
                    w0 = math.saturate((FadeTicks - span) / FadeFixed);
                    w1 = math.saturate(FadeTicks / FadeFixed);
                }
                else
                {
                    w0 = FadeUpdates == 0 || previous == null ? 0f : GameWeight(previous, null);
                    w1 = GameWeight(current, previous);
                }
                if (w0 >= 1f) Fading = false;
                else weight = w0 + (w1 - w0) * alpha;
            }
            if (!Active)
            {
                StartPending = false;
                LastWeight = 1f;
                return false;
            }

            task.HasClip = 0;
            task.Frame = 0f;
            if (Reg != null)
            {
                var clip = Reg.Clip;
                float f1 = current.MotionFrame, f0;
                bool same = samePrev && !spanChanged;
                bool parked = same && current.MotionLoopsLeft == 1 && previous!.MotionLoopsLeft == 1
                    && current.MotionFrame == previous.MotionFrame;
                if (same)
                {
                    f0 = previous!.MotionFrame;
                    // The game's loop may have wrapped between the two updates: keep counting forward, by the step nearest the
                    // one the game makes (its speed over the span). A half-length rule took a short loop's step at a high game
                    // speed for a step back, and stood still on a loop no longer than the step.
                    float length = current.MotionLength;
                    if (length > 0f && current.MotionSpeed >= 0f)
                    {
                        float want = Math.Max(0f, current.MotionSpeed) * span;
                        float step = f1 - f0;
                        if (step < 0f && want > step + length * 0.5f) { f1 += length; step += length; }
                        float turns = step >= 0f ? Math.Max(0f, (float)Math.Round((want - step) / length)) : 0f;
                        if (turns > 0f) f1 += length * turns;
                    }
                }
                else f0 = Math.Max(current.MotionStart, f1 - Math.Max(0f, current.MotionSpeed) * span);
                float game = f0 + (f1 - f0) * alpha;
                float frame = parked ? clip.Frames - 1
                    : ClipSampling.ClipFrame(game, current.MotionStart, current.MotionLength, clip.Frames, clip.Fps, Reg.Loop);
                task.HasClip = 1;
                task.ClipFrames = clip.Frames;
                task.Loop = Reg.Loop ? (byte)1 : (byte)0;
                task.Frame = frame;
                LastGameFrame = game;
                LastClipFrame = frame;
            }
            task.Fade = Fading ? (byte)1 : (byte)0;
            task.Weight = weight;
            task.StartFade = StartPending ? (byte)1 : (byte)0;
            StartPending = false;
            LastWeight = Fading ? weight : 1f;
            LastMotion = current.Motion;
            return true;
        }

        private void StartFade(int fixedFrames, float span)
        {
            Fading = true;
            StartPending = true;
            FadeUpdates = 0;
            FadeTicks = span;
            FadeFixed = fixedFrames;
        }

        /// <summary>The game's weight toward its new motion (<see cref="MotionBlendSelfTest.BlendWeight"/>); a parked
        /// last loop counts as finished.</summary>
        internal static float GameWeight(Actor a, Actor? before)
        {
            if (before != null && before.Motion == a.Motion && a.MotionLoopsLeft == 1 && before.MotionLoopsLeft == 1
                && a.MotionFrame == before.MotionFrame) return 1f;
            return MotionBlendSelfTest.BlendWeight(a);
        }
    }
}
