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
        public int RunFrames;
        /// <summary>How fast the game moved the character while the cycle was taken, units a second.</summary>
        public float RunSpeed;
        /// <summary>
        /// The way the party's models face in their root's space (one exporter, one convention): measured when the first
        /// fighter falls, from where it stood facing the fiends.
        /// </summary>
        public static Vector3 PartyForward = Vector3.forward;
        public static bool PartyForwardKnown;
        private uint _runLast;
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
        /// Takes one update of the game's pose while the game runs the character at <paramref name="speed"/>: updates in
        /// a row. The first run of at least <see cref="ShortestRun"/> updates is kept (up to <see cref="RunCapacity"/>);
        /// a shorter one is replaced by the next.
        /// </summary>
        public void Record(uint update, float speed, Vector3[] position, Quaternion[] rotation)
        {
            if (update == _runLast || _kept) return;
            bool next = update == _runLast + 1;
            _runLast = update;
            if (!next && HasRun || RunFrames >= RunCapacity) { _kept = true; return; }
            if (!next) RunFrames = 0;
            var p = RunPosition[RunFrames] ??= new Vector3[Bones];
            var r = RunRotation[RunFrames] ??= new Quaternion[Bones];
            System.Array.Copy(position, p, Mathf.Min(Bones, position.Length));
            System.Array.Copy(rotation, r, Mathf.Min(Bones, rotation.Length));
            RunSpeed = RunFrames == 0 ? speed : Mathf.Lerp(RunSpeed, speed, 1f / (RunFrames + 1));
            RunFrames++;
        }

        /// <summary>The run cycle at <paramref name="frame"/> (in updates, looped), into the arrays.</summary>
        public void Run(float frame, Vector3[] position, Quaternion[] rotation)
        {
            int n = RunFrames;
            float f = Mathf.Repeat(frame, n);
            int a = (int)f, b = (a + 1) % n;
            float w = f - a;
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
        /// The model of the character in <paramref name="slot"/>, made the first time it is asked for (reads the
        /// model's meshes: allocates then, never after). Null while no model is attached there.
        /// </summary>
        public static RagdollModel? Of(StateView3D world, ushort slot, string name, List<Transform> bones, List<int> parents, List<int> elements,
            List<Matrix4x4> rests)
        {
            if (!world.Skeleton(slot, bones, parents, elements, rests) || world.ActorModel(slot) is not { } instance) return null;
            if (ByName.TryGetValue(name, out var known) && known.Bones == bones.Count) return known;
            var bind = new Matrix4x4[bones.Count];
            var skin = new SkinMoment[bones.Count];
            RagdollPlan? plan = null;
            if (bones.Count > 1 && RagdollPlan.Measure(instance, bones, parents, rests, bind, skin, out float size))
                plan = RagdollPlan.Build(parents.ToArray(), bind, skin, size);
            var model = new RagdollModel(name, plan is { Bodies: { Length: > 1 } } ? plan : null, bind);
            ByName[name] = model;
            Debug.Log(model.Plan is { } p
                ? $"ffx ragdolls: {name}: {bones.Count} bones, {p.Bodies.Length} bodies, size {p.Size:F1}"
                : $"ffx ragdolls: {name}: no ragdoll ({bones.Count} bones; no readable skin)");
            return model;
        }
    }
}
