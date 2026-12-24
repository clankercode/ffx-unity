// FFXU (lane B600, mp-figures; lane mp-figures-polish): the figures' name tags are UI and lie over the picture, so
// whatever covers the picture does not cover them: the black a Remastered room is held under until its plants are ready
// (FoliageRuntime decides that at 160, after the figures placed their tags), the game's own fades, the effects' screen
// fade, and the glass of a menu that has just closed and still eases out. The tags are seen as far as the picture is.
#nullable enable
using FFXU.Api;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Looks.Foliage;
using FFXU.Runtime.UI;
using UnityEngine;

namespace FFXU.Runtime.Field
{
    [DefaultExecutionOrder(165)] // after EffectsRuntime (150) and FoliageRuntime (160), before the panels are updated
    internal sealed class RemoteFigureTagCover : MonoBehaviour
    {
        /// <summary>The menu backdrop last open: its glass eases out after the menu closed.</summary>
        private PcMenuBackdrop? _menu;

        private void LateUpdate()
        {
            if (RemoteFigureStage.Instance is { } stage) stage.CoverTags(Now(ref _menu));
        }

        /// <summary>How much of this frame's picture is covered, for whatever UI stands in the field. Read at 165 or later.
        /// <paramref name="menu"/>: the caller's own memory of the menu backdrop last open.</summary>
        internal static float Now(ref PcMenuBackdrop? menu)
        {
            var view = GameHost.Instance?.View;
            float fade = view != null ? Fade(view.Previous, view.Current, view.Alpha, view.Cut) : 0f;
            float effects = EffectsRuntime.Instance is { } fx
                ? FoliageRuntime.ScreenFadeCoverAlpha(fx.Fade.OverlayBlackAlpha, fx.Fade.Visible, fx.Fade.Blend, fx.Fade.Colour.a) : 0f;
            return Cover(ScreenFilterView.HoldBlack, fade, effects, Menu(ref menu, PcMenuBackdrop.Current, Time.unscaledDeltaTime));
        }

        /// <summary>How much of the picture is covered, 0 to 1.</summary>
        internal static float Cover(bool heldBlack, float fade, float effects, float menu) =>
            heldBlack ? 1f : Mathf.Clamp01(Mathf.Max(fade, Mathf.Max(effects, menu)));

        /// <summary>The game's fade as this frame draws it: between two game updates as <see cref="ScreenFilterView"/> blends it.</summary>
        internal static float Fade(Snapshot? previous, Snapshot? current, float alpha, bool cut)
        {
            float now = FoliageRuntime.FadeFilterAlpha(current);
            return cut || previous == null ? now : Mathf.Lerp(FoliageRuntime.FadeFilterAlpha(previous), now, alpha);
        }

        /// <summary>
        /// The share of a menu's glass that is drawn this frame. The backdrop moves its fade on just before the frame is
        /// drawn, after this, so the step is made here too. <paramref name="last"/> keeps the one that closed until it is gone.
        /// </summary>
        internal static float Menu(ref PcMenuBackdrop? last, PcMenuBackdrop? open, float dt)
        {
            if (open != null) last = open;
            if (last == null) return 0f;
            float fade = PcMenuBackdrop.Step(last.GlassFade, last.GlassTarget, dt);
            if (open == null && fade <= 0f) last = null;
            return PcMenuBackdrop.Ease(fade);
        }
    }
}
