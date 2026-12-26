// FFXU (lane B432 review): the auto-battle record costs nothing when nobody reads it, a turn open across a
// takeover change is announced again, and ffxu.files refuses reserved device names and reads text without its mark.
using System;
using System.IO;
using FFXU.Modding;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class SmartAutobattleReviewTests
    {
        private static string Src(string rel) => File.ReadAllText(Path.Combine(Application.dataPath, "FFXU", rel));

        private static int Count(string text, string needle) =>
            text.Split(new[] { needle }, StringSplitOptions.None).Length - 1;

        [Test]
        public void AutoBattleRecordIsFetchedOnlyInFramesThatNeedIt()
        {
            string battle = Src("Runtime/UI/Battle/BattleData.cs");
            Assert.That(battle, Does.Contain("if (AutoBattleWanted) RefreshAutoBattleState(game);"));
            Assert.That(battle, Does.Contain("else if (AutoBattle.Fetched) AutoBattle.Clear();"));
            Assert.That(Count(battle, "BattleAutoBattleState("), Is.EqualTo(1), "one fetch site, behind the wanted flag");
            string runtime = Src("Runtime/Modding/ModRuntime.cs");
            Assert.That(runtime, Does.Contain("BattleData.AutoBattleWanted = on || _host.AutoBattleOwner != null;"));
            Assert.That(runtime, Does.Contain("SyncAutoBattleWanted();"));
        }

        [Test]
        public void TheWantedFlagIsClearedOutsideABattle()
        {
            // Build 208: set only inside a battle, the flag stayed true in the field after a battle fought with F4 on,
            // so every later game update fetched the record.
            string runtime = Src("Runtime/Modding/ModRuntime.cs");
            int outside = runtime.IndexOf("if (!_state.Battle)", runtime.IndexOf("private void AutoBattleEvents()"));
            Assert.That(outside, Is.GreaterThan(0));
            int ret = runtime.IndexOf("return;", outside);
            Assert.That(runtime.Substring(outside, ret - outside), Does.Contain("BattleData.AutoBattleWanted = false;"));
        }

        [Test]
        public void ATurnOpenAcrossATakeoverChangeIsAnnouncedAgain()
        {
            string api = Src("Runtime/Modding/ModHost.Api31.cs");
            // two places: who gets it (a take, and the way back after shared battles), and who loses it (a release, a stop,
            // and the step aside for shared battles). AutoBattleStepAsideTests counts the calls of each.
            Assert.That(Count(api, "svc.AutoBattleOwnerChanged();"), Is.EqualTo(2), "each giving and each letting go re-announces");
            foreach (string one in new[] { "_autoBattleOwner = m.Id;", " _autoBattleOwner = null;" })
                Assert.That(Count(api, one), Is.EqualTo(1), one + " only beside a re-announce");
            Assert.That(Src("Runtime/Modding/ModRuntime.cs"),
                Does.Contain("public void AutoBattleOwnerChanged() => _lastAutoBattleTurnSeq = 0;"));
        }

        [Test]
        public void DecodeTextSkipsTheByteOrderMark()
        {
            byte[] bom = { 0xEF, 0xBB, 0xBF, (byte)'h', (byte)'i' };
            Assert.That(ModHost.DecodeText(bom, bom.Length), Is.EqualTo("hi"));
            byte[] plain = { (byte)'a', 0xC3, 0xA9 };
            Assert.That(ModHost.DecodeText(plain, plain.Length), Is.EqualTo("aé"));
        }

        [Test]
        public void ReservedDeviceNamesAreRefusedWhateverTheExtension()
        {
            foreach (string bad in new[] { "NUL", "nul.jsonl", "CON.txt", "aux.json", "COM1.toml", "lpt9.txt" })
                Assert.That(ModHost.IsWindowsDeviceName(bad), Is.True, bad);
            foreach (string ok in new[] { "null.txt", "console.json", "com10.txt", "nul2.txt", "a.txt" })
                Assert.That(ModHost.IsWindowsDeviceName(ok), Is.False, ok);
        }
    }
}
