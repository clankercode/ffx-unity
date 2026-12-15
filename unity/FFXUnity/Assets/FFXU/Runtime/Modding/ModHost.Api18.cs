// FFXU (lane B365, primer-scan): mod API 18 — read-only Al Bhed primer state (ffxu.primers), the scan of every save
// FFXU can see (ffxu.primers.scan / last), cheat-gated learning (ffxu.cheats.learn_primers) and the compilation
// sphere's own screen (ffxu.state.compilation_sphere, show = "sphere").
using System;
using System.Collections.Generic;
using FFXU.Runtime.Saves;
using MoonSharp.Interpreter;
using Newtonsoft.Json.Linq;

namespace FFXU.Modding
{
    /// <summary>
    /// API 18: the Al Bhed primers for <c>ffxu.primers</c> (no cheat gate required). Kept apart from
    /// <see cref="IModServices"/> so older test fakes keep compiling unchanged. Main thread only.
    /// </summary>
    public interface IModPrimers
    {
        /// <summary>The 26 known-letter bits (<c>g_SaveData + 0x3d10</c>), or -1 when no game is loaded.</summary>
        int PrimersKnown();
        /// <summary>Starts reading the primer word of every save on a worker. False with <paramref name="error"/> when one already runs.</summary>
        bool StartPrimerScan(out string error);
        /// <summary>
        /// The scan that finished since the last call (null while none did), or with <paramref name="last"/> the last
        /// finished one (null: none yet).
        /// </summary>
        PrimerScanResult TakeFinishedPrimerScan(bool last);
    }

    /// <summary>API 18: cheat-gated learning of primers for <c>ffxu.cheats.learn_primers</c>. Main thread only.</summary>
    public interface IModPrimerCheats
    {
        /// <summary>Queues learning the letters in <paramref name="mask"/> (subset of <c>0x03ffffff</c>). Ticket (&gt; 0) or 0 with <paramref name="error"/>.</summary>
        long LearnPrimers(uint mask, out string error);
        /// <summary>The ticket's answer: 0 pending, 1 done (<paramref name="json"/> is native JSON), -1 unknown.</summary>
        int LearnPrimersResult(long ticket, out string json);
    }

    public sealed partial class ModHost
    {
        private static readonly DynValue PrimersUnavailableAnswer =
            DynValue.NewTuple(DynValue.Nil, DynValue.NewString("primer data is not available in this FFXU"));
        private static readonly DynValue PrimersNoGameAnswer =
            DynValue.NewTuple(DynValue.Nil, DynValue.NewString("no game is loaded"));

        /// <summary>
        /// <c>ffxu.cheats.learn_primers("scanned")</c>'s reasons when there is nothing to learn from the saves (the
        /// toast says each short: <see cref="CheatRefusalToast"/>).
        /// </summary>
        public const string NoScanReason = "no saves were scanned yet";
        /// <summary>Every scanned save holds no primer at all.</summary>
        public const string NoPrimersReason = "your saves hold no primers";
        /// <summary>Every primer the saves hold is known already.</summary>
        public const string NothingNewReason = "your saves hold no primer you do not know yet";

        public sealed partial class Mod
        {
            /// <summary>The mod's UI calls (<c>ffxu.ui.*</c>) since the host's frame last moved (for the tests).</summary>
            public int UiCallsMade => UiCalls;

            internal int PrimerKnownMask = int.MinValue;
            internal DynValue PrimerKnownValue;
            /// <summary>The letters <see cref="PrimerListValue"/> was built for: its own key, as <c>known()</c> may have moved
            /// <see cref="PrimerKnownMask"/> on to newer letters already.</summary>
            internal int PrimerListMask = int.MinValue;
            internal DynValue PrimerListValue;
            /// <summary>The callback of the scan this mod started and that has not finished.</summary>
            internal DynValue PrimerScanDone;
            internal PrimerScanResult PrimerScanSeen;
            internal DynValue PrimerScanValue;
        }

        private void Api18(Mod m, Table ffxu)
        {
            var primers = new Table(m.Script);
            primers.Set("count", DynValue.NewNumber(Primers.Letters));
            primers.Set("known", DynValue.NewCallback((c, a) => PrimersKnown(m), "known"));
            primers.Set("list", DynValue.NewCallback((c, a) => PrimerList(m), "list"));
            primers.Set("scan", DynValue.NewCallback((c, a) => PrimerScan(m, a), "scan"));
            primers.Set("last", DynValue.NewCallback((c, a) => PrimerLast(m), "last"));
            if (m.Manifest.Api >= 22) Api22Primers(m, primers); // lane B396
            ffxu.Set("primers", ReadOnly(m, primers, "ffxu.primers"));
        }

        private void Api18Cheats(Mod m, Table cheats)
        {
            cheats.Set("learn_primers", DynValue.NewCallback((c, a) => LearnPrimers(m, a), "learn_primers"));
        }

        private void PushState18(Mod m, bool all)
        {
            Flag(m, all, ref m.Pushed.CompilationSphere, _state.CompilationSphere, "compilation_sphere");
        }

        // ---- ffxu.primers.known() and ffxu.primers.list() (API 18, read-only, no cheat gate) ---------------------------

        private DynValue PrimersKnown(Mod m)
        {
            if (_services is not IModPrimers primers) return PrimersUnavailableAnswer;
            int mask = primers.PrimersKnown();
            if (mask < 0) return PrimersNoGameAnswer;
            if (m.PrimerKnownValue == null || m.PrimerKnownMask != mask)
            {
                m.PrimerKnownMask = mask;
                m.PrimerKnownValue = DynValue.NewNumber(mask);
            }
            return m.PrimerKnownValue;
        }

        private DynValue PrimerList(Mod m)
        {
            if (_services is not IModPrimers primers) return PrimersUnavailableAnswer;
            int mask = primers.PrimersKnown();
            if (mask < 0) return PrimersNoGameAnswer;
            if (m.PrimerListValue != null && m.PrimerListMask == mask) return m.PrimerListValue;
            var list = new Table(m.Script);
            for (int n = 0; n < Primers.Letters; n++)
            {
                var row = new Table(m.Script);
                row.Set("n", DynValue.NewNumber(n + 1));
                row.Set("numeral", DynValue.NewString(Primers.Numeral(n + 1)));
                row.Set("known", DynValue.NewBoolean((mask & (1u << n)) != 0));
                list.Set(n + 1, ReadOnly(m, row, "ffxu.primers.list[" + (n + 1) + "]"));
            }
            m.PrimerListMask = mask;
            m.PrimerKnownMask = mask;
            m.PrimerKnownValue = DynValue.NewNumber(mask);
            m.PrimerListValue = ReadOnly(m, list, "ffxu.primers.list");
            return m.PrimerListValue;
        }

        // ---- ffxu.primers.scan([done]) and ffxu.primers.last() (API 18) -----------------------------------------

        private DynValue PrimerScan(Mod m, CallbackArguments a)
        {
            var done = a.Count > 0 ? a[0] : DynValue.Nil;
            if (!done.IsNil() && done.Type != DataType.Function && done.Type != DataType.ClrFunction)
                throw new ScriptRuntimeException("ffxu.primers.scan: the argument must be a function");
            if (_services is not IModPrimers primers) return PrimersUnavailableAnswer;
            if (!primers.StartPrimerScan(out string error))
                return DynValue.NewTuple(DynValue.Nil,
                    DynValue.NewString(string.IsNullOrEmpty(error) ? "the scan was refused" : error));
            m.PrimerScanDone = done.IsNil() ? null : done;
            return DynValue.True;
        }

        /// <summary>The scans a mod started that have not finished (for the tests).</summary>
        public int PendingPrimerScans
        {
            get
            {
                int n = 0;
                foreach (var m in _mods) if (m.PrimerScanDone != null) n++;
                return n;
            }
        }

        /// <summary>
        /// The runtime calls this each frame: takes the result of the scan that finished (once), hands it to the mods
        /// that wait for it, and says whether it did. The mod's callback gets <c>ffxu.primers.last()</c>.
        /// </summary>
        public bool FinishPrimerScan()
        {
            if (_services is not IModPrimers primers || primers.TakeFinishedPrimerScan(false) == null) return false;
            foreach (var m in _mods)
            {
                var done = m.PrimerScanDone;
                if (done == null) continue;
                m.PrimerScanDone = null;
                if (!m.Running) continue;
                m.Args1[0] = PrimerLast(m);
                PushState(m);
                Invoke(m, done, m.Args1, EventBudgetMs, "primers scan callback");
            }
            return true;
        }

        private DynValue PrimerLast(Mod m)
        {
            if (_services is not IModPrimers primers) return PrimersUnavailableAnswer;
            PrimerScanResult result = primers.TakeFinishedPrimerScan(true);
            if (result == null) return DynValue.Nil;
            if (m.PrimerScanValue != null && ReferenceEquals(m.PrimerScanSeen, result)) return m.PrimerScanValue;
            m.PrimerScanSeen = result;
            // review B396: the whole build is one host call (one charge), not one a row (API 18 builds every row now)
            if (m.Budget.Active) m.Budget.BeginHost();
            try { m.PrimerScanValue = PrimerResultTable(m, result); }
            finally { if (m.Budget.Active) m.Budget.EndHost(); }
            return m.PrimerScanValue;
        }

        private DynValue PrimerResultTable(Mod m, PrimerScanResult result)
        {
            var script = m.Script;
            var t = new Table(script);
            t.Set("count", DynValue.NewNumber(result.UnionCount));
            t.Set("union", DynValue.NewNumber(result.Union));
            t.Set("union_count", DynValue.NewNumber(result.UnionCount));
            t.Set("missing", DynValue.NewNumber(result.Missing));
            t.Set("scanned", DynValue.NewNumber(result.Scanned));
            t.Set("milliseconds", DynValue.NewNumber(result.Milliseconds));
            t.Set("bytes_read", DynValue.NewNumber(result.BytesRead));
            if (result.Error != null) t.Set("error", DynValue.NewString(result.Error));
            if (m.Manifest.Api >= 22) return PrimerResultTableLazy(m, result, t); // lane B396: rows built on read
            var saves = new Table(script);
            for (int i = 0; i < result.Saves.Count; i++)
            {
                var row = result.Saves[i];
                var e = new Table(script);
                e.Set("name", DynValue.NewString(row.Name));
                e.Set("book", DynValue.NewString(row.Book));
                e.Set("slot", DynValue.NewNumber(row.Slot));
                e.Set("mask", DynValue.NewNumber(row.Bits));
                e.Set("count", DynValue.NewNumber(row.Count));
                saves.Set(i + 1, ReadOnly(m, e, "ffxu.primers.last().saves[" + (i + 1) + "]"));
            }
            t.Set("saves", ReadOnly(m, saves, "ffxu.primers.last().saves"));
            var best = new Table(script);
            for (int i = 0; i < result.Best.Length; i++) best.Set(i + 1, DynValue.NewNumber(result.Best[i] + 1));
            t.Set("best", ReadOnly(m, best, "ffxu.primers.last().best"));
            var holders = new Table(script);
            for (int n = 0; n < Primers.Letters; n++)
            {
                var held = new Table(script);
                for (int i = 0; i < result.Holders[n].Length; i++) held.Set(i + 1, DynValue.NewNumber(result.Holders[n][i] + 1));
                holders.Set(n + 1, ReadOnly(m, held, "ffxu.primers.last().holders[" + (n + 1) + "]"));
            }
            t.Set("holders", ReadOnly(m, holders, "ffxu.primers.last().holders"));
            return ReadOnly(m, t, "ffxu.primers.last()");
        }

        // ---- ffxu.cheats.learn_primers(which[, done]) (API 18) ----------------------------------------------------

        private DynValue LearnPrimers(Mod m, CallbackArguments a)
        {
            uint mask = ParsePrimerTarget(a, out DynValue done, out string what, out string why, out bool fromSaves);
            string refused = CheatGate(m);
            if (refused == null && _services is not IModPrimerCheats) refused = "primer cheats are not available in this FFXU";
            if (refused == null)
            {
                int known = _services is IModPrimers primers ? primers.PrimersKnown() : -1;
                if (known < 0) refused = "no game is loaded";
                else if (_state.Battle) refused = "not in battle";
                else if (fromSaves && why == null && (mask & ~(uint)known) == 0) refused = NothingNewReason;
            }
            if (refused == null) refused = why;
            if (refused == null)
            {
                int waiting = 0;
                foreach (var g in _grants) if (g.Mod == m) waiting++;
                if (waiting >= MaxPendingGrants) refused = $"{MaxPendingGrants} grants are already waiting for the game";
            }
            long ticket = 0;
            if (refused == null)
            {
                ticket = ((IModPrimerCheats)_services).LearnPrimers(mask, out string error);
                if (ticket <= 0) refused = string.IsNullOrEmpty(error) ? "the game refused" : error;
            }
            if (refused != null)
            {
                RefuseCheat(m, what, refused);
                return Answer(refused);
            }
            _grants.Add(new PendingGrant { Mod = m, Ticket = ticket, Done = done.IsNil() ? null : done, IsPrimers = true });
            return DynValue.True;
        }

        /// <summary>
        /// <c>which</c> is "all" (the 26 letters), "scanned" (what the last scan found in the saves), a primer number
        /// (1..26) or a table of them. A "scanned" ask with nothing to learn from comes back as <paramref name="why"/>.
        /// </summary>
        private uint ParsePrimerTarget(CallbackArguments a, out DynValue done, out string what, out string why, out bool fromSaves)
        {
            why = null;
            fromSaves = false;
            if (a.Count < 1) throw new ScriptRuntimeException("ffxu.cheats.learn_primers: expected (which[, done])");
            done = a.Count > 1 ? a[1] : DynValue.Nil;
            if (!done.IsNil() && done.Type != DataType.Function && done.Type != DataType.ClrFunction)
                throw new ScriptRuntimeException("ffxu.cheats.learn_primers: the second argument must be a function");
            var target = a[0];
            if (target.Type == DataType.String && string.Equals(target.String, "all", StringComparison.OrdinalIgnoreCase))
            {
                what = "learn all 26 primers";
                return Primers.All;
            }
            if (target.Type == DataType.String && string.Equals(target.String, "scanned", StringComparison.OrdinalIgnoreCase))
            {
                fromSaves = true;
                what = "learn primers from my saves";
                PrimerScanResult scan = _services is IModPrimers primers ? primers.TakeFinishedPrimerScan(true) : null;
                if (scan == null) { why = NoScanReason; return 0; }
                if (scan.Error != null) { why = "the scan failed: " + scan.Error; return 0; }
                if (scan.Union == 0) { why = NoPrimersReason; return 0; }
                // The count is the button's (lane B370): the primers the saves hold and the player does not know yet,
                // which is what there is to learn, not the union of every save. With no game loaded all of them count.
                int known = _services is IModPrimers reader ? reader.PrimersKnown() : -1;
                int count = Primers.Count(known < 0 ? scan.Union : scan.Union & ~(uint)known);
                what = $"learn {count} primer{(count == 1 ? "" : "s")} from my saves";
                return scan.Union;
            }
            if (target.Type == DataType.Table)
            {
                var tbl = target.Table;
                int n = tbl.Length;
                if (n < 1 || n > Primers.Letters)
                    throw new ScriptRuntimeException($"ffxu.cheats.learn_primers: the table must hold 1 to {Primers.Letters} primer numbers");
                uint mask = 0;
                for (int i = 1; i <= n; i++) mask |= PrimerBit(tbl.Get(i));
                what = PrimerText(mask, "primer");
                return mask;
            }
            uint one = PrimerBit(target);
            what = "learn Primer " + Primers.Numeral(PrimerOf(one));
            return one;
        }

        private static uint PrimerBit(DynValue v)
        {
            if (v.Type == DataType.Number)
            {
                double n = v.Number;
                if (Math.Floor(n) == n && n >= 1 && n <= Primers.Letters) return 1u << ((int)n - 1);
            }
            throw new ScriptRuntimeException(
                $"ffxu.cheats.learn_primers: expected \"scanned\", \"all\", a primer number (1..{Primers.Letters}) or a table of them");
        }

        private static int PrimerOf(uint bit)
        {
            for (int n = 0; n < Primers.Letters; n++) if (bit == (1u << n)) return n + 1;
            return 0;
        }

        private static string PrimerText(uint mask, string noun)
        {
            var names = new List<string>();
            for (int n = 0; n < Primers.Letters; n++) if ((mask & (1u << n)) != 0) names.Add(Primers.Numeral(n + 1));
            return names.Count == 1
                ? $"learn {noun} {names[0]}"
                : $"learn {names.Count} {noun}s ({string.Join(", ", names)})";
        }

        private void AnsweredPrimers(PendingGrant g, string json)
        {
            var m = g.Mod;
            JObject result = null;
            try { if (json != null) result = JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException) { result = null; }
            bool ok = result != null && (bool?)result["ok"] == true;
            string error = result == null ? DroppedRequest : (string)result["error"] ?? "";

            uint maskAsked = (uint)((int?)result?["mask_asked"] ?? 0);
            uint maskBefore = (uint)((int?)result?["mask_before"] ?? 0);
            uint maskAfter = (uint)((int?)result?["mask_after"] ?? 0);
            uint addedMask = (uint)((int?)result?["added"] ?? 0);
            uint alreadyMask = (uint)((int?)result?["already"] ?? 0);
            var added = new List<int>();
            var already = new List<int>();
            for (int n = 0; n < Primers.Letters; n++)
            {
                uint bit = 1u << n;
                if ((addedMask & bit) != 0) added.Add(n + 1);
                else if ((alreadyMask & bit) != 0) already.Add(n + 1);
            }

            string summary;
            if (!ok) summary = "refused: " + error;
            else if (added.Count == 0)
                summary = already.Count == 1 ? $"Primer {Primers.Numeral(already[0])} already known" : $"all {already.Count} already known";
            else if (added.Count == 1) summary = "learned Primer " + Primers.Numeral(added[0]);
            else
            {
                var names = new List<string>();
                for (int i = 0; i < added.Count && i < 12; i++) names.Add(Primers.Numeral(added[i]));
                summary = $"learned {added.Count} primers ({string.Join(", ", names)}{(added.Count > 12 ? ", …" : "")})";
            }

            _services.Log(m.Id, "cheat learn primers: " + summary, !ok);
            AnswerToast(m, ok, summary, error);

            if (g.Done == null || !m.Running) return;
            var t = new Table(m.Script);
            t.Set("ok", DynValue.NewBoolean(ok));
            if (!ok) t.Set("error", DynValue.NewString(error));
            t.Set("mask_asked", DynValue.NewNumber(maskAsked));
            t.Set("mask_before", DynValue.NewNumber(maskBefore));
            t.Set("mask_after", DynValue.NewNumber(maskAfter));
            t.Set("added", DynValue.NewNumber(addedMask));
            t.Set("already", DynValue.NewNumber(alreadyMask));
            t.Set("added_count", DynValue.NewNumber(added.Count));
            t.Set("already_count", DynValue.NewNumber(already.Count));
            t.Set("added_list", DynValue.NewTable(Numbers(m.Script, added)));
            t.Set("already_list", DynValue.NewTable(Numbers(m.Script, already)));
            m.Args1[0] = DynValue.NewTable(t);
            PushState(m);
            Invoke(m, g.Done, m.Args1, EventBudgetMs, "learn_primers callback");
        }

        private static Table Numbers(Script script, List<int> primes)
        {
            var t = new Table(script);
            for (int i = 0; i < primes.Count; i++) t.Set(i + 1, DynValue.NewNumber(primes[i]));
            return t;
        }
    }
}
