// FFXU (lane B291, capture-helper): a native plug-in without the capture entry points must say so, once per run.
using System.Text.RegularExpressions;
using FFXU.Interop;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace FFXU.Tests
{
    public sealed class CaptureNativeTests
    {
        [TearDown]
        public void Forget() => FfxGame.ForgetMissingEntries();

        // FfxGame's constructor loads the native library, so EditMode can't reach the reader's catch itself; this checks
        // the step the reader's and the Capture grant's EntryPointNotFoundException catches both call.
        [Test]
        public void MissingCaptureEntryPointWarnsOncePerRunWithTheRebuildCommand()
        {
            FfxGame.ForgetMissingEntries();
            Assert.That(FfxGame.MissingNative, Is.Empty, "nothing missing before a catch");
            LogAssert.Expect(LogType.Warning,
                new Regex("^ffx: native plug-in lacks ffxu_capture_record: rebuild with tools/native.sh install-unity$"));
            Assert.That(FfxGame.NoteMissingEntry("ffxu_capture_record"), Is.True, "the first miss warns");
            Assert.That(FfxGame.NoteMissingEntry("ffxu_capture_record"), Is.False, "the same miss warns once per run");
            LogAssert.Expect(LogType.Warning, new Regex("lacks ffxu_selfcheck_give_capture: rebuild with"));
            Assert.That(FfxGame.NoteMissingEntry("ffxu_selfcheck_give_capture"), Is.True, "another entry point warns too");
            LogAssert.NoUnexpectedReceived();
            Assert.That(FfxGame.MissingNative, Is.EqualTo(
                "native plug-in lacks ffxu_capture_record: rebuild with tools/native.sh install-unity; "
                + "native plug-in lacks ffxu_selfcheck_give_capture: rebuild with tools/native.sh install-unity"),
                "the self-check fails with this text");
        }
    }
}
