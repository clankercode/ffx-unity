using System;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.Looks.Upscale;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class UpscalerTests
    {
        [Test]
        public void DefaultsAndClampingHandleOutOfRangeValues()
        {
            var s = new UpscaleSettings
            {
                Kind = (UpscalerKind)99,
                Sharpness = float.NaN,
                Anime4kQuality = (Anime4kVariant)(-3),
                Scope = (UpscaleScope)42,
            };
            s.Clamp();
            Assert.That(s.Kind, Is.EqualTo(UpscaleSettings.DefaultKind));
            Assert.That(s.Sharpness, Is.EqualTo(UpscaleSettings.DefaultSharpness));
            Assert.That(s.Anime4kQuality, Is.EqualTo(Anime4kVariant.Fast));
            Assert.That(s.Scope, Is.EqualTo(UpscaleScope.MoviesOnly));

            s.Sharpness = 5f;
            s.Clamp();
            Assert.That(s.Sharpness, Is.EqualTo(1f));

            s.Sharpness = -2f;
            s.Clamp();
            Assert.That(s.Sharpness, Is.EqualTo(0f));
        }

        [Test]
        public void ParsesCommandLineOverridesWithoutMutatingBaseSettings()
        {
            var saved = new UpscaleSettings
            {
                Kind = UpscalerKind.Lanczos,
                Sharpness = 0.5f,
                Anime4kQuality = Anime4kVariant.Fast,
                Scope = UpscaleScope.MoviesOnly,
            };

            var run = saved.WithOverrides(
                name => name switch
                {
                    "upscaler" => "fsr1",
                    "upscaler-sharpness" => "0.92",
                    _ => null,
                },
                flag => flag == "upscale-game");

            Assert.That(run.Kind, Is.EqualTo(UpscalerKind.Fsr1));
            Assert.That(run.Sharpness, Is.EqualTo(0.92f).Within(1e-5f));
            Assert.That(run.Scope, Is.EqualTo(UpscaleScope.MoviesAndGame));
            // Original stays untouched.
            Assert.That(saved.Kind, Is.EqualTo(UpscalerKind.Lanczos));
            Assert.That(saved.Sharpness, Is.EqualTo(0.5f));
            Assert.That(saved.Scope, Is.EqualTo(UpscaleScope.MoviesOnly));
        }

        [Test]
        public void ParsesAnime4kVariantsAndExplicitScopeOff()
        {
            var saved = new UpscaleSettings { Scope = UpscaleScope.MoviesAndGame };

            var runM = saved.WithOverrides(
                name => name switch
                {
                    "upscaler" => "anime4k-m",
                    "upscale-game" => "off",
                    _ => null,
                },
                _ => false);

            Assert.That(runM.Kind, Is.EqualTo(UpscalerKind.Anime4k));
            Assert.That(runM.Anime4kQuality, Is.EqualTo(Anime4kVariant.Quality));
            Assert.That(runM.Scope, Is.EqualTo(UpscaleScope.MoviesOnly));

            var runNis = saved.WithOverrides(
                name => name == "upscaler" ? "nis" : name == "upscaler-variant" ? "fast" : null,
                _ => false);
            Assert.That(runNis.Kind, Is.EqualTo(UpscalerKind.Nis));
            Assert.That(runNis.Anime4kQuality, Is.EqualTo(Anime4kVariant.Fast));
        }

        [Test]
        public void SelectionRulesGateMoviesAndGame()
        {
            var off = new UpscaleSettings { Kind = UpscalerKind.Off, Scope = UpscaleScope.MoviesAndGame };
            Assert.That(off.AppliesToMovies, Is.False);
            Assert.That(off.AppliesToGame, Is.False);

            var moviesOnly = new UpscaleSettings();
            Assert.That(moviesOnly.Kind, Is.EqualTo(UpscalerKind.Fsr1));
            Assert.That(moviesOnly.AppliesToMovies, Is.True);
            Assert.That(moviesOnly.AppliesToGame, Is.False, "the default leaves the game untouched");

            foreach (UpscalerKind kind in Enum.GetValues(typeof(UpscalerKind)))
            {
                var both = new UpscaleSettings { Kind = kind, Scope = UpscaleScope.MoviesAndGame };
                Assert.That(both.AppliesToGame, Is.EqualTo(kind != UpscalerKind.Off), kind.ToString());
            }

            // The game pass only runs below 100% render scale: same size or a downscale is a passthrough.
            Assert.That(UpscaleSettings.ShouldUpscale(1920, 1080, 1920, 1080), Is.False);
            Assert.That(UpscaleSettings.ShouldUpscale(960, 540, 1920, 1080), Is.True);
            Assert.That(UpscaleSettings.ShouldUpscale(1920, 1079, 1920, 1080), Is.True);
            Assert.That(UpscaleSettings.ShouldUpscale(0, 0, 1920, 1080), Is.False);
        }

        [Test]
        public void OptionVisibilityMatchesEachUpscaler()
        {
            Assert.That(UpscaleSettings.UsesSharpness(UpscalerKind.Off), Is.False);
            Assert.That(UpscaleSettings.UsesSharpness(UpscalerKind.Lanczos), Is.False);
            Assert.That(UpscaleSettings.UsesSharpness(UpscalerKind.Fsr1), Is.True);
            Assert.That(UpscaleSettings.UsesSharpness(UpscalerKind.Nis), Is.True);
            Assert.That(UpscaleSettings.UsesSharpness(UpscalerKind.Anime4k), Is.False);

            Assert.That(UpscaleSettings.UsesAnime4kVariant(UpscalerKind.Anime4k), Is.True);
            Assert.That(UpscaleSettings.UsesAnime4kVariant(UpscalerKind.Fsr1), Is.False);
            Assert.That(UpscaleSettings.UsesAnime4kVariant(UpscalerKind.Nis), Is.False);
        }

        [Test]
        public void MovieTargetSizePreservesSixteenByNineAspect()
        {
            Assert.That(UpscaleSettings.MovieTargetSize(1920, 1080), Is.EqualTo(new Vector2Int(1920, 1080)));
            Assert.That(UpscaleSettings.MovieTargetSize(2560, 1440), Is.EqualTo(new Vector2Int(2560, 1440)));
            // Ultrawide 21:9 (2560x1080) fits 1920x1080 inside.
            Assert.That(UpscaleSettings.MovieTargetSize(2560, 1080), Is.EqualTo(new Vector2Int(1920, 1080)));
            // 4:3 (1600x1200) fits 1600x900 inside.
            Assert.That(UpscaleSettings.MovieTargetSize(1600, 1200), Is.EqualTo(new Vector2Int(1600, 900)));
            // Windowed 1861x1024 rounds to 1820x1024 (matching MovieView.Resize for 1:1 presentation).
            Assert.That(UpscaleSettings.MovieTargetSize(1861, 1024), Is.EqualTo(new Vector2Int(1820, 1024)));

            Assert.That(UpscaleSettings.ShouldUpscale(1280, 720, 1920, 1080), Is.True);
            Assert.That(UpscaleSettings.ShouldUpscale(1280, 720, 1280, 720), Is.False);
            Assert.That(UpscaleSettings.ShouldUpscale(1280, 720, 640, 360), Is.False);

            // Anime4K stops at 2x when target matches 2*src exactly, and resamples otherwise.
            Assert.That(UpscaleSettings.Anime4kNeedsResample(1280, 720, 2560, 1440), Is.False);
            Assert.That(UpscaleSettings.Anime4kNeedsResample(960, 540, 1920, 1080), Is.False);
            Assert.That(UpscaleSettings.Anime4kNeedsResample(1280, 720, 1920, 1080), Is.True);
            Assert.That(UpscaleSettings.Anime4kNeedsResample(1440, 810, 1920, 1080), Is.True);
            Assert.That(UpscaleSettings.Anime4kNeedsResample(1280, 720, 3840, 2160), Is.True);
        }

        [Test]
        public void FsrConstantsMatchAmdSpec()
        {
            UpscaleSettings.ComputeFsrEasuConstants(1280, 720, 1920, 1080, out var c0, out var c1, out var c2, out var c3);
            Assert.That(c0.x, Is.EqualTo(1280f / 1920f).Within(1e-6f));
            Assert.That(c0.y, Is.EqualTo(720f / 1080f).Within(1e-6f));
            Assert.That(c1.x, Is.EqualTo(1f / 1280f).Within(1e-6f));
            Assert.That(c1.y, Is.EqualTo(1f / 720f).Within(1e-6f));
            Assert.That(c3.y, Is.EqualTo(4f / 720f).Within(1e-6f));

            // Max sharpness (1.0) => 0 stops => linear 1.0
            var rcasMax = UpscaleSettings.ComputeFsrRcasConstants(1.0f);
            Assert.That(rcasMax.x, Is.EqualTo(1.0f).Within(1e-5f));
            // Default 0.92 => 0.2 stops => 2^-0.2
            var rcasDef = UpscaleSettings.ComputeFsrRcasConstants(0.92f);
            Assert.That(rcasDef.x, Is.EqualTo(Mathf.Pow(2f, -0.2f)).Within(1e-4f));
            // Zero sharpness (0.0) => 2.5 stops => 2^-2.5
            var rcasMin = UpscaleSettings.ComputeFsrRcasConstants(0.0f);
            Assert.That(rcasMin.x, Is.EqualTo(Mathf.Pow(2f, -2.5f)).Within(1e-5f));
        }

        [Test]
        public void NisConfigMatchesExpectedBoundsAndLutSize()
        {
            Assert.That(NisConstants.CoefScale.Length, Is.EqualTo(NisConstants.PhaseCount * NisConstants.FilterStride));
            Assert.That(NisConstants.CoefUsm.Length, Is.EqualTo(NisConstants.PhaseCount * NisConstants.FilterStride));

            // Every phase of CoefScale must sum close to 1.0 (DC-preserving scaling filter).
            for (int phase = 0; phase < NisConstants.PhaseCount; phase++)
            {
                float sum = 0f;
                float usmSum = 0f;
                for (int i = 0; i < 6; i++)
                {
                    sum += NisConstants.CoefScale[phase * NisConstants.FilterStride + i];
                    usmSum += NisConstants.CoefUsm[phase * NisConstants.FilterStride + i];
                }
                Assert.That(sum, Is.EqualTo(1.0f).Within(0.01f), $"phase {phase} scale sum");
                Assert.That(usmSum, Is.EqualTo(0.0f).Within(0.01f), $"phase {phase} USM sum (DC-neutral)");
            }

            // Phase symmetry: phase p and phase (64 - p) must be exact mirrors so subpixel filtering has no bias.
            for (int phase = 1; phase < NisConstants.PhaseCount / 2; phase++)
            {
                int mirror = NisConstants.PhaseCount - phase;
                for (int i = 0; i < 6; i++)
                {
                    Assert.That(
                        NisConstants.CoefScale[phase * NisConstants.FilterStride + i],
                        Is.EqualTo(NisConstants.CoefScale[mirror * NisConstants.FilterStride + (5 - i)]).Within(1e-5f),
                        $"CoefScale symmetry phase {phase} tap {i}");
                    Assert.That(
                        NisConstants.CoefUsm[phase * NisConstants.FilterStride + i],
                        Is.EqualTo(NisConstants.CoefUsm[mirror * NisConstants.FilterStride + (5 - i)]).Within(1e-5f),
                        $"CoefUsm symmetry phase {phase} tap {i}");
                }
            }

            // Tile sampling alignment (lane B55): kShift must be -1.5 so tile[px + 2] hits texel center (floor(src) + 0.5)
            // with zero offset against SamplePerceptual((src + 0.5) * _kSrcNorm).
            Assert.That(NisConstants.TileShift, Is.EqualTo(-1.5f).Within(1e-6f));
            int srcBlockStart = 10;
            int px = 3; // floor(src) == 13
            Assert.That(NisConstants.TileSampleCoord(srcBlockStart, px + 2), Is.EqualTo(13.5f).Within(1e-6f));
            Assert.That(NisConstants.TileSampleCoord(srcBlockStart, px + 3), Is.EqualTo(14.5f).Within(1e-6f));

            var cfg = NisConstants.Compute(1280, 720, 1920, 1080, 0.5f);
            Assert.That(cfg.ScaleX, Is.EqualTo(1280f / 1920f).Within(1e-6f));
            Assert.That(cfg.ScaleY, Is.EqualTo(720f / 1080f).Within(1e-6f));
            Assert.That(cfg.OutputWidth, Is.EqualTo(1920));
            Assert.That(cfg.OutputHeight, Is.EqualTo(1080));
            Assert.That(cfg.SharpStrengthMin, Is.EqualTo(0.4f).Within(1e-5f));
            Assert.That(cfg.SharpStrengthScale, Is.EqualTo(1.2f).Within(1e-5f));

            var groups = NisConstants.DispatchGroups(1920, 1080);
            Assert.That(groups.x, Is.EqualTo(60));
            Assert.That(groups.y, Is.EqualTo(45));
        }

        [Test]
        public void UserSettingsPersistsUpscaleChoicesAndAppliesRunOverrides()
        {
            string dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                var settings = UserSettings.Load(dir);
                settings.Upscale.Kind = UpscalerKind.Fsr1;
                settings.Upscale.Sharpness = 0.65f;
                settings.Upscale.Scope = UpscaleScope.MoviesAndGame;
                settings.Save(dir);

                var reloaded = UserSettings.Load(dir);
                Assert.That(reloaded.Upscale.Kind, Is.EqualTo(UpscalerKind.Fsr1));
                Assert.That(reloaded.Upscale.Sharpness, Is.EqualTo(0.65f).Within(1e-5f));
                Assert.That(reloaded.Upscale.Scope, Is.EqualTo(UpscaleScope.MoviesAndGame));

                var run = reloaded.WithOverrides(
                    name => name == "upscaler" ? "nis" : name == "upscaler-sharpness" ? "0.4" : name == "upscale-game" ? "off" : null,
                    _ => false);
                Assert.That(run.Upscale.Kind, Is.EqualTo(UpscalerKind.Nis));
                Assert.That(run.Upscale.Sharpness, Is.EqualTo(0.4f).Within(1e-5f));
                Assert.That(run.Upscale.Scope, Is.EqualTo(UpscaleScope.MoviesOnly));
                // Saved preferences must not be mutated by run overrides.
                Assert.That(reloaded.Upscale.Kind, Is.EqualTo(UpscalerKind.Fsr1));
                Assert.That(reloaded.Upscale.Scope, Is.EqualTo(UpscaleScope.MoviesAndGame));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        // Lane B395, named rule "2D screens at native resolution". A room with no 3D map is not upscaled, whatever the
        // render scale and the upscaler. A 3D map room, including the airship NavMap, keeps the setting.
        [Test]
        public void ARoomWithNo3dMapIsNotUpscaled()
        {
            Assert.That(UpscaleSettings.SkipGameUpscale(has3dMap: false), Is.True);
            Assert.That(UpscaleSettings.SkipGameUpscale(has3dMap: true), Is.False);
            Assert.That(UpscaleSettings.EffectiveRenderScale(0.5f, has3dMap: false), Is.EqualTo(1f));
            Assert.That(UpscaleSettings.EffectiveRenderScale(0.67f, has3dMap: true), Is.EqualTo(0.67f).Within(1e-6f));
            Assert.That(UpscaleSettings.EffectiveRenderScale(1f, has3dMap: false), Is.EqualTo(1f));
            // at native resolution the pass already does nothing, on every room
            Assert.That(UpscaleSettings.ShouldUpscale(1920, 1080, 1920, 1080), Is.False);
            Assert.That(UpscaleSettings.ShouldUpscale(960, 540, 1920, 1080), Is.True);
        }
    }
}
