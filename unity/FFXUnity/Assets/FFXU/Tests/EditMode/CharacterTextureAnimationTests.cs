// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B324, cid-tears): unit tests for per-character texture animation overlay layers (Mat_CTA).
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FFXU.Gd;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class CharacterTextureAnimationTests
    {
        private const string CidSideFile = @"{
            ""format"": 2,
            ""kind"": ""char"",
            ""textures"": [
                ""chr/npc/n257/d3d11/n257_anim_n0_p0.dds.phyre"",
                ""chr/npc/n257/d3d11/n257_anim_n1_p0.dds.phyre"",
                ""chr/npc/n257/d3d11/n257_anim_n6_p0.dds.phyre""
            ],
            ""targets"": [
                {""mesh"": 0, ""mat"": 3, ""material"": 3, ""uv"": false},
                {""mesh"": 0, ""mat"": 4, ""material"": 4, ""uv"": true}
            ]
        }";

        private readonly List<UnityEngine.Object> _made = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _made)
                if (o != null) UnityEngine.Object.DestroyImmediate(o);
            _made.Clear();
        }

        private Texture2D MakeTex(string name)
        {
            var t = new Texture2D(4, 4, TextureFormat.RGBA32, false, true) { name = name };
            _made.Add(t);
            return t;
        }

        private static byte[] MakePacket(
            uint update,
            params (ushort Slot, ushort Mesh, ushort Mat, byte Flags, (ushort Tex, float Tx, float Ty, float Sx, float Sy)[] Layers)[] targets)
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);
            w.Write(Encoding.ASCII.GetBytes("CTXA"));
            w.Write(update);
            w.Write((uint)targets.Length);
            foreach (var t in targets)
            {
                w.Write(t.Slot);
                w.Write(t.Mesh);
                w.Write(t.Mat);
                w.Write(t.Flags);
                w.Write((byte)t.Layers.Length);
                foreach (var l in t.Layers)
                {
                    w.Write(l.Tex);
                    w.Write((ushort)0);
                    w.Write(l.Tx);
                    w.Write(l.Ty);
                    w.Write(l.Sx);
                    w.Write(l.Sy);
                }
            }
            return ms.ToArray();
        }

        private (ClassicLibrary.Instance Instance, MeshRenderer Renderer) MakeCharacterInstance(params int[] materialIndices)
        {
            var go = new GameObject("cid-test");
            _made.Add(go);
            var mesh = new Mesh();
            mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
            mesh.subMeshCount = materialIndices.Length;
            for (int i = 0; i < materialIndices.Length; i++)
                mesh.SetTriangles(new[] { 0, 1, 2 }, i);
            _made.Add(mesh);

            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            var shader = Resources.Load<Shader>("ClassicCharacter");
            var mats = new Material[materialIndices.Length];
            for (int i = 0; i < materialIndices.Length; i++)
            {
                mats[i] = new Material(shader);
                if (materialIndices[i] == 3 || materialIndices[i] == 4)
                    mats[i].EnableKeyword("FFX_CHAR_CTA");
                _made.Add(mats[i]);
            }
            mr.sharedMaterials = mats;

            var inst = new ClassicLibrary.Instance(go);
            inst.Parts.Add(new ClassicLibrary.Part(mr, mesh, new MeshExtras(), 0, 0, materialIndices: materialIndices));
            return (inst, mr);
        }

        [Test]
        public void ParseSideFileAcceptsFormat2CharAndRejectsMapFormat1()
        {
            var bank = CharacterTextureAnimations.ParseSideFile("n257", CidSideFile);
            Assert.That(bank, Is.Not.Null);
            Assert.That(bank!.Model, Is.EqualTo("n257"));
            Assert.That(bank.TexturePaths.Length, Is.EqualTo(3));
            Assert.That(bank.TargetToMaterial[3u], Is.EqualTo(3));
            Assert.That(bank.TargetToMaterial[4u], Is.EqualTo(4));
            Assert.That(bank.TargetMaterials.Contains(3), Is.True);
            Assert.That(bank.TargetMaterials.Contains(4), Is.True);

            Assert.That(CharacterTextureAnimations.ParseSideFile("map", @"{""format"": 1, ""animations"": []}"), Is.Null);
            Assert.That(CharacterTextureAnimations.ParseSideFile("empty", @"{""format"": 2, ""kind"": ""char"", ""textures"": [], ""targets"": []}"), Is.Null);
        }

        [Test]
        public void ParsePacketDecodesLayersAndRejectsBadScalesAndTruncation()
        {
            using var cta = new CharacterTextureAnimations();
            var pkt = MakePacket(42,
                (8, 0, 3, 0, new[] {
                    (Tex: (ushort)2, Tx: 0.125f, Ty: 0.25f, Sx: 0.5f, Sy: 0.25f),
                    (Tex: (ushort)1, Tx: 0f, Ty: 0f, Sx: 0f, Sy: 0.5f), // zero scale -> dropped
                    (Tex: (ushort)0, Tx: float.NaN, Ty: 0f, Sx: 0.5f, Sy: 0.5f), // NaN -> dropped
                }),
                (9, 1, 2, CharacterTextureAnimations.FlagUvMode, new[] {
                    (Tex: (ushort)0, Tx: 0.5f, Ty: 0.75f, Sx: 1f, Sy: 1f),
                }));

            Assert.That(cta.Parse(pkt, pkt.Length), Is.EqualTo(2));
            Assert.That(cta.ActiveSlotCount, Is.EqualTo(2));
            Assert.That(cta.TryGetSlotSummary(8, out int maxTex8, out int layers8, out bool uv8), Is.True);
            Assert.That(maxTex8, Is.EqualTo(2));
            Assert.That(layers8, Is.EqualTo(1));
            Assert.That(uv8, Is.False);

            Assert.That(cta.TryGetSlotSummary(9, out int maxTex9, out int layers9, out bool uv9), Is.True);
            Assert.That(maxTex9, Is.EqualTo(0));
            Assert.That(layers9, Is.EqualTo(1));
            Assert.That(uv9, Is.True);

            // Truncated packet must not throw and must not keep stale slots.
            Assert.That(cta.Parse(pkt, 14), Is.EqualTo(0));
            Assert.That(cta.ActiveSlotCount, Is.EqualTo(0));

            // Wrong magic must return 0.
            var bad = Encoding.ASCII.GetBytes("NOPE123456789012");
            Assert.That(cta.Parse(bad, bad.Length), Is.EqualTo(0));
        }

        [Test]
        public void ApplySetsOnlyMatchingTargetSubmeshPreservesOtherPropertiesAndClearsStaleTargets()
        {
            using var cta = new CharacterTextureAnimations();
            var bank = CharacterTextureAnimations.ParseSideFile("n257", CidSideFile)!;
            bank.Loading = false;
            var t0 = MakeTex("n0");
            var t1 = MakeTex("n1");
            var t2 = MakeTex("n6");
            // Owned by our test TearDown rather than bank.Dispose: clear bank refs at end.
            bank.Textures[0] = t0;
            bank.Textures[1] = t1;
            bank.Textures[2] = t2;
            cta.RegisterBankForTest(bank);

            // Submesh 0 -> body (mat 0), submesh 1 -> face (mat 3), submesh 2 -> UV target (mat 4).
            var (inst, mr) = MakeCharacterInstance(0, 3, 4);

            // Seed existing MaterialPropertyBlock values (e.g. ActorStoneLook / HiddenParts) on face submesh.
            int hsvId = Shader.PropertyToID("_FfxuHsvScale");
            var seed = new MaterialPropertyBlock();
            seed.SetVector(hsvId, new Vector4(0.2f, 0.3f, 0.4f, 1f));
            mr.SetPropertyBlock(seed, 1);

            var pktBoth = MakePacket(100,
                (8, 0, 3, 0, new[] {
                    (Tex: (ushort)2, Tx: 0.1f, Ty: 0.2f, Sx: 0.5f, Sy: 0.25f),
                    (Tex: (ushort)1, Tx: 0.3f, Ty: 0.4f, Sx: 0.25f, Sy: 0.125f),
                }),
                (8, 0, 4, CharacterTextureAnimations.FlagUvMode, new[] {
                    (Tex: (ushort)0, Tx: 0.25f, Ty: 0.5f, Sx: 1f, Sy: 1f),
                }));
            cta.Parse(pktBoth, pktBoth.Length);

            ulong hash = 0;
            cta.Apply(8, "n257", "n257", inst, null, ref hash);
            Assert.That(hash, Is.Not.EqualTo(0UL));

            // Submesh 0 (body mat 0) untouched.
            var read = new MaterialPropertyBlock();
            mr.GetPropertyBlock(read, 0);
            Assert.That(read.GetVector(CharacterTextureAnimations.Weights0Id), Is.EqualTo(Vector4.zero));

            // Submesh 1 (face mat 3) has both overlay layers AND preserved _FfxuHsvScale.
            mr.GetPropertyBlock(read, 1);
            Assert.That(read.GetVector(CharacterTextureAnimations.Weights0Id), Is.EqualTo(new Vector4(1f, 1f, 0f, 0f)));
            Assert.That(read.GetVector(CharacterTextureAnimations.Weights1Id), Is.EqualTo(Vector4.zero));
            Assert.That(read.GetTexture(CharacterTextureAnimations.TexIds[0]), Is.SameAs(t2));
            Assert.That(read.GetTexture(CharacterTextureAnimations.TexIds[1]), Is.SameAs(t1));
            Assert.That(read.GetVector(CharacterTextureAnimations.RectIds[0]), Is.EqualTo(new Vector4(0.1f, 0.2f, 0.5f, 0.25f)));
            Assert.That(read.GetVector(hsvId), Is.EqualTo(new Vector4(0.2f, 0.3f, 0.4f, 1f)),
                "CTA must not clobber existing per-submesh MaterialPropertyBlock properties");

            // Submesh 2 (UV/MAYA mat 4) uses unified layer 0 weight (no spurious vertical wrap flag in Weights1.z).
            mr.GetPropertyBlock(read, 2);
            Assert.That(read.GetVector(CharacterTextureAnimations.Weights0Id), Is.EqualTo(new Vector4(1f, 0f, 0f, 0f)));
            Assert.That(read.GetVector(CharacterTextureAnimations.Weights1Id), Is.EqualTo(Vector4.zero));

            // Next update: mat 4 stops while mat 3 remains active -> mat 4's weights must clear!
            var pktFaceOnly = MakePacket(101,
                (8, 0, 3, 0, new[] { (Tex: (ushort)2, Tx: 0.1f, Ty: 0.2f, Sx: 0.5f, Sy: 0.25f) }));
            cta.Parse(pktFaceOnly, pktFaceOnly.Length);
            cta.Apply(8, "n257", "n257", inst, null, ref hash);

            mr.GetPropertyBlock(read, 1);
            Assert.That(read.GetVector(CharacterTextureAnimations.Weights0Id), Is.EqualTo(new Vector4(1f, 0f, 0f, 0f)));
            mr.GetPropertyBlock(read, 2);
            Assert.That(read.GetVector(CharacterTextureAnimations.Weights0Id), Is.EqualTo(Vector4.zero),
                "inactive target on a multi-target actor must clear its CTA weights");
            Assert.That(read.GetVector(CharacterTextureAnimations.Weights1Id), Is.EqualTo(Vector4.zero));

            // Swapped visual model (e.g. HD swap c001 -> c101) clears CTA cleanly rather than projecting onto wrong UVs.
            cta.Apply(8, "n257", "n257_hd", inst, null, ref hash);
            Assert.That(hash, Is.EqualTo(0UL));
            mr.GetPropertyBlock(read, 1);
            Assert.That(read.GetVector(CharacterTextureAnimations.Weights0Id), Is.EqualTo(Vector4.zero));
            Assert.That(read.GetVector(hsvId), Is.EqualTo(new Vector4(0.2f, 0.3f, 0.4f, 1f)),
                "clearing CTA must still preserve other MaterialPropertyBlock properties");

            // Avoid double-destroy between bank.Dispose and TearDown.
            Array.Clear(bank.Textures, 0, bank.Textures.Length);
        }

        [Test]
        public void ClassicMaterialsEnablesCharCtaKeywordOnlyOnCharacterCtaMaterials()
        {
            var ctaEx = new MaterialExtras();
            ctaEx.Switches.Add("CHR_TEXTURE_ANIMATION");
            var uvEx = new MaterialExtras();
            uvEx.Switches.Add("CHR_TEXTURE_ANIMATION_UV");
            var plainEx = new MaterialExtras();
            plainEx.Switches.Add("ALPHA_ENABLED");

            var ctaMat = ClassicMaterials.Apply(ctaEx, null, 0, actor: true, layers: false);
            var uvMat = ClassicMaterials.Apply(uvEx, null, 0, actor: true, layers: false);
            var plainMat = ClassicMaterials.Apply(plainEx, null, 0, actor: true, layers: false);
            var mapCtaMat = ClassicMaterials.Apply(ctaEx, null, 0, actor: false, layers: false);
            _made.Add(ctaMat);
            _made.Add(uvMat);
            _made.Add(plainMat);
            _made.Add(mapCtaMat);

            Assert.That(ctaMat.IsKeywordEnabled("FFX_CHAR_CTA"), Is.True);
            Assert.That(uvMat.IsKeywordEnabled("FFX_CHAR_CTA"), Is.True);
            Assert.That(plainMat.IsKeywordEnabled("FFX_CHAR_CTA"), Is.False);
            Assert.That(mapCtaMat.IsKeywordEnabled("FFX_CHAR_CTA"), Is.False);
        }

        [Test]
        public void SixLayersApplyAndSceneEndClearsWithoutTouchingNonCtaSubmeshes()
        {
            using var cta = new CharacterTextureAnimations();
            var bank = CharacterTextureAnimations.ParseSideFile("n257", CidSideFile)!;
            bank.Loading = false;
            var t0 = MakeTex("n0");
            var t1 = MakeTex("n1");
            var t2 = MakeTex("n6");
            bank.Textures[0] = t0;
            bank.Textures[1] = t1;
            bank.Textures[2] = t2;
            cta.RegisterBankForTest(bank);

            // Separate renderer for body (mat 0, no CTA) and face (mat 3, CTA).
            var (bodyInst, bodyMr) = MakeCharacterInstance(0);
            var (faceInst, faceMr) = MakeCharacterInstance(3);
            var combined = new ClassicLibrary.Instance(bodyInst.Root);
            combined.Parts.Add(bodyInst.Parts[0]);
            combined.Parts.Add(faceInst.Parts[0]);

            var pkt6 = MakePacket(200,
                (8, 0, 3, 0, new[] {
                    (Tex: (ushort)0, Tx: 0.0f, Ty: 0.0f, Sx: 0.25f, Sy: 0.25f),
                    (Tex: (ushort)1, Tx: 0.1f, Ty: 0.1f, Sx: 0.25f, Sy: 0.25f),
                    (Tex: (ushort)2, Tx: 0.2f, Ty: 0.2f, Sx: 0.25f, Sy: 0.25f),
                    (Tex: (ushort)0, Tx: 0.3f, Ty: 0.3f, Sx: 0.25f, Sy: 0.25f),
                    (Tex: (ushort)1, Tx: 0.4f, Ty: 0.4f, Sx: 0.25f, Sy: 0.25f),
                    (Tex: (ushort)2, Tx: 0.5f, Ty: 0.5f, Sx: 0.25f, Sy: 0.25f),
                }));
            cta.Parse(pkt6, pkt6.Length);
            ulong hash = 0;
            cta.Apply(8, "n257", "n257", combined, null, ref hash);
            Assert.That(hash, Is.Not.EqualTo(0UL));

            var read = new MaterialPropertyBlock();
            faceMr.GetPropertyBlock(read, 0);
            Assert.That(read.GetVector(CharacterTextureAnimations.Weights0Id), Is.EqualTo(new Vector4(1f, 1f, 1f, 1f)));
            Assert.That(read.GetVector(CharacterTextureAnimations.Weights1Id), Is.EqualTo(new Vector4(1f, 1f, 0f, 0f)));
            Assert.That(bodyMr.HasPropertyBlock(), Is.False,
                "body renderer without CTA targets must not gain a MaterialPropertyBlock");

            // Scene ends: empty CTXA packet -> face CTA weights clear, body still has no MPB.
            cta.Parse(Array.Empty<byte>(), 0);
            cta.Apply(8, "n257", "n257", combined, null, ref hash);
            Assert.That(hash, Is.EqualTo(0UL));
            faceMr.GetPropertyBlock(read, 0);
            Assert.That(read.GetVector(CharacterTextureAnimations.Weights0Id), Is.EqualTo(Vector4.zero));
            Assert.That(read.GetVector(CharacterTextureAnimations.Weights1Id), Is.EqualTo(Vector4.zero));
            Assert.That(bodyMr.HasPropertyBlock(), Is.False,
                "clearing CTA must not create a MaterialPropertyBlock on non-CTA renderers");

            Array.Clear(bank.Textures, 0, bank.Textures.Length);
        }

        [Test]
        public void SteadyStateParseAndApplyAllocatesZeroManagedBytes()
        {
            using var cta = new CharacterTextureAnimations();
            var bank = CharacterTextureAnimations.ParseSideFile("n257", CidSideFile)!;
            bank.Loading = false;
            bank.Textures[0] = MakeTex("n0");
            bank.Textures[1] = MakeTex("n1");
            bank.Textures[2] = MakeTex("n6");
            cta.RegisterBankForTest(bank);

            var (inst, _) = MakeCharacterInstance(0, 3);
            var pktA = MakePacket(300,
                (8, 0, 3, 0, new[] {
                    (Tex: (ushort)0, Tx: 0.0f, Ty: 0.1f, Sx: 0.2f, Sy: 0.35f),
                    (Tex: (ushort)2, Tx: 0.0f, Ty: 0.1f, Sx: 0.2f, Sy: 0.35f),
                }));
            var pktB = MakePacket(301,
                (8, 0, 3, 0, new[] {
                    (Tex: (ushort)1, Tx: 0.0f, Ty: 0.1f, Sx: 0.2f, Sy: 0.35f),
                    (Tex: (ushort)2, Tx: 0.0f, Ty: 0.1f, Sx: 0.2f, Sy: 0.35f),
                }));

            // Warm pools and caches first.
            ulong hash = 0;
            for (int i = 0; i < 4; i++)
            {
                var p = (i & 1) == 0 ? pktA : pktB;
                cta.Parse(p, p.Length);
                cta.Apply(8, "n257", "n257", inst, null, ref hash);
            }

            if (AllocCounter.Available)
            {
                long allocated = Allocations.LeastBytes(() =>
                {
                    long before = AllocCounter.TotalBytes();
                    for (int i = 0; i < 64; i++)
                    {
                        var p = (i & 1) == 0 ? pktA : pktB;
                        cta.Parse(p, p.Length);
                        cta.Apply(8, "n257", "n257", inst, null, ref hash);
                    }
                    return AllocCounter.Since(before);
                });
                Assert.That(allocated, Is.EqualTo(0L),
                    $"steady-state Parse+Apply over 64 frames must allocate 0 bytes, got {allocated}");
            }

            Array.Clear(bank.Textures, 0, bank.Textures.Length);
        }
    }
}
