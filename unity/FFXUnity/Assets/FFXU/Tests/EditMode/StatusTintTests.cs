// SPDX-License-Identifier: MIT OR Apache-2.0
using System;
using System.Reflection;
using System.Runtime.InteropServices;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B326 (<c>zombie-pulse</c>): unit tests for <see cref="ActorStoneLook"/>'s
    /// <c>AHS2</c> actor shade-tint decoding, sub-update interpolation (×1..×4),
    /// Classic/Remastered parity, zero-work neutral steady state, and shader property wiring.
    /// </summary>
    public sealed class StatusTintTests
    {
        private static byte[] EncodeV2(
            uint update,
            params (ushort slot, ushort flags, float h, float s, float v, float w, float r, float g, float b)[] entries)
        {
            var buf = new byte[12 + entries.Length * 32];
            buf[0] = (byte)'A'; buf[1] = (byte)'H'; buf[2] = (byte)'S'; buf[3] = (byte)'2';
            BitConverter.GetBytes(update).CopyTo(buf, 4);
            BitConverter.GetBytes(entries.Length).CopyTo(buf, 8);
            for (int i = 0; i < entries.Length; i++)
            {
                int at = 12 + i * 32;
                BitConverter.GetBytes(entries[i].slot).CopyTo(buf, at);
                BitConverter.GetBytes(entries[i].flags).CopyTo(buf, at + 2);
                BitConverter.GetBytes(entries[i].h).CopyTo(buf, at + 4);
                BitConverter.GetBytes(entries[i].s).CopyTo(buf, at + 8);
                BitConverter.GetBytes(entries[i].v).CopyTo(buf, at + 12);
                BitConverter.GetBytes(entries[i].w).CopyTo(buf, at + 16);
                BitConverter.GetBytes(entries[i].r).CopyTo(buf, at + 20);
                BitConverter.GetBytes(entries[i].g).CopyTo(buf, at + 24);
                BitConverter.GetBytes(entries[i].b).CopyTo(buf, at + 28);
            }
            return buf;
        }

        private static byte[] EncodeV1(
            uint update,
            params (ushort slot, ushort flags, float h, float s, float v, float w)[] entries)
        {
            var buf = new byte[12 + entries.Length * 20];
            buf[0] = (byte)'A'; buf[1] = (byte)'H'; buf[2] = (byte)'S'; buf[3] = (byte)'V';
            BitConverter.GetBytes(update).CopyTo(buf, 4);
            BitConverter.GetBytes(entries.Length).CopyTo(buf, 8);
            for (int i = 0; i < entries.Length; i++)
            {
                int at = 12 + i * 20;
                BitConverter.GetBytes(entries[i].slot).CopyTo(buf, at);
                BitConverter.GetBytes(entries[i].flags).CopyTo(buf, at + 2);
                BitConverter.GetBytes(entries[i].h).CopyTo(buf, at + 4);
                BitConverter.GetBytes(entries[i].s).CopyTo(buf, at + 8);
                BitConverter.GetBytes(entries[i].v).CopyTo(buf, at + 12);
                BitConverter.GetBytes(entries[i].w).CopyTo(buf, at + 16);
            }
            return buf;
        }

        [Test]
        public void DecodesAhs2StatusPulsesInBothClassicAndRemastered()
        {
            var look = new ActorStoneLook();
            ushort tintFlag = ActorStoneLook.FlagTintActive;
            var u = EncodeV2(
                500,
                (0, tintFlag, 0f, 0f, 0f, -1f, 0.5625f, 1f, 0.5625f), // Zombie (green trough)
                (1, tintFlag, 0f, 0f, 0f, -1f, 1f, 0.5625f, 0.5625f), // Berserk (red trough)
                (2, tintFlag, 0f, 0f, 0f, -1f, 0.125f, 0.125f, 0.125f), // Curse (dark trough)
                (10, tintFlag, 0f, 0f, 0f, -1f, 0.5625f, 1f, 0.5625f) // Held weapon
            );
            look.LoadForTest(u, u.Length);
            look.BeginFrame(inBattle: true, level: "/btlmap/dome/dome06_a/", gameTime: 10.0, paused: false, cut: true);

            Assert.That(look.TintSlotCount, Is.EqualTo(4));
            Assert.That(look.RawTintOf(0), Is.EqualTo(new Vector3(0.5625f, 1f, 0.5625f)));
            Assert.That(look.RawTintOf(1), Is.EqualTo(new Vector3(1f, 0.5625f, 0.5625f)));
            Assert.That(look.RawTintOf(2), Is.EqualTo(new Vector3(0.125f, 0.125f, 0.125f)));
            Assert.That(look.RawTintOf(99), Is.EqualTo(Vector3.one));

            foreach (bool classic in new[] { true, false })
            {
                look.Evaluate(0, inBattle: true, classic: classic, blend: 1f, cut: false, invScale: 1f,
                    out var hsv, out var stone, out var zTint);
                Assert.That(hsv, Is.EqualTo(ActorStoneLook.DefaultHsv));
                Assert.That(stone, Is.EqualTo(Vector4.zero));
                Assert.That(zTint, Is.EqualTo(new Vector4(0.5625f, 1f, 0.5625f, 1f)));

                look.Evaluate(1, inBattle: true, classic: classic, blend: 1f, cut: false, invScale: 1f,
                    out _, out _, out var bTint);
                Assert.That(bTint, Is.EqualTo(new Vector4(1f, 0.5625f, 0.5625f, 1f)));

                look.Evaluate(2, inBattle: true, classic: classic, blend: 1f, cut: false, invScale: 1f,
                    out _, out _, out var cTint);
                Assert.That(cTint, Is.EqualTo(new Vector4(0.125f, 0.125f, 0.125f, 1f)));

                look.Evaluate(10, inBattle: true, classic: classic, blend: 1f, cut: false, invScale: 1f,
                    out _, out _, out var wTint);
                Assert.That(wTint, Is.EqualTo(new Vector4(0.5625f, 1f, 0.5625f, 1f)));
            }
        }

        [Test]
        public void LegacyAhsvBufferKeepsNeutralTint()
        {
            var look = new ActorStoneLook();
            ushort flags = ActorStoneLook.FlagHsvEnabled | ActorStoneLook.FlagHsvValid | ActorStoneLook.FlagStoneBattle;
            var u = EncodeV1(100, (3, flags, 0f, -256f, -16f, 256f));
            look.LoadForTest(u, u.Length);
            look.BeginFrame(inBattle: true, level: "/btlmap/kino/kino04_a/", gameTime: 1.0, paused: false, cut: true);

            Assert.That(look.TintSlotCount, Is.EqualTo(0));
            look.Evaluate(3, inBattle: true, classic: true, blend: 1f, cut: false, invScale: 1f,
                out var hsv, out _, out var tint);
            Assert.That(hsv.y, Is.EqualTo(-256f).Within(1e-3f));
            Assert.That(tint, Is.EqualTo(ActorStoneLook.DefaultTint));
        }

        [Test]
        public void InterpolatesPulseSmoothlyBetweenUpdatesAndAcrossNeutralOmission()
        {
            var look = new ActorStoneLook();
            ushort tintFlag = ActorStoneLook.FlagTintActive;
            var prev = EncodeV2(100, (0, tintFlag, 0f, 0f, 0f, -1f, 0.80f, 1f, 0.80f));
            var cur = EncodeV2(101, (0, tintFlag, 0f, 0f, 0f, -1f, 0.60f, 1f, 0.60f));
            look.LoadForTest(cur, cur.Length, prev, prev.Length);
            look.BeginFrame(inBattle: true, level: "/btlmap/dome/dome06_a/", gameTime: 5.0, paused: false, cut: false);

            // Five sub-update samples (as at 120 Hz / ×1..×4): strictly monotonic, no 30 Hz step.
            float[] blends = { 0f, 0.25f, 0.5f, 0.75f, 1f };
            float[] expectedR = { 0.80f, 0.75f, 0.70f, 0.65f, 0.60f };
            foreach (bool classic in new[] { true, false })
            {
                for (int i = 0; i < blends.Length; i++)
                {
                    look.Evaluate(0, inBattle: true, classic: classic, blend: blends[i], cut: false, invScale: 1f,
                        out _, out _, out var tint);
                    Assert.That(tint.x, Is.EqualTo(expectedR[i]).Within(1e-4f));
                    Assert.That(tint.y, Is.EqualTo(1f).Within(1e-4f));
                    Assert.That(tint.z, Is.EqualTo(expectedR[i]).Within(1e-4f));
                    Assert.That(tint.w, Is.EqualTo(1f).Within(1e-4f));
                }
            }

            // Cut snaps immediately to current update.
            look.Evaluate(0, inBattle: true, classic: false, blend: 0.25f, cut: true, invScale: 1f,
                out _, out _, out var cutTint);
            Assert.That(cutTint.x, Is.EqualTo(0.60f).Within(1e-4f));

            // When the next update reaches neutral (1,1,1), the native side omits the entry;
            // interpolation still blends smoothly from previous tinted update to (1,1,1).
            var neutral = EncodeV2(102);
            look.LoadForTest(neutral, neutral.Length, cur, cur.Length);
            look.Evaluate(0, inBattle: true, classic: false, blend: 0.5f, cut: false, invScale: 1f,
                out _, out _, out var returnTint);
            Assert.That(returnTint.x, Is.EqualTo(0.80f).Within(1e-4f));
            Assert.That(returnTint.y, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(returnTint.z, Is.EqualTo(0.80f).Within(1e-4f));
        }

        [Test]
        public void ClearsImmediatelyOnBattleExitAndTracksDefaultState()
        {
            var look = new ActorStoneLook();
            ushort tintFlag = ActorStoneLook.FlagTintActive;
            var u = EncodeV2(200, (0, tintFlag, 0f, 0f, 0f, -1f, 0.5625f, 1f, 0.5625f));
            look.LoadForTest(u, u.Length);
            look.BeginFrame(inBattle: true, level: "/btlmap/dome/dome06_a/", gameTime: 2.0, paused: false, cut: true);

            Assert.That(ActorStoneLook.IsDefault(ActorStoneLook.DefaultHsv, Vector4.zero, ActorStoneLook.DefaultTint), Is.True);
            Assert.That(ActorStoneLook.IsDefault(ActorStoneLook.DefaultHsv, Vector4.zero, new Vector4(0.5625f, 1f, 0.5625f, 1f)), Is.False);

            // Leaving battle clears immediately so tint never leaks to field.
            look.BeginFrame(inBattle: false, level: "/map/dome/dome06/", gameTime: 2.1, paused: false, cut: false);
            Assert.That(look.TintSlotCount, Is.EqualTo(0));
            look.Evaluate(0, inBattle: false, classic: false, blend: 1f, cut: false, invScale: 1f,
                out _, out _, out var fieldTint);
            Assert.That(fieldTint, Is.EqualTo(ActorStoneLook.DefaultTint));
        }

        [Test]
        public void CharacterAndClothShadersDeclareActorTintAndApplyPreservesExistingBlock()
        {
            foreach (var name in new[] { "ClassicCharacter", "ClassicCloth" })
            {
                var shader = Resources.Load<Shader>(name);
                Assert.That(shader, Is.Not.Null, $"{name} shader loaded");
                var mat = new Material(shader);
                var mesh = new Mesh();
                var go = new GameObject($"StatusTintTest_{name}");
                try
                {
                    Assert.That(mat.HasProperty(ActorStoneLook.ActorTintId), Is.True, $"{name} declares _FfxuActorTint");
                    Assert.That(mat.GetVector(ActorStoneLook.ActorTintId), Is.EqualTo(ActorStoneLook.DefaultTint),
                        $"{name} defaults _FfxuActorTint to (1,1,1,1)");

                    var mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = mat;
                    var inst = new ClassicLibrary.Instance(go);
                    inst.Parts.Add(new ClassicLibrary.Part(mr, mesh, default, 0, 0));

                    // Pre-existing property (e.g. ActorFader / HiddenParts) must be preserved on write.
                    int alphaId = Shader.PropertyToID("_AlphaThreshold");
                    var seed = new MaterialPropertyBlock();
                    seed.SetFloat(alphaId, 0.42f);
                    mr.SetPropertyBlock(seed, 0);

                    var look = new ActorStoneLook();
                    var appliedHsv = ActorStoneLook.DefaultHsv;
                    var appliedStone = Vector4.zero;
                    var appliedTint = ActorStoneLook.DefaultTint;

                    // Steady neutral state does zero work (does not add _FfxuActorTint to block).
                    look.Apply(0, inst, inBattle: true, classic: false, blend: 1f, cut: false,
                        ref appliedHsv, ref appliedStone, ref appliedTint);
                    Assert.That(appliedTint, Is.EqualTo(ActorStoneLook.DefaultTint));
                    var check = new MaterialPropertyBlock();
                    mr.GetPropertyBlock(check, 0);
                    Assert.That(check.GetFloat(alphaId), Is.EqualTo(0.42f).Within(1e-4f));

                    // Zombie green tint writes _FfxuActorTint while preserving _AlphaThreshold.
                    var zBuf = EncodeV2(1, (0, ActorStoneLook.FlagTintActive, 0f, 0f, 0f, -1f, 0.5625f, 1f, 0.5625f));
                    look.LoadForTest(zBuf, zBuf.Length);
                    look.Apply(0, inst, inBattle: true, classic: false, blend: 1f, cut: true,
                        ref appliedHsv, ref appliedStone, ref appliedTint);
                    Assert.That(appliedTint, Is.EqualTo(new Vector4(0.5625f, 1f, 0.5625f, 1f)));
                    mr.GetPropertyBlock(check, 0);
                    Assert.That(check.GetVector(ActorStoneLook.ActorTintId),
                        Is.EqualTo(new Vector4(0.5625f, 1f, 0.5625f, 1f)));
                    Assert.That(check.GetFloat(alphaId), Is.EqualTo(0.42f).Within(1e-4f));

                    // ResetModel returns _FfxuActorTint to neutral (1,1,1,1) without instancing materials.
                    ActorStoneLook.ResetModel(inst);
                    mr.GetPropertyBlock(check, 0);
                    Assert.That(check.GetVector(ActorStoneLook.ActorTintId), Is.EqualTo(ActorStoneLook.DefaultTint));
                    Assert.That(mr.sharedMaterial, Is.SameAs(mat), "Apply/ResetModel must never instance materials");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(go);
                    UnityEngine.Object.DestroyImmediate(mesh);
                    UnityEngine.Object.DestroyImmediate(mat);
                }
            }
        }

        [Test]
        public void SingleUpdateWithoutPreviousDoesNotBlendFromWhite()
        {
            var look = new ActorStoneLook();
            var cur = EncodeV2(10, (0, ActorStoneLook.FlagTintActive, 0f, 0f, 0f, -1f, 0.5625f, 1f, 0.5625f));
            look.LoadForTest(cur, cur.Length);
            look.BeginFrame(inBattle: true, level: "/btlmap/dome/dome06_a/", gameTime: 1.0, paused: false, cut: false);

            // With no distinct previous snapshot (e.g. previousUpdate == update), blend < 1 must not lerp from (1,1,1).
            look.Evaluate(0, inBattle: true, classic: false, blend: 0.25f, cut: false, invScale: 1f,
                out _, out _, out var tint);
            Assert.That(tint, Is.EqualTo(new Vector4(0.5625f, 1f, 0.5625f, 1f)));
        }

        [Test]
        public void RoomChangeClearsPreviousTintWithoutLeakingIntoNextRoom()
        {
            var look = new ActorStoneLook();
            var roomA = EncodeV2(100, (0, ActorStoneLook.FlagTintActive, 0f, 0f, 0f, -1f, 0.25f, 0.25f, 0.25f));
            var roomBNeutral = EncodeV2(101);
            look.LoadForTest(roomBNeutral, roomBNeutral.Length, roomA, roomA.Length);
            look.BeginFrame(inBattle: false, level: "/map/bsil/bsil01/", gameTime: 1.0, paused: false, cut: true);

            // Transitioning from room A to room B clears _prev so room A's cutscene tint cannot bleed into room B.
            look.LoadForTest(roomBNeutral, roomBNeutral.Length, roomA, roomA.Length);
            look.BeginFrame(inBattle: false, level: "/map/bsil/bsil02/", gameTime: 1.1, paused: false, cut: false);
            look.Evaluate(0, inBattle: false, classic: false, blend: 0.5f, cut: false, invScale: 1f,
                out _, out _, out var tint);
            Assert.That(tint, Is.EqualTo(ActorStoneLook.DefaultTint));
        }

        [Test]
        public void ApplyForceRewritesAfterMeshSwapAndAllocatesZeroBytes()
        {
            var shader = Resources.Load<Shader>("ClassicCharacter");
            Assert.That(shader, Is.Not.Null);
            var mat = new Material(shader);
            var mesh = new Mesh();
            var go = new GameObject("StatusTintAllocTest");
            try
            {
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                var inst = new ClassicLibrary.Instance(go);
                inst.Parts.Add(new ClassicLibrary.Part(mr, mesh, default, 0, 0));

                var look = new ActorStoneLook();
                var prev = EncodeV2(50, (0, ActorStoneLook.FlagTintActive, 0f, 0f, 0f, -1f, 0.80f, 1f, 0.80f));
                var cur = EncodeV2(51, (0, ActorStoneLook.FlagTintActive, 0f, 0f, 0f, -1f, 0.60f, 1f, 0.60f));
                var neutral = EncodeV2(52);
                var appliedHsv = ActorStoneLook.DefaultHsv;
                var appliedStone = Vector4.zero;
                var appliedTint = ActorStoneLook.DefaultTint;

                // Force rewrite reapplies an identical tint after an in-place mesh/submesh swap (e.g. F7 hair swap).
                look.LoadForTest(cur, cur.Length, prev, prev.Length);
                look.BeginFrame(inBattle: true, level: "/btlmap/bsil/bsil01_a/", gameTime: 2.0, paused: false, cut: false);
                look.Apply(0, inst, inBattle: true, classic: false, blend: 1f, cut: false,
                    ref appliedHsv, ref appliedStone, ref appliedTint);
                // Clear renderer MPB as a newly added submesh would appear, then verify force:true restores it.
                mr.SetPropertyBlock(null, 0);
                look.Apply(0, inst, inBattle: true, classic: false, blend: 1f, cut: false,
                    ref appliedHsv, ref appliedStone, ref appliedTint, force: true);
                var check = new MaterialPropertyBlock();
                mr.GetPropertyBlock(check, 0);
                Assert.That(check.GetVector(ActorStoneLook.ActorTintId), Is.EqualTo(new Vector4(0.60f, 1f, 0.60f, 1f)));
                Assert.That(mr.sharedMaterial, Is.SameAs(mat));

                // Warm up dictionaries & MPB, then assert strictly 0 managed bytes allocated per frame.
                if (AllocCounter.TotalBytes() < 0) Assert.Ignore(AllocCounter.NotMeasurable);
                for (int w = 0; w < 4; w++)
                {
                    look.LoadForTest(cur, cur.Length, prev, prev.Length);
                    look.BeginFrame(inBattle: true, level: "/btlmap/bsil/bsil01_a/", gameTime: 2.1 + w * 0.016, paused: false, cut: false);
                    look.Apply(0, inst, inBattle: true, classic: false, blend: 0.25f * w, cut: false,
                        ref appliedHsv, ref appliedStone, ref appliedTint);
                }

                long bestPulsing = Allocations.LeastBytes(() =>
                {
                    long best = long.MaxValue;
                    for (int trial = 0; trial < 8; trial++)
                    {
                        float b = (trial & 1) == 0 ? 0.3f : 0.7f;
                        long mem0 = AllocCounter.TotalBytes();
                        look.LoadForTest(cur, cur.Length, prev, prev.Length);
                        look.BeginFrame(inBattle: true, level: "/btlmap/bsil/bsil01_a/", gameTime: 3.0 + trial * 0.016, paused: false, cut: false);
                        look.Apply(0, inst, inBattle: true, classic: false, blend: b, cut: false,
                            ref appliedHsv, ref appliedStone, ref appliedTint);
                        long bytes = AllocCounter.Since(mem0);
                        if (bytes >= 0 && bytes < best) best = bytes;
                    }
                    return best == long.MaxValue ? -1 : best;
                });
                Assert.That(bestPulsing, Is.EqualTo(0L), "active status pulse Apply must allocate 0 bytes/frame");

                // Neutral steady state must also allocate 0 bytes/frame.
                look.LoadForTest(neutral, neutral.Length, neutral, neutral.Length);
                look.BeginFrame(inBattle: true, level: "/btlmap/bsil/bsil01_a/", gameTime: 4.0, paused: false, cut: false);
                look.Apply(0, inst, inBattle: true, classic: false, blend: 1f, cut: false,
                    ref appliedHsv, ref appliedStone, ref appliedTint);
                long bestNeutral = Allocations.LeastBytes(() =>
                {
                    long best = long.MaxValue;
                    for (int trial = 0; trial < 8; trial++)
                    {
                        long mem0 = AllocCounter.TotalBytes();
                        look.LoadForTest(neutral, neutral.Length, neutral, neutral.Length);
                        look.BeginFrame(inBattle: true, level: "/btlmap/bsil/bsil01_a/", gameTime: 4.1 + trial * 0.016, paused: false, cut: false);
                        look.Apply(0, inst, inBattle: true, classic: false, blend: 1f, cut: false,
                            ref appliedHsv, ref appliedStone, ref appliedTint);
                        long bytes = AllocCounter.Since(mem0);
                        if (bytes >= 0 && bytes < best) best = bytes;
                    }
                    return best == long.MaxValue ? -1 : best;
                });
                Assert.That(bestNeutral, Is.EqualTo(0L), "neutral steady state must allocate 0 bytes/frame");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(mat);
            }
        }

        [Test]
        public void TruncatedInvalidAndNonFiniteAhs2BuffersAreHandledSafely()
        {
            var look = new ActorStoneLook();
            // Wrong version magic ("AHS9") is ignored.
            var badMagic = EncodeV2(1, (0, ActorStoneLook.FlagTintActive, 0f, 0f, 0f, -1f, 0.5f, 1f, 0.5f));
            badMagic[3] = (byte)'9';
            look.LoadForTest(badMagic, badMagic.Length);
            Assert.That(look.TintSlotCount, Is.EqualTo(0));

            // Negative count is ignored.
            var negCount = EncodeV2(2);
            BitConverter.GetBytes(-5).CopyTo(negCount, 8);
            look.LoadForTest(negCount, negCount.Length);
            Assert.That(look.TintSlotCount, Is.EqualTo(0));

            // Non-finite tint clears FlagTintActive while keeping valid HSV; truncated second entry is skipped safely.
            var two = EncodeV2(
                3,
                (0, (ushort)(ActorStoneLook.FlagTintActive | ActorStoneLook.FlagHsvEnabled | ActorStoneLook.FlagHsvValid), 0f, -128f, 0f, 128f, float.NaN, 1f, 1f),
                (1, ActorStoneLook.FlagTintActive, 0f, 0f, 0f, -1f, 0.5f, 1f, 0.5f)
            );
            look.LoadForTest(two, 12 + 32 + 10); // second entry truncated
            Assert.That(look.TintSlotCount, Is.EqualTo(0));
            look.Evaluate(0, inBattle: true, classic: true, blend: 1f, cut: true, invScale: 1f,
                out var hsv, out _, out var tint);
            Assert.That(hsv.y, Is.EqualTo(-128f).Within(1e-3f));
            Assert.That(tint, Is.EqualTo(ActorStoneLook.DefaultTint));
        }

        [Test]
        public void DevSetBattleStatusRefusesWhenDevFlagIsOffAndStaysIsolatedToInterop()
        {
            using var releaseGame = new FfxGame(allowDevBattleWin: false);
            Assert.That(releaseGame.DevSetBattleStatus(0, 0x0002, 0, 0), Is.False);

            // Only FFXU.Interop.FfxGame may declare a DllImport for ffxu_dev_set_battle_status.
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                string name = asm.GetName().Name ?? "";
                if (!name.StartsWith("FFXU", StringComparison.Ordinal)) continue;
                foreach (var type in asm.GetTypes())
                {
                    foreach (var m in type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        var dll = m.GetCustomAttribute<DllImportAttribute>();
                        if (dll == null) continue;
                        string entry = string.IsNullOrEmpty(dll.EntryPoint) ? m.Name : dll.EntryPoint;
                        if (entry == "ffxu_dev_set_battle_status")
                            Assert.That(type, Is.EqualTo(typeof(FfxGame)), "ffxu_dev_set_battle_status P/Invoke must stay in FfxGame");
                    }
                }
            }
        }
    }
}
