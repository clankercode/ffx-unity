// FFXU (lane C1, shadow-harness): a room's event script, parsed by C0, against the native parse and the game's memory.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Game.Atel.Script;
using FFXU.Runtime.DebugTools;

namespace FFXU.Shadow
{
    /// <summary>
    /// <c>roomScript</c>: when a room's event settles (a new map or event, no map change under way, B68's disassembly
    /// names an archive script), parses that file with C0's <see cref="ScriptFile"/> and compares its workers (count,
    /// kind, entry and label offsets, instruction count) with two native answers: B68's parse of the same file
    /// (<c>archive</c>: parser against parser) and controller 0's block in the game's memory (<c>memory</c>: what the
    /// game loaded and runs). Both are asked as <c>summary:</c> (counts, entries and labels only): the full
    /// disassembly, with every instruction's text, took 128-349 ms a room (C1's measure).
    /// </summary>
    public sealed class RoomScriptCheckpoint : IShadowCheckpoint
    {
        public const string Id = "roomScript";
        /// <summary>Updates a settled room may wait for B68 to name its script before it counts as missing.</summary>
        public const int ReadyLimit = 90;
        /// <summary>The native disassembly's prefix for counts in place of instructions.</summary>
        public const string Summary = "summary:";

        private string _done = "";
        private string _doneSource = "";
        private string _waiting = "";
        private uint _since;

        public string Name => Id;

        public bool Observe(ShadowContext c)
        {
            var w = c.Snapshot.World;
            if (w.Battle || w.MapChange || w.SceneLoading || w.MapLoading || w.Event.Length == 0) return false;
            string key = w.Map + "/" + w.Event;
            if (key == _done) return false;
            if (key != _waiting) { _waiting = key; _since = c.Update; }
            var at = new ShadowSample(c.Update, Id, "map " + key);
            if (c.Native == null)
            {
                Done(c, key, "");
                c.Report.MissingSample(at, "workers", "no native game");
                return true;
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            // summary: counts, entries and labels only (no instruction text or native names; lane C2's cost fix)
            var archive = AtelScriptData.ParseJson(c.Native.AtelDisasm(Summary));
            double nativeMs = sw.Elapsed.TotalMilliseconds;
            bool ready = archive is { Ready: true, Battle: false }
                && archive.Source.StartsWith(Game.Atel.GameData.EventPrefix, StringComparison.Ordinal);
            bool matchesRoom = ready && SameEvent(w.Event, archive!.Event);
            if (!matchesRoom)
            {
                if (c.Update - _since < ReadyLimit) return false;
                Done(c, key, "");
                string why = ready
                    ? $"B68's live script ({archive!.Event}) did not match snapshot event ({w.Event})"
                    : "B68 named no archive script: " + (archive?.Reason ?? "no answer");
                c.Report.MissingSample(at, "workers", why);
                return true;
            }
            if (archive!.Source == _doneSource)
            {
                _done = key;
                _waiting = "";
                return false;
            }
            Done(c, key, archive.Source);
            at = new ShadowSample(c.Update, Id, archive.Source);
            ScriptFile file;
            sw.Restart();
            try { file = ScriptFile.Parse(c.Sources.Read(archive.Source)); }
            catch (Exception e)
            {
                c.Report.Compare(at, "parse", "parsed", e.GetType().Name + ": " + e.Message);
                return true;
            }
            double readMs = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            CompareWorkers(c.Report, at, "archive.", file.Script, archive);
            double compareMs = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            var memory = AtelScriptData.ParseJson(c.Native.AtelDisasm(Summary + "ctrl:0"));
            double memoryMs = sw.Elapsed.TotalMilliseconds;
            c.Report.Note(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "roomScript {0}: native disassembly {1:0.#} ms + controller 0 {2:0.#} ms, C# read and parse {3:0.#} ms, compare {4:0.#} ms",
                archive.Source, nativeMs, memoryMs, readMs, compareMs));
            if (memory is { Ready: true })
            {
                if (MemoryMatchesRoom(w.Map, archive.Event, memory))
                    CompareWorkers(c.Report, at, "memory.", file.Script, memory);
                else
                    c.Report.MissingSample(at, "memory.workers",
                        $"room changed before controller 0 was read (got {(memory.Battle ? "battle" : $"{memory.Map}/{memory.Event}")})");
            }
            else
                c.Report.MissingSample(at, "memory.workers", "controller 0 not readable: " + (memory?.Reason ?? "no answer"));
            return true;
        }

        private void Done(ShadowContext c, string key, string source)
        {
            _done = key;
            _doneSource = source;
            _waiting = "";
            c.Report.Ran(Id);
        }

        /// <summary>Event file stem (matches native <c>resolve_event_script</c>: after the last slash, without <c>.ebp</c>).</summary>
        public static string EventStem(string ev)
        {
            int slash = ev.LastIndexOf('/');
            string name = slash >= 0 ? ev.Substring(slash + 1) : ev;
            return name.EndsWith(".ebp", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) : name;
        }

        /// <summary>Whether two event names (raw <c>bs/bsil0000</c> or stem <c>bsil0000</c>) name the same script.</summary>
        public static bool SameEvent(string a, string b)
        {
            string sa = EventStem(a), sb = EventStem(b);
            return sa.Length > 0 && string.Equals(sa, sb, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Whether controller 0's live memory read still belongs to the snapshot's map and archive's event.</summary>
        public static bool MemoryMatchesRoom(ushort map, string archiveEvent, AtelScriptData memory) =>
            memory.Ready && !memory.Battle && memory.Map == map && SameEvent(memory.Event, archiveEvent);

        public void Finish(ShadowContext c) { }

        /// <summary>C0's workers against a native parse; <paramref name="side"/> prefixes the fields.</summary>
        public static void CompareWorkers(ShadowReport r, in ShadowSample at, string side, ScriptBlock cs, AtelScriptData native)
        {
            r.Compare(at, side + "workers", cs.Workers.Count, native.Workers.Length);
            int n = Math.Min(cs.Workers.Count, native.Workers.Length);
            for (int i = 0; i < n; i++)
            {
                var a = cs.Workers[i];
                var b = native.Workers[i];
                string path = $"{side}worker[{i}]";
                r.Compare(at, side + "worker.kind", (int)a.Type, b.Kind, path + ".kind");
                r.Compare(at, side + "worker.entries", Offsets(a.Entries), Offsets(b.Entries), path + ".entries");
                r.Compare(at, side + "worker.labels", Offsets(a.Labels), Offsets(b.Labels), path + ".labels");
                int count;
                try { count = cs.Decode(a).Count; }
                catch (ScriptFormatException) { count = -1; }
                r.Compare(at, side + "worker.instructions", count, b.InstructionCount, path + ".instructions");
            }
        }

        public static string Offsets(IReadOnlyList<uint> offsets) => Join(offsets.Count, i => offsets[i]);
        public static string Offsets(AtelEntryPoint[] e) => Join(e.Length, i => e[i].Offset);
        public static string Offsets(AtelLabel[] l) => Join(l.Length, i => l[i].Offset);

        private static string Join(int n, Func<int, uint> at)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < n; i++) sb.Append(i == 0 ? "" : ",").Append(at(i).ToString("x", System.Globalization.CultureInfo.InvariantCulture));
            return sb.ToString();
        }
    }
}
