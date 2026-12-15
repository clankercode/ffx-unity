// FFXU (lane B293, menu-lines): real UI Toolkit Yoga layout tests ensuring no Triangle menu header row
// wraps onto a second line at 4:3, 16:9, 21:9, 32:9 (or the owner's wide windows) across Interface scale 30%-200%.
#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using FFXU.Api;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.FieldMenu;
using FFXU.Runtime.UI.Formation;
using FFXU.Runtime.UI.PartyPicker;
using FFXU.Runtime.UI.SphereGrid;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class TriangleHeaderLayoutTests
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly (string Name, int Width, int Height)[] Viewports =
        {
            ("4:3", 1280, 960),
            ("16:9", 1920, 1080),
            ("21:9", 2560, 1080),
            ("32:9", 3840, 1080),
            ("owner-1750", 2690, 1364),
            ("owner-1751", 2711, 1364),
            ("owner-2124", 2820, 1364),
        };

        private static readonly float[] Scales = { 0.30f, 0.50f, 0.80f, 1.00f, 1.30f, 1.62f, 2.00f };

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
            internal readonly VisualElement Safe;

            internal LayoutHost()
            {
                _owner = ScriptableObject.CreateInstance<PanelSettings>();
                var uiAsm = typeof(VisualElement).Assembly;
                var panelType = uiAsm.GetType("UnityEngine.UIElements.Panel");
                Assert.That(panelType, Is.Not.Null, "UnityEngine.UIElements.Panel type should exist");
                var create = panelType!.GetMethod("CreateEditorPanel", Any, null, new[] { typeof(ScriptableObject) }, null);
                Assert.That(create, Is.Not.Null, "Panel.CreateEditorPanel(ScriptableObject) should exist");
                _panel = create!.Invoke(null, new object[] { _owner })!;
                var basePanelType = _panel.GetType();
                var phaseType = uiAsm.GetType("UnityEngine.UIElements.VisualTreeUpdatePhase");
                Assert.That(phaseType, Is.Not.Null, "VisualTreeUpdatePhase enum should exist");
                var updaterField = basePanelType.GetField("m_VisualTreeUpdater", Any);
                Assert.That(updaterField, Is.Not.Null, "Panel.m_VisualTreeUpdater field should exist");
                _updater = updaterField!.GetValue(_panel)!;
                Assert.That(_updater, Is.Not.Null, "Panel.m_VisualTreeUpdater instance should exist");
                _updatePhase = _updater.GetType().GetMethod("UpdateVisualTreePhase", Any, null, new[] { phaseType! }, null)!;
                Assert.That(_updatePhase, Is.Not.Null, "VisualTreeUpdater.UpdateVisualTreePhase(VisualTreeUpdatePhase) should exist");
                _phaseStyles = Enum.Parse(phaseType!, "Styles");
                _phaseLayout = Enum.Parse(phaseType!, "Layout");
                _phaseTransform = Enum.Parse(phaseType!, "TransformClip");
                var dispProp = basePanelType.GetProperty("dispatcher", Any);
                _dispatcher = dispProp?.GetValue(_panel);
                _processEvents = _dispatcher?.GetType().GetMethod("ProcessEventQueue", Any, null, Type.EmptyTypes, null);
                _scaleProp = basePanelType.GetProperty("scale", Any);
                _pixelsPerPointProp = basePanelType.GetProperty("pixelsPerPoint", Any);

                var visualTreeProp = basePanelType.GetProperty("visualTree", Any);
                Assert.That(visualTreeProp, Is.Not.Null, "Panel.visualTree should exist");
                Root = (VisualElement)visualTreeProp!.GetValue(_panel)!;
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

                Safe = SafeArea.Create(Root);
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
                SafeArea.Place(Safe, logicalW, logicalH);

                // Two passes with event-queue flush so GeometryChangedEvent density toggles settle cleanly.
                for (int pass = 0; pass < 2; pass++)
                {
                    _updatePhase.Invoke(_updater, new[] { _phaseStyles });
                    _updatePhase.Invoke(_updater, new[] { _phaseLayout });
                    _updatePhase.Invoke(_updater, new[] { _phaseTransform });
                    if (_dispatcher != null && _processEvents != null)
                        _processEvents.Invoke(_dispatcher, null);
                }
            }

            public void Dispose()
            {
                if (_panel is IDisposable d) d.Dispose();
                if (_font != null) UnityEngine.Object.DestroyImmediate(_font);
                if (_owner != null) UnityEngine.Object.DestroyImmediate(_owner);
            }
        }

        private static void AssertSingleLine(VisualElement container, string label, bool checkRightBound = true)
        {
            Assert.That(container, Is.Not.Null, $"missing container for {label}");
            Rect box = container.worldBound;
            Assert.That(box.width, Is.GreaterThan(10f), $"{label}: container was not laid out (width={box.width})");

            var visible = new List<VisualElement>();
            for (int i = 0; i < container.childCount; i++)
            {
                var c = container[i];
                if (c.resolvedStyle.display == DisplayStyle.None) continue;
                Rect r = c.worldBound;
                if (r.width <= 0.1f && r.height <= 0.1f) continue;
                visible.Add(c);
            }
            Assert.That(visible.Count, Is.GreaterThanOrEqualTo(2), $"{label}: expected >= 2 visible items");

            Rect first = visible[0].worldBound;
            Rect prev = first;
            for (int i = 1; i < visible.Count; i++)
            {
                Rect r = visible[i].worldBound;
                // Wrapping onto a second line pushes child.yMin >= first.yMax (no vertical overlap with row 1)
                // and resets child.xMin back to the left edge behind the preceding sibling.
                Assert.That(r.yMin, Is.LessThan(first.yMax - 1f),
                    $"{label}: child[{i}] '{visible[i].name}' wrapped onto a second line (first={first}, child={r}, container={box})");
                Assert.That(first.yMin, Is.LessThan(r.yMax - 1f),
                    $"{label}: child[{i}] '{visible[i].name}' does not share row band with first item (first={first}, child={r}, container={box})");
                Assert.That(r.xMin, Is.GreaterThanOrEqualTo(prev.xMax - 2f),
                    $"{label}: child[{i}] '{visible[i].name}' wrapped/overlapped horizontally behind child[{i - 1}] (prev={prev}, child={r}, container={box})");
                if (checkRightBound)
                {
                    Assert.That(r.xMax, Is.LessThanOrEqualTo(box.xMax + 1.5f),
                        $"{label}: child[{i}] '{visible[i].name}' overflowed container right edge (child={r}, container={box})");
                }
                prev = r;
            }
        }

        [Test]
        public void SphereGridTopBarStaysOnOneLineAtEveryAspectAndScale()
        {
            using var host = new LayoutHost();
            using var view = new SphereGridView(host.Root);

            var type = typeof(SphereGridView);
            var board = (SphereGridBoard)type.GetField("_board", Any)!.GetValue(view)!;
            board.JoinedMask = 0x7f; // All 7 party members joined.
            for (int c = 0; c < SphereGridBoard.MaxCharacters; c++)
                board.Characters[c].SlvAvail = (byte)(c == 1 ? 11 : 7);

            // Populate snapshot with realistic basic sphere counts and full stats.
            var snap = new Snapshot();
            snap.Save.Valid = true;
            snap.Save.Members.Add(new PartyMember
            {
                MaxHp = 2320,
                MaxMp = 145,
                Stats = new byte[] { 38, 24, 17, 10, 32, 18, 25, 23 },
            });
            int[] basicIds = { 0x2046, 0x2047, 0x2048, 0x2049, 0x204a };
            byte[] basicCounts = { 92, 64, 92, 81, 1 };
            for (int i = 0; i < basicIds.Length; i++)
                snap.Save.Items.Add(new ItemStack { Id = (ushort)basicIds[i], Count = basicCounts[i] });

            type.GetField("_lastSnapshot", Any)!.SetValue(view, snap);
            var sgRoot = host.Root.Q<VisualElement>("sphere-grid");
            Assert.That(sgRoot, Is.Not.Null, "sphere-grid root should exist");
            Ui.Show(sgRoot!, true);
            var renderTop = type.GetMethod("RenderTopBar", Any)!;
            var renderStats = type.GetMethod("RenderStats", Any)!;
            renderTop.Invoke(view, new object[] { 3 }); // Kimahri (longest name) active
            renderStats.Invoke(view, new object[] { snap, 0 });
            var statsEl = host.Root.Q<VisualElement>("sphere-stats");
            Ui.Show(statsEl, true);

            var topBar = host.Root.Q<VisualElement>("sphere-topbar");
            var header = topBar.Q(className: "sg-topbar-header");
            var partyBar = topBar.Q(className: "sg-party-bar");
            var stockBar = topBar.Q(className: "sg-stock-bar");

            foreach (var (vpName, w, h) in Viewports)
            {
                foreach (float scale in Scales)
                {
                    host.LayoutAt(w, h, scale);
                    string tag = $"SphereGrid {vpName} ({w}x{h}) @{Mathf.RoundToInt(scale * 100)}%";
                    AssertSingleLine(header, tag + " header");
                    AssertSingleLine(partyBar, tag + " partyBar");
                    AssertSingleLine(stockBar, tag + " stockBar");
                    AssertSingleLine(statsEl, tag + " stats");
                }
            }
        }

        private static int RunHeaderMatrix(LayoutHost host, (string Name, VisualElement Element)[] containers)
        {
            int checksRun = 0;
            foreach (var (vpName, w, h) in Viewports)
            {
                foreach (float scale in Scales)
                {
                    host.LayoutAt(w, h, scale);
                    string tag = $"{vpName} ({w}x{h}) @{Mathf.RoundToInt(scale * 100)}%";
                    for (int i = 0; i < containers.Length; i++)
                        AssertSingleLine(containers[i].Element, $"{containers[i].Name} {tag}");
                    checksRun++;
                }
            }
            return checksRun;
        }

        [Test]
        public void TriangleMenuPageHeadersStayOnOneLineAtEveryAspectAndScale()
        {
            int expectedMatrix = Viewports.Length * Scales.Length;

            // 1. Items page: title row + 4-tab bar.
            using (var host = new LayoutHost())
            {
                var items = new ItemsPage(host.Safe, null);
                var itemsState = new ItemsState
                {
                    Flags = ItemsState.FlagOpen | ItemsState.FlagInputReady | ItemsState.FlagKeyItemsEnabled,
                    Focus = ItemsFocus.Bar,
                    BarCount = 4,
                    BarCursor = 0,
                    ListTotal = 20,
                };
                itemsState.BarLabels[0] = Encoding.UTF8.GetBytes("Use");
                itemsState.BarLabels[1] = Encoding.UTF8.GetBytes("Sort");
                itemsState.BarLabels[2] = Encoding.UTF8.GetBytes("Sort Equipment");
                itemsState.BarLabels[3] = Encoding.UTF8.GetBytes("Key Items");
                items.RenderStagedForTest(itemsState, null, new FakeItemsText(), classic: false);
                Assert.That(RunHeaderMatrix(host, new[]
                {
                    ("Items titleRow", host.Safe.Q<VisualElement>("items-title-row")),
                    ("Items bar", host.Safe.Q<VisualElement>("items-bar")),
                }), Is.EqualTo(expectedMatrix));
            }

            // 2. Abilities page: header + 5 category tabs.
            using (var host = new LayoutHost())
            {
                var abilities = new AbilitiesPage(host.Safe, null);
                var abState = new AbilitiesState
                {
                    Flags = AbilitiesState.FlagOpen,
                    Chr = 3,
                    Members = 7,
                    PlayerPos = 3,
                    Mp = 145,
                    MaxMp = 200,
                    RowCount = 5,
                    VisibleLines = 6,
                };
                abState.Rows[0] = new AbilitiesRow { Id = 0x3001, Category = AbilitiesState.CategorySkill, Mp = 4, Flags = 3 };
                abState.Rows[1] = new AbilitiesRow { Id = 0x3002, Category = AbilitiesState.CategorySpecial, Mp = 0, Flags = 3 };
                abState.Rows[2] = new AbilitiesRow { Id = 0x3003, Category = AbilitiesState.CategoryWhite, Mp = 4, Flags = 3 };
                abState.Rows[3] = new AbilitiesRow { Id = 0x3004, Category = AbilitiesState.CategoryBlack, Mp = 4, Flags = 3 };
                abState.Rows[4] = new AbilitiesRow { Id = 0x3005, Category = 9, Mp = 0, Flags = 3 };
                abilities.RenderStagedForTest(abState, null, new FakeAbilitiesText(), classic: false);
                Assert.That(RunHeaderMatrix(host, new[]
                {
                    ("Abilities header", host.Safe.Q(className: "abilities-header")),
                    ("Abilities tabs", host.Safe.Q(className: "abilities-tabs")),
                }), Is.EqualTo(expectedMatrix));
            }

            // 3. Equipment page: title + inv badge + L1 + 7 member pills + R1 + Back.
            using (var host = new LayoutHost())
            {
                using var equip = new EquipmentPage(host.Safe, null);
                var eqState = new EquipmentState
                {
                    Flags = EquipmentState.FlagOpen | EquipmentState.FlagInputReady,
                    CurrentPlayer = 3,
                    PlayerPos = 3,
                    PlayerCount = 7,
                    EquipUsed = 178,
                    WeaponCount = 90,
                    ArmourCount = 88,
                };
                for (int i = 0; i < 7; i++) eqState.Players[i] = (byte)i;
                equip.RenderStagedForTest(eqState, new FakeEquipText(), classic: false);
                Assert.That(RunHeaderMatrix(host, new[]
                {
                    ("Equipment header", host.Safe.Q<VisualElement>("equip-header")),
                    ("Equipment strip", host.Safe.Q<VisualElement>("equip-member-strip")),
                }), Is.EqualTo(expectedMatrix));
            }

            // 4. Overdrive page: title row + gauge row + tab bar.
            using (var host = new LayoutHost())
            {
                var od = new OverdrivePage(host.Safe, null);
                var odState = new OverdriveMenuState
                {
                    Flags = OverdriveMenuState.FlagOpen | OverdriveMenuState.FlagInputReady,
                    Focus = OverdriveFocus.ModesList,
                    ChrId = 3,
                    BarCursor = 1,
                    ModeCount = 17,
                    LearnedModeCount = 3,
                    LimitCharge = 55,
                    LimitChargeMax = 100,
                    CategoryName = Encoding.UTF8.GetBytes("Ronso Rage"),
                };
                odState.BarLabels[0] = Encoding.UTF8.GetBytes("View");
                odState.BarLabels[1] = Encoding.UTF8.GetBytes("Set Mode");
                od.RenderStagedForTest(odState, null, new FakeSoText(), classic: false);
                var odHeader = host.Safe.Q<VisualElement>("overdrive-header");
                Assert.That(RunHeaderMatrix(host, new[]
                {
                    ("Overdrive titleRow", odHeader.Q(className: "so-title-row")),
                    ("Overdrive gaugeRow", odHeader.Q(className: "so-od-gauge-row")),
                    ("Overdrive tabs", host.Safe.Q<VisualElement>("overdrive-tabs")),
                }), Is.EqualTo(expectedMatrix));
            }

            // 5. Status page: title row.
            using (var host = new LayoutHost())
            {
                var status = new StatusPage(host.Safe, null);
                var stState = new StatusPageState
                {
                    Flags = StatusPageState.FlagOpen | StatusPageState.FlagInputReady,
                    ChrId = 3,
                    SubPage = -1,
                    SlvAvailable = 99,
                    MemberCount = 7,
                    ModeName = Encoding.UTF8.GetBytes("Comrade"),
                };
                status.RenderStagedForTest(stState, null, new FakeSoText(), classic: false);
                Assert.That(RunHeaderMatrix(host, new[]
                {
                    ("Status titleRow", host.Safe.Q<VisualElement>("status-header").Q(className: "so-title-row")),
                }), Is.EqualTo(expectedMatrix));
            }

            // 6. Formation header.
            using (var host = new LayoutHost())
            {
                var formation = new FormationView(host.Root);
                Ui.Show(host.Root.Q<VisualElement>("formation-layer"), true);
                Assert.That(RunHeaderMatrix(host, new[]
                {
                    ("Formation header", host.Root.Q(className: "formation-header")),
                }), Is.EqualTo(expectedMatrix));
            }

            // 7. Aeons header (title + 3 view tabs + Back) and Customize header (title + badge + Back).
            using (var host = new LayoutHost())
            {
                using var aeons = new AeonsPage(host.Safe, null);
                aeons.Show(true);
                var aeonsHeader = host.Safe.Q<VisualElement>("aeons-panel").Q(className: "equip-header");
                var aeonsTabs = aeonsHeader.Q(className: "equip-member-strip");
                for (int i = 0; i < 3; i++)
                {
                    var tab = aeons.TabButton(i);
                    tab.text = i == 0 ? "Status" : i == 1 ? "Abilities" : "Attributes";
                    Ui.Show(tab, true);
                }
                Assert.That(RunHeaderMatrix(host, new[]
                {
                    ("Aeons header", aeonsHeader),
                    ("Aeons tabs", aeonsTabs),
                }), Is.EqualTo(expectedMatrix));
            }

            using (var host = new LayoutHost())
            {
                using var customize = new CustomizePage(host.Safe, null);
                customize.Show(true);
                var customizePanel = host.Safe.Q<VisualElement>("customize-panel");
                // Match CustomizePage.Apply(list: false): hide the right-column abilities/lower panes while _piece occupies RightColumn.
                var abilitiesList = customizePanel.Q<VisualElement>("customize-abilities");
                if (abilitiesList != null) Ui.Show(abilitiesList, false);
                var lowerBox = customizePanel.Q(className: "equip-lower");
                if (lowerBox != null) Ui.Show(lowerBox, false);
                var customizeHeader = customizePanel.Q(className: "equip-header");
                Assert.That(RunHeaderMatrix(host, new[]
                {
                    ("Customize header", customizeHeader),
                }), Is.EqualTo(expectedMatrix));
            }

            // 8. PartyPicker member strip (7 members).
            using (var host = new LayoutHost())
            {
                var sheet = Resources.Load<StyleSheet>("ffxu-party-picker");
                if (sheet != null) host.Root.styleSheets.Add(sheet);
                using var stage = new PartyPickerStage();
                var strip = new MemberStrip(stage, _ => { });
                var pickerState = new PartyPickerState
                {
                    Mode = PickerMode.Page,
                    Cursor = 3,
                    Rows = 7,
                    Selectable = 7,
                    Flags = PartyPickerState.FlagInputReady,
                };
                for (int i = 0; i < 7; i++)
                {
                    pickerState.Players[i] = (byte)i;
                    pickerState.MemberFlags[i] = 0x11;
                }
                var snap = new Snapshot();
                snap.Save.Valid = true;
                for (int i = 0; i < 7; i++)
                    snap.Save.Members.Add(new PartyMember { Index = (byte)i, Hp = 1200, MaxHp = 2320, Mp = 80, MaxMp = 145 });
                var model = new PartyPickerModel();
                model.Build(pickerState, snap, new FakePickerNames());
                strip.Present(model);
                strip.Attach(host.Safe);
                Assert.That(RunHeaderMatrix(host, new[]
                {
                    ("MemberStrip", strip.Root),
                }), Is.EqualTo(expectedMatrix));
            }
        }

        /// <summary>
        /// Review (B293): the census above uses short English labels, which fit on one line even with wrapping back on.
        /// Translated labels run much longer, so this pass feeds German/French-length labels (invented, not game text) at
        /// the slider's ends and checks each row stays one line, its children stay inside it (shrunk or ellipsized),
        /// and the row itself stays inside the safe area (no spill off-screen).
        /// </summary>
        [TestCase(1)]
        [TestCase(3)]
        public void HeadersWithLongTranslatedLabelsStayOneLineInsideTheScreen(int repeat)
        {
            // repeat 3 forces labels far past any row, so the shrink/ellipsis path (not spare room) keeps one line.
            string L(string s) => repeat == 1 ? s : string.Concat(System.Linq.Enumerable.Repeat(s + " ", repeat)).Trim();
            float[] scales = { 0.27f, 1.00f, 1.62f };
            void Check(LayoutHost host, (string Name, VisualElement Element)[] rows)
            {
                foreach (var (vpName, w, h) in Viewports)
                {
                    foreach (float scale in scales)
                    {
                        host.LayoutAt(w, h, scale);
                        Rect safe = host.Safe.worldBound;
                        string tag = $"{vpName} ({w}x{h}) @{Mathf.RoundToInt(scale * 100)}% long labels";
                        foreach (var (name, el) in rows)
                        {
                            AssertSingleLine(el, $"{name} {tag}");
                            Rect r = el.worldBound;
                            Assert.That(r.xMax, Is.LessThanOrEqualTo(safe.xMax + 1.5f),
                                $"{name} {tag}: row spills past the safe area (row={r}, safe={safe})");
                            Assert.That(r.xMin, Is.GreaterThanOrEqualTo(safe.xMin - 1.5f),
                                $"{name} {tag}: row starts left of the safe area (row={r}, safe={safe})");
                        }
                    }
                }
            }

            using (var host = new LayoutHost())
            {
                var items = new ItemsPage(host.Safe, null);
                var st = new ItemsState
                {
                    Flags = ItemsState.FlagOpen | ItemsState.FlagInputReady | ItemsState.FlagKeyItemsEnabled,
                    Focus = ItemsFocus.Bar,
                    BarCount = 4,
                    ListTotal = 20,
                };
                st.BarLabels[0] = Encoding.UTF8.GetBytes(L("Verwenden"));
                st.BarLabels[1] = Encoding.UTF8.GetBytes(L("Automatisch sortieren"));
                st.BarLabels[2] = Encoding.UTF8.GetBytes(L("Ausrüstungsgegenstände sortieren"));
                st.BarLabels[3] = Encoding.UTF8.GetBytes(L("Objets importants et spéciaux"));
                items.RenderStagedForTest(st, null, new FakeItemsText(), classic: false);
                Check(host, new[]
                {
                    ("Items titleRow", host.Safe.Q<VisualElement>("items-title-row")),
                    ("Items bar", host.Safe.Q<VisualElement>("items-bar")),
                });
            }

            using (var host = new LayoutHost())
            {
                var od = new OverdrivePage(host.Safe, null);
                var st = new OverdriveMenuState
                {
                    Flags = OverdriveMenuState.FlagOpen | OverdriveMenuState.FlagInputReady,
                    Focus = OverdriveFocus.ModesList,
                    ChrId = 3,
                    BarCursor = 1,
                    ModeCount = 17,
                    LearnedModeCount = 3,
                    LimitCharge = 55,
                    LimitChargeMax = 100,
                    CategoryName = Encoding.UTF8.GetBytes(L("Überschallgeschwindigkeitstechniken")),
                };
                st.BarLabels[0] = Encoding.UTF8.GetBytes(L("Techniques de dépassement"));
                st.BarLabels[1] = Encoding.UTF8.GetBytes(L("Modes de dépassement actifs"));
                od.RenderStagedForTest(st, null, new FakeSoText(), classic: false);
                var header = host.Safe.Q<VisualElement>("overdrive-header");
                Check(host, new[]
                {
                    ("Overdrive titleRow", header.Q(className: "so-title-row")),
                    ("Overdrive gaugeRow", header.Q(className: "so-od-gauge-row")),
                    ("Overdrive tabs", host.Safe.Q<VisualElement>("overdrive-tabs")),
                });
            }

            using (var host = new LayoutHost())
            {
                var status = new StatusPage(host.Safe, null);
                var st = new StatusPageState
                {
                    Flags = StatusPageState.FlagOpen | StatusPageState.FlagInputReady,
                    ChrId = 3,
                    SubPage = -1,
                    SlvAvailable = 99,
                    MemberCount = 7,
                    ModeName = Encoding.UTF8.GetBytes(L("Kameradschaftlichkeitsmodus")),
                };
                status.RenderStagedForTest(st, null, new FakeSoText(), classic: false);
                Check(host, new[]
                {
                    ("Status titleRow", host.Safe.Q<VisualElement>("status-header").Q(className: "so-title-row")),
                });
            }
        }

        [Test]
        public void StatusPanelKeepsItsSizeOnEveryFrameAcrossNextPage()
        {
            // lane B373 (owner report 2249): the panel's laid-out height on each update of Next Page, from the game's
            // control states 4 (main) → 5 → 6 (page 0) → 7 → 8 (page 1) → 9 → 10 (page 2). A state between two pages may
            // not lay out a size no page has; the first frame after Next Page is the page before's size or the new one's.
            using var host = new LayoutHost();
            var status = new StatusPage(host.Safe, null);
            var st = new StatusPageState
            {
                Flags = StatusPageState.FlagOpen | StatusPageState.FlagInputReady | StatusPageState.FlagHasWeapon,
                ChrId = 0, SubPage = -1, CtrlState = 4, MemberCount = 3,
                Hp = 520, MaxHp = 572, Mp = 12, MaxMp = 12,
            };
            var log = new StringBuilder();
            float Frame(uint ctrl, int page)
            {
                st.CtrlState = ctrl;
                st.SubPage = (sbyte)page;
                if (page >= 0) st.Flags |= StatusPageState.FlagInSubPage;
                else st.Flags &= unchecked((ushort)~StatusPageState.FlagInSubPage);
                status.RenderStagedForTest(st, null, new FakeSoText(), classic: false);
                host.LayoutAt(1920, 1080, 1f);
                float h = status.PanelBounds.height;
                log.Append(ctrl).Append(':').Append(h.ToString("0.0")).Append(' ');
                return h;
            }

            float main = Frame(4, -1);
            Frame(5, -1);
            float page0 = Frame(6, 0);
            float between1 = Frame(7, -1);
            float page1 = Frame(8, 1);
            float between2 = Frame(9, -1);
            float page2 = Frame(10, 2);
            TestContext.WriteLine("panel height per update: " + log);
            Assert.That(main, Is.GreaterThan(10f), "laid out");
            Assert.That(between1, Is.EqualTo(page0).Within(0.5f).Or.EqualTo(page1).Within(0.5f),
                $"ctrl 7 drew a size neither page has ({log})");
            Assert.That(between2, Is.EqualTo(page1).Within(0.5f).Or.EqualTo(page2).Within(0.5f),
                $"ctrl 9 drew a size neither page has ({log})");
        }

        [Test]
        public void TriangleMenuHeaderStyleRulesForbidWrapping()
        {
            (string File, string[] Selectors)[] headerRules =
            {
                ("ffxu-sphere-grid.uss", new[] { ".sg-topbar-header", ".sg-party-bar", ".sg-stock-bar", ".sg-stats" }),
                ("ffxu-items.uss", new[] { ".items-title-row", ".items-bar", ".items-sort-bar" }),
                ("ffxu-abilities.uss", new[] { ".abilities-header", ".abilities-tabs" }),
                ("ffxu-equipment.uss", new[] { ".equip-header", ".equip-member-strip" }),
                ("ffxu-status-overdrive.uss", new[] { ".so-title-row", ".so-od-gauge-row", ".so-od-tabs" }),
                ("ffxu-formation.uss", new[] { ".formation-header" }),
                ("ffxu-party-picker.uss", new[] { ".picker-title-group", ".picker-strip" }),
            };

            foreach (var (file, selectors) in headerRules)
            {
                string path = System.IO.Path.Combine(Application.dataPath, "FFXU/Runtime/UI/Resources", file);
                string uss = System.IO.File.ReadAllText(path);
                foreach (string sel in selectors)
                {
                    string escaped = System.Text.RegularExpressions.Regex.Escape(sel);
                    var match = System.Text.RegularExpressions.Regex.Match(uss, $@"(?<!\S){escaped}\s*\{{([^}}]*)\}}");
                    Assert.That(match.Success, Is.True, $"{file}: missing rule for {sel}");
                    string body = match.Groups[1].Value;
                    Assert.That(body, Does.Contain("flex-wrap: nowrap;"), $"{file} {sel} must set flex-wrap: nowrap");
                    Assert.That(body, Does.Not.Contain("flex-wrap: wrap;"), $"{file} {sel} must not wrap");
                }
            }

            Assert.That(SphereGridView.TopBarDensity(1400f), Is.EqualTo(0));
            Assert.That(SphereGridView.TopBarDensity(980f), Is.EqualTo(1));
            Assert.That(SphereGridView.TopBarDensity(800f), Is.EqualTo(2));
        }

        [Test]
        public void SingleLineAssertionCatchesAWrappingHeader()
        {
            using var host = new LayoutHost();
            var row = new VisualElement { name = "canary-wrap-row" };
            row.style.flexDirection = FlexDirection.Row;
            row.style.flexWrap = Wrap.Wrap;
            row.style.width = 160f;
            for (int i = 0; i < 4; i++)
            {
                var item = new VisualElement { name = "item-" + i };
                item.style.width = 60f;
                item.style.height = 24f;
                item.style.flexShrink = 0f;
                row.Add(item);
            }
            host.Root.Add(row);
            host.LayoutAt(1920, 1080, 1f);
            Assert.Throws<AssertionException>(() => AssertSingleLine(row, "canary"));
        }

        private sealed class FakeItemsText : IItemsTextResolver
        {
            public string Raw(byte[] bytes) => bytes != null && bytes.Length > 0 ? Encoding.UTF8.GetString(bytes) : "";
            public string Kernel(int id) => $"Item{id:x}";
            public string KernelHelp(int id) => "";
            public string GearName(long record) => "";
            public string Member(int chrId) => MemberName(chrId);
            public int IconOf(int itemId) => -1;
        }

        private sealed class FakeAbilitiesText : IAbilitiesText
        {
            public string Kernel(int id, string fallback) => fallback;
            public string KernelHelp(int id) => "";
            public string Raw(byte[] bytes, int length) => "";
            public string Member(int chr) => MemberName(chr);
        }

        private sealed class FakeEquipText : IEquipmentTextResolver
        {
            public string Kernel(int id) => $"Ab{id:x}";
            public string GearName(long record) => "";
            public string Member(int index) => MemberName(index);
            public string Raw(byte[] bytes) => "";
        }

        private sealed class FakeSoText : IStatusOverdriveText
        {
            public string Raw(byte[] bytes) => bytes != null && bytes.Length > 0 ? Encoding.UTF8.GetString(bytes) : "";
            public string KernelName(int id) => $"Cmd{id:x}";
            public string KernelHelp(int id) => "";
            public string Member(Snapshot? s, int index) => MemberName(index);
            public string GearName(uint gearNameRec) => "";
        }

        private sealed class FakePickerNames : IPickerText
        {
            public string Member(Snapshot s, int character) => MemberName(character);
        }

        private static string MemberName(int id) => id switch
        {
            0 => "Tidus",
            1 => "Yuna",
            2 => "Auron",
            3 => "Kimahri",
            4 => "Wakka",
            5 => "Lulu",
            6 => "Rikku",
            _ => $"Chr{id}",
        };
    }
}
