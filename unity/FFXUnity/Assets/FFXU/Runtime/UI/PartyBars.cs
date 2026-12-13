#nullable enable
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Lane B277 (<c>party-bars</c>): shared fill ratios, B94 HP colour classification, and thin meter elements for
    /// HP, MP, and S.Lv progress bars in the Triangle menu's party table and Formation page.
    /// </summary>
    internal static class PartyBars
    {
        /// <summary>Maximum unspent Sphere Levels in FFX (<c>ply_save +0x3b</c> caps at 99).</summary>
        internal const byte MaxSphereLevels = 99;

        internal const string HpKoClass = "party-hp-ko";
        internal const string SlvMaxClass = "party-slv-max";

        /// <summary>
        /// Computes a vital bar's normalized fill in <c>[0, 1]</c>: 0 when empty or max is 0, 1 when full or over-max.
        /// </summary>
        internal static float VitalFill(uint current, uint max)
        {
            if (max == 0u || current == 0u) return 0f;
            if (current >= max) return 1f;
            return Mathf.Clamp01((float)((double)current / max));
        }

        /// <summary>
        /// Classifies HP using lane B94's colour rule (<see cref="BattleHudView.ClassifyHp"/>): KO wins over
        /// everything, 25% or less is Critical (red-orange), strictly below 50% is Low (orange), 50%+ is Normal.
        /// An uninitialized <c>0 / 0</c> slot stays Normal (with 0 fill).
        /// </summary>
        internal static BattleHudView.HpState ClassifyHp(uint hp, uint maxHp) =>
            ClassifyHp(hp, maxHp, maxHp > 0u && hp == 0u);

        /// <summary>
        /// Classifies HP with an explicit KO flag (KO always wins over ratio thresholds).
        /// </summary>
        internal static BattleHudView.HpState ClassifyHp(uint hp, uint maxHp, bool ko)
        {
            if (ko) return BattleHudView.HpState.Ko;
            if (maxHp == 0u) return BattleHudView.HpState.Normal;
            if (hp <= (uint)int.MaxValue && maxHp <= (uint)int.MaxValue)
                return BattleHudView.ClassifyHp((int)hp, (int)maxHp, dead: false);
            // Scale huge uints into int range while preserving ratio and non-zero positivity.
            uint scaledHp = hp >> 1;
            uint scaledMax = maxHp >> 1;
            if (scaledHp == 0u && hp > 0u) scaledHp = 1u;
            if (scaledMax == 0u) scaledMax = 1u;
            return BattleHudView.ClassifyHp((int)scaledHp, (int)scaledMax, dead: false);
        }

        /// <summary>
        /// Computes normalized S.Lv progress in <c>[0, 1]</c> from AP toward the next level and required AP
        /// (<c>MsGetNextAP</c>). Clamps to 1 at max S.Lv (99) and to <c>[0, 1]</c> for over-cap AP; aeons return 0.
        /// </summary>
        internal static float SlvProgress(byte sphereLevels, uint apTowardNext, uint nextSlvTotalAp, bool isAeon = false)
        {
            if (isAeon) return 0f;
            if (sphereLevels >= MaxSphereLevels) return 1f;
            if (nextSlvTotalAp == 0u || apTowardNext == 0u) return 0f;
            if (apTowardNext >= nextSlvTotalAp) return 1f;
            return Mathf.Clamp01((float)((double)apTowardNext / nextSlvTotalAp));
        }

        /// <summary>
        /// Applies a normalized fill ratio to a bar's fill element without redundant style writes.
        /// Zero hides the fill so rounded corners never leave a stray pixel; positive ratios clamp to <c>(0..100%]</c>.
        /// </summary>
        internal static void ApplyFill(VisualElement fill, float ratio)
        {
            float clamped = Mathf.Clamp01(ratio);
            bool positive = clamped > 0f;
            Ui.Show(fill, positive);
            var want = Length.Percent(positive ? clamped * 100f : 0f);
            if (fill.style.width != want) fill.style.width = want;
        }

        /// <summary>Applies B94's HP state classes (<c>party-hp-low</c>, <c>party-hp-critical</c>, <c>party-hp-ko</c>).</summary>
        internal static void ApplyHpClasses(VisualElement target, BattleHudView.HpState state)
        {
            target.EnableInClassList(BattleHudView.HpLowClass, state == BattleHudView.HpState.Low);
            target.EnableInClassList(BattleHudView.HpCriticalClass, state == BattleHudView.HpState.Critical);
            target.EnableInClassList(HpKoClass, state == BattleHudView.HpState.Ko);
        }

        /// <summary>
        /// Builds a vertical metered cell: a non-rich-text <see cref="Label"/> over a thin bar track and fill element.
        /// </summary>
        internal static (VisualElement Cell, Label Value, VisualElement Fill) MeteredCell(
            VisualElement parent,
            string cellClass,
            string valueClass,
            string trackClass,
            string fillClass,
            string kindClass,
            bool ignorePicking = true)
        {
            var mode = ignorePicking ? PickingMode.Ignore : PickingMode.Position;
            var cell = new VisualElement { pickingMode = mode };
            cell.AddToClassList(cellClass);
            parent.Add(cell);

            var value = Ui.Label(cell, valueClass, "");
            value.enableRichText = false;
            value.pickingMode = mode;

            var track = new VisualElement { pickingMode = PickingMode.Ignore };
            track.AddToClassList(trackClass);
            cell.Add(track);

            var fill = new VisualElement { pickingMode = PickingMode.Ignore };
            fill.AddToClassList(fillClass);
            fill.AddToClassList(kindClass);
            track.Add(fill);
            Ui.Show(fill, false);

            return (cell, value, fill);
        }
    }
}
