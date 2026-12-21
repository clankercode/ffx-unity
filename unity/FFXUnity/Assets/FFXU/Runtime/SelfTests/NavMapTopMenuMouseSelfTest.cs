// FFXU (lane B587, airship-game-menu-mouse): the live check of the mouse on the game's airship top menu. It runs with
// --selftest-airship-lang --devsave=108 --airship-top-mouse [--airship-top-clip=DIR] [--airship-shots=DIR]: the language
// check boards the airship and opens the NavMap (map 382), then hands the menu to this check, which drives a virtual
// mouse the way a player does. It hovers Search, Input and List in turn and waits for the game's own cursor (the
// script's v7) to reach each row. It checks the "Right Click: Back" hint shows and covers no game window. It left-clicks
// List and waits for the list to open, then right-clicks and waits for the top menu to come back. Last, it right-clicks
// on the top menu and waits for the game's Cancel to close it. Reaching the menu may take 150 s; each step after fails after 6 s.
#nullable enable
using System;
using System.Collections;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.AirshipMap;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle.Overdrive;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace FFXU.Runtime.SelfTests
{
    [DefaultExecutionOrder(210)]
    internal sealed class NavMapTopMenuMouseSelfTest : MonoBehaviour
    {
        private const double StepLimit = 6.0;
        private const double ReachLimit = 150.0; // boot, boarding and the NavMap before the first step
        private const int ClipMax = 60 * 40;
        /// <summary>The whole run's limit in seconds: the reach, six steps at their limit and the pauses between.</summary>
        private const int RunLimit = 240;

        /// <summary>Whether this check owns the NavMap: the language check stops at the top menu.</summary>
        internal static bool Active { get; private set; }

        private Mouse? _mouse;
        private Vector2 _pointer;
        private bool _done, _clipOn, _clipClosed = true, _stepOk;
        private string? _clipDir, _shotsDir;
        private InputSettings.BackgroundBehavior _prevBackground;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("airship-top-mouse")) return;
            Active = true;
            new GameObject("NavMap top menu mouse check").AddComponent<NavMapTopMenuMouseSelfTest>();
        }

        private void Start()
        {
            _clipDir = Rooted(GameSettings.Arg("airship-top-clip"));
            _shotsDir = Rooted(GameSettings.Arg("airship-shots"));
            // the steps run under SelfTestSteps (B543): a throw is a FAIL line at once, and the run ends within its time
            SelfTestSteps.Start(this, Run(), GameSettings.Int("selftest-timeout", RunLimit), detail => Finish(false, detail));
        }

        private static string? Rooted(string? dir) =>
            string.IsNullOrEmpty(dir) ? null : Path.IsPathRooted(dir) ? dir : Path.Combine(Paths.Data, dir!);

        private static void Say(string what) => Debug.Log("ffx selftest airship-top-mouse: " + what);
        private static double Now => Time.realtimeSinceStartupAsDouble;
        private static string Look => Looks.LiveLook.Classic ? "classic" : "remastered";

        private static Snapshot? Current => GameHost.Instance?.View.Current;

        private static bool ListOpen(Snapshot s)
        {
            if (AirshipMapView.Instance is { IsOpen: true }) return true;
            for (int id = AirshipMapBoardHost.ListLayerFirst; id <= AirshipMapBoardHost.ListLayerLast; id++)
                if (AirshipMapBoardHost.LayerShown(s, id)) return true;
            return false;
        }

        private IEnumerator WaitFor(Func<bool> ok, string what, double limit = StepLimit)
        {
            _stepOk = false;
            double began = Now;
            while (!ok())
            {
                if (Now - began > limit) { Finish(false, "stalled waiting for " + what); yield break; }
                yield return null;
            }
            Say($"{what} after {Now - began:F2}s");
            _stepOk = true;
        }

        /// <summary>The middle of top-menu row <paramref name="row"/> in screen pixels (origin bottom left).</summary>
        private static Vector2 RowCentre(int row)
        {
            float w = Screen.width, h = Screen.height, aspect = MessageView.CurrentWindowAspect();
            float left = MapLayers.UiOverlayViewX(NavMapTopMenuMouse.BandLeft, w, aspect, MapLayers.UiOverlayScaleX,
                MapLayers.UiOverlayLeftDocked);
            float right = MapLayers.UiOverlayViewX(NavMapTopMenuMouse.BandRight, w, aspect, MapLayers.UiOverlayScaleX,
                MapLayers.UiOverlayLeftDocked);
            float top = NavMapTopMenuMouse.ViewY(NavMapTopMenuMouse.BandTop + row * NavMapTopMenuMouse.RowHeight, h, aspect);
            float bottom = NavMapTopMenuMouse.ViewY(NavMapTopMenuMouse.BandTop + (row + 1) * NavMapTopMenuMouse.RowHeight, h,
                aspect);
            return new Vector2((left + right) * 0.5f, h - (top + bottom) * 0.5f);
        }

        private void Queue(Vector2 at, int buttons)
        {
            InputSystem.QueueStateEvent(_mouse!, new MouseState { position = at, delta = at - _pointer, buttons = (ushort)buttons });
            _pointer = at;
        }

        /// <summary>Glides the pointer to <paramref name="to"/> over <paramref name="seconds"/>, as a hand does.</summary>
        private IEnumerator Glide(Vector2 to, float seconds)
        {
            Vector2 from = _pointer;
            double began = Now;
            while (true)
            {
                float t = Mathf.Clamp01((float)((Now - began) / seconds));
                Queue(Vector2.Lerp(from, to, Mathf.SmoothStep(0f, 1f, t)), 0);
                if (t >= 1f) yield break;
                yield return null;
            }
        }

        /// <summary>A press on <paramref name="button"/> (0 left, 1 right) held two frames, then let go.</summary>
        private IEnumerator Click(int button)
        {
            Queue(_pointer, 1 << button);
            yield return null;
            yield return null;
            Queue(_pointer, 0);
            yield return null;
        }

        private static int CursorRow() => NavMapTopMenuMouseHost.ReadGame() is { Active: true } r ? r.Row : -1;

        /// <summary>Fails the run when the hint is shown over any of the game's message windows.</summary>
        private bool HintClear(out string detail)
        {
            detail = "";
            if (Ui.Instance is not { NavMapTopHint: { } hint } ui) { detail = "no hint view"; return false; }
            if (!hint.Visible) { detail = "hint hidden"; return false; }
            Rect h = hint.Bounds;
            for (int id = 0; id < 16; id++)
            {
                if (!ui.Messages.TryWindowPanelRect(id, out var w)) continue;
                if (w.Overlaps(h)) { detail = $"hint {h} covers window {id} {w}"; return false; }
                detail += $" w{id}={w}";
            }
            detail = $"hint {h} clear of{(detail.Length > 0 ? detail : " (no windows)")}";
            return true;
        }

        private IEnumerator Run()
        {
            yield return WaitFor(() => NavMapTopMenuMouseHost.OnTopMenu, "the game's top menu", ReachLimit);
            if (!_stepOk) yield break;

            _prevBackground = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            _mouse = InputSystem.AddDevice<Mouse>();
            _mouse.MakeCurrent();
            _pointer = new Vector2(Screen.width * 0.6f, Screen.height * 0.5f);
            Queue(_pointer, 0);
            if (_clipDir != null) StartCoroutine(Clip(Path.Combine(_clipDir, Look)));
            yield return new WaitForSecondsRealtime(0.5f);
            Say($"look={Look} size={Screen.width}x{Screen.height} cursor={CursorRow()} rows at "
                + $"{RowCentre(0)} {RowCentre(1)} {RowCentre(2)}");

            foreach (int row in new[] { 2, 1, 0 })
            {
                yield return Glide(RowCentre(row), 0.45f);
                yield return WaitFor(() => CursorRow() == row, $"the cursor on row {row} by hover");
                if (!_stepOk) yield break;
                yield return new WaitForSecondsRealtime(0.4f);
            }

            if (!HintClear(out string hintLine)) { Finish(false, hintLine); yield break; }
            Say(hintLine);
            if (_shotsDir != null) yield return Shot(Path.Combine(_shotsDir, $"top-mouse-hover-{Look}.png"));

            yield return Click(0);
            yield return WaitFor(() => Current is { } s && ListOpen(s), "the list opened by a left click on List");
            if (!_stepOk) yield break;
            yield return new WaitForSecondsRealtime(1.2f);

            yield return Click(1);
            yield return WaitFor(() => Current is { } s && !ListOpen(s) && NavMapTopMenuMouseHost.OnTopMenu,
                "the top menu back by a right click on the list");
            if (!_stepOk) yield break;
            yield return new WaitForSecondsRealtime(1.0f);

            yield return Glide(RowCentre(1), 0.35f);
            yield return WaitFor(() => CursorRow() == 1, "the cursor on Input by hover after coming back");
            if (!_stepOk) yield break;
            yield return new WaitForSecondsRealtime(0.5f);

            yield return Click(1);
            yield return WaitFor(() => Current is { } s && !NavMapTopMenuMouse.LayersShowMenu(s),
                "the top menu closed by a right click (the game's Cancel)");
            if (!_stepOk) yield break;
            yield return new WaitForSecondsRealtime(1.0f);
            Finish(true, $"look={Look}: hover walked the cursor 2-1-0, left click opened List, right click came back, "
                + "right click on the top menu cancelled it");
        }

        private IEnumerator Shot(string path)
        {
            yield return new WaitForEndOfFrame();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Destroy(tex);
            Say("shot " + path);
        }

        private IEnumerator Clip(string dir)
        {
            _clipOn = true;
            _clipClosed = false;
            var clip = new FrameClip(dir, ClipMax);
            int wasRate = Application.targetFrameRate, wasVsync = QualitySettings.vSyncCount;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            var end = new WaitForEndOfFrame();
            while (_clipOn && clip.Frames < ClipMax)
            {
                yield return end;
                clip.Frame((uint)Time.frameCount);
                double waitEnd = Now + 5.0;
                while (clip.Pending > 8 && Now < waitEnd) yield return null;
            }
            double drainEnd = Now + 25.0;
            while (clip.Pending > 0 && Now < drainEnd) yield return null;
            clip.Close();
            Application.targetFrameRate = wasRate;
            QualitySettings.vSyncCount = wasVsync;
            Say($"clip {dir}: frames={clip.Frames} skipped={clip.Skipped} refused={clip.Refused}");
            _clipOn = false;
            _clipClosed = true;
        }

        private void Finish(bool pass, string detail)
        {
            if (_done) return;
            _done = true;
            StartCoroutine(End(pass, detail));
        }

        private IEnumerator End(bool pass, string detail)
        {
            Say((pass ? "PASS: " : "FAIL: ") + detail);
            _clipOn = false;
            double drainEnd = Now + 30.0;
            while (!_clipClosed && Now < drainEnd) yield return null; // the clip writes its last frames
            if (_mouse != null) InputSystem.RemoveDevice(_mouse);
            InputSystem.settings.backgroundBehavior = _prevBackground;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
