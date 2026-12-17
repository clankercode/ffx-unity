// FFXU (lane B520 item 4): the camera class summaries must not describe the old "Free always held" rule.
#nullable enable
using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// Lane B520 item 4: <c>CameraModes</c> and <c>CameraMath.Effective</c> described Free as always held, before the
    /// owner ruled (2026-12-17) that the field's Free holds on entry, a battle's free camera holds nothing until P,
    /// and P toggles the hold in both. This guard fails if either summary brings the old words back.
    /// </summary>
    public sealed class CameraSummaryGuardTests
    {
        private static string ReadRuntime(string relative)
        {
            string root = Path.Combine(Application.dataPath, "FFXU", "Runtime");
            string path = Path.Combine(root, relative);
            Assert.That(File.Exists(path), Is.True, "missing runtime file: " + path);
            return File.ReadAllText(path);
        }

        [Test]
        public void CameraSummariesDoNotDescribeTheOldAlwaysHeldRule()
        {
            string modes = ReadRuntime(Path.Combine("Cameras", "CameraModes.cs"));
            string math = ReadRuntime(Path.Combine("Cameras", "CameraMath.cs"));

            Assert.That(modes, Does.Not.Contain("the game held at its frame boundary"),
                "CameraModes: Free is not held merely by being drawn (field entry holds; battle never does)");
            Assert.That(modes, Does.Not.Contain("none of the player's input reaching it"),
                "CameraModes: in a battle's free camera the input reaches the game until P");
            Assert.That(math, Does.Not.Contain("Free always (the game is held anyway)"),
                "CameraMath.Effective: Free is drawn always; it is not held always");
        }
    }
}
