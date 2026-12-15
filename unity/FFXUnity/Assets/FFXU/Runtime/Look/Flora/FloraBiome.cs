#nullable enable
// FFXU (lane B179, field-flora): biome classification from each room's own census & shelter signals (never a hand list
// of rooms), plus pure visibility-gate rules so transiently hidden rooms (battle returns, black fades, cutscenes)
// never lock in zero-flora builds.
using System.Collections.Generic;

namespace FFXU.Runtime.Looks.Flora
{
    /// <summary>
    /// Outdoor flora biome derived from a room's own canopy, ground, water, and wind-shelter signals.
    /// Open grass fields get tall meadow grasses and wildflowers (never tropical ferns); ferns grow only in
    /// jungles, dense forests, and sheltered wooded valleys.
    /// </summary>
    public enum FloraBiome
    {
        /// <summary>Open grass fields, highroads, plains, coastal slopes and villages (tall grasses, wildflowers, clover; no ferns).</summary>
        Field = 0,
        /// <summary>Jungle, dense forest and sheltered wooded valleys (woodland ferns, 3D ferns, leafy bushes, clover, moss, vines).</summary>
        Forest = 1,
    }

    /// <summary>Room-level census &amp; shelter signals used to classify <see cref="FloraBiome"/>.</summary>
    public struct FloraBiomeSignals
    {
        /// <summary>Area wind strength from <see cref="Foliage.FoliageWindTable"/> (0.04 indoors, 0.10 still canopy, 0.14..0.26 sheltered valley, 0.42..0.72 open).</summary>
        public float WindStrength;
        /// <summary>Whether the room has a level water surface.</summary>
        public bool HasWater;
        /// <summary>Total triangles of <see cref="Foliage.FoliageKind.Leaf"/> materials.</summary>
        public int LeafTris;
        /// <summary>Total triangles of <see cref="Foliage.FoliageKind.Grass"/> materials.</summary>
        public int GrassTris;
        /// <summary>Total triangles of <see cref="Foliage.FoliageKind.Ground"/> materials.</summary>
        public int GroundTris;
        /// <summary>Count of <see cref="Foliage.FoliageKind.Leaf"/> materials spanning at least 3.8 m vertically (tall trees/canopies).</summary>
        public int TallLeafMats;
        /// <summary>Total triangles of those tall <see cref="Foliage.FoliageKind.Leaf"/> materials.</summary>
        public int TallLeafTris;
    }

    /// <summary>
    /// Rule-based outdoor biome classifier shared by <see cref="Foliage.FoliageRuntime"/>, <c>tools/foliage-census.py</c>,
    /// and EditMode tests. Keep thresholds in step with <c>tools/foliage-census.py</c>.
    /// </summary>
    public static class FloraBiomeRules
    {
        public const float IndoorWindMax = .05f;
        public const float DenseCanopyWindMax = .12f;
        public const float ShelteredValleyWindMax = .30f;
        public const int ShelteredMinLeafTris = 1500;
        public const int ShelteredMinTallLeafMats = 4;
        public const int WetJungleMinTallLeafMats = 10;
        public const int WetJungleMinTallLeafTris = 6000;
        public const int WetJungleCanopyToGroundRatio = 4;

        /// <summary>
        /// Derives the room's flora biome from its shelter profile and measured census geometry:
        /// <list type="number">
        /// <item>Dense still-canopy forests (wind 0.05..0.12: Kilika Woods, Macalania Woods) -&gt; <see cref="FloraBiome.Forest"/>.</item>
        /// <item>Sheltered wooded valleys (wind 0.12..0.30 with real tree canopy: Moonflow) -&gt; <see cref="FloraBiome.Forest"/>.</item>
        /// <item>Wet tropical jungle canopies (water + &gt;= 10 tall leaf mats / &gt;= 6000 tris dominating ground by 4x: Besaid jungle/valley/waterfall) -&gt; <see cref="FloraBiome.Forest"/>.</item>
        /// <item>All other outdoor rooms (Mi'ihen Highroad, Calm Lands, Besaid open slopes &amp; village, Thunder Plains, Mushroom Rock...) -&gt; <see cref="FloraBiome.Field"/>.</item>
        /// </list>
        /// </summary>
        public static FloraBiome Classify(in FloraBiomeSignals s)
        {
            if (s.WindStrength <= IndoorWindMax)
                return FloraBiome.Field;
            if (s.WindStrength <= DenseCanopyWindMax)
                return FloraBiome.Forest;
            if (s.WindStrength <= ShelteredValleyWindMax
                && (s.LeafTris >= ShelteredMinLeafTris || s.TallLeafMats >= ShelteredMinTallLeafMats))
                return FloraBiome.Forest;
            long openGroundAndGrass = (long)s.GroundTris + s.GrassTris;
            if (s.HasWater
                && s.TallLeafMats >= WetJungleMinTallLeafMats
                && s.TallLeafTris >= WetJungleMinTallLeafTris
                && s.TallLeafTris >= WetJungleCanopyToGroundRatio * openGroundAndGrass)
                return FloraBiome.Forest;
            return FloraBiome.Field;
        }

        /// <summary>Whether tropical/woodland ferns (ground cover, 3D bush-ferns, crevice ferns) belong in this biome.</summary>
        public static bool AllowsFerns(FloraBiome biome) => biome == FloraBiome.Forest;

        /// <summary>
        /// Lane B199: whether a room is indoors from its wind profile (&lt;= <see cref="IndoorWindMax"/>) or geometric
        /// sky/ceiling enclosure (&gt;= <see cref="PathPavingRules.MaxJointPlantIndoorFactor"/>). Indoor rooms never
        /// grow outdoor ground grass, wildflower meadows, or room-wide outdoor moss.
        /// </summary>
        public static bool IsIndoorRoom(float windStrength, float indoorFactor) =>
            windStrength <= IndoorWindMax || indoorFactor >= PathPavingRules.MaxJointPlantIndoorFactor;

        /// <summary>Lane B295: the share of a room's level ground that must be sand for <see cref="IsDesertRoom"/>.</summary>
        public const float DesertMinSandShare = .75f;

        /// <summary>
        /// Lane B295: a desert room (the Sanubia sands, the Oasis): no grassy ground and at least
        /// <see cref="DesertMinSandShare"/> of its level opaque ground is sand
        /// (<see cref="Foliage.FoliageRules.IsSandSurface"/>). A desert is never a natural room, so its few oasis palms don't
        /// bring moss, bushes, wildflowers or ground cover onto the dunes; the palms keep their own sway. Besaid's beach
        /// rooms keep their flora: they have grassy ground and far less sand (40-44 % of level ground in the census).
        /// </summary>
        public static bool IsDesertRoom(float sandLevelArea, float levelArea, int groundParts) =>
            groundParts == 0 && levelArea > 0f && sandLevelArea >= DesertMinSandShare * levelArea;

        /// <summary>
        /// Lane B295: whether seabed plants (sea grass, kelp, coral, motes) may grow in a room's water. Water inside an
        /// enclosed, built place gets none: a room roofed over its walkways (indoor factor &gt;= 0.85: Via Purifico's
        /// Two Fates, Baaj's flooded halls, temple pools) or an indoor room with no sky at all (Bevelle's halls). Open
        /// water under the sky keeps them: Besaid, the Oasis, Baaj's open lagoon, the Moonflow, Macalania's lake.
        /// </summary>
        public static bool AllowsSeaFlora(float windStrength, float indoorFactor, bool hasSky) =>
            indoorFactor < PathPavingRules.MaxJointPlantIndoorFactor && (hasSky || windStrength > IndoorWindMax);

        /// <summary>Human-readable summary of generated flora kinds for a room's biome (logs and census).</summary>
        public static string DescribeKinds(FloraBiome biome, bool naturalRoom, bool hasGround)
        {
            if (!naturalRoom && !hasGround) return "upgraded plants only";
            return biome == FloraBiome.Forest
                ? "ferns, clover, bushes, 3D ferns, grass, wildflowers, moss, vines, joint ferns"
                : "tall grass tufts, meadow grass, wildflowers, seed heads, clover, shrubs (no ferns)";
        }
    }

    /// <summary>
    /// Lane B179: pure visibility-gate helpers preventing transiently hidden rooms (battle returns on parked maps,
    /// black-fade entries, or staged cutscene rooms where <c>m.Drawn</c> starts false) from locking in zero flora.
    /// </summary>
    public static class FloraVisibilityGate
    {
        /// <summary>Safety cap (seconds) waiting for a room's first visible non-sky 3D part before building anyway.</summary>
        public const double WaitVisibleTimeoutSeconds = 1.5;

        /// <summary>Lane B427: short settle cap (seconds) while a covered room exposes its remaining non-sky parts on a non-parked rebuild.</summary>
        public const double PartialVisibleSettleSeconds = 0.12;

        /// <summary>
        /// Whether foliage setup should defer starting because every non-sky 3D part in the room is currently
        /// disabled/hidden (e.g. first frame back from battle while <c>m.Drawn</c> is still false).
        /// </summary>
        public static bool ShouldWaitForVisibleParts(int totalNonSkyParts, int visibleNonSkyParts, double waitedSeconds) =>
            totalNonSkyParts > 0 && visibleNonSkyParts == 0 && waitedSeconds < WaitVisibleTimeoutSeconds;

        /// <summary>
        /// Lane B427: on a non-parked room build while the screen is covered, if fewer than half of the room's non-sky
        /// parts are visible yet (e.g. partial <c>m.Drawn</c> activation on frame 0), wait briefly without pausing the
        /// game so the remaining ground/cliff parts turn on before foliage extraction locks in the reveal hold.
        /// </summary>
        public static bool ShouldSettlePartialVisibility(int totalNonSkyParts, int visibleNonSkyParts, bool screenCovered, double waitedSeconds) =>
            screenCovered
            && totalNonSkyParts >= 4
            && visibleNonSkyParts > 0
            && visibleNonSkyParts * 2 < totalNonSkyParts
            && waitedSeconds < PartialVisibleSettleSeconds;

        /// <summary>
        /// Monotonically merges <paramref name="currentVisible"/> into <paramref name="seenVisible"/> and returns how
        /// many previously-unseen flora-relevant parts just became visible. Because <paramref name="seenVisible"/> only
        /// grows from false to true, an oscillating prop can never trigger a rebuild loop.
        /// </summary>
        public static int MergeNewlyVisibleRelevant(bool[] seenVisible, IReadOnlyList<bool> currentVisible, IReadOnlyList<bool> relevant)
        {
            int newlyVisible = 0;
            int n = seenVisible.Length;
            if (currentVisible.Count < n) n = currentVisible.Count;
            if (relevant.Count < n) n = relevant.Count;
            for (int i = 0; i < n; i++)
            {
                if (!seenVisible[i] && currentVisible[i])
                {
                    seenVisible[i] = true;
                    if (relevant[i]) newlyVisible++;
                }
            }
            return newlyVisible;
        }
    }
}
