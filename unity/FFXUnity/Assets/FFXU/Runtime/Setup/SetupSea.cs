#nullable enable
using System;
using System.IO;
using UnityEngine;

namespace FFXU.Runtime.Setup
{
    /// <summary>
    /// The welcome's sea: the shader (<c>Resources/SetupSea.shader</c>) on its own clock (<c>_SeaTime</c>), and its
    /// baked stills, the same shader at time 0 at 16:9 (<c>SetupSeaStill</c>, 640x360) and 21:9
    /// (<c>SetupSeaStillWide</c>, 840x360). Until the live sea's first frame the welcome shows the still nearer the
    /// window's aspect, cropped to it (never stretched), then fades to the live sea, which starts at time 0: the
    /// same picture, so nothing pops.
    /// </summary>
    public static class SetupSea
    {
        public const int Height = 360;
        public const string Still = "SetupSeaStill", WideStill = "SetupSeaStillWide";
        /// <summary>The stills' aspects: 16:9 and 21:9 (840x360 is 7:3, the 2560x1080 screens' 64:27 rounded).</summary>
        public static readonly (string Name, int Width)[] Stills = { (Still, 640), (WideStill, 840) };
        private static readonly int AspectId = Shader.PropertyToID("_Aspect"), TimeId = Shader.PropertyToID("_SeaTime");

        /// <summary>The still for a window of <paramref name="aspect"/> (width / height): the one whose aspect is nearer.</summary>
        public static string StillFor(float aspect)
        {
            float wide = Stills[1].Width / (float)Height, normal = Stills[0].Width / (float)Height;
            return Mathf.Abs(Mathf.Log(aspect / wide)) < Mathf.Abs(Mathf.Log(aspect / normal)) ? WideStill : Still;
        }

        /// <summary>
        /// The part of a still of <paramref name="stillAspect"/> that a window of <paramref name="aspect"/> shows, as
        /// a UV rect: the full height and a centred slice of the width when the window is narrower, else the full
        /// width and a centred band of the height.
        /// </summary>
        public static Rect Crop(float stillAspect, float aspect)
        {
            if (aspect <= stillAspect) { float w = aspect / stillAspect; return new Rect((1 - w) / 2, 0, w, 1); }
            float h = stillAspect / aspect;
            return new Rect(0, (1 - h) / 2, 1, h);
        }

        /// <summary>Draws the sea at <paramref name="time"/> seconds for a window of <paramref name="aspect"/> into <paramref name="target"/>.</summary>
        public static void Draw(Material sea, RenderTexture target, float aspect, float time)
        {
            sea.SetFloat(AspectId, aspect);
            sea.SetFloat(TimeId, time);
            Graphics.Blit(null, target, sea);
        }

        /// <summary>
        /// Renders both stills (time 0) as PNGs into <paramref name="folder"/>: the player's <c>--setup-sea-stills=DIR</c>
        /// and the editor's FFXU › Generate setup sea stills. Needs a graphics device.
        /// </summary>
        public static string[] Generate(string folder)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                throw new InvalidOperationException("the sea stills need a graphics device (not -nographics)");
            var shader = Resources.Load<Shader>("SetupSea") ?? throw new InvalidOperationException("SetupSea shader not found");
            var sea = new Material(shader);
            Directory.CreateDirectory(folder);
            var written = new string[Stills.Length];
            try
            {
                for (int i = 0; i < Stills.Length; i++)
                {
                    var (name, width) = Stills[i];
                    var target = RenderTexture.GetTemporary(width, Height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                    var picture = new Texture2D(width, Height, TextureFormat.RGB24, false, false);
                    var active = RenderTexture.active;
                    try
                    {
                        Draw(sea, target, width / (float)Height, 0);
                        RenderTexture.active = target;
                        picture.ReadPixels(new Rect(0, 0, width, Height), 0, 0, false);
                        picture.Apply(false);
                        written[i] = Path.Combine(folder, name + ".png");
                        File.WriteAllBytes(written[i], picture.EncodeToPNG());
                    }
                    finally
                    {
                        RenderTexture.active = active;
                        RenderTexture.ReleaseTemporary(target);
                        UnityEngine.Object.DestroyImmediate(picture);
                    }
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(sea); }
            return written;
        }

        /// <summary>The baked still <paramref name="name"/> against the sea drawn now at time 0, read back from the GPU.</summary>
        private static string Compare(string name, int width)
        {
            if (Resources.Load<Texture2D>(name) is not { } baked) return "no baked still";
            if (baked.width != width || baked.height != Height) return $"baked still is {baked.width}x{baked.height}, not {width}x{Height}";
            var sea = new Material(Resources.Load<Shader>("SetupSea"));
            var live = RenderTexture.GetTemporary(width, Height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var copy = RenderTexture.GetTemporary(width, Height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var a = new Texture2D(width, Height, TextureFormat.RGBA32, false, false);
            var b = new Texture2D(width, Height, TextureFormat.RGBA32, false, false);
            var active = RenderTexture.active;
            try
            {
                Draw(sea, live, width / (float)Height, 0);
                Graphics.Blit(baked, copy);
                RenderTexture.active = live; a.ReadPixels(new Rect(0, 0, width, Height), 0, 0, false);
                RenderTexture.active = copy; b.ReadPixels(new Rect(0, 0, width, Height), 0, 0, false);
                var pa = a.GetPixels32(); var pb = b.GetPixels32();
                int most = 0; long sum = 0;
                for (int i = 0; i < pa.Length; i++)
                {
                    int d = Math.Max(Math.Abs(pa[i].r - pb[i].r), Math.Max(Math.Abs(pa[i].g - pb[i].g), Math.Abs(pa[i].b - pb[i].b)));
                    most = Math.Max(most, d); sum += d;
                }
                return $"largest channel difference {most}/255, mean {sum / (double)pa.Length:F3}";
            }
            finally
            {
                RenderTexture.active = active;
                RenderTexture.ReleaseTemporary(live); RenderTexture.ReleaseTemporary(copy);
                UnityEngine.Object.Destroy(a); UnityEngine.Object.Destroy(b); UnityEngine.Object.Destroy(sea);
            }
        }

        /// <summary>
        /// <c>--setup-sea-stills=DIR</c>: renders the stills into DIR on the first frame and ends the player (0 when
        /// both were written). Copy them over <c>Resources/SetupSeaStill*.png</c> to update the baked ones.
        /// </summary>
        private sealed class Generator : MonoBehaviour
        {
            [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
            private static void Install()
            {
                if (GameSettings.Arg("setup-sea-stills") is { Length: > 0 }) new GameObject("FFXU sea stills").AddComponent<Generator>();
            }

            private System.Collections.IEnumerator Start()
            {
                yield return new WaitForEndOfFrame();
                int code = 1;
                try
                {
                    foreach (var file in Generate(Path.GetFullPath(GameSettings.Arg("setup-sea-stills")!))) Debug.Log($"FFXU setup: sea still {file}");
                    code = 0;
                    // the proof that the baked stills are the live sea's first frame: each against a fresh render
                    foreach (var (name, width) in Stills) Debug.Log($"FFXU setup: sea still {name} against the live sea at time 0: {Compare(name, width)}");
                }
                catch (Exception e) { Debug.LogError($"FFXU setup: sea stills failed: {e.Message}"); }
                SelfTestExit.Quit(code);
            }
        }
    }
}
