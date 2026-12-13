#nullable enable
using System;
using System.IO;
using System.Runtime.InteropServices;
using FFXU.Interop;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B277 (<c>party-bars</c>): fill rules, B94 HP colour classification, S.Lv progress maths, and USS rules.
    /// </summary>
    public sealed class PartyBarsTests
    {
        [Test]
        public void VitalFillHandlesZeroPartialFullOverMaxAndZeroMax()
        {
            Assert.That(PartyBars.VitalFill(0, 100), Is.EqualTo(0f));
            Assert.That(PartyBars.VitalFill(0, 0), Is.EqualTo(0f));
            Assert.That(PartyBars.VitalFill(50, 0), Is.EqualTo(0f));
            Assert.That(PartyBars.VitalFill(1, 4), Is.EqualTo(0.25f).Within(1e-5f));
            Assert.That(PartyBars.VitalFill(1782, 2761), Is.EqualTo(1782f / 2761f).Within(1e-5f));
            Assert.That(PartyBars.VitalFill(2044, 2044), Is.EqualTo(1f));
            Assert.That(PartyBars.VitalFill(9999, 2044), Is.EqualTo(1f)); // over-max clamp
        }

        [Test]
        public void HpClassificationFollowsB94ThresholdsAndKoWins()
        {
            Assert.That(PartyBars.ClassifyHp(200, 200), Is.EqualTo(BattleHudView.HpState.Normal));
            Assert.That(PartyBars.ClassifyHp(100, 200), Is.EqualTo(BattleHudView.HpState.Normal)); // 50% exact = Normal
            Assert.That(PartyBars.ClassifyHp(99, 200), Is.EqualTo(BattleHudView.HpState.Low));     // < 50% = Low
            Assert.That(PartyBars.ClassifyHp(51, 200), Is.EqualTo(BattleHudView.HpState.Low));
            Assert.That(PartyBars.ClassifyHp(50, 200), Is.EqualTo(BattleHudView.HpState.Critical)); // <= 25% = Critical
            Assert.That(PartyBars.ClassifyHp(1, 200), Is.EqualTo(BattleHudView.HpState.Critical));
            Assert.That(PartyBars.ClassifyHp(0, 200), Is.EqualTo(BattleHudView.HpState.Ko));        // 0 HP = KO
            Assert.That(PartyBars.ClassifyHp(150, 200, ko: true), Is.EqualTo(BattleHudView.HpState.Ko)); // KO wins
            Assert.That(PartyBars.ClassifyHp(0, 0), Is.EqualTo(BattleHudView.HpState.Normal));      // empty slot
            Assert.That(PartyBars.ClassifyHp(uint.MaxValue, uint.MaxValue), Is.EqualTo(BattleHudView.HpState.Normal));
        }

        [Test]
        public void SlvProgressComputesRatioClampsOverCapMaxSlvAndAeons()
        {
            Assert.That(PartyBars.SlvProgress(0, 0, 100), Is.EqualTo(0f));
            Assert.That(PartyBars.SlvProgress(2, 50, 200), Is.EqualTo(0.25f).Within(1e-5f));
            Assert.That(PartyBars.SlvProgress(2, 200, 200), Is.EqualTo(1f));
            Assert.That(PartyBars.SlvProgress(2, 500, 200), Is.EqualTo(1f));  // over-max clamp
            Assert.That(PartyBars.SlvProgress(2, 100, 0), Is.EqualTo(0f));    // unknown / zero denominator
            Assert.That(PartyBars.SlvProgress(99, 0, 22000), Is.EqualTo(1f)); // maxed S.Lv clamps to 1
            Assert.That(PartyBars.SlvProgress(99, 0, 0), Is.EqualTo(1f));     // maxed S.Lv clamps even without nextAp
            Assert.That(PartyBars.SlvProgress(99, 100, 200, isAeon: true), Is.EqualTo(0f)); // aeons never fill S.Lv
        }

        [Test]
        public void ApplyFillHidesEmptyAndShowsPositiveClampedWidth()
        {
            var fill = new VisualElement();
            PartyBars.ApplyFill(fill, 0f);
            Assert.That(fill.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(fill.style.width.value.value, Is.EqualTo(0f));

            PartyBars.ApplyFill(fill, -0.5f);
            Assert.That(fill.style.display.value, Is.EqualTo(DisplayStyle.None));

            PartyBars.ApplyFill(fill, 0.42f);
            Assert.That(fill.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(fill.style.width.value.value, Is.EqualTo(42f).Within(0.01f));

            PartyBars.ApplyFill(fill, 1.75f);
            Assert.That(fill.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(fill.style.width.value.value, Is.EqualTo(100f).Within(0.01f));
        }

        [Test]
        public void FieldPartyUssMatchesB94ColoursAndClassicSquareRule()
        {
            string uss = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime/UI/Resources/ffxu.uss"));
            Assert.That(uss, Does.Contain(".field-party-bar-hp { background-color: #84c8ba; }"));
            Assert.That(uss, Does.Contain(".field-party-bar-mp { background-color: #7fb2e8; }"));
            Assert.That(uss, Does.Contain(".field-party-bar-slv { background-color: #b79ee6; }"));
            int lowFill = uss.IndexOf(".field-party-hp.party-hp-low .field-party-bar-hp { background-color: #ffb044; }", System.StringComparison.Ordinal);
            int critFill = uss.IndexOf(".field-party-hp.party-hp-critical .field-party-bar-hp { background-color: #ff9052; }", System.StringComparison.Ordinal);
            int koVal = uss.IndexOf(".field-party-hp.party-hp-ko .field-party-val-hp { color: #ff9d8a; }", System.StringComparison.Ordinal);
            Assert.That(lowFill, Is.GreaterThanOrEqualTo(0));
            Assert.That(critFill, Is.GreaterThan(lowFill), "Critical HP bar rule comes after Low");
            Assert.That(koVal, Is.GreaterThan(critFill), "KO HP rule comes after Critical");
            Assert.That(uss, Does.Contain(".field-party-level.party-slv-max .field-party-bar-slv { background-color: #d4c4f7; }"));
            Assert.That(uss, Does.Contain(".field-party-classic .field-party-bar, .field-party-classic .field-party-bar-fill { border-radius: 0; }"));
        }

        [Test]
        public void PartyApEntryStructLayoutMatchesNativeAbi()
        {
            Assert.That(Marshal.SizeOf<PartyApEntry>(), Is.EqualTo(FfxGame.PartyApEntrySize));
            Assert.That(FfxGame.PartyApEntrySize, Is.EqualTo(12));
            Assert.That(Marshal.OffsetOf<PartyApEntry>(nameof(PartyApEntry.ApTowardNext)), Is.EqualTo((IntPtr)0));
            Assert.That(Marshal.OffsetOf<PartyApEntry>(nameof(PartyApEntry.NextSlvTotalAp)), Is.EqualTo((IntPtr)4));
            Assert.That(Marshal.OffsetOf<PartyApEntry>(nameof(PartyApEntry.SlvAvailable)), Is.EqualTo((IntPtr)8));
            Assert.That(Marshal.OffsetOf<PartyApEntry>(nameof(PartyApEntry.SlvSpent)), Is.EqualTo((IntPtr)9));
        }
    }
}
