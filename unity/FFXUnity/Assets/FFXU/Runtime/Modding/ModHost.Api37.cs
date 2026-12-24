// FFXU (lane B436, jecht-sphere-map): mod API version 37 — map markers a mod places (ffxu.map_markers: a star or
// the game's own chest, save sphere, exit or primer icon in a room of the mod's choice, with a label and a state), and
// what mods read of the Jecht Spheres the rooms' event scripts place (ffxu.jecht_spheres).
#nullable enable
using System;
using FFXU.Runtime;
using FFXU.Runtime.RoomMap;
using MoonSharp.Interpreter;
using UnityEngine;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        /// <summary>At most this many letters of a marker's label (the room map draws labels a line long).</summary>
        public const int MarkerLabelMaxLength = 24;

        public sealed partial class Mod
        {
            /// <summary>The mod's markers as <c>ffxu.map_markers.list()</c> last gave them (null: build them again).</summary>
            internal DynValue MapMarkersValue;
            /// <summary>Lane B602: <see cref="ModMarkerRegistry.Dropped"/> when that list was built.</summary>
            internal int MapMarkersDropped;
            /// <summary>Working space of <c>ffxu.jecht_spheres.here()</c>, kept a call to the next.</summary>
            internal ModJechtSphere[] JechtSpheres;
        }

        private readonly ModMarkerRegistry _markers;

        /// <summary>Lane B436 (API 37): every mod's map markers.</summary>
        public ModMarkerRegistry Markers => _markers;

        /// <summary>
        /// Adds API 37's tables to the <c>ffxu</c> of a mod at API 37 or newer. Each mod has its own tables, so a
        /// mod at API 33 or lower never sees them.
        /// </summary>
        private void Api37(Mod m, Table ffxu)
        {
            var script = m.Script;
            var markers = new Table(script);
            markers.Set("set", DynValue.NewCallback((c, a) => MarkerSetCall(m, a), "set"));
            markers.Set("remove", DynValue.NewCallback((c, a) => MarkerRemoveCall(m, a), "remove"));
            markers.Set("clear", DynValue.NewCallback((c, a) => MarkerClearCall(m, a), "clear"));
            markers.Set("list", DynValue.NewCallback((c, a) => MarkerListCall(m), "list"));
            ffxu.Set("map_markers", ReadOnly(m, markers, "ffxu.map_markers"));

            var spheres = new Table(script);
            spheres.Set("here", DynValue.NewCallback((c, a) => JechtHereCall(m), "here"));
            spheres.Set("progress", DynValue.NewCallback((c, a) => JechtProgressCall(m), "progress"));
            ffxu.Set("jecht_spheres", ReadOnly(m, spheres, "ffxu.jecht_spheres"));
        }

        /// <summary>A stopped mod's markers go with it.</summary>
        private void StopApi37(Mod m)
        {
            _markers.ClearMod(m.Id);
            m.MapMarkersValue = null;
        }

        private const string MarkerFn = "ffxu.map_markers";

        private DynValue MarkerSetCall(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(8);
            string fn = MarkerFn + ".set";
            if (a.Count < 2) throw new ScriptRuntimeException(fn + ": expected (id, spec)");
            string id = ValidateBadgeId(a.AsType(0, "set", DataType.String).String, fn);
            var spec = Behind(a.AsType(1, "set", DataType.Table).Table);

            // the room, in the game's own numbers (ffxu.state.map)
            var room = spec.Get("room");
            if (room.Type != DataType.Number || double.IsNaN(room.Number) || double.IsInfinity(room.Number))
                throw new ScriptRuntimeException($"{fn}: 'room' must be an integer (the room's map number, as ffxu.state.map gives)");
            int roomNumber = (int)Math.Floor(room.Number);
            if (room.Number != roomNumber || roomNumber < 0 || roomNumber > 0xffff)
                throw new ScriptRuntimeException($"{fn}: 'room' must be an integer 0..65535");
            // where it stands, in the game's field space (y down)
            float x = MarkerCoordinate(spec, "x", fn), y = MarkerCoordinate(spec, "y", fn), z = MarkerCoordinate(spec, "z", fn);

            var icon = spec.Get("icon");
            MarkerKind look = MarkerKind.Mod;
            if (!icon.IsNil())
            {
                if (icon.Type != DataType.String || !MapMarkers.TryModIcon(icon.String, out look, m.Manifest.Api >= 62))
                    throw new ScriptRuntimeException($"{fn}: 'icon' must be \"star\", \"chest\", \"save\", \"exit\" or \"primer\"{(m.Manifest.Api >= 62 ? ", or \"player\", \"ping\" or \"waypoint\"" : "")}");
            }
            var state = spec.Get("state");
            bool done = false;
            if (!state.IsNil())
            {
                if (state.Type != DataType.String || state.String != "active" && state.String != "done")
                    throw new ScriptRuntimeException($"{fn}: 'state' must be \"active\" or \"done\"");
                done = state.String == "done";
            }
            uint rgb = ParseWordColor(spec.Get("color"), RgbOf(MapMarkers.ModColour(look)), "color", fn);
            var sizeValue = spec.Get("size");
            if (!sizeValue.IsNil() && (sizeValue.Type != DataType.Number || double.IsNaN(sizeValue.Number) || double.IsInfinity(sizeValue.Number)))
                throw new ScriptRuntimeException($"{fn}: 'size' must be a finite number");
            float size = sizeValue.IsNil() ? 1 : (float)Clamp(sizeValue.Number, 0.5, 2.5);
            bool pinned = !spec.Get("pinned").IsNil() && spec.Get("pinned").CastToBool();
            var labelValue = spec.Get("label");
            if (!labelValue.IsNil() && labelValue.Type != DataType.String && labelValue.Type != DataType.Number)
                throw new ScriptRuntimeException($"{fn}: 'label' must be a string or a number");
            string? label = labelValue.IsNil() ? null : Clip(labelValue.ToPrintString(), MarkerLabelMaxLength).Trim();
            if (label == "") label = null;

            _markers.DropExpired(); // lane B602
            bool exists = _markers.Find(m.Id, id) != null;
            var marks = m.Manifest.Api >= 62 ? ReadMarkerSpec62(spec, look, fn) : MarkerSpec62.None; // lane B602
            if (!exists && _markers.RefuseOneMore(m.Id, m.Manifest.Api >= 62) is { } refused)
                throw new ScriptRuntimeException($"{fn}: {refused}");
            var colour = new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, done ? ModMarkerRegistry.DoneAlpha : (byte)255);
            var marker = new MapMarker
            {
                Position = GameStateView.FieldPoint(new Vector3(x, y, z)), Icon = MarkerKind.Mod, Look = look, Colour = colour,
                Size = size, Pinned = pinned, Facing = float.NaN, Label = label, Layer = 2
            };
            if (m.Manifest.Api >= 62) marks.Apply(ref marker);
            var held = _markers.Set(m.Id, id, roomNumber, in marker);
            held.Field = new Vector3(x, y, z);
            held.Old = m.Manifest.Api < 62;
            if (marks.Ttl > 0) _markers.Expire(held, marks.Ttl);
            m.MapMarkersValue = null;
            return DynValue.True;
        }

        private DynValue MarkerRemoveCall(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(4);
            string fn = MarkerFn + ".remove";
            if (a.Count < 1) throw new ScriptRuntimeException(fn + ": expected (id)");
            string id = ValidateBadgeId(a.AsType(0, "remove", DataType.String).String, fn);
            _markers.DropExpired(); // lane B602
            bool removed = _markers.Remove(m.Id, id);
            if (removed) m.MapMarkersValue = null;
            return DynValue.NewBoolean(removed);
        }

        private DynValue MarkerClearCall(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(4);
            _markers.DropExpired(); // lane B602
            int n = _markers.ClearMod(m.Id);
            m.MapMarkersValue = null;
            return DynValue.NewNumber(n);
        }

        /// <summary>
        /// The mod's own markers, read-only rows <c>{{ id, room, x, y, z, icon, state, color, label, pinned, size }}</c>
        /// in the order they were added; built once and kept until one of the mod's markers changes.
        /// </summary>
        private DynValue MarkerListCall(Mod m)
        {
            m.Budget.Charge(4);
            _markers.DropExpired(); // lane B602
            if (m.MapMarkersValue != null && m.MapMarkersDropped == _markers.Dropped) return m.MapMarkersValue;
            m.MapMarkersDropped = _markers.Dropped;
            var all = new Table(m.Script);
            int n = 0;
            var held = _markers.Markers;
            for (int i = 0; i < held.Count; i++)
            {
                var marker = held[i];
                if (!string.Equals(marker.ModId, m.Id, StringComparison.Ordinal)) continue;
                var row = new Table(m.Script);
                row.Set("id", DynValue.NewString(marker.Id));
                row.Set("room", DynValue.NewNumber(marker.Room));
                row.Set("x", DynValue.NewNumber(marker.Field.x));
                row.Set("y", DynValue.NewNumber(marker.Field.y));
                row.Set("z", DynValue.NewNumber(marker.Field.z));
                row.Set("icon", DynValue.NewString(ModIconName(marker.Marker.Look)));
                row.Set("state", DynValue.NewString(marker.Marker.Colour.a == ModMarkerRegistry.DoneAlpha ? "done" : "active"));
                row.Set("color", DynValue.NewNumber(RgbOf(marker.Marker.Colour)));
                row.Set("label", marker.Marker.Label == null ? DynValue.Nil : DynValue.NewString(marker.Marker.Label));
                row.Set("pinned", DynValue.NewBoolean(marker.Marker.Pinned));
                row.Set("size", DynValue.NewNumber(marker.Marker.Size));
                if (m.Manifest.Api >= 62) MarkerRow62(row, marker);
                all.Set(++n, ReadOnly(m, row, "ffxu.map_markers.list.row"));
            }
            m.MapMarkersValue = ReadOnly(m, all, "ffxu.map_markers.list");
            return m.MapMarkersValue;
        }

        /// <summary>The icon's name as the mod gave it (<see cref="MapMarkers.TryModIcon"/>).</summary>
        private static string ModIconName(MarkerKind look) => look switch
        {
            MarkerKind.Chest => "chest", MarkerKind.SaveSphere => "save", MarkerKind.Exit => "exit", MarkerKind.Primer => "primer",
            MarkerKind.OtherPlayer => "player", MarkerKind.Ping => "ping", MarkerKind.Waypoint => "waypoint", _ => "star"
        };

        private static uint RgbOf(Color32 c) => (uint)(c.r << 16 | c.g << 8 | c.b);

        /// <summary>A required coordinate of a spec, in the game's field space: finite as the float it becomes too (1e39 is
        /// finite in Lua and infinite in a float, and a coordinate can come from a peer).</summary>
        private static float MarkerCoordinate(Table spec, string key, string fn)
        {
            var v = spec.Get(key);
            if (v.IsNil()) throw new ScriptRuntimeException($"{fn}: '{key}' is missing (where the marker stands, in the game's field space)");
            float at = v.Type == DataType.Number ? (float)v.Number : float.NaN;
            if (!float.IsFinite(at)) throw new ScriptRuntimeException($"{fn}: '{key}' must be a finite number");
            return at;
        }

        // ---- the Jecht Spheres ------------------------------------------------------------------------------------

        private const string JechtFn = "ffxu.jecht_spheres";
        /// <summary>Most rows <c>here()</c> hands out: no room's script places more spheres than this.</summary>
        private const int JechtRowCap = 16;

        /// <summary>
        /// The spheres of the room shown: read-only rows <c>{{ x, y, z, bit, taken, shown }}</c> in the room's script
        /// order, then <c>"ok"</c>. Nil with <c>"reading"</c> while the room's script is still being read on a thread
        /// (ask again next update), nil with <c>"none"</c> when no game runs, its archive is not open, or this FFXU
        /// has no game behind it.
        /// </summary>
        private DynValue JechtHereCall(Mod m)
        {
            m.Budget.Charge(4 + JechtRowCap);
            if (_services is not IModJechtSpheres spheres) return NilWith("none");
            m.JechtSpheres ??= new ModJechtSphere[JechtRowCap];
            int n = spheres.JechtSpheres(_state.Map, m.JechtSpheres);
            if (n == -2) return NilWith("reading");
            if (n < 0) return NilWith("none");
            var all = new Table(m.Script);
            int rows = Math.Min(n, JechtRowCap);
            for (int i = 0; i < rows; i++)
            {
                var s = m.JechtSpheres[i];
                var row = new Table(m.Script);
                row.Set("x", DynValue.NewNumber(s.X));
                row.Set("y", DynValue.NewNumber(s.Y));
                row.Set("z", DynValue.NewNumber(s.Z));
                row.Set("bit", DynValue.NewNumber(s.Bit));
                row.Set("taken", DynValue.NewBoolean(s.Taken));
                row.Set("shown", DynValue.NewBoolean(s.Shown));
                all.Set(i + 1, ReadOnly(m, row, "ffxu.jecht_spheres.here.row"));
            }
            return DynValue.NewTuple(ReadOnly(m, all, "ffxu.jecht_spheres.here"), DynValue.NewString("ok"));
        }

        /// <summary>
        /// <c>taken, total, mask</c>: how many placed spheres the save holds, how many are placed, and which (bit n of
        /// <c>mask</c> is sphere n's flag); nil with the reason with no game running or without the service.
        /// </summary>
        private DynValue JechtProgressCall(Mod m)
        {
            m.Budget.Charge(4);
            if (_services is not IModJechtSpheres spheres) return NilWhy(JechtFn + ".progress", "this FFXU has no game behind it");
            if (spheres.JechtSphereProgress(out int taken, out int total, out int mask, out int tenth) != 1)
                return NilWhy(JechtFn + ".progress", "no game is running");
            // Lane B485: the count is of the ten spheres, the nine placed and the story's. A mod of API 37..41 keeps what
            // it was promised, the placed nine alone; from API 42 the fourth answer says whether the story's is held.
            if (m.Manifest.Api < 42)
                return DynValue.NewTuple(DynValue.NewNumber(taken - tenth), DynValue.NewNumber(total - 1), DynValue.NewNumber(mask));
            return DynValue.NewTuple(DynValue.NewNumber(taken), DynValue.NewNumber(total), DynValue.NewNumber(mask),
                DynValue.NewBoolean(tenth != 0));
        }

        /// <summary><c>nil, why</c>: how an API 37 read refuses.</summary>
        private static DynValue NilWhy(string fn, string why) =>
            DynValue.NewTuple(DynValue.Nil, DynValue.NewString($"{fn}: {why}"));

        /// <summary><c>nil, how</c>: the two answers of <see cref="JechtHereCall"/> without rows.</summary>
        private static DynValue NilWith(string how) => DynValue.NewTuple(DynValue.Nil, DynValue.NewString(how));
    }
}
