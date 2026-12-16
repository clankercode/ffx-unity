// FFXU (lane B471, pause-map-white): EditMode tests for the one door every UI picture fed by a RenderTexture goes through.
// The editor runs these without a graphics device, where no RenderTexture is ever created: a destroyed texture is the
// lost one here, and a released one is stood in for by LivePicture.ResourceLive.
#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace FFXU.Tests.EditMode
{
    public sealed class LivePictureTests
    {
        private const double T0 = 1000;
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private Texture2D? _a, _b;

        [SetUp]
        public void SetUp()
        {
            LivePicture.Clear();
            LivePicture.ResourceLive = null;
            _a = new Texture2D(4, 4, TextureFormat.RGBA32, false) { name = "a" };
            _b = new Texture2D(4, 4, TextureFormat.RGBA32, false) { name = "b" };
            _board = new Board();
        }
        private Board? _board;

        /// <summary>The element on the board, as every picture sits in a panel in the game: <see cref="LivePicture"/> asks
        /// a picture's maker again only for an element that is in one.</summary>
        private T On<T>(T element) where T : VisualElement => _board!.Add(element);

        /// <summary>The texture the element is given to draw, as a plain reference: one that is gone is null to Unity,
        /// and so here. (An element whose texture went is hidden by <see cref="LivePicture"/>, which is what keeps it
        /// from drawing: its visibility is what the tests read.)</summary>
        private static Texture? Drawn(Image image) => image.image == null ? null : image.image;

        /// <summary>True when no hiding of this class is left on the element: its inline visibility is its owner's own
        /// again (a value set inline has no keyword; an unset one reads as Null here).</summary>
        private static bool OwnVisibilityOnly(VisualElement element)
        {
            var set = element.style.visibility;
            return set.keyword != StyleKeyword.Undefined || set.value != Visibility.Hidden;
        }

        [TearDown]
        public void TearDown()
        {
            LivePicture.Clear();
            LivePicture.ResourceLive = null;
            _board?.Dispose();
            _board = null;
            if (_a != null) Object.DestroyImmediate(_a);
            if (_b != null) Object.DestroyImmediate(_b);
        }

        [Test]
        public void ALivePictureIsLeftAlone()
        {
            var image = On(new Image());
            int draws = 0;
            Assert.That(LivePicture.Show(image, _a, () => { draws++; return _b; }), Is.True, "a live texture is shown");
            for (int i = 0; i < 30; i++) LivePicture.Tick(T0 + i * .1);
            Assert.That(draws, Is.EqualTo(0), "nothing asked for a live picture");
            Assert.That(image.image, Is.SameAs(_a));
            Assert.That(OwnVisibilityOnly(image), Is.True, "never hidden");
        }

        [Test]
        public void APictureWhoseTextureIsDestroyedIsHiddenAndDrawnAgainAtOnce()
        {
            var image = On(new Image());
            int draws = 0;
            LivePicture.Show(image, _a, () => { draws++; return _b; });
            Object.DestroyImmediate(_a);
            LivePicture.Tick(T0);
            Assert.That(draws, Is.EqualTo(1), "asked for again in the same call");
            Assert.That(image.image, Is.SameAs(_b), "the picture drawn again is on it");
            Assert.That(OwnVisibilityOnly(image), Is.True, "shown again: no visibility of this class's is left");
            LivePicture.Tick(T0 + 1);
            Assert.That(draws, Is.EqualTo(1), "live again: asked no more");
        }

        [Test]
        public void APictureWhoseTextureIsReleasedIsHiddenAndDrawnAgainAtOnce()
        {
            LivePicture.ResourceLive = _ => false; // a RenderTexture whose graphics resource was released
            var released = new RenderTexture(4, 4, 0);
            try
            {
                Assert.That(LivePicture.Live(released), Is.False);
                var image = On(new Image());
                LivePicture.Show(image, released, () => _b);
                Object.DestroyImmediate(released);
                LivePicture.Tick(T0);
                Assert.That(image.image, Is.SameAs(_b));
            }
            finally { Object.DestroyImmediate(released); }
        }

        [Test]
        public void ATextureThatIsNotLiveIsNeverPutOnAnElement()
        {
            // a RenderTexture without its graphics resource (a destroyed one is null to the engine: an owner handing it
            // shows nothing on purpose)
            LivePicture.ResourceLive = _ => false;
            var gone = new RenderTexture(4, 4, 0);
            try
            {
                var image = On(new Image());
                Assert.That(LivePicture.Show(image, gone, () => _b), Is.False, "not one to draw from");
                Assert.That(Drawn(image), Is.Null, "nothing put on it");
                Assert.That(image.style.visibility.value, Is.EqualTo(Visibility.Hidden), "hidden: no empty sampler drawn");
                LivePicture.Tick(T0);
                Assert.That(Drawn(image), Is.SameAs(_b), "its owner's draw shows it again");
                Assert.That(OwnVisibilityOnly(image), Is.True);
            }
            finally { Object.DestroyImmediate(gone); }
        }

        [Test]
        public void WithoutAWayToDrawAgainThePictureStaysHidden()
        {
            var image = On(new Image());
            LivePicture.Show(image, _a); // no redraw: only its maker's next frame can bring one
            Object.DestroyImmediate(_a);
            for (int i = 0; i < 30; i++) LivePicture.Tick(T0 + i * .1);
            Assert.That(Drawn(image), Is.Null);
            Assert.That(image.style.visibility.value, Is.EqualTo(Visibility.Hidden));
            LivePicture.Show(image, _b); // the maker's next frame
            Assert.That(Drawn(image), Is.SameAs(_b));
            Assert.That(OwnVisibilityOnly(image), Is.True);
        }

        [Test]
        public void APictureIsAskedForAgainHalfASecondApartADozenTimesAtMost()
        {
            var image = On(new Image());
            int draws = 0;
            LivePicture.Show(image, _a, () => { draws++; return null; }); // the room's map no longer comes
            Object.DestroyImmediate(_a);
            for (int i = 0; i <= 60; i++) LivePicture.Tick(T0 + i * .1);
            Assert.That(draws, Is.EqualTo(LivePicture.Retries), "at once, then every half second, a dozen times");
            Assert.That(image.style.visibility.value, Is.EqualTo(Visibility.Hidden), "then left hidden, never white");
            for (int i = 61; i <= 600; i++) LivePicture.Tick(T0 + i * .1);
            Assert.That(draws, Is.EqualTo(LivePicture.Retries), "and never again until its owner brings one");
        }

        [Test]
        public void TheSameDeadTextureBroughtAgainEveryFrameIsNotANewStart()
        {
            LivePicture.ResourceLive = _ => false;
            var released = new RenderTexture(4, 4, 0);
            try
            {
                var image = On(new Image());
                int draws = 0;
                for (int i = 0; i <= 60; i++)
                {
                    LivePicture.Show(image, released, () => { draws++; return null; }); // a maker whose picture stays released, each frame
                    LivePicture.Tick(T0 + i * .1);
                }
                Assert.That(draws, Is.EqualTo(LivePicture.Retries), "a dozen asks for that texture, not a dozen a frame");
                LivePicture.ResourceLive = _ => true;
                LivePicture.Show(image, released); // live again: shown
                Assert.That(Drawn(image), Is.SameAs(released));
                Assert.That(OwnVisibilityOnly(image), Is.True);
            }
            finally { Object.DestroyImmediate(released); }
        }

        [Test]
        public void AClearedPictureIsNotWatched()
        {
            var image = On(new Image());
            int draws = 0;
            LivePicture.Show(image, _a, () => { draws++; return _b; });
            Assert.That(LivePicture.Show(image, null), Is.False, "null takes the picture off");
            Assert.That(image.image, Is.Null);
            LivePicture.Tick(T0);
            Assert.That(draws, Is.EqualTo(0), "the owner shows nothing on purpose: nothing is asked for");
        }

        [Test]
        public void AnOwnersOwnVisibilityIsKept()
        {
            var own = On(new Image());
            own.style.visibility = Visibility.Hidden;
            LivePicture.Show(own, _a, () => _b);
            Object.DestroyImmediate(_a);
            LivePicture.Tick(T0);
            Assert.That(own.style.visibility.value, Is.EqualTo(Visibility.Hidden), "the owner hid it: it stays hidden");

            var shown = On(new Image());
            shown.style.visibility = Visibility.Visible;
            LivePicture.Show(shown, _b, () => null);
            Object.DestroyImmediate(_b);
            LivePicture.Tick(T0);
            Assert.That(shown.style.visibility.value, Is.EqualTo(Visibility.Hidden), "hidden while its texture is gone");
            _b = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            LivePicture.Show(shown, _b); // the maker's next frame brings one
            Assert.That(shown.style.visibility.value, Is.EqualTo(Visibility.Visible), "the owner's own inline Visible is set again");
        }

        [Test]
        public void AnElementWithItsOwnWayOfShowingATextureGoesThroughTheSameDoor()
        {
            // an element's background picture (the Esc menu's blurred backdrop, a loading screen's art)
            var element = On(new VisualElement());
            var put = new List<Texture?>();
            LivePicture.Show(element, _a, t => put.Add(t), () => _b);
            Assert.That(put, Is.EqualTo(new Texture?[] { _a }));
            Object.DestroyImmediate(_a);
            LivePicture.Tick(T0);
            Assert.That(put, Is.EqualTo(new Texture?[] { _a, null, _b }), "nothing while it is gone, then the texture drawn again");
            Assert.That(OwnVisibilityOnly(element), Is.True);
        }

        [Test]
        public void AMeshElementIsHiddenWhileItsTextureIsGoneAndShownByItsNextLiveOne()
        {
            var element = On(new VisualElement()); // one that draws its own mesh with the texture
            int asks = 0;
            LivePicture.Watch(element, _a, () => { asks++; return null; });
            Assert.That(OwnVisibilityOnly(element), Is.True);
            Object.DestroyImmediate(_a);
            LivePicture.Tick(T0);
            Assert.That(asks, Is.EqualTo(1), "its owner was asked to draw again");
            Assert.That(element.style.visibility.value, Is.EqualTo(Visibility.Hidden), "hidden meanwhile: its mesh shows nothing white");
            LivePicture.Watch(element, _b);
            Assert.That(OwnVisibilityOnly(element), Is.True, "a live texture shows it again");
            LivePicture.Watch(element, null);
            Assert.That(OwnVisibilityOnly(element), Is.True);
        }

        [Test]
        public void APictureOutOfAPanelIsAskedAgainTheMomentItIsBackInOne()
        {
            // the Esc menu shut: the rail is out of the panel, and the warmer may be keeping the still for another page
            var holder = new VisualElement();
            var image = On(new Image());
            int draws = 0;
            LivePicture.Show(image, _a, () => { draws++; return _b; });
            holder.Add(image); // takes it out of the board's panel
            Assert.That(image.panel, Is.Null);
            Object.DestroyImmediate(_a);
            for (int i = 0; i < 30; i++) LivePicture.Tick(T0 + i * .1);
            Assert.That(draws, Is.EqualTo(0), "out of a panel: not asked, its maker may be keeping the still for the page that opens next");
            Assert.That(Drawn(image), Is.Null, "but nothing white is left on it");
            Assert.That(image.style.visibility.value, Is.EqualTo(Visibility.Hidden));
            _board!.Add(image);
            Assert.That(draws, Is.EqualTo(1), "back in a panel: asked at once");
            Assert.That(Drawn(image), Is.SameAs(_b));
            Assert.That(OwnVisibilityOnly(image), Is.True);
        }

        [Test]
        public void AnEachFrameCallWithTheSameLivePictureTouchesNothing()
        {
            var element = On(new VisualElement());
            int puts = 0;
            Action<Texture?> put = _ => puts++;
            LivePicture.Show(element, _a, put);
            Assert.That(puts, Is.EqualTo(1), "put once");
            for (int i = 0; i < 30; i++) Assert.That(LivePicture.Show(element, _a, put), Is.True);
            Assert.That(puts, Is.EqualTo(1), "the movie's picture, the model previews: nothing is set again, nothing is dirtied");
        }

        [Test]
        public void TheSameLivePictureAskedForByItsOwnerEachFrameStaysShown()
        {
            var image = On(new Image());
            for (int i = 0; i <= 12; i++) { LivePicture.Show(image, _a); LivePicture.Tick(T0 + i); }
            Assert.That(image.image, Is.SameAs(_a));
            Assert.That(OwnVisibilityOnly(image), Is.True);
        }

        [Test]
        public void APictureMadeLiveAgainByItsMakerIsShownAgainUnasked()
        {
            // a RenderTexture released by its maker and created anew, or one that had no resource yet when it was put on
            LivePicture.ResourceLive = _ => false;
            var released = new RenderTexture(4, 4, 0);
            try
            {
                var image = On(new Image());
                int draws = 0;
                LivePicture.Show(image, released, () => { draws++; return _b; });
                Assert.That(Drawn(image), Is.Null, "not live: nothing on it");
                Assert.That(image.style.visibility.value, Is.EqualTo(Visibility.Hidden));
                LivePicture.ResourceLive = _ => true;
                LivePicture.Tick(T0);
                Assert.That(Drawn(image), Is.SameAs(released), "live again: shown again");
                Assert.That(OwnVisibilityOnly(image), Is.True);
                Assert.That(draws, Is.EqualTo(0), "nobody was asked for it");
            }
            finally { Object.DestroyImmediate(released); }
        }

        [Test]
        public void LettingAnElementGoEndsItsAsks()
        {
            var image = On(new Image());
            int draws = 0;
            LivePicture.Show(image, _a, () => { draws++; return _b; });
            Assert.That(LivePicture.Count, Is.EqualTo(1));
            Object.DestroyImmediate(_a);
            LivePicture.Tick(T0);
            Assert.That(draws, Is.EqualTo(1), "asked once, while it was still kept");
            LivePicture.Unbind(image); // hidden by this class: its element is shown its own way again
            Assert.That(OwnVisibilityOnly(image), Is.True);
            Assert.That(LivePicture.Count, Is.EqualTo(0));
            LivePicture.Tick(T0 + 1);
            Assert.That(draws, Is.EqualTo(1), "let go: not asked for again");
            LivePicture.Unbind(image); // twice: nothing
        }

        [Test]
        public void AtTheSlotLimitThoseOutOfAPanelAreForgotten()
        {
            var holder = new VisualElement();
            var away = On(new Image());
            int draws = 0;
            LivePicture.Show(away, _a, () => { draws++; return _b; });
            holder.Add(away); // its menu shut
            var kept = On(new Image());
            LivePicture.Show(kept, _a);
            int before = LivePicture.Count;
            for (int i = 0; i < LivePicture.MaxSlots; i++) LivePicture.Show(On(new Image()), _a);
            Assert.That(LivePicture.Count, Is.LessThan(before + LivePicture.MaxSlots), "the one out of a panel is let go, not kept for good");
            Object.DestroyImmediate(_a);
            LivePicture.Tick(T0);
            Assert.That(draws, Is.EqualTo(0), "not asked for again");
            Assert.That(Drawn(kept), Is.Null, "the one in a panel is still kept");
        }

        [Test]
        public void LiveTellsATextureThatCanBeDrawnFrom()
        {
            Assert.That(LivePicture.Live(null), Is.False);
            Assert.That(LivePicture.Live(_a), Is.True, "a Texture2D");
            var gone = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            Object.DestroyImmediate(gone);
            Assert.That(LivePicture.Live(gone), Is.False, "a destroyed one is null to the engine, and to this");
            var rt = new RenderTexture(4, 4, 0);
            try
            {
                LivePicture.ResourceLive = _ => true;
                Assert.That(LivePicture.Live(rt), Is.True, "a RenderTexture with its graphics resource");
                LivePicture.ResourceLive = _ => false;
                Assert.That(LivePicture.Live(rt), Is.False, "a released one");
            }
            finally { Object.DestroyImmediate(rt); }
        }

        [Test]
        public void ClearingEverySlotShowsEachElementItsOwnWayAgain()
        {
            // the panel's own end lets every picture go: an element this class hid is not left hidden with nobody to show it
            var image = On(new Image());
            LivePicture.Show(image, _a);
            Object.DestroyImmediate(_a);
            LivePicture.Tick(T0);
            Assert.That(image.style.visibility.value, Is.EqualTo(Visibility.Hidden), "hidden while its texture was gone");
            LivePicture.Clear();
            Assert.That(OwnVisibilityOnly(image), Is.True, "let go: no hiding of this class's is left on it");
            LivePicture.Show(image, _b); // its owner shows a picture again: a new slot
            Assert.That(Drawn(image), Is.SameAs(_b));
            Assert.That(OwnVisibilityOnly(image), Is.True);
        }

        [Test]
        public void APictureShownAgainAfterItsDozenAsksIsAskedForAgainWhenItGoesOnceMore()
        {
            // its dozen ran out while it was gone; then its maker made the same texture live again (released, made anew)
            LivePicture.ResourceLive = _ => false;
            var released = new RenderTexture(4, 4, 0);
            try
            {
                var image = On(new Image());
                int asks = 0;
                Assert.That(LivePicture.Show(image, released, () => { asks++; return null; }), Is.False);
                for (int i = 0; i <= 60; i++) LivePicture.Tick(T0 + i * .1);
                Assert.That(asks, Is.EqualTo(LivePicture.Retries), "the dozen, then no more while it stayed gone");
                LivePicture.ResourceLive = _ => true;
                LivePicture.Tick(T0 + 7);
                Assert.That(Drawn(image), Is.SameAs(released), "shown again, unasked");
                LivePicture.ResourceLive = _ => false;
                LivePicture.Tick(T0 + 8);
                Assert.That(image.style.visibility.value, Is.EqualTo(Visibility.Hidden), "hidden again at once");
                Assert.That(asks, Is.EqualTo(LivePicture.Retries + 1), "asked again at once: the dozen is for each time it is lost");
                // live again and gone again inside the same half second: one ask in that half second, as ever
                LivePicture.ResourceLive = _ => true;
                LivePicture.Tick(T0 + 8.1);
                LivePicture.ResourceLive = _ => false;
                LivePicture.Tick(T0 + 8.2);
                Assert.That(asks, Is.EqualTo(LivePicture.Retries + 1), "no second ask inside the half second");
                LivePicture.Tick(T0 + 8.6);
                Assert.That(asks, Is.EqualTo(LivePicture.Retries + 2), "the next one, half a second after the last");
                Assert.That(LivePicture.Show(image, released, () => { asks++; return null; }), Is.False, "the same dead texture each frame: no new start");
                Assert.That(asks, Is.EqualTo(LivePicture.Retries + 2));
            }
            finally { Object.DestroyImmediate(released); }
        }

        [Test]
        public void AnOwnersEachFrameCallWithTheSamePictureAllocatesNothing()
        {
            // the movie's picture each frame, the model previews while they are shown: Show with an Image, with an owner's
            // own way, Watch, Check and the frame's Tick, all with nothing changed. (The first Show of an Image makes its
            // one closure with its slot: a lambda inside Show itself had its closure object made at every call.)
            var image = On(new Image());
            var element = On(new VisualElement());
            Action<Texture?> put = _ => { };
            Func<Texture?> redraw = () => _b;
            LivePicture.Show(image, _a, redraw);
            LivePicture.Show(element, _a, put, redraw);
            LivePicture.Watch(element, _a, redraw);
            Allocations.None("LivePicture's each-frame calls with the same live picture", () =>
            {
                for (int i = 0; i < 100; i++)
                {
                    LivePicture.Show(image, _a, redraw);
                    LivePicture.Show(element, _a, put, redraw);
                    LivePicture.Watch(element, _a, redraw);
                    LivePicture.Check(image);
                    LivePicture.Tick(T0 + i * .01);
                }
            });
        }

        [Test]
        public void TheEscMenusRailWhenItsMapNoLongerComes()
        {
            using var rail = new PauseMapWhiteTests.Rail();
            rail.Dry = true;
            Object.DestroyImmediate(rail.Stills[0]!);
            rail.Layout();
            rail.View.Tick(true); // the rail's own tick: the picture is taken off, and the map is asked for again, as at an open
            rail.Layout();
            Assert.That(rail.Draws, Is.EqualTo(2), "asked for again at once");
            Assert.That(rail.View.Picture == null, Is.True, "nothing live on the picture");
            Assert.That(rail.View.PictureVisible, Is.False, "hidden while the map is waited for: never a white box");
            double now = Time.realtimeSinceStartupAsDouble;
            for (int i = 1; i <= 40; i++) { LivePicture.Tick(now + i * LivePicture.RetrySeconds); rail.View.Tick(true); }
            Assert.That(rail.Draws, Is.EqualTo(2), "the rail has its own clock for asking again (half a second apart, a dozen times at most): nothing more in an instant");
            Assert.That(rail.View.PictureVisible, Is.False, "still hidden");

            rail.Dry = false;
            rail.View.Show(new PlaceText("Highroad - Agency, Front - map 334 `mihn02`", "Play time 1:02:03", true, "/map/mihn/mihn02/"), false); // opened again
            rail.Layout();
            rail.View.Tick(true);
            rail.Layout();
            Assert.That(rail.View.PictureVisible, Is.True);
            Assert.That(rail.View.PictureLost, Is.False);
        }

        /// <summary>An editor panel with a root, as the game's panel: elements added to it are in a panel.</summary>
        internal sealed class Board : IDisposable
        {
            private readonly ScriptableObject _owner;
            private readonly object _panel;
            private readonly VisualElement _root;

            internal Board()
            {
                _owner = ScriptableObject.CreateInstance<PanelSettings>();
                var uiAsm = typeof(VisualElement).Assembly;
                var panelType = uiAsm.GetType("UnityEngine.UIElements.Panel")!;
                var create = panelType.GetMethod("CreateEditorPanel", Any, null, new[] { typeof(ScriptableObject) }, null)!;
                _panel = create.Invoke(null, new object[] { _owner })!;
                _root = (VisualElement)panelType.GetProperty("visualTree", Any)!.GetValue(_panel)!;
                _root.style.width = 1280;
                _root.style.height = 720;
            }

            internal T Add<T>(T element) where T : VisualElement
            {
                _root.Add(element);
                return element;
            }

            public void Dispose()
            {
                if (_panel is IDisposable d) d.Dispose();
                Object.DestroyImmediate(_owner);
            }
        }
    }
}
