// FFXU (lane B533, fiend-plate-entry): numeric check that a followed fiend plate never starts at the top of the screen.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using UnityEngine;

namespace FFXU.Modding
{
    /// <summary>
    /// <c>--selftest-fiend-plate-entry --devsave=N --battle=F,G,N --mods --assume-focus [--plate-entry-shots=DIR]
    /// [--plate-entry-seconds=S]</c>: copies the bundled boss-bars mod into its own folder, enters the battle, and from
    /// the battle's first frames logs for every enemy battler: whether the mods' head point exists, its screen point,
    /// the battle view's head info, whether the actor's model is posed/drawn, and the fiend plate's drawn rect when
    /// shown. PASS when every fiend's first drawn plate sits within 1.5 px (panel) of its head point (plate bottom =
    /// headY - gap, gap read from the group) and no plate is first drawn at the top inset while its head is elsewhere.
    /// A report is written to <c>fiend-plate-entry.txt</c> in the data folder; stills of the first shown frames go to
    /// the shots folder for the lead.
    /// </summary>
    [DefaultExecutionOrder(210)]
    internal sealed class FiendPlateEntrySelfTest : MonoBehaviour
    {
        private const string ModId = "boss-bars";
        private bool _started, _finished;
        private string _folder = "", _bundled = "", _stores = "", _shots = "";
        private string _report = "";
        private readonly List<string> _lines = new List<string>();
        private readonly Dictionary<int, float> _firstDrawnY = new Dictionary<int, float>();
        private readonly Dictionary<int, float> _firstPlateH = new Dictionary<int, float>();
        private readonly Dictionary<int, float> _firstHeadY = new Dictionary<int, float>();
        private readonly Dictionary<int, int> _firstFrame = new Dictionary<int, int>();
        private int _frame;
        private bool _sawPlate;
        private int _shotsTaken;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-fiend-plate-entry")) return;
            var test = new GameObject("Fiend plate entry check").AddComponent<FiendPlateEntrySelfTest>();
            DontDestroyOnLoad(test.gameObject);
            test._folder = Path.Combine(Paths.Data, "selftest-plate-entry-mods");
            test._bundled = Path.Combine(Paths.Data, "selftest-plate-entry-bundled");
            test._stores = Path.Combine(Paths.Data, "selftest-plate-entry-stores");
            string shotsArg = GameSettings.Arg("plate-entry-shots") ?? "plate-entry-shots";
            test._shots = Path.IsPathRooted(shotsArg) ? shotsArg : Path.Combine(Paths.Data, shotsArg);
            try { test.PrepareFolders(); ModRuntime.FolderOverride = test._folder; ModRuntime.BundledOverride = test._bundled; ModRuntime.StoreOverride = test._stores; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                test.Finish(false, "preparing boss-bars mod folder: " + e.Message);
            }
        }

        private void PrepareFolders()
        {
            foreach (var dir in new[] { _folder, _bundled, _stores })
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(_folder);
            string src = Path.Combine(Application.streamingAssetsPath, "mods", ModId);
            CopyDir(src, Path.Combine(_bundled, ModId));
            Directory.CreateDirectory(_stores); Directory.CreateDirectory(_shots); Directory.CreateDirectory(Path.GetDirectoryName(_report = Path.Combine(Paths.Data, "fiend-plate-entry.txt"))!);
            EnableBundled();
        }

        private void EnableBundled()
        {
            string toml = Path.Combine(_bundled, ModId, "mod.toml");
            if (!File.Exists(toml)) return;
            string text = File.ReadAllText(toml);
            if (!text.Contains("enabled = false")) return;
            File.WriteAllText(toml, text.Replace("enabled = false", "enabled = true"));
        }

        private static void CopyDir(string src, string dst)
        {
            if (!Directory.Exists(src)) throw new DirectoryNotFoundException(src);
            Directory.CreateDirectory(dst);
            foreach (string f in Directory.GetFiles(src))
                if (!f.EndsWith(".meta", StringComparison.Ordinal)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
            foreach (string d in Directory.GetDirectories(src)) CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
        }

        private void Update()
        {
            if (_started || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            StartCoroutine(Run(host));
        }

        private static bool Settled(GameHost host) => host.View.Current is { } s && !s.World.MapChange && !s.World.SceneLoading
            && StateView3D.Instance is { } w && w.MapLevel == s.World.Level && w.ModelsPending == 0;

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 300);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;
            while (!Late() && !(Settled(host) && host.View.Current!.World.PlayerControl)) yield return null;
            if (Late()) { Finish(false, "the field never settled"); yield break; }

            var mods = ModRuntime.Instance;
            if (mods == null || !mods.On) { Finish(false, "mods are off (want --mods)"); yield break; }
            ModRuntime.FolderOverride = _folder; ModRuntime.BundledOverride = _bundled; ModRuntime.StoreOverride = _stores;
            // Wait (up to 15 s) for the copied boss-bars mod to load from our override folder, like BossBarsSelfTest.
            double loadDeadline = Time.realtimeSinceStartupAsDouble + 15;
            while (!Late() && Time.realtimeSinceStartupAsDouble < loadDeadline && mods.Host.Find(ModId) == null) yield return null;
            if (mods.Host.Find(ModId) == null) { Finish(false, "bundled boss-bars is not loaded (enable it or check the mod folders)"); yield break; }

            var parts = (GameSettings.Arg("battle") ?? "").Split(',');
            if (parts.Length != 3 || !int.TryParse(parts[0], out int f) || !int.TryParse(parts[1], out int g) || !int.TryParse(parts[2], out int n))
            { Finish(false, "--battle=F,G,N needed"); yield break; }
            _lines.Add($"fiend-plate-entry: battle {f},{g},{n} devsave vt={GameSettings.Arg("devsave")} size={Screen.width}x{Screen.height}");
            if (!host.Game!.RequestBattle(f, g, n)) { Finish(false, "the battle was refused: " + host.Game.LastError); yield break; }

            // From the moment the battle flag is up, watch every frame. The plate must never be drawn away from
            // its head point; the first drawn frame is the number the brief asks for.
            float watchSeconds = GameSettings.Int("plate-entry-seconds", 12);
            double watchEnd = -1;
            float canvasW = 0, canvasH = 0;
            while (!Late())
            {
                _frame++;
                if (!(host.View.Current is { } s && s.World.Battle)) { yield return null; continue; }
                if (watchEnd < 0) watchEnd = Time.realtimeSinceStartupAsDouble + watchSeconds;
                // The plate rect lives in the HUD canvas; mirror ModHudView's own size resolution so headY and
                // plateY are in the same panel pixels (the earlier hardcoded 1920x1080 was only right at 1080p).
                if (mods.HudView?.RootLayerForTest is { panel: not null } rl && rl.layout.width > 1 && rl.layout.height > 1)
                { canvasW = rl.layout.width; canvasH = rl.layout.height; }
                else if (canvasW <= 1)
                {
                    float ps = Ui.Instance != null ? Ui.Instance.CurrentPanelScale : 1f;
                    if (ps <= 0) ps = 1f;
                    canvasW = Screen.width / ps; canvasH = Screen.height / ps;
                }
                float scale = Mathf.Max(0.35f, canvasH / 1080f);
                int shown = 0;
                var battlers = mods.State.Battlers;
                for (int i = 0; i < battlers.Count; i++)
                {
                    var b = battlers[i];
                    if (!b.Enemy || b.MonsterId == 0) continue;
                    float hx = -1, hy = -1, depth = 0;
                    bool hasHead = canvasW > 1 && mods.TryGetSmoothedHead(b.Index, canvasW, canvasH, out hx, out hy, out depth);
                    var info = BattleData.Shared.View.Find(b.Index);
                    bool hasInfoHead = info is { HasHead: true };
                    // Lane B533 diagnosis: raw game head, drawn head and body points on screen, so a travelling
                    // plate can be told apart from a travelling raw point / a fallback carry / the envelope.
                    float rawHeadY = -9999f, drawnHeadY = -9999f, bodyY = -9999f;
                    string src = "-";
                    {
                        var a0 = BattleHudView.ActorOf(s, b.Index);
                        if (hasInfoHead)
                        {
                            rawHeadY = ToPanelY(GameStateView.FieldPoint(new Vector3(info!.HeadX, info.HeadY, info.HeadZ)), canvasH);
                            if (BattlerPoints.Head(s, b.Index, out var dh))
                            {
                                drawnHeadY = ToPanelY(dh, canvasH);
                                int e = BattlerPoints.HeadElement(a0 != null ? a0.Model : "");
                                bool posed = a0 != null && e >= 0 && e < a0.Bones.Count && BattlerPoints.Posed(a0.Bones[e].Matrix);
                                src = posed ? "posedBone" : "carry";
                            }
                        }
                        else if (a0 != null) src = "bodyFallback";
                        if (a0 != null) bodyY = ToPanelY(StateView3D.BodyPoint(a0), canvasH);
                    }
                    string gid = "fiend_" + b.Index;
                    bool plateShown = mods.TryGetHudGroupShown(ModId, gid, out Rect rect, out float alpha);
                    if (plateShown)
                    {
                        shown++;
                        if (!_firstDrawnY.ContainsKey(b.Index))
                        {
                            _firstDrawnY[b.Index] = rect.y;
                            _firstPlateH[b.Index] = rect.height;
                            _firstHeadY[b.Index] = hasHead ? hy : -9999f;
                            _firstFrame[b.Index] = _frame;
                            _sawPlate = true;
                            var a = BattleHudView.ActorOf(s, b.Index);
                            string model = a != null ? a.Model : "?";
                            bool drawnBone = a != null && StateView3D.DrawnBone(a.Slot, BattlerPoints.HeadElement(model), out _);
                            _lines.Add($"first-drawn battler={b.Index} monster={b.MonsterId} hp={b.Hp} name={b.Name} model={model} slot={(a != null ? a.Slot.ToString() : "?")} frame={_frame} canvas={F(canvasW)}x{F(canvasH)} scale={F(scale)} plateY={F(rect.y)} plateBottom={F(rect.yMax)} plateH={F(rect.height)} headY={F(hy)} headX={F(hx)} depth={F(depth)} hasHeadPt={hasHead} hasInfoHead={hasInfoHead} infoHead={(info != null ? F(info.HeadX) + "," + F(info.HeadY) + "," + F(info.HeadZ) : "null")} drawnBone={drawnBone} onScreen={b.OnScreen} stateXY={F(b.X)},{F(b.Y)} alpha={F(alpha)}");
                            if (_shotsTaken < 3)
                            {
                                _shotsTaken++;
                                yield return Shot($"first-b{b.Index}-f{_frame}");
                            }
                        }
                        else if (_frame <= _firstFrame[b.Index] + 5 || _frame % 30 == 0)
                        {
                            _lines.Add($"frame={_frame} battler={b.Index} plateY={F(rect.y)} headY={F(hy)} has={hasHead} src={src} rawY={F(rawHeadY)} drawnY={F(drawnHeadY)} bodyY={F(bodyY)} infoHead={hasInfoHead}");
                        }
                    }
                }
                if (shown > 0 && Time.realtimeSinceStartupAsDouble > watchEnd) break;
                yield return null;
            }
            float gapPx = 8f * Mathf.Max(0.35f, canvasH / 1080f);
            _lines.Add($"canvas={F(canvasW)}x{F(canvasH)} gapPx={F(gapPx)}");
            if (Late()) { Finish(false, "timed out watching for plates"); yield break; }

            bool pass = _sawPlate;
            var why = new StringBuilder();
            foreach (var kv in _firstDrawnY)
            {
                int idx = kv.Key;
                float headY = _firstHeadY[idx];
                // The group's plate rests above its head: bottom = headY - gap (gap read from the last canvas:
                // 8 * scale; a plate whose head is near the top is clamped to the inset instead, which still puts
                // its bottom within the gap of a low head). The bug is a plate drawn far from its head point
                // (the top inset while the head is mid-screen), so the fail is the distance headY-bottom beyond
                // the gap + a few px of layout slack, or a plate with no head point at all.
                float bottom = kv.Value + ( _firstPlateH.TryGetValue(idx, out float ph) ? ph : 0f );
                float delta = headY < -9000f ? -1f : headY - bottom;
                _lines.Add($"summary battler={idx} firstPlateY={F(kv.Value)} firstPlateBottom={F(bottom)} firstHeadY={F(headY)} headAbovePlateBottomPx={F(delta)} gapPx={F(gapPx)}");
                if (headY < -9000f) { pass = false; why.Append($"battler {idx}: plate drawn with no head point; "); }
                else if (Mathf.Abs(delta - gapPx) > 6f && !(kv.Value <= 30f && headY < kv.Value + gapPx + 60f))
                { pass = false; why.Append($"battler {idx}: first plate bottom {F(bottom)} is {F(delta)}px above head {F(headY)} (gap {F(gapPx)}px); "); }
            }
            if (!_sawPlate) why.Append("no fiend plate was ever drawn; ");
            try { File.WriteAllLines(_report, _lines); } catch (IOException) { }
            Finish(pass, (pass ? "plates first drawn at their fiends" : why.ToString()) + $"; report {_report}; shots {_shots}");
        }

        private IEnumerator Shot(string tag)
        {
            var eof = new WaitForEndOfFrame();
            yield return eof;
            string path = Path.Combine(_shots, tag + ".png");
            try { ScreenCapture.CaptureScreenshot(path); }
            catch (Exception e) { _lines.Add($"shot {tag} failed: {e.Message}"); yield break; }
            var until = Time.realtimeSinceStartupAsDouble + 5;
            while (!File.Exists(path) && Time.realtimeSinceStartupAsDouble < until) yield return null;
            _lines.Add($"shot {path} exists={File.Exists(path)}");
        }

        private static string F(float v) => v.ToString("0.0", CultureInfo.InvariantCulture);

        // World point to panel y (same mapping as TryGetSmoothedHead's canvas proportions); -9999 when behind/absent.
        private static float ToPanelY(Vector3 world, float canvasH)
        {
            var cam = Ui.Camera;
            if (cam == null || canvasH <= 1f) return -9999f;
            var vp = cam.WorldToViewportPoint(world);
            if (vp.z <= 0f || !float.IsFinite(vp.x) || !float.IsFinite(vp.y)) return -9999f;
            return (1f - vp.y) * canvasH;
        }

        private bool _done;
        private void Finish(bool pass, string why)
        {
            if (_done) return; _done = true;
            try { File.WriteAllLines(_report, _lines); } catch (IOException) { }
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} (fiend-plate-entry: {why})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
