// FFXU (lane B59, intro-fire): EditMode tests for the opening black overlay, credits pass, smoothed texture animations, and fire features.
using System.Collections.Generic;
using System.IO;
using System.Text;
using FFXU.Runtime;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Effects.Remaster;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.Fire;
using FFXU.Tests;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

public sealed class IntroFireTests
{
    // These tests need the Remastered fire look; pin it instead of reading the machine's saved look (lane B125).
    [SetUp]
    public void SetUp() => LiveLook.ResetForTest(classic: false, pinned: false);

    [TearDown]
    public void TearDown() => LiveLook.ForgetForTest();

    private static EffectDrawView.Frame MakeUi2dFrame(float blackAlpha, bool withCredits)
    {
        var frame = new EffectDrawView.Frame();
        // Draw 0: full-screen black cover quad in Pass::Ui2d (matching lo/loopdemo's 13728_256_256 draw).
        if (blackAlpha >= 0f)
        {
            int first = frame.VertexCount;
            int idxFirst = frame.IndexCount;
            frame.Positions[first + 0] = new Vector3(-1876f, -2296f, 0f);
            frame.Positions[first + 1] = new Vector3(3796f, -2296f, 0f);
            frame.Positions[first + 2] = new Vector3(3796f, 3376f, 0f);
            frame.Positions[first + 3] = new Vector3(-1876f, 3376f, 0f);
            var col = new Color(0.5f, 0.5f, 0.5f, blackAlpha);
            for (int k = 0; k < 4; k++) frame.Colours[first + k] = col;
            frame.Uvs[first + 0] = new Vector2(0f, 0.06f);
            frame.Uvs[first + 1] = new Vector2(0f, 0.06f);
            frame.Uvs[first + 2] = new Vector2(0f, 0f);
            frame.Uvs[first + 3] = new Vector2(0f, 0f);
            frame.Indices[idxFirst + 0] = 0; frame.Indices[idxFirst + 1] = 1; frame.Indices[idxFirst + 2] = 2;
            frame.Indices[idxFirst + 3] = 0; frame.Indices[idxFirst + 4] = 2; frame.Indices[idxFirst + 5] = 3;
            frame.VertexCount += 4;
            frame.IndexCount += 6;
            // D3D premultiplied alpha blend: enable=1, src=One(2), dst=InvSrcAlpha(6), op=Add(1), srcA=One(2), dstA=InvSrcAlpha(6), opA=Add(1), mask=15
            int blendAt = frame.BlendCount;
            frame.Blends[blendAt + 0] = 1; frame.Blends[blendAt + 1] = 2; frame.Blends[blendAt + 2] = 6; frame.Blends[blendAt + 3] = 1;
            frame.Blends[blendAt + 4] = 2; frame.Blends[blendAt + 5] = 6; frame.Blends[blendAt + 6] = 1; frame.Blends[blendAt + 7] = 15;
            frame.BlendCount += 8;
            frame.Draws.Add(new EffectDrawView.Draw
            {
                Flags = 0x8,
                Pass = ScreenFadeView.PassUi2d,
                Technique = 1,
                Texture = "event/obj/lo/loopdemo/tex/D3D11/13728_256_256.dds.phyre",
                First = first,
                Vertices = 4,
                IndexFirst = idxFirst,
                IndexCount = 6,
                AddressU = 1,
                AddressV = 1,
                BlendAt = blendAt
            });
        }

        // Draw 1: title-card credits glyph quad centered in 1920x1080 ortho space.
        if (withCredits)
        {
            int first = frame.VertexCount;
            int idxFirst = frame.IndexCount;
            frame.Positions[first + 0] = new Vector3(-200f, -40f, 0f);
            frame.Positions[first + 1] = new Vector3(200f, -40f, 0f);
            frame.Positions[first + 2] = new Vector3(200f, 40f, 0f);
            frame.Positions[first + 3] = new Vector3(-200f, 40f, 0f);
            var col = new Color(0.5f, 0.5f, 0.5f, 0.5f);
            for (int k = 0; k < 4; k++) frame.Colours[first + k] = col;
            frame.Uvs[first + 0] = new Vector2(0.1f, 0.5f);
            frame.Uvs[first + 1] = new Vector2(0.9f, 0.5f);
            frame.Uvs[first + 2] = new Vector2(0.9f, 0.6f);
            frame.Uvs[first + 3] = new Vector2(0.1f, 0.6f);
            frame.Indices[idxFirst + 0] = 0; frame.Indices[idxFirst + 1] = 1; frame.Indices[idxFirst + 2] = 2;
            frame.Indices[idxFirst + 3] = 0; frame.Indices[idxFirst + 4] = 2; frame.Indices[idxFirst + 5] = 3;
            frame.VertexCount += 4;
            frame.IndexCount += 6;
            frame.Draws.Add(new EffectDrawView.Draw
            {
                Flags = 0x8,
                Pass = ScreenFadeView.PassUi2d,
                Technique = 1,
                Texture = "event/obj/lo/loopdemo/tex/D3D11/13728_256_256.dds.phyre",
                First = first,
                Vertices = 4,
                IndexFirst = idxFirst,
                IndexCount = 6,
                AddressU = 1,
                AddressV = 1,
                BlendAt = -1
            });
        }
        return frame;
    }

    [Test]
    public void OpeningBlackFadeMatchesGameTimingAndCredits()
    {
        var fade = new ScreenFadeView();

        // Held opaque black with title-card credits (EF=15..250: vertex alpha 0.5 -> x2 = 1.0).
        var held = MakeUi2dFrame(0.5f, withCredits: true);
        fade.Tick(held);
        Assert.That(fade.HasUi2d, Is.True);
        Assert.That(fade.Ui2dDrawCount, Is.EqualTo(2));
        Assert.That(fade.OverlayBlackAlpha, Is.EqualTo(1f).Within(1e-4f), "opening black cover must be opaque when game holds alpha 0.5");

        // Halfway gone (EF=315: vertex alpha 0.25 -> x2 = 0.5).
        var halfway = MakeUi2dFrame(0.25f, withCredits: true);
        fade.Tick(halfway);
        Assert.That(fade.OverlayBlackAlpha, Is.EqualTo(0.5f).Within(1e-4f), "halfway faded cover reports 0.5 opacity");

        // Credits only, black cover gone (EF=390+).
        var creditsOnly = MakeUi2dFrame(-1f, withCredits: true);
        fade.Tick(creditsOnly);
        Assert.That(fade.HasUi2d, Is.True);
        Assert.That(fade.Ui2dDrawCount, Is.EqualTo(1));
        Assert.That(fade.OverlayBlackAlpha, Is.EqualTo(0f), "credits quad alone is not a full-screen black cover");

        // Empty capture clears everything.
        fade.Tick(new EffectDrawView.Frame());
        Assert.That(fade.HasUi2d, Is.False);
        Assert.That(fade.Ui2dDrawCount, Is.EqualTo(0));
        Assert.That(fade.OverlayBlackAlpha, Is.EqualTo(0f));
    }

    [Test]
    public void ScreenFilterIsBlackWhenGameHoldsBlackFade()
    {
        Assert.That(ScreenFilterView.Alpha(3, 1, 30), Is.EqualTo(1f), "mode 3 held fade is solid black");
        Assert.That(ScreenFilterView.Alpha(2, 30, 30), Is.EqualTo(1f), "mode 2 start of fade-from-black is solid black");
        Assert.That(ScreenFilterView.Alpha(2, 15, 30), Is.EqualTo(0.5f).Within(0.02f), "mode 2 midpoint is halfway faded");
        Assert.That(ScreenFilterView.Alpha(2, 0, 30), Is.EqualTo(0f), "mode 2 end is transparent");
    }

    [Test]
    public void Ui2dOverlayBuildsBlackCoverEvenBeforeAtlasFinishesLoading()
    {
        using var overlay = new Ui2dOverlay();
        var frame = MakeUi2dFrame(0.5f, withCredits: true);
        overlay.Sync(frame, 1, null);
        Assert.That(overlay.HasDraws, Is.True, "solid black cover draws immediately with fallback black texture so no flash frame leaks");

        // Empty capture removes all draws.
        overlay.Sync(new EffectDrawView.Frame(), 2, null);
        Assert.That(overlay.HasDraws, Is.False);
    }

    [Test]
    public void Ui2dProjectionMapsOrthoCornersIntoNdc()
    {
        var proj = Ui2dOverlay.Projection(16f / 9f, false);
        var topRight = proj.MultiplyPoint(new Vector3(960f, 540f, 0f));
        var bottomLeft = proj.MultiplyPoint(new Vector3(-960f, -540f, 0f));
        Assert.That(topRight.x, Is.EqualTo(1f).Within(1e-4f));
        Assert.That(Mathf.Abs(topRight.y), Is.EqualTo(1f).Within(1e-4f));
        Assert.That(bottomLeft.x, Is.EqualTo(-1f).Within(1e-4f));
        Assert.That(Mathf.Abs(bottomLeft.y), Is.EqualTo(1f).Within(1e-4f));
    }

    private static (byte[] Bytes, int Length) TexAnimState(uint update, string name, uint frame, uint total, bool playing)
    {
        using var s = new MemoryStream();
        using var w = new BinaryWriter(s);
        w.Write(Encoding.ASCII.GetBytes("TXAN"));
        w.Write(update);
        w.Write(1u);
        w.Write(frame);
        w.Write(total);
        w.Write((byte)(playing ? 1 : 0));
        var nb = Encoding.ASCII.GetBytes(name);
        w.Write((byte)nb.Length);
        w.Write(nb);
        return (s.ToArray(), (int)s.Length);
    }

    private static TextureAnimations MakeFlameTexAnim(out Material mat, out Texture2D[] frames)
    {
        const string json = @"{""format"": 1, ""animations"": [{""name"": ""12032_19_000_000"", ""interval"": 0.1, ""frames"": [""f0"",""f1"",""f2"",""f3"",""f4"",""f5""], ""materials"": [0]}]}";
        var rows = TextureAnimations.Parse(json);
        var own = new Texture2D(2, 2) { name = "own" };
        mat = new Material(Resources.Load<Shader>("ClassicLayer"));
        mat.SetTexture(Shader.PropertyToID("_Tex"), own);
        rows[0].Materials.Add((mat, own));
        var anims = new TextureAnimations(rows, "/map/znkd/znkd06/");
        frames = new Texture2D[6];
        for (int i = 0; i < frames.Length; i++)
        {
            frames[i] = new Texture2D(2, 2) { name = "f" + i };
            anims.Set(rows[0], i, frames[i]);
        }
        return anims;
    }

    [Test]
    public void SpedUpTextureAnimationDoesNotPopAcrossSkippedFramesInOneDraw()
    {
        var anims = MakeFlameTexAnim(out var mat, out var frames);
        try
        {
            var a = anims.Animations[0];
            var s0 = TexAnimState(10, a.Name, 0, 6, true);
            anims.Apply(s0.Bytes, s0.Length);
            anims.Step(1f / 60f, 2.0, false);
            anims.Show();
            Assert.That(a.DisplayFrame, Is.EqualTo(0));

            // Game jumps two frames at once (0 -> 2) at 2x speed.
            var s2 = TexAnimState(12, a.Name, 2, 6, true);
            anims.Apply(s2.Bytes, s2.Length);
            anims.Step(1f / 60f, 2.0, false);
            anims.Show();

            Assert.That(a.DisplayFrame, Is.LessThan(2), "sped-up animation must not pop straight to frame 2 in a single draw");
            Assert.That(a.BlendWeight, Is.GreaterThan(0f).And.LessThan(1f), "first draw after jump blends smoothly toward the next frame");

            // Stepping further passes smoothly through frame 1 before reaching frame 2.
            bool sawFrame1 = false;
            for (int step = 0; step < 12; step++)
            {
                anims.Step(1f / 60f, 2.0, false);
                anims.Show();
                if (a.DisplayFrame == 1) sawFrame1 = true;
            }
            Assert.That(sawFrame1, Is.True, "intermediate frame 1 must be traversed rather than skipped");
            Assert.That(a.DisplayFrame, Is.EqualTo(2));

            // Wrap-around jump at 4x (5 -> 1): must not pop to 1 in one draw.
            var s5 = TexAnimState(20, a.Name, 5, 6, true);
            anims.Apply(s5.Bytes, s5.Length);
            for (int step = 0; step < 16; step++) { anims.Step(1f / 60f, 4.0, false); anims.Show(); }
            Assert.That(a.DisplayFrame, Is.EqualTo(5));

            var sWrap = TexAnimState(24, a.Name, 1, 6, true);
            anims.Apply(sWrap.Bytes, sWrap.Length);
            anims.Step(1f / 60f, 4.0, false);
            anims.Show();
            Assert.That(a.DisplayFrame, Is.Not.EqualTo(1), "wrap-around jump 5 -> 1 at 4x must not pop to 1 in one draw");
            Assert.That(a.BlendWeight, Is.GreaterThan(0f));

            // Back at 1x: snaps cleanly to exact game frame with zero blend.
            anims.Step(1f / 60f, 1.0, false);
            anims.Show();
            Assert.That(a.DisplayFrame, Is.EqualTo(1));
            Assert.That(a.BlendWeight, Is.EqualTo(0f));
            Assert.That(mat.GetTexture(Shader.PropertyToID("_Tex")), Is.SameAs(frames[1]));

            // Zero steady-state allocations above 1x.
            var s3 = TexAnimState(30, a.Name, 3, 6, true);
            var s4 = TexAnimState(31, a.Name, 4, 6, true);
            int flip = 0;
            Allocations.None("smoothed texture animation step", () =>
            {
                for (int i = 0; i < 32; i++)
                {
                    var st = (flip++ & 1) == 0 ? s3 : s4;
                    anims.Apply(st.Bytes, st.Length);
                    anims.Step(1f / 60f, 2.0, false);
                    anims.Show();
                }
            });
        }
        finally
        {
            var own = anims.Animations[0].Materials[0].Own;
            anims.Dispose();
            Object.DestroyImmediate(mat);
            if (own != null) Object.DestroyImmediate(own);
        }
    }

    [Test]
    public void FireLookRespectsClassicAndFireOffFlag()
    {
        Assert.That(FireLook.Parse("off"), Is.False);
        Assert.That(FireLook.Parse("classic"), Is.False);
        Assert.That(FireLook.Parse("on"), Is.True);
        Assert.That(FireLook.Parse("remastered"), Is.True);
        Assert.That(FireLook.Parse(null), Is.Null);

        Assert.That(FireLook.Effective(null, forceClassic: false, remasteredEffects: true), Is.True, "on by default in Remastered");
        Assert.That(FireLook.Effective(false, forceClassic: false, remasteredEffects: true), Is.False, "--fire=off disables fire in Remastered");
        Assert.That(FireLook.Effective(null, forceClassic: true, remasteredEffects: true), Is.False, "--look=classic always keeps Classic fire");
        Assert.That(FireLook.Effective(true, forceClassic: true, remasteredEffects: true), Is.False, "--look=classic overrides --fire=on");
        Assert.That(FireLook.Effective(null, forceClassic: false, remasteredEffects: false), Is.False, "RemasteredEffects off disables fire");
    }

    [Test]
    public void FireDetectorFindsBraziersAndIgnoresAlwaysAtOneCandlesAndCoolEffects()
    {
        var frame = new EffectDrawView.Frame();
        var ids = new List<string>();

        void AddCard(string id, Vector3 center, float w, float h, Color col, uint flags)
        {
            int first = frame.VertexCount;
            int idxFirst = frame.IndexCount;
            frame.Positions[first + 0] = center + new Vector3(-w * 0.5f, 0f, 0f);
            frame.Positions[first + 1] = center + new Vector3(w * 0.5f, 0f, 0f);
            frame.Positions[first + 2] = center + new Vector3(w * 0.5f, h, 0f);
            frame.Positions[first + 3] = center + new Vector3(-w * 0.5f, h, 0f);
            for (int k = 0; k < 4; k++) frame.Colours[first + k] = col;
            frame.Indices[idxFirst + 0] = 0; frame.Indices[idxFirst + 1] = 1; frame.Indices[idxFirst + 2] = 2;
            frame.Indices[idxFirst + 3] = 0; frame.Indices[idxFirst + 4] = 2; frame.Indices[idxFirst + 5] = 3;
            frame.VertexCount += 4;
            frame.IndexCount += 6;
            frame.Draws.Add(new EffectDrawView.Draw
            {
                Pass = EffectDrawView.PassMain,
                Flags = flags,
                First = first,
                Vertices = 4,
                IndexFirst = idxFirst,
                IndexCount = 6,
                BlendAt = -1
            });
            ids.Add(id);
        }

        // 0: big warm brazier flame card -> should be detected
        AddCard("luka00-fp3", new Vector3(10, 0, 20), 6f, 9f, new Color(0.95f, 0.45f, 0.08f, 0.8f), 0xA);
        // 1: temple candle on AlwaysAtOne -> must NOT be touched
        AddCard("bsyt03-fp0", new Vector3(0, 0, 0), 5f, 8f, new Color(0.95f, 0.50f, 0.10f, 0.8f), 0xA);
        // 2: cool blue additive waterfall/pyrefly -> must NOT be detected
        AddCard("bsil05-fp99", new Vector3(20, 0, 0), 6f, 10f, new Color(0.20f, 0.70f, 0.95f, 0.8f), 0xA);
        // 3: non-additive warm card -> must NOT be detected
        AddCard("luka00-fp9", new Vector3(-10, 0, 0), 6f, 10f, new Color(0.95f, 0.45f, 0.08f, 0.8f), 0x8);
        // 4: warm additive square lamp glow (the S.S. Liki's deck lamps, slik04) -> must NOT be detected
        AddCard("slik04-fp3", new Vector3(30, 14, 40), 14.9f, 15.5f, new Color(0.95f, 0.55f, 0.15f, 0.8f), 0xA);

        var found = new List<FireSource>(FireDetector.MaxDetected);
        FireDetector.DetectExtraFires(frame, i => ids[i], found);
        Assert.That(found, Has.Count.EqualTo(1));
        Assert.That(found[0].Base.x, Is.EqualTo(10f).Within(0.1f));
        Assert.That(found[0].Height, Is.EqualTo(9f).Within(0.1f));

        // Campfire is never on AlwaysAtOne.
        Assert.That(AlwaysAtOne.Effect(FireReplacement.CampfireKey), Is.False, "campfire must speed up smoothly, not freeze at 1x");
    }

    [Test]
    public void FireDetectorKeepsTwelveBraziersAndItsOwnHiddenCards()
    {
        // lane B65: Kilika temple (klyt05) has 12 brazier cards; each detected one is registered so the game's card is
        // skipped. A registered card is still in the capture: the detector must keep finding the fire's own cards
        // (or the flame would go and the card come back every other capture), and never take someone else's key.
        var frame = new EffectDrawView.Frame();
        var ids = new List<string>();
        for (int i = 0; i < 12; i++)
        {
            int first = frame.VertexCount, idxFirst = frame.IndexCount;
            var c = new Vector3(i * 20f, 0f, 30f);
            frame.Positions[first + 0] = c + new Vector3(-2.5f, 0f, 0f);
            frame.Positions[first + 1] = c + new Vector3(2.5f, 0f, 0f);
            frame.Positions[first + 2] = c + new Vector3(2.5f, 7f, 0f);
            frame.Positions[first + 3] = c + new Vector3(-2.5f, 7f, 0f);
            for (int k = 0; k < 4; k++) frame.Colours[first + k] = new Color(0.95f, 0.45f, 0.08f, 0.8f);
            frame.Indices[idxFirst + 0] = 0; frame.Indices[idxFirst + 1] = 1; frame.Indices[idxFirst + 2] = 2;
            frame.Indices[idxFirst + 3] = 0; frame.Indices[idxFirst + 4] = 2; frame.Indices[idxFirst + 5] = 3;
            frame.VertexCount += 4; frame.IndexCount += 6;
            frame.Draws.Add(new EffectDrawView.Draw
            {
                Pass = EffectDrawView.PassMain, Flags = 0xA, First = first, Vertices = 4,
                IndexFirst = idxFirst, IndexCount = 6, BlendAt = -1
            });
            ids.Add($"klyt05-fp{i + 1}");
        }

        var found = new List<FireSource>(FireDetector.MaxDetected);
        var foundIds = new List<string>(FireDetector.MaxDetected);
        FireDetector.DetectExtraFires(frame, i => ids[i], found, foundIds);
        Assert.That(found, Has.Count.EqualTo(12), "every brazier of Kilika temple is a fire");
        Assert.That(foundIds, Is.EqualTo(ids), "each fire names its effect id, in order");

        var own = new HashSet<string>(ids);
        var stranger = new NothingReplacement();
        try
        {
            foreach (var id in ids) EffectReplacements.Register(id, stranger);
            FireDetector.DetectExtraFires(frame, i => ids[i], found, foundIds);
            Assert.That(found, Is.Empty, "ids another replacement registered are left alone");
            FireDetector.DetectExtraFires(frame, i => ids[i], found, foundIds, own.Contains);
            Assert.That(found, Has.Count.EqualTo(12), "the fire's own hidden cards are still found");
        }
        finally
        {
            foreach (var id in ids) EffectReplacements.Unregister(id);
        }
    }

    private sealed class NothingReplacement : EffectReplacement { }

    [Test]
    public void FireRuntimeReleasesHiddenCardsOnRoomChangeWithoutRescanningStaleCapture()
    {
        EffectReplacements.Reset();
        var savedOverride = FireLook.Override;
        var go = new GameObject("fire runtime test");
        FireRuntime rt = null;
        try
        {
            FireLook.Override = true;
            rt = go.AddComponent<FireRuntime>();
            rt.InitForTest();
            var frame = new EffectDrawView.Frame();
            var ids = new List<string>();
            for (int i = 0; i < 3; i++)
            {
                int first = frame.VertexCount, idxFirst = frame.IndexCount;
                var c = new Vector3(i * 20f, 0f, 30f);
                frame.Positions[first + 0] = c + new Vector3(-2.5f, 0f, 0f);
                frame.Positions[first + 1] = c + new Vector3(2.5f, 0f, 0f);
                frame.Positions[first + 2] = c + new Vector3(2.5f, 7f, 0f);
                frame.Positions[first + 3] = c + new Vector3(-2.5f, 7f, 0f);
                for (int k = 0; k < 4; k++) frame.Colours[first + k] = new Color(0.95f, 0.45f, 0.08f, 0.8f);
                frame.Indices[idxFirst + 0] = 0; frame.Indices[idxFirst + 1] = 1; frame.Indices[idxFirst + 2] = 2;
                frame.Indices[idxFirst + 3] = 0; frame.Indices[idxFirst + 4] = 2; frame.Indices[idxFirst + 5] = 3;
                frame.VertexCount += 4; frame.IndexCount += 6;
                frame.Draws.Add(new EffectDrawView.Draw
                {
                    Pass = EffectDrawView.PassMain, Flags = 0xA, First = first, Vertices = 4,
                    IndexFirst = idxFirst, IndexCount = 6, BlendAt = -1
                });
                ids.Add($"klyt05-fp{i + 1}");
            }

            // Room klyt05 ready: detects and hides all 3 cards.
            rt.StepDetection("/map/klyt/klyt05/", "/map/klyt/klyt05/", true, frame, i => ids[i], 10);
            Assert.That(rt.HiddenCards, Is.EqualTo(3));
            foreach (var id in ids) Assert.That(EffectReplacements.IsRegistered(id), Is.True, id);

            // Transition to slik04 while MapLevel still holds klyt05 (EffectsRuntime skips Draw.Tick so capture + rev 10 stay stale).
            rt.StepDetection("/map/slik/slik04/", "/map/klyt/klyt05/", true, frame, i => ids[i], 10);
            Assert.That(rt.HiddenCards, Is.EqualTo(0), "leaving klyt05 releases its cards at once");
            foreach (var id in ids) Assert.That(EffectReplacements.IsRegistered(id), Is.False, id);

            // Second loading frame with stale capture: must NOT re-detect or leak klyt05 ids into slik04.
            rt.StepDetection("/map/slik/slik04/", "/map/klyt/klyt05/", true, frame, i => ids[i], 10);
            Assert.That(rt.HiddenCards, Is.EqualTo(0), "stale previous-room capture must not re-hide during map load");
            foreach (var id in ids) Assert.That(EffectReplacements.IsRegistered(id), Is.False, id);

            // MapLevel catches up before EffectsRuntime bumps Revision: still must not scan rev 10.
            rt.StepDetection("/map/slik/slik04/", "/map/slik/slik04/", true, frame, i => ids[i], 10);
            Assert.That(rt.HiddenCards, Is.EqualTo(0));

            // Back in klyt05 with fresh rev: hides again, then switching fire off / Master off releases and switching back on re-hides.
            rt.StepDetection("/map/klyt/klyt05/", "/map/klyt/klyt05/", true, frame, i => ids[i], 11);
            Assert.That(rt.HiddenCards, Is.EqualTo(3));
            FireLook.Override = false;
            rt.StepDetection("/map/klyt/klyt05/", "/map/klyt/klyt05/", true, frame, i => ids[i], 11);
            Assert.That(rt.HiddenCards, Is.EqualTo(0), "fire off releases hidden cards");
            foreach (var id in ids) Assert.That(EffectReplacements.IsRegistered(id), Is.False, id);
            FireLook.Override = true;
            rt.StepDetection("/map/klyt/klyt05/", "/map/klyt/klyt05/", true, frame, i => ids[i], 11);
            Assert.That(rt.HiddenCards, Is.EqualTo(3), "fire back on re-hides cards on the same revision");

            EffectReplacements.Master = false;
            rt.StepDetection("/map/klyt/klyt05/", "/map/klyt/klyt05/", true, frame, i => ids[i], 11);
            Assert.That(rt.HiddenCards, Is.EqualTo(0), "effects Master off releases hidden cards");
        }
        finally
        {
            FireLook.Override = savedOverride;
            rt?.DisposeForTest();
            Object.DestroyImmediate(go);
            EffectReplacements.Reset();
        }
    }

    [Test]
    public void FirelightPassStopsShortOfItsFalloff()
    {
        // lane B65: the light pass's cube used to be as wide as the falloff (56): the camera, about 22 units from the
        // campfire, sat inside it and every pixel paid. The pass now reaches less far; the falloff is unchanged.
        Assert.That(FireReplacement.CampfireLightReach, Is.LessThan(FireReplacement.CampfireLightRadius));
        Assert.That(FireReplacement.CampfireLightReach, Is.LessThanOrEqualTo(32f));
        Assert.That(FireReplacement.DetectedLightReachMax, Is.LessThanOrEqualTo(32f));
    }

    [Test]
    public void FireReplacementBuildsVolumetricMeshWithZeroPerFrameAllocations()
    {
        var camGo = new GameObject("fire test cam");
        var cam = camGo.AddComponent<Camera>();
        cam.transform.position = new Vector3(0f, 10f, -20f);
        cam.transform.LookAt(Vector3.zero);
        using var fire = new FireReplacement();
        var src = new FireSource
        {
            Base = Vector3.zero,
            Radius = 5.4f,
            Height = 14.5f,
            LightRadius = 68f,
            Intensity = 1.0f,
            LightPower = 0.7f,
            Seed = 12345u
        };
        try
        {
            // Warm up once (creates mesh & material).
            fire.BuildForTest(src, cam, 1f / 60f, gamma: true);
            Assert.That(fire.Vertices, Is.GreaterThan(0));
            Assert.That(fire.Indices, Is.GreaterThan(0));

            double before = fire.Clock;
            Allocations.None("remaster fire steady-state build", () =>
            {
                for (int i = 0; i < 32; i++) fire.BuildForTest(src, cam, 1f / 60f, gamma: true);
            });
            Assert.That(fire.Clock, Is.GreaterThan(before + 0.5));
        }
        finally
        {
            Object.DestroyImmediate(camGo);
        }
    }

    internal static void AddSyntheticPyreflyQuad(
        EffectDrawView.Frame frame,
        List<string> ids,
        string progId,
        ulong key,
        string texture,
        Vector3 center,
        float halfSize,
        Color col,
        bool culled = false,
        bool appendToLastDraw = false)
    {
        int first = frame.VertexCount;
        int idxFirst = frame.IndexCount;
        frame.Positions[first + 0] = center + new Vector3(-halfSize, -halfSize, 0f);
        frame.Positions[first + 1] = center + new Vector3(halfSize, -halfSize, 0f);
        frame.Positions[first + 2] = center + new Vector3(-halfSize, halfSize, 0f);
        frame.Positions[first + 3] = center + new Vector3(halfSize, halfSize, 0f);
        for (int k = 0; k < 4; k++) frame.Colours[first + k] = col;

        int localBase = 0;
        if (appendToLastDraw && frame.Draws.Count > 0)
        {
            var last = frame.Draws[frame.Draws.Count - 1];
            localBase = last.Vertices;
            last.Vertices += 4;
            last.IndexCount += 6;
            frame.Draws[frame.Draws.Count - 1] = last;
        }
        else
        {
            frame.Draws.Add(new EffectDrawView.Draw
            {
                Key = key,
                Pass = EffectDrawView.PassMain,
                Flags = 0xA,
                Texture = texture,
                First = first,
                Vertices = 4,
                IndexFirst = idxFirst,
                IndexCount = 6,
                BlendAt = -1
            });
            ids.Add(progId);
        }

        if (culled)
        {
            for (int k = 0; k < 6; k++) frame.Indices[idxFirst + k] = 0;
        }
        else
        {
            // Match the game's exact quad index layout (0, 2, 1, 2, 3, 1).
            frame.Indices[idxFirst + 0] = localBase + 0;
            frame.Indices[idxFirst + 1] = localBase + 2;
            frame.Indices[idxFirst + 2] = localBase + 1;
            frame.Indices[idxFirst + 3] = localBase + 2;
            frame.Indices[idxFirst + 4] = localBase + 3;
            frame.Indices[idxFirst + 5] = localBase + 1;
        }
        frame.VertexCount += 4;
        frame.IndexCount += 6;
    }

    [Test]
    public void OpeningPyrefliesRegisterUnderPyrefliesSettingAndFeedLandedPyreSmoke()
    {
        EffectReplacements.Reset();
        var camGo = new GameObject("pyre test cam");
        var cam = camGo.AddComponent<Camera>();
        cam.transform.position = new Vector3(0f, 10f, -60f);
        cam.transform.LookAt(new Vector3(40f, 15f, 10f));
        try
        {
            var smoke = new PyreSmoke(null);
            EffectReplacements.Register(EffectReplacements.DeathKey, smoke, RemasterRuntime.PyrefliesSetting);
            var opening = new OpeningPyreflies(smoke);
            OpeningPyreflies.Register(opening);

            foreach (var key in OpeningPyreflies.Keys)
            {
                Assert.That(EffectReplacements.IsRegistered(key), Is.True, $"key {key} must be registered");
                Assert.That(EffectReplacements.Skips(key, 0), Is.True, $"classic draws of {key} are skipped in Remastered");
            }

            // Switching pyreflies off (--pyreflies=classic) restores the game's own cards.
            EffectReplacements.SetEnabled(RemasterRuntime.PyrefliesSetting, false);
            foreach (var key in OpeningPyreflies.Keys)
                Assert.That(EffectReplacements.Skips(key, 0), Is.False, $"classic draws of {key} stay on when pyreflies=classic");

            // Turning back on feeds 1:1 placed flies into landed PyreSmoke without polluting death-burst counters.
            EffectReplacements.SetEnabled(RemasterRuntime.PyrefliesSetting, true);

            var frameA = new EffectDrawView.Frame();
            var idsA = new List<string>();
            ulong hi1 = (0x101uL << 32) | 0x11u;
            ulong hi2 = (0x202uL << 32) | 0x0Du;
            // znkd06-fp5 hero fly (14496 head + 14592 trail + 14272 flare)
            AddSyntheticPyreflyQuad(frameA, idsA, "znkd06-fp5", hi1, "14496_19_0_0_128_64.dds.phyre", new Vector3(36f, 14f, 10f), 0.9f, new Color(0.5f, 0.43f, 0.3f, 0.75f));
            AddSyntheticPyreflyQuad(frameA, idsA, "znkd06-fp5", hi1, "14496_19_0_0_128_64.dds.phyre", new Vector3(36f, 14f, 10f), 0.8f, new Color(0.5f, 0.43f, 0.3f, 0.75f), appendToLastDraw: true);
            for (int q = 0; q < 6; q++)
                AddSyntheticPyreflyQuad(frameA, idsA, "znkd06-fp5", (0x101uL << 32) | 0x12u, "14592_19_0_0_512_256.dds.phyre", new Vector3(36f - q * 0.2f, 14f - q * 0.1f, 10f), 0.6f, new Color(0.2f, 0.8f, 1.0f, 0.4f), appendToLastDraw: q > 0);
            AddSyntheticPyreflyQuad(frameA, idsA, "znkd06-fp5", (0x101uL << 32) | 0x15u, "14272_19_0_0_128_32.dds.phyre", new Vector3(36f, 14f, 10f), 1.5f, new Color(0.5f, 0.12f, 0.5f, 0.05f));
            // znkd06-fp6 ruins fly
            AddSyntheticPyreflyQuad(frameA, idsA, "znkd06-fp6", hi2, "14496_19_0_0_128_64.dds.phyre", new Vector3(44f, 20f, 15f), 1.4f, new Color(0.5f, 0.43f, 0.3f, 0.85f));

            var frameB = new EffectDrawView.Frame();
            var idsB = new List<string>();
            AddSyntheticPyreflyQuad(frameB, idsB, "znkd06-fp5", hi1, "14496_19_0_0_128_64.dds.phyre", new Vector3(36.2f, 14.15f, 10f), 0.9f, new Color(0.5f, 0.43f, 0.3f, 0.78f));
            AddSyntheticPyreflyQuad(frameB, idsB, "znkd06-fp6", hi2, "14496_19_0_0_128_64.dds.phyre", new Vector3(44.3f, 20.1f, 15f), 1.4f, new Color(0.5f, 0.43f, 0.3f, 0.88f));

            System.Func<int, string> idOfA = i => idsA[i];
            System.Func<int, string> idOfB = i => idsB[i];
            var ctx = new EffectContext(1f / 60f, 0.0, null, cam, true, null, Matrix4x4.identity);

            opening.OnStart(OpeningPyreflies.Keys[0], ctx);
            opening.StepWithCapture(frameA, idOfA, 100u, 1f, false, in ctx);
            if (PyreSmoke.Available)
            {
                Assert.That(opening.LiveCardCount, Is.EqualTo(2));
                Assert.That(opening.ActiveFlyCount, Is.EqualTo(2));
                Assert.That(smoke.PlacedShowing, Is.EqualTo(2), "one placed fly per live game card");
                Assert.That(smoke.Started, Is.EqualTo(0), "opening pyreflies use placed-fly API, not death bursts");
                Assert.That(smoke.Showing, Is.EqualTo(0));
                smoke.FlushForTest(cam, true);
                Assert.That(smoke.Vertices, Is.GreaterThan(8), "seeded trail + light quads emitted");
                Assert.That(smoke.Indices, Is.GreaterThan(12));
            }

            // Steady-state alternating updates + PyreSmoke tick + mesh build allocates zero GC memory.
            uint upd = 101u;
            Allocations.None("opening pyreflies steady-state tick", () =>
            {
                for (int i = 0; i < 16; i++)
                {
                    bool flip = (i & 1) == 0;
                    smoke.Tick(null, ctx);
                    opening.StepWithCapture(flip ? frameB : frameA, flip ? idOfB : idOfA, upd++, 0.5f, false, in ctx);
                    smoke.FlushForTest(cam, true);
                }
            });

            // OpeningPyreflies.Kill() clears ONLY placed opening flies, preserving active fiend death bursts!
            smoke.Play(new Vector3(40f, 15f, 10f), 8f, 12345u, 0, 0.5f);
            Assert.That(smoke.Showing, Is.EqualTo(1));
            opening.Kill();
            Assert.That(opening.ActiveFlyCount, Is.EqualTo(0));
            Assert.That(smoke.PlacedShowing, Is.EqualTo(0), "opening Kill clears opening placed flies");
            Assert.That(smoke.Showing, Is.EqualTo(1), "opening Kill must never kill active death bursts");
        }
        finally
        {
            EffectReplacements.Reset();
            Object.DestroyImmediate(camGo);
        }
    }

    [Test]
    public void PyreflyCardTrackerExtractsValidQuadsFiltersCulledSlotsAndSeparatesPrograms()
    {
        var frame = new EffectDrawView.Frame();
        var ids = new List<string>();
        var tracker = new PyreflyCardTracker();

        // 1. Valid znkd06-fp5 fly: 2 crossed 14496 quads + 14592 with 4 valid puffs + 2 culled (0,0,0,0,0,0) garbage slots + 14272 hero flare.
        ulong hiFp5 = (0xA1uL << 32) | 0x11u;
        AddSyntheticPyreflyQuad(frame, ids, "znkd06-fp5", hiFp5, "14496_19_0_0_128_64.dds.phyre", new Vector3(40f, 15f, 10f), 0.8f, new Color(0.5f, 0.43f, 0.3f, 0.8f));
        AddSyntheticPyreflyQuad(frame, ids, "znkd06-fp5", hiFp5, "14496_19_0_0_128_64.dds.phyre", new Vector3(40f, 15f, 10f), 0.9f, new Color(0.5f, 0.43f, 0.3f, 0.8f), appendToLastDraw: true);
        for (int q = 0; q < 4; q++)
            AddSyntheticPyreflyQuad(frame, ids, "znkd06-fp5", (0xA1uL << 32) | 0x12u, "14592_19_0_0_512_256.dds.phyre", new Vector3(40f - q * 0.15f, 15f, 10f), 0.6f, new Color(0.1f, 0.9f, 0.8f, 0.3f), appendToLastDraw: q > 0);
        // Culled slots with garbage out-of-range RGBA and NaN positions -> must be filtered cleanly!
        AddSyntheticPyreflyQuad(frame, ids, "znkd06-fp5", (0xA1uL << 32) | 0x12u, "14592_19_0_0_512_256.dds.phyre", new Vector3(float.NaN, 0f, 0f), 0.6f, new Color(114.7f, 878.2f, -50f, 99f), culled: true, appendToLastDraw: true);
        AddSyntheticPyreflyQuad(frame, ids, "znkd06-fp5", (0xA1uL << 32) | 0x12u, "14592_19_0_0_512_256.dds.phyre", new Vector3(0f, 0f, 0f), 0.6f, new Color(500f, 500f, 500f, 500f), culled: true, appendToLastDraw: true);
        AddSyntheticPyreflyQuad(frame, ids, "znkd06-fp5", (0xA1uL << 32) | 0x15u, "14272_19_0_0_128_32.dds.phyre", new Vector3(40f, 15f, 10f), 1.4f, new Color(0.5f, 0.125f, 0.5f, 0.05f));

        // 2. Valid znkd06-fp6 fly (different program, no hero flare).
        ulong hiFp6 = (0xB2uL << 32) | 0x0Du;
        AddSyntheticPyreflyQuad(frame, ids, "znkd06-fp6", hiFp6, "14496_19_0_0_128_64.dds.phyre", new Vector3(-60f, 62f, -170f), 1.5f, new Color(0.5f, 0.43f, 0.3f, 0.9f));

        // 3. 1-frame dead-tail 14592 draw (no 14496 head, all indices zero) -> must be IGNORED!
        AddSyntheticPyreflyQuad(frame, ids, "znkd06-fp5", (0xC3uL << 32) | 0x12u, "14592_19_0_0_512_256.dds.phyre", new Vector3(50f, 10f, 0f), 0.5f, new Color(0.5f, 0.5f, 0.5f, 0.5f), culled: true);

        // 4. Stray 14528 draw, zero-area quad, zero-alpha quad, NaN quad, and non-pyrefly campfire draw -> all IGNORED!
        AddSyntheticPyreflyQuad(frame, ids, "znkd06-fp5", (0xD4uL << 32) | 0x01u, "14528_19_0_0_128_128.dds.phyre", new Vector3(10f, 10f, -800f), 1.0f, new Color(0.5f, 0.5f, 0.5f, 0.5f));
        AddSyntheticPyreflyQuad(frame, ids, "znkd06-fp17", (0xE5uL << 32) | 0x11u, "14496_19_0_0_128_64.dds.phyre", new Vector3(130f, 0f, -160f), 0f, new Color(0.5f, 0.4f, 0.3f, 0.8f));
        AddSyntheticPyreflyQuad(frame, ids, "znkd06-fp17", (0xE6uL << 32) | 0x11u, "14496_19_0_0_128_64.dds.phyre", new Vector3(130f, 2f, -160f), 0.6f, new Color(0.5f, 0.4f, 0.3f, 0f));
        AddSyntheticPyreflyQuad(frame, ids, "znkd06-fp17", (0xE7uL << 32) | 0x11u, "14496_19_0_0_128_64.dds.phyre", new Vector3(float.NaN, 2f, -160f), 0.6f, new Color(0.5f, 0.4f, 0.3f, 0.8f));
        AddSyntheticPyreflyQuad(frame, ids, "znkd06-fp0", (0xF8uL << 32) | 0x11u, "14496_19_0_0_128_64.dds.phyre", new Vector3(-5f, 5f, 22f), 2.0f, new Color(1f, 0.5f, 0.1f, 0.9f));

        int count = tracker.Extract(frame, i => ids[i]);
        Assert.That(count, Is.EqualTo(2), "only the 2 valid opening pyrefly groups should be extracted");

        ref readonly var c0 = ref tracker.Observed(0);
        ref readonly var c1 = ref tracker.Observed(1);
        Assert.That(c0.ProgIdx, Is.EqualTo(0));
        Assert.That(c0.Hi32, Is.EqualTo(0xA1u));
        Assert.That(Vector3.Distance(c0.HeadPos, new Vector3(40f, 15f, 10f)), Is.LessThan(1e-4f));
        Assert.That(c0.HasHeroFlare, Is.True);
        Assert.That(c0.SeedCount, Is.EqualTo(4), "culled garbage slots must not enter seed trail");
        Assert.That(c0.HasTrailRgb, Is.True);

        Assert.That(c1.ProgIdx, Is.EqualTo(1));
        Assert.That(c1.Hi32, Is.EqualTo(0xB2u));
        Assert.That(Vector3.Distance(c1.HeadPos, new Vector3(-60f, 62f, -170f)), Is.LessThan(1e-4f));
        Assert.That(c1.HasHeroFlare, Is.False);

        // Unkeyed (Key == 0) synthetic quads are extracted individually as well.
        var unkeyed = new EffectDrawView.Frame();
        var unkeyedIds = new List<string>();
        AddSyntheticPyreflyQuad(unkeyed, unkeyedIds, "znkd06-fp17", 0uL, "", new Vector3(120f, 1f, -160f), 0.5f, new Color(0.5f, 0.5f, 0.5f, 0.7f));
        AddSyntheticPyreflyQuad(unkeyed, unkeyedIds, "znkd06-fp17", 0uL, "", new Vector3(135f, 4f, -155f), 0.5f, new Color(0.5f, 0.5f, 0.5f, 0.6f), appendToLastDraw: true);
        Assert.That(tracker.Extract(unkeyed, i => unkeyedIds[i]), Is.EqualTo(2));

        // Half-degenerate quad slots (triADegen != triBDegen): must seed centroid & colour from the VALID triangle only.
        var halfDegen = new EffectDrawView.Frame();
        var halfIds = new List<string>();
        {
            // Draw 0: triA degenerate (0,0,0) with NaN position & NaN colour at vertex 0; triB valid (1,2,3).
            int first = halfDegen.VertexCount;
            int idxFirst = halfDegen.IndexCount;
            halfDegen.Positions[first + 0] = new Vector3(float.NaN, 0f, 0f);
            halfDegen.Positions[first + 1] = new Vector3(10f, 0f, 0f);
            halfDegen.Positions[first + 2] = new Vector3(12f, 0f, 0f);
            halfDegen.Positions[first + 3] = new Vector3(10f, 3f, 0f);
            halfDegen.Colours[first + 0] = new Color(float.NaN, float.PositiveInfinity, 0f, 0f);
            for (int k = 1; k < 4; k++) halfDegen.Colours[first + k] = new Color(0.5f, 0.4f, 0.3f, 0.75f);
            halfDegen.Indices[idxFirst + 0] = 0; halfDegen.Indices[idxFirst + 1] = 0; halfDegen.Indices[idxFirst + 2] = 0;
            halfDegen.Indices[idxFirst + 3] = 1; halfDegen.Indices[idxFirst + 4] = 2; halfDegen.Indices[idxFirst + 5] = 3;
            halfDegen.VertexCount += 4;
            halfDegen.IndexCount += 6;
            halfDegen.Draws.Add(new EffectDrawView.Draw
            {
                Key = (0x91uL << 32) | 0x11u, Pass = EffectDrawView.PassMain, Flags = 0xA,
                Texture = "14496_19_0_0_128_64.dds.phyre", First = first, Vertices = 4,
                IndexFirst = idxFirst, IndexCount = 6, BlendAt = -1
            });
            halfIds.Add("znkd06-fp5");

            // Draw 1: triA valid (0,1,2); triB degenerate (3,3,3) pointing at a distant vertex 3 that must NOT pollute centroid.
            int first2 = halfDegen.VertexCount;
            int idxFirst2 = halfDegen.IndexCount;
            halfDegen.Positions[first2 + 0] = new Vector3(20f, 0f, 0f);
            halfDegen.Positions[first2 + 1] = new Vector3(23f, 0f, 0f);
            halfDegen.Positions[first2 + 2] = new Vector3(20f, 3f, 0f);
            halfDegen.Positions[first2 + 3] = new Vector3(999f, 999f, 999f);
            for (int k = 0; k < 4; k++) halfDegen.Colours[first2 + k] = new Color(0.5f, 0.4f, 0.3f, 0.65f);
            halfDegen.Indices[idxFirst2 + 0] = 0; halfDegen.Indices[idxFirst2 + 1] = 1; halfDegen.Indices[idxFirst2 + 2] = 2;
            halfDegen.Indices[idxFirst2 + 3] = 3; halfDegen.Indices[idxFirst2 + 4] = 3; halfDegen.Indices[idxFirst2 + 5] = 3;
            halfDegen.VertexCount += 4;
            halfDegen.IndexCount += 6;
            halfDegen.Draws.Add(new EffectDrawView.Draw
            {
                Key = (0x92uL << 32) | 0x11u, Pass = EffectDrawView.PassMain, Flags = 0xA,
                Texture = "14496_19_0_0_128_64.dds.phyre", First = first2, Vertices = 4,
                IndexFirst = idxFirst2, IndexCount = 6, BlendAt = -1
            });
            halfIds.Add("znkd06-fp6");
        }
        Assert.That(tracker.Extract(halfDegen, i => halfIds[i]), Is.EqualTo(2));
        Vector3 expectedTriB = (new Vector3(10f, 0f, 0f) + new Vector3(12f, 0f, 0f) + new Vector3(10f, 3f, 0f)) * (1f / 3f);
        Vector3 expectedTriA = (new Vector3(20f, 0f, 0f) + new Vector3(23f, 0f, 0f) + new Vector3(20f, 3f, 0f)) * (1f / 3f);
        Assert.That(Vector3.Distance(tracker.Observed(0).HeadPos, expectedTriB), Is.LessThan(1e-4f), "triADegen uses valid triB centroid");
        Assert.That(tracker.Observed(0).Alpha, Is.EqualTo(0.75f).Within(1e-4f), "triADegen reads colour from valid triB");
        Assert.That(Vector3.Distance(tracker.Observed(1).HeadPos, expectedTriA), Is.LessThan(1e-4f), "triBDegen uses valid triA centroid without pulling vertex 3");

        // WriteCardCaptureLine sanitizes non-finite colour/UV floats on culled slots so JSON stays valid.
        using (var sw = new StringWriter())
        {
            var dumpFrame = new EffectDrawView.Frame();
            var dumpIds = new List<string>();
            AddSyntheticPyreflyQuad(dumpFrame, dumpIds, "znkd06-fp5", (0xAAuL << 32) | 0x12u, "14592_19_0_0_512_256.dds.phyre",
                new Vector3(float.NaN, 0f, 0f), 0.5f, new Color(float.NaN, float.PositiveInfinity, float.NegativeInfinity, float.NaN), culled: true);
            dumpFrame.Uvs[0] = new Vector2(float.NaN, float.PositiveInfinity);
            IntroFireSelfTest.WriteCardCaptureLine(sw, dumpFrame, i => dumpIds[i], 1, 0x15D, 440u, 1.25, null);
            string jsonLine = sw.ToString();
            Assert.That(jsonLine, Does.Not.Contain("NaN"));
            Assert.That(jsonLine, Does.Not.Contain("Infinity"));
            Assert.That(jsonLine, Does.Contain("[0.000,0.000,0.000,0.000]"));
            Assert.That(jsonLine, Does.Contain("[0.0000,0.0000]"));
        }
    }

    [Test]
    public void PyreflyCardTrackerMatchesAcrossReorderingSpawnDespawnAndCameraCut()
    {
        var tracker = new PyreflyCardTracker();

        // Update 10: 2 keyed fp5 flies + 1 unkeyed fp17 fly (exercises both Pass 1 hi32 and Pass 2 velocity-NN).
        var f10 = new EffectDrawView.Frame();
        var ids10 = new List<string>();
        AddSyntheticPyreflyQuad(f10, ids10, "znkd06-fp5", (0x11uL << 32) | 0x11u, "14496_19_0_0_128_64.dds.phyre", new Vector3(30f, 10f, 0f), 0.8f, new Color(0.5f, 0.4f, 0.3f, 0.6f));
        AddSyntheticPyreflyQuad(f10, ids10, "znkd06-fp5", (0x22uL << 32) | 0x11u, "14496_19_0_0_128_64.dds.phyre", new Vector3(45f, 14f, 5f), 0.8f, new Color(0.5f, 0.4f, 0.3f, 0.7f));
        AddSyntheticPyreflyQuad(f10, ids10, "znkd06-fp17", 0uL, "", new Vector3(120f, 2f, -160f), 0.5f, new Color(0.5f, 0.4f, 0.3f, 0.5f));
        tracker.Ingest(f10, i => ids10[i], 10u, cut: false);
        Assert.That(tracker.ActiveCount, Is.EqualTo(3));

        uint idKey11 = 0, idKey22 = 0, idUnkeyed = 0;
        for (int i = 0; i < PyreflyCardTracker.MaxTracked; i++)
        {
            ref var t = ref tracker.Slot(i);
            if (!t.Active) continue;
            Assert.That(t.HasPrev, Is.False, "newly spawned flies snap without prev");
            if (t.Hi32 == 0x11u) idKey11 = t.StableId;
            else if (t.Hi32 == 0x22u) idKey22 = t.StableId;
            else idUnkeyed = t.StableId;
        }

        // Update 11: REORDER draws, move 0x11 and unkeyed smoothly, DROP 0x22, SPAWN new 0x33!
        var f11 = new EffectDrawView.Frame();
        var ids11 = new List<string>();
        AddSyntheticPyreflyQuad(f11, ids11, "znkd06-fp17", 0uL, "", new Vector3(120.2f, 2.1f, -160f), 0.5f, new Color(0.5f, 0.4f, 0.3f, 0.55f));
        AddSyntheticPyreflyQuad(f11, ids11, "znkd06-fp5", (0x33uL << 32) | 0x11u, "14496_19_0_0_128_64.dds.phyre", new Vector3(58f, 22f, -10f), 0.7f, new Color(0.5f, 0.4f, 0.3f, 0.1f));
        AddSyntheticPyreflyQuad(f11, ids11, "znkd06-fp5", (0x11uL << 32) | 0x11u, "14496_19_0_0_128_64.dds.phyre", new Vector3(30.25f, 10.15f, 0.1f), 0.8f, new Color(0.5f, 0.4f, 0.3f, 0.65f));
        tracker.Ingest(f11, i => ids11[i], 11u, cut: false);
        Assert.That(tracker.ActiveCount, Is.EqualTo(4), "0x22 stays 1 update in grace, plus 0x11, unkeyed, and new 0x33");

        bool matched11 = false, matchedUnkeyed = false, spawned33 = false, graced22 = false;
        for (int i = 0; i < PyreflyCardTracker.MaxTracked; i++)
        {
            ref var t = ref tracker.Slot(i);
            if (!t.Active) continue;
            if (t.StableId == idKey11) { matched11 = t.HasPrev && t.MissingUpdates == 0; }
            else if (t.StableId == idUnkeyed) { matchedUnkeyed = t.HasPrev && t.MissingUpdates == 0; }
            else if (t.StableId == idKey22) { graced22 = t.MissingUpdates == 1; }
            else if (t.Hi32 == 0x33u) { spawned33 = !t.HasPrev && t.JustSpawned; }
        }
        Assert.That(matched11, Is.True, "hi32 match survives draw reordering");
        Assert.That(matchedUnkeyed, Is.True, "fallback NN match survives draw reordering");
        Assert.That(graced22, Is.True, "missing fly gets 1-capture grace");
        Assert.That(spawned33, Is.True, "new fly spawns cleanly");

        // Update 12: 0x22 still absent -> retires cleanly!
        var f12 = new EffectDrawView.Frame();
        var ids12 = new List<string>();
        AddSyntheticPyreflyQuad(f12, ids12, "znkd06-fp5", (0x11uL << 32) | 0x11u, "14496_19_0_0_128_64.dds.phyre", new Vector3(30.5f, 10.3f, 0.2f), 0.8f, new Color(0.5f, 0.4f, 0.3f, 0.7f));
        AddSyntheticPyreflyQuad(f12, ids12, "znkd06-fp5", (0x33uL << 32) | 0x11u, "14496_19_0_0_128_64.dds.phyre", new Vector3(58.2f, 22.1f, -10f), 0.7f, new Color(0.5f, 0.4f, 0.3f, 0.2f));
        AddSyntheticPyreflyQuad(f12, ids12, "znkd06-fp17", 0uL, "", new Vector3(120.4f, 2.2f, -160f), 0.5f, new Color(0.5f, 0.4f, 0.3f, 0.6f));
        tracker.Ingest(f12, i => ids12[i], 12u, cut: false);
        Assert.That(tracker.ActiveCount, Is.EqualTo(3), "0x22 retired on 2nd missed capture");

        // Update 13 with cut=true: all pre-cut flies cleared immediately; new shot flies spawn without HasPrev.
        var f13 = new EffectDrawView.Frame();
        var ids13 = new List<string>();
        AddSyntheticPyreflyQuad(f13, ids13, "znkd06-fp6", (0x44uL << 32) | 0x0Du, "14496_19_0_0_128_64.dds.phyre", new Vector3(-70f, 65f, -165f), 1.6f, new Color(0.5f, 0.4f, 0.3f, 0.8f));
        tracker.Ingest(f13, i => ids13[i], 13u, cut: true);
        Assert.That(tracker.ActiveCount, Is.EqualTo(1));
        int foundPostCut = 0;
        for (int i = 0; i < PyreflyCardTracker.MaxTracked; i++)
        {
            ref var t = ref tracker.Slot(i);
            if (!t.Active) continue;
            foundPostCut++;
            Assert.That(t.Hi32, Is.EqualTo(0x44u));
            Assert.That(t.HasPrev, Is.False, "post-cut fly must snap cleanly without smearing from pre-cut position");
        }
        Assert.That(foundPostCut, Is.EqualTo(1));
    }

    [Test]
    public void OpeningPyrefliesSmoothsBetweenUpdatesAndFreezesOnPause()
    {
        var camGo = new GameObject("pyre smooth cam");
        var cam = camGo.AddComponent<Camera>();
        cam.transform.SetPositionAndRotation(new Vector3(0f, 5f, -40f), Quaternion.identity);
        var smoke = new PyreSmoke(null);
        try
        {
            var opening = new OpeningPyreflies(smoke);
            var snap = new PyreflyCardTracker.TrackedSnapshot[8];
            var ctxRun = new EffectContext(1f / 60f, 0.0, null, cam, true, null, Matrix4x4.identity);
            var ctxPause = new EffectContext(0f, 0.0, null, cam, true, null, Matrix4x4.identity);

            Vector3 posA = new Vector3(10f, 5f, 0f);
            Vector3 posB = new Vector3(10.4f, 5.2f, 0f);
            ulong hi = (0x77uL << 32) | 0x11u;

            var f10 = new EffectDrawView.Frame();
            var ids10 = new List<string>();
            AddSyntheticPyreflyQuad(f10, ids10, "znkd06-fp5", hi, "14496_19_0_0_128_64.dds.phyre", posA, 0.8f, new Color(0.5f, 0.43f, 0.3f, 0.4f));

            var f11 = new EffectDrawView.Frame();
            var ids11 = new List<string>();
            AddSyntheticPyreflyQuad(f11, ids11, "znkd06-fp5", hi, "14496_19_0_0_128_64.dds.phyre", posB, 0.8f, new Color(0.5f, 0.43f, 0.3f, 0.8f));

            // Capture 10: spawn snaps directly to posA, alpha 0.4.
            opening.StepWithCapture(f10, i => ids10[i], 10u, 0.0f, false, in ctxRun);
            Assert.That(opening.CopyTrackedSnapshot(snap), Is.EqualTo(1));
            Assert.That(Vector3.Distance(snap[0].FlyPos, posA), Is.LessThan(1e-4f));
            Assert.That(snap[0].FlyAlpha, Is.EqualTo(0.4f).Within(1e-4f));

            // Capture 11 at alpha=0.0 -> near posA, alpha 0.4.
            opening.StepWithCapture(f11, i => ids11[i], 11u, 0.0f, false, in ctxRun);
            opening.CopyTrackedSnapshot(snap);
            Assert.That(Vector3.Distance(snap[0].FlyPos, posA), Is.LessThan(0.05f));
            Assert.That(snap[0].FlyAlpha, Is.EqualTo(0.4f).Within(1e-4f));

            // Same capture 11 at alpha=0.5 -> midpoint, alpha 0.6.
            opening.StepWithCapture(f11, i => ids11[i], 11u, 0.5f, false, in ctxRun);
            opening.CopyTrackedSnapshot(snap);
            Vector3 mid = Vector3.Lerp(posA, posB, 0.5f);
            Assert.That(Vector3.Distance(snap[0].FlyPos, mid), Is.LessThan(0.05f));
            Assert.That(snap[0].FlyAlpha, Is.EqualTo(0.6f).Within(1e-4f));
            Vector3 posAtHalf = snap[0].FlyPos;

            // Monotonic guard: viewAlpha dipping backward within the same capture must not slide fly backwards.
            opening.StepWithCapture(f11, i => ids11[i], 11u, 0.1f, false, in ctxRun);
            opening.CopyTrackedSnapshot(snap);
            Assert.That(snap[0].FlyAlpha, Is.EqualTo(0.6f).Within(1e-4f), "alpha stays monotonic within a capture");

            // Pause (dt == 0): even if viewAlpha advances to 1.0, fly position, alpha, and smoke mesh stay frozen!
            smoke.FlushForTest(cam, true);
            var meshPos0 = new List<Vector3>(); var a0 = new List<Vector4>(); var b0 = new List<Vector4>(); var c0 = new List<Vector2>(); var idx0 = new List<ushort>();
            var meshPos1 = new List<Vector3>(); var a1 = new List<Vector4>(); var b1 = new List<Vector4>(); var c1 = new List<Vector2>(); var idx1 = new List<ushort>();
            smoke.SnapshotMeshForTest(meshPos0, a0, b0, c0, idx0);
            Vector3 pausedFlyPos = snap[0].FlyPos;

            for (int k = 0; k < 5; k++)
            {
                smoke.Tick(null, ctxPause);
                opening.StepWithCapture(f11, i => ids11[i], 11u, 1.0f, false, in ctxPause);
                smoke.FlushForTest(cam, true);
            }
            opening.CopyTrackedSnapshot(snap);
            Assert.That(snap[0].FlyPos, Is.EqualTo(pausedFlyPos), "fly position freezes when dt == 0");
            Assert.That(snap[0].FlyAlpha, Is.EqualTo(0.6f).Within(1e-4f), "fly alpha freezes when dt == 0");
            smoke.SnapshotMeshForTest(meshPos1, a1, b1, c1, idx1);
            Assert.That(meshPos1, Is.EqualTo(meshPos0), "PyreSmoke mesh freezes when dt == 0");

            // Resume (dt > 0, alpha = 1.0) -> reaches posB, alpha 0.8.
            opening.StepWithCapture(f11, i => ids11[i], 11u, 1.0f, false, in ctxRun);
            opening.CopyTrackedSnapshot(snap);
            Assert.That(Vector3.Distance(snap[0].FlyPos, posB), Is.LessThan(0.08f));
            Assert.That(snap[0].FlyAlpha, Is.EqualTo(0.8f).Within(1e-4f));
            Assert.That(Vector3.Distance(posAtHalf, posB), Is.GreaterThan(0.1f));
        }
        finally
        {
            smoke.Dispose();
            Object.DestroyImmediate(camGo);
        }
    }

    [Test]
    public void PyreflyCardTrackerHandlesMultiUpdateGapsAndWarpGateRejection()
    {
        var tracker = new PyreflyCardTracker();
        ulong keyFp5 = (0x55uL << 32) | 0x11u;

        // Update 10: spawn 1 keyed fp5 fly and 1 unkeyed fp17 fly.
        var f10 = new EffectDrawView.Frame();
        var ids10 = new List<string>();
        AddSyntheticPyreflyQuad(f10, ids10, "znkd06-fp5", keyFp5, "14496_19_0_0_128_64.dds.phyre", new Vector3(30f, 10f, 0f), 0.8f, new Color(0.5f, 0.43f, 0.3f, 0.7f));
        AddSyntheticPyreflyQuad(f10, ids10, "znkd06-fp17", 0uL, "", new Vector3(100f, 5f, -150f), 0.5f, new Color(0.5f, 0.43f, 0.3f, 0.6f));
        tracker.Ingest(f10, i => ids10[i], 10u, cut: false);
        Assert.That(tracker.ActiveCount, Is.EqualTo(2));

        uint keyedId = 0, unkeyedId = 0;
        for (int i = 0; i < PyreflyCardTracker.MaxTracked; i++)
        {
            ref readonly var t = ref tracker.Slot(i);
            if (!t.Active) continue;
            if (t.Hi32 == 0x55u) keyedId = t.StableId;
            else unkeyedId = t.StableId;
        }
        Assert.That(keyedId, Is.GreaterThan(0u));
        Assert.That(unkeyedId, Is.GreaterThan(0u));

        // Update 12 (gap = 2, 2x speed): displacements exceed 1-update gates (6.5u > 5u keyed, 2.4u > 2u unkeyed)
        // but stay within gap-scaled gates (10u keyed, 4u unkeyed) -> both match cleanly.
        var f12 = new EffectDrawView.Frame();
        var ids12 = new List<string>();
        AddSyntheticPyreflyQuad(f12, ids12, "znkd06-fp5", keyFp5, "14496_19_0_0_128_64.dds.phyre", new Vector3(36.5f, 10f, 0f), 0.8f, new Color(0.5f, 0.43f, 0.3f, 0.75f));
        AddSyntheticPyreflyQuad(f12, ids12, "znkd06-fp17", 0uL, "", new Vector3(102.4f, 5f, -150f), 0.5f, new Color(0.5f, 0.43f, 0.3f, 0.65f));
        tracker.Ingest(f12, i => ids12[i], 12u, cut: false);
        Assert.That(tracker.ActiveCount, Is.EqualTo(2));

        bool sawKeyed12 = false, sawUnkeyed12 = false;
        for (int i = 0; i < PyreflyCardTracker.MaxTracked; i++)
        {
            ref readonly var t = ref tracker.Slot(i);
            if (!t.Active) continue;
            if (t.StableId == keyedId)
            {
                sawKeyed12 = true;
                Assert.That(t.HasPrev, Is.True);
                Assert.That(t.Velocity.x, Is.EqualTo(3.25f).Within(1e-3f), "velocity divides displacement by gap");
            }
            else if (t.StableId == unkeyedId)
            {
                sawUnkeyed12 = true;
                Assert.That(t.HasPrev, Is.True);
                Assert.That(t.Velocity.x, Is.EqualTo(1.2f).Within(1e-3f));
            }
        }
        Assert.That(sawKeyed12, Is.True, "keyed fly matches across gap=2");
        Assert.That(sawUnkeyed12, Is.True, "unkeyed fly matches across gap=2");

        // Update 16 (gap = 4, 4x speed): 12u keyed step (within 15u cap) and velocity-predicted 5u unkeyed step -> both match.
        var f16 = new EffectDrawView.Frame();
        var ids16 = new List<string>();
        AddSyntheticPyreflyQuad(f16, ids16, "znkd06-fp5", keyFp5, "14496_19_0_0_128_64.dds.phyre", new Vector3(48.5f, 10f, 0f), 0.8f, new Color(0.5f, 0.43f, 0.3f, 0.8f));
        AddSyntheticPyreflyQuad(f16, ids16, "znkd06-fp17", 0uL, "", new Vector3(107.4f, 5.1f, -150f), 0.5f, new Color(0.5f, 0.43f, 0.3f, 0.7f));
        tracker.Ingest(f16, i => ids16[i], 16u, cut: false);
        Assert.That(tracker.ActiveCount, Is.EqualTo(2));

        bool sawKeyed16 = false, sawUnkeyed16 = false;
        for (int i = 0; i < PyreflyCardTracker.MaxTracked; i++)
        {
            ref readonly var t = ref tracker.Slot(i);
            if (!t.Active) continue;
            if (t.StableId == keyedId) sawKeyed16 = t.HasPrev && t.MissingUpdates == 0;
            else if (t.StableId == unkeyedId) sawUnkeyed16 = t.HasPrev && t.MissingUpdates == 0;
        }
        Assert.That(sawKeyed16, Is.True, "keyed fly matches across gap=4");
        Assert.That(sawUnkeyed16, Is.True, "unkeyed fly matches across gap=4");

        // Update 17 (gap = 1): distant 25u jump exceeding warp gate (even with identical Hi32) must NOT warp existing flies;
        // instead old flies enter grace (MissingUpdates == 1) and fresh flies spawn at the jumped locations.
        var f17 = new EffectDrawView.Frame();
        var ids17 = new List<string>();
        AddSyntheticPyreflyQuad(f17, ids17, "znkd06-fp5", keyFp5, "14496_19_0_0_128_64.dds.phyre", new Vector3(73.5f, 10f, 0f), 0.8f, new Color(0.5f, 0.43f, 0.3f, 0.8f));
        AddSyntheticPyreflyQuad(f17, ids17, "znkd06-fp17", 0uL, "", new Vector3(132.4f, 5.1f, -150f), 0.5f, new Color(0.5f, 0.43f, 0.3f, 0.7f));
        tracker.Ingest(f17, i => ids17[i], 17u, cut: false);
        Assert.That(tracker.ActiveCount, Is.EqualTo(4), "2 old flies in grace + 2 newly spawned flies");

        uint newKeyedId = 0, newUnkeyedId = 0;
        bool oldKeyedGraced = false, oldUnkeyedGraced = false;
        for (int i = 0; i < PyreflyCardTracker.MaxTracked; i++)
        {
            ref readonly var t = ref tracker.Slot(i);
            if (!t.Active) continue;
            if (t.StableId == keyedId)
            {
                oldKeyedGraced = t.MissingUpdates == 1 && Vector3.Distance(t.CurPos, new Vector3(48.5f, 10f, 0f)) < 1e-4f;
            }
            else if (t.StableId == unkeyedId)
            {
                oldUnkeyedGraced = t.MissingUpdates == 1 && Vector3.Distance(t.CurPos, new Vector3(107.4f, 5.1f, -150f)) < 1e-4f;
            }
            else if (t.ProgIdx == 0)
            {
                newKeyedId = t.StableId;
                Assert.That(t.JustSpawned, Is.True);
                Assert.That(t.HasPrev, Is.False, "jumped keyed observation starts as a fresh fly without smearing");
                Assert.That(Vector3.Distance(t.CurPos, new Vector3(73.5f, 10f, 0f)), Is.LessThan(1e-4f));
            }
            else if (t.ProgIdx == 2)
            {
                newUnkeyedId = t.StableId;
                Assert.That(t.JustSpawned, Is.True);
                Assert.That(t.HasPrev, Is.False, "jumped unkeyed observation starts as a fresh fly without smearing");
                Assert.That(Vector3.Distance(t.CurPos, new Vector3(132.4f, 5.1f, -150f)), Is.LessThan(1e-4f));
            }
        }
        Assert.That(oldKeyedGraced, Is.True, "old keyed fly did not warp");
        Assert.That(oldUnkeyedGraced, Is.True, "old unkeyed fly did not warp");
        Assert.That(newKeyedId, Is.GreaterThan(0u).And.Not.EqualTo(keyedId));
        Assert.That(newUnkeyedId, Is.GreaterThan(0u).And.Not.EqualTo(unkeyedId));

        // Update 18: old flies retire on 2nd miss while the new flies track smoothly.
        var f18 = new EffectDrawView.Frame();
        var ids18 = new List<string>();
        AddSyntheticPyreflyQuad(f18, ids18, "znkd06-fp5", keyFp5, "14496_19_0_0_128_64.dds.phyre", new Vector3(73.7f, 10.1f, 0f), 0.8f, new Color(0.5f, 0.43f, 0.3f, 0.8f));
        AddSyntheticPyreflyQuad(f18, ids18, "znkd06-fp17", 0uL, "", new Vector3(132.6f, 5.2f, -150f), 0.5f, new Color(0.5f, 0.43f, 0.3f, 0.7f));
        tracker.Ingest(f18, i => ids18[i], 18u, cut: false);
        Assert.That(tracker.ActiveCount, Is.EqualTo(2));
        for (int i = 0; i < PyreflyCardTracker.MaxTracked; i++)
        {
            ref readonly var t = ref tracker.Slot(i);
            if (!t.Active) continue;
            Assert.That(t.StableId, Is.EqualTo(newKeyedId).Or.EqualTo(newUnkeyedId));
            Assert.That(t.HasPrev, Is.True);
        }
    }

    [Test]
    public void OpeningPyrefliesOnStopReleasesAndTickNullCutClearsTrails()
    {
        Assert.That(OpeningPyreflies.HistoryForProgram(0), Is.EqualTo(0.85f).Within(1e-5f), "znkd06-fp5 history");
        Assert.That(OpeningPyreflies.HistoryForProgram(1), Is.EqualTo(0.50f).Within(1e-5f), "znkd06-fp6 trimmed history");
        Assert.That(OpeningPyreflies.HistoryForProgram(2), Is.EqualTo(0.70f).Within(1e-5f), "znkd06-fp17 history");

        var camGo = new GameObject("pyre stop cut cam");
        var cam = camGo.AddComponent<Camera>();
        cam.transform.SetPositionAndRotation(new Vector3(0f, 5f, -50f), Quaternion.identity);
        var smoke = new PyreSmoke(null);
        try
        {
            bool isCut = false;
            var opening = new OpeningPyreflies(smoke, () => isCut);
            var ctx = new EffectContext(1f / 60f, 0.0, null, cam, true, null, Matrix4x4.identity);

            var f1 = new EffectDrawView.Frame();
            var ids1 = new List<string>();
            AddSyntheticPyreflyQuad(f1, ids1, "znkd06-fp5", (0x11uL << 32) | 0x11u, "14496_19_0_0_128_64.dds.phyre", new Vector3(-4f, 6f, 0f), 0.9f, new Color(0.5f, 0.43f, 0.3f, 0.85f));
            AddSyntheticPyreflyQuad(f1, ids1, "znkd06-fp6", (0x22uL << 32) | 0x0Du, "14496_19_0_0_128_64.dds.phyre", new Vector3(4f, 8f, 0f), 1.2f, new Color(0.5f, 0.43f, 0.3f, 0.85f));

            var f2 = new EffectDrawView.Frame();
            var ids2 = new List<string>();
            AddSyntheticPyreflyQuad(f2, ids2, "znkd06-fp5", (0x11uL << 32) | 0x11u, "14496_19_0_0_128_64.dds.phyre", new Vector3(-3.6f, 6.2f, 0f), 0.9f, new Color(0.5f, 0.43f, 0.3f, 0.85f));
            AddSyntheticPyreflyQuad(f2, ids2, "znkd06-fp6", (0x22uL << 32) | 0x0Du, "14496_19_0_0_128_64.dds.phyre", new Vector3(4.4f, 8.2f, 0f), 1.2f, new Color(0.5f, 0.43f, 0.3f, 0.85f));

            opening.OnStart(OpeningPyreflies.Keys[0], ctx);
            opening.OnStart(OpeningPyreflies.Keys[1], ctx);
            opening.StepWithCapture(f1, i => ids1[i], 10u, 1f, false, in ctx);
            smoke.Tick(null, ctx);
            opening.StepWithCapture(f2, i => ids2[i], 11u, 1f, false, in ctx);
            smoke.FlushForTest(cam, true);

            // Start an unrelated death burst to ensure opening stop/cut paths never disturb death bursts.
            smoke.Play(new Vector3(0f, 5f, 0f), 8f, 4321u, 0, 0.5f);
            Assert.That(smoke.Showing, Is.EqualTo(1));

            if (PyreSmoke.Available)
            {
                Assert.That(opening.ActiveFlyCount, Is.EqualTo(2));
                Assert.That(smoke.PlacedShowing, Is.EqualTo(2));

                // Stopping only one of two active programs must NOT release/clear yet.
                opening.OnStop(OpeningPyreflies.Keys[0], ctx);
                Assert.That(opening.ActiveFlyCount, Is.EqualTo(2));
                Assert.That(smoke.PlacedShowing, Is.EqualTo(2));

                // Stopping the last active program without a cut releases placed flies so trails dissolve gracefully.
                opening.OnStop(OpeningPyreflies.Keys[1], ctx);
                Assert.That(opening.ActiveFlyCount, Is.EqualTo(0));
                Assert.That(smoke.PlacedShowing, Is.EqualTo(2), "non-cut OnStop releases trails instead of popping them");

                // Tick(null) while cut == false preserves the dissolving trails.
                smoke.Tick(null, ctx);
                opening.Tick(null, ctx);
                Assert.That(smoke.PlacedShowing, Is.EqualTo(2), "Tick(null) without cut keeps releasing trails alive");

                // Camera cut arrives while all programs are stopped -> Tick(null) clears releasing trails immediately.
                isCut = true;
                opening.Tick(null, ctx);
                Assert.That(smoke.PlacedShowing, Is.EqualTo(0), "Tick(null) on cut clears releasing trails immediately");
                Assert.That(smoke.Showing, Is.EqualTo(1), "Tick(null) cut must preserve active death bursts");

                // Direct OnStop while cut == true clears immediately without leaving releasing trails.
                isCut = false;
                opening.OnStart(OpeningPyreflies.Keys[0], ctx);
                opening.StepWithCapture(f1, i => ids1[i], 20u, 1f, false, in ctx);
                Assert.That(smoke.PlacedShowing, Is.EqualTo(2));
                isCut = true;
                opening.OnStop(OpeningPyreflies.Keys[0], ctx);
                Assert.That(opening.ActiveFlyCount, Is.EqualTo(0));
                Assert.That(smoke.PlacedShowing, Is.EqualTo(0), "cut OnStop clears placed flies immediately");
                Assert.That(smoke.Showing, Is.EqualTo(1), "cut OnStop preserves active death bursts");
            }
        }
        finally
        {
            smoke.Dispose();
            Object.DestroyImmediate(camGo);
        }
    }

    [Test]
    public void PyreflyCardTrackerHandlesEmptyFramesMidLifeKeyChangeGraceHijackAndPoolFull()
    {
        var tracker = new PyreflyCardTracker();

        // 1. Empty frame (no cards) on fresh tracker yields 0 observed and 0 active.
        var empty = new EffectDrawView.Frame();
        tracker.Ingest(empty, _ => null, 1u, cut: false);
        Assert.That(tracker.ObservedCount, Is.EqualTo(0));
        Assert.That(tracker.ActiveCount, Is.EqualTo(0));

        // Spawn 1 fly with hi32 = 0x11, then feed empty frames: 1st enters grace, 2nd retires cleanly.
        var f2 = new EffectDrawView.Frame();
        var ids2 = new List<string>();
        AddSyntheticPyreflyQuad(f2, ids2, "znkd06-fp5", (0x11uL << 32) | 0x11u, "14496_19_0_0_128_64.dds.phyre", new Vector3(10f, 5f, 0f), 0.8f, new Color(0.5f, 0.4f, 0.3f, 0.8f));
        tracker.Ingest(f2, i => ids2[i], 2u, cut: false);
        Assert.That(tracker.ActiveCount, Is.EqualTo(1));
        tracker.Ingest(empty, _ => null, 3u, cut: false);
        Assert.That(tracker.ActiveCount, Is.EqualTo(1), "1st empty frame keeps fly in grace");
        tracker.Ingest(empty, _ => null, 4u, cut: false);
        Assert.That(tracker.ActiveCount, Is.EqualTo(0), "2nd empty frame retires fly cleanly");

        // 2. Mid-life key change (hi32 changes 0x21 -> 0x99 while moving smoothly by 0.25u):
        // Pass 2 NN preserves StableId/Seed/Hue and updates Hi32 so the next update matches via Pass 1 even across a 3.5u step.
        var f10 = new EffectDrawView.Frame();
        var ids10 = new List<string>();
        AddSyntheticPyreflyQuad(f10, ids10, "znkd06-fp5", (0x21uL << 32) | 0x11u, "14496_19_0_0_128_64.dds.phyre", new Vector3(20f, 8f, 0f), 0.8f, new Color(0.5f, 0.4f, 0.3f, 0.7f));
        tracker.Ingest(f10, i => ids10[i], 10u, cut: false);
        uint origStableId = 0, origSeed = 0;
        float origHue = 0f;
        for (int i = 0; i < PyreflyCardTracker.MaxTracked; i++)
        {
            if (!tracker.Slot(i).Active) continue;
            origStableId = tracker.Slot(i).StableId;
            origSeed = tracker.Slot(i).Seed;
            origHue = tracker.Slot(i).Hue;
        }

        var f11 = new EffectDrawView.Frame();
        var ids11 = new List<string>();
        AddSyntheticPyreflyQuad(f11, ids11, "znkd06-fp5", (0x99uL << 32) | 0x11u, "14496_19_0_0_128_64.dds.phyre", new Vector3(20.25f, 8.1f, 0f), 0.8f, new Color(0.5f, 0.4f, 0.3f, 0.75f));
        tracker.Ingest(f11, i => ids11[i], 11u, cut: false);
        Assert.That(tracker.ActiveCount, Is.EqualTo(1), "key change mid-life preserves single tracked fly");
        for (int i = 0; i < PyreflyCardTracker.MaxTracked; i++)
        {
            if (!tracker.Slot(i).Active) continue;
            Assert.That(tracker.Slot(i).StableId, Is.EqualTo(origStableId));
            Assert.That(tracker.Slot(i).Seed, Is.EqualTo(origSeed));
            Assert.That(tracker.Slot(i).Hue, Is.EqualTo(origHue));
            Assert.That(tracker.Slot(i).Hi32, Is.EqualTo(0x99u), "Hi32 updated to new key");
        }

        var f12 = new EffectDrawView.Frame();
        var ids12 = new List<string>();
        AddSyntheticPyreflyQuad(f12, ids12, "znkd06-fp5", (0x99uL << 32) | 0x11u, "14496_19_0_0_128_64.dds.phyre", new Vector3(23.75f, 8.1f, 0f), 0.8f, new Color(0.5f, 0.4f, 0.3f, 0.8f));
        tracker.Ingest(f12, i => ids12[i], 12u, cut: false);
        Assert.That(tracker.ActiveCount, Is.EqualTo(1), "updated Hi32 matches via Pass 1 across 3.5u step (> 2u NN gate)");
        for (int i = 0; i < PyreflyCardTracker.MaxTracked; i++)
            if (tracker.Slot(i).Active) Assert.That(tracker.Slot(i).StableId, Is.EqualTo(origStableId));

        // 3. Reused Hi32 after 6u warp (> 5u 1-update gate, < 10u 2-update doubled gate):
        // Dying grace slot at lower index must NOT hijack the observation from the newly spawned live slot.
        tracker.Clear();
        ulong reusedKey = (0x55uL << 32) | 0x11u;
        var g1 = new EffectDrawView.Frame();
        var gIds1 = new List<string>();
        AddSyntheticPyreflyQuad(g1, gIds1, "znkd06-fp5", reusedKey, "14496_19_0_0_128_64.dds.phyre", new Vector3(30f, 10f, 0f), 0.8f, new Color(0.5f, 0.4f, 0.3f, 0.7f));
        tracker.Ingest(g1, i => gIds1[i], 20u, cut: false);
        uint oldId = tracker.Slot(0).StableId;

        // Jump 6u (> 5u gate): slot 0 enters grace (MissingUpdates=1); slot 1 spawns live at (36, 10, 0).
        var g2 = new EffectDrawView.Frame();
        var gIds2 = new List<string>();
        AddSyntheticPyreflyQuad(g2, gIds2, "znkd06-fp5", reusedKey, "14496_19_0_0_128_64.dds.phyre", new Vector3(36f, 10f, 0f), 0.8f, new Color(0.5f, 0.4f, 0.3f, 0.7f));
        tracker.Ingest(g2, i => gIds2[i], 21u, cut: false);
        Assert.That(tracker.ActiveCount, Is.EqualTo(2));
        uint liveId = 0;
        for (int i = 0; i < PyreflyCardTracker.MaxTracked; i++)
            if (tracker.Slot(i).Active && tracker.Slot(i).StableId != oldId) liveId = tracker.Slot(i).StableId;
        Assert.That(liveId, Is.GreaterThan(0u));

        // Next update at (36.2, 10, 0): 6.2u from slot 0 (within doubled 10u warp gate!) and 0.2u from slot 1.
        // Live slot 1 must win the match, and grace slot 0 must retire cleanly without warping!
        var g3 = new EffectDrawView.Frame();
        var gIds3 = new List<string>();
        AddSyntheticPyreflyQuad(g3, gIds3, "znkd06-fp5", reusedKey, "14496_19_0_0_128_64.dds.phyre", new Vector3(36.2f, 10f, 0f), 0.8f, new Color(0.5f, 0.4f, 0.3f, 0.75f));
        tracker.Ingest(g3, i => gIds3[i], 22u, cut: false);
        Assert.That(tracker.ActiveCount, Is.EqualTo(1));
        for (int i = 0; i < PyreflyCardTracker.MaxTracked; i++)
        {
            if (!tracker.Slot(i).Active) continue;
            Assert.That(tracker.Slot(i).StableId, Is.EqualTo(liveId), "newly spawned live slot wins over dying grace slot");
            Assert.That(Vector3.Distance(tracker.Slot(i).PrevPos, new Vector3(36f, 10f, 0f)), Is.LessThan(1e-4f));
        }

        // 4. Tracker pool full (64 slots): drop 10 flies and add 10 brand new flies in one capture without overflow.
        tracker.Clear();
        var fullA = new EffectDrawView.Frame();
        var fullIdsA = new List<string>();
        for (int k = 0; k < PyreflyCardTracker.MaxTracked; k++)
            AddSyntheticPyreflyQuad(fullA, fullIdsA, "znkd06-fp5", ((ulong)(0x1000 + k) << 32) | 0x11u, "14496_19_0_0_128_64.dds.phyre", new Vector3(k * 8f, 10f, 0f), 0.8f, new Color(0.5f, 0.4f, 0.3f, 0.7f));
        tracker.Ingest(fullA, i => fullIdsA[i], 100u, cut: false);
        Assert.That(tracker.ActiveCount, Is.EqualTo(PyreflyCardTracker.MaxTracked));

        var fullB = new EffectDrawView.Frame();
        var fullIdsB = new List<string>();
        for (int k = 10; k < PyreflyCardTracker.MaxTracked; k++)
            AddSyntheticPyreflyQuad(fullB, fullIdsB, "znkd06-fp5", ((ulong)(0x1000 + k) << 32) | 0x11u, "14496_19_0_0_128_64.dds.phyre", new Vector3(k * 8f + 0.2f, 10.1f, 0f), 0.8f, new Color(0.5f, 0.4f, 0.3f, 0.7f));
        for (int k = 0; k < 10; k++)
            AddSyntheticPyreflyQuad(fullB, fullIdsB, "znkd06-fp6", ((ulong)(0x2000 + k) << 32) | 0x0Du, "14496_19_0_0_128_64.dds.phyre", new Vector3(k * 8f, 60f, -150f), 1.2f, new Color(0.5f, 0.4f, 0.3f, 0.7f));
        tracker.Ingest(fullB, i => fullIdsB[i], 101u, cut: false);
        Assert.That(tracker.ActiveCount, Is.EqualTo(PyreflyCardTracker.MaxTracked), "pool stays full at MaxTracked after evicting missing slots");
        int newFp6Count = 0;
        for (int i = 0; i < PyreflyCardTracker.MaxTracked; i++)
            if (tracker.Slot(i).Active && tracker.Slot(i).ProgIdx == 1) newFp6Count++;
        Assert.That(newFp6Count, Is.EqualTo(10), "all 10 new flies spawned cleanly without overwriting each other");
    }

    [Test]
    public void OpeningPyrefliesDoesNotPileUpAcrossLoopdemoCyclesAndNewGameTransition()
    {
        var camGo = new GameObject("pyre loop cam");
        var cam = camGo.AddComponent<Camera>();
        cam.transform.SetPositionAndRotation(new Vector3(0f, 5f, -50f), Quaternion.identity);
        var smoke = new PyreSmoke(null);
        try
        {
            var opening = new OpeningPyreflies(smoke);
            var ctx = new EffectContext(1f / 30f, 0.0, null, cam, true, null, Matrix4x4.identity);
            uint upd = 10u;

            // Simulate 4 full loopdemo cycles (pre-cut fp5/fp6 -> cut -> post-cut fp6/fp17 -> title map change Kill),
            // followed by New Game znkd06 -> Name Entry / First Room (Kill).
            for (int cycle = 0; cycle < 5; cycle++)
            {
                opening.OnStart(OpeningPyreflies.Keys[0], ctx);
                opening.OnStart(OpeningPyreflies.Keys[1], ctx);
                for (int step = 0; step < 5; step++)
                {
                    var pre = new EffectDrawView.Frame();
                    var preIds = new List<string>();
                    for (int k = 0; k < 4; k++)
                        AddSyntheticPyreflyQuad(pre, preIds, "znkd06-fp5", ((ulong)(cycle * 100 + k + 1) << 32) | 0x11u,
                            "14496_19_0_0_128_64.dds.phyre", new Vector3(30f + k * 8f + step * 0.2f, 12f + step * 0.1f, 0f), 0.9f, new Color(0.5f, 0.4f, 0.3f, 0.8f));
                    AddSyntheticPyreflyQuad(pre, preIds, "znkd06-fp6", ((ulong)(cycle * 100 + 50) << 32) | 0x0Du,
                        "14496_19_0_0_128_64.dds.phyre", new Vector3(-60f + step * 0.3f, 60f, -160f), 1.4f, new Color(0.5f, 0.4f, 0.3f, 0.8f));
                    smoke.Tick(null, ctx);
                    opening.StepWithCapture(pre, i => preIds[i], upd++, 1f, cut: false, in ctx);
                }
                if (PyreSmoke.Available)
                    Assert.That(smoke.PlacedShowing, Is.EqualTo(5), $"cycle {cycle} pre-cut fly count matches cards");

                // Hard camera cut into post-cut shot (fp6 + fp17).
                opening.OnStop(OpeningPyreflies.Keys[0], ctx);
                opening.OnStart(OpeningPyreflies.Keys[2], ctx);
                var post = new EffectDrawView.Frame();
                var postIds = new List<string>();
                for (int k = 0; k < 3; k++)
                    AddSyntheticPyreflyQuad(post, postIds, "znkd06-fp17", ((ulong)(cycle * 100 + 70 + k) << 32) | 0x11u,
                        "14496_19_0_0_128_64.dds.phyre", new Vector3(120f + k * 8f, 4f, -160f), 0.7f, new Color(0.5f, 0.4f, 0.3f, 0.7f));
                smoke.Tick(null, ctx);
                opening.StepWithCapture(post, i => postIds[i], upd++, 1f, cut: true, in ctx);
                if (PyreSmoke.Available)
                    Assert.That(smoke.PlacedShowing, Is.EqualTo(3), $"cycle {cycle} post-cut clears pre-cut flies with zero pile-up");

            // Map change to Title / First Room calls Kill() on all replacements.
                opening.Kill();
                Assert.That(opening.ActiveFlyCount, Is.EqualTo(0));
                Assert.That(smoke.PlacedShowing, Is.EqualTo(0), $"cycle {cycle} map change leaves 0 placed flies");
                upd += 50u;
            }
        }
        finally
        {
            smoke.Dispose();
            Object.DestroyImmediate(camGo);
        }
    }

    // ---- Lane B97 (torch-bob): stable anchoring for fixed fires, moving-emitter tracking, FPS-independent smoothing ----

    private static FireObservation MakeTorchObs(Vector3 baseCenter, float minY, float spanY, float radius)
    {
        var min = new Vector3(baseCenter.x - radius, minY, baseCenter.z - radius);
        var max = new Vector3(baseCenter.x + radius, minY + spanY, baseCenter.z + radius);
        return FireObservation.FromBounds(min, max, 0.12f, radius, Mathf.Clamp(spanY, 4f, 18f));
    }

    [Test]
    public void FireAnchorHoldsStillWhenCardBoundsOscillatePerFrame()
    {
        // Simulates a Kilika torch whose rising particle AABB climbs +1.4 u over 12 game updates and snaps back
        // to the torch bowl (37.9 u), with height/radius breathing each frame, tested across 1x, 2x and 4x speeds.
        var anchor = new FireAnchor();
        var center = new Vector3(120f, 0f, 45f);
        const float bowlY = 37.9f;

        // First observation happens at the peak of the sawtooth (+1.3 u above the bowl); settling must find the bowl.
        float dt = 1f / 60f;
        for (int f = 0; f < 90; f++)
        {
            int phase = (f + 10) % 12;
            float minY = bowlY + phase * 0.12f;
            float spanY = 7.4f + (phase % 4) * 0.35f;
            float radius = 2.2f + (phase % 3) * 0.25f;
            anchor.Observe(MakeTorchObs(center, minY, spanY, radius));
            anchor.Step(dt);
        }

        Assert.That(anchor.State, Is.EqualTo(FireAnchorState.Locked), "fixed torch must lock after settle window");
        Assert.That(anchor.Base.y, Is.LessThan(bowlY + 1.3f), "settled base sits near the torch bowl, not the rising puff peak");

        // After locking, run 360 frames at 1x, 2x and 4x game-time steps with sawtooth bounds changing every frame.
        Vector3 lockedBase = anchor.Base;
        float lockedR = anchor.Radius;
        float lockedH = anchor.Height;
        float minBaseY = float.MaxValue, maxBaseY = float.MinValue;
        double[] speeds = { 1.0, 2.0, 4.0 };
        for (int s = 0; s < speeds.Length; s++)
        {
            float stepDt = (float)(speeds[s] / 60.0);
            for (int f = 0; f < 120; f++)
            {
                int phase = f % 12;
                float minY = bowlY + phase * 0.13f;
                float spanY = 6.5f + (phase % 5) * 0.50f;
                float radius = 2.0f + (phase % 4) * 0.30f;
                anchor.Observe(MakeTorchObs(center, minY, spanY, radius));
                anchor.Step(stepDt);
                if (anchor.Base.y < minBaseY) minBaseY = anchor.Base.y;
                if (anchor.Base.y > maxBaseY) maxBaseY = anchor.Base.y;
            }
        }

        Assert.That(anchor.State, Is.EqualTo(FireAnchorState.Locked));
        Assert.That(maxBaseY - minBaseY, Is.EqualTo(0f), "locked torch base.y must not bob at any speed");
        Assert.That(anchor.Base, Is.EqualTo(lockedBase));
        Assert.That(anchor.Radius, Is.EqualTo(lockedR));
        Assert.That(anchor.Height, Is.EqualTo(lockedH));

        // Large pulsing brazier (like Kilika temple klyt05-fp9): spanY breathes 10.4..29.4 u around a fixed centre
        // so raw minY shifts by ~10 u, yet vertical centre stays put — must stay locked with zero bobbing.
        var brazier = new FireAnchor();
        var brazierPos = new Vector3(50f, 0f, 125f);
        for (int f = 0; f < 90; f++)
        {
            float halfSpan = (f % 10 < 5) ? 14.5f : 5.4f;
            brazier.Observe(MakeTorchObs(brazierPos, 62.5f - halfSpan, halfSpan * 2f, 8.0f));
            brazier.Step(dt);
        }
        Assert.That(brazier.State, Is.EqualTo(FireAnchorState.Locked));
        Vector3 lockedBrazier = brazier.Base;
        for (int f = 0; f < 180; f++)
        {
            float halfSpan = ((f / 8) % 2 == 0) ? 5.2f : 14.7f;
            brazier.Observe(MakeTorchObs(brazierPos, 62.5f - halfSpan, halfSpan * 2f, 8.0f));
            brazier.Step(dt * 4f);
        }
        Assert.That(brazier.State, Is.EqualTo(FireAnchorState.Locked), "pulsing brazier card around fixed centre must not unlock");
        Assert.That(brazier.Base, Is.EqualTo(lockedBrazier));
    }

    [Test]
    public void FireAnchorFollowsMovedEmitterIgnoresBriefGlitchAndRelocksAtRest()
    {
        var anchor = new FireAnchor();
        var start = new Vector3(10f, 0f, 20f);
        float dt = 1f / 60f;

        // Settle and lock at start.
        for (int f = 0; f < 80; f++)
        {
            anchor.Observe(MakeTorchObs(start, 35.0f + (f % 8) * 0.12f, 7.5f, 2.5f));
            anchor.Step(dt);
        }
        Assert.That(anchor.State, Is.EqualTo(FireAnchorState.Locked));
        Vector3 lockedStart = anchor.Base;

        // A brief 2-frame stray-spark outlier (+10 u) must NOT unlock a locked fixed fire.
        for (int f = 0; f < 2; f++)
        {
            anchor.Observe(MakeTorchObs(start + new Vector3(0f, 0f, 0f), 45.0f, 7.5f, 2.5f));
            anchor.Step(dt);
        }
        anchor.Observe(MakeTorchObs(start, 35.0f, 7.5f, 2.5f));
        anchor.Step(dt);
        Assert.That(anchor.State, Is.EqualTo(FireAnchorState.Locked), "brief outlier must not unlock fixed fire");
        Assert.That(anchor.Base, Is.EqualTo(lockedStart));

        // Carry the torch horizontally and vertically to a new location (sustained move).
        var dest = new Vector3(28f, 0f, 20f);
        const float destMinY = 42.0f;
        for (int f = 0; f < 110; f++)
        {
            anchor.Observe(MakeTorchObs(dest, destMinY + (f % 8) * 0.10f, 7.5f, 2.5f));
            anchor.Step(dt);
        }
        Assert.That(anchor.Base.x, Is.EqualTo(dest.x).Within(0.15f), "moved emitter pulls anchor horizontally");
        Assert.That(anchor.Base.y, Is.EqualTo(destMinY + 7.5f * 0.12f).Within(0.25f), "moved emitter pulls anchor vertically");
        Assert.That(anchor.State, Is.EqualTo(FireAnchorState.Locked), "re-locks once moved emitter comes to rest");

        // Once re-locked at the new resting spot, oscillating bounds stay completely still again.
        Vector3 relocked = anchor.Base;
        for (int f = 0; f < 60; f++)
        {
            anchor.Observe(MakeTorchObs(dest, destMinY + (f % 10) * 0.14f, 7.2f + (f % 3) * 0.4f, 2.3f + (f % 3) * 0.2f));
            anchor.Step(dt);
        }
        Assert.That(anchor.Base, Is.EqualTo(relocked), "re-locked emitter holds still again");

        // Slow continuous walk (2 u/s horizontally over 3 s) must stay Moving without mid-motion relock stutter, then lock at rest.
        int midWalkRelocks = 0;
        for (int f = 0; f < 180; f++)
        {
            float x = dest.x + (f + 1) * dt * 2.0f;
            anchor.Observe(MakeTorchObs(new Vector3(x, 0f, dest.z), destMinY + (f % 8) * 0.12f, 7.5f, 2.5f));
            anchor.Step(dt);
            if (f > 90 && anchor.State == FireAnchorState.Locked) midWalkRelocks++;
        }
        Assert.That(midWalkRelocks, Is.EqualTo(0), "slow carried torch must not prematurely re-lock mid-walk");
        var walkEnd = new Vector3(dest.x + 6.0f, 0f, dest.z);
        Assert.That(anchor.Base.x, Is.EqualTo(walkEnd.x).Within(0.35f), "carried torch tracks smooth horizontal walk");
        for (int f = 0; f < 110; f++)
        {
            anchor.Observe(MakeTorchObs(walkEnd, destMinY + (f % 8) * 0.12f, 7.5f, 2.5f));
            anchor.Step(dt);
        }
        Assert.That(anchor.State, Is.EqualTo(FireAnchorState.Locked), "re-locks cleanly after walk ends");
        Assert.That(anchor.Base.x, Is.EqualTo(walkEnd.x).Within(0.10f));

        // Smooth vertical lift (+6 u at 4 u/s over 1.5 s) then rest: must track all the way up and lock at true height (never low-Y stuck).
        const float liftMinY = destMinY + 6.0f;
        for (int f = 0; f < 90; f++)
        {
            float curMinY = destMinY + (f + 1) * dt * 4.0f;
            anchor.Observe(MakeTorchObs(walkEnd, curMinY + (f % 8) * 0.12f, 7.5f, 2.5f));
            anchor.Step(dt);
        }
        for (int f = 0; f < 110; f++)
        {
            anchor.Observe(MakeTorchObs(walkEnd, liftMinY + (f % 8) * 0.12f, 7.5f, 2.5f));
            anchor.Step(dt);
        }
        Assert.That(anchor.Base.y, Is.EqualTo(liftMinY + 7.5f * 0.12f).Within(0.20f), "smooth vertical lift locks at true resting bowl height");
        Assert.That(anchor.State, Is.EqualTo(FireAnchorState.Locked), "re-locks after vertical lift ends");
    }

    [Test]
    public void FireAnchorCampfireModePreservesHeightAndLocksAcrossSpeeds()
    {
        // Campfire (latchBottom: false): multi-sprite bounds fluctuate symmetrically around logs (including brief
        // low sprites below the ground plane). Settling smooths to mean height without sinking, then locks still.
        var camp = new FireAnchor();
        var center = new Vector3(-5f, 0f, 22f);
        float dt = 1f / 60f;
        for (int f = 0; f < 90; f++)
        {
            float minY = (f % 10 == 0) ? -3.6f : -2.2f + (f % 5) * 0.20f;
            var min = new Vector3(center.x - 4f, minY, center.z - 4f);
            var max = new Vector3(center.x + 4f, minY + 13.0f, center.z + 4f);
            camp.Observe(FireObservation.FromBounds(min, max, 0.08f, 2.5f, 6.5f), latchBottom: false);
            camp.Step(dt);
        }
        Assert.That(camp.State, Is.EqualTo(FireAnchorState.Locked));
        Assert.That(camp.Base.y, Is.GreaterThan(-1.6f), "latchBottom=false must not sink campfire to the lowest transient spark");
        Vector3 locked = camp.Base;
        for (int f = 0; f < 120; f++)
        {
            float minY = -3.8f + (f % 7) * 0.40f;
            var min = new Vector3(center.x - 4f, minY, center.z - 4f);
            var max = new Vector3(center.x + 4f, minY + 13.0f, center.z + 4f);
            camp.Observe(FireObservation.FromBounds(min, max, 0.08f, 2.5f, 6.5f), latchBottom: false);
            camp.Step(dt * 4f);
        }
        Assert.That(camp.State, Is.EqualTo(FireAnchorState.Locked));
        Assert.That(camp.Base, Is.EqualTo(locked), "locked campfire holds still at 4x");
    }

    [Test]
    public void FireAnchorSmoothingIsIdenticalAt60And240FpsAndFreezesWhenPaused()
    {
        var origin = new Vector3(0f, 0f, 0f);
        var moved = new Vector3(15f, 0f, -8f);

        // Compare mid-settle smoothing at t = 0.25s (15 frames @ 60 fps == 60 frames @ 240 fps).
        var s60 = new FireAnchor();
        var s240 = new FireAnchor();
        s60.Observe(MakeTorchObs(origin, 11.2f, 7f, 2.4f));
        s240.Observe(MakeTorchObs(origin, 11.2f, 7f, 2.4f));
        s60.Observe(MakeTorchObs(new Vector3(0.4f, 0f, -0.3f), 10.0f, 7.6f, 2.7f));
        s240.Observe(MakeTorchObs(new Vector3(0.4f, 0f, -0.3f), 10.0f, 7.6f, 2.7f));
        for (int i = 0; i < 15; i++) s60.Step(1f / 60f);
        for (int i = 0; i < 60; i++) s240.Step(1f / 240f);
        Assert.That(s60.State, Is.EqualTo(FireAnchorState.Settling));
        Assert.That(s240.State, Is.EqualTo(FireAnchorState.Settling));
        Assert.That(Vector3.Distance(s60.Base, s240.Base), Is.LessThan(1e-4f), "mid-settle smoothing matches at 60 and 240 fps");

        // Lock both identically at origin, then compare mid-flight Moving smoothing at 60 vs 240 fps.
        var a60 = new FireAnchor();
        var a240 = new FireAnchor();
        for (int i = 0; i < 60; i++) { a60.Observe(MakeTorchObs(origin, 10f, 7f, 2.4f)); a60.Step(1f / 60f); }
        for (int i = 0; i < 240; i++) { a240.Observe(MakeTorchObs(origin, 10f, 7f, 2.4f)); a240.Step(1f / 240f); }
        Assert.That(a60.State, Is.EqualTo(FireAnchorState.Locked));
        Assert.That(a240.State, Is.EqualTo(FireAnchorState.Locked));
        Assert.That(Vector3.Distance(a60.Base, a240.Base), Is.LessThan(1e-4f));

        // Move emitter and compare mid-flight smoothed position at t = 0.35s (during active exponential smoothing).
        var targetObs = MakeTorchObs(moved, 18f, 9f, 3.4f);
        a60.Observe(targetObs);
        a240.Observe(targetObs);
        // 0.35s = 21 frames @ 60 fps = 84 frames @ 240 fps.
        for (int i = 0; i < 21; i++) a60.Step(1f / 60f);
        for (int i = 0; i < 84; i++) a240.Step(1f / 240f);

        Assert.That(a60.State, Is.EqualTo(FireAnchorState.Moving));
        Assert.That(a240.State, Is.EqualTo(FireAnchorState.Moving));
        Assert.That(Vector3.Distance(a60.Base, a240.Base), Is.LessThan(1e-3f),
            $"smoothing at 60 fps ({a60.Base}) must match 240 fps ({a240.Base})");
        Assert.That(a60.Radius, Is.EqualTo(a240.Radius).Within(1e-3f));
        Assert.That(a60.Height, Is.EqualTo(a240.Height).Within(1e-3f));

        // Paused (dt == 0) and non-finite dt must not advance smoothing or state.
        Vector3 pausedBase = a60.Base;
        for (int i = 0; i < 30; i++) a60.Step(0f);
        a60.Step(float.NaN);
        a60.Step(float.PositiveInfinity);
        Assert.That(a60.Base, Is.EqualTo(pausedBase), "dt=0 / non-finite holds anchor frozen while paused");
    }

    [Test]
    public void FireAnchorRelocksRealSawtoothAfterMoveAndHandlesInitialLiftAndSlowLargeBrazier()
    {
        float dt = 1f / 60f;

        // 1. Real Kilika torch sawtooth amplitude (1.5-1.9 u over 12-16 updates) moved and stopped must re-lock at bowl
        //    (not remain stuck in Moving forever).
        float[] amps = { 1.4f, 1.5f, 1.78f, 1.9f };
        int[] periods = { 10, 12, 16 };
        for (int ai = 0; ai < amps.Length; ai++)
        {
            for (int pi = 0; pi < periods.Length; pi++)
            {
                float amp = amps[ai];
                int period = periods[pi];
                var a = new FireAnchor();
                for (int f = 0; f < 90; f++)
                {
                    float minY = 35.0f + ((f / 2) % period) * (amp / (period - 1f));
                    a.Observe(MakeTorchObs(Vector3.zero, minY, 7.5f, 2.5f));
                    a.Step(dt);
                }
                Assert.That(a.State, Is.EqualTo(FireAnchorState.Locked));
                for (int f = 0; f < 240; f++)
                {
                    float minY = 35.0f + (((90 + f) / 2) % period) * (amp / (period - 1f));
                    a.Observe(MakeTorchObs(new Vector3(20f, 0f, 0f), minY, 7.5f, 2.5f));
                    a.Step(dt);
                }
                Assert.That(a.State, Is.EqualTo(FireAnchorState.Locked), $"amp={amp:F2} T={period} must re-lock after moving");
                Assert.That(a.Base.y, Is.EqualTo(35.0f + 7.5f * 0.12f).Within(0.15f), $"amp={amp:F2} T={period} re-locks at bowl");
            }
        }

        // 2. Vertical lift already rising from t=0 (+2.0 u in 0.5 s, and +3.2 u in 0.8 s) then resting must lock at
        //    true final bowl height, never stuck permanently low at t=0.
        float[] rises = { 2.0f, 3.2f, 8.0f };
        float[] durs = { 0.5f, 0.8f, 2.0f };
        for (int ri = 0; ri < rises.Length; ri++)
        {
            var lift = new FireAnchor();
            int frames = Mathf.RoundToInt(durs[ri] / dt);
            for (int f = 0; f < frames; f++)
            {
                float bowl = 10.0f + (f + 1) * dt * (rises[ri] / durs[ri]);
                lift.Observe(MakeTorchObs(Vector3.zero, bowl + ((f / 2) % 10) * 0.12f, 7.5f, 2.5f));
                lift.Step(dt);
            }
            float finalBowl = 10.0f + rises[ri];
            for (int f = 0; f < 240; f++)
            {
                lift.Observe(MakeTorchObs(Vector3.zero, finalBowl + ((f / 2) % 10) * 0.12f, 7.5f, 2.5f));
                lift.Step(dt);
            }
            Assert.That(lift.State, Is.EqualTo(FireAnchorState.Locked), $"initial lift +{rises[ri]} u locks at rest");
            Assert.That(lift.Base.y, Is.EqualTo(finalBowl + 7.5f * 0.12f).Within(0.15f), $"initial lift +{rises[ri]} u locks at true top bowl");
        }

        // 3. Large brazier (r=8, h=18) on a steady 3 u/s lift stays Moving without mid-lift re-lock stutter.
        var big = new FireAnchor();
        for (int f = 0; f < 90; f++) { big.Observe(MakeTorchObs(Vector3.zero, 20f, 18f, 8f)); big.Step(dt); }
        int midLiftNonMoving = 0;
        for (int f = 0; f < 240; f++)
        {
            float bowl = 20f + (f + 1) * dt * 3.0f;
            big.Observe(MakeTorchObs(Vector3.zero, bowl, 18f, 8f));
            big.Step(dt);
            if (f > 180 && big.State != FireAnchorState.Moving) midLiftNonMoving++;
        }
        Assert.That(midLiftNonMoving, Is.EqualTo(0), "large brazier on steady lift stays in Moving without ratcheting");
    }

    [Test]
    public void FireRuntimeLocksFifteenKilikaTorchesZeroAllocAndIgnoresDegenerateCampfireSlots()
    {
        // 1. MeasureEffect & DetectExtraFires ignore index-degenerate, zero-area collapsed (0,0,0), and unset-colour slots.
        var campFrame = new EffectDrawView.Frame();
        int first = campFrame.VertexCount, idxFirst = campFrame.IndexCount;
        // Valid campfire flame quad around (-5, -2..10, 22)
        campFrame.Positions[first + 0] = new Vector3(-8f, -2f, 19f);
        campFrame.Positions[first + 1] = new Vector3(-2f, -2f, 25f);
        campFrame.Positions[first + 2] = new Vector3(-2f, 10f, 25f);
        campFrame.Positions[first + 3] = new Vector3(-8f, 10f, 19f);
        // Culled particle slot sitting at origin with degenerate indices (4,4,4)
        campFrame.Positions[first + 4] = Vector3.zero;
        // Culled particle slot collapsed to origin with distinct indices (5,6,7) and zero colour (0,0,0,0)
        campFrame.Positions[first + 5] = Vector3.zero;
        campFrame.Positions[first + 6] = Vector3.zero;
        campFrame.Positions[first + 7] = Vector3.zero;
        // Unset-colour sentinel triangle far away at (500, 500, 500)
        campFrame.Positions[first + 8] = new Vector3(500f, 500f, 500f);
        campFrame.Positions[first + 9] = new Vector3(510f, 500f, 500f);
        campFrame.Positions[first + 10] = new Vector3(505f, 510f, 500f);
        for (int k = 0; k < 5; k++) campFrame.Colours[first + k] = new Color(0.8f, 0.3f, 0.05f, 0.5f);
        for (int k = 5; k < 8; k++) campFrame.Colours[first + k] = Color.clear;
        for (int k = 8; k < 11; k++) campFrame.Colours[first + k] = new Color(-1f, -1f, -1f, -1f);
        campFrame.Indices[idxFirst + 0] = 0; campFrame.Indices[idxFirst + 1] = 1; campFrame.Indices[idxFirst + 2] = 2;
        campFrame.Indices[idxFirst + 3] = 0; campFrame.Indices[idxFirst + 4] = 2; campFrame.Indices[idxFirst + 5] = 3;
        campFrame.Indices[idxFirst + 6] = 4; campFrame.Indices[idxFirst + 7] = 4; campFrame.Indices[idxFirst + 8] = 4;
        campFrame.Indices[idxFirst + 9] = 5; campFrame.Indices[idxFirst + 10] = 6; campFrame.Indices[idxFirst + 11] = 7;
        campFrame.Indices[idxFirst + 12] = 8; campFrame.Indices[idxFirst + 13] = 9; campFrame.Indices[idxFirst + 14] = 10;
        campFrame.VertexCount += 11;
        campFrame.IndexCount += 15;
        campFrame.Draws.Add(new EffectDrawView.Draw
        {
            Pass = EffectDrawView.PassMain, Flags = 0xA, First = first, Vertices = 11,
            IndexFirst = idxFirst, IndexCount = 15, BlendAt = -1
        });
        Assert.That(FireDetector.MeasureEffect(campFrame, _ => FireReplacement.CampfireKey, FireReplacement.CampfireKey, out FireObservation campObs), Is.True);
        Assert.That(campObs.Base.z, Is.EqualTo(22f).Within(0.01f), "degenerate, zero-area, and unset-colour slots must not pull campfire bounds");

        var detOut = new List<FireSource>(FireDetector.MaxDetected);
        FireDetector.DetectExtraFires(campFrame, _ => "ptkl01-fp99", detOut);
        Assert.That(detOut, Has.Count.EqualTo(1), "DetectExtraFires keeps valid torch while ignoring collapsed/unset triangles");
        Assert.That(detOut[0].Base.z, Is.EqualTo(22f).Within(0.01f));

        // 2. Fifteen oscillating Kilika dock torches (ptkl01-fp4..fp18) all fit, lock still, survive a brief
        //    camera-pitch aspect dip, and allocate zero bytes in steady state.
        EffectReplacements.Reset();
        var savedOverride = FireLook.Override;
        var go = new GameObject("fire runtime b97 test");
        var camGo = new GameObject("fire cam b97 test");
        var cam = camGo.AddComponent<Camera>();
        cam.transform.position = new Vector3(0f, 40f, -50f);
        cam.transform.LookAt(new Vector3(140f, 35f, 20f));
        FireRuntime rt = null;
        try
        {
            FireLook.Override = true;
            rt = go.AddComponent<FireRuntime>();
            rt.InitForTest();

            var frames = new EffectDrawView.Frame[12];
            var ids = new List<string>(15);
            for (int t = 0; t < 15; t++) ids.Add($"ptkl01-fp{t + 4}");
            System.Func<int, string> idOf = i => ids[i];

            for (int p = 0; p < frames.Length; p++)
            {
                var f = new EffectDrawView.Frame();
                for (int t = 0; t < 15; t++)
                {
                    int vf = f.VertexCount, ix = f.IndexCount;
                    float x = t * 20f;
                    float minY = 35.0f + ((p + t) % 12) * 0.12f;
                    float h = 7.5f + ((p + t) % 4) * 0.35f;
                    f.Positions[vf + 0] = new Vector3(x - 2.5f, minY, 20f);
                    f.Positions[vf + 1] = new Vector3(x + 2.5f, minY, 20f);
                    f.Positions[vf + 2] = new Vector3(x + 2.5f, minY + h, 20f);
                    f.Positions[vf + 3] = new Vector3(x - 2.5f, minY + h, 20f);
                    for (int k = 0; k < 4; k++) f.Colours[vf + k] = new Color(0.98f, 0.52f, 0.04f, 0.4f);
                    f.Indices[ix + 0] = 0; f.Indices[ix + 1] = 1; f.Indices[ix + 2] = 2;
                    f.Indices[ix + 3] = 0; f.Indices[ix + 4] = 2; f.Indices[ix + 5] = 3;
                    f.VertexCount += 4; f.IndexCount += 6;
                    f.Draws.Add(new EffectDrawView.Draw
                    {
                        Pass = EffectDrawView.PassMain, Flags = 0xA, First = vf, Vertices = 4,
                        IndexFirst = ix, IndexCount = 6, BlendAt = -1
                    });
                }
                frames[p] = f;
            }

            var ctx = new EffectContext(1f / 30f, 0.0, null, cam, true, null, Matrix4x4.identity);
            var buf = new FireSource[1 + FireDetector.MaxDetected];

            // Run 40 captures (~1.33s game time) so all 15 torches settle and lock.
            for (int rev = 1; rev <= 40; rev++)
            {
                rt.StepDetection("/map/ptkl/ptkl01/", "/map/ptkl/ptkl01/", true, frames[rev % frames.Length], idOf, rev);
                rt.Fire.Tick(null, ctx);
            }

            Assert.That(rt.HiddenCards, Is.EqualTo(15), "all 15 Kilika dock torches fit without cap churn");
            int n0 = rt.Fire.CopyActiveSources(buf);
            Assert.That(n0, Is.EqualTo(15));
            var lockedYs = new float[15];
            for (int i = 0; i < 15; i++) lockedYs[i] = buf[i].Base.y;

            // Verify zero bobbing and zero GC allocations across 24 more oscillating captures.
            int nextRev = 41;
            Allocations.None("anchored extra fires steady state", () =>
            {
                for (int k = 0; k < 24; k++)
                {
                    rt.StepDetection("/map/ptkl/ptkl01/", "/map/ptkl/ptkl01/", true, frames[nextRev % frames.Length], idOf, nextRev);
                    rt.Fire.Tick(null, ctx);
                    nextRev++;
                }
            });

            int n1 = rt.Fire.CopyActiveSources(buf);
            Assert.That(n1, Is.EqualTo(15));
            for (int i = 0; i < 15; i++)
                Assert.That(buf[i].Base.y, Is.EqualTo(lockedYs[i]), $"torch {i} base.y stayed locked still");

            // Steep camera-pitch dip: an already-accepted own card temporarily drops below MinFlameAspect (spanY=3, horiz=5)
            // — must remain tracked and locked rather than blinking off while its classic card is still hidden.
            var pitched = new EffectDrawView.Frame();
            for (int t = 0; t < 15; t++)
            {
                int vf = pitched.VertexCount, ix = pitched.IndexCount;
                float x = t * 20f;
                float spanY = t == 0 ? 3.0f : 7.5f;
                float minY = 35.0f + (t == 0 ? 2.25f : 0f);
                pitched.Positions[vf + 0] = new Vector3(x - 2.5f, minY, 20f);
                pitched.Positions[vf + 1] = new Vector3(x + 2.5f, minY, 20f);
                pitched.Positions[vf + 2] = new Vector3(x + 2.5f, minY + spanY, 20f);
                pitched.Positions[vf + 3] = new Vector3(x - 2.5f, minY + spanY, 20f);
                for (int k = 0; k < 4; k++) pitched.Colours[vf + k] = new Color(0.98f, 0.52f, 0.04f, 0.4f);
                pitched.Indices[ix + 0] = 0; pitched.Indices[ix + 1] = 1; pitched.Indices[ix + 2] = 2;
                pitched.Indices[ix + 3] = 0; pitched.Indices[ix + 4] = 2; pitched.Indices[ix + 5] = 3;
                pitched.VertexCount += 4; pitched.IndexCount += 6;
                pitched.Draws.Add(new EffectDrawView.Draw
                {
                    Pass = EffectDrawView.PassMain, Flags = 0xA, First = vf, Vertices = 4,
                    IndexFirst = ix, IndexCount = 6, BlendAt = -1
                });
            }
            for (int k = 0; k < 5; k++)
            {
                rt.StepDetection("/map/ptkl/ptkl01/", "/map/ptkl/ptkl01/", true, pitched, idOf, nextRev++);
                rt.Fire.Tick(null, ctx);
            }
            Assert.That(rt.Fire.CopyActiveSources(buf), Is.EqualTo(15), "own torch survives camera-pitch aspect dip without blinking out");
            Assert.That(buf[0].Base.y, Is.EqualTo(lockedYs[0]), "pitched own torch stays locked at its bowl");

            // F7 LiveLook round-trip on a held frame (dt=0) in the same room preserves exact locked anchors.
            var heldCtx = new EffectContext(0f, 0.0, null, cam, true, null, Matrix4x4.identity);
            FireLook.Override = false;
            rt.StepDetection("/map/ptkl/ptkl01/", "/map/ptkl/ptkl01/", true, frames[5], idOf, nextRev++);
            rt.Fire.Tick(null, heldCtx);
            Assert.That(rt.Fire.ActiveFires, Is.EqualTo(0), "Classic look draws no Remastered fires");
            Assert.That(rt.HiddenCards, Is.EqualTo(0), "Classic look restores game cards");
            FireLook.Override = true;
            // Re-enable on a peak-sawtooth frame (different raw minY) with dt=0: locked bowl Y must come back verbatim!
            rt.StepDetection("/map/ptkl/ptkl01/", "/map/ptkl/ptkl01/", true, frames[11], idOf, nextRev++);
            rt.Fire.Tick(null, heldCtx);
            Assert.That(rt.Fire.CopyActiveSources(buf), Is.EqualTo(15));
            for (int i = 0; i < 15; i++)
                Assert.That(buf[i].Base.y, Is.EqualTo(lockedYs[i]), $"torch {i} restored exact locked base.y across F7 toggle on dt=0");

            // If one torch goes out while in Classic, toggling back to Remastered (even on dt=0) must drop it
            // immediately instead of resurrecting a ghost flame, while surviving torches keep exact locked bases.
            FireLook.Override = false;
            rt.StepDetection("/map/ptkl/ptkl01/", "/map/ptkl/ptkl01/", true, frames[11], idOf, nextRev++);
            rt.Fire.Tick(null, heldCtx);
            var fFourteen = new EffectDrawView.Frame();
            var ids14 = new List<string>(14);
            for (int t = 1; t < 15; t++)
            {
                int vf = fFourteen.VertexCount, ix = fFourteen.IndexCount;
                float x = t * 20f;
                fFourteen.Positions[vf + 0] = new Vector3(x - 2.5f, 36.2f, 20f);
                fFourteen.Positions[vf + 1] = new Vector3(x + 2.5f, 36.2f, 20f);
                fFourteen.Positions[vf + 2] = new Vector3(x + 2.5f, 43.7f, 20f);
                fFourteen.Positions[vf + 3] = new Vector3(x - 2.5f, 43.7f, 20f);
                for (int k = 0; k < 4; k++) fFourteen.Colours[vf + k] = new Color(0.98f, 0.52f, 0.04f, 0.4f);
                fFourteen.Indices[ix + 0] = 0; fFourteen.Indices[ix + 1] = 1; fFourteen.Indices[ix + 2] = 2;
                fFourteen.Indices[ix + 3] = 0; fFourteen.Indices[ix + 4] = 2; fFourteen.Indices[ix + 5] = 3;
                fFourteen.VertexCount += 4; fFourteen.IndexCount += 6;
                fFourteen.Draws.Add(new EffectDrawView.Draw
                {
                    Pass = EffectDrawView.PassMain, Flags = 0xA, First = vf, Vertices = 4,
                    IndexFirst = ix, IndexCount = 6, BlendAt = -1
                });
                ids14.Add(ids[t]);
            }
            FireLook.Override = true;
            rt.StepDetection("/map/ptkl/ptkl01/", "/map/ptkl/ptkl01/", true, fFourteen, i => ids14[i], nextRev++);
            rt.Fire.Tick(null, heldCtx);
            Assert.That(rt.Fire.CopyActiveSources(buf), Is.EqualTo(14), "extinguished torch must not ghost-burn after F7 back to Remastered on dt=0");
            Assert.That(rt.Fire.HasTracked(ids[0]), Is.False, "extinguished torch dropped on resume");
            for (int i = 0; i < 14; i++)
                Assert.That(buf[i].Base.y, Is.EqualTo(lockedYs[i + 1]), $"surviving torch {i + 1} kept exact locked base.y");

            // MissCapturesToDrop grace & cap eviction: fill all MaxDetected slots, then drop fp4 and introduce fp99 in the same capture.
            int cap = FireDetector.MaxDetected;
            var fullIds = new List<string>(cap);
            var fullObs = new List<FireObservation>(cap);
            var fullTemplates = new List<FireSource>(cap);
            for (int i = 0; i < cap; i++)
            {
                string fid = $"ptkl01-fp{i + 4}";
                fullIds.Add(fid);
                var obs = MakeTorchObs(new Vector3(i * 20f, 0f, 20f), 35f, 7.5f, 2.5f);
                fullObs.Add(obs);
                fullTemplates.Add(new FireSource { Base = obs.Base, Radius = obs.Radius, Height = obs.Height, Seed = FireDetector.HashId(fid) });
            }
            rt.Fire.ResetAnchors();
            rt.Fire.UpdateExtraFires(fullIds, fullObs, fullTemplates);
            Assert.That(rt.Fire.HasTracked("ptkl01-fp4"), Is.True);
            // Miss fp4 once (still in grace) while adding newcomer fp99 -> fp99 must evict the unseen slot immediately!
            fullIds[0] = "ptkl01-fp99";
            fullTemplates[0] = new FireSource { Base = fullObs[0].Base, Radius = 2.5f, Height = 7.5f, Seed = FireDetector.HashId("ptkl01-fp99") };
            rt.Fire.UpdateExtraFires(fullIds, fullObs, fullTemplates);
            Assert.That(rt.Fire.HasTracked("ptkl01-fp99"), Is.True, "newly detected fire evicts unseen slot at cap instead of being dropped");
            // When under cap, a missed fire survives 2 missed captures and drops on the 3rd (MissCapturesToDrop = 3).
            fullIds.RemoveAt(0); fullObs.RemoveAt(0); fullTemplates.RemoveAt(0);
            rt.Fire.UpdateExtraFires(fullIds, fullObs, fullTemplates);
            Assert.That(rt.Fire.HasTracked("ptkl01-fp99"), Is.True, "grace capture 1");
            rt.Fire.UpdateExtraFires(fullIds, fullObs, fullTemplates);
            Assert.That(rt.Fire.HasTracked("ptkl01-fp99"), Is.True, "grace capture 2");
            rt.Fire.UpdateExtraFires(fullIds, fullObs, fullTemplates);
            Assert.That(rt.Fire.HasTracked("ptkl01-fp99"), Is.False, "dropped after MissCapturesToDrop=3 misses");

            // Room with > MaxDetected fires (cap + 2): once cap are owned, shifting draw order so overflow fires appear
            // first must NOT churn the owned anchors; and when an owned fire drops or is evicted, its classic card is
            // unhidden immediately rather than left invisible for HoldCaptures=30.
            rt.Fire.ResetAnchors();
            rt.StepDetection("/map/other/other00/", "/map/other/other00/", true, new EffectDrawView.Frame(), _ => null, nextRev++);
            EffectDrawView.Frame BuildRoom(List<string> roomIds, out System.Func<int, string> mapId)
            {
                var rf = new EffectDrawView.Frame();
                for (int t = 0; t < roomIds.Count; t++)
                {
                    int vf = rf.VertexCount, ix = rf.IndexCount;
                    float x = t * 20f;
                    rf.Positions[vf + 0] = new Vector3(x - 2.5f, 35f, 20f);
                    rf.Positions[vf + 1] = new Vector3(x + 2.5f, 35f, 20f);
                    rf.Positions[vf + 2] = new Vector3(x + 2.5f, 42.5f, 20f);
                    rf.Positions[vf + 3] = new Vector3(x - 2.5f, 42.5f, 20f);
                    for (int k = 0; k < 4; k++) rf.Colours[vf + k] = new Color(0.98f, 0.52f, 0.04f, 0.4f);
                    rf.Indices[ix + 0] = 0; rf.Indices[ix + 1] = 1; rf.Indices[ix + 2] = 2;
                    rf.Indices[ix + 3] = 0; rf.Indices[ix + 4] = 2; rf.Indices[ix + 5] = 3;
                    rf.VertexCount += 4; rf.IndexCount += 6;
                    rf.Draws.Add(new EffectDrawView.Draw
                    {
                        Pass = EffectDrawView.PassMain, Flags = 0xA, First = vf, Vertices = 4,
                        IndexFirst = ix, IndexCount = 6, BlendAt = -1
                    });
                }
                var copy = new List<string>(roomIds);
                mapId = i => copy[i];
                return rf;
            }
            var roomOver = new List<string>(cap + 2);
            for (int t = 0; t < cap + 2; t++) roomOver.Add($"crowd-fp{t + 1}");
            string overflowId = $"crowd-fp{cap + 1}";
            var fNormal = BuildRoom(roomOver, out var idNormal);
            rt.StepDetection("/map/crowd/crowd00/", "/map/crowd/crowd00/", true, fNormal, idNormal, nextRev++);
            Assert.That(rt.HiddenCards, Is.EqualTo(cap));
            Assert.That(EffectReplacements.IsRegistered("crowd-fp1"), Is.True);
            Assert.That(EffectReplacements.IsRegistered(overflowId), Is.False, "overflow fire keeps its classic card");

            // Reverse draw order so overflow fires come FIRST in the capture: owned fp1..fp{cap} must stay put.
            var roomOverRev = new List<string>(roomOver);
            roomOverRev.Reverse();
            var fReversed = BuildRoom(roomOverRev, out var idReversed);
            rt.StepDetection("/map/crowd/crowd00/", "/map/crowd/crowd00/", true, fReversed, idReversed, nextRev++);
            Assert.That(rt.HiddenCards, Is.EqualTo(cap));
            Assert.That(rt.Fire.HasTracked("crowd-fp1"), Is.True, "owned fire keeps slot when draw order reverses");
            Assert.That(rt.Fire.HasTracked(overflowId), Is.False, "overflow fire does not churn an owned fire");
            Assert.That(EffectReplacements.IsRegistered(overflowId), Is.False);

            // If fp1 disappears while overflow fire is present, overflow takes the slot and fp1's classic card is unhidden at once.
            var roomNoFp1 = new List<string>(roomOver);
            roomNoFp1.RemoveAt(0);
            var fNoFp1 = BuildRoom(roomNoFp1, out var idNoFp1);
            rt.StepDetection("/map/crowd/crowd00/", "/map/crowd/crowd00/", true, fNoFp1, idNoFp1, nextRev++);
            Assert.That(rt.HiddenCards, Is.EqualTo(cap));
            Assert.That(rt.Fire.HasTracked(overflowId), Is.True, "newcomer takes freed slot");
            Assert.That(EffectReplacements.IsRegistered(overflowId), Is.True);
            Assert.That(rt.Fire.HasTracked("crowd-fp1"), Is.False, "evicted fp1 is no longer tracked");
            Assert.That(EffectReplacements.IsRegistered("crowd-fp1"), Is.False, "evicted fp1 classic card is restored immediately (not hidden 30 captures)");
        }
        finally
        {
            FireLook.Override = savedOverride;
            rt?.DisposeForTest();
            Object.DestroyImmediate(go);
            Object.DestroyImmediate(camGo);
            EffectReplacements.Reset();
        }
    }

    [Test]
    public void FireDetectorHandlesKilikaTempleBraziersDeduplicatesHelpersAndRejectsGreenSconces()
    {
        var frame = new EffectDrawView.Frame();
        var ids = new List<string>();

        void AddQuads(string id, Vector3 center, float w, float h, int quads, Color col)
        {
            int first = frame.VertexCount;
            int idxFirst = frame.IndexCount;
            for (int q = 0; q < quads; q++)
            {
                float dx = quads > 1 ? ((q / (float)(quads - 1)) - 0.5f) * 0.2f : 0f;
                int v = first + q * 4;
                int ix = idxFirst + q * 6;
                frame.Positions[v + 0] = center + new Vector3(-w * 0.5f + dx, 0f, 0f);
                frame.Positions[v + 1] = center + new Vector3(w * 0.5f + dx, 0f, 0f);
                frame.Positions[v + 2] = center + new Vector3(w * 0.5f + dx, h, 0f);
                frame.Positions[v + 3] = center + new Vector3(-w * 0.5f + dx, h, 0f);
                for (int k = 0; k < 4; k++) frame.Colours[v + k] = col;
                frame.Indices[ix + 0] = q * 4 + 0; frame.Indices[ix + 1] = q * 4 + 1; frame.Indices[ix + 2] = q * 4 + 2;
                frame.Indices[ix + 3] = q * 4 + 0; frame.Indices[ix + 4] = q * 4 + 2; frame.Indices[ix + 5] = q * 4 + 3;
            }
            frame.VertexCount += quads * 4;
            frame.IndexCount += quads * 6;
            frame.Draws.Add(new EffectDrawView.Draw
            {
                Pass = EffectDrawView.PassMain, Flags = 0xA, First = first, Vertices = quads * 4,
                IndexFirst = idxFirst, IndexCount = quads * 6, BlendAt = -1
            });
            ids.Add(id);
        }

        var orange = new Color(0.84f, 0.52f, 0.14f, 0.5f);
        var green = new Color(0.35f, 0.58f, 0.16f, 0.4f);

        // 1. Co-located single-quad glow helper drawn BEFORE its multi-quad primary brazier -> only primary emitted.
        AddQuads("klyt05-fp12", new Vector3(27f, -7f, -75f), 18.6f, 30.9f, 1, new Color(0.50f, 0.25f, 0.08f, 0.4f));
        AddQuads("klyt05-fp5", new Vector3(26.8f, 6f, -74f), 14.0f, 20.4f, 12, orange);

        // 2. Co-located intermittent spark burst on top of brazier (neutral draws + brief warm pulse) -> rejected.
        AddQuads("klyt01-fp13", new Vector3(27.5f, 8f, -74.5f), 10f, 18f, 3, new Color(0.92f, 0.96f, 1.00f, 0.1f));
        AddQuads("klyt01-fp13", new Vector3(27.5f, 8f, -74.5f), 10f, 18f, 1, orange);

        // 3. Green wall sconce with 4 green draws + 1 momentarily warm draw -> rejected by bucket-wide hue check.
        for (int g = 0; g < 4; g++)
            AddQuads("klyt05-fp8", new Vector3(-50f, 52f, 125f), 12f, 24f, 3, green);
        AddQuads("klyt05-fp8", new Vector3(-50f, 52f, 125f), 12f, 24f, 1, new Color(0.45f, 0.42f, 0.18f, 0.3f));

        // 4. Giant arched niche flame (peaking at spanY=104, horiz=44, asp=2.36) + oversized 74x74 halo draw -> flame kept, halo ignored.
        AddQuads("klyt03-fp9", new Vector3(132f, 99f, 9f), 44f, 104f, 12, orange);
        AddQuads("klyt03-fp9", new Vector3(132f, 86f, 9f), 74f, 74f, 1, orange);

        // 5. Large multi-draw brazier: tall core draw (asp=1.63) + wider particle plume (combined asp=0.95) -> kept.
        AddQuads("klyt03-fp12", new Vector3(-50f, 105f, 155f), 20f, 32.6f, 3, orange);
        AddQuads("klyt03-fp12", new Vector3(-50f, 105f, 155f), 52f, 49.4f, 16, orange);

        // 6. Wide sunken horizontal fire pit (asp=0.33) -> rejected.
        AddQuads("klyt03-fp16", new Vector3(0f, -29f, -30f), 49.5f, 16.5f, 12, orange);

        // 7. Standalone near-invisible heat-shimmer flare (a=0.04, klyt01-fp13/14 even when its brazier is culled) -> rejected.
        AddQuads("klyt01-fp14", new Vector3(95f, 120f, 260f), 14f, 28f, 6, new Color(0.50f, 0.25f, 0.02f, 0.04f));

        // 8. Multi-draw faint shimmer where 1 sub-draw peaks above 0.08 while the bucket mean alpha is ~0.035 -> rejected.
        AddQuads("klyt01-fp13b", new Vector3(140f, 120f, 260f), 14f, 28f, 16, new Color(0.50f, 0.25f, 0.02f, 0.03f));
        AddQuads("klyt01-fp13b", new Vector3(140f, 120f, 260f), 14f, 28f, 1, new Color(0.75f, 0.40f, 0.05f, 0.12f));

        var found = new List<FireSource>(FireDetector.MaxDetected);
        var foundIds = new List<string>(FireDetector.MaxDetected);
        FireDetector.DetectExtraFires(frame, i => ids[i], found, foundIds);

        Assert.That(foundIds, Is.EquivalentTo(new[] { "klyt05-fp5", "klyt03-fp9", "klyt03-fp12" }),
            "keeps primary brazier, giant niche flame, and multi-draw brazier; skips co-located glow helper, spark burst, green sconce, faint shimmer, and flat fire pit");
        int nicheIdx = foundIds.IndexOf("klyt03-fp9");
        Assert.That(found[nicheIdx].Height, Is.EqualTo(72f).Within(0.1f), "giant niche flame height clamped safely");
        Assert.That(found[nicheIdx].Radius, Is.LessThanOrEqualTo(16f));
        Assert.That(found[nicheIdx].LightReach, Is.LessThanOrEqualTo(FireReplacement.DetectedLightReachMax));
    }

    [Test]
    public void FireRuntimeParksCulledFiresAcrossCameraPansWithoutDuplicateSetupsOrGhostBurn()
    {
        var go = new GameObject("parked-fire-test");
        FireRuntime? rt = null;
        bool? savedOverride = FireLook.Override;
        bool savedLegacy = FireDetector.LegacyDetection;
        try
        {
            EffectReplacements.Reset();
            FireDetector.LegacyDetection = false;
            FireLook.Override = true;
            EffectReplacements.SetEnabled(FireLook.Setting, true);

            rt = go.AddComponent<FireRuntime>();
            rt.InitForTest();

            EffectDrawView.Frame MakeQuadFrame(Vector3 basePos, Color col, string id, out System.Func<int, string?> idOf)
            {
                var f = new EffectDrawView.Frame();
                int vf = 0, ix = 0;
                f.Positions[vf + 0] = basePos + new Vector3(-3f, 0f, 0f);
                f.Positions[vf + 1] = basePos + new Vector3(3f, 0f, 0f);
                f.Positions[vf + 2] = basePos + new Vector3(3f, 14f, 0f);
                f.Positions[vf + 3] = basePos + new Vector3(-3f, 14f, 0f);
                for (int k = 0; k < 4; k++) f.Colours[vf + k] = col;
                f.Indices[ix + 0] = 0; f.Indices[ix + 1] = 1; f.Indices[ix + 2] = 2;
                f.Indices[ix + 3] = 0; f.Indices[ix + 4] = 2; f.Indices[ix + 5] = 3;
                f.VertexCount = 4; f.IndexCount = 6;
                f.Draws.Add(new EffectDrawView.Draw
                {
                    Pass = EffectDrawView.PassMain, Flags = 0xA, First = vf, Vertices = 4,
                    IndexFirst = ix, IndexCount = 6, BlendAt = -1
                });
                idOf = _ => id;
                return f;
            }

            var warm = new Color(0.95f, 0.50f, 0.08f, 0.45f);
            var cool = new Color(0.10f, 0.35f, 0.95f, 0.45f);
            var emptyFrame = new EffectDrawView.Frame();
            System.Func<int, string?> emptyIdOf = _ => null;
            var camGo = new GameObject("parked-fire-cam");
            var cam = camGo.AddComponent<Camera>();
            var ctx = new EffectContext(1f / 60f, 0.0, null, cam, true, null, Matrix4x4.identity);
            var buf = new FireSource[4];
            int rev = 1;
            try
            {
                // 1. Settle brazier over 8 captures so its FireAnchor locks.
                var fireFrame = MakeQuadFrame(new Vector3(50f, 10f, -20f), warm, "klyt03-fp2", out var fireIdOf);
                for (int i = 0; i < 8; i++)
                {
                    rt.StepDetection("/map/klyt/klyt03/", "/map/klyt/klyt03/", true, fireFrame, fireIdOf, rev++, assumeMaster: true);
                    rt.Fire!.Tick(null, ctx);
                }

                Assert.That(rt.RoomSetupCount, Is.EqualTo(1));
                Assert.That(rt.RoomUniqueFireCount, Is.EqualTo(1));
                Assert.That(rt.HiddenCards, Is.EqualTo(1));
                Assert.That(rt.Fire!.ActiveFires, Is.EqualTo(1));
                rt.Fire.CopyActiveSources(buf);
                Vector3 lockedBase = buf[0].Base;

                // 2. Game camera pans away for 50 captures (> HoldCaptures = 30): flame stops drawing after 3 captures (no ghost burn),
                //    anchor stays parked, and hidden card stays registered while absent (0 draws).
                for (int i = 0; i < 50; i++)
                {
                    rt.StepDetection("/map/klyt/klyt03/", "/map/klyt/klyt03/", true, emptyFrame, emptyIdOf, rev++, assumeMaster: true);
                    rt.Fire.Tick(null, ctx);
                }

                Assert.That(rt.Fire.ActiveFires, Is.EqualTo(0), "culled fire stops drawing after grace period (no ghost burn)");
                Assert.That(rt.Fire.HasTracked("klyt03-fp2"), Is.False);
                Assert.That(rt.Fire.HasParked("klyt03-fp2"), Is.True, "settled anchor stays parked for the room visit");
                Assert.That(rt.HiddenCards, Is.EqualTo(1), "hidden card stays registered while absent from capture");
                Assert.That(rt.RoomSetupCount, Is.EqualTo(1));

                // 3. Camera pans back (even with a 0.6u observation jitter): restores exact locked base with ZERO second set-up!
                var jitteredFire = MakeQuadFrame(new Vector3(50.3f, 10.6f, -20f), warm, "klyt03-fp2", out var jitterIdOf);
                rt.StepDetection("/map/klyt/klyt03/", "/map/klyt/klyt03/", true, jitteredFire, jitterIdOf, rev++, assumeMaster: true);
                rt.Fire.Tick(null, ctx);

                Assert.That(rt.Fire.ActiveFires, Is.EqualTo(1));
                Assert.That(rt.Fire.HasTracked("klyt03-fp2"), Is.True);
                Assert.That(rt.Fire.HasParked("klyt03-fp2"), Is.False);
                Assert.That(rt.RoomSetupCount, Is.EqualTo(1), "returning parked fire must not trigger a second set-up");
                Assert.That(rt.RoomUniqueFireCount, Is.EqualTo(1));
                rt.Fire.CopyActiveSources(buf);
                Assert.That(Vector3.Distance(buf[0].Base, lockedBase), Is.LessThan(0.1f), "parked anchor holds locked base instead of snapping 0.67u");

                // 4. Park again, then emit cool non-fire draws on the same id -> hidden card releases and parked anchor is forgotten immediately.
                for (int i = 0; i < 4; i++)
                {
                    rt.StepDetection("/map/klyt/klyt03/", "/map/klyt/klyt03/", true, emptyFrame, emptyIdOf, rev++, assumeMaster: true);
                    rt.Fire.Tick(null, ctx);
                }
                Assert.That(rt.Fire.HasParked("klyt03-fp2"), Is.True);

                var blueFrame = MakeQuadFrame(new Vector3(50f, 10f, -20f), cool, "klyt03-fp2", out var blueIdOf);
                rt.StepDetection("/map/klyt/klyt03/", "/map/klyt/klyt03/", true, blueFrame, blueIdOf, rev++, assumeMaster: true);
                Assert.That(rt.HiddenCards, Is.EqualTo(0), "non-fire draws under a parked id release the hidden card immediately");
                Assert.That(rt.Fire.HasParked("klyt03-fp2"), Is.False, "non-fire draws forget the parked anchor");
                Assert.That(EffectReplacements.IsRegistered("klyt03-fp2"), Is.False);

                // 5. Leaving the room wipes parked anchors and resets room setup counters.
                rt.StepDetection("/map/klyt/klyt05/", "/map/klyt/klyt05/", true, emptyFrame, emptyIdOf, rev++, assumeMaster: true);
                Assert.That(rt.RoomSetupCount, Is.EqualTo(0));
                Assert.That(rt.RoomUniqueFireCount, Is.EqualTo(0));
            }
            finally
            {
                Object.DestroyImmediate(camGo);
            }
        }
        finally
        {
            FireDetector.LegacyDetection = savedLegacy;
            FireLook.Override = savedOverride;
            rt?.DisposeForTest();
            Object.DestroyImmediate(go);
            EffectReplacements.Reset();
        }
    }

    [Test]
    public void FireCatalogueReplacesKilikaGreatHallOneForOneAndFollowsLiveFpLifecycle()
    {
        var go = new GameObject("catalogue-fire-test");
        var camGo = new GameObject("catalogue-fire-cam");
        var cam = camGo.AddComponent<Camera>();
        FireRuntime? rt = null;
        bool? savedOverride = FireLook.Override;
        bool savedLegacy = FireDetector.LegacyDetection;
        try
        {
            EffectReplacements.Reset();
            FireDetector.LegacyDetection = false;
            FireLook.Override = true;
            EffectReplacements.SetEnabled(FireLook.Setting, true);

            // Catalogue covers whole game cleanly with unique (level, prog) entries and valid recipes.
            Assert.That(FireCatalogue.RoomCount, Is.GreaterThanOrEqualTo(35));
            Assert.That(FireCatalogue.LevelKeyOf("/map/klyt/klyt05/"), Is.EqualTo("klyt05"));
            Assert.That(FireCatalogue.TryMatch("klyt05", 0, out var ringRule), Is.True);
            Assert.That(ringRule.Type, Is.EqualTo(FireType.TempleBrazier));
            Assert.That(FireCatalogue.TryMatch("klyt05", 1, out _), Is.False, "green wall sconce excluded");
            Assert.That(FireCatalogue.TryMatch("klyt05", 3, out _), Is.False, "ring glow halo excluded (no doubling)");
            Assert.That(FireCatalogue.TryMatch("znkd06", 0, out var heroRule), Is.True);
            Assert.That(heroRule.Type, Is.EqualTo(FireType.HeroCampfire));

            // FpEntry binary decode round-trip (including FlagEnded from Fp_End / run + 0x1d).
            var raw = new byte[4 + 32];
            System.BitConverter.GetBytes(1).CopyTo(raw, 0);
            System.BitConverter.GetBytes((ushort)7).CopyTo(raw, 4);
            System.BitConverter.GetBytes((ushort)3).CopyTo(raw, 6);
            System.BitConverter.GetBytes((ushort)12).CopyTo(raw, 8);
            System.BitConverter.GetBytes((ushort)(FpEntry.FlagActive | FpEntry.FlagEnded)).CopyTo(raw, 10);
            System.BitConverter.GetBytes(27.3f).CopyTo(raw, 12);
            System.BitConverter.GetBytes(10.0f).CopyTo(raw, 16);
            System.BitConverter.GetBytes(-74.6f).CopyTo(raw, 20);
            System.BitConverter.GetBytes(0.5f).CopyTo(raw, 24);
            System.BitConverter.GetBytes(0.5f).CopyTo(raw, 28);
            System.BitConverter.GetBytes(0.5f).CopyTo(raw, 32);
            var decoded = new List<FpEntry>();
            Assert.That(FpEntry.Decode(raw, raw.Length, decoded), Is.EqualTo(1));
            Assert.That(decoded[0].EntryIndex, Is.EqualTo(7));
            Assert.That(decoded[0].ProgIndex, Is.EqualTo(3));
            Assert.That(decoded[0].IsActive, Is.True);
            Assert.That(decoded[0].IsEnded, Is.True);
            Assert.That(decoded[0].Pos.x, Is.EqualTo(-27.3f).Within(1e-4f), "Gd.Space.Point converts Godot X to Unity X");

            rt = go.AddComponent<FireRuntime>();
            rt.InitForTest();
            var ctx = new EffectContext(1f / 60f, 0.0, null, cam, true, null, Matrix4x4.identity);
            var emptyFrame = new EffectDrawView.Frame();
            System.Func<int, string?> emptyIdOf = _ => null;
            var buf = new FireSource[32];

            // Build exact klyt05 g_FpData table: 8 ring braziers (p0), 4 green sconces (p1/p2),
            // 10 glow halos (p3/p4), 2 pedestal braziers (p5/p6), 1 spark (p7), 12 point lights (p11).
            var klyt05 = new List<FpEntry>();
            for (ushort i = 0; i < 8; i++)
                klyt05.Add(new FpEntry { EntryIndex = i, ProgIndex = 0, StateFlags = FpEntry.FlagActive, Pos = new Vector3(i * 20f, 10f, -50f), Scale = new Vector3(0.5f, 0.5f, 0.5f) });
            for (ushort i = 8; i < 12; i++)
                klyt05.Add(new FpEntry { EntryIndex = i, ProgIndex = (ushort)(i < 10 ? 1 : 2), StateFlags = FpEntry.FlagActive, Pos = new Vector3(i * 15f, 50f, 125f), Scale = new Vector3(0.5f, 0.5f, 0.5f) });
            for (ushort i = 12; i < 20; i++)
                klyt05.Add(new FpEntry { EntryIndex = i, ProgIndex = 3, StateFlags = FpEntry.FlagActive, Pos = new Vector3((i - 12) * 20f, 7f, -50f), Scale = new Vector3(0.1f, 0.1f, 0.1f) });
            klyt05.Add(new FpEntry { EntryIndex = 20, ProgIndex = 4, StateFlags = FpEntry.FlagActive, Pos = new Vector3(-37.4f, 9.6f, 55.5f), Scale = new Vector3(0.1f, 0.1f, 0.1f) });
            klyt05.Add(new FpEntry { EntryIndex = 21, ProgIndex = 4, StateFlags = FpEntry.FlagActive, Pos = new Vector3(37.4f, 9.6f, 54.5f), Scale = new Vector3(0.1f, 0.1f, 0.1f) });
            klyt05.Add(new FpEntry { EntryIndex = 22, ProgIndex = 5, StateFlags = FpEntry.FlagActive, Pos = new Vector3(-37.4f, 13f, 55.2f), Scale = new Vector3(0.8f, 0.8f, 0.8f) });
            klyt05.Add(new FpEntry { EntryIndex = 23, ProgIndex = 6, StateFlags = FpEntry.FlagActive, Pos = new Vector3(37.4f, 13f, 55.2f), Scale = new Vector3(0.8f, 0.8f, 0.8f) });
            klyt05.Add(new FpEntry { EntryIndex = 24, ProgIndex = 7, StateFlags = FpEntry.FlagActive, Pos = new Vector3(37.4f, 13f, 55.2f), Scale = new Vector3(0.8f, 0.8f, 0.8f) });

            int rev = 1;
            for (int f = 0; f < 40; f++)
            {
                rt.StepDetection("/map/klyt/klyt05/", "/map/klyt/klyt05/", true, emptyFrame, emptyIdOf, rev++, assumeMaster: true, fpEntries: klyt05);
                rt.Fire!.Tick(null, ctx);
            }

            Assert.That(rt.Fire!.ActiveFires, Is.EqualTo(10), "exact 1-for-1: 8 ring + 2 pedestal braziers, 0 doubled from glow halos, 0 green sconces");
            Assert.That(rt.HiddenCards, Is.EqualTo(10));
            Assert.That(rt.RoomSetupCount, Is.EqualTo(10), "exact 1 setup per fire per visit across 40 captures");
            Assert.That(rt.RoomUniqueFireCount, Is.EqualTo(10));
            Assert.That(EffectReplacements.IsRegistered("klyt05-fp8"), Is.False, "green wall sconce stays Classic");
            Assert.That(EffectReplacements.IsRegistered("klyt05-fp12"), Is.False, "ring glow halo not doubled");

            // Hiding fp0 in g_FpDisp immediately drops it and releases its hidden card; moving fp22 moves its Remastered base immediately.
            var e0 = klyt05[0]; e0.StateFlags = FpEntry.FlagHidden; klyt05[0] = e0;
            var e22 = klyt05[22]; e22.Pos = new Vector3(-40f, 15f, 60f); e22.StateFlags = (ushort)(FpEntry.FlagActive | FpEntry.FlagPlacedByMatrix); klyt05[22] = e22;
            rt.StepDetection("/map/klyt/klyt05/", "/map/klyt/klyt05/", true, emptyFrame, emptyIdOf, rev++, assumeMaster: true, fpEntries: klyt05);
            rt.Fire.Tick(null, ctx);
            Assert.That(rt.Fire.ActiveFires, Is.EqualTo(9), "hidden game fire extinguishes immediately");
            Assert.That(EffectReplacements.IsRegistered("klyt05-fp0"), Is.False);
            int n = rt.Fire.CopyActiveSources(buf);
            bool foundMoved = false;
            for (int i = 0; i < n; i++)
                if (buf[i].Seed == FireDetector.HashId("klyt05-fp22"))
                    foundMoved = Mathf.Abs(buf[i].Base.x - (-40f)) < 1e-4f && Mathf.Abs(buf[i].Base.z - 60f) < 1e-4f;
            Assert.That(foundMoved, Is.True, "moving game fire moves its Remastered flame frame-for-frame");

            // HideOnly companion layer (klyt09 prog=0 co-located with prog=1): hides both cards, spawns only 1 Remastered fire!
            var klyt09 = new List<FpEntry>
            {
                new FpEntry { EntryIndex = 0, ProgIndex = 0, StateFlags = FpEntry.FlagActive, Pos = new Vector3(10f, 5f, 10f), Scale = new Vector3(0.3f, 0.3f, 0.3f) },
                new FpEntry { EntryIndex = 1, ProgIndex = 1, StateFlags = FpEntry.FlagActive, Pos = new Vector3(10f, 5f, 10f), Scale = new Vector3(0.35f, 0.35f, 0.35f) },
            };
            rt.StepDetection("/map/klyt/klyt09/", "/map/klyt/klyt09/", true, emptyFrame, emptyIdOf, rev++, assumeMaster: true, fpEntries: klyt09);
            rt.Fire.Tick(null, ctx);
            Assert.That(rt.Fire.ActiveFires, Is.EqualTo(1), "HideOnly helper layer never spawns a second fire");
            Assert.That(EffectReplacements.IsRegistered("klyt09-fp0"), Is.True, "HideOnly helper card is hidden");
            Assert.That(EffectReplacements.IsRegistered("klyt09-fp1"), Is.True, "primary flame card is hidden");

            // HeroCampfire (znkd06 prog=0) never duplicates into extra fires.
            var znkd06 = new List<FpEntry>
            {
                new FpEntry { EntryIndex = 0, ProgIndex = 0, StateFlags = FpEntry.FlagActive, Pos = new Vector3(5f, 3f, 22f), Scale = new Vector3(0.3f, 0.3f, 0.3f) },
            };
            rt.StepDetection("/map/znkd/znkd06/", "/map/znkd/znkd06/", true, emptyFrame, emptyIdOf, rev++, assumeMaster: true, fpEntries: znkd06);
            rt.Fire.Tick(null, ctx);
            Assert.That(rt.Fire.ActiveFires, Is.EqualTo(0), "znkd06-fp0 stays on FireReplacement's dedicated CampfireKey path");

            // Review: more live fires than fire slots: the ones past the cap keep the game's own card (never a hidden
            // card with nothing drawn in its place).
            var crowded = new List<FpEntry>();
            for (ushort i = 0; i < FireDetector.MaxDetected + 2; i++)
                crowded.Add(new FpEntry { EntryIndex = i, ProgIndex = 3, StateFlags = FpEntry.FlagActive, Pos = new Vector3(i * 10f, 0f, 0f), Scale = Vector3.one });
            rt.StepDetection("/map/azit/azit03/", "/map/azit/azit03/", true, emptyFrame, emptyIdOf, rev++, assumeMaster: true, fpEntries: crowded);
            rt.Fire.Tick(null, ctx);
            Assert.That(rt.Fire.ActiveFires, Is.EqualTo(FireDetector.MaxDetected));
            Assert.That(rt.HiddenCards, Is.EqualTo(FireDetector.MaxDetected), "one hidden card per drawn fire");
            Assert.That(EffectReplacements.IsRegistered($"azit03-fp{FireDetector.MaxDetected}"), Is.False, "past the cap the game's card stays");
        }
        finally
        {
            FireDetector.LegacyDetection = savedLegacy;
            FireLook.Override = savedOverride;
            rt?.DisposeForTest();
            Object.DestroyImmediate(go);
            Object.DestroyImmediate(camGo);
            EffectReplacements.Reset();
        }
    }

    [Test]
    public void FireCatalogueRulesAreUniqueAndEveryHelperLayerHasAPrimary()
    {
        var seen = new HashSet<(string, ushort)>();
        var primaries = new HashSet<string>(System.StringComparer.Ordinal);
        foreach (var r in FireCatalogue.Rules)
        {
            Assert.That(seen.Add((r.LevelKey, r.ProgIndex)), Is.True, $"{r.LevelKey} program {r.ProgIndex} is catalogued once");
            Assert.That(r.Type, Is.Not.EqualTo(FireType.None), $"{r.LevelKey} program {r.ProgIndex} has a type");
            Assert.That(FireCatalogue.RecipeOf(r.Type).BaseRadius, Is.GreaterThan(0f), $"{r.Type} has a recipe");
            Assert.That(r.ExpectedCount, Is.GreaterThan(0), $"{r.LevelKey} program {r.ProgIndex} has its entry count");
            if (!r.HideOnly) primaries.Add(r.LevelKey);
        }
        foreach (var r in FireCatalogue.Rules)
            if (r.HideOnly)
                Assert.That(primaries.Contains(r.LevelKey), Is.True, $"{r.LevelKey}'s helper layer {r.ProgIndex} sits on a catalogued fire");
    }

    [Test]
    public void CataloguedFiresSizeFromClassicDrawsOncePerVisitWithYawInvarianceAndZeroAlloc()
    {
        EffectDrawView.Frame MakeBillboards(string id, Vector3 entryPos, float width, float height, float baseOffset,
            float yawDeg, int coreQuads = 1, bool addDownwindSparks = false, bool addSmoke = false, bool addOversizedHalo = false)
        {
            var frame = new EffectDrawView.Frame();
            float rad = yawDeg * Mathf.Deg2Rad;
            Vector3 right = new Vector3(Mathf.Cos(rad), 0f, Mathf.Sin(rad));
            var warm = new Color(0.95f, 0.48f, 0.08f, 0.65f);

            void AddDraw(Vector3 center, float w, float h, int quads, Color col, uint flags, bool sparkOffset = false)
            {
                int first = frame.VertexCount;
                int idxFirst = frame.IndexCount;
                for (int q = 0; q < quads; q++)
                {
                    Vector3 shift = sparkOffset ? new Vector3(55f + q * 8f, 12f, 0f) : Vector3.zero;
                    Vector3 c = center + shift;
                    int v = first + q * 4;
                    int ix = idxFirst + q * 6;
                    frame.Positions[v + 0] = c - right * (w * 0.5f);
                    frame.Positions[v + 1] = c + right * (w * 0.5f);
                    frame.Positions[v + 2] = c + right * (w * 0.5f) + Vector3.up * h;
                    frame.Positions[v + 3] = c - right * (w * 0.5f) + Vector3.up * h;
                    for (int k = 0; k < 4; k++) frame.Colours[v + k] = col;
                    frame.Indices[ix + 0] = q * 4 + 0; frame.Indices[ix + 1] = q * 4 + 1; frame.Indices[ix + 2] = q * 4 + 2;
                    frame.Indices[ix + 3] = q * 4 + 0; frame.Indices[ix + 4] = q * 4 + 2; frame.Indices[ix + 5] = q * 4 + 3;
                }
                frame.VertexCount += quads * 4;
                frame.IndexCount += quads * 6;
                frame.Draws.Add(new EffectDrawView.Draw
                {
                    Pass = EffectDrawView.PassMain, Flags = flags, First = first, Vertices = quads * 4,
                    IndexFirst = idxFirst, IndexCount = quads * 6, BlendAt = -1
                });
            }

            Vector3 baseAt = new Vector3(entryPos.x, entryPos.y + baseOffset, entryPos.z);
            AddDraw(baseAt, width, height, coreQuads, warm, 0xA);
            if (addDownwindSparks)
                AddDraw(baseAt, 2f, 3f, 2, warm, 0xA, sparkOffset: true);
            if (addSmoke)
                AddDraw(baseAt + Vector3.up * 8f, 40f, 60f, 4, new Color(0.25f, 0.25f, 0.25f, 0.4f), 0x8);
            if (addOversizedHalo)
                AddDraw(baseAt - Vector3.up * 10f, 80f, 80f, 1, warm, 0xA);
            return frame;
        }

        // 1. Yaw invariance (0 deg vs 45 deg): identical radius, height, and vertical offset.
        var pos = new Vector3(20f, 12f, -30f);
        var f0 = MakeBillboards("klyt05-fp0", pos, width: 12f, height: 22f, baseOffset: -2f, yawDeg: 0f);
        var f45 = MakeBillboards("klyt05-fp0", pos, width: 12f, height: 22f, baseOffset: -2f, yawDeg: 45f);
        Assert.That(FireDetector.MeasureCataloguedFire(f0, _ => "klyt05-fp0", "klyt05-fp0", pos, out var m0), Is.True);
        Assert.That(FireDetector.MeasureCataloguedFire(f45, _ => "klyt05-fp0", "klyt05-fp0", pos, out var m45), Is.True);
        Assert.That(m0.Radius, Is.EqualTo(12f * FireDetector.MeasuredRadiusFactor).Within(0.01f));
        Assert.That(m45.Radius, Is.EqualTo(m0.Radius).Within(0.01f), "horizontal diameter is invariant to billboard yaw");
        Assert.That(m45.Height, Is.EqualTo(22f * FireDetector.MeasuredHeightFactor).Within(0.01f));
        Assert.That(m45.OffsetY, Is.EqualTo(-2f + 22f * FireDetector.MeasuredBaseFraction).Within(0.01f));

        // 2. Downwind sparks, alpha-blended smoke, and oversized square halos do not inflate core flame bounds.
        var noisy = MakeBillboards("klyt01-fp3", pos, width: 10f, height: 18f, baseOffset: -1.5f, yawDeg: 30f,
            coreQuads: 8, addDownwindSparks: true, addSmoke: true, addOversizedHalo: true);
        Assert.That(FireDetector.MeasureCataloguedFire(noisy, _ => "klyt01-fp3", "klyt01-fp3", pos, out var mNoisy), Is.True);
        Assert.That(mNoisy.Radius, Is.EqualTo(10f * FireDetector.MeasuredRadiusFactor).Within(0.15f), "sparks/smoke/halo rejected");
        Assert.That(mNoisy.Height, Is.EqualTo(18f * FireDetector.MeasuredHeightFactor).Within(0.15f));

        // 2b. Single-quad camera-projected lens flare (klyt01 pattern) and single-quad ambient candle halo (bsyt04 pattern)
        //     are excluded when multi-quad warm flame draws exist.
        var candleFrame = new EffectDrawView.Frame();
        int vStart = 0, iStart = 0;
        // Multi-quad (3 quads = 12 verts) warm alpha-blended candle flame: 1.4u wide x 2.6u tall.
        for (int q = 0; q < 3; q++)
        {
            float w = 0.7f, h = 2.6f, y0 = pos.y - 0.5f;
            int v = vStart + q * 4;
            int ix = iStart + q * 6;
            candleFrame.Positions[v + 0] = new Vector3(pos.x - w, y0, pos.z);
            candleFrame.Positions[v + 1] = new Vector3(pos.x + w, y0, pos.z);
            candleFrame.Positions[v + 2] = new Vector3(pos.x + w, y0 + h, pos.z);
            candleFrame.Positions[v + 3] = new Vector3(pos.x - w, y0 + h, pos.z);
            for (int c = 0; c < 4; c++) candleFrame.Colours[v + c] = new Color(0.50f, 0.31f, 0.06f, 0.24f);
            int b = q * 4;
            candleFrame.Indices[ix + 0] = b; candleFrame.Indices[ix + 1] = b + 1; candleFrame.Indices[ix + 2] = b + 2;
            candleFrame.Indices[ix + 3] = b; candleFrame.Indices[ix + 4] = b + 2; candleFrame.Indices[ix + 5] = b + 3;
        }
        candleFrame.VertexCount = 12;
        candleFrame.IndexCount = 18;
        candleFrame.Draws.Add(new EffectDrawView.Draw
        {
            Pass = EffectDrawView.PassMain, Flags = 0x8, First = vStart, Vertices = 12,
            IndexFirst = iStart, IndexCount = 18, BlendAt = -1,
        });
        // Single-quad (4 verts) 9u wide additive ambient halo around the candle.
        vStart = candleFrame.VertexCount; iStart = candleFrame.IndexCount;
        candleFrame.Positions[vStart + 0] = new Vector3(pos.x - 4.5f, pos.y - 4.5f, pos.z);
        candleFrame.Positions[vStart + 1] = new Vector3(pos.x + 4.5f, pos.y - 4.5f, pos.z);
        candleFrame.Positions[vStart + 2] = new Vector3(pos.x + 4.5f, pos.y + 4.5f, pos.z);
        candleFrame.Positions[vStart + 3] = new Vector3(pos.x - 4.5f, pos.y + 4.5f, pos.z);
        for (int c = 0; c < 4; c++) candleFrame.Colours[vStart + c] = new Color(0.50f, 0.41f, 0.20f, 0.14f);
        candleFrame.Indices[iStart + 0] = 0; candleFrame.Indices[iStart + 1] = 1; candleFrame.Indices[iStart + 2] = 2;
        candleFrame.Indices[iStart + 3] = 0; candleFrame.Indices[iStart + 4] = 2; candleFrame.Indices[iStart + 5] = 3;
        candleFrame.VertexCount += 4;
        candleFrame.IndexCount += 6;
        candleFrame.Draws.Add(new EffectDrawView.Draw
        {
            Pass = EffectDrawView.PassMain, Flags = 0xa, First = vStart, Vertices = 4,
            IndexFirst = iStart, IndexCount = 6, BlendAt = -1,
        });
        Assert.That(FireDetector.MeasureCataloguedFire(candleFrame, _ => "bsyt04-fp0", "bsyt04-fp0", pos, out var mCandle), Is.True);
        Assert.That(mCandle.Radius, Is.EqualTo(1.4f * FireDetector.MeasuredRadiusFactor).Within(0.05f), "candle ambient halo rejected");
        Assert.That(mCandle.Height, Is.EqualTo(2.6f * FireDetector.MeasuredHeightFactor).Within(0.05f));

        // 3. FireRuntime settles once per visit, locks, propagates sibling ProgIndex measurement to culled fires,
        //    preserves locked size across F7 toggle, clears on room change, and allocates 0 bytes in steady state.
        var go = new GameObject("fire-size-visit-test");
        var camGo = new GameObject("fire-size-visit-cam");
        var cam = camGo.AddComponent<Camera>();
        FireRuntime? rt = null;
        bool? savedOverride = FireLook.Override;
        bool savedLegacy = FireDetector.LegacyDetection;
        try
        {
            EffectReplacements.Reset();
            FireDetector.LegacyDetection = false;
            FireLook.Override = true;
            EffectReplacements.SetEnabled(FireLook.Setting, true);

            rt = go.AddComponent<FireRuntime>();
            rt.InitForTest();
            var ctx = new EffectContext(1f / 60f, 0.0, null, cam, true, null, Matrix4x4.identity);
            var buf = new FireSource[8];

            // Two klyt05 prog=0 fires: fp0 is visible (emits draws), fp1 is initially culled (0 draws).
            var entries = new List<FpEntry>
            {
                new FpEntry { EntryIndex = 0, ProgIndex = 0, StateFlags = FpEntry.FlagActive, Pos = pos, Scale = new Vector3(0.5f, 0.5f, 0.5f) },
                new FpEntry { EntryIndex = 1, ProgIndex = 0, StateFlags = FpEntry.FlagActive, Pos = pos + new Vector3(40f, 0f, 0f), Scale = new Vector3(1.0f, 1.0f, 1.0f) },
            };
            System.Func<int, string?> fp0Only = _ => "klyt05-fp0";
            int rev = 1;
            for (int k = 0; k < FireRuntime.MeasuredSettleSamples; k++)
            {
                rt.StepDetection("/map/klyt/klyt05/", "/map/klyt/klyt05/", true, f0, fp0Only, rev++, assumeMaster: true, fpEntries: entries);
                rt.Fire!.Tick(null, ctx);
            }

            Assert.That(rt.TryGetMeasuredSize(0, out var locked0, out int s0), Is.True);
            Assert.That(s0, Is.EqualTo(FireRuntime.MeasuredSettleSamples), "fp0 locked after settle samples");
            Assert.That(rt.TryGetMeasuredSize(1, out _, out int s1), Is.False, "culled fp1 has no own draws yet");

            int n = rt.Fire!.CopyActiveSources(buf);
            Assert.That(n, Is.EqualTo(2));
            Assert.That(buf[0].Radius, Is.EqualTo(locked0.Radius).Within(0.01f), "fp0 uses its own measured radius");
            Assert.That(buf[1].Radius, Is.EqualTo(locked0.Radius * 2f).Within(0.05f), "culled sibling fp1 inherits normalized prog measurement scaled by entry.Scale");

            // Once locked, a later wild frame does NOT overwrite fp0's locked size and allocates zero bytes.
            var wild = MakeBillboards("klyt05-fp0", pos, width: 35f, height: 60f, baseOffset: 5f, yawDeg: 0f);
            Allocations.None("catalogued fire locked steady state", () =>
            {
                for (int k = 0; k < 16; k++)
                {
                    rt.StepDetection("/map/klyt/klyt05/", "/map/klyt/klyt05/", true, wild, fp0Only, rev++, assumeMaster: true, fpEntries: entries);
                    rt.Fire!.Tick(null, ctx);
                }
            });
            rt.Fire!.CopyActiveSources(buf);
            Assert.That(buf[0].Radius, Is.EqualTo(locked0.Radius).Within(0.01f), "locked measurement stays fixed for the rest of the visit");

            // F7 Classic -> Remastered in the same room preserves locked measurement.
            FireLook.Override = false;
            rt.StepDetection("/map/klyt/klyt05/", "/map/klyt/klyt05/", true, wild, fp0Only, rev++, assumeMaster: true, fpEntries: entries);
            FireLook.Override = true;
            rt.StepDetection("/map/klyt/klyt05/", "/map/klyt/klyt05/", true, new EffectDrawView.Frame(), _ => null, rev++, assumeMaster: true, fpEntries: entries);
            rt.Fire!.Tick(null, ctx);
            rt.Fire!.CopyActiveSources(buf);
            Assert.That(buf[0].Radius, Is.EqualTo(locked0.Radius).Within(0.01f), "F7 toggle preserves visit measurements");

            // Fp_End (native clears FlagActive and sets FlagEnded) extinguishes fp0 immediately.
            var ended0 = entries[0]; ended0.StateFlags = FpEntry.FlagEnded; entries[0] = ended0;
            rt.StepDetection("/map/klyt/klyt05/", "/map/klyt/klyt05/", true, f0, fp0Only, rev++, assumeMaster: true, fpEntries: entries);
            rt.Fire!.Tick(null, ctx);
            Assert.That(rt.Fire!.ActiveFires, Is.EqualTo(1), "Fp_End extinguishes fire immediately");
            Assert.That(EffectReplacements.IsRegistered("klyt05-fp0"), Is.False);

            // Leaving the room wipes measurements so the next visit measures fresh.
            rt.StepDetection("/map/klyt/klyt01/", "/map/klyt/klyt01/", true, new EffectDrawView.Frame(), _ => null, rev++, assumeMaster: true, fpEntries: new List<FpEntry>());
            Assert.That(rt.TryGetMeasuredSize(0, out _, out _), Is.False, "room change clears cached measurements");
        }
        finally
        {
            FireDetector.LegacyDetection = savedLegacy;
            FireLook.Override = savedOverride;
            rt?.DisposeForTest();
            Object.DestroyImmediate(go);
            Object.DestroyImmediate(camGo);
            EffectReplacements.Reset();
        }
    }

    [Test]
    public void BuildSourcePreservesVerticalMidpointWhenMaxHeightClampsGiantFire()
    {
        var ruleWreck = new FireRule("azit06", 0, FireType.WreckageFire, expectedCount: 3);
        var giantEntry = new FpEntry
        {
            EntryIndex = 0, ProgIndex = 0, StateFlags = FpEntry.FlagActive,
            Pos = new Vector3(430f, 0f, 870f), Scale = new Vector3(6f, 6f, 6f),
        };
        // Classic plume spans [-180, +212] -> measured Height=255, OffsetY=-110 (midpoint +17.5).
        // Capping Height at MaxHeight=64 must keep the midpoint at +17.5 (Base.y = -14.5), not sink to -96.
        var giantMeasured = new FireMeasuredSize { Radius = 83f, Height = 255f, OffsetY = -110f };
        var giantSrc = FireCatalogue.BuildSource(in giantEntry, in ruleWreck, "azit06-fp0", in giantMeasured, hasMeasured: true);
        Assert.That(giantSrc.Radius, Is.EqualTo(18f).Within(1e-4f));
        Assert.That(giantSrc.Height, Is.EqualTo(64f).Within(1e-4f));
        Assert.That(giantSrc.Base.y, Is.EqualTo(-14.5f).Within(0.01f), "capped giant fire stays centered on Classic vertical midpoint");
        Assert.That(giantSrc.Base.y + giantSrc.Height * 0.5f, Is.EqualTo(17.5f).Within(0.01f));

        // Clamping UP to MinHeight (small candle) keeps the base anchored at the wick.
        var ruleCandle = new FireRule("bsyt04", 0, FireType.Candle, expectedCount: 5);
        var candleEntry = new FpEntry
        {
            EntryIndex = 0, ProgIndex = 0, StateFlags = FpEntry.FlagActive,
            Pos = new Vector3(11f, 29.5f, -11f), Scale = new Vector3(0.4f, 0.4f, 0.4f),
        };
        var candleMeasured = new FireMeasuredSize { Radius = 0.54f, Height = 1.45f, OffsetY = -0.49f };
        var candleSrc = FireCatalogue.BuildSource(in candleEntry, in ruleCandle, "bsyt04-fp0", in candleMeasured, hasMeasured: true);
        Assert.That(candleSrc.Height, Is.EqualTo(1.8f).Within(1e-4f));
        Assert.That(candleSrc.Base.y, Is.EqualTo(29.5f - 0.49f).Within(0.01f), "clamping up to MinHeight keeps wick base unchanged");
    }

    [Test]
    public void MeasureCataloguedFireKeepsLargeMultiQuadPlumesAndIsolatesBattleAndDelayedLighting()
    {
        var pos = new Vector3(0f, 10f, 0f);
        var warm = new Color(0.95f, 0.48f, 0.08f, 0.55f);

        // 1. Multi-quad large wreckage plume (90u wide x 95u tall, aspect 1.05) + wide flat ring (80u x 8u):
        //    the multi-quad plume stays in Tier 1 (not flagged as OversizedHalo), and the flat ring is rejected.
        var plumeFrame = new EffectDrawView.Frame();
        void AddQuads(float w, float h, int quads, float y0)
        {
            int first = plumeFrame.VertexCount;
            int idxFirst = plumeFrame.IndexCount;
            for (int q = 0; q < quads; q++)
            {
                int v = first + q * 4;
                int ix = idxFirst + q * 6;
                plumeFrame.Positions[v + 0] = new Vector3(pos.x - w * 0.5f, y0, pos.z);
                plumeFrame.Positions[v + 1] = new Vector3(pos.x + w * 0.5f, y0, pos.z);
                plumeFrame.Positions[v + 2] = new Vector3(pos.x + w * 0.5f, y0 + h, pos.z);
                plumeFrame.Positions[v + 3] = new Vector3(pos.x - w * 0.5f, y0 + h, pos.z);
                for (int k = 0; k < 4; k++) plumeFrame.Colours[v + k] = warm;
                plumeFrame.Indices[ix + 0] = q * 4 + 0; plumeFrame.Indices[ix + 1] = q * 4 + 1; plumeFrame.Indices[ix + 2] = q * 4 + 2;
                plumeFrame.Indices[ix + 3] = q * 4 + 0; plumeFrame.Indices[ix + 4] = q * 4 + 2; plumeFrame.Indices[ix + 5] = q * 4 + 3;
            }
            plumeFrame.VertexCount += quads * 4;
            plumeFrame.IndexCount += quads * 6;
            plumeFrame.Draws.Add(new EffectDrawView.Draw
            {
                Pass = EffectDrawView.PassMain, Flags = 0xA, First = first, Vertices = quads * 4,
                IndexFirst = idxFirst, IndexCount = quads * 6, BlendAt = -1,
            });
        }
        AddQuads(90f, 95f, quads: 4, y0: pos.y - 40f);
        AddQuads(80f, 8f, quads: 4, y0: pos.y - 2f); // flat ring must not pull bounds or reject the flame
        Assert.That(FireDetector.MeasureCataloguedFire(plumeFrame, _ => "azit00-fp1", "azit00-fp1", pos, out var mPlume), Is.True);
        Assert.That(mPlume.Radius, Is.EqualTo(90f * FireDetector.MeasuredRadiusFactor).Within(0.1f));
        Assert.That(mPlume.Height, Is.EqualTo(95f * FireDetector.MeasuredHeightFactor).Within(0.1f));

        // 2. Delayed script lighting (inactive at room entry, later activated) and battle -> field round-trip isolation.
        var go = new GameObject("fire-lifecycle-test");
        var camGo = new GameObject("fire-lifecycle-cam");
        var cam = camGo.AddComponent<Camera>();
        FireRuntime? rt = null;
        bool? savedOverride = FireLook.Override;
        bool savedLegacy = FireDetector.LegacyDetection;
        try
        {
            EffectReplacements.Reset();
            FireDetector.LegacyDetection = false;
            FireLook.Override = true;
            EffectReplacements.SetEnabled(FireLook.Setting, true);

            rt = go.AddComponent<FireRuntime>();
            rt.InitForTest();
            var ctx = new EffectContext(1f / 60f, 0.0, null, cam, true, null, Matrix4x4.identity);
            var emptyFrame = new EffectDrawView.Frame();
            var buf = new FireSource[8];
            int rev = 1;

            // Fire unlit at room entry (StateFlags = 0) -> nothing drawn, nothing hidden.
            var azitField = new List<FpEntry>
            {
                new FpEntry { EntryIndex = 3, ProgIndex = 3, StateFlags = 0, Pos = pos, Scale = new Vector3(0.5f, 0.5f, 0.5f) },
            };
            rt.StepDetection("/map/azit/azit03/", "/map/azit/azit03/", true, emptyFrame, _ => null, rev++, assumeMaster: true, fpEntries: azitField);
            rt.Fire!.Tick(null, ctx);
            Assert.That(rt.Fire.ActiveFires, Is.EqualTo(0));

            // Script lights it before draws arrive -> spawns at non-zero recipe fallback size.
            azitField[0] = new FpEntry { EntryIndex = 3, ProgIndex = 3, StateFlags = FpEntry.FlagActive, Pos = pos, Scale = new Vector3(0.5f, 0.5f, 0.5f) };
            rt.StepDetection("/map/azit/azit03/", "/map/azit/azit03/", true, emptyFrame, _ => null, rev++, assumeMaster: true, fpEntries: azitField);
            rt.Fire.Tick(null, ctx);
            Assert.That(rt.Fire.CopyActiveSources(buf), Is.EqualTo(1));
            Assert.That(buf[0].Radius, Is.GreaterThan(0f), "newly lit fire before first draw never stays at size 0");
            Assert.That(buf[0].Height, Is.GreaterThan(0f));

            // Draws arrive -> measures and locks on field size.
            for (int k = 0; k < FireRuntime.MeasuredSettleSamples; k++)
            {
                rt.StepDetection("/map/azit/azit03/", "/map/azit/azit03/", true, plumeFrame, _ => "azit03-fp3", rev++, assumeMaster: true, fpEntries: azitField);
                rt.Fire.Tick(null, ctx);
            }
            Assert.That(rt.TryGetMeasuredSize(3, out _, out int fieldSamples), Is.True);
            Assert.That(fieldSamples, Is.EqualTo(FireRuntime.MeasuredSettleSamples));

            // Enter battle stage (/btlmap/azit/azit03_a/) -> field measurement cleared; no leak into battle.
            var azitBattle = new List<FpEntry>
            {
                new FpEntry { EntryIndex = 3, ProgIndex = 6, StateFlags = FpEntry.FlagActive, Pos = pos, Scale = new Vector3(0.5f, 0.5f, 0.5f) },
            };
            rt.StepDetection("/btlmap/azit/azit03_a/", "/btlmap/azit/azit03_a/", true, emptyFrame, _ => null, rev++, assumeMaster: true, fpEntries: azitBattle);
            Assert.That(rt.TryGetMeasuredSize(3, out _, out _), Is.False, "field measurement never leaks into battle");

            // Return to field (/map/azit/azit03/) -> battle measurement cleared; measures fresh.
            rt.StepDetection("/map/azit/azit03/", "/map/azit/azit03/", true, emptyFrame, _ => null, rev++, assumeMaster: true, fpEntries: azitField);
            Assert.That(rt.TryGetMeasuredSize(3, out _, out _), Is.False, "battle measurement never leaks back into field");
        }
        finally
        {
            FireDetector.LegacyDetection = savedLegacy;
            FireLook.Override = savedOverride;
            rt?.DisposeForTest();
            Object.DestroyImmediate(go);
            Object.DestroyImmediate(camGo);
            EffectReplacements.Reset();
        }
    }

    [Test]
    public void FireLookMeasurementExtractsLuminanceOpacityWarmthSmokeFlickerAndAspect()
    {
        var pos = new Vector3(10f, 5f, 20f);
        EffectDrawView.Frame MakeFrame(Color flameCol, Color? smokeCol, float width, float height, int flameQuads = 4, int smokeQuads = 0)
        {
            var f = new EffectDrawView.Frame(512, 1024);
            void AddDraw(Color col, uint flags, int quads, float w, float h)
            {
                int first = f.VertexCount;
                int idxFirst = f.IndexCount;
                for (int q = 0; q < quads; q++)
                {
                    int v = first + q * 4;
                    int ix = idxFirst + q * 6;
                    float ox = (q - quads * 0.5f) * 0.1f;
                    f.Positions[v + 0] = new Vector3(pos.x - w * 0.5f + ox, pos.y, pos.z);
                    f.Positions[v + 1] = new Vector3(pos.x + w * 0.5f + ox, pos.y, pos.z);
                    f.Positions[v + 2] = new Vector3(pos.x + w * 0.5f + ox, pos.y + h, pos.z);
                    f.Positions[v + 3] = new Vector3(pos.x - w * 0.5f + ox, pos.y + h, pos.z);
                    for (int k = 0; k < 4; k++) f.Colours[v + k] = col;
                    f.Indices[ix + 0] = q * 4 + 0; f.Indices[ix + 1] = q * 4 + 1; f.Indices[ix + 2] = q * 4 + 2;
                    f.Indices[ix + 3] = q * 4 + 0; f.Indices[ix + 4] = q * 4 + 2; f.Indices[ix + 5] = q * 4 + 3;
                }
                f.VertexCount += quads * 4;
                f.IndexCount += quads * 6;
                f.Draws.Add(new EffectDrawView.Draw
                {
                    Pass = EffectDrawView.PassMain, Flags = flags, First = first, Vertices = quads * 4,
                    IndexFirst = idxFirst, IndexCount = quads * 6, BlendAt = -1,
                });
            }
            AddDraw(flameCol, flags: 0xA, quads: flameQuads, w: width, h: height);
            if (smokeCol.HasValue && smokeQuads > 0)
                AddDraw(smokeCol.Value, flags: 0x8, quads: smokeQuads, w: width * 1.1f, h: height * 1.2f);
            return f;
        }

        // 1. MeasureEffect & MeasureCataloguedFire distinguish bright clean flames from faint smoky wisps.
        var bright = MakeFrame(new Color(0.50f, 0.36f, 0.04f, 0.45f), null, width: 10f, height: 18f, flameQuads: 6);
        var faintSmoky = MakeFrame(new Color(0.50f, 0.24f, 0.12f, 0.12f), new Color(0.14f, 0.14f, 0.14f, 0.22f),
            width: 12f, height: 16f, flameQuads: 4, smokeQuads: 4);

        Assert.That(FireDetector.MeasureEffect(bright, _ => "znkd06-fp0", "znkd06-fp0", out FireObservation brightObs), Is.True);
        Assert.That(brightObs.HasLook, Is.True);
        Assert.That(brightObs.Look.MeanLum, Is.GreaterThan(0.55f));
        Assert.That(brightObs.Look.Opacity, Is.EqualTo(0.90f).Within(0.02f));
        Assert.That(brightObs.Look.Warmth, Is.GreaterThan(0.85f));
        Assert.That(brightObs.Look.SmokeShare, Is.EqualTo(0f));
        Assert.That(brightObs.Look.Aspect, Is.EqualTo(1.8f).Within(0.15f));

        Assert.That(FireDetector.MeasureCataloguedFire(faintSmoky, _ => "azit03-fp3", "azit03-fp3", pos, out var mFaint), Is.True);
        Assert.That(mFaint.HasLook, Is.True);
        Assert.That(mFaint.Look.MeanLum, Is.LessThan(0.25f));
        Assert.That(mFaint.Look.Opacity, Is.EqualTo(0.24f).Within(0.02f));
        Assert.That(mFaint.Look.SmokeShare, Is.EqualTo(0.50f).Within(0.05f));
        Assert.That(mFaint.Look.SmokeQuads, Is.EqualTo(4));

        // 2. Temporal flicker across settled captures in FireRuntime: flickering fire > steady fire.
        var go = new GameObject("fire-flicker-test");
        var camGo = new GameObject("fire-flicker-cam");
        var cam = camGo.AddComponent<Camera>();
        FireRuntime? rt = null;
        bool? savedOverride = FireLook.Override;
        bool savedLegacy = FireDetector.LegacyDetection;
        try
        {
            EffectReplacements.Reset();
            FireDetector.LegacyDetection = false;
            FireLook.Override = true;
            EffectReplacements.SetEnabled(FireLook.Setting, true);
            rt = go.AddComponent<FireRuntime>();
            rt.InitForTest();

            var entries = new List<FpEntry>
            {
                new FpEntry { EntryIndex = 0, ProgIndex = 0, StateFlags = FpEntry.FlagActive, Pos = pos, Scale = Vector3.one },
            };
            var steadyFrame = MakeFrame(new Color(0.50f, 0.30f, 0.05f, 0.30f), null, 10f, 15f);
            var hiFrame = MakeFrame(new Color(0.50f, 0.30f, 0.05f, 0.45f), null, 10f, 15f);
            var loFrame = MakeFrame(new Color(0.50f, 0.30f, 0.05f, 0.15f), null, 10f, 15f);

            int rev = 1;
            for (int i = 0; i < FireRuntime.MeasuredSettleSamples; i++)
            {
                var f = (i & 1) == 0 ? hiFrame : loFrame;
                rt.StepDetection("/map/klyt/klyt05/", "/map/klyt/klyt05/", true, f, _ => "klyt05-fp0", rev++, assumeMaster: true, fpEntries: entries);
            }
            Assert.That(rt.TryGetMeasuredSize(0, out var mFlicker, out int samples), Is.True);
            Assert.That(samples, Is.EqualTo(FireRuntime.MeasuredSettleSamples));
            Assert.That(mFlicker.Look.Flicker, Is.GreaterThan(0.35f), "oscillating Classic alpha produces measurable flicker");

            // Reset room and verify steady fire has ~0 flicker.
            rt.StepDetection("/map/klyt/klyt03/", "/map/klyt/klyt03/", true, steadyFrame, _ => "klyt03-fp0", rev++, assumeMaster: true, fpEntries: entries);
            for (int i = 1; i < FireRuntime.MeasuredSettleSamples; i++)
                rt.StepDetection("/map/klyt/klyt03/", "/map/klyt/klyt03/", true, steadyFrame, _ => "klyt03-fp0", rev++, assumeMaster: true, fpEntries: entries);
            Assert.That(rt.TryGetMeasuredSize(0, out var mSteady, out _), Is.True);
            Assert.That(mSteady.Look.Flicker, Is.LessThan(0.01f), "constant Classic alpha produces ~0 flicker");
        }
        finally
        {
            FireDetector.LegacyDetection = savedLegacy;
            FireLook.Override = savedOverride;
            rt?.DisposeForTest();
            Object.DestroyImmediate(go);
            Object.DestroyImmediate(camGo);
            EffectReplacements.Reset();
        }
    }

    [Test]
    public void FireStrengthRuleScalesIntensityAlphaSmokeEmbersAndLightFromClassicDraws()
    {
        var entry = new FpEntry { EntryIndex = 1, ProgIndex = 0, StateFlags = FpEntry.FlagActive, Pos = Vector3.zero, Scale = Vector3.one };
        var brazierRule = new FireRule("klyt05", 0, FireType.TempleBrazier, expectedCount: 8);
        var candleRule = new FireRule("bsyt04", 0, FireType.Candle, expectedCount: 5);

        // Same archetype (TempleBrazier), faint smoky Classic fire vs strong bright Classic fire:
        // strength must follow measured Classic values, never hand-set archetype strength.
        var faintMeasured = new FireMeasuredSize
        {
            Radius = 5f, Height = 15f, OffsetY = 0f, RawHoriz = 16f, RawSpanY = 23f,
            HasLook = true,
            Look = new FireLookMetrics
            {
                MeanLum = 0.17f, PeakLum = 0.42f, Opacity = 0.29f,
                ColorR = 1.0f, ColorG = 0.48f, ColorB = 0.25f,
                Warmth = 0.75f, SmokeShare = 0.0f, Flicker = 0.08f, Aspect = 1.44f, FlameQuads = 64,
            },
        };
        var strongMeasured = new FireMeasuredSize
        {
            Radius = 5f, Height = 15f, OffsetY = 0f, RawHoriz = 16f, RawSpanY = 23f,
            HasLook = true,
            Look = new FireLookMetrics
            {
                MeanLum = 0.55f, PeakLum = 0.95f, Opacity = 0.80f,
                ColorR = 1.0f, ColorG = 0.75f, ColorB = 0.15f,
                Warmth = 0.85f, SmokeShare = 0.0f, Flicker = 0.14f, Aspect = 1.44f, FlameQuads = 24,
            },
        };

        var faintSrc = FireCatalogue.BuildSource(in entry, in brazierRule, "test-faint", in faintMeasured, hasMeasured: true);
        var strongSrc = FireCatalogue.BuildSource(in entry, in brazierRule, "test-strong", in strongMeasured, hasMeasured: true);

        Assert.That(faintSrc.HasLookStyle, Is.True);
        Assert.That(strongSrc.HasLookStyle, Is.True);
        Assert.That(faintSrc.Intensity, Is.LessThan(strongSrc.Intensity * 0.65f));
        Assert.That(faintSrc.Alpha, Is.LessThan(strongSrc.Alpha * 0.65f));
        Assert.That(faintSrc.TempScale, Is.LessThan(strongSrc.TempScale * 0.75f));
        Assert.That(faintSrc.LightPower, Is.LessThan(strongSrc.LightPower * 0.65f));
        Assert.That(faintSrc.EmberCount, Is.LessThan(strongSrc.EmberCount));
        // lane B136: no smoke is guessed from a fire being faint (the game drew none for bjyt08 or nagi06); B131's
        // faint-wisp guess stays only behind --fire-rule=b131, for the census's before columns
        Assert.That(faintSrc.SmokeShare, Is.EqualTo(0f), "a faint fire with no smoke draws gets no smoke");
        var b131Faint = new FireSource();
        FireCatalogue.ApplyStrengthRule(ref b131Faint, in faintMeasured.Look, FireCatalogue.RecipeOf(FireType.TempleBrazier),
            measuredHue: false, b131: true);
        Assert.That(b131Faint.SmokeShare, Is.GreaterThan(0.05f), "B131's rule kept for the before census");
        Assert.That(strongSrc.SmokeShare, Is.EqualTo(0f), "strong bright brazier emits zero smoke");
        var smokyMeasured = faintMeasured;
        smokyMeasured.Look.SmokeShare = 0.35f;
        var smokySrc = FireCatalogue.BuildSource(in entry, in brazierRule, "test-smoky", in smokyMeasured, hasMeasured: true);
        Assert.That(smokySrc.SmokeShare, Is.EqualTo(0.35f).Within(0.001f), "smoke from the fire's own smoke draws");

        // Remastered measurement matches the ordering: faint fire stays faint & warm orange, strong fire stays bright.
        var rmFaint = FireReplacement.MeasureRemasteredFire(in faintSrc);
        var rmStrong = FireReplacement.MeasureRemasteredFire(in strongSrc);
        Assert.That(rmFaint.MeanLum, Is.LessThan(0.25f));
        Assert.That(rmFaint.PeakLum, Is.LessThan(0.50f));
        Assert.That(rmFaint.Warmth, Is.GreaterThan(0.80f));
        Assert.That(rmStrong.MeanLum, Is.GreaterThan(rmFaint.MeanLum * 2.0f));
        Assert.That(rmStrong.PeakLum, Is.GreaterThan(0.85f));

        // Style-only recipe check: Candle emits 0 embers even at high measured brightness, while flame strength still tracks Classic.
        var candleSrc = FireCatalogue.BuildSource(in entry, in candleRule, "test-candle", in strongMeasured, hasMeasured: true);
        Assert.That(candleSrc.EmberCount, Is.EqualTo(0));
        Assert.That(candleSrc.Intensity, Is.EqualTo(strongSrc.Intensity).Within(0.001f), "strength comes from Classic draws, not FireType");

        // Mesh emission check: smoky fire emits Pass 2 smoke mesh quads; clean fire emits 0 smoke quads.
        var camGo = new GameObject("fire-strength-cam");
        var cam = camGo.AddComponent<Camera>();
        camGo.transform.position = new Vector3(0f, 5f, -20f);
        var fire = new FireReplacement();
        try
        {
            fire.BuildForTest(smokySrc, cam, 1f / 60f, gamma: true);
            Assert.That(fire.SmokeVertices, Is.GreaterThan(0), "smoky fire emits Pass 2 smoke mesh");
            Assert.That(fire.SmokeIndices, Is.GreaterThan(0));
            int faintVerts = fire.Vertices;

            fire.BuildForTest(strongSrc, cam, 1f / 60f, gamma: true);
            Assert.That(fire.SmokeVertices, Is.EqualTo(0), "clean strong fire emits 0 smoke vertices");
            Assert.That(fire.Vertices, Is.GreaterThan(faintVerts), "strong fire emits more flame layers & embers");
        }
        finally
        {
            fire.Dispose();
            Object.DestroyImmediate(camGo);
        }
    }

    [Test]
    public void FireCatalogueDropsBsyt05RingAndExcludesTriagedNonFirePrograms()
    {
        // bsyt05 p0 foreground braziers remain catalogued; p1/p2/p3 room-wide 184u sconce ring is dropped.
        Assert.That(FireCatalogue.TryMatch("bsyt05", 0, out var bsyt05P0), Is.True);
        Assert.That(bsyt05P0.Type, Is.EqualTo(FireType.TempleBrazier));
        Assert.That(bsyt05P0.HideOnly, Is.False);
        Assert.That(FireCatalogue.TryMatch("bsyt05", 1, out _), Is.False);
        Assert.That(FireCatalogue.TryMatch("bsyt05", 2, out _), Is.False);
        Assert.That(FireCatalogue.TryMatch("bsyt05", 3, out _), Is.False);

        // Triaged non-fire / non-orange / cutscene / puzzle programs remain excluded.
        Assert.That(FireCatalogue.TryMatch("sins06", 0, out _), Is.False);
        Assert.That(FireCatalogue.TryMatch("sins06", 8, out _), Is.False);
        Assert.That(FireCatalogue.TryMatch("bika04", 13, out _), Is.False);
        Assert.That(FireCatalogue.TryMatch("klyt09", 2, out _), Is.False);
        // klyt10 p12/p13/p14 (doorway) and p15/p16 (massive fire pit) are catalogued as FireWall; p28 remains excluded.
        Assert.That(FireCatalogue.TryMatch("klyt10", 12, out var klyt10P12), Is.True);
        Assert.That(klyt10P12.Type, Is.EqualTo(FireType.FireWall));
        Assert.That(klyt10P12.HideOnly, Is.False);
        Assert.That(FireCatalogue.TryMatch("klyt10", 13, out var klyt10P13), Is.True);
        Assert.That(klyt10P13.Type, Is.EqualTo(FireType.FireWall));
        Assert.That(klyt10P13.HideOnly, Is.True);
        Assert.That(FireCatalogue.TryMatch("klyt10", 14, out var klyt10P14), Is.True);
        Assert.That(klyt10P14.Type, Is.EqualTo(FireType.FireWall));
        Assert.That(klyt10P14.HideOnly, Is.True);
        Assert.That(FireCatalogue.TryMatch("klyt10", 15, out var klyt10P15), Is.True);
        Assert.That(klyt10P15.Type, Is.EqualTo(FireType.FireWall));
        Assert.That(klyt10P15.HideOnly, Is.False);
        Assert.That(FireCatalogue.TryMatch("klyt10", 16, out var klyt10P16), Is.True);
        Assert.That(klyt10P16.Type, Is.EqualTo(FireType.FireWall));
        Assert.That(klyt10P16.HideOnly, Is.True);
        Assert.That(FireCatalogue.TryMatch("klyt10", 28, out _), Is.False);
    }

    [Test]
    public void CampfireLookSettlesThenStaysLockedForTheVisit()
    {
        // Review (B131): the hero campfire's strength came from the latest single capture, so its intensity, alpha and
        // ember count stepped with every capture's particle count. It now settles like a catalogued fire and locks.
        var fire = new FireReplacement();
        try
        {
            var bright = new FireLookMetrics { MeanLum = 0.60f, PeakLum = 0.95f, Opacity = 0.70f, Warmth = 0.8f, Flicker = 0.1f, FlameQuads = 20 };
            var faint = new FireLookMetrics { MeanLum = 0.10f, PeakLum = 0.25f, Opacity = 0.15f, Warmth = 0.8f, Flicker = 0.1f, FlameQuads = 20 };
            for (int i = 0; i < FireRuntime.MeasuredSettleSamples; i++)
                Assert.That(fire.ObserveCampfireLook((i % 3) == 2 ? faint : bright), Is.True);
            Assert.That(fire.TryGetCampfireLook(out var settled), Is.True);
            Assert.That(settled.MeanLum, Is.EqualTo(0.60f).Within(1e-4f), "median ignores the odd faint capture");

            Assert.That(fire.ObserveCampfireLook(faint), Is.False, "settled look is not re-measured");
            Assert.That(fire.TryGetCampfireLook(out var after), Is.True);
            Assert.That(after.MeanLum, Is.EqualTo(settled.MeanLum));

            fire.ResetAnchors();
            Assert.That(fire.TryGetCampfireLook(out _), Is.False, "a room change measures again");
            Assert.That(fire.ObserveCampfireLook(faint), Is.True);
        }
        finally
        {
            fire.Dispose();
        }
    }
}
