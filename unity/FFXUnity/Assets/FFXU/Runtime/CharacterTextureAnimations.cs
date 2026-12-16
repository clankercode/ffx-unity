// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B324, cid-tears): per-character texture animation overlay layers (CHR_TEXTURE_ANIMATION / UV).
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using FFXU.Interop;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B324 (<c>cid-tears</c>): drives per-character texture animation overlay layers
    /// (<c>CHR_TEXTURE_ANIMATION</c> and <c>CHR_TEXTURE_ANIMATION_UV</c>, e.g. Cid's crying eyes in
    /// <c>hiku08</c>, blinking/expressions on 407 PC/NPC/monster/aeon/weapon models).
    /// <list type="bullet">
    /// <item>Per-model metadata comes from <c>&lt;chr&gt;.texanim.json</c> (format 2, written beside the
    /// character GLB by <c>native/ffx-import/src/texanim.rs</c>): the ordered archive texture paths matching
    /// <c>g_TextureAnimationManager</c>'s character texture set, and the <c>(mesh, mat) -&gt; glTF material</c>
    /// map for each <c>Mat_CTA</c> target.</item>
    /// <item>Per-update live layer state comes from <see cref="FfxGame.CharTextureAnimationsInto"/> (keyed by
    /// the exact drawn update so ×1..×4 speeds never drop frames).</item>
    /// <item>Uploads <c>_CtaTex0..5</c>, <c>_CtaRect0..5</c>, <c>_CtaWeights0..1</c> per submesh via
    /// <see cref="MaterialPropertyBlock"/> without clobbering <see cref="HiddenParts"/>,
    /// <see cref="ActorStoneLook"/>, <see cref="Effects.ClothView"/> or hair properties.</item>
    /// </list>
    /// </summary>
    internal sealed class CharacterTextureAnimations : IDisposable
    {
        internal const byte FlagUvMode = 1;
        internal const int MaxLayers = 6;
        private const int MaxInflightLoads = 8;
        private const int BytesPerFrameBudget = 3 << 20;

        internal static readonly int[] TexIds =
        {
            Shader.PropertyToID("_CtaTex0"),
            Shader.PropertyToID("_CtaTex1"),
            Shader.PropertyToID("_CtaTex2"),
            Shader.PropertyToID("_CtaTex3"),
            Shader.PropertyToID("_CtaTex4"),
            Shader.PropertyToID("_CtaTex5"),
        };

        internal static readonly int[] RectIds =
        {
            Shader.PropertyToID("_CtaRect0"),
            Shader.PropertyToID("_CtaRect1"),
            Shader.PropertyToID("_CtaRect2"),
            Shader.PropertyToID("_CtaRect3"),
            Shader.PropertyToID("_CtaRect4"),
            Shader.PropertyToID("_CtaRect5"),
        };

        internal static readonly int Weights0Id = Shader.PropertyToID("_CtaWeights0");
        internal static readonly int Weights1Id = Shader.PropertyToID("_CtaWeights1");

        /// <summary>Diagnostic flag (<c>--no-char-texanim</c>) for A/B before/after captures.</summary>
        internal static bool Disabled => _disabled;
        private static readonly bool _disabled = GameSettings.Flag("no-char-texanim");
        private static readonly bool _trace = GameSettings.Flag("trace-char-texanim");

        internal readonly struct Layer
        {
            public readonly ushort TexIndex;
            public readonly float Tx, Ty, Sx, Sy;

            public Layer(ushort texIndex, float tx, float ty, float sx, float sy)
            {
                TexIndex = texIndex;
                Tx = tx;
                Ty = ty;
                Sx = sx;
                Sy = sy;
            }
        }

        internal sealed class TargetState
        {
            public ushort Mesh;
            public ushort Mat;
            public byte Flags;
            public int LayerCount;
            public readonly Layer[] Layers = new Layer[MaxLayers];

            public bool IsUvMode => (Flags & FlagUvMode) != 0;
            public uint Key => ((uint)Mesh << 16) | Mat;
        }

        internal sealed class ModelBank
        {
            public readonly string Model;
            public readonly string?[] TexturePaths;
            public readonly Texture2D?[] Textures;
            public readonly Dictionary<uint, int> TargetToMaterial;
            public readonly HashSet<int> TargetMaterials;
            public int NextToRequest;
            public int LoadedCount;
            public bool Loading;
            /// <summary>Lane B462: the bank's closed-eye frame (the <c>_anim_n1_</c> texture), or -1 if it has none.</summary>
            public readonly int ClosedEye = -1;

            public ModelBank(string model, string?[] texturePaths, Dictionary<uint, int> targetToMaterial)
            {
                Model = model;
                TexturePaths = texturePaths;
                for (int i = 0; i < texturePaths.Length && ClosedEye < 0; i++)
                    if (texturePaths[i] is { } path && path.IndexOf("_anim_n1_", StringComparison.OrdinalIgnoreCase) >= 0) ClosedEye = i;
                Textures = new Texture2D?[texturePaths.Length];
                TargetToMaterial = targetToMaterial;
                TargetMaterials = new HashSet<int>(targetToMaterial.Values);
                Loading = texturePaths.Length > 0;
            }

            public void Dispose()
            {
                for (int i = 0; i < Textures.Length; i++)
                {
                    if (Textures[i] != null)
                    {
                        CoreUtils.Destroy(Textures[i]);
                        Textures[i] = null;
                    }
                }
                LoadedCount = 0;
                Loading = false;
            }
        }

        private byte[] _buffer = new byte[1024];
        private long _readDecoded = -1;
        private uint _readUpdate;
        private readonly Dictionary<ushort, List<TargetState>> _bySlot = new();
        private readonly Stack<List<TargetState>> _listPool = new();
        private readonly Stack<TargetState> _targetPool = new();
        private readonly Dictionary<string, ModelBank?> _banks = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<(Task<TextureResult?> Work, ModelBank Bank, int Index)> _loads = new();
        private readonly List<ModelBank> _loadingBanks = new();
        private readonly MaterialPropertyBlock _block = new();
        private readonly List<Material> _sharedMaterialsScratch = new();
        private readonly Dictionary<ushort, string> _lastTraced = new();
        /// <summary>
        /// Lane B462: per slot, the eye target and rect the game last drew an eye-frame layer in (its UV-mode layer 0, the
        /// baked MAYA eye rect). The game only sends layers while one shows (a blink, an expression), so the rect a KO'd
        /// character's closed eye is drawn in is the one remembered from its last blink.
        /// </summary>
        private readonly Dictionary<ushort, (uint Key, Layer Rect)> _eyes = new();
        private readonly TargetState _shut = new() { LayerCount = 1, Flags = FlagUvMode };
        /// <summary>B462 review: the slots whose eye target showed the closed-eye frame at their last <see cref="Apply"/>.</summary>
        private readonly HashSet<ushort> _shownShut = new();

        /// <summary>B462 review (self-test eye lines): true when <paramref name="slot"/>'s closed-eye frame was drawn last.</summary>
        internal bool ShowsClosedEye(ushort slot) => _shownShut.Contains(slot);
        private int _uploadRevision = 1;

        internal int ActiveSlotCount => _bySlot.Count;
        internal int ActiveTargetCount { get; private set; }
        internal bool Loading => _loads.Count > 0 || _loadingBanks.Count > 0;

        /// <summary>Parses a character <c>.texanim.json</c> (format 2) into a <see cref="ModelBank"/>.</summary>
        internal static ModelBank? ParseSideFile(string model, string json)
        {
            var root = JObject.Parse(json);
            if (GltfExtras.Integer(root["format"], 0) != 2) return null;
            if (!string.Equals(GltfExtras.Str(root["kind"]), "char", StringComparison.OrdinalIgnoreCase)) return null;

            var paths = new List<string?>();
            foreach (var item in GltfExtras.Items(root["textures"]))
            {
                string? s = GltfExtras.Str(item);
                paths.Add(string.IsNullOrEmpty(s) ? null : s);
            }
            if (paths.Count == 0) return null;

            var targets = new Dictionary<uint, int>();
            foreach (var item in GltfExtras.Items(root["targets"]))
            {
                int mesh = GltfExtras.Integer(GltfExtras.Get(item, "mesh"), -1);
                int mat = GltfExtras.Integer(GltfExtras.Get(item, "mat"), -1);
                int material = GltfExtras.Integer(GltfExtras.Get(item, "material"), -1);
                if (mesh < 0 || mesh > ushort.MaxValue || mat < 0 || mat > ushort.MaxValue || material < 0)
                    continue;
                uint key = ((uint)(ushort)mesh << 16) | (ushort)mat;
                targets[key] = material;
            }
            if (targets.Count == 0) return null;
            return new ModelBank(model, paths.ToArray(), targets);
        }

        /// <summary>Decodes the native <c>CTXA</c> packet into per-slot target lists.</summary>
        internal int Parse(byte[]? b, int length)
        {
            RecycleSlotStates();
            ActiveTargetCount = 0;
            if (b == null || length < 12 || length > b.Length
                || b[0] != (byte)'C' || b[1] != (byte)'T' || b[2] != (byte)'X' || b[3] != (byte)'A')
                return 0;

            int count = BitConverter.ToInt32(b, 8);
            int at = 12;
            for (int i = 0; i < count; i++)
            {
                if (at + 8 > length) break;
                ushort slot = BitConverter.ToUInt16(b, at);
                ushort mesh = BitConverter.ToUInt16(b, at + 2);
                ushort mat = BitConverter.ToUInt16(b, at + 4);
                byte flags = b[at + 6];
                int layerCount = b[at + 7];
                at += 8;
                if (layerCount <= 0 || layerCount > MaxLayers || at + layerCount * 20 > length)
                    break;

                var state = _targetPool.Count > 0 ? _targetPool.Pop() : new TargetState();
                state.Mesh = mesh;
                state.Mat = mat;
                state.Flags = flags;
                int kept = 0;
                for (int l = 0; l < layerCount; l++)
                {
                    ushort tex = BitConverter.ToUInt16(b, at);
                    float tx = BitConverter.ToSingle(b, at + 4);
                    float ty = BitConverter.ToSingle(b, at + 8);
                    float sx = BitConverter.ToSingle(b, at + 12);
                    float sy = BitConverter.ToSingle(b, at + 16);
                    at += 20;
                    if (!float.IsFinite(tx) || !float.IsFinite(ty) || !float.IsFinite(sx) || !float.IsFinite(sy))
                        continue;
                    if (Mathf.Abs(sx) <= 1e-4f || Mathf.Abs(sy) <= 1e-4f)
                        continue;
                    state.Layers[kept++] = new Layer(tex, tx, ty, sx, sy);
                }
                state.LayerCount = kept;
                if (kept == 0)
                {
                    _targetPool.Push(state);
                    continue;
                }
                if (!_bySlot.TryGetValue(slot, out var list))
                {
                    list = _listPool.Count > 0 ? _listPool.Pop() : new List<TargetState>(2);
                    _bySlot[slot] = list;
                }
                list.Add(state);
                ActiveTargetCount++;
            }
            return ActiveTargetCount;
        }

        private void RecycleSlotStates()
        {
            foreach (var kv in _bySlot)
            {
                var list = kv.Value;
                for (int i = 0; i < list.Count; i++)
                    _targetPool.Push(list[i]);
                list.Clear();
                _listPool.Push(list);
            }
            _bySlot.Clear();
        }

        /// <summary>Reads the exact drawn update's character texture animations and pumps pending texture loads.</summary>
        internal void Read(FfxGame game, long decoded, uint update, TextureFetcher? fetch)
        {
            if (_disabled) return;
            if (fetch != null && (_loads.Count > 0 || _loadingBanks.Count > 0))
                Pump(fetch);

            if (decoded == _readDecoded && update == _readUpdate) return;
            _readDecoded = decoded;
            _readUpdate = update;
            int length = game.CharTextureAnimationsInto(update, ref _buffer);
            Parse(_buffer, length);
        }

        /// <summary>Registers a character model's side file and begins async texture loading (no-op if already seen).</summary>
        internal ModelBank? EnsureBank(string model, ClassicLibrary? library)
        {
            if (_disabled || string.IsNullOrEmpty(model)) return null;
            if (_banks.TryGetValue(model, out var cached)) return cached;
            if (library == null) return null;
            if (library.Path("chr", model, quiet: true) is not { } glbPath) return null;

            string side = Path.ChangeExtension(glbPath, "texanim.json");
            if (!File.Exists(side))
            {
                _banks[model] = null;
                return null;
            }
            ModelBank? bank = null;
            try
            {
                bank = ParseSideFile(model, File.ReadAllText(side));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"ffx: character texture animations of {model}: {e.Message}");
            }
            _banks[model] = bank;
            if (bank != null && bank.Loading)
                _loadingBanks.Add(bank);
            return bank;
        }

        /// <summary>The closed-eye frame of <paramref name="bank"/> (its <c>_anim_n1_</c> texture), or -1.</summary>
        internal static int ClosedEye(ModelBank bank) => bank.ClosedEye;

        /// <summary>
        /// Applies (or clears) active character texture animation layers on one actor's renderers. Lane B462: while
        /// <paramref name="closed"/> (the character is knocked out), its eye target shows the closed-eye frame in the eye
        /// rect the game last drew its eyes in, whatever the game shows there meanwhile; nothing if the game never did.
        /// </summary>
        internal void Apply(
            ushort slot,
            string gameModel,
            string visualModel,
            ClassicLibrary.Instance? instance,
            ClassicLibrary? library,
            ref ulong appliedHash,
            bool closed = false)
        {
            _shownShut.Remove(slot);
            if (instance == null || instance.Parts.Count == 0) return;

            // Only apply when the visual model matches the game model whose Mat_CTA UV layout is running.
            if (_disabled
                || string.IsNullOrEmpty(gameModel)
                || !string.Equals(gameModel, visualModel, StringComparison.OrdinalIgnoreCase))
            {
                if (appliedHash != 0) ClearInstance(instance, ref appliedHash);
                return;
            }

            var bank = EnsureBank(visualModel, library);
            if (bank == null)
            {
                if (appliedHash != 0) ClearInstance(instance, ref appliedHash);
                return;
            }

            bool any = _bySlot.TryGetValue(slot, out var states) && states.Count > 0;
            if (any) RememberEyes(slot, states!);
            int shutMaterial = -1;
            if (closed && bank.ClosedEye >= 0 && bank.Textures[bank.ClosedEye] != null && _eyes.TryGetValue(slot, out var eye)
                && bank.TargetToMaterial.TryGetValue(eye.Key, out shutMaterial))
            {
                _shut.Mesh = (ushort)(eye.Key >> 16);
                _shut.Mat = (ushort)eye.Key;
                var r = eye.Rect;
                _shut.Layers[0] = new Layer((ushort)bank.ClosedEye, r.Tx, r.Ty, r.Sx, r.Sy);
            }
            else shutMaterial = -1;
            if (shutMaterial >= 0) _shownShut.Add(slot);
            if (!any && shutMaterial < 0)
            {
                if (appliedHash != 0) ClearInstance(instance, ref appliedHash, bank);
                return;
            }

            if (_trace)
            {
                string desc = DescribeSlot(slot);
                if (!_lastTraced.TryGetValue(slot, out var prev) || prev != desc)
                {
                    _lastTraced[slot] = desc;
                    Debug.Log($"ffx char-texanim: slot {slot} ({visualModel}): {desc}");
                }
            }

            ulong hash = any ? ComputeHash(states!, bank) : 14695981039346656037UL ^ (ulong)_uploadRevision;
            if (shutMaterial >= 0)
            {
                var l = _shut.Layers[0];
                hash = Mix(Mix(Mix(Mix(Mix(hash, 0xC105EDu), (uint)shutMaterial), FloatBits(l.Tx)), FloatBits(l.Ty)), FloatBits(l.Sx));
                hash = hash == 0 ? 1UL : hash;
            }
            if (hash == appliedHash) return;
            appliedHash = hash;

            var parts = instance.Parts;
            for (int p = 0; p < parts.Count; p++)
            {
                var part = parts[p];
                var renderer = part.Renderer;
                if (renderer == null || part.MaterialIndices.Length == 0) continue;

                for (int sub = 0; sub < part.MaterialIndices.Length; sub++)
                {
                    int gltfMat = part.MaterialIndices[sub];
                    TargetState? matched = gltfMat == shutMaterial ? _shut : any ? FindTargetForMaterial(states!, bank, gltfMat) : null;
                    if (matched != null)
                    {
                        ApplyTargetToSubmesh(renderer, sub, matched, bank);
                    }
                    else if (bank.TargetMaterials.Contains(gltfMat))
                    {
                        ClearSubmesh(renderer, sub);
                    }
                }
            }
        }

        /// <summary>Clears CTA property-block overrides on CTA submeshes only (preserves SRP batching on non-CTA submeshes).</summary>
        internal void ClearInstance(ClassicLibrary.Instance? instance, ref ulong appliedHash, ModelBank? bank = null)
        {
            appliedHash = 0;
            if (instance == null) return;
            var parts = instance.Parts;
            for (int p = 0; p < parts.Count; p++)
            {
                var part = parts[p];
                var renderer = part.Renderer;
                if (renderer == null || !renderer.HasPropertyBlock()) continue;
                int count = part.MaterialIndices.Length;
                if (count == 0) continue;
                if (bank != null)
                {
                    for (int sub = 0; sub < count; sub++)
                    {
                        if (bank.TargetMaterials.Contains(part.MaterialIndices[sub]))
                            ClearSubmesh(renderer, sub);
                    }
                }
                else
                {
                    _sharedMaterialsScratch.Clear();
                    renderer.GetSharedMaterials(_sharedMaterialsScratch);
                    int matCount = Math.Min(count, _sharedMaterialsScratch.Count);
                    for (int sub = 0; sub < matCount; sub++)
                    {
                        var m = _sharedMaterialsScratch[sub];
                        if (m != null && m.IsKeywordEnabled("FFX_CHAR_CTA"))
                            ClearSubmesh(renderer, sub);
                    }
                    _sharedMaterialsScratch.Clear();
                }
            }
        }

        private void ClearSubmesh(Renderer renderer, int submesh)
        {
            if (!renderer.HasPropertyBlock()) return;
            renderer.GetPropertyBlock(_block, submesh);
            _block.SetVector(Weights0Id, Vector4.zero);
            _block.SetVector(Weights1Id, Vector4.zero);
            renderer.SetPropertyBlock(_block, submesh);
        }

        internal void ClearSlot(ushort slot) { _lastTraced.Remove(slot); _eyes.Remove(slot); }

        /// <summary>Lane B462: remembers where the game draws <paramref name="slot"/>'s eye frames (see <see cref="_eyes"/>).</summary>
        private void RememberEyes(ushort slot, List<TargetState> states)
        {
            for (int i = 0; i < states.Count; i++)
            {
                var t = states[i];
                if (t.IsUvMode && t.LayerCount > 0) { _eyes[slot] = (t.Key, t.Layers[0]); return; }
            }
        }

        internal bool HasActiveSlot(ushort slot) => _bySlot.TryGetValue(slot, out var list) && list.Count > 0;

        internal bool TryGetSlotSummary(ushort slot, out int maxTexIndex, out int totalLayers, out bool anyUvMode)
        {
            maxTexIndex = -1;
            totalLayers = 0;
            anyUvMode = false;
            if (!_bySlot.TryGetValue(slot, out var list) || list.Count == 0) return false;
            for (int i = 0; i < list.Count; i++)
            {
                var t = list[i];
                if (t.IsUvMode) anyUvMode = true;
                totalLayers += t.LayerCount;
                for (int l = 0; l < t.LayerCount; l++)
                {
                    if (t.Layers[l].TexIndex > maxTexIndex)
                        maxTexIndex = t.Layers[l].TexIndex;
                }
            }
            return totalLayers > 0;
        }

        /// <summary>Human-readable summary of a slot's active layers (for diagnostics and self-tests).</summary>
        internal string DescribeSlot(ushort slot)
        {
            if (!_bySlot.TryGetValue(slot, out var list) || list.Count == 0) return "none";
            var sb = new StringBuilder();
            for (int i = 0; i < list.Count; i++)
            {
                var t = list[i];
                if (i > 0) sb.Append("; ");
                sb.Append($"mesh={t.Mesh} mat={t.Mat} uv={t.IsUvMode} layers={t.LayerCount} [");
                for (int l = 0; l < t.LayerCount; l++)
                {
                    var lay = t.Layers[l];
                    if (l > 0) sb.Append(", ");
                    sb.Append($"tex={lay.TexIndex} t=({lay.Tx:F3},{lay.Ty:F3}) s=({lay.Sx:F3},{lay.Sy:F3})");
                }
                sb.Append(']');
            }
            return sb.ToString();
        }

        /// <summary>For EditMode tests: injects a pre-built bank without touching disk.</summary>
        internal void RegisterBankForTest(ModelBank bank)
        {
            _banks[bank.Model] = bank;
        }

        private static TargetState? FindTargetForMaterial(List<TargetState> states, ModelBank bank, int gltfMaterial)
        {
            for (int i = 0; i < states.Count; i++)
            {
                var s = states[i];
                if (bank.TargetToMaterial.TryGetValue(s.Key, out int mapped) && mapped == gltfMaterial)
                    return s;
            }
            return null;
        }

        private void ApplyTargetToSubmesh(Renderer renderer, int submesh, TargetState state, ModelBank bank)
        {
            renderer.GetPropertyBlock(_block, submesh);
            Vector4 w0 = Vector4.zero;
            Vector4 w1 = Vector4.zero;

            int layerLimit = Math.Min(state.LayerCount, MaxLayers);
            for (int l = 0; l < layerLimit; l++)
            {
                var lay = state.Layers[l];
                if (lay.TexIndex >= bank.Textures.Length) continue;
                var tex = bank.Textures[lay.TexIndex];
                if (tex == null) continue;

                _block.SetTexture(TexIds[l], tex);
                _block.SetVector(RectIds[l], new Vector4(lay.Tx, lay.Ty, lay.Sx, lay.Sy));
                switch (l)
                {
                    case 0: w0.x = 1f; break;
                    case 1: w0.y = 1f; break;
                    case 2: w0.z = 1f; break;
                    case 3: w0.w = 1f; break;
                    case 4: w1.x = 1f; break;
                    case 5: w1.y = 1f; break;
                }
            }

            _block.SetVector(Weights0Id, w0);
            _block.SetVector(Weights1Id, w1);
            renderer.SetPropertyBlock(_block, submesh);
        }

        private ulong ComputeHash(List<TargetState> states, ModelBank bank)
        {
            ulong h = 14695981039346656037UL ^ (ulong)_uploadRevision;
            for (int i = 0; i < states.Count; i++)
            {
                var s = states[i];
                h = Mix(h, s.Key);
                h = Mix(h, (uint)((s.Flags << 8) | s.LayerCount));
                for (int l = 0; l < s.LayerCount; l++)
                {
                    var lay = s.Layers[l];
                    bool ready = lay.TexIndex < bank.Textures.Length && bank.Textures[lay.TexIndex] != null;
                    h = Mix(h, (uint)lay.TexIndex | (ready ? 0x8000_0000U : 0U));
                    h = Mix(h, FloatBits(lay.Tx));
                    h = Mix(h, FloatBits(lay.Ty));
                    h = Mix(h, FloatBits(lay.Sx));
                    h = Mix(h, FloatBits(lay.Sy));
                }
            }
            return h == 0 ? 1UL : h;
        }

        private static ulong Mix(ulong h, uint v) => (h ^ v) * 1099511628211UL;
        private static uint FloatBits(float v) => unchecked((uint)BitConverter.SingleToInt32Bits(v));

        private void Pump(TextureFetcher fetch)
        {
            while (_loads.Count < MaxInflightLoads && _loadingBanks.Count > 0)
            {
                var bank = _loadingBanks[0];
                while (bank.NextToRequest < bank.TexturePaths.Length && bank.TexturePaths[bank.NextToRequest] == null)
                    bank.NextToRequest++;
                if (bank.NextToRequest >= bank.TexturePaths.Length)
                {
                    bank.Loading = false;
                    _loadingBanks.RemoveAt(0);
                    continue;
                }
                int idx = bank.NextToRequest++;
                string path = bank.TexturePaths[idx]!;
                _loads.Add((fetch.Request("runtime", path, 0), bank, idx));
            }

            int budget = BytesPerFrameBudget;
            bool uploadedAny = false;
            for (int i = 0; i < _loads.Count && budget > 0; i++)
            {
                var (work, bank, idx) = _loads[i];
                if (!work.IsCompleted) continue;
                _loads.RemoveAt(i--);
                var r = work.IsCompletedSuccessfully ? work.Result : null;
                if (r == null || r.width <= 0 || r.height <= 0 || r.Pixels.LongLength != 4L * r.width * r.height)
                    continue;

                TextureAnimations.FlipRows(r.Pixels, r.width, r.height);
                var tex = new Texture2D(r.width, r.height, TextureFormat.RGBA32, true, true)
                {
                    name = $"{bank.Model} cta {idx}",
                    wrapModeU = TextureWrapMode.Clamp,
                    wrapModeV = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    anisoLevel = 4,
                    hideFlags = HideFlags.HideAndDontSave,
                };
                tex.SetPixelData(r.Pixels, 0);
                tex.Apply(true, true);
                if (bank.Textures[idx] != null) CoreUtils.Destroy(bank.Textures[idx]);
                bank.Textures[idx] = tex;
                bank.LoadedCount++;
                budget -= r.Pixels.Length;
                uploadedAny = true;
            }
            if (uploadedAny) _uploadRevision++;
        }

        public void Dispose()
        {
            RecycleSlotStates();
            foreach (var bank in _banks.Values)
                bank?.Dispose();
            _banks.Clear();
            _loadingBanks.Clear();
            _loads.Clear();
            _lastTraced.Clear();
            _eyes.Clear();
            ActiveTargetCount = 0;
        }
    }
}
