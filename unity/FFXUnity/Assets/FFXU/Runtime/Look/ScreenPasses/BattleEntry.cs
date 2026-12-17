#nullable enable
using System;
using System.Buffers.Binary;
using UnityEngine;

namespace FFXU.Runtime.Looks.ScreenPasses
{
    /// <summary>
    /// The story battles' entry effect (the "swirl": lane B512) as the game drew it in one update, read from
    /// native <c>entry.rs</c>'s "BENL" encoding (<c>ffxu_battle_entry</c>). <c>opu_encount</c>'s op 12 makes the
    /// lines once (a ring of <see cref="Lines"/> round the screen, each from the screen's middle to a point on its
    /// border) and op 13 draws them every update: each line's two vertices are its start moved towards its end by
    /// <see cref="Head"/> (the head; its step is 0 in the game, so it stays at the start), and its end moved back
    /// towards its start by <see cref="Fade"/> (the fade, growing by its step each update until the fade byte
    /// has run out, then from 0 again). The fade byte is each line's brightness (0..128), in sixteen steps up from
    /// the fade's start and sixteen down from 0.3; <see cref="Near"/> and <see cref="Far"/> (the depths the game
    /// hands its radial line effect) scale it at the inner and the outer vertex.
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
        /// <summary>The magic and eighteen words.</summary>
        public const int HeadBytes = 4 + 18 * 4;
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
        /// <summary>The lines' colour: the game's signed bytes (0x80 is its 1.0).</summary>
        public int ColourR, ColourG, ColourB;
        /// <summary>The radial line effect's colour (r, r, g over 255, a over 128).</summary>
        public Color Radial;
        /// <summary>The radial line effect's depths: the lines' brightness scale at the outer and the inner vertex.</summary>
        public float Far, Near;
        /// <summary>The lines' centre (the unit's place) in the game's screen units.</summary>
        public Vector2 Centre;

        public readonly float[] Sx = new float[Lines], Sy = new float[Lines], Ex = new float[Lines], Ey = new float[Lines];
        public readonly float[] Head = new float[Lines], HeadStep = new float[Lines], Fade = new float[Lines], FadeStep = new float[Lines];
        /// <summary>Each line's brightness as the game keeps it (0..128).</summary>
        public readonly float[] FadeByte = new float[Lines];

        public bool Drawn => Draws > 0;

        /// <summary>The lines' colour at its full brightness (the game's 0x80 is 1.0).</summary>
        public Color32 Colour => new Color32((byte)ColourR, (byte)ColourG, (byte)ColourB, 128);

        /// <summary>
        /// Reads an encoding. False (and cleared) when it is not one: too short for the head, another magic, a
        /// length between the head and the whole, or not a number in it.
        /// </summary>
        /// <summary>The game's screen in its units: 1.0 wide, 416/512 high.</summary>
        public const float ScreenHeight = 416f / 512f;
        public static readonly Vector2 Middle = new Vector2(0.5f, ScreenHeight / 2);

        public bool Decode(ReadOnlySpan<byte> b) => false;

        public void Clear() { }

        public Vector2 Inner(int k) => Vector2.zero;

        public Vector2 Outer(int k) => Vector2.zero;

        public Vector2 Alpha(int k) => Vector2.zero;

        public static Vector2 Window(float x, float y, float width, float height, bool stretch) => Vector2.zero;

        public static void Ring(int k, out Vector2 start, out Vector2 end) { start = Vector2.zero; end = Vector2.zero; }

        public float Strength() => 0;
    }
}
