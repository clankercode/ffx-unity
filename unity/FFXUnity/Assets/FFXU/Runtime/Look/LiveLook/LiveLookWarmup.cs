// FFXU (lane B75, look-switch): progressive warm-up for switchable runs so the first F7 press stays under 16 ms.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.Effects.Remaster;
using FFXU.Runtime.Looks.AntiAliasing;
using FFXU.Runtime.Looks.Foliage;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks
{
    /// <summary>
    /// Installed by <see cref="LiveLookDriver"/> only when <see cref="LiveLook.Switchable"/> (never in pinned
    /// <c>--look=classic</c> or <c>--look=remastered</c> runs). Progressively warms the opposite look's shader variants
    /// (<c>FFXU_SHADOWS</c> off/on, <c>ShadowCaster</c>, ground shadow, foliage/flora, AA) at startup and on each room
    /// load, a few variants per frame, then destroys the temporary <see cref="ShaderVariantCollection"/> so resident
    /// memory cost is negligible.
    /// </summary>
    internal sealed class LiveLookWarmup : MonoBehaviour
    {
        private const int VariantsPerFrame = 4;

        private static readonly string[] ShadowedShaderNames =
        {
            "FFXU/Classic/Map",
            "FFXU/Classic/Character",
            "FFXU/Classic/Cloth",
            "FFXU/Foliage/Map",
            "FFXU/Flora/MossMap",
            "FFXU/Flora/PathMap",
            "FFXU/Flora/LakeMap",
        };

        private static readonly string[] ShadowedResourceShaders =
        {
            "FoliageGrass",
            "FloraCover",
            "FloraBush",
            "FloraDetail",
            "FloraVine",
            "FloraJointPlant",
            "FoliageMap",
            "FloraMossMap",
            "FloraPathMap",
            "FloraLakeMap",
        };

        private static readonly string[] PlainResourceShaders =
        {
            "FfxuGroundShadow",
            "FfxuSmaa",
            "FfxuFxaa",
            "FloraUnderwater",
            "UnderwaterLook",
            "FfxuRemasterFire",
            "FfxuPyreSmoke",
            "FfxuFootprint",
            "PathReliefBake",
        };

        private readonly HashSet<string> _warmedKeys = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<Material> _roomMaterials = new HashSet<Material>();
        private readonly List<Renderer> _actorRenderers = new List<Renderer>(16);
        private ShaderVariantCollection? _pending;
        private string _warmedRoom = "";
        private int _roomReadyFrames;

        private void Start()
        {
            if (!LiveLook.Switchable) { enabled = false; return; }
            WarmSubsystems();
            QueueStaticShaders();
        }

        private static void WarmSubsystems()
        {
            // Lane B75: pre-load AA materials & SMAA PostProcessData LUTs (avoids Resources.FindObjectsOfTypeAll on
            // first switch from Classic to Remastered) and JIT the lightweight Classic-switch helper paths at startup.
            AntiAliasingResources.IsSupported(AntiAliasingMode.Smaa);
            AntiAliasingResources.IsSupported(AntiAliasingMode.Fxaa);
            EffectReplacements.ForgetTaken();
            if (LiveLook.Classic) ShadowView.WarmLight();
        }

        private void Update()
        {
            if (!LiveLook.Switchable) { DropPending(); enabled = false; return; }
            StepPending();
            CheckRoom();
        }

        private void OnDestroy()
        {
            DropPending();
        }

        private void DropPending()
        {
            if (_pending != null)
            {
                Destroy(_pending);
                _pending = null;
            }
        }

        private void StepPending()
        {
            if (_pending == null) return;
            _pending.WarmUpProgressively(VariantsPerFrame);
            if (_pending.isWarmedUp) DropPending();
        }

        private ShaderVariantCollection EnsurePending()
        {
            if (_pending == null)
                _pending = new ShaderVariantCollection { name = "FFXU live-look warmup", hideFlags = HideFlags.HideAndDontSave };
            return _pending;
        }

        private void QueueStaticShaders()
        {
            int added = 0;
            foreach (var name in PlainResourceShaders)
            {
                var shader = Resources.Load<Shader>(name);
                if (shader == null) continue;
                if (TryAddVariant(shader, PassType.ScriptableRenderPipelineDefaultUnlit, Array.Empty<string>())) added++;
                if (TryAddVariant(shader, PassType.ScriptableRenderPipeline, Array.Empty<string>())) added++;
                if (TryAddVariant(shader, PassType.Normal, Array.Empty<string>())) added++;
            }

            string[] withShadows = { "FFXU_SHADOWS" };
            foreach (var name in ShadowedResourceShaders)
            {
                var shader = Resources.Load<Shader>(name);
                if (shader == null) continue;
                if (TryAddVariant(shader, PassType.ScriptableRenderPipeline, Array.Empty<string>())) added++;
                if (TryAddVariant(shader, PassType.ScriptableRenderPipeline, withShadows)) added++;
                if (TryAddVariant(shader, PassType.ScriptableRenderPipelineDefaultUnlit, Array.Empty<string>())) added++;
                if (TryAddVariant(shader, PassType.ScriptableRenderPipelineDefaultUnlit, withShadows)) added++;
                if (TryAddVariant(shader, PassType.Normal, Array.Empty<string>())) added++;
                if (TryAddVariant(shader, PassType.Normal, withShadows)) added++;
            }
            if (added > 0)
                Debug.Log($"ffxu look warmup: queued {added} static shader variant(s)");
        }

        private void CheckRoom()
        {
            var host = GameHost.Instance;
            var world = StateView3D.Instance;
            if (host == null || !host.Started || world == null) return;
            string room = world.MapLevel;
            if (string.IsNullOrEmpty(room) || world.ModelsPending > 0)
            {
                _roomReadyFrames = 0;
                return;
            }
            if (room == _warmedRoom) return;
            // Wait two frames after ModelsPending == 0 so FoliageRuntime.SetRoom and actors have settled.
            if (++_roomReadyFrames < 2) return;
            _warmedRoom = room;
            ShadowView.WarmRoom(room, world.MapParts);
            QueueRoomMaterials(host, world);
        }

        private void QueueRoomMaterials(GameHost host, StateView3D world)
        {
            _roomMaterials.Clear();
            var parts = world.MapParts;
            for (int i = 0; i < parts.Count; i++)
            {
                var r = parts[i].Renderer;
                if (r == null) continue;
                var shared = r.sharedMaterials;
                for (int j = 0; j < shared.Length; j++)
                    if (shared[j] != null) _roomMaterials.Add(shared[j]);
            }
            FoliageRuntime.Instance?.CollectWarmMaterials(_roomMaterials);
            var actors = host.View.Actors();
            for (int i = 0; i < actors.Count; i++)
            {
                _actorRenderers.Clear();
                if (!world.Renderers(actors[i].Actor.Slot, _actorRenderers)) continue;
                for (int r = 0; r < _actorRenderers.Count; r++)
                {
                    var shared = _actorRenderers[r].sharedMaterials;
                    for (int j = 0; j < shared.Length; j++)
                        if (shared[j] != null) _roomMaterials.Add(shared[j]);
                }
            }
            _actorRenderers.Clear();

            int added = 0;
            foreach (var m in _roomMaterials)
            {
                var shader = m.shader;
                if (shader == null || !IsShadowedShader(shader.name)) continue;
                var local = m.shaderKeywords;
                // Warm both FFXU_SHADOWS off (Classic) and FFXU_SHADOWS on (Remastered) for this exact material's keywords.
                if (TryAddVariant(shader, PassType.ScriptableRenderPipeline, local)) added++;
                var withShadows = AppendKeyword(local, "FFXU_SHADOWS");
                if (TryAddVariant(shader, PassType.ScriptableRenderPipeline, withShadows)) added++;
                // ShadowCaster pass uses a subset of local keywords (no FFX_FOG / FFX_PREMUL / FFX_COLOUR_MORPH).
                var casterKeywords = FilterShadowCasterKeywords(local);
                if (TryAddVariant(shader, PassType.ShadowCaster, casterKeywords)) added++;
            }
            _roomMaterials.Clear();
            if (added > 0)
                Debug.Log($"ffxu look warmup: queued {added} shader variant(s) for {world.MapLevel}");
        }

        private static bool IsShadowedShader(string name)
        {
            for (int i = 0; i < ShadowedShaderNames.Length; i++)
                if (string.Equals(name, ShadowedShaderNames[i], StringComparison.Ordinal)) return true;
            return false;
        }

        private static string[] AppendKeyword(string[] keywords, string extra)
        {
            for (int i = 0; i < keywords.Length; i++)
                if (string.Equals(keywords[i], extra, StringComparison.Ordinal)) return keywords;
            var result = new string[keywords.Length + 1];
            Array.Copy(keywords, result, keywords.Length);
            result[keywords.Length] = extra;
            return result;
        }

        private static string[] FilterShadowCasterKeywords(string[] keywords)
        {
            if (keywords.Length == 0) return keywords;
            var kept = new List<string>(keywords.Length);
            for (int i = 0; i < keywords.Length; i++)
            {
                var k = keywords[i];
                if (k is "FFX_FOG" or "FFX_PREMUL" or "FFX_COLOUR_MORPH") continue;
                kept.Add(k);
            }
            return kept.Count == 0 ? Array.Empty<string>() : kept.ToArray();
        }

        private bool TryAddVariant(Shader shader, PassType passType, string[] keywords)
        {
            string key = VariantKey(shader.name, passType, keywords);
            if (_warmedKeys.Contains(key)) return false;
            try
            {
                var variant = new ShaderVariantCollection.ShaderVariant(shader, passType, keywords);
                _warmedKeys.Add(key);
                EnsurePending().Add(variant);
                return true;
            }
            catch (ArgumentException)
            {
                _warmedKeys.Add(key);
                return false;
            }
        }

        private static string VariantKey(string shaderName, PassType passType, string[] keywords)
        {
            if (keywords.Length == 0) return $"{shaderName}|{(int)passType}|";
            var copy = (string[])keywords.Clone();
            Array.Sort(copy, StringComparer.Ordinal);
            return $"{shaderName}|{(int)passType}|{string.Join(",", copy)}";
        }
    }
}
