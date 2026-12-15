#nullable enable
using UnityEngine;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B402 (owner: the Mimic's CTB face is "a tiny dark blob in a big empty circle"): a fiend's picture is
    /// framed from its body's points, which can be far from what is drawn (parts the game hides, a far head point, an
    /// effect's bones). Once a picture has settled, its slot is read back once (<see cref="BattlePortraits"/>'s colour
    /// probe) and cropped to the drawn pixels: re-centred on them and zoomed so they fill at least
    /// <see cref="MinFill"/> of the disc. A dark fiend is also lit up a little (<see cref="Lift"/>).
    /// </summary>
    internal static class PortraitCrop
    {
        /// <summary>The share of the disc's width the drawn pixels' larger side must reach; below it the picture is cropped.</summary>
        internal const float MinFill = .60f;
        /// <summary>The share of the disc's width a cropped picture's larger side is brought to.</summary>
        internal const float TargetFill = .80f;
        /// <summary>The most a picture is zoomed in (a radius never below this share of the framed one).</summary>
        internal const float MostZoom = 4f;
        /// <summary>Coverage (0..1) that counts as drawn.</summary>
        internal const float Drawn = .25f;

        /// <summary>A crop of a picture: its centre moved by (X, Y) framed radii (right, up as seen) and its radius scaled by Scale.</summary>
        internal struct Crop
        {
            public float X, Y, Scale;
            public static Crop None => new Crop { Scale = 1 };
            public bool IsNone => X == 0 && Y == 0 && Scale == 1;
        }

        /// <summary>The drawn pixels of a slot read back (<paramref name="coverage"/>, row 0 at the bottom, size square).</summary>
        internal struct Pixels
        {
            /// <summary>The drawn share of the disc, and the drawn box in picture units (-1..1 across, x right, y up).</summary>
            public float Share, X0, X1, Y0, Y1;
            public int Count;
            /// <summary>Whether the drawn box reaches the picture's edge (more of the fiend is outside the picture).</summary>
            public bool AtEdge;
        }

        internal static Pixels Measure(float[] coverage, int size)
        {
            var p = new Pixels();
            if (size <= 0 || coverage.Length < size * size) return p;
            int minX = size, maxX = -1, minY = size, maxY = -1, inside = 0, inDisc = 0;
            float half = size * .5f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = x + .5f - half, dy = y + .5f - half;
                    bool disc = dx * dx + dy * dy <= half * half;
                    if (disc) inside++;
                    if (coverage[y * size + x] < Drawn) continue;
                    p.Count++;
                    if (disc) inDisc++;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            p.Share = inside > 0 ? inDisc / (float)inside : 0;
            if (p.Count == 0) return p;
            float unit = 2f / size;
            p.X0 = minX * unit - 1; p.X1 = (maxX + 1) * unit - 1;
            p.Y0 = minY * unit - 1; p.Y1 = (maxY + 1) * unit - 1;
            p.AtEdge = minX == 0 || minY == 0 || maxX == size - 1 || maxY == size - 1;
            return p;
        }

        /// <summary>The crop for these drawn pixels: none when they already fill <see cref="MinFill"/>, touch the edge or are none.</summary>
        internal static Crop For(in Pixels p)
        {
            if (p.Count < 4 || p.AtEdge) return Crop.None;
            float fill = .5f * Mathf.Max(p.X1 - p.X0, p.Y1 - p.Y0);
            if (!(fill > 0) || fill >= MinFill) return Crop.None;
            return new Crop
            {
                X = .5f * (p.X0 + p.X1), Y = .5f * (p.Y0 + p.Y1),
                Scale = Mathf.Max(fill / TargetFill, 1f / MostZoom),
            };
        }

        /// <summary>The brightness (HSV value, display) below which a fiend is lit up, and the most it is.</summary>
        internal const float DarkValue = .45f, DarkestValue = .15f, MostLift = 1.8f;

        /// <summary>How much a fiend of this mean colour (display values) is lit up: 1 for a bright one, more for a dark one.</summary>
        internal static float Lift(Color meanGamma)
        {
            Color.RGBToHSV(meanGamma, out _, out _, out float v);
            if (!(v < DarkValue)) return 1f;
            return Mathf.Lerp(MostLift, 1f, Mathf.InverseLerp(DarkestValue, DarkValue, v));
        }

        /// <summary>A crop part-way between two (for easing a cell's crop in).</summary>
        internal static Crop Lerp(in Crop a, in Crop b, float t) => new Crop
        {
            X = Mathf.Lerp(a.X, b.X, t), Y = Mathf.Lerp(a.Y, b.Y, t), Scale = Mathf.Lerp(a.Scale, b.Scale, t),
        };
    }
}
