// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B193, petrify-look): per-actor game HSV pass and Remastered stone surface state.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Interop;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B193 (<c>petrify-look</c>): reads each actor's native HSV pass parameters
    /// (<c>graphicEnableHSV</c> / <c>graphicSetHSVParam</c>) and Petrify (stone) status
    /// (<c>BtlChr +0xdce</c> / <c>+0x606</c> bit 2 and <c>g_EtChr +0x17</c> bit 0) from
    /// <see cref="FfxGame.ActorHsvInto"/>, drives smooth game-clock stone transitions in
    /// Remastered (with no pop across ×1/×2/×4), and uploads <c>_FfxuHsvScale</c> and
    /// <c>_FfxuStoneParams</c> per submesh via <see cref="MaterialPropertyBlock"/> without
    /// clobbering <see cref="HiddenParts"/>, <see cref="Effects.ClothView"/>, or
    /// <see cref="Looks.Hair.PartyHairRuntime"/>.
    /// </summary>
    internal sealed class ActorStoneLook
    {
        internal const ushort FlagHsvEnabled = 1;
        internal const ushort FlagStoneBattle = 2;
        internal const ushort FlagStoneEt = 4;
        internal const ushort FlagHsvValid = 8;
        /// <summary>Lane B326: character shade colour tint (<c>Ch +0x330/+0x33c/+0x348</c>) differs from neutral (1, 1, 1).</summary>
        internal const ushort FlagTintActive = 16;

        internal static readonly int HsvScaleId = Shader.PropertyToID("_FfxuHsvScale");
        internal static readonly int StoneParamsId = Shader.PropertyToID("_FfxuStoneParams");
        internal static readonly int ActorTintId = Shader.PropertyToID("_FfxuActorTint");

        /// <summary>Inactive HSV sentinel (<c>w = -1</c>, matching the game's reset value).</summary>
        internal static readonly Vector4 DefaultHsv = new Vector4(0f, 0f, 0f, -1f);
        /// <summary>Fallback classic stone HSV when stone status is set without an active game HSV param.</summary>
        internal static readonly Vector4 FallbackStoneHsv = new Vector4(0f, -256f, 0f, 256f);
        /// <summary>Neutral actor shade colour tint (<c>(1, 1, 1, 1)</c>).</summary>
        internal static readonly Vector4 DefaultTint = Vector4.one;

        /// <summary>Remastered stone transition durations in game-clock seconds (smooth at ×1/×2/×4).</summary>
        internal const float TransitionInSeconds = 0.38f;
        internal const float TransitionOutSeconds = 0.22f;

        /// <summary>Diagnostic flag (<c>--no-petrify-look</c>) to capture before pictures without B193.</summary>
        internal static bool Disabled => _disabled;
        private static readonly bool _disabled = GameSettings.Flag("no-petrify-look");
        /// <summary>Diagnostic flag (<c>--no-status-tint</c>) to capture before pictures/cost without B326.</summary>
        internal static bool TintDisabled => _tintDisabled;
        private static readonly bool _tintDisabled = GameSettings.Flag("no-status-tint");

        internal readonly struct Entry
        {
            public readonly ushort Flags;
            public readonly Vector4 Hsv;
            public readonly Vector3 Tint;

            public Entry(ushort flags, Vector4 hsv) : this(flags, hsv, Vector3.one) { }

            public Entry(ushort flags, Vector4 hsv, Vector3 tint)
            {
                Flags = flags;
                Hsv = hsv;
                Tint = tint;
            }

            public bool HsvEnabled => (Flags & FlagHsvEnabled) != 0;
            public bool HsvValid => (Flags & FlagHsvValid) != 0 && Hsv.w >= 0f;
            public bool StoneBattle => (Flags & FlagStoneBattle) != 0;
            public bool StoneEt => (Flags & FlagStoneEt) != 0;
            public bool IsStone => StoneBattle || StoneEt;
            public bool HasTint => (Flags & FlagTintActive) != 0;
        }

        private sealed class SlotTransition
        {
            public float RawWeight;
            public float Seed;
        }

        private byte[] _buffer = new byte[256];
        private Dictionary<ushort, Entry> _cur = new();
        private Dictionary<ushort, Entry> _prev = new();
        private readonly Dictionary<ushort, SlotTransition> _transitions = new();
        private readonly List<ushort> _drop = new();
        private readonly MaterialPropertyBlock _block = new();
        private static MaterialPropertyBlock? _resetBlock;
        private static readonly List<Material> SharedMaterialsScratch = new(16);
        private long _decoded = -1;
        private uint _curUpdate;
        private bool _hasPrevFrame;
        private double _lastGameTime = -1.0;
        private string _lastLevel = "";
        private bool _lastInBattle;

        /// <summary>Diagnostic count of currently petrified slots (for self-tests).</summary>
        public int StoneSlotCount
        {
            get
            {
                int n = 0;
                foreach (var kv in _cur)
                    if (kv.Value.IsStone) n++;
                return n;
            }
        }

        /// <summary>Diagnostic count of slots currently carrying a non-neutral game shade tint (for self-tests).</summary>
        public int TintSlotCount
        {
            get
            {
                int n = 0;
                foreach (var kv in _cur)
                    if (kv.Value.HasTint) n++;
                return n;
            }
        }

        /// <summary>Current raw shade tint RGB of <paramref name="slot"/> (neutral <see cref="Vector3.one"/> when absent).</summary>
        internal Vector3 RawTintOf(ushort slot) =>
            _cur.TryGetValue(slot, out var e) && e.HasTint ? e.Tint : Vector3.one;

        /// <summary>Reads the update's actor HSV / tint / stone table once per decoded snapshot.</summary>
        public void Read(FfxGame game, long decoded, uint update) => Read(game, decoded, update, update);

        /// <summary>
        /// Reads the actor HSV / tint / stone tables matching <paramref name="update"/> and
        /// <paramref name="previousUpdate"/> once per decoded snapshot. When <paramref name="previousUpdate"/>
        /// equals the last read update, reuses the cached dictionary without an extra native call;
        /// otherwise fetches the exact previous update from the native ring buffer so ×2/×4 interpolation
        /// never skips or steps.
        /// </summary>
        public void Read(FfxGame game, long decoded, uint update, uint previousUpdate)
        {
            if (decoded == _decoded) return;
            bool canSwap = _decoded >= 0 && previousUpdate == _curUpdate && previousUpdate != update;
            _decoded = decoded;
            if (canSwap)
            {
                var swap = _prev;
                _prev = _cur;
                _cur = swap;
                _hasPrevFrame = true;
            }
            else if (previousUpdate != update)
            {
                int prevLen = game.ActorHsvInto(previousUpdate, ref _buffer);
                Parse(_buffer, prevLen, _prev);
                _hasPrevFrame = true;
            }
            else
            {
                _prev.Clear();
                _hasPrevFrame = false;
            }
            int length = game.ActorHsvInto(update, ref _buffer);
            Parse(_buffer, length, _cur);
            _curUpdate = update;
        }

        /// <summary>For EditMode tests: advances current/previous native buffers directly.</summary>
        internal void LoadForTest(byte[]? currentBytes, int currentLength, byte[]? previousBytes = null, int previousLength = 0)
        {
            _prev.Clear();
            _hasPrevFrame = previousBytes != null;
            if (previousBytes != null) Parse(previousBytes, previousLength, _prev);
            if (currentBytes != null) Parse(currentBytes, currentLength, _cur);
            else _cur.Clear();
        }

        internal static void Parse(byte[]? b, int length, Dictionary<ushort, Entry> into)
        {
            into.Clear();
            if (b == null || length < 12 || length > b.Length || b[0] != (byte)'A' || b[1] != (byte)'H' || b[2] != (byte)'S')
                return;
            bool v2;
            if (b[3] == (byte)'2') v2 = true;
            else if (b[3] == (byte)'V') v2 = false;
            else return;
            int stride = v2 ? 32 : 20;
            int count = BitConverter.ToInt32(b, 8);
            if (count <= 0) return;
            for (int i = 0, at = 12; i < count && at + stride <= length; i++, at += stride)
            {
                ushort slot = BitConverter.ToUInt16(b, at);
                ushort flags = BitConverter.ToUInt16(b, at + 2);
                float h = BitConverter.ToSingle(b, at + 4);
                float s = BitConverter.ToSingle(b, at + 8);
                float v = BitConverter.ToSingle(b, at + 12);
                float w = BitConverter.ToSingle(b, at + 16);
                if (!float.IsFinite(h) || !float.IsFinite(s) || !float.IsFinite(v) || !float.IsFinite(w))
                    continue;
                Vector3 tint = Vector3.one;
                if (v2)
                {
                    float r = BitConverter.ToSingle(b, at + 20);
                    float g = BitConverter.ToSingle(b, at + 24);
                    float bl = BitConverter.ToSingle(b, at + 28);
                    if (float.IsFinite(r) && float.IsFinite(g) && float.IsFinite(bl))
                        tint = new Vector3(Mathf.Clamp(r, 0f, 2f), Mathf.Clamp(g, 0f, 2f), Mathf.Clamp(bl, 0f, 2f));
                    else
                        flags = (ushort)(flags & ~FlagTintActive);
                }
                into[slot] = new Entry(flags, new Vector4(h, s, v, w), tint);
            }
        }

        /// <summary>True when <paramref name="slot"/> is currently petrified according to the game (battle-only, respects <c>--no-petrify-look</c>).</summary>
        public bool IsPetrified(ushort slot) => !_disabled && _lastInBattle && RawIsPetrified(slot);

        /// <summary>True when <paramref name="slot"/> was petrified on the immediately preceding update (prevents ragdoll on same-update shatter).</summary>
        public bool WasPetrified(ushort slot) => !_disabled && _lastInBattle && _prev.Count > 0 && _prev.TryGetValue(slot, out var e) && e.IsStone;

        /// <summary>Raw game Petrify status ignoring <c>--no-petrify-look</c> (for diagnostic self-tests and A/B benchmarks).</summary>
        internal bool RawIsPetrified(ushort slot) => _cur.Count > 0 && _cur.TryGetValue(slot, out var e) && e.IsStone;

        /// <summary>True when any slot currently reports raw game Petrify status (ignores <c>--no-petrify-look</c>).</summary>
        internal bool HasRawStone => StoneSlotCount > 0;

        /// <summary>True while any slot has an active Remastered stone transition.</summary>
        public bool HasActiveTransitions => !_disabled && _transitions.Count > 0;

        /// <summary>True when <paramref name="hsv"/> and <paramref name="stone"/> match the default cleared shader state.</summary>
        public static bool IsDefault(Vector4 hsv, Vector4 stone) =>
            NearlyEqual(hsv, DefaultHsv) && NearlyEqual(stone, Vector4.zero);

        /// <summary>True when <paramref name="hsv"/>, <paramref name="stone"/>, and <paramref name="tint"/> match the default cleared shader state.</summary>
        public static bool IsDefault(Vector4 hsv, Vector4 stone, Vector4 tint) =>
            NearlyEqual(hsv, DefaultHsv) && NearlyEqual(stone, Vector4.zero) && NearlyEqual(tint, DefaultTint);

        /// <summary>Current smoothed Remastered stone weight (0..1) for <paramref name="slot"/>.</summary>
        public float StoneWeightOf(ushort slot) =>
            _transitions.TryGetValue(slot, out var t) ? Smooth(t.RawWeight) : 0f;

        /// <summary>
        /// Advances game-clock transitions for the frame. Clears all transition state immediately
        /// when leaving a battle or changing levels so petrify never sticks after battle.
        /// </summary>
        public void BeginFrame(bool inBattle, string level, double gameTime, bool paused, bool cut)
        {
            bool levelChanged = _lastLevel.Length > 0 && !string.Equals(_lastLevel, level, StringComparison.Ordinal);
            bool leftBattle = _lastInBattle && !inBattle;
            if (levelChanged || leftBattle)
            {
                _transitions.Clear();
                _prev.Clear();
                _hasPrevFrame = false;
                if (leftBattle)
                    _cur.Clear();
                _lastLevel = level;
                _lastInBattle = inBattle;
                _lastGameTime = gameTime;
                return;
            }
            _lastLevel = level;
            _lastInBattle = inBattle;

            float dt = ComputeGameDt(gameTime, paused, cut);

            // Ensure every currently petrified slot has a transition entry.
            if (inBattle && _cur.Count > 0)
            {
                foreach (var kv in _cur)
                {
                    if (!kv.Value.IsStone) continue;
                    if (!_transitions.TryGetValue(kv.Key, out var tr))
                    {
                        tr = new SlotTransition
                        {
                            Seed = ((kv.Key * 37u + 13u) % 97u) / 97f,
                            RawWeight = 0f,
                        };
                        _transitions[kv.Key] = tr;
                    }
                }
            }

            if (_transitions.Count == 0) return;

            _drop.Clear();
            foreach (var kv in _transitions)
            {
                ushort slot = kv.Key;
                var tr = kv.Value;
                bool wantStone = inBattle && RawIsPetrified(slot);
                if (wantStone)
                {
                    tr.RawWeight = dt > 0f
                        ? Mathf.Min(1f, tr.RawWeight + dt / TransitionInSeconds)
                        : tr.RawWeight;
                }
                else
                {
                    tr.RawWeight = dt > 0f
                        ? Mathf.Max(0f, tr.RawWeight - dt / TransitionOutSeconds)
                        : tr.RawWeight;
                    if (tr.RawWeight <= 1e-4f)
                        _drop.Add(slot);
                }
            }
            for (int i = 0; i < _drop.Count; i++)
                _transitions.Remove(_drop[i]);
        }

        private float ComputeGameDt(double gameTime, bool paused, bool cut)
        {
            if (paused)
            {
                _lastGameTime = gameTime;
                return 0f;
            }
            if (_lastGameTime < 0.0 || cut)
            {
                _lastGameTime = gameTime;
                return 0f;
            }
            double delta = gameTime - _lastGameTime;
            _lastGameTime = gameTime;
            if (delta < 0.0 || delta > 0.5) return 0f;
            return (float)delta;
        }

        /// <summary>
        /// Computes the interpolated game HSV vector (<c>_FfxuHsvScale</c>) and Remastered stone
        /// parameters (<c>_FfxuStoneParams</c>) for <paramref name="slot"/> this frame.
        /// Pure logic, directly testable in EditMode.
        /// </summary>
        internal void Evaluate(
            ushort slot,
            bool inBattle,
            bool classic,
            float blend,
            bool cut,
            float invScale,
            out Vector4 hsvScale,
            out Vector4 stoneParams,
            int holderSlot = -1)
        {
            Evaluate(slot, inBattle, classic, blend, cut, invScale, out hsvScale, out stoneParams, out _, holderSlot);
        }

        /// <summary>
        /// Computes the interpolated game HSV vector (<c>_FfxuHsvScale</c>), Remastered stone
        /// parameters (<c>_FfxuStoneParams</c>), and game shade colour tint (<c>_FfxuActorTint</c>)
        /// for <paramref name="slot"/> this frame. Pure logic, directly testable in EditMode.
        /// </summary>
        internal void Evaluate(
            ushort slot,
            bool inBattle,
            bool classic,
            float blend,
            bool cut,
            float invScale,
            out Vector4 hsvScale,
            out Vector4 stoneParams,
            out Vector4 actorTint,
            int holderSlot = -1)
        {
            Entry cur = default;
            Entry prev = default;
            bool hasCur = _cur.TryGetValue(slot, out cur);
            bool hasPrev = !cut && _prev.TryGetValue(slot, out prev);

            // 0. Game actor shade colour tint (both Classic and Remastered; Zombie/Berserk/Curse pulses & Ch_SetShadeCol).
            if (_tintDisabled)
            {
                actorTint = DefaultTint;
            }
            else
            {
                bool blendPrev = !cut && _hasPrevFrame;
                Vector3 curTint = (hasCur && cur.HasTint) ? cur.Tint : Vector3.one;
                Vector3 prevTint = (blendPrev && hasPrev && prev.HasTint) ? prev.Tint : Vector3.one;
                Vector3 rgb = blendPrev ? Vector3.Lerp(prevTint, curTint, Mathf.Clamp01(blend)) : curTint;
                actorTint = new Vector4(rgb.x, rgb.y, rgb.z, 1f);
            }

            if (_disabled)
            {
                hsvScale = DefaultHsv;
                stoneParams = Vector4.zero;
                return;
            }

            // 1. Game HSV pass (both Classic and Remastered).
            bool curHsv = hasCur && cur.HsvEnabled && cur.HsvValid;
            bool prevHsv = hasPrev && prev.HsvEnabled && prev.HsvValid;
            if (curHsv)
            {
                if (prevHsv)
                    hsvScale = Vector4.Lerp(prev.Hsv, cur.Hsv, Mathf.Clamp01(blend));
                else
                    hsvScale = cur.Hsv;
            }
            else if (inBattle && hasCur && cur.IsStone)
            {
                // Safety fallback: battle reports petrified before/without an observed HSV call.
                hsvScale = FallbackStoneHsv;
            }
            else
            {
                hsvScale = DefaultHsv;
            }

            // 2. Remastered stone surface (never active in Classic or outside battle).
            if (classic || !inBattle)
            {
                stoneParams = Vector4.zero;
                return;
            }

            if (_transitions.TryGetValue(slot, out var tr) && tr.RawWeight > 1e-4f)
            {
                float w = Smooth(tr.RawWeight);
                stoneParams = new Vector4(w, 1f, Mathf.Clamp(invScale, 0.2f, 2.5f), tr.Seed);
            }
            else if (holderSlot >= 0 && holderSlot != slot
                && _transitions.TryGetValue((ushort)holderSlot, out var holderTr) && holderTr.RawWeight > 1e-4f)
            {
                // In Remastered, held weapons and armour (e.g. forearm shield) petrify with their holder
                // so bright blue shields do not float on a stone arm; Classic stays per-instance faithful.
                float w = Smooth(holderTr.RawWeight);
                stoneParams = new Vector4(w, 1f, Mathf.Clamp(invScale, 0.2f, 2.5f), holderTr.Seed);
                if (hsvScale.w < 0f)
                {
                    ushort hSlot = (ushort)holderSlot;
                    Entry hCur = default;
                    Entry hPrev = default;
                    bool hasHCur = _cur.TryGetValue(hSlot, out hCur);
                    bool hasHPrev = !cut && _prev.TryGetValue(hSlot, out hPrev);
                    if (hasHCur && hCur.HsvEnabled && hCur.HsvValid)
                        hsvScale = (hasHPrev && hPrev.HsvEnabled && hPrev.HsvValid)
                            ? Vector4.Lerp(hPrev.Hsv, hCur.Hsv, Mathf.Clamp01(blend))
                            : hCur.Hsv;
                    else if (hasHCur && hCur.IsStone)
                        hsvScale = FallbackStoneHsv;
                }
            }
            else
            {
                stoneParams = Vector4.zero;
            }
        }

        /// <summary>
        /// Applies <c>_FfxuHsvScale</c>, <c>_FfxuStoneParams</c>, and <c>_FfxuActorTint</c> to every
        /// character/cloth submesh of <paramref name="model"/> only when the values changed from
        /// <paramref name="appliedHsv"/> / <paramref name="appliedStone"/> / <paramref name="appliedTint"/>
        /// (zero work in steady state).
        /// </summary>
        public void Apply(
            ushort slot,
            ClassicLibrary.Instance model,
            bool inBattle,
            bool classic,
            float blend,
            bool cut,
            ref Vector4 appliedHsv,
            ref Vector4 appliedStone,
            ref Vector4 appliedTint,
            int holderSlot = -1,
            bool force = false)
        {
            float invScale = (!classic && inBattle && _transitions.Count > 0) ? StoneInvScaleOf(model) : 1f;
            Evaluate(slot, inBattle, classic, blend, cut, invScale, out var hsv, out var stone, out var tint, holderSlot);
            if (!force && NearlyEqual(hsv, appliedHsv) && NearlyEqual(stone, appliedStone) && NearlyEqual(tint, appliedTint))
                return;
            WriteModel(model, _block, hsv, stone, tint);
            appliedHsv = hsv;
            appliedStone = stone;
            appliedTint = tint;
        }

        /// <summary>Clears any cached transition state for <paramref name="slot"/> (actor replaced/removed).</summary>
        public void ClearSlot(ushort slot) => _transitions.Remove(slot);

        /// <summary>Resets all HSV/stone/tint overrides on a pooled or retired model instance.</summary>
        public static void ResetModel(ClassicLibrary.Instance? model)
        {
            if (model == null) return;
            var block = _resetBlock ??= new MaterialPropertyBlock();
            WriteModel(model, block, DefaultHsv, Vector4.zero, DefaultTint);
        }

        private static void WriteModel(
            ClassicLibrary.Instance model,
            MaterialPropertyBlock block,
            Vector4 hsv,
            Vector4 stone,
            Vector4 tint)
        {
            var parts = model.Parts;
            for (int p = 0; p < parts.Count; p++)
            {
                var r = parts[p].Renderer;
                if (r == null) continue;
                SharedMaterialsScratch.Clear();
                r.GetSharedMaterials(SharedMaterialsScratch);
                for (int s = 0; s < SharedMaterialsScratch.Count; s++)
                {
                    var m = SharedMaterialsScratch[s];
                    if (m == null || (!m.HasProperty(HsvScaleId) && !m.HasProperty(StoneParamsId) && !m.HasProperty(ActorTintId)))
                        continue;
                    r.GetPropertyBlock(block, s);
                    block.SetVector(HsvScaleId, hsv);
                    block.SetVector(StoneParamsId, stone);
                    block.SetVector(ActorTintId, tint);
                    r.SetPropertyBlock(block, s);
                }
            }
            SharedMaterialsScratch.Clear();
        }

        /// <summary>
        /// Normalizes procedural stone frequency to the character's local mesh size so both human-sized
        /// party members (~18 units) and large monsters (Basilisk ~35 units) have balanced grain &amp; cracks.
        /// </summary>
        internal static float StoneInvScaleOf(ClassicLibrary.Instance model)
        {
            float maxExtent = 0f;
            var parts = model.Parts;
            for (int i = 0; i < parts.Count; i++)
            {
                var mesh = parts[i].Mesh;
                if (mesh == null) continue;
                var sz = mesh.bounds.size;
                float e = Mathf.Max(sz.x, Mathf.Max(sz.y, sz.z));
                if (e > maxExtent) maxExtent = e;
            }
            if (maxExtent <= 1f) return 1f;
            // Reference character height ~18 game units -> invScale 1.0.
            // Sublinear (sqrt) so large monsters get slightly larger stone blocks, not microscopic grit.
            return Mathf.Clamp(Mathf.Sqrt(18f / maxExtent), 0.35f, 1.8f);
        }

        internal static float Smooth(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        private static bool NearlyEqual(Vector4 a, Vector4 b) =>
            Mathf.Abs(a.x - b.x) < 1e-4f && Mathf.Abs(a.y - b.y) < 1e-4f
            && Mathf.Abs(a.z - b.z) < 1e-4f && Mathf.Abs(a.w - b.w) < 1e-4f;
    }
}
