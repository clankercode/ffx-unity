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

        /// <summary>Lane B275: draw <paramref name="d"/>'s shown vertices whose UV is outside <see cref="EffectDrawView.UvSet"/>.</summary>
        internal static int UnusedUvs(EffectDrawView.Frame c, EffectDrawView.Draw d, int visible)
        {
            int n = 0, end = Math.Min(d.First + visible, c.VertexCount);
            for (int k = d.First; k < end; k++) if (!EffectDrawView.UvSet(c.Uvs[k])) n++;
            return n;
        }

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
            int big = 0, loose = 0, looseVerts = 0, bigLoose = 0;
            Matrix4x4 vp = camera.projectionMatrix * camera.worldToCameraMatrix;
            for (int i = 0; i < c.Draws.Count; i++)
            {
                var d = c.Draws[i];
                int visible = d.VisibleVertices;
                if (visible == 0 || d.Pass > EffectDrawView.PassAfterPost) continue;
                var look = EffectDrawView.LookOf(d, c.Blends);
                // lane B275: an untextured draw's UVs are never read, and the game leaves them unwritten (leftover
                // floats); B248's UV rule dropped every primitive touching one until B261 kept it for textured draws
                int unused = look.Textured ? 0 : UnusedUvs(c, d, visible);
                if (unused > 0) { loose++; looseVerts += unused; }
                float area = EffectDrawView.ViewShare(c, d, vp);
                if (area < .25f) continue;
                big++;
                string tex = d.Texture ?? ""; tex = tex.Substring(tex.LastIndexOf('/') + 1);
                _text.Append(FormattableString.Invariant($"\n  big draw {i} pass {d.Pass} id {fx.Draw.IdOf(i) ?? "-"} tech {d.Technique} flags {d.Flags:x} {visible} v covers {area:F2} blend {look.Src}/{look.Dst} texture {tex}"));
                // (whether a big sheet holds unused UVs moves frame to frame too: it goes in the count, not the state)
                if (unused > 0) bigLoose++;
            }
            string state = _text.ToString();
            if (state == _last && now - _at < 1) return;
            _last = state; _at = now;
            // lane B275: the count (not in the state compared above: it moves every frame)
            string unusedUvs = loose > 0 ? FormattableString.Invariant($", {loose} untextured draw(s) with {looseVerts} unused UV(s), {bigLoose} of them big") : "";
            Debug.Log($"ffx underwater-probe: update {s.Update} map {s.World.Map} level {s.World.Level} event {s.World.Event} battle {s.World.Battle} control {s.World.PlayerControl}, {c.Draws.Count} draw(s), {big} big{unusedUvs}: {state}");
        }
    }
}
