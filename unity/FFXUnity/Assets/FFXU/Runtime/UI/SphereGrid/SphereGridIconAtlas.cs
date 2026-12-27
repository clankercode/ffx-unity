#nullable enable
using System;
using UnityEngine;

namespace FFXU.Runtime.UI.SphereGrid
{
    /// <summary>
    /// Procedural high-DPI anti-aliased sprite and node-icon atlas for the Sphere Grid canvas.
    /// Built lazily once on first open (zero cost while closed), covering all 19 FFX panel.bin
    /// visual glyph IDs (0x00..0x12) plus orb bases, bloom halos, rings, smooth edge ribbons,
    /// animated route dashes, activation satellite pips, and a solid-white quad cell.
    /// </summary>
    internal sealed class SphereGridIconAtlas : IDisposable
    {
        internal const int AtlasSize = 512;
        internal const int CellSize = 64;
        internal const int GridCols = 8;
        internal const int GridRows = 8;

        // Utility sprite cells in rows 3..4 (cells 0..18 are panel.bin glyphs 0x00..0x12).
        internal const int CellOrb = 24;
        internal const int CellGlow = 25;
        internal const int CellRingThin = 26;
        internal const int CellRingBold = 27;
        internal const int CellEdgeRibbon = 28;
        internal const int CellRouteDash = 29;
        internal const int CellPip = 30;
        internal const int CellWhite = 31;
        internal const int CellEdgeLink = 32;

        private Texture2D? _texture;
        private readonly Rect[] _uvs = new Rect[GridCols * GridRows];

        internal Texture2D Texture
        {
            get
            {
                if (_texture == null) Build();
                return _texture!;
            }
        }

        internal bool IsBuilt => _texture != null;

        internal Rect CellUv(int cell)
        {
            if (_texture == null) Build();
            if ((uint)cell >= (uint)_uvs.Length) cell = CellWhite;
            return _uvs[cell];
        }

        /// <summary>
        /// Harmonious high-contrast jewel-tone palette for each panel.bin visual glyph id (0x00..0x12).
        /// </summary>
        internal static Color GlyphColor(byte glyph)
        {
            switch (glyph)
            {
                case 0x00: return new Color(0.82f, 0.36f, 0.44f, 1f); // Lv.3 Lock (ruby steel)
                case 0x01: return new Color(0.28f, 0.41f, 0.48f, 1f); // Empty node
                case 0x02: return new Color(0.95f, 0.38f, 0.28f, 1f); // Strength
                case 0x03: return new Color(0.68f, 0.46f, 1.00f, 1f); // Magic
                case 0x04: return new Color(0.92f, 0.65f, 0.26f, 1f); // Defense
                case 0x05: return new Color(0.44f, 0.64f, 1.00f, 1f); // Magic Def
                case 0x06: return new Color(1.00f, 0.44f, 0.62f, 1f); // Accuracy
                case 0x07: return new Color(0.32f, 0.84f, 1.00f, 1f); // Evasion
                case 0x08: return new Color(1.00f, 0.85f, 0.30f, 1f); // Luck
                case 0x09: return new Color(0.26f, 0.90f, 0.62f, 1f); // Agility
                case 0x0a: return new Color(0.30f, 0.88f, 0.48f, 1f); // HP
                case 0x0b: return new Color(0.28f, 0.68f, 1.00f, 1f); // MP
                case 0x0c: return new Color(0.98f, 0.94f, 0.78f, 1f); // White Magic
                case 0x0d: return new Color(0.78f, 0.38f, 1.00f, 1f); // Black Magic
                case 0x0e: return new Color(1.00f, 0.68f, 0.26f, 1f); // Skill
                case 0x0f: return new Color(0.26f, 0.90f, 0.86f, 1f); // Special
                case 0x10: return new Color(0.78f, 0.54f, 0.92f, 1f); // Lv.4 Lock (amethyst gold)
                case 0x11: return new Color(0.76f, 0.58f, 0.36f, 1f); // Lv.2 Lock (bronze)
                case 0x12: return new Color(0.58f, 0.67f, 0.75f, 1f); // Lv.1 Lock (silver steel)
                default: return new Color(0.55f, 0.68f, 0.74f, 1f);
            }
        }

        internal static bool IsLockGlyph(byte glyph) => glyph == 0x00 || glyph == 0x10 || glyph == 0x11 || glyph == 0x12;

        internal static int LockLevelOfGlyph(byte glyph)
        {
            switch (glyph)
            {
                case 0x12: return 1;
                case 0x11: return 2;
                case 0x00: return 3;
                case 0x10: return 4;
                default: return 0;
            }
        }

        internal void Build()
        {
            if (_texture != null) return;
            var pixels = new Color32[AtlasSize * AtlasSize];

            // Precompute UVs with a 1.5-texel inset so bilinear filtering never bleeds into neighbours.
            // Note: Texture2D pixel y=0 is bottom (v=0); cell row 0 sits at bottom-left.
            const float inv = 1f / AtlasSize;
            const float pad = 1.5f * inv;
            const float span = CellSize * inv - 2f * pad;
            for (int cell = 0; cell < GridCols * GridRows; cell++)
            {
                int cx = cell % GridCols;
                int cy = cell / GridCols;
                _uvs[cell] = new Rect(cx * CellSize * inv + pad, cy * CellSize * inv + pad, span, span);
            }
            // Inset CellWhite UV to the safe interior center (+16..+48 of 64) so bilinear sampling never touches neighbors.
            int whiteCx = CellWhite % GridCols;
            int whiteCy = CellWhite / GridCols;
            _uvs[CellWhite] = new Rect(
                (whiteCx * CellSize + 16f) * inv,
                (whiteCy * CellSize + 16f) * inv,
                32f * inv,
                32f * inv);

            // Render all 19 panel.bin node glyphs (0x00..0x12) with 2x2 supersampling.
            for (int g = 0; g <= 0x12; g++)
                RenderGlyphCell(pixels, g);

            // Render utility primitives.
            RenderOrbCell(pixels, CellOrb);
            RenderGlowCell(pixels, CellGlow);
            RenderRingCell(pixels, CellRingThin, 0.42f, 0.032f);
            RenderRingCell(pixels, CellRingBold, 0.41f, 0.068f);
            RenderEdgeRibbonCell(pixels, CellEdgeRibbon, dashed: false);
            RenderEdgeRibbonCell(pixels, CellRouteDash, dashed: true);
            RenderEdgeLinkCell(pixels, CellEdgeLink);
            RenderPipCell(pixels, CellPip);
            RenderWhiteCell(pixels, CellWhite);

            var tex = new Texture2D(AtlasSize, AtlasSize, TextureFormat.RGBA32, false, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.name = "FFXU SphereGridIconAtlas";
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            tex.anisoLevel = 1;
            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            _texture = tex;
        }

        public void Dispose()
        {
            if (_texture != null)
            {
                UnityEngine.Object.DestroyImmediate(_texture);
                _texture = null;
            }
        }

        private static void SetCellPixel(Color32[] pixels, int cell, int lx, int ly, Color c)
        {
            int bx = (cell % GridCols) * CellSize + lx;
            int by = (cell / GridCols) * CellSize + ly;
            pixels[by * AtlasSize + bx] = c;
        }

        private static void RenderGlyphCell(Color32[] pixels, int glyph)
        {
            // Keep a 3px border empty so bilinear sampling at cell edge stays clean.
            const float aa = 0.022f;
            const float contourOuter = 0.072f;
            for (int ly = 0; ly < CellSize; ly++)
            {
                for (int lx = 0; lx < CellSize; lx++)
                {
                    if (lx < 2 || lx >= CellSize - 2 || ly < 2 || ly >= CellSize - 2)
                    {
                        SetCellPixel(pixels, glyph, lx, ly, new Color(0, 0, 0, 0));
                        continue;
                    }
                    // 2x2 rotated supersampling in normalized [-1, 1] coords (y up).
                    float rSum = 0f, gSum = 0f, bSum = 0f, aSum = 0f;
                    for (int sy = 0; sy < 2; sy++)
                    {
                        for (int sx = 0; sx < 2; sx++)
                        {
                            float u = ((lx + (sx == 0 ? 0.25f : 0.75f)) / CellSize) * 2f - 1f;
                            float v = ((ly + (sy == 0 ? 0.25f : 0.75f)) / CellSize) * 2f - 1f;
                            float d = EvalGlyphSdf(glyph, u, v);
                            float fill = SmoothStep(aa, -aa, d);
                            float outline = SmoothStep(contourOuter, 0.008f, d) * (1f - fill) * 0.74f;
                            // Subtle vertical sheen on fill so glyphs look crisp and sculpted.
                            float shade = Mathf.Clamp01(0.90f + 0.12f * v);
                            float a = fill + outline;
                            if (a > 1e-4f)
                            {
                                float fr = shade * fill + 0.05f * outline;
                                float fg = shade * fill + 0.08f * outline;
                                float fb = shade * fill + 0.13f * outline;
                                rSum += fr; gSum += fg; bSum += fb; aSum += a;
                            }
                        }
                    }
                    float inv4 = 0.25f;
                    float fa = Mathf.Clamp01(aSum * inv4);
                    if (fa <= 1e-4f)
                    {
                        SetCellPixel(pixels, glyph, lx, ly, new Color(0, 0, 0, 0));
                    }
                    else
                    {
                        // Un-premultiply for standard straight-alpha UI Toolkit blending.
                        float invA = 1f / (aSum > 1e-4f ? aSum : 1f);
                        SetCellPixel(pixels, glyph, lx, ly,
                            new Color(Mathf.Clamp01(rSum * invA), Mathf.Clamp01(gSum * invA), Mathf.Clamp01(bSum * invA), fa));
                    }
                }
            }
        }

        /// <summary>
        /// Signed distance field in [-1, 1]^2 (y up) for each FFX panel.bin glyph 0x00..0x12.
        /// Negative = inside glyph, positive = outside.
        /// </summary>
        private static float EvalGlyphSdf(int glyph, float x, float y)
        {
            switch (glyph)
            {
                case 0x12: return SdfLock(x, y, 1); // Lv.1 Lock
                case 0x11: return SdfLock(x, y, 2); // Lv.2 Lock
                case 0x00: return SdfLock(x, y, 3); // Lv.3 Lock
                case 0x10: return SdfLock(x, y, 4); // Lv.4 Lock

                case 0x01: // Empty: clean hollow recessed socket ring + tiny center dot
                {
                    float outer = Mathf.Abs(Length(x, y) - 0.50f) - 0.075f;
                    float dot = Length(x, y) - 0.11f;
                    return Mathf.Min(outer, dot);
                }

                case 0x02: // Strength: bold diagonal sword blade + crossguard + pommel
                {
                    // Rotate -45 deg so sword stands upright along local Y.
                    float rx = (x + y) * 0.70710678f;
                    float ry = (y - x) * 0.70710678f;
                    float blade = SdCapsule(rx, ry, 0f, -0.18f, 0f, 0.72f, 0.105f);
                    // Taper blade tip
                    float tip = SdTriangle(rx, ry, 0f, 0.86f, -0.12f, 0.56f, 0.12f, 0.56f);
                    float guard = SdRoundBox(rx, ry + 0.24f, 0.34f, 0.068f, 0.03f);
                    float grip = SdCapsule(rx, ry, 0f, -0.26f, 0f, -0.66f, 0.065f);
                    float pommel = Length(rx, ry + 0.72f) - 0.115f;
                    return Mathf.Min(Mathf.Min(blade, tip), Mathf.Min(guard, Mathf.Min(grip, pommel)));
                }

                case 0x03: // Magic: radiant 4-point arcane star + inner diamond core
                {
                    float d = SdStar4(x, y, 0.76f, 0.24f);
                    float hollow = Mathf.Max(d, -SdDiamond(x, y, 0.22f));
                    float gem = Length(x, y) - 0.12f;
                    return Mathf.Min(hollow, gem);
                }

                case 0x04: // Defense: classic kite / heater shield with crisp inner crest
                {
                    float ax = Mathf.Abs(x);
                    float top = y - 0.62f;
                    float side = ax - (0.56f - Mathf.Max(0f, -y - 0.05f) * 0.68f);
                    float bottom = (-y - 0.76f) + ax * 0.75f;
                    float shield = Mathf.Max(Mathf.Max(top, side), bottom) - 0.04f;
                    // Carve a crisp subtle chevron groove inside for depth
                    float groove = Mathf.Max(Mathf.Abs(ax - 0.02f) - 0.045f, Mathf.Abs(y - 0.04f) - 0.36f);
                    float bar = Mathf.Max(Mathf.Abs(y - 0.16f) - 0.045f, ax - 0.30f);
                    float crossCut = Mathf.Min(groove, bar);
                    return Mathf.Max(shield, -crossCut);
                }

                case 0x05: // Magic Defense: hexagonal arcane ward + inner diamond barrier
                {
                    float hexOuter = SdHexagon(x, y, 0.66f);
                    float hexInner = SdHexagon(x, y, 0.46f);
                    float ring = Mathf.Max(hexOuter, -hexInner);
                    float core = SdDiamond(x, y, 0.30f);
                    return Mathf.Min(ring, core);
                }

                case 0x06: // Accuracy: precision reticle ring + 4 ticks + bullseye
                {
                    float ring = Mathf.Abs(Length(x, y) - 0.48f) - 0.068f;
                    float tickH = Mathf.Max(Mathf.Abs(y) - 0.055f, Mathf.Abs(Mathf.Abs(x) - 0.56f) - 0.22f);
                    float tickV = Mathf.Max(Mathf.Abs(x) - 0.055f, Mathf.Abs(Mathf.Abs(y) - 0.56f) - 0.22f);
                    float dot = Length(x, y) - 0.14f;
                    return Mathf.Min(Mathf.Min(ring, dot), Mathf.Min(tickH, tickV));
                }

                case 0x07: // Evasion: bold twin diagonal curved dodge-wing / wind-swirl blades pointing up-right
                {
                    float upperWing = SdCrescentBlade(x, y, -0.72f, -0.02f, 0.72f, 0.68f, 0.44f, 1.35f);
                    float lowerWing = SdCrescentBlade(x, y, -0.58f, -0.64f, 0.70f, 0.12f, 0.48f, 1.30f);
                    return Mathf.Min(upperWing, lowerWing);
                }

                case 0x08: // Luck: four-leaf clover / 4-petal sparkle with stem
                {
                    float ax = Mathf.Abs(x);
                    float ay = Mathf.Abs(y - 0.06f);
                    float petal = Length(ax - 0.26f, ay - 0.26f) - 0.28f;
                    float stem = SdCapsule(x, y, 0f, -0.14f, 0.10f, -0.72f, 0.065f);
                    return Mathf.Min(petal, stem);
                }

                case 0x09: // Agility: swift double forward chevrons / lightning wing
                {
                    float c1a = SdCapsule(x, y, -0.58f, 0.44f, -0.08f, 0f, 0.095f);
                    float c1b = SdCapsule(x, y, -0.58f, -0.44f, -0.08f, 0f, 0.095f);
                    float c2a = SdCapsule(x, y, 0.02f, 0.52f, 0.58f, 0f, 0.10f);
                    float c2b = SdCapsule(x, y, 0.02f, -0.52f, 0.58f, 0f, 0.10f);
                    return Mathf.Min(Mathf.Min(c1a, c1b), Mathf.Min(c2a, c2b));
                }

                case 0x0a: // HP: bold vitality heart + crisp inner plus
                {
                    float h = SdHeart(x * 1.12f, (y + 0.08f) * 1.12f);
                    return h;
                }

                case 0x0b: // MP: luminous arcane mana teardrop / faceted crystal
                {
                    float bulb = Length(x, y + 0.20f) - 0.42f;
                    float spire = SdTriangle(x, y, 0f, 0.74f, -0.40f, -0.12f, 0.40f, -0.12f);
                    float drop = SmoothMin(bulb, spire, 0.08f);
                    // Small inner crescent shine cut
                    float glint = Length(x + 0.12f, y + 0.18f) - 0.12f;
                    return Mathf.Max(drop, -glint);
                }

                case 0x0c: // White Magic: radiant halo + ornate healing cross
                {
                    float halo = Mathf.Abs(Length(x, y) - 0.62f) - 0.058f;
                    float vBar = SdRoundBox(x, y, 0.11f, 0.46f, 0.05f);
                    float hBar = SdRoundBox(x, y, 0.46f, 0.11f, 0.05f);
                    return Mathf.Min(halo, Mathf.Min(vBar, hBar));
                }

                case 0x0d: // Black Magic: mystical crescent moon + flame spark
                {
                    float outer = Length(x + 0.08f, y) - 0.62f;
                    float cut = Length(x - 0.24f, y - 0.12f) - 0.52f;
                    float moon = Mathf.Max(outer, -cut);
                    float spark = SdStar4(x - 0.34f, y - 0.26f, 0.28f, 0.09f);
                    return Mathf.Min(moon, spark);
                }

                case 0x0e: // Skill: twin crossed daggers / clash icon
                {
                    float d1 = SdCapsule(x, y, -0.56f, -0.56f, 0.56f, 0.56f, 0.085f);
                    float d2 = SdCapsule(x, y, 0.56f, -0.56f, -0.56f, 0.56f, 0.085f);
                    float g1 = SdCapsule(x, y, -0.46f, -0.10f, -0.10f, -0.46f, 0.065f);
                    float g2 = SdCapsule(x, y, 0.46f, -0.10f, 0.10f, -0.46f, 0.065f);
                    return Mathf.Min(Mathf.Min(d1, d2), Mathf.Min(g1, g2));
                }

                case 0x0f: // Special: mystic diamond eye / compass emblem
                {
                    float outer = SdDiamond(x, y, 0.72f);
                    float inner = SdDiamond(x, y, 0.48f);
                    float frame = Mathf.Max(outer, -inner);
                    float pupil = Length(x, y) - 0.22f;
                    float hTick = Mathf.Max(Mathf.Abs(y) - 0.05f, Mathf.Abs(x) - 0.78f);
                    return Mathf.Min(Mathf.Min(frame, pupil), hTick);
                }

                default:
                    return Length(x, y) - 0.45f;
            }
        }

        private static float SdfLock(float x, float y, int level)
        {
            // Padlock shackle at top + solid rounded lock body + crisp tier pips (1..4) carved into body.
            float shackleArc = Mathf.Abs(Length(x, y - 0.22f) - 0.30f) - 0.075f;
            shackleArc = Mathf.Max(shackleArc, -(y - 0.04f));
            float legL = SdCapsule(x, y, -0.30f, 0.22f, -0.30f, -0.02f, 0.075f);
            float legR = SdCapsule(x, y, 0.30f, 0.22f, 0.30f, -0.02f, 0.075f);
            float shackle = Mathf.Min(shackleArc, Mathf.Min(legL, legR));

            float body = SdRoundBox(x, y + 0.32f, 0.52f, 0.38f, 0.09f);
            float pad = Mathf.Min(shackle, body);

            // Cut 1..4 bright-contrast pips horizontally across the lock face so Lv.1..4 read immediately.
            float cut = 10f;
            float spacing = level <= 2 ? 0.26f : (level == 3 ? 0.23f : 0.19f);
            float pipR = level <= 2 ? 0.095f : (level == 3 ? 0.082f : 0.070f);
            float startX = -0.5f * (level - 1) * spacing;
            for (int i = 0; i < level; i++)
            {
                float px = startX + i * spacing;
                float pip = Length(x - px, y + 0.32f) - pipR;
                cut = Mathf.Min(cut, pip);
            }
            return Mathf.Max(pad, -cut);
        }

        private static void RenderOrbCell(Color32[] pixels, int cell)
        {
            for (int ly = 0; ly < CellSize; ly++)
            {
                for (int lx = 0; lx < CellSize; lx++)
                {
                    float u = ((lx + 0.5f) / CellSize) * 2f - 1f;
                    float v = ((ly + 0.5f) / CellSize) * 2f - 1f;
                    float r = Length(u, v);
                    const float radius = 0.84f;
                    float alpha = SmoothStep(radius + 0.04f, radius - 0.04f, r);
                    if (alpha <= 1e-4f)
                    {
                        SetCellPixel(pixels, cell, lx, ly, new Color(0, 0, 0, 0));
                        continue;
                    }
                    // Spherical luminous orb shading: subtle top-left key highlight + rich core + bright bezel rim.
                    float rn = Mathf.Clamp01(r / radius);
                    float rim = SmoothStep(0.68f, 0.96f, rn) * (1f - SmoothStep(0.95f, 1.01f, rn));
                    float core = 0.62f + 0.30f * (1f - rn * rn);
                    float specDist = Length(u + 0.26f, v - 0.28f);
                    float spec = Mathf.Exp(-specDist * specDist * 9.5f) * 0.42f;
                    float lum = Mathf.Clamp01(core + rim * 0.38f + spec);
                    SetCellPixel(pixels, cell, lx, ly, new Color(lum, lum, lum, alpha));
                }
            }
        }

        private static void RenderGlowCell(Color32[] pixels, int cell)
        {
            for (int ly = 0; ly < CellSize; ly++)
            {
                for (int lx = 0; lx < CellSize; lx++)
                {
                    float u = ((lx + 0.5f) / CellSize) * 2f - 1f;
                    float v = ((ly + 0.5f) / CellSize) * 2f - 1f;
                    float r = Length(u, v);
                    float falloff = Mathf.Clamp01(1f - r);
                    float a = Mathf.Exp(-r * r * 4.4f) * SmoothStep(1.0f, 0.72f, r);
                    a = Mathf.Clamp01(a * (0.85f + 0.15f * falloff));
                    SetCellPixel(pixels, cell, lx, ly, new Color(1f, 1f, 1f, a));
                }
            }
        }

        private static void RenderRingCell(Color32[] pixels, int cell, float radiusNorm, float halfWidthNorm)
        {
            float rTarget = radiusNorm * 2f;
            float hw = halfWidthNorm * 2f;
            for (int ly = 0; ly < CellSize; ly++)
            {
                for (int lx = 0; lx < CellSize; lx++)
                {
                    float u = ((lx + 0.5f) / CellSize) * 2f - 1f;
                    float v = ((ly + 0.5f) / CellSize) * 2f - 1f;
                    float d = Mathf.Abs(Length(u, v) - rTarget) - hw;
                    float a = SmoothStep(0.032f, -0.025f, d);
                    float bevel = Mathf.Clamp01(0.88f + 0.14f * v);
                    SetCellPixel(pixels, cell, lx, ly, new Color(bevel, bevel, bevel, a));
                }
            }
        }

        private static void RenderEdgeRibbonCell(Color32[] pixels, int cell, bool dashed)
        {
            // Match PushCachedDashedStrip's (SphereGridCanvas) safe UV sampling window [uvCell.x + 0.08*w, uvCell.x + 0.92*w]
            // where _uvs[cell] is inset by 1.5px on each edge of the 64px cell.
            const float padPx = 1.5f;
            const float spanPx = CellSize - 2f * padPx;
            const float dashStartPx = padPx + 0.08f * spanPx;
            const float dashSpanPx = 0.84f * spanPx;

            for (int ly = 0; ly < CellSize; ly++)
            {
                bool yMargin = ly < 2 || ly >= CellSize - 2;
                float v = ((ly + 0.5f) / CellSize) * 2f - 1f; // -1..1 across ribbon width
                float av = Mathf.Abs(v);
                // Bright crisp inner spine + smooth anti-aliased falloff toward edges.
                float core = SmoothStep(0.45f, 0.12f, av);
                float halo = SmoothStep(0.92f, 0.20f, av) * 0.58f;
                float baseA = Mathf.Clamp01(Mathf.Max(core, halo));
                float lum = Mathf.Clamp01(0.74f + 0.26f * core);

                for (int lx = 0; lx < CellSize; lx++)
                {
                    if (yMargin || lx < 4 || lx >= CellSize - 4)
                    {
                        SetCellPixel(pixels, cell, lx, ly, new Color(0, 0, 0, 0));
                        continue;
                    }

                    float a = baseA;
                    if (dashed)
                    {
                        // Single smooth-capped dash centered inside [0..1] of the safe sampling window so
                        // t=0 and t=1 both have alpha 0 (zero wrap seam when tiled across polylines).
                        float t = ((lx + 0.5f) - dashStartPx) / dashSpanPx;
                        float dash = SmoothStep(0.12f, 0.22f, t) * SmoothStep(0.88f, 0.78f, t);
                        a *= dash;
                    }
                    if (a <= 1e-4f)
                        SetCellPixel(pixels, cell, lx, ly, new Color(0, 0, 0, 0));
                    else
                        SetCellPixel(pixels, cell, lx, ly, new Color(lum, lum, lum, a));
                }
            }
        }

        private static void RenderEdgeLinkCell(Color32[] pixels, int cell)
        {
            // High-contrast link ribbon: crisp bright core (~50% width) framed by a dark outer casing so
            // unactivated and lock-blocked links read clearly over both dark shadows and bright backdrops
            // in a single draw pass with zero extra quads.
            for (int ly = 0; ly < CellSize; ly++)
            {
                bool yMargin = ly < 2 || ly >= CellSize - 2;
                float v = ((ly + 0.5f) / CellSize) * 2f - 1f;
                float av = Mathf.Abs(v);
                float core = SmoothStep(0.52f, 0.28f, av);
                float border = SmoothStep(0.94f, 0.68f, av);
                float a = Mathf.Clamp01(Mathf.Max(core, border * 0.86f));
                float lum = Mathf.Lerp(0.07f, 1.0f, core);

                for (int lx = 0; lx < CellSize; lx++)
                {
                    if (yMargin || lx < 4 || lx >= CellSize - 4 || a <= 1e-4f)
                    {
                        SetCellPixel(pixels, cell, lx, ly, new Color(0, 0, 0, 0));
                        continue;
                    }
                    SetCellPixel(pixels, cell, lx, ly, new Color(lum, lum, lum, a));
                }
            }
        }

        private static void RenderPipCell(Color32[] pixels, int cell)
        {
            for (int ly = 0; ly < CellSize; ly++)
            {
                for (int lx = 0; lx < CellSize; lx++)
                {
                    float u = ((lx + 0.5f) / CellSize) * 2f - 1f;
                    float v = ((ly + 0.5f) / CellSize) * 2f - 1f;
                    float r = Length(u, v);
                    float fill = SmoothStep(0.74f, 0.60f, r);
                    float rim = SmoothStep(0.86f, 0.66f, r) * (1f - fill) * 0.8f;
                    float spec = Mathf.Exp(-((u + 0.18f) * (u + 0.18f) + (v - 0.22f) * (v - 0.22f)) * 12f) * 0.35f;
                    float a = Mathf.Clamp01(fill + rim);
                    if (a <= 1e-4f)
                    {
                        SetCellPixel(pixels, cell, lx, ly, new Color(0, 0, 0, 0));
                        continue;
                    }
                    float lum = Mathf.Clamp01((0.82f + spec) * fill + 0.08f * rim) / a;
                    SetCellPixel(pixels, cell, lx, ly, new Color(lum, lum, lum, a));
                }
            }
        }

        private static void RenderWhiteCell(Color32[] pixels, int cell)
        {
            // Keep opaque white strictly inside lx/ly in [4..CellSize-5] so bilinear filtering never bleeds into neighbors.
            var w = new Color32(255, 255, 255, 255);
            var clear = new Color32(0, 0, 0, 0);
            for (int ly = 0; ly < CellSize; ly++)
            {
                bool yIn = ly >= 4 && ly < CellSize - 4;
                for (int lx = 0; lx < CellSize; lx++)
                {
                    bool inside = yIn && lx >= 4 && lx < CellSize - 4;
                    SetCellPixel(pixels, cell, lx, ly, inside ? w : clear);
                }
            }
        }

        // ---- Analytical 2D SDF helpers ----
        private static float Length(float x, float y) => Mathf.Sqrt(x * x + y * y);

        private static float SmoothStep(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / (e1 - e0));
            return t * t * (3f - 2f * t);
        }

        private static float SmoothMin(float a, float b, float k)
        {
            float h = Mathf.Clamp01(0.5f + 0.5f * (b - a) / k);
            return Mathf.Lerp(b, a, h) - k * h * (1f - h);
        }

        private static float SdRoundBox(float x, float y, float bx, float by, float r)
        {
            float qx = Mathf.Abs(x) - bx + r;
            float qy = Mathf.Abs(y) - by + r;
            return Length(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)) + Mathf.Min(Mathf.Max(qx, qy), 0f) - r;
        }

        private static float SdCapsule(float px, float py, float ax, float ay, float bx, float by, float r)
        {
            float pax = px - ax, pay = py - ay;
            float bax = bx - ax, bay = by - ay;
            float denom = bax * bax + bay * bay;
            float h = denom > 1e-6f ? Mathf.Clamp01((pax * bax + pay * bay) / denom) : 0f;
            return Length(pax - bax * h, pay - bay * h) - r;
        }

        private static float SdDiamond(float x, float y, float r)
        {
            return (Mathf.Abs(x) + Mathf.Abs(y) - r) * 0.70710678f;
        }

        private static float SdHexagon(float x, float y, float r)
        {
            float ax = Mathf.Abs(x);
            float ay = Mathf.Abs(y);
            return Mathf.Max(ax * 0.8660254f + ay * 0.5f, ay) - r;
        }

        private static float SdStar4(float x, float y, float outer, float inner)
        {
            float ax = Mathf.Abs(x);
            float ay = Mathf.Abs(y);
            if (ay > ax) { float t = ax; ax = ay; ay = t; }
            return SdTriangle(ax, ay, outer, 0f, inner, inner, 0f, 0f);
        }

        private static float SdTriangle(float px, float py, float ax, float ay, float bx, float by, float cx, float cy)
        {
            float e0x = bx - ax, e0y = by - ay;
            float e1x = cx - bx, e1y = cy - by;
            float e2x = ax - cx, e2y = ay - cy;
            float v0x = px - ax, v0y = py - ay;
            float v1x = px - bx, v1y = py - by;
            float v2x = px - cx, v2y = py - cy;

            float t0 = Mathf.Clamp01((v0x * e0x + v0y * e0y) / Mathf.Max(1e-6f, e0x * e0x + e0y * e0y));
            float t1 = Mathf.Clamp01((v1x * e1x + v1y * e1y) / Mathf.Max(1e-6f, e1x * e1x + e1y * e1y));
            float t2 = Mathf.Clamp01((v2x * e2x + v2y * e2y) / Mathf.Max(1e-6f, e2x * e2x + e2y * e2y));

            float pq0x = v0x - e0x * t0, pq0y = v0y - e0y * t0;
            float pq1x = v1x - e1x * t1, pq1y = v1y - e1y * t1;
            float pq2x = v2x - e2x * t2, pq2y = v2y - e2y * t2;

            float s = Mathf.Sign(e0x * e2y - e0y * e2x);
            float d0 = pq0x * pq0x + pq0y * pq0y;
            float d1 = pq1x * pq1x + pq1y * pq1y;
            float d2 = pq2x * pq2x + pq2y * pq2y;
            float minD = Mathf.Sqrt(Mathf.Min(d0, Mathf.Min(d1, d2)));

            float c0 = s * (v0x * e0y - v0y * e0x);
            float c1 = s * (v1x * e1y - v1y * e1x);
            float c2 = s * (v2x * e2y - v2y * e2x);
            float inside = Mathf.Min(c0, Mathf.Min(c1, c2));
            return inside > 0f ? -minD : minD;
        }

        private static float SdCrescentBlade(float x, float y, float ax, float ay, float bx, float by, float hOut, float hIn)
        {
            // Exact crescent wing-blade lune spanning tail A(ax,ay) to sharp tapered tip B(bx,by).
            float mx = 0.5f * (ax + bx);
            float my = 0.5f * (ay + by);
            float dx = bx - ax;
            float dy = by - ay;
            float chord = Length(dx, dy);
            if (chord < 1e-5f) return Length(x - mx, y - my);
            float half = chord * 0.5f;
            float nx = -dy / chord;
            float ny = dx / chord;
            float rOut = Length(half, hOut);
            float rIn = Length(half, hIn);
            float dOut = Length(x - (mx + nx * hOut), y - (my + ny * hOut)) - rOut;
            float dIn = Length(x - (mx + nx * hIn), y - (my + ny * hIn)) - rIn;
            return Mathf.Max(dOut, -dIn);
        }

        private static float SdHeart(float x, float y)
        {
            float ax = Mathf.Abs(x);
            float yy = y + 0.58f;
            if (yy + ax > 1.0f)
            {
                float dx = ax - 0.25f;
                float dy = yy - 0.75f;
                return Mathf.Sqrt(dx * dx + dy * dy) - 0.35355339f;
            }
            float d1x = ax, d1y = yy - 1.0f;
            float m = 0.5f * Mathf.Max(ax + yy, 0f);
            float d2x = ax - m, d2y = yy - m;
            float d = Mathf.Sqrt(Mathf.Min(d1x * d1x + d1y * d1y, d2x * d2x + d2y * d2y));
            return d * Mathf.Sign(ax - yy);
        }
    }
}
