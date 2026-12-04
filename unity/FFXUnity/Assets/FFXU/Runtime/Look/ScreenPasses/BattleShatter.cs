#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Looks.ScreenPasses
{
    /// <summary>
    /// The battle-entry transition as the game drew it in one update (native <c>ffxu_battle_shatter</c>,
    /// <c>native/ffx-unity-core/src/shatter.rs</c>): a random encounter breaks the last field frame into pieces of
    /// glass that fall away (<c>opus_encount4_*</c>, drawn by <c>BrokenScreenEffect_render</c>). Each piece has two
    /// halves: the first is textured with the captured frame, the second is lit (its colours). The game counts its
    /// own progress in the pieces it moves once a tick, so the transition follows the game's speed.
    /// </summary>
    public sealed class BattleShatter
    {
        public const int HeaderBytes = 52, Verts = 8, HalfBytes = 4 + 4 + 16 + 64 + Verts * (12 + 8 + 16), PieceBytes = 2 * HalfBytes;

        /// <summary>One half of a piece: its vertices (6 or 8), matrix, and per vertex position, UV and colour.</summary>
        public struct Half
        {
            public int Count;
            /// <summary><c>+0</c>: how the game's <c>setColour</c> treated the colour (1: the alpha became
            /// <c>1.25 - (1 - a)^2</c>; 2: that and white; others: as given).</summary>
            public uint Mode;
            /// <summary><c>+0x30</c>: the colour the game drew the half with this render (its shader's <c>cb0[2]</c>).</summary>
            public Color Draw;
            public Matrix4x4 Matrix;
            public Vector3[] Position;
            public Vector2[] Uv;
            public Color[] Colour;
        }

        public uint Update { get; private set; }
        /// <summary>Renders that drew the pieces this update, and frame captures (the glass is made of that frame).</summary>
        public uint Renders { get; private set; }
        public uint Captures { get; private set; }
        /// <summary>The glass's set-ups this update (<c>graphicBrokenScreenInitializeBlockDataWithGivenBuffer</c>, once per
        /// piece), in the update the first piece draws.</summary>
        public uint Setups { get; private set; }
        /// <summary><c>+5</c> (armed) and <c>+6</c> (one draw per arming: the pieces thin out and fall).</summary>
        public bool Armed { get; private set; }
        public bool Once { get; private set; }
        /// <summary>The pieces' opacity (<c>+8</c>): 1 while the glass is whole, falling to 0 as pieces leave.</summary>
        public float Opacity { get; private set; }
        public uint BattleStatus { get; private set; }
        public bool Paused { get; private set; }
        /// <summary>The game's render target for the pieces (<c>+0x6c</c>, <c>+0x70</c>): the space they are drawn in.</summary>
        public int TargetWidth { get; private set; }
        public int TargetHeight { get; private set; }
        public readonly List<(Half First, Half Second)> Pieces = new List<(Half, Half)>(256);

        /// <summary>The game drew the transition this update.</summary>
        public bool Drawn => Renders > 0 && Pieces.Count > 0;

        public void Clear()
        {
            Update = 0; TargetWidth = 0; TargetHeight = 0; Renders = 0; Captures = 0; Setups = 0; Armed = false; Once = false; Opacity = 0; BattleStatus = 0; Paused = false;
            Pieces.Clear();
        }

        /// <summary>Reads the encoding; false (and cleared) when it is not one.</summary>
        public bool Decode(ReadOnlySpan<byte> bytes)
        {
            Clear();
            if (bytes.Length < HeaderBytes || bytes[0] != 'B' || bytes[1] != 'R' || bytes[2] != 'K' || bytes[3] != 'S') return false;
            uint count = W(bytes, 48);
            if (count > 4096 || bytes.Length < HeaderBytes + PieceBytes * (long)count) return false;
            Update = W(bytes, 4); Renders = W(bytes, 8); Captures = W(bytes, 12); Setups = W(bytes, 16); Armed = W(bytes, 20) != 0; Once = W(bytes, 24) != 0;
            Opacity = F(bytes, 28); BattleStatus = W(bytes, 32); Paused = W(bytes, 36) != 0;
            TargetWidth = (int)Math.Min(W(bytes, 40), 1u << 15); TargetHeight = (int)Math.Min(W(bytes, 44), 1u << 15);
            for (int i = 0; i < count; i++)
            {
                int at = HeaderBytes + PieceBytes * i;
                Pieces.Add((ReadHalf(bytes, at), ReadHalf(bytes, at + HalfBytes)));
            }
            return true;
        }

        private static Half ReadHalf(ReadOnlySpan<byte> b, int at)
        {
            var h = new Half
            {
                Count = (int)Math.Min(W(b, at), Verts),
                Mode = W(b, at + 4),
                Draw = new Color(F(b, at + 8), F(b, at + 12), F(b, at + 16), F(b, at + 20)),
                Position = new Vector3[Verts],
                Uv = new Vector2[Verts],
                Colour = new Color[Verts],
            };
            var m = new Matrix4x4();
            for (int k = 0; k < 16; k++) m[k % 4, k / 4] = F(b, at + 24 + 4 * k);
            h.Matrix = m;
            int pos = at + 24 + 64, uv = pos + Verts * 12, colour = uv + Verts * 8;
            for (int j = 0; j < Verts; j++)
            {
                h.Position[j] = new Vector3(F(b, pos + 12 * j), F(b, pos + 12 * j + 4), F(b, pos + 12 * j + 8));
                h.Uv[j] = new Vector2(F(b, uv + 8 * j), F(b, uv + 8 * j + 4));
                h.Colour[j] = new Color(F(b, colour + 16 * j), F(b, colour + 16 * j + 4), F(b, colour + 16 * j + 8), F(b, colour + 16 * j + 12));
            }
            return h;
        }

        private static uint W(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(at, 4));
        private static float F(ReadOnlySpan<byte> b, int at) => BitConverter.Int32BitsToSingle((int)W(b, at));

        /// <summary>
        /// How the game's glass UVs follow the pieces' places while they rest (a transition's first update): the
        /// least-squares <c>k</c> in <c>u - 0.5 = k.x * x</c>, <c>v - 0.5 = k.y * y</c> over the first halves. Not quite
        /// 0.5: the random encounter's glass measured (0.566, 0.424) at every window size (test-box, 2026-12-05), so its
        /// edge pieces reach u = -0.06..1.06. 0.5 where a slope cannot be read or is far from it.
        /// </summary>
        public static Vector2 UvSlope(BattleShatter s)
        {
            double xu = 0, xx = 0, yv = 0, yy = 0;
            foreach (var (a, _) in s.Pieces)
                for (int j = 0; j < a.Count; j++)
                {
                    Vector3 p = a.Position[j]; Vector2 uv = a.Uv[j];
                    xu += p.x * (uv.x - 0.5); xx += p.x * p.x; yv += p.y * (uv.y - 0.5); yy += p.y * p.y;
                }
            static float Slope(double num, double den)
            {
                float k = den > 1e-6 ? (float)(num / den) : 0.5f;
                return k >= 0.35f && k <= 0.75f ? k : 0.5f;
            }
            return new Vector2(Slope(xu, xx), Slope(yv, yy));
        }

        /// <summary>
        /// A vertex's colour as the game's pixel shaders take it: the vertex colour times the colour the game drew the
        /// half with (<c>setColour</c>'s; <c>1.25 - (1 - opacity)^2</c> in alpha while the glass breaks). A piece the game
        /// has finished with keeps flying past the screen with vertex alpha 0: it is not seen in the game, and so
        /// not here.
        /// </summary>
        public static Color Shade(in Half h, int j) => h.Colour[j] * h.Draw;

        /// <summary>The game's triangles for a six- or eight-vertex piece (<c>BrokenScreenEffect_fillIndices</c>).</summary>
        public static readonly int[] Indices6 = { 0, 4, 1, 0, 1, 2, 0, 2, 3, 0, 3, 5, 0, 5, 4, 1, 4, 5, 5, 2, 1, 3, 2, 5 };
        public static readonly int[] Indices8 = { 0, 4, 6, 0, 6, 1, 0, 1, 2, 0, 2, 3, 1, 6, 7, 1, 7, 2, 4, 5, 7, 4, 7, 6, 0, 3, 4, 3, 5, 4, 3, 2, 7, 3, 7, 5 };
        public static int[]? IndicesFor(int count) => count switch { 6 => Indices6, 8 => Indices8, _ => null };
    }
}
