// FFXU (lane B172, anim-clip-overrides): the clip registry by the game's motion id (spec 2026-12-07 §4.3, §4.6).
// Pure C# (MIT OR Apache-2.0).
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using Unity.Collections;
using Unity.Mathematics;

namespace FFXU.Runtime.Animation
{
    /// <summary>
    /// Which game motions a pack replaces (spec §4.3). A registration is a game motion → a clip on the canonical person
    /// rig, with a cross-fade length, a bone mask and a loop flag. The key is the whole <c>Actor.Motion</c>,
    /// <c>character &lt;&lt; 16 | number</c>, the two halves the spec names: <c>"c001:0x1040"</c> is character c001's
    /// motion 0x1040 (0x00011040), whoever plays it (NPCs play shared sets: n172 plays <c>k004</c>'s 0x60041027). Registrations are copied once
    /// into one <see cref="NativeArray{T}"/> of rotations (<see cref="Native"/>); the Burst job reads only that. Main
    /// thread only. With nothing registered (<see cref="Count"/> 0) the pose path does no work for it at all.
    /// </summary>
    internal static class ClipOverrides
    {
        /// <summary>The most registrations at once (all mods together), and the most rotation keys they hold.</summary>
        public const int MaxRegistrations = 256;
        public const int MaxKeys = 1 << 20;

        internal sealed class Registration
        {
            public int Id;
            public string Owner = "";
            /// <summary>The motion's character (<c>"c001"</c>), lower case, and the whole <c>Actor.Motion</c>.</summary>
            public string Model = "";
            public ushort Number;
            public uint Motion;
            public AnimClip Clip = null!;
            public bool Loop;
            /// <summary>Cross-fade length in game frames (1/30 s) when entering or leaving; 0: the game's own hokan.</summary>
            public int Blend;
            /// <summary>Canonical bones that take the clip; null: every track of the clip.</summary>
            public HashSet<string>? Mask;
            /// <summary>Where the clip's rotations start in <see cref="Native"/> (valid after <see cref="EnsureNative"/>).</summary>
            public int Start;
            /// <summary>Per shown rig: each bone's track (or -1), cached once.</summary>
            public readonly Dictionary<RetargetRig, int[]> Tracks = new Dictionary<RetargetRig, int[]>();
        }

        private static readonly List<Registration> All = new List<Registration>();
        private static readonly Dictionary<uint, Registration> ByKey = new Dictionary<uint, Registration>();
        private static int _nextId = 1, _keys;
        private static NativeArray<quaternion> _native;
        private static bool _nativeDirty, _quitHooked;

        private static void FreeNative()
        {
            if (_native.IsCreated) _native.Dispose();
            _nativeDirty = true;
        }

        /// <summary>Goes up on every change (the batch rebuilds what it caches).</summary>
        public static int Version { get; private set; }
        public static int Count => All.Count;
        public static IReadOnlyList<Registration> Registrations => All;

        /// <summary>Lane B172: tests and the self-test set this to see overrides in the Classic look too (never in play).</summary>
        internal static bool AllowInClassic;

        /// <summary>
        /// Registers <paramref name="clip"/> for <paramref name="model"/>'s motion <paramref name="number"/>. A later
        /// registration of the same key replaces an earlier one of the same owner and keeps its id; another owner's is
        /// refused. Returns the id (&gt; 0) or 0 with <paramref name="error"/>.
        /// </summary>
        public static int Register(string owner, string model, ushort number, AnimClip clip, bool loop, int blend,
            IReadOnlyCollection<string>? mask, out string error)
        {
            model = model.ToLowerInvariant();
            uint character = CharacterOfModel(model);
            if (character == 0) { error = $"'{model}' is not a character such as c001"; return 0; }
            uint motion = character << 16 | number;
            if (blend < 0 || blend > 240) { error = "blend must be 0..240 game frames"; return 0; }
            HashSet<string>? m = null;
            if (mask != null)
            {
                m = new HashSet<string>(StringComparer.Ordinal);
                foreach (var b in mask)
                {
                    if (clip.Track(b) < 0) { error = $"mask bone '{b}' has no track in the clip"; return 0; }
                    m.Add(b);
                }
                if (m.Count == 0) { error = "the mask names no bone"; return 0; }
            }
            ByKey.TryGetValue(motion, out var old);
            if (old != null && old.Owner != owner)
            {
                error = $"{model}:0x{number:x4} is already replaced by mod {old.Owner}";
                return 0;
            }
            int keys = _keys - (old?.Clip.Rotations.Length ?? 0) + clip.Rotations.Length;
            if (old == null && All.Count >= MaxRegistrations) { error = $"{MaxRegistrations} clip overrides at most"; return 0; }
            if (keys > MaxKeys) { error = $"the clips hold over {MaxKeys} rotation keys together"; return 0; }
            // the same mod's replacement keeps its id: one registration per key, one handle for the mod to clear
            int id = old != null ? old.Id : _nextId++;
            if (old != null) Remove(old);
            var r = new Registration
            {
                Id = id, Owner = owner, Model = model, Number = number, Motion = motion, Clip = clip, Loop = loop, Blend = blend, Mask = m,
            };
            All.Add(r);
            ByKey[motion] = r;
            _keys += clip.Rotations.Length;
            _nativeDirty = true;
            Version++;
            error = "";
            return r.Id;
        }

        public static bool Clear(string owner, int id)
        {
            foreach (var r in All)
                if (r.Id == id && r.Owner == owner) { Remove(r); return true; }
            return false;
        }

        /// <summary>Every registration of <paramref name="owner"/> goes (a mod reloads or stops). How many went.</summary>
        public static int ClearOwner(string owner)
        {
            int n = 0;
            for (int i = All.Count - 1; i >= 0; i--)
                if (All[i].Owner == owner) { Remove(All[i]); n++; }
            return n;
        }

        private static void Remove(Registration r)
        {
            All.Remove(r);
            ByKey.Remove(r.Motion);
            _keys -= r.Clip.Rotations.Length;
            _nativeDirty = true;
            Version++;
        }

        /// <summary>The registration for what <paramref name="a"/> plays now, or null (the dictionary lookup only).</summary>
        public static Registration? For(Actor a) => For(a.Motion);

        public static Registration? For(uint motion) =>
            All.Count != 0 && ByKey.TryGetValue(motion, out var r) ? r : null;

        /// <summary>Every clip's rotations in one native array (copied again only after a change).</summary>
        public static NativeArray<quaternion> Native
        {
            get { EnsureNative(); return _native; }
        }

        public static void EnsureNative()
        {
            if (!_nativeDirty && _native.IsCreated) return;
            int n = 0;
            foreach (var r in All) n += r.Clip.Rotations.Length;
            if (_native.IsCreated && _native.Length != Math.Max(1, n)) _native.Dispose();
            if (!_native.IsCreated)
            {
                _native = new NativeArray<quaternion>(Math.Max(1, n), Allocator.Persistent);
                if (!_quitHooked) { _quitHooked = true; UnityEngine.Application.quitting += FreeNative; }
            }
            int at = 0;
            foreach (var r in All)
            {
                r.Start = at;
                NativeArray<quaternion>.Copy(r.Clip.Rotations, 0, _native, at, r.Clip.Rotations.Length);
                at += r.Clip.Rotations.Length;
            }
            _nativeDirty = false;
        }

        /// <summary>
        /// Each bone of <paramref name="rig"/>'s track in <paramref name="r"/>'s clip: <c>t &gt;= 0</c> the clip drives
        /// the bone with track t; <c>-1</c> no track; <c>-2 - t</c> track t shapes the clip's chain (its children's
        /// locals) but the mask leaves the bone to the game.
        /// </summary>
        public static int[] TracksFor(Registration r, RetargetRig rig)
        {
            if (r.Tracks.TryGetValue(rig, out var t)) return t;
            t = new int[rig.Bones.Length];
            for (int i = 0; i < t.Length; i++) t[i] = -1;
            foreach (var kv in rig.ByName)
            {
                int track = r.Clip.Track(kv.Key);
                if (track < 0) continue;
                t[kv.Value] = r.Mask != null && !r.Mask.Contains(kv.Key) ? -2 - track : track;
            }
            // Review B316: on split-pelvis rigs (Pelvis is a sibling of Hips, not a descendant), a clip without an
            // explicit Pelvis track inherits Hips's track so the lower pelvis (shorts/skirts) turns with the clip and
            // ClipLayerJob's leg locals are not double-rotated by the game's independent lower-pelvis rotation.
            if (rig.ByName.TryGetValue(CanonicalRig.Pelvis, out int pelvisBone) && t[pelvisBone] == -1
                && rig.ByName.TryGetValue(CanonicalRig.Hips, out int hipsBone) && t[hipsBone] != -1
                && pelvisBone != hipsBone && !IsAncestor(rig.Bones, hipsBone, pelvisBone))
            {
                t[pelvisBone] = t[hipsBone];
            }
            r.Tracks[rig] = t;
            return t;
        }

        private static bool IsAncestor(RetargetBone[] bones, int ancestor, int bone)
        {
            for (int p = bones[bone].Parent; p >= 0; p = bones[p].Parent)
                if (p == ancestor) return true;
            return false;
        }

        /// <summary>For the tests: everything goes and the native copy is freed.</summary>
        internal static void ResetForTest()
        {
            All.Clear();
            ByKey.Clear();
            _keys = 0;
            _nextId = 1;
            if (_native.IsCreated) _native.Dispose();
            _nativeDirty = false;
            AllowInClassic = false;
            Version++;
        }

        /// <summary>Parses <c>"c001:0x1040"</c>, <c>"c001:4160"</c> or a whole <c>Actor.Motion</c> number (its character
        /// half names the model as the game does: <c>ch_create_name</c>, a kind letter and three digits).</summary>
        public static bool TryParseKey(string text, out string model, out ushort number, out string error)
        {
            model = ""; number = 0;
            int colon = text.IndexOf(':');
            if (colon <= 0 || colon == text.Length - 1) { error = "motion must be 'model:number' such as 'c001:0x1040'"; return false; }
            model = text.Substring(0, colon).Trim().ToLowerInvariant();
            if (!ValidModel(model)) { error = $"'{model}' is not a model name such as c001"; return false; }
            string n = text.Substring(colon + 1).Trim();
            bool ok = n.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? uint.TryParse(n.Substring(2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out uint v)
                : uint.TryParse(n, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out v);
            if (!ok || v > 0xffff) { error = $"'{n}' is not a motion number 0..0xffff"; return false; }
            number = (ushort)v;
            error = "";
            return true;
        }

        public static bool TryParseMotion(double whole, out string model, out ushort number, out string error)
        {
            model = ""; number = 0;
            if (double.IsNaN(whole) || whole < 0 || whole > uint.MaxValue || whole != Math.Floor(whole))
            { error = "motion must be a whole number (Actor.Motion) or 'model:number'"; return false; }
            uint m = (uint)whole;
            model = ModelOfCharacter(m >> 16);
            number = (ushort)(m & 0xffff);
            if (model.Length == 0) { error = $"motion 0x{m:x8} names no character"; return false; }
            error = "";
            return true;
        }

        /// <summary><c>ch_create_name</c>'s rule (ffx-chara texanim.rs): kind letter from bits 12-15, then three digits.</summary>
        public static string ModelOfCharacter(uint id)
        {
            if (id == 0 || id > 0xffff) return "";
            char kind = ((id >> 12) & 0xf) switch { 0 => 'c', 1 => 'm', 2 => 'n', 3 => 's', 4 => 'w', 5 => 'f', 6 => 'k', _ => '-' };
            if (kind == '-') return "";
            return kind + (id & 0xfff).ToString("000", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>The inverse of <see cref="ModelOfCharacter"/> (0: not a character name).</summary>
        public static uint CharacterOfModel(string model)
        {
            if (!ValidModel(model)) return 0;
            uint kind = (uint)"cmnswfk".IndexOf(model[0]);
            uint n = (uint)((model[1] - '0') * 100 + (model[2] - '0') * 10 + (model[3] - '0'));
            uint id = kind << 12 | n;
            return id;
        }

        public static bool ValidModel(string model)
        {
            if (model.Length != 4 || "cmnswfk".IndexOf(model[0]) < 0) return false;
            for (int i = 1; i < 4; i++) if (model[i] < '0' || model[i] > '9') return false;
            return true;
        }
    }
}
