// FFXU (lane R1, fx-remaster; R1b pyreflies): a developer's sandbox for the Smoke pyreflies: no game, one death replayed.
using System.Collections;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Effects.Remaster
{
    /// <summary>
    /// <c>--no-game --fx-sandbox --fx-sandbox-smoke</c>, a developer's flag only (nothing in the settings or the
    /// menus): no game is started; a dark backdrop, a fixed camera and a fiend's death replayed with the Smoke
    /// pyreflies (<see cref="PyreSmoke"/>), so a look can be tried in a run of about a minute. The camera draws into a
    /// target of <c>--fx-sandbox-size=WxH</c> (default 1920x1080) that holds display values, as the game's does,
    /// whatever the window's size. The sandbox keeps its own clock: <c>--fx-sandbox-clip=N</c> writes N pictures
    /// (into <c>--shot-dir</c>), one 60th of a second of effect time apart however slowly the frames come; encode
    /// them at 60 fps for real speed. <c>--fx-sandbox-bursts=K</c> (default 1): K deaths side by side, each a
    /// little later than the last. <c>--fx-sandbox-depth=D</c>: the camera's distance (default 80).
    /// <c>--fx-sandbox-radius=R</c>: the body radius (default 9; 0.5-200), which sets the fly count as a real
    /// fiend's body does. <c>--fx-sandbox-follow=K</c>: logs light K's place in
    /// each picture, for a crop that follows it. The run ends by
    /// itself (exit 0, or 1 if nothing was drawn).
    /// </summary>
    internal sealed class FxSandbox : MonoBehaviour
    {
        private const string Name = "ffx sandbox";
        private const float Radius = 9f;
        // the underwater fight's water, about: the place the owner compares with (display values)
        private static readonly Color Backdrop = new(0.085f, 0.125f, 0.165f);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("fx-sandbox")) return;
            if (!GameSettings.Flag("no-game")) { Debug.LogError($"{Name}: --fx-sandbox runs only with --no-game"); return; }
            if (!GameSettings.Flag("fx-sandbox-smoke")) { Debug.LogError($"{Name}: only the Smoke pyreflies (--fx-sandbox-smoke) are in the sandbox"); return; }
            new GameObject("FFXU fx sandbox").AddComponent<FxSandbox>();
        }

        private Camera _camera;
        private RenderTexture _target;
        private Texture2D _read;
        private PyreSmoke _fx;
        private int _width = 1920, _height = 1080;
        private readonly int _clip = Mathf.Clamp(GameSettings.Int("fx-sandbox-clip", 0), 0, 900);
        private readonly int _bursts = Mathf.Clamp(GameSettings.Int("fx-sandbox-bursts", 1), 1, PyreSmoke.Bursts);
        private readonly string _dir = GameSettings.Arg("shot-dir");
        private readonly float _depth = Mathf.Clamp(GameSettings.Int("fx-sandbox-depth", 80), 20, 600);
        // --fx-sandbox-follow=K: log light K's place in each picture (pixels from the top left), for a crop that follows it
        private readonly int _follow = GameSettings.Int("fx-sandbox-follow", -1);
        private float _radius = Radius;

        private void Start()
        {
            if (GameSettings.Arg("fx-sandbox-size") is string size)
            {
                var parts = size.Split('x');
                if (parts.Length == 2 && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int w)
                    && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int h) && w >= 64 && h >= 64 && w <= 7680 && h <= 4320)
                { _width = w; _height = h; }
            }
            if (GameSettings.Arg("fx-sandbox-radius") is string radius
                && float.TryParse(radius, NumberStyles.Float, CultureInfo.InvariantCulture, out float r) && r > 0)
                _radius = Mathf.Clamp(r, 0.5f, 200f);
            foreach (var overlay in FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) overlay.enabled = false;
            _camera = Camera.main;
            if (_camera == null) _camera = new GameObject("FFXU sandbox camera").AddComponent<Camera>();
            // as the classic path's camera: display values in an 8-bit UNorm target, no post. The project is linear,
            // so the clear colour is given as the value whose linear form is the backdrop's display value.
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = Backdrop.gamma;
            _camera.allowHDR = false;
            _camera.allowMSAA = false;
            _camera.nearClipPlane = 0.5f;
            _camera.farClipPlane = 1000;
            _camera.fieldOfView = 40;
            _camera.transform.SetPositionAndRotation(new Vector3(0, 0, -_depth), Quaternion.identity);
            var additional = _camera.GetUniversalAdditionalCameraData();
            additional.renderPostProcessing = false;
            _target = new RenderTexture(_width, _height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear) { name = "FFXU sandbox target" };
            _target.Create();
            _camera.targetTexture = _target;
            _read = new Texture2D(_width, _height, TextureFormat.RGB24, false, true);
            PyreSmoke.SandboxCamera = _camera;
            _fx = new PyreSmoke(transform);
            Debug.Log($"{Name}: {_width}x{_height}, depth {_depth}, radius {_radius:F1}, {_bursts} burst(s), clip {_clip} picture(s), "
                + $"{SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType})");
            StartCoroutine(Run());
        }

        private EffectContext Context(float dt) => new(dt, 0, null, _camera, true, null, Matrix4x4.identity);

        private IEnumerator Run()
        {
            yield return null;
            if (!PyreSmoke.Available) { Finish(false, "the PyreSmoke shader is not in this build or does not run here"); yield break; }
            float view = 2f * _depth * Mathf.Tan(_camera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            // the deaths low in the picture, so the lights have room to rise
            for (int k = 0; k < _bursts; k++)
            {
                float x = (k - (_bursts - 1) * 0.5f) * Mathf.Max(Radius, _radius) * 2.6f;
                _fx.Play(new Vector3(x, -0.28f * view, 0), _radius, (uint)(k * 7919 + 20261205), 0, -0.45f * k);
            }
            int n = Mathf.Max(_clip, 1);
            for (int i = 0; i < n; i++)
            {
                _fx.Tick(null, Context(i == 0 ? 0 : 1f / 60));
                yield return new WaitForEndOfFrame();
                if (_follow >= 0 && _fx.Head(0, _follow, out var head))
                {
                    var p = _camera.WorldToScreenPoint(head);
                    Debug.Log($"{Name}: follow {i} {p.x.ToString("F1", CultureInfo.InvariantCulture)} {(_height - p.y).ToString("F1", CultureInfo.InvariantCulture)}");
                }
                Save($"fx-sandbox-{i:000}.png", i / 60f);
            }
            bool drew = _fx.PassFrames > 0;
            Finish(drew, $"own pass drew in {_fx.PassFrames} frame(s) [{_fx.Describe()}]");
        }

        // the target's picture, as it is (display values), to a PNG
        private void Save(string name, float at)
        {
            if (_dir == null) return;
            var was = RenderTexture.active;
            RenderTexture.active = _target;
            _read.ReadPixels(new Rect(0, 0, _width, _height), 0, 0, false);
            RenderTexture.active = was;
            string dir = Path.GetFullPath(_dir);
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, name), _read.EncodeToPNG());
            if (name.EndsWith("0.png", System.StringComparison.Ordinal)) Debug.Log($"{Name}: picture {name} at effect time {at:F4} [{_fx.Describe()}]");
        }

        private void Finish(bool ok, string note)
        {
            Debug.Log($"{Name}: {(ok ? "DONE" : "FAIL")} ({note})");
            SelfTestExit.Quit(ok ? 0 : 1);
        }

        private void OnDestroy()
        {
            PyreSmoke.SandboxCamera = null;
            _fx?.Dispose();
            if (_camera != null) _camera.targetTexture = null;
            if (_target != null) { _target.Release(); Destroy(_target); }
            if (_read != null) Destroy(_read);
        }
    }
}
