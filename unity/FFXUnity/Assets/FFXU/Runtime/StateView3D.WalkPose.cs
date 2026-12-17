// FFXU (lane B514, walk-model-yuna): the walking model moves as its own character. While the leader plays one of its
// field moves (stand, walk, run, a turn), the shown character's own move of that kind is played on the shown model,
// timed by the leader's motion (so steps land where the leader's land), through the same canonical rig the leader's
// motion is retargeted with. A change of source (own move to own move, or to and from the leader's retargeted motion
// for anything scripted) fades from the last shown pose over the game's blend. Zero allocations per frame.
#nullable enable
using UnityEngine;

namespace FFXU.Runtime
{
    public sealed partial class StateView3D
    {
        /// <summary>The walker's own-move state: one walker at a time (the field leader).</summary>
        private sealed class WalkOwnPose
        {
            public ClassicLibrary.Instance? Instance;
            public string ClipModel = "";
            public Animation.RetargetClipPose? Pose;
            /// <summary>The (clip model, instance) pair a pose could not be built for: not retried every frame.</summary>
            public string FailedModel = "";
            /// <summary>What was shown last frame: 0 the leader's retargeted motion, else the own motion number.</summary>
            public int Source = -1;
            public string SourceModel = "";
            public Vector3[] LastPos = System.Array.Empty<Vector3>();
            public Quaternion[] LastRot = System.Array.Empty<Quaternion>();
            public Vector3[] LastScale = System.Array.Empty<Vector3>();
            public Vector3[] FromPos = System.Array.Empty<Vector3>();
            public Quaternion[] FromRot = System.Array.Empty<Quaternion>();
            public Vector3[] FromScale = System.Array.Empty<Vector3>();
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
        }

        private readonly WalkOwnPose _walkOwn = new WalkOwnPose();
        /// <summary>Lane B514 (<c>--no-walk-own-moves</c>): the walker keeps the leader's retargeted motion (before/after pictures).</summary>
        private readonly bool _noWalkOwnMoves = GameSettings.Flag("no-walk-own-moves");

        /// <summary>Self-check: the own move the walker showed last frame ("c002 0x1045"), or "" for the leader's retargeted motion.</summary>
        internal string WalkOwnMoveForTest =>
            _walkOwn.Source > 0 ? $"{_walkOwn.SourceModel} 0x{_walkOwn.Source:x4}" : "";

        /// <summary>Self-check: drawn frames the walker showed its own move on.</summary>
        internal int WalkOwnFrames { get; private set; }

        /// <summary>
        /// After the pose batch: poses the walking model with its own character's move for what the leader plays, or
        /// keeps the batch's retargeted pose; fades a change of source. Returns the bones posed.
        /// </summary>
        private int PoseWalkerOwnMove(GameStateView view)
        {
            if (_walkSlot < 0 || !_actors.TryGetValue((ushort)_walkSlot, out var n) || n.Instance == null
                || n.Bones is not { BoneCount: > 0 } bones || n.Frame is not { } a || n.Root == null || !n.Root.activeSelf)
            {
                _walkOwn.Source = -1;
                _walkOwn.HasLast = false;
                _walkOwn.Fading = false;
                return 0;
            }
            var st = _walkOwn;
            if (!ReferenceEquals(st.Instance, n.Instance))
            {
                st.Instance = n.Instance;
                st.Pose = null;
                st.ClipModel = "";
                st.FailedModel = "";
                st.Source = -1;
                st.HasLast = false;
                st.Fading = false;
            }
            st.Size(bones.BoneCount);

            bool cut = view.Cut;
            var cur = view.Current;
            double drawnTime = cur == null ? 0 : view.Previous is { } prev && !cut
                ? prev.GameTime + (cur.GameTime - prev.GameTime) * Mathf.Clamp01(view.Alpha)
                : cur.GameTime;

            // which source this frame
            int source = 0;
            string sourceModel = "";
            ReserveIdle.Clip? clip = null;
            if (!_noWalkOwnMoves && !Looks.LiveLook.Classic
                && WalkModel.TryOwnMotion(n.Model, a.Motion, out string clipModel, out int motion))
            {
                if (!string.Equals(st.ClipModel, clipModel, System.StringComparison.Ordinal))
                {
                    st.ClipModel = clipModel;
                    st.Pose = null;
                }
                if (st.Pose == null && st.FailedModel != clipModel)
                {
                    st.Pose = Animation.RetargetClipPose.TryCreate(clipModel, n.Model, bones, _library, out _);
                    // the clip model's import may still be on its way: only a model the library gave up on is not retried
                    if (st.Pose == null && _library != null && _library.Failed("chr", clipModel)) st.FailedModel = clipModel;
                }
                if (st.Pose != null && ReserveIdle.TryClip(clipModel, motion, out clip) && clip != null)
                {
                    source = motion;
                    sourceModel = clipModel;
                }
            }

            // a change of source fades from what was shown last frame (a cut or a first frame snaps)
            bool changed = source != st.Source || !string.Equals(sourceModel, st.SourceModel, System.StringComparison.Ordinal);
            if (changed)
            {
                if (st.HasLast && !cut && st.Source >= 0)
                {
                    System.Array.Copy(st.LastPos, st.FromPos, st.LastPos.Length);
                    System.Array.Copy(st.LastRot, st.FromRot, st.LastRot.Length);
                    System.Array.Copy(st.LastScale, st.FromScale, st.LastScale.Length);
                    st.Fading = true;
                    st.FadeStart = drawnTime;
                    st.FadeSeconds = WalkModel.FadeSeconds(a.MotionHokan);
                }
                else st.Fading = false;
                st.Source = source;
                st.SourceModel = sourceModel;
            }
            else if (cut) st.Fading = false;

            int posed = 0;
            if (source > 0 && clip != null && st.Pose != null)
            {
                var p = n.FramePrevious;
                bool same = !cut && p != null && p.Motion == a.Motion;
                float seconds = WalkModel.OwnClipSeconds(same ? p!.MotionFrame : float.NaN, a.MotionFrame, same,
                    n.FrameAlpha, a.MotionStart, a.MotionLength, clip.Frames, clip.Fps, WalkModel.Loops(WalkModel.MoveOf(a.Motion)));
                posed = st.Pose.Evaluate(clip, seconds, bones);
                WalkOwnFrames++;
            }

            int count = bones.BoneCount;
            float w = st.Fading ? WalkModel.FadeWeight(drawnTime - st.FadeStart, st.FadeSeconds) : 1f;
            if (w >= 1f) st.Fading = false;
            for (int i = 0; i < count; i++)
            {
                var t = bones.BoneTransform(i);
                if (t == null) continue;
                if (st.Fading)
                {
                    t.GetLocalPositionAndRotation(out var lp, out var lr);
                    lp = Vector3.LerpUnclamped(st.FromPos[i], lp, w);
                    lr = Quaternion.Slerp(st.FromRot[i], lr, w);
                    t.SetLocalPositionAndRotation(lp, lr);
                    t.localScale = Vector3.LerpUnclamped(st.FromScale[i], t.localScale, w);
                }
                t.GetLocalPositionAndRotation(out st.LastPos[i], out st.LastRot[i]);
                st.LastScale[i] = t.localScale;
            }
            st.HasLast = true;
            return posed;
        }
    }
}
