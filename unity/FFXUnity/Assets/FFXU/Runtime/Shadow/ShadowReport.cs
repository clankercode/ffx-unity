// FFXU (lane C1, shadow-harness): the shadow run's report. Plain C# (no UnityEngine), so the comparison and the
// report are tested in EditMode with synthetic values.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace FFXU.Shadow
{
    /// <summary>Where a comparison was made: the core update whose snapshot it read, the checkpoint and the resource.</summary>
    public readonly struct ShadowSample
    {
        public readonly uint Update;
        public readonly string Checkpoint;
        /// <summary>What was compared: a developer save, an event script, a formation file, a message table entry.</summary>
        public readonly string Resource;
        public ShadowSample(uint update, string checkpoint, string resource)
        {
            Update = update;
            Checkpoint = checkpoint;
            Resource = resource;
        }
    }

    /// <summary>
    /// Counts of one shadow run: comparisons, matches, mismatches, missing samples (the native side had no answer at
    /// that phase) and fields neither side has; the first mismatch and the first missing sample of each field, with
    /// the update, checkpoint, resource key and both values, enough to replay; and each checkpoint's cost. A field is
    /// <c>checkpoint.path</c> (<c>saveLoad.party[3].hp</c>); a mismatch never changes the game.
    /// </summary>
    public sealed class ShadowReport
    {
        public sealed class Event
        {
            public uint Update;
            public string Checkpoint = "", Resource = "", Field = "", CSharp = "", Native = "", Reason = "";
        }

        public sealed class FieldStats
        {
            public int Checks, Matches, Mismatches, Missing;
            public Event? FirstMismatch, FirstMissing;
        }

        public sealed class CheckpointStats
        {
            public int Runs, Checks, Matches, Mismatches, Missing, Unsupported;
            /// <summary>Calls that compared something (a load), and their time.</summary>
            public int ActiveCalls;
            public double ActiveMs, ActiveMaxMs;
            /// <summary>Calls that only looked for their trigger (every other update), and their time.</summary>
            public int IdleCalls;
            public double IdleMs, IdleMaxMs;
        }

        private readonly SortedDictionary<string, FieldStats> _fields = new(StringComparer.Ordinal);
        private readonly SortedDictionary<string, CheckpointStats> _checkpoints = new(StringComparer.Ordinal);
        private readonly SortedDictionary<string, (string Reason, int Count)> _unsupported = new(StringComparer.Ordinal);
        private readonly List<string> _notes = new();

        /// <summary>The command-line arguments that replay the run (a developer save, a battle), set by the driver.</summary>
        public string Replay { get; set; } = "";
        /// <summary>Free-form facts about the run (native version, language, lockstep).</summary>
        public SortedDictionary<string, string> Run { get; } = new(StringComparer.Ordinal);
        public int Checks { get; private set; }
        public int Matches { get; private set; }
        public int Mismatches { get; private set; }
        public int Missing { get; private set; }
        public int Unsupported { get; private set; }
        /// <summary>Core updates the harness never saw (the player drew fewer frames than the core ran updates).</summary>
        public long SkippedUpdates { get; set; }
        public long UpdatesSeen { get; set; }
        public IReadOnlyDictionary<string, FieldStats> Fields => _fields;
        public IReadOnlyDictionary<string, CheckpointStats> Checkpoints => _checkpoints;

        /// <summary>Compares two values exactly, as their invariant text (byte arrays as hex). Returns whether they match.</summary>
        /// <param name="path">The exact place (<c>party[3].hp</c>) when <paramref name="field"/> names a kind of field
        /// (<c>party.hp</c>); the first mismatch keeps it.</param>
        public bool Compare<T>(in ShadowSample at, string field, T csharp, T native, string? path = null) =>
            Record(at, field, path, Text(csharp), Text(native));

        /// <summary>Compares two numbers with a tolerance: a match when <c>native - csharp</c> is in [<paramref name="below"/>,
        /// <paramref name="above"/>]. The rule is part of the field's documentation (docs/shadow.md).</summary>
        public bool CompareWithin(in ShadowSample at, string field, long csharp, long native, long below, long above,
            string? path = null)
        {
            long d = native - csharp;
            bool same = d >= below && d <= above;
            return Record(at, field, path, Text(csharp), Text(native), same);
        }

        private bool Record(in ShadowSample at, string field, string? path, string csharp, string native) =>
            Record(at, field, path, csharp, native, string.Equals(csharp, native, StringComparison.Ordinal));

        private bool Record(in ShadowSample at, string field, string? path, string csharp, string native, bool same)
        {
            var f = FieldOf(at.Checkpoint, field);
            var c = CheckpointOf(at.Checkpoint);
            f.Checks++; c.Checks++; Checks++;
            if (same) { f.Matches++; c.Matches++; Matches++; return true; }
            f.Mismatches++; c.Mismatches++; Mismatches++;
            f.FirstMismatch ??= new Event
            {
                Update = at.Update, Checkpoint = at.Checkpoint, Resource = at.Resource,
                Field = Key(at.Checkpoint, path ?? field), CSharp = csharp, Native = native,
            };
            return false;
        }

        /// <summary>A sample the native side could not give at this phase (an export missing, a script not loaded yet).</summary>
        public void MissingSample(in ShadowSample at, string field, string reason, string? path = null)
        {
            var f = FieldOf(at.Checkpoint, field);
            var c = CheckpointOf(at.Checkpoint);
            f.Missing++; c.Missing++; Missing++;
            f.FirstMissing ??= new Event
            {
                Update = at.Update, Checkpoint = at.Checkpoint, Resource = at.Resource,
                Field = Key(at.Checkpoint, path ?? field), Reason = reason,
            };
        }

        /// <summary>A field one side has and the other doesn't at this phase: counted, never compared.</summary>
        public void NotComparable(string checkpoint, string field, string reason)
        {
            string key = Key(checkpoint, field);
            CheckpointOf(checkpoint).Unsupported++;
            Unsupported++;
            _unsupported[key] = _unsupported.TryGetValue(key, out var u) ? (u.Reason, u.Count + 1) : (reason, 1);
        }

        /// <summary>A checkpoint ran (its trigger fired and it compared what it could).</summary>
        public void Ran(string checkpoint) => CheckpointOf(checkpoint).Runs++;

        /// <summary>One call of a checkpoint and its time; <paramref name="active"/> when it compared something.</summary>
        public void Cost(string checkpoint, bool active, double ms)
        {
            var c = CheckpointOf(checkpoint);
            if (active)
            {
                c.ActiveCalls++; c.ActiveMs += ms; c.ActiveMaxMs = Math.Max(c.ActiveMaxMs, ms);
            }
            else
            {
                c.IdleCalls++; c.IdleMs += ms; c.IdleMaxMs = Math.Max(c.IdleMaxMs, ms);
            }
        }

        public void Note(string text) => _notes.Add(text);

        /// <summary>The log's one line: <c>ffx shadow: N checks, M match, ...</c>.</summary>
        public string SummaryLine(string? path = null)
        {
            var s = string.Format(CultureInfo.InvariantCulture,
                "ffx shadow: {0} checks, {1} match, {2} mismatch, {3} missing, {4} unsupported", Checks, Matches, Mismatches,
                Missing, Unsupported);
            var runs = new StringBuilder();
            foreach (var kv in _checkpoints)
                if (kv.Value.Runs > 0) runs.Append(runs.Length == 0 ? "" : ", ").Append(kv.Key).Append(' ').Append(kv.Value.Runs);
            if (runs.Length > 0) s += " (runs: " + runs + ")";
            if (path != null) s += "; report " + path;
            return s;
        }

        public string ToJson()
        {
            var j = new Json();
            j.Open('{');
            j.Key("replay").Str(Replay);
            j.Key("run").Open('{');
            foreach (var kv in Run) j.Key(kv.Key).Str(kv.Value);
            j.Close('}');
            j.Key("summary").Open('{');
            j.Key("checks").Num(Checks).Key("match").Num(Matches).Key("mismatch").Num(Mismatches)
                .Key("missing").Num(Missing).Key("unsupported").Num(Unsupported)
                .Key("updatesSeen").Num(UpdatesSeen).Key("skippedUpdates").Num(SkippedUpdates);
            j.Close('}');
            j.Key("checkpoints").Open('{');
            foreach (var kv in _checkpoints)
            {
                var c = kv.Value;
                j.Key(kv.Key).Open('{');
                j.Key("runs").Num(c.Runs).Key("checks").Num(c.Checks).Key("match").Num(c.Matches)
                    .Key("mismatch").Num(c.Mismatches).Key("missing").Num(c.Missing).Key("unsupported").Num(c.Unsupported);
                j.Key("cost").Open('{');
                j.Key("activeCalls").Num(c.ActiveCalls).Key("activeMs").Real(c.ActiveMs).Key("activeMaxMs").Real(c.ActiveMaxMs)
                    .Key("idleCalls").Num(c.IdleCalls).Key("idleMs").Real(c.IdleMs).Key("idleMaxMs").Real(c.IdleMaxMs);
                j.Close('}');
                j.Close('}');
            }
            j.Close('}');
            j.Key("fields").Open('{');
            foreach (var kv in _fields)
            {
                var f = kv.Value;
                j.Key(kv.Key).Open('{');
                j.Key("checks").Num(f.Checks).Key("match").Num(f.Matches).Key("mismatch").Num(f.Mismatches).Key("missing").Num(f.Missing);
                if (f.FirstMismatch != null) { j.Key("firstMismatch"); WriteEvent(j, f.FirstMismatch); }
                if (f.FirstMissing != null) { j.Key("firstMissing"); WriteEvent(j, f.FirstMissing); }
                j.Close('}');
            }
            j.Close('}');
            j.Key("unsupported").Open('{');
            foreach (var kv in _unsupported) j.Key(kv.Key).Open('{').Key("count").Num(kv.Value.Count).Key("reason").Str(kv.Value.Reason).Close('}');
            j.Close('}');
            j.Key("notes").Open('[');
            foreach (var n in _notes) j.Str(n);
            j.Close(']');
            j.Close('}');
            return j.ToString();
        }

        private void WriteEvent(Json j, Event e)
        {
            j.Open('{');
            j.Key("update").Num(e.Update).Key("checkpoint").Str(e.Checkpoint).Key("resource").Str(e.Resource).Key("field").Str(e.Field);
            if (e.Reason.Length > 0) j.Key("reason").Str(e.Reason);
            else j.Key("csharp").Str(e.CSharp).Key("native").Str(e.Native);
            j.Key("replay").Str(Replay);
            j.Close('}');
        }

        private FieldStats FieldOf(string checkpoint, string field)
        {
            string key = Key(checkpoint, field);
            if (!_fields.TryGetValue(key, out var f)) _fields[key] = f = new FieldStats();
            return f;
        }

        private CheckpointStats CheckpointOf(string checkpoint)
        {
            if (!_checkpoints.TryGetValue(checkpoint, out var c)) _checkpoints[checkpoint] = c = new CheckpointStats();
            return c;
        }

        private static string Key(string checkpoint, string field) => checkpoint + "." + field;

        /// <summary>A value's text for an exact comparison: numbers invariant, bytes as hex, null as "null".</summary>
        public static string Text<T>(T value) => value switch
        {
            null => "null",
            string s => s,
            byte[] b => Hex(b),
            bool v => v ? "true" : "false",
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "",
        };

        public static string Hex(ReadOnlySpan<byte> bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (byte b in bytes) sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        /// <summary>A minimal JSON writer (no dependency; the report is small).</summary>
        private sealed class Json
        {
            private readonly StringBuilder _sb = new();
            private bool _first = true;
            public Json Open(char c) { Sep(); _sb.Append(c); _first = true; return this; }
            public Json Close(char c) { _sb.Append(c); _first = false; return this; }
            public Json Key(string k) { Sep(); Quote(k); _sb.Append(':'); _first = true; return this; }
            public Json Str(string v) { Sep(); Quote(v); _first = false; return this; }
            public Json Num(long v) { Sep(); _sb.Append(v.ToString(CultureInfo.InvariantCulture)); _first = false; return this; }
            public Json Real(double v) { Sep(); _sb.Append(v.ToString("0.###", CultureInfo.InvariantCulture)); _first = false; return this; }
            private void Sep() { if (!_first) _sb.Append(','); _first = false; }
            private void Quote(string s)
            {
                _sb.Append('"');
                foreach (char ch in s)
                {
                    switch (ch)
                    {
                        case '"': _sb.Append("\\\""); break;
                        case '\\': _sb.Append("\\\\"); break;
                        case '\n': _sb.Append("\\n"); break;
                        case '\r': _sb.Append("\\r"); break;
                        case '\t': _sb.Append("\\t"); break;
                        default:
                            if (ch < 0x20) _sb.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                            else _sb.Append(ch);
                            break;
                    }
                }
                _sb.Append('"');
            }
            public override string ToString() => _sb.ToString();
        }
    }
}
