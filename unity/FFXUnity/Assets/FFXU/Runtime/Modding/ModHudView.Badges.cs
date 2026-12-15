// FFXU (lane B375, overhead-badges): batched zero-allocation renderer and layout integration for per-battler
// over-head badge rows (Lua API 20 ffxu.badges + built-in Doom & finite counted-status badges).
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Modding
{
    public sealed partial class ModHudView
    {
        public readonly struct DrawnBadgeInfo
        {
            public readonly int Battler;
            public readonly string ModId;
            public readonly string Id;
            public readonly string Text;
            public readonly Rect Rect;
            public readonly bool Bare;

            public DrawnBadgeInfo(int battler, string modId, string id, string text, Rect rect, bool bare)
            {
                Battler = battler;
                ModId = modId;
                Id = id;
                Text = text;
                Rect = rect;
                Bare = bare;
            }
        }

        private sealed class PooledBadgeIcon
        {
            internal Image Img;
            internal Texture2D Tex;
            internal float Tx = float.NaN, Ty = float.NaN, W = -1f, H = -1f, Alpha = -1f;
            internal bool Used;
        }

        private struct BadgeRowAvoidState
        {
            public Vector2 Offset;
            public bool Placed;
        }

        private const int MaxBadgesPerRow = 24;
        private const int MaxPooledBadgeIcons = 64;

        private VisualElement _badgeIconLayer;
        private readonly List<PooledBadgeIcon> _badgeIcons = new List<PooledBadgeIcon>(16);
        private readonly Dictionary<string, Texture2D> _badgeImages = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
        private readonly List<int> _badgeBattlers = new List<int>(16);
        private readonly List<ModBadge> _rowBadges = new List<ModBadge>(MaxBadgesPerRow);
        private readonly BadgeRowLayout.BadgeMeasure[] _badgeMeasures = new BadgeRowLayout.BadgeMeasure[MaxBadgesPerRow];
        private readonly BadgeRowLayout.PlacedBadge[] _badgePlaced = new BadgeRowLayout.PlacedBadge[MaxBadgesPerRow];
        private readonly BadgeRowAvoidState[] _badgeAvoid = new BadgeRowAvoidState[32];
        private readonly List<Rect> _drawnBadgeRows = new List<Rect>(16);
        private readonly List<DrawnBadgeInfo> _drawnBadges = new List<DrawnBadgeInfo>(32);

        internal int ShownBadges { get; private set; }

        /// <summary>Copies the badges drawn on the latest frame into <paramref name="into"/> (for live self-tests).</summary>
        internal void CopyDrawnBadges(List<DrawnBadgeInfo> into)
        {
            if (into == null) return;
            into.Clear();
            for (int i = 0; i < _drawnBadges.Count; i++) into.Add(_drawnBadges[i]);
        }

        private static ModShow ActiveShow(bool battle, bool gameMenu) =>
            gameMenu ? ModShow.Menus : battle ? ModShow.Battle : ModShow.Field;

        private void AttachBadgeLayer()
        {
            _badgeIconLayer = new VisualElement { name = "mod-hud-badge-icons", pickingMode = PickingMode.Ignore };
            _badgeIconLayer.style.position = Position.Absolute;
            _badgeIconLayer.style.left = 0; _badgeIconLayer.style.top = 0;
            _badgeIconLayer.style.right = 0; _badgeIconLayer.style.bottom = 0;
            _rootLayer.Add(_badgeIconLayer);
            _badgeIcons.Clear();
        }

        private void BeginBadgeFrame()
        {
            for (int i = 0; i < _badgeIcons.Count; i++) _badgeIcons[i].Used = false;
            _drawnBadgeRows.Clear();
            _drawnBadges.Clear();
            ShownBadges = 0;
        }

        private void HideUnusedBadgeIcons()
        {
            for (int i = 0; i < _badgeIcons.Count; i++)
            {
                var pi = _badgeIcons[i];
                if (!pi.Used && pi.Img.style.display != DisplayStyle.None)
                    pi.Img.style.display = DisplayStyle.None;
            }
        }

        private void DisposeBadges()
        {
            _badgeIcons.Clear();
            _drawnBadgeRows.Clear();
            _drawnBadges.Clear();
            Array.Clear(_badgeAvoid, 0, _badgeAvoid.Length);
            foreach (var tex in _badgeImages.Values)
                if (tex != null) UnityEngine.Object.Destroy(tex);
            _badgeImages.Clear();
            _badgeIconLayer = null;
        }

        private Texture2D BadgeTexture(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (_badgeImages.TryGetValue(path, out var existing)) return existing;
            Texture2D tex = null;
            try
            {
                if (File.Exists(path))
                {
                    var bytes = File.ReadAllBytes(path);
                    if (ModHost.CheckPngHeader(bytes, bytes.Length, out _))
                    {
                        tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                        if (!ImageConversion.LoadImage(tex, bytes, true))
                        {
                            UnityEngine.Object.Destroy(tex);
                            tex = null;
                        }
                        else
                        {
                            tex.filterMode = FilterMode.Bilinear;
                            tex.wrapMode = TextureWrapMode.Clamp;
                        }
                    }
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                if (tex != null) UnityEngine.Object.Destroy(tex);
                tex = null;
            }
            _badgeImages[path] = tex;
            return tex;
        }

        private float BadgeIconAspect(ModBadge b)
        {
            if (!b.HasIcon) return 1f;
            var tex = BadgeTexture(b.IconPath);
            return tex != null && tex.height > 0 ? (float)tex.width / tex.height : 1f;
        }

        /// <summary>
        /// Computes the vertical space (<paramref name="topReserve"/>) and horizontal width (<paramref name="spanW"/>)
        /// that battler <paramref name="battler"/>'s badge row needs directly above its fiend bar so
        /// <see cref="HudFollowLayout.Place"/> reserves room for both bar and badge row as one unit.
        /// </summary>
        private void MeasureBadgeRowReserve(int battler, ModShow activeShow, float scale, out float topReserve, out float spanW)
        {
            topReserve = 0f;
            spanW = 0f;
            var reg = _host.Badges;
            if (reg.Badges.Count == 0) return;
            int count = reg.CollectForBattler(battler, activeShow, _rowBadges);
            if (count <= 0) return;

            int n = Math.Min(count, MaxBadgesPerRow);
            for (int i = 0; i < n; i++)
            {
                var b = _rowBadges[i];
                BadgeRowLayout.MeasureBadge(b, scale, BadgeIconAspect(b), out float bw, out float bh);
                _badgeMeasures[i] = new BadgeRowLayout.BadgeMeasure { Index = i, Width = bw, Height = bh, Bare = b.Bare };
            }

            float inset = 8f * scale;
            var viewport = new Rect(inset, inset, Math.Max(16f, _canvasW - 2f * inset), Math.Max(16f, _canvasH - 2f * inset));
            float gap = 4f * scale;
            float rowGap = 3f * scale;
            int placed = BadgeRowLayout.LayoutRow(
                new ReadOnlySpan<BadgeRowLayout.BadgeMeasure>(_badgeMeasures, 0, n),
                viewport.center.x, viewport.center.y, viewport, gap, rowGap, 0.65f,
                new Span<BadgeRowLayout.PlacedBadge>(_badgePlaced, 0, n), out Rect bounds);
            if (placed <= 0) return;

            float barGap = 4f * scale;
            topReserve = bounds.height + barGap;
            spanW = bounds.width;
        }

        private bool TryFindShownFollowGroup(int battler, out Rect drawnRect, out float alpha)
        {
            var groups = _host.HudGroups;
            for (int i = 0; i < groups.Count; i++)
            {
                var g = groups[i];
                if (g.Follow != battler) continue;
                if (_groups.TryGetValue(g, out var gs) && gs.Shown && gs.Alpha > 0.002f)
                {
                    drawnRect = gs.DrawnRect;
                    alpha = gs.Alpha * gs.FollowAlpha;
                    return true;
                }
            }
            drawnRect = default;
            alpha = 0f;
            return false;
        }

        private void DrawBadgeRows(bool battle, bool gameMenu, bool hidden, float scale, double animNow, double dt,
            bool hasBossBand, Rect bossBand, int hudKeepOutCount)
        {
            if (hidden) return;
            var reg = _host.Badges;
            if (reg.Badges.Count == 0) return;

            ModShow activeShow = ActiveShow(battle, gameMenu);
            int battlerCount = reg.CollectBattlers(activeShow, _badgeBattlers);
            if (battlerCount <= 0) return;

            float inset = 8f * scale;
            var viewport = new Rect(inset, inset, Math.Max(16f, _canvasW - 2f * inset), Math.Max(16f, _canvasH - 2f * inset));
            float gap = 4f * scale;
            float rowGap = 3f * scale;
            float barGap = 4f * scale;
            float headGap = 8f * scale;
            float motion = HudAvoidance.EaseAlpha(dt);

            // Base keep-out buffer: HUD chrome + boss band + every drawn follow group's bar rect + placed badge rows
            const int MaxKo = 64;
            Span<HudKeepOut> koBuf = stackalloc HudKeepOut[MaxKo];
            int staticKo = 0;
            for (int h = 0; h < hudKeepOutCount && staticKo < MaxKo; h++)
                if (_hudKeepOutArr[h].IsValid)
                    koBuf[staticKo++] = _hudKeepOutArr[h];
            if (hasBossBand && bossBand.width > 0.5f && bossBand.height > 0.5f && staticKo < MaxKo)
                koBuf[staticKo++] = new HudKeepOut(bossBand, HudAvoidDir.Vertical, screenEdge: false);

            var groups = _host.HudGroups;
            for (int i = 0; i < groups.Count && staticKo < MaxKo; i++)
            {
                var g = groups[i];
                if (g.Follow < 0 || !_groups.TryGetValue(g, out var gs) || !gs.Shown || gs.Alpha <= 0.01f) continue;
                if (gs.DrawnRect.width > 1f && gs.DrawnRect.height > 1f)
                    koBuf[staticKo++] = new HudKeepOut(gs.DrawnRect, HudAvoidDir.Vertical, screenEdge: false);
            }

            int shown = 0;
            bool classic = _host.State.Classic;

            for (int bi = 0; bi < battlerCount; bi++)
            {
                int battler = _badgeBattlers[bi];
                int count = reg.CollectForBattler(battler, activeShow, _rowBadges);
                if (count <= 0) continue;

                bool hasBar = TryFindShownFollowGroup(battler, out Rect barRect, out float alpha);
                float anchorX, anchorBottomY;
                if (hasBar)
                {
                    anchorX = barRect.center.x;
                    anchorBottomY = barRect.yMin - barGap;
                }
                else
                {
                    if (!TryProjectBattler(battler, out float hx, out float hy, out _))
                    {
                        if ((uint)battler < (uint)_badgeAvoid.Length) _badgeAvoid[battler].Placed = false;
                        continue;
                    }
                    anchorX = hx;
                    anchorBottomY = hy - headGap;
                    alpha = 1f;
                }

                int n = Math.Min(count, MaxBadgesPerRow);
                for (int i = 0; i < n; i++)
                {
                    var b = _rowBadges[i];
                    BadgeRowLayout.MeasureBadge(b, scale, BadgeIconAspect(b), out float bw, out float bh);
                    _badgeMeasures[i] = new BadgeRowLayout.BadgeMeasure { Index = i, Width = bw, Height = bh, Bare = b.Bare };
                }

                int placed = BadgeRowLayout.LayoutRow(
                    new ReadOnlySpan<BadgeRowLayout.BadgeMeasure>(_badgeMeasures, 0, n),
                    anchorX, anchorBottomY, viewport, gap, rowGap, 0.65f,
                    new Span<BadgeRowLayout.PlacedBadge>(_badgePlaced, 0, n), out Rect baseBounds);
                if (placed <= 0) continue;

                // Append already-placed badge rows as keep-outs so two battlers' badge rows never overlap
                int koCount = staticKo;
                for (int pr = 0; pr < _drawnBadgeRows.Count && koCount < MaxKo; pr++)
                    koBuf[koCount++] = new HudKeepOut(_drawnBadgeRows[pr], HudAvoidDir.Vertical, screenEdge: false);

                Vector2 prevOff = (uint)battler < (uint)_badgeAvoid.Length ? _badgeAvoid[battler].Offset : default;
                bool wasPlaced = (uint)battler < (uint)_badgeAvoid.Length && _badgeAvoid[battler].Placed;
                Rect finalBounds = BadgeRowLayout.PlaceRowAvoiding(
                    baseBounds, viewport, koBuf.Slice(0, koCount), barGap, prevOff, wasPlaced, motion, out Vector2 newOff);
                if (!float.IsFinite(finalBounds.x) || !float.IsFinite(finalBounds.y)
                    || !float.IsFinite(newOff.x) || !float.IsFinite(newOff.y))
                {
                    if ((uint)battler < (uint)_badgeAvoid.Length) _badgeAvoid[battler].Placed = false;
                    continue;
                }
                if ((uint)battler < (uint)_badgeAvoid.Length)
                {
                    _badgeAvoid[battler].Offset = newOff;
                    _badgeAvoid[battler].Placed = true;
                }

                float dx = Mathf.Round(finalBounds.x - baseBounds.x);
                float dy = Mathf.Round(finalBounds.y - baseBounds.y);
                Rect placedRow = new Rect(baseBounds.x + dx, baseBounds.y + dy, baseBounds.width, baseBounds.height);
                _drawnBadgeRows.Add(placedRow);

                for (int i = 0; i < placed; i++)
                {
                    var pb = _badgePlaced[i];
                    var b = _rowBadges[pb.Index];
                    var r = new Rect(Mathf.Round(pb.Rect.x + dx), Mathf.Round(pb.Rect.y + dy), pb.Rect.width, pb.Rect.height);
                    DrawSingleBadge(b, r, pb.TextScale, scale, animNow, alpha, classic);
                    _drawnBadges.Add(new DrawnBadgeInfo(battler, b.ModId, b.Id, b.Text, r, b.Bare));
                    shown++;
                }
            }

            ShownBadges = shown;
        }

        private void DrawSingleBadge(ModBadge b, Rect r, float textScale, float scale, double animNow, float alpha, bool classic)
        {
            uint accent = b.Pulse
                ? BadgeRowLayout.DoomPulseColor(animNow, b.PulseInit, b.PulseCount, classic)
                : b.Color;

            // 1. Pill background + border + left accent bar (skipped when Bare: e.g. icon-only Ronso or Classic Doom)
            if (!b.Bare)
            {
                float cut = Mathf.Min(3.5f * scale * textScale, r.height * 0.28f);
                _polyA[0] = new Vector2(r.xMin + cut, r.yMin);
                _polyA[1] = new Vector2(r.xMax - cut, r.yMin);
                _polyA[2] = new Vector2(r.xMax, r.yMin + cut);
                _polyA[3] = new Vector2(r.xMax, r.yMax - cut);
                _polyA[4] = new Vector2(r.xMax - cut, r.yMax);
                _polyA[5] = new Vector2(r.xMin + cut, r.yMax);
                _polyA[6] = new Vector2(r.xMin, r.yMax - cut);
                _polyA[7] = new Vector2(r.xMin, r.yMin + cut);
                AddConvexPoly(_polyA, 8, HudGeom.Rgb(b.BgColor, 0.88f * alpha));

                // Subtle 2px left accent bar inside the pill
                float stripW = Mathf.Max(2f, 2.5f * scale * textScale);
                AddRect(r.xMin + cut * 0.4f, r.yMin + 2f, r.xMin + cut * 0.4f + stripW, r.yMax - 2f, HudGeom.Rgb(accent, 0.92f * alpha));

                // Crisp 1px perimeter border
                float bw = Mathf.Max(1f, 1.1f * scale);
                var borderCol = HudGeom.Rgb(accent, 0.72f * alpha);
                for (int e = 0; e < 8; e++)
                {
                    Vector2 p0 = _polyA[e];
                    Vector2 p1 = _polyA[(e + 1) & 7];
                    AddLine(p0.x, p0.y, p1.x, p1.y, bw, borderCol);
                }
            }

            float k = Mathf.Max(0.35f, scale * textScale);
            float padX = b.Bare ? (b.HasText ? 2f * k : 0f) : 6.5f * k;
            float contentX = r.xMin + padX;
            if (!b.Bare) contentX += Mathf.Max(1f, 1.5f * k); // clear left accent strip slightly

            // 2. Optional icon (pooled Image element, zero alloc once pooled)
            if (b.HasIcon)
            {
                var tex = BadgeTexture(b.IconPath);
                float iconH = b.HasText ? Mathf.Max(8f, r.height - 4f * k) : r.height;
                float aspect = tex != null && tex.height > 0 ? Mathf.Clamp((float)tex.width / tex.height, 0.5f, 2f) : 1f;
                float iconW = iconH * aspect;
                float ix = b.HasText ? contentX : r.center.x - iconW * 0.5f;
                float iy = r.center.y - iconH * 0.5f;
                if (tex != null) PlaceBadgeIcon(tex, ix, iy, iconW, iconH, alpha);
                contentX += iconW + 4f * k;
            }

            // 3. Optional text (pooled SDF label via PlaceLabel)
            if (b.HasText)
            {
                float fontSize = Mathf.Max(8f, BadgeRowLayout.FontSizeFor(b, scale) * textScale);
                string font = (b.Bare && b.Pulse) ? "barlow" : "barlow-semibold";
                float stripShift = !b.Bare ? Mathf.Max(1.5f, 1.8f * k) : 0f;
                float textX = b.HasIcon ? contentX : r.center.x + stripShift;
                int align = b.HasIcon ? 0 : 1;
                // Vertically centre text inside r (PlaceLabel positions top of line box)
                float textY = r.center.y - fontSize * 0.62f;
                PlaceLabel(b.Text, font, fontSize, 0.25f * k, accent, alpha,
                    textX, textY, align, outline: true, watermark: false, sx: 1f, sy: 1f, maxW: r.width);
            }
        }

        private void PlaceBadgeIcon(Texture2D tex, float x, float y, float w, float h, float alpha)
        {
            if (_badgeIconLayer == null || tex == null || alpha <= 0.002f) return;
            PooledBadgeIcon pi = null;
            for (int i = 0; i < _badgeIcons.Count; i++)
                if (!_badgeIcons[i].Used) { pi = _badgeIcons[i]; break; }
            if (pi == null)
            {
                if (_badgeIcons.Count >= MaxPooledBadgeIcons) return;
                var img = new Image { pickingMode = PickingMode.Ignore, scaleMode = ScaleMode.ScaleToFit, usageHints = UsageHints.DynamicTransform };
                img.style.position = Position.Absolute;
                img.style.left = 0; img.style.top = 0;
                _badgeIconLayer.Add(img);
                pi = new PooledBadgeIcon { Img = img };
                _badgeIcons.Add(pi);
            }
            pi.Used = true;
            var st = pi.Img.style;
            if (st.display != DisplayStyle.Flex) st.display = DisplayStyle.Flex;
            if (!ReferenceEquals(pi.Tex, tex)) { pi.Tex = tex; pi.Img.image = tex; }
            if (Mathf.Abs(pi.W - w) > 0.25f) { pi.W = w; st.width = w; }
            if (Mathf.Abs(pi.H - h) > 0.25f) { pi.H = h; st.height = h; }
            if (float.IsNaN(pi.Tx) || Mathf.Abs(pi.Tx - x) > 0.05f || Mathf.Abs(pi.Ty - y) > 0.05f)
            {
                pi.Tx = x; pi.Ty = y;
                st.translate = new Translate(x, y);
            }
            if (Mathf.Abs(pi.Alpha - alpha) > 0.005f) { pi.Alpha = alpha; st.opacity = alpha; }
        }

        private void CollectBadgeRowKeepOuts(VisualElement dstLayer, List<HudKeepOut> into)
        {
            if (_rootLayer == null || dstLayer == null || into == null) return;
            for (int i = 0; i < _drawnBadgeRows.Count; i++)
            {
                Rect r = _drawnBadgeRows[i];
                if (r.width <= 1f || r.height <= 1f) continue;
                if (!ReferenceEquals(_rootLayer, dstLayer))
                {
                    var wb = _rootLayer.LocalToWorld(r);
                    r = dstLayer.WorldToLocal(wb);
                }
                if (r.width > 1f && r.height > 1f)
                    into.Add(new HudKeepOut(r, HudAvoidDir.Vertical, screenEdge: false));
            }
        }
    }
}
