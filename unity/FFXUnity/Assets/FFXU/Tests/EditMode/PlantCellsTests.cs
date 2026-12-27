// FFXU (lane grass-cull): a camera draws every plant it can see, and few of those it cannot.
using System;
using System.Collections.Generic;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Looks.Flora;
using FFXU.Runtime.Looks.Foliage;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = System.Random;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// <see cref="PlantCells"/> and <see cref="PlantView"/>: the sorted buffer holds the same plants, every plant with a
    /// vertex in view is in a run, and each layer's reach covers what its shader can draw.
    /// </summary>
    public sealed class PlantCellsTests
    {
        private struct Plant
        {
            public Vector3 At;
            public float Reach;
            public int Id;
        }

        private const int Vertices = 27;
        private const float Far = 800;

        /// <summary>Two ranges, a field of 40,000 plants and one of 5,000, over 200 x 120 m of hilly ground.</summary>
        private static (List<Plant> Plants, PlantCells Cells, int Split) Field()
        {
            var random = new Random(7);
            float Next(float from, float to) => from + (float)random.NextDouble() * (to - from);
            var plants = new List<Plant>();
            for (int i = 0; i < 45000; i++)
            {
                float x = Next(-900, 1100), z = Next(-300, 900);
                plants.Add(new Plant { At = new Vector3(x, 30 * Mathf.Sin(x * .01f) + 20 * Mathf.Cos(z * .02f), z), Reach = Next(1, 10), Id = i });
            }
            var cells = new PlantCells();
            cells.Add(plants, 0, 40000, Vertices, p => p.At, p => p.Reach);
            cells.Add(plants, 40000, 5000, Vertices, p => p.At, p => p.Reach);
            return (plants, cells, 40000);
        }

        private static IEnumerable<(Matrix4x4 ViewProjection, Vector3 Eye)> Cameras(int count)
        {
            var random = new Random(11);
            float Next(float from, float to) => from + (float)random.NextDouble() * (to - from);
            for (int i = 0; i < count; i++)
            {
                var eye = new Vector3(Next(-1100, 1300), Next(-20, 150), Next(-500, 1100));
                var turn = Quaternion.Euler(Next(-50, 80), Next(0, 360), Next(-15, 15));
                var view = Matrix4x4.Scale(new Vector3(1, 1, -1)) * Matrix4x4.TRS(eye, turn, Vector3.one).inverse;
                var projection = Matrix4x4.Perspective(Next(20, 80), Next(1, 2.4f), .5f, 65536);
                // the game's own camera shifts its picture's middle
                projection.m02 = Next(-.4f, .4f);
                projection.m12 = Next(-.4f, .4f);
                yield return (projection * view, eye);
            }
        }

        [Test]
        public void TheSortedBufferHoldsTheSamePlantsRangeByRange()
        {
            var (plants, cells, split) = Field();
            var ids = new HashSet<int>();
            for (int i = 0; i < plants.Count; i++)
            {
                Assert.That(plants[i].Id < split, Is.EqualTo(i < split), "a plant stays in its range");
                ids.Add(plants[i].Id);
            }
            Assert.That(ids.Count, Is.EqualTo(plants.Count), "every plant once");
            int next = 0;
            foreach (var c in cells.Cells)
            {
                Assert.That(c.Start, Is.EqualTo(next), "the cells follow each other without a gap");
                next += c.Count;
                for (int i = c.Start; i < next; i++)
                {
                    var from = plants[i].At - c.Centre;
                    Assert.That(Mathf.Abs(from.x), Is.LessThanOrEqualTo(c.Half.x + .01f));
                    Assert.That(Mathf.Abs(from.y), Is.LessThanOrEqualTo(c.Half.y + .01f));
                    Assert.That(Mathf.Abs(from.z), Is.LessThanOrEqualTo(c.Half.z + .01f));
                    Assert.That(plants[i].Reach, Is.LessThanOrEqualTo(c.Reach));
                }
            }
            Assert.That(next, Is.EqualTo(plants.Count));
        }

        [Test]
        public void EveryPlantInViewIsDrawnFromAnyCamera()
        {
            var (plants, cells, split) = Field();
            var view = new PlantView();
            var drawn = new bool[plants.Count];
            var corners = new Vector3[9];
            long seen = 0, shown = 0;
            foreach (var (matrix, eye) in Cameras(60))
            {
                Array.Clear(drawn, 0, drawn.Length);
                view.Set(matrix, eye);
                view.Find(cells, 0, split, Far);
                view.Find(cells, split, plants.Count - split, Far);
                foreach (var run in view.Runs)
                    for (int i = run.Start; i < run.Start + run.Count; i++)
                    {
                        Assert.That(drawn[i], Is.False, "no plant is drawn twice");
                        drawn[i] = true;
                        shown++;
                    }
                for (int i = 0; i < plants.Count; i++)
                {
                    var p = plants[i];
                    if ((p.At - eye).magnitude >= Far) continue;
                    // its place and the corners of all it can reach
                    corners[8] = p.At;
                    for (int k = 0; k < 8; k++)
                        corners[k] = p.At + p.Reach * new Vector3((k & 1) * 2 - 1, (k >> 1 & 1) * 2 - 1, (k >> 2) * 2 - 1);
                    foreach (var corner in corners)
                    {
                        var clip = matrix * new Vector4(corner.x, corner.y, corner.z, 1);
                        if (clip.w < .5f || Mathf.Abs(clip.x) > clip.w || Mathf.Abs(clip.y) > clip.w) continue;
                        seen++;
                        if (!drawn[i]) Assert.Fail($"plant at {p.At} (reach {p.Reach}) is in view from {eye} and is not drawn");
                        break;
                    }
                }
            }
            Assert.That(seen, Is.GreaterThan(50000), "the cameras do see plants");
            // a cell is drawn whole: these views hold 3% of the field on average, and draw under a seventh of it
            Assert.That(shown, Is.LessThan(60L * plants.Count / 7), $"{shown} plants drawn for {seen} in view");
        }

        [Test]
        public void LookingAwayDrawsNothingAndTheCheckSwitchDrawsAll()
        {
            var (plants, cells, split) = Field();
            var view = new PlantView();
            var eye = new Vector3(100, 60, 1000);
            var turn = Matrix4x4.Scale(new Vector3(1, 1, -1)) * Matrix4x4.TRS(eye, Quaternion.identity, Vector3.one).inverse;
            view.Set(Matrix4x4.Perspective(50, 1.8f, .5f, 65536) * turn, eye);
            Assert.That(view.Find(cells, 0, split, Far), Is.EqualTo(0), "the field is behind the camera");
            PlantView.DrawAll = true;
            try { Assert.That(view.Find(cells, 0, split, Far), Is.EqualTo(1)); }
            finally { PlantView.DrawAll = false; }
            Assert.That(view.Runs[0].Count, Is.EqualTo(split));
        }

        [Test]
        public void FindingTheRunsAllocatesNothing()
        {
            if (!AllocCounter.Available) Assert.Ignore("no allocation counter in this editor");
            var (plants, cells, split) = Field();
            var view = new PlantView();
            var cameras = new List<(Matrix4x4 ViewProjection, Vector3 Eye)>(Cameras(20));
            void Look()
            {
                for (int i = 0; i < cameras.Count; i++)
                {
                    view.Set(cameras[i].ViewProjection, cameras[i].Eye);
                    view.Find(cells, 0, split, Far);
                    view.Find(cells, split, 5000, Far);
                }
            }
            long bytes = Allocations.LeastBytes(Look, () =>
            {
                long before = AllocCounter.TotalBytes();
                Look();
                return AllocCounter.Since(before);
            });
            Assert.That(bytes, Is.EqualTo(0));
        }

        // ---- each layer's reach covers its shader ------------------------------------------------------------------

        [Test]
        public void SwayCoversTheWindAndTheCurrent()
        {
            var random = new Random(3);
            float most = 0;
            for (int i = 0; i < 200000; i++)
            {
                var at = new Vector3((float)random.NextDouble() * 2000, 0, (float)random.NextDouble() * 2000);
                float seed = (float)random.NextDouble(), clock = (float)random.NextDouble() * 1024, heading = (float)random.NextDouble() * 7;
                var wind = FloraRng.WindOffset(at, 1, seed, 1, new Vector2(Mathf.Cos(heading), Mathf.Sin(heading)), 1, clock);
                var current = FloraRng.CurrentOffset(at, 1, seed, 1, clock, 1);
                most = Mathf.Max(most, Mathf.Max(Furthest(wind), Furthest(current)));
            }
            Assert.That(most, Is.InRange(PlantCells.Sway * .75f, PlantCells.Sway));
        }

        private static float Furthest(Vector3 v) => Mathf.Max(Mathf.Abs(v.x), Mathf.Max(Mathf.Abs(v.y), Mathf.Abs(v.z)));

        /// <summary>The furthest a mesh drawn at this width and height reaches along any axis, whatever its turn.</summary>
        private static float Size(Mesh mesh, float width, float height)
        {
            float most = 0;
            foreach (var v in mesh.vertices)
                most = Mathf.Max(most, Mathf.Max(new Vector2(v.x, v.z).magnitude * width, Mathf.Abs(v.y) * height));
            return most;
        }

        private static void Covers(Mesh mesh, int vertices, Func<float, (float Reach, float Size, float Sway)> plant)
        {
            try
            {
                Assert.That(vertices, Is.EqualTo(mesh.vertexCount), mesh.name);
                foreach (float scale in new[] { .3f, 1f, 2.5f })
                {
                    var (reach, size, sway) = plant(scale);
                    Assert.That(reach, Is.GreaterThanOrEqualTo(size + sway), $"{mesh.name} at {scale}");
                    Assert.That(reach, Is.LessThan((size + sway) * 2 + 1), $"{mesh.name} at {scale}: no more than it needs");
                }
            }
            finally { Object.DestroyImmediate(mesh); }
        }

        [Test]
        public void GrassReachCoversItsBlades()
        {
            var mesh = FoliageGrass.BladeMesh();
            Covers(mesh, FoliageGrass.BladeVertices, edge =>
            {
                // GrassVert at its most: the tallest clump, root offset and half width across, lean and sway at the tip
                float height = 4.5f * (1 + .62f * Mathf.Clamp01(edge));
                float across = new Vector2(.4f * .5f + .3f, .25f).magnitude;
                return (FoliageGrass.Reach(new FoliageGrass.Blade { Edge = edge }), Mathf.Max(height, across + .5f * height), .35f * height * PlantCells.Sway);
            });
        }

        [Test]
        public void GroundCoverReachCoversItsPlants()
        {
            var meshes = new[] { FloraGroundCover.SmallFernMesh(), FloraGroundCover.CloverMesh(), FloraGroundCover.FieldTuftMesh() };
            float[] amplitude = { .6f, .2f, 1.1f };
            for (int k = 0; k < 3; k++)
            {
                int kind = k;
                Covers(meshes[k], FloraGroundCover.Vertices[k], s => (FloraGroundCover.Reach(new FloraGroundCover.Item { Scale = s, Kind = kind }),
                    Size(meshes[kind], s, s), s * amplitude[kind] * PlantCells.Sway));
            }
        }

        [Test]
        public void BushReachCoversItsPlants()
        {
            var meshes = new[] { FloraBushes.BushClusterMesh(), FloraBushes.FullFernMesh(), FloraBushes.TallGrassClumpMesh() };
            for (int k = 0; k < 3; k++)
            {
                int kind = k;
                Covers(meshes[k], FloraBushes.Vertices[k], s =>
                {
                    float width = 4 * s, height = 3.6f * s;
                    float sway = kind == 2 ? Mathf.Clamp(height * .16f, .35f, 1.65f) : Mathf.Clamp(height * .09f, .3f, 1.35f);
                    return (FloraBushes.Reach(new FloraBushes.Anchor { Scale = new Vector3(width, height, .1f), Kind = kind }),
                        Size(meshes[kind], width, height), sway * PlantCells.Sway);
                });
            }
        }

        [Test]
        public void DetailReachCoversItsPieces()
        {
            var meshes = new[] { FloraDetail.WildflowerMesh(), FloraDetail.SeedHeadMesh(), FloraDetail.FallenLeafMesh() };
            float[] amplitude = { 1.3f, 1.7f, 0 };
            for (int k = 0; k < 3; k++)
            {
                int kind = k;
                // a fallen leaf only twitches: at most .35 of the gust left over .55
                Covers(meshes[k], FloraDetail.Vertices[k], s => (FloraDetail.Reach(new FloraDetail.DetailItem { Scale = s, Kind = kind }),
                    Size(meshes[kind], s, s), kind == 2 ? .45f * .35f : s * amplitude[kind] * PlantCells.Sway));
            }
        }

        [Test]
        public void JointPlantReachCoversItsPlants()
        {
            var meshes = new[] { FloraJointPlants.JointTuftMesh(), FloraJointPlants.MossCushionMesh(), FloraJointPlants.TinyFernMesh() };
            float[] amplitude = { .32f, .05f, .42f };
            for (int k = 0; k < 3; k++)
            {
                int kind = k;
                Covers(meshes[k], FloraJointPlants.Vertices[k], s => (FloraJointPlants.Reach(new FloraJointPlants.JointItem { Scale = s, Kind = kind }),
                    Size(meshes[kind], s, s), s * amplitude[kind] * PlantCells.Sway));
            }
        }

        [Test]
        public void SeaPlantReachCoversItsPlants()
        {
            var meshes = new[] { FloraUnderwater.SeaGrassMesh(), FloraUnderwater.KelpRibbonMesh(), FloraUnderwater.CoralFanMesh(), FloraUnderwater.MoteMesh() };
            for (int k = 0; k < 4; k++)
            {
                int kind = k;
                Covers(meshes[k], FloraUnderwater.Vertices[k], s =>
                {
                    float width = 1.2f * s, height = 6 * s;
                    // SeaVert: a sea-grass blade is up to 1.16 taller; sway and wave; a mote drifts 8 + 2.5
                    float sway = kind == 0 ? Mathf.Clamp(height * .26f, .6f, 2.4f) * PlantCells.Sway + height * .07f
                        : kind == 1 ? Mathf.Clamp(height * .22f, 1.2f, 4.2f) * PlantCells.Sway + height * .09f
                        : kind == 2 ? .2f * PlantCells.Sway : 10.5f;
                    return (FloraUnderwater.Reach(new FloraUnderwater.SeaItem { Scale = new Vector3(width, height, 40), Kind = kind }),
                        Size(meshes[kind], width, height * (kind == 0 ? 1.16f : 1)), sway);
                });
            }
        }

        [Test]
        public void CrystalReachCoversItsPieces()
        {
            float[] amplitude = { .35f, .55f, .55f, 0, 0 };
            for (int k = 0; k < FloraMacalania.PieceVertices.Length; k++)
            {
                int kind = k;
                var piece = FloraMacalania.Piece(k);
                var mesh = new Mesh { name = "piece " + k };
                mesh.SetVertices(piece.Vertices);
                Covers(mesh, FloraMacalania.PieceVertices[k], s =>
                {
                    var extra = kind == FloraMacalania.Mote ? new Vector2(8, 3) : Vector2.zero;
                    return (FloraMacalania.Reach(new FloraMacalania.Item { Scale = s, Kind = kind, Extra = extra }),
                        Size(mesh, s, s), s * amplitude[kind] * PlantCells.Sway + 1.3f * extra.x);
                });
            }
        }
    }
}
