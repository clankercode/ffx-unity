// FFXU (lane B600, mp-figures): mod API version 60 — ffxu.field.figure{}: party members a mod shows beside the leader
// (the other players of a session), moved by the poses the mod passes on as it receives them. Drawing only
// (Field.RemoteFigures, Field.RemoteFigureStage): no actor of the game, no collision, nothing the game's scripts or a
// save can see. A stopped mod's figures go with it.
#nullable enable
using System;
using FFXU.Runtime;
using FFXU.Runtime.Field;
using MoonSharp.Interpreter;
using UnityEngine;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        private const string FigureFn = FieldFn + ".figure";

        /// <summary>Adds API 60's call to the <c>ffxu.field</c> table before it is sealed.</summary>
        private void Api60Field(Mod m, Table field) =>
            field.Set("figure", DynValue.NewCallback((c, a) => FigureCall(m, a), "figure"));

        /// <summary>A stopped mod's figures leave the field, and a handle it still holds says "removed".</summary>
        private static void StopApi60(Mod m) => RemoteFigures.RemoveOwner(m.Id);

        private static DynValue FigureRefused(string why) =>
            DynValue.NewTuple(DynValue.False, DynValue.NewString(why));

        /// <summary><c>figure{ model, name, color, visible }</c>: a handle, or <c>nil, why</c>.</summary>
        private DynValue FigureCall(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(20);
            var spec = FigureSpec(a, 0, FigureFn);
            var made = new RemoteFigure(m.Id, 0);
            if (!ApplyFigure(m, made, spec, FigureFn, true, out string why)) return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(why));
            var f = made.Fiend != 0 ? RemoteFigures.AddFiend(m.Id, made.Fiend, out why) : RemoteFigures.Add(m.Id, made.Model, out why);
            if (f == null) return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(why));
            f.Name = made.Name;
            f.Color = made.Color;
            f.Visible = made.Visible;
            var handle = new Table(m.Script);
            handle.Set("pose", DynValue.NewCallback((c, b) => FigurePose(m, f, b), "pose"));
            handle.Set("set", DynValue.NewCallback((c, b) => FigureSet(m, f, b), "set"));
            handle.Set("remove", DynValue.NewCallback((c, b) => FigureRemove(m, f), "remove"));
            return ReadOnly(m, handle, FigureFn);
        }

        /// <summary><c>f:pose{ t, room, x, y, z, facing, speed, gait }</c>, as received: true, or false and why.</summary>
        private DynValue FigurePose(Mod m, RemoteFigure f, CallbackArguments a)
        {
            m.Budget.Charge(4);
            var t = FigureSpec(a, 1, "figure:pose");
            if (f.Removed) return FigureRefused(RemoteFigures.Gone);
            double room = FigureNumber(t, "figure:pose", "room", null);
            // a map id of the game is 16 bits
            if (!(room >= 0 && room <= ushort.MaxValue) || room != Math.Floor(room)) return FigureRefused("room out of range");
            var p = new RemotePose
            {
                T = FigureNumber(t, "figure:pose", "t", null),
                Room = (int)room,
                X = (float)FigureNumber(t, "figure:pose", "x", null),
                Y = (float)FigureNumber(t, "figure:pose", "y", null),
                Z = (float)FigureNumber(t, "figure:pose", "z", null),
                Facing = (float)FigureNumber(t, "figure:pose", "facing", 0),
                Speed = (float)FigureNumber(t, "figure:pose", "speed", 0),
                Gait = (float)FigureNumber(t, "figure:pose", "gait", -1),
            };
            return f.Playout.Push(p, RemoteFigures.NowMs, out string why) ? DynValue.True : FigureRefused(why);
        }

        /// <summary><c>f:set{ name, color, model, visible }</c>: only what is given changes; a refusal changes nothing.</summary>
        private DynValue FigureSet(Mod m, RemoteFigure f, CallbackArguments a)
        {
            m.Budget.Charge(4);
            var t = FigureSpec(a, 1, "figure:set");
            if (f.Removed) return FigureRefused(RemoteFigures.Gone);
            return ApplyFigure(m, f, t, "figure:set", false, out string why) ? DynValue.True : FigureRefused(why);
        }

        private static DynValue FigureRemove(Mod m, RemoteFigure f)
        {
            m.Budget.Charge(2);
            if (f.Removed) return FigureRefused(RemoteFigures.Gone);
            RemoteFigures.Remove(f);
            return DynValue.True;
        }

        private static bool ApplyFigure(Mod m, RemoteFigure f, Table t, string fn, bool create, out string why)
        {
            why = "";
            int model = f.Model, fiend = f.Fiend;
            var v = t.Get("model");
            // API 68 (lane mp-fiends-host): a monster's number instead of a party member's
            if (m.Manifest.Api >= 68 && !t.Get("fiend").IsNil())
            {
                if (!v.IsNil()) throw new ScriptRuntimeException($"{fn}: give 'model' or 'fiend', not both");
                double n = FigureNumber(t, fn, "fiend", null);
                if (!create && fiend == 0) { why = "this figure is a party member"; return false; }
                if (!(n >= 1 && n <= RemoteFigures.MaxFiend) || n != Math.Floor(n)) { why = RemoteFigures.NoFiend; return false; }
                fiend = (int)n;
            }
            else if (create || !v.IsNil())
            {
                if (fiend != 0) { why = "this figure is a fiend"; return false; }
                double n = FigureNumber(t, fn, "model", null);
                model = n >= 1 && n <= ushort.MaxValue && n == Math.Floor(n) ? (int)n : 0;
                // API 71 (lane B618): the people of the story; a mod below it is told that there is none, as before
                if (!RemoteFigures.Supported(model) || model > WalkModel.PartyMembers && m.Manifest.Api < 71) { why = RemoteFigures.NoModel; return false; }
            }
            var color = f.Color;
            if (!t.Get("color").IsNil())
            {
                double n = FigureNumber(t, fn, "color", null);
                if (!(n >= 0 && n <= uint.MaxValue) || n != Math.Floor(n)) { why = "color must be 0xRRGGBBAA"; return false; }
                uint c = (uint)n;
                color = new Color32((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c);
            }
            string name = f.Name;
            var nameValue = t.Get("name");
            if (!nameValue.IsNil())
            {
                if (nameValue.Type != DataType.String) throw new ScriptRuntimeException($"{fn}: 'name' must be a string");
                name = RemoteFigures.CutName(nameValue.String);
            }
            bool visible = f.Visible;
            var seen = t.Get("visible");
            if (!seen.IsNil())
            {
                if (seen.Type != DataType.Boolean) throw new ScriptRuntimeException($"{fn}: 'visible' must be true or false");
                visible = seen.Boolean;
            }
            f.Model = model;
            f.Fiend = fiend;
            f.Color = color;
            f.Name = name;
            f.Visible = visible;
            return true;
        }

        private static Table FigureSpec(CallbackArguments a, int at, string fn)
        {
            if (a.Count > at && a[at].Type == DataType.Table) return Behind(a[at].Table);
            throw new ScriptRuntimeException(at == 0 ? $"{fn}: a table is expected: {fn}{{ model = 1 }}"
                : $"{fn}: a table is expected, and the call is made with a colon: f:{fn.Substring(7)}{{ ... }}");
        }

        /// <summary>A number of the table; text or nothing where one is needed throws (a NaN goes on, to be refused).</summary>
        private static double FigureNumber(Table t, string fn, string key, double? fallback)
        {
            var v = t.Get(key);
            if (v.Type == DataType.Number) return v.Number;
            if (v.IsNil() && fallback is double d) return d;
            throw new ScriptRuntimeException($"{fn}: '{key}' must be a number");
        }
    }
}
