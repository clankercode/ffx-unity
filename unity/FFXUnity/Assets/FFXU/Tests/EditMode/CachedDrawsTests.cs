// FFXU (lane B130, log-exceptions): kept draw lists never hand a destroyed material to a draw.
#nullable enable
using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.Setup;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// The rule in <see cref="CachedDraws"/>: a draw list kept across frames is checked where it is used. The battle
    /// avatars kept a model's materials for 2 s; a fade clone destroyed meanwhile (<see cref="ActorFader"/>) reached
    /// <c>CommandBuffer.DrawRenderer</c> as a destroyed material, which threw <c>ArgumentNullException</c> every frame.
    /// </summary>
    public sealed class CachedDrawsTests
    {
        private readonly List<Object> _created = new();
        private BattlePortraits? _portraits;
        private LoadingView? _loading;
        private SpoilsModelStage? _spoils;

        [SetUp]
        public void SetUp() => CachedDraws.ResetForTest();

        [TearDown]
        public void TearDown()
        {
            _portraits?.Dispose();
            _portraits = null;
            _loading?.Dispose();
            _loading = null;
            _spoils?.Dispose();
            _spoils = null;
            for (int i = _created.Count - 1; i >= 0; i--)
                if (_created[i] != null) Object.DestroyImmediate(_created[i]);
            _created.Clear();
            CachedDraws.ResetForTest();
        }

        private Material NewMaterial(string name)
        {
            var m = new Material(Shader.Find("Hidden/InternalErrorShader")) { name = name };
            _created.Add(m);
            return m;
        }

        /// <summary>A one-part model: a mesh renderer with <paramref name="materials"/> on as many sub-meshes.</summary>
        private ClassicLibrary.Instance NewModel(params Material[] materials)
        {
            var root = new GameObject("model");
            _created.Add(root);
            var mesh = new Mesh { name = "model mesh", subMeshCount = materials.Length };
            _created.Add(mesh);
            mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
            for (int i = 0; i < materials.Length; i++) mesh.SetTriangles(new[] { 0, 1, 2 }, i);
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = root.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            var model = new ClassicLibrary.Instance(root);
            model.Parts.Add(new ClassicLibrary.Part(renderer, mesh, default, 0, 0));
            return model;
        }

        private static bool AnyGone(IReadOnlyList<BattlePortraits.Draw> draws)
        {
            for (int i = 0; i < draws.Count; i++)
                if (CachedDraws.Gone(draws[i].Renderer, draws[i].Material)) return true;
            return false;
        }

        [Test]
        public void AFadeCloneDestroyedWithinTheRefreshWindowIsNeverDrawn()
        {
            // as ActorFader: the model wears a fade clone, the avatars keep it, the fade ends (own material back,
            // clone destroyed), and the next frame comes well inside the list's 2 s refresh
            var own = NewMaterial("own");
            var clone = NewMaterial("own (actor fade)");
            var model = NewModel(clone);
            _portraits = new BattlePortraits();
            var first = _portraits.DrawsFor(model, 10.0);
            Assert.That(first.Count, Is.EqualTo(1));
            Assert.That(first[0].Material, Is.SameAs(clone));

            model.Parts[0].Renderer.sharedMaterials = new[] { own };
            Object.DestroyImmediate(clone);

            var next = _portraits.DrawsFor(model, 10.1);
            Assert.That(AnyGone(next), Is.False, "a destroyed material left in a kept avatar draw list");
            Assert.That(next.Count, Is.EqualTo(1));
            Assert.That(next[0].Material, Is.SameAs(own), "the list is built again from the renderer's materials now");
            Assert.That(CachedDraws.Rebuilds, Is.EqualTo(1));
        }

        [Test]
        public void AListWithLiveObjectsIsKeptUntilItsRefresh()
        {
            // the check costs no rebuild while nothing was destroyed: the 2 s refresh stays the only one
            var a = NewMaterial("a");
            var b = NewMaterial("b");
            var model = NewModel(a, b);
            _portraits = new BattlePortraits();
            var first = _portraits.DrawsFor(model, 5.0);
            model.Parts[0].Renderer.sharedMaterials = new[] { b, a };
            var kept = _portraits.DrawsFor(model, 6.0);
            Assert.That(kept[0].Material, Is.SameAs(a), "a live list is not rebuilt before its refresh");
            Assert.That(CachedDraws.Rebuilds, Is.EqualTo(0));
            var refreshed = _portraits.DrawsFor(model, 7.5);
            Assert.That(refreshed[0].Material, Is.SameAs(b), "the 2 s refresh still picks up a swapped material");
            Assert.That(first, Is.SameAs(refreshed), "one list per model");
        }

        [Test]
        public void ADestroyedRendererMakesTheListStaleToo()
        {
            var mat = NewMaterial("m");
            var model = NewModel(mat);
            var extra = new GameObject("extra part");
            _created.Add(extra);
            var mesh = new Mesh { name = "extra mesh" };
            _created.Add(mesh);
            mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
            mesh.triangles = new[] { 0, 1, 2 };
            extra.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = extra.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            model.Parts.Add(new ClassicLibrary.Part(r, mesh, default, 0, 1));
            _portraits = new BattlePortraits();
            Assert.That(_portraits.DrawsFor(model, 1.0).Count, Is.EqualTo(2));

            Object.DestroyImmediate(extra);
            var next = _portraits.DrawsFor(model, 1.2);
            Assert.That(AnyGone(next), Is.False);
            Assert.That(next.Count, Is.EqualTo(1));
            Assert.That(CachedDraws.Rebuilds, Is.EqualTo(1));
        }

        [Test]
        public void StaleSeesOnlyDestroyedObjects()
        {
            var live = NewMaterial("live");
            var gone = NewMaterial("gone");
            var go = new GameObject("r");
            _created.Add(go);
            var r = go.AddComponent<MeshRenderer>();
            var list = new List<(Renderer R, Material M)> { (r, live), (r, gone) };
            Assert.That(CachedDraws.Stale(list, d => d.R, d => d.M), Is.False);
            Object.DestroyImmediate(gone);
            Assert.That(CachedDraws.Stale(list, d => d.R, d => d.M), Is.True);
        }

        [Test]
        public void ADestroyedMaterialLeftOnARendererDoesNotRebuildEveryFrame()
        {
            // A material destroyed without first replacing sharedMaterials leaves a destroyed Unity Object in the slot.
            // Every kept-draw collector must use Unity == null (never C# pattern matching `is not { }`) so the rebuild
            // drops the gone entry once and subsequent frames stay valid.
            var keep = NewMaterial("keep");
            var gone = NewMaterial("gone");
            var model = NewModel(keep, gone);
            _portraits = new BattlePortraits();
            Assert.That(_portraits.DrawsFor(model, 1.0).Count, Is.EqualTo(2));

            Object.DestroyImmediate(gone);
            var rebuilt = _portraits.DrawsFor(model, 1.1);
            Assert.That(AnyGone(rebuilt), Is.False);
            Assert.That(rebuilt.Count, Is.EqualTo(1));
            Assert.That(rebuilt[0].Material, Is.SameAs(keep));
            Assert.That(CachedDraws.Rebuilds, Is.EqualTo(1));

            // Subsequent frames inside the 2 s window must NOT trigger another rebuild.
            _portraits.DrawsFor(model, 1.2);
            _portraits.DrawsFor(model, 1.3);
            Assert.That(CachedDraws.Rebuilds, Is.EqualTo(1));
        }

        [Test]
        public void LoadingViewDropsDestroyedMaterialsAndDoesNotRebuildEveryFrame()
        {
            var own = NewMaterial("own");
            var gone = NewMaterial("gone");
            var model = NewModel(own, gone);
            _loading = new LoadingView(new VisualElement());
            var first = _loading.DrawsForTest(model);
            Assert.That(first.Count, Is.EqualTo(2));

            // Destroyed while still referenced in sharedMaterials: CollectDraws must drop it via Unity == null.
            Object.DestroyImmediate(gone);
            var rebuilt = _loading.DrawsForTest(model);
            Assert.That(rebuilt.Count, Is.EqualTo(1));
            Assert.That(rebuilt[0].Material, Is.SameAs(own));
            Assert.That(CachedDraws.Rebuilds, Is.EqualTo(1));

            // Calling again must stay clean with zero further rebuilds.
            _loading.DrawsForTest(model);
            _loading.DrawsForTest(model);
            Assert.That(CachedDraws.Rebuilds, Is.EqualTo(1));
        }

        [Test]
        public void SpoilsModelStageRebuildsStaleDrawsAndDropsDestroyedMaterials()
        {
            var own = NewMaterial("own");
            var clone = NewMaterial("clone");
            var model = NewModel(clone);
            _spoils = new SpoilsModelStage();
            var first = _spoils.DrawsForTest(model);
            Assert.That(first.Count, Is.EqualTo(1));
            Assert.That(first[0].Material, Is.SameAs(clone));

            // Replaced and destroyed: rebuilds at once with the new material.
            model.Parts[0].Renderer.sharedMaterials = new[] { own };
            Object.DestroyImmediate(clone);
            var swapped = _spoils.DrawsForTest(model);
            Assert.That(swapped.Count, Is.EqualTo(1));
            Assert.That(swapped[0].Material, Is.SameAs(own));
            Assert.That(CachedDraws.Rebuilds, Is.EqualTo(1));

            // Destroyed while still in sharedMaterials: drops cleanly and never loops rebuilds.
            Object.DestroyImmediate(own);
            var dropped = _spoils.DrawsForTest(model);
            Assert.That(dropped.Count, Is.EqualTo(0));
            Assert.That(CachedDraws.Rebuilds, Is.EqualTo(2));
            _spoils.DrawsForTest(model);
            Assert.That(CachedDraws.Rebuilds, Is.EqualTo(2));
        }

        [Test]
        public void LoadingViewSortsOpaqueAndCardCoreBeforeCardFringes()
        {
            // Review (B336): card UniversalForward fringes have ZWrite Off, so any later opaque submesh (e.g. x2_c201
            // opaque s17 after card submeshes s2..s16) must draw before all card fringes, with card cores in between.
            var cardPass = "{\"pass\":\"Opaque\",\"cull\":\"FRONT\",\"front_ccw\":false,\"depth_write\":true,\"depth_func\":\"LESS_EQUAL\",\"alpha_to_coverage\":true,\"ps_reads\":[\"MaterialColour\"]}";
            var opaquePass = "{\"pass\":\"Opaque\",\"cull\":\"FRONT\",\"front_ccw\":false,\"depth_write\":true,\"depth_func\":\"LESS_EQUAL\",\"alpha_to_coverage\":false,\"ps_reads\":[\"MaterialColour\"]}";
            var cardExtras = GltfExtras.Parse("{\"materials\":[{\"alphaMode\":\"MASK\",\"extras\":{\"ffx_effect\":\"PS3Data/Shaders/PhyreChrLitShader.fx#00\",\"ffx_switches\":{\"UATFOPQ\":\"1\"},\"ffx_parameters\":{\"AlphaThreshold\":[0.8]},\"ffx_passes\":[" + cardPass + "]}}]}").Materials[0];
            var opaqueExtras = GltfExtras.Parse("{\"materials\":[{\"extras\":{\"ffx_effect\":\"PS3Data/Shaders/PhyreChrLitShader.fx#00\",\"ffx_passes\":[" + opaquePass + "]}}]}").Materials[0];
            var cardA = ClassicMaterials.Apply(cardExtras, null, 0, true, false, 1, 2); // q3099
            var opaque = ClassicMaterials.Apply(opaqueExtras, null, 0, true, false, -1, 2); // q2000 (after cardA in submesh order!)
            var cardB = ClassicMaterials.Apply(cardExtras, null, 0, true, false, 0, 2); // q3098 (lower queue than cardA!)
            _created.Add(cardA); _created.Add(opaque); _created.Add(cardB);
            var model = NewModel(cardA, opaque, cardB);
            _loading = new LoadingView(new VisualElement());
            var draws = _loading.DrawsForTest(model);

            int corePass = cardA.FindPass(ClassicMaterials.CardCorePassName);
            int ufPass = cardA.FindPass("UniversalForward");
            if (ufPass < 0) ufPass = 0;
            Assert.That(draws.Count, Is.EqualTo(5), "1 opaque + 2 card cores + 2 card fringes");
            Assert.That(draws[0].Material, Is.SameAs(opaque), "opaque (q2000) draws first");
            Assert.That(draws[0].Pass, Is.EqualTo(ufPass));
            Assert.That(draws[1].Pass, Is.EqualTo(corePass), "card core (q2450) draws before fringes");
            Assert.That(draws[2].Pass, Is.EqualTo(corePass), "second card core (q2450) draws before fringes");
            Assert.That(draws[3].Material, Is.SameAs(cardB), "lower-queue fringe (q3098) before higher-queue fringe (q3099)");
            Assert.That(draws[3].Pass, Is.EqualTo(ufPass));
            Assert.That(draws[4].Material, Is.SameAs(cardA), "higher-queue fringe (q3099) last");
            Assert.That(draws[4].Pass, Is.EqualTo(ufPass));
        }
    }
}
