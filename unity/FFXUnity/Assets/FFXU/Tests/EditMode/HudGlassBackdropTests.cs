// FFXU (lane B402, battle-ui-polish): the boss bar's frosted glass is the menu's caustic glass (R3, B30): the same
// shared masked blur, the same look and radii, the same caustics mask, at half the screen's size (not a second,
// weaker 5-tap blur at a quarter), cached across frames.
using System.IO;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class HudGlassBackdropTests
    {
        [Test]
        public void BossBarGlassIsTheMenuGlassBlur()
        {
            // one blur in the game: the bar's glass records the shared masked blur, not a blur of its own
            string source = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU", "Runtime", "UI", "HudGlassBackdrop.cs"));
            Assert.That(source, Does.Contain("MaskedBlur.Record("), "the boss-bar glass records the shared masked blur");
            Assert.That(source, Does.Not.Contain("\"PcMenuBlur\""), "no second, weaker blur shader");
            Assert.That(source, Does.Contain("new CausticGlass()"), "the menu's caustics drive the bar's blur as they drive the menu's");

            var menu = new MenuBackgroundSettings();
            var hud = HudGlassBackdrop.BlurFor(menu);
            var look = menu.Glass.Blur;
            Assert.That(hud.MinRadius, Is.EqualTo(look.MinRadius), "the menu glass's sharp radius");
            Assert.That(hud.MaxRadius, Is.EqualTo(look.MaxRadius), "the menu glass's blurred radius");
            Assert.That(hud.Polarity, Is.EqualTo(look.Polarity));
            Assert.That(hud.Light, Is.EqualTo(look.Light), "the caustics' trace of light");
            Assert.That(hud.Refraction, Is.EqualTo(look.Refraction));

            // a tuned menu look carries over (the Developer page's look, or --menu-glass)
            var tuned = menu.Glass; tuned.Blur.MaxRadius = 20f; tuned.Blur.MinRadius = 6f;
            menu.Glass = tuned;
            hud = HudGlassBackdrop.BlurFor(menu);
            Assert.That(hud.MaxRadius, Is.EqualTo(20f));
            Assert.That(hud.MinRadius, Is.EqualTo(6f));

            // the same blur on the screen: the composite's radii and pyramid depth match the menu's for one picture
            foreach (var (w, h) in new[] { (1920, 1080), (2394, 1347), (1280, 720) })
            {
                MaskedBlur.Compute(look, w, h, true, true, out var menuU, out int menuLevels);
                MaskedBlur.Compute(HudGlassBackdrop.BlurFor(new MenuBackgroundSettings()), w, h, true, true, out var hudU, out int hudLevels);
                Assert.That(hudU.Blur, Is.EqualTo(menuU.Blur), $"{w}x{h}: radii in screen pixels");
                Assert.That(hudLevels, Is.EqualTo(menuLevels), $"{w}x{h}: pyramid depth");
            }
        }

        // Lane B429 (boss-bars-aeons): the bar's glass is drawn as a textured mesh whose colour is multiplied by the
        // sampled texel, alpha included. The blur used to keep the frame's alpha, which is whatever the game's and
        // the effects' last writes left (not coverage): where it was low (a wing, an overdrive's glow disc, snow
        // behind Yenke) the glass went see-through and the near-black backing under the bar showed, in the shape
        // of what was behind. The glass's texels are opaque, for every bar and sub-bar and every picture size.
        [Test]
        public void BossBarGlassSamplesAnOpaqueBlurNotTheFramesAlpha()
        {
            var menu = new MenuBackgroundSettings();
            var hud = HudGlassBackdrop.BlurFor(menu);
            Assert.That(hud.Opaque, Is.True, "the bar glass's blur is opaque");
            var tuned = menu.Glass; tuned.Blur.MaxRadius = 20f; menu.Glass = tuned;
            Assert.That(HudGlassBackdrop.BlurFor(menu).Opaque, Is.True, "a tuned menu look keeps the bar glass opaque");
            Assert.That(menu.Glass.Blur.Opaque, Is.False, "the menu's own glass is drawn whole and keeps its alpha");

            foreach (var (w, h) in new[] { (1920, 1080), (2460, 1343), (2725, 1343), (1280, 720) })
            {
                MaskedBlur.Compute(hud, w, h, true, true, out var u, out _);
                Assert.That(u.Dither.z, Is.EqualTo(1f), $"{w}x{h}: the composite writes alpha 1");
                MaskedBlur.Compute(menu.Glass.Blur, w, h, true, true, out var m, out _);
                Assert.That(m.Dither.z, Is.EqualTo(0f), $"{w}x{h}: the menu's blur keeps the source's alpha");
            }

            string shader = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU", "Runtime", "Look", "MaskedBlur", "Resources", "MaskedBlur.shader"));
            Assert.That(shader, Does.Contain("_MbDither.z > 0 ? 1"), "the composite pass reads the opaque flag");
        }

        [Test]
        public void BossBarGlassTargetIsHalfTheScreenNotAQuarter()
        {
            foreach (var (w, h) in new[] { (1920, 1080), (2394, 1347), (1280, 720), (3840, 2160) })
            {
                var size = HudGlassBackdrop.TargetSize(w, h);
                Assert.That(size.x, Is.EqualTo(Mathf.Max(4, w / 2)), $"{w}x{h} width");
                Assert.That(size.y, Is.EqualTo(Mathf.Max(4, h / 2)), $"{w}x{h} height");
            }
            Assert.That(HudGlassBackdrop.TargetSize(4, 4), Is.EqualTo(new Vector2Int(4, 4)), "never below 4 pixels");
        }
    }
}
