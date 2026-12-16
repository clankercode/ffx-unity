// FFXU (lane B445, room-flags): mod API 34 — the running room's door, gate and lift flags (ffxu.save.room_flags)
// and a cheat-gated edit of one of them (ffxu.cheats.save_set_room_flag), optionally re-entering the room.
using System;
using System.Globalization;
using MoonSharp.Interpreter;
using Newtonsoft.Json.Linq;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        /// <summary>Adds API 34's reader to the API 26 <c>ffxu.save</c> table (built per mod, before it is sealed).</summary>
        private void Api34Save(Mod m, Table save)
        {
            save.Set("room_flags", DynValue.NewCallback((c, a) => SaveReadRoomFlags(m), "room_flags"));
        }

        private void Api34Cheats(Mod m, Table cheats)
        {
            cheats.Set("save_set_room_flag", DynValue.NewCallback((c, a) => SaveSetRoomFlag(m, a), "save_set_room_flag"));
        }

        // ---- ffxu.save.room_flags (API 34, read-only, nil when no game is loaded) ---------------------------------

        private DynValue SaveReadRoomFlags(Mod m)
        {
            if (_services is not IModSaveEditor svc || !svc.SaveEditorState("room_flags", out string json) || string.IsNullOrEmpty(json))
                return DynValue.Nil;
            JObject root;
            try { root = JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException) { return DynValue.Nil; }

            var script = m.Script;
            var tbl = new Table(script);
            tbl.Set("ready", DynValue.NewBoolean((bool?)root["ready"] == true));
            tbl.Set("map", IntOrNil(root["map"]));
            tbl.Set("event", DynValue.NewString((string)root["event"] ?? ""));
            tbl.Set("entrance", IntOrNil(root["entrance"]));
            if (root["reason"] != null && root["reason"].Type == JTokenType.String)
                tbl.Set("reason", DynValue.NewString((string)root["reason"]));

            var flagsTbl = new Table(script);
            if (root["flags"] is JArray flags)
            {
                int n = 0;
                foreach (var row in flags)
                {
                    n++;
                    string at = "ffxu.save.room_flags.flags[" + n.ToString(CultureInfo.InvariantCulture) + "]";
                    var r = new Table(script);
                    r.Set("save_offset", DynValue.NewNumber((int?)row["save_offset"] ?? 0));
                    r.Set("var_offset", DynValue.NewNumber((int?)row["var_offset"] ?? 0));
                    r.Set("label", DynValue.NewString((string)row["label"] ?? ""));
                    r.Set("value", IntOrNil(row["value"]));
                    r.Set("one_way", DynValue.NewBoolean((bool?)row["one_way"] == true));

                    var valuesTbl = new Table(script);
                    if (row["values"] is JArray values)
                        for (int i = 0; i < values.Count; i++)
                            valuesTbl.Set(i + 1, DynValue.NewNumber((int)values[i]));
                    r.Set("values", ReadOnly(m, valuesTbl, at + ".values"));

                    var readersTbl = new Table(script);
                    if (row["readers"] is JArray readers)
                    {
                        int k = 0;
                        foreach (var rd in readers)
                        {
                            k++;
                            var t = new Table(script);
                            t.Set("worker", DynValue.NewNumber((int?)rd["worker"] ?? -1));
                            t.Set("kind", DynValue.NewString((string)rd["kind"] ?? ""));
                            t.Set("object", IntOrNil(rd["object"]));
                            t.Set("when", DynValue.NewString((string)rd["when"] ?? ""));
                            var effTbl = new Table(script);
                            if (rd["effects"] is JArray effects)
                                for (int i = 0; i < effects.Count; i++)
                                    effTbl.Set(i + 1, DynValue.NewString((string)effects[i] ?? ""));
                            t.Set("effects", ReadOnly(m, effTbl, at + ".readers[" + k + "].effects"));
                            readersTbl.Set(k, ReadOnly(m, t, at + ".readers[" + k + "]"));
                        }
                    }
                    r.Set("readers", ReadOnly(m, readersTbl, at + ".readers"));

                    var writersTbl = new Table(script);
                    if (row["writers"] is JArray writers)
                    {
                        int k = 0;
                        foreach (var wr in writers)
                        {
                            k++;
                            var t = new Table(script);
                            t.Set("worker", DynValue.NewNumber((int?)wr["worker"] ?? -1));
                            t.Set("kind", DynValue.NewString((string)wr["kind"] ?? ""));
                            t.Set("value", IntOrNil(wr["value"]));
                            writersTbl.Set(k, ReadOnly(m, t, at + ".writers[" + k + "]"));
                        }
                    }
                    r.Set("writers", ReadOnly(m, writersTbl, at + ".writers"));
                    flagsTbl.Set(n, ReadOnly(m, r, at));
                }
            }
            tbl.Set("flags", ReadOnly(m, flagsTbl, "ffxu.save.room_flags.flags"));
            return ReadOnly(m, tbl, "ffxu.save.room_flags");
        }

        private static DynValue IntOrNil(JToken tok) =>
            tok != null && tok.Type == JTokenType.Integer ? DynValue.NewNumber((long)tok) : DynValue.Nil;

        // ---- ffxu.cheats.save_set_room_flag (API 34, cheat-gated, frame-boundary queued) ---------------------------

        /// <summary>
        /// <c>save_set_room_flag(map, save_offset, value [, reload] [, done])</c>: the native side refuses a map other
        /// than the current room and an offset that is not one of its listed flags.
        /// </summary>
        private DynValue SaveSetRoomFlag(Mod m, CallbackArguments a)
        {
            const string fn = "ffxu.cheats.save_set_room_flag";
            int map = WholeNumberArg(a, 0, 0, 0xffff, fn, "first argument must be the room id the flags were read in");
            int offset = WholeNumberArg(a, 1, 0, 0x7fff_ffff, fn, "second argument must be a flag's save_offset");
            int value = WholeNumberArg(a, 2, -128, 255, fn, "third argument must be a byte value (-128..255)");
            bool reload = false;
            int next = 3;
            if (a.Count > 3 && a[3].Type == DataType.Boolean)
            {
                reload = a[3].Boolean;
                next = 4;
            }
            else if (a.Count > 3 && !a[3].IsNil() && a[3].Type != DataType.Function && a[3].Type != DataType.ClrFunction)
            {
                throw new ScriptRuntimeException(fn + ": fourth argument must be a boolean (reload) or a callback");
            }
            var done = OptionalCallback(a, next, fn);
            string what = string.Format(CultureInfo.InvariantCulture, "set room {0} save+0x{1:x} = {2}{3}",
                map, offset, value, reload ? " and reload" : "");
            string req = new JObject
            {
                ["op"] = "set_room_flag",
                ["map"] = map,
                ["save_offset"] = offset,
                ["value"] = value,
                ["reload"] = reload,
            }.ToString(Newtonsoft.Json.Formatting.None);
            return QueueSaveEdit(m, req, what, done);
        }

        private static int WholeNumberArg(CallbackArguments a, int index, int min, int max, string fn, string message)
        {
            if (a.Count > index && a[index].Type == DataType.Number)
            {
                double n = a[index].Number;
                if (Math.Floor(n) == n && n >= min && n <= max) return (int)n;
            }
            throw new ScriptRuntimeException(fn + ": " + message);
        }

        private static string RoomFlagSummary(JObject result, bool compact)
        {
            string label = (string)result["label"] ?? "flag";
            int offset = (int?)result["save_offset"] ?? 0;
            int after = (int?)result["value_after"] ?? 0;
            bool reloaded = (bool?)result["reloaded"] == true;
            if (compact) return string.Format(CultureInfo.InvariantCulture, "{0} = {1}{2}", label, after, reloaded ? " (reload)" : "");
            return string.Format(CultureInfo.InvariantCulture, "{0} (save+0x{1:x}) = {2}{3}", label, offset, after,
                reloaded ? ", room reloading" : " (re-enter the room to update)");
        }
    }
}
