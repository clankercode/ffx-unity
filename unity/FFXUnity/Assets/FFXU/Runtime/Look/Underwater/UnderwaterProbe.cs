using System;
using System.Text;
using FFXU.Runtime.Effects;
using UnityEngine;

namespace FFXU.Runtime.Looks.Underwater
{
    /// <summary>
    /// Lane R8, dev builds: <c>--underwater-probe</c> logs, about once a second and whenever it changes, what the game
    /// lays over the screen this frame: the fade, the distortion grid (the field's <c>yiScreff</c>, with its tint), the
    /// filter slots, and every effect draw that covers more than a quarter of the view. It reads the captured frame, so
    /// it says what the overlay is rather than guessing from a picture. Passive: it presses nothing.
    /// </summary>
    internal sealed class UnderwaterProbe : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!BuildFlavor.IsDev || GameHost.Instance == null) return;
            // --underwater-skip=ID,ID: leave those effects' classic draws out (an experiment: which draws are the overlay)
            if (GameSettings.Arg("underwater-skip") is { Length: > 0 } skip)
                foreach (var id in skip.Split(','))
                    if (id.Length > 0) Effects.Remaster.EffectReplacements.Register(id.Trim(), new Nothing());
            if (GameSettings.Flag("underwater-probe")) GameHost.Instance.gameObject.AddComponent<UnderwaterProbe>();
        }

        private sealed class Nothing : Effects.Remaster.EffectReplacement { }

        private string _last = "";
        private double _at;
        private readonly StringBuilder _text = new StringBuilder(1024);

        private void LateUpdate()
        {
            var fx = EffectsRuntime.Instance;
            var host = GameHost.Instance;
            var s = host?.View?.Current;
            var camera = StateView3D.ClassicCamera;
            if (fx == null || s == null || camera == null) return;
            double now = Time.realtimeSinceStartupAsDouble;
            _text.Clear();
            var c = fx.Draw.Capture;
            var sense = UnderwaterRuntime.Instance?.Sense;
            _text.Append(FormattableString.Invariant($"water bits {sense?.Water ?? -1} ({sense?.Why ?? "-"}), fade {fx.Fade.Visible}"));
            if (fx.Fade.Visible) _text.Append(FormattableString.Invariant($" {fx.Fade.Colour} blend {fx.Fade.Blend}"));
            _text.Append(FormattableString.Invariant($", distortion {fx.Distortion.Visible} flags {c.DistortionFlags:x} blur {c.Blur:F2}"));
            if (fx.Distortion.Visible && c.DistortionVertices > 0)
            {
                Color sum = default; float u0 = 1, u1 = 0;
                for (int i = 0; i < c.DistortionVertices; i++) { sum += c.DistortionColours[i]; u0 = Mathf.Min(u0, c.DistortionUvs[i].x); u1 = Mathf.Max(u1, c.DistortionUvs[i].x); }
                sum /= c.DistortionVertices;
                _text.Append(FormattableString.Invariant($" tint ({sum.r:F2},{sum.g:F2},{sum.b:F2},{sum.a:F2}) u {u0:F3}..{u1:F3}"));
            }
            _text.Append(FormattableString.Invariant($", filter {fx.Filter.Visible}"));
            foreach (var (colour, subtract) in fx.Filter.Shown)
                if (colour.a > 0) _text.Append(FormattableString.Invariant($" [{colour.r:F2},{colour.g:F2},{colour.b:F2},{colour.a:F2}{(subtract ? " sub" : "")}]"));
            int big = 0;
            for (int i = 0; i < c.Draws.Count; i++)
            {
                var d = c.Draws[i];
                if (d.Vertices == 0 || d.Pass > EffectDrawView.PassAfterPost) continue;
                float x0 = 1e9f, y0 = 1e9f, x1 = -1e9f, y1 = -1e9f; int front = 0;
                for (int k = d.First; k < d.First + d.Vertices; k++)
                {
                    var v = camera.WorldToViewportPoint(c.Positions[k]);
                    if (!(v.z > 0)) continue;
                    front++; x0 = Mathf.Min(x0, v.x); x1 = Mathf.Max(x1, v.x); y0 = Mathf.Min(y0, v.y); y1 = Mathf.Max(y1, v.y);
                }
                float area = front == 0 ? 0 : Mathf.Max(0, Mathf.Min(x1, 1) - Mathf.Max(x0, 0)) * Mathf.Max(0, Mathf.Min(y1, 1) - Mathf.Max(y0, 0));
                if (area < .25f) continue;
                big++;
                string tex = d.Texture ?? ""; tex = tex.Substring(tex.LastIndexOf('/') + 1);
                var look = EffectDrawView.LookOf(d, c.Blends);
                _text.Append(FormattableString.Invariant($"\n  big draw {i} pass {d.Pass} id {fx.Draw.IdOf(i) ?? "-"} tech {d.Technique} flags {d.Flags:x} {d.Vertices} v covers {area:F2} blend {look.Src}/{look.Dst} texture {tex}"));
            }
            string state = _text.ToString();
            if (state == _last && now - _at < 1) return;
            _last = state; _at = now;
            Debug.Log($"ffx underwater-probe: update {s.Update} map {s.World.Map} level {s.World.Level} event {s.World.Event} battle {s.World.Battle} control {s.World.PlayerControl}, {c.Draws.Count} draw(s), {big} big: {state}");
        }
    }
}
