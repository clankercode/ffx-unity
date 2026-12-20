// FFXU (lanes B90, B116): EditMode unit tests for Smooth hands (Loop subdivision, vertex/skin integrity,
// welded seams, cloth locking, worker-thread data path), High-detail field models (battle rule, retargeting,
// cloth draping, procedural blink, HiddenParts remapping), and Settings defaults/CLI/live-look integration.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Animation;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.ModelDetail;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class ModelDetailTests
    {
        [TearDown]
        public void TearDown()
        {
            ModelDetailSettings.ResetForTest();
            LiveLook.ForgetForTest();
            UserSettings.ResetForTest(); // review (B302): some tests set the swap on UserSettings.Current
        }

        [Test]
        public void HighDetailFieldIsRemasteredOnlyAndBattleSwapsOnlyYunaAndRikku()
        {
            string[] lows = { "c001", "c002", "c003", "c004", "c005", "c006", "c007", "c008" };
            string[] highs = { "c101", "c102", "c103", "c104", "c105", "c106", "c107", "c108" };

            for (int i = 0; i < lows.Length; i++)
            {
                // Field + Remastered + Enabled -> swaps to c10x.
                Assert.AreEqual(highs[i], ModelDetailSettings.ResolveModel(lows[i], enabled: true, classic: false, inBattle: false));
                // Lane B482: Remastered battle shows Yuna's and Rikku's HD model (either setting); the others keep theirs.
                bool battleHd = lows[i] == "c002" || lows[i] == "c007";
                Assert.AreEqual(battleHd ? highs[i] : lows[i], ModelDetailSettings.ResolveModel(lows[i], enabled: true, classic: false, inBattle: true));
                Assert.AreEqual(battleHd ? highs[i] : lows[i], ModelDetailSettings.ResolveModel(lows[i], enabled: false, classic: false, inBattle: true));
                Assert.AreEqual(lows[i], ModelDetailSettings.ResolveModel(lows[i], enabled: true, classic: true, inBattle: true), "Classic battle");
                // Classic look: NEVER swaps!
                Assert.AreEqual(lows[i], ModelDetailSettings.ResolveModel(lows[i], enabled: true, classic: true, inBattle: false));
                // Option Off: NEVER swaps!
                Assert.AreEqual(lows[i], ModelDetailSettings.ResolveModel(lows[i], enabled: false, classic: false, inBattle: false));
            }

            // Battle level path guard.
            Assert.IsTrue(ModelDetailSettings.IsBattleLevel("/btlmap/cdsp/cdsp00_a/"));
            Assert.IsTrue(ModelDetailSettings.IsBattleLevel("/btlmap/bsil/bsil00_a/"));
            Assert.IsFalse(ModelDetailSettings.IsBattleLevel("/map/bsil/bsil00/"));

            // Outfit variants, native cutscene c10x, NPCs, monsters stay untouched.
            Assert.AreEqual("c041", ModelDetailSettings.ResolveModel("c041", enabled: true, classic: false, inBattle: false));
            Assert.AreEqual("c101", ModelDetailSettings.ResolveModel("c101", enabled: true, classic: false, inBattle: false));
            Assert.AreEqual("n027", ModelDetailSettings.ResolveModel("n027", enabled: true, classic: false, inBattle: false));
            Assert.AreEqual("m001", ModelDetailSettings.ResolveModel("m001", enabled: true, classic: false, inBattle: false));
        }

        [Test]
        public void ShouldSmoothModelTargetsCharactersAndNpcsNotWeaponsOrMonsters()
        {
            Assert.IsTrue(ModelDetailSettings.ShouldSmoothModel("chr", "c001"));
            Assert.IsTrue(ModelDetailSettings.ShouldSmoothModel("chr", "c007"));
            Assert.IsTrue(ModelDetailSettings.ShouldSmoothModel("chr", "c041"));
            Assert.IsTrue(ModelDetailSettings.ShouldSmoothModel("chr", "c102"));
            Assert.IsTrue(ModelDetailSettings.ShouldSmoothModel("chr", "n027"));
            Assert.IsFalse(ModelDetailSettings.ShouldSmoothModel("chr", "m001"));
            Assert.IsFalse(ModelDetailSettings.ShouldSmoothModel("chr", "w001"));
            Assert.IsFalse(ModelDetailSettings.ShouldSmoothModel("chr", "s001"));
            Assert.IsFalse(ModelDetailSettings.ShouldSmoothModel("map", "c001"));
        }

        [Test]
        public void HiddenPartsRemappingPreventsSwappedActorsFromVanishing()
        {
            // Unswapped passes through untouched.
            Assert.AreEqual(0b1010UL, ModelDetailSettings.RemapHiddenPartsMask("c003", "c003", 0b1010UL));
            // Tidus c001 -> c101 swaps head (0) and body (1).
            Assert.AreEqual(0b10UL, ModelDetailSettings.RemapHiddenPartsMask("c001", "c101", 0b01UL));
            Assert.AreEqual(0b01UL, ModelDetailSettings.RemapHiddenPartsMask("c001", "c101", 0b10UL));
            // Auron c003 field hides battle arm (bit 1): must NOT hide c103's entire body (bit 1)!
            Assert.AreEqual(0UL, ModelDetailSettings.RemapHiddenPartsMask("c003", "c103", 1UL << 1));
            // Lulu c006 skirt toggle (bit 1) and Rikku c007 scarf/goggle toggle (bit 2): must NOT hide full body!
            Assert.AreEqual(0UL, ModelDetailSettings.RemapHiddenPartsMask("c006", "c106", 1UL << 1));
            Assert.AreEqual(0UL, ModelDetailSettings.RemapHiddenPartsMask("c007", "c107", 1UL << 2));
            // Hiding ALL body parts of c003 hides all of c103.
            Assert.AreEqual(ulong.MaxValue, ModelDetailSettings.RemapHiddenPartsMask("c003", "c103", 0b10111UL));
            // FFX-2 models (x2_*) ignore partial FFX arm/goggle toggles and hide only when all FFX body parts are hidden.
            Assert.IsTrue(ModelDetailSettings.IsX2Model("x2_c026"));
            Assert.IsTrue(ModelDetailSettings.IsX2Model("X2_C001"));
            Assert.IsFalse(ModelDetailSettings.IsX2Model("c007"));
            Assert.AreEqual(0UL, ModelDetailSettings.RemapHiddenPartsMask("c007", "x2_c026", 1UL << 1));
            Assert.AreEqual(0UL, ModelDetailSettings.RemapHiddenPartsMask("c007", "x2_c026", 1UL << 2));
            Assert.AreEqual(ulong.MaxValue, ModelDetailSettings.RemapHiddenPartsMask("c007", "x2_c026", 0b00111UL));
            Assert.AreEqual(0UL, ModelDetailSettings.RemapHiddenPartsMask("c002", "x2_c001", 1UL << 2));
            Assert.AreEqual(ulong.MaxValue, ModelDetailSettings.RemapHiddenPartsMask("c002", "x2_c001", 0b00101UL));
        }

        [Test]
        public void OldSettingsFileGetsSmoothHandsOnAndHighDetailOffDefaults()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ffxu-b116-settings-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                // Simulate a settings.json written before lane B116 (neither field present).
                File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"FrameLimit\":60,\"ClassicLook\":false,\"Shadows\":2}");
                var loaded = UserSettings.Load(dir);
                Assert.IsTrue(loaded.SmoothHands, "Old settings.json must default SmoothHands to On.");
                Assert.IsFalse(loaded.HighDetailFieldModels, "Old settings.json must default HighDetailFieldModels to Off.");
                Assert.AreEqual(60, loaded.FrameLimit, "Other rows must not be reset when loading old settings.json.");
                Assert.AreEqual(2, loaded.Shadows, "Other rows must not be reset when loading old settings.json.");
                Assert.IsFalse(loaded.ClassicLook, "Other rows must not be reset when loading old settings.json.");

                // Save and reload round-trip preserves both rows.
                loaded.SmoothHands = false;
                loaded.HighDetailFieldModels = true;
                loaded.Save(dir);
                var reloaded = UserSettings.Load(dir);
                Assert.IsFalse(reloaded.SmoothHands, "Saved SmoothHands=false must reload.");
                Assert.IsTrue(reloaded.HighDetailFieldModels, "Saved HighDetailFieldModels=true must reload.");
                Assert.AreEqual(60, reloaded.FrameLimit);
                Assert.AreEqual(2, reloaded.Shadows);
                // Restore for label checks below.
                loaded.SmoothHands = true;
                loaded.HighDetailFieldModels = false;

                // CLI overrides work cleanly.
                var off = loaded.WithOverrides(k => k == "smooth-hands" ? "off" : null, _ => false);
                Assert.IsFalse(off.SmoothHands);
                var high = loaded.WithOverrides(k => k == "high-detail-field-models" ? "on" : null, _ => false);
                Assert.IsTrue(high.HighDetailFieldModels);
                var alias = loaded.WithOverrides(k => k == "high-poly-models" ? "on" : null, _ => false);
                Assert.IsTrue(alias.HighDetailFieldModels);

                // Graphics row labels reflect Remastered vs Classic and CLI overrides.
                LiveLook.ResetForTest(classic: false, pinned: false);
                Assert.AreEqual("On", ModelDetailSettings.SmoothHandsLabel(loaded));
                Assert.AreEqual("Off", ModelDetailSettings.HighDetailFieldLabel(loaded));
                ModelDetailSettings.OverrideCliForTest(smoothHands: false, highDetailField: true);
                Assert.AreEqual("Off", ModelDetailSettings.SmoothHandsLabel(loaded));
                Assert.AreEqual("On", ModelDetailSettings.HighDetailFieldLabel(loaded));
                ModelDetailSettings.ResetForTest();
                LiveLook.ResetForTest(classic: true, pinned: false);
                Assert.AreEqual("Off (Classic look)", ModelDetailSettings.SmoothHandsLabel(loaded));
                Assert.AreEqual("Off (Classic look)", ModelDetailSettings.HighDetailFieldLabel(loaded));
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void MirrorXIsInvolutionAndConjugatesTransform()
        {
            var t = Matrix4x4.TRS(new Vector3(1.5f, -2.0f, 3.25f), Quaternion.Euler(25f, -40f, 15f), Vector3.one);
            var mirrored = ModelRetarget.MirrorX(t);
            var back = ModelRetarget.MirrorX(mirrored);
            for (int i = 0; i < 16; i++)
                Assert.AreEqual(t[i], back[i], 1e-5f);

            var b = Matrix4x4.TRS(new Vector3(-0.3f, 0.7f, 0.2f), Quaternion.Euler(-10f, 60f, 5f), Vector3.one);
            var lhs = ModelRetarget.MirrorX(t * b);
            var rhs = ModelRetarget.MirrorX(t) * ModelRetarget.MirrorX(b);
            for (int i = 0; i < 16; i++)
                Assert.AreEqual(lhs[i], rhs[i], 1e-4f);

            // Lane B158: MirrorX(Quaternion) must agree with MirrorX(Matrix4x4.Rotate(q)).
            var q = Quaternion.Euler(37f, -112f, 64f);
            var mq = ModelRetarget.MirrorX(q);
            var mm = ModelRetarget.MirrorX(Matrix4x4.Rotate(q)).rotation;
            Assert.Less(Quaternion.Angle(mq, mm), 1e-3f);
            Assert.Less(Quaternion.Angle(ModelRetarget.MirrorX(mq), q), 1e-3f);
        }

        [Test]
        public void ModelRetargetDisambiguatesHeadFromWristAndReleasesLegacyDummyJaw()
        {
            // Synthetic rig combining Tidus/Yuna/Lulu (lateral wrists with many unmatched finger bones)
            // and Auron/Kimahri/Lulu/Seymour (legacy unskinned dummy jaw directly under Head).
            var low = new Dictionary<int, ModelRetarget.GltfBone>();
            AddBone(low, 0, -1, Vector3.zero, Quaternion.identity, skinned: false);                        // root
            AddBone(low, 1, 0, new Vector3(0f, -12f, 0f), Quaternion.identity, skinned: true);             // head
            AddBone(low, 2, 1, new Vector3(0f, -11.5f, 0.4f), Quaternion.identity, skinned: true);         // low jaw (leaf)
            AddBone(low, 3, 0, new Vector3(-4f, -8f, 0f), Quaternion.identity, skinned: true);             // L wrist
            AddBone(low, 4, 3, new Vector3(-4.2f, -7.5f, 0.2f), Quaternion.identity, skinned: true);       // L finger

            var high = new Dictionary<int, ModelRetarget.GltfBone>();
            AddBone(high, 0, -1, Vector3.zero, Quaternion.identity, skinned: false);                       // root
            AddBone(high, 1, 0, new Vector3(0f, -12f, 0f), Quaternion.identity, skinned: true);            // head
            AddBone(high, 2, 1, new Vector3(0f, -11.5f, 0.4f), Quaternion.identity, skinned: false);       // legacy dummy jaw (sk=0)
            // faceRoot sits slightly offset from head with its own facial coordinate frame (so Pass 1 does not match it).
            AddBone(high, 3, 1, new Vector3(0f, -12.25f, 0.08f), Quaternion.Euler(0f, 90f, 0f), skinned: true);
            // real jaw under faceRoot with opposite local orientation (dot = -1) + 3 skinned lip/chin children
            AddBone(high, 4, 3, new Vector3(0f, -11.3f, 0.55f), Quaternion.Euler(0f, 180f, 0f), skinned: true);
            AddBone(high, 5, 4, new Vector3(0f, -11.1f, 0.7f), Quaternion.identity, skinned: true);
            AddBone(high, 6, 4, new Vector3(0.2f, -11.2f, 0.65f), Quaternion.identity, skinned: true);
            AddBone(high, 7, 4, new Vector3(-0.2f, -11.2f, 0.65f), Quaternion.identity, skinned: true);
            AddBone(high, 8, 0, new Vector3(-4f, -8f, 0f), Quaternion.identity, skinned: true);            // L wrist
            // Add 24 facial skinned bones under faceRoot (elem 3).
            int nextElem = 9;
            for (int i = 0; i < 24; i++)
                AddBone(high, nextElem++, 3, new Vector3((i % 5 - 2) * 0.1f, -12.3f - (i / 5) * 0.1f, 0.5f), Quaternion.identity, skinned: true);
            // Add 26 unmatched lateral skinned finger bones under L wrist (elem 8) — more than head if midline weren't checked!
            for (int i = 0; i < 26; i++)
                AddBone(high, nextElem++, 8, new Vector3(-4.2f - (i % 5) * 0.1f, -7.5f + (i / 5) * 0.1f, 0.2f), Quaternion.identity, skinned: true);

            var map = ModelRetarget.BuildFromBones("c006", low, "c106", high, retargetFingers: true, retargetJaw: true);
            Assert.AreEqual(1, map.HeadHighElement, "Head must be the midline head, never a lateral wrist.");
            Assert.AreEqual(1, map.HeadLowElement);
            Assert.AreEqual(4, map.JawHighElement, "Real jaw under faceRoot must be mapped.");
            Assert.AreEqual(2, map.JawLowElement);
            Assert.IsTrue(map.HighToLowElement.TryGetValue(4, out int jawLow) && jawLow == 2);
            Assert.IsFalse(map.HighToLowElement.ContainsKey(2), "Legacy dummy jaw directly under head must be released.");
            Assert.IsTrue(map.HighOffsets.TryGetValue(4, out var jawOff), "Opposite-rest jaw must receive a rest-frame offset.");
            Assert.Greater(Quaternion.Angle(Quaternion.identity, jawOff.rotation), 170f);
        }

        [Test]
        public void ModelRetargetJawOffsetCompensatesTiltedHeadBindPose()
        {
            // Seymour c008->c108 case: high head matches low head in Pass 2 (chain) with a 10.55 deg bind-pose tilt.
            // Jaw offset must be computed in head-local space so jaw-to-faceRoot angle is 0.0 deg at rest.
            var low = new Dictionary<int, ModelRetarget.GltfBone>();
            AddBone(low, 0, -1, Vector3.zero, Quaternion.identity, skinned: false);
            AddBone(low, 1, 0, new Vector3(0f, -17.46f, -0.10f), Quaternion.identity, skinned: true);
            AddBone(low, 2, 1, new Vector3(0f, -17.66f, -0.20f), Quaternion.Euler(0f, 0f, -12f), skinned: true);

            var high = new Dictionary<int, ModelRetarget.GltfBone>();
            AddBone(high, 0, -1, Vector3.zero, Quaternion.identity, skinned: false);
            // High head shifted 0.06 (misses Pass 1, matched by Pass 2 chain) and tilted 10.55 deg from low head.
            Quaternion headTilt = Quaternion.Euler(0f, 0f, 10.55f);
            AddBone(high, 1, 0, new Vector3(0.06f, -17.46f, -0.10f), headTilt, skinned: true,
                localOverride: (new Vector3(0f, -17.46f, -0.10f), headTilt));
            // faceRoot under tilted head + jaw with opposite orientation + 24 facial skinned bones.
            AddBone(high, 3, 1, new Vector3(0.06f, -18.23f, -0.34f), headTilt * Quaternion.Euler(0f, 90f, 0f), skinned: true);
            AddBone(high, 4, 3, new Vector3(0.06f, -17.90f, -0.44f), headTilt * Quaternion.Euler(0f, 180f, 0f), skinned: true);
            AddBone(high, 5, 4, new Vector3(0.06f, -17.80f, -0.30f), headTilt, skinned: true);
            AddBone(high, 6, 4, new Vector3(0.20f, -17.85f, -0.35f), headTilt, skinned: true);
            int nextElem = 7;
            for (int i = 0; i < 24; i++)
                AddBone(high, nextElem++, 3, new Vector3((i % 5 - 2) * 0.1f, -18.3f - (i / 5) * 0.1f, -0.3f), headTilt, skinned: true);

            var map = ModelRetarget.BuildFromBones("c008", low, "c108", high, retargetFingers: true, retargetJaw: true);
            Assert.AreEqual(4, map.JawHighElement);
            Assert.AreEqual(2, map.JawLowElement);
            Assert.IsTrue(map.HighOffsets.TryGetValue(4, out var jawOffU));

            // Simulate BoneDriver at rest: headHigh = lowHeadCur, faceRoot = headHigh * faceRootLocalU,
            // highJawCur = lowJawCur * jawOffU -> highJawLocal must equal highJawRestLocal (0.0 deg error!).
            Matrix4x4 lowHeadU = ModelRetarget.MirrorX(low[1].World);
            Matrix4x4 lowJawU = ModelRetarget.MirrorX(low[2].World);
            Matrix4x4 faceRootLocalU = ModelRetarget.MirrorX(high[1].World.inverse * high[3].World);
            Matrix4x4 highJawCurU = lowJawU * jawOffU;
            Matrix4x4 faceRootCurU = lowHeadU * faceRootLocalU;
            Quaternion liveJawLocalU = (faceRootCurU.inverse * highJawCurU).rotation;
            Assert.Less(Quaternion.Angle(map.HighJawRestLocal, liveJawLocalU), 0.05f,
                "Jaw local rotation at rest must match HighJawRestLocal even when high/low heads differ by 10.55 deg.");
        }

        [Test]
        public void ModelRetargetRepairsRolledEyeballGimbalAndSparesNeutralEyes()
        {
            Quaternion pitchRot = Quaternion.Euler(0f, 90f, 0f);
            Quaternion neutralYaw = Quaternion.Inverse(pitchRot);
            // Kimahri c104 bug: yaw bone exported rolled ~129 deg away from Inverse(pitch).
            Quaternion rolledYaw = Quaternion.Euler(129f, -90f, 0f);

            var low = new Dictionary<int, ModelRetarget.GltfBone>();
            AddBone(low, 0, -1, Vector3.zero, Quaternion.identity, skinned: false);
            AddBone(low, 1, 0, new Vector3(0f, -12f, 0f), Quaternion.identity, skinned: true);

            var high = new Dictionary<int, ModelRetarget.GltfBone>();
            AddBone(high, 0, -1, Vector3.zero, Quaternion.identity, skinned: false);
            AddBone(high, 1, 0, new Vector3(0f, -12f, 0f), Quaternion.identity, skinned: true);
            AddBone(high, 2, 1, new Vector3(0f, -12.25f, 0.08f), Quaternion.Euler(0f, 90f, 0f), skinned: true); // faceRoot
            // Rolled left eyeball gimbal (elems 3 -> 4 -> 5)
            AddBone(high, 3, 2, new Vector3(0.4f, -12.6f, 0.5f), rolledYaw, skinned: true, localOverride: (new Vector3(0.4f, -0.35f, 0.42f), rolledYaw));
            AddBone(high, 4, 3, new Vector3(0.4f, -12.6f, 0.5f), pitchRot, skinned: true, localOverride: (Vector3.zero, pitchRot));
            AddBone(high, 5, 4, new Vector3(0.4f, -12.6f, 0.5f), Quaternion.identity, skinned: true, localOverride: (Vector3.zero, Quaternion.identity));
            // Neutral right eyeball gimbal (elems 6 -> 7 -> 8)
            AddBone(high, 6, 2, new Vector3(-0.4f, -12.6f, 0.5f), neutralYaw, skinned: true, localOverride: (new Vector3(-0.4f, -0.35f, 0.42f), neutralYaw));
            AddBone(high, 7, 6, new Vector3(-0.4f, -12.6f, 0.5f), pitchRot, skinned: true, localOverride: (Vector3.zero, pitchRot));
            AddBone(high, 8, 7, new Vector3(-0.4f, -12.6f, 0.5f), Quaternion.identity, skinned: true, localOverride: (Vector3.zero, Quaternion.identity));
            int nextElem = 9;
            for (int i = 0; i < 24; i++)
                AddBone(high, nextElem++, 2, new Vector3((i % 5 - 2) * 0.1f, -12.2f, 0.4f), Quaternion.identity, skinned: true);

            var map = ModelRetarget.BuildFromBones("c004", low, "c104", high, retargetFingers: true, retargetJaw: true);
            Assert.AreEqual(1, map.EyeballRestFixes, "Exactly one rolled eyeball gimbal should be repaired.");
            Assert.IsTrue(map.RestRotationOverrides.TryGetValue(3, out var fixedRot), "Rolled eyeball yaw bone must get neutral rest override.");
            Assert.IsFalse(map.RestRotationOverrides.ContainsKey(6), "Already-neutral eyeball yaw bone must not be touched.");
            Assert.Less(Quaternion.Angle(fixedRot, ModelRetarget.MirrorX(neutralYaw)), 1e-2f);
        }

        [Test]
        public void ModelRetargetMapsCoherentFingerChainsForFlippedThumbsTuckedWristAndKimahriGripBones()
        {
            var low = new Dictionary<int, ModelRetarget.GltfBone>();
            AddBone(low, 0, -1, Vector3.zero, Quaternion.identity, skinned: false);
            // Tucked wrist near midline (x = 0.18, like Auron c003->c103 H[168]) with an intermediate low palm hub (56/104)
            AddBone(low, 1, 0, new Vector3(0.18f, -6f, 1.0f), Quaternion.identity, skinned: true);
            AddBone(low, 2, 1, new Vector3(0.18f, -5.9f, 1.0f), Quaternion.identity, skinned: true); // low palm hub (>=3 skinned kids)
            // Right wrist with 11+ descendants: 5 finger roots + 5 skinned grip bones (like Kimahri c004 28/55)
            AddBone(low, 20, 0, new Vector3(-4.0f, -6f, 0.5f), Quaternion.identity, skinned: true);

            var high = new Dictionary<int, ModelRetarget.GltfBone>();
            AddBone(high, 0, -1, Vector3.zero, Quaternion.identity, skinned: false);
            AddBone(high, 1, 0, new Vector3(0.18f, -6f, 1.0f), Quaternion.identity, skinned: true);
            AddBone(high, 20, 0, new Vector3(-4.0f, -6f, 0.5f), Quaternion.identity, skinned: true);

            // Add 5 finger chains on tucked wrist (1): high 3-phalanx fingers have slightly shifted bases and tilted local axes
            // (so they belong to the finger pass, not Pass 1), and thumb (f=0) sits at exact low pos with 180-deg flipped axes
            // (verifying Pass 2's orientation guard does not steal it without an offset).
            int lowNext = 3, highNext = 3;
            var lowThumbElems = new int[5];
            var highThumbElems = new int[5];
            for (int f = 0; f < 5; f++)
            {
                float zOff = 1.2f + f * 0.25f;
                int lf0 = lowNext++;
                int lf1 = lowNext++;
                lowThumbElems[f] = lf0;
                AddBone(low, lf0, 2, new Vector3(0.25f, -5.7f, zOff), Quaternion.identity, skinned: true);
                AddBone(low, lf1, lf0, new Vector3(0.25f, -5.3f, zOff), Quaternion.identity, skinned: true);

                Quaternion hfRot = f == 0 ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.Euler(0f, 25f, 0f);
                float baseShift = f == 0 ? 0f : 0.08f;
                int hf0 = highNext++;
                int hf1 = highNext++;
                int hf2 = highNext++;
                highThumbElems[f] = hf0;
                AddBone(high, hf0, 1, new Vector3(0.25f, -5.7f + baseShift, zOff), hfRot, skinned: true);
                AddBone(high, hf1, hf0, new Vector3(0.25f, -5.5f + baseShift, zOff), hfRot, skinned: true);
                AddBone(high, hf2, hf1, new Vector3(0.25f, -5.3f + baseShift, zOff), hfRot, skinned: true);
            }

            // Add 5 finger chains + 5 skinned grip bones (matched 1:1) on Kimahri-style right wrist (20).
            int lowRNext = 21, highRNext = 21;
            for (int g = 0; g < 5; g++)
            {
                int ge = lowRNext++;
                int hge = highRNext++;
                Vector3 gp = new Vector3(-4.0f, -6.1f - g * 0.15f, 0.5f);
                AddBone(low, ge, 20, gp, Quaternion.identity, skinned: true);
                AddBone(high, hge, 20, gp, Quaternion.identity, skinned: true);
            }
            var lowRFingers = new int[5];
            var highRFingers = new int[5];
            for (int f = 0; f < 5; f++)
            {
                float zOff = 0.7f + f * 0.25f;
                int lf0 = lowRNext++;
                int lf1 = lowRNext++;
                lowRFingers[f] = lf0;
                AddBone(low, lf0, 20, new Vector3(-4.2f, -5.7f, zOff), Quaternion.identity, skinned: true);
                AddBone(low, lf1, lf0, new Vector3(-4.2f, -5.3f, zOff), Quaternion.identity, skinned: true);

                Quaternion hfRot = Quaternion.Euler(0f, 25f, 0f);
                int hf0 = highRNext++;
                int hf1 = highRNext++;
                int hf2 = highRNext++;
                highRFingers[f] = hf0;
                AddBone(high, hf0, 20, new Vector3(-4.2f, -5.62f, zOff), hfRot, skinned: true);
                AddBone(high, hf1, hf0, new Vector3(-4.2f, -5.42f, zOff), hfRot, skinned: true);
                AddBone(high, hf2, hf1, new Vector3(-4.2f, -5.22f, zOff), hfRot, skinned: true);
            }

            var map = ModelRetarget.BuildFromBones("c004", low, "c104", high, retargetFingers: true, retargetJaw: true);
            Assert.AreEqual(30, map.FingerMatches, "All 30 phalanxes across both wrists (15 + 15) must map via finger pass.");
            // Flipped thumb on tucked wrist must map to low thumb WITH a rest offset (not stolen without offset by Pass 2).
            Assert.IsTrue(map.HighToLowElement.TryGetValue(highThumbElems[0], out int mappedThumb));
            Assert.AreEqual(lowThumbElems[0], mappedThumb);
            Assert.IsTrue(map.HighOffsets.TryGetValue(highThumbElems[0], out var thumbOff));
            Assert.Greater(Quaternion.Angle(Quaternion.identity, thumbOff.rotation), 170f);
            // Kimahri-style right wrist fingers must map coherently 1:1.
            for (int f = 0; f < 5; f++)
            {
                Assert.IsTrue(map.HighToLowElement.TryGetValue(highRFingers[f], out int lf));
                Assert.AreEqual(lowRFingers[f], lf, $"Right finger {f} root must map to matching low finger.");
            }
        }

        [Test]
        public void HighDetailClothRetargetBarycentricProjectionAndEvalTriangle()
        {
            Vector3 a = new Vector3(0f, 0f, 0f);
            Vector3 b = new Vector3(2f, 0f, 0f);
            Vector3 c = new Vector3(0f, 2f, 0f);

            // Interior point elevated along +Z normal by 0.25.
            float d2 = HighDetailClothRetarget.ClosestPointOnTriangle(new Vector3(0.5f, 0.5f, 0.25f), a, b, c, out float u, out float v, out float w);
            Assert.AreEqual(0.0625f, d2, 1e-5f);
            Assert.AreEqual(0.5f, u, 1e-4f);
            Assert.AreEqual(0.25f, v, 1e-4f);
            Assert.AreEqual(0.25f, w, 1e-4f);

            // Evaluate after translating and rotating triangle by 90 deg around X (normal moves from +Z to -Y).
            var rot = Quaternion.Euler(90f, 0f, 0f);
            Vector3 shift = new Vector3(10f, 3f, -2f);
            Vector3 qa = shift + rot * a, qb = shift + rot * b, qc = shift + rot * c;
            var bind = new ClothRetargetMap.TriBind(0, 1, 2, u, v, w, 0.25f);
            HighDetailClothRetarget.EvalTriangle(qa, qb, qc, 1f, 0.5f, 0.5f, bind, out var outPos, out float outW);
            Vector3 expected = shift + rot * new Vector3(0.5f, 0.5f, 0.25f);
            Assert.Less(Vector3.Distance(expected, outPos), 1e-4f);
            Assert.AreEqual(0.75f, outW, 1e-4f);

            // Exterior vertex clamping.
            float dv2 = HighDetailClothRetarget.ClosestPointOnTriangle(new Vector3(-1f, -1f, 0f), a, b, c, out u, out v, out w);
            Assert.AreEqual(2f, dv2, 1e-5f);
            Assert.AreEqual(1f, u, 1e-5f);
            Assert.AreEqual(0f, v, 1e-5f);
            Assert.AreEqual(0f, w, 1e-5f);
        }

        [Test]
        public void ClothViewEvalSwappedSurfaceMatchesEvalTriangleAndHandlesSentinels()
        {
            var positions = new Vector3[]
            {
                new Vector3(1.5f, 2.0f, -3.0f),
                new Vector3(3.5f, 2.5f, -2.0f),
                new Vector3(1.0f, 4.0f, -1.5f),
                new Vector3(float.NaN, 0f, 0f),
            };
            var weights = new float[] { 0.8f, 0.4f, 0.2f, 1.0f };
            var binds = new ClothRetargetMap.TriBind[]
            {
                new ClothRetargetMap.TriBind(0, 1, 2, 0.5f, 0.25f, 0.25f, 0.25f),
                new ClothRetargetMap.TriBind(0, 1, 2, 0.2f, 0.3f, 0.5f, 0f),
                // Out-of-range index clamps to last valid vertex (3 -> NaN -> sentinel w = -1).
                new ClothRetargetMap.TriBind(0, 1, 99, 0.3f, 0.3f, 0.4f, 0f),
                // Zero-weight point.
                new ClothRetargetMap.TriBind(0, 1, 2, 0.5f, 0.5f, 0f, -0.1f),
            };
            weights[0] = 0f; weights[1] = 0f; // bind 3 has weight 0, bind 0/1 have positive weight via vertex 2 (0.2)

            var dst = new Vector4[binds.Length];
            int weighted = FFXU.Runtime.Effects.ClothView.EvalSwappedSurface(positions, weights, positions.Length, binds, dst);
            Assert.AreEqual(2, weighted);

            for (int k = 0; k < binds.Length; k++)
            {
                var b = binds[k];
                int last = positions.Length - 1;
                int ia = Mathf.Min(b.A, last), ib = Mathf.Min(b.B, last), ic = Mathf.Min(b.C, last);
                HighDetailClothRetarget.EvalTriangle(
                    positions[ia], positions[ib], positions[ic],
                    weights[ia], weights[ib], weights[ic],
                    b, out var expPos, out float expW);
                bool ok = float.IsFinite(expPos.x) && float.IsFinite(expPos.y) && float.IsFinite(expPos.z);
                if (ok)
                {
                    Assert.AreEqual(expPos.x, dst[k].x, 1e-5f);
                    Assert.AreEqual(expPos.y, dst[k].y, 1e-5f);
                    Assert.AreEqual(expPos.z, dst[k].z, 1e-5f);
                    Assert.AreEqual(expW, dst[k].w, 1e-5f);
                }
                else
                {
                    Assert.AreEqual(-1f, dst[k].w);
                }
            }

            // NaN weight must sanitize to Vector4.zero (never upload NaN to GPU atlas).
            var nanWeights = new float[] { float.NaN, 0.5f, 0.5f, 1.0f };
            var nanBinds = new ClothRetargetMap.TriBind[] { new ClothRetargetMap.TriBind(0, 1, 2, 0.5f, 0.25f, 0.25f, 0f) };
            var nanDst = new Vector4[1];
            Assert.AreEqual(0, FFXU.Runtime.Effects.ClothView.EvalSwappedSurface(positions, nanWeights, positions.Length, nanBinds, nanDst));
            Assert.AreEqual(Vector4.zero, nanDst[0]);

            // Cache slot selection must protect keepUpdate even when update numbers jump backward (same-room reload).
            var binding = new FFXU.Runtime.Effects.ClothView.Binding
            {
                CacheValid0 = true, CacheUpdate0 = 2, CacheActor0 = 1, CacheRoom0 = 3,
                CacheValid1 = true, CacheUpdate1 = 501, CacheActor1 = 1, CacheRoom1 = 3,
            };
            // Fetching prev=1 while keeping cur=2 (in slot 0) must evict slot 1, not slot 0.
            Assert.IsFalse(FFXU.Runtime.Effects.ClothView.PickSwappedCacheSlot0(binding, 1, 3, keepUpdate: 2));
        }

        private static void AddBone(
            Dictionary<int, ModelRetarget.GltfBone> dict,
            int elem,
            int parentElem,
            Vector3 worldPos,
            Quaternion worldRot,
            bool skinned,
            (Vector3 pos, Quaternion rot)? localOverride = null)
        {
            var world = Matrix4x4.TRS(worldPos, worldRot, Vector3.one);
            Vector3 lp;
            Quaternion lr;
            if (localOverride.HasValue)
            {
                lp = localOverride.Value.pos;
                lr = localOverride.Value.rot;
            }
            else if (parentElem >= 0 && dict.TryGetValue(parentElem, out var pb))
            {
                var loc = pb.World.inverse * world;
                lp = loc.GetColumn(3);
                lr = loc.rotation;
            }
            else
            {
                lp = worldPos;
                lr = worldRot;
            }
            var local = Matrix4x4.TRS(lp, lr, Vector3.one);
            dict[elem] = new ModelRetarget.GltfBone(elem, parentElem, lp, lr, local, world, skinned);
        }

        [Test]
        public void NormalSmootherWeldsUvSeamsButPreservesDoubleSidedCards()
        {
            var verts = new[]
            {
                new Vector3(-1, 0, 0), new Vector3(0, 0, 0), new Vector3(0, 1, 0), new Vector3(-1, 1, 0),
                new Vector3(0, 0, 0), new Vector3(0, 0, -1), new Vector3(0, 1, -1), new Vector3(0, 1, 0),
                new Vector3(5, 0, 0), new Vector3(6, 0, 0), new Vector3(5, 1, 0),
                new Vector3(5, 0, 0), new Vector3(5, 1, 0), new Vector3(6, 0, 0),
            };
            var origNorms = new[]
            {
                Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward,
                Vector3.right, Vector3.right, Vector3.right, Vector3.right,
                Vector3.forward, Vector3.forward, Vector3.forward,
                Vector3.back, Vector3.back, Vector3.back,
            };
            var tris = new[] { new[] { 0, 2, 1, 0, 3, 2, 4, 7, 5, 5, 7, 6, 8, 10, 9, 11, 13, 12 } };

            var smooth = NormalSmoother.ComputeWeldedSmoothNormals(verts, origNorms, tris, out _, out int split);
            Assert.GreaterOrEqual(split, 2);
            Assert.Greater(Vector3.Dot(smooth[1], smooth[4]), 0.9999f);
            Assert.Greater(Vector3.Dot(smooth[2], smooth[7]), 0.9999f);
            Assert.Less(Vector3.Dot(smooth[8], smooth[11]), -0.99f);
        }

        [Test]
        public void LoopSubdividerPreservesClothIntegrityWeightsAndBlendShapes()
        {
            var src = BuildHandAndClothMesh();
            try
            {
                var clothMask = new[] { false, true };
                var handBones = new HashSet<int> { 1 };
                var dst = LoopSubdivider.Subdivide(src, clothMask, handBones, out var stats);
                try
                {
                    // Submesh 0 (hand tetrahedron, 4 tris) -> 16 tris; submesh 1 (cloth tri) locked at 1 tri!
                    Assert.AreEqual(2, dst.subMeshCount);
                    Assert.AreEqual(16, dst.GetTriangles(0).Length / 3);
                    Assert.AreEqual(1, dst.GetTriangles(1).Length / 3);
                    Assert.AreEqual(4, stats.SubdividedTriangles);

                    // Every vertex finite, within updated bounds, with finite in-range bone weights summing to 1.0.
                    var verts = dst.vertices;
                    var norms = dst.normals;
                    var bw = dst.boneWeights;
                    int boneCount = dst.bindposes.Length;
                    Assert.AreEqual(2, boneCount);
                    Assert.AreEqual(verts.Length, bw.Length);
                    var bounds = dst.bounds;
                    for (int i = 0; i < verts.Length; i++)
                    {
                        Assert.IsTrue(float.IsFinite(verts[i].x) && float.IsFinite(verts[i].y) && float.IsFinite(verts[i].z));
                        Assert.IsTrue(float.IsFinite(norms[i].x) && float.IsFinite(norms[i].y) && float.IsFinite(norms[i].z));
                        Assert.LessOrEqual(bounds.SqrDistance(verts[i]), 1e-4f, "Updated bounds must enclose all output vertices.");
                        Assert.IsFalse(float.IsNaN(bw[i].weight0) || float.IsNaN(bw[i].weight1) || float.IsNaN(bw[i].weight2) || float.IsNaN(bw[i].weight3));
                        Assert.GreaterOrEqual(bw[i].boneIndex0, 0); Assert.Less(bw[i].boneIndex0, boneCount);
                        Assert.GreaterOrEqual(bw[i].boneIndex1, 0); Assert.Less(bw[i].boneIndex1, boneCount);
                        Assert.GreaterOrEqual(bw[i].boneIndex2, 0); Assert.Less(bw[i].boneIndex2, boneCount);
                        Assert.GreaterOrEqual(bw[i].boneIndex3, 0); Assert.Less(bw[i].boneIndex3, boneCount);
                        float sum = bw[i].weight0 + bw[i].weight1 + bw[i].weight2 + bw[i].weight3;
                        Assert.AreEqual(1f, sum, 1e-4f);
                    }

                    // Cloth triangle vertex indices, positions, and UV2 cloth index untouched!
                    var clothTris = dst.GetTriangles(1);
                    Assert.AreEqual(src.GetTriangles(1), clothTris);
                    var uv2 = new List<Vector4>();
                    dst.GetUVs(2, uv2);
                    Assert.AreEqual(42f, uv2[clothTris[0]].x, 1e-4f);
                    Assert.AreEqual(src.vertices[clothTris[0]], dst.vertices[clothTris[0]]);

                    // Blend shape carried over cleanly.
                    Assert.AreEqual(1, dst.blendShapeCount);
                    var dv = new Vector3[dst.vertexCount];
                    dst.GetBlendShapeFrameVertices(0, 0, dv, null, null);
                    Assert.Greater(dv[dst.vertexCount - 1].magnitude, 0.05f);
                }
                finally { UnityEngine.Object.DestroyImmediate(dst); }
            }
            finally { UnityEngine.Object.DestroyImmediate(src); }
        }

        [Test]
        public void LoopSubdividerPartialHandSelectionHasZeroTJunctionsAndSkipsNonHumanoid()
        {
            var src = new Mesh();
            try
            {
                src.vertices = new[]
                {
                    new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(2, 0, 0),
                    new Vector3(0, 1, 0), new Vector3(1, 1, 0), new Vector3(2, 1, 0),
                };
                src.normals = new[]
                {
                    Vector3.back, Vector3.back, Vector3.back,
                    Vector3.back, Vector3.back, Vector3.back,
                };
                src.triangles = new[] { 0, 3, 1, 1, 3, 4, 1, 4, 2, 2, 4, 5 };
                src.boneWeights = new[]
                {
                    new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                };

                // Empty hand bones (non-humanoid/prop): must NOT subdivide.
                var snapEmpty = LoopSubdivider.CaptureSnapshot(src, null, new HashSet<int>());
                var emptyRes = LoopSubdivider.SubdivideHandsData(snapEmpty);
                Assert.IsFalse(emptyRes.Modified);

                // Hand bone 1 selected: green refinement stitches shared edge (1,4) with zero T-junctions.
                var dst = LoopSubdivider.Subdivide(src, null, new HashSet<int> { 1 }, out _);
                try
                {
                    var verts = dst.vertices;
                    var idx = dst.triangles;
                    int midCount = 0;
                    for (int i = 0; i < verts.Length; i++)
                    {
                        if (Vector3.Distance(verts[i], new Vector3(1f, 0.5f, 0f)) < 0.05f)
                        {
                            int refs = 0;
                            for (int k = 0; k < idx.Length; k++) if (idx[k] == i) refs++;
                            Assert.GreaterOrEqual(refs, 3);
                            midCount++;
                        }
                    }
                    Assert.AreEqual(1, midCount);
                }
                finally { UnityEngine.Object.DestroyImmediate(dst); }
            }
            finally { UnityEngine.Object.DestroyImmediate(src); }
        }

        [Test]
        public void BlendBoneWeightsSanitizesNaNAndRenormalizesTopFour()
        {
            var a = new BoneWeight { boneIndex0 = 1, weight0 = 0.6f, boneIndex1 = 2, weight1 = 0.3f, boneIndex2 = 3, weight2 = 0.1f };
            var b = new BoneWeight { boneIndex0 = 2, weight0 = 0.5f, boneIndex1 = 4, weight1 = 0.3f, boneIndex2 = 5, weight2 = 0.2f };
            var m = LoopSubdivider.BlendBoneWeights(a, b);
            Assert.AreEqual(1f, m.weight0 + m.weight1 + m.weight2 + m.weight3, 1e-5f);
            Assert.AreEqual(2, m.boneIndex0);
            Assert.AreEqual(1, m.boneIndex1);

            var bad = new BoneWeight { boneIndex0 = 0, weight0 = float.NaN, boneIndex1 = 1, weight1 = float.PositiveInfinity };
            var clean = LoopSubdivider.BlendBoneWeights(bad, bad);
            Assert.IsFalse(float.IsNaN(clean.weight0));
            Assert.AreEqual(1f, clean.weight0 + clean.weight1 + clean.weight2 + clean.weight3, 1e-5f);

            // Out-of-range and negative bone indices are dropped/clamped to [0, boneCount - 1].
            var oobA = new BoneWeight { boneIndex0 = -3, weight0 = 0.5f, boneIndex1 = 99, weight1 = 0.3f, boneIndex2 = 2, weight2 = 0.2f };
            var oobB = new BoneWeight { boneIndex0 = 12, weight0 = 1f };
            var san = LoopSubdivider.SanitizeBoneWeight(oobA, boneCount: 4);
            Assert.AreEqual(2, san.boneIndex2);
            Assert.AreEqual(1f, san.weight2, 1e-5f);
            Assert.AreEqual(0, san.boneIndex0);
            Assert.AreEqual(0, san.boneIndex1);
            var blendedOob = LoopSubdivider.BlendBoneWeights(oobA, oobB, boneCount: 4);
            Assert.AreEqual(2, blendedOob.boneIndex0);
            Assert.AreEqual(1f, blendedOob.weight0, 1e-5f);
            var allInvalid = LoopSubdivider.BlendBoneWeights(oobB, oobB, boneCount: 4);
            Assert.AreEqual(0, allInvalid.boneIndex0);
            Assert.AreEqual(1f, allInvalid.weight0, 1e-5f);
        }

        [Test]
        public void LoopSubdividerHonorsCancellationAndPoolKeyAvoidsCollisions()
        {
            var src = BuildHandAndClothMesh();
            try
            {
                var snap = LoopSubdivider.CaptureSnapshot(src, new[] { false, true }, new HashSet<int> { 1 });
                using var cts = new CancellationTokenSource();
                cts.Cancel();
                Assert.Throws<OperationCanceledException>(() => LoopSubdivider.SubdivideHandsData(snap, cts.Token));
            }
            finally { UnityEngine.Object.DestroyImmediate(src); }

            string swapped = ModelDetailSettings.PoolKey("c001", "c101");
            string native = ModelDetailSettings.PoolKey("c101", "c101");
            Assert.AreNotEqual(swapped, native);
            Assert.IsTrue(ReferenceEquals(swapped, ModelDetailSettings.PoolKey("c001", "c101")),
                "Known party swap keys must return cached reference without per-frame allocations.");
        }

        [Test]
        public void LoopSubdividerWeldsUvSeamsAcrossHandTriangles()
        {
            // Two hand triangles sharing a UV seam along x=0 (duplicated vertices 1/4 and 2/5 with different UVs).
            var src = new Mesh();
            try
            {
                src.vertices = new[]
                {
                    new Vector3(-1, 0, 0), new Vector3(0, 0, 0), new Vector3(0, 1, 0),
                    new Vector3(1, 0, 0),  new Vector3(0, 0, 0), new Vector3(0, 1, 0),
                };
                src.normals = new[]
                {
                    Vector3.back, Vector3.back, Vector3.back,
                    new Vector3(0.707f, 0, -0.707f), new Vector3(0.707f, 0, -0.707f), new Vector3(0.707f, 0, -0.707f),
                };
                src.SetUVs(0, new List<Vector4>
                {
                    new(0, 0, 0, 0), new(0.4f, 0, 0, 0), new(0.4f, 1, 0, 0),
                    new(1, 0, 0, 0), new(0.6f, 0, 0, 0), new(0.6f, 1, 0, 0),
                });
                src.boneWeights = new[]
                {
                    new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                };
                src.triangles = new[] { 0, 2, 1, 4, 5, 3 };
                var dst = LoopSubdivider.Subdivide(src, null, new HashSet<int> { 1 }, out _);
                try
                {
                    var v = dst.vertices;
                    var n = dst.normals;
                    // Seam vertices (1,4) and (2,5) stay welded at identical positions and smooth normals.
                    Assert.Less(Vector3.Distance(v[1], v[4]), 1e-4f);
                    Assert.Less(Vector3.Distance(v[2], v[5]), 1e-4f);
                    Assert.Greater(Vector3.Dot(n[1], n[4]), 0.999f);
                    Assert.Greater(Vector3.Dot(n[2], n[5]), 0.999f);
                }
                finally { UnityEngine.Object.DestroyImmediate(dst); }
            }
            finally { UnityEngine.Object.DestroyImmediate(src); }
        }

        [Test]
        public void HighDetailClothDrapePivotsHorizontalStripDownwardAndSkipsVerticalMultiBoneAndArmSleeves()
        {
            var mesh = new Mesh();
            try
            {
                // Submesh 0: narrow horizontal strip along -Z on central bone 0 (x=0) -> DRAPED.
                // Submesh 1: vertical hanging cloth strip on bone 0 -> SKIPPED.
                // Submesh 2: multi-bone horizontal chain (50/50 bone 0 & bone 1, like Lulu braids / Rikku scarf) -> SKIPPED.
                // Submesh 3: arm-sleeve horizontal strip on lateral bone 2 (|x|=4.0 >= 2.5, like Yuna sleeves) -> SKIPPED.
                mesh.vertices = new[]
                {
                    // s0 (0..2)
                    new Vector3(0.5f, -11.5f, -1.0f), new Vector3(0.6f, -11.5f, -1.0f), new Vector3(0.55f, -11.5f, -5.0f),
                    // s1 (3..5)
                    new Vector3(-1.0f, -6.0f, 0.5f), new Vector3(1.0f, -6.0f, 0.5f), new Vector3(0.0f, -2.0f, 0.5f),
                    // s2 (6..8)
                    new Vector3(0.2f, -12.8f, 1.0f), new Vector3(0.4f, -12.8f, 1.0f), new Vector3(0.3f, -12.8f, 8.0f),
                    // s3 (9..11)
                    new Vector3(4.0f, -11.5f, 0.5f), new Vector3(4.2f, -11.5f, 0.5f), new Vector3(4.1f, -11.5f, 5.0f),
                };
                mesh.normals = new[]
                {
                    Vector3.up, Vector3.up, Vector3.up,
                    Vector3.forward, Vector3.forward, Vector3.forward,
                    Vector3.up, Vector3.up, Vector3.up,
                    Vector3.up, Vector3.up, Vector3.up,
                };
                mesh.boneWeights = new[]
                {
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 0.5f, boneIndex1 = 1, weight1 = 0.5f },
                    new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 2, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 2, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 2, weight0 = 1f },
                };
                mesh.bindposes = new[]
                {
                    Matrix4x4.TRS(new Vector3(0f, -11.5f, 0f), Quaternion.identity, Vector3.one).inverse,
                    Matrix4x4.TRS(new Vector3(0f, -12.8f, 4f), Quaternion.identity, Vector3.one).inverse,
                    Matrix4x4.TRS(new Vector3(4.0f, -11.5f, 0f), Quaternion.identity, Vector3.one).inverse,
                };
                mesh.subMeshCount = 4;
                mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
                mesh.SetTriangles(new[] { 3, 4, 5 }, 1);
                mesh.SetTriangles(new[] { 6, 7, 8 }, 2);
                mesh.SetTriangles(new[] { 9, 10, 11 }, 3);

                var draped = HighDetailClothDrape.DrapeHorizontalClothStrips(mesh, new[] { true, true, true, true }, out int count);
                try
                {
                    Assert.AreEqual(1, count, "Only the single-bone central horizontal strip should be draped.");
                    var dv = draped.vertices;
                    Assert.Greater(dv[2].y, -8.0f, "Draped strip tip must drop toward +Y (gravity).");
                    Assert.Greater(dv[2].z, -2.5f, "Draped strip tip must no longer poke far forward in -Z.");
                    Assert.AreEqual(mesh.vertices[3], dv[3], "Vertical cloth must stay untouched.");
                    Assert.AreEqual(mesh.vertices[8], dv[8], "Multi-bone cloth chain must stay untouched.");
                    Assert.AreEqual(mesh.vertices[11], dv[11], "Lateral arm-sleeve cloth must stay untouched.");
                }
                finally { if (!ReferenceEquals(draped, mesh)) UnityEngine.Object.DestroyImmediate(draped); }
            }
            finally { UnityEngine.Object.DestroyImmediate(mesh); }
        }

        [Test]
        public void ProceduralBlinkCurveCoverageFramerateIndependenceAndPause()
        {
            Assert.AreEqual(0f, ProceduralBlink.EvaluateWeight(0.0), 1e-5f);
            Assert.AreEqual(1f, ProceduralBlink.EvaluateWeight(0.075), 1e-5f);
            Assert.AreEqual(0f, ProceduralBlink.EvaluateWeight(0.25), 1e-5f);
            Assert.IsTrue(ProceduralBlink.Supported("c101"));
            Assert.IsTrue(ProceduralBlink.Supported("c102"));
            Assert.IsTrue(ProceduralBlink.Supported("c103"));
            Assert.IsTrue(ProceduralBlink.Supported("c104"));
            Assert.IsTrue(ProceduralBlink.Supported("c105"));
            Assert.IsTrue(ProceduralBlink.Supported("c106"));
            Assert.IsTrue(ProceduralBlink.Supported("c108"));
            Assert.IsTrue(ProceduralBlink.Supported("c107")); // lane B462: Rikku's HD lids (the c007 eye frames cannot drive them)

            // Verify real-time speed across 30, 60, and 144 fps, rest restoration, and pause freeze.
            var root = new GameObject("c106_test");
            var lid = new GameObject("SkeletonNode_232");
            lid.transform.SetParent(root.transform, false);
            try
            {
                // lane B166: the lids come from the shown model's rig map (Lulu's Eyelid.R chain, element 232)
                Assert.IsNull(ProceduralBlink.TryCreate("c106", root.transform, 1, null), "no map: no blink");
                var blink = ProceduralBlink.TryCreate("c106", root.transform, 1, RigMapTests.EyelidMap("c106", 231, 232));
                Assert.IsNotNull(blink);
                Assert.AreEqual(1, blink!.LidCount, "Lulu blinks with her visible eye's lid only");
                int[] fpsModes = { 30, 60, 144 };
                uint upd = 10;
                foreach (int fps in fpsModes)
                {
                    float dt = 1f / fps;
                    blink!.SetPhaseForTest(0.0);
                    double simAccum = 0.0;
                    int peakSteps = Mathf.RoundToInt(0.075f * fps);
                    for (int f = 0; f < peakSteps; f++)
                    {
                        simAccum += dt;
                        if (simAccum >= 1.0 / 30.0) { simAccum -= 1.0 / 30.0; upd++; }
                        blink.Tick(upd, dt);
                    }
                    Assert.Greater(Quaternion.Angle(Quaternion.identity, lid.transform.localRotation), 28f,
                        $"Blink must reach peak closure at {fps} fps.");

                    int openSteps = Mathf.RoundToInt(0.15f * fps);
                    for (int f = 0; f < openSteps; f++)
                    {
                        simAccum += dt;
                        if (simAccum >= 1.0 / 30.0) { simAccum -= 1.0 / 30.0; upd++; }
                        blink.Tick(upd, dt);
                    }
                    Assert.Less(Quaternion.Angle(Quaternion.identity, lid.transform.localRotation), 0.1f,
                        $"Blink must restore rest pose after opening at {fps} fps.");
                }

                // Immediate pause freeze when World.Paused is true (zero drift from frame 0).
                blink!.SetPhaseForTest(0.05);
                blink.Tick(++upd, 0.016f, paused: false);
                Quaternion atPause = lid.transform.localRotation;
                for (int f = 0; f < 30; f++) blink.Tick(upd, 0.016f, paused: true);
                Assert.Less(Quaternion.Angle(atPause, lid.transform.localRotation), 0.01f);

                // Fallback idle freeze when gameUpdate stops advancing without World.Paused.
                blink.SetPhaseForTest(0.0);
                blink.Tick(upd, 0.05f);
                for (int f = 0; f < 20; f++) blink.Tick(upd, 0.02f);
                Quaternion frozenRot = lid.transform.localRotation;
                for (int f = 0; f < 20; f++) blink.Tick(upd, 0.02f);
                Assert.Less(Quaternion.Angle(frozenRot, lid.transform.localRotation), 0.01f);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [Test]
        public void ModelRetargetBuildRigMapProducesCanonicalBonesAndSockets()
        {
            // Lane B176: ModelRetarget.BuildRigMap turns a SkeletonRetargetMap + c00x RigMap into a validated canonical
            // RigMap for the c10x model, keeping the faceRoot jaw (not any legacy dummy jaw) and mapping sockets.
            var lowBones = new List<(string Name, int Elem)>();
            var match = new SkeletonRetargetMap("c008", "c108") { HighBoneCount = 60 };
            for (int i = 0; i < CanonicalRig.PersonRequired.Length; i++)
            {
                string name = CanonicalRig.PersonRequired[i];
                int lo = i + 1;
                int hi = i + 10;
                lowBones.Add((name, lo));
                match.HighToLowElement[hi] = lo;
                match.MatchKinds[hi] = "exact";
                match.HighBindPoses[hi] = (new Vector3(0f, -i, 0f), Quaternion.identity, true);
                if (name == CanonicalRig.Head) { match.HeadLowElement = lo; match.HeadHighElement = hi; }
            }
            // Low jaw = 25, high real faceRoot jaw = 45 (legacy dummy jaw already released).
            lowBones.Add((CanonicalRig.Jaw, 25));
            match.HighToLowElement[45] = 25;
            match.MatchKinds[45] = "jaw";
            match.JawLowElement = 25;
            match.JawHighElement = 45;
            match.HighBindPoses[45] = (new Vector3(0f, -18f, -0.4f), Quaternion.Euler(0f, 180f, 0f), true);

            var gameJson = RigMapTests.PersonJson("c008", 40, lowBones,
                new (string, int, Vector3)[]
                {
                    (CanonicalRig.SocketHead, match.HeadLowElement, new Vector3(0f, -0.1f, 0f)),
                    (CanonicalRig.SocketJaw, 25, Vector3.zero),
                    (CanonicalRig.SocketHips, 1, Vector3.zero),
                },
                new (string, int[])[] { (CanonicalRig.Tail, new[] { 1, 2 }) });
            var gameMap = RigMap.Parse(gameJson, out string gErr);
            Assert.IsNotNull(gameMap, gErr);

            var shownMap = ModelRetarget.BuildRigMap(match, gameMap!, null, out string err);
            Assert.IsNotNull(shownMap, err);
            Assert.AreEqual("c108", shownMap!.Model);
            Assert.AreEqual(RigKind.Person, shownMap.Kind);
            Assert.AreEqual("model-retarget", shownMap.Source);
            Assert.IsTrue(shownMap.TryBone(CanonicalRig.Head, out var head) && head.Element == match.HeadHighElement);
            Assert.IsTrue(shownMap.TryBone(CanonicalRig.Jaw, out var jaw) && jaw.Element == 45);
            Assert.IsTrue(shownMap.TrySocket(CanonicalRig.SocketJaw, out var jawSock) && jawSock.Element == 45);
            Assert.IsTrue(shownMap.TrySocket(CanonicalRig.SocketHead, out var headSock) && headSock.Element == match.HeadHighElement);
            Assert.AreEqual(2, shownMap.ChainElements(CanonicalRig.Tail).Length);
        }

        [Test]
        public void MatchedRetargetRigPosesJawFingersEyesAndSmoothlyBlendsThroughRetargetJob()
        {
            // Lane B176: end-to-end verification of RetargetRig.BuildFromMatch + PoseBatch (DecodeRetargetElementsJob +
            // RetargetJob + ApplyBonesJob) on a synthetic c008/c104-like pair with:
            // - 10.55 deg tilted head bind pose (Seymour c008->c108),
            // - faceRoot + opposite-axis real jaw + released legacy dummy jaw,
            // - Kimahri-style rolled eyeball yaw bone repaired via RestRotationOverrides,
            // - drawn-moment blending across alpha steps with 0 repeats/backs/jumps.
            Quaternion headTilt = Quaternion.Euler(0f, 0f, 10.55f);
            Quaternion pitchRot = Quaternion.Euler(0f, 90f, 0f);
            Quaternion neutralYaw = Quaternion.Inverse(pitchRot);
            Quaternion rolledYaw = Quaternion.Euler(129f, -90f, 0f);

            var low = new Dictionary<int, ModelRetarget.GltfBone>();
            AddBone(low, 0, -1, Vector3.zero, Quaternion.identity, skinned: false);
            AddBone(low, 1, 0, new Vector3(0f, -17.46f, -0.10f), Quaternion.identity, skinned: true); // Head
            AddBone(low, 2, 1, new Vector3(0f, -17.66f, -0.20f), Quaternion.Euler(0f, 0f, -12f), skinned: true); // Jaw

            var high = new Dictionary<int, ModelRetarget.GltfBone>();
            AddBone(high, 0, -1, Vector3.zero, Quaternion.identity, skinned: false);
            AddBone(high, 1, 0, new Vector3(0.06f, -17.46f, -0.10f), headTilt, skinned: true,
                localOverride: (new Vector3(0f, -17.46f, -0.10f), headTilt)); // Head (Pass 2 chain match, tilted 10.55 deg)
            AddBone(high, 2, 1, new Vector3(0.06f, -17.66f, -0.20f), headTilt * Quaternion.Euler(0f, 0f, -12f), skinned: false); // legacy dummy jaw
            AddBone(high, 3, 1, new Vector3(0.06f, -18.23f, -0.34f), headTilt * Quaternion.Euler(0f, 90f, 0f), skinned: true); // faceRoot
            AddBone(high, 4, 3, new Vector3(0.06f, -17.90f, -0.44f), headTilt * Quaternion.Euler(0f, 180f, 0f), skinned: true); // real Jaw
            AddBone(high, 5, 4, new Vector3(0.06f, -17.80f, -0.30f), headTilt, skinned: true); // lip1
            AddBone(high, 6, 4, new Vector3(0.20f, -17.85f, -0.35f), headTilt, skinned: true); // lip2
            // Rolled eyeball gimbal (7 -> 8 -> 9) under faceRoot (3)
            AddBone(high, 7, 3, new Vector3(0.4f, -18.5f, -0.1f), rolledYaw, skinned: true, localOverride: (new Vector3(0.4f, -0.27f, 0.24f), rolledYaw));
            AddBone(high, 8, 7, new Vector3(0.4f, -18.5f, -0.1f), pitchRot, skinned: true, localOverride: (Vector3.zero, pitchRot));
            AddBone(high, 9, 8, new Vector3(0.4f, -18.5f, -0.1f), Quaternion.identity, skinned: true, localOverride: (Vector3.zero, Quaternion.identity));
            int nextElem = 10;
            for (int i = 0; i < 24; i++)
                AddBone(high, nextElem++, 3, new Vector3((i % 5 - 2) * 0.1f, -18.3f - (i / 5) * 0.1f, -0.3f), headTilt, skinned: true);

            var match = ModelRetarget.BuildFromBones("c008", low, "c108", high, retargetFingers: false, retargetJaw: true);
            Assert.AreEqual(4, match.JawHighElement);
            Assert.AreEqual(2, match.JawLowElement);
            Assert.AreEqual(1, match.EyeballRestFixes);
            Assert.IsFalse(match.HighToLowElement.ContainsKey(2), "legacy dummy jaw released");

            // Build a matching Unity hierarchy (glTFast mirrors X on import).
            var actorRoot = new GameObject("c108_actor");
            var instRoot = new GameObject("c108_inst");
            instRoot.transform.SetParent(actorRoot.transform, false);
            instRoot.transform.localRotation = Quaternion.Euler(0f, 0f, 180f);
            var batch = new PoseBatch();
            try
            {
                var nodes = new Dictionary<int, Transform>();
                var ordered = new List<int>(high.Keys);
                ordered.Sort();
                foreach (int e in ordered)
                {
                    var b = high[e];
                    var go = new GameObject("SkeletonNode_" + e);
                    go.transform.SetParent(b.ParentElement >= 0 ? nodes[b.ParentElement] : instRoot.transform, false);
                    go.transform.localPosition = new Vector3(-b.LocalTranslation.x, b.LocalTranslation.y, b.LocalTranslation.z);
                    go.transform.localRotation = ModelRetarget.MirrorX(b.LocalRotation);
                    go.transform.localScale = Vector3.one;
                    nodes[e] = go.transform;
                }
                var smrGo = new GameObject("Mesh");
                smrGo.transform.SetParent(instRoot.transform, false);
                var smr = smrGo.AddComponent<SkinnedMeshRenderer>();
                var boneArr = new Transform[ordered.Count];
                for (int i = 0; i < ordered.Count; i++) boneArr[i] = nodes[ordered[i]];
                smr.bones = boneArr;

                var inst = new ClassicLibrary.Instance(instRoot);
                inst.Parts.Add(new ClassicLibrary.Part(smr, new Mesh(), default, 0, 0));

                var driver = new StateView3D.BoneDriver(inst, match);
                var rig = RetargetRig.BuildFromMatch(driver.Descs, driver.RawElements, match, null, instRoot.transform.localRotation);
                driver.Retarget = new RetargetState(rig);
                driver.RetargetAlways = true;

                // Helper: pack a glTF game-space global matrix into FFX row-major float[16] for Actor.Bones.
                static float[] RowMajorGltf(Matrix4x4 m) => new[]
                {
                    m.m00, m.m10, m.m20, 0f,
                    m.m01, m.m11, m.m21, 0f,
                    m.m02, m.m12, m.m22, 0f,
                    m.m03, m.m13, m.m23, 1f,
                };
                Actor MakeActor(float headYawDeg, float jawOpenDeg)
                {
                    var a = new Actor { Slot = 1, Id = 1, Model = "c008", Drawn = true, Alpha = 1f, Motion = 10u, MotionHokan = 4 };
                    a.World = RowMajorGltf(Matrix4x4.identity);
                    Matrix4x4 headRot = Matrix4x4.Rotate(Quaternion.Euler(0f, headYawDeg, 0f));
                    Matrix4x4 lowHeadW = headRot * low[1].World;
                    Matrix4x4 lowJawLocal = low[1].World.inverse * low[2].World;
                    Matrix4x4 lowJawW = lowHeadW * lowJawLocal * Matrix4x4.Rotate(Quaternion.Euler(jawOpenDeg, 0f, 0f));
                    a.Bones.Add(new Bone { Matrix = RowMajorGltf(Matrix4x4.identity) }); // 0 (identity = unposed)
                    a.Bones.Add(new Bone { Matrix = RowMajorGltf(lowHeadW) });           // 1 (Head)
                    a.Bones.Add(new Bone { Matrix = RowMajorGltf(lowJawW) });            // 2 (Jaw)
                    return a;
                }

                Vector3 jawRestLocalPos = nodes[4].localPosition;
                Quaternion dummyRestRot = nodes[2].localRotation;

                // Frame 1: rest pose (headYaw=0, jawOpen=0)
                var a0 = MakeActor(0f, 0f);
                batch.BeginFrame();
                batch.Enqueue(driver, a0, null, 1, 1f, null, retarget: true);
                batch.Execute();

                Assert.Less(Quaternion.Angle(match.HighJawRestLocal, nodes[4].localRotation), 0.05f,
                    "Jaw rest local rotation via RetargetJob must match HighJawRestLocal despite 10.55 deg head tilt.");
                Assert.Less(Vector3.Distance(jawRestLocalPos, nodes[4].localPosition), 1e-4f,
                    "Jaw stays anchored at its anatomical rest position under faceRoot.");
                Assert.Less(Quaternion.Angle(ModelRetarget.MirrorX(neutralYaw), nodes[7].localRotation), 0.05f,
                    "Kimahri-style rolled eyeball yaw bone keeps its repaired neutral rest rotation.");
                Assert.Less(Quaternion.Angle(dummyRestRot, nodes[2].localRotation), 0.01f,
                    "Released legacy dummy jaw stays at rest.");

                // Frame 2..6: head turns 30 deg + jaw opens 8 deg, sampled smoothly at 5 drawn moments (144 fps)
                var a1 = MakeActor(30f, 8f);
                var smooth = new RetargetSmoothness();
                smooth.Record(1, "c008", driver, a0, 1, 1, false, 0);
                int fIdx = 1;
                float prevJawDeg = 0f;
                foreach (float alpha in new[] { 0.2f, 0.4f, 0.6f, 0.8f, 1.0f })
                {
                    batch.BeginFrame();
                    batch.Enqueue(driver, a1, a0, 2, alpha, null, retarget: true);
                    batch.Execute();
                    smooth.Record(1, "c008", driver, a1, 2, 2, false, fIdx++);
                    float curJawDeg = Quaternion.Angle(match.HighJawRestLocal, nodes[4].localRotation);
                    Assert.Greater(curJawDeg, prevJawDeg, $"alpha={alpha}: jaw opens monotonically");
                    prevJawDeg = curJawDeg;
                }
                Assert.That(prevJawDeg, Is.EqualTo(8f).Within(0.15f), "At alpha=1.0 jaw opens to exact low jaw angle (8 deg).");
                Assert.Less(Vector3.Distance(jawRestLocalPos, nodes[4].localPosition), 1e-4f, "Jaw hinge never drifts while speaking.");
                Assert.AreEqual(0, smooth.RepeatFrames);
                Assert.AreEqual(0, smooth.BackwardSteps);
                Assert.AreEqual(0, smooth.JumpFrames);
            }
            finally
            {
                batch.Dispose();
                UnityEngine.Object.DestroyImmediate(actorRoot);
            }
        }

        [Test]
        public void UnmappedHelperFollowsNearestMappedBoneUnlessClothDriven()
        {
            // Lane B176 (requirement 5): a detached unmapped helper bone (no mapped ancestor, no mapped descendant)
            // follows its nearest mapped bone rigidly through RetargetJob, unless cloth drives it.
            var actorRoot = new GameObject("helper_actor");
            var instRoot = new GameObject("helper_inst");
            instRoot.transform.SetParent(actorRoot.transform, false);
            instRoot.transform.localRotation = Quaternion.Euler(0f, 0f, 180f);
            var batch = new PoseBatch();
            try
            {
                var rootBone = new GameObject("SkeletonNode_0").transform;
                rootBone.SetParent(instRoot.transform, false);
                var hips = new GameObject("SkeletonNode_1").transform;
                hips.SetParent(rootBone, false);
                hips.localPosition = new Vector3(0f, -10f, 0f);
                var head = new GameObject("SkeletonNode_2").transform;
                head.SetParent(hips, false);
                head.localPosition = new Vector3(0f, -6f, 0f);
                // Detached helper near head (parent is unmapped rootBone, NOT head)
                var freeHelper = new GameObject("SkeletonNode_10").transform;
                freeHelper.SetParent(rootBone, false);
                freeHelper.localPosition = new Vector3(0.5f, -16.2f, 0.2f);
                // Detached cloth helper near hips (excluded via clothElements)
                var clothHelper = new GameObject("SkeletonNode_20").transform;
                clothHelper.SetParent(rootBone, false);
                clothHelper.localPosition = new Vector3(-0.3f, -10.2f, 0.1f);

                var smrGo = new GameObject("Mesh");
                smrGo.transform.SetParent(instRoot.transform, false);
                var smr = smrGo.AddComponent<SkinnedMeshRenderer>();
                smr.bones = new[] { rootBone, hips, head, freeHelper, clothHelper };
                var inst = new ClassicLibrary.Instance(instRoot);
                inst.Parts.Add(new ClassicLibrary.Part(smr, new Mesh(), default, 0, 0));

                var match = new SkeletonRetargetMap("c001", "c101");
                match.HighToLowElement[1] = 1; // hips
                match.HighToLowElement[2] = 2; // head

                var driver = new StateView3D.BoneDriver(inst, match);
                var clothElems = new HashSet<int> { 20 };
                var rig = RetargetRig.BuildFromMatch(driver.Descs, driver.RawElements, match, null, instRoot.transform.localRotation, clothElems);
                Assert.AreEqual(1, rig.HelperFollowers, "Only the non-cloth detached helper is bound to a follower.");
                Assert.IsTrue(rig.HasFollowers);

                int headIdx = Array.IndexOf(driver.RawElements, 2);
                int freeIdx = Array.IndexOf(driver.RawElements, 10);
                int clothIdx = Array.IndexOf(driver.RawElements, 20);
                Assert.AreEqual(headIdx, rig.Bones[freeIdx].FollowBone, "Detached helper near head follows head.");
                Assert.AreEqual(-1, rig.Bones[clothIdx].FollowBone, "Cloth-driven helper stays untouched.");

                driver.Retarget = new RetargetState(rig);
                Vector3 restDeltaInHead = head.InverseTransformPoint(freeHelper.position);
                Vector3 clothRestPos = clothHelper.position;

                // Pose head moved + rotated 45 deg around Y
                static float[] RowMajor(Matrix4x4 m) => new[]
                {
                    m.m00, m.m10, m.m20, 0f,
                    m.m01, m.m11, m.m21, 0f,
                    m.m02, m.m12, m.m22, 0f,
                    m.m03, m.m13, m.m23, 1f,
                };
                var a = new Actor { Slot = 1, Id = 1, Model = "c001", Drawn = true, Alpha = 1f };
                a.World = RowMajor(Matrix4x4.identity);
                a.Bones.Add(new Bone { Matrix = RowMajor(Matrix4x4.identity) });
                a.Bones.Add(new Bone { Matrix = RowMajor(Matrix4x4.TRS(new Vector3(1f, -10f, 2f), Quaternion.identity, Vector3.one)) });
                a.Bones.Add(new Bone { Matrix = RowMajor(Matrix4x4.TRS(new Vector3(1f, -16f, 2f), Quaternion.Euler(0f, 45f, 0f), Vector3.one)) });

                batch.BeginFrame();
                batch.Enqueue(driver, a, null, 1, 1f, null, retarget: true);
                batch.Execute();

                Vector3 liveDeltaInHead = head.InverseTransformPoint(freeHelper.position);
                Assert.Less(Vector3.Distance(restDeltaInHead, liveDeltaInHead), 1e-3f,
                    "Detached unmapped helper rides rigidly with its nearest mapped bone (Head).");
                Assert.Less(Vector3.Distance(clothRestPos, clothHelper.position), 1e-3f,
                    "Cloth-driven helper is not overridden by nearest-bone following.");
            }
            finally
            {
                batch.Dispose();
                UnityEngine.Object.DestroyImmediate(actorRoot);
            }
        }

        private static Mesh BuildHandAndClothMesh()
        {
            var m = new Mesh();
            m.vertices = new[]
            {
                new Vector3(0, 0, 0), new Vector3(0.4f, 0, 0), new Vector3(0.2f, 0.4f, 0), new Vector3(0.2f, 0.15f, 0.4f),
                new Vector3(3f, 0, 0), new Vector3(3.5f, 0, 0), new Vector3(3.2f, 0.5f, 0),
            };
            m.normals = new[]
            {
                Vector3.down, Vector3.down, Vector3.up, Vector3.forward,
                Vector3.forward, Vector3.forward, Vector3.forward,
            };
            m.SetUVs(0, new List<Vector4>
            {
                new(0, 0, 0, 0), new(1, 0, 0, 0), new(0.5f, 1, 0, 0), new(0.5f, 0.5f, 0, 0),
                new(0, 0, 0, 0), new(1, 0, 0, 0), new(0.5f, 1, 0, 0),
            });
            m.SetUVs(2, new List<Vector4>
            {
                Vector4.zero, Vector4.zero, Vector4.zero, Vector4.zero,
                new(42f, 0, 0, 0), new(43f, 0, 0, 0), new(44f, 0, 0, 0),
            });
            m.boneWeights = new[]
            {
                new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                new BoneWeight { boneIndex0 = 1, weight0 = 0.6f, boneIndex1 = 0, weight1 = 0.4f },
                new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                new BoneWeight { boneIndex0 = 1, weight0 = 0.75f, boneIndex1 = 0, weight1 = 0.25f },
                new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                new BoneWeight { boneIndex0 = 0, weight0 = 1f },
            };
            m.bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity };
            m.subMeshCount = 2;
            m.SetTriangles(new[] { 0, 2, 1, 0, 1, 3, 1, 2, 3, 2, 0, 3 }, 0);
            m.SetTriangles(new[] { 4, 5, 6 }, 1);
            var dv = new Vector3[7];
            for (int i = 0; i < 4; i++) dv[i] = new Vector3(0, 0.2f, 0);
            m.AddBlendShapeFrame("Morph0", 1f, dv, null, null);
            return m;
        }

        [Test]
        public void X2OutfitsResolveInBothLooksAndFallBackForSpecialOutfitsOrMissingArchive()
        {
            string yunaX2 = ModelDetailSettings.OutfitX2YunaGunner;
            string rikkuX2 = ModelDetailSettings.OutfitX2RikkuThief;

            // Default (FFX) leaves Yuna and Rikku untouched.
            Assert.AreEqual("c002", ModelDetailSettings.ResolveModel("c002", false, false, false, "", "", true));
            Assert.AreEqual("c007", ModelDetailSettings.ResolveModel("c007", false, false, false, "", "", true));

            // FFX-2 enabled in Remastered field (High-detail Off -> standard, High-detail On -> HD).
            Assert.AreEqual("x2_c001", ModelDetailSettings.ResolveModel("c002", false, false, false, yunaX2, "", true));
            Assert.AreEqual("x2_c201", ModelDetailSettings.ResolveModel("c002", true, false, false, yunaX2, "", true));
            Assert.AreEqual("x2_c026", ModelDetailSettings.ResolveModel("c007", false, false, false, "", rikkuX2, true));
            Assert.AreEqual("x2_c202", ModelDetailSettings.ResolveModel("c007", true, false, false, "", rikkuX2, true));

            // FFX-2 in Classic keeps the standard models (field and battle); lane B482: Remastered battle shows the HD ones.
            Assert.AreEqual("x2_c001", ModelDetailSettings.ResolveModel("c002", true, true, false, yunaX2, "", true));
            Assert.AreEqual("x2_c001", ModelDetailSettings.ResolveModel("c002", false, true, true, yunaX2, "", true));
            Assert.AreEqual("x2_c201", ModelDetailSettings.ResolveModel("c002", true, false, true, yunaX2, "", true));
            Assert.AreEqual("x2_c201", ModelDetailSettings.ResolveModel("c002", false, false, true, yunaX2, "", true));
            Assert.AreEqual("x2_c026", ModelDetailSettings.ResolveModel("c007", true, true, false, "", rikkuX2, true));
            Assert.AreEqual("x2_c026", ModelDetailSettings.ResolveModel("c007", false, true, true, "", rikkuX2, true));
            Assert.AreEqual("x2_c202", ModelDetailSettings.ResolveModel("c007", true, false, true, "", rikkuX2, true));

            // Native HD cutscene models swap to HD FFX-2 models in both looks.
            Assert.AreEqual("x2_c201", ModelDetailSettings.ResolveModel("c102", false, false, false, yunaX2, "", true));
            Assert.AreEqual("x2_c201", ModelDetailSettings.ResolveModel("c102", false, true, false, yunaX2, "", true));
            Assert.AreEqual("x2_c202", ModelDetailSettings.ResolveModel("c107", false, false, false, "", rikkuX2, true));
            Assert.AreEqual("x2_c202", ModelDetailSettings.ResolveModel("c107", false, true, false, "", rikkuX2, true));

            // Special story-specific FFX outfits MUST fall back to FFX models.
            foreach (string special in new[] { "c041", "c122", "c802", "c807", "c812", "c817" })
                Assert.AreEqual(special, ModelDetailSettings.ResolveModel(special, true, false, false, yunaX2, rikkuX2, true));

            // Missing FFX2_Data.vbf MUST fall back cleanly to FFX models and show "FFX-2 data not found".
            Assert.AreEqual("c002", ModelDetailSettings.ResolveModel("c002", false, false, false, yunaX2, rikkuX2, false));
            Assert.AreEqual("c007", ModelDetailSettings.ResolveModel("c007", false, false, false, yunaX2, rikkuX2, false));
            Assert.AreEqual("c102", ModelDetailSettings.ResolveModel("c102", true, false, false, yunaX2, rikkuX2, false));
            Assert.AreEqual("c107", ModelDetailSettings.ResolveModel("c107", true, false, false, yunaX2, rikkuX2, false));

            ModelDetailSettings.OverrideX2ForTest(yunaX2, rikkuX2, x2Available: false);
            var prefs = new UserSettings { YunaModel = yunaX2, RikkuModel = rikkuX2 };
            Assert.AreEqual(ModelDetailSettings.MissingX2DataLabel, ModelDetailSettings.YunaOutfitLabel(prefs));
            Assert.AreEqual(ModelDetailSettings.MissingX2DataLabel, ModelDetailSettings.RikkuOutfitLabel(prefs));

            ModelDetailSettings.OverrideX2ForTest(yunaX2, "", x2Available: true);
            Assert.AreEqual("FFX-2", ModelDetailSettings.YunaOutfitLabel(new UserSettings { YunaModel = yunaX2 }));
            Assert.AreEqual("FFX", ModelDetailSettings.RikkuOutfitLabel(new UserSettings { RikkuModel = "" }));

            // Pre-allocated pool keys for X2 swaps.
            Assert.AreEqual("c002>x2_c001", ModelDetailSettings.PoolKey("c002", "x2_c001"));
            Assert.AreEqual("c007>x2_c026", ModelDetailSettings.PoolKey("c007", "x2_c026"));
            Assert.AreEqual("c102>x2_c201", ModelDetailSettings.PoolKey("c102", "x2_c201"));
            Assert.AreEqual("c107>x2_c202", ModelDetailSettings.PoolKey("c107", "x2_c202"));

            // Lane B482: Rikku's claw is no longer hidden on her FFX-2 swaps; the game's own arm hide (c007 model 1,
            // MsHideArm) collapses the swap's forearm (element 11) instead. Nothing else collapses.
            Assert.AreEqual(11, ModelDetailSettings.HiddenPartElement("c007", 1UL << 1));
            Assert.AreEqual(11, ModelDetailSettings.HiddenPartElement("C007", (1UL << 1) | (1UL << 2)));
            Assert.AreEqual(-1, ModelDetailSettings.HiddenPartElement("c007", 0UL));
            Assert.AreEqual(-1, ModelDetailSettings.HiddenPartElement("c007", 1UL << 2), "goggles only");
            Assert.AreEqual(-1, ModelDetailSettings.HiddenPartElement("c002", 1UL << 1));
            Assert.AreEqual(-1, ModelDetailSettings.HiddenPartElement("c003", 1UL << 1), "Auron's sleeve keeps its own rule");
        }

        [Test]
        public void EverySwapHoldsItsWeaponOnItsSocket()
        {
            // Lane B482 census: every swap (FFX-2, wedding, HD battle) x weapon class (staff/blade on the weapon socket,
            // Rikku's claw on her forearm, element 8) is socketed, whatever swap setting is on. Before B482 the claw on
            // x2_c026/x2_c202 was hidden (B302) and the HD battle models c102/c107 were never socketed (the gate only knew
            // field HD and outfits), so the weapon stayed at the game's place, off the swap's hand.
            string[] holders = { "x2_c001", "x2_c201", "c043", "c121", "c102", "x2_c026", "x2_c202", "c107" };
            (string Name, int Bone)[] classes = { ("weapon socket", 14), ("claw on forearm", 8), ("hand", 10), ("unmapped", 50) };
            var fails = new List<string>();
            foreach (var h in holders)
                foreach (var (name, bone) in classes)
                    if (HeldGear.PlanFor(h, bone, overrideActive: false) != HeldGear.HeldPlan.Socket)
                        fails.Add(h + " x " + name);
            Assert.That(fails, Is.Empty, "swap x weapon class not socketed: " + string.Join(", ", fails));
            Assert.AreEqual(HeldGear.HeldPlan.GameDraws, HeldGear.PlanFor("x2_c026", 8, overrideActive: true), "a body override owns the prop");
            Assert.AreEqual(HeldGear.HeldPlan.GameDraws, HeldGear.PlanFor("c002", -1, overrideActive: false), "no parent bone: nothing held");
        }

        [Test]
        public void X2OutfitSettingsPersistAsOutfitIdsAndParseCliOverrides()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ffxu-b302-settings-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"FrameLimit\":60}");
                var loaded = UserSettings.Load(dir);
                Assert.AreEqual("", loaded.YunaModel);
                Assert.AreEqual("", loaded.RikkuModel);

                loaded.YunaModel = ModelDetailSettings.OutfitX2YunaGunner;
                loaded.RikkuModel = ModelDetailSettings.OutfitX2RikkuThief;
                loaded.Save(dir);

                var reloaded = UserSettings.Load(dir);
                Assert.AreEqual(ModelDetailSettings.OutfitX2YunaGunner, reloaded.YunaModel);
                Assert.AreEqual(ModelDetailSettings.OutfitX2RikkuThief, reloaded.RikkuModel);

                // Unknown outfit id clamps cleanly back to FFX default.
                reloaded.YunaModel = "unknown-dressphere";
                reloaded.Save(dir);
                Assert.AreEqual("", UserSettings.Load(dir).YunaModel);

                // CLI override parsing.
                Assert.AreEqual(ModelDetailSettings.OutfitX2YunaGunner, ModelDetailSettings.ResolveYunaOverride(null, true));
                Assert.AreEqual(ModelDetailSettings.OutfitX2RikkuThief, ModelDetailSettings.ResolveRikkuOverride(null, true));
                Assert.AreEqual("", ModelDetailSettings.ResolveYunaOverride("off", false));
                Assert.AreEqual("", ModelDetailSettings.ResolveRikkuOverride("ffx", false));
                Assert.AreEqual(ModelDetailSettings.OutfitX2YunaGunner, ModelDetailSettings.ResolveYunaOverride("x2-gunner", false));
                Assert.AreEqual(ModelDetailSettings.OutfitX2RikkuThief, ModelDetailSettings.ResolveRikkuOverride("x2-thief", false));
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void ProceduralBlinkSupportsX2HdModels()
        {
            Assert.IsTrue(ProceduralBlink.Supported("x2_c201"));
            Assert.IsTrue(ProceduralBlink.Supported("x2_c202"));
            Assert.AreEqual(2, ProceduralBlink.Eyelids("x2_c201").Length);
            Assert.AreEqual(2, ProceduralBlink.Eyelids("x2_c202").Length);
        }

        [Test]
        public void GravityDrapedClothChainHangsDownFromForwardBindPoseAndRespectsBodyCapsule()
        {
            // Synthetic torso + forward-sticking 4-bone scarf chain (like FFX-2 Rikku's bind pose).
            var root = new GameObject("x2-chain-test");
            try
            {
                var hips = new GameObject("SkeletonNode_0"); hips.transform.SetParent(root.transform, false); hips.transform.localPosition = new Vector3(0f, 8f, 0f);
                var chest = new GameObject("SkeletonNode_1"); chest.transform.SetParent(hips.transform, false); chest.transform.localPosition = new Vector3(0f, 4f, 0f);
                var s0 = new GameObject("SkeletonNode_10"); s0.transform.SetParent(chest.transform, false); s0.transform.localPosition = new Vector3(0f, 0.2f, -1.2f);
                var s1 = new GameObject("SkeletonNode_11"); s1.transform.SetParent(s0.transform, false); s1.transform.localPosition = new Vector3(0f, -1.2f, -1.2f);
                var s2 = new GameObject("SkeletonNode_12"); s2.transform.SetParent(s1.transform, false); s2.transform.localPosition = new Vector3(0f, -1.2f, -1.2f);
                var s3 = new GameObject("SkeletonNode_13"); s3.transform.SetParent(s2.transform, false); s3.transform.localPosition = new Vector3(0f, -1.2f, -1.2f);

                var meshGo = new GameObject("body"); meshGo.transform.SetParent(root.transform, false);
                var smr = meshGo.AddComponent<SkinnedMeshRenderer>();
                var bones = new[] { hips.transform, chest.transform, s0.transform, s1.transform, s2.transform, s3.transform };
                smr.bones = bones;
                var inst = new ClassicLibrary.Instance(root);
                inst.Parts.Add(new ClassicLibrary.Part(smr, new Mesh(), default, 0, 0));

                var driver = new StateView3D.BoneDriver(inst);
                var rig = RetargetRig.IdentityOf(driver.Descs, Quaternion.identity)!;
                Assert.IsNotNull(rig);
                var spec = new ClothChainSpec
                {
                    Name = "Cloth.0",
                    Bones = new[] { 2, 3, 4, 5 },
                    Mode = ClothMode.Physics,
                    DrapeWithGravity = true,
                    OutwardBias = 0.08f,
                    Gravity = 98.1f,
                    Stiffness = 5.5f,
                    Drag = 0.25f,
                    MaxAngleDeg = 75f,
                };
                var chainDriver = ClothChainDriver.Create(driver, rig, rigView: null, explicitSpecs: new[] { spec });
                Assert.IsNotNull(chainDriver);
                Assert.AreEqual(1, chainDriver!.ChainCount);

                // First tick (cut=true): must immediately drape straight down instead of sticking 45 deg forward!
                chainDriver.Tick(null, 0, 0.016f, 1f, cut: true, clothView: null, actorRoot: root.transform);
                Vector3 tipDir = (s3.transform.position - s0.transform.position).normalized;
                Assert.Greater(Vector3.Dot(tipDir, Vector3.down), 0.95f,
                    $"Gravity-draped scarf must hang downward at rest, got dir={tipDir}");

                // Move character forward abruptly: scarf must deflect smoothly behind without NaN or collapse.
                for (int f = 0; f < 10; f++)
                {
                    root.transform.position += new Vector3(0f, 0f, -0.8f);
                    chainDriver.Tick(null, 0, 0.016f, 1f, cut: false, clothView: null, actorRoot: root.transform);
                }
                Assert.Greater(chainDriver.LastMaxAngleDeg, 2f, "Moving character must swing gravity-draped chain");
                Assert.LessOrEqual(chainDriver.LastMaxAngleDeg, 76f, "Chain deflection must respect MaxAngleDeg");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void X2SwapResolvesEveryFrameWithoutAllocating()
        {
            // review (B302): StateView3D resolves each actor's visual model several times a frame; with a swap on, the
            // outfit was normalised through Trim().ToLowerInvariant() on every call (a string per call per actor).
            var prefs = UserSettings.Current;
            prefs.YunaModel = " X2-Gunner ";
            prefs.RikkuModel = ModelDetailSettings.OutfitX2RikkuThief;
            ModelDetailSettings.OverrideX2ForTest(null, null, x2Available: true);
            Assert.AreEqual(LiveLook.Classic ? "x2_c001" : "x2_c201", ModelDetailSettings.ResolveModel("c002", inBattle: true));
            Assert.AreEqual("x2_c026", ModelDetailSettings.ResolveModel("c007", inBattle: false));
            Allocations.None("ResolveModel with both swaps on", () =>
            {
                ModelDetailSettings.ResolveModel("c002", inBattle: true);
                ModelDetailSettings.ResolveModel("c007", inBattle: false);
                ModelDetailSettings.ResolveModel("c001", inBattle: false);
                ModelDetailSettings.PoolKey("c007", ModelDetailSettings.ResolveModel("c007", inBattle: true));
            });
            // every accepted spelling still maps, any case and padding
            foreach (string s in new[] { "x2", "FFX2", " ffx-2", "Gunner", "C001", "x2_C001" })
                Assert.AreEqual(ModelDetailSettings.OutfitX2YunaGunner, ModelDetailSettings.NormalizeYunaOutfit(s), s);
            foreach (string s in new[] { "X2", "ffx2", "FFX-2 ", "THIEF", "c026", "X2_c026", "x2-thief" })
                Assert.AreEqual(ModelDetailSettings.OutfitX2RikkuThief, ModelDetailSettings.NormalizeRikkuOutfit(s), s);
            foreach (string s in new[] { "", "  ", "ffx", "x2-thief-ish", "c0011" })
                Assert.AreEqual(ModelDetailSettings.OutfitFfx, ModelDetailSettings.NormalizeYunaOutfit(s), s);
        }

        [Test]
        public void X2ModelThatFailsToImportFallsBackToTheFfxModel()
        {
            // review (B302): with FFX2_Data.vbf present but a model unreadable, the slot counted as failed and the
            // character was never drawn. The library now reports the failure and the resolver keeps the FFX model.
            string yunaX2 = ModelDetailSettings.OutfitX2YunaGunner;
            string rikkuX2 = ModelDetailSettings.OutfitX2RikkuThief;
            Assert.AreEqual("x2_c001", ModelDetailSettings.ResolveModel("c002", false, true, true, yunaX2, rikkuX2, true));
            int rev = ModelDetailSettings.Revision;
            ModelDetailSettings.MarkX2Failed("x2_c001");
            Assert.Greater(ModelDetailSettings.Revision, rev, "a failure re-resolves the views");
            Assert.AreEqual("c002", ModelDetailSettings.ResolveModel("c002", false, true, true, yunaX2, rikkuX2, true));
            // the HD pair and Rikku are unaffected; a failed HD model falls back to the HD FFX model, not to nothing
            Assert.AreEqual("x2_c201", ModelDetailSettings.ResolveModel("c102", false, false, false, yunaX2, rikkuX2, true));
            Assert.AreEqual("x2_c026", ModelDetailSettings.ResolveModel("c007", false, true, true, yunaX2, rikkuX2, true));
            ModelDetailSettings.MarkX2Failed("x2_c201");
            Assert.AreEqual("c102", ModelDetailSettings.ResolveModel("c102", false, false, false, yunaX2, rikkuX2, true));
            Assert.AreEqual("c102", ModelDetailSettings.ResolveModel("c002", true, false, false, yunaX2, rikkuX2, true),
                "Remastered HD field falls back to the FFX HD model");
            Assert.AreEqual("c102", ModelDetailSettings.ResolveModel("c002", false, false, true, yunaX2, rikkuX2, true),
                "lane B482: Remastered battle falls back to the FFX HD model too");
            // FFX models failing are not FFX-2 swaps and change nothing
            rev = ModelDetailSettings.Revision;
            ModelDetailSettings.MarkX2Failed("c007");
            Assert.AreEqual(rev, ModelDetailSettings.Revision);
            Assert.AreEqual("x2_c026", ModelDetailSettings.ResolveModel("c007", false, true, true, yunaX2, rikkuX2, true));
        }

        [Test]
        public void MissingX2ArchiveIsNotProbedEveryResolve()
        {
            // review (B302): with a swap chosen and no FFX2_Data.vbf, every resolve (several per actor per frame)
            // asked native for the file. A miss is now re-checked at most once a second; a found archive sticks.
            ModelDetailSettings.OverrideX2ForTest(ModelDetailSettings.OutfitX2YunaGunner, ModelDetailSettings.OutfitFfx, null);
            int probes = 0;
            bool present = false;
            long now = 10_000;
            ModelDetailSettings.OverrideX2ProbeForTest(() => { probes++; return present; }, now);
            for (int i = 0; i < 50; i++)
                Assert.AreEqual("c002", ModelDetailSettings.ResolveModel("c002", inBattle: false));
            Assert.AreEqual(1, probes, "one native check for 50 resolves inside a second");
            ModelDetailSettings.OverrideX2ProbeForTest(() => { probes++; return present; }, now + 999);
            ModelDetailSettings.ResolveModel("c002", inBattle: false);
            Assert.AreEqual(1, probes, "still inside the second");
            present = true;
            ModelDetailSettings.OverrideX2ProbeForTest(() => { probes++; return present; }, now + 1000);
            Assert.AreEqual("x2_c001", ModelDetailSettings.ResolveModel("c002", inBattle: false), "file found on recheck");
            Assert.AreEqual(2, probes);
            for (int i = 0; i < 20; i++) ModelDetailSettings.ResolveModel("c002", inBattle: false);
            Assert.AreEqual(2, probes, "a found archive is cached");
            // option off: nothing asks for the archive at all
            ModelDetailSettings.ResetForTest();
            ModelDetailSettings.OverrideX2ForTest(ModelDetailSettings.OutfitFfx, ModelDetailSettings.OutfitFfx, null);
            ModelDetailSettings.OverrideX2ProbeForTest(() => { probes++; return true; }, now);
            for (int i = 0; i < 20; i++) ModelDetailSettings.ResolveModel("c002", inBattle: false);
            Assert.AreEqual(2, probes, "swap off never probes");
        }

        // ---- Lane B439 (yuna-wedding-outfit): a third Yuna outfit, her wedding dress (c043 standard, c121 HD) ----

        [Test]
        public void WeddingDressResolvesPerContextWithoutTheX2Archive()
        {
            string wed = ModelDetailSettings.OutfitYunaWedding;
            foreach (bool x2 in new[] { true, false })
            {
                // Remastered: the HD dress in the field (either High-detail setting) and in battle.
                Assert.AreEqual("c121", ModelDetailSettings.ResolveModel("c002", false, false, false, wed, "", x2), "Rem field");
                Assert.AreEqual("c121", ModelDetailSettings.ResolveModel("c002", true, false, false, wed, "", x2), "Rem field HD on");
                Assert.AreEqual("c121", ModelDetailSettings.ResolveModel("c002", false, false, true, wed, "", x2), "Rem battle");
                // Classic: the standard-detail dress in the field and battle.
                Assert.AreEqual("c043", ModelDetailSettings.ResolveModel("c002", true, true, false, wed, "", x2), "Cla field");
                Assert.AreEqual("c043", ModelDetailSettings.ResolveModel("c002", false, true, true, wed, "", x2), "Cla battle");
                // The game's own cutscene Yuna takes the HD dress in both looks.
                Assert.AreEqual("c121", ModelDetailSettings.ResolveModel("c102", false, false, false, wed, "", x2), "Rem cutscene");
                Assert.AreEqual("c121", ModelDetailSettings.ResolveModel("c102", false, true, false, wed, "", x2), "Cla cutscene");
                // Story outfits keep their own models, and the wedding scenes' own dress (and Seymour's robes) are a no-op.
                foreach (string story in new[] { "c802", "c812", "c902", "c041", "c121", "c043", "c122", "c044" })
                {
                    Assert.AreEqual(story, ModelDetailSettings.ResolveModel(story, true, false, false, wed, "", x2), story + " Rem");
                    Assert.AreEqual(story, ModelDetailSettings.ResolveModel(story, false, true, true, wed, "", x2), story + " Cla battle");
                }
                // Other party members are untouched; Rikku's FFX-2 swap still needs the archive (lane B482: HD in Remastered battle).
                Assert.AreEqual("c001", ModelDetailSettings.ResolveModel("c001", false, false, true, wed, "", x2));
                Assert.AreEqual(x2 ? "x2_c202" : "c107",
                    ModelDetailSettings.ResolveModel("c007", false, false, true, wed, ModelDetailSettings.OutfitX2RikkuThief, x2));
                Assert.AreEqual(x2 ? "x2_c026" : "c007",
                    ModelDetailSettings.ResolveModel("c007", false, true, true, wed, ModelDetailSettings.OutfitX2RikkuThief, x2));
            }
            // The other two choices are as before (FFX-2 still needs its archive).
            Assert.AreEqual("c002", ModelDetailSettings.ResolveModel("c002", false, true, true, "", "", true));
            Assert.AreEqual("x2_c001", ModelDetailSettings.ResolveModel("c002", false, true, true, ModelDetailSettings.OutfitX2YunaGunner, "", true));
            Assert.AreEqual("c002", ModelDetailSettings.ResolveModel("c002", false, true, true, ModelDetailSettings.OutfitX2YunaGunner, "", false));

            // The live resolver needs no FFX2_Data.vbf (and never probes for it) for the wedding dress.
            int probes = 0;
            ModelDetailSettings.OverrideX2ForTest(wed, "", x2Available: null);
            ModelDetailSettings.OverrideX2ProbeForTest(() => { probes++; return false; }, 10_000);
            Assert.AreEqual("c121", ModelDetailSettings.ResolveModel("c002", inBattle: true));
            Assert.AreEqual(0, probes, "the wedding dress never asks for the FFX-2 archive");
            Assert.IsFalse(ModelDetailSettings.AnyX2Active);
            Assert.IsTrue(ModelDetailSettings.AnyOutfitSwapActive, "held props go on the retargeted socket");

            // A dress model the import refused falls back to the FFX model, never to nothing.
            ModelDetailSettings.MarkX2Failed("c121");
            Assert.AreEqual("c102", ModelDetailSettings.ResolveModel("c002", false, false, true, wed, "", false),
                "lane B482: Remastered battle falls back to Yuna's FFX HD model");
            Assert.AreEqual("c102", ModelDetailSettings.ResolveModel("c102", false, false, false, wed, "", false));
            Assert.AreEqual("c043", ModelDetailSettings.ResolveModel("c002", false, true, true, wed, "", false));
        }

        [Test]
        public void WeddingDressModelsTakeTheCanonicalRigBlinkAndPreallocatedKeys()
        {
            foreach (string m in new[] { "c043", "c121", "C121", "x2_c001", "x2_c202" })
                Assert.IsTrue(ModelDetailSettings.IsCanonicalSwapModel(m), m);
            foreach (string m in new[] { "c002", "c102", "c122", "c044", "", null })
                Assert.IsFalse(ModelDetailSettings.IsCanonicalSwapModel(m), m ?? "null");
            Assert.IsFalse(ModelDetailSettings.IsX2Model("c121"), "the dress is FFX data, not the FFX-2 archive");
            Assert.IsTrue(ProceduralBlink.Supported("c121"), "the HD dress has Eyelid.L/R chains");
            Assert.AreEqual(2, ProceduralBlink.Eyelids("c121").Length);
            Assert.IsFalse(ProceduralBlink.Supported("c043"), "the standard dress has no eyelid bones");
            Assert.AreEqual("c002>c043", ModelDetailSettings.PoolKey("c002", "c043"));
            Assert.AreEqual("c002>c121", ModelDetailSettings.PoolKey("c002", "c121"));
            Assert.AreEqual("c102>c121", ModelDetailSettings.PoolKey("c102", "c121"));
            Assert.AreEqual("c121", ModelDetailSettings.PoolKey("c121", "c121"));
            Assert.AreEqual(-1, ModelDetailSettings.HiddenPartElement("c002", ulong.MaxValue), "the staff stays in her hand");
        }

        [Test]
        public void OldSettingsFilesLoadUnchangedAndTheWeddingIdRoundTrips()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ffxu-b439-settings-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string file = Path.Combine(dir, "settings.json");
                // Files written before B439: no key, FFX, and FFX-2 (both spellings the old code saved or accepted).
                File.WriteAllText(file, "{\"FrameLimit\":60}");
                Assert.AreEqual("", UserSettings.Load(dir).YunaModel);
                File.WriteAllText(file, "{\"YunaModel\":\"\",\"RikkuModel\":\"x2-thief\"}");
                var oldFfx = UserSettings.Load(dir);
                Assert.AreEqual("", oldFfx.YunaModel);
                Assert.AreEqual(ModelDetailSettings.OutfitX2RikkuThief, oldFfx.RikkuModel);
                File.WriteAllText(file, "{\"YunaModel\":\"x2-gunner\"}");
                Assert.AreEqual(ModelDetailSettings.OutfitX2YunaGunner, UserSettings.Load(dir).YunaModel);
                File.WriteAllText(file, "{\"YunaModel\":\"X2\"}");
                Assert.AreEqual(ModelDetailSettings.OutfitX2YunaGunner, UserSettings.Load(dir).YunaModel);

                // The new id saves and loads back; an unknown id still clamps to FFX.
                var s = UserSettings.Load(dir);
                s.YunaModel = ModelDetailSettings.OutfitYunaWedding;
                s.Save(dir);
                Assert.AreEqual("wedding", UserSettings.Load(dir).YunaModel);
                Assert.That(File.ReadAllText(file), Does.Contain("\"YunaModel\": \"wedding\"").Or.Contain("\"YunaModel\":\"wedding\""));
                File.WriteAllText(file, "{\"YunaModel\":\"wedding-veil-2\"}");
                Assert.AreEqual("", UserSettings.Load(dir).YunaModel);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }

            // Command line: --x2-yuna and --yuna-outfit take the new value; on/off/ffx/x2 mean what they did.
            Assert.AreEqual("wedding", ModelDetailSettings.ResolveYunaOverride("wedding", false));
            Assert.AreEqual("wedding", ModelDetailSettings.ResolveYunaOverride(" Wedding-Dress ", false));
            Assert.AreEqual("wedding", ModelDetailSettings.ResolveYunaOverride("c121", false));
            Assert.AreEqual(ModelDetailSettings.OutfitX2YunaGunner, ModelDetailSettings.ResolveYunaOverride("on", false));
            Assert.AreEqual(ModelDetailSettings.OutfitX2YunaGunner, ModelDetailSettings.ResolveYunaOverride("x2", false));
            Assert.AreEqual(ModelDetailSettings.OutfitX2YunaGunner, ModelDetailSettings.ResolveYunaOverride(null, true));
            Assert.AreEqual("", ModelDetailSettings.ResolveYunaOverride("off", false));
            Assert.AreEqual("", ModelDetailSettings.ResolveYunaOverride("ffx", false));
            Assert.IsNull(ModelDetailSettings.ResolveYunaOverride("tuxedo", false));
            var run = new UserSettings().WithOverrides(k => k == "yuna-outfit" ? "wedding" : null, _ => false);
            Assert.AreEqual("wedding", run.YunaModel);
        }

        [Test]
        public void YunaRowHasThreeStatesAndOnlyFfx2NeedsTheArchive()
        {
            Assert.AreEqual(new[] { "FFX", "FFX-2", "Wedding dress" }, ModelDetailSettings.YunaOutfitLabels);
            for (int i = 0; i < 3; i++)
                Assert.AreEqual(i, ModelDetailSettings.YunaOutfitIndexOf(ModelDetailSettings.YunaOutfitForIndex(i)));
            Assert.AreEqual("", ModelDetailSettings.YunaOutfitForIndex(0));
            Assert.AreEqual("x2-gunner", ModelDetailSettings.YunaOutfitForIndex(1));
            Assert.AreEqual("wedding", ModelDetailSettings.YunaOutfitForIndex(2));

            ModelDetailSettings.OverrideX2ForTest(null, null, x2Available: true);
            Assert.AreEqual("FFX", ModelDetailSettings.YunaOutfitLabel(new UserSettings { YunaModel = "" }));
            Assert.AreEqual("FFX-2", ModelDetailSettings.YunaOutfitLabel(new UserSettings { YunaModel = "x2-gunner" }));
            Assert.AreEqual("Wedding dress", ModelDetailSettings.YunaOutfitLabel(new UserSettings { YunaModel = "wedding" }));
            for (int i = 0; i < 3; i++) Assert.IsTrue(ModelDetailSettings.YunaOutfitChoiceAvailable(i), $"choice {i} with the archive");
            Assert.IsNull(ModelDetailSettings.YunaOutfitNote(new UserSettings { YunaModel = "x2-gunner" }));

            ModelDetailSettings.OverrideX2ForTest(null, null, x2Available: false);
            Assert.IsTrue(ModelDetailSettings.YunaOutfitChoiceAvailable(0));
            Assert.IsFalse(ModelDetailSettings.YunaOutfitChoiceAvailable(1), "FFX-2 greys out without FFX2_Data.vbf");
            Assert.IsTrue(ModelDetailSettings.YunaOutfitChoiceAvailable(2), "the wedding dress is FFX data");
            Assert.AreEqual("Wedding dress", ModelDetailSettings.YunaOutfitLabel(new UserSettings { YunaModel = "wedding" }));
            Assert.AreEqual("FFX", ModelDetailSettings.YunaOutfitLabel(new UserSettings { YunaModel = "" }));
            Assert.AreEqual(ModelDetailSettings.MissingX2DataLabel, ModelDetailSettings.YunaOutfitLabel(new UserSettings { YunaModel = "x2-gunner" }));
            Assert.AreEqual(ModelDetailSettings.MissingX2DataLabel, ModelDetailSettings.YunaOutfitNote(new UserSettings { YunaModel = "x2-gunner" }));
            Assert.IsNull(ModelDetailSettings.YunaOutfitNote(new UserSettings { YunaModel = "wedding" }));

            // The self-check's toggle goes round all three.
            Assert.AreEqual("x2-gunner", ModelDetailSettings.ToggleYunaOutfit(""));
            Assert.AreEqual("wedding", ModelDetailSettings.ToggleYunaOutfit("x2-gunner"));
            Assert.AreEqual("", ModelDetailSettings.ToggleYunaOutfit("wedding"));
        }

        [Test]
        public void WeddingSwapResolvesEveryFrameWithoutAllocating()
        {
            var prefs = UserSettings.Current;
            prefs.YunaModel = " Wedding ";
            prefs.RikkuModel = "";
            ModelDetailSettings.OverrideX2ForTest(null, null, x2Available: null);
            ModelDetailSettings.OverrideX2ProbeForTest(() => false, 10_000);
            Assert.AreEqual("c121", ModelDetailSettings.ResolveModel("c002", inBattle: true));
            Allocations.None("ResolveModel with the wedding dress on", () =>
            {
                string v = ModelDetailSettings.ResolveModel("c002", inBattle: true);
                ModelDetailSettings.PoolKey("c002", v);
                ModelDetailSettings.PoolKey("c102", ModelDetailSettings.ResolveModel("c102", inBattle: false));
                ModelDetailSettings.ResolveModel("c121", inBattle: false);
                ModelDetailSettings.IsCanonicalSwapModel(v);
                _ = ModelDetailSettings.AnyOutfitSwapActive;
            });
            foreach (string w in new[] { "wedding", "WEDDING", " dress", "wedding-dress", "C043" })
                Assert.AreEqual(ModelDetailSettings.OutfitYunaWedding, ModelDetailSettings.NormalizeYunaOutfit(w), w);
        }

        // ---- Lane B482 (battle-outfit-models): Yuna's and Rikku's HD model in Remastered battle, every outfit ----

        [Test]
        public void RemasteredBattleShowsYunaAndRikkuHdInEveryOutfitClassicUnchanged()
        {
            string gunner = ModelDetailSettings.OutfitX2YunaGunner, wed = ModelDetailSettings.OutfitYunaWedding;
            string thief = ModelDetailSettings.OutfitX2RikkuThief;
            // (Yuna outfit, Rikku outfit) -> (Remastered battle Yuna, Rikku; Classic battle Yuna, Rikku)
            var rows = new (string Yuna, string Rikku, string RemY, string RemR, string ClaY, string ClaR)[]
            {
                ("", "", "c102", "c107", "c002", "c007"),
                (gunner, thief, "x2_c201", "x2_c202", "x2_c001", "x2_c026"),
                (wed, "", "c121", "c107", "c043", "c007"),
            };
            foreach (var r in rows)
                foreach (bool setting in new[] { false, true })
                {
                    string tag = $"[{r.Yuna}/{r.Rikku} hd-field {setting}]";
                    Assert.AreEqual(r.RemY, ModelDetailSettings.ResolveModel("c002", setting, false, true, r.Yuna, r.Rikku, true), "Rem Yuna " + tag);
                    Assert.AreEqual(r.RemR, ModelDetailSettings.ResolveModel("c007", setting, false, true, r.Yuna, r.Rikku, true), "Rem Rikku " + tag);
                    Assert.AreEqual(r.ClaY, ModelDetailSettings.ResolveModel("c002", setting, true, true, r.Yuna, r.Rikku, true), "Cla Yuna " + tag);
                    Assert.AreEqual(r.ClaR, ModelDetailSettings.ResolveModel("c007", setting, true, true, r.Yuna, r.Rikku, true), "Cla Rikku " + tag);
                    // the other party members keep their battle models in both looks
                    foreach (string other in new[] { "c001", "c003", "c004", "c005", "c006", "c008" })
                    {
                        Assert.AreEqual(other, ModelDetailSettings.ResolveModel(other, setting, false, true, r.Yuna, r.Rikku, true), other + tag);
                        Assert.AreEqual(other, ModelDetailSettings.ResolveModel(other, setting, true, true, r.Yuna, r.Rikku, true), other + tag);
                    }
                    // story outfits keep their own models in battle
                    foreach (string story in new[] { "c041", "c802", "c807" })
                        Assert.AreEqual(story, ModelDetailSettings.ResolveModel(story, setting, false, true, r.Yuna, r.Rikku, true), story + tag);
                }
            // pre-allocated pool keys for every battle HD pair
            Assert.AreEqual("c002>c102", ModelDetailSettings.PoolKey("c002", "c102"));
            Assert.AreEqual("c007>c107", ModelDetailSettings.PoolKey("c007", "c107"));
            Assert.AreEqual("c002>x2_c201", ModelDetailSettings.PoolKey("c002", "x2_c201"));
            Assert.AreEqual("c007>x2_c202", ModelDetailSettings.PoolKey("c007", "x2_c202"));
            Assert.AreEqual("c002>c121", ModelDetailSettings.PoolKey("c002", "c121"));
        }

        [Test]
        public void MenuFiguresKeepTheirModelsWhileBattleTakesHd()
        {
            // The party picker / formation figures resolve with the rule from before lane B482 (no new HD loads there).
            LiveLook.ResetForTest(classic: false, pinned: false);
            ModelDetailSettings.OverrideX2ForTest(ModelDetailSettings.OutfitX2YunaGunner, ModelDetailSettings.OutfitFfx, x2Available: true);
            Assert.AreEqual("x2_c201", ModelDetailSettings.ResolveModel("c002", inBattle: true));
            Assert.AreEqual("c107", ModelDetailSettings.ResolveModel("c007", inBattle: true));
            Assert.AreEqual("x2_c001", ModelDetailSettings.ResolveMenuModel("c002"));
            Assert.AreEqual("c007", ModelDetailSettings.ResolveMenuModel("c007"));
            LiveLook.ResetForTest(classic: true, pinned: false);
            Assert.AreEqual("x2_c001", ModelDetailSettings.ResolveModel("c002", inBattle: true));
            Assert.AreEqual("c007", ModelDetailSettings.ResolveModel("c007", inBattle: true));
            Allocations.None("battle HD resolve", () =>
            {
                ModelDetailSettings.ResolveModel("c002", inBattle: true);
                ModelDetailSettings.PoolKey("c007", ModelDetailSettings.ResolveModel("c007", inBattle: true));
            });
        }

        /// <summary>
        /// Lane B571: the menu figures (party picker, formation: <see cref="ModelDetailSettings.ResolveMenuModel"/>; the
        /// battle's reserve portraits: the battle rule) never show HD Auron (<c>c103</c>), the one field-only HD model
        /// (B570's census: <c>FixedPoseSet</c> Field). Their idle is the battle idle and their parts the battle set, which
        /// c103's mesh cannot show (the tucked arm left in the coat). Should a rule ever put it there, the figure must take
        /// its idle and parts from <c>WalkModel.WalkerPoseSet</c> as the walker does.
        /// </summary>
        [Test]
        public void MenuFiguresNeverShowTheFieldOnlyHdModel()
        {
            foreach (bool classic in new[] { false, true })
                foreach (bool hd in new[] { false, true })
                    foreach (string yuna in new[] { ModelDetailSettings.OutfitFfx, ModelDetailSettings.OutfitX2YunaGunner })
                    {
                        string tag = $" classic={classic} hd={hd} yuna={yuna}";
                        LiveLook.ResetForTest(classic, pinned: false);
                        ModelDetailSettings.OverrideForTest(smoothHands: null, highDetailField: hd);
                        ModelDetailSettings.OverrideX2ForTest(yuna, ModelDetailSettings.OutfitFfx, x2Available: true);
                        // review of B571: every party model, not Auron alone. A menu figure is the game's own model or
                        // one of the HD models battle already draws (c102, c107: both pose sets skinned, census-pinned in
                        // HdPoseSetCensusTests), never a field-only one.
                        foreach (string low in new[] { "c001", "c002", "c003", "c004", "c005", "c006", "c007", "c008" })
                        {
                            foreach (var (what, got) in new[]
                            {
                                ("menu figure", ModelDetailSettings.ResolveMenuModel(low)),
                                ("reserve portrait", ModelDetailSettings.ResolveModel(low, inBattle: true)),
                            })
                                Assert.That(got == low || got == "c102" || got == "c107" || ModelDetailSettings.IsX2Model(got),
                                    $"{what} {low} -> {got}{tag}");
                        }
                        Assert.AreEqual("c003", ModelDetailSettings.ResolveMenuModel("c003"), "menu figure" + tag);
                        Assert.AreEqual("c003", ModelDetailSettings.ResolveModel("c003", inBattle: true), "reserve portrait" + tag);
                        // the field is where c103 is drawn, and only there (the walker follows its fixed set)
                        Assert.AreEqual(hd && !classic ? "c103" : "c003", ModelDetailSettings.ResolveModel("c003", inBattle: false),
                            "field" + tag);
                    }
        }
    }
}
