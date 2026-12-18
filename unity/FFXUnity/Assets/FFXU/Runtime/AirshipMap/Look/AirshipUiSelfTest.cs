// FFXU (lane B463b round 2, airship-map-design): the round-2 pictures (--selftest-airship-ui). Boots a field save,
// jumps to the NavMap room (382), and shoots the game's own screen, then the same view with the game's overlay off
// (the "FfxuUiOverlay" pass of the room's 2D layers, which only ClassicPost's UI overlay pass draws) and its HELP line
// (message window 1) hidden: the bare 3D world map our UI goes over. It logs where the four still places and the game's
// route arrow (f176) project through the game's own camera and marks them on a third picture, so the projection is
// checked by eye. Pictures go to --airship-ui-shots=DIR in the run's own folder; nothing read from the game is kept
// anywhere else.
#nullable enable
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using FFXU.Runtime.AirshipMap;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.AirshipMapLooks
{
    [DefaultExecutionOrder(1131)]
    internal sealed class AirshipUiSelfTest : MonoBehaviour
    {
        /// <summary>The places every take shows: Besaid Falls, Sanubia Sands, Mi'ihen Ruins, Omega Ruins (bits).</summary>
        internal static readonly int[] PlaceBits = { 7, 10, 8, 2 };

        private bool _finished, _bare;
        private string? _exception;
        private PanelSettings? _settings;
        private VisualElement? _marks;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-airship-ui"))
                new GameObject("Airship UI self-test").AddComponent<AirshipUiSelfTest>();
        }

        private void Start()
        {
            Application.logMessageReceived += OnLog;
            StartCoroutine(Run());
        }

        private void OnDestroy()
        {
            Application.logMessageReceived -= OnLog;
            if (_settings != null) Destroy(_settings);
        }

        private void OnLog(string message, string stack, LogType type)
        {
            if (_finished || _exception != null || type != LogType.Exception) return;
            if (stack.Contains("AirshipUi") || stack.Contains("AirshipMapLooks")) _exception = message;
        }

        private void Update()
        {
            if (_exception != null && !_finished) Finish(false, "exception: " + _exception);
        }

        // After Ui (100, which shows or hides the game's message windows) and the camera's pose (100-120): every frame
        // the overlay stays off and window 1 hidden, whatever re-applied them this frame.
        private void LateUpdate()
        {
            if (_bare) ApplyBare(true);
        }

        private static void Say(string what) => Debug.Log("ffx selftest airship-ui: " + what);

        private static double Now => Time.realtimeSinceStartupAsDouble;

        private IEnumerator Pause(double seconds)
        {
            double until = Now + seconds;
            while (Now < until) yield return null;
        }

        private static bool Ready() =>
            GameHost.Instance is { Started: true } host && !host.StartupPackPending && host.View.Current is { } s
            && s.World.PlayerControl && !s.World.Battle && !s.World.MapChange;

        private IEnumerator Run()
        {
            double deadline = Now + GameSettings.Int("selftest-timeout", 150);
            double readySince = -1;
            while (true)
            {
                if (Now > deadline) { Finish(false, "the field with player control never came"); yield break; }
                if (GameHost.Instance is { Error: { Length: > 0 } error }) { Finish(false, "the game failed: " + error); yield break; }
                if (Ready()) { if (readySince < 0) readySince = Now; } else readySince = -1;
                if (readySince >= 0 && Now - readySince > 1.2) break;
                yield return null;
            }

            int map = AirshipMapData.NavMapRoom;
            var game = GameHost.Instance!.Game!;
            if (!game.RequestMapJump(map, 0)) { Finish(false, $"jump to {map} refused: {game.LastError}"); yield break; }
            double settledSince = -1, warpDeadline = Now + 60.0;
            while (true)
            {
                if (Now > warpDeadline) { Finish(false, $"map {map} never settled after the jump"); yield break; }
                var cur = GameHost.Instance.View.Current;
                var stage = StateView3D.Instance;
                bool there = cur != null && cur.World.Map == map && !cur.World.MapChange && !cur.World.SceneLoading
                    && stage != null && stage.MapLevel == cur.World.Level && stage.ModelsPending == 0;
                if (there) { if (settledSince < 0) settledSince = Now; } else settledSince = -1;
                if (settledSince >= 0 && Now - settledSince > 2.0) break;
                yield return null;
            }

            HideOverlays();
            string? shots = GameSettings.Arg("airship-ui-shots") is { Length: > 0 } d
                ? (Path.IsPathRooted(d) ? d : Path.Combine(Paths.Data, d)) : null;
            string size = Screen.width + "x" + Screen.height;
            var view = StateView3D.Instance!;
            Say("layers:\n" + view.MapLayersForChecks.DescribeLayers());
            AirshipMapData.LogParts(view.MapParts);
            LogMessages("game");
            yield return Shot(shots, "game-" + size + ".png");

            _bare = true;
            ApplyBare(true);
            yield return null;
            yield return null;
            LogCamera("bare");
            yield return Shot(shots, "bare-" + size + ".png");

            // the game's camera orbits: two seconds later, the same view moved on
            yield return Pause(2.0);
            LogCamera("bare+2s");
            yield return Shot(shots, "bare-later-" + size + ".png");

            // where the places and the arrow project through the game's camera, marked on the bare map
            BuildMarks();
            yield return null;
            PlaceMarks();
            yield return null;
            PlaceMarks();
            yield return Shot(shots, "marks-" + size + ".png");

            // the camera with the game paused: held (stills) or still turning (our own motion only)
            if (GameHost.Instance is { } host)
            {
                host.HoldPause(this, true);
                yield return Pause(0.5);
                LogCamera("paused");
                yield return Pause(1.0);
                LogCamera("paused+1s");
                host.HoldPause(this, false);
            }

            _bare = false;
            ApplyBare(false);
            Finish(true, "bare map drawn at " + size);
        }

        /// <summary>The game's NavMap overlay off (its layers' UI overlay pass) and its HELP line (window 1) hidden, or
        /// both back.</summary>
        private static void ApplyBare(bool bare)
        {
            var view = StateView3D.Instance;
            if (view != null)
                foreach (var m in view.MapLayersForChecks.LayerMaterials())
                    if (m.GetShaderPassEnabled(ClassicMaterials.UiOverlayPassName) == bare)
                        m.SetShaderPassEnabled(ClassicMaterials.UiOverlayPassName, !bare);
            var root = Ui.Instance != null ? Ui.Instance.GetComponent<UIDocument>()?.rootVisualElement : null;
            var help = root?.Q("message-1");
            if (help != null) help.style.visibility = bare ? Visibility.Hidden : StyleKeyword.Null;
        }

        private static void LogMessages(string when)
        {
            if (GameHost.Instance?.View.Current is not { } s) return;
            foreach (var m in s.Messages)
                Say(string.Format(CultureInfo.InvariantCulture, "{0}: message window {1} state {2} at ({3},{4}) mode 0x{5:x2}",
                    when, m.Window, m.State, m.X, m.Y, m.Mode));
        }

        private static void LogCamera(string when)
        {
            var cam = StateView3D.ClassicCamera;
            if (cam == null) { Say(when + ": no game camera"); return; }
            var t = cam.transform;
            Say(string.Format(CultureInfo.InvariantCulture,
                "{0}: camera pos=({1:F2},{2:F2},{3:F2}) euler=({4:F2},{5:F2},{6:F2}) fov={7:F2} rect={8} pixels={9}x{10} target={11}",
                when, t.position.x, t.position.y, t.position.z, t.eulerAngles.x, t.eulerAngles.y, t.eulerAngles.z,
                cam.fieldOfView, cam.rect, cam.pixelWidth, cam.pixelHeight,
                cam.targetTexture != null ? cam.targetTexture.width + "x" + cam.targetTexture.height : "screen"));
        }

        /// <summary>A world point's screen position (top-left origin, pixels) through the game's camera, from its
        /// viewport point so an upscaler's smaller target maps to the whole screen.</summary>
        internal static bool ToScreen(Camera cam, Vector3 world, out Vector2 screen)
        {
            Vector3 v = cam.WorldToViewportPoint(world);
            Rect r = cam.targetTexture != null ? new Rect(0f, 0f, 1f, 1f) : cam.rect;
            screen = new Vector2((r.x + v.x * r.width) * Screen.width, (1f - (r.y + v.y * r.height)) * Screen.height);
            return v.z > 0f;
        }

        /// <summary>A board place's world point: the map's parts are in world space on the board frame (x 0..80,
        /// z -80..0), the land between y 0 and about 2.</summary>
        internal static Vector3 BoardPoint(Vector2 uv, float y) =>
            new Vector3(uv.x * AirshipMapMath.BoardSize, y, uv.y * AirshipMapMath.BoardSize - AirshipMapMath.BoardSize);

        private void BuildMarks()
        {
            _settings = ScriptableObject.CreateInstance<PanelSettings>();
            _settings.hideFlags = HideFlags.DontSave;
            _settings.scaleMode = PanelScaleMode.ConstantPixelSize;
            _settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("GameUiTheme");
            _settings.sortingOrder = 12;
            var doc = gameObject.AddComponent<UIDocument>();
            doc.panelSettings = _settings;
            var root = doc.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            _marks = new VisualElement { name = "airship-ui-marks", pickingMode = PickingMode.Ignore };
            _marks.style.position = Position.Absolute;
            _marks.style.left = 0; _marks.style.top = 0; _marks.style.right = 0; _marks.style.bottom = 0;
            root.Add(_marks);
        }

        private void PlaceMarks()
        {
            if (_marks == null) return;
            _marks.Clear();
            var cam = StateView3D.ClassicCamera;
            if (cam == null) return;
            foreach (int bit in PlaceBits)
            {
                foreach (var fact in AirshipMapData.Destinations)
                {
                    if (fact.Bit != bit || fact.IsPassword) continue;
                    Vector2 uv = AirshipMapMath.SearchToUv(fact.SearchX, fact.SearchY);
                    string name = AirshipMapData.NameForBit?.Invoke(bit) ?? fact.Id;
                    ToScreen(cam, BoardPoint(uv, 0f), out Vector2 low);
                    bool front = ToScreen(cam, BoardPoint(uv, 2f), out Vector2 high);
                    Say(string.Format(CultureInfo.InvariantCulture,
                        "place {0} ({1}) uv=({2:F3},{3:F3}) screen y0=({4:F0},{5:F0}) y2=({6:F0},{7:F0}) front={8}",
                        fact.Id, name, uv.x, uv.y, low.x, low.y, high.x, high.y, front));
                    Mark(low, new Color(1f, 0.3f, 0.2f), name + " (y0)");
                    Mark(high, new Color(1f, 0.85f, 0.2f), "");
                }
            }
            if (GameHost.Instance?.View.Current is { } s && AirshipMapArrowProbe.ArrowAt(s, out Vector3 at))
            {
                Vector3 w = GameStateView.FieldPoint(at);
                ToScreen(cam, w, out Vector2 p);
                Say(string.Format(CultureInfo.InvariantCulture,
                    "arrow f176 field=({0:F1},{1:F1},{2:F1}) world=({3:F2},{4:F2},{5:F2}) screen=({6:F0},{7:F0}) uv=({8:F3},{9:F3})",
                    at.x, at.y, at.z, w.x, w.y, w.z, p.x, p.y, w.x / AirshipMapMath.BoardSize, (w.z + AirshipMapMath.BoardSize) / AirshipMapMath.BoardSize));
                Mark(p, new Color(0.2f, 0.9f, 1f), "arrow");
            }
            else Say("arrow f176: not in the snapshot");
            // the board's corners, to see the frame on the picture
            for (int i = 0; i < 4; i++)
            {
                var uv = new Vector2(i & 1, i >> 1);
                ToScreen(cam, BoardPoint(uv, 0f), out Vector2 c);
                Say(string.Format(CultureInfo.InvariantCulture, "board corner uv=({0},{1}) screen=({2:F0},{3:F0})", uv.x, uv.y, c.x, c.y));
                Mark(c, Color.white, "uv " + uv.x + "," + uv.y);
            }
        }

        private void Mark(Vector2 screen, Color colour, string text)
        {
            var dot = new VisualElement { pickingMode = PickingMode.Ignore };
            dot.style.position = Position.Absolute;
            dot.style.left = screen.x - 5f;
            dot.style.top = screen.y - 5f;
            dot.style.width = 10f;
            dot.style.height = 10f;
            dot.style.backgroundColor = colour;
            _marks!.Add(dot);
            if (text.Length == 0) return;
            var label = new Label(text) { pickingMode = PickingMode.Ignore };
            label.style.position = Position.Absolute;
            label.style.left = screen.x + 9f;
            label.style.top = screen.y - 11f;
            label.style.fontSize = 18f;
            label.style.color = colour;
            label.style.backgroundColor = new Color(0f, 0f, 0f, 0.55f);
            _marks.Add(label);
        }

        /// <summary>The developer overlays (FPS, state, telemetry) would sit over the pictures: off for this run.</summary>
        private static void HideOverlays()
        {
            foreach (var c in FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) c.enabled = false;
            foreach (var c in FindObjectsByType<FpsHud>(FindObjectsSortMode.None)) c.enabled = false;
            foreach (var c in FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) c.enabled = false;
            foreach (var c in FindObjectsByType<FrameTelemetryView>(FindObjectsSortMode.None)) c.enabled = false;
        }

        private IEnumerator Shot(string? dir, string name)
        {
            if (dir == null) yield break;
            Directory.CreateDirectory(dir);
            yield return new WaitForEndOfFrame();
            var rgba = ScreenCapture.CaptureScreenshotAsTexture();
            int w = rgba.width, h = rgba.height;
            var rgb = new Texture2D(w, h, TextureFormat.RGB24, false);
            rgb.SetPixels32(rgba.GetPixels32());
            rgb.Apply();
            string file = Path.Combine(dir, name);
            File.WriteAllBytes(file, rgb.EncodeToPNG());
            Destroy(rgb);
            Destroy(rgba);
            Say($"picture {file} ({w}x{h})");
        }

        private void Finish(bool pass, string detail)
        {
            if (_finished) return;
            _finished = true;
            if (pass) Debug.Log("ffx selftest airship-ui PASS: " + detail);
            else Debug.LogError("ffx selftest airship-ui FAIL: " + detail);
#if !UNITY_EDITOR
            SelfTestExit.Quit(pass ? 0 : 1);
#endif
        }
    }
}
