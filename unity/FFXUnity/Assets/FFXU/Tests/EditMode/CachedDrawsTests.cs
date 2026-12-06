// FFXU (lane B130, log-exceptions): kept draw lists never hand a destroyed material to a draw.
#nullable enable
using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;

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

        [SetUp]
        public void SetUp() => CachedDraws.ResetForTest();

        [TearDown]
        public void TearDown()
        {
            _portraits?.Dispose();
            _portraits = null;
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
    }
}
