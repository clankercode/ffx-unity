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
        /// <summary>The leader's own-move state (lane B600: one <see cref="WalkFigurePose"/> per drawn figure).</summary>
        private readonly WalkFigurePose _walkOwn = new WalkFigurePose();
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
        /// After the pose batch: poses the walking model with its own character's move for what the leader plays, or
        /// keeps the batch's retargeted pose; fades a change of source. Returns the bones posed.
        /// </summary>
        private int PoseWalkerOwnMove(GameStateView view)
        {
            if (_walkSlot < 0 || !_actors.TryGetValue((ushort)_walkSlot, out var n) || n.Instance == null
                || n.Bones is not { BoneCount: > 0 } bones || n.Frame is not { } a || n.Root == null || !n.Root.activeSelf)
            {
                _walkOwn.Drop();
                return 0;
            }
            var st = _walkOwn;
            st.Bind(n.Instance, bones.BoneCount);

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
            bool classic = Looks.LiveLook.Classic;
            bool own = !_noWalkOwnMoves && (!classic || WalkModel.OwnRestInClassic(n.Model));
            // lane B568: the pose of the shown character's own clips, built once for its standard model (it also poses the
            // bones the leader's retargeted motion cannot reach while that motion plays)
            if (own && WalkModel.TryOwnRest(n.Model, out string ownModel, out int restMotion))
            {
                st.Build(ownModel, n.Model, bones, _library);
                if (st.Pose != null)
                {
                    // lane B570: under the leader's motion the own bones rest in the set the shown mesh carries
                    source = WalkModel.WalkerClips(n.Model, a.Motion,
                        !_walkLeaderMotion && (!classic || WalkModel.ClassicPlaysOwnMoves(n.Model)), st.FixedSet,
                        out string clipModel, out clip, out rest, out _);
                    if (source > 0) sourceModel = clipModel;
                }
            }

            // a change of source fades from what was shown last frame (a cut or a first frame snaps)
            st.Show(source, sourceModel, cut, drawnTime, WalkModel.FadeSeconds(a.MotionHokan),
                source > 0 ? WalkModel.MoveOf(a.Motion) : WalkModel.Move.None);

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
                var move = WalkModel.MoveOf(a.Motion);
                float seconds = WalkModel.OwnClipTime(move, drawnTime, same ? p!.MotionFrame : float.NaN,
                    a.MotionFrame, same, n.FrameAlpha, a.MotionStart, a.MotionLength, clip.Frames, clip.Fps,
                    WalkModel.MoveRate(WalkModel.CharacterOf(n.Model), move));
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

            st.Finish(bones, drawnTime);
            return posed;
        }
    }
}
