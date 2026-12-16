// FFXU (lane B116, hands-smooth): lightweight procedural eyelid-bone blink for swapped high-detail
// cutscene models (c101..c106, c108) driven by low-poly c00x motions.
// Pure C# implementation (MIT OR Apache-2.0).
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Looks.ModelDetail
{
    /// <summary>
    /// Unlike <c>c00x</c> (which blinks via <c>txAn</c> eye-texture swaps), high-detail cutscene models
    /// <c>c101</c>–<c>c108</c> blink via upper-eyelid bones rotated around local +X (~34 degrees, verified from
    /// <c>c102</c>'s resident blink motion). Lane B462: <c>c107</c> Rikku was once left to a <c>txAn</c> that no code
    /// drives on the swapped model; she has her lids now. A KO'd party member's lids shut (<see cref="Shut"/>).
    /// <para>
    /// Installed only on swapped <c>c00x -&gt; c10x</c> field instances (never on native cutscene <c>c10x</c> actors).
    /// On Auron (<c>c103</c>) and Lulu (<c>c106</c>), only the single visible eye's upper eyelid bone is driven
    /// (Auron's other eye is behind sunglasses/hair; Lulu's sweeping bangs cover her other eye). Lane B166: the lids are
    /// the rig map's <c>Eyelid.L</c>/<c>Eyelid.R</c> chains, named by the character's own side (Auron's is his
    /// <c>Eyelid.L</c>, Lulu's her <c>Eyelid.R</c>: the same elements the old number table held).
    /// </para>
    /// </summary>
    internal sealed class ProceduralBlink
    {
        private const float CloseSeconds = 0.065f;
        private const float HoldSeconds = 0.025f;
        private const float OpenSeconds = 0.105f;
        private const float BlinkDuration = CloseSeconds + HoldSeconds + OpenSeconds;
        /// <summary>Real seconds without a game update tick before treating the simulation as paused.</summary>
        private const float PauseIdleThreshold = 0.15f;

        private readonly struct BlinkSpec
        {
            /// <summary>The rig map's upper-eyelid chains to drive (lane B166: names, not element numbers).</summary>
            public readonly string[] Eyelids;
            public readonly float CloseAngleDeg;
            public BlinkSpec(string[] eyelids, float deg) { Eyelids = eyelids; CloseAngleDeg = deg; }
        }

        private static readonly string[] BothEyes = { Animation.CanonicalRig.EyelidL, Animation.CanonicalRig.EyelidR };

        private static readonly HashSet<string> Logged = new(StringComparer.OrdinalIgnoreCase); // models whose blink was logged

        // Which upper eyelids blink on each high-detail model, and their local +X pitch (verified from FFX_Data.vbf c10x
        // rigs; the elements are the rig map's Eyelid.* chains, written at first run).
        private static readonly Dictionary<string, BlinkSpec> Specs = new(StringComparer.OrdinalIgnoreCase)
        {
            ["c101"] = new BlinkSpec(BothEyes, 34f), // Tidus
            ["c102"] = new BlinkSpec(BothEyes, 34f), // Yuna (verified: resident2/0 rotates +34.2 deg around +X)
            ["c103"] = new BlinkSpec(new[] { Animation.CanonicalRig.EyelidL }, 34f), // Auron (his visible eye's lid)
            ["c104"] = new BlinkSpec(BothEyes, 30f), // Kimahri
            ["c105"] = new BlinkSpec(BothEyes, 34f), // Wakka
            ["c106"] = new BlinkSpec(new[] { Animation.CanonicalRig.EyelidR }, 34f), // Lulu (visible eye; bangs cover the other)
            // Lane B462: Rikku's HD model (shown for c007 in Remastered battle, lane B482) carries Eyelid.L/R like c102;
            // the game's c007 eye frames cannot drive it (other UVs), so it blinks and shuts its lids like the others.
            ["c107"] = new BlinkSpec(BothEyes, 34f),
            ["c108"] = new BlinkSpec(BothEyes, 34f), // Seymour
            // Lane B302: FFX-2 HD cutscene models carry Eyelid.L/Eyelid.R chains (pt 21/22, local rest 0,0,0).
            ["x2_c201"] = new BlinkSpec(BothEyes, 34f), // Yuna Gunner HD
            ["x2_c202"] = new BlinkSpec(BothEyes, 34f), // Rikku Thief HD
            // Lane B439: Yuna's HD wedding dress carries Eyelid.L/Eyelid.R chains like c102 (c043 has none).
            ["c121"] = new BlinkSpec(BothEyes, 34f),
        };

        private readonly Transform[] _lids;
        private readonly Quaternion[] _restRotations;
        private readonly float _closeAngleDeg;
        private double _phase;
        private double _period;
        private uint _lastUpdate;
        private bool _hasUpdate;
        private float _idleSeconds;
        private bool _blinking;
        /// <summary>Lane B462: how far the lids are held shut (0 open, 1 shut), eased towards <see cref="Shut"/>.</summary>
        private float _shutWeight;
        /// <summary>Seconds the lids take to shut on a KO, or to open again on revive.</summary>
        private const float ShutSeconds = .35f;

        /// <summary>
        /// Lane B462: true while the character is knocked out: the lids close smoothly and stay shut (no blinking)
        /// until it is false again (revived), when they open as smoothly and blinking carries on.
        /// </summary>
        internal bool Shut { get; set; }

        /// <summary>B462 review (self-test eye lines): how far the lids were closed at the last tick (0 open, 1 the full
        /// close angle), whether by a blink or by <see cref="Shut"/>; and the KO shut part alone.</summary>
        internal float LastWeight { get; private set; }
        internal float ShutWeight => _shutWeight;

        private ProceduralBlink(Transform[] lids, Quaternion[] rest, float closeAngleDeg, int seed)
        {
            _lids = lids;
            _restRotations = rest;
            _closeAngleDeg = closeAngleDeg;
            // Deterministic per-character interval (3.2..5.0 s) and starting phase so party members blink naturally.
            uint h = (uint)(seed * 2654435761u);
            _period = 3.2 + (h % 1800) / 1000.0;
            _phase = ((h >> 11) % 3000) / 1000.0;
        }

        /// <summary>
        /// Creates a procedural blink controller for a swapped <c>c10x</c> instance, or null if none applies. The lids are
        /// the shown model's <c>Eyelid.*</c> chains in its rig map (<paramref name="map"/>); a model without a usable map
        /// does not blink (it is logged once by <see cref="Animation.RigMaps"/>).
        /// </summary>
        internal static ProceduralBlink? TryCreate(string visualModel, Transform root, int seed, Animation.RigMap? map)
        {
            if (!Specs.TryGetValue(visualModel, out var spec) || map == null) return null;
            var wanted = new List<int>(spec.Eyelids.Length);
            foreach (var chain in spec.Eyelids)
            {
                var elements = map.ChainElements(chain);
                // the upper lid is the chain's first joint (the importer writes one per eye)
                if (elements.Length > 0) wanted.Add(elements[0]);
            }
            if (wanted.Count == 0) return null;
            var found = new List<Transform>(wanted.Count);
            var rest = new List<Quaternion>(wanted.Count);
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (!StateView3D.BoneDriver.TryParseSkeletonElement(t.name, out int elem) || !wanted.Contains(elem)) continue;
                found.Add(t);
                rest.Add(t.localRotation);
            }
            if (found.Count == 0) return null;
            if (Logged.Add(visualModel))
                Debug.Log($"ffx rig: {visualModel} blinks with {found.Count} lid(s) from its "
                    + $"{string.Join("/", spec.Eyelids)} chain(s), elements {string.Join(",", wanted)}");
            return new ProceduralBlink(found.ToArray(), rest.ToArray(), spec.CloseAngleDeg, seed);
        }

        /// <summary>The eyelid chains <paramref name="visualModel"/> blinks with (empty: none).</summary>
        internal static string[] Eyelids(string visualModel) =>
            Specs.TryGetValue(visualModel, out var spec) ? spec.Eyelids : Array.Empty<string>();

        /// <summary>For the tests: the lids this controller drives.</summary>
        internal int LidCount => _lids.Length;

        /// <summary>True if <paramref name="visualModel"/> has a verified procedural eyelid-bone blink profile.</summary>
        internal static bool Supported(string visualModel) => Specs.ContainsKey(visualModel);

        /// <summary>Computes normalized blink closure in [0, 1] at time <paramref name="t"/> within a blink.</summary>
        internal static float EvaluateWeight(double t)
        {
            if (t <= 0.0 || t >= BlinkDuration) return 0f;
            if (t < CloseSeconds)
            {
                float u = (float)(t / CloseSeconds);
                return u * u * (3f - 2f * u);
            }
            if (t < CloseSeconds + HoldSeconds) return 1f;
            float openU = (float)((t - CloseSeconds - HoldSeconds) / OpenSeconds);
            float inv = 1f - openU;
            return inv * inv * (3f - 2f * inv);
        }

        /// <summary>
        /// Advances blink timing at real-time speed across any render framerate (freezing once the game's 30 Hz
        /// simulation stops advancing for &gt;= 150 ms) and applies eyelid local rotation after <see cref="StateView3D.BoneDriver"/>.
        /// </summary>
        internal void Tick(uint gameUpdate, float deltaTime, bool paused = false)
        {
            if (paused)
                return;

            if (!_hasUpdate || gameUpdate != _lastUpdate)
            {
                _hasUpdate = true;
                _lastUpdate = gameUpdate;
                _idleSeconds = 0f;
            }
            else if (deltaTime > 0f)
            {
                _idleSeconds = Math.Min(_idleSeconds + deltaTime, 1f);
            }

            // lane B462: the lids ease shut on a KO and open on revive, on real time (any frame rate, any game speed)
            if (deltaTime > 0f && deltaTime < 0.25f)
                _shutWeight = Mathf.MoveTowards(_shutWeight, Shut ? 1f : 0f, deltaTime / ShutSeconds);

            // no blinking while shut: the next blink comes its own time after the eyes open again
            if (!Shut && _idleSeconds < PauseIdleThreshold && deltaTime > 0f && deltaTime < 0.25f)
            {
                _phase += deltaTime;
                if (_phase >= _period)
                {
                    _phase -= _period;
                    // Slight organic variation in next interval (3.2..5.0 s).
                    _period = 3.2 + ((_period * 1.6180339) % 1.8);
                }
            }

            float shut = _shutWeight * _shutWeight * (3f - 2f * _shutWeight);
            float w = Mathf.Max(EvaluateWeight(_phase), shut);
            LastWeight = w;
            if (w <= 1e-4f)
            {
                if (_blinking)
                {
                    _blinking = false;
                    for (int i = 0; i < _lids.Length; i++)
                    {
                        var lid = _lids[i];
                        if (lid != null) lid.localRotation = _restRotations[i];
                    }
                }
                return;
            }

            _blinking = true;
            Quaternion delta = Quaternion.Euler(_closeAngleDeg * w, 0f, 0f);
            for (int i = 0; i < _lids.Length; i++)
            {
                var lid = _lids[i];
                if (lid != null) lid.localRotation = _restRotations[i] * delta;
            }
        }

        /// <summary>For EditMode tests only: sets phase directly to test open/close/rest transitions.</summary>
        internal void SetPhaseForTest(double phase) => _phase = phase;
    }
}
