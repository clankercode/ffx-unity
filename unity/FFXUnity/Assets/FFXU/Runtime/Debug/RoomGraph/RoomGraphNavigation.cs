// FFXU (lane B72, graph-keys): pure keyboard & pad navigation math, card row model, and state hint text for RoomGraphView.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.UI.Text;
using UnityEngine;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>Active input state of the room graph viewer.</summary>
    public enum RoomGraphInputState : byte
    {
        Graph = 0,
        Card = 1,
        Search = 2,
    }

    /// <summary>Kind of interactive row inside the room graph's pinned details card.</summary>
    public enum RoomGraphCardRowKind : byte
    {
        Entrance = 0,
        Warp = 1,
        Link = 2,
    }

    /// <summary>One focusable row inside the details card, in top-to-bottom visual order.</summary>
    public readonly struct RoomGraphCardRow : IEquatable<RoomGraphCardRow>
    {
        public readonly RoomGraphCardRowKind Kind;
        /// <summary>Target room map ID for <see cref="RoomGraphCardRowKind.Link"/>, or -1 otherwise.</summary>
        public readonly int TargetMap;

        public RoomGraphCardRow(RoomGraphCardRowKind kind, int targetMap = -1)
        {
            Kind = kind;
            TargetMap = targetMap;
        }

        public bool Equals(RoomGraphCardRow other) => Kind == other.Kind && TargetMap == other.TargetMap;
        public override bool Equals(object? obj) => obj is RoomGraphCardRow other && Equals(other);
        public override int GetHashCode() => HashCode.Combine((int)Kind, TargetMap);
        public override string ToString() => Kind == RoomGraphCardRowKind.Link ? $"Link(#{TargetMap})" : Kind.ToString();
    }

    /// <summary>
    /// Pure helper rules for keyboard and gamepad navigation in <see cref="RoomGraphView"/>:
    /// directional room picking across regions, camera edge-following, details-card row walking,
    /// entrance/search index stepping, and device-aware bottom hint strings.
    /// </summary>
    public static class RoomGraphNavigation
    {
        /// <summary>Default half-angle of the directional search cone (degrees).</summary>
        public const float DefaultConeHalfAngleDeg = 45f;
        private const float DistanceTieEpsilon = 1e-3f;
        private const float CosineTieEpsilon = 1e-4f;

        /// <summary>
        /// Picks the nearest room to <paramref name="fromMap"/> whose offset in screen/world coordinates
        /// (+X right, +Y down, -Y up) lies within ±<paramref name="halfConeDegrees"/> of <paramref name="screenDir"/>.
        /// Searches across all regions. Breaks exact distance ties by closer angular alignment, then lowest map id.
        /// Returns -1 when no room lies in that cone.
        /// </summary>
        public static int PickNearestInDirection(
            int fromMap,
            IReadOnlyDictionary<int, Vector2>? positions,
            Vector2 screenDir,
            float halfConeDegrees = DefaultConeHalfAngleDeg)
        {
            if (positions == null || !positions.TryGetValue(fromMap, out Vector2 origin)) return -1;
            float dirLenSq = screenDir.sqrMagnitude;
            if (dirLenSq < 1e-6f) return -1;
            Vector2 dir = screenDir / Mathf.Sqrt(dirLenSq);
            float minCos = Mathf.Cos(halfConeDegrees * Mathf.Deg2Rad) - CosineTieEpsilon;

            int bestMap = -1;
            float bestDist = float.MaxValue;
            float bestCos = -2f;

            foreach (var kv in positions)
            {
                int map = kv.Key;
                if (map == fromMap) continue;
                Vector2 delta = kv.Value - origin;
                float distSq = delta.sqrMagnitude;
                if (distSq < 1e-6f) continue;
                float dist = Mathf.Sqrt(distSq);
                float cos = (delta.x * dir.x + delta.y * dir.y) / dist;
                if (cos < minCos) continue;

                bool better = false;
                if (bestMap < 0)
                {
                    better = true;
                }
                else
                {
                    float distDiff = dist - bestDist;
                    if (distDiff < -DistanceTieEpsilon)
                    {
                        better = true;
                    }
                    else if (Mathf.Abs(distDiff) <= DistanceTieEpsilon)
                    {
                        float cosDiff = cos - bestCos;
                        if (cosDiff > CosineTieEpsilon) better = true;
                        else if (Mathf.Abs(cosDiff) <= CosineTieEpsilon && map < bestMap) better = true;
                    }
                }

                if (better)
                {
                    bestMap = map;
                    bestDist = dist;
                    bestCos = cos;
                }
            }

            return bestMap;
        }

        /// <summary>Initial selected room when the graph opens: current room if present in layout, else first laid-out room.</summary>
        public static int InitialSelectionMap(RoomGraphModel? model, RoomGraphLayoutResult? layout, int currentMap)
        {
            if (layout == null || layout.Positions.Count == 0) return -1;
            if (currentMap >= 0 && layout.Positions.ContainsKey(currentMap)) return currentMap;
            if (model != null)
            {
                for (int i = 0; i < model.Rooms.Count; i++)
                {
                    int m = model.Rooms[i].Map;
                    if (layout.Positions.ContainsKey(m)) return m;
                }
            }
            return -1;
        }

        /// <summary>
        /// Adjusts camera <paramref name="pan"/> so <paramref name="worldPos"/> stays inside a safe margin from
        /// the canvas edges. Leaves <paramref name="pan"/> unchanged when the point is already well inside the view.
        /// </summary>
        public static Vector2 EnsureVisiblePan(
            Vector2 worldPos,
            Vector2 pan,
            float zoom,
            Vector2 viewSize,
            float marginFraction = 0.18f,
            float extraBottomPx = 38f)
        {
            if (viewSize.x <= 1f || viewSize.y <= 1f || zoom <= 1e-4f) return pan;

            Vector2 sp = RoomGraphView.WorldToScreen(worldPos, pan, zoom, viewSize);
            float mx = Mathf.Clamp(viewSize.x * marginFraction, 48f, Mathf.Min(180f, viewSize.x * 0.42f));
            float myTop = Mathf.Clamp(viewSize.y * marginFraction, 44f, Mathf.Min(120f, viewSize.y * 0.40f));
            float myBottom = Mathf.Clamp(viewSize.y * marginFraction + extraBottomPx, 72f, Mathf.Min(160f, viewSize.y * 0.45f));

            float dx = 0f;
            if (sp.x < mx) dx = sp.x - mx;
            else if (sp.x > viewSize.x - mx) dx = sp.x - (viewSize.x - mx);

            float dy = 0f;
            if (sp.y < myTop) dy = sp.y - myTop;
            else if (sp.y > viewSize.y - myBottom) dy = sp.y - (viewSize.y - myBottom);

            if (dx == 0f && dy == 0f) return pan;
            return pan + new Vector2(dx / zoom, dy / zoom);
        }

        /// <summary>Builds the ordered list of interactive rows for <paramref name="room"/>'s details card.</summary>
        public static List<RoomGraphCardRow> BuildCardRows(RoomGraphModel? model, RoomNode? room, bool hasEntrancePicker)
        {
            var rows = new List<RoomGraphCardRow>();
            if (room == null) return rows;

            if (hasEntrancePicker) rows.Add(new RoomGraphCardRow(RoomGraphCardRowKind.Entrance));
            rows.Add(new RoomGraphCardRow(RoomGraphCardRowKind.Warp));

            if (model != null)
            {
                for (int i = 0; i < room.Exits.Length; i++)
                {
                    int target = room.Exits[i];
                    if (model.RoomsByMap.ContainsKey(target))
                        rows.Add(new RoomGraphCardRow(RoomGraphCardRowKind.Link, target));
                }
                for (int i = 0; i < room.Incoming.Length; i++)
                {
                    int src = room.Incoming[i];
                    if (Array.BinarySearch(room.Exits, src) < 0 && model.RoomsByMap.ContainsKey(src))
                        rows.Add(new RoomGraphCardRow(RoomGraphCardRowKind.Link, src));
                }
            }
            return rows;
        }

        /// <summary>Default focused row when opening a details card: the Warp here row.</summary>
        public static int DefaultCardRowIndex(IReadOnlyList<RoomGraphCardRow> rows)
        {
            if (rows == null || rows.Count == 0) return -1;
            for (int i = 0; i < rows.Count; i++)
                if (rows[i].Kind == RoomGraphCardRowKind.Warp) return i;
            return 0;
        }

        /// <summary>Steps a cyclic list index by <paramref name="delta"/> (returns -1 when <paramref name="count"/> &lt;= 0).</summary>
        public static int StepIndex(int current, int delta, int count)
        {
            if (count <= 0) return -1;
            if (current < 0 || current >= count) current = 0;
            return (current + delta % count + count) % count;
        }

        /// <summary>Quantizes a screen-space direction vector into one of 8 sectors (1..8) for key/stick repeat stability, or 0.</summary>
        public static int DirectionBucket(Vector2 screenDir)
        {
            if (screenDir.sqrMagnitude < 1e-4f) return 0;
            float angle = Mathf.Atan2(screenDir.y, screenDir.x) * Mathf.Rad2Deg;
            int sector = Mathf.RoundToInt(angle / 45f);
            sector = ((sector % 8) + 8) % 8;
            return sector + 1;
        }

        /// <summary>Bottom hint line for the current graph input state and last-used input device.</summary>
        internal static string HintText(RoomGraphInputState state, PromptDevice device, bool hasEntrancePicker = false) =>
            HintText(state, device, hasEntrancePicker, is3D: false);

        /// <summary>Bottom hint line for the current graph input state, last-used input device, and 3D/2D view mode.</summary>
        internal static string HintText(RoomGraphInputState state, PromptDevice device, bool hasEntrancePicker, bool is3D)
        {
            if (device == PromptDevice.Keyboard)
            {
                return state switch
                {
                    RoomGraphInputState.Card => hasEntrancePicker
                        ? "↑↓: rows    ←→: entrance    Enter: apply    Tab: " + (is3D ? "2D" : "3D") + "    Esc: back"
                        : "↑↓: rows    Enter: apply    Tab: " + (is3D ? "2D" : "3D") + "    Esc: back",
                    RoomGraphInputState.Search =>
                        "Type to filter    ↑↓: matches    Enter: jump    Esc: cancel",
                    _ => is3D
                        ? "↑↓←→/WASD: select    L-drag: pan    R-drag/Q/E: orbit    Wheel/PgUp/PgDn: zoom    Enter: card    /: search    F: fit    C: current    Tab: 2D    Esc: close"
                        : "↑↓←→/WASD: select    L-drag: pan    Wheel/PgUp/PgDn: zoom    Enter: card    /: search    F: fit    C: current    Tab: 3D    Esc: close",
                };
            }

            bool ps = device == PromptDevice.PlayStation;
            string south = ButtonGlyphs.PadName(0x1000, ps);
            string east = ButtonGlyphs.PadName(0x2000, ps);
            string west = ButtonGlyphs.PadName(0x4000, ps);
            string north = ButtonGlyphs.PadName(0x8000, ps);
            string lb = ButtonGlyphs.PadName(0x100, ps);
            string rb = ButtonGlyphs.PadName(0x200, ps);
            string l2 = ButtonGlyphs.Label(GameButton.L2, device);
            string r2 = ButtonGlyphs.Label(GameButton.R2, device);

            return state switch
            {
                RoomGraphInputState.Card => hasEntrancePicker
                    ? $"↑↓: rows    ←→: entrance    {south}: apply    {lb}: {(is3D ? "2D" : "3D")}    {east}: back"
                    : $"↑↓: rows    {south}: apply    {lb}: {(is3D ? "2D" : "3D")}    {east}: back",
                RoomGraphInputState.Search =>
                    $"D-pad/L-stick: matches    {south}: jump    {east}: cancel",
                _ => is3D
                    ? $"L-stick/D-pad: select    R-stick: orbit    {l2}/{r2}: zoom    {south}: card    {north}: search    {west}: fit    {rb}: current    {lb}: 2D    {east}: close"
                    : $"L-stick/D-pad: select    R-stick: pan    {l2}/{r2}: zoom    {south}: card    {north}: search    {west}: fit    {rb}: current    {lb}: 3D    {east}: close",
            };
        }
    }
}
