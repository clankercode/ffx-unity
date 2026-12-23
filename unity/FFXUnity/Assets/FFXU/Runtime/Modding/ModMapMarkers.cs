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
        /// mod that holds many does not lock the older ones out of theirs.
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
            return m;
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
            for (int i = 0; i < _markers.Count; i++)
            {
                var m = _markers[i];
                if (m.Room == room) markers.Add(m.Marker);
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
