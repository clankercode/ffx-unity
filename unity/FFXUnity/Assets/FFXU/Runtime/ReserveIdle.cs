#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Mathematics;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B145: the idle a party member out of the battle plays on the swap screen (Change, 0xa). The game
    /// poses only the characters in the battle; a reserve member keeps whatever it was doing in the field, or
    /// nothing, so FFXU plays the member's own motion clip itself (read from the archive by
    /// <c>ffxu_classic_motion_clip</c>), blended between the clip's frames by real time at the game's speed.
    /// </summary>
    internal static class ReserveIdle
    {
        /// <summary>
        /// Each party model's battle idle: the motion it plays from the battle's start and goes back to after its
        /// turn (<c>.chr</c> slot 1 system motion <c>0x10</c>, in <c>resident1.mgrp</c>, verified live against
        /// active battle actors).
        /// </summary>
        internal static int BattleIdle(string model) => model switch
        {
            "c001" => 0x109e, // Tidus
            "c002" => 0x1047, // Yuna
            "c003" => 0x1000, // Auron
            "c004" => 0x1006, // Kimahri
            "c005" => 0x1011, // Wakka
            "c006" => 0x1003, // Lulu
            "c007" => 0x1000, // Rikku
            "c008" => 0x1000, // Seymour
            _ => -1,
        };

        /// <summary>
        /// Lane B252: any model's battle idle, the party table first (verified live), then the one the model's own
        /// <c>.chr</c> names (aeons, monsters; read once per model and kept; <see cref="TryIdleOf"/> reads it off the main thread). -1 when none.
        /// </summary>
        internal static int IdleOf(string model)
        {
            int known = BattleIdle(model);
            if (known >= 0) return known;
            lock (Sync)
                if (ChrIdles.TryGetValue(model, out int kept)) return kept;
            int idle = ReadIdle(model);
            lock (Sync) PutIdleLocked(model, idle);
            return idle;
        }

        /// <summary>
        /// <see cref="IdleOf"/> without blocking the main thread: false while the <c>.chr</c> is read on a worker
        /// (a menu opening never waits on the archive).
        /// </summary>
        internal static bool TryIdleOf(string model, out int idle)
        {
            idle = BattleIdle(model);
            if (idle >= 0) return true;
            lock (Sync)
            {
                if (ChrIdles.TryGetValue(model, out idle)) return true;
                if (!IdlesInFlight.Add(model)) return false;
            }
            int gen = _generation;
            FrameWorkers.Run(() =>
            {
                int read;
                try { read = ReadIdle(model); }
                catch (Exception) { read = -1; }
                lock (Sync)
                {
                    IdlesInFlight.Remove(model);
                    if (gen == _generation) PutIdleLocked(model, read);
                }
            });
            idle = -1;
            return false;
        }

        private static int ReadIdle(string model)
        {
            int read = IdleReadOverride != null ? IdleReadOverride(model) : Interop.FfxGame.ClassicBattleIdle(model);
            return read >= 0x1000 && read <= 0xffff ? read : -1;
        }

        private static void PutIdleLocked(string model, int idle)
        {
            if (ChrIdles.Count >= MaxCacheEntries && !ChrIdles.ContainsKey(model)) ChrIdles.Clear();
            ChrIdles[model] = idle;
        }

        /// <summary>
        /// The motions to try for a reserve member, best first: its battle idle, then the motion the game left on
        /// the actor (the field idle it stood in before the battle). The caller falls back to the rest pose.
        /// </summary>
        internal static void Candidates(string model, uint actorMotion, List<int> into)
        {
            into.Clear();
            int battle = IdleOf(model);
            if (battle >= 0) into.Add(battle);
            int own = (int)(actorMotion & 0xffff);
            // a motion id is `character << 16 | number`; only the actor's own character's motions are in its groups
            if (own != 0 && own != battle && actorMotion >> 16 == CharacterId(model)) into.Add(own);
        }

        /// <summary>A model name's character id (<c>kind &lt;&lt; 12 | number</c>): c001 is 1, m009 0x1009; -1 unknown.</summary>
        internal static int CharacterId(string model)
        {
            if (model.StartsWith("x2_", StringComparison.OrdinalIgnoreCase)) model = model.Substring(3);
            if (model.Length != 4) return -1;
            int kind = model[0] switch { 'c' => 0, 'm' => 1, 'n' => 2, 's' => 3, 'w' => 4, 'f' => 5, 'k' => 6, _ => -1 };
            if (kind < 0 || !int.TryParse(model.AsSpan(1), out int number)) return -1;
            return kind << 12 | number;
        }

        /// <summary>One motion clip: per frame, per PS2 bone, the local pose (translation, rotation, scale).</summary>
        internal sealed class Clip
        {
            internal const int Stride = 10;
            public readonly int Frames, Bones;
            public readonly float Fps;
            public readonly float[] Values;
            /// <summary>Which motion this is (for the log and the report).</summary>
            public int Motion;
            /// <summary>0 the battle idle, 1 the field idle the actor stood in.</summary>
            public int Kind;

            public Clip(int frames, int bones, float fps, float[] values)
            { Frames = frames; Bones = bones; Fps = fps; Values = values; }

            /// <summary>The seconds one loop takes.</summary>
            public float Length => Frames / Fps;

            /// <summary>The bytes <c>ffxu_classic_motion_clip</c> gives (u32 frames, u32 bones, f32 fps, then the floats), in Unity's space.</summary>
            internal static Clip? Parse(byte[] bytes)
            {
                if (bytes.Length < 12) return null;
                int frames = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(0));
                int bones = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4));
                float fps = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8)));
                if (frames <= 0 || bones <= 0 || frames > 100_000 || bones > 1024 || !(fps > 0.5f && fps < 1000f)) return null;
                long count = (long)frames * bones * Stride;
                if (bytes.Length != 12 + count * 4) return null;
                var values = new float[count];
                Buffer.BlockCopy(bytes, 12, values, 0, (int)count * 4);
                for (int i = 0; i < values.Length; i++) if (!float.IsFinite(values[i])) return null;
                // the export is in glTF's right-handed space; the models came in through glTFast, which mirrors X:
                // a position (-x, y, z), a rotation (x, -y, -z, w), the same as every SkeletonNode_ it imported
                for (int o = 0; o < values.Length; o += Stride)
                {
                    values[o] = -values[o];
                    values[o + 4] = -values[o + 4];
                    values[o + 5] = -values[o + 5];
                }
                return new Clip(frames, bones, fps, values);
            }

            /// <summary>
            /// Bone <paramref name="bone"/>'s pose at <paramref name="seconds"/> into the loop: the two frames around it
            /// blended (positions and scales linearly, rotations by shortest-path slerp), the last frame blending back
            /// into the first so the loop has no seam.
            /// </summary>
            internal void Sample(int bone, float seconds, out Vector3 position, out Quaternion rotation, out Vector3 scale)
            {
                float f = Frame(seconds);
                int a = (int)f;
                float t = f - a;
                int b = a + 1 >= Frames ? 0 : a + 1;
                int ia = (a * Bones + bone) * Stride, ib = (b * Bones + bone) * Stride;
                var v = Values;
                var pa = new float3(v[ia], v[ia + 1], v[ia + 2]);
                var pb = new float3(v[ib], v[ib + 1], v[ib + 2]);
                var qa = new quaternion(v[ia + 3], v[ia + 4], v[ia + 5], v[ia + 6]);
                var qb = new quaternion(v[ib + 3], v[ib + 4], v[ib + 5], v[ib + 6]);
                var sa = new float3(v[ia + 7], v[ia + 8], v[ia + 9]);
                var sb = new float3(v[ib + 7], v[ib + 8], v[ib + 9]);
                bool snapA = PoseBlend.NeedsSnapDet(sa.x * sa.y * sa.z);
                bool snapB = PoseBlend.NeedsSnapDet(sb.x * sb.y * sb.z);
                PoseBlend.BlendTRS(pa, qa, sa, snapA, pb, qb, sb, snapB, t, out var p, out var r, out var s, out _);
                position = p;
                rotation = r;
                scale = s;
            }

            /// <summary>The fractional frame at <paramref name="seconds"/>, wrapped into the loop.</summary>
            internal float Frame(float seconds)
            {
                if (!float.IsFinite(seconds)) seconds = 0;
                float f = seconds * Fps % Frames;
                if (f < 0) f += Frames;
                return f >= Frames ? 0 : f;
            }
        }

        /// <summary>
        /// Smooth, speed-aware, pause-aware clock for reserve battle idles: blends <c>Snapshot.GameTime</c> between
        /// updates (so ×2/×4 folded updates advance at true game speed with no 30 Hz stepping) and freezes while the
        /// game's own pause or Esc menu is open.
        /// </summary>
        internal struct Clock
        {
            private double _elapsed;
            private double _lastGameTime;
            private bool _anchored;

            internal double Seconds => _elapsed;

            internal void Detach() => _anchored = false;

            internal double Advance(double prevGameTime, double curGameTime, bool blend, float alpha, bool paused)
            {
                if (!double.IsFinite(curGameTime)) return _elapsed;
                double gt = blend && double.IsFinite(prevGameTime) && curGameTime >= prevGameTime && curGameTime - prevGameTime < 1.0
                    ? prevGameTime + (curGameTime - prevGameTime) * Math.Clamp((double)alpha, 0.0, 1.0)
                    : curGameTime;
                if (!_anchored)
                {
                    _lastGameTime = gt;
                    _anchored = true;
                    return _elapsed;
                }
                double delta = gt - _lastGameTime;
                _lastGameTime = gt;
                if (!paused && delta > 0.0)
                    _elapsed += Math.Min(delta, 0.5);
                return _elapsed;
            }
        }

        internal const int MaxCacheEntries = 64;
        private static readonly object Sync = new();
        /// <summary>By the model a clip is for, whose motion it is and its number: two models that borrow one skeleton's motion
        /// each have it in the order of their own bones.</summary>
        private static readonly Dictionary<(string Wearer, string Owner, int Motion), Clip?> Cache = new();
        private static readonly HashSet<(string Wearer, string Owner, int Motion)> InFlight = new();
        private static int _generation;
        private static readonly List<int> Tried = new(4);
        /// <summary>For the checks and the report: the clip each model got last ("c001 0x109e battle", or "rest").</summary>
        internal static readonly Dictionary<string, string> Chosen = new();
        /// <summary>For the tests: replaces the archive read (model, motion) → bytes synchronously.</summary>
        internal static Func<string, int, byte[]>? ReadOverride;
        /// <summary>For the tests: replaces the background archive read used by <see cref="TryFor"/>.</summary>
        internal static Func<string, int, byte[]>? AsyncReadOverride;
        /// <summary>For the tests: replaces the archive read of a motion a model borrows, (wearer, owner, motion) → bytes, synchronously.</summary>
        internal static Func<string, string, int, byte[]>? WornReadOverride;
        /// <summary>For the tests: replaces the <c>.chr</c> idle read (model → motion, -1 none).</summary>
        internal static Func<string, int>? IdleReadOverride;
        private static readonly Dictionary<string, int> ChrIdles = new();
        private static readonly HashSet<string> IdlesInFlight = new();
        internal static int CacheCount { get { lock (Sync) return Cache.Count; } }

        private static void PutLocked((string Wearer, string Owner, int Motion) key, Clip? clip)
        {
            if (Cache.Count >= MaxCacheEntries && !Cache.ContainsKey(key))
                Cache.Clear();
            Cache[key] = clip;
        }

        /// <summary>
        /// Reads <paramref name="owner"/>'s motion for <paramref name="wearer"/>'s bones: its own as it is, a borrowed one in the
        /// order of the bones of the model that borrows it.
        /// </summary>
        private static byte[] ReadWorn(string wearer, string owner, int motion, Func<string, int, byte[]>? own)
        {
            if (wearer == owner) return own != null ? own(owner, motion) : Interop.FfxGame.ClassicMotionClip(owner, motion);
            return WornReadOverride != null ? WornReadOverride(wearer, owner, motion) : Interop.FfxGame.ClassicMotionClipFor(wearer, owner, motion);
        }

        private static void LoadAsync(string wearer, string owner, int motion, int kind, int generation, Func<string, int, byte[]>? own)
        {
            Clip? clip = null;
            try
            {
                clip = Clip.Parse(ReadWorn(wearer, owner, motion, own));
                if (clip != null) { clip.Motion = motion; clip.Kind = kind; }
            }
            catch (Exception)
            {
                clip = null;
            }
            lock (Sync)
            {
                var key = (wearer, owner, motion);
                InFlight.Remove(key);
                if (generation != _generation) return;
                PutLocked(key, clip);
            }
        }

        /// <summary>
        /// Non-blocking lookup for the main thread: returns true when a clip (or null for rest pose) is ready, or
        /// false while a candidate is being read from the archive on a background thread (avoiding a main-thread
        /// hitch when the swap screen first opens).
        /// </summary>
        internal static bool TryFor(string model, uint actorMotion, out Clip? clip)
        {
            if (ReadOverride != null) { clip = For(model, actorMotion); return true; }
            if (!TryIdleOf(model, out _)) { clip = null; return false; }
            Candidates(model, actorMotion, Tried);
            for (int k = 0; k < Tried.Count; k++)
            {
                int motion = Tried[k];
                var key = (model, model, motion);
                bool found;
                lock (Sync)
                {
                    found = Cache.TryGetValue(key, out clip);
                    if (!found)
                    {
                        if (InFlight.Add(key))
                        {
                            int kind = k == 0 && IdleOf(model) == motion ? 0 : 1;
                            int gen = _generation;
                            var own = AsyncReadOverride;
                            FrameWorkers.Run(() => LoadAsync(model, model, motion, kind, gen, own));
                        }
                        clip = null;
                        return false;
                    }
                }
                if (clip != null)
                {
                    Note(model, $"{model} 0x{clip.Motion:x4} {(clip.Kind == 0 ? "battle idle" : "field idle")}");
                    return true;
                }
            }
            Note(model, $"{model} rest pose (no idle clip)");
            clip = null;
            return true;
        }

        /// <summary>
        /// Lane B514: one named motion of <paramref name="model"/> without blocking the main thread (the walking model's
        /// own field moves): true with the clip (null when the archive has none) once read, false while it is read on a
        /// worker. Kept in the same session cache as the idles.
        /// </summary>
        internal static bool TryClip(string model, int motion, out Clip? clip) => TryClip(model, model, motion, out clip);

        /// <summary>
        /// <see cref="TryClip(string, int, out Clip?)"/> of <paramref name="owner"/> for <paramref name="wearer"/>, a model that
        /// borrows its motions (the same model: its own). The clip has a pose for each bone of the wearer, in its own order.
        /// </summary>
        internal static bool TryClip(string wearer, string owner, int motion, out Clip? clip)
        {
            var key = (wearer, owner, motion);
            lock (Sync)
            {
                if (Cache.TryGetValue(key, out clip)) return true;
                if (wearer == owner ? ReadOverride != null : WornReadOverride != null)
                {
                    clip = Clip.Parse(ReadWorn(wearer, owner, motion, ReadOverride));
                    if (clip != null) { clip.Motion = motion; clip.Kind = 1; }
                    PutLocked(key, clip);
                    return true;
                }
                if (InFlight.Add(key))
                {
                    Read(wearer, owner, motion, _generation);
                }
            }
            clip = null;
            return false;
        }

        // a method of its own: its closure is made only when a read starts, not on every call
        private static void Read(string wearer, string owner, int motion, int generation)
        {
            var own = AsyncReadOverride;
            FrameWorkers.Run(() => LoadAsync(wearer, owner, motion, 1, generation, own));
        }

        /// <summary>
        /// The clip a reserve member plays, or null for the rest pose: the first of <see cref="Candidates"/> the
        /// archive has. Each (model, motion) is read once and kept for the session (a clip is 30-120 KB).
        /// </summary>
        internal static Clip? For(string model, uint actorMotion)
        {
            Candidates(model, actorMotion, Tried);
            for (int k = 0; k < Tried.Count; k++)
            {
                var key = (model, model, Tried[k]);
                Clip? clip;
                bool found;
                lock (Sync) found = Cache.TryGetValue(key, out clip);
                if (!found)
                {
                    byte[] bytes = ReadOverride != null ? ReadOverride(model, Tried[k]) : Interop.FfxGame.ClassicMotionClip(model, Tried[k]);
                    clip = Clip.Parse(bytes);
                    if (clip != null) { clip.Motion = Tried[k]; clip.Kind = k == 0 && IdleOf(model) == Tried[k] ? 0 : 1; }
                    lock (Sync) PutLocked(key, clip);
                }
                if (clip != null)
                {
                    Note(model, $"{model} 0x{clip.Motion:x4} {(clip.Kind == 0 ? "battle idle" : "field idle")}");
                    return clip;
                }
            }
            Note(model, $"{model} rest pose (no idle clip)");
            return null;
        }

        private static void Note(string model, string what)
        {
            if (Chosen.TryGetValue(model, out var was) && was == what) return;
            Chosen[model] = what;
            Debug.Log($"ffx reserve idle: {what}");
        }

        /// <summary>For the tests.</summary>
        internal static void ResetForTests()
        {
            lock (Sync) { _generation++; Cache.Clear(); InFlight.Clear(); ChrIdles.Clear(); IdlesInFlight.Clear(); }
            Chosen.Clear();
            ReadOverride = null;
            WornReadOverride = null;
            IdleReadOverride = null;
            AsyncReadOverride = null;
        }
    }
}
