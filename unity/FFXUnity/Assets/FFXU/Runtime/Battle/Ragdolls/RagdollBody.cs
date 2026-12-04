#nullable enable
using UnityEngine;

namespace FFXU.Runtime.Battle.Ragdolls
{
    /// <summary>One KO'd fighter drawn by lane R5: its rig while it lies, its way back once revived.</summary>
    internal sealed class RagdollBody
    {
        public ushort Slot, ActorId;
        public int Battler;
        public RagdollModel Model = null!;
        public RagdollRig? Rig;
        public readonly StateView3D.BodyOverride Over = new() { Direct = true, OwnsRoot = true, KeepShown = true };
        /// <summary>The skeleton as the model's bones are driven: each bone, its parent, its element in the snapshot.</summary>
        public Transform[] Bones = System.Array.Empty<Transform>();
        public int[] Parents = System.Array.Empty<int>(), Elements = System.Array.Empty<int>();

        /// <summary>The game update and the game's facing when it fell, and the floor it fell to.</summary>
        public uint KoUpdate;
        public Quaternion KoTurn = Quaternion.identity;
        public float Floor;

        // ---- the way back ----
        public bool Returning;
        public RagdollReturn Way;
        /// <summary>The update (with the drawing's share of the next) the revive was drawn at.</summary>
        public float ReviveAt;
        /// <summary>Where it got up (the ground under its hips), the way it faced lying, and its forward in its root's space.</summary>
        public Vector3 LiePoint;
        public Vector3 Forward = Vector3.forward;
        /// <summary>The pose it lay in, each bone in its parent's space.</summary>
        public Vector3[] LiePosition = System.Array.Empty<Vector3>(), LieScale = System.Array.Empty<Vector3>();
        public Quaternion[] LieRotation = System.Array.Empty<Quaternion>();
        public bool Hurried;
        /// <summary>How high its lowest bone was above the floor as it lay (below it: negative); how far along the way back it is (planned seconds).</summary>
        public float LieLowest, Progress;
        /// <summary>The game opened this fighter's command (or acted with it) during the way back, at this game time (s).</summary>
        public float NeededAt = -1;

        // ---- its weapons (actors of their own, each bound to one of its elements) ----
        public const int MostWeapons = 4;
        public readonly RagdollWeapon[] Weapons = { new(), new(), new(), new() };
        public int WeaponCount;

        // ---- for the checks ----
        public float MostSpeed, PushedSpeed;
        public int Pushes;
        /// <summary>Each bone's place as drawn last frame (the hand-back's jump is measured against it).</summary>
        public Vector3[] Drawn = System.Array.Empty<Vector3>();
        /// <summary>The most any bone moved between the last two frames of the way back.</summary>
        public float LastStep;
        public float LastMotion;

        public bool Limp => Rig != null && !Returning;
    }

    /// <summary>A weapon a KO'd fighter holds: an actor bound to one of its elements, carried by the drawn hand.</summary>
    internal sealed class RagdollWeapon
    {
        public int Slot = -1, Bone = -1;
        public string Model = "";
        // Direct: the weapon's own parts keep the pose they had when it fell (the game's matrices for them carry the
        // holder's place); its root follows the hand
        public readonly StateView3D.BodyOverride Over = new() { Direct = true, OwnsRoot = true, KeepShown = true };
        /// <summary>The weapon's root in the hand's frame (world units), and its turn against the hand's.</summary>
        public Vector3 GripAt;
        public Quaternion GripTurn = Quaternion.identity;
        /// <summary>The weapon's far end in the hand's frame at the fall: the check measures against it.</summary>
        public Vector3 Tip;
        /// <summary>How far the weapon's root was from the hand in the game's own pose, the frame before the fall.</summary>
        public float GameRootFromHand;
    }
}
