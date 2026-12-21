// FFXU (lane B590, spoils-model-blank): the results screen's 3D spoils stage draws its models on a layer no camera
// sees, with cmd.DrawRenderer, and frames each on the bounds its camera is to see. Rikku's Devastator (model w061,
// the w_name table's 0x403d) once showed small and off-centre in its tile (owner report 2026-12-22; not reproduced on
// test-box, its cause not shown). These checks need no game data: a made-up skinned model whose bone is off its bind pose.
#nullable enable
using System.Collections.Generic;
using System.Text.RegularExpressions;
using FFXU.Runtime;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace FFXU.Tests.EditMode
{
    public sealed class SpoilsModelStageSkinTests
    {
        private readonly List<Object> _created = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _created)
                if (o != null) Object.DestroyImmediate(o);
            _created.Clear();
        }

        /// <summary>
        /// A long box (a staff, 0.2 × 1.2 × 0.2) skinned to one bone; the bone carries it <paramref name="boneOffset"/>
        /// away from where its bind pose puts it, as a weapon's root bone does.
        /// </summary>
        private (ClassicLibrary.Instance Model, SkinnedMeshRenderer Skin) NewSkinnedWeapon(Vector3 boneOffset)
        {
            var root = new GameObject("weapon");
            _created.Add(root);
            var bone = new GameObject("bone").transform;
            bone.SetParent(root.transform, false);
            bone.localPosition = boneOffset;
            var go = new GameObject("skin");
            go.transform.SetParent(root.transform, false);

            var mesh = new Mesh { name = "staff" };
            _created.Add(mesh);
            var v = new List<Vector3>();
            for (int i = 0; i < 8; i++)
                v.Add(new Vector3((i & 1) == 0 ? -0.1f : 0.1f, (i & 2) == 0 ? -0.6f : 0.6f, (i & 4) == 0 ? -0.1f : 0.1f));
            mesh.SetVertices(v);
            mesh.SetTriangles(new[]
            {
                0, 2, 1, 1, 2, 3, 4, 5, 6, 5, 7, 6, 0, 1, 4, 1, 5, 4,
                2, 6, 3, 3, 6, 7, 0, 4, 2, 2, 4, 6, 1, 3, 5, 3, 7, 5,
            }, 0);
            var weights = new BoneWeight[8];
            for (int i = 0; i < 8; i++) weights[i] = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
            mesh.boneWeights = weights;
            mesh.bindposes = new[] { Matrix4x4.identity };
            mesh.RecalculateBounds();

            var material = new Material(Shader.Find("Hidden/InternalErrorShader")) { name = "staff" };
            _created.Add(material);
            var skin = go.AddComponent<SkinnedMeshRenderer>();
            skin.sharedMesh = mesh;
            skin.bones = new[] { bone };
            skin.rootBone = bone;
            skin.sharedMaterials = new[] { material };

            var model = new ClassicLibrary.Instance(root);
            model.Parts.Add(new ClassicLibrary.Part(skin, mesh, default, 0, 0));
            return (model, skin);
        }

        [Test]
        public void AStagedSkinnedWeaponSkinsOnEveryDrawUntilItsSlotClears()
        {
            var (model, skin) = NewSkinnedWeapon(Vector3.zero);
            var stage = new SpoilsModelStage();
            try
            {
                stage.StageSlotForTest(model, "w061");
                Assert.That(stage.SlotCameraForTest(0, out _, out _, out _), Is.True, "the weapon was staged");
                Assert.That(skin.forceMatrixRecalculationPerRender, Is.True,
                    "the stage draws it by hand, so its matrices are made for every draw");
                Assert.That(stage.ForcedSkinsForTest, Has.Count.EqualTo(1));
                stage.Release();
                Assert.That(stage.ForcedSkinsForTest, Is.Empty, "a cleared slot lets its skins go");
            }
            finally { stage.Dispose(); }
        }

        [Test]
        public void AClearedSlotGivesItsSkinItsOwnFlagsBack()
        {
            // the library makes every skin with updateWhenOffscreen on (it stays skinned while no camera sees it);
            // a slot that clears must leave that as it found it, not switch it off
            var (model, skin) = NewSkinnedWeapon(Vector3.zero);
            skin.updateWhenOffscreen = true;
            var stage = new SpoilsModelStage();
            try
            {
                stage.StageSlotForTest(model, "w061");
                Assert.That(skin.forceMatrixRecalculationPerRender, Is.True, "the stage draws it by hand");
                model.Root.transform.SetParent(null, true); // the test keeps its model; the stage only lets it go
                stage.Release();
                Assert.That(stage.ForcedSkinsForTest, Is.Empty);
                Assert.That(skin, Is.Not.Null, "the model was taken off the pivot before the slot cleared");
                Assert.That(skin.forceMatrixRecalculationPerRender, Is.False, "nothing draws it by hand any more");
                Assert.That(skin.updateWhenOffscreen, Is.True, "on before the stage came, so on after it leaves");
            }
            finally { stage.Dispose(); }
        }

        [Test]
        public void AModelThatMovedAfterItWasStagedIsNamedOnceItIsDrawn()
        {
            // the owner's Devastator tile (2026-12-22) drew a whole claw, small and off-centre: drawn where it was not
            // framed. The stage now says in the log what it framed, and whether the model was still there once drawn
            var (model, _) = NewSkinnedWeapon(Vector3.zero);
            var stage = new SpoilsModelStage();
            try
            {
                LogAssert.Expect(LogType.Log, new Regex(@"ffx spoils 3D: w061 staged: 1 part\(s\), 1 skinned; size .*, camera [0-9.]+"));
                stage.StageSlotForTest(model, "w061");
                Assert.That(stage.FramingHeld(0), Is.True, "nothing has moved it");
                LogAssert.NoUnexpectedReceived();

                model.Root.transform.localPosition += Vector3.right; // something re-poses the instance after staging
                LogAssert.Expect(LogType.Log, new Regex(
                    @"ffx spoils 3D: w061 moved after staging: size .*, centre .+, framed on .+"));
                Assert.That(stage.FramingHeld(0), Is.False, "the tile's camera no longer has it in the middle");
            }
            finally { stage.Dispose(); }
        }

        [Test]
        public void ASkinnedWeaponIsFramedWhereItsBonesHoldIt()
        {
            // the bind pose puts the staff at the origin; its bone carries it 3 units off: framed on the bind-pose
            // box, the tile would show nothing (an empty tile) or a corner of it
            var (model, _) = NewSkinnedWeapon(new Vector3(3f, -2f, 1f));
            var stage = new SpoilsModelStage();
            try
            {
                stage.StageSlotForTest(model, "w061");
                Assert.That(stage.SlotCameraForTest(0, out var view, out var projection, out var pivot), Is.True);
                for (int a = 0; a < 8; a++)
                {
                    pivot!.localRotation = Quaternion.Euler(0f, a * 45f, 0f);
                    var f = SpoilsFramingCensusTests.Measure(model, view, projection);
                    Assert.That(f.Outside, Is.LessThanOrEqualTo(SpoilsFramingCensusTests.MaxOutside), $"at {a * 45}°: share of the staff off the tile");
                    Assert.That(f.Fill, Is.GreaterThanOrEqualTo(SpoilsFramingCensusTests.MinFill), $"at {a * 45}°: share of the tile the staff fills");
                }
            }
            finally { stage.Dispose(); }
        }

        [Test]
        public void ATileShowsItsLoadingStateUntilItsModelIsDrawn()
        {
            var stage = new SpoilsModelStage();
            var tile = new SpoilModelElement(stage);
            try
            {
                var entries = new[] { new SpoilModelEntry(0, 0x403d, "w061", "Devastator", false) };
                stage.Sync(entries, 1, null, true); // no library yet: the model is still to load
                Assert.That(stage.Loading(0), Is.True);
                Assert.That(tile.Sync(0), Is.False, "nothing to show yet");
                Assert.That(tile.LoadingForTest, Is.True, "the tile says it is loading, not an empty box");
                Assert.That(tile.ClassListContains(SpoilModelElement.LoadingClass), Is.True);
                Assert.That(tile.style.opacity.value, Is.GreaterThan(0f));

                stage.Sync(entries, 0, null, true); // the screen closed
                Assert.That(stage.Loading(0), Is.False);
                tile.Sync(0);
                Assert.That(tile.LoadingForTest, Is.False);
                Assert.That(tile.ClassListContains(SpoilModelElement.LoadingClass), Is.False);
            }
            finally { stage.Dispose(); }
        }
    }
}
