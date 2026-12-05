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

    [Test]
    public void OpeningPyrefliesRegisterUnderPyrefliesSettingAndFeedLandedPyreSmoke()
    {
        EffectReplacements.Reset();
        var camGo = new GameObject("pyre test cam");
        var cam = camGo.AddComponent<Camera>();
        cam.transform.position = new Vector3(0f, 10f, -60f);
        cam.transform.LookAt(new Vector3(50f, 15f, 10f));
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

            // Turning back on feeds bursts into landed PyreSmoke with zero steady-state allocations.
            EffectReplacements.SetEnabled(RemasterRuntime.PyrefliesSetting, true);
            var ctx = new EffectContext(1f / 60f, 0.0, null, cam, true, null, Matrix4x4.Translate(new Vector3(50f, 15f, 10f)));
            opening.OnStart(OpeningPyreflies.Keys[0], ctx);
            if (PyreSmoke.Available)
            {
                Assert.That(smoke.Started, Is.GreaterThanOrEqualTo(1), "seeded initial burst into landed PyreSmoke");
                Assert.That(smoke.Showing, Is.GreaterThanOrEqualTo(1));
            }
            Allocations.None("opening pyreflies steady-state tick", () =>
            {
                for (int i = 0; i < 32; i++) opening.Tick(OpeningPyreflies.Keys[0], ctx);
            });
        }
        finally
        {
            EffectReplacements.Reset();
            Object.DestroyImmediate(camGo);
        }
    }
}
