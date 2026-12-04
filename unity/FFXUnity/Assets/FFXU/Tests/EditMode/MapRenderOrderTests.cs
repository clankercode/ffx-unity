using System;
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

        /// <summary>
        /// A port of ffx-prender's <c>sort.rs</c> <c>compare</c> (<c>PCheckVisibleBoundsJob_compareEntries</c>, MIT OR
        /// Apache-2.0) on the orders alone: -1 when <paramref name="a"/> sorts before <paramref name="b"/>, 1 after, 0
        /// when only the depth key decides. Class 1 (<c>order / 1e8 == 1</c>) first, then <c>order % 1000</c>, then
        /// <c>(order % 100000) / 1000</c>, ascending; <c>i32</c> division truncates as here.
        /// </summary>
        private static int GameCompare(int a, int b)
        {
            bool a1 = a / 100_000_000 == 1, b1 = b / 100_000_000 == 1;
            if (a1 != b1) return a1 ? -1 : 1;
            if (a % 1000 != b % 1000) return a % 1000 < b % 1000 ? -1 : 1;
            int a5 = a % 100_000 / 1000, b5 = b % 100_000 / 1000;
            return a5 == b5 ? 0 : a5 < b5 ? -1 : 1;
        }

        /// <summary>
        /// Every (<c>m_render_order</c>, <c>m_DObjKind</c>) pair the 168 imported maps' meshes carry (the import's mesh
        /// extras <c>ffx_render_order</c>, <c>ffx_dobj_kind</c>; read 2026-12-05): orders 0..77 with kind 0, the kind-1
        /// orders below, and the thousands-field orders of mtgz01 and others.
        /// </summary>
        private static readonly (int Order, int Kind)[] MapOrders = BuildMapOrders();
        private static (int, int)[] BuildMapOrders()
        {
            var list = new List<(int, int)>();
            for (int o = 0; o <= 77; o++) list.Add((o, 0));
            foreach (int o in new[] { 1026, 2005, 2006, 3006, 4006, 5006, 6006, 7006 }) list.Add((o, 0));
            foreach (int o in new[] { 0, 1, 2, 3, 4, 5, 6, 7, 9, 10, 11, 12, 13, 14, 18, 19, 20, 21, 22, 24, 25, 26, 27,
                41, 42, 43, 49, 50, 78 }) list.Add((o, 1));
            return list.ToArray();
        }

        [Test]
        public void BlendedQueuesFollowTheGamesComparatorForEveryMapOrder()
        {
            // pairwise: the game's comparator and the queues agree for every two orders the maps use (equal when only
            // the depth key decides, which Unity's own back-to-front sort then stands in for)
            foreach (var a in MapOrders)
                foreach (var b in MapOrders)
                {
                    long ea = ClassicMaterials.EffectiveRenderOrder(a.Order, a.Kind), eb = ClassicMaterials.EffectiveRenderOrder(b.Order, b.Kind);
                    int game = GameCompare((int)ea, (int)eb);
                    int unity = Blended(ea).CompareTo(Blended(eb));
                    Assert.That(Math.Sign(unity), Is.EqualTo(game),
                        $"order {a.Order} (kind {a.Kind}) against {b.Order} (kind {b.Kind}): game {game}, queues {Blended(ea)} and {Blended(eb)}");
                }
        }

        private static (int, long, long) Key(long order) =>
            (order / 100_000_000L == 1 ? 0 : 1, order % 1000, (order % 100_000) / 1000);
    }
}
