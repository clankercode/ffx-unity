// FFXU (lane ops-help): the operations menu's layout on the real game, with pictures.
#nullable enable
using System.Collections;
using System.Globalization;
using System.IO;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.Operations;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-operations-layout --devsave=7 --assume-focus [--ops-layout-dir=DIR]</c>: opens the operations menu
    /// with Third person asked (its long line under the rows), and with the cursor on the Camera Mode row, a middle row
    /// and the last row, checks that the line has its own area (it covers no row, the heading, the X or the hints), the
    /// cursor's row is in view, and the line's area keeps its place and height. A picture of each (DIR, default
    /// <c>ops-layout</c> under the data folder). The owner's bug, 2026-12-06: the line drew over the last rows.
    /// Any step without progress for 5 s fails at once.
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class OpsLayoutTest : MonoBehaviour
    {
        private const string Name = "selftest-operations-layout";
        private readonly SelfTestInput _input = new SelfTestInput();
        private bool _finish, _failed;
        private string _where = "starting";
        private int _progressVersion;
        private bool _progressSeen;
        private string _dir = "";
        private Rect _saidAt;
        private readonly SelfTestProgress _stall = new("OpsLayout");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag(Name)) new GameObject("Operations layout check").AddComponent<OpsLayoutTest>();
        }

        private void Start()
        {
            SelfTestInput.ApplyFrameCap(60);
            string dir = GameSettings.Arg("ops-layout-dir") ?? "ops-layout";
            _dir = Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir);
            Directory.CreateDirectory(_dir);
            StartCoroutine(Run());
            StartCoroutine(Watch());
        }

        private void OnDestroy() => _input.Dispose();

        private void Progress(string where) { _where = where; _progressVersion++; _progressSeen = true; }

        private IEnumerator Watch()
        {
            while (!_finish)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                bool stalled = _progressSeen
                    ? _stall.Check(now, _where, _progressVersion, "the operations-layout step to advance")
                    : _stall.Check(now, "boot", 0, SelfTestProgress.BootStallSeconds, "the developer save and the field");
                if (stalled) { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
        }

        private static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

        private void Verdict(bool ok, string what)
        {
            Debug.Log($"ffx selftest operations-layout: {(ok ? "ok  " : "FAIL")} {what}");
            if (!ok) _failed = true;
        }

        private IEnumerator Run()
        {
            _where = "waiting for the developer save in the field";
            double settleFrom = -1;
            while (!_finish)
            {
                var s = GameHost.Instance?.View.Current;
                bool ready = s != null && s.World.PlayerControl && !s.World.Battle && OperationsMenu.Instance != null
                    && CameraModes.Instance != null && UI.Ui.Instance?.Pause.Warm == true;
                if (ready && settleFrom < 0) settleFrom = Time.realtimeSinceStartupAsDouble;
                if (!ready) settleFrom = -1;
                if (settleFrom >= 0 && Time.realtimeSinceStartupAsDouble - settleFrom > 1.5) break;
                yield return null;
            }
            if (_finish) yield break;
            var menu = OperationsMenu.Instance!;
            Progress("in the field");
            Debug.Log($"ffx selftest operations-layout: {Screen.width}x{Screen.height}, look {(Looks.LiveLook.Classic ? "Classic" : "Remastered")}");
            CameraModes.Instance!.Ask(CameraMode.Third);
            yield return _input.WaitUntil(() => !string.IsNullOrEmpty(OperationRows.Said), 2.0, () => Progress("waiting for Third person line"));
            yield return _input.DoubleTapAndWait(Key.Backslash, () => OperationsMenu.Open, 5.0, onFrame: () => Progress("opening operations menu"));
            Verdict(OperationsMenu.Open, "a double tap of \\ opened the menu");
            if (!OperationsMenu.Open) { Finish(false, "the menu did not open"); yield break; }
            Progress("menu open");
            int rows = OperationRows.Rows.Count;
            int mode = -1, load = -1;
            for (int i = 0; i < rows; i++)
            {
                if (OperationRows.Rows[i].Section == "Camera" && OperationRows.Rows[i].Name == "Mode") mode = i;
                if (OperationRows.Rows[i].Name == "Load") load = i;
            }
            Debug.Log($"ffx selftest operations-layout: {rows} rows; said \"{OperationRows.Said}\"");
            var stops = new[] { ("camera-mode", mode < 0 ? 0 : mode), ("load", load < 0 ? rows / 2 : load), ("bottom", rows - 1) };
            bool first = true;
            foreach (var (tag, row) in stops)
            {
                int guard = rows + 2;
                while (menu.Cursor != row && guard-- > 0)
                {
                    int before = menu.Cursor;
                    yield return _input.TapAndWait(menu.Cursor < row ? Key.DownArrow : Key.UpArrow,
                        () => menu.Cursor != before, 1.0,
                        onFrame: () => Progress($"moving the cursor to {tag} (row {row}, at {menu.Cursor})"));
                    Progress($"moving the cursor to {tag} (row {row}, at {menu.Cursor})");
                }
                Verdict(menu.Cursor == row, $"{tag}: the cursor reached row {row} ({menu.Cursor})");
                yield return Frames(6); // the layout and a scroll settle
                Check(tag, row, first);
                first = false;
                string file = Path.Combine(_dir, $"{tag}-{Screen.width}x{Screen.height}-{(Looks.LiveLook.Classic ? "classic" : "remastered")}.png");
                yield return Picture(file);
                Progress($"{tag} taken");
            }
            Finish(!_failed, _failed ? "a layout check failed (see the FAIL lines)" : "the line under the rows has its own area at every stop");
        }

        /// <summary>A picture at the end of a frame; a hidden run's first read-backs can be blank, so it retries those.</summary>
        private IEnumerator Picture(string file)
        {
            double luma = 0;
            for (int attempt = 0; attempt < 6; attempt++)
            {
                yield return new WaitForEndOfFrame();
                var shot = ScreenCapture.CaptureScreenshotAsTexture();
                var px = shot.GetPixels32();
                long sum = 0; int n = 0;
                for (int i = 0; i < px.Length; i += System.Math.Max(1, px.Length / 4096)) { sum += px[i].r + px[i].g + px[i].b; n++; }
                luma = n > 0 ? sum / (n * 3.0) : 0;
                if (luma >= 5 || attempt == 5) File.WriteAllBytes(file, shot.EncodeToPNG());
                Destroy(shot);
                if (luma >= 5) break;
                Progress($"picture {Path.GetFileName(file)} blank, retrying");
                yield return Frames(10);
            }
            Verdict(luma >= 5, string.Format(CultureInfo.InvariantCulture, "picture {0} (mean luma {1:F1})", file, luma));
        }

        private static string R(Rect r) => string.Format(CultureInfo.InvariantCulture, "({0:F0},{1:F0} {2:F0}x{3:F0})", r.x, r.y, r.width, r.height);

        private static bool Overlap(Rect a, Rect b) => a.width > 0 && a.height > 0 && b.width > 0 && b.height > 0
            && a.xMin < b.xMax - .5f && b.xMin < a.xMax - .5f && a.yMin < b.yMax - .5f && b.yMin < a.yMax - .5f;

        private void Check(string tag, int cursor, bool first)
        {
            var layer = UI.Ui.Instance!.GetComponent<UIDocument>().rootVisualElement.Q("operations-layer");
            var box = layer?.Q("operations-menu");
            var rowsRoot = layer?.Q("operations-rows");
            var heading = box?.Q<Label>(className: "pc-heading");
            var help = box?.Q<Label>(className: "pc-help");
            var x = box?.Q<Button>("operations-close");
            // the line: named since lane ops-help; before, the content's last label after the rows
            var said = box?.Q<Label>("operations-said") ?? (rowsRoot?.parent is { } c ? System.Linq.Enumerable.LastOrDefault(System.Linq.Enumerable.OfType<Label>(c.Children())) : null);
            var scroll = box?.Q<ScrollView>();
            if (box == null || rowsRoot == null || said == null || help == null || heading == null || x == null)
            {
                Verdict(false, $"{tag}: the menu's parts were not found");
                return;
            }
            Rect s = said.worldBound, b = box.worldBound;
            // the rows as drawn: clipped to the scroll view's viewport when there is one
            Rect view = scroll != null ? scroll.contentViewport.worldBound : b;
            Debug.Log($"ffx selftest operations-layout: {tag}: box {R(b)} said {R(s)} view {R(view)} help {R(help.worldBound)} scroll {(scroll != null ? "yes" : "no")}");
            int covered = 0;
            for (int i = 0; i < rowsRoot.childCount; i++)
            {
                var r = rowsRoot[i].worldBound;
                Rect shown = Rect.MinMaxRect(Mathf.Max(r.xMin, view.xMin), Mathf.Max(r.yMin, view.yMin), Mathf.Min(r.xMax, view.xMax), Mathf.Min(r.yMax, view.yMax));
                if (Overlap(shown, s)) covered++;
            }
            Verdict(covered == 0, $"{tag}: the line covers no row ({covered} covered)");
            Verdict(!Overlap(s, heading.worldBound) && !Overlap(s, x.worldBound) && !Overlap(s, help.worldBound),
                $"{tag}: the line is clear of the heading, the X and the hints");
            Verdict(s.yMax <= help.worldBound.yMin + .5f && help.worldBound.yMax <= b.yMax + .5f, $"{tag}: the line and the hints are inside the box");
            var cur = rowsRoot[cursor].worldBound;
            Verdict(cur.yMin >= view.yMin - .5f && cur.yMax <= view.yMax + .5f && cur.yMax <= s.yMin + .5f, $"{tag}: the cursor's row {R(cur)} is in view");
            Verdict(said.text.Length > 0 && s.height >= said.resolvedStyle.fontSize * 2.5f, $"{tag}: the line has room for its text ({s.height:F0} px)");
            if (first) _saidAt = s;
            else Verdict(Mathf.Abs(s.y - _saidAt.y) < .5f && Mathf.Abs(s.height - _saidAt.height) < .5f,
                $"{tag}: the line kept its place and height ({R(_saidAt)} → {R(s)})");
        }

        private void Finish(bool pass, string why)
        {
            if (_finish) return;
            _finish = true;
            CameraModes.Instance?.Ask(CameraMode.Game);
            _input.Dispose();
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} ({Name}: {why})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForSecondsRealtime(1f); // the last picture is written
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
