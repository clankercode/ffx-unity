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
        /// <summary>The most any held weapon's far end moved between the last two frames of the way back (-1: not measured).</summary>
        public float LastWeaponStep = -1;
        public float LastMotion;

        public bool Limp => Rig != null && !Returning;
    }

    /// <summary>A weapon a KO'd fighter holds: an actor bound to one of its elements, carried by the drawn hand.</summary>
    internal sealed class RagdollWeapon
    {
        public int Slot = -1, Bone = -1;
        public ushort ActorId;
        public string Model = "";
        // Direct while the body lies: the weapon's own parts keep the pose they had when it fell (the game's matrices for
        // them carry the holder's place); its root follows the hand. On the way back the game poses them again (the
        // body's place is shifted onto them) and the root moves from the hand onto the game's own placement.
        // KeepShown only for a weapon the game showed at the fall (Hold): a hidden one stays the game's to show.
        public readonly StateView3D.BodyOverride Over = new() { Direct = true, OwnsRoot = true };
        /// <summary>The weapon's root in the hand's frame (world units), and its turn against the hand's.</summary>
        public Vector3 GripAt;
        public Quaternion GripTurn = Quaternion.identity;
        /// <summary>The weapon's far end in the hand's frame at the fall: the check measures against it.</summary>
        public Vector3 Tip;
        /// <summary>How far the weapon's root was from the hand in the game's own pose, the frame before the fall.</summary>
        public float GameRootFromHand;
        /// <summary>For the checks, on the way back: the far end as drawn last frame (the hand-back's jump is judged against its motion).</summary>
        public Vector3 TipDrawn;
        public bool TipKnown;

        // ---- the switch to the game's pose of its parts, on the way back ----
        /// <summary>One of its parts (the first rigid one, or a skinned one's root bone): the switch is measured on it.</summary>
        public Transform? Reference;
        /// <summary>The reference part and the far end in the root's frame (world units) as it lay; kept when the way back starts.</summary>
        public Vector3 FallAt, FallTip;
        public Quaternion FallTurn = Quaternion.identity;
        /// <summary>The lying pose is known (<see cref="FallAt"/>); the checks measure the switch on the next drawing.</summary>
        public bool Laid, Switching;
    }
}
