#nullable enable
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Battle.Ragdolls
{
    /// <summary>
    /// What lane R5 knows of one character model: its ragdoll plan (made once from the model's own skeleton and skin)
    /// and the run cycle seen from the game, both kept for the session by the model's name.
    /// </summary>
    internal sealed class RagdollModel
    {
        public const int RunCapacity = 40;
        public readonly string Name;
        public readonly RagdollPlan? Plan;
        /// <summary>Each bone's place in the skin's space (model from bone), in the skeleton's order.</summary>
        public readonly Matrix4x4[] Bind;
        public readonly int Bones;
        /// <summary>
        /// The run cycle: the game's own pose of this character (each bone in its parent's space), one row per game
        /// update, while the game ran it across the field (the party leaving for an aeon, a run in to attack).
        /// </summary>
        public readonly Vector3[][] RunPosition;
        public readonly Quaternion[][] RunRotation;
        /// <summary>Each row's game time, in seconds from the first (an update carries one tick or several).</summary>
        public readonly float[] RunTime = new float[RunCapacity];
        public int RunFrames;
        private double _runFrom;
        /// <summary>The cycle's length in game seconds: its last row and one more gap like the one before it, back to the first.</summary>
        public float RunLength => RunFrames < 2 ? 0 : RunTime[RunFrames - 1] + (RunTime[RunFrames - 1] - RunTime[RunFrames - 2]);
        /// <summary>How fast the game moved the character while the cycle was taken, units a second.</summary>
        public float RunSpeed;
        /// <summary>
        /// The way the party's models face in their root's space (one exporter, one convention): measured when the first
        /// fighter falls, from where it stood facing the fiends.
        /// </summary>
        public static Vector3 PartyForward = Vector3.forward;
        public static bool PartyForwardKnown;
        private uint _runLast = uint.MaxValue;
        private bool _kept;

        public RagdollModel(string name, RagdollPlan? plan, Matrix4x4[] bind)
        {
            Name = name; Plan = plan; Bind = bind; Bones = bind.Length;
            RunPosition = new Vector3[RunCapacity][];
            RunRotation = new Quaternion[RunCapacity][];
        }

        public const int ShortestRun = 8;
        public bool HasRun => RunFrames >= ShortestRun;

        /// <summary>
        /// Takes one update of the game's pose, at game time <paramref name="gameTime"/> (s), while the game runs the
        /// character at <paramref name="speed"/>: updates in a row. The first run of at least <see cref="ShortestRun"/>
        /// updates is kept (up to <see cref="RunCapacity"/>); a shorter one is replaced by the next.
        /// </summary>
        public void Record(uint update, double gameTime, float speed, Vector3[] position, Quaternion[] rotation)
        {
            if (update == _runLast || _kept) return;
            bool next = update == _runLast + 1;
            _runLast = update;
            if (!next && HasRun || RunFrames >= RunCapacity) { _kept = true; return; }
            if (!next) RunFrames = 0;
            // a row no later than the one before (a clock that stood still) adds no time: it is not kept
            if (RunFrames > 0 && gameTime - _runFrom <= RunTime[RunFrames - 1] + 1e-4) return;
            if (RunFrames == 0) _runFrom = gameTime;
            var p = RunPosition[RunFrames] ??= new Vector3[Bones];
            var r = RunRotation[RunFrames] ??= new Quaternion[Bones];
            System.Array.Copy(position, p, Mathf.Min(Bones, position.Length));
            System.Array.Copy(rotation, r, Mathf.Min(Bones, rotation.Length));
            RunTime[RunFrames] = (float)(gameTime - _runFrom);
            RunSpeed = RunFrames == 0 ? speed : Mathf.Lerp(RunSpeed, speed, 1f / (RunFrames + 1));
            RunFrames++;
        }

        /// <summary>The run cycle <paramref name="seconds"/> of game time in (looped over <see cref="RunLength"/>), into the arrays.</summary>
        public void Run(float seconds, Vector3[] position, Quaternion[] rotation)
        {
            int n = RunFrames;
            float t = Mathf.Repeat(seconds, RunLength);
            int a = 0;
            while (a + 1 < n && RunTime[a + 1] <= t) a++;
            int b = (a + 1) % n;
            float span = (b == 0 ? RunLength : RunTime[b]) - RunTime[a];
            float w = span > 1e-6f ? Mathf.Clamp01((t - RunTime[a]) / span) : 0;
            for (int i = 0; i < Bones && i < position.Length; i++)
            {
                position[i] = Vector3.Lerp(RunPosition[a][i], RunPosition[b][i], w);
                rotation[i] = Quaternion.Slerp(RunRotation[a][i], RunRotation[b][i], w);
            }
        }
    }

    /// <summary>The session's <see cref="RagdollModel"/>s by model name.</summary>
    internal static class RagdollModels
    {
        private static readonly Dictionary<string, RagdollModel> ByName = new();

        /// <summary>
        /// The model of the character in <paramref name="slot"/>, made the first time it is asked for through
        /// <see cref="Animation.IRigView"/> (reads the shown model's meshes: allocates then, never after). Null while no
        /// model is attached there.
        /// </summary>
        public static RagdollModel? Of(StateView3D world, ushort slot, string name, List<Transform> bones, List<int> parents, List<int> elements,
            List<Matrix4x4> rests)
        {
            var rig = world.RigView(slot);
            if (rig == null || !rig.Skeleton(bones, parents, elements, rests)) return null;
            return Of(rig, name, bones, parents, elements, rests, world.ActorModel(slot));
        }

        /// <summary>
        /// Direct <see cref="Animation.IRigView"/> entry point (also used by EditMode tests). A non-replacement rig with
        /// <paramref name="classicModel"/> measures the model's stored meshes (review B173: not the renderers' current
        /// smoothed or draped ones), as before the seam.
        /// </summary>
        internal static RagdollModel? Of(Animation.IRigView rig, string name, List<Transform> bones, List<int> parents, List<int> elements,
            List<Matrix4x4> rests, ClassicLibrary.Instance? classicModel = null)
        {
            if (bones.Count == 0 && !rig.Skeleton(bones, parents, elements, rests)) return null;
            if (rig.RootTransform == null) return null;
            string key = rig.IsReplacement ? name + "#replacement" : name;
            if (ByName.TryGetValue(key, out var known) && known.Bones == bones.Count) return known;
            var bind = new Matrix4x4[bones.Count];
            var skin = new SkinMoment[bones.Count];
            RagdollPlan? plan = null;
            if (bones.Count > 1 && RagdollPlan.Measure(rig, bones, parents, rests, bind, skin, out float size, classicModel))
                plan = RagdollPlan.Build(parents.ToArray(), bind, skin, size, OptionsFor(rig, bones));
            var model = new RagdollModel(name, plan is { Bodies: { Length: > 1 } } ? plan : null, bind);
            ByName[key] = model;
            Animation.RigReadAudit.NoteRagdollModel(rig.Mapped);
            Debug.Log(model.Plan is { } p
                ? $"ffx ragdolls: {name}{(rig.IsReplacement ? " (replacement)" : "")}: {bones.Count} bones, {p.Bodies.Length} bodies, size {p.Size:F1}"
                : $"ffx ragdolls: {name}: no ragdoll ({bones.Count} bones; no readable skin)");
            return model;
        }

        /// <summary>
        /// Lane B589: the plan options for a model seen through <paramref name="rig"/>: its skull is the bone the rig
        /// names <c>Head</c> (a mapped or retargeted view; a classic view names none and keeps the plan as before).
        /// </summary>
        internal static RagdollPlan.Options OptionsFor(Animation.IRigView rig, List<Transform> bones) =>
            new() { Skull = rig.Bone(Animation.CanonicalRig.Head) is { } head ? bones.IndexOf(head) : -1 };

        /// <summary>For EditMode tests: clear cached plans.</summary>
        internal static void ResetForTest() => ByName.Clear();
    }
}
