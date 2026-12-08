// FFXU (lane B136, fire-screen): EditMode tests for the fire screen probe's analysis, its tile framing, the screen
// strength rule, the measured-hue tint and the census's box comparison.
using System;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.Fire;
using NUnit.Framework;
using UnityEngine;

public sealed class FireScreenTests
{
    [SetUp]
    public void SetUp() => LiveLook.ResetForTest(classic: false, pinned: false);

    [TearDown]
    public void TearDown() => LiveLook.ForgetForTest();

    private const int W = 16, H = 16, Stride = W * 4;

    private static byte Enc(float unorm) => (byte)Mathf.RoundToInt(Mathf.Clamp01(unorm) * 255f);

    /// <summary>Two RGBA8 UNorm tiles (matching ClassicPost): over black and over the grey background, with <paramref name="paint"/> per pixel.</summary>
    private static (byte[] Black, byte[] Grey) Tiles(Func<int, int, (Color Add, float Cover)> paint, float bg = FireScreenProbe.GreyClear)
    {
        var black = new byte[Stride * H];
        var grey = new byte[Stride * H];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                var (add, cover) = paint(x, y);
                int o = y * Stride + x * 4;
                // over black: what the fire adds; over grey: the grey it lets through plus what it adds (UNorm blend)
                black[o] = Enc(add.r); black[o + 1] = Enc(add.g); black[o + 2] = Enc(add.b); black[o + 3] = 255;
                float g = bg * (1f - cover);
                grey[o] = Enc(g + add.r); grey[o + 1] = Enc(g + add.g); grey[o + 2] = Enc(g + add.b); grey[o + 3] = 255;
            }
        return (black, grey);
    }

    [Test]
    public void ProbeAnalysisMeasuresLightCoverageOpacityHueAndSmoke()
    {
        // half the tile lit by an additive orange flame (opacity 0), nothing elsewhere
        var (black, grey) = Tiles((x, y) => x < W / 2 ? (new Color(0.6f, 0.32f, 0.03f), 0f) : (Color.black, 0f));
        var s = FireScreenProbe.Analyse(black, grey, Stride, 0, 0, W, H);
        Assert.That(s.LitPixels, Is.EqualTo(W * H / 2));
        Assert.That(s.Coverage, Is.EqualTo(0.5f).Within(0.01f));
        Assert.That(s.Opacity, Is.LessThan(0.05f), "an additive flame hides nothing behind it");
        Assert.That(s.SmokeShare, Is.EqualTo(0f));
        Assert.That(s.R, Is.EqualTo(1f).Within(0.001f));
        Assert.That(s.G, Is.InRange(0.45f, 0.75f), "orange: green about half of red, as seen");
        float seen = FireDetector.Luminance(Enc(0.6f) / 255f, Enc(0.32f) / 255f, Enc(0.03f) / 255f);
        Assert.That(s.MeanLum, Is.EqualTo(seen).Within(0.01f));
        Assert.That(s.PeakLum, Is.EqualTo(seen).Within(0.01f));

        // a dark smoke card over a quarter: it hides most of what is behind and adds no light
        var (b2, g2) = Tiles((x, y) => y < H / 4 ? (Color.black, 0.8f) : (Color.black, 0f));
        var smoke = FireScreenProbe.Analyse(b2, g2, Stride, 0, 0, W, H);
        Assert.That(smoke.LitPixels, Is.EqualTo(0));
        Assert.That(smoke.Coverage, Is.EqualTo(0.25f).Within(0.01f));
        Assert.That(smoke.SmokeShare, Is.EqualTo(1f).Within(0.01f));
        Assert.That(smoke.Opacity, Is.EqualTo(0.8f).Within(0.06f));

        // a dim grey light is pale smoke, a bright orange one isn't
        var (b3, g3) = Tiles((x, y) => (new Color(0.22f, 0.22f, 0.22f), 0f));
        Assert.That(FireScreenProbe.Analyse(b3, g3, Stride, 0, 0, W, H).GreyShare, Is.EqualTo(1f));
        Assert.That(s.GreyShare, Is.EqualTo(0f));
    }

    [Test]
    public void ProbeAnalysisReadsItsOwnTileOnly()
    {
        // two tiles side by side in one row: a bright one and an empty one
        const int stride = 2 * W * 4;
        var black = new byte[stride * H];
        var grey = new byte[stride * H];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < 2 * W; x++)
            {
                int o = y * stride + x * 4;
                byte v = x < W ? Enc(0.5f) : (byte)0;
                black[o] = black[o + 1] = black[o + 2] = v;
                grey[o] = grey[o + 1] = grey[o + 2] = x < W ? Enc(0.7f) : Enc(FireScreenProbe.GreyClear);
            }
        Assert.That(FireScreenProbe.Analyse(black, grey, stride, 0, 0, W, H).LitPixels, Is.EqualTo(W * H));
        Assert.That(FireScreenProbe.Analyse(black, grey, stride, W, 0, W, H).LitPixels, Is.EqualTo(0));
    }

    [Test]
    public void TileCropFramesTheFireBoxOverTheWholeTile()
    {
        // the camera 20 units back on -z, looking along +z (Unity's view space looks down -z)
        var view = Matrix4x4.Translate(new Vector3(0f, 0f, -20f));
        var proj = Matrix4x4.Perspective(60f, 16f / 9f, 0.3f, 1000f);
        var vp = proj * view;
        var min = new Vector3(-1f, 0f, -1f);
        var max = new Vector3(1f, 4f, 1f);
        Assert.That(FireScreenProbe.TileCrop(vp, min, max, out var crop, out var ndc), Is.True);
        Assert.That(ndc.width, Is.GreaterThan(0f).And.LessThan(2f));
        // every corner of the box lands inside the tile's clip square, and the box fills most of it
        float lo = 1f, hi = -1f;
        for (int c = 0; c < 8; c++)
        {
            var p = new Vector4((c & 1) == 0 ? min.x : max.x, (c & 2) == 0 ? min.y : max.y, (c & 4) == 0 ? min.z : max.z, 1f);
            var q = crop * (vp * p);
            float x = q.x / q.w, y = q.y / q.w;
            Assert.That(Mathf.Abs(x), Is.LessThanOrEqualTo(1.001f));
            Assert.That(Mathf.Abs(y), Is.LessThanOrEqualTo(1.001f));
            lo = Mathf.Min(lo, y); hi = Mathf.Max(hi, y);
        }
        Assert.That(hi - lo, Is.GreaterThan(1.8f), "the box is stretched over the tile (4 % margin)");

        // a box behind the camera can't be framed
        Assert.That(FireScreenProbe.TileCrop(vp, new Vector3(-1f, 0f, 30f), new Vector3(1f, 1f, 31f), out _, out _), Is.False);
    }

    private static FireLookMetrics Screen(float mean, float peak, float op = 0.1f, float smoke = 0f, float grey = 0f,
        float r = 1f, float g = 0.55f, float b = 0.12f) => new FireLookMetrics
    {
        HasScreen = true, ScreenMean = mean, ScreenPeak = peak, ScreenCoverage = 0.4f, ScreenOpacity = op,
        ScreenSmoke = smoke, ScreenGrey = grey, ScreenR = r, ScreenG = g, ScreenB = b, ScreenFlicker = 0.05f,
        ScreenSamples = FireRuntime.ScreenProbes,
        // the vertex fields say "faint" for every fire: the screen rule must not follow them
        MeanLum = 0.15f, PeakLum = 0.30f, Opacity = 0.2f, FlameQuads = 40,
    };

    [Test]
    public void ScreenRuleFollowsWhatTheGameShowsNotTheVertexColour()
    {
        var style = FireCatalogue.RecipeOf(FireType.TempleBrazier);
        var faint = new FireSource();
        var bright = new FireSource();
        FireCatalogue.ApplyStrengthRule(ref faint, Screen(0.20f, 0.40f), style, measuredHue: false, b131: false);
        FireCatalogue.ApplyStrengthRule(ref bright, Screen(0.60f, 0.92f), style, measuredHue: false, b131: false);
        Assert.That(bright.Intensity * bright.Alpha, Is.GreaterThan(faint.Intensity * faint.Alpha * 2f),
            "same vertex colours, brighter on screen: a stronger flame");
        Assert.That(bright.TempScale, Is.GreaterThan(faint.TempScale));
        Assert.That(bright.LightPower, Is.GreaterThan(faint.LightPower));

        // monotone: more light on screen never gives a weaker flame
        float last = 0f;
        for (float m = 0.05f; m < 0.9f; m += 0.05f)
        {
            var s = new FireSource();
            FireCatalogue.ApplyStrengthRule(ref s, Screen(m, Mathf.Min(0.95f, m * 1.5f)), style, false, false);
            float gain = s.Intensity * s.Alpha;
            Assert.That(gain, Is.GreaterThanOrEqualTo(last - 1e-4f));
            last = gain;
        }

        // the same measured fire is as strong whatever its type (type gives style only)
        var candle = new FireSource();
        FireCatalogue.ApplyStrengthRule(ref candle, Screen(0.60f, 0.92f), FireCatalogue.RecipeOf(FireType.Candle), false, false);
        Assert.That(candle.Intensity, Is.EqualTo(bright.Intensity).Within(1e-4f));
        Assert.That(candle.EmberCount, Is.EqualTo(0));

        // B131's rule is kept for the census's before columns
        var b131 = new FireSource();
        FireCatalogue.ApplyStrengthRule(ref b131, Screen(0.60f, 0.92f), style, false, b131: true);
        Assert.That(b131.Intensity, Is.Not.EqualTo(bright.Intensity).Within(1e-3f));
    }

    [Test]
    public void ScreenRuleAddsSmokeOnlyWhereTheGameFireIsSmoky()
    {
        var style = FireCatalogue.RecipeOf(FireType.TempleBrazier);
        var clean = new FireSource();
        FireCatalogue.ApplyStrengthRule(ref clean, Screen(0.15f, 0.30f), style, false, false);
        Assert.That(clean.SmokeShare, Is.EqualTo(0f), "a faint fire with no dark or grey pixels has no smoke (bjyt08, nagi06)");

        var speck = new FireSource();
        FireCatalogue.ApplyStrengthRule(ref speck, Screen(0.3f, 0.6f, smoke: 0.05f), style, false, false);
        Assert.That(speck.SmokeShare, Is.EqualTo(0f), "a few dark edge pixels are not smoke");

        var dark = new FireSource();
        FireCatalogue.ApplyStrengthRule(ref dark, Screen(0.3f, 0.6f, op: 0.6f, smoke: 0.4f), style, false, false);
        Assert.That(dark.SmokeShare, Is.EqualTo(0.4f).Within(1e-4f));
        var pale = new FireSource();
        FireCatalogue.ApplyStrengthRule(ref pale, Screen(0.2f, 0.3f, grey: 0.5f), style, false, false);
        Assert.That(pale.SmokeShare, Is.EqualTo(0.5f).Within(1e-4f));
        Assert.That(dark.LightPower, Is.LessThan(clean.LightPower + 0.5f));
    }

    [Test]
    public void MeasuredHueTintsOnlyWhenAskedAndOnlyFiresFarFromOrange()
    {
        var style = FireCatalogue.RecipeOf(FireType.TempleBrazier);
        var violet = Screen(0.4f, 0.8f, r: 0.55f, g: 0.45f, b: 1f);
        var orange = Screen(0.4f, 0.8f);

        var byDefault = new FireSource();
        FireCatalogue.ApplyStrengthRule(ref byDefault, violet, style, measuredHue: false, b131: false);
        Assert.That(byDefault.TintAmount, Is.EqualTo(0f), "orange is the default (OWNER-CHECKS 127)");

        var asked = new FireSource();
        FireCatalogue.ApplyStrengthRule(ref asked, violet, style, measuredHue: true, b131: false);
        Assert.That(asked.TintAmount, Is.GreaterThan(0.9f), "Remiem's blue-violet brazier takes its hue when asked");
        Assert.That(asked.TintB, Is.EqualTo(1f));

        var warm = new FireSource();
        FireCatalogue.ApplyStrengthRule(ref warm, orange, style, measuredHue: true, b131: false);
        Assert.That(warm.TintAmount, Is.EqualTo(0f), "an orange fire stays on the ramp");

        Assert.That(FireLook.ParseHue("game"), Is.True);
        Assert.That(FireLook.ParseHue("orange"), Is.False);
        Assert.That(FireLook.ParseHue(null), Is.False);
    }

    [Test]
    public void MeasuredSlotTakesTheMedianOfItsScreenProbesAndLocks()
    {
        var slot = new FireRuntime.MeasuredSlot();
        slot.Reset();
        var scratch = new float[FireRuntime.MeasuredSettleSamples];
        float[] means = { 0.30f, 0.90f, 0.32f, 0.31f, 0.29f, 0.33f, 0.80f };
        foreach (float m in means)
            slot.AddScreen(new FireScreenSample { MeanLum = m, PeakLum = m + 0.1f, Coverage = 0.5f, R = 1f, G = 0.5f, B = 0.1f, Total = m * 100f }, scratch);
        Assert.That(slot.ScreenCount, Is.EqualTo(FireRuntime.ScreenProbes), "locked after its probes");
        Assert.That(slot.ScreenLocked, Is.True);
        Assert.That(slot.Current.HasLook, Is.True);
        Assert.That(slot.Current.Look.HasScreen, Is.True);
        Assert.That(slot.Current.Look.ScreenMean, Is.InRange(0.30f, 0.33f), "the median ignores the odd bright probe");
        Assert.That(slot.Current.Look.ScreenFlicker, Is.GreaterThan(0f));

        // a later draw sample keeps the screen look
        slot.Add(new FireMeasuredSize { Radius = 2f, Height = 6f, HasLook = true, Look = new FireLookMetrics { MeanLum = 0.1f } }, scratch);
        Assert.That(slot.Current.Look.HasScreen, Is.True);
        Assert.That(slot.Current.Look.ScreenMean, Is.InRange(0.30f, 0.33f));
    }

    [Test]
    public void CensusBoxStatsCompareEachLookWithTheNoFirePicture()
    {
        const int w = 20, h = 10;
        var none = new Color32[w * h];
        var look = new Color32[w * h];
        var none2 = new Color32[w * h];
        for (int i = 0; i < none.Length; i++)
        {
            none[i] = new Color32(40, 40, 40, 255);
            none2[i] = none[i];
            look[i] = none[i];
        }
        // the fire lights the left half orange
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w / 2; x++)
                look[y * w + x] = new Color32(230, 140, 60, 255);
        // a pixel that moves on its own (water) is left out
        none2[5 * w + 15] = new Color32(90, 90, 90, 255);
        var st = FireScreenCensus.Measure(look, none, FireScreenCensus.MovingPixels(none, none2), w, new RectInt(0, 0, w, h));
        Assert.That(st.Pixels, Is.EqualTo(w * h - 1));
        Assert.That(st.Lit, Is.EqualTo(w * h / 2));
        Assert.That(st.Coverage, Is.EqualTo(0.5f).Within(0.01f));
        Assert.That(st.Hue, Is.InRange(15f, 45f), "orange");
        Assert.That(st.Mean, Is.GreaterThan(0.3f));
        Assert.That(st.BoxMean, Is.GreaterThan(0.2f));

        FireScreenCensus.HueOf(0.5f, 0.4f, 1f, out float violetHue, out float sat);
        Assert.That(violetHue, Is.InRange(230f, 270f));
        Assert.That(sat, Is.EqualTo(0.6f).Within(0.01f));
    }

    [Test]
    public void ProbeTimeoutAndResetRecoverFromStuckReadbackAndDisposeIsIdempotent()
    {
        var probe = new FireScreenProbe();
        try
        {
            Assert.That(probe.Busy, Is.False);
            Assert.That(FireScreenProbe.MaxTiles, Is.LessThanOrEqualTo(4), "batches stay small to bound per-frame work");

            // A readback that never finishes must time out and unblock Busy
            probe.SimulateReadingForTest(flightFrame: 100);
            Assert.That(probe.Busy, Is.True);
            probe.PollAt(100 + FireScreenProbe.ReadbackTimeoutFrames);
            Assert.That(probe.Busy, Is.True, "still waiting at the timeout boundary");
            Assert.That(probe.Failures, Is.EqualTo(0));
            probe.PollAt(100 + FireScreenProbe.ReadbackTimeoutFrames + 1);
            Assert.That(probe.Busy, Is.False, "timed-out readback clears Busy");
            Assert.That(probe.Failures, Is.EqualTo(1));

            // Room change Reset clears an in-flight readback without counting a failure
            probe.SimulateReadingForTest(flightFrame: 300);
            Assert.That(probe.Busy, Is.True);
            probe.Reset();
            Assert.That(probe.Busy, Is.False);
            Assert.That(probe.Failures, Is.EqualTo(1));
        }
        finally
        {
            probe.Dispose();
            probe.Dispose(); // idempotent and safe in EditMode
        }
    }

    [Test]
    public void EmptyProbesStopRetryingAndClassicReleasesProbe()
    {
        // Consecutive empty read-backs exhaust the slot so invisible fires do not loop forever
        var slot = new FireRuntime.MeasuredSlot();
        slot.Reset();
        for (int i = 0; i < FireRuntime.MeasuredSlot.MaxEmptyScreenProbes - 1; i++)
        {
            slot.AddEmptyScreen();
            Assert.That(slot.ScreenDone, Is.False);
        }
        slot.AddEmptyScreen();
        Assert.That(slot.ScreenDone, Is.True);
        Assert.That(slot.ScreenLocked, Is.False);

        // Switching to Classic releases the probe; 10 room changes keep no leaks and leave Classic clean
        var go = new GameObject("FireScreenLifecycleTest");
        var rt = go.AddComponent<FireRuntime>();
        try
        {
            rt.InitForTest();
            var frame = new FFXU.Runtime.Effects.EffectDrawView.Frame();
            var emptyFp = new System.Collections.Generic.List<FpEntry>(0);
            rt.AttachProbeForTest();
            Assert.That(rt.HasScreenProbe, Is.True);

            for (int r = 0; r < 10; r++)
            {
                string lvl = $"/map/test/room{r:D2}/";
                rt.StepDetection(lvl, lvl, true, frame, _ => null, r + 1, assumeMaster: true, fpEntries: emptyFp);
                Assert.That(rt.HasScreenProbe, Is.True, "probe is reused across rooms under Remastered");
            }

            LiveLook.ResetForTest(classic: true, pinned: false);
            rt.StepDetection("/map/test/room09/", "/map/test/room09/", true, frame, _ => null, 11, assumeMaster: true, fpEntries: emptyFp);
            Assert.That(rt.HasScreenProbe, Is.False, "Classic releases the probe");
        }
        finally
        {
            rt.DisposeForTest();
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    [Test]
    public void WideFireWallKeepsFullFootprintAndEmitsMultiplePlumes()
    {
        // klyt10 p15 massive fire pit (140u wide x 98u tall) stays a multi-plume wide fire instead of collapsing
        // into one capped 18u brazier cone.
        Assert.That(FireCatalogue.TryMatch("klyt10", 15, out var rulePit), Is.True);
        Assert.That(rulePit.Type, Is.EqualTo(FireType.FireWall));
        Assert.That(rulePit.HideOnly, Is.False);

        var entry = new FpEntry
        {
            EntryIndex = 18, ProgIndex = 15, StateFlags = FpEntry.FlagActive,
            Pos = new Vector3(0f, 3f, 220f), Scale = Vector3.one,
        };
        var measured = new FireMeasuredSize
        {
            Radius = 42f, Height = 85f, OffsetY = -10f, OffsetX = 2f, OffsetZ = -4f,
            RawHoriz = 140.9f, RawSpanX = 140.9f, RawSpanZ = 28.0f, RawSpanY = 98.9f,
            HasLook = true,
            Look = Screen(0.55f, 0.93f),
        };
        var src = FireCatalogue.BuildSource(in entry, in rulePit, "klyt10-fp18", in measured, hasMeasured: true);
        Assert.That(src.PlumeCount, Is.GreaterThanOrEqualTo(3), "wide fire pit spawns multiple staggered plumes");
        Assert.That(src.SpanX, Is.GreaterThan(100f), "wide fire pit preserves horizontal span");
        Assert.That(src.Height, Is.GreaterThan(64f), "wide fire wall is not clamped to single-brazier MaxHeight");
        Assert.That(src.Base.x, Is.EqualTo(2f).Within(0.01f), "wide fire centers on measured horizontal offset");

        // Review (B161): a measured span alone never builds a wall. Wreckage infernos (azit06 p0 257u) and wide braziers
        // keep the single-plume rule that matched the game's sparse tongues within ~10%; as walls they read 2-8x
        // brighter and filled 10-30x the game's lit pixels.
        var wreckRule = new FireRule("azit06", 0, FireType.WreckageFire, expectedCount: 1);
        var wreckSrc = FireCatalogue.BuildSource(in entry, in wreckRule, "azit06-fp0", in measured, hasMeasured: true);
        Assert.That(wreckSrc.PlumeCount, Is.EqualTo(1), "wide wreckage fire stays one plume");
        Assert.That(wreckSrc.SpanX, Is.EqualTo(0f));
        Assert.That(wreckSrc.Height, Is.LessThanOrEqualTo(FireCatalogue.RecipeOf(FireType.WreckageFire).MaxHeight));
        var brazierRule = new FireRule("klyt03", 1, FireType.TempleBrazier, expectedCount: 6);
        var brazierSrc = FireCatalogue.BuildSource(in entry, in brazierRule, "klyt03-fp9", in measured, hasMeasured: true);
        Assert.That(brazierSrc.PlumeCount, Is.EqualTo(1), "wide brazier stays one plume");

        // FireReplacement emits multi-plume geometry within vertex/index capacity.
        var camGo = new GameObject("WideFireCam");
        var cam = camGo.AddComponent<Camera>();
        camGo.transform.position = new Vector3(0f, 40f, 120f);
        camGo.transform.LookAt(src.Base + Vector3.up * 30f);
        var fire = new FireReplacement();
        try
        {
            var singleSrc = src;
            singleSrc.PlumeCount = 1;
            fire.BuildForTest(singleSrc, cam, 1f / 60f, gamma: true);
            int singleVerts = fire.Vertices;

            fire.BuildForTest(src, cam, 1f / 60f, gamma: true);
            Assert.That(fire.Vertices, Is.GreaterThan(singleVerts), "multi-plume wide fire builds more geometry than a single brazier cone");
            Assert.That(fire.Indices, Is.GreaterThan(singleVerts));
        }
        finally
        {
            fire.Dispose();
            UnityEngine.Object.DestroyImmediate(camGo);
        }
    }

    [Test]
    public void UnpairedHideOnlyNeverHidesClassicFireWhenPrimaryInactive()
    {
        var go = new GameObject("HideOnlySafetyTest");
        var rt = go.AddComponent<FireRuntime>();
        bool? savedOverride = FireLook.Override;
        bool savedLegacy = FireDetector.LegacyDetection;
        try
        {
            FFXU.Runtime.Effects.Remaster.EffectReplacements.Reset();
            FireDetector.LegacyDetection = false;
            FireLook.Override = true;
            FFXU.Runtime.Effects.Remaster.EffectReplacements.SetEnabled(FireLook.Setting, true);
            rt.InitForTest();

            var emptyFrame = new FFXU.Runtime.Effects.EffectDrawView.Frame();
            var pitPos = new Vector3(0f, 3f, 220f);

            // Only klyt10 p16 (HideOnly) is active; its primary p15 is inactive -> MUST NOT hide klyt10-fp19.
            var orphanOnly = new System.Collections.Generic.List<FpEntry>
            {
                new FpEntry { EntryIndex = 19, ProgIndex = 16, StateFlags = FpEntry.FlagActive, Pos = pitPos, Scale = Vector3.one },
            };
            rt.StepDetection("/map/klyt/klyt10/", "/map/klyt/klyt10/", true, emptyFrame, _ => null, 1, assumeMaster: true, fpEntries: orphanOnly);
            Assert.That(FFXU.Runtime.Effects.Remaster.EffectReplacements.IsRegistered("klyt10-fp19"), Is.False, "unpaired HideOnly entry must never vanish");

            // Now primary p15 (fp18) is active at the same position -> both fp18 and co-located HideOnly partner fp19 are replaced.
            var paired = new System.Collections.Generic.List<FpEntry>
            {
                new FpEntry { EntryIndex = 18, ProgIndex = 15, StateFlags = FpEntry.FlagActive, Pos = pitPos, Scale = Vector3.one },
                new FpEntry { EntryIndex = 19, ProgIndex = 16, StateFlags = FpEntry.FlagActive, Pos = pitPos, Scale = Vector3.one },
            };
            rt.StepDetection("/map/klyt/klyt10/", "/map/klyt/klyt10/", true, emptyFrame, _ => null, 2, assumeMaster: true, fpEntries: paired);
            Assert.That(FFXU.Runtime.Effects.Remaster.EffectReplacements.IsRegistered("klyt10-fp18"), Is.True, "active primary fire is hidden and replaced");
            Assert.That(FFXU.Runtime.Effects.Remaster.EffectReplacements.IsRegistered("klyt10-fp19"), Is.True, "co-located HideOnly partner is hidden with its primary");
        }
        finally
        {
            FireDetector.LegacyDetection = savedLegacy;
            FireLook.Override = savedOverride;
            rt.DisposeForTest();
            UnityEngine.Object.DestroyImmediate(go);
            FFXU.Runtime.Effects.Remaster.EffectReplacements.Reset();
        }
    }

    [Test]
    public void FireRampStaysVividAndWarmEvenAtPeakTemperature()
    {
        // Mid-orange flame stays richly saturated; hot core stays vivid gold (low blue so daylight doesn't wash it pale).
        Vector3 mid = FireReplacement.EvalFireRamp(0.55f);
        FireScreenCensus.HueOf(mid.x, mid.y, mid.z, out float midHue, out float midSat);
        Assert.That(midHue, Is.InRange(15f, 42f), "mid flame is vivid orange-amber");
        Assert.That(midSat, Is.GreaterThan(0.90f), "mid flame has high saturation");

        Vector3 hot = FireReplacement.EvalFireRamp(1.0f);
        FireScreenCensus.HueOf(hot.x, hot.y, hot.z, out float hotHue, out float hotSat);
        Assert.That(hotHue, Is.InRange(42f, 58f), "hot core is incandescent gold");
        Assert.That(hotSat, Is.GreaterThan(0.60f), "hot core does not wash out to pale beige in daylight");
        Assert.That(FireDetector.Luminance(hot.x, hot.y, hot.z), Is.GreaterThan(0.85f), "hot core stays luminous");
    }

    [Test]
    public void WeaponFireTrackerFollowsWeaponTransformAndSkipsClassicDrawsInRemastered()
    {
        var charGo = new GameObject("Lulu");
        var wepGo = new GameObject("FireMoogle");
        var bangleGo = new GameObject("Bangle");
        var bladeGo = new GameObject("Flametongue");
        try
        {
            charGo.transform.position = new Vector3(10f, 0f, 20f);
            wepGo.transform.position = new Vector3(12f, 5f, 22f);
            bangleGo.transform.position = new Vector3(7f, 5f, 18f);
            bladeGo.transform.position = new Vector3(-5f, 4f, 15f);

            var actors = new System.Collections.Generic.List<FFXU.Api.Actor>
            {
                new FFXU.Api.Actor { Slot = 4, Kind = 1, Parent = -1, Model = "c005" },
                new FFXU.Api.Actor { Slot = 9, Kind = 4, Parent = 4, Model = "w053" },
                new FFXU.Api.Actor { Slot = 10, Kind = 4, Parent = 4, Model = "w080" },
                new FFXU.Api.Actor { Slot = 1, Kind = 1, Parent = -1, Model = "c001" },
                new FFXU.Api.Actor { Slot = 11, Kind = 4, Parent = 1, Model = "w002" },
            };

            Transform RootOf(ushort slot) => slot switch
            {
                4 => charGo.transform,
                9 => wepGo.transform,
                10 => bangleGo.transform,
                11 => bladeGo.transform,
                _ => null,
            };

            var frame = new FFXU.Runtime.Effects.EffectDrawView.Frame(128, 256);
            void AddQuad(Vector3 center, Vector3 halfExt)
            {
                int first = frame.VertexCount;
                frame.Positions[first + 0] = center + new Vector3(-halfExt.x, -halfExt.y, -halfExt.z);
                frame.Positions[first + 1] = center + new Vector3(halfExt.x, -halfExt.y, halfExt.z);
                frame.Positions[first + 2] = center + new Vector3(halfExt.x, halfExt.y, halfExt.z);
                frame.Positions[first + 3] = center + new Vector3(-halfExt.x, halfExt.y, -halfExt.z);
                for (int k = 0; k < 4; k++) frame.Colours[first + k] = new Color(0.5f, 0.35f, 0.05f, 0.5f);
                frame.VertexCount += 4;
                frame.Draws.Add(new FFXU.Runtime.Effects.EffectDrawView.Draw
                {
                    Pass = FFXU.Runtime.Effects.EffectDrawView.PassMain,
                    Flags = 0xA,
                    First = first,
                    Vertices = 4,
                    IndexFirst = 0,
                    IndexCount = 6,
                    BlendAt = -1,
                });
            }

            // Draw 0: compact Fire Moogle flame with a 6u tall vertical rising particle tail (must stay 1 plume, never split vertically).
            AddQuad(wepGo.transform.position + new Vector3(0f, 1.5f, 0f), new Vector3(1.1f, 3.0f, 1.0f));
            // Draw 1: elongated Flametongue blade flame spanning 6u along bladeGo local X (slot 11, parent chr slot 1).
            AddQuad(bladeGo.transform.position + new Vector3(0f, 0.5f, 0f), new Vector3(3.2f, 0.6f, 0.5f));

            uint luluOwner = (FFXU.Runtime.Effects.Remaster.EffectReplacements.KindWeaponFire << 24) | (1u << 8) | 4u;
            uint tidusOwner = (FFXU.Runtime.Effects.Remaster.EffectReplacements.KindWeaponFire << 24) | (3u << 8) | 1u;
            uint OwnerOf(int drawIdx) => drawIdx == 0 ? luluOwner : drawIdx == 1 ? tidusOwner : 0u;

            var tracker = new WeaponFireTracker();
            tracker.ObserveCapture(frame, revision: 1, OwnerOf, actors, RootOf);
            Assert.That(tracker.ActiveWeapons, Is.EqualTo(2));

            var sources = new FireSource[WeaponFireTracker.MaxWeaponSources];
            int n = tracker.EmitSources(RootOf, sources);
            Assert.That(n, Is.GreaterThanOrEqualTo(3), "compact moogle emits 1 plume and elongated blade emits >=2 plumes");
            Assert.That(sources[0].IsWeaponFire, Is.True);
            Vector3 initialMoogleBase = sources[0].Base;
            Assert.That(Vector3.Distance(initialMoogleBase, wepGo.transform.position), Is.LessThan(2.0f),
                "bound to Fire Moogle (slot 9), not distant Bangle (slot 10)");

            // Move weapon Transform between captures (60 fps interpolation) -> fire follows immediately with zero lag.
            var delta = new Vector3(3.5f, 1.2f, -2.0f);
            wepGo.transform.position += delta;
            int n2 = tracker.EmitSources(RootOf, sources);
            Assert.That(n2, Is.EqualTo(n));
            Assert.That(Vector3.Distance(sources[0].Base, initialMoogleBase + delta), Is.LessThan(0.01f),
                "weapon fire moves frame-for-frame with weapon Transform");

            // Hide weapon -> its fire vanishes immediately while other active weapons remain.
            wepGo.SetActive(false);
            int n3 = tracker.EmitSources(RootOf, sources);
            Assert.That(n3, Is.EqualTo(n - 1), "hidden weapon emits no flame");

            // EffectReplacements skipping and Offered semantics for KindWeaponFire.
            FFXU.Runtime.Effects.Remaster.EffectReplacements.Reset();
            Assert.That(FFXU.Runtime.Effects.Remaster.EffectReplacements.Offered(luluOwner), Is.True, "weapon fire never triggers FxEarlyDraws");
            FFXU.Runtime.Effects.Remaster.EffectReplacements.SkipWeaponFire = true;
            Assert.That(FFXU.Runtime.Effects.Remaster.EffectReplacements.Skips(null, luluOwner), Is.True, "Remastered skips Classic weapon fire draws");
            FFXU.Runtime.Effects.Remaster.EffectReplacements.Master = false;
            Assert.That(FFXU.Runtime.Effects.Remaster.EffectReplacements.Skips(null, luluOwner), Is.False, "Classic keeps Classic weapon fire draws");
        }
        finally
        {
            FFXU.Runtime.Effects.Remaster.EffectReplacements.Reset();
            UnityEngine.Object.DestroyImmediate(charGo);
            UnityEngine.Object.DestroyImmediate(wepGo);
            UnityEngine.Object.DestroyImmediate(bangleGo);
            UnityEngine.Object.DestroyImmediate(bladeGo);
        }
    }
}
