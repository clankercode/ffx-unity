using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B123 (menu-open): the game UI root keeps its paint order without moving a big layer. Moving the Esc menu's layer
    /// (every page of the menu) to the front at its first open rebuilt its render data in the open frame: 9-11 ms of repaint
    /// on x-left. These pin what moves (only small latecomers, behind the menu) and what never does (the menu and the other
    /// front layers), and that no runtime code moves a layer to the front unconditionally again.
    /// </summary>
    public sealed class UiOrderTests
    {
        private static VisualElement Named(string name) => new VisualElement { name = name };

        [Test]
        public void ALatecomerGoesBehindTheMenuAndTheMenuNeverMoves()
        {
            var root = new VisualElement();
            var window = Named("message-1");
            var menu = UiOrder.MarkFront(Named("pause-layer"));
            var saves = UiOrder.MarkFront(Named("saves"));
            var toast = UiOrder.MarkFront(Named("toast"));
            root.Add(window); root.Add(menu); root.Add(saves); root.Add(toast);
            // the boot curtain, a developer panel and the bug report: front layers added later, over everything
            var curtain = UiOrder.AddFront(root, Named("opening"));
            var pop = Named("ui-pop"); root.Add(pop);
            var mark = Named("target-mark"); root.Add(mark);
            Assert.That(UiOrder.Settle(menu), Is.EqualTo(2), "the two latecomers are moved");
            Assert.That(root.IndexOf(pop), Is.LessThan(root.IndexOf(menu)));
            Assert.That(root.IndexOf(mark), Is.LessThan(root.IndexOf(menu)));
            Assert.That(root.IndexOf(pop), Is.LessThan(root.IndexOf(mark)), "the latecomers keep their own order");
            Assert.That(root.IndexOf(window), Is.LessThan(root.IndexOf(pop)), "an older window stays under a newer one");
            Assert.That(root.IndexOf(menu), Is.LessThan(root.IndexOf(saves)));
            Assert.That(root.IndexOf(saves), Is.LessThan(root.IndexOf(toast)));
            Assert.That(root.IndexOf(toast), Is.LessThan(root.IndexOf(curtain)), "a front layer added later stays over the menu");
            Assert.That(UiOrder.Settle(menu), Is.EqualTo(0), "settled: nothing moves on the next frames");
        }

        [Test]
        public void KeepMenuAboveMovesTheWindowsNotTheMenu()
        {
            var root = new VisualElement();
            var menu = Named("menu"); var page = Named("saves"); var toast = Named("toast");
            root.Add(menu); root.Add(page); root.Add(toast);
            var message = Named("message"); root.Add(message);
            int depth(VisualElement e) => root.IndexOf(e);
            var before = (depth(menu), depth(page), depth(toast));
            Ui.KeepMenuAbove(root, menu, page, toast);
            Assert.That(depth(message), Is.LessThan(depth(menu)), "the window is under the menu");
            Assert.That((depth(menu) - before.Item1, depth(page) - before.Item2, depth(toast) - before.Item3),
                Is.EqualTo((1, 1, 1)), "the menu's three layers shifted only by the one element put before them");
            Assert.That(message.parent, Is.SameAs(root), "the window is not hidden or reparented");
        }

        [Test]
        public void ForwardMovesNothingWhenAlreadyOnTop()
        {
            var root = new VisualElement();
            var a = Named("a"); var b = Named("b");
            root.Add(a); root.Add(b);
            Assert.That(UiOrder.Forward(b), Is.False, "already last: no move, no rebuild");
            Assert.That(UiOrder.Forward(a), Is.True);
            Assert.That(root.IndexOf(a), Is.EqualTo(1));
            Assert.That(UiOrder.Forward(a), Is.False);
            Assert.That(UiOrder.Forward(Named("loose")), Is.False, "an element with no parent is left alone");
        }

        [Test]
        public void NothingBeforeTheMenuIsMoved()
        {
            var root = new VisualElement();
            var map = Named("map"); var hud = Named("hud"); var nameEntry = Named("name-entry-layer");
            var menu = UiOrder.MarkFront(Named("pause-layer"));
            root.Add(map); root.Add(hud); root.Add(nameEntry); root.Add(menu);
            Assert.That(UiOrder.Settle(menu), Is.EqualTo(0));
            Assert.That(root.Children().ToArray(), Is.EqualTo(new[] { map, hud, nameEntry, menu }));
        }

        /// <summary>
        /// Lane B123: the first Escape's own call and first tick were slow again because the methods its open path calls
        /// were never compiled ahead (<see cref="PcMenuJit"/> compiled only the methods it named). The small open-path
        /// types are compiled whole, nested types included, so a callee added later is covered.
        /// </summary>
        [Test]
        public void TheOpenPathsCalleesAreCompiledAhead()
        {
            int named = PcMenuJit.CompileType(typeof(PcMenuBackdrop), new[] { "Start" });
            int whole = PcMenuJit.CompileType(typeof(PcMenuBackdrop), null);
            Assert.That(named, Is.EqualTo(1));
            Assert.That(whole, Is.GreaterThan(20), "Start's callees (CutGlass, EndCrossfade, BindStillImage, ...) too");
            Assert.That(PcMenuJit.CompileType(typeof(FFXU.Runtime.AudioPauseHolds), null), Is.GreaterThan(3), "B81's sound hold");
            Assert.That(PcMenuJit.CompileType(null, null), Is.EqualTo(0));
        }

        [Test]
        public void NameEntryStaysUnderMenuAndDoesNotPingPongWhenPaused()
        {
            var root = new VisualElement();
            var safe = Named("safe-area");
            var scan = Named(UiOrder.ScanLayerName);
            var nameEntry = Named("name-entry-layer");
            var menu = UiOrder.MarkFront(Named("pause-layer"));
            var saves = UiOrder.MarkFront(Named("saves-layer"));
            var toast = UiOrder.MarkFront(Named("save-notice-safe"));
            var report = UiOrder.MarkFront(Named("pc-report-layer"));
            root.Add(safe); root.Add(scan); root.Add(nameEntry); root.Add(menu); root.Add(saves); root.Add(toast); root.Add(report);
            var late = Named("ui-pop"); root.Add(late);

            // NameEntry settles any latecomers behind itself without ever moving over front layers or ping-ponging with Scan
            Assert.That(UiOrder.PlaceUnderFront(nameEntry), Is.False, "already under front tier even with battle-scan-safe present");
            Assert.That(UiOrder.Settle(nameEntry), Is.EqualTo(1));
            Assert.That(UiOrder.PlaceUnderFront(nameEntry), Is.False, "no ping-pong on next frame");
            Assert.That(UiOrder.Settle(nameEntry), Is.EqualTo(0), "no ping-pong settle on next frame");
            Assert.That(root.IndexOf(scan), Is.LessThan(root.IndexOf(nameEntry)));
            Assert.That(root.IndexOf(late), Is.LessThan(root.IndexOf(nameEntry)));
            Assert.That(root.IndexOf(nameEntry), Is.LessThan(root.IndexOf(menu)));
            Assert.That(root.IndexOf(menu), Is.LessThan(root.IndexOf(toast)));
            Assert.That(root.IndexOf(toast), Is.LessThan(root.IndexOf(report)));

            // Opening Esc while NameEntry is up settles nothing and moves nothing on subsequent frames
            Ui.KeepMenuAbove(root, menu, saves, toast);
            Assert.That(UiOrder.Settle(nameEntry), Is.EqualTo(0));
            Assert.That(UiOrder.Settle(menu), Is.EqualTo(0));
            Assert.That(root.IndexOf(nameEntry), Is.LessThan(root.IndexOf(menu)));
        }

        [Test]
        public void BattleOverlaysGoOverBattleAndUnderFrontTierImmediately()
        {
            var root = new VisualElement();
            var safe = Named("safe-area");
            var menu = Named("pause-layer");       // recognized by UiOrder.FrontNames even before MarkFront
            var toast = Named("save-notice-safe");
            var report = Named("pc-report-layer");
            root.Add(safe); root.Add(menu); root.Add(toast); root.Add(report);

            var mark = UiOrder.AddUnderFront(root, Named("target-mark"));
            var pop = Named("ui-pop"); root.Add(pop);
            Assert.That(UiOrder.PlaceUnderFront(pop), Is.True);
            Assert.That(UiOrder.PlaceUnderFront(pop), Is.False, "already under front: no second move");

            Assert.That(root.IndexOf(safe), Is.LessThan(root.IndexOf(mark)), "target marks draw over battle HUD");
            Assert.That(root.IndexOf(safe), Is.LessThan(root.IndexOf(pop)), "battle pops draw over battle HUD");
            Assert.That(root.IndexOf(mark), Is.LessThan(root.IndexOf(menu)), "under Esc menu");
            Assert.That(root.IndexOf(pop), Is.LessThan(root.IndexOf(toast)), "under toasts even before Esc opens");
            Assert.That(root.IndexOf(pop), Is.LessThan(root.IndexOf(report)), "under BugReports in battle");
            Assert.That(UiOrder.Settle(menu), Is.EqualTo(0));
        }

        [Test]
        public void ModWindowsStayUnderGameUiAndScanStaysOverBattleOverlays()
        {
            var root = new VisualElement();
            var resultsBackdrop = Named("battle-results-backdrop");
            var safe = Named(SafeArea.Name);
            var scan = Named(UiOrder.ScanLayerName);
            var menu = UiOrder.MarkFront(Named("pause-layer"));
            var toast = UiOrder.MarkFront(Named("save-notice-safe"));
            var report = UiOrder.MarkFront(Named("pc-report-layer"));
            root.Add(resultsBackdrop); root.Add(safe); root.Add(scan); root.Add(menu); root.Add(toast); root.Add(report);

            // Mod windows (e.g. Encounter counter HP bars) insert below game UI, never over Scan or HUD.
            var modFull = UiOrder.AddUnderGameUi(root, Named("mod-windows-full"));
            var modSafe = UiOrder.AddUnderGameUi(root, Named("mod-windows-safe"));
            Assert.That(UiOrder.PlaceUnderGameUi(modFull), Is.False, "already under game UI: no second move");
            Assert.That(UiOrder.PlaceUnderGameUi(modSafe), Is.False, "already under game UI: no second move");

            // Battle overlays (damage pops, target marks) insert over safe-area and under Scan and FrontNames.
            var mark = UiOrder.AddUnderBattleModal(root, Named("target-mark"));
            var pop = Named("ui-pop"); root.Add(pop);
            Assert.That(UiOrder.PlaceUnderBattleModal(pop), Is.True);
            Assert.That(UiOrder.PlaceUnderBattleModal(pop), Is.False, "already under Scan/front: no second move");

            Assert.That(root.IndexOf(modFull), Is.LessThan(root.IndexOf(resultsBackdrop)), "mod full sits under battle results backdrop");
            Assert.That(root.IndexOf(modSafe), Is.LessThan(root.IndexOf(safe)), "mod safe sits under game SafeArea");
            Assert.That(root.IndexOf(safe), Is.LessThan(root.IndexOf(mark)), "target marks sit over battle HUD");
            Assert.That(root.IndexOf(safe), Is.LessThan(root.IndexOf(pop)), "damage pops sit over battle HUD");
            Assert.That(root.IndexOf(mark), Is.LessThan(root.IndexOf(scan)), "Scan popup sits over target marks");
            Assert.That(root.IndexOf(pop), Is.LessThan(root.IndexOf(scan)), "Scan popup sits over damage pops");
            Assert.That(root.IndexOf(scan), Is.LessThan(root.IndexOf(menu)), "Scan popup sits under Esc menu");
            Assert.That(root.IndexOf(scan), Is.LessThan(root.IndexOf(toast)), "Scan popup sits under toasts");
            Assert.That(root.IndexOf(scan), Is.LessThan(root.IndexOf(report)), "Scan popup sits under BugReports");
            Assert.That(UiOrder.Settle(menu), Is.EqualTo(0));
        }

        /// <summary>
        /// Lane B478: a float word that outlives its battle is drawn over the battle results' glass, which paints over
        /// everything under the game's UI tier. For that time the mod HUD layer sits just over the results' backdrop:
        /// under the game's safe area (the results' own panel and text are in it), the battle windows, name entry, the
        /// Esc menu, the saves page, toasts and the bug report. It goes back under the game's UI tier when the word has
        /// ended (the lane's review).
        /// </summary>
        [Test]
        public void AWordLayerOverTheResultsStaysUnderTheGamesOwnScreensAndTheFrontTier()
        {
            var root = new VisualElement();
            var menu = UiOrder.MarkFront(Named("pause-layer"));
            var toast = UiOrder.MarkFront(Named("save-notice-safe"));
            var report = UiOrder.MarkFront(Named("pc-report-layer"));
            root.Add(menu); root.Add(toast); root.Add(report);
            var hud = UiOrder.AddUnderGameUi(root, Named("mod-hud-root"));
            Assert.That(UiOrder.PlaceOverResults(hud), Is.False, "no results yet: nothing moves");
            Assert.That(root.IndexOf(hud), Is.EqualTo(0));

            // What the game has while its results are up: the backdrop right before the safe area, both under the front tier
            var resultsBackdrop = Named("battle-results-backdrop");
            var safe = Named(SafeArea.Name);
            var scan = Named(UiOrder.ScanLayerName);
            var nameEntry = Named("name-entry-layer");
            var saves = UiOrder.MarkFront(Named("saves-layer"));
            root.Insert(root.IndexOf(menu), resultsBackdrop);
            root.Insert(root.IndexOf(menu), safe);
            root.Insert(root.IndexOf(menu), scan);
            root.Insert(root.IndexOf(menu), nameEntry);
            root.Add(saves); // the saves page is built at its first open, over everything

            Assert.That(UiOrder.PlaceOverResults(hud), Is.True);
            Assert.That(root.IndexOf(hud), Is.EqualTo(root.IndexOf(resultsBackdrop) + 1), "just over the results' backdrop");
            Assert.That(root.IndexOf(hud), Is.LessThan(root.IndexOf(safe)), "under the safe area: the results' panel and text are in it");
            Assert.That(root.IndexOf(hud), Is.LessThan(root.IndexOf(scan)), "under the battle windows");
            Assert.That(root.IndexOf(hud), Is.LessThan(root.IndexOf(nameEntry)), "under name entry");
            Assert.That(root.IndexOf(hud), Is.LessThan(root.IndexOf(menu)), "under the Esc menu");
            Assert.That(root.IndexOf(hud), Is.LessThan(root.IndexOf(toast)), "under the toasts");
            Assert.That(root.IndexOf(hud), Is.LessThan(root.IndexOf(report)), "under the bug report");
            Assert.That(root.IndexOf(hud), Is.LessThan(root.IndexOf(saves)), "under the saves page");
            Assert.That(UiOrder.PlaceOverResults(hud), Is.False, "already over the results: no second move");
            Assert.That(UiOrder.Settle(menu), Is.EqualTo(0), "the Esc menu's settle moves nothing");

            // The word has ended: the layer goes back under the game's UI tier, and nothing else moved
            Assert.That(UiOrder.PlaceUnderGameUi(hud), Is.True);
            Assert.That(root.Children().ToArray(),
                Is.EqualTo(new[] { hud, resultsBackdrop, safe, scan, nameEntry, menu, toast, report, saves }));

            // Left alone: a layer with no parent, one under a root with no results backdrop, one already past the backdrop
            Assert.That(UiOrder.PlaceOverResults(Named("loose")), Is.False);
            var other = new VisualElement();
            var layer = Named("mod-hud-root"); other.Add(layer);
            Assert.That(UiOrder.PlaceOverResults(layer), Is.False, "no backdrop in that root: nothing moves");
            Assert.That(other.IndexOf(layer), Is.EqualTo(0));
            var latecomer = Named("ui-pop"); root.Add(latecomer);
            Assert.That(UiOrder.PlaceOverResults(latecomer), Is.False, "a layer already after the backdrop is not pulled back");
            Assert.That(root.IndexOf(latecomer), Is.EqualTo(root.childCount - 1));
        }

        /// <summary>
        /// The class of the bug: a big layer moved to the front unconditionally (every frame, or at each open). Every
        /// <c>BringToFront</c>, <c>SendToBack</c>, <c>PlaceInFront</c> or <c>PlaceBehind</c> call in the runtime UI code goes
        /// through <see cref="UiOrder"/> (which moves nothing when the order is right) or names its reason on the line (<c>order:</c>).
        /// </summary>
        [Test]
        public void NoRuntimeCodeMovesALayerUnconditionally()
        {
            var offenders = Directory.GetFiles("Assets/FFXU/Runtime", "*.cs", SearchOption.AllDirectories)
                .Where(f => Path.GetFileName(f) != "UiOrder.cs")
                .SelectMany(f => File.ReadAllLines(f).Select((line, i) => (f, i, line)))
                .Where(x =>
                {
                    if (!x.line.Contains("ToFront") && !x.line.Contains("ToBack") && !x.line.Contains("PlaceInFront") && !x.line.Contains("PlaceBehind")) return false;
                    if (x.line.Contains("order:")) return false;
                    int comment = x.line.IndexOf("//", System.StringComparison.Ordinal);
                    string code = comment >= 0 ? x.line.Substring(0, comment) : x.line;
                    return Regex.IsMatch(code, @"\b(BringToFront|SendToBack|PlaceInFront|PlaceBehind)\s*\(");
                })
                .Select(x => $"{x.f}:{x.i + 1}: {x.line.Trim()}")
                .ToArray();
            Assert.That(offenders, Is.Empty, "use UiOrder.Forward / UiOrder.Settle / UiOrder.AddUnderFront, or say why on the line with 'order:'");
        }
        // [[T2B
        /// <summary>
        /// B464 review: in battle the battle HUD (the party panel, the command menu) painted over a rule editor the player had
        /// opened and hid its buttons. The layers of the windows the player works in go right over the game's UI tier (after
        /// the battle results backdrop and the safe area), and stay under what must draw over them: battle feedback, Scan, the
        /// Esc menu, toasts, the bug report. The mod layers that hold counters and HP bars keep their place under game UI
        /// (<see cref="ModWindowsStayUnderGameUiAndScanStaysOverBattleOverlays"/>).
        /// </summary>
        [Test]
        public void AModLayerOverTheBattleHudSitsOverGameUiAndUnderFeedbackScanAndTheFrontTier()
        {
            var root = new VisualElement();
            var resultsBackdrop = Named("battle-results-backdrop");
            var safe = Named(SafeArea.Name);
            var scan = Named(UiOrder.ScanLayerName);
            var menu = UiOrder.MarkFront(Named("pause-layer"));
            var toast = UiOrder.MarkFront(Named("save-notice-safe"));
            var report = UiOrder.MarkFront(Named("pc-report-layer"));
            root.Add(resultsBackdrop); root.Add(safe); root.Add(scan); root.Add(menu); root.Add(toast); root.Add(report);
            var modSafe = UiOrder.AddUnderGameUi(root, Named("mod-windows-safe"));

            // built after the menu opened: they land last, over everything, until they are placed
            var overFull = Named(UiOrder.OverHudFullLayerName); root.Add(overFull);
            var overSafe = Named(UiOrder.OverHudLayerName); root.Add(overSafe);
            Assert.That(UiOrder.PlaceOverGameUi(overFull, overSafe), Is.True, "moved from over everything to just over the game's UI");
            Assert.That(root.IndexOf(overFull), Is.EqualTo(root.IndexOf(safe) + 1), "right after the safe area: over the results' backdrop and the battle HUD");
            Assert.That(root.IndexOf(overSafe), Is.EqualTo(root.IndexOf(overFull) + 1), "the safe-area layer paints over the full-screen one");
            Assert.That(UiOrder.PlaceOverGameUi(overFull, overSafe), Is.False, "in place: no second move, no rebuild");
            Assert.That(root.IndexOf(modSafe), Is.LessThan(root.IndexOf(overFull)), "the mod windows without a control in them stay under the game's UI");
            Assert.That(root.IndexOf(overSafe), Is.LessThan(root.IndexOf(scan)), "under Scan");
            Assert.That(root.IndexOf(overSafe), Is.LessThan(root.IndexOf(menu)), "under the Esc menu");
            Assert.That(root.IndexOf(overSafe), Is.LessThan(root.IndexOf(toast)), "under toasts");
            Assert.That(root.IndexOf(overSafe), Is.LessThan(root.IndexOf(report)), "under the bug report");
            Assert.That(UiOrder.Settle(menu), Is.EqualTo(0), "the Esc menu's settle moves nothing");

            // battle feedback made while such a window is open (a damage pop, a target mark) draws over it, as over the HUD
            var pop = Named("ui-pop"); root.Add(pop);
            Assert.That(UiOrder.PlaceUnderBattleModal(pop), Is.True);
            Assert.That(root.IndexOf(overSafe), Is.LessThan(root.IndexOf(pop)), "damage pops draw over a window over the HUD");
            Assert.That(root.IndexOf(pop), Is.LessThan(root.IndexOf(scan)));

            // left alone: layers with no parent, and layers under a root with none of the game's UI in it
            Assert.That(UiOrder.PlaceOverGameUi(Named("loose"), Named("loose2")), Is.False);
            var other = new VisualElement();
            var a = Named("a"); var b = Named("b");
            other.Add(a); other.Add(b);
            Assert.That(UiOrder.PlaceOverGameUi(a, b), Is.False, "no safe area in that root: nothing moves");
            Assert.That(other.IndexOf(a), Is.EqualTo(0));
        }
        // T2B]]

    }
}
