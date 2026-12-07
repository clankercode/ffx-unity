// FFXU (lane B138, kernel-text-editor): mod API version 4: ffxu.data.kernel (read a kernel table
// record as the game sees it, the editor mod included) and ffxu.data.message (read one line of a
// message table: scene, battle, menu, macro dictionary or kernel text).
using System;
using MoonSharp.Interpreter;
using Newtonsoft.Json.Linq;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        /// <summary>The steps one <c>ffxu.data.kernel</c> or <c>ffxu.data.message</c> read costs: each parses a table
        /// natively (well under a millisecond once the archive is open), so a loop of reads uses up the budget.</summary>
        public const long KernelReadSteps = 2048;

        /// <summary>Adds API 4's reads to an API 4+ mod's <c>ffxu.data</c> (built by <see cref="Api3"/>).</summary>
        private void Api4(Mod m, Table data)
        {
            data.Set("kernel", DynValue.NewCallback((c, a) => DataKernel(m, a), "kernel"));
            data.Set("message", DynValue.NewCallback((c, a) => DataMessage(m, a), "message"));
        }

        /// <summary><c>ffxu.data.kernel(table, id)</c>: a read-only table of the record's fields (numbers and text, named as
        /// in the Kernel tables window and <c>ffx_kernel</c>'s schema), or <c>nil, reason</c>.</summary>
        private DynValue DataKernel(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(KernelReadSteps);
            string table = a.AsType(0, "kernel", DataType.String).String;
            double raw = a.AsType(1, "kernel", DataType.Number).Number;
            if (table.Length == 0 || table.Length > 32 || !IsPlainName(table))
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString("table must be a kernel table name such as 'item'"));
            if (double.IsNaN(raw) || raw < 0 || raw > 0xffff || raw != Math.Floor(raw))
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString("record id must be a whole number 0..65535"));
            string json = _services.ReadKernelJson(table, (int)raw, out string error);
            if (string.IsNullOrEmpty(json))
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(error ?? $"{table} record {(int)raw} is not available"));
            try
            {
                var root = JObject.Parse(json);
                var t = new Table(m.Script);
                foreach (var p in root.Properties())
                {
                    switch (p.Value.Type)
                    {
                        case JTokenType.String: t.Set(p.Name, DynValue.NewString(Clip(p.Value.Value<string>() ?? "", MaxStringLength))); break;
                        case JTokenType.Integer:
                        case JTokenType.Float: t.Set(p.Name, DynValue.NewNumber(p.Value.Value<double>())); break;
                        case JTokenType.Boolean: t.Set(p.Name, DynValue.NewBoolean(p.Value.Value<bool>())); break;
                    }
                }
                return ReadOnly(m, t, "kernel record");
            }
            catch (Exception e)
            {
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(e.Message));
            }
        }

        /// <summary><c>ffxu.data.message(document, key)</c>: one line's text in the player's language with its control
        /// codes as tags (<c>{01}</c>, <c>{c:x}</c> …), or <c>nil, reason</c>. <c>document</c> is a Text window id
        /// (<c>scene:bsil0000</c>, <c>battle:bika00_10</c>, <c>menu:menumain</c>, <c>macro:macrodic</c>,
        /// <c>kernel:btl_txt</c>); <c>key</c> the line's key (a number for messages).</summary>
        private DynValue DataMessage(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(KernelReadSteps);
            string doc = a.AsType(0, "message", DataType.String).String;
            var keyArg = a[1];
            string key;
            if (keyArg.Type == DataType.Number)
            {
                double n = keyArg.Number;
                if (double.IsNaN(n) || double.IsInfinity(n) || n < 0 || n > 0xffff_ffff || n != Math.Floor(n))
                    return DynValue.NewTuple(DynValue.Nil, DynValue.NewString("key must be a whole number or line key such as 12 or '3.0'"));
                key = ((long)n).ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            else if (keyArg.Type == DataType.String)
                key = keyArg.String;
            else
                key = "";
            if (doc.Length == 0 || doc.Length > 64 || doc.IndexOf(':') <= 0 || !IsPlainName(doc.Replace(":", "")))
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString("document must be an id such as 'scene:bsil0000'"));
            if (key.Length == 0 || key.Length > 16 || !IsPlainName(key.Replace(".", "")))
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString("key must be a line key such as 12 or '3.0'"));
            string text = _services.ReadMessage(doc, key, out string error);
            if (text == null)
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(error ?? $"{doc} has no line {key}"));
            return DynValue.NewString(Clip(text, MaxStringLength));
        }

        private static bool IsPlainName(string s)
        {
            foreach (char c in s)
                if (!(c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '_')) return false;
            return true;
        }
    }
}
