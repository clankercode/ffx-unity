// FFXU (lane B355, airship-unlocks): mod API 17 — read-only airship destination state (ffxu.airship),
// cheat-gated unlocks (ffxu.cheats.unlock_airship), and password-screen state (ffxu.state.password_entry).
using System;
using System.Collections.Generic;
using System.Text;
using MoonSharp.Interpreter;
using Newtonsoft.Json.Linq;

namespace FFXU.Modding
{
    /// <summary>
    /// API 17: read-only airship destination queries for <c>ffxu.airship.destinations()</c> (no cheat gate required).
    /// Kept apart from <see cref="IModServices"/> so older test fakes keep compiling unchanged. Main thread only.
    /// </summary>
    public interface IModAirship
    {
        /// <summary>Live discoverable destination bitmask (<c>SaveData + 0xc81 &amp; 0x07f5</c>), or -1 when no game is loaded.</summary>
        int AirshipDestinationsMask();
        /// <summary>Localized display name for destination bit <paramref name="bit"/>, read from game text at runtime (empty to fall back).</summary>
        string AirshipDestinationName(int bit);
        /// <summary>Localized password string for password number <paramref name="passwordNum"/> (1..3), read from game text at runtime.</summary>
        string AirshipPassword(int passwordNum);
    }

    /// <summary>
    /// API 17: cheat-gated airship destination unlocks for <c>ffxu.cheats.unlock_airship</c>. Main thread only.
    /// </summary>
    public interface IModAirshipCheats
    {
        /// <summary>Queues unlocking discoverable destinations in <paramref name="mask"/> (subset of <c>0x07f5</c>). Ticket (&gt; 0) or 0 with <paramref name="error"/>.</summary>
        long UnlockAirshipDestinations(uint mask, out string error);
        /// <summary>The ticket's answer: 0 pending, 1 done (<paramref name="json"/> is native JSON), -1 unknown.</summary>
        int UnlockAirshipDestinationsResult(long ticket, out string json);
    }

    /// <summary>Static structural metadata for one discoverable airship destination (names and passwords come from game text at runtime).</summary>
    public readonly struct ModAirshipDestination
    {
        public readonly string Id;
        public readonly int Bit;
        public readonly bool IsPassword;
        public readonly int SearchX;
        public readonly int SearchY;
        public readonly int PasswordNum;
        /// <summary>For Search: message index in <c>scene:hiku2100</c> (14..19). For Password: message index of password text (8..10).</summary>
        public readonly int HikuMessageIndex;
        /// <summary>For Password: place-name key in <c>macro:macrodic</c> (e.g. <c>"11.128"</c>, <c>"11.31"</c>); null for Search.</summary>
        public readonly string MacroPlaceKey;
        /// <summary>Optional disambiguator suffix when two password destinations share a room (e.g. <c>" #1"</c>, <c>" #2"</c>).</summary>
        public readonly string Suffix;

        public ModAirshipDestination(string id, int bit, int searchX, int searchY, int hikuMessageIndex)
        {
            Id = id; Bit = bit; IsPassword = false; SearchX = searchX; SearchY = searchY;
            PasswordNum = 0; HikuMessageIndex = hikuMessageIndex; MacroPlaceKey = null; Suffix = "";
        }

        public ModAirshipDestination(string id, int bit, int passwordNum, int passwordMsgIndex, string macroPlaceKey, string suffix)
        {
            Id = id; Bit = bit; IsPassword = true; SearchX = 0; SearchY = 0;
            PasswordNum = passwordNum; HikuMessageIndex = passwordMsgIndex; MacroPlaceKey = macroPlaceKey; Suffix = suffix ?? "";
        }
    }

    /// <summary>Catalog of the 9 discoverable airship destinations in <c>hiku2100.ebp</c> (no game text stored here).</summary>
    public static class ModAirshipDestinations
    {
        /// <summary>Bitmask of all 9 discoverable destinations in <c>SaveData + 0xc81</c> (<c>hiku2100</c> <c>v3</c>).</summary>
        public const uint AllMask = 0x07f5;

        public static readonly ModAirshipDestination[] All =
        {
            // 6 Search box triggers in hiku2100 (workers 34..39, display X = abs(x), Y = abs(z))
            new ModAirshipDestination("search_1", 0, 14, 60, 14),
            new ModAirshipDestination("search_2", 2, 72, 36, 15),
            new ModAirshipDestination("search_3", 7, 31, 75, 16),
            new ModAirshipDestination("search_4", 8, 35, 58, 17),
            new ModAirshipDestination("search_5", 9, 41, 59, 18),
            new ModAirshipDestination("search_6", 10, 14, 43, 19),
            // 3 Password branches in hiku2100 (l347, l350, l353 -> msgs 8, 9, 10; v3 bits 5, 4, 6 + v5 bits)
            new ModAirshipDestination("password_1", 5, 1, 8, "11.128", ""),
            new ModAirshipDestination("password_2", 4, 2, 9, "11.31", " #1"),
            new ModAirshipDestination("password_3", 6, 3, 10, "11.31", " #2"),
        };

        public static bool TryById(string id, out ModAirshipDestination dest)
        {
            for (int i = 0; i < All.Length; i++)
                if (string.Equals(All[i].Id, id, StringComparison.OrdinalIgnoreCase)) { dest = All[i]; return true; }
            dest = default;
            return false;
        }

        public static bool TryByBit(int bit, out ModAirshipDestination dest)
        {
            for (int i = 0; i < All.Length; i++)
                if (All[i].Bit == bit) { dest = All[i]; return true; }
            dest = default;
            return false;
        }
    }

    /// <summary>Extracts localized destination names and passwords from tagged FFX text lines at runtime.</summary>
    public static class AirshipDestinationText
    {
        /// <summary>
        /// Extracts a clean location name from a <c>scene:hiku2100</c> discovery line (messages 14..19).
        /// When the line highlights the name with <c>{0a:43}...{0a:41}</c> (English), returns the highlighted span;
        /// otherwise strips <c>{...}</c> tags and returns the trimmed first sentence.
        /// </summary>
        public static string ExtractLocatedName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            const string openTag = "{0a:43}", closeTag = "{0a:41}";
            int start = raw.IndexOf(openTag, StringComparison.Ordinal);
            if (start >= 0)
            {
                int from = start + openTag.Length;
                int end = raw.IndexOf(closeTag, from, StringComparison.Ordinal);
                if (end > from)
                {
                    string inner = StripTags(raw.Substring(from, end - from)).Trim();
                    if (inner.Length > 0) return inner;
                }
            }
            string plain = StripTags(raw);
            int nl = plain.IndexOfAny(new[] { '\r', '\n' });
            if (nl >= 0) plain = plain.Substring(0, nl);
            int bang = plain.IndexOfAny(new[] { '!', '\uff01' });
            if (bang > 0) plain = plain.Substring(0, bang);
            return plain.Trim(' ', '\t', '\u00a1', '!', '\uff01', '.', '\u3002');
        }

        /// <summary>Removes <c>{...}</c> FFX text control tags and replaces <c>{c:a}</c> Korean word-space tags with spaces.</summary>
        public static string StripTags(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            var sb = new StringBuilder(raw.Length);
            int i = 0;
            while (i < raw.Length)
            {
                if (raw[i] == '{')
                {
                    int close = raw.IndexOf('}', i + 1);
                    if (close > i)
                    {
                        if (close - i == 5 && string.CompareOrdinal(raw, i, "{c:a}", 0, 5) == 0) sb.Append(' ');
                        i = close + 1;
                        continue;
                    }
                }
                sb.Append(raw[i++]);
            }
            return sb.ToString();
        }
    }

    public sealed partial class ModHost
    {
        private static readonly DynValue AirshipUnavailableAnswer =
            DynValue.NewTuple(DynValue.Nil, DynValue.NewString("airship data is not available in this FFXU"));
        private static readonly DynValue AirshipNoGameAnswer =
            DynValue.NewTuple(DynValue.Nil, DynValue.NewString("no game is loaded"));

        public sealed partial class Mod
        {
            internal int AirshipCacheMask = int.MinValue;
            internal readonly string[] AirshipCacheNames = new string[ModAirshipDestinations.All.Length];
            internal readonly string[] AirshipCachePasswords = new string[3];
            internal DynValue AirshipCacheValue;
        }

        private void Api17(Mod m, Table ffxu)
        {
            var airship = new Table(m.Script);
            airship.Set("destinations", DynValue.NewCallback((c, a) => AirshipDestinationsList(m), "destinations"));
            ffxu.Set("airship", ReadOnly(m, airship, "ffxu.airship"));
        }

        private void Api17Cheats(Mod m, Table cheats)
        {
            cheats.Set("unlock_airship", DynValue.NewCallback((c, a) => UnlockAirship(m, a), "unlock_airship"));
        }

        private void PushState17(Mod m, bool all)
        {
            Flag(m, all, ref m.Pushed.PasswordEntry, _state.PasswordEntry, "password_entry");
        }

        // ---- ffxu.airship.destinations() (API 17, read-only, no cheat gate) -----------------------------------------

        private DynValue AirshipDestinationsList(Mod m)
        {
            if (_services is not IModAirship airship)
                return AirshipUnavailableAnswer;
            int mask = airship.AirshipDestinationsMask();
            if (mask < 0)
                return AirshipNoGameAnswer;

            var all = ModAirshipDestinations.All;
            if (m.AirshipCacheValue != null && m.AirshipCacheMask == mask && AirshipTextUnchanged(m, airship, all))
                return m.AirshipCacheValue;

            var list = new Table(m.Script);
            for (int i = 0; i < all.Length; i++)
            {
                var d = all[i];
                string name = AirshipDestinationName(d);
                m.AirshipCacheNames[i] = name;
                var row = new Table(m.Script);
                row.Set("id", DynValue.NewString(d.Id));
                row.Set("bit", DynValue.NewNumber(d.Bit));
                row.Set("name", DynValue.NewString(name));
                row.Set("method", DynValue.NewString(d.IsPassword ? "password" : "search"));
                if (d.IsPassword)
                {
                    string pw = airship.AirshipPassword(d.PasswordNum) ?? "";
                    if (d.PasswordNum >= 1 && d.PasswordNum <= m.AirshipCachePasswords.Length)
                        m.AirshipCachePasswords[d.PasswordNum - 1] = pw;
                    row.Set("password_num", DynValue.NewNumber(d.PasswordNum));
                    row.Set("password", DynValue.NewString(pw));
                }
                else
                {
                    row.Set("x", DynValue.NewNumber(d.SearchX));
                    row.Set("y", DynValue.NewNumber(d.SearchY));
                }
                row.Set("found", DynValue.NewBoolean((mask & (1 << d.Bit)) != 0));
                list.Set(i + 1, ReadOnly(m, row, "ffxu.airship.destinations[" + (i + 1) + "]"));
            }
            m.AirshipCacheMask = mask;
            m.AirshipCacheValue = ReadOnly(m, list, "ffxu.airship.destinations");
            return m.AirshipCacheValue;
        }

        private bool AirshipTextUnchanged(Mod m, IModAirship airship, ModAirshipDestination[] all)
        {
            for (int i = 0; i < all.Length; i++)
            {
                var d = all[i];
                string name = AirshipDestinationName(d);
                if (!ReferenceEquals(m.AirshipCacheNames[i], name) && !string.Equals(m.AirshipCacheNames[i], name, StringComparison.Ordinal))
                    return false;
                if (d.IsPassword && d.PasswordNum >= 1 && d.PasswordNum <= m.AirshipCachePasswords.Length)
                {
                    string pw = airship.AirshipPassword(d.PasswordNum) ?? "";
                    string prev = m.AirshipCachePasswords[d.PasswordNum - 1];
                    if (!ReferenceEquals(prev, pw) && !string.Equals(prev, pw, StringComparison.Ordinal))
                        return false;
                }
            }
            return true;
        }

        // ---- ffxu.cheats.unlock_airship(which[, done]) (API 17) -----------------------------------------------------

        private DynValue UnlockAirship(Mod m, CallbackArguments a)
        {
            uint mask = ParseAirshipUnlockTarget(a, out DynValue done);
            string what = AirshipUnlockText(mask);
            string refused = CheatGate(m);
            if (refused == null && _services is not IModAirshipCheats) refused = CheatsMissing;
            if (refused == null)
            {
                int waiting = 0;
                foreach (var g in _grants) if (g.Mod == m) waiting++;
                if (waiting >= MaxPendingGrants) refused = $"{MaxPendingGrants} grants are already waiting for the game";
            }
            long ticket = 0;
            if (refused == null)
            {
                ticket = ((IModAirshipCheats)_services).UnlockAirshipDestinations(mask, out string error);
                if (ticket <= 0) refused = string.IsNullOrEmpty(error) ? "the game refused" : error;
            }
            if (refused != null)
            {
                _services.Log(m.Id, $"cheat {what}: refused: {refused}", true);
                _services.Toast(m.Id, Clip($"{m.Name}: {what} refused: {refused}", ToastLength), true);
                return Answer(refused);
            }
            _grants.Add(new PendingGrant { Mod = m, Ticket = ticket, Done = done.IsNil() ? null : done, IsAirship = true });
            return DynValue.True;
        }

        private static uint ParseAirshipUnlockTarget(CallbackArguments a, out DynValue done)
        {
            if (a.Count < 1)
                throw new ScriptRuntimeException("ffxu.cheats.unlock_airship: expected (which[, done])");
            done = a.Count > 1 ? a[1] : DynValue.Nil;
            if (!done.IsNil() && done.Type != DataType.Function && done.Type != DataType.ClrFunction)
                throw new ScriptRuntimeException("ffxu.cheats.unlock_airship: the second argument must be a function");
            var target = a[0];
            if (target.Type == DataType.String && string.Equals(target.String, "all", StringComparison.OrdinalIgnoreCase))
                return ModAirshipDestinations.AllMask;
            if (target.Type == DataType.Table)
            {
                var tbl = target.Table;
                int n = tbl.Length;
                if (n < 1 || n > ModAirshipDestinations.All.Length)
                    throw new ScriptRuntimeException($"ffxu.cheats.unlock_airship: table must contain 1 to {ModAirshipDestinations.All.Length} destinations");
                uint mask = 0;
                for (int i = 1; i <= n; i++) mask |= ResolveAirshipBitMask(tbl.Get(i));
                return mask;
            }
            return ResolveAirshipBitMask(target);
        }

        private static uint ResolveAirshipBitMask(DynValue v)
        {
            if (v.Type == DataType.Number)
            {
                double n = v.Number;
                if (Math.Floor(n) == n && n >= 0 && n <= 15 && ModAirshipDestinations.TryByBit((int)n, out var byBit))
                    return 1u << byBit.Bit;
            }
            if (v.Type == DataType.String && ModAirshipDestinations.TryById(v.String.Trim(), out var byId))
                return 1u << byId.Bit;
            throw new ScriptRuntimeException("ffxu.cheats.unlock_airship: destination must be \"all\", a discoverable id (\"search_1\"..\"password_3\"), or a discoverable bit");
        }

        private string AirshipDestinationName(ModAirshipDestination d)
        {
            if (_services is IModAirship airship)
            {
                string resolved = airship.AirshipDestinationName(d.Bit);
                if (!string.IsNullOrEmpty(resolved)) return resolved;
            }
            return d.IsPassword ? $"Password #{d.PasswordNum}" : $"Search #{d.Bit}";
        }

        private string AirshipUnlockText(uint mask)
        {
            if (mask == ModAirshipDestinations.AllMask) return "unlock all airship destinations";
            var names = new List<string>();
            foreach (var d in ModAirshipDestinations.All)
                if ((mask & (1u << d.Bit)) != 0) names.Add(AirshipDestinationName(d));
            return names.Count == 1
                ? "unlock " + names[0]
                : "unlock " + names.Count + " airship destinations";
        }

        private void AnsweredAirship(PendingGrant g, string json)
        {
            var m = g.Mod;
            JObject result = null;
            try { if (json != null) result = JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException) { result = null; }
            bool ok = result != null && (bool?)result["ok"] == true;
            string error = result == null ? "the game dropped the request" : (string)result["error"] ?? "";

            uint maskAsked = (uint)((int?)result?["mask_asked"] ?? 0);
            uint maskBefore = (uint)((int?)result?["mask_before"] ?? 0);
            uint maskAfter = (uint)((int?)result?["mask_after"] ?? 0);
            uint addedMask = (uint)((int?)result?["added"] ?? 0);
            uint alreadyMask = (uint)((int?)result?["already"] ?? 0);

            int addedCount = 0, alreadyCount = 0;
            var addedNames = new List<string>();
            var alreadyNames = new List<string>();
            foreach (var d in ModAirshipDestinations.All)
            {
                uint bit = 1u << d.Bit;
                if ((addedMask & bit) != 0) { addedCount++; addedNames.Add(AirshipDestinationName(d)); }
                else if ((alreadyMask & bit) != 0) { alreadyCount++; alreadyNames.Add(AirshipDestinationName(d)); }
            }

            string summary;
            if (!ok)
            {
                summary = "refused: " + error;
            }
            else if (addedCount == 0)
            {
                summary = alreadyNames.Count == 1
                    ? alreadyNames[0] + " already unlocked"
                    : $"all {alreadyCount} already unlocked";
            }
            else if (addedCount == 1)
            {
                summary = "unlocked " + addedNames[0];
            }
            else
            {
                summary = $"unlocked {addedCount} destinations ({string.Join(", ", addedNames)})";
            }

            string toastSummary = ok && addedCount > 2
                ? $"unlocked {addedCount} airship destinations"
                : summary;

            _services.Log(m.Id, "cheat unlock airship: " + summary, !ok);
            _services.Toast(m.Id, Clip($"{m.Name}: {toastSummary}", ToastLength), !ok);

            if (g.Done == null || !m.Running) return;
            var t = new Table(m.Script);
            t.Set("ok", DynValue.NewBoolean(ok));
            if (!ok) t.Set("error", DynValue.NewString(error));
            t.Set("mask_asked", DynValue.NewNumber(maskAsked));
            t.Set("mask_before", DynValue.NewNumber(maskBefore));
            t.Set("mask_after", DynValue.NewNumber(maskAfter));
            t.Set("added", DynValue.NewNumber(addedMask));
            t.Set("already", DynValue.NewNumber(alreadyMask));
            t.Set("added_count", DynValue.NewNumber(addedCount));
            t.Set("already_count", DynValue.NewNumber(alreadyCount));
            var unlocked = new Table(m.Script);
            int idx = 0;
            foreach (var d in ModAirshipDestinations.All)
            {
                uint bit = 1u << d.Bit;
                if ((maskAsked & bit) == 0) continue;
                var row = new Table(m.Script);
                row.Set("id", DynValue.NewString(d.Id));
                row.Set("bit", DynValue.NewNumber(d.Bit));
                row.Set("name", DynValue.NewString(AirshipDestinationName(d)));
                row.Set("added", DynValue.NewBoolean((addedMask & bit) != 0));
                unlocked.Set(++idx, DynValue.NewTable(row));
            }
            t.Set("unlocked", DynValue.NewTable(unlocked));
            m.Args1[0] = DynValue.NewTable(t);
            PushState(m);
            Invoke(m, g.Done, m.Args1, EventBudgetMs, "unlock_airship callback");
        }
    }
}
