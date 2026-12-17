#nullable enable
using System.Collections.Generic;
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
        /// <summary>Lane B345: game seconds of physics since it fell (the water's drift fades over it).</summary>
        public float Age;
        /// <summary>Lane B345: this body's own number among those lying (its hover height and drift; distinct for bodies down together).</summary>
        public int Seed;
        /// <summary>Lane B345: under water, settled at its height (nothing added, so it can sleep). Lane B462: never while the water has a current.</summary>
        public bool Settled;
        /// <summary>Lane B462: where it floats (level), which the current sways it about; follows it slowly (a push moves it for good).</summary>
        public Vector3 Anchor;
        public bool Anchored;
        /// <summary>Lane B425: how often it was woken asleep off the floor since its fall (<see cref="RagdollDirector.Wake"/>).</summary>
        public int Wakes;
        /// <summary>
        /// Lane B519: this body's own hold (<see cref="KoBodyDraw.Hold"/>): kept in view and opaque whatever the game does
        /// with the fighter's drawing while its member is on the field, and through an aeon it lay on the field for until
        /// its member is back. A member the game takes off the field with no aeon (Change, Escape) is the game's.
        /// </summary>
        public KoBodyHold InView = new KoBodyHold { Held = true };
        /// <summary>Lane B519: whether it was held in view at its last update (<see cref="InView"/>).</summary>
        public bool Held => InView.Held;
        /// <summary>Lane B519: the game time (s) a runner last kicked it (<see cref="KoBodyDraw.Kick"/>); none yet: -infinity.</summary>
        public double KickedAt = double.NegativeInfinity;
        /// <summary>Lane B519: how often runners kicked it since its fall.</summary>
        public int Kicks;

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
        /// <summary>On the way back, kept as it lay (the game hides it): how far its far end, as drawn, is from where the hand holds it.</summary>
        public float FromHand = -1;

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
        /// <summary>
        /// On the way back: held in the lying pose (Direct, kept drawn) until the game first shows it after the rise (the
        /// game hid it with its fighter): then the game poses it, and its hiding shows. No blink at the rise.
        /// </summary>
        public bool HoldUntilShown;
        /// <summary>Taken up on the way back (hidden until then): the game poses its parts; it never lay in the hand.</summary>
        public bool Following;

        /// <summary>What to do with a weapon bound to a KO'd fighter (<see cref="Decide"/>).</summary>
        public enum Hold
        {
            /// <summary>Hold it later, once the game shows it (hidden: its drawn place is stale; the game does not place it).</summary>
            Wait,
            /// <summary>Hold it now by its grip as drawn (the game showed it at the fall: its drawn place is the game's).</summary>
            Drawn,
            /// <summary>Hold it now in the lying hand by the grip from the game's own matrices (hidden until now, shown this frame).</summary>
            GameGrip,
            /// <summary>
            /// Shown first on the way back: follow the drawn body by the grip from the game's own matrices, its parts the
            /// game's, onto the game's placement moved by Δ by the body's weight, as every held weapon on the way back.
            /// </summary>
            Follow,
        }

        /// <summary>
        /// A weapon at the fall (<paramref name="pending"/> false) or one waiting since (true), shown by the game now or
        /// not, its fighter lying or on the way back: what is done with it. A hidden weapon's drawn place is never used,
        /// and a weapon is never left at the game's standing fighter while the body is drawn elsewhere.
        /// </summary>
        public static Hold Decide(bool pending, bool shown, bool returning)
        {
            if (!shown) return Hold.Wait;
            if (!pending) return Hold.Drawn;
            return returning ? Hold.Follow : Hold.GameGrip;
        }

        /// <summary>Whether the hand-back hands it over and judges it: every weapon held (not one still waiting to be shown).</summary>
        public bool HandedBack => Slot >= 0 && !Pending;

        /// <summary>Back to unused (a new fall fills it).</summary>
        public void Clear()
        {
            Slot = Bone = Element = Parent = -1; ActorId = 0; Model = "";
            Pending = Laid = Switching = TipKnown = GameGripKnown = HoldUntilShown = Following = false;
            TipPart = Reference = null; TipFromGame = SwitchMove = FromHand = -1;
        }
    }

    /// <summary>
    /// Where a held weapon is drawn on the way back (lane R5): between the hand (by its grip) and the game's own placement
    /// of it, moved as the body is moved off the game's place (Δ), by the body's weight. Pure: the director and the tests
    /// use it.
    /// </summary>
    internal static class RagdollPlacement
    {
        /// <summary>Δ: what takes the game's root of the fighter to where its body is drawn.</summary>
        public static (Vector3 At, Quaternion Turn) Delta(Vector3 bodyAt, Quaternion bodyTurn, Vector3 gameAt, Quaternion gameTurn)
        {
            var turn = bodyTurn * Quaternion.Inverse(gameTurn);
            return (bodyAt - turn * gameAt, turn);
        }

        /// <summary>
        /// The weapon's root: the game's placement of it moved by Δ, mixed towards the hand by the body's weight (1: in the
        /// hand; 0: exactly the game's placement moved by Δ).
        /// </summary>
        public static (Vector3 At, Quaternion Turn) Weapon((Vector3 At, Quaternion Turn) delta, Vector3 gameAt, Quaternion gameTurn,
            Vector3 handAt, Quaternion handTurn, float weight)
        {
            var target = delta.At + delta.Turn * gameAt;
            var targetTurn = delta.Turn * gameTurn;
            return (Vector3.Lerp(target, handAt, weight), Quaternion.Slerp(targetTurn, handTurn, weight));
        }

        /// <summary>
        /// The weight a held weapon is placed by on the way back: the body's; but one kept as it lay (the game still hides
        /// it: its placement is stale) stays in the hand (1) to the end, whatever the body's weight.
        /// </summary>
        public static float WeaponWeight(bool keptAsItLay, float bodyWeight) => keptAsItLay ? 1 : bodyWeight;
    }

    /// <summary>
    /// The hand-back's verdict on the weapons (lane R5): each held weapon on its own, by its far end's jump and its
    /// distance from the game's placement the frame before. A weapon without a figure (-1: not measured) fails it, by
    /// name. Pure: the self-check and the tests use it.
    /// </summary>
    internal static class WeaponVerdict
    {
        public const float JumpLimit = 1.5f, FromGameLimit = 1f, SwitchLimit = .5f, DriftLimit = 3f, GripLimit = .5f, HandLimit = .5f;

        /// <summary>
        /// While the body lies: each weapon (name, its far end's drift in the hand, its grip against the game's, waiting):
        /// one waiting (hidden at the fall) is the game's and passes; a held one without a figure (below 0) fails by name.
        /// </summary>
        public static bool Lying(IReadOnlyList<(string Name, float Drift, float Grip, bool Waiting)> figures, System.Text.StringBuilder failing)
        {
            bool pass = true;
            foreach (var (name, drift, grip, waiting) in figures)
            {
                if (waiting) continue;
                string? why = drift < 0 || grip < 0 ? "not measured" : drift >= DriftLimit || grip >= GripLimit ? "over its limit" : null;
                if (why == null) continue;
                pass = false;
                failing.Append(failing.Length == 0 ? "" : ", ").Append(name).Append(' ').Append(why);
            }
            return pass;
        }

        /// <summary>
        /// Whether every weapon passes: <paramref name="figures"/> one (name, jump, from the game's placement) per held
        /// weapon. False with the failing ones' names in <paramref name="failing"/> (a figure below 0 was not measured).
        /// No weapon: passes.
        /// </summary>
        public static bool HandBack(IReadOnlyList<(string Name, float Jump, float FromGame)> figures, System.Text.StringBuilder failing)
        {
            bool pass = true;
            foreach (var (name, jump, fromGame) in figures)
            {
                string? why = jump < 0 || fromGame < 0 ? "not measured" : jump >= JumpLimit || fromGame >= FromGameLimit ? "over its limit" : null;
                if (why == null) continue;
                pass = false;
                failing.Append(failing.Length == 0 ? "" : ", ").Append(name).Append(' ').Append(why);
            }
            return pass;
        }

        /// <summary>The switch to the game's pose of the parts: one figure per weapon that lay in the hand; -1 fails by name.</summary>
        public static bool Switch(IReadOnlyList<(string Name, float Move)> figures, System.Text.StringBuilder failing)
        {
            bool pass = true;
            foreach (var (name, move) in figures)
            {
                string? why = move < 0 ? "not measured" : move >= SwitchLimit ? "over its limit" : null;
                if (why == null) continue;
                pass = false;
                failing.Append(failing.Length == 0 ? "" : ", ").Append(name).Append(' ').Append(why);
            }
            return pass;
        }

        /// <summary>
        /// A weapon kept as it lay to the end (the game hid it all the way back; its hiding takes over at the hand-back):
        /// one figure per weapon, its far end's distance from where the hand holds it on the last frame of the way back.
        /// It must have stayed in the hand; -1 (not measured) fails by name.
        /// </summary>
        public static bool Kept(IReadOnlyList<(string Name, float FromHand)> figures, System.Text.StringBuilder failing)
        {
            bool pass = true;
            foreach (var (name, fromHand) in figures)
            {
                string? why = fromHand < 0 ? "not measured" : fromHand >= HandLimit ? "left the hand" : null;
                if (why == null) continue;
                pass = false;
                failing.Append(failing.Length == 0 ? "" : ", ").Append(name).Append(' ').Append(why);
            }
            return pass;
        }
    }
}
