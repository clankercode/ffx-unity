// FFXU (lane B185, hair): unit tests for Classic character-stencil ground-shadow rejection,
// coherent root-pinned cloth displacement retargeting, and Remastered party hair physics.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.Hair;
using FFXU.Runtime.Looks.ModelDetail;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public class HairLaneTests
    {
        private static string AssetPath(string relative) =>
            Path.Combine(Application.dataPath, "FFXU", relative);

        [TearDown]
        public void TearDown()
        {
            LiveLook.ResetForTest(classic: false, pinned: false);
            PartyHairSettings.ResetForTest();
        }

        [Test]
        public void GroundShadowCharacterStencilContractHoldsAcrossShaders()
        {
            string charSrc = File.ReadAllText(AssetPath("Runtime/Shaders/Resources/ClassicCharacter.shader"));
            string clothSrc = File.ReadAllText(AssetPath("Runtime/Shaders/Resources/ClassicCloth.shader"));
            string mapSrc = File.ReadAllText(AssetPath("Runtime/Shaders/Resources/ClassicMap.shader"));
            string gsSrc = File.ReadAllText(AssetPath("Runtime/Look/GroundShadows/Resources/FfxuGroundShadow.shader"));

            Assert.That(charSrc, Does.Contain("Ref 128").And.Contain("WriteMask 128"), "ClassicCharacter must mark character stencil bit 128");
            Assert.That(clothSrc, Does.Contain("Ref 128").And.Contain("WriteMask 128"), "ClassicCloth must mark character stencil bit 128");
            Assert.That(mapSrc, Does.Contain("Ref 0").And.Contain("WriteMask 128"), "ClassicMap must clear bit 128 without disturbing bit 64");
            Assert.That(gsSrc, Does.Contain("Ref 0").And.Contain("ReadMask 128").And.Contain("Comp Equal"), "FfxuGroundShadow must reject bit 128");
            Assert.That(gsSrc, Does.Contain("GroundShadowNoStencil"), "FfxuGroundShadow must provide fallback pass");

            var gsShader = Resources.Load<Shader>("FfxuGroundShadow");
            Assert.IsNotNull(gsShader, "FfxuGroundShadow shader must load from Resources");
            Assert.That(gsShader!.passCount, Is.GreaterThanOrEqualTo(2), "FfxuGroundShadow must compile both stencil and fallback passes");
        }

        [Test]
        public void UprightDisplacementMaskPinsRootAndRampsMonotonicallyToTallTips()
        {
            // Wakka c005 m0p4 pompadour cluster in glTF bind space (-Y is up): low cloth spans [-20.64, -19.00],
            // while high-detail c105 pompadour tips extend up to -21.80.
            var cMin = new Vector3(-1.24f, -20.64f, -0.80f);
            var cMax = new Vector3(1.24f, -19.00f, 1.53f);
            float rootY = -19.15f;
            float tipY = -21.80f;

            float atBandana = HighDetailClothRetarget.ComputeDisplacementMask(new Vector3(0f, -19.00f, -0.50f), cMin, cMax, true, rootY, tipY);
            float atRoot = HighDetailClothRetarget.ComputeDisplacementMask(new Vector3(0f, rootY, -0.50f), cMin, cMax, true, rootY, tipY);
            float lowerFront = HighDetailClothRetarget.ComputeDisplacementMask(new Vector3(0f, -19.60f, -0.80f), cMin, cMax, true, rootY, tipY);
            float midPompadour = HighDetailClothRetarget.ComputeDisplacementMask(new Vector3(0f, -20.45f, -0.90f), cMin, cMax, true, rootY, tipY);
            float tallTip = HighDetailClothRetarget.ComputeDisplacementMask(new Vector3(0f, -21.80f, -1.00f), cMin, cMax, true, rootY, tipY);
            float farStray = HighDetailClothRetarget.ComputeDisplacementMask(new Vector3(3.0f, -21.00f, 0.0f), cMin, cMax, true, rootY, tipY);

            Assert.That(atBandana, Is.EqualTo(0f), "bandana below root must be strictly anchored");
            Assert.That(atRoot, Is.EqualTo(0f), "bottom-front root must be strictly anchored");
            Assert.That(lowerFront, Is.LessThan(0.10f), "lower front right above bandana must not wobble like jelly");
            Assert.That(midPompadour, Is.GreaterThan(lowerFront));
            Assert.That(tallTip, Is.GreaterThan(midPompadour), "tall tips beyond low cloth must NOT be attenuated below mid");
            Assert.That(tallTip, Is.GreaterThan(0.85f), "tall pompadour tips should carry full smooth sway");
            Assert.That(farStray, Is.EqualTo(0f), "unrelated off-axis geometry must stay anchored");
        }

        [Test]
        public void HangingDisplacementMaskPinsScalpAndRampsDownwardToTips()
        {
            var cMin = new Vector3(-0.90f, -18.21f, 0.09f);
            var cMax = new Vector3(0.90f, -17.28f, 1.28f);
            float rootY = -18.09f;
            float tipY = -17.28f;

            float aboveRoot = HighDetailClothRetarget.ComputeDisplacementMask(new Vector3(0f, -18.20f, 0.6f), cMin, cMax, false, rootY, tipY);
            float midNape = HighDetailClothRetarget.ComputeDisplacementMask(new Vector3(0f, -17.70f, 0.6f), cMin, cMax, false, rootY, tipY);
            float tipNape = HighDetailClothRetarget.ComputeDisplacementMask(new Vector3(0f, -17.28f, 0.6f), cMin, cMax, false, rootY, tipY);
            float farBelow = HighDetailClothRetarget.ComputeDisplacementMask(new Vector3(0f, -15.50f, 0.6f), cMin, cMax, false, rootY, tipY);

            Assert.That(aboveRoot, Is.EqualTo(0f));
            Assert.That(midNape, Is.GreaterThan(0.10f).And.LessThan(0.50f));
            Assert.That(tipNape, Is.GreaterThan(0.95f));
            Assert.That(farBelow, Is.EqualTo(0f));
        }

        [Test]
        public void ClusterDisplacementShapingGuardsCompressionAndSoftClamps()
        {
            // Huge downward collapse (-2.5 along upright +Y growth axis) must be stopped at maxCompression (0.05)
            Vector3 collapsed = ClothView.ShapeClusterDisplacement(new Vector3(0f, -2.5f, 0f), Vector3.up, 0.32f, 0.05f);
            Assert.That(collapsed.y, Is.GreaterThanOrEqualTo(-0.051f), "upright hair must not squash down into skull/bandana");

            // Large lateral displacement (5.0 units) must saturate smoothly below maxDisp (0.32)
            Vector3 bigSide = ClothView.ShapeClusterDisplacement(new Vector3(5f, 0f, 0f), Vector3.up, 0.32f, 0.05f);
            Assert.That(bigSide.magnitude, Is.LessThan(0.32f).And.GreaterThan(0.25f));

            // Filter snaps immediately on camera cut and smooths otherwise
            Vector3 prev = new Vector3(0.3f, 0f, 0f);
            Vector3 target = new Vector3(-0.3f, 0f, 0f);
            Vector3 snapped = ClothView.FilterClusterDisplacement(prev, target, snap: true, response: 0.3f);
            Vector3 smoothed = ClothView.FilterClusterDisplacement(prev, target, snap: false, response: 0.3f);
            Assert.That(snapped, Is.EqualTo(target));
            Assert.That(smoothed.x, Is.GreaterThan(target.x).And.LessThan(prev.x));
        }

        [Test]
        public void PartyHairSettingsIsAlwaysOffInClassicAndProfilesCoverAllSevenPartyMembers()
        {
            LiveLook.ResetForTest(classic: false, pinned: false);
            PartyHairSettings.ResetForTest();
            Assert.IsTrue(PartyHairSettings.Enabled);

            LiveLook.ResetForTest(classic: true, pinned: false);
            Assert.IsFalse(PartyHairSettings.Enabled, "Remastered party hair must always be Off in Classic");

            LiveLook.ResetForTest(classic: false, pinned: false);
            PartyHairSettings.SetTestOverride(false);
            Assert.IsFalse(PartyHairSettings.Enabled);
            PartyHairSettings.ResetForTest();

            string[] party = { "c001", "c101", "c002", "c102", "c003", "c103", "c004", "c104", "c005", "c105", "c006", "c106", "c007", "c107", "c002>c102" };
            foreach (string id in party)
                Assert.IsNotNull(PartyHairProfile.ForModel(id), $"expected party hair profile for {id}");
            Assert.IsNull(PartyHairProfile.ForModel("c008"));
            Assert.IsNull(PartyHairProfile.ForModel("m001"));
            Assert.IsNull(PartyHairProfile.ForModel("n001"));
        }

        [Test]
        public void PartyHairWeightsPinScalpAndBandanaWhileMovingTipsSmoothly()
        {
            // Yuna hanging bob
            var yunaHead = new Vector3(0f, -15.29f, -0.03f);
            Vector4 crownW = PartyHairMeshPrep.ComputeVertexWeights(new Vector3(0f, -16.40f, 0.1f), yunaHead, -16.47f, -13.65f, PartyHairProfile.Yuna);
            Vector4 backTipW = PartyHairMeshPrep.ComputeVertexWeights(new Vector3(0f, -13.70f, 0.9f), yunaHead, -16.47f, -13.65f, PartyHairProfile.Yuna);
            Vector4 leftTipW = PartyHairMeshPrep.ComputeVertexWeights(new Vector3(0.85f, -13.90f, 0.0f), yunaHead, -16.47f, -13.65f, PartyHairProfile.Yuna);

            Assert.That(crownW.x + crownW.y + crownW.z + crownW.w, Is.EqualTo(0f), "Yuna top scalp crown must stay pinned");
            Assert.That(backTipW.x, Is.GreaterThan(0.45f), "Yuna back bob tips must drive primarily from Back chain");
            Assert.That(leftTipW.y, Is.GreaterThan(0.45f), "Yuna left side tips must drive primarily from Left chain");

            // Wakka upright pompadour
            var wakkaHead = new Vector3(0f, -17.99f, 0.22f);
            Vector4 bandanaW = PartyHairMeshPrep.ComputeVertexWeights(new Vector3(0f, -19.00f, -0.6f), wakkaHead, -21.80f, -17.28f, PartyHairProfile.Wakka);
            Vector4 tipW = PartyHairMeshPrep.ComputeVertexWeights(new Vector3(0f, -21.75f, -0.8f), wakkaHead, -21.80f, -17.28f, PartyHairProfile.Wakka);
            Assert.That(bandanaW.x + bandanaW.y + bandanaW.z + bandanaW.w, Is.EqualTo(0f), "Wakka bottom-front at bandana must stay pinned");
            Assert.That(tipW.w, Is.GreaterThan(0.50f), "Wakka pompadour top tips should move smoothly with Front/Top chain");
        }

        [Test]
        public void PartyHairSolverIsStableAcrossSpeedsPausesSnapsAndEnforcesCollisions()
        {
            var profile = PartyHairProfile.Yuna;
            var back = profile.Chains[0];
            var st = default(HairChainState);

            var headCenter = new Vector3(0f, 15.0f, 0f);
            var root = new Vector3(0f, 15.7f, 0.55f);
            var restTip = new Vector3(0f, 13.7f, 0.90f);
            var colliders = new HairColliders(
                headCenter, profile.HeadColliderRadius,
                hasShoulders: true,
                chestCenter: new Vector3(0f, 12.8f, 0f),
                leftShoulder: new Vector3(-2.0f, 12.8f, 0f),
                rightShoulder: new Vector3(2.0f, 12.8f, 0f),
                shoulderRadius: profile.ShoulderColliderRadius);

            // First frame snaps to zero displacement
            Vector3 dInit = PartyHairSolver.StepChain(ref st, back, root, restTip, Vector3.zero, colliders, 1f / 60f, 0.0, 0, snap: true);
            Assert.That(dInit, Is.EqualTo(Vector3.zero));

            // Walk forward along -Z -> back hair trails opposite (+Z) smoothly
            Vector3 walkVel = new Vector3(0f, 0f, -12f);
            Vector3 dWalk = Vector3.zero;
            for (int f = 0; f < 20; f++)
                dWalk = PartyHairSolver.StepChain(ref st, back, root, restTip, walkVel, colliders, 1f / 60f, f / 60.0, 0, snap: false);
            Assert.That(dWalk.z, Is.GreaterThan(0.05f), "Yuna back hair should trail behind forward movement");
            Assert.That(dWalk.magnitude, Is.LessThanOrEqualTo(back.MaxDisplacement + 0.05f));

            // Paused (gameDt == 0) holds state without drifting
            Vector3 dPaused = PartyHairSolver.StepChain(ref st, back, root, restTip, walkVel, colliders, 0f, 1.0, 0, snap: false);
            Assert.That(Vector3.Distance(dPaused, dWalk), Is.LessThan(1e-4f), "paused game clock must freeze hair motion");

            // High speed x4 (gameDt = 4/30s = 0.133s) stays finite and bounded
            for (int f = 0; f < 30; f++)
            {
                Vector3 dFast = PartyHairSolver.StepChain(ref st, back, root, restTip, new Vector3(15f, 0f, -15f), colliders, 4f / 30f, 2.0 + f * (4.0 / 30.0), 0, snap: false);
                Assert.IsTrue(float.IsFinite(dFast.x) && float.IsFinite(dFast.y) && float.IsFinite(dFast.z));
                Assert.That(dFast.magnitude, Is.LessThanOrEqualTo(back.MaxDisplacement + 0.25f));
            }

            // Camera cut / teleport (> 10 units) snaps immediately to zero
            Vector3 teleportedRoot = root + new Vector3(50f, 0f, 0f);
            Vector3 teleportedTip = restTip + new Vector3(50f, 0f, 0f);
            Vector3 dCut = PartyHairSolver.StepChain(ref st, back, teleportedRoot, teleportedTip, Vector3.zero, colliders, 1f / 60f, 10.0, 0, snap: false);
            Assert.That(dCut, Is.EqualTo(Vector3.zero), "teleport/cut must snap hair cleanly to rest");

            // Head & shoulder collision pushes penetrating points strictly outside
            Vector3 insideHead = headCenter + new Vector3(0.2f, 0.1f, -0.2f);
            Assert.IsTrue(PartyHairSolver.ResolveAllCollisions(ref insideHead, colliders, isUpright: false));
            Assert.That(Vector3.Distance(insideHead, headCenter), Is.GreaterThanOrEqualTo(colliders.HeadRadius - 1e-4f));

            Vector3 insideShoulder = new Vector3(-1.5f, 12.8f, 0.2f);
            Assert.IsTrue(PartyHairSolver.ResolveAllCollisions(ref insideShoulder, colliders, isUpright: false));
            Assert.That(Vector3.Distance(insideShoulder, new Vector3(-1.5f, 12.8f, 0f)), Is.GreaterThanOrEqualTo(colliders.ShoulderRadius - 1e-4f));
        }

        [Test]
        public void PartyHairSolverIsFramerateIndependentAcross30_60_144Fps()
        {
            static Vector3 SimulateFor(int fps)
            {
                var profile = PartyHairProfile.Yuna;
                var back = profile.Chains[0];
                var st = default(HairChainState);
                var headCenter = new Vector3(0f, 15.0f, 0f);
                var root = new Vector3(0f, 15.7f, 0.55f);
                var restTip = new Vector3(0f, 13.7f, 0.90f);
                var colliders = new HairColliders(headCenter, profile.HeadColliderRadius, false, Vector3.zero, Vector3.zero, Vector3.zero, 0f);
                float dt = 1f / fps;
                PartyHairSolver.StepChain(ref st, back, root, restTip, Vector3.zero, colliders, dt, 0.0, 0, snap: true);
                Vector3 d = Vector3.zero;
                int frames = Mathf.RoundToInt(0.5f * fps);
                for (int i = 1; i <= frames; i++)
                    d = PartyHairSolver.StepChain(ref st, back, root, restTip, new Vector3(0f, 0f, -10f), colliders, dt, i * (double)dt, 0, snap: false);
                return d;
            }

            Vector3 d30 = SimulateFor(30);
            Vector3 d60 = SimulateFor(60);
            Vector3 d144 = SimulateFor(144);

            Assert.That(d60.z, Is.GreaterThan(0.15f), "spring swing should accumulate substantial lag under motion");
            Assert.That(Vector3.Distance(d30, d60), Is.LessThan(0.05f), "30 fps and 60 fps trajectories must match");
            Assert.That(Vector3.Distance(d60, d144), Is.LessThan(0.05f), "60 fps and 144 fps trajectories must match");
        }

        [Test]
        public void PartyHairSolverNeverPushesRestTipOutwardAtRest()
        {
            var profile = PartyHairProfile.Tidus;
            var back = profile.Chains[0];
            var st = default(HairChainState);
            var headCenter = new Vector3(0f, 16f, 0f);
            var root = new Vector3(0f, 16.5f, 0.4f);
            // Tip centroid sits inside head collider radius at rest
            var restTip = headCenter + new Vector3(0f, 0.1f, 0.5f);
            var colliders = new HairColliders(headCenter, 1.0f, false, Vector3.zero, Vector3.zero, Vector3.zero, 0f);
            PartyHairSolver.StepChain(ref st, back, root, restTip, Vector3.zero, colliders, 1f / 60f, 0.0, 0, snap: true);
            Vector3 d = PartyHairSolver.StepChain(ref st, back, root, restTip, Vector3.zero, colliders, 1f / 60f, 1.0 / 60.0, 0, snap: false);
            Assert.That(d.magnitude, Is.LessThan(0.15f), "rest tip inside collider must not pop outward at rest");
        }

        [Test]
        public void ClusterFilterBridgesMultiUpdateGapsAtHighSpeeds()
        {
            // review B185: at x2/x4 (or a hitch) two or more game updates land between drawn frames; the filter must
            // keep smoothing across that gap instead of snapping to the raw PS2 displacement every frame.
            Assert.That(ClothView.ClusterFilterSteps(true, 100, 101), Is.EqualTo(1));
            Assert.That(ClothView.ClusterFilterSteps(true, 100, 102), Is.EqualTo(2), "x2: two updates per frame");
            Assert.That(ClothView.ClusterFilterSteps(true, 100, 104), Is.EqualTo(4), "x4: four updates per frame");
            Assert.That(ClothView.ClusterFilterSteps(false, 0, 104), Is.EqualTo(0), "never stepped: snap");
            Assert.That(ClothView.ClusterFilterSteps(true, 104, 100), Is.EqualTo(0), "clock went back: snap");
            Assert.That(ClothView.ClusterFilterSteps(true, 100, 100 + ClothView.MaxClusterFilterGap + 1), Is.EqualTo(0));

            // Four single-update steps and one four-update step reach the same filtered value.
            Vector3 target = new Vector3(0.3f, 0f, 0f);
            Vector3 stepped = Vector3.zero;
            for (int i = 0; i < 4; i++)
                stepped = ClothView.FilterClusterDisplacement(stepped, target, false, ClothView.ClusterFilterResponse(0.3f, 1));
            Vector3 once = ClothView.FilterClusterDisplacement(Vector3.zero, target, false, ClothView.ClusterFilterResponse(0.3f, 4));
            Assert.That((stepped - once).magnitude, Is.LessThan(1e-5f));
            Assert.That(once.x, Is.LessThan(target.x), "a four-update gap still smooths, never snaps");
        }

        [Test]
        public void ClusterFilterStateResetsWhenTheSlotIsReRented()
        {
            object first = new object(), second = new object();
            Assert.That(ClothView.ClusterFilterKeepsState(true, first, first), Is.True);
            Assert.That(ClothView.ClusterFilterKeepsState(true, first, second), Is.False, "another model on the slot");
            Assert.That(ClothView.ClusterFilterKeepsState(false, first, first), Is.False);
            Assert.That(ClothView.ClusterFilterKeepsState(true, null, second), Is.False);
        }

        [Test]
        public void PartyHairMeshPrepPinsCurvedFringeRootsBelowHighPonytail()
        {
            // Lane B198: reproduce the Rikku c007 geometry class — high ponytail crown (-16.54) far above a curved
            // forehead-to-temple fringe (-15.63..-15.26) welded to the opaque head scalp. Every hairline root vertex
            // must receive strictly 0 weight while the hanging fringe tips sway smoothly.
            var headPos = new Vector3(0f, -14.32f, 0.18f);
            var verts = new List<Vector3>();
            var bws = new List<BoneWeight>();
            var opaqueTris = new List<int>();
            var hairTris = new List<int>();
            var bwHead = new BoneWeight { boneIndex0 = 0, weight0 = 1f };

            // Submesh 0: opaque head dome + forehead arch (Y in [-15.85, -14.10]).
            var hairlinePts = new[]
            {
                new Vector3(-0.68f, -15.26f, -0.23f),
                new Vector3(-0.56f, -15.46f, -0.31f),
                new Vector3(-0.32f, -15.57f, -0.39f),
                new Vector3( 0.00f, -15.63f, -0.41f),
                new Vector3( 0.32f, -15.57f, -0.39f),
                new Vector3( 0.56f, -15.46f, -0.31f),
                new Vector3( 0.68f, -15.26f, -0.23f),
            };
            int opStart = verts.Count;
            for (int i = 0; i < hairlinePts.Length; i++) { verts.Add(hairlinePts[i]); bws.Add(bwHead); }
            verts.Add(new Vector3(0f, -15.85f, 0.20f)); bws.Add(bwHead); // crown
            verts.Add(new Vector3(0f, -15.84f, 0.75f)); bws.Add(bwHead); // back skull
            for (int i = 0; i < hairlinePts.Length - 1; i++)
            {
                opaqueTris.Add(opStart + i); opaqueTris.Add(opStart + i + 1); opaqueTris.Add(opStart + hairlinePts.Length);
            }

            // Submesh 1: alpha-masked hair containing:
            // (A) High ponytail extending up to Y = -16.54 (0.91 units above the forehead hairline!).
            int ponyBase = verts.Count;
            for (int row = 0; row < 4; row++)
            {
                float frac = row / 3f;
                for (int col = 0; col < 8; col++)
                {
                    float x = -0.35f + 0.10f * col;
                    float y = Mathf.Lerp(-15.84f, -16.54f, frac);
                    float z = Mathf.Lerp(0.75f, 1.35f, frac);
                    verts.Add(new Vector3(x, y, z));
                    bws.Add(bwHead);
                }
            }
            AddGridTriangles(hairTris, ponyBase, 4, 8);

            // (B) Curved forehead-to-temple fringe welded along hairlinePts, hanging down 1.1 units.
            int fringeStart = verts.Count;
            var fringeRootIndices = new List<int>();
            var fringeTipIndices = new List<int>();
            for (int row = 0; row < 4; row++)
            {
                float frac = row / 3f;
                for (int col = 0; col < hairlinePts.Length; col++)
                {
                    Vector3 r = hairlinePts[col];
                    Vector3 p = new Vector3(r.x * (1f + 0.15f * frac), r.y + 1.05f * frac, r.z - 0.35f * frac);
                    int vi = verts.Count;
                    verts.Add(p);
                    bws.Add(bwHead);
                    if (row == 0) fringeRootIndices.Add(vi);
                    if (row == 3) fringeTipIndices.Add(vi);
                }
            }
            AddGridTriangles(hairTris, fringeStart, 4, hairlinePts.Length);

            var mesh = BuildSyntheticMesh(verts, bws, new[] { opaqueTris.ToArray(), hairTris.ToArray() }, new[] { headPos });
            var mats = BuildSyntheticMaterials(new[] { false, true });
            try
            {
                var prepared = PartyHairMeshPrep.Prepare(mesh, mats, null, PartyHairProfile.Rikku, mutateInPlace: false, out var info);
                try
                {
                    Assert.IsNotNull(info, "Rikku synthetic mesh must produce PartyHairMeshInfo");
                    var uv4 = new List<Vector2>();
                    var uv5 = new List<Vector2>();
                    prepared.GetUVs(4, uv4);
                    prepared.GetUVs(5, uv5);
                    Assert.AreEqual(verts.Count, uv4.Count);

                    foreach (int ri in fringeRootIndices)
                    {
                        float w = uv4[ri].x + uv4[ri].y + uv5[ri].x + uv5[ri].y;
                        Assert.That(w, Is.EqualTo(0f), $"fringe hairline root vert {ri} at {verts[ri]} must stay strictly pinned");
                    }

                    float maxTipW = 0f;
                    foreach (int ti in fringeTipIndices)
                    {
                        float w = uv4[ti].x + uv4[ti].y + uv5[ti].x + uv5[ti].y;
                        if (w > maxTipW) maxTipW = w;
                    }
                    Assert.That(maxTipW, Is.GreaterThan(0.50f), "fringe free tips must retain smooth sway");
                }
                finally
                {
                    if (!ReferenceEquals(prepared, mesh)) UnityEngine.Object.DestroyImmediate(prepared);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(mesh);
                for (int i = 0; i < mats.Length; i++) UnityEngine.Object.DestroyImmediate(mats[i]);
            }
        }

        [Test]
        public void PartyHairMeshPrepPinsOuterCurvedCardsAndExcludesEyelashesSeamsCollars()
        {
            // Lane B198: outer-layer curved hanging fringe (not touching opaque head), upward crown spike,
            // tiny eyelash card on the eye plane, collar fringe below head bone, and a bone-seam triangle.
            var headPos = new Vector3(0f, -15.30f, 0.0f);
            var neckPos = new Vector3(0f, -13.50f, 0.0f);
            var verts = new List<Vector3>();
            var bws = new List<BoneWeight>();
            var opaqueTris = new List<int>();
            var hairTris = new List<int>();
            var bwHead = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
            var bwNeck = new BoneWeight { boneIndex0 = 1, weight0 = 1f };

            // Submesh 0: opaque skull box around Y=[-16.10, -14.80]
            int opStart = verts.Count;
            for (int ix = -1; ix <= 1; ix++)
            for (int iz = -1; iz <= 1; iz++)
            {
                verts.Add(new Vector3(ix * 0.6f, -16.10f, iz * 0.6f)); bws.Add(bwHead);
                verts.Add(new Vector3(ix * 0.6f, -15.00f, iz * 0.6f)); bws.Add(bwHead);
            }
            for (int i = 0; i < 6; i++) { opaqueTris.Add(opStart + i); opaqueTris.Add(opStart + i + 1); opaqueTris.Add(opStart + i + 2); }

            // (A) Wide curved outer-layer hanging fringe (not touching opaque head, d >= 0.08): curves down 0.35 at temples!
            int outerStart = verts.Count;
            var outerRoots = new List<int>();
            var outerTips = new List<int>();
            for (int row = 0; row < 4; row++)
            {
                float frac = row / 3f;
                for (int col = 0; col < 7; col++)
                {
                    float x = -0.60f + 0.20f * col;
                    float archY = -15.95f + 0.35f * (x / 0.60f) * (x / 0.60f);
                    int vi = verts.Count;
                    verts.Add(new Vector3(x, archY + 1.10f * frac, -0.78f - 0.10f * frac));
                    bws.Add(bwHead);
                    if (row == 0) outerRoots.Add(vi);
                    if (row == 3) outerTips.Add(vi);
                }
            }
            AddGridTriangles(hairTris, outerStart, 4, 7);

            // (B) Upward crown spike sticking above opaque skull (-16.10 -> -16.85), bottom near skull, top free.
            int spikeStart = verts.Count;
            var spikeRoots = new List<int>();
            var spikeTips = new List<int>();
            for (int row = 0; row < 4; row++)
            {
                float frac = row / 3f;
                for (int col = 0; col < 3; col++)
                {
                    int vi = verts.Count;
                    verts.Add(new Vector3(-0.15f + 0.15f * col, Mathf.Lerp(-16.05f, -16.85f, frac), 0.10f + 0.20f * frac));
                    bws.Add(bwHead);
                    if (row == 0) spikeRoots.Add(vi);
                    if (row == 3) spikeTips.Add(vi);
                }
            }
            AddGridTriangles(hairTris, spikeStart, 4, 3);

            // (C) Tiny eyelash card on eye plane (h = 0.06, Z = -0.90) -> must stay strictly 0!
            int lashStart = verts.Count;
            var lashVerts = new List<int>();
            for (int row = 0; row < 2; row++)
            for (int col = 0; col < 3; col++)
            {
                lashVerts.Add(verts.Count);
                verts.Add(new Vector3(0.15f + 0.08f * col, -15.25f + 0.06f * row, -0.90f));
                bws.Add(bwHead);
            }
            AddGridTriangles(hairTris, lashStart, 2, 3);

            // (D) Collar fringe strictly below head bone (Y = [-13.90, -13.45]) -> must stay strictly 0!
            int collarStart = verts.Count;
            var collarVerts = new List<int>();
            for (int row = 0; row < 3; row++)
            for (int col = 0; col < 4; col++)
            {
                collarVerts.Add(verts.Count);
                verts.Add(new Vector3(-0.45f + 0.30f * col, -13.90f + 0.22f * row, -0.50f));
                bws.Add(bwHead);
            }
            AddGridTriangles(hairTris, collarStart, 3, 4);

            // (E) Bone-seam card: bottom row weighted to neckBone, upper rows weighted to headBone -> seam vertices stay pinned!
            int seamStart = verts.Count;
            var seamHeadVerts = new List<int>();
            for (int row = 0; row < 3; row++)
            for (int col = 0; col < 3; col++)
            {
                int vi = verts.Count;
                verts.Add(new Vector3(-0.30f + 0.30f * col, -15.40f + 0.45f * row, 0.75f));
                bws.Add(row == 2 ? bwNeck : bwHead);
                if (row == 1) seamHeadVerts.Add(vi);
            }
            AddGridTriangles(hairTris, seamStart, 3, 3);

            var mesh = BuildSyntheticMesh(verts, bws, new[] { opaqueTris.ToArray(), hairTris.ToArray() }, new[] { headPos, neckPos });
            var mats = BuildSyntheticMaterials(new[] { false, true });
            try
            {
                var prepared = PartyHairMeshPrep.Prepare(mesh, mats, null, PartyHairProfile.Yuna, mutateInPlace: false, out var info);
                try
                {
                    Assert.IsNotNull(info);
                    var uv4 = new List<Vector2>();
                    var uv5 = new List<Vector2>();
                    prepared.GetUVs(4, uv4);
                    prepared.GetUVs(5, uv5);

                    float WeightAt(int vi) => uv4[vi].x + uv4[vi].y + uv5[vi].x + uv5[vi].y;

                    foreach (int ri in outerRoots)
                        Assert.That(WeightAt(ri), Is.EqualTo(0f), $"curved outer fringe root {ri} at {verts[ri]} must be 0");
                    float outerTipMax = 0f;
                    foreach (int ti in outerTips) outerTipMax = Mathf.Max(outerTipMax, WeightAt(ti));
                    Assert.That(outerTipMax, Is.GreaterThan(0.50f), "curved outer fringe tips must move");

                    foreach (int ri in spikeRoots)
                        Assert.That(WeightAt(ri), Is.EqualTo(0f), $"upward spike base {ri} must be 0");
                    float spikeTipMax = 0f;
                    foreach (int ti in spikeTips) spikeTipMax = Mathf.Max(spikeTipMax, WeightAt(ti));
                    Assert.That(spikeTipMax, Is.GreaterThan(0.45f), "upward spike tips must move");

                    foreach (int li in lashVerts)
                        Assert.That(WeightAt(li), Is.EqualTo(0f), "eyelash card must never move with hair");
                    foreach (int ci in collarVerts)
                        Assert.That(WeightAt(ci), Is.EqualTo(0f), "collar below head must never move with hair");
                    foreach (int si in seamHeadVerts)
                        Assert.That(WeightAt(si), Is.EqualTo(0f), "head vertices bordering a non-head bone triangle must stay pinned");
                }
                finally
                {
                    if (!ReferenceEquals(prepared, mesh)) UnityEngine.Object.DestroyImmediate(prepared);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(mesh);
                for (int i = 0; i < mats.Length; i++) UnityEngine.Object.DestroyImmediate(mats[i]);
            }
        }

        [Test]
        public void AllFourteenPartyModelsPinEveryStrandRootOnRealGlbs()
        {
            string? dir = Environment.GetEnvironmentVariable("FFXU_HD_CENSUS_DIR");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                Assert.Ignore("set FFXU_HD_CENSUS_DIR to an import cache chr folder holding c001..c007 and c101..c107");

            string[] models =
            {
                "c001", "c002", "c003", "c004", "c005", "c006", "c007",
                "c101", "c102", "c103", "c104", "c105", "c106", "c107",
            };

            foreach (string id in models)
            {
                string path = Path.Combine(dir!, id + ".glb");
                Assert.IsTrue(File.Exists(path), $"missing {path}");
                var profile = PartyHairProfile.ForModel(id);
                Assert.IsNotNull(profile, $"profile for {id}");

                var mesh = PartyHairRootsSelfTest.LoadGlbPrimaryMeshForTest(path, out var mats, out var clothMask);
                try
                {
                    var prepared = PartyHairMeshPrep.Prepare(mesh, mats, clothMask, profile!, mutateInPlace: false, out var info);
                    try
                    {
                        Assert.IsNotNull(info, $"{id}: expected PartyHairMeshInfo");
                        var uv4 = new List<Vector2>();
                        var uv5 = new List<Vector2>();
                        prepared.GetUVs(4, uv4);
                        prepared.GetUVs(5, uv5);

                        Matrix4x4 inv = prepared.bindposes[info!.HeadUnityBone].inverse;
                        Vector3 headPos = new Vector3(inv.m03, inv.m13, inv.m23);
                        var strands = PartyHairMeshPrep.AnalyzeStrands(
                            prepared, mats, clothMask, info.HeadUnityBone, headPos,
                            info.HairSubmeshes, profile!, out _, out _, out _);
                        Assert.That(strands.Count, Is.GreaterThan(0), $"{id}: expected hair strands");

                        float maxRootW = 0f, maxTipW = 0f, frontMaxRootW = 0f, frontMaxTipW = 0f;
                        int rootCount = 0;
                        foreach (var st in strands)
                        {
                            foreach (int ri in st.RootVertices)
                            {
                                float w = uv4[ri].x + uv4[ri].y + uv5[ri].x + uv5[ri].y;
                                if (w > maxRootW) maxRootW = w;
                                if (st.IsFront && w > frontMaxRootW) frontMaxRootW = w;
                                rootCount++;
                            }
                            foreach (int ti in st.TipVertices)
                            {
                                float w = uv4[ti].x + uv4[ti].y + uv5[ti].x + uv5[ti].y;
                                if (w > maxTipW) maxTipW = w;
                                if (st.IsFront && w > frontMaxTipW) frontMaxTipW = w;
                            }
                        }

                        TestContext.WriteLine(
                            $"{id} ({profile!.Key}): strands={strands.Count} rootVerts={rootCount} maxRootW={maxRootW:F4} maxTipW={maxTipW:F3} frontRootW={frontMaxRootW:F4} frontTipW={frontMaxTipW:F3}");
                        Assert.That(maxRootW, Is.EqualTo(0f), $"{id}: every hair strand root vertex must have strictly 0 weight");
                        Assert.That(maxTipW, Is.GreaterThanOrEqualTo(0.45f), $"{id}: hair tips must still sway");
                        if (id == "c007" || id == "c107")
                        {
                            Assert.That(frontMaxRootW, Is.EqualTo(0f), $"{id}: Rikku fringe roots must be strictly 0");
                            Assert.That(frontMaxTipW, Is.GreaterThan(0.50f), $"{id}: Rikku fringe tips must still move");
                        }
                    }
                    finally
                    {
                        if (!ReferenceEquals(prepared, mesh)) UnityEngine.Object.DestroyImmediate(prepared);
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(mesh);
                    for (int i = 0; i < mats.Length; i++) if (mats[i] != null) UnityEngine.Object.DestroyImmediate(mats[i]);
                }
            }
        }

        private static void AddGridTriangles(List<int> tris, int start, int rows, int cols)
        {
            for (int r = 0; r < rows - 1; r++)
            for (int c = 0; c < cols - 1; c++)
            {
                int i0 = start + r * cols + c;
                int i1 = i0 + 1;
                int i2 = i0 + cols;
                int i3 = i2 + 1;
                tris.Add(i0); tris.Add(i2); tris.Add(i1);
                tris.Add(i1); tris.Add(i2); tris.Add(i3);
            }
        }

        private static Mesh BuildSyntheticMesh(List<Vector3> verts, List<BoneWeight> bws, int[][] subTris, Vector3[] bonePositions)
        {
            var mesh = new Mesh { name = "SyntheticPartyHair" };
            mesh.SetVertices(verts);
            mesh.boneWeights = bws.ToArray();
            var binds = new Matrix4x4[bonePositions.Length];
            for (int i = 0; i < bonePositions.Length; i++)
                binds[i] = Matrix4x4.Translate(-bonePositions[i]);
            mesh.bindposes = binds;
            mesh.subMeshCount = subTris.Length;
            for (int s = 0; s < subTris.Length; s++)
                mesh.SetTriangles(subTris[s], s);
            return mesh;
        }

        private static Material[] BuildSyntheticMaterials(bool[] alphaMasked)
        {
            var shader = Resources.Load<Shader>("ClassicCharacter") ?? Shader.Find("FFXU/Classic/Character");
            Assert.IsNotNull(shader, "ClassicCharacter shader must load");
            var mats = new Material[alphaMasked.Length];
            for (int i = 0; i < alphaMasked.Length; i++)
            {
                mats[i] = new Material(shader!);
                mats[i].SetFloat("_AlphaThreshold", alphaMasked[i] ? 0.5f : 0f);
            }
            return mats;
        }
    }
}
