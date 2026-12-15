// FFXU: a character's own model-view materials while the game fades it out. The game drives Actor.Alpha;
// ordinary characters were drawn opaque until the update alpha reached zero, which made a boss's body vanish
// instead of fading. Fade clones exist only while needed, so other characters sharing a model keep their materials.
#nullable enable
using System.Collections.Generic;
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
        // lane B249: the actor's depth pre-pass (a slot of ActorFadeDepth; -1: none) and the clones that read it
        private int _depthSlot = -1, _depthVersion = -1;
        private bool _depthOn;
        private readonly List<Material> _tested = new();

        /// <summary>
        /// Lane B298 (znkd03, Jecht): the first queue of a faded character, after every blended room part
        /// (<see cref="ClassicMaterials.RenderQueue"/>'s bands end at 3599) and before the post-effect parts (3790).
        /// A faded body writes no depth (the game's fade shows its inner layers, lane B249), so whatever blended room part
        /// draws after it paints over it: at 3000 the room's blended parts that write depth (3100-3599: znkd03's throne
        /// sheet, MASK cards) covered Jecht's body wherever they stood behind him, and only his beard card, which writes
        /// depth, was left. The game draws them before the faded character; this queue does too.
        /// </summary>
        internal const int FadedFirstQueue = 3600;
        /// <summary>The last queue a faded character's part takes: under the post-effect parts.</summary>
        internal const int FadedLastQueue = 3789;

        /// <summary>
        /// Lane B298: the queue of a faded character's part whose own queue is <paramref name="queue"/>. The whole
        /// character moves together, so its own order holds: the opaque parts (2000) first, then its cards (3020-3099,
        /// <see cref="ClassicMaterials.CardQueue"/>) in model order, then its lenses (3100).
        /// </summary>
        internal static int FadedQueue(int queue, bool opaque)
        {
            const int cardBase = 3000;
            int shifted = opaque || queue < cardBase
                ? FadedFirstQueue + Mathf.Clamp(queue - 2000, 0, 19)
                : FadedFirstQueue + 20 + Mathf.Clamp(queue - cardBase - 20, 0, FadedLastQueue - FadedFirstQueue - 20);
            return Mathf.Clamp(shifted, FadedFirstQueue, FadedLastQueue);
        }

        /// <summary>Live cloned fade materials currently owned by this fader (for lifecycle checks).</summary>
        internal int CloneCount { get; private set; }
        /// <summary>Whether the actor depth pre-pass gate is currently enabled on this fader's clones.</summary>
        internal bool DepthOn => _depthSlot >= 0 && _depthOn;
        /// <summary>The bound actor depth pre-pass texture, or null when inactive.</summary>
        internal Texture? DepthTexture => _depthSlot >= 0 ? ActorFadeDepth.Texture(_depthSlot) : null;
        internal int DepthSlotForTest => _depthSlot;

        /// <summary>Lane B372: keeps the actor fade depth pre-pass material in sync with <see cref="SkinMirrorCull"/>.</summary>
        internal void SyncDepthMaterial(Renderer renderer, int submesh, Material? material)
        {
            if (_depthSlot >= 0 && material != null)
                ActorFadeDepth.SetMaterial(_depthSlot, renderer, submesh, material);
        }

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
        internal void Apply(ClassicLibrary.Instance model, float opacity) => Apply(model.Root, opacity);

        /// <summary><see cref="Apply(ClassicLibrary.Instance, float)"/> for the model rooted at <paramref name="root"/>.</summary>
        internal void Apply(GameObject root, float opacity)
        {
            if (_root != root) Dispose();
            if (opacity >= .999f)
            {
                Dispose();
                return;
            }
            _root = root;
            if (_original.Length == 0) Capture();
            if (_original.Length == 0) return;
            if (_depthSlot >= 0) BindDepth();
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

        /// <summary>
        /// Lane B249: the depth texture follows the frame's size; a clone reads the texture of the moment it was bound.
        /// </summary>
        private void BindDepth()
        {
            ActorFadeDepth.Prepare();
            // review (B249): the rule is the Remastered look's; Classic draws every layer as the game does (F7 live)
            bool on = ActorFadeDepth.ReadsDepth;
            if (on != _depthOn)
            {
                _depthOn = on;
                for (int i = 0; i < _tested.Count; i++) _tested[i].SetFloat(ActorFadeDepth.OnId, on ? 1f : 0f);
            }
            if (_depthVersion == ActorFadeDepth.Version) return;
            _depthVersion = ActorFadeDepth.Version;
            for (int i = 0; i < _tested.Count; i++) _tested[i].SetTexture(ActorFadeDepth.DepthId, ActorFadeDepth.Texture(_depthSlot));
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
            if (_depthSlot >= 0) ActorFadeDepth.Release(_depthSlot);
            _depthSlot = -1;
            _depthVersion = -1;
            _depthOn = false;
            _tested.Clear();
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
            var depth = new List<ActorFadeDepth.Draw>();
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
                    bool opaque = copy.GetFloat(DstBlendId) == 0f;
                    copy.renderQueue = FadedQueue(material.renderQueue, opaque);
                    // lane B336: faded characters never draw an opaque card core pass; UniversalForward fades the whole card.
                    if (copy.FindPass(ClassicMaterials.CardCorePassName) >= 0)
                        copy.SetShaderPassEnabled(ClassicMaterials.CardCorePassName, false);
                    if (copy.HasProperty(ClassicMaterials.CardCoreCutId))
                        copy.SetFloat(ClassicMaterials.CardCoreCutId, ClassicMaterials.CardCoreDisabled);
                    if (opaque)
                    {
                        copy.SetFloat(SrcBlendId, (float)BlendMode.SrcAlpha);
                        copy.SetFloat(DstBlendId, (float)BlendMode.OneMinusSrcAlpha);
                        copy.SetFloat(ZWriteId, 0f);
                        copy.SetFloat(AlphaToMaskId, 0f);
                        // lane B249: an opaque part goes to the actor's depth pre-pass; cards and lenses only read it
                        int depthPass = copy.FindPass(ActorFadeDepth.PassName);
                        if (depthPass >= 0) depth.Add(new ActorFadeDepth.Draw(_renderers[i], copy, j, depthPass));
                    }
                    copy.SetFloat(ActorAlphaId, 1f);
                    copies[j] = copy;
                    CloneCount++;
                    any = true;
                }
                _faded[i] = copies;
            }
            if (depth.Count > 0 && ActorFadeDepth.Supported)
            {
                _depthSlot = ActorFadeDepth.Take(depth.ToArray());
                if (_depthSlot >= 0)
                    for (int i = 0; i < _faded.Length; i++)
                        for (int j = 0; j < _faded[i].Length; j++)
                            // a uniform outside the Properties block: HasProperty says no, SetFloat still reaches it
                            if (_faded[i][j] is { } m && m.FindPass(ActorFadeDepth.PassName) >= 0)
                            {
                                m.SetFloat(ActorFadeDepth.OnId, 0f);
                                _tested.Add(m);
                            }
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