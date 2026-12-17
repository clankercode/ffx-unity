// FFXU (lane B511, menu-model-fixes): a menu figure shows what the field shows.
using System;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.MenuModels
{
    public sealed class MenuFigureTests
    {
        /// <summary>
        /// A standing figure whose one skinned part has a submesh of each model 0, 1 and 2, as a character's model has its
        /// parts (Auron's coat body, his bare arm, his sleeved arm).
        /// </summary>
        private static (GameObject Root, FFXU.Runtime.ClassicLibrary.Instance Instance, Mesh Mesh) Figure(string name)
        {
            var root = new GameObject(name);
            var hips = Node(root.transform, 5, new Vector3(0f, 9f, 0f));
            var head = Node(hips, 1, new Vector3(0f, 5f, 0f));
            var feet = Node(hips, 2, new Vector3(0f, -9f, 0f));
            var mesh = new Mesh { name = name + "-body" };
            mesh.vertices = new[]
            {
                new Vector3(0f, 14f, 0f), new Vector3(1f, 14f, 0f), new Vector3(1f, 13f, 0f),
                new Vector3(2f, 12f, 0f), new Vector3(3f, 12f, 0f), new Vector3(3f, 11f, 0f),
                new Vector3(4f, 10f, 0f), new Vector3(5f, 10f, 0f), new Vector3(5f, 9f, 0f),
            };
            mesh.subMeshCount = 3;
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            mesh.SetTriangles(new[] { 3, 4, 5 }, 1);
            mesh.SetTriangles(new[] { 6, 7, 8 }, 2);
            var w = new BoneWeight[9];
            for (int i = 0; i < 9; i++) w[i] = new BoneWeight { boneIndex0 = i < 3 ? 0 : i < 6 ? 1 : 2, weight0 = 1f };
            mesh.boneWeights = w;
            mesh.bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity, Matrix4x4.identity };
            var smrGo = new GameObject("Body");
            smrGo.transform.SetParent(root.transform, false);
            var smr = smrGo.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;
            smr.sharedMaterials = new[] { Skin, Skin, Skin }; // a renderer keeps per-material blocks only for materials it has
            smr.bones = new[] { head, hips, feet };
            var inst = new FFXU.Runtime.ClassicLibrary.Instance(root);
            inst.Parts.Add(new FFXU.Runtime.ClassicLibrary.Part(smr, mesh, default, 0u, 0, submeshModels: new[] { 0, 1, 2 }));
            return (root, inst, mesh);
        }

        private static Material? _skin;

        /// <summary>One material per submesh of a test figure (dropped again after each test).</summary>
        private static Material Skin => _skin ??= new Material(Shader.Find("Sprites/Default")!);

        [TearDown]
        public void DropSkin()
        {
            if (_skin != null) UnityEngine.Object.DestroyImmediate(_skin);
            _skin = null;
        }

        private static Transform Node(Transform parent, int element, Vector3 local)
        {
            var go = new GameObject("SkeletonNode_" + element);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = local;
            return go.transform;
        }

        private static readonly MaterialPropertyBlock Block = new();

        /// <summary>Whether the submesh of model <paramref name="id"/> is cut away (alpha-clipped) on <paramref name="instance"/>.</summary>
        private static bool Cut(FFXU.Runtime.ClassicLibrary.Instance instance, int id)
        {
            foreach (var part in instance.Parts)
            {
                var ids = part.SubmeshModels;
                for (int i = 0; i < ids.Length; i++)
                {
                    if (ids[i] != id) continue;
                    Block.Clear();
                    part.Renderer.GetPropertyBlock(Block, i);
                    return Block.HasFloat(Shader.PropertyToID("_AlphaThreshold")) && Block.GetFloat(Shader.PropertyToID("_AlphaThreshold")) >= FFXU.Runtime.HiddenParts.CutAll;
                }
            }
            return false;
        }

        private static void TearDown(FFXU.Runtime.UI.PartyPicker.PartyPickerStage stage, GameObject? root, Mesh? mesh)
        {
            stage.Dispose();
            if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
            if (root != null) UnityEngine.Object.DestroyImmediate(root);
        }

        [Test]
        public void AnAuronFigureCutsTheArmTheGameHides()
        {
            // Owner reports hiku05 (build 229): "Auron has 2 arms here? one inside sleeve, one outside", in both looks.
            // The chooser drew every model of c003; the game hides model 1 on a menu Auron (TkCh_Allocate, key 3).
            var stage = new FFXU.Runtime.UI.PartyPicker.PartyPickerStage();
            var (root, inst, mesh) = Figure("c003_test");
            try
            {
                stage.StageMemberForTest("c003", inst);
                Assert.That(stage.HiddenAppliedOf(0), Is.EqualTo(1UL << 1), "the figure hides model 1");
                Assert.IsTrue(Cut(inst, 1), "model 1 is cut away");
                Assert.IsFalse(Cut(inst, 0), "model 0 shows");
                Assert.IsFalse(Cut(inst, 2), "model 2 shows");
            }
            finally { TearDown(stage, root, mesh); }
        }

        [Test]
        public void APooledInstanceIsShownWholeAgainForAnotherCharacter()
        {
            // The cut is the instance's state, not the cell's: a model pooled from Auron's cell shows Tidus's model 1 again.
            var stage = new FFXU.Runtime.UI.PartyPicker.PartyPickerStage();
            var (root, inst, mesh) = Figure("c001_test");
            try
            {
                stage.StageMemberForTest("c003", inst);
                Assert.IsTrue(Cut(inst, 1));
                stage.StageMemberForTest("c001", inst);
                Assert.That(stage.HiddenAppliedOf(0), Is.EqualTo(0UL));
                Assert.IsFalse(Cut(inst, 1), "model 1 is shown again");
                stage.StageMemberForTest("c003", inst);
                Assert.IsTrue(Cut(inst, 1), "and cut again for Auron");
            }
            finally { TearDown(stage, root, mesh); }
        }

        [Test]
        public void APartyMemberStagedWholeGetsTheSameCutsAndReturnsWhole()
        {
            // The loading screen's party pool stages c001..c007 on their own skeletons, outside MenuFigure.Build: the
            // parts rule reaches it there too (LoadingView.StageAeon), and the model goes back to its pool whole.
            var (root, inst, mesh) = Figure("c003_loading");
            try
            {
                var hidden = new FFXU.Runtime.HiddenParts();
                ulong mask = FFXU.Runtime.UI.MenuFigure.StageParts(hidden, inst, "c003", "c003");
                Assert.That(mask, Is.EqualTo(1UL << 1), "Auron's model 1 is hidden here as in the chooser");
                Assert.IsTrue(Cut(inst, 1));
                Assert.IsFalse(Cut(inst, 0) || Cut(inst, 2));
                FFXU.Runtime.UI.MenuFigure.RestoreParts(hidden, inst, mask);
                Assert.IsFalse(Cut(inst, 0) || Cut(inst, 1) || Cut(inst, 2), "whole again for the pool");
                Assert.That(FFXU.Runtime.UI.MenuFigure.StageParts(hidden, inst, "c002", "c002"), Is.EqualTo(0UL), "Yuna: nothing to cut");
            }
            finally
            {
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                if (root != null) UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void PartsMaskFollowsTheFieldThenTheGame()
        {
            // A character in the room shows as the field shows it, whatever the menu rule is; one outside the room gets the
            // game's rule for a menu character; Rikku's claw hides her forearm on top of either.
            Assert.That(FFXU.Runtime.UI.MenuFigure.PartsMask(null, "c003", "c003", false), Is.EqualTo(1UL << 1), "menu Auron hides model 1");
            Assert.That(FFXU.Runtime.UI.MenuFigure.PartsMask(0UL, "c003", "c003", false), Is.EqualTo(0UL), "the room's Auron decides");
            Assert.That(FFXU.Runtime.UI.MenuFigure.PartsMask(1UL << 2, "c003", "c003", false), Is.EqualTo(1UL << 2));
            Assert.That(FFXU.Runtime.UI.MenuFigure.PartsMask(null, "c002", "c121", false), Is.EqualTo(0UL), "wedding Yuna hides nothing");
            Assert.That(FFXU.Runtime.UI.MenuFigure.PartsMask(null, "c007", "c007", true), Is.EqualTo(1UL << 1), "Rikku's claw");
            Assert.That(FFXU.Runtime.UI.MenuFigure.PartsMask(null, "c007", "c007", false), Is.EqualTo(0UL));
            Assert.That(FFXU.Runtime.HiddenParts.MenuDefault("c003"), Is.EqualTo(1UL << 1));
            Assert.That(FFXU.Runtime.HiddenParts.MenuDefault("c007"), Is.EqualTo(0UL), "key 7 shows model 1");
            Assert.That(FFXU.Runtime.HiddenParts.MenuDefault("c001"), Is.EqualTo(0UL));
        }
    }
}
