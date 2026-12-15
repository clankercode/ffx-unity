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
            string doc = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", "docs", "dev-tools.md"));
            Assert.That(File.Exists(doc), Is.True, doc + " is missing");
            StringAssert.Contains("`" + flag, File.ReadAllText(doc), flag + " is not written up in docs/dev-tools.md");
        }
    }
}
