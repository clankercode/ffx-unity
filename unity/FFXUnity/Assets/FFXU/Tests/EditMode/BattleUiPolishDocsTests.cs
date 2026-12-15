// FFXU (lane B402 review): the self-test flags lane B402 added are written up in docs/dev-tools.md, where the
// other self-tests' flags are, so a later lane can find and rerun the checks.
#nullable enable
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class BattleUiPolishDocsTests
    {
        [TestCase("--battle-ui-then-flee")]
        [TestCase("--battle-ui-command")]
        [TestCase("--portrait-until")]
        [TestCase("--no-portrait-crop")]
        public void LaneB402FlagIsInDevTools(string flag)
        {
            string? doc = FindDevToolsDoc();
            Assert.That(doc, Is.Not.Null, "docs/dev-tools.md not found above " + Application.dataPath);
            StringAssert.Contains("`" + flag, File.ReadAllText(doc!), flag + " is not written up in docs/dev-tools.md");
        }

        // Walk up from the Unity project: tools/unity.sh runs tests in a mirror under .scratch/unity-mirror/, so the
        // repository root is not at a fixed depth.
        static string? FindDevToolsDoc()
        {
            DirectoryInfo? dir = new DirectoryInfo(Application.dataPath);
            while (dir != null)
            {
                string doc = Path.Combine(dir.FullName, "docs", "dev-tools.md");
                if (File.Exists(doc))
                    return doc;
                dir = dir.Parent;
            }
            return null;
        }
    }
}
