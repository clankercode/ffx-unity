// FFXU (lane B120, clear-gaps): EditMode tests for far-scenery bottom-rim skirts, render queue ordering, and horizon fill.
using FFXU.Runtime;
using FFXU.Runtime.Cameras;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class ClearGapsTests
    {
        private static Bounds Box(float x0, float y0, float z0, float x1, float y1, float z1)
        {
            var b = new Bounds();
            b.SetMinMax(new Vector3(x0, y0, z0), new Vector3(x1, y1, z1));
            return b;
        }

        /// <summary>
        /// Builds an inward-facing vertical cylinder or arc with a split UV seam (two coincident vertices at angle 0/2π)
        /// matching FFX's far sky domes and ocean cylinders.
        /// </summary>
        private static Mesh MakeCylinder(int sides, int keptSides, float radius, float yBottom, float yTop, float vBottom, float vTop, byte bottomAlpha, byte topAlpha)
        {
            int cols = keptSides + 1;
            var verts = new Vector3[cols * 2];
            var norms = new Vector3[cols * 2];
            var tans = new Vector4[cols * 2];
            var uvs = new Vector2[cols * 2];
            var cols32 = new Color32[cols * 2];
            for (int i = 0; i < cols; i++)
            {
                float frac = (float)i / sides;
                float ang = frac * Mathf.PI * 2f;
                float x = Mathf.Sin(ang) * radius;
                float z = Mathf.Cos(ang) * radius;
                var n = new Vector3(-Mathf.Sin(ang), 0f, -Mathf.Cos(ang));
                var t = new Vector4(Mathf.Cos(ang), 0f, -Mathf.Sin(ang), 1f);
                verts[i] = new Vector3(x, yBottom, z);
                verts[cols + i] = new Vector3(x, yTop, z);
                norms[i] = norms[cols + i] = n;
                tans[i] = tans[cols + i] = t;
                uvs[i] = new Vector2(frac * 4f, vBottom);
                uvs[cols + i] = new Vector2(frac * 4f, vTop);
                cols32[i] = new Color32(114, 169, 192, bottomAlpha);
                cols32[cols + i] = new Color32(114, 169, 192, topAlpha);
            }
            var tris = new int[keptSides * 6];
            int k = 0;
            for (int i = 0; i < keptSides; i++)
            {
                int b0 = i, b1 = i + 1, t0 = cols + i, t1 = cols + i + 1;
                // Inward-facing winding (clockwise seen from origin inside cylinder in Unity LH):
                // b0 -> b1 moves clockwise around +Y when viewed from above? Check: ang=0 -> (0,z=R), ang=90 -> (x=R,0).
                // Viewed from origin looking toward +Z: b0 is center, b1 is right, t0 is up -> CW is (b0, t0, b1) / (b1, t0, t1).
                tris[k++] = b0; tris[k++] = t0; tris[k++] = b1;
                tris[k++] = b1; tris[k++] = t0; tris[k++] = t1;
            }
            var m = new Mesh { name = "TestCylinder" };
            m.vertices = verts;
            m.normals = norms;
            m.tangents = tans;
            m.uv = uvs;
            m.colors32 = cols32;
            m.SetTriangles(tris, 0, true);
            m.RecalculateBounds();
            return m;
        }

        [Test]
        public void FarShellCandidateRuleMatchesSkyOceanAndRejectsInteriorsAndFlats()
        {
            // Kilika ptkl13: kind-1 sky backdrop m28 and distant ocean cylinder m29 qualify; flat harbour water m42 does not
            Assert.That(FarScenerySkirt.IsFarShellCandidate(true, false, false, Box(-1348, -105, -1369, 1348, 90, 1369), 2738), Is.True);
            Assert.That(FarScenerySkirt.IsFarShellCandidate(true, false, true, Box(-1201, -94, -1220, 1201, -16, 1220), 2738), Is.True);
            Assert.That(FarScenerySkirt.IsFarShellCandidate(false, false, true, Box(-171, 0.4f, -11, 189, 0.4f, 109), 2738), Is.False);

            // Besaid Crossroads bsil02 m23 (unmarked UV-scrolled sky dome) and Besaid Port bsil00 m72 (unmarked distant ocean cylinder)
            Assert.That(FarScenerySkirt.IsFarShellCandidate(false, true, false, Box(-199, -13, -199, 199, 125, 199), 398), Is.True);
            Assert.That(FarScenerySkirt.IsFarShellCandidate(false, false, true, Box(-301, -83, -301, 301, 5, 301), 734), Is.True);

            // Small interior room (bsvr02 Crusaders Lodge, 28.8 map units wide) and flat far sea planes (bsil06, slik02) are rejected
            Assert.That(FarScenerySkirt.IsFarShellCandidate(false, true, false, Box(-7, -2, -14, 7, 6, 15), 29), Is.False);
            Assert.That(FarScenerySkirt.IsFarShellCandidate(true, false, false, Box(-552, -112, -552, 552, -112, 552), 1151), Is.False);
            Assert.That(FarScenerySkirt.IsFarShellCandidate(true, false, true, Box(-883, -1, -883, 883, -1, 883), 1766), Is.False);

            // Small distant city piece in Zanarkand (< 25% room width) and degenerate inputs are rejected
            Assert.That(FarScenerySkirt.IsFarShellCandidate(true, false, false, Box(-300, -12, -300, 260, 25, 290), 3685), Is.False);
            Assert.That(FarScenerySkirt.IsFarShellCandidate(true, false, false, Box(0, 0, 0, 0, 0, 0), 1000), Is.False);
            Assert.That(FarScenerySkirt.IsFarShellCandidate(true, false, false, Box(-500, -50, -500, 500, 50, 500), 0), Is.False);
        }

        [Test]
        public void LowestInGroupSkipsUpperRingsAndKeepsSplitBottomHalves()
        {
            // Kilika non-water: m28 (-105.3) qualifies; m27 (0) and m26 (114.9) above it are skipped
            Assert.That(FarScenerySkirt.IsLowestInGroup(-105.3f, -105.3f, 2738f), Is.True);
            Assert.That(FarScenerySkirt.IsLowestInGroup(0.0f, -105.3f, 2738f), Is.False);
            Assert.That(FarScenerySkirt.IsLowestInGroup(114.9f, -105.3f, 2738f), Is.False);

            // Kilika water: m29 (-93.7) qualifies; m30 (-15.6) above it is skipped
            Assert.That(FarScenerySkirt.IsLowestInGroup(-93.7f, -93.7f, 2439f), Is.True);
            Assert.That(FarScenerySkirt.IsLowestInGroup(-15.6f, -93.7f, 2439f), Is.False);

            // Remiem Temple split dome: both halves (-86.6 and -84.2) qualify
            Assert.That(FarScenerySkirt.IsLowestInGroup(-86.6f, -86.6f, 1380f), Is.True);
            Assert.That(FarScenerySkirt.IsLowestInGroup(-84.2f, -86.6f, 1380f), Is.True);
        }

        [Test]
        public void RimAlphaRuleSkipsFadedBlendedRimsAndKeepsOpaqueAndSolidBlendedRims()
        {
            Assert.That(FarScenerySkirt.ShouldBuildForRimAlpha(blended: false, avgRimAlpha: 0f), Is.True);
            Assert.That(FarScenerySkirt.ShouldBuildForRimAlpha(blended: true, avgRimAlpha: 1f), Is.True);
            Assert.That(FarScenerySkirt.ShouldBuildForRimAlpha(blended: true, avgRimAlpha: 0.25f), Is.False);
            Assert.That(FarScenerySkirt.ShouldBuildForRimAlpha(blended: true, avgRimAlpha: 0f), Is.False);
        }

        [Test]
        public void SkySkirtExtrudesBottomRimWithClampedUvsAndInwardWindingAndBottomCap()
        {
            var src = MakeCylinder(16, 16, 1200f, -100f, 80f, 0.95f, 0.1f, 255, 255);
            Mesh? skirt = null;
            try
            {
                skirt = FarScenerySkirt.BuildSkirtMesh(src, 0, -2000f, isWater: false, blended: false, out int tris);
                Assert.That(skirt, Is.Not.Null);
                // 16 bottom rim edges * (2 wall tris + 1 bottom cap tri) = 48 tris
                Assert.That(tris, Is.EqualTo(48));
                Assert.That(skirt!.bounds.min.y, Is.EqualTo(-2000f).Within(1e-2f));
                Assert.That(skirt.bounds.max.y, Is.EqualTo(-100f).Within(1e-2f));

                // Non-water skirt clamps UVs to the bottom rim's exact V (0.95), never wrapping clouds from V=0.1
                foreach (var uv in skirt.uv)
                    Assert.That(uv.y, Is.EqualTo(0.95f).Within(1e-4f));

                // Verify wall triangles face inward (matching the parent cylinder's CW-from-inside winding in Unity LH)
                var v = skirt.vertices;
                var idx = skirt.triangles;
                int wallInward = 0, capUp = 0;
                for (int i = 0; i < idx.Length; i += 3)
                {
                    Vector3 a = v[idx[i]], b = v[idx[i + 1]], c = v[idx[i + 2]];
                    // Unity LH front normal for CW triangle (a, b, c) is Cross(b - a, c - a)
                    Vector3 n = Vector3.Cross(b - a, c - a);
                    Vector3 mid = (a + b + c) / 3f;
                    if (Mathf.Abs(n.y) > Mathf.Abs(n.x) + Mathf.Abs(n.z))
                    {
                        if (n.y > 0f) capUp++;
                    }
                    else
                    {
                        if (n.x * (-mid.x) + n.z * (-mid.z) > 0f) wallInward++;
                    }
                }
                Assert.That(wallInward, Is.EqualTo(32), "all 32 vertical skirt triangles face inward");
                Assert.That(capUp, Is.EqualTo(16), "all 16 bottom cap triangles face upward");
            }
            finally
            {
                Object.DestroyImmediate(src);
                if (skirt != null) Object.DestroyImmediate(skirt);
            }
        }

        [Test]
        public void WaterSkirtContinuesTilingUvsAndSkipsFadedBlendedCylinder()
        {
            // Solid-rim ocean cylinder like ptkl13 m29 (v increases going downward: -3.24 at top, -0.52 at bottom)
            var solidWater = MakeCylinder(16, 16, 1200f, -93.7f, -15.6f, -0.52f, -3.24f, 255, 255);
            // Faded-rim ocean cylinder like lchb02 m22 (alpha 0 at bottom rim)
            var fadedWater = MakeCylinder(16, 16, 300f, -73.8f, -1.6f, 1f, 0f, 0, 210);
            Mesh? skirt = null;
            Mesh? skipped = null;
            try
            {
                skirt = FarScenerySkirt.BuildSkirtMesh(solidWater, 0, -1000f, isWater: true, blended: true, out int tris);
                Assert.That(skirt, Is.Not.Null);
                Assert.That(tris, Is.EqualTo(48));
                // V should continue smoothly beyond -0.52 toward positive values at y = -1000
                float maxV = float.NegativeInfinity;
                foreach (var uv in skirt!.uv) if (uv.y > maxV) maxV = uv.y;
                Assert.That(maxV, Is.GreaterThan(10f), "water skirt continues tiling V downward");

                skipped = FarScenerySkirt.BuildSkirtMesh(fadedWater, 0, -1000f, isWater: true, blended: true, out int skippedTris);
                Assert.That(skipped, Is.Null);
                Assert.That(skippedTris, Is.EqualTo(0));
            }
            finally
            {
                Object.DestroyImmediate(solidWater);
                Object.DestroyImmediate(fadedWater);
                if (skirt != null) Object.DestroyImmediate(skirt);
                if (skipped != null) Object.DestroyImmediate(skipped);
            }
        }

        [Test]
        public void PartialBackdropArcOmitsBottomCap()
        {
            // 90-degree partial backdrop (4 of 16 sectors < CapMinSectors)
            var arc = MakeCylinder(16, 4, 1000f, -50f, 100f, 0.9f, 0.1f, 255, 255);
            Mesh? skirt = null;
            try
            {
                skirt = FarScenerySkirt.BuildSkirtMesh(arc, 0, -1500f, isWater: false, blended: false, out int tris);
                Assert.That(skirt, Is.Not.Null);
                Assert.That(tris, Is.EqualTo(8), "4 rim edges * 2 wall tris, no bottom cap");
            }
            finally
            {
                Object.DestroyImmediate(arc);
                if (skirt != null) Object.DestroyImmediate(skirt);
            }
        }

        [Test]
        public void FarPostTransparentSortsBeforeForegroundPostTransparent()
        {
            int farOcean = ClassicMaterials.RenderQueue(ClassicMaterials.EffectiveRenderOrder(2, 1), false, post: true, blend: true);
            int harbourWater = ClassicMaterials.RenderQueue(ClassicMaterials.EffectiveRenderOrder(28, 0), false, post: true, blend: true);
            Assert.That(farOcean, Is.EqualTo(3790));
            Assert.That(harbourWater, Is.EqualTo(3800));
            Assert.That(farOcean, Is.LessThan(harbourWater));
        }

        [Test]
        public void HorizonFillActivatesOnlyInOwnCamerasOn3dMapsWithSkyVisible()
        {
            Assert.That(HorizonFillPass.ShouldBeActive(CameraMode.Game, false, false, true, false), Is.False);
            Assert.That(HorizonFillPass.ShouldBeActive(CameraMode.Third, false, false, true, false), Is.True);
            Assert.That(HorizonFillPass.ShouldBeActive(CameraMode.First, false, false, true, false), Is.True);
            Assert.That(HorizonFillPass.ShouldBeActive(CameraMode.Free, false, false, true, false), Is.True);
            Assert.That(HorizonFillPass.ShouldBeActive(CameraMode.Third, skyHidden: true, false, true, false), Is.False);
            Assert.That(HorizonFillPass.ShouldBeActive(CameraMode.Third, false, layersOnly: true, true, false), Is.False);
            Assert.That(HorizonFillPass.ShouldBeActive(CameraMode.Third, false, false, hasMap: false, false), Is.False);
            Assert.That(HorizonFillPass.ShouldBeActive(CameraMode.Third, false, false, true, disabled: true), Is.False);
        }

        [Test]
        public void MultiSubmeshSharedSeamDoesNotExtrudeUpperSubmeshDownward()
        {
            // Two stacked rings sharing a horizontal seam at y = 0 (submesh 0: -100..0, submesh 1: 0..100),
            // matching multi-submesh domes like maca00, mtgz08, bsil05_a, kino04, kino07.
            const int sides = 16;
            int cols = sides + 1;
            var verts = new Vector3[cols * 3];
            for (int i = 0; i < cols; i++)
            {
                float ang = (float)i / sides * Mathf.PI * 2f;
                float x = Mathf.Sin(ang) * 500f, z = Mathf.Cos(ang) * 500f;
                verts[i] = new Vector3(x, -100f, z);
                verts[cols + i] = new Vector3(x, 0f, z);
                verts[2 * cols + i] = new Vector3(x, 100f, z);
            }
            var lowTris = new int[sides * 6];
            var highTris = new int[sides * 6];
            for (int i = 0; i < sides; i++)
            {
                int k = i * 6;
                int b0 = i, b1 = i + 1, m0 = cols + i, m1 = cols + i + 1, t0 = 2 * cols + i, t1 = 2 * cols + i + 1;
                lowTris[k] = b0; lowTris[k + 1] = m0; lowTris[k + 2] = b1;
                lowTris[k + 3] = b1; lowTris[k + 4] = m0; lowTris[k + 5] = m1;
                highTris[k] = m0; highTris[k + 1] = t0; highTris[k + 2] = m1;
                highTris[k + 3] = m1; highTris[k + 4] = t0; highTris[k + 5] = t1;
            }
            var m = new Mesh { name = "TwoRingDome", subMeshCount = 2 };
            m.vertices = verts;
            m.SetTriangles(lowTris, 0, true);
            m.SetTriangles(highTris, 1, true);
            m.RecalculateBounds();
            Mesh? lowSkirt = null;
            Mesh? highSkirt = null;
            try
            {
                highSkirt = FarScenerySkirt.BuildSkirtMesh(m, 1, -1500f, isWater: false, blended: false, out int highTrisOut);
                Assert.That(highSkirt, Is.Null, "upper submesh sharing a seam with lower submesh must not extrude a wall");
                Assert.That(highTrisOut, Is.EqualTo(0));

                lowSkirt = FarScenerySkirt.BuildSkirtMesh(m, 0, -1500f, isWater: false, blended: false, out int lowTrisOut);
                Assert.That(lowSkirt, Is.Not.Null);
                Assert.That(lowTrisOut, Is.EqualTo(48));
            }
            finally
            {
                Object.DestroyImmediate(m);
                if (lowSkirt != null) Object.DestroyImmediate(lowSkirt);
                if (highSkirt != null) Object.DestroyImmediate(highSkirt);
            }
        }

        [Test]
        public void InvertedTransformExtrudesDownwardInMapSpace()
        {
            // Local cylinder spans y = 45..420; rotated 180 deg around Z (like mihn02 m58),
            // in map space it spans y = -420..-45, so its map-space bottom rim is at local y = +420
            // and extruding down to map y = -1500 produces local y = +1500.
            var src = MakeCylinder(16, 16, 500f, 45f, 420f, 0.9f, 0.1f, 255, 255);
            var flipZ = Matrix4x4.Rotate(Quaternion.Euler(0f, 0f, 180f));
            Mesh? skirt = null;
            try
            {
                skirt = FarScenerySkirt.BuildSkirtMesh(src, 0, -1500f, isWater: false, blended: false, flipZ, out int tris);
                Assert.That(skirt, Is.Not.Null);
                Assert.That(tris, Is.EqualTo(48));
                float mapMinY = float.PositiveInfinity, mapMaxY = float.NegativeInfinity;
                foreach (var v in skirt!.vertices)
                {
                    float my = flipZ.MultiplyPoint3x4(v).y;
                    if (my < mapMinY) mapMinY = my;
                    if (my > mapMaxY) mapMaxY = my;
                }
                Assert.That(mapMaxY, Is.EqualTo(-420f).Within(1e-2f), "skirt starts at map-space bottom rim (-420)");
                Assert.That(mapMinY, Is.EqualTo(-1500f).Within(1e-2f), "skirt extrudes downward in map space to -1500");
            }
            finally
            {
                Object.DestroyImmediate(src);
                if (skirt != null) Object.DestroyImmediate(skirt);
            }
        }

        [Test]
        public void UnmarkedUpperDomeAboveLowerPerimeterShellIsRejected()
        {
            // S.S. Liki slik11: unmarked UV-scrolled dome m1 at y=+28.7 above lower cylinder m0 at y=-92.4 (roomW=338)
            Assert.That(FarScenerySkirt.IsAboveLowerPerimeterShell(farBackground: false, water: false, 28.7f, -92.4f, 338f), Is.True);
            // Besaid Crossroads bsil02: unmarked dome m23 at y=-12.8 IS the lowest wide shell
            Assert.That(FarScenerySkirt.IsAboveLowerPerimeterShell(farBackground: false, water: false, -12.8f, -12.8f, 398f), Is.False);
            // Marked DobjKind == 1 and water shells use their own group lowest-ring rule
            Assert.That(FarScenerySkirt.IsAboveLowerPerimeterShell(farBackground: true, water: false, 28.7f, -92.4f, 338f), Is.False);
            Assert.That(FarScenerySkirt.IsAboveLowerPerimeterShell(farBackground: false, water: true, -27.0f, -180.2f, 1380f), Is.False);
        }

        [Test]
        public void HorizonFillSkipsWhenFrustumLooksAboveHorizonOrInsideOpaqueSeal()
        {
            float tanY = Mathf.Tan(50f * 0.5f * Mathf.Deg2Rad);
            float tanX = tanY * (16f / 9f);
            // Pitched 35 deg upward: bottom edge of 50-deg FOV is +10 deg above horizon -> skip
            var upRot = Quaternion.Euler(-35f, 0f, 0f);
            Assert.That(HorizonFillPass.FrustumSeesBelowHorizon(upRot * Vector3.forward, upRot * Vector3.right * tanX, upRot * Vector3.up * tanY, tanX, tanY), Is.False);
            // Level or pitched downward -> active
            var levelRot = Quaternion.identity;
            Assert.That(HorizonFillPass.FrustumSeesBelowHorizon(levelRot * Vector3.forward, levelRot * Vector3.right * tanX, levelRot * Vector3.up * tanY, tanX, tanY), Is.True);
            var downRot = Quaternion.Euler(15f, 180f, 0f);
            Assert.That(HorizonFillPass.FrustumSeesBelowHorizon(downRot * Vector3.forward, downRot * Vector3.right * tanX, downRot * Vector3.up * tanY, tanX, tanY), Is.True);

            // Closed 360-deg opaque cylinder builds a valid OpaqueSeal; partial arc does not
            var full = MakeCylinder(16, 16, 1200f, -100f, 80f, 0.95f, 0.1f, 255, 255);
            var arc = MakeCylinder(16, 8, 1200f, -100f, 80f, 0.95f, 0.1f, 255, 255);
            Mesh? fullSkirt = null;
            Mesh? arcSkirt = null;
            try
            {
                fullSkirt = FarScenerySkirt.BuildSkirtMesh(full, 0, -2000f, isWater: false, blended: false, Matrix4x4.identity, out _, out var fullSeal);
                arcSkirt = FarScenerySkirt.BuildSkirtMesh(arc, 0, -2000f, isWater: false, blended: false, Matrix4x4.identity, out _, out var arcSeal);
                Assert.That(fullSeal.Valid, Is.True);
                Assert.That(arcSeal.Valid, Is.False);
                Assert.That(fullSeal.ContainsCamera(new Vector3(0f, 10f, 0f)), Is.True, "camera inside seal skips fill pass");
                Assert.That(fullSeal.ContainsCamera(new Vector3(0f, 120f, 0f)), Is.False, "camera above top rim still runs fill pass");
                Assert.That(fullSeal.ContainsCamera(new Vector3(1150f, 10f, 0f)), Is.False, "camera outside inner radius still runs fill pass");
            }
            finally
            {
                Object.DestroyImmediate(full);
                Object.DestroyImmediate(arc);
                if (fullSkirt != null) Object.DestroyImmediate(fullSkirt);
                if (arcSkirt != null) Object.DestroyImmediate(arcSkirt);
            }
        }
    }
}
