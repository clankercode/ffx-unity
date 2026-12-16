// FFXU (lane B471, pause-map-white): EditMode tests for the Esc menu's room map once its texture is freed elsewhere.
// The owner's white box (reports 2026-12-16 16:28 and 16:29, Highroad · Agency, in a cutscene): while the Esc menu stood
// on a sub-page something else asked the room map for its still at another pixel size (the room map keeps one still, and
// frees it to make the new one), and the Home page's picture then held a destroyed texture. Back on Home found its box the
// size it had drawn for, so nothing asked again. The live check reproduces it (--selftest-pause-map: the still asked for at
// 278x168 while Settings is up, Back to Home, the map box's mean colour 0.996). Here the rail alone, with a made-up room and
// a draw that counts.
#nullable enable
using System;
using System.Reflection;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using FontAsset = UnityEngine.TextCore.Text.FontAsset;
using Object = UnityEngine.Object;

namespace FFXU.Tests.EditMode
{
    public sealed class PauseMapWhiteTests
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        [Test]
        public void AStillFreedWhileSettingsWasUpIsDrawnAgainBeforeHomeShowsIt()
        {
            using var rail = new Rail();
            Assert.That(rail.Draws, Is.EqualTo(1), "the open drew the room's map once");
            Assert.That(rail.View.Picture, Is.SameAs(rail.Stills[0]), "the picture shows it");

            rail.View.OnPage(true);                       // Settings: the rail stands aside
            Object.DestroyImmediate(rail.Stills[0]!);     // something asked the room map for the still at another size: this one is freed
            rail.View.OnPage(false);                      // Back to Home
            rail.Layout();
            rail.View.Tick(true);

            Assert.That(rail.Draws, Is.EqualTo(2), "Back on Home with its box as it drew for, the rail did not ask for its map again: "
                + "its picture shows a freed texture, which is the owner's white box");
            Assert.That(rail.View.PictureLost, Is.False, "the picture holds a texture that is gone");
            Assert.That(rail.View.Picture, Is.SameAs(rail.Stills[1]), "the picture shows the still drawn again");
            Assert.That(rail.View.MapShown, Is.True, "the room has a map, so its box is shown");
        }

        [Test]
        public void AStillFreedOnHomeItselfIsDrawnAgain()
        {
            // the same from the other makers of the still (a window resized by a pixel or two): nothing else changed on the page
            using var rail = new Rail();
            Object.DestroyImmediate(rail.Stills[0]!);
            rail.Layout();
            rail.View.Tick(true);
            Assert.That(rail.Draws, Is.EqualTo(2), "the rail asked for its map again");
            Assert.That(rail.View.Picture, Is.SameAs(rail.Stills[1]));
            Assert.That(rail.View.MapShown, Is.True);
        }

        [Test]
        public void AFreedStillOnTheSettingsPageIsAlreadyDrawnAgainWhenHomeComesBack()
        {
            // the rail's own tick is not called while Settings is up, so the first frame back on Home must not show it
            using var rail = new Rail();
            rail.View.OnPage(true);
            Object.DestroyImmediate(rail.Stills[0]!);
            rail.View.OnPage(false);
            rail.View.Tick(true); // the same frame: no layout pass in between
            Assert.That(rail.View.PictureLost, Is.False, "Home's first frame back shows a freed texture");
        }

        [Test]
        public void AFreedStillIsNeverDrawnFromAgainOnceTheMenuIsReopened()
        {
            // what the owner saw: closing and opening the menu again showed the map (this was right before the lane too)
            using var rail = new Rail();
            Object.DestroyImmediate(rail.Stills[0]!);
            rail.View.Show(new PlaceText("Highroad - Agency, Front - map 334 `mihn02`", "Play time 1:02:03", true, "/map/mihn/mihn02/"), false);
            rail.Layout();
            rail.View.Tick(true);
            Assert.That(rail.Draws, Is.EqualTo(2));
            Assert.That(rail.View.Picture, Is.SameAs(rail.Stills[1]));
        }

        // ---- what the live check judges ----

        [Test]
        public void AWhiteBoxIsAProblemHoweverTheFrameIsTurned()
        {
            Assert.That(PauseMapSelfTest.Judge(new PauseMapSelfTest.Reading(true, false, "live", 1f, 0f)), Does.StartWith("the map box is white"));
            Assert.That(PauseMapSelfTest.Judge(new PauseMapSelfTest.Reading(true, false, "live", 0f, 1f)), Does.StartWith("the map box is white"));
            Assert.That(PauseMapSelfTest.Judge(new PauseMapSelfTest.Reading(true, false, "live", PauseMapSelfTest.White, 0f)), Does.StartWith("the map box is white"),
                "a box as bright as the white line is white");
            Assert.That(PauseMapSelfTest.Judge(new PauseMapSelfTest.Reading(true, false, "live", 0.2f, 0.4f)), Is.Null, "a dark box is the room's map");
        }

        [Test]
        public void APictureWhoseTextureIsGoneIsAProblemUnlessItsBoxIsHidden()
        {
            Assert.That(PauseMapSelfTest.Judge(new PauseMapSelfTest.Reading(false, false, "its texture was destroyed under it", -1f, -1f)),
                Is.EqualTo("the rail's picture is not live (its texture was destroyed under it)"));
            Assert.That(PauseMapSelfTest.Judge(new PauseMapSelfTest.Reading(false, true, "its texture was destroyed under it", -1f, -1f)), Is.Null,
                "a room whose map never came shows no box, so nothing white");
        }

        [Test]
        public void TheBoxsColourIsReadFromEitherEndOfTheFrame()
        {
            // a frame 100 by 100, dark, with a white band where the map box is: rows 10 to 30 from the top
            var frame = new Texture2D(100, 100, TextureFormat.RGBA32, false);
            try
            {
                var px = new Color32[100 * 100];
                for (int i = 0; i < px.Length; i++) px[i] = new Color32(10, 20, 30, 255);
                for (int y = 70; y < 90; y++)       // the frame's rows count from the bottom: 100 - 1 - y, the band from the top
                    for (int x = 0; x < 100; x++) px[y * 100 + x] = new Color32(255, 255, 255, 255);
                frame.SetPixels32(px);
                frame.Apply();
                var (box, mirror, whole) = PauseMapSelfTest.Means(frame, new Rect(0, 10, 100, 20));
                Assert.That(box, Is.EqualTo(1f).Within(1e-4f), "rows from the top: the band");
                Assert.That(mirror, Is.EqualTo(20f / 255f).Within(2e-3f), "rows from the bottom: dark");
                Assert.That(whole, Is.EqualTo((42 * 20d + 7 * 255d) / 49 / 255).Within(1e-4), "the whole frame, sampled every 16 px: the band is one of 49 rows of samples");
                (box, mirror, whole) = PauseMapSelfTest.Means(frame, new Rect(0, 70, 100, 20));
                Assert.That(box, Is.EqualTo(20f / 255f).Within(2e-3f));
                Assert.That(mirror, Is.EqualTo(1f).Within(1e-4f), "the same band, read from the other end");
            }
            finally { Object.DestroyImmediate(frame); }
        }

        // ---- the rail on a panel that lays it out ----

        /// <summary>The Esc menu's rail with a room that has a map, on an editor panel; the map is a new texture each time it is
        /// asked for (<see cref="Stills"/>), so a still that is freed is told from the next one.</summary>
        internal sealed class Rail : IDisposable
        {
            private const int Width = 320, Height = 600;
            private readonly ScriptableObject _owner;
            private readonly object _panel, _updater;
            private readonly MethodInfo _updatePhase;
            private readonly object _phaseStyles, _phaseLayout, _phaseTransform;
            private readonly FontAsset? _font;
            private readonly Texture?[] _made = new Texture?[16];

            internal readonly PauseInfoView View;
            internal int Draws;
            internal Texture?[] Stills => _made;

            internal Rail()
            {
                _owner = ScriptableObject.CreateInstance<PanelSettings>();
                var uiAsm = typeof(VisualElement).Assembly;
                var panelType = uiAsm.GetType("UnityEngine.UIElements.Panel")!;
                var create = panelType.GetMethod("CreateEditorPanel", Any, null, new[] { typeof(ScriptableObject) }, null)!;
                _panel = create.Invoke(null, new object[] { _owner })!;
                var panelAsm = _panel.GetType();
                var phaseType = uiAsm.GetType("UnityEngine.UIElements.VisualTreeUpdatePhase")!;
                _updater = panelAsm.GetField("m_VisualTreeUpdater", Any)!.GetValue(_panel)!;
                _updatePhase = _updater.GetType().GetMethod("UpdateVisualTreePhase", Any, null, new[] { phaseType }, null)!;
                _phaseStyles = Enum.Parse(phaseType, "Styles");
                _phaseLayout = Enum.Parse(phaseType, "Layout");
                _phaseTransform = Enum.Parse(phaseType, "TransformClip");

                var root = (VisualElement)panelAsm.GetProperty("visualTree", Any)!.GetValue(_panel)!;
                root.style.width = 1280;
                root.style.height = 720;
                var font = Resources.Load<Font>("Lato-Regular");
                if (font != null)
                {
                    _font = FontAsset.CreateFontAsset(font);
                    if (_font != null) root.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromSDFFont(_font));
                }
                var rail = new VisualElement { name = "pc-rail" };
                rail.style.width = Width;
                rail.style.height = Height;
                var wordmark = new Label("FFXU") { name = "pc-wordmark" };
                wordmark.style.height = 28;
                rail.Add(wordmark);
                root.Add(rail);
                View = new PauseInfoView(rail, wordmark, (width, height) =>
                {
                    Draws++; // every ask, made or not (after the fix the picture's own keeper asks too)
                    if (Dry) return null;
                    var still = new Texture2D(4, 4, TextureFormat.RGBA32, false) { name = $"still {Draws - 1} ({width}x{height})" };
                    if (Draws - 1 < _made.Length) _made[Draws - 1] = still;
                    return still;
                });
                View.Show(new PlaceText("Highroad - Agency, Front - map 334 `mihn02`", "Play time 1:02:03 - Last saved 1 min ago", true, "/map/mihn/mihn02/"), false);
                Layout();
                View.Tick(false); // the open's own frame: the frame it goes into has no size yet
                Layout();
                View.Tick(true);
                Layout();
            }

            /// <summary>Before this is set the room's map comes; after it, the draw answers null (the map no longer comes).</summary>
            internal bool Dry;

            internal void Layout()
            {
                for (int pass = 0; pass < 3; pass++)
                {
                    _updatePhase.Invoke(_updater, new[] { _phaseStyles });
                    _updatePhase.Invoke(_updater, new[] { _phaseLayout });
                    _updatePhase.Invoke(_updater, new[] { _phaseTransform });
                }
            }

            public void Dispose()
            {
                if (_panel is IDisposable d) d.Dispose();
                if (_font != null) TextCoreTestFonts.Destroy(_font);
                LivePicture.Clear();
                for (int i = 0; i < _made.Length; i++)
                    if (_made[i] is { } still && still != null) Object.DestroyImmediate(still);
                Object.DestroyImmediate(_owner);
            }
        }
    }
}
