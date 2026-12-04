using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    /// <summary>Lane B17 (character-pose): where and how large a character's model is put, and the host memory watch.</summary>
    public class CharacterPoseTests
    {
        /// <summary>A root matrix as the game writes it: the rotation x 0.001 x <paramref name="size"/>, then the position.</summary>
        private static float[] Root(Quaternion rotation, float size, Vector3 position)
        {
            var m = Matrix4x4.Rotate(rotation);
            var world = new float[16];
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 3; c++)
                    world[4 * r + c] = m[c, r] * .001f * size;
            world[12] = position.x; world[13] = position.y; world[14] = position.z; world[15] = 1;
            return world;
        }

        [Test]
        public void AnOrdinaryCharactersRootHasNoExtraSize()
        {
            var size = StateView3D.RootScale(Root(Quaternion.Euler(10, 70, -25), 1, new Vector3(3, 0, -40)));
            Assert.That(Vector3.Distance(size, Vector3.one), Is.LessThan(1e-4f));
        }

        [Test]
        public void AnAeonsRootKeepsTheSizeTheGameGivesIt()
        {
            // Valefor in battle (2026-12-04, kami00_a): each row of his root matrix x 1000 is 4 long
            var size = StateView3D.RootScale(Root(Quaternion.Euler(0, 135, 0), 4, new Vector3(-23.5f, -37, -35)));
            Assert.That(Vector3.Distance(size, 4 * Vector3.one), Is.LessThan(1e-3f));
        }

        [Test]
        public void TheRotationStaysUnscaledSoTheSizeIsAppliedOnce()
        {
            var plain = GameStateView.FieldTransform(Root(Quaternion.Euler(0, 135, 0), 1, Vector3.zero));
            var large = GameStateView.FieldTransform(Root(Quaternion.Euler(0, 135, 0), 4, Vector3.zero));
            Assert.That(Quaternion.Angle(plain.Rotation, large.Rotation), Is.LessThan(1e-2f));
        }

        [Test]
        public void AParkedObjectsZeroMatrixIsNotASizeOfZero()
        {
            var world = new float[16];
            Assert.That(GameStateView.ZeroSize(world), Is.True);
            Assert.That(StateView3D.RootScale(world), Is.EqualTo(Vector3.one));
        }

        [Test]
        public void EachAxisKeepsItsOwnSize()
        {
            var world = Root(Quaternion.identity, 1, Vector3.zero);
            for (int c = 0; c < 3; c++) world[4 + c] *= 2;
            Assert.That(Vector3.Distance(StateView3D.RootScale(world), new Vector3(1, 2, 1)), Is.LessThan(1e-4f));
        }

        [Test]
        public void ATurnedRootsAxesKeepTheirOwnSizes()
        {
            // rows are the axes: measuring columns instead would mix the three sizes of a turned root
            var world = Root(Quaternion.Euler(20, 50, -35), 1, new Vector3(7, 1, -2));
            var sizes = new Vector3(1.5f, 4, .5f);
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 3; c++)
                    world[4 * r + c] *= sizes[r];
            Assert.That(Vector3.Distance(StateView3D.RootScale(world), sizes), Is.LessThan(1e-3f));
            float column = 1000 * Mathf.Sqrt(world[0] * world[0] + world[4] * world[4] + world[8] * world[8]);
            Assert.That(Mathf.Abs(column - sizes.x), Is.GreaterThan(.1f), "the case tells rows from columns");
        }

        private const string Memory = "{\"heap_blocks\":116854,\"heap_largest\":12582912,\"heap_size\":536870912,\"heap_used\":USED,"
            + "\"largest_gap\":2684354560,\"mapped\":1394536448,\"overlays\":0,\"regions\":53,\"virtual_allocs\":12}";

        [TestCase(401818419L, 0)]  // 75%
        [TestCase(461708985L, 1)]  // 86%
        [TestCase(531502203L, 2)]  // 99%
        public void TheHostMemoryWatchWarnsAsTheHeapFills(long used, int level)
        {
            var reading = HostMemoryWatch.Parse(Memory.Replace("USED", used.ToString()));
            Assert.That(reading, Is.Not.Null);
            Assert.That(reading.heap_size, Is.EqualTo(536870912L));
            Assert.That(reading.largest_gap, Is.EqualTo(2684354560L));
            Assert.That(HostMemoryWatch.Level(reading), Is.EqualTo(level));
            Assert.That(HostMemoryWatch.Describe(reading), Does.Contain("of 512 MB"));
        }

        [TestCase("")]
        [TestCase("{}")]
        [TestCase("not json")]
        public void NoReadingBeforeTheGameRuns(string json) => Assert.That(HostMemoryWatch.Parse(json), Is.Null);
    }
}
