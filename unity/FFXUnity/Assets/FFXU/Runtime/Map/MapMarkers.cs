#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using FFXU.Api;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.RoomMap
{
    // OneWay (lane B579) and a mod's OtherPlayer and Waypoint (lane B602) are last, so the number of every kind before them stays what it was
    public enum MarkerKind : byte { None, Player, Party, Person, Creature, SaveSphere, Chest, Exit, Ping, OpenedChest, Destination, Primer, Mod, OneWay, OtherPlayer, Waypoint }

    /// <summary>
    /// One thing marked on the map. The game's own markers and any other source's (a multiplayer layer's
    /// players, fiends and pings) are the same thing to the view.
    /// </summary>
    public struct MapMarker
    {
        /// <summary>Where it is, in Unity space (<see cref="AtField"/> takes the game's field space).</summary>
        public Vector3 Position;
        /// <summary>The shape it is drawn with.</summary>
        public MarkerKind Icon;
        public Color32 Colour;
        /// <summary>Its size against the icon's own (1).</summary>
        public float Size;
        /// <summary>Beyond the minimap's edge it stays on the rim with a pointer; otherwise it is not drawn there.</summary>
        public bool Pinned;
        /// <summary>The way it faces (the game's yaw, radians), for icons that point; NaN for none.</summary>
        public float Facing;
        /// <summary>Shown beside it in the room map (null: none). Keep the same string while it does not change.</summary>
        public string? Label;
        /// <summary>Drawing order, low first: 0 exits and one-way arrows, 1 people, 2 things to walk to, 3 other
        /// sources / destinations, 4 the player. Another player's arrow is over the rest of its layer
        /// (<see cref="MapMarkers.OrderOf"/>).</summary>
        public byte Layer;
        /// <summary>Optional two-point line segment in Unity space (used by line destinations, worker types 2 and 5).</summary>
        public Vector3 LineStart, LineEnd;
        public bool HasLine;
        /// <summary>
        /// The icon a <see cref="MarkerKind.Mod"/> marker is drawn with: its shape, size and reach (the mod's
        /// choice, mod API 37). Every other kind draws as itself whatever this says.
        /// </summary>
        public MarkerKind Look;
        /// <summary>Lane B602: shown where the fog of war hides a chest too (<see cref="MapFog.AlwaysVisible"/>).</summary>
        public bool OverFog;
        /// <summary>Lane B602: a mod's ping that goes by itself (it has a ttl): a small ring spreads from it. One that stays is a still dot.</summary>
        public bool Pulses;

        /// <summary>A marker of <paramref name="icon"/> with that icon's colour, order and rim behaviour.</summary>
        public static MapMarker Of(MarkerKind icon, Vector3 position) => new()
        {
            Position = position, Icon = icon, Colour = MapMarkers.Colour(icon), Size = 1, Facing = float.NaN,
            Pinned = icon is MarkerKind.Exit or MarkerKind.SaveSphere or MarkerKind.Chest or MarkerKind.Primer or MarkerKind.Ping or MarkerKind.Destination,
            Layer = (byte)(icon switch { MarkerKind.Exit or MarkerKind.OneWay => 0, MarkerKind.SaveSphere or MarkerKind.Chest or MarkerKind.OpenedChest or MarkerKind.Primer => 2, MarkerKind.Ping or MarkerKind.Destination => 3, MarkerKind.Player => 4, _ => 1 })
        };

        /// <summary>The same, from a point in the game's field space (y down).</summary>
        public static MapMarker AtField(MarkerKind icon, Vector3 field) => Of(icon, GameStateView.FieldPoint(field));
    }

    /// <summary>The frame's markers. Refilled every frame; it never grows, so filling it allocates nothing.</summary>
    public sealed class MapMarkerList
    {
        private readonly MapMarker[] _items;
        public int Count { get; private set; }
        public MapMarkerList(int capacity) => _items = new MapMarker[capacity];
        public ref readonly MapMarker this[int index] => ref _items[index];
        public void Clear() => Count = 0;
        /// <summary>False when the list is full (the marker is dropped).</summary>
        public bool Add(in MapMarker marker)
        {
            if (Count >= _items.Length) return false;
            _items[Count++] = marker;
            return true;
        }
    }

    /// <summary>
    /// Something that puts markers on the map. Called once a frame while the map shows, on the main thread;
    /// it must not allocate. Register with <see cref="MapMarkers.Register"/>.
    /// </summary>
    public interface IMapMarkerSource
    {
        void Collect(MapMarkerList markers);
    }

    /// <summary>What the map marks, from the game's live state only: nothing is guessed.</summary>
    public static class MapMarkers
    {
        private static readonly List<IMapMarkerSource> Others = new();
        /// <summary>The sources besides the game's own.</summary>
        public static IReadOnlyList<IMapMarkerSource> Sources => Others;
        public static void Register(IMapMarkerSource source) { if (!Others.Contains(source)) Others.Add(source); }
        public static void Unregister(IMapMarkerSource source) => Others.Remove(source);

        /// <summary>
        /// The chest's motion ids (<c>f002</c> = <c>0x5002</c>, shared with the Al Bhed <c>f170</c>):
        /// <c>0x50021001</c> is the closed stand (<c>f002/mot/resident0.mgrp</c>); <c>0x50021000</c> opens on foot,
        /// <c>0x50021003</c> opens on a chocobo, and <c>0x50021002</c> is the opened stand every chest script sets via
        /// <c>Native_ChrSetAutoMotion</c> (<c>0x5025</c>) both when opened and on room load when its save bit is set.
        /// </summary>
        public const uint ChestOpenMotion = 0x50021000u, ChestClosedMotion = 0x50021001u, ChestOpenedMotion = 0x50021002u, ChestChocoboOpenMotion = 0x50021003u;

        /// <summary>
        /// The Al Bhed primer's model (<c>f011</c>, <c>0x500b</c>; lane B297). Every primer's script gives it the stand
        /// motion <see cref="PrimerMotion"/>, reads its own bit of the game's primer flags on room load and hides the model
        /// (<c>Native_ChrHide 1</c>, the event hide bit) once it was taken, and again as it is picked up (census over every
        /// event script: <c>native/ffx-unity-core/src/primers.rs</c>). A present <c>f011</c> in that motion is an untaken
        /// primer; <see cref="Present"/> leaves a taken one out. The two <c>f011</c> props in the Thunder Plains
        /// agency (<c>kami0100</c>, a message, no flag) never get the motion, so they are not marked. Primer VIII is never
        /// placed: Rin gives it in Mi'ihen's agency (<c>mihn0300</c>), so the 25 placed primers are all there is to mark.
        /// </summary>
        public const string PrimerModel = "f011";

        /// <summary>The primer's stand motion, set by every primer script (<c>0x501b 0x500b1000</c>).</summary>
        public const uint PrimerMotion = 0x500B1000;

        /// <summary>Whether a chest actor's current motion (<c>Actor.Motion</c>) is its opened stand or opening motion.</summary>
        public static bool IsChestOpened(uint motion) =>
            motion == ChestOpenedMotion || motion == ChestOpenMotion || motion == ChestChocoboOpenMotion;

        /// <summary>
        /// A character's marker from its kind (0 party, 1 monster, 2 NPC, 3 aeon, 5 object), model and current motion.
        /// Of the objects three are marked: the save sphere (<c>f001</c> on every map), the treasure chests
        /// (<c>f002</c> and the Al Bhed <c>f170</c>, the only two models the game's scripts give the chest's
        /// open stand to) and the Al Bhed primers (<see cref="PrimerModel"/>). Weapons, props and skeletons are not marked.
        /// </summary>
        public static MarkerKind Classify(byte kind, string model, bool player, uint motion = 0)
        {
            if (player) return MarkerKind.Player;
            switch (kind)
            {
                case 0: return MarkerKind.Party;
                case 2: return MarkerKind.Person;
                case 1: case 3: return MarkerKind.Creature;
                case 5:
                    if (model == "f001") return MarkerKind.SaveSphere;
                    if (model == "f002" || model == "f170") return IsChestOpened(motion) ? MarkerKind.OpenedChest : MarkerKind.Chest;
                    if (model == PrimerModel && motion == PrimerMotion) return MarkerKind.Primer;
                    return MarkerKind.None;
                default: return MarkerKind.None;
            }
        }

        /// <summary>
        /// Whether the character is in the room: not hidden by an event, an effect or a battle, not faded out and
        /// not parked at zero size. The distance cull (hidden bits 8 and 0x20) does not count: the map shows the
        /// people the game's camera cannot see.
        /// </summary>
        public static bool Present(Actor a) => (a.Hidden & ~0x28) == 0 && a.Alpha > 0 && !GameStateView.ZeroSize(a.World);

        /// <summary>The ground direction a character faces (the game's yaw turns from +x towards +z).</summary>
        public static Vector3 Facing(float yaw) => new(Mathf.Cos(yaw), 0, Mathf.Sin(yaw));

        public static Color32 Colour(MarkerKind kind) => kind switch
        {
            MarkerKind.Player => new Color32(255, 214, 122, 255),
            MarkerKind.Party => new Color32(126, 232, 196, 255),
            MarkerKind.Person => new Color32(214, 233, 240, 255),
            MarkerKind.Creature => new Color32(255, 150, 120, 255),
            MarkerKind.SaveSphere => new Color32(104, 200, 255, 255),
            MarkerKind.Chest => new Color32(240, 176, 74, 255),
            MarkerKind.OpenedChest => new Color32(194, 158, 96, 215),
            MarkerKind.Exit => new Color32(255, 200, 104, 255),
            MarkerKind.Ping => new Color32(255, 240, 150, 255),
            MarkerKind.Destination => new Color32(255, 76, 68, 255),
            MarkerKind.Primer => new Color32(255, 132, 206, 255), // the pink of the Al Bhed letters one knows (B47)
            MarkerKind.Mod => new Color32(198, 172, 255, 255),   // a mod's own: lavender, unlike the game's markers (B436)
            MarkerKind.OneWay => new Color32(138, 184, 255, 255), // cornflower, a sea-glass blue no other arrow takes (B579)
            MarkerKind.OtherPlayer => new Color32(96, 222, 255, 255), // another player (B602): cyan, never the player's own gold
            MarkerKind.Waypoint => new Color32(150, 240, 120, 255),   // a spot to walk to (B602): green, no other marker's
            _ => new Color32(255, 255, 255, 255)
        };

        /// <summary>The colour a mod's marker of that look has when the mod names none, and its legend swatch: a mod's ping is coral
        /// (lane B602), away from the golds of the player, the exits and the chests; every other look has its kind's own.</summary>
        internal static Color32 ModColour(MarkerKind look) => look == MarkerKind.Ping ? new Color32(255, 128, 96, 255) : Colour(look);

        /// <summary>The marker's radius in the UI's units.</summary>
        public static float Radius(MarkerKind kind) => kind switch
        {
            MarkerKind.Player => 6.6f,
            MarkerKind.Destination => 6.0f,
            MarkerKind.Party => 3.6f,
            MarkerKind.Person => 2.7f,
            MarkerKind.Creature => 3.1f,
            MarkerKind.SaveSphere => 4.6f,
            MarkerKind.Chest or MarkerKind.OpenedChest => 4.2f,
            MarkerKind.Primer => 4.2f,
            MarkerKind.Mod => 4.2f,
            MarkerKind.Exit => 4.4f,
            MarkerKind.OneWay => 4.6f,
            MarkerKind.Ping => 2.6f,
            MarkerKind.OtherPlayer => 5.2f,
            MarkerKind.Waypoint => 4.6f,
            _ => 3
        };

        /// <summary>
        /// The icon a marker is drawn with (<see cref="Shape(MarkerKind)"/>, <see cref="Radius(MarkerKind)"/> and
        /// <see cref="Reach(MarkerKind)"/> ask for it): the icon a mod chose for its own marker, else the marker's kind.
        /// </summary>
        internal static MarkerKind LookOf(in MapMarker m) => m.Icon == MarkerKind.Mod ? m.Look : m.Icon;
        internal static int Shape(MarkerKind kind) => kind switch
        {
            MarkerKind.Player or MarkerKind.Destination or MarkerKind.OneWay or MarkerKind.OtherPlayer => 1, MarkerKind.SaveSphere => 2, MarkerKind.Chest or MarkerKind.OpenedChest => 3, MarkerKind.Exit => 4, MarkerKind.Primer => 7, MarkerKind.Mod => 8, MarkerKind.Waypoint => 9, _ => 0
        };

        /// <summary>The shape the room map's legend shows for a kind: its own, but for a ping. Its dark outline sets it apart
        /// from a creature's dot on the map and is lost on the legend's dark bar, so there it has its ring around it.</summary>
        internal static int LegendShape(MarkerKind kind) => kind == MarkerKind.Ping ? RingedDotShape : Shape(kind);

        // ---- a mod's marks of players and spots (lane B602, mod API 62) ----

        /// <summary>Whether a mod's marker says "someone or something is right here" (another player, a ping, a waypoint).</summary>
        private static bool IsMark(in MapMarker m) =>
            m.Icon == MarkerKind.Mod && m.Look is MarkerKind.OtherPlayer or MarkerKind.Ping or MarkerKind.Waypoint;

        /// <summary>Whether a mod's marker is another player.</summary>
        internal static bool IsOtherPlayer(in MapMarker m) => m.Icon == MarkerKind.Mod && m.Look == MarkerKind.OtherPlayer;

        /// <summary>Another player whose heading is not known: a ring, not an arrow that would point somewhere it does not mean.</summary>
        private static bool IsRing(in MapMarker m) => IsOtherPlayer(m) && float.IsNaN(m.Facing);

        /// <summary>How many steps <see cref="OrderOf"/> has.</summary>
        internal const int Orders = 6;

        /// <summary>When a marker is drawn, low first: its layer, but another player's arrow after everything else of
        /// layer 3 and before the player's own. So it lies over a ping or a waypoint whichever of them was added first
        /// (lane B617).</summary>
        internal static int OrderOf(in MapMarker m) => m.Layer >= 4 ? 5 : IsOtherPlayer(m) ? 4 : m.Layer;

        /// <summary>The shape a marker is drawn with: its look's, or a ring for another player without a heading.</summary>
        internal static int ShapeOf(in MapMarker m) => IsRing(m) ? RingShape : Shape(LookOf(m));
        /// <summary>Its radius: its look's; the ring is as large as a mod's star.</summary>
        internal static float RadiusOf(in MapMarker m) => IsRing(m) ? Radius(MarkerKind.Mod) : Radius(LookOf(m));
        /// <summary>How far its shape reaches with its outline, in its own radii.</summary>
        internal static float ReachOf(in MapMarker m) => IsRing(m) ? 1.4f : Reach(LookOf(m));

        /// <summary>
        /// How large another player's marker is drawn beside the player's own arrow: 70% while less than 6 units are free between
        /// the two outlines, whole again from 8 on (a short ramp, so it does not jump). It is never moved: its place is true.
        /// </summary>
        internal static float PeerScale(float distance, float reach, float ownReach, float unit)
        {
            float free = (distance - reach - ownReach) / Mathf.Max(unit, 1e-3f);
            return Mathf.Lerp(.7f, 1, Mathf.InverseLerp(6, 8, free));
        }

        /// <summary>A mod ping's ring, on the minimap and the room map alike: 1.5 times the dot with its outline (<paramref name="dot"/>: its radius in pixels),
        /// as the radius <see cref="PulseShape"/> takes (that shape's widest ring is 2.05 radii, half its line more).</summary>
        internal static float PingRing(float dot) => (dot * 1.26f + 1) * 1.5f / 2.25f;

        /// <summary>The same for a ping <paramref name="distance"/> pixels from a player's arrow, our own or another's,
        /// which reaches <paramref name="arrow"/> pixels and is drawn over it: under the arrow the ring is large enough
        /// to come out from under it, and shrinks to its usual size as that player walks off (lane B617).</summary>
        internal static float PingRing(float dot, float distance, float arrow)
        {
            float usual = PingRing(dot);
            // that shape's widest ring is 2.05 radii: a good third past the arrow's point
            return Mathf.Lerp(Mathf.Max(usual, arrow * 1.35f / 2.05f), usual, distance / Mathf.Max(arrow, 1e-3f));
        }

        /// <summary>Adds a ping's ring of that radius (<see cref="PingRing(float)"/>), half as strong as the dot.</summary>
        internal static void AddPingRing(MarkerMesh mesh, Vector2 at, float ring, Color32 colour, float alpha, float phase)
        {
            colour.a = (byte)(255 * alpha * .5f);
            mesh.Add(at, Vector2.up, PulseShape, ring, colour, 1, phase);
        }

        /// <summary>Where in its spread (0..1) a mod ping's ring is: stepped at 30 a second, so the map's picture, which is drawn again
        /// when anything in it changes, is not drawn every frame for it.</summary>
        internal static float PingPhase(double seconds) => (float)(Math.Floor(seconds * 30) / 30 * .7 % 1);

        /// <summary>Whether a marker's own shape turns to its facing. Of a mod's icons only the player arrow does: a turned chest
        /// or star says nothing, so those stay upright and get a small pointer beside them.</summary>
        internal static bool Turns(in MapMarker m) => m.Icon != MarkerKind.Mod || m.Look == MarkerKind.OtherPlayer;

        /// <summary>Whether a marker stays exactly where it is on the map (<see cref="Spread"/> moves other things apart): a mark of a
        /// spot that was moved aside would mark another spot.</summary>
        internal static bool StandsStill(in MapMarker m) => IsMark(m);

        /// <summary>What the legend calls a marker: a mod's player, ping or waypoint by its own name, any other of a mod's icons "Mod marker".</summary>
        internal static MarkerKind LegendOf(in MapMarker m) => IsMark(m) ? m.Look : m.Icon;

        /// <summary>How far the waypoint pin's tip is below its middle, in radii (MapMarkers.shader): the tip stands on the spot.</summary>
        internal const float PinTip = 1.15f;

        /// <summary>Where the middle of a marker's shape goes for its spot <paramref name="at"/> on the picture (y up): on the spot, but
        /// for a waypoint's pin, which stands with its tip there. On the rim the pointer beside it says where.</summary>
        internal static Vector2 Standing(in MapMarker m, Vector2 at, float radius, bool onRim) =>
            LookOf(m) == MarkerKind.Waypoint && !onRim ? new Vector2(at.x, at.y + radius * PinTip) : at;

        /// <summary>
        /// The way a marker that faces <paramref name="facing"/> (the game's yaw, radians) points on the picture, a unit vector with y up:
        /// it follows the map's own turn and tilt. False, and straight up, with no facing or none that shows.
        /// </summary>
        internal static bool TryHeading(in MapProjector projector, Vector3 position, float facing, out Vector2 up)
        {
            up = Vector2.up;
            return !float.IsNaN(facing) && projector.Project(position, out var from) && TryHeading(projector, position, from, facing, out up);
        }

        /// <summary>The same, with the marker's own place on the picture (<paramref name="from"/>) already known.</summary>
        internal static bool TryHeading(in MapProjector projector, Vector3 position, Vector2 from, float facing, out Vector2 up)
        {
            up = Vector2.up;
            if (float.IsNaN(facing) || !projector.Project(position + Facing(facing) * 12, out var ahead)
                || (ahead - from).sqrMagnitude <= 1e-4f) return false;
            up = (ahead - from).normalized;
            return true;
        }
        internal static float Variant(MarkerKind kind) => kind == MarkerKind.OpenedChest ? 1 : 0;
        internal const int PointerShape = 5, PulseShape = 6, RingShape = 10, RingedDotShape = 11;
        /// <summary>How much of its size a marker keeps on the minimap's rim, beside its pointer.</summary>
        internal const float RimScale = .82f;
        /// <summary>The quad's half size over the shape's radius (the shader's PAD).</summary>
        internal const float Pad = 2.2f;

        /// <summary>
        /// How a marker is drawn this frame (bits): on the picture, on the minimap's rim, a thing that keeps clear of
        /// other things, (set by <see cref="Spread"/>) a thing the player stands on, left under the arrow, and a
        /// thing on the ground that one can stand on (<see cref="IsGround"/>: an exit's line, a one-way arrow), which
        /// alone can be left there.
        /// </summary>
        public const byte Drawn = 1, OnRim = 2, Thing = 4, Held = 8, Ground = 16;
        /// <summary>How far past its radius a shape reaches when its extents are not given (<see cref="Spread"/>).</summary>
        private const float PlainReach = 1.3f;

        /// <summary>
        /// How far a shape reaches with its outline, in its own radii (MapMarkers.shader): the arrow's point at 1.2
        /// and a save sphere's ring at 1.31, each with an outline of .26 and its soft edge; a diamond's corners at
        /// 1.1; a chest's box at 1.02 by .8.
        /// </summary>
        public static float Reach(MarkerKind kind) => kind switch
        {
            MarkerKind.Player or MarkerKind.Destination or MarkerKind.OneWay or MarkerKind.OtherPlayer => 1.6f, MarkerKind.Waypoint => 1.55f, MarkerKind.SaveSphere => 1.75f, MarkerKind.Exit => 1.5f, MarkerKind.Chest or MarkerKind.OpenedChest => 1.4f, MarkerKind.Primer => 1.45f, MarkerKind.Mod => 1.5f, _ => 1.3f
        };

        /// <summary>
        /// Lane B579: whether a marker is a thing on the ground the player walks over (an exit's line, a one-way arrow on
        /// an event line): the player's arrow may stand on it, and it then stays under the arrow (<see cref="Ground"/>).
        /// </summary>
        internal static bool IsGround(MarkerKind kind) => kind == MarkerKind.Exit || kind == MarkerKind.OneWay;

        /// <summary>
        /// The icons a mod's marker can take, by the name <c>ffxu.map_markers.set</c> takes (mod API 37): the star
        /// and the game's own chest, save sphere, exit and primer shapes, in the mod's colour. False for any other name.
        /// With <paramref name="marks"/> (mod API 62) also "player", "ping" and "waypoint".
        /// </summary>
        public static bool TryModIcon(string name, out MarkerKind look, bool marks = false)
        {
            if (marks)
            {
                look = name switch { "player" => MarkerKind.OtherPlayer, "ping" => MarkerKind.Ping, "waypoint" => MarkerKind.Waypoint, _ => MarkerKind.None };
                if (look != MarkerKind.None) return true;
            }
            look = name switch
            {
                "star" => MarkerKind.Mod, "chest" => MarkerKind.Chest, "save" => MarkerKind.SaveSphere, "exit" => MarkerKind.Exit, "primer" => MarkerKind.Primer, _ => MarkerKind.None
            };
            return look != MarkerKind.None;
        }

        /// <summary>
        /// Lane B183: unit screen-space direction for a red destination arrow, matching the game's
        /// <c>rcbgGuideDrawPlayer</c> (<c>0x0091cf10</c>) and <c>Yn_GuideEdgeFade</c> (<c>0x0091f530</c>):
        /// points from <paramref name="player"/> toward <paramref name="dest"/>, smoothly blending toward the
        /// perpendicular into <paramref name="lineA"/>..<paramref name="lineB"/> when <paramref name="isLine"/> is set
        /// and the player approaches within <c>0.2 * halfRadius</c> of the doorway segment.
        /// </summary>
        public static Vector2 DestinationDirection(Vector2 player, Vector2 dest, Vector2 lineA, Vector2 lineB, bool isLine, float halfRadius)
        {
            var toDest = dest - player;
            var baseDir = toDest.sqrMagnitude > 1e-4f ? toDest.normalized : Vector2.up;
            if (!isLine) return baseDir;
            var ab = lineB - lineA;
            float ab2 = ab.sqrMagnitude;
            if (ab2 <= 1e-4f) return baseDir;
            float uClamped = Mathf.Clamp01(Vector2.Dot(player - lineA, ab) / ab2);
            var nearestSeg = lineA + ab * uClamped;
            float dist = (player - nearestSeg).magnitude;
            float hi = 0.20f * Mathf.Max(halfRadius, 1f);
            if (dist >= hi) return baseDir;
            float uLine = Vector2.Dot(player - lineA, ab) / ab2;
            var toLine = (lineA + ab * uLine) - player;
            if (toLine.sqrMagnitude <= 1e-4f) return baseDir;
            var lineDir = toLine.normalized;
            float lo = 0.15f * Mathf.Max(halfRadius, 1f);
            float t = hi > lo ? Mathf.Clamp01((dist - lo) / (hi - lo)) : 1f;
            float angLine = Mathf.Atan2(lineDir.y, lineDir.x);
            float angBase = Mathf.Atan2(baseDir.y, baseDir.x);
            float delta = Mathf.DeltaAngle(angLine * Mathf.Rad2Deg, angBase * Mathf.Rad2Deg) * Mathf.Deg2Rad;
            float ang = angLine + delta * t;
            return new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
        }

        /// <summary>
        /// Moves the things (exits, one-way arrows, save spheres, chests, primers, pings) apart on the screen so that none hides another.
        /// Marker <paramref name="keep"/> is the player and never moves (-1 for none). An exit the player stands on
        /// (a <see cref="Ground"/> thing, its middle within half the arrow's radius) stays where it is, under the
        /// arrow, and gets <see cref="Held"/>; one that only overlaps the arrow moves clear of it, the more the
        /// further out it is, so nothing jumps as the player walks up to it. A save sphere or a chest always moves
        /// clear of the arrow: the player stands beside those, and the map must not hide them. People stay where
        /// they stand. Things on the same spot part in
        /// a fixed direction, so the picture does not flicker. <paramref name="clear"/> is working space of the
        /// same length. <paramref name="extent"/> is how far each shape really reaches (its radius times
        /// <see cref="Reach(MarkerKind)"/>): with it the shapes keep <paramref name="gap"/> between their outlines.
        /// Allocates nothing.
        /// </summary>
        public static void Spread(Vector2[] at, float[] radius, byte[] how, float[] clear, int count, int keep, float gap, float[]? extent = null)
        {
            const byte thing = Drawn | Thing;
            bool kept = keep >= 0 && keep < count && (how[keep] & Drawn) != 0;
            for (int i = 0; i < count; i++)
            {
                clear[i] = 0;
                how[i] &= unchecked((byte)~Held);
                if (!kept || i == keep || (how[i] & thing) != thing) continue;
                float near = (how[i] & Ground) == 0 ? 1
                    : Mathf.SmoothStep(0, 1, Mathf.InverseLerp(radius[keep] * .5f, radius[keep], Vector2.Distance(at[i], at[keep])));
                if (near <= 0) how[i] |= Held;
                else clear[i] = ((extent != null ? extent[i] + extent[keep] : (radius[i] + radius[keep]) * PlainReach) + gap) * near;
            }
            for (int round = 0; round < 6; round++)
            {
                for (int i = 0; i < count; i++)
                {
                    if (i == keep || (how[i] & (thing | Held)) != thing) continue;
                    for (int j = i + 1; j < count; j++)
                        if (j != keep && (how[j] & (thing | Held)) == thing)
                            Part(ref at[i], ref at[j], (extent != null ? extent[i] + extent[j] : radius[i] + radius[j]) + gap, .5f, i * 7 + j);
                }
                if (!kept) continue;
                for (int i = 0; i < count; i++)
                {
                    if (clear[i] <= 0) continue;
                    var still = at[keep];
                    Part(ref at[i], ref still, clear[i], 1, i);
                }
            }
        }

        private static void Part(ref Vector2 a, ref Vector2 b, float apart, float share, int seed)
        {
            var d = a - b;
            float distance = d.magnitude;
            if (distance >= apart) return;
            if (distance < 1e-3f) { float angle = seed * 2.39996f + .6f; d = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)); }
            else d /= distance;
            a += d * ((apart - distance) * share);
            b -= d * ((apart - distance) * (1 - share));
        }

        /// <summary>
        /// Where a marker goes in a round frame of <paramref name="radius"/> pixels: itself when inside, else
        /// (only with <paramref name="pin"/>) on the rim towards it, fading with its distance beyond the rim.
        /// </summary>
        public static bool PlaceInCircle(Vector2 at, float radius, float inset, bool pin, out Vector2 placed, out float alpha, out bool pinned)
        {
            float limit = Mathf.Max(radius - inset, 1), distance = at.magnitude;
            placed = at; alpha = 1; pinned = false;
            if (distance <= limit) return true;
            if (!pin) return false;
            pinned = true;
            placed = at / distance * limit;
            alpha = Mathf.Clamp01(1 - (distance - limit) / (radius * 2.5f));
            alpha = .55f + .45f * alpha;
            return true;
        }
    }

    /// <summary>
    /// Where a label goes beside the marker (or group of markers) it names, and the line that joins the two. All in
    /// one measure, y down. Allocates nothing.
    /// </summary>
    public static class MapLabels
    {
        public struct Placed
        {
            public Rect Label;
            /// <summary>The line from the group's edge to the label: straight up, down or across, as a thin rectangle.</summary>
            public Rect Leader;
            /// <summary>False when no place was free: the label is then not shown (it would cover something).</summary>
            public bool Fits;
        }

        /// <summary>A label this far from everything else is far enough: beyond it the nearer side wins.</summary>
        private const float Comfort = 40;

        /// <summary>How many places <see cref="Place"/> tries.</summary>
        public const int Places = 20;

        /// <summary>
        /// Tries above, below, right and left of <paramref name="own"/>, near, far and twice as far, then above and
        /// below with the label shifted to either side, and takes the place with the most room around it (the
        /// earlier ones first when equal). A place is free when the label and its line stay inside
        /// <paramref name="bounds"/> and touch none of <paramref name="taken"/> (the player's arrow, its tag, other
        /// markers, labels and lines placed before), except what lies inside <paramref name="own"/> itself. The
        /// line starts on the edge of <paramref name="own"/>, so it never runs through the group it belongs to.
        /// </summary>
        public static Placed Place(Rect own, Vector2 size, Rect[] taken, int count, Rect bounds, float near, float far, float thickness = 2)
        {
            var best = default(Placed);
            float bestScore = float.MinValue;
            for (int k = 0; k < Places; k++)
            {
                // a later place scores at most Comfort - 3k: once that cannot beat the best one, the search is over
                if (bestScore >= Comfort - k * 3) break;
                var c = k < 12 ? Candidate(own, size, k & 3, k < 4 ? near : k < 8 ? far : far * 2, thickness)
                    : Shifted(own, size, k & 1, (k & 2) != 0 ? 1 : -1, k < 16 ? near : far, thickness);
                if (!Within(bounds, c.Label)) continue;
                bool free = true;
                float clearance = Comfort;
                for (int t = 0; t < count; t++)
                {
                    var r = taken[t];
                    if (Within(own, r)) continue; // a part of the group itself
                    if (c.Label.Overlaps(r) || c.Leader.Overlaps(r)) { free = false; break; }
                    clearance = Mathf.Min(clearance, Gap(c.Label, r));
                }
                float score = clearance - k * 3;
                if (!free || score <= bestScore) continue;
                bestScore = score; best = c; best.Fits = true;
            }
            if (best.Fits) return best;
            best = Candidate(own, size, 0, near, thickness);
            best.Label.x = Mathf.Clamp(best.Label.x, bounds.xMin, Mathf.Max(bounds.xMin, bounds.xMax - size.x));
            return best;
        }

        /// <summary>Above (0) or below (1), the label's end over the group and the rest of it to one side.</summary>
        private static Placed Shifted(Rect own, Vector2 size, int side, int towards, float lift, float thickness)
        {
            var c = Candidate(own, size, side, lift, thickness);
            c.Label.x = towards > 0 ? own.center.x - 14 : own.center.x + 14 - size.x;
            return c;
        }

        /// <summary>
        /// Which side of the player's arrow its tag goes: 1 below, -1 above, 2 right, -2 left, 0 nowhere (hidden).
        /// Below unless a marker is there or the tag would leave <paramref name="bounds"/>, then above, right, left;
        /// the side it is on stays while it is free.
        /// </summary>
        public static int TagSide(Rect below, Rect above, Rect right, Rect left, Rect[] spots, int from, int count, Rect bounds, int current)
        {
            bool Free(Rect tag)
            {
                if (!Within(bounds, tag)) return false;
                for (int i = from; i < count; i++)
                    if (tag.Overlaps(spots[i])) return false;
                return true;
            }
            if (current == 1 && Free(below) || current == -1 && Free(above) || current == 2 && Free(right) || current == -2 && Free(left)) return current;
            return Free(below) ? 1 : Free(above) ? -1 : Free(right) ? 2 : Free(left) ? -2 : 0;
        }

        private static Placed Candidate(Rect own, Vector2 size, int side, float lift, float thickness)
        {
            float cx = own.center.x, cy = own.center.y, half = thickness * .5f;
            return side switch
            {
                0 => new Placed { Label = new Rect(cx - size.x * .5f, own.yMin - lift - size.y, size.x, size.y), Leader = new Rect(cx - half, own.yMin - lift, thickness, lift) },
                1 => new Placed { Label = new Rect(cx - size.x * .5f, own.yMax + lift, size.x, size.y), Leader = new Rect(cx - half, own.yMax, thickness, lift) },
                2 => new Placed { Label = new Rect(own.xMax + lift, cy - size.y * .5f, size.x, size.y), Leader = new Rect(own.xMax, cy - half, lift, thickness) },
                _ => new Placed { Label = new Rect(own.xMin - lift - size.x, cy - size.y * .5f, size.x, size.y), Leader = new Rect(own.xMin - lift, cy - half, lift, thickness) }
            };
        }

        /// <summary>A rectangle with <paramref name="by"/> added on every side.</summary>
        public static Rect Grown(Rect r, float by) => new Rect(r.x - by, r.y - by, r.width + by * 2, r.height + by * 2);

        public static bool Within(Rect outer, Rect inner) =>
            inner.xMin >= outer.xMin - 1e-3f && inner.xMax <= outer.xMax + 1e-3f && inner.yMin >= outer.yMin - 1e-3f && inner.yMax <= outer.yMax + 1e-3f;

        public static Rect Union(Rect a, Rect b) =>
            Rect.MinMaxRect(Mathf.Min(a.xMin, b.xMin), Mathf.Min(a.yMin, b.yMin), Mathf.Max(a.xMax, b.xMax), Mathf.Max(a.yMax, b.yMax));

        private static float Gap(Rect a, Rect b)
        {
            float dx = Mathf.Max(0, Mathf.Max(a.xMin - b.xMax, b.xMin - a.xMax)), dy = Mathf.Max(0, Mathf.Max(a.yMin - b.yMax, b.yMin - a.yMax));
            return Mathf.Sqrt(dx * dx + dy * dy);
        }
    }

    /// <summary>The frame's markers as one mesh of quads, refilled each frame without allocating.</summary>
    internal sealed class MarkerMesh : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Vertex { public Vector3 Position; public Color32 Colour; public Vector4 Uv, Data; }
        /// <summary>The most markers a frame: every mod's (128, lane B602) and as many of the room's own.</summary>
        public const int Capacity = 256;
        /// <summary>The most quads: a marker may add a ring and a pointer.</summary>
        public const int Quads = Capacity * 3;
        private NativeArray<Vertex> _vertices = new(Quads * 4, Allocator.Persistent);
        public readonly Mesh Mesh = new() { name = "Map markers", hideFlags = HideFlags.HideAndDontSave };
        public int Count { get; private set; }
        private const MeshUpdateFlags Quiet = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices
            | MeshUpdateFlags.DontNotifyMeshUsers | MeshUpdateFlags.DontResetBoneBounds;

        public MarkerMesh()
        {
            Mesh.MarkDynamic();
            Mesh.SetVertexBufferParams(Quads * 4,
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 4));
            var indices = new ushort[Quads * 6];
            for (int q = 0; q < Quads; q++)
            {
                int i = q * 6, v = q * 4;
                indices[i] = (ushort)v; indices[i + 1] = (ushort)(v + 1); indices[i + 2] = (ushort)(v + 2);
                indices[i + 3] = (ushort)v; indices[i + 4] = (ushort)(v + 2); indices[i + 5] = (ushort)(v + 3);
            }
            Mesh.SetIndexBufferParams(indices.Length, IndexFormat.UInt16);
            Mesh.SetIndexBufferData(indices, 0, 0, indices.Length, Quiet);
            Mesh.subMeshCount = 1;
            Mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);
        }

        /// <summary>A number that changes when what was added changes: the same picture gives the same number.</summary>
        public int Signature { get; private set; }
        public void Clear() { Count = 0; Signature = 17; }
        private static int Bits(float value) => BitConverter.SingleToInt32Bits(value);

        /// <summary>
        /// One marker: its centre in pixels from the picture's centre, the way its top points (a unit vector),
        /// its shape and radius in pixels.
        /// </summary>
        public void Add(Vector2 centre, Vector2 up, int shape, float radius, Color32 colour, float variant = 0, float pulse = 0)
        {
            if (Count >= Quads) return;
            float half = radius * MapMarkers.Pad;
            var right = new Vector2(up.y, -up.x) * half;
            up *= half;
            var data = new Vector4(shape, radius, variant, pulse);
            unchecked
            {
                int h = Signature;
                h = h * 31 + Bits(centre.x); h = h * 31 + Bits(centre.y); h = h * 31 + Bits(up.x); h = h * 31 + Bits(up.y);
                h = h * 31 + Bits(radius); h = h * 31 + Bits(pulse); h = h * 31 + shape + ((int)variant << 8);
                h = h * 31 + (colour.r | colour.g << 8 | colour.b << 16 | colour.a << 24);
                Signature = h;
            }
            int v = Count++ * 4;
            _vertices[v] = new Vertex { Position = centre - right - up, Colour = colour, Uv = new Vector4(-1, -1), Data = data };
            _vertices[v + 1] = new Vertex { Position = centre + right - up, Colour = colour, Uv = new Vector4(1, -1), Data = data };
            _vertices[v + 2] = new Vertex { Position = centre + right + up, Colour = colour, Uv = new Vector4(1, 1), Data = data };
            _vertices[v + 3] = new Vertex { Position = centre - right + up, Colour = colour, Uv = new Vector4(-1, 1), Data = data };
        }

        public void Upload()
        {
            if (Count > 0) Mesh.SetVertexBufferData(_vertices, 0, 0, Count * 4, 0, Quiet);
            Mesh.SetSubMesh(0, new SubMeshDescriptor(0, Count * 6) { firstVertex = 0, vertexCount = Count * 4 }, Quiet);
        }

        public void Dispose()
        {
            if (_vertices.IsCreated) _vertices.Dispose();
            if (Application.isPlaying) UnityEngine.Object.Destroy(Mesh);
            else UnityEngine.Object.DestroyImmediate(Mesh);
        }
    }
}
