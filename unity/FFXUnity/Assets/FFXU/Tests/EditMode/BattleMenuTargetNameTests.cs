// FFXU (lane B441, battle-small-4): the Target list shows every name whole. Owner report, build 202 (Bevelle, Seymour
// Natus): "Target names shouldn't be cut off like this" ("Seymour Na..." beside "HP 22001 / 36000"). A row wraps: what
// has no room beside the name (the aimed fiend's HP, its status chips) goes under it, and every row stays as tall as the
// game's row of one line, so the list keeps its shape as the aim moves; chips that would take a third line hide behind
// "+N". A name too long for the row beside its cursor is shown one size smaller; one too long for any one-line size (a
// mod's: none of the game's is) whole on two lines, in a taller row. The census measures every fiend's name in every
// language of the game, and the widest party name, in a real laid-out row.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.DebugTools;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class BattleMenuTargetNameTests
    {
        /// <summary>The window the Target list is shown in: 16:9 and 4:3, UI 85 %, 100 % and 150 %.</summary>
        private static readonly (int Width, int Height, float UiScale)[] Screens =
        {
            (1920, 1080, 0.85f), (1920, 1080, 1.00f), (1920, 1080, 1.50f),
            (1440, 1080, 0.85f), (1440, 1080, 1.00f), (1440, 1080, 1.50f),
            (1024, 768, 1.00f),
        };

        /// <summary>BattleMenuView's own width for the window while targeting (its party-list width).</summary>
        private const float TargetingWidth = 388f;

        /// <summary>The widest HP line Sensor shows: seven digits either side of the slash.</summary>
        private const string LongHp = "HP 1296208 / 1300000";

        /// <summary>
        /// A Target row's height: its body, a name's line (26 px) over the HP's (15 px), and the row's own border. The
        /// game's row of one line is 41-42 px, by its label's line, padding and margins, as the player lays it out.
        /// Asserted within two pixels of the screen (<see cref="Pixel"/>).
        /// </summary>
        private const float RowHeight = 42f;

        /// <summary>A row whose name takes two lines: 10 px taller, for the name's second line.</summary>
        private const float TallRowHeight = 52f;

        /// <summary>
        /// A pixel of the screen at a window and UI scale. The layout rounds every box to whole ones, so two boxes of
        /// one size in the theme differ by one where they lie on a fraction of a pixel, and a row's body and its border,
        /// rounded apart, make it up to two over its size.
        /// </summary>
        private static float Pixel(int w, int h, float scale)
        {
            var reference = SafeArea.Reference(w, h);
            float k = Mathf.Min(w / (float)reference.x, h / (float)reference.y);
            return 1.01f / (k * InterfaceScale.Panel(scale, w, h));
        }

        /// <summary>The fiends a shown list has (the game's target mask as the tests stage it).</summary>
        private const int Rows = 4;

        /// <summary>
        /// The last step of the battle menu's frame for a Target list (BattleMenuView.Render): each row's status chips,
        /// packed by the room the row's parts have just been given. A test stages the names after the render, so it calls
        /// the step again for them.
        /// </summary>
        private static readonly MethodInfo RenderRowStatuses =
            typeof(BattleMenuView).GetMethod("RenderTargetRowStatuses", BindingFlags.Instance | BindingFlags.NonPublic)!;

        private static ulong Mask(params int[] bits)
        {
            ulong m = 0;
            foreach (int bit in bits) m |= 1UL << bit;
            return m;
        }

        private static Label NameLabel(VisualElement row) => row.Q<Label>(className: "ui-row-label")!;

        private static float TextWidth(Label label, string text) =>
            label.MeasureTextSize(text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x;

        /// <summary>The size a name is shown at, by its label's tier class (BattleListRowFit.ApplyTier).</summary>
        internal static LabelFitTier TierOf(Label label) =>
            label.ClassListContains(BattleListRowFit.ClassTight) ? LabelFitTier.Tight
            : label.ClassListContains(BattleListRowFit.ClassCompact) ? LabelFitTier.Compact
            : label.ClassListContains(BattleListRowFit.ClassSmall) ? LabelFitTier.Small
            : label.ClassListContains(BattleListRowFit.ClassTwoLine) ? LabelFitTier.TwoLine
            : LabelFitTier.Normal;

        /// <summary>
        /// The room a row's name has beside its cursor, as MenuList's fit takes it: the row's inner width less the
        /// cursor's width and margins and the name's own margins and padding.
        /// </summary>
        private static float NameRoom(VisualElement row, Label label)
        {
            float room = row.contentRect.width;
            var parts = label.parent!;
            for (int i = 0; i < parts.childCount; i++)
            {
                var part = parts[i];
                if (!part.ClassListContains("ui-cursor") || part.style.display.value == DisplayStyle.None) continue;
                if (part.layout.width > .1f) room -= part.layout.width;
                room -= part.resolvedStyle.marginLeft + part.resolvedStyle.marginRight;
            }
            return room - label.resolvedStyle.marginLeft - label.resolvedStyle.marginRight
                - label.resolvedStyle.paddingLeft - label.resolvedStyle.paddingRight;
        }

        /// <summary>A row and its parts as laid out: the log of a row that is not as expected.</summary>
        private static string Parts(VisualElement row)
        {
            var s = new StringBuilder();
            var r = row.resolvedStyle;
            var body = row.Q(className: "ui-row-body")!;
            s.Append(string.Format(CultureInfo.InvariantCulture, " [row inner {0:F1}x{1:F1}, minH {2:F1}; body {3:F1}x{4:F1} at {5:F1}]",
                row.contentRect.width, row.contentRect.height, r.minHeight, body.layout.width, body.layout.height, body.layout.y));
            for (int i = 0; i < body.childCount; i++)
            {
                var c = body[i];
                var l = c.layout;
                var st = c.resolvedStyle;
                s.Append(string.Format(CultureInfo.InvariantCulture,
                    " {0}:{1}({2}) {3} at {4:F1},{5:F1} {6:F1}x{7:F1} pad {8:F1}/{9:F1} mar {10:F1}/{11:F1}/{12:F1}/{13:F1} grow {14:F0} shrink {15:F0} basis {16} minW {17} fs {18:F1} ws {19} '{20}'",
                    i, c.GetType().Name, string.Join(" ", c.GetClasses()), c.style.display.value == DisplayStyle.Flex ? "shown" : c.style.display.value.ToString(),
                    l.x, l.y, l.width, l.height, st.paddingTop, st.paddingBottom, st.marginTop, st.marginRight, st.marginBottom, st.marginLeft,
                    st.flexGrow, st.flexShrink, st.flexBasis, st.minWidth, st.fontSize, st.whiteSpace, c is Label lb ? lb.text : ""));
            }
            return s.Append(']').ToString();
        }

        /// <summary>
        /// The battle menu's Target list as BattleMenuView shows it while targeting, with the game's fonts for every
        /// language: each fiend's status chips (lane B424) in its row, then the names and HP lines a test gives.
        /// </summary>
        private sealed class Shown : IDisposable
        {
            internal readonly BattleMenuListFitTests.LayoutHost Host = new(cjkFallbacks: true);
            internal readonly BattleMenuView Menu;
            private readonly GameObject _go;
            private readonly FfxGame _game = new(false);
            private readonly UiText _text = new();
            private readonly Snapshot _snap = Targeting();
            private string[] _names = Array.Empty<string>(), _hps = Array.Empty<string>();
            private ulong[] _statuses = Array.Empty<ulong>();
            private int _aim;

            internal Shown()
            {
                _text.Bind(_game, 1);
                _go = new GameObject("battle-target-name-test");
                _go.SetActive(false);
                Menu = new BattleMenuView(Host.Root, _go.AddComponent<Ui>());
                Menu.Panel.style.width = TargetingWidth;
                Menu.Panel.style.display = DisplayStyle.Flex;
            }

            /// <summary>Four fiends aimed at, as the game's own battle menu state has it.</summary>
            private static Snapshot Targeting()
            {
                var snap = new Snapshot { Update = 77 };
                snap.World.Battle = true;
                snap.Menus.BattleIds = Array.Empty<byte>();
                snap.Menus.BattleWindow = 1;
                snap.Menus.BattleTarget.Open = true;
                snap.Menus.BattleTarget.Side = 0;
                snap.Menus.BattleTarget.Character = 0;
                snap.Menus.BattleTarget.Mask = 0xF;
                snap.Menus.BattleTarget.Count = Rows;
                for (int i = 0; i < Rows; i++) snap.Battlers.Add(new Battler { Index = (byte)i, Exists = true });
                return snap;
            }

            /// <summary>Shows the list with each fiend's name, HP line ("" none) and statuses; <paramref name="aim"/>: the row aimed at.</summary>
            internal void Show(string[] names, string[] hps, ulong[] statuses, int aim)
            {
                Assert.That(names.Length, Is.EqualTo(Rows), "four fiends, as the staged target mask has");
                var view = BattleData.Shared.View;
                view.List.Open = false;
                view.HasTargetLists = false;
                view.BattleActive = true;
                view.ActingActor = BattleView.NoActor;
                view.BattlerCount = Rows;
                for (int i = 0; i < Rows; i++)
                {
                    view.Battlers[i].Index = i;
                    view.Battlers[i].HasStatusMask = true;
                    view.Battlers[i].StatusMask = statuses[i];
                }
                _names = names; _hps = hps; _statuses = statuses; _aim = aim;
                Present();
            }

            /// <summary>
            /// One frame of the list as the game draws it, with the names and HP lines a test stages where the game's
            /// own would be: the menu renders, the names go in, then the chips are packed again for them (in the game
            /// the names are the game's own and the chips follow them in the render).
            /// </summary>
            private void Present()
            {
                Menu.Render(_snap, _text);
                Menu.Targets.Present(_names, cursor: _aim < 0 ? 0 : _aim, scope: 1, enabled: null, local: null, counts: _hps, greyed: null);
                RenderRowStatuses.Invoke(Menu, null);
            }

            /// <summary>
            /// The list as the player has it a frame or two on: shown and laid out, then shown again, a row's chips
            /// filling one row or two by the room its parts were laid out in, and laid out.
            /// </summary>
            internal void LayOut(int w, int h, float scale)
            {
                Host.LayoutAt(w, h, scale);
                Present();
                Host.LayoutAt(w, h, scale);
            }

            /// <summary>
            /// The chips a row's strip shows, as laid out: each whole and inside its row, over neither the name nor the HP.
            /// </summary>
            /// <param name="count">The row's HP label, or null where the row shows none.</param>
            internal List<Rect> Chips(int row, VisualElement rowEl, Label name, Label? count, string where)
            {
                var chips = new List<Rect>();
                var strip = Menu.TargetStatusStripAt(row);
                if (strip == null) return chips;
                for (int i = 0; i < strip.Root.childCount; i++)
                {
                    var chip = strip.Root[i];
                    if (chip.style.display.value == DisplayStyle.None) continue;
                    Rect r = chip.worldBound;
                    chips.Add(r);
                    string chipText = ((Label)chip).text;
                    Assert.That(r.xMax, Is.LessThanOrEqualTo(rowEl.worldBound.xMax + .75f), $"chip '{chipText}' ends inside the row ({where}){Parts(rowEl)}");
                    Assert.That(r.yMax, Is.LessThanOrEqualTo(rowEl.worldBound.yMax + .75f), $"chip '{chipText}' ends inside the row ({where}){Parts(rowEl)}");
                    Assert.That(r.xMin >= name.worldBound.xMax - .5f || r.yMin >= name.worldBound.yMax - .5f, Is.True,
                        $"chip '{chipText}' is beside the name or under it ({where}){Parts(rowEl)}");
                    if (count != null && count.text.Length > 0)
                        Assert.That(r.Overlaps(count.worldBound), Is.False, $"chip '{chipText}' lies over the HP ({where}){Parts(rowEl)}");
                }
                return chips;
            }

            public void Dispose()
            {
                Menu.Dispose();
                var view = BattleData.Shared.View;
                view.BattlerCount = 0;
                view.BattleActive = false;
                for (int i = 0; i < Rows; i++) view.Battlers[i].HasStatusMask = false;
                UnityEngine.Object.DestroyImmediate(_go);
                Host.Dispose();
                _game.Dispose();
            }
        }

        /// <summary>Whether a row's part lies under the name's line rather than beside the name.</summary>
        private static bool Under(Rect part, Label name) => part.yMin >= name.worldBound.yMax - .5f;

        /// <summary>How far apart the tops of the chips lie: nothing where they share one line.</summary>
        private static float Spread(List<Rect> chips) => chips.Count == 0 ? 0f : chips.Max(r => r.yMin) - chips.Min(r => r.yMin);

        private static string Tops(List<Rect> chips) =>
            string.Join(", ", chips.Select(r => r.yMin.ToString("F1", CultureInfo.InvariantCulture)));

        /// <summary>The statuses of a mask the target rows draw chips for.</summary>
        private static int ShownOrHidden(ulong mask) => BattleStatuses.Collect(mask & BattleStatuses.DisplayMask, new List<BattleStatusDef>());

        [TestCase(false)]
        [TestCase(true)]
        public void EveryTargetNameIsShownWholeWithItsHpAndStatusChips(bool sensor)
        {
            using var shown = new Shown();
            var menu = shown.Menu;
            var log = new StringBuilder();
            var names = new[] { "Dingo", "Seymour Natus", "Sinspawn Geneaux A", "Water Flan" };
            var hps = new[] { "HP 173 / 173", "HP 22001 / 36000", LongHp, "HP 315 / 315" };
            // seven statuses on one fiend: two rows of chips beside its name, or one row with the rest behind "+N" where
            // its HP takes the second line
            ulong seven = Mask(BattleStatuses.BitProtect, BattleStatuses.BitShell, BattleStatuses.BitReflect,
                BattleStatuses.BitHaste, BattleStatuses.BitRegen, BattleStatuses.BitAutoLife, BattleStatuses.BitShield);
            var statuses = new[] { 0UL, seven, Mask(BattleStatuses.BitProtect, BattleStatuses.BitShell, BattleStatuses.BitSlow), 0UL };
            var counts = new string[Rows];
            try
            {
                foreach (var (w, h, scale) in Screens)
                {
                    var rest = new float[Rows];
                    var slots = new float[Rows];
                    for (int aim = -1; aim < Rows; aim++)
                    {
                        // Sensor shows every fiend's HP, without it only the aimed fiend's; -1: nothing is aimed
                        for (int i = 0; i < Rows; i++) counts[i] = sensor || i == aim ? hps[i] : "";
                        shown.Show(names, counts, statuses, aim);
                        shown.LayOut(w, h, scale);
                        float px = Pixel(w, h, scale);
                        float listTop = menu.Targets.Root.worldBound.yMin;
                        var shape = new StringBuilder(string.Format(CultureInfo.InvariantCulture,
                            "{0}x{1} UI {2:P0}, aiming at row {3}: panel {4:F0} px, list {5:F0} px;", w, h, scale, aim,
                            menu.Panel.layout.height, menu.Targets.Root.layout.height));
                        float tallest = 0, shortest = float.MaxValue;
                        for (int i = 0; i < Rows; i++)
                        {
                            var row = menu.Targets.RowElement(i)!;
                            var label = NameLabel(row);
                            tallest = Mathf.Max(tallest, row.layout.height);
                            shortest = Mathf.Min(shortest, row.layout.height);
                            float slot = row.worldBound.yMin - listTop;
                            if (aim < 0) { rest[i] = row.layout.height; slots[i] = slot; }
                            shape.Append(string.Format(CultureInfo.InvariantCulture, " row {0} {1:F0} px at {2:F0} (name {3:F0}/{4:F0} px, {5})",
                                i, row.layout.height, slot, TextWidth(label, names[i]), label.contentRect.width, TierOf(label)));
                        }
                        if (tallest - shortest > .5f)
                            for (int i = 0; i < Rows; i++) shape.Append(Parts(menu.Targets.RowElement(i)!));
                        log.Append(shape).Append('\n');
                        Assert.That(tallest - shortest, Is.LessThanOrEqualTo(px), $"rows of one height ({shape})");
                        Assert.That(tallest, Is.EqualTo(RowHeight).Within(2f * px), $"every row as tall as a row of one line ({shape})");
                        for (int i = 0; i < Rows; i++)
                        {
                            var row = menu.Targets.RowElement(i)!;
                            var label = NameLabel(row);
                            var count = row.Q<Label>(className: "ui-count");
                            string where = $"{w}x{h}, UI {scale:P0}, aiming at row {aim}, row {i} ('{names[i]}'){Parts(row)}";
                            // the list keeps its shape as the aim moves: every row as tall as with nothing aimed, and in its place
                            if (aim >= 0)
                            {
                                Assert.That(row.layout.height, Is.EqualTo(rest[i]).Within(.5f), $"row {i} as tall as with nothing aimed ({where})");
                                Assert.That(row.worldBound.yMin - listTop, Is.EqualTo(slots[i]).Within(.5f), $"row {i} in its place ({where})");
                            }
                            // the name: whole, at its full size, in the room a whole line leaves beside its cursor
                            float need = TextWidth(label, names[i]);
                            Assert.That(need, Is.LessThanOrEqualTo(label.contentRect.width + 1.5f),
                                $"the name is cut: it needs {need:F1} px and has {label.contentRect.width:F1} ({where})");
                            Assert.That(TierOf(label), Is.EqualTo(LabelFitTier.Normal), $"a name that fits a line is not shrunk for the HP ({where})");
                            Assert.That(label.worldBound.xMin, Is.GreaterThanOrEqualTo(row.worldBound.xMin - .5f), $"inside its row ({where})");
                            if (counts[i].Length > 0)
                            {
                                float hpNeed = TextWidth(count, counts[i]);
                                Assert.That(count.text, Is.EqualTo(counts[i]), $"the fiend's HP shows ({where})");
                                Assert.That(count.contentRect.width, Is.GreaterThanOrEqualTo(hpNeed - 1f),
                                    $"the HP is cut: it needs {hpNeed:F1} px and has {count.contentRect.width:F1} ({where})");
                                Assert.That(count.worldBound.xMax, Is.LessThanOrEqualTo(row.worldBound.xMax + .5f), $"the HP ends inside the row ({where})");
                                Assert.That(count.worldBound.yMax, Is.LessThanOrEqualTo(row.worldBound.yMax + .5f), $"the HP ends inside the row ({where})");
                                // the HP sits beside a short name, or under a long one: never over it, never past the row
                                Assert.That(count.worldBound.xMin >= label.worldBound.xMax - .5f || Under(count.worldBound, label), Is.True,
                                    $"the HP is beside the name or under it ({where})");
                            }
                            // the chips: beside the name while its row is one line (two saturated rows), and where the row has
                            // wrapped (its HP under the name) on the one line the row has to spare, the rest behind "+N"
                            var chips = shown.Chips(i, row, label, count, where);
                            var strip = menu.TargetStatusStripAt(i)!;
                            if (statuses[i] == 0UL)
                            {
                                Assert.That(chips, Is.Empty, $"no statuses, no chips ({where})");
                                continue;
                            }
                            Assert.That(strip.ShownChipCount + strip.HiddenCount, Is.EqualTo(ShownOrHidden(statuses[i])), $"every status is shown or counted behind '+N' ({where})");
                            bool wrapped = (counts[i].Length > 0 && Under(count.worldBound, label)) || chips.Any(r => Under(r, label));
                            if (!wrapped) continue;
                            Assert.That(Spread(chips), Is.LessThanOrEqualTo(.5f),
                                $"a row whose HP lies under its name keeps its chips to one line ({where}; chips at {Tops(chips)})");
                            if (i == 1)
                                Assert.That(strip.HiddenCount, Is.GreaterThan(0), $"seven chips have no room on that one line: the rest behind '+N' ({where})");
                        }
                        // with no HP on the fiend of seven statuses, its two rows of chips show every one: no "+N" where there is room
                        if (counts[1].Length == 0)
                            Assert.That(menu.TargetStatusStripAt(1)!.HiddenCount, Is.EqualTo(0), $"two saturated rows show all seven chips ({w}x{h}, UI {scale:P0}, aiming at row {aim})");
                    }
                }
            }
            finally
            {
                TestContext.WriteLine(log.ToString());
                Debug.Log("target names:\n" + log);
            }
        }

        [Test]
        public void ALongNameKeepsItsRowWhenItsHpAndManyChipsShow()
        {
            using var shown = new Shown();
            var menu = shown.Menu;
            // the owner's fiend (build 202) with twelve statuses and its HP: without one line to spare, chips that would
            // take a third line hide behind "+N", and the row is as tall as any other as the aim moves
            var names = new[] { "Seymour Natus", "Dingo", "Dingo", "Dingo" };
            ulong twelve = Mask(BattleStatuses.BitProtect, BattleStatuses.BitShell, BattleStatuses.BitReflect,
                BattleStatuses.BitHaste, BattleStatuses.BitRegen, BattleStatuses.BitAutoLife, BattleStatuses.BitNulBlaze,
                BattleStatuses.BitNulTide, BattleStatuses.BitNulShock, BattleStatuses.BitNulFrost, BattleStatuses.BitShield,
                BattleStatuses.BitBoost);
            var statuses = new[] { twelve, 0UL, 0UL, 0UL };
            var counts = new[] { "", "", "", "" };
            foreach (var (w, h, scale) in Screens)
            {
                // the list at rest (nothing shows the fiend's HP), then aiming at it
                shown.Show(names, counts, statuses, -1);
                shown.LayOut(w, h, scale);
                float px = Pixel(w, h, scale);
                var row = menu.Targets.RowElement(0)!;
                Assert.That(row.layout.height, Is.EqualTo(RowHeight).Within(2f * px), $"a row of one line's height ({w}x{h}, UI {scale:P0})");
                var restChips = shown.Chips(0, row, NameLabel(row), null, "at rest");

                counts[0] = "HP 22001 / 36000";
                shown.Show(names, counts, statuses, 0);
                shown.LayOut(w, h, scale);
                string where = $"{w}x{h}, UI {scale:P0}";
                row = menu.Targets.RowElement(0)!;
                var label = NameLabel(row);
                var count = row.Q<Label>(className: "ui-count")!;
                string how = Parts(row);
                Assert.That(row.layout.height, Is.EqualTo(RowHeight).Within(2f * px), $"the row keeps its height with its HP shown ({where}){how}");
                // the name: whole, at its full size; the HP whole, under it
                Assert.That(TextWidth(label, names[0]), Is.LessThanOrEqualTo(label.contentRect.width + 1.5f), $"the name is whole ({where})");
                Assert.That(TierOf(label), Is.EqualTo(LabelFitTier.Normal), $"at its full size ({where})");
                Assert.That(Under(count.worldBound, label), Is.True, $"the HP is under the name ({where}){how}");
                Assert.That(count.contentRect.width, Is.GreaterThanOrEqualTo(TextWidth(count, counts[0]) - 1f), $"the HP is whole ({where})");
                // the chips: one line beside the name, fewer than its two rows at rest, the rest behind "+N"
                var chips = shown.Chips(0, row, label, count, where);
                var strip = menu.TargetStatusStripAt(0)!;
                Assert.That(chips, Is.Not.Empty, $"the fiend's chips show ({where}){how}");
                Assert.That(Spread(chips), Is.LessThanOrEqualTo(.5f), $"on one line beside the name ({where}; chips at {Tops(chips)}){how}");
                Assert.That(chips.All(r => !Under(r, label)), Is.True, $"beside the name, on its line ({where}){how}");
                Assert.That(chips.Count, Is.LessThan(restChips.Count), $"fewer than the two rows beside the name show at rest ({where})");
                Assert.That(strip.HiddenCount, Is.GreaterThan(0), $"the chips with no room are counted ({where})");
                Assert.That(((Label)strip.Root[strip.ShownChipCount]).text, Is.EqualTo("+" + strip.HiddenCount), $"the last chip counts the hidden ones ({where})");
                counts[0] = "";
            }
        }

        [Test]
        public void ARowIsLaidOutRightInTheUpdateItsNameAndHpChange()
        {
            using var shown = new Shown();
            var menu = shown.Menu;
            // A list's rows with the game's own short names and no HP (as the battle-ui-small self-test stages them), then
            // the owner's fiend and the game's longest English name with their HP lines and chips: as the view draws once a
            // game update, the row must be right in the update they change, not one update later (x-left, UI 150 %, 1 of 5
            // runs: the row was found with its chips on two lines over its HP).
            ulong five = Mask(BattleStatuses.BitProtect, BattleStatuses.BitShell, BattleStatuses.BitReflect, BattleStatuses.BitHaste, BattleStatuses.BitRegen);
            ulong twelve = five | Mask(BattleStatuses.BitAutoLife, BattleStatuses.BitNulBlaze, BattleStatuses.BitNulTide,
                BattleStatuses.BitNulShock, BattleStatuses.BitNulFrost, BattleStatuses.BitShield, BattleStatuses.BitBoost);
            var statuses = new[] { five, twelve, 0UL, 0UL };
            foreach (var (w, h, scale) in Screens)
            {
                shown.Show(new[] { "Dingo", "Water Flan", "Dingo", "Dingo" }, new[] { "", "", "", "" }, statuses, 0);
                shown.LayOut(w, h, scale);
                var rest = new int[2];
                for (int i = 0; i < 2; i++) rest[i] = menu.TargetStatusStripAt(i)!.HiddenCount;
                var names = new[] { "Seymour Natus", "Geneaux's Tentacle A", "Dingo", "Dingo" };
                var hps = new[] { "HP 22001 / 36000", LongHp, "", "" };
                shown.Show(names, hps, statuses, 0);
                shown.Host.LayoutAt(w, h, scale);
                for (int i = 0; i < 2; i++)
                {
                    var row = menu.Targets.RowElement(i)!;
                    var label = NameLabel(row);
                    var count = row.Q<Label>(className: "ui-count")!;
                    string where = $"{w}x{h}, UI {scale:P0}, row {i} ('{names[i]}'), the update its name and HP change";
                    Assert.That(TextWidth(label, names[i]), Is.LessThanOrEqualTo(label.contentRect.width + 1.5f), $"the name is whole ({where}){Parts(row)}");
                    Assert.That(Under(count.worldBound, label), Is.True, $"the HP lies under the name ({where}){Parts(row)}");
                    var chips = shown.Chips(i, row, label, count, where);
                    Assert.That(Spread(chips), Is.LessThanOrEqualTo(.5f), $"the chips are on one line beside the name ({where}; chips at {Tops(chips)}){Parts(row)}");
                    var strip = menu.TargetStatusStripAt(i)!;
                    Assert.That(strip.RowLimit, Is.EqualTo(1), $"the strip fills one row ({where})");
                    Assert.That(strip.HiddenCount, Is.GreaterThan(0), $"the chips with no room are counted ({where})");
                    Assert.That(((Label)strip.Root[strip.ShownChipCount]).text, Is.EqualTo("+" + strip.HiddenCount), $"the last chip counts the hidden ones ({where})");
                }
                // and back: the HP lines gone and the names short, every chip shows again, beside a short name, at once
                shown.Show(new[] { "Dingo", "Water Flan", "Dingo", "Dingo" }, new[] { "", "", "", "" }, statuses, 0);
                shown.Host.LayoutAt(w, h, scale);
                for (int i = 0; i < 2; i++)
                {
                    var row = menu.Targets.RowElement(i)!;
                    var strip = menu.TargetStatusStripAt(i)!;
                    string where = $"{w}x{h}, UI {scale:P0}, row {i}, the update its HP goes";
                    Assert.That(strip.HiddenCount, Is.EqualTo(rest[i]), $"with no HP under the name the row shows as many chips as at rest ({where})");
                    Assert.That(strip.RowLimit, Is.EqualTo(BattleStatusChipStrip.MaxRows), $"the strip fills two rows again ({where})");
                    shown.Chips(i, row, NameLabel(row), null, where);
                }
            }
        }

        [Test]
        public void TheWidestPartyNameFitsWholeInAnAlliesTargetList()
        {
            using var shown = new Shown();
            if (!shown.Host.HasCjkFallbacks) Assert.Ignore("no Japanese, Korean or Chinese font of the game's list is installed here");
            var menu = shown.Menu;
            // a party name is at most eight letters (the game's limit, as the name entry's checks take it): the
            // widest are eight capital W, and eight of the widest letters there are
            var names = new[] { "WWWWWWWW", "ＷＷＷＷＷＷＷＷ", "Auron", "Tidus" };
            var hps = new[] { "HP 99999 / 99999", "HP 99999 / 99999", "HP 99999 / 99999", "HP 99999 / 99999" };
            var statuses = new[] { Mask(BattleStatuses.BitProtect, BattleStatuses.BitShell, BattleStatuses.BitHaste, BattleStatuses.BitRegen), 0UL, 0UL, 0UL };
            shown.Show(names, hps, statuses, 0);
            foreach (var (w, h, scale) in Screens)
            {
                shown.LayOut(w, h, scale);
                float px = Pixel(w, h, scale);
                for (int i = 0; i < Rows; i++)
                {
                    var row = menu.Targets.RowElement(i)!;
                    var label = NameLabel(row);
                    var count = row.Q<Label>(className: "ui-count")!;
                    float need = TextWidth(label, names[i]);
                    string where = $"{w}x{h}, UI {scale:P0}";
                    // the two wide samples must really measure in their script (a missing font would measure as nothing)
                    if (i < 2) Assert.That(need, Is.GreaterThan(100f), $"the sample '{names[i]}' measures in the game's fonts ({where})");
                    Assert.That(need, Is.LessThanOrEqualTo(label.contentRect.width + 1.5f),
                        $"'{names[i]}' is cut: it needs {need:F1} px and has {label.contentRect.width:F1} ({where})");
                    Assert.That(TierOf(label), Is.EqualTo(LabelFitTier.Normal), $"a party name is shown at full size ({where})");
                    Assert.That(count.contentRect.width, Is.GreaterThanOrEqualTo(TextWidth(count, hps[i]) - 1f), $"the HP is whole ({where}, row {i})");
                    Assert.That(row.layout.height, Is.EqualTo(RowHeight).Within(2f * px), $"the row keeps its height ({where}, row {i}){Parts(row)}");
                    shown.Chips(i, row, label, count, where);
                }
            }
        }

        [Test]
        public void ANameTooLongForOneLineIsShownWholeOnTwoLinesInATallerRow()
        {
            using var shown = new Shown();
            if (!shown.Host.HasCjkFallbacks) Assert.Ignore("no Japanese, Korean or Chinese font of the game's list is installed here");
            var menu = shown.Menu;
            // no name of the game's is too wide for the row at its smallest one-line size (the census below finds the
            // widest); a mod's can be. It is shown whole on two lines, in a row taller by its second line, its HP under
            // the name, and as tall without the HP as with it
            const string huge = "Heretic Valefor Omnis Fluxus Ultima Geneaux Tentaculum Echuilles Sanctus";
            const string hp = "HP 22001 / 36000";
            var names = new[] { "Dingo", huge, "Dingo", "Dingo" };
            var hps = new[] { "", "", "", "" };
            var statuses = new[] { 0UL, Mask(BattleStatuses.BitProtect, BattleStatuses.BitShell), 0UL, 0UL };
            var log = new StringBuilder();
            foreach (var (w, h, scale) in Screens)
            {
                shown.Show(names, hps, statuses, 1);
                shown.LayOut(w, h, scale);
                float rest = menu.Targets.RowElement(1)!.layout.height;
                hps[1] = hp;
                shown.Show(names, hps, statuses, 1);
                shown.LayOut(w, h, scale);
                hps[1] = "";
                var row = menu.Targets.RowElement(1)!;
                var label = NameLabel(row);
                var count = row.Q<Label>(className: "ui-count")!;
                float px = Pixel(w, h, scale);
                string where = $"{w}x{h}, UI {scale:P0}";
                string how = Parts(row);
                Assert.That(TierOf(label), Is.EqualTo(LabelFitTier.TwoLine), $"on two lines, the last size before the fit would cut it ({where}){how}");
                Assert.That(label.resolvedStyle.whiteSpace, Is.EqualTo(WhiteSpace.Normal), $"wrapped text, not one line cut with an ellipsis ({where}){how}");
                // whole: the text, laid out in the label's own width, is no taller than the label, and takes two lines
                Vector2 need = label.MeasureTextSize(huge, label.contentRect.width, VisualElement.MeasureMode.AtMost, 0f, VisualElement.MeasureMode.Undefined);
                log.Append(string.Format(CultureInfo.InvariantCulture, "{0}: the name's label {1:F1}x{2:F1} px for {3:F1} px of text on two lines; the row {4:F1} px\n",
                    where, label.contentRect.width, label.contentRect.height, need.y, row.layout.height));
                Assert.That(need.y, Is.LessThanOrEqualTo(label.contentRect.height + .75f), $"the name is whole on its lines ({where}){how}");
                Assert.That(need.y, Is.GreaterThan(label.resolvedStyle.fontSize * 2f), $"on two lines, not one ({where}){how}");
                Assert.That(row.layout.height, Is.EqualTo(rest).Within(.5f), $"as tall with its HP as without ({where}){how}");
                Assert.That(row.layout.height, Is.EqualTo(TallRowHeight).Within(2f * px), $"a taller row: a row of one line and the name's second line ({where}){how}");
                Assert.That(Under(count.worldBound, label), Is.True, $"the HP is under the name ({where}){how}");
                Assert.That(count.contentRect.width, Is.GreaterThanOrEqualTo(TextWidth(count, hp) - 1f), $"the HP is whole ({where}){how}");
                Assert.That(count.worldBound.yMax, Is.LessThanOrEqualTo(row.worldBound.yMax + .5f), $"the HP ends inside the row ({where}){how}");
                shown.Chips(1, row, label, count, where);
            }
            TestContext.WriteLine(log.ToString());
            Debug.Log("two-line name:\n" + log);
        }

        /// <summary>A name's width as shown at a size (<see cref="BattleListRowFit"/>): by a label of the host's font.</summary>
        private static float WidthAt(BattleMenuListFitTests.LayoutHost host, Label measure, string text, LabelFitTier tier, int w, int h, float scale)
        {
            measure.style.fontSize = BattleListRowFit.FontSizeOf(tier);
            measure.style.letterSpacing = BattleListRowFit.LetterSpacingOf(tier);
            host.LayoutAt(w, h, scale);
            return TextWidth(measure, text);
        }

        [Test]
        public void ANameTooLongForItsRowIsShownWholeAtTheLargestSizeThatShowsIt()
        {
            using var shown = new Shown();
            if (!shown.Host.HasCjkFallbacks) Assert.Ignore("no Japanese, Korean or Chinese font of the game's list is installed here");
            var menu = shown.Menu;
            // the longest name of the game's Japanese text with its letter (the census finds it): wider than a row beside
            // its cursor at 22 px. Whole, and at the size the fit picks for it from the row's room
            const string longName = "ヘレティック・ヴァルファーレ A";
            var names = new[] { "Dingo", longName, "Dingo", "Dingo" };
            var hps = new[] { "", LongHp, "", "" };
            var statuses = new[] { 0UL, Mask(BattleStatuses.BitProtect, BattleStatuses.BitShell, BattleStatuses.BitSlow), 0UL, 0UL };
            var measure = new Label { pickingMode = PickingMode.Ignore };
            measure.style.unityFontDefinition = shown.Host.Root.style.unityFontDefinition;
            shown.Host.Root.Add(measure);
            var log = new StringBuilder();
            shown.Show(names, hps, statuses, 1);
            foreach (var (w, h, scale) in Screens)
            {
                shown.LayOut(w, h, scale);
                var row = menu.Targets.RowElement(1)!;
                var label = NameLabel(row);
                var count = row.Q<Label>(className: "ui-count")!;
                string where = $"{w}x{h}, UI {scale:P0}";
                string how = Parts(row);
                Assert.That(TextWidth(label, longName.Substring(0, 4)), Is.GreaterThan(60f), $"the name measures in its script's font ({where})");
                float need = TextWidth(label, longName);
                Assert.That(need, Is.LessThanOrEqualTo(label.contentRect.width + 1.5f),
                    $"the long name is cut: it needs {need:F1} px and has {label.contentRect.width:F1} ({where}){how}");
                var tier = TierOf(label);
                Assert.That((int)tier, Is.GreaterThan((int)LabelFitTier.Normal), $"shown smaller than full size: a full-size name is too wide ({where})");
                Assert.That((int)tier, Is.LessThan((int)LabelFitTier.TwoLine), $"on one line, not wrapped ({where})");
                // no smaller than need be: at the size the fit estimates for it (from the name's width at full size), or
                // one below, where its real width at that size is too wide for the row (a glyph's advance is rounded to
                // whole pixels of the screen, so it differs a little by UI scale)
                float room = NameRoom(row, label);
                float baseWidth = WidthAt(shown.Host, measure, longName, LabelFitTier.Normal, w, h, scale);
                var estimate = BattleListRowFit.ChooseTier(room, baseWidth, BattleListRowFit.BaseFontSize, longName.Length);
                log.Append(string.Format(CultureInfo.InvariantCulture, "{0}: shown at {1:F0} px, {2:F0} px wide of {3:F0} px of room; its estimate allows {4}\n",
                    where, BattleListRowFit.FontSizeOf(tier), need, room, estimate));
                Assert.That((int)tier, Is.GreaterThanOrEqualTo((int)estimate), $"no larger than the size the fit estimates for it ({where})");
                Assert.That((int)tier, Is.LessThanOrEqualTo((int)estimate + 1), $"no smaller than one size under the estimate ({where})");
                // the HP and the chips, with no room beside the name, are under it
                Assert.That(count.worldBound.yMin, Is.GreaterThanOrEqualTo(label.worldBound.yMax - .5f), $"the HP is under the name ({where}){how}");
                Assert.That(count.worldBound.xMax, Is.LessThanOrEqualTo(row.worldBound.xMax + .5f), $"the HP ends inside the row ({where})");
                Assert.That(count.contentRect.width, Is.GreaterThanOrEqualTo(TextWidth(count, LongHp) - 1f), $"the HP is whole ({where})");
                var chips = shown.Chips(1, row, label, count, where);
                Assert.That(chips, Is.Not.Empty, $"the chips show ({where}){how}");
                Assert.That(chips.All(r => Under(r, label)), Is.True, $"the chips are under the name ({where}){how}");
                Assert.That(Spread(chips), Is.LessThanOrEqualTo(.5f), $"on one line ({where}; chips at {Tops(chips)})");
            }
            TestContext.WriteLine(log.ToString());
            Debug.Log("long name:\n" + log);
        }

        [Test]
        public void EveryFiendNameInEveryLanguageFitsWholeInATargetRow()
        {
            string? gameDir = Paths.Game;
            if (string.IsNullOrEmpty(gameDir) || !File.Exists(Path.Combine(gameDir, "data", "FFX_Data.vbf")))
                Assert.Ignore("FFX_GAME_DIR not available in this test environment");

            using var shown = new Shown();
            if (!shown.Host.HasCjkFallbacks) Assert.Ignore("no Japanese, Korean or Chinese font of the game's list is installed here");
            var menu = shown.Menu;
            var log = new StringBuilder();
            var tooLong = new List<string>();
            var smaller = new List<string>();
            var longestEach = new List<(string Language, string Name)>();
            string mods = Path.Combine(Path.GetTempPath(), "ffxu-b441-names-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(mods);
            try
            {
                // a row as the game shows an aimed fiend: its name, its HP and two status chips
                var names = new[] { "Dingo", "Dingo", "Dingo", "Dingo" };
                var hps = new[] { LongHp, "", "", "" };
                var statuses = new[] { Mask(BattleStatuses.BitProtect, BattleStatuses.BitShell), 0UL, 0UL, 0UL };
                shown.Show(names, hps, statuses, 0);
                shown.LayOut(1920, 1080, 1.0f);
                var row = menu.Targets.RowElement(0)!;
                var label = NameLabel(row);
                var count = row.Q<Label>(className: "ui-count")!;
                float room = NameRoom(row, label);
                Assert.That(label.resolvedStyle.fontSize, Is.EqualTo(BattleListRowFit.BaseFontSize).Within(.1f), "a name's full size, as the fit takes it");
                log.Append(string.Format(CultureInfo.InvariantCulture,
                    "1920x1080, UI 100 %: a {0:F0} px row leaves a name {1:F0} px beside its cursor, the HP and chips under it\n", row.layout.width, room));

                // every name is measured at the full size, as the fit compares them with the room
                var measure = new Label { pickingMode = PickingMode.Ignore };
                measure.style.unityFontDefinition = shown.Host.Root.style.unityFontDefinition;
                measure.style.fontSize = BattleListRowFit.BaseFontSize;
                measure.style.letterSpacing = 0;
                shown.Host.Root.Add(measure);
                shown.LayOut(1920, 1080, 1.0f);

                foreach (string language in GameSettings.GameLanguages)
                {
                    var state = new EnemyEditorState();
                    state.LoadMonstersListJson(FfxGame.EditorMonstersList(gameDir!, mods, language));
                    Assert.That(state.Monsters.Count, Is.GreaterThan(300), $"{language}: the fiends of the game");
                    var seen = new HashSet<string>();
                    var longest = new List<(float Width, string Name, LabelFitTier Fits)>();
                    int fullSize = 0;
                    foreach (var monster in state.Monsters)
                    {
                        // as the list shows it: the text's control tags gone (a Korean word-space tag is a space), and with
                        // its letter when fiends share a name ("... A")
                        string name = FFXU.Modding.AirshipDestinationText.StripTags(monster.Name) + " A";
                        if (name.Length <= 2 || !seen.Add(name)) continue;
                        float width = TextWidth(measure, name);
                        var fits = BattleListRowFit.ChooseTier(room, width, BattleListRowFit.BaseFontSize, name.Length);
                        if (fits == LabelFitTier.Normal) fullSize++;
                        longest.Add((width, name, fits));
                    }
                    longest.Sort((a, b) => b.Width.CompareTo(a.Width));
                    log.Append(string.Format(CultureInfo.InvariantCulture, "{0}: {1} names, {2} at full size by estimate; the longest", language, longest.Count, fullSize));
                    for (int i = 0; i < longest.Count && i < 5; i++)
                    {
                        log.Append(string.Format(CultureInfo.InvariantCulture, " '{0}' {1:F0} px", longest[i].Name, longest[i].Width));
                        if (longest[i].Fits != LabelFitTier.Normal)
                            log.Append(string.Format(CultureInfo.InvariantCulture, " (about {0:F0} px)", BattleListRowFit.FontSizeOf(longest[i].Fits)));
                        log.Append(';');
                        longestEach.Add((language, longest[i].Name));
                    }
                    log.Append('\n');
                }

                // the longest of every language in the laid-out row itself, at every UI scale and both window shapes: whole,
                // on one line, its HP whole; and which of them are shown smaller than full size, and at what size
                var sizes = new Dictionary<string, SortedSet<float>>();
                foreach (var (language, name) in longestEach)
                {
                    foreach (var (w, h, scale) in Screens)
                    {
                        names[0] = name;
                        shown.Show(names, hps, statuses, 0);
                        shown.LayOut(w, h, scale);
                        float px = Pixel(w, h, scale);
                        float need = TextWidth(label, name);
                        string where = $"{language} '{name}' at {w}x{h}, UI {scale:P0}";
                        var tier = TierOf(label);
                        if (need > label.contentRect.width + 1.5f) tooLong.Add($"{where}: needs {need:F0} px and has {label.contentRect.width:F0}{Parts(row)}");
                        else if (tier == LabelFitTier.TwoLine) tooLong.Add($"{where}: shown wrapped onto two lines{Parts(row)}");
                        else if (TextWidth(count, LongHp) > count.contentRect.width + 1f) tooLong.Add($"{where}: the HP under it is cut{Parts(row)}");
                        else if (Math.Abs(row.layout.height - RowHeight) > 2f * px)
                            tooLong.Add($"{where}: the row is {row.layout.height:F1} px tall, a row of one line {RowHeight:F0}{Parts(row)}");
                        if (tier == LabelFitTier.Normal) continue;
                        if (!sizes.TryGetValue($"{language} '{name}'", out var at)) sizes[$"{language} '{name}'"] = at = new SortedSet<float>();
                        at.Add(label.resolvedStyle.fontSize);
                    }
                }
                log.Append(string.Format(CultureInfo.InvariantCulture, "{0} longest names laid out in a row each, at {1} screens\n", longestEach.Count, Screens.Length));
                foreach (var pair in sizes)
                {
                    smaller.Add($"{pair.Key}: at {string.Join(" or ", pair.Value.Select(px => px.ToString("F0", CultureInfo.InvariantCulture) + " px"))}");
                    log.Append(smaller[^1]).Append('\n');
                }
            }
            finally
            {
                try { Directory.Delete(mods, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                TestContext.WriteLine(log.ToString());
                Debug.Log("target name census:\n" + log);
            }
            Assert.That(tooLong, Is.Empty, "names a Target row cannot show whole:\n" + log);
            TestContext.WriteLine($"{smaller.Count} shown smaller than full size at some scale");
        }

        // ---- lane B441 review: a row's size settles, and nothing changes again with nothing changed ----

        private static readonly ulong Chips = Mask(BattleStatuses.BitProtect, BattleStatuses.BitShell, BattleStatuses.BitHaste);
        /// <summary>The aimed row as a battle shows it: its HP line (the widest Sensor writes) and three status chips; nothing on the others.</summary>
        private static readonly string[] AimedHp = { LongHp, "", "", "" };
        private static readonly ulong[] AimedStatuses = { Chips, 0UL, 0UL, 0UL };
        /// <summary>Every row as Sensor shows it: its HP line and three status chips.</summary>
        private static readonly string[] EveryHp = { LongHp, LongHp, LongHp, LongHp };
        private static readonly ulong[] EveryStatuses = { Chips, Chips, Chips, Chips };

        /// <summary>A list of four names with <paramref name="first"/> in its first row.</summary>
        private static string[] ListOf(string first, string other) => new[] { first, other, other, other };

        /// <summary>Whether a row's label shows its text whole as laid out: on one line within its width, or wrapped within its height.</summary>
        private static bool ShowsWhole(Label label, string text)
        {
            if (TierOf(label) != LabelFitTier.TwoLine) return TextWidth(label, text) <= label.contentRect.width + 1.5f;
            var box = label.MeasureTextSize(text, label.contentRect.width, VisualElement.MeasureMode.AtMost, 0f, VisualElement.MeasureMode.Undefined);
            return box.y <= label.contentRect.height + 1.5f;
        }

        /// <summary>
        /// The error logs printed while <see cref="LogStage"/> had each value: a layout that never settles has Unity print
        /// "Layout update is struggling to process current layout" with every update.
        /// </summary>
        private static readonly Dictionary<string, int> ErrorLogs = new();
        private static string LogStage = "";

        private static int ErrorLogsOf(string stage) => ErrorLogs.TryGetValue(stage, out int n) ? n : 0;

        private static int EveryErrorLog => ErrorLogs.Values.Sum();

        private static void CountErrorLog(string condition, string stackTrace, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
                ErrorLogs[LogStage] = ErrorLogsOf(LogStage) + 1;
        }

        /// <summary>
        /// <paramref name="body"/> with error logs counted by <see cref="LogStage"/> instead of failing the test: the
        /// tests below say themselves that there were none.
        /// </summary>
        private static void WithErrorLogsCounted(Action body)
        {
            ErrorLogs.Clear();
            UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
            Application.logMessageReceived += CountErrorLog;
            try { body(); }
            finally
            {
                Application.logMessageReceived -= CountErrorLog;
                UnityEngine.TestTools.LogAssert.ignoreFailingMessages = false;
            }
        }

        /// <summary>Counts the geometry changes under an element, all of them as they come, unhooked again after: what moves between two layouts.</summary>
        private sealed class ChangeCounter
        {
            private readonly List<(VisualElement Element, EventCallback<GeometryChangedEvent> Callback)> _hooks = new();
            internal int Count { get; private set; }

            internal void Hook(VisualElement e)
            {
                EventCallback<GeometryChangedEvent> callback = _ => Count++;
                e.RegisterCallback(callback);
                _hooks.Add((e, callback));
                for (int i = 0; i < e.childCount; i++) Hook(e[i]);
            }

            internal void Unhook()
            {
                foreach (var (element, callback) in _hooks) element.UnregisterCallback(callback);
                _hooks.Clear();
            }
        }

        /// <summary>
        /// Whether a long name's list is settled in the layout that shows it, and stays so: no error log (a list whose
        /// layout never settles has Unity log "Layout update is struggling to process current layout" with every
        /// update), nothing in it changing in the four layouts after, and the name whole.
        /// </summary>
        private static void AssertSettled(Shown shown, string name, int screen, string what)
        {
            var (w, h, scale) = Screens[screen];
            string where = $"'{name}' at {w}x{h}, UI {scale:P0}";
            int frameErrors = 0, restErrors = 0, changes = 0;
            var counter = new ChangeCounter();
            WithErrorLogsCounted(() =>
            {
                LogStage = "frame";
                shown.Show(ListOf(name, "Dingo"), AimedHp, AimedStatuses, 0);
                shown.LayOut(w, h, scale);
                frameErrors = EveryErrorLog;
                counter.Hook(shown.Menu.Targets.Root);
                LogStage = "rest";
                for (int i = 0; i < 4; i++) shown.Host.LayoutAt(w, h, scale);
                counter.Unhook();
                restErrors = EveryErrorLog - frameErrors;
                changes = counter.Count;
            });
            var element = shown.Menu.Targets.RowElement(0)!;
            var label = NameLabel(element);
            string row = Parts(element);
            Assert.That(frameErrors, Is.Zero, $"{what}: no error log while the list is first laid out ({where}){row}");
            Assert.That(restErrors, Is.Zero, $"{what}: no error log while nothing changes ({where}): {restErrors}{row}");
            Assert.That(changes, Is.Zero, $"{what}: nothing in the list changes while nothing changed ({where}): {changes} geometry changes over 4 layouts{row}");
            Assert.That(ShowsWhole(label, name), Is.True, $"{what}: the name shows whole ({where}){row}");
        }

        /// <summary>
        /// The size the fit estimates for a name from its width at the full size, with the room of the list's first row
        /// as laid out at a screen: what <c>MenuList</c> measures every name on.
        /// </summary>
        private static LabelFitTier EstimateAt(Shown shown, string name, int screen)
        {
            var (w, h, scale) = Screens[screen];
            var measure = new Label { pickingMode = PickingMode.Ignore };
            measure.style.unityFontDefinition = shown.Host.Root.style.unityFontDefinition;
            measure.style.fontSize = BattleListRowFit.BaseFontSize;
            measure.style.letterSpacing = 0;
            shown.Host.Root.Add(measure);
            shown.Host.LayoutAt(w, h, scale);
            var element = shown.Menu.Targets.RowElement(0)!;
            float room = NameRoom(element, NameLabel(element));
            float width = TextWidth(measure, name);
            measure.RemoveFromHierarchy();
            return BattleListRowFit.ChooseTier(room, width, BattleListRowFit.BaseFontSize, name.Length);
        }

        /// <summary>
        /// A name is given the same size whatever size its row shows it at: the fit sizes it from one measurement, taken
        /// on a label of the list's kept at the full size (<c>MenuList.BaseWidth</c>). Measured on the row's own label,
        /// at whatever size that was, a name's width did not scale alike from size to size, so a name near the line
        /// between two sizes got one size from one measurement and the other from another; and a row's shape changes
        /// with its size, which asked the fit again. Such a row went from its short shape to its tall one and back on
        /// every layout pass for good, with Unity's error each update (8 in the layout that first showed each of these
        /// names, on the lane's code as reported). Found with names no game data has, at UI 85 % and 150 %.
        /// </summary>
        [TestCase(2, "ZQüdYNüNßdUNe RéHtMOéjäabéVSpñep")]
        [TestCase(5, "ZQüdYNüNßdUNe RéHtMOéjäabéVSpñep")]
        [TestCase(3, "GkCWnDMA-çGZDGçEpdh zsPQéZüXzRM")]
        public void ANameIsGivenTheSameSizeWhateverSizeItsRowShowsItAt(int screen, string name)
        {
            using var shown = new Shown();
            AssertSettled(shown, name, screen, "a name near the line between two sizes");
            var tier = TierOf(NameLabel(shown.Menu.Targets.RowElement(0)!));
            var estimate = EstimateAt(shown, name, screen);
            Assert.That((int)tier, Is.GreaterThanOrEqualTo((int)estimate), $"no larger than the size estimated from its width at the full size ('{name}', screen {screen})");
            Assert.That((int)tier, Is.LessThanOrEqualTo((int)estimate + 1), $"no smaller than one size under the estimate ('{name}', screen {screen})");
        }

        /// <summary>
        /// A name wider at the size the fit estimates than that estimate takes room for (a size is an estimate of the
        /// font's) steps down one size after the layout and keeps it (<c>Row.FitFloor</c>). Asked again once the row's
        /// shape had changed, the fit named the size the layout had just found too wide, and the row went up and back
        /// down on every layout pass for good: with every name measured alike but no note of the step down, 40920 rows
        /// of the census below did not settle, and a name stepped down 3 to 7 times in one layout.
        /// </summary>
        [TestCase(0, "FàXOMzJd-XüFbsimrfñaGwDgSññ", LabelFitTier.Compact)]
        [TestCase(0, "RDwehUizàwñ-çDggsmdmèRFlèä sRnL", LabelFitTier.Small)]
        public void ANameWiderThanItsEstimateStepsDownOnceAndKeepsTheSmallerSize(int screen, string name, LabelFitTier steppedTo)
        {
            using var shown = new Shown();
            AssertSettled(shown, name, screen, "a name wider at its estimated size than estimated");
            var tier = TierOf(NameLabel(shown.Menu.Targets.RowElement(0)!));
            var estimate = EstimateAt(shown, name, screen);
            Assert.That(estimate, Is.EqualTo((LabelFitTier)((int)steppedTo - 1)), $"the fit estimates one size larger than the name keeps ('{name}', screen {screen})");
            Assert.That(tier, Is.EqualTo(steppedTo), $"shown one size under the estimate, and kept there ('{name}', screen {screen})");
        }

        /// <summary>
        /// Names for a census: 800 random strings of 14-33 letters (Latin with accents, apostrophes, hyphens and spaces
        /// among them; seed 441), then, where the game is installed, every fiend's name in every language of the game, as
        /// a list shows it.
        /// </summary>
        private static List<string> LongNames()
        {
            var names = new List<string>();
            var seen = new HashSet<string>();
            var random = new System.Random(441);
            const string alphabet = "abcdefghijklmnopqrstuv wxyzABCDEFGHIJKLMNOP QRSTUVWXYZ-'éèàçüöäßñ";
            while (names.Count < 800)
            {
                int len = random.Next(14, 34);
                var sb = new StringBuilder(len);
                for (int j = 0; j < len; j++) sb.Append(alphabet[random.Next(alphabet.Length)]);
                string name = sb.ToString().Trim();
                if (name.Length > 3 && seen.Add(name)) names.Add(name);
            }
            string? gameDir = Paths.Game;
            if (!string.IsNullOrEmpty(gameDir) && File.Exists(Path.Combine(gameDir, "data", "FFX_Data.vbf")))
            {
                string mods = Path.Combine(Path.GetTempPath(), "ffxu-b441-census-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(mods);
                try
                {
                    foreach (string language in GameSettings.GameLanguages)
                    {
                        var state = new EnemyEditorState();
                        state.LoadMonstersListJson(FfxGame.EditorMonstersList(gameDir, mods, language));
                        foreach (var monster in state.Monsters)
                        {
                            string name = FFXU.Modding.AirshipDestinationText.StripTags(monster.Name) + " A";
                            if (name.Length > 2 && seen.Add(name)) names.Add(name);
                        }
                    }
                }
                finally { try { Directory.Delete(mods, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            }
            return names;
        }

        /// <summary>
        /// Every long name settles: the census's names, four to a list with every row showing its HP and chips, at each
        /// window and UI scale. Each shows whole, nothing in the list changes in the layout after the one that shows it,
        /// and no error log is printed. On the lane's code as reported 40828 of the 40,964 rows did not settle (with 4000
        /// random names and the game's, four to a list), most with Unity's error each update; with every name measured at
        /// the full size but no note kept of a step down, 40920. (The names of the game's own are the shortest of them:
        /// none needs a smaller size, and the census above lays the longest of each language out in a row.)
        /// </summary>
        [Test]
        public void EveryLongNameSettlesInItsFrameAndNothingChangesAfter()
        {
            var names = LongNames();
            var rows = new string[Rows];
            var bad = new List<string>();
            var log = new StringBuilder();
            var clock = new System.Diagnostics.Stopwatch();
            using (var shown = new Shown())
            {
                var menu = shown.Menu;
                var counter = new ChangeCounter();
                WithErrorLogsCounted(() =>
                {
                    clock.Start();
                    for (int s = 0; s < Screens.Length; s++)
                    {
                        var (w, h, scale) = Screens[s];
                        // the change of screen settles with the first names, before the census counts
                        for (int i = 0; i < Rows; i++) rows[i] = names[i];
                        shown.Show(rows, EveryHp, EveryStatuses, 0);
                        shown.LayOut(w, h, scale);
                        for (int first = 0; first < names.Count; first += Rows)
                        {
                            for (int i = 0; i < Rows; i++) rows[i] = first + i < names.Count ? names[first + i] : "Dingo";
                            ErrorLogs.Clear();
                            LogStage = "frame";
                            shown.Show(rows, EveryHp, EveryStatuses, 0);
                            shown.LayOut(w, h, scale);
                            int frameErrors = EveryErrorLog;
                            counter.Hook(menu.Targets.Root);
                            LogStage = "rest";
                            shown.Host.LayoutAt(w, h, scale);
                            counter.Unhook();
                            int restErrors = EveryErrorLog;
                            if (frameErrors + restErrors == 0 && counter.Count == 0) continue;
                            for (int i = 0; i < Rows; i++)
                            {
                                var element = menu.Targets.RowElement(i)!;
                                var label = NameLabel(element);
                                bad.Add($"'{rows[i]}' at {w}x{h}, UI {scale:P0}: {TierOf(label)} at {label.resolvedStyle.fontSize:F1} px, {(ShowsWhole(label, rows[i]) ? "whole" : "cut")};"
                                    + $" {frameErrors} error logs in its frame, {restErrors} after; {counter.Count} geometry changes in the layout after{Parts(element)}");
                            }
                        }
                    }
                    clock.Stop();
                });
            }
            log.Append($"{names.Count} names, four to a list, at {Screens.Length} screens, in {clock.ElapsedMilliseconds} ms; {bad.Count} rows of a list that does not settle");
            TestContext.WriteLine(log.ToString());
            Assert.That(bad, Is.Empty, "a name does not settle in its row, or is cut:\n" + log + "\n" + string.Join("\n", bad.Take(16)));
        }

        /// <summary>
        /// The rows as a battle changes them: names, HP lines, chips and the aim change in one update. Each row is right in
        /// the frame its texts change (its name whole, its HP whole and not over the name, its chips inside the row and
        /// not over the HP, on one line where the HP lies under the name); nothing in the list changes in the four layouts
        /// after, with no error log; and asking the row rule again with nothing changed allocates nothing.
        /// </summary>
        [Test]
        public void RowsAreRightInTheirFrameAndStillWithNothingChanged()
        {
            using var shown = new Shown();
            if (!shown.Host.HasCjkFallbacks) Assert.Ignore("no Japanese, Korean or Chinese font of the game's list is installed here");
            var menu = shown.Menu;
            ulong twelve = Mask(BattleStatuses.BitProtect, BattleStatuses.BitShell, BattleStatuses.BitReflect,
                BattleStatuses.BitHaste, BattleStatuses.BitRegen, BattleStatuses.BitAutoLife, BattleStatuses.BitNulBlaze,
                BattleStatuses.BitNulTide, BattleStatuses.BitNulShock, BattleStatuses.BitNulFrost, BattleStatuses.BitShield,
                BattleStatuses.BitBoost);
            ulong five = Mask(BattleStatuses.BitProtect, BattleStatuses.BitShell, BattleStatuses.BitReflect, BattleStatuses.BitHaste, BattleStatuses.BitRegen);
            ulong none = 0UL;
            string[] shortNames = { "Dingo", "Water Flan", "Dingo", "Water Flan" };
            string[] longNames = { "Seymour Natus", "Geneaux's Tentacle A", "Dingo", "Water Flan" };
            string[] wideNames = { "ヘレティック・ヴァルファーレ A", "ＷＷＷＷＷＷＷＷ", "WWWWWWWW", "Auron" };
            string[] noHp = { "", "", "", "" };
            string[] hp0 = { "HP 22001 / 36000", LongHp, "", "" };
            string[] hpAll = { LongHp, LongHp, LongHp, LongHp };
            ulong[] noChips = { none, none, none, none };
            ulong[] chips01 = { twelve, five, none, none };
            var steps = new (string[] Names, string[] Hps, ulong[] Statuses, int Aim)[]
            {
                (shortNames, noHp, noChips, 0),
                (longNames, hp0, chips01, 0),
                (longNames, hp0, chips01, 1),
                (longNames, noHp, chips01, 2),
                (shortNames, hpAll, chips01, 3),
                (shortNames, noHp, chips01, 2),
                (wideNames, hpAll, chips01, 0),
                (shortNames, noHp, noChips, -1),
                (longNames, hp0, chips01, 2),
            };
            var unsettled = new List<string>();
            var log = new StringBuilder();
            int allocated = -1;
            WithErrorLogsCounted(() =>
            {
                var counter = new ChangeCounter();
                foreach (var (w, h, scale) in Screens)
                {
                    shown.Show(steps[0].Names, steps[0].Hps, steps[0].Statuses, steps[0].Aim);
                    shown.LayOut(w, h, scale);
                    foreach (var step in steps)
                    {
                        shown.Show(step.Names, step.Hps, step.Statuses, step.Aim);
                        LogStage = "frame";
                        shown.Host.LayoutAt(w, h, scale);
                        string where = $"{w}x{h}, UI {scale:P0}, aiming at row {step.Aim}, '{step.Names[0]}'";
                        CheckRows(shown, step.Names, step.Hps, where);
                        int frameErrors = EveryErrorLog;
                        counter.Hook(menu.Targets.Root);
                        LogStage = "rest";
                        for (int i = 0; i < 4; i++) shown.Host.LayoutAt(w, h, scale);
                        counter.Unhook();
                        int restErrors = EveryErrorLog - frameErrors;
                        if (frameErrors + restErrors > 0) unsettled.Add($"{where}: {frameErrors} error logs in its frame, {restErrors} in the four layouts after");
                        if (counter.Count > 0) unsettled.Add($"{where}: {counter.Count} geometry changes in 4 layouts with nothing changed");
                        ErrorLogs.Clear();
                    }
                }
                LogStage = "alloc";
                allocated = Allocations.Least(() => RenderRows(menu));
            });
            log.AppendLine($"{steps.Length} updates at {Screens.Length} screens; the row rule asked again with nothing changed: {allocated} GC blocks");
            Assert.That(allocated, Is.Zero, "the row rule allocates with nothing changed");
            Assert.That(unsettled, Is.Empty, "a row's layout changes, or an error is logged, with nothing changed:\n" + log + string.Join("\n", unsettled));
        }

        private static readonly Action<BattleMenuView> RenderRows = (Action<BattleMenuView>)Delegate.CreateDelegate(typeof(Action<BattleMenuView>), RenderRowStatuses);

        /// <summary>Asserts each row as laid out: its name whole, its HP whole, inside the row and beside the name or under it, its chips inside the row and over neither.</summary>
        private static void CheckRows(Shown shown, string[] names, string[] hps, string where)
        {
            var menu = shown.Menu;
            for (int i = 0; i < Rows; i++)
            {
                var row = menu.Targets.RowElement(i)!;
                var label = NameLabel(row);
                var count = row.Q<Label>(className: "ui-count");
                string at = $"{where}, row {i} ('{names[i]}'){Parts(row)}";
                Assert.That(ShowsWhole(label, names[i]), Is.True, $"the name is cut ({at})");
                if (hps[i].Length > 0)
                {
                    Assert.That(count, Is.Not.Null, $"the HP label exists ({at})");
                    Assert.That(count!.text, Is.EqualTo(hps[i]), $"the HP shows ({at})");
                    Assert.That(count.contentRect.width, Is.GreaterThanOrEqualTo(TextWidth(count, hps[i]) - 1f), $"the HP is cut ({at})");
                    Assert.That(count.worldBound.xMax, Is.LessThanOrEqualTo(row.worldBound.xMax + .5f), $"the HP ends inside the row ({at})");
                    Assert.That(count.worldBound.yMax, Is.LessThanOrEqualTo(row.worldBound.yMax + .5f), $"the HP ends inside the row ({at})");
                    Assert.That(count.worldBound.xMin >= label.worldBound.xMax - .5f || Under(count.worldBound, label), Is.True, $"the HP is beside the name or under it ({at})");
                }
                var strip = menu.TargetStatusStripAt(i);
                Assert.That(strip, Is.Not.Null, $"the row has a status strip ({at})");
                // a strip with no chips hides its root; its chips keep their own style, so they are read only when it is shown
                var chips = strip!.Root.style.display.value == DisplayStyle.None ? new List<Rect>() : shown.Chips(i, row, label, count, where);
                if (hps[i].Length > 0 && Under(count!.worldBound, label))
                {
                    Assert.That(strip.RowLimit, Is.EqualTo(1), $"a row whose HP lies under its name limits its chips to one row ({at})");
                    Assert.That(Spread(chips), Is.LessThanOrEqualTo(.5f), $"its chips lie on one line ({at}; chips at {Tops(chips)})");
                }
            }
        }

        // ---- lane B441 review: the check after a layout is never skipped, and a first ask decides from a width ----

        /// <summary>
        /// (Review of lane B441.) A name the estimate finds room for but the layout has not (the estimate takes the
        /// tiers' letter-spacing to narrow a name more than the font does) is one size smaller after the layout, at
        /// every UI scale. The check after the layout once took a row for still waiting for its styles, for good: its
        /// size had been applied twice over with the same size showing (a present that sets one text and at once the
        /// same text again). So, from UI 85 %, where the game's longest Japanese name fits at 20 px, to UI 100 % the
        /// name stayed at 20 px, 298 px wide in 297 px of room: on a line under its cursor, its HP and chips on a
        /// third and the chips past the row's end. The lane's own test of the long name failed the same way.
        /// </summary>
        [Test]
        public void ANameTooWideForItsRoomIsOneSizeSmallerHoweverOftenTheListIsShownAgain()
        {
            using var shown = new Shown();
            if (!shown.Host.HasCjkFallbacks)
                Assert.Ignore("no Japanese, Korean or Chinese font of the game's list is installed here");
            var menu = shown.Menu;
            const string longName = "ヘレティック・ヴァルファーレ A";
            var names = new[] { "Dingo", longName, "Dingo", "Dingo" };
            var hps = new[] { "", LongHp, "", "" };
            ulong three = Mask(BattleStatuses.BitProtect, BattleStatuses.BitShell, BattleStatuses.BitSlow);
            var statuses = new[] { 0UL, three, 0UL, 0UL };
            shown.Show(names, hps, statuses, 1);
            // at UI 85 % the name fits at 20 px; at 100 % the same row is 2 px short of room for it
            shown.LayOut(1920, 1080, 0.85f);
            var row85 = menu.Targets.RowElement(1)!;
            Assert.That(TierOf(NameLabel(row85)), Is.EqualTo(LabelFitTier.Tight),
                $"at UI 85 % the name fits at 20 px{Parts(row85)}");
            for (int again = 0; again < 3; again++)
            {
                // the list as the game shows it again next update: its texts laid out, shown, laid out
                shown.LayOut(1920, 1080, 1.0f);
                var row = menu.Targets.RowElement(1)!;
                var label = NameLabel(row);
                var count = row.Q<Label>(className: "ui-count")!;
                string where = $"shown again, {again} (1920x1080, UI 100 %)";
                Assert.That(TierOf(label), Is.EqualTo(LabelFitTier.Compact),
                    $"one size under what the estimate allows: 20 px is too wide for the room ({where}){Parts(row)}");
                Assert.That(TextWidth(label, longName), Is.LessThanOrEqualTo(label.contentRect.width + 1.5f),
                    $"the long name is whole ({where}){Parts(row)}");
                Assert.That(Under(count.worldBound, label), Is.True, $"the HP is under the name ({where}){Parts(row)}");
                var chips = shown.Chips(1, row, label, count, where);
                Assert.That(chips, Is.Not.Empty, $"the chips show ({where}){Parts(row)}");
            }
        }

        /// <summary>
        /// (Review of lane B441.) A list's first layout asks the fit before any label has its style. Asked with no
        /// width (it measured as nothing), the fit's answer was the smallest size: every row of a new list was first
        /// set to the two-line size, and set right one layout later. No name is laid out at that size while the list is
        /// first laid out.
        /// </summary>
        [Test]
        public void NoNameIsLaidOutAtTheTwoLineSizeWhileTheListIsFirstLaidOut()
        {
            using var shown = new Shown();
            var menu = shown.Menu;
            var names = new[] { "Dingo", "Water Flan", "Dingo", "Dingo" };
            shown.Show(names, new[] { "", "", "", "" }, new[] { 0UL, 0UL, 0UL, 0UL }, 0);
            // the size and height of each row's name, as laid out, at every layout that moves it
            var laidOut = new List<string>();
            for (int i = 0; i < Rows; i++)
            {
                int index = i;
                var label = NameLabel(menu.Targets.RowElement(i)!);
                label.RegisterCallback<GeometryChangedEvent>(_ =>
                    laidOut.Add(string.Format(CultureInfo.InvariantCulture, "row {0}: {1:F1} px, {2:F1} high",
                        index, label.resolvedStyle.fontSize, label.layout.height)));
            }
            shown.LayOut(1920, 1080, 1.0f);
            shown.LayOut(1920, 1080, 1.0f);
            string twoLine = string.Format(CultureInfo.InvariantCulture, "{0:F1} px",
                BattleListRowFit.FontSizeOf(LabelFitTier.TwoLine));
            Assert.That(laidOut, Is.Not.Empty, "the names were laid out");
            Assert.That(laidOut.Any(s => s.Contains(twoLine, StringComparison.Ordinal)), Is.False,
                $"no name is laid out at the two-line size: {string.Join("; ", laidOut)}");
        }
    }
}
