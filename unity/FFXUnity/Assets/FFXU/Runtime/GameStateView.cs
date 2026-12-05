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
        var age = (double)(Stopwatch.GetTimestamp() - _arrived) / Stopwatch.Frequency;
        Alpha = (float)Math.Clamp(age / _interval, 0.0, 1.0);
    }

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
            && Quaternion.Angle(a.Rotation, b.Rotation) <= Mathf.Min(WarpDegrees * Span, 179f);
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

    /// <summary>For each of Current's characters, its interpolated predecessor (null none), made once a snapshot.</summary>
    private Actor?[] _previousOf = Array.Empty<Actor?>();
    private readonly Dictionary<ushort, Actor> _bySlot = new();
    private Snapshot? _pairedFor;
    private readonly List<ActorFrame> _frames = new();

    /// <summary>
    /// The characters (model#slot, map) the game culled or skipped while their hide byte, alpha and
    /// matrix would have shown them, seen so far: what <see cref="Drawn"/> hides since API 10 (for
    /// the checks).
    /// </summary>
    public SortedSet<string> Skipped { get; } = new();

    private Actor?[] PreviousOf()
    {
        if (ReferenceEquals(_pairedFor, Current) && _pairedFor != null)
            return _previousOf;
        _pairedFor = Current;
        foreach (var a in Current!.Actors)
            if (!a.Drawn && a.Hidden == 0 && a.Alpha > 0 && !ZeroSize(a.World) && Skipped.Count < 64)
                Skipped.Add($"{a.Model}#{a.Slot}@{Current.World.Map:x}");
        var cur = Current!.Actors;
        if (_previousOf.Length < cur.Count) Array.Resize(ref _previousOf, Math.Max(cur.Count, _previousOf.Length * 2));
        Array.Clear(_previousOf, 0, _previousOf.Length);
        if (Previous == null || ReferenceEquals(Previous, Current))
            return _previousOf;
        _bySlot.Clear();
        foreach (var a in Previous.Actors)
            _bySlot[a.Slot] = a;
        for (int i = 0; i < cur.Count; i++)
            if (_bySlot.TryGetValue(cur[i].Slot, out var p) && Interpolates(p, cur[i]))
                _previousOf[i] = p;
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

    /// <summary>
    /// The characters this frame (by slot), interpolated where the same character was there an
    /// update before. The list is reused: valid until the next call.
    /// </summary>
    public List<ActorFrame> Actors()
    {
        _frames.Clear();
        if (Current == null)
            return _frames;
        var prev = PreviousOf();
        var cur = Current.Actors;
        for (int i = 0; i < cur.Count; i++)
        {
            var a = cur[i];
            var root = FieldTransform(a.World);
            var p = prev[i];
            if (p != null)
                root = FieldTransform(p.World).InterpolateWith(root, Alpha);
            _frames.Add(new ActorFrame(a, p, root, Drawn(a), Alpha));
        }
        return _frames;
    }
}
}
