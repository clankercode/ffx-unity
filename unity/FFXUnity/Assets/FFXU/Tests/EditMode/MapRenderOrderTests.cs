using System.Collections.Generic;
using FFXU.Runtime;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B25 (bsil-holes): blended map surfaces must keep the game's draw order in Unity's queues. Build 027's queue
    /// (3100 + order / 3) put bsil02's blended ground decals (render orders 9, 10 and 11) all in queue 3103. Unity then
    /// sorted those depth-writing decals by distance, and a nearer one hid the decal meant to draw over it: square holes
    /// at the T intersection (the owner's save 27).
    /// </summary>
    public sealed class MapRenderOrderTests
    {
        private static int Blended(long order) => ClassicMaterials.RenderQueue(order, layer: false, post: false, blend: true);

        [Test]
        public void Bsil02GroundDecalsDrawInTheGamesOrder()
        {
            // bsil02's blended surfaces by object: 0 (order 0), 8, 9, 10 and 11 (the ground decals at the T)
            long[] orders = { 0, 8, 9, 10, 11 };
            for (int i = 1; i < orders.Length; i++)
                Assert.That(Blended(orders[i]), Is.GreaterThan(Blended(orders[i - 1])),
                    $"order {orders[i]} must draw after order {orders[i - 1]}");
        }

        [Test]
        public void DistinctOrderKeysNeverShareABlendedQueue()
        {
            // The game sorts by (class, order % 1000, (order % 100000) / 1000) (PCheckVisibleBoundsJob_compareEntries).
            // Every key the maps use (low orders up to 117, the thousands field 0..7 below 50) gets its own queue,
            // in the game's order, below the post-transparent queue.
            var keys = new List<long>();
            foreach (long dobjClass in new[] { 100_000_000L, 0L })
            {
                for (long low = 0; low < 50; low++)
                    for (long thousands = 0; thousands < 8; thousands++) keys.Add(dobjClass + thousands * 1000 + low);
                for (long low = 50; low <= 117; low++) keys.Add(dobjClass + low);
            }
            keys.Sort((a, b) => Key(a).CompareTo(Key(b)));
            for (int i = 1; i < keys.Count; i++)
                Assert.That(Blended(keys[i]), Is.GreaterThan(Blended(keys[i - 1])),
                    $"order {keys[i]} and order {keys[i - 1]} need distinct queues in the game's order");
            Assert.That(Blended(keys[keys.Count - 1]), Is.LessThan(3800));
        }

        private static (int, long, long) Key(long order) =>
            (order / 100_000_000L == 1 ? 0 : 1, order % 1000, (order % 100_000) / 1000);
    }
}
