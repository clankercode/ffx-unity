// FFXU (lane B379, mod-toast-fit): a toast a mod raises itself shows at most one row of the pickup feed, cut at a
// word's end with an ellipsis, and the bundled mods' toast texts fit the row.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using FFXU.Modding;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        /// <summary>grant-ap's name in its mod.toml: the longest of the bundled mods, and the one whose toast B370's
        /// review saw cut mid-word by the feed's own clip.</summary>
        private const string GrantApName = "Grant AP & Spheres";

        /// <summary>grant-ap's toast for AP asked in battle, as its main.lua said it before this lane.</summary>
        private const string GrantApInBattle = GrantApName + ": not in battle (the results pay AP there)";

        // ---- A mod's own toast ------------------------------------------------------------------------------------

        /// <summary>
        /// B370's follow-up (a): the host cut its own refusal toasts to the pickup feed's row, but a mod's
        /// <c>ffxu.ui.toast</c> text went to the row as it was said, and grant-ap's "not in battle (the results pay AP
        /// there)" was cut mid-word by the feed's own clip. A long text is now shown at most one row wide: its first words
        /// and "…", ending at a word's end. A text that leads with the mod's name keeps B370's name rule; a text that fits is
        /// shown whole, as it was said.
        /// </summary>
        [Test]
        public void AModsOwnLongToastIsCutToTheFeedsRowAtAWordsEnd()
        {
            const string id = "talker";
            // what the mod says, each from its own Esc › Mods action
            var said = new (string Where, string Text)[]
            {
                ("grant-ap's toast for AP asked in battle", GrantApInBattle),
                ("a long text that names no mod", "Battle 1 over in 45 s; the party is at 520, 318, 933 and 704 HP, and 2 items dropped"),
                ("one word too wide for the row", "SupercalifragilisticexpialidociousSupercalifragilisticexpialidocious"),
                ("capitals", "A MOD WHOSE TOAST GOES ON AND ON AND ON AND ON AND ON"),
                ("one that fits, the mod's name first", GrantApName + ": not in battle"),
                ("one that fits, without a name", "Battle 1 starts"),
            };
            var lua = new StringBuilder();
            for (int i = 0; i < said.Length; i++)
                lua.Append("ffxu.menu.action('t").Append(i).Append("', 'Go', function() ffxu.ui.toast([==[").Append(said[i].Text)
                    .Append("]==]) end)\n");
            Write(id, lua.ToString(), $"id = \"{id}\"\nname = \"{GrantApName}\"\nversion = \"1.0\"\napi = 12\n");
            var host = Load();
            Assert.That(host.Find(id).Running, Is.True, host.Find(id).Error);

            var problems = new List<string>();
            using (var feed = new FeedMeasure())
            {
                for (int i = 0; i < said.Length; i++)
                {
                    Assert.That(host.RunAction(id, "t" + i), Is.Null, said[i].Where);
                    string toast = LastToast(_services, id);
                    if (said[i].Text.StartsWith(GrantApName + ": ", StringComparison.Ordinal))
                        JudgeNameLed(said[i].Where, GrantApName, said[i].Text.Substring(GrantApName.Length + 2), toast, feed, problems, bold: false);
                    else JudgeOnce(said[i].Where, said[i].Text, toast, feed, problems, bold: false);
                }
            }
            Assert.That(problems, Is.Empty);
        }

        /// <summary>
        /// <paramref name="toast"/> against the rule for one text: it is <paramref name="text"/> as the pickup feed shows
        /// it on one row (<see cref="JudgeCut"/>), and as the feed's own font draws it, it is no wider than a row.
        /// </summary>
        private static void JudgeOnce(string where, string text, string toast, FeedMeasure feed, List<string> problems, bool bold)
        {
            if (toast == null) { problems.Add($"{where}: no toast was shown, wanted '{text}'"); return; }
            JudgeCut(where, text, toast, feed, problems, bold);
            if (toast == text && !feed.Fits(text, bold))
                problems.Add($"{where}: '{text}' is {feed.Width(text, bold):0} px wide, and a pickup feed row shows {PickupFeed.TextMaxWidth:0} px: it should be cut");
            else JudgeRowWidth(where, toast, feed, problems, bold);
        }

        /// <summary>
        /// <paramref name="toast"/> against B370's name rule, for a text that leads with the mod's name: it starts with
        /// the name, cut no shorter than its first four letters; what follows shows whole or as its first words and "…"
        /// (<see cref="JudgeCut"/>); and as the feed's own font draws it, it is no wider than a row.
        /// </summary>
        private static void JudgeNameLed(string where, string name, string what, string toast, FeedMeasure feed, List<string> problems,
            bool bold)
        {
            if (toast == null) { problems.Add($"{where}: no toast was shown, wanted '{name}: {what}'"); return; }
            int colon = toast.IndexOf(": ", StringComparison.Ordinal);
            if (colon < 0) { problems.Add($"{where}: '{toast}' does not say '{name}: …'"); return; }
            string shown = toast.Substring(0, colon);
            string kept = shown.EndsWith("…", StringComparison.Ordinal) ? shown.Substring(0, shown.Length - 1) : shown;
            if (shown != name && !(shown != kept && name.StartsWith(kept, StringComparison.Ordinal) && kept.Length < name.Length
                && kept.Length >= Math.Min(4, name.Length)))
                problems.Add($"{where}: the toast is '{toast}', and does not start with the mod's name '{name}'");
            JudgeCut(where, what, toast.Substring(colon + 2), feed, problems, bold);
            JudgeRowWidth(where, toast, feed, problems, bold);
        }

        /// <summary>
        /// <paramref name="said"/> is <paramref name="text"/> as one row shows it: whole, or its first words and "…". A
        /// cut ends at a word's end; inside a word only when it is one word too wide for the row, or the word's ends before
        /// would show too little of what fits (the host's <c>CutTo</c> keeps 60 % of it).
        /// </summary>
        private static void JudgeCut(string where, string text, string said, FeedMeasure feed, List<string> problems, bool bold)
        {
            const string ellipsis = "…";
            if (said == text) return;
            if (said.Length < 2 || !said.EndsWith(ellipsis, StringComparison.Ordinal))
            { problems.Add($"{where}: '{said}' is not '{text}' whole and does not end with an ellipsis"); return; }
            string kept = said.Substring(0, said.Length - 1);
            if (kept.Length >= text.Length || !text.StartsWith(kept, StringComparison.Ordinal))
            { problems.Add($"{where}: '{said}' is not the start of '{text}'"); return; }
            int at = kept.Length;
            while (at < text.Length && text[at] == ' ') at++;
            if (at >= text.Length) { problems.Add($"{where}: '{said}' cuts '{text}' though what is left fits"); return; }
            if (text[at] == ' ') return;   // a word's end
            int space = text.LastIndexOf(' ', at - 1);
            if (space <= 0) return;   // one word, too wide for the row
            if (Estimate(text.Substring(0, space), bold) >= Estimate(text.Substring(0, at), bold) * 0.6f)
                problems.Add($"{where}: '{said}' is cut inside a word, though '{text.Substring(0, space)}…' would show most of what fits");
        }

        /// <summary>The host's estimate of a toast's width (<see cref="ModHost.ToastWidth"/>), for the row's weight.</summary>
        private static float Estimate(string text, bool bold) => ModHost.ToastWidth(text);

        /// <summary>A toast no wider than a pickup feed's row, as its own font draws it.</summary>
        private static void JudgeRowWidth(string where, string toast, FeedMeasure feed, List<string> problems, bool bold)
        {
            float width = feed.Width(toast, bold);
            if (width > PickupFeed.TextMaxWidth)
                problems.Add($"{where}: '{toast}' is {width:0} px wide, and a pickup feed row shows {PickupFeed.TextMaxWidth:0} px");
        }

        // ---- The bundled mods -------------------------------------------------------------------------------------

        /// <summary>
        /// The toasts a bundled mod builds at run time: by the mod's id and the literal its text starts with, what can
        /// follow it. Primer Helper says why its save scan was refused (the host's own words, <c>ModHost.Api18.cs</c>).
        /// </summary>
        private static readonly Dictionary<(string Mod, string Start), string[]> DynamicToasts =
            new Dictionary<(string, string), string[]>
            {
                [("primer-helper", "Primer Helper: ")] = new[]
                    { "a scan is already running", "primer data is not available in this FFXU", "the scan was refused" },
            };

        private static readonly Regex ToastCall = new Regex(@"ffxu\.ui\.toast\s*\(", RegexOptions.CultureInvariant);

        /// <summary>
        /// Every <c>ffxu.ui.toast</c> call in the bundled mods' Lua, as (mod id, text): a literal as it is written, and for
        /// one built at run time each text <see cref="DynamicToasts"/> knows it can say. A call this test cannot read goes to
        /// <paramref name="problems"/>, so a new one is asked about.
        /// </summary>
        private static List<(string Mod, string Text, string Where)> BundledToasts(List<string> problems)
        {
            var list = new List<(string, string, string)>();
            string mods = Path.Combine(Application.streamingAssetsPath, "mods");
            Assert.That(Directory.Exists(mods), Is.True, "the bundled mods (StreamingAssets/mods)");
            foreach (string file in Directory.GetFiles(mods, "*.lua", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(mods, file);
                string mod = rel.Split(Path.DirectorySeparatorChar)[0];
                string[] lines = File.ReadAllLines(file);
                for (int n = 0; n < lines.Length; n++)
                {
                    foreach (Match call in ToastCall.Matches(lines[n]))
                    {
                        string where = $"{rel}:{n + 1}";
                        string rest = lines[n].Substring(call.Index + call.Length);
                        if (!LuaString(rest, out string literal, out int used))
                        { problems.Add($"{where}: a toast call this test cannot read: {lines[n].Trim()}"); continue; }
                        string after = rest.Substring(used).TrimStart();
                        if (after.StartsWith(")", StringComparison.Ordinal)) { list.Add((mod, literal, where)); continue; }
                        if (!DynamicToasts.TryGetValue((mod, literal), out string[] tails))
                        { problems.Add($"{where}: a toast this test does not know the words of: {lines[n].Trim()}"); continue; }
                        foreach (string tail in tails) list.Add((mod, literal + tail, where));
                    }
                }
            }
            return list;
        }

        /// <summary>The Lua short string ("…" or '…') that <paramref name="s"/> starts with, after spaces, with its escapes
        /// read (<paramref name="used"/> characters); false when it starts with anything else.</summary>
        private static bool LuaString(string s, out string text, out int used)
        {
            text = "";
            int i = 0;
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            used = i;
            if (i >= s.Length || (s[i] != '"' && s[i] != '\'')) return false;
            char quote = s[i++];
            var b = new StringBuilder();
            while (i < s.Length && s[i] != quote)
            {
                char c = s[i++];
                if (c != '\\') { b.Append(c); continue; }
                if (i >= s.Length) return false;
                char e = s[i++];
                switch (e)
                {
                    case 'n': b.Append('\n'); break;
                    case 't': b.Append('\t'); break;
                    case 'r': b.Append('\r'); break;
                    case 'a': b.Append('\a'); break;
                    case 'b': b.Append('\b'); break;
                    case 'f': b.Append('\f'); break;
                    case 'v': b.Append('\v'); break;
                    case '\\':
                    case '"':
                    case '\'': b.Append(e); break;
                    case 'x':
                        if (i + 2 > s.Length || !ushort.TryParse(s.Substring(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort hex))
                            return false;
                        b.Append((char)hex);
                        i += 2;
                        break;
                    case 'z': while (i < s.Length && char.IsWhiteSpace(s[i])) i++; break;
                    default:
                        if (e < '0' || e > '9') return false;   // Lua refuses an escape it does not know
                        int digits = 1;
                        while (digits < 3 && i < s.Length && s[i] >= '0' && s[i] <= '9') { digits++; i++; }
                        if (!int.TryParse(s.Substring(i - digits, digits), NumberStyles.None, CultureInfo.InvariantCulture, out int code) || code > 255)
                            return false;
                        b.Append((char)code);
                        break;
                }
            }
            if (i >= s.Length) return false;
            text = b.ToString();
            used = i + 1;
            return true;
        }

        /// <summary>
        /// B370's follow-up (a), the bundled mods: every toast their Lua can raise shows whole on the pickup feed's row, as
        /// the feed's own font draws it (a mod's toast is drawn regular), or is one this test has listed with how it reads
        /// when cut. Prints each one's width; and every ASCII character's advance as the row draws it, for the host's width
        /// table (<c>ModdingToastWidthTests</c>).
        /// </summary>
        [Test]
        public void EveryBundledToastFitsTheFeedsRow()
        {
            var problems = new List<string>();
            int calls = 0, cut = 0;
            using (var feed = new FeedMeasure())
            {
                foreach (var (mod, text, where) in BundledToasts(problems))
                {
                    calls++;
                    if (feed.Fits(text, false)) continue;
                    cut++;
                    problems.Add($"{where} ({mod}): '{text}' is {feed.Width(text, false):0} px wide, and a pickup feed row shows {PickupFeed.TextMaxWidth:0} px");
                }
                for (int c = 32; c < 127; c++)
                {
                    string twenty = new string((char)c, 20);
                    TestContext.Out.WriteLine($"glyph U+{c:X4} {(char)c} regular {feed.Width(twenty, false) / 20:0.000} bold {feed.Width(twenty, true) / 20:0.000}");
                }
            }
            TestContext.Out.WriteLine($"{calls} toast texts, {cut} cut");
            Assert.That(calls, Is.GreaterThanOrEqualTo(6), "the bundled toast texts this test reads");
            Assert.That(problems, Is.Empty);
        }
    }
}
