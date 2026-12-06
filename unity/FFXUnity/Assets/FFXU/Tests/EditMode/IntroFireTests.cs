// FFXU (lane B59, intro-fire): EditMode tests for the opening black overlay, credits pass, smoothed texture animations, and fire features.
using System.Collections.Generic;
using System.IO;
using System.Text;
using FFXU.Runtime;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Effects.Remaster;
using FFXU.Runtime.Looks.Fire;
using FFXU.Tests;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

public sealed class IntroFireTests
{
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

    private static void AddSyntheticPyreflyQuad(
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
}
