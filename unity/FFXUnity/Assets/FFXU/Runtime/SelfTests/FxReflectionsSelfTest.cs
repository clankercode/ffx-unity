// FFXU (lane B186, fx-reflections): live reproduction and verification of effect framebuffer/reflection passes.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using System.Text.RegularExpressions;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using Unity.Profiling;
using UnityEngine;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// Lane B186 live check (<c>--selftest-fx-reflections=DIR</c>):
    /// <list type="bullet">
    /// <item><c>--fx-refl-mode=battle</c> (default): enters a battle (auto-detects the current map's encounter field if
    /// <c>--battle=F,G,N</c> is omitted), optionally casts Fire and Water with Lulu (<c>--fx-refl-spells</c>), summons
    /// Ifrit, holds on Ifrit's active flames + DTT draws, logs per-draw UV diagnostics, captures 16:9 and 21:9 in
    /// Remastered and Classic, optionally measures cost (<c>--fx-refl-cost=S</c>) and casts Meteor Strike / Hellfire
    /// (<c>--fx-refl-attacks</c>).</item>
    /// <item><c>--fx-refl-mode=field</c>: waits for field control, holds, logs any FrameBuffer draws, and captures
    /// 16:9 and 21:9 in Remastered and Classic.</item>
    /// </list>
    /// Fails when stuck in any stage beyond its per-stage timeout (20-90 s).
    /// </summary>
    internal sealed class FxReflectionsSelfTest : MonoBehaviour
    {
        private const int Confirm = 0x1c, Cancel = 0x2d, Up = 0xc8, Down = 0xd0, Left = 0xcb, Right = 0xcd, SwitchParty = 0x1e;
        private const int BattlerYuna = 1, BattlerLulu = 5, BattlerIfrit = 9;

        private string _dir = "", _mode = "battle";
        private bool _spells, _attacks, _singleSize, _finished;
        private float _costSeconds;
        private readonly List<float> _renderScales = new List<float>();
        private readonly SelfTestProgress _stall = new SelfTestProgress("FxReflections");
        private string _stage = "start", _stageWait = "boot";
        private double _stageLimit = 90;
        private int _stageVersion;
        private double _nextTap;
        private string _lastMenuLog = "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-fx-reflections") == null) return;
            new GameObject("FX Reflections SelfTest").AddComponent<FxReflectionsSelfTest>();
        }

        private void Awake()
        {
            DontDestroyOnLoad(gameObject);
            string rawDir = GameSettings.Arg("selftest-fx-reflections") ?? "fx-reflections-shots";
            _dir = Path.IsPathRooted(rawDir) ? rawDir : Path.Combine(Paths.Data, rawDir);
            Directory.CreateDirectory(_dir);
            _mode = (GameSettings.Arg("fx-refl-mode") ?? "battle").ToLowerInvariant();
            _spells = GameSettings.Flag("fx-refl-spells");
            _attacks = GameSettings.Flag("fx-refl-attacks");
            _singleSize = GameSettings.Flag("fx-refl-single-size");
            _costSeconds = GameSettings.Int("fx-refl-cost", 0);
            if (GameSettings.Arg("fx-refl-render-scales") is { Length: > 0 } scales)
            {
                foreach (string part in scales.Split(','))
                    if (float.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out float rs))
                        _renderScales.Add(Mathf.Clamp(rs, 0.5f, 1f));
            }
        }

        private void Stage(string stage, double limit, string waiting)
        {
            _stage = stage;
            _stageLimit = limit;
            _stageWait = waiting;
            _stageVersion++;
        }

        private IEnumerator Watch()
        {
            while (!_finished)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (_stall.Check(now, _stage, _stageVersion, _stageLimit, _stageWait))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
        }

        private IEnumerator Start()
        {
            StartCoroutine(Watch());
            Stage("field-wait", 90, "the field with player control");
            while (!FieldReady()) yield return null;

            var host = GameHost.Instance!;
            if (_mode == "field")
            {
                yield return StartCoroutine(RunField(host));
                yield break;
            }
            yield return StartCoroutine(RunBattle(host));
        }

        private IEnumerator RunField(GameHost host)
        {
            Stage("field-settle", 30, "field settle");
            yield return new WaitForSeconds(2.0f);
            yield return StartCoroutine(WaitLit(30));
            host.HoldPause(this, true);
            try
            {
                LogFrameBufferDiagnostics("field");
                yield return StartCoroutine(CaptureMatrix("field"));
            }
            finally
            {
                host.HoldPause(this, false);
            }
            Finish(true, $"field shots saved in {_dir}");
        }

        private IEnumerator RunBattle(GameHost host)
        {
            Stage("battle-start", 30, "battle request");
            if (!StartBattle(host))
            {
                Finish(false, "could not start battle");
                yield break;
            }

            Stage("battle-menu", 60, "battle command menu");
            while (!BattleMenuReady(host))
            {
                if (host.View.Current is { } ms && ms.Messages.Count > 0) TapNow(host, Confirm, 0.35);
                yield return null;
            }

            if (_spells)
            {
                yield return StartCoroutine(CastLuluSpell(host, new[] { "Fire", "Fira", "Firaga" }, "spell-fire"));
                yield return StartCoroutine(CastLuluSpell(host, new[] { "Water", "Watera", "Waterga" }, "spell-water"));
            }

            // Summon Ifrit (battler 9)
            yield return StartCoroutine(SummonIfrit(host));

            // Wait until Ifrit is active and his command window is open with FrameBuffer draws running
            Stage("ifrit-ready", 45, "Ifrit command menu and idle flames");
            double waitStart = Time.realtimeSinceStartupAsDouble;
            while (true)
            {
                var s = host.View.Current;
                var fx = EffectsRuntime.Instance?.Draw;
                bool ifritTurn = s != null && s.World.Battle && s.Menus.BattleCharacter == BattlerIfrit
                    && s.Menus.BattleWindow != 0 && s.Menus.BattleDepth == 0 && !s.Menus.BattleTarget.Open
                    && BattleData.Shared.View.ActingActor == BattleView.NoActor;
                bool hasFb = fx != null && HasFrameBufferDraw(fx.Capture);
                if (ifritTurn && (hasFb || Time.realtimeSinceStartupAsDouble - waitStart > 4.0))
                    break;
                if (s != null && s.Messages.Count > 0) TapNow(host, Confirm, 0.35);
                yield return null;
            }
            yield return new WaitForSeconds(0.5f);

            host.HoldPause(this, true);
            try
            {
                LogFrameBufferDiagnostics("ifrit-idle");
                if (_costSeconds > 0)
                {
                    Stage("ifrit-cost", _costSeconds + 20, "Ifrit GPU cost measurement");
                    yield return StartCoroutine(MeasureCost("ifrit-idle"));
                }
                if (!_singleSize)
                {
                    yield return StartCoroutine(CaptureMatrix("ifrit"));
                }
                else
                {
                    yield return StartCoroutine(CaptureOne($"ifrit-{(LiveLook.Classic ? "classic" : "remastered")}-{Screen.width}x{Screen.height}.png"));
                }
            }
            finally
            {
                host.HoldPause(this, false);
            }

            if (_attacks)
            {
                yield return StartCoroutine(CastIfritSkill(host, "Meteor Strike", false, "ifrit-meteor"));
                yield return StartCoroutine(CastIfritSkill(host, "Hellfire", true, "ifrit-hellfire"));
            }

            Finish(true, $"battle shots saved in {_dir}");
        }

        private IEnumerator CastLuluSpell(GameHost host, string[] spellNames, string shotPrefix)
        {
            Stage($"lulu-{shotPrefix}", 45, $"Lulu casting {shotPrefix}");
            bool casted = false;
            bool captured = false;
            while (!casted)
            {
                var s = host.View.Current;
                var data = BattleData.Shared;
                if (s == null || data == null || !s.World.Battle) { yield return null; continue; }
                if (s.Messages.Count > 0) { TapNow(host, Confirm, 0.35); yield return null; continue; }
                var m = s.Menus;
                if (data.View.ActingActor != BattleView.NoActor) { yield return null; continue; }

                if (m.BattleTarget.Open)
                {
                    // Confirm enemy target
                    if (m.BattleTarget.Side != 1 && m.BattleTarget.Switchable)
                        TapNow(host, Left, 0.4);
                    else
                    {
                        TapNow(host, Confirm, 0.4);
                        casted = true;
                    }
                    yield return null;
                    continue;
                }

                if (m.BattleWindow == 0 || m.BattleIds.Length < 2) { yield return null; continue; }
                LogMenuOnce(m, data, shotPrefix);

                if (m.BattleCharacter != BattlerLulu)
                {
                    if (m.BattleDepth == 0)
                    {
                        if (!IsBattlerActive(s, BattlerLulu))
                            TapNow(host, SwitchParty, 0.5);
                        else
                        {
                            // Pass turn with Guard / Triangle? Use Attack on target? Wait: press Right/Left or Guard (0x2d? No, Defend is Triangle=0x2f)
                            TapNow(host, 0x2f, 0.45); // Triangle = Defend/Skip turn cleanly without killing monster!
                        }
                    }
                    else
                    {
                        int row = IdIndex(m, BattlerLulu);
                        if (row >= 0) StepMenu(host, m.BattleCursor, row, 1, m.BattleIds.Length / 2);
                        else TapNow(host, Cancel, 0.4);
                    }
                    yield return null;
                    continue;
                }

                // Lulu's turn!
                if (m.BattleDepth == 0)
                {
                    int blk = RowIndex(m, data, "Blk Magic");
                    if (blk < 0) { Debug.Log($"ffx fx-refl: no Blk Magic for Lulu, skipping {shotPrefix}"); yield break; }
                    StepMenu(host, m.BattleCursor, blk, 1, m.BattleIds.Length / 2);
                }
                else
                {
                    int spellRow = -1;
                    foreach (string name in spellNames)
                    {
                        spellRow = RowIndex(m, data, name);
                        if (spellRow >= 0) break;
                    }
                    if (spellRow < 0) { Debug.Log($"ffx fx-refl: spell {shotPrefix} not found, skipping"); TapNow(host, Cancel, 0.4); yield break; }
                    int cols = data.View.List.Columns > 0 ? data.View.List.Columns : 2;
                    StepMenu(host, m.BattleCursor, spellRow, cols, m.BattleIds.Length / 2);
                }
                yield return null;
            }

            // Wait for spell animation + capture when FrameBuffer draws (or max draws) appear
            Stage($"capture-{shotPrefix}", 25, $"capture {shotPrefix} animation");
            double animStart = Time.realtimeSinceStartupAsDouble;
            int shotsTaken = 0;
            while (Time.realtimeSinceStartupAsDouble - animStart < 12.0)
            {
                var s = host.View.Current;
                var fx = EffectsRuntime.Instance?.Draw;
                if (fx != null && HasFrameBufferDraw(fx.Capture) && shotsTaken < 2)
                {
                    LogFrameBufferDiagnostics(shotPrefix);
                    yield return StartCoroutine(CaptureOne($"{shotPrefix}-{shotsTaken}-{Screen.width}x{Screen.height}.png"));
                    shotsTaken++;
                    captured = true;
                    yield return new WaitForSeconds(0.25f);
                }
                bool menuBack = s != null && s.Menus.BattleWindow != 0 && s.Menus.BattleDepth == 0
                    && !s.Menus.BattleTarget.Open && BattleData.Shared.View.ActingActor == BattleView.NoActor
                    && Time.realtimeSinceStartupAsDouble - animStart > 1.2;
                if (menuBack) break;
                yield return null;
            }
            if (!captured)
                Debug.Log($"ffx fx-refl: {shotPrefix} finished with no FrameBuffer draws captured");
        }

        private IEnumerator SummonIfrit(GameHost host)
        {
            Stage("summon-ifrit", 60, "summoning Ifrit");
            while (true)
            {
                var s = host.View.Current;
                var data = BattleData.Shared;
                if (s == null || data == null || !s.World.Battle) { yield return null; continue; }
                if (IsBattlerActive(s, BattlerIfrit)) yield break;
                if (s.Messages.Count > 0) { TapNow(host, Confirm, 0.35); yield return null; continue; }
                var m = s.Menus;
                if (data.View.ActingActor != BattleView.NoActor) { yield return null; continue; }
                if (m.BattleTarget.Open) { TapNow(host, Cancel, 0.4); yield return null; continue; }
                if (m.BattleWindow == 0 || m.BattleIds.Length < 2) { yield return null; continue; }

                LogMenuOnce(m, data, "summon");
                if (m.BattleDepth == 0)
                {
                    int summonRow = RowIndex(m, data, "Summon");
                    if (summonRow >= 0)
                        StepMenu(host, m.BattleCursor, summonRow, 1, m.BattleIds.Length / 2);
                    else if (!IsBattlerActive(s, BattlerYuna))
                        TapNow(host, SwitchParty, 0.5);
                    else
                        TapNow(host, 0x2f, 0.45); // Defend until Yuna's turn
                }
                else
                {
                    int target = IdIndex(m, BattlerIfrit);
                    if (target < 0) target = IdIndex(m, BattlerYuna);
                    if (target < 0) { TapNow(host, Cancel, 0.4); yield return null; continue; }
                    StepMenu(host, m.BattleCursor, target, 1, m.BattleIds.Length / 2);
                }
                yield return null;
            }
        }

        private IEnumerator CastIfritSkill(GameHost host, string skillName, bool overdrive, string shotPrefix)
        {
            Stage($"ifrit-{shotPrefix}", 45, $"Ifrit casting {skillName}");
            bool casted = false;
            bool openedOverdrive = false;
            while (!casted)
            {
                var s = host.View.Current;
                var data = BattleData.Shared;
                if (s == null || data == null || !s.World.Battle) yield break;
                if (s.Messages.Count > 0) { TapNow(host, Confirm, 0.35); yield return null; continue; }
                var m = s.Menus;
                if (data.View.ActingActor != BattleView.NoActor) { yield return null; continue; }

                if (m.BattleTarget.Open)
                {
                    TapNow(host, Confirm, 0.4);
                    casted = true;
                    yield return null;
                    continue;
                }
                if (m.BattleWindow == 0 || m.BattleIds.Length < 2) { yield return null; continue; }
                LogMenuOnce(m, data, shotPrefix);

                if (overdrive && m.BattleDepth == 0)
                {
                    if (!openedOverdrive)
                    {
                        // Left opens Overdrive panel when gauge is full
                        TapNow(host, Left, 0.5);
                        openedOverdrive = true;
                        yield return new WaitForSeconds(0.5f);
                        if (host.View.Current?.Menus.BattleDepth == 0)
                        {
                            Debug.Log($"ffx fx-refl: Overdrive not ready for {skillName}, skipping");
                            yield break;
                        }
                    }
                    else
                    {
                        Debug.Log($"ffx fx-refl: Overdrive did not open for {skillName}, skipping");
                        yield break;
                    }
                }
                else
                {
                    int row = RowIndex(m, data, skillName);
                    if (row < 0)
                    {
                        if (overdrive) row = 0; // first overdrive row is Hellfire
                        else { Debug.Log($"ffx fx-refl: {skillName} not found, skipping"); yield break; }
                    }
                    StepMenu(host, m.BattleCursor, row, 1, m.BattleIds.Length / 2);
                }
                yield return null;
            }

            Stage($"capture-{shotPrefix}", 30, $"capture {skillName} animation");
            double start = Time.realtimeSinceStartupAsDouble;
            int taken = 0;
            double lastShot = 0;
            while (Time.realtimeSinceStartupAsDouble - start < 15.0)
            {
                var s = host.View.Current;
                var fx = EffectsRuntime.Instance?.Draw;
                double now = Time.realtimeSinceStartupAsDouble;
                if (fx != null && HasFrameBufferDraw(fx.Capture) && taken < 3 && now - lastShot > 0.7)
                {
                    LogFrameBufferDiagnostics(shotPrefix);
                    yield return StartCoroutine(CaptureOne($"{shotPrefix}-{taken}-{Screen.width}x{Screen.height}.png"));
                    taken++;
                    lastShot = now;
                }
                bool menuBack = s != null && (!s.World.Battle || (s.Menus.BattleWindow != 0 && s.Menus.BattleDepth == 0
                    && !s.Menus.BattleTarget.Open && BattleData.Shared.View.ActingActor == BattleView.NoActor
                    && now - start > 1.5));
                if (menuBack) break;
                yield return null;
            }
        }

        private IEnumerator CaptureMatrix(string prefix)
        {
            var sizes = new[] { new Vector2Int(1280, 720), new Vector2Int(1680, 720) };
            bool savedClassic = LiveLook.Classic;
            foreach (var size in sizes)
            {
                yield return StartCoroutine(SetSize(size.x, size.y));
                string aspect = size.x > size.y * 2 ? "21x9" : "16x9";

                // Remastered
                LiveLook.Set(false, "fx-reflections-test");
                for (int i = 0; i < 10; i++) yield return null;
                yield return new WaitForSeconds(0.25f);
                yield return StartCoroutine(CaptureOne($"{prefix}-remastered-{aspect}-{Screen.width}x{Screen.height}.png"));

                // Additional render scales in Remastered if requested
                foreach (float rs in _renderScales)
                {
                    OptionsPanel.SetRenderScaleForTest(rs);
                    for (int i = 0; i < 10; i++) yield return null;
                    yield return new WaitForSeconds(0.2f);
                    int pct = Mathf.RoundToInt(rs * 100f);
                    yield return StartCoroutine(CaptureOne($"{prefix}-remastered-rs{pct}-{aspect}-{Screen.width}x{Screen.height}.png"));
                }
                if (_renderScales.Count > 0) OptionsPanel.SetRenderScaleForTest(1f);

                // Classic
                LiveLook.Set(true, "fx-reflections-test");
                for (int i = 0; i < 10; i++) yield return null;
                yield return new WaitForSeconds(0.25f);
                yield return StartCoroutine(CaptureOne($"{prefix}-classic-{aspect}-{Screen.width}x{Screen.height}.png"));
            }
            LiveLook.Set(savedClassic, "fx-reflections-test");
        }

        private IEnumerator SetSize(int w, int h)
        {
            Stage($"resize-{w}x{h}", 20, $"resize to {w}x{h}");
            Screen.SetResolution(w, h, FullScreenMode.Windowed);
            double since = Time.realtimeSinceStartupAsDouble;
            bool asked = false;
            while (Screen.width != w || Screen.height != h)
            {
                double t = Time.realtimeSinceStartupAsDouble - since;
                if (!asked && t > 1.0)
                {
                    asked = true;
                    using var x = WindowX11.Open();
                    x?.ManagerResize(w, h);
                }
                if (t > 3.5) break;
                yield return null;
            }
            for (int i = 0; i < 15; i++) yield return null;
            yield return new WaitForSeconds(0.35f);
        }

        private IEnumerator CaptureOne(string filename)
        {
            yield return new WaitForEndOfFrame();
            var rgba = ScreenCapture.CaptureScreenshotAsTexture();
            var rgb = new Texture2D(rgba.width, rgba.height, TextureFormat.RGB24, false);
            try
            {
                rgb.SetPixels32(rgba.GetPixels32());
                rgb.Apply();
                string path = Path.Combine(_dir, filename);
                File.WriteAllBytes(path, rgb.EncodeToPNG());
                Debug.Log($"ffx fx-refl: shot {path} ({rgb.width}x{rgb.height}, look={LiveLook.Label}, aspect={Viewport.Current.WindowAspect:F3}, layerScaleX={Viewport.LayerScaleX(Viewport.Current):F3})");
            }
            finally { Destroy(rgb); Destroy(rgba); }
        }

        private IEnumerator MeasureCost(string label)
        {
            int vsync = QualitySettings.vSyncCount, target = Application.targetFrameRate;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            using var main = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread");
            using var waitPresent = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            using var waitFps = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "WaitForTargetFPS");
            using var render = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            using var gpu = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");
            for (double t0 = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t0 < 1.5;) yield return null;
            var work = new List<double>(8192); var rt = new List<double>(8192); var gp = new List<double>(8192); var gap = new List<double>(8192);
            double start = Time.realtimeSinceStartupAsDouble, last = start;
            while (Time.realtimeSinceStartupAsDouble - start < _costSeconds)
            {
                yield return null;
                double now = Time.realtimeSinceStartupAsDouble;
                gap.Add((now - last) * 1000); last = now;
                if (main.Valid && main.LastValue > 0)
                {
                    double w = main.LastValue * 1e-6;
                    if (waitPresent.Valid && waitPresent.LastValue > 0) w -= waitPresent.LastValue * 1e-6;
                    if (waitFps.Valid && waitFps.LastValue > 0) w -= waitFps.LastValue * 1e-6;
                    work.Add(Math.Max(0, w));
                }
                if (render.Valid && render.LastValue > 0) rt.Add(render.LastValue * 1e-6);
                if (gpu.Valid && gpu.LastValue > 0) gp.Add(gpu.LastValue * 1e-6);
            }
            QualitySettings.vSyncCount = vsync;
            Application.targetFrameRate = target;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "ffx fx-refl: cost {0} {1}x{2} ({3}) frames {4} main work {5} render {6} gpu {7} (between frames {8}) ms mean/p95/p99",
                label, Screen.width, Screen.height, LiveLook.Label, gap.Count, Stat(work), Stat(rt), Stat(gp), Stat(gap)));
        }

        private static string Stat(List<double> v)
        {
            if (v.Count == 0) return "-";
            v.Sort();
            double sum = 0; foreach (var x in v) sum += x;
            double P(double q) => v[Math.Min(v.Count - 1, (int)(q * v.Count))];
            return string.Format(CultureInfo.InvariantCulture, "{0:F3}/{1:F3}/{2:F3}", sum / v.Count, P(0.95), P(0.99));
        }

        private static bool HasFrameBufferDraw(EffectDrawView.Frame frame)
        {
            for (int i = 0; i < frame.Draws.Count; i++)
                if (frame.Draws[i].Texture == EffectDrawView.FrameBufferName && frame.Draws[i].VisibleVertices > 0)
                    return true;
            return false;
        }

        private static void LogFrameBufferDiagnostics(string tag)
        {
            var draw = EffectsRuntime.Instance?.Draw;
            var cam = StateView3D.ClassicCamera;
            if (draw == null || cam == null) return;
            var frame = draw.Capture;
            var vp = cam.projectionMatrix * cam.worldToCameraMatrix;
            int fbCount = 0;
            for (int i = 0; i < frame.Draws.Count; i++)
            {
                var d = frame.Draws[i];
                int visible = d.VisibleVertices;
                if (d.Texture != EffectDrawView.FrameBufferName || visible <= 0) continue;
                fbCount++;
                if (fbCount > 6) continue;
                float minU = float.MaxValue, maxU = float.MinValue, minV = float.MaxValue, maxV = float.MinValue;
                float minSu = float.MaxValue, maxSu = float.MinValue, minSv = float.MaxValue, maxSv = float.MinValue;
                float maxDu = 0, maxDv = 0;
                int end = Math.Min(d.First + visible, Math.Min(frame.Positions.Length, frame.Uvs.Length));
                for (int k = d.First; k < end; k++)
                {
                    var uv = frame.Uvs[k];
                    if (uv.x < minU) minU = uv.x; if (uv.x > maxU) maxU = uv.x;
                    if (uv.y < minV) minV = uv.y; if (uv.y > maxV) maxV = uv.y;
                    var p = frame.Positions[k];
                    var clip = vp * new Vector4(p.x, p.y, p.z, 1f);
                    if (clip.w > 1e-4f)
                    {
                        float su = clip.x / clip.w * 0.5f + 0.5f;
                        float sv = 0.5f - clip.y / clip.w * 0.5f; // y-down screen position
                        if (su < minSu) minSu = su; if (su > maxSu) maxSu = su;
                        if (sv < minSv) minSv = sv; if (sv > maxSv) maxSv = sv;
                        float du = Mathf.Abs(uv.x - su), dv = Mathf.Abs(uv.y - sv);
                        if (du > maxDu) maxDu = du; if (dv > maxDv) maxDv = dv;
                    }
                }
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "ffx fx-refl: diag[{0}] draw#{1} pass={2} flags=0x{3:x} verts={4} i.uv=({5:F3}..{6:F3}, {7:F3}..{8:F3}) projYDown=({9:F3}..{10:F3}, {11:F3}..{12:F3}) maxDelta=({13:F3},{14:F3})",
                    tag, fbCount, d.Pass, d.Flags, visible, minU, maxU, minV, maxV, minSu, maxSu, minSv, maxSv, maxDu, maxDv));
            }
            Debug.Log($"ffx fx-refl: diag[{tag}] total FrameBuffer draws={fbCount} api={SystemInfo.graphicsDeviceType} aspect={Viewport.Current.WindowAspect:F3}");
        }

        private bool StartBattle(GameHost host)
        {
            var s = host.View.Current;
            if (s == null || host.Game == null) return false;
            if (GameSettings.Arg("battle") is { Length: > 0 } arg)
            {
                string[] parts = arg.Split(',');
                if (parts.Length == 3 && int.TryParse(parts[0], out int f) && int.TryParse(parts[1], out int g) && int.TryParse(parts[2], out int n))
                {
                    Debug.Log($"ffx fx-refl: requesting --battle={f},{g},{n}");
                    return host.Game.RequestBattle(f, g, n);
                }
                return false;
            }
            // Auto-detect current map's first encounter field
            string? gameDir = host.GameDirectory;
            if (!string.IsNullOrEmpty(gameDir))
            {
                string json = FfxGame.EditorFieldsList(gameDir, "", "en", s.World.Map);
                var m = Regex.Match(json ?? "", "\"current_fields\"\\s*:\\s*\\[\\s*(\\d+)");
                if (m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int field))
                {
                    Debug.Log($"ffx fx-refl: auto-selected current map ({s.World.Map} {s.World.Level}) encounter field {field},0,0");
                    return host.Game.RequestBattle(field, 0, 0);
                }
            }
            Debug.Log("ffx fx-refl: fallback requesting battle 3,0,0");
            return host.Game.RequestBattle(3, 0, 0);
        }

        private static bool FieldReady() =>
            GameHost.Instance is { Started: true } host && host.View.Current is { } s && s.World.PlayerControl && !s.World.Battle;

        private static bool BattleMenuReady(GameHost host) =>
            host.View.Current is { } s && s.World.Battle && s.Menus.BattleWindow != 0 && s.Menus.BattleIds.Length >= 2
            && BattleData.Shared.View.ActingActor == BattleView.NoActor;

        private IEnumerator WaitLit(double timeoutSec)
        {
            double end = Time.realtimeSinceStartupAsDouble + timeoutSec;
            while (Time.realtimeSinceStartupAsDouble < end)
            {
                yield return new WaitForEndOfFrame();
                var t = ScreenCapture.CaptureScreenshotAsTexture();
                var px = t.GetPixels32();
                Destroy(t);
                long sum = 0;
                for (int i = 0; i < px.Length; i += 11) sum += (px[i].r + px[i].g + px[i].b) / 3;
                if (px.Length > 0 && sum * 11f / px.Length >= 6f) yield break;
                yield return new WaitForSeconds(0.25f);
            }
        }

        private void TapNow(GameHost host, int key, double cooldown)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (now < _nextTap) return;
            if (!SelfTestInput.TapIfIdle(host, key, 2)) return;
            _nextTap = now + cooldown;
        }

        private void StepMenu(GameHost host, int cursor, int target, int cols, int count)
        {
            int key = cursor == target ? Confirm : CommandList.Step(cursor, target, cols, count);
            TapNow(host, key, 0.35);
        }

        private static bool IsBattlerActive(Snapshot s, int index)
        {
            foreach (var b in s.Battlers)
                if (b.Index == index && b.Exists && !b.Dead) return true;
            return false;
        }

        private static int IdIndex(Menus m, int wantedId)
        {
            for (int i = 0; 2 * i + 1 < m.BattleIds.Length; i++)
            {
                int id = m.BattleIds[2 * i] | (m.BattleIds[2 * i + 1] << 8);
                if (id == wantedId) return i;
            }
            return -1;
        }

        private static int RowIndex(Menus m, BattleData data, string wantedName)
        {
            if (data.Text is not { } text) return -1;
            for (int i = 0; 2 * i + 1 < m.BattleIds.Length; i++)
            {
                int id = m.BattleIds[2 * i] | (m.BattleIds[2 * i + 1] << 8);
                string label = BattleMenuView.IsBattler(id) ? $"chr{id}" : text.Kernel(id);
                if (string.Equals(label, wantedName, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        private void LogMenuOnce(Menus m, BattleData data, string tag)
        {
            string key = $"{tag}/{m.BattleCharacter}/{m.BattleDepth}/{m.BattleWindow}/{m.BattleIds.Length}";
            if (key == _lastMenuLog || data.Text is not { } text) return;
            _lastMenuLog = key;
            var items = new List<string>();
            for (int i = 0; 2 * i + 1 < m.BattleIds.Length; i++)
            {
                int id = m.BattleIds[2 * i] | (m.BattleIds[2 * i + 1] << 8);
                string label = BattleMenuView.IsBattler(id) ? $"chr{id}" : text.Kernel(id);
                items.Add($"{i}:{id}='{label}'");
            }
            Debug.Log($"ffx fx-refl: menu[{key}] cursor={m.BattleCursor} [{string.Join(", ", items)}]");
        }

        private void Finish(bool ok, string note)
        {
            _finished = true;
            string line = $"ffx selftest fx-reflections: {(ok ? "PASS" : "FAIL")} ({note})";
            if (ok) Debug.Log(line); else Debug.LogError(line);
            SelfTestExit.Quit(ok ? 0 : 1);
            enabled = false;
        }
    }
}
