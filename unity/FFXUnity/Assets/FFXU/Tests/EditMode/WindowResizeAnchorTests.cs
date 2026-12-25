// FFXU (lane B610, mod-ui-repairs): a resize grip follows the pointer whichever edge of its window is pinned.
#nullable enable
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class WindowResizeAnchorTests
    {
        private static readonly Vector2 Min = new Vector2(100, 80), Max = new Vector2(900, 700), Room = new Vector2(1200, 700);

        /// <summary>Where the free edge of a window <paramref name="size"/> wide lies when column (or row)
        /// <paramref name="pin"/> of it is held at 0: 0 its near edge, 1 its middle, 2 its far edge.</summary>
        private static float FreeEdge(int pin, float size) => pin == 2 ? -size : pin == 1 ? size / 2 : size;

        [Test]
        public void TheFreeEdgeFollowsThePointerOnEveryAnchor()
        {
            var start = new Vector2(400, 300);
            var from = new Vector2(600, 400);
            var move = new Vector2(30, -20);
            for (int row = 0; row < 3; row++)
                for (int column = 0; column < 3; column++)
                {
                    var size = WindowResize.Step(start, from, from + move, Min, Max, Room, WindowResize.Grow(column, row));
                    string at = $"column {column}, row {row}";
                    Assert.That(FreeEdge(column, size.x) - FreeEdge(column, start.x), Is.EqualTo(move.x).Within(0.01f), at + ": across");
                    Assert.That(FreeEdge(row, size.y) - FreeEdge(row, start.y), Is.EqualTo(move.y).Within(0.01f), at + ": down");
                }
        }

        [Test]
        public void AWindowPinnedAtTheBottomRightStillStopsAtItsBounds()
        {
            var grow = WindowResize.Grow(2, 2);
            var start = new Vector2(400, 300);
            Assert.That(WindowResize.Step(start, Vector2.zero, new Vector2(-5000, -5000), Min, Max, new Vector2(700, 500), grow),
                Is.EqualTo(new Vector2(700, 500)), "pulled away from its corner it grows to the room it has");
            Assert.That(WindowResize.Step(start, Vector2.zero, new Vector2(5000, 5000), Min, Max, Room, grow),
                Is.EqualTo(Min), "pushed into its corner it shrinks to its minimum");
        }
    }
}
