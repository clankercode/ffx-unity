// FFXU (lane B600, mp-figures): what one walking figure keeps between frames to move as its own character: the pose
// set of its clips, the tracks of the bones only it has, and the fade between two sources. Lanes B514, B568 and B570
// wrote it for the field leader alone (StateView3D.WalkPose.cs); one instance per figure now holds it, so a second
// figure (another player's, Field.RemoteFigureStage) is posed by the same code from other inputs. The caller picks the
// source and the clip's time each frame, then: Bind, Build, Show, (evaluate), Finish. No allocation per frame.
#nullable enable
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>Lane B600: one walking figure's own-move pose and its fades (see the file's head).</summary>
    internal sealed class WalkFigurePose
    {
        public ClassicLibrary.Instance? Instance;
        public string ClipModel = "";
        public Animation.RetargetClipPose? Pose;
        /// <summary>The clip model a pose could not be built for on this instance: not retried every frame.</summary>
        public string FailedModel = "";
        /// <summary>Lane B570: the one pose set the shown model's mesh carries (a field-only HD Auron), or null.</summary>
        public WalkModel.PoseSet? FixedSet;
        /// <summary>What was shown last frame: 0 the leader's retargeted motion, else the own motion number (-1: nothing).</summary>
        public int Source = -1;
        public string SourceModel = "";
        /// <summary>The move <see cref="Source"/> was shown for, where the caller says it (<see cref="Show"/>).</summary>
        public WalkModel.Move SourceMove;
        public bool HasLast, Fading;
        public double FadeStart;
        public float FadeSeconds;
        private Vector3[] _lastPos = System.Array.Empty<Vector3>(), _fromPos = System.Array.Empty<Vector3>();
        private Quaternion[] _lastRot = System.Array.Empty<Quaternion>(), _fromRot = System.Array.Empty<Quaternion>();
        private Vector3[] _lastScale = System.Array.Empty<Vector3>(), _fromScale = System.Array.Empty<Vector3>();

        /// <summary>The figure is not drawn: what was shown is forgotten, so it comes back without a fade.</summary>
        public void Drop()
        {
            Source = -1;
            HasLast = false;
            Fading = false;
        }

        /// <summary>The instance posed this frame: another one starts over, and the buffers take its bone count.</summary>
        public void Bind(ClassicLibrary.Instance instance, int boneCount)
        {
            if (!ReferenceEquals(Instance, instance))
            {
                Instance = instance;
                Pose = null;
                ClipModel = "";
                FailedModel = "";
                Drop();
            }
            if (_lastPos.Length == boneCount) return;
            _lastPos = new Vector3[boneCount]; _lastRot = new Quaternion[boneCount]; _lastScale = new Vector3[boneCount];
            _fromPos = new Vector3[boneCount]; _fromRot = new Quaternion[boneCount]; _fromScale = new Vector3[boneCount];
            HasLast = false;
            Fading = false;
        }

        /// <summary>
        /// Lane B568: the pose of the shown character's own clips, built once for its standard model
        /// <paramref name="ownModel"/> (it also poses the bones another character's motion cannot reach).
        /// </summary>
        public void Build(string ownModel, string visual, StateView3D.BoneDriver bones, ClassicLibrary? library)
        {
            if (!string.Equals(ClipModel, ownModel, System.StringComparison.Ordinal))
            {
                ClipModel = ownModel;
                Pose = null;
            }
            if (Pose != null || FailedModel == ownModel) return;
            Pose = Animation.RetargetClipPose.TryCreate(ownModel, visual, bones, library, out _);
            if (Pose != null) SetOwnTracks(Pose, ownModel, visual, bones, library);
            // lane B570: the pose set the shown model's mesh carries, from the same (cached) match. Review B570: only
            // for the member's own HD model (c00N -> c10N), as SetOwnTracks: an outfit (c002 -> c121) has no
            // bone match with the standard model, and building one would log and cache a meaningless map
            FixedSet = Pose != null && !string.Equals(ownModel, visual, System.StringComparison.OrdinalIgnoreCase)
                && WalkModel.PartyCharacter(ownModel) == WalkModel.PartyCharacter(visual)
                ? StateView3D.BuildModelRetarget(library, ownModel, visual)?.FixedPoseSet : null;
            // the clip model's import may still be on its way: only a model the library gave up on is not retried
            if (Pose == null && library != null && library.Failed("chr", ownModel)) FailedModel = ownModel;
        }

        /// <summary>
        /// What is shown this frame. A change of source fades from the last shown pose over
        /// <paramref name="fadeSeconds"/> of game time; a cut or a first frame snaps. <paramref name="move"/>: for a clip timed
        /// by the leader's motion, whose move that is. Another move is a change too: who has no run plays the one clip for both
        /// (Yunalesca), and the leader's run does not begin where the walk was.
        /// </summary>
        public void Show(int source, string sourceModel, bool cut, double drawnTime, float fadeSeconds, WalkModel.Move move = WalkModel.Move.None)
        {
            bool changed = source != Source || move != SourceMove || !string.Equals(sourceModel, SourceModel, System.StringComparison.Ordinal);
            if (changed)
            {
                if (HasLast && !cut && Source >= 0)
                {
                    System.Array.Copy(_lastPos, _fromPos, _lastPos.Length);
                    System.Array.Copy(_lastRot, _fromRot, _lastRot.Length);
                    System.Array.Copy(_lastScale, _fromScale, _lastScale.Length);
                    Fading = true;
                    FadeStart = drawnTime;
                    FadeSeconds = fadeSeconds;
                }
                else Fading = false;
                Source = source;
                SourceModel = sourceModel;
                SourceMove = move;
            }
            else if (cut) Fading = false;
        }

        /// <summary>After the bones took this frame's pose: blends a running fade in and keeps what is shown.</summary>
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
                    lp = Vector3.LerpUnclamped(_fromPos[i], lp, w);
                    lr = Quaternion.Slerp(_fromRot[i], lr, w);
                    t.SetLocalPositionAndRotation(lp, lr);
                    t.localScale = Vector3.LerpUnclamped(_fromScale[i], t.localScale, w);
                }
                t.GetLocalPositionAndRotation(out _lastPos[i], out _lastRot[i]);
                _lastScale[i] = t.localScale;
            }
            HasLast = true;
        }

        /// <summary>
        /// Lane B568: gives <paramref name="pose"/> the clip tracks of <paramref name="clipModel"/> (the shown character's
        /// standard model) for the shown bones its canonical rig leaves unmapped. The same model takes each bone's own
        /// element; its HD model (<c>c10N</c>) takes the standard model's matched element, turned by the two skeletons'
        /// rest offsets, at its own rest lengths. Built once per pose (not per frame).
        /// </summary>
        private static void SetOwnTracks(Animation.RetargetClipPose pose, string clipModel, string visual,
            StateView3D.BoneDriver bones, ClassicLibrary? library)
        {
            var rig = pose.Rig.Bones;
            var raw = bones.RawElements;
            int count = rig.Length;
            if (raw.Length < count) return;
            var track = new int[count];
            bool same = string.Equals(clipModel, visual, System.StringComparison.OrdinalIgnoreCase);
            Looks.ModelDetail.SkeletonRetargetMap? match = null;
            if (!same && WalkModel.PartyCharacter(clipModel) == WalkModel.PartyCharacter(visual))
                match = StateView3D.BuildModelRetarget(library, clipModel, visual);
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
    }
}
