#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime.Effects;
using UnityEngine;

namespace FFXU.Runtime.Looks.Underwater
{
    /// <summary>
    /// Lanes R8 and B93: whether the scene is under water, and which of the game's draws are its underwater overlay.
    /// First the game's own flags, which the native battle view carries in and out of battles (FXBV header byte 50, <see cref="UI.Battle.BattleView.Water"/>):
    /// <list type="bullet">
    /// <item>in a battle, <c>MsBattleWater</c> (the formation's underwater byte);</item>
    /// <item>outside one, <c>g_AtelInWater</c>: the map's flag, or the camera below the room's water level (the field
    /// and its cutscenes).</item>
    /// </list>
    /// Lane B93: the field's flags count only while the game also draws under water there: its distortion grid (the swim
    /// ripple; Via Purifico tints it blue) or one of its overlays. Kilika's inn (ptkl14) and tavern read the field's
    /// flags wet (bits 14, the same as Via Purifico) with nothing of the game's under water drawn: a dry room.
    /// Where the flags read dry but one of the game's listed underwater overlays draws (<see cref="Overlays"/>: Baaj's
    /// room, whose flags stay 0 while the player swims there), the overlay counts. Only with a library from before
    /// byte 50 does the swim ripple (the distortion grid with its plain white tint) count on its own: the game uses the
    /// same grid for heat haze.
    /// A short hold keeps an update without a sign from flickering the look.
    /// </summary>
    public sealed class UnderwaterSense
    {
        /// <summary>
        /// The game's underwater overlay effects, by their stable id (<c>level-fpN</c>, as <c>EffectView</c> names
        /// them), one row per map. Lane B93: the overlay is found by kind (<see cref="ByKind"/>) wherever the game's
        /// flags say under water; this list is the fallback for scenes the flags miss (Baaj) and draws too small for
        /// the rule, and every overlay found by kind but not listed here is logged. Each was found with <c>--underwater-probe</c> as a sheet that covers the view, and checked by
        /// leaving it out (<c>--underwater-skip</c>): README, "Evidence".
        /// </summary>
        public static readonly HashSet<string> Overlays = new HashSet<string>(StringComparer.Ordinal)
        {
            "cdsp00_a-fp0", "cdsp00_a-fp1", // the Besaid underwater fight (btlmap cdsp00_a)
            "bjyt02-fp22",                  // Baaj, under water with the Sahagin (a third of the view; flags dry)
            // lane B93, measured with --underwater-probe (README, "Every overlay"): only battle-only levels (btlmap), so
            // a listed id drawing never wets a dry field; field maps' overlays (slik11 for Echuilles, genk09, lchb08,
            // stbv00) are found by kind under the game's flags and logged as not listed
            "bsil03_a-fp0", "bsil03_a-fp1", // Besaid's random underwater fights (btlmap bsil03_a)
            "mtgz07_a-fp0", "mtgz07_a-fp1", // Gagazet's underwater passage fights (btlmap mtgz07_a)
            "stbv00_a-fp3", "stbv00_a-fp4", // Via Purifico's fights (btlmap stbv00_a)
        };

        /// <summary>Whether an effect id is one of the game's listed underwater overlays.</summary>
        public static bool IsOverlay(string? id) => id != null && Overlays.Contains(id);

        /// <summary>
        /// Lane B93: the share of the view (0..1, summed triangle area on screen) from which a map effect drawn under
        /// water counts as the game's overlay. The overlays measured cover from a third of the view (the light sheets
        /// in Luca's Sahagin Chief fight, `lchb08-fp2..4`, and the Tros fight's `cdsp07-fp11` as the camera turns) to
        /// all of it (README, "Every overlay"); the game's bubbles and motes are many small quads, far below.
        /// </summary>
        public const float KindArea = .25f;

        /// <summary>
        /// Lane B93: the overlay by what it is, not by its id: under water by the game's own flags (<paramref name="wet"/>),
        /// a map's effect (<c>level-fpN</c>, never a spell's <c>magic-N</c>) in the main effect pass, laid over at least
        /// <see cref="KindArea"/> of the view. The ids differ per map (the Echuilles fight's <c>slik11-fp0/fp1</c> are the
        /// Besaid fight's <c>cdsp00_a-fp0/fp1</c>), so this finds scenes no list names.
        /// </summary>
        public static bool ByKind(string? id, int pass, float area, bool wet) =>
            wet && pass == Effects.EffectDrawView.PassMain && area >= KindArea && IsMapEffect(id);

        /// <summary>A map's own effect id (<c>level-fpN</c>, <c>EffectOwners.IdAt</c>).</summary>
        public static bool IsMapEffect(string? id)
        {
            if (id == null || id.StartsWith("magic-", StringComparison.Ordinal)) return false;
            int at = id.LastIndexOf("-fp", StringComparison.Ordinal);
            if (at <= 0 || at + 3 >= id.Length) return false;
            for (int i = at + 3; i < id.Length; i++) if (id[i] < '0' || id[i] > '9') return false;
            return true;
        }

        /// <summary>
        /// Lane B93: the overlays found by kind in the room shown (its level and id), kept for the room: an overlay
        /// that fades in or turns away from the camera stays hidden rather than flickering. Cleared on a new room.
        /// </summary>
        private readonly HashSet<string> _found = new HashSet<string>(StringComparer.Ordinal);
        private string _foundLevel = "";
        /// <summary>The overlays found by kind since the run began (one log line each).</summary>
        private static readonly HashSet<string> Logged = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Whether <paramref name="id"/> was found to be an overlay in <paramref name="level"/>.</summary>
        internal bool Found(string level, string? id)
        {
            if (level != _foundLevel) { _found.Clear(); _foundLevel = level; }
            return id != null && _found.Contains(id);
        }

        /// <summary>Notes an overlay found by kind; logs it once a run, saying whether the list names it.</summary>
        internal void Note(string level, string id, float area, int vertices, string? texture)
        {
            if (level != _foundLevel) { _found.Clear(); _foundLevel = level; }
            if (!_found.Add(id) || !Logged.Add(level + "|" + id)) return;
            string tex = texture ?? ""; tex = tex.Substring(tex.LastIndexOf('/') + 1);
            Debug.Log(FormattableString.Invariant(
                $"ffx underwater: overlay found by kind: {id} in {level} ({Why}, covers {area:F2} of the view, {vertices} vertices, texture {tex}){(IsOverlay(id) ? "" : "; not in the list")}"));
        }

        /// <summary>
        /// The game's own flags say under water (a battle's, or the field's with its swim grid drawn): the overlay may
        /// be found by kind. Set before effect draws are built for <see cref="WetLevel"/>, and refreshed each tick.
        /// </summary>
        public bool WetByFlags { get; private set; }
        /// <summary>The level <see cref="WetByFlags"/> was evaluated for (prevents stale carry-over across rooms).</summary>
        internal string WetLevel { get; private set; } = "";

        /// <summary>
        /// Whether the overlay may be looked for by kind: in a battle its underwater flag alone; outside a battle the
        /// field's flag only on a 3D map that also draws the game's distortion grid (swim ripple). Kilika's tavern
        /// (map 151, 2D layers only) and any dry 3D room with wet flags but no swim grid skip the kind search so their
        /// own map effects are never hidden or allowed to self-trigger the underwater look.
        /// </summary>
        public static bool WetForKind(int water, bool battle, bool flatRoom, bool grid = false) =>
            !(flatRoom && !battle) && FromFlags(water, battle, drawn: grid).Length > 0;

        internal void RefreshWet(int water, bool battle, bool flatRoom, bool grid, string level)
        {
            Water = water;
            WetLevel = level;
            WetByFlags = WetForKind(water, battle, flatRoom, grid);
        }

        /// <summary>The scene is under water now.</summary>
        public bool Under { get; private set; }
        /// <summary>
        /// What said so: "battle", "field" (the game's flags), "overlay", "swim" (the fallback), or "" when not under
        /// water (the log and the checks).
        /// </summary>
        public string Why { get; private set; } = "";
        /// <summary>The water surface's height (world y), when the room has one (foliage's water finder).</summary>
        public float? Surface { get; private set; }
        /// <summary>EditMode tests: sets <see cref="Surface"/> (the live one comes from foliage's water finder).</summary>
        internal float? SurfaceForTest { set => Surface = value; }

        /// <summary>
        /// Lane B381: whether the look is held below the room's water surface (the pixels and motes above it get none).
        /// Only for a room the game's flags call dry while one of its listed overlays draws (Baaj's <c>bjyt02</c>: a
        /// platform above a pool), and only with a surface found. A room the flags call wet ("field"), a battle and the
        /// fallback keep the whole view: there the surface finder's height is not the water the camera is in (bjyt08,
        /// all under water, reads a surface below the floor).
        /// </summary>
        public static bool GatesBySurface(string why, float? surface) => why == "overlay" && surface.HasValue;

        private double _lastSeen = double.NegativeInfinity;
        private string _lastWhy = "";
        private string _senseLevel = "";
        private bool _senseBattle;
        private string _waterLevelRoom = "";
        private object? _waterLevelParts;
        private float? _waterLevelCached;
        /// <summary>How long the look holds after the last sign (real seconds).</summary>
        public const double Hold = 0.35;

        public void Clear()
        {
            Under = false; Why = ""; Surface = null; WetByFlags = false; WetLevel = "";
            _lastSeen = double.NegativeInfinity; _lastWhy = ""; _senseLevel = ""; _senseBattle = false;
            _waterLevelRoom = ""; _waterLevelParts = null; _waterLevelCached = null;
            _found.Clear(); _foundLevel = "";
        }

        /// <summary>The game's water bits last read (<see cref="UI.Battle.BattleView.Water"/>; -1 without them).</summary>
        public int Water { get; private set; } = -1;

        /// <summary>
        /// Lane B381 review: picks the room's water surface height from foliage when available, falling back to the
        /// room-parts scan when foliage is off or deferred.
        /// </summary>
        internal static float? ResolveSurface(float? foliageLevel, float? scannedLevel) => foliageLevel ?? scannedLevel;

        private float? ScanRoomWaterLevel(StateView3D? world)
        {
            if (world == null) return null;
            var parts = world.MapParts;
            if (world.MapLevel == _waterLevelRoom && ReferenceEquals(parts, _waterLevelParts))
                return _waterLevelCached;
            _waterLevelRoom = world.MapLevel;
            _waterLevelParts = parts;
            float? top = null;
            for (int i = 0; i < parts.Count; i++)
            {
                var r = parts[i].Renderer;
                if (r == null) continue;
                var shared = r.sharedMaterials;
                for (int m = 0; m < shared.Length; m++)
                {
                    var mat = shared[m];
                    if (mat == null || mat.shader == null || mat.shader.name != "FFXU/Classic/Water") continue;
                    var b = r.bounds;
                    if (Flora.FloraUnderwater.IsLevelWaterBounds(b) && (top == null || b.max.y > top))
                        top = b.max.y;
                }
            }
            _waterLevelCached = top;
            return top;
        }

        /// <summary>
        /// <paramref name="water"/>: the game's water bits (-1 from an older library); <paramref name="listedOverlay"/>:
        /// the frame's capture holds one of the listed <see cref="Overlays"/> (never a kind-found draw, so a found draw
        /// cannot keep the look on by itself).
        /// </summary>
        internal void Tick(Snapshot s, EffectsRuntime? fx, int water, bool listedOverlay, bool flatRoom, StateView3D? world = null)
        {
            bool grid = fx != null && fx.Distortion.Visible;
            bool swimGrid = water < 0 && fx != null && IsSwimGrid(grid, fx.Draw.Capture);
            TickAt(s.World.Level, s.World.Battle, water, listedOverlay, flatRoom, grid, swimGrid, Time.realtimeSinceStartupAsDouble);
            if (flatRoom && !s.World.Battle) { Surface = null; return; }
            float? foliageLevel = Foliage.FoliageRuntime.Instance?.WaterLevel;
            float? scannedLevel = foliageLevel.HasValue ? null : ScanRoomWaterLevel(world);
            Surface = ResolveSurface(foliageLevel, scannedLevel);
        }

        internal void TickAt(string level, bool battle, int water, bool listedOverlay, bool flatRoom, bool grid, bool swimGrid, double now)
        {
            // Never carry Hold or Surface across a room or battle transition (leaving water into a dry room must be dry on frame 0).
            if (level != _senseLevel || battle != _senseBattle)
            {
                _senseLevel = level;
                _senseBattle = battle;
                _lastSeen = double.NegativeInfinity;
                _lastWhy = "";
                Surface = null;
                _waterLevelRoom = "";
                _waterLevelParts = null;
                _waterLevelCached = null;
            }
            Water = water;
            WetLevel = level;
            WetByFlags = WetForKind(water, battle, flatRoom, grid);
            if (flatRoom && !battle)
            {
                _lastSeen = double.NegativeInfinity;
                _lastWhy = "";
                Under = false;
                Why = "";
                Surface = null;
                return;
            }
            string why = Decide(water, battle, listedOverlay, swimGrid, grid);
            if (why.Length > 0) { _lastSeen = now; _lastWhy = why; }
            Under = now - _lastSeen <= Hold;
            Why = Under ? _lastWhy : "";
        }

        /// <summary>
        /// The decision: the game's flags first (the field's with the game's grid drawn, or one of its overlays); then one
        /// of the listed overlays (Baaj's room is under water while its flags read dry, as the probe showed); the swim
        /// grid only without the flags (an older library), since the same grid is heat haze elsewhere.
        /// </summary>
        public static string Decide(int water, bool battle, bool overlayShown, bool swimGrid, bool grid)
        {
            string flags = FromFlags(water, battle, grid || overlayShown);
            if (flags.Length > 0) return flags;
            if (overlayShown) return "overlay";
            return water < 0 && swimGrid ? "swim" : "";
        }

        /// <summary>
        /// The game's flags: in a battle its underwater flag, outside one the field's (the map's, or the camera below
        /// the water level), which counts only while the game draws under water there (<paramref name="drawn"/>: its
        /// grid or an overlay; lane B93, Kilika's inn and tavern read wet with nothing drawn). "" when not under water.
        /// </summary>
        public static string FromFlags(int water, bool battle, bool drawn)
        {
            if (water < 0) return "";
            if (battle) return (water & UI.Battle.BattleView.WaterBattle) != 0 ? "battle" : "";
            return (water & UI.Battle.BattleView.WaterField) != 0 && drawn ? "field" : "";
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
