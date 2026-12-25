// FFXU (lane B370, primer-nits): a refused cheat's toast leads with the reason and shows whole in the pickup feed,
// and any count in a Primer Helper toast is the number its button shows.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using FFXU.Modding;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        /// <summary>What a refusal's toast says after the mod's name while Allow cheat mods is off.</summary>
        private const string CheatOffToast = "cheats are off";

        /// <summary>Every cheat service, so each of the four <c>ffxu.cheats</c> calls reaches its own gate.</summary>
        private sealed class EveryCheatServices : Services, IModCheats, IModItemCheats, IModAirshipCheats, IModPrimerCheats, IModPrimers
        {
            public bool Allowed;
            /// <summary>When set, every call is refused with it at once (as the game not running is).</summary>
            public string Refusal;
            public int Known = 0x3;
            public readonly List<string> Sent = new List<string>();
            /// <summary>The game thread's answer to a ticket (1: done). A ticket without one stays pending.</summary>
            public readonly Dictionary<long, string> Answers = new Dictionary<long, string>();
            /// <summary>Tickets the game thread no longer knows (<c>…Result</c> answers -1: the request was dropped).</summary>
            public readonly HashSet<long> Dropped = new HashSet<long>();
            private long _nextTicket = 1;

            public bool CheatsAllowed => Allowed;

            private long Send(string cheat, out string error)
            {
                error = Refusal ?? "";
                if (Refusal != null) return 0;
                Sent.Add(cheat);
                return _nextTicket++;
            }

            private int Result(long ticket, out string json)
            {
                json = null;
                if (Dropped.Contains(ticket)) return -1;
                return Answers.TryGetValue(ticket, out json) ? 1 : 0;
            }

            public long GrantAp(uint mask, uint amount, out string error) => Send("grant_ap", out error);
            public int GrantApResult(long ticket, out string json) => Result(ticket, out json);
            public long GrantItems(uint[] itemIds, uint[] amounts, out string error) => Send("grant_item", out error);
            public int GrantItemsResult(long ticket, out string json) => Result(ticket, out json);
            public string ItemName(uint itemId) => "";
            public long UnlockAirshipDestinations(uint mask, out string error) => Send("unlock_airship", out error);
            public int UnlockAirshipDestinationsResult(long ticket, out string json) => Result(ticket, out json);
            public long LearnPrimers(uint mask, out string error) => Send("learn_primers", out error);
            public int LearnPrimersResult(long ticket, out string json) => Result(ticket, out json);
            public IReadOnlyList<ModMember> Members() => Array.Empty<ModMember>();
            public int PrimersKnown() => Known;
            public bool StartPrimerScan(out string error) { error = "unused"; return false; }
            public PrimerScanResult TakeFinishedPrimerScan(bool last) => null;
        }

        /// <summary>
        /// An editor panel with the game's theme, sheet and font, as the layout tests build one. A pickup feed in it
        /// draws its rows with the font and size they have in play, so a toast's width is the one the player sees. The
        /// theme, the sheet and the font are the ones <c>Ui.Awake</c> and <c>Ui.InstallFonts</c> give the game's root
        /// (<c>Lato-Regular</c> as SDF); the panel refuses to measure with any other.
        /// </summary>
        internal sealed class ToastPanel : IDisposable
        {
            private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public
                | BindingFlags.NonPublic;
            private readonly ScriptableObject _owner;
            private readonly object _panel;
            private readonly object _updater;
            private readonly MethodInfo _updatePhase;
            private readonly object _phaseStyles, _phaseLayout, _phaseTransform;
            private readonly FontAsset _font;

            internal readonly VisualElement Root;

            internal ToastPanel()
            {
                _owner = ScriptableObject.CreateInstance<PanelSettings>();
                var uiAsm = typeof(VisualElement).Assembly;
                var panelType = uiAsm.GetType("UnityEngine.UIElements.Panel");
                Assert.That(panelType, Is.Not.Null, "UnityEngine.UIElements.Panel (the editor's own)");
                var create = panelType.GetMethod("CreateEditorPanel", Any, null, new[] { typeof(ScriptableObject) }, null);
                Assert.That(create, Is.Not.Null, "Panel.CreateEditorPanel");
                _panel = create.Invoke(null, new object[] { _owner });
                var panelAsm = _panel.GetType();
                var phaseType = uiAsm.GetType("UnityEngine.UIElements.VisualTreeUpdatePhase");
                _updater = panelAsm.GetField("m_VisualTreeUpdater", Any).GetValue(_panel);
                _updatePhase = _updater.GetType().GetMethod("UpdateVisualTreePhase", Any, null, new[] { phaseType }, null);
                _phaseStyles = Enum.Parse(phaseType, "Styles");
                _phaseLayout = Enum.Parse(phaseType, "Layout");
                _phaseTransform = Enum.Parse(phaseType, "TransformClip");
                Root = (VisualElement)panelAsm.GetProperty("visualTree", Any).GetValue(_panel);
                Root.AddToClassList("ui-game");
                Root.style.width = 1280;
                Root.style.height = 720;
                var theme = Resources.Load<ThemeStyleSheet>("GameUiTheme");
                Assert.That(theme, Is.Not.Null, "GameUiTheme, the game's theme (Ui.Awake)");
                Root.styleSheets.Add(theme);
                var sheet = Resources.Load<StyleSheet>("ffxu");
                Assert.That(sheet, Is.Not.Null, "ffxu.uss, the game's sheet (Ui.Awake)");
                Root.styleSheets.Add(sheet);
                var font = Resources.Load<Font>("Lato-Regular");
                Assert.That(font, Is.Not.Null, "Lato-Regular, the font Ui.InstallFonts gives the game's UI root");
                _font = FontAsset.CreateFontAsset(font);
                Assert.That(_font, Is.Not.Null, "an SDF font asset of Lato-Regular");
                Root.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromSDFFont(_font));
            }

            /// <summary>Styles and layout, twice, as a frame's panel update does.</summary>
            internal void Layout()
            {
                for (int pass = 0; pass < 2; pass++)
                {
                    _updatePhase.Invoke(_updater, new[] { _phaseStyles });
                    _updatePhase.Invoke(_updater, new[] { _phaseLayout });
                    _updatePhase.Invoke(_updater, new[] { _phaseTransform });
                }
            }

            public void Dispose()
            {
                if (_panel is IDisposable d) d.Dispose();
                UnityEngine.Object.DestroyImmediate(_owner);
                TextCoreTestFonts.Destroy(_font);
            }
        }

        /// <summary>A pickup feed in a laid-out panel: how wide its row draws a toast's words.</summary>
        private sealed class FeedMeasure : IDisposable
        {
            private readonly ToastPanel _panel = new ToastPanel();
            private readonly PickupFeed _feed;
            private uint _id;

            internal FeedMeasure() => _feed = new PickupFeed(_panel.Root);

            /// <summary>
            /// The width of <paramref name="toast"/>'s words as the feed's row draws them: bold for an error (a
            /// refusal) and regular otherwise. Each toast is its own row (no two merge).
            /// </summary>
            internal float Width(string toast, bool error = true)
            {
                _feed.Add(error ? (byte)10 : (byte)1, ++_id, 1, toast, 0);
                _feed.Render(0.1);
                _panel.Layout();
                float width = _feed.RowTextWidth(_feed.Count - 1);
                TestContext.Out.WriteLine($"{width,4:0} px {(width > PickupFeed.TextMaxWidth ? "CUT" : "   ")} {(error ? "bold " : "     ")}'{toast}'");
                return width;
            }

            internal bool Fits(string toast, bool error = true) => Width(toast, error) <= PickupFeed.TextMaxWidth;

            public void Dispose() => _panel.Dispose();
        }

        /// <summary>The last toast a mod was shown (its recorded text), or null.</summary>
        private static string LastToast(Services svc, string modId)
        {
            string last = null;
            string prefix = "toast " + modId + ": ";
            foreach (var c in svc.Calls) if (c.StartsWith(prefix, StringComparison.Ordinal)) last = c.Substring(prefix.Length);
            return last;
        }

        /// <summary>The toasts a mod was shown after its first <paramref name="before"/>, in order.</summary>
        private static List<string> ToastsSince(Services svc, string modId, int before)
        {
            var list = new List<string>();
            string prefix = "toast " + modId + ": ";
            foreach (var c in svc.Calls)
            {
                if (!c.StartsWith(prefix, StringComparison.Ordinal)) continue;
                if (before > 0) { before--; continue; }
                list.Add(c.Substring(prefix.Length));
            }
            return list;
        }

        /// <summary>The number in brackets at the end of a button's label: "Learn all 26 (24 left)" has 24.</summary>
        private static int InBrackets(string label) =>
            int.Parse(Regex.Match(label, @"\((\d+)").Groups[1].Value, CultureInfo.InvariantCulture);

        /// <summary>A file of the game's own sources: the tests run on a mirror of the project, which holds them too.</summary>
        private static string RuntimeFile(string relative) =>
            File.ReadAllText(Path.Combine(Application.dataPath, "FFXU", "Runtime", relative));

        /// <summary>The checkout's root is the first folder above the project that holds the file: tools/unity.sh and
        /// tools/release.sh run the tests in a mirror under .scratch/ (as UiHitchesTests finds hidden.rs).</summary>
        private static string RepoFile(string relative)
        {
            for (var dir = new DirectoryInfo(Application.dataPath); dir != null; dir = dir.Parent)
            {
                string path = Path.Combine(dir.FullName, relative);
                if (File.Exists(path)) return path;
            }
            throw new FileNotFoundException($"{relative} not found above {Application.dataPath}");
        }

        /// <summary>
        /// One toast against the rule (lane B370): it is the expected text, which leads with the reason (or, for a
        /// grant that went through, with how many were learned); every number in it is the button's own; and it shows
        /// whole in the pickup feed, which is one line. What is wrong goes to <paramref name="problems"/>.
        /// </summary>
        private static void JudgeToast(string where, string toast, string expected, int? button, FeedMeasure feed,
            List<string> problems, bool bold = true)
        {
            if (toast == null) { problems.Add($"{where}: no toast was shown, wanted '{expected}'"); return; }
            if (toast != expected) problems.Add($"{where}: the toast is '{toast}', wanted '{expected}'");
            if (button is int n)
                foreach (Match m in Regex.Matches(toast, @"\d+"))
                    if (int.Parse(m.Value, CultureInfo.InvariantCulture) != n)
                        problems.Add($"{where}: '{toast}' says {m.Value} where the button says {n}");
            float width = feed.Width(toast, bold);
            if (width > PickupFeed.TextMaxWidth)
                problems.Add($"{where}: '{toast}' is {width:0} px wide, and a pickup feed row shows {PickupFeed.TextMaxWidth:0} px");
        }

        // ---- The Primer Helper's toasts --------------------------------------------------------------------------

        /// <summary>
        /// B365's review saw "Primer Helper: learn 25 primers from …" after Learn all primers from my saves with Allow
        /// cheat mods off: the toast named what was asked first, so the one-line pickup feed cut the reason off, and
        /// 25 was the union of the saves where the button says how many primers are missing. Every Primer Helper toast
        /// now leads with the reason and shows whole, and any count in one is its button's number.
        /// </summary>
        [Test]
        public void Api18PrimerHelperToastsLeadWithTheReasonAndCountAsTheirButtonsDo()
        {
            const string modId = "primer-helper", name = "Primer Helper: ";
            var svc = new PrimerCheatServices { Allowed = false, Known = 0x3 };   // Primer I and II are known
            _services = svc;
            string bundledDir = Path.Combine(Application.streamingAssetsPath, "mods");
            _state.Map = 265;
            _state.CompilationSphere = true;
            var host = new ModHost(_services, _state, id => id == modId ? true : (bool?)false);
            host.LoadAll(_dir, bundledDir);
            var mod = host.Find(modId);
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);
            host.Fire(ModEvent.PrimersChanged);

            var problems = new List<string>();
            using (var feed = new FeedMeasure())
            {
                void Run(string action) => Assert.That(host.RunAction(modId, action), Is.Null, action);

                // Before a scan: Esc › Mods' Learn all primers from my saves (the gate is passed, so this is its own reason)
                svc.Allowed = true;
                Run("learn-saves");
                JudgeToast("Esc › Mods before a scan", LastToast(svc, modId), name + "no saves scanned yet", null, feed, problems);
                Assert.That(svc.Logs(modId), Has.Some.Contain("cheat learn primers from my saves: refused: " + ModHost.NoScanReason), "the log keeps the whole reason");

                // A scan the runtime refuses (the mod's own toast, from Lua)
                svc.ScanRefusal = "a scan is already running";
                Run("scan-saves");
                JudgeToast("Esc › Mods scan refused", LastToast(svc, modId), name + "a scan is already running", null, feed, problems, bold: false);
                svc.ScanRefusal = null;

                // The saves hold Primer I..XXV: 23 are missing (the button's number), 25 in their union
                svc.Result = ScanOf(("Save 250", "Anywhere", 250, 0x01ff_ffff), ("Save 200", "Anywhere", 200, 0x7f), ("Autosave", "Classic", 0, 0x0180_0000));
                svc.Fresh = 1;
                Assert.That(host.FinishPrimerScan(), Is.True);
                host.Fire(ModEvent.PrimersScanned);
                var win = mod.OpenWindows[0];
                int learnSaves = FindButtonIndex(win, "Learn all primers from my saves");
                int learnAll = FindButtonIndex(win, "Learn all 26");
                Assert.That(learnSaves, Is.GreaterThanOrEqualTo(0), Texts(win));
                Assert.That(learnAll, Is.GreaterThanOrEqualTo(0), Texts(win));
                int fromSaves = InBrackets(win.Items[learnSaves].Text);
                int left = InBrackets(win.Items[learnAll].Text);
                Assert.That((fromSaves, left), Is.EqualTo((23, 24)), "what the two buttons say");

                // Allow cheat mods off: the window's button, then both of Esc › Mods' buttons
                svc.Allowed = false;
                for (int round = 0; round < 3; round++)
                {
                    int before = CountToasts(svc, modId);
                    int number = fromSaves;
                    string where = "the window's Learn from my saves button";
                    if (round == 1) { where = "Esc › Mods learn-saves"; Run("learn-saves"); }
                    else if (round == 2) { where = "Esc › Mods learn-all"; number = left; Run("learn-all"); }
                    else host.Click(win, learnSaves);
                    Assert.That(svc.Learns, Is.Empty, where + ": nothing is sent");
                    var shown = ToastsSince(svc, modId, before);
                    Assert.That(shown, Has.Count.EqualTo(1), where + ": one toast");
                    JudgeToast(where + " with Allow cheat mods off", shown[0], name + CheatOffToast, number, feed, problems);
                }
                Assert.That(svc.Logs(modId), Has.Some.Contain("cheat learn " + fromSaves + " primers from my saves: refused: " + ModHost.CheatsOff),
                    "the log line says what was asked with the button's own number, and the whole reason");
                Assert.That(svc.Logs(modId), Has.None.Contains("cheat learn 25 "), "the union's count is not what was asked for");

                // With Allow cheat mods on: in battle, with no game, with nothing left to learn from the saves
                svc.Allowed = true;
                _state.Battle = true;
                Run("learn-all");
                JudgeToast("Esc › Mods learn-all in battle", LastToast(svc, modId), name + "not in battle", left, feed, problems);
                _state.Battle = false;
                svc.Known = -1;
                Run("learn-saves");
                JudgeToast("Esc › Mods with no game loaded", LastToast(svc, modId), name + "no game loaded", fromSaves, feed, problems);
                svc.Known = 0x03ff_ffff;   // everything the saves hold is known already
                Run("learn-saves");
                JudgeToast("Esc › Mods with nothing new in the saves", LastToast(svc, modId),
                    name + "nothing new in saves", fromSaves, feed, problems);
                Assert.That(svc.Logs(modId), Has.Some.Contain("cheat learn 0 primers from my saves: refused: " + ModHost.NothingNewReason));
                svc.Known = 0x3;

                // The game is not running: the service's refusal at once (the game's own words, said short)
                svc.LearnRefusal = "the game is not running";
                Run("learn-saves");
                JudgeToast("Esc › Mods with the game not running", LastToast(svc, modId), name + "game not running", fromSaves, feed, problems);
                Assert.That(svc.Logs(modId), Has.Some.Contain("primers from my saves: refused: the game is not running"), "the log keeps the game's words");
                svc.LearnRefusal = null;

                // Sent, and the game thread's refusal: the reason alone, no "refused:" before it, said short so it shows whole
                host.Click(win, learnSaves);
                Assert.That(svc.Learns, Is.EqualTo(new[] { 0x01ff_ffffu }));
                svc.Answers[1] = "{\"ok\":false,\"error\":\"not while a save is written or loaded\",\"mask_after\":3}";
                int toasts = CountToasts(svc, modId);
                host.PollCheats();
                Assert.That(CountToasts(svc, modId) - toasts, Is.EqualTo(1));
                JudgeToast("the game thread's refusal", LastToast(svc, modId), name + "save in progress", fromSaves, feed, problems);
                Assert.That(svc.Logs(modId), Has.Some.Contain("cheat learn primers: refused: not while a save is written or loaded"), "the log keeps 'refused:'");

                // Learned: the toast counts what was learned, the button's number, and that much shows whole
                host.Click(win, learnSaves);
                Assert.That(svc.Learns.Count, Is.EqualTo(2));
                svc.Answers[2] = "{\"ok\":true,\"mask_asked\":33554431,\"mask_before\":3,\"mask_after\":33554431,\"added\":33554428,\"already\":3}";
                toasts = CountToasts(svc, modId);
                host.PollCheats();
                Assert.That(CountToasts(svc, modId) - toasts, Is.EqualTo(1));
                string learned = LastToast(svc, modId);
                string lead = name + "learned " + fromSaves + " primers";
                Assert.That(learned, Does.StartWith(lead + " ("), "the toast counts what was learned");
                Assert.That(feed.Fits(lead, error: false), Is.True, $"'{lead}' is cut: {feed.Width(lead, false):0} px");

                // A scan that found no primer at all
                svc.Result = ScanOf(("Autosave", "Anywhere", 0, 0x0));
                svc.Fresh = 1;
                Assert.That(host.FinishPrimerScan(), Is.True);
                Run("learn-saves");
                JudgeToast("Esc › Mods with no primer in any save", LastToast(svc, modId), name + "no primers in saves", null, feed, problems);
                Assert.That(svc.Logs(modId), Has.Some.Contain("cheat learn primers from my saves: refused: " + ModHost.NoPrimersReason));
            }

            Assert.That(problems, Is.Empty);
        }

        /// <summary>
        /// The note under the Esc menu's Mods page wraps, so it has room for the whole reason where the pickup feed's
        /// one line has not (B370's review): a page action whose cheat is refused gives the whole reason back to the
        /// page (<see cref="ModHost.RefusedCheat"/>), for every cheat and from a button row too, while its toast is the
        /// short one; an action that asked for nothing refused leaves nothing.
        /// </summary>
        [Test]
        public void AModsPageActionGivesTheWholeReasonOfItsRefusedCheatToThePage()
        {
            var svc = new EveryCheatServices { Allowed = false };
            _services = svc;
            var mods = new[] {
                ("cap", 12, "grant_ap(0, 500)"),
                ("citem", 16, "grant_item(0x2001, 1)"),
                ("cair", 17, "unlock_airship('all')"),
                ("cprim", 18, "learn_primers('all')"),
            };
            foreach (var (id, api, call) in mods)
            {
                Write(id, "ffxu.menu.action('go', 'Go', function() ffxu.cheats." + call + " end)\n"
                    + "ffxu.menu.action('noop', 'Noop', function() end)", Toml(id, api, "cheats = true\n"));
                // the same call from a button row (API 16), and from a mod whose mod.toml does not ask for cheats
                Write("row-" + id, "ffxu.menu.row('r', 'Row', { { id = 'b', label = 'Go', fn = function() ffxu.cheats." + call + " end } })",
                    Toml("row-" + id, Math.Max(api, 16), "cheats = true\n"));
                Write("plain-" + id, "ffxu.menu.action('go', 'Go', function() ffxu.cheats." + call + " end)", Toml("plain-" + id, api));
            }
            var host = Load();
            foreach (var (id, _, _) in mods)
            {
                var mod = host.Find(id);
                Assert.That(mod.Running, Is.True, mod.Error);
                Assert.That(host.RunAction(id, "go"), Is.Null, id + ": the action ran");
                Assert.That(host.RefusedCheat(id), Is.EqualTo(ModHost.CheatsOff), id + ": the whole reason for the page");
                Assert.That(LastToast(svc, id), Is.EqualTo("Mod " + id + ": cheats are off"), id + ": the toast says it short");

                Assert.That(host.RunActionButton("row-" + id, "r", "b"), Is.Null, id + " row: the button ran");
                Assert.That(host.RefusedCheat("row-" + id), Is.EqualTo(ModHost.CheatsOff), id + " row: the whole reason");

                Assert.That(host.RunAction("plain-" + id, "go"), Is.Null);
                Assert.That(host.RefusedCheat("plain-" + id), Is.EqualTo(ModHost.CheatsNotAsked), id + " plain: the whole reason");

                // An action that asked for nothing refused leaves nothing for the page
                Assert.That(host.RunAction(id, "noop"), Is.Null);
                Assert.That(host.RefusedCheat(id), Is.Null, id + ": nothing was refused by 'noop'");
            }

            // The game's own refusal at once is given whole too; a call that went through leaves nothing
            svc.Allowed = true;
            svc.Refusal = "the game is not running";
            Assert.That(host.RunAction("cap", "go"), Is.Null);
            Assert.That(host.RefusedCheat("cap"), Is.EqualTo("the game is not running"));
            svc.Refusal = null;
            Assert.That(host.RunAction("cap", "go"), Is.Null);
            Assert.That(svc.Sent, Does.Contain("grant_ap"), "the grant was sent");
            Assert.That(host.RefusedCheat("cap"), Is.Null, "nothing was refused");
        }

        // ---- Every cheat ------------------------------------------------------------------------------------------

        /// <summary>
        /// Every <c>ffxu.cheats</c> call refuses the same way: one log line with what was asked and the whole reason,
        /// and a toast that is the mod's name and the reason first (before the grant is queued and when the game
        /// thread answers no), so the pickup feed's one line shows it. With Allow cheat mods off (the refusal every
        /// player of a cheat mod meets) the toast shows whole under each bundled cheat mod's name.
        /// </summary>
        [Test]
        public void EveryCheatRefusalToastLeadsWithTheReasonAndFitsThePickupFeed()
        {
            var svc = new EveryCheatServices { Allowed = false };
            _services = svc;
            // id, API, the call
            var mods = new[] {
                ("cap", 12, "grant_ap(0, 500)"),
                ("citem", 16, "grant_item(0x2001, 1)"),
                ("cair", 17, "unlock_airship('all')"),
                ("cprim", 18, "learn_primers('all')"),
            };
            foreach (var (id, api, call) in mods)
            {
                Write(id, "ffxu.menu.action('go', 'Go', function() ffxu.cheats." + call + " end)", Toml(id, api, "cheats = true\n"));
                // the same call from a mod whose mod.toml does not ask for cheats
                Write("plain-" + id, "ffxu.menu.action('go', 'Go', function() ffxu.cheats." + call + " end)", Toml("plain-" + id, api));
            }
            var host = Load();
            foreach (var (id, _, _) in mods)
            {
                Assert.That(host.Find(id).Running, Is.True, host.Find(id).Error);
                Assert.That(host.Find("plain-" + id).Running, Is.True, host.Find("plain-" + id).Error);
            }

            var problems = new List<string>();
            using (var feed = new FeedMeasure())
            {
                // Allow cheat mods off
                foreach (var (id, _, _) in mods)
                {
                    Assert.That(host.RunAction(id, "go"), Is.Null);
                    Assert.That(host.RunAction("plain-" + id, "go"), Is.Null);
                    Assert.That(svc.Sent, Is.Empty, id + ": nothing is sent");
                    JudgeToast(id + " with Allow cheat mods off", LastToast(svc, id), "Mod " + id + ": " + CheatOffToast, null, feed, problems);
                    JudgeToast(id + " without cheats = true", LastToast(svc, "plain-" + id), "Mod plain-" + id + ": not a cheat mod",
                        null, feed, problems);
                }
                Assert.That(svc.Logs("plain-cap"), Has.Some.Contain("refused: " + ModHost.CheatsNotAsked), "the log keeps the whole reason");
                Assert.That(svc.Logs("cap"), Has.Some.Contain("cheat grant 500 AP to member 0: refused: " + ModHost.CheatsOff), "the log keeps what was asked");
                Assert.That(svc.Logs("cair"), Has.Some.Contain("cheat unlock all airship destinations: refused: " + ModHost.CheatsOff));

                // The bundled cheat mods' names, as their own rows draw them (they leave the cheat refusal to the host)
                foreach (string bundled in BundledCheatMods)
                    JudgeToast(bundled, bundled + ": " + CheatOffToast, bundled + ": " + CheatOffToast, null, feed, problems);

                // With Allow cheat mods on: queued, and the game thread says no
                svc.Allowed = true;
                foreach (var (id, _, _) in mods) Assert.That(host.RunAction(id, "go"), Is.Null);
                Assert.That(svc.Sent, Is.EqualTo(new[] { "grant_ap", "grant_item", "unlock_airship", "learn_primers" }));
                svc.Answers[1] = "{\"ok\":false,\"error\":\"not in battle\"}";
                svc.Answers[2] = "{\"ok\":false,\"error\":\"inventory is full\"}";
                svc.Answers[3] = "{\"ok\":false,\"error\":\"not in battle\"}";
                svc.Answers[4] = "{\"ok\":false,\"error\":\"not in battle\"}";
                host.PollCheats();
                JudgeToast("grant_ap answered no", LastToast(svc, "cap"), "Mod cap: not in battle", null, feed, problems);
                JudgeToast("grant_item answered no", LastToast(svc, "citem"), "Mod citem: inventory full", null, feed, problems);
                JudgeToast("unlock_airship answered no", LastToast(svc, "cair"), "Mod cair: not in battle", null, feed, problems);
                JudgeToast("learn_primers answered no", LastToast(svc, "cprim"), "Mod cprim: not in battle", null, feed, problems);
                Assert.That(svc.Logs("cap"), Has.Some.Contain("cheat grant AP: refused: not in battle"), "the log keeps 'refused:'");

                // The game thread answers without a reason, or has dropped the request: the toast still has one
                int before = CountToasts(svc, "cap");
                for (int i = 0; i < 2; i++) Assert.That(host.RunAction("cap", "go"), Is.Null);
                svc.Answers[5] = "{\"ok\":false}";
                svc.Dropped.Add(6);
                host.PollCheats();
                var odd = ToastsSince(svc, "cap", before);
                Assert.That(odd, Has.Count.EqualTo(2), "one toast each for an answer without a reason and a dropped request");
                JudgeToast("an answer without a reason", odd[0], "Mod cap: refused", null, feed, problems);
                JudgeToast("a request the game dropped", odd[1], "Mod cap: game dropped it", null, feed, problems);
                Assert.That(svc.Logs("cap"), Has.Some.Contain("cheat grant AP: refused: the game dropped the request"), "the log keeps the whole reason");

                // The service's own refusal at once (the game's words, said short)
                svc.Refusal = "the game is not running";
                Assert.That(host.RunAction("cair", "go"), Is.Null);
                JudgeToast("unlock_airship with the game not running", LastToast(svc, "cair"), "Mod cair: game not running", null, feed, problems);
                svc.Refusal = null;

                // At most 8 grants of a mod wait at once: the ninth is refused
                for (int i = 0; i < 8; i++) Assert.That(host.RunAction("cap", "go"), Is.Null);
                Assert.That(host.RunAction("cap", "go"), Is.Null);
                JudgeToast("the ninth grant waiting", LastToast(svc, "cap"), "Mod cap: 8 grants waiting", null, feed, problems);
                Assert.That(svc.Logs("cap"), Has.Some.Contain("refused: 8 grants are already waiting for the game"), "the log keeps the whole reason");
            }

            Assert.That(problems, Is.Empty);
        }

        // ---- Every reason ------------------------------------------------------------------------------------------

        /// <summary>The bundled cheat mods' names: the longest of them decides how short a reason must be said.</summary>
        private static readonly string[] BundledCheatMods = { "Primer Helper", "Grant AP & Spheres", "Airship Helper", "Blitz Scorers Editor", "Save Editor" };

        /// <summary>
        /// Every reason the host's own cheat code can give: its named ones, an answer with none, and every literal it
        /// assigns to a refusal (<c>refused = "…"</c>, <c>why = "…"</c>, <c>? "…" : error</c>) in
        /// <c>ModHost.Api12/16/17/18.cs</c>, read from the sources so a reason added later is asked about too.
        /// </summary>
        private static List<string> HostReasons()
        {
            var reasons = new List<string>
            {
                ModHost.CheatsOff, ModHost.CheatsNotAsked, ModHost.CheatsMissing, ModHost.BattleSharing,
                ModHost.NoScanReason, ModHost.NoPrimersReason, ModHost.NothingNewReason,
                "the game dropped the request", "", null,
            };
            var literal = new Regex(
                @"refused = (?:string\.IsNullOrEmpty\(error\) \? ""(?<l>[^""]+)"" : error|\$?""(?<l>[^""]+)"")|why = ""(?<l>[^""]+)""");
            foreach (string file in new[] { "ModHost.Api12.cs", "ModHost.Api16.cs", "ModHost.Api17.cs", "ModHost.Api18.cs", "ModHost.Api25.cs", "ModHost.Api26.cs" })
            {
                foreach (Match m in literal.Matches(RuntimeFile("Modding/" + file)))
                {
                    string text = m.Groups["l"].Value;
                    reasons.Add(text.Replace("{MaxPendingGrants}", ModHost.MaxPendingGrants.ToString(CultureInfo.InvariantCulture))
                        + (text.EndsWith(": ", StringComparison.Ordinal) ? "the saves folder cannot be read" : ""));
                }
            }
            return reasons;
        }

        /// <summary>
        /// The game's own refusals with fixed words, read from native <c>cheats.rs</c> before its tests: every reason
        /// its gates answer with (<c>Some("…")</c>) and every fixed one its jobs answer with. The game thread answers
        /// a cheat with them and the host toasts them as they come, so each needs a short form.
        /// </summary>
        private static List<string> GameReasons()
        {
            var found = new HashSet<string>(StringComparer.Ordinal);
            foreach (string nativeFile in new[] { "cheats.rs", "save_editor.rs" })
            {
                string src = File.ReadAllText(RepoFile(Path.Combine("native", "ffx-unity-core", "src", nativeFile)));
                int tests = src.IndexOf("\nmod tests {", StringComparison.Ordinal);
                Assert.That(tests, Is.GreaterThan(0), nativeFile + " keeps its tests module at the end");
                src = src.Substring(0, tests);
                foreach (string pattern in new[]
                {
                    @"Some\(""(?<r>[a-z][^""]*)""\)", @"json!\(""(?<r>[a-z][^""]*)""\)",
                    @"""error"": ""(?<r>[a-z][^""]*)""", @"Err\(""(?<r>[a-z][^""]*)""\.into\(\)\)",
                    @"unwrap_or\(""(?<r>[a-z][^""]*)""\)",
                })
                    foreach (Match m in Regex.Matches(src, pattern)) found.Add(m.Groups["r"].Value);
            }
            Assert.That(found, Has.Count.GreaterThanOrEqualTo(20), "the gates' and the jobs' fixed reasons in cheats.rs and save_editor.rs");
            return new List<string>(found);
        }

        /// <summary>What each reason the host and the game give is said as on a toast (B370's review).</summary>
        private static readonly Dictionary<string, string> SaidShort = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // the host's own
            [ModHost.CheatsOff] = "cheats are off",
            [ModHost.CheatsNotAsked] = "not a cheat mod",
            [ModHost.CheatsMissing] = "no cheat support",
            [ModHost.BattleSharing] = "battle is shared", // lane B611
            ["primer cheats are not available in this FFXU"] = "no cheat support",
            ["blitz cheats are not available in this FFXU"] = "no cheat support",
            ["blitzball league is not unlocked yet"] = "blitzball locked",
            [ModHost.NoScanReason] = "no saves scanned yet",
            [ModHost.NoPrimersReason] = "no primers in saves",
            [ModHost.NothingNewReason] = "nothing new in saves",
            ["8 grants are already waiting for the game"] = "8 grants waiting",
            ["the game dropped the request"] = "game dropped it",
            ["the scan failed: the saves folder cannot be read"] = "the scan failed",
            [""] = "refused",
            ["the game refused"] = "the game refused",
            ["no game is loaded"] = "no game loaded",
            ["not in battle"] = "not in battle",
            // the game's gates
            ["the game is not running"] = "game not running",
            ["not while a game menu is open"] = "a menu is open",
            ["not while the sphere grid is open"] = "sphere grid open",
            ["not while the save screen is open or a save is written or loaded"] = "save in progress",
            ["not while a save is written or loaded"] = "save in progress",
            ["not during a room change"] = "room is changing",
            ["not during a cutscene or while the menu is locked"] = "cutscene / menu locked",
            ["not during a blitzball game"] = "blitzball running",
            // the game's jobs
            ["the front line must keep at least one member"] = "front line needs 1+",
            ["the game refused the party swap"] = "party swap refused",
            ["the game refused moving to reserve"] = "reserve move refused",
            ["no free reserve slot"] = "reserve full",
            ["starting Ronso Rages cannot be locked"] = "starting Rage stays on",
            ["no party member could take AP"] = "no AP was given",
            ["no item could be added"] = "no item added",
            ["inventory is full"] = "inventory full",
            ["not in the party"] = "not in the party",
            ["no next sphere level in the kernel table"] = "no next S.Lv",
            ["the game learned letters that were not asked for"] = "extra letters",
        };

        /// <summary>
        /// Whether the bundled cheat mod <paramref name="mod"/> can give a reason: the save scan's four are the Primer
        /// Helper's alone (only <c>learn_primers("scanned")</c> says them), and any cheat can give the others.
        /// </summary>
        private static bool Gives(string mod, string reason)
        {
            if (reason == ModHost.NoScanReason || reason == ModHost.NoPrimersReason || reason == ModHost.NothingNewReason
                || reason == "the scan failed: the saves folder cannot be read")
                return mod == "Primer Helper";
            if (reason == "not during a cutscene or while the menu is locked"
                || reason == "not during a blitzball game"
                || reason == "the front line must keep at least one member"
                || reason == "the game refused the party swap"
                || reason == "the game refused moving to reserve"
                || reason == "no free reserve slot"
                || reason == "starting Ronso Rages cannot be locked")
                return mod == "Save Editor";
            return true;
        }

        /// <summary>
        /// No reason falls through to a long or empty toast (B370's review): every reason the host can give, and every
        /// fixed one the game answers with, is said by its short form, and that shows whole after any bundled cheat
        /// mod's name, as the feed's own font draws it (a name it does not fit behind is cut); a mod that can give
        /// the reason keeps its whole name. A reason nobody has written a short form for yet fails here.
        /// </summary>
        [Test]
        public void EveryReasonIsSaidShortAndShowsWholeAfterABundledModsName()
        {
            var reasons = HostReasons();
            reasons.AddRange(GameReasons());
            var problems = new List<string>();
            using (var feed = new FeedMeasure())
            {
                foreach (string reason in reasons)
                {
                    string key = reason ?? "";
                    string shortForm;
                    if (!SaidShort.TryGetValue(key, out shortForm))
                    {
                        problems.Add($"'{key}': no short form is written for this reason");
                        continue;
                    }
                    foreach (string mod in BundledCheatMods)
                    {
                        string toast = ModHost.CheatRefusalToast(mod, reason);
                        string said = ReasonOf(toast);
                        if (said != shortForm) problems.Add($"{mod}: '{key}' is said '{toast}', wanted '{shortForm}' after the name");
                        if (Gives(mod, reason) && toast != mod + ": " + shortForm)
                            problems.Add($"{mod} can give '{key}', so its name shows whole: the toast is '{toast}'");
                        JudgeWidth(mod + ", '" + key + "'", toast, feed, problems);
                    }
                }
            }
            Assert.That(problems, Is.Empty);
            TestContext.Out.WriteLine($"{reasons.Count} reasons, {BundledCheatMods.Length} bundled names");
        }

        /// <summary>The words of a toast after its "name: " part.</summary>
        private static string ReasonOf(string toast)
        {
            int colon = toast.IndexOf(": ", StringComparison.Ordinal);
            return colon < 0 ? "" : toast.Substring(colon + 2);
        }

        /// <summary>A toast no wider than a pickup feed's row, as its own font draws it.</summary>
        private static void JudgeWidth(string where, string toast, FeedMeasure feed, List<string> problems)
        {
            float width = feed.Width(toast);
            if (width > PickupFeed.TextMaxWidth)
                problems.Add($"{where}: '{toast}' is {width:0} px wide, and a pickup feed row shows {PickupFeed.TextMaxWidth:0} px");
        }

        /// <summary>
        /// The game's refusals with a detail in them (a number, an address), which no table can know.
        /// </summary>
        private static readonly string[] GameReasonsWithDetail =
        {
            "the game did not learn primer 12", "TkMsImportantSet failed: 0x00012345", "the amount must be 1 to 99",
            "no such item (id 0x2100; valid items are 0x2000..=0x206f)",
            "no such party member (mask 0x80; members are 0 Tidus .. 6 Rikku)",
        };

        /// <summary>
        /// A mod's name has no length limit, and the game can answer with words no table knows (B370's review). The
        /// reason matters more than the name: a name too wide for the pickup feed's one line beside its reason is cut
        /// with an ellipsis and the reason still shows whole; a reason too wide to leave the name room is cut the
        /// same way; and nothing the host builds is wider than the row, as its own font draws it.
        /// </summary>
        [Test]
        public void ALongModNameOrReasonIsCutSoTheToastFitsTheFeed()
        {
            var names = new Dictionary<string, string>
            {
                ["a name of words"] = "A Mod Whose Name Goes On And On And On For Far Too Long",
                ["one long word"] = "Supercalifragilisticexpialidocious",
                ["a one-letter first word"] = "A Supercalifragilisticexpialidocious Mod",
                ["capitals"] = "A MOD WHOSE NAME GOES ON AND ON AND ON AND ON",
                ["wide letters"] = "Wmwm Wmwm Wmwm Wmwm Wmwm Wmwm",
                ["the longest bundled name"] = "Grant AP & Spheres",
            };
            string[] shortOnes = { ModHost.CheatsOff, ModHost.NothingNewReason, "not during a room change" };
            var problems = new List<string>();
            using (var feed = new FeedMeasure())
            {
                foreach (var pair in names)
                {
                    // A short reason shows whole, whatever it takes from the name
                    foreach (string reason in shortOnes)
                    {
                        string toast = ModHost.CheatRefusalToast(pair.Value, reason);
                        string said = ReasonOf(toast);
                        if (said != SaidShort[reason])
                            problems.Add($"{pair.Key}, '{reason}': the toast is '{toast}', and its reason should be '{SaidShort[reason]}' whole");
                        JudgeNameAndWidth(pair.Key, pair.Value, reason, toast, feed, problems);
                    }
                    // The game's own words with a detail in them, and one word too wide for any line
                    foreach (string reason in GameReasonsWithDetail) JudgeCutReason(pair.Key, pair.Value, reason, feed, problems);
                    JudgeCutReason(pair.Key, pair.Value, "Supercalifragilisticexpialidocious", feed, problems);
                }
            }
            // How a cut reads, pinned: whole words that fit ("A Mod…", never "A Mod Wh…"), and inside a word only
            // when no word's end leaves most of what fits ("A Supercalifragilistic…", never "A…")
            var read = new Dictionary<string, string>
            {
                ["A Mod Whose Name Goes On And On And On For Far Too Long|" + ModHost.CheatsOff] = "A Mod Whose Name…: cheats are off",
                ["A Mod Whose Name Goes On And On And On For Far Too Long|" + ModHost.NothingNewReason] = "A Mod Whose…: nothing new in saves",
                ["A Mod Whose Name Goes On And On And On For Far Too Long|the game did not learn primer 12"] = "A Mod…: the game did not learn…",
                ["A Mod Whose Name Goes On And On And On For Far Too Long|TkMsImportantSet failed: 0x00012345"] = "A Mod Whose…: TkMsImportantSet…",
                ["Supercalifragilisticexpialidocious|" + ModHost.CheatsOff] = "Supercalifragilisticex…: cheats are off",
                ["A Supercalifragilisticexpialidocious Mod|" + ModHost.CheatsOff] = "A Supercalifragilistic…: cheats are off",
                ["A MOD WHOSE NAME GOES ON AND ON AND ON AND ON|" + ModHost.CheatsOff] = "A MOD WHOSE…: cheats are off",
                ["Wmwm Wmwm Wmwm Wmwm Wmwm Wmwm|" + ModHost.CheatsOff] = "Wmwm Wmwm…: cheats are off",
                ["Grant AP & Spheres|" + ModHost.NothingNewReason] = "Grant AP &…: nothing new in saves",
                ["Grant AP & Spheres|the amount must be 1 to 99"] = "Grant AP &…: the amount must be 1…",
                ["Grant AP & Spheres|no such item (id 0x2100; valid items are 0x2000..=0x206f)"] = "Grant AP &…: no such item (id…",
            };
            foreach (var pair in read)
            {
                string[] parts = pair.Key.Split(new[] { '|' }, 2);
                string toast = ModHost.CheatRefusalToast(parts[0], parts[1]);
                if (toast != pair.Value) problems.Add($"'{pair.Key}': the toast is '{toast}', and should read '{pair.Value}'");
            }
            Assert.That(problems, Is.Empty);
        }

        /// <summary>
        /// A reason too wide for the line shows whole if it fits after <paramref name="name"/>; else its first words
        /// and an ellipsis, never the first letters of a word (one word too wide by itself is cut where the room
        /// ends). The toast starts with the mod's name and is no wider than a pickup feed's row.
        /// </summary>
        private static void JudgeCutReason(string where, string name, string reason, FeedMeasure feed, List<string> problems)
        {
            string toast = ModHost.CheatRefusalToast(name, reason);
            string said = ReasonOf(toast);
            string kept = said.EndsWith("…", StringComparison.Ordinal) ? said.Substring(0, said.Length - 1) : null;
            bool atWordsEnd = kept != null && reason.StartsWith(kept, StringComparison.Ordinal)
                && kept.Length < reason.Length && reason[kept.Length] == ' ';
            bool insideOneWord = kept != null && kept.Length >= 6 && kept.IndexOf(' ') < 0 && reason.IndexOf(' ') < 0;
            if (said != reason && !atWordsEnd && !insideOneWord)
                problems.Add($"{where}, '{reason}': the toast is '{toast}'; the reason should show whole or cut at a word's end");
            JudgeNameAndWidth(where, name, reason, toast, feed, problems);
        }

        /// <summary>
        /// A toast starts with the mod's name, cut no shorter than its first four letters, and is no wider than a
        /// pickup feed's row.
        /// </summary>
        private static void JudgeNameAndWidth(string where, string name, string reason, string toast, FeedMeasure feed,
            List<string> problems)
        {
            int colon = toast.IndexOf(": ", StringComparison.Ordinal);
            string shown = toast.Substring(0, colon < 0 ? 0 : colon);
            string kept = shown.EndsWith("…", StringComparison.Ordinal) ? shown.Substring(0, shown.Length - 1) : shown;
            if (shown != name && !(shown != kept && name.StartsWith(kept, StringComparison.Ordinal) && kept.Length < name.Length
                && kept.Length >= Math.Min(4, name.Length)))
                problems.Add($"{where}, '{reason}': the toast is '{toast}', and does not start with the mod's name");
            JudgeWidth(where + ", '" + reason + "'", toast, feed, problems);
        }

        /// <summary>
        /// The host estimates a toast's width instead of measuring it (<see cref="ModHost.ToastWidth"/>: it has no
        /// font). The estimate must never be under what the pickup feed's row draws, or a toast it lets through would
        /// be cut by the row; and not far over, or names are cut for nothing. Held to the feed's own font on the
        /// bundled toasts, the game's words and words of every letter.
        /// </summary>
        [Test]
        public void TheHostsToastWidthIsNeverUnderWhatTheFeedDraws()
        {
            var texts = new List<string>();
            foreach (string mod in BundledCheatMods)
                foreach (string form in SaidShort.Values) texts.Add(mod + ": " + form);
            texts.AddRange(GameReasonsWithDetail);
            var random = new System.Random(370);
            const string letters = "abcdefghij klmnopqrstuvwxyzABC DEFGHIJKLMNOPQRSTUVWXYZ0123456789&.,'-";
            for (int i = 0; i < 240; i++)
            {
                int length = 4 + random.Next(40);
                var chars = new char[length];
                for (int j = 0; j < length; j++) chars[j] = letters[random.Next(letters.Length)];
                string text = new string(chars).Trim();
                if (text.Length > 0) texts.Add(text);
            }
            var under = new List<string>();
            var over = new List<string>();
            using (var feed = new FeedMeasure())
            {
                foreach (string text in texts)
                {
                    float real = feed.Width(text), estimate = ModHost.ToastWidth(text);
                    if (estimate < real - 1f) under.Add($"'{text}': estimated {estimate:0.0} px, drawn {real:0} px");
                    else if (estimate > real * 1.1f + 6f) over.Add($"'{text}': estimated {estimate:0.0} px, drawn {real:0} px");
                }
            }
            Assert.That(under, Is.Empty, "the estimate is under what the row draws");
            Assert.That(over, Is.Empty, "the estimate is far over what the row draws");
        }
    }
}
