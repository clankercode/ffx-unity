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
            private long _nextTicket = 1;

            public bool CheatsAllowed => Allowed;

            private long Send(string cheat, out string error)
            {
                error = Refusal ?? "";
                if (Refusal != null) return 0;
                Sent.Add(cheat);
                return _nextTicket++;
            }

            private int Result(long ticket, out string json) => Answers.TryGetValue(ticket, out json) ? 1 : 0;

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
        /// draws its rows with the font and size they have in play, so a toast's width is the one the player sees.
        /// </summary>
        private sealed class ToastPanel : IDisposable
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
                if (theme != null) Root.styleSheets.Add(theme);
                var sheet = Resources.Load<StyleSheet>("ffxu");
                if (sheet != null) Root.styleSheets.Add(sheet);
                var font = Resources.Load<Font>("Lato-Regular");
                if (font != null)
                {
                    _font = FontAsset.CreateFontAsset(font);
                    if (_font != null)
                        Root.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromSDFFont(_font));
                }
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
                if (_font != null) UnityEngine.Object.DestroyImmediate(_font);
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

        /// <summary>
        /// One toast against the rule (lane B370): it is the expected text, which leads with the reason (or, for a
        /// grant that went through, with how many were learned); every number in it is the button's own; and it shows
        /// whole in the pickup feed, which is one line. A reason that is long by itself (<paramref name="mustFit"/>
        /// false) may be cut at its end: what matters is that it comes first. What is wrong goes to
        /// <paramref name="problems"/>.
        /// </summary>
        private static void JudgeToast(string where, string toast, string expected, int? button, FeedMeasure feed,
            List<string> problems, bool mustFit = true, bool bold = true)
        {
            if (toast == null) { problems.Add($"{where}: no toast was shown, wanted '{expected}'"); return; }
            if (toast != expected) problems.Add($"{where}: the toast is '{toast}', wanted '{expected}'");
            if (button is int n)
                foreach (Match m in Regex.Matches(toast, @"\d+"))
                    if (int.Parse(m.Value, CultureInfo.InvariantCulture) != n)
                        problems.Add($"{where}: '{toast}' says {m.Value} where the button says {n}");
            if (!mustFit) return;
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
                JudgeToast("Esc › Mods with no game loaded", LastToast(svc, modId), name + "no game is loaded", fromSaves, feed, problems);
                svc.Known = 0x03ff_ffff;   // everything the saves hold is known already
                Run("learn-saves");
                JudgeToast("Esc › Mods with nothing new in the saves", LastToast(svc, modId),
                    name + "nothing new in saves", fromSaves, feed, problems);
                Assert.That(svc.Logs(modId), Has.Some.Contain("cheat learn 0 primers from my saves: refused: " + ModHost.NothingNewReason));
                svc.Known = 0x3;

                // The game is not running: the service's refusal at once
                svc.LearnRefusal = "the game is not running";
                Run("learn-saves");
                JudgeToast("Esc › Mods with the game not running", LastToast(svc, modId), name + "the game is not running", fromSaves, feed, problems);
                svc.LearnRefusal = null;

                // Sent, and the game thread's refusal: the reason alone, no "refused:" before it
                host.Click(win, learnSaves);
                Assert.That(svc.Learns, Is.EqualTo(new[] { 0x01ff_ffffu }));
                svc.Answers[1] = "{\"ok\":false,\"error\":\"not while a save is written or loaded\",\"mask_after\":3}";
                int toasts = CountToasts(svc, modId);
                host.PollCheats();
                Assert.That(CountToasts(svc, modId) - toasts, Is.EqualTo(1));
                JudgeToast("the game thread's refusal", LastToast(svc, modId), name + "not while a save is written or loaded", fromSaves, feed, problems,
                    mustFit: false);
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
                    JudgeToast(id + " without cheats = true", LastToast(svc, "plain-" + id), "Mod plain-" + id + ": " + ModHost.CheatsNotAsked,
                        null, feed, problems, mustFit: false);
                }
                Assert.That(svc.Logs("cap"), Has.Some.Contain("cheat grant 500 AP to member 0: refused: " + ModHost.CheatsOff), "the log keeps what was asked");
                Assert.That(svc.Logs("cair"), Has.Some.Contain("cheat unlock all airship destinations: refused: " + ModHost.CheatsOff));

                // The bundled cheat mods' names, as their own rows draw them (they leave the cheat refusal to the host)
                foreach (string bundled in new[] { "Primer Helper", "Grant AP & Spheres", "Airship Helper" })
                {
                    string toast = bundled + ": " + CheatOffToast;
                    float width = feed.Width(toast);
                    if (width > PickupFeed.TextMaxWidth)
                        problems.Add($"'{toast}' is {width:0} px wide, and a pickup feed row shows {PickupFeed.TextMaxWidth:0} px");
                }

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
                JudgeToast("grant_item answered no", LastToast(svc, "citem"), "Mod citem: inventory is full", null, feed, problems);
                JudgeToast("unlock_airship answered no", LastToast(svc, "cair"), "Mod cair: not in battle", null, feed, problems);
                JudgeToast("learn_primers answered no", LastToast(svc, "cprim"), "Mod cprim: not in battle", null, feed, problems);
                Assert.That(svc.Logs("cap"), Has.Some.Contain("cheat grant AP: refused: not in battle"), "the log keeps 'refused:'");

                // The service's own refusal at once
                svc.Refusal = "the game is not running";
                Assert.That(host.RunAction("cair", "go"), Is.Null);
                JudgeToast("unlock_airship with the game not running", LastToast(svc, "cair"), "Mod cair: the game is not running", null, feed, problems);
                svc.Refusal = null;

                // At most 8 grants of a mod wait at once: the ninth is refused
                for (int i = 0; i < 8; i++) Assert.That(host.RunAction("cap", "go"), Is.Null);
                Assert.That(host.RunAction("cap", "go"), Is.Null);
                JudgeToast("the ninth grant waiting", LastToast(svc, "cap"), "Mod cap: 8 grants are already waiting for the game", null, feed, problems,
                    mustFit: false);
            }

            Assert.That(problems, Is.Empty);
        }
    }
}
