#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.Hair;
using FFXU.Runtime.Looks.ModelDetail;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public class HairSurfaceTests
    {
        private static HairSurface.Part Card(bool cloth)
        {
            var v = new[] { new Vector3(-.5f,0,.8f), new Vector3(.5f,0,.8f), new Vector3(.2f,1,.8f) };
            var n = new[] { v[0].normalized, v[1].normalized, Vector3.forward };
            var skin = new BoneWeight { boneIndex0 = 0, weight0 = 1 };
            var uv = new Vector4[]?[8];
            uv[0] = new[] { Vector4.zero, new Vector4(1,0,0,0), Vector4.one };
            uv[4] = new[] { new Vector4(1,0,0,0), new Vector4(1,0,0,0), new Vector4(1,0,0,0) };
            uv[5] = new Vector4[3];
            if (cloth)
            {
                for (int i = 0; i < 3; i++) { n[i] = -n[i]; uv[0]![i].y += .25f; }
            }
            var colors = new[] { new Color32(26,26,26,255), new Color32(255,255,255,255), new Color32(255,255,255,255) };
            var data = new LoopSubdivider.MeshSnapshot("card", v, n, Array.Empty<Vector4>(), colors,
                new[] { skin, skin, skin }, new[] { Matrix4x4.identity }, uv, new[] { new[] { 0,1,2 } },
                Array.Empty<LoopSubdivider.BlendShapeData>(), new[] { cloth }, null);
            return new HairSurface.Part(data, new[] { 0 }, cloth ? new HashSet<int> { 0 } : new HashSet<int>());
        }

        [Test]
        public void ClothPinWinsAcrossRenderersAndMidpointRoundsWithoutWeldingTextureCorners()
        {
            var info = new PartyHairMeshInfo(PartyHairProfile.Yuna, 0, Matrix4x4.identity, Vector3.zero,
                Array.Empty<Vector3>(), Array.Empty<Vector3>(), new[] { 0 }, 3);
            var pair = HairSurface.Build(new[] { Card(false), Card(true) }, info);
            Assert.AreEqual(6, pair[0].Vertices.Length);
            Assert.AreEqual(12, pair[0].SubmeshIndices[0].Length);
            Assert.Greater(pair[0].Vertices[3].z, .8f);
            Assert.AreEqual(pair[0].Vertices, pair[1].Vertices);
            Assert.AreEqual(pair[0].Uvs[4], pair[1].Uvs[4]);
            Assert.AreEqual(Vector4.zero, pair[0].Uvs[4]![0]);
            Assert.AreEqual(.5f, pair[1].Uvs[4]![3].x);
            Assert.AreEqual(.25f, pair[1].Uvs[0]![3].y - pair[0].Uvs[0]![3].y);
            Assert.AreEqual(1f, pair[0].BoneWeights![3].weight0);
        }

        [Test]
        public void InterpolatedTransferPinFixesBothCopiesOfTheEdgeButNotItsFreeEnd()
        {
            var transfer = Card(false);
            transfer.Acquired.Add(0);
            transfer.Data.Uvs[2] = new[] { Vector4.zero, new Vector4(1, .0015f, 0, 0), Vector4.one };
            var info = new PartyHairMeshInfo(PartyHairProfile.Rikku, 0, Matrix4x4.identity, Vector3.zero,
                Array.Empty<Vector3>(), Array.Empty<Vector3>(), new[] { 0 }, 3);
            var pair = HairSurface.Build(new[] { Card(false), transfer }, info);
            Assert.LessOrEqual(pair[1].Uvs[2]![3].y, .001f);
            foreach (var sheet in pair)
            {
                Assert.AreEqual(Vector4.zero, sheet.Uvs[4]![3]);
                Assert.AreEqual(1f, sheet.Uvs[4]![1].x);
            }
        }

        [Test]
        public void ContactOnAnotherSheetLimitsBendingNearTheSeamButNotAtTheTip()
        {
            var ordinary = Card(false);
            var cloth = Card(true);
            ordinary.Data.Vertices[0] += .05f * Vector3.up;
            var info = new PartyHairMeshInfo(PartyHairProfile.Yuna, 0, Matrix4x4.identity, Vector3.zero,
                Array.Empty<Vector3>(), Array.Empty<Vector3>(), new[] { 0 }, 3);
            var rebuilt = HairSurface.Build(new[] { ordinary, cloth }, info);
            Assert.That(rebuilt[0].Uvs[4]![0].x, Is.InRange(.0001f, .03f));
            Assert.AreEqual(1f, rebuilt[0].Uvs[4]![2].x);
        }

        [Test]
        public void ForwardFringeNeedsAHeadFixedContactNotJustAFreeCornerOverACard()
        {
            var data = Card(true).Data;
            for (int i = 0; i < 3; i++) data.Vertices[i].z = -.7f;
            var points = new HashSet<Vector3Int> { Vector3Int.RoundToInt(data.Vertices[1] * 1000f) };
            bool Selected() => HairSurface.IsHeadSheet(data, 0, 0, Vector3.zero, 1, points);
            Assert.IsFalse(Selected());
            points.Add(Vector3Int.RoundToInt(data.Vertices[0] * 1000f));
            Assert.IsTrue(Selected());
            data.BoneWeights[0].boneIndex0 = 1;
            Assert.IsFalse(Selected());
        }

        [Test]
        public void WholeSheetNeedsAHeadAnchorFreeRowsAndAHeadSizedEnvelope()
        {
            var data = Card(true).Data;
            bool Selected() => HairSurface.IsHeadSheet(data, 0, 0, Vector3.zero, 1);
            Assert.IsTrue(Selected());
            data.BoneWeights[0].boneIndex0 = 1;
            Assert.IsFalse(Selected());
            data.BoneWeights[0].boneIndex0 = 0;
            data.Vertices[2] = Vector3.down * 8;
            Assert.IsFalse(Selected());
        }

        // Four submeshes: 0 a pinned braid, 1 a pin-free feather touching its tip, 2 a pin-free feather touching
        // only the first feather, 3 a pin-free card elsewhere. 4 is a pinned card touching the braid tip.
        private static LoopSubdivider.MeshSnapshot Braid()
        {
            var v = new List<Vector3>(); var colors = new List<Color32>(); var subs = new List<int[]>();
            void Tri(Vector3 o, bool pinned)
            {
                int b = v.Count;
                v.Add(o); v.Add(o + new Vector3(.1f, 0, 0)); v.Add(o + new Vector3(0, -.3f, 0));
                colors.Add(pinned ? new Color32(26,26,26,255) : new Color32(255,255,255,255));
                colors.Add(new Color32(255,255,255,255)); colors.Add(new Color32(255,255,255,255));
                subs.Add(new[] { b, b + 1, b + 2 });
            }
            Tri(Vector3.zero, true);
            Tri(new Vector3(0, -.3f, .018f), false);
            Tri(new Vector3(0, -.6f, .018f), false);
            Tri(new Vector3(2, 0, 0), false);
            Tri(new Vector3(0, -.3f, -.018f), true);
            var skin = new BoneWeight { boneIndex0 = 0, weight0 = 1 };
            var bones = new BoneWeight[v.Count]; for (int i = 0; i < bones.Length; i++) bones[i] = skin;
            return new LoopSubdivider.MeshSnapshot("braid", v.ToArray(), new Vector3[v.Count], Array.Empty<Vector4>(),
                colors.ToArray(), bones, new[] { Matrix4x4.identity }, new Vector4[]?[8], subs.ToArray(),
                Array.Empty<LoopSubdivider.BlendShapeData>(), new[] { true, true, true, true, true }, null);
        }

        [Test]
        public void FreeCardsHungFromATakenSheetAreTakenTransitivelyButPinnedAndDistantCardsAreNot()
        {
            var data = Braid();
            var acquired = new HashSet<int> { 0 };
            var slots = new List<int> { 0 };
            int added = HairSurface.AddHungSheets(data, new[] { 3, 2, 1, 4 }, acquired, slots, HairSurface.HungReach * .84f);
            Assert.AreEqual(2, added);
            CollectionAssert.AreEquivalent(new[] { 0, 1, 2 }, acquired);
            CollectionAssert.AreEquivalent(new[] { 0, 1, 2 }, slots);
            // Nothing taken, nothing hangs.
            acquired = new HashSet<int>(); slots = new List<int>();
            Assert.AreEqual(0, HairSurface.AddHungSheets(data, new[] { 1, 2, 3, 4 }, acquired, slots, HairSurface.HungReach * .84f));
            // Too short a reach: the .018 gap is not crossed.
            acquired = new HashSet<int> { 0 }; slots = new List<int> { 0 };
            Assert.AreEqual(0, HairSurface.AddHungSheets(data, new[] { 1, 2 }, acquired, slots, .01f));
        }

        [Test]
        public void CostIsolationEndsWithTheOverride()
        {
            try
            {
                PartyHairSettings.SetTestOverride(true, PartyHairProfile.Rikku);
                Assert.IsTrue(PartyHairSettings.Includes(PartyHairProfile.Rikku));
                Assert.IsFalse(PartyHairSettings.Includes(PartyHairProfile.Yuna));
                PartyHairSettings.SetTestOverride(null);
                Assert.IsTrue(PartyHairSettings.Includes(PartyHairProfile.Yuna));
            }
            finally { PartyHairSettings.ResetForTest(); }
        }

        [Test]
        public void ClassicWinsEvenWhenTheCostTestRequestsHair()
        {
            try
            {
                LiveLook.ResetForTest(classic: false, pinned: false);
                PartyHairSettings.SetTestOverride(true);
                Assert.IsTrue(PartyHairSettings.Enabled);
                LiveLook.Set(true, "test");
                Assert.IsFalse(PartyHairSettings.Enabled);
                LiveLook.Set(false, "test");
                Assert.IsTrue(PartyHairSettings.Enabled);
            }
            finally { PartyHairSettings.ResetForTest(); LiveLook.ForgetForTest(); }
        }
    }
}
