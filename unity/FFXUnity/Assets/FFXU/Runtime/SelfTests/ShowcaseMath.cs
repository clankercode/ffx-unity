// FFXU (lane B588, showcase-clips): the pure parts of the showcase capture (ShowcaseClip): the clip's frame count, the
// WAV that goes with it, the scripted camera's path and orbit, and the timeline of actions. No Unity scene in here, so
// the EditMode tests read every rule the capture uses.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime
{
    internal static class ShowcaseMath
    {
        internal const int Fps = 60;

        /// <summary>The frames a clip of <paramref name="seconds"/> holds at <paramref name="fps"/> (rounded, at least 1).</summary>
        internal static int FrameCount(double seconds, int fps = Fps) =>
            Math.Max(1, (int)Math.Round(seconds * fps, MidpointRounding.AwayFromZero));

        /// <summary>The audio frames (samples per channel) that last exactly as long as <paramref name="frames"/> video
        /// frames at <paramref name="fps"/>.</summary>
        internal static long AudioFramesFor(int frames, int rate, int fps = Fps) => (long)frames * rate / fps;

        /// <summary>The game's updates a second at 1× (its 30 Hz frame).</summary>
        internal const double UpdatesPerSecond = 30;

        /// <summary>
        /// Lockstep: the game updates that must have run before video frame <paramref name="frame"/> (0-based, drawn at
        /// <paramref name="frame"/>/60 s) is drawn, when the clip's game clock runs at <paramref name="speed"/>. The
        /// views draw between the update before and the newest, so the newest must be at or past the clip's moment:
        /// the moment rounded up (frame 0 is the start and needs none).
        /// </summary>
        internal static long UpdatesBy(int frame, double speed, int fps = Fps) =>
            frame <= 0 ? 0 : UpdatesFor(frame * UpdatesPerSecond * speed / fps);

        /// <summary>
        /// Lockstep: where frame <paramref name="frame"/> falls between the update before the newest (0) and the newest
        /// (1). At 1× every other frame is a whole update (1) and the ones between are half way (0.5), so motion is even
        /// at 60 fps from the game's 30 updates a second.
        /// </summary>
        internal static float AlphaAt(int frame, double speed, int fps = Fps) =>
            frame <= 0 ? 1f : AlphaFor(frame * UpdatesPerSecond * speed / fps);

        /// <summary>The whole updates that must have run for the clip's game clock to stand at <paramref name="owed"/>
        /// updates (rounded up: the newest snapshot is at or past the moment drawn).</summary>
        internal static long UpdatesFor(double owed) => owed <= 0 ? 0 : (long)Math.Ceiling(owed - 1e-9);

        /// <summary>Where the clock at <paramref name="owed"/> updates falls between the update before the newest (0)
        /// and the newest (1).</summary>
        internal static float AlphaFor(double owed) =>
            owed <= 0 ? 1f : (float)Math.Clamp(1 - (UpdatesFor(owed) - owed), 0.0, 1.0);

        /// <summary>The updates one video frame moves the clip's game clock at <paramref name="speed"/> (a speed that
        /// is not a positive number counts as 1×).</summary>
        internal static double UpdatesPerFrame(double speed, int fps = Fps) =>
            UpdatesPerSecond * (speed > 0 && !double.IsInfinity(speed) ? speed : 1) / fps;

        /// <summary>
        /// Lane B588: whether a clip of <paramref name="frames"/> video frames moved the game by its own length of game
        /// time: <paramref name="updates"/> (the newest update at the last frame minus at the first) within 1 of the
        /// (frames − 1) / 60 s owed at <paramref name="speed"/>. A real-time capture written slower than 60 fps fails
        /// (shot 01's first take: 1,095 updates over 720 frames, 360 owed).
        /// </summary>
        internal static bool PaceHolds(int frames, long updates, double speed, int fps = Fps) =>
            frames > 0 && Math.Abs(updates - UpdatesFor((frames - 1) * UpdatesPerFrame(speed, fps))) <= 1;

        /// <summary>
        /// Lane B588: the pace rule for a clip whose speed changes part-way (<c>--showcase-at=T:speed=X</c>, shot 18):
        /// <paramref name="updates"/> within 1 of <paramref name="owed"/>, the updates the lockstep loop owed frame by
        /// frame at each frame's own speed. <see cref="PaceHolds"/> reads one speed for the whole clip, so it judged
        /// shot 18's x1/x2/x4 take (1,048 updates owed and run) against x4 throughout (1,798) and failed it.
        /// </summary>
        internal static bool PaceHoldsOwed(int frames, long updates, double owed) =>
            frames > 0 && owed >= 0 && Math.Abs(updates - UpdatesFor(owed)) <= 1;

        /// <summary>
        /// Lane B588: the audio frames video frame <paramref name="frame"/> (0-based) owns when the clip pulls the
        /// game's mix in lockstep: what <see cref="AudioFramesFor"/> owes by its end less what it owed by its start, so
        /// any number of frames sums to exactly <see cref="AudioFramesFor"/> (800 a frame at 48 kHz and 60 fps).
        /// </summary>
        internal static int AudioFramesOfFrame(int frame, int rate, int fps = Fps) =>
            (int)(AudioFramesFor(frame + 1, rate, fps) - AudioFramesFor(frame, rate, fps));

        /// <summary>
        /// Lane B588: the pulled frames to drop from the front of a lockstep pull so the sound lines up with the
        /// picture. When the clip starts the queue already holds <paramref name="queued"/> frames mixed before it; the
        /// block mixed right after update k (the one with its sounds) then starts at pulled frame queued + (k − 1)
        /// updates of audio, and update k is drawn whole at clip time k / 30 s. Dropping queued − one update's frames
        /// puts that block's start on update k's frame. Never below 0.
        /// </summary>
        internal static long PulledLead(long queued, int rate) =>
            Math.Max(0, queued - (long)Math.Round(rate / UpdatesPerSecond));

        /// <summary>
        /// Lane B588: whether a lockstep clip can pull the mix in step with its frames: the game moves (not a still
        /// world), the clip runs at 1× throughout (the native time-stretch reads the wall clock at any other speed), and
        /// the separate take is not asked for.
        /// </summary>
        internal static bool PullsInStep(double speed, bool still, bool speedActions, bool takeAsked) =>
            !still && !speedActions && !takeAsked && Math.Abs(speed - 1) < 1e-9;

        /// <summary>
        /// Lane B588: <paramref name="audioFrames"/> frames of <paramref name="channels"/> from
        /// <paramref name="interleaved"/>, starting <paramref name="skipFrames"/> frames in (the queue's lead), padded
        /// with silence if fewer were pulled.
        /// </summary>
        internal static float[] FitFrom(float[] interleaved, int channels, long skipFrames, long audioFrames)
        {
            var fitted = new float[audioFrames * channels];
            long from = Math.Max(0, skipFrames) * channels;
            if (from < interleaved.Length)
                Array.Copy(interleaved, from, fitted, 0, Math.Min(interleaved.Length - from, fitted.Length));
            return fitted;
        }

        /// <summary>
        /// Lane B588: whether the free camera gives the left stick back to the game during a clip. Only a showcase run
        /// (<paramref name="showcaseRun"/>: a dev build launched with --selftest-showcase) with a scripted camera (it
        /// reads no keys) and a stick action in its timeline; a player's free camera always keeps all input
        /// (<see cref="Cameras.CameraModes.HoldsInput"/>).
        /// </summary>
        internal static bool FreeCamPassesStick(bool showcaseRun, bool scripted, bool stickActions) =>
            showcaseRun && scripted && stickActions;

        /// <summary>Lane B588: the game's boosters a clip asks for with --showcase-boost (a random battle mid-walk stalls
        /// the lockstep clip; a lost staged battle ends it in a game over).</summary>
        [Flags]
        internal enum Boost { None = 0, NoEncounters = 1, Supercharge = 2 }

        /// <summary>The game's booster keys: F3 cycles the encounter rate (1 normal, 0 none, 2 frequent), F2 is
        /// supercharge.</summary>
        internal const int EncounterKey = 0x3d, SuperchargeKey = 0x3c;

        /// <summary>Reads --showcase-boost=noenc,super (either or both, any order); null when a word is unknown.</summary>
        internal static Boost? ParseBoost(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return Boost.None;
            var b = Boost.None;
            foreach (string part in text!.Split(','))
                switch (part.Trim().ToLowerInvariant())
                {
                    case "noenc": b |= Boost.NoEncounters; break;
                    case "super": b |= Boost.Supercharge; break;
                    default: return null;
                }
            return b;
        }

        /// <summary>The key to tap next for the wanted boosters given what the game reads now, or 0 when they hold.</summary>
        internal static int BoostKey(Boost want, int encounters, bool supercharge) =>
            (want & Boost.NoEncounters) != 0 && encounters != 0 ? EncounterKey
            : (want & Boost.Supercharge) != 0 && !supercharge ? SuperchargeKey
            : 0;

        /// <summary>The farthest --showcase-walk goes without a fourth number (game units: about two character heights
        /// past the save sphere, well short of a room's exits).</summary>
        internal const float WalkMaxDefault = 30f;

        /// <summary>
        /// Lane B588: whether the pre-clip walk stops now: it has gone <paramref name="walked"/> units of at most
        /// <paramref name="maxUnits"/>, <paramref name="elapsed"/> of <paramref name="seconds"/>, or the room changed
        /// (an exit was reached: the clip then fails).
        /// </summary>
        internal static bool WalkStops(float walked, float maxUnits, double elapsed, double seconds, bool roomChanged) =>
            roomChanged || walked >= maxUnits || elapsed >= seconds;

        /// <summary>How near an exit line a held stick lets go (game units): the same margin the field loop's
        /// planner keeps, <see cref="RoomMap.MapExit.KeepClear"/>.</summary>
        internal const float WalkExitMargin = RoomMap.MapExit.KeepClear;

        /// <summary>
        /// Lane B588: the nearest of a room's exit lines to <paramref name="p"/> along the floor (XZ), or
        /// <see cref="float.PositiveInfinity"/> for a room without exits.
        /// </summary>
        internal static float NearestExitXZ(RoomMap.MapExit[] exits, Vector3 p)
        {
            float best = float.PositiveInfinity;
            for (int i = 0; i < exits.Length; i++)
            {
                Vector3 a = exits[i].A, b = exits[i].B;
                float abx = b.x - a.x, abz = b.z - a.z, apx = p.x - a.x, apz = p.z - a.z;
                float lenSq = abx * abx + abz * abz;
                float t = lenSq > 1e-6f ? Math.Clamp((apx * abx + apz * abz) / lenSq, 0f, 1f) : 0f;
                float dx = apx - abx * t, dz = apz - abz * t;
                best = Math.Min(best, (float)Math.Sqrt(dx * dx + dz * dz));
            }
            return best;
        }

        /// <summary>
        /// Lane B588: whether a held stick (the pre-clip walk, or a clip's stick action) lets go before an exit: the
        /// leader is within <paramref name="margin"/> of an exit line and nearer to it than where the stick began
        /// (<paramref name="startDistance"/>), so a walk that starts by a door and goes away from it is not stopped.
        /// A room change is then rare instead of the usual end of a walk aimed at a door.
        /// </summary>
        internal static bool StickStopsBeforeExit(float startDistance, float distance, float margin = WalkExitMargin) =>
            distance < margin && distance < startDistance;

        /// <summary>Lane B588: a walk's wall-clock cap, as a multiple of its asked length (<see cref="WalkElapsed"/>).</summary>
        internal const double WalkWallCap = 4;

        /// <summary>
        /// Lane B588: the walk's elapsed time in the game's own seconds (<paramref name="updates"/> at 30 a second), so a
        /// room hold that stops the game (the foliage reveal, the load hold) does not eat the walk; capped by
        /// <paramref name="wallSeconds"/> past <paramref name="wallCap"/> × the asked length, so a stopped game still ends it.
        /// </summary>
        internal static double WalkElapsed(long updates, double wallSeconds, double seconds, double wallCap = WalkWallCap) =>
            wallSeconds >= seconds * wallCap ? double.MaxValue : updates / UpdatesPerSecond;

        /// <summary>A 16-bit PCM WAV's whole size in bytes: the 44-byte header and the samples.</summary>
        internal static long WavBytes(long audioFrames, int channels) => 44 + audioFrames * channels * 2;

        /// <summary>
        /// <paramref name="interleaved"/> cut or padded with silence to exactly <paramref name="audioFrames"/> frames of
        /// <paramref name="channels"/>: the recording starts and stops a few milliseconds off the clip's first and last
        /// frame, and the WAV must last as long as the picture.
        /// </summary>
        internal static float[] Fit(float[] interleaved, int channels, long audioFrames)
        {
            var fitted = new float[audioFrames * channels];
            Array.Copy(interleaved, fitted, Math.Min(interleaved.Length, fitted.Length));
            return fitted;
        }

        /// <summary>Writes <paramref name="interleaved"/> as a 16-bit PCM WAV (clamped, ×32767).</summary>
        internal static void WriteWav(Stream to, float[] interleaved, int channels, int rate)
        {
            using var w = new BinaryWriter(to, System.Text.Encoding.ASCII, leaveOpen: true);
            int data = interleaved.Length * 2;
            w.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' }); w.Write(36 + data);
            w.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E' });
            w.Write(new[] { (byte)'f', (byte)'m', (byte)'t', (byte)' ' }); w.Write(16);
            w.Write((short)1); w.Write((short)channels); w.Write(rate); w.Write(rate * channels * 2);
            w.Write((short)(channels * 2)); w.Write((short)16);
            w.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' }); w.Write(data);
            foreach (float f in interleaved) w.Write((short)Math.Round(Math.Max(-1f, Math.Min(1f, f)) * 32767f));
        }

        /// <summary>Smoothstep's quintic (0 and 1 at the ends, still at both): the camera starts and stops gently.</summary>
        internal static float Ease(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * t * (t * (t * 6f - 15f) + 10f);
        }

        /// <summary>One key of a camera path: at <see cref="Time"/> seconds the eye is at <see cref="Eye"/> looking at
        /// <see cref="Target"/> with a vertical field of view <see cref="Fov"/> (0: the camera's own).</summary>
        internal readonly struct Key
        {
            public readonly float Time, Fov;
            public readonly Vector3 Eye, Target;
            public Key(float time, Vector3 eye, Vector3 target, float fov) { Time = time; Eye = eye; Target = target; Fov = fov; }
        }

        /// <summary>
        /// <c>T,EX,EY,EZ,TX,TY,TZ[,FOV];...</c>: the keys of a path, in time order. Null when any key is not seven or
        /// eight numbers, or times go backwards.
        /// </summary>
        internal static List<Key>? ParsePath(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var keys = new List<Key>();
            foreach (string one in text!.Split(';'))
            {
                if (one.Trim().Length == 0) continue;
                if (!Numbers(one, out var v) || v.Length is not (7 or 8)) return null;
                if (keys.Count > 0 && v[0] < keys[keys.Count - 1].Time) return null;
                keys.Add(new Key(v[0], new Vector3(v[1], v[2], v[3]), new Vector3(v[4], v[5], v[6]), v.Length == 8 ? v[7] : 0));
            }
            return keys.Count > 0 ? keys : null;
        }

        internal static bool Numbers(string text, out float[] values)
        {
            var parts = text.Split(',');
            values = new float[parts.Length];
            for (int i = 0; i < parts.Length; i++)
                if (!float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out values[i])) return false;
            return true;
        }

        /// <summary>
        /// The path at <paramref name="seconds"/>: a Catmull-Rom curve through the keys' eyes and targets (so the camera
        /// passes every key without a corner), the field of view eased between keys. Before the first key and after the
        /// last the camera holds there. With <paramref name="ease"/> the whole path's time is eased, so the move starts
        /// and ends still; the keys' times then mark where along the path the camera is at that share of the clip.
        /// </summary>
        internal static Key Sample(IReadOnlyList<Key> keys, float seconds, bool ease, float clipSeconds)
        {
            if (keys.Count == 1) return keys[0];
            float first = keys[0].Time, last = keys[keys.Count - 1].Time;
            float t = seconds;
            if (ease && last > first)
            {
                float share = clipSeconds > 0 ? Mathf.Clamp01(seconds / clipSeconds) : 1;
                t = first + (last - first) * Ease(share);
            }
            if (t <= first) return keys[0];
            if (t >= last) return keys[keys.Count - 1];
            int i = 0;
            while (i < keys.Count - 2 && t > keys[i + 1].Time) i++;
            var a = keys[i]; var b = keys[i + 1];
            float u = b.Time > a.Time ? (t - a.Time) / (b.Time - a.Time) : 1;
            var p0 = keys[Math.Max(0, i - 1)]; var p3 = keys[Math.Min(keys.Count - 1, i + 2)];
            var eye = CatmullRom(p0.Eye, a.Eye, b.Eye, p3.Eye, u);
            var target = CatmullRom(p0.Target, a.Target, b.Target, p3.Target, u);
            float fov = a.Fov > 0 && b.Fov > 0 ? Mathf.Lerp(a.Fov, b.Fov, Ease(u)) : a.Fov > 0 ? a.Fov : b.Fov;
            return new Key(t, eye, target, fov);
        }

        internal static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float t2 = t * t, t3 = t2 * t;
            return 0.5f * (2f * p1 + (p2 - p0) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (3f * p1 - p0 - 3f * p2 + p3) * t3);
        }

        /// <summary><c>RADIUS,HEIGHT,YAW0,YAW1[,LOOKUP]</c>: an orbit around a centre, from yaw YAW0 to YAW1 degrees
        /// (Unity's: 0 looks along +z from the south), HEIGHT above the centre, aiming LOOKUP above it.</summary>
        internal readonly struct Orbit
        {
            public readonly float Radius, Height, Yaw0, Yaw1, LookUp;
            public Orbit(float radius, float height, float yaw0, float yaw1, float lookUp)
            { Radius = radius; Height = height; Yaw0 = yaw0; Yaw1 = yaw1; LookUp = lookUp; }
        }

        /// <summary><c>--showcase-zoom=Z</c>: the third-person boom's distance (× the boom at zoom 1) for a clip, inside
        /// the operations row's limits; null when it does not read or is not above 0.</summary>
        internal static float? ParseZoom(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)
                || !float.TryParse(text!.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float z)
                || !float.IsFinite(z) || !(z > 0)) return null;
            return Mathf.Clamp(z, Cameras.ThirdPersonView.MinZoom, Cameras.ThirdPersonView.MaxZoom);
        }

        /// <summary>Reads an orbit; a RADIUS of <c>auto</c> or 0 reads as radius 0, which the clip sets from the room's
        /// scale (<see cref="OrbitRadiusFor"/>). Null when it does not read or the radius is below 0.</summary>
        internal static Orbit? ParseOrbit(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            string t = text!.Trim();
            int comma = t.IndexOf(',');
            if (comma > 0 && t.Substring(0, comma).Trim().Equals("auto", StringComparison.OrdinalIgnoreCase)) t = "0" + t.Substring(comma);
            if (!Numbers(t, out var v) || v.Length is not (4 or 5) || !(v[0] >= 0) || !float.IsFinite(v[0])) return null;
            return new Orbit(v[0], v[1], v[2], v[3], v.Length == 5 ? v[4] : 0);
        }

        /// <summary>The auto orbit radius is this many times the game camera's level distance from the leader: a
        /// little wider than the room's own framing, so a hero orbit shows as much of the room as the game does.</summary>
        internal const float AutoOrbitScale = 1.3f;

        /// <summary>The game camera's level (x-z) distance from the leader: the room's own scale. Rooms differ by tens of
        /// times (a corridor ~10 units, the Calm Lands ~140, Gagazet ~160), so a fixed orbit radius suits only some.</summary>
        internal static float RoomScale(Vector3 gameCamera, Vector3 leader)
            => new Vector2(gameCamera.x - leader.x, gameCamera.z - leader.z).magnitude;

        /// <summary>The orbit with its radius set: a given radius (above 0) stays; radius 0 (<c>auto</c>) becomes
        /// <see cref="AutoOrbitScale"/> × <paramref name="roomScale"/>. Null when the radius is auto and the room's
        /// scale is not known (no game camera, or the camera on the leader).</summary>
        internal static Orbit? OrbitRadiusFor(Orbit o, float roomScale)
        {
            if (o.Radius > 0) return o;
            if (!float.IsFinite(roomScale) || !(roomScale >= 1)) return null;
            return new Orbit(AutoOrbitScale * roomScale, o.Height, o.Yaw0, o.Yaw1, o.LookUp);
        }

        /// <summary>The orbit's eye and target around <paramref name="centre"/> at <paramref name="share"/> (0..1) of
        /// the clip, eased.</summary>
        internal static (Vector3 Eye, Vector3 Target) OrbitAt(Orbit o, Vector3 centre, float share)
        {
            float yaw = Mathf.Lerp(o.Yaw0, o.Yaw1, Ease(share)) * Mathf.Deg2Rad;
            // the eye stands on the side the camera looks from: looking along +z at yaw 0 puts it south (−z) of the centre
            var eye = centre + new Vector3(-Mathf.Sin(yaw) * o.Radius, o.Height, -Mathf.Cos(yaw) * o.Radius);
            return (eye, centre + Vector3.up * o.LookUp);
        }

        /// <summary><c>FORWARD,UP,RIGHT,TURN[,TILT]</c>: a glide from the camera's pose at the clip's start, so far along
        /// its own forward, up and right, turning TURN degrees to the right and TILT up on the way.</summary>
        internal readonly struct Push
        {
            public readonly float Forward, Up, Right, Turn, Tilt;
            public Push(float forward, float up, float right, float turn, float tilt)
            { Forward = forward; Up = up; Right = right; Turn = turn; Tilt = tilt; }
        }

        internal static Push? ParsePush(string? text)
        {
            if (string.IsNullOrWhiteSpace(text) || !Numbers(text!, out var v) || v.Length is not (4 or 5)) return null;
            return new Push(v[0], v[1], v[2], v[3], v.Length == 5 ? v[4] : 0);
        }

        /// <summary>The glide's eye and look direction at <paramref name="share"/> of the clip (eased), from an eye at
        /// <paramref name="eye0"/> looking along <paramref name="forward0"/>.</summary>
        internal static (Vector3 Eye, Vector3 Forward) PushAt(Push p, Vector3 eye0, Vector3 forward0, float share)
        {
            float e = Ease(share);
            var flat = new Vector3(forward0.x, 0, forward0.z);
            if (flat.sqrMagnitude < 1e-8f) flat = Vector3.forward;
            flat.Normalize();
            var right = new Vector3(flat.z, 0, -flat.x);
            var eye = eye0 + (flat * p.Forward + Vector3.up * p.Up + right * p.Right) * e;
            var turn = Quaternion.AngleAxis(p.Turn * e, Vector3.up);
            var dir = turn * forward0.normalized;
            var side = Vector3.Cross(Vector3.up, dir);
            if (side.sqrMagnitude > 1e-8f) dir = Quaternion.AngleAxis(-p.Tilt * e, side.normalized) * dir;
            return (eye, dir.normalized);
        }

        /// <summary>One timed action of a clip: at <see cref="Seconds"/> into the recording, <see cref="Name"/> with its
        /// <see cref="Value"/> (look=classic, speed=2, key=Escape, tap=0x3e, mouse=0.5,0.5, click=0.5,0.5,
        /// stick=0,1, cam=third, ...).</summary>
        internal readonly struct Action
        {
            public readonly float Seconds;
            public readonly string Name, Value;
            public Action(float seconds, string name, string value) { Seconds = seconds; Name = name; Value = value; }
        }

        /// <summary><c>T:NAME=VALUE;T:NAME=VALUE</c>, in time order (a stable sort: two at one time keep their order).
        /// Null when one is not of that form.</summary>
        internal static List<Action>? ParseTimeline(string? text)
        {
            var list = new List<Action>();
            if (string.IsNullOrWhiteSpace(text)) return list;
            foreach (string one in text!.Split(';'))
            {
                if (one.Trim().Length == 0) continue;
                int colon = one.IndexOf(':'), eq = one.IndexOf('=');
                if (colon <= 0 || (eq >= 0 && eq < colon)) return null;
                if (!float.TryParse(one.Substring(0, colon).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float at) || at < 0) return null;
                string rest = one.Substring(colon + 1).Trim();
                int e = rest.IndexOf('=');
                string name = (e < 0 ? rest : rest.Substring(0, e)).Trim().ToLowerInvariant();
                if (name.Length == 0) return null;
                list.Add(new Action(at, name, e < 0 ? "" : rest.Substring(e + 1).Trim()));
            }
            // insertion sort: stable, and the lists are a handful long
            for (int i = 1; i < list.Count; i++)
            {
                var x = list[i];
                int j = i - 1;
                while (j >= 0 && list[j].Seconds > x.Seconds) { list[j + 1] = list[j]; j--; }
                list[j + 1] = x;
            }
            return list;
        }

        /// <summary>The overlay elements a showcase frame never shows: the notice layer (the save notice, the F7 look
        /// toast, the free camera's "paused" toast, the stopped-mod toast).</summary>
        internal static readonly string[] HiddenOverlayNames = { "save-notice-safe" };

        /// <summary>Hides every element named in <see cref="HiddenOverlayNames"/> under <paramref name="root"/>
        /// (display none); the count hidden.</summary>
        internal static int HideOverlays(UnityEngine.UIElements.VisualElement? root)
        {
            if (root == null) return 0;
            int hidden = 0;
            foreach (string name in HiddenOverlayNames)
                root.Query<UnityEngine.UIElements.VisualElement>(name).ForEach(e =>
                {
                    if (e.style.display != UnityEngine.UIElements.DisplayStyle.None) e.style.display = UnityEngine.UIElements.DisplayStyle.None;
                    hidden++;
                });
            return hidden;
        }

        /// <summary>The battle atlas the active battler's turn ring is drawn from (shared with ~750 bubble and spark
        /// quads under water, so the texture alone does not name it).</summary>
        internal const string TurnRingTexture = "15456_19_";

        /// <summary>
        /// Follow-up (e): whether an effect draw is the green dotted turn ring the game draws round the active battler
        /// (a battle marker, not part of the scene). Named from the fx-list of shot 11 (devsave 7, battle 67,0,0,
        /// 661 draws over 4 frames): every ring piece is technique 2 on <see cref="TurnRingTexture"/> with all its UVs
        /// in the atlas row v 0.501..0.530; the bubbles on the same texture end at v 0.500 and the attack sparks start
        /// at v 0.594. <paramref name="count"/> vertices from <paramref name="first"/> in <paramref name="uvs"/>.
        /// </summary>
        internal static bool IsTurnRing(string? texture, int technique, Vector2[]? uvs, int first, int count)
        {
            if (technique != 2 || texture == null || uvs == null || count <= 0 || first < 0 || first + count > uvs.Length
                || !texture.Contains(TurnRingTexture, StringComparison.Ordinal))
                return false;
            for (int k = first; k < first + count; k++)
                if (!(uvs[k].y > TurnRingV0 && uvs[k].y < TurnRingV1)) return false;
            return true;
        }

        internal const float TurnRingV0 = 0.5005f, TurnRingV1 = 0.531f;

        // ---- the clip's own pointer (lane B588: a screen capture has no OS cursor, so mouse shots draw one) ----------

        /// <summary>Where a glide from <paramref name="from"/> to <paramref name="to"/>, started at
        /// <paramref name="t0"/> and lasting <paramref name="seconds"/>, is at <paramref name="t"/>: eased, so the
        /// pointer starts and stops gently as a hand does; at the end (or with no length) it is at the target.</summary>
        internal static Vector2 GlideAt(Vector2 from, Vector2 to, float t0, float seconds, float t) =>
            seconds <= 0 ? to : Vector2.Lerp(from, to, Ease((t - t0) / seconds));

        /// <summary>The pointer's arrow, its tip at (0,0), x right and y down, in units of its height: a tip, a
        /// straight left edge, and a tail notch, the usual desktop arrow's shape.</summary>
        private static readonly Vector2[] Arrow =
        {
            new(0f, 0f), new(0f, 0.78f), new(0.19f, 0.62f), new(0.31f, 0.9f), new(0.42f, 0.85f), new(0.3f, 0.58f),
            new(0.53f, 0.58f),
        };

        /// <summary>True when (x, y), in arrow units (tip at 0,0, y down), is inside the arrow.</summary>
        internal static bool InArrow(float x, float y)
        {
            bool inside = false;
            for (int i = 0, j = Arrow.Length - 1; i < Arrow.Length; j = i++)
            {
                var a = Arrow[i]; var b = Arrow[j];
                if ((a.y > y) != (b.y > y) && x < (b.x - a.x) * (y - a.y) / (b.y - a.y) + a.x) inside = !inside;
            }
            return inside;
        }

        /// <summary>The pointer image, <paramref name="size"/> pixels square, rows from the top: a white arrow with a
        /// dark rim <paramref name="edge"/> arrow units wide, 4×4 supersampled so its edges are smooth at any size.
        /// Element 0 is the top left pixel (the tip); outside the arrow is clear.</summary>
        internal static Color32[] PointerPixels(int size, float edge = 0.06f)
        {
            var px = new Color32[size * size];
            for (int py = 0; py < size; py++)
            for (int pxx = 0; pxx < size; pxx++)
            {
                int fill = 0, rim = 0;
                for (int s = 0; s < 16; s++)
                {
                    float x = (pxx + (s % 4 + 0.5f) / 4f) / size, y = (py + (s / 4 + 0.5f) / 4f) / size;
                    // white well inside the arrow, a dark rim `edge` wide along its outline
                    if (!InArrow(x, y)) continue;
                    if (InArrowInset(x, y, edge)) fill++; else rim++;
                }
                float a = (fill + rim) / 16f, white = fill + rim > 0 ? fill / (float)(fill + rim) : 0;
                byte c = (byte)Mathf.RoundToInt(Mathf.Lerp(24, 255, white));
                px[py * size + pxx] = new Color32(c, c, c, (byte)Mathf.RoundToInt(a * 255));
            }
            return px;
        }

        /// <summary>Inside the arrow by at least <paramref name="edge"/> (all four neighbours at that distance in).</summary>
        private static bool InArrowInset(float x, float y, float edge) =>
            InArrow(x, y) && InArrow(x + edge, y) && InArrow(x - edge, y) && InArrow(x, y + edge) && InArrow(x, y - edge);
    }
}
