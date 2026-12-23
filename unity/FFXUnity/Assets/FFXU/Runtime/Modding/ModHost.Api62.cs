// FFXU (lane B602, mp-world-marks): mod API version 62 — marks of players and spots. Map markers take the icons
// "player", "ping" and "waypoint", a heading and over_fog (read here, used by ModHost.Api37.cs).
// Nothing here writes to the game: it draws over it, so it has no permission gate.
#nullable enable
using FFXU.Runtime.RoomMap;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        /// <summary>What API 62 adds to a marker's spec.</summary>
        private struct MarkerSpec62
        {
            /// <summary>The way it faces, in the game's yaw (radians); NaN for none.</summary>
            public float Heading;
            public bool OverFog;
            /// <summary>A mark of a player or a spot: over the room's things, and on the minimap's rim unless the mod says no.</summary>
            public bool Mark;
            /// <summary>What <c>pinned</c> was given as; null when it was not.</summary>
            public bool? Pinned;
            /// <summary>Seconds it stays; 0 for until it is removed.</summary>
            public double Ttl;

            public static readonly MarkerSpec62 None = new MarkerSpec62 { Heading = float.NaN };

            public void Apply(ref MapMarker marker)
            {
                marker.Facing = Heading;
                marker.OverFog = OverFog;
                if (!Mark) return;
                marker.Layer = 3;
                marker.Pinned = Pinned ?? true;
            }
        }

        /// <summary>The longest <c>ttl</c>: an hour. A mark that is to stay has none.</summary>
        public const double MarkerTtlMax = 3600;

        /// <summary>Once a frame: the markers whose time is up go (the map draws none of them from that moment on already).</summary>
        private void MarksFrame62() => _markers.DropExpired();

        private static MarkerSpec62 ReadMarkerSpec62(Table spec, MarkerKind look, string fn)
        {
            var read = MarkerSpec62.None;
            var heading = spec.Get("heading");
            if (!heading.IsNil())
            {
                if (heading.Type != DataType.Number || double.IsNaN(heading.Number) || double.IsInfinity(heading.Number))
                    throw new ScriptRuntimeException($"{fn}: 'heading' must be a finite number (radians, from +x towards +z)");
                // one turn: a float of a very large angle would lose its direction
                read.Heading = (float)System.Math.IEEERemainder(heading.Number, System.Math.PI * 2);
            }
            read.OverFog = ReadFlag62(spec, "over_fog", fn) ?? false;
            var pinned = spec.Get("pinned");
            read.Pinned = pinned.IsNil() ? (bool?)null : pinned.CastToBool();
            var ttl = spec.Get("ttl");
            if (!ttl.IsNil())
            {
                if (ttl.Type != DataType.Number || !(ttl.Number > 0) || double.IsInfinity(ttl.Number))
                    throw new ScriptRuntimeException($"{fn}: 'ttl' must be a number of seconds over 0");
                read.Ttl = System.Math.Min(ttl.Number, MarkerTtlMax);
            }
            read.Mark = look is MarkerKind.OtherPlayer or MarkerKind.Ping or MarkerKind.Waypoint;
            return read;
        }

        /// <summary>An optional true or false of a spec: null when it is not there, an error when it is anything else.</summary>
        private static bool? ReadFlag62(Table spec, string key, string fn)
        {
            var v = spec.Get(key);
            if (v.IsNil()) return null;
            if (v.Type != DataType.Boolean) throw new ScriptRuntimeException($"{fn}: '{key}' must be true or false");
            return v.Boolean;
        }

        /// <summary>API 62's fields of a <c>ffxu.map_markers.list()</c> row.</summary>
        private static void MarkerRow62(Table row, ModMapMarker marker)
        {
            row.Set("heading", float.IsNaN(marker.Marker.Facing) ? DynValue.Nil : DynValue.NewNumber(marker.Marker.Facing));
            row.Set("over_fog", DynValue.NewBoolean(marker.Marker.OverFog));
            row.Set("ttl", marker.Ttl > 0 ? DynValue.NewNumber(marker.Ttl) : DynValue.Nil);
        }
    }
}
