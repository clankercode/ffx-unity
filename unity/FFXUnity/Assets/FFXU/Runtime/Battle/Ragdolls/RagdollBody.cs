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
        /// <summary>One of its weapons was hidden by the game at the fall and is not held yet.</summary>
        public bool PendingWeapons
        {
            get { for (int i = 0; i < WeaponCount; i++) if (Weapons[i].Slot >= 0 && Weapons[i].Pending) return true; return false; }
        }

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
        public ushort ActorId;
        public string Model = "";
        /// <summary>
        /// Hidden by the game at the fall: not held yet (its drawn place is stale: the game does not place a hidden actor).
        /// Taken up the first frame the game shows it, with the grip from the game's own hand-to-weapon relation.
        /// </summary>
        public bool Pending;
        /// <summary>The element of the fighter (or the weapon carrying it) the game binds it to; the carrier's slot.</summary>
        public int Element = -1, Parent = -1;
        // Direct while the body lies: the weapon's own parts keep the pose they had when it fell (the game's matrices for
        // them carry the holder's place); its root follows the hand. On the way back the game poses them again (the
        // body's place is shifted onto them) and the root moves from the hand onto the game's own placement. KeepShown
        // while the body lies (the game hides a KO'd fighter's weapon with it); not on the way back, as for the body.
        public readonly StateView3D.BodyOverride Over = new() { Direct = true, OwnsRoot = true };
        /// <summary>The weapon's root in the hand's frame (world units), and its turn against the hand's.</summary>
        public Vector3 GripAt;
        public Quaternion GripTurn = Quaternion.identity;
        /// <summary>The same grip from the game's own matrices (its weapon's root against its hand): the checks compare them.</summary>
        public Vector3 GameGripAt;
        public Quaternion GameGripTurn = Quaternion.identity;
        public bool GameGripKnown;
        /// <summary>The weapon's far end in the hand's frame at the fall: the check measures against it.</summary>
        public Vector3 Tip;
        /// <summary>How far the weapon's root was from the hand in the game's own pose, the frame before the fall.</summary>
        public float GameRootFromHand;

        // ---- its far end, for the checks: one part (a rigid one's mesh corner, or a skinned one's bone), kept at Hold ----
        public Transform? TipPart;
        public Vector3 TipLocal;
        public bool TipKnown;
        /// <summary>On the way back, as drawn: how far the far end is from where the game's placement moved by Δ puts it.</summary>
        public float TipFromGame = -1;

        // ---- the switch to the game's pose of its parts, on the way back ----
        /// <summary>One of its parts the game poses (a skinned one's bone, or a rigid part of a model without bones): the switch is measured on it.</summary>
        public Transform? Reference;
        /// <summary>The reference part and the far end in the root's frame (world units) as it lay; kept when the way back starts.</summary>
        public Vector3 FallAt, FallTip;
        public Quaternion FallTurn = Quaternion.identity;
        /// <summary>The lying pose is known (<see cref="FallAt"/>); the checks measure the switch on the next drawing.</summary>
        public bool Laid, Switching;
        /// <summary>For the checks: the far end's move at the switch, with the grip's correction (-1: not measured).</summary>
        public float SwitchMove = -1;

        /// <summary>What to do with a weapon bound to a KO'd fighter (<see cref="Decide"/>).</summary>
        public enum Hold
        {
            /// <summary>Leave it to the game (it is the game's now, or stays so).</summary>
            Game,
            /// <summary>Hold it now by its grip as drawn (the game showed it: its drawn place is the game's).</summary>
            Drawn,
            /// <summary>Hold it later, once the game shows it (hidden: its drawn place is stale; the game does not place it).</summary>
            Wait,
            /// <summary>Hold it now by the grip from the game's own matrices (hidden until now, shown this frame).</summary>
            GameGrip,
        }

        /// <summary>
        /// A weapon at the fall (<paramref name="pending"/> false) or one waiting since (true), shown by the game now or
        /// not, its fighter lying or on the way back: what is done with it. A hidden weapon's drawn place is never used.
        /// </summary>
        public static Hold Decide(bool pending, bool shown, bool returning)
        {
            if (!pending) return shown ? Hold.Drawn : Hold.Wait;
            // on the way back the game poses the fighter again: a weapon it shows is the game's
            if (returning) return Hold.Game;
            return shown ? Hold.GameGrip : Hold.Wait;
        }

        /// <summary>Back to unused (a new fall fills it).</summary>
        public void Clear()
        {
            Slot = Bone = Element = Parent = -1; ActorId = 0; Model = "";
            Pending = Laid = Switching = TipKnown = GameGripKnown = false;
            TipPart = Reference = null; TipFromGame = SwitchMove = -1;
        }
    }
}
