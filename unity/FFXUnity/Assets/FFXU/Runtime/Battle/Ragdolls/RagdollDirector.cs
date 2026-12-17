#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using UnityEngine;

namespace FFXU.Runtime.Battle.Ragdolls
{
    /// <summary>
    /// Lane R5: a KO'd party member in battle is drawn as a ragdoll. It falls from the pose it was drawn in, stays
    /// where physics leaves it (also when the game makes the character run off or hides it for an aeon), is pushed by
    /// the other characters' bodies, an aeon's arrival and big hits, and when revived gets up where it lies, runs to
    /// where the game has it and is handed back to the game's pose.
    /// <para>
    /// It only reads: the snapshots, FFXU's battle view and the drawn models. It never writes to the game, sends no
    /// input and never pauses, steps or speeds it (<c>RagdollTests</c> checks the compiled code for it). Physics runs on
    /// the game's clock: a fixed step for each 1/60 s of the snapshot's game time (none while paused, more at a
    /// higher speed), drawn between the last two updates as the characters are. Nothing runs while no one is KO'd.
    /// </para>
    /// </summary>
    internal sealed class RagdollDirector
    {
        internal static RagdollDirector? Instance { get; private set; }

        /// <summary>Game units per metre: a fighter is about 18 tall.</summary>
        public const float UnitsPerMetre = 10f;
        /// <summary>A little lighter than the real thing: bodies tumble a moment longer (the owner wants it funnier).</summary>
        public const float Gravity = 9.81f * UnitsPerMetre * .85f;
        private const float BodyMass = 70f;
        /// <summary>A party member the game moves this fast (units a second) is running: its pose is kept as its run cycle.</summary>
        public const float RunningSpeed = 35f;

        /// <summary>The self-check's drawing-only KOs (battler indices; the game's state is not touched): a bit per battler.</summary>
        internal static uint SimulatedKo;
        /// <summary>
        /// The self-check's drawing-only hidden weapon (its slot; -1 none): treated as hidden by the game at the fall and
        /// while the body lies, so it is taken up on the way back. Nothing of the game changes.
        /// </summary>
        internal static int SimulatedHiddenWeapon = -1;
        /// <summary>The self-check's switch over the setting (null: the setting).</summary>
        internal static bool? Forced;
        /// <summary>
        /// Lane B425: the self-check's sideways throw at a drawing-only KO (body sizes a second, along the camera's right;
        /// 0 none), so a body lands out of the battle camera's frame and the KO framing can be seen keeping it in view.
        /// </summary>
        internal static float SimulatedShove;

        private readonly bool? _argument;
        /// <summary>Lane B345: <c>--ragdoll-medium=air|water</c> (null: the battle's own underwater flag).</summary>
        private readonly string? _forcedMedium;
        private readonly List<RagdollBody> _bodies = new(4);
        private readonly Dictionary<ushort, Pusher> _pushers = new();
        /// <summary>
        /// Lane B278: actors (slot and id) whose rig PhysX could not take (a bad place, turn, size or speed): no ragdoll
        /// and no pusher for them until they are KO'd anew (a fighter) or the battle ends; the game's own pose plays.
        /// </summary>
        private readonly HashSet<uint> _refused = new();
        /// <summary>
        /// B278 review: actors whose pusher PhysX could not take: no pusher for them until the battle ends. Kept apart from
        /// <see cref="_refused"/>, which a standing fighter clears every update (its pusher was then made, refused and
        /// logged again each frame).
        /// </summary>
        private readonly HashSet<uint> _refusedPushers = new();
        /// <summary>For the checks: rigs refused or dropped because PhysX could not take them, and the last reason.</summary>
        public int Refusals;
        public string LastRefusal = "";
        private readonly List<ushort> _drop = new();
        private readonly RagdollClock _clock = new();
        private readonly List<Transform> _bones = new(160);
        private readonly List<int> _parents = new(160), _elements = new(160);
        private readonly List<Matrix4x4> _rests = new(160);
        private Vector3[] _position = new Vector3[160], _scale = new Vector3[160], _before = new Vector3[32];
        private Quaternion[] _rotation = new Quaternion[160], _beforeTurn = new Quaternion[32];
        private GameObject? _world;
        private BoxCollider? _floor;
        private MeshCollider? _terrainFloor;
        private Mesh? _terrainMesh;
        private PhysicsMaterial? _material;
        private bool _floorSet, _pushersAwake, _justFell;
        /// <summary>Lane B519: which human party members (battlers 0..7, one bit each) were on the field last update.</summary>
        private int _onFieldMask;
        /// <summary>Lane B519: the update a human party member last came onto the field (0 none yet).</summary>
        private uint _cameInUpdate;
        private float _baseFloorY;
        private string _floorLevel = "";
        private readonly List<Vector3> _partyFeet = new(8), _fighterPos = new(16), _floorVerts = new(512);
        private readonly List<int> _floorTris = new(512);
        /// <summary>For the checks: the time of the first two physics steps after the last fall, in ms.</summary>
        public readonly double[] FirstStepMs = new double[2];
        private Vector3 _arenaCentre;
        private float _arenaRadius;
        private long _decoded = -1;
        private struct Aeon { public int State, Seen, Still; public float Low, Highest; }
        private readonly Dictionary<ushort, Aeon> _aeons = new();
        /// <summary>Lane B462: the disturbances travelling through the water, and the game seconds of physics this battle (their clock).</summary>
        private readonly RagdollWaves _waves = new();
        private double _waveTime;
        /// <summary>
        /// Lane B462: the current's clock: the flora's (so the bodies sway with the plants around them) while it runs,
        /// else this battle's physics time scaled as the flora's would be.
        /// </summary>
        private double CurrentClock => Looks.Foliage.FoliageRuntime.CurrentClock(_waveTime);
        /// <summary>Lane B462: fronts travelling now (for the checks).</summary>
        internal int Waves => _waves.Count;
        private uint _numbersUpdate;
        /// <summary>A runner moving faster than this (game units a second) was put somewhere, not run there: no kick.</summary>
        internal const float WarpSpeed = 400f;
        /// <summary>Lane B519: <c>--ragdoll-aeon=before</c>, the bodies at a summon as before B519 (a dev switch, not a setting).</summary>
        internal static bool BeforeKoBodyStays;
        // a hand-back just made: the bones as drawn on the frame before, measured against the next frame
        private Transform[]? _handedBones;
        private Vector3[] _handedDrawn = Array.Empty<Vector3>();
        private float _handedStep;
        private readonly Transform?[] _handedWeaponPart = new Transform?[RagdollBody.MostWeapons];
        private readonly Vector3[] _handedWeaponLocal = new Vector3[RagdollBody.MostWeapons], _handedWeaponAt = new Vector3[RagdollBody.MostWeapons];
        private readonly string[] _handedWeaponModel = new string[RagdollBody.MostWeapons];
        private readonly float[] _handedWeaponFromGame = new float[RagdollBody.MostWeapons];
        private int _handedWeapons;
        // the checks' cost of a frame: the two hooks' own time and allocation (not the posing between them)
        private long _frameTicks, _frameBytes, _frameStepTicks, _frameFollowTicks, _frameDriftTicks;
        // lane B462: the floating bodies' current, tether and waves alone, a frame (ms), for its mean and p99
        private readonly double[] _driftMs = new double[4096], _driftSorted = new double[4096];
        private int _driftFrames;
        private bool _frameBytesUnknown;
        private int _frameSteps;
        private bool _frameWorked, _frameBuilt;
        // lane B488: of the floating bodies' steps in a measured frame, how many were asleep (nothing simulated for them)
        private int _frameAsleep, _frameLimp;
        private long _hookAsleep, _hookLimp;
        // ... and of the steps that were simulated, why each was (RagdollSway.HeldStill .. HeldPusher)
        private readonly int[] _frameHeld = new int[4];
        private readonly long[] _hookHeld = new long[4];
        /// <summary>Lane B488: the pushers in reach (awake), for what reaches a sleeping body. Refilled each update; no allocation once made.</summary>
        private readonly List<RagdollRig> _awake = new();
        /// <summary>Lane B488: whether the step being made has anything to simulate (a body awake, or on its way back).</summary>
        private bool _simulate;
        /// <summary>Lane B488: steps made with nothing to simulate since the last that stepped (the pushers are put where they moved to before the next).</summary>
        private int _skipped;
        /// <summary>
        /// Lane B488 dev switch (<c>--ragdoll-sway=sim</c>): a settled underwater body stays awake and simulated, as before
        /// B488, to set beside the sway it is drawn with.
        /// </summary>
        internal static bool SimulatedSway;

        // ---- for the checks ----
        public int Falls, Returns, Impulses, Rescues, Shoves, Stepped, Wakes, Kicks;
        public string LastImpulse = "";
        /// <summary>The hand-back's jump: the most any bone moved between the last frame of the way back and the first of the game's pose.</summary>
        public float LastHandBack = -1;
        /// <summary>The most any bone moved between the two frames before (the motion the jump compares with).</summary>
        public float LastHandBackMotion = -1;
        /// <summary>The most any held weapon's far end moved at the hand-back, each on its own (-1: no weapon held).</summary>
        public float LastHandBackWeapon = -1;
        /// <summary>
        /// The most any held weapon's far end was, on the last frame of the way back, from where the game's placement moved
        /// by Δ put it (-1: not measured). The hand-back hands it to the game's: about 0 when it lands where the game has it.
        /// </summary>
        public float LastHandBackWeaponFromGame = -1;
        /// <summary>Each held weapon's figures at the last hand-back, for the logs.</summary>
        public readonly System.Text.StringBuilder LastHandBackWeapons = new();
        /// <summary>
        /// The checks: each weapon handed back at the last hand-back, with its figures (-1: not measured), for <see
        /// cref="WeaponVerdict.HandBack"/>; and how many were handed back.
        /// </summary>
        public readonly List<(string Name, float Jump, float FromGame)> HandBackFigures = new();
        public int HandedWeaponCount;
        /// <summary>The checks: the weapons bound to the fighter at the last hand-back (held or waiting), and those still waiting (hidden all the way).</summary>
        public int HandBackWeaponCount;
        public readonly System.Text.StringBuilder PendingAtHandBack = new();
        /// <summary>The checks: each weapon that lay in the hand at the last revive, with its far end's move at the switch (-1: not measured).</summary>
        public readonly List<(string Name, float Move)> SwitchFigures = new();
        /// <summary>
        /// The checks: each weapon that lay in the hand that the game never showed on the way back (kept as it lay, no
        /// switch; hidden by the game at the hand-back), with its far end's distance from where the hand holds it on the
        /// last frame of the way back (-1: not measured), for <see cref="WeaponVerdict.Kept"/>.
        /// </summary>
        public readonly List<(string Name, float FromHand)> KeptFigures = new();

        /// <summary>
        /// For the checks, while the body lies: each weapon bound to it, with how far its far end, as drawn, has moved in
        /// the frame of the hand that holds it since it was taken, and its grip as drawn against the grip from the game's
        /// own matrices (its weapon's root against its hand) at the far end (the grip a weapon hidden at the fall is taken
        /// up by). -1: not measured. One waiting to be shown (hidden at the fall) is listed as such.
        /// </summary>
        internal static List<(string Name, float Drift, float Grip, bool Waiting)> LyingFigures(RagdollBody body)
        {
            var figures = new List<(string, float, float, bool)>();
            for (int i = 0; i < body.WeaponCount; i++)
            {
                var w = body.Weapons[i];
                if (w.Slot < 0) continue;
                if (w.Pending) { figures.Add((w.Model, -1, -1, true)); continue; }
                float drift = -1, grip = -1;
                if (Tip(w) is { } tip)
                {
                    var hand = body.Bones[w.Bone];
                    drift = (Quaternion.Inverse(hand.rotation) * (tip - hand.position) - w.Tip).magnitude;
                }
                if (w.GameGripKnown && w.TipKnown)
                {
                    // the far end's place in the hand's frame under each grip (the root's offset and its turn together)
                    var tipInWeapon = Quaternion.Inverse(w.GripTurn) * (w.Tip - w.GripAt);
                    grip = (w.GameGripAt + w.GameGripTurn * tipInWeapon - w.Tip).magnitude;
                }
                figures.Add((w.Model, drift, grip, false));
            }
            return figures;
        }

        /// <summary>The weapons a body holds, for the logs: each one's model and slot.</summary>
        internal static string WeaponNames(RagdollBody body)
        {
            if (body.WeaponCount == 0) return "none";
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < body.WeaponCount; i++) sb.Append(i == 0 ? "" : ", ").Append(body.Weapons[i].Model).Append('#').Append(body.Weapons[i].Slot);
            return sb.ToString();
        }

        /// <summary>
        /// The weapon's far end as drawn now: the skinned bone, or the corner of a rigid part's mesh, farthest from its
        /// root (a skinned mesh's renderer bounds do not follow its bones; the bones are what it is drawn with). Kept as a
        /// part and a point in that part's space, read every frame without allocating (<see cref="Tip"/>). False without
        /// any. Allocates (a skinned mesh's bone list): once per weapon held.
        /// </summary>
        private static bool FindTip(StateView3D world, ushort slot, out Transform? at, out Vector3 local)
        {
            at = null; local = default;
            if (world.ActorModel(slot) is not { } drawn || world.ActorRoot(slot) is not { } root) return false;
            float most = -1;
            foreach (var part in drawn.Parts)
            {
                if (!part.Renderer.enabled) continue;
                if (part.Renderer is SkinnedMeshRenderer skin)
                {
                    foreach (var bone in skin.bones)
                    {
                        if (bone == null) continue;
                        float d = (bone.position - root.position).sqrMagnitude;
                        if (d > most) { most = d; at = bone; local = Vector3.zero; }
                    }
                    continue;
                }
                // a rigid part: the far end of its mesh, through the transform it is drawn with
                var t = part.Renderer.transform;
                var b = part.Mesh.bounds;
                for (int c = 0; c < 8; c++)
                {
                    var corner = new Vector3((c & 1) == 0 ? b.min.x : b.max.x, (c & 2) == 0 ? b.min.y : b.max.y, (c & 4) == 0 ? b.min.z : b.max.z);
                    float d = (t.TransformPoint(corner) - root.position).sqrMagnitude;
                    if (d > most) { most = d; at = t; local = corner; }
                }
            }
            return at != null;
        }

        /// <summary>A held weapon's far end as drawn now (null: none kept).</summary>
        private static Vector3? Tip(RagdollWeapon held) => held.TipKnown && held.TipPart != null ? held.TipPart.TransformPoint(held.TipLocal) : null;
        public uint LastHandBackUpdate, LastReviveUpdate;
        public double HookMs, HookMsMost, HookStepMs, HookFollowMs, HookMostStepMs;
        public long HookFrames, HookBytes, HookBytesMost, HookSteps, HookMostFrame;
        public int HookMostSteps;
        public bool Measure = GameSettings.Flag("selftest-ragdolls");
        public IReadOnlyList<RagdollBody> Bodies => _bodies;
        public float FloorHeight => _floorSet ? _baseFloorY : float.NaN;
        internal float FloorAt(float x, float z, float referenceY)
        {
            if (!_floorSet) return float.NaN;
            if (_terrainFloor != null && _terrainFloor.enabled)
            {
                float top = Mathf.Max(referenceY + 2f, _baseFloorY + 1.5f);
                if (_terrainFloor.Raycast(new Ray(new Vector3(x, top, z), Vector3.down), out var hit, top - _baseFloorY + 4f))
                    return Mathf.Max(_baseFloorY, hit.point.y);
            }
            return _baseFloorY;
        }
        public (Vector3 Centre, float Radius) Arena => (_arenaCentre, _arenaRadius);
        public int PushersAwake { get { int n = 0; foreach (var p in _pushers.Values) if (p.Rig.Awake) n++; return n; } }
        public RagdollClock Clock => _clock;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (Instance != null || GameSettings.Flag("no-game")) return;
            Instance = new RagdollDirector();
            StateView3D.BeforeActors += Instance.MeasuredBefore;
            StateView3D.AfterActors += Instance.MeasuredAfter;
        }

        private RagdollDirector()
        {
            string? arg = GameSettings.Arg("ragdolls");
            _argument = arg is "on" or "On" or "true" ? true : arg is "off" or "Off" or "false" ? false : null;
            // lane B345 dev switches: the medium (air, water; else the battle's own flag) and the joints' rest (fall: before B345)
            _forcedMedium = GameSettings.Arg("ragdoll-medium") is "air" or "water" ? GameSettings.Arg("ragdoll-medium") : null;
            RagdollRig.LegacyFallRest = GameSettings.Arg("ragdoll-rest") == "fall";
            // lane B519 dev switch: the bodies at a summon as before B519 (faded with the party, no run kicks, no splash
            // from small hits on the aeon), for the before/after cost and the self-test's red run
            BeforeKoBodyStays = GameSettings.Arg("ragdoll-aeon") == "before";
            SimulatedSway = GameSettings.Arg("ragdoll-sway") == "sim";
            ConfigurePhysics();
        }

        /// <summary>Physics as the ragdolls need it: stepped only by them, in the game's units (a fighter about 18 tall).</summary>
        internal static void ConfigurePhysics()
        {
            // nothing else in FFXU uses physics: it steps only when this steps it
            Physics.simulationMode = SimulationMode.Script;
            Physics.gravity = new Vector3(0, -Gravity, 0);
            Physics.defaultContactOffset = .01f * UnitsPerMetre;
            Physics.bounceThreshold = 2f * UnitsPerMetre;
            Physics.sleepThreshold = .005f * UnitsPerMetre * UnitsPerMetre;
            Physics.defaultMaxDepenetrationVelocity = 3f * UnitsPerMetre;
            Physics.defaultSolverIterations = 10;
            Physics.defaultSolverVelocityIterations = 2;
        }

        /// <summary>Whether KO'd fighters fall as ragdolls now: the setting (or the command line), never under the Classic look.</summary>
        public bool On => !Looks.LiveLook.Classic && (Forced ?? _argument ?? UserSettings.Current.Ragdolls);

        private static bool IsKo(Battler b) => b.Dead || b.Index < 32 && (SimulatedKo & 1u << b.Index) != 0;

        // ------------------------------------------------------------------------------------------------------------

        private void MeasuredBefore(StateView3D world, GameStateView view)
        {
            if (!Measure) { Before(world, view); return; }
            long t = System.Diagnostics.Stopwatch.GetTimestamp(), b = AllocCounter.TotalBytes();
            _frameTicks = _frameBytes = _frameStepTicks = _frameFollowTicks = _frameDriftTicks = 0; _frameSteps = 0; _frameWorked = _frameBuilt = false;
            _frameAsleep = _frameLimp = 0;
            System.Array.Clear(_frameHeld, 0, 4);
            _frameBytesUnknown = false;
            Before(world, view);
            _frameTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t;
            long bd = AllocCounter.Since(b);
            if (bd >= 0) _frameBytes += bd; else _frameBytesUnknown = true;
        }

        private void MeasuredAfter(StateView3D world, GameStateView view)
        {
            if (!Measure) { After(world, view); return; }
            long t = System.Diagnostics.Stopwatch.GetTimestamp(), b = AllocCounter.TotalBytes();
            After(world, view);
            _frameTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t;
            long ad = AllocCounter.Since(b);
            if (ad >= 0) _frameBytes += ad; else _frameBytesUnknown = true;
            // a frame that made a rig (once per fall, a pusher once per character) is not the steady cost
            if (!_frameWorked || _frameBuilt) return;
            double ms = _frameTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            HookMs += ms;
            if (ms > HookMsMost)
            {
                // the slowest frame: which one it was, how many steps it ran and what Simulate took of it
                HookMsMost = ms; HookMostFrame = HookFrames; HookMostSteps = _frameSteps;
                HookMostStepMs = _frameStepTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            }
            HookStepMs += _frameStepTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            HookFollowMs += _frameFollowTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            HookSteps += _frameSteps;
            _hookAsleep += _frameAsleep; _hookLimp += _frameLimp;
            for (int i = 0; i < 4; i++) _hookHeld[i] += _frameHeld[i];
            if (_driftFrames < _driftMs.Length) _driftMs[_driftFrames++] = _frameDriftTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            // B133 review: a build that cannot count makes the phase's bytes -1 ("not measurable"), never a fake 0
            if (_frameBytesUnknown || HookBytes < 0) HookBytes = HookBytesMost = -1;
            else { HookBytes += _frameBytes; HookBytesMost = Math.Max(HookBytesMost, _frameBytes); }
            HookFrames++;
        }

        private void Before(StateView3D world, GameStateView view)
        {
            var s = view.Current;
            if (s == null) return;
            if (!s.World.Battle || !On)
            {
                if (_bodies.Count != 0 || _pushers.Count != 0 || _floorSet) Clear(world);
                return;
            }
            // the cheap test first: who is KO'd (no one, most of the time: nothing else runs)
            bool any = false;
            foreach (var b in s.Battlers) if (b.Index < BattlerInfo.FirstMonster && IsKo(b)) { any = true; break; }
            if (!any && _bodies.Count == 0) return;
            _frameWorked = true;
            float now = DrawnTime(s, view);
            foreach (var b in s.Battlers)
            {
                if (b.Index >= BattlerInfo.FirstMonster) continue;
                var body = Find(b.Index);
                bool ko = IsKo(b);
                // a fighter up again may fall as a ragdoll the next time (a refusal lasts one KO)
                if (!ko && _refused.Count != 0 && BattleHudView.ActorOf(s, b.Index) is { } up) _refused.Remove(Key(up.Slot, up.Id));
                if (ko && body == null)
                {
                    if (BattleHudView.ActorOf(s, b.Index) is { Kind: 0 } a && !world.IsSlotPetrified(a.Slot) && !world.StoneLook.WasPetrified(a.Slot) && Fall(world, view, s, a, b.Index)) _frameBuilt = true;
                }
                else if (ko && body is { Returning: true })
                {
                    // KO'd again on the way back: limp from where it is drawn. Its overrides stay on until the fall's own
                    // replace them (handing back in between would put the bones the game does not pose back to rest)
                    Release(world, body, keepOverrides: true);
                    if (BattleHudView.ActorOf(s, b.Index) is { Kind: 0 } a && !world.IsSlotPetrified(a.Slot) && !world.StoneLook.WasPetrified(a.Slot) && Fall(world, view, s, a, b.Index)) _frameBuilt = true;
                    // what the new fall did not take over goes back to the game (all of it, when there was no fall)
                    Unhold(world, body);
                }
                else if (!ko && body is { Returning: false })
                {
                    // revived: it gets up once the game shows the character again (not while it is off the field)
                    var a = FindActor(s, body.Slot, body.ActorId);
                    if (a == null) Release(world, body);
                    else if (GameStateView.Drawn(a)) Rise(world, view, s, a, body, now);
                }
            }
            for (int i = _bodies.Count - 1; i >= 0; i--)
            {
                var body = _bodies[i];
                if (world.OverrideOf(body.Slot) != body.Over || FindActor(s, body.Slot, body.ActorId) is not { } a) { Release(world, body); continue; }
                if (body.Returning) { Return(world, view, s, a, body, now); if (body.Returning) Unfreeze(s, body); }
            }
            HoldInView(s);
        }

        /// <summary>
        /// Lane B519: whether each lying body is kept in view and opaque this frame, each by its own hold
        /// (<see cref="KoBodyDraw.Hold"/>): while its member is on the field (the battler's own flag), and through an aeon
        /// that showed while it lay there (any aeon battler on the field, or an aeon's actor listed) until its member is
        /// back, however long that takes. The game hides the whole party for an aeon (its flags off, hidden 0x12, on some
        /// stages alpha to 0) and fades it back in after: a body lying on the field ignores both. A member the game takes
        /// off with no aeon (Change, Escape) follows the game's hiding; its weapons follow the body.
        /// </summary>
        private void HoldInView(Snapshot s)
        {
            if (BeforeKoBodyStays) return;
            bool aeonNow = false;
            int onFieldMask = 0;
            foreach (var b in s.Battlers)
            {
                if (b.Index >= UI.Battle.AeonPreviewPane.FirstAeon && b.Index < BattlerInfo.FirstMonster && b.Exists) aeonNow = true;
                if (b.Index < UI.Battle.AeonPreviewPane.FirstAeon && b.Exists) onFieldMask |= 1 << b.Index;
            }
            if (!aeonNow) foreach (var a in s.Actors) if (a.Kind == 3) { aeonNow = true; break; }
            // a human member came onto the field (a Change brings one on for the member going off, on the same update
            // or a few before it)
            if ((onFieldMask & ~_onFieldMask) != 0) _cameInUpdate = s.Update;
            _onFieldMask = onFieldMask;
            bool cameIn = _cameInUpdate != 0 && s.Update - _cameInUpdate <= KoBodyDraw.ChangeSlack;
            foreach (var body in _bodies)
            {
                if (body.Returning) continue;
                bool onField = false;
                foreach (var b in s.Battlers) if (b.Index == body.Battler) { onField = b.Exists; break; }
                bool was = body.InView.Held;
                bool held = KoBodyDraw.Hold(onField, aeonNow, cameIn, ref body.InView);
                if (held != was)
                    Debug.Log($"ffx ragdolls: {body.Model.Name}#{body.Slot} (battler {body.Battler}) {(held ? "kept in view again" : "left to the game's hiding")} "
                        + $"at update {s.Update} (on the field {onField}, aeon out {aeonNow}, kept for an aeon {body.InView.Kept}, changed out {body.InView.Replaced}, off the field {body.InView.Off} update(s))");
                body.Over.KeepShown = held;
                body.Over.HoldOpaque = held;
                for (int i = 0; i < body.WeaponCount; i++)
                {
                    var w = body.Weapons[i];
                    if (w.Slot < 0 || w.Pending || w.Following) continue;
                    w.Over.KeepShown = held;
                    w.Over.HoldOpaque = held;
                }
            }
        }

        private void After(StateView3D world, GameStateView view)
        {
            if (_handedBones != null) MeasureHandBack(world);
            if (_bodies.Count == 0)
            {
                // no one lies: the pushers sleep (the next fall wakes them where their bones are, not swept from here)
                if (_pushersAwake) { foreach (var pusher in _pushers.Values) pusher.Rig.Reach(false); _pushersAwake = false; }
                return;
            }
            _pushersAwake = true;
            var s = view.Current!;
            _frameWorked = true;
            bool fresh = view.Decoded != _decoded;
            _decoded = view.Decoded;
            int steps = fresh ? _clock.Advance(s.GameTime) : 0;
            // the first steps after a fall: PhysX meets the new bodies' contacts then (a dear step), so that frame takes
            // at most two; the rest of the game time owed is made up over the next updates (physics stays on game time)
            bool first = _justFell && steps > 0;
            if (first)
            {
                _justFell = false;
                if (steps > 2) { _clock.PutOff(steps - 2); steps = 2; }
            }
            bool built = false;
            if (fresh)
            {
                built = Pushers(world, s, view);
                Forces(world, view, s);
                RunKicks(view, s);
                WatchRuns(world, view, s);
            }
            // the steps for the game time this update carried; the pushers move from where they were to the game's pose over them
            // lane B488: a body asleep and swaying starts the update from where it was drawn at the end of the one before
            if (steps > 0) foreach (var body in _bodies) body.Rig?.Begin();
            for (int k = 1; k <= steps; k++)
            {
                long t0 = Measure ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                foreach (var pusher in _pushers.Values) if (pusher.Rig.Awake) pusher.Rig.Follow(k == 1, (float)k / steps);
                // lane B345: each limp body's time since its fall, and its joints' limits easing from the fall pose's
                foreach (var body in _bodies)
                    if (body.Rig is { } limp && !body.Returning && limp.Broken == null) { body.Age += RagdollClock.Step; limp.Ease(RagdollClock.Step); }
                _waveTime += RagdollClock.Step;
                _simulate = false;
                Bounds();
                // lane B488: every body asleep and swaying: nothing to step (a body wakes before anything reaches it)
                if (!_simulate) { _skipped++; continue; }
                if (_skipped > 0)
                {
                    // ... and the pushers followed their bones meanwhile: they are put where they were moved to, not swept there
                    foreach (var pusher in _pushers.Values) pusher.Rig.Snap();
                    _skipped = 0;
                }
                if (RagdollGuard.Verify) VerifyStep(s.Update, k);
                long t1 = Measure ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                Physics.Simulate(RagdollClock.Step);
                // what the step left must be fit for the next (lane B278): a rig that is not is dropped before it
                foreach (var body in _bodies) SteppedBody(body);
                if (Measure)
                {
                    long t2 = System.Diagnostics.Stopwatch.GetTimestamp(); _frameFollowTicks += t1 - t0; _frameStepTicks += t2 - t1; _frameSteps++;
                    if (first) FirstStepMs[k - 1] = (t2 - t1) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                }
                Stepped++;
            }
            if (first && Measure)
                Debug.Log($"ffx ragdolls: the first steps after the fall: {FirstStepMs[0]:F3} ms{(steps > 1 ? $" and {FirstStepMs[1]:F3} ms" : "")} "
                    + $"({_bodies.Count} body(ies), {PushersAwake} pusher(s) awake)");
            if (steps > 0) DropBroken(world);
            if (steps > 0) foreach (var body in _bodies) body.Rig?.Stepped();
            else if (fresh) foreach (var body in _bodies) body.Rig?.Held();
            float alpha = view.Cut ? 1 : view.Alpha;
            foreach (var body in _bodies)
            {
                // the character's node was given to another actor between the hooks: nothing of it is this body's now
                if (world.OverrideOf(body.Slot) != body.Over) continue;
                if (body.Rig is { } rig && !body.Returning)
                {
                    rig.Write(alpha);
                    var hips = rig.Hips(alpha);
                    if (_terrainFloor != null && _terrainFloor.enabled) body.Floor = FloorAt(hips.x, hips.z, hips.y);
                    body.Over.RootPosition = new Vector3(hips.x, body.Floor, hips.z);
                    body.Over.Anchor = body.Over.RootPosition;
                    if (steps > 0) { body.LastMotion = rig.Fastest(); body.MostSpeed = Mathf.Max(body.MostSpeed, body.LastMotion); }
                    Shoves += rig.Shoves; rig.Shoves = 0;
                }
                if (body.Returning)
                {
                    Ground(world, body);
                    // the bones as drawn: the hand-back's jump is measured against the last of these
                    float step = 0;
                    for (int i = 0; i < body.Bones.Length; i++)
                    {
                        var p = body.Bones[i].position;
                        step = Mathf.Max(step, (p - body.Drawn[i]).magnitude);
                        body.Drawn[i] = p;
                    }
                    body.LastStep = step;
                }
            }
            // a weapon the game hid at the fall and shows now: posed by the game this frame, taken into the lying hand
            foreach (var body in _bodies) if (body.PendingWeapons) TakeUp(world, view, s, body);
            Weapons(world, view, s);
            _frameBuilt |= built;
        }

        /// <summary>
        /// Getting up: the blend from the lying pose to the game's would swing the body up about its hips, feet in the air.
        /// While it rises (and for a moment into the run) the drawn body is shifted so its lowest bone stays as high above
        /// the floor as it lay: it gets up from the ground. Nothing is left of the shift long before the hand-back.
        /// </summary>
        private static void Ground(StateView3D world, RagdollBody body)
        {
            float k = body.Progress < body.Way.Rise ? 1 : 1 - RagdollReturn.Smooth((body.Progress - body.Way.Rise) / .25f);
            if (k <= 0 || world.ActorRoot(body.Slot) is not { } root) return;
            float lowest = float.MaxValue;
            foreach (var bone in body.Bones) lowest = Mathf.Min(lowest, bone.position.y);
            float shift = (body.Floor + body.LieLowest - lowest) * k;
            if (Mathf.Abs(shift) > 1e-4f) root.position += new Vector3(0, shift, 0);
        }

        /// <summary>The checks' per-frame cost since the last call (a fall's rig is made once and left out), then counted afresh.</summary>
        public (double Ms, double Most, long Frames, long Bytes, long BytesMost) TakeCost() => TakeCost(out _);

        /// <summary>
        /// Lane B462: the drift's own time a measured frame (the floating bodies' current, tether and waves, part of the
        /// hooks' time) since the last call: mean and p99 in ms, over how many frames. No allocation.
        /// </summary>
        public (double Mean, double P99, int Frames) TakeDrift()
        {
            int n = _driftFrames;
            _driftFrames = 0;
            if (n == 0) return (0, 0, 0);
            double sum = 0;
            for (int i = 0; i < n; i++) sum += _driftMs[i];
            System.Array.Copy(_driftMs, _driftSorted, n);
            System.Array.Sort(_driftSorted, 0, n);
            return (sum / n, _driftSorted[System.Math.Min(n - 1, (int)System.Math.Ceiling(.99 * n) - 1)], n);
        }

        /// <summary>
        /// As <see cref="TakeCost()"/>, with where the time went: <c>Simulate</c>'s own time, the pushers' following and
        /// the bounds, all in ms a frame, and the physics steps taken (one per 1/60 s of game time).
        /// </summary>
        public (double Ms, double Most, long Frames, long Bytes, long BytesMost) TakeCost(out (double StepMs, double FollowMs, long Steps) split) =>
            TakeCost(out split, out _);

        /// <summary>As above, with the slowest frame: its number since the last call, its physics steps and Simulate's time in it.</summary>
        public (double Ms, double Most, long Frames, long Bytes, long BytesMost) TakeCost(out (double StepMs, double FollowMs, long Steps) split,
            out (long Frame, int Steps, double StepMs) slowest)
        {
            double frames = Math.Max(1, HookFrames);
            split = (HookStepMs / frames, HookFollowMs / frames, HookSteps);
            slowest = (HookMostFrame, HookMostSteps, HookMostStepMs);
            var r = (HookFrames == 0 ? 0 : HookMs / HookFrames, HookMsMost, HookFrames, HookBytes, HookBytesMost);
            HookMs = HookMsMost = HookStepMs = HookFollowMs = HookMostStepMs = 0;
            HookFrames = HookBytes = HookBytesMost = HookSteps = HookMostFrame = 0; HookMostSteps = 0;
            return r;
        }

        /// <summary>
        /// Lane B488, for the checks: since the last call, of the steps the floating bodies were given, how many found each
        /// asleep and swaying, how many there were, and of the rest why each was simulated (still settling, its joints'
        /// limits easing, a wave coming, a pusher's capsules in reach); then counted afresh. No allocation.
        /// </summary>
        public (long Asleep, long Steps, long Still, long Easing, long Wave, long Pusher) TakeAsleep()
        {
            var r = (_hookAsleep, _hookLimp, _hookHeld[0], _hookHeld[1], _hookHeld[2], _hookHeld[3]);
            _hookAsleep = _hookLimp = 0;
            System.Array.Clear(_hookHeld, 0, 4);
            return r;
        }

        /// <summary>The game time of the moment drawn this frame, in seconds (one update behind the newest).</summary>
        private static float DrawnTime(Snapshot s, GameStateView view) =>
            view.Previous is { } prev && !view.Cut ? (float)(prev.GameTime + (s.GameTime - prev.GameTime) * view.Alpha) : (float)s.GameTime;

        /// <summary>
        /// The game seconds between the last two snapshots: what a move between them took (an update carries one tick
        /// or several; 1/30 s when the clock stood still, a pause, so a speed is never infinite).
        /// </summary>
        private static float UpdateSeconds(Snapshot s, Snapshot prev) => Mathf.Max(1f / 30, (float)(s.GameTime - prev.GameTime));

        private static uint Key(ushort slot, ushort id) => (uint)slot << 16 | id;

        /// <summary>A rig PhysX can't take: no ragdoll (or pusher) for this actor until it is KO'd anew; logged once.</summary>
        private void Refuse(ushort slot, ushort id, string model, string why, bool pusher = false)
        {
            if (!(pusher ? _refusedPushers : _refused).Add(Key(slot, id))) return;
            Refusals++;
            LastRefusal = $"{model}#{slot}: {why}";
            Debug.LogWarning($"ffx ragdolls: {model}#{slot} left to the game's own pose: PhysX can't take its rig ({why})");
        }

        private RagdollBody? Find(int battler)
        {
            foreach (var b in _bodies) if (b.Battler == battler) return b;
            return null;
        }

        private static Actor? FindActor(Snapshot s, ushort slot, ushort id)
        {
            foreach (var a in s.Actors) if (a.Slot == slot && a.Id == id) return a;
            return null;
        }

        // ---- falling ------------------------------------------------------------------------------------------------

        private bool Fall(StateView3D world, GameStateView view, Snapshot s, Actor a, int battler)
        {
            if (_refused.Contains(Key(a.Slot, a.Id))) return false;
            var model = RagdollModels.Of(world, a.Slot, a.Model, _bones, _parents, _elements, _rests);
            if (model?.Plan is not { } plan || world.ActorRoot(a.Slot) is not { } root) return false;
            // a fighter that is not drawn (off the field for an aeon) has no pose to fall from: it falls once shown
            if (!root.gameObject.activeInHierarchy) return false;
            if (_bodies.Count == 0) { _clock.Reset(); _clock.Advance(s.GameTime); }
            EnsureWorld(world, s, a);
            var body = new RagdollBody
            {
                Slot = a.Slot, ActorId = a.Id, Battler = battler, Model = model, KoUpdate = s.Update,
                Bones = _bones.ToArray(), Parents = _parents.ToArray(), Elements = _elements.ToArray(),
                Floor = FloorAt(root.position.x, root.position.z, root.position.y),
            };
            int n = body.Bones.Length;
            body.LiePosition = new Vector3[n]; body.LieRotation = new Quaternion[n]; body.LieScale = new Vector3[n];
            body.Drawn = new Vector3[n];
            body.Over.Position = new Vector3[n]; body.Over.Rotation = new Quaternion[n]; body.Over.Scale = new Vector3[n];
            body.Over.Direct = true; body.Over.Weight = 1;
            body.KoTurn = root.rotation;
            if (!RagdollModel.PartyForwardKnown && Facing(s, a, root) is { } forward)
            {
                RagdollModel.PartyForward = forward; RagdollModel.PartyForwardKnown = true;
                Debug.Log($"ffx ragdolls: the party's models face {forward:F2} in their root's space");
            }
            // lane B278: the fighter's own pusher (kinematic capsules on the same bones) leaves the physics scene before
            // the limp rig is made where it is: the two never share a step or a broad phase. Pushers() brings it back
            // once the fighter stands again.
            if (_pushers.TryGetValue(a.Slot, out var own)) own.Rig.Park();
            // lane B345: the joints about the model's rest pose (its bones' local rest, read with the skeleton): a fighter
            // that falls curled (a low-HP kneel, a hit) unfolds instead of lying curled for good
            var rig = new RagdollRig(plan, body.Bones, _world!.transform, false, BodyMass, _material, _rests);
            if (rig.Broken != null) { Refuse(a.Slot, a.Id, a.Model, rig.Broken); rig.Destroy(); return false; }
            body.Rig = rig;
            // lane B345: what it falls through, from the battle's own underwater flag (one rule for every battle)
            rig.SetMedium(RagdollMedium.For(BattleData.Shared.View.Water, _forcedMedium));
            body.Age = 0; body.Settled = false; body.Wakes = 0; body.Anchored = false;
            body.Seed = FreeSeed(_bodies);
            // what the body was doing (the game's own motion of its root), and a stagger away from the attacker (or fiends)
            var velocity = Vector3.zero;
            if (view.Previous is { } prev && FindActor(prev, a.Slot, a.Id) is { } before && view.Interpolates(before, a))
                velocity = (GameStateView.FieldPoint(a.Position) - GameStateView.FieldPoint(before.Position)) / UpdateSeconds(s, prev);
            var away = AwayFromAttackerOrFiends(s, a, battler);
            if (away.sqrMagnitude > 1e-6f) velocity += away * (.8f * rig.Size) + Vector3.up * (.35f * rig.Size);
            if (SimulatedShove != 0 && (SimulatedKo & 1u << battler) != 0 && StateView3D.ClassicCamera is { } shotCamera)
            {
                var right = shotCamera.transform.right; right.y = 0;
                if (right.sqrMagnitude > 1e-6f) velocity += right.normalized * (SimulatedShove * rig.Size) + Vector3.up * (.5f * rig.Size);
            }
            if (_before.Length < plan.Bodies.Length) { _before = new Vector3[plan.Bodies.Length]; _beforeTurn = new Quaternion[plan.Bodies.Length]; }
            rig.Sample(_before, _beforeTurn);
            // the velocity as a place a moment before (the pose's own turning is not known: none is given)
            const float moment = 1f / 30;
            for (int i = 0; i < plan.Bodies.Length; i++) _before[i] -= velocity * moment;
            rig.Pose(_before, _beforeTurn, moment, 3f * rig.Size);
            if (rig.Broken != null) { Refuse(a.Slot, a.Id, a.Model, rig.Broken); rig.Destroy(); return false; }
            Physics.SyncTransforms();
            body.Over.RootPosition = new Vector3(root.position.x, body.Floor, root.position.z);
            body.Over.RootRotation = body.KoTurn;
            body.Over.Anchor = body.Over.RootPosition;
            if (!world.SetOverride(a.Slot, body.Over)) { rig.Destroy(); return false; }
            Hold(view, s, a, body, world);
            _bodies.Add(body);
            // lane B488: a body asleep and swaying near where this one fell (its capsules within reach of its) is woken where it
            // is drawn, before it can land on it
            float falling = Reach * rig.Size;
            foreach (var other in _bodies)
                if (!other.Returning && other.Rig is { Asleep: true } sleeper && rig.Gap(sleeper, falling) < falling) sleeper.Rouse();
            _justFell = true;
            Falls++;
            Debug.Log($"ffx ragdolls: {a.Model}#{a.Slot} (battler {battler}) falls at update {s.Update}: {plan.Bodies.Length} bodies, size {rig.Size:F1}, "
                + $"floor {body.Floor:F2}, from {root.position:F1}{(body.WeaponCount > 0 ? $", holding {WeaponNames(body)}" : "")}; "
                + $"{(rig.FromRest ? "joints about the rest pose" : "joints about the fall pose")}{(rig.Easing ? $", limits eased from the fall's over {RagdollRig.EaseTime:F1} s" : "")}, "
                + $"through {rig.Medium}"
                + $"{((SimulatedKo & 1u << battler) != 0 ? " (a drawing-only KO of the self-check; the game's fighter is not KO'd)" : "")}");
            return true;
        }

        /// <summary>The horizontal way from the current attacker (when known and drawn) or the fiends' middle to the fighter.</summary>
        private static Vector3 AwayFromAttackerOrFiends(Snapshot s, Actor victim, int victimBattler)
        {
            int acting = BattleData.Shared.View.ActingActor;
            if (acting != BattleView.NoActor && acting != victimBattler && BattleHudView.ActorOf(s, acting) is { } attacker && GameStateView.Drawn(attacker))
            {
                var d = GameStateView.FieldPoint(victim.Position) - GameStateView.FieldPoint(attacker.Position); d.y = 0;
                if (d.sqrMagnitude > 1e-6f) return d.normalized;
            }
            return AwayFromFiends(s, victim);
        }

        /// <summary>The horizontal way from the fiends' middle to the fighter (zero without fiends).</summary>
        private static Vector3 AwayFromFiends(Snapshot s, Actor a)
        {
            Vector3 sum = Vector3.zero; int count = 0;
            foreach (var o in s.Actors) if (o.Kind == 1 && GameStateView.Drawn(o)) { sum += GameStateView.FieldPoint(o.Position); count++; }
            if (count == 0) return Vector3.zero;
            var d = GameStateView.FieldPoint(a.Position) - sum / count; d.y = 0;
            return d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.zero;
        }

        /// <summary>The model's forward in its root's space: a fighter at its spot faces the fiends (null without fiends).</summary>
        private static Vector3? Facing(Snapshot s, Actor a, Transform root)
        {
            var away = AwayFromFiends(s, a);
            if (away == Vector3.zero) return null;
            var local = root.InverseTransformDirection(-away); local.y = 0;
            return local.sqrMagnitude > 1e-6f ? local.normalized : null;
        }

        /// <summary>The physics world of a battle: the floor centered under the battle arena at the visible ground height.</summary>
        private void EnsureWorld(StateView3D world, Snapshot s, Actor fallen)
        {
            if (_world == null)
            {
                _world = new GameObject("R5 ragdolls");
                UnityEngine.Object.DontDestroyOnLoad(_world);
                _material = new PhysicsMaterial("R5 body") { dynamicFriction = .55f, staticFriction = .7f, bounciness = .15f,
                    frictionCombine = PhysicsMaterialCombine.Average, bounceCombine = PhysicsMaterialCombine.Maximum };
                var floor = new GameObject("R5 floor");
                floor.transform.SetParent(_world.transform, false);
                _floor = floor.AddComponent<BoxCollider>();
                _floor.size = new Vector3(RagdollFloor.MinFloorSpan, RagdollFloor.FloorThickness, RagdollFloor.MinFloorSpan);
                _floor.center = new Vector3(0, -RagdollFloor.FloorThickness * .5f, 0);
                _floor.sharedMaterial = _material;
                var terrain = new GameObject("R5 terrain");
                terrain.transform.SetParent(_world.transform, false);
                _terrainFloor = terrain.AddComponent<MeshCollider>();
                _terrainFloor.sharedMaterial = _material;
                _terrainFloor.enabled = false;
            }
            string level = world.MapLevel;
            var fallenPos = GameStateView.FieldPoint(fallen.Position);
            // lane B278: a place PhysX can't take never moves the floor (the body itself is refused by its rig's checks)
            if (RagdollGuard.On && !RagdollGuard.Place(fallenPos) && _floorSet) return;
            if (_floorSet && _bodies.Count > 0 && _floorLevel == level)
            {
                // Keep existing floor while bodies lie, unless the newly falling fighter is outside the box or below it.
                var cur = _floor!.transform.position;
                float halfSpan = _floor.size.x * .4f;
                bool outside = Mathf.Abs(fallenPos.x - cur.x) > halfSpan || Mathf.Abs(fallenPos.z - cur.z) > halfSpan;
                bool below = fallenPos.y < _baseFloorY - .5f;
                if (!outside && !below) return;
                // lane B519 review (follow-up 2): only a fall below the floor inside the arena lowers the shared
                // floor; a faller outside the arena (no formation slot, at (0,0,0)) keeps its own FloorAt floor and
                // only recentres the box, so it cannot drag every lying body down with it
                if (below && ShouldLowerFloor(_arenaCentre, _arenaRadius, fallenPos, _baseFloorY))
                {
                    _baseFloorY = fallenPos.y;
                    LowerFloor(_bodies, _baseFloorY);
                }
                _floor.transform.position = new Vector3(outside ? fallenPos.x : cur.x, _baseFloorY, outside ? fallenPos.z : cur.z);
                Physics.SyncTransforms();
                return;
            }
            long buildStart = System.Diagnostics.Stopwatch.GetTimestamp();
            _floorSet = true;
            _floorLevel = level;
            _floor!.gameObject.SetActive(true);
            _partyFeet.Clear();
            _fighterPos.Clear();
            foreach (var a in s.Actors)
            {
                if (a.Kind > 1 || !GameStateView.Drawn(a) && a != fallen) continue;
                var p = GameStateView.FieldPoint(a.Position);
                if (a.Kind == 0) _partyFeet.Add(p);
                _fighterPos.Add(p);
            }
            var layout = RagdollFloor.ComputeArena(_partyFeet, _fighterPos, fallenPos);
            var sample = RagdollFloor.SampleVisibleFloor(world.MapParts, _partyFeet, layout.PartyCentre, layout.Radius, layout.PartyFloorY, _floorVerts, _floorTris);
            long sampledAt = System.Diagnostics.Stopwatch.GetTimestamp();
            _baseFloorY = sample.HasGround ? sample.PartyGroundY : layout.PartyFloorY;
            _arenaCentre = new Vector3(layout.Centre.x, _baseFloorY, layout.Centre.z);
            _arenaRadius = layout.Radius;
            var box = RagdollFloor.FloorBoxPose(_arenaCentre, _baseFloorY, _arenaRadius);
            if (RagdollGuard.On && (!RagdollGuard.Place(box.Position) || !RagdollGuard.Finite(box.Size)))
            {
                Debug.LogWarning($"ffx ragdolls: the floor box at {box.Position} size {box.Size} can't be given to PhysX: kept at the party's feet");
                box = RagdollFloor.FloorBoxPose(Vector3.zero, 0, RagdollFloor.MinFloorSpan * .25f);
                _baseFloorY = 0; _arenaCentre = Vector3.zero; _arenaRadius = RagdollFloor.MinFloorSpan * .25f;
            }
            _floor.transform.position = box.Position;
            _floor.size = box.Size;
            _floor.center = box.Center;
            if (sample.Uneven && _terrainFloor != null && (!RagdollGuard.On || RagdollGuard.FloorPoints(_floorVerts)))
            {
                // the collider lets go of the mesh before it is emptied and filled again (lane B278)
                _terrainFloor.enabled = false;
                _terrainFloor.sharedMesh = null;
                if (_terrainMesh == null) _terrainMesh = new Mesh { name = "R5 terrain floor" };
                else _terrainMesh.Clear();
                _terrainMesh.SetVertices(_floorVerts);
                _terrainMesh.SetTriangles(_floorTris, 0, true);
                _terrainFloor.sharedMesh = null;
                _terrainFloor.sharedMesh = _terrainMesh;
                _terrainFloor.enabled = true;
            }
            else if (_terrainFloor != null)
            {
                _terrainFloor.enabled = false;
                _terrainFloor.sharedMesh = null;
            }
            Physics.SyncTransforms();
            long builtAt = System.Diagnostics.Stopwatch.GetTimestamp();
            double buildMs = (builtAt - buildStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            double sampleMs = (sampledAt - buildStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            Debug.Log($"ffx ragdolls: floor at ({box.Position.x:F1}, {_baseFloorY:F2}, {box.Position.z:F1}) span {box.Size.x:F0}"
                + (sample.HasGround ? $" (visible ground {sample.PartyGroundY:F2}, party feet {layout.PartyFloorY:F2}"
                    + (sample.Uneven ? $", raised mesh {sample.TriangleCount} tris up to {sample.MaxGroundY:F2}" : "") + ")" : " (party feet)")
                + $", arena {_arenaCentre:F1} radius {_arenaRadius:F1}, built in {buildMs:F2} ms (the map's triangles read in {sampleMs:F2})");
        }

        // ---- the forces ---------------------------------------------------------------------------------------------

        /// <summary>Keeps the bodies in the arena and out of the sky; puts one that fell through the floor back on it.</summary>
        private void Bounds()
        {
            foreach (var body in _bodies)
            {
                if (body.Rig is not { } rig || rig.Broken != null) continue;
                // lane B488: on its way back it is stepped as it always was
                if (body.Returning) { _simulate = true; continue; }
                bool asleep = rig.Asleep;
                var hips = rig.HipsNow;
                var out_ = hips - _arenaCentre; out_.y = 0;
                float d = out_.magnitude;
                float floor = body.Floor;
                if (hips.y < floor - .25f * rig.Size)
                {
                    // On stepped/sloped arenas a body may slide off a raised step during a multi-step update before
                    // After() refreshes body.Floor: re-query lazily before rescuing so it is never teleported mid-air.
                    if (_terrainFloor != null && _terrainFloor.enabled)
                    {
                        body.Floor = floor = FloorAt(hips.x, hips.z, hips.y);
                        if (hips.y >= floor - .25f * rig.Size) { if (!asleep) _simulate = true; continue; }
                    }
                    // lane B488: one asleep and swaying goes back to being simulated, where it is drawn
                    if (asleep) { rig.Rouse(); asleep = false; hips = rig.Parts[0].Body.position; }
                    // never sunk through: lifted back clear of the floor, still
                    float lift = RagdollFloor.RescueLift(floor, hips.y, rig.Lowest(), rig.Size);
                    if (RagdollGuard.On && !(RagdollGuard.Finite(lift) && lift <= RagdollGuard.MostCoordinate)) { _simulate = true; continue; }
                    foreach (var part in rig.Parts) { part.Body.position += Vector3.up * lift; part.Body.linearVelocity = Vector3.zero; part.Body.angularVelocity = Vector3.zero; }
                    Rescues++;
                    _simulate = true;
                    continue;
                }
                var pull = Vector3.zero;
                if (d > _arenaRadius) pull += -out_ / d * ((d - _arenaRadius) * 40f);
                var medium = rig.Medium;
                if (!medium.Water && Wake(body, rig, floor, this)) Wakes++;
                if (hips.y > floor + medium.Ceiling * rig.Size) pull += Vector3.down * Gravity;
                bool awake = true;
                if (medium.Water)
                {
                    long tf = Measure ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                    // lane B488: asleep and swaying (no force, no step) or simulated, as the water and what reaches it decide
                    awake = Water(body, rig, medium, hips, floor, CurrentClock, _waves, _waveTime, _awake);
                    if (Measure)
                    {
                        _frameDriftTicks += System.Diagnostics.Stopwatch.GetTimestamp() - tf;
                        _frameLimp++;
                        if (!awake) _frameAsleep++;
                        else { int held = rig.Sway.Held; if ((uint)held < 4u) _frameHeld[held]++; }
                    }
                }
                // lane B488: a body awake is simulated; nothing is given to a sleeping body
                if (!awake) continue;
                _simulate = true;
                if (pull == Vector3.zero || RagdollGuard.On && !RagdollGuard.Speed(pull, RagdollGuard.MostSpeed)) continue;
                foreach (var part in rig.Parts)
                {
                    float outward = d > _arenaRadius ? Vector3.Dot(part.Body.linearVelocity, out_ / d) : 0;
                    part.Body.AddForce(pull - (outward > 0 ? out_ / d * (outward * 6f) : Vector3.zero), ForceMode.Acceleration);
                }
            }
        }

        /// <summary>Lane B425: a body asleep with its lowest point this far above the floor (body sizes) is not lying on it.</summary>
        internal const float TouchMargin = .03f;
        /// <summary>Lane B425: nor with any part's lowest point this far above it (a knee or arm held up as it fell).</summary>
        internal const float RaisedMargin = .35f;
        /// <summary>Lane B425: the most times a body is woken (one held up by another body or a fiend sleeps in the end).</summary>
        internal const int MostWakes = 8;
        /// <summary>Lane B425: how fast a raised part is set falling when its body is woken, in body sizes a second.</summary>
        internal const float Nudge = .15f;

        /// <summary>
        /// Lane B425 (owner, build 198: Rikku "not properly making contact with the ground, so she's frozen"): the
        /// height of a body above the floor: of its lowest point, and the most of any part's lowest point. On a raised
        /// or sloped floor each point is measured against the floor under it.
        /// </summary>
        internal static (float Lowest, float Raised) AboveFloor(RagdollRig rig, float floor, RagdollDirector? terrain = null)
        {
            bool raised = terrain != null && terrain._terrainFloor != null && terrain._terrainFloor.enabled;
            float lowest = float.MaxValue, most = float.MinValue;
            for (int b = 0; b < rig.Parts.Length; b++)
            {
                var body = rig.Parts[b].Body;
                if (body == null) continue;
                float bottom = rig.Bottom(b);
                var at = body.position;
                float under = raised ? terrain!.FloorAt(at.x, at.z, bottom) : floor;
                lowest = Mathf.Min(lowest, bottom - under);
                most = Mathf.Max(most, bottom - under);
            }
            return lowest == float.MaxValue ? (0, 0) : (lowest, most);
        }

        /// <summary>
        /// Lane B425: a body never sleeps off the floor. PhysX puts a rig to sleep once it barely moves, which a heavily
        /// damped knee or arm toppling slowly, or a body held up on a step the floor has moved from, can do in the air.
        /// A sleeping body with its lowest point more than <see cref="TouchMargin"/> sizes above the floor, or any part
        /// more than <see cref="RaisedMargin"/>, is woken (at most <see cref="MostWakes"/> times a fall, each after it
        /// has slept again). True when it was woken. No allocation.
        /// </summary>
        internal static bool Wake(RagdollBody body, RagdollRig rig, float floor, RagdollDirector? terrain = null)
        {
            if (body.Wakes >= MostWakes || rig.Parts.Length == 0) return false;
            bool asleep = false;
            for (int b = 0; b < rig.Parts.Length && !asleep; b++) asleep = rig.Parts[b].Body != null && rig.Parts[b].Body.IsSleeping();
            if (!asleep) return false;
            var (lowest, raised) = AboveFloor(rig, floor, terrain);
            if (lowest <= TouchMargin * rig.Size && raised <= RaisedMargin * rig.Size) return false;
            // woken, and a part held up (a knee balanced on its foot) nudged down, so it topples rather than sleeping again
            bool raisedTerrain = terrain != null && terrain._terrainFloor != null && terrain._terrainFloor.enabled;
            for (int b = 0; b < rig.Parts.Length; b++)
            {
                var rb = rig.Parts[b].Body;
                if (rb == null) continue;
                rb.WakeUp();
                var at = rb.position;
                float under = raisedTerrain ? terrain!.FloorAt(at.x, at.z, at.y) : floor;
                if (rig.Bottom(b) - under <= RaisedMargin * rig.Size) continue;
                var v = rb.linearVelocity;
                if (v.y > -Nudge * rig.Size) { v.y = -Nudge * rig.Size; rb.linearVelocity = v; }
            }
            body.Wakes++;
            return true;
        }

        /// <summary>
        /// Lane B519 review (follow-up 2): whether a newly fallen fighter lowers the shared floor for every body.
        /// Only a fall below the floor inside the arena does; a fighter with no formation slot stands at (0,0,0)
        /// (the 9,1,0 test party member) and must not drag the floor down for bodies lying in the arena. Its own
        /// body still gets its own floor from <see cref="FloorAt"/>; only the shared lowering is refused.
        /// </summary>
        internal static bool ShouldLowerFloor(Vector3 arenaCentre, float arenaRadius, Vector3 fallenPos, float baseFloorY)
        {
            if (!(fallenPos.y < baseFloorY - .5f)) return false;
            var flat = new Vector2(fallenPos.x - arenaCentre.x, fallenPos.z - arenaCentre.z);
            return flat.sqrMagnitude <= arenaRadius * arenaRadius;
        }

        /// <summary>
        /// Lane B345 review: when a newly falling fighter lowers the battle floor, every lying body's floor drops with
        /// it, settled underwater bodies unsettle so they adjust to the new height, and rigidbodies wake.
        /// </summary>
        internal static void LowerFloor(List<RagdollBody> bodies, float floorY)
        {
            foreach (var b in bodies)
            {
                if (b.Returning) continue;
                b.Floor = Mathf.Min(b.Floor, floorY);
                b.Settled = false;
                if (b.Rig is { } lyingRig)
                {
                    // lane B488: asleep and swaying, it wakes where it is drawn first
                    lyingRig.Rouse();
                    foreach (var part in lyingRig.Parts) part.Body.WakeUp();
                }
            }
        }

        /// <summary>
        /// Lane B345: the smallest number no body lying now has (0, 1, 2 for a party): each body afloat at once gets its
        /// own hover height and drift, whoever the fighters are. No allocation.
        /// </summary>
        internal static int FreeSeed(List<RagdollBody> bodies)
        {
            for (int seed = 0; ; seed++)
            {
                bool used = false;
                foreach (var b in bodies) if (b.Seed == seed) { used = true; break; }
                if (!used) return seed;
            }
        }

        /// <summary>
        /// Lane B345, each step under water: the body has no weight of its own; a soft spring holds its hips at its hover
        /// height (what is left of its weight under it), and a slow drift and tumble, fading over the medium's settle
        /// time, move it about. Lane B462: and for as long as it floats, the water's current (the flora's own field, on
        /// <paramref name="clock"/>: the flora's clock, or its age when none is given) sways and turns it about where it
        /// floats, and the fronts of <paramref name="waves"/> push it as they pass (<paramref name="now"/>: the waves'
        /// game time). A medium without a current lets a still body settle and sleep as before. No allocation.
        /// </summary>
        internal static void Float(RagdollBody body, RagdollRig rig, in RagdollMedium medium, float above, double clock = -1, RagdollWaves? waves = null,
            double now = 0)
        {
            float fade = medium.Fade(body.Age);
            var hips = rig.Parts[0].Body;
            float rising = hips.linearVelocity.y;
            var at = hips.position;
            // settled at the height the spring and what is left of its weight hold it at: no force at all (no gravity under
            // water either), so the bodies can sleep where they float; never while a current moves the water
            body.Settled = medium.Flow <= 0 && fade <= 0 && medium.Settled(body.Settled, above, rising, rig.Size, body.Seed, Gravity);
            if (body.Settled) return;
            if (!Forces(body, rig, medium, above, rising, at, clock, waves, now, out var push, out var tumble)) return;
            for (int b = 0; b < rig.Parts.Length; b++)
            {
                var rb = rig.Parts[b].Body;
                rb.AddForce(push, ForceMode.Acceleration);
                if (b == 0 && tumble != Vector3.zero) rb.AddTorque(tumble, ForceMode.Acceleration);
            }
            // lane B488: how long it has floated about its rest height (a second of that, with nothing reaching it: it sleeps, Water)
            rig.Sway.Calm = medium.Flow > 0 && medium.Settled(false, above, rising, rig.Size, body.Seed, Gravity) ? rig.Sway.Calm + RagdollClock.Step : 0;
        }

        /// <summary>
        /// Lane B488: what the water gives a floating body for one step: <paramref name="push"/> (units/s²) on every body of the
        /// rig and <paramref name="tumble"/> (rad/s²) on its hips, from the state Float reads (or a sleeping body's sway keeps:
        /// <see cref="Rest"/>). The body's anchor follows <paramref name="at"/>. False when either is not one PhysX can take.
        /// </summary>
        internal static bool Forces(RagdollBody body, RagdollRig rig, in RagdollMedium medium, float above, float rising, Vector3 at, double clock, RagdollWaves? waves,
            double now, out Vector3 push, out Vector3 tumble)
        {
            float fade = medium.Fade(body.Age);
            if (!body.Anchored) { body.Anchor = at; body.Anchored = true; }
            // the place it floats about follows it slowly (10 s): a push moves it for good, the current only sways it
            body.Anchor = Vector3.Lerp(body.Anchor, at, RagdollClock.Step / 10f);
            float lift = medium.Lift(above, rising, rig.Size, body.Seed, Gravity);
            var drift = fade > 0 ? medium.DriftAt(body.Age, body.Seed) * (fade * rig.Size) : Vector3.zero;
            tumble = fade > 0 ? medium.TumbleAt(body.Age, body.Seed) * fade : Vector3.zero;
            // the current comes in as the fall's own drift fades (it is the same water: no step where one hands over)
            var (flow, turn) = medium.Current(at, clock >= 0 ? clock : body.Age, body.Seed, rig.Size);
            float into = 1 - fade;
            drift += flow * into + medium.Tie(at - body.Anchor, rig.Size);
            tumble += turn * into;
            var spin = Vector3.zero;
            if (waves != null)
            {
                drift += waves.Push(at, body.Seed, now, out int reached, out spin);
                if (reached > 0) { body.Pushes += reached; body.PushedSpeed = Mathf.Max(body.PushedSpeed, waves.LastSpeed); }
            }
            push = new Vector3(drift.x, lift + drift.y, drift.z);
            tumble += spin;
            return !RagdollGuard.On || RagdollGuard.Speed(push, RagdollGuard.MostSpeed) && RagdollGuard.Speed(tumble, RagdollGuard.MostSpin);
        }

        /// <summary>
        /// Lane B488: one step for a limp body floating in water, the way the director gives it. A body asleep stays so, drawn
        /// swaying (<see cref="Rest"/>), unless something reaches it; one awake is simulated (<see cref="Float"/>), and it falls
        /// asleep (<see cref="RagdollRig.Sleep"/>) once it has floated calmly about its rest height for
        /// <see cref="RagdollSway.CalmSeconds"/> with nothing reaching it. True when PhysX has something to do for it (the body
        /// is awake); false when it is asleep and swaying. <paramref name="pushers"/>: the pushers in reach (null: none).
        /// </summary>
        internal static bool Water(RagdollBody body, RagdollRig rig, in RagdollMedium medium, Vector3 hips, float floor, double clock, RagdollWaves? waves, double now,
            List<RagdollRig>? pushers)
        {
            if (SimulatedSway) { Float(body, rig, medium, hips.y - floor, clock, waves, now); Shadow(body, rig, medium, hips, floor, clock, waves, now, pushers); return true; }
            if (rig.Sway.Asleep) return !Rest(body, rig, medium, floor, clock, waves, now, pushers);
            Float(body, rig, medium, hips.y - floor, clock, waves, now);
            int held = RagdollSway.HeldStill;
            if (rig.Sway.Calm >= RagdollSway.CalmSeconds)
            {
                held = rig.Easing ? RagdollSway.HeldEasing : Stirred(body.Seed, rig, hips, now, waves, pushers);
                if (held < 0) { rig.Sleep(); return false; }
            }
            rig.Sway.Held = held;
            return true;
        }

        /// <summary>
        /// Lane B488, only under <c>--ragdoll-sway=sim</c> (the self-test's comparison; nothing in the game runs it): beside the
        /// body as it is simulated, the sway it would be drawn by had it fallen asleep. From the step it would have slept in
        /// (what <see cref="Water"/> goes by: a calm second about its rest height, and nothing reaching it) the same water acts
        /// on the hips as they would be drawn (<see cref="RagdollRig.ShadowStep"/>).
        /// </summary>
        private static void Shadow(RagdollBody body, RagdollRig rig, in RagdollMedium medium, Vector3 hips, float floor, double clock, RagdollWaves? waves, double now,
            List<RagdollRig>? pushers)
        {
            if (rig.ShadowOn) { rig.ShadowStep(body, in medium, floor, clock, waves, now); return; }
            if (rig.Sway.Calm < RagdollSway.CalmSeconds || rig.Easing || Stirred(body.Seed, rig, hips, now, waves, pushers) >= 0) return;
            rig.ShadowStart();
        }

        /// <summary>
        /// Lane B488: what reaches a body whose hips are at <paramref name="hips"/>: the front of a wave within
        /// <see cref="RagdollWaves.Lead"/> of it (<see cref="RagdollSway.HeldWave"/>) or a pusher's capsules within reach of
        /// its (<see cref="Reaches"/>, <see cref="RagdollSway.HeldPusher"/>), else <see cref="RagdollSway.HeldNone"/>. No allocation.
        /// </summary>
        internal static int Stirred(int seed, RagdollRig rig, Vector3 hips, double now, RagdollWaves? waves, List<RagdollRig>? pushers)
        {
            if (waves != null && waves.Coming(hips, seed, now, RagdollWaves.Lead)) return RagdollSway.HeldWave;
            if (pushers == null) return RagdollSway.HeldNone;
            for (int i = 0; i < pushers.Count; i++) if (Reaches(pushers[i], rig, hips)) return RagdollSway.HeldPusher;
            return RagdollSway.HeldNone;
        }

        /// <summary>
        /// Lane B488: how far a pusher's capsules may be from a floating body's, as a share of the pusher's size, for the body
        /// to be kept awake: what two steps of a quick swing bring (four and a half body sizes a second: 81 units/s for an
        /// 18-unit model), so the body is simulated where it is drawn before anything touches it. Measured between the
        /// capsules as they stand (<see cref="RagdollRig.Gap"/>): the party's neighbours in its formation, and fiends a
        /// little way off, keep no body awake. The hips are a cheap first test.
        /// </summary>
        internal const float Reach = .15f;

        /// <summary>
        /// Lane B488: whether a pusher in reach (following its bones) has any capsule within <see cref="Reach"/> of its size
        /// of a floating body's (<paramref name="rig"/>'s) capsules, level: as the body is (<paramref name="hips"/>: its hips
        /// as drawn). No allocation.
        /// </summary>
        internal static bool Reaches(RagdollRig other, RagdollRig rig, Vector3 hips)
        {
            if (!other.Awake || other.Parts.Length == 0 || rig.Parts.Length == 0) return false;
            float reach = Reach * other.Size;
            // the cheap test first: a model's size covers all its parts from its hips, so farther apart than the two sizes
            // added and the reach, no capsule of one can be near the other's
            var d = other.Parts[0].Target - hips;
            d.y = 0;
            float apart = other.Size + rig.Size + reach;
            return d.sqrMagnitude <= apart * apart && other.Gap(rig, reach) < reach;
        }

        /// <summary>
        /// Lane B488: one step for a body asleep where it floats: swayed by the same water Float would give it (<see cref="Forces"/>
        /// at the hips as they are drawn), unless it must wake: a pusher's capsules within reach of its, a wave coming for it,
        /// its joints' limits still easing, or no water. Then it wakes where it is drawn (<see cref="RagdollRig.Rouse"/>).
        /// True when it stayed asleep.
        /// </summary>
        internal static bool Rest(RagdollBody body, RagdollRig rig, in RagdollMedium medium, float floor, double clock, RagdollWaves? waves, double now,
            List<RagdollRig>? pushers)
        {
            var sway = rig.Sway;
            var hips = sway.Pivot + sway.Offset;
            if (!medium.Water || rig.Easing || Stirred(body.Seed, rig, hips, now, waves, pushers) >= 0)
            {
                rig.Rouse();
                return false;
            }
            if (Forces(body, rig, medium, hips.y - floor, sway.Speed.y, hips, clock, waves, now, out var push, out var tumble))
            {
                rig.Swayed(in medium, push, tumble);
                if (RagdollGuard.On && !RagdollGuard.Turn(rig.Sway.Turn)) rig.Sway.Turn = rig.Sway.WasTurn;
                if (RagdollGuard.On && !RagdollGuard.Place(rig.Sway.Offset)) rig.Sway.Offset = rig.Sway.WasOffset = Vector3.zero;
            }
            return true;
        }

        /// <summary>
        /// After a physics step: what the step left must be fit for the next (lane B278). Lane B488: a body that slept and does
        /// not any more was woken by a touch: it is put where it was drawn (<see cref="RagdollRig.Roused"/>).
        /// </summary>
        internal static void SteppedBody(RagdollBody body)
        {
            if (body.Rig is not { } rig) return;
            if (rig.Sway.Asleep) rig.Roused();
            else rig.Validate();
        }

        /// <summary>
        /// Lane B488: the kick a blast gives one body (every body of it <paramref name="kick"/> as a change of speed, its hips
        /// <paramref name="tumble"/>). A body asleep and swaying wakes where it is drawn first.
        /// </summary>
        internal static void Kick(RagdollRig rig, Vector3 kick, Vector3 tumble)
        {
            rig.Rouse();
            foreach (var part in rig.Parts) part.Body.AddForce(kick, ForceMode.VelocityChange);
            rig.Parts[0].Body.AddTorque(tumble, ForceMode.VelocityChange);
        }

        /// <summary>
        /// An aeon's arrival (when it first comes to rest, on the ground or hovering) and big hits (new damage numbers of
        /// 1000 and more, any of an aeon's, and lane B519: any on an aeon, which stands where the party stood) push the
        /// bodies near them outward (<see cref="KoBodyDraw.Splashes"/>).
        /// </summary>
        private void Forces(StateView3D world, GameStateView view, Snapshot s)
        {
            foreach (var a in s.Actors)
            {
                if (a.Kind != 3) continue;
                _aeons.TryGetValue(a.Slot, out var aeon);
                // once landed, an aeon lands once: shown and hidden again as it acts is no new arrival
                if (!GameStateView.Drawn(a) || aeon.State == 2 || world.ActorRoot(a.Slot) is not { } root || !root.gameObject.activeInHierarchy) continue;
                // the game puts the aeon's place on the ground at once and flies its body in by its entry motion: the
                // landing is when the drawn body comes down near the floor and stops coming down
                var drawn = world.ActorModel(a.Slot);
                float low = float.MaxValue;
                if (drawn != null) foreach (var part in drawn.Parts) if (part.Renderer.enabled) low = Mathf.Min(low, part.Renderer.bounds.min.y);
                if (low == float.MaxValue) continue;
                low -= FloorHeight;
                if (aeon.State == 0) { aeon.State = 1; aeon.Seen = 0; aeon.Low = low; aeon.Highest = low; }
                aeon.Seen++;
                aeon.Highest = Mathf.Max(aeon.Highest, low);
                aeon.Still = low >= aeon.Low - .3f ? aeon.Still + 1 : 0;
                aeon.Low = low;
                // down near the floor, after coming from higher, and no longer coming down
                // (a hovering aeon: it came down a long way and has stopped)
                if (aeon.Seen > 3 && aeon.Highest > low + 10f && (low < 18f && aeon.Still >= 2 || aeon.Still >= 10))
                {
                    aeon.State = 2;
                    var p = GameStateView.FieldPoint(a.Position);
                    float size = Mathf.Abs(StateView3D.RootScale(a.World).y) * 30f;
                    Blast(new Vector3(p.x, FloorHeight, p.z), size * 2.2f, 1.2f * UnitsPerMetre + size * .15f, $"the aeon {a.Model} lands (its body {low:F1} above the floor)");
                }
                _aeons[a.Slot] = aeon;
            }
            // an aeon gone (dismissed, or KO'd and gone): the next one arrives anew
            _drop.Clear();
            foreach (var slot in _aeons.Keys) if (FindSlot(s, slot) is not { Kind: 3 }) _drop.Add(slot);
            foreach (var slot in _drop) _aeons.Remove(slot);
            // new damage numbers: in the newest snapshot, not in the one before; also catch a lethal hit whose number
            // landed 1-3 updates before Dead flipped (when _bodies was empty so Forces did not run on that update)
            if (view.Previous is not { } prev || s.Update == _numbersUpdate) return;
            _numbersUpdate = s.Update;
            int acting = BattleData.Shared.View.ActingActor;
            Actor? attackerActor = acting != BattleView.NoActor ? BattleHudView.ActorOf(s, acting) : null;
            bool aeonActs = attackerActor is { Kind: 3 };
            bool physical = s.Effects.Magic < 0;
            Vector3? attackerPos = attackerActor != null && GameStateView.Drawn(attackerActor) ? GameStateView.FieldPoint(attackerActor.Position) : (Vector3?)null;
            foreach (var n in s.Effects.Numbers)
            {
                var directBody = Find(n.Battler);
                var (push, catchupLethal) = ClassifyHitNumber(
                    n, s.Effects.Numbers, prev.Effects.Numbers,
                    directBody is { Limp: true }, directBody?.Pushes ?? 0,
                    s.Update, directBody?.KoUpdate ?? 0);
                if (!push) continue;
                if (BattleHudView.ActorOf(s, n.Battler) is not { } target) continue;
                var targetPos = GameStateView.FieldPoint(target.Position);
                int maxHp = MaxHpOf(s, n.Battler);
                if (directBody is { Limp: true })
                {
                    float directSpeed = HitPushSpeed(n.Value, maxHp, physical, directHit: true);
                    Vector3? from = acting != n.Battler ? attackerPos : null;
                    if (!from.HasValue)
                    {
                        var away = AwayFromFiends(s, target);
                        if (away.sqrMagnitude > 1e-6f) from = targetPos - away;
                    }
                    Blast(targetPos, 90f, directSpeed, $"a {(physical ? "physical" : "magic")} hit of {n.Value} on battler {n.Battler}",
                        directBattler: n.Battler, attackerPos: from, splashSpeed: KoBodyDraw.Splashes(aeonActs, n.Value, target.Kind == 3 && !BeforeKoBodyStays) && !catchupLethal ? HitPushSpeed(n.Value, maxHp, physical, directHit: false) : 0f);
                }
                else if (!catchupLethal && KoBodyDraw.Splashes(aeonActs, n.Value, onAeon: target.Kind == 3 && !BeforeKoBodyStays))
                {
                    float splashSpeed = HitPushSpeed(n.Value, maxHp, physical, directHit: false);
                    Blast(targetPos, 90f, splashSpeed, $"a {(physical ? "physical" : "magic")} hit of {n.Value} on battler {n.Battler}");
                }
            }
        }

        /// <summary>
        /// Lane B334: whether a floating battle number represents a live HP-damage hit (excludes heals Colour=1,
        /// overkill text Colour=2, MP damage Word=0x3a, Miss/Immune/Overkill words Word!=0, zero-digit/non-positive
        /// entries, and expired numbers).
        /// </summary>
        internal static bool IsHpDamageHit(BattleNumber n) =>
            n.Colour == 0 && n.Word == 0 && n.Digits > 0 && n.Value > 0 && (n.Life == 0 || n.Age < n.Life);

        /// <summary>
        /// Lane B334: classifies a floating battle number for ragdoll impulse delivery. Matches previous numbers only
        /// when <c>o.Age &lt; n.Age</c> so multi-hit attacks with repeated identical damage values are not dropped, and
        /// limits lethal catch-up to the youngest valid HP hit on that battler so an earlier non-lethal hit cannot
        /// steal <c>Pushes == 0</c>. Pure and 0 B allocation.
        /// </summary>
        internal static (bool Push, bool CatchupLethal) ClassifyHitNumber(
            BattleNumber n,
            List<BattleNumber> current,
            List<BattleNumber> previous,
            bool isLimpDirect,
            int directPushes,
            uint update,
            uint koUpdate)
        {
            if (!IsHpDamageHit(n)) return (false, false);
            bool seen = false;
            for (int i = 0; i < previous.Count; i++)
            {
                var o = previous[i];
                if (o.Battler == n.Battler && o.Value == n.Value && o.Word == n.Word && o.Colour == n.Colour && o.Age < n.Age)
                {
                    seen = true;
                    break;
                }
            }
            if (!seen && n.Age <= 3) return (true, false);
            if (isLimpDirect && directPushes == 0 && update >= koUpdate && update - koUpdate <= 4 && n.Age <= 6)
            {
                for (int i = 0; i < current.Count; i++)
                {
                    var other = current[i];
                    if (other.Battler == n.Battler && IsHpDamageHit(other) && other.Age < n.Age)
                        return (false, false);
                }
                return (true, true);
            }
            return (false, false);
        }

        private static int MaxHpOf(Snapshot s, int battler)
        {
            foreach (var b in s.Battlers) if (b.Index == battler) return b.MaxHp;
            return 0;
        }

        /// <summary>
        /// Lane B334: push speed (game units/s) for a battle hit. Nearby splash keeps the original log10 shockwave
        /// (6..22 u/s). A direct hit on the struck KO'd fighter scales with both damage magnitude and share of MaxHP,
        /// with a kinetic boost for physical blows (no magic effect active) so heavy physical KOs don't feel limp.
        /// </summary>
        internal static float HitPushSpeed(int damage, int maxHp, bool physical, bool directHit)
        {
            if (damage <= 0) return 0f;
            if (!directHit)
                return Mathf.Clamp(Mathf.Log10(Mathf.Max(10, damage)) * .45f, .6f, 2.2f) * UnitsPerMetre;
            float baseSpeed = Mathf.Clamp(Mathf.Log10(Mathf.Max(10, damage)) * .55f, .8f, 2.8f) * UnitsPerMetre;
            float share = maxHp > 0 ? Mathf.Clamp01((float)damage / maxHp) : 0.5f;
            float weight = 1f + .35f * share;
            float kind = physical ? 1.45f : 1.0f;
            return Mathf.Clamp(baseSpeed * weight * kind, 8f, 44f);
        }

        /// <summary>
        /// Lane B334: horizontal push direction. A direct hit pushes the struck body away from the attacker (instead
        /// of from its own feet, which is near-zero/arbitrary); splash pushes nearby bodies radially outward from the hit.
        /// </summary>
        internal static Vector3 HitPushDirection(Vector3 bodyPos, Vector3 targetPos, Vector3? attackerPos, bool directHit)
        {
            if (directHit && attackerPos.HasValue)
            {
                var fromAttacker = bodyPos - attackerPos.Value; fromAttacker.y = 0;
                float sq = fromAttacker.sqrMagnitude;
                if (RagdollGuard.Finite(sq) && sq > 1e-6f) return fromAttacker / Mathf.Sqrt(sq);
            }
            var d = bodyPos - targetPos; d.y = 0;
            float dsq = d.sqrMagnitude;
            return RagdollGuard.Finite(dsq) && dsq > 1e-6f ? d / Mathf.Sqrt(dsq) : Vector3.forward;
        }

        /// <summary>Pushes the bodies within <paramref name="reach"/> of <paramref name="at"/> outward and a little up.</summary>
        /// <summary>
        /// Lane B462: a hit's push travels as a wave (<see cref="RagdollWaves"/>, only the body hit kicked at once) when any
        /// limp body lies in water; otherwise every body in reach is kicked at once, as before B462 (land: no change).
        /// </summary>
        internal static bool Travels(IReadOnlyList<RagdollBody> bodies)
        {
            for (int i = 0; i < bodies.Count; i++)
                if (bodies[i].Rig is { } r && !bodies[i].Returning && r.Broken == null && r.Medium.Water) return true;
            return false;
        }

        internal void Blast(Vector3 at, float reach, float speed, string why, int directBattler = -1, Vector3? attackerPos = null, float splashSpeed = -1f)
        {
            // lane B278: a push from a place, reach or speed PhysX can't take is not given (a NaN kick crashes the step)
            if (RagdollGuard.On && (!RagdollGuard.Place(at) || !RagdollGuard.Finite(reach) || !RagdollGuard.Finite(speed) || reach <= 0)) return;
            bool any = false;
            float loggedSpeed = 0f;
            // lane B462: under water the push of a hit or a landing travels through the water: a front spreads from where
            // it began and moves each body as it passes (nearer first); only the body hit directly is kicked at once
            bool travels = Travels(_bodies);
            float waveSpeed = splashSpeed >= 0f ? splashSpeed : speed;
            if (travels && waveSpeed > 0f)
            {
                int skip = -1;
                foreach (var body in _bodies) if (directBattler >= 0 && body.Battler == directBattler && body.Limp) skip = body.Seed;
                _waves.Add(at, reach, waveSpeed, _waveTime, skip);
                any = true;
                loggedSpeed = waveSpeed;
            }
            foreach (var body in _bodies)
            {
                if (body.Rig is not { } rig || body.Returning || rig.Broken != null) continue;
                bool isDirect = directBattler >= 0 && body.Battler == directBattler;
                if (travels && !isDirect) continue;
                float bodySpeed = isDirect ? speed : (splashSpeed >= 0f ? splashSpeed : speed);
                if (bodySpeed <= 0f) continue;
                // lane B488: as drawn (a body asleep and swaying is drawn from where its bodies sleep)
                var hipsPos = rig.HipsNow;
                var d = hipsPos - at; d.y = 0;
                float distance = d.magnitude;
                if (!isDirect && distance > reach) continue;
                var dir = HitPushDirection(hipsPos, at, attackerPos, isDirect);
                float falloff = isDirect ? 1f : 1 - .6f * distance / reach;
                var kick = (dir + Vector3.up * .55f).normalized * (bodySpeed * falloff);
                if (RagdollGuard.On && !RagdollGuard.Speed(kick, RagdollGuard.MostSpeed)) continue;
                // a tumble: the trunk spins about the axis across the push, and the joints carry the rest along
                Kick(rig, kick, Vector3.Cross(Vector3.up, dir) * (5f * falloff));
                body.Pushes++;
                body.PushedSpeed = Mathf.Max(body.PushedSpeed, kick.magnitude);
                loggedSpeed = Mathf.Max(loggedSpeed, bodySpeed);
                any = true;
            }
            if (!any) return;
            Impulses++;
            LastImpulse = why;
            Debug.Log($"ffx ragdolls: {(travels ? "a wave" : "push")} from {at:F1} ({why}), reach {reach:F0}, speed {loggedSpeed:F0}");
        }

        /// <summary>
        /// Kinematic capsules on the other characters near a body (fiends, aeons, the party standing), moved with their
        /// drawn pose each step, so walking over a body or landing on it shoves it. True when one was made this frame
        /// (at most one a frame).
        /// </summary>
        private bool Pushers(StateView3D world, Snapshot s, GameStateView view)
        {
            bool built = false;
            // a slot that holds another actor now (a new aeon, the next wave): its pusher follows bones no longer drawn
            _drop.Clear();
            foreach (var pair in _pushers)
                if (FindSlot(s, pair.Key) is not { } now || now.Id != pair.Value.ActorId || now.Model != pair.Value.Model
                    || world.ActorRoot(pair.Key) is not { } root || pair.Value.Rig.Parts[0].Lead == null || !pair.Value.Rig.Parts[0].Lead.IsChildOf(root))
                    _drop.Add(pair.Key);
            foreach (var slot in _drop) { _pushers[slot].Rig.Destroy(); _pushers.Remove(slot); }
            foreach (var a in s.Actors)
            {
                if (a.Kind != 0 && a.Kind != 1 && a.Kind != 3) continue;
                bool limp = false;
                foreach (var b in _bodies) if (b.Slot == a.Slot) { limp = true; break; }
                bool near = !limp && GameStateView.Drawn(a) && Near(GameStateView.FieldPoint(a.Position), a.Kind == 3 ? 220f : 70f);
                RagdollRig? pusher = _pushers.TryGetValue(a.Slot, out var known) ? known.Rig : null;
                if (near && pusher == null && !built && !_refusedPushers.Contains(Key(a.Slot, a.Id)))
                {
                    var model = RagdollModels.Of(world, a.Slot, a.Model, _bones, _parents, _elements, _rests);
                    if (model?.Plan is { } plan)
                    {
                        pusher = new RagdollRig(plan, _bones, _world!.transform, true, BodyMass);
                        built = true;
                        if (pusher.Broken != null) { Refuse(a.Slot, a.Id, a.Model, "its pusher: " + pusher.Broken, pusher: true); pusher.Destroy(); pusher = null; }
                        else _pushers[a.Slot] = new Pusher(pusher, a.Id, a.Model);
                    }
                }
                if (pusher == null) continue;
                // a character that warped (or a cut) is put where it is, not swept across the field into a body
                if (near && pusher.Awake && (view.Cut || view.Previous is not { } prev || FindActor(prev, a.Slot, a.Id) is not { } before
                    || !view.Interpolates(before, a) || (GameStateView.FieldPoint(a.Position) - GameStateView.FieldPoint(before.Position)).sqrMagnitude > 20f * 20f))
                    pusher.Reach(false);
                pusher.Reach(near);
            }
            DropBroken(world);
            // lane B488: the ones in reach, for what reaches a sleeping body (steps until the next update)
            _awake.Clear();
            foreach (var pair in _pushers) if (pair.Value.Rig.Awake) _awake.Add(pair.Value.Rig);
            if (built) Physics.SyncTransforms();
            return built;
        }

        /// <summary>
        /// Lane B278: every rig PhysX can't take any more (a pusher following a pose it can't take, a body thrown out of
        /// all reason by a step) is dropped before the next step: a body goes back to the game's own pose, a pusher goes.
        /// </summary>
        private void DropBroken(StateView3D world)
        {
            _drop.Clear();
            foreach (var pair in _pushers) if (pair.Value.Rig.Broken != null) _drop.Add(pair.Key);
            foreach (var slot in _drop)
            {
                var p = _pushers[slot];
                Refuse(slot, p.ActorId, p.Model, "its pusher: " + p.Rig.Broken, pusher: true);
                p.Rig.Destroy();
                _pushers.Remove(slot);
            }
            for (int i = _bodies.Count - 1; i >= 0; i--)
            {
                var body = _bodies[i];
                if (body.Rig?.Broken is not { } why) continue;
                Refuse(body.Slot, body.ActorId, body.Model.Name, why);
                Release(world, body);
            }
        }

        /// <summary>Steps the verify scan has checked this battle (for its summary at the battle's end).</summary>
        private int _verified;

        /// <summary>
        /// <c>--ragdoll-verify</c>: before a physics step, every body, collider and joint the step will take; the first bad
        /// value is logged with its owner (the character, the body and its bone, or the floor). Off: nothing runs.
        /// </summary>
        private void VerifyStep(uint update, int k)
        {
            _verified++;
            foreach (var body in _bodies)
                if (body.Rig is { } rig && RagdollGuard.Scan(rig, body.Model.Name, body.Slot, "KO'd") is { } bad)
                    RagdollGuard.Report($"update {update} step {k}: {bad}");
            foreach (var pair in _pushers)
                if (pair.Value.Rig.Awake && RagdollGuard.Scan(pair.Value.Rig, pair.Value.Model, pair.Key, "pusher") is { } bad)
                    RagdollGuard.Report($"update {update} step {k}: {bad}");
            if (RagdollGuard.ScanFloor(_floor, _terrainFloor) is { } floor) RagdollGuard.Report($"update {update} step {k}: {floor}");
        }

        /// <summary>A character's kinematic capsules, and whose they are (a slot can be given to another actor).</summary>
        private readonly struct Pusher
        {
            public readonly RagdollRig Rig;
            public readonly ushort ActorId;
            public readonly string Model;
            public Pusher(RagdollRig rig, ushort actorId, string model) { Rig = rig; ActorId = actorId; Model = model; }
        }

        private static Actor? FindSlot(Snapshot s, ushort slot)
        {
            foreach (var a in s.Actors) if (a.Slot == slot) return a;
            return null;
        }

        private bool Near(Vector3 p, float reach)
        {
            foreach (var body in _bodies)
            {
                if (body.Rig is not { } rig) continue;
                var d = rig.HipsNow - p; d.y = 0;
                if (d.sqrMagnitude < reach * reach) return true;
            }
            return false;
        }

        // ---- weapons --------------------------------------------------------------------------------------------------

        /// <summary>
        /// The fighter's weapons (actors of their own, each bound to one of its elements: a fighter can have more than
        /// one) stay in the hand the body has. One the game shows at the fall is held at once, by its grip as drawn (and
        /// the grip from the game's own matrices is kept beside it, for the checks). One the game hides then is not held
        /// yet: the game does not place a hidden actor, so its drawn place is stale. It is taken up the first frame the
        /// game shows it (<see cref="TakeUp"/>), by the grip from the game's own matrices.
        /// </summary>
        private static void Hold(GameStateView view, Snapshot s, Actor a, RagdollBody body, StateView3D world)
        {
            body.WeaponCount = 0;
            if (Instance is { Measure: true }) LogNearHand(s, a, body, world);
            var aBefore = view.Previous is { } prev && FindActor(prev, a.Slot, a.Id) is { } p && view.Interpolates(p, a) ? p : null;
            float alpha = view.Cut ? 1 : view.Alpha;
            var rig = world.RigView(a.Slot);
            // bound to the fighter, or to a weapon it holds (a weapon can carry another); a few passes, so the order of
            // the actors does not matter. A carried weapon is held in the same hand as its carrier.
            for (int pass = 0; pass < RagdollBody.MostWeapons; pass++)
            {
            foreach (var w in s.Actors)
            {
                if (w.Kind != 4 || body.WeaponCount == RagdollBody.MostWeapons || Holds(body, w.Slot)) continue;
                if (world.ActorRoot(w.Slot) is not { } weaponRoot || world.ActorModel(w.Slot) == null) continue;
                int bone;
                if (w.Parent == a.Slot)
                {
                    bone = rig != null ? rig.BoneIndexForElement(w.ParentBone, body.Elements) : Array.IndexOf(body.Elements, (int)w.ParentBone);
                    // an element the model's skeleton does not drive (Tidus's blade, element 50): the driven bone nearest
                    // the weapon where the game has it carries it (the game's matrices: a hidden weapon's drawn place is stale)
                    if (bone < 0) bone = GameNearestBone(world, body, a, aBefore, alpha, GameRootPoint(view, w));
                }
                else if (HeldOn(body, w.Parent) is { } carrier) bone = carrier.Bone;
                else continue;
                if (bone < 0) continue;
                var held = body.Weapons[body.WeaponCount];
                held.Clear();
                held.Slot = w.Slot; held.ActorId = w.Id; held.Bone = bone; held.Model = w.Model;
                held.Element = w.ParentBone; held.Parent = w.Parent;
                // the grip from the game's own matrices (through the rig seam): its weapon's root against its hand, interpolated as drawn
                held.GameGripKnown = GameGrip(world, view, a, aBefore, alpha, w.ParentBone, body.Elements[bone], body.Bones[bone], w, out held.GameGripAt, out held.GameGripTurn);
                // the self-check may treat one as hidden at the fall (drawing only: nothing of the game changes)
                bool shown = weaponRoot.gameObject.activeInHierarchy && GameStateView.Drawn(w) && SimulatedHiddenWeapon != w.Slot;
                var action = RagdollWeapon.Decide(pending: false, shown, returning: false);
                held.Pending = action == RagdollWeapon.Hold.Wait;
                body.WeaponCount++;
                if (action == RagdollWeapon.Hold.Drawn && !Grip(world, s, body, held, weaponRoot, fromGame: false)) { held.Slot = -1; continue; }
                int skinned = 0, rigid = 0;
                if (world.ActorModel(w.Slot) is { } drawn) foreach (var part in drawn.Parts) { if (part.Renderer is SkinnedMeshRenderer) skinned++; else rigid++; }
                var hand = body.Bones[bone];
                Debug.Log($"ffx ragdolls: weapon #{w.Slot} ({w.Model}, {(shown ? "shown" : "hidden: held once the game shows it")}) bound to slot {w.Parent} "
                    + $"element {w.ParentBone}: {skinned} skinned and {rigid} rigid part(s)"
                    + (shown ? $"; its root {(weaponRoot.position - hand.position).magnitude:F1} from the hand, its far end {held.Tip.magnitude:F1}" : "")
                    + (held.GameGripKnown ? $"; the grip from the game's matrices {(shown ? $"{(held.GameGripAt - held.GripAt).magnitude:F2} units and {Quaternion.Angle(held.GameGripTurn, held.GripTurn):F1}° from the drawn one" : "known")}" : "; no grip from the game's matrices"));
            }
            }
            if (Instance is { Measure: true })
                foreach (var w in s.Actors)
                    if (w.Kind == 4 && !Holds(body, w.Slot))
                        Debug.Log($"ffx ragdolls: weapon #{w.Slot} ({w.Model}) not held: bound to slot {w.Parent} element {w.ParentBone}"
                            + (w.Parent == a.Slot ? $" (the fighter's, an element its skeleton {(Array.IndexOf(body.Elements, (int)w.ParentBone) < 0 ? "does not drive" : "drives")})" : ""));
        }

        /// <summary>
        /// Takes a weapon over: its root by the hand (the grip as drawn now, or <paramref name="fromGame"/> the grip from
        /// the game's matrices). Lying: its parts as drawn now kept (Direct), drawn while the body lies. <paramref
        /// name="following"/> (first shown on the way back): its parts the game's, its hiding the game's; it follows the
        /// body onto the game's placement (<see cref="Weapons"/>). False when the slot has no model to take.
        /// </summary>
        private static bool Grip(StateView3D world, Snapshot s, RagdollBody body, RagdollWeapon held, Transform weaponRoot, bool fromGame, bool following = false)
        {
            var hand = body.Bones[held.Bone];
            var handTurn = Quaternion.Inverse(hand.rotation);
            if (fromGame) { held.GripAt = held.GameGripAt; held.GripTurn = held.GameGripTurn; }
            else
            {
                // as drawn last frame: the weapon's root in the hand's frame, rotations and world units only
                held.GripAt = handTurn * (weaponRoot.position - hand.position);
                held.GripTurn = handTurn * weaponRoot.rotation;
            }
            held.Over.RootPosition = hand.position + hand.rotation * held.GripAt;
            held.Over.RootRotation = hand.rotation * held.GripTurn;
            held.Over.Direct = !following;
            held.Over.Weight = 0;
            held.Over.KeepShown = !following;
            if (!world.SetOverride((ushort)held.Slot, held.Over)) return false;
            held.Pending = false;
            held.Following = following;
            held.Laid = held.Switching = held.HoldUntilShown = false;
            held.Reference = FindActor(s, (ushort)held.Slot, held.ActorId) is { } w ? ReferencePart(world, w) : null;
            held.GameRootFromHand = (weaponRoot.position - hand.position).magnitude;
            // its far end: one part and a point on it, kept (the checks read it every frame). In the hand's frame: the grip,
            // then the far end in the weapon's own frame (its parts as posed now, which Direct keeps)
            held.TipKnown = FindTip(world, (ushort)held.Slot, out held.TipPart, out held.TipLocal);
            held.Tip = held.TipKnown && held.TipPart != null
                ? held.GripAt + held.GripTurn * (Quaternion.Inverse(weaponRoot.rotation) * (held.TipPart.TransformPoint(held.TipLocal) - weaponRoot.position))
                : Vector3.zero;
            return true;
        }

        /// <summary>
        /// A held weapon the game hid at the fall, shown now: taken up by the grip from the game's own matrices (its weapon
        /// against its hand, this frame), never from where it was drawn last. While the body lies it goes into the lying
        /// hand; on the way back it follows the body onto the game's placement, as the other weapons do. While it is
        /// hidden it stays the game's.
        /// </summary>
        private void TakeUp(StateView3D world, GameStateView view, Snapshot s, RagdollBody body)
        {
            if (FindActor(s, body.Slot, body.ActorId) is not { } a) return;
            var aBefore = view.Previous is { } prev && FindActor(prev, a.Slot, a.Id) is { } p && view.Interpolates(p, a) ? p : null;
            float alpha = view.Cut ? 1 : view.Alpha;
            for (int i = 0; i < body.WeaponCount; i++)
            {
                var held = body.Weapons[i];
                if (!held.Pending || held.Slot < 0) continue;
                if (FindActor(s, (ushort)held.Slot, held.ActorId) is not { } w) { held.Slot = -1; continue; }
                // shown by the game this frame: posed by it and placed at its own place (UpdateActors), never a stale one.
                // The self-check may keep one hidden while the body lies (drawing only), to take it up on the way back.
                bool shown = GameStateView.Drawn(w) && world.ActorRoot(w.Slot) is { } r && r.gameObject.activeInHierarchy
                    && !(SimulatedHiddenWeapon == held.Slot && !body.Returning);
                var action = RagdollWeapon.Decide(pending: true, shown, body.Returning);
                if (action is not (RagdollWeapon.Hold.GameGrip or RagdollWeapon.Hold.Follow) || world.ActorRoot(w.Slot) is not { } weaponRoot) continue;
                // an element the skeleton does not drive: the bone nearest the weapon where the game has it now (its
                // place at the fall, hidden, may have been stale)
                var rig = world.RigView(a.Slot);
                if (held.Parent == a.Slot && (rig != null ? rig.BoneIndexForElement(held.Element, body.Elements) : Array.IndexOf(body.Elements, held.Element)) < 0)
                {
                    int nearest = GameNearestBone(world, body, a, aBefore, alpha, GameRootPoint(view, w));
                    if (nearest >= 0) held.Bone = nearest;
                }
                // the grip this frame (the game may have moved its fighter since the fall: the relation holds, not the place)
                if (!GameGrip(world, view, a, aBefore, alpha, held.Element, body.Elements[held.Bone], body.Bones[held.Bone], w, out held.GameGripAt, out held.GameGripTurn)) continue;
                held.GameGripKnown = true;
                bool following = action == RagdollWeapon.Hold.Follow;
                if (!Grip(world, s, body, held, weaponRoot, fromGame: true, following)) { held.Slot = -1; continue; }
                Debug.Log($"ffx ragdolls: weapon #{held.Slot} ({held.Model}) shown by the game at update {s.Update}: "
                    + (following ? "follows the body on its way back, by the game's own grip" : "taken into the lying hand by the game's own grip"));
            }
        }

        /// <summary>
        /// The grip from the game's own matrices through <see cref="Animation.IRigView"/>: weapon <paramref name="w"/>'s
        /// root (placed as the characters are) in the frame of <paramref name="handBone"/> (on Classic, element
        /// <paramref name="boneElement"/>'s frame; on a replacement, carried onto the shown socket/bone).
        /// </summary>
        private static bool GameGrip(StateView3D world, GameStateView view, Actor a, Actor? aBefore, float alpha,
            int parentBone, int boneElement, Transform handBone, Actor w, out Vector3 at, out Quaternion turn)
        {
            at = default; turn = Quaternion.identity;
            var rig = world.RigView(a.Slot);
            var wPos = GameRootPoint(view, w);
            var wRot = GameRootTurn(view, w);
            if (rig != null)
            {
                Animation.RigReadAudit.NoteRagdollGrip(rig.Mapped);
                return rig.RagdollGameGrip(a, aBefore, alpha, parentBone, boneElement, handBone, wPos, wRot, out at, out turn);
            }
            if (!StateView3D.GameBonePose(a, aBefore, alpha, boneElement, out var handAt, out var handTurn)) return false;
            var inverse = Quaternion.Inverse(handTurn);
            at = inverse * (wPos - handAt);
            turn = inverse * wRot;
            return true;
        }

        /// <summary>The driven bone whose element the game has nearest <paramref name="at"/> (-1: none).</summary>
        private static int GameNearestBone(StateView3D world, RagdollBody body, Actor a, Actor? aBefore, float alpha, Vector3 at)
        {
            int best = -1; float least = float.MaxValue;
            var rig = world.RigView(a.Slot);
            if (rig != null) Animation.RigReadAudit.NoteRagdollGrip(rig.Mapped);
            for (int i = 0; i < body.Bones.Length; i++)
            {
                if (body.Elements[i] < 0 || !GamePose(rig, a, aBefore, alpha, body.Elements[i], out var p, out _)) continue;
                float d = (p - at).sqrMagnitude;
                if (d < least) { least = d; best = i; }
            }
            return best;
        }

        /// <summary>
        /// Lane B166: where the game has element <paramref name="element"/> of its fighter, read through the rig seam. The
        /// ragdoll keeps the game skeleton's space whatever model is shown (spec §4.5), so both sides of the seam answer
        /// with <see cref="StateView3D.GameBonePose"/>'s numbers; a fighter without a model asks it directly.
        /// </summary>
        private static bool GamePose(StateView3D world, Actor a, Actor? aBefore, float alpha, int element, out Vector3 at, out Quaternion turn) =>
            GamePose(world.RigView(a.Slot), a, aBefore, alpha, element, out at, out turn);

        private static bool GamePose(Animation.IRigView? rig, Actor a, Actor? aBefore, float alpha, int element, out Vector3 at, out Quaternion turn) =>
            rig != null ? rig.GameElementPose(a, aBefore, alpha, element, out at, out turn)
                : StateView3D.GameBonePose(a, aBefore, alpha, element, out at, out turn);

        private static bool Holds(RagdollBody body, int slot) => HeldOn(body, slot) != null;

        private static RagdollWeapon? HeldOn(RagdollBody body, int slot)
        {
            for (int i = 0; i < body.WeaponCount; i++) if (body.Weapons[i].Slot == slot) return body.Weapons[i];
            return null;
        }

        /// <summary>
        /// The checks only (allocates): what is drawn near the fighter's weapon hands at the fall and is not the
        /// fighter's own model, with where it hangs in the scene. A weapon the snapshot does not bind to the fighter
        /// (and so is not held) shows here.
        /// </summary>
        private static void LogNearHand(Snapshot s, Actor a, RagdollBody body, StateView3D world)
        {
            var own = world.ActorRoot(a.Slot);
            var rig = world.RigView(a.Slot);
            var hands = new List<Vector3>();
            foreach (var w in s.Actors)
            {
                if (w.Kind != 4 || w.Parent != a.Slot) continue;
                int bone = rig != null ? rig.BoneIndexForElement(w.ParentBone, body.Elements) : Array.IndexOf(body.Elements, (int)w.ParentBone);
                if (bone >= 0) hands.Add(body.Bones[bone].position);
            }
            if (hands.Count == 0) return;
            var sb = new System.Text.StringBuilder();
            foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
                float near = float.MaxValue;
                foreach (var h in hands) near = Mathf.Min(near, Mathf.Sqrt(r.bounds.SqrDistance(h)));
                if (near > 6f) continue;
                var path = r.name;
                for (var t = r.transform.parent; t != null; t = t.parent) path = t.name + "/" + path;
                bool mine = own != null && r.transform.IsChildOf(own);
                sb.Append($"\n  {(mine ? "own " : "")}{path} ({r.GetType().Name}, bounds {r.bounds.center:F1} size {r.bounds.size:F1}, {near:F1} from the hand)");
            }
            Debug.Log($"ffx ragdolls: drawn near {a.Model}'s weapon hand at the fall:{(sb.Length == 0 ? " nothing" : sb.ToString())}");
        }

        /// <summary>
        /// Each held weapon's root, after the bones are posed. Lying: in the hand, by the grip it had at the fall (rotations
        /// and world units only; a matrix taken apart into a look rotation lost the model's flip, and the blade pointed the
        /// other way). On the way back the game poses its parts again and the root goes from the hand to the game's own
        /// placement of the weapon, moved as the body is moved off the game's place (Δ = the drawn root × the inverse of
        /// the game's), by the body's own weight: by the hand-back Δ is nothing and the weapon is exactly where the game
        /// has it, so handing it back moves nothing.
        /// </summary>
        private static void Weapons(StateView3D world, GameStateView view, Snapshot s)
        {
            var director = Instance;
            if (director == null) return;
            foreach (var body in director._bodies)
            {
                bool delta = false;
                (Vector3 At, Quaternion Turn) moved = (default, Quaternion.identity);
                Actor? fighter = null;
                Actor? fighterBefore = null;
                float fighterAlpha = view.Cut ? 1 : view.Alpha;
                Animation.IRigView? fighterRig = null;
                if (body.Returning && world.ActorRoot(body.Slot) is { } bodyRoot && FindActor(s, body.Slot, body.ActorId) is { } a)
                {
                    fighter = a;
                    fighterBefore = view.Previous is { } prev && FindActor(prev, a.Slot, a.Id) is { } p && view.Interpolates(p, a) ? p : null;
                    fighterRig = world.RigView(body.Slot);
                    // Δ: where the body is drawn against where the game has it (the drawn root includes the rise's lift)
                    moved = RagdollPlacement.Delta(bodyRoot.position, bodyRoot.rotation, GameRootPoint(view, a), GameRootTurn(view, a));
                    delta = true;
                }
                for (int i = 0; i < body.WeaponCount; i++)
                {
                    var held = body.Weapons[i];
                    // a weapon the game hid at the fall stays the game's until it shows it (TakeUp)
                    if (held.Slot < 0 || held.Pending) continue;
                    if (world.OverrideOf((ushort)held.Slot) != held.Over) { held.Slot = -1; continue; }
                    var hand = body.Bones[held.Bone];
                    var inHand = hand.position + hand.rotation * held.GripAt;
                    var inHandTurn = hand.rotation * held.GripTurn;
                    var root = world.ActorRoot((ushort)held.Slot);
                    if (delta && fighter != null && FindActor(s, (ushort)held.Slot, held.ActorId) is { } w)
                    {
                        // the game's placement of the weapon this frame (interpolated as the characters are placed); on a
                        // replacement, carried onto the shown model's pre-override socket so hand-back lands without a pop
                        var gameAt = GameRootPoint(view, w);
                        var gameTurn = GameRootTurn(view, w);
                        if (fighterRig != null)
                            fighterRig.WeaponReturnTarget(fighter, fighterBefore, fighterAlpha, held.Element, gameAt, gameTurn, out gameAt, out gameTurn);
                        // in the hand: the parts as the game poses them now, turned back into the pose they lay in (the
                        // reference part, one the game poses, stays where it lay in the hand; the body's weight blends that
                        // into the game's placement). The parts hang under the root: their pose in its frame is the game's.
                        // Without such a part there is nothing to correct by: the switch is measured all the same. A weapon
                        // first taken on the way back never lay in the hand: its grip is the game's own, nothing to correct.
                        Vector3 fixAt = default; Quaternion fixTurn = Quaternion.identity;
                        if (held.Laid && held.Reference != null && root != null)
                        {
                            var inverse = Quaternion.Inverse(root.rotation);
                            var nowAt = inverse * (held.Reference.position - root.position);
                            var nowTurn = inverse * held.Reference.rotation;
                            fixTurn = held.FallTurn * Quaternion.Inverse(nowTurn);
                            fixAt = held.FallAt - fixTurn * nowAt;
                            inHand += inHandTurn * fixAt;
                            inHandTurn *= fixTurn;
                        }
                        if (held.Switching && root != null) MeasureSwitch(held, root, fixAt, fixTurn);
                        // one kept as it lay (the game still hides it) stays in the hand whatever the body's weight: the game
                        // does not place a hidden actor, so its placement is stale; the hand-back gives it to the game's hiding
                        float weight = RagdollPlacement.WeaponWeight(held.HoldUntilShown, body.Over.Weight);
                        (held.Over.RootPosition, held.Over.RootRotation) = RagdollPlacement.Weapon(moved, gameAt, gameTurn, inHand, inHandTurn, weight);
                        // the checks: the far end as drawn against where the game's placement moved by Δ puts it (the
                        // hand-back hands it to the game's, so this is the jump it will make, whatever the motion)
                        if (director.Measure && root != null && Tip(held) is { } far)
                        {
                            var inWeapon = Quaternion.Inverse(root.rotation) * (far - root.position);
                            var drawnTip = held.Over.RootPosition + held.Over.RootRotation * inWeapon;
                            var (target, targetTurn) = RagdollPlacement.Weapon(moved, gameAt, gameTurn, inHand, inHandTurn, 0);
                            held.TipFromGame = (drawnTip - (target + targetTurn * inWeapon)).magnitude;
                        }
                    }
                    else
                    {
                        held.Over.RootPosition = inHand;
                        held.Over.RootRotation = inHandTurn;
                    }
                    // the weapon was placed before this frame's bones: put it where the hand is now
                    if (root != null) root.SetPositionAndRotation(held.Over.RootPosition, held.Over.RootRotation);
                    // the checks: one kept as it lay (the game hides it) must stay in the hand to the end: its far end as
                    // drawn now against where the hand holds it (the grip and the far end it was taken with)
                    if (director.Measure && held.HoldUntilShown)
                        held.FromHand = Tip(held) is { } kept ? (kept - (hand.position + hand.rotation * held.Tip)).magnitude : -1;
                }
            }
        }

        /// <summary>
        /// The checks, on the first drawing with the game posing the weapon's parts again: how far the far end moved from
        /// where it lay, the grip's correction taken in (what the switch shows), and how far the reference part was from
        /// the pose it lay with (what the correction took).
        /// </summary>
        private static void MeasureSwitch(RagdollWeapon held, Transform root, Vector3 fixAt, Quaternion fixTurn)
        {
            held.Switching = false;
            if (Instance is not { Measure: true } || Tip(held) is not { } far) return;
            var inverse = Quaternion.Inverse(root.rotation);
            held.SwitchMove = (fixAt + fixTurn * (inverse * (far - root.position)) - held.FallTip).magnitude;
            string reference = held.Reference == null ? "no part the game poses: no correction"
                : $"the reference part {(held.FallAt - inverse * (held.Reference.position - root.position)).magnitude:F2} units and "
                  + $"{Quaternion.Angle(held.FallTurn, inverse * held.Reference.rotation):F1}° from the pose it lay with (the grip takes it)";
            Debug.Log($"ffx ragdolls: weapon #{held.Slot} ({held.Model}) at the switch to the game's pose of its parts: its far end moved "
                + $"{held.SwitchMove:F2} from where it lay; {reference}");
        }

        /// <summary>
        /// One of a weapon's parts the game poses, to measure its pose by (<see cref="StateView3D.PosedPart"/>): with a
        /// skeleton, the bone highest in it that has an element the game gives a solid matrix this update; without one,
        /// its first rigid part. Null: none (the switch then corrects nothing, and is measured all the same).
        /// </summary>
        private static Transform? ReferencePart(StateView3D world, Actor weapon) =>
            world.RigView(weapon.Slot)?.PosedPart(weapon) ?? world.PosedPart(weapon);

        // ---- getting up and running back -------------------------------------------------------------------------------

        private void Rise(StateView3D world, GameStateView view, Snapshot s, Actor a, RagdollBody body, float now)
        {
            if (body.Rig is not { } rig) { Release(world, body); return; }
            // lane B488: asleep and swaying, it is woken where it is drawn (from here the way back is stepped as it always was)
            rig.Rouse();
            // the pose it lies in, each bone in its parent's space, about the root where it lies
            for (int i = 0; i < body.Bones.Length; i++)
            {
                var t = body.Bones[i];
                t.GetLocalPositionAndRotation(out body.LiePosition[i], out body.LieRotation[i]);
                body.LieScale[i] = t.localScale;
                body.Drawn[i] = t.position;
            }
            float lowest = float.MaxValue;
            foreach (var p in body.Drawn) lowest = Mathf.Min(lowest, p.y);
            // signed: a body lying a little into the floor starts its rise there (no pop up), and the shift fades as it rises
            body.LieLowest = lowest - body.Floor;
            // where the model's root is now: the bones' local poses were taken about it
            if (world.ActorRoot(a.Slot) is { } now_) { body.LiePoint = now_.position; body.KoTurn = now_.rotation; }
            else body.LiePoint = body.Over.RootPosition;
            rig.Destroy();
            body.Rig = null;
            body.Returning = true;
            var target = GameRootPoint(view, a);
            var way = target - body.LiePoint; way.y = 0;
            body.Way = RagdollReturn.Over(way.magnitude);
            body.ReviveAt = now;
            body.NeededAt = -1;
            body.Hurried = false;
            body.Over.Direct = false;
            body.Over.Weight = 1;
            // from here the game's hiding of the body shows at once (it shows the fighter: the rise waits for that)
            body.Over.KeepShown = false;
            body.Over.HoldOpaque = false;
            body.InView = new KoBodyHold { Held = true };
            // the weapons' parts are the game's to pose again, with the body's: their pose as they lay is kept first, so
            // the grip can take the difference (Weapons) and the switch moves nothing. One the game hides now (with its
            // fighter, while it lay) stays as it lay, drawn, until the game first shows it (Unfreeze): no blink. A weapon
            // still waiting since the fall stays the game's until shown (TakeUp: it then follows the body).
            for (int i = 0; i < body.WeaponCount; i++)
            {
                var held = body.Weapons[i];
                if (held.Slot < 0 || held.Pending || world.OverrideOf((ushort)held.Slot) != held.Over) continue;
                held.Laid = held.Switching = false;
                if (world.ActorRoot((ushort)held.Slot) is { } weaponRoot)
                {
                    var inverse = Quaternion.Inverse(weaponRoot.rotation);
                    if (held.Reference != null)
                    {
                        held.FallAt = inverse * (held.Reference.position - weaponRoot.position);
                        held.FallTurn = inverse * held.Reference.rotation;
                        held.Laid = true;
                    }
                    if (Tip(held) is { } far) held.FallTip = inverse * (far - weaponRoot.position);
                }
                held.TipFromGame = held.FromHand = -1;
                held.Over.Weight = 0;
                held.HoldUntilShown = true;
            }
            Unfreeze(s, body);
            Array.Copy(body.LiePosition, body.Over.Position, body.Bones.Length);
            Array.Copy(body.LieRotation, body.Over.Rotation, body.Bones.Length);
            Array.Copy(body.LieScale, body.Over.Scale, body.Bones.Length);
            LastReviveUpdate = s.Update;
            Debug.Log($"ffx ragdolls: {a.Model}#{a.Slot} revived at update {s.Update}: gets up at {body.LiePoint:F1}, runs {way.magnitude:F1} "
                + $"to {target:F1} in {body.Way.Total:F2} s{(body.Model.HasRun ? $" (the game's own run, {body.Model.RunFrames} updates seen)" : " (no run of it seen yet: hops)")}");
        }

        /// <summary>
        /// On the way back (before the characters are posed): each weapon that lay in the hand and is held as it lay until
        /// the game shows it goes to the game's posing of its parts once the game does, and its hiding becomes the game's.
        /// The switch is measured on this frame's drawing.
        /// </summary>
        private static void Unfreeze(Snapshot s, RagdollBody body)
        {
            for (int i = 0; i < body.WeaponCount; i++)
            {
                var held = body.Weapons[i];
                if (!held.HoldUntilShown || held.Slot < 0) continue;
                if (FindActor(s, (ushort)held.Slot, held.ActorId) is not { } w || !GameStateView.Drawn(w)) continue;
                held.HoldUntilShown = false;
                held.Over.Direct = false;
                held.Over.KeepShown = false;
                held.Over.HoldOpaque = false;
                held.Switching = held.TipKnown;
            }
        }

        /// <summary>Where the game has the character's root this frame (interpolated as the model is placed).</summary>
        private static Vector3 GameRootPoint(GameStateView view, Actor a)
        {
            var p = GameStateView.FieldTransform(a.World).Origin;
            if (view.Previous is { } prev && FindActor(prev, a.Slot, a.Id) is { } before && view.Interpolates(before, a))
                p = Vector3.Lerp(GameStateView.FieldTransform(before.World).Origin, p, view.Cut ? 1 : view.Alpha);
            return p;
        }

        private static Quaternion GameRootTurn(GameStateView view, Actor a)
        {
            var r = GameStateView.FieldTransform(a.World).Rotation;
            if (view.Previous is { } prev && FindActor(prev, a.Slot, a.Id) is { } before && view.Interpolates(before, a))
                r = Quaternion.Slerp(GameStateView.FieldTransform(before.World).Rotation, r, view.Cut ? 1 : view.Alpha);
            return r;
        }

        private void Return(StateView3D world, GameStateView view, Snapshot s, Actor a, RagdollBody body, float now)
        {
            float t = now - body.ReviveAt;
            // the game needs the fighter (its command window, its action, an action on it): what is left goes quickly
            var v = BattleData.Shared.View;
            bool needed = s.Menus.BattleWindow != 0 && s.Menus.BattleCharacter == body.Battler || v.ActingActor == body.Battler
                || v.ActingActor != BattleView.NoActor && body.Battler < 32 && (v.ActingTargets & 1u << body.Battler) != 0;
            if (needed && !body.Hurried)
            {
                body.Hurried = true;
                body.NeededAt = now;
                body.Way.Hurry(t);
                Debug.Log($"ffx ragdolls: battler {body.Battler} needed by the game at update {s.Update} ({t:F2} s into the way back): hurrying");
            }
            if (body.Way.Done(t)) { HandBack(world, s, body, now); return; }
            bool running = body.Model.HasRun;
            float limp = body.Way.LimpWeight(t), run = running ? body.Way.RunWeight(t) : 0, offset = body.Way.Offset(t);
            float weight = limp + (1 - limp) * run;
            float lieShare = weight > 1e-5f ? limp / weight : 1;
            int n = body.Bones.Length;
            if (_position.Length < n) { _position = new Vector3[n]; _rotation = new Quaternion[n]; _scale = new Vector3[n]; }
            float progress = body.Way.Planned(t);
            body.Progress = progress;
            if (run > 0)
            {
                // the run cycle, at the pace the body moves now
                float pace = Vector3.Distance(GameRootPoint(view, a), body.LiePoint) / Mathf.Max(.1f, body.Way.Run);
                float seconds = (progress - body.Way.Rise) * Mathf.Clamp(pace / Mathf.Max(1, body.Model.RunSpeed), .6f, 1.8f);
                body.Model.Run(seconds, _position, _rotation);
            }
            for (int i = 0; i < n; i++)
            {
                var p = run > 0 ? _position[i] : body.LiePosition[i];
                var r = run > 0 ? _rotation[i] : body.LieRotation[i];
                body.Over.Position[i] = Vector3.Lerp(p, body.LiePosition[i], lieShare);
                body.Over.Rotation[i] = Quaternion.Slerp(r, body.LieRotation[i], lieShare);
                body.Over.Scale[i] = body.LieScale[i];
            }
            body.Over.Weight = weight;
            // the root: where it lay, then along the way, facing the way; the game's facing by the end
            var game = GameRootPoint(view, a);
            var gameTurn = GameRootTurn(view, a);
            var place = Vector3.Lerp(game, body.LiePoint, offset);
            var dir = game - body.LiePoint; dir.y = 0;
            var forward = gameTurn * RagdollModel.PartyForward; forward.y = 0;
            var face = dir.sqrMagnitude > 1e-4f && forward.sqrMagnitude > 1e-6f ? Quaternion.FromToRotation(forward.normalized, dir.normalized) * gameTurn : gameTurn;
            Quaternion turn;
            if (progress < body.Way.Rise) turn = Quaternion.Slerp(body.KoTurn, face, RagdollReturn.Smooth(progress / body.Way.Rise));
            else turn = Quaternion.Slerp(gameTurn, face, RagdollReturn.Smooth((1 - (progress - body.Way.Rise) / Mathf.Max(1e-3f, body.Way.Run)) / .34f));
            // no run of it seen yet: a few hops along the way instead
            if (!running && progress > body.Way.Rise)
            {
                float x = Mathf.Clamp01((progress - body.Way.Rise) / Mathf.Max(1e-3f, body.Way.Run));
                place.y += Mathf.Abs(Mathf.Sin(x * Mathf.PI * 4)) * 2.2f * (1 - x);
            }
            body.Over.RootPosition = place;
            body.Over.RootRotation = turn;
            body.Over.Anchor = new Vector3(place.x, game.y, place.z);
        }

        private void HandBack(StateView3D world, Snapshot s, RagdollBody body, float now)
        {
            LastHandBackUpdate = s.Update;
            Returns++;
            // the jump is measured on the next frame: the game's pose against the last frame of the way back
            _handedBones = body.Bones;
            if (_handedDrawn.Length < body.Drawn.Length) _handedDrawn = new Vector3[body.Drawn.Length];
            Array.Copy(body.Drawn, _handedDrawn, body.Drawn.Length);
            _handedStep = body.LastStep;
            // each weapon's far end as drawn last frame (and how far that was from where the game's placement moved by Δ
            // put it): each must land in the game's hand as the body does
            // every held weapon is listed, also one whose far end can't be read (it then has no figure, and fails the check);
            // each that lay in the hand gives its switch figure too. One the game never showed on the way back (kept as it
            // lay) is hidden by the game at the hand-back: it gives instead its far end's distance from the hand on the
            // last frame (it must have stayed in the hand to the end)
            _handedWeapons = 0;
            if (Measure) { SwitchFigures.Clear(); KeptFigures.Clear(); PendingAtHandBack.Clear(); }
            HandBackWeaponCount = 0;
            for (int i = 0; i < body.WeaponCount; i++)
            {
                var held = body.Weapons[i];
                if (held.Slot < 0) continue;
                HandBackWeaponCount++;
                if (held.Pending && Measure) PendingAtHandBack.Append(PendingAtHandBack.Length == 0 ? "" : ", ").Append(held.Model);
                if (!held.HandedBack) continue;
                if (held.HoldUntilShown && !held.Following)
                {
                    if (Measure) KeptFigures.Add((held.Model, world.OverrideOf((ushort)held.Slot) == held.Over ? held.FromHand : -1));
                    continue;
                }
                if (Measure && !held.Following) SwitchFigures.Add((held.Model, held.SwitchMove));
                int k = _handedWeapons++;
                bool ours = world.OverrideOf((ushort)held.Slot) == held.Over;
                var tip = ours ? Tip(held) : null;
                _handedWeaponPart[k] = tip.HasValue ? held.TipPart : null; _handedWeaponLocal[k] = held.TipLocal; _handedWeaponAt[k] = tip ?? default;
                _handedWeaponModel[k] = Measure && held.Following ? held.Model + " (taken on the way back)" : held.Model;
                _handedWeaponFromGame[k] = ours ? held.TipFromGame : -1;
            }
            HandedWeaponCount = _handedWeapons;
            Release(world, body);
            Debug.Log($"ffx ragdolls: battler {body.Battler} handed back to the game's pose at update {s.Update}"
                + (body.Hurried ? $" (the game needed it {(now - body.NeededAt):F2} s before)" : ""));
        }

        private void MeasureHandBack(StateView3D world)
        {
            var bones = _handedBones!;
            _handedBones = null;
            float most = 0;
            for (int i = 0; i < bones.Length; i++) if (bones[i] != null) most = Mathf.Max(most, (bones[i].position - _handedDrawn[i]).magnitude);
            LastHandBack = most;
            LastHandBackMotion = _handedStep;
            // each weapon on its own: its far end's jump, and its distance from the game's placement moved by Δ the frame before
            LastHandBackWeapon = LastHandBackWeaponFromGame = -1;
            LastHandBackWeapons.Clear();
            HandBackFigures.Clear();
            for (int i = 0; i < _handedWeapons; i++)
            {
                float jump = _handedWeaponPart[i] is { } part && part != null ? (part.TransformPoint(_handedWeaponLocal[i]) - _handedWeaponAt[i]).magnitude : -1;
                float fromGame = _handedWeaponFromGame[i];
                LastHandBackWeapon = Mathf.Max(LastHandBackWeapon, jump);
                LastHandBackWeaponFromGame = Mathf.Max(LastHandBackWeaponFromGame, fromGame);
                if (Measure)
                {
                    HandBackFigures.Add((_handedWeaponModel[i], jump, fromGame));
                    LastHandBackWeapons.Append(i == 0 ? "" : "; ").Append(_handedWeaponModel[i]).Append(": jump ").Append(jump.ToString("F2"))
                        .Append(", from the game's placement the frame before ").Append(fromGame.ToString("F2"));
                }
                _handedWeaponPart[i] = null;
            }
            _handedWeapons = 0;
            Debug.Log($"ffx ragdolls: hand-back: the bones moved at most {most:F2} units into the game's pose (the frame before: {_handedStep:F2})"
                + (LastHandBackWeapons.Length > 0 ? $"; weapons' far ends: {LastHandBackWeapons}" : ", no weapon held"));
        }

        /// <summary>
        /// Gives the character (and its weapon) back to the game's pose and drops its rig. With
        /// <paramref name="keepOverrides"/> (a new fall follows at once) the overrides stay for the fall to replace.
        /// </summary>
        private void Release(StateView3D world, RagdollBody body, bool keepOverrides = false)
        {
            body.Rig?.Destroy();
            body.Rig = null;
            if (!keepOverrides) Unhold(world, body);
            _bodies.Remove(body);
        }

        /// <summary>Hands a body's character and weapon back to the game, if they are still this body's.</summary>
        private static void Unhold(StateView3D world, RagdollBody body)
        {
            if (world.OverrideOf(body.Slot) == body.Over) world.SetOverride(body.Slot, null);
            for (int i = 0; i < body.WeaponCount; i++)
            {
                var held = body.Weapons[i];
                if (held.Slot >= 0 && world.OverrideOf((ushort)held.Slot) == held.Over) world.SetOverride((ushort)held.Slot, null);
                held.Clear();
            }
            body.WeaponCount = 0;
        }

        /// <summary>The battle is over (or the setting off): every body back to the game, the physics world emptied.</summary>
        private void Clear(StateView3D world)
        {
            for (int i = _bodies.Count - 1; i >= 0; i--) Release(world, _bodies[i]);
            foreach (var pusher in _pushers.Values) pusher.Rig.Destroy();
            _pushers.Clear();
            _refused.Clear();
            _refusedPushers.Clear();
            _aeons.Clear();
            _waves.Clear();
            _waveTime = 0;
            _floorSet = false;
            _floorLevel = "";
            _justFell = false;
            _pushersAwake = false;
            _onFieldMask = 0;
            _cameInUpdate = 0;
            if (_floor != null) _floor.gameObject.SetActive(false);
            if (_terrainFloor != null) { _terrainFloor.enabled = false; _terrainFloor.sharedMesh = null; }
            if (_terrainMesh != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(_terrainMesh);
                else UnityEngine.Object.DestroyImmediate(_terrainMesh);
                _terrainMesh = null;
            }
            _clock.Reset();
            Debug.Log("ffx ragdolls: every body handed back (the battle ended, or ragdolls switched off)");
            if (RagdollGuard.Verify)
                Debug.Log($"ffx ragdolls: verify: {_verified} steps checked, {RagdollGuard.Reports} bad values, {Refusals} rigs refused");
            _verified = 0;
        }

        // ---- a runner's kick (lane B519) ----------------------------------------------------------------------------------

        /// <summary>
        /// A party member the game runs across the field (the summoner's run to call an aeon, a run in to attack) kicks a
        /// lying body its path passes over this update: along its run with a little lift (<see cref="KoBodyDraw.Kick"/>),
        /// once a pass. Its pusher's capsules alone do not: PhysX does not wake a body asleep on the floor for a
        /// kinematic one. The path is the game's own (its place this update and the last), on the ground.
        /// </summary>
        private void RunKicks(GameStateView view, Snapshot s)
        {
            if (BeforeKoBodyStays || view.Previous is not { } prev || s.GameTime <= prev.GameTime) return;
            float seconds = UpdateSeconds(s, prev);
            foreach (var a in s.Actors)
            {
                if (a.Kind != 0 || !GameStateView.Drawn(a)) continue;
                bool lying = false;
                foreach (var body in _bodies) if (body.Slot == a.Slot) { lying = true; break; }
                if (lying) continue;
                if (FindActor(prev, a.Slot, a.Id) is not { } before || !GameStateView.Drawn(before) || !view.Interpolates(before, a)) continue;
                var from = GameStateView.FieldPoint(before.Position);
                var to = GameStateView.FieldPoint(a.Position);
                var velocity = (to - from) / seconds;
                velocity.y = 0;
                float speed = velocity.magnitude;
                if (speed < RunningSpeed || speed > WarpSpeed) continue;
                foreach (var body in _bodies)
                {
                    if (body.Rig is not { } rig || body.Returning || rig.Broken != null) continue;
                    // where it is drawn: asleep under water it sways away from its physics bodies (lane B488)
                    var hips = rig.Hips(1);
                    if (!KoBodyDraw.PassesNear(from, to, hips, rig.Size * .6f)) continue;
                    var kick = KoBodyDraw.Kick(velocity, (float)(s.GameTime - body.KickedAt));
                    if (kick == Vector3.zero || RagdollGuard.On && !RagdollGuard.Speed(kick, RagdollGuard.MostSpeed)) continue;
                    // lane B488: asleep and swaying, it wakes where it is drawn before the kick
                    rig.Rouse();
                    if (rig.Broken != null) continue;
                    foreach (var part in rig.Parts) part.Body.AddForce(kick, ForceMode.VelocityChange);
                    body.KickedAt = s.GameTime;
                    body.Kicks++;
                    body.Pushes++;
                    body.PushedSpeed = Mathf.Max(body.PushedSpeed, kick.magnitude);
                    Kicks++;
                    Impulses++;
                    LastImpulse = $"a run by {a.Model}";
                    Debug.Log($"ffx ragdolls: push from {hips:F1} (a run by {a.Model}#{a.Slot} at {speed:F0} units/s, update {s.Update}): "
                        + $"{body.Model.Name}#{body.Slot} kicked {kick.magnitude:F1} units/s ({kick.y:F1} up)");
                }
            }
        }

        // ---- the run cycle, from the game ------------------------------------------------------------------------------

        /// <summary>
        /// While someone lies KO'd, a party member the game moves fast across the field (the party leaving for an aeon,
        /// a run in to attack) has its pose kept as its model's run cycle (<see cref="RagdollModel.Record"/>): the
        /// game's own run, for the way back. The KO'd fighter's own run-off for an aeon counts: the game still poses it.
        /// </summary>
        private void WatchRuns(StateView3D world, GameStateView view, Snapshot s)
        {
            if (view.Previous is not { } prev) return;
            foreach (var a in s.Actors)
            {
                if (a.Kind != 0 || !RagdollModel.PartyForwardKnown) continue;
                if (FindActor(prev, a.Slot, a.Id) is not { } before || !view.Interpolates(before, a)) continue;
                var d = GameStateView.FieldPoint(a.Position) - GameStateView.FieldPoint(before.Position); d.y = 0;
                // a stopped clock (a pause) moves nothing: no speed to read
                if (s.GameTime <= prev.GameTime) continue;
                float speed = d.magnitude / UpdateSeconds(s, prev);
                if (speed < RunningSpeed) continue;
                var body = Find(a.Id - 1);
                // the game's pose is decoded only for a model drawn (a KO'd fighter's body is drawn while it lies)
                if (body is { Returning: true } || body == null && !GameStateView.Drawn(a)) continue;
                // a run faces the way it goes (a hop back to the spot after an attack does not)
                var facing = GameStateView.FieldTransform(a.World).Rotation * RagdollModel.PartyForward; facing.y = 0;
                if (Vector3.Dot(facing.normalized, d / d.magnitude) < .6f) continue;
                var model = body?.Model ?? RagdollModels.Of(world, a.Slot, a.Model, _bones, _parents, _elements, _rests);
                if (model == null) continue;
                int n = model.Bones;
                if (_position.Length < n) { _position = new Vector3[n]; _rotation = new Quaternion[n]; _scale = new Vector3[n]; }
                var rig = world.RigView(a.Slot);
                if (rig == null || !rig.GamePose(_position, _rotation, _scale)) continue;
                Animation.RigReadAudit.NoteRagdollRun(rig.Mapped);
                bool had = model.HasRun;
                model.Record(s.Update, s.GameTime, speed, _position, _rotation);
                if (!had && model.HasRun) Debug.Log($"ffx ragdolls: {a.Model}'s run seen at update {s.Update} ({speed:F0} units/s, {model.RunLength:F2} s a cycle)");
            }
        }
    }
}
