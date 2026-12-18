#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Interop;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B22 (baaj-models): the parts (models) of each character the game hides, as the game hides them.
    /// <c>Ch_ModelSetHide</c> sets a model's hide flag and hides the render instance's mesh segments of that model id:
    /// an event shows Rikku's face without goggles and hides the one with them (<c>Native_7080_ChrSetAltParts</c>),
    /// another hides any part (<c>Native_5054_ChrSetPartHide</c>). The state API's snapshot does not carry the flag:
    /// <see cref="FfxGame.HiddenPartsInto"/> reads it for the update drawn. A hidden submesh is cut away by its material's
    /// own alpha test (<c>_AlphaThreshold</c> above any alpha, a per-renderer property block), so no material is swapped
    /// and the look's materials stay as they are.
    /// </summary>
    internal sealed class HiddenParts
    {
        private static readonly int ThresholdId = Shader.PropertyToID("_AlphaThreshold");
        /// <summary>Above any alpha: <c>clip(a - threshold)</c> drops every pixel.</summary>
        internal const float CutAll = 2f;
        private byte[] _buffer = new byte[256];
        private readonly Dictionary<ushort, ulong> _masks = new();
        private long _decoded = -1;
        private readonly MaterialPropertyBlock _block = new();

        /// <summary>The hidden models of each slot for the update drawn (read once per decoded snapshot).</summary>
        public void Read(FfxGame game, long decoded, uint update)
        {
            if (decoded == _decoded) return;
            _decoded = decoded;
            int length = game.HiddenPartsInto(update, ref _buffer);
            Parse(_buffer, length, _masks);
        }

        /// <summary>
        /// <see cref="FfxGame.HiddenPartsInto"/>'s encoding into <paramref name="into"/> (cleared first): slot to mask.
        /// Ignores a short or foreign buffer.
        /// </summary>
        internal static void Parse(byte[] b, int length, Dictionary<ushort, ulong> into)
        {
            into.Clear();
            if (length < 12 || b[0] != (byte)'P' || b[1] != (byte)'R' || b[2] != (byte)'T' || b[3] != (byte)'H') return;
            int count = BitConverter.ToInt32(b, 8);
            for (int i = 0, at = 12; i < count && at + 12 <= length; i++, at += 12)
                into[BitConverter.ToUInt16(b, at)] = BitConverter.ToUInt64(b, at + 4);
        }

        /// <summary>The hidden models of <paramref name="slot"/> (bit i: model i).</summary>
        public ulong Mask(ushort slot) => _masks.TryGetValue(slot, out var m) ? m : 0;

        /// <summary>
        /// Shows or cuts away each submesh of <paramref name="model"/> by <paramref name="mask"/>, where it changed since
        /// <paramref name="applied"/> (what was last applied to this model, returned updated). A model whose submeshes carry
        /// no model id is left alone.
        /// </summary>
        public ulong Apply(ClassicLibrary.Instance model, ulong mask, ulong applied)
        {
            if (mask == applied) return applied;
            foreach (var part in model.Parts)
            {
                var r = part.Renderer;
                if (r == null) continue;
                var ids = part.SubmeshModels;
                for (int i = 0; i < ids.Length; i++)
                {
                    int id = ids[i];
                    if (id < 0 || id >= 64) continue;
                    ulong bit = 1UL << id;
                    if ((mask & bit) == (applied & bit)) continue;
                    r.GetPropertyBlock(_block, i);
                    if ((mask & bit) != 0) _block.SetFloat(ThresholdId, CutAll);
                    else
                    {
                        // back to the material's own threshold: drop the override
                        var material = i < r.sharedMaterials.Length ? r.sharedMaterials[i] : null;
                        _block.SetFloat(ThresholdId, material != null && material.HasProperty(ThresholdId) ? material.GetFloat(ThresholdId) : 0);
                    }
                    r.SetPropertyBlock(_block, i);
                }
            }
            return mask;
        }

        /// <summary>
        /// Lane B511: the models the game hides on a character it allocates for its menus (<c>TkCh_Allocate</c>'s fix-ups,
        /// <c>tk_ch_allocated</c>): Auron (key 3) hides model 1 and shows model 2 (his arm stays in his coat), Rikku (key 7)
        /// shows model 1. A menu figure of a character whose actor is not in the room
        /// (<see cref="StateView3D.LiveHiddenMask"/>) is shown with these.
        /// </summary>
        internal static ulong MenuDefault(string gameModel) =>
            string.Equals(gameModel, "c003", StringComparison.OrdinalIgnoreCase) ? 1UL << 1 : 0UL;

        /// <summary>
        /// Lane B542: the models of a character that go with its pose set rather than with its state: Auron's two right arms,
        /// model 1 (the free arm in the sleeve, posed by his battle motions) and model 2 (the arm tucked in his coat, posed by
        /// his field motions). The game swaps them as a pair (<c>Atel_SetChrAltParts</c>: one hidden, the other shown) and
        /// the menus' <c>TkCh_Allocate</c> takes the field's pair. Only one of them looks right on a given pose: the free arm
        /// on a field pose, or the tucked one on a battle pose, is an empty sleeve beside a stiff hand.
        /// </summary>
        internal static ulong PoseParts(string gameModel) =>
            string.Equals(gameModel, "c003", StringComparison.OrdinalIgnoreCase) ? (1UL << 1) | (1UL << 2) : 0UL;

        /// <summary>
        /// Lane B542: of <see cref="PoseParts"/>, those the game hides on the character in a battle: Auron hides model 2 and
        /// shows model 1 (logged by <c>--selftest-pose</c> in a battle: c003 on motion 0x31001, <c>hidden models 2</c>; in the
        /// field on 0x31064, <c>hidden models 1</c>). Every other party model hides none of its models in either.
        /// </summary>
        internal static ulong BattleDefault(string gameModel) =>
            string.Equals(gameModel, "c003", StringComparison.OrdinalIgnoreCase) ? 1UL << 2 : 0UL;

        /// <summary>
        /// Lane B542: <paramref name="game"/> (the hidden models of the character as the game has it) for a figure on a pose
        /// of <paramref name="battlePose"/>'s set: its pose-set parts (<see cref="PoseParts"/>) as the game has them in a
        /// battle (<see cref="BattleDefault"/>) or in the field and its menus (<see cref="MenuDefault"/>), the rest as they
        /// are. Null (no pose of either set: the rest pose) keeps <paramref name="game"/>.
        /// </summary>
        internal static ulong ForPose(ulong game, string gameModel, bool? battlePose)
        {
            ulong pose = PoseParts(gameModel);
            if (pose == 0UL || battlePose == null) return game;
            ulong set = battlePose.Value ? BattleDefault(gameModel) : MenuDefault(gameModel) & pose;
            return (game & ~pose) | set;
        }

        /// <summary>For the checks: the hidden models of a mask as a list ("2 5").</summary>
        internal static string Describe(ulong mask)
        {
            if (mask == 0) return "none";
            var parts = new List<string>();
            for (int i = 0; i < 64; i++) if ((mask & (1UL << i)) != 0) parts.Add(i.ToString());
            return string.Join(" ", parts);
        }
    }
}
