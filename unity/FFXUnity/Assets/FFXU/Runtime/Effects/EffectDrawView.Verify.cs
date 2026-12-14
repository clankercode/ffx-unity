// FFXU (lane B76, fx-capture-cost): the effects capture's fast paths checked against the old ones on live captures.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace FFXU.Runtime.Effects
{
    public sealed partial class EffectDrawView
    {
        /// <summary>
        /// Lane B76: <c>--fx-verify</c> runs the capture's steps as they were before the lane beside the fast ones on every
        /// capture read (the decode, each draw's primitives, Sanitise, the blend's starts) and compares them bit for bit.
        /// It logs <c>ffx fx-verify:</c> lines: a total every 120 captures, the same total once more when the player
        /// ends (lane B315), and each step that differs (the first 20).
        /// For the checks only: it costs about as much as the old paths did.
        /// </summary>
        internal static readonly bool Verify = GameSettings.Flag("fx-verify");

        /// <summary>For the checks: captures compared and steps that differed.</summary>
        internal static long VerifiedCaptures { get; private set; }
        internal static long VerifyMismatches { get; private set; }
        internal static long VerifiedStarts { get; private set; }
        // lane B315: the size of the last capture compared, for the total when the player ends (no capture at hand)
        private static int _lastVerifyDraws, _lastVerifyVertices;
        private static bool _verifyEndHooked;

        // Lane B315: with --fx-verify on, the total is logged once more when the player ends, however few captures
        // there were (a short self-test used to end before the first of the every-120 lines).
        static EffectDrawView()
        {
            if (Verify) HookVerifyTotalAtEnd();
        }

        /// <summary>
        /// Lane B315: makes <see cref="LogVerifyTotalAtEnd"/> run when the player ends. <see cref="Application.quitting"/>
        /// is the one hook every orderly end passes through: a self-test's <c>SelfTestExit.Quit</c>, a window's close
        /// and the PC menu's quit are all <see cref="Application.Quit"/>, and it is raised before the teardown
        /// (<c>OnApplicationQuit</c>, <c>OnDestroy</c>), so the line lands right after a self-test's PASS line and
        /// whether or not a view ever compared a capture (then with 0). A killed or crashed player cannot log it.
        /// Asked again, it adds no second handler. Without the flag nothing is hooked.
        /// </summary>
        internal static void HookVerifyTotalAtEnd()
        {
            if (_verifyEndHooked) return;
            _verifyEndHooked = true;
            Application.quitting += LogVerifyTotalAtEnd;
        }

        private static void LogVerifyTotalAtEnd() => Debug.Log(VerifyTotal() + " at the end of the run");

        /// <summary>The total: what was compared, and the size of the last capture that was.</summary>
        private static string VerifyTotal() =>
            $"ffx fx-verify: {VerifiedCaptures} captures, {VerifiedStarts} blended starts, {VerifyMismatches} mismatches " +
            $"(last: {_lastVerifyDraws} draws, {_lastVerifyVertices} vertices)";

        /// <summary>For the checks: the counters as a run left them.</summary>
        internal static void SetVerifyCountsForTest(long captures, long starts, long mismatches, int lastDraws = 0, int lastVertices = 0)
        {
            VerifiedCaptures = captures; VerifiedStarts = starts; VerifyMismatches = mismatches;
            _lastVerifyDraws = lastDraws; _lastVerifyVertices = lastVertices;
        }

        /// <summary>For the checks: counters and hook as at the start of a player (the hook it added is the check's to remove).</summary>
        internal static void ResetVerifyForTest()
        {
            SetVerifyCountsForTest(0, 0, 0);
            _verifyEndHooked = false;
        }

        private Frame _verifyFrame;
        private int[] _verifyIndices = Array.Empty<int>();
        private Vector3[] _verifyPositions = Array.Empty<Vector3>();
        private Vector3[] _verifyStartPositions = Array.Empty<Vector3>();
        private Vector4[] _verifyStartColours = Array.Empty<Vector4>();

        private static void VerifyFail(string what)
        {
            VerifyMismatches++;
            if (VerifyMismatches <= 20) Debug.LogError($"ffx fx-verify: MISMATCH {what}");
        }

        private static bool SameBits<T>(T[] a, T[] b, int count) where T : struct =>
            MemoryMarshal.AsBytes(a.AsSpan(0, count)).SequenceEqual(MemoryMarshal.AsBytes(b.AsSpan(0, count)));

        /// <summary>The decode: the same bytes decoded the old way, every field and array compared.</summary>
        private void VerifyDecode(byte[] bytes, int length, bool decoded)
        {
            _verifyFrame ??= new Frame();
            var r = _verifyFrame;
            bool reference = r.Decode(bytes, length, true);
            VerifiedCaptures++;
            if (reference != decoded) { VerifyFail($"decode result {decoded} vs {reference}"); return; }
            if (!decoded) return;
            var c = Capture;
            _lastVerifyDraws = c.Draws.Count; _lastVerifyVertices = c.VertexCount;
            if (c.Update != r.Update || c.GlowAfterMain != r.GlowAfterMain || c.VertexCount != r.VertexCount
                || c.IndexCount != r.IndexCount || c.BlendCount != r.BlendCount || c.Draws.Count != r.Draws.Count
                || c.Events.Count != r.Events.Count || c.DistortionFlags != r.DistortionFlags || c.DistortionVertices != r.DistortionVertices
                || c.DistortionIndices != r.DistortionIndices || BitConverter.SingleToInt32Bits(c.Blur) != BitConverter.SingleToInt32Bits(r.Blur))
            { VerifyFail($"capture {c.Update}: header or counts differ"); return; }
            for (int i = 0; i < c.Draws.Count; i++)
            {
                var a = c.Draws[i]; var b = r.Draws[i];
                if (a.Key != b.Key || a.Flags != b.Flags || !ReferenceEquals(a.Texture, b.Texture) && a.Texture != b.Texture
                    || a.LineList != b.LineList || a.First != b.First || a.Vertices != b.Vertices || a.IndexFirst != b.IndexFirst
                    || a.IndexCount != b.IndexCount || a.Pass != b.Pass || a.Technique != b.Technique || a.AddressU != b.AddressU
                    || a.AddressV != b.AddressV || a.BlendAt != b.BlendAt)
                { VerifyFail($"capture {c.Update}: draw {i} differs"); return; }
            }
            for (int i = 0; i < c.Events.Count; i++)
            {
                var a = c.Events[i]; var b = r.Events[i];
                if (a.Kind != b.Kind || a.Word0 != b.Word0 || a.Word1 != b.Word1)
                { VerifyFail($"capture {c.Update}: event {i} differs"); return; }
            }
            if (!SameBits(c.Positions, r.Positions, c.VertexCount)) VerifyFail($"capture {c.Update}: positions differ");
            if (!SameBits(c.Colours, r.Colours, c.VertexCount)) VerifyFail($"capture {c.Update}: colours differ");
            if (!SameBits(c.Uvs, r.Uvs, c.VertexCount)) VerifyFail($"capture {c.Update}: uvs differ");
            if (!SameBits(c.Indices, r.Indices, c.IndexCount)) VerifyFail($"capture {c.Update}: indices differ");
            if (!SameBits(c.Blends, r.Blends, c.BlendCount)) VerifyFail($"capture {c.Update}: blend states differ");
            if (c.DistortionVertices > 0)
            {
                if (!SameBits(c.DistortionPositions, r.DistortionPositions, c.DistortionVertices)) VerifyFail($"capture {c.Update}: distortion positions differ");
                if (!SameBits(c.DistortionUvs, r.DistortionUvs, c.DistortionVertices)) VerifyFail($"capture {c.Update}: distortion uvs differ");
                if (!SameBits(c.DistortionColours, r.DistortionColours, c.DistortionVertices)) VerifyFail($"capture {c.Update}: distortion colours differ");
            }
            if (c.DistortionIndices > 0 && !SameBits(c.DistortionTriangles, r.DistortionTriangles, c.DistortionIndices))
                VerifyFail($"capture {c.Update}: distortion triangles differ");
            var flags = c.VertexFlags();
            for (int i = 0; i < c.VertexCount; i++)
            {
                byte want = (byte)((ValidPoint(r.Positions[i]) ? Frame.PointValid : 0) | (Unset(r.Colours[i]) ? 0 : Frame.ColourSet));
                if (flags[i] != want) { VerifyFail($"capture {c.Update}: vertex {i} flags {flags[i]} vs {want}"); break; }
            }
            if (VerifiedCaptures % 120 == 0)
                Debug.Log(VerifyTotal());
        }

        /// <summary>A draw's primitives: the old per-corner checks on the same draw, compared with what the flags gave.</summary>
        private void VerifyPrimitives(Draw d, int first, int used, bool checkUv, bool checkColour = true, bool groundSpecialUv = false)
        {
            Grow(ref _verifyIndices, first + d.IndexCount + 3);
            int old = AppendPrimitives(Capture, d, _verifyIndices, first, checkUv, checkColour, groundSpecialUv);
            if (old != used || !_indices.AsSpan(first, used - first).SequenceEqual(_verifyIndices.AsSpan(first, old - first)))
                VerifyFail($"capture {Capture.Update}: primitives of draw at {d.First} differ ({used - first} vs {old - first} indices)");
        }

        /// <summary>Sanitise: the old pass over a copy of the positions, before the capture's own.</summary>
        private void VerifySanitiseBefore()
        {
            Grow(ref _verifyPositions, Capture.VertexCount);
            Array.Copy(Capture.Positions, _verifyPositions, Capture.VertexCount);
            Sanitise(_verifyPositions, Capture.VertexCount);
        }

        private void VerifySanitiseAfter()
        {
            if (!SameBits(Capture.Positions, _verifyPositions, Capture.VertexCount))
                VerifyFail($"capture {Capture.Update}: sanitised positions differ");
            var flags = Capture.VertexFlags();
            for (int i = 0; i < Capture.VertexCount; i++)
                if ((flags[i] & Frame.PointValid) == 0) { VerifyFail($"capture {Capture.Update}: vertex {i} still out of range"); break; }
        }

        /// <summary>The blend's starts: the old per-vertex Blendable tests, compared with what the kept flags gave.</summary>
        private void VerifyStarts()
        {
            _blend.StartsReference(Capture, ref _verifyStartPositions, ref _verifyStartColours);
            int n = _blend.StartVertices;
            VerifiedStarts++;
            if (!SameBits(_blend.StartPositions, _verifyStartPositions, n)) VerifyFail($"capture {Capture.Update}: blend start positions differ");
            if (!SameBits(_blend.StartColours, _verifyStartColours, n)) VerifyFail($"capture {Capture.Update}: blend start colours differ");
        }
    }
}
