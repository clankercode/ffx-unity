// FFXU lane B298 (model-looks): azit04's walls. The room's far shell (m_DObjKind == 1, a 160-unit box around a
// 34-unit room) is opaque and writes depth; three wall pieces are opaque but do not write depth. The game draws the far
// class first, so the walls paint over the shell. Both had queue 2000, so Unity's own sort decided, and in the
// Remastered look the shell drew last and covered the walls with its fog colour.
#nullable enable
using FFXU.Runtime;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class RoomFarShellOrderTests
    {
        private static int Opaque(long renderOrder, long dobjKind) =>
            ClassicMaterials.RenderQueue(ClassicMaterials.EffectiveRenderOrder(renderOrder, dobjKind), layer: false, post: false, blend: false);

        /// <summary>
        /// azit04's shell (render order 22, kind 1) takes a queue before the room's opaque walls (orders 0-21, kind 0).
        /// Before the fix both were 2000 and this failed.
        /// </summary>
        [Test]
        public void OpaqueFarShellDrawsBeforeTheRoomsOpaqueParts()
        {
            int shell = Opaque(22, 1);
            for (long order = 0; order < 22; order++)
                Assert.That(shell, Is.LessThan(Opaque(order, 0)), $"the far shell must draw before room part {order}");
        }

        /// <summary>The far class stays in Unity's opaque range (the depth prepasses and SSAO draw only that range) and
        /// before every blended queue, far or near.</summary>
        [Test]
        public void OpaqueFarShellStaysOpaque()
        {
            int shell = Opaque(0, 1);
            Assert.That(shell, Is.LessThan(2450), "opaque range (alpha-test starts at 2450)");
            Assert.That(shell, Is.GreaterThan(1000), "after the background queue");
            Assert.That(Opaque(0, 0), Is.EqualTo(2000), "the room's own opaque parts keep queue 2000");
            int blendedFar = ClassicMaterials.RenderQueue(ClassicMaterials.EffectiveRenderOrder(0, 1), false, false, true);
            Assert.That(shell, Is.LessThan(blendedFar));
        }
    }
}
