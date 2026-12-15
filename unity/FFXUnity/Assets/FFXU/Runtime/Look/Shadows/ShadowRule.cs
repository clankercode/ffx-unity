// FFXU (lane R7, shadows): where the shadows fall from and how dark they are, per room. Pure arithmetic (tested).
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Looks
{
    /// <summary>Settings › Graphics › Shadows.</summary>
    public enum ShadowLevel { Off = 0, Low = 1, High = 2 }

    /// <summary>One room's shadow light: the way the light travels (world, unit), and the strength (0 none, 1 full).</summary>
    public readonly struct ShadowLight
    {
        public readonly Vector3 Travel;
        public readonly float Strength;
        public ShadowLight(Vector3 travel, float strength) { Travel = travel; Strength = strength; }
        public override string ToString() =>
            FormattableString.Invariant($"travel ({Travel.x:F2}, {Travel.y:F2}, {Travel.z:F2}) elevation {ShadowRule.Elevation(Travel):F0}° strength {Strength:F2}");
    }

    /// <summary>
    /// The light rule (README "The light's direction"): the game's key light, the one the characters' shader lights
    /// by (<c>_ffx_light_dirs[0]</c>), as the sun. Its height is kept between <see cref="MinElevation"/> and
    /// <see cref="MaxElevation"/> (the bearing kept), so shadows stay near the feet. The strength follows how much of
    /// the characters' light the key light is against the ambient. A per-room table overrides either.
    /// </summary>
    public static class ShadowRule
    {
        public const float MinElevation = 38, MaxElevation = 62, DefaultElevation = 52, DefaultBearing = 35;
        /// <summary>Lane B149: elevation and strength bounds for rebuilt painted 2D rooms, where the game's key light is often a near-horizontal character fill light and the painting already carries diffuse indoor shading.</summary>
        public const float RebuiltMinElevation = 58, RebuiltMaxElevation = 72, RebuiltMaxStrength = .42f;
        public const float MinStrength = .34f, MaxStrength = .58f;
        public const float MinKeyLuminance = .12f, MinKeyShare = .25f, MinRealtimeStrength = .05f;
        public const float MinKeyLuminanceExit = .08f, MinKeyShareExit = .18f, FallbackDwell = .75f;

        /// <summary>A room's own choice: a fixed travel direction (from elevation and bearing, degrees) and/or a strength.</summary>
        public readonly struct Entry
        {
            public readonly float? Elevation, Bearing, Strength;
            public Entry(float? elevation = null, float? bearing = null, float? strength = null)
            { Elevation = elevation; Bearing = bearing; Strength = strength; }
        }

        /// <summary>
        /// Rooms where the rule reads wrong (keyed by the level's short name, <c>bsil00</c>). Step 4 of the lane fills it
        /// from the sweep; an entry with only a strength keeps the game's direction.
        /// </summary>
        public static readonly Dictionary<string, Entry> Table = new Dictionary<string, Entry>(StringComparer.Ordinal)
        {
            // Besaid: the huts and the lodge are lit by the same bright key as the beach; indoors the shade is softer
            { "bsvr01", new Entry(strength: .3f) }, { "bsvr02", new Entry(strength: .3f) }, { "bsvr03", new Entry(strength: .3f) },
            { "bsvr04", new Entry(strength: .3f) }, { "bsvr05", new Entry(strength: .3f) }, { "bsvr06", new Entry(strength: .3f) },
            // night: Zanarkand's ruins under the stars (the key light from below the horizon)
            { "zkrn00", new Entry(strength: .25f) },
        };

        private sealed class KeyCache
        {
            public readonly string Input, Key;
            public KeyCache(string input, string key) { Input = input; Key = key; }
        }
        private static KeyCache? _keyCache;

        /// <summary>The level's short name: <c>/map/bsil/bsil00/</c> is <c>bsil00</c>.</summary>
        public static string Key(string level)
        {
            if (string.IsNullOrEmpty(level)) return "";
            var cached = _keyCache;
            if (cached != null && string.Equals(cached.Input, level, StringComparison.Ordinal)) return cached.Key;
            string t = level.TrimEnd('/');
            int slash = t.LastIndexOf('/');
            string key = slash >= 0 ? t.Substring(slash + 1) : t;
            _keyCache = new KeyCache(level, key);
            return key;
        }

        /// <summary>The height of a travel direction above the horizon, degrees (a light going down is positive).</summary>
        public static float Elevation(Vector3 travel) =>
            travel.sqrMagnitude < 1e-12f ? 0 : Mathf.Asin(Mathf.Clamp(-travel.normalized.y, -1, 1)) * Mathf.Rad2Deg;

        /// <summary>A travel direction from its elevation and its compass bearing (degrees, from +z towards +x).</summary>
        public static Vector3 FromAngles(float elevation, float bearing)
        {
            float e = elevation * Mathf.Deg2Rad, b = bearing * Mathf.Deg2Rad;
            return new Vector3(Mathf.Cos(e) * Mathf.Sin(b), -Mathf.Sin(e), Mathf.Cos(e) * Mathf.Cos(b)).normalized;
        }

        /// <summary>The same travel direction at another elevation (degrees), its bearing kept.</summary>
        public static Vector3 WithElevation(Vector3 travel, float elevation)
        {
            var flat = new Vector3(travel.x, 0, travel.z);
            float bearing = flat.sqrMagnitude < 1e-6f ? DefaultBearing : Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg;
            return FromAngles(elevation, bearing);
        }

        /// <summary>
        /// The travel direction from the shader's key-light vector <paramref name="towardLight"/>: the character shader
        /// lights a normal n by dot(L, n), so L points towards the light and the light travels along -L. Its height is
        /// clamped; a light from below or straight above keeps the default bearing.
        /// </summary>
        public static Vector3 Travel(Vector3 towardLight, bool rebuiltRoom = false)
        {
            float minEl = rebuiltRoom ? RebuiltMinElevation : MinElevation;
            float maxEl = rebuiltRoom ? RebuiltMaxElevation : MaxElevation;
            float defEl = rebuiltRoom ? Mathf.Clamp(DefaultElevation, minEl, maxEl) : DefaultElevation;
            if (towardLight.sqrMagnitude < 1e-8f || !IsFinite(towardLight)) return FromAngles(defEl, DefaultBearing);
            var travel = -towardLight.normalized;
            var flat = new Vector3(travel.x, 0, travel.z);
            float bearing = flat.sqrMagnitude < 1e-6f ? DefaultBearing : Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg;
            float elevation = Mathf.Clamp(Elevation(travel), minEl, maxEl);
            return FromAngles(elevation, bearing);
        }

        /// <summary>
        /// True when the room carries a clear directional key light: finite non-zero direction, sufficient key
        /// luminance (<see cref="MinKeyLuminance"/>), and a clear share over ambient (<see cref="MinKeyShare"/>).
        /// Rooms without a clear key light fall back to B57 soft ground shadows in Remastered instead of drawing nothing.
        /// </summary>
        public static bool HasClearKeyLight(Vector3 towardLight, Vector3 keyColour, Vector3 ambient)
        {
            if (towardLight.sqrMagnitude < 1e-8f || !IsFinite(towardLight)) return false;
            float key = Luminance(keyColour);
            if (!(key >= MinKeyLuminance) || !float.IsFinite(key)) return false;
            float amb = Luminance(ambient);
            if (!float.IsFinite(amb)) amb = 0;
            float share = key / (key + Mathf.Max(amb, 0));
            return share >= MinKeyShare;
        }

        /// <summary>
        /// The strength from the characters' light: rooms with a clear key light scale smoothly from
        /// <see cref="MinStrength"/> (dim or flat-lit rooms) to <see cref="MaxStrength"/> (sunny rooms), so character
        /// shadows stay readable without vanishing in low-contrast lighting. Below the clear-key thresholds returns 0.
        /// </summary>
        public static float Strength(Vector3 keyColour, Vector3 ambient)
        {
            float key = Luminance(keyColour), amb = Luminance(ambient);
            if (!(key >= MinKeyLuminance) || !float.IsFinite(key)) return 0;
            if (!float.IsFinite(amb)) amb = 0;
            float share = key / (key + Mathf.Max(amb, 0));
            if (share < MinKeyShare) return 0;
            return Mathf.Lerp(MinStrength, MaxStrength, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(MinKeyShare, .65f, share)));
        }

        /// <summary>
        /// Hysteresis counterpart to <see cref="HasClearKeyLight"/>: once a room is already drawing real-time shadows,
        /// minor lighting dips down to <see cref="MinKeyLuminanceExit"/> / <see cref="MinKeyShareExit"/> keep
        /// real-time shadows active so walking between light zones does not pop into blob fallback.
        /// </summary>
        public static bool HasSustainedKeyLight(Vector3 towardLight, Vector3 keyColour, Vector3 ambient)
        {
            if (towardLight.sqrMagnitude < 1e-8f || !IsFinite(towardLight)) return false;
            float key = Luminance(keyColour);
            if (!(key >= MinKeyLuminanceExit) || !float.IsFinite(key)) return false;
            float amb = Luminance(ambient);
            if (!float.IsFinite(amb)) amb = 0;
            float share = key / (key + Mathf.Max(amb, 0));
            return share >= MinKeyShareExit;
        }

        /// <summary>
        /// Whether Remastered with Shadows Low/High should fall back to B57 soft ground shadows for this room instead
        /// of real-time shadow maps (no clear key light, 2D-layer-only room with no 3D floor, or negligible strength).
        /// Classic and Remastered Shadows Off already use B57 through their primary draw rule and return false here.
        /// </summary>
        public static bool ShouldFallbackToGroundShadow(
            ShadowLevel quality, bool classic, bool hasClearKeyLight, bool layersOnly, float strength)
        {
            if (classic || quality == ShadowLevel.Off) return false;
            if (layersOnly || !hasClearKeyLight) return true;
            return !float.IsFinite(strength) || strength < MinRealtimeStrength;
        }

        /// <summary>
        /// Updates the Remastered real-time/ground-shadow fallback state across frames.
        /// On a room change, <paramref name="layersOnly"/> change, or look/quality reset
        /// (<paramref name="snap"/> true), snaps immediately via <see cref="ShouldFallbackToGroundShadow"/>.
        /// Within the same room, applies hysteresis (<see cref="HasSustainedKeyLight"/>) and requires the opposite
        /// state to persist continuously for <see cref="FallbackDwell"/> seconds before switching, preventing visible
        /// pops while walking across lighting zones or during brief flashes.
        /// </summary>
        public static bool UpdateFallback(
            bool currentFallback, ref float pendingSeconds, bool snap,
            ShadowLevel quality, bool classic, bool layersOnly,
            Vector3 towardLight, Vector3 keyColour, Vector3 ambient, float strength, float dt,
            bool hasTableStrength = false)
        {
            if (classic || quality == ShadowLevel.Off)
            {
                pendingSeconds = 0;
                return false;
            }
            if (layersOnly)
            {
                pendingSeconds = 0;
                return true;
            }
            bool clearKey = HasClearKeyLight(towardLight, keyColour, ambient);
            if (snap)
            {
                pendingSeconds = 0;
                bool effectiveKey = clearKey || (hasTableStrength && strength >= MinRealtimeStrength);
                return ShouldFallbackToGroundShadow(quality, classic, effectiveKey, layersOnly: false, strength);
            }
            bool wantFallback;
            if (!currentFallback)
            {
                wantFallback = hasTableStrength
                    ? (!float.IsFinite(strength) || strength < MinRealtimeStrength)
                    : !HasSustainedKeyLight(towardLight, keyColour, ambient);
            }
            else
            {
                bool effectiveKey = clearKey || (hasTableStrength && strength >= MinRealtimeStrength);
                wantFallback = ShouldFallbackToGroundShadow(quality, classic, effectiveKey, layersOnly: false, strength);
            }
            if (wantFallback == currentFallback)
            {
                pendingSeconds = 0;
                return currentFallback;
            }
            pendingSeconds += Mathf.Max(dt, 0);
            if (pendingSeconds >= FallbackDwell)
            {
                pendingSeconds = 0;
                return wantFallback;
            }
            return currentFallback;
        }

        /// <summary>A room's shadow light from the game's look values (the shader's key vector and colours), and the table.</summary>
        public static ShadowLight For(string level, Vector3 towardLight, Vector3 keyColour, Vector3 ambient, bool rebuiltRoom = false)
        {
            var travel = Travel(towardLight, rebuiltRoom);
            float strength = Strength(keyColour, ambient);
            if (rebuiltRoom && strength > RebuiltMaxStrength) strength = RebuiltMaxStrength;
            if (Table.TryGetValue(Key(level), out var e))
            {
                if (e.Elevation.HasValue || e.Bearing.HasValue)
                {
                    var flat = new Vector3(travel.x, 0, travel.z);
                    float bearing = e.Bearing ?? (flat.sqrMagnitude < 1e-6f ? DefaultBearing : Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg);
                    travel = FromAngles(e.Elevation ?? Elevation(travel), bearing);
                }
                if (e.Strength.HasValue) strength = Mathf.Clamp01(e.Strength.Value);
            }
            return new ShadowLight(travel, strength);
        }

        /// <summary>Settings and the command line: <c>off</c>, <c>low</c>, <c>high</c> (any case); anything else keeps the fallback.</summary>
        public static ShadowLevel Parse(string? value, ShadowLevel fallback) => value?.Trim().ToLowerInvariant() switch
        {
            "off" or "0" or "false" => ShadowLevel.Off,
            "low" or "1" => ShadowLevel.Low,
            "high" or "2" or "on" or "true" => ShadowLevel.High,
            _ => fallback,
        };

        private static float Luminance(Vector3 c) => .299f * c.x + .587f * c.y + .114f * c.z;
        private static bool IsFinite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
    }
}
