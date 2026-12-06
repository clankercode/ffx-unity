#nullable enable
using System;
using System.Collections;
using System.IO;
using FFXU.Api;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B28's avatar check: <c>--selftest-portraits --devsave=7 --battle=F,G,N --portrait-shots=DIR</c> starts that
    /// battle, waits for the command window and for every avatar, then saves each battler's avatar as the bar shows it
    /// (its slot, cut to the disc, at the large size) as <c>DIR/F-G-N-INDEX-NAME.png</c> (a relative DIR is under the data folder), the whole avatar texture, and
    /// a picture of the screen. It logs each avatar's framing (<see cref="BattlePortraits.Describe"/>) and how much of
    /// its disc the model fills. No command is given: the battle is left as it starts. Fails within 5 s once the battle
    /// stops progressing towards its first command window, and when any shown battler has no picture.
    /// <c>--portrait-large</c> draws every slot at the large size (the bar shows them so).
    /// <c>--battle=here</c> takes the battle the save starts in (a <c>--loadpack</c> save made just before one).
    /// <c>--portrait-summon[=N]</c> (with <c>--party=HEX</c> putting Yuna in the battle) first has her summon her first
    /// aeon (or the list's Nth, from 0), as the pose check does, and saves the pictures once the aeon's command window is open.
    /// <c>--portrait-clip=DIR</c> keeps every drawn frame (capped at 60 fps) from the battle's start to 2 s after the
    /// pictures as JPEGs, with each frame's update and real time in <c>DIR/frames.csv</c> (encode with
    /// <c>ffmpeg -framerate 60</c>; flip the rows when its first line says they are read bottom first).
    /// </summary>
    internal sealed class PortraitSelfTest : MonoBehaviour
    {
        private int _phase, _frame;
        private double _started, _entered, _readySince = -1, _progressAt;
        private uint _lastUpdate;
        private string _dir = "", _label = "";
        private bool _finish, _summon;
        private int _aeon;
        private const int Confirm = 0x1c, Up = 0xc8, Down = 0xd0;
        private string _menuSeen = "";
        private double _nextTap;
        private uint _tapAt;
        private const int ClipFrames = 1500;
        private string? _clipDir;
        private System.IO.StreamWriter? _csv;
        private int _clipFrame, _clipPending, _clipTail = -1;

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
            _summon = GameSettings.Flag("portrait-summon") || GameSettings.Arg("portrait-summon") != null;
            _aeon = int.TryParse(GameSettings.Arg("portrait-summon"), out int aeon) ? Math.Max(0, aeon) : 0;
            _started = Time.realtimeSinceStartupAsDouble;
            BattlePortraits.ToneLog = Debug.Log;
            BattlePortraits.AllLarge = GameSettings.Flag("portrait-large");
            if (GameSettings.Arg("portrait-clip") is { } clip)
            {
                _clipDir = Path.IsPathRooted(clip) ? clip : Path.Combine(Paths.Data, clip);
                Directory.CreateDirectory(_clipDir);
                _csv = new StreamWriter(Path.Combine(_clipDir, "frames.csv")) { AutoFlush = true };
                _csv.WriteLine($"# rows from the top: {!SystemInfo.graphicsUVStartsAtTop}; {SystemInfo.graphicsDeviceType}");
                _csv.WriteLine("frame,update,real_time_s");
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
                StartCoroutine(Clip());
            }
        }

        /// <summary>
        /// <c>--portrait-clip</c>: from the battle's request on, every drawn frame read back without waiting for the GPU
        /// and written on a worker thread, so the capture does not slow what it captures.
        /// </summary>
        private IEnumerator Clip()
        {
            var end = new WaitForEndOfFrame();
            while (_clipFrame < ClipFrames && _clipTail != 0)
            {
                yield return end;
                // the settings may set their own frame cap once the game is up: the clip's pace wins
                if (Application.targetFrameRate != 60) { QualitySettings.vSyncCount = 0; Application.targetFrameRate = 60; }
                if (_phase < 1 || GameHost.Instance?.View.Current is not { } s) continue;
                if (_clipTail > 0) _clipTail--;
                if (_clipPending > 24) { _csv!.WriteLine($"skipped,{s.Update},{Time.realtimeSinceStartupAsDouble:F4}"); continue; }
                var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
                ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
                string file = Path.Combine(_clipDir!, $"{_clipFrame:0000}.jpg");
                _csv!.WriteLine($"{_clipFrame},{s.Update},{Time.realtimeSinceStartupAsDouble:F4}");
                _clipFrame++;
                System.Threading.Interlocked.Increment(ref _clipPending);
                int w = rt.width, h = rt.height;
                AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, request =>
                {
                    RenderTexture.ReleaseTemporary(rt);
                    if (request.hasError) { System.Threading.Interlocked.Decrement(ref _clipPending); return; }
                    var data = new NativeArray<byte>(request.GetData<byte>(), Allocator.Persistent);
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        try
                        {
                            var jpg = ImageConversion.EncodeNativeArrayToJPG(data, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB, (uint)w, (uint)h, 0, 88);
                            File.WriteAllBytes(file, jpg.ToArray());
                            jpg.Dispose();
                        }
                        finally { data.Dispose(); System.Threading.Interlocked.Decrement(ref _clipPending); }
                    });
                });
            }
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
                // a save that starts in a battle (the owner's save before Klikk): that battle, as it is
                case 0 when s.World.Battle && GameSettings.Arg("battle") == "here" && _frame > 30:
                    _phase = 1; _entered = now; break;
                case 0 when FieldReady(s, now) && _frame > 30 && GameSettings.Arg("battle") != "here":
                    string[] parts = (GameSettings.Arg("battle") ?? "3,0,0").Split(',');
                    if (parts.Length != 3 || !int.TryParse(parts[0], out int field) || !int.TryParse(parts[1], out int group) || !int.TryParse(parts[2], out int formation))
                    { Finish(false, "use --battle=FIELD,GROUP,FORMATION"); break; }
                    if (GameSettings.Arg("party") is { Length: 16 } party)
                    {
                        var bytes = new byte[8];
                        for (int i = 0; i < 8; i++) bytes[i] = Convert.ToByte(party.Substring(2 * i, 2), 16);
                        if (!host.Game.SetBattleParty(bytes)) { Finish(false, "--party not written"); break; }
                    }
                    if (!host.Game.RequestBattle(field, group, formation)) { Finish(false, "cannot queue the battle: " + host.Game.LastError); break; }
                    _phase = 1; _entered = now; break;
                // the first command window, the bar settled, every avatar drawn (or 20 s for the slow ones)
                case 1 when s.World.Battle && WorldReady(s) && ui.Battle.Commands.Cursor >= 0 && hud.Bar.Rows > 0 && hud.Bar.Animating == 0
                    && now - _entered > 2.5 && (hud.Portraits.Pending == 0 && hud.Portraits.Toning == 0 || now - _entered > 20)
                    && (!_summon || Aeon(s, data) is int aeon && aeon >= 0 && hud.Portraits.Ready(hud.Portraits.CellOf(aeon))):
                    _phase = 2; _entered = now;
                    StartCoroutine(Save(s, hud, data));
                    break;
                // --portrait-summon: the Summon row, then the first aeon; one press at a time, a row confirmed once
                // the cursor has been seen on it twice (as the pose check)
                case 1 when _summon && s.World.Battle && Aeon(s, data) < 0 && now >= _nextTap && unchecked(s.Update - _tapAt) >= 10:
                    var m = s.Menus;
                    int press = 0;
                    if (m.BattleTarget.Open) press = Confirm;
                    else if (m.BattleWindow != 0 && m.BattleIds.Length >= 2 && data.View.ActingActor == BattleView.NoActor)
                    {
                        int row = m.BattleDepth == 0 ? Math.Max(0, Row(m, data, "Summon")) : Math.Min(_aeon, m.BattleIds.Length / 2 - 1);
                        press = m.BattleCursor == row ? Confirm : m.BattleCursor < row ? Down : Up;
                    }
                    if (press == 0) break;
                    string seen = $"{m.BattleCharacter}/{m.BattleDepth}/{m.BattleCursor}/{m.BattleTarget.Open}";
                    bool settled = seen == _menuSeen;
                    _menuSeen = seen;
                    _nextTap = now + 0.7;
                    if (press == Confirm && !settled) break;
                    host.TapUpdates(press, 1);
                    _tapAt = s.Update;
                    break;
            }
        }

        /// <summary>The aeon's battler index once it stands in the battle (shown), else -1.</summary>
        private static int Aeon(Snapshot s, BattleData data)
        {
            foreach (var a in s.Actors)
            {
                if (a.Kind != 3) continue;
                for (int i = 0; i < data.View.BattlerCount; i++)
                    if (data.View.Battlers[i].Slot == a.Slot && GameStateView.Drawn(a)) return data.View.Battlers[i].Index;
            }
            return -1;
        }

        private static int Row(Menus m, BattleData data, string name)
        {
            if (data.Text is not { } text) return -1;
            for (int i = 0; 2 * i + 1 < m.BattleIds.Length; i++)
                if (string.Equals(text.Kernel(m.BattleIds[2 * i] | m.BattleIds[2 * i + 1] << 8), name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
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
                if (b.Dead || b.Slot < 0 || (!b.Shown && !b.InOrder && portraits.CellOf(b.Index) < 0)) continue;
                string name = text != null ? data.Name(s, text, b.Index) : b.Index.ToString();
                int cell = portraits.CellOf(b.Index);
                if (cell < 0 || !portraits.Ready(cell)) { missing++; line.Append($"; {name} ({b.Index}): no picture"); continue; }
                var slug = new System.Text.StringBuilder();
                foreach (char c in name) if (char.IsLetterOrDigit(c)) slug.Append(char.ToLowerInvariant(c));
                var fill = SaveCell(portraits, cell, Path.Combine(_dir, $"{_label}-{b.Index:00}-{slug}.png"));
                saved++;
                line.Append($"; {name} ({b.Index}, {(b.Monster ? "fiend" : "party")}): {portraits.Size(cell)} px, model fills {fill.Share:P0} of the disc ({fill}); {BattlePortraits.Where(s, b)}");
            }
            Debug.Log($"ffx portraits: battle {_label}: {saved} saved{line}");
            if (saved == 0) { Finish(false, "no avatar was saved"); yield break; }
            Finish(missing == 0, $"battle {_label}: {saved} avatar(s) saved, {missing} without a picture, in {_dir}");
        }

        /// <summary>
        /// How a picture fills its disc: the share of the disc's pixels that differ from the backdrop, that share in each
        /// quarter (top left, top right, bottom left, bottom right, as seen), where the filled pixels' middle is (from the
        /// disc's centre, in radii, x right and y up) and how far they reach (the box they span, in diameters).
        /// </summary>
        internal struct Fill
        {
            public float Share, TopLeft, TopRight, BottomLeft, BottomRight, X, Y, Width, Height;
            public override string ToString() =>
                FormattableString.Invariant($"quarters TL {TopLeft:P0} TR {TopRight:P0} BL {BottomLeft:P0} BR {BottomRight:P0}, middle {X:+0.00;-0.00} {Y:+0.00;-0.00}, spans {Width:F2}x{Height:F2}");
        }

        /// <summary>
        /// The disc's fill from a slot's pixels (row 0 at the bottom, <paramref name="size"/> square): a pixel is the
        /// model where it differs from <paramref name="back"/> by more than a small step.
        /// </summary>
        internal static Fill Measure(Color[] pixels, int size, Color back)
        {
            var f = new Fill();
            int inside = 0, filled = 0, minX = size, maxX = -1, minY = size, maxY = -1;
            var quarter = new int[4];
            var quarterFilled = new int[4];
            double sx = 0, sy = 0;
            float r = size * .5f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = x + .5f - r, dy = y + .5f - r;
                    if (dx * dx + dy * dy > r * r) continue;
                    // quarters as seen: row 0 is the bottom
                    int q = (dy >= 0 ? 0 : 2) + (dx >= 0 ? 1 : 0);
                    inside++; quarter[q]++;
                    var p = pixels[y * size + x];
                    if (Mathf.Abs(p.r - back.r) + Mathf.Abs(p.g - back.g) + Mathf.Abs(p.b - back.b) <= .04f) continue;
                    filled++; quarterFilled[q]++;
                    sx += dx; sy += dy;
                    minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
                }
            if (inside == 0) return f;
            f.Share = filled / (float)inside;
            f.TopLeft = quarterFilled[0] / (float)Math.Max(1, quarter[0]);
            f.TopRight = quarterFilled[1] / (float)Math.Max(1, quarter[1]);
            f.BottomLeft = quarterFilled[2] / (float)Math.Max(1, quarter[2]);
            f.BottomRight = quarterFilled[3] / (float)Math.Max(1, quarter[3]);
            if (filled > 0)
            {
                f.X = (float)(sx / filled / r); f.Y = (float)(sy / filled / r);
                f.Width = (maxX - minX + 1) / (float)size; f.Height = (maxY - minY + 1) / (float)size;
            }
            return f;
        }

        /// <summary>
        /// Saves one slot as the bar draws it: the picture inside the disc, the rest transparent. Returns how the model
        /// fills the disc (<see cref="Measure"/>).
        /// </summary>
        private static Fill SaveCell(BattlePortraits portraits, int cell, string path)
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
            var fill = Measure(pixels, size, portraits.Backdrop(cell));
            float r = size * .5f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int k = y * size + x;
                    float dx = x + .5f - r, dy = y + .5f - r;
                    if (dx * dx + dy * dy > r * r) { pixels[k] = Color.clear; continue; }
                    pixels[k] = pixels[k].gamma; pixels[k].a = 1;
                }
            copy.SetPixels(pixels);
            File.WriteAllBytes(path, copy.EncodeToPNG());
            Destroy(copy);
            return fill;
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

        private IEnumerator Exit(bool pass)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            if (_csv != null)
            {
                // the clip runs on 2 s past the pictures, then its last frames are written on worker threads
                _clipTail = 120;
                double until = Time.realtimeSinceStartupAsDouble + 10;
                while ((_clipTail > 0 && _clipFrame < ClipFrames || _clipPending > 0) && Time.realtimeSinceStartupAsDouble < until) yield return null;
                Debug.Log($"ffx portraits: clip of {_clipFrame} frames in {_clipDir}");
                _csv.Dispose();
            }
            Application.Quit(pass ? 0 : 1);
        }
    }
}
