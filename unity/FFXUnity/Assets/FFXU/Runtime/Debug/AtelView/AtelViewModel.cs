// FFXU (lane B68, atel-view): pure C# data model, binary decoder, disassembly layout, search, and PC tracking.
#nullable enable
using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>Summary of an active Atel VM controller reported in <c>ffxu_atel_disasm</c>.</summary>
    public readonly struct AtelControllerInfo
    {
        public readonly int Controller;
        public readonly int Workers;
        public readonly int Actors;

        public AtelControllerInfo(int controller, int workers, int actors)
        {
            Controller = controller;
            Workers = workers;
            Actors = actors;
        }
    }

    /// <summary>One entry point (<c>eN:</c>) of a worker.</summary>
    public readonly struct AtelEntryPoint
    {
        public readonly int Index;
        public readonly uint Offset;

        public AtelEntryPoint(int index, uint offset)
        {
            Index = index;
            Offset = offset;
        }
    }

    /// <summary>One jump label (<c>lN:</c>) of a worker.</summary>
    public readonly struct AtelLabel
    {
        public readonly int Index;
        public readonly uint Offset;

        public AtelLabel(int index, uint offset)
        {
            Index = index;
            Offset = offset;
        }
    }

    /// <summary>One decoded Atel bytecode instruction.</summary>
    public readonly struct AtelInstruction
    {
        public readonly uint Offset;
        public readonly string Text;
        public readonly string? NativeName;
        public readonly int NativeId;

        public AtelInstruction(uint offset, string text, string? nativeName, int nativeId)
        {
            Offset = offset;
            Text = text;
            NativeName = nativeName;
            NativeId = nativeId;
        }
    }

    /// <summary>Kind of a rendered disassembly row.</summary>
    public enum AtelLineKind : byte
    {
        EntryHeader = 0,
        LabelHeader = 1,
        Instruction = 2
    }

    /// <summary>One row in the right-hand disassembly list for a worker.</summary>
    public readonly struct AtelDisasmLine
    {
        public readonly AtelLineKind Kind;
        public readonly uint Offset;
        public readonly int Index; // entry or label index when header, else -1
        public readonly string Text;
        public readonly string? NativeName;
        public readonly int NativeId;

        public AtelDisasmLine(AtelLineKind kind, uint offset, int index, string text, string? nativeName, int nativeId)
        {
            Kind = kind;
            Offset = offset;
            Index = index;
            Text = text;
            NativeName = nativeName;
            NativeId = nativeId;
        }
    }

    /// <summary>Static disassembly of one worker in an Atel script.</summary>
    public sealed class AtelWorkerData
    {
        public readonly int Index;
        public readonly int Kind;
        public readonly string KindName;
        public readonly bool IsActor;
        public readonly bool IsCamera;
        public readonly AtelEntryPoint[] Entries;
        public readonly AtelLabel[] Labels;
        public readonly AtelInstruction[] Instructions;
        public readonly AtelDisasmLine[] Lines;
        private readonly Dictionary<uint, int> _offsetToLine;
        private readonly Dictionary<int, int> _entryToLine;

        public AtelWorkerData(
            int index,
            int kind,
            string kindName,
            bool isActor,
            bool isCamera,
            AtelEntryPoint[] entries,
            AtelLabel[] labels,
            AtelInstruction[] instructions)
        {
            Index = index;
            Kind = kind;
            KindName = kindName;
            IsActor = isActor;
            IsCamera = isCamera;
            Entries = entries;
            Labels = labels;
            Instructions = instructions;

            _offsetToLine = new Dictionary<uint, int>(instructions.Length);
            _entryToLine = new Dictionary<int, int>(entries.Length);
            Lines = BuildLines(entries, labels, instructions, _offsetToLine, _entryToLine);
        }

        /// <summary>Finds the disassembly line index for instruction code offset <paramref name="offset"/>, or -1.</summary>
        public int FindLineByOffset(uint offset) => _offsetToLine.TryGetValue(offset, out int line) ? line : -1;

        /// <summary>Finds the disassembly line index for entry header <paramref name="entryIndex"/>, or -1.</summary>
        public int FindLineByEntry(int entryIndex) => _entryToLine.TryGetValue(entryIndex, out int line) ? line : -1;

        private static AtelDisasmLine[] BuildLines(
            AtelEntryPoint[] entries,
            AtelLabel[] labels,
            AtelInstruction[] instructions,
            Dictionary<uint, int> offsetToLine,
            Dictionary<int, int> entryToLine)
        {
            // Group entries and labels by target offset so headers appear directly above their instruction.
            var entriesByOff = new Dictionary<uint, List<int>>();
            for (int i = 0; i < entries.Length; i++)
            {
                if (!entriesByOff.TryGetValue(entries[i].Offset, out var list))
                {
                    list = new List<int>(2);
                    entriesByOff[entries[i].Offset] = list;
                }
                list.Add(entries[i].Index);
            }

            var labelsByOff = new Dictionary<uint, List<int>>();
            for (int i = 0; i < labels.Length; i++)
            {
                if (!labelsByOff.TryGetValue(labels[i].Offset, out var list))
                {
                    list = new List<int>(2);
                    labelsByOff[labels[i].Offset] = list;
                }
                list.Add(labels[i].Index);
            }

            var lines = new List<AtelDisasmLine>(instructions.Length + entries.Length + labels.Length);
            for (int i = 0; i < instructions.Length; i++)
            {
                var ins = instructions[i];
                if (entriesByOff.TryGetValue(ins.Offset, out var eList))
                {
                    for (int k = 0; k < eList.Count; k++)
                    {
                        int eIdx = eList[k];
                        if (!entryToLine.ContainsKey(eIdx)) entryToLine[eIdx] = lines.Count;
                        lines.Add(new AtelDisasmLine(AtelLineKind.EntryHeader, ins.Offset, eIdx, "e" + eIdx + ":", null, -1));
                    }
                }
                if (labelsByOff.TryGetValue(ins.Offset, out var lList))
                {
                    for (int k = 0; k < lList.Count; k++)
                    {
                        int lIdx = lList[k];
                        lines.Add(new AtelDisasmLine(AtelLineKind.LabelHeader, ins.Offset, lIdx, "l" + lIdx + ":", null, -1));
                    }
                }
                if (!offsetToLine.ContainsKey(ins.Offset)) offsetToLine[ins.Offset] = lines.Count;
                lines.Add(new AtelDisasmLine(AtelLineKind.Instruction, ins.Offset, -1, ins.Text, ins.NativeName, ins.NativeId));
            }
            return lines.ToArray();
        }
    }

    /// <summary>Parsed response from <c>ffxu_atel_disasm</c>.</summary>
    public sealed class AtelScriptData
    {
        public readonly bool Ready;
        public readonly bool Battle;
        public readonly int Map;
        public readonly string Event;
        public readonly string Place;
        public readonly string Level;
        public readonly string Source;
        public readonly int Controller;
        public readonly int CameraWorker; // -1 if none
        public readonly int ActorCount;
        public readonly string Reason;
        public readonly AtelControllerInfo[] Controllers;
        public readonly AtelWorkerData[] Workers;

        public AtelScriptData(
            bool ready,
            bool battle,
            int map,
            string ev,
            string place,
            string level,
            string source,
            int controller,
            int cameraWorker,
            int actorCount,
            string reason,
            AtelControllerInfo[] controllers,
            AtelWorkerData[] workers)
        {
            Ready = ready;
            Battle = battle;
            Map = map;
            Event = ev;
            Place = place;
            Level = level;
            Source = source;
            Controller = controller;
            CameraWorker = cameraWorker;
            ActorCount = actorCount;
            Reason = reason;
            Controllers = controllers;
            Workers = workers;
        }

        public static AtelScriptData? ParseJson(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            JObject root;
            try { root = JObject.Parse(json!); }
            catch (JsonException) { return null; }

            bool ready = root.Value<bool?>("ready") ?? false;
            bool battle = root.Value<bool?>("battle") ?? false;
            int map = root.Value<int?>("map") ?? 0;
            string ev = root.Value<string>("event") ?? "";
            string place = root.Value<string>("place") ?? "";
            string level = root.Value<string>("level") ?? "";
            string source = root.Value<string>("source") ?? "";
            int controller = root.Value<int?>("controller") ?? -1;
            int cameraWorker = root["cameraWorker"] is JValue cv && cv.Type == JTokenType.Integer ? cv.Value<int>() : -1;
            int actorCount = root.Value<int?>("actorCount") ?? 0;
            string reason = root.Value<string>("reason") ?? "";

            var ctrlArr = root["controllers"] as JArray;
            var controllers = ctrlArr != null ? new AtelControllerInfo[ctrlArr.Count] : Array.Empty<AtelControllerInfo>();
            if (ctrlArr != null)
            {
                for (int i = 0; i < ctrlArr.Count; i++)
                {
                    if (ctrlArr[i] is JObject co)
                    {
                        controllers[i] = new AtelControllerInfo(
                            co.Value<int?>("controller") ?? 0,
                            co.Value<int?>("workers") ?? 0,
                            co.Value<int?>("actors") ?? 0);
                    }
                }
            }

            var wArr = root["workers"] as JArray;
            var workers = wArr != null ? new AtelWorkerData[wArr.Count] : Array.Empty<AtelWorkerData>();
            if (wArr != null)
            {
                for (int i = 0; i < wArr.Count; i++)
                {
                    if (wArr[i] is not JObject wo) continue;
                    int idx = wo.Value<int?>("index") ?? i;
                    int kind = wo.Value<int?>("kind") ?? 0;
                    string kindName = wo.Value<string>("kindName") ?? WorkerKindName(kind, battle);
                    bool isActor = wo.Value<bool?>("isActor") ?? (idx < actorCount);
                    bool isCamera = wo.Value<bool?>("isCamera") ?? (idx == cameraWorker);

                    var eArr = wo["entries"] as JArray;
                    var entries = eArr != null ? new AtelEntryPoint[eArr.Count] : Array.Empty<AtelEntryPoint>();
                    if (eArr != null)
                    {
                        for (int j = 0; j < eArr.Count; j++)
                        {
                            if (eArr[j] is JObject eo)
                                entries[j] = new AtelEntryPoint(eo.Value<int?>("index") ?? j, eo.Value<uint?>("offset") ?? 0u);
                            else if (eArr[j] is JValue evVal && evVal.Type == JTokenType.Integer)
                                entries[j] = new AtelEntryPoint(j, evVal.Value<uint>());
                        }
                    }

                    var lArr = wo["labels"] as JArray;
                    var labels = lArr != null ? new AtelLabel[lArr.Count] : Array.Empty<AtelLabel>();
                    if (lArr != null)
                    {
                        for (int j = 0; j < lArr.Count; j++)
                        {
                            if (lArr[j] is JObject lo)
                                labels[j] = new AtelLabel(lo.Value<int?>("index") ?? j, lo.Value<uint?>("offset") ?? 0u);
                            else if (lArr[j] is JValue lvVal && lvVal.Type == JTokenType.Integer)
                                labels[j] = new AtelLabel(j, lvVal.Value<uint>());
                        }
                    }

                    var iArr = wo["instructions"] as JArray;
                    var insns = iArr != null ? new AtelInstruction[iArr.Count] : Array.Empty<AtelInstruction>();
                    if (iArr != null)
                    {
                        for (int j = 0; j < iArr.Count; j++)
                        {
                            if (iArr[j] is not JObject io) continue;
                            uint off = io.Value<uint?>("offset") ?? 0u;
                            string text = io.Value<string>("text") ?? "";
                            string? nativeName = io.Value<string>("native");
                            int nativeId = io["nativeId"] is JValue nv && nv.Type == JTokenType.Integer ? nv.Value<int>() : -1;
                            insns[j] = new AtelInstruction(off, text, nativeName, nativeId);
                        }
                    }

                    workers[i] = new AtelWorkerData(idx, kind, kindName, isActor, isCamera, entries, labels, insns);
                }
            }

            return new AtelScriptData(ready, battle, map, ev, place, level, source, controller, cameraWorker, actorCount, reason, controllers, workers);
        }

        public static string WorkerKindName(int kind, bool battle)
        {
            switch (kind)
            {
                case 0: return "Function";
                case 1: return "Actor";
                case 2: return battle ? "BattleWorker" : "LineTrigger";
                case 3: return "BoxTrigger";
                case 4: return "Logic";
                case 5: return "LineSensor";
                case 6: return "BoxSensor";
                default: return "Type " + kind;
            }
        }
    }

    /// <summary>One live worker sample decoded from <c>ffxu_atel_workers</c>'s <c>"ATLW"</c> binary stream.</summary>
    public struct AtelLiveWorker
    {
        public const byte FlagHasInstruction = 1 << 0;
        public const byte FlagPcMoved = 1 << 1;
        public const byte FlagIsActor = 1 << 2;
        public const byte FlagHasPcOffset = 1 << 3;
        public const byte FlagNativeWait = 1 << 4;

        public byte Controller;
        public byte Level;
        public byte Wait;
        public byte Flags;
        public ushort Index;
        public ushort Entry;
        public uint Pc;
        public uint PcOffset;
        public byte Opcode;
        public ushort Operand;
        public uint Address;

        public bool HasInstruction => (Flags & FlagHasInstruction) != 0;
        public bool PcMoved => (Flags & FlagPcMoved) != 0;
        public bool IsActor => (Flags & FlagIsActor) != 0;
        public bool HasPcOffset => (Flags & FlagHasPcOffset) != 0;
        public bool NativeWaiting => (Flags & FlagNativeWait) != 0;
        public bool IsWaiting => Wait != 0 || NativeWaiting;
    }

    /// <summary>Zero-allocation decoder for the <c>"ATLW"</c> binary format.</summary>
    public static class AtelWorkersCodec
    {
        public const int HeaderBytes = 16;
        public const int RecordBytes = 24;

        public static bool Decode(byte[] buffer, int length, List<AtelLiveWorker> dest, out ulong seq)
        {
            dest.Clear();
            seq = 0;
            if (buffer == null || length < HeaderBytes) return false;
            if (buffer[0] != (byte)'A' || buffer[1] != (byte)'T' || buffer[2] != (byte)'L' || buffer[3] != (byte)'W')
                return false;

            seq = ReadU64(buffer, 4);
            uint count = ReadU32(buffer, 12);
            int maxPossible = (length - HeaderBytes) / RecordBytes;
            int n = count <= (uint)maxPossible ? (int)count : maxPossible;
            if (dest.Capacity < n) dest.Capacity = n;

            int at = HeaderBytes;
            for (int i = 0; i < n; i++)
            {
                AtelLiveWorker w;
                w.Controller = buffer[at];
                w.Level = buffer[at + 1];
                w.Wait = buffer[at + 2];
                w.Flags = buffer[at + 3];
                w.Index = ReadU16(buffer, at + 4);
                w.Entry = ReadU16(buffer, at + 6);
                w.Pc = ReadU32(buffer, at + 8);
                w.PcOffset = ReadU32(buffer, at + 12);
                w.Opcode = buffer[at + 16];
                w.Operand = ReadU16(buffer, at + 18);
                w.Address = ReadU32(buffer, at + 20);
                dest.Add(w);
                at += RecordBytes;
            }
            return true;
        }

        private static ushort ReadU16(byte[] b, int o) => (ushort)(b[o] | (b[o + 1] << 8));

        private static uint ReadU32(byte[] b, int o) =>
            (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));

        private static ulong ReadU64(byte[] b, int o) =>
            (ulong)ReadU32(b, o) | ((ulong)ReadU32(b, o + 4) << 32);
    }

    /// <summary>One search hit across the loaded script's disassembly.</summary>
    public readonly struct AtelSearchMatch
    {
        public readonly int WorkerIndex;
        public readonly int LineIndex;

        public AtelSearchMatch(int workerIndex, int lineIndex)
        {
            WorkerIndex = workerIndex;
            LineIndex = lineIndex;
        }
    }

    /// <summary>
    /// Pure view state for the Atel script viewer: chosen worker, PC-to-line lookup, follow toggle,
    /// live worker state indexing, and text/native search across workers. Unit-tested in EditMode.
    /// </summary>
    public sealed class AtelViewState
    {
        private AtelScriptData? _script;
        private int _selectedWorker;
        private bool _follow = true;
        private string _searchQuery = "";
        private readonly List<AtelSearchMatch> _matches = new List<AtelSearchMatch>();
        private readonly HashSet<int> _currentWorkerMatchLines = new HashSet<int>();
        private int _activeMatchIndex = -1;

        // Live worker slots indexed by worker index for the active controller (reused with no per-frame allocation).
        private AtelLiveWorker[] _liveByWorker = Array.Empty<AtelLiveWorker>();
        private bool[] _hasLiveByWorker = Array.Empty<bool>();
        private ulong _lastSeq;

        public AtelScriptData? Script => _script;
        public int SelectedWorker => _selectedWorker;
        public bool Follow => _follow;
        public string SearchQuery => _searchQuery;
        public IReadOnlyList<AtelSearchMatch> Matches => _matches;
        public int ActiveMatchIndex => _activeMatchIndex;
        public ulong LastSeq => _lastSeq;

        public AtelWorkerData? CurrentWorker =>
            _script != null && _selectedWorker >= 0 && _selectedWorker < _script.Workers.Length
                ? _script.Workers[_selectedWorker]
                : null;

        public void SetScript(AtelScriptData? script)
        {
            _script = script;
            int count = script?.Workers.Length ?? 0;
            if (_liveByWorker.Length < count)
            {
                _liveByWorker = new AtelLiveWorker[count];
                _hasLiveByWorker = new bool[count];
            }
            Array.Clear(_hasLiveByWorker, 0, _hasLiveByWorker.Length);

            if (count == 0)
            {
                _selectedWorker = -1;
            }
            else if (_selectedWorker < 0 || _selectedWorker >= count)
            {
                _selectedWorker = 0;
            }
            RecomputeSearch();
        }

        public bool SelectWorker(int index)
        {
            if (_script == null || index < 0 || index >= _script.Workers.Length) return false;
            if (_selectedWorker == index) return false;
            _selectedWorker = index;
            RebuildCurrentWorkerMatchLines();
            return true;
        }

        public bool StepWorker(int delta)
        {
            if (_script == null || _script.Workers.Length == 0) return false;
            int next = _selectedWorker + delta;
            if (next < 0) next = 0;
            if (next >= _script.Workers.Length) next = _script.Workers.Length - 1;
            return SelectWorker(next);
        }

        public void SetFollow(bool on)
        {
            _follow = on;
        }

        public void ToggleFollow()
        {
            _follow = !_follow;
        }

        /// <summary>
        /// Updates live worker state from a decoded <c>ffxu_atel_workers</c> batch for the loaded script's
        /// controller. Returns true if any worker's state or sequence number changed.
        /// </summary>
        public bool ApplyLiveWorkers(IReadOnlyList<AtelLiveWorker> allWorkers, ulong seq)
        {
            bool changed = seq != _lastSeq;
            _lastSeq = seq;
            if (_script == null || _script.Workers.Length == 0) return changed;

            int targetCtrl = _script.Controller;
            if (targetCtrl < 0) return changed;

            int workerCount = _script.Workers.Length;
            if (_liveByWorker.Length < workerCount)
            {
                _liveByWorker = new AtelLiveWorker[workerCount];
                _hasLiveByWorker = new bool[workerCount];
            }

            // Track which indices were seen in this batch without allocations.
            for (int i = 0; i < workerCount; i++)
            {
                if (_hasLiveByWorker[i])
                {
                    // Clear temporarily; if present below, we compare against prior values.
                }
            }

            for (int i = 0; i < allWorkers.Count; i++)
            {
                var w = allWorkers[i];
                if (w.Controller != targetCtrl) continue;
                int idx = w.Index;
                if (idx < 0 || idx >= workerCount) continue;
                var prev = _liveByWorker[idx];
                if (!_hasLiveByWorker[idx]
                    || prev.Entry != w.Entry
                    || prev.Level != w.Level
                    || prev.Wait != w.Wait
                    || prev.Flags != w.Flags
                    || prev.Pc != w.Pc
                    || prev.PcOffset != w.PcOffset
                    || prev.Opcode != w.Opcode
                    || prev.Operand != w.Operand)
                {
                    _liveByWorker[idx] = w;
                    _hasLiveByWorker[idx] = true;
                    changed = true;
                }
            }
            return changed;
        }

        public bool TryGetLiveWorker(int workerIndex, out AtelLiveWorker worker)
        {
            if (workerIndex >= 0 && workerIndex < _hasLiveByWorker.Length && _hasLiveByWorker[workerIndex])
            {
                worker = _liveByWorker[workerIndex];
                return true;
            }
            worker = default;
            return false;
        }

        /// <summary>Returns the disassembly line index at the live PC of <paramref name="workerIndex"/>, or -1.</summary>
        public int CurrentPcLineIndex(int workerIndex)
        {
            if (_script == null || workerIndex < 0 || workerIndex >= _script.Workers.Length) return -1;
            if (!TryGetLiveWorker(workerIndex, out var live)) return -1;
            if (!live.HasPcOffset || live.Pc == 0) return -1;
            return _script.Workers[workerIndex].FindLineByOffset(live.PcOffset);
        }

        /// <summary>Returns the disassembly line index to scroll to when <see cref="Follow"/> is enabled, or -1.</summary>
        public int FollowTargetLineIndex() => _follow ? CurrentPcLineIndex(_selectedWorker) : -1;

        /// <summary>Updates the search query (case-insensitive substring over instruction text, native names, labels, and hex offset).</summary>
        public int SetSearch(string? query)
        {
            string normalized = (query ?? "").Trim();
            if (string.Equals(_searchQuery, normalized, StringComparison.Ordinal)) return _matches.Count;
            _searchQuery = normalized;
            RecomputeSearch();
            return _matches.Count;
        }

        public bool IsLineSearchMatch(int lineIndex) => _currentWorkerMatchLines.Contains(lineIndex);

        public bool IsActiveSearchMatch(int workerIndex, int lineIndex)
        {
            if (_activeMatchIndex < 0 || _activeMatchIndex >= _matches.Count) return false;
            var m = _matches[_activeMatchIndex];
            return m.WorkerIndex == workerIndex && m.LineIndex == lineIndex;
        }

        /// <summary>Moves to the next or previous search match, switching the selected worker if needed.</summary>
        public bool StepSearchMatch(int delta, out AtelSearchMatch match)
        {
            if (_matches.Count == 0)
            {
                match = default;
                return false;
            }
            if (_activeMatchIndex < 0)
            {
                // Start from the first match in the currently selected worker if one exists.
                _activeMatchIndex = 0;
                for (int i = 0; i < _matches.Count; i++)
                {
                    if (_matches[i].WorkerIndex == _selectedWorker)
                    {
                        _activeMatchIndex = i;
                        break;
                    }
                }
            }
            else
            {
                _activeMatchIndex = (_activeMatchIndex + delta) % _matches.Count;
                if (_activeMatchIndex < 0) _activeMatchIndex += _matches.Count;
            }
            match = _matches[_activeMatchIndex];
            if (match.WorkerIndex != _selectedWorker)
            {
                _selectedWorker = match.WorkerIndex;
                RebuildCurrentWorkerMatchLines();
            }
            return true;
        }

        private void RecomputeSearch()
        {
            _matches.Clear();
            _currentWorkerMatchLines.Clear();
            _activeMatchIndex = -1;
            if (_script == null || string.IsNullOrEmpty(_searchQuery)) return;

            for (int w = 0; w < _script.Workers.Length; w++)
            {
                var lines = _script.Workers[w].Lines;
                for (int l = 0; l < lines.Length; l++)
                {
                    if (LineMatches(lines[l], _searchQuery))
                        _matches.Add(new AtelSearchMatch(w, l));
                }
            }
            if (_matches.Count > 0)
            {
                // Default active match to first match in the current worker, or 0 overall.
                _activeMatchIndex = 0;
                for (int i = 0; i < _matches.Count; i++)
                {
                    if (_matches[i].WorkerIndex == _selectedWorker)
                    {
                        _activeMatchIndex = i;
                        break;
                    }
                }
            }
            RebuildCurrentWorkerMatchLines();
        }

        private void RebuildCurrentWorkerMatchLines()
        {
            _currentWorkerMatchLines.Clear();
            for (int i = 0; i < _matches.Count; i++)
            {
                if (_matches[i].WorkerIndex == _selectedWorker)
                    _currentWorkerMatchLines.Add(_matches[i].LineIndex);
            }
        }

        public static bool LineMatches(AtelDisasmLine line, string query)
        {
            if (string.IsNullOrEmpty(query)) return false;
            if (line.Text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (line.NativeName != null && line.NativeName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (query.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                && OffsetHexStartsWith(line.Offset, query)) return true;
            return false;
        }

        /// <summary>
        /// Whether the offset as the view shows it (<c>0x</c> and at least four lower-case hex digits) contains
        /// <paramref name="query"/> (<c>0x...</c>). Hex digits never contain an <c>x</c>, so the query can only match
        /// at the start. Compares in place: a search runs this for every line (48,593 in a battle), and building the
        /// offset's text per line took 26 ms (review B68).
        /// </summary>
        private static bool OffsetHexStartsWith(uint offset, string query)
        {
            int digits = 4;
            while (digits < 8 && (offset >> (digits * 4)) != 0) digits++;
            int want = query.Length - 2;
            if (want > digits) return false;
            for (int i = 0; i < want; i++)
            {
                int nibble = (int)((offset >> ((digits - 1 - i) * 4)) & 0xf);
                char c = char.ToLowerInvariant(query[2 + i]);
                char d = (char)(nibble < 10 ? '0' + nibble : 'a' + nibble - 10);
                if (c != d) return false;
            }
            return true;
        }
    }
}
