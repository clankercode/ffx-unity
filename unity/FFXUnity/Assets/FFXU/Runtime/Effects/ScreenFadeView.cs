// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/ScreenFadeView.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: event-to-pass state and Pass::Ui2d fade tracking (lane B59).
using UnityEngine;

namespace FFXU.Runtime.Effects
{
    internal sealed class ScreenFadeView
    {
        /// <summary>Pass index for <c>PhyreScene_DrawUI2DVFX</c> (<c>vfx::Pass::Ui2d</c>).</summary>
        internal const int PassUi2d = 3;

        internal Color Colour { get; private set; }
        internal int Blend { get; private set; }
        internal bool Visible => Colour.a > 0;
        /// <summary>Number of <see cref="PassUi2d"/> draws in the latest capture (opening black cover, title-card credits, movie fades).</summary>
        internal int Ui2dDrawCount { get; private set; }
        internal bool HasUi2d => Ui2dDrawCount > 0;
        /// <summary>
        /// Effective opacity (0..1) of the game's full-screen black cover quad in <see cref="PassUi2d"/> (1 = solid black,
        /// 0.5 = halfway gone, 0 = none). Separate from <see cref="Visible"/> (which drives the kind-2 screen pass).
        /// </summary>
        internal float OverlayBlackAlpha { get; private set; }

        internal void Tick(EffectDrawView.Frame frame)
        {
            Colour = Color.clear;
            foreach (var e in frame.Events)
                if (e.Kind == 2)
                {
                    float F(int shift) => Mathf.Min(1, ((e.Word0 >> shift) & 255) / 128f);
                    Colour = new Color(F(0), F(8), F(16), F(24));
                    Blend = EffectDrawView.Blend(e.Word1);
                }

            int ui2d = 0;
            float blackAlpha = 0f;
            for (int i = 0; i < frame.Draws.Count; i++)
            {
                var d = frame.Draws[i];
                if (d.Pass != PassUi2d || d.VisibleVertices == 0 || d.IndexCount < (d.LineList ? 2 : 3)) continue;
                ui2d++;
                if (IsFullScreenBlackCover(frame, d))
                {
                    float a = MaxEffectiveAlpha(frame, d);
                    if (a > blackAlpha) blackAlpha = a;
                }
            }
            Ui2dDrawCount = ui2d;
            OverlayBlackAlpha = blackAlpha;
        }

        internal static bool HasPassUi2d(EffectDrawView.Frame frame)
        {
            for (int i = 0; i < frame.Draws.Count; i++)
            {
                var d = frame.Draws[i];
                if (d.Pass == PassUi2d && d.VisibleVertices > 0 && d.IndexCount >= (d.LineList ? 2 : 3)) return true;
            }
            return false;
        }

        /// <summary>
        /// True when <paramref name="d"/> is a <see cref="PassUi2d"/> full-screen black cover quad covering at least the
        /// 1920x1080 ortho viewport ([-960, 960] x [-540, 540]) and sampling the solid black corner swatch (or untextured black).
        /// </summary>
        internal static bool IsFullScreenBlackCover(EffectDrawView.Frame frame, EffectDrawView.Draw d)
        {
            int visible = d.VisibleVertices;
            if (d.Pass != PassUi2d || visible < 4 || d.LineList) return false;
            float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
            float maxU = 0f, maxV = 0f;
            int end = Mathf.Min(d.First + visible, frame.Positions.Length);
            for (int i = d.First; i < end; i++)
            {
                var p = frame.Positions[i];
                if (!EffectDrawView.ValidPoint(p)) continue;
                if (p.x < minX) minX = p.x;
                if (p.x > maxX) maxX = p.x;
                if (p.y < minY) minY = p.y;
                if (p.y > maxY) maxY = p.y;
                var uv = frame.Uvs[i];
                if (uv.x > maxU) maxU = uv.x;
                if (uv.y > maxV) maxV = uv.y;
            }
            if (minX > -950f || maxX < 950f || minY > -530f || maxY < 530f) return false;
            // The game's credits atlas (13728_256_256 / 23008_256_256) keeps its solid black swatch in uv [0..0.08, 0..0.08].
            bool textured = (d.Flags & 8) != 0;
            return !textured || (maxU <= 0.1f && maxV <= 0.1f);
        }

        private static float MaxEffectiveAlpha(EffectDrawView.Frame frame, EffectDrawView.Draw d)
        {
            float max = 0f;
            int end = Mathf.Min(d.First + d.VisibleVertices, frame.Colours.Length);
            for (int i = d.First; i < end; i++)
            {
                float a = Mathf.Clamp01(frame.Colours[i].a * 2f);
                if (a > max) max = a;
            }
            return max;
        }
    }
}
