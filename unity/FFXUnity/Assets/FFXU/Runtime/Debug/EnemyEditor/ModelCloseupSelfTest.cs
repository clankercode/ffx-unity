// FFXU (lane B174, backfaces): close-up pictures of character models, drawn with every part culling back faces
// (FFXU before lane B174) and with the cull the model was built with (the game's own), side by side.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>
    /// <c>--selftest-model-closeups --closeup-models=c008,m016 [--closeup-shots=DIR] [--closeup-size=N] --devsave=7</c>:
    /// renders each <c>chr/NAME</c> model through the enemy editor's offscreen preview (studio lights, no fog) at four
    /// turns (0, 90, 180, 270 degrees) and writes <c>DIR/NAME.png</c> under the data folder: the top row with every
    /// material at Cull Back, the bottom row with the materials as built. Logs how many materials each model draws
    /// from both sides. Never touches the world's cameras; the model's materials are put back after each model.
    /// </summary>
    [DefaultExecutionOrder(1115)]
    internal sealed class ModelCloseupSelfTest : MonoBehaviour
    {
        private static readonly int CullId = Shader.PropertyToID("_Cull");
        private static readonly float[] Turns = { 0f, 90f, 180f, 270f };
        private static readonly Color32 Gap = new Color32(255, 255, 255, 255);
        private bool _finished;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-model-closeups"))
                new GameObject("Model close-up self-test").AddComponent<ModelCloseupSelfTest>();
        }

        private void Start() => StartCoroutine(Run());

        private static void Say(string msg) => Debug.Log("ffx selftest model-closeups: " + msg);

        private void Finish(bool pass, string reason)
        {
            if (_finished) return;
            _finished = true;
            Say((pass ? "PASS (" : "FAIL (") + reason + ")");
            SelfTestExit.Quit(pass ? 0 : 1);
        }

        private IEnumerator Run()
        {
            var names = (GameSettings.Arg("closeup-models") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (names.Length == 0) { Finish(false, "no --closeup-models"); yield break; }
            string dir = Path.Combine(Paths.Data, GameSettings.Arg("closeup-shots") is { Length: > 0 } d ? d : "closeups");
            int size = Mathf.Clamp(GameSettings.Int("closeup-size", 384), 64, 1024);
            Directory.CreateDirectory(dir);

            double deadline = Time.realtimeSinceStartupAsDouble + 120.0;
            while (StateView3D.Instance?.Library is not { Open: true } && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
            var library = StateView3D.Instance?.Library;
            if (library is not { Open: true }) { Finish(false, "the model library never opened"); yield break; }

            int written = 0;
            var failed = new List<string>();
            using (var preview = new EnemyModelPreview(size))
            {
                foreach (var raw in names)
                {
                    string name = raw.Trim().ToLowerInvariant();
                    preview.SetModel(name);
                    double until = Time.realtimeSinceStartupAsDouble + 30.0;
                    while (!preview.Ready && !preview.Failed && Time.realtimeSinceStartupAsDouble < until)
                    {
                        preview.Tick(0f, library, true);
                        yield return null;
                    }
                    if (!preview.Ready) { failed.Add(name); Say($"{name}: no preview"); continue; }

                    var mats = new List<Material>();
                    var built = new List<float>();
                    int both = 0;
                    for (int i = 0; i < preview.DrawCount; i++)
                    {
                        var m = preview.DrawMaterial(i);
                        if (mats.Contains(m) || !m.HasProperty(CullId)) continue;
                        mats.Add(m);
                        built.Add(m.GetFloat(CullId));
                        if ((CullMode)(int)m.GetFloat(CullId) == CullMode.Off) both++;
                    }
                    Say($"{name}: {mats.Count} materials, {both} drawn from both sides");

                    var sheet = new Texture2D(size * Turns.Length + Turns.Length - 1, size * 2 + 1, TextureFormat.RGBA32, false);
                    var fill = new Color32[sheet.width * sheet.height];
                    for (int i = 0; i < fill.Length; i++) fill[i] = Gap;
                    sheet.SetPixels32(fill);
                    for (int row = 0; row < 2; row++)
                    {
                        // row 0 (top of the picture): every material culls back faces; row 1: as built
                        for (int i = 0; i < mats.Count; i++) mats[i].SetFloat(CullId, row == 0 ? (float)CullMode.Back : built[i]);
                        for (int t = 0; t < Turns.Length; t++)
                        {
                            preview.TurnTo(Turns[t]);
                            int asked = Time.frameCount;
                            until = Time.realtimeSinceStartupAsDouble + 5.0;
                            while (preview.DrawnFrame <= asked && Time.realtimeSinceStartupAsDouble < until)
                            {
                                preview.Tick(0f, library, true);
                                yield return null;
                            }
                            if (preview.Texture is { } rt) Copy(rt, sheet, t * (size + 1), row == 0 ? size + 1 : 0);
                        }
                    }
                    for (int i = 0; i < mats.Count; i++) mats[i].SetFloat(CullId, built[i]);
                    sheet.Apply(false, false);
                    File.WriteAllBytes(Path.Combine(dir, name + ".png"), sheet.EncodeToPNG());
                    Destroy(sheet);
                    written++;
                    Say($"{name}: wrote {name}.png");
                }
            }
            if (failed.Count > 0) Finish(false, $"{written} written, no preview for {string.Join(",", failed)}");
            else Finish(true, $"{written} models");
        }

        /// <summary>Copies the preview (linear colour, MSAA resolved) into the sheet at (x, y) as sRGB bytes.</summary>
        private static void Copy(RenderTexture rt, Texture2D sheet, int x, int y)
        {
            var tmp = RenderTexture.GetTemporary(rt.width, rt.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(rt, tmp);
            var prev = RenderTexture.active;
            RenderTexture.active = tmp;
            sheet.ReadPixels(new Rect(0, 0, rt.width, rt.height), x, y, false);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(tmp);
        }
    }
}
