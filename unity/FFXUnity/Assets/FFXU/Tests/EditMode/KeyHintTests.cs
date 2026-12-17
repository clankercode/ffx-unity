// FFXU (lane B361, swim-hint): the swim hint's rows per device, a rebound key, and its left-aligned block.
using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Text;

namespace FFXU.Tests
{
    [TestFixture]
    public sealed class KeyHintTests
    {
        // Baaj's swim hint as the game sends it (lane B361's live log, developer save 104): a blank line, the
        // default colour, Square then Cross one on each line, the help's own codes {09:30} and {0a:41} around them.
        private const string Swim = "{09:30}\n{0a:41}{0b:33}: Surface\n{0b:32}: Dive{0a:41}";
        private const string SwimWords = "{0b:33}: Surface\n{0b:32}: Dive";

        [TearDown]
        public void ResetBindings()
        {
            ButtonGlyphs.UseForTest(PromptDevice.Keyboard);
            FFXU.Runtime.GameInput.ResetBindings();
        }

        private static string[] Texts(Label[] labels)
        {
            var texts = new string[labels.Length];
            for (int i = 0; i < labels.Length; i++) texts[i] = labels[i].text;
            return texts;
        }

        [Test]
        public void TheSwimHintIsKeyRowsAndASentenceWithAKeyIsNot()
        {
            KeyHintRows rows = KeyHintRows.Parse(Swim);
            Assert.That(rows, Is.Not.Null);
            Assert.That(rows.Count, Is.EqualTo(2));
            Assert.That(rows[0].Code, Is.EqualTo((byte)'3'), "Square");
            Assert.That(rows[0].Words, Is.EqualTo("Surface"));
            Assert.That(rows[1].Code, Is.EqualTo((byte)'2'), "Cross");
            Assert.That(rows[1].Words, Is.EqualTo("Dive"));

            // a sentence with a key in it, two keys on a line, another code, a long line, nothing: text, not a hint
            Assert.That(KeyHintRows.Parse("Press {0b:32} to dive."), Is.Null, "words before the key");
            Assert.That(KeyHintRows.Parse("{0b:31}: Confirm    {0b:32}: Back"), Is.Null, "two keys on a line");
            Assert.That(KeyHintRows.Parse("{0b:33}: Surface{01}{0b:32}: Dive"), Is.Null, "another code");
            Assert.That(KeyHintRows.Parse("{0b:33}: " + new string('w', KeyHintRows.MaxLineChars + 1)), Is.Null,
                "a long line");
            Assert.That(KeyHintRows.Parse("{0b:5a}: No such icon"), Is.Null, "a code FFXU does not know");
            Assert.That(KeyHintRows.Parse("{0a:42}{0b:33}: Surface"), Is.Null, "a colour that is not the default");
            Assert.That(KeyHintRows.Parse("{0a:b1}{0b:33}: Surface"), Is.Null,
                "a cyan highlight echo ({0a:b1}) is not the default");
            Assert.That(KeyHintRows.Parse("{0a:b0}{0b:33}: Surface"), Is.Null,
                "a cyan highlight echo ({0a:b0}) is not the default");
            Assert.That(MessageView.Clean(Swim), Is.EqualTo("[Z]: Surface\n[X]: Dive"), "the text as it was drawn");
            Assert.That(KeyHintRows.Parse(""), Is.Null);
            Assert.That(KeyHintRows.Parse("\n \n"), Is.Null);

            // leading and trailing blanks are not lines; the words are trimmed
            KeyHintRows arrows = KeyHintRows.Parse("{0b:44}: Go down.  \n\n{0b:48}: Go up.");
            Assert.That(arrows, Is.Not.Null);
            Assert.That(arrows.Count, Is.EqualTo(2));
            Assert.That(arrows[0].Words, Is.EqualTo("Go down."));
            Assert.That(arrows[1].Words, Is.EqualTo("Go up."));
        }

        [Test]
        public void RuleRejectsForeignSentencesAndEmptyPromptsAndStripsSeparator()
        {
            // Japanese tutorial/blitzball sentences start with {0b:xx} followed directly by a particle, no separator
            Assert.That(KeyHintRows.Parse("{09:30}{0b:30}\u3092\u62bc\u3057\u3066\u304f\u3060\u3055\u3044"), Is.Null,
                "Japanese blitzball tutorial sentence");
            Assert.That(KeyHintRows.Parse("{09:30}{0b:31}\u3092\u62bc\u3059\u3068\u2026\u2026"), Is.Null,
                "Japanese menu tutorial sentence");
            // Jecht Shot button-only prompts and colon-only lines have no words after the key
            Assert.That(KeyHintRows.Parse("{09:30}{0b:31}"), Is.Null, "button-only QTE prompt");
            Assert.That(KeyHintRows.Parse("{0b:31}:   "), Is.Null, "colon with no words");

            // Genuine hints across languages: colon, full-width colon, ASCII space, full-width space, no space after colon
            var jp = KeyHintRows.Parse("{09:30}\n{0a:41}{0b:33}\uff1a\u5730\u4e0a\u306b\u623b\u308b\n{0b:32}\uff1a\u3082\u3050\u308b{0a:41}");
            Assert.That(jp, Is.Not.Null);
            Assert.That(jp.Count, Is.EqualTo(2));
            Assert.That(jp[0].Words, Is.EqualTo("\u5730\u4e0a\u306b\u623b\u308b"));
            Assert.That(jp[1].Words, Is.EqualTo("\u3082\u3050\u308b"));

            var jpSpace = KeyHintRows.Parse("{09:30}\n{0b:41}\u3000\u7fbd\u6570\uff0b\n{0b:44}\u3000\u7fbd\u6570\uff0d\n{0b:31}\u3000\u6c7a\u5b9a");
            Assert.That(jpSpace, Is.Not.Null);
            Assert.That(jpSpace.Count, Is.EqualTo(3));
            Assert.That(jpSpace[0].Words, Is.EqualTo("\u7fbd\u6570\uff0b"));

            var de = KeyHintRows.Parse("{09:30}\n{0a:41}{0b:33} Zur\u00fcck zum Schiff\n{0b:32} Tauchen{0a:41}");
            Assert.That(de, Is.Not.Null);
            Assert.That(de[0].Words, Is.EqualTo("Zur\u00fcck zum Schiff"));
            Assert.That(de[1].Words, Is.EqualTo("Tauchen"));

            var tight = KeyHintRows.Parse("{09:30}\n{0b:31}:Check");
            Assert.That(tight, Is.Not.Null);
            Assert.That(tight[0].Words, Is.EqualTo("Check"));

            // Non-hint dialogue allocates nothing in Parse (fast path before List/StringBuilder)
            KeyHintRows.Parse("Just dialogue.");
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 64; i++) KeyHintRows.Parse("Just dialogue.");
            long delta = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(delta, Is.EqualTo(0), "ordinary dialogue allocates nothing in KeyHintRows.Parse");
        }

        [Test]
        public void TheSwimHintNamesTheKeysOfTheKeyboardAndOfEachPad()
        {
            var prefs = new FFXU.Runtime.UserSettings();
            KeyHintRows rows = KeyHintRows.Parse(Swim);
            Assert.That(rows.Plain(0, prefs, PromptDevice.Keyboard), Is.EqualTo("[Z]: Surface"));
            Assert.That(rows.Plain(1, prefs, PromptDevice.Keyboard), Is.EqualTo("[X]: Dive"));
            Assert.That(rows.Plain(0, prefs, PromptDevice.Xbox), Is.EqualTo("[X]: Surface"));
            Assert.That(rows.Plain(1, prefs, PromptDevice.Xbox), Is.EqualTo("[A]: Dive"));
            Assert.That(rows.Plain(0, prefs, PromptDevice.PlayStation), Is.EqualTo("[□]: Surface"));
            Assert.That(rows.Plain(1, prefs, PromptDevice.PlayStation), Is.EqualTo("[×]: Dive"));
        }

        [Test]
        public void TheSwimHintFollowsAReboundKey()
        {
            var prefs = new FFXU.Runtime.UserSettings();
            KeyHintRows rows = KeyHintRows.Parse(Swim);
            Assert.That(rows.Plain(0, prefs, PromptDevice.Keyboard), Is.EqualTo("[Z]: Surface"), "the default first");
            FFXU.Runtime.GameInput.Bind(prefs, 0x2c, 0x13, false);    // Square: Z onto R
            FFXU.Runtime.GameInput.Bind(prefs, 0x2d, 0x2f, false);    // Cross: X onto V
            FFXU.Runtime.GameInput.Bind(prefs, 0x1000, 0x8000, true); // the pad's Cross onto Y
            Assert.That(rows.Plain(0, prefs, PromptDevice.Keyboard), Is.EqualTo("[R]: Surface"));
            Assert.That(rows.Plain(1, prefs, PromptDevice.Keyboard), Is.EqualTo("[V]: Dive"));
            Assert.That(rows.Plain(1, prefs, PromptDevice.Xbox), Is.EqualTo("[Y]: Dive"));
            Assert.That(rows.Plain(1, prefs, PromptDevice.PlayStation), Is.EqualTo("[Δ]: Dive"));
        }

        [Test]
        public void ASwimHintWindowIsDrawnAsKeyBadgesThatFollowTheDevice()
        {
            GameObject host = null;
            MessageView view = null;
            try
            {
                using var panel = new HintPanel(1600, 900);
                host = new GameObject("Swim hint badges test");
                view = new MessageView(panel.Root, host.AddComponent<Ui>());
                view.ShowForTest(Swim, 256, 448);
                panel.Layout();
                Assert.That(view.KeyHintForTest(15, out var badges, out var words), Is.True,
                    "the swim hint is drawn as a block of key badges");
                Assert.That(Texts(badges), Is.EqualTo(new[] { "Z", "X" }), "the keyboard's keys for Square and Cross");
                Assert.That(Texts(words), Is.EqualTo(new[] { "Surface", "Dive" }));
                Assert.That(badges[0].ClassListContains("message-key"), Is.True, "a badge, the intro skip hint's look");

                ButtonGlyphs.UseForTest(PromptDevice.Xbox);
                view.ShowForTest(Swim, 256, 448);
                Assert.That(Texts(badges), Is.EqualTo(new[] { "X", "A" }), "the same labels on an Xbox pad");
                ButtonGlyphs.UseForTest(PromptDevice.PlayStation);
                view.ShowForTest(Swim, 256, 448);
                Assert.That(Texts(badges), Is.EqualTo(new[] { "□", "×" }), "and on a PlayStation pad");
                FFXU.Runtime.GameInput.Bind(FFXU.Runtime.UserSettings.Current, 0x2c, 0x13, false);
                ButtonGlyphs.UseForTest(PromptDevice.Keyboard);
                view.ShowForTest(Swim, 256, 448);
                Assert.That(Texts(badges), Is.EqualTo(new[] { "R", "X" }), "Square rebound onto R");
            }
            finally
            {
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ASwimHintBlockIsLeftAligned()
        {
            GameObject host = null;
            MessageView view = null;
            try
            {
                using var panel = new HintPanel(1600, 900);
                host = new GameObject("Swim hint alignment test");
                view = new MessageView(panel.Root, host.AddComponent<Ui>());
                view.ShowForTest(Swim, 256, 448);
                panel.Layout();
                Assert.That(view.KeyHintForTest(15, out var badges, out var words), Is.True);
                Assert.That(badges.Length, Is.EqualTo(2));
                Assert.That(badges[0].worldBound.width, Is.GreaterThan(0f), "the block is laid out");
                Assert.That(badges[1].worldBound.xMin, Is.EqualTo(badges[0].worldBound.xMin).Within(0.5f),
                    "the keys start at one left edge");
                Assert.That(words[1].worldBound.xMin, Is.EqualTo(words[0].worldBound.xMin).Within(0.5f),
                    "and the words at one");
                Assert.That(words[0].worldBound.xMin, Is.GreaterThanOrEqualTo(badges[0].worldBound.xMax),
                    "each line's words follow its key");
                Assert.That(badges[1].worldBound.yMin, Is.GreaterThanOrEqualTo(badges[0].worldBound.yMax - 0.5f),
                    "one line under the other");
                Assert.That(view.BoundsForTest(15, out var box, out _), Is.True);
                Assert.That(badges[0].worldBound.xMin - box.xMin, Is.InRange(0f, 40f),
                    "the block begins at the window's left edge, not centred or at its right");
                Assert.That(badges[0].worldBound.yMin - box.yMin, Is.InRange(0f, 40f));

                // Keys whose names differ in width (a pad's Options and Cross): the words still start at one place.
                const string menu = "{0b:38}: Menu\n{0b:32}: Dive";
                ButtonGlyphs.UseForTest(PromptDevice.PlayStation);
                view.ShowForTest(menu, 256, 448);
                panel.Layout();
                Assert.That(view.KeyHintForTest(15, out badges, out words), Is.True);
                Assert.That(Texts(badges), Is.EqualTo(new[] { "Options", "×" }));
                Assert.That(badges[0].worldBound.width, Is.GreaterThan(badges[1].worldBound.width + 20f));
                Assert.That(badges[1].worldBound.xMin, Is.EqualTo(badges[0].worldBound.xMin).Within(0.5f));
                Assert.That(words[1].worldBound.xMin, Is.EqualTo(words[0].worldBound.xMin).Within(0.5f),
                    "a wide key pushes every line's words alike");
            }
            finally
            {
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void OtherTextKeepsItsRichButtons()
        {
            GameObject host = null;
            MessageView view = null;
            try
            {
                host = new GameObject("Swim hint scope test");
                view = new MessageView(new VisualElement(), host.AddComponent<Ui>());
                view.ShowForTest("Press {0b:32} to dive.", 256, 448);
                Assert.That(view.KeyHintForTest(15, out _, out _), Is.False, "a sentence is not a key hint");
                Assert.That(view.BodyTextForTest(15), Does.Contain("<b>X</b>"),
                    "its key is drawn in the text");
                // lane B403: as a glyph run between two no-break spaces, no more the grey marked box
                Assert.That(view.BodyTextForTest(15), Does.Contain(KeyRunText.Run("X", false)),
                    "a glyph run between two no-break spaces");
                Assert.That(view.BodyTextForTest(15), Does.Not.Contain("<mark"), "without the marked box");

                // the same window, reused: the block goes when its text is no longer a hint
                view.ShowForTest(Swim, 256, 448);
                Assert.That(view.KeyHintForTest(15, out _, out _), Is.True);
                view.ShowForTest("Tidus", 256, 448);
                Assert.That(view.KeyHintForTest(15, out _, out _), Is.False, "the block is gone from a reused window");
            }
            finally
            {
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void BareKeyHintHasWhiteFillClassicStyleNoRebuildAndClearsOnHide()
        {
            GameObject host = null;
            try
            {
                FFXU.Runtime.Looks.LiveLook.ResetForTest(classic: false, pinned: false);
                using var panel = new HintPanel(1600, 900);
                host = new GameObject("Bare key hint visual and lifecycle test");
                var view = new MessageView(panel.Root, host.AddComponent<Ui>());

                view.ShowForTest(Swim, 400, 400, bare: true);
                panel.Layout();
                Assert.That(view.KeyHintForTest(15, out var badges, out var words), Is.True);

                // Words in a bare heavy window must have a visible bright white fill (not pitch-black stroke only)
                var fill = words[0].parent.Q<Label>(className: "message-fill");
                Assert.That(fill, Is.Not.Null, "bare heavy key-hint words need a sibling .message-fill overlay");
                Assert.That(fill.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex), "the white fill is visible");
                Assert.That(fill.resolvedStyle.color.r, Is.GreaterThan(0.9f), "the fill is bright white, not black");
                Assert.That(fill.text, Is.EqualTo("Surface"));

                // Same text in a brand-new string instance (as FfxGame.MessageText returns every update): no rebuild
                Label firstBadge = badges[0];
                string freshCopy = new string(Swim.ToCharArray());
                view.ShowForTest(freshCopy, 400, 400, bare: true);
                Assert.That(view.KeyHintForTest(15, out var badgesAfter, out _), Is.True);
                Assert.That(badgesAfter[0], Is.SameAs(firstBadge),
                    "unchanged text in a new string must not tear down and rebuild key badges");

                // Tick updates badges on a device change without a new Render
                ButtonGlyphs.UseForTest(PromptDevice.Xbox);
                view.Tick(1f / 60f);
                Assert.That(Texts(badgesAfter), Is.EqualTo(new[] { "X", "A" }),
                    "Tick refreshes key badges immediately when the device changes");

                // Classic look applies the square classic badge style
                FFXU.Runtime.Looks.LiveLook.ResetForTest(classic: true, pinned: false);
                view.Tick(1f / 60f);
                panel.Layout();
                Assert.That(badgesAfter[0].resolvedStyle.borderTopLeftRadius, Is.EqualTo(0f).Within(0.01f),
                    "Classic look uses square key badges");
                Assert.That(badgesAfter[0].resolvedStyle.color.r, Is.GreaterThan(0.95f));
                Assert.That(badgesAfter[0].resolvedStyle.color.b, Is.GreaterThan(0.95f));

                // Hiding the window clears KeyHintForTest
                view.ShowForTest(null, 0, 0);
                Assert.That(view.KeyHintForTest(15, out _, out _), Is.False,
                    "a hidden window must not report an active key hint");
            }
            finally
            {
                FFXU.Runtime.Looks.LiveLook.ForgetForTest();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [TestCase(1600, 900, TestName = "BottomRightMargin_16x9_100pct")]
        [TestCase(985, 554, TestName = "BottomRightMargin_16x9_162pct")]
        [TestCase(2133, 900, TestName = "BottomRightMargin_21x9_100pct")]
        [TestCase(1600, 1200, TestName = "BottomRightMargin_4x3_100pct")]
        [TestCase(985, 738, TestName = "BottomRightMargin_4x3_162pct")]
        public void BottomRightSwimHintKeepsCleanEdgeMarginAcrossAspectsAndScales(int width, int height)
        {
            GameObject host = null;
            try
            {
                using var panel = new HintPanel(width, height);
                host = new GameObject("Swim hint placement test");
                var view = new MessageView(panel.Root, host.AddComponent<Ui>());
                view.ShowForTest(Swim, 400, 400, bare: true);
                panel.Layout();
                Assert.That(view.BoundsForTest(15, out var box, out var viewSize), Is.True);
                float rightGap = viewSize.x - box.xMax;
                float bottomGap = viewSize.y - box.yMax;
                Assert.That(rightGap, Is.InRange(20f, 40f), $"right margin at {width}x{height} (box={box})");
                Assert.That(bottomGap, Is.InRange(20f, 40f), $"bottom margin at {width}x{height} (box={box})");
                Assert.That(box.xMin, Is.GreaterThan(0f));
                Assert.That(box.yMin, Is.GreaterThan(0f));
            }
            finally
            {
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void EquipmentAeonsAndArenaRedrawOnDeviceChange()
        {
            ButtonGlyphs.UseForTest(PromptDevice.Keyboard);

            // 1. EquipmentModel.ChangeKey must change when device/bindings change so EquipmentPage redraws its hint
            var equipState = new FFXU.Runtime.UI.FieldMenu.EquipmentState
            {
                Flags = FFXU.Runtime.UI.FieldMenu.EquipmentState.FlagOpen,
                PlayerCount = 3,
            };
            ulong equipKeyKb = FFXU.Runtime.UI.FieldMenu.EquipmentModel.ChangeKey(equipState, -1, -1, false);
            ButtonGlyphs.UseForTest(PromptDevice.Xbox);
            ulong equipKeyXbox = FFXU.Runtime.UI.FieldMenu.EquipmentModel.ChangeKey(equipState, -1, -1, false);
            Assert.That(equipKeyXbox, Is.Not.EqualTo(equipKeyKb),
                "EquipmentModel.ChangeKey must include ButtonGlyphs.Version so the L1/R1 hint redraws on device switch");

            // 2. ExtraStyledPage.Key (Aeons) must change when device/bindings change so AeonsPage redraws its hints
            ButtonGlyphs.UseForTest(PromptDevice.Keyboard);
            var extraBuf = new byte[FFXU.Runtime.UI.FieldMenu.ExtraMenusState.WireBytes];
            ulong extraKeyKb = FFXU.Runtime.UI.FieldMenu.ExtraStyledPage.Key(extraBuf, extraBuf.Length, null, -1, 0, false, "en");
            ButtonGlyphs.UseForTest(PromptDevice.PlayStation);
            ulong extraKeyPs = FFXU.Runtime.UI.FieldMenu.ExtraStyledPage.Key(extraBuf, extraBuf.Length, null, -1, 0, false, "en");
            Assert.That(extraKeyPs, Is.Not.EqualTo(extraKeyKb),
                "ExtraStyledPage.Key must include ButtonGlyphs.Version so Aeons hints redraw on device switch");

            // 3. ArenaPage.ApplyWire must redraw its Back hint when ButtonGlyphs.Version changes even at same textVersion
            ButtonGlyphs.UseForTest(PromptDevice.Keyboard);
            var root = new VisualElement();
            var arena = new FFXU.Runtime.UI.Arena.ArenaPage(root, null);
            arena.Show(true);
            var wire = new byte[FFXU.Runtime.UI.Arena.ArenaState.HeaderBytes];
            wire[0] = (byte)'F'; wire[1] = (byte)'X'; wire[2] = (byte)'A'; wire[3] = (byte)'R';
            wire[4] = (byte)FFXU.Runtime.UI.Arena.ArenaState.WireVersion;
            wire[6] = (byte)(FFXU.Runtime.UI.Arena.ArenaState.FlagOpen | FFXU.Runtime.UI.Arena.ArenaState.FlagReady);
            wire[12] = 5; // Sbin = Help (no custom FooterHint)
            var resolver = new StubArenaText();
            arena.ApplyWire(wire, 1, 1, resolver);
            var hintLabel = root.Q<Label>(className: "arena-hint");
            Assert.That(hintLabel, Is.Not.Null);
            // lane B509: the footer is a hint: the label draws its keys as badges and keeps the text it names them in
            Assert.That(FFXU.Runtime.UI.Text.KeyRunLabel.ActiveForTest(hintLabel, out string arenaHint), Is.True);
            Assert.That(arenaHint, Does.Contain("[X]/[Esc]: Back"));

            ButtonGlyphs.UseForTest(PromptDevice.PlayStation);
            arena.ApplyWire(wire, 1, 1, resolver);
            Assert.That(FFXU.Runtime.UI.Text.KeyRunLabel.ActiveForTest(hintLabel, out arenaHint), Is.True);
            Assert.That(arenaHint, Does.Contain("[\u00d7]/[\u25cb]: Back"),
                "ArenaPage.ApplyWire must redraw its footer hint when ButtonGlyphs.Version changes (a pad's Back is its East button)");
        }

        private sealed class StubArenaText : FFXU.Runtime.UI.Arena.IArenaTextResolver
        {
            public string Raw(byte[] bytes) => System.Text.Encoding.UTF8.GetString(bytes);
        }

        /// <summary>An editor panel with the game's theme, sheet and font, laid out as a frame does.</summary>
        internal sealed class HintPanel : IDisposable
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

            internal HintPanel(int width, int height)
            {
                _owner = ScriptableObject.CreateInstance<PanelSettings>();
                var uiAsm = typeof(VisualElement).Assembly;
                var panelType = uiAsm.GetType("UnityEngine.UIElements.Panel");
                var create = panelType.GetMethod("CreateEditorPanel", Any, null,
                    new[] { typeof(ScriptableObject) }, null);
                _panel = create.Invoke(null, new object[] { _owner });
                var panelAsm = _panel.GetType();
                var phaseType = uiAsm.GetType("UnityEngine.UIElements.VisualTreeUpdatePhase");
                _updater = panelAsm.GetField("m_VisualTreeUpdater", Any).GetValue(_panel);
                _updatePhase = _updater.GetType().GetMethod("UpdateVisualTreePhase", Any, null,
                    new[] { phaseType }, null);
                _phaseStyles = Enum.Parse(phaseType, "Styles");
                _phaseLayout = Enum.Parse(phaseType, "Layout");
                _phaseTransform = Enum.Parse(phaseType, "TransformClip");
                Root = (VisualElement)panelAsm.GetProperty("visualTree", Any).GetValue(_panel);
                Root.AddToClassList("ui-game");
                Root.style.width = width;
                Root.style.height = height;
                var theme = Resources.Load<ThemeStyleSheet>("GameUiTheme");
                if (theme != null) Root.styleSheets.Add(theme);
                var sheet = Resources.Load<StyleSheet>("ffxu");
                Assert.That(sheet, Is.Not.Null, "the UI sheet is a resource");
                Root.styleSheets.Add(sheet);
                var font = Resources.Load<Font>("Lato-Regular");
                if (font != null)
                {
                    _font = FontAsset.CreateFontAsset(font);
                    if (_font != null)
                        Root.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromSDFFont(_font));
                }
            }

            /// <summary>
            /// Lane B403: the panel as the game draws a window of <paramref name="pixels"/> at the panel scale
            /// <paramref name="scale"/> (the Interface scale): its root covers the window in the panel's units (the
            /// pixels over the scale) and is scaled to the screen, as a panel's <c>PanelSettings.scale</c> does.
            /// </summary>
            internal void Window(Vector2Int pixels, float scale)
            {
                Root.style.width = pixels.x / scale;
                Root.style.height = pixels.y / scale;
                Root.style.scale = new StyleScale(new Scale(new Vector3(scale, scale, 1f)));
            }

            /// <summary>Styles, layout and clipping, twice, as a frame's panel update does.</summary>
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
    }
}
