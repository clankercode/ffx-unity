// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/GameStateView.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: snapshot ABI, Unity math and Unity render space.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Gd;
using FFXU.Interop;
using UnityEngine;
using System.Diagnostics;

namespace FFXU.Runtime
{

/// <summary>
/// The game's state as Unity draws it this frame: the newest two snapshots
/// (the game runs 30 updates a second) and their interpolation at Unity's
/// frame rate, in Unity space. Rendering runs one update behind the game.
///
/// Spaces (ffx-rust's docs/state-api.md): the game's field space has y down;
/// its render space negates x and y, which is right-handed with y up and the
/// camera looking along -z, as Godot. A field point (x, y, z) is
/// (x, -y, z) * <see cref="Scale"/> here.
/// </summary>
public sealed class GameStateView
{
    /// <summary>Unity units per field unit (to be settled with the classic maps in G2).</summary>
    public const float Scale = 1.0f;

    public Snapshot? Previous { get; private set; }
    public Snapshot? Current { get; private set; }

    /// <summary>Where between Previous (0) and Current (1) this frame is.</summary>
    public float Alpha { get; private set; }

    /// <summary>
    /// Snapshots decoded so far: what a view's cache of a snapshot compares (the objects are
    /// reused, <see cref="Release"/>; a reference can come back holding a newer update).
    /// </summary>
    public long Decoded { get; private set; }

    /// <summary>The last decode error, if any.</summary>
    public string Error { get; private set; } = "";

    /// <summary>
    /// The newest update is a cut (a new map, or the camera jumped): it is drawn as
    /// the game has it, nothing interpolated into it. The thresholds are the ones
    /// the user's tested frame-rate mod for FFX.exe uses (ffx-mods' fps-unlock):
    /// a camera move over 100 units, a turn over 45 degrees, a field of view
    /// changed by more than 25 %.
    /// </summary>
    public bool Cut { get; private set; }

    /// <summary>Cuts seen so far.</summary>
    public long Cuts { get; private set; }

    /// <summary>A character's warp: a move over 50 units or a turn over 120 degrees in one update.</summary>
    public const float WarpDistance = 50f, WarpDegrees = 120f;

    private const float CutDistance = 100f, CutDegrees = 45f, CutFov = 0.25f;

    private long _update = -1;

    /// <summary>
    /// For the picture checks: the views keep drawing the snapshot pair and moment they have (the
    /// game runs on underneath), so pictures taken a few frames apart show the same moment (the S.S.
    /// Liki's sway, the characters' steps).
    /// </summary>
    public static bool Frozen { get; set; }

    /// <summary>
    /// The sweep's regression pictures (R8, <c>--hold-shot</c>): held at the current snapshot itself
    /// (no interpolation towards it), so two runs held at the same update draw the same moment.
    /// </summary>
    public void HoldAtCurrent()
    {
        Frozen = true;
        Alpha = 1f;
    }

    /// <summary>Takes the newest snapshots from the game (decodes only when they changed).</summary>
    public void Refresh(FfxGame game)
    {
        if (Frozen && Current != null) return;
        long update = game.SnapshotUpdate;
        if (update < 0) return;
        if (update != _update)
        {
            var pair = game.SnapshotsHeld(ref _prevBytes, ref _curBytes, Current?.Update ?? -1L);
            _arrived = Stopwatch.GetTimestamp() - (long)(pair.Age * Stopwatch.Frequency);
            _interval = Math.Max(pair.Interval, 1e-3);
            if (pair.CurrentLength == 0) return;
            var old = Current;
            var oldPrev = Previous;
            Snapshot? next = Spare(), previous = null;
            try
            {
                next = StateApi.Decode(_curBytes.AsSpan(0, pair.CurrentLength), next);
                if (old != null && pair.PreviousUpdate == old.Update) previous = old;
                else if (pair.PreviousLength > 0)
                {
                    previous = Spare();
                    previous = StateApi.Decode(_prevBytes.AsSpan(0, pair.PreviousLength), previous);
                }
                Current = next;
                Previous = previous ?? next;
                Release(old);
                Release(oldPrev);
                _pairedFor = null;
                _update = next.Update;
                Decoded++;
                Error = "";
                // 1 at 1× and below even where the host folds ticks (Baaj: 2 an update at 1×): 1× as before B27
                Span = FixedLimits || !Effects.UpdateCursor.Steps(Effects.RunningSpeedNow.Of(game)) ? 1 : TicksBetween(Previous, Current);
                Cut = IsCut(Previous, Current, Span);
                if (Cut) Cuts++;
            }
            catch (FormatException e)
            {
                Release(next);
                Release(previous);
                Error = e.Message;
                _update = update;
            }
        }
        if (ClipAlpha is float clip) { Alpha = Math.Clamp(clip, 0f, 1f); return; }
        var age = (double)(Stopwatch.GetTimestamp() - _arrived) / Stopwatch.Frequency;
        Alpha = (float)Math.Clamp(age / _interval, 0.0, 1.0);
    }

    /// <summary>
    /// Lane B588 (showcase capture): while set, the moment between the two snapshots comes from the clip's own clock (the
    /// game parked and stepped an update at a time, one video frame each 1/60 s), not from the time the newest arrived.
    /// Null: the real clock, as always.
    /// </summary>
    internal static float? ClipAlpha { get; set; }

    /// <summary>The encoded snapshots copied out of the extension (kept: ~49 KiB at Besaid an update otherwise).</summary>
    private byte[] _curBytes = Array.Empty<byte>(), _prevBytes = Array.Empty<byte>();

    private long _arrived;
    private double _interval = 1.0 / 30;

    /// <summary>
    /// Snapshots no longer Current or Previous, decoded into again (their objects, lists and
    /// arrays reused: a decode then allocates next to nothing, where a fresh one made ~250 KiB of
    /// garbage at Besaid, an object and a matrix per bone). The views keep last frame's Current
    /// and Previous (and objects of theirs, compared by reference) until they see the new ones;
    /// those two are never decoded into.
    /// </summary>
    private readonly List<Snapshot> _spares = new();

    private Snapshot? Spare()
    {
        if (_spares.Count == 0)
            return null;
        var s = _spares[^1];
        _spares.RemoveAt(_spares.Count - 1);
        return s;
    }

    private void Release(Snapshot? s)
    {
        if (s != null && !ReferenceEquals(s, Current) && !ReferenceEquals(s, Previous) && !_spares.Contains(s))
            _spares.Add(s);
    }

    /// <summary>
    /// Lane B27: the game ticks (30 a game second) between Previous and Current, 1 to <see cref="MostTicks"/>. Above
    /// 1× one update runs several of the game's ticks (<c>Sg_FrameSync</c> turns up to 0.3 s into ticks), and
    /// everything moves that much further in it: the camera's turn and field-of-view limits and the characters' and
    /// objects' warp limits, made for one tick, are this many times larger. The camera's distance limit is not: a
    /// camera cut is a jump of 146-160 units (save 7's battle) and the camera moves a few units an update even at ×4,
    /// so 100 still tells them apart. Always 1 at 1× and below, so nothing changes there.
    /// </summary>
    public float Span { get; private set; } = 1;

    /// <summary>Lane B27: <c>--fixed-cut-limits</c> keeps the one-tick limits at every speed (the old way, for the before clip).</summary>
    internal static bool FixedLimits = GameSettings.Flag("fixed-cut-limits");

    /// <summary><c>Sg_FrameSync</c>'s cap: 0.3 s of game time, 9 ticks.</summary>
    public const float MostTicks = 9;

    /// <summary>The game ticks between two snapshots, from their game clocks (1 when unknown).</summary>
    internal static float TicksBetween(Snapshot? p, Snapshot? c)
    {
        if (p == null || c == null || ReferenceEquals(p, c)) return 1;
        double ticks = (c.GameTime - p.GameTime) * 30.0;
        // the clock between two updates is about a whole number of ticks; a little over one is still one
        return ticks > 1.5 ? (float)Math.Min(Math.Round(ticks), MostTicks) : 1;
    }

    internal static bool IsCut(Snapshot? p, Snapshot? c, float span = 1)
    {
        if (p == null || c == null || ReferenceEquals(p, c))
            return false;
        // not World.Battle (review B169): the game's battle status turns on while the field level is still drawn
        // (reading the battle), so a flip alone is no cut; the battle map's level change is the cut
        if (p.World.Map != c.World.Map || p.World.Level != c.World.Level)
            return true;
        if (!p.Camera.Valid || !c.Camera.Valid)
            return false;
        var a = CameraTransform(p.Camera.World);
        var b = CameraTransform(c.Camera.World);
        // not scaled by span: a real cut moves the camera further than it ever moves in 9 ticks (see Span)
        if (Vector3.Distance(a.Origin, b.Origin) > CutDistance * Scale)
            return true;
        if (Quaternion.Angle(a.Rotation, b.Rotation) > Mathf.Min(CutDegrees * span, 170f))
            return true;
        var fov = Mathf.Max(Mathf.Abs(p.Camera.FovY), 1e-3f);
        return Mathf.Abs(c.Camera.FovY - p.Camera.FovY) / fov > CutFov * span;
    }

    /// <summary>Whether a character is interpolated between its two updates (no cut, no warp).</summary>
    public bool Interpolates(Actor previous, Actor current)
    {
        if (Cut || previous.Id != current.Id)
            return false;
        var a = FieldTransform(previous.World);
        var b = FieldTransform(current.World);
        return Vector3.Distance(a.Origin, b.Origin) <= WarpDistance * Scale * Span
            && Quaternion.Angle(a.Rotation, b.Rotation) <= Mathf.Min(WarpDegrees * Span, 179f)
            && !PoseBlend.OtherHand(StateView3D.RootScale(previous.World), StateView3D.RootScale(current.World));
    }

    // ---- spaces ----------------------------------------------------------------

    /// <summary>A field-space point in Unity space.</summary>
    public static Vector3 FieldPoint(Vector3 p) => Gd.Space.Point(new Vector3(-p.x, -p.y, p.z)) * Scale;

    /// <summary>Row <paramref name="r"/>'s first three of a row-major 4x4.</summary>
    private static Vector3 Row(float[] m, int r) => new(m[4 * r], m[4 * r + 1], m[4 * r + 2]);

    /// <summary>
    /// A field-space transform (row-major 4x4, row vectors; its rotation may be
    /// scaled, as the root's x 0.001) as a Godot transform: the axes
    /// normalised, in Unity space.
    /// </summary>
    public static Transform3D FieldTransform(float[] m)
    {
        // render map L_r(e_k) = c_k * C * row_k, C = diag(-1, -1, 1)
        Vector3 Axis(int k, float c)
        {
            var r = Row(m, k);
            var v = new Vector3(-r.x, -r.y, r.z) * c;
            return v.sqrMagnitude > 0 ? v.normalized : Vector3.zero;
        }
        var basis = new Basis(Axis(0, -1), Axis(1, -1), Axis(2, 1));
        if (Mathf.Abs(basis.Determinant()) < 1e-5f)
            basis = Basis.Identity;
        var mirrored = Gd.Space.Matrix(basis.ToMatrix(Vector3.zero));
        return new Transform3D(new Basis(mirrored.GetColumn(0), mirrored.GetColumn(1), mirrored.GetColumn(2)), FieldPoint(new Vector3(m[12], m[13], m[14])));
    }

    /// <summary>
    /// Whether a field transform scales everything to nothing (its 3x3 all zero):
    /// the game parks objects that way (Besaid's <c>f002</c>s until they are used),
    /// so it draws nothing there.
    /// </summary>
    public static bool ZeroSize(float[] m)
    {
        for (int i = 0; i < 11; i++)
            if (i % 4 != 3 && Mathf.Abs(m[i]) > 1e-6f)
                return false;
        return true;
    }

    /// <summary>
    /// The game camera's transform: Camera.World is
    /// [Y.x Y.y Y.z X.x | Z.x Z.y Z.z X.y | P.x P.y P.z X.z] in render space.
    /// </summary>
    public static Transform3D CameraTransform(float[] w)
    {
        var world = new Basis(new Vector3(w[3], w[7], w[11]), new Vector3(w[0], w[1], w[2]),
            new Vector3(w[4], w[5], w[6])).ToMatrix(new Vector3(w[8], w[9], w[10]) * Scale);
        var (position, rotation) = Gd.Space.Camera(world);
        return new Transform3D(new Basis(rotation), position);
    }

    /// <summary>A bone's position in Unity space: the bone's matrix, then the root's rotation (x 1000) and position.</summary>
    public static Vector3 BonePoint(float[] root, float[] bone)
    {
        // the root's rotation carries x 0.001 (the game's model scale)
        float x = bone[12] * 1000f, y = bone[13] * 1000f, z = bone[14] * 1000f;
        return FieldPoint(new Vector3(
            x * root[0] + y * root[4] + z * root[8] + root[12],
            x * root[1] + y * root[5] + z * root[9] + root[13],
            x * root[2] + y * root[6] + z * root[10] + root[14]));
    }

    // ---- interpolation --------------------------------------------------------

    /// <summary>
    /// The camera this frame: its transform, vertical field of view and far plane, its own
    /// aspect (16/9 on 3D maps, the PS2's 4/3 in the 2D-background rooms), and the screen
    /// adjustment the game puts on its projection (docs/architecture.md, "The camera's
    /// projection"): the shift, added to the projected x and y, then, when
    /// <see cref="Squeezed"/>, y times 4/3 plus <see cref="OffsetY"/>. <see cref="Pan"/> is
    /// the window's pan b alone, the 2D layers' window (the MapLayers view).
    /// </summary>
    public readonly struct CameraFrame
    {
        public readonly Transform3D Transform;
        public readonly float FovY, Far, Aspect, Pan, OffsetY;
        public readonly Vector2 Shift;
        public readonly bool Squeezed;
        public CameraFrame(Transform3D transform, float fovY, float far, float aspect, bool squeezed, Vector2 shift, float pan, float offsetY)
        { Transform = transform; FovY = fovY; Far = far; Aspect = aspect; Squeezed = squeezed; Shift = shift; Pan = pan; OffsetY = offsetY; }
    }

    /// <summary>The camera this frame, interpolated (null without one).</summary>
    public CameraFrame? Camera()
    {
        var c = Current?.Camera;
        if (c is not { Valid: true })
            return null;
        var t = CameraTransform(c.World);
        var fov = c.FovY;
        var shift = new Vector2(c.ShiftX, c.ShiftY);
        float pan = c.Pan, offset = c.OffsetY;
        var p = Previous?.Camera;
        if (p is { Valid: true } && !Cut)
        {
            var pt = CameraTransform(p.World);
            t = pt.InterpolateWith(t, Alpha);
            fov = Mathf.Lerp(p.FovY, fov, Alpha);
            // the window follows the player (the pan) and sways on the ship (the shift): moved
            // between updates as the camera and the characters are, so they stay together
            shift = Vector2.Lerp(new Vector2(p.ShiftX, p.ShiftY), shift, Alpha);
            if (p.Squeezed == c.Squeezed)
            {
                pan = Mathf.Lerp(p.Pan, pan, Alpha);
                offset = Mathf.Lerp(p.OffsetY, offset, Alpha);
            }
        }
        return new CameraFrame(t, fov, c.Far * Scale, c.Aspect, c.Squeezed, shift, pan, offset);
    }

    /// <summary>
    /// One character this frame: <paramref name="Previous"/> is its state an update before when
    /// it is interpolated (the same character, no cut, no warp), else null.
    /// </summary>
    public readonly struct ActorFrame
    {
        public readonly Actor Actor;
        public readonly Actor? Previous;
        public readonly Transform3D Root;
        public readonly bool Shown;
        public readonly float Alpha;
        public ActorFrame(Actor actor, Actor? previous, Transform3D root, bool shown, float alpha)
        { Actor = actor; Previous = previous; Root = root; Shown = shown; Alpha = alpha; }
        /// <summary>Its bones' positions in Unity space (interpolated), for the markers.</summary>
        public Vector3[] Bones()
        {
            var a = Actor;
            var bones = new Vector3[a.Bones.Count];
            for (int i = 0; i < bones.Length; i++)
                bones[i] = BonePoint(a.World, a.Bones[i].Matrix);
            if (Previous is { } p && p.Bones.Count == a.Bones.Count)
                for (int i = 0; i < bones.Length; i++)
                    bones[i] = Vector3.Lerp(BonePoint(p.World, p.Bones[i].Matrix), bones[i], Alpha);
            return bones;
        }
    }

    /// <summary>
    /// Read-only view of a frame's actors returned by <see cref="Actors"/>. Callers cannot mutate it (it does not
    /// implement <see cref="IList{T}"/> or <see cref="ICollection{T}"/>), and <c>foreach</c> uses the backing list's
    /// struct enumerator with zero heap allocation.
    /// </summary>
    public sealed class ActorFrameList : IReadOnlyList<ActorFrame>
    {
        public static readonly ActorFrameList Empty = new ActorFrameList(new List<ActorFrame>(0));
        private readonly List<ActorFrame> _items;
        internal ActorFrameList(List<ActorFrame> items) => _items = items;
        public int Count => _items.Count;
        public ActorFrame this[int index] => _items[index];
        public List<ActorFrame>.Enumerator GetEnumerator() => _items.GetEnumerator();
        IEnumerator<ActorFrame> IEnumerable<ActorFrame>.GetEnumerator() => _items.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => _items.GetEnumerator();
    }

    /// <summary>For each of Current's characters, its interpolated predecessor (null none), made once a snapshot.</summary>
    private Actor?[] _previousOf = Array.Empty<Actor?>();
    private Transform3D[] _curRoots = Array.Empty<Transform3D>();
    private Quaternion[] _curRots = Array.Empty<Quaternion>();
    private Transform3D[] _prevRoots = Array.Empty<Transform3D>();
    private Quaternion[] _prevRots = Array.Empty<Quaternion>();
    private bool[] _rootStatic = Array.Empty<bool>();
    private Transform3D[] _staticInterpRoots = Array.Empty<Transform3D>();
    // lane B231: per-actor root scale and kept bind-pose bounds, filled once per snapshot or when a new model loads
    private Vector3[] _curScales = Array.Empty<Vector3>();
    private Vector3[] _prevScales = Array.Empty<Vector3>();
    private bool[] _hasLocalBounds = Array.Empty<bool>();
    private Bounds[] _localBounds = Array.Empty<Bounds>();
    private int _boundsVersion = -1;
    private readonly Dictionary<ushort, Actor> _bySlot = new();
    private Snapshot? _pairedFor;

    private static readonly Dictionary<string, Bounds> ModelBounds = new(StringComparer.OrdinalIgnoreCase);
    private static int _modelBoundsVersion;

    /// <summary>
    /// Lane B231: registers a character model's bind-pose local bounds (in actor-root space after FlipXY, unit root
    /// scale) once when the model loads, so frustum culling pads each character by its own size with zero per-frame
    /// recomputation or allocation.
    /// </summary>
    internal static void RegisterModelBounds(string model, Bounds localBounds)
    {
        if (string.IsNullOrEmpty(model)) return;
        Vector3 c = localBounds.center, e = localBounds.extents;
        if (!float.IsFinite(c.x) || !float.IsFinite(c.y) || !float.IsFinite(c.z)
            || !float.IsFinite(e.x) || !float.IsFinite(e.y) || !float.IsFinite(e.z)
            || e.sqrMagnitude <= 0f) return;
        if (ModelBounds.TryGetValue(model, out var existing) && existing == localBounds) return;
        ModelBounds[model] = localBounds;
        _modelBoundsVersion++;
    }

    internal static bool TryGetModelBounds(string? model, out Bounds localBounds)
    {
        if (string.IsNullOrEmpty(model)) { localBounds = default; return false; }
        return ModelBounds.TryGetValue(model!, out localBounds);
    }

    internal static void UnregisterModelBounds(string? model)
    {
        if (string.IsNullOrEmpty(model)) return;
        if (ModelBounds.Remove(model!)) _modelBoundsVersion++;
    }

    internal static void ClearModelBounds()
    {
        if (ModelBounds.Count == 0) return;
        ModelBounds.Clear();
        _modelBoundsVersion++;
    }

    internal static void ClearModelBoundsForTest() => ClearModelBounds();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticModelBounds()
    {
        ModelBounds.Clear();
        _modelBoundsVersion = 0;
    }

    // Lane B83: double-buffered read-only views so every caller within a frame shares one cached list (zero rebuilds,
    // zero allocations) while the next frame returns a distinct view instance.
    private readonly List<ActorFrame> _framesA = new();
    private readonly List<ActorFrame> _framesB = new();
    private readonly ActorFrameList _viewA;
    private readonly ActorFrameList _viewB;
    private bool _useB;
    private ActorFrameList? _cachedActors;
    private int _cachedFrame = int.MinValue;
    private long _cachedDecoded = long.MinValue;
    private Snapshot? _cachedCurrent;
    private Snapshot? _cachedPrevious;
    private float _cachedAlpha = float.NaN;
    private bool _cachedOwnCamera;
    private bool _cachedCut;
    private float _cachedViewAspect = float.NaN;
    private float _cachedViewScaleY = float.NaN;
    private bool _cachedWiderCull;
    private readonly Plane[] _frustumPlanes = new Plane[6];

    /// <summary>Test seam: overrides <see cref="Time.frameCount"/> in EditMode when non-negative.</summary>
    internal int FrameOverride = -1;
    /// <summary>Test seam: number of times <see cref="Actors"/> rebuilt its cached list.</summary>
    internal int ActorsRebuildCount { get; private set; }

    public GameStateView()
    {
        _viewA = new ActorFrameList(_framesA);
        _viewB = new ActorFrameList(_framesB);
    }

    internal void SetStateForTest(Snapshot? previous, Snapshot? current, float alpha, long decoded, bool cut = false)
    {
        Previous = previous;
        Current = current;
        Alpha = alpha;
        Decoded = decoded;
        Cut = cut;
        _pairedFor = null;
    }

    /// <summary>
    /// The characters (model#slot, map) the game culled or skipped while their hide byte, alpha and
    /// matrix would have shown them, seen so far: what <see cref="Drawn"/> hides since API 10 (for
    /// the checks).
    /// </summary>
    public SortedSet<string> Skipped { get; } = new();
    private readonly HashSet<(string Model, ushort Slot, ushort Map)> _skippedKeys = new();

    private Actor?[] PreviousOf()
    {
        if (ReferenceEquals(_pairedFor, Current) && _pairedFor != null)
            return _previousOf;
        _pairedFor = Current;
        ushort map = Current!.World.Map;
        var cur = Current.Actors;
        if (_skippedKeys.Count > Skipped.Count)
            _skippedKeys.Clear();
        if (Skipped.Count < 64)
        {
            for (int i = 0; i < cur.Count; i++)
            {
                var a = cur[i];
                if (!a.Drawn && a.Hidden == 0 && a.Alpha > 0 && !ZeroSize(a.World)
                    && _skippedKeys.Add((a.Model ?? "", a.Slot, map)))
                {
                    Skipped.Add($"{a.Model}#{a.Slot}@{map:x}");
                    if (Skipped.Count >= 64) break;
                }
            }
        }
        if (_previousOf.Length < cur.Count)
        {
            int nextLen = Math.Max(cur.Count, Math.Max(_previousOf.Length * 2, 16));
            Array.Resize(ref _previousOf, nextLen);
            Array.Resize(ref _curRoots, nextLen);
            Array.Resize(ref _curRots, nextLen);
            Array.Resize(ref _prevRoots, nextLen);
            Array.Resize(ref _prevRots, nextLen);
            Array.Resize(ref _rootStatic, nextLen);
            Array.Resize(ref _staticInterpRoots, nextLen);
            Array.Resize(ref _curScales, nextLen);
            Array.Resize(ref _prevScales, nextLen);
            Array.Resize(ref _hasLocalBounds, nextLen);
            Array.Resize(ref _localBounds, nextLen);
        }
        _boundsVersion = -1;
        Array.Clear(_previousOf, 0, _previousOf.Length);
        bool hasPrev = Previous != null && !ReferenceEquals(Previous, Current);
        if (hasPrev)
        {
            _bySlot.Clear();
            foreach (var a in Previous!.Actors)
                _bySlot[a.Slot] = a;
        }
        float maxDist = WarpDistance * Scale * Span;
        float maxDeg = Mathf.Min(WarpDegrees * Span, 179f);
        for (int i = 0; i < cur.Count; i++)
        {
            var a = cur[i];
            var curRoot = FieldTransform(a.World);
            var curScale = StateView3D.RootScale(a.World);
            _curRoots[i] = curRoot;
            _curScales[i] = curScale;
            _prevScales[i] = curScale;
            _rootStatic[i] = false;
            if (!hasPrev || Cut || !_bySlot.TryGetValue(a.Slot, out var p) || p.Id != a.Id)
                continue;
            var prevRoot = FieldTransform(p.World);
            var prevRot = prevRoot.Rotation;
            var curRot = curRoot.Rotation;
            if (Vector3.Distance(prevRoot.Origin, curRoot.Origin) <= maxDist && Quaternion.Angle(prevRot, curRot) <= maxDeg)
            {
                var prevScale = StateView3D.RootScale(p.World);
                if (PoseBlend.OtherHand(prevScale, curScale))
                    continue;
                _previousOf[i] = p;
                _prevRoots[i] = prevRoot;
                _prevRots[i] = prevRot;
                _curRots[i] = curRot;
                _prevScales[i] = prevScale;
                if (prevRoot.Origin == curRoot.Origin
                    && prevRot.x == curRot.x && prevRot.y == curRot.y && prevRot.z == curRot.z && prevRot.w == curRot.w
                    && prevScale == curScale)
                {
                    _rootStatic[i] = true;
                    _staticInterpRoots[i] = new Transform3D(new Basis(curRot), curRoot.Origin);
                }
            }
        }
        return _previousOf;
    }

    /// <summary>
    /// Whether the game draws the character: <c>Actor.drawn</c> (API 10), what the last
    /// <c>Ch_DrawMain</c> handed to <c>graphicCharacterInstanceSetVisible</c> after the hide byte,
    /// <c>flags2</c> bit 0x20, the distance cull, the alpha and its per-id cases. The hide byte,
    /// the alpha and a matrix without size are not enough on their own (a culled or skipped
    /// character keeps them); they stay as a guard.
    /// </summary>
    public static bool Drawn(Actor a) => a.Drawn && a.Hidden == 0 && a.Alpha > 0 && !ZeroSize(a.World);

    // ---- lane B35 (camera-cull): the game's choice split into its camera part and the rest --------------------------

    /// <summary>
    /// The hide byte's (<c>+0x180</c>) bits <c>Ch_CullByDistance</c> sets for the game's camera (ffx-rust's
    /// <c>ffx-chara</c> <c>parts.rs</c>): 0x08 its render instance outside the game camera's view
    /// (<c>graphicCharacterInstanceIsVisible</c>, the scene camera's frustum), 0x20 farther from the game camera
    /// (<c>MsCameraGetPosNow(1)</c>) than the clip distance <c>+0x174</c>. It clears both first and sets one only when no
    /// other hide bit is set, and <c>Ch_CalcMain</c> keeps only 0x13 of the byte each update, so a snapshot's byte with
    /// only these bits says "hidden for the game's camera, for nothing else". A culled character still moves and
    /// animates (<c>Ch_CalcMain</c> runs it after that mask), so its snapshot matrix and bones are live.
    /// </summary>
    /// <summary><c>+0x180</c> bit 3: render instance outside the game camera's 16:9/4:3 frustum (<c>graphicCharacterInstanceIsVisible</c>).</summary>
    public const byte FrustumHideBit = 0x08;
    /// <summary><c>+0x180</c> bit 5: farther from the game camera than the character's clip distance (<c>ChrSetClipZ</c>, <c>+0x174</c>).</summary>
    public const byte DistanceHideBit = 0x20;
    public const byte CameraHideBits = FrustumHideBit | DistanceHideBit;
    /// <summary><c>+0x194</c> bit 11 (<c>F_CLIP</c>): <c>Ch_CullByDistance</c> may cull the character.</summary>
    public const uint CullApplies = 0x800;
    /// <summary><c>+0x194</c> bit 13 (<c>F_DRAW_EFFECT</c>): hidden while magic 0x280 or 0x245 plays.</summary>
    private const uint DrawEffect = 0x2000;
    /// <summary><c>+0x198</c> bit 5: the model is purged; <c>Ch_DrawMain</c> skips the character.</summary>
    internal const uint Purged = 0x20;

    /// <summary>
    /// The game hid the character only for its own camera: it would draw it if its camera were ours. That is
    /// <c>Ch_DrawMain</c>'s walk 3 (<c>show</c> in ffx-rust's <c>draw_main.rs</c>) with the cull's result taken out:
    /// the cull applies (<see cref="CullApplies"/>) and set only camera bits (<see cref="CameraHideBits"/>); the model is
    /// not purged; the alpha shows; and none of the cases after the cull hides it (magic 0x13c hides kinds 0 and 3; magic
    /// 0x280/0x245 hides <see cref="DrawEffect"/> characters; magic 0xa8 hides 0x10d3; 0x5075 takes a per-instance hide
    /// from a table the snapshot does not carry, so it keeps the game's choice). A character with no bones has no
    /// model read yet and is left as the game has it.
    /// </summary>
    public static bool CulledByGameCamera(Actor a, int magic) => CulledByGameCameraBits(a, magic, CameraHideBits);

    /// <summary>
    /// Lane B159: the game hid the character solely because its render instance fell outside the game camera's narrow
    /// 16:9/4:3 frustum (<see cref="FrustumHideBit"/> alone, never <see cref="DistanceHideBit"/> <c>ChrSetClipZ</c> and
    /// never script/event/battle hides). On widescreen or Vert- viewports, Unity's camera sees wider/taller than the
    /// game's frustum, so these actors must be drawn when they intersect Unity's padded camera frustum.
    /// </summary>
    public static bool CulledByGameFrustum(Actor a, int magic) => CulledByGameCameraBits(a, magic, FrustumHideBit);

    private static bool CulledByGameCameraBits(Actor a, int magic, byte allowedBits)
    {
        if (a.Drawn || (a.Flags & CullApplies) == 0) return false;
        if (a.Hidden == 0 || (a.Hidden & ~allowedBits) != 0) return false;
        if ((a.Flags2 & Purged) != 0 || !(a.Alpha > 0) || ZeroSize(a.World) || a.Bones.Count == 0) return false;
        int kind = a.Id >> 12;
        if (magic == 0x13c && (kind == 0 || kind == 3)) return false;
        if ((magic == 0x280 || magic == 0x245) && (a.Flags & DrawEffect) != 0) return false;
        if (magic == 0xa8 && a.Id == 0x10d3) return false;
        if (a.Id == 0x5075) return false;
        return true;
    }

    /// <summary>
    /// Lane B108: hide byte (<c>+0x180</c>) bits <c>MsSetChrVisibleCamera</c> / <c>msSetChrVisibleReq</c> set when
    /// the battle camera hides an actor out of a shot (<c>HIDE_BATTLE</c> 0x10 and <c>HIDE_EFFECT</c> 0x02;
    /// ffx-rust's <c>ffx-battle/src/visible.rs</c>). Unlike <c>HIDE_EVENT</c> (0x01) or <c>HIDE_CALC</c> (+0x181),
    /// <c>Ch_CalcMain</c> keeps animating the character's bones while these bits are set.
    /// </summary>
    public const byte BattleCameraHideBits = 0x12;

    /// <summary>
    /// Lane B108: whether an actor in battle is hidden only by <see cref="BattleCameraHideBits"/> (e.g.
    /// <c>MsSetChrVisibleCamera</c> during a battle camera cut or action) with live bones and non-zero alpha/world,
    /// so its CTB avatar can keep posing and animating on <c>HiddenLayer</c> while staying hidden on the main camera.
    /// Note that <c>msSetChrVisibleReq</c> uses <c>0x12</c> for all battle visibility requests (camera, appear, monster,
    /// and weapon hides), so callers must gate this on CTB-active <c>Shown &amp;&amp; !Dead</c> battlers (and never use it
    /// for main-camera visibility or for weapons whose holder is already drawn).
    /// </summary>
    public static bool HiddenByBattleCamera(Actor a, int magic)
    {
        if (a.Drawn) return false;
        if (a.Hidden == 0 || (a.Hidden & ~BattleCameraHideBits) != 0) return false;
        if ((a.Flags2 & Purged) != 0 || !(a.Alpha > 0) || ZeroSize(a.World) || a.Bones.Count == 0) return false;
        int kind = a.Id >> 12;
        if (magic == 0x13c && (kind == 0 || kind == 3)) return false;
        if ((magic == 0x280 || magic == 0x245) && (a.Flags & DrawEffect) != 0) return false;
        if (magic == 0xa8 && a.Id == 0x10d3) return false;
        if (a.Id == 0x5075) return false;
        return true;
    }

    /// <summary>
    /// Whether to show the character. With the game's camera (<paramref name="ownCamera"/> false) it is
    /// <see cref="Drawn(Actor)"/>, plus (via the wider-frustum overload) actors culled solely by the game's narrow
    /// 16:9/4:3 frustum when Unity's viewport sees wider/taller. With FFXU's own camera (Third, First, Free) a character
    /// the game hid only for its camera is shown wherever it stands (<see cref="CulledByGameCamera"/>): the rule before
    /// lane B221, still the one of the A/B flag <c>--own-camera-shows-all</c>. The character list itself asks the drawn
    /// camera's frustum (<see cref="ShowsInOwnCamera"/>).
    /// </summary>
    public static bool Shows(Actor a, int magic, bool ownCamera) => Drawn(a) || ownCamera && CulledByGameCamera(a, magic);

    /// <summary>
    /// Lane B159: Game-camera overload that also shows characters culled solely by the game's narrow frustum
    /// (<see cref="CulledByGameFrustum"/>) when Unity's viewport extends past the game's aspect and the actor falls inside
    /// Unity's padded camera frustum (<paramref name="widerInFrustum"/>). Preserves <c>ChrSetClipZ</c> (<c>0x20</c>) and
    /// all script/event/battle hides.
    /// </summary>
    public static bool Shows(Actor a, int magic, bool ownCamera, bool widerInFrustum) =>
        Drawn(a) || (ownCamera ? CulledByGameCamera(a, magic) : widerInFrustum && CulledByGameFrustum(a, magic));

    /// <summary>
    /// Lane B221: the rule the character list (<see cref="Actors"/>) uses with FFXU's own camera (Third, First, Free).
    /// Of the characters the game hid for its camera (<see cref="CulledByGameCamera"/>) the own camera poses, clothes
    /// and hairs only those whose padded box (<see cref="FrustumActorHalfExtent"/>) meets the frustum of the camera drawn
    /// now (<paramref name="inFrustum"/>): it costs by what it shows, as the game's camera does, so a cutscene costs no
    /// more in First or Third person than with the game's camera. The leader the own camera follows
    /// (<paramref name="followed"/>) stays shown wherever it stands: the camera's eye and boom reach a teleported leader
    /// a few frames late, and the leader is found again only among the shown (<c>CameraModes.FindLeader</c>). What the
    /// game draws stays drawn; <c>ChrSetClipZ</c> (<c>0x20</c>) and all script/event/battle hides stay.
    /// </summary>
    public static bool ShowsInOwnCamera(Actor a, int magic, bool inFrustum, bool followed = false) =>
        Drawn(a) || (followed || inFrustum) && CulledByGameCamera(a, magic);

    /// <summary>Review (B221): whether the own camera's frustum may cull this frame: only with a drawn camera, not on a
    /// cut, and not on the first frame an own camera draws (its planes would be the previous camera's).</summary>
    internal static bool OwnCullApplies(bool own, bool hasCamera, bool cut, bool wasOwn) =>
        own && hasCamera && !cut && wasOwn && !OwnCameraShowsAll;

    /// <summary>Lane B159 diagnostic A/B: <c>--missing-geo-legacy</c> disables wider-viewport frustum un-culling.</summary>
    internal static bool LegacyGameFrustumCull = GameSettings.Flag("missing-geo-legacy");

    /// <summary>Lane B221 diagnostic A/B: <c>--own-camera-shows-all</c> shows an own camera every character the game hid
    /// for its camera, wherever it stands (the rule before the drawn camera's frustum).</summary>
    internal static bool OwnCameraShowsAll = GameSettings.Flag("own-camera-shows-all");

    /// <summary>Half-extent (world units) of the fallback bounding box tested when a model's own bounds are not yet loaded.</summary>
    internal const float FrustumActorHalfExtent = 35f;
    /// <summary>
    /// Lane B231: lead-in margin (world units) added on every side of a character's scaled, rotated bind-pose bounds to
    /// cover one-frame camera turns and animation reach without popping in at the frustum edge.
    /// </summary>
    internal const float FrustumTurnPadding = 20f;
    /// <summary>
    /// Lane B231: minimum transverse half-extent as a fraction of a model's longest half-extent, so elongated or
    /// serpentine monsters (Evrae, Basilisk, Sand Worm) stay inside the padded box when their animations bend sideways.
    /// </summary>
    internal const float FrustumBendRatio = 0.35f;

    /// <summary>
    /// Lane B159: true when Unity's viewport sees wider or taller than the game camera's own frustum
    /// (e.g. 21:9 widescreen over 16:9, 16:9 over a 4:3 room, or Vert- portrait).
    /// </summary>
    internal static bool ViewWiderThanGame(Viewport.Frame frame, float gameAspect)
    {
        float baseAspect = float.IsFinite(gameAspect) && gameAspect > 0.5f ? gameAspect : Viewport.GameAspect;
        return frame.WindowAspect > baseAspect + 0.01f || frame.VertMinus;
    }

    /// <summary>Computes the 6 frustum planes of Unity's game camera for <paramref name="c"/> and <paramref name="frame"/>.</summary>
    internal static void GameFrustumPlanes(in CameraFrame c, in Viewport.Frame frame, Plane[] into)
    {
        float squeeze = c.Squeezed ? 4f / 3f : 1f;
        float far = StateView3D.CameraFarClip(c.Far);
        var proj = Viewport.Projection(frame, c.FovY, squeeze, c.Shift, c.Squeezed ? c.OffsetY : 0f, 0.5f, far);
        var worldToCam = Matrix4x4.Scale(new Vector3(1f, 1f, -1f))
            * Matrix4x4.TRS(c.Transform.Origin, c.Transform.Rotation, Vector3.one).inverse;
        GeometryUtility.CalculateFrustumPlanes(proj * worldToCam, into);
    }

    /// <summary>Fallback 35-unit padded box around <paramref name="rootOrigin"/> (the rule before B231, and the minimum floor for every actor).</summary>
    internal static Bounds FallbackActorBounds(Vector3 rootOrigin) =>
        new Bounds(rootOrigin + Vector3.up * 12f,
            new Vector3(FrustumActorHalfExtent * 2f, FrustumActorHalfExtent * 2f, FrustumActorHalfExtent * 2f));

    /// <summary>
    /// Lane B231: world-space padded AABB for an actor with known bind-pose <paramref name="localBounds"/> (in
    /// actor-root space at unit scale), placed at <paramref name="rootOrigin"/>, oriented by <paramref name="rootBasis"/>
    /// and scaled by <paramref name="rootScale"/>. Always contains <see cref="FallbackActorBounds"/> so nothing that
    /// was drawn under the fixed 35-unit box is culled now.
    /// </summary>
    internal static Bounds PaddedActorBounds(Vector3 rootOrigin, in Basis rootBasis, Vector3 rootScale, Bounds localBounds)
    {
        float sx = float.IsFinite(rootScale.x) && Mathf.Abs(rootScale.x) > 1e-3f ? Mathf.Abs(rootScale.x) : 1f;
        float sy = float.IsFinite(rootScale.y) && Mathf.Abs(rootScale.y) > 1e-3f ? Mathf.Abs(rootScale.y) : 1f;
        float sz = float.IsFinite(rootScale.z) && Mathf.Abs(rootScale.z) > 1e-3f ? Mathf.Abs(rootScale.z) : 1f;
        // Lane B339: when rootBasis is a proper rotation (det >= 0, e.g. from Quaternion) and rootScale carries a
        // negative determinant, preserve scale signs on the centre offset so it lands on the reflected side of origin.
        // When rootBasis itself already holds the reflection (det < 0, direct FieldTransform), use positive magnitudes.
        float csx = rootBasis.Determinant() < 0f || rootScale.x >= 0f ? sx : -sx;
        float csy = rootBasis.Determinant() < 0f || rootScale.y >= 0f ? sy : -sy;
        float csz = rootBasis.Determinant() < 0f || rootScale.z >= 0f ? sz : -sz;
        Vector3 sc = new Vector3(localBounds.center.x * csx, localBounds.center.y * csy, localBounds.center.z * csz);
        Vector3 se = new Vector3(localBounds.extents.x * sx, localBounds.extents.y * sy, localBounds.extents.z * sz);
        float maxAxis = Mathf.Max(se.x, Mathf.Max(se.y, se.z));
        float minBend = maxAxis * FrustumBendRatio;
        if (se.x < minBend) se.x = minBend;
        if (se.y < minBend) se.y = minBend;
        if (se.z < minBend) se.z = minBend;
        Vector3 rx = rootBasis.X, ry = rootBasis.Y, rz = rootBasis.Z;
        Vector3 worldCenter = rootOrigin + rx * sc.x + ry * sc.y + rz * sc.z;
        Vector3 worldExtents = new Vector3(
            Mathf.Abs(rx.x) * se.x + Mathf.Abs(ry.x) * se.y + Mathf.Abs(rz.x) * se.z + FrustumTurnPadding,
            Mathf.Abs(rx.y) * se.x + Mathf.Abs(ry.y) * se.y + Mathf.Abs(rz.y) * se.z + FrustumTurnPadding,
            Mathf.Abs(rx.z) * se.x + Mathf.Abs(ry.z) * se.y + Mathf.Abs(rz.z) * se.z + FrustumTurnPadding);
        var box = new Bounds(worldCenter, worldExtents * 2f);
        box.Encapsulate(FallbackActorBounds(rootOrigin));
        return box;
    }

    internal static Bounds PaddedActorBounds(Vector3 rootOrigin, Quaternion rootRotation, Vector3 rootScale, Bounds localBounds)
    {
        var basis = new Basis(rootRotation);
        return PaddedActorBounds(rootOrigin, in basis, rootScale, localBounds);
    }

    /// <summary>True when the fallback padded box around <paramref name="rootOrigin"/> intersects <paramref name="planes"/>.</summary>
    internal static bool InPaddedFrustum(Plane[] planes, Vector3 rootOrigin) =>
        GeometryUtility.TestPlanesAABB(planes, FallbackActorBounds(rootOrigin));

    /// <summary>Lane B231: size-aware frustum test using the model's kept bind-pose <paramref name="localBounds"/>.</summary>
    internal static bool InPaddedFrustum(Plane[] planes, Vector3 rootOrigin, in Basis rootBasis, Vector3 rootScale, Bounds localBounds) =>
        GeometryUtility.TestPlanesAABB(planes, PaddedActorBounds(rootOrigin, in rootBasis, rootScale, localBounds));

    internal static bool InPaddedFrustum(Plane[] planes, Vector3 rootOrigin, Quaternion rootRotation, Vector3 rootScale, Bounds localBounds) =>
        GeometryUtility.TestPlanesAABB(planes, PaddedActorBounds(rootOrigin, rootRotation, rootScale, localBounds));

    /// <summary>Size-aware frustum test for <paramref name="a"/> at <paramref name="root"/>, falling back when its model bounds are not yet loaded.</summary>
    internal static bool InPaddedFrustum(Plane[] planes, Actor a, in Transform3D root) =>
        TryGetModelBounds(a.Model, out var localBounds)
            ? InPaddedFrustum(planes, root.Origin, in root.Basis, StateView3D.RootScale(a.World), localBounds)
            : InPaddedFrustum(planes, root.Origin);

    private void SyncActorBounds(IReadOnlyList<Actor> cur)
    {
        int ver = _modelBoundsVersion;
        if (_boundsVersion == ver) return;
        _boundsVersion = ver;
        for (int i = 0; i < cur.Count; i++)
            _hasLocalBounds[i] = TryGetModelBounds(cur[i].Model, out _localBounds[i]);
    }

    /// <summary>
    /// FFXU's own camera draws this frame (Third, First or Free: <see cref="Cameras.CameraModes.Drawn"/>, decided in its
    /// Update, before any view shows the characters, so a switch never draws a frame with the other mode's characters):
    /// characters the game hid only for its camera are shown (<see cref="Shows"/>). False with the game's camera, and
    /// while an own mode gives way to it.
    /// </summary>
    public static bool OwnCamera => OwnCameraForTest ?? !GameCameraCull && Cameras.CameraModes.Instance is { } m && m.Drawn != Cameras.CameraMode.Game;

    /// <summary>Lane B242 (tests): FFXU's own camera as the view and the cloth list read it (null: the camera modes').</summary>
    internal static bool? OwnCameraForTest;

    /// <summary>
    /// The old rule in every mode (<c>--game-camera-cull</c>, or the camera-cull check's "before" pictures): characters
    /// show only as the game's camera drew them.
    /// </summary>
    public static bool GameCameraCull { get; set; } = GameSettings.Flag("game-camera-cull");

    /// <summary>
    /// The characters this frame (by slot), interpolated where the same character was there an
    /// update before. Built once per frame (or snapshot/camera state change) and handed out as a
    /// read-only view shared by every caller in that frame.
    /// </summary>
    public ActorFrameList Actors()
    {
        if (Current == null)
            return ActorFrameList.Empty;
        int frame = FrameOverride >= 0 ? FrameOverride : Time.frameCount;
        bool own = OwnCamera;
        var vpFrame = Viewport.Current;
        bool widerCull = !own && !GameCameraCull && !LegacyGameFrustumCull
            && Current.Camera.Valid && ViewWiderThanGame(vpFrame, Current.Camera.Aspect);
        if (_cachedActors != null
            && _cachedFrame == frame
            && _cachedDecoded == Decoded
            && ReferenceEquals(_cachedCurrent, Current)
            && ReferenceEquals(_cachedPrevious, Previous)
            && _cachedAlpha == Alpha
            && _cachedOwnCamera == own
            && _cachedCut == Cut
            && _cachedWiderCull == widerCull
            && (!widerCull || (_cachedViewAspect == vpFrame.WindowAspect && _cachedViewScaleY == vpFrame.ScaleY)))
        {
            return _cachedActors;
        }
        // lane B221: an own camera poses only the game-culled characters inside its own frustum, the leader it follows
        // excepted. The planes are the camera the modes placed (one frame behind); without a camera, as in EditMode, or
        // with the A/B flag: every one of them, as before.
        var drawnCamera = UnityEngine.Camera.main;
        // review (B221): on a cut, or the first frame an own camera draws, the planes are the camera of the frame
        // before (the game's, or elsewhere): show every game-culled character that frame, none pops in a frame late
        bool ownCull = OwnCullApplies(own, drawnCamera != null, Cut, _cachedActors != null && _cachedOwnCamera);
        int follows = ownCull && Cameras.CameraModes.Instance is { } cameraModes ? cameraModes.LeaderSlot : -1;
        bool hasFrustum = false;
        if (widerCull && Camera() is { } camFrame)
        {
            GameFrustumPlanes(camFrame, vpFrame, _frustumPlanes);
            hasFrustum = true;
        }
        else if (ownCull && drawnCamera != null)
        {
            GeometryUtility.CalculateFrustumPlanes(drawnCamera.projectionMatrix * drawnCamera.worldToCameraMatrix, _frustumPlanes);
            hasFrustum = true;
        }
        var prev = PreviousOf();
        var cur = Current.Actors;
        if (hasFrustum) SyncActorBounds(cur);
        int magic = Current.Effects.Magic;
        _useB = !_useB;
        var list = _useB ? _framesB : _framesA;
        var view = _useB ? _viewB : _viewA;
        list.Clear();
        if (list.Capacity < cur.Count) list.Capacity = cur.Count;
        float alpha = Alpha;
        for (int i = 0; i < cur.Count; i++)
        {
            var a = cur[i];
            var p = prev[i];
            Transform3D root;
            if (p == null)
                root = _curRoots[i];
            else if (_rootStatic[i])
                root = _staticInterpRoots[i];
            else
                root = new Transform3D(
                    new Basis(Quaternion.Slerp(_prevRots[i], _curRots[i], alpha)),
                    Vector3.Lerp(_prevRoots[i].Origin, _curRoots[i].Origin, alpha));
            bool inFrustum = false;
            if (hasFrustum)
            {
                if (_hasLocalBounds[i])
                {
                    Vector3 scale = p != null && !_rootStatic[i]
                        ? (PoseBlend.OtherHand(_prevScales[i], _curScales[i])
                            ? (PoseBlend.PickFirst(alpha) ? _prevScales[i] : _curScales[i])
                            : Vector3.Lerp(_prevScales[i], _curScales[i], alpha))
                        : _curScales[i];
                    inFrustum = InPaddedFrustum(_frustumPlanes, root.Origin, in root.Basis, scale, _localBounds[i]);
                }
                else
                {
                    inFrustum = InPaddedFrustum(_frustumPlanes, root.Origin);
                }
            }
            bool shown = own
                ? ShowsInOwnCamera(a, magic, !ownCull || inFrustum, follows >= 0 && a.Slot == follows)
                : Shows(a, magic, false, inFrustum && CulledByGameFrustum(a, magic));
            list.Add(new ActorFrame(a, p, root, shown, alpha));
        }
        _cachedActors = view;
        _cachedFrame = frame;
        _cachedDecoded = Decoded;
        _cachedCurrent = Current;
        _cachedPrevious = Previous;
        _cachedAlpha = alpha;
        _cachedOwnCamera = own;
        _cachedCut = Cut;
        _cachedWiderCull = widerCull;
        _cachedViewAspect = vpFrame.WindowAspect;
        _cachedViewScaleY = vpFrame.ScaleY;
        ActorsRebuildCount++;
        return view;
    }

    /// <summary>
    /// Lane B146: <paramref name="a"/> (one of <see cref="Current"/>'s characters) as it is drawn this frame: its
    /// frame in <see cref="Actors"/>, whose <see cref="ActorFrame.Previous"/> is the update the models blend from at
    /// <see cref="Alpha"/>. False when it is not among this frame's characters (then <paramref name="frame"/> is
    /// default).
    /// </summary>
    public bool FrameOf(Actor a, out ActorFrame frame)
    {
        var list = Actors();
        for (int i = 0; i < list.Count; i++)
        {
            var f = list[i];
            if (ReferenceEquals(f.Actor, a)) { frame = f; return true; }
        }
        frame = default;
        return false;
    }

    /// <summary>
    /// Lane B146: where <paramref name="a"/> stands as drawn this frame, in field space: its position blended from
    /// the update before at <see cref="Alpha"/>, as its model is (no blend at a cut or a warp, or for a character
    /// that is not among <see cref="Current"/>'s).
    /// </summary>
    public Vector3 DrawnPosition(Actor a) =>
        FrameOf(a, out var f) && f.Previous is { } p ? Vector3.Lerp(p.Position, a.Position, f.Alpha) : a.Position;
}
}
