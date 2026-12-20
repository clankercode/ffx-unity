using System.Collections.Generic;
using FFXU.Runtime.Looks.Flora;
using FFXU.Runtime.Looks.Foliage;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    /// <summary>Lane B578: the Moonflow re-instances its own small plants on its still water and its banks.</summary>
    public sealed class FloraMoonflowTests
    {
        // world units (10 = 1 m); the Moonflow's water lies at about -25
        private const float Level = -25f;
        private static readonly Rect Area = new Rect(-500f, -500f, 1000f, 1000f);

        [Test]
        public void ALilyPadOnTheWaterIsAWaterDonor()
        {
            var role = FloraMoonflow.ClassifyIsland(new Vector3(0, -27f, 0), new Vector3(6, -26.5f, 6), 2, FoliageKind.Leaf, Level, Area);
            Assert.AreEqual(FloraMoonflow.Role.Water, role);
        }

        [Test]
        public void ABlossomStandingInTheShallowsIsAWaterDonor()
        {
            var role = FloraMoonflow.ClassifyIsland(new Vector3(0, -27f, 0), new Vector3(1.5f, -15f, 1.5f), 2, FoliageKind.Frond, Level, Area);
            Assert.AreEqual(FloraMoonflow.Role.Water, role);
        }

        [Test]
        public void ATuftOnTheBankIsABankDonor()
        {
            var role = FloraMoonflow.ClassifyIsland(new Vector3(0, 0, 0), new Vector3(8, 9, 8), 4, FoliageKind.Grass, Level, Area);
            Assert.AreEqual(FloraMoonflow.Role.Bank, role);
        }

        [TestCase(0f, 120f, 4, TestName = "ATreeIsNeverCopied")]
        [TestCase(0f, 9f, 200, TestName = "AManyTriangleCardIsNeverCopied")]
        [TestCase(0f, .5f, 2, TestName = "AFlatLeafOnTheGroundIsNotABankPlant")]
        public void BigOrFlatPlantsAreNotDonors(float footY, float topY, int triangles)
        {
            var role = FloraMoonflow.ClassifyIsland(new Vector3(0, footY, 0), new Vector3(8, topY, 8), triangles, FoliageKind.Leaf, Level, Area);
            Assert.AreEqual(FloraMoonflow.Role.None, role);
        }

        [Test]
        public void ASeabedPlantIsNotADonor()
        {
            var role = FloraMoonflow.ClassifyIsland(new Vector3(0, -90f, 0), new Vector3(4, -80f, 4), 2, FoliageKind.SeaPlant, Level, Area);
            Assert.AreEqual(FloraMoonflow.Role.None, role);
        }

        [Test]
        public void TheLooksParseAndNativeIsTheDefault()
        {
            Assert.AreEqual(FloraMoonflow.MoonflowLook.Native, FloraMoonflow.ParseLook(null));
            Assert.AreEqual(FloraMoonflow.MoonflowLook.Native, FloraMoonflow.ParseLook("native"));
            Assert.AreEqual(FloraMoonflow.MoonflowLook.Lush, FloraMoonflow.ParseLook("Lush"));
            Assert.AreEqual(FloraMoonflow.MoonflowLook.Field, FloraMoonflow.ParseLook("field"));
            Assert.IsFalse(FloraMoonflow.GeneratedBushes(FloraMoonflow.MoonflowLook.Native));
            Assert.IsTrue(FloraMoonflow.GeneratedBushes(FloraMoonflow.MoonflowLook.Lush));
            Assert.AreEqual(0f, FloraMoonflow.Rates(FloraMoonflow.MoonflowLook.Field).Water);
        }

        private static FloraMoonflow.Donor Quad(FloraMoonflow.Role role, int mat, Vector3 foot, float height)
        {
            return new FloraMoonflow.Donor
            {
                MaterialIndex = mat,
                Role = role,
                Vertices = new[] { foot + new Vector3(-1, 0, 0), foot + new Vector3(1, 0, 0), foot + new Vector3(1, height, 0), foot + new Vector3(-1, height, 0) },
                Weights = new[] { Vector4.zero, Vector4.zero, new Vector4(1, .5f, 2, 2.82f), new Vector4(1, .5f, 2, 2.82f) },
                Triangles = new[] { 0, 1, 2, 0, 2, 3 },
                Foot = foot,
            };
        }

        private static FloraMoonflow.Site OpenSite(float walkX) => new FloraMoonflow.Site
        {
            // water for x > 0, ground (height 0) for x < 0; the walk runs along x = walkX
            OnWater = p => p.x > 0f,
            Ground = p => p.x < 0f ? 0f : (float?)null,
            FromWalk = p => Mathf.Abs(p.x - walkX),
        };

        private static List<FloraMoonflow.Donor> Pond()
        {
            var donors = new List<FloraMoonflow.Donor>();
            for (int i = 0; i < 20; i++)
            {
                donors.Add(Quad(FloraMoonflow.Role.Water, 5, new Vector3(60 + i * 9, Level - 1, (i % 5) * 9), .5f));
                donors.Add(Quad(FloraMoonflow.Role.Bank, 9, new Vector3(-30 - (i % 4) * 8, 0, i * 9), 8f));
            }
            return donors;
        }

        [Test]
        public void CopiesGrowOnTheirOwnGroundOffTheWalk()
        {
            var data = FloraMoonflow.ComputeData(Pond(), FloraMoonflow.MoonflowLook.Native, true, OpenSite(-10f), 1234u);
            Assert.Greater(data.WaterCopies, 0, data.Log);
            Assert.Greater(data.BankCopies, 0, data.Log);
            foreach (var g in data.Groups)
            {
                Assert.That(g.MaterialIndex, Is.EqualTo(5).Or.EqualTo(9));
                Assert.AreEqual(g.Vertices.Count, g.Weights.Count);
                Assert.AreEqual(g.Vertices.Count, g.Uv0.Count);
                for (int i = 0; i < g.Vertices.Count; i += 4)
                {
                    var foot = (g.Vertices[i] + g.Vertices[i + 1]) * .5f;
                    Assert.GreaterOrEqual(Mathf.Abs(foot.x + 10f), FloraMoonflow.MinFromWalk - .01f, "a copy on the walk");
                    if (g.MaterialIndex == 5) Assert.Greater(foot.x, 0f, "a lily off the water");
                    else { Assert.Less(foot.x, 0f, "a bank plant on the water"); Assert.AreEqual(0f, foot.y, 1e-3f, "a bank plant off its ground"); }
                }
            }
        }

        [Test]
        public void CopiesKeepTheirDonorsSwayKindAndTakeTheirOwnSeed()
        {
            var data = FloraMoonflow.ComputeData(Pond(), FloraMoonflow.MoonflowLook.Native, true, OpenSite(-10f), 99u);
            var seeds = new HashSet<float>();
            foreach (var g in data.Groups)
                for (int i = 0; i < g.Weights.Count; i++)
                {
                    var w = g.Weights[i];
                    if (w.x <= 0f) continue;
                    Assert.AreEqual(2.82f, w.w, 1e-4f, "kind and stiffness kept (the still-water profile stays)");
                    seeds.Add(w.y);
                }
            Assert.Greater(seeds.Count, 3, "every copy sways in its own time");
        }

        [Test]
        public void TheSameRoomGrowsTheSameCopies()
        {
            var a = FloraMoonflow.ComputeData(Pond(), FloraMoonflow.MoonflowLook.Native, true, OpenSite(-10f), 7u);
            var b = FloraMoonflow.ComputeData(Pond(), FloraMoonflow.MoonflowLook.Native, true, OpenSite(-10f), 7u);
            Assert.AreEqual(a.Log, b.Log);
            Assert.AreEqual(a.Groups[0].Vertices[0], b.Groups[0].Vertices[0]);
        }

        [Test]
        public void LushGrowsMoreThanNativeAndFieldNone()
        {
            var native = FloraMoonflow.ComputeData(Pond(), FloraMoonflow.MoonflowLook.Native, true, OpenSite(-10f), 3u);
            var lush = FloraMoonflow.ComputeData(Pond(), FloraMoonflow.MoonflowLook.Lush, true, OpenSite(-10f), 3u);
            var field = FloraMoonflow.ComputeData(Pond(), FloraMoonflow.MoonflowLook.Field, true, OpenSite(-10f), 3u);
            Assert.Greater(lush.WaterCopies + lush.BankCopies, native.WaterCopies + native.BankCopies);
            Assert.AreEqual(0, field.WaterCopies + field.BankCopies);
        }

        private static float Slope(Vector3 p) => -p.x * .3f;

        /// <summary>A long grass card (8 wide, 1 tall) lying on a slope: its bottom edge follows the ground.</summary>
        private static FloraMoonflow.Donor LongCard(Vector3 foot)
        {
            var a = new Vector3(foot.x - 4, 0, foot.z);
            var b = new Vector3(foot.x + 4, 0, foot.z);
            a.y = Slope(a); b.y = Slope(b);
            return new FloraMoonflow.Donor
            {
                MaterialIndex = 9,
                Role = FloraMoonflow.Role.Bank,
                Vertices = new[] { a, b, b + Vector3.up, a + Vector3.up },
                Weights = new[] { Vector4.zero, Vector4.zero, new Vector4(1, .5f, 2, 2.82f), new Vector4(1, .5f, 2, 2.82f) },
                Triangles = new[] { 0, 1, 2, 0, 2, 3 },
                Foot = new Vector3(foot.x, Mathf.Min(a.y, b.y), foot.z),
            };
        }

        [Test]
        public void ABankCopyOnASlopeSitsOnItsGroundAlongItsLength()
        {
            var donors = new List<FloraMoonflow.Donor>();
            for (int i = 0; i < 20; i++) donors.Add(LongCard(new Vector3(-30 - (i % 4) * 9, 0, i * 9)));
            var site = new FloraMoonflow.Site
            {
                OnWater = p => false,
                Ground = p => p.x < 0f ? Slope(p) : (float?)null,
                FromWalk = p => Mathf.Abs(p.x + 10f),
            };
            var data = FloraMoonflow.ComputeData(donors, FloraMoonflow.MoonflowLook.Lush, true, site, 5u);
            Assert.Greater(data.BankCopies, 5, data.Log);
            foreach (var g in data.Groups)
                for (int i = 0; i < g.Vertices.Count; i += 4)
                    for (int k = 0; k < 2; k++)
                        Assert.AreEqual(Slope(g.Vertices[i + k]), g.Vertices[i + k].y, 1e-3f,
                            "a copy's bottom edge floats or sinks: " + g.Vertices[i + k]);
        }

        [Test]
        public void ABankCopyIsNeverLaidAcrossAStep()
        {
            // flat ground with a 10-unit step at x = -40 (a bank edge) through the donors' own ground
            float? Stepped(Vector3 p) => p.x >= 0f ? (float?)null : p.x < -40f ? 10f : 0f;
            var donors = new List<FloraMoonflow.Donor>();
            for (int i = 0; i < 20; i++)
            {
                var foot = new Vector3(-30 - (i % 4) * 8, 0, i * 9);
                foot.y = Stepped(foot)!.Value;
                donors.Add(Quad(FloraMoonflow.Role.Bank, 9, foot, 8f));
            }
            var site = new FloraMoonflow.Site { OnWater = p => false, Ground = Stepped, FromWalk = p => Mathf.Abs(p.x + 10f) };
            var data = FloraMoonflow.ComputeData(donors, FloraMoonflow.MoonflowLook.Lush, true, site, 21u);
            Assert.Greater(data.BankCopies, 0, data.Log);
            Assert.Greater(data.OffBed, 0, data.Log);
            foreach (var g in data.Groups)
                for (int i = 0; i < g.Vertices.Count; i += 4)
                {
                    float a = Stepped(g.Vertices[i])!.Value, b = Stepped(g.Vertices[i + 1])!.Value;
                    Assert.AreEqual(a, b, "a copy straddles the step");
                    Assert.AreEqual(a, g.Vertices[i].y, 1e-3f, "a copy off its ground");
                }
        }

        [Test]
        public void OnlyPlantsTheRoomRepeatsAreCopiedNeverAOneOffPiece()
        {
            var donors = Pond();
            // a one-off clump on the water (another material, its own shape) and a far lily family
            var clump = Quad(FloraMoonflow.Role.Water, 7, new Vector3(80, Level - 1, 40), 14f);
            donors.Add(clump);
            for (int i = 0; i < 6; i++) donors.Add(Quad(FloraMoonflow.Role.Water, 5, new Vector3(5000 + i * 9, Level - 1, 0), .5f));
            var data = FloraMoonflow.ComputeData(donors, FloraMoonflow.MoonflowLook.Lush, true, OpenSite(-10f), 11u);
            Assert.AreEqual(20, data.WaterDonors, data.Log);
            Assert.AreEqual(7, data.OneOffs, data.Log);
            foreach (var g in data.Groups) Assert.AreNotEqual(7, g.MaterialIndex, "the one-off clump was copied");
            var kept = FloraMoonflow.Families(new List<FloraMoonflow.Donor> { clump, clump, clump }, null, 100f, out int left);
            Assert.AreEqual(0, kept.Count);
            Assert.AreEqual(3, left);
        }

        [Test]
        public void AShoreTuftJustAboveTheWaterIsNotAWaterDonor()
        {
            // review: a tuft whose foot is 0.6 m above the water (inside the water's rectangle) is a bank plant
            var role = FloraMoonflow.ClassifyIsland(new Vector3(0, Level + 6f, 0), new Vector3(4, Level + 14f, 4), 4, FoliageKind.Grass, Level, Area);
            Assert.AreNotEqual(FloraMoonflow.Role.Water, role);
        }

        [Test]
        public void ATuftAtTheReachAboveTheWaterIsOnlyCopiedOverOpenWater()
        {
            // re-review: a tuft whose foot is exactly 0.5 m above the level still passes the still-water rule (a reed on a
            // raised clump); only the ashore check keeps a family of them on the bank side off the water
            var top = new Vector3(4, Level + FoliageRules.StillWaterReach + 8f, 4);
            Assert.AreEqual(FloraMoonflow.Role.Water, FloraMoonflow.ClassifyIsland(new Vector3(0, Level + FoliageRules.StillWaterReach, 0),
                top, 4, FoliageKind.Grass, Level, Area));
            var donors = Pond();
            for (int i = 0; i < 6; i++)
                donors.Add(Quad(FloraMoonflow.Role.Water, 6, new Vector3(-40, Level + FoliageRules.StillWaterReach, i * 9), .5f));
            var data = FloraMoonflow.ComputeData(donors, FloraMoonflow.MoonflowLook.Lush, true, OpenSite(-10f), 23u);
            Assert.AreEqual(6, data.Ashore, data.Log);
            foreach (var g in data.Groups) Assert.AreNotEqual(6, g.MaterialIndex, "a tuft ashore was copied onto the water");
        }

        [Test]
        public void AWideCardOnTheWaterIsNotAWaterDonor()
        {
            var role = FloraMoonflow.ClassifyIsland(new Vector3(0, -27f, 0), new Vector3(FloraMoonflow.MaxWaterWidth + 5f, -26f, 4), 2,
                FoliageKind.Leaf, Level, Area);
            Assert.AreEqual(FloraMoonflow.Role.None, role);
        }

        [Test]
        public void AWaterDonorThatIsNotOnOpenWaterIsNeverCopied()
        {
            // the pond's lilies plus a family of water-role plants whose feet lie on the bank side (x < 0)
            var donors = Pond();
            for (int i = 0; i < 6; i++) donors.Add(Quad(FloraMoonflow.Role.Water, 6, new Vector3(-40, Level - 1, i * 9), .5f));
            var data = FloraMoonflow.ComputeData(donors, FloraMoonflow.MoonflowLook.Lush, true, OpenSite(-10f), 17u);
            Assert.AreEqual(6, data.Ashore, data.Log);
            Assert.AreEqual(20, data.WaterDonors, data.Log);
            foreach (var g in data.Groups) Assert.AreNotEqual(6, g.MaterialIndex, "a plant ashore was copied onto the water");
        }

        [Test]
        public void AWideWaterCopyNeverReachesTheBankOrTheWalk()
        {
            // 1.6 m wide lily cards near the shore (x = 0): many placements would hang a corner over the bank
            var donors = new List<FloraMoonflow.Donor>();
            for (int i = 0; i < 20; i++)
            {
                var foot = new Vector3(12 + (i % 4) * 6, Level - 1, i * 9);
                var d = Quad(FloraMoonflow.Role.Water, 5, foot, .5f);
                d.Vertices = new[] { foot + new Vector3(-8, 0, -8), foot + new Vector3(8, 0, -8), foot + new Vector3(8, .5f, 8), foot + new Vector3(-8, .5f, 8) };
                donors.Add(d);
            }
            var data = FloraMoonflow.ComputeData(donors, FloraMoonflow.MoonflowLook.Lush, true, OpenSite(-10f), 29u);
            Assert.Greater(data.OffWater, 0, data.Log);
            foreach (var g in data.Groups)
                foreach (var v in g.Vertices)
                    Assert.Greater(v.x, 0f, "a water copy's corner over the bank: " + v);
        }

        [Test]
        public void TheRoomSeedIsStable()
        {
            // FNV-1a then FloraRng.Hash: the same on every runtime (a change would move every copy in the room)
            Assert.AreEqual(1435081367u, FloraMoonflow.RoomSeed("genk01"));
            Assert.AreNotEqual(FloraMoonflow.RoomSeed("genk00"), FloraMoonflow.RoomSeed("genk01"));
            Assert.AreEqual(FloraMoonflow.RoomSeed(null), FloraMoonflow.RoomSeed(""));
        }

        [Test]
        public void DonorsAreCutFromASubmeshByIsland()
        {
            // two lily pads apart (one quad each) and one tall tree card in the same submesh
            var verts = new[]
            {
                new Vector3(0, -26, 0), new Vector3(5, -26, 0), new Vector3(5, -26, 5), new Vector3(0, -26, 5),
                new Vector3(20, -26, 0), new Vector3(25, -26, 0), new Vector3(25, -26, 5), new Vector3(20, -26, 5),
                new Vector3(50, 0, 0), new Vector3(55, 0, 0), new Vector3(55, 90, 0), new Vector3(50, 90, 0),
            };
            var tris = new[] { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7, 8, 9, 10, 8, 10, 11 };
            var into = new List<FloraMoonflow.Donor>();
            FloraMoonflow.CollectDonors(verts, null, new Vector2[verts.Length], null, null, tris, new Vector4[verts.Length],
                Matrix4x4.identity, 3, FoliageKind.Leaf, Level, Area, into);
            Assert.AreEqual(2, into.Count);
            foreach (var d in into)
            {
                Assert.AreEqual(FloraMoonflow.Role.Water, d.Role);
                Assert.AreEqual(4, d.Vertices.Length);
                Assert.AreEqual(6, d.Triangles.Length);
                Assert.AreEqual(3, d.MaterialIndex);
            }
        }
    }
}
