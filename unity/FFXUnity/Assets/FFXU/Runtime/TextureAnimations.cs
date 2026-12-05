// FFXU (lane B19, room-animations): a map model's texture animations, shown as the game has them.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using FFXU.Interop;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// The texture animations of one map model (its 2D layers or its 3D model): a material named by an animation
    /// (the game's <c>PMaterial.m_texAnimID</c>) draws the texture of the frame the game shows.
    /// <list type="bullet">
    /// <item>What animates comes from the import's side file, <c>&lt;map&gt;.texanim.json</c> beside the model
    /// (<c>native/ffx-import/src/texanim.rs</c>): each animation's name, its frames' textures and its materials.</item>
    /// <item>Which frame shows is the game's own (<c>FfxGame.TextureAnimationsInto</c>, asked once per game update
    /// for the update that is drawn): the field code sets every layer's frame, the others step on the game's timer.
    /// So they pause, slow down and stop with the game.</item>
    /// <item>The frames' textures are read in the background after the room is shown; until a frame's texture is
    /// there the last one stays.</item>
    /// </list>
    /// A room without animations has no instance of this, and nothing is read for it.
    /// </summary>
    internal sealed class TextureAnimations : IDisposable
    {
        internal sealed class Animation
        {
            public string Name = "";
            /// <summary>The name's bytes, as the game's state has them.</summary>
            public byte[] Key = Array.Empty<byte>();
            /// <summary>Each frame's texture in the archive.</summary>
            public string[] Frames = Array.Empty<string>();
            /// <summary>The glTF materials it drives.</summary>
            public int[] MaterialIndices = Array.Empty<int>();
            public readonly List<(Material Material, Texture? Own)> Materials = new();
            public Texture2D?[] Textures = Array.Empty<Texture2D?>();
            /// <summary>The frame the game shows, and the frame whose texture the materials have (-1: their own).</summary>
            public int Wanted = -1, Shown = -1;
            internal int Pass;
        }

        private static readonly int TexId = Shader.PropertyToID("_Tex");
        // at most this many textures asked for at once, and this many bytes of pixels made into textures a frame
        private const int Asked = 8, BytesAFrame = 3 << 20;
        private readonly List<Animation> _animations;
        private readonly List<(Task<TextureResult?> Work, Animation Animation, int Frame)> _loads = new();
        private readonly string _level;
        private int _nextAnimation, _nextFrame, _pass, _failed;
        private long _decoded = -1;
        private bool _loading = true;
        private static byte[] _row = Array.Empty<byte>();

        // the game's state, read once per game update for every instance
        private static byte[] _state = new byte[2048];
        private static int _stateLength;
        private static long _stateDecoded = -1;
        private static FfxGame? _stateGame;

        internal IReadOnlyList<Animation> Animations => _animations;
        /// <summary>For the checks: the frames' textures made so far, all of them, and whether some are still being read.</summary>
        internal int Loaded { get; private set; }
        internal int Total { get; }
        internal bool Loading => _loading;

        internal TextureAnimations(List<Animation> animations, string level)
        {
            _animations = animations; _level = level;
            foreach (var a in animations)
            {
                a.Textures = new Texture2D?[a.Frames.Length];
                Total += a.Frames.Length;
            }
        }

        /// <summary>The side file's animations (no materials yet); throws when it is not one.</summary>
        internal static List<Animation> Parse(string json)
        {
            var root = JObject.Parse(json);
            if (GltfExtras.Integer(root["format"], 0) != 1) throw new InvalidDataException("not a texture animation file of format 1");
            var rows = new List<Animation>();
            foreach (var x in GltfExtras.Items(root["animations"]))
            {
                var a = new Animation { Name = GltfExtras.Str(GltfExtras.Get(x, "name")) ?? "" };
                var frames = new List<string>();
                foreach (var f in GltfExtras.Items(GltfExtras.Get(x, "frames")))
                    if (GltfExtras.Str(f) is { Length: > 0 } path) frames.Add(path);
                var materials = new List<int>();
                foreach (var m in GltfExtras.Items(GltfExtras.Get(x, "materials"))) materials.Add(GltfExtras.Integer(m, -1));
                if (a.Name.Length == 0 || a.Name.Length > 255 || frames.Count < 2) continue;
                a.Key = Encoding.UTF8.GetBytes(a.Name); a.Frames = frames.ToArray(); a.MaterialIndices = materials.ToArray();
                rows.Add(a);
            }
            return rows;
        }

        /// <summary>
        /// The animations of the loaded model <paramref name="kind"/> <paramref name="level"/> whose materials are
        /// made (call it once the model is instantiated); null when it has none.
        /// </summary>
        internal static TextureAnimations? Load(ClassicLibrary library, string kind, string level)
        {
            if (library.Held(kind, level) is not { } asset || library.Path(kind, level, quiet: true) is not { } model) return null;
            string side = Path.ChangeExtension(model, "texanim.json");
            if (!File.Exists(side)) return null;
            List<Animation> rows;
            try { rows = Parse(File.ReadAllText(side)); }
            catch (Exception e) { Debug.LogWarning($"ffx: texture animations of {level}: {e.Message}"); return null; }
            var made = new List<Material>();
            foreach (var a in rows)
            {
                made.Clear();
                foreach (int i in a.MaterialIndices) asset.MaterialsOf(i, made);
                foreach (var m in made) a.Materials.Add((m, m.GetTexture(TexId)));
            }
            rows.RemoveAll(a => a.Materials.Count == 0);
            if (rows.Count == 0) return null;
            var result = new TextureAnimations(rows, level);
            Debug.Log($"ffx: {kind} {level} has {rows.Count} texture animation(s) of {result.Total} frame(s)");
            return result;
        }

        /// <summary>
        /// One rendered frame. <paramref name="decoded"/> is the view's decode count and <paramref name="update"/>
        /// the game update it draws: the frames asked for are that update's, not the newest the game has reached.
        /// While <paramref name="held"/> (under the menu, where the frontend holds the materials' time too) no frame
        /// is taken; textures still arrive and are shown.
        /// </summary>
        internal void Tick(FfxGame game, long decoded, long update, bool held, TextureFetcher? fetch)
        {
            if (_loading && fetch != null) Pump(fetch);
            // lane B27: the update drawn (not only a new decode) picks the frame: above 1× the frontend steps through
            // the updates one a drawn frame (UpdateCursor), so one decode can be drawn as two updates in turn
            long key = decoded * 1_000_003L + update;
            if (key != _decoded && !held)
            {
                _decoded = key;
                // once per game update for every instance (a room's layers and its 3D map)
                if (key != _stateDecoded || !ReferenceEquals(game, _stateGame))
                {
                    _stateLength = game.TextureAnimationsInto(update, ref _state);
                    _stateDecoded = key; _stateGame = game;
                }
                Apply(_state, _stateLength);
            }
            Show();
        }

        /// <summary>Takes each animation's frame from the game's state (<c>FfxGame.TextureAnimationsInto</c>); a state without it keeps the frame.</summary>
        internal void Apply(byte[] state, int length)
        {
            if (length < 12 || length > state.Length || state[0] != 'T' || state[1] != 'X' || state[2] != 'A' || state[3] != 'N') return;
            long count = U32(state, 8);
            int at = 12;
            _pass++;
            for (long i = 0; i < count; i++)
            {
                if (at + 10 > length) return;
                long frame = U32(state, at);
                int n = state[at + 9], name = at + 10;
                if (name + n > length) return;
                at = name + n;
                // The game finds an animation by its name and takes the first so named
                // (TextureAnimation_FindByName): every animation of that name here takes the state's first, and a
                // later one of the same name is never seen.
                foreach (var a in _animations)
                {
                    if (a.Pass == _pass || a.Key.Length != n || !Same(a.Key, state, name)) continue;
                    a.Pass = _pass;
                    a.Wanted = frame < a.Frames.Length ? (int)frame : -1;
                }
            }
        }

        /// <summary>Gives every material the texture of its animation's frame, once that texture is there.</summary>
        internal void Show()
        {
            foreach (var a in _animations)
            {
                if (a.Wanted == a.Shown || a.Wanted < 0 || a.Textures[a.Wanted] is not { } texture) continue;
                for (int i = 0; i < a.Materials.Count; i++)
                {
                    var (material, own) = a.Materials[i];
                    if (!material) continue;
                    // its own texture as it is now, to give back: one bound after the model was made (a water
                    // material's, TextureFetcher.BindWater) came later than Load
                    if (a.Shown < 0 && material.GetTexture(TexId) is { } now && now != own) a.Materials[i] = (material, now);
                    material.SetTexture(TexId, texture);
                }
                a.Shown = a.Wanted;
            }
        }

        /// <summary>A frame's texture, made by the caller (the loads' end; the tests).</summary>
        internal void Set(Animation a, int frame, Texture2D texture)
        {
            if (a.Textures[frame] == null) Loaded++;
            a.Textures[frame] = texture;
        }

        private void Pump(TextureFetcher fetch)
        {
            while (_loads.Count < Asked && _nextAnimation < _animations.Count)
            {
                var a = _animations[_nextAnimation];
                if (_nextFrame >= a.Frames.Length) { _nextAnimation++; _nextFrame = 0; continue; }
                _loads.Add((fetch.Request("runtime", a.Frames[_nextFrame], 0), a, _nextFrame));
                _nextFrame++;
            }
            int budget = BytesAFrame;
            for (int i = 0; i < _loads.Count && budget > 0; i++)
            {
                var (work, a, frame) = _loads[i];
                if (!work.IsCompleted) continue;
                _loads.RemoveAt(i--);
                var r = work.IsCompletedSuccessfully ? work.Result : null;
                if (r == null || r.width <= 0 || r.height <= 0 || r.Pixels.LongLength != 4L * r.width * r.height)
                {
                    if (_failed++ == 0) Debug.LogWarning($"ffx: texture animation {a.Name} of {_level}: frame {frame} ({a.Frames[frame]}) did not read");
                    continue;
                }
                // the import gives rows top first; the model's own textures are stored bottom first
                FlipRows(r.Pixels, r.width, r.height);
                var own = a.Materials.Count > 0 ? a.Materials[0].Own : null;
                var texture = new Texture2D(r.width, r.height, TextureFormat.RGBA32, true, true) { name = a.Name + " frame " + frame };
                if (own != null) { texture.wrapModeU = own.wrapModeU; texture.wrapModeV = own.wrapModeV; texture.filterMode = own.filterMode; texture.anisoLevel = own.anisoLevel; }
                texture.SetPixelData(r.Pixels, 0);
                texture.Apply(true, true);
                Set(a, frame, texture);
                budget -= r.Pixels.Length;
            }
            if (_loads.Count == 0 && _nextAnimation >= _animations.Count)
            {
                _loading = false;
                Debug.Log($"ffx: texture animations of {_level}: {Loaded} of {Total} frame texture(s) read{(_failed > 0 ? $", {_failed} failed" : "")}");
            }
        }

        internal static void FlipRows(byte[] pixels, int width, int height)
        {
            int stride = width * 4;
            if (_row.Length < stride) _row = new byte[stride];
            for (int y = 0; y < height / 2; y++)
            {
                int a = y * stride, b = (height - 1 - y) * stride;
                Buffer.BlockCopy(pixels, a, _row, 0, stride);
                Buffer.BlockCopy(pixels, b, pixels, a, stride);
                Buffer.BlockCopy(_row, 0, pixels, b, stride);
            }
        }

        private static long U32(byte[] b, int at) => b[at] | (long)b[at + 1] << 8 | (long)b[at + 2] << 16 | (long)b[at + 3] << 24;

        private static bool Same(byte[] key, byte[] state, int at)
        {
            for (int i = 0; i < key.Length; i++) if (key[i] != state[at + i]) return false;
            return true;
        }

        /// <summary>Gives the materials their own textures back and drops the frames' (the model may be shown again).</summary>
        public void Dispose()
        {
            foreach (var a in _animations)
            {
                foreach (var (material, own) in a.Materials)
                    if (material && a.Shown >= 0) material.SetTexture(TexId, own);
                a.Shown = a.Wanted = -1;
                for (int i = 0; i < a.Textures.Length; i++)
                {
                    // CoreUtils: Destroy in a player, DestroyImmediate in the editor's tests
                    if (a.Textures[i] is { } t) UnityEngine.Rendering.CoreUtils.Destroy(t);
                    a.Textures[i] = null;
                }
            }
            _loads.Clear();
            _loading = false; Loaded = 0;
        }
    }
}
