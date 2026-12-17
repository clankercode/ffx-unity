// FFXU (lane B514 review): the wall self-test's per-frame judge. Two faults in the first version: a run where the
// leader never moved (stick inside the dead zone, `--walk-stick=0.35`) still passed, and one room-entry snap
// (6603 units/s in room 351) became the "free speed", so every later frame counted as blocked.
#nullable enable
namespace FFXU.Modding
{
    /// <summary>Sorts the leader's frames during one stick direction into free, blocked and jump (a snap or teleport,
    /// faster than anyone runs), and adds up how far the leader really walked.</summary>
    public sealed class WallRunMeter
    {
        /// <summary>A direction must cover this far (units) or the self-test fails: the walk mode asks for 2 too.</summary>
        public const float MinTravel = 2f;

        /// <summary>Faster than this (units/s) is a snap, not a step: a run at ×1 is about 113/s.</summary>
        public const float MaxStepSpeed = 450f;

        /// <summary>Under this share of the free speed with the stick held counts as blocked.</summary>
        public const float BlockedShare = 0.15f;

        public enum Kind { Free, Blocked, Jump }

        public float Travelled { get; private set; }
        public float FreeSpeed { get; private set; }
        public int Jumps { get; private set; }
        public bool Moved => Travelled >= MinTravel;

        /// <summary>One frame: <paramref name="distance"/> moved on the ground plane in <paramref name="dt"/> seconds.</summary>
        public Kind Step(float distance, float dt)
        {
            if (!(dt > 0f) || float.IsNaN(distance) || float.IsInfinity(distance)) return Kind.Jump;
            float speed = distance / dt;
            if (speed > MaxStepSpeed) { Jumps++; return Kind.Jump; }
            Travelled += distance;
            if (speed > FreeSpeed) FreeSpeed = speed;
            return FreeSpeed > 0f && speed < FreeSpeed * BlockedShare ? Kind.Blocked : Kind.Free;
        }
    }
}
