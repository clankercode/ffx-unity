#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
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
        /// <summary>The self-check's switch over the setting (null: the setting).</summary>
        internal static bool? Forced;

        private readonly bool? _argument;
        private readonly List<RagdollBody> _bodies = new(4);
        private readonly Dictionary<ushort, Pusher> _pushers = new();
        private readonly List<ushort> _drop = new();
        private readonly RagdollClock _clock = new();
        private readonly List<Transform> _bones = new(160);
        private readonly List<int> _parents = new(160), _elements = new(160);
        private readonly List<Matrix4x4> _rests = new(160);
        private Vector3[] _position = new Vector3[160], _scale = new Vector3[160], _before = new Vector3[32];
        private Quaternion[] _rotation = new Quaternion[160], _beforeTurn = new Quaternion[32];
        private GameObject? _world;
        private BoxCollider? _floor;
        private PhysicsMaterial? _material;
        private bool _floorSet, _pushersAwake, _justFell;
        /// <summary>For the checks: the time of the first two physics steps after the last fall, in ms.</summary>
        public readonly double[] FirstStepMs = new double[2];
        private Vector3 _arenaCentre;
        private float _arenaRadius;
        private long _decoded = -1;
        private struct Aeon { public int State, Seen, Still; public float Low, Highest; }
        private readonly Dictionary<ushort, Aeon> _aeons = new();
        private uint _numbersUpdate;
        // a hand-back just made: the bones as drawn on the frame before, measured against the next frame
        private Transform[]? _handedBones;
        private Vector3[] _handedDrawn = Array.Empty<Vector3>();
        private float _handedStep, _handedWeaponStep = -1;
        private readonly ushort[] _handedWeaponSlot = new ushort[RagdollBody.MostWeapons];
        private readonly Vector3[] _handedWeaponAt = new Vector3[RagdollBody.MostWeapons];
        private int _handedWeapons;
        // the checks' cost of a frame: the two hooks' own time and allocation (not the posing between them)
        private long _frameTicks, _frameBytes, _frameStepTicks, _frameFollowTicks;
        private int _frameSteps;
        private bool _frameWorked, _frameBuilt;

        // ---- for the checks ----
        public int Falls, Returns, Impulses, Rescues, Shoves, Stepped;
        public string LastImpulse = "";
        /// <summary>The hand-back's jump: the most any bone moved between the last frame of the way back and the first of the game's pose.</summary>
        public float LastHandBack = -1;
        /// <summary>The most any bone moved between the two frames before (the motion the jump compares with).</summary>
        public float LastHandBackMotion = -1;
        /// <summary>How far the held weapons' far ends moved at the hand-back (-1: no weapon held).</summary>
        public float LastHandBackWeapon = -1;
        /// <summary>The most a held weapon's far end moved between the two frames before (-1: not measured).</summary>
        public float LastHandBackWeaponMotion = -1;

        /// <summary>
        /// For the checks: the most any of a body's weapons, as drawn, has moved in the frame of the hand that holds it
        /// since the fall (-1: no weapon held, or none of it drawn). The far end of each is measured through the
        /// transforms it is drawn with. Allocates (a skinned mesh's bone list): the checks only.
        /// </summary>
        internal static float WeaponFromHand(StateView3D world, RagdollBody body)
        {
            float most = -1;
            for (int i = 0; i < body.WeaponCount; i++)
            {
                var w = body.Weapons[i];
                if (w.Slot < 0 || !WeaponTip(world, (ushort)w.Slot, out var tip)) continue;
                var hand = body.Bones[w.Bone];
                most = Mathf.Max(most, (Quaternion.Inverse(hand.rotation) * (tip - hand.position) - w.Tip).magnitude);
            }
            return most;
        }

        /// <summary>
        /// For the checks: each weapon's root-to-hand distance in the game's own pose (the frame before the fall) and as
        /// drawn now, and the most they differ (-1: no weapon held).
        /// </summary>
        internal static float WeaponGrips(StateView3D world, RagdollBody body, System.Text.StringBuilder into)
        {
            float most = -1;
            for (int i = 0; i < body.WeaponCount; i++)
            {
                var w = body.Weapons[i];
                if (w.Slot < 0 || world.ActorRoot((ushort)w.Slot) is not { } root) continue;
                float now = (root.position - body.Bones[w.Bone].position).magnitude;
                most = Mathf.Max(most, Mathf.Abs(now - w.GameRootFromHand));
                into.Append(i == 0 ? "" : "; ").Append(w.Model).Append(": the game's pose ").Append(w.GameRootFromHand.ToString("F2"))
                    .Append(", lying ").Append(now.ToString("F2"));
            }
            return most;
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
        /// The weapon's skinned bone farthest from its root, in the world: the blade's tip as drawn (a skinned mesh's
        /// renderer bounds do not follow its bones; the bones are what it is drawn with). False without bones.
        /// </summary>
        private static bool WeaponTip(StateView3D world, ushort slot, out Vector3 tip)
        {
            tip = default;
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
                        if (d > most) { most = d; tip = bone.position; }
                    }
                    continue;
                }
                // a rigid part: the far end of its mesh, through the transform it is drawn with
                var t = part.Renderer.transform;
                var b = part.Mesh.bounds;
                for (int c = 0; c < 8; c++)
                {
                    var corner = t.TransformPoint(new Vector3((c & 1) == 0 ? b.min.x : b.max.x, (c & 2) == 0 ? b.min.y : b.max.y, (c & 4) == 0 ? b.min.z : b.max.z));
                    float d = (corner - root.position).sqrMagnitude;
                    if (d > most) { most = d; tip = corner; }
                }
            }
            return most >= 0;
        }
        public uint LastHandBackUpdate, LastReviveUpdate;
        public double HookMs, HookMsMost, HookStepMs, HookFollowMs, HookMostStepMs;
        public long HookFrames, HookBytes, HookBytesMost, HookSteps, HookMostFrame;
        public int HookMostSteps;
        public bool Measure = GameSettings.Flag("selftest-ragdolls");
        public IReadOnlyList<RagdollBody> Bodies => _bodies;
        public float FloorHeight => _floorSet && _floor != null ? _floor.transform.position.y : float.NaN;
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
        public bool On => !GameSettings.ForceClassic && (Forced ?? _argument ?? UserSettings.Current.Ragdolls);

        private static bool IsKo(Battler b) => b.Dead || b.Index < 32 && (SimulatedKo & 1u << b.Index) != 0;

        // ------------------------------------------------------------------------------------------------------------

        private void MeasuredBefore(StateView3D world, GameStateView view)
        {
            if (!Measure) { Before(world, view); return; }
            long t = System.Diagnostics.Stopwatch.GetTimestamp(), b = GC.GetAllocatedBytesForCurrentThread();
            _frameTicks = _frameBytes = _frameStepTicks = _frameFollowTicks = 0; _frameSteps = 0; _frameWorked = _frameBuilt = false;
            Before(world, view);
            _frameTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t;
            _frameBytes += GC.GetAllocatedBytesForCurrentThread() - b;
        }

        private void MeasuredAfter(StateView3D world, GameStateView view)
        {
            if (!Measure) { After(world, view); return; }
            long t = System.Diagnostics.Stopwatch.GetTimestamp(), b = GC.GetAllocatedBytesForCurrentThread();
            After(world, view);
            _frameTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t;
            _frameBytes += GC.GetAllocatedBytesForCurrentThread() - b;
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
            HookBytes += _frameBytes; HookBytesMost = Math.Max(HookBytesMost, _frameBytes);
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
                if (ko && body == null)
                {
                    if (BattleHudView.ActorOf(s, b.Index) is { Kind: 0 } a && Fall(world, view, s, a, b.Index)) _frameBuilt = true;
                }
                else if (ko && body is { Returning: true })
                {
                    // KO'd again on the way back: limp from where it is drawn. Its overrides stay on until the fall's own
                    // replace them (handing back in between would put the bones the game does not pose back to rest)
                    Release(world, body, keepOverrides: true);
                    if (BattleHudView.ActorOf(s, b.Index) is { Kind: 0 } a && Fall(world, view, s, a, b.Index)) _frameBuilt = true;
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
                if (body.Returning) Return(world, view, s, a, body, now);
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
                WatchRuns(world, view, s);
            }
            // the steps for the game time this update carried; the pushers move from where they were to the game's pose over them
            for (int k = 1; k <= steps; k++)
            {
                long t0 = Measure ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                foreach (var pusher in _pushers.Values) if (pusher.Rig.Awake) pusher.Rig.Follow(k == 1, (float)k / steps);
                Bounds();
                long t1 = Measure ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                Physics.Simulate(RagdollClock.Step);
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

        /// <summary>The game time of the moment drawn this frame, in seconds (one update behind the newest).</summary>
        private static float DrawnTime(Snapshot s, GameStateView view) =>
            view.Previous is { } prev && !view.Cut ? (float)(prev.GameTime + (s.GameTime - prev.GameTime) * view.Alpha) : (float)s.GameTime;

        /// <summary>
        /// The game seconds between the last two snapshots: what a move between them took (an update carries one tick
        /// or several; 1/30 s when the clock stood still, a pause, so a speed is never infinite).
        /// </summary>
        private static float UpdateSeconds(Snapshot s, Snapshot prev) => Mathf.Max(1f / 30, (float)(s.GameTime - prev.GameTime));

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
            var model = RagdollModels.Of(world, a.Slot, a.Model, _bones, _parents, _elements, _rests);
            if (model?.Plan is not { } plan || world.ActorRoot(a.Slot) is not { } root) return false;
            // a fighter that is not drawn (off the field for an aeon) has no pose to fall from: it falls once shown
            if (!root.gameObject.activeInHierarchy) return false;
            if (_bodies.Count == 0) { _clock.Reset(); _clock.Advance(s.GameTime); }
            EnsureWorld(s, a);
            var body = new RagdollBody
            {
                Slot = a.Slot, ActorId = a.Id, Battler = battler, Model = model, KoUpdate = s.Update,
                Bones = _bones.ToArray(), Parents = _parents.ToArray(), Elements = _elements.ToArray(),
                Floor = FloorHeight,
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
            var rig = new RagdollRig(plan, body.Bones, _world!.transform, false, BodyMass, _material);
            body.Rig = rig;
            // what the body was doing (the game's own motion of its root), and a stagger away from the fiends
            var velocity = Vector3.zero;
            if (view.Previous is { } prev && FindActor(prev, a.Slot, a.Id) is { } before && view.Interpolates(before, a))
                velocity = (GameStateView.FieldPoint(a.Position) - GameStateView.FieldPoint(before.Position)) / UpdateSeconds(s, prev);
            var away = AwayFromFiends(s, a);
            if (away.sqrMagnitude > 1e-6f) velocity += away * (.8f * rig.Size) + Vector3.up * (.35f * rig.Size);
            if (_before.Length < plan.Bodies.Length) { _before = new Vector3[plan.Bodies.Length]; _beforeTurn = new Quaternion[plan.Bodies.Length]; }
            rig.Sample(_before, _beforeTurn);
            // the velocity as a place a moment before (the pose's own turning is not known: none is given)
            const float moment = 1f / 30;
            for (int i = 0; i < plan.Bodies.Length; i++) _before[i] -= velocity * moment;
            rig.Pose(_before, _beforeTurn, moment, 3f * rig.Size);
            Physics.SyncTransforms();
            body.Over.RootPosition = new Vector3(root.position.x, body.Floor, root.position.z);
            body.Over.RootRotation = body.KoTurn;
            body.Over.Anchor = body.Over.RootPosition;
            if (!world.SetOverride(a.Slot, body.Over)) { rig.Destroy(); return false; }
            Hold(s, a, body, world);
            _bodies.Add(body);
            _justFell = true;
            Falls++;
            if (_pushers.TryGetValue(a.Slot, out var own)) own.Rig.Reach(false);
            Debug.Log($"ffx ragdolls: {a.Model}#{a.Slot} (battler {battler}) falls at update {s.Update}: {plan.Bodies.Length} bodies, size {rig.Size:F1}, "
                + $"floor {body.Floor:F2}, from {root.position:F1}{(body.WeaponCount > 0 ? $", holding {WeaponNames(body)}" : "")}"
                + $"{((SimulatedKo & 1u << battler) != 0 ? " (a drawing-only KO of the self-check; the game's fighter is not KO'd)" : "")}");
            return true;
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

        /// <summary>The physics world of a battle: the floor at the party's feet, the arena around the fighters.</summary>
        private void EnsureWorld(Snapshot s, Actor fallen)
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
                _floor.size = new Vector3(4000, 40, 4000);
                _floor.center = new Vector3(0, -20, 0);
                _floor.sharedMaterial = _material;
            }
            if (_floorSet) return;
            _floorSet = true;
            _floor!.gameObject.SetActive(true);
            // the floor: the party's feet (the game's root is at the feet); the arena: around every fighter shown
            float y = 0; int feet = 0;
            Vector3 sum = Vector3.zero; int count = 0;
            foreach (var a in s.Actors)
            {
                if (a.Kind > 1 || !GameStateView.Drawn(a) && a != fallen) continue;
                var p = GameStateView.FieldPoint(a.Position);
                if (a.Kind == 0) { y += p.y; feet++; }
                sum += p; count++;
            }
            _floor.transform.position = new Vector3(0, feet > 0 ? y / feet : GameStateView.FieldPoint(fallen.Position).y, 0);
            _arenaCentre = count > 0 ? sum / count : GameStateView.FieldPoint(fallen.Position);
            _arenaCentre.y = _floor.transform.position.y;
            float most = 0;
            foreach (var a in s.Actors)
            {
                if (a.Kind > 1 || !GameStateView.Drawn(a) && a != fallen) continue;
                var d = GameStateView.FieldPoint(a.Position) - _arenaCentre; d.y = 0;
                most = Mathf.Max(most, d.magnitude);
            }
            _arenaRadius = Mathf.Max(most + 25f, 60f);
            Physics.SyncTransforms();
            Debug.Log($"ffx ragdolls: floor at {_floor.transform.position.y:F2}, arena {_arenaCentre:F1} radius {_arenaRadius:F1}");
        }

        // ---- the forces ---------------------------------------------------------------------------------------------

        /// <summary>Keeps the bodies in the arena and out of the sky; puts one that fell through the floor back on it.</summary>
        private void Bounds()
        {
            foreach (var body in _bodies)
            {
                if (body.Rig is not { } rig || body.Returning) continue;
                var hips = rig.Parts[0].Body.position;
                var out_ = hips - _arenaCentre; out_.y = 0;
                float d = out_.magnitude;
                float floor = body.Floor;
                if (hips.y < floor - .25f * rig.Size)
                {
                    // never sunk through: lifted back, still
                    float lift = floor + .15f * rig.Size - hips.y;
                    foreach (var part in rig.Parts) { part.Body.position += Vector3.up * lift; part.Body.linearVelocity = Vector3.zero; part.Body.angularVelocity = Vector3.zero; }
                    Rescues++;
                    continue;
                }
                var pull = Vector3.zero;
                if (d > _arenaRadius) pull += -out_ / d * ((d - _arenaRadius) * 40f);
                if (hips.y > floor + 1.6f * rig.Size) pull += Vector3.down * Gravity;
                if (pull == Vector3.zero) continue;
                foreach (var part in rig.Parts)
                {
                    float outward = d > _arenaRadius ? Vector3.Dot(part.Body.linearVelocity, out_ / d) : 0;
                    part.Body.AddForce(pull - (outward > 0 ? out_ / d * (outward * 6f) : Vector3.zero), ForceMode.Acceleration);
                }
            }
        }

        /// <summary>
        /// An aeon's arrival (when it first comes to rest, on the ground or hovering) and big hits (new damage numbers of
        /// 1000 and more, or any of an aeon's) push the bodies near them outward.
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
                    float size = StateView3D.RootScale(a.World).y * 30f;
                    Blast(new Vector3(p.x, FloorHeight, p.z), size * 2.2f, 1.2f * UnitsPerMetre + size * .15f, $"the aeon {a.Model} lands (its body {low:F1} above the floor)");
                }
                _aeons[a.Slot] = aeon;
            }
            // an aeon gone (dismissed, or KO'd and gone): the next one arrives anew
            _drop.Clear();
            foreach (var slot in _aeons.Keys) if (FindSlot(s, slot) is not { Kind: 3 }) _drop.Add(slot);
            foreach (var slot in _drop) _aeons.Remove(slot);
            // new damage numbers: in the newest snapshot, not in the one before
            if (view.Previous is not { } prev || s.Update == _numbersUpdate) return;
            _numbersUpdate = s.Update;
            int acting = BattleData.Shared.View.ActingActor;
            bool aeonActs = acting != BattleView.NoActor && BattleHudView.ActorOf(s, acting) is { Kind: 3 };
            foreach (var n in s.Effects.Numbers)
            {
                if (n.Age > 3 || n.Colour == 1) continue;
                bool seen = false;
                foreach (var o in prev.Effects.Numbers) if (o.Battler == n.Battler && o.Value == n.Value && o.Word == n.Word) { seen = true; break; }
                if (seen || !aeonActs && n.Value < 1000) continue;
                if (BattleHudView.ActorOf(s, n.Battler) is not { } target) continue;
                float speed = Mathf.Clamp(Mathf.Log10(Mathf.Max(10, n.Value)) * .45f, .6f, 2.2f) * UnitsPerMetre;
                Blast(GameStateView.FieldPoint(target.Position), 90f, speed, $"a hit of {n.Value} on battler {n.Battler}");
            }
        }

        /// <summary>Pushes the bodies within <paramref name="reach"/> of <paramref name="at"/> outward and a little up.</summary>
        internal void Blast(Vector3 at, float reach, float speed, string why)
        {
            bool any = false;
            foreach (var body in _bodies)
            {
                if (body.Rig is not { } rig || body.Returning) continue;
                var d = rig.Parts[0].Body.position - at; d.y = 0;
                float distance = d.magnitude;
                if (distance > reach) continue;
                var dir = distance > 1e-3f ? d / distance : Vector3.forward;
                float falloff = 1 - .6f * distance / reach;
                var kick = (dir + Vector3.up * .55f).normalized * (speed * falloff);
                foreach (var part in rig.Parts) part.Body.AddForce(kick, ForceMode.VelocityChange);
                // a tumble: the trunk spins about the axis across the push, and the joints carry the rest along
                rig.Parts[0].Body.AddTorque(Vector3.Cross(Vector3.up, dir) * (5f * falloff), ForceMode.VelocityChange);
                body.Pushes++;
                body.PushedSpeed = Mathf.Max(body.PushedSpeed, kick.magnitude);
                any = true;
            }
            if (!any) return;
            Impulses++;
            LastImpulse = why;
            Debug.Log($"ffx ragdolls: push from {at:F1} ({why}), reach {reach:F0}, speed {speed:F0}");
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
                if (near && pusher == null && !built)
                {
                    var model = RagdollModels.Of(world, a.Slot, a.Model, _bones, _parents, _elements, _rests);
                    if (model?.Plan is { } plan)
                    {
                        pusher = new RagdollRig(plan, _bones, _world!.transform, true, BodyMass);
                        _pushers[a.Slot] = new Pusher(pusher, a.Id, a.Model);
                        built = true;
                    }
                }
                if (pusher == null) continue;
                // a character that warped (or a cut) is put where it is, not swept across the field into a body
                if (near && pusher.Awake && (view.Cut || view.Previous is not { } prev || FindActor(prev, a.Slot, a.Id) is not { } before
                    || !view.Interpolates(before, a) || (GameStateView.FieldPoint(a.Position) - GameStateView.FieldPoint(before.Position)).sqrMagnitude > 20f * 20f))
                    pusher.Reach(false);
                pusher.Reach(near);
            }
            if (built) Physics.SyncTransforms();
            return built;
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
                var d = rig.Parts[0].Body.position - p; d.y = 0;
                if (d.sqrMagnitude < reach * reach) return true;
            }
            return false;
        }

        // ---- weapons --------------------------------------------------------------------------------------------------

        /// <summary>
        /// The fighter's weapons (actors of their own, each bound to one of its elements: a fighter can have more than
        /// one) stay in the hand the body has. Every actor bound to the fighter is held; one the game hides at the fall
        /// is not kept drawn (the game shows it again when it will, in the hand).
        /// </summary>
        private static void Hold(Snapshot s, Actor a, RagdollBody body, StateView3D world)
        {
            body.WeaponCount = 0;
            if (Instance is { Measure: true }) LogNearHand(s, a, body, world);
            // bound to the fighter, or to a weapon it holds (a weapon can carry another); a few passes, so the order of
            // the actors does not matter. A carried weapon is held in the same hand as its carrier.
            for (int pass = 0; pass < RagdollBody.MostWeapons; pass++)
            {
            foreach (var w in s.Actors)
            {
                if (w.Kind != 4 || body.WeaponCount == RagdollBody.MostWeapons || Holds(body, w.Slot)) continue;
                if (world.ActorRoot(w.Slot) is not { } weaponRoot) continue;
                int bone;
                if (w.Parent == a.Slot)
                {
                    bone = Array.IndexOf(body.Elements, (int)w.ParentBone);
                    // an element the model's skeleton does not drive (Tidus's blade, element 50): the driven bone
                    // nearest the weapon as the game drew it carries it, at the same place
                    if (bone < 0) bone = NearestBone(body, weaponRoot.position);
                }
                else if (HeldOn(body, w.Parent) is { } carrier) bone = carrier.Bone;
                else continue;
                if (bone < 0) continue;
                var held = body.Weapons[body.WeaponCount];
                // as drawn last frame: the weapon's root in the hand's frame, rotations and world units only
                var hand = body.Bones[bone];
                var handTurn = Quaternion.Inverse(hand.rotation);
                held.GripAt = handTurn * (weaponRoot.position - hand.position);
                held.GripTurn = handTurn * weaponRoot.rotation;
                held.Over.RootPosition = weaponRoot.position; held.Over.RootRotation = weaponRoot.rotation;
                // a weapon the game hides stays the game's to show: kept drawn only if it was shown at the fall
                held.Over.Direct = true;
                held.Over.KeepShown = weaponRoot.gameObject.activeInHierarchy;
                if (!world.SetOverride(w.Slot, held.Over)) continue;
                held.Slot = w.Slot; held.ActorId = w.Id; held.Bone = bone; held.Model = w.Model;
                held.Reference = ReferencePart(world, w.Slot);
                held.Laid = held.Switching = held.TipKnown = false;
                held.GameRootFromHand = (weaponRoot.position - hand.position).magnitude;
                held.Tip = WeaponTip(world, w.Slot, out var tip) ? handTurn * (tip - hand.position) : Vector3.zero;
                body.WeaponCount++;
                int skinned = 0, rigid = 0;
                if (world.ActorModel(w.Slot) is { } drawn) foreach (var part in drawn.Parts) { if (part.Renderer is SkinnedMeshRenderer) skinned++; else rigid++; }
                Debug.Log($"ffx ragdolls: weapon #{w.Slot} ({w.Model}, {(weaponRoot.gameObject.activeInHierarchy ? "shown" : "not shown")}) bound to slot {w.Parent} "
                    + $"element {w.ParentBone}: {skinned} skinned and {rigid} rigid part(s); its root {(weaponRoot.position - hand.position).magnitude:F1} from the hand, "
                    + $"its far end {held.Tip.magnitude:F1}");
            }
            }
            if (Instance is { Measure: true })
                foreach (var w in s.Actors)
                    if (w.Kind == 4 && !Holds(body, w.Slot))
                        Debug.Log($"ffx ragdolls: weapon #{w.Slot} ({w.Model}) not held: bound to slot {w.Parent} element {w.ParentBone}"
                            + (w.Parent == a.Slot ? $" (the fighter's, an element its skeleton {(Array.IndexOf(body.Elements, (int)w.ParentBone) < 0 ? "does not drive" : "drives")})" : ""));
        }

        private static bool Holds(RagdollBody body, int slot) => HeldOn(body, slot) != null;

        /// <summary>The driven bone nearest <paramref name="at"/> (-1: none).</summary>
        private static int NearestBone(RagdollBody body, Vector3 at)
        {
            int best = -1; float least = float.MaxValue;
            for (int i = 0; i < body.Bones.Length; i++)
            {
                float d = (body.Bones[i].position - at).sqrMagnitude;
                if (d < least) { least = d; best = i; }
            }
            return best;
        }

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
            var hands = new List<Vector3>();
            foreach (var w in s.Actors)
            {
                if (w.Kind != 4 || w.Parent != a.Slot) continue;
                int bone = Array.IndexOf(body.Elements, (int)w.ParentBone);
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
                Vector3 deltaAt = default; Quaternion deltaTurn = Quaternion.identity;
                if (body.Returning && world.ActorRoot(body.Slot) is { } bodyRoot && FindActor(s, body.Slot, body.ActorId) is { } a)
                {
                    // Δ: where the body is drawn against where the game has it (the drawn root includes the rise's lift)
                    deltaTurn = bodyRoot.rotation * Quaternion.Inverse(GameRootTurn(view, a));
                    deltaAt = bodyRoot.position - deltaTurn * GameRootPoint(view, a);
                    delta = true;
                }
                for (int i = 0; i < body.WeaponCount; i++)
                {
                    var held = body.Weapons[i];
                    if (held.Slot < 0) continue;
                    if (world.OverrideOf((ushort)held.Slot) != held.Over) { held.Slot = -1; continue; }
                    var hand = body.Bones[held.Bone];
                    var inHand = hand.position + hand.rotation * held.GripAt;
                    var inHandTurn = hand.rotation * held.GripTurn;
                    var root = world.ActorRoot((ushort)held.Slot);
                    if (delta && FindActor(s, (ushort)held.Slot, held.ActorId) is { } w)
                    {
                        // the game's placement of the weapon this frame (interpolated as the characters are placed), moved by Δ
                        var target = deltaAt + deltaTurn * GameRootPoint(view, w);
                        var targetTurn = deltaTurn * GameRootTurn(view, w);
                        if (held.Laid && held.Reference != null && root != null)
                        {
                            // in the hand: the parts as the game poses them now, turned back into the pose they lay in
                            // (the reference part stays where it lay in the hand; the body's weight blends that into the
                            // game's placement). The parts are the root's children: their pose in its frame is the game's.
                            var inverse = Quaternion.Inverse(root.rotation);
                            var nowAt = inverse * (held.Reference.position - root.position);
                            var nowTurn = inverse * held.Reference.rotation;
                            var fixTurn = held.FallTurn * Quaternion.Inverse(nowTurn);
                            var fixAt = held.FallAt - fixTurn * nowAt;
                            if (held.Switching) MeasureSwitch(world, held, root, fixAt, fixTurn);
                            inHand += inHandTurn * fixAt;
                            inHandTurn *= fixTurn;
                        }
                        float weight = body.Over.Weight;
                        held.Over.RootPosition = Vector3.Lerp(target, inHand, weight);
                        held.Over.RootRotation = Quaternion.Slerp(targetTurn, inHandTurn, weight);
                    }
                    else
                    {
                        held.Over.RootPosition = inHand;
                        held.Over.RootRotation = inHandTurn;
                    }
                    // the weapon was placed before this frame's bones: put it where the hand is now
                    if (root != null) root.SetPositionAndRotation(held.Over.RootPosition, held.Over.RootRotation);
                }
                if (director.Measure && body.Returning) director.WeaponSteps(world, body);
            }
        }

        /// <summary>
        /// The checks, on the first drawing with the game posing the weapon's parts again: how far the reference part is
        /// from the pose it lay with (the grip takes that), and how far the far end still is once it does (the parts'
        /// pose against each other: what the switch moves).
        /// </summary>
        private static void MeasureSwitch(StateView3D world, RagdollWeapon held, Transform root, Vector3 fixAt, Quaternion fixTurn)
        {
            held.Switching = false;
            if (Instance is not { Measure: true } || held.Reference == null) return;
            var inverse = Quaternion.Inverse(root.rotation);
            var nowAt = inverse * (held.Reference.position - root.position);
            var nowTurn = inverse * held.Reference.rotation;
            string tip = "";
            if (WeaponTip(world, (ushort)held.Slot, out var far))
                tip = $"; its far end {(fixAt + fixTurn * (inverse * (far - root.position)) - held.FallTip).magnitude:F2} from where it lay, the reference part held";
            Debug.Log($"ffx ragdolls: weapon #{held.Slot} ({held.Model}) at the switch to the game's pose of its parts: the reference part "
                + $"{(held.FallAt - nowAt).magnitude:F2} units and {Quaternion.Angle(held.FallTurn, nowTurn):F1}° from the pose it lay with (the grip takes it){tip}");
        }

        /// <summary>The checks: how far each held weapon's far end moved since the frame before, on the way back.</summary>
        private void WeaponSteps(StateView3D world, RagdollBody body)
        {
            float most = -1;
            for (int i = 0; i < body.WeaponCount; i++)
            {
                var held = body.Weapons[i];
                if (held.Slot < 0 || !WeaponTip(world, (ushort)held.Slot, out var tip)) { held.TipKnown = false; continue; }
                if (held.TipKnown) most = Mathf.Max(most, (tip - held.TipDrawn).magnitude);
                held.TipDrawn = tip; held.TipKnown = true;
            }
            body.LastWeaponStep = most;
        }

        /// <summary>One of a weapon's parts to measure its pose by: its first rigid part, or its first skinned part's first bone.</summary>
        private static Transform? ReferencePart(StateView3D world, ushort slot)
        {
            if (world.ActorModel(slot) is not { } drawn) return null;
            foreach (var part in drawn.Parts)
            {
                if (part.Renderer is SkinnedMeshRenderer skin) { foreach (var bone in skin.bones) if (bone != null) return bone; continue; }
                return part.Renderer.transform;
            }
            return null;
        }

        // ---- getting up and running back -------------------------------------------------------------------------------

        private void Rise(StateView3D world, GameStateView view, Snapshot s, Actor a, RagdollBody body, float now)
        {
            if (body.Rig is not { } rig) { Release(world, body); return; }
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
            // the weapons' parts are the game's to pose again, with the body's: their pose as they lay is kept first, so
            // the grip can take the difference on the next drawing (Weapons) and the switch moves nothing
            for (int i = 0; i < body.WeaponCount; i++)
            {
                var held = body.Weapons[i];
                if (held.Slot < 0 || world.OverrideOf((ushort)held.Slot) != held.Over) continue;
                held.Laid = false;
                if (held.Reference != null && world.ActorRoot((ushort)held.Slot) is { } weaponRoot)
                {
                    var inverse = Quaternion.Inverse(weaponRoot.rotation);
                    held.FallAt = inverse * (held.Reference.position - weaponRoot.position);
                    held.FallTurn = inverse * held.Reference.rotation;
                    held.FallTip = WeaponTip(world, (ushort)held.Slot, out var far) ? inverse * (far - weaponRoot.position) : held.FallAt;
                    held.Laid = true;
                    held.Switching = true;
                }
                held.TipKnown = false;
                held.Over.Direct = false;
                held.Over.Weight = 0;
            }
            body.LastWeaponStep = -1;
            Array.Copy(body.LiePosition, body.Over.Position, body.Bones.Length);
            Array.Copy(body.LieRotation, body.Over.Rotation, body.Bones.Length);
            Array.Copy(body.LieScale, body.Over.Scale, body.Bones.Length);
            LastReviveUpdate = s.Update;
            Debug.Log($"ffx ragdolls: {a.Model}#{a.Slot} revived at update {s.Update}: gets up at {body.LiePoint:F1}, runs {way.magnitude:F1} "
                + $"to {target:F1} in {body.Way.Total:F2} s{(body.Model.HasRun ? $" (the game's own run, {body.Model.RunFrames} updates seen)" : " (no run of it seen yet: hops)")}");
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
            _handedWeaponStep = body.LastWeaponStep;
            // the weapons' far ends as drawn last frame: they must land in the game's hand as the body does
            _handedWeapons = 0;
            for (int i = 0; i < body.WeaponCount; i++)
            {
                var held = body.Weapons[i];
                if (held.Slot < 0 || world.OverrideOf((ushort)held.Slot) != held.Over || !WeaponTip(world, (ushort)held.Slot, out var tip)) continue;
                _handedWeaponSlot[_handedWeapons] = (ushort)held.Slot; _handedWeaponAt[_handedWeapons] = tip; _handedWeapons++;
            }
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
            LastHandBackWeaponMotion = _handedWeaponStep;
            LastHandBackWeapon = -1;
            for (int i = 0; i < _handedWeapons; i++)
                if (WeaponTip(world, _handedWeaponSlot[i], out var tip))
                    LastHandBackWeapon = Mathf.Max(LastHandBackWeapon, (tip - _handedWeaponAt[i]).magnitude);
            _handedWeapons = 0;
            Debug.Log($"ffx ragdolls: hand-back: the bones moved at most {most:F2} units into the game's pose (the frame before: {_handedStep:F2})"
                + (LastHandBackWeapon >= 0 ? $", the weapons' far ends {LastHandBackWeapon:F2} (the frame before: {_handedWeaponStep:F2})" : ", no weapon held"));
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
                held.Slot = -1;
            }
            body.WeaponCount = 0;
        }

        /// <summary>The battle is over (or the setting off): every body back to the game, the physics world emptied.</summary>
        private void Clear(StateView3D world)
        {
            for (int i = _bodies.Count - 1; i >= 0; i--) Release(world, _bodies[i]);
            foreach (var pusher in _pushers.Values) pusher.Rig.Destroy();
            _pushers.Clear();
            _aeons.Clear();
            _floorSet = false;
            if (_floor != null) _floor.gameObject.SetActive(false);
            _clock.Reset();
            Debug.Log("ffx ragdolls: every body handed back (the battle ended, or ragdolls switched off)");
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
                if (!world.GamePose(a.Slot, _position, _rotation, _scale)) continue;
                bool had = model.HasRun;
                model.Record(s.Update, s.GameTime, speed, _position, _rotation);
                if (!had && model.HasRun) Debug.Log($"ffx ragdolls: {a.Model}'s run seen at update {s.Update} ({speed:F0} units/s, {model.RunLength:F2} s a cycle)");
            }
        }
    }
}
