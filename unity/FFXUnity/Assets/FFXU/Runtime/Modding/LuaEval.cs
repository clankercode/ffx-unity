// FFXU (lane B530, lua-eval): a throwaway Lua environment for agents (docs/dev-tools.md, "Lua eval").
// Not a mod: no folder, no Mods page row, no store, no toasts; nothing is kept after the reply
// except an explicitly named session table. Built by ModHost.Eval.cs from the same sandbox a
// mod gets, at the current API version, without taking a new API number.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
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
        /// <summary>
        /// Lane B545: how far past its budget, in milliseconds, a slice ran before the budget check stopped it: 0 when
        /// no slice was stopped. The reply's <c>over_ms</c>. (<see cref="Ms"/> is the whole call: the sandbox built
        /// around the script and dropped again are outside the budget.)
        /// </summary>
        public double OverMs;
        /// <summary>Lane B545: the wall time of the script's own slices (waits between them not counted), for the tests.</summary>
        public double SliceMs;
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
        /// <summary>
        /// Reads exactly <paramref name="length"/> bytes at <paramref name="address"/>; a bad address is
        /// refused (an exception) or comes back short (fewer bytes), never zeros: the caller turns a short
        /// answer into an error too.
        /// </summary>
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
            // Whole or refused, whatever the read came back with: bytes that were not read are never zeros.
            if (got.Length < length)
                throw new ScriptRuntimeException("ffxu.dev: the memory read came back short (" + got.Length + " of " + length + " bytes)");
            if (got.Length > length) { var exact = new byte[length]; Array.Copy(got, exact, length); return exact; }
            return got;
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
        /// <summary>Values at most in one named session's copy (it is kept for later calls, so it stays small data).</summary>
        public const int MaxSessionNodes = 2048;

        public static string ToJson(DynValue value, Script script = null)
        {
            var sb = new StringBuilder();
            Write(value, sb, 0, new HashSet<Table>(), new int[1]);
            return sb.ToString();
        }

        /// <summary>The reply object <c>tools/lua.sh</c> prints for a finished call.</summary>
        public static string WrapValue(string valueJson, IReadOnlyList<string> log, int frames, double ms, double overMs = 0) =>
            "{\"ok\":true,\"value\":" + valueJson + ",\"log\":" + ArrayJson(log) +
            ",\"frames\":" + frames.ToString(CultureInfo.InvariantCulture) +
            ",\"ms\":" + ms.ToString("0.###", CultureInfo.InvariantCulture) + OverJson(overMs) + "}";

        public static string WrapError(string error, string traceback, IReadOnlyList<string> log, int frames, double ms, double overMs = 0) =>
            "{\"ok\":false,\"error\":" + StringJson(error ?? "") + ",\"traceback\":" + StringJson(traceback ?? "") +
            ",\"log\":" + ArrayJson(log) +
            ",\"frames\":" + frames.ToString(CultureInfo.InvariantCulture) +
            ",\"ms\":" + ms.ToString("0.###", CultureInfo.InvariantCulture) + OverJson(overMs) + "}";

        /// <summary>Lane B545: <c>over_ms</c>, how far past its budget a slice ran before the budget check stopped it.</summary>
        private static string OverJson(double overMs) =>
            ",\"over_ms\":" + (overMs > 0 ? overMs : 0).ToString("0.###", CultureInfo.InvariantCulture);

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

        /// <summary>
        /// A plain-data copy (for a named session table): scalars, lists and string-keyed maps
        /// only. It holds at most <see cref="MaxSessionNodes"/> values, tables and entries counted.
        /// </summary>
        public static object ToObject(DynValue value)
        {
            int left = MaxSessionNodes;
            return ToObject(value, 0, new HashSet<Table>(), MaxDepth, ref left);
        }

        // The cap is the point: the copy is made after the chunk's last slice, outside its
        // budget, so a wide tree built inside the budget must not be walked whole. Every value
        // of the copy spends one unit before it exists (a table, or the slot an entry fills), so
        // the copy cannot outgrow the cap whatever the table holds.
        private static object ToObject(DynValue v, int depth, HashSet<Table> seen, int maxDepth, ref int left)
        {
            if (left <= 0) return null;
            switch (v.Type)
            {
                case DataType.Boolean: left--; return v.Boolean;
                case DataType.Number: left--; return v.Number;
                case DataType.String: left--; return truncate(v.String); // as long as a reply's strings, no longer
                case DataType.Table:
                    var t = Unwrap(v.Table);
                    if (t == null || depth >= maxDepth || !seen.Add(t)) return null;
                    left--;
                    try
                    {
                        // A list only when the keys are exactly 1..Length: read then by index, in order.
                        int len = t.Length;
                        bool isArray = len > 0;
                        int keys = 0;
                        if (isArray)
                            foreach (var pair in t.Pairs)
                                if (!IsIndex(pair.Key, len) || ++keys > len) { isArray = false; break; }
                        if (isArray)
                        {
                            var list = new List<object>();
                            for (int i = 1; i <= len && i <= MaxEntries && left > 0; i++)
                            {
                                left--;
                                list.Add(ToObject(t.Get(i), depth + 1, seen, maxDepth, ref left));
                            }
                            return list;
                        }
                        var map = new Dictionary<string, object>(StringComparer.Ordinal);
                        int lookedAt = 0;
                        foreach (var pair in t.Pairs)
                        {
                            if (map.Count >= MaxEntries || left <= 0 || ++lookedAt > 4 * MaxEntries) break;
                            string key = truncate(KeyString(pair.Key));
                            if (map.ContainsKey(key)) continue; // two long keys cut to the same text
                            left--;
                            map[key] = ToObject(pair.Value, depth + 1, seen, maxDepth, ref left);
                        }
                        return map;
                    }
                    finally { seen.Remove(t); }
                default: return null; // nil, a function, a thread, userdata: not data
            }
        }

        private static bool IsIndex(DynValue key, int len) =>
            key.Type == DataType.Number && key.Number == Math.Floor(key.Number) && key.Number >= 1 && key.Number <= len;

        // Direct writer (no tree): the caps and the cycle set are the running state.
        private static void Write(DynValue v, StringBuilder sb, int depth, HashSet<Table> seen, int[] nodes)
        {
            if (++nodes[0] > MaxNodes) { sb.Append("\"<truncated>\""); return; }
            switch (v.Type)
            {
                case DataType.Nil:
                case DataType.Void: sb.Append("null"); return; // a void (a call that returned nothing) is not the string "nil"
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

        private static string truncate(string s) => Cut(s, MaxString);

        /// <summary>A string no longer than <paramref name="max"/> characters; a longer one says it was cut.</summary>
        internal static string Cut(string s, int max) =>
            s != null && s.Length > max ? s.Substring(0, max) + "...(truncated)" : s ?? "";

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
    /// <summary>
    /// The libc calls the channel needs that .NET's file API has no exact form of: a file that
    /// is 0600 from the moment it exists (and never follows a planted symlink), and "is this a
    /// symlink?". Without libc (another desktop OS) the calls are refused and the callers fall back.
    /// </summary>
    public static class EvalChannelFiles
    {
        private const string Libc = "libc.so.6";
        private const int O_WRONLY = 0x0001, O_CREAT = 0x0040, O_EXCL = 0x0080; // Linux
        private static readonly bool _libc = Have();

        private static bool Have()
        {
            try { return NativeClose(-1) == -1; } // EBADF: the library is there
            catch (DllNotFoundException) { return false; }
            catch (EntryPointNotFoundException) { return false; }
        }

        /// <summary>Whether the libc calls are there (Linux): without them the callers fall back to .NET's file API.</summary>
        public static bool Available => _libc;

        [DllImport(Libc, EntryPoint = "readlink")]
        private static extern IntPtr NativeReadLink(string path, byte[] buffer, IntPtr size);
        [DllImport(Libc, EntryPoint = "chmod")]
        private static extern int NativeChmod(string path, uint mode);
        [DllImport(Libc, EntryPoint = "open")]
        private static extern int NativeOpen(string path, int flags, uint mode);
        [DllImport(Libc, EntryPoint = "write")]
        private static extern IntPtr NativeWrite(int fd, byte[] buffer, IntPtr count);
        [DllImport(Libc, EntryPoint = "close")]
        private static extern int NativeClose(int fd);

        /// <summary>Whether <paramref name="path"/> is a symbolic link (false when that cannot be told).</summary>
        public static bool IsSymlink(string path)
        {
            if (!_libc) return false;
            try { return NativeReadLink(path, new byte[1], (IntPtr)1).ToInt64() > 0; }
            catch (DllNotFoundException) { return false; }
        }

        public static void Chmod(string path, uint mode)
        {
            if (!_libc) return;
            try { NativeChmod(path, mode); }
            catch (DllNotFoundException) { }
        }

        /// <summary>Writes a new file, 0600 from its first byte; false when one is already there or libc is away.</summary>
        public static bool WriteNew0600(string path, byte[] bytes)
        {
            if (!_libc) return false;
            try
            {
                int fd = NativeOpen(path, O_WRONLY | O_CREAT | O_EXCL, 0x180); // 0600 from its first byte
                if (fd < 0) return false;
                int at = 0;
                while (at < bytes.Length)
                {
                    long wrote = (long)NativeWrite(fd, bytes, (IntPtr)(bytes.Length - at));
                    if (wrote <= 0) break;
                    at += (int)wrote;
                }
                NativeClose(fd);
                return at == bytes.Length;
            }
            catch (DllNotFoundException) { return false; }
        }
    }
}
