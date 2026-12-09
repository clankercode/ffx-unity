// SPDX-License-Identifier: MIT OR Apache-2.0
using System;
using FFXU.Runtime;
using FFXU.Runtime.Effects.Remaster;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B193 (<c>petrify-look</c>): unit tests for <see cref="ActorStoneLook"/>,
    /// <see cref="StoneCrumble"/>, <see cref="BattlerInfo.Stone"/>, and the character/chunk shaders.
    /// </summary>
    public sealed class PetrifyLookTests
    {
        private static byte[] Encode(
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
        public void DecodesAndInterpolatesGameHsvInBothLooks()
        {
            var look = new ActorStoneLook();
            ushort flags = ActorStoneLook.FlagHsvEnabled | ActorStoneLook.FlagHsvValid | ActorStoneLook.FlagStoneBattle;

            var u1 = Encode(100, (3, flags, 0f, -128f, -8f, 128f));
            var u2 = Encode(101, (3, flags, 0f, -256f, -16f, 256f));
            look.LoadForTest(u2, u2.Length, u1, u1.Length);
            look.BeginFrame(inBattle: true, "/btlmap/kino/kino04_a/", gameTime: 10.0, paused: false, cut: true);

            Assert.That(look.IsPetrified(3), Is.True);
            Assert.That(look.IsPetrified(4), Is.False);

            // Classic look: gets exact interpolated game HSV, zero Remastered stone surface.
            look.Evaluate(3, inBattle: true, classic: true, blend: 0.5f, cut: false, invScale: 1f,
                out var hsvClassic, out var stoneClassic);
            Assert.That(hsvClassic.y, Is.EqualTo(-192f).Within(1e-3f));
            Assert.That(hsvClassic.z, Is.EqualTo(-12f).Within(1e-3f));
            Assert.That(hsvClassic.w, Is.EqualTo(192f).Within(1e-3f));
            Assert.That(stoneClassic, Is.EqualTo(Vector4.zero));

            // Cut uses current update directly.
            look.Evaluate(3, inBattle: true, classic: true, blend: 0.5f, cut: true, invScale: 1f,
                out var hsvCut, out _);
            Assert.That(hsvCut.y, Is.EqualTo(-256f).Within(1e-3f));
        }

        [Test]
        public void RemasteredStoneTransitionsSmoothlyInAndOutAndClearsAfterBattle()
        {
            var look = new ActorStoneLook();
            ushort stoneFlags = ActorStoneLook.FlagStoneBattle | ActorStoneLook.FlagStoneEt
                | ActorStoneLook.FlagHsvEnabled | ActorStoneLook.FlagHsvValid;
            var petrified = Encode(200, (4, stoneFlags, 0f, -256f, 0f, 256f));

            look.LoadForTest(petrified, petrified.Length);
            look.BeginFrame(true, "/btlmap/kino/kino04_a/", 1.0, paused: false, cut: true);
            Assert.That(look.StoneWeightOf(4), Is.EqualTo(0f).Within(1e-5f), "starts smoothly at 0 (no pop)");

            // Halfway into transition in (~0.19s game time).
            look.BeginFrame(true, "/btlmap/kino/kino04_a/", 1.19, paused: false, cut: false);
            float midIn = look.StoneWeightOf(4);
            Assert.That(midIn, Is.GreaterThan(0.3f).And.LessThan(0.7f));

            // Paused frame must freeze transition.
            look.BeginFrame(true, "/btlmap/kino/kino04_a/", 1.35, paused: true, cut: false);
            Assert.That(look.StoneWeightOf(4), Is.EqualTo(midIn).Within(1e-5f));

            // Complete transition in.
            look.BeginFrame(true, "/btlmap/kino/kino04_a/", 1.60, paused: false, cut: false);
            Assert.That(look.StoneWeightOf(4), Is.EqualTo(1f).Within(1e-5f));

            look.Evaluate(4, inBattle: true, classic: false, blend: 1f, cut: false, invScale: 0.9f,
                out var hsvRem, out var stoneRem);
            Assert.That(hsvRem.y, Is.EqualTo(-256f).Within(1e-3f));
            Assert.That(stoneRem.x, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(stoneRem.y, Is.EqualTo(1f).Within(1e-4f));

            // Soft / Esuna cures Petrify: smooth quick fade out.
            look.LoadForTest(Array.Empty<byte>(), 0, petrified, petrified.Length);
            look.BeginFrame(true, "/btlmap/kino/kino04_a/", 1.71, paused: false, cut: false);
            float midOut = look.StoneWeightOf(4);
            Assert.That(midOut, Is.GreaterThan(0.2f).And.LessThan(0.8f));

            look.BeginFrame(true, "/btlmap/kino/kino04_a/", 1.95, paused: false, cut: false);
            Assert.That(look.StoneWeightOf(4), Is.EqualTo(0f).Within(1e-5f));

            // Re-petrify, then leave battle: clears immediately and never sticks.
            look.LoadForTest(petrified, petrified.Length);
            look.BeginFrame(true, "/btlmap/kino/kino04_a/", 2.0, paused: false, cut: true);
            look.BeginFrame(true, "/btlmap/kino/kino04_a/", 2.5, paused: false, cut: false);
            Assert.That(look.StoneWeightOf(4), Is.EqualTo(1f).Within(1e-5f));

            look.BeginFrame(false, "/map/kino/kino04/", 2.6, paused: false, cut: false);
            Assert.That(look.StoneWeightOf(4), Is.EqualTo(0f).Within(1e-5f));
            look.Evaluate(4, inBattle: false, classic: false, blend: 1f, cut: false, invScale: 1f,
                out var hsvField, out var stoneField);
            Assert.That(hsvField, Is.EqualTo(ActorStoneLook.DefaultHsv));
            Assert.That(stoneField, Is.EqualTo(Vector4.zero));
        }

        [Test]
        public void FallbackStoneHsvAppliesWhenBattleStoneHasNoObservedHsv()
        {
            var look = new ActorStoneLook();
            var buf = Encode(300, (12, ActorStoneLook.FlagStoneBattle, 0f, 0f, 0f, -1f));
            look.LoadForTest(buf, buf.Length);
            look.BeginFrame(true, "/btlmap/kino/kino04_a/", 5.0, paused: false, cut: true);

            look.Evaluate(12, inBattle: true, classic: true, blend: 1f, cut: false, invScale: 1f,
                out var hsv, out var stone);
            Assert.That(hsv, Is.EqualTo(ActorStoneLook.FallbackStoneHsv));
            Assert.That(stone, Is.EqualTo(Vector4.zero));
        }

        [Test]
        public void ForeignOrTruncatedBuffersAreIgnoredSafely()
        {
            var look = new ActorStoneLook();
            var bad = new byte[] { (byte)'X', (byte)'Y', (byte)'Z', (byte)'W', 0, 0, 0, 0, 1, 0, 0, 0 };
            look.LoadForTest(bad, bad.Length);
            Assert.That(look.StoneSlotCount, Is.EqualTo(0));
            Assert.That(look.IsPetrified(0), Is.False);
        }

        [Test]
        public void HeldPropInheritsStoneInRemasteredOnly()
        {
            var look = new ActorStoneLook();
            ushort flags = ActorStoneLook.FlagHsvEnabled | ActorStoneLook.FlagHsvValid | ActorStoneLook.FlagStoneBattle;
            var u = Encode(10, (0, flags, 0f, -256f, -64f, 0f));
            look.LoadForTest(u, u.Length);
            look.BeginFrame(inBattle: true, level: "kino04", gameTime: 0.0, paused: false, cut: true);
            look.BeginFrame(inBattle: true, level: "kino04", gameTime: 0.45, paused: false, cut: false);

            // Held prop slot 8 held by petrified slot 0: inherits stone surface + HSV in Remastered.
            look.Evaluate(8, inBattle: true, classic: false, blend: 1f, cut: false, invScale: 1f, out var remHsv, out var remStone, holderSlot: 0);
            Assert.That(remStone.x, Is.GreaterThan(0.99f));
            Assert.That(remHsv.w, Is.GreaterThanOrEqualTo(0f));
            Assert.That(remHsv.y, Is.EqualTo(-256f).Within(1e-3f));

            // In Classic, held prop stays faithful to the game's per-instance HSV (no inherited stone).
            look.Evaluate(8, inBattle: true, classic: true, blend: 1f, cut: false, invScale: 1f, out var clsHsv, out var clsStone, holderSlot: 0);
            Assert.That(clsStone.x, Is.EqualTo(0f));
            Assert.That(clsHsv.w, Is.LessThan(0f));

            // IsDefault matches cleared state and rejects non-default HSV/stone.
            Assert.That(ActorStoneLook.IsDefault(ActorStoneLook.DefaultHsv, Vector4.zero), Is.True);
            Assert.That(ActorStoneLook.IsDefault(remHsv, remStone), Is.False);

            // WasPetrified tracks previous update so same-update shatter cannot ragdoll.
            var cleared = Encode(11);
            look.LoadForTest(cleared, cleared.Length, u, u.Length);
            Assert.That(look.IsPetrified(0), Is.False);
            Assert.That(look.WasPetrified(0), Is.True);
        }

        [Test]
        public void BattlerInfoExposesStoneFlagBit()
        {
            var b = new BattlerInfo { Flags = 0x20 };
            Assert.That(b.Stone, Is.True);
            Assert.That(b.Dead, Is.False);
            b.Flags = 0x11;
            Assert.That(b.Stone, Is.False);
        }

        [Test]
        public void StoneCrumbleDetectsShatterEventsAndStepsPhysicsCleanly()
        {
            var partyShatter = new FxEvent(FxEvent.Death, 100, 3, 4, 3, 7, 0x00000f03, 0x39, Vector3.zero, 1);
            var monsterShatter = new FxEvent(FxEvent.Death, 100, 12, 4281, 20, 7, 0x00000f14, 0x39, Vector3.zero, 2);
            var normalDeath = new FxEvent(FxEvent.Death, 100, 12, 4281, 20, 3, 0x00000414, 0x2a, Vector3.zero, 3);
            var footstep = new FxEvent(FxEvent.Footstep, 100, 0, 1, 0, 0, 0, 2, Vector3.zero, 4);

            Assert.That(StoneCrumble.IsShatterEvent(partyShatter), Is.True);
            Assert.That(StoneCrumble.IsShatterEvent(monsterShatter), Is.True);
            Assert.That(StoneCrumble.IsShatterEvent(normalDeath), Is.False);
            Assert.That(StoneCrumble.IsShatterEvent(footstep), Is.False);

            using var crumble = new StoneCrumble();
            crumble.SpawnAtForTest(new Vector3(0f, 8f, 0f), 6f, 0f, seed: 42u);
            Assert.That(crumble.SpawnedBursts, Is.EqualTo(1));
            Assert.That(crumble.ActiveChunks, Is.EqualTo(StoneCrumble.ChunksPerBurst));

            // Wrap pool across 4 simultaneous bursts without exceeding MaxChunks.
            for (int k = 0; k < 3; k++)
                crumble.SpawnAtForTest(new Vector3(k * 10f, 8f, 0f), 6f, 0f, seed: (uint)(100 + k));
            Assert.That(crumble.ActiveChunks, Is.EqualTo(StoneCrumble.MaxChunks));

            // Step past max lifetime on game clock: every chunk expires cleanly.
            for (int step = 0; step < 60; step++)
                crumble.Tick(0.05f, camera: null);
            Assert.That(crumble.ActiveChunks, Is.EqualTo(0));

            // Kill clears immediately.
            crumble.SpawnAtForTest(new Vector3(0f, 8f, 0f), 6f, 0f, seed: 7u);
            Assert.That(crumble.ActiveChunks, Is.GreaterThan(0));
            crumble.Kill();
            Assert.That(crumble.ActiveChunks, Is.EqualTo(0));
        }

        [Test]
        public void StoneChunkRockMeshAndCharacterShadersHaveRequiredProperties()
        {
            var mesh = StoneCrumble.BuildRockMesh();
            try
            {
                Assert.That(mesh.vertexCount, Is.EqualTo(60));
                Assert.That(mesh.triangles.Length, Is.EqualTo(60));
                Assert.That(mesh.normals.Length, Is.EqualTo(60));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(mesh);
            }

            foreach (var name in new[] { "ClassicCharacter", "ClassicCloth" })
            {
                var shader = Resources.Load<Shader>(name);
                Assert.That(shader, Is.Not.Null, $"{name} shader loaded");
                var mat = new Material(shader);
                try
                {
                    Assert.That(mat.HasProperty(ActorStoneLook.HsvScaleId), Is.True, $"{name} has _FfxuHsvScale");
                    Assert.That(mat.HasProperty(ActorStoneLook.StoneParamsId), Is.True, $"{name} has _FfxuStoneParams");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(mat);
                }
            }

            var chunkShader = Resources.Load<Shader>("FfxuStoneChunk");
            Assert.That(chunkShader, Is.Not.Null, "FfxuStoneChunk shader loaded");
        }
    }
}
