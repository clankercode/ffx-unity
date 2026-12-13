// FFXU (lane B36, smooth-3d): the motion of every drawn thing, frame by frame, to find what still steps.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace FFXU.Runtime.Effects
{
    /// <summary>
    /// <c>--frames-movers</c> (with <c>--selftest-game-frames</c>): each drawn frame, where each thing is drawn: every
    /// map object part (by object id), every character's root and the middle of its skin's bones (by slot and model),
    /// and every effect draw (by its instance key and n-th draw, the positions drawn). After the measurement, per thing
    /// that moved: its frames, how far it went, and the step measure (<see cref="GameFramesTest.StillShare"/>: the share
    /// of its moving frames in which it stood still; about half at 60 fps when it moves once a 30 Hz update). Written to
    /// <c>DIR/LABEL-movers.csv</c> (one row per thing, worst first) and <c>DIR/LABEL-tracks.csv</c> (the drawn place of
    /// the movers frame by frame, for the sheets).
    /// </summary>
    internal sealed class GameFramesMovers
    {
        private readonly Dictionary<string, List<Vector3>> _tracks = new();
        private readonly Dictionary<string, string> _kinds = new();
        private int _frame;
        private static readonly Vector3 Absent = new(float.NaN, float.NaN, float.NaN);
        private readonly Dictionary<ulong, int> _nth = new();
        private readonly Dictionary<Transform, Transform[]> _bones = new();
        // every renderer in the scene (refreshed once a second), by its path: what the kinds above miss
        private Renderer[] _renderers = Array.Empty<Renderer>();
        private readonly Dictionary<Renderer, string> _paths = new();
        private readonly HashSet<Renderer> _known = new();
        private double _listed = double.NegativeInfinity;

        private void Add(string name, string kind, Vector3 at)
        {
            if (!_tracks.TryGetValue(name, out var list))
            {
                _tracks.Add(name, list = new List<Vector3>(_frame + 64));
                _kinds[name] = kind;
            }
            while (list.Count < _frame) list.Add(Absent);
            list.Add(at);
        }

        /// <summary>Records this drawn frame (call once a frame, after the views have drawn it).</summary>
        internal void Frame(GameStateView view, StateView3D? world, EffectDrawView? draw)
        {
            _known.Clear();
            if (world != null)
            {
                foreach (var part in world.MapParts)
                {
                    if (part.Renderer) _known.Add(part.Renderer);
                    if (part.Meta.ObjId is not long id || !part.Renderer || !part.Renderer.enabled) continue;
                    Add($"obj{id}/{part.Renderer.name}", "object", part.Renderer.transform.position);
                }
                if (view.Current is { } s)
                    foreach (var a in s.Actors)
                    {
                        var root = world.ActorRoot(a.Slot);
                        if (root == null || !root.gameObject.activeInHierarchy) continue;
                        string name = $"chr{a.Slot}:{a.Model}";
                        Add(name + "/root", "character root", root.position);
                        if (world.ActorModel(a.Slot) is { } inst)
                        {
                            Add(name + "/bones", "character bones", BoneMiddle(inst, world.RigView(a.Slot)));
                            foreach (var p in inst.Parts) if (p.Renderer) _known.Add(p.Renderer);
                        }
                    }
            }
            // anything else drawn that moves: a renderer of no map part or character (its bounds' centre)
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _listed > 1)
            {
                _listed = now;
                _renderers = UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None);
            }
            foreach (var r in _renderers)
            {
                if (!r || !r.enabled || !r.gameObject.activeInHierarchy || _known.Contains(r)) continue;
                if (!_paths.TryGetValue(r, out var path)) _paths[r] = path = PathOf(r.transform);
                Add(path, "other renderer", r.bounds.center);
            }
            if (draw != null && draw.Capture is { } capture && capture.Draws.Count > 0)
            {
                var drawn = draw.DrawnPositions;
                _nth.Clear();
                foreach (var d in capture.Draws)
                {
                    _nth.TryGetValue(d.Key, out int n); _nth[d.Key] = n + 1;
                    int visible = d.VisibleVertices;
                    if (visible <= 0) continue;
                    Vector3 sum = Vector3.zero;
                    int count = 0;
                    for (int k = 0; k < visible; k++)
                    {
                        var p = drawn[d.First + k];
                        if (!EffectDrawView.ValidPoint(p)) continue;
                        sum += p; count++;
                    }
                    if (count > 0) Add($"fx{d.Key:x}#{n}:{visible}", "effect draw", sum / count);
                }
            }
            _frame++;
        }

        private static string PathOf(Transform t)
        {
            var sb = new StringBuilder(t.name);
            for (var p = t.parent; p != null; p = p.parent) sb.Insert(0, p.name + "/");
            return "r:" + sb.Replace(",", ";");
        }

        private readonly List<SkinnedMeshRenderer> _rigSkins = new(8);

        private Vector3 BoneMiddle(ClassicLibrary.Instance inst, Animation.IRigView? rig)
        {
            var key = inst.Root.transform;
            if (!_bones.TryGetValue(key, out var bones))
            {
                var list = new List<Transform>();
                if (rig != null)
                {
                    _rigSkins.Clear();
                    rig.SkinnedRenderers(_rigSkins);
                    for (int s = 0; s < _rigSkins.Count; s++)
                        if (_rigSkins[s] != null)
                            foreach (var b in _rigSkins[s].bones) if (b != null && !list.Contains(b)) list.Add(b);
                    _rigSkins.Clear();
                }
                else
                {
                    foreach (var p in inst.Parts)
                        if (p.Renderer is SkinnedMeshRenderer skin)
                            foreach (var b in skin.bones) if (b != null && !list.Contains(b)) list.Add(b);
                }
                if (list.Count == 0)
                    foreach (var p in inst.Parts) if (p.Renderer) list.Add(p.Renderer.transform);
                _bones[key] = bones = list.ToArray();
            }
            Vector3 sum = Vector3.zero;
            int n = 0;
            foreach (var b in bones) if (b) { sum += b.position; n++; }
            return n > 0 ? sum / n : Vector3.zero;
        }

        /// <summary>One thing's motion: present frames, moving frames, still among them, its path's length.</summary>
        internal readonly struct Motion
        {
            public readonly string Name, Kind;
            public readonly int Present, Moving, Still, First, Last;
            public readonly float Travel;
            public Motion(string name, string kind, int present, int moving, int still, float travel, int first = -1, int last = -1)
            { Name = name; Kind = kind; Present = present; Moving = moving; Still = still; Travel = travel; First = first; Last = last; }
            public float Share => Moving > 0 ? (float)Still / Moving : 0;
        }

        /// <summary>The step measure of one track over its runs of present frames (a gap ends a run).</summary>
        internal static Motion Measure(string name, string kind, IReadOnlyList<Vector3> values, float epsilon = 1e-3f)
        {
            int present = 0, moving = 0, still = 0, first = -1, last = -1;
            float travel = 0;
            var run = new List<Vector3>();
            void Flush()
            {
                if (run.Count == 0) return;
                var (s, m) = GameFramesTest.StillShare(run, epsilon);
                still += s; moving += m;
                for (int i = 1; i < run.Count; i++)
                {
                    float d = Vector3.Distance(run[i], run[i - 1]);
                    // a jump far bigger than the rest is a cut or a warp, not travel
                    if (d < 50f) travel += d;
                }
                run.Clear();
            }
            for (int i = 0; i < values.Count; i++)
            {
                var v = values[i];
                if (float.IsNaN(v.x)) { Flush(); continue; }
                present++;
                if (first < 0) first = i;
                last = i;
                run.Add(v);
            }
            Flush();
            return new Motion(name, kind, present, moving, still, travel, first, last);
        }

        /// <summary>Writes the two files and returns a one-line summary per kind (worst share first).</summary>
        internal string Write(string dir, string label)
        {
            var motions = new List<Motion>();
            foreach (var kv in _tracks)
            {
                while (kv.Value.Count < _frame) kv.Value.Add(Absent);
                var m = Measure(kv.Key, _kinds[kv.Key], kv.Value);
                if (m.Moving >= 6 && m.Travel > .05f) motions.Add(m);
            }
            motions.Sort((a, b) => b.Share != a.Share ? b.Share.CompareTo(a.Share) : b.Travel.CompareTo(a.Travel));
            var sb = new StringBuilder("name,kind,present,moving,still,still_share,travel,first,last\n");
            foreach (var m in motions)
                sb.Append(m.Name).Append(',').Append(m.Kind).Append(',').Append(m.Present).Append(',').Append(m.Moving).Append(',')
                    .Append(m.Still).Append(',').Append(F(m.Share)).Append(',').Append(F(m.Travel)).Append(',').Append(m.First)
                    .Append(',').Append(m.Last).Append('\n');
            File.WriteAllText(Path.Combine(dir, label + "-movers.csv"), sb.ToString());
            // the drawn place of up to 24 movers, the furthest travelled of each kind first
            var picked = new List<Motion>();
            var byTravel = new List<Motion>(motions);
            byTravel.Sort((a, b) => b.Travel.CompareTo(a.Travel));
            foreach (var kind in new[] { "object", "character root", "character bones", "effect draw", "other renderer" })
            {
                int n = 0;
                foreach (var m in byTravel) if (m.Kind == kind && n < 6) { picked.Add(m); n++; }
            }
            // --frames-track=A,B: every mover whose name starts with one of these too (up to 48 more; Baaj's rocks)
            if (GameSettings.Arg("frames-track") is { Length: > 0 } wanted)
            {
                int n = 0;
                foreach (var m in byTravel)
                {
                    if (n >= 48) break;
                    if (picked.Contains(m)) continue;
                    foreach (var prefix in wanted.Split(','))
                        if (prefix.Length > 0 && m.Name.StartsWith(prefix, StringComparison.Ordinal)) { picked.Add(m); n++; break; }
                }
            }
            var t = new StringBuilder("frame");
            foreach (var m in picked) t.Append(',').Append(m.Name).Append("_x,").Append(m.Name).Append("_y,").Append(m.Name).Append("_z");
            t.Append('\n');
            for (int f = 0; f < _frame; f++)
            {
                t.Append(f);
                foreach (var m in picked)
                {
                    var v = _tracks[m.Name][f];
                    if (float.IsNaN(v.x)) t.Append(",,,");
                    else t.Append(',').Append(F(v.x)).Append(',').Append(F(v.y)).Append(',').Append(F(v.z));
                }
                t.Append('\n');
            }
            File.WriteAllText(Path.Combine(dir, label + "-tracks.csv"), t.ToString());
            // per kind: movers, how many step (still in over a third of their moving frames), the worst
            var line = new StringBuilder(" movers:");
            foreach (var kind in new[] { "object", "character root", "character bones", "effect draw", "other renderer" })
            {
                int all = 0, stepping = 0, still = 0, moving = 0;
                string worst = "";
                foreach (var m in motions)
                {
                    if (m.Kind != kind) continue;
                    all++; still += m.Still; moving += m.Moving;
                    if (m.Share > 1f / 3) { stepping++; if (worst.Length == 0) worst = $" (worst {m.Name} {m.Share:P0})"; }
                }
                line.Append(FormattableString.Invariant($" {kind}s {all}, stepping {stepping}, still in {still} of {moving} moving frame(s){worst};"));
            }
            return line.ToString();
        }

        private static string F(double v) => v.ToString("0.#####", CultureInfo.InvariantCulture);
    }
}
