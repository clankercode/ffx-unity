// FFXU (lane B600, mp-figures): the walk mesh under one figure. Looking through a room's whole walk mesh for every figure
// on every frame is wasted work: the triangles round the figure are kept and only they are asked until it has walked out
// of them or another floor is published. The answer is the same as of the whole mesh (RemoteFigureStage.FloorNear).
#nullable enable
using FFXU.Runtime.Rooms3D;
using UnityEngine;

namespace FFXU.Runtime.Field
{
    internal sealed class RemoteFigureFloor
    {
        /// <summary>How far the figure may walk, and rise or fall, before the triangles are looked up again.</summary>
        private const float Reach = 10f, Rise = 6f;

        /// <summary>The triangles round one place, kept while it stays among them.</summary>
        private sealed class Kept
        {
            private Vector3[] _near = System.Array.Empty<Vector3>();
            private int _count, _version;
            private bool _known, _has;
            private Vector3 _centre, _at;
            private float _y;
            public int Searches;

            public bool Near(Vector3 at, out float y)
            {
                bool same = _known && _version == WalkFloor.Version;
                if (same && at == _at && at.y == _at.y) { y = _y; return _has; }
                float dx = at.x - _centre.x, dz = at.z - _centre.z;
                const float reach = Reach - 0.1f, rise = Rise - 0.1f;
                if (!same || !(dx * dx + dz * dz <= reach * reach) || !(Mathf.Abs(at.y - _centre.y) <= rise))
                {
                    _count = Gather(at, Reach, RemoteFigures.FloorReach + Rise, ref _near);
                    _centre = at;
                    _version = WalkFloor.Version;
                    _known = true;
                    Searches++;
                }
                _at = at;
                _has = Nearest(_near, _count, at, out _y);
                y = _y;
                return _has;
            }
        }

        private readonly Kept _received = new Kept(), _walked = new Kept();
        /// <summary>It stands on a floor: that floor's height, and the floor's and the received height when they last agreed.</summary>
        private bool _on;
        private float _floor, _floorThen, _receivedThen;

        /// <summary>Times the whole walk mesh was read (the tests).</summary>
        internal int Searches => _received.Searches + _walked.Searches;

        /// <summary>As <see cref="RemoteFigureStage.FloorNear"/>.</summary>
        public bool Near(Vector3 at, out float y) => _received.Near(at, out y);

        /// <summary>The two heights agree within this much.</summary>
        private const float Agree = 1f;

        /// <summary>
        /// The height the feet stand at: the floor near the received height, if there is one. Else one of the two left the
        /// other since they agreed. The ground did (a bank walked up while the received height stays behind, for want of
        /// news or because the mod does not know it): the figure goes on along the ground it walked on, and past the walk
        /// mesh's edge at that ground's last height. The received height did (a lift, a ladder, a jump), or it never
        /// stood on a floor: the received height is right. <paramref name="cut"/>: it jumped here, nothing is carried over.
        /// </summary>
        public float Stand(Vector3 at, bool cut)
        {
            if (cut) _on = false;
            if (_received.Near(at, out float y))
            {
                if (!_on || Mathf.Abs(y - at.y) <= Agree) { _floorThen = y; _receivedThen = at.y; }
                _on = true;
                return _floor = y;
            }
            if (!_on) return at.y;
            if (_walked.Near(new Vector3(at.x, _floor, at.z), out y)) _floor = y;
            if (Mathf.Abs(at.y - _receivedThen) <= Mathf.Abs(_floor - _floorThen)) return _floor;
            _on = false;
            return at.y;
        }

        /// <summary>The walk mesh's triangles within <paramref name="reach"/> of a point sideways and <paramref name="height"/> up and down.</summary>
        internal static int Gather(Vector3 at, float reach, float height, ref Vector3[] into)
        {
            // GatherNear looks only StepUp over the point it is given
            var from = new Vector3(at.x, at.y + height - WalkFloor.StepUp, at.z);
            return WalkFloor.GatherNear(from, reach, from.y - at.y + height, ref into);
        }

        /// <summary>Of the triangles over or under the point, the height nearest it, at most <see cref="RemoteFigures.FloorReach"/> away.</summary>
        internal static bool Nearest(Vector3[] tris, int count, Vector3 at, out float y)
        {
            y = 0f;
            float best = RemoteFigures.FloorReach;
            bool found = false;
            for (int i = 0; i + 2 < count; i += 3)
            {
                if (!Battle.Ragdolls.RagdollFloor.TryTriangleHeightAt(tris[i], tris[i + 1], tris[i + 2], at.x, at.z, out float h)) continue;
                float d = Mathf.Abs(h - at.y);
                if (!(d <= best)) continue;
                best = d;
                y = h;
                found = true;
            }
            return found;
        }
    }
}
