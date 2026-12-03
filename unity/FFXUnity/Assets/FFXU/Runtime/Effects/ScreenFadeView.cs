// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/ScreenFadeView.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: event-to-pass state.
using UnityEngine;

namespace FFXU.Runtime.Effects
{
    internal sealed class ScreenFadeView
    {
        internal Color Colour { get; private set; }
        internal int Blend { get; private set; }
        internal bool Visible => Colour.a > 0;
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
        }
    }
}
