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
    public void TearDown()
    {
        LiveLook.ForgetForTest();
        // lane B178: the weapon-fire tests change these statics
        FireLook.WeaponFireEnabled = true;
        FireLook.BladeFireEnabled = true;
        FireLook.GearFireEnabled = true;
        FireLook.BladeStyle = BladeFireStyle.Sheet; // lane B253
        FireLook.Override = null;
        FFXU.Runtime.Effects.Remaster.EffectReplacements.Reset();
    }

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

    // ---- Lane B178 (battle-fire): weapon fire placement ------------------------------------------------------------

    private static uint WeaponOwner(int chr, int serial = 1) =>
        (FFXU.Runtime.Effects.Remaster.EffectReplacements.KindWeaponFire << 24) | ((uint)serial << 8) | (uint)chr;

    /// <summary>A capture with draws of quads; <c>Add</c> appends one, its owner chosen per draw by <c>OwnerOf</c>.</summary>
    private sealed class FakeCapture
    {
        public readonly FFXU.Runtime.Effects.EffectDrawView.Frame Frame = new FFXU.Runtime.Effects.EffectDrawView.Frame(512, 1024);
        public readonly System.Collections.Generic.List<uint> Owners = new System.Collections.Generic.List<uint>();
        public static readonly Color Fire = new Color(0.5f, 0.35f, 0.05f, 0.5f);
        // the decode's placeholder: a vertex with no colour set (out of the colour range), at the origin
        public static readonly Color UnsetColour = new Color(-1f, -1f, -1f, -1f);

        public void Add(uint owner, params (Vector3 P, Color C)[] verts)
        {
            int first = Frame.VertexCount;
            for (int k = 0; k < verts.Length; k++)
            {
                Frame.Positions[first + k] = verts[k].P;
                Frame.Colours[first + k] = verts[k].C;
            }
            Frame.VertexCount += verts.Length;
            Frame.Draws.Add(new FFXU.Runtime.Effects.EffectDrawView.Draw
            {
                Pass = FFXU.Runtime.Effects.EffectDrawView.PassMain, Flags = 0xA, First = first, Vertices = verts.Length,
                IndexFirst = 0, IndexCount = 6, BlendAt = -1,
            });
            Owners.Add(owner);
        }

        /// <summary>A flickering card (4 drawn corners) centred at <paramref name="c"/>.</summary>
        public void Card(uint owner, Vector3 c, float half = 0.35f) => Add(owner,
            (c + new Vector3(-half, -half, 0), Fire), (c + new Vector3(half, -half, 0), Fire),
            (c + new Vector3(half, half, 0), Fire), (c + new Vector3(-half, half, 0), Fire));

        public uint OwnerOf(int i) => i < Owners.Count ? Owners[i] : 0u;
    }

    /// <summary>Weapons for a test: root transforms, shown flags, world bounds and elongations per actor slot.</summary>
    private sealed class FakeWeapons : IDisposable
    {
        public readonly System.Collections.Generic.Dictionary<ushort, GameObject> Roots = new System.Collections.Generic.Dictionary<ushort, GameObject>();
        public readonly System.Collections.Generic.Dictionary<ushort, (bool Shown, Vector3 Size, float Elongation)> Info =
            new System.Collections.Generic.Dictionary<ushort, (bool, Vector3, float)>();
        public readonly System.Collections.Generic.List<FFXU.Api.Actor> Actors = new System.Collections.Generic.List<FFXU.Api.Actor>();

        public Transform Add(ushort slot, short holder, Vector3 at, Vector3 size, float elongation, Quaternion? turn = null,
            string model = null)
        {
            var go = new GameObject("w" + slot);
            go.transform.SetPositionAndRotation(at, turn ?? Quaternion.identity);
            Roots[slot] = go;
            Info[slot] = (true, size, elongation);
            Actors.Add(new FFXU.Api.Actor { Slot = slot, Kind = 4, Parent = holder, Model = model ?? "w" + slot });
            return go.transform;
        }

        public void Character(ushort slot, Vector3 at)
        {
            var go = new GameObject("c" + slot);
            go.transform.position = at;
            Roots[slot] = go;
            Actors.Add(new FFXU.Api.Actor { Slot = slot, Kind = 0, Parent = -1, Model = "c" + slot });
        }

        public void Hide(ushort slot) => Info[slot] = (false, Info[slot].Size, Info[slot].Elongation);

        /// <summary>Review B276: a mesh centre off its part's origin (a skinned gear's bounds move as it is posed).</summary>
        public readonly System.Collections.Generic.Dictionary<ushort, Vector3> Centres = new System.Collections.Generic.Dictionary<ushort, Vector3>();

        /// <summary>Lane B276: the weapon's own line: its root is the mesh's part, the box's longest side grip (-) to tip (+).</summary>
        public bool Line(ushort slot, out Transform part, out Vector3 grip, out Vector3 tip, out Vector3 centre)
        {
            part = null; grip = tip = centre = Vector3.zero;
            if (!Info.TryGetValue(slot, out var i) || !i.Shown) return false;
            part = Roots[slot].transform;
            centre = Centres.TryGetValue(slot, out var c) ? c : Vector3.zero;
            Vector3 e = 0.5f * i.Size;
            Vector3 axis = e.x >= e.y && e.x >= e.z ? new Vector3(e.x, 0f, 0f) : e.y >= e.z ? new Vector3(0f, e.y, 0f) : new Vector3(0f, 0f, e.z);
            grip = -axis; tip = axis;
            return true;
        }

        public Transform RootOf(ushort slot) => Roots.TryGetValue(slot, out var go) ? go.transform : null;

        public bool Shown(ushort slot, out Bounds b, out float elongation)
        {
            b = default; elongation = 1f;
            if (!Info.TryGetValue(slot, out var i) || !i.Shown) return false;
            // the shown mesh's bounds follow the root (centred on it, its size turned with it)
            var tr = Roots[slot].transform;
            b = new Bounds(tr.position, Vector3.zero);
            for (int k = 0; k < 8; k++)
            {
                var corner = new Vector3((k & 1) == 0 ? -0.5f : 0.5f, (k & 2) == 0 ? -0.5f : 0.5f, (k & 4) == 0 ? -0.5f : 0.5f);
                b.Encapsulate(tr.TransformPoint(Vector3.Scale(corner, i.Size)));
            }
            elongation = i.Elongation;
            return true;
        }

        public void Dispose()
        {
            foreach (var go in Roots.Values) UnityEngine.Object.DestroyImmediate(go);
        }
    }

    [Test]
    public void WeaponFireIgnoresPlaceholderVerticesAtTheOrigin()
    {
        // owner report 2002/2010: Lulu's doll burns at (20, 5, 30); the same draws carry unset placeholder corners at
        // the battle's origin. They stretched the fire's bounds to the origin and put flames in the grass.
        using var w = new FakeWeapons();
        w.Character(1, new Vector3(20f, 0f, 30f));
        var doll = w.Add(15, 1, new Vector3(20f, 5f, 30f), new Vector3(1f, 1.2f, 0.8f), 1.5f);
        var cap = new FakeCapture();
        uint lulu = WeaponOwner(1);
        for (int i = 0; i < 6; i++)
            cap.Card(lulu, doll.position + new Vector3(0.2f * (i - 3), 0.6f + 0.15f * i, 0.1f * (i & 1)));
        cap.Add(lulu, (Vector3.zero, FakeCapture.UnsetColour), (Vector3.zero, FakeCapture.UnsetColour),
            (Vector3.zero, FakeCapture.UnsetColour), (Vector3.zero, FakeCapture.UnsetColour));
        // and a sanitised far point (moved to the origin by the decode) with a colour still set
        cap.Add(lulu, (Vector3.zero, FakeCapture.Fire), (new Vector3(0f, 0f, 0.01f), FakeCapture.Fire));

        var tracker = new WeaponFireTracker();
        tracker.ObserveCapture(cap.Frame, 1, cap.OwnerOf, w.Actors, w.RootOf, w.Shown);
        var sources = new FireSource[WeaponFireTracker.MaxWeaponSources];
        int n = tracker.EmitSources(w.RootOf, sources, w.Shown);

        Assert.That(n, Is.EqualTo(1), "compact gear: one plume");
        Assert.That(Vector3.Distance(sources[0].Base, doll.position), Is.LessThan(1.5f), "the flame sits on the doll");
        Assert.That(tracker.LastRejectedVertices, Is.EqualTo(6), "4 placeholders + 2 origin points left out");
        Assert.That(sources[0].Base.y, Is.GreaterThan(4f), "the base is not pulled toward the origin");

        // the same doll 3 units from the battle's origin: the origin points sit inside its reach box and still count
        // for nothing (the decode put them there)
        using var near = new FakeWeapons();
        near.Character(1, new Vector3(2f, 0f, 2f));
        var doll2 = near.Add(15, 1, new Vector3(2f, 1.5f, 1.5f), new Vector3(1f, 1.2f, 0.8f), 1.5f);
        var cap2 = new FakeCapture();
        for (int i = 0; i < 6; i++)
            cap2.Card(lulu, doll2.position + new Vector3(0.2f * (i - 3), 0.6f + 0.15f * i, 0.1f * (i & 1)));
        for (int i = 0; i < 8; i++) cap2.Add(lulu, (Vector3.zero, FakeCapture.Fire), (Vector3.zero, FakeCapture.Fire));
        var t2 = new WeaponFireTracker();
        t2.ObserveCapture(cap2.Frame, 1, cap2.OwnerOf, near.Actors, near.RootOf, near.Shown);
        Assert.That(t2.EmitSources(near.RootOf, sources, near.Shown), Is.EqualTo(1));
        Assert.That(t2.LastRejectedVertices, Is.EqualTo(16), "every origin point left out, even beside the doll");
        Assert.That(sources[0].Base.y, Is.GreaterThan(1.4f), "the plume is not pulled down to the origin");
    }

    [Test]
    public void WeaponFireNeverUsesTheCharacterWhenItsWeaponIsHidden()
    {
        // owner report 2233: Auron is behind the game's camera; his sword is posed only for the CTB portrait. Its fire
        // must not be placed (it stood in the Dual Horn's face), and his classic sprites stay the game's.
        using var w = new FakeWeapons();
        w.Character(4, new Vector3(-26f, 0f, -27f));
        var sword = w.Add(5, 4, new Vector3(-26f, 6f, -27f), new Vector3(0.3f, 0.5f, 7f), 12f);
        w.Hide(5);
        var cap = new FakeCapture();
        uint auron = WeaponOwner(4);
        for (int i = 0; i < 5; i++) cap.Card(auron, sword.position + new Vector3(0f, 0f, -3f + 1.5f * i));

        var tracker = new WeaponFireTracker();
        tracker.ObserveCapture(cap.Frame, 1, cap.OwnerOf, w.Actors, w.RootOf, w.Shown);
        var sources = new FireSource[WeaponFireTracker.MaxWeaponSources];
        Assert.That(tracker.EmitSources(w.RootOf, sources, w.Shown), Is.EqualTo(0), "no flame for a weapon not drawn");
        Assert.That(WeaponFireTracker.Taken(tracker.TakenMask, 4), Is.False, "the classic sprites stay");

        FFXU.Runtime.Effects.Remaster.EffectReplacements.Reset();
        FFXU.Runtime.Effects.Remaster.EffectReplacements.SkipWeaponFire = true;
        FFXU.Runtime.Effects.Remaster.EffectReplacements.WeaponFireTaken = tracker.TakenMask;
        Assert.That(FFXU.Runtime.Effects.Remaster.EffectReplacements.Skips(null, auron), Is.False);

        // shown again: the fire is placed on the next capture and the classic sprites are skipped
        w.Info[5] = (true, w.Info[5].Size, w.Info[5].Elongation);
        tracker.ObserveCapture(cap.Frame, 2, cap.OwnerOf, w.Actors, w.RootOf, w.Shown);
        Assert.That(tracker.EmitSources(w.RootOf, sources, w.Shown), Is.GreaterThan(0));
        Assert.That(FFXU.Runtime.Effects.Remaster.EffectReplacements.Skips(null, auron), Is.True);
    }

    [Test]
    public void BladeFireRunsAlongTheBladeAndFollowsItEveryFrame()
    {
        FireLook.BladeStyle = BladeFireStyle.Plumes; // lane B178's plumes (lane B253 kept them as a style)
        // owner report 2225: Auron's sword burned as blobs off the blade. A blade burns along its own line, plumes from
        // grip to tip, and turns with the sword between game updates.
        using var w = new FakeWeapons();
        w.Character(4, new Vector3(40f, 0f, 0f));
        var sword = w.Add(5, 4, new Vector3(40f, 5f, 0f), new Vector3(0.3f, 0.5f, 7f), 12f);
        var cap = new FakeCapture();
        uint auron = WeaponOwner(4);
        for (int i = 0; i < 9; i++) cap.Card(auron, sword.TransformPoint(new Vector3(0f, 0.1f, -3f + 0.75f * i)), 0.3f);
        cap.Add(auron, (Vector3.zero, FakeCapture.UnsetColour), (Vector3.zero, FakeCapture.UnsetColour));

        var tracker = new WeaponFireTracker();
        tracker.ObserveCapture(cap.Frame, 1, cap.OwnerOf, w.Actors, w.RootOf, w.Shown);
        var sources = new FireSource[WeaponFireTracker.MaxWeaponSources];
        int n = tracker.EmitSources(w.RootOf, sources, w.Shown);
        Assert.That(n, Is.InRange(3, WeaponFireTracker.MaxBladePlumes), "a 6-unit blade fire: several plumes");
        for (int i = 0; i < n; i++)
        {
            Vector3 local = sword.InverseTransformPoint(sources[i].Base);
            Assert.That(Mathf.Abs(local.x), Is.LessThan(0.3f), $"plume {i} on the blade's line");
            Assert.That(Mathf.Abs(local.z), Is.LessThan(3.6f), $"plume {i} within the blade");
            Assert.That(sources[i].Radius, Is.LessThan(1.2f), "a thin blade flame, not a bonfire");
        }
        float spread = Mathf.Abs(sword.InverseTransformPoint(sources[n - 1].Base).z - sword.InverseTransformPoint(sources[0].Base).z);
        Assert.That(spread, Is.GreaterThan(3.5f), "the plumes run the blade's length");

        // the sword swings a quarter turn and moves between captures: every plume turns with it (no 30 Hz step)
        var before = new Vector3[n];
        for (int i = 0; i < n; i++) before[i] = sword.InverseTransformPoint(sources[i].Base);
        sword.SetPositionAndRotation(sword.position + new Vector3(1f, 0.5f, -2f), Quaternion.Euler(0f, 90f, 30f));
        Assert.That(tracker.EmitSources(w.RootOf, sources, w.Shown), Is.EqualTo(n));
        for (int i = 0; i < n; i++)
            Assert.That(Vector3.Distance(sword.InverseTransformPoint(sources[i].Base), before[i]), Is.LessThan(1e-3f),
                $"plume {i} keeps its place on the blade");

        // the blade kind left Classic: no flame and the game's own sprites
        FireLook.BladeFireEnabled = false;
        Assert.That(tracker.EmitSources(w.RootOf, sources, w.Shown), Is.EqualTo(0));
        Assert.That(WeaponFireTracker.Taken(tracker.TakenMask, 4), Is.False);
    }

    [Test]
    public void WeaponFireChoosesTheBurningWeaponOfTwoAndNeverTheHead()
    {
        // owner report 2002: a flame on Tidus's head. A character with no weapon actor gets no flame (it was placed on
        // the character's root); one with two weapons gets it on the weapon the fire is drawn on.
        using var w = new FakeWeapons();
        w.Character(1, new Vector3(10f, 0f, 20f));
        w.Character(3, new Vector3(-5f, 0f, 15f));
        var doll = w.Add(15, 1, new Vector3(12f, 5f, 22f), new Vector3(1f, 1.2f, 0.8f), 1.4f);
        w.Add(16, 1, new Vector3(7f, 5f, 18f), new Vector3(0.6f, 0.6f, 0.6f), 1f);
        var cap = new FakeCapture();
        for (int i = 0; i < 4; i++) cap.Card(WeaponOwner(1), doll.position + new Vector3(0f, 0.5f * i, 0f));
        for (int i = 0; i < 4; i++) cap.Card(WeaponOwner(3), new Vector3(-5f, 6f + 0.4f * i, 15f));

        var tracker = new WeaponFireTracker();
        tracker.ObserveCapture(cap.Frame, 1, cap.OwnerOf, w.Actors, w.RootOf, w.Shown);
        var sources = new FireSource[WeaponFireTracker.MaxWeaponSources];
        int n = tracker.EmitSources(w.RootOf, sources, w.Shown);
        Assert.That(n, Is.EqualTo(1), "only the doll burns Remastered");
        Assert.That(Vector3.Distance(sources[0].Base, doll.position), Is.LessThan(1.6f));
        Assert.That(WeaponFireTracker.Taken(tracker.TakenMask, 3), Is.False, "Tidus without a weapon actor keeps the game's sprites");
        var sb = new System.Text.StringBuilder();
        tracker.Describe(sb);
        StringAssert.Contains("chr=3 kept=0 rejected=0 miss=NoWeapon", sb.ToString());

        // gear left Classic: the doll keeps the game's sprites too
        FireLook.GearFireEnabled = false;
        Assert.That(tracker.EmitSources(w.RootOf, sources, w.Shown), Is.EqualTo(0));
    }

    [Test]
    public void WeaponFireSkipsOnlyTheCharactersItPlaces()
    {
        FFXU.Runtime.Effects.Remaster.EffectReplacements.Reset();
        uint lulu = WeaponOwner(1), auron = WeaponOwner(4);
        Assert.That(FFXU.Runtime.Effects.Remaster.EffectReplacements.Offered(lulu), Is.True, "weapon fire never triggers FxEarlyDraws");
        FFXU.Runtime.Effects.Remaster.EffectReplacements.SkipWeaponFire = true;
        Assert.That(FFXU.Runtime.Effects.Remaster.EffectReplacements.Skips(null, lulu), Is.False, "no mask: nothing placed, nothing skipped");
        var mask = new ulong[4];
        mask[0] = 1UL << 1;
        FFXU.Runtime.Effects.Remaster.EffectReplacements.WeaponFireTaken = mask;
        Assert.That(FFXU.Runtime.Effects.Remaster.EffectReplacements.Skips(null, lulu), Is.True);
        Assert.That(FFXU.Runtime.Effects.Remaster.EffectReplacements.Skips(null, auron), Is.False);
        FFXU.Runtime.Effects.Remaster.EffectReplacements.Master = false;
        Assert.That(FFXU.Runtime.Effects.Remaster.EffectReplacements.Skips(null, lulu), Is.False, "Classic keeps every classic draw");
    }

    [Test]
    public void WeaponFireKindsParseFromTheCommandLine()
    {
        Assert.That(FireLook.ParseKinds(null, "blade"), Is.True);
        Assert.That(FireLook.ParseKinds("all", "gear"), Is.True);
        Assert.That(FireLook.ParseKinds("none", "blade"), Is.False);
        Assert.That(FireLook.ParseKinds("gear", "blade"), Is.False);
        Assert.That(FireLook.ParseKinds("gear", "gear"), Is.True);
        Assert.That(FireLook.ParseKinds("blade,gear", "blade"), Is.True);
        Assert.That(FFXU.Runtime.StateView3D.Elongation(new Vector3(0.3f, 0.5f, 7f)), Is.EqualTo(14f).Within(0.01f));
        Assert.That(FFXU.Runtime.StateView3D.Elongation(new Vector3(1f, 1.2f, 0.8f)), Is.LessThan(WeaponFireTracker.BladeElongation));
    }

    [Test]
    public void ABladeRunMidSwingIsClippedToTheWeapon()
    {
        // lane B178: Auron mid-swing, the trailing sprites put the fire's run 5 units past the blade's tip
        var blade = new Bounds(new Vector3(0f, 0f, 0f), new Vector3(10f, 1f, 1f)); // x -5..5
        Assert.That(WeaponFireTracker.ClipRun(new Vector3(4f, 0f, 0f), Vector3.right, 6f, blade, out float t0, out float t1), Is.True);
        Assert.That(t0, Is.EqualTo(-6f).Within(1e-4f), "the grip end is inside: kept");
        Assert.That(t1, Is.EqualTo(1f).Within(1e-4f), "the tip end stops at the blade's tip");
        // a run beside the weapon misses it entirely: no blade flame
        Assert.That(WeaponFireTracker.ClipRun(new Vector3(0f, 3f, 0f), Vector3.right, 4f, blade, out _, out _), Is.False);
        // a run along a flat axis inside the box keeps its full length
        Assert.That(WeaponFireTracker.ClipRun(Vector3.zero, Vector3.right, 2f, blade, out t0, out t1), Is.True);
        Assert.That(t1 - t0, Is.EqualTo(4f).Within(1e-4f));
    }

    [Test]
    public void AOnePlumeBaseStaysOnItsWeapon()
    {
        // lane B178: a compact plume (or a blade whose clipped run was too short) stands on its gear, never metres off
        var gear = new Bounds(new Vector3(0f, 10f, 0f), new Vector3(2f, 2f, 2f)); // 9..11 on y, -1..1 on x/z
        Vector3 trailing = new Vector3(4f, 10f, -3f);
        Vector3 p = WeaponFireTracker.ClampToBox(trailing, gear, WeaponFireTracker.BladeRunSlack);
        Assert.That(p.x, Is.EqualTo(1f + WeaponFireTracker.BladeRunSlack).Within(1e-4f));
        Assert.That(p.z, Is.EqualTo(-1f - WeaponFireTracker.BladeRunSlack).Within(1e-4f));
        Assert.That(p.y, Is.EqualTo(10f).Within(1e-4f), "inside on y: unchanged");
        Vector3 inside = new Vector3(0.5f, 9.5f, 0f);
        Assert.That(WeaponFireTracker.ClampToBox(inside, gear, 0.25f), Is.EqualTo(inside), "a base on the gear stays");
    }

    [Test]
    public void TheSwordHoldsItsFireNotAnArmourPieceByTheGrip()
    {
        // review must-fix 1: a forearm piece (w066..w098) or any small piece by the grip took the sword's fire, one
        // plume on the arm while the sword's own sprites were skipped. The weapon whose box holds the fire wins.
        Assert.That(WeaponFireTracker.IsArmourModel("w066"), Is.True);
        Assert.That(WeaponFireTracker.IsArmourModel("w098"), Is.True);
        Assert.That(WeaponFireTracker.IsArmourModel("w002"), Is.False);
        Assert.That(WeaponFireTracker.IsArmourModel("w099"), Is.False);
        Assert.That(WeaponFireTracker.IsArmourModel("c001"), Is.False);
        foreach (string piece in new[] { "w090", "w040" })
        {
            using var w = new FakeWeapons();
            w.Character(4, new Vector3(40f, 0f, 0f));
            var sword = w.Add(5, 4, new Vector3(40f, 5f, 0f), new Vector3(0.3f, 0.5f, 7f), 12f);
            // the piece sits by the grip, where the trailing sprites average
            w.Add(11, 4, sword.TransformPoint(new Vector3(0f, 0f, -1.5f)), new Vector3(0.6f, 0.6f, 0.6f), 1.2f, model: piece);
            var cap = new FakeCapture();
            uint auron = WeaponOwner(4);
            for (int i = 0; i < 9; i++) cap.Card(auron, sword.TransformPoint(new Vector3(0f, 0.1f, -3f + 0.75f * i)), 0.3f);
            var tracker = new WeaponFireTracker();
            tracker.ObserveCapture(cap.Frame, 1, cap.OwnerOf, w.Actors, w.RootOf, w.Shown);
            var sb = new System.Text.StringBuilder();
            tracker.Describe(sb);
            StringAssert.Contains("weapon=5 kind=Blade", sb.ToString(), piece + ": the sword holds the fire");
        }
    }

    [Test]
    public void ABladeRunOffTheBladeNeverBecomesAPlumeBesideIt()
    {
        FireLook.BladeStyle = BladeFireStyle.Plumes; // lane B178's plumes (lane B253 kept them as a style)
        // review must-fix 2: a run that missed the blade (sprites trailing mid-swing) became a large compact plume
        // where the sprites were, 2.6-3.8 units off the weapon. It keeps the settled blade flame, or places none.
        using var w = new FakeWeapons();
        w.Character(4, new Vector3(40f, 0f, 0f));
        var sword = w.Add(5, 4, new Vector3(40f, 5f, 0f), new Vector3(0.3f, 0.5f, 7f), 12f);
        uint auron = WeaponOwner(4);
        var off = new FakeCapture();
        for (int i = 0; i < 9; i++) off.Card(auron, sword.TransformPoint(new Vector3(2.5f, 0.1f, -3f + 0.75f * i)), 0.2f);
        var sources = new FireSource[WeaponFireTracker.MaxWeaponSources];

        // the first capture already off the blade: no flame, the game's own sprites
        var fresh = new WeaponFireTracker();
        fresh.ObserveCapture(off.Frame, 1, off.OwnerOf, w.Actors, w.RootOf, w.Shown);
        Assert.That(fresh.EmitSources(w.RootOf, sources, w.Shown), Is.EqualTo(0));
        Assert.That(WeaponFireTracker.Taken(fresh.TakenMask, 4), Is.False);
        var sb = new System.Text.StringBuilder();
        fresh.Describe(sb);
        StringAssert.Contains("miss=OffWeapon", sb.ToString());

        // settled on the blade, then a trailing capture: the flame stays on the blade, the kind stays Blade
        var on = new FakeCapture();
        for (int i = 0; i < 9; i++) on.Card(auron, sword.TransformPoint(new Vector3(0f, 0.1f, -3f + 0.75f * i)), 0.3f);
        var tracker = new WeaponFireTracker();
        tracker.ObserveCapture(on.Frame, 1, on.OwnerOf, w.Actors, w.RootOf, w.Shown);
        int n = tracker.EmitSources(w.RootOf, sources, w.Shown);
        tracker.ObserveCapture(off.Frame, 2, off.OwnerOf, w.Actors, w.RootOf, w.Shown);
        Assert.That(tracker.EmitSources(w.RootOf, sources, w.Shown), Is.EqualTo(n));
        for (int i = 0; i < n; i++)
        {
            Vector3 local = sword.InverseTransformPoint(sources[i].Base);
            Assert.That(Mathf.Abs(local.x), Is.LessThan(0.3f), $"plume {i} stays on the blade");
            Assert.That(sources[i].Radius, Is.LessThan(1.2f), "never the gear's bonfire");
        }
    }

    [Test]
    public void AShortBladeRunIsOneSmallPlumeOnTheBlade()
    {
        FireLook.BladeStyle = BladeFireStyle.Plumes; // lane B178's plumes (lane B253 kept them as a style)
        using var w = new FakeWeapons();
        w.Character(4, new Vector3(40f, 0f, 0f));
        var sword = w.Add(5, 4, new Vector3(40f, 5f, 0f), new Vector3(0.3f, 0.5f, 7f), 12f);
        uint auron = WeaponOwner(4);
        var cap = new FakeCapture();
        for (int i = 0; i < 4; i++) cap.Card(auron, sword.TransformPoint(new Vector3(0f, 0.1f, 2.6f + 0.1f * i)), 0.15f);
        var tracker = new WeaponFireTracker();
        tracker.ObserveCapture(cap.Frame, 1, cap.OwnerOf, w.Actors, w.RootOf, w.Shown);
        var sources = new FireSource[WeaponFireTracker.MaxWeaponSources];
        Assert.That(tracker.EmitSources(w.RootOf, sources, w.Shown), Is.EqualTo(1), "one plume");
        Assert.That(sources[0].Radius, Is.LessThan(1.2f), "a blade flame, not the gear's bonfire");
        Vector3 local = sword.InverseTransformPoint(sources[0].Base);
        Assert.That(local.z, Is.InRange(2.2f, 3.2f), "at the tip, where the fire is");
        var sb = new System.Text.StringBuilder();
        tracker.Describe(sb);
        StringAssert.Contains("kind=Blade", sb.ToString());
    }

    [Test]
    public void AFireNotPlacedThisCaptureGivesItsSpritesBackAtOnce()
    {
        // review should-fix 3: too few drawn points left the old flame burning (and the sprites skipped) for 3 captures
        using var w = new FakeWeapons();
        w.Character(1, new Vector3(20f, 0f, 30f));
        var doll = w.Add(15, 1, new Vector3(20f, 5f, 30f), new Vector3(1f, 1.2f, 0.8f), 1.5f);
        uint lulu = WeaponOwner(1);
        var good = new FakeCapture();
        for (int i = 0; i < 4; i++) good.Card(lulu, doll.position + new Vector3(0f, 0.4f * i, 0f));
        var thin = new FakeCapture();
        thin.Add(lulu, (doll.position, FakeCapture.Fire), (Vector3.zero, FakeCapture.UnsetColour));
        var empty = new FakeCapture();
        var tracker = new WeaponFireTracker();
        var sources = new FireSource[WeaponFireTracker.MaxWeaponSources];
        tracker.ObserveCapture(good.Frame, 1, good.OwnerOf, w.Actors, w.RootOf, w.Shown);
        Assert.That(tracker.EmitSources(w.RootOf, sources, w.Shown), Is.EqualTo(1));
        tracker.ObserveCapture(thin.Frame, 2, thin.OwnerOf, w.Actors, w.RootOf, w.Shown);
        Assert.That(tracker.EmitSources(w.RootOf, sources, w.Shown), Is.EqualTo(0), "drawn but not placed: dropped");
        Assert.That(WeaponFireTracker.Taken(tracker.TakenMask, 1), Is.False);

        // a capture with no fire of hers at all (the effect between frames) keeps the flame a few captures
        tracker.ObserveCapture(good.Frame, 3, good.OwnerOf, w.Actors, w.RootOf, w.Shown);
        tracker.ObserveCapture(empty.Frame, 4, empty.OwnerOf, w.Actors, w.RootOf, w.Shown);
        Assert.That(tracker.EmitSources(w.RootOf, sources, w.Shown), Is.EqualTo(1));
    }

    [Test]
    public void AScaledWeaponKeepsItsFireRunInWorldUnits()
    {
        FireLook.BladeStyle = BladeFireStyle.Plumes; // lane B178's plumes (lane B253 kept them as a style)
        // review should-fix 6: the run's length was in the weapon's local units, compared with world sizes
        using var w = new FakeWeapons();
        w.Character(4, new Vector3(40f, 0f, 0f));
        var sword = w.Add(5, 4, new Vector3(40f, 5f, 0f), new Vector3(0.3f, 0.5f, 7f), 12f);
        sword.localScale = new Vector3(2f, 2f, 2f);
        uint auron = WeaponOwner(4);
        var cap = new FakeCapture();
        // the fire runs 6 world units along a blade 7 world units long (the fake box is in world units)
        for (int i = 0; i < 9; i++) cap.Card(auron, sword.position + sword.forward * (-3f + 0.75f * i) + Vector3.up * 0.1f, 0.3f);
        var tracker = new WeaponFireTracker();
        tracker.ObserveCapture(cap.Frame, 1, cap.OwnerOf, w.Actors, w.RootOf, w.Shown);
        var sources = new FireSource[WeaponFireTracker.MaxWeaponSources];
        int n = tracker.EmitSources(w.RootOf, sources, w.Shown);
        Assert.That(n, Is.InRange(3, WeaponFireTracker.MaxBladePlumes));
        float spread = Vector3.Distance(sources[0].Base, sources[n - 1].Base);
        Assert.That(spread, Is.InRange(3.5f, 7.5f), "the plumes run the fire's world length, within the blade");
    }

    [Test]
    public void TurningOffWeaponFireOrFireLookStillRefreshesToRestoreClassicSprites()
    {
        // review fix: turning off FireLook.WeaponFireEnabled (e.g. ffxu.fire.tune{weapon_fire=false}) or FireLook.On
        // skipped RefreshWeaponFires, leaving ActiveWeapons, WeaponFireTaken, and paused classic skips stale.
        var fire = new FireReplacement();
        int refreshes = 0;
        fire.RefreshWeaponFires = () =>
        {
            refreshes++;
            if (!FireLook.WeaponFireOn) fire.UpdateWeaponFires(Array.Empty<FireSource>(), 0);
        };
        var ctx = new FFXU.Runtime.Effects.Remaster.EffectContext(1f / 60f, 1.0, null, null, false, null, Matrix4x4.identity);
        fire.UpdateWeaponFires(new[] { new FireSource { Base = Vector3.up, Radius = 1f, Height = 2f, IsWeaponFire = true } }, 1);
        Assert.That(fire.ActiveWeaponFires, Is.EqualTo(1));

        FireLook.Override = true;
        FireLook.WeaponFireEnabled = false;
        fire.Tick(null, ctx);
        Assert.That(refreshes, Is.EqualTo(1), "RefreshWeaponFires runs when weapon_fire turns off");
        Assert.That(fire.ActiveWeaponFires, Is.EqualTo(0), "stale weapon fire sources are cleared");

        fire.UpdateWeaponFires(new[] { new FireSource { Base = Vector3.up, Radius = 1f, Height = 2f, IsWeaponFire = true } }, 1);
        FireLook.WeaponFireEnabled = true;
        FireLook.Override = false;
        fire.Tick(null, ctx);
        Assert.That(refreshes, Is.EqualTo(2), "RefreshWeaponFires runs when FireLook.On turns off");
        Assert.That(fire.ActiveWeaponFires, Is.EqualTo(0), "stale weapon fire sources are cleared when fire turns off");
        fire.Dispose();
    }

    [Test]
    public void SwappingWeaponModelOrTransformLeavesNoStaleFire()
    {
        FireLook.BladeStyle = BladeFireStyle.Plumes; // lane B178's plumes (lane B253 kept them as a style)
        // review fix: equipping a different weapon in battle replaces the ActorNode/model on the same WeaponSlotId;
        // EmitSources must drop stale fire immediately, and a new Firestrike weapon must reset local settling cleanly.
        using var w = new FakeWeapons();
        w.Character(4, new Vector3(40f, 0f, 0f));
        var sword1 = w.Add(5, 4, new Vector3(40f, 5f, 0f), new Vector3(0.3f, 0.5f, 7f), 12f, model: "w021");
        uint auron = WeaponOwner(4);
        var cap1 = new FakeCapture();
        for (int i = 0; i < 9; i++) cap1.Card(auron, sword1.TransformPoint(new Vector3(0f, 0.1f, -3f + 0.75f * i)), 0.3f);

        var tracker = new WeaponFireTracker();
        var sources = new FireSource[WeaponFireTracker.MaxWeaponSources];
        for (int rev = 1; rev <= 6; rev++)
            tracker.ObserveCapture(cap1.Frame, rev, cap1.OwnerOf, w.Actors, w.RootOf, w.Shown);
        Assert.That(tracker.EmitSources(w.RootOf, sources, w.Shown), Is.GreaterThanOrEqualTo(3));

        // swap weapon on the same slot (5): new Transform + new model (e.g. non-Firestrike weapon equipped)
        var oldGo = w.Roots[5];
        var sword2Go = new GameObject("w022");
        sword2Go.transform.SetPositionAndRotation(new Vector3(40f, 5f, 0f), Quaternion.identity);
        w.Roots[5] = sword2Go;
        w.Actors[1] = new FFXU.Api.Actor { Slot = 5, Kind = 4, Parent = 4, Model = "w022" };
        UnityEngine.Object.DestroyImmediate(oldGo);

        // before the next capture arrives, EmitSources must emit nothing on the swapped weapon
        Assert.That(tracker.EmitSources(w.RootOf, sources, w.Shown), Is.EqualTo(0), "swapped Transform gets no stale fire");
        Assert.That(WeaponFireTracker.Taken(tracker.TakenMask, 4), Is.False, "swapped weapon keeps classic sprites until re-observed");

        // if the new sword also has Firestrike on a different local line, settling resets immediately (Samples = 1)
        var cap2 = new FakeCapture();
        for (int i = 0; i < 4; i++) cap2.Card(auron, sword2Go.transform.TransformPoint(new Vector3(0f, 0.1f, 2.5f + 0.1f * i)), 0.15f);
        tracker.ObserveCapture(cap2.Frame, 7, cap2.OwnerOf, w.Actors, w.RootOf, w.Shown);
        Assert.That(tracker.EmitSources(w.RootOf, sources, w.Shown), Is.EqualTo(1), "new weapon resets settling instead of blending old blade run");
        Assert.That(sword2Go.transform.InverseTransformPoint(sources[0].Base).z, Is.InRange(2.1f, 3.2f));
    }

    [Test]
    public void AZeroLengthClippedBladeStillUsesBladeStyle()
    {
        FireLook.BladeStyle = BladeFireStyle.Plumes; // lane B178's plumes (lane B253 kept them as a style)
        // review fix: a tangent ClipRun producing halfLen == 0 must stay in the Blade branch (not fall into Compact style).
        using var w = new FakeWeapons();
        w.Character(4, new Vector3(40f, 0f, 0f));
        var sword = w.Add(5, 4, new Vector3(40f, 5f, 0f), new Vector3(0.3f, 0.5f, 7f), 12f, model: "w021");
        uint auron = WeaponOwner(4);
        var cap = new FakeCapture();
        // points collapsed to a single position on the blade -> along == 0 -> halfLen == 0
        Vector3 tip = sword.TransformPoint(new Vector3(0f, 0.1f, 2.8f));
        cap.Add(auron, (tip, FakeCapture.Fire), (tip, FakeCapture.Fire), (tip, FakeCapture.Fire), (tip, FakeCapture.Fire));
        var tracker = new WeaponFireTracker();
        tracker.ObserveCapture(cap.Frame, 1, cap.OwnerOf, w.Actors, w.RootOf, w.Shown);
        var sources = new FireSource[WeaponFireTracker.MaxWeaponSources];
        Assert.That(tracker.EmitSources(w.RootOf, sources, w.Shown), Is.EqualTo(1));
        Assert.That(sources[0].FlameTaper, Is.EqualTo(0.62f).Within(1e-3f), "blade taper, not compact 0.48");
        Assert.That(sources[0].FlickerAmp, Is.EqualTo(0.18f).Within(1e-3f), "blade flicker, not compact 0.14");
    }

    [Test]
    public void EmitSourcesUsesFastIsShownPathWithoutCallingBoundsShown()
    {
        // review nit 12: EmitSources runs every rendered frame and only needs a bool visibility gate.
        using var w = new FakeWeapons();
        w.Character(1, new Vector3(20f, 0f, 30f));
        var doll = w.Add(15, 1, new Vector3(20f, 5f, 30f), new Vector3(1f, 1.2f, 0.8f), 1.5f);
        uint lulu = WeaponOwner(1);
        var cap = new FakeCapture();
        for (int i = 0; i < 4; i++) cap.Card(lulu, doll.position + new Vector3(0f, 0.4f * i, 0f));

        var tracker = new WeaponFireTracker();
        tracker.ObserveCapture(cap.Frame, 1, cap.OwnerOf, w.Actors, w.RootOf, w.Shown);

        int fullCalls = 0, fastCalls = 0;
        bool visible = true;
        WeaponShownFn countedShown = (ushort slot, out Bounds b, out float e) => { fullCalls++; return w.Shown(slot, out b, out e); };
        Func<ushort, bool> fastShown = slot => { fastCalls++; return visible; };

        var sources = new FireSource[WeaponFireTracker.MaxWeaponSources];
        Assert.That(tracker.EmitSources(w.RootOf, sources, countedShown, fastShown), Is.EqualTo(1));
        Assert.That(fastCalls, Is.EqualTo(1));
        Assert.That(fullCalls, Is.EqualTo(0), "fast bool-only gate avoids recomputing world bounds every frame");

        visible = false;
        Assert.That(tracker.EmitSources(w.RootOf, sources, countedShown, fastShown), Is.EqualTo(0));
        Assert.That(WeaponFireTracker.Taken(tracker.TakenMask, 1), Is.False, "hidden weapon via fast gate drops flame and restores classic sprites");
    }

    // ---- Lane B253 (weapon-flames): a blade burns as one continuous sheet -------------------------------------------

    /// <summary>Auron's sword (slot 5, held by 4) with Firestrike sprites along its blade, observed once.</summary>
    private static (FakeWeapons W, Transform Sword, WeaponFireTracker Tracker) BurningSword(Color? colour = null)
    {
        var w = new FakeWeapons();
        w.Character(4, new Vector3(40f, 0f, 0f));
        var sword = w.Add(5, 4, new Vector3(40f, 5f, 0f), new Vector3(0.3f, 0.5f, 7f), 12f);
        var cap = new FakeCapture();
        uint auron = WeaponOwner(4);
        Color c = colour ?? FakeCapture.Fire;
        for (int i = 0; i < 9; i++)
        {
            Vector3 p = sword.TransformPoint(new Vector3(0f, 0.1f, -3f + 0.75f * i));
            cap.Add(auron, (p + new Vector3(-0.3f, -0.3f, 0f), c), (p + new Vector3(0.3f, -0.3f, 0f), c),
                (p + new Vector3(0.3f, 0.3f, 0f), c), (p + new Vector3(-0.3f, 0.3f, 0f), c));
        }
        var tracker = new WeaponFireTracker();
        tracker.ObserveCapture(cap.Frame, 1, cap.OwnerOf, w.Actors, w.RootOf, w.Shown);
        return (w, sword, tracker);
    }

    /// <summary>Lane B276: Auron's sword burning, its sprites <paramref name="lead"/> off the blade (posed an update
    /// ahead of the drawn sword), observed with the weapon's own line.</summary>
    private static (FakeWeapons W, Transform Sword, WeaponFireTracker Tracker, FakeCapture Cap) BurningSwordOnLine(Vector3 lead)
    {
        var w = new FakeWeapons();
        w.Character(4, new Vector3(40f, 0f, 0f));
        var sword = w.Add(5, 4, new Vector3(40f, 5f, 0f), new Vector3(0.3f, 0.5f, 7f), 12f);
        var cap = SwordSprites(sword, lead);
        var tracker = new WeaponFireTracker();
        tracker.ObserveCapture(cap.Frame, 1, cap.OwnerOf, w.Actors, w.RootOf, w.Shown, w.Line);
        return (w, sword, tracker, cap);
    }

    private static FakeCapture SwordSprites(Transform sword, Vector3 lead)
    {
        var cap = new FakeCapture();
        uint auron = WeaponOwner(4);
        for (int i = 0; i < 9; i++)
        {
            Vector3 p = sword.TransformPoint(new Vector3(0f, 0.1f, -3f + 0.75f * i)) + lead;
            cap.Add(auron, (p + new Vector3(-0.3f, -0.3f, 0f), FakeCapture.Fire), (p + new Vector3(0.3f, -0.3f, 0f), FakeCapture.Fire),
                (p + new Vector3(0.3f, 0.3f, 0f), FakeCapture.Fire), (p + new Vector3(-0.3f, 0.3f, 0f), FakeCapture.Fire));
        }
        return cap;
    }

    private static float OffLine(Vector3 p, Transform sword, float half = 3.5f) =>
        TorchBobSelfTest.DistToSegment(p, sword.TransformPoint(new Vector3(0f, 0f, -half)), sword.TransformPoint(new Vector3(0f, 0f, half)));

    [Test]
    public void TheSheetSitsOnTheBladeAsDrawnNotWhereTheSpritesLead()
    {
        // owner report 2026-12-13_1358 (x1.5): the fire "doesn't stick to the sword". The game's sprites are posed at the
        // capture's update while the sword is drawn between updates, so mid-swing they lead it by a unit or more; the
        // anchor measured from them put the sheet there. On the weapon's own line the sheet's both ends are on the blade.
        var lead = new Vector3(1.2f, 0.4f, 0f);
        var (w, sword, tracker, _) = BurningSwordOnLine(lead);
        using var _w = w;
        var sources = new FireSource[WeaponFireTracker.MaxWeaponSources];
        var moment = new GameMoment(0.0, 1.0 / 30.0, 0.5f, false, false);
        Assert.That(tracker.EmitSources(w.RootOf, sources, w.Shown, null, 1f / 60f, moment), Is.EqualTo(1));
        var s = sources[0];
        Assert.That(s.BladeSheet, Is.True);
        Assert.That(OffLine(s.Base - s.BladeHalf, sword), Is.LessThan(0.02f), "the root on the blade");
        Assert.That(OffLine(s.Base + s.BladeHalf, sword), Is.LessThan(0.02f), "the tip end on the blade");
        Assert.That(2f * s.BladeHalf.magnitude, Is.InRange(5.0f, 7.0f), "the fire's run along the blade");

        // the sword turns and moves between captures: the sheet stays on it, frame after frame
        for (int f = 0; f < 6; f++)
        {
            sword.SetPositionAndRotation(sword.position + new Vector3(0.3f, -0.1f, 0.2f), sword.rotation * Quaternion.Euler(0f, 9f, 4f));
            tracker.EmitSources(w.RootOf, sources, w.Shown, null, 1f / 60f, moment);
            Assert.That(OffLine(sources[0].Base - sources[0].BladeHalf, sword), Is.LessThan(0.02f), $"frame {f}: root on the blade");
            Assert.That(OffLine(sources[0].Base + sources[0].BladeHalf, sword), Is.LessThan(0.02f), $"frame {f}: tip on the blade");
        }

        // B253's way (no line): the sheet sat where the sprites were, off the blade by their lead
        var legacy = new WeaponFireTracker();
        var cap = SwordSprites(sword, lead);
        legacy.ObserveCapture(cap.Frame, 1, cap.OwnerOf, w.Actors, w.RootOf, w.Shown);
        legacy.EmitSources(w.RootOf, sources, w.Shown, null, 1f / 60f);
        Assert.That(OffLine(sources[0].Base, sword), Is.GreaterThan(0.5f), "before: the sheet sat off the blade");
    }

    [Test]
    public void TheSheetDoesNotMoveOnTheBladeFromCaptureToCapture()
    {
        // the sprites lead the drawn sword one capture and trail it the next (the swing turns): the sheet's place on the
        // blade is the blade's, so it never re-settles from capture to capture
        var (w, sword, tracker, _) = BurningSwordOnLine(new Vector3(1f, 0f, 0f));
        using var _w = w;
        var sources = new FireSource[WeaponFireTracker.MaxWeaponSources];
        var moment = new GameMoment(0.0, 1.0 / 30.0, 0.5f, false, false);
        tracker.EmitSources(w.RootOf, sources, w.Shown, null, 1f / 60f, moment);
        Vector3 root0 = sword.InverseTransformPoint(sources[0].Base - sources[0].BladeHalf);
        for (int rev = 2; rev < 10; rev++)
        {
            var cap = SwordSprites(sword, new Vector3(rev % 2 == 0 ? -1f : 1f, 0.5f * (rev % 3 - 1), 0f));
            tracker.ObserveCapture(cap.Frame, rev, cap.OwnerOf, w.Actors, w.RootOf, w.Shown, w.Line);
            tracker.EmitSources(w.RootOf, sources, w.Shown, null, 1f / 60f, moment);
            Vector3 root = sword.InverseTransformPoint(sources[0].Base - sources[0].BladeHalf);
            Assert.That(Vector3.Distance(root, root0), Is.LessThan(0.02f), $"capture {rev}: the root stays put on the blade");
        }
    }

    /// <summary>
    /// Lane B276: the sword's middle swung at <paramref name="speedPerGameSecond"/> along x while the game runs at
    /// <paramref name="gameSpeed"/> (each update folds that many ticks) and frames are drawn at <paramref name="fps"/>, for
    /// <paramref name="gameSeconds"/> of game time; the lean the sheet ends with.
    /// </summary>
    private static Vector3 SwingLean(float gameSpeed, float fps, float speedPerGameSecond, float gameSeconds, bool gameTime = true)
    {
        var (w, sword, tracker, _) = BurningSwordOnLine(Vector3.zero);
        using var _w = w;
        var sources = new FireSource[WeaponFireTracker.MaxWeaponSources];
        Vector3 start = sword.position;
        const double update = 1.0 / 30.0;                 // real seconds between game updates
        double tickGame = gameSpeed / 30.0;               // game seconds an update carries
        double realEnd = gameSeconds / gameSpeed;
        int frames = Mathf.RoundToInt((float)(realEnd * fps));
        Vector3 lean = Vector3.zero;
        for (int f = 0; f <= frames; f++)
        {
            double real = f / (double)fps;
            int u = (int)Math.Floor(real / update);
            float alpha = (float)((real - u * update) / update);
            double prevGt = u * tickGame, curGt = (u + 1) * tickGame;
            double gt = prevGt + (curGt - prevGt) * alpha;  // the drawn moment (the characters' blend)
            sword.position = start + new Vector3((float)(gt * speedPerGameSecond), 0f, 0f);
            // B253's clock counted updates (one per 1/30 s of real time at any speed)
            float frameDt = 1f / fps;
            tracker.EmitSources(w.RootOf, sources, w.Shown, null, frameDt,
                gameTime ? new GameMoment(prevGt, curGt, alpha, false, false) : default);
            lean = sources[0].Lean;
        }
        return lean;
    }

    [Test]
    public void TheSwingTrailsTheSameAtEverySpeedAndFrameRate()
    {
        // owner report 2026-12-13_1358 (x1.5): the fire "overreacts to small movements". The trail measured the blade per
        // frame over the update clock, so a swing at x2 trailed twice as far as at x1. On game time a swing trails the same
        // at x1, x1.5, x2 and x4, at 60 or 144 frames a second.
        Vector3 reference = SwingLean(1f, 60f, 6f, 0.3f);
        Assert.That(reference.x, Is.LessThan(-0.15f), "a swing trails");
        foreach (var (speed, fps) in new[] { (1f, 144f), (1.5f, 60f), (1.5f, 120f), (2f, 60f), (4f, 60f), (4f, 144f) })
        {
            Vector3 lean = SwingLean(speed, fps, 6f, 0.3f);
            Assert.That(Vector3.Distance(lean, reference), Is.LessThan(0.04f * reference.magnitude),
                $"x{speed} at {fps} fps trails as at x1 ({lean.x:F3} vs {reference.x:F3})");
        }
        // B253's frame clock: x2 trailed about twice as far (the before)
        Vector3 before1 = SwingLean(1f, 60f, 6f, 0.3f, gameTime: false);
        Vector3 before2 = SwingLean(2f, 60f, 6f, 0.3f, gameTime: false);
        Assert.That(before2.magnitude, Is.GreaterThan(1.5f * before1.magnitude), "before: x2 overreacted");
    }

    [Test]
    public void TheTrailHoldsWhilePausedAndStartsOverAtACut()
    {
        var (w, sword, tracker, _) = BurningSwordOnLine(Vector3.zero);
        using var _w = w;
        var sources = new FireSource[WeaponFireTracker.MaxWeaponSources];
        double gt = 0;
        for (int f = 0; f < 20; f++)
        {
            sword.position += new Vector3(0.1f, 0f, 0f);
            gt += 1.0 / 60.0;
            tracker.EmitSources(w.RootOf, sources, w.Shown, null, 1f / 60f, new GameMoment(gt - 1.0 / 60.0, gt, 1f, false, false));
        }
        Vector3 lean = sources[0].Lean;
        Assert.That(lean.x, Is.LessThan(-0.1f), "swinging: trails");
        // paused: no game time passes, the lean holds (even if the drawn pose wobbles a little)
        sword.position += new Vector3(0.05f, 0f, 0f);
        tracker.EmitSources(w.RootOf, sources, w.Shown, null, 1f / 60f, new GameMoment(gt - 1.0 / 60.0, gt, 1f, true, false));
        Assert.That(Vector3.Distance(sources[0].Lean, lean), Is.LessThan(1e-4f), "paused: unchanged");
        // a cut: no trail from the old place
        sword.position += new Vector3(3f, 0f, 0f);
        gt += 1.0 / 60.0;
        tracker.EmitSources(w.RootOf, sources, w.Shown, null, 1f / 60f, new GameMoment(gt - 1.0 / 60.0, gt, 1f, false, true));
        Assert.That(sources[0].Lean.magnitude, Is.LessThan(1e-4f), "a cut starts over");
        // a jump faster than any swing (a new pose): none either
        sword.position += new Vector3(30f, 0f, 0f);
        gt += 1.0 / 60.0;
        tracker.EmitSources(w.RootOf, sources, w.Shown, null, 1f / 60f, new GameMoment(gt - 1.0 / 60.0, gt, 1f, false, false));
        Assert.That(sources[0].Lean.magnitude, Is.LessThan(1e-4f), "a jump never throws the flames sideways");
    }

    [Test]
    public void GearBurnsFromItsMeshNotWhereTheSpritesLead()
    {
        // compact gear (Lulu's doll): the plume stands on the gear as drawn, not on the sprites' centre
        using var w = new FakeWeapons();
        w.Character(2, new Vector3(20f, 0f, 30f));
        var doll = w.Add(15, 2, new Vector3(20f, 5f, 30f), new Vector3(1f, 1.2f, 0.8f), 1.5f);
        var cap = new FakeCapture();
        uint lulu = WeaponOwner(2);
        var lead = new Vector3(1.5f, 0f, 0.5f);
        for (int i = 0; i < 6; i++) cap.Card(lulu, doll.position + lead + new Vector3(0.1f * i, 0.3f * i, 0f));
        var tracker = new WeaponFireTracker();
        tracker.ObserveCapture(cap.Frame, 1, cap.OwnerOf, w.Actors, w.RootOf, w.Shown, w.Line);
        var sources = new FireSource[WeaponFireTracker.MaxWeaponSources];
        Assert.That(tracker.EmitSources(w.RootOf, sources, w.Shown, null, 1f / 60f, new GameMoment(0, 1.0 / 30.0, 0.5f, false, false)),
            Is.EqualTo(1));
        Assert.That(Vector3.Distance(GearMiddle(sources[0]), doll.position), Is.LessThan(0.01f), "on the doll");
        doll.position += new Vector3(-2f, 1f, 0f);
        tracker.EmitSources(w.RootOf, sources, w.Shown, null, 1f / 60f, new GameMoment(0, 1.0 / 30.0, 0.5f, false, false));
        Assert.That(Vector3.Distance(GearMiddle(sources[0]), doll.position), Is.LessThan(0.01f), "follows the doll as drawn");
    }

    [Test]
    public void GearFollowsItsMeshEveryDrawnFrameNotOnlyAtCaptures()
    {
        // review B276 (Lulu's doll 0.29 units off on the second drawn frame of an update at x1.5): a skinned gear's mesh
        // moves about its part between captures; the plume follows the line as drawn this frame, not the capture's copy
        using var w = new FakeWeapons();
        w.Character(2, new Vector3(20f, 0f, 30f));
        var doll = w.Add(15, 2, new Vector3(20f, 5f, 30f), new Vector3(1f, 1.2f, 0.8f), 1.5f);
        var cap = new FakeCapture();
        uint lulu = WeaponOwner(2);
        for (int i = 0; i < 6; i++) cap.Card(lulu, doll.position + new Vector3(0.1f * i, 0.3f * i, 0f));
        var tracker = new WeaponFireTracker();
        tracker.ObserveCapture(cap.Frame, 1, cap.OwnerOf, w.Actors, w.RootOf, w.Shown, w.Line);
        var sources = new FireSource[WeaponFireTracker.MaxWeaponSources];
        var moment = new GameMoment(0, 1.0 / 30.0, 0.5f, false, false);
        tracker.EmitSources(w.RootOf, sources, w.Shown, null, 1f / 60f, moment, w.Line);
        Assert.That(Vector3.Distance(GearMiddle(sources[0]), doll.position), Is.LessThan(0.01f), "on the doll at the capture");
        // the next drawn frame, same capture: the doll's mesh has moved 0.6 about its part
        w.Centres[15] = new Vector3(0.6f, 0.1f, 0f);
        tracker.EmitSources(w.RootOf, sources, w.Shown, null, 1f / 60f, moment, w.Line);
        Assert.That(Vector3.Distance(GearMiddle(sources[0]), doll.TransformPoint(w.Centres[15])), Is.LessThan(0.01f),
            "on the doll as drawn this frame");
    }

    [Test]
    public void ABladeBurnsAsOneSheetFromGripToTip()
    {
        // owner report 2026-12-13_0144: the plumes along Auron's sword read as separate cones. A blade is one source
        // whose run spans the fire's whole length on the blade's own line; plumes would be several sources.
        var (w, sword, tracker) = BurningSword();
        using var _ = w;
        Assert.That(FireLook.BladeStyle, Is.EqualTo(BladeFireStyle.Sheet), "the sheet is the default");
        var sources = new FireSource[WeaponFireTracker.MaxWeaponSources];
        Assert.That(tracker.EmitSources(w.RootOf, sources, w.Shown), Is.EqualTo(1), "one sheet, not a row of plumes");
        var s = sources[0];
        Assert.That(s.BladeSheet, Is.True);
        Assert.That(s.IsWeaponFire, Is.True);
        Vector3 grip = sword.InverseTransformPoint(s.Base - s.BladeHalf);
        Vector3 tip = sword.InverseTransformPoint(s.Base + s.BladeHalf);
        Assert.That(Mathf.Abs(tip.z - grip.z), Is.InRange(5.0f, 7.2f), "the sheet runs the fire's 6 units, within the blade");
        foreach (var end in new[] { grip, tip })
        {
            Assert.That(Mathf.Abs(end.x), Is.LessThan(0.3f), "both ends on the blade's line");
            Assert.That(Mathf.Abs(end.z), Is.LessThan(3.6f), "both ends on the blade");
        }
        Assert.That(s.Radius, Is.InRange(0.32f, 0.72f), "a tongue as thick as the blade, not a bonfire");
        Assert.That(s.Height, Is.InRange(0.9f, 2.6f));
        Assert.That(WeaponFireTracker.Taken(tracker.TakenMask, 4), Is.True, "the classic sprites give way to it");

        // B178's plumes stay a style: several sources
        FireLook.BladeStyle = BladeFireStyle.Plumes;
        Assert.That(tracker.EmitSources(w.RootOf, sources, w.Shown), Is.InRange(3, WeaponFireTracker.MaxBladePlumes));
        Assert.That(sources[0].BladeSheet, Is.False);
    }

    [Test]
    public void TheSheetFollowsTheBladeEveryFrame()
    {
        // the sheet turns with the sword between game updates (no 30 Hz step): its ends keep their place on the blade
        var (w, sword, tracker) = BurningSword();
        using var _ = w;
        var sources = new FireSource[WeaponFireTracker.MaxWeaponSources];
        tracker.EmitSources(w.RootOf, sources, w.Shown, null, 1f / 60f);
        Vector3 grip0 = sword.InverseTransformPoint(sources[0].Base - sources[0].BladeHalf);
        Vector3 tip0 = sword.InverseTransformPoint(sources[0].Base + sources[0].BladeHalf);
        sword.SetPositionAndRotation(sword.position + new Vector3(0.2f, 0.1f, -0.3f), Quaternion.Euler(0f, 90f, 30f));
        Assert.That(tracker.EmitSources(w.RootOf, sources, w.Shown, null, 1f / 60f), Is.EqualTo(1));
        Assert.That(Vector3.Distance(sword.InverseTransformPoint(sources[0].Base - sources[0].BladeHalf), grip0), Is.LessThan(1e-3f));
        Assert.That(Vector3.Distance(sword.InverseTransformPoint(sources[0].Base + sources[0].BladeHalf), tip0), Is.LessThan(1e-3f));
    }

    [Test]
    public void TheSheetsEndsStayOnTheWeaponAsDrawnNow()
    {
        // review B253 (census 04, outside-weapon=1.06): the run's smoothed length lags a fast swing, so an end could
        // sit off the weapon as drawn this frame. Each frame the run is clipped to the weapon's shown box (+slack).
        var (w, sword, tracker) = BurningSword();
        using var _ = w;
        var sources = new FireSource[WeaponFireTracker.MaxWeaponSources];
        w.Info[5] = (true, new Vector3(0.3f, 0.5f, 3f), 12f); // drawn shorter than the run seen at capture (6 units)
        Assert.That(tracker.EmitSources(w.RootOf, sources, w.Shown, null, 1f / 60f), Is.EqualTo(1));
        Assert.That(w.Shown(5, out Bounds box, out float _e), Is.True);
        var s = sources[0];
        foreach (var end in new[] { s.Base - s.BladeHalf, s.Base + s.BladeHalf })
            Assert.That(Mathf.Sqrt(box.SqrDistance(end)), Is.LessThanOrEqualTo(WeaponFireTracker.BladeRunSlack + 1e-3f),
                "each end on the weapon as drawn now");
        Assert.That(s.BladeHalf.magnitude, Is.InRange(1.5f, 1.5f + WeaponFireTracker.BladeRunSlack + 1e-3f),
            "the run keeps the drawn blade's whole length");
        Assert.That(sword.InverseTransformPoint(s.Base).z, Is.InRange(-0.3f, 0.3f), "centred on the drawn blade");
        Assert.That(s.Height, Is.InRange(0.9f, 2.6f), "height follows the clipped run");

        // a weapon whose box holds the whole run keeps it unchanged
        w.Info[5] = (true, new Vector3(0.3f, 0.5f, 7f), 12f);
        tracker.EmitSources(w.RootOf, sources, w.Shown, null, 1f / 60f);
        Assert.That(sources[0].BladeHalf.magnitude, Is.GreaterThan(2.5f));
    }

    [Test]
    public void TheSheetTrailsTheSwingAndStandsUpAgainWhenStill()
    {
        // the tops lean back against the blade's motion; a still or paused blade stands them up, a jump (a camera cut
        // or a new pose) starts with none
        var (w, sword, tracker) = BurningSword();
        using var _ = w;
        var sources = new FireSource[WeaponFireTracker.MaxWeaponSources];
        const float dt = 1f / 60f;
        tracker.EmitSources(w.RootOf, sources, w.Shown, null, dt);
        Assert.That(sources[0].Lean.magnitude, Is.LessThan(1e-4f), "first frame: no lean");
        // swinging +x at 6 units/s for a quarter second
        for (int f = 0; f < 15; f++)
        {
            sword.position += new Vector3(0.1f, 0f, 0f);
            tracker.EmitSources(w.RootOf, sources, w.Shown, null, dt);
        }
        Vector3 lean = sources[0].Lean;
        Assert.That(lean.x, Is.LessThan(-0.1f), "the tops trail behind the swing");
        Assert.That(lean.magnitude, Is.LessThanOrEqualTo(WeaponFireTracker.MaxLeanShare * sources[0].Height + 1e-4f));

        // a paused game (dt 0): the lean holds, the blade has not moved in game time
        tracker.EmitSources(w.RootOf, sources, w.Shown, null, 0f);
        Assert.That(Vector3.Distance(sources[0].Lean, lean), Is.LessThan(1e-4f), "paused: unchanged");

        // the blade stops: within half a second the flames stand up again
        for (int f = 0; f < 30; f++) tracker.EmitSources(w.RootOf, sources, w.Shown, null, dt);
        Assert.That(sources[0].Lean.magnitude, Is.LessThan(0.02f), "still: upright");

        // a jump of 20 units in one frame is a cut, not a swing
        sword.position += new Vector3(20f, 0f, 0f);
        tracker.EmitSources(w.RootOf, sources, w.Shown, null, dt);
        Assert.That(sources[0].Lean.magnitude, Is.LessThan(1e-4f), "a jump never throws the flames sideways");
    }

    [Test]
    public void ASheetThatWasNotDrawnStartsUprightAgain()
    {
        // B253 review: the trail is per weapon and per drawn run. A sheet that missed a frame (its weapon hidden, the
        // Plumes style, the blade kind off) must not measure a "swing" from where it was before the gap.
        var (w, sword, tracker) = BurningSword();
        using var _ = w;
        var sources = new FireSource[WeaponFireTracker.MaxWeaponSources];
        const float dt = 1f / 60f;
        bool visible = true;
        Func<ushort, bool> isShown = slot => visible;
        tracker.EmitSources(w.RootOf, sources, w.Shown, isShown, dt);

        // hidden for a frame while the sword moves 4 units (under the cut limit): no trail when it shows again
        visible = false;
        Assert.That(tracker.EmitSources(w.RootOf, sources, w.Shown, isShown, dt), Is.EqualTo(0));
        sword.position += new Vector3(4f, 0f, 0f);
        visible = true;
        Assert.That(tracker.EmitSources(w.RootOf, sources, w.Shown, isShown, dt), Is.EqualTo(1));
        Assert.That(sources[0].Lean.magnitude, Is.LessThan(1e-4f), "after a hidden frame: upright");

        // drawn as plumes for a frame, then back to the sheet: the same
        FireLook.BladeStyle = BladeFireStyle.Plumes;
        tracker.EmitSources(w.RootOf, sources, w.Shown, isShown, dt);
        sword.position += new Vector3(4f, 0f, 0f);
        FireLook.BladeStyle = BladeFireStyle.Sheet;
        tracker.EmitSources(w.RootOf, sources, w.Shown, isShown, dt);
        Assert.That(sources[0].Lean.magnitude, Is.LessThan(1e-4f), "after the plumes style: upright");

        // drawn every frame again: the swing trails as before
        sword.position += new Vector3(0.1f, 0f, 0f);
        tracker.EmitSources(w.RootOf, sources, w.Shown, isShown, dt);
        Assert.That(sources[0].Lean.x, Is.LessThan(0f), "drawn frame to frame: trails again");
    }

    [Test]
    public void TheSheetTakesTheClassicSpritesHue()
    {
        // Classic's blade fire is pale yellow; the sheet takes part of the sprites' hue, as measured
        var pale = new Color(0.5f, 0.47f, 0.3f, 0.5f);
        var (w, _, tracker) = BurningSword(pale);
        using var __ = w;
        var sources = new FireSource[WeaponFireTracker.MaxWeaponSources];
        tracker.EmitSources(w.RootOf, sources, w.Shown);
        var s = sources[0];
        Assert.That(s.HasLookStyle, Is.True);
        Assert.That(s.TintAmount, Is.EqualTo(WeaponFireTracker.SheetTint).Within(1e-4f));
        // review: pinned, not only "whatever the constant is": a third of the way to Classic's colour, the rest the
        // campfires' ramp (0 would lose Classic's colour, near 1 would wash the ramp's orange body out)
        Assert.That(s.TintAmount, Is.InRange(0.2f, 0.45f), "part of Classic's hue, the campfires' ramp beneath");
        Assert.That(s.TintR, Is.EqualTo(1f).Within(1e-3f), "largest channel 1");
        Assert.That(s.TintG, Is.EqualTo(0.94f).Within(0.01f));
        Assert.That(s.TintB, Is.EqualTo(0.6f).Within(0.01f));
        Assert.That(WeaponFireTracker.HueOf(Vector3.zero), Is.EqualTo(Vector3.zero), "black: no hue");
    }

    [Test]
    public void BladeStyleParsesAndResets()
    {
        Assert.That(FireLook.ParseStyle("sheet"), Is.EqualTo(BladeFireStyle.Sheet));
        Assert.That(FireLook.ParseStyle("PLUMES"), Is.EqualTo(BladeFireStyle.Plumes));
        Assert.That(FireLook.ParseStyle("cones"), Is.Null);
        Assert.That(FireLook.ParseStyle(null), Is.Null);
        FireLook.BladeStyle = BladeFireStyle.Plumes;
        FireLook.ResetTuning();
        Assert.That(FireLook.BladeStyle, Is.EqualTo(BladeFireStyle.Sheet), "a mod's unload gives the default back");
    }

    [Test]
    public void ASheetBuildsTwoSheetQuadsAndEmbersWithoutAllocating()
    {
        // the sheet is 2 quads (outer + inner, shader kinds 3/4) plus its embers; rebuilding it every frame allocates
        // nothing
        var camGo = new GameObject("SheetCam");
        var cam = camGo.AddComponent<Camera>();
        camGo.transform.position = new Vector3(0f, 6f, -14f);
        camGo.transform.LookAt(new Vector3(0f, 5f, 0f));
        var fire = new FireReplacement();
        try
        {
            var src = new FireSource
            {
                Base = new Vector3(0f, 5f, 0f), BladeSheet = true, BladeHalf = new Vector3(3f, 1f, 0.5f),
                Lean = new Vector3(-0.4f, 0f, 0f), Radius = 0.6f, Height = 1.8f, LightRadius = 8f, LightReach = 6f,
                LightPower = 0.3f, Intensity = 1.5f, Seed = 7u, Alpha = 0.94f, TempScale = 1f, FlickerAmp = 0.16f,
                FlameTaper = 0.66f, Turbulence = 1.15f, EmberCount = 6, EmberScale = 0.4f, HasLookStyle = true,
                IsWeaponFire = true,
            };
            fire.BuildForTest(src, cam, 1f / 60f, gamma: true);
            Assert.That(fire.Vertices, Is.EqualTo(4 * (2 + 6)), "2 sheet quads + 6 embers");
            Assert.That(fire.SmokeVertices, Is.EqualTo(0));
            var plume = src;
            plume.BladeSheet = false;
            fire.BuildForTest(plume, cam, 1f / 60f, gamma: true);
            Assert.That(fire.Vertices, Is.GreaterThan(4 * (2 + 6)), "a plume is a coal glow + 5 layers + embers: the sheet is not one");

            fire.BuildForTest(src, cam, 1f / 60f, gamma: true);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 20; i++) fire.BuildForTest(src, cam, 1f / 60f, gamma: true);
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.EqualTo(0), "0 B per frame");
        }
        finally
        {
            fire.Dispose();
            UnityEngine.Object.DestroyImmediate(camGo);
        }
    }

    /// <summary>Lane B300: where a compact flame's body is centred (its middle, <see cref="WeaponFireTracker.GearMiddle"/> up).</summary>
    private static Vector3 GearMiddle(in FireSource s) => s.Base + Vector3.up * (WeaponFireTracker.GearMiddle * s.Height);

    [Test]
    public void ACompactFlameIsSizedByItsGearNotBySpritesSpread()
    {
        // owner report 2026-12-13_2358 (mtgz01, Rikku's claw in Remastered: "too big, swallows her"): the claw w062
        // (about 5 x 6 x 6 drawn) got r 2.20 h 5.20, the old floors' and caps' top, from the sprites' 8-unit spread.
        // A compact flame is sized from the gear it burns on: a share of its middle side, within the gear bounds.
        using var w = new FakeWeapons();
        w.Character(6, new Vector3(40f, 0f, -30f));
        var claw = w.Add(11, 6, new Vector3(39f, 6.6f, -30.8f), new Vector3(4.6f, 6.1f, 5.8f), 2.4f);
        var cap = new FakeCapture();
        uint rikku = WeaponOwner(6);
        for (int i = 0; i < 16; i++)
            cap.Card(rikku, claw.position + new Vector3(1.4f * Mathf.Sin(i), -2.6f + 0.35f * i, 1.4f * Mathf.Cos(i)), 1.0f);
        var tracker = new WeaponFireTracker();
        tracker.ObserveCapture(cap.Frame, 1, cap.OwnerOf, w.Actors, w.RootOf, w.Shown, w.Line);
        var sources = new FireSource[WeaponFireTracker.MaxWeaponSources];
        Assert.That(tracker.EmitSources(w.RootOf, sources, w.Shown, null, 0f, default, w.Line), Is.EqualTo(1));
        var s = sources[0];
        Assert.That(s.BladeSheet, Is.False, "the claw is gear: one plume");
        Assert.That(s.Height, Is.LessThanOrEqualTo(WeaponFireTracker.GearHeightShare * 5.8f + 1e-3f), "no taller than its share of the claw");
        Assert.That(s.Radius, Is.LessThanOrEqualTo(WeaponFireTracker.GearRadiusShare * 5.8f + 1e-3f), "no wider than its share of the claw");
        Assert.That(s.Height, Is.LessThan(3.5f), "not the 5.2 bonfire that covered her");

        // a small doll with the same wide sprites: a small flame (the old floor alone was 2.2 tall, 0.9 wide)
        using var w2 = new FakeWeapons();
        w2.Character(5, new Vector3(20f, 0f, 30f));
        var doll = w2.Add(15, 5, new Vector3(20f, 5f, 30f), new Vector3(1.0f, 1.2f, 0.8f), 1.5f);
        var cap2 = new FakeCapture();
        for (int i = 0; i < 16; i++)
            cap2.Card(WeaponOwner(5), doll.position + new Vector3(0.4f * Mathf.Sin(i), 0.15f * i, 0.4f * Mathf.Cos(i)), 0.6f);
        var t2 = new WeaponFireTracker();
        t2.ObserveCapture(cap2.Frame, 1, cap2.OwnerOf, w2.Actors, w2.RootOf, w2.Shown, w2.Line);
        Assert.That(t2.EmitSources(w2.RootOf, sources, w2.Shown, null, 0f, default, w2.Line), Is.EqualTo(1));
        Assert.That(sources[0].Height, Is.LessThan(1.2f), "a doll's flame, not a campfire");
        Assert.That(sources[0].Radius, Is.LessThan(0.5f));
    }

    [Test]
    public void ACompactFlameBurnsOnItsGearNotOverTheBodyAboveIt()
    {
        // owner report 2026-12-13_2358: the plume stood on the claw's centre and rose its whole height from there, over
        // Rikku's hip and chest, with the claw itself showing under it. The flame's middle sits where the game's fire burns
        // on the gear as drawn, so its body spans the gear; its top never reaches far above the gear's own top.
        using var w = new FakeWeapons();
        w.Character(6, new Vector3(40f, 0f, -30f));
        var claw = w.Add(11, 6, new Vector3(39f, 6.6f, -30.8f), new Vector3(4.6f, 6.1f, 5.8f), 2.4f);
        var cap = new FakeCapture();
        for (int i = 0; i < 12; i++) cap.Card(WeaponOwner(6), claw.position + new Vector3(0.3f * (i % 3), -1.5f + 0.3f * i, 0f));
        var tracker = new WeaponFireTracker();
        tracker.ObserveCapture(cap.Frame, 1, cap.OwnerOf, w.Actors, w.RootOf, w.Shown, w.Line);
        var sources = new FireSource[WeaponFireTracker.MaxWeaponSources];
        var moment = new GameMoment(0, 1.0 / 30.0, 0.5f, false, false);
        Assert.That(tracker.EmitSources(w.RootOf, sources, w.Shown, null, 1f / 60f, moment, w.Line), Is.EqualTo(1));
        var s = sources[0];
        var onClaw = new Vector3(0.3f, 0.15f, 0f); // the sprites' centre on the claw
        Assert.That(Vector3.Distance(GearMiddle(s), claw.position + onClaw), Is.LessThan(0.01f), "the flame's middle on the claw");
        Assert.That(s.Base.y, Is.LessThan(claw.position.y), "it starts below the claw's centre, not on it");
        float clawTop = claw.position.y + 0.5f * 6.1f;
        Assert.That(s.Base.y + s.Height, Is.LessThanOrEqualTo(clawTop + 0.5f), "its top stays by the claw's top, not over her chest");
        // the claw swings up: the flame goes with it, its middle still on the claw
        claw.position += new Vector3(1f, 2.5f, -0.5f);
        tracker.EmitSources(w.RootOf, sources, w.Shown, null, 1f / 60f, moment, w.Line);
        Assert.That(Vector3.Distance(GearMiddle(sources[0]), claw.position + onClaw), Is.LessThan(0.01f), "follows the claw as drawn");
    }

    [Test]
    public void AGearBurnsWhereTheGamesFireBurnsOnItNotInsideIt()
    {
        // lane B300 (Wakka's ball w045, about 6 across): the plume on the ball's centre was hidden inside the ball in
        // Remastered, while Classic shows the fire on its surface. The plume's middle goes where the game's fire burns on
        // the gear, in the gear's own space, so it follows the gear as it turns.
        using var w = new FakeWeapons();
        w.Character(3, new Vector3(22f, 0f, -86f));
        var ball = w.Add(11, 3, new Vector3(22.4f, 9.5f, -86.2f), new Vector3(6.4f, 5.8f, 5.8f), 1.0f);
        var cap = new FakeCapture();
        var surface = new Vector3(-0.45f, 0.5f, 2.6f); // on the ball's skin, towards the camera
        for (int i = 0; i < 12; i++)
            cap.Card(WeaponOwner(3), ball.position + surface + new Vector3(0.25f * Mathf.Sin(i), 0.2f * Mathf.Cos(i), 0.1f * (i % 2)));
        var tracker = new WeaponFireTracker();
        tracker.ObserveCapture(cap.Frame, 1, cap.OwnerOf, w.Actors, w.RootOf, w.Shown, w.Line);
        var sources = new FireSource[WeaponFireTracker.MaxWeaponSources];
        var moment = new GameMoment(0, 1.0 / 30.0, 0.5f, false, false);
        Assert.That(tracker.EmitSources(w.RootOf, sources, w.Shown, null, 1f / 60f, moment, w.Line), Is.EqualTo(1));
        Vector3 mid = GearMiddle(sources[0]);
        Vector3 fire = ball.position + surface + new Vector3(0f, 0f, 0.05f);
        Assert.That(Vector3.Distance(mid, fire), Is.LessThan(0.3f), "on the ball's surface where the game burns");
        Assert.That(Vector3.Distance(mid, ball.position), Is.GreaterThan(2f), "not buried at the ball's centre");
        // the ball turns half round in the hand: the fire stays on the same spot of the ball
        ball.rotation = Quaternion.Euler(0f, 180f, 0f);
        tracker.EmitSources(w.RootOf, sources, w.Shown, null, 1f / 60f, moment, w.Line);
        Assert.That(Vector3.Distance(GearMiddle(sources[0]), ball.TransformPoint(surface + new Vector3(0f, 0f, 0.05f))),
            Is.LessThan(0.3f), "turns with the ball");
        // a capture mid-swing whose sprites trail off the ball leaves the settled spot alone
        var trail = new FakeCapture();
        for (int i = 0; i < 12; i++) trail.Card(WeaponOwner(3), ball.position + new Vector3(4.5f, 0.1f * i, 0f));
        tracker.ObserveCapture(trail.Frame, 2, trail.OwnerOf, w.Actors, w.RootOf, w.Shown, w.Line);
        tracker.EmitSources(w.RootOf, sources, w.Shown, null, 1f / 60f, moment, w.Line);
        Assert.That(Vector3.Distance(GearMiddle(sources[0]), ball.TransformPoint(surface + new Vector3(0f, 0f, 0.05f))),
            Is.LessThan(0.3f), "a trail off the gear does not move it");
    }

    [Test]
    public void GearFlameSizeFollowsTheGearsMiddleSideWithinItsBounds()
    {
        // lane B300: every compact gear (claws, dolls, a ball, an enemy's burning club) by one rule
        WeaponFireTracker.GearFlameSize(new Vector3(4.6f, 6.1f, 5.8f), out float r, out float h);
        Assert.That(h, Is.EqualTo(WeaponFireTracker.GearHeightShare * 5.8f).Within(1e-4f), "the middle side, whatever its axis");
        Assert.That(r, Is.EqualTo(WeaponFireTracker.GearRadiusShare * 5.8f).Within(1e-4f));
        WeaponFireTracker.GearFlameSize(new Vector3(5.8f, 4.6f, 6.1f), out float r2, out float h2);
        Assert.That(h2, Is.EqualTo(h).Within(1e-5f), "turning the gear does not change its flame");
        Assert.That(r2, Is.EqualTo(r).Within(1e-5f));
        WeaponFireTracker.GearFlameSize(new Vector3(0.1f, 0.1f, 0.1f), out float rs, out float hs);
        Assert.That(hs, Is.EqualTo(WeaponFireTracker.GearMinHeight));
        Assert.That(rs, Is.EqualTo(WeaponFireTracker.GearMinRadius));
        WeaponFireTracker.GearFlameSize(new Vector3(40f, 40f, 40f), out float rb, out float hb);
        Assert.That(hb, Is.EqualTo(WeaponFireTracker.GearMaxHeight));
        Assert.That(rb, Is.EqualTo(WeaponFireTracker.GearMaxRadius));
    }
}
