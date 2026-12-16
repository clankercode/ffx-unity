// FFXU (lane B164, water-edges): EditMode tests for 2D UI prerender overlays (S.S. Winno / S.S. Liki travel maps),
// LayerStates binary decoding, ClassicMaterials.LayerPass overlay state, and borderless route-map place-name labels.
using System;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.Rooms3D;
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

        // lane B437 (npc-over-2d): genk06's two scene cameras (Moonflow south wharf, map 235) as the game data has them
        private const string Genk06Cameras = @"{
          ""level"": ""/map/genk/genk06/"", ""key"": ""genk06"",
          ""events"": [{""name"": ""genk0600"", ""map"": 235, ""mapFile"": ""m/mapout.vpa"", ""script"": null}],
          ""mapFiles"": {""m/mapout.vpa"": {""cameras"": [
            {""scene"": 0, ""layers"": 6, ""eye"": [9.075946, -2.064932, 19.5166], ""target"": [15.833284, -2.645601, 12.168052],
             ""up"": [-0.039304, -0.998313, 0.042743], ""fov"": 45.00002, ""yOffset"": 0},
            {""scene"": 1, ""layers"": 4, ""eye"": [15.467811, -3.900084, 6.959568], ""target"": [24.673844, -2.599809, 3.277419],
             ""up"": [0.120729, -0.991510, -0.048288], ""fov"": 35.00002, ""yOffset"": 0}
          ], ""walkMeshes"": []}}}";

        [Test]
        public void ALayerIsDrawnAtTenTimesItsZ()
        {
            // the layer shader puts every texel of a layer at view depth 10 z (inside the far plane), the depth of the
            // planes a rebuilt room unprojects; an actor is hidden by a layer exactly when the actor is farther than 10 z
            foreach (float z in new[] { 9.75f, 12f, 19.34f, 280f, 580f })
                Assert.That(RoomGeometry.DepthOf(z, 1e6f), Is.EqualTo(10f * z).Within(1e-3f), $"z {z}");
            Assert.That(RoomGeometry.DepthOf(580f, 4000f), Is.EqualTo(4000f), "the far plane caps it");

            string hlsl = System.IO.File.ReadAllText(System.IO.Path.Combine(Application.dataPath, "FFXU/Runtime/Shaders/ClassicSurface.hlsl"));
            Assert.That(hlsl, Does.Contain("float4(0,0,-min(10*i.p.z,_ffx_layer_far),1)"),
                "the layer pass's clip depth is the projection of view depth 10 z");

            // that clip depth orders a layer against a 3D point the way their view depths do
            var proj = Matrix4x4.Perspective(45f, 16f / 9f, 1f, 5000f);
            float Ndc(float viewDepth) { var c = proj * new Vector4(0, 0, -viewDepth, 1); return c.z / c.w; }
            Assert.That(Ndc(RoomGeometry.DepthOf(280f, 4950f)), Is.GreaterThan(Ndc(285f)), "a backdrop at z 280 is behind an actor at 285");
            Assert.That(Ndc(RoomGeometry.DepthOf(12f, 4950f)), Is.LessThan(Ndc(154f)), "a cut-out at z 12 is in front of an actor at 154");
        }

        [Test]
        public void Genk06TheStallsBackdropIsBehindTheNpcAndOnlyTheCloseUpsCutOutHidesHim()
        {
            // the owner's report (build 201): n057 at the stall stands in front of the painted counter. That is the game's
            // own depth: scene 0 paints the counter into layer 1 (z 280, depth 2800); its cut-outs (z 19.34, 21, 22)
            // are elsewhere. Scene 1, the close-up, has the counter and pole as cut-outs at z 12 (depth 120)
            var data = RoomGameData.Parse(Genk06Cameras, 235)!;
            Assert.That(data.Cameras.Count, Is.EqualTo(2));
            var wide = RoomProjector.For(data.Cameras[0], squeezed: true, mapPan: 0f);
            var close = RoomProjector.For(data.Cameras[1], squeezed: true, mapPan: 0f);
            var npc = RoomGameData.Field(282.4f, -6f, -17.4f); // n057's feet on the walk mesh

            var feet0 = wide.Project(npc, out float d0);
            Assert.That(d0, Is.EqualTo(284.85f).Within(0.5f));
            Assert.That(feet0.y, Is.EqualTo(303.1f).Within(1f), "on screen, at the counter's foot");
            Assert.That(RoomGeometry.DepthOf(280f, 1e6f), Is.GreaterThan(d0), "scene 0: in front of the backdrop");
            foreach (float cut in new[] { 19.34f, 21f, 22f })
                Assert.That(RoomGeometry.DepthOf(cut, 1e6f), Is.LessThan(d0), $"scene 0's cut-out at z {cut} is nearer");

            close.Project(npc, out float d1);
            Assert.That(d1, Is.EqualTo(153.91f).Within(0.5f));
            Assert.That(RoomGeometry.DepthOf(12f, 1e6f), Is.LessThan(d1), "scene 1: behind the counter's cut-out");

            // the close-up's counter (a pixel of its z 12 cut-out) is in the world in front of n057 seen from scene 0 too:
            // what option B (that cut-out as an invisible depth card in scene 0, Remastered) would rely on
            var counter = close.Unproject(370f, 330f, RoomGeometry.DepthOf(12f, 1e6f));
            var seen = wide.Project(counter, out float dc);
            Assert.That(dc, Is.EqualTo(247.7f).Within(1f));
            Assert.That(dc, Is.LessThan(d0));
            Assert.That(seen.y, Is.EqualTo(296.8f).Within(1.5f));
            Assert.That(Mathf.Abs(seen.x - feet0.x), Is.LessThan(12f), "and on the same pixels");
        }

        [Test]
        public void LayersDrawFarFirstAfterTheOpaqueWorld()
        {
            // genk06 scene 0: z 580, 280, 300, 210, 19.34, 22 (ids 0..5); a tie keeps the lower id first
            float[] z = { 580f, 280f, 300f, 210f, 19.34f, 22f, 280f };
            var ids = new System.Collections.Generic.List<int> { 6, 5, 4, 3, 2, 1, 0 };
            ids.Sort((a, b) => MapLayers.FarFirst(z[a], a, z[b], b));
            Assert.That(ids, Is.EqualTo(new[] { 0, 2, 1, 6, 3, 5, 4 }));

            // the game draws the 2D pass before the 3D world (snapshot Layers.BeforeWorld) and depth sorts the rest; FFXU
            // queues the layers after the opaque map and the rebuilt room, before every blended effect, with depth tested
            // (LessEqual) and written, so who hides whom is the depth's alone. 48 layers is the census's most (hiku21)
            for (int i = 0; i < 48; i++)
            {
                int q = MapLayers.LayerQueue(i, uiOverlay: false);
                Assert.That(q, Is.EqualTo(2501 + i));
                Assert.That(q, Is.GreaterThan(2000).And.GreaterThan(ClassicMaterials.FarOpaqueQueue));
                Assert.That(q, Is.GreaterThan(RebuiltRoom.FloorQueue).And.GreaterThan(RebuiltRoom.PlaneQueue + 47));
                Assert.That(q, Is.LessThan(ClassicMaterials.RenderQueue(100_000_000L, layer: false, post: false, blend: true)),
                    "before the far blended effects");
                Assert.That(q, Is.LessThan(ClassicMaterials.RenderQueue(0, layer: false, post: false, blend: true)));
                Assert.That(MapLayers.LayerQueue(i, uiOverlay: true), Is.EqualTo(3900 + i));
            }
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
        public void LayerPassPutsTheVariantsDepthWriteBackAfterAnOverlay()
        {
            // lane B214: the overlay pass turned ZWrite off on the shared material and nothing turned it back, so a
            // layer later drawn in the map's own pass neither wrote depth nor cut at alpha 0.5
            var shader = Resources.Load<Shader>("ClassicLayer");
            Assert.That(shader, Is.Not.Null);
            var writes = new Material(shader);
            var maskDepth = new Material(shader);
            var bare = new Material(shader);
            try
            {
                ClassicMaterials.LayerVariant(writes, additive: false, maskDepth: false);
                ClassicMaterials.LayerVariant(maskDepth, additive: true, maskDepth: true);
                Assert.That(writes.GetTag(ClassicMaterials.LayerDepthWriteTag, false, ""), Is.EqualTo("1"));
                Assert.That(maskDepth.GetTag(ClassicMaterials.LayerDepthWriteTag, false, ""), Is.EqualTo("0"));
                Assert.That(maskDepth.GetFloat("_DstBlend"), Is.EqualTo((float)BlendMode.One), "ADDITIVE_BLENDING blends added");

                ClassicMaterials.LayerPass(writes, atc: false, queue: 3900, uiOverlay: true);
                ClassicMaterials.LayerPass(maskDepth, atc: false, queue: 3901, uiOverlay: true);
                Assert.That(writes.GetFloat("_ZWrite"), Is.EqualTo(0f));
                Assert.That(maskDepth.GetFloat("_ZWrite"), Is.EqualTo(0f));

                ClassicMaterials.LayerPass(writes, atc: true, queue: 2501, uiOverlay: false);
                Assert.That(writes.GetFloat("_ZWrite"), Is.EqualTo(1f), "the variant's depth write is back");
                Assert.That(writes.GetFloat("_AlphaThreshold"), Is.EqualTo(0.5f), "and the layer that writes depth cuts");
                Assert.That(writes.GetFloat("_ZTest"), Is.EqualTo((float)CompareFunction.LessEqual));
                Assert.That(writes.GetFloat("_LayerOverlay"), Is.EqualTo(0f));

                ClassicMaterials.LayerPass(maskDepth, atc: true, queue: 2502, uiOverlay: false);
                Assert.That(maskDepth.GetFloat("_ZWrite"), Is.EqualTo(0f), "MASK_DEPTH stays off");
                Assert.That(maskDepth.GetFloat("_AlphaThreshold"), Is.EqualTo(0f), "a layer that writes no depth never cuts");

                // a material that never was a variant keeps the depth write it has (nothing noted to put back)
                ClassicMaterials.LayerPass(bare, atc: false, queue: 3902, uiOverlay: true);
                ClassicMaterials.LayerPass(bare, atc: true, queue: 2503, uiOverlay: false);
                Assert.That(bare.GetFloat("_ZWrite"), Is.EqualTo(0f));
                Assert.That(bare.GetFloat("_AlphaThreshold"), Is.EqualTo(0f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(writes);
                UnityEngine.Object.DestroyImmediate(maskDepth);
                UnityEngine.Object.DestroyImmediate(bare);
            }
        }

        [Test]
        public void UiPrerenderOverlayLayersStayUndrawnWithoutTheStates()
        {
            // lane B214 (B164's review): without the states the game's DrawUIPrerenderScene is not known: not drawn
            Assert.That(MapLayers.UiPrerenderDrawn(hasStates: false, uiActive: true, uiSuppressed: false, battle: false), Is.False);
            // with them, the game's pass
            Assert.That(MapLayers.UiPrerenderDrawn(hasStates: true, uiActive: true, uiSuppressed: false, battle: false), Is.True);
            Assert.That(MapLayers.UiPrerenderDrawn(hasStates: true, uiActive: false, uiSuppressed: false, battle: false), Is.False);
            Assert.That(MapLayers.UiPrerenderDrawn(hasStates: true, uiActive: true, uiSuppressed: true, battle: false), Is.False, "suppressed outside battle");
            Assert.That(MapLayers.UiPrerenderDrawn(hasStates: true, uiActive: true, uiSuppressed: true, battle: true), Is.True, "allowed in battle");

            // and the draw rule of the room follows
            Assert.That(MapLayers.ShouldDrawLayers(loaded: true, uiOverlay: true, drawn: false,
                uiPrerenderDrawn: MapLayers.UiPrerenderDrawn(false, true, false, false)), Is.False);
            Assert.That(MapLayers.ShouldDrawLayers(loaded: true, uiOverlay: true, drawn: false,
                uiPrerenderDrawn: MapLayers.UiPrerenderDrawn(true, true, false, false)), Is.True);
        }

        [Test]
        public void LayerStatesReadTheChangeCounterThePlugInEndsItsBufferWith()
        {
            // lane B214: the B164 buffer, the B214 one (the counter appended) and the counter alone (no layers loaded)
            var body = new byte[16 + 24];
            body[0] = (byte)'L'; body[1] = (byte)'Y'; body[2] = (byte)'R'; body[3] = (byte)'S';
            BitConverter.TryWriteBytes(body.AsSpan(4, 4), 77u);
            BitConverter.TryWriteBytes(body.AsSpan(8, 4), LayerStates.FlagUiActive);
            BitConverter.TryWriteBytes(body.AsSpan(12, 4), 1u);
            BitConverter.TryWriteBytes(body.AsSpan(16, 2), (short)3);
            BitConverter.TryWriteBytes(body.AsSpan(18, 2), (short)5);
            BitConverter.TryWriteBytes(body.AsSpan(36, 4), 0.25f);

            var states = new LayerStates();
            Assert.That(states.Parse(body), Is.True, "a plug-in before B214 writes no counter");
            Assert.That(states.HasVersion, Is.False);
            Assert.That(states.Update, Is.EqualTo(77u));
            Assert.That(states.TryGet(3, 5, out var l), Is.True);
            Assert.That(l.Alpha, Is.EqualTo(0.25f));

            var withCounter = new byte[body.Length + 4];
            body.CopyTo(withCounter, 0);
            BitConverter.TryWriteBytes(withCounter.AsSpan(body.Length, 4), 1234u);
            states.Parse(body);
            Assert.That(states.Parse(withCounter), Is.True);
            Assert.That(states.HasVersion, Is.True);
            Assert.That(states.Version, Is.EqualTo(1234u));
            Assert.That(states.Update, Is.EqualTo(77u));
            Assert.That(states.UiDrawn(battle: false), Is.True);
            Assert.That(states.Entries.Count, Is.EqualTo(1), "the counter is no entry");
            Assert.That(states.TryGet(3, 5, out l), Is.True);
            Assert.That(l.Alpha, Is.EqualTo(0.25f).Within(1e-6f));

            var alone = new byte[4];
            BitConverter.TryWriteBytes(alone, 1235u);
            Assert.That(states.Parse(alone), Is.False, "no 2D layers were loaded at the update read");
            Assert.That(states.HasVersion, Is.True);
            Assert.That(states.Version, Is.EqualTo(1235u));
            Assert.That(states.Entries, Is.Empty);

            // malformed: no states, and no counter trusted
            Assert.That(states.Parse(withCounter.AsSpan(0, withCounter.Length - 1)), Is.False);
            Assert.That(states.HasVersion, Is.False);
            Assert.That(states.Parse(withCounter.AsSpan(0, 20)), Is.False);
            Assert.That(states.Parse(ReadOnlySpan<byte>.Empty), Is.False);
            Assert.That(states.HasVersion, Is.False);
        }

        /// <summary>
        /// One read as the plug-in writes it: "LYRS", update 10, no flags, one entry (scene 0, id 0, the identity
        /// transform, alpha 1/2), then LE32 the counter. The same bytes are checked where they are written
        /// (<c>native/ffx-unity-core/src/layer_state.rs</c>, <c>the_encoding_is_the_one_the_frontend_decodes</c>), so an
        /// encoding changed on one side alone fails a test.
        /// </summary>
        internal const string LayerStateBuffer =
            "4c5952530a0000000000000001000000" + "000000000000803f0000803f00000000000000000000003f" + "04030201";

        [Test]
        public void TheLayerStateBufferIsTheOneBothSidesShare()
        {
            var bytes = new byte[LayerStateBuffer.Length / 2];
            for (int i = 0; i < bytes.Length; i++) bytes[i] = Convert.ToByte(LayerStateBuffer.Substring(i * 2, 2), 16);
            Assert.That(bytes.Length, Is.EqualTo(16 + 24 + 4), "header, one entry, the counter");
            var states = new LayerStates();
            Assert.That(states.Parse(bytes), Is.True);
            Assert.That(states.Update, Is.EqualTo(10u));
            Assert.That(states.Flags, Is.EqualTo(0u));
            Assert.That(states.UiDrawn(battle: false), Is.False, "no flags: not drawn");
            Assert.That(states.HasVersion, Is.True);
            Assert.That(states.Version, Is.EqualTo(0x01020304u), "the counter, least significant byte first");
            Assert.That(states.Entries.Count, Is.EqualTo(1), "the counter is no entry");
            Assert.That(states.TryGet(scene: 0, id: 0, out var l), Is.True);
            Assert.That(l.Scene, Is.EqualTo(0));
            Assert.That(l.Id, Is.EqualTo(0));
            Assert.That(l.Sx, Is.EqualTo(1f));
            Assert.That(l.Sy, Is.EqualTo(1f));
            Assert.That(l.Tx, Is.EqualTo(0f));
            Assert.That(l.Ty, Is.EqualTo(0f));
            Assert.That(l.Alpha, Is.EqualTo(0.5f));
        }

        [Test]
        public void TheStatesAreHeldWhileThePlugInsCounterStandsStill()
        {
            // lane B214: held states that carry the counter are the game's until it moves
            Assert.That(MapLayers.StatesUnchanged(held: true, versioned: true, exported: true, now: 9, heldVersion: 9), Is.True);
            Assert.That(MapLayers.StatesUnchanged(held: true, versioned: true, exported: true, now: 10, heldVersion: 9), Is.False, "a change");
            // nothing held (none were loaded), no counter (a plug-in before B214), no answer: read again
            Assert.That(MapLayers.StatesUnchanged(held: false, versioned: true, exported: true, now: 9, heldVersion: 9), Is.False);
            Assert.That(MapLayers.StatesUnchanged(held: true, versioned: false, exported: true, now: 9, heldVersion: 0), Is.False);
            Assert.That(MapLayers.StatesUnchanged(held: true, versioned: true, exported: false, now: 0, heldVersion: 0), Is.False);
        }

        [Test]
        public void ALayersBlockIsSetOnlyForAStateItsRendererWasNotGiven()
        {
            // lane B214: the block was set on every visible layer every tick; now for a new state only
            var identity = new LayerRuntimeState(0, 1, 1f, 1f, 0f, 0f, 1f);
            var faded = new LayerRuntimeState(0, 1, 1f, 1f, 0f, 0f, 0.5f);
            Assert.That(MapLayers.BlockNeeded(blockApplied: false, has: false, appliedHas: false, default, default), Is.True, "the first block");
            Assert.That(MapLayers.BlockNeeded(blockApplied: true, has: false, appliedHas: false, default, default), Is.False);
            Assert.That(MapLayers.BlockNeeded(blockApplied: true, has: false, appliedHas: true, default, faded), Is.True, "the layer's state is gone");
            Assert.That(MapLayers.BlockNeeded(blockApplied: true, has: true, appliedHas: false, faded, default), Is.True, "the layer got one");
            Assert.That(MapLayers.BlockNeeded(blockApplied: true, has: true, appliedHas: true, faded, faded), Is.False, "the same");
            Assert.That(MapLayers.BlockNeeded(blockApplied: true, has: true, appliedHas: true, faded, identity), Is.True, "an alpha step");
            var moved = new LayerRuntimeState(0, 1, 2f, 2f, 0f, 0f, 0.5f);
            Assert.That(MapLayers.BlockNeeded(blockApplied: true, has: true, appliedHas: true, moved, faded), Is.True, "a transform");
            Assert.That(MapLayers.SameState(faded, faded), Is.True);
            Assert.That(MapLayers.SameState(faded, identity), Is.False);
        }

        [Test]
        public void ALayerBackOnGetsItsStatesLookedForThoughNothingWasReadThatTick()
        {
            // lane B214 review: a block was set only for a layer that draws, and only when the states were read that
            // tick. A layer hidden while its alpha, offset or scale moved (the game's show table, a closed UI prerender
            // gate) came back on with the block of before and kept it until its state moved again.
            Assert.That(MapLayers.BlockLookedFor(on: true, turnsOn: false, statesChanged: true, blockApplied: true), Is.True, "read this tick");
            Assert.That(MapLayers.BlockLookedFor(on: true, turnsOn: true, statesChanged: true, blockApplied: false), Is.True, "its first frame");
            Assert.That(MapLayers.BlockLookedFor(on: true, turnsOn: true, statesChanged: false, blockApplied: true), Is.True,
                "back on with nothing read: its state may have moved while it was off");
            Assert.That(MapLayers.BlockLookedFor(on: true, turnsOn: false, statesChanged: false, blockApplied: true), Is.False,
                "on and nothing read: the block it has is the game's");
            Assert.That(MapLayers.BlockLookedFor(on: false, turnsOn: false, statesChanged: true, blockApplied: true), Is.False, "off: nothing draws");
            // looked for, the block of before is replaced; a state that did not move leaves it alone
            var before = new LayerRuntimeState(0, 2, 1f, 1f, 0f, 0f, 1f);
            var moved = new LayerRuntimeState(0, 2, 6f, 6f, -900f, -780f, 0f);
            Assert.That(MapLayers.BlockNeeded(blockApplied: true, has: true, appliedHas: true, moved, before), Is.True, "the stale block goes");
            Assert.That(MapLayers.BlockNeeded(blockApplied: true, has: true, appliedHas: true, before, before), Is.False, "the same state: no write");
            Assert.That(MapLayers.BlockNeeded(blockApplied: true, has: false, appliedHas: true, default, before), Is.True, "its state is gone: the identity");
        }

        [Test]
        public void TheLayerWindowOfAFrameWithoutACameraIsTheSnapshots()
        {
            // lane B214 (task #67): a room's first frames have no game camera; the layer block carries the window
            Assert.That(MapLayers.WindowFrame(valid: false, squeezed: true, pan: 0.1f, shiftX: 0.02f, shiftY: -0.03f), Is.Null);
            float aspect = 1861f / 1024f;
            foreach (bool squeezed in new[] { false, true })
            {
                var frame = MapLayers.WindowFrame(valid: true, squeezed: squeezed, pan: 0.11f, shiftX: 0.02f, shiftY: -0.03f);
                Assert.That(frame, Is.Not.Null);
                var fromCamera = new GameStateView.CameraFrame(default, 1.1f, 5000f, 4f / 3, squeezed, new Vector2(0.02f, -0.03f), 0.11f, squeezed ? 0.1f : 0f);
                Assert.That(MapLayers.LayerWindow(frame.Value, aspect), Is.EqualTo(MapLayers.LayerWindow(fromCamera, aspect)), $"squeezed {squeezed}");
                Assert.That(MapLayers.NeedsFill(aspect, MapLayers.LayerWindow(frame.Value, aspect)), Is.EqualTo(MapLayers.NeedsFill(aspect, MapLayers.LayerWindow(fromCamera, aspect))));
            }
            // an unsqueezed room without pan or shift is the plain window
            var plain = MapLayers.WindowFrame(valid: true, squeezed: false, pan: 0f, shiftX: 0f, shiftY: 0f)!.Value;
            Assert.That(MapLayers.LayerWindow(plain, aspect), Is.EqualTo(new Vector4(0f, 1f, 0f, 0f)));
            Assert.That(MapLayers.LayerWindow(default, aspect), Is.EqualTo(new Vector4(0f, 1f, 0f, 0f)), "the default frame (none kept before)");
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

            // At 16:9 (1280x720) the 4:3 TO box (512 x 720/416) is centred in the painting; the text starts 32/12 in
            float hs = 720f / 416f, box = (1280f - 512f * hs) * 0.5f;
            var pos16 = MessageView.AnchorBorderless(new Vector2(1280, 720), new Vector2(120, 32), 150, 165, 0, 16f / 9f);
            Assert.That(pos16.x, Is.EqualTo(box + (150f + 32f) * hs).Within(1e-2f));
            Assert.That(pos16.y, Is.EqualTo((165f + 12f) * hs).Within(1e-2f));

            // At 21:9 (1680x720), the same place in the 16:9 painting, which is centered with left margin 200
            float aspect21 = 1680f / 720f;
            var pos21 = MessageView.AnchorBorderless(new Vector2(1680, 720), new Vector2(120, 32), 150, 165, 0, aspect21);
            Assert.That(pos21.x, Is.EqualTo(200f + pos16.x).Within(1e-1f));
            Assert.That(pos21.y, Is.EqualTo(pos16.y).Within(1e-2f));
        }

        /// <summary>
        /// Review of lane B250 (owner report 2026-12-10_2351_kami00, "the text and the map aren't aligned
        /// horizontally"): ka/kami0000's labels are type-1 TO windows at negative x (window 1 at (-25, 70), 3 at
        /// (-55, 80), anchor 0, style 1). The game places them with <c>TOWideWindowX</c> in a 512 x H/416 box centred
        /// in the 16:9 scene and leaves them unclamped on map 140; the painting fills that scene box at every aspect.
        /// The old transform stretched x/512 over the painting, used y/448, ignored the frame padding and clamped the
        /// windows to x = 8, so every name moved off its stop.
        /// </summary>
        [Test]
        public void BorderlessLabelsFollowTheGamesTypeOneWindowBoxInThePainting()
        {
            var size = new Vector2(100, 20);
            foreach (var (vw, vh) in new[] { (1280f, 720f), (1680f, 720f), (960f, 720f) })
            {
                var view = new Vector2(vw, vh);
                float aspect = vw / vh;
                var paint = MessageView.PaintingRect(view, aspect);
                // the label frame is the painting's rectangle (the shader's FFX_LAYER block): 16:9, the view's height
                Assert.That(paint.width / paint.height, Is.EqualTo(16f / 9f).Within(1e-3f), $"{vw}x{vh} painting aspect");
                Assert.That(paint.center.x, Is.EqualTo(vw * 0.5f).Within(1e-2f), $"{vw}x{vh} painting centred");
                float hs = paint.height / 416f;
                float box = paint.x + (paint.width - 512f * hs) * 0.5f;

                // kami00 window 1 (-25, 70): left of the 4:3 box's edge, not clamped to the screen's
                var w1 = MessageView.AnchorBorderless(view, size, -25, 70, 0, aspect);
                Assert.That(w1.x, Is.EqualTo(box + (-25f + 32f) * hs).Within(1e-2f), $"{vw}x{vh} window 1 x");
                Assert.That(w1.y, Is.EqualTo(paint.y + (70f + 12f) * hs).Within(1e-2f), $"{vw}x{vh} window 1 y");

                // the TO box's centre column (256) is the painting's centre whatever the aspect
                var mid = MessageView.AnchorBorderless(view, size, 256 - 32, 208 - 12, 0, aspect);
                Assert.That(mid.x, Is.EqualTo(paint.center.x).Within(1e-2f), $"{vw}x{vh} centre column");
                Assert.That(mid.y, Is.EqualTo(paint.center.y).Within(1e-2f), $"{vw}x{vh} centre row");

                // a right-anchored window's text ends 32 units inside its point
                var tr = MessageView.AnchorBorderless(view, size, 400, 100, 2, aspect);
                Assert.That(tr.x + size.x, Is.EqualTo(box + (400f - 32f) * hs).Within(1e-2f), $"{vw}x{vh} anchor 2");
            }
        }

        [Test]
        public void UnlinkedTwoDLayersDoNotDrawAndDepthPrepassAppliesLayerAlpha()
        {
            // Lane B341: PhyreScene_resetMapObjects (Native_802d, Spectral Keeper dome02_00.bin / dome0200 / dome0500 / ikai0100)
            // clears *(*(mesh + 0x1c) + 0x1c) while SCENE_2D_TABLE's shown byte and PhyreScene +0x93c stay 1.
            var buf = new byte[16 + 24];
            buf[0] = (byte)'L'; buf[1] = (byte)'Y'; buf[2] = (byte)'R'; buf[3] = (byte)'S';
            BitConverter.TryWriteBytes(buf.AsSpan(4, 4), 200u);
            BitConverter.TryWriteBytes(buf.AsSpan(8, 4), LayerStates.FlagLayersUnlinked);
            BitConverter.TryWriteBytes(buf.AsSpan(12, 4), 1u);
            BitConverter.TryWriteBytes(buf.AsSpan(16, 2), (short)0);
            BitConverter.TryWriteBytes(buf.AsSpan(18, 2), (short)1);
            BitConverter.TryWriteBytes(buf.AsSpan(20, 4), 1f);
            BitConverter.TryWriteBytes(buf.AsSpan(24, 4), 1f);
            BitConverter.TryWriteBytes(buf.AsSpan(36, 4), 1f);

            var states = new LayerStates();
            Assert.That(states.Parse(buf), Is.True);
            Assert.That(states.LayersUnlinked, Is.True);

            // Normal 2D room (dome02 in Spectral Keeper): unlinked hides all 2D layers even though loaded & drawn are true
            Assert.That(MapLayers.ShouldDrawLayers(loaded: true, uiOverlay: false, drawn: true, uiPrerenderDrawn: false, layersUnlinked: true), Is.False);
            Assert.That(MapLayers.ShouldDrawLayers(loaded: true, uiOverlay: false, drawn: true, uiPrerenderDrawn: false, layersUnlinked: false), Is.True);

            // UI prerender overlay also stops drawing if unlinked
            Assert.That(MapLayers.ShouldDrawLayers(loaded: true, uiOverlay: true, drawn: false, uiPrerenderDrawn: true, layersUnlinked: true), Is.False);
            Assert.That(MapLayers.ShouldDrawLayers(loaded: true, uiOverlay: true, drawn: false, uiPrerenderDrawn: true, layersUnlinked: false), Is.True);

            // ClassicSurface.hlsl's FFXU_DEPTH_NORMALS / DepthOnly FFX_LAYER path must multiply _LayerAlpha before clip,
            // matching UniversalForward so MapPartSetAlpha fades do not leave phantom depth/normal cards.
            string hlslPath = System.IO.Path.Combine(Application.dataPath, "FFXU/Runtime/Shaders/ClassicSurface.hlsl");
            string hlsl = System.IO.File.ReadAllText(hlslPath);
            int dnStart = hlsl.IndexOf("#if FFXU_DEPTH_NORMALS", StringComparison.Ordinal);
            int dnEnd = hlsl.IndexOf("return FfxuEncodeDepthNormal", dnStart, StringComparison.Ordinal);
            Assert.That(dnStart, Is.GreaterThan(0));
            Assert.That(dnEnd, Is.GreaterThan(dnStart));
            string dnBlock = hlsl.Substring(dnStart, dnEnd - dnStart);
            Assert.That(dnBlock, Does.Contain("lc.a*=_LayerAlpha;"),
                "DepthOnly / DepthNormals FFX_LAYER pass must apply _LayerAlpha before clip");
        }

        [Test]
        public void LayerStatesResetClearsFlagsAndUpdateOnUnloadedRead()
        {
            var buf = new byte[16 + 24 + 4];
            buf[0] = (byte)'L'; buf[1] = (byte)'Y'; buf[2] = (byte)'R'; buf[3] = (byte)'S';
            BitConverter.TryWriteBytes(buf.AsSpan(4, 4), 200u);
            BitConverter.TryWriteBytes(buf.AsSpan(8, 4), LayerStates.FlagLayersUnlinked | LayerStates.FlagUiActive);
            BitConverter.TryWriteBytes(buf.AsSpan(12, 4), 1u);
            BitConverter.TryWriteBytes(buf.AsSpan(40, 4), 7u);

            var states = new LayerStates();
            Assert.That(states.Parse(buf), Is.True);
            Assert.That(states.LayersUnlinked, Is.True);
            Assert.That(states.UiDrawn(battle: true), Is.True);
            Assert.That(states.Update, Is.EqualTo(200u));

            // 4-byte counter-only response (no 2D layers loaded): must clear stale flags and update
            var unloaded = new byte[4];
            BitConverter.TryWriteBytes(unloaded, 8u);
            Assert.That(states.Parse(unloaded), Is.False);
            Assert.That(states.HasVersion, Is.True);
            Assert.That(states.Version, Is.EqualTo(8u));
            Assert.That(states.Flags, Is.EqualTo(0u));
            Assert.That(states.LayersUnlinked, Is.False);
            Assert.That(states.UiDrawn(battle: true), Is.False);
            Assert.That(states.Update, Is.EqualTo(0u));
        }

        [Test]
        public void LayerPassRoutesUiPrerenderOverlaysToDedicatedPostVfxPass()
        {
            // Lane B380: UI prerender overlays must render in ClassicPost.UiOverlayPass (after 3D main/DTT VFX)
            // rather than UniversalForward (where 3D clouds in hiku21 drew over the UI), and restore passes
            // when switched back to normal 2D room rendering.
            var shader = Resources.Load<Shader>("ClassicLayer");
            Assert.That(shader, Is.Not.Null);
            var m = new Material(shader);
            try
            {
                ClassicMaterials.LayerPass(m, atc: false, queue: 3900, uiOverlay: true);
                Assert.That(m.GetShaderPassEnabled("UniversalForward"), Is.False, "overlay must not draw before VFX");
                Assert.That(m.GetShaderPassEnabled("DepthOnly"), Is.False);
                Assert.That(m.GetShaderPassEnabled("DepthNormals"), Is.False);
                Assert.That(m.GetShaderPassEnabled(ClassicMaterials.UiOverlayPassName), Is.True, "overlay draws in post-VFX pass");

                ClassicMaterials.LayerPass(m, atc: true, queue: 2501, uiOverlay: false);
                Assert.That(m.GetShaderPassEnabled("UniversalForward"), Is.True, "normal 2D room draws in UniversalForward");
                Assert.That(m.GetShaderPassEnabled("DepthOnly"), Is.True);
                Assert.That(m.GetShaderPassEnabled("DepthNormals"), Is.True);
                Assert.That(m.GetShaderPassEnabled(ClassicMaterials.UiOverlayPassName), Is.False);

                // UiOverlayEvent must run strictly after EffectRenderPasses PassDtt (+2) and before DecodePass.
                Assert.That((int)ClassicPost.UiOverlayEvent, Is.GreaterThan((int)UnityEngine.Rendering.Universal.RenderPassEvent.AfterRenderingTransparents + 2));
                Assert.That((int)ClassicPost.UiOverlayEvent, Is.LessThan((int)UnityEngine.Rendering.Universal.RenderPassEvent.BeforeRenderingPostProcessing));
            }
            finally { UnityEngine.Object.DestroyImmediate(m); }
        }

        [Test]
        public void LeftDockedUiOverlayShiftsLeftHudFlushAndKeepsCenterControlsCenteredAtUltrawide()
        {
            // Lane B380: hiku21 layer 1 is the full-height left sidebar [0..126.6] x [-5.8..448.0];
            // swin02/slik00 route map layers [0..512] x [0..448] are not sidebars.
            Assert.That(MapLayers.IsLeftSidebarLayer(0f, 126.6f, -5.8f, 448f), Is.True);
            Assert.That(MapLayers.IsLeftSidebarLayer(0f, 512f, 0f, 448f), Is.False, "full-width route map is not a sidebar");
            Assert.That(MapLayers.IsLeftSidebarLayer(160.3f, 475.7f, 381.1f, 409.9f), Is.False, "bottom ticker bar is not a sidebar");

            float scale43 = MapLayers.HorizontalScale(4f / 3f);
            float scale16 = MapLayers.HorizontalScale(16f / 9f);
            float scale21 = MapLayers.HorizontalScale(21f / 9f);
            float scaleOwner = MapLayers.HorizontalScale(2810f / 1347f);

            // 4:3 and 16:9 keep zero offset everywhere.
            Assert.That(MapLayers.UiOverlayLayerOffsetX(true, true, 0f, scale43), Is.EqualTo(0f));
            Assert.That(MapLayers.UiOverlayLayerOffsetX(true, true, 0f, scale16), Is.EqualTo(0f));

            // At 21:9 and owner's 2810x1347: left-group layers (L0 HELP bar pxMin=0, L1 sidebar pxMin=0,
            // L4 buttons pxMin=-3.6, L10 list pxMin=20.1, L11 rows pxMin=47.3) shift by (scaleX - 1) so px=0 lands at NDC -1.
            foreach (float scale in new[] { scale21, scaleOwner })
            {
                float expected = scale - 1f;
                Assert.That(MapLayers.UiOverlayLayerOffsetX(true, true, 0f, scale), Is.EqualTo(expected).Within(1e-6f));
                Assert.That(MapLayers.UiOverlayLayerOffsetX(true, true, -3.6f, scale), Is.EqualTo(expected).Within(1e-6f));
                Assert.That(MapLayers.UiOverlayLayerOffsetX(true, true, 47.3f, scale), Is.EqualTo(expected).Within(1e-6f));
                // px=0 maps to NDC -scale + (scale - 1) == -1 (flush left, zero stretching).
                float leftEdgeNdc = (0f - 256f) / 256f * scale + expected;
                Assert.That(leftEdgeNdc, Is.EqualTo(-1f).Within(1e-6f));

                // Open-viewport controls (L2 bottom bar pxMin=160.3, L28/L29 popups pxMin=189/261.3) stay unshifted.
                Assert.That(MapLayers.UiOverlayLayerOffsetX(true, true, 160.3f, scale), Is.EqualTo(0f));
                Assert.That(MapLayers.UiOverlayLayerOffsetX(true, true, 189f, scale), Is.EqualTo(0f));
                Assert.That(MapLayers.UiOverlayLayerOffsetX(true, true, 261.3f, scale), Is.EqualTo(0f));

                // Non-sidebar route maps (swin02/slik00) and normal 2D rooms stay unshifted.
                Assert.That(MapLayers.UiOverlayLayerOffsetX(true, false, 0f, scale), Is.EqualTo(0f));
                Assert.That(MapLayers.UiOverlayLayerOffsetX(false, true, 0f, scale), Is.EqualTo(0f));
            }
        }

        [Test]
        public void FullScreenSingleLayerUiOverlayFillsUltrawideViewportWithoutSideBars()
        {
            Assert.That(MapLayers.IsFullScreenOverlayLayer(0f, 512f, 0f, 448f), Is.True);
            Assert.That(MapLayers.IsFullScreenOverlayLayer(0f, 126.6f, -5.8f, 448f), Is.False);
            float scale16 = MapLayers.HorizontalScale(16f / 9f);
            float scale21 = MapLayers.HorizontalScale(21f / 9f);
            float scale43 = MapLayers.HorizontalScale(4f / 3f);

            Assert.That(MapLayers.UiOverlayEffectiveScaleX(true, true, scale21), Is.EqualTo(1f), "single fullscreen overlay fills 21:9");
            Assert.That(MapLayers.UiOverlayEffectiveScaleX(true, true, scale16), Is.EqualTo(scale16).Within(1e-6f));
            Assert.That(MapLayers.UiOverlayEffectiveScaleX(true, true, scale43), Is.EqualTo(scale43).Within(1e-6f));
            Assert.That(MapLayers.UiOverlayEffectiveScaleX(true, false, scale21), Is.EqualTo(scale21).Within(1e-6f), "multi-layer overlay keeps square pixels");
        }

        // ---- lane B435 (the owner, 2026-12-16: Riding the Shoopuf, map 291 genk10: "the subtitles/names aren't aligned to
        // the map"): a name over a UI prerender overlay follows the art's transform, not the narrower TOWideWindowX box ----

        [Test]
        public void ANamesOverARouteMapOverlayFollowTheArtsTransform()
        {
            var size = new Vector2(320, 32);
            try
            {
                // The owner's window, 2460x1343 (1.83:1): the art takes 0.9714 of the width, 4.67 px per art pixel. Window 2
                // ("Moonflow - South Bank") sits at TO (25, 50); in the owner's picture its mark is at x 160..224 and the
                // name at 600: B250's box put it 287 px right of where the art's transform puts it.
                var view = new Vector2(2460, 1343);
                float aspect = 2460f / 1343f, art = MapLayers.HorizontalScale(aspect), box = view.y / 416f;
                MapLayers.UiOverlayForTest(true, art);
                float unit = view.x * art / 512f; // pixels per art pixel: the painting's width over 512
                MapLayers.UiOverlayForTest(true, art);
                var name = MessageView.AnchorBorderless(view, size, 25, 50, 0, aspect);
                float mark = MapLayers.UiOverlayViewX(25f, view.x, aspect, art);
                Assert.That(mark, Is.EqualTo(view.x * 0.5f + (25f - 256f) / 256f * art * view.x * 0.5f).Within(0.01f),
                    "where LayerToNdc's x puts the mark's art pixel");
                Assert.That(mark, Is.InRange(150f, 156f), "near the left edge, as in the owner's picture (the mark at 160..224)");
                Assert.That(name.x - mark, Is.EqualTo(32f * unit).Within(0.5f), "the name starts 32 art pixels (149 px) right of it");
                Assert.That(name.x, Is.InRange(298f, 306f));
                Assert.That(name.y, Is.EqualTo(62f * box).Within(0.5f), "y stays the game's own (y hs)");
                float old = (view.x - 512f * box) * 0.5f + 57f * box;
                Assert.That(old - name.x, Is.EqualTo(285.5f).Within(1.5f), "how far right of that the box had put it (the owner's: 600)");

                // 16:9: 512 art px across the width
                MapLayers.UiOverlayForTest(true, 1f);
                Assert.That(MessageView.AnchorBorderless(new Vector2(1920, 1080), size, 25, 50, 0, 16f / 9f).x,
                    Is.EqualTo(57f * 1920f / 512f).Within(0.5f), "3.75 px per art pixel");
                // a single full-screen overlay expanded across 21:9 (lane B380): the art fills the width
                Assert.That(MessageView.AnchorBorderless(new Vector2(3440, 1440), size, 25, 50, 0, 3440f / 1440f).x,
                    Is.EqualTo(57f * 3440f / 512f).Within(0.5f), "6.72 px per art pixel");

                // the Airship NavMap (a sidebar): its labels follow its art too (the review of lane B435; the next test says
                // how); a 2D room (kami00) keeps B250's box
                MapLayers.UiOverlayForTest(true, 1f, sidebar: true);
                Assert.That(MessageView.AnchorBorderless(new Vector2(1920, 1080), size, 25, 50, 0, 16f / 9f).x,
                    Is.EqualTo(57f * 1920f / 512f).Within(0.5f), "a sidebar overlay's art is drawn like any other's at 16:9");
                MapLayers.UiOverlayForTest(false);
                Assert.That(MessageView.AnchorBorderless(view, size, 25, 50, 0, aspect).x, Is.EqualTo(old).Within(0.5f));
            }
            finally { MapLayers.UiOverlayForTest(false); }
        }

        [Test]
        public void AnchorBorderlessShiftsHelpTextWithLeftDockedUiOverlay()
        {
            // Lane B380: hiku21 Window 1 (Help bar at x=40, y=30, anchor=0) shifts left by -paint.x when
            // leftDocked is true at 21:9, matching the 2D HELP bar's (scaleX - 1) NDC shift.
            var view16 = new Vector2(1280f, 720f);
            var view21 = new Vector2(1680f, 720f);
            var size = new Vector2(240f, 28f);
            var pos16 = MessageView.AnchorBorderless(view16, size, 40, 30, 0, 16f / 9f, leftDocked: true);
            var pos21Centered = MessageView.AnchorBorderless(view21, size, 40, 30, 0, 1680f / 720f, leftDocked: false);
            var pos21Docked = MessageView.AnchorBorderless(view21, size, 40, 30, 0, 1680f / 720f, leftDocked: true);

            // At 16:9 paint.x == 0, so docked == centered.
            Assert.That(pos16.x, Is.EqualTo(MessageView.AnchorBorderless(view16, size, 40, 30, 0, 16f / 9f, leftDocked: false).x).Within(1e-3f));
            // At 21:9 (1680x720, paint.x = 200), docked shifts left by exactly 200 px, matching 16:9's pixel X from left edge.
            Assert.That(pos21Docked.x, Is.EqualTo(pos16.x).Within(1e-2f));
            Assert.That(pos21Centered.x - pos21Docked.x, Is.EqualTo(200f).Within(1e-2f));
            Assert.That(pos21Docked.y, Is.EqualTo(pos16.y).Within(1e-2f));
        }

        // ---- review of lane B435 (its follow-up: "the NavMap's HELP text may be 1.44× off its bar too"). Measured on lane
        // B380's still rem-16x9-main.png (1280x720): the HELP bar's art starts at x 102 and its caption ends at x 140; the line
        // stood at x 330. It was off by the same 1.44× ----

        [Test]
        public void MapLayersNavMapHudLineFollowsItsDockedBar()
        {
            var size = new Vector2(320, 28);
            try
            {
                // hiku2100 Window 1 (the Help line at TO (40, 30), anchor 0): 32 TO units inside the bar's left edge (art px 40.8)
                var view = new Vector2(1280, 720);
                float art = MapLayers.HorizontalScale(16f / 9f);
                MapLayers.UiOverlayForTest(true, art, sidebar: true);
                var at = MessageView.AnchorBorderless(view, size, 40, 30, 0, 16f / 9f, leftDocked: false);
                Assert.That(at.x, Is.EqualTo(72f * view.x * art / 512f).Within(0.5f), "16:9: where the art draws TO x 72 (180 px)");
                Assert.That(at.y, Is.EqualTo(42f * 720f / 416f).Within(0.5f), "y as before (inside the bar)");

                // 21:9: the bar is a left-docked layer; the line keeps its place from the left edge, as lane B380's dock keeps the bar's
                var wide = new Vector2(1680, 720);
                float art21 = MapLayers.HorizontalScale(wide.x / wide.y);
                MapLayers.UiOverlayForTest(true, art21, sidebar: true);
                var docked = MessageView.AnchorBorderless(wide, size, 40, 30, 0, wide.x / wide.y, leftDocked: true);
                Assert.That(docked.x, Is.EqualTo(at.x).Within(0.5f), "docked with its bar");
                Assert.That(docked.y, Is.EqualTo(at.y).Within(0.5f));
                // not docked (the same room from 16:9 down): the line follows the centred art
                var centred = MessageView.AnchorBorderless(wide, size, 40, 30, 0, wide.x / wide.y, leftDocked: false);
                Assert.That(centred.x, Is.EqualTo(72f * wide.x * art21 / 512f + (wide.x - wide.x * art21) * 0.5f).Within(0.5f),
                    "centred like the art: 180 px inside the painting");
            }
            finally { MapLayers.UiOverlayForTest(false); }
        }


        [Test]
        public void MapLayersLineOverAWholeScreenOverlayKeepsTheGamesOwnBox()
        {
            // the six one-layer overlays (bjyt05, bsil00, znkd03..07) are uniform screens stretched over a 3D scene: nothing
            // in them to line up with, so a label there stays where the PC game puts it (lane B250's box)
            var size = new Vector2(320, 32);
            try
            {
                foreach (var view in new[] { new Vector2(1920, 1080), new Vector2(3440, 1440) })
                {
                    float aspect = view.x / view.y, box = view.y / 416f, old = (view.x - 512f * box) * 0.5f + 57f * box;
                    MapLayers.UiOverlayForTest(true, 1f, wholeScreen: true);
                    Assert.That(MessageView.AnchorBorderless(view, size, 25, 50, 0, aspect).x, Is.EqualTo(old).Within(0.5f),
                        $"{view.x}x{view.y}: B250's box");
                }
                // a one-layer picture (a map with marks) still follows its art
                MapLayers.UiOverlayForTest(true, 1f);
                Assert.That(MessageView.AnchorBorderless(new Vector2(1920, 1080), size, 25, 50, 0, 16f / 9f).x,
                    Is.EqualTo(57f * 1920f / 512f).Within(0.5f));
            }
            finally { MapLayers.UiOverlayForTest(false); }
        }

    }
}
