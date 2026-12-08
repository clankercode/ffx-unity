// FFXU (lane B164, water-edges): EditMode tests for 2D UI prerender overlays (S.S. Winno / S.S. Liki travel maps),
// LayerStates binary decoding, ClassicMaterials.LayerPass overlay state, and borderless route-map place-name labels.
using System;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Tests
{
    public sealed class MapLayersTests
    {
        [Test]
        public void UiPrerenderOverlayDrawRuleFollowsPhyreScenePass()
        {
            // Normal 2D painted rooms (uiOverlay=false) obey snapshot.Drawn
            Assert.That(MapLayers.ShouldDrawLayers(loaded: true, uiOverlay: false, drawn: true, uiPrerenderDrawn: false), Is.True);
            Assert.That(MapLayers.ShouldDrawLayers(loaded: true, uiOverlay: false, drawn: false, uiPrerenderDrawn: true), Is.False);

            // UI prerender overlay maps (swin02/slik00: PhyreScene +0x93d=1 -> snapshot.Drawn=false) draw when loaded
            // and DrawUIPrerenderScene is active
            Assert.That(MapLayers.ShouldDrawLayers(loaded: true, uiOverlay: true, drawn: false, uiPrerenderDrawn: true), Is.True);
            Assert.That(MapLayers.ShouldDrawLayers(loaded: true, uiOverlay: true, drawn: false, uiPrerenderDrawn: false), Is.False);
            Assert.That(MapLayers.ShouldDrawLayers(loaded: false, uiOverlay: true, drawn: false, uiPrerenderDrawn: true), Is.False);

            // UI prerender window is unsqueezed orthographic (no squeeze, pan or shift)
            var w16 = MapLayers.LayerWindowUiOverlay(16f / 9f);
            Assert.That(w16, Is.EqualTo(new Vector4(0f, 1f, 0f, 0f)));
            var w21 = MapLayers.LayerWindowUiOverlay(21f / 9f);
            Assert.That(w21, Is.EqualTo(new Vector4(0f, 1f, 0f, 0f)));
            var wPort = MapLayers.LayerWindowUiOverlay(0.5f);
            Assert.That(wPort.y, Is.LessThan(1f), "portrait Vert- still shrinks vertical clip scale");
        }

        [Test]
        public void LayerStatesParsesBinaryBufferAndChecksUiSuppression()
        {
            var buf = new byte[16 + 2 * 24];
            buf[0] = (byte)'L'; buf[1] = (byte)'Y'; buf[2] = (byte)'R'; buf[3] = (byte)'S';
            BitConverter.TryWriteBytes(buf.AsSpan(4, 4), 114u);
            BitConverter.TryWriteBytes(buf.AsSpan(8, 4), LayerStates.FlagUiActive | LayerStates.FlagUiSuppressed);
            BitConverter.TryWriteBytes(buf.AsSpan(12, 4), 2u);

            // Entry 0: scene 0, id 0, identity transform, alpha 0.5
            BitConverter.TryWriteBytes(buf.AsSpan(16, 2), (short)0);
            BitConverter.TryWriteBytes(buf.AsSpan(18, 2), (short)0);
            BitConverter.TryWriteBytes(buf.AsSpan(20, 4), 1f);
            BitConverter.TryWriteBytes(buf.AsSpan(24, 4), 1f);
            BitConverter.TryWriteBytes(buf.AsSpan(28, 4), 0f);
            BitConverter.TryWriteBytes(buf.AsSpan(32, 4), 0f);
            BitConverter.TryWriteBytes(buf.AsSpan(36, 4), 0.5f);

            // Entry 1: scene 0, id 2, boat offset (-18, -10), alpha 1.0
            BitConverter.TryWriteBytes(buf.AsSpan(40, 2), (short)0);
            BitConverter.TryWriteBytes(buf.AsSpan(42, 2), (short)2);
            BitConverter.TryWriteBytes(buf.AsSpan(44, 4), 1f);
            BitConverter.TryWriteBytes(buf.AsSpan(48, 4), 1f);
            BitConverter.TryWriteBytes(buf.AsSpan(52, 4), -18f);
            BitConverter.TryWriteBytes(buf.AsSpan(56, 4), -10f);
            BitConverter.TryWriteBytes(buf.AsSpan(60, 4), 1f);

            var states = new LayerStates();
            Assert.That(states.Parse(buf), Is.True);
            Assert.That(states.Update, Is.EqualTo(114u));
            Assert.That(states.UiDrawn(battle: false), Is.False, "suppressed outside battle when +0x1195 is set");
            Assert.That(states.UiDrawn(battle: true), Is.True, "allowed in battle even when +0x1195 is set");
            Assert.That(states.TryGet(0, 0, out var l0), Is.True);
            Assert.That(l0.Alpha, Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(states.TryGet(0, 2, out var l2), Is.True);
            Assert.That(l2.Tx, Is.EqualTo(-18f).Within(1e-5f));
            Assert.That(l2.Ty, Is.EqualTo(-10f).Within(1e-5f));
            Assert.That(states.TryGet(0, 99, out _), Is.False);
            Assert.That(states.Parse(buf.AsSpan(0, 8)), Is.False, "truncated header rejected");
        }

        [Test]
        public void LayerPassConfiguresUiPrerenderWithoutAtcOrDepthClipping()
        {
            var shader = Resources.Load<Shader>("ClassicLayer");
            Assert.That(shader, Is.Not.Null);
            var m = new Material(shader);
            try
            {
                m.SetFloat("_ZWrite", 1f);
                ClassicMaterials.LayerPass(m, atc: true, queue: 2501, uiOverlay: false);
                Assert.That(m.GetFloat("_AlphaThreshold"), Is.EqualTo(0.5f));
                Assert.That(m.GetFloat("_ZTest"), Is.EqualTo((float)CompareFunction.LessEqual));
                Assert.That(m.GetFloat("_LayerOverlay"), Is.EqualTo(0f));
                Assert.That(m.renderQueue, Is.EqualTo(2501));

                ClassicMaterials.LayerPass(m, atc: false, queue: 3900, uiOverlay: true);
                Assert.That(m.GetFloat("_AlphaThreshold"), Is.EqualTo(0f), "UI prerender uses preTransparent, never ATC");
                Assert.That(m.GetFloat("_ZTest"), Is.EqualTo((float)CompareFunction.Always), "UI prerender draws over 3D world");
                Assert.That(m.GetFloat("_ZWrite"), Is.EqualTo(0f));
                Assert.That(m.GetFloat("_LayerOverlay"), Is.EqualTo(1f), "avoids near-plane clipping at z=0.01..0.05");
                Assert.That(m.renderQueue, Is.EqualTo(3900));
            }
            finally { UnityEngine.Object.DestroyImmediate(m); }
        }

        [Test]
        public void TravelMapPlaceNamesAreBorderlessAndAlignedToPaintingRect()
        {
            // swin02 travel map: Window 1 ("Kilika Port", X=150, Y=165, Anchor=0, Kind=1)
            var labelFrame = new MessageWindowFrame { Known = true, Kind = 1, Anchor = 0, State = 2 };
            Assert.That(MessageView.IsBorderlessLabel(battle: false, window: 1, labelFrame, optionCount: 0), Is.True);
            Assert.That(MessageView.IsBorderlessLabel(battle: false, window: 2, labelFrame, optionCount: 0), Is.True);

            // Cutscene subtitle (Window 0, Anchor=4 center, Kind=1): keeps subtitle panel
            var subtitleFrame = new MessageWindowFrame { Known = true, Kind = 1, Anchor = 4, State = 2 };
            Assert.That(MessageView.IsBorderlessLabel(battle: false, window: 0, subtitleFrame, optionCount: 0), Is.False);

            // Normal boxed dialogue (Kind=0) or choice window (options > 0) or battle: keeps panel
            var boxedFrame = new MessageWindowFrame { Known = true, Kind = 0, Anchor = 0, State = 2 };
            Assert.That(MessageView.IsBorderlessLabel(battle: false, window: 1, boxedFrame, optionCount: 0), Is.False);
            Assert.That(MessageView.IsBorderlessLabel(battle: false, window: 1, labelFrame, optionCount: 2), Is.False);
            Assert.That(MessageView.IsBorderlessLabel(battle: true, window: 1, labelFrame, optionCount: 0), Is.False);

            // At 16:9 (1280x720), top-left anchor maps (150, 165) linearly into 1280x720
            var pos16 = MessageView.AnchorBorderless(new Vector2(1280, 720), new Vector2(120, 32), 150, 165, 0, 16f / 9f);
            Assert.That(pos16.x, Is.EqualTo(150f / 512f * 1280f).Within(1e-2f));
            Assert.That(pos16.y, Is.EqualTo(165f / 448f * 720f).Within(1e-2f));

            // At 21:9 (1680x720), the 16:9 route map is centered with left margin 200 px and width 1280 px
            float aspect21 = 1680f / 720f;
            var pos21 = MessageView.AnchorBorderless(new Vector2(1680, 720), new Vector2(120, 32), 150, 165, 0, aspect21);
            Assert.That(pos21.x, Is.EqualTo(200f + 150f / 512f * 1280f).Within(1e-1f));
            Assert.That(pos21.y, Is.EqualTo(pos16.y).Within(1e-2f));
        }
    }
}
