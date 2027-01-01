// FFXU (lane B387, close-buttons-doom-chip): EditMode tests for the Doom countdown on the battle status chips, in
// the aiming (target) box and in the target list's rows.
#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class BattleStatusChipTests
    {
        private static ulong Mask(params int[] bits)
        {
            ulong m = 0;
            foreach (int bit in bits) m |= 1UL << bit;
            return m;
        }

        private static BattlerInfo Doomed(int count) => new BattlerInfo
        {
            Index = 0,
            HasStatusMask = true,
            StatusMask = Mask(BattleStatuses.BitDoom),
            HasStatusCounters = true,
            DoomCounter = count,
        };

        /// <summary>The texts of a row's visible children that carry <paramref name="className"/>.</summary>
        private static List<string> VisibleTexts(VisualElement row, string className)
        {
            var texts = new List<string>();
            for (int i = 0; i < row.childCount; i++)
            {
                var e = row[i];
                if (e.ClassListContains(className) && e.style.display.value != DisplayStyle.None) texts.Add(((Label)e).text);
            }
            return texts;
        }

        private static SensorState NoSensor()
        {
            var hdr = new byte[SensorState.HeaderBytes];
            BitConverter.GetBytes(SensorState.Magic).CopyTo(hdr, 0);
            BitConverter.GetBytes((ushort)SensorState.SupportedVersion).CopyTo(hdr, 4);
            BitConverter.GetBytes((ushort)SensorState.HeaderBytes).CopyTo(hdr, 6);
            BitConverter.GetBytes(1u).CopyTo(hdr, 8);
            hdr[12] = SensorState.FlagInBattle | SensorState.FlagHelpEnabled;
            hdr[13] = 0xff;
            hdr[29] = 0xff;
            var st = new SensorState();
            Assert.That(st.Parse(hdr, hdr.Length), Is.True);
            return st;
        }

        private static SensorView NewAimingBox(out VisualElement pillRow)
        {
            var helpBox = new VisualElement();
            var helpLabel = new Label();
            helpBox.Add(helpLabel);
            var view = new SensorView(new VisualElement(), helpBox, helpLabel, false);
            pillRow = helpBox.Q<VisualElement>("sensor-status-pills")!;
            return view;
        }

        // ---- the chip's text and count -------------------------------------------------------------------------------

        [Test]
        public void DoomChipTextCarriesTheCountAndAllocatesNothing()
        {
            Assert.That(BattleStatuses.FormatDoomChip(6), Is.EqualTo("Doom (6)"));
            Assert.That(BattleStatuses.FormatDoomChip(1), Is.EqualTo("Doom (1)"));
            Assert.That(BattleStatuses.FormatDoomChip(255), Is.EqualTo("Doom (255)"), "a byte's last count");
            Assert.That(BattleStatuses.FormatDoomChip(256), Is.EqualTo("Doom (255)"), "clamped, never out of the table");
            Assert.That(BattleStatuses.FormatDoomChip(-1), Is.EqualTo("Doom (0)"));
            Assert.That(BattleStatuses.FormatDoomChip(6), Is.SameAs(BattleStatuses.FormatDoomChip(6)), "one string per count, made once");

            var doom = new BattleStatusDef(BattleStatuses.BitDoom, "doom", "Doom", "Doom", BattleStatusKind.Debuff);
            var poison = new BattleStatusDef(BattleStatuses.BitPoison, "poison", "Poison", "Psn", BattleStatusKind.Debuff);
            string a = "", b = "", c = "";
            Allocations.None("BattleStatuses.ChipText / FormatDoomChip", () =>
            {
                a = BattleStatuses.ChipText(doom, doom.Label, 6);
                b = BattleStatuses.ChipText(doom, doom.ShortLabel, 6);
                c = BattleStatuses.ChipText(poison, poison.Label, 6);
            });
            Assert.That(a, Is.EqualTo("Doom (6)"), "the aiming box's long chip");
            Assert.That(b, Is.EqualTo("Doom (6)"), "the target list's short chip");
            Assert.That(c, Is.EqualTo("Poison"), "every other status keeps its label");
            Assert.That(BattleStatuses.ChipText(doom, doom.Label, 0), Is.EqualTo("Doom"), "no count known: the plain label");
        }

        [Test]
        public void DoomChipCountIsTheBadgeCountAndNothingWithoutDoomOrCounters()
        {
            var doomed = Doomed(6);
            Assert.That(BattleStatuses.DoomChipCount(doomed), Is.EqualTo(6), "the count B375's over-head badge reads");
            doomed.DoomCounter = 0;
            Assert.That(BattleStatuses.DoomChipCount(doomed), Is.EqualTo(0));
            doomed.DoomCounter = 200;
            doomed.HasStatusCounters = false;
            Assert.That(BattleStatuses.DoomChipCount(doomed), Is.EqualTo(0), "a view from before the counters (88 bytes): nothing is known");
            doomed.HasStatusCounters = true;
            doomed.StatusMask = Mask(BattleStatuses.BitPoison);
            Assert.That(BattleStatuses.DoomChipCount(doomed), Is.EqualTo(0), "a stale counter without the Doom bit: nothing");
            Assert.That(BattleStatuses.DoomChipCount(null), Is.EqualTo(0), "no battler");
        }

        // ---- the aiming (target) box -------------------------------------------------------------------------------

        [Test]
        public void AimingBoxDoomPillCarriesTheCountAndFollowsTheTick()
        {
            var view = NewAimingBox(out var pillRow);
            var text = new UiText();
            var sensor = NoSensor();
            var doomed = Doomed(6);

            Assert.That(view.RenderTargetHelp(text, sensor, doomed, battleActive: true, magicId: 0), Is.True);
            Assert.That(VisibleTexts(pillRow, "status-pill"), Is.EqualTo(new[] { "Doom (6)" }));

            doomed.DoomCounter = 5; // the same status mask: the chip must still follow the count down
            view.RenderTargetHelp(text, sensor, doomed, true, 0);
            Assert.That(VisibleTexts(pillRow, "status-pill"), Is.EqualTo(new[] { "Doom (5)" }));

            doomed.StatusMask |= Mask(BattleStatuses.BitPoison);
            view.RenderTargetHelp(text, sensor, doomed, true, 0);
            Assert.That(VisibleTexts(pillRow, "status-pill"), Is.EqualTo(new[] { "Poison", "Doom (5)" }),
                "the other statuses keep their labels, beside the Doom chip");

            // a view from before the counters: the plain label, as before this lane
            var old = new BattlerInfo { Index = 1, HasStatusMask = true, StatusMask = Mask(BattleStatuses.BitDoom) };
            view.RenderTargetHelp(text, sensor, old, true, 0);
            Assert.That(VisibleTexts(pillRow, "status-pill"), Is.EqualTo(new[] { "Doom" }));
        }

        [Test]
        public void AimingBoxDoomChipAllocatesNothingOnASteadyFrameOrATick()
        {
            var view = NewAimingBox(out var pillRow);
            var text = new UiText();
            var sensor = NoSensor();
            var doomed = Doomed(6);
            view.RenderTargetHelp(text, sensor, doomed, true, 0);
            Allocations.None("SensorView.RenderTargetHelp with a Doom chip, steady aim frame",
                () => view.RenderTargetHelp(text, sensor, doomed, true, 0));
            Assert.That(VisibleTexts(pillRow, "status-pill"), Is.EqualTo(new[] { "Doom (6)" }));

            doomed.DoomCounter = 5;
            Allocations.None("SensorView.RenderTargetHelp, the frame the Doom count ticks",
                () => view.RenderTargetHelp(text, sensor, doomed, true, 0));
            Assert.That(VisibleTexts(pillRow, "status-pill"), Is.EqualTo(new[] { "Doom (5)" }));
        }

        // ---- the target list's rows (the party list) ----------------------------------------------------------------

        private sealed class Menu : IDisposable
        {
            private readonly GameObject _go;
            private readonly FfxGame _game;
            private readonly BattleView _view = BattleData.Shared.View;
            internal readonly Snapshot Snap = new Snapshot { Update = 42 };

            internal BattleMenuView MenuView { get; }
            internal UiText Text { get; } = new UiText();
            internal BattlerInfo Battler { get; }

            internal Menu()
            {
                _go = new GameObject("Doom chip target list test");
                _go.SetActive(false);
                MenuView = new BattleMenuView(new VisualElement(), _go.AddComponent<Ui>());
                _game = new FfxGame(false);
                Text.Bind(_game, 1);
                // a target pick over the party (the game's own list for the side), with one battler under the cursor
                Snap.World.Battle = true;
                Snap.Menus.BattleIds = Array.Empty<byte>();
                Snap.Menus.BattleWindow = 1;
                Snap.Menus.BattleTarget.Open = true;
                Snap.Menus.BattleTarget.Side = 0;
                Snap.Menus.BattleTarget.Character = 0;
                Snap.Menus.BattleTarget.Mask = 1;
                Snap.Menus.BattleTarget.Count = 1;
                Snap.Battlers.Add(new Battler { Index = 0, Exists = true });
                _view.List.Open = false; // no command list of its own: what another test may have left does not count
                _view.HasTargetLists = false; // as with an older native library: the rows come from the snapshot's battlers
                _view.BattleActive = true;
                _view.ActingActor = BattleView.NoActor;
                Battler = _view.Battlers[0];
                Battler.Index = 0;
                Battler.HasStatusMask = true;
                Battler.HasStatusCounters = true;
                Battler.StatusMask = Mask(BattleStatuses.BitDoom);
                Battler.DoomCounter = 6;
                _view.BattlerCount = 1;
            }

            internal List<string> RowTags()
            {
                var strip = MenuView.Targets.RowElement(0)?.Q(className: "target-statuses");
                Assert.That(strip, Is.Not.Null, "the first target row has its status strip");
                return VisibleTexts(strip!, "target-status-tag");
            }

            /// <summary>The row strips' own pass, as <c>Render</c> runs it each frame, through a delegate made once (so
            /// the call itself cannot be what allocates).</summary>
            internal Action StripPass()
            {
                var m = typeof(BattleMenuView).GetMethod("RenderTargetRowStatuses", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.That(m, Is.Not.Null, "BattleMenuView.RenderTargetRowStatuses");
                return (Action)m.CreateDelegate(typeof(Action), MenuView);
            }

            public void Dispose()
            {
                MenuView.Dispose();
                _game.Dispose();
                _view.BattlerCount = 0;
                _view.BattleActive = false;
                UnityEngine.Object.DestroyImmediate(_go);
            }
        }

        [Test]
        public void TargetListDoomTagCarriesTheCountAndFollowsTheTick()
        {
            using var menu = new Menu();
            menu.MenuView.Render(menu.Snap, menu.Text);
            Assert.That(menu.MenuView.Targets.RowElement(0), Is.Not.Null, "the party's row is listed");
            Assert.That(menu.RowTags(), Is.EqualTo(new[] { "Doom (6)" }));

            menu.Battler.DoomCounter = 5;
            menu.MenuView.Render(menu.Snap, menu.Text);
            Assert.That(menu.RowTags(), Is.EqualTo(new[] { "Doom (5)" }), "the same mask: the tag still follows the count");

            menu.Battler.StatusMask = Mask(BattleStatuses.BitSleep, BattleStatuses.BitDoom);
            menu.MenuView.Render(menu.Snap, menu.Text);
            Assert.That(menu.RowTags(), Is.EqualTo(new[] { "Slp", "Doom (5)" }), "other statuses keep their short tags");

            menu.Battler.HasStatusCounters = false; // a view from before the counters
            menu.MenuView.Render(menu.Snap, menu.Text);
            Assert.That(menu.RowTags(), Is.EqualTo(new[] { "Slp", "Doom" }), "the plain tag, as before this lane");
        }

        [Test]
        public void TargetListDoomTagAllocatesNothingOnASteadyFrameOrATick()
        {
            using var menu = new Menu();
            menu.MenuView.Render(menu.Snap, menu.Text);
            Assert.That(menu.RowTags(), Is.EqualTo(new[] { "Doom (6)" }));
            var pass = menu.StripPass();
            Allocations.None("target list status strips, steady frame", pass);
            Assert.That(menu.RowTags(), Is.EqualTo(new[] { "Doom (6)" }));

            menu.Battler.DoomCounter = 4;
            Allocations.None("target list status strips, the frame the Doom count ticks", pass);
            Assert.That(menu.RowTags(), Is.EqualTo(new[] { "Doom (4)" }));
        }

        // ---- lane B424: 2 saturated rows before "+N" and hover tooltips (bottom-left at mouse) ---------------------

        [Test]
        public void TargetListFiveStatusesShowAllWithoutPlusOne()
        {
            // Owner report 2026-12-16_0015_nagi00_a: Pro, Shl, Ref, Hst, Rgn showed "+1" even though there was plenty of room.
            using var menu = new Menu();
            menu.Battler.StatusMask = Mask(
                BattleStatuses.BitProtect,
                BattleStatuses.BitShell,
                BattleStatuses.BitReflect,
                BattleStatuses.BitHaste,
                BattleStatuses.BitRegen);
            menu.Battler.DoomCounter = 0;

            menu.MenuView.Render(menu.Snap, menu.Text);
            Assert.That(menu.RowTags(), Is.EqualTo(new[] { "Pro", "Shl", "Ref", "Hst", "Rgn" }),
                "5 statuses must all show directly with no +1 overflow chip");
        }

        [Test]
        public void TargetListWrapsTwoRowsBeforeOverflowChipAndExposesHoverTooltips()
        {
            using var menu = new Menu();
            // 10 statuses: must fit across 2 rows with no "+N" chip.
            menu.Battler.StatusMask = Mask(
                BattleStatuses.BitProtect,
                BattleStatuses.BitShell,
                BattleStatuses.BitReflect,
                BattleStatuses.BitHaste,
                BattleStatuses.BitRegen,
                BattleStatuses.BitAutoLife,
                BattleStatuses.BitNulBlaze,
                BattleStatuses.BitNulTide,
                BattleStatuses.BitNulShock,
                BattleStatuses.BitNulFrost);
            menu.Battler.DoomCounter = 0;

            menu.MenuView.Render(menu.Snap, menu.Text);
            var tenTags = menu.RowTags();
            Assert.That(tenTags.Count, Is.EqualTo(10), "10 statuses fit in 2 rows without +N");
            Assert.That(tenTags[tenTags.Count - 1], Does.Not.StartWith("+"));

            // 18 statuses: saturates 2 rows, then appends "+X" for the remaining hidden statuses.
            menu.Battler.StatusMask |= Mask(
                BattleStatuses.BitShield,
                BattleStatuses.BitBoost,
                BattleStatuses.BitDefend,
                BattleStatuses.BitGuard,
                BattleStatuses.BitSentinel,
                BattleStatuses.BitPowerBreak,
                BattleStatuses.BitMagicBreak,
                BattleStatuses.BitArmorBreak);

            menu.MenuView.Render(menu.Snap, menu.Text);
            var manyTags = menu.RowTags();
            Assert.That(manyTags.Count, Is.GreaterThan(5), "2 saturated rows must display well more than 4 chips before +X");
            Assert.That(manyTags[manyTags.Count - 1], Does.StartWith("+"), "overflow past 2 rows ends with +X chip");

            // Status chips must be hoverable (PickingMode.Position) so mouse hover can drive the status tooltip.
            var strip = menu.MenuView.Targets.RowElement(0)!.Q(className: "target-statuses")!;
            for (int i = 0; i < strip.childCount; i++)
            {
                if (strip[i].style.display.value == DisplayStyle.None) continue;
                Assert.That(strip[i].pickingMode, Is.EqualTo(PickingMode.Position),
                    $"visible status chip {i} must accept pointer hover");
            }

            // Hovering the first chip ("Pro") shows full name "Protect"; hovering "+N" lists all hidden statuses.
            var targetStrip = menu.MenuView.TargetStatusStripAt(0);
            Assert.That(targetStrip, Is.Not.Null);
            Assert.That(targetStrip!.HiddenCount, Is.GreaterThan(0));
            Assert.That(targetStrip.HoverChipForTest(0, new Vector2(120f, 500f)), Is.True);
            Assert.That(menu.MenuView.StatusTooltip.IsShown, Is.True);
            Assert.That(menu.MenuView.StatusTooltip.CurrentText, Is.EqualTo("Protect"));

            // Hovering "+N" shows every hidden status by full name (including unabbreviated "Power Break" / "Armor Break").
            int moreIdx = targetStrip.ShownChipCount;
            Assert.That(targetStrip.HoverChipForTest(moreIdx, new Vector2(240f, 500f)), Is.True);
            string moreTip = menu.MenuView.StatusTooltip.CurrentText;
            Assert.That(moreTip, Does.Contain("Armor Break"), "hidden Break status must appear by full name in +N tooltip");
            Assert.That(moreTip.Split('\n').Length, Is.EqualTo(targetStrip.HiddenCount),
                "+N tooltip must list every hidden status");
        }

        [Test]
        public void StatusChipPackRowsSaturatesTwoRowsBeforeOverflowAndTooltipAnchorsBottomLeftAtMouse()
        {
            // Width 100, chip width 30, gap 3: 3 chips per row (30+3+30+3+30 = 96 <= 100) -> 6 chips fit in 2 rows.
            var w6 = new float[] { 30, 30, 30, 30, 30, 30 };
            Assert.That(BattleStatusChipStrip.PackRows(w6, 6, 100f, 3f, 28f, maxRows: 2), Is.EqualTo(6),
                "6 chips saturate 2 rows cleanly with no +N");

            // 7 chips: 3 on row 1, 2 on row 2 + "+2" (28px) -> 5 chips shown directly + "+2" on row 2.
            var w7 = new float[] { 30, 30, 30, 30, 30, 30, 30 };
            Assert.That(BattleStatusChipStrip.PackRows(w7, 7, 100f, 3f, 28f, maxRows: 2), Is.EqualTo(5),
                "7th chip overflows row 2, so 5 chips + +2 saturate both rows");

            // Tooltip placement: bottom-left corner (x, y + h) equals pointer (mouse overlaps ~0% of tooltip).
            var pointer = new Vector2(320f, 640f);
            var tipSize = new Vector2(110f, 44f);
            var screen = new Vector2(1280f, 720f);
            var pos = BattleStatusTooltip.PlaceBottomLeftAtPointer(pointer, tipSize, screen);
            Assert.That(pos.x, Is.EqualTo(pointer.x).Within(0.01f), "tooltip left edge sits at mouse X");
            Assert.That(pos.y + tipSize.y, Is.EqualTo(pointer.y).Within(0.01f), "tooltip bottom edge sits at mouse Y");

            // Edge clamping near top-right keeps tooltip on screen.
            var topRight = BattleStatusTooltip.PlaceBottomLeftAtPointer(new Vector2(1250f, 20f), tipSize, screen);
            Assert.That(topRight.x + tipSize.x, Is.LessThanOrEqualTo(screen.x - 5.9f));
            Assert.That(topRight.y, Is.GreaterThanOrEqualTo(5.9f));
        }

        [Test]
        public void SensorAimingBoxPillsWrapTwoRowsAndShowTooltipOnHover()
        {
            var root = new VisualElement();
            var helpBox = new VisualElement();
            var helpLabel = new Label();
            helpBox.Add(helpLabel);
            root.Add(helpBox);
            var tooltip = new BattleStatusTooltip(root, false);
            try
            {
                var view = new SensorView(root, helpBox, helpLabel, false, null, tooltip);
                var text = new UiText();
                var sensor = NoSensor();
                var target = new BattlerInfo
                {
                    Index = 0,
                    HasStatusMask = true,
                    HasStatusCounters = true,
                    DoomCounter = 4,
                    StatusMask = Mask(
                        BattleStatuses.BitProtect,
                        BattleStatuses.BitShell,
                        BattleStatuses.BitPowerBreak,
                        BattleStatuses.BitDoom),
                };

                Assert.That(view.RenderTargetHelp(text, sensor, target, battleActive: true, magicId: 0), Is.True);
                Assert.That(view.StatusStrip.HoverChipForTest(2, new Vector2(200f, 400f)), Is.True);
                Assert.That(tooltip.CurrentText, Is.EqualTo("Power Break"));
                Assert.That(view.StatusStrip.HoverChipForTest(3, new Vector2(220f, 400f)), Is.True);
                Assert.That(tooltip.CurrentText, Is.EqualTo("Doom (4)"));
            }
            finally
            {
                tooltip.Dispose();
            }
        }

        [Test]
        public void PackRowsAccountsForTrailingMarginAndSingleWideChip()
        {
            // Yoga flex-wrap counts each chip's margin-right (gap = 3) on every item including the last on a row.
            // At width 98, 3 chips take 3 * (30 + 3) = 99 > 98, so Yoga only fits 2 per row; packing 6 would wrap to row 3.
            // Row 1 holds 2 chips (66 <= 98); row 2 holds 2 chips + "+2" (66 + 31 = 97 <= 98) -> 4 shown + "+2".
            var w6 = new float[] { 30, 30, 30, 30, 30, 30 };
            Assert.That(BattleStatusChipStrip.PackRows(w6, 6, 98f, 3f, 28f, maxRows: 2), Is.EqualTo(4),
                "trailing margin-right must be counted so Yoga never spills chips onto a 3rd row");

            // A single chip wider than the container (60 > 50) must not be packed past the panel edge when "+N" fits.
            var wide = new float[] { 60, 30, 30 };
            Assert.That(BattleStatusChipStrip.PackRows(wide, 3, 50f, 3f, 28f, maxRows: 2), Is.EqualTo(0),
                "chip wider than available width must fall back to +N instead of overflowing");
        }

        [Test]
        public void StatusTooltipNeverCoversHoveredChipOrStripRowsAcrossScalesAndAspects()
        {
            const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            var owner = ScriptableObject.CreateInstance<PanelSettings>();
            object? panel = null;
            FontAsset? fontAsset = null;
            var go = new GameObject("battle-chip-layout-test");
            go.SetActive(false);
            BattleMenuView? menu = null;
            FfxGame? game = null;
            var view = BattleData.Shared.View;
            try
            {
                var uiAsm = typeof(VisualElement).Assembly;
                var panelType = uiAsm.GetType("UnityEngine.UIElements.Panel")!;
                var create = panelType.GetMethod("CreateEditorPanel", Any, null, new[] { typeof(ScriptableObject) }, null)!;
                panel = create.Invoke(null, new object[] { owner })!;
                var basePanelType = panel.GetType();
                var phaseType = uiAsm.GetType("UnityEngine.UIElements.VisualTreeUpdatePhase")!;
                var updater = basePanelType.GetField("m_VisualTreeUpdater", Any)!.GetValue(panel)!;
                var updatePhase = updater.GetType().GetMethod("UpdateVisualTreePhase", Any, null, new[] { phaseType }, null)!;
                var phaseStyles = Enum.Parse(phaseType, "Styles");
                var phaseLayout = Enum.Parse(phaseType, "Layout");
                var phaseTransform = Enum.Parse(phaseType, "TransformClip");
                var dispatcher = basePanelType.GetProperty("dispatcher", Any)?.GetValue(panel);
                var processEvents = dispatcher?.GetType().GetMethod("ProcessEventQueue", Any, null, Type.EmptyTypes, null);
                var scaleProp = basePanelType.GetProperty("scale", Any);
                var pixelsPerPointProp = basePanelType.GetProperty("pixelsPerPoint", Any);

                var root = (VisualElement)basePanelType.GetProperty("visualTree", Any)!.GetValue(panel)!;
                root.AddToClassList("ui-game");
                var theme = Resources.Load<ThemeStyleSheet>("GameUiTheme");
                if (theme != null) root.styleSheets.Add(theme);
                var ffxu = Resources.Load<StyleSheet>("ffxu");
                if (ffxu != null) root.styleSheets.Add(ffxu);
                var battleCss = Resources.Load<StyleSheet>("ffxu-battle");
                if (battleCss != null) root.styleSheets.Add(battleCss);
                var font = Resources.Load<Font>("Lato-Regular");
                if (font != null)
                {
                    fontAsset = FontAsset.CreateFontAsset(font);
                    if (fontAsset != null)
                        root.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromSDFFont(fontAsset));
                }

                void LayoutAt(int w, int h, float uiScale)
                {
                    var reference = SafeArea.Reference(w, h);
                    float k = Mathf.Min(w / (float)reference.x, h / (float)reference.y);
                    float panelScale = InterfaceScale.Panel(uiScale, w, h);
                    float ppu = k * panelScale;
                    if (scaleProp != null && scaleProp.CanWrite) scaleProp.SetValue(panel, panelScale);
                    if (pixelsPerPointProp != null && pixelsPerPointProp.CanWrite) pixelsPerPointProp.SetValue(panel, k);
                    root.style.width = w / ppu;
                    root.style.height = h / ppu;
                    for (int pass = 0; pass < 6; pass++)
                    {
                        updatePhase.Invoke(updater, new[] { phaseStyles });
                        updatePhase.Invoke(updater, new[] { phaseLayout });
                        updatePhase.Invoke(updater, new[] { phaseTransform });
                        processEvents?.Invoke(dispatcher, null);
                    }
                }

                var ui = go.AddComponent<Ui>();
                menu = new BattleMenuView(root, ui);
                game = new FfxGame(false);
                var text = new UiText();
                text.Bind(game, 1);

                ulong fiveBuffs = Mask(
                    BattleStatuses.BitProtect, BattleStatuses.BitShell, BattleStatuses.BitReflect,
                    BattleStatuses.BitHaste, BattleStatuses.BitRegen);
                ulong fifteenStatuses = fiveBuffs | Mask(
                    BattleStatuses.BitAutoLife, BattleStatuses.BitNulBlaze, BattleStatuses.BitNulTide,
                    BattleStatuses.BitNulShock, BattleStatuses.BitNulFrost, BattleStatuses.BitShield,
                    BattleStatuses.BitBoost, BattleStatuses.BitPowerBreak, BattleStatuses.BitMagicBreak,
                    BattleStatuses.BitArmorBreak);

                var snap = new Snapshot { Update = 77 };
                snap.World.Battle = true;
                snap.Menus.BattleIds = Array.Empty<byte>();
                snap.Menus.BattleWindow = 1;
                snap.Menus.BattleTarget.Open = true;
                snap.Menus.BattleTarget.Side = 0;
                snap.Menus.BattleTarget.Character = 0;
                snap.Menus.BattleTarget.Mask = 0x7;
                snap.Menus.BattleTarget.Count = 3;
                snap.Battlers.Add(new Battler { Index = 0, Exists = true });
                snap.Battlers.Add(new Battler { Index = 3, Exists = true });
                snap.Battlers.Add(new Battler { Index = 6, Exists = true });

                view.List.Open = false;
                view.HasTargetLists = false;
                view.BattleActive = true;
                view.ActingActor = BattleView.NoActor;
                view.BattlerCount = 3;
                view.Battlers[0].Index = 0; view.Battlers[0].HasStatusMask = true; view.Battlers[0].StatusMask = fiveBuffs;
                view.Battlers[1].Index = 3; view.Battlers[1].HasStatusMask = true; view.Battlers[1].StatusMask = fifteenStatuses;
                view.Battlers[2].Index = 6; view.Battlers[2].HasStatusMask = true; view.Battlers[2].StatusMask = 0;

                menu.Render(snap, text);
                menu.Targets.Present(new[] { "Tidus", "Kimahri", "Mech Scouter" }, cursor: 0, scope: 1,
                    enabled: null, local: null, counts: new[] { "", "", "2750 / 2750" },
                    greyed: null, icons: null, gearMarks: null);

                var cases = new[]
                {
                    (1920, 1080, 0.85f),
                    (1920, 1080, 1.00f),
                    (1920, 1080, 1.50f),
                    (1440, 1080, 0.85f),
                    (1440, 1080, 1.00f),
                    (1440, 1080, 1.50f),
                };

                foreach (var (w, h, scale) in cases)
                {
                    LayoutAt(w, h, scale);
                    var strip1 = menu.TargetStatusStripAt(1)!;
                    var strip2 = menu.TargetStatusStripAt(2)!;
                    strip2.Render(fifteenStatuses, 0, false);
                    LayoutAt(w, h, scale);

                    Rect panelBound = menu.Panel.worldBound;
                    foreach (var strip in new[] { strip1, strip2 })
                    {
                        Rect stripBound = strip.Root.worldBound;
                        int visRows = 0;
                        float lastY = float.NegativeInfinity;
                        for (int i = 0; i < strip.Root.childCount; i++)
                        {
                            var chip = strip.Root[i];
                            if (chip.style.display.value == DisplayStyle.None) continue;
                            Rect cr = chip.worldBound;
                            Assert.That(cr.xMax, Is.LessThanOrEqualTo(stripBound.xMax + 0.75f),
                                $"chip {i} ('{((Label)chip).text}') spilled past strip at {w}x{h} {scale}: chip.xMax={cr.xMax:F1} > strip.xMax={stripBound.xMax:F1}");
                            Assert.That(cr.xMax, Is.LessThanOrEqualTo(panelBound.xMax + 0.75f),
                                $"chip {i} ('{((Label)chip).text}') spilled past panel at {w}x{h} {scale}: chip.xMax={cr.xMax:F1} > panel.xMax={panelBound.xMax:F1}");
                            if (visRows == 0 || cr.yMin - lastY > Math.Max(4f, cr.height * 0.5f))
                            {
                                visRows++;
                                lastY = cr.yMin;
                            }
                        }
                        Assert.That(visRows, Is.LessThanOrEqualTo(BattleStatusChipStrip.MaxRows),
                            $"status strip wrapped to {visRows} rows (max {BattleStatusChipStrip.MaxRows}) at {w}x{h} {scale}");
                    }

                    // Hover Kimahri's "+N" chip at its center and verify tooltip covers neither "+N" nor row 1 above it.
                    Assert.That(strip1.HiddenCount, Is.GreaterThan(0), $"Kimahri should overflow into +N at {w}x{h} {scale}");
                    int moreIdx = strip1.ShownChipCount;
                    var moreChip = strip1.Root[moreIdx];
                    Rect moreRect = moreChip.worldBound;
                    Rect hostRect = menu.StatusTooltip.Root.parent.worldBound;
                    Vector2 ptrLocal = new Vector2(moreRect.center.x - hostRect.xMin, moreRect.center.y - hostRect.yMin);
                    Assert.That(strip1.HoverChipForTest(moreIdx, ptrLocal), Is.True);
                    LayoutAt(w, h, scale);

                    Rect tipBound = menu.StatusTooltip.Root.worldBound;
                    Assert.That(tipBound.width, Is.GreaterThan(10f));
                    Assert.That(tipBound.yMax, Is.LessThanOrEqualTo(moreRect.center.y + 0.5f),
                        $"tooltip must sit above pointer at {w}x{h} {scale}");
                    Assert.That(tipBound.Overlaps(moreRect), Is.False,
                        $"tooltip must not cover the +N chip it explains at {w}x{h} {scale}: tip={tipBound}, chip={moreRect}");
                    for (int i = 0; i < strip1.Root.childCount; i++)
                    {
                        var chip = strip1.Root[i];
                        if (chip.style.display.value == DisplayStyle.None) continue;
                        Assert.That(tipBound.Overlaps(chip.worldBound), Is.False,
                            $"tooltip must not cover chip {i} ('{((Label)chip).text}') at {w}x{h} {scale}: tip={tipBound}, chip={chip.worldBound}");
                    }

                    // Also exercise hide -> reshow -> hover in the same frame before layout runs (as when
                    // a live status mask flips or a self-test stages masks in LateUpdate after BattleMenuView.Render).
                    strip1.Render(0, 0, false);
                    strip1.Render(fifteenStatuses, 0, false);
                    Assert.That(strip1.HoverChipForTest(moreIdx, ptrLocal), Is.True);
                    LayoutAt(w, h, scale);
                    tipBound = menu.StatusTooltip.Root.worldBound;
                    for (int i = 0; i < strip1.Root.childCount; i++)
                    {
                        var chip = strip1.Root[i];
                        if (chip.style.display.value == DisplayStyle.None) continue;
                        Assert.That(tipBound.Overlaps(chip.worldBound), Is.False,
                            $"tooltip after hide+reshow must not cover chip {i} ('{((Label)chip).text}') at {w}x{h} {scale}: tip={tipBound}, chip={chip.worldBound}");
                    }
                    menu.StatusTooltip.Hide();
                }

                // Red->green regression for live 4:3 100% overlap: hovering a strip whose chips have 0x0 worldBound
                // at Show time (e.g. right after display:none -> flex before Yoga lays them out) must still lift the
                // tooltip above every chip once Yoga layout finishes.
                {
                    LayoutAt(1440, 1080, 1.00f);
                    var strip1 = menu.TargetStatusStripAt(1)!;
                    int origMoreIdx = strip1.ShownChipCount;
                    Rect origMoreRect = strip1.Root[origMoreIdx].worldBound;
                    Rect hostRect = menu.StatusTooltip.Root.parent.worldBound;
                    Vector2 ptrLocal = new Vector2(origMoreRect.center.x - hostRect.xMin, origMoreRect.center.y - hostRect.yMin);

                    // Hide strip and lay out so every chip has 0x0 worldBound.
                    strip1.Render(0, 0, false);
                    LayoutAt(1440, 1080, 1.00f);

                    // Re-show and hover immediately before Yoga has laid out the chips.
                    strip1.Render(fifteenStatuses, 0, false);
                    int moreIdx = strip1.HiddenCount > 0 ? strip1.ShownChipCount : Math.Max(0, strip1.ShownChipCount - 1);
                    Assert.That(strip1.HoverChipForTest(moreIdx, ptrLocal), Is.True);
                    LayoutAt(1440, 1080, 1.00f);

                    Rect tipBound = menu.StatusTooltip.Root.worldBound;
                    Assert.That(tipBound.width, Is.GreaterThan(10f));
                    for (int i = 0; i < strip1.Root.childCount; i++)
                    {
                        var chip = strip1.Root[i];
                        if (chip.style.display.value == DisplayStyle.None) continue;
                        Assert.That(tipBound.Overlaps(chip.worldBound), Is.False,
                            $"tooltip shown before strip layout must clear chip {i} ('{((Label)chip).text}') after layout: tip={tipBound}, chip={chip.worldBound}");
                    }
                    menu.StatusTooltip.Hide();
                }
            }
            finally
            {
                menu?.Dispose();
                game?.Dispose();
                view.BattlerCount = 0;
                view.BattleActive = false;
                if (panel is IDisposable d) d.Dispose();
                TextCoreTestFonts.Destroy(fontAsset);
                UnityEngine.Object.DestroyImmediate(owner);
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void TooltipMoveAndOverflowStripSteadyFrameAllocateZero()
        {
            using var menu = new Menu();
            menu.Battler.StatusMask = Mask(
                BattleStatuses.BitProtect, BattleStatuses.BitShell, BattleStatuses.BitReflect,
                BattleStatuses.BitHaste, BattleStatuses.BitRegen, BattleStatuses.BitAutoLife,
                BattleStatuses.BitNulBlaze, BattleStatuses.BitNulTide, BattleStatuses.BitNulShock,
                BattleStatuses.BitNulFrost, BattleStatuses.BitShield, BattleStatuses.BitBoost,
                BattleStatuses.BitPowerBreak, BattleStatuses.BitMagicBreak, BattleStatuses.BitArmorBreak);
            menu.Battler.DoomCounter = 0;

            menu.MenuView.Render(menu.Snap, menu.Text);
            var strip = menu.MenuView.TargetStatusStripAt(0)!;
            int moreIdx = strip.ShownChipCount;
            Assert.That(strip.HoverChipForTest(moreIdx, new Vector2(200f, 500f)), Is.True);
            var ownerChip = strip.Root[moreIdx];
            var pass = menu.StripPass();

            Allocations.None("steady 15-status +N target strip", pass);
            Allocations.None("BattleStatusTooltip.Move while hovering", () =>
                menu.MenuView.StatusTooltip.Move(ownerChip, new Vector2(205f, 498f)));
        }
    }
}
