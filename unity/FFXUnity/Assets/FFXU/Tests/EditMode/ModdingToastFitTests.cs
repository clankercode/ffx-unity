// FFXU (lane B379, mod-toast-fit): every toast a mod can raise shows at most one row of the pickup feed, cut at a word's
// end with an ellipsis: a mod's own ffxu.ui.toast, a mod that stopped, a refused clip registration, what a cheat did.
// And every toast text of the bundled mods fits the row, or is listed with how it reads cut.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using FFXU.Modding;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        private const string GrantApName = "Grant AP & Spheres";

        /// <summary>grant-ap's toast for AP asked in battle, as its main.lua said it before this lane.</summary>
        private const string GrantApInBattle = GrantApName + ": not in battle (the results pay AP there)";

        /// <summary>What the host keeps of a toast (<c>ModHost.Clip</c>): its first characters and an ellipsis.</summary>
        private static string Clipped(string s, int most) => s == null ? "" : s.Length <= most ? s : s.Substring(0, most - 1) + "…";

        /// <summary>A mod.toml whose mod has the name given (the tests' own <c>Toml</c> names a mod "Mod &lt;id&gt;").</summary>
        private static string Named(string id, string name, int api) =>
            $"id = \"{id}\"\nname = \"{name}\"\nversion = \"1.0\"\napi = {api}\n";

        // ---- A mod's own toast ------------------------------------------------------------------------------------

        /// <summary>
        /// B370's follow-up (a): the host cut its own refusal toasts to the pickup feed's row, but a mod's
        /// <c>ffxu.ui.toast</c> text went to the row as it was said, and grant-ap's "not in battle (the results pay AP
        /// there)" was cut mid-word by the feed's own clip. A long text is now shown at most one row wide: its first words
        /// and "…", ending at a word's end. A text that leads with the mod's name keeps B370's name rule; a text that fits
        /// is shown whole, as it was said; and what was said is kept whole (<see cref="ModHost.ToastWhole"/>).
        /// </summary>
        [Test]
        public void AModsOwnLongToastIsCutToTheFeedsRowAtAWordsEnd()
        {
            const string id = "talker";
            // what the mod says from an action, and how one row of the pickup feed (regular) shows it
            var said = new (string Where, string Text, string Row)[]
            {
                ("grant-ap's toast for AP asked in battle, as it was", GrantApInBattle, "Grant AP &…: not in battle (the results…"),
                ("a long text that names no mod", "Battle 1 over in 45 s; the party is at 520, 318, 933 and 704 HP, and 2 items dropped",
                    "Battle 1 over in 45 s; the party is at 520,…"),
                ("one word too wide for the row", "SupercalifragilisticexpialidociousSupercalifragilisticexpialidocious",
                    "SupercalifragilisticexpialidociousSupercali…"),
                ("capitals", "A MOD WHOSE TOAST GOES ON AND ON AND ON AND ON AND ON", "A MOD WHOSE TOAST GOES ON AND…"),
                ("one that fits, the mod's name first", GrantApName + ": not in battle", GrantApName + ": not in battle"),
                ("one that fits, without a name", "Battle 1 starts", "Battle 1 starts"),
                ("grant-ap's toast for AP asked in battle, as it says it now", "Grant AP & Spheres: not in battle (results pay AP)",
                    "Grant AP &…: not in battle (results pay AP)"),
                ("no text", "", ""),
                ("a text past the 120 characters a toast keeps", new string('w', 130), null),   // by the rule only
            };
            var lua = new StringBuilder();
            for (int i = 0; i < said.Length; i++)
                lua.Append("ffxu.menu.action('t").Append(i).Append("', 'Go', function() ffxu.ui.toast([==[").Append(said[i].Text)
                    .Append("]==]) end)\n");
            Write(id, lua.ToString(), Named(id, GrantApName, 12));
            var host = Load();
            Assert.That(host.Find(id).Running, Is.True, host.Find(id).Error);

            var problems = new List<string>();
            using (var feed = new FeedMeasure())
            {
                for (int i = 0; i < said.Length; i++)
                {
                    Assert.That(host.RunAction(id, "t" + i), Is.Null, said[i].Where);
                    string toast = LastToast(_services, id) ?? "";
                    if (said[i].Row != null && toast != said[i].Row)
                        problems.Add($"{said[i].Where}: the toast is '{toast}', and one row shows '{said[i].Row}'");
                    string kept = Clipped(said[i].Text, ModHost.ToastLength);
                    if (host.ToastWhole(id) != kept)
                        problems.Add($"{said[i].Where}: the toast kept whole is '{host.ToastWhole(id)}', wanted '{kept}'");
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
            if (at >= text.Length) { problems.Add($"{where}: '{said}' cuts '{text}' though what is left fits"); return; }
            if (text[at] == ' ' || text[at] == '\n' || text[at] == '\r') return;   // a word's end, or a line's
            int space = text.LastIndexOf(' ', at - 1);
            if (space <= 0) return;   // one word, too wide for the row
            if (Estimate(text.Substring(0, space), bold) >= Estimate(text.Substring(0, at), bold) * WordKeep)
                problems.Add($"{where}: '{said}' is cut inside a word, though '{text.Substring(0, space)}…' would show most of what fits");
        }

        /// <summary>How much of what fits a cut at a word's end keeps at least, as the host's rule has it.</summary>
        private const float WordKeep = 0.6f;

        /// <summary>The host's estimate of a toast's width (<see cref="ModHost.ToastWidth"/>), for the row's weight.</summary>
        private static float Estimate(string text, bool bold) => ModHost.ToastWidth(text, bold);

        /// <summary>A toast no wider than a pickup feed's row, as its own font draws it.</summary>
        private static void JudgeRowWidth(string where, string toast, FeedMeasure feed, List<string> problems, bool bold)
        {
            float width = feed.Width(toast, bold);
            if (width > PickupFeed.TextMaxWidth)
                problems.Add($"{where}: '{toast}' is {width:0} px wide, and a pickup feed row shows {PickupFeed.TextMaxWidth:0} px");
        }

        // ---- The toasts the host raises for a mod -----------------------------------------------------------------

        /// <summary>
        /// The other toasts a mod can raise, each through the host as a mod meets it: a mod that stops in its update
        /// handler, a clip registration the host refuses, and what the game thread did with a cheat the mod asked for.
        /// Each is cut by the host's rule, fits the pickup feed's row as its own font draws it, and what was said is kept
        /// whole for the Esc › Mods page's note (<see cref="ModHost.ToastWhole"/>).
        /// </summary>
        [Test]
        public void TheToastsTheHostRaisesForAModAreCutToTheFeedsRowToo()
        {
            const string stops = "ffxu.on('update', function() error([==[the update handler could not find the party table it saved at start-up]==]) end)\n";
            // A short name and the longest name of the bundled mods, for each kind of toast
            Write("boss", stops, Named("boss", "boss", 1));
            Write("stoppard", stops, Named("stoppard", GrantApName, 1));
            const string refuses = "ffxu.menu.action('x', 'Go', function() ffxu.anim.override(true, {}) end)\n";
            Write("cap", refuses, Named("cap", "cap", 12));
            Write("clipper", refuses, Named("clipper", GrantApName, 12));
            var svc = new CheatServices { Allowed = true };
            _services = svc;
            Write("ok", "ffxu.log('q:' .. tostring(ffxu.cheats.grant_ap(0, 1000)))", Api12Toml("ok", true));
            var host = Load();
            foreach (string id in new[] { "boss", "stoppard", "cap", "clipper", "ok" })
                Assert.That(host.Find(id).Running, Is.True, id + ": " + host.Find(id).Error);

            var problems = new List<string>();
            using (var feed = new FeedMeasure())
            {
                // Stopped (bold): the mod's name and "stopped", then the error from its start, cut where the row ends.
                // What the host says is "Mod <name> stopped: " and the error's first 120 characters. Lua's error starts
                // with its place ("update: boss/main.lua:(1,34-114): …"), one word too wide for what is left of the row
                host.Fire(ModEvent.Update);
                foreach (var (id, name, row) in new[] { ("boss", "boss", "Mod boss stopped: update:…"), ("stoppard", GrantApName, "Mod Grant AP & Spheres stopped:…") })
                {
                    var m = host.Find(id);
                    Assert.That(m.Running, Is.False, id + " stopped");
                    Assert.That(m.Error, Is.Not.Empty, id + ": why it stopped");
                    string whole = "Mod " + name + " stopped: " + Clipped(m.Error, ModHost.ToastLength);
                    string toast = LastToast(svc, id) ?? "";
                    if (toast != row) problems.Add($"{id} stopped: the toast is '{toast}', and one row shows '{row}'");
                    string kept = Clipped(whole, ModHost.ToastLength);
                    if (host.ToastWhole(id) != kept)
                        problems.Add($"{id} stopped: the toast kept whole is '{host.ToastWhole(id)}', wanted '{kept}'");
                    JudgeOnce(id + " stopped", whole, toast, feed, problems, bold: true);
                }

                // A refused clip registration (bold): the name, the call, then as much of the reason as fits
                const string reason = "ffxu.anim.override: motion must be 'model:number' such as 'c001:0x1040' or a number";
                foreach (var (id, who, row) in new[] { ("cap", "Mod cap", "Mod cap: ffxu.anim.override: motion…"), ("clipper", "Mod " + GrantApName, "Mod Grant AP…: ffxu.anim.override:…") })
                {
                    Assert.That(host.RunAction(id, "x"), Is.Null, id);
                    string toast = LastToast(svc, id);
                    if (toast != row) problems.Add($"{id}: the toast is '{toast}', and one row shows '{row}'");
                    if (host.ToastWhole(id) != who + ": " + reason)
                        problems.Add($"{id}: the toast kept whole is '{host.ToastWhole(id)}', wanted '{who}: {reason}'");
                    JudgeNameLed(id + " refused clip", who, reason, toast, feed, problems, bold: true);
                }

                // What the game thread did with a cheat (regular): what was done, under the mod's name
                host.PollCheats();
                svc.Answers[1] = "{\"ok\":true,\"members\":[{\"chr\":0,\"added\":1000,\"dropped\":0,\"level_before\":3,\"level_after\":5," +
                    "\"ap_before\":10,\"ap_after\":30}]}";
                host.PollCheats();
                const string done = "grant AP Tidus S.Lv 3 → 5 (+1,000 AP)";
                string answer = LastToast(svc, "ok");
                if (answer != "Mod ok: grant AP Tidus S.Lv 3 → 5…") problems.Add($"the grant's toast is '{answer}', and one row shows 'Mod ok: grant AP Tidus S.Lv 3 → 5…'");
                if (host.ToastWhole("ok") != "Mod ok: " + done) problems.Add($"the grant's toast kept whole is '{host.ToastWhole("ok")}', wanted 'Mod ok: {done}'");
                JudgeNameLed("the grant that went through", "Mod ok", done, answer, feed, problems, bold: false);
            }
            Assert.That(problems, Is.Empty);
        }

        /// <summary>
        /// The census of the class, read from the sources: every toast the host shows for a mod comes from one place,
        /// <c>ModHost.Toast(mod, row, error, whole)</c>, and every text it is given was cut by the host first; and the
        /// mod runtime has one way into the pickup feed (lane B544: <c>ModRuntime.Toast</c> hands its row to
        /// <c>Ui.SayModToast</c>, which gives it to <c>ModStopToast.SayToast</c>: into the feed, or into the stop's own
        /// box; each of the three is called from one place). A new call that goes past either fails here.
        /// </summary>
        [Test]
        public void EveryToastTheHostShowsForAModGoesThroughTheHostsCut()
        {
            string runtime = Path.Combine(Application.dataPath, "FFXU", "Runtime");
            string folder = Path.Combine(runtime, "Modding");
            string sayFile = Path.Combine(runtime, "UI", "ModStopToast.cs"); // where a mod's row enters the feed (lane B544)
            const string helper = "private void Toast(Mod m, string row, bool error, string whole = null)";
            const string feedCall = "_services.Toast(";
            const string sayToast = "internal static void SayToast(bool error, bool stopped, PickupFeed? feed, ModStopToast? box, bool rowTaken,";
            const string inTheFeed = "feed?.Add(error ? (byte)10 : (byte)1, 0, 1, row";
            var call = new Regex(@"(?<![\w.])Toast\(m,\s*(?<first>\w+)", RegexOptions.CultureInvariant);
            var row = new Regex(@"\b(?:feed|Pickups)\?\.Add\(", RegexOptions.CultureInvariant);
            var cutBy = new HashSet<string>(StringComparer.Ordinal) { "ModToast", "FitToast", "CheatRefusalToast", "CutTo" };
            var links = new Dictionary<string, int> { { "SayToast(", 0 }, { "SayModToast(", 0 } }; // a declaration and one call each
            int shown = 0, calls = 0, rows = 0;
            var problems = new List<string>();
            foreach (string file in Directory.GetFiles(runtime, "*.cs", SearchOption.AllDirectories))
            {
                string src = File.ReadAllText(file);
                string name = Path.GetFileName(file);
                bool inModding = Path.GetDirectoryName(file) == folder;
                if (inModding && name.StartsWith("ModHost", StringComparison.Ordinal))
                {
                    int at = src.IndexOf(helper, StringComparison.Ordinal);
                    foreach (Match m in Regex.Matches(src, @"_services\.Toast\("))
                    {
                        shown++;
                        if (at < 0 || m.Index != src.IndexOf(feedCall, at, StringComparison.Ordinal))
                            problems.Add($"{name}: a toast is shown from outside {helper}");
                    }
                    foreach (Match m in call.Matches(src))
                    {
                        if (!cutBy.Contains(m.Groups["first"].Value)) problems.Add($"{name}: '{m.Value}' shows a toast the host has not cut");
                        calls++;
                    }
                }
                foreach (string link in new[] { "SayToast(", "SayModToast(" })
                    links[link] += Regex.Matches(src, @"\b" + Regex.Escape(link)).Count;
                if (!inModding && file != sayFile) continue;
                foreach (Match m in row.Matches(src))
                {
                    rows++;
                    if (file != sayFile || m.Index < src.IndexOf(sayToast, StringComparison.Ordinal)
                        || !src.Substring(m.Index, Math.Min(inTheFeed.Length, src.Length - m.Index)).StartsWith(inTheFeed, StringComparison.Ordinal))
                        problems.Add($"{name}: a row of the pickup feed is added outside ModStopToast.SayToast, the mod runtime's one way in");
                }
            }
            TestContext.Out.WriteLine($"{shown} place shows a toast, {calls} calls of it, {rows} way into the feed, "
                + $"{links["SayToast("]} say it, {links["SayModToast("]} hand it on");
            Assert.That(shown, Is.EqualTo(1), "one place shows a toast: the helper");
            Assert.That(calls, Is.EqualTo(7), "a mod's own toast, a stopped mod, a refused clip, a refused cheat, a cheat's two answers, and a shared battle's news (lane B611)");
            Assert.That(rows, Is.EqualTo(1), "the mod runtime's one way into the pickup feed");
            Assert.That(links["SayToast("], Is.EqualTo(2), "ModStopToast.SayToast is declared once and called from the Ui alone (lane B544)");
            Assert.That(links["SayModToast("], Is.EqualTo(2), "Ui.SayModToast is declared once and called from the mod runtime alone (lane B544)");
            Assert.That(problems, Is.Empty);
        }

        // ---- "who: what" on one row -------------------------------------------------------------------------------

        /// <summary>
        /// How a "who: what" toast reads on one row, pinned (<see cref="ModHost.FitToast"/>). B370's rule beside a name
        /// at least <c>NameLeast</c> wide: what is cut first and shows whole when it can, and who is cut to what is left
        /// (a refusal's reason matters more than the mod's name). Lane B379 beside a narrower name, as most mods' are:
        /// the name takes only what it is, and the rest of the row goes to what: B370's rule kept 110 px for it
        /// although it is narrower than that.
        /// </summary>
        [Test]
        public void AWhoWhatToastKeepsTheNameRuleAndLeavesTheRowToWhatBesideANarrowName()
        {
            const string anim = "ffxu.anim.override: motion must be 'model:number' such as 'c001:0x1040' or a number";
            var read = new (string Who, string What, bool Bold, string Row)[]
            {
                // B370's rule
                ("Mod plain-cprim", "not a cheat mod", true, "Mod plain-cprim: not a cheat mod"),
                (GrantApName, "nothing new in saves", true, "Grant AP &…: nothing new in saves"),
                ("Mod " + GrantApName, anim, true, "Mod Grant AP…: ffxu.anim.override:…"),   // three more letters of the name since the bold table is each letter's own
                ("Mod cap", "no such party member (mask 0x80; members are 0 Tidus .. 6 Rikku)", true, "Mod cap: no such party member…"),
                // B379: the same call refused for a narrow name, and a grant's answer under one
                ("Mod cap", anim, true, "Mod cap: ffxu.anim.override: motion…"),
                ("Mod ok", "grant AP Tidus S.Lv 3 → 5 (+1,000 AP)", false, "Mod ok: grant AP Tidus S.Lv 3 → 5…"),
                (GrantApName, "not in battle", false, "Grant AP & Spheres: not in battle"),
                (GrantApName, "grant 99 Power Spheres", false, "Grant AP &…: grant 99 Power Spheres"),
            };
            var problems = new List<string>();
            using (var feed = new FeedMeasure())
            {
                foreach (var (who, what, bold, row) in read)
                {
                    string toast = ModHost.FitToast(who, what, bold);
                    if (toast != row) problems.Add($"'{who}: {what}': the toast is '{toast}', and one row shows '{row}'");
                    JudgeNameLed($"'{who}: {what}'", who, what, toast, feed, problems, bold);
                }
                // The refusals B370 builds are the same toasts
                if (ModHost.CheatRefusalToast("plain-cprim", ModHost.CheatsNotAsked) != "plain-cprim: not a cheat mod")
                    problems.Add("CheatRefusalToast no longer fits its toast");
                if (ModHost.CheatRefusalToast(GrantApName, ModHost.NothingNewReason) != "Grant AP &…: nothing new in saves")
                    problems.Add("CheatRefusalToast no longer fits its toast");

                // A mod's own toast (<see cref="ModHost.ModToast"/>): the name rule when it leads with the mod's own name,
                // the row's cut when it leads with another mod's, or with none; and where a line break or a tab is in it
                var own = new (string Name, string Text, string Row)[]
                {
                    (GrantApName, GrantApInBattle, "Grant AP &…: not in battle (the results…"),
                    ("Mod talker", GrantApInBattle, "Grant AP & Spheres: not in battle (the…"),
                    (GrantApName, GrantApName + ":", GrantApName + ":"),
                    (GrantApName, null, ""),
                    (GrantApName, "   ", "   "),
                    // A pickup feed row is one line: a first line that fits ends in an ellipsis where the second begins
                    (GrantApName, "Saved the game now, autosave 14.\nSupercalifragilisticexpialidociousSupercalifragilisticexpialidocious",
                        "Saved the game now, autosave 14.…"),
                    (GrantApName, "A first line that goes on and on and on and on and on and on\nsecond line",
                        "A first line that goes on and on and on…"),
                    // A tab is wider than a letter: it is counted, and stays in the text
                    (GrantApName, "Tabs\there\tand\tthere keep going on and on past the row's end, surely they do",
                        "Tabs\there\tand\tthere keep going…"),
                };
                foreach (var (name, text, row) in own)
                {
                    string toast = ModHost.ModToast(name, text);
                    if (toast != row) problems.Add($"'{name}' saying '{text}': the toast is '{toast}', and one row shows '{row}'");
                }
            }
            Assert.That(problems, Is.Empty);
        }

        // ---- The width of a regular row ---------------------------------------------------------------------------

        /// <summary>
        /// The host estimates a toast's width instead of measuring it (<see cref="ModHost.ToastWidth"/>: it has no
        /// font). A mod's own toast and a grant's answer are drawn regular, each letter 1.25 px narrower than the bold
        /// table of B370 says (lane B379 has a regular table for them). The estimate must never be under what the pickup
        /// feed's row draws, or a toast it lets through would be cut by the row; and not far over, or toasts are cut for
        /// nothing. Held to the feed's own font on every ASCII character and on words of every letter.
        /// </summary>
        [Test]
        public void TheHostsRegularToastWidthIsNeverUnderWhatTheFeedDraws()
        {
            var under = new List<string>();
            var over = new List<string>();
            var wider = new List<string>();
            const float slack = 0.26f;   // the table rounds each character up to a quarter pixel
            using (var feed = new FeedMeasure())
            {
                // every ASCII character from '!' to '~', twenty times over
                for (int c = 33; c < 127; c++)
                {
                    string twenty = new string((char)c, 20);
                    JudgeGlyph(((char)c).ToString(), feed.Width(twenty, false) / 20, ModHost.ToastWidth(twenty, false) / 20, slack, under, over);
                }
                // The space: a row collapses a run of spaces, so it is measured between letters
                const string spaced = "n n n n n n n n n n", plain = "nnnnnnnnnn";
                JudgeGlyph("space", (feed.Width(spaced, false) - feed.Width(plain, false)) / 9, ModHost.ToastWidth(" ", false), slack, under, over);

                // Words of every letter (B370's alphabet, another seed), with B370's tolerances
                var random = new System.Random(379);
                const string letters = "abcdefghij klmnopqrstuvwxyzABC DEFGHIJKLMNOPQRSTUVWXYZ0123456789&.,'-";
                for (int i = 0; i < 240; i++)
                {
                    int length = 4 + random.Next(40);
                    var chars = new char[length];
                    for (int j = 0; j < length; j++) chars[j] = letters[random.Next(letters.Length)];
                    string text = new string(chars).Trim();
                    if (text.Length == 0) continue;
                    float real = feed.Width(text, false), estimate = ModHost.ToastWidth(text, false);
                    if (estimate < real - 1f) under.Add($"'{text}': estimated {estimate:0.0} px, drawn {real:0} px");
                    else if (estimate > real * 1.1f + 6f) over.Add($"'{text}': estimated {estimate:0.0} px, drawn {real:0} px");
                }

                // Outside ASCII every character counts as a wide capital's (B370's rule), the ellipsis the cut adds too.
                // Pinned for the signs a toast meets; the rest are printed to be asked about.
                const string signs = "…éö×→–\u2019テ🎉ｱ";   // the ellipsis, accents, a times sign, an arrow, a dash, a right quote
                for (int i = 0; i < signs.Length; i += char.IsSurrogatePair(signs, i) ? 2 : 1)
                {
                    string sign = char.IsSurrogatePair(signs, i) ? signs.Substring(i, 2) : signs[i].ToString();
                    float real = feed.Width("ab" + sign + "cd", false) - feed.Width("abcd", false);
                    float estimate = ModHost.ToastWidth(sign, false);
                    TestContext.Out.WriteLine($"sign U+{char.ConvertToUtf32(signs, i):X4} drawn {real:0.00} px, counted {estimate:0.00} px");
                    if (!char.IsSurrogatePair(signs, i) && i < 6 && real > estimate + 1f)
                        wider.Add($"U+{char.ConvertToUtf32(signs, i):X4}: drawn {real:0.00} px, counted {estimate:0.00} px");
                }
                // A tab is drawn wider than any letter, so the host counts it as one. A line break counts as a space's
                // width: the row is one line, and a toast too wide for it ends at a line break before it goes past one
                // (pinned by AWhoWhatToastKeepsTheNameRuleAndLeavesTheRowToWhatBesideANarrowName)
                string broken = "ab\ncd", tabbed = "ab\tcd", withSpace = "ab cd", none = "abcd";
                foreach (bool weight in new[] { false, true })
                {
                    float tabReal = feed.Width(tabbed, weight) - feed.Width(none, weight);
                    float tabCounted = ModHost.ToastWidth(tabbed, weight) - ModHost.ToastWidth(none, weight);
                    if (tabCounted < tabReal - 0.02f)
                        wider.Add($"a tab, {(weight ? "bold" : "regular")}: drawn {tabReal:0.00} px, counted {tabCounted:0.00} px");
                }
                TestContext.Out.WriteLine($"a line break: '{broken}' drawn {feed.Width(broken, false):0.00} px, counted {ModHost.ToastWidth(broken, false):0.00} px; "
                    + $"a tab: drawn {feed.Width(tabbed, false):0.00} px, counted {ModHost.ToastWidth(tabbed, false):0.00} px; a space: drawn {feed.Width(withSpace, false):0.00} px; "
                    + $"none: {feed.Width(none, false):0.00} px");
            }
            Assert.That(under, Is.Empty, "the estimate is under what the row draws");
            Assert.That(over, Is.Empty, "the estimate is far over what the row draws");
            Assert.That(wider, Is.Empty, "a sign is drawn wider than the host counts it");
        }

        /// <summary>
        /// The same for a bold row (review of lane B379). An error's toast is drawn bold, and its words are the host's
        /// own or a mod's: a stopped mod's error, a refused call's reason. Lane B370's bold table rounded each character
        /// up to the widest of its class and was held to the row on whole toasts only: it was under on a space and on a
        /// backslash (a bold toast of many backslashes that fit by the count was cut again by the row) and a tenth over
        /// on letters (a name was cut where it fit). Now each bold character is held to the row's as the regular one is.
        /// </summary>
        [Test]
        public void TheHostsBoldToastWidthMatchesWhatTheFeedDraws()
        {
            var under = new List<string>();
            var over = new List<string>();
            var wider = new List<string>();
            const float slack = 0.26f;   // the table rounds each character up to a quarter pixel
            using (var feed = new FeedMeasure())
            {
                for (int c = 33; c < 127; c++)
                {
                    string twenty = new string((char)c, 20);
                    JudgeGlyph(((char)c).ToString(), feed.Width(twenty, true) / 20, ModHost.ToastWidth(twenty, true) / 20, slack, under, over);
                }
                // The space: a row collapses a run of spaces, so it is measured between letters
                const string spaced = "n n n n n n n n n n", plain = "nnnnnnnnnn";
                float real = (feed.Width(spaced, true) - feed.Width(plain, true)) / 9, estimate = ModHost.ToastWidth(" ", true);
                TestContext.Out.WriteLine($"a bold space: drawn {real:0.000} px, counted {estimate:0.000} px");
                JudgeGlyph("space", real, estimate, slack, under, over);

                // Words of every letter (B370's alphabet, another seed), with B370's tolerances
                var random = new System.Random(380);
                const string letters = "abcdefghij klmnopqrstuvwxyzABC DEFGHIJKLMNOPQRSTUVWXYZ0123456789&.,'-";
                for (int i = 0; i < 240; i++)
                {
                    int length = 4 + random.Next(40);
                    var chars = new char[length];
                    for (int j = 0; j < length; j++) chars[j] = letters[random.Next(letters.Length)];
                    string text = new string(chars).Trim();
                    if (text.Length == 0) continue;
                    float drawn = feed.Width(text, true), counted = ModHost.ToastWidth(text, true);
                    if (counted < drawn - 1f) under.Add($"'{text}': estimated {counted:0.0} px, drawn {drawn:0} px");
                    else if (counted > drawn * 1.1f + 6f) over.Add($"'{text}': estimated {counted:0.0} px, drawn {drawn:0} px");
                }

                // A tab is drawn wider than any letter, so the host counts it as one
                const string tabbed = "ab\tcd", none = "abcd";
                float tabReal = feed.Width(tabbed, true) - feed.Width(none, true);
                float tabCounted = ModHost.ToastWidth(tabbed, true) - ModHost.ToastWidth(none, true);
                if (tabCounted < tabReal - 0.02f) wider.Add($"a tab: drawn {tabReal:0.00} px, counted {tabCounted:0.00} px");
            }
            foreach (string line in under.Concat(over).Concat(wider)) TestContext.Out.WriteLine(line);
            Assert.That(under, Is.Empty, "the bold estimate is under what the row draws");
            Assert.That(over, Is.Empty, "the bold estimate is far over what the row draws");
            Assert.That(wider, Is.Empty, "a tab is drawn wider than the host counts it");
        }

        /// <summary>
        /// A toast the host cut to the row is no wider than the row as its own font draws it, for any words: each kind
        /// the host shows, bold and regular, over texts built to be hard to estimate (many spaces, many backslashes, wide
        /// capitals, one long word, digits and signs), judged by the drawn width and not by the estimate, and each read
        /// as a cut: an ellipsis at a word's end, or inside one word too wide for the row.
        /// </summary>
        [Test]
        public void ACutToastFitsTheRowAsItsFontDrawsItWhateverItsLetters()
        {
            var random = new System.Random(381);
            var problems = new List<string>();
            string[] seeds =
            {
                "a b c d e f g h i j k l m n o p q r s t u v w x y z A B C D E F G H I J K L M N O P Q R",
                "\\ \\ \\ \\ \\ \\ \\ \\ \\ \\ \\ \\ \\ \\ \\ \\ \\ \\ \\ \\ \\ \\ \\ \\ \\ \\ \\ \\ \\ \\ \\ \\ \\",
                "Wmwm Wmwm Wmwm Wmwm Wmwm Wmwm Wmwm Wmwm Wmwm Wmwm Wmwm Wmwm Wmwm Wmwm Wmwm Wmwm",
                "Supercalifragilisticexpialidocious Supercalifragilisticexpialidocious Supercalifragilisticexpialidocious",
                "TkMsImportantSet failed: 0x00012345; the update handler could not find the party table it saved at start-up",
                "WWWW WWWWW WmWmWmWmWmWmWmWmWmWmWmWmWmWmWmWmWmWmWmWmWmWmWmWmWmWmWmWmWmWmWmWmWmWmWmWm",
            };
            int cut = 0;
            using (var feed = new FeedMeasure())
            {
                for (int i = 0; i < 300; i++)
                {
                    // a stretch of a seed, 20 to 100 characters, in a row drawn bold or regular, with a name in front
                    // every third time (a "who: what" toast), else as a mod's own toast
                    string seed = seeds[random.Next(seeds.Length)];
                    int at = random.Next(seed.Length / 2), length = 20 + random.Next(80);
                    string words = seed.Substring(at, Math.Min(length, seed.Length - at));
                    bool bold = i % 2 == 0, named = i % 3 == 0;
                    string name = bold ? "Mod " + (i % 4 == 0 ? "cap" : GrantApName) : GrantApName;
                    string where = $"({(bold && named ? "bold" : "regular")}) '{words}'";
                    if (!named)
                    {
                        // a mod's own toast is always drawn regular
                        string toast = ModHost.ModToast(GrantApName, words);
                        if (toast != words) cut++;
                        JudgeOnce(where, words, toast, feed, problems, bold: false);
                        continue;
                    }
                    string row = ModHost.FitToast(name, words, bold);
                    if (row != name + ": " + words) cut++;
                    JudgeNameLed(where, name, words, row, feed, problems, bold);
                }
            }
            TestContext.Out.WriteLine($"{300} toasts, {cut} of them cut");
            Assert.That(cut, Is.GreaterThan(100), "most of these texts are too wide for the row");
            Assert.That(problems, Is.Empty);
        }

        /// <summary>One character's advance: the host's estimate against the row's, to a quarter pixel.</summary>
        private static void JudgeGlyph(string what, float real, float estimate, float slack, List<string> under, List<string> over)
        {
            if (estimate < real - 0.02f) under.Add($"'{what}': estimated {estimate:0.000} px, drawn {real:0.000} px");
            else if (estimate > real + slack) over.Add($"'{what}': estimated {estimate:0.000} px, drawn {real:0.000} px");
        }

        // ---- The bundled mods -------------------------------------------------------------------------------------

        /// <summary>What the Jecht Spheres mod's count can be (lane B477; ten since B485): n of the ten spheres, none to all.</summary>
        private static readonly string[] JechtCounts = Enumerable.Range(0, 11).Select(n => n + "/10").ToArray();

        /// <summary>
        /// The toasts a bundled mod builds at run time: by the mod's id and the literal its text starts with, what can
        /// follow it. Primer Helper says why its save scan was refused (the host's own words, <c>ModHost.Api18.cs</c>).
        /// </summary>
        private static readonly Dictionary<(string Mod, string Start), string[]> DynamicToasts =
            new Dictionary<(string, string), string[]>
            {
                [("jecht-spheres", "Jecht Sphere ")] = JechtCounts,
                [("primer-helper", "Primer Helper: ")] = new[]
                    { "a scan is already running", "primer data is not available in this FFXU", "the scan was refused" },
                [("smart-autobattle", "Smarter Autobattle: profile ")] = new[] { "default", "steal-first", "boss-safe", "plain" },
                [("smart-autobattle", "Smarter Autobattle: reloaded ")] = new[] { "default", "steal-first" },
                [("smart-autobattle", "Smarter Autobattle: added ")] = new[] { "chest_steal", "rikku_mug", "wakka_flyer", "auron_armored" },
                [("smart-autobattle", "Smarter Autobattle: profile has ")] = new[] { "1 bad line", "12 bad lines" },
                [("smart-autobattle", "Smarter Autobattle: new profile ")] = new[] { "profile-1", "profile-1-2" },
                [("smart-autobattle", "Smarter Autobattle: exported ")] = new[] { "default", "profile-1" },
                [("smart-autobattle", "Autobattle: imported ")] = new[] { "friend", "friend-2", "profile-1-2" },
                // the start refusals, and (lane B564) the item-count stop, the second call with this prefix:
                // "<item> ×<count>", up to the longest item name the row must still hold whole
                [("smart-autobattle", "Auto-run Until: ")] = new[]
                {
                    "in battle", "a menu or cutscene is open", "no player control",
                    "some-mod has the loop", "in a cutscene", "Remedy ×20", "Magic Defense Sphere ×99",
                },
                [("walk-model", "Walking as: ")] = new[]
                {
                    "Story (Tidus)", "Yuna", "Yuna: wedding dress", "Yuna: FFX-2 Gunner", "Auron", "Wakka", "Lulu", "Kimahri",
                    "Rikku", "Rikku: FFX-2 Thief",
                },
                // what ended walking as somebody (lib/possess.lua: every reason step_out is given)
                [("multiplayer", "Multiplayer: you are yourself again. ")] = new[]
                    { "They had something else to do.", "Somebody else walks as them now.", "Somebody talks with them." },
                // why nobody can be walked as (lib/possess.lua: what step_in, nearest, not_now and unfit answer)
                [("multiplayer", "Multiplayer: ")] = new[]
                {
                    "You are in no room.", "Not now.", "Nobody is near enough.", "Somebody else walks as them already.",
                    "Nobody can walk as them.", "They are not to be seen.", "They play a part in a scene.", "They are busy.",
                    "The game does not hide your own character.",
                },
                // the fiend a hunter carries (lib/extras.lua): without a name (the widest), and two long ones
                [("multiplayer", "Multiplayer: you bring ")] = new[]
                    { "whatever lives here.", "Master Tonberry.", "Great Malboro." },
                // the keys lib/marks.lua got: its first choice, its second, one of the two, and the player's own from
                // settings.toml, by their Input System names up to the longest
                [("multiplayer", "Multiplayer keys: ")] = new[]
                {
                    "ping [,], waypoint [;]", "ping [9], waypoint [0]", "waypoint [0]",
                    "ping [NumpadMultiply], waypoint [NumpadDivide]",
                },
            };

        /// <summary>A player's name as wide as the lobby's field takes one (24 letters, lib/lobby.lua).</summary>
        private const string WideName = "WWWWWWWWWWWWWWWWWWWWWWWW";

        /// <summary>
        /// The toasts whose whole text comes in a variable: by the file and the variable's name, what it can hold. A call
        /// with any other variable is a problem, and a second one with a variable listed here changes the pinned count.
        /// What this cannot see is a new text given to a variable: whoever adds one to these sources adds it here.
        /// </summary>
        private static readonly Dictionary<(string File, string Variable), string[]> NamedVariableToasts =
            new Dictionary<(string, string), string[]>
            {
                // lib/handover.lua's news() is toasted only when it made us the host, and says one thing then
                [("multiplayer/main.lua", "news")] = new[] { "You host the room now." },
                // What lib/battle.lua says, but for what FFXU has told already ("This battle is yours alone: ...", "You play
                // on alone: ..."). A reason of FFXU's own stands for all of its kind; a name is a short one or the widest.
                [("multiplayer/main.lua", "text")] = new[]
                {
                    // look_around: who or what keeps the room from sharing battles (lib/battle_proto.lua's bars; arm's refusal)
                    "Battles are not shared: Yuna does not play FFXU.",
                    "Battles are not shared: Yuna's FFXU cannot share battles.",
                    "Battles are not shared: Yuna's FFXU has no fiend seats.",
                    "Battles are not shared: Yuna's FFXU cannot share Overdrives.",
                    "Battles are not shared: your FFXU cannot share Overdrives.",
                    "Battles are not shared: your game has not read its battle data yet.",
                    "Battles are not shared: Yuna's game has not read its battle data yet.",
                    "Battles are not shared: Yuna's game data is not the same as yours.",
                    "Battles are not shared: Supercharge is on.",
                    "Battles are not shared: the file mod Hard mode replaces game files.",
                    "Battles are not shared: " + WideName + " does not play FFXU.",
                    // read_start, apply, alone: a battle of the host's that is not played here
                    "No shared battle: it is another battle's.",
                    "No shared battle: it has rules this version does not play.",
                    "No shared battle: it lacks the rules that keep the games equal.",
                    "No shared battle: this game does not play by the rules 0x02.",
                    "No shared battle: a player commands monsters.",
                    "No shared battle: its Overdrives cannot be shared: the game is not running.",
                    "No shared battle: a shared battle runs.",
                    "No shared battle: too late: it came too late.",
                    "No shared battle: the host left.",
                    "No shared battle: the host left the battle.",
                    "No shared battle: the host's game sends too much.",
                    "No shared battle: your game is too far behind the others.",
                    "No shared battle: FFXU shares no battles any more.",
                    "No shared battle: the host is gone.",
                    "No shared battle: you are out of the room.",
                    "No shared battle: you left the shared battle.",
                    "No shared battle: too much waits to be sent or read.",
                    "No shared battle: Yuna ended the shared battle.",
                    "No shared battle: " + WideName + " ended the shared battle.",
                    // departed, host_deadlines: a player is out of it (the reasons are lib/battle_proto.lua's WHY)
                    "Yuna left.", "Yuna left: the host plays for them.",
                    "Yuna left the battle: the host plays for them.",
                    "Yuna was not in the field: the host plays for them.",
                    "Yuna came too late: the host plays for them.",
                    "Yuna lost the battle's end: the host plays for them.",
                    "Yuna could not load it: the host plays for them.",
                    "Yuna never heard the host's go: the host plays for them.",
                    "Yuna waited too long for the host: the host plays for them.",
                    "Yuna cannot play it: the host plays for them.",
                    "Yuna sends too much: the host plays for them.",
                    "Yuna does not answer.", "Yuna does not answer: the host plays for them.",
                    WideName + " does not answer: the host plays for them.",
                    // hear.seat: who plays for whom now
                    "You were too late: you watch.", "You were too late: the host plays for you, and you watch.",
                    "The fiends act on their own now.", "Yuna plays Tidus's fiends now.",
                    WideName + " plays " + WideName + "'s fiends now.",
                    // the rest: our own time, our own save, and games that are not the same any more
                    "Your time is up: your character acts on instinct.", "Your time is up: your fiend acts on instinct.",
                    "Your own save is back.", "Your own save is back, with 250 gil won.",
                    "Your own save is back, with 999999999 gil won.",
                    "The host's game sends too much.", "Your game is too far behind the others.",
                    "Out of step since turn 4: the games no longer show the same battle. The host's result counts.",
                    "The games ended this battle differently: the host's result counts.",
                },
                // What lib/duel_fight.lua tells the player (its tell_player). A reason of FFXU's own stands for all of its kind.
                [("multiplayer/main.lua", "duel_news")] = new[]
                {
                    // begin: the challenger's Start is not made or not played (ModHost.Duel.cs, SharedBattle.Duel.cs, PvpStart.cs)
                    "The duel could not start: in a battle.", "The duel could not start: a menu is open.",
                    "The duel could not start: there is no player character.",
                    "The duel could not start: the game is not running.",
                    "The duel could not start: a shared battle runs.",
                    "The duel could not start: the last shared battle is not over yet.",
                    "The duel could not start: the live save is another player's.",
                    "The duel could not start: this mod does not hold the shared battle.",
                    "The duel could not start: the mod has no open link (ffxu.net.connect).",
                    "The duel could not start: Supercharge is on.",
                    "The duel could not start: the file mod Hard mode replaces game files.",
                    "The duel could not start: this game cannot play duels.",
                    "The duel could not start: this FFXU cannot share Overdrives.",
                    "The duel could not start: character 3 has another weapon now.",
                    // split, tell_instinct, tick: while it is fought
                    "Out of step since turn 4: the two games no longer show the same duel.",
                    "Your time is up: your character acts on instinct.",
                    "You are out of the duel: its Overdrives are not shared any more.",
                },
            };

        /// <summary>
        /// The toasts whose text starts with an expression, a player's name: by the file and the call's whole argument as it is
        /// written, what it can say. Any other argument is a problem, one with other words after the same name too.
        /// </summary>
        private static readonly Dictionary<(string File, string Argument), string[]> NameFirstToasts =
            new Dictionary<(string, string), string[]>
            {
                // a challenge: a short name, the widest, and what lib/duel_ui.lua calls a player whose name it never had
                [("multiplayer/lib/duel_ui.lua", "self:name(what.other) .. \" challenges you to a duel.\"")] = new[]
                {
                    "Yuna challenges you to a duel.", "The other player challenges you to a duel.",
                    WideName + " challenges you to a duel.",
                },
            };

        /// <summary>
        /// The bundled toast texts that are cut, with how the row shows them. Each reads well enough to stay as it is:
        /// the first's reason shows whole beside the start of the mod's name; the second cannot be said in this FFXU (its
        /// reason is the host's for a runtime without primer data, and <c>ModRuntime</c> has them). Multiplayer's start with what
        /// happened, and a long reason or name after it is cut: what a shared battle said is whole in the mod's window and in
        /// the log, and the Mods page's output box has the last toast whole (<see cref="ModHost.ToastOutput"/>).
        /// </summary>
        private static readonly Dictionary<string, string> CutAndListed = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Grant AP & Spheres: not in battle (results pay AP)"] = "Grant AP &…: not in battle (results pay AP)",
            ["Primer Helper: primer data is not available in this FFXU"] = "Primer…: primer data is not available…",
            ["Multiplayer: you are yourself again. They had something else to do."] =
                "Multiplayer: you are yourself again. They…",
            ["Multiplayer: you are yourself again. Somebody else walks as them now."] =
                "Multiplayer: you are yourself again.…",
            ["Multiplayer: you are yourself again. Somebody talks with them."] = "Multiplayer: you are yourself again.…",
            ["Multiplayer: Somebody else walks as them already."] = "Multiplayer: Somebody else walks as…",
            ["Multiplayer: The game does not hide your own character."] = "Multiplayer: The game does not hide your…",
            ["Multiplayer keys: ping [NumpadMultiply], waypoint [NumpadDivide]"] =
                "Multiplayer keys: ping [NumpadMultiply],…",
            ["Battles are not shared: Yuna does not play FFXU."] = "Battles are not shared: Yuna does not…",
            ["Battles are not shared: Yuna's FFXU cannot share battles."] = "Battles are not shared: Yuna's FFXU…",
            ["Battles are not shared: Yuna's FFXU has no fiend seats."] = "Battles are not shared: Yuna's FFXU has…",
            ["Battles are not shared: Yuna's FFXU cannot share Overdrives."] = "Battles are not shared: Yuna's FFXU…",
            ["Battles are not shared: your FFXU cannot share Overdrives."] = "Battles are not shared: your FFXU cannot…",
            ["Battles are not shared: your game has not read its battle data yet."] =
                "Battles are not shared: your game has not…",
            ["Battles are not shared: Yuna's game has not read its battle data yet."] =
                "Battles are not shared: Yuna's game has…",
            ["Battles are not shared: Yuna's game data is not the same as yours."] =
                "Battles are not shared: Yuna's game data…",
            ["Battles are not shared: the file mod Hard mode replaces game files."] =
                "Battles are not shared: the file mod Hard…",
            ["Battles are not shared: " + WideName + " does not play FFXU."] = "Battles are not shared: WWWWWWWW…",
            ["No shared battle: it has rules this version does not play."] = "No shared battle: it has rules this version…",
            ["No shared battle: it lacks the rules that keep the games equal."] =
                "No shared battle: it lacks the rules that…",
            ["No shared battle: this game does not play by the rules 0x02."] = "No shared battle: this game does not play…",
            ["No shared battle: a player commands monsters."] = "No shared battle: a player commands…",
            ["No shared battle: its Overdrives cannot be shared: the game is not running."] =
                "No shared battle: its Overdrives cannot…",
            ["No shared battle: the host's game sends too much."] = "No shared battle: the host's game sends…",
            ["No shared battle: your game is too far behind the others."] = "No shared battle: your game is too far…",
            ["No shared battle: FFXU shares no battles any more."] = "No shared battle: FFXU shares no battles…",
            ["No shared battle: too much waits to be sent or read."] = "No shared battle: too much waits to be…",
            ["No shared battle: Yuna ended the shared battle."] = "No shared battle: Yuna ended the shared…",
            ["No shared battle: " + WideName + " ended the shared battle."] = "No shared battle: WWWWWWWWWW…",
            ["Yuna was not in the field: the host plays for them."] = "Yuna was not in the field: the host plays…",
            ["Yuna lost the battle's end: the host plays for them."] = "Yuna lost the battle's end: the host plays…",
            ["Yuna could not load it: the host plays for them."] = "Yuna could not load it: the host plays for…",
            ["Yuna never heard the host's go: the host plays for them."] = "Yuna never heard the host's go: the host…",
            ["Yuna waited too long for the host: the host plays for them."] = "Yuna waited too long for the host: the…",
            ["Yuna sends too much: the host plays for them."] = "Yuna sends too much: the host plays for…",
            ["Yuna does not answer: the host plays for them."] = "Yuna does not answer: the host plays for…",
            [WideName + " does not answer: the host plays for them."] = "WWWWWWWWWWWWWWWWW…",
            ["You were too late: the host plays for you, and you watch."] = "You were too late: the host plays for you,…",
            [WideName + " plays " + WideName + "'s fiends now."] = "WWWWWWWWWWWWWWWWW…",
            ["Your time is up: your character acts on instinct."] = "Your time is up: your character acts on…",
            ["Your own save is back, with 999999999 gil won."] = "Your own save is back, with 999999999…",
            ["Out of step since turn 4: the games no longer show the same battle. The host's result counts."] =
                "Out of step since turn 4: the games no…",
            ["The games ended this battle differently: the host's result counts."] =
                "The games ended this battle differently:…",
            ["The duel could not start: there is no player character."] = "The duel could not start: there is no…",
            ["The duel could not start: the game is not running."] = "The duel could not start: the game is not…",
            ["The duel could not start: a shared battle runs."] = "The duel could not start: a shared battle…",
            ["The duel could not start: the last shared battle is not over yet."] =
                "The duel could not start: the last shared…",
            ["The duel could not start: the live save is another player's."] = "The duel could not start: the live save is…",
            ["The duel could not start: this mod does not hold the shared battle."] =
                "The duel could not start: this mod does…",
            ["The duel could not start: the mod has no open link (ffxu.net.connect)."] =
                "The duel could not start: the mod has no…",
            ["The duel could not start: the file mod Hard mode replaces game files."] =
                "The duel could not start: the file mod…",
            ["The duel could not start: this game cannot play duels."] = "The duel could not start: this game…",
            ["The duel could not start: this FFXU cannot share Overdrives."] = "The duel could not start: this FFXU…",
            ["The duel could not start: character 3 has another weapon now."] = "The duel could not start: character 3 has…",
            ["Out of step since turn 4: the two games no longer show the same duel."] =
                "Out of step since turn 4: the two games…",
            ["You are out of the duel: its Overdrives are not shared any more."] =
                "You are out of the duel: its Overdrives…",
            [WideName + " challenges you to a duel."] = "WWWWWWWWWWWWWWWWW…",
        };

        private static readonly Regex ToastCall = new Regex(@"ffxu\.ui\.toast\s*\(", RegexOptions.CultureInvariant);
        private static readonly Regex VariableAlone = new Regex(@"^\s*(?<name>[A-Za-z_]\w*)\s*\)", RegexOptions.CultureInvariant);
        private static readonly Regex TomlName = new Regex(@"^name\s*=\s*""(?<name>[^""]*)""", RegexOptions.Multiline | RegexOptions.CultureInvariant);

        /// <summary>
        /// Every <c>ffxu.ui.toast</c> call in the bundled mods' Lua, as (mod id, text): a literal as it is written, and for
        /// one built at run time each text <see cref="DynamicToasts"/> knows it can say, or <see cref="NamedVariableToasts"/>
        /// when all of it is in a variable, or <see cref="NameFirstToasts"/> when it starts with a name. A
        /// call this test cannot read goes to <paramref name="problems"/>, so a new one is asked about.
        /// </summary>
        private static List<(string Mod, string Text, string Where)> BundledToasts(List<string> problems)
        {
            var list = new List<(string, string, string)>();
            string mods = Path.Combine(Application.streamingAssetsPath, "mods");
            Assert.That(Directory.Exists(mods), Is.True, "the bundled mods (StreamingAssets/mods)");
            foreach (string file in Directory.GetFiles(mods, "*.lua", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(mods, file).Replace(Path.DirectorySeparatorChar, '/');
                ReadToasts(rel, File.ReadAllLines(file), list, problems);
            }
            return list;
        }

        /// <summary>The toasts of one Lua file, <paramref name="rel"/> under the mods' folder, into <paramref name="list"/>.</summary>
        private static void ReadToasts(string rel, string[] lines, List<(string Mod, string Text, string Where)> list, List<string> problems)
        {
            string mod = rel.Split('/')[0];
            for (int n = 0; n < lines.Length; n++)
            {
                foreach (Match call in ToastCall.Matches(lines[n]))
                {
                    string where = $"{rel}:{n + 1}";
                    string rest = lines[n].Substring(call.Index + call.Length);
                    Match variable = VariableAlone.Match(rest);
                    if (variable.Success && NamedVariableToasts.TryGetValue((rel, variable.Groups["name"].Value), out string[] said))
                    {
                        foreach (string text in said) list.Add((mod, text, where));
                        continue;
                    }
                    string[] nameFirst = NameFirstToasts.Where(t => t.Key.File == rel && rest.StartsWith(t.Key.Argument + ")", StringComparison.Ordinal))
                        .Select(t => t.Value).FirstOrDefault();
                    if (nameFirst != null)
                    {
                        foreach (string text in nameFirst) list.Add((mod, text, where));
                        continue;
                    }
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
        /// A toast whose text is in a variable is read only where this test knows what the variable holds: the same name in
        /// another file, another name in the same file, and an expression that starts with a known name are each a problem.
        /// </summary>
        [Test]
        public void AToastOfAVariableThisTestDoesNotKnowIsAProblem()
        {
            var list = new List<(string Mod, string Text, string Where)>();
            var problems = new List<string>();
            ReadToasts("multiplayer/main.lua", new[] { "if elected then ffxu.ui.toast(news) end" }, list, problems);
            Assert.That(problems, Is.Empty);
            Assert.That(list, Is.EqualTo(new[] { ("multiplayer", "You host the room now.", "multiplayer/main.lua:1") }));
            list.Clear();
            ReadToasts("multiplayer/main.lua", new[] { "ffxu.ui.toast(other)", "ffxu.ui.toast(news .. why)", "ffxu.ui.toast(news())" }, list, problems);
            ReadToasts("multiplayer/lib/marks.lua", new[] { "ffxu.ui.toast(news)" }, list, problems);
            Assert.That(list, Is.Empty);
            Assert.That(problems.Select(p => p.Substring(0, p.IndexOf(": ", StringComparison.Ordinal))), Is.EqualTo(new[]
                { "multiplayer/main.lua:1", "multiplayer/main.lua:2", "multiplayer/main.lua:3", "multiplayer/lib/marks.lua:1" }));
        }

        /// <summary>
        /// A toast that starts with a player's name is read only as the whole argument this test knows, in its own file: other
        /// words after the name, more after the words, and the same call in another file are each a problem.
        /// </summary>
        [Test]
        public void AToastThatStartsWithANameIsReadOnlyWithTheWordsThisTestKnows()
        {
            const string known = "ffxu.ui.toast(self:name(what.other) .. \" challenges you to a duel.\")";
            var list = new List<(string Mod, string Text, string Where)>();
            var problems = new List<string>();
            ReadToasts("multiplayer/lib/duel_ui.lua", new[] { known }, list, problems);
            Assert.That(problems, Is.Empty);
            Assert.That(list.Select(t => t.Text), Is.EqualTo(new[]
                { "Yuna challenges you to a duel.", "The other player challenges you to a duel.", WideName + " challenges you to a duel." }));
            list.Clear();
            ReadToasts("multiplayer/lib/duel_ui.lua", new[] { known.Replace("a duel", "a long duel"), known.Replace("\")", "\" .. why)") }, list, problems);
            ReadToasts("multiplayer/main.lua", new[] { known }, list, problems);
            Assert.That(list, Is.Empty);
            Assert.That(problems, Has.Count.EqualTo(3));
        }

        /// <summary>
        /// B370's follow-up (a), the bundled mods: every toast their Lua can raise shows whole on the pickup feed's row,
        /// as the feed's own font draws it (a mod's toast is drawn regular), or is one this test has listed with how it
        /// reads when cut (<see cref="CutAndListed"/>), and that reading fits the row. A text cut any other way fails
        /// here: it is shortened where it reads badly, or listed.
        /// </summary>
        [Test]
        public void EveryBundledToastFitsTheFeedsRowOrIsListedWithHowItReadsCut()
        {
            var problems = new List<string>();
            string mods = Path.Combine(Application.streamingAssetsPath, "mods");
            var names = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string toml in Directory.GetFiles(mods, "mod.toml", SearchOption.AllDirectories))
            {
                Match m = TomlName.Match(File.ReadAllText(toml));
                if (m.Success) names[Path.GetFileName(Path.GetDirectoryName(toml))] = m.Groups["name"].Value;
            }
            int texts = 0, cut = 0, listed = 0;
            using (var feed = new FeedMeasure())
            {
                foreach (var (mod, text, where) in BundledToasts(problems))
                {
                    texts++;
                    if (!names.TryGetValue(mod, out string name)) { problems.Add($"{where}: no name in the mod.toml of '{mod}'"); continue; }
                    string row = ModHost.ModToast(name, text);
                    float width = feed.Width(text, false);
                    string px = $"{width:0} px";
                    if (row == text)
                    {
                        if (width > PickupFeed.TextMaxWidth)
                            problems.Add($"{where} ({name}): '{text}' is {px} wide, and the host did not cut it");
                        continue;
                    }
                    cut++;
                    if (!CutAndListed.TryGetValue(text, out string reads))
                    { problems.Add($"{where} ({name}): '{text}' is {px} wide and is cut to '{row}': not listed"); continue; }
                    listed++;
                    TestContext.Out.WriteLine($"cut: '{text}' reads '{row}' ({feed.Width(row, false):0} px)");
                    if (row != reads) problems.Add($"{where} ({name}): '{text}' now reads '{row}', and is listed as '{reads}'");
                    if (text.StartsWith(name + ": ", StringComparison.Ordinal))
                        JudgeNameLed(where, name, text.Substring(name.Length + 2), row, feed, problems, bold: false);
                    else JudgeOnce(where, text, row, feed, problems, bold: false);
                }
            }
            TestContext.Out.WriteLine($"{texts} toast texts, {cut} cut, {listed} listed");
            // 80 since lane B611's no-auto-life toast for a shared battle; 157 since the multiplayer mod is bundled (build 298):
            // 77 texts of its six ffxu.ui.toast calls, four that start with a literal and two that say a variable; 158 since
            // Supercharge and a file mod stand for what keeps battles from being shared (lane mp-autobattle-step-aside); 178
            // since duels (lane mp-duel-flow-and-open): 17 texts of what a duel tells the player, and 3 of a challenge
            Assert.That(texts, Is.EqualTo(178), "the bundled toast texts this test reads, call by call (158 before duels, 17 of a duel's news, 3 of a challenge)");
            Assert.That(problems, Is.Empty);
        }

        // ---- Review of lane B379 ---------------------------------------------------------------------------------

        /// <summary>Sets a private instance field of <paramref name="target"/>; fails the test when there is none.</summary>
        private static void SetField(object target, string name, object value)
        {
            FieldInfo field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.That(field, Is.Not.Null, $"{target.GetType().Name} has a field {name}");
            field.SetValue(target, value);
        }

        /// <summary>Sets a static property's private setter of <paramref name="type"/>, or an instance one of <paramref name="target"/>.</summary>
        private static void SetProperty(Type type, object target, string name, object value)
        {
            PropertyInfo property = type.GetProperty(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.That(property, Is.Not.Null, $"{type.Name} has a property {name}");
            Assert.That(property.GetSetMethod(true), Is.Not.Null, $"{type.Name}.{name} has a setter");
            property.GetSetMethod(true).Invoke(target, new[] { value });
        }

        /// <summary>
        /// The Esc menu covers the pickup feed, so its Mods page shows the last toast under its list (lane B290). With
        /// the row cut to one line (lane B379) that note is what was said, whole: the mod runtime asks the host for it.
        /// Through the runtime itself, as play has it: the feed's text is the row, and the note is set only while the
        /// menu blocks.
        /// </summary>
        [Test]
        public void TheEscModsNoteShowsTheWholeToastWhileTheMenuIsUp()
        {
            const string id = "talker";
            const string said = "Battle 1 over in 45 s; the party is at 520, 318, 933 and 704 HP, and 2 items dropped";
            const string row = "Battle 1 over in 45 s; the party is at 520,…";
            Write(id, "ffxu.menu.action('go', 'Go', function() ffxu.ui.toast([==[" + said + "]==]) end)\n", Named(id, GrantApName, 12));
            var mods = new GameObject("mod runtime, note test");
            var gameUi = new GameObject("game ui, note test");
            var runtime = mods.AddComponent<ModRuntime>();
            var ui = gameUi.AddComponent<Ui>();
            var root = new VisualElement();
            var pause = new PauseView(root, ui);
            pause.Options.SuppressSaveForTest = true;
            Exception error = null;
            try
            {
                // the runtime as its Awake builds it, without its Start (no folder of the machine's own is read)
                var host = new ModHost(runtime, new ModState(), null, () => 0);
                SetField(runtime, "_host", host);
                host.LoadAll(_dir);
                Assert.That(host.Find(id).Running, Is.True, host.Find(id).Error);
                SetProperty(typeof(Ui), null, "Instance", ui);
                Assert.That(Ui.Instance, Is.SameAs(ui));
                Assert.That(Ui.Instance.Pause, Is.Null, "no Esc menu is up yet");

                ModActions.SetNote("nothing yet");
                Assert.That(host.RunAction(id, "go"), Is.Null);
                Assert.That(runtime.Toasts[runtime.Toasts.Count - 1], Is.EqualTo(row), "the feed's text is the row");
                Assert.That(ModActions.Note, Is.EqualTo("nothing yet"), "with no menu up the note is not the toast's");

                SetProperty(typeof(Ui), ui, "Pause", pause);
                pause.OpenForTest();
                Assert.That(Ui.Instance.Pause.Blocking, Is.True);
                Assert.That(host.RunAction(id, "go"), Is.Null);
                Assert.That(runtime.Toasts[runtime.Toasts.Count - 1], Is.EqualTo(row));
                Assert.That(ModActions.Note, Is.EqualTo(said), "the note shows what was said, whole");
                TestContext.Out.WriteLine($"note: '{ModActions.Note}' ({said.Length} characters); row: '{row}'");
            }
            catch (Exception e) { error = e; }
            // the cleanup must not hide a failure above
            SetProperty(typeof(Ui), null, "Instance", null);
            SetField(runtime, "_host", null);
            pause.Dispose();
            UnityEngine.Object.DestroyImmediate(gameUi);
            UnityEngine.Object.DestroyImmediate(mods);
            ModActions.SetNote("");
            Assert.That(error, Is.Null, error?.ToString());
        }

        /// <summary>
        /// A row is one line and draws from its first character: a toast that begins with a line break drew an empty
        /// row, and when it was too wide the host cut it to a bare ellipsis. The host now drops the leading line breaks
        /// (they are not drawn in any case) and cuts what is left as any text, at a word's end.
        /// </summary>
        [Test]
        public void AToastThatBeginsWithALineBreakShowsItsWordsNotAnEmptyRow()
        {
            const string words = "SupercalifragilisticexpialidociousSupercalifragilisticexpialidocious and more words after it";
            var problems = new List<string>();
            using (var feed = new FeedMeasure())
            {
                // The rule the fix rests on, pinned: a row is one line and draws a text's first line only ("ab\ncd" is
                // as wide as "ab", not as "abcd"), so a text that begins with a line break draws nothing
                float firstLine = feed.Width("ab\ncd", false);
                TestContext.Out.WriteLine($"a row draws 'ab\\ncd' {firstLine:0} px wide, 'ab' {feed.Width("ab", false):0} px and 'abcd' {feed.Width("abcd", false):0} px");
                Assert.That(firstLine, Is.EqualTo(feed.Width("ab", false)).Within(0.01f), "a row draws its first line only");
                Assert.That(firstLine, Is.LessThan(feed.Width("abcd", false) - 10f), "what follows a line break is not drawn");
                foreach (string start in new[] { "\n", "\r\n", "\n\n\r\n" })
                {
                    string toast = ModHost.ModToast(GrantApName, start + words);
                    TestContext.Out.WriteLine($"'{start.Replace("\n", "\\n").Replace("\r", "\\r")}{words}': the toast is '{toast.Replace("\n", "\\n").Replace("\r", "\\r")}' ({feed.Width(toast, false):0} px)");
                    JudgeOnce("a toast that begins with a line break", words, toast, feed, problems, bold: false);
                    if (toast.IndexOfAny(new[] { '\n', '\r' }) >= 0)
                        problems.Add($"'{toast}': a row draws its first line only, so this is cut where the break is, or draws nothing");
                }
                // One that fits shows its words too; one of line breaks alone is an empty toast, as "" is
                if (ModHost.ModToast(GrantApName, "\r\nSaved the game now") != "Saved the game now")
                    problems.Add("a short toast that begins with a line break does not show its words whole");
                if (ModHost.ModToast(GrantApName, "\n\r\n") != "") problems.Add("a toast of line breaks alone is not empty");
            }
            Assert.That(problems, Is.Empty);
        }

        /// <summary>
        /// A mod's name has no length limit. One wider than the row is cut to its first words (or its first letters)
        /// and what it said shows after it, whole where it can; the row fits the feed as its own font draws it. Through
        /// the host too: a mod with such a name that stops, and one that toasts with its name first.
        /// </summary>
        [Test]
        public void ANameWiderThanTheRowIsCutAndWhatItSaidShowsAfterIt()
        {
            const string words = "A Mod Whose Name Goes On And On And On And On And On And On And On And On And On";
            const string oneWord = "SupercalifragilisticexpialidociousSupercalifragilisticexpialidocious";
            var problems = new List<string>();
            using (var feed = new FeedMeasure())
            {
                foreach (bool bold in new[] { true, false })
                    foreach (string who in new[] { words, oneWord, "Mod " + words })
                        foreach (string what in new[] { "cheats are off", "not in battle", "the game did not learn primer 12" })
                        {
                            string toast = ModHost.FitToast(who, what, bold);
                            JudgeNameLed($"'{who}: {what}'", who, what, toast, feed, problems, bold);
                            if (toast.IndexOf(": ", StringComparison.Ordinal) < 4) problems.Add($"'{who}': the toast '{toast}' shows too little of the name to tell the mod");
                        }
                string read = ModHost.FitToast(words, "cheats are off", true);
                TestContext.Out.WriteLine($"'{words}: cheats are off' reads '{read}' ({feed.Width(read, true):0} px)");
                read = ModHost.FitToast(oneWord, "not in battle", false);
                TestContext.Out.WriteLine($"'{oneWord}: not in battle' reads '{read}' ({feed.Width(read, false):0} px)");
            }

            const string stops = "ffxu.on('update', function() error('the update handler failed') end)\n";
            Write("wide", stops, Named("wide", words, 1));
            Write("longword", "ffxu.menu.action('x', 'Go', function() ffxu.ui.toast([==[" + oneWord + ": not in battle]==]) end)\n", Named("longword", oneWord, 12));
            var host = Load();
            foreach (string id in new[] { "wide", "longword" }) Assert.That(host.Find(id).Running, Is.True, id);
            host.Fire(ModEvent.Update);
            Assert.That(host.Find("wide").Running, Is.False);
            string stopped = LastToast(_services, "wide") ?? "";
            string whole = "Mod " + words + " stopped: " + host.Find("wide").Error;
            Assert.That(host.RunAction("longword", "x"), Is.Null);
            string own = LastToast(_services, "longword") ?? "";
            using (var feed = new FeedMeasure())
            {
                JudgeCut("a wide name that stopped", whole, stopped, feed, problems, bold: true);
                JudgeRowWidth("a wide name that stopped", stopped, feed, problems, bold: true);
                Assert.That(stopped, Does.StartWith("Mod A Mod Whose Name"), "the row starts with the name");
                Assert.That(stopped, Does.EndWith("…"), "and is cut");
                Assert.That(stopped, Does.Not.Contain("stopped"), "the name alone is too wide for the row: nothing of the error fits");
                JudgeNameLed("a long-worded name's own toast", oneWord, "not in battle", own, feed, problems, bold: false);
            }
            Assert.That(host.ToastWhole("wide"), Is.EqualTo(Clipped(whole, ModHost.ToastLength)), "the note keeps the whole of it");
            Assert.That(host.ToastWhole("longword"), Is.EqualTo(oneWord + ": not in battle"));
            Assert.That(problems, Is.Empty);
        }

        /// <summary>
        /// A mod may put markup in a toast. The feed's row and the Mods page's note draw no rich text (lane B357's fix),
        /// so the tags are letters like any other: nothing is stripped or read as a tag, the cut is at a word's end
        /// with the tags as written, and the row fits the feed. The two labels are pinned to rich text off.
        /// </summary>
        [Test]
        public void TagsInAToastAreDrawnAsWrittenAndTheRowStillFits()
        {
            const string id = "talker";
            const string said = "<b>Saved</b> the game now, autosave 14, in the <color=red>Besaid</color> village by the dock";
            Write(id, "ffxu.menu.action('go', 'Go', function() ffxu.ui.toast([==[" + said + "]==]) end)\n", Named(id, GrantApName, 12));
            var host = Load();
            Assert.That(host.Find(id).Running, Is.True, host.Find(id).Error);
            var problems = new List<string>();
            Assert.That(host.RunAction(id, "go"), Is.Null);
            string toast = LastToast(_services, id) ?? "";
            using (var feed = new FeedMeasure())
            {
                TestContext.Out.WriteLine($"'{said}': {feed.Width(said, false):0} px; the toast '{toast}' ({feed.Width(toast, false):0} px)");
                JudgeOnce("a toast with tags", said, toast, feed, problems, bold: false);
                // A text of tags that fits is said as it is, and a tag is never split by the cut unless it is a word
                foreach (string fits in new[] { "<b>Saved</b>", "<size=32>Big</size> <i>and</i> small", "5 < 6 > 4" })
                {
                    string row = ModHost.ModToast(GrantApName, fits);
                    if (row != fits) problems.Add($"'{fits}' fits, and the toast is '{row}'");
                }
            }
            Assert.That(host.ToastWhole(id), Is.EqualTo(said), "the note keeps the tags as written");
            Assert.That(toast, Does.StartWith("<b>Saved</b> the game now"), "the tags are neither stripped nor read");

            // The premise: the row's label and the note's label draw no rich text
            string runtime = Path.Combine(Application.dataPath, "FFXU", "Runtime");
            string feedSource = File.ReadAllText(Path.Combine(runtime, "UI", "PickupFeed.cs"));
            Assert.That(feedSource, Does.Contain("new Label { pickingMode = PickingMode.Ignore, enableRichText = false }"), "PickupFeed's row label");
            string uiSource = File.ReadAllText(Path.Combine(runtime, "UI", "Ui.cs"));
            Assert.That(uiSource, Does.Contain("new Label(text) { enableRichText = false, pickingMode = PickingMode.Ignore }"), "Ui.Label, the Mods page's note");
            string modsSource = File.ReadAllText(Path.Combine(runtime, "UI", "ModActionsView.cs"));
            Assert.That(modsSource, Does.Contain("_note = Ui.Label(_root, \"ui-copy\", \"\")"), "the note is a Ui.Label");
            Assert.That(problems, Is.Empty);
        }

        /// <summary>
        /// What the host keeps of a toast for the note (<see cref="ModHost.Clip"/>) is its first characters and an
        /// ellipsis, and never ends between the two halves of a sign outside the Basic Multilingual Plane (an emoji):
        /// a lone half draws as a broken character before the ellipsis.
        /// </summary>
        [Test]
        public void WhatIsKeptOfAToastNeverEndsBetweenTheHalvesOfASign()
        {
            const int most = ModHost.ToastLength;
            string signs = new string('a', most - 2) + "🎉 and the rest of a long text that goes past the limit of a toast";
            Write("party", "ffxu.menu.action('go', 'Go', function() ffxu.ui.toast([==[" + signs + "]==]) end)\n", Named("party", GrantApName, 12));
            var host = Load();
            Assert.That(host.Find("party").Running, Is.True, host.Find("party").Error);
            Assert.That(host.RunAction("party", "go"), Is.Null);
            string kept = host.ToastWhole("party");
            TestContext.Out.WriteLine($"kept: '{kept}'");
            Assert.That(kept, Is.EqualTo(new string('a', most - 2) + "…"), "the sign is dropped whole, not halved");
            Assert.That(kept.Any(char.IsSurrogate), Is.False, "no half of a sign is left");
        }
    }
}
