// FFXU (lane B530, lua-eval): a throwaway Lua environment for agents (docs/dev-tools.md, "Lua eval").
// Not a mod: no folder, no Mods page row, no store, no toasts; nothing is kept after the reply
// except an explicitly named session table. Built by ModHost.Eval.cs from the same sandbox a
// mod gets, at the current API version, without taking a new API number.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    /// <summary>The release gate (lane B310's rule, as --battle-win): eval needs a development build and the flag.</summary>
    public static class LuaEvalGate
    {
        public static bool Enabled(bool isDev, bool flag) => isDev && flag;
        public static string Refusal(bool isDev, bool flag) =>
            !isDev ? "lua-eval is for development builds only" :
            !flag ? "lua-eval needs --lua-eval" : "";
    }

    /// <summary>One eval call's answer, before it becomes the reply JSON.</summary>
    public sealed class EvalResult
    {
        public bool Ok;
        public string ValueJson = "null";
        public string Error = "";
        public string Traceback = "";
        public readonly List<string> Log = new List<string>();
        public int Frames;
        public double Ms;
    }

    /// <summary>
    /// The game's memory from eval, through the one native read path (FFXU's host arena, see
    /// native eval_read/eval_write): typed little-endian reads here, the delegating read/write
    /// there. A write is refused unless the session is inside a frame-boundary slice
    /// (<see cref="AtBoundary"/>), which the live server sets only while resuming on the main
    /// thread; the native write itself also runs on the game thread at its frame boundary.
    /// </summary>
    public sealed class EvalMemory
    {
        /// <summary>Reads up to <paramref name="length"/> bytes at <paramref name="address"/> (fewer at a bad address).</summary>
        public delegate byte[] ReadFn(uint address, int length);
        /// <summary>Writes <paramref name="data"/> at <paramref name="address"/> on the game thread.</summary>
        public delegate void WriteFn(uint address, byte[] data);

        private readonly ReadFn _read;
        private readonly WriteFn _write;
        /// <summary>True only while an eval slice runs at a frame boundary.</summary>
        public bool AtBoundary { get; internal set; }

        public EvalMemory(ReadFn read, WriteFn write = null) { _read = read; _write = write; }

        public byte[] ReadBytes(uint address, int length)
        {
            if (length < 0 || length > 4096) throw new ScriptRuntimeException("ffxu.dev: length must be 0..4096");
            if (_read == null) throw new ScriptRuntimeException("ffxu.dev: game memory is not available");
            var got = _read(address, length) ?? Array.Empty<byte>();
            if (got.Length == length) return got;
            var padded = new byte[length];
            Array.Copy(got, padded, Math.Min(got.Length, length));
            return padded;
        }

        public void WriteBytes(uint address, byte[] data)
        {
            if (!AtBoundary)
                throw new ScriptRuntimeException("ffxu.dev: writes are only allowed at a frame boundary (inside the eval call)");
            if (_write == null) throw new ScriptRuntimeException("ffxu.dev: game memory writes are not available");
            _write(address, data);
        }

        public ScriptRuntimeException Refused(string what) =>
            new ScriptRuntimeException("ffxu.dev: " + what + " refused outside a frame boundary");

        public byte U8(uint a) => ReadBytes(a, 1)[0];
        public ushort U16(uint a) { var b = ReadBytes(a, 2); return (ushort)(b[0] | b[1] << 8); }
        public uint U32(uint a) { var b = ReadBytes(a, 4); return (uint)(b[0] | b[1] << 8 | b[2] << 16 | b[3] << 24); }
        public int I32(uint a) => unchecked((int)U32(a));
        public float F32(uint a) => BitConverter.ToSingle(ReadBytes(a, 4), 0);
        public void WriteU8(uint a, byte v) => WriteBytes(a, new[] { v });
        public void WriteU16(uint a, ushort v) => WriteBytes(a, new[] { (byte)v, (byte)(v >> 8) });
        public void WriteU32(uint a, uint v) => WriteBytes(a, new[] { (byte)v, (byte)(v >> 8), (byte)(v >> 16), (byte)(v >> 24) });
        public void WriteI32(uint a, int v) => WriteU32(a, unchecked((uint)v));
        public void WriteF32(uint a, float v) => WriteBytes(a, BitConverter.GetBytes(v));

        /// <summary>A hex dump: 16 bytes a line, capped at 256 bytes.</summary>
        public static string Dump(uint address, byte[] bytes)
        {
            var sb = new StringBuilder();
            int n = Math.Min(bytes.Length, 256);
            for (int i = 0; i < n; i += 16)
            {
                sb.Append(address.ToString("X8", CultureInfo.InvariantCulture)).Append("  ");
                for (int k = 0; k < 16; k++)
                {
                    if (i + k < n) sb.Append(bytes[i + k].ToString("x2", CultureInfo.InvariantCulture)).Append(' ');
                    else sb.Append("   ");
                }
                sb.Append(" |");
                for (int k = 0; k < 16 && i + k < n; k++)
                {
                    byte b = bytes[i + k];
                    sb.Append(b >= 32 && b < 127 ? (char)b : '.');
                }
                sb.Append("|\n");
                address += 16;
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// Lua values to JSON-safe objects and text: depth, entries-per-table and total-node caps,
    /// cycles marked, read-only wrappers unwrapped to the table they read through.
    /// </summary>
    public static class EvalJson
    {
        public const int MaxDepth = 6, MaxEntries = 64, MaxNodes = 512, MaxString = 4096;

        public static string ToJson(DynValue value, Script script = null)
        {
            var sb = new StringBuilder();
            Write(value, sb, 0, new HashSet<Table>(), new int[1]);
            return sb.ToString();
        }

        /// <summary>The reply object <c>tools/lua.sh</c> prints for a finished call.</summary>
        public static string WrapValue(string valueJson, IReadOnlyList<string> log, int frames, double ms) =>
            "{\"ok\":true,\"value\":" + valueJson + ",\"log\":" + ArrayJson(log) +
            ",\"frames\":" + frames.ToString(CultureInfo.InvariantCulture) +
            ",\"ms\":" + ms.ToString("0.###", CultureInfo.InvariantCulture) + "}";

        public static string WrapError(string error, string traceback, IReadOnlyList<string> log, int frames, double ms) =>
            "{\"ok\":false,\"error\":" + StringJson(error ?? "") + ",\"traceback\":" + StringJson(traceback ?? "") +
            ",\"log\":" + ArrayJson(log) +
            ",\"frames\":" + frames.ToString(CultureInfo.InvariantCulture) +
            ",\"ms\":" + ms.ToString("0.###", CultureInfo.InvariantCulture) + "}";

        private static string ArrayJson(IReadOnlyList<string> lines)
        {
            var sb = new StringBuilder("[");
            if (lines != null)
                for (int i = 0; i < lines.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(StringJson(lines[i] ?? ""));
                }
            return sb.Append(']').ToString();
        }

        /// <summary>A plain-data copy (for a named session table): scalars, lists and string-keyed maps only.</summary>
        public static object ToObject(DynValue value) =>
            ToObject(value, 0, new HashSet<Table>(), MaxDepth);

        private static object ToObject(DynValue v, int depth, HashSet<Table> seen, int maxDepth)
        {
            switch (v.Type)
            {
                case DataType.Nil: return null;
                case DataType.Boolean: return v.Boolean;
                case DataType.Number: return v.Number;
                case DataType.String: return v.String;
                case DataType.Table:
                    var t = Unwrap(v.Table);
                    if (t == null || depth >= maxDepth || !seen.Add(t)) return null;
                    bool isArray = true;
                    int len = t.Length;
                    var map = new Dictionary<string, object>(StringComparer.Ordinal);
                    var list = new List<object>();
                    int count = 0;
                    foreach (var pair in t.Pairs)
                    {
                        if (++count > MaxEntries) break;
                        var sub = ToObject(pair.Value, depth + 1, seen, maxDepth);
                        if (pair.Key.Type == DataType.Number && pair.Key.Number == Math.Floor(pair.Key.Number)
                            && pair.Key.Number >= 1 && pair.Key.Number <= len)
                            list.Add(sub);
                        else
                        {
                            isArray = false;
                            map[KeyString(pair.Key)] = sub;
                        }
                    }
                    seen.Remove(t);
                    if (isArray)
                    {
                        // keep index order: rebuild from 1..len
                        var ordered = new List<object>();
                        for (int i = 1; i <= len && i <= MaxEntries; i++)
                            ordered.Add(ToObject(t.Get(i), depth + 1, seen, maxDepth));
                        return ordered;
                    }
                    return map;
                default: return null;
            }
        }

        // Direct writer (no tree): the caps and the cycle set are the running state.
        private static void Write(DynValue v, StringBuilder sb, int depth, HashSet<Table> seen, int[] nodes)
        {
            if (++nodes[0] > MaxNodes) { sb.Append("\"<truncated>\""); return; }
            switch (v.Type)
            {
                case DataType.Nil: sb.Append("null"); return;
                case DataType.Boolean: sb.Append(v.Boolean ? "true" : "false"); return;
                case DataType.Number: sb.Append(NumberJson(v.Number)); return;
                case DataType.String: sb.Append(StringJson(truncate(v.String))); return;
                case DataType.Tuple:
                    sb.Append('[');
                    var items = v.Tuple;
                    for (int i = 0; i < items.Length; i++)
                    {
                        if (i > 0) sb.Append(',');
                        Write(items[i], sb, depth, seen, nodes);
                    }
                    sb.Append(']');
                    return;
                case DataType.Table:
                    WriteTable(v.Table, sb, depth, seen, nodes);
                    return;
                case DataType.Function:
                case DataType.ClrFunction: sb.Append("\"<function>\""); return;
                case DataType.Thread: sb.Append("\"<thread>\""); return;
                case DataType.UserData: sb.Append("\"<userdata>\""); return;
                default: sb.Append('"').Append(v.Type.ToLuaTypeString()).Append('"'); return;
            }
        }

        private static void WriteTable(Table raw, StringBuilder sb, int depth, HashSet<Table> seen, int[] nodes)
        {
            var t = Unwrap(raw);
            if (t == null) { sb.Append("null"); return; }
            if (depth >= MaxDepth) { sb.Append("\"<max-depth>\""); return; }
            if (!seen.Add(t)) { sb.Append("\"<cycle>\""); return; }
            try
            {
                int len = t.Length;
                bool array = len > 0;
                if (array)
                    foreach (var pair in t.Pairs)
                        if (pair.Key.Type != DataType.Number || pair.Key.Number != Math.Floor(pair.Key.Number)
                            || pair.Key.Number < 1 || pair.Key.Number > len) { array = false; break; }
                sb.Append(array ? '[' : '{');
                int emitted = 0;
                if (array)
                {
                    for (int i = 1; i <= len; i++)
                    {
                        if (emitted > 0) sb.Append(',');
                        if (emitted >= MaxEntries) { sb.Append("\"<truncated>\""); break; }
                        Write(t.Get(i), sb, depth + 1, seen, nodes);
                        emitted++;
                    }
                }
                else
                {
                    foreach (var pair in t.Pairs)
                    {
                        if (emitted >= MaxEntries)
                        {
                            if (emitted > 0) sb.Append(',');
                            sb.Append("\"<truncated>\":true");
                            break;
                        }
                        if (emitted > 0) sb.Append(',');
                        sb.Append(StringJson(KeyString(pair.Key))).Append(':');
                        Write(pair.Value, sb, depth + 1, seen, nodes);
                        emitted++;
                    }
                }
                sb.Append(array ? ']' : '}');
            }
            finally { seen.Remove(t); }
        }

        /// <summary>The table a read-only wrapper reads through (its <c>__index</c>), or the table itself.</summary>
        public static Table Unwrap(Table t)
        {
            if (t == null) return null;
            var meta = t.MetaTable;
            if (meta != null && meta.RawGet("__metatable") != null && meta.RawGet("__index") is { Type: DataType.Table } idx)
                return idx.Table;
            return t;
        }

        private static string KeyString(DynValue key)
        {
            switch (key.Type)
            {
                case DataType.String: return key.String ?? "";
                case DataType.Number: return NumberJson(key.Number);
                case DataType.Boolean: return key.Boolean ? "true" : "false";
                default: return "<" + key.Type.ToLuaTypeString() + ">";
            }
        }

        private static string truncate(string s) =>
            s != null && s.Length > MaxString ? s.Substring(0, MaxString) + "...(truncated)" : s ?? "";

        public static string NumberJson(double d)
        {
            if (double.IsNaN(d) || double.IsInfinity(d)) return "null";
            if (d == Math.Floor(d) && Math.Abs(d) < 9e15)
                return ((long)d).ToString(CultureInfo.InvariantCulture);
            return d.ToString("R", CultureInfo.InvariantCulture);
        }

        public static string StringJson(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s ?? "")
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 32) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }
    }
}
