// FFXU (lane B375, overhead-badges): shared over-head battle badge registry, zero-overlap row layout,
// built-in counted status badges (Doom and finite turn-counted statuses), and smoothed head anchor.
using System;
using System.Collections.Generic;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using UnityEngine;

namespace FFXU.Modding
{
    /// <summary>One badge registered for a battler (built-in or Lua mod API 20).</summary>
    public sealed class ModBadge
    {
        public const string BuiltInModId = "__builtin__";
        public const uint DefaultTextColor = 0xF4F5F9;
        public const uint DefaultBgColor = 0x0B1922;
        public const uint DoomTextColor = 0xFF7A9C;
        public const uint DoomBgColor = 0x220B16;
        public const uint DoomClassicColor = 0x983E42;
        public const uint BuffBadgeColor = 0x7EF7D6;
        public const uint DebuffBadgeColor = 0xFF9C7A;
        public const float DefaultHeight = 22f;

        public string ModId = "";
        public int Battler;
        public string Id = "";
        public string Text = "";
        public string IconPath = "";
        public int Priority;
        public uint Color = DefaultTextColor;
        public uint BgColor = DefaultBgColor;
        public float Height = DefaultHeight;
        public bool Bare;
        public bool Pulse;
        public int PulseInit;
        public int PulseCount;
        public ModShow Show = ModShow.Battle;
        public long Order;
        internal bool Seen;

        public bool IsBuiltIn => string.Equals(ModId, BuiltInModId, StringComparison.Ordinal);
        public bool HasText => !string.IsNullOrEmpty(Text);
        public bool HasIcon => !string.IsNullOrEmpty(IconPath);
    }

    /// <summary>Retained per-battler badge registry owned by <see cref="ModHost"/> (mod + built-in badges).</summary>
    public sealed class ModBadgeRegistry
    {
        public const int MaxBadgesPerMod = 64;
        public const int MaxBadgesPerModPerBattler = 8;
        public const int MaxModBadgesPerBattler = 16;
        public const int DoomPriority = 1000;
        public const int CountedStatusPriority = 500;
        public const string DoomBadgeId = "status_doom";

        private static readonly string[] CountedBadgeIds = BuildCountedBadgeIds();

        private static string[] BuildCountedBadgeIds()
        {
            var ids = new string[BattleStatuses.Counted.Length];
            for (int i = 0; i < ids.Length; i++) ids[i] = "status_" + BattleStatuses.Counted[i].Id;
            return ids;
        }

        private readonly List<ModBadge> _badges = new List<ModBadge>(32);
        private long _nextOrder;
        private ulong _builtInSig;
        private bool _builtInSigValid;

        public IReadOnlyList<ModBadge> Badges => _badges;
        public int Version { get; private set; }

        public ModBadge Find(string modId, int battler, string id)
        {
            for (int i = 0; i < _badges.Count; i++)
            {
                var b = _badges[i];
                if (b.Battler == battler
                    && string.Equals(b.ModId, modId, StringComparison.Ordinal)
                    && string.Equals(b.Id, id, StringComparison.Ordinal))
                    return b;
            }
            return null;
        }

        public int CountForMod(string modId)
        {
            int n = 0;
            for (int i = 0; i < _badges.Count; i++)
                if (string.Equals(_badges[i].ModId, modId, StringComparison.Ordinal)) n++;
            return n;
        }

        public int CountForModOnBattler(string modId, int battler)
        {
            int n = 0;
            for (int i = 0; i < _badges.Count; i++)
                if (_badges[i].Battler == battler && string.Equals(_badges[i].ModId, modId, StringComparison.Ordinal)) n++;
            return n;
        }

        public int CountModBadgesOnBattler(int battler)
        {
            int n = 0;
            for (int i = 0; i < _badges.Count; i++)
                if (_badges[i].Battler == battler && !_badges[i].IsBuiltIn) n++;
            return n;
        }

        public ModBadge Set(string modId, int battler, string id, string text, string iconPath, int priority,
            uint color, uint bgColor, float height, bool bare, bool pulse, int pulseInit, int pulseCount, ModShow show)
        {
            var b = Find(modId, battler, id);
            bool added = b == null;
            if (added)
            {
                b = new ModBadge { ModId = modId, Battler = battler, Id = id, Order = ++_nextOrder };
                _badges.Add(b);
            }
            string t = text ?? "";
            string ic = iconPath ?? "";
            bool changed = added
                || !string.Equals(b.Text, t, StringComparison.Ordinal)
                || !string.Equals(b.IconPath, ic, StringComparison.Ordinal)
                || b.Priority != priority
                || b.Color != color
                || b.BgColor != bgColor
                || Math.Abs(b.Height - height) > 0.01f
                || b.Bare != bare
                || b.Pulse != pulse
                || b.PulseInit != pulseInit
                || b.PulseCount != pulseCount
                || b.Show != show;
            if (changed)
            {
                b.Text = t;
                b.IconPath = ic;
                b.Priority = priority;
                b.Color = color;
                b.BgColor = bgColor;
                b.Height = height;
                b.Bare = bare;
                b.Pulse = pulse;
                b.PulseInit = pulseInit;
                b.PulseCount = pulseCount;
                b.Show = show;
                Version++;
            }
            b.Seen = true;
            return b;
        }

        public bool Remove(string modId, int battler, string id)
        {
            for (int i = _badges.Count - 1; i >= 0; i--)
            {
                var b = _badges[i];
                if (b.Battler == battler
                    && string.Equals(b.ModId, modId, StringComparison.Ordinal)
                    && string.Equals(b.Id, id, StringComparison.Ordinal))
                {
                    _badges.RemoveAt(i);
                    Version++;
                    return true;
                }
            }
            return false;
        }

        public int ClearMod(string modId, int battler = -1)
        {
            int removed = 0;
            for (int i = _badges.Count - 1; i >= 0; i--)
            {
                var b = _badges[i];
                if (!string.Equals(b.ModId, modId, StringComparison.Ordinal)) continue;
                if (battler >= 0 && b.Battler != battler) continue;
                _badges.RemoveAt(i);
                removed++;
            }
            if (removed > 0) Version++;
            if (string.Equals(modId, ModBadge.BuiltInModId, StringComparison.Ordinal)) _builtInSigValid = false;
            return removed;
        }

        /// <summary>Clears every badge (both mod and built-in), e.g. on battle end.</summary>
        public int ClearAll()
        {
            int removed = _badges.Count;
            if (removed == 0) { _builtInSigValid = false; return 0; }
            _badges.Clear();
            _builtInSigValid = false;
            Version++;
            return removed;
        }

        /// <summary>
        /// Updates built-in badges for Doom (<c>+0x5c8</c>) and (in Remastered) finite turn-counted statuses
        /// (<c>+0x608..+0x614</c> in <c>1..253</c> where <c>STATUS_COUNT_EFFECTS</c> counts turns).
        /// Classic shows what the original game shows: bare pulsing Doom digits only. Zero heap allocations on
        /// steady-state frames and counter ticks.
        /// </summary>
        public void SyncBuiltIns(ModState state, bool classic)
        {
            if (state == null) return;
            ulong sig = ComputeBuiltInSignature(state, classic);
            if (_builtInSigValid && sig == _builtInSig) return;
            _builtInSig = sig;
            _builtInSigValid = true;

            for (int i = 0; i < _badges.Count; i++)
                if (_badges[i].IsBuiltIn) _badges[i].Seen = false;

            if (state.Battle)
            {
                var battlers = state.Battlers;
                for (int i = 0; i < battlers.Count; i++)
                {
                    var mb = battlers[i];
                    if (mb.Dead || !mb.HasStatusCounters) continue;

                    // 1. Doom (+0x616 bit 14, counter +0x5c8, init +0x5c9)
                    bool hasDoom = mb.HasStatusMask && (mb.StatusMask & (1UL << BattleStatuses.BitDoom)) != 0;
                    if (hasDoom && mb.DoomCounter > 0)
                    {
                        string text = BattleStatuses.FormatDoomBadge(mb.DoomCounter, classic);
                        int init = mb.DoomStart > 0 ? mb.DoomStart : mb.DoomCounter;
                        Set(ModBadge.BuiltInModId, mb.Index, DoomBadgeId, text, "", DoomPriority,
                            classic ? ModBadge.DoomClassicColor : ModBadge.DoomTextColor,
                            ModBadge.DoomBgColor, classic ? 26f : ModBadge.DefaultHeight,
                            bare: classic, pulse: true, pulseInit: init, pulseCount: mb.DoomCounter,
                            show: ModShow.Battle);
                    }

                    // 2. Finite turn-counted statuses (+0x608..+0x614) in Remastered only
                    if (!classic)
                    {
                        var defs = BattleStatuses.Counted;
                        for (int k = 0; k < defs.Length; k++)
                        {
                            if (!defs[k].TurnCounted) continue;
                            byte raw = mb.StatusCounter(k);
                            if (!BattleStatuses.IsFiniteCounter(raw)) continue;
                            string text = BattleStatuses.FormatCountedBadge(k, raw);
                            uint col = defs[k].Kind == BattleStatusKind.Buff
                                ? ModBadge.BuffBadgeColor
                                : ModBadge.DebuffBadgeColor;
                            Set(ModBadge.BuiltInModId, mb.Index, CountedBadgeIds[k], text, "",
                                CountedStatusPriority - k, col, ModBadge.DefaultBgColor,
                                21f, bare: false, pulse: false, pulseInit: 0, pulseCount: 0,
                                show: ModShow.Battle);
                        }
                    }
                }
            }

            bool removed = false;
            for (int i = _badges.Count - 1; i >= 0; i--)
            {
                if (_badges[i].IsBuiltIn && !_badges[i].Seen)
                {
                    _badges.RemoveAt(i);
                    removed = true;
                }
            }
            if (removed) Version++;
        }

        private static ulong ComputeBuiltInSignature(ModState state, bool classic)
        {
            ulong h = 14695981039346656037UL;
            Mix(ref h, state.Battle ? 1UL : 0UL);
            Mix(ref h, classic ? 1UL : 0UL);
            if (!state.Battle) return h;
            var battlers = state.Battlers;
            Mix(ref h, (ulong)battlers.Count);
            for (int i = 0; i < battlers.Count; i++)
            {
                var mb = battlers[i];
                Mix(ref h, (ulong)(uint)mb.Index);
                Mix(ref h, mb.Dead ? 1UL : 0UL);
                Mix(ref h, mb.HasStatusMask ? mb.StatusMask : 0UL);
                Mix(ref h, mb.HasStatusCounters ? 1UL : 0UL);
                Mix(ref h, (ulong)(uint)mb.DoomCounter);
                Mix(ref h, (ulong)(uint)mb.DoomStart);
                Mix(ref h, mb.StatusCountersLo);
                Mix(ref h, mb.StatusCountersHi);
            }
            return h;
        }

        private static void Mix(ref ulong h, ulong v)
        {
            h ^= v;
            h *= 1099511628211UL;
        }

        /// <summary>Collects active badges for <paramref name="battler"/> sorted by priority desc, registration order asc. Zero alloc.</summary>
        public int CollectForBattler(int battler, ModShow activeShow, List<ModBadge> into)
        {
            into.Clear();
            for (int i = 0; i < _badges.Count; i++)
            {
                var b = _badges[i];
                if (b.Battler != battler || (b.Show & activeShow) == 0) continue;
                into.Add(b);
            }
            // Insertion sort: Priority descending, ties by Order ascending
            for (int i = 1; i < into.Count; i++)
            {
                var cur = into[i];
                int j = i;
                while (j > 0 && CompareOrder(cur, into[j - 1]) < 0)
                {
                    into[j] = into[j - 1];
                    j--;
                }
                into[j] = cur;
            }
            return into.Count;
        }

        private static int CompareOrder(ModBadge a, ModBadge b)
        {
            if (a.Priority != b.Priority) return b.Priority.CompareTo(a.Priority);
            return a.Order.CompareTo(b.Order);
        }

        /// <summary>Collects distinct battler indices that have at least one badge visible under <paramref name="activeShow"/>. Zero alloc.</summary>
        public int CollectBattlers(ModShow activeShow, List<int> into)
        {
            into.Clear();
            for (int i = 0; i < _badges.Count; i++)
            {
                var b = _badges[i];
                if ((b.Show & activeShow) == 0) continue;
                int idx = b.Battler;
                bool dup = false;
                for (int k = 0; k < into.Count; k++)
                    if (into[k] == idx) { dup = true; break; }
                if (!dup) into.Add(idx);
            }
            return into.Count;
        }
    }

    /// <summary>
    /// Pure, deterministic, zero-allocation layout engine for per-battler over-head badge rows.
    /// Lays badges out in one horizontal row above the battler's bar/head, shrinking cleanly and wrapping bottom-up
    /// only on extreme narrow screens or very large badge counts so badges never overlap each other, any bar, or HUD.
    /// </summary>
    public static class BadgeRowLayout
    {
        public struct BadgeMeasure
        {
            public int Index;
            public float Width;
            public float Height;
            public bool Bare;
        }

        public struct PlacedBadge
        {
            public int Index;
            public Rect Rect;
            public float TextScale;
        }

        /// <summary>Measures one badge in panel pixels at <paramref name="scale"/> (<c>canvasH / 1080</c>).</summary>
        public static void MeasureBadge(ModBadge b, float scale, float iconAspect, out float width, out float height)
        {
            float s = Mathf.Max(0.35f, scale);
            float fontSize = FontSizeFor(b, s);
            float minH = b.Bare ? fontSize + 2f : fontSize + 7f * s;
            height = Mathf.Max(minH, b.Height * s);
            float textW = b.HasText ? HudGeom.EstimateTextWidth(b.Text, fontSize, 0.25f * s) : 0f;
            float iconH = b.HasText ? Mathf.Max(10f, height - 4f * s) : height;
            float iconW = b.HasIcon ? iconH * Mathf.Clamp(iconAspect > 0f ? iconAspect : 1f, 0.5f, 2f) : 0f;
            float padX = b.Bare ? (b.HasText ? 2f * s : 0f) : 6.5f * s;
            float innerGap = (b.HasIcon && b.HasText) ? 4f * s : 0f;
            width = Mathf.Max(height * 0.65f, padX * 2f + iconW + innerGap + textW);
        }

        public static float FontSizeFor(ModBadge b, float scale)
        {
            float s = Mathf.Max(0.35f, scale);
            return Mathf.Max(9f, (b.Bare && b.Pulse ? 18f : 12.5f) * s);
        }

        /// <summary>
        /// Computes FFX's exact pulsing Doom colour (<c>MsNumberDrawProcess</c>):
        /// <c>phase += init / (count + 1) * 0.125</c> per 30 Hz game tick, <c>t = sin(phase) + 1</c>,
        /// <c>r = t*12 + 140</c>, <c>g = t*12 + 50</c>, <c>b = t*6 + 60</c>.
        /// </summary>
        public static uint DoomPulseColor(double animNow, int init, int count, bool classic)
        {
            float c = Math.Max(0, count);
            float spd = Math.Max(1, init) / (c + 1f) * 0.125f * 30f;
            float t = Mathf.Sin((float)(animNow * spd)) + 1f; // [0..2]
            if (classic)
            {
                uint r = (uint)Mathf.Clamp(Mathf.RoundToInt(t * 12f + 140f), 0, 255);
                uint g = (uint)Mathf.Clamp(Mathf.RoundToInt(t * 12f + 50f), 0, 255);
                uint b = (uint)Mathf.Clamp(Mathf.RoundToInt(t * 6f + 60f), 0, 255);
                return (r << 16) | (g << 8) | b;
            }
            // Remastered: brighter crimson-magenta pulse matching the game's cadence for crisp legibility on dark pill
            return HudGeom.MixRgb(0xE84B6E, 0xFFB0C4, t * 0.5f);
        }

        /// <summary>
        /// Lays out <paramref name="items"/> in a horizontal row centred on <paramref name="anchorCenterX"/> with its
        /// bottom edge at <paramref name="anchorBottomY"/>, clamped cleanly inside <paramref name="viewport"/>.
        /// Shrinks uniformly down to <paramref name="minScale"/> before wrapping bottom-up into additional rows so
        /// zero badges ever overlap each other or escape <paramref name="viewport"/>. Zero heap allocations.
        /// </summary>
        public static int LayoutRow(ReadOnlySpan<BadgeMeasure> items, float anchorCenterX, float anchorBottomY,
            Rect viewport, float gap, float rowGap, float minScale, Span<PlacedBadge> output, out Rect rowBounds)
        {
            rowBounds = default;
            int n = Math.Min(items.Length, output.Length);
            if (n <= 0
                || !float.IsFinite(anchorCenterX) || !float.IsFinite(anchorBottomY)
                || !float.IsFinite(viewport.x) || !float.IsFinite(viewport.y)
                || !float.IsFinite(viewport.width) || !float.IsFinite(viewport.height)
                || viewport.width <= 1f || viewport.height <= 1f)
                return 0;

            float safeGap = Mathf.Max(1f, gap);
            float safeRowGap = Mathf.Max(1f, rowGap);
            float minK = Mathf.Clamp(minScale, 0.35f, 1f);

            float sumW = 0f, maxItemW = 0f, maxItemH = 0f;
            for (int i = 0; i < n; i++)
            {
                float iw = Mathf.Max(2f, items[i].Width);
                float ih = Mathf.Max(2f, items[i].Height);
                sumW += iw;
                if (iw > maxItemW) maxItemW = iw;
                if (ih > maxItemH) maxItemH = ih;
            }
            float naturalW = sumW + (n - 1) * safeGap;

            // Choose scale: 1.0 if fits on one row; shrink down to minK if that makes it fit on one row;
            // otherwise use minK (or smaller if a single badge exceeds viewport width) and wrap cleanly bottom-up.
            float k = 1f;
            bool wrap = false;
            if (naturalW > viewport.width)
            {
                // Exact single-row scale factor accounting for effGap = max(1, safeGap * k)
                float singleRowK = viewport.width / Math.Max(1f, naturalW);
                if (safeGap * singleRowK < 1f)
                    singleRowK = (viewport.width - (n - 1) * 1f) / Math.Max(1f, sumW);
                if (singleRowK >= minK)
                {
                    k = Mathf.Clamp(singleRowK, minK, 1f);
                }
                else
                {
                    k = minK;
                    if (maxItemW * k > viewport.width)
                        k = Mathf.Max(0.25f, viewport.width / maxItemW);
                    wrap = true;
                }
            }

            float effGap = Mathf.Max(1f, safeGap * k);
            float effRowGap = Mathf.Max(1f, safeRowGap * k);

            const int MaxLines = 16;
            Span<int> lineStart = stackalloc int[MaxLines];
            Span<int> lineCount = stackalloc int[MaxLines];
            Span<float> lineW = stackalloc float[MaxLines];
            Span<float> lineH = stackalloc float[MaxLines];
            int lines = 0;

            if (!wrap)
            {
                lineStart[0] = 0;
                lineCount[0] = n;
                lineW[0] = sumW * k + (n - 1) * effGap;
                lineH[0] = maxItemH * k;
                lines = 1;
            }
            else
            {
                int idx = 0;
                while (idx < n && lines < MaxLines)
                {
                    int start = idx;
                    float curW = 0f, curH = 0f;
                    int cnt = 0;
                    while (idx < n)
                    {
                        float iw = Mathf.Max(2f, items[idx].Width) * k;
                        float ih = Mathf.Max(2f, items[idx].Height) * k;
                        float addW = cnt == 0 ? iw : effGap + iw;
                        if (cnt > 0 && curW + addW > viewport.width + 0.01f && lines + 1 < MaxLines)
                            break;
                        curW += addW;
                        if (ih > curH) curH = ih;
                        cnt++;
                        idx++;
                    }
                    lineStart[lines] = start;
                    lineCount[lines] = cnt;
                    lineW[lines] = curW;
                    lineH[lines] = curH;
                    lines++;
                }
            }

            // Compute total stack height; shrink vertically too if an extreme stack exceeds viewport height
            float totalH = 0f;
            float maxLineW = 0f;
            for (int l = 0; l < lines; l++)
            {
                totalH += lineH[l];
                if (l > 0) totalH += effRowGap;
                if (lineW[l] > maxLineW) maxLineW = lineW[l];
            }
            if (totalH > viewport.height && totalH > 1f)
            {
                float vk = viewport.height / totalH;
                k *= vk;
                effGap = Mathf.Max(1f, effGap * vk);
                effRowGap = Mathf.Max(1f, effRowGap * vk);
                totalH = 0f;
                maxLineW = 0f;
                for (int l = 0; l < lines; l++)
                {
                    float lw = 0f, lh = 0f;
                    int s0 = lineStart[l], c0 = lineCount[l];
                    for (int i = 0; i < c0; i++)
                    {
                        float iw = Mathf.Max(2f, items[s0 + i].Width) * k;
                        float ih = Mathf.Max(2f, items[s0 + i].Height) * k;
                        lw += (i == 0 ? iw : effGap + iw);
                        if (ih > lh) lh = ih;
                    }
                    lineW[l] = lw;
                    lineH[l] = lh;
                    totalH += lh + (l > 0 ? effRowGap : 0f);
                    if (lw > maxLineW) maxLineW = lw;
                }
            }

            // Stack lines bottom-up from clamped bottom edge
            float clampedBottom = Mathf.Clamp(anchorBottomY, viewport.yMin + totalH, viewport.yMax);
            float curBottom = clampedBottom;
            bool hasBounds = false;
            int outCount = 0;

            for (int l = 0; l < lines; l++)
            {
                float lw = lineW[l];
                float lh = lineH[l];
                float lx = Mathf.Clamp(anchorCenterX - lw * 0.5f, viewport.xMin, Mathf.Max(viewport.xMin, viewport.xMax - lw));
                float lineTop = curBottom - lh;
                float x = lx;
                int s0 = lineStart[l], c0 = lineCount[l];
                for (int i = 0; i < c0; i++)
                {
                    int itemIdx = s0 + i;
                    float iw = Mathf.Max(2f, items[itemIdx].Width) * k;
                    float ih = Mathf.Max(2f, items[itemIdx].Height) * k;
                    float iy = lineTop + (lh - ih) * 0.5f;
                    var r = new Rect(x, iy, iw, ih);
                    output[outCount++] = new PlacedBadge
                    {
                        Index = items[itemIdx].Index,
                        Rect = r,
                        TextScale = k,
                    };
                    rowBounds = hasBounds
                        ? Rect.MinMaxRect(Mathf.Min(rowBounds.xMin, r.xMin), Mathf.Min(rowBounds.yMin, r.yMin),
                            Mathf.Max(rowBounds.xMax, r.xMax), Mathf.Max(rowBounds.yMax, r.yMax))
                        : r;
                    hasBounds = true;
                    x += iw + effGap;
                }
                curBottom = lineTop - effRowGap;
            }
            return outCount;
        }

        /// <summary>Shifts a laid-out badge row clear of all <paramref name="keepOuts"/> inside <paramref name="viewport"/>.</summary>
        public static Rect PlaceRowAvoiding(Rect baseRowBounds, Rect viewport, ReadOnlySpan<HudKeepOut> keepOuts,
            float gap, Vector2 prevOffset, bool wasPlaced, float motion, out Vector2 newOffset)
        {
            newOffset = default;
            if (!float.IsFinite(baseRowBounds.x) || !float.IsFinite(baseRowBounds.y)
                || !float.IsFinite(baseRowBounds.width) || !float.IsFinite(baseRowBounds.height)
                || baseRowBounds.width <= 0.5f || baseRowBounds.height <= 0.5f)
                return baseRowBounds;
            if (!float.IsFinite(prevOffset.x) || !float.IsFinite(prevOffset.y))
            {
                prevOffset = Vector2.zero;
                wasPlaced = false;
            }
            float margin = HudAvoidance.DefaultMargin(gap);
            Vector2 targetOff = HudAvoidance.Resolve(baseRowBounds, keepOuts, viewport, gap, margin, prevOffset.y, wasPlaced);
            Vector2 curOff = HudAvoidance.StepOffset(prevOffset, targetOff, wasPlaced, motion);
            Rect finalRect = HudAvoidance.ClampToViewport(
                new Rect(baseRowBounds.x + curOff.x, baseRowBounds.y + curOff.y, baseRowBounds.width, baseRowBounds.height),
                viewport);
            newOffset = new Vector2(finalRect.x - baseRowBounds.x, finalRect.y - baseRowBounds.y);
            return finalRect;
        }
    }

    /// <summary>
    /// Lane B375: smooths per-battler head anchors in 3D world space (eliminating idle breathing/hovering bone bobbing
    /// while staying 100% locked to camera pans and cuts) plus a tiny 2D screen-space deadzone to absorb sub-pixel
    /// camera shimmer. Zero per-frame heap allocations.
    /// </summary>
    public sealed class OverheadAnchorSmoother
    {
        public const int MaxBattlers = 32;
        public const float ScreenDeadzonePx = 1.0f;
        public const float ScreenCutThresholdPx = 80f;

        private struct Slot
        {
            public bool HasWorld;
            public int IdentityHash;
            public Vector3 WorldAnchor;
            public float PeakHoldAge;
            public bool Moving;
            public bool HasScreen;
            public Vector2 ScreenAnchor;
        }

        private readonly Slot[] _slots = new Slot[MaxBattlers];

        /// <summary>
        /// Steps battler <paramref name="battler"/>'s smoothed 3D world-space head anchor toward <paramref name="rawHead"/>.
        /// Idle oscillations within the world-space deadzone (scaled by <paramref name="battlerHeight"/>) produce zero
        /// anchor motion; real moves (running forward or flying up/down) track directly to <paramref name="rawHead"/>
        /// without permanent deadzone offset or jump discontinuities; teleports / identity changes / cuts snap.
        /// </summary>
        public Vector3 StepWorld(int battler, int identityHash, Vector3 rawHead, float battlerHeight, float dt, bool snap)
        {
            if ((uint)battler >= MaxBattlers || !IsFinite(rawHead)) return rawHead;
            ref var slot = ref _slots[battler];
            if (snap || !slot.HasWorld || slot.IdentityHash != identityHash)
            {
                slot.HasWorld = true;
                slot.IdentityHash = identityHash;
                slot.WorldAnchor = rawHead;
                slot.PeakHoldAge = 0f;
                slot.Moving = false;
                return rawHead;
            }

            float h = Mathf.Clamp(battlerHeight > 1f ? battlerHeight : 16f, 8f, 45f);
            Vector3 diff = rawHead - slot.WorldAnchor;
            float dist = diff.magnitude;
            if (dist > h * 2.0f)
            {
                slot.WorldAnchor = rawHead;
                slot.PeakHoldAge = 0f;
                slot.Moving = false;
                return rawHead;
            }

            float clampedDt = Mathf.Clamp(dt, 0f, 0.25f);
            if (clampedDt <= 0f) return slot.WorldAnchor;

            float dzXZ = Mathf.Clamp(h * 0.14f, 1.8f, 4.5f);
            float dzDown = Mathf.Clamp(h * 0.28f, 3.8f, 7.5f);
            float horizDist = Mathf.Sqrt(diff.x * diff.x + diff.z * diff.z);

            // Real motion beyond the idle deadzone enters active tracking so horizontal runs and flying
            // ascents/descents follow tightly and settle directly onto the new head with zero permanent offset.
            if (!slot.Moving && (horizDist > dzXZ || diff.y > dzDown || diff.y < -dzDown))
                slot.Moving = true;

            if (slot.Moving)
            {
                slot.PeakHoldAge = 0f;
                float a = 1f - Mathf.Exp(-clampedDt / 0.06f);
                slot.WorldAnchor += diff * a;
                if ((rawHead - slot.WorldAnchor).magnitude <= 0.35f)
                    slot.Moving = false;
                return slot.WorldAnchor;
            }

            // Idle vertical Y peak-holding crown: latches onto the idle bob's crest and holds it steady across
            // the full down-stroke (dzDown covers typical idle bobbing amplitude). If the battler settles lower
            // within dzDown for >1.4 s without returning near the crest, gently drift down.
            if (diff.y > 0f)
            {
                slot.PeakHoldAge = 0f;
                slot.WorldAnchor.y = rawHead.y;
            }
            else if (diff.y >= -0.6f)
            {
                slot.PeakHoldAge = 0f;
            }
            else
            {
                slot.PeakHoldAge += clampedDt;
                if (slot.PeakHoldAge > 1.4f)
                {
                    float a = 1f - Mathf.Exp(-clampedDt / 0.45f);
                    slot.WorldAnchor.y += diff.y * a;
                }
            }

            return slot.WorldAnchor;
        }

        /// <summary>Lane B402/B429: samples kept per battler for the head's offset over its body.</summary>
        public const int RingSize = 96;
        /// <summary>
        /// Lane B429: the game seconds of head offsets the anchor looks back over (B402 had 1.5). A swing slower than
        /// the window (an element's parts orbiting the core over 3 s, a flan's heave, an irregular mix) slid a 1.5 s
        /// envelope's middle and top, and the bar rode them (owner, zkrn02 Dark Flan and omeg00 Black Element).
        /// </summary>
        public const double EnvelopeWindow = 4.0;
        /// <summary>Lane B429: a top this much lower over the last <see cref="FallWindow"/> s is a real fall.</summary>
        public const double FallWindow = 1.5;
        private const double SampleSpacing = EnvelopeWindow / 72.0;
        private const float RiseTau = 0.15f, FallTau = 0.25f, DriftTau = 0.6f;
        /// <summary>Lane B429: while drifting (not a real rise or fall) the anchor moves at most this many heights a s.</summary>
        private const float DriftSpeed = 0.3f;

        private struct BodySlot
        {
            public bool Has;
            public int IdentityHash;
            public Vector3 Body;
            public Vector3 Offset;
            public bool Moving;
            public bool Fast;
            public double LastTime;
            public double LastSample;
            public int Head;
            public int Count;
        }

        private readonly BodySlot[] _bodySlots = new BodySlot[MaxBattlers];
        private readonly Vector3[] _ringOffset = new Vector3[MaxBattlers * RingSize];
        private readonly double[] _ringTime = new double[MaxBattlers * RingSize];

        /// <summary>
        /// Lane B402: the anchor for a battler whose head bone swings over a still body (floating parts, elements,
        /// bobbing fliers, amorphous fiends). The anchor is the drawn <paramref name="body"/> point plus a steady head
        /// offset: over the last <see cref="EnvelopeWindow"/> game seconds, the middle of the offset's sideways range and
        /// the top of its height range. Lane B429: the offset drifts toward that point at most
        /// <see cref="DriftSpeed"/> heights a second, so a slow or irregular swing moves the bar a fraction of a pixel a
        /// frame; a real rise (the target over 15% of the height above) is followed at once, and a real fall (the top
        /// of the last <see cref="FallWindow"/> s over 30% of the height below the window's) eases down within about a
        /// second. Whatever the body does is followed at once (runs, knock-backs), and everything runs on
        /// <paramref name="gameTime"/> (the drawn moment, seconds), so ×4 is no jumpier than ×1 and a paused game holds
        /// still. Identity changes, a game-time jump back or over a second, a body jump over twice the height, and
        /// <paramref name="snap"/> start again on the raw head. Zero allocations.
        /// </summary>
        public Vector3 StepWorld(int battler, int identityHash, Vector3 rawHead, Vector3 body, float battlerHeight,
            double gameTime, bool snap)
        {
            if ((uint)battler >= MaxBattlers || !IsFinite(rawHead)) return rawHead;
            if (!IsFinite(body) || !double.IsFinite(gameTime)) return rawHead;
            ref var slot = ref _bodySlots[battler];
            float h = Mathf.Clamp(battlerHeight > 1f ? battlerHeight : 16f, 8f, 45f);
            Vector3 offset = rawHead - body;
            double dt = gameTime - slot.LastTime;
            if (snap || !slot.Has || slot.IdentityHash != identityHash || dt < 0.0 || dt > 1.0
                || (body - slot.Body).magnitude > h * 2f)
            {
                slot.Has = true;
                slot.IdentityHash = identityHash;
                slot.Body = body;
                slot.Offset = offset;
                slot.Moving = false;
                slot.Fast = false;
                slot.LastTime = gameTime;
                slot.LastSample = gameTime;
                slot.Head = 0;
                slot.Count = 1;
                _ringOffset[battler * RingSize] = offset;
                _ringTime[battler * RingSize] = gameTime;
                return rawHead;
            }
            slot.Body = body;
            if (dt <= 0.0) return body + slot.Offset;
            slot.LastTime = gameTime;

            // Lane B533: a settled head far from the held offset is not the swing the envelope exists for
            // (the first samples at battle entry come from the spawn pose, and the drift cap then crawls
            // the plate back over seconds — seen at the top of the screen for the Ice Flan). A real
            // rise/fall is at most ~the height; beyond twice it, start again on the raw head.
            if ((offset - slot.Offset).magnitude > h * 2f)
            {
                slot.Offset = offset;
                slot.Moving = false;
                slot.Fast = false;
                slot.Head = 0;
                slot.Count = 1;
                _ringOffset[battler * RingSize] = offset;
                _ringTime[battler * RingSize] = gameTime;
                slot.LastSample = gameTime;
                return rawHead;
            }

            int baseIndex = battler * RingSize;
            if (gameTime - slot.LastSample >= SampleSpacing)
            {
                slot.Head = (slot.Head + 1) % RingSize;
                _ringOffset[baseIndex + slot.Head] = offset;
                _ringTime[baseIndex + slot.Head] = gameTime;
                if (slot.Count < RingSize) slot.Count++;
                slot.LastSample = gameTime;
            }

            Vector3 lo = offset, hi = offset;
            float recentTop = offset.y;
            for (int k = 0; k < slot.Count; k++)
            {
                int j = baseIndex + (slot.Head - k + RingSize) % RingSize;
                double age = gameTime - _ringTime[j];
                if (age > EnvelopeWindow) break;
                var o = _ringOffset[j];
                lo = Vector3.Min(lo, o);
                hi = Vector3.Max(hi, o);
                if (age <= FallWindow && o.y > recentTop) recentTop = o.y;
            }
            bool fell = hi.y - recentTop > h * 0.3f;
            var target = new Vector3((lo.x + hi.x) * 0.5f, fell ? recentTop : hi.y, (lo.z + hi.z) * 0.5f);

            float deadZone = Mathf.Max(0.3f, h * 0.05f);
            float rise = target.y - slot.Offset.y;
            if (!slot.Moving && (target - slot.Offset).magnitude > deadZone) slot.Moving = true;
            if (rise > h * 0.15f || fell) slot.Fast = true;
            else if (Mathf.Abs(rise) < deadZone) slot.Fast = false;
            if (slot.Moving)
            {
                float step = (float)Math.Min(dt, 0.25);
                float tau = slot.Fast ? (rise > 0f ? RiseTau : FallTau) : DriftTau;
                Vector3 move = (target - slot.Offset) * (1f - Mathf.Exp(-step / tau));
                if (!slot.Fast)
                {
                    float cap = h * DriftSpeed * step, len = move.magnitude;
                    if (len > cap) move *= cap / len;
                }
                slot.Offset += move;
                if ((target - slot.Offset).magnitude < deadZone * 0.25f) { slot.Moving = false; slot.Fast = false; }
            }
            return body + slot.Offset;
        }

        /// <summary>
        /// Steps battler <paramref name="battler"/>'s 2D screen anchor with a small sub-pixel deadzone
        /// (<see cref="ScreenDeadzonePx"/>) that absorbs tiny camera shimmer while snapping instantly on camera cuts.
        /// </summary>
        public Vector2 StepScreen(int battler, Vector2 rawScreen, bool cut)
        {
            if ((uint)battler >= MaxBattlers || !float.IsFinite(rawScreen.x) || !float.IsFinite(rawScreen.y))
                return rawScreen;
            ref var slot = ref _slots[battler];
            if (cut || !slot.HasScreen)
            {
                slot.HasScreen = true;
                slot.ScreenAnchor = new Vector2(Mathf.Round(rawScreen.x), Mathf.Round(rawScreen.y));
                return slot.ScreenAnchor;
            }
            Vector2 d = rawScreen - slot.ScreenAnchor;
            float dist = d.magnitude;
            if (dist <= ScreenDeadzonePx) return slot.ScreenAnchor;
            if (dist >= ScreenCutThresholdPx)
            {
                slot.ScreenAnchor = new Vector2(Mathf.Round(rawScreen.x), Mathf.Round(rawScreen.y));
                return slot.ScreenAnchor;
            }
            slot.ScreenAnchor = rawScreen - d * (ScreenDeadzonePx / dist);
            return slot.ScreenAnchor;
        }

        public void ResetBattler(int battler)
        {
            if ((uint)battler < MaxBattlers) { _slots[battler] = default; _bodySlots[battler] = default; }
        }

        public void Clear()
        {
            Array.Clear(_slots, 0, _slots.Length);
            Array.Clear(_bodySlots, 0, _bodySlots.Length);
        }

        private static bool IsFinite(Vector3 v) =>
            float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
    }
}
