// An abandoned map instantiate must not dispose the import a newer one is still using, and a painted
// room left behind must be unloaded once nothing is instantiating it.
using System.Collections.Generic;
using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class ClassicLibraryMapLeakTests
    {
        [Test]
        public void AssetDisposeIsIdempotent()
        {
            var asset = new ClassicLibrary.Asset(new GltfExtras(), "map", "/map/a/");
            asset.Dispose();
            Assert.That(asset.Disposed, Is.True);
            Assert.DoesNotThrow(() => asset.Dispose());
        }

        [Test]
        public void UnloadRefusesAnImportAnotherInstantiateIsUsing()
        {
            using var lib = ClassicLibrary.ForTest();
            var asset = new ClassicLibrary.Asset(new GltfExtras(), "map", "/map/a/");
            lib.HoldForTest("map", "/map/a/", asset);
            asset.NoteInstantiateForTest(1);
            Assert.That(lib.Unload("map", "/map/a/"), Is.False);
            Assert.That(lib.Held("map", "/map/a/"), Is.SameAs(asset));
            Assert.That(asset.Disposed, Is.False);

            asset.NoteInstantiateForTest(-1);
            Assert.That(lib.Unload("map", "/map/a/"), Is.True);
            Assert.That(lib.Held("map", "/map/a/"), Is.Null);
            Assert.That(asset.Disposed, Is.True);
            Assert.DoesNotThrow(() => asset.Dispose());
        }

        [Test]
        public void LibraryDisposeDropsHeldAssetsAndASecondDisposeDoesNotThrow()
        {
            var asset = new ClassicLibrary.Asset(new GltfExtras(), "map2d", "/map/b/");
            var lib = ClassicLibrary.ForTest();
            lib.HoldForTest("map2d", "/map/b/", asset);
            lib.Dispose();
            Assert.That(lib.Disposed, Is.True);
            Assert.That(lib.Held("map2d", "/map/b/"), Is.Null);
            Assert.That(asset.Disposed, Is.True);
            Assert.DoesNotThrow(() =>
            {
                asset.Dispose();
                lib.Unload("map2d", "/map/b/");
                lib.Dispose();
            });
        }
    }

    public sealed class StateView3DMapLeakTests
    {
        [Test]
        public void AStaleContinuationDoesNotUnloadALiveOrReinstantiatingImport()
        {
            var asset = new ClassicLibrary.Asset(new GltfExtras(), "map", "/map/a/");
            int droppedAt = asset.InstantiateGeneration;
            asset.NoteInstantiateForTest(1);
            Assert.That(May("/map/a/", asset, droppedAt), Is.False, "another instantiate is in flight");
            asset.NoteInstantiateForTest(-1);
            Assert.That(asset.Instantiating, Is.EqualTo(0));
            Assert.That(May("/map/a/", asset, droppedAt), Is.False, "generation moved: the newer instantiate owns it");
            Assert.That(StateView3D.MayUnloadAbandonedMap(true, false, "/map/a/", "/map/a/", "", "", 0, 1, 1), Is.False, "shown");
            Assert.That(StateView3D.MayUnloadAbandonedMap(true, false, "/map/a/", "", "/map/a/", "", 0, 1, 1), Is.False, "parked");
            Assert.That(StateView3D.MayUnloadAbandonedMap(true, false, "/map/a/", "", "", "/map/a/", 0, 1, 1), Is.False, "loading again");
            Assert.That(StateView3D.MayUnloadAbandonedMap(false, false, "/map/a/", "", "", "", 0, 1, 1), Is.False, "view destroyed");
            Assert.That(StateView3D.MayUnloadAbandonedMap(true, true, "/map/a/", "", "", "", 0, 1, 1), Is.False, "library disposed");
            Assert.That(StateView3D.MayUnloadAbandonedMap(true, false, "/map/a/", "/map/b/", "", "", 0, 3, 3), Is.True, "idle and unreferenced");
            asset.Dispose();
            asset.Dispose();
        }

        private static bool May(string level, ClassicLibrary.Asset asset, int droppedAt) =>
            StateView3D.MayUnloadAbandonedMap(true, false, level, "", "", "", asset.Instantiating, droppedAt, asset.InstantiateGeneration);
    }

    public sealed class MapLayersLeakTests
    {
        private const string Side = @"{""format"": 1, ""animations"": [
            {""name"": ""0_8_184_140"", ""interval"": 0.5, ""frames"": [""a/f0.dds.phyre"", ""a/f1.dds.phyre""], ""materials"": [8]}]}";

        private readonly List<UnityEngine.Object> _made = new();

        [TearDown]
        public void DestroyMade()
        {
            foreach (var o in _made) if (o) UnityEngine.Object.DestroyImmediate(o);
            _made.Clear();
            MapLayers.UiOverlayForTest(false);
        }

        [Test]
        public void SwitchingPaintedRoomsUnloadsTheOneThatIsNoLongerParked()
        {
            var unloaded = new List<string>();
            var layers = new MapLayers { UnloadPaintedForTest = level => { unloaded.Add(level); return true; } };
            layers.Show("/map/a/", parkedAsset: "");
            layers.Show("/map/b/", parkedAsset: "/map/a/");
            Assert.That(unloaded, Is.Empty, "the room just left is the one parked");
            layers.Show("/map/c/", parkedAsset: "/map/b/");
            Assert.That(unloaded, Is.EqualTo(new[] { "/map/a/" }));
            Assert.That(unloaded, Does.Not.Contain("/map/c/"), "the live room stays");
            Assert.That(unloaded, Does.Not.Contain("/map/b/"), "the parked room stays");
            unloaded.Clear();
            layers.Show("/map/b/", parkedAsset: "/map/c/");
            Assert.That(unloaded, Is.Empty, "returning to the parked painted room keeps its import");
        }

        [Test]
        public void AnInFlightPaintedInstantiateIsNotUnloaded()
        {
            var unloaded = new List<string>();
            var layers = new MapLayers { UnloadPaintedForTest = level => { unloaded.Add(level); return true; } };
            layers.Show("/map/a/", parkedAsset: "");
            layers.Show("/map/b/", parkedAsset: "/map/a/");
            layers.HoldInstantiateForTest("/map/a/");
            layers.Show("/map/c/", parkedAsset: "/map/b/");
            Assert.That(unloaded, Is.Empty, "a/ is in flight, b/ is parked, c/ is shown");
            Assert.That(MapLayers.MayUnloadPainted("/map/a/", "/map/c/", "/map/b/", "/map/a/", 1, 2, 2), Is.False);
            Assert.That(MapLayers.MayUnloadPainted("/map/a/", "/map/c/", "/map/b/", "", 0, 1, 2), Is.False, "generation moved");
        }

        [Test]
        public void LeavingAPaintedRoomRestoresOwnTexturesBeforeUnloadAndKeepsTheLiveRoom()
        {
            var own = Tex("own");
            var frame = Tex("frame");
            var mat = new Material(Resources.Load<Shader>("ClassicLayer"));
            _made.Add(mat);
            mat.SetTexture("_Tex", frame);
            var rows = TextureAnimations.Parse(Side);
            rows[0].Materials.Add((mat, own));
            rows[0].Shown = 0;
            var animations = new TextureAnimations(rows, "/map/a/");
            var trace = new List<string>();
            var layers = new MapLayers
            {
                UnloadPaintedForTest = level => { trace.Add("unload:" + level); return true; },
                TraceForTest = trace.Add,
            };
            layers.SeedShownForTest("/map/a/", animations);
            layers.Show("/map/b/", parkedAsset: "/map/b/");
            Assert.That(mat.GetTexture("_Tex"), Is.SameAs(own), "the room left got its own texture back");
            Assert.That(trace, Does.Contain("animations-disposed"));
            Assert.That(trace, Does.Contain("unload:/map/a/"));
            Assert.That(trace.IndexOf("animations-disposed"), Is.LessThan(trace.IndexOf("unload:/map/a/")));
            Assert.That(trace, Does.Not.Contain("unload:/map/b/"), "the live room is not unloaded");
        }

        private Texture2D Tex(string name)
        {
            var t = new Texture2D(2, 2) { name = name };
            _made.Add(t);
            return t;
        }
    }
}
