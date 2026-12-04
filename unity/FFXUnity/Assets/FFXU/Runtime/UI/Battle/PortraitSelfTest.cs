#nullable enable
using System;
using System.Collections;
using System.IO;
using FFXU.Api;
using UnityEngine;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B28's avatar check: <c>--selftest-portraits --devsave=7 --battle=F,G,N --portrait-shots=DIR</c> starts that
    /// battle, waits for the command window and for every avatar, then saves each battler's avatar as the bar shows it
    /// (its slot, cut to the disc, at the large size) as <c>DIR/F-G-N-INDEX-NAME.png</c> (a relative DIR is under the data folder), the whole avatar texture, and
    /// a picture of the screen. It logs each avatar's framing (<see cref="BattlePortraits.Describe"/>) and how much of
    /// its disc the model fills. No command is given: the battle is left as it starts. Fails within 5 s once the battle
    /// stops progressing towards its first command window, and when any shown battler has no picture.
    /// </summary>
    internal sealed class PortraitSelfTest : MonoBehaviour
    {
        private int _phase, _frame;
        private double _started, _entered, _readySince = -1, _progressAt;
        private uint _lastUpdate;
        private string _dir = "", _label = "";
        private bool _finish;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-portraits")) return;
            new GameObject("Portrait check").AddComponent<PortraitSelfTest>();
        }

        private void Awake()
        {
            // a relative folder is under the data folder (where a box run's files are fetched from)
            string dir = GameSettings.Arg("portrait-shots") ?? "portraits";
            _dir = Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir);
            Directory.CreateDirectory(_dir);
            _label = (GameSettings.Arg("battle") ?? "3,0,0").Replace(',', '-');
            _started = Time.realtimeSinceStartupAsDouble;
        }

        private void LateUpdate()
        {
            if (_finish || Ui.Instance is not { } ui || GameHost.Instance is not { } host) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > GameSettings.Int("selftest-timeout", 150)) { Finish(false, $"timed out in phase {_phase}"); return; }
            if (host.Game == null || host.View.Current is not { } s || BattleHudView.Current is not { } hud) return;
            _frame++;
            // the game must move on while the check waits for it (a stuck battle fails in 5 s, not at the timeout)
            if (s.Update != _lastUpdate) { _lastUpdate = s.Update; _progressAt = now; }
            else if (_progressAt > 0 && now - _progressAt > 5) { Finish(false, $"the game stopped at update {s.Update} in phase {_phase}"); return; }
            var data = BattleData.Shared;
            switch (_phase)
            {
                case 0 when FieldReady(s, now) && _frame > 30:
                    string[] parts = (GameSettings.Arg("battle") ?? "3,0,0").Split(',');
                    if (parts.Length != 3 || !int.TryParse(parts[0], out int field) || !int.TryParse(parts[1], out int group) || !int.TryParse(parts[2], out int formation))
                    { Finish(false, "use --battle=FIELD,GROUP,FORMATION"); break; }
                    if (!host.Game.RequestBattle(field, group, formation)) { Finish(false, "cannot queue the battle: " + host.Game.LastError); break; }
                    _phase = 1; _entered = now; break;
                // the first command window, the bar settled, every avatar drawn (or 20 s for the slow ones)
                case 1 when s.World.Battle && WorldReady(s) && ui.Battle.Commands.Cursor >= 0 && hud.Bar.Rows > 0 && hud.Bar.Animating == 0
                    && now - _entered > 2.5 && (hud.Portraits.Pending == 0 || now - _entered > 20):
                    _phase = 2; _entered = now;
                    StartCoroutine(Save(s, hud, data));
                    break;
            }
        }

        private IEnumerator Save(Snapshot s, BattleHudView hud, BattleData data)
        {
            // a picture is read at the end of a frame, once the avatars of that frame are drawn
            yield return new WaitForEndOfFrame();
            var portraits = hud.Portraits;
            if (portraits.Texture == null) { Finish(false, "no avatar texture"); yield break; }
            ScreenCapture.CaptureScreenshot(Path.Combine(_dir, _label + "-screen.png"));
            portraits.Save(Path.Combine(_dir, _label + "-texture.png"));
            Debug.Log($"ffx portraits: {portraits.Describe()}");
            var v = data.View;
            var text = data.Text;
            int saved = 0, missing = 0;
            var line = new System.Text.StringBuilder();
            for (int i = 0; i < v.BattlerCount; i++)
            {
                var b = v.Battlers[i];
                if (!b.Shown || b.Dead) continue;
                string name = text != null ? data.Name(s, text, b.Index) : b.Index.ToString();
                int cell = portraits.CellOf(b.Index);
                if (cell < 0 || !portraits.Ready(cell)) { missing++; line.Append($"; {name} ({b.Index}): no picture"); continue; }
                var slug = new System.Text.StringBuilder();
                foreach (char c in name) if (char.IsLetterOrDigit(c)) slug.Append(char.ToLowerInvariant(c));
                float fill = SaveCell(portraits, cell, Path.Combine(_dir, $"{_label}-{b.Index:00}-{slug}.png"));
                saved++;
                line.Append($"; {name} ({b.Index}, {(b.Monster ? "fiend" : "party")}): {portraits.Size(cell)} px, model fills {fill:P0} of the disc; {BattlePortraits.Where(s, b)}");
            }
            Debug.Log($"ffx portraits: battle {_label}: {saved} saved{line}");
            if (saved == 0) { Finish(false, "no avatar was saved"); yield break; }
            Finish(missing == 0, $"battle {_label}: {saved} avatar(s) saved, {missing} without a picture, in {_dir}");
        }

        /// <summary>
        /// Saves one slot as the bar draws it: the picture inside the disc, the rest transparent. Returns the share of
        /// the disc's pixels that differ from the slot's backdrop (how much of it the model fills).
        /// </summary>
        private static float SaveCell(BattlePortraits portraits, int cell, string path)
        {
            var uv = portraits.Uv(cell);
            int w = portraits.Width, h = portraits.Height, size = portraits.Size(cell);
            int x0 = Mathf.RoundToInt(uv.x * w), y0 = Mathf.RoundToInt(uv.y * h);
            var active = RenderTexture.active;
            RenderTexture.active = portraits.Texture;
            var copy = new Texture2D(size, size, TextureFormat.RGBAFloat, false, true);
            copy.ReadPixels(new Rect(x0, y0, size, size), 0, 0);
            RenderTexture.active = active;
            var pixels = copy.GetPixels();
            var back = portraits.Backdrop(cell);
            int inside = 0, filled = 0;
            float r = size * .5f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int k = y * size + x;
                    float dx = x + .5f - r, dy = y + .5f - r;
                    if (dx * dx + dy * dy > r * r) { pixels[k] = Color.clear; continue; }
                    inside++;
                    var p = pixels[k];
                    if (Mathf.Abs(p.r - back.r) + Mathf.Abs(p.g - back.g) + Mathf.Abs(p.b - back.b) > .04f) filled++;
                    pixels[k] = p.gamma; pixels[k].a = 1;
                }
            copy.SetPixels(pixels);
            File.WriteAllBytes(path, copy.EncodeToPNG());
            Destroy(copy);
            return inside == 0 ? 0 : filled / (float)inside;
        }

        private bool FieldReady(Snapshot s, double now)
        {
            bool ready = s.World.PlayerControl && !s.World.Battle && WorldReady(s);
            if (!ready) { _readySince = -1; return false; }
            if (_readySince < 0) _readySince = now;
            return now - _readySince > 1.4;
        }

        private static bool WorldReady(Snapshot s) => StateView3D.Instance is { } world && world.MapLevel == s.World.Level && world.Posed.Models > 0;

        private void Finish(bool pass, string why)
        {
            _finish = true;
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            Application.Quit(pass ? 0 : 1);
        }
    }
}
