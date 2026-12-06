// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/TextureFetcher.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: main-thread texture creation from native request results.
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace FFXU.Runtime
{
    internal sealed class TextureFetcher : IDisposable
    {
        private readonly FfxGame _game;
        private readonly Dictionary<long, TaskCompletionSource<TextureResult?>> _waiting = new();
        private readonly Dictionary<string, Task<Texture?>> _cache = new();
        private readonly List<Texture> _textures = new();
        private long _id;
        private bool _disposed;
        private static readonly bool LogTexSizes = GameSettings.Flag("log-tex-sizes");
        public TextureFetcher(FfxGame game) => _game = game;
        internal Task<TextureResult?> Request(string kind, string name, int face)
        {
            if (_disposed || !_game.TextureRequest(++_id, kind, name, face)) return Task.FromResult<TextureResult?>(null);
            var t = new TaskCompletionSource<TextureResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
            _waiting.Add(_id, t);
            return t.Task;
        }
        public void Poll()
        {
            if (_waiting.Count == 0) return;
            foreach (var r in _game.TexturesFinished())
                if (_waiting.Remove(r.id, out var t))
                {
                    if (LogTexSizes && r.found)
                        Debug.Log($"ffxu tex-audit: unity fetcher id={r.id} w={r.width} h={r.height} faces={r.faces}");
                    t.TrySetResult(r.found ? r : null);
                }
        }
        private Task<Texture?> Get(string path)
        {
            if (!_cache.TryGetValue(path, out var t)) _cache[path] = t = Read(path);
            return t;
        }
        private async Task<Texture?> Read(string path)
        {
            var first = await Request("face", path, 0);
            if (first == null || _disposed) return null;
            if (first.faces == 6)
            {
                var tasks = new Task<TextureResult?>[5];
                for (int i = 0; i < tasks.Length; i++) tasks[i] = Request("face", path, i + 1);
                var others = await Task.WhenAll(tasks);
                if (_disposed || Array.Exists(others, x => x == null)) return null;
                // Reflection samples in Unity space. D3D and Unity use the same cube face ordering;
                // reverse the scanlines to Unity's bottom-up pixel convention.
                var cube = new Cubemap(first.width, GraphicsFormat.R8G8B8A8_UNorm, TextureCreationFlags.MipChain);
                for (int i = 0; i < 6; i++)
                {
                    var r = i == 0 ? first : others[i - 1]!;
                    FlipRows(r);
                    cube.SetPixelData(r.Pixels, 0, (CubemapFace)i);
                }
                cube.Apply(true, true);
                _textures.Add(cube);
                return cube;
            }
            FlipRows(first);
            var texture = new Texture2D(first.width, first.height, TextureFormat.RGBA32, true, true);
            texture.SetPixelData(first.Pixels, 0);
            texture.Apply(true, true);
            _textures.Add(texture);
            return texture;
        }
        private static void FlipRows(TextureResult data)
        {
            int stride = data.width * 4;
            var row = new byte[stride];
            for (int y = 0; y < data.height / 2; y++)
            {
                int a = y * stride, b = (data.height - 1 - y) * stride;
                Buffer.BlockCopy(data.Pixels, a, row, 0, stride);
                Buffer.BlockCopy(data.Pixels, b, data.Pixels, a, stride);
                Buffer.BlockCopy(row, 0, data.Pixels, b, stride);
            }
        }
        public async void BindWater(Material m, MaterialExtras x, string level)
        {
            Task<Texture?> Tex(string key) => x.Textures.TryGetValue(key, out var path) ? Get(path) : Task.FromResult<Texture?>(null);
            try
            {
                var t0 = Tex("TextureSampler"); var t1 = Tex("TextureSampler1");
                var n0 = Tex("NormalMapSampler"); var n1 = Tex("NormalMap2Sampler");
                var cube = await Tex("CubeMapSampler");
                if (cube == null && level.StartsWith("/map/", StringComparison.Ordinal))
                {
                    var tasks = new Task<Texture?>[5];
                    for (int i = 0; i < tasks.Length; i++) tasks[i] = Get("PS3Data" + level.TrimEnd('/') + "/tex/reflection" + (i == 0 ? "" : i.ToString()) + ".dds");
                    foreach (var candidate in await Task.WhenAll(tasks)) if (candidate is Cubemap) { cube = candidate; break; }
                }
                var textures = await Task.WhenAll(t0, t1, n0, n1);
                if (_disposed || m == null) return;
                if (textures[0] != null) m.SetTexture("_Tex", textures[0]);
                if (textures[1] != null) m.SetTexture("_Tex1", textures[1]);
                if (cube is Cubemap && textures[2] != null && textures[3] != null)
                {
                    m.SetTexture("_Cube", cube); m.SetTexture("_Normal1", textures[2]); m.SetTexture("_Normal2", textures[3]); m.SetFloat("_HasCube", 1);
                }
            }
            catch (Exception e) { if (!_disposed) Debug.LogWarning($"ffx: water textures: {e.Message}"); }
        }
        public void Dispose()
        {
            _disposed = true;
            foreach (var t in _waiting.Values) t.TrySetResult(null);
            _waiting.Clear();
            foreach (var t in _textures) UnityEngine.Object.Destroy(t);
        }
    }
}
