#nullable enable
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// End-to-end Esc › Rename characters self-check (lane B263):
    /// <c>--selftest-char-rename --devsave=N [--rename-shots=DIR] [--rename-name=NAME]</c>.
    /// <para>
    /// Opens Esc › Rename characters from field control, waits for the catalog to load, renames row 0 (Tidus) through
    /// the real manual rename modal so the custom-name subtitle (<c>Default: Tidus</c>) is visible beside the name,
    /// verifies row alignment geometry and the "Show all" toggle (all 18 targets), captures pictures in both Remastered
    /// and Classic looks, and closes cleanly back to field control. Enforces a 5 s stall guard on every step.
    /// </para>
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class CharacterRenameSelfTest : MonoBehaviour
    {
        private const double StallSeconds = 5.0;

        private string? _shotsDir;
        private string _customName = "Ace";
        private bool _done;
        private int _waitSerial;
        private readonly SelfTestProgress _stall = new("CharacterRename");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-char-rename") || GameSettings.Arg("selftest-char-rename") != null)
                new GameObject("Character rename self-check").AddComponent<CharacterRenameSelfTest>();
        }

        private void Awake()
        {
            string? raw = GameSettings.Arg("rename-shots");
            _shotsDir = string.IsNullOrEmpty(raw) ? null : Path.IsPathRooted(raw) ? raw : Path.Combine(Paths.Data, raw);
            string? nameArg = GameSettings.Arg("rename-name");
            if (!string.IsNullOrEmpty(nameArg)) _customName = nameArg!;
        }

        private IEnumerator Start()
        {
            GameHost? host = null;
            Ui? ui = null;
            while (true)
            {
                host = GameHost.Instance;
                ui = Ui.Instance;
                if (host != null && host.Started && host.Game != null && ui != null
                    && host.View.Current is { } s && s.Save.Valid && s.World.PlayerControl
                    && !s.World.Battle && !s.World.MapLoading && !s.World.Fading
                    && s.Menus.MainMask == 0 && !s.Menus.EscMenu && ui.Pause.Warm)
                {
                    break;
                }
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, "boot", 0, SelfTestProgress.BootStallSeconds, "field control and warm Esc menu"))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
            yield return WaitSeconds(0.5);

            var game = host!.Game!;
            var s0 = host.View.Current!;
            Debug.Log($"ffx selftest char-rename: field ready map={s0.World.Map} level={s0.World.Level} screen={Screen.width}x{Screen.height}");

            // Open Esc menu -> Rename characters.
            ui!.Pause.Open(host, game, false);
            yield return WaitUntil(() => ui.Pause.Blocking && ui.Pause.Screen == "Home", "Esc menu opens");
            if (_done) yield break;
            yield return WaitFrames(4);

            ui.Pause.SelectHome(PauseView.HomeRow.Rename);
            yield return WaitUntil(() => ui.Pause.Screen == "Rename" && ui.CharacterRename.IsOpen, "Rename page opens");
            if (_done) yield break;

            yield return WaitUntil(() => ui.CharacterRename.RowsForTest.Count > 0, "character rename catalog loads");
            if (_done) yield break;
            int joinedCount = ui.CharacterRename.RowsForTest.Count;

            // Verify Show all toggle reaches all 18 targets, then return to Joined view.
            ui.CharacterRename.ToggleShowAllForTest();
            yield return WaitFrames(2);
            int allCount = ui.CharacterRename.RowsForTest.Count;
            if (!ui.CharacterRename.ShowAllForTest || allCount != CharacterRenameModel.CharacterCount)
            {
                Finish(false, $"Show all expected {CharacterRenameModel.CharacterCount} rows, got {allCount} (showAll={ui.CharacterRename.ShowAllForTest})");
                yield break;
            }
            ui.CharacterRename.ToggleShowAllForTest();
            yield return WaitFrames(2);
            if (ui.CharacterRename.ShowAllForTest || ui.CharacterRename.RowsForTest.Count != joinedCount)
            {
                Finish(false, $"Joined toggle expected {joinedCount} rows, got {ui.CharacterRename.RowsForTest.Count}");
                yield break;
            }

            // Rename row 0 through the manual modal so the "Default: <name>" subtitle is rendered next to the name.
            ui.CharacterRename.SelectRowForTest(0);
            yield return WaitUntil(() => ui.NameEntry.Open && ui.NameEntry.ManualOpen, "manual rename modal opens");
            if (_done) yield break;
            yield return WaitFrames(2);

            ui.NameEntry.SetTextForTest(_customName);
            if (!ui.NameEntry.SubmitForTest())
            {
                Finish(false, $"manual rename submit failed: {ui.NameEntry.LastError}");
                yield break;
            }
            yield return WaitUntil(() => !ui.NameEntry.Open && ui.CharacterRename.IsOpen
                && ui.CharacterRename.RowsForTest.Count > 0 && ui.CharacterRename.RowsForTest[0].IsCustom,
                "renamed row updates with subtitle");
            if (_done) yield break;
            yield return WaitFrames(6);

            var row0 = ui.CharacterRename.RowsForTest[0];
            var rowEl = ui.CharacterRename.Q($"char-rename-row-{row0.Target}");
            var leftEl = rowEl?.Q(className: "char-rename-row-left");
            var nameEl = rowEl?.Q<Label>(className: "char-rename-row-name");
            var subEl = rowEl?.Q<Label>(className: "char-rename-row-default");
            if (rowEl == null || leftEl == null || nameEl == null || subEl == null)
            {
                Finish(false, $"missing row 0 elements (row={rowEl != null}, left={leftEl != null}, name={nameEl != null}, sub={subEl != null})");
                yield break;
            }
            Rect lb = leftEl.worldBound, nb = nameEl.worldBound, sb = subEl.worldBound;
            if (nb.width <= 0 || nb.height <= 0 || sb.width <= 0 || sb.height <= 0)
            {
                Finish(false, $"row 0 zero bounds: name={nb} sub={sb}");
                yield break;
            }
            string geom = string.Format(CultureInfo.InvariantCulture,
                "align={0} left=({1:F1},{2:F1} {3:F1}x{4:F1}) name=({5:F1},{6:F1}..{7:F1} h={8:F1}) sub=({9:F1},{10:F1}..{11:F1} h={12:F1}) dyTop={13:F1} dyBot={14:F1}",
                leftEl.resolvedStyle.alignItems,
                lb.x, lb.y, lb.width, lb.height,
                nb.x, nb.y, nb.yMax, nb.height,
                sb.x, sb.y, sb.yMax, sb.height,
                sb.y - nb.y, sb.yMax - nb.yMax);
            Debug.Log($"ffx selftest char-rename: row0 '{row0.CurrentName}' / '{row0.Subtitle}' {geom}");
            // B259's rule (.char-rename-row-left align-items: flex-end) sets the subtitle on the name's bottom line;
            // fail when the two bottoms part by more than a pixel (review of B263: the check only logged them).
            if (Mathf.Abs(sb.yMax - nb.yMax) > 1f)
            {
                Finish(false, $"subtitle not on the name's bottom line: {geom}");
                yield break;
            }

            // Capture pictures in both looks (Remastered and Classic). Close/reopen Esc around the look switch so
            // PcMenuBackdrop captures the new look's live 3D frame behind the rename panel as well.
            bool savedClassic = LiveLook.Classic;
            if (_shotsDir != null)
            {
                if (LiveLook.Classic)
                {
                    ui.CharacterRename.GoBack();
                    yield return WaitUntil(() => !ui.CharacterRename.IsOpen && ui.Pause.Screen == "Home", "close Rename for Remastered look");
                    if (_done) yield break;
                    ui.Pause.Resume();
                    yield return WaitUntil(() => !ui.Pause.Blocking, "resume for Remastered look");
                    if (_done) yield break;
                    LiveLook.Set(false, "char-rename selftest");
                    yield return WaitFrames(8);
                    yield return WaitSeconds(0.2);
                    ui.Pause.Open(host, game, false);
                    yield return WaitUntil(() => ui.Pause.Blocking && ui.Pause.Screen == "Home", "reopen Esc in Remastered");
                    if (_done) yield break;
                    yield return WaitFrames(4);
                    ui.Pause.SelectHome(PauseView.HomeRow.Rename);
                    yield return WaitUntil(() => ui.Pause.Screen == "Rename" && ui.CharacterRename.IsOpen && ui.CharacterRename.RowsForTest.Count > 0, "reopen Rename in Remastered");
                    if (_done) yield break;
                }
                yield return WaitFrames(6);
                yield return WaitSeconds(0.2);
                yield return Capture($"char-rename-{Screen.width}x{Screen.height}-remastered.png");

                // Switch to Classic with fresh backdrop.
                ui.CharacterRename.GoBack();
                yield return WaitUntil(() => !ui.CharacterRename.IsOpen && ui.Pause.Screen == "Home", "close Rename for Classic look");
                if (_done) yield break;
                ui.Pause.Resume();
                yield return WaitUntil(() => !ui.Pause.Blocking, "resume for Classic look");
                if (_done) yield break;

                LiveLook.Set(true, "char-rename selftest");
                yield return WaitFrames(10);
                yield return WaitSeconds(0.25);

                ui.Pause.Open(host, game, false);
                yield return WaitUntil(() => ui.Pause.Blocking && ui.Pause.Screen == "Home", "reopen Esc in Classic");
                if (_done) yield break;
                yield return WaitFrames(4);
                ui.Pause.SelectHome(PauseView.HomeRow.Rename);
                yield return WaitUntil(() => ui.Pause.Screen == "Rename" && ui.CharacterRename.IsOpen && ui.CharacterRename.RowsForTest.Count > 0, "reopen Rename in Classic");
                if (_done) yield break;
                yield return WaitFrames(6);
                yield return WaitSeconds(0.2);
                yield return Capture($"char-rename-{Screen.width}x{Screen.height}-classic.png");

                LiveLook.Set(savedClassic, "char-rename selftest restore");
            }

            // Close Rename page -> Home -> Resume.
            ui.CharacterRename.GoBack();
            yield return WaitUntil(() => !ui.CharacterRename.IsOpen && ui.Pause.Screen == "Home", "Rename page closes to Home");
            if (_done) yield break;

            ui.Pause.Resume();
            yield return WaitUntil(() => !ui.Pause.Blocking, "Esc menu resumes");
            if (_done) yield break;

            Finish(true, $"screen={Screen.width}x{Screen.height} joined={joinedCount} all={allCount} {geom}");
        }

        private IEnumerator Capture(string fileName)
        {
            string path = Path.Combine(_shotsDir!, fileName);
            yield return new WaitForEndOfFrame();
            Texture2D? tex = null, rgb = null;
            try
            {
                Directory.CreateDirectory(_shotsDir!);
                tex = ScreenCapture.CaptureScreenshotAsTexture();
                rgb = new Texture2D(tex.width, tex.height, TextureFormat.RGB24, false);
                rgb.SetPixels32(tex.GetPixels32());
                rgb.Apply();
                File.WriteAllBytes(path, rgb.EncodeToPNG());
                Debug.Log($"ffx selftest char-rename: picture {path}");
            }
            finally
            {
                if (tex != null) Destroy(tex);
                if (rgb != null) Destroy(rgb);
            }
        }

        private IEnumerator WaitUntil(Func<bool> predicate, string step)
        {
            int serial = ++_waitSerial;
            while (!predicate())
            {
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, step, serial, StallSeconds, () =>
                {
                    var u = Ui.Instance;
                    return $"{step} (pause={u?.Pause?.Screen} blocking={u?.Pause?.Blocking} rename={u?.CharacterRename?.IsOpen} rows={u?.CharacterRename?.RowsForTest.Count} modal={u?.NameEntry?.Open})";
                }))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
        }

        private static IEnumerator WaitFrames(int count)
        {
            for (int i = 0; i < count; i++) yield return null;
        }

        private static IEnumerator WaitSeconds(double seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < until) yield return null;
        }

        private void Finish(bool pass, string note)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest char-rename: {(pass ? "PASS" : "FAIL")} ({note})");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
