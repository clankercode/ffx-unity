#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B419 (mimic-look): decoding, coordinate conversion, pooling, property mirroring,
    /// pose interpolation, and off-world multi-part rendering for <c>graphicAddMeshMatrix</c>
    /// draws (Omega Ruins Mimics <c>m251</c>/<c>m252</c>/<c>m253</c>/<c>m256</c>, plus battle
    /// weapon effects <c>magic_0555</c>/<c>magic_0544</c>).
    /// </summary>
    public sealed class MeshMatrixDrawsTests
    {
        private readonly List<UnityEngine.Object> _owned = new();

        [TearDown]
        public void TearDown()
        {
            for (int i = _owned.Count - 1; i >= 0; i--)
                if (_owned[i] != null) UnityEngine.Object.DestroyImmediate(_owned[i]);
            _owned.Clear();
        }

        private static byte[] Encode(uint update, ushort[] offWorld, params (ushort slot, short modelId, float[] matrix)[] entries)
        {
            int offBytes = offWorld.Length * 2;
            int pad = (offWorld.Length & 1) != 0 ? 2 : 0;
            var buf = new byte[16 + offBytes + pad + entries.Length * 68];
            buf[0] = (byte)'M'; buf[1] = (byte)'M'; buf[2] = (byte)'T'; buf[3] = (byte)'X';
            BitConverter.GetBytes(update).CopyTo(buf, 4);
            BitConverter.GetBytes(offWorld.Length).CopyTo(buf, 8);
            BitConverter.GetBytes(entries.Length).CopyTo(buf, 12);
            int at = 16;
            for (int i = 0; i < offWorld.Length; i++, at += 2)
                BitConverter.GetBytes(offWorld[i]).CopyTo(buf, at);
            at += pad;
            for (int i = 0; i < entries.Length; i++)
            {
                BitConverter.GetBytes(entries[i].slot).CopyTo(buf, at);
                BitConverter.GetBytes(entries[i].modelId).CopyTo(buf, at + 2);
                at += 4;
                var m = entries[i].matrix;
                for (int k = 0; k < 16; k++, at += 4)
                    BitConverter.GetBytes(m[k]).CopyTo(buf, at);
            }
            return buf;
        }

        private static float[] RowMajorIdentityWithTranslation(float tx, float ty, float tz, float scale = 1f) => new[]
        {
            scale, 0f, 0f, 0f,
            0f, scale, 0f, 0f,
            0f, 0f, scale, 0f,
            tx, ty, tz, 1f,
        };

        /// <summary>Row-major 4x4 matrix product A * B (game convention: row vectors v * A * B).</summary>
        private static float[] MulRowMajor(float[] a, float[] b)
        {
            var r = new float[16];
            for (int row = 0; row < 4; row++)
            {
                for (int col = 0; col < 4; col++)
                {
                    float sum = 0f;
                    for (int k = 0; k < 4; k++) sum += a[row * 4 + k] * b[k * 4 + col];
                    r[row * 4 + col] = sum;
                }
            }
            return r;
        }

        private static float[] ToRowMajor(Matrix4x4 m)
        {
            // Matrix4x4 is column-vector M_col; the equivalent row-vector matrix is M_col^T.
            var r = new float[16];
            for (int row = 0; row < 4; row++)
                for (int col = 0; col < 4; col++)
                    r[row * 4 + col] = m[col, row];
            return r;
        }

        private static Matrix4x4 FromRowMajorToUnityLocal(float[] b)
        {
            // Matches StateView3D.RowMajor: transpose + negate X (column 0 / row 0).
            var m = new Matrix4x4(
                new Vector4(b[0], b[1], b[2], b[3]),
                new Vector4(b[4], b[5], b[6], b[7]),
                new Vector4(b[8], b[9], b[10], b[11]),
                new Vector4(b[12], b[13], b[14], b[15]));
            var sx = Matrix4x4.Scale(new Vector3(-1f, 1f, 1f));
            return sx * m * sx;
        }

        private ClassicLibrary.Instance MakeRigidInstance(int partCount, out Material mat)
        {
            var root = new GameObject("TestMimicRoot");
            _owned.Add(root);
            var shader = Shader.Find("Hidden/InternalErrorShader") ?? Shader.Find("Sprites/Default");
            mat = new Material(shader);
            _owned.Add(mat);
            var inst = new ClassicLibrary.Instance(root);
            for (int i = 0; i < partCount; i++)
            {
                var partGo = new GameObject("MeshNode" + i);
                partGo.transform.SetParent(root.transform, false);
                var mf = partGo.AddComponent<MeshFilter>();
                var mr = partGo.AddComponent<MeshRenderer>();
                var mesh = new Mesh { name = "PartMesh_" + i };
                mesh.vertices = new[]
                {
                    new Vector3(-0.5f, -0.5f, 0f),
                    new Vector3(0.5f, -0.5f, 0f),
                    new Vector3(0f, 0.5f, 0f),
                };
                mesh.triangles = new[] { 0, 1, 2 };
                mesh.RecalculateBounds();
                _owned.Add(mesh);
                mf.sharedMesh = mesh;
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = ShadowCastingMode.On;
                mr.receiveShadows = true;
                inst.Parts.Add(new ClassicLibrary.Part(mr, mesh, MeshExtras.OfModel(i), (uint)i, i, new[] { i }));
            }
            return inst;
        }

        [Test]
        public void ParseHandlesOddAndEvenOffWorldPaddingAndForeignBuffers()
        {
            using var draws = new MeshMatrixDraws();
            var m = RowMajorIdentityWithTranslation(1000f, 2000f, 3000f);

            // Odd off-world count (1 slot -> 2 bytes padding before entry).
            var odd = Encode(10, new ushort[] { 25 }, (25, 7, m));
            draws.LoadForTest(odd, odd.Length);
            Assert.That(draws.IsOffWorld(25), Is.True);
            Assert.That(draws.IsOffWorld(26), Is.False);
            Assert.That(draws.OffWorldCount, Is.EqualTo(1));
            Assert.That(draws.EntryCount, Is.EqualTo(1));

            // Even off-world count (2 slots -> 0 bytes padding before entries, including modelId -1).
            var even = Encode(11, new ushort[] { 12, 25 }, (25, 0, m), (4, -1, m));
            draws.LoadForTest(even, even.Length);
            Assert.That(draws.IsOffWorld(12), Is.True);
            Assert.That(draws.IsOffWorld(25), Is.True);
            Assert.That(draws.OffWorldCount, Is.EqualTo(2));
            Assert.That(draws.EntryCount, Is.EqualTo(2));

            // Foreign header clears state safely.
            var bad = new byte[] { (byte)'N', (byte)'O', (byte)'P', (byte)'E', 0, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0 };
            draws.LoadForTest(bad, bad.Length);
            Assert.That(draws.OffWorldCount, Is.EqualTo(0));
            Assert.That(draws.EntryCount, Is.EqualTo(0));
            Assert.That(draws.IsOffWorld(25), Is.False);
        }

        [Test]
        public void WorldMatrixMatchesStateView3DGameBoneAlgebraically()
        {
            // Verify that for any actor root world W and local bone matrix B (including non-uniform
            // scale and negative-determinant mirrored bones), opp_mimic's product:
            //   M = B * (diag(1000, 1000, 1000, 1) * W)
            // mapped by MeshMatrixDraws.WorldMatrix(M) equals:
            //   StateView3D.GameRoot(actor) * RotateZ(180) * RowMajor(B).
            var cases = new[]
            {
                (
                    rootPos: new Vector3(12f, -4.5f, 38f),
                    rootRot: Quaternion.Euler(15f, 130f, -22f),
                    rootScale: new Vector3(1f, 1f, 1f),
                    bonePos: new Vector3(2f, -5f, 3f),
                    boneRot: Quaternion.Euler(-35f, 48f, 92f),
                    boneScale: new Vector3(1.2f, 0.85f, 1.4f)
                ),
                (
                    rootPos: new Vector3(-25f, 8f, -14f),
                    rootRot: Quaternion.Euler(0f, -75f, 0f),
                    rootScale: new Vector3(1.5f, 1.5f, 1.5f),
                    bonePos: new Vector3(-4f, 1f, -6f),
                    boneRot: Quaternion.Euler(60f, -110f, 15f),
                    boneScale: new Vector3(-1f, 1f, 1f) // mirrored piece
                ),
            };

            var scale1000 = new float[]
            {
                1000f, 0f, 0f, 0f,
                0f, 1000f, 0f, 0f,
                0f, 0f, 1000f, 0f,
                0f, 0f, 0f, 1f,
            };

            foreach (var c in cases)
            {
                // Actor.World carries rotation scaled by 0.001 and translation in field units.
                var wRow = ToRowMajor(Matrix4x4.TRS(c.rootPos, c.rootRot, c.rootScale * 0.001f));
                // opp_mimic local matrix B carries rotation/scale and translation in model-mm (1000 * field units).
                var bRow = ToRowMajor(Matrix4x4.TRS(c.bonePos * 1000f, c.boneRot, c.boneScale));

                // opp_mimic computes: prod = diag(1000, 1000, 1000, 1) * (B * W).
                var bw = MulRowMajor(bRow, wRow);
                var prod = MulRowMajor(scale1000, bw);

                var actual = MeshMatrixDraws.WorldMatrix(prod);

                // Reference: StateView3D.GameRoot(actor) * RotateZ(180) * RowMajor(B_field),
                // where B_field has translation in field units (bonePos).
                var bField = ToRowMajor(Matrix4x4.TRS(c.bonePos, c.boneRot, c.boneScale));
                var actor = new Actor
                {
                    Slot = 25,
                    Id = 0x10fb,
                    Kind = 1,
                    Alpha = 1f,
                    World = wRow,
                    Parent = -1,
                    Model = "m251",
                };
                var expected = StateView3D.GameRoot(actor)
                    * Matrix4x4.Rotate(Quaternion.Euler(0f, 0f, 180f))
                    * FromRowMajorToUnityLocal(bField);

                for (int r = 0; r < 4; r++)
                    for (int col = 0; col < 4; col++)
                        Assert.That(actual[r, col], Is.EqualTo(expected[r, col]).Within(1e-3f),
                            $"mismatch at [{r},{col}] for rootPos={c.rootPos} boneScale={c.boneScale}");
            }
        }

        [Test]
        public void SyncPoolsRenderersMirrorsSourceStateAndHandlesOffWorldMultiPartMimic()
        {
            var hostGo = new GameObject("TestHost");
            _owned.Add(hostGo);
            var inst = MakeRigidInstance(24, out var mat);
            // Simulate off-world suppression: all 24 base renderers are disabled while staying the source of truth.
            var tintId = Shader.PropertyToID("_BaseColor");
            var pb = new MaterialPropertyBlock();
            pb.SetColor(tintId, Color.green);
            for (int i = 0; i < inst.Parts.Count; i++)
            {
                inst.Parts[i].Renderer.enabled = false;
                inst.Parts[i].Renderer.SetPropertyBlock(pb);
            }

            using var draws = new MeshMatrixDraws();
            // Submit 36 chest/metal pieces spread across a 20-unit tall monster skeleton (reusing the 24 parts).
            var entries = new (ushort slot, short modelId, float[] matrix)[36];
            for (int i = 0; i < 36; i++)
            {
                float x = (i % 6 - 2.5f) * 2f;
                float y = -i * 0.6f; // game -Y is Unity +Y
                float z = (i / 6 - 2.5f) * 2f;
                entries[i] = (25, (short)(i % 24), RowMajorIdentityWithTranslation(x, y, z));
            }
            var bytes = Encode(42, new ushort[] { 25 }, entries);
            draws.LoadForTest(bytes, bytes.Length);

            Func<ushort, (ClassicLibrary.Instance? Instance, bool Active, int Layer)> lookup =
                slot => slot == 25 ? (inst, true, 3) : (null, false, 0);

            draws.Sync(hostGo.transform, lookup, alpha: 1f, cut: false, hideAll: false);
            Assert.That(draws.IsOffWorld(25), Is.True);
            Assert.That(draws.ActiveRendererCount, Is.EqualTo(36));

            var collected = new List<Renderer>();
            Assert.That(draws.AppendRenderers(25, collected), Is.True);
            Assert.That(collected.Count, Is.EqualTo(36));

            // Verify mirrored material, property block, shadow mode, and layer.
            var readPb = new MaterialPropertyBlock();
            collected[0].GetPropertyBlock(readPb);
            Assert.That(collected[0].sharedMaterial, Is.SameAs(mat));
            Assert.That(readPb.GetColor(tintId), Is.EqualTo(Color.green));
            Assert.That(collected[0].shadowCastingMode, Is.EqualTo(ShadowCastingMode.On));
            Assert.That(collected[0].gameObject.layer, Is.EqualTo(3));

            // Bounds must span the submitted skeleton height rather than collapsing to 0.
            Assert.That(draws.TryGetSlotBounds(25, out var bounds, out int count), Is.True);
            Assert.That(count, Is.EqualTo(36));
            Assert.That(bounds.size.y, Is.GreaterThan(15f));

            // Second sync with fewer entries reuses pool and deactivates surplus without leaking GameObjects.
            var fewer = Encode(43, new ushort[] { 25 }, entries[0], entries[1]);
            draws.LoadForTest(fewer, fewer.Length, bytes, bytes.Length);
            draws.Sync(hostGo.transform, lookup, alpha: 1f, cut: false, hideAll: false);
            Assert.That(draws.ActiveRendererCount, Is.EqualTo(2));
            Assert.That(hostGo.transform.GetChild(0).childCount, Is.EqualTo(36), "pool must reuse existing objects");

            // HideAll hides remaining active renderers.
            draws.HideAll();
            Assert.That(draws.ActiveRendererCount, Is.EqualTo(0));
            collected.Clear();
            Assert.That(draws.AppendRenderers(25, collected), Is.False);
        }

        [Test]
        public void OffWorldPiecesGiveTheCtbPortraitTheirMeshesAndAWholeBodyFrame()
        {
            // review (B419): a Mimic's base parts are hidden, so its CTB picture is its mesh-matrix pieces
            var hostGo = new GameObject("TestHostPortrait");
            _owned.Add(hostGo);
            var inst = MakeRigidInstance(4, out _);
            using var draws = new MeshMatrixDraws();
            var bytes = Encode(50, new ushort[] { 25 },
                (25, 0, RowMajorIdentityWithTranslation(0f, 0f, 0f)),
                (25, 1, RowMajorIdentityWithTranslation(0f, -6f, 0f)),
                (9, 2, RowMajorIdentityWithTranslation(40f, 0f, 0f)));
            draws.LoadForTest(bytes, bytes.Length);
            Func<ushort, (ClassicLibrary.Instance? Instance, bool Active, int Layer)> lookup =
                slot => slot == 25 || slot == 9 ? (inst, true, 0) : (null, false, 0);
            draws.Sync(hostGo.transform, lookup, alpha: 1f, cut: false, hideAll: false);

            var pieces = new List<(Renderer Renderer, Mesh Mesh)>();
            Assert.That(draws.AppendRendererMeshes(25, pieces), Is.True);
            Assert.That(pieces.Count, Is.EqualTo(2), "only the slot's own pieces");
            Assert.That(pieces[0].Mesh, Is.SameAs(inst.Parts[0].Mesh));
            Assert.That(pieces[1].Mesh, Is.SameAs(inst.Parts[1].Mesh));

            var box = pieces[0].Renderer.bounds;
            box.Encapsulate(pieces[1].Renderer.bounds);
            Assert.That(BattlePortraits.AimPieces(box, Vector3.forward, out var centre, out var dir, out float radius), Is.True);
            Assert.That(centre, Is.EqualTo(box.center));
            Assert.That(dir, Is.EqualTo(Vector3.forward));
            // Aim's "all" rule (a little inside the box): spans both pieces, 6 units apart, not just one
            Assert.That(radius, Is.EqualTo(.30f * box.size.magnitude).Within(1e-4f));
            Assert.That(radius, Is.GreaterThan(.5f * 6f * .6f), "frames both pieces, not one");
            Assert.That(BattlePortraits.AimPieces(new Bounds(Vector3.zero, Vector3.zero), Vector3.forward, out _, out _, out _), Is.False);

            draws.HideAll();
            pieces.Clear();
            Assert.That(draws.AppendRendererMeshes(25, pieces), Is.False, "hidden pieces are not drawn");
        }

        [Test]
        public void SyncModelIdMinusOneEmitsAllPartsAndInterpolatesSmoothly()
        {
            var hostGo = new GameObject("TestHostWeapon");
            _owned.Add(hostGo);
            var inst = MakeRigidInstance(3, out _);

            using var draws = new MeshMatrixDraws();
            var m0 = RowMajorIdentityWithTranslation(0f, 0f, 0f);
            var m1 = RowMajorIdentityWithTranslation(10f, 0f, 0f); // +10 Unity units on X
            var prev = Encode(100, Array.Empty<ushort>(), (7, -1, m0));
            var cur = Encode(101, Array.Empty<ushort>(), (7, -1, m1));
            draws.LoadForTest(cur, cur.Length, prev, prev.Length);

            Func<ushort, (ClassicLibrary.Instance? Instance, bool Active, int Layer)> lookup =
                slot => slot == 7 ? (inst, true, 0) : (null, false, 0);

            // At alpha=0.5, all 3 parts of slot 7 should emit at halfway X = 5.0.
            draws.Sync(hostGo.transform, lookup, alpha: 0.5f, cut: false, hideAll: false);
            Assert.That(draws.ActiveRendererCount, Is.EqualTo(3));
            var list = new List<Renderer>();
            draws.AppendRenderers(7, list);
            Assert.That(list[0].transform.position.x, Is.EqualTo(5f).Within(1e-3f));

            // On a camera cut, snap straight to current position X = 10.0.
            draws.Sync(hostGo.transform, lookup, alpha: 0.5f, cut: true, hideAll: false);
            list.Clear();
            draws.AppendRenderers(7, list);
            Assert.That(list[0].transform.position.x, Is.EqualTo(10f).Within(1e-3f));
        }
    }
}
