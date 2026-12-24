// FFXU (lane mp-fiends-host): how a fiend stands on the ground. Many monsters' files have their origin in the middle of the
// body (birds, dragons, worms, dolls), so a model set down by its origin stands in the floor to the waist. Its lowest drawn
// point over its whole stance is looked for once and the model raised until that rests on the ground; one that is over the
// ground of itself stays there. The same look finds the highest point, where the name tag hangs.
#nullable enable
using UnityEngine;

namespace FFXU.Runtime.Field
{
    internal sealed class FiendSeat
    {
        /// <summary>
        /// The most poses of a stance that are looked at, evenly over its loop. Over the game's 340 models 24 miss the lowest point
        /// of all frames by 0.24 units at most; 3 miss it by up to 4.5 (m035's wings), 8 by up to 2.1.
        /// </summary>
        internal const int MostPoses = 24;

        private readonly int _poses;
        private int _next;
        private float _low = float.MaxValue, _high = float.MinValue;
        private ReserveIdle.Clip? _stance;
        /// <summary>It is the seat of a stance, not of the rest pose.</summary>
        public readonly bool OfStance;

        public FiendSeat(ReserveIdle.Clip? stance)
        {
            _stance = stance;
            OfStance = stance != null;
            _poses = stance != null ? Mathf.Clamp(stance.Frames, 1, MostPoses) : 1;
        }

        public bool Done => _next >= _poses;

        /// <summary>By how much the model is raised over the figure's feet; never under 0.</summary>
        public float Raise => _low < 0f ? -_low : 0f;

        /// <summary>The top of the raised model over the ground, at least 1.</summary>
        public float Height => Mathf.Max(1f, _high + Raise);

        /// <summary>
        /// Looks at the next pose of <paramref name="model"/>, which is left in it: one a call, for a large model's costs a
        /// millisecond. Any instance of the same model will do, shown or not, however high it hangs.
        /// </summary>
        public void Step(ClassicLibrary.Instance model, StateView3D.BoneDriver bones)
        {
            if (Done) return;
            if (_stance != null) bones.Play(_stance, _stance.Length * _next / _poses);
            float foot = model.Root.transform.position.y;
            for (int i = 0; i < model.Parts.Count; i++) RemoteFigureStage.Reach(model.Parts[i].Renderer, foot, ref _low, ref _high);
            if (++_next >= _poses) _stance = null; // the figures hold on to what they play
        }
    }
}
