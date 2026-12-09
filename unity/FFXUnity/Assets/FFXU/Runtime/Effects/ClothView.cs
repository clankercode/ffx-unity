// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/ClothView.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: GLTFast primitive mapping and URP world-space skin override.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using FFXU.Interop;
using Newtonsoft.Json.Linq;
using UnityEngine;
using static FFXU.Runtime.Effects.EffectDrawView;

namespace FFXU.Runtime.Effects
{
    public sealed class ClothView : IDisposable
    {
        public static readonly bool Enabled = Environment.GetEnvironmentVariable("FFX_NO_CLOTH") == null;
        private static readonly bool DebugCloth = Environment.GetEnvironmentVariable("FFX_CLOTH_DEBUG") == "1";
        private const int Width = 512;
        private static readonly int AtlasId = Shader.PropertyToID("_ffx_cloth"), AlphaId = Shader.PropertyToID("_ffx_cloth_alpha"),
            DebugId = Shader.PropertyToID("_ffx_cloth_debug"), BaseId = Shader.PropertyToID("_ClothBase");
        private static Shader _shader;

        public readonly struct Segment
        {
            public readonly int Actor, Instance, Model, Piece, Count, PosAt, WeightAt;
            /// <summary>The mesh segment's own vertex count (the cloth object's is <see cref="Count"/>).</summary>
            public readonly int MeshVertices;
            internal Segment(int actor, int instance, int model, int piece, int count, int at, int meshVertices = 0)
            { Actor = actor; Instance = instance; Model = model; Piece = piece; Count = count; PosAt = at + 16 * count; WeightAt = at + 28 * count; MeshVertices = meshVertices; }
        }

        public sealed class Frame
        {
            public byte[] Bytes = new byte[65536];
            public uint Update;
            public bool Valid;
            public readonly List<Segment> Segments = new List<Segment>(64);
            public bool Index(int length)
            {
                Segments.Clear();
                Valid = length >= 16 && length <= Bytes.Length && Read(Bytes.AsSpan(0, length));
                if (!Valid) Segments.Clear();
                return Valid;
            }
            private bool Read(ReadOnlySpan<byte> b)
            {
                if (U32(b, 0) != 0x48544c43 || U16(b, 4) != 1) return false;
                Update = U32(b, 8);
                int at = 16;
                for (uint c = U32(b, 12); c > 0; --c)
                {
                    if (b.Length - at < 8) return false;
                    int actor = (short)U16(b, at), count = U16(b, at + 6);
                    at += 8;
                    for (int i = 0; i < count; i++)
                    {
                        if (b.Length - at < 80) return false;
                        uint n = U32(b, at + 12);
                        if (n * 32L > b.Length - at - 80) return false;
                        Segments.Add(new Segment(actor, U16(b, at), U16(b, at + 4), U16(b, at + 6), (int)n, at + 80, (int)U32(b, at + 8)));
                        at += 80 + 32 * (int)n;
                    }
                }
                return at == b.Length;
            }
            public Vector3 Position(Segment seg, int index) => Gd.Space.Point(MemoryMarshal.Read<Vector3>(Bytes.AsSpan(seg.PosAt + 12 * index, 12)));
            public float Weight(Segment seg, int index) => BitConverter.ToSingle(Bytes, seg.WeightAt + 4 * index);
            internal int Find(int slot, int instance, Surface s)
            {
                for (int i = 0; i < Segments.Count; i++)
                {
                    var x = Segments[i];
                    if (x.Actor == slot && (instance < 0 || x.Instance == instance) && x.Model == s.Model && x.Piece == s.Piece && x.Count == s.Count)
                        return i;
                }
                return -1;
            }
        }

        internal readonly struct Surface
        {
            public readonly int Model, Piece, First, Count, UV;
            public Surface(int model, int piece, int first, int count, int uv)
            { Model = model; Piece = piece; First = first; Count = count; UV = uv; }
        }

        internal static Surface[] ReadSurfaces(JToken mesh)
        {
            if (mesh?["primitives"] is not JArray primitives) return Array.Empty<Surface>();
            Surface[] surfaces = null;
            for (int i = 0; i < primitives.Count; i++)
                if (primitives[i]?["extras"]?["ffx_cloth"] is JArray c && c.Count >= 5 &&
                    (int)c[4] >= 2 && (int)c[4] < 8)
                {
                    surfaces ??= new Surface[primitives.Count];
                    surfaces[i] = new Surface((int)c[0], (int)c[1], (int)c[2], (int)c[3], (int)c[4]);
                }
            return surfaces ?? Array.Empty<Surface>();
        }

        internal sealed class Binding
        {
            public Renderer Renderer;
            public int Submesh, Instance, Base = int.MinValue;
            public Surface Surface;
            public Material Material;
        }

        internal static void Bind(ClassicLibrary.Instance model, Renderer renderer, MeshExtras meta, Material[] materials, Surface[] surfaces, int[] primitives)
        {
            if (!Enabled || surfaces.Length == 0) return;
            if (!_shader) _shader = Resources.Load<Shader>("ClassicCloth");
            if (!_shader) return;
            for (int i = 0; i < primitives.Length; i++)
            {
                var s = surfaces[primitives[i]];
                if (s.Count <= 0) continue;
                var m = new Material(materials[i]);
                int queue = m.renderQueue;
                m.shader = _shader;
                m.renderQueue = queue;
                m.SetFloat("_ClothUV", s.UV);
                materials[i] = m;
                model.Cloth.Add(new Binding { Renderer = renderer, Submesh = i, Instance = (int)(meta.Instance ?? -1), Surface = s, Material = m });
            }
            if (model.Cloth.Count != 0) renderer.sharedMaterials = materials;
        }

        internal static void Unbind(List<Binding> bindings)
        {
            foreach (var item in bindings) UnityEngine.Object.Destroy(item.Material);
            bindings.Clear();
        }

        private readonly Frame[] _frames = { new Frame(), new Frame() };
        private readonly MaterialPropertyBlock _block = new();
        private readonly HashSet<(string model, int instance, int piece, int ps2, int count)> _unmatched = new();
        private Texture2D _texture;
        private Vector4[] _texels = new Vector4[Width * 8];
        private bool[] _matched = new bool[64];
        private long _decoded = -1;
        private string _level;
        private bool _retry;
        private uint _lastTidus = uint.MaxValue;
        public int Updates { get; private set; }
        public int Late { get; private set; }
        public int MovingUpdates { get; private set; }
        public int TidusMovingUpdates { get; private set; }
        /// <summary>
        /// Lane B71: whether a fresh update measures how far each cloth point moved in its character's space (two
        /// inverse matrices a character and two transforms a point; about 1.4 ms an update at kami01 under Mono). Only
        /// the effects self-test reads it (<see cref="MovingUpdates"/>, <see cref="TidusMovingUpdates"/>, Shown's
        /// Moving and MostMoved); without it those stay 0.
        /// </summary>
        internal static bool MeasureMotion { get; set; } =
            GameSettings.Flag("selftest-effects") || GameSettings.Flag("selftest-effects-battle");
        public (int Characters, int Segments, int Vertices, int Weighted, int Moving, float MostMoved, int Unmatched) Shown { get; private set; }

        private Frame Ensure(FfxGame game, uint update, uint keep)
        {
            foreach (var f in _frames) if (f.Valid && f.Update == update) return f;
            var dst = _frames[0].Valid && _frames[0].Update == keep ? _frames[1] : _frames[0];
            return dst.Index(game.ClothInto(update, ref dst.Bytes)) && dst.Update == update ? dst : null;
        }

        internal void Tick(FfxGame game, GameStateView view, StateView3D world, bool rebuild)
        {
            if (!Enabled) return;
            var now = view.Current;
            if (now == null || world.MapLevel != now.World.Level) return;
            Shader.SetGlobalFloat(AlphaId, view.Cut ? 1 : view.Alpha);
            bool fresh = view.Decoded != _decoded;
            if (!fresh && !rebuild && !_retry) return;
            _decoded = view.Decoded;
            if (_level != world.MapLevel)
            {
                foreach (var f in _frames) f.Valid = false;
                _level = world.MapLevel;
            }
            uint priorUpdate = !view.Cut ? view.Previous?.Update ?? now.Update : now.Update;
            var cur = Ensure(game, now.Update, priorUpdate);
            var prev = priorUpdate != now.Update ? Ensure(game, priorUpdate, now.Update) : null;
            _retry = cur == null;
            if (fresh) { Updates++; if (cur == null) Late++; }
            if (cur == null) { cur = prev; prev = null; }
            _last = cur;
            _lastPrev = prev;
            _lastLate = _retry;
            int next = 0, characters = 0, segments = 0, vertices = 0, weighted = 0, moving = 0, unmatched = 0;
            float most = 0;
            bool tidus = false;
            if (cur != null)
            {
                Grow(ref _matched, cur.Segments.Count);
                Array.Clear(_matched, 0, cur.Segments.Count);
            }
            foreach (var f in view.Actors())
            {
                var a = f.Actor;
                var model = world.ActorModel(a.Slot);
                // lane R5 / B85: a body posed away from the game's place (a ragdoll, or a reserve party member staged for
                // its 0xa portrait) is drawn by its skin, not at the game's cloth points (which are in battle world space).
                // lane B116: swapped high-detail field models (c00x -> c10x) have different cloth topology and stay on
                // static skinning (draped rest pose) without matching c00x PS2 cloth segments or polluting _unmatched.
                // lane B173: replacement models (StandInHumanoid / content packs) drive their own cloth chains through
                // ClothChainDriver and never bind classic PS2 cloth vertex surfaces or pollute _unmatched.
                if (model != null && (world.IsModelSwapped(a.Slot)
                    || world.RigView(a.Slot) is { IsReplacement: true }
                    || (model.Cloth.Count != 0 && (world.OverrideOf(a.Slot) is { OwnsRoot: true } || (!f.Shown && world.IsPortraitReserveSlot(a.Slot))))))
                {
                    foreach (var item in model.Cloth)
                    {
                        if (item.Base == int.MinValue) continue;
                        item.Base = int.MinValue;
                        item.Renderer.GetPropertyBlock(_block, item.Submesh);
                        _block.SetVector(BaseId, Vector4.zero);
                        item.Renderer.SetPropertyBlock(_block, item.Submesh);
                    }
                    continue;
                }
                if (model == null || !f.Shown) continue;
                bool any = false;
                if (model.Cloth.Count == 0 && cur == null) continue;
                bool measure = MeasureMotion;
                Matrix4x4 inverse = measure ? GameStateView.FieldTransform(a.World).Matrix.inverse : Matrix4x4.identity;
                Matrix4x4 beforeInverse = measure && f.Previous != null ? GameStateView.FieldTransform(f.Previous.World).Matrix.inverse : inverse;
                if (f.Previous == null || !view.Interpolates(f.Previous, a)) beforeInverse = inverse;
                foreach (var item in model.Cloth)
                {
                    var s = item.Surface;
                    int ci = cur?.Find(a.Slot, item.Instance, s) ?? -1;
                    // Capture and exporter use the same model and piece. When an instance was not
                    // preserved by the export, match those keys and the vertex count alone.
                    int offset = int.MinValue;
                    if (ci >= 0)
                    {
                        _matched[ci] = true;
                        int pi = f.Previous != null && view.Interpolates(f.Previous, a) ? prev?.Find(a.Slot, item.Instance, s) ?? -1 : -1;
                        var c = cur.Segments[ci];
                        var p = pi >= 0 ? prev.Segments[pi] : c;
                        offset = next - s.First;
                        Grow(ref _texels, 2 * (next + c.Count));
                        for (int i = 0; i < c.Count; i++, next++)
                        {
                            Vector3 q = cur.Position(c, i), old = (pi >= 0 ? prev : cur).Position(p, i);
                            float w = cur.Weight(c, i), wb = (pi >= 0 ? prev : cur).Weight(p, i);
                            _texels[2 * next] = Texel(old, wb);
                            _texels[2 * next + 1] = Texel(q, w);
                            if (w <= 0 || !Finite(q)) continue;
                            weighted++;
                            if (!measure || pi < 0 || wb <= 0 || !Finite(old)) continue;
                            float distance = Vector3.Distance(inverse.MultiplyPoint3x4(q), beforeInverse.MultiplyPoint3x4(old));
                            most = Mathf.Max(most, distance);
                            if (distance > .0001f) { moving++; tidus |= a.Model == "c001"; }
                        }
                        any = true; segments++; vertices += c.Count;
                    }
                    if (item.Base != offset)
                    {
                        item.Base = offset;
                        item.Renderer.GetPropertyBlock(_block, item.Submesh);
                        // One extra flag distinguishes a disabled surface from a negative base (First > next).
                        _block.SetVector(BaseId, new Vector4(ci >= 0 ? offset : 0, ci >= 0 ? 1 : 0, 0, 0));
                        item.Renderer.SetPropertyBlock(_block, item.Submesh);
                    }
                }
                if (any) characters++;
                if (cur == null) continue;
                for (int i = 0; i < cur.Segments.Count; i++)
                {
                    var s = cur.Segments[i];
                    if (s.Actor != a.Slot || _matched[i]) continue;
                    unmatched++;
                    if (_unmatched.Add((a.Model, s.Instance, s.Piece, s.Model, s.Count)))
                        UnityEngine.Debug.LogWarning($"ffx cloth: {a.Model}#{a.Slot}: segment of PS2 model {s.Model} piece {s.Piece} ({s.Count} vertices, instance {s.Instance}) matches no surface");
                }
            }
            if (next != 0)
            {
                int rows = (2 * next + Width - 1) / Width;
                if (!_texture || _texture.height < rows)
                {
                    int height = Mathf.NextPowerOfTwo(Mathf.Max(8, rows));
                    Grow(ref _texels, Width * height);
                    if (_texture) UnityEngine.Object.Destroy(_texture);
                    _texture = new Texture2D(Width, height, TextureFormat.RGBAFloat, false, true);
                }
                _texture.SetPixelData(_texels, 0);
                _texture.Apply(false, false);
                Shader.SetGlobalTexture(AtlasId, _texture);
                Shader.SetGlobalFloat(DebugId, DebugCloth ? 1 : 0);
            }
            if (fresh && moving > 0) MovingUpdates++;
            if (tidus && _lastTidus != now.Update) { TidusMovingUpdates++; _lastTidus = now.Update; }
            Shown = (characters, segments, vertices, weighted, moving, most, unmatched);
        }

        /// <summary>
        /// For the checks (<c>--selftest-pose</c>): character <paramref name="slot"/>'s cloth surfaces against the
        /// last frame shown, and the frame's segments for it (allocates).
        /// </summary>
        internal void Describe(int slot, ClassicLibrary.Instance model, System.Text.StringBuilder sb, bool list = true)
        {
            bool full = list;
            var frame = _last;
            int matched = 0;
            var missing = new System.Text.StringBuilder();
            foreach (var item in model.Cloth)
            {
                if (frame != null && frame.Find(slot, item.Instance, item.Surface) >= 0) { matched++; continue; }
                missing.Append($" {item.Surface.Model}/{item.Surface.Piece}x{item.Surface.Count}");
            }
            sb.Append($"{matched} of {model.Cloth.Count} surface(s) matched");
            if (full && missing.Length != 0) sb.Append(" (unmatched model/piece x vertices:").Append(missing).Append(')');
            if (frame == null) { sb.Append("; no cloth frame"); return; }
            int segments = 0, empty = 0, weighted = 0;
            var seen = new System.Text.StringBuilder();
            foreach (var x in frame.Segments)
            {
                if (x.Actor != slot) continue;
                segments++;
                if (x.Count == 0) empty++;
                for (int i = 0; i < x.Count; i++) if (frame.Weight(x, i) > 0) weighted++;
                if (segments <= 24) seen.Append($" {x.Instance}:{x.Model}/{x.Piece}x{x.Count}of{x.MeshVertices}");
            }
            sb.Append($"; frame {frame.Update}: {segments} segment(s), {empty} with no vertices, {weighted} simulated vertices");
            if (full && segments != 0) sb.Append(" (instance:model/piece x cloth vertices of mesh vertices:").Append(seen).Append(')');
        }
        private Frame _last, _lastPrev;
        private bool _lastLate;

        /// <summary>
        /// Lane B173: reads one simulated PS2 cloth vertex of actor <paramref name="slot"/> in world space, blended
        /// between the last two cloth frames at <paramref name="alpha"/>, for <c>ClothMode.Game</c> chains on a
        /// replacement model. Zero allocations.
        /// </summary>
        internal bool TrySamplePoint(int slot, int ps2Model, int ps2Piece, int vertexIndex, float alpha,
            out Vector3 worldPos, out float weight)
        {
            worldPos = default;
            weight = 0f;
            var cur = _last;
            if (cur == null || !cur.Valid || vertexIndex < 0) return false;
            int ci = -1;
            for (int i = 0; i < cur.Segments.Count; i++)
            {
                var s = cur.Segments[i];
                if (s.Actor == slot && s.Model == ps2Model && s.Piece == ps2Piece && vertexIndex < s.Count)
                { ci = i; break; }
            }
            if (ci < 0) return false;
            var c = cur.Segments[ci];
            Vector3 q = cur.Position(c, vertexIndex);
            float w = cur.Weight(c, vertexIndex);
            if (!Finite(q) || float.IsNaN(w) || float.IsInfinity(w)) return false;
            var prev = _lastPrev;
            if (prev != null && prev.Valid && alpha < 1f)
            {
                for (int i = 0; i < prev.Segments.Count; i++)
                {
                    var ps = prev.Segments[i];
                    if (ps.Actor == slot && ps.Model == ps2Model && ps.Piece == ps2Piece && ps.Count == c.Count)
                    {
                        Vector3 pq = prev.Position(ps, vertexIndex);
                        float pw = prev.Weight(ps, vertexIndex);
                        if (Finite(pq) && !float.IsNaN(pw) && !float.IsInfinity(pw))
                        {
                            float t = Mathf.Clamp01(alpha);
                            q = Vector3.Lerp(pq, q, t);
                            w = Mathf.Lerp(pw, w, t);
                        }
                        break;
                    }
                }
            }
            worldPos = q;
            weight = w;
            return true;
        }

        /// <summary>
        /// Lane B173: samples the weighted average world-space motion of actor <paramref name="slot"/>'s simulated PS2
        /// cloth vertices between the last two frames (for auto-bound <c>ClothMode.Game</c> chains without explicit
        /// vertex tables). False when the actor has no simulated cloth segments in the current frame. Zero allocations.
        /// </summary>
        internal bool TrySampleActorClothMotion(int slot, float alpha, out Vector3 deltaWorld, out float maxMove)
        {
            deltaWorld = Vector3.zero;
            maxMove = 0f;
            var cur = _last;
            var prev = _lastPrev;
            if (cur == null || !cur.Valid || prev == null || !prev.Valid) return false;
            Vector3 sum = Vector3.zero;
            float totalW = 0f;
            bool anySeg = false;
            for (int i = 0; i < cur.Segments.Count; i++)
            {
                var c = cur.Segments[i];
                if (c.Actor != slot || c.Count == 0) continue;
                anySeg = true;
                int pi = -1;
                for (int j = 0; j < prev.Segments.Count; j++)
                {
                    var p = prev.Segments[j];
                    if (p.Actor == slot && p.Instance == c.Instance && p.Model == c.Model && p.Piece == c.Piece && p.Count == c.Count)
                    { pi = j; break; }
                }
                if (pi < 0) continue;
                var ps = prev.Segments[pi];
                int step = Math.Max(1, c.Count / 16);
                for (int k = 0; k < c.Count; k += step)
                {
                    float w = cur.Weight(c, k);
                    if (w <= 0f || float.IsNaN(w) || float.IsInfinity(w)) continue;
                    Vector3 q = cur.Position(c, k);
                    Vector3 pq = prev.Position(ps, k);
                    if (!Finite(q) || !Finite(pq)) continue;
                    Vector3 d = q - pq;
                    float m = d.magnitude;
                    if (m > 20f) continue; // ignore warp/cut jumps
                    sum += d * w;
                    totalW += w;
                    if (m > maxMove) maxMove = m;
                }
            }
            if (!anySeg) return false;
            if (totalW > 1e-5f) deltaWorld = sum / totalW;
            return true;
        }

        /// <summary>Per-update cloth summary for one actor (diagnostic trace).</summary>
        internal void TraceActor(int slot, ClassicLibrary.Instance model, Vector3 actorPos, System.Text.StringBuilder sb)
        {
            var cur = _last;
            var prev = _lastPrev;
            sb.Append($"late={(_lastLate ? 1 : 0)} cur={(cur != null ? cur.Update.ToString() : "none")} prev={(prev != null ? prev.Update.ToString() : "none")}");
            if (cur == null) return;
            foreach (var item in model.Cloth)
            {
                var s = item.Surface;
                int ci = cur.Find(slot, item.Instance, s);
                int pi = prev?.Find(slot, item.Instance, s) ?? -1;
                sb.Append($" | surf({item.Instance}:{s.Model}/{s.Piece}x{s.Count} base={item.Base})=");
                if (ci < 0) { sb.Append("UNMATCHED"); continue; }
                var c = cur.Segments[ci];
                int wPos = 0, wZero = 0, nonFin = 0;
                float maxDist = 0, maxJump = 0;
                Vector3 cmin = new(float.MaxValue, float.MaxValue, float.MaxValue), cmax = new(float.MinValue, float.MinValue, float.MinValue);
                var p = pi >= 0 ? prev.Segments[pi] : default;
                for (int i = 0; i < c.Count; i++)
                {
                    var q = cur.Position(c, i);
                    float w = cur.Weight(c, i);
                    if (!Finite(q) || float.IsNaN(w) || float.IsInfinity(w)) { nonFin++; continue; }
                    if (w > 0)
                    {
                        wPos++;
                        cmin = Vector3.Min(cmin, q);
                        cmax = Vector3.Max(cmax, q);
                        float d = Vector3.Distance(q, actorPos);
                        if (d > maxDist) maxDist = d;
                        if (pi >= 0)
                        {
                            var o = prev.Position(p, i);
                            float ow = prev.Weight(p, i);
                            if (Finite(o) && ow > 0) maxJump = Mathf.Max(maxJump, Vector3.Distance(q, o));
                        }
                    }
                    else wZero++;
                }
                var tPos = item.Renderer.transform.position;
                var b = item.Renderer.bounds;
                if (wPos == 0) { cmin = Vector3.zero; cmax = Vector3.zero; }
                sb.Append($"ok(w>0:{wPos},w0:{wZero},nan:{nonFin},prev:{(pi >= 0 ? 1 : 0)},dRoot:{maxDist:F2},jump:{maxJump:F2},t:{tPos:F2},bSize:{b.size.magnitude:F2},cMin:{cmin:F2},cMax:{cmax:F2})");
            }
        }

        private static Vector4 Texel(Vector3 p, float w) => Finite(p) && !float.IsNaN(w) && !float.IsInfinity(w) ? new Vector4(p.x, p.y, p.z, w) : Vector4.zero;
        private static bool Finite(Vector3 p) => !float.IsNaN(p.x + p.y + p.z) && !float.IsInfinity(p.x + p.y + p.z);
        public void Dispose() { if (_texture) UnityEngine.Object.Destroy(_texture); }
    }
}
