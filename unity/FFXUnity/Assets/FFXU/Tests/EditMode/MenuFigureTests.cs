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

        [Test]
        public void EveryPartyModelCutsWhatItsFieldCharacterHasHidden()
        {
            // Review (B511), the census's rule over all eight party models (c001-c008; c008 is Seymour's) on their own
            // model: what the game hides on the character in the room is what the figure cuts, nothing less and nothing
            // more, whatever the menu rule alone would have done (Auron's arm); with no character in the room, the game's
            // rule for a menu character (TkCh_Allocate: key 3 hides model 1; keys 7 and 0x1153 show it): Auron's arm only.
            string[] party = { "c001", "c002", "c003", "c004", "c005", "c006", "c007", "c008" };
            ulong[] fields = { 0UL, 1UL << 0, 1UL << 1, 1UL << 2, (1UL << 0) | (1UL << 5), (1UL << 1) | (1UL << 4) };
            foreach (string model in party)
            {
                ulong menu = string.Equals(model, "c003", StringComparison.OrdinalIgnoreCase) ? 1UL << 1 : 0UL;
                Assert.That(FFXU.Runtime.HiddenParts.MenuDefault(model), Is.EqualTo(menu), model);
                Assert.That(FFXU.Runtime.UI.MenuFigure.PartsMask(null, model, model, false), Is.EqualTo(menu), model + " outside the room");
                Assert.IsTrue(FFXU.Runtime.UI.MenuFigure.PartsAgree(null, model, model, false, menu, menu, false, 0UL, 0UL), model + " on the menu rule");
                Assert.IsFalse(FFXU.Runtime.UI.MenuFigure.PartsAgree(null, model, model, false, menu ^ 1UL, menu, false, 0UL, 0UL), model + " off the menu rule");
                foreach (ulong field in fields)
                {
                    Assert.That(FFXU.Runtime.UI.MenuFigure.PartsMask(field, model, model, false), Is.EqualTo(field), model + " in the room");
                    // the census agrees with a figure as cut as the field, and with no other
                    Assert.IsTrue(FFXU.Runtime.UI.MenuFigure.PartsAgree(field, model, model, false, field, field, true, field, field), model + " as the field");
                    Assert.IsFalse(FFXU.Runtime.UI.MenuFigure.PartsAgree(field, model, model, false, field ^ 1UL, field ^ 1UL, true, field, field),
                        model + " by another rule");
                    if ((field & (1UL << 1)) != 0UL)
                        Assert.IsFalse(FFXU.Runtime.UI.MenuFigure.PartsAgree(field, model, model, false, field, field & ~(1UL << 1), true, field, field),
                            model + " model 1 not cut on the figure");
                    Assert.IsFalse(FFXU.Runtime.UI.MenuFigure.PartsAgree(field, model, model, false, field, field | (1UL << 6), true, field, field | (1UL << 6)),
                        model + " a model the field shows, cut on the figure");
                }
            }
        }

        [Test]
        public void AnOutfitFigureIsNeverCutPartly()
        {
            // The outfits the menus can show (the wedding dress, the FFX-2 models) have other model ids than the
            // character's: the field's rule for them (lane B302) cuts all or nothing, so a part hidden on the character
            // never takes one piece off an outfit. Rikku's claw hides her forearm on her own model only (lane B482
            // collapses the bone on an outfit).
            ulong yunaBody = 0b101UL, rikkuBody = 0b111UL; // LowBodyPartMasks
            Assert.That(FFXU.Runtime.UI.MenuFigure.PartsMask(1UL << 1, "c002", "c121", false), Is.EqualTo(0UL), "one model hidden: nothing");
            Assert.That(FFXU.Runtime.UI.MenuFigure.PartsMask(1UL << 1, "c002", "x2_c001", false), Is.EqualTo(0UL));
            Assert.That(FFXU.Runtime.UI.MenuFigure.PartsMask(yunaBody, "c002", "c121", false), Is.EqualTo(ulong.MaxValue), "every body part: all");
            Assert.That(FFXU.Runtime.UI.MenuFigure.PartsMask(yunaBody, "c002", "x2_c001", false), Is.EqualTo(ulong.MaxValue));
            Assert.That(FFXU.Runtime.UI.MenuFigure.PartsMask(null, "c002", "c121", false), Is.EqualTo(0UL));
            Assert.That(FFXU.Runtime.UI.MenuFigure.PartsMask(0UL, "c007", "c007", true), Is.EqualTo(1UL << 1), "the claw hides her forearm");
            Assert.That(FFXU.Runtime.UI.MenuFigure.PartsMask(0UL, "c007", "x2_c026", true), Is.EqualTo(0UL));
            Assert.That(FFXU.Runtime.UI.MenuFigure.PartsMask(rikkuBody, "c007", "x2_c026", true), Is.EqualTo(ulong.MaxValue));
        }

        [Test]
        public void TheCensusNamesAFigureThatCutsAnotherPartThanItsRule()
        {
            // Review (B511): --picker-models' census (PartyPickerSelfTest) fails its run on this answer, so it must see a
            // figure whose cut is not what its rule says, or it guards nothing.
            var stage = new FFXU.Runtime.UI.PartyPicker.PartyPickerStage();
            var (root, inst, mesh) = Figure("c003_census");
            try
            {
                stage.StageMemberForTest("c003", inst);
                string differ = stage.PartsCensus(null, out int figures, out int agree, out int onMenuRule);
                Assert.That((figures, agree, onMenuRule), Is.EqualTo((1, 1, 1)), "Auron outside the room, on the menu rule: " + differ);
                Assert.That(differ, Is.Empty);
                // the figure's bookkeeping no longer says what its rule cut (a stale instance): the census names it
                var cells = (System.Array)typeof(FFXU.Runtime.UI.PartyPicker.PartyPickerStage)
                    .GetField("_cells", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(stage)!;
                object member = cells.GetValue(0)!;
                var hidden = member.GetType().GetField("HiddenApplied")!;
                ulong cut = (ulong)hidden.GetValue(member)!;
                hidden.SetValue(member, 0UL);
                differ = stage.PartsCensus(null, out figures, out agree, out onMenuRule);
                Assert.That((figures, agree), Is.EqualTo((1, 0)), "a figure cutting other parts than its rule");
                StringAssert.Contains("c003 figure none", differ);
                Assert.That(cut, Is.EqualTo(1UL << 1));
            }
            finally { TearDown(stage, root, mesh); }
        }

        private static FFXU.Runtime.ReserveIdle.Clip Idle(int kind) =>
            new FFXU.Runtime.ReserveIdle.Clip(1, 1, 30f, new float[FFXU.Runtime.ReserveIdle.Clip.Stride]) { Kind = kind };

        [Test]
        public void AnAuronFigureOnHisBattleIdleShowsTheArmInTheSleeve()
        {
            // Owner report hiku19 (build 243, B542): the chooser plays Auron's battle idle, on which his right arm hangs in
            // the sleeve (model 1); with the menu rule it drew the tucked arm (model 2) stiff across his chest beside an
            // empty sleeve. In a battle the game hides model 2 and shows model 1 (--selftest-pose: c003 0x31001 hidden 2).
            var stage = new FFXU.Runtime.UI.PartyPicker.PartyPickerStage();
            var (root, inst, mesh) = Figure("c003_battle");
            try
            {
                stage.StageMemberForTest("c003", inst, Idle(0));
                Assert.That(stage.HiddenAppliedOf(0), Is.EqualTo(1UL << 2), "the battle idle hides model 2");
                Assert.IsTrue(Cut(inst, 2), "the tucked arm is cut away");
                Assert.IsFalse(Cut(inst, 1), "the free arm in the sleeve shows");
                Assert.IsFalse(Cut(inst, 0));
                string differ = stage.PartsCensus(null, out int figures, out int agree, out _);
                Assert.That((figures, agree), Is.EqualTo((1, 1)), differ);
                // the field idle takes the field's pair again
                stage.StageMemberForTest("c003", inst, Idle(1));
                Assert.That(stage.HiddenAppliedOf(0), Is.EqualTo(1UL << 1), "the field idle hides model 1");
                Assert.IsTrue(Cut(inst, 1));
                Assert.IsFalse(Cut(inst, 2), "the arm tucked in the coat shows");
            }
            finally { TearDown(stage, root, mesh); }
        }

        [Test]
        public void EveryPartyFigureShowsTheGamesSubmeshesForThePoseItPlays()
        {
            // B542: the visible submesh set of each party model on each pose set equals the game's for its character there,
            // as --selftest-pose logged it (battle 34 and the field of devsave 82): in a battle c003 hides model 2, in the
            // field and its menus model 1; c001, c002 and c004-c008 hide none in either. No pose (the rest pose) keeps the
            // game's state. A part the room hides beyond the pose pair stays hidden on either pose.
            string[] party = { "c001", "c002", "c003", "c004", "c005", "c006", "c007", "c008" };
            foreach (string model in party)
            {
                bool auron = model == "c003";
                ulong battle = auron ? 1UL << 2 : 0UL, field = auron ? 1UL << 1 : 0UL;
                Assert.That(FFXU.Runtime.UI.MenuFigure.PartsMask(null, model, model, false, true), Is.EqualTo(battle), model + " battle idle");
                Assert.That(FFXU.Runtime.UI.MenuFigure.PartsMask(null, model, model, false, false), Is.EqualTo(field), model + " field idle");
                Assert.That(FFXU.Runtime.UI.MenuFigure.PartsMask(null, model, model, false, null), Is.EqualTo(field), model + " rest pose");
                // in the room: the field's state with the pose pair as the pose has it
                Assert.That(FFXU.Runtime.UI.MenuFigure.PartsMask(field, model, model, false, true), Is.EqualTo(battle), model + " in the room, battle idle");
                Assert.That(FFXU.Runtime.UI.MenuFigure.PartsMask(field | 1UL << 5, model, model, false, true), Is.EqualTo(battle | 1UL << 5),
                    model + " another hidden part stays");
                Assert.That(FFXU.Runtime.UI.MenuFigure.PartsMask(field, model, model, false, null), Is.EqualTo(field), model + " in the room, rest");
                // the census: a figure cut as its pose's rule agrees with the field, one cut as the field on a battle idle not
                Assert.IsTrue(FFXU.Runtime.UI.MenuFigure.PartsAgree(field, model, model, false, battle, battle, true, field, 0b111UL, true),
                    model + " battle figure beside the field");
                Assert.IsTrue(FFXU.Runtime.UI.MenuFigure.PartsAgree(field, model, model, false, field, field, true, field, 0b111UL, false),
                    model + " field figure beside the field");
                if (auron)
                {
                    Assert.IsFalse(FFXU.Runtime.UI.MenuFigure.PartsAgree(field, model, model, false, field, field, true, field, 0b111UL, true),
                        "Auron on his battle idle with the field's arms (the hiku19 figure)");
                    Assert.IsFalse(FFXU.Runtime.UI.MenuFigure.PartsAgree(field, model, model, false, battle, 0UL, true, field, 0b111UL, true),
                        "Auron's battle figure that cuts neither arm");
                }
            }
            // an outfit has its own ids: its rule is all or nothing and the pose pair does not reach it
            Assert.That(FFXU.Runtime.UI.MenuFigure.PartsMask(null, "c003", "c103", false, true), Is.EqualTo(0UL));
            // Rikku's claw on top of either pose
            Assert.That(FFXU.Runtime.UI.MenuFigure.PartsMask(null, "c007", "c007", true, true), Is.EqualTo(1UL << 1));
        }

        [Test]
        public void ThePartsRuleAllocatesNothing()
        {
            // Review B511: the chooser, the reserve portraits and the loading pool apply the parts rule at every pose,
            // because a member's hidden parts can change while the menu is open. It may not allocate.
            const ulong Low = 1UL << 0 | 1UL << 4;
            ulong lowBody = FFXU.Runtime.UI.MenuFigure.PartsMask(Low, "c001", "c101", false);
            var masks = new ulong[7];
            FFXU.Tests.Allocations.None("the parts rule", () =>
            {
                masks[5] = FFXU.Runtime.UI.MenuFigure.PartsMask(null, "c003", "c003", false, true);
                masks[6] = FFXU.Runtime.UI.MenuFigure.PartsMask(1UL << 1, "c003", "c003", false, false);
                masks[0] = FFXU.Runtime.UI.MenuFigure.PartsMask(null, "c003", "c003", false);
                masks[1] = FFXU.Runtime.UI.MenuFigure.PartsMask(1UL << 2, "c003", "c003", false);
                masks[2] = FFXU.Runtime.UI.MenuFigure.PartsMask(1UL << 1, "c002", "c121", false);
                masks[3] = FFXU.Runtime.UI.MenuFigure.PartsMask(0UL, "c007", "x2_c026", true);
                masks[4] = FFXU.Runtime.UI.MenuFigure.PartsMask(Low, "c001", "c101", false);
            });
            Assert.That(masks, Is.EqualTo(new[] { 1UL << 1, 1UL << 2, 0UL, 0UL, lowBody, 1UL << 2, 1UL << 1 }), "the rule still answers");
        }

    }
}
