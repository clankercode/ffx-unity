// FFXU (lane B602, mp-world-marks): mod API version 62 — marks of players and spots. Map markers take the icons
// "player", "ping" and "waypoint", a heading, over_fog and a ttl (read here, used by ModHost.Api37.cs); ffxu.world.label
// stands a short text or icon over a point of the 3D field (ModWorldLabels.cs holds them, ModWorldLabelsView.cs draws them).
// Nothing here writes to the game: it draws over it, so it has no permission gate.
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
                marker.Pulses = Ttl > 0 && marker.Look == MarkerKind.Ping;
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

        // ---- ffxu.world -------------------------------------------------------------------------------------------

        /// <summary>At most this many letters of a world label, the ellipsis of a cut one among them.</summary>
        public const int WorldLabelMaxLength = 24;

        private readonly ModWorldLabelRegistry _worldLabels = new ModWorldLabelRegistry();

        /// <summary>Lane B602 (API 62): every mod's labels in the 3D field.</summary>
        public ModWorldLabelRegistry WorldLabels => _worldLabels;

        private void Api62(Mod m, Table ffxu)
        {
            var handle = new ByteObject<ModWorldLabel>("ffxu.world.label");
            handle.Add("set", (label, a) => WorldLabelSet(m, label, a));
            handle.Add("remove", (label, a) =>
            {
                m.Budget.Charge(4);
                return DynValue.NewBoolean(_worldLabels.Remove(label));
            });
            var world = new Table(m.Script);
            world.Set("label", DynValue.NewCallback((c, a) => WorldLabelCall(m, handle, a), "label"));
            ffxu.Set("world", ReadOnly(m, world, "ffxu.world"));
        }

        /// <summary>A stopped mod's labels go with it.</summary>
        private void StopApi62(Mod m) => _worldLabels.ClearMod(m.Id);

        private const string WorldLabelFn = "ffxu.world.label";

        /// <summary><c>ffxu.world.label{...}</c>: the label's handle, or <c>false, why</c> when the mod holds all it may, or no room is known and none was given.</summary>
        private DynValue WorldLabelCall(Mod m, ByteObject<ModWorldLabel> handle, CallbackArguments a)
        {
            m.Budget.Charge(16);
            var label = new ModWorldLabel { ModId = m.Id, Room = _state.Map };
            var spec = WorldLabelSpec(a, 0, WorldLabelFn);
            ReadWorldLabel(label, spec, true, WorldLabelFn);
            // a mod's file runs before the game was read: "the room of this moment" is none, and the label would never be drawn
            if (_state.Map <= 0 && spec.Get("room").IsNil())
                return DynValue.NewTuple(DynValue.False, DynValue.NewString($"{WorldLabelFn}: room not known yet: give 'room', or make the label from room_enter or update"));
            if (_worldLabels.CountForMod(m.Id) >= ModWorldLabelRegistry.MaxPerMod)
                return DynValue.NewTuple(DynValue.False, DynValue.NewString($"{WorldLabelFn}: at most {ModWorldLabelRegistry.MaxPerMod} labels a mod, over every room"));
            _worldLabels.Add(label);
            return UserData.Create(label, handle);
        }

        /// <summary><c>label:set{...}</c>: changes what the spec names, keeps the rest; <c>false, why</c> once it was removed.</summary>
        private DynValue WorldLabelSet(Mod m, ModWorldLabel label, CallbackArguments a)
        {
            m.Budget.Charge(8);
            const string fn = WorldLabelFn + ":set";
            var spec = WorldLabelSpec(a, 1, fn);
            if (label.Removed) return DynValue.NewTuple(DynValue.False, DynValue.NewString($"{fn}: the label was removed"));
            ReadWorldLabel(label, spec, false, fn);
            return DynValue.True;
        }

        private static Table WorldLabelSpec(CallbackArguments a, int at, string fn)
        {
            if (a.Count <= at || a[at].Type != DataType.Table) throw new ScriptRuntimeException(fn + ": expected a table { x, y, z, text, ... }");
            return Behind(a[at].Table);
        }

        /// <summary>
        /// Reads a label's spec: a new one needs x, y, z and a text or an icon; a set takes any part. All of it is read before any
        /// of it is used, so a spec with a mistake changes nothing.
        /// </summary>
        private static void ReadWorldLabel(ModWorldLabel label, Table spec, bool whole, string fn)
        {
            Vector3 field = label.Field;
            if (whole || !spec.Get("x").IsNil()) field.x = MarkerCoordinate(spec, "x", fn);
            if (whole || !spec.Get("y").IsNil()) field.y = MarkerCoordinate(spec, "y", fn);
            if (whole || !spec.Get("z").IsNil()) field.z = MarkerCoordinate(spec, "z", fn);

            int room = label.Room;
            var roomValue = spec.Get("room");
            if (!roomValue.IsNil())
            {
                if (roomValue.Type != DataType.Number || !(roomValue.Number >= 0 && roomValue.Number <= 0xffff) || roomValue.Number != Math.Floor(roomValue.Number))
                    throw new ScriptRuntimeException($"{fn}: 'room' must be an integer 0..65535 (as ffxu.state.map gives)");
                room = (int)roomValue.Number;
            }

            string text = label.Text;
            var textValue = spec.Get("text");
            if (!textValue.IsNil())
            {
                if (textValue.Type != DataType.String && textValue.Type != DataType.Number)
                    throw new ScriptRuntimeException($"{fn}: 'text' must be a string or a number");
                text = OneLine62(Clip(textValue.ToPrintString(), WorldLabelMaxLength));
            }

            var icon = label.Icon;
            var iconValue = spec.Get("icon");
            if (iconValue.Type == DataType.Boolean && !iconValue.Boolean) icon = MarkerKind.None;
            else if (!iconValue.IsNil() && (iconValue.Type != DataType.String || !MapMarkers.TryModIcon(iconValue.String, out icon, true)))
                throw new ScriptRuntimeException($"{fn}: 'icon' must be \"player\", \"ping\", \"waypoint\", \"star\", \"chest\", \"save\", \"exit\" or \"primer\", or false for none");
            if (text.Length == 0 && icon == MarkerKind.None)
                throw new ScriptRuntimeException($"{fn}: a label needs a 'text' or an 'icon'");

            uint rgb = ParseWordColor(spec.Get("color"), label.Rgb, "color", fn);
            float size = label.Size;
            var sizeValue = spec.Get("size");
            if (!sizeValue.IsNil())
            {
                if (sizeValue.Type != DataType.Number || double.IsNaN(sizeValue.Number) || double.IsInfinity(sizeValue.Number))
                    throw new ScriptRuntimeException($"{fn}: 'size' must be a finite number");
                size = (float)Clamp(sizeValue.Number, 0.5, 2);
            }

            label.Field = field;
            label.World = GameStateView.FieldPoint(field);
            label.Room = room;
            label.Size = size;
            if (text == label.Text && icon == label.Icon && rgb == label.Rgb) return;
            label.Text = text;
            label.Icon = icon;
            label.Rgb = rgb;
            label.Look++;
        }

        /// <summary>One line without its outer spaces: a line break or another control character is a space.</summary>
        private static string OneLine62(string text)
        {
            char[]? line = null;
            for (int i = 0; i < text.Length; i++)
                if (char.IsControl(text[i])) (line ??= text.ToCharArray())[i] = ' ';
            return (line == null ? text : new string(line)).Trim();
        }
    }
}
