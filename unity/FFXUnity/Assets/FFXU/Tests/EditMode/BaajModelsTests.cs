using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// Lane B22 (baaj-models): a bone the game leaves unposed goes back to its rest pose, a bone the game hides (a zero
    /// matrix) shrinks to a point at its place, and the size check's tolerance.
    /// </summary>
    public class BaajModelsTests
    {
        [Test]
        public void AnUnposedBoneTakesNoPoseFromTheGame()
        {
            // the identity is what the game leaves in an element it does not drive this update (Klikk's element 1 in battle)
            Assert.That(StateView3D.BoneDriver.GameGlobal(Matrix4x4.identity), Is.Null);
        }

        [Test]
        public void APosedBoneKeepsTheGamesMatrix()
        {
            var m = Matrix4x4.TRS(new Vector3(1, -2, 3), Quaternion.Euler(10, 20, 30), new Vector3(1, 1.2f, 1));
            Assert.That(StateView3D.BoneDriver.GameGlobal(m), Is.EqualTo(m));
        }

        [Test]
        public void AHiddenBoneShrinksToAPointAtItsPlace()
        {
            // the game hides a part with a zero rotation, its translation kept
            var zero = Matrix4x4.zero;
            zero.SetColumn(3, new Vector4(4, 5, -6, 1));
            var global = StateView3D.BoneDriver.GameGlobal(zero);
            Assert.That(global, Is.Not.Null);
            var g = global!.Value;
            Assert.That((Vector3)g.GetColumn(3), Is.EqualTo(new Vector3(4, 5, -6)));
            Assert.That(g.lossyScale.magnitude, Is.LessThan(.01f));
            // invertible, so its children can be placed under it
            Assert.That(Mathf.Abs(g.determinant), Is.GreaterThan(0));
        }

        [Test]
        public void TheHiddenPartsEncodingGivesEachSlotItsMask()
        {
            // "PRTH", update 77, two characters: slot 1 (6 models, model 2 hidden), slot 3 (3 models, 0 and 2 hidden)
            var b = new System.Collections.Generic.List<byte>();
            b.AddRange(System.Text.Encoding.ASCII.GetBytes("PRTH"));
            b.AddRange(System.BitConverter.GetBytes(77u));
            b.AddRange(System.BitConverter.GetBytes(2u));
            b.AddRange(new byte[] { 1, 0, 6, 0 }); b.AddRange(System.BitConverter.GetBytes(0b100UL));
            b.AddRange(new byte[] { 3, 0, 3, 0 }); b.AddRange(System.BitConverter.GetBytes(0b101UL));
            var masks = new System.Collections.Generic.Dictionary<ushort, ulong>();
            HiddenParts.Parse(b.ToArray(), b.Count, masks);
            Assert.That(masks.Count, Is.EqualTo(2));
            Assert.That(masks[1], Is.EqualTo(0b100UL));
            Assert.That(masks[3], Is.EqualTo(0b101UL));
            Assert.That(HiddenParts.Describe(masks[3]), Is.EqualTo("0 2"));
            // empty, short or foreign: nothing hidden
            HiddenParts.Parse(b.ToArray(), 0, masks);
            Assert.That(masks, Is.Empty);
            HiddenParts.Parse(b.ToArray(), 20, masks);
            Assert.That(masks, Is.Empty, "a record cut short is not read");
            var foreign = b.ToArray(); foreign[0] = (byte)'T';
            HiddenParts.Parse(foreign, foreign.Length, masks);
            Assert.That(masks, Is.Empty);
        }

        [TestCase(1.00f, true)]
        [TestCase(0.93f, true)]
        [TestCase(1.09f, true)]
        [TestCase(1.90f, false)] // Klikk drawn about twice its size (owner, build 020)
        [TestCase(0.50f, false)]
        [TestCase(0.00f, false)]
        public void TheSizeCheckAllowsTenPercent(float ratio, bool ok)
        {
            Assert.That(PoseSelfTest.SizeMatches(ratio), Is.EqualTo(ok));
        }

        [Test]
        public void AJumpIsJudgedOnTheNewestUpdate()
        {
            // owner save 19, Klikk at update 199: moved 19 times its size in one update; the blend between two places
            // read 0.74, the newest update alone 0.93
            Assert.That(PoseSelfTest.JudgedRatio(.74f, .93f, 18.96f), Is.EqualTo(.93f));
            // a move, even a fast one: the blend, as drawn
            Assert.That(PoseSelfTest.JudgedRatio(1.04f, .95f, .57f), Is.EqualTo(1.04f));
            // a real size fault still fails either way (Klikk's old 1.9)
            Assert.That(PoseSelfTest.SizeMatches(PoseSelfTest.JudgedRatio(1.9f, 1.9f, .1f)), Is.False);
            Assert.That(PoseSelfTest.SizeMatches(PoseSelfTest.JudgedRatio(1.9f, 1.9f, 20f)), Is.False);
        }
    }
}
