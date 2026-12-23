// FFXU (lane B436, jecht-sphere-map): the map markers Lua mods place (mod API 37), and what mods read of the
// Jecht Spheres the rooms' event scripts place.
using System;
using System.Collections.Generic;
using FFXU.Runtime.RoomMap;
using UnityEngine;

namespace FFXU.Modding
{
    /// <summary>One marker a Lua mod placed on the map (mod API 37), kept ready: the map asks for it a frame, nothing is built then.</summary>
    public sealed class ModMapMarker
    {
        public string ModId = "";
        public string Id = "";
        /// <summary>The room it shows in (the map number <c>ffxu.state.map</c> gives); none before it is set.</summary>
        public int Room = -1;
        /// <summary>Where it stands as the mod gave it: the game's field space (y down).</summary>
        public Vector3 Field;
        /// <summary>Lane B602: placed by a mod older than API 62; those share <see cref="ModMarkerRegistry.MaxMarkers"/> between them.</summary>
        public bool Old;
        /// <summary>Lane B602: how long it was to stay, in seconds, as the mod gave it (0: until it is removed).</summary>
        public double Ttl;
        /// <summary>When it goes, on <see cref="ModMarkerRegistry.Clock"/>; infinity without a <see cref="Ttl"/>.</summary>
        public double Until = double.PositiveInfinity;
        /// <summary>The ready marker, in Unity space. A "done" one carries its dimming in its colour's alpha.</summary>
        public MapMarker Marker;
    }

    /// <summary>
    /// Every mod's map markers, owned by <see cref="ModHost"/>. A mod's markers are its own: a mod adds, replaces and
    /// removes by id and nothing reaches another mod's. While any are held the map asks this each frame
    /// (<see cref="IMapMarkerSource"/>) for the markers of the room shown; that walk allocates nothing.
    /// </summary>
    public sealed class ModMarkerRegistry : IMapMarkerSource
    {
        /// <summary>At most this many markers a mod, over every room.</summary>
        public const int MaxMarkersPerMod = 16;
        /// <summary>At most this many markers over every mod older than API 62.</summary>
        public const int MaxMarkers = 64;
        /// <summary>API 62 (lane B602): at most this many markers a mod, over every room.</summary>
        public const int MaxMarkersPerMod62 = 64;
        /// <summary>API 62: at most this many markers over every mod, the older ones' among them (the map draws
        /// <see cref="MarkerMesh.Capacity"/> a frame, all markers together).</summary>
        public const int MaxMarkers62 = 128;
        /// <summary>The alpha of a "done" marker: drawn dimmed, a little over a third.</summary>
        public const byte DoneAlpha = 96;

        /// <summary>Lane B602: a marker with a <c>ttl</c> fades out over this last part of it, in seconds.</summary>
        public const double FadeSeconds = 1;

        /// <summary>The clock a <c>ttl</c> runs on, in seconds (<see cref="ModHost"/>'s own, which tests inject).</summary>
        public Func<double> Clock = () => 0;
        /// <summary>How many markers went because their time was up (a kept <c>list()</c> is built again when it goes up).</summary>
        public int Dropped { get; private set; }

        private readonly List<ModMapMarker> _markers = new(MaxMarkersPerMod);
        private readonly ModState _state;
        private bool _attached;

        public ModMarkerRegistry(ModState state) { _state = state; }

        /// <summary>Every marker held, every mod's.</summary>
        public IReadOnlyList<ModMapMarker> Markers => _markers;

        public ModMapMarker Find(string modId, string id)
        {
            for (int i = 0; i < _markers.Count; i++)
            {
                var m = _markers[i];
                if (string.Equals(m.ModId, modId, StringComparison.Ordinal) && string.Equals(m.Id, id, StringComparison.Ordinal)) return m;
            }
            return null;
        }

        public int CountForMod(string modId)
        {
            int n = 0;
            for (int i = 0; i < _markers.Count; i++)
                if (string.Equals(_markers[i].ModId, modId, StringComparison.Ordinal)) n++;
            return n;
        }

        /// <summary>
        /// Why mod <paramref name="modId"/> may not add one more marker, or null when it may. A mod of API 62 or newer holds
        /// 64, all mods together 128; an older mod keeps what it was promised, 16 of the 64 the older mods share, so a newer
        /// mod that holds many does not lock the older ones out of theirs, while fewer than 128 are held in all.
        /// </summary>
        public string RefuseOneMore(string modId, bool api62)
        {
            int perMod = api62 ? MaxMarkersPerMod62 : MaxMarkersPerMod;
            if (CountForMod(modId) >= perMod) return $"at most {perMod} markers a mod, over every room";
            int held = _markers.Count, most = MaxMarkers62;
            if (!api62 && held < MaxMarkers62)
            {
                held = 0;
                most = MaxMarkers;
                for (int i = 0; i < _markers.Count; i++) if (_markers[i].Old) held++;
            }
            return held >= most ? $"the mods hold {most} markers already; none can be added until one goes" : null;
        }

        /// <summary>Marker <paramref name="id"/> of mod <paramref name="modId"/> in room <paramref name="room"/>, added or replaced.</summary>
        public ModMapMarker Set(string modId, string id, int room, in MapMarker marker)
        {
            var m = Find(modId, id);
            if (m == null)
            {
                m = new ModMapMarker { ModId = modId, Id = id };
                _markers.Add(m);
                if (!_attached) { _attached = true; MapMarkers.Register(this); }
            }
            m.Room = room;
            m.Marker = marker;
            m.Ttl = 0;
            m.Until = double.PositiveInfinity;
            return m;
        }

        /// <summary>Lane B602: marker <paramref name="m"/> goes in <paramref name="ttl"/> seconds from now (0: it stays).</summary>
        public void Expire(ModMapMarker m, double ttl)
        {
            m.Ttl = ttl;
            m.Until = ttl > 0 ? Clock() + ttl : double.PositiveInfinity;
        }

        /// <summary>Takes the markers whose time is up. Called once a frame and before a mod reads or counts its markers.</summary>
        public void DropExpired()
        {
            if (_markers.Count == 0) return;
            double now = Clock();
            bool any = false;
            for (int i = _markers.Count - 1; i >= 0; i--)
            {
                if (now < _markers[i].Until) continue;
                _markers.RemoveAt(i);
                Dropped++;
                any = true;
            }
            if (any) DetachWhenEmpty();
        }

        /// <summary>How much of a marker is left to see at <paramref name="now"/>: 1, then down to 0 over its last second.</summary>
        public static float Fade(double until, double now)
        {
            double left = until - now;
            return left >= FadeSeconds ? 1 : left <= 0 ? 0 : (float)(left / FadeSeconds);
        }

        /// <summary>False when the mod had no marker of that id.</summary>
        public bool Remove(string modId, string id)
        {
            var m = Find(modId, id);
            if (m == null) return false;
            _markers.Remove(m);
            DetachWhenEmpty();
            return true;
        }

        /// <summary>Takes every marker of mod <paramref name="modId"/>; returns how many there were.</summary>
        public int ClearMod(string modId)
        {
            int n = 0;
            for (int i = _markers.Count - 1; i >= 0; i--)
            {
                if (!string.Equals(_markers[i].ModId, modId, StringComparison.Ordinal)) continue;
                _markers.RemoveAt(i);
                n++;
            }
            DetachWhenEmpty();
            return n;
        }

        /// <summary>The markers of the room shown now; those of other rooms stay held and are not drawn.</summary>
        public void Collect(MapMarkerList markers)
        {
            int room = _state.Map;
            double now = Clock();
            for (int i = 0; i < _markers.Count; i++)
            {
                var m = _markers[i];
                if (m.Room != room) continue;
                float fade = Fade(m.Until, now);
                if (fade <= 0) continue;
                var marker = m.Marker;
                if (fade < 1) marker.Colour.a = (byte)(marker.Colour.a * fade);
                markers.Add(marker);
            }
        }

        private void DetachWhenEmpty()
        {
            if (_attached && _markers.Count == 0) { _attached = false; MapMarkers.Unregister(this); }
        }
    }

    /// <summary>One Jecht Sphere a room's event script places, as <see cref="IModJechtSpheres"/> gives it.</summary>
    public struct ModJechtSphere
    {
        /// <summary>Where the sphere stands, in the game's field space (y down).</summary>
        public float X, Y, Z;
        /// <summary>Its bit of the save's sphere flags (0..=8).</summary>
        public int Bit;
        /// <summary>The save holds that bit: the sphere was taken.</summary>
        public bool Taken;
        /// <summary>The game shows the sphere now: the story is past its script's gate and it was not taken.</summary>
        public bool Shown;
    }

    /// <summary>
    /// API 37: what mods read of the Jecht Spheres. Kept apart from <see cref="IModServices"/> so existing test fakes
    /// compile unchanged; without it <c>ffxu.jecht_spheres</c> answers nil with the reason.
    /// </summary>
    public interface IModJechtSpheres
    {
        /// <summary>
        /// Copies up to <c>into.Length</c> spheres of room <paramref name="map"/> into <paramref name="into"/>. Returns
        /// -2 while the room's script is still being read (ask again), -1 with no game running or without the archive,
        /// else the room's count (only <c>into.Length</c> rows copied when it is smaller).
        /// </summary>
        int JechtSpheres(int map, ModJechtSphere[] into);

        /// <summary>
        /// 1 with how many placed spheres the save holds (<paramref name="taken"/>), how many are placed
        /// (<paramref name="total"/>) and which (bit n of <paramref name="mask"/> is sphere n's flag), else 0 with no
        /// game running.
        /// </summary>
        int JechtSphereProgress(out int taken, out int total, out int mask, out int tenth);
    }
}
