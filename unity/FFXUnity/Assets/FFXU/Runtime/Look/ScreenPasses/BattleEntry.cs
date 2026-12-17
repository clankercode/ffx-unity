#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Looks.ScreenPasses
{
    /// <summary>
    /// The story battles' entry effect (the "swirl": lane B512) as the game drew it in one update, read from
    /// native <c>entry.rs</c>'s "BENL" encoding (<c>ffxu_battle_entry</c>). <c>opu_encount</c>'s op 12 makes the
    /// lines once (a ring of <see cref="Lines"/> round the screen, each from the screen's middle to a point on its
    /// border) and op 13 draws them every update: each line's two vertices are where the make put them, the screen's
    /// middle and its end; its <see cref="Head"/> (the head; its step is 0 in the game) and <see cref="Fade"/> (the
    /// fade, growing by its step each update until the fade byte has run out, then from 0 again) move only their
    /// texture coordinates (<see cref="TexInner"/>, <see cref="TexOuter"/>: the end's towards the middle's). The fade
    /// byte is each line's brightness (0..128), in sixteen steps up from
    /// the fade's start and sixteen down from 0.3; <see cref="Near"/> and <see cref="Far"/> (the depths the game
    /// hands its radial line effect) scale it at the inner and the outer vertex. The same make starts the HD game's
    /// blur (<see cref="BlurActive"/>: a zoom blur whose two accumulators blend with <see cref="WeightA"/> and
    /// <see cref="WeightB"/> and resample with <see cref="ZoomA"/> and <see cref="ZoomB"/>), which gives the picture
    /// back once its time passes 5 (<see cref="BlurStrength"/>), and holds the battle's read (<see cref="ReadHold"/>).
    /// <list type="bullet">
    /// <item>The game's screen units: 1.0 is the PS2 screen's width (512 pixels), 0.8125 its height (416); the
    /// lines' start is its middle (0.5, 0.40625).</item>
    /// <item>The entry part: 0 is the random entry (the broken screen, <see cref="BattleShatter"/>), 1-3 the story
    /// one (this swirl), 255 none in the update.</item>
    /// </list>
    /// </summary>
    public sealed class BattleEntry
    {
        public const int Lines = 0x740;
        /// <summary>The magic and twenty-six words.</summary>
        public const int HeadBytes = 4 + 26 * 4;
        public const int Bytes = HeadBytes + Lines * 9 * 4;

        public uint Update;
        /// <summary>The battle's status byte at the update's end.</summary>
        public uint Battle;
        /// <summary>The entry part that started in the update (255: none).</summary>
        public int Part = 255;
        public uint EffectId;
        public uint Draws;
        /// <summary>The game's hold flag: the lines do not advance while it is set (paused).</summary>
        public bool Hold;
        /// <summary>The lines' colour: the game's bytes at <c>obj + 0xc8</c> (signed, as the game stores them).</summary>
        public int ColourR, ColourG, ColourB;
        /// <summary>The radial line effect's colour (r, r, g over 255, a over 128).</summary>
        public Color Radial;
        /// <summary>
        /// The radial line effect's depths as the game scales them for its vertices (the whole of its floats over
        /// 128: 1 is 128): the lines' brightness scale at the outer (far) and the inner (near) vertex.
        /// </summary>
        public float Far, Near;
        /// <summary>The lines' centre (the unit's place) in the game's screen units.</summary>
        public Vector2 Centre;
        /// <summary>
        /// <c>g_BtlReadHold</c> at the update's end: the updates the battle's read is held for (the make sets 90).
        /// </summary>
        public uint ReadHold;
        /// <summary>
        /// The HD blur effect is on: <c>BlurEffect_update</c> was called in, or a few updates before, this one. Its
        /// time grows by 0.098 an update.
        /// </summary>
        public bool BlurActive;
        public float BlurTime, WeightA, WeightB;
        /// <summary>The zooms about the screen's middle the blur's two passes resample with (x, y).</summary>
        public Vector2 ZoomA, ZoomB;

        public readonly float[] Sx = new float[Lines], Sy = new float[Lines], Ex = new float[Lines], Ey = new float[Lines];
        public readonly float[] Head = new float[Lines], HeadStep = new float[Lines], Fade = new float[Lines], FadeStep = new float[Lines];
        /// <summary>Each line's brightness as the game keeps it (0..128).</summary>
        public readonly float[] FadeByte = new float[Lines];
        private bool _lines;

        public bool Drawn => Draws > 0;

        /// <summary>
        /// The lines' colour as the PS2 draws it: its packet's vertex bytes in the PS2's fixed point, 0x80 its 1.0
        /// (so the game's 0x80 is white, and anything above it saturates).
        /// </summary>
        public Color32 Colour => new Color32(Unit(ColourR), Unit(ColourG), Unit(ColourB), 255);

        private static byte Unit(int word) => (byte)Mathf.Min(255, (word & 0xff) * 2);

        /// <summary>
        /// How much of the picture the blur covers, 0..1: the game's composite takes it back from its time 5 to 9
        /// (<c>OutputScale</c> w = 1 - (t - 5) x 0.25); nothing while the effect is off.
        /// </summary>
        public float BlurAlpha => BlurActive ? BlurStrength(BlurTime) : 0f;

        /// <summary><see cref="BlurAlpha"/> at a blur time.</summary>
        public static float BlurStrength(float time)
        {
            if (float.IsNaN(time)) return 0f;
            return time <= 5f ? 1f : Mathf.Clamp01(1f - (time - 5f) * 0.25f);
        }

        /// <summary>
        /// The blur's steps a rendered frame takes for the game's <paramref name="updatesPerFrame"/> updates (x: the
        /// steps, y: each step's share of one update's zoom and blend), so that the trail moves at the game's pace
        /// and smoothly at any frame rate or speed: half an update a frame is half a step, two are two steps, and
        /// a paused game (none) holds it.
        /// </summary>
        public static Vector2 StepsPerFrame(float updatesPerFrame)
        {
            if (float.IsNaN(updatesPerFrame)) return new Vector2(1f, 1f);
            if (updatesPerFrame <= 0f) return Vector2.zero;
            if (updatesPerFrame < 1f) return new Vector2(1f, updatesPerFrame);
            return new Vector2(Mathf.Min(8f, Mathf.Round(updatesPerFrame)), 1f);
        }

        /// <summary>An update that took more frames than this was a hitch (a load, a stall), not the game's pace.</summary>
        public const int HitchFrames = 4;

        /// <summary>
        /// The game's updates a frame as an average: <paramref name="rate"/> moved an eighth of the way to the update
        /// that just ended (<paramref name="updates"/> in <paramref name="frames"/> frames; at most 8), for the trail's
        /// pace (<see cref="StepsPerFrame"/>). The first call (<paramref name="frames"/> 0) and a hitch (more than
        /// <see cref="HitchFrames"/> frames an update: the game stalled, as while a battle loads) leave it: the trail
        /// keeps its memory through the hitch and moves on at the pace the game had. <paramref name="started"/> is the
        /// count to hand back for the next update.
        /// </summary>
        public static float Rate(float rate, uint updates, int frames, out int started)
        {
            started = 1;
            if (float.IsNaN(rate)) rate = 0f;
            if (frames <= 0 || frames > HitchFrames) return rate;
            return Mathf.Lerp(rate, Mathf.Min(8f, updates / (float)frames), 1f / 8f);
        }

        /// <summary>
        /// Reads an encoding. False (and cleared) when it is not one: too short for the head, another magic, a
        /// length between the head and the whole, or not a number in it.
        /// </summary>
        public bool Decode(ReadOnlySpan<byte> b)
        {
            Clear();
            if (b.Length != HeadBytes && b.Length != Bytes) return false;
            if (b[0] != (byte)'B' || b[1] != (byte)'E' || b[2] != (byte)'N' || b[3] != (byte)'L') return false;
            Update = Word(b, 1);
            Battle = Word(b, 2);
            Part = (int)Word(b, 3);
            EffectId = Word(b, 4);
            Draws = Word(b, 5);
            Hold = Word(b, 6) != 0;
            ColourR = (int)Word(b, 7);
            ColourG = (int)Word(b, 8);
            ColourB = (int)Word(b, 9);
            Radial = new Color(Float(Word(b, 10)), Float(Word(b, 11)), Float(Word(b, 12)), Float(Word(b, 13)));
            Far = Mathf.Clamp01(Number(Float(Word(b, 14))));
            Near = Mathf.Clamp01(Number(Float(Word(b, 15))));
            Centre = new Vector2(Float(Word(b, 16)), Float(Word(b, 17)));
            ReadHold = Word(b, 18);
            BlurActive = Word(b, 19) != 0;
            BlurTime = Number(Float(Word(b, 20)));
            WeightA = Mathf.Clamp01(Number(Float(Word(b, 21))));
            WeightB = Mathf.Clamp01(Number(Float(Word(b, 22))));
            ZoomA = Zoom(Float(Word(b, 23)), Float(Word(b, 24)));
            ZoomB = Zoom(Float(Word(b, 25)), Float(Word(b, 26)));
            if (!Drawn || b.Length < Bytes) return true;
            int at = HeadBytes / 4;
            _lines = true;
            for (int k = 0; k < Lines; k++, at += 9)
            {
                // a line's place is the game's screen units: NaN, infinite or absurd values collapse the line
                // to the screen's middle (no length, so no quad), whatever they would have done to the mesh
                float sx = Float(Word(b, at)), sy = Float(Word(b, at + 1)), ex = Float(Word(b, at + 2)), ey = Float(Word(b, at + 3));
                bool ok = Usable(sx) && Usable(sy) && Usable(ex) && Usable(ey);
                Sx[k] = ok ? sx : Middle.x; Sy[k] = ok ? sy : Middle.y;
                Ex[k] = ok ? ex : Middle.x; Ey[k] = ok ? ey : Middle.y;
                Head[k] = Bounded(Float(Word(b, at + 4)));
                HeadStep[k] = Bounded(Float(Word(b, at + 5)));
                Fade[k] = Bounded(Float(Word(b, at + 6)));
                FadeStep[k] = Bounded(Float(Word(b, at + 7)));
                FadeByte[k] = Number(Float(Word(b, at + 8)));
            }
            return true;
        }

        private static uint Word(ReadOnlySpan<byte> b, int i) => BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(i * 4, 4));

        private static float Float(uint word) => BitConverter.Int32BitsToSingle((int)word);

        /// <summary>A float the picture can work with: not a number is 0, the infinite is its largest.</summary>
        private static float Number(float v) => float.IsNaN(v) ? 0f : float.IsInfinity(v) ? Mathf.Sign(v) * float.MaxValue : v;

        /// <summary>Whether a screen-unit value is one the picture can use: finite and in [-2, 3] (the game's
        /// screen is 1.0 by 0.8125, with the head and fade in 0..1).</summary>
        private static bool Usable(float v) => !float.IsNaN(v) && !float.IsInfinity(v) && v >= -2f && v <= 3f;

        /// <summary>A head, fade or step as the picture can use it: outside [-2, 3] it is 0.5 (a texture
        /// coordinate's mid), so TexInner/TexOuter stay finite.</summary>
        private static float Bounded(float v) => Usable(v) ? v : 0.5f;

        /// <summary>A zoom about the middle as the blur's pass takes it: none when it is not a number near 1.</summary>
        private static Vector2 Zoom(float x, float y)
        {
            x = Number(x); y = Number(y);
            if (x < 0.25f || x > 64f || y < 0.25f || y > 64f) return Vector2.one;
            return new Vector2(x, y);
        }

        public void Clear()
        {
            Update = 0; Battle = 0; Part = 255; EffectId = 0; Draws = 0; Hold = false;
            ColourR = ColourG = ColourB = 0;
            Radial = Color.clear;
            Far = Near = 0;
            Centre = Vector2.zero;
            ReadHold = 0;
            BlurActive = false;
            BlurTime = WeightA = WeightB = 0;
            ZoomA = ZoomB = Vector2.zero;
            if (!_lines) return;
            Array.Clear(Sx, 0, Lines); Array.Clear(Sy, 0, Lines); Array.Clear(Ex, 0, Lines); Array.Clear(Ey, 0, Lines);
            Array.Clear(Head, 0, Lines); Array.Clear(HeadStep, 0, Lines); Array.Clear(Fade, 0, Lines); Array.Clear(FadeStep, 0, Lines);
            Array.Clear(FadeByte, 0, Lines);
            _lines = false;
        }

        /// <summary>
        /// Line <paramref name="k"/>'s inner vertex: its start, the screen's middle. The game's draw writes the record's
        /// first position there whatever the line's head and fade are: neither moves a vertex.
        /// </summary>
        public Vector2 Inner(int k) => new Vector2(Sx[k], Sy[k]);

        /// <summary>
        /// Line <paramref name="k"/>'s outer vertex: its end on the ring (the screen's border), as long into its fade as
        /// at its start. An earlier reading moved it back by the fade (to 66% of its length at most), which drew the
        /// lines' white as a panel inset from the window with a border of the picture round it.
        /// </summary>
        public Vector2 Outer(int k) => new Vector2(Ex[k], Ey[k]);

        /// <summary>
        /// Line <paramref name="k"/>'s inner texture coordinate: its end's moved back towards its start's by the head (the
        /// game's draw writes it to the first vertex; the head's step is 0, so it stays at the start's).
        /// </summary>
        public Vector2 TexInner(int k) => new Vector2(Sx[k] + (Ex[k] - Sx[k]) * Head[k], Sy[k] + (Ey[k] - Sy[k]) * Head[k]);

        /// <summary>
        /// Line <paramref name="k"/>'s outer texture coordinate: its end's moved back towards its start's by the fade (the
        /// game's draw writes it to the second vertex). FFXU's lines are flat coloured, so the fade acts by the fade byte.
        /// </summary>
        public Vector2 TexOuter(int k) => new Vector2(Sx[k] + (Ex[k] - Sx[k]) * Fade[k], Sy[k] + (Ey[k] - Sy[k]) * Fade[k]);

        /// <summary>
        /// Line <paramref name="k"/>'s brightness at its inner and its outer vertex (0..1): its fade byte over 128,
        /// times the game's depths, as the game writes its two vertices' alphas.
        /// </summary>
        public Vector2 Alpha(int k)
        {
            float fade = Mathf.Clamp(FadeByte[k], 0f, 128f) / 128f;
            return new Vector2(Mathf.Clamp01(fade * Near), Mathf.Clamp01(fade * Far));
        }

        /// <summary>
        /// A place in the game's screen units on the window (pixels, y down). The game maps its PS2 screen onto the
        /// 16:9 picture; so at 16:9 the units run over the whole window, and at other aspects the picture keeps
        /// its 16:9 shape, sized by the window's height, about its middle (Classic), or is stretched over the
        /// whole window (Remastered, so the lines reach its edges).
        /// </summary>
        public static Vector2 Window(float x, float y, float width, float height, bool stretch)
        {
            float w = stretch ? width : height * 16f / 9f;
            return new Vector2((width - w) / 2 + x * w, y / 0.8125f * height);
        }

        /// <summary>
        /// A line's thickness in pixels: Classic draws the game's line primitive, one of its 512 pixels across the
        /// picture; Remastered a thin line (2.5 pixels at 1080) whose quad is twice as wide, for its soft edge.
        /// </summary>
        public static float Thickness(float width, float height, bool stretch)
        {
            if (stretch) return Mathf.Max(1.5f, height / 432f);
            return Window(1, 0, width, height, false).x / 512f;
        }

        /// <summary>
        /// The lines' quads on a window (pixels, y down) for <see cref="EntryPass"/>: each line with a brightness
        /// is a quad from the screen's middle to its end on the ring, square to the line, half <see cref="Thickness"/>
        /// wide (Classic: a hard edge) or the whole of it (Remastered: the glow falls off from the middle), with u
        /// -1..1 across, v 0 at the inner end and 1 at the outer, and the colour at each end. The lines meet at the
        /// middle, where they stack to white; at the rim each pixel has one, as bright as the game's far depth has it.
        /// Lines that are dark or have no length take no quad. Returns the quads written.
        /// </summary>
        public static int LineQuads(BattleEntry e, float width, float height, bool stretch, List<Vector3> pos, List<Vector2> uv, List<Color32> col)
        {
            int n = 0;
            if (!e.Drawn) return n;
            var colour = e.Colour;
            float half = Thickness(width, height, stretch) * (stretch ? 1f : 0.5f);
            for (int k = 0; k < Lines; k++)
            {
                var a = e.Alpha(k);
                if (a.x <= 1f / 255f && a.y <= 1f / 255f) continue;
                var inner = e.Inner(k);
                var outer = e.Outer(k);
                Vector2 p = Window(inner.x, inner.y, width, height, stretch), q = Window(outer.x, outer.y, width, height, stretch);
                Vector2 d = q - p;
                float len = d.magnitude;
                if (!(len >= 1e-3f)) continue;
                Vector2 side = new Vector2(d.y, -d.x) * (half / len);
                pos.Add(new Vector3(p.x - side.x, p.y - side.y, 0f));
                pos.Add(new Vector3(p.x + side.x, p.y + side.y, 0f));
                pos.Add(new Vector3(q.x + side.x, q.y + side.y, 0f));
                pos.Add(new Vector3(q.x - side.x, q.y - side.y, 0f));
                uv.Add(new Vector2(-1f, 0f)); uv.Add(new Vector2(1f, 0f)); uv.Add(new Vector2(1f, 1f)); uv.Add(new Vector2(-1f, 1f));
                byte innerA = (byte)Mathf.Clamp(Mathf.RoundToInt(a.x * 255f), 0, 255), outerA = (byte)Mathf.Clamp(Mathf.RoundToInt(a.y * 255f), 0, 255);
                col.Add(new Color32(colour.r, colour.g, colour.b, innerA));
                col.Add(new Color32(colour.r, colour.g, colour.b, innerA));
                col.Add(new Color32(colour.r, colour.g, colour.b, outerA));
                col.Add(new Color32(colour.r, colour.g, colour.b, outerA));
                n++;
            }
            return n;
        }

        /// <summary>The game's screen in its units: 1.0 wide, 416/512 high.</summary>
        public const float ScreenHeight = 416f / 512f;
        /// <summary>The ring's start: the screen's middle (the game's <c>pos</c> is 0).</summary>
        public static readonly Vector2 Middle = new Vector2(0.5f, ScreenHeight / 2);

        /// <summary>
        /// Line <paramref name="k"/>'s start and end as the game's make writes them (<c>opus_encount5_make</c>): the
        /// bottom edge from the left, the right edge upwards, the top edge from the right, the left edge downwards
        /// (1/512 apart), each from the screen's middle: the bottom edge's last end, the right edge's last end and
        /// the top edge's first end sit 1/512 short of their corner (the game counts 512 and 416 steps). The left
        /// edge writes its ends one record on: its first record keeps what was there (0 at the first make), its
        /// second has (0, 415/512) and its last (0, 1/512).
        /// </summary>
        public static void Ring(int k, out Vector2 start, out Vector2 end)
        {
            start = Middle;
            const float step = 1f / 512f;
            end = k switch
            {
                < 512 => new Vector2(k * step, 0),
                < 928 => new Vector2(1, (k - 512) * step),
                < 1440 => new Vector2((1439 - k) * step, ScreenHeight),
                1440 => Vector2.zero,
                _ => new Vector2(0, (1856 - k) * step),
            };
        }

        /// <summary>
        /// The first update's strength of the effect, 0..1: the brightness the game's lines have reached (their
        /// depths and fade bytes), so a pass fades in as the game's does and not in a frame.
        /// </summary>
        public float Strength()
        {
            if (!Drawn) return 0;
            float best = 0;
            for (int k = 0; k < Lines; k += 16) best = Mathf.Max(best, Mathf.Clamp(FadeByte[k], 0f, 128f) / 128f * Mathf.Max(Near, Far));
            return Mathf.Clamp01(best);
        }
    }
}
