// FFXU (review B589): the ragdoll self-test's KO face close-up looks at the head from above the ground the body lies
// on, never from under it (the lane's face-b6-ko pictures showed a boot or a ribbon against the sky).

using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class RagdollCloseUpTests
    {
        private static readonly Vector3 Head = new(10, 0.2f, -4);

        private static readonly Vector3[] Faces =
        {
            new(-0.36f, -0.91f, -0.21f), // B589 after-calm: HD Rikku face down
            new(0.72f, -0.52f, -0.46f),
            new(0.18f, -0.88f, 0.44f),   // Yuna HD, face down
            Vector3.down,                // straight into the ground
            Vector3.up,                  // on her back
            new(0, 0, 1),                // on her side
        };

        [Test]
        public void AKoCloseUpNeverSitsUnderTheHead()
        {
            foreach (var face in Faces)
            foreach (var view in new[] { RagdollSelfTest.KoView.Front, RagdollSelfTest.KoView.Behind, RagdollSelfTest.KoView.Above })
            {
                var from = RagdollSelfTest.CloseUpFrom(Head, face, 0.6f, view);
                Assert.That(from.y - Head.y, Is.GreaterThanOrEqualTo(0.6f * RagdollSelfTest.KoMinRise - 1e-4f),
                    $"{view} for a face pointing {face}: camera at {from}, head at {Head}");
                Assert.That((from - Head).magnitude, Is.EqualTo(0.6f).Within(0.05f), $"{view} for {face}: keeps its distance");
            }
        }

        [Test]
        public void FrontAndBehindAreOnOppositeSidesOfTheHead()
        {
            foreach (var face in Faces)
            {
                if (Mathf.Abs(face.x) + Mathf.Abs(face.z) < 1e-3f) continue; // straight up or down: no side
                var front = RagdollSelfTest.CloseUpFrom(Head, face, 0.6f, RagdollSelfTest.KoView.Front) - Head;
                var behind = RagdollSelfTest.CloseUpFrom(Head, face, 0.6f, RagdollSelfTest.KoView.Behind) - Head;
                var flat = new Vector3(face.x, 0, face.z).normalized;
                Assert.That(Vector3.Dot(front, flat), Is.GreaterThan(0), $"front for {face}");
                Assert.That(Vector3.Dot(behind, flat), Is.LessThan(0), $"behind for {face}");
            }
        }

        [Test]
        public void AStandingCloseUpStaysAlongTheFace()
        {
            var face = new Vector3(0, 0, -1);
            var from = RagdollSelfTest.CloseUpFrom(Head, face, 0.6f, RagdollSelfTest.KoView.Standing);
            Assert.That(Vector3.Distance(from, Head + face * 0.6f), Is.LessThan(1e-4f));
        }

        [Test]
        public void TheEyeStaysNearTheHeadBoneWhenTheSkinReachesHigh()
        {
            // B589 live: HD Rikku's (c107) skin box 21.2 high put the top-twelfth eye at 18.4, about 5 over her head
            float eye = RagdollSelfTest.EyeHeight(boxTop: 20.2f, height: 21.2f, headY: 13.5f);
            Assert.That(eye, Is.LessThanOrEqualTo(13.5f + 21.2f * RagdollSelfTest.EyeOverHead + 1e-4f));
            Assert.That(eye, Is.GreaterThanOrEqualTo(13.5f));
        }

        [Test]
        public void AnOrdinarySkinKeepsItsTopTwelfthEye()
        {
            // Yuna HD (c102): box 17 high, top 16.5; the eye at the top twelfth (15.1) is already near the head bone
            float eye = RagdollSelfTest.EyeHeight(boxTop: 16.5f, height: 17f, headY: 14.4f);
            Assert.That(eye, Is.EqualTo(16.5f - 17f / 12).Within(1e-4f));
        }

        [Test]
        public void TheEyeIsNeverUnderTheHeadBone()
        {
            Assert.That(RagdollSelfTest.EyeHeight(boxTop: 10f, height: 20f, headY: 12f), Is.EqualTo(12f).Within(1e-4f));
        }

        [Test]
        public void AFaceUpCloseUpStillHasASteadyRoll()
        {
            foreach (var view in new[] { RagdollSelfTest.KoView.Front, RagdollSelfTest.KoView.Above })
            {
                var d = (RagdollSelfTest.CloseUpFrom(Head, Vector3.up, 0.6f, view) - Head).normalized;
                Assert.That(Mathf.Abs(d.y), Is.LessThan(0.9999f), $"{view}: not exactly vertical");
                Assert.That(float.IsNaN(d.x), Is.False);
            }
        }
    }
}
