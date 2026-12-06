// FFXU: a character's own model-view materials while the game fades it out. The game drives Actor.Alpha;
// ordinary characters were drawn opaque until the update alpha reached zero, which made a boss's body vanish
// instead of fading. Fade clones exist only while needed, so other characters sharing a model keep their materials.
#nullable enable
using FFXU.Api;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime
{
    internal sealed class ActorFader
    {
        private static readonly int ActorAlphaId = Shader.PropertyToID("_ActorAlpha");
        private static readonly int SrcBlendId = Shader.PropertyToID("_SrcBlend");
        private static readonly int DstBlendId = Shader.PropertyToID("_DstBlend");
        private static readonly int ZWriteId = Shader.PropertyToID("_ZWrite");
        private static readonly int AlphaToMaskId = Shader.PropertyToID("_AlphaToMask");

        private GameObject? _root;
        private Renderer[] _renderers = System.Array.Empty<Renderer>();
        private Material?[][] _original = System.Array.Empty<Material?[]>();
        private Material?[][] _faded = System.Array.Empty<Material?[]>();
        private bool _shown;

        /// <summary>Live cloned fade materials currently owned by this fader (for lifecycle checks).</summary>
        internal int CloneCount { get; private set; }

        /// <summary>
        /// The opacity the game asks for this frame. With a paired previous actor, interpolate its alpha to the
        /// current one; a cut or a new actor uses the current alpha directly.
        /// </summary>
        internal static float Opacity(Actor current, Actor? previous, float blend, bool cut)
        {
            float now = Mathf.Clamp01(current.Alpha);
            if (cut || previous == null) return now;
            return Mathf.Lerp(Mathf.Clamp01(previous.Alpha), now, Mathf.Clamp01(blend));
        }

        /// <summary>
        /// Draw <paramref name="model"/> at <paramref name="opacity"/>. At 1 its own materials are restored and fade
        /// clones are destroyed immediately. While below 1 only its character materials are cloned, switched to
        /// alpha-over, and kept out of the opaque depth write. Non-character renderers are left alone.
        /// </summary>
        internal void Apply(ClassicLibrary.Instance model, float opacity)
        {
            if (_root != model.Root) Dispose();
            if (opacity >= .999f)
            {
                Dispose();
                return;
            }
            _root = model.Root;
            if (_original.Length == 0) Capture();
            if (_original.Length == 0) return;
            if (!_shown)
            {
                for (int i = 0; i < _renderers.Length; i++)
                {
                    if (_renderers[i] == null) continue;
                    var materials = new Material?[_original[i].Length];
                    for (int j = 0; j < materials.Length; j++) materials[j] = _faded[i][j] != null ? _faded[i][j] : _original[i][j];
                    _renderers[i].sharedMaterials = materials;
                }
                _shown = true;
            }
            for (int i = 0; i < _faded.Length; i++)
                for (int j = 0; j < _faded[i].Length; j++)
                    if (_faded[i][j] is { } m) m.SetFloat(ActorAlphaId, opacity);
        }

        /// <summary>Restores the model's own materials and destroys all fade clones.</summary>
        internal void Dispose()
        {
            Restore();
            for (int i = 0; i < _faded.Length; i++)
                for (int j = 0; j < _faded[i].Length; j++)
                    if (_faded[i][j] is { } m) CoreUtils.Destroy(m);
            CloneCount = 0;
            Reset();
        }

        private void Reset()
        {
            _root = null;
            _renderers = System.Array.Empty<Renderer>();
            _original = System.Array.Empty<Material?[]>();
            _faded = System.Array.Empty<Material?[]>();
            _shown = false;
        }

        private void Restore()
        {
            if (!_shown) return;
            for (int i = 0; i < _renderers.Length; i++)
                if (_renderers[i] != null) _renderers[i].sharedMaterials = _original[i];
            _shown = false;
        }

        private void Capture()
        {
            _renderers = _root!.GetComponentsInChildren<Renderer>(true);
            _original = new Material?[_renderers.Length][];
            _faded = new Material?[_renderers.Length][];
            bool any = false;
            for (int i = 0; i < _renderers.Length; i++)
            {
                var source = _renderers[i].sharedMaterials;
                _original[i] = (Material?[])source.Clone();
                var copies = new Material?[source.Length];
                for (int j = 0; j < source.Length; j++)
                {
                    var material = source[j];
                    if (material == null || !material.HasProperty(ActorAlphaId)) continue;
                    var copy = new Material(material) { name = material.name + " (actor fade)", hideFlags = HideFlags.HideAndDontSave };
                    // A character's ordinary materials are opaque. A glass material is already blended; keep its
                    // blend and queue and only multiply its opacity.
                    if (copy.GetFloat(DstBlendId) == 0f)
                    {
                        copy.SetFloat(SrcBlendId, (float)BlendMode.SrcAlpha);
                        copy.SetFloat(DstBlendId, (float)BlendMode.OneMinusSrcAlpha);
                        copy.SetFloat(ZWriteId, 0f);
                        copy.SetFloat(AlphaToMaskId, 0f);
                        copy.renderQueue = Mathf.Clamp(copy.renderQueue + 1000, 2501, 3999);
                    }
                    copy.SetFloat(ActorAlphaId, 1f);
                    copies[j] = copy;
                    CloneCount++;
                    any = true;
                }
                _faded[i] = copies;
            }
            if (!any)
            {
                _renderers = System.Array.Empty<Renderer>();
                _original = System.Array.Empty<Material?[]>();
                _faded = System.Array.Empty<Material?[]>();
            }
        }
    }
}