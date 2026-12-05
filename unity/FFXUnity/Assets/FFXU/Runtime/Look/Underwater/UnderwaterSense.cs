#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime.Effects;
using UnityEngine;

namespace FFXU.Runtime.Looks.Underwater
{
    /// <summary>
    /// Lane R8: whether the scene is under water. First the game's own flags, which the native battle view carries
    /// in and out of battles (FXBV header byte 50, <see cref="UI.Battle.BattleView.Water"/>):
    /// <list type="bullet">
    /// <item>in a battle, <c>MsBattleWater</c> (the formation's underwater byte);</item>
    /// <item>outside one, <c>g_AtelInWater</c>: the map's flag, or the camera below the room's water level (the field
    /// and its cutscenes).</item>
    /// </list>
    /// Only with a library from before byte 50 does it fall back on what the game draws: its underwater overlay
    /// effects (<see cref="Overlays"/>) or the swim ripple (the field's distortion grid with its plain white tint).
    /// The grid alone never counts while the flags are there: the game uses the same grid for heat haze.
    /// A short hold keeps an update without a sign from flickering the look.
    /// </summary>
    public sealed class UnderwaterSense
    {
        /// <summary>
        /// The game's underwater overlay effects, by their stable id (<c>level-fpN</c>, as <c>EffectView</c> names
        /// them). Each was found with <c>--underwater-probe</c> as a sheet that covers the view, and checked by
        /// leaving it out (<c>--underwater-skip</c>): README, "Evidence".
        /// </summary>
        public static readonly HashSet<string> Overlays = new HashSet<string>(StringComparer.Ordinal)
        {
            "cdsp00_a-fp0", "cdsp00_a-fp1", // the Besaid underwater fight (btlmap cdsp00_a)
            "bjyt02-fp22",                  // Baaj, under water with the Sahagin
        };

        /// <summary>Whether an effect id is one of the game's underwater overlays.</summary>
        public static bool IsOverlay(string? id) => id != null && Overlays.Contains(id);

        /// <summary>The scene is under water now.</summary>
        public bool Under { get; private set; }
        /// <summary>
        /// What said so: "battle", "field" (the game's flags), "overlay", "swim" (the fallback), or "" when not under
        /// water (the log and the checks).
        /// </summary>
        public string Why { get; private set; } = "";
        /// <summary>The water surface's height (world y), when the room has one (foliage's water finder).</summary>
        public float? Surface { get; private set; }

        private double _lastSeen = double.NegativeInfinity;
        private string _lastWhy = "";
        /// <summary>How long the look holds after the last sign (real seconds).</summary>
        public const double Hold = 0.35;

        public void Clear() { Under = false; Why = ""; Surface = null; _lastSeen = double.NegativeInfinity; }

        /// <summary>The game's water bits last read (<see cref="UI.Battle.BattleView.Water"/>; -1 without them).</summary>
        public int Water { get; private set; } = -1;

        /// <summary>
        /// <paramref name="water"/>: the game's water bits (-1 from an older library); <paramref name="overlayShown"/>:
        /// the frame's capture holds one of the <see cref="Overlays"/> (counted as the draws are built).
        /// </summary>
        internal void Tick(Snapshot s, EffectsRuntime? fx, int water, bool overlayShown)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            Water = water;
            string why = water >= 0 ? FromFlags(water, s.World.Battle)
                : overlayShown ? "overlay" : fx != null && IsSwimGrid(fx.Distortion.Visible, fx.Draw.Capture) ? "swim" : "";
            if (why.Length > 0) { _lastSeen = now; _lastWhy = why; }
            Under = now - _lastSeen <= Hold;
            Why = Under ? _lastWhy : "";
            Surface = Foliage.FoliageRuntime.Instance?.WaterLevel;
        }

        /// <summary>
        /// The game's flags: in a battle its underwater flag, outside one the field's (the map's, or the camera below
        /// the water level). "" when neither says under water.
        /// </summary>
        public static string FromFlags(int water, bool battle)
        {
            if (water < 0) return "";
            if (battle) return (water & UI.Battle.BattleView.WaterBattle) != 0 ? "battle" : "";
            return (water & UI.Battle.BattleView.WaterField) != 0 ? "field" : "";
        }

        /// <summary>
        /// Whether the frame's distortion grid is the underwater rooms' swim ripple: shown, with the plain tint the
        /// game gives it there (white, alpha 0; probe: bsil00 and bjyt02).
        /// </summary>
        internal static bool IsSwimGrid(bool visible, EffectDrawView.Frame capture)
        {
            if (!visible || capture.DistortionVertices < 3) return false;
            Color sum = default;
            for (int i = 0; i < capture.DistortionVertices; i++) sum += capture.DistortionColours[i];
            return IsSwimTint(sum / capture.DistortionVertices);
        }

        /// <summary>The swim ripple's tint: white (each channel at least 0.95) with alpha under 0.05.</summary>
        public static bool IsSwimTint(Color tint) => tint.r > .95f && tint.g > .95f && tint.b > .95f && tint.a < .05f;
    }
}
