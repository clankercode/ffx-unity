// FFXU (lane ui-api66-foundations): the mod UI's theme table (Runtime/Modding/ModUiTheme.cs): one row a colour with a
// column for each look, one gold, text that reads at 720p, and a label-and-control row that does not look like a button.
using System;
using System.Collections.Generic;
using System.Linq;
using FFXU.Modding;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class ModUiThemeTests
    {
        private static readonly ModUiLook[] Looks = { ModUiTheme.Remastered, ModUiTheme.Classic };
        private static readonly ModUiColor[] Surfaces =
        {
            ModUiColor.Window, ModUiColor.Section, ModUiColor.Control, ModUiColor.ControlHover, ModUiColor.Button,
            ModUiColor.ButtonHover, ModUiColor.ButtonPressed, ModUiColor.Primary, ModUiColor.PrimaryHover, ModUiColor.PrimaryPressed,
            ModUiColor.Danger, ModUiColor.DangerHover, ModUiColor.DangerPressed, ModUiColor.Selected, ModUiColor.Track,
            ModUiColor.Card, ModUiColor.CardHighlight, ModUiColor.CardSelected, ModUiColor.Chip, ModUiColor.ChipMuted,
            ModUiColor.Tab, ModUiColor.TabActive, ModUiColor.TabDisabled, ModUiColor.TableHead, ModUiColor.TableStripe,
        };
        private static readonly ModUiColor[] Words =
        {
            ModUiColor.Text, ModUiColor.Title, ModUiColor.Muted, ModUiColor.Accent, ModUiColor.Gold, ModUiColor.Good,
            ModUiColor.Warn, ModUiColor.Bad, ModUiColor.Hp, ModUiColor.Mp, ModUiColor.OnDanger,
        };

        // the sRGB maths of WCAG 2, written out here so the table is not checked with a helper of its own
        private static double Luminance(Color c)
        {
            static double Lin(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            return 0.2126 * Lin(c.r) + 0.7152 * Lin(c.g) + 0.0722 * Lin(c.b);
        }

        private static double Contrast(Color front, Color back)
        {
            var drawn = Color.Lerp(back, new Color(front.r, front.g, front.b, 1f), front.a);
            double a = Luminance(drawn), b = Luminance(back);
            return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
        }

        private static string Name(ModUiLook look) => look.IsClassic ? "Classic" : "Remastered";
        private static Color32 C32(StyleColor c) => c.value;

        [Test]
        public void TheTableHasOneRowForEachColourInBothLooks()
        {
            var tokens = (ModUiColor[])Enum.GetValues(typeof(ModUiColor));
            Assert.That(ModUiTheme.Table.Select(r => r.Token), Is.EqualTo(tokens), "a row a token, in the enum's order");
            foreach (var row in ModUiTheme.Table)
            {
                Assert.That(ModUiTheme.Remastered[row.Token], Is.EqualTo(ModUiTheme.Rgba(row.Remastered)), row.Token.ToString());
                Assert.That(ModUiTheme.Classic[row.Token], Is.EqualTo(ModUiTheme.Rgba(row.Classic)), row.Token.ToString());
                Assert.That(ModUiTheme.Remastered[row.Token].a, Is.GreaterThan(0f), row.Token.ToString());
                Assert.That(ModUiTheme.Classic[row.Token].a, Is.GreaterThan(0f), row.Token.ToString());
            }
            Assert.That(ModUiTheme.Remastered[ModUiColor.Window], Is.Not.EqualTo(ModUiTheme.Classic[ModUiColor.Window]));
        }

        [Test]
        public void TheLookPicksTheColumn()
        {
            Assert.That(ModUiTheme.For(classic: false), Is.SameAs(ModUiTheme.Remastered));
            Assert.That(ModUiTheme.For(classic: true), Is.SameAs(ModUiTheme.Classic));
            Assert.That((ModUiTheme.Remastered.IsClassic, ModUiTheme.Classic.IsClassic), Is.EqualTo((false, true)));
            LiveLook.ResetForTest(classic: true, pinned: false);
            Assert.That(ModUiTheme.Current, Is.SameAs(ModUiTheme.Classic));
            LiveLook.ResetForTest(classic: false, pinned: false);
            Assert.That(ModUiTheme.Current, Is.SameAs(ModUiTheme.Remastered));
        }

        // API-REQUIREMENTS 6.4: gold is ffe1aa for plugins and f3c787 in the view. At api 66 there is one.
        [Test]
        public void ThereIsOneGold()
        {
            var gold = new Color32(0xf3, 0xc7, 0x87, 0xff);
            foreach (var look in Looks)
            {
                Assert.That((Color32)look[ModUiColor.Gold], Is.EqualTo(gold), Name(look));
                Assert.That(look.TryColor("gold", out var named), Is.True);
                Assert.That((Color32)named, Is.EqualTo(gold), "the name a mod gives is the view's own gold");
            }
        }

        [Test]
        public void EveryColourNameOfThePaletteIsInTheTableAndHexStaysAsGiven()
        {
            foreach (var look in Looks)
            {
                foreach (string name in ModColors.Names.Split(new[] { ", " }, StringSplitOptions.None))
                {
                    Assert.That(look.TryColor(name, out var c), Is.True, name);
                    Assert.That(c.a, Is.EqualTo(1f), name);
                }
                Assert.That(look.TryColor("low", out var low), Is.True);
                Assert.That(low, Is.EqualTo(look[ModUiColor.Warn]));
                Assert.That(look.TryColor("text", out var text), Is.True);
                Assert.That(text, Is.EqualTo(look[ModUiColor.Text]), "a name follows the look");
                Assert.That(look.TryColor("#12345678", out var hex), Is.True);
                Assert.That((Color32)hex, Is.EqualTo(new Color32(0x12, 0x34, 0x56, 0x78)));
                foreach (string bad in new[] { "Gold", "purple", "#12", "", null })
                    Assert.That(look.TryColor(bad, out _), Is.False, bad ?? "null");
            }
        }

        [Test]
        public void WordsReadOnEverySurfaceTheyAreDrawnOn()
        {
            foreach (var look in Looks)
            {
                foreach (var word in Words)
                    foreach (var on in new[] { ModUiColor.Window, ModUiColor.Section, ModUiColor.Control })
                        Assert.That(Contrast(look[word], look[on]), Is.GreaterThanOrEqualTo(4.5), $"{Name(look)}: {word} on {on}");
                foreach (var on in Surfaces)
                    Assert.That(Contrast(look[ModUiColor.Text], look[on]), Is.GreaterThanOrEqualTo(4.5), $"{Name(look)}: Text on {on}");
                foreach (var on in new[] { ModUiColor.Danger, ModUiColor.DangerHover, ModUiColor.DangerPressed })
                    Assert.That(Contrast(look[ModUiColor.OnDanger], look[on]), Is.GreaterThanOrEqualTo(4.5), $"{Name(look)}: OnDanger on {on}");
                Assert.That(Contrast(look[ModUiColor.Gold], look[ModUiColor.Selected]), Is.GreaterThanOrEqualTo(4.5), Name(look));
                // dim, but still words: 3:1
                foreach (var on in new[] { ModUiColor.Window, ModUiColor.Section, ModUiColor.Control })
                {
                    double dim = Contrast(look[ModUiColor.DisabledText], look[on]);
                    Assert.That(dim, Is.GreaterThanOrEqualTo(3.0), $"{Name(look)}: DisabledText on {on}");
                    Assert.That(dim, Is.LessThan(Contrast(look[ModUiColor.Text], look[on])), "dimmer than what works");
                }
            }
        }

        // Item 1 of lane ui-api66-wire: cards, chips, tabs and a table's stripes had the Remastered colours in both looks.
        [Test]
        public void CardsChipsTabsAndTablesHaveAColumnForEachLook()
        {
            foreach (var part in new[] { ModUiColor.Card, ModUiColor.CardHighlight, ModUiColor.CardSelected, ModUiColor.CardOutline, ModUiColor.Chip,
                ModUiColor.ChipMuted, ModUiColor.ChipOutline, ModUiColor.ChipMutedOutline, ModUiColor.Tab, ModUiColor.TabActive, ModUiColor.TabDisabled,
                ModUiColor.TableHead, ModUiColor.TableStripe, ModUiColor.RowLine })
                Assert.That((Color32)ModUiTheme.Classic[part], Is.Not.EqualTo((Color32)ModUiTheme.Remastered[part]), part.ToString());
            foreach (var look in Looks)
            {
                foreach (var word in new[] { ModUiColor.Text, ModUiColor.Muted, ModUiColor.Accent, ModUiColor.Gold })
                    foreach (var on in new[] { ModUiColor.Card, ModUiColor.CardHighlight, ModUiColor.CardSelected, ModUiColor.Chip, ModUiColor.ChipMuted,
                        ModUiColor.Tab, ModUiColor.TabActive, ModUiColor.TableStripe, ModUiColor.TableHead })
                        if (word != ModUiColor.Muted || on != ModUiColor.TabActive) // the active tab's words are gold, a quiet one's are not on it
                            Assert.That(Contrast(look[word], look[on]), Is.GreaterThanOrEqualTo(4.5), $"{Name(look)}: {word} on {on}");
                Assert.That((Color32)look[ModUiColor.CardSelected], Is.Not.EqualTo((Color32)look[ModUiColor.Card]), Name(look));
                Assert.That((Color32)look[ModUiColor.TabActive], Is.Not.EqualTo((Color32)look[ModUiColor.Tab]), Name(look));
                Assert.That((Color32)look[ModUiColor.TableStripe], Is.Not.EqualTo((Color32)look[ModUiColor.Window]), Name(look) + ": a stripe is seen");
            }
        }

        // A colour a mod named is kept as its name, so the same window has the other look's when the player presses F7.
        [Test]
        public void ANamedColourIsKeptAsItsNameAndAHexColourAsItIs()
        {
            foreach (string name in ModColors.Names.Split(new[] { ", " }, StringSplitOptions.None))
            {
                Assert.That(ModUiTheme.TryPaint(name, out uint kept), Is.True, name);
                Assert.That(kept, Is.Not.EqualTo(0u), name + ": 0 is no colour at all");
                foreach (var look in Looks)
                {
                    Assert.That(look.TryColor(name, out var named), Is.True);
                    Assert.That(look.Paint(kept), Is.EqualTo(named), Name(look) + ": " + name);
                }
            }
            foreach (var (hex, color) in new[] { ("#f3c787", new Color32(0xf3, 0xc7, 0x87, 0xff)), ("#12345678", new Color32(0x12, 0x34, 0x56, 0x78)) })
            {
                Assert.That(ModUiTheme.TryPaint(hex, out uint kept), Is.True);
                foreach (var look in Looks) Assert.That((Color32)look.Paint(kept), Is.EqualTo(color), hex);
            }
            // a hex colour nobody can see is still no name
            foreach (string clear in new[] { "#00000000", "#00000100", "#00000200", "#00000c00", "#ffffff00" })
            {
                Assert.That(ModUiTheme.TryPaint(clear, out uint kept), Is.True, clear);
                Assert.That(kept, Is.Not.EqualTo(0u), clear);
                foreach (var look in Looks) Assert.That(look.Paint(kept).a, Is.EqualTo(0f), clear);
            }
            foreach (string bad in new[] { "purple", "#12", "", null }) Assert.That(ModUiTheme.TryPaint(bad, out _), Is.False, bad ?? "null");
        }

        [Test]
        public void OutlinesOfThingsToPressStandOutFromTheWindow()
        {
            foreach (var look in Looks)
                foreach (var edge in new[] { ModUiColor.ControlOutline, ModUiColor.ButtonOutline, ModUiColor.DangerOutline, ModUiColor.Gold })
                    foreach (var on in new[] { ModUiColor.Window, ModUiColor.Section })
                        Assert.That(Contrast(look[edge], look[on]), Is.GreaterThanOrEqualTo(3.0), $"{Name(look)}: {edge} on {on}");
        }

        [Test]
        public void SurfacesAreDarkAndOpaqueAndWordsAreLight()
        {
            foreach (var look in Looks)
            {
                foreach (var s in Surfaces)
                {
                    Assert.That(Luminance(look[s]), Is.LessThanOrEqualTo(0.16), $"{Name(look)}: {s}");
                    Assert.That(look[s].a, Is.EqualTo(1f), $"{Name(look)}: {s} lets nothing behind it read through (B464)");
                }
                foreach (var w in Words) Assert.That(Luminance(look[w]), Is.InRange(0.25, 1.0), $"{Name(look)}: {w}");
            }
        }

        [TestCase("primary", ModUiRole.Primary)]
        [TestCase("danger", ModUiRole.Danger)]
        [TestCase("heading", ModUiRole.Heading)]
        [TestCase("note", ModUiRole.Note)]
        [TestCase("good", ModUiRole.Good)]
        [TestCase("warn", ModUiRole.Warn)]
        [TestCase("muted", ModUiRole.Muted)]
        public void ARoleIsReadByItsName(string name, ModUiRole role)
        {
            Assert.That(ModUiTheme.TryRole(name, out var read), Is.True);
            Assert.That(read, Is.EqualTo(role));
            Assert.That(ModUiTheme.TryRole(name.ToUpperInvariant(), out read), Is.False, "names are exact, as the colours' are");
            Assert.That(read, Is.EqualTo(ModUiRole.None));
        }

        [Test]
        public void ARoleHasItsColourAndItsType()
        {
            Assert.That(ModUiTheme.TryRole("", out _), Is.False);
            Assert.That(ModUiTheme.TryRole(null, out _), Is.False);
            foreach (var look in Looks)
            {
                var expected = new Dictionary<ModUiRole, ModUiColor>
                {
                    [ModUiRole.None] = ModUiColor.Text, [ModUiRole.Primary] = ModUiColor.Accent, [ModUiRole.Danger] = ModUiColor.Bad,
                    [ModUiRole.Heading] = ModUiColor.Title, [ModUiRole.Note] = ModUiColor.Muted, [ModUiRole.Good] = ModUiColor.Good,
                    [ModUiRole.Warn] = ModUiColor.Warn, [ModUiRole.Muted] = ModUiColor.Muted,
                };
                foreach (ModUiRole role in Enum.GetValues(typeof(ModUiRole)))
                    Assert.That(look.TextOf(role), Is.EqualTo(look[expected[role]]), role.ToString());
                var heading = new Label();
                ModUiTheme.StyleText(heading, look, ModUiRole.Heading);
                Assert.That(heading.style.unityFontStyleAndWeight.value, Is.EqualTo(FontStyle.Bold));
                Assert.That(heading.style.fontSize.value.value, Is.EqualTo(ModUiTheme.HeadingText));
                var note = new Label();
                ModUiTheme.StyleText(note, look, ModUiRole.Note);
                Assert.That(note.style.fontSize.value.value, Is.EqualTo(ModUiTheme.NoteText));
                Assert.That(note.style.unityFontStyleAndWeight.value, Is.EqualTo(FontStyle.Normal));
                Assert.That(C32(note.style.color), Is.EqualTo((Color32)look[ModUiColor.Muted]));
                var plain = new Label();
                ModUiTheme.StyleText(plain, look, ModUiRole.None, ModUiState.Disabled);
                Assert.That(C32(plain.style.color), Is.EqualTo((Color32)look[ModUiColor.DisabledText]), "disabled wins over the role");
            }
        }

        // F25: 11 units are about 8.8 pixels at 720p, because the interface's 100% draws at 0.8.
        [Test]
        public void TheSmallestTextIsElevenRealPixelsAt720p()
        {
            static float Real(float units, int w, int h) => units * InterfaceScale.Panel(InterfaceScale.Default, w, h) * InterfaceScale.PixelsPerUnit(w, h);
            foreach (var (w, h) in new[] { (1280, 720), (1920, 1080), (3440, 1440), (3840, 2160), (1080, 1920) })
                foreach (int size in new[] { ModUiTheme.MinText, ModUiTheme.NoteText, ModUiTheme.BodyText, ModUiTheme.HeadingText, ModUiTheme.QuestionText })
                    Assert.That(Real(size, w, h), Is.GreaterThanOrEqualTo(ModUiTheme.MinRealPixels), $"{size} units at {w}x{h}");
            Assert.That(ModUiTheme.MinRealPixels, Is.EqualTo(11f));
            Assert.That(Real(ModUiTheme.MinText - 1, 1280, 720), Is.LessThan(ModUiTheme.MinRealPixels), "and no larger than it has to be");
        }

        [Test]
        public void ASizeAModAsksForIsNeverUnderTheSmallest()
        {
            Assert.That(ModUiTheme.TextSize(0, ModUiTheme.BodyText), Is.EqualTo(ModUiTheme.BodyText), "none asked: the kind's own");
            Assert.That(ModUiTheme.TextSize(-3, ModUiTheme.NoteText), Is.EqualTo(ModUiTheme.NoteText));
            Assert.That(ModUiTheme.TextSize(8, ModUiTheme.BodyText), Is.EqualTo(ModUiTheme.MinText));
            Assert.That(ModUiTheme.TextSize(22, ModUiTheme.BodyText), Is.EqualTo(22));
            Assert.That(ModUiTheme.TextSize(0, 9), Is.EqualTo(ModUiTheme.MinText), "a kind's own is held to it too");
        }

        // F17: field rows and action rows were the same full-width bar.
        [Test]
        public void ALabelAndControlRowDoesNotLookLikeAButton()
        {
            foreach (var look in Looks)
            {
                var row = new VisualElement();
                var box = new VisualElement();
                var button = new VisualElement();
                ModUiTheme.StyleRow(row);
                ModUiTheme.StyleControl(box, look);
                ModUiTheme.StyleButton(button, look);
                Assert.That(row.style.backgroundColor.value.a, Is.EqualTo(0f), "the row has no fill of its own");
                Assert.That(row.style.borderLeftWidth.value + row.style.borderTopWidth.value, Is.EqualTo(0f), "and no frame");
                Assert.That(row.style.flexDirection.value, Is.EqualTo(FlexDirection.Row));
                Assert.That(button.style.backgroundColor.value.a, Is.EqualTo(1f), "a command is a filled box");
                Assert.That(button.style.borderLeftWidth.value, Is.GreaterThan(0f));
                Assert.That(button.style.unityFontStyleAndWeight.value, Is.EqualTo(FontStyle.Bold));
                Assert.That(button.style.unityTextAlign.value, Is.EqualTo(TextAnchor.MiddleCenter));
                Assert.That(box.style.unityTextAlign.value, Is.EqualTo(TextAnchor.MiddleLeft));
                Assert.That(Contrast(look[ModUiColor.Button], look[ModUiColor.Control]), Is.GreaterThanOrEqualTo(1.2),
                    $"{Name(look)}: a button's fill is not a control's");
                Assert.That(Luminance(look[ModUiColor.Button]), Is.GreaterThan(Luminance(look[ModUiColor.Window])), "a button stands up");
                Assert.That(C32(button.style.borderLeftColor), Is.Not.EqualTo(C32(box.style.borderLeftColor)));
            }
        }

        [Test]
        public void AButtonShowsItsRoleAndItsState()
        {
            foreach (var look in Looks)
            {
                Color32 Fill(ModUiRole role, ModUiState state) { var b = new VisualElement(); ModUiTheme.StyleButton(b, look, role, state); return b.style.backgroundColor.value; }
                Color32 Edge(ModUiRole role, ModUiState state) { var b = new VisualElement(); ModUiTheme.StyleButton(b, look, role, state); return b.style.borderTopColor.value; }
                var fills = new[] { Fill(ModUiRole.None, ModUiState.Normal), Fill(ModUiRole.Primary, ModUiState.Normal), Fill(ModUiRole.Danger, ModUiState.Normal) };
                Assert.That(fills.Distinct().Count(), Is.EqualTo(3), Name(look));
                foreach (var role in new[] { ModUiRole.None, ModUiRole.Primary, ModUiRole.Danger })
                {
                    Assert.That(Fill(role, ModUiState.Hover), Is.Not.EqualTo(Fill(role, ModUiState.Normal)), role + " under the pointer");
                    Assert.That(Fill(role, ModUiState.Pressed), Is.Not.EqualTo(Fill(role, ModUiState.Hover)), role + " held down");
                    Assert.That(Edge(role, ModUiState.Focus), Is.EqualTo((Color32)look[ModUiColor.Gold]), "the cursor is gold on every role");
                    Assert.That(Edge(role, ModUiState.Normal), Is.Not.EqualTo((Color32)look[ModUiColor.Gold]));
                    Assert.That(Fill(role, ModUiState.Disabled), Is.EqualTo((Color32)look[ModUiColor.Section]), "a disabled one has no role");
                }
            }
        }

        [Test]
        public void TheControlsShowTheirValueAndState()
        {
            foreach (var look in Looks)
            {
                VisualElement box = new VisualElement(), tick = new VisualElement();
                ModUiTheme.StyleCheckbox(box, tick, look, on: true);
                Assert.That(tick.style.visibility.value, Is.EqualTo(Visibility.Visible));
                Assert.That((box.style.width.value.value, box.style.height.value.value), Is.EqualTo((ModUiTheme.CheckboxSize, ModUiTheme.CheckboxSize)));
                ModUiTheme.StyleCheckbox(box, tick, look, on: false);
                Assert.That(tick.style.visibility.value, Is.EqualTo(Visibility.Hidden), "its place is kept, so nothing moves");

                var option = new VisualElement();
                ModUiTheme.StyleOption(option, look, picked: true);
                Assert.That((C32(option.style.backgroundColor), C32(option.style.color)),
                    Is.EqualTo(((Color32)look[ModUiColor.Selected], (Color32)look[ModUiColor.Gold])));
                ModUiTheme.StyleOption(option, look, picked: false);
                Assert.That(option.style.backgroundColor.value.a, Is.EqualTo(0f));
                ModUiTheme.StyleOption(option, look, picked: false, ModUiState.Hover);
                Assert.That(C32(option.style.backgroundColor), Is.EqualTo((Color32)look[ModUiColor.ControlHover]));
                ModUiTheme.StyleOption(option, look, picked: true, ModUiState.Disabled);
                Assert.That(C32(option.style.color), Is.EqualTo((Color32)look[ModUiColor.DisabledText]));

                VisualElement track = new VisualElement(), fill = new VisualElement();
                foreach (var (fraction, percent) in new[] { (0.25f, 25f), (-1f, 0f), (7f, 100f), (float.NaN, 0f) })
                {
                    ModUiTheme.StyleTrack(track, fill, look, fraction);
                    Assert.That(fill.style.width.value, Is.EqualTo(Length.Percent(percent)), fraction.ToString());
                }
                Assert.That(C32(fill.style.backgroundColor), Is.EqualTo((Color32)look[ModUiColor.Accent]));

                var control = new VisualElement();
                ModUiTheme.StyleControl(control, look, ModUiState.Focus);
                Assert.That(C32(control.style.borderTopColor), Is.EqualTo((Color32)look[ModUiColor.Gold]));
                float corner = look.IsClassic ? 0f : 3f;
                Assert.That(control.style.borderTopLeftRadius.value.value, Is.EqualTo(corner), "Classic is square");
                Assert.That(ModUiTheme.ControlHeight, Is.LessThanOrEqualTo(ModUiTheme.RowHeight), "a control fits its row");
            }
        }

        [Test]
        public void TheLabelColumnFollowsTheWidestLabelWithinItsShare()
        {
            float gap = ModUiTheme.LabelGap;
            Assert.That(ModUiTheme.LabelColumn(100f, 400f), Is.EqualTo(100f + gap));
            Assert.That(ModUiTheme.LabelColumn(5f, 400f), Is.EqualTo(ModUiTheme.LabelColumnMin), "short labels do not crowd the control");
            Assert.That(ModUiTheme.LabelColumn(900f, 400f), Is.EqualTo(400f * ModUiTheme.LabelColumnShare), "a long label wraps: the control keeps its room");
            Assert.That(ModUiTheme.LabelColumn(5f, 60f), Is.LessThanOrEqualTo(60f * ModUiTheme.LabelColumnShare), "a narrow window: still its share");
            Assert.That(ModUiTheme.LabelColumn(100.3f, 400f) % 1f, Is.EqualTo(0f), "whole units, so columns of two sections do not differ by a fraction");
            foreach (float none in new[] { 0f, -1f, float.NaN })
                Assert.That(ModUiTheme.LabelColumn(100f, none), Is.EqualTo(100f + gap), "before the first layout there is no share to hold it to");
            Assert.That(ModUiTheme.LabelColumn(float.NaN, 400f), Is.EqualTo(ModUiTheme.LabelColumnMin));
        }

        // F16: the control started at another x on each row, because the label's width followed its text.
        [Test]
        public void ControlsOfOneSectionLineUp()
        {
            using var host = new BattleMenuListFitTests.LayoutHost();
            var section = new VisualElement();
            section.style.width = 400;
            host.Root.Add(section);
            float widest = 0f;
            var labels = new List<Label>();
            var controls = new List<VisualElement>();
            foreach (string words in new[] { "HP", "Background volume", "A label that is far too long for its share of the row and has to wrap" })
            {
                VisualElement row = new VisualElement(), control = new VisualElement();
                var label = new Label(words);
                ModUiTheme.StyleRow(row);
                ModUiTheme.StyleControl(control, ModUiTheme.Remastered);
                control.style.flexGrow = 1;
                row.Add(label); row.Add(control); section.Add(row);
                labels.Add(label); controls.Add(control);
            }
            host.LayoutAt(1280, 720, 1f);
            foreach (var l in labels) widest = Mathf.Max(widest, l.MeasureTextSize(l.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).x);
            float column = ModUiTheme.LabelColumn(widest, section.layout.width);
            foreach (var l in labels) ModUiTheme.StyleRowLabel(l, ModUiTheme.Remastered, column);
            host.LayoutAt(1280, 720, 1f);
            var starts = controls.Select(c => c.worldBound.xMin).ToArray();
            Assert.That(starts.Max() - starts.Min(), Is.LessThan(0.01f), string.Join(", ", starts));
            Assert.That(controls[0].layout.width, Is.GreaterThan(400f * (1f - ModUiTheme.LabelColumnShare) - 1f), "the control keeps the rest of the row");
            Assert.That(labels[2].layout.height, Is.GreaterThan(labels[0].layout.height), "the long one wrapped inside its column");
            foreach (var l in labels) Assert.That(l.layout.height, Is.LessThanOrEqualTo(l.parent.layout.height + 0.01f), "the row is as tall as its label");
        }

        [Test]
        public void ReadingTheTableAndStylingAgainAllocateNothing()
        {
            VisualElement row = new VisualElement(), box = new VisualElement(), tick = new VisualElement(), button = new VisualElement(),
                option = new VisualElement(), track = new VisualElement(), fill = new VisualElement(), step = new VisualElement();
            Label label = new Label("Size"), text = new Label("Text");
            float sum = 0f;
            void Pass()
            {
                for (int i = 0; i < 20; i++)
                {
                    var look = ModUiTheme.For((i & 1) != 0);
                    var state = (ModUiState)(i % 5);
                    sum += look[ModUiColor.Text].r + look.TextOf(ModUiRole.Warn).g + ModUiTheme.LabelColumn(80f + i, 300f) + ModUiTheme.TextSize(i, 15);
                    if (look.TryColor("gold", out var c) && look.TryColor("#f3c787", out var d) && ModUiTheme.TryRole("danger", out var role))
                        sum += c.b + d.b + (int)role;
                    ModUiTheme.StyleRow(row);
                    ModUiTheme.StyleRowLabel(label, look, 96f, state);
                    ModUiTheme.StyleText(text, look, ModUiRole.Note, state);
                    ModUiTheme.StyleControl(box, look, state);
                    ModUiTheme.StyleCheckbox(box, tick, look, (i & 2) != 0, state);
                    ModUiTheme.StyleButton(button, look, ModUiRole.Danger, state);
                    ModUiTheme.StyleStep(step, look, state);
                    ModUiTheme.StyleOption(option, look, (i & 2) != 0, state);
                    ModUiTheme.StyleTrack(track, fill, look, i / 20f, state);
                }
            }
            Pass(); // each element's own style store is made once
            long bytes = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                Pass();
                return AllocCounter.Since(before);
            });
            Assert.That(sum, Is.GreaterThan(0f));
            Assert.That(bytes, Is.EqualTo(0));
        }
    }
}
