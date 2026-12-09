// FFXU (lane B172, anim-clip-overrides): a pack's clip on the canonical person rig (spec 2026-12-07 §4.3).
// Pure C# (MIT OR Apache-2.0). No game data: clips come from content packs.
#nullable enable
using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace FFXU.Runtime.Animation
{
    /// <summary>
    /// A clip authored on the canonical person rig (spec §4.3): per bone (a <see cref="CanonicalRig.PersonBones"/> name),
    /// per frame, a rotation, plus an optional <c>Hips</c> position. A rotation is the bone's turn away from its rest in
    /// the canonical frame (Unity's left-handed space: y up, the character facing +z, its right +x), applied in that frame: the bone's
    /// drawn global is <c>Q · rest global</c>. So one clip drives every model mapped to the rig whatever its bones' own
    /// axes, and a bone without a track rides its parent. The Hips position is kept for tools; FFXU drops it (the game
    /// owns position and root motion, owner question 3).
    /// </summary>
    internal sealed class AnimClip
    {
        public const int Format = 1;
        public const int MaxFrames = 3600, MaxTracks = 64;
        /// <summary>The largest clip file read (bytes).</summary>
        public const long MaxBytes = 4L << 20;
        public const float MaxFps = 240f;

        public readonly string Name;
        public readonly float Fps;
        public readonly int Frames;
        /// <summary>The clip's own wish: the last frame runs back into the first. A registration may change it.</summary>
        public readonly bool Loop;
        /// <summary>The bone of each track (canonical names, no repeats).</summary>
        public readonly string[] Bones;
        /// <summary>Rotations, track-major: <c>[track * Frames + frame]</c>, unit length.</summary>
        public readonly quaternion[] Rotations;
        /// <summary>The Hips place per frame (canonical frame, metres), or null.</summary>
        public readonly float3[]? HipsPositions;

        private AnimClip(string name, float fps, int frames, bool loop, string[] bones, quaternion[] rotations, float3[]? hips)
        {
            Name = name; Fps = fps; Frames = frames; Loop = loop; Bones = bones; Rotations = rotations; HipsPositions = hips;
        }

        /// <summary>A clip made in code (the tests and the test pack's generator); null with <paramref name="error"/>.</summary>
        public static AnimClip? Create(string name, float fps, int frames, bool loop, string[] bones, quaternion[] rotations,
            float3[]? hips, out string error)
        {
            error = Check(fps, frames, bones, rotations.Length, hips?.Length ?? -1);
            if (error.Length > 0) return null;
            var rot = new quaternion[rotations.Length];
            for (int i = 0; i < rot.Length; i++)
            {
                var q = rotations[i].value;
                float len = math.length(q);
                if (!math.all(math.isfinite(q)) || len < 0.5f || len > 2f)
                {
                    error = $"track {bones[i / frames]} frame {i % frames}: not a rotation";
                    return null;
                }
                rot[i] = new quaternion(q / len);
            }
            if (hips != null)
                foreach (var p in hips)
                    if (!math.all(math.isfinite(p))) { error = "hips_position: not a number"; return null; }
            return new AnimClip(name, fps, frames, loop, (string[])bones.Clone(), rot, hips == null ? null : (float3[])hips.Clone());
        }

        private static string Check(float fps, int frames, string[] bones, int rotations, int hips)
        {
            if (!(fps > 0f) || fps > MaxFps || float.IsNaN(fps)) return $"fps must be in (0, {MaxFps}]";
            if (frames < 1 || frames > MaxFrames) return $"frames must be 1..{MaxFrames}";
            if (bones.Length < 1 || bones.Length > MaxTracks) return $"a clip has 1..{MaxTracks} tracks";
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var b in bones)
            {
                if (b == null || !CanonicalRig.IsBone(RigKind.Person, b)) return $"'{b}' is not a canonical person bone";
                if (!seen.Add(b)) return $"bone '{b}' has two tracks";
            }
            if (rotations != bones.Length * frames * 1) return $"{rotations} rotations for {bones.Length} tracks of {frames} frames";
            if (hips >= 0 && hips != frames) return $"hips_position has {hips} places for {frames} frames";
            return "";
        }

#pragma warning disable 0649 // JsonUtility fills these
        [Serializable]
        private sealed class ClipJson
        {
            public int format;
            public string rig = "";
            public float fps;
            public int frames;
            public bool loop = true;
            public TrackJson[]? tracks;
            public float[]? hips_position;
        }

        [Serializable]
        private sealed class TrackJson
        {
            public string bone = "";
            public float[]? rotations;
        }
#pragma warning restore 0649

        /// <summary>
        /// Reads a <c>*.clip.json</c> (docs/modding.md, API 6): <c>format</c> 1, <c>rig</c> "person", <c>fps</c>,
        /// <c>frames</c>, <c>loop</c>, <c>tracks</c> (each <c>bone</c> and <c>rotations</c>: x, y, z, w per frame) and
        /// an optional <c>hips_position</c> (x, y, z per frame). Null with <paramref name="error"/> when it is not one.
        /// </summary>
        public static AnimClip? Parse(string json, string name, out string error)
        {
            if (json.Length > MaxBytes) { error = $"over {MaxBytes >> 20} MiB"; return null; }
            if (NestsTooDeep(json)) { error = "nested too deep for a clip"; return null; }
            ClipJson? j;
            try { j = JsonUtility.FromJson<ClipJson>(json); }
            catch (Exception e) { error = "unreadable JSON: " + e.Message; return null; }
            if (j == null) { error = "empty"; return null; }
            if (j.format != Format) { error = $"format {j.format}, this FFXU reads clip format {Format}"; return null; }
            if (j.rig != "person") { error = $"rig '{j.rig}': this FFXU plays clips on the person rig only"; return null; }
            var tracks = j.tracks ?? Array.Empty<TrackJson>();
            if (j.frames < 1 || j.frames > MaxFrames) { error = $"frames must be 1..{MaxFrames}"; return null; }
            if (tracks.Length < 1 || tracks.Length > MaxTracks) { error = $"a clip has 1..{MaxTracks} tracks"; return null; }
            var bones = new string[tracks.Length];
            var rot = new quaternion[tracks.Length * j.frames];
            for (int t = 0; t < tracks.Length; t++)
            {
                var tr = tracks[t];
                if (tr == null) { error = $"track {t} is empty"; return null; }
                bones[t] = tr.bone ?? "";
                var r = tr.rotations ?? Array.Empty<float>();
                if (r.Length != j.frames * 4) { error = $"track {bones[t]}: {r.Length} numbers for {j.frames} frames (4 each)"; return null; }
                for (int f = 0; f < j.frames; f++)
                    rot[t * j.frames + f] = new quaternion(r[f * 4], r[f * 4 + 1], r[f * 4 + 2], r[f * 4 + 3]);
            }
            float3[]? hips = null;
            if (j.hips_position is { Length: > 0 } hp)
            {
                if (hp.Length != j.frames * 3) { error = $"hips_position: {hp.Length} numbers for {j.frames} frames (3 each)"; return null; }
                hips = new float3[j.frames];
                for (int f = 0; f < j.frames; f++) hips[f] = new float3(hp[f * 3], hp[f * 3 + 1], hp[f * 3 + 2]);
            }
            return Create(name, j.fps, j.frames, j.loop, bones, rot, hips, out error);
        }

        /// <summary>A clip nests four deep at most (the object, its tracks, a track, the track's numbers). Anything deeper is
        /// refused here, before the parser sees it: JsonUtility is native and recursive, and a file of a million opening
        /// brackets overflows the process's stack. Brackets inside strings count too: that only refuses sooner.</summary>
        private const int MaxDepth = 8;

        internal static bool NestsTooDeep(string json)
        {
            int depth = 0;
            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (c == '[' || c == '{') { if (++depth > MaxDepth) return true; }
                else if (c == ']' || c == '}') { if (depth > 0) depth--; }
            }
            return false;
        }

        public int Track(string bone) => Array.IndexOf(Bones, bone);

        /// <summary>The managed sampler (the tests' reference; the job has its own copy): track <paramref name="track"/> at
        /// fractional frame <paramref name="frame"/>, wrapped when <paramref name="loop"/>, else held at the ends.</summary>
        public quaternion Sample(int track, float frame, bool loop) =>
            ClipSampling.Sample(Rotations, track * Frames, Frames, frame, loop);
    }

    /// <summary>The sampling the job and the managed reference share (Burst compiles it into the job).</summary>
    internal static class ClipSampling
    {
        /// <summary>Two neighbouring frames blended: nlerp at small turns, slerp at large ones (lane B169's rule).</summary>
        public static quaternion Sample(quaternion[] rotations, int start, int frames, float frame, bool loop)
        {
            Index(frame, frames, loop, out int i0, out int i1, out float t);
            return Mix(rotations[start + i0], rotations[start + i1], t);
        }

        public static void Index(float frame, int frames, bool loop, out int i0, out int i1, out float t)
        {
            if (frames <= 1 || !math.isfinite(frame)) { i0 = i1 = 0; t = 0f; return; }
            if (loop)
            {
                float f = frame - math.floor(frame / frames) * frames;
                if (f >= frames) f = 0f;
                i0 = (int)math.floor(f);
                if (i0 >= frames) i0 = frames - 1;
                i1 = i0 + 1 == frames ? 0 : i0 + 1;
                t = f - i0;
            }
            else
            {
                float f = math.clamp(frame, 0f, frames - 1);
                i0 = math.min((int)math.floor(f), frames - 2);
                i1 = i0 + 1;
                t = f - i0;
            }
        }

        public static quaternion Mix(quaternion a, quaternion b, float t)
        {
            float4 qa = a.value, qb = b.value;
            float dot = math.dot(qa, qb);
            if (dot < 0f) { dot = -dot; qb = -qb; }
            return dot >= 0.95f
                ? math.normalize(new quaternion(math.lerp(qa, qb, t)))
                : math.slerp(new quaternion(qa), new quaternion(qb), t);
        }

        /// <summary>
        /// Where the clip is at the drawn moment, in clip frames (spec §4.3): the game's motion frame
        /// <paramref name="gameFrame"/> (already blended between its two updates) as a share of the active clip's span
        /// <c>[start, start + length)</c>, stretched over the clip's frames, so the clip's length matches the game motion's.
        /// Without a span (<paramref name="length"/> ≤ 0) the game's frames are 1/30 s and the clip runs at its own fps.
        /// </summary>
        public static float ClipFrame(float gameFrame, float start, float length, int clipFrames, float clipFps, bool loop)
        {
            if (clipFrames <= 1) return 0f;
            float frames = loop ? clipFrames : clipFrames - 1;
            float f;
            if (length > 1e-3f)
            {
                float phase = (gameFrame - start) / length;
                if (loop) phase -= math.floor(phase);
                else phase = math.saturate(phase);
                f = phase * frames;
            }
            else
            {
                f = gameFrame / 30f * clipFps;
                f = loop ? f - math.floor(f / frames) * frames : math.clamp(f, 0f, frames);
            }
            return f;
        }
    }
}
