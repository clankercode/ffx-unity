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
            /// <summary>Lane B570: the one pose set the shown model's mesh carries (a field-only HD Auron), or null.</summary>
            public WalkModel.PoseSet? FixedSet;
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
        /// <summary>
        /// Lane B570 (<c>--walk-leader-motion</c>): the walker keeps the leader's retargeted motion for its field moves too,
        /// its own bones still taking its own rest (pictures of that path, which every scripted motion takes).
        /// </summary>
        private readonly bool _walkLeaderMotion = GameSettings.Flag("walk-leader-motion");

        /// <summary>Self-check: the own move the walker showed last frame ("c002 0x1045"), or "" for the leader's retargeted motion.</summary>
        internal string WalkOwnMoveForTest =>
            _walkOwn.Source > 0 ? $"{_walkOwn.SourceModel} 0x{_walkOwn.Source:x4}" : "";

        /// <summary>Self-check: drawn frames the walker showed its own move on.</summary>
        internal int WalkOwnFrames { get; private set; }

        /// <summary>Lane B568 self-check: drawn frames the walker's own bones took its own battle idle under the leader's motion.</summary>
        internal int WalkOwnBoneFrames { get; private set; }

        /// <summary>Lane B568 self-check: the walker's bones posed from its own clips' tracks (0: none yet).</summary>
        internal int WalkOwnTrackCount => _walkOwn.Pose?.OwnTrackCount ?? 0;

        /// <summary>
        /// Lane B568: whether the walking model <paramref name="visual"/> plays its own move for leader motion
        /// <paramref name="motion"/> (its hidden parts follow: <see cref="WalkModel.WalkerHiddenParts"/>).
        /// </summary>
        private bool WalkerPlaysOwnMove(string visual, uint motion) =>
            !_noWalkOwnMoves && !_walkLeaderMotion && !Looks.LiveLook.Classic && WalkModel.TryOwnMotion(visual, motion, out _, out _);

        /// <summary>
        /// Lane B568: gives <paramref name="pose"/> the clip tracks of <paramref name="clipModel"/> (the shown character's
        /// standard model) for the shown bones its canonical rig leaves unmapped. The same model takes each bone's own
        /// element; its HD model (<c>c10N</c>) takes the standard model's matched element, turned by the two skeletons'
        /// rest offsets, at its own rest lengths. Built once per pose (not per frame).
        /// </summary>
        private void SetWalkerOwnTracks(Animation.RetargetClipPose pose, string clipModel, string visual, BoneDriver bones)
        {
            var rig = pose.Rig.Bones;
            var raw = bones.RawElements;
            int count = rig.Length;
            if (raw.Length < count) return;
            var track = new int[count];
            bool same = string.Equals(clipModel, visual, System.StringComparison.OrdinalIgnoreCase);
            Looks.ModelDetail.SkeletonRetargetMap? match = null;
            if (!same && WalkModel.PartyCharacter(clipModel) == WalkModel.PartyCharacter(visual)) match = BuildModelRetarget(clipModel, visual);
            if (!same && match == null) return;
            Unity.Mathematics.quaternion[]? pre = match != null ? new Unity.Mathematics.quaternion[count] : null;
            Unity.Mathematics.quaternion[]? post = match != null ? new Unity.Mathematics.quaternion[count] : null;
            for (int i = 0; i < count; i++)
            {
                track[i] = -1;
                if (pre != null) { pre[i] = Unity.Mathematics.quaternion.identity; post![i] = Unity.Mathematics.quaternion.identity; }
                if (rig[i].Slot >= 0 || rig[i].FollowBone >= 0 || raw[i] < 0) continue;
                if (match == null) { track[i] = raw[i]; continue; }
                if (!match.TryMap(raw[i], out int low, out var offset, out bool hasOffset) || low < 0) continue;
                track[i] = low;
                if (hasOffset) post![i] = Unity.Mathematics.math.normalize((Unity.Mathematics.quaternion)offset.rotation);
                int parent = rig[i].Parent;
                if (parent >= 0 && parent < count && raw[parent] >= 0
                    && match.TryMap(raw[parent], out _, out var parentOffset, out bool parentHas) && parentHas)
                    pre![i] = Unity.Mathematics.math.inverse(
                        Unity.Mathematics.math.normalize((Unity.Mathematics.quaternion)parentOffset.rotation));
            }
            pose.SetOwnTracks(track, pre, post, clipPositions: same);
        }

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
            ReserveIdle.Clip? rest = null;
            bool own = !_noWalkOwnMoves && !Looks.LiveLook.Classic;
            // lane B568: the pose of the shown character's own clips, built once for its standard model (it also poses the
            // bones the leader's retargeted motion cannot reach while that motion plays)
            if (own && WalkModel.TryOwnRest(n.Model, out string ownModel, out int restMotion))
            {
                if (!string.Equals(st.ClipModel, ownModel, System.StringComparison.Ordinal))
                {
                    st.ClipModel = ownModel;
                    st.Pose = null;
                }
                if (st.Pose == null && st.FailedModel != ownModel)
                {
                    st.Pose = Animation.RetargetClipPose.TryCreate(ownModel, n.Model, bones, _library, out _);
                    if (st.Pose != null) SetWalkerOwnTracks(st.Pose, ownModel, n.Model, bones);
                    // lane B570: the pose set the shown model's mesh carries, from the same (cached) match. Review B570: only
                    // for the member's own HD model (c00N -> c10N), as SetWalkerOwnTracks: an outfit (c002 -> c121) has no
                    // bone match with the standard model, and building one would log and cache a meaningless map
                    st.FixedSet = st.Pose != null && !string.Equals(ownModel, n.Model, System.StringComparison.OrdinalIgnoreCase)
                        && WalkModel.PartyCharacter(ownModel) == WalkModel.PartyCharacter(n.Model)
                        ? BuildModelRetarget(ownModel, n.Model)?.FixedPoseSet : null;
                    // the clip model's import may still be on its way: only a model the library gave up on is not retried
                    if (st.Pose == null && _library != null && _library.Failed("chr", ownModel)) st.FailedModel = ownModel;
                }
                if (st.Pose != null)
                {
                    // lane B570: under the leader's motion the own bones rest in the set the shown mesh carries
                    source = WalkModel.WalkerClips(n.Model, a.Motion, !_walkLeaderMotion, st.FixedSet,
                        out string clipModel, out clip, out rest, out _);
                    if (source > 0) sourceModel = clipModel;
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

            // review B568: the parts follow the source posed this frame. The actor pass guessed it from the leader's motion
            // alone; while the own clip or pose is still loading the walker shows the leader's retargeted motion, which
            // moves the battle parts (Auron's free arm), so the field parts would show unposed for those frames. Same frame,
            // before drawing: no flicker. A no-op whenever the guess was right; a fully hidden walker stays hidden.
            if (!_noHiddenParts && n.HiddenApplied != ulong.MaxValue && WalkModel.IsCrossCharacter(n.GameModel, n.Model))
                n.HiddenApplied = _hidden.Apply(n.Instance, WalkModel.WalkerHiddenParts(n.Model, source > 0), n.HiddenApplied);

            int posed = 0;
            if (source > 0 && clip != null && st.Pose != null)
            {
                var p = n.FramePrevious;
                bool same = !cut && p != null && p.Motion == a.Motion;
                float seconds = WalkModel.OwnClipTime(WalkModel.MoveOf(a.Motion), drawnTime, same ? p!.MotionFrame : float.NaN,
                    a.MotionFrame, same, n.FrameAlpha, a.MotionStart, a.MotionLength, clip.Frames, clip.Fps);
                posed = st.Pose.Evaluate(clip, seconds, bones);
                WalkOwnFrames++;
            }
            else if (rest != null && st.Pose != null)
            {
                // lane B568: the leader's retargeted motion poses the bones every member shares; the rest (a tail, fingers)
                // take the shown character's own battle idle (the pose set of the parts it shows then), at its own rate
                posed = st.Pose.PoseOwnBones(rest, WalkModel.OwnClipTime(WalkModel.Move.Stand, drawnTime, float.NaN, 0f,
                    false, 1f, 0f, 0f, rest.Frames, rest.Fps), bones);
                WalkOwnBoneFrames++;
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
