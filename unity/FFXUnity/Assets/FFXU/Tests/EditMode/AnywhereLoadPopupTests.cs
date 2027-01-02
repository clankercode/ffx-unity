// FFXU (lane B390, load-popup): EditMode layout and interaction tests for AnywhereLoadView's popup confirm,
// double-click load, top-right [X] close button, bigger pictures, and details/party table.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Saves;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    [TestFixture]
    public sealed class AnywhereLoadPopupTests
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static SaveEntry QuickEntry(string id = "q1", string label = "Quick save", long seq = 12) => new()
        {
            id = id,
            label = label,
            sequence = seq,
            saved = "2026-12-15T10:00:00Z",
            Stock = false,
            Classic = false,
        };

        private static SaveEntry DamagedEntry() => new()
        {
            id = "3",
            label = "Save 3",
            saved = "2026-12-15T09:00:00Z",
            Stock = true,
            Classic = false,
            Damaged = true,
        };

        private sealed class LayoutHost : IDisposable
        {
            private readonly ScriptableObject _owner;
            private readonly object _panel;
            private readonly object _updater;
            private readonly MethodInfo _updatePhase;
            private readonly object _phaseStyles;
            private readonly object _phaseLayout;
            private readonly object _phaseTransform;
            private readonly object? _dispatcher;
            private readonly MethodInfo? _processEvents;
            private readonly PropertyInfo? _scaleProp;
            private readonly PropertyInfo? _pixelsPerPointProp;
            private readonly FontAsset? _font;

            internal readonly VisualElement Root;

            internal LayoutHost()
            {
                _owner = ScriptableObject.CreateInstance<PanelSettings>();
                var uiAsm = typeof(VisualElement).Assembly;
                var panelType = uiAsm.GetType("UnityEngine.UIElements.Panel");
                Assert.That(panelType, Is.Not.Null);
                var create = panelType!.GetMethod("CreateEditorPanel", Any, null, new[] { typeof(ScriptableObject) }, null);
                Assert.That(create, Is.Not.Null);
                _panel = create!.Invoke(null, new object[] { _owner })!;
                var basePanelType = _panel.GetType();
                var phaseType = uiAsm.GetType("UnityEngine.UIElements.VisualTreeUpdatePhase");
                _updater = basePanelType.GetField("m_VisualTreeUpdater", Any)!.GetValue(_panel)!;
                _updatePhase = _updater.GetType().GetMethod("UpdateVisualTreePhase", Any, null, new[] { phaseType! }, null)!;
                _phaseStyles = Enum.Parse(phaseType!, "Styles");
                _phaseLayout = Enum.Parse(phaseType!, "Layout");
                _phaseTransform = Enum.Parse(phaseType!, "TransformClip");
                _dispatcher = basePanelType.GetProperty("dispatcher", Any)?.GetValue(_panel);
                _processEvents = _dispatcher?.GetType().GetMethod("ProcessEventQueue", Any, null, Type.EmptyTypes, null);
                _scaleProp = basePanelType.GetProperty("scale", Any);
                _pixelsPerPointProp = basePanelType.GetProperty("pixelsPerPoint", Any);
                Root = (VisualElement)basePanelType.GetProperty("visualTree", Any)!.GetValue(_panel)!;
                Root.AddToClassList("ui-game");

                var theme = Resources.Load<ThemeStyleSheet>("GameUiTheme");
                if (theme != null) Root.styleSheets.Add(theme);
                var ffxu = Resources.Load<StyleSheet>("ffxu");
                if (ffxu != null) Root.styleSheets.Add(ffxu);

                var font = Resources.Load<Font>("Lato-Regular");
                if (font != null)
                {
                    _font = FontAsset.CreateFontAsset(font);
                    if (_font != null)
                        Root.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromSDFFont(_font));
                }
            }

            internal void LayoutAt(int screenWidth, int screenHeight, float uiScale)
            {
                var reference = SafeArea.Reference(screenWidth, screenHeight);
                float k = Mathf.Min(screenWidth / (float)reference.x, screenHeight / (float)reference.y);
                float panelScale = InterfaceScale.Panel(uiScale, screenWidth, screenHeight);
                float pixelsPerUnit = k * panelScale;
                float logicalW = screenWidth / pixelsPerUnit;
                float logicalH = screenHeight / pixelsPerUnit;

                if (_scaleProp != null && _scaleProp.CanWrite) _scaleProp.SetValue(_panel, panelScale);
                if (_pixelsPerPointProp != null && _pixelsPerPointProp.CanWrite) _pixelsPerPointProp.SetValue(_panel, k);

                Root.style.width = logicalW;
                Root.style.height = logicalH;
                StepLayout();
            }

            internal void StepLayout(int passes = 3)
            {
                for (int i = 0; i < passes; i++)
                {
                    _updatePhase.Invoke(_updater, new[] { _phaseStyles });
                    _updatePhase.Invoke(_updater, new[] { _phaseLayout });
                    _updatePhase.Invoke(_updater, new[] { _phaseTransform });
                    _processEvents?.Invoke(_dispatcher, null);
                }
            }

            internal void SendPointerDown(VisualElement target, Vector2 panelPos, int clickCount = 1, int pointerId = 0)
            {
                using var evt = PointerDownEvent.GetPooled(new Event
                {
                    type = EventType.MouseDown,
                    button = 0,
                    clickCount = clickCount,
                    mousePosition = panelPos,
                });
                evt.target = target;
                target.SendEvent(evt);
                _processEvents?.Invoke(_dispatcher, null);
                StepLayout();
            }

            internal void SendPointerUp(VisualElement target, Vector2 panelPos, int clickCount = 1)
            {
                using var evt = PointerUpEvent.GetPooled(new Event
                {
                    type = EventType.MouseUp,
                    button = 0,
                    clickCount = clickCount,
                    mousePosition = panelPos,
                });
                evt.target = target;
                target.SendEvent(evt);
                _processEvents?.Invoke(_dispatcher, null);
                StepLayout();
            }

            internal void SendWheel(VisualElement target, Vector2 panelPos, Vector2 delta)
            {
                using var evt = WheelEvent.GetPooled(new Event
                {
                    type = EventType.ScrollWheel,
                    mousePosition = panelPos,
                    delta = delta,
                });
                evt.target = target;
                target.SendEvent(evt);
                _processEvents?.Invoke(_dispatcher, null);
                StepLayout();
            }

            internal void SendKeyDown(VisualElement target, KeyCode key)
            {
                using var evt = KeyDownEvent.GetPooled('\0', key, EventModifiers.None);
                evt.target = target;
                target.SendEvent(evt);
                _processEvents?.Invoke(_dispatcher, null);
                StepLayout();
            }

            internal void SendNavMove(VisualElement target, NavigationMoveEvent.Direction dir)
            {
                using var evt = NavigationMoveEvent.GetPooled(dir, EventModifiers.None);
                evt.target = target;
                target.SendEvent(evt);
                _processEvents?.Invoke(_dispatcher, null);
                StepLayout();
            }

            public void Dispose()
            {
                Root.Clear();
                TextCoreTestFonts.Destroy(_font);
                if (_owner != null) UnityEngine.Object.DestroyImmediate(_owner);
            }
        }

        [TestCase(1920, 1080, 1.0f, false)]
        [TestCase(1920, 1080, 1.0f, true)]
        [TestCase(2560, 1080, 1.0f, true)]
        [TestCase(1920, 1080, 2.0f, true)]
        public void PageSizeIsIdenticalWithAndWithoutConfirmPopup(int width, int height, float uiScale, bool menuMode)
        {
            using var host = new LayoutHost();
            var page = new AnywhereLoadView();
            host.Root.Add(page);
            page.Present(new[] { QuickEntry("q1", "Quick save", 2), QuickEntry("q2", "Boss", 1) }, menu: menuMode);
            page.SetPlace("", "", true, "Last saved 3 min ago (quick save)");
            host.LayoutAt(width, height, uiScale);

            var before = page.PanelBounds;
            var listBefore = page.Q<ListView>()!.worldBound;
            Assert.That(before.width, Is.GreaterThan(200f));
            Assert.That(before.height, Is.GreaterThan(200f));

            page.LoadPrompt = e => $"Load {SaveRules.PromptName(e)}? Your current progress is kept as a quick save first.";
            page.Submit();
            host.StepLayout();

            Assert.That(page.Confirming, Is.True);
            var during = page.PanelBounds;
            var listDuring = page.Q<ListView>()!.worldBound;
            Assert.That(during.width, Is.EqualTo(before.width).Within(0.5f), "panel width must not change when confirming");
            Assert.That(during.height, Is.EqualTo(before.height).Within(0.5f), "panel height must not change when confirming");
            Assert.That(during.x, Is.EqualTo(before.x).Within(0.5f), "panel x must not shift when confirming");
            Assert.That(during.y, Is.EqualTo(before.y).Within(0.5f), "panel y must not shift when confirming");
            Assert.That(listDuring.height, Is.EqualTo(listBefore.height).Within(0.5f), "list height must not change when confirming");
            Assert.That(listDuring.y, Is.EqualTo(listBefore.y).Within(0.5f), "list y must not shift when confirming");

            page.Cancel();
            host.StepLayout();
            var after = page.PanelBounds;
            Assert.That(after.height, Is.EqualTo(before.height).Within(0.5f), "panel height must stay identical after cancel");
        }

        [Test]
        public void CloseButtonSitsTopRightAndLeavesWhileEscCancelsPopupFirst()
        {
            using var host = new LayoutHost();
            var page = new AnywhereLoadView();
            host.Root.Add(page);
            page.Present(new[] { QuickEntry() }, menu: true);
            page.SetPlace("", "", true, "");
            host.LayoutAt(1920, 1080, 1.0f);

            var backButtons = page.Query<Button>().ToList().FindAll(b => b.text == "Back");
            Assert.That(backButtons, Is.Empty, "Back button must be removed from the action bar");

            var close = page.Q<Button>("save-close");
            Assert.That(close, Is.Not.Null, "Top-right [X] close button (#save-close) must exist");
            var panel = page.PanelBounds;
            Assert.That(close!.worldBound.xMax, Is.GreaterThan(panel.xMax - 60f), "[X] must be near top-right");
            Assert.That(close.worldBound.yMin, Is.LessThan(panel.yMin + 50f), "[X] must be near top-right");

            int closedCount = 0;
            page.Closed += () => closedCount++;

            // Clicking [X] when no popup is open leaves the page immediately.
            var closePt = close.worldBound.center;
            host.SendPointerDown(close, closePt);
            host.SendPointerUp(close, closePt);
            Assert.That(closedCount, Is.EqualTo(1), "[X] leaves the page when idle");

            // Open confirm popup: Esc (GoBack) cancels the popup first without closing the page.
            page.Submit();
            host.StepLayout();
            Assert.That(page.Confirming, Is.True);
            page.GoBack();
            Assert.That(page.Confirming, Is.False, "Esc/GoBack cancels the popup first");
            Assert.That(closedCount, Is.EqualTo(1), "Esc/GoBack must not close the page while cancelling the popup");

            // Esc/GoBack again leaves the page.
            page.GoBack();
            Assert.That(closedCount, Is.EqualTo(2), "Second Esc/GoBack leaves the page");

            // Clicking [X] while a confirm popup is open still leaves the page directly (not dual-use).
            page.Submit();
            host.StepLayout();
            Assert.That(page.Confirming, Is.True);
            var scrim = page.Q<VisualElement>("save-confirm-scrim")!;
            host.SendPointerDown(scrim, closePt);
            Assert.That(closedCount, Is.EqualTo(3), "[X] leaves the page immediately even while confirming");
            Assert.That(page.Confirming, Is.False);
        }

        [Test]
        public void TheSavesPageWearsTheEscMenuShellInMenuMode()
        {
            using var host = new LayoutHost();
            var page = new AnywhereLoadView();
            host.Root.Add(page);
            page.Present(new[] { QuickEntry() }, menu: true);
            page.SetPlace("", "", true, "");
            host.LayoutAt(1920, 1080, 1.0f);

            var shell = page.HeaderForTest;
            Assert.That(shell.Text, Is.EqualTo("FFX|U › Saves"), "the crumbs name the page under the menu");
            Assert.That(shell.LinkCount, Is.EqualTo(1), "only FFX|U is a link");
            Assert.That(shell.BackButton.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex), "Back shows in the menu");
            Assert.That(page.HelpTextForTest, Does.StartWith("[Esc] Back"));
            string report = page.ShellReport();
            Assert.That(report, Does.Not.Contain("FAULT"), report);

            // Close is the whole menu's: the owner's CloseAll takes it; without one the page just closes.
            int all = 0, closed = 0;
            page.Closed += () => closed++;
            page.CloseAll = () => { all++; return true; };
            var close = page.Q<Button>("save-close")!;
            host.SendPointerDown(close, close.worldBound.center);
            host.SendPointerUp(close, close.worldBound.center);
            Assert.That(all, Is.EqualTo(1), "× closes the Esc menu");
            Assert.That(closed, Is.EqualTo(0), "the page itself is not left first");
            page.CloseAll = null;

            // The crumb and the Esc badge both go back a page.
            Assert.That(shell.ClickCrumbForTest(0), Is.True);
            Assert.That(closed, Is.EqualTo(1), "FFX|U goes back to the menu's home");
            page.Present(new[] { QuickEntry() }, menu: true);
            Assert.That(page.KeysForTest.ClickForTest(0), Is.True, "the [Esc] Back badge takes a click");
            Assert.That(closed, Is.EqualTo(2));
        }

        [Test]
        public void TheSavesPageBadgesNameThePadsButtonsAndItsStartCloses()
        {
            using var host = new LayoutHost();
            var page = new AnywhereLoadView();
            host.Root.Add(page);
            page.Present(new[] { QuickEntry() }, menu: true);
            page.SetPlace("", "", true, "");
            page.SetPad(true, playStation: false);
            Assert.That(page.HelpTextForTest, Does.StartWith("[B] Back"), page.HelpTextForTest);
            Assert.That(page.HelpTextForTest, Does.Not.Contain("[Menu] Close"), "no Start badge without the owner's Close");
            int all = 0;
            page.CloseAll = () => { all++; return true; };
            page.SetPad(true, playStation: true);
            Assert.That(page.HelpTextForTest, Does.StartWith("[○] Back"), page.HelpTextForTest);
            Assert.That(page.HelpTextForTest, Does.Contain("[Options] Close"), page.HelpTextForTest);
            Assert.That(page.KeysForTest.ClickForTest(3), Is.True, "the Start badge takes a click");
            Assert.That(all, Is.EqualTo(1));
        }

        [Test]
        public void TheCornerCheckFindsASquareFootAndPassesTheRoundedOne()
        {
            using var host = new LayoutHost();
            var panel = new VisualElement();
            panel.AddToClassList("ui-panel");
            panel.style.width = 400; panel.style.height = 200;
            panel.style.paddingLeft = 0; panel.style.paddingRight = 0; panel.style.paddingBottom = 0;
            panel.style.borderBottomRightRadius = 12; panel.style.borderBottomLeftRadius = 4;
            var body = new VisualElement { style = { flexGrow = 1 } };
            var foot = new VisualElement { name = "foot" };
            foot.style.height = 30;
            foot.style.backgroundColor = new Color(0.1f, 0.1f, 0.1f, 1f);
            panel.Add(body); panel.Add(foot);
            host.Root.Add(panel);
            host.LayoutAt(1920, 1080, 1.0f);
            Assert.That(ShellChecks.CornerFaults(panel), Does.Contain("foot@bottom-right"), "a square foot pokes out");

            foot.AddToClassList("panel-foot");
            host.StepLayout();
            Assert.That(ShellChecks.CornerFaults(panel), Is.Empty, ".panel-foot rounds it to the panel's inner radius");
        }

        [Test]
        public void RowDoubleClickLoadsImmediatelyWhenNothingCanBeLostAndRefusesWhenBlocked()
        {
            using var host = new LayoutHost();
            var page = new AnywhereLoadView();
            host.Root.Add(page);

            // 1. Title screen (menu: false): nothing can be lost -> double-click loads at once with no popup.
            var save = QuickEntry("q1", "Besaid", 5);
            SaveEntry? loaded = null;
            page.Load += e => loaded = e;
            page.Present(new[] { save, DamagedEntry() }, menu: false);
            host.LayoutAt(1920, 1080, 1.0f);

            var rows = page.Query<VisualElement>(className: "save-row").ToList();
            Assert.That(rows.Count, Is.GreaterThanOrEqualTo(2));
            host.SendPointerDown(rows[0], rows[0].worldBound.center, clickCount: 2);
            Assert.That(loaded, Is.SameAs(save), "double-click on title screen loads immediately");
            Assert.That(page.Confirming, Is.False, "no popup on title screen double-click");

            // 2. Damaged save still refuses on double-click.
            loaded = null;
            host.SendPointerDown(rows[1], rows[1].worldBound.center, clickCount: 2);
            Assert.That(loaded, Is.Null, "damaged save must never load on double-click");
            Assert.That(page.Confirming, Is.False);
            Assert.That(page.Status, Does.Contain(AnywhereLoadView.DamagedText));

            // 3. Menu mode with no unsaved progress ("Nothing has changed since your last save."): loads at once.
            loaded = null;
            page.Present(new[] { save }, menu: true);
            page.SetPlace("", "", true, "Last saved less than a minute ago (quick save)");
            page.LoadPrompt = e => SaveRules.LoadPrompt(SaveRules.PromptName(e), false, false);
            host.StepLayout();
            var menuRow = page.Q<VisualElement>(className: "save-row");
            Assert.That(menuRow, Is.Not.Null);
            host.SendPointerDown(menuRow!, menuRow!.worldBound.center, clickCount: 2);
            Assert.That(loaded, Is.SameAs(save), "double-click in menu with nothing unsaved loads immediately");
            Assert.That(page.Confirming, Is.False);

            // 4. Menu mode with a load refusal still refuses on double-click.
            loaded = null;
            page.SetPlace(SaveRules.LoadReason(8), "", true, "");
            host.StepLayout();
            host.SendPointerDown(menuRow, menuRow.worldBound.center, clickCount: 2);
            Assert.That(loaded, Is.Null, "refused load must not fire on double-click");
            Assert.That(page.Confirming, Is.False);
            Assert.That(page.Status, Does.Contain("Loading is off here"));
        }

        [Test]
        public void RowDoubleClickWithUnsavedProgressOpensPopupUnderCursorAndIgnoresOpeningRelease()
        {
            using var host = new LayoutHost();
            var page = new AnywhereLoadView();
            host.Root.Add(page);

            var save = QuickEntry("q9", "Luca", 9);
            SaveEntry? loaded = null;
            page.Load += e => loaded = e;
            page.Present(new[] { save }, menu: true);
            page.SetPlace("", "", true, "");
            page.LoadPrompt = e => SaveRules.LoadPrompt(SaveRules.PromptName(e), false, true);
            host.LayoutAt(1920, 1080, 1.0f);

            var row = page.Q<VisualElement>(className: "save-row");
            Assert.That(row, Is.Not.Null);
            var pointer = row!.worldBound.center;

            // Double-click down opens the popup with Load centred under the pointer.
            host.SendPointerDown(row, pointer, clickCount: 2);
            Assert.That(page.Confirming, Is.True, "double-click with unsaved progress opens confirm popup");
            Assert.That(loaded, Is.Null);

            var card = page.Q<VisualElement>("save-confirm-card");
            var accept = page.Q<Button>("save-confirm-accept");
            Assert.That(card, Is.Not.Null, "popup card (#save-confirm-card) must exist");
            Assert.That(accept, Is.Not.Null, "popup accept button (#save-confirm-accept) must exist");
            Assert.That(accept!.worldBound.center.x, Is.EqualTo(pointer.x).Within(2f), "Load button centre X sits at pointer");
            Assert.That(accept.worldBound.center.y, Is.EqualTo(pointer.y).Within(2f), "Load button centre Y sits at pointer");

            // Release of the click that opened the popup MUST NOT trigger Load.
            host.SendPointerUp(accept, pointer, clickCount: 2);
            Assert.That(loaded, Is.Null, "release of opening click must not fire Load");
            Assert.That(page.Confirming, Is.True);

            // One more click at the exact same spot loads the save.
            host.SendPointerDown(accept, pointer, clickCount: 1);
            host.SendPointerUp(accept, pointer, clickCount: 1);
            Assert.That(loaded, Is.SameAs(save), "second click in the same spot loads");
            Assert.That(page.Confirming, Is.False);
        }

        [Test]
        public void PopupClampsInsideViewportAtEdges()
        {
            using var host = new LayoutHost();
            var page = new AnywhereLoadView();
            host.Root.Add(page);

            var save = QuickEntry("q5", "Kilika", 5);
            page.Present(new[] { save }, menu: true);
            page.SetPlace("", "", true, "");
            page.LoadPrompt = e => SaveRules.LoadPrompt(SaveRules.PromptName(e), true, true);
            host.LayoutAt(1920, 1080, 1.0f);

            var row = page.Q<VisualElement>(className: "save-row")!;
            var viewport = host.Root.worldBound;

            // Near top-left corner
            host.SendPointerDown(row, new Vector2(4f, 4f), clickCount: 2);
            var card = page.Q<VisualElement>("save-confirm-card");
            Assert.That(card, Is.Not.Null);
            Assert.That(card!.worldBound.xMin, Is.GreaterThanOrEqualTo(viewport.xMin), "clamped left");
            Assert.That(card.worldBound.yMin, Is.GreaterThanOrEqualTo(viewport.yMin), "clamped top");
            Assert.That(card.worldBound.xMax, Is.LessThanOrEqualTo(viewport.xMax), "clamped right");
            Assert.That(card.worldBound.yMax, Is.LessThanOrEqualTo(viewport.yMax), "clamped bottom");
            page.Cancel();
            host.StepLayout();

            // Near bottom-right corner
            host.SendPointerDown(row, new Vector2(viewport.xMax - 4f, viewport.yMax - 4f), clickCount: 2);
            Assert.That(card.worldBound.xMin, Is.GreaterThanOrEqualTo(viewport.xMin), "clamped left at bottom-right");
            Assert.That(card.worldBound.yMin, Is.GreaterThanOrEqualTo(viewport.yMin), "clamped top at bottom-right");
            Assert.That(card.worldBound.xMax, Is.LessThanOrEqualTo(viewport.xMax), "clamped right at bottom-right");
            Assert.That(card.worldBound.yMax, Is.LessThanOrEqualTo(viewport.yMax), "clamped bottom at bottom-right");
        }

        [Test]
        public void PopupNoteMaxWidthSizesToItsTextCappedByWindowAndKeyboardCentersOnList()
        {
            // lane B546 review: the cap was min(heading, buttons), so "Load Q-2?" squeezed a long note onto
            // word-by-word lines. The note now sizes to its own widest run, up to a sane width and the window's room.
            Assert.That(AnywhereLoadView.PopupNoteMaxWidth(500f, 200f, 1920f), Is.EqualTo(380f), "a long note caps at the sane width");
            Assert.That(AnywhereLoadView.PopupNoteMaxWidth(300f, 200f, 1920f), Is.EqualTo(300f), "a shorter note keeps its own width");
            Assert.That(AnywhereLoadView.PopupNoteMaxWidth(500f, 200f, 320f), Is.EqualTo(264f), "a small window: never wider than the card may be there (320 - margins - padding)");
            Assert.That(AnywhereLoadView.PopupNoteMaxWidth(100f, 500f, 400f), Is.EqualTo(344f), "never narrower than the button row, clamped to the window's room");
            Assert.That(AnywhereLoadView.PopupNoteMaxWidth(0f, 200f, 1920f), Is.EqualTo(200f), "no measured note yet: the button row's width");
        }

        [Test]
        public void PopupNoteWiderThanShortHeadingStaysInsideCardAndKeyboardCentersOnList()
        {
            using var host = new LayoutHost();
            var page = new AnywhereLoadView();
            host.Root.Add(page);

            var save = QuickEntry("q2", "Quick save", 2);
            page.Present(new[] { save }, menu: true);
            page.SetPlace("", "", true, "");
            page.LoadPrompt = e => SaveRules.LoadPrompt(SaveRules.PromptName(e), true, true);
            host.LayoutAt(1920, 1080, 1.0f);

            // Keyboard open: centred on the list, default button is Load, Tab toggles.
            page.Submit();
            host.StepLayout(4);

            Assert.That(page.ConfirmHeading, Is.EqualTo("Load Q-2?"));
            Assert.That(page.ConfirmNote, Is.EqualTo("Your current progress is kept as a quick save first."));
            Assert.That(page.Prompt, Is.EqualTo("Load Q-2? Your current progress is kept as a quick save first."));

            var heading = page.Q<Label>("save-confirm-heading")!;
            var note = page.Q<Label>("save-confirm-note")!;
            var buttons = page.Q<VisualElement>("save-confirm-buttons")!;
            var card = page.Q<VisualElement>("save-confirm-card")!;
            var list = page.Q<ListView>()!;

            // lane B546 review: the heading is short ("Load Q-2?") but the note is long; the card sizes to its
            // text. On the old dialog the note was capped at the heading's width and wrapped word by word.
            Assert.That(note.worldBound.width, Is.GreaterThan(heading.worldBound.width),
                $"note width {note.worldBound.width:F1} must exceed the short heading's {heading.worldBound.width:F1}");
            Assert.That(note.worldBound.height, Is.LessThan(60f),
                $"note height {note.worldBound.height:F1} must be a few lines, not one word per line");
            Assert.That(note.worldBound.width, Is.LessThanOrEqualTo(AnywhereLoadView.PopupNoteMaxWidthCap + 2f), "note within the sane width cap");
            Assert.That(card.worldBound.width, Is.GreaterThanOrEqualTo(note.worldBound.width + 38f), "the card contains the note");
            Assert.That(card.worldBound.width, Is.GreaterThanOrEqualTo(buttons.worldBound.width + 38f), "the card contains the button row");
            Assert.That(card.worldBound.xMax, Is.LessThanOrEqualTo(host.Root.worldBound.xMax), "card inside the window");
            Assert.That(card.worldBound.center.x, Is.EqualTo(list.worldBound.center.x).Within(3f), "keyboard popup centred X on list");
            Assert.That(card.worldBound.center.y, Is.EqualTo(list.worldBound.center.y).Within(3f), "keyboard popup centred Y on list");

            Assert.That(page.ConfirmAccepts, Is.True);
            page.ToggleConfirm();
            Assert.That(page.ConfirmAccepts, Is.False, "Tab moves selection from Load to Cancel");
            page.ToggleConfirm();
            Assert.That(page.ConfirmAccepts, Is.True, "Tab moves selection back to Load");
        }

        [Test]
        public void SplitPromptInstantLoadPlacementMathAndSavedPartyMpWork()
        {
            Assert.That(SaveRules.SplitPrompt("Load this save? Unsaved progress will be lost."),
                Is.EqualTo(("Load this save?", "Unsaved progress will be lost.")));
            Assert.That(SaveRules.SplitPrompt("Overwrite this save?"),
                Is.EqualTo(("Overwrite this save?", "")));
            Assert.That(SaveRules.SplitPrompt("Delete Save 2? It is removed from the list."),
                Is.EqualTo(("Delete Save 2?", "It is removed from the list.")));

            Assert.That(SaveRules.InstantDoubleClickLoad(menuMode: false, saving: false, "Load this save? Unsaved progress will be lost."), Is.True);
            Assert.That(SaveRules.InstantDoubleClickLoad(menuMode: false, saving: true, "Overwrite this save?"), Is.False);
            Assert.That(SaveRules.InstantDoubleClickLoad(menuMode: true, saving: false, "Load Q-1? Nothing has changed since your last save."), Is.True);
            Assert.That(SaveRules.InstantDoubleClickLoad(menuMode: true, saving: false, "Load Q-1? Unsaved progress will be lost."), Is.False);
            Assert.That(SaveRules.InstantDoubleClickLoad(menuMode: true, saving: false, "Load Q-1? Your current progress is kept as a quick save first."), Is.False);

            var bounds = new Rect(0, 0, 1280, 720);
            var size = new Vector2(260, 120);
            var btnCenter = new Vector2(190, 92);
            var p = AnywhereLoadView.PlacePopupAtPointer(bounds, size, btnCenter, new Vector2(500, 400), 8f);
            Assert.That(p + btnCenter, Is.EqualTo(new Vector2(500, 400)));
            var topLeft = AnywhereLoadView.PlacePopupAtPointer(bounds, size, btnCenter, new Vector2(10, 10), 8f);
            Assert.That(topLeft.x, Is.EqualTo(8f));
            Assert.That(topLeft.y, Is.EqualTo(8f));
            var bottomRight = AnywhereLoadView.PlacePopupAtPointer(bounds, size, btnCenter, new Vector2(1275, 715), 8f);
            Assert.That(bottomRight.x + size.x, Is.LessThanOrEqualTo(1280f - 8f + 0.01f));
            Assert.That(bottomRight.y + size.y, Is.LessThanOrEqualTo(720f - 8f + 0.01f));

            // SavedPartyMember reads MP and MaxMp alongside HP, MaxHp, and SphereLevels.
            var root = Path.Combine(Path.GetTempPath(), "ffxu-party-mp-" + Guid.NewGuid().ToString("N"));
            try
            {
                var library = new SaveLibrary(root);
                var bytes = new byte[SaveLibrary.SaveSize];
                for (int i = 0; i < 3; ++i) bytes[SaveLibrary.FrontLineOffset + i] = 0xff;
                for (int i = 0; i < 17; ++i) bytes[SaveLibrary.ReserveOffset + i] = 0xff;
                bytes[SaveLibrary.FrontLineOffset] = 0; // Tidus
                const int rec = 0x40 + 0x55cc;
                bytes[rec + 0x2c] = 0x11;                               // Join + Joined
                BitConverter.GetBytes(520u).CopyTo(bytes, rec + 0x1c);  // Hp
                BitConverter.GetBytes(12u).CopyTo(bytes, rec + 0x20);   // Mp
                BitConverter.GetBytes(720u).CopyTo(bytes, rec + 0x24);  // MaxHp
                BitConverter.GetBytes(36u).CopyTo(bytes, rec + 0x28);   // MaxMp
                bytes[rec + 0x3b] = 4;                                  // SphereLevels
                var entry = library.Save(bytes, "{}", null, "Besaid", true);
                var party = library.ReadParty(entry);
                Assert.That(party, Has.Count.EqualTo(1));
                Assert.That(party[0].Hp, Is.EqualTo(520u));
                Assert.That(party[0].MaxHp, Is.EqualTo(720u));
                Assert.That(party[0].Mp, Is.EqualTo(12u));
                Assert.That(party[0].MaxMp, Is.EqualTo(36u));
                Assert.That(party[0].SphereLevels, Is.EqualTo(4));
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }

        [Test]
        public void RapidClicksScrollAndWrongRowNeverDoubleLoadOrLeavePopupOverBusyLoad()
        {
            using var host = new LayoutHost();
            var page = new AnywhereLoadView();
            host.Root.Add(page);

            var save0 = QuickEntry("q0", "Besaid", 20);
            var save1 = QuickEntry("q1", "Kilika", 19);
            var loaded = new List<SaveEntry>();
            page.Load += e => { loaded.Add(e); page.Operation(true, "Loading save…"); };
            page.Present(new[] { save0, save1 }, menu: true);
            page.SetPlace("", "", true, "");
            page.LoadPrompt = e => SaveRules.LoadPrompt(SaveRules.PromptName(e), false, true);
            host.LayoutAt(1920, 1080, 1.0f);

            var rows = page.Query<VisualElement>(className: "save-row").ToList();
            Assert.That(rows.Count, Is.GreaterThanOrEqualTo(2));

            // 1. Clicking Row 0 then Row 1 within double-click window (clickCount == 2 on Row 1) must NOT open popup for Row 1.
            host.SendPointerDown(rows[0], rows[0].worldBound.center, clickCount: 1);
            host.SendPointerUp(rows[0], rows[0].worldBound.center, clickCount: 1);
            host.SendPointerDown(rows[1], rows[1].worldBound.center, clickCount: 2);
            host.SendPointerUp(rows[1], rows[1].worldBound.center, clickCount: 2);
            Assert.That(page.Confirming, Is.False, "cross-row clickCount 2 must not treat single click on row 1 as double-click");
            Assert.That(loaded, Is.Empty);

            // 2. Operation(true) while popup is open closes the popup and Accept() cannot fire while busy.
            page.Submit();
            host.StepLayout();
            Assert.That(page.Confirming, Is.True);
            page.Operation(true, "Loading save…");
            Assert.That(page.Confirming, Is.False, "popup must close when an operation starts (never stay over a load in progress)");
            page.Accept();
            Assert.That(loaded, Is.Empty, "Accept while busy must never invoke Load");
            page.Operation(false, "");

            // 3. Double-clicking Row 0 -> clicking Cancel -> fast 3rd click on Row 0 must NOT re-open popup.
            var p0 = rows[0].worldBound.center;
            host.SendPointerDown(rows[0], p0, clickCount: 1);
            host.SendPointerUp(rows[0], p0, clickCount: 1);
            host.SendPointerDown(rows[0], p0, clickCount: 2);
            host.SendPointerUp(rows[0], p0, clickCount: 2);
            Assert.That(page.Confirming, Is.True);
            var cancel = page.Q<Button>("save-confirm-cancel")!;
            host.SendPointerDown(cancel, cancel.worldBound.center, clickCount: 1);
            host.SendPointerUp(cancel, cancel.worldBound.center, clickCount: 1);
            Assert.That(page.Confirming, Is.False);
            host.SendPointerDown(rows[0], p0, clickCount: 3);
            host.SendPointerUp(rows[0], p0, clickCount: 3);
            Assert.That(page.Confirming, Is.False, "single click after Cancel (clickCount 3) must not re-open popup");

            // 4. Two double-clicks in the same spot (4 fast clicks): opens popup on click 2, loads ONCE on click 3, ignores click 4.
            host.SendPointerDown(rows[0], p0, clickCount: 1);
            host.SendPointerUp(rows[0], p0, clickCount: 1);
            host.SendPointerDown(rows[0], p0, clickCount: 2);
            host.SendPointerUp(rows[0], p0, clickCount: 2);
            Assert.That(page.Confirming, Is.True);
            var accept = page.Q<Button>("save-confirm-accept")!;
            host.SendPointerDown(accept, p0, clickCount: 3);
            host.SendPointerUp(accept, p0, clickCount: 3);
            host.SendPointerDown(rows[0], p0, clickCount: 4);
            host.SendPointerUp(rows[0], p0, clickCount: 4);
            Assert.That(loaded, Has.Count.EqualTo(1), "two double-clicks must load exactly once");
            Assert.That(loaded[0], Is.SameAs(save0));
            Assert.That(page.Confirming, Is.False);

            // 5. Clicking Row 0, scrolling the list with the wheel, then clicking again must NOT open popup or confirm.
            page.Operation(false, "");
            var list = page.Q<ListView>()!;
            host.SendPointerDown(rows[0], p0, clickCount: 1);
            host.SendPointerUp(rows[0], p0, clickCount: 1);
            host.SendWheel(list, list.worldBound.center, new Vector2(0f, 3f));
            host.SendPointerDown(rows[0], p0, clickCount: 2);
            host.SendPointerUp(rows[0], p0, clickCount: 2);
            Assert.That(page.Confirming, Is.False, "click landing while list is scrolling must not confirm or open popup");
            Assert.That(loaded, Has.Count.EqualTo(1));
        }

        [Test]
        public void NonMenuPopupFocusesDefaultButtonReturnsFocusOnCancelAndTabActsOnce()
        {
            using var host = new LayoutHost();
            var page = new AnywhereLoadView();
            host.Root.Add(page);
            var save0 = QuickEntry("q0", "Besaid", 10);
            var save1 = QuickEntry("q1", "Kilika", 9);
            page.Present(new[] { save0, save1 }, menu: false);
            host.LayoutAt(1920, 1080, 1.0f);

            var list = page.Q<ListView>()!;
            var accept = page.Q<Button>("save-confirm-accept")!;
            var cancel = page.Q<Button>("save-confirm-cancel")!;
            list.selectedIndex = 1;
            host.StepLayout();

            // Open Load popup in non-menu mode (Title Load): default button (Load) must receive focus once visible.
            page.Submit();
            host.StepLayout(4);
            Assert.That(page.Confirming, Is.True);
            Assert.That(page.panel.focusController.focusedElement, Is.SameAs(accept),
                "non-menu popup must focus its default button (Load) once visible so Enter/pad A confirm it");

            // One Tab press via owner (Ui.cs) plus UI Toolkit's KeyDownEvent(Tab) + NavigationMoveEvent(Next) must toggle ONCE.
            page.ToggleConfirm();
            host.SendKeyDown(accept, KeyCode.Tab);
            host.SendNavMove(accept, NavigationMoveEvent.Direction.Next);
            Assert.That(page.ConfirmAccepts, Is.False, "Tab must toggle once (Load -> Cancel), never double-toggle");
            Assert.That(page.panel.focusController.focusedElement, Is.SameAs(cancel), "focus must sit on Cancel after Tab");

            // Esc cancels only the popup and returns focus to the list with the selected row intact.
            page.GoBack();
            host.StepLayout();
            Assert.That(page.Confirming, Is.False);
            Assert.That(page.panel.focusController.focusedElement, Is.SameAs(list), "focus must return to the list after Cancel");
            Assert.That(list.selectedIndex, Is.EqualTo(1), "selected row must stay intact after Cancel");
        }

        [Test]
        public void RenamedSaveLabelNeverTricksInstantDoubleClickAndSplitPromptKeepsQuestions()
        {
            Assert.That(SaveRules.SplitPrompt("Load “Where? Here”? Unsaved progress will be lost."),
                Is.EqualTo(("Load “Where? Here”?", "Unsaved progress will be lost.")));
            Assert.That(SaveRules.InstantDoubleClickLoad(menuMode: true, saving: false,
                    "Load “No unsaved progress”? Unsaved progress will be lost."),
                Is.False, "a save named 'No unsaved progress' must never skip the popup when progress is unsaved");
            Assert.That(SaveRules.InstantDoubleClickLoad(menuMode: true, saving: false,
                    "Load “Nothing has changed since your last save.”? Leaves this battle; progress since your last save is lost."),
                Is.False, "a save named after NoChangesNote must never skip the popup in battle");
            Assert.That(SaveRules.InstantDoubleClickLoad(menuMode: true, saving: false,
                    "Load “Wait? no unsaved progress”? Unsaved progress will be lost."),
                Is.False, "a save name containing '? no unsaved progress' must never skip the popup");
            Assert.That(SaveRules.InstantDoubleClickLoad(menuMode: true, saving: false,
                    "Load “Where? Here”? Nothing has changed since your last save."),
                Is.True, "genuinely unchanged state still instant-loads on double-click");
            Assert.That(SaveRules.InstantDoubleClickLoad(menuMode: false, saving: false,
                    "Load this save? Unsaved progress will be lost."),
                Is.True, "title screen double-click still loads at once");
        }

        private static SavedPartyMember MakePartyMember(int id, uint hp, uint maxHp, uint mp, uint maxMp, byte slv, bool frontLine = true)
        {
            var bytes = new byte[SaveLibrary.SaveSize];
            int rec = 0x40 + 0x55cc + id * 0x94;
            BitConverter.GetBytes(hp).CopyTo(bytes, rec + 0x1c);
            BitConverter.GetBytes(mp).CopyTo(bytes, rec + 0x20);
            BitConverter.GetBytes(maxHp).CopyTo(bytes, rec + 0x24);
            BitConverter.GetBytes(maxMp).CopyTo(bytes, rec + 0x28);
            bytes[rec + 0x3b] = slv;
            using var reader = new BinaryReader(new MemoryStream(bytes, writable: false));
            return new SavedPartyMember(id, 0, reader, frontLine);
        }

        /// <summary>Lane B420: the whole party of a late save, front line (Tidus, Wakka, Rikku), then the reserve.</summary>
        private static List<SavedPartyMember> SevenMembers() => new()
        {
            MakePartyMember(0, 4210, 5200, 30, 60, 42),
            MakePartyMember(4, 3800, 4500, 20, 40, 40),
            MakePartyMember(6, 3200, 4000, 50, 80, 38),
            MakePartyMember(3, 3900, 4600, 25, 50, 41, frontLine: false),
            MakePartyMember(1, 3000, 3600, 80, 120, 39, frontLine: false),
            MakePartyMember(5, 3100, 3700, 90, 140, 40, frontLine: false),
            MakePartyMember(2, 5000, 6000, 35, 70, 45, frontLine: false),
        };

        [Test]
        public void PartyTableSeparatesTheFrontLineFromTheReserve()
        {
            using var host = new LayoutHost();
            var page = new AnywhereLoadView();
            host.Root.Add(page);
            page.Present(new[] { QuickEntry("q1", "Gagazet - Mountain Cave", 638) }, menu: true);
            page.SetPlace("", "", true, "");
            host.LayoutAt(1920, 1080, 1.0f);
            var populate = typeof(AnywhereLoadView).GetMethod("PopulatePartyTable", Any)!;
            populate.Invoke(page, new object[] { SevenMembers() });
            host.StepLayout(4);

            var table = page.Q<VisualElement>("save-party-table")!;
            Assert.That(table.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            var rows = ShownRows(table);
            Assert.That(rows.Count, Is.EqualTo(8), "header + 7 party rows");
            Assert.That(page.PartyNamesForTest, Is.EqualTo(new[]
            {
                "Party member 1", "Party member 5", "Party member 7", "Party member 4", "Party member 2", "Party member 6", "Party member 3",
            }), "front line, then the reserve, as the reader lists them");

            // the divider: a thin rule between the third row and the fourth, not a row of its own
            var divider = table.Q<VisualElement>(className: "save-party-divider");
            Assert.That(divider, Is.Not.Null, "the table has a divider under the front line");
            Assert.That(divider!.ClassListContains("save-party-row"), Is.False, "the divider is not a party row");
            Assert.That(divider.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(divider.worldBound.yMin, Is.GreaterThanOrEqualTo(rows[3].worldBound.yMax - 0.5f), "after the last front-line row");
            Assert.That(divider.worldBound.yMax, Is.LessThanOrEqualTo(rows[4].worldBound.yMin + 0.5f), "before the first reserve row");
            Assert.That(divider.worldBound.height, Is.InRange(3f, 12f), "thin");
            Assert.That(divider.worldBound.xMin, Is.GreaterThanOrEqualTo(rows[3].worldBound.xMin - 0.5f));
            Assert.That(divider.worldBound.xMax, Is.LessThanOrEqualTo(rows[3].worldBound.xMax + 0.5f));
            // every reserve row keeps the columns of the head
            var head = rows[0];
            foreach (var r in rows.Skip(4))
            {
                Assert.That(r.Q<Label>(className: "save-party-name")!.worldBound.x, Is.EqualTo(head.Q<Label>(className: "save-party-name")!.worldBound.x).Within(1f));
                Assert.That(r.Q<Label>(className: "save-party-slv")!.worldBound.xMax, Is.EqualTo(head.Q<Label>(className: "save-party-slv")!.worldBound.xMax).Within(1f));
                Assert.That(r.Q<Label>(className: "save-party-hp")!.worldBound.xMax, Is.EqualTo(head.Q<Label>(className: "save-party-hp")!.worldBound.xMax).Within(1f));
                Assert.That(r.Q<Label>(className: "save-party-mp")!.worldBound.xMax, Is.EqualTo(head.Q<Label>(className: "save-party-mp")!.worldBound.xMax).Within(1f));
            }

            // one in the front line, one in the reserve: the rule moves under the first row
            populate.Invoke(page, new object[] { new List<SavedPartyMember>
            {
                SevenMembers()[1], SevenMembers()[5],
            } });
            host.StepLayout(4);
            rows = ShownRows(table);
            Assert.That(rows.Count, Is.EqualTo(3), "header + 2 rows");
            Assert.That(divider.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(divider.worldBound.yMin, Is.GreaterThanOrEqualTo(rows[1].worldBound.yMax - 0.5f));
            Assert.That(divider.worldBound.yMax, Is.LessThanOrEqualTo(rows[2].worldBound.yMin + 0.5f));

            // a front line of three only, or a party of one: nothing to separate
            foreach (var whole in new[] { new[] { 0, 1, 2 }, new[] { 0 } })
            {
                populate.Invoke(page, new object[] { whole.Select(id => SevenMembers()[id]).ToList() });
                host.StepLayout(4);
                rows = ShownRows(table);
                Assert.That(rows.Count, Is.EqualTo(whole.Length + 1));
                Assert.That(divider.style.display.value, Is.EqualTo(DisplayStyle.None), $"{whole.Length} front-line members: no divider");
            }

            // an empty table hides everything, and the next party shows its rule again
            populate.Invoke(page, new object[] { new List<SavedPartyMember>() });
            host.StepLayout(2);
            Assert.That(table.style.display.value, Is.EqualTo(DisplayStyle.None));
            populate.Invoke(page, new object[] { SevenMembers() });
            host.StepLayout(4);
            rows = ShownRows(table);
            Assert.That(rows.Count, Is.EqualTo(8));
            Assert.That(divider.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(divider.worldBound.yMin, Is.GreaterThanOrEqualTo(rows[3].worldBound.yMax - 0.5f));
            Assert.That(divider.worldBound.yMax, Is.LessThanOrEqualTo(rows[4].worldBound.yMin + 0.5f));
        }

        /// <summary>Lane B420 diagnostics: the details pane's layout chain from the scroll view down to the table, each
        /// element's size and the flex properties that hand height down to the picture.</summary>
        private static IEnumerable<string> Chain(ScrollView details, VisualElement intro, VisualElement text)
        {
            var elements = new List<VisualElement> { details, details.contentViewport };
            if (details.contentContainer.parent is { } above) elements.Add(above);
            elements.Add(details.contentContainer);
            foreach (var element in elements.Concat(details.contentContainer.Children()).Concat(new[] { intro, text }))
            {
                if (element.resolvedStyle.display == DisplayStyle.None) continue;
                var r = element.resolvedStyle;
                string tag = string.IsNullOrEmpty(element.name) ? element.GetClasses().FirstOrDefault() ?? "?" : element.name;
                yield return $"{tag} {element.layout.width:F0}x{element.layout.height:F0}"
                    + $" dir {r.flexDirection} grow {r.flexGrow} shrink {r.flexShrink} basis {r.flexBasis}"
                    + $" alignSelf {r.alignSelf} alignItems {r.alignItems} h {r.height} minH {r.minHeight} maxH {r.maxHeight}"
                    + $" marginB {r.marginBottom} padT {r.paddingTop} padB {r.paddingBottom}";
            }
        }

        /// <summary>The party rows on screen (the header first): the rest of the recycled rows are hidden.</summary>
        private static List<VisualElement> ShownRows(VisualElement table) => table.Query<VisualElement>(className: "save-party-row")
            .ToList().FindAll(row => row.style.display.value != DisplayStyle.None);

        [TestCase(1920, 1080, 0.85f, false)]
        [TestCase(1920, 1080, 1.5f, false)]
        [TestCase(1920, 1080, 0.85f, true)]
        [TestCase(1920, 1080, 1.5f, true)]
        public void SevenPartyRowsFitAtWidescreenScales(int width, int height, float uiScale, bool standaloneSave)
        {
            var picture = new Texture2D(320, 180);
            try
            {
                using var host = new LayoutHost();
                var page = new AnywhereLoadView();
                host.Root.Add(page);
                // a 16:9 picture on the save: the Esc menu's Saves page (the tallest bar above the list), or the save
                // sphere's Save screen on its own (no menu bar: where the owner saw three of seven)
                page.Present(new[] { QuickEntry("q1", "Gagazet - Mountain Cave", 638) }, _ => picture, menu: !standaloneSave,
                    saving: standaloneSave);
                page.SetPlace("", "", true, "Last saved 3 min ago (quick save)");
                host.LayoutAt(width, height, uiScale);
                if (standaloneSave)
                {
                    // The Save screen opens on its "New save" row (an empty details pane): select the save under it, as a
                    // player does, so the details of a save that would be overwritten are what is measured.
                    var list = (ListView)typeof(AnywhereLoadView).GetField("_list", Any)!.GetValue(page)!;
                    Assert.That(list.itemsSource!.Count, Is.EqualTo(2), "the New save row and the save");
                    list.selectedIndex = 1;
                    host.StepLayout(4);
                }
                var populate = typeof(AnywhereLoadView).GetMethod("PopulatePartyTable", Any)!;

                var details = page.Q<ScrollView>(className: "save-details")!;
                var frame = page.Q<VisualElement>("save-picture-frame")!;
                var table = page.Q<VisualElement>("save-party-table")!;
                var intro = page.Q<VisualElement>("save-detail-intro")!;
                var textBlock = page.Q<VisualElement>("save-detail-text")!;

                populate.Invoke(page, new object[] { SevenMembers() });
                host.StepLayout(4);
                var viewport = details.contentViewport.worldBound;
                float pane = details.contentViewport.layout.height;
                bool compact = details.ClassListContains("save-details-compact");
                string Sizes() => $"picture {frame.layout.width:F0}x{frame.layout.height:F0}px, intro {intro.layout.width:F0}x{intro.layout.height:F0}px, "
                    + $"table {table.layout.height:F0}px, details pane {pane:F0}px, compact {compact}, {(standaloneSave ? "the save sphere's Save screen" : "the Esc menu's Saves page")}, at {width}x{height} {uiScale:P0}; page rows "
                    + string.Join(", ", page.Q("save-screen")!.Children().Select(e => $"{e.name} {e.layout.height:F0}")) + "; chain " + string.Join(" | ", Chain(details, intro, textBlock));
                void Whole()
                {
                    string sizes = Sizes();
                    Assert.That(frame.style.display.value, Is.EqualTo(DisplayStyle.Flex), "the save's picture is shown: " + sizes);
                    Assert.That(frame.layout.width / frame.layout.height, Is.EqualTo(16f / 9f).Within(0.02f), "the picture keeps its aspect: " + sizes);
                    Assert.That(table.worldBound.yMax, Is.LessThanOrEqualTo(viewport.yMax + 0.5f), "the seventh row ends inside the details pane: " + sizes);
                    Assert.That(details.contentContainer.layout.height, Is.LessThanOrEqualTo(pane + 0.5f), "nothing to scroll: " + sizes);
                    Assert.That(page.PanelBounds.height, Is.GreaterThan(300f), sizes);
                }
                Assert.That(ShownRows(table), Has.Count.EqualTo(8));
                if (compact)
                {
                    // a short pane: the picture beside the head, at its floor height; the whole table under them
                    Assert.That(frame.layout.height, Is.EqualTo(84f).Within(0.5f), Sizes());
                    Assert.That(frame.worldBound.yMin, Is.EqualTo(intro.worldBound.yMin).Within(1f), "beside the head, from the top: " + Sizes());
                    Assert.That(frame.worldBound.xMax, Is.EqualTo(intro.worldBound.xMax).Within(1f), "at the pane's right edge: " + Sizes());
                    Assert.That(textBlock.worldBound.xMax, Is.LessThanOrEqualTo(frame.worldBound.xMin), "the head keeps clear of the picture: " + Sizes());
                }
                else
                {
                    // a roomy pane: the picture over the details, as tall as the seven rows leave it
                    Assert.That(frame.layout.height, Is.GreaterThanOrEqualTo(120f), "the picture stays worth looking at: " + Sizes());
                    Assert.That(frame.layout.height, Is.LessThanOrEqualTo(200.5f), Sizes());
                    Assert.That(frame.worldBound.yMax, Is.LessThanOrEqualTo(textBlock.worldBound.yMin + 0.5f), "over the head: " + Sizes());
                }
                Whole();

                // fewer members: the picture grows into the room the table leaves, to its cap (at its floor beside the head)
                foreach (int count in new[] { 5, 3 })
                {
                    populate.Invoke(page, new object[] { SevenMembers().GetRange(0, count) });
                    host.StepLayout(4);
                    Assert.That(ShownRows(table), Has.Count.EqualTo(count + 1));
                    float room = pane - table.layout.height - textBlock.layout.height - 8f;   // the frame's margin
                    float full = compact ? 84f : Mathf.Min(200f, room);
                    Assert.That(frame.layout.height, Is.EqualTo(full).Within(0.5f), $"{count} members: the picture takes the room the table leaves: " + Sizes());
                    Whole();
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(picture); }
        }

        [TestCase(1024, 768, 0.85f, false, false)]   // 4:3, 85%, Esc menu
        [TestCase(1024, 768, 1.50f, false, false)]   // 4:3, 150%, Esc menu
        [TestCase(1440, 1080, 1.00f, true, false)]   // 4:3, 100%, standalone Load
        [TestCase(1440, 1080, 1.50f, true, true)]    // 4:3, 150%, standalone Save
        [TestCase(1920, 1080, 1.00f, false, false)]  // 16:9, 100%, Esc menu
        [TestCase(1920, 1080, 1.25f, false, false)]  // 16:9, 125%, Esc menu
        [TestCase(1920, 1080, 1.50f, true, false)]   // 16:9, 150%, standalone Load
        [TestCase(2560, 1080, 0.85f, false, false)]  // 21:9, 85%, Esc menu
        [TestCase(2560, 1080, 1.50f, false, false)]  // 21:9, 150%, Esc menu (compact with 21:9 picture)
        [TestCase(2560, 1080, 1.50f, true, true)]    // 21:9, 150%, standalone Save (compact with 21:9 picture)
        public void SevenPartyRowsFitAcrossAspectsScalesAndScreens(int width, int height, float uiScale, bool standalone, bool saving)
        {
            // Match the picture's aspect to the screen (so 21:9 exercises wide thumbnails in compact mode).
            var picture = new Texture2D(width / 4, height / 4);
            try
            {
                using var host = new LayoutHost();
                var page = new AnywhereLoadView();
                host.Root.Add(page);
                var headerBytes = new byte[0x40];
                BitConverter.GetBytes(102u * 3600u + 34u * 60u + 56u).CopyTo(headerBytes, 0x10); // 102:34:56
                BitConverter.GetBytes(9999999u).CopyTo(headerBytes, 0x14);                        // 9,999,999 Gil
                var entry = QuickEntry("q638", "Gagazet - Mountain Cave", 638);
                entry.Header = new SaveHeader(headerBytes);
                page.Present(new[] { entry }, _ => picture, menu: !standalone, saving: saving);
                page.SetPlace("", "", true, "Last saved 3 min ago (quick save)");
                host.LayoutAt(width, height, uiScale);
                if (saving)
                {
                    var list = (ListView)typeof(AnywhereLoadView).GetField("_list", Any)!.GetValue(page)!;
                    list.selectedIndex = 1;
                    host.StepLayout(4);
                }
                var populate = typeof(AnywhereLoadView).GetMethod("PopulatePartyTable", Any)!;
                populate.Invoke(page, new object[] { SevenMembers() });
                host.StepLayout(4);

                var details = page.Q<ScrollView>(className: "save-details")!;
                var frame = page.Q<VisualElement>("save-picture-frame")!;
                var table = page.Q<VisualElement>("save-party-table")!;
                var intro = page.Q<VisualElement>("save-detail-intro")!;
                var textBlock = page.Q<VisualElement>("save-detail-text")!;
                var metaRow = page.Q<VisualElement>(className: "save-meta-row")!;
                var viewport = details.contentViewport.worldBound;
                float expectedAspect = (float)picture.width / picture.height;

                Assert.That(ShownRows(table), Has.Count.EqualTo(8), "header + 7 rows");
                Assert.That(frame.style.display.value, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(frame.layout.width / frame.layout.height, Is.EqualTo(expectedAspect).Within(0.03f), "picture keeps its aspect");
                Assert.That(table.worldBound.yMax, Is.LessThanOrEqualTo(viewport.yMax + 0.5f),
                    $"7 rows fit at {width}x{height} {uiScale:P0} standalone={standalone} saving={saving}: table yMax {table.worldBound.yMax:F1} vs pane {viewport.yMax:F1}");
                Assert.That(metaRow.worldBound.xMax, Is.LessThanOrEqualTo(textBlock.worldBound.xMax + 0.5f),
                    $"Play time / Gil stay inside text block at {width}x{height} {uiScale:P0}");
                if (details.ClassListContains("save-details-compact"))
                {
                    Assert.That(textBlock.worldBound.xMax, Is.LessThanOrEqualTo(frame.worldBound.xMin + 0.5f),
                        "text keeps clear of wide thumbnail in compact mode");
                    Assert.That(frame.worldBound.xMax, Is.LessThanOrEqualTo(intro.worldBound.xMax + 1f));
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(picture); }
        }

        [Test]
        public void MenuModeConfirmTrustsTheHighlightNotStaleFocus()
        {
            var accept = new Button { name = "accept" };
            var cancel = new Button { name = "cancel" };
            var list = new Button { name = "list" };
            Assert.That(AnywhereLoadView.ConfirmChoice(true, menu: true, list, accept, cancel), Is.True,
                "a leftover list focus must not cancel a highlighted Load");
            Assert.That(AnywhereLoadView.ConfirmChoice(false, menu: true, accept, accept, cancel), Is.False,
                "menu mode ignores a focused Accept when Cancel is highlighted");
            Assert.That(AnywhereLoadView.ConfirmChoice(true, menu: false, cancel, accept, cancel), Is.False,
                "outside the menu, focus on Cancel is the choice");
            Assert.That(AnywhereLoadView.ConfirmChoice(false, menu: false, accept, accept, cancel), Is.True);
            Assert.That(AnywhereLoadView.ConfirmChoice(true, menu: false, list, accept, cancel), Is.True,
                "focus elsewhere keeps the highlight");

            using var host = new LayoutHost();
            var page = new AnywhereLoadView();
            host.Root.Add(page);
            page.Present(new[] { QuickEntry() }, menu: true);
            page.SetPlace("", "", true, "");
            host.LayoutAt(1280, 720, 1f);
            SaveEntry? loaded = null;
            page.Load += entry => loaded = entry;
            page.Submit();
            host.StepLayout();
            Assert.That(page.Confirming, Is.True);
            Assert.That(page.ConfirmAccepts, Is.True);

            var cancelBtn = page.Q<Button>("save-confirm-cancel");
            Assert.That(cancelBtn, Is.Not.Null);
            cancelBtn!.focusable = true;
            cancelBtn.Focus();
            page.Submit();
            Assert.That(loaded, Is.Not.Null, "pad Confirm follows the highlighted Load, not a focused Cancel");
        }

        [Test]
        public void DetailsPanelDoesNotAllocatePerFrameAndReadsPartyOncePerSelection()
        {
            // 1. Steady-state per-frame SetPlace ticks with 7 party rows allocate zero managed bytes.
            using var host = new LayoutHost();
            var page = new AnywhereLoadView();
            host.Root.Add(page);
            var save = QuickEntry("q1", "Gagazet", 1);
            page.Present(new[] { save }, menu: true);
            page.SetPlace("", "", true, "Last saved 1 min ago (quick save)");
            host.LayoutAt(1920, 1080, 1.5f);
            var populate = typeof(AnywhereLoadView).GetMethod("PopulatePartyTable", Any)!;
            populate.Invoke(page, new object[] { SevenMembers() });
            host.StepLayout(4);

            if (AllocCounter.Available)
            {
                page.SetPlace("", "", true, "Last saved 1 min ago (quick save)");
                long bytes = Allocations.LeastBytes(() =>
                {
                    long before = AllocCounter.TotalBytes();
                    for (int i = 0; i < 60; i++)
                        page.SetPlace("", "", true, "Last saved 1 min ago (quick save)");
                    return AllocCounter.Since(before);
                });
                Assert.That(bytes, Is.EqualTo(0), "steady-state per-frame SetPlace ticks must allocate 0 bytes");
            }

            // 2. Reading happens strictly once per selected save, never re-reading on repeated UpdateActions/SetPlace.
            var root = Path.Combine(Path.GetTempPath(), "ffxu-read-once-" + Guid.NewGuid().ToString("N"));
            try
            {
                var library = new SaveLibrary(root);
                var data = new byte[SaveLibrary.SaveSize];
                for (int i = 0; i < 3; i++) data[SaveLibrary.FrontLineOffset + i] = 0xff;
                for (int i = 0; i < 17; i++) data[SaveLibrary.ReserveOffset + i] = 0xff;
                data[SaveLibrary.FrontLineOffset] = 0;
                data[0x40 + 0x55cc + 0x2c] = 0x11;
                var entryA = library.Save(data, "{}", null, "Save A", true);
                var entryB = library.Save(data, "{}", null, "Save B", true);

                page.Present(new[] { entryA, entryB }, menu: true);
                typeof(AnywhereLoadView).GetField("_library", Any)!.SetValue(page, library);
                var showDetails = typeof(AnywhereLoadView).GetMethod("ShowDetails", Any)!;
                var updateActions = typeof(AnywhereLoadView).GetMethod("UpdateActions", Any)!;
                // Reset _shown so the first selection triggers ReadParty.
                typeof(AnywhereLoadView).GetField("_shown", Any)!.SetValue(page, null);

                Assert.That(page.PartyReadCountForTest, Is.EqualTo(0));
                showDetails.Invoke(page, new object?[] { entryA });
                Assert.That(page.PartyReadCountForTest, Is.EqualTo(1), "selecting save A reads its party once");

                // Repeated calls for the same selected save must not re-read.
                for (int i = 0; i < 10; i++)
                {
                    showDetails.Invoke(page, new object?[] { entryA });
                    updateActions.Invoke(page, null);
                }
                Assert.That(page.PartyReadCountForTest, Is.EqualTo(1), "repeated updates for the same save must not re-read");

                // Selecting save B reads once for save B.
                showDetails.Invoke(page, new object?[] { entryB });
                Assert.That(page.PartyReadCountForTest, Is.EqualTo(2), "selecting save B reads once for save B");
                page.Hide(); // bump generation so background tasks exit cleanly
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }

        [TestCase(1920, 1080, 1.0f)]
        [TestCase(2560, 1080, 1.0f)]
        [TestCase(1024, 768, 1.0f)]
        [TestCase(1280, 600, 1.0f)]
        [TestCase(1920, 1080, 2.0f)]
        public void PartyTableAlignsFourMembersLongNamesHidesMissingMpAndFitsAllLayouts(int width, int height, float uiScale)
        {
            using var host = new LayoutHost();
            var page = new AnywhereLoadView();
            host.Root.Add(page);

            // Empty and damaged detail cards stay mutually exclusive and clean.
            page.Present(Array.Empty<SaveEntry>(), menu: true);
            host.LayoutAt(width, height, uiScale);
            Assert.That(page.Q<VisualElement>("save-detail-empty")!.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(page.Q<VisualElement>("save-detail-content")!.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(page.Q<VisualElement>("save-detail-damaged")!.style.display.value, Is.EqualTo(DisplayStyle.None));

            page.Present(new[] { DamagedEntry() }, menu: true);
            host.StepLayout();
            Assert.That(page.Q<VisualElement>("save-detail-damaged")!.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(page.Q<VisualElement>("save-detail-content")!.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(page.Q<VisualElement>("save-detail-empty")!.style.display.value, Is.EqualTo(DisplayStyle.None));

            // 4 members with long names and high HP/MP: every column aligns with header and never overlaps.
            page.Present(new[] { QuickEntry("q1", "Besaid", 1) }, menu: true);
            page.SetPlace("", "", true, "");
            var longNames = new[]
            {
                "Tidus of Zanarkand Dream",
                "Wakka the Besaid Aurochs",
                "Yuna High Summoner Braska",
                "Lulu Black Mage of Spira",
            };
            typeof(AnywhereLoadView).GetField("_decode", Any)!.SetValue(page,
                new Func<SavedPartyMember, string>(m => longNames[m.Id % longNames.Length]));
            var populate = typeof(AnywhereLoadView).GetMethod("PopulatePartyTable", Any)!;
            var four = new List<SavedPartyMember>
            {
                MakePartyMember(0, 99999, 99999, 9999, 9999, 99),
                MakePartyMember(1, 0, 9999, 0, 12, 14),
                MakePartyMember(2, 4210, 5200, 0, 0, 7),
                MakePartyMember(3, 1850, 1850, 320, 420, 3),
            };
            populate.Invoke(page, new object[] { four });
            host.StepLayout(4);

            var table = page.Q<VisualElement>("save-party-table")!;
            Assert.That(table.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            var rows = table.Query<VisualElement>(className: "save-party-row").ToList();
            Assert.That(rows.Count, Is.EqualTo(5), "header + 4 party rows");
            var head = rows[0];
            var hName = head.Q<Label>(className: "save-party-name")!;
            var hSlv = head.Q<Label>(className: "save-party-slv")!;
            var hHp = head.Q<Label>(className: "save-party-hp")!;
            var hMp = head.Q<Label>(className: "save-party-mp")!;
            Assert.That(hMp.style.display.value, Is.Not.EqualTo(DisplayStyle.None));

            for (int i = 1; i <= 4; i++)
            {
                var rName = rows[i].Q<Label>(className: "save-party-name")!;
                var rSlv = rows[i].Q<Label>(className: "save-party-slv")!;
                var rHp = rows[i].Q<Label>(className: "save-party-hp")!;
                var rMp = rows[i].Q<Label>(className: "save-party-mp")!;
                Assert.That(rName.worldBound.x, Is.EqualTo(hName.worldBound.x).Within(1f), $"row {i} Name x");
                Assert.That(rSlv.worldBound.x, Is.EqualTo(hSlv.worldBound.x).Within(1f), $"row {i} S.Lv x");
                Assert.That(rHp.worldBound.x, Is.EqualTo(hHp.worldBound.x).Within(1f), $"row {i} HP x");
                Assert.That(rMp.worldBound.x, Is.EqualTo(hMp.worldBound.x).Within(1f), $"row {i} MP x");
                Assert.That(rName.worldBound.xMax, Is.LessThanOrEqualTo(rSlv.worldBound.xMin + 0.5f), $"row {i} Name/S.Lv overlap");
                Assert.That(rSlv.worldBound.xMax, Is.LessThanOrEqualTo(rHp.worldBound.xMin + 0.5f), $"row {i} S.Lv/HP overlap");
                Assert.That(rHp.worldBound.xMax, Is.LessThanOrEqualTo(rMp.worldBound.xMin + 0.5f), $"row {i} HP/MP overlap");
            }
            Assert.That(rows[2].Q<Label>(className: "save-party-mp")!.text, Is.EqualTo("0/12"), "0/12 MP is depleted, not missing");
            Assert.That(rows[3].Q<Label>(className: "save-party-mp")!.text, Is.EqualTo("—"), "0/0 MP renders as em-dash when others have MP");

            // Missing MP for all members: MP column hides cleanly.
            var noMp = new List<SavedPartyMember>
            {
                MakePartyMember(0, 520, 520, 0, 0, 1),
                MakePartyMember(1, 618, 618, 0, 0, 0),
            };
            populate.Invoke(page, new object[] { noMp });
            host.StepLayout();
            Assert.That(hMp.style.display.value, Is.EqualTo(DisplayStyle.None), "MP header hides when save has no MP");
            Assert.That(rows[1].Q<Label>(className: "save-party-mp")!.style.display.value, Is.EqualTo(DisplayStyle.None));

            // Popup stays inside viewport at every tested shape (including 4:3, short window, scale 2).
            var before = page.PanelBounds;
            page.LoadPrompt = e => SaveRules.LoadPrompt(SaveRules.PromptName(e), true, true);
            page.Submit();
            host.StepLayout(4);
            var card = page.Q<VisualElement>("save-confirm-card")!;
            var viewport = host.Root.worldBound;
            Assert.That(page.PanelBounds.height, Is.EqualTo(before.height).Within(0.5f));
            Assert.That(card.worldBound.xMin, Is.GreaterThanOrEqualTo(viewport.xMin));
            Assert.That(card.worldBound.yMin, Is.GreaterThanOrEqualTo(viewport.yMin));
            Assert.That(card.worldBound.xMax, Is.LessThanOrEqualTo(viewport.xMax));
            Assert.That(card.worldBound.yMax, Is.LessThanOrEqualTo(viewport.yMax));
        }
    }
}
