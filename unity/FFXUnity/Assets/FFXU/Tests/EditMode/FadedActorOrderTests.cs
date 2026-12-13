// FFXU lane B298 (model-looks): Jecht in znkd03's cutscene. A faded character writes no depth, so a blended room part that
// draws after it paints over it wherever it stands behind: at queue 3000 the faded body drew before the room's blended
// parts (3100-3599, many of which write depth), and only Jecht's beard card was left in front of the throne sheet.
#nullable enable
using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Tests
{
    public sealed class FadedActorOrderTests
    {
        private static int LastRoomBlendedQueue()
        {
            int last = 0;
            foreach (long kind in new long[] { 0, 1 })
                for (long low = 0; low < 1000; low++)
                    for (long thousands = 0; thousands < 10; thousands++)
                    {
                        long order = ClassicMaterials.EffectiveRenderOrder(thousands * 1000 + low, kind);
                        last = Mathf.Max(last, ClassicMaterials.RenderQueue(order, layer: false, post: false, blend: true));
                    }
            return last;
        }

        /// <summary>Every part of a faded character draws after every blended room part and before the post parts.</summary>
        [Test]
        public void AFadedCharacterDrawsAfterTheRoomsBlendedParts()
        {
            int room = LastRoomBlendedQueue();
            int postFar = ClassicMaterials.RenderQueue(100_000_000L, false, post: true, blend: true);
            foreach (int queue in new[] { 2000, 2450, 3020, 3050, 3099, 3100 })
                foreach (bool opaque in new[] { true, false })
                {
                    int faded = ActorFader.FadedQueue(queue, opaque);
                    Assert.That(faded, Is.GreaterThan(room), $"queue {queue} faded after the room's blended parts ({room})");
                    Assert.That(faded, Is.LessThan(postFar), "and before the post parts");
                }
        }

        /// <summary>The character's own order holds: body, then its cards in model order, then its lenses.</summary>
        [Test]
        public void AFadedCharacterKeepsItsOwnOrder()
        {
            int body = ActorFader.FadedQueue(2000, opaque: true);
            int firstCard = ActorFader.FadedQueue(ClassicMaterials.CardQueue(0, 80), opaque: false);
            int lastCard = ActorFader.FadedQueue(ClassicMaterials.CardQueue(79, 80), opaque: false);
            int lens = ActorFader.FadedQueue(3100, opaque: false);
            Assert.That(body, Is.LessThan(firstCard));
            Assert.That(firstCard, Is.LessThan(lastCard));
            Assert.That(lastCard, Is.LessThan(lens));
            for (int rank = 1; rank < 5; rank++)
                Assert.That(ActorFader.FadedQueue(ClassicMaterials.CardQueue(rank, 5), false),
                    Is.EqualTo(ActorFader.FadedQueue(ClassicMaterials.CardQueue(rank - 1, 5), false) + 1), "cards keep one queue each");
        }

        /// <summary>The clones a fade makes take those queues (body and card), and the own materials come back at 1.</summary>
        [Test]
        public void TheFadeClonesTakeTheFadedQueues()
        {
            var root = new GameObject("faded");
            var shader = Shader.Find("FFXU/Classic/Character");
            var body = new Material(shader) { name = "body", renderQueue = 2000 };
            var card = new Material(shader) { name = "card", renderQueue = ClassicMaterials.CardQueue(3, 10) };
            card.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            var fader = new ActorFader();
            try
            {
                var bodyGo = new GameObject("body");
                bodyGo.transform.SetParent(root.transform);
                var bodyR = bodyGo.AddComponent<MeshRenderer>();
                bodyR.sharedMaterial = body;
                var cardGo = new GameObject("card");
                cardGo.transform.SetParent(root.transform);
                var cardR = cardGo.AddComponent<MeshRenderer>();
                cardR.sharedMaterial = card;

                fader.Apply(root, .9f);
                int room = LastRoomBlendedQueue();
                Assert.That(bodyR.sharedMaterial, Is.Not.SameAs(body));
                Assert.That(bodyR.sharedMaterial.renderQueue, Is.GreaterThan(room), "the faded body draws after the room's blended parts");
                Assert.That(cardR.sharedMaterial.renderQueue, Is.GreaterThan(bodyR.sharedMaterial.renderQueue), "its card after it");
                Assert.That(cardR.sharedMaterial.GetFloat("_DstBlend"), Is.EqualTo((float)BlendMode.OneMinusSrcAlpha));

                fader.Apply(root, 1f);
                Assert.That(bodyR.sharedMaterial, Is.SameAs(body));
                Assert.That(body.renderQueue, Is.EqualTo(2000), "the own material is untouched");
                Assert.That(cardR.sharedMaterial, Is.SameAs(card));
            }
            finally
            {
                fader.Dispose();
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(body);
                Object.DestroyImmediate(card);
            }
        }
    }
}
