// FFXU (lane B59, intro-fire): EditMode tests for the opening black overlay, credits pass, and fire features.
using FFXU.Runtime.Effects;
using FFXU.Runtime.Looks.Fire;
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
}
