#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Looks.ScreenPasses
{
    /// <summary>
    /// The flashback ("dream") filter as the game drew it in one update (native <c>ffxu_dream_filter</c>,
    /// <c>native/ffx-unity-core/src/dream.rs</c>): the quads <c>graphicDrawDream</c> handed to
    /// <c>graphicDrawUIElement</c>, in the game's order, with the dream state. The game draws them over the whole
    /// picture while <c>g_DreamPhase</c> is 5 on its dream maps (Baaj's flashback, room 165, among them): a tiled
    /// grain (<c>Noise.dds</c>), a flat sepia quad, a vignette (<c>Vignette.dds</c>) and, every third frame, three
    /// dirt sparks; paused, the four records it saved again.
    /// </summary>
    public sealed class DreamFilter
    {
        public const int HeaderBytes = 36, QuadBytes = 40;
        /// <summary>The game's PS2 screen, whose units the quads are in.</summary>
        public const float ScreenWidth = 512, ScreenHeight = 416;

        public enum Texture : byte { None = 0, Dirt1 = 1, Dirt2 = 2, Dirt3 = 3, Noise = 4, Vignette = 5, Other = 255 }

        /// <summary>One quad: (x0, y0)-(x1, y1) in PS2 units, its UVs (v down), the colour bytes (0x80 is 1.0) and texture.</summary>
        public struct Quad
        {
            public Rect Rect;
            public Vector4 Uv;
            public Color32 Colour;
            public Texture Texture;
            /// <summary>The colour as the game's menu shader takes it: bytes / 255 (so 0x80 is 0.502).</summary>
            public Color Vertex => new Color(Colour.r / 255f, Colour.g / 255f, Colour.b / 255f, Colour.a / 255f);
        }

        public uint Update { get; private set; }
        public bool On { get; private set; }
        public uint Phase { get; private set; }
        public float Fade { get; private set; }
        public bool Paused { get; private set; }
        public uint Map { get; private set; }
        /// <summary>Times <c>graphicDrawDream</c> ran in the update.</summary>
        public uint Calls { get; private set; }
        public readonly List<Quad> Quads = new List<Quad>(8);

        /// <summary>The maps <c>drawDreamEffect</c> draws the filter on (0xa5 = 165, Baaj's fire, among them).</summary>
        public static bool IsDreamMap(uint map) => map is 0x86 or 0xa5 or 0xbf or 0xf9 or 0xfc or 0x129 or 0x187;

        /// <summary>The game drew the filter this update (phase 5 and at least one quad).</summary>
        public bool Drawn => Calls > 0 && Quads.Count > 0;

        /// <summary>
        /// How strongly the filter shows, 0..1, for a look that draws its own: 1 - the fade while the game drew it, 0
        /// otherwise. The game scales every layer's alpha by it.
        /// </summary>
        public float Strength => Drawn ? Mathf.Clamp01(1 - Fade) : 0;

        public void Clear()
        {
            Update = 0; On = false; Phase = 0; Fade = 0; Paused = false; Map = 0; Calls = 0;
            Quads.Clear();
        }

        /// <summary>Reads the encoding; false (and cleared) when it is not one.</summary>
        public bool Decode(ReadOnlySpan<byte> bytes)
        {
            Clear();
            if (bytes.Length < HeaderBytes || bytes[0] != 'D' || bytes[1] != 'R' || bytes[2] != 'M' || bytes[3] != 'F') return false;
            uint count = W(bytes, 32);
            if (count > 64 || bytes.Length < HeaderBytes + QuadBytes * (int)count) return false;
            Update = W(bytes, 4); On = W(bytes, 8) != 0; Phase = W(bytes, 12); Fade = F(bytes, 16); Paused = W(bytes, 20) != 0; Map = W(bytes, 24); Calls = W(bytes, 28);
            for (int i = 0; i < count; i++)
            {
                int at = HeaderBytes + QuadBytes * i;
                float x0 = F(bytes, at), y0 = F(bytes, at + 4), x1 = F(bytes, at + 8), y1 = F(bytes, at + 12);
                Quads.Add(new Quad
                {
                    Rect = Rect.MinMaxRect(Mathf.Min(x0, x1), Mathf.Min(y0, y1), Mathf.Max(x0, x1), Mathf.Max(y0, y1)),
                    Uv = new Vector4(F(bytes, at + 16), F(bytes, at + 20), F(bytes, at + 24), F(bytes, at + 28)),
                    Colour = new Color32(bytes[at + 32], bytes[at + 33], bytes[at + 34], bytes[at + 35]),
                    Texture = (Texture)bytes[at + 36],
                });
            }
            return true;
        }

        /// <summary>
        /// An encoding as native <c>dream::Frame::encode_into</c> writes it (the cost run's stand-in dream, and the
        /// tests): phase 5, the given fade and map, one call, the quads (rect in PS2 units, UVs 0..1, colour, texture).
        /// </summary>
        public static byte[] Encode(uint update, float fade, uint map, params (Rect Rect, Color32 Colour, Texture Texture)[] quads)
        {
            var b = new byte[HeaderBytes + QuadBytes * quads.Length];
            void Wr(int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at, 4), v);
            void Fl(int at, float v) => Wr(at, (uint)BitConverter.SingleToInt32Bits(v));
            b[0] = (byte)'D'; b[1] = (byte)'R'; b[2] = (byte)'M'; b[3] = (byte)'F';
            Wr(4, update); Wr(8, 1); Wr(12, 5); Fl(16, fade); Wr(20, 0); Wr(24, map); Wr(28, 1); Wr(32, (uint)quads.Length);
            for (int i = 0; i < quads.Length; i++)
            {
                int at = HeaderBytes + QuadBytes * i;
                var q = quads[i];
                Fl(at, q.Rect.xMin); Fl(at + 4, q.Rect.yMin); Fl(at + 8, q.Rect.xMax); Fl(at + 12, q.Rect.yMax);
                Fl(at + 16, 0); Fl(at + 20, 0); Fl(at + 24, 1); Fl(at + 28, 1);
                b[at + 32] = q.Colour.r; b[at + 33] = q.Colour.g; b[at + 34] = q.Colour.b; b[at + 35] = q.Colour.a;
                b[at + 36] = (byte)q.Texture;
            }
            return b;
        }

        private static uint W(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(at, 4));
        private static float F(ReadOnlySpan<byte> b, int at) => BitConverter.Int32BitsToSingle((int)W(b, at));

        /// <summary>The game's archive path of a texture (read from the player's install at run time; never shipped).</summary>
        public static string? ArchivePath(Texture t) => t switch
        {
            Texture.Dirt1 => Folder + "dirt01.dds.phyre",
            Texture.Dirt2 => Folder + "dirt02.dds.phyre",
            Texture.Dirt3 => Folder + "dirt03.dds.phyre",
            Texture.Noise => Folder + "Noise.dds.phyre",
            Texture.Vignette => Folder + "Vignette.dds.phyre",
            _ => null,
        };
        private const string Folder = "/FFX_Data/GameData/PS3Data/map/dream/fp/tex/D3D11/";

        /// <summary>
        /// A quad's place on the window (0..1, y down). The game maps its PS2 screen onto the 16:9 picture
        /// (<c>x * 3.75</c>, <c>y * 2.596</c> at 1920 x 1080), so at 16:9 every quad lands where the game puts it.
        /// At other aspects the filter still covers the whole window (ff33's rule: a translucent filter covers 100% of
        /// the target): a full-screen layer is stretched over it, and a spark keeps its 16:9 shape, sized by the
        /// window's height, at its place stretched across the width.
        /// </summary>
        public static Rect Place(Rect ps2, float aspect)
        {
            if (IsFullScreen(ps2)) return new Rect(0, 0, 1, 1);
            float h = ps2.height / ScreenHeight;
            float w = ps2.width / ScreenWidth * (16f / 9f) / Mathf.Max(aspect, 1e-3f);
            float cx = ps2.center.x / ScreenWidth, cy = ps2.center.y / ScreenHeight;
            return new Rect(cx - w / 2, cy - h / 2, w, h);
        }

        /// <summary>A quad that covers the PS2 screen (the grain, the sepia and the vignette).</summary>
        public static bool IsFullScreen(Rect ps2) => ps2.xMin <= 1 && ps2.yMin <= 1 && ps2.xMax >= ScreenWidth - 1 && ps2.yMax >= ScreenHeight - 1;
    }
}
