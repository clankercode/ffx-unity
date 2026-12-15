// FFXU (lane B424, battle-ui-small): progressive name-fitting helper for battle command/item/magic/skill/gear rows.
// Keeps counts/MP costs whole (flex-shrink: 0) and steps long names through tighter font sizes and a compact 2-line
// wrap before any ellipsis truncation can occur.
#nullable enable
using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Battle
{
    public enum LabelFitTier : byte
    {
        Normal = 0,
        Tight = 1,
        Compact = 2,
        Small = 3,
        TwoLine = 4,
    }

    public static class BattleListRowFit
    {
        public const float BaseFontSize = 22f;
        private const float TightFontSize = 20f, TightLetterSpacing = -0.3f;
        private const float CompactFontSize = 18f, CompactLetterSpacing = -0.4f;
        private const float SmallFontSize = 16f, SmallLetterSpacing = -0.4f;
        private const float TwoLineFontSize = 13.5f, TwoLineLetterSpacing = -0.2f;
        private const float SafetyMargin = 2f;

        public const string ClassTight = "ui-row-label-fit-1";
        public const string ClassCompact = "ui-row-label-fit-2";
        public const string ClassSmall = "ui-row-label-fit-3";
        public const string ClassTwoLine = "ui-row-label-fit-wrap";

        /// <summary>
        /// Chooses the tightest fitting tier for a row name given its available width and single-line width at
        /// <paramref name="baseFontSize"/>. Prefers slight shrink/squeeze on one line, then a compact 2-line wrap,
        /// before falling back to ellipsis.
        /// </summary>
        public static LabelFitTier ChooseTier(float availableWidth, float singleLineWidthAtBase, float baseFontSize, int charCount)
        {
            if (availableWidth <= 1f || singleLineWidthAtBase <= 0f || charCount <= 0) return LabelFitTier.Normal;
            if (baseFontSize <= 1f) baseFontSize = BaseFontSize;
            float budget = availableWidth - SafetyMargin;
            if (singleLineWidthAtBase <= budget) return LabelFitTier.Normal;

            int gaps = Math.Max(0, charCount - 1);
            if (singleLineWidthAtBase * (TightFontSize / baseFontSize) + gaps * TightLetterSpacing <= budget)
                return LabelFitTier.Tight;
            if (singleLineWidthAtBase * (CompactFontSize / baseFontSize) + gaps * CompactLetterSpacing <= budget)
                return LabelFitTier.Compact;
            if (singleLineWidthAtBase * (SmallFontSize / baseFontSize) + gaps * SmallLetterSpacing <= budget)
                return LabelFitTier.Small;
            return LabelFitTier.TwoLine;
        }

        public static float LetterSpacingOf(LabelFitTier tier) => tier switch
        {
            LabelFitTier.Tight => TightLetterSpacing,
            LabelFitTier.Compact => CompactLetterSpacing,
            LabelFitTier.Small => SmallLetterSpacing,
            LabelFitTier.TwoLine => TwoLineLetterSpacing,
            _ => 0f,
        };

        public static float FontSizeOf(LabelFitTier tier) => tier switch
        {
            LabelFitTier.Tight => TightFontSize,
            LabelFitTier.Compact => CompactFontSize,
            LabelFitTier.Small => SmallFontSize,
            LabelFitTier.TwoLine => TwoLineFontSize,
            _ => BaseFontSize,
        };

        public static void ApplyTier(Label label, LabelFitTier tier)
        {
            label.EnableInClassList(ClassTight, tier == LabelFitTier.Tight);
            label.EnableInClassList(ClassCompact, tier == LabelFitTier.Compact);
            label.EnableInClassList(ClassSmall, tier == LabelFitTier.Small);
            label.EnableInClassList(ClassTwoLine, tier == LabelFitTier.TwoLine);
        }

        /// <summary>
        /// Normalizes a <see cref="VisualElement.MeasureTextSize"/> width measured at the label's current resolved
        /// style back to <see cref="BaseFontSize"/> with zero letter-spacing so tier selection is stable across
        /// repeated layout passes.
        /// </summary>
        public static float NormalizeWidthToBase(Label label, LabelFitTier currentTier, float measuredWidth, int charCount)
        {
            if (measuredWidth <= 0f) return 0f;
            float curFont = label.resolvedStyle.fontSize;
            if (!float.IsFinite(curFont) || curFont <= 1f) curFont = FontSizeOf(currentTier);
            float curSpacing = LetterSpacingOf(currentTier);
            int gaps = Math.Max(0, charCount - 1);
            float unspaced = Math.Max(1f, measuredWidth - gaps * curSpacing);
            return unspaced * (BaseFontSize / curFont);
        }
    }
}
