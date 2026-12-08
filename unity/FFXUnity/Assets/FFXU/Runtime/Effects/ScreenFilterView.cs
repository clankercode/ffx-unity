// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/ScreenFilterView.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: RenderGraph pass data.
using System;
using UnityEngine;
using FFXU.Api;

namespace FFXU.Runtime.Effects
{
public sealed class ScreenFilterView
{
    internal readonly (Color Colour, bool Subtract)[] Shown = new (Color, bool)[5];
    internal bool Visible { get; private set; }
    /// <summary>The fade slot (<c>Sg_FadeIn</c>/<c>Sg_FadeOut</c>, slot 4).</summary>
    internal const int FadeSlot = 4;
    /// <summary>
    /// FFXU (lane B141): while set, the fade slot draws opaque black (unless it holds a coloured fade or flash). The
    /// foliage keeps a room the game entered under its black covered until its plants are ready: the game's fade-in
    /// may have started (one update in flight, or the frames StateView3D kept the last room up) or even ended.
    /// </summary>
    internal static bool HoldBlack;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetOnReload() => HoldBlack = false;

    /// <summary>The colour the pass draws for slot <paramref name="slot"/> (<see cref="HoldBlack"/> applied).</summary>
    internal static Color Drawn(int slot, Color colour, bool subtract = false) =>
        HoldBlack && slot == FadeSlot && !subtract && (colour.a <= 0 || colour.r == 0 && colour.g == 0 && colour.b == 0)
            ? new Color(0, 0, 0, 1) : colour;
    /// <summary>
    /// The alpha <c>Sg_DrawFilter</c> draws a slot with, from the slot as the snapshot holds it
    /// (read after the update, so after the draw's own step of the frame counter): <c>n</c> the
    /// frames left, <c>total</c> the frames in all, the integer quotients as the game takes them.
    /// Mode 2 (from black): <c>1 - (127 - n' 127 / total) / 127</c> with <c>n'</c> the count after
    /// the step (the snapshot's). Mode 3 (to black): <c>1 - (n' 127 / total) / 127</c>; at
    /// <c>n' = 0</c> the game writes 1 back and draws 1.0, so a held fade (the snapshot's 1) is
    /// fully black. Mode 4 (from white): <c>(n 255 / total) / 127</c> with <c>n</c> the count before
    /// its step (the snapshot's + 1), up to 2, clamped to 1 by the target. Mode 5 (to white):
    /// <c>(255 - n' 255 / total) / 127</c>, 255 when held. Mode 6 (a flash): <c>(n 127 / total) /
    /// 127</c>, <c>n</c> before its step. Modes 7 and 8 (the filters): <c>level / 127</c>, 8 subtracted
    /// (the task's flag 0x10). Others: not drawn (-1). A total of 0 counts as a quotient of 0.
    /// </summary>
    public static float Alpha(int mode, int frames, int total)
    {
        int Div(int x) => total == 0 ? 0 : x / total;
        float a = mode switch
        {
            2 => 1f - (127 - Div(frames * 127)) / 127f,
            3 => frames <= 1 ? 1f : 1f - Div(frames * 127) / 127f,
            4 => Div((frames + 1) * 255) / 127f,
            5 => (frames <= 1 ? 255 : 255 - Div(frames * 255)) / 127f,
            6 => Div((frames + 1) * 127) / 127f,
            7 or 8 => total / 127f,
            _ => -1f,
        };
        return a < 0 ? -1f : Mathf.Clamp01(a);
    }

    internal void Tick(Snapshot snapshot)
    {
        Visible = false;
        Array.Clear(Shown, 0, Shown.Length);
        foreach (var f in snapshot.Effects.Filters)
        {
            if (!f.Active || f.Slot >= Shown.Length) continue;
            float a = Alpha(f.Mode, f.Frames, f.Level);
            if (a <= 0) continue;
            var c = f.Mode is 2 or 3 ? Color.black : new Color(f.Color[0]/256f,f.Color[1]/256f,f.Color[2]/256f);
            c.a = a;
            Shown[f.Slot] = (c, f.Mode == 8);
            Visible = true;
        }
    }
}
}
